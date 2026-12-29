using System.Reflection;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Enemies
{
    public sealed partial class BossSyncManager
    {
        private static readonly MethodInfo M_MnqGetValues = AccessTools.Method(typeof(Mannequin), "GetValues");
        private static readonly MethodInfo M_MnqMelee = AccessTools.Method(typeof(Mannequin), "MeleeAttack");
        private static readonly MethodInfo M_MnqProj = AccessTools.Method(typeof(Mannequin), "ProjectileAttack");
        private static readonly MethodInfo M_MnqShoot = AccessTools.Method(typeof(Mannequin), "ShootProjectile");

        public void HostMannequinAction(Mannequin mnq, byte subOp)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || mnq == null) return;
            uint id = GetHostBossNetId(mnq);
            if (id == 0u) return;
            byte targetPid = GetTargetPlayerIdForBoss(id);
            MannequinActionsSynced++;
            SendBossState(BossOp.MannequinAction, id, w =>
            {
                w.WriteByte(subOp);
                w.WriteByte(targetPid);
                w.WriteVector3(mnq.transform.position);
                w.WriteQuaternionCompact(mnq.transform.rotation);
            });
        }

        private void ApplyMannequinOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            byte subOp = r.ReadByte();
            byte targetPid = r.ReadByte();
            Vector3 pos = r.ReadVector3();
            Quaternion rot = r.ReadQuaternionCompact();

            Mannequin mnq = eid != null ? eid.GetComponent<Mannequin>() : null;
            if (mnq == null || eid.dead) return;
            M_MnqGetValues?.Invoke(mnq, null);

            EnemyTarget resolvedTarget = ResolveEnemyTargetForPlayer(targetPid);
            if (resolvedTarget != null) eid.target = resolvedTarget;

            switch (subOp)
            {
                case 0: // MeleeAttack
                    M_MnqMelee?.Invoke(mnq, null);
                    break;
                case 1: // ProjectileAttack
                    M_MnqProj?.Invoke(mnq, null);
                    break;
                case 2: // Jump (pose is already smoothly driven by EnemySyncManager snapshots; avoid local jump impulse conflict)
                    break;
                case 3: // ShootProjectile
                    M_MnqShoot?.Invoke(mnq, null);
                    break;
                case 4: // Uncling
                    if (mnq.clinging) mnq.Uncling();
                    break;
            }
            MannequinActionsSynced++;
        }
    }

    // Block all client-side Mannequin movement, wall-clinging, and AI decisions so EnemySyncManager
    // drives its position/rotation/animations smoothly without fighting local ClingToSurface teleports.

    [HarmonyPatch(typeof(Mannequin), "Update")]
    internal static class Patch_Mannequin_Update
    {
        private static bool Prefix(Mannequin __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(Mannequin), "FixedUpdate")]
    internal static class Patch_Mannequin_FixedUpdate
    {
        private static bool Prefix(Mannequin __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(Mannequin), "SlowUpdate")]
    internal static class Patch_Mannequin_SlowUpdate
    {
        private static bool Prefix(Mannequin __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(Mannequin), "CheckClings")]
    internal static class Patch_Mannequin_CheckClings
    {
        private static bool Prefix(Mannequin __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(Mannequin), "ClingToSurface")]
    internal static class Patch_Mannequin_ClingToSurface
    {
        private static bool Prefix(Mannequin __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(Mannequin), "RelocateWhileClinging")]
    internal static class Patch_Mannequin_RelocateWhileClinging
    {
        private static bool Prefix(Mannequin __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(Mannequin), "MoveToTarget")]
    internal static class Patch_Mannequin_MoveToTarget
    {
        private static bool Prefix(Mannequin __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(Mannequin), "MeleeAttack")]
    internal static class Patch_Mannequin_MeleeAttack
    {
        private static bool Prefix(Mannequin __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Mannequin __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMannequinAction(__instance, 0);
        }
    }

    [HarmonyPatch(typeof(Mannequin), "ProjectileAttack")]
    internal static class Patch_Mannequin_ProjectileAttack
    {
        private static bool Prefix(Mannequin __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Mannequin __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMannequinAction(__instance, 1);
        }
    }

    [HarmonyPatch(typeof(Mannequin), "Jump")]
    internal static class Patch_Mannequin_Jump
    {
        private static bool Prefix(Mannequin __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Mannequin __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMannequinAction(__instance, 2);
        }
    }

    [HarmonyPatch(typeof(Mannequin), "ShootProjectile")]
    internal static class Patch_Mannequin_ShootProjectile
    {
        private static bool Prefix(Mannequin __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Mannequin __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMannequinAction(__instance, 3);
        }
    }

    [HarmonyPatch(typeof(Mannequin), nameof(Mannequin.Uncling))]
    internal static class Patch_Mannequin_Uncling
    {
        private static bool Prefix(Mannequin __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Mannequin __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostMannequinAction(__instance, 4);
        }
    }
}
