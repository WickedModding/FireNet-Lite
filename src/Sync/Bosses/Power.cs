using System;
using HarmonyLib;
using ULTRAKILL.Enemy;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Enemies
{
    [HarmonyPatch(typeof(Power), "Death")]
    internal static class Patch_Power_Death
    {
        private static void Postfix(Power __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostPowerSimple(__instance, BossOp.PowerDeath);
        }
    }

    [HarmonyPatch(typeof(Power), "EnrageNow")]
    internal static class Patch_Power_EnrageNow
    {
        private static void Postfix(Power __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostPowerSimple(__instance, BossOp.PowerEnrage);
        }
    }

    [HarmonyPatch(typeof(Power), "Glaive")]
    internal static class Patch_Power_Glaive
    {
        private static void Postfix(Power __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostPowerAttack(__instance, 2);
        }
    }

    [HarmonyPatch(typeof(Power), "JuggleStart")]
    internal static class Patch_Power_JuggleStart
    {
        private static void Postfix(Power __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostPowerSimple(__instance, BossOp.PowerJuggle);
        }
    }

    [HarmonyPatch(typeof(Power), "PickAttack")]
    internal static class Patch_Power_PickAttack
    {
        private static bool Prefix(Power __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(Power), "Rapier")]
    internal static class Patch_Power_Rapier
    {
        private static void Postfix(Power __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostPowerAttack(__instance, 0);
        }
    }

    [HarmonyPatch(typeof(Power), "Spear")]
    internal static class Patch_Power_Spear
    {
        private static void Postfix(Power __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostPowerAttack(__instance, 4);
        }
    }

    [HarmonyPatch(typeof(Power), "Teleport", new Type[]
    {
        typeof(bool),
        typeof(bool),
        typeof(bool),
        typeof(bool),
        typeof(bool),
        typeof(bool)
    })]
    internal static class Patch_Power_Teleport
    {
        private static bool Prefix(Power __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);

        private static void Postfix(Power __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostPowerTeleport(__instance);
        }
    }

    [HarmonyPatch(typeof(Power), "TeleportTo", new Type[] { typeof(Vector3) })]
    internal static class Patch_Power_TeleportTo
    {
        private static bool Prefix(Power __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);

        private static void Postfix(Power __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostPowerTeleport(__instance);
        }
    }

    [HarmonyPatch(typeof(Power), "Throw")]
    internal static class Patch_Power_Throw
    {
        private static void Postfix(Power __instance, bool cheapShot)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostPowerAttack(__instance, 3, cheapShot);
        }
    }

    [HarmonyPatch(typeof(Power), "Zwei")]
    internal static class Patch_Power_Zwei
    {
        private static void Postfix(Power __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostPowerAttack(__instance, 1);
        }
    }

    public sealed partial class BossSyncManager
    {
        private static readonly AccessTools.FieldRef<Power, bool> F_PowerActive =
            AccessTools.FieldRefAccess<Power, bool>("active");
        private static readonly AccessTools.FieldRef<Power, bool> F_PowerJuggled =
            AccessTools.FieldRefAccess<Power, bool>("juggled");
        private static readonly AccessTools.FieldRef<Power, TargetHandle> F_PowerTargetHandle =
            AccessTools.FieldRefAccess<Power, TargetHandle>("targetHandle");

        public void HostPowerAttack(Power p, byte attackId, bool boolArg = false)
        {
            uint hostBossNetId = GetHostBossNetId(p);
            if (hostBossNetId == 0u) return;
            Vector3 pos = p.transform.position;
            Quaternion rot = p.transform.rotation;
            byte targetPid = GetTargetPlayerIdForBoss(hostBossNetId);
            SendBossState(BossOp.PowerAttack, hostBossNetId, w =>
            {
                w.WriteByte(attackId);
                w.WriteBool(boolArg);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
                w.WriteByte(targetPid);
            });
        }

        public void HostPowerTeleport(Power p)
        {
            uint hostBossNetId = GetHostBossNetId(p);
            if (hostBossNetId == 0u) return;
            Vector3 pos = p.transform.position;
            Quaternion rot = p.transform.rotation;
            SendBossState(BossOp.PowerTeleport, hostBossNetId, w =>
            {
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
            });
        }

        public void HostPowerSimple(Power p, BossOp op)
        {
            SendBossState(op, GetHostBossNetId(p));
        }

        private void ApplyPowerOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            switch (op)
            {
                case BossOp.PowerAttack:
                {
                    byte b11 = r.ReadByte();
                    bool cheapShot = r.ReadBool();
                    Vector3 pos5 = r.ReadVector3();
                    Quaternion rot9 = r.ReadQuaternionCompact();
                    byte targetPid = r.Remaining >= 1 ? r.ReadByte() : (byte)0;
                    Power p = eid.GetComponent<Power>();
                    if (p != null && !eid.dead)
                    {
                        EnemyTarget resolvedTarget = ResolveEnemyTargetForPlayer(targetPid);
                        if (resolvedTarget != null) eid.target = resolvedTarget;
                        TargetHandle th = ResolveTargetHandleForPlayer(targetPid);
                        if (th != null) F_PowerTargetHandle(p) = th;
                        F_PowerActive(p) = true;
                        F_PowerJuggled(p) = false;
                        _bossActionUntil[st.NetId] = Time.realtimeSinceStartup + 0.9f;
                        SnapPose(st, pos5, rot9);
                        switch (b11)
                        {
                            case 0: p.Rapier(); break;
                            case 1: p.Zwei(); break;
                            case 2: p.Glaive(); break;
                            case 3: p.Throw(cheapShot); break;
                            case 4: p.Spear(); break;
                        }
                    }
                    break;
                }
                case BossOp.PowerTeleport:
                {
                    Vector3 pos = r.ReadVector3();
                    Quaternion rot = r.ReadQuaternionCompact();
                    Power p = eid.GetComponent<Power>();
                    if (p != null && !eid.dead)
                    {
                        F_PowerActive(p) = true;
                        SnapPose(st, pos, rot);
                        p.TeleportTo(pos);
                    }
                    break;
                }
                case BossOp.PowerJuggle:
                {
                    Power p = eid.GetComponent<Power>();
                    if (p != null && !eid.dead) p.JuggleStart();
                    break;
                }
                case BossOp.PowerEnrage:
                {
                    Power p = eid.GetComponent<Power>();
                    if (p != null && !p.enraged) p.EnrageNow();
                    break;
                }
                case BossOp.PowerDeath:
                {
                    Power p = eid.GetComponent<Power>();
                    if (p != null) p.Death();
                    break;
                }
            }
        }
    }
}
