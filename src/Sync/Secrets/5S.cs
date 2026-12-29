using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Logic;
using TMPro;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Players;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;

namespace UltrakillFullMP.Sync.Modes
{
    public sealed partial class SecretLevelsSync
    {
        public void BroadcastFishUnlocked(FishObject fish)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || fish == null) return;
            string fishName = fish.fishName ?? "";
            string assetName = fish.name ?? "";
            string catcherName = _session.LocalPlayerName ?? "";
            string key = !string.IsNullOrEmpty(assetName) ? assetName : fishName;
            if (!string.IsNullOrEmpty(key))
            {
                _unlockedFishEntries[key] = new UnlockedFishEntry { AssetName = assetName, FishName = fishName };
            }
            _session.Broadcast(PacketType.Secret5SFishing, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteString(fishName);
                w.WriteString(assetName);
                w.WriteString(catcherName);
            });
        }

        public static void SyncUniqueFishCount(FishManager fm)
        {
            if (fm == null || fm.recognizedFishes == null) return;
            int unlocked = 0;
            foreach (var kv in fm.recognizedFishes)
            {
                if (kv.Key != null && kv.Value) unlocked++;
            }
            F_FmNewFoundFishes(fm) = 0;
            MapVarManager mvm = MonoSingleton<MapVarManager>.Instance;
            if (mvm != null)
            {
                using (SyncScope.EnterRemote())
                {
                    mvm.SetInt("UniqueFishCaught", unlocked, false);
                }
            }
        }

        public static void SyncFishingHudIcons(FishManager fm)
        {
            if (fm == null || fm.recognizedFishes == null) return;
            FishingHUD hud = MonoSingleton<FishingHUD>.Instance;
            if (hud == null) hud = UnityEngine.Object.FindObjectOfType<FishingHUD>(true);
            if (hud == null) return;
            var icons = F_FhudIcons(hud);
            if (icons == null || icons.Count == 0) return;
            foreach (var kv in fm.recognizedFishes)
            {
                if (kv.Key == null || !kv.Value) continue;
                if (icons.TryGetValue(kv.Key, out Image img) && img != null)
                {
                    img.sprite = kv.Key.icon;
                    img.color = Color.white;
                }
            }
        }

        private void OnFishingReceived(byte fromPeer, NetReader r)
        {
            string fishName = r.ReadString();
            string assetName = r.Remaining > 0 ? r.ReadString() : fishName;
            string catcherName = r.Remaining > 0 ? r.ReadString() : "";
            string key = !string.IsNullOrEmpty(assetName) ? assetName : fishName;
            if (!string.IsNullOrEmpty(key))
            {
                _unlockedFishEntries[key] = new UnlockedFishEntry { AssetName = assetName, FishName = fishName };
            }

            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.Secret5SFishing, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteString(fishName);
                    w.WriteString(assetName);
                    w.WriteString(catcherName);
                }, fromPeer);
            }

            ApplyRemoteFishUnlock(fishName, assetName, catcherName, allowQueue: true);
        }

        private void ApplyRemoteFishUnlock(string fishName, string assetName, string catcherName, bool allowQueue)
        {
            FishManager fm = MonoSingleton<FishManager>.Instance;
            if (fm == null || fm.recognizedFishes == null || fm.recognizedFishes.Count == 0)
            {
                if (allowQueue)
                {
                    _pendingFishUnlocks.Add(new PendingFishUnlock
                    {
                        FishName = fishName,
                        AssetName = assetName,
                        CatcherName = catcherName
                    });
                }
                return;
            }

            // Exact ScriptableObject asset name match first, then display name fallback
            FishObject match = null;
            if (!string.IsNullOrEmpty(assetName))
            {
                foreach (var kv in fm.recognizedFishes)
                {
                    FishObject fo = kv.Key;
                    if (fo != null && fo.name == assetName)
                    {
                        match = fo;
                        break;
                    }
                }
            }
            if (match == null && !string.IsNullOrEmpty(fishName))
            {
                foreach (var kv in fm.recognizedFishes)
                {
                    FishObject fo = kv.Key;
                    if (fo != null && fo.fishName == fishName)
                    {
                        match = fo;
                        break;
                    }
                }
            }

            if (match != null && !fm.recognizedFishes[match])
            {
                using (SyncScope.EnterRemote())
                {
                    fm.UnlockFish(match);
                    SyncUniqueFishCount(fm);
                    SyncFishingHudIcons(fm);
                }
                FishUnlockedSyncedCount++;
                if (MonoSingleton<HudMessageReceiver>.Instance != null && !string.IsNullOrEmpty(catcherName))
                {
                    string safeCatcher = catcherName.Replace("<", "").Replace(">", "");
                    MonoSingleton<HudMessageReceiver>.Instance.SendHudMessage(
                        $"<color=#FFA500>{safeCatcher}</color> CAUGHT <color=#00E5FF>{match.fishName}</color>",
                        "", "", 0, silent: false);
                }
            }
        }

    }

    [HarmonyPatch(typeof(FishManager), nameof(FishManager.UnlockFish))]
    internal static class Patch_FishManager_UnlockFish
    {
        private static void Postfix(FishManager __instance, FishObject fish, bool __result)
        {
            if (!__result || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || fish == null) return;
            if (SyncScope.IsApplyingRemote) return;
            SecretLevelsSync.SyncUniqueFishCount(__instance);
            SecretLevelsSync.SyncFishingHudIcons(__instance);
            MpRuntime.Instance.Secrets.BroadcastFishUnlocked(fish);
        }
    }

    [HarmonyPatch(typeof(FishManager), nameof(FishManager.UpdateFishCount))]
    internal static class Patch_FishManager_UpdateFishCount
    {
        private static bool Prefix(FishManager __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return true;
            SecretLevelsSync.SyncUniqueFishCount(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(FishingHUD), "OnFishUnlocked")]
    internal static class Patch_FishingHUD_OnFishUnlocked
    {
        private static bool Prefix(FishingHUD __instance, FishObject obj)
        {
            if (__instance == null || obj == null) return false;
            var icons = SecretLevelsSync.F_FhudIcons(__instance);
            return icons != null && icons.ContainsKey(obj);
        }
    }

    [HarmonyPatch(typeof(FishingHUD), "Start")]
    internal static class Patch_FishingHUD_Start
    {
        private static void Postfix()
        {
            SecretLevelsSync.SyncFishingHudIcons(MonoSingleton<FishManager>.Instance);
        }
    }

    [HarmonyPatch(typeof(FishingHUD), "OnEnable")]
    internal static class Patch_FishingHUD_OnEnable
    {
        private static void Postfix()
        {
            SecretLevelsSync.SyncFishingHudIcons(MonoSingleton<FishManager>.Instance);
        }
    }

    [HarmonyPatch(typeof(FishEncyclopedia), nameof(FishEncyclopedia.SelectFish))]
    internal static class Patch_FishEncyclopedia_SelectFish
    {
        private static void Postfix(FishEncyclopedia __instance, FishObject fish)
        {
            if (__instance == null || fish == null) return;
            SecretLevelsSync.EncSelectedFish.Remove(__instance);
            SecretLevelsSync.EncSelectedFish.Add(__instance, fish);
        }
    }

    [HarmonyPatch(typeof(FishEncyclopedia), "OnFishUnlocked")]
    internal static class Patch_FishEncyclopedia_OnFishUnlocked
    {
        private static void Postfix(FishEncyclopedia __instance, FishObject obj)
        {
            if (__instance == null || obj == null) return;
            GameObject info = SecretLevelsSync.F_EncInfoContainer(__instance);
            if (info != null && info.activeSelf &&
                SecretLevelsSync.EncSelectedFish.TryGetValue(__instance, out FishObject sel) &&
                sel == obj)
            {
                __instance.SelectFish(obj);
            }
        }
    }

    // 4-S: Full CrateCounter, solo-safe death respawn, and shared ending
}
