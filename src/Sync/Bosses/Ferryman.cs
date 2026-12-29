using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ULTRAKILL.Enemy;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Players;
using UltrakillFullMP.Sync.World;
using UnityEngine;

namespace UltrakillFullMP.Sync.Enemies
{
    public sealed partial class BossSyncManager
    {
        private static readonly MethodInfo M_FmDownslam = AccessTools.Method(typeof(Ferryman), "Downslam");
        private static readonly MethodInfo M_FmBackstepAttack = AccessTools.Method(typeof(Ferryman), "BackstepAttack");
        private static readonly MethodInfo M_FmStinger = AccessTools.Method(typeof(Ferryman), "Stinger");
        private static readonly MethodInfo M_FmVault = AccessTools.Method(typeof(Ferryman), "Vault");
        private static readonly MethodInfo M_FmVaultSwing = AccessTools.Method(typeof(Ferryman), "VaultSwing");
        private static readonly MethodInfo M_FmKickCombo = AccessTools.Method(typeof(Ferryman), "KickCombo");
        private static readonly MethodInfo M_FmOarCombo = AccessTools.Method(typeof(Ferryman), "OarCombo");
        private static readonly MethodInfo M_FmUppercut = AccessTools.Method(typeof(Ferryman), "Uppercut");

        private static readonly AccessTools.FieldRef<Ferryman, GameObject> F_FmCurrentWindup =
            AccessTools.FieldRefAccess<Ferryman, GameObject>("currentWindup");
        private static readonly AccessTools.FieldRef<Ferryman, bool> F_FmLightningCancellable =
            AccessTools.FieldRefAccess<Ferryman, bool>("lightningCancellable");
        private static readonly AccessTools.FieldRef<Ferryman, EnemySimplifier> F_FmOarSimplifier =
            AccessTools.FieldRefAccess<Ferryman, EnemySimplifier>("oarSimplifier");
        private static readonly AccessTools.FieldRef<Ferryman, Material> F_FmOriginalOar =
            AccessTools.FieldRefAccess<Ferryman, Material>("originalOar");

        private static FerrymanFake FindFerrymanFake(ulong fakeId)
        {
            FerrymanFake[] all = UnityEngine.Object.FindObjectsOfType<FerrymanFake>(true);
            FerrymanFake fallback = null;
            for (int i = 0; i < all.Length; i++)
            {
                FerrymanFake f = all[i];
                if (f == null || StablePathId.IsInCheckpointTemplate(f.transform)) continue;
                if (fallback == null) fallback = f;
                if (fakeId != 0UL && StablePathId.Compute(f) == fakeId)
                    return f;
            }
            return fallback;
        }

