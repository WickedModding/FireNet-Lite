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
        private static readonly MethodInfo M_SmCombo = AccessTools.Method(typeof(SwordsMachine), "Combo");
        private static readonly MethodInfo M_SmSwordThrow = AccessTools.Method(typeof(SwordsMachine), "SwordThrow");
        private static readonly MethodInfo M_SmSwordSpiral = AccessTools.Method(typeof(SwordsMachine), "SwordSpiral");
        private static readonly MethodInfo M_SmEndFirstPhase = AccessTools.Method(typeof(SwordsMachine), "EndFirstPhase");
        private static readonly MethodInfo M_SmTeleportAway = AccessTools.Method(typeof(SwordsMachine), "TeleportAway");

        public void HostSwordsmachineAction(SwordsMachine sm, byte subOp, byte flags = 0)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || sm == null) return;
            uint id = GetHostBossNetId(sm);
            if (id == 0u) return;
            Vector3 pos = sm.transform.position;
            Quaternion rot = sm.transform.rotation;
            byte targetPid = GetTargetPlayerIdForBoss(id);
            SwordsmachineActionsSynced++;
            SendBossState(BossOp.SwordsmachineAction, id, w =>
            {
                w.WriteByte(subOp);
                w.WriteByte(flags);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
                w.WriteByte(targetPid);
            });
        }

        private void ApplySwordsmachineOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            SwordsMachine sm = eid.GetComponent<SwordsMachine>();
            if (sm == null || eid.dead) return;

            byte subOp = r.ReadByte();
            byte flags = r.ReadByte();
            Vector3 pos = r.ReadVector3();
            Quaternion rot = r.ReadQuaternionCompact();
            byte targetPid = r.ReadByte();

            EnemyTarget resolvedTarget = ResolveEnemyTargetForPlayer(targetPid);
            if (resolvedTarget != null) eid.target = resolvedTarget;
            if (subOp <= 6 || subOp == 10 || subOp == 11) SnapPose(st, pos, rot);
            _bossActionUntil[st.NetId] = Time.realtimeSinceStartup + 0.9f;

            switch (subOp)
            {
                case 1: sm.RunningSwing(); break;
                case 2: M_SmCombo?.Invoke(sm, null); break;
                case 3: M_SmSwordThrow?.Invoke(sm, null); break;
                case 4: M_SmSwordSpiral?.Invoke(sm, null); break;
                case 5: sm.ShootGun(); break;
                case 6:
                    sm.firstPhase = false;
                    sm.phaseChangeHealth = 0f;
                    M_SmEndFirstPhase?.Invoke(sm, null);
                    break;
                case 7: M_SmTeleportAway?.Invoke(sm, null); break;
                case 8: sm.Enrage(); break;
                case 9: sm.UnEnrage(); break;
                case 10:
                    sm.Knockdown((flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0);
                    break;
                case 11:
                    sm.Down((flags & 1) != 0);
                    break;
            }
            SwordsmachineActionsSynced++;
        }
    }

    [HarmonyPatch(typeof(SwordsMachine), "CheckToAttack")]
    internal static class Patch_SwordsMachine_CheckToAttack
    {
        private static bool Prefix(SwordsMachine __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(SwordsMachine), "CheckPhases")]
    internal static class Patch_SwordsMachine_CheckPhases
    {
        private static bool Prefix(SwordsMachine __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(SwordsMachine), nameof(SwordsMachine.RunningSwing))]
    internal static class Patch_SwordsMachine_RunningSwing
    {
        private static void Postfix(SwordsMachine __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostSwordsmachineAction(__instance, 1);
        }
    }

    [HarmonyPatch(typeof(SwordsMachine), "Combo")]
    internal static class Patch_SwordsMachine_Combo
    {
        private static void Postfix(SwordsMachine __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostSwordsmachineAction(__instance, 2);
        }
    }

    [HarmonyPatch(typeof(SwordsMachine), "SwordThrow")]
    internal static class Patch_SwordsMachine_SwordThrow
    {
        private static void Postfix(SwordsMachine __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostSwordsmachineAction(__instance, 3);
        }
    }

    [HarmonyPatch(typeof(SwordsMachine), "SwordSpiral")]
    internal static class Patch_SwordsMachine_SwordSpiral
    {
        private static void Postfix(SwordsMachine __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostSwordsmachineAction(__instance, 4);
        }
    }

    [HarmonyPatch(typeof(SwordsMachine), nameof(SwordsMachine.ShootGun))]
    internal static class Patch_SwordsMachine_ShootGun
    {
        private static void Postfix(SwordsMachine __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostSwordsmachineAction(__instance, 5);
        }
    }

    [HarmonyPatch(typeof(SwordsMachine), "EndFirstPhase")]
    internal static class Patch_SwordsMachine_EndFirstPhase
    {
        private static void Postfix(SwordsMachine __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostSwordsmachineAction(__instance, 6);
        }
    }

    [HarmonyPatch(typeof(SwordsMachine), "TeleportAway")]
    internal static class Patch_SwordsMachine_TeleportAway
    {
        private static void Postfix(SwordsMachine __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostSwordsmachineAction(__instance, 7);
        }
    }

    [HarmonyPatch(typeof(SwordsMachine), nameof(SwordsMachine.Enrage))]
    internal static class Patch_SwordsMachine_Enrage
    {
        private static void Postfix(SwordsMachine __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostSwordsmachineAction(__instance, 8);
        }
    }

    [HarmonyPatch(typeof(SwordsMachine), nameof(SwordsMachine.UnEnrage))]
    internal static class Patch_SwordsMachine_UnEnrage
    {
        private static void Postfix(SwordsMachine __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostSwordsmachineAction(__instance, 9);
        }
    }

    [HarmonyPatch(typeof(SwordsMachine), nameof(SwordsMachine.Knockdown))]
    internal static class Patch_SwordsMachine_Knockdown
    {
        private static void Postfix(SwordsMachine __instance, bool fromExplosion, bool fromThrownSword, bool heavyKnockdown, bool enrage)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
            {
                byte flags = (byte)((fromExplosion ? 1 : 0) | (fromThrownSword ? 2 : 0) | (heavyKnockdown ? 4 : 0) | (enrage ? 8 : 0));
                MpRuntime.Instance.Bosses?.HostSwordsmachineAction(__instance, 10, flags);
            }
        }
    }

    [HarmonyPatch(typeof(SwordsMachine), nameof(SwordsMachine.Down))]
    internal static class Patch_SwordsMachine_Down
    {
        private static void Postfix(SwordsMachine __instance, bool fromExplosion)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostSwordsmachineAction(__instance, 11, (byte)(fromExplosion ? 1 : 0));
        }
    }
}
