using System;
using System.Reflection;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Enemies
{
    public sealed partial class BossSyncManager
    {
        // Phase 1 (MinotaurChase) reflection
        internal static readonly AccessTools.FieldRef<MinotaurChase, float> F_McCooldown =
            AccessTools.FieldRefAccess<MinotaurChase, float>("cooldown");
        internal static readonly AccessTools.FieldRef<MinotaurChase, GameObject[]> F_McTrams =
            AccessTools.FieldRefAccess<MinotaurChase, GameObject[]>("trams");
        private static readonly AccessTools.FieldRef<MinotaurChase, Transform> F_McHammerPoint =
            AccessTools.FieldRefAccess<MinotaurChase, Transform>("hammerPoint");
        private static readonly AccessTools.FieldRef<MinotaurChase, GameObject> F_McHammerExplosion =
            AccessTools.FieldRefAccess<MinotaurChase, GameObject>("hammerExplosion");
        private static readonly AccessTools.FieldRef<MinotaurChase, GameObject> F_McMeatInHand =
            AccessTools.FieldRefAccess<MinotaurChase, GameObject>("meatInHand");
        private static readonly AccessTools.FieldRef<MinotaurChase, bool> F_McTrackTarget =
            AccessTools.FieldRefAccess<MinotaurChase, bool>("trackTarget");
        private static readonly AccessTools.FieldRef<MinotaurChase, int> F_McDifficulty =
            AccessTools.FieldRefAccess<MinotaurChase, int>("difficulty");

        private static readonly MethodInfo M_McGetValues = AccessTools.Method(typeof(MinotaurChase), "GetValues");
        private static readonly MethodInfo M_McMeatThrow = AccessTools.Method(typeof(MinotaurChase), "MeatThrow");
        private static readonly MethodInfo M_McHandSwing = AccessTools.Method(typeof(MinotaurChase), "HandSwing");
        private static readonly MethodInfo M_McHammerSwing = AccessTools.Method(typeof(MinotaurChase), "HammerSwing");
        private static readonly MethodInfo M_McQuickHammer = AccessTools.Method(typeof(MinotaurChase), "QuickHammer");
        private static readonly MethodInfo M_McIntroEnd = AccessTools.Method(typeof(MinotaurChase), "IntroEnd");
        private static readonly MethodInfo M_McGetDragged = AccessTools.Method(typeof(MinotaurChase), "GetDragged");

        // Phase 2 (Minotaur) reflection
        internal static readonly AccessTools.FieldRef<Minotaur, float> F_MnCooldown =
            AccessTools.FieldRefAccess<Minotaur, float>("cooldown");
        internal static readonly AccessTools.FieldRef<Minotaur, float> F_MnRamCooldown =
            AccessTools.FieldRefAccess<Minotaur, float>("ramCooldown");

        private static readonly MethodInfo M_MnGetValues = AccessTools.Method(typeof(Minotaur), "GetValues");
        private static readonly MethodInfo M_MnRam = AccessTools.Method(typeof(Minotaur), "Ram");
        private static readonly MethodInfo M_MnHammerTantrum = AccessTools.Method(typeof(Minotaur), "HammerTantrum");
        private static readonly MethodInfo M_MnHammerSmash = AccessTools.Method(typeof(Minotaur), "HammerSmash");
        private static readonly MethodInfo M_MnMeatPool = AccessTools.Method(typeof(Minotaur), "MeatPool");
        private static readonly MethodInfo M_MnMeatCloud = AccessTools.Method(typeof(Minotaur), "MeatCloud");
        private static readonly MethodInfo M_MnRamBonk = AccessTools.Method(typeof(Minotaur), "RamBonk", new[] { typeof(Vector3) });
        private static readonly MethodInfo M_MnGotParried = AccessTools.Method(typeof(Minotaur), "GotParried");

        internal static int FindClosestTramIndex(MinotaurChase mc, Vector3 pos, float maxDist = float.PositiveInfinity)
        {
            if (mc == null) return -1;
            GameObject[] trams = F_McTrams(mc);
            if (trams == null || trams.Length == 0) return -1;
            int bestIdx = -1;
            float bestDist = maxDist;
            for (int i = 0; i < trams.Length; i++)
            {
                if (trams[i] == null) continue;
                float d = Vector3.Distance(trams[i].transform.position, pos);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        // -------- Phase 1 (MinotaurChase) Host Broadcasts --------

        public void HostMinotaurChaseAction(MinotaurChase mc, byte subOp, int tramIdx = -1)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || mc == null) return;
            uint id = GetHostBossNetId(mc);
            if (id == 0u) return;
            Vector3 pos = mc.transform.position;
            Quaternion rot = mc.transform.rotation;
            byte targetPid = GetTargetPlayerIdForBoss(id);
            MinotaurChaseActionsSynced++;
            SendBossState(BossOp.MinotaurChaseAction, id, w =>
            {
                w.WriteByte(subOp);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
                w.WriteByte(targetPid);
                w.WriteShort((short)tramIdx);
            });
        }

        // -------- Phase 2 (Minotaur) Host Broadcasts --------

        public void HostMinotaurAttack(Minotaur mn, byte attackId, Vector3 extraPoint = default)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || mn == null) return;
            uint id = GetHostBossNetId(mn);
            if (id == 0u) return;
            Vector3 pos = mn.transform.position;
            Quaternion rot = mn.transform.rotation;
            byte targetPid = GetTargetPlayerIdForBoss(id);
            MinotaurAttacksSynced++;
            SendBossState(BossOp.MinotaurAttack, id, w =>
            {
                w.WriteByte(attackId);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
                w.WriteByte(targetPid);
                w.WriteVector3(extraPoint);
            });
        }

        public void BroadcastMinotaurGotParried(Minotaur mn, byte subOp)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || mn == null) return;
            EnemyIdentifier eid = mn.GetComponent<EnemyIdentifier>();
            if (eid == null || MpRuntime.Instance?.Enemies == null) return;
            if (!MpRuntime.Instance.Enemies.ByEid.TryGetValue(eid, out EnemyNetState st) || st == null || st.NetId == 0u)
                return;
            uint netId = st.NetId;
            MinotaurParriesSynced++;
            BossEventsSent++;
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.MinotaurGotParried);
                    w.WriteUInt(netId);
                    w.WriteByte(subOp);
                });
            }
            else
            {
                _session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.MinotaurGotParried);
                    w.WriteUInt(netId);
                    w.WriteByte(subOp);
                });
            }
        }

        private static void ApplyMinotaurParryLocal(Minotaur mn, byte subOp)
        {
            if (mn == null) return;
            if (subOp == 1) mn.GotSlammed();
            else M_MnGotParried?.Invoke(mn, null);
        }

        // -------- Client Receiver --------

        private void ApplyMinotaurOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            switch (op)
            {
                case BossOp.MinotaurChaseAction:
                {
                    byte subOp = r.ReadByte();
                    Vector3 pos = r.ReadVector3();
                    Quaternion rot = r.ReadQuaternionCompact();
                    byte targetPid = r.ReadByte();
                    int tramIdx = r.ReadShort();

                    MinotaurChase mc = eid.GetComponent<MinotaurChase>();
                    if (mc == null) break;
                    M_McGetValues?.Invoke(mc, null);

                    EnemyTarget resolvedTarget = ResolveEnemyTargetForPlayer(targetPid);
                    if (resolvedTarget != null) eid.target = resolvedTarget;
                    if (subOp <= 4 || subOp == 8) SnapPose(st, pos, rot);
                    _bossActionUntil[st.NetId] = Time.realtimeSinceStartup + 1.0f;

                    switch (subOp)
                    {
                        case 1: M_McMeatThrow?.Invoke(mc, null); break;
                        case 2: M_McHandSwing?.Invoke(mc, null); break;
                        case 3: M_McHammerSwing?.Invoke(mc, null); break;
                        case 4: M_McQuickHammer?.Invoke(mc, null); break;
                        case 5: // MeatThrowThrow on exact tram
                        {
                            GameObject meat = F_McMeatInHand(mc);
                            if (meat != null) meat.SetActive(false);
                            GameObject[] trams = F_McTrams(mc);
                            if (trams != null && tramIdx >= 0 && tramIdx < trams.Length && trams[tramIdx] != null)
                            {
                                ObjectSpawner sp = trams[tramIdx].GetComponentInChildren<ObjectSpawner>(true);
                                if (sp != null) sp.SpawnObject(1);
                            }
                            break;
                        }
                        case 6: // HammerImpact on exact tram (or intro)
                        {
                            F_McTrackTarget(mc) = false;
                            Transform hp = F_McHammerPoint(mc);
                            GameObject expPrefab = F_McHammerExplosion(mc);
                            if (hp != null && expPrefab != null)
                            {
                                Explosion[] exps = UnityEngine.Object.Instantiate(expPrefab, new Vector3(hp.position.x, mc.transform.position.y, hp.position.z), Quaternion.identity).GetComponentsInChildren<Explosion>();
                                for (int i = 0; i < exps.Length; i++) exps[i].toIgnore.Add(EnemyType.Minotaur);
                            }
                            MonoSingleton<CameraController>.Instance?.CameraShake(1.5f);
                            if (mc.intro || tramIdx < 0)
                            {
                                if (mc.intro) M_McIntroEnd?.Invoke(mc, null);
                            }
                            else
                            {
                                GameObject[] trams = F_McTrams(mc);
                                if (trams != null && tramIdx >= 0 && tramIdx < trams.Length && trams[tramIdx] != null)
                                {
                                    GameObject tram = trams[tramIdx];
                                    Harpoon[] harpoons = tram.GetComponentsInChildren<Harpoon>();
                                    for (int i = 0; i < harpoons.Length; i++)
                                    {
                                        if (harpoons[i] != null && harpoons[i].gameObject.activeInHierarchy)
                                        {
                                            TimeBomb tb = harpoons[i].GetComponentInChildren<TimeBomb>();
                                            if (tb != null) tb.dontExplode = true;
                                            UnityEngine.Object.Destroy(harpoons[i].gameObject);
                                        }
                                    }
                                    tram.SetActive(false);
                                    tram.transform.position += tram.transform.forward * 200f;
                                    int diff = F_McDifficulty(mc);
                                    float delay = diff >= 4 ? 7f : (diff >= 2 ? 5f : (diff == 1 ? 3f : 1f));
                                    MonoSingleton<DelayedActivationManager>.Instance?.Add(tram, delay);
                                    ObjectSpawner sp = tram.GetComponentInChildren<ObjectSpawner>(true);
                                    if (sp != null) sp.SpawnObject(0);
                                }
                            }
                            break;
                        }
                        case 7: M_McIntroEnd?.Invoke(mc, null); break;
                        case 8: mc.Death(); break;
                        case 9: M_McGetDragged?.Invoke(mc, null); break;
                        case 10: mc.StopDragging(); break;
                    }
                    MinotaurChaseActionsSynced++;
                    break;
                }
                case BossOp.MinotaurAttack:
                {
                    byte atk = r.ReadByte();
                    Vector3 pos = r.ReadVector3();
                    Quaternion rot = r.ReadQuaternionCompact();
                    byte targetPid = r.ReadByte();
                    Vector3 extraPt = r.ReadVector3();

                    Minotaur mn = eid.GetComponent<Minotaur>();
                    if (mn == null) break;
                    M_MnGetValues?.Invoke(mn, null);

                    EnemyTarget resolvedTarget = ResolveEnemyTargetForPlayer(targetPid);
                    if (resolvedTarget != null) eid.target = resolvedTarget;
                    SnapPose(st, pos, rot);
                    _bossActionUntil[st.NetId] = Time.realtimeSinceStartup + 1.1f;

                    switch (atk)
                    {
                        case 1: M_MnRam?.Invoke(mn, null); break;
                        case 2: M_MnHammerTantrum?.Invoke(mn, null); break;
                        case 3: mn.QuickTantrum(); break;
                        case 4: M_MnHammerSmash?.Invoke(mn, null); break;
                        case 5: M_MnMeatPool?.Invoke(mn, null); break;
                        case 6: M_MnMeatCloud?.Invoke(mn, null); break;
                        case 7: M_MnRamBonk?.Invoke(mn, new object[] { extraPt }); break;
                        case 8: mn.Death(); break;
                    }
                    MinotaurAttacksSynced++;
                    break;
                }
                case BossOp.MinotaurGotParried:
                {
                    byte subOp = r.Remaining > 0 ? r.ReadByte() : (byte)0;
                    Minotaur mn = eid.GetComponent<Minotaur>();
                    if (mn == null) break;
                    M_MnGetValues?.Invoke(mn, null);
                    ApplyMinotaurParryLocal(mn, subOp);
                    MinotaurParriesSynced++;
                    break;
                }
            }
        }
    }

    [HarmonyPatch(typeof(MinotaurChase), "Update")]
    internal static class Patch_MinotaurChase_Update
    {
        private static void Prefix(MinotaurChase __instance)
        {
            if (BossSyncManager.ShouldBlockClientAi(__instance))
                BossSyncManager.F_McCooldown(__instance) = 999f;
        }
    }

    [HarmonyPatch(typeof(MinotaurChase), "MeatThrow")]
    internal static class Patch_MinotaurChase_MeatThrow
    {
        private static bool Prefix(MinotaurChase __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(MinotaurChase __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurChaseAction(__instance, 1);
        }
    }

    [HarmonyPatch(typeof(MinotaurChase), "HandSwing")]
    internal static class Patch_MinotaurChase_HandSwing
    {
        private static bool Prefix(MinotaurChase __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(MinotaurChase __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurChaseAction(__instance, 2);
        }
    }

    [HarmonyPatch(typeof(MinotaurChase), "HammerSwing")]
    internal static class Patch_MinotaurChase_HammerSwing
    {
        private static bool Prefix(MinotaurChase __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(MinotaurChase __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurChaseAction(__instance, 3);
        }
    }

    [HarmonyPatch(typeof(MinotaurChase), "QuickHammer")]
    internal static class Patch_MinotaurChase_QuickHammer
    {
        private static bool Prefix(MinotaurChase __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(MinotaurChase __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurChaseAction(__instance, 4);
        }
    }

    [HarmonyPatch(typeof(MinotaurChase), "MeatThrowThrow")]
    internal static class Patch_MinotaurChase_MeatThrowThrow
    {
        private static bool Prefix(MinotaurChase __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(MinotaurChase __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
            {
                int idx = BossSyncManager.FindClosestTramIndex(__instance, __instance.transform.position);
                MpRuntime.Instance.Bosses?.HostMinotaurChaseAction(__instance, 5, idx);
            }
        }
    }

    [HarmonyPatch(typeof(MinotaurChase), "HammerImpact")]
    internal static class Patch_MinotaurChase_HammerImpact
    {
        private static readonly AccessTools.FieldRef<MinotaurChase, Transform> F_Hp =
            AccessTools.FieldRefAccess<MinotaurChase, Transform>("hammerPoint");

        private static bool Prefix(MinotaurChase __instance, out int __state)
        {
            __state = -1;
            if (BossSyncManager.ShouldBlockClientAi(__instance)) return false;
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && !__instance.intro)
            {
                Transform hp = F_Hp(__instance);
                if (hp != null) __state = BossSyncManager.FindClosestTramIndex(__instance, hp.position, 10f);
            }
            return true;
        }

        private static void Postfix(MinotaurChase __instance, bool __runOriginal, int __state)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurChaseAction(__instance, 6, __state);
        }
    }

    [HarmonyPatch(typeof(MinotaurChase), "IntroEnd")]
    internal static class Patch_MinotaurChase_IntroEnd
    {
        private static void Postfix(MinotaurChase __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurChaseAction(__instance, 7);
        }
    }

    [HarmonyPatch(typeof(MinotaurChase), nameof(MinotaurChase.Death))]
    internal static class Patch_MinotaurChase_Death
    {
        private static void Postfix(MinotaurChase __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurChaseAction(__instance, 8);
        }
    }

    [HarmonyPatch(typeof(MinotaurChase), "GetDragged")]
    internal static class Patch_MinotaurChase_GetDragged
    {
        private static void Postfix(MinotaurChase __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurChaseAction(__instance, 9);
        }
    }

    [HarmonyPatch(typeof(MinotaurChase), nameof(MinotaurChase.StopDragging))]
    internal static class Patch_MinotaurChase_StopDragging
    {
        private static void Postfix(MinotaurChase __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurChaseAction(__instance, 10);
        }
    }

    [HarmonyPatch(typeof(Minotaur), "SlowUpdate")]
    internal static class Patch_Minotaur_SlowUpdate
    {
        private static void Prefix(Minotaur __instance)
        {
            if (BossSyncManager.ShouldBlockClientAi(__instance))
            {
                BossSyncManager.F_MnCooldown(__instance) = 999f;
                BossSyncManager.F_MnRamCooldown(__instance) = 999f;
            }
        }
    }

    [HarmonyPatch(typeof(Minotaur), "Ram")]
    internal static class Patch_Minotaur_Ram
    {
        private static bool Prefix(Minotaur __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Minotaur __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurAttack(__instance, 1);
        }
    }

    [HarmonyPatch(typeof(Minotaur), "HammerTantrum")]
    internal static class Patch_Minotaur_HammerTantrum
    {
        private static bool Prefix(Minotaur __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Minotaur __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurAttack(__instance, 2);
        }
    }

    [HarmonyPatch(typeof(Minotaur), nameof(Minotaur.QuickTantrum))]
    internal static class Patch_Minotaur_QuickTantrum
    {
        private static bool Prefix(Minotaur __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Minotaur __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurAttack(__instance, 3);
        }
    }

    [HarmonyPatch(typeof(Minotaur), "HammerSmash")]
    internal static class Patch_Minotaur_HammerSmash
    {
        private static bool Prefix(Minotaur __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Minotaur __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurAttack(__instance, 4);
        }
    }

    [HarmonyPatch(typeof(Minotaur), "MeatPool")]
    internal static class Patch_Minotaur_MeatPool
    {
        private static bool Prefix(Minotaur __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Minotaur __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurAttack(__instance, 5);
        }
    }

    [HarmonyPatch(typeof(Minotaur), "MeatCloud")]
    internal static class Patch_Minotaur_MeatCloud
    {
        private static bool Prefix(Minotaur __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Minotaur __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurAttack(__instance, 6);
        }
    }

    [HarmonyPatch(typeof(Minotaur), "RamBonk")]
    internal static class Patch_Minotaur_RamBonk
    {
        private static bool Prefix(Minotaur __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Minotaur __instance, Vector3 point, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurAttack(__instance, 7, point);
        }
    }

    [HarmonyPatch(typeof(Minotaur), nameof(Minotaur.Death))]
    internal static class Patch_Minotaur_Death
    {
        private static void Postfix(Minotaur __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMinotaurAttack(__instance, 8);
        }
    }

    [HarmonyPatch(typeof(Minotaur), "GotParried")]
    internal static class Patch_Minotaur_GotParried
    {
        private static void Postfix(Minotaur __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
                MpRuntime.Instance.Bosses?.BroadcastMinotaurGotParried(__instance, 0);
        }
    }

    [HarmonyPatch(typeof(Minotaur), nameof(Minotaur.GotSlammed))]
    internal static class Patch_Minotaur_GotSlammed
    {
        private static void Postfix(Minotaur __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
                MpRuntime.Instance.Bosses?.BroadcastMinotaurGotParried(__instance, 1);
        }
    }
}
