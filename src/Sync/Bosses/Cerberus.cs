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
        private static readonly MethodInfo M_CerbStomp = AccessTools.Method(typeof(StatueBoss), "Stomp");
        private static readonly MethodInfo M_CerbTackle = AccessTools.Method(typeof(StatueBoss), "Tackle");
        private static readonly MethodInfo M_CerbThrow = AccessTools.Method(typeof(StatueBoss), "Throw");
        private static readonly AccessTools.FieldRef<StatueBoss, Vector3> F_CerbTargetPlanePos =
            AccessTools.FieldRefAccess<StatueBoss, Vector3>("targetPlanePos");

        public void HostCerberusAction(StatueBoss sb, byte subOp)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || sb == null) return;
            uint id = GetHostBossNetId(sb);
            if (id == 0u) return;
            Vector3 pos = sb.transform.position;
            Quaternion rot = sb.transform.rotation;
            byte targetPid = GetTargetPlayerIdForBoss(id);
            CerberusActionsSynced++;
            SendBossState(BossOp.CerberusAction, id, w =>
            {
                w.WriteByte(subOp);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
                w.WriteByte(targetPid);
            });
        }

        private void ApplyCerberusOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            StatueBoss sb = eid.GetComponent<StatueBoss>();
            if (sb == null || eid.dead) return;

            byte subOp = r.ReadByte();
            Vector3 pos = r.ReadVector3();
            Quaternion rot = r.ReadQuaternionCompact();
            byte targetPid = r.ReadByte();

            EnemyTarget resolvedTarget = ResolveEnemyTargetForPlayer(targetPid);
            if (resolvedTarget != null)
            {
                eid.target = resolvedTarget;
                Vector3 tp = resolvedTarget.position;
                F_CerbTargetPlanePos(sb) = new Vector3(tp.x, pos.y, tp.z);
            }
            if (subOp <= 3) SnapPose(st, pos, rot);
            _bossActionUntil[st.NetId] = Time.realtimeSinceStartup + 0.9f;

            switch (subOp)
            {
                case 1:
                    sb.inAction = true;
                    M_CerbStomp?.Invoke(sb, null);
                    break;
                case 2:
                    sb.inAction = true;
                    M_CerbTackle?.Invoke(sb, null);
                    break;
                case 3:
                    sb.inAction = true;
                    M_CerbThrow?.Invoke(sb, null);
                    break;
                case 4:
                    sb.Enrage();
                    break;
                case 5:
                    sb.UnEnrage();
                    break;
            }
            CerberusActionsSynced++;
        }
    }

    [HarmonyPatch(typeof(StatueBoss), "AttackCheck")]
    internal static class Patch_StatueBoss_AttackCheck
    {
        private static bool Prefix(StatueBoss __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(StatueBoss), nameof(StatueBoss.EnrageDelayed))]
    internal static class Patch_StatueBoss_EnrageDelayed
    {
        private static bool Prefix(StatueBoss __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(StatueBoss), "Stomp")]
    internal static class Patch_StatueBoss_Stomp
    {
        private static void Postfix(StatueBoss __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostCerberusAction(__instance, 1);
        }
    }

    [HarmonyPatch(typeof(StatueBoss), "Tackle")]
    internal static class Patch_StatueBoss_Tackle
    {
        private static void Postfix(StatueBoss __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostCerberusAction(__instance, 2);
        }
    }

    [HarmonyPatch(typeof(StatueBoss), "Throw")]
    internal static class Patch_StatueBoss_Throw
    {
        private static void Postfix(StatueBoss __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostCerberusAction(__instance, 3);
        }
    }

    [HarmonyPatch(typeof(StatueBoss), nameof(StatueBoss.Enrage))]
    internal static class Patch_StatueBoss_Enrage
    {
        private static void Postfix(StatueBoss __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostCerberusAction(__instance, 4);
        }
    }

    [HarmonyPatch(typeof(StatueBoss), nameof(StatueBoss.UnEnrage))]
    internal static class Patch_StatueBoss_UnEnrage
    {
        private static void Postfix(StatueBoss __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostCerberusAction(__instance, 5);
        }
    }
}
