using System.Reflection;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Enemies
{
    public sealed partial class BossSyncManager
    {
        internal static readonly AccessTools.FieldRef<Mindflayer, float> F_MfOutOfSight =
            AccessTools.FieldRefAccess<Mindflayer, float>("outOfSightTime");
        internal static readonly AccessTools.FieldRef<Mindflayer, float> F_MfTimeSinceMelee =
            AccessTools.FieldRefAccess<Mindflayer, float>("timeSinceMelee");
        internal static readonly AccessTools.FieldRef<Mindflayer, float> F_MfSpawnDelay =
            AccessTools.FieldRefAccess<Mindflayer, float>("spawnAttackDelay");
        internal static readonly AccessTools.FieldRef<Mindflayer, float> F_MfDecoyThreshold =
            AccessTools.FieldRefAccess<Mindflayer, float>("decoyThreshold");
        internal static readonly AccessTools.FieldRef<Mindflayer, Vector3> F_MfOverrideTarget =
            AccessTools.FieldRefAccess<Mindflayer, Vector3>("overrideTarget");
        internal static readonly AccessTools.FieldRef<Mindflayer, float> F_MfBeamDistance =
            AccessTools.FieldRefAccess<Mindflayer, float>("beamDistance");

        private static readonly MethodInfo M_MfHoming = AccessTools.Method(typeof(Mindflayer), "HomingAttack");
        private static readonly MethodInfo M_MfBeam = AccessTools.Method(typeof(Mindflayer), "BeamAttack");
        private static readonly MethodInfo M_MfMelee = AccessTools.Method(typeof(Mindflayer), "MeleeAttack");
        private static readonly MethodInfo M_MfStopBeam = AccessTools.Method(typeof(Mindflayer), "StopBeam");

        public void HostMindflayerTeleport(Mindflayer mf, Vector3 targetPos)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || mf == null) return;
            uint id = GetHostBossNetId(mf);
            if (id == 0u) return;
            MindflayerActionsSynced++;
            SendBossState(BossOp.MindflayerTeleport, id, w =>
            {
                w.WriteVector3(targetPos);
                w.WriteQuaternionCompact(mf.transform.rotation);
            });
        }

        public void HostMindflayerAction(Mindflayer mf, byte subOp, Vector3 vecArg = default, float floatArg = 0f)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || mf == null) return;
            uint id = GetHostBossNetId(mf);
            if (id == 0u) return;
            byte targetPid = GetTargetPlayerIdForBoss(id);
            MindflayerActionsSynced++;
            SendBossState(BossOp.MindflayerAction, id, w =>
            {
                w.WriteByte(subOp);
                w.WriteByte(targetPid);
                w.WriteVector3(vecArg);
                w.WriteFloat(floatArg);
            });
        }

        private void ApplyMindflayerOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            if (op == BossOp.MindflayerTeleport)
            {
                Vector3 pos = r.ReadVector3();
                Quaternion rot = r.ReadQuaternionCompact();
                Mindflayer mf = eid != null ? eid.GetComponent<Mindflayer>() : null;
                if (mf == null) return;
                mf.TeleportTo(pos);
                SnapPose(st, pos, rot);
                MindflayerActionsSynced++;
                return;
            }

            byte subOp = r.ReadByte();
            byte targetPid = r.ReadByte();
            Vector3 vecArg = r.ReadVector3();
            float floatArg = r.ReadFloat();

            Mindflayer m = eid != null ? eid.GetComponent<Mindflayer>() : null;
            if (m == null) return;
            if (eid.dead && subOp != 7 && subOp != 8) return;

            EnemyTarget resolvedTarget = ResolveEnemyTargetForPlayer(targetPid);
            if (resolvedTarget != null) eid.target = resolvedTarget;

            switch (subOp)
            {
                case 0:
                    M_MfHoming?.Invoke(m, null);
                    break;
                case 1:
                    M_MfBeam?.Invoke(m, null);
                    break;
                case 2:
                    M_MfMelee?.Invoke(m, null);
                    break;
                case 3:
                    F_MfOverrideTarget(m) = vecArg;
                    m.LockTarget();
                    F_MfOverrideTarget(m) = vecArg;
                    break;
                case 4:
                    F_MfOverrideTarget(m) = vecArg;
                    m.StartBeam();
                    F_MfOverrideTarget(m) = vecArg;
                    if (floatArg > 0f) F_MfBeamDistance(m) = floatArg;
                    break;
                case 5:
                    m.ShootProjectiles();
                    break;
                case 6:
                    m.Enrage();
                    break;
                case 7:
                    m.DeadLaunch(vecArg);
                    break;
                case 8:
                    if (!m.dying) m.Death();
                    break;
                case 9:
                    M_MfStopBeam?.Invoke(m, null);
                    break;
            }
            MindflayerActionsSynced++;
        }
    }

    [HarmonyPatch(typeof(Mindflayer), "Update")]
    internal static class Patch_Mindflayer_Update
    {
        private static void Prefix(Mindflayer __instance)
        {
            if (BossSyncManager.ShouldBlockClientAi(__instance))
            {
                __instance.cooldown = 999f;
                BossSyncManager.F_MfOutOfSight(__instance) = 0f;
                BossSyncManager.F_MfTimeSinceMelee(__instance) = 0f;
                BossSyncManager.F_MfSpawnDelay(__instance) = 999f;
                BossSyncManager.F_MfDecoyThreshold(__instance) = -9999f;
            }
        }
    }

    [HarmonyPatch(typeof(Mindflayer), nameof(Mindflayer.Teleport))]
    internal static class Patch_Mindflayer_Teleport
    {
        private static bool Prefix(Mindflayer __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(Mindflayer), nameof(Mindflayer.HighDifficultyTeleport))]
    internal static class Patch_Mindflayer_HighDifficultyTeleport
    {
        private static bool Prefix(Mindflayer __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(Mindflayer), nameof(Mindflayer.MeleeTeleport))]
    internal static class Patch_Mindflayer_MeleeTeleport
    {
        private static bool Prefix(Mindflayer __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(Mindflayer), nameof(Mindflayer.TeleportTo))]
    internal static class Patch_Mindflayer_TeleportTo
    {
        private static void Postfix(Mindflayer __instance, Vector3 targetPosition)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMindflayerTeleport(__instance, targetPosition);
        }
    }

    [HarmonyPatch(typeof(Mindflayer), "HomingAttack")]
    internal static class Patch_Mindflayer_HomingAttack
    {
        private static bool Prefix(Mindflayer __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Mindflayer __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMindflayerAction(__instance, 0);
        }
    }

    [HarmonyPatch(typeof(Mindflayer), "BeamAttack")]
    internal static class Patch_Mindflayer_BeamAttack
    {
        private static bool Prefix(Mindflayer __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Mindflayer __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMindflayerAction(__instance, 1);
        }
    }

    [HarmonyPatch(typeof(Mindflayer), "MeleeAttack")]
    internal static class Patch_Mindflayer_MeleeAttack
    {
        private static bool Prefix(Mindflayer __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Mindflayer __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMindflayerAction(__instance, 2);
        }
    }

    [HarmonyPatch(typeof(Mindflayer), nameof(Mindflayer.LockTarget))]
    internal static class Patch_Mindflayer_LockTarget
    {
        private static bool Prefix(Mindflayer __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Mindflayer __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMindflayerAction(__instance, 3, BossSyncManager.F_MfOverrideTarget(__instance));
        }
    }

    [HarmonyPatch(typeof(Mindflayer), nameof(Mindflayer.StartBeam))]
    internal static class Patch_Mindflayer_StartBeam
    {
        private static bool Prefix(Mindflayer __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Mindflayer __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMindflayerAction(__instance, 4, BossSyncManager.F_MfOverrideTarget(__instance), BossSyncManager.F_MfBeamDistance(__instance));
        }
    }

    [HarmonyPatch(typeof(Mindflayer), nameof(Mindflayer.ShootProjectiles))]
    internal static class Patch_Mindflayer_ShootProjectiles
    {
        private static bool Prefix(Mindflayer __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Mindflayer __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMindflayerAction(__instance, 5);
        }
    }

    [HarmonyPatch(typeof(Mindflayer), nameof(Mindflayer.Enrage))]
    internal static class Patch_Mindflayer_Enrage
    {
        private static bool Prefix(Mindflayer __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Mindflayer __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMindflayerAction(__instance, 6);
        }
    }

    [HarmonyPatch(typeof(Mindflayer), nameof(Mindflayer.DeadLaunch))]
    internal static class Patch_Mindflayer_DeadLaunch
    {
        private static bool Prefix(Mindflayer __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Mindflayer __instance, bool __runOriginal, Vector3 direction)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMindflayerAction(__instance, 7, direction);
        }
    }

    [HarmonyPatch(typeof(Mindflayer), nameof(Mindflayer.Death))]
    internal static class Patch_Mindflayer_Death
    {
        private static void Postfix(Mindflayer __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMindflayerAction(__instance, 8);
        }
    }
}
