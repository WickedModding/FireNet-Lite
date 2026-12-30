using System;
using System.Collections.Generic;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;
using UnityEngine.AI;

namespace UltrakillFullMP.Sync.Enemies
{
    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.DeliverDamage))]
    internal static class Patch_EnemyIdentifier_DeliverDamage
    {
        private static bool Prefix(
            EnemyIdentifier __instance,
            GameObject target,
            Vector3 force,
            Vector3 hitPoint,
            float multiplier,
            bool tryForExplode,
            float critMultiplier,
            GameObject sourceWeapon,
            bool ignoreTotalDamageTakenMultiplier,
            bool fromExplosion)
        {
            if (Combat.CoinSyncManager.InRemoteCoinReflect)
                return false;
            if (!SessionManager.IsConnectedFast)
                return true;
            if (Combat.PvpSyncManager.IsPvpTarget(__instance))
            {
                MpRuntime.Instance?.Pvp?.HandleTargetHit(__instance, target, force, hitPoint, multiplier, critMultiplier, sourceWeapon, fromExplosion);
                return false;
            }
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return true;

            if (MpRuntime.Instance.Session.IsClient)
            {
                // Allow clients to smash/gib already-dead corpses locally (critical for 7-S corpse cleanup & gore physics).
                if (__instance != null && __instance.dead)
                    return true;
                // Request host-authoritative damage with exact hit limb + local blood heal + local style calculation.
                MpRuntime.Instance.Enemies.RequestDamageFromClient(
                    __instance, target, force, hitPoint, multiplier, critMultiplier,
                    __instance.hitter, tryForExplode, ignoreTotalDamageTakenMultiplier, fromExplosion, false, false, sourceWeapon);
                return false;
            }

            if (MpRuntime.Instance.Session.IsHost)
            {
                EnemyNetState hst = MpRuntime.Instance.Enemies.RegisterOrGetEnemy(__instance);
                if (hst != null) hst.LastAttackerPeerId = 0;
            }
            return true;
        }

        private static void Postfix(EnemyIdentifier __instance, Vector3 force, Vector3 hitPoint)
        {
            if (!SessionManager.IsConnectedFast || SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost)
                return;
            EnemyNetState st = MpRuntime.Instance.Enemies.RegisterOrGetEnemy(__instance);
            if (st == null) return;
            if (__instance.dead && !st.DeadSent)
            {
                st.DeadSent = true;
                MpRuntime.Instance.StatsSync?.RecordHostEnemyKill(st.LastAttackerPeerId, __instance, st.NetId);
                MpRuntime.Instance.Enemies.BroadcastEnemyDeath(st.NetId, __instance.exploded, force, st.LastAttackerPeerId);
            }
            else if (!__instance.dead)
            {
                float curHp = EnemySyncManager.ReadEnemyHealth(st);
                bool hpChanged = Mathf.Abs(curHp - st.LastHp) > 0.05f;
                if (hpChanged)
                {
                    st.LastHp = curHp;
                    if (st.IsBoss)
                    {
                        MpRuntime.Instance.Enemies.BroadcastBossHpConfirm(st.NetId, curHp, __instance.transform.position);
                    }
                    MpRuntime.Instance.Enemies.BroadcastHostHitConfirm(st, curHp, hitPoint);
                }
            }
        }
    }

    [HarmonyPatch(typeof(Bloodsplatter), "OnEnable")]
    internal static class Patch_Bloodsplatter_OnEnable
    {
        private static void Postfix(Bloodsplatter __instance)
        {
            if (!EnemySyncManager.SuppressRemoteBlood || __instance == null) return;
            __instance.ready = false;
            if (__instance.part != null) __instance.part.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            AudioSource aud = __instance.GetComponent<AudioSource>();
            if (aud != null) aud.Stop();
            SphereCollider sc = __instance.GetComponent<SphereCollider>();
            if (sc != null) sc.enabled = false;
        }
    }

    [HarmonyPatch(typeof(Bloodsplatter), nameof(Bloodsplatter.GetReady))]
    internal static class Patch_Bloodsplatter_GetReady
    {
        private static bool Prefix(Bloodsplatter __instance)
        {
            if (!EnemySyncManager.SuppressRemoteBlood || __instance == null) return true;
            __instance.ready = false;
            if (__instance.part != null) __instance.part.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            AudioSource aud = __instance.GetComponent<AudioSource>();
            if (aud != null) aud.Stop();
            SphereCollider sc = __instance.GetComponent<SphereCollider>();
            if (sc != null) sc.enabled = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.InstaKill))]
    internal static class Patch_EnemyIdentifier_InstaKill
    {
        private static bool Prefix(EnemyIdentifier __instance)
        {
            if (Combat.CoinSyncManager.InRemoteCoinReflect || Combat.PvpSyncManager.IsPvpTarget(__instance))
                return false;
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return true;
            if (MpRuntime.Instance.Session.IsClient)
            {
                MpRuntime.Instance.Enemies.RequestDamageFromClient(__instance, __instance.gameObject, Vector3.zero, __instance.transform.position, 9999f, 0f, "instakill", false, true, false, true, false);
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.Splatter))]
    internal static class Patch_EnemyIdentifier_Splatter
    {
        private static bool Prefix(EnemyIdentifier __instance)
        {
            if (Combat.CoinSyncManager.InRemoteCoinReflect || Combat.PvpSyncManager.IsPvpTarget(__instance))
                return false;
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return true;
            if (MpRuntime.Instance.Session.IsClient)
            {
                if (__instance != null && __instance.dead)
                    return true;
                MpRuntime.Instance.Enemies.RequestDamageFromClient(__instance, __instance.gameObject, Vector3.zero, __instance.transform.position, 9999f, 0f, "splatter", true, true, false, false, true);
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Enemy), nameof(Enemy.BloodExplosion))]
    internal static class Patch_Enemy_BloodExplosion
    {
        private static void Prefix(Enemy __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost || __instance == null)
                return;
            EnemyIdentifier eid = __instance.GetComponent<EnemyIdentifier>();
            if (eid == null || Combat.PvpSyncManager.IsPvpTarget(eid)) return;
            EnemyNetState st = MpRuntime.Instance.Enemies.RegisterOrGetEnemy(eid);
            if (st != null && !st.DeadSent)
            {
                st.DeadSent = true;
                MpRuntime.Instance.Enemies.BroadcastEnemyDeath(st.NetId, true, Vector3.zero, st.LastAttackerPeerId);
            }
        }
    }

    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.ProcessDeath))]
    internal static class Patch_EnemyIdentifier_ProcessDeath
    {
        private static bool Prefix(EnemyIdentifier __instance)
        {
            if (Combat.CoinSyncManager.InRemoteCoinReflect || Combat.PvpSyncManager.IsPvpTarget(__instance))
                return false;
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return true;
            if (MpRuntime.Instance.Session.IsClient)
                return false;
            return true;
        }

        private static void Postfix(EnemyIdentifier __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost)
                return;
            if (Combat.PvpSyncManager.IsPvpTarget(__instance)) return;
            EnemyNetState st = MpRuntime.Instance.Enemies.RegisterOrGetEnemy(__instance);
            if (st != null && !st.DeadSent)
            {
                st.DeadSent = true;
                MpRuntime.Instance.StatsSync?.RecordHostEnemyKill(st.LastAttackerPeerId, __instance, st.NetId);
                MpRuntime.Instance.Enemies.BroadcastEnemyDeath(st.NetId, __instance.exploded, Vector3.zero, st.LastAttackerPeerId);
            }
        }
    }

    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.UpdateTarget))]
    internal static class Patch_EnemyIdentifier_UpdateTarget
    {
        private static Transform _cachedLocalPlayerTr;
        private static EnemyTarget _cachedLocalPlayerTarget;

        private static EnemyTarget GetCachedLocalPlayerTarget()
        {
            PlayerTracker pt = MonoSingleton<PlayerTracker>.Instance;
            Transform curTr = pt != null ? pt.GetPlayer() : null;
            if (curTr == null) return null;
            if (_cachedLocalPlayerTarget == null || _cachedLocalPlayerTr != curTr || !_cachedLocalPlayerTarget.isValid)
            {
                _cachedLocalPlayerTr = curTr;
                _cachedLocalPlayerTarget = EnemyTarget.TrackPlayer();
            }
            return _cachedLocalPlayerTarget;
        }

        private static void Postfix(EnemyIdentifier __instance)
        {
            if (!SessionManager.IsConnectedFast || MpRuntime.Instance == null)
                return;
            if (__instance.IgnorePlayer || __instance.dead || __instance.target == null || !__instance.target.isPlayer || Combat.PvpSyncManager.IsPvpTarget(__instance))
                return;
            if (__instance.enemyType == EnemyType.Stalker)
                return;

            bool isHost = MpRuntime.Instance.Session.IsHost;
            if (isHost && MpRuntime.Instance.Players.Avatars.Count == 0)
                return;

            EnemySyncManager mgr = MpRuntime.Instance.Enemies;
            if (!mgr.ByEid.TryGetValue(__instance, out EnemyNetState st) || st == null)
            {
                st = mgr.RegisterOrGetEnemy(__instance);
                if (st == null) return;
            }

            if (isHost)
            {
                float now = Time.realtimeSinceStartup;
                if (now - st.LastTargetEvalTime < 0.25f)
                    return;
                st.LastTargetEvalTime = now;

                Vector3 me = __instance.transform.position;
                // Start with MaxValue so a dead previous target NEVER wins hysteresis and attracts mobs!
                float currentBestSq = float.MaxValue;
                EnemyTarget chosen = null;
                byte chosenId = 255;

                NewMovement localNm = MonoSingleton<NewMovement>.Instance;
                bool localAlive = localNm != null && !localNm.dead && localNm.hp > 0;

                // Apply 0.72x hysteresis ONLY if the current target is still alive
                if (st.TargetPlayerId == MpRuntime.Instance.Session.LocalPlayerId)
                {
                    if (localAlive)
                    {
                        currentBestSq = (localNm.transform.position - me).sqrMagnitude * 0.72f;
                        chosen = GetCachedLocalPlayerTarget();
                        chosenId = MpRuntime.Instance.Session.LocalPlayerId;
                    }
                }
                else if (st.TargetPlayerId != 255 &&
                    MpRuntime.Instance.Players.Avatars.TryGetValue(st.TargetPlayerId, out var curAv) &&
                    curAv != null && curAv.gameObject.activeInHierarchy && !curAv.IsDead)
                {
                    currentBestSq = (curAv.transform.position - me).sqrMagnitude * 0.72f;
                    chosen = curAv.AsEnemyTarget;
                    chosenId = curAv.PeerId;
                }

                if (localAlive)
                {
                    float localDistSq = (localNm.transform.position - me).sqrMagnitude;
                    if (localDistSq < currentBestSq)
                    {
                        currentBestSq = localDistSq;
                        chosen = GetCachedLocalPlayerTarget();
                        chosenId = MpRuntime.Instance.Session.LocalPlayerId;
                    }
                }

                foreach (var kv in MpRuntime.Instance.Players.Avatars)
                {
                    var av = kv.Value;
                    if (av == null || !av.gameObject.activeInHierarchy || av.IsDead) continue;
                    float dSq = (av.transform.position - me).sqrMagnitude;
                    if (dSq < currentBestSq)
                    {
                        currentBestSq = dSq;
                        chosen = av.AsEnemyTarget;
                        chosenId = av.PeerId;
                    }
                }

                if (chosen != null && chosen.isValid && chosenId != 255)
                {
                    if (__instance.target != chosen && __instance.target.targetTransform != chosen.targetTransform)
                    {
                        __instance.target = chosen;
                    }
                    st.TargetPlayerId = chosenId;
                }
            }
            else if (st.TargetPlayerId != 255)
            {
                // Enforce Host's target on Client, never targeting a dead avatar
                if (st.TargetPlayerId == MpRuntime.Instance.Session.LocalPlayerId)
                {
                    NewMovement localNm = MonoSingleton<NewMovement>.Instance;
                    if (localNm != null && !localNm.dead && localNm.hp > 0)
                    {
                        EnemyTarget localTgt = GetCachedLocalPlayerTarget();
                        if (localTgt != null && __instance.target.targetTransform != localTgt.targetTransform)
                        {
                            __instance.target = localTgt;
                        }
                    }
                }
                else if (MpRuntime.Instance.Players.Avatars.TryGetValue(st.TargetPlayerId, out var av) && av != null && av.gameObject.activeInHierarchy && !av.IsDead)
                {
                    EnemyTarget avTgt = av.AsEnemyTarget;
                    if (__instance.target != avTgt)
                    {
                        __instance.target = avTgt;
                    }
                }
            }
        }
    }

    [HarmonyPatch(typeof(Idol), "ChangeTarget")]
    internal static class Patch_Idol_ChangeTarget
    {
        private static void Postfix(Idol __instance, EnemyIdentifier newTarget)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost)
                return;
            EnemyIdentifier idolEid = __instance.GetComponent<EnemyIdentifier>();
            if (idolEid != null)
            {
                MpRuntime.Instance.Enemies.BroadcastIdolLink(idolEid, newTarget);
            }
        }
    }

    [HarmonyPatch(typeof(EnemyIdentifier), "Start")]
    internal static class Patch_EnemyIdentifier_Start
    {
        private static void Postfix(EnemyIdentifier __instance)
        {
            if (!SessionManager.IsConnectedFast || MpRuntime.Instance == null || __instance == null) return;
            if (Combat.PvpSyncManager.IsPvpTarget(__instance)) return;
            if (SessionManager.GetSafeSceneName() == "Endless") return;
            if (StablePathId.IsInCheckpointTemplate(__instance.transform)) return;
            MpRuntime.Instance.Enemies.RefreshEnemyReferences(__instance);
        }
    }

    [HarmonyPatch(typeof(EnemyIdentifier), "OnEnable")]
    internal static class Patch_EnemyIdentifier_OnEnable
    {
        private static void Postfix(EnemyIdentifier __instance)
        {
            if (!SessionManager.IsConnectedFast || MpRuntime.Instance == null || __instance == null) return;
            if (Combat.PvpSyncManager.IsPvpTarget(__instance)) return;
            if (SessionManager.GetSafeSceneName() == "Endless") return;
            if (StablePathId.IsInCheckpointTemplate(__instance.transform)) return;
            MpRuntime.Instance.Enemies.RefreshEnemyReferences(__instance);
        }
    }

    [HarmonyPatch(typeof(BossHealthBar), "Awake")]
    internal static class Patch_BossHealthBar_Awake
    {
        private static void Postfix(BossHealthBar __instance)
        {
            if (!SessionManager.IsConnectedFast || MpRuntime.Instance == null || __instance == null) return;
            if (__instance.TryGetComponent<EnemyIdentifier>(out EnemyIdentifier eid) && eid != null &&
                !Combat.PvpSyncManager.IsPvpTarget(eid) && !StablePathId.IsInCheckpointTemplate(eid.transform))
            {
                MpRuntime.Instance.Enemies.RefreshEnemyReferences(eid);
            }
        }
    }

    [HarmonyPatch(typeof(Nail), "DamageEnemy")]
    internal static class Patch_Nail_DamageEnemy
    {
        private static void Prefix(Nail __instance)
        {
            if (SessionManager.IsConnectedFast && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsClient)
                EnemySyncManager.ActiveClientNail = __instance;
        }

        private static void Finalizer()
        {
            EnemySyncManager.ActiveClientNail = null;
        }
    }
}
