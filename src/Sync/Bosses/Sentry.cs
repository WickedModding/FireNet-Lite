using System.Reflection;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Enemies
{
    public sealed partial class BossSyncManager
    {
        internal static readonly AccessTools.FieldRef<Turret, float> F_TurCooldown =
            AccessTools.FieldRefAccess<Turret, float>("cooldown");
        internal static readonly AccessTools.FieldRef<Turret, float> F_TurKickCooldown =
            AccessTools.FieldRefAccess<Turret, float>("kickCooldown");
        internal static readonly AccessTools.FieldRef<Turret, Animator> F_TurAnim =
            AccessTools.FieldRefAccess<Turret, Animator>("anim");
        internal static readonly AccessTools.FieldRef<Turret, Quaternion> F_TurShootRot =
            AccessTools.FieldRefAccess<Turret, Quaternion>("shootRotation");

        private static readonly MethodInfo M_TurStart = AccessTools.Method(typeof(Turret), "Start");
        private static readonly MethodInfo M_TurStartWindup = AccessTools.Method(typeof(Turret), "StartWindup");
        private static readonly MethodInfo M_TurStartAiming = AccessTools.Method(typeof(Turret), "StartAiming");
        private static readonly MethodInfo M_TurShoot = AccessTools.Method(typeof(Turret), "Shoot");
        private static readonly MethodInfo M_TurKick = AccessTools.Method(typeof(Turret), "Kick");

        public void HostSentryAction(Turret tur, byte subOp, byte flags = 0, Quaternion rot = default)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || tur == null) return;
            uint id = GetHostBossNetId(tur);
            if (id == 0u) return;
            byte targetPid = GetTargetPlayerIdForBoss(id);
            SentryActionsSynced++;
            SendBossState(BossOp.SentryAction, id, w =>
            {
                w.WriteByte(subOp);
                w.WriteByte(targetPid);
                w.WriteByte(flags);
                w.WriteQuaternionCompact(rot == default ? tur.transform.rotation : rot);
            });
        }

        public void SendSentryBidirectional(Turret tur, byte subOp)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || tur == null || MpRuntime.Instance?.Enemies == null) return;
            EnemyIdentifier eid = tur.GetComponent<EnemyIdentifier>();
            if (eid == null) return;
            uint id = 0u;
            if (MpRuntime.Instance.Enemies.ByEid.TryGetValue(eid, out var st) && st != null) id = st.NetId;
            else if (_session.IsHost) id = GetHostBossNetId(tur);
            if (id == 0u) return;

            byte targetPid = GetTargetPlayerIdForBoss(id);
            SentryActionsSynced++;
            BossEventsSent++;
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.SentryAction);
                    w.WriteUInt(id);
                    w.WriteByte(subOp);
                    w.WriteByte(targetPid);
                    w.WriteByte(0);
                    w.WriteQuaternionCompact(tur.transform.rotation);
                });
            }
            else
            {
                _session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.SentryAction);
                    w.WriteUInt(id);
                    w.WriteByte(subOp);
                    w.WriteByte(targetPid);
                    w.WriteByte(0);
                    w.WriteQuaternionCompact(tur.transform.rotation);
                });
            }
        }

        private void ApplySentryOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            byte subOp = r.ReadByte();
            byte targetPid = r.ReadByte();
            byte flags = r.ReadByte();
            Quaternion rot = r.ReadQuaternionCompact();

            Turret tur = eid != null ? eid.GetComponent<Turret>() : null;
            if (tur == null || eid.dead) return;
            if (F_TurAnim(tur) == null) M_TurStart?.Invoke(tur, null);

            EnemyTarget resolvedTarget = ResolveEnemyTargetForPlayer(targetPid);
            if (resolvedTarget != null) eid.target = resolvedTarget;

            switch (subOp)
            {
                case 0: // StartWindup
                    M_TurStartWindup?.Invoke(tur, null);
                    break;
                case 1: // StartAiming
                    M_TurStartAiming?.Invoke(tur, null);
                    break;
                case 2: // Shoot
                    F_TurShootRot(tur) = rot;
                    M_TurShoot?.Invoke(tur, null);
                    break;
                case 3: // CancelAim
                    tur.CancelAim(flags != 0);
                    break;
                case 4: // Kick
                    M_TurKick?.Invoke(tur, null);
                    break;
                case 5: // Interrupt (bidirectional)
                    tur.Interrupt();
                    break;
                case 6: // Unlodge (bidirectional)
                    tur.Unlodge();
                    break;
            }
            SentryActionsSynced++;
        }
    }

    [HarmonyPatch(typeof(Turret), "Update")]
    internal static class Patch_Turret_Update
    {
        private static void Prefix(Turret __instance)
        {
            if (BossSyncManager.ShouldBlockClientAi(__instance))
            {
                BossSyncManager.F_TurCooldown(__instance) = 999f;
                BossSyncManager.F_TurKickCooldown(__instance) = 999f;
            }
        }
    }

    [HarmonyPatch(typeof(Turret), "StartWindup")]
    internal static class Patch_Turret_StartWindup
    {
        private static bool Prefix(Turret __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Turret __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostSentryAction(__instance, 0);
        }
    }

    [HarmonyPatch(typeof(Turret), "StartAiming")]
    internal static class Patch_Turret_StartAiming
    {
        private static bool Prefix(Turret __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Turret __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostSentryAction(__instance, 1);
        }
    }

    [HarmonyPatch(typeof(Turret), "Shoot")]
    internal static class Patch_Turret_Shoot
    {
        private static bool Prefix(Turret __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Turret __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostSentryAction(__instance, 2, 0, BossSyncManager.F_TurShootRot(__instance));
        }
    }

    [HarmonyPatch(typeof(Turret), nameof(Turret.CancelAim))]
    internal static class Patch_Turret_CancelAim
    {
        private static void Postfix(Turret __instance, bool instant)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostSentryAction(__instance, 3, (byte)(instant ? 1 : 0));
        }
    }

    [HarmonyPatch(typeof(Turret), "Kick")]
    internal static class Patch_Turret_Kick
    {
        private static bool Prefix(Turret __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Turret __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostSentryAction(__instance, 4);
        }
    }

    [HarmonyPatch(typeof(Turret), nameof(Turret.Interrupt))]
    internal static class Patch_Turret_Interrupt
    {
        private static void Postfix(Turret __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
                MpRuntime.Instance.Bosses?.SendSentryBidirectional(__instance, 5);
        }
    }

    [HarmonyPatch(typeof(Turret), nameof(Turret.Unlodge))]
    internal static class Patch_Turret_Unlodge
    {
        private static void Postfix(Turret __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
                MpRuntime.Instance.Bosses?.SendSentryBidirectional(__instance, 6);
        }
    }
}
