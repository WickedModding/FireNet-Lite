using System;
using System.Collections.Generic;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;
using UnityEngine.AI;

namespace UltrakillFullMP.Sync.Enemies
{
    public sealed partial class EnemySyncManager
    {
        private void ConvergeClientEnemies()
        {
            int count = _activeClientStates.Count;
            if (count == 0) return;

            float now = Time.realtimeSinceStartup;
            float udt = Mathf.Clamp(Time.unscaledDeltaTime, 1e-4f, 0.08f);
            float normalAlpha = 1f - Mathf.Exp(-18f * udt);
            float bossActionAlpha = 1f - Mathf.Exp(-8f * udt);
            BossSyncManager bosses = MpRuntime.Instance?.Bosses;
            bool hasLocalPos = MonoSingleton<NewMovement>.Instance != null;
            Vector3 localPos = hasLocalPos ? MonoSingleton<NewMovement>.Instance.transform.position : Vector3.zero;

            for (int i = count - 1; i >= 0; i--)
            {
                EnemyNetState st = _activeClientStates[i];
                if (st == null || st.Eid == null || !st.HasTargetPose || st.Eid.dead || !st.Eid.gameObject.activeInHierarchy)
                {
                    if (st != null) _activeClientIds.Remove(st.NetId);
                    int last = _activeClientStates.Count - 1;
                    _activeClientStates[i] = _activeClientStates[last];
                    _activeClientStates.RemoveAt(last);
                    continue;
                }
                // LeviathanController is synced by BossSyncManager; 0-S Wicked is synced authoritatively by SecretLevelsSync
                if (st.Eid.enemyType == EnemyType.Leviathan || st.Eid.enemyType == EnemyType.Wicked) continue;
                float age = now - st.LastSeenSnapshotTime;
                if (age > 4.0f)
                {
                    _activeClientIds.Remove(st.NetId);
                    int last = _activeClientStates.Count - 1;
                    _activeClientStates[i] = _activeClientStates[last];
                    _activeClientStates.RemoveAt(last);
                    continue;
                }

                bool inBossAction = bosses != null && bosses.IsBossInSyncedAction(st.NetId);
                bool localPulling = LocalWhiplashPullNetId != 0u && st.NetId == LocalWhiplashPullNetId;
                float alpha = inBossAction ? bossActionAlpha : normalAlpha;
                float snapDistSq = inBossAction ? 100f : 36f;

                Transform t = st.Eid.transform;
                Vector3 desired = st.TargetPos + st.TargetVel * Mathf.Clamp(age, 0f, 0.08f);
                float distSq = (t.position - desired).sqrMagnitude;

                if (localPulling)
                {
                    if (distSq > 64f)
                    {
                        t.position = Vector3.Lerp(t.position, desired, 0.25f);
                    }
                    continue;
                }

                if (st.PendingCgGridSettle)
                {
                    t.SetPositionAndRotation(desired, st.TargetRot);
                    continue;
                }

                // Mannequins climb walls/ceilings off-NavMesh on Host; disable client NavMeshAgent & Rigidbody gravity
                // so Unity never snaps them back to the floor between Host snapshots (eliminates wild teleport jitter!).
                if (st.Eid.enemyType == EnemyType.Mannequin)
                {
                    if (st.Agent != null && st.Agent.enabled) st.Agent.enabled = false;
                    if (st.Rb != null && !st.Rb.isKinematic) st.Rb.isKinematic = true;
                }

                bool movedTransform = false;
                if (distSq > snapDistSq)
                {
                    t.SetPositionAndRotation(desired, st.TargetRot);
                    movedTransform = true;
                }
                else if (distSq > 0.0004f || Quaternion.Angle(t.rotation, st.TargetRot) > 0.45f)
                {
                    Vector3 pos = Vector3.Lerp(t.position, desired, alpha);
                    Quaternion rot = Quaternion.Slerp(t.rotation, st.TargetRot, alpha);
                    t.SetPositionAndRotation(pos, rot);
                    movedTransform = true;
                }

                // Keep NavMeshAgent synced smoothly; throttle Warp so fast bosses never thrash pathfinding every frame
                if (movedTransform && st.Agent != null && st.Agent.enabled && st.Agent.isOnNavMesh)
                {
                    if ((st.Agent.nextPosition - t.position).sqrMagnitude > 36f && now - st.LastAgentWarpTime > 0.35f)
                    {
                        st.LastAgentWarpTime = now;
                        st.Agent.Warp(t.position);
                    }
                    else
                    {
                        st.Agent.nextPosition = t.position;
                    }
                }

                if (st.Rb != null && !st.Rb.isKinematic && (movedTransform || st.TargetVel.sqrMagnitude > 0.04f))
                {
                    if (movedTransform) st.Rb.position = t.position;
                    st.Rb.velocity = st.TargetVel;
                }

                // Throttle Animator crossfades BEFORE native IsInTransition/GetCurrentAnimatorStateInfo calls,
                // and skip distant enemies (>45m) on big maps!
                if (st.Anim != null && st.TargetAnimHash != 0 && now - st.LastAnimCrossFadeTime > 0.45f &&
                    (st.IsBoss || !hasLocalPos || (t.position - localPos).sqrMagnitude <= 2025f))
                {
                    if (st.Anim.isActiveAndEnabled && st.Anim.layerCount > 0 && !st.Anim.IsInTransition(0))
                    {
                        AnimatorStateInfo cur = st.Anim.GetCurrentAnimatorStateInfo(0);
                        if (cur.shortNameHash != st.TargetAnimHash)
                        {
                            st.LastAnimCrossFadeTime = now;
                            st.Anim.CrossFadeInFixedTime(st.TargetAnimHash, 0.08f, 0, st.TargetAnimTime);
                        }
                        else
                        {
                            st.LastAnimCrossFadeTime = now;
                        }
                    }
                }
            }
        }

        private void OnEnemyBatchReceived(byte fromPeer, NetReader r)
        {
            if (_session.IsHost) return;
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene) return;
            MpRuntime.Instance?.FlushPendingCheckpointRoomsIfNeeded();
            uint tick = r.ReadUInt();
            int count = r.ReadByte();
            float now = Time.realtimeSinceStartup;
            for (int i = 0; i < count; i++)
            {
                uint netId = r.ReadUInt();
                Vector3 pos = r.ReadVector3();
                Quaternion rot = r.ReadQuaternionCompact();
                Vector3 vel = r.ReadVector3();
                float hp = r.ReadFloat();
                ushort flags = r.ReadUShort();
                byte targetPlayer = r.ReadByte();
                int animHash = r.ReadInt();
                float animTime = r.ReadFloat();
                bool anyRad = (flags & (FlagSpeedBuff | FlagHealthBuff | FlagDamageBuff)) != 0;
                float radTier = anyRad ? r.ReadFloat() : 1f;

                if (_deadNetIds.Contains(netId)) continue;
                if (!ByNetId.TryGetValue(netId, out EnemyNetState st) || st.Eid == null ||
                    (!st.IsDynamic && (StablePathId.IsInCheckpointTemplate(st.Eid.transform) || st.Eid.transform.position.x > 8000f)))
                {
                    if (st?.Eid != null && (StablePathId.IsInCheckpointTemplate(st.Eid.transform) || st.Eid.transform.position.x > 8000f))
                    {
                        PruneInvalidEntries();
                    }
                    QueueMissingEnemyResolve(netId);
                    continue;
                }
                if (tick < st.LastSnapshotTick) continue;
                st.LastSnapshotTick = tick;

                EnemyIdentifier eid = st.Eid;
                if (!eid.gameObject.activeInHierarchy && !StablePathId.IsInCheckpointTemplate(eid.transform))
                {
                    WakeEnemy(eid);
                }

                st.TargetPos = pos;
                st.TargetRot = rot;
                st.TargetVel = vel;
                st.HasTargetPose = true;
                st.TargetPlayerId = targetPlayer;
                st.LastFlags = flags;
                st.TargetAnimHash = animHash;
                st.TargetAnimTime = animTime;
                st.LastSeenSnapshotTime = now;
                st.UnseenWakeAttempts = 0;
                _missingResolveQueue.Remove(netId);
                _missingFirstSeenAt.Remove(netId);
                _missingLastReqAt.Remove(netId);
                if (!eid.dead && _activeClientIds.Add(st.NetId))
                {
                    _activeClientStates.Add(st);
                }

                if (eid.dead) continue;

                Enemy liveBase = ResolveBaseEnemy(eid, st);
                bool dontDie = (flags & FlagDontDie) != 0;
                float clampedHp = dontDie ? hp : Mathf.Max(hp, 0.01f);
                if (Mathf.Abs(clampedHp - st.LastHp) > 0.005f || Mathf.Abs(clampedHp - eid.health) > 0.05f)
                {
                    ApplyEnemyHpDirect(eid, clampedHp, st);
                    st.LastHp = clampedHp;
                }

                // Sync modifiers only when changed
                bool wantSand = (flags & FlagSandified) != 0;
                bool wantBless = (flags & FlagBlessed) != 0;
                bool wantEnrage = st.Enrageable != null && (flags & FlagEnraged) != 0;
                bool needMod = (wantSand != eid.sandified) || (wantBless != eid.blessed) ||
                               (st.Enrageable != null && wantEnrage != st.Enrageable.isEnraged);
                if (needMod)
                {
                    using (SyncScope.EnterRemote())
                    using (PerfProfiler.EnterExternalGameCall())
                    {
                        if (wantSand && !eid.sandified) eid.Sandify(false);
                        else if (!wantSand && eid.sandified) eid.Desandify(false);
                        if (wantBless && !eid.blessed) eid.Bless(false);
                        else if (!wantBless && eid.blessed) eid.Unbless(false);
                        if (st.Enrageable != null)
                        {
                            if (wantEnrage && !st.Enrageable.isEnraged) st.Enrageable.Enrage();
                            else if (!wantEnrage && st.Enrageable.isEnraged) st.Enrageable.UnEnrage();
                        }
                    }
                }

                if (liveBase != null)
                {
                    liveBase.parryable = (flags & FlagParryable) != 0;
                }

                SyncRadiance(eid, (flags & FlagSpeedBuff) != 0, (flags & FlagHealthBuff) != 0, (flags & FlagDamageBuff) != 0, radTier);
            }
        }

