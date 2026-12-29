using System.Reflection;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Enemies
{
    public sealed partial class BossSyncManager
    {
        internal static readonly AccessTools.FieldRef<Guttertank, float> F_GtShootCooldown =
            AccessTools.FieldRefAccess<Guttertank, float>("shootCooldown");
        internal static readonly AccessTools.FieldRef<Guttertank, float> F_GtMineCooldown =
            AccessTools.FieldRefAccess<Guttertank, float>("mineCooldown");
        internal static readonly AccessTools.FieldRef<Guttertank, float> F_GtPunchCooldown =
            AccessTools.FieldRefAccess<Guttertank, float>("punchCooldown");
        internal static readonly AccessTools.FieldRef<Guttertank, Vector3> F_GtOverrideTargetPos =
            AccessTools.FieldRefAccess<Guttertank, Vector3>("overrideTargetPosition");
        internal static readonly AccessTools.FieldRef<Guttertank, bool> F_GtOverrideTarget =
            AccessTools.FieldRefAccess<Guttertank, bool>("overrideTarget");

        private static readonly MethodInfo M_GtGetValues = AccessTools.Method(typeof(Guttertank), "GetValues");
        private static readonly MethodInfo M_GtPrepMine = AccessTools.Method(typeof(Guttertank), "PrepMine");
        private static readonly MethodInfo M_GtPlaceMine = AccessTools.Method(typeof(Guttertank), "PlaceMine");
        private static readonly MethodInfo M_GtPrepRocket = AccessTools.Method(typeof(Guttertank), "PrepRocket");
        private static readonly MethodInfo M_GtFireRocket = AccessTools.Method(typeof(Guttertank), "FireRocket");
        private static readonly MethodInfo M_GtPunch = AccessTools.Method(typeof(Guttertank), "Punch");
        private static readonly MethodInfo M_GtGotParried = AccessTools.Method(typeof(Guttertank), "GotParried");

        public void HostGuttertankAction(Guttertank gt, byte subOp, Vector3 vecArg = default)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || gt == null) return;
            uint id = GetHostBossNetId(gt);
            if (id == 0u) return;
            byte targetPid = GetTargetPlayerIdForBoss(id);
            GuttertankActionsSynced++;
            SendBossState(BossOp.GuttertankAction, id, w =>
            {
                w.WriteByte(subOp);
                w.WriteByte(targetPid);
                w.WriteVector3(vecArg);
                w.WriteQuaternionCompact(gt.transform.rotation);
            });
        }

        public void SendGuttertankParry(Guttertank gt)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || gt == null || MpRuntime.Instance?.Enemies == null) return;
            EnemyIdentifier eid = gt.GetComponent<EnemyIdentifier>();
            if (eid == null) return;
            uint id = 0u;
            if (MpRuntime.Instance.Enemies.ByEid.TryGetValue(eid, out var st) && st != null) id = st.NetId;
            else if (_session.IsHost) id = GetHostBossNetId(gt);
            if (id == 0u) return;

            byte targetPid = GetTargetPlayerIdForBoss(id);
            GuttertankActionsSynced++;
            BossEventsSent++;
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.GuttertankAction);
                    w.WriteUInt(id);
                    w.WriteByte(5);
                    w.WriteByte(targetPid);
                    w.WriteVector3(gt.transform.position);
                    w.WriteQuaternionCompact(gt.transform.rotation);
                });
            }
            else
            {
                _session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.GuttertankAction);
                    w.WriteUInt(id);
                    w.WriteByte(5);
                    w.WriteByte(targetPid);
                    w.WriteVector3(gt.transform.position);
                    w.WriteQuaternionCompact(gt.transform.rotation);
                });
            }
        }

        private void ApplyGuttertankOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            byte subOp = r.ReadByte();
            byte targetPid = r.ReadByte();
            Vector3 vecArg = r.ReadVector3();
            Quaternion rot = r.ReadQuaternionCompact();

            Guttertank gt = eid != null ? eid.GetComponent<Guttertank>() : null;
            if (gt == null || eid.dead) return;
            M_GtGetValues?.Invoke(gt, null);

            EnemyTarget resolvedTarget = ResolveEnemyTargetForPlayer(targetPid);
            if (resolvedTarget != null) eid.target = resolvedTarget;

            switch (subOp)
            {
                case 0: // PrepMine
                    M_GtPrepMine?.Invoke(gt, null);
                    break;
                case 1: // PlaceMine
                    gt.transform.SetPositionAndRotation(vecArg, rot);
                    M_GtPlaceMine?.Invoke(gt, null);
                    break;
                case 2: // PrepRocket
                    M_GtPrepRocket?.Invoke(gt, null);
                    break;
                case 3: // FireRocket
                    F_GtOverrideTarget(gt) = true;
                    F_GtOverrideTargetPos(gt) = vecArg;
                    M_GtFireRocket?.Invoke(gt, null);
                    break;
                case 4: // Punch
                    M_GtPunch?.Invoke(gt, null);
                    break;
                case 5: // GotParried (bidirectional)
                    M_GtGotParried?.Invoke(gt, null);
                    break;
            }
            GuttertankActionsSynced++;
        }
    }

    [HarmonyPatch(typeof(Guttertank), "Update")]
    internal static class Patch_Guttertank_Update
    {
        private static void Prefix(Guttertank __instance)
        {
            if (BossSyncManager.ShouldBlockClientAi(__instance))
            {
                BossSyncManager.F_GtShootCooldown(__instance) = 999f;
                BossSyncManager.F_GtMineCooldown(__instance) = 999f;
                BossSyncManager.F_GtPunchCooldown(__instance) = 999f;
            }
        }
    }

    [HarmonyPatch(typeof(Guttertank), "PrepMine")]
    internal static class Patch_Guttertank_PrepMine
    {
        private static bool Prefix(Guttertank __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Guttertank __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostGuttertankAction(__instance, 0);
        }
    }

    [HarmonyPatch(typeof(Guttertank), "PlaceMine")]
    internal static class Patch_Guttertank_PlaceMine
    {
        private static bool Prefix(Guttertank __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Guttertank __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostGuttertankAction(__instance, 1, __instance.transform.position);
        }
    }

    [HarmonyPatch(typeof(Guttertank), "PrepRocket")]
    internal static class Patch_Guttertank_PrepRocket
    {
        private static bool Prefix(Guttertank __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Guttertank __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostGuttertankAction(__instance, 2);
        }
    }

    [HarmonyPatch(typeof(Guttertank), "FireRocket")]
    internal static class Patch_Guttertank_FireRocket
    {
        private static bool Prefix(Guttertank __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Guttertank __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostGuttertankAction(__instance, 3, BossSyncManager.F_GtOverrideTargetPos(__instance));
        }
    }

    [HarmonyPatch(typeof(Guttertank), "Punch")]
    internal static class Patch_Guttertank_Punch
    {
        private static bool Prefix(Guttertank __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Guttertank __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostGuttertankAction(__instance, 4);
        }
    }

    [HarmonyPatch(typeof(Guttertank), "GotParried")]
    internal static class Patch_Guttertank_GotParried
    {
        private static void Postfix(Guttertank __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
                MpRuntime.Instance.Bosses?.SendGuttertankParry(__instance);
        }
    }
}
