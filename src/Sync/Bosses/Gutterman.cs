using System.Reflection;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Enemies
{
    public sealed partial class BossSyncManager
    {
        private static readonly MethodInfo M_GmGetValues = AccessTools.Method(typeof(Gutterman), "GetValues");
        private static readonly MethodInfo M_GmShieldBash = AccessTools.Method(typeof(Gutterman), "ShieldBash");

        public void HostGuttermanAction(Gutterman gm, byte subOp, byte flags = 0)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || gm == null) return;
            uint id = GetHostBossNetId(gm);
            if (id == 0u) return;
            byte targetPid = GetTargetPlayerIdForBoss(id);
            GuttermanActionsSynced++;
            SendBossState(BossOp.GuttermanAction, id, w =>
            {
                w.WriteByte(subOp);
                w.WriteByte(targetPid);
                w.WriteByte(flags);
            });
        }

        public void SendGuttermanBidirectional(Gutterman gm, byte subOp, byte flags = 0)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || gm == null || MpRuntime.Instance?.Enemies == null) return;
            EnemyIdentifier eid = gm.GetComponent<EnemyIdentifier>();
            if (eid == null) return;
            uint id = 0u;
            if (MpRuntime.Instance.Enemies.ByEid.TryGetValue(eid, out var st) && st != null) id = st.NetId;
            else if (_session.IsHost) id = GetHostBossNetId(gm);
            if (id == 0u) return;

            byte targetPid = GetTargetPlayerIdForBoss(id);
            GuttermanActionsSynced++;
            BossEventsSent++;
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.GuttermanAction);
                    w.WriteUInt(id);
                    w.WriteByte(subOp);
                    w.WriteByte(targetPid);
                    w.WriteByte(flags);
                });
            }
            else
            {
                _session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.GuttermanAction);
                    w.WriteUInt(id);
                    w.WriteByte(subOp);
                    w.WriteByte(targetPid);
                    w.WriteByte(flags);
                });
            }
        }

        private void ApplyGuttermanOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            byte subOp = r.ReadByte();
            byte targetPid = r.ReadByte();
            byte flags = r.ReadByte();

            Gutterman gm = eid != null ? eid.GetComponent<Gutterman>() : null;
            if (gm == null) return;
            if (eid.dead && subOp != 4) return;
            M_GmGetValues?.Invoke(gm, null);

            EnemyTarget resolvedTarget = ResolveEnemyTargetForPlayer(targetPid);
            if (resolvedTarget != null) eid.target = resolvedTarget;

            switch (subOp)
            {
                case 0: // ShieldBreak (bidirectional)
                    if (gm.hasShield) gm.ShieldBreak(player: false, flash: false);
                    break;
                case 1: // ShieldBash
                    M_GmShieldBash?.Invoke(gm, null);
                    break;
                case 2: // GotParried (bidirectional)
                    gm.GotParried();
                    break;
                case 3: // Enrage / UnEnrage
                    if (flags != 0) gm.Enrage();
                    else gm.UnEnrage();
                    break;
                case 4: // Explode
                    if (!gm.exploded) gm.Explode();
                    break;
            }
            GuttermanActionsSynced++;
        }
    }

    [HarmonyPatch(typeof(Gutterman), nameof(Gutterman.ShieldBreak))]
    internal static class Patch_Gutterman_ShieldBreak
    {
        private static void Prefix(Gutterman __instance, out bool __state)
        {
            __state = __instance != null && __instance.hasShield;
        }

        private static void Postfix(Gutterman __instance, bool __state, bool player, bool flash)
        {
            if (__state && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
                MpRuntime.Instance.Bosses?.SendGuttermanBidirectional(__instance, 0, (byte)((player ? 1 : 0) | (flash ? 2 : 0)));
        }
    }

    [HarmonyPatch(typeof(Gutterman), "ShieldBash")]
    internal static class Patch_Gutterman_ShieldBash
    {
        private static bool Prefix(Gutterman __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Gutterman __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostGuttermanAction(__instance, 1);
        }
    }

    [HarmonyPatch(typeof(Gutterman), nameof(Gutterman.GotParried))]
    internal static class Patch_Gutterman_GotParried
    {
        private static void Postfix(Gutterman __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
                MpRuntime.Instance.Bosses?.SendGuttermanBidirectional(__instance, 2);
        }
    }

    [HarmonyPatch(typeof(Gutterman), nameof(Gutterman.Enrage))]
    internal static class Patch_Gutterman_Enrage
    {
        private static bool Prefix(Gutterman __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Gutterman __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostGuttermanAction(__instance, 3, 1);
        }
    }

    [HarmonyPatch(typeof(Gutterman), nameof(Gutterman.UnEnrage))]
    internal static class Patch_Gutterman_UnEnrage
    {
        private static bool Prefix(Gutterman __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Gutterman __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostGuttermanAction(__instance, 3, 0);
        }
    }

    [HarmonyPatch(typeof(Gutterman), nameof(Gutterman.Explode))]
    internal static class Patch_Gutterman_Explode
    {
        private static bool Prefix(Gutterman __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
        private static void Postfix(Gutterman __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostGuttermanAction(__instance, 4);
        }
    }
}