        private static void SyncRadiance(EnemyIdentifier eid, bool speed, bool health, bool damage, float tier)
        {
            bool changed = eid.speedBuff != speed || eid.healthBuff != health || eid.damageBuff != damage ||
                           ((speed || health || damage) && Mathf.Abs(eid.radianceTier - tier) > 0.01f);
            if (!changed) return;
            eid.radianceTier = Mathf.Max(1f, tier);
            eid.speedBuffRequests = speed ? 1 : 0;
            eid.healthBuffRequests = health ? 1 : 0;
            eid.damageBuffRequests = damage ? 1 : 0;
            try
            {
                eid.UpdateBuffs();
            }
            catch { }
        }

        public void HostWakeAndSync(EnemyIdentifier eid)
        {
            if (eid == null) return;
            WakeEnemy(eid);
            EnemyNetState st = RegisterOrGetEnemy(eid);
            if (_session.IsHost && st != null && st.NetId != 0u)
            {
                uint netId = st.NetId;
                _session.SendToAllClients(PacketType.EnemyWake, DeliveryChannel.ReliableOrdered, w => w.WriteUInt(netId));
            }
        }

        public void BroadcastBossHpConfirm(uint netId, float hp, Vector3 pos)
        {
            if (!_session.IsHost || netId == 0u) return;
            _session.SendToAllClients(PacketType.EnemyDamageConfirm, DeliveryChannel.ReliableUnordered, w =>
            {
                w.WriteUInt(netId);
                w.WriteFloat(hp);
                w.WriteBool(false);
                w.WriteBool(false);
                w.WriteVector3(pos);
            });
        }

        private static bool IsHeuristicReconcileExcluded(EnemyType t)
        {
            return t == EnemyType.Wicked || t == EnemyType.Leviathan || t == EnemyType.Minos ||
                   t == EnemyType.Idol || t == EnemyType.Deathcatcher;
        }

        private bool IsPeerInSameSceneAsHost(byte peerId)
        {
            if (!_session.IsHost) return false;
            if (!_session.Players.TryGetValue(peerId, out PlayerInfo pi) || pi == null || string.IsNullOrEmpty(pi.SceneName))
                return false;
            return string.Equals(pi.SceneName, SessionManager.GetSafeSceneName(), StringComparison.Ordinal);
        }

