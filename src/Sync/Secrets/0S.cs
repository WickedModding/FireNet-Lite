using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Logic;
using TMPro;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Players;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;

namespace UltrakillFullMP.Sync.Modes
{
    public sealed partial class SecretLevelsSync
    {

        private Wicked GetWicked()
        {
            if (_cachedWicked != null) return _cachedWicked;
            float now = Time.realtimeSinceStartup;
            if (now < _nextWickedScanTime) return null;
            _nextWickedScanTime = now + 0.5f;
            Wicked[] all = UnityEngine.Object.FindObjectsOfType<Wicked>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && !StablePathId.IsInCheckpointTemplate(all[i].transform))
                {
                    _cachedWicked = all[i];
                    break;
                }
            }
            return _cachedWicked;
        }

        private void SendWickedStateTo(int peerId, Wicked wk, bool reliable)
        {
            if (!_session.IsHost || wk == null) return;
            bool active = wk.gameObject.activeInHierarchy;
            Vector3 pos = wk.transform.position;
            Quaternion rot = wk.transform.rotation;
            NavMeshAgent nma = F_WickedNma(wk);
            float now = Time.realtimeSinceStartup;
            float dt = Mathf.Max(0.01f, now - _wickedLastSentTime);
            Vector3 vel = (active && nma != null && nma.enabled) ? nma.velocity : (active ? (pos - _wickedLastSentPos) / dt : Vector3.zero);
            if (vel.sqrMagnitude > 2500f) vel = Vector3.zero;
            bool running = wk.alwaysRunning || wk.playerSpotTime > 0f;
            bool alwaysRun = wk.alwaysRunning;
            AudioSource aud = F_WickedAud(wk);
            bool spotted = active && (F_WickedLos(wk) || (aud != null && aud.isPlaying));
            byte targetId = WickedTargetPeerId;

            DeliveryChannel ch = reliable ? DeliveryChannel.ReliableOrdered : DeliveryChannel.Unreliable;
            if (peerId < 0)
            {
                _session.SendToAllClients(PacketType.Secret0SWicked, ch, w =>
                {
                    w.WriteByte(WickedOpState);
                    w.WriteBool(active);
                    w.WriteVector3(pos);
                    w.WriteQuaternionCompact(rot);
                    w.WriteVector3(vel);
                    w.WriteBool(running);
                    w.WriteBool(alwaysRun);
                    w.WriteBool(spotted);
                    w.WriteByte(targetId);
                });
            }
            else
            {
                _session.SendPacket((byte)peerId, PacketType.Secret0SWicked, ch, w =>
                {
                    w.WriteByte(WickedOpState);
                    w.WriteBool(active);
                    w.WriteVector3(pos);
                    w.WriteQuaternionCompact(rot);
                    w.WriteVector3(vel);
                    w.WriteBool(running);
                    w.WriteBool(alwaysRun);
                    w.WriteBool(spotted);
                    w.WriteByte(targetId);
                });
            }
        }

        private void UpdateWicked0S()
        {
            Wicked wk = GetWicked();
            if (wk == null) return;
            float now = Time.realtimeSinceStartup;

            if (_session.IsHost)
            {
                if (_session.Transport.ConnectedPeerCount == 0) return;
                bool active = wk.gameObject.activeInHierarchy;
                AudioSource aud = F_WickedAud(wk);
                bool spotted = active && (F_WickedLos(wk) || (aud != null && aud.isPlaying));
                bool importantChange = active != _wickedLastSentActive ||
                                       spotted != _wickedLastSentSpotted ||
                                       wk.alwaysRunning != _wickedLastSentAlwaysRunning;
                if (!importantChange && (!active || now < _nextWickedSendTime))
                    return;

                _nextWickedSendTime = now + 0.05f;
                SendWickedStateTo(-1, wk, reliable: importantChange);
                _wickedLastSentPos = wk.transform.position;
                _wickedLastSentTime = now;
                _wickedLastSentActive = active;
                _wickedLastSentSpotted = spotted;
                _wickedLastSentAlwaysRunning = wk.alwaysRunning;
                return;
            }

            // Client: smoothly drive Wicked from Host authoritative state
            if (!_hasWickedTargetState) return;
            if (_wickedTargetActive && !wk.gameObject.activeInHierarchy)
            {
                using (SyncScope.EnterRemote())
                {
                    World.DoorAndArenaSync.WakeTransformChain(wk.transform);
                }
            }
            if (!wk.gameObject.activeInHierarchy) return;

            NavMeshAgent cnma = F_WickedNma(wk);
            if (cnma == null) cnma = wk.GetComponent<NavMeshAgent>();
            if (cnma != null && cnma.enabled && cnma.isOnNavMesh && !cnma.isStopped)
            {
                cnma.isStopped = true;
            }

            float age = Mathf.Clamp(now - _wickedTargetTime, 0f, 0.12f);
            Vector3 desired = _wickedTargetPos + _wickedTargetVel * age;
            float distSq = (wk.transform.position - desired).sqrMagnitude;
            if (distSq > 144f)
            {
                if (cnma != null && cnma.enabled) cnma.Warp(desired);
                wk.transform.SetPositionAndRotation(desired, _wickedTargetRot);
            }
            else
            {
                float dt = Mathf.Clamp(Time.unscaledDeltaTime, 1e-4f, 0.08f);
                float alpha = 1f - Mathf.Exp(-20f * dt);
                Vector3 nextPos = Vector3.Lerp(wk.transform.position, desired, alpha);
                Quaternion nextRot = Quaternion.Slerp(wk.transform.rotation, _wickedTargetRot, alpha);
                wk.transform.SetPositionAndRotation(nextPos, nextRot);
                if (cnma != null && cnma.enabled && cnma.isOnNavMesh)
                {
                    if ((cnma.nextPosition - nextPos).sqrMagnitude > 25f)
                        cnma.Warp(nextPos);
                    else
                        cnma.nextPosition = nextPos;
                }
            }

            wk.alwaysRunning = _wickedTargetAlwaysRunning;
            wk.playerSpotTime = _wickedTargetRunning ? 2f : 0f;

            Animator anim = F_WickedAnim(wk);
            if (anim == null) anim = wk.GetComponent<Animator>();
            if (anim != null && anim.isActiveAndEnabled)
            {
                anim.SetBool("Running", _wickedTargetRunning);
            }

            AudioSource caud = F_WickedAud(wk);
            if (caud == null) caud = wk.GetComponent<AudioSource>();
            if (caud != null)
            {
                if (_wickedTargetSpotted && !_wickedClientWasSpotted && !caud.isPlaying)
                {
                    caud.Play(tracked: true);
                }
                else if (!_wickedTargetSpotted && _wickedClientWasSpotted && caud.isPlaying)
                {
                    caud.Stop();
                }
            }
            _wickedClientWasSpotted = _wickedTargetSpotted;
        }

        public void UpdateHostWickedTarget(Wicked wk)
        {
            if (!_session.IsHost || wk == null) return;
            Vector3 eye = wk.transform.position + Vector3.up * 2f;
            LayerMask envMask = LayerMaskDefaults.Get(LMD.Environment);
            bool blind = ULTRAKILL.Cheats.BlindEnemies.Blind;

            GameObject bestLosObj = null;
            byte bestLosId = 255;
            float bestLosDistSq = float.MaxValue;

            GameObject bestNearObj = null;
            byte bestNearId = 255;
            float bestNearDistSq = float.MaxValue;

            // Check Host local player
            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm != null && !nm.dead && nm.gameObject.activeInHierarchy)
            {
                Vector3 pPos = nm.transform.position;
                float dSq = (pPos - wk.transform.position).sqrMagnitude;
                if (dSq < bestNearDistSq)
                {
                    bestNearDistSq = dSq;
                    bestNearObj = nm.gameObject;
                    bestNearId = 0;
                }
                if (!blind && HasWickedLos(eye, pPos, envMask))
                {
                    bestLosDistSq = dSq;
                    bestLosObj = nm.gameObject;
                    bestLosId = 0;
                }
            }

            // Check all living remote players in Level 0-S
            var players = MpRuntime.Instance?.Players;
            if (players != null)
            {
                foreach (var kv in players.Avatars)
                {
                    RemotePlayerAvatar av = kv.Value;
                    if (av == null || av.IsDead || !av.gameObject.activeInHierarchy) continue;
                    Vector3 pPos = av.transform.position;
                    float dSq = (pPos - wk.transform.position).sqrMagnitude;
                    if (dSq < bestNearDistSq)
                    {
                        bestNearDistSq = dSq;
                        bestNearObj = av.gameObject;
                        bestNearId = av.PeerId;
                    }
                    if (!blind && dSq < bestLosDistSq && HasWickedLos(eye, pPos, envMask))
                    {
                        bestLosDistSq = dSq;
                        bestLosObj = av.gameObject;
                        bestLosId = av.PeerId;
                    }
                }
            }

            if (bestLosObj != null)
            {
                F_WickedPlayer(wk) = bestLosObj;
                WickedTargetPeerId = bestLosId;
            }
            else if (bestNearObj != null)
            {
                // If already chasing a still-alive player while playerSpotTime > 0, keep target unless closer alive player takes over
                GameObject cur = F_WickedPlayer(wk);
                bool curAlive = cur != null && cur.activeInHierarchy &&
                                ((nm != null && cur == nm.gameObject && !nm.dead) ||
                                 (cur.TryGetComponent<RemotePlayerAvatar>(out var cav) && !cav.IsDead));
                if (!curAlive || wk.playerSpotTime <= 0f)
                {
                    F_WickedPlayer(wk) = bestNearObj;
                    WickedTargetPeerId = bestNearId;
                }
            }
        }

        private static bool HasWickedLos(Vector3 wickedEye, Vector3 playerPos, LayerMask envMask)
        {
            Vector3 targetEye = playerPos + Vector3.up * 1.2f;
            Vector3 diff = targetEye - wickedEye;
            float dist = diff.magnitude;
            if (dist < 0.25f) return true;
            return !Physics.Raycast(wickedEye, diff / dist, dist, envMask, QueryTriggerInteraction.Ignore);
        }

        public Vector3 ApplyCoopSafeWickedWarpOnHost(Wicked wk)
        {
            if (wk == null) return Vector3.zero;
            if (wk.patrolPoints == null || wk.patrolPoints.Length == 0)
                return wk.transform.position;

            var livingPos = new List<Vector3>(8);
            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm != null && !nm.dead && nm.gameObject.activeInHierarchy)
                livingPos.Add(nm.transform.position);
            var players = MpRuntime.Instance?.Players;
            if (players != null)
            {
                foreach (var kv in players.Avatars)
                {
                    if (kv.Value != null && !kv.Value.IsDead && kv.Value.gameObject.activeInHierarchy)
                        livingPos.Add(kv.Value.transform.position);
                }
            }
            if (livingPos.Count <= 1)
                return wk.transform.position;

            // Pick the patrol point that maximizes minimum distance to ANY living player (never warp onto a teammate's head!)
            Vector3 bestPos = wk.transform.position;
            float bestMinDistSq = -1f;
            for (int i = 0; i < wk.patrolPoints.Length; i++)
            {
                Transform pt = wk.patrolPoints[i];
                if (pt == null) continue;
                float minDistSq = float.MaxValue;
                for (int p = 0; p < livingPos.Count; p++)
                {
                    float dSq = (pt.position - livingPos[p]).sqrMagnitude;
                    if (dSq < minDistSq) minDistSq = dSq;
                }
                if (minDistSq > bestMinDistSq)
                {
                    bestMinDistSq = minDistSq;
                    bestPos = pt.position;
                }
            }

            NavMeshAgent nma = F_WickedNma(wk) ?? wk.GetComponent<NavMeshAgent>();
            if (nma != null && nma.enabled) nma.Warp(bestPos);
            wk.transform.position = bestPos;
            return bestPos;
        }

        public void BroadcastWickedHitWarp(Vector3 hitPos, Vector3 newPos, bool alwaysRunning)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote) return;
            WickedWarpsSynced++;
            LastWickedWarpPos = newPos;
            _wickedLastSentPos = newPos;
            _wickedLastSentTime = Time.realtimeSinceStartup;
            _session.SendToAllClients(PacketType.Secret0SWicked, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(WickedOpHitWarp);
                w.WriteVector3(hitPos);
                w.WriteVector3(newPos);
                w.WriteBool(alwaysRunning);
            });
        }

        public void RequestWickedHitFromClient()
        {
            if (!_session.IsClient || !_session.IsConnected || SyncScope.IsApplyingRemote) return;
            _session.SendToHost(PacketType.Secret0SWicked, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(WickedOpHitReq);
            });
        }

        public void BroadcastWickedAlwaysRunning(bool isOn)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote) return;
            _session.Broadcast(PacketType.Secret0SWicked, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(WickedOpAlwaysRunning);
                w.WriteBool(isOn);
            });
        }

        public void NotifyClientWickedWoke()
        {
            if (!_session.IsClient || !_session.IsConnected || SyncScope.IsApplyingRemote) return;
            _session.SendToHost(PacketType.Secret0SWicked, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(WickedOpWake);
            });
        }

        private void OnWickedReceived(byte fromPeer, NetReader r)
        {
            byte op = r.ReadByte();
            if (op == WickedOpState)
            {
                if (_session.IsHost) return;
                bool active = r.ReadBool();
                Vector3 pos = r.ReadVector3();
                Quaternion rot = r.ReadQuaternionCompact();
                Vector3 vel = r.ReadVector3();
                bool running = r.ReadBool();
                bool alwaysRun = r.ReadBool();
                bool spotted = r.ReadBool();
                byte targetId = r.Remaining >= 1 ? r.ReadByte() : (byte)255;

                _hasWickedTargetState = true;
                _wickedTargetActive = active;
                _wickedTargetPos = pos;
                _wickedTargetRot = rot;
                _wickedTargetVel = vel;
                _wickedTargetTime = Time.realtimeSinceStartup;
                _wickedTargetRunning = running;
                _wickedTargetAlwaysRunning = alwaysRun;
                _wickedTargetSpotted = spotted;
                WickedTargetPeerId = targetId;
                WickedSnapshotsReceived++;
                return;
            }
            if (op == WickedOpHitReq)
            {
                if (!_session.IsHost) return;
                Wicked wk = GetWicked();
                if (wk != null && wk.gameObject.activeInHierarchy)
                {
                    UpdateHostWickedTarget(wk);
                    wk.GetHit();
                }
                return;
            }
            if (op == WickedOpHitWarp)
            {
                if (_session.IsHost) return;
                Vector3 hitPos = r.ReadVector3();
                Vector3 newPos = r.ReadVector3();
                bool alwaysRun = r.Remaining >= 1 && r.ReadBool();

                WickedWarpsSynced++;
                LastWickedWarpPos = newPos;
                _hasWickedTargetState = true;
                _wickedTargetActive = true;
                _wickedTargetPos = newPos;
                _wickedTargetVel = Vector3.zero;
                _wickedTargetTime = Time.realtimeSinceStartup;
                _wickedTargetRunning = alwaysRun;
                _wickedTargetAlwaysRunning = alwaysRun;
                _wickedTargetSpotted = false;
                _wickedClientWasSpotted = false;

                Wicked wk = GetWicked();
                if (wk != null)
                {
                    using (SyncScope.EnterRemote())
                    {
                        if (!wk.gameObject.activeInHierarchy)
                            World.DoorAndArenaSync.WakeTransformChain(wk.transform);
                        if (wk.hitSound != null)
                            UnityEngine.Object.Instantiate(wk.hitSound, hitPos, Quaternion.identity);
                        EnemyIdentifier weid = F_WickedEid(wk) ?? wk.GetComponent<EnemyIdentifier>();
                        if (weid != null && weid.hooked && MonoSingleton<HookArm>.Instance != null)
                            MonoSingleton<HookArm>.Instance.StopThrow(1f, sparks: true);
                        if (MonoSingleton<BestiaryData>.Instance != null)
                            MonoSingleton<BestiaryData>.Instance.SetEnemy(EnemyType.Wicked);
                        AudioSource aud = F_WickedAud(wk) ?? wk.GetComponent<AudioSource>();
                        if (aud != null && aud.isPlaying) aud.Stop();
                        NavMeshAgent nma = F_WickedNma(wk) ?? wk.GetComponent<NavMeshAgent>();
                        if (nma != null && nma.enabled) nma.Warp(newPos);
                        wk.transform.position = newPos;
                        wk.playerSpotTime = 0f;
                        wk.alwaysRunning = alwaysRun;
                    }
                }
                return;
            }
            if (op == WickedOpAlwaysRunning)
            {
                bool isOn = r.ReadBool();
                WickedAlwaysRunningSynced++;
                if (_session.IsHost)
                {
                    _session.SendToAllClients(PacketType.Secret0SWicked, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteByte(WickedOpAlwaysRunning);
                        w.WriteBool(isOn);
                    }, fromPeer);
                }
                _wickedTargetAlwaysRunning = isOn;
                Wicked wk = GetWicked();
                if (wk != null)
                {
                    using (SyncScope.EnterRemote())
                    {
                        wk.AlwaysRunning(isOn);
                    }
                }
                return;
            }
            if (op == WickedOpWake)
            {
                if (!_session.IsHost) return;
                Wicked wk = GetWicked();
                if (wk != null && !wk.gameObject.activeInHierarchy)
                {
                    using (SyncScope.EnterRemote())
                    {
                        World.DoorAndArenaSync.WakeTransformChain(wk.transform);
                    }
                    SendWickedStateTo(-1, wk, reliable: true);
                }
            }
        }

    }

    [HarmonyPatch(typeof(Wicked), "Update")]
    internal static class Patch_Wicked_Update
    {
        private static bool Prefix(Wicked __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || __instance == null)
                return true;
            if (MpRuntime.Instance.Session.IsClient)
            {
                // Host is authoritative for Wicked AI, patrol points, LOS, and chasing
                return false;
            }
            MpRuntime.Instance.Secrets.UpdateHostWickedTarget(__instance);
            return true;
        }
    }

    [HarmonyPatch(typeof(Wicked), "Start")]
    internal static class Patch_Wicked_Start
    {
        private static void Postfix(Wicked __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsClient || __instance == null)
                return;
            if (StablePathId.IsInCheckpointTemplate(__instance.transform)) return;
            MpRuntime.Instance.Secrets.NotifyClientWickedWoke();
        }
    }

    [HarmonyPatch(typeof(Wicked), nameof(Wicked.GetHit))]
    internal static class Patch_Wicked_GetHit
    {
        private static bool Prefix(Wicked __instance, out Vector3 __state)
        {
            __state = __instance != null ? __instance.transform.position : Vector3.zero;
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || __instance == null)
                return true;
            if (MpRuntime.Instance.Session.IsClient)
            {
                // Request Host-authoritative warp & sound so both players see Wicked warp to the exact same patrol point
                MpRuntime.Instance.Secrets.RequestWickedHitFromClient();
                return false;
            }
            return true;
        }

        private static void Postfix(Wicked __instance, Vector3 __state)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost || __instance == null)
                return;
            Vector3 safePos = MpRuntime.Instance.Secrets.ApplyCoopSafeWickedWarpOnHost(__instance);
            MpRuntime.Instance.Secrets.BroadcastWickedHitWarp(__state, safePos, __instance.alwaysRunning);
        }
    }

    [HarmonyPatch(typeof(Wicked), "OnCollisionEnter")]
    internal static class Patch_Wicked_OnCollisionEnter
    {
        private static bool Prefix(Collision collision)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return true;
            // On Client, only react to colliding with the local Player (prevent bogus warps from client-side wall/prop contacts)
            if (MpRuntime.Instance.Session.IsClient)
            {
                return collision != null && collision.gameObject != null && collision.gameObject.CompareTag("Player");
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Wicked), nameof(Wicked.AlwaysRunning))]
    internal static class Patch_Wicked_AlwaysRunning
    {
        private static void Postfix(bool isOn)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return;
            MpRuntime.Instance.Secrets.BroadcastWickedAlwaysRunning(isOn);
        }
    }

}
