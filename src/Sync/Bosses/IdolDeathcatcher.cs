using System.Collections;
using System.Reflection;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Enemies
{
    public sealed partial class BossSyncManager
    {
        private static readonly AccessTools.FieldRef<Idol, bool> F_IdolDead =
            AccessTools.FieldRefAccess<Idol, bool>("dead");
        private static readonly MethodInfo M_IdolChangeTarget =
            AccessTools.Method(typeof(Idol), "ChangeTarget", new[] { typeof(EnemyIdentifier) });

        public void SendIdolDeath(Idol idol)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || idol == null) return;
            uint netId = 0u;
            EnemyIdentifier eid = idol.GetComponent<EnemyIdentifier>();
            if (eid != null && MpRuntime.Instance?.Enemies != null)
            {
                if (MpRuntime.Instance.Enemies.ByEid.TryGetValue(eid, out var st) && st != null)
                    netId = st.NetId;
                else if (_session.IsHost)
                    netId = GetHostBossNetId(idol);
            }
            ulong stableId = StablePathId.Compute(idol);
            Vector3 pos = idol.transform.position;

            BossEventsSent++;
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.IdolEvent);
                    w.WriteUInt(netId);
                    w.WriteByte(0);
                    w.WriteULong(stableId);
                    w.WriteVector3(pos);
                });
            }
            else
            {
                _session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.IdolEvent);
                    w.WriteUInt(netId);
                    w.WriteByte(0);
                    w.WriteULong(stableId);
                    w.WriteVector3(pos);
                });
            }
        }

        public void HostIdolChangeTarget(Idol idol, EnemyIdentifier newTarget)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || idol == null) return;
            uint idolNetId = GetHostBossNetId(idol);
            uint targetNetId = 0u;
            if (newTarget != null && MpRuntime.Instance?.Enemies != null)
                targetNetId = MpRuntime.Instance.Enemies.RegisterOrGetEnemy(newTarget)?.NetId ?? 0u;

            ulong stableId = StablePathId.Compute(idol);
            Vector3 pos = idol.transform.position;

            BossEventsSent++;
            _session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte((byte)BossOp.IdolEvent);
                w.WriteUInt(idolNetId);
                w.WriteByte(1);
                w.WriteULong(stableId);
                w.WriteVector3(pos);
                w.WriteUInt(targetNetId);
            });
        }

        internal static Idol ResolveIdol(uint netId, ulong stableId, Vector3 pos)
        {
            if (netId != 0u && MpRuntime.Instance?.Enemies != null &&
                MpRuntime.Instance.Enemies.ByNetId.TryGetValue(netId, out var st) &&
                st?.Eid != null && st.Eid.TryGetComponent<Idol>(out Idol byNet))
            {
                return byNet;
            }

            Idol[] all = UnityEngine.Object.FindObjectsOfType<Idol>(true);
            Idol nearest = null;
            float bestDistSq = 16f;
            for (int i = 0; i < all.Length; i++)
            {
                Idol c = all[i];
                if (c == null || StablePathId.IsInCheckpointTemplate(c.transform)) continue;
                if (stableId != 0UL && StablePathId.Compute(c) == stableId)
                    return c;
                float dSq = (c.transform.position - pos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    nearest = c;
                }
            }
            return nearest;
        }

        internal void ApplyIdolEvent(uint netId, byte subOp, ulong stableId, Vector3 pos, uint targetNetId)
        {
            Idol idol = ResolveIdol(netId, stableId, pos);
            if (idol == null) return;

            using (SyncScope.EnterRemote())
            {
                if (subOp == 0)
                {
                    if (!F_IdolDead(idol))
                        idol.Death();
                }
                else if (subOp == 1)
                {
                    if (F_IdolDead(idol)) return;
                    EnemyIdentifier targetEid = null;
                    if (targetNetId != 0u && MpRuntime.Instance?.Enemies != null &&
                        MpRuntime.Instance.Enemies.ByNetId.TryGetValue(targetNetId, out var tst))
                    {
                        targetEid = tst?.Eid;
                    }
                    M_IdolChangeTarget?.Invoke(idol, new object[] { targetEid });
                }
            }
        }
    }

    [HarmonyPatch(typeof(Idol), "PickNewTarget")]
    internal static class Patch_Idol_PickNewTarget
    {
        private static bool Prefix(Idol __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(Idol), nameof(Idol.Death))]
    internal static class Patch_Idol_Death
    {
        private static void Postfix(Idol __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected && __instance != null)
                MpRuntime.Instance.Bosses?.SendIdolDeath(__instance);
        }
    }

    [HarmonyPatch(typeof(Deathcatcher), "RespawnPuppets")]
    internal static class Patch_Deathcatcher_RespawnPuppets
    {
        private static IEnumerator EmptyCoroutine()
        {
            yield break;
        }

        private static bool Prefix(Deathcatcher __instance, ref IEnumerator __result)
        {
            if (BossSyncManager.ShouldBlockClientAi(__instance))
            {
                __result = EmptyCoroutine();
                return false;
            }
            return true;
        }
    }
}