        private void SendRebindNetIdToPeer(byte peerId, uint oldClientNetId, uint newHostNetId)
        {
            if (!_session.IsHost || oldClientNetId == 0u || newHostNetId == 0u || oldClientNetId == newHostNetId) return;
            _session.SendPacket(peerId, PacketType.EnemyReconcile, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(3);
                w.WriteUInt(oldClientNetId);
                w.WriteUInt(newHostNetId);
            });
        }

        private void RebindEnemyNetId(EnemyNetState st, uint newNetId)
        {
            if (st == null || st.Eid == null || newNetId == 0u) return;
            uint oldId = st.NetId;
            if (oldId != newNetId)
            {
                if (ByNetId.TryGetValue(oldId, out EnemyNetState prev) && prev == st)
                    ByNetId.Remove(oldId);
                _activeClientIds.Remove(oldId);
                st.NetId = newNetId;
                ByNetId[newNetId] = st;
            }
            st.UnseenWakeAttempts = 0;
            _missingResolveQueue.Remove(newNetId);
            _missingFirstSeenAt.Remove(newNetId);
            _missingLastReqAt.Remove(newNetId);
            _deadNetIds.Remove(newNetId);
            _pendingDeadNetIds.Remove(newNetId);
            if (!st.Eid.dead && st.Eid.gameObject.activeInHierarchy && _activeClientIds.Add(newNetId))
            {
                if (!_activeClientStates.Contains(st)) _activeClientStates.Add(st);
            }
        }

        private EnemyNetState TryFindUnmatchedClientEnemy(EnemyType type, Vector3 pos, float activeRadius, float inactiveRadius)
        {
            float now = Time.realtimeSinceStartup;
            float bestActiveSq = activeRadius * activeRadius;
            EnemyNetState bestActive = null;
            float bestInactiveSq = inactiveRadius * inactiveRadius;
            EnemyNetState bestInactive = null;

            foreach (var kv in ByEid)
            {
                EnemyNetState st = kv.Value;
                EnemyIdentifier eid = kv.Key;
                if (st == null || eid == null || eid.dead || eid.enemyType != type || st.IsDynamic) continue;
                if (StablePathId.IsInCheckpointTemplate(eid.transform) || eid.transform.position.x > 8000f) continue;

                float dSq = (eid.transform.position - pos).sqrMagnitude;
                if (eid.gameObject.activeInHierarchy)
                {
                    // Only rebind active enemies that are NOT currently receiving Host snapshots
                    if (now - st.LastSeenSnapshotTime > 1.0f && dSq < bestActiveSq)
                    {
                        bestActiveSq = dSq;
                        bestActive = st;
                    }
                }
                else
                {
                    if (st.LastSeenSnapshotTime <= 0.01f && dSq < bestInactiveSq)
                    {
                        bestInactiveSq = dSq;
                        bestInactive = st;
                    }
                }
            }
            return bestActive ?? bestInactive;
        }

        private bool HasNearbyDeadOfType(EnemyType type, Vector3 pos, float radius)
        {
            float maxSq = radius * radius;
            foreach (var kv in ByEid)
            {
                EnemyIdentifier eid = kv.Key;
                if (eid == null || !eid.dead || eid.enemyType != type) continue;
                if (StablePathId.IsInCheckpointTemplate(eid.transform) || eid.transform.position.x > 8000f) continue;
                if ((eid.transform.position - pos).sqrMagnitude <= maxSq)
                    return true;
            }
            return false;
        }

        private bool HasNearbyAliveOfType(EnemyType type, Vector3 pos, float radius)
        {
            float maxSq = radius * radius;
            foreach (var kv in ByEid)
            {
                EnemyIdentifier eid = kv.Key;
                if (eid == null || eid.dead || eid.enemyType != type) continue;
                if (StablePathId.IsInCheckpointTemplate(eid.transform) || eid.transform.position.x > 8000f) continue;
                if ((eid.transform.position - pos).sqrMagnitude <= maxSq)
                    return true;
            }
            return false;
        }

        private void OnEnemyReconcileReceived(byte fromPeer, NetReader r)
        {
            if (r.Remaining < 1) return;
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene) return;
            byte op = r.ReadByte();
            MpRuntime.Instance?.FlushPendingCheckpointRoomsIfNeeded();

            if (op == 1)
            {
                // Client -> Host: RequestMissing(hostNetId)
                if (!_session.IsHost || r.Remaining < 4) return;
                uint hostNetId = r.ReadUInt();
                if (_deadNetIds.Contains(hostNetId))
                {
                    _session.SendPacket(fromPeer, PacketType.EnemyDeath, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteUInt(hostNetId);
                        w.WriteBool(false);
                        w.WriteVector3(Vector3.zero);
                    });
                    return;
                }
                if (!ByNetId.TryGetValue(hostNetId, out EnemyNetState st) || st?.Eid == null ||
                    (!st.IsDynamic && StablePathId.IsInCheckpointTemplate(st.Eid.transform)))
                    return;

                EnemyIdentifier e = st.Eid;
                if (e.dead)
                {
                    _deadNetIds.Add(hostNetId);
                    _session.SendPacket(fromPeer, PacketType.EnemyDeath, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteUInt(hostNetId);
                        w.WriteBool(e.exploded);
                        w.WriteVector3(Vector3.zero);
                        w.WriteByte(st.LastAttackerPeerId);
                    });
                    return;
                }

                ushort flags = 0;
                if (e.sandified) flags |= FlagSandified;
                if (e.blessed) flags |= FlagBlessed;
                if (e.puppet) flags |= FlagPuppet;
                if (e.speedBuff) flags |= FlagSpeedBuff;
                if (e.healthBuff) flags |= FlagHealthBuff;
                if (e.damageBuff) flags |= FlagDamageBuff;
                Enemy liveBase = ResolveBaseEnemy(e, st);
                if (liveBase != null && liveBase.dontDie) flags |= FlagDontDie;

                Vector3 pos = e.transform.position;
                Quaternion rot = e.transform.rotation;
                float hp = ReadEnemyHealth(st);
                float radTier = e.radianceTier;
                string cleanName = StablePathId.CleanName(e.gameObject.name);
                bool activeInHierarchy = e.gameObject.activeInHierarchy;

                _session.SendPacket(fromPeer, PacketType.EnemyReconcile, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(2);
                    w.WriteUInt(hostNetId);
                    w.WriteInt((int)e.enemyType);
                    w.WriteVector3(pos);
                    w.WriteQuaternionCompact(rot);
                    w.WriteFloat(hp);
                    w.WriteUShort(flags);
                    w.WriteFloat(radTier);
                    w.WriteString(cleanName ?? "");
                    w.WriteBool(activeInHierarchy);
                });
                return;
            }

            if (op == 2)
            {
                // Host -> Client: SyncOrSpawn(hostNetId, type, pos, rot, hp, flags, radTier, prefabName, activeInHierarchy)
                if (!_session.IsClient || SessionManager.IsActiveSceneLoadingOrNonLevel()) return;
                uint hostNetId = r.ReadUInt();
                EnemyType enemyType = (EnemyType)r.ReadInt();
                Vector3 pos = r.ReadVector3();
                Quaternion rot = r.ReadQuaternionCompact();
                float hp = r.ReadFloat();
                ushort flags = r.ReadUShort();
                float radTier = r.ReadFloat();
                string prefabName = r.ReadString();
                bool activeInHierarchy = r.ReadBool();

                if (_deadNetIds.Contains(hostNetId)) return;

                if (ByNetId.TryGetValue(hostNetId, out EnemyNetState existing) && existing?.Eid != null &&
                    !existing.Eid.dead && !StablePathId.IsInCheckpointTemplate(existing.Eid.transform))
                {
                    if (activeInHierarchy && !existing.Eid.gameObject.activeInHierarchy)
                        WakeEnemy(existing.Eid);
                    if (hp > 0f) ApplyEnemyHpDirect(existing.Eid, hp, existing);
                    existing.TargetPos = pos;
                    existing.TargetRot = rot;
                    existing.HasTargetPose = true;
                    existing.LastSeenSnapshotTime = Time.realtimeSinceStartup;
                    existing.UnseenWakeAttempts = 0;
                    _missingResolveQueue.Remove(hostNetId);
                    _missingFirstSeenAt.Remove(hostNetId);
                    _missingLastReqAt.Remove(hostNetId);
                    return;
                }

                // 1. First try matching an unmatched local enemy of the same type near Host's position (fixes sibling-index / Clone ID drift)
                bool isBoss = IsUniqueBossType(enemyType);
                EnemyNetState match = TryFindUnmatchedClientEnemy(enemyType, pos, isBoss ? 45f : 18f, isBoss ? 40f : 12f);
                if (match != null && match.Eid != null)
                {
                    uint prevId = match.NetId;
                    RebindEnemyNetId(match, hostNetId);
                    if (activeInHierarchy && !match.Eid.gameObject.activeInHierarchy)
                        WakeEnemy(match.Eid);
                    if (hp > 0f) ApplyEnemyHpDirect(match.Eid, hp, match);
                    match.TargetPos = pos;
                    match.TargetRot = rot;
                    match.HasTargetPose = true;
                    match.LastSeenSnapshotTime = Time.realtimeSinceStartup;
                    Plugin.Log?.LogInfo($"[EnemySync] Rebound local {enemyType} (#{prevId} -> #{hostNetId}) near {pos}");
                    return;
                }

                // 2. No local enemy exists (e.g. host-only runtime spawn in custom level): spawn a synced fallback copy!
                if (!activeInHierarchy || IsHeuristicReconcileExcluded(enemyType)) return;
                bool spd = (flags & FlagSpeedBuff) != 0;
                bool hpb = (flags & FlagHealthBuff) != 0;
                bool dmg = (flags & FlagDamageBuff) != 0;
                bool puppet = (flags & FlagPuppet) != 0;
                bool sand = (flags & FlagSandified) != 0;
                GameObject go;
                using (PerfProfiler.EnterExternalGameCall())
                {
                    go = SpawnEnemyPrefab(enemyType, pos, rot, spd, hpb, dmg, puppet, sand, radTier, prefabName, false, true);
                }
                if (go == null) return;
                EnemyIdentifier spawnedEid = go.GetComponentInChildren<EnemyIdentifier>(true);
                if (spawnedEid != null)
                {
                    EnemyNetState spawnedSt = RegisterOrGetEnemy(spawnedEid, hostNetId, isDynamic: true);
                    if (hp > 0f) ApplyEnemyHpDirect(spawnedEid, hp, spawnedSt);
                    if (spawnedSt != null)
                    {
                        spawnedSt.TargetPos = pos;
                        spawnedSt.TargetRot = rot;
                        spawnedSt.HasTargetPose = true;
                        spawnedSt.LastSeenSnapshotTime = Time.realtimeSinceStartup;
                        if (_activeClientIds.Add(hostNetId) && !_activeClientStates.Contains(spawnedSt))
                            _activeClientStates.Add(spawnedSt);
                    }
                    _missingResolveQueue.Remove(hostNetId);
                    _missingFirstSeenAt.Remove(hostNetId);
                    _missingLastReqAt.Remove(hostNetId);
                    _totalSpawnEventsReceived++;
                    Plugin.Log?.LogInfo($"[EnemySync] Spawned missing host enemy {enemyType} (#{hostNetId}) at {pos}");
                }
                return;
            }

            if (op == 3)
            {
                // Host -> Client: RebindNetId(oldClientNetId, newHostNetId)
                if (!_session.IsClient || r.Remaining < 8) return;
                uint oldClientNetId = r.ReadUInt();
                uint newHostNetId = r.ReadUInt();
                if (oldClientNetId == 0u || newHostNetId == 0u || oldClientNetId == newHostNetId) return;
                if (ByNetId.TryGetValue(newHostNetId, out EnemyNetState existingTarget) &&
                    existingTarget?.Eid != null && !existingTarget.Eid.dead &&
                    existingTarget.Eid.gameObject.activeInHierarchy &&
                    !StablePathId.IsInCheckpointTemplate(existingTarget.Eid.transform))
                {
                    // Target ID already has a live active local enemy; do not clobber it.
                    return;
                }
                if (ByNetId.TryGetValue(oldClientNetId, out EnemyNetState oldSt) && oldSt?.Eid != null && !oldSt.Eid.dead)
                {
                    RebindEnemyNetId(oldSt, newHostNetId);
                    oldSt.LastSeenSnapshotTime = Time.realtimeSinceStartup;
                    Plugin.Log?.LogInfo($"[EnemySync] Rebound client enemy #{oldClientNetId} -> host #{newHostNetId} ({oldSt.Eid.enemyType})");
                }
            }
        }

        private void OnEnemyWakeReceived(byte fromPeer, NetReader r)
        {
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene) return;
            uint netId = r.ReadUInt();
            bool hasMeta = r.Remaining >= 17;
            EnemyType clientType = hasMeta ? (EnemyType)r.ReadInt() : EnemyType.Filth;
            Vector3 clientPos = hasMeta ? r.ReadVector3() : Vector3.zero;
            byte attempt = hasMeta ? r.ReadByte() : (byte)1;

            MpRuntime.Instance?.FlushPendingCheckpointRoomsIfNeeded();

            if (_session.IsClient)
            {
                if (_deadNetIds.Contains(netId)) return;
                if (!ByNetId.TryGetValue(netId, out EnemyNetState cst) || cst.Eid == null ||
                    StablePathId.IsInCheckpointTemplate(cst.Eid.transform))
                {
                    if (Time.realtimeSinceStartup >= _nextWakeScanTime)
                    {
                        _nextWakeScanTime = Time.realtimeSinceStartup + 3.0f;
                        using (PerfProfiler.EnterExternalGameCall())
                        {
                            ScanSceneEnemies();
                        }
                        ByNetId.TryGetValue(netId, out cst);
                    }
                    else
                    {
                        QueueMissingEnemyResolve(netId);
                    }
                }
                if (cst?.Eid != null && !cst.Eid.dead && !cst.Eid.gameObject.activeInHierarchy && !StablePathId.IsInCheckpointTemplate(cst.Eid.transform))
                {
                    WakeEnemy(cst.Eid);
                }
                return;
            }
            if (!_session.IsHost) return;
            if (_deadNetIds.Contains(netId))
            {
                _session.SendPacket(fromPeer, PacketType.EnemyDeath, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteUInt(netId);
                    w.WriteBool(false);
                    w.WriteVector3(Vector3.zero);
                });
                return;
            }

            if (!ByNetId.TryGetValue(netId, out EnemyNetState st) || st?.Eid == null ||
                (!st.IsDynamic && StablePathId.IsInCheckpointTemplate(st.Eid.transform)))
            {
                float now = Time.realtimeSinceStartup;
                if (now - _lastHostWakeRescanAt >= 2.5f)
                {
                    _lastHostWakeRescanAt = now;
                    using (PerfProfiler.EnterExternalGameCall())
                    {
                        ScanSceneEnemies();
                    }
                    ByNetId.TryGetValue(netId, out st);
                }
            }

            if (st != null && st.Eid != null && (st.IsDynamic || !StablePathId.IsInCheckpointTemplate(st.Eid.transform)))
            {
                if (st.Eid.dead)
                {
                    _deadNetIds.Add(netId);
                    _session.SendPacket(fromPeer, PacketType.EnemyDeath, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteUInt(netId);
                        w.WriteBool(st.Eid.exploded);
                        w.WriteVector3(Vector3.zero);
                    });
                    return;
                }
                if (!st.Eid.gameObject.activeInHierarchy)
                {
                    using (PerfProfiler.EnterExternalGameCall())
                    {
                        WakeEnemy(st.Eid);
                    }
                }
                st.LastSentTime = 0f;
                return;
            }

            // Host has no exact netId match: try matching by (enemyType, pos) or safely reaping a confirmed Client-only ghost!
            if (!hasMeta) return;
            bool isBoss = IsUniqueBossType(clientType);
            EnemyNetState nearAlive = FindNearestAliveByType(clientType, clientPos, isBoss ? 38f : 14f);
            if (nearAlive != null && nearAlive.Eid != null && !StablePathId.IsInCheckpointTemplate(nearAlive.Eid.transform))
            {
                if (!nearAlive.Eid.gameObject.activeInHierarchy)
                {
                    using (PerfProfiler.EnterExternalGameCall())
                    {
                        WakeEnemy(nearAlive.Eid);
                    }
                }
                nearAlive.LastSentTime = 0f;
                SendRebindNetIdToPeer(fromPeer, netId, nearAlive.NetId);
                return;
            }

            if (IsHeuristicReconcileExcluded(clientType)) return;
            if (!IsPeerInSameSceneAsHost(fromPeer)) return;
            if (Time.realtimeSinceStartup - _sceneEnteredAt < 4.0f) return;

            bool deadNearby = HasNearbyDeadOfType(clientType, clientPos, 18f);
            if (deadNearby || attempt >= 3)
            {
                Plugin.Log?.LogInfo($"[EnemySync] Reaping client-only ghost {clientType} (#{netId}, attempt={attempt}, deadNearby={deadNearby}) at {clientPos}");
                _session.SendPacket(fromPeer, PacketType.EnemyDeath, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteUInt(netId);
                    w.WriteBool(false);
                    w.WriteVector3(Vector3.zero);
                });
            }
        }

        private void OnEnemySpawnReceived(byte fromPeer, NetReader r)
        {
            if (_session.IsHost) return;
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene) return;
            uint netId = r.ReadUInt();
            EnemyType enemyType = (EnemyType)r.ReadInt();
            Vector3 pos = r.ReadVector3();
            Quaternion rot = r.ReadQuaternionCompact();
            bool speedBuff = r.ReadBool();
            bool healthBuff = r.ReadBool();
            bool damageBuff = r.ReadBool();
            bool puppet = r.ReadBool();
            bool sandified = r.ReadBool();
            float hp = r.ReadFloat();
            float radTier = r.ReadFloat();
            string prefabName = r.ReadString();
            bool isCyberGrind = r.ReadBool();
            bool activeSelf = r.ReadBool();
            int spawnWave = r.Remaining >= 4 ? r.ReadInt() : 0;

            if (_deadNetIds.Contains(netId)) return;
            if (ByNetId.TryGetValue(netId, out EnemyNetState existing) && existing.Eid != null)
                return;

            GameObject go;
            using (PerfProfiler.EnterExternalGameCall())
            {
                go = SpawnEnemyPrefab(enemyType, pos, rot, speedBuff, healthBuff, damageBuff, puppet, sandified, radTier, prefabName, isCyberGrind, activeSelf);
            }
            if (go == null) return;

            if (isCyberGrind)
            {
                MpRuntime.Instance?.CyberGrind?.RegisterClientSpawnedEnemy(go);
            }

            EnemyIdentifier eid = go.GetComponentInChildren<EnemyIdentifier>(true);
            if (eid != null)
            {
                EnemyNetState st = RegisterOrGetEnemy(eid, netId, true);
                if (hp > 0f) ApplyEnemyHpDirect(eid, hp);
                if (st != null)
                {
                    st.TargetPos = pos;
                    st.TargetRot = rot;
                    st.HasTargetPose = true;
                    st.LastSeenSnapshotTime = Time.realtimeSinceStartup;
                    st.SpawnWave = spawnWave;
                    if (isCyberGrind)
                    {
                        EndlessGrid eg = MonoSingleton<EndlessGrid>.Instance;
                        if (eg != null && (CgIncompleteBlocksRef(eg) > 0 || CgIncompletePrefabsRef(eg) > 0))
                        {
                            st.OriginalKinematic = st.Rb != null && st.Rb.isKinematic;
                            if (st.Agent != null) st.Agent.enabled = false;
                            if (st.Rb != null)
                            {
                                st.Rb.velocity = Vector3.zero;
                                st.Rb.isKinematic = true;
                            }
                            st.PendingCgGridSettle = true;
                        }
                    }
                }
                _totalSpawnEventsReceived++;
            }
        }

        public GameObject SpawnEnemyPrefab(
            EnemyType enemyType,
            Vector3 pos,
            Quaternion rot,
            bool speedBuff,
            bool healthBuff,
            bool damageBuff,
            bool puppet,
            bool sandified,
            float radTier = 1f,
            string prefabName = "",
            bool isCyberGrind = false,
            bool activeSelf = true)
        {
            GameObject prefab = null;
            if (isCyberGrind && MpRuntime.Instance?.CyberGrind != null)
            {
                prefab = MpRuntime.Instance.CyberGrind.TryGetCyberGrindPrefab(enemyType, prefabName);
            }
            if (prefab == null && DefaultReferenceManager.Instance != null)
            {
                prefab = DefaultReferenceManager.Instance.GetEnemyPrefab(enemyType);
            }
            if (prefab == null && _scenePrefabFallbacks.TryGetValue(enemyType, out GameObject fb))
            {
                prefab = fb;
            }
            if (prefab == null)
            {
                Plugin.Log?.LogWarning($"[EnemySync] No prefab found for EnemyType.{enemyType} (name='{prefabName}', cg={isCyberGrind})");
                return null;
            }

            using (SyncScope.EnterRemote())
            {
                GameObject go = UnityEngine.Object.Instantiate(prefab, pos, rot);
                go.SetActive(activeSelf);
                EnemyIdentifier eid = go.GetComponentInChildren<EnemyIdentifier>(true);
                if (eid != null)
                {
                    if (puppet) eid.puppet = true;
                    if (sandified) eid.Sandify(false);
                    if (speedBuff || healthBuff || damageBuff)
                    {
                        SyncRadiance(eid, speedBuff, healthBuff, damageBuff, radTier);
                    }
                }
                return go;
            }
        }

        public void RequestDamageFromClient(
            EnemyIdentifier eid,
            GameObject targetPart,
            Vector3 force,
            Vector3 hitPoint,
            float damage,
            float critMult,
            string hitter,
            bool tryExplode,
            bool ignoreMult,
            bool fromExplosion,
            bool instaKill,
            bool splatter,
            GameObject sourceWeapon = null)
        {
            if (!_session.IsClient || !_session.IsConnected || eid == null) return;
            EnemyNetState st = RegisterOrGetEnemy(eid);
            if (st == null || _deadNetIds.Contains(st.NetId)) return;
            st.LastDamageLocalTime = Time.realtimeSinceStartup;

            string partPath = (targetPart != null && targetPart.transform != eid.transform)
                ? StablePathId.GetRelativePath(eid.transform, targetPart.transform)
                : "";
            Vector3 localOffset = eid.transform.InverseTransformPoint(hitPoint);

            if (!instaKill && !splatter)
            {
                SpawnClientBloodHeal(eid, targetPart, damage, critMult, fromExplosion, hitter);
            }

            // Allow Client Knuckleblaster (heavypunch) and Jackhammer (hammer) to immediately break Gutterman's shield
            // with full local GUARD BREAK flash + sound + style, synced to Host & all peers via Patch_Gutterman_ShieldBreak.
            if (!eid.dead && eid.enemyType == EnemyType.Gutterman &&
                (hitter == "heavypunch" || hitter == "hammer") &&
                eid.TryGetComponent<Gutterman>(out Gutterman localGm) && localGm.hasShield)
            {
                localGm.ShieldBreak(player: true, flash: true);
            }

            // Award authentic local hit style (weapon freshness, airTime, shotgunhit/nailhit/revolver/etc.)
            // and cache exact hit context so when Host confirms our kill we award full kill style!
            if (!eid.dead && !eid.blessed && !eid.puppet &&
                hitter != "secret" && hitter != "terminalvelocity" && hitter != "deathzone")
            {
                string styleHitter = string.IsNullOrEmpty(hitter) ? "revolver" : hitter;
                string styleEnemyType = DetermineEnemyStyleType(eid, st);
                string hitLimb = DetermineHitLimb(targetPart);
                if (sourceWeapon != null && eid.hitterWeapons != null)
                {
                    string wKey = sourceWeapon.name;
                    if (!string.IsNullOrEmpty(wKey) && !eid.hitterWeapons.Contains(wKey))
                        eid.hitterWeapons.Add(wKey);
                }
                Nail activeNail = ActiveClientNail;
                int nailMagCount = activeNail != null && activeNail.magnets != null ? activeNail.magnets.Count : 0;
                bool nailLaunched = activeNail != null && F_NailLaunched(activeNail);
                bool nailSaw = activeNail != null && activeNail.sawblade;

                _clientLastHits[st.NetId] = new ClientHitStyleInfo
                {
                    Hitter = styleHitter,
                    EnemyType = styleEnemyType,
                    HitLimb = hitLimb,
                    SourceWeapon = sourceWeapon,
                    HitAt = Time.realtimeSinceStartup,
                    NailMagnetCount = nailMagCount,
                    NailLaunched = nailLaunched,
                    NailSawblade = nailSaw
                };
                if (!instaKill && !splatter && MonoSingleton<StyleCalculator>.Instance != null)
                {
                    try
                    {
                        MonoSingleton<StyleCalculator>.Instance.HitCalculator(styleHitter, styleEnemyType, hitLimb, false, eid, sourceWeapon);
                    }
                    catch { }
                }
            }

            _session.SendToHost(PacketType.EnemyDamageRequest, DeliveryChannel.ReliableUnordered, w =>
            {
                w.WriteUInt(st.NetId);
                w.WriteInt((int)eid.enemyType);
                w.WriteVector3(eid.transform.position);
                w.WriteString(partPath ?? "");
                w.WriteVector3(localOffset);
                w.WriteVector3(force);
                w.WriteFloat(damage);
                w.WriteFloat(critMult);
                w.WriteString(hitter ?? "");
                w.WriteBool(tryExplode);
                w.WriteBool(ignoreMult);
                w.WriteBool(fromExplosion);
                w.WriteBool(instaKill);
                w.WriteBool(splatter);
            });

            eid.hitterAttributes?.Clear();
        }

        private static void SpawnClientBloodHeal(EnemyIdentifier eid, GameObject targetPart, float damage, float critMult, bool fromExplosion, string hitter)
        {
            if (eid == null || eid.sandified || eid.blessed || hitter == "fire") return;
            // Cap client blood-heal spawns per frame so mega-explosions hitting 20 mobs never flood Bloodsplatter colliders/particles in 1 frame
            int frame = Time.frameCount;
            if (_clientBloodFrame != frame)
            {
                _clientBloodFrame = frame;
                _clientBloodThisFrame = 0;
            }
            if (_clientBloodThisFrame >= 3) return;
            BloodsplatterManager bsm = MonoSingleton<BloodsplatterManager>.Instance;
            float amount = damage + damage * critMult;
            if (bsm == null || amount <= 0f) return;
            _clientBloodThisFrame++;
            try
            {
                GameObject gore = bsm.GetGore(amount >= 1f ? GoreType.Limb : GoreType.Small, eid, fromExplosion);
                if (gore == null) return;
                gore.transform.position = (targetPart != null ? targetPart.transform : eid.transform).position;
                GoreZone gz = eid.GetGoreZone();
                if (gz != null && gz.goreZone != null)
                {
                    gore.transform.SetParent(gz.goreZone, true);
                }
                Bloodsplatter sp = gore.GetComponent<Bloodsplatter>();
                if (sp != null) sp.GetReady();
            }
            catch { }
        }

        private static string DetermineHitLimb(GameObject targetPart)
        {
            if (targetPart == null) return "body";
            if (targetPart.CompareTag("Head") || targetPart.CompareTag("EndLimb")) return "head";
            if (targetPart.CompareTag("Limb")) return "limb";
            return "body";
        }

        private static string DetermineEnemyStyleType(EnemyIdentifier eid, EnemyNetState st)
        {
            if (eid == null) return "machine";
            if (eid.enemyClass == EnemyClass.Machine && eid.enemyType == EnemyType.Drone) return "drone";
            if (st?.BaseEnemy != null)
            {
                if (st.BaseEnemy.isZombie) return "zombie";
                if (st.BaseEnemy.isStatue || st.BaseEnemy.isSpider || st.BaseEnemy.bigKill) return "spider";
                if (st.BaseEnemy.isMachine) return "machine";
            }
            if (eid.enemyClass == EnemyClass.Husk) return "zombie";
            if (eid.enemyClass == EnemyClass.Demon || eid.isBoss) return "spider";
            return "machine";
        }

        private void AwardClientKillStyleIfLocalKiller(uint netId, byte killerPeerId, EnemyNetState st)
        {
            if (!_session.IsClient || killerPeerId != _session.LocalPlayerId)
            {
                _clientLastHits.Remove(netId);
                return;
            }
            if (!_clientLastHits.TryGetValue(netId, out ClientHitStyleInfo hit))
                return;
            _clientLastHits.Remove(netId);
            if (Time.realtimeSinceStartup - hit.HitAt > 5.0f)
                return;
            EnemyIdentifier eid = st?.Eid;
            if (eid == null || eid.puppet) return;

            try
            {
                StyleCalculator scalc = MonoSingleton<StyleCalculator>.Instance;
                StyleHUD shud = MonoSingleton<StyleHUD>.Instance;
                if (st.BaseEnemy != null && st.BaseEnemy.gc != null && !st.BaseEnemy.gc.onGround && shud != null)
                {
                    if (hit.Hitter == "explosion" || hit.Hitter == "ffexplosion" || hit.Hitter == "railcannon")
                        shud.AddPoints(120, "ultrakill.fireworks", hit.SourceWeapon, eid);
                    else if (hit.Hitter == "ground slam")
                        shud.AddPoints(160, "ultrakill.airslam", hit.SourceWeapon, eid);
                    else if (hit.Hitter != "deathzone" && hit.Hitter != "secret" && hit.Hitter != "terminalvelocity")
                        shud.AddPoints(50, "ultrakill.airshot", hit.SourceWeapon, eid);
                }
                if (eid.hitterWeapons != null && eid.hitterWeapons.Count > 1 && shud != null)
                {
                    shud.AddPoints(50, "ultrakill.arsenal", null, eid);
                }
                if (shud != null)
                {
                    if (hit.NailMagnetCount > 1)
                        shud.AddPoints(120, "ultrakill.bipolar", hit.SourceWeapon, eid);
                    else if (hit.NailMagnetCount == 1)
                        shud.AddPoints(60, "ultrakill.attripator", hit.SourceWeapon, eid);
                    else if (hit.NailLaunched && !hit.NailSawblade)
                        shud.AddPoints(120, "ultrakill.nailbombed", hit.SourceWeapon, eid);
                }
                if (scalc != null)
                {
                    scalc.HitCalculator(hit.Hitter, hit.EnemyType, hit.HitLimb, true, eid, hit.SourceWeapon);
                }
            }
            catch { }
        }

        public void BroadcastEnemyDeath(uint netId, bool exploded, Vector3 force, byte killerPeerId = 255)
        {
            if (!_session.IsHost || netId == 0u) return;
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene) return;
            _deadNetIds.Add(netId);
            if (ByNetId.TryGetValue(netId, out EnemyNetState dst) && dst?.Eid != null && IsUniqueBossType(dst.Eid.enemyType))
            {
                _deadUniqueBossTypes.Add(dst.Eid.enemyType);
            }
            _session.SendToAllClients(PacketType.EnemyDeath, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteUInt(netId);
                w.WriteBool(exploded);
                w.WriteVector3(force);
                w.WriteByte(killerPeerId);
            });
        }

        private EnemyNetState FindNearestAliveByType(EnemyType type, Vector3 pos, float maxDist)
        {
            float bestActiveSq = maxDist * maxDist;
            EnemyNetState bestActive = null;
            float bestInactiveSq = maxDist * maxDist;
            EnemyNetState bestInactive = null;
            foreach (var kv in ByNetId)
            {
                EnemyNetState st = kv.Value;
                if (st == null || st.Eid == null || st.Eid.dead || st.Eid.enemyType != type) continue;
                if (!st.IsDynamic && (StablePathId.IsInCheckpointTemplate(st.Eid.transform) || st.Eid.transform.position.x > 8000f)) continue;
                float dSq = (st.Eid.transform.position - pos).sqrMagnitude;
                if (st.Eid.gameObject.activeInHierarchy)
                {
                    if (dSq < bestActiveSq)
                    {
                        bestActiveSq = dSq;
                        bestActive = st;
                    }
                }
                else if (dSq < bestInactiveSq)
                {
                    bestInactiveSq = dSq;
                    bestInactive = st;
                }
            }
            return bestActive ?? bestInactive;
        }

        private void OnEnemyDamageRequestReceived(byte fromPeer, NetReader r)
        {
            if (!_session.IsHost) return;
            uint netId = r.ReadUInt();
            EnemyType enemyType = (EnemyType)r.ReadInt();
            Vector3 clientEnemyPos = r.ReadVector3();
            string partPath = r.ReadString();
            Vector3 localOffset = r.ReadVector3();
            Vector3 force = r.ReadVector3();
            float dmg = r.ReadFloat();
            float crit = r.ReadFloat();
            string hitter = r.ReadString();
            bool tryExplode = r.ReadBool();
            bool ignoreMult = r.ReadBool();
            bool fromExplosion = r.ReadBool();
            bool instaKill = r.ReadBool();
            bool splatter = r.ReadBool();

            var req = new PendingDamageRequest
            {
                FromPeer = fromPeer,
                NetId = netId,
                EnemyType = enemyType,
                ClientEnemyPos = clientEnemyPos,
                PartPath = partPath,
                LocalOffset = localOffset,
                Force = force,
                Dmg = dmg,
                Crit = crit,
                Hitter = hitter,
                TryExplode = tryExplode,
                IgnoreMult = ignoreMult,
                FromExplosion = fromExplosion,
                InstaKill = instaKill,
                Splatter = splatter,
                QueuedAt = Time.realtimeSinceStartup
            };
            int frame = Time.frameCount;
            if (_damageRequestsFrame != frame)
            {
                _damageRequestsFrame = frame;
                _damageRequestsThisFrame = 0;
            }
            // Frame-budget huge explosion bursts (>8 enemies hit in 1 frame) across consecutive frames to prevent 150ms Session spikes
            if (_damageRequestsThisFrame >= 8 && _pendingDamageQueue.Count < 64)
            {
                _pendingDamageQueue.Add(req);
                return;
            }
            _damageRequestsThisFrame++;
            ExecuteOrQueueDamageRequest(req, allowDefer: true);
        }

        private bool IsDroneUnready(EnemyIdentifier eid)
        {
            if (eid == null) return false;
            if (eid.enemyType != EnemyType.Drone && eid.enemyType != EnemyType.Virtue && eid.enemyType != EnemyType.Providence)
                return false;
            Drone d = eid.drone != null ? eid.drone : eid.GetComponent<Drone>();
            if (d == null) return false;
            return d.Enemy == null || DroneEidRef(d) == null || DroneRbRef(d) == null;
        }

        private bool EnsureBaseEnemyReady(EnemyNetState st, bool logIfUnready)
        {
            if (st == null || st.Eid == null) return false;
            if (!st.IsDynamic && StablePathId.IsInCheckpointTemplate(st.Eid.transform)) return false;

            Enemy be = ResolveBaseEnemy(st.Eid, st);
            if (be == null) return true;

            if (!be.gameObject.activeInHierarchy)
            {
                WakeEnemy(st.Eid);
                be = ResolveBaseEnemy(st.Eid, st);
                if (be == null) return true;
            }

            bool eidNull = EnemyEidRef(be) == null;
            bool gcMissing = be.isZombie && be.gc == null;
            bool droneUnready = IsDroneUnready(st.Eid);
            if (!eidNull && !gcMissing && !droneUnready) return true;

            if (logIfUnready && _loggedUnreadyEnemies.Add(be.GetInstanceID()))
            {
                Plugin.Log?.LogWarning($"[EnemySync] Unready Enemy '{st.Eid.name}' (type={st.Eid.enemyType}, id=#{st.NetId}, active={be.gameObject.activeInHierarchy}, enabled={be.enabled}, zombie={be.isZombie}, eidNull={eidNull}, gcNull={be.gc == null}, droneUnready={droneUnready}) — initializing before sync call.");
            }

            if (eidNull && be.gameObject.activeInHierarchy && be.enabled)
            {
                try
                {
                    EnemyAwakeMethod?.Invoke(be, null);
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"[EnemySync] Enemy.Awake failed on '{st.Eid.name}': {ex.Message}");
                }
                if (EnemyEidRef(be) == null)
                {
                    EnemyEidRef(be) = st.Eid;
                }
            }

            if (droneUnready && be.gameObject.activeInHierarchy)
            {
                Drone d = st.Eid.drone != null ? st.Eid.drone : st.Eid.GetComponent<Drone>();
                if (d != null)
                {
                    try { DroneAwakeMethod?.Invoke(d, null); } catch { }
                    if (DroneEidRef(d) == null) DroneEidRef(d) = st.Eid;
                }
            }

            if (be.gc == null)
            {
                be.gc = st.Eid.gce != null ? st.Eid.gce : be.GetComponentInChildren<GroundCheckEnemy>(true);
            }

            if (EnemyEidRef(be) == null || (be.isZombie && be.gc == null) || IsDroneUnready(st.Eid))
            {
                return false;
            }
            return true;
        }

        private void ProcessPendingDamageQueue(float now)
        {
            int frame = Time.frameCount;
            if (_damageRequestsFrame != frame)
            {
                _damageRequestsFrame = frame;
                _damageRequestsThisFrame = 0;
            }
            int processed = 0;
            for (int i = 0; i < _pendingDamageQueue.Count && processed < 8; )
            {
                PendingDamageRequest req = _pendingDamageQueue[i];
                bool ready = true;
                if (ByNetId.TryGetValue(req.NetId, out EnemyNetState st) && st?.Eid != null && !st.Eid.dead)
                {
                    Enemy be = ResolveBaseEnemy(st.Eid, st);
                    ready = ((be == null || (EnemyEidRef(be) != null && (!be.isZombie || be.gc != null))) && !IsDroneUnready(st.Eid)) ||
                            (now - req.QueuedAt > 0.35f);
                }
                if (!ready)
                {
                    i++;
                    continue;
                }
                _pendingDamageQueue.RemoveAt(i);
                _damageRequestsThisFrame++;
                processed++;
                ExecuteOrQueueDamageRequest(req, allowDefer: false);
            }
        }

        private void ExecuteOrQueueDamageRequest(PendingDamageRequest req, bool allowDefer)
        {
            MpRuntime.Instance?.FlushPendingCheckpointRoomsIfNeeded();

            byte fromPeer = req.FromPeer;
            uint netId = req.NetId;
            EnemyType enemyType = req.EnemyType;
            Vector3 clientEnemyPos = req.ClientEnemyPos;
            string partPath = req.PartPath;
            Vector3 localOffset = req.LocalOffset;
            Vector3 force = req.Force;
            float dmg = req.Dmg;
            float crit = req.Crit;
            string hitter = req.Hitter;
            bool tryExplode = req.TryExplode;
            bool ignoreMult = req.IgnoreMult;
            bool fromExplosion = req.FromExplosion;
            bool instaKill = req.InstaKill;
            bool splatter = req.Splatter;

            // Dead-echo: if Client hit an enemy or unique boss that Host already killed, send immediate EnemyDeath!
            bool hasLiveExact = ByNetId.TryGetValue(netId, out EnemyNetState exactSt) && exactSt?.Eid != null && !exactSt.Eid.dead &&
                                (exactSt.IsDynamic || !StablePathId.IsInCheckpointTemplate(exactSt.Eid.transform));
            if (_deadNetIds.Contains(netId) || (!hasLiveExact && IsUniqueBossType(enemyType) && _deadUniqueBossTypes.Contains(enemyType)))
            {
                _session.SendPacket(fromPeer, PacketType.EnemyDeath, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteUInt(netId);
                    w.WriteBool(false);
                    w.WriteVector3(Vector3.zero);
                });
                return;
            }

            float fallbackDist = IsUniqueBossType(enemyType) ? 35f : 14f;
            bool matchedByFallback = false;
            EnemyNetState st = null;
            if (!ByNetId.TryGetValue(netId, out st) || st.Eid == null || st.Eid.dead)
            {
                if (st?.Eid != null && st.Eid.dead)
                {
                    _deadNetIds.Add(st.NetId);
                    _session.SendPacket(fromPeer, PacketType.EnemyDeath, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteUInt(st.NetId);
                        w.WriteBool(st.Eid.exploded);
                        w.WriteVector3(Vector3.zero);
                        w.WriteByte(st.LastAttackerPeerId);
                    });
                    return;
                }
                st = FindNearestAliveByType(enemyType, clientEnemyPos, fallbackDist);
                matchedByFallback = st != null;
            }
            if (st != null && st.Eid != null && !st.IsDynamic && StablePathId.IsInCheckpointTemplate(st.Eid.transform))
            {
                PruneAndRescanSceneEnemies();
                if (!ByNetId.TryGetValue(netId, out st) || st?.Eid == null || st.Eid.dead)
                {
                    st = FindNearestAliveByType(enemyType, clientEnemyPos, fallbackDist);
                    matchedByFallback = st != null;
                }
            }
            if (st == null || st.Eid == null || st.Eid.dead)
            {
                // If Client keeps shooting a dead ghost whose NetId drifted, reap it immediately when Host confirms a dead corpse nearby and no alive match.
                if (!IsHeuristicReconcileExcluded(enemyType) && IsPeerInSameSceneAsHost(fromPeer) &&
                    Time.realtimeSinceStartup - _sceneEnteredAt > 4.0f &&
                    HasNearbyDeadOfType(enemyType, clientEnemyPos, 16f) && !HasNearbyAliveOfType(enemyType, clientEnemyPos, 25f))
                {
                    _session.SendPacket(fromPeer, PacketType.EnemyDeath, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteUInt(netId);
                        w.WriteBool(false);
                        w.WriteVector3(Vector3.zero);
                    });
                }
                return;
            }

            if (matchedByFallback && st.NetId != netId)
            {
                SendRebindNetIdToPeer(fromPeer, netId, st.NetId);
            }

            EnemyIdentifier eid = st.Eid;
            if (!st.IsDynamic && StablePathId.IsInCheckpointTemplate(eid.transform)) return;
            st.LastAttackerPeerId = fromPeer;
            bool wasInactive = !eid.gameObject.activeInHierarchy;
            if (wasInactive)
            {
                WakeEnemy(eid);
            }
            Enemy liveBase = ResolveBaseEnemy(eid, st);
            // Let Unity finish Awake()/Start() on freshly woken enemies before calling DeliverDamage (avoids Enemy.GetHurt / Drone.Death NRE)
            if (allowDefer && !instaKill && !splatter &&
                ((liveBase != null && (EnemyEidRef(liveBase) == null || (liveBase.isZombie && liveBase.gc == null))) || IsDroneUnready(eid)))
            {
                req.NetId = st.NetId;
                _pendingDamageQueue.Add(req);
                return;
            }
            if (!instaKill && !splatter)
            {
                EnsureBaseEnemyReady(st, logIfUnready: true);
            }

            Transform hitPart = StablePathId.FindByRelativePath(eid.transform, partPath) ?? eid.transform;
            Vector3 worldHitPoint = eid.transform.TransformPoint(localOffset);

            Gutterman hostGm = eid.enemyType == EnemyType.Gutterman ? eid.GetComponent<Gutterman>() : null;
            bool hadGmShield = hostGm != null && hostGm.hasShield;

            using (SyncScope.EnterRemote())
            using (PerfProfiler.EnterExternalGameCall())
            {
                bool allowTeammateBlood = Plugin.ModCfg == null || Plugin.ModCfg.TeammateBlood.Value;
                bool prevSuppress = SuppressRemoteBlood;
                if (!allowTeammateBlood) SuppressRemoteBlood = true;
                try
                {
                    eid.hitter = string.IsNullOrEmpty(hitter) ? "revolver" : hitter;
                    if (splatter)
                    {
                        eid.Splatter(false);
                    }
                    else if (instaKill)
                    {
                        if (allowTeammateBlood)
                        {
                            SpawnEnemyBloodBurst(eid, worldHitPoint, isKill: true, fromExplosion: false);
                        }
                        eid.InstaKill();
                    }
                    else
                    {
                        eid.DeliverDamage(hitPart.gameObject, force, worldHitPoint, dmg, tryExplode, crit, null, ignoreMult, fromExplosion);
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"[EnemySync] DeliverDamage safely caught error on '{eid.name}' (#{st.NetId}): {ex.Message}");
                }
                finally
                {
                    SuppressRemoteBlood = prevSuppress;
                }
            }

            if (hadGmShield && hostGm != null && !hostGm.hasShield)
            {
                MpRuntime.Instance?.Bosses?.HostGuttermanAction(hostGm, 0);
            }

            _totalConfirmedDamageEvents++;
            float newHp = ReadEnemyHealth(st);
            st.LastHp = newHp;
            uint confirmedId = st.NetId;
            bool isDead = eid.dead;
            bool isExploded = eid.exploded;

            _session.SendToAllClients(PacketType.EnemyDamageConfirm, DeliveryChannel.ReliableUnordered, w =>
            {
                w.WriteUInt(confirmedId);
                w.WriteFloat(newHp);
                w.WriteBool(isDead);
                w.WriteBool(isExploded);
                w.WriteVector3(worldHitPoint);
                w.WriteByte(fromPeer);
            });

            if (isDead && !st.DeadSent)
            {
                st.DeadSent = true;
                MpRuntime.Instance?.StatsSync?.RecordHostEnemyKill(fromPeer, eid, confirmedId);
                BroadcastEnemyDeath(confirmedId, isExploded, force, fromPeer);
            }
        }

        private void OnEnemyDamageConfirmReceived(byte fromPeer, NetReader r)
        {
            if (_session.IsHost) return;
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene) return;
            MpRuntime.Instance?.FlushPendingCheckpointRoomsIfNeeded();
            uint netId = r.ReadUInt();
            float hp = r.ReadFloat();
            bool dead = r.ReadBool();
            bool exploded = r.ReadBool();
            Vector3 hitPoint = r.ReadVector3();
            byte killerPeerId = r.Remaining > 0 ? r.ReadByte() : (byte)255;

            _totalConfirmedDamageEvents++;
            if (!ByNetId.TryGetValue(netId, out EnemyNetState st) || st.Eid == null)
                return;
            if (!st.IsDynamic && (StablePathId.IsInCheckpointTemplate(st.Eid.transform) || st.Eid.transform.position.x > 8000f))
            {
                PruneInvalidEntries();
                return;
            }

            Enemy liveBase = ResolveBaseEnemy(st.Eid, st);
            bool dontDie = liveBase != null && liveBase.dontDie;
            ApplyEnemyHpDirect(st.Eid, (dead || dontDie) ? hp : Mathf.Max(hp, 0.01f), st);
            st.LastHp = hp;
            if (!dead && !st.Eid.dead && killerPeerId != _session.LocalPlayerId &&
                (Plugin.ModCfg == null || Plugin.ModCfg.TeammateBlood.Value))
            {
                Vector3 bloodPos = hitPoint.sqrMagnitude > 0.001f ? hitPoint : GetEnemyBloodCenter(st.Eid);
                using (PerfProfiler.EnterExternalGameCall())
                {
                    SpawnEnemyBloodBurst(st.Eid, bloodPos, isKill: false, fromExplosion: exploded);
                }
            }
            if (dead && !st.Eid.dead)
            {
                AwardClientKillStyleIfLocalKiller(netId, killerPeerId, st);
                ApplyRemoteDeath(st, exploded, Vector3.zero, killerPeerId);
            }
        }

        private void OnEnemyDeathReceived(byte fromPeer, NetReader r)
        {
            if (_session.IsHost) return;
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene) return;
            MpRuntime.Instance?.FlushPendingCheckpointRoomsIfNeeded();
            uint netId = r.ReadUInt();
            bool exploded = r.ReadBool();
            Vector3 force = r.ReadVector3();
            byte killerPeerId = r.Remaining > 0 ? r.ReadByte() : (byte)255;
            _totalDeathEventsReceived++;
            _deadNetIds.Add(netId);
            _missingResolveQueue.Remove(netId);
            _missingFirstSeenAt.Remove(netId);
            _missingLastReqAt.Remove(netId);

            if (!ByNetId.TryGetValue(netId, out EnemyNetState st) || st.Eid == null)
            {
                _pendingDeadNetIds[netId] = exploded;
                QueueMissingEnemyResolve(netId);
                return;
            }
            _pendingDeadNetIds.Remove(netId);
            AwardClientKillStyleIfLocalKiller(netId, killerPeerId, st);
            ApplyRemoteDeath(st, exploded, force, killerPeerId);
        }

        private void ProcessPendingRemoteDeaths(float now)
        {
            int frame = Time.frameCount;
            if (_deathsAppliedFrame != frame)
            {
                _deathsAppliedFrame = frame;
                _deathsAppliedThisFrame = 0;
            }
            int processed = 0;
            for (int i = 0; i < _pendingRemoteDeaths.Count && processed < 4; )
            {
                PendingRemoteDeath req = _pendingRemoteDeaths[i];
                if (!ByNetId.TryGetValue(req.NetId, out EnemyNetState st) || st?.Eid == null || st.Eid.dead)
                {
                    _pendingRemoteDeaths.RemoveAt(i);
                    continue;
                }
                Enemy liveBase = ResolveBaseEnemy(st.Eid, st);
                bool ready = ((liveBase == null || (EnemyEidRef(liveBase) != null && (!liveBase.isZombie || liveBase.gc != null))) && !IsDroneUnready(st.Eid)) ||
                             (now - req.QueuedAt > 0.25f);
                if (!ready)
                {
                    i++;
                    continue;
                }
                _pendingRemoteDeaths.RemoveAt(i);
                processed++;
                ApplyRemoteDeath(st, req.Exploded, req.Force, req.KillerPeerId, allowDefer: false);
            }
        }

        private static Vector3 GetEnemyBloodCenter(EnemyIdentifier eid)
        {
            if (eid == null) return Vector3.zero;
            if (eid.overrideCenter != null) return eid.overrideCenter.position;
            return eid.transform.position + Vector3.up * 1.1f;
        }

        private void SpawnEnemyBloodBurst(EnemyIdentifier eid, Vector3 pos, bool isKill, bool fromExplosion)
        {
            if (eid == null || eid.blessed || eid.sandified) return;
            float now = Time.realtimeSinceStartup;
            if (isKill)
            {
                if (now - _lastTeammateKillBloodTime < 0.025f) return;
                _lastTeammateKillBloodTime = now;
            }
            else
            {
                if (now - _lastTeammateHitBloodTime < 0.07f) return;
                _lastTeammateHitBloodTime = now;
            }
            BloodsplatterManager bsm = MonoSingleton<BloodsplatterManager>.Instance;
            if (bsm == null) return;
            try
            {
                GoreZone gz = eid.GetGoreZone();
                SpawnSingleGore(bsm, eid, gz, pos, isKill ? GoreType.Head : GoreType.Body, fromExplosion);
                if (isKill)
                {
                    SpawnSingleGore(bsm, eid, gz, pos + Vector3.up * 0.25f, GoreType.Body, fromExplosion);
                }
                TeammateBloodBurstsSpawned++;
            }
            catch { }
        }

        private static void SpawnSingleGore(BloodsplatterManager bsm, EnemyIdentifier eid, GoreZone gz, Vector3 pos, GoreType type, bool fromExplosion)
        {
            GameObject gore = bsm.GetGore(type, eid, fromExplosion);
            if (gore == null) return;
            gore.transform.position = pos;
            if (gz != null && gz.goreZone != null)
            {
                gore.transform.SetParent(gz.goreZone, true);
            }
            Bloodsplatter sp = gore.GetComponent<Bloodsplatter>();
            if (sp != null) sp.GetReady();
        }

        public void BroadcastHostHitConfirm(EnemyNetState st, float curHp, Vector3 hitPoint)
        {
            if (!_session.IsHost || st == null || st.NetId == 0u || _session.Transport.ConnectedPeerCount == 0) return;
            float now = Time.realtimeSinceStartup;
            if (now - st.LastHostHitConfirmTime < 0.09f) return;
            st.LastHostHitConfirmTime = now;
            _session.SendToAllClients(PacketType.EnemyDamageConfirm, DeliveryChannel.ReliableUnordered, w =>
            {
                w.WriteUInt(st.NetId);
                w.WriteFloat(curHp);
                w.WriteBool(false);
                w.WriteBool(false);
                w.WriteVector3(hitPoint);
                w.WriteByte(0);
            });
        }

        private void ApplyRemoteDeath(EnemyNetState st, bool exploded, Vector3 force, byte killerPeerId = 255, bool allowDefer = true)
        {
            if (st == null || st.Eid == null) return;
            _deadNetIds.Add(st.NetId);
            if (IsUniqueBossType(st.Eid.enemyType)) _deadUniqueBossTypes.Add(st.Eid.enemyType);
            if (st.Eid.dead) return;
            if (!st.IsDynamic && StablePathId.IsInCheckpointTemplate(st.Eid.transform))
            {
                uint targetId = st.NetId;
                PruneAndRescanSceneEnemies();
                if (!ByNetId.TryGetValue(targetId, out st) || st?.Eid == null || st.Eid.dead ||
                    (!st.IsDynamic && StablePathId.IsInCheckpointTemplate(st.Eid.transform)))
                    return;
            }
            if (!st.Eid.gameObject.activeInHierarchy)
            {
                WakeEnemy(st.Eid);
            }
            int frame = Time.frameCount;
            if (_deathsAppliedFrame != frame)
            {
                _deathsAppliedFrame = frame;
                _deathsAppliedThisFrame = 0;
            }
            Enemy liveBase = ResolveBaseEnemy(st.Eid, st);
            bool unready = (liveBase != null && (EnemyEidRef(liveBase) == null || (liveBase.isZombie && liveBase.gc == null))) || IsDroneUnready(st.Eid);
            bool overFrameBudget = allowDefer && _deathsAppliedThisFrame >= 4 && _pendingRemoteDeaths.Count < 48;
            if ((allowDefer && unready) || overFrameBudget)
            {
                _pendingRemoteDeaths.Add(new PendingRemoteDeath
                {
                    NetId = st.NetId,
                    Exploded = exploded,
                    Force = force,
                    KillerPeerId = killerPeerId,
                    QueuedAt = Time.realtimeSinceStartup
                });
                return;
            }
            EnsureBaseEnemyReady(st, logIfUnready: true);
            liveBase = ResolveBaseEnemy(st.Eid, st);

            _deathsAppliedThisFrame++;
            st.DeadSent = true;
            bool isLocalKiller = killerPeerId == _session.LocalPlayerId;
            bool allowTeammateBlood = Plugin.ModCfg == null || Plugin.ModCfg.TeammateBlood.Value;
            bool spawnBlood = isLocalKiller || allowTeammateBlood;
            Vector3 deathCenter = GetEnemyBloodCenter(st.Eid);
            using (SyncScope.EnterRemote())
            {
                ApplyEnemyHpDirect(st.Eid, 0f, st);
                using (PerfProfiler.EnterExternalGameCall())
                {
                    bool prevSuppress = SuppressRemoteBlood;
                    if (!spawnBlood) SuppressRemoteBlood = true;
                    bool deathThrew = false;
                    try
                    {
                        bool doFullExplode = exploded && _deathsAppliedThisFrame <= 2;
                        if (doFullExplode)
                        {
                            try { st.Eid.Explode(true); }
                            catch (Exception ex)
                            {
                                deathThrew = true;
                                Plugin.Log?.LogWarning($"[EnemySync] Explode safely caught error on '{st.Eid.name}': {ex.Message}");
                            }
                        }
                        if (!st.Eid.dead)
                        {
                            if (!doFullExplode && spawnBlood)
                            {
                                SpawnEnemyBloodBurst(st.Eid, deathCenter, isKill: true, fromExplosion: exploded);
                            }
                            try { st.Eid.InstaKill(); }
                            catch (Exception ex)
                            {
                                deathThrew = true;
                                Plugin.Log?.LogWarning($"[EnemySync] InstaKill safely caught error on '{st.Eid.name}': {ex.Message}");
                            }
                        }
                    }
                    finally
                    {
                        SuppressRemoteBlood = prevSuppress;
                    }
                    // Ensure component-level death cleanup runs even after Explode(true) already marked eid.dead = true
                    try
                    {
                        switch (st.Eid.enemyType)
                        {
                            case EnemyType.Idol:
                                if (st.Eid.TryGetComponent<Idol>(out Idol idol) && !IdolDeadRef(idol)) idol.Death();
                                break;
                            case EnemyType.Deathcatcher:
                                if (st.Eid.TryGetComponent<Deathcatcher>(out Deathcatcher dc) && !DeathcatcherDeadRef(dc)) dc.Death();
                                break;
                            case EnemyType.Geryon:
                                if (st.Eid.TryGetComponent<Geryon>(out Geryon geryon)) geryon.Death();
                                break;
                            case EnemyType.Power:
                                if (st.Eid.TryGetComponent<Power>(out Power power)) power.Death();
                                break;
                            case EnemyType.MirrorReaper:
                                if (st.Eid.TryGetComponent<MirrorReaper>(out MirrorReaper mr)) mr.Death();
                                break;
                        }
                    }
                    catch (Exception ex)
                    {
                        deathThrew = true;
                        Plugin.Log?.LogWarning($"[EnemySync] Component death safely caught error on '{st.Eid.name}': {ex.Message}");
                    }
                    if (liveBase != null && !liveBase.limp)
                    {
                        try { liveBase.GoLimp(exploded); }
                        catch (Exception ex)
                        {
                            deathThrew = true;
                            Plugin.Log?.LogWarning($"[EnemySync] GoLimp safely caught error on '{st.Eid.name}': {ex.Message}");
                        }
                    }

                    // Fallback if a legacy/uninitialized custom enemy threw mid-death (e.g. Streetcleaner.OnGoLimp NRE):
                    // guarantee dead flag, EnemyTracker removal, wave death count, and clean hide so it never softlocks!
                    if (st.Eid != null && (!st.Eid.dead || deathThrew))
                    {
                        bool wasDead = st.Eid.dead;
                        st.Eid.dead = true;
                        st.Eid.health = 0f;
                        if (liveBase != null)
                        {
                            liveBase.health = 0f;
                            liveBase.limp = true;
                        }
                        try { MonoSingleton<EnemyTracker>.Instance?.RemoveEnemy(st.Eid); } catch { }
                        if (!wasDead)
                        {
                            try
                            {
                                if (liveBase != null) liveBase.CountDeath();
                                else st.Eid.GetComponentInParent<ActivateNextWave>()?.AddDeadEnemy();
                            }
                            catch { }
                        }
                        if (deathThrew && st.Eid.gameObject != null && st.Eid.gameObject.activeSelf)
                        {
                            st.Eid.gameObject.SetActive(false);
                        }
                    }
                }
            }
        }

        public static Enemy ResolveBaseEnemy(EnemyIdentifier eid, EnemyNetState st = null)
        {
            if (eid == null) return null;
            // Always prefer EnemyIdentifier's own live references first: AngryLevelLoader's V6LegacyEnemyPatches
            // adds a brand-new Enemy component on EnemyIdentifier.Awake, assigns eid.machine/statue/zombie/spider/drone,
            // and disables (without destroying) the old Machine/Statue/Zombie subclass!
            Enemy live = null;
            try
            {
                if (eid.enemyType == EnemyType.MaliciousFace)
                {
                    if (eid.spider != null && eid.spider.spider != null) live = eid.spider.spider;
                }
                else if (eid.enemyType == EnemyType.Drone || eid.enemyType == EnemyType.Virtue || eid.enemyType == EnemyType.Providence)
                {
                    if (eid.drone != null && eid.drone.Enemy != null) live = eid.drone.Enemy;
                }
                else
                {
                    switch (eid.enemyClass)
                    {
                        case EnemyClass.Husk: live = eid.zombie; break;
                        case EnemyClass.Machine: live = eid.machine; break;
                        case EnemyClass.Demon: live = eid.statue; break;
                    }
                    if (live == null)
                    {
                        live = eid.machine != null ? eid.machine : (eid.statue != null ? eid.statue : eid.zombie);
                    }
                }

                if (live == null)
                {
                    if (st != null && st.BaseEnemy != null && st.BaseEnemy.enabled)
                    {
                        live = st.BaseEnemy;
                    }
                    else if (eid.TryGetComponent<Enemy>(out Enemy comp) && comp != null)
                    {
                        if (comp.enabled)
                        {
                            live = comp;
                        }
                        else
                        {
                            Enemy[] all = eid.GetComponents<Enemy>();
                            for (int i = 0; i < all.Length; i++)
                            {
                                if (all[i] != null && all[i].enabled) { live = all[i]; break; }
                            }
                            if (live == null) live = comp;
                        }
                    }
                }
            }
            catch { }

            if (st != null && live != null && st.BaseEnemy != live)
            {
                st.BaseEnemy = live;
            }
            return live;
        }

        public void RefreshEnemyReferences(EnemyIdentifier eid)
        {
            if (eid == null || Combat.PvpSyncManager.IsPvpTarget(eid)) return;
            if (StablePathId.IsInCheckpointTemplate(eid.transform)) return;
            EnemyNetState st = RegisterOrGetEnemy(eid);
            if (st == null) return;
            ResolveBaseEnemy(eid, st);
            if (st.Enrageable == null) st.Enrageable = eid.GetComponent<IEnrage>();
            if (st.Agent == null) st.Agent = eid.GetComponent<NavMeshAgent>();
            if (st.Rb == null) st.Rb = eid.GetComponent<Rigidbody>();
            if (st.Anim == null) st.Anim = eid.GetComponentInChildren<Animator>();
            if (!st.IsBoss && (eid.isBoss || eid.GetComponent<BossHealthBar>() != null))
                st.IsBoss = true;
            if (_session.IsClient && !st.IsDynamic && !eid.dead && eid.gameObject.activeInHierarchy && _deadNetIds.Contains(st.NetId))
            {
                ApplyRemoteDeath(st, false, Vector3.zero);
            }
        }

        public static void WakeEnemy(EnemyIdentifier eid)
        {
            if (eid == null) return;
            using (PerfProfiler.EnterExternalGameCall())
            {
                if (eid.enemyType == EnemyType.HideousMass)
                {
                    BossSyncManager.DisableMatchingFakeMass(eid.gameObject);
                }
                if (MpRuntime.Instance != null && MpRuntime.Instance.Session.IsClient &&
                    (eid.enemyType == EnemyType.MinosPrime || eid.enemyType == EnemyType.SisyphusPrime ||
                     eid.enemyType == EnemyType.Gabriel || eid.enemyType == EnemyType.GabrielSecond))
                {
                    MpRuntime.Instance.CutsceneSkip?.ForceSkipActiveCutsceneIfAny(introOnly: true);
                }
                var chain = new List<GameObject>(8);
                Transform t = eid.transform;
                while (t != null)
                {
                    if (!t.gameObject.activeSelf) chain.Add(t.gameObject);
                    t = t.parent;
                }
                for (int i = chain.Count - 1; i >= 0; i--)
                {
                    chain[i].SetActive(true);
                }
            }
        }

        public static float ReadEnemyHealth(EnemyNetState st)
        {
            if (st == null || st.Eid == null) return 0f;
            EnemyIdentifier eid = st.Eid;
            try
            {
                Enemy live = ResolveBaseEnemy(eid, st);
                if (live != null) return live.health;
            }
            catch { }
            return eid.health;
        }

        public static float ReadEnemyHealth(EnemyIdentifier eid)
        {
            if (eid == null) return 0f;
            try
            {
                Enemy live = ResolveBaseEnemy(eid, null);
                if (live != null) return live.health;
            }
            catch { }
            return eid.health;
        }

        public static void ApplyEnemyHpDirect(EnemyIdentifier eid, float hp, EnemyNetState st = null)
        {
            if (eid == null) return;
            eid.health = hp;
            try
            {
                Enemy live = ResolveBaseEnemy(eid, st);
                if (live != null) live.health = hp;
                if (eid.machine != null) eid.machine.health = hp;
                if (eid.statue != null) eid.statue.health = hp;
                if (eid.zombie != null) eid.zombie.health = hp;
                if (eid.enemyType == EnemyType.MaliciousFace && eid.spider != null && eid.spider.spider != null)
                {
                    eid.spider.spider.health = hp;
                }
                if (eid.drone != null && eid.drone.Enemy != null)
                {
                    eid.drone.Enemy.health = hp;
                }
            }
            catch { }
        }

        public void BroadcastIdolLink(EnemyIdentifier idolEid, EnemyIdentifier targetEid)
        {
            if (!_session.IsHost || idolEid == null) return;
            EnemyNetState idolSt = RegisterOrGetEnemy(idolEid);
            uint targetId = targetEid != null ? (RegisterOrGetEnemy(targetEid)?.NetId ?? 0u) : 0u;
            _session.SendToAllClients(PacketType.EnemyIdolLink, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteUInt(idolSt?.NetId ?? 0u);
                w.WriteUInt(targetId);
            });
        }

        private void OnEnemyIdolLinkReceived(byte fromPeer, NetReader r)
        {
            if (_session.IsHost) return;
            uint idolId = r.ReadUInt();
            uint targetId = r.ReadUInt();
            if (!ByNetId.TryGetValue(idolId, out EnemyNetState idolSt) || idolSt.Eid == null) return;
            Idol idol = idolSt.Eid.GetComponent<Idol>();
            if (idol == null) return;
            EnemyIdentifier targetEid = null;
            if (targetId != 0u && ByNetId.TryGetValue(targetId, out EnemyNetState tst)) targetEid = tst.Eid;
            using (SyncScope.EnterRemote())
            {
                idol.overrideTarget = targetEid;
            }
        }

        public bool TryGetAnyAliveEnemy(out EnemyNetState found)
        {
            foreach (var kv in ByNetId)
            {
                EnemyNetState st = kv.Value;
                if (st.Eid != null && st.Eid.gameObject.activeInHierarchy && !st.Eid.dead && ReadEnemyHealth(st.Eid) > 0f)
                {
                    found = st;
                    return true;
                }
            }
            found = null;
            return false;
        }
    }
}
