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
        public void BroadcastCrateCounter(CrateCounter cc)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || cc == null) return;
            int curC = CcCurrentCratesRef(cc);
            int unsavedC = CcUnsavedCratesRef(cc);
            int curCoin = CcCurrentCoinsRef(cc);
            int savedCoin = CcSavedCoinsRef(cc);
            _session.Broadcast(PacketType.Secret4SState, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(0);
                w.WriteInt(curC);
                w.WriteInt(unsavedC);
                w.WriteInt(curCoin);
                w.WriteInt(savedCoin);
            });
        }

        public void BroadcastPlatformerEnding()
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote) return;
            _session.Broadcast(PacketType.Secret4SState, DeliveryChannel.ReliableOrdered, w => w.WriteByte(1));
        }

        public void BroadcastCrateBounce(Breakable b)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || b == null) return;
            ulong id = _registry.GetId(b);
            if (id == 0UL && !StablePathId.IsInCheckpointTemplate(b.transform))
                id = StablePathId.Compute(b);
            if (id == 0UL) return;
            _session.Broadcast(PacketType.Secret4SState, DeliveryChannel.ReliableUnordered, w =>
            {
                w.WriteByte(2);
                w.WriteULong(id);
            });
        }

        public void RecordSolo4SDeathSaved() => Solo4SDeathsSaved++;

        private void OnSecret4SReceived(byte fromPeer, NetReader r)
        {
            byte op = r.ReadByte();
            if (op == 0)
            {
                int curC = r.ReadInt();
                int unsavedC = r.ReadInt();
                int curCoin = r.ReadInt();
                int savedCoin = r.ReadInt();
                if (_session.IsHost)
                {
                    _session.SendToAllClients(PacketType.Secret4SState, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteByte(0);
                        w.WriteInt(curC);
                        w.WriteInt(unsavedC);
                        w.WriteInt(curCoin);
                        w.WriteInt(savedCoin);
                    }, fromPeer);
                }
                CrateCounter cc = MonoSingleton<CrateCounter>.Instance;
                if (cc != null)
                {
                    CrateSyncEventsReceived++;
                    using (SyncScope.EnterRemote())
                    {
                        CcCurrentCratesRef(cc) = curC;
                        CcUnsavedCratesRef(cc) = unsavedC;
                        CcCurrentCoinsRef(cc) = curCoin;
                        CcSavedCoinsRef(cc) = savedCoin;
                        M_CcUpdateDisplay?.Invoke(cc, null);
                    }
                }
            }
            else if (op == 1)
            {
                if (_session.IsHost)
                {
                    _session.SendToAllClients(PacketType.Secret4SState, DeliveryChannel.ReliableOrdered, w => w.WriteByte(1), fromPeer);
                }
                PlatformerEnding pe = UnityEngine.Object.FindObjectOfType<PlatformerEnding>(true);
                if (pe != null)
                {
                    using (SyncScope.EnterRemote())
                    {
                        pe.Activate();
                    }
                }
            }
            else if (op == 2)
            {
                ulong id = r.ReadULong();
                if (_session.IsHost)
                {
                    _session.SendToAllClients(PacketType.Secret4SState, DeliveryChannel.ReliableUnordered, w =>
                    {
                        w.WriteByte(2);
                        w.WriteULong(id);
                    }, fromPeer);
                }
                Breakable b = _registry.Resolve(_registry.Breakables, id);
                if (b == null)
                {
                    Breakable[] all = UnityEngine.Object.FindObjectsOfType<Breakable>(true);
                    for (int i = 0; i < all.Length; i++)
                    {
                        Breakable cand = all[i];
                        if (cand == null || cand.broken || StablePathId.IsInCheckpointTemplate(cand.transform)) continue;
                        if (StablePathId.Compute(cand) == id)
                        {
                            b = cand;
                            break;
                        }
                    }
                }
                if (b != null && !b.broken)
                {
                    float defH = F_BreakableDefaultHeight(b);
                    if (defH <= 0.001f) defH = b.transform.localScale.y;
                    Vector3 s = b.transform.localScale;
                    b.transform.localScale = new Vector3(s.x, defH / 4f, s.z);
                    PlatformerMovement pm = MonoSingleton<PlatformerMovement>.Instance;
                    AudioClip clip = pm != null ? F_PmBounceSound(pm) : null;
                    if (clip != null)
                    {
                        GameObject audGo = new GameObject("UKMP_CrateBounceSfx");
                        audGo.transform.position = b.transform.position;
                        AudioSource src = audGo.AddComponent<AudioSource>();
                        src.clip = clip;
                        src.spatialBlend = 1f;
                        src.rolloffMode = AudioRolloffMode.Linear;
                        src.maxDistance = 30f;
                        src.volume = 0.55f;
                        src.Play();
                        UnityEngine.Object.Destroy(audGo, clip.length + 0.15f);
                    }
                }
            }
        }

    }

    [HarmonyPatch(typeof(CrateCounter), nameof(CrateCounter.AddCrate))]
    internal static class Patch_CrateCounter_AddCrate
    {
        private static void Postfix(CrateCounter __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Secrets.BroadcastCrateCounter(__instance);
        }
    }

    [HarmonyPatch(typeof(CrateCounter), nameof(CrateCounter.AddCoin))]
    internal static class Patch_CrateCounter_AddCoin
    {
        private static void Postfix(CrateCounter __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Secrets.BroadcastCrateCounter(__instance);
        }
    }

    [HarmonyPatch(typeof(CrateCounter), nameof(CrateCounter.SaveStuff))]
    internal static class Patch_CrateCounter_SaveStuff
    {
        private static void Postfix(CrateCounter __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Secrets.BroadcastCrateCounter(__instance);
        }
    }

    [HarmonyPatch(typeof(CrateCounter), nameof(CrateCounter.ResetUnsavedStuff))]
    internal static class Patch_CrateCounter_ResetUnsavedStuff
    {
        private static void Postfix(CrateCounter __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Secrets.BroadcastCrateCounter(__instance);
        }
    }

    [HarmonyPatch(typeof(PlatformerMovement), "DeathOver")]
    internal static class Patch_PlatformerMovement_DeathOver
    {
        private static bool Prefix(PlatformerMovement __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return true;
            if (!MpRuntime.Instance.Players.AreAllPlayersDead())
            {
                // Solo respawn without calling StatsManager.Restart() or wiping living teammate's unsaved crates
                using (SyncScope.EnterRemote())
                {
                    __instance.Respawn();
                    Vector3 spawnPos = (MonoSingleton<StatsManager>.Instance != null && MonoSingleton<StatsManager>.Instance.currentCheckPoint != null)
                        ? MonoSingleton<StatsManager>.Instance.currentCheckPoint.transform.position
                        : (MonoSingleton<StatsManager>.Instance != null ? MonoSingleton<StatsManager>.Instance.spawnPos : __instance.transform.position);
                    __instance.transform.position = spawnPos + Vector3.up * 0.5f;
                    __instance.gameObject.SetActive(true);
                }
                MpRuntime.Instance.Secrets.RecordSolo4SDeathSaved();
                return false;
            }
            if (MpRuntime.Instance.Session.IsClient)
            {
                return false;
            }
            MpRuntime.Instance.CheckpointSync?.TriggerPartyRespawn();
            return false;
        }
    }

    [HarmonyPatch(typeof(PlatformerEnding), nameof(PlatformerEnding.Activate))]
    internal static class Patch_PlatformerEnding_Activate
    {
        private static void Postfix()
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Secrets.BroadcastPlatformerEnding();
        }
    }

}
