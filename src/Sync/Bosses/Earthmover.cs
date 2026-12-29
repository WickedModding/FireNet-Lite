using System;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Enemies
{
    public sealed partial class BossSyncManager
    {
        internal static readonly AccessTools.FieldRef<MortarLauncher, float> F_MlCooldown =
            AccessTools.FieldRefAccess<MortarLauncher, float>("cooldown");
        private static readonly AccessTools.FieldRef<MortarLauncher, EnemyIdentifier> F_MlEid =
            AccessTools.FieldRefAccess<MortarLauncher, EnemyIdentifier>("eid");

        private static int FindMortarLauncherIndex(EnemyIdentifier eid, MortarLauncher ml)
        {
            if (eid == null || ml == null) return 0;
            MortarLauncher[] all = eid.GetComponentsInChildren<MortarLauncher>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == ml) return i;
            }
            return 0;
        }

        public void HostEarthmoverMortar(MortarLauncher ml, byte subOp, float floatArg = 0f)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || ml == null) return;
            EnemyIdentifier eid = F_MlEid(ml) ?? ml.GetComponentInParent<EnemyIdentifier>(true);
            if (eid == null) return;
            uint id = GetHostBossNetId(eid);
            if (id == 0u) return;
            byte idx = (byte)Mathf.Clamp(FindMortarLauncherIndex(eid, ml), 0, 255);
            byte targetPid = GetTargetPlayerIdForBoss(id);
            EarthmoverMortarsSynced++;
            SendBossState(BossOp.EarthmoverMortar, id, w =>
            {
                w.WriteByte(subOp);
                w.WriteByte(idx);
                w.WriteByte(targetPid);
                w.WriteFloat(floatArg);
            });
        }

        private void ApplyEarthmoverOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            byte subOp = r.ReadByte();
            byte idx = r.ReadByte();
            byte targetPid = r.ReadByte();
            float floatArg = r.ReadFloat();

            if (eid == null || eid.dead) return;
            MortarLauncher[] all = eid.GetComponentsInChildren<MortarLauncher>(true);
            if (all == null || all.Length == 0) return;
            MortarLauncher ml = idx < all.Length ? all[idx] : all[0];
            if (ml == null) return;

            EnemyTarget resolvedTarget = ResolveEnemyTargetForPlayer(targetPid);
            if (resolvedTarget != null) eid.target = resolvedTarget;
            if (F_MlEid(ml) == null) F_MlEid(ml) = eid;

            if (subOp == 0)
            {
                if (ml.mortar != null && ml.shootPoint != null)
                    ml.ShootHoming();
                ml.onFire?.Invoke();
            }
            else if (subOp == 1)
            {
                ml.ChangeFiringDelay(floatArg);
            }
            EarthmoverMortarsSynced++;
        }
    }

    [HarmonyPatch(typeof(MortarLauncher), "Update")]
    internal static class Patch_MortarLauncher_Update
    {
        private static void Prefix(MortarLauncher __instance)
        {
            if (BossSyncManager.ShouldBlockClientAi(__instance))
                BossSyncManager.F_MlCooldown(__instance) = 999f;
        }
    }

    [HarmonyPatch(typeof(MortarLauncher), nameof(MortarLauncher.ShootHoming))]
    internal static class Patch_MortarLauncher_ShootHoming
    {
        private static void Postfix(MortarLauncher __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostEarthmoverMortar(__instance, 0);
        }
    }

    [HarmonyPatch(typeof(MortarLauncher), nameof(MortarLauncher.ChangeFiringDelay))]
    internal static class Patch_MortarLauncher_ChangeFiringDelay
    {
        private static void Postfix(MortarLauncher __instance, float target)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostEarthmoverMortar(__instance, 1, target);
        }
    }
}