        public void HostFerrymanPhaseChange(Ferryman fm, byte subOp = 0)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || fm == null) return;
            uint id = GetHostBossNetId(fm);
            if (id == 0u) return;
            Vector3 pos = fm.transform.position;
            Quaternion rot = fm.transform.rotation;
            FerrymanPhaseChangesSynced++;
            SendBossState(BossOp.FerrymanPhaseChange, id, w =>
            {
                w.WriteByte(subOp);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
            });
        }

        public void HostFerrymanAttack(Ferryman fm, byte attackId)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || fm == null) return;
            uint id = GetHostBossNetId(fm);
            if (id == 0u) return;
            Vector3 pos = fm.transform.position;
            Quaternion rot = fm.transform.rotation;
            byte targetPid = GetTargetPlayerIdForBoss(id);
            FerrymanAttacksSynced++;
            SendBossState(BossOp.FerrymanAttack, id, w =>
            {
                w.WriteByte(attackId);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
                w.WriteByte(targetPid);
            });
        }

        public void HostFerrymanLightning(Ferryman fm, byte subOp, bool boolArg, Vector3 pos)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || fm == null) return;
            uint id = GetHostBossNetId(fm);
            if (id == 0u) return;
            Quaternion rot = fm.transform.rotation;
            byte targetPid = GetTargetPlayerIdForBoss(id);
            FerrymanLightningsSynced++;
            SendBossState(BossOp.FerrymanLightning, id, w =>
            {
                w.WriteByte(subOp);
                w.WriteBool(boolArg);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
                w.WriteByte(targetPid);
            });
        }

        public void BroadcastFerrymanGotParried(Ferryman fm)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || fm == null) return;
            EnemyIdentifier eid = fm.GetComponent<EnemyIdentifier>();
            if (eid == null || MpRuntime.Instance?.Enemies == null) return;
            if (!MpRuntime.Instance.Enemies.ByEid.TryGetValue(eid, out EnemyNetState st) || st == null || st.NetId == 0u)
                return;
            uint netId = st.NetId;
            FerrymanParriesSynced++;
            BossEventsSent++;
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.FerrymanGotParried);
                    w.WriteUInt(netId);
                });
            }
            else
            {
                _session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.FerrymanGotParried);
                    w.WriteUInt(netId);
                });
            }
        }

        private ulong _lastFerrymanFakeId;
        private byte _lastFerrymanFakeSubOp = 255;

        public void ResetFerrymanSceneState()
        {
            _lastFerrymanFakeId = 0UL;
            _lastFerrymanFakeSubOp = 255;
        }

        public void SendFerrymanStateSnapshotToPeer(byte peerId)
        {
            if (!_session.IsHost || _lastFerrymanFakeSubOp == 255) return;
            ulong fid = _lastFerrymanFakeId;
            byte sop = _lastFerrymanFakeSubOp;
            _session.SendPacket(peerId, PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte((byte)BossOp.FerrymanFakeEvent);
                w.WriteUInt(0u);
                w.WriteULong(fid);
                w.WriteByte(sop);
            });
        }

        public void SendFerrymanFakeEvent(FerrymanFake fake, byte subOp)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || fake == null) return;
            ulong fakeId = StablePathId.Compute(fake);
            _lastFerrymanFakeId = fakeId;
            _lastFerrymanFakeSubOp = subOp;
            FerrymanFakeEventsSynced++;
            BossEventsSent++;
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.FerrymanFakeEvent);
                    w.WriteUInt(0u);
                    w.WriteULong(fakeId);
                    w.WriteByte(subOp);
                });
            }
            else
            {
                _session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.FerrymanFakeEvent);
                    w.WriteUInt(0u);
                    w.WriteULong(fakeId);
                    w.WriteByte(subOp);
                });
            }
        }

        private void ApplyFerrymanFakeEvent(ulong fakeId, byte subOp)
        {
            _lastFerrymanFakeId = fakeId;
            _lastFerrymanFakeSubOp = subOp;
            if (SessionManager.IsActiveSceneLoadingOrNonLevel()) return;
            FerrymanFake fake = FindFerrymanFake(fakeId);
            if (fake == null) return;
            using (SyncScope.EnterRemote())
            {
                if (!fake.gameObject.activeInHierarchy)
                    DoorAndArenaSync.WakeTransformChain(fake.transform);
                switch (subOp)
                {
                    case 0:
                        fake.CoinCatch();
                        break;
                    case 1:
                        fake.StartFight();
                        break;
                    case 2:
                        fake.OnLand();
                        break;
                }
            }
        }

        private void ApplyFerrymanOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            Ferryman fm = eid.GetComponent<Ferryman>();
            if (fm == null || eid.dead) return;

            switch (op)
            {
                case BossOp.FerrymanPhaseChange:
                {
                    byte subOp = r.Remaining > 0 ? r.ReadByte() : (byte)0;
                    if (r.Remaining >= 16)
                    {
                        Vector3 pos = r.ReadVector3();
                        Quaternion rot = r.ReadQuaternionCompact();
                        SnapPose(st, pos, rot);
                    }
                    if (subOp == 0) fm.PhaseChange();
                    else if (subOp == 1) fm.EndPhaseChange();
                    FerrymanPhaseChangesSynced++;
                    break;
                }
                case BossOp.FerrymanAttack:
                {
                    byte atk = r.ReadByte();
                    Vector3 pos = r.ReadVector3();
                    Quaternion rot = r.ReadQuaternionCompact();
                    byte targetPid = r.ReadByte();
                    EnemyTarget resolvedTarget = ResolveEnemyTargetForPlayer(targetPid);
                    if (resolvedTarget != null) eid.target = resolvedTarget;
                    SnapPose(st, pos, rot);
                    _bossActionUntil[st.NetId] = Time.realtimeSinceStartup + 0.9f;
                    switch (atk)
                    {
                        case 1: M_FmDownslam?.Invoke(fm, null); break;
                        case 2: M_FmBackstepAttack?.Invoke(fm, null); break;
                        case 3: M_FmStinger?.Invoke(fm, null); break;
                        case 4: M_FmVault?.Invoke(fm, null); break;
                        case 5: M_FmVaultSwing?.Invoke(fm, null); break;
                        case 6: M_FmKickCombo?.Invoke(fm, null); break;
                        case 7: M_FmOarCombo?.Invoke(fm, null); break;
                        case 8: M_FmUppercut?.Invoke(fm, null); break;
                        case 9:
                            fm.Roll(false);
                            fm.transform.rotation = rot;
                            break;
                        case 10:
                            fm.Knockdown();
                            break;
                    }
                    FerrymanAttacksSynced++;
                    break;
                }
                case BossOp.FerrymanLightning:
                {
                    byte subOp = r.ReadByte();
                    bool boolArg = r.ReadBool();
                    Vector3 pos = r.ReadVector3();
                    Quaternion rot = r.ReadQuaternionCompact();
                    byte targetPid = r.ReadByte();
                    EnemyTarget resolvedTarget = ResolveEnemyTargetForPlayer(targetPid);
                    if (resolvedTarget != null) eid.target = resolvedTarget;

                    switch (subOp)
                    {
                        case 0: // LightningBolt(quick)
                            SnapPose(st, pos, rot);
                            _bossActionUntil[st.NetId] = Time.realtimeSinceStartup + 1.2f;
                            fm.LightningBolt(boolArg);
                            break;
                        case 1: // LightningBoltWindup(quick)
                        {
                            fm.LightningBoltWindup(boolArg ? 1 : 0);
                            GameObject windup = F_FmCurrentWindup(fm);
                            if (windup != null)
                            {
                                windup.transform.position = pos;
                                if (resolvedTarget != null && resolvedTarget.targetTransform != null)
                                {
                                    Follow[] follows = windup.GetComponents<Follow>();
                                    for (int i = 0; i < follows.Length; i++)
                                        follows[i].target = resolvedTarget.targetTransform;
                                }
                            }
                            break;
                        }
                        case 2: // LightningBoltWindupOver
                        {
                            GameObject windup = F_FmCurrentWindup(fm);
                            if (windup != null)
                                windup.transform.position = pos;
                            fm.LightningBoltWindupOver();
                            break;
                        }
                        case 3: // SpawnLightningBolt(pos, safeForPlayer)
                        {
                            fm.SpawnLightningBolt(pos, boolArg);
                            GameObject windup = F_FmCurrentWindup(fm);
                            if (windup != null)
                            {
                                UnityEngine.Object.Destroy(windup);
                                F_FmCurrentWindup(fm) = null;
                            }
                            F_FmLightningCancellable(fm) = false;
                            break;
                        }
                        case 4: // CancelLightningBolt
                            fm.CancelLightningBolt();
                            break;
                    }
                    FerrymanLightningsSynced++;
                    break;
                }
                case BossOp.FerrymanGotParried:
                {
                    fm.GotParried();
                    EnemySimplifier oarSimp = F_FmOarSimplifier(fm);
                    Material origOar = F_FmOriginalOar(fm);
                    if (oarSimp != null && origOar != null)
                        oarSimp.ChangeMaterialNew(EnemySimplifier.MaterialState.normal, origOar);
                    FerrymanParriesSynced++;
                    break;
                }
            }
        }
    }

    [HarmonyPatch(typeof(Ferryman), "AttackCheck")]
    internal static class Patch_Ferryman_AttackCheck
    {
        private static bool Prefix(Ferryman __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(Ferryman), "Downslam")]
    internal static class Patch_Ferryman_Downslam
    {
        private static void Postfix(Ferryman __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostFerrymanAttack(__instance, 1);
        }
    }

    [HarmonyPatch(typeof(Ferryman), "BackstepAttack")]
    internal static class Patch_Ferryman_BackstepAttack
    {
        private static void Postfix(Ferryman __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostFerrymanAttack(__instance, 2);
        }
    }

    [HarmonyPatch(typeof(Ferryman), "Stinger")]
    internal static class Patch_Ferryman_Stinger
    {
        private static void Postfix(Ferryman __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostFerrymanAttack(__instance, 3);
        }
    }

    [HarmonyPatch(typeof(Ferryman), "Vault")]
    internal static class Patch_Ferryman_Vault
    {
        private static void Postfix(Ferryman __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostFerrymanAttack(__instance, 4);
        }
    }

    [HarmonyPatch(typeof(Ferryman), "VaultSwing")]
    internal static class Patch_Ferryman_VaultSwing
    {
        private static void Postfix(Ferryman __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostFerrymanAttack(__instance, 5);
        }
    }

    [HarmonyPatch(typeof(Ferryman), "KickCombo")]
    internal static class Patch_Ferryman_KickCombo
    {
        private static void Postfix(Ferryman __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostFerrymanAttack(__instance, 6);
        }
    }

    [HarmonyPatch(typeof(Ferryman), "OarCombo")]
    internal static class Patch_Ferryman_OarCombo
    {
        private static void Postfix(Ferryman __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostFerrymanAttack(__instance, 7);
        }
    }

    [HarmonyPatch(typeof(Ferryman), "Uppercut")]
    internal static class Patch_Ferryman_Uppercut
    {
        private static void Postfix(Ferryman __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostFerrymanAttack(__instance, 8);
        }
    }

    [HarmonyPatch(typeof(Ferryman), nameof(Ferryman.Roll))]
    internal static class Patch_Ferryman_Roll
    {
        private static void Postfix(Ferryman __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostFerrymanAttack(__instance, 9);
        }
    }

    [HarmonyPatch(typeof(Ferryman), nameof(Ferryman.Knockdown))]
    internal static class Patch_Ferryman_Knockdown
    {
        private static void Postfix(Ferryman __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostFerrymanAttack(__instance, 10);
        }
    }

    [HarmonyPatch(typeof(Ferryman), nameof(Ferryman.PhaseChange))]
    internal static class Patch_Ferryman_PhaseChange
    {
        private static bool Prefix(Ferryman __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);

        private static void Postfix(Ferryman __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostFerrymanPhaseChange(__instance, 0);
        }
    }

    [HarmonyPatch(typeof(Ferryman), nameof(Ferryman.EndPhaseChange))]
    internal static class Patch_Ferryman_EndPhaseChange
    {
        private static bool Prefix(Ferryman __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);

        private static void Postfix(Ferryman __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostFerrymanPhaseChange(__instance, 1);
        }
    }

    [HarmonyPatch(typeof(Ferryman), nameof(Ferryman.LightningBolt))]
    internal static class Patch_Ferryman_LightningBolt
    {
        private static bool Prefix(Ferryman __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);

        private static void Postfix(Ferryman __instance, bool quick, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostFerrymanLightning(__instance, 0, quick, __instance.transform.position);
        }
    }

    [HarmonyPatch(typeof(Ferryman), nameof(Ferryman.LightningBoltWindup))]
    internal static class Patch_Ferryman_LightningBoltWindup
    {
        private static readonly AccessTools.FieldRef<Ferryman, GameObject> F_Windup =
            AccessTools.FieldRefAccess<Ferryman, GameObject>("currentWindup");

        private static bool Prefix(Ferryman __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);

        private static void Postfix(Ferryman __instance, int quick, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
            {
                GameObject w = F_Windup(__instance);
                Vector3 pos = w != null ? w.transform.position : __instance.transform.position;
                MpRuntime.Instance.Bosses?.HostFerrymanLightning(__instance, 1, quick != 0, pos);
            }
        }
    }

    [HarmonyPatch(typeof(Ferryman), nameof(Ferryman.LightningBoltWindupOver))]
    internal static class Patch_Ferryman_LightningBoltWindupOver
    {
        private static readonly AccessTools.FieldRef<Ferryman, GameObject> F_Windup =
            AccessTools.FieldRefAccess<Ferryman, GameObject>("currentWindup");

        private static bool Prefix(Ferryman __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);

        private static void Postfix(Ferryman __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
            {
                GameObject w = F_Windup(__instance);
                Vector3 pos = w != null ? w.transform.position : __instance.transform.position;
                MpRuntime.Instance.Bosses?.HostFerrymanLightning(__instance, 2, false, pos);
            }
        }
    }

    [HarmonyPatch(typeof(Ferryman), nameof(Ferryman.LightningBoltStrike))]
    internal static class Patch_Ferryman_LightningBoltStrike
    {
        private static bool Prefix(Ferryman __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(Ferryman), nameof(Ferryman.SpawnLightningBolt))]
    internal static class Patch_Ferryman_SpawnLightningBolt
    {
        private static void Postfix(Ferryman __instance, Vector3 position, bool safeForPlayer)
        {
            if (safeForPlayer) return; // Parry lightning is synced via FerrymanGotParried
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostFerrymanLightning(__instance, 3, false, position);
        }
    }

    [HarmonyPatch(typeof(Ferryman), nameof(Ferryman.CancelLightningBolt))]
    internal static class Patch_Ferryman_CancelLightningBolt
    {
        private static bool Prefix(Ferryman __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);

        private static void Postfix(Ferryman __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostFerrymanLightning(__instance, 4, false, Vector3.zero);
        }
    }

    [HarmonyPatch(typeof(Ferryman), nameof(Ferryman.GotParried))]
    internal static class Patch_Ferryman_GotParried
    {
        private static void Postfix(Ferryman __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
                MpRuntime.Instance.Bosses?.BroadcastFerrymanGotParried(__instance);
        }
    }

    [HarmonyPatch(typeof(FerrymanFake), nameof(FerrymanFake.CoinCatch))]
    internal static class Patch_FerrymanFake_CoinCatch
    {
        private static void Postfix(FerrymanFake __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
                MpRuntime.Instance.Bosses?.SendFerrymanFakeEvent(__instance, 0);
        }
    }

    [HarmonyPatch(typeof(FerrymanFake), nameof(FerrymanFake.StartFight))]
    internal static class Patch_FerrymanFake_StartFight
    {
        private static void Postfix(FerrymanFake __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
                MpRuntime.Instance.Bosses?.SendFerrymanFakeEvent(__instance, 1);
        }
    }

    [HarmonyPatch(typeof(FerrymanFake), nameof(FerrymanFake.OnLand))]
    internal static class Patch_FerrymanFake_OnLand
    {
        private static void Prefix(FerrymanFake __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.SendFerrymanFakeEvent(__instance, 2);
        }
    }
}
