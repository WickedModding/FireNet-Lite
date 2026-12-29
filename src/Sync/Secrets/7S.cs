using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;
using UnityEngine.Rendering;

namespace UltrakillFullMP.Sync.Modes
{
    public sealed partial class SecretLevelsSync
    {

        private const byte Wash7SOpStartWashing = 1;
        private const byte Wash7SOpSpray = 2;
        private const byte Wash7SOpAbsorberComplete = 3;
        private const byte Wash7SOpPondState = 4;
        private const byte Wash7SOpCorkPopped = 5;
        private const byte Wash7SOpLitterCleared = 6;
        private const byte Wash7SOpRoomState = 7;
        private const byte Wash7SOpBookShelfSpin = 8;
        private const byte Wash7SOpGhostPose = 9;
        private const byte Wash7SOpGhostSuckPull = 10;
        private const byte Wash7SOpGhostKilled = 11;
        private const byte Wash7SOpHigherAccuracy = 12;

        // BloodAbsorber private fields for pixel-accurate GPU wash sync
        private static readonly AccessTools.FieldRef<BloodAbsorber, bool> F_BaIsWashing = AccessTools.FieldRefAccess<BloodAbsorber, bool>("isWashing");
        private static readonly AccessTools.FieldRef<BloodAbsorber, bool> F_BaIsSleeping = AccessTools.FieldRefAccess<BloodAbsorber, bool>("isSleeping");
        private static readonly AccessTools.FieldRef<BloodAbsorber, float> F_BaSleepTimer = AccessTools.FieldRefAccess<BloodAbsorber, float>("sleepTimer");
        private static readonly AccessTools.FieldRef<BloodAbsorber, CommandBuffer> F_BaCb = AccessTools.FieldRefAccess<BloodAbsorber, CommandBuffer>("cb");
        private static readonly AccessTools.FieldRef<BloodAbsorber, Material> F_BaAbsMat = AccessTools.FieldRefAccess<BloodAbsorber, Material>("absMat");
        private static readonly AccessTools.FieldRef<BloodAbsorber, MeshRenderer[]> F_BaAbsorbers = AccessTools.FieldRefAccess<BloodAbsorber, MeshRenderer[]>("absorbers");
        private static readonly AccessTools.FieldRef<BloodAbsorber, MeshFilter[]> F_BaAbsorberMFs = AccessTools.FieldRefAccess<BloodAbsorber, MeshFilter[]>("absorberMFs");
        private static readonly AccessTools.FieldRef<BloodAbsorber, MaterialPropertyBlock> F_BaPropBlock = AccessTools.FieldRefAccess<BloodAbsorber, MaterialPropertyBlock>("propBlock");
        private static readonly AccessTools.FieldRef<BloodAbsorber, ComputeBuffer> F_BaCbuff = AccessTools.FieldRefAccess<BloodAbsorber, ComputeBuffer>("cbuff");
        private static readonly AccessTools.FieldRef<BloodAbsorber, Coroutine> F_BaCheckFillRoutine = AccessTools.FieldRefAccess<BloodAbsorber, Coroutine>("checkFillRoutine");
        private static readonly MethodInfo M_BaClearedAbsorber = AccessTools.Method(typeof(BloodAbsorber), "ClearedAbsorber");

        // BloodCheckerManager private fields for authoritative room litter/clean sync
        private static readonly AccessTools.FieldRef<BloodCheckerManager, Dictionary<GameObject, List<BloodAbsorber>>> F_BcmRooms =
            AccessTools.FieldRefAccess<BloodCheckerManager, Dictionary<GameObject, List<BloodAbsorber>>>("rooms");
        private static readonly AccessTools.FieldRef<BloodCheckerManager, Dictionary<GameObject, HashSet<GoreSplatter>>> F_BcmRoomGore =
            AccessTools.FieldRefAccess<BloodCheckerManager, Dictionary<GameObject, HashSet<GoreSplatter>>>("roomGore");
        private static readonly AccessTools.FieldRef<BloodCheckerManager, Dictionary<GameObject, HashSet<EnemyIdentifierIdentifier>>> F_BcmRoomGibs =
            AccessTools.FieldRefAccess<BloodCheckerManager, Dictionary<GameObject, HashSet<EnemyIdentifierIdentifier>>>("roomGibs");
        private static readonly AccessTools.FieldRef<BloodCheckerManager, GameObject> F_BcmPondToDo =
            AccessTools.FieldRefAccess<BloodCheckerManager, GameObject>("pondToDoEntry");
        private static readonly AccessTools.FieldRef<BloodCheckerManager, int> F_BcmTotalLitter =
            AccessTools.FieldRefAccess<BloodCheckerManager, int>("totalLitterCount");

        // Cork & GhostDrone private fields
        private static readonly AccessTools.FieldRef<Cork, Rigidbody> F_CorkRb = AccessTools.FieldRefAccess<Cork, Rigidbody>("rb");
        private static readonly AccessTools.FieldRef<Cork, FloatOnWater> F_CorkFloater = AccessTools.FieldRefAccess<Cork, FloatOnWater>("floater");
        private static readonly AccessTools.FieldRef<Cork, bool> F_CorkDisallow = AccessTools.FieldRefAccess<Cork, bool>("disallowWiggle");
        private static readonly AccessTools.FieldRef<GhostDrone, Coroutine> F_GdCrt = AccessTools.FieldRefAccess<GhostDrone, Coroutine>("crt");
        private static readonly AccessTools.FieldRef<GhostDrone, GameObject> F_GdKillZone = AccessTools.FieldRefAccess<GhostDrone, GameObject>("killZone");
        private static readonly AccessTools.FieldRef<GhostDrone, bool> F_GdIsAttacking = AccessTools.FieldRefAccess<GhostDrone, bool>("isAttacking");
        private static readonly AccessTools.FieldRef<GhostDrone, Animator> F_GdAnim = AccessTools.FieldRefAccess<GhostDrone, Animator>("animator");
        private static readonly AccessTools.FieldRef<GhostDrone, Rigidbody> F_GdRb = AccessTools.FieldRefAccess<GhostDrone, Rigidbody>("rb");

        private sealed class GhostTargetState
        {
            public Vector3 Pos;
            public Quaternion Rot = Quaternion.identity;
            public bool Attacking;
            public float LastUpdate;
        }

        private readonly Dictionary<ulong, float> _wash7SLastSpraySent = new Dictionary<ulong, float>();
        private readonly HashSet<ulong> _wash7SCompletedAbsorbers = new HashSet<ulong>();
        private readonly HashSet<ulong> _wash7SKilledGhosts = new HashSet<ulong>();
        private readonly Dictionary<ulong, GhostDrone> _wash7SGhosts = new Dictionary<ulong, GhostDrone>();
        private readonly Dictionary<ulong, GhostTargetState> _wash7SGhostTargets = new Dictionary<ulong, GhostTargetState>();
        private readonly Dictionary<ulong, TerribleTasteBook> _wash7SBooks = new Dictionary<ulong, TerribleTasteBook>();
        private readonly Vector4[] _wash7SVec4Buf = new Vector4[32];
        private readonly List<ulong> _wash7STmpKeys = new List<ulong>(16);

        private float _next7SRoomSyncAt;
        private float _next7SGhostScanAt;
        private float _next7SGhostSendAt;
        private float _next7SPondSendAt;
        private float _last7SSentPondFill = -1f;
        private bool _last7SSentPondDraining;
        private bool _wash7SCorkPopped;
        private bool _wash7SFinalDoorOpened;
        private bool _wash7SStartedWashing;
        private bool _wash7SHigherAccuracy;

        // Public telemetry counters for automated 7-S tests
        public int Wash7SSpraysSynced { get; private set; }
        public int Wash7SAbsorbersCompletedSynced { get; private set; }
        public int Wash7SLitterClearedSynced { get; private set; }
        public int Wash7SRoomSnapshotsSynced { get; private set; }
        public int Wash7SCorkPoppedSynced { get; private set; }
        public int Wash7SBookShelvesSynced { get; private set; }
        public int Wash7SGhostsKilledSynced { get; private set; }
        public int Wash7SGhostPosesSynced { get; private set; }

        private void OnSceneLoaded7S()
        {
            _wash7SLastSpraySent.Clear();
            _wash7SCompletedAbsorbers.Clear();
            _wash7SKilledGhosts.Clear();
            _wash7SGhosts.Clear();
            _wash7SGhostTargets.Clear();
            _wash7SBooks.Clear();
            _next7SRoomSyncAt = 0f;
            _next7SGhostScanAt = 0f;
            _next7SGhostSendAt = 0f;
            _next7SPondSendAt = 0f;
            _last7SSentPondFill = -1f;
            _last7SSentPondDraining = false;
            _wash7SCorkPopped = false;
            _wash7SFinalDoorOpened = false;
            _wash7SStartedWashing = false;
            _wash7SHigherAccuracy = false;

            Wash7SSpraysSynced = 0;
            Wash7SAbsorbersCompletedSynced = 0;
            Wash7SLitterClearedSynced = 0;
            Wash7SRoomSnapshotsSynced = 0;
            Wash7SCorkPoppedSynced = 0;
            Wash7SBookShelvesSynced = 0;
            Wash7SGhostsKilledSynced = 0;
            Wash7SGhostPosesSynced = 0;
        }

        private bool IsIn7S()
        {
            return SessionManager.GetSafeSceneName() == "Level 7-S" || MonoSingleton<BloodCheckerManager>.Instance != null;
        }

        private void Scan7SObjects(float now)
        {
            if (now < _next7SGhostScanAt) return;
            _next7SGhostScanAt = now + 2.0f;

            GhostDrone[] ghosts = UnityEngine.Object.FindObjectsOfType<GhostDrone>(true);
            for (int i = 0; i < ghosts.Length; i++)
            {
                GhostDrone gd = ghosts[i];
                if (gd == null || StablePathId.IsInCheckpointTemplate(gd.transform)) continue;
                ulong id = StablePathId.Compute(gd);
                if (id == 0UL) continue;
                if (_wash7SKilledGhosts.Contains(id))
                {
                    if (gd.gameObject.activeInHierarchy)
                    {
                        using (SyncScope.EnterRemote()) gd.KillGhost();
                    }
                    continue;
                }
                _wash7SGhosts[id] = gd;
            }

            if (_wash7SBooks.Count == 0)
            {
                TerribleTasteBook[] books = UnityEngine.Object.FindObjectsOfType<TerribleTasteBook>(true);
                for (int i = 0; i < books.Length; i++)
                {
                    TerribleTasteBook b = books[i];
                    if (b == null) continue;
                    ulong id = StablePathId.Compute(b);
                    if (id != 0UL) _wash7SBooks[id] = b;
                }
            }
        }

        private void Update7S()
        {
            if (!_session.IsConnected || !IsIn7S()) return;
            float now = Time.realtimeSinceStartup;
            Scan7SObjects(now);

            BloodCheckerManager bcm = MonoSingleton<BloodCheckerManager>.Instance;
            if (bcm != null && bcm.pond != null)
            {
                // Detect Cork pop (either disallowWiggle triggered or pond.isDraining transitioning false -> true)
                if (!_wash7SCorkPopped)
                {
                    bool popped = bcm.pond.isDraining;
                    if (!popped)
                    {
                        Cork[] corks = UnityEngine.Object.FindObjectsOfType<Cork>(false);
                        for (int ci = 0; ci < corks.Length; ci++)
                        {
                            if (corks[ci] != null && F_CorkDisallow(corks[ci]))
                            {
                                popped = true;
                                break;
                            }
                        }
                    }
                    if (popped)
                    {
                        _wash7SCorkPopped = true;
                        Broadcast7SCorkPopped();
                    }
                }

                if (_session.IsHost && now >= _next7SPondSendAt)
                {
                    float fill = bcm.pond.bloodFillAmount;
                    bool draining = bcm.pond.isDraining;
                    if (Mathf.Abs(fill - _last7SSentPondFill) >= 0.015f || draining != _last7SSentPondDraining)
                    {
                        _next7SPondSendAt = now + 0.25f;
                        _last7SSentPondFill = fill;
                        _last7SSentPondDraining = draining;
                        _session.SendToAllClients(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
                        {
                            w.WriteByte(Wash7SOpPondState);
                            w.WriteFloat(fill);
                            w.WriteBool(draining);
                        });
                    }
                }
            }

            // Host authoritative 1 Hz room completion & litter count reconciliation
            if (_session.IsHost && bcm != null && now >= _next7SRoomSyncAt)
            {
                _next7SRoomSyncAt = now + 1.0f;
                Broadcast7SRoomState(bcm, -1);
            }

            // GhostDrone pose sync (Host -> Client at 12 Hz, smooth lerp on Client)
            if (_session.IsHost)
            {
                if (now >= _next7SGhostSendAt && _wash7SGhosts.Count > 0)
                {
                    _next7SGhostSendAt = now + 0.083f;
                    _wash7STmpKeys.Clear();
                    foreach (var kv in _wash7SGhosts)
                    {
                        if (kv.Value == null) _wash7STmpKeys.Add(kv.Key);
                    }
                    for (int i = 0; i < _wash7STmpKeys.Count; i++) _wash7SGhosts.Remove(_wash7STmpKeys[i]);

                    int activeCount = 0;
                    foreach (var kv in _wash7SGhosts)
                    {
                        if (kv.Value != null && kv.Value.gameObject.activeInHierarchy) activeCount++;
                    }
                    if (activeCount > 0)
                    {
                        _session.SendToAllClients(PacketType.Secret7SWash, DeliveryChannel.UnreliableSequenced, w =>
                        {
                            w.WriteByte(Wash7SOpGhostPose);
                            w.WriteByte((byte)Mathf.Min(activeCount, 32));
                            int written = 0;
                            foreach (var kv in _wash7SGhosts)
                            {
                                GhostDrone gd = kv.Value;
                                if (gd == null || !gd.gameObject.activeInHierarchy) continue;
                                if (written >= 32) break;
                                w.WriteULong(kv.Key);
                                w.WriteVector3(gd.transform.position);
                                w.WriteQuaternionCompact(gd.transform.rotation);
                                w.WriteBool(F_GdIsAttacking(gd));
                                written++;
                            }
                        });
                    }
                }
            }
            else if (_wash7SGhostTargets.Count > 0)
            {
                float alpha = 1f - Mathf.Exp(-14f * Mathf.Clamp(Time.deltaTime, 1e-4f, 0.08f));
                foreach (var kv in _wash7SGhostTargets)
                {
                    if (!_wash7SGhosts.TryGetValue(kv.Key, out GhostDrone gd) || gd == null || !gd.gameObject.activeInHierarchy)
                        continue;
                    GhostTargetState st = kv.Value;
                    // Pause autonomous client Fly/Attack coroutines so Host drives GhostDrone cleanly
                    Coroutine c = F_GdCrt(gd);
                    if (c != null)
                    {
                        gd.StopCoroutine(c);
                        F_GdCrt(gd) = null;
                    }
                    // Allow local vacuum pulling on Client to still tug toward player smoothly
                    if (gd.vacuumVelocity.sqrMagnitude > 0.001f)
                    {
                        st.Pos += gd.vacuumVelocity * Time.deltaTime;
                    }
                    gd.transform.position = Vector3.Lerp(gd.transform.position, st.Pos, alpha);
                    gd.transform.rotation = Quaternion.Slerp(gd.transform.rotation, st.Rot, alpha);
                    GameObject kz = F_GdKillZone(gd);
                    if (kz != null && kz.activeSelf != st.Attacking) kz.SetActive(st.Attacking);
                    F_GdIsAttacking(gd) = st.Attacking;
                    Animator anim = F_GdAnim(gd);
                    if (anim != null) anim.speed = st.Attacking ? 4f : 1f;
                }
            }
        }

        private void SendStateSnapshot7SToPeer(byte peerId)
        {
            if (!_session.IsHost || !IsIn7S()) return;
            BloodCheckerManager bcm = MonoSingleton<BloodCheckerManager>.Instance;
            if (bcm != null)
            {
                if (bcm.startedWashing)
                {
                    _session.SendPacket(peerId, PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteByte(Wash7SOpStartWashing);
                    });
                }
                if (bcm.higherAccuracy)
                {
                    _session.SendPacket(peerId, PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteByte(Wash7SOpHigherAccuracy);
                        w.WriteBool(true);
                    });
                }
                if (bcm.pond != null)
                {
                    if (_wash7SCorkPopped || bcm.pond.isDraining)
                    {
                        _session.SendPacket(peerId, PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
                        {
                            w.WriteByte(Wash7SOpCorkPopped);
                        });
                    }
                    _session.SendPacket(peerId, PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteByte(Wash7SOpPondState);
                        w.WriteFloat(bcm.pond.bloodFillAmount);
                        w.WriteBool(bcm.pond.isDraining);
                    });
                }
                Broadcast7SRoomState(bcm, peerId);
            }

            // Send every completed BloodAbsorber (including any already completed before late join)
            foreach (var kv in _registry.BloodAbsorbers)
            {
                if (kv.Value != null && kv.Value.isCompleted)
                {
                    _wash7SCompletedAbsorbers.Add(kv.Key);
                }
            }
            foreach (ulong id in _wash7SCompletedAbsorbers)
            {
                _session.SendPacket(peerId, PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(Wash7SOpAbsorberComplete);
                    w.WriteULong(id);
                });
            }
            foreach (ulong gid in _wash7SKilledGhosts)
            {
                _session.SendPacket(peerId, PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(Wash7SOpGhostKilled);
                    w.WriteULong(gid);
                    w.WriteVector3(Vector3.zero);
                });
            }
        }

        private void Broadcast7SRoomState(BloodCheckerManager bcm, int targetPeerId)
        {
            if (!_session.IsHost || bcm == null) return;
            bool started = bcm.startedWashing;
            bool hiAcc = bcm.higherAccuracy;
            bool doorOpen = bcm.finalDoorOpener != null && bcm.finalDoorOpener.activeSelf;
            if (doorOpen) _wash7SFinalDoorOpened = true;
            int roomCount = Mathf.Min(5, bcm.roomLitterCounts != null ? bcm.roomLitterCounts.Length : 0);

            Action<NetWriter> writeBody = w =>
            {
                w.WriteByte(Wash7SOpRoomState);
                w.WriteBool(started);
                w.WriteBool(hiAcc);
                w.WriteBool(doorOpen);
                w.WriteByte((byte)roomCount);
                for (int i = 0; i < roomCount; i++)
                {
                    w.WriteInt(bcm.roomLitterCounts[i]);
                    bool done = bcm.roomCompletions != null && i < bcm.roomCompletions.Length && bcm.roomCompletions[i];
                    w.WriteBool(done);
                }
            };

            if (targetPeerId >= 0)
                _session.SendPacket((byte)targetPeerId, PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, writeBody);
            else
                _session.SendToAllClients(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, writeBody);
        }

        public void Broadcast7SStartWashing()
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote) return;
            if (_wash7SStartedWashing) return;
            _wash7SStartedWashing = true;
            _session.Broadcast(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(Wash7SOpStartWashing);
            });
        }

        public void Broadcast7SHigherAccuracy(bool useHigher)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote) return;
            if (_wash7SHigherAccuracy == useHigher) return;
            _wash7SHigherAccuracy = useHigher;
            _session.Broadcast(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(Wash7SOpHigherAccuracy);
                w.WriteBool(useHigher);
            });
        }

        public void Broadcast7SWasherSpray(BloodAbsorber ab, List<ParticleCollisionEvent> pEvents, Vector3 nozzlePos, MeshRenderer hitChild)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || ab == null || pEvents == null || pEvents.Count == 0) return;
            ulong id = _registry.GetId(ab);
            if (id == 0UL) return;

            float now = Time.realtimeSinceStartup;
            if (_wash7SLastSpraySent.TryGetValue(id, out float lastSent) && now - lastSent < 0.05f)
                return;
            _wash7SLastSpraySent[id] = now;

            short childIdx = -1;
            if (hitChild != null)
            {
                MeshRenderer[] arr = F_BaAbsorbers(ab);
                if (arr != null)
                {
                    int idx = Array.IndexOf(arr, hitChild);
                    if (idx >= 0 && idx <= short.MaxValue) childIdx = (short)idx;
                }
            }

            int total = pEvents.Count;
            int maxSamples = Mathf.Min(total, 16);
            int step = Mathf.Max(1, total / maxSamples);
            int sampleCount = 0;
            for (int i = 0; i < total && sampleCount < 16; i += step)
            {
                Vector3 pt = pEvents[i].intersection;
                _wash7SVec4Buf[sampleCount++] = new Vector4(pt.x, pt.y, pt.z, 0f);
            }
            if (sampleCount == 0) return;

            _session.Broadcast(PacketType.Secret7SWash, DeliveryChannel.ReliableUnordered, w =>
            {
                w.WriteByte(Wash7SOpSpray);
                w.WriteULong(id);
                w.WriteShort(childIdx);
                w.WriteVector3(nozzlePos);
                w.WriteByte((byte)sampleCount);
                for (int i = 0; i < sampleCount; i++)
                {
                    Vector4 v = _wash7SVec4Buf[i];
                    w.WriteVector3(new Vector3(v.x, v.y, v.z));
                }
            });
        }

        public void Broadcast7SAbsorberComplete(BloodAbsorber ab)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || ab == null) return;
            ulong id = _registry.GetId(ab);
            if (id == 0UL) return;
            if (!_wash7SCompletedAbsorbers.Add(id)) return;
            _session.Broadcast(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(Wash7SOpAbsorberComplete);
                w.WriteULong(id);
            });
        }

        public void Broadcast7SCorkPopped()
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote) return;
            _wash7SCorkPopped = true;
            _session.Broadcast(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(Wash7SOpCorkPopped);
            });
        }

        public void Broadcast7SLitterCleared(Vector3 pos, byte kind)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || !IsIn7S()) return;
            _session.Broadcast(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(Wash7SOpLitterCleared);
                w.WriteVector3(pos);
                w.WriteByte(kind);
            });
        }

        public void Broadcast7SBookShelfSpin(TerribleTasteBook book)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || book == null) return;
            ulong id = StablePathId.Compute(book);
            if (id == 0UL) return;
            _wash7SBooks[id] = book;
            _session.Broadcast(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(Wash7SOpBookShelfSpin);
                w.WriteULong(id);
            });
        }

        public void Broadcast7SGhostKilled(GhostDrone gd)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || gd == null) return;
            ulong id = StablePathId.Compute(gd);
            if (id != 0UL)
            {
                _wash7SKilledGhosts.Add(id);
                _wash7SGhosts.Remove(id);
                _wash7SGhostTargets.Remove(id);
            }
            Vector3 pos = gd.transform.position;
            _session.Broadcast(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(Wash7SOpGhostKilled);
                w.WriteULong(id);
                w.WriteVector3(pos);
            });
        }

        public void Broadcast7SGhostSuckPull(GhostDrone gd, Vector3 vel)
        {
            if (!_session.IsClient || !_session.IsConnected || SyncScope.IsApplyingRemote || gd == null) return;
            ulong id = StablePathId.Compute(gd);
            if (id == 0UL) return;
            _session.SendToHost(PacketType.Secret7SWash, DeliveryChannel.Unreliable, w =>
            {
                w.WriteByte(Wash7SOpGhostSuckPull);
                w.WriteULong(id);
                w.WriteVector3(vel);
            });
        }

        private void OnWashReceived(byte fromPeer, NetReader r)
        {
            byte op = r.ReadByte();
            switch (op)
            {
                case Wash7SOpStartWashing:
                {
                    if (_session.IsHost)
                    {
                        _session.SendToAllClients(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w => w.WriteByte(Wash7SOpStartWashing), fromPeer);
                    }
                    _wash7SStartedWashing = true;
                    BloodCheckerManager bcm = MonoSingleton<BloodCheckerManager>.Instance;
                    if (bcm != null && !bcm.startedWashing)
                    {
                        using (SyncScope.EnterRemote()) bcm.StartCheckingBlood();
                    }
                    break;
                }
                case Wash7SOpHigherAccuracy:
                {
                    bool useHi = r.ReadBool();
                    if (_session.IsHost)
                    {
                        _session.SendToAllClients(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
                        {
                            w.WriteByte(Wash7SOpHigherAccuracy);
                            w.WriteBool(useHi);
                        }, fromPeer);
                    }
                    _wash7SHigherAccuracy = useHi;
                    BloodCheckerManager bcm = MonoSingleton<BloodCheckerManager>.Instance;
                    if (bcm != null && bcm.higherAccuracy != useHi)
                    {
                        using (SyncScope.EnterRemote()) bcm.HigherAccuracy(useHi);
                    }
                    break;
                }
                case Wash7SOpSpray:
                {
                    ulong id = r.ReadULong();
                    short childIdx = r.ReadShort();
                    Vector3 nozzlePos = r.ReadVector3();
                    byte count = r.ReadByte();
                    int n = Mathf.Min((int)count, _wash7SVec4Buf.Length);
                    for (int i = 0; i < count; i++)
                    {
                        Vector3 pt = r.ReadVector3();
                        if (i < n) _wash7SVec4Buf[i] = new Vector4(pt.x, pt.y, pt.z, Vector3.Distance(pt, nozzlePos));
                    }
                    if (_session.IsHost)
                    {
                        _session.SendToAllClients(PacketType.Secret7SWash, DeliveryChannel.ReliableUnordered, w =>
                        {
                            w.WriteByte(Wash7SOpSpray);
                            w.WriteULong(id);
                            w.WriteShort(childIdx);
                            w.WriteVector3(nozzlePos);
                            w.WriteByte((byte)n);
                            for (int i = 0; i < n; i++)
                            {
                                Vector4 v = _wash7SVec4Buf[i];
                                w.WriteVector3(new Vector3(v.x, v.y, v.z));
                            }
                        }, fromPeer);
                    }
                    Wash7SSpraysSynced++;
                    BloodAbsorber ab = _registry.Resolve(_registry.BloodAbsorbers, id);
                    if (ab != null && n > 0)
                    {
                        ApplyRemoteWasherSprayGpu(ab, childIdx, n);
                    }
                    break;
                }
                case Wash7SOpAbsorberComplete:
                {
                    ulong id = r.ReadULong();
                    if (_session.IsHost)
                    {
                        _session.SendToAllClients(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
                        {
                            w.WriteByte(Wash7SOpAbsorberComplete);
                            w.WriteULong(id);
                        }, fromPeer);
                    }
                    _wash7SCompletedAbsorbers.Add(id);
                    Wash7SAbsorbersCompletedSynced++;
                    BloodAbsorber ab = _registry.Resolve(_registry.BloodAbsorbers, id);
                    if (ab != null)
                    {
                        ApplyRemoteAbsorberComplete(ab);
                    }
                    break;
                }
                case Wash7SOpPondState:
                {
                    float fill = r.ReadFloat();
                    bool draining = r.ReadBool();
                    if (_session.IsHost) return;
                    BloodCheckerManager bcm = MonoSingleton<BloodCheckerManager>.Instance;
                    if (bcm != null && bcm.pond != null)
                    {
                        bcm.pond.bloodFillAmount = Mathf.Clamp01(fill);
                        if (draining) bcm.pond.isDraining = true;
                    }
                    break;
                }
                case Wash7SOpCorkPopped:
                {
                    if (_session.IsHost)
                    {
                        _session.SendToAllClients(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w => w.WriteByte(Wash7SOpCorkPopped), fromPeer);
                    }
                    _wash7SCorkPopped = true;
                    Wash7SCorkPoppedSynced++;
                    ApplyRemoteCorkPop();
                    break;
                }
                case Wash7SOpLitterCleared:
                {
                    Vector3 pos = r.ReadVector3();
                    byte kind = r.ReadByte();
                    if (_session.IsHost)
                    {
                        _session.SendToAllClients(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
                        {
                            w.WriteByte(Wash7SOpLitterCleared);
                            w.WriteVector3(pos);
                            w.WriteByte(kind);
                        }, fromPeer);
                    }
                    Wash7SLitterClearedSynced++;
                    ApplyRemoteLitterCleared(pos, kind);
                    break;
                }
                case Wash7SOpRoomState:
                {
                    bool started = r.ReadBool();
                    bool hiAcc = r.ReadBool();
                    bool doorOpen = r.ReadBool();
                    byte count = r.ReadByte();
                    int[] litterCounts = new int[count];
                    bool[] completions = new bool[count];
                    for (int i = 0; i < count; i++)
                    {
                        litterCounts[i] = r.ReadInt();
                        completions[i] = r.ReadBool();
                    }
                    if (_session.IsHost) return;
                    Wash7SRoomSnapshotsSynced++;
                    ApplyRemote7SRoomState(started, hiAcc, doorOpen, litterCounts, completions);
                    break;
                }
                case Wash7SOpBookShelfSpin:
                {
                    ulong id = r.ReadULong();
                    if (_session.IsHost)
                    {
                        _session.SendToAllClients(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
                        {
                            w.WriteByte(Wash7SOpBookShelfSpin);
                            w.WriteULong(id);
                        }, fromPeer);
                    }
                    Wash7SBookShelvesSynced++;
                    ApplyRemoteBookShelfSpin(id);
                    break;
                }
                case Wash7SOpGhostPose:
                {
                    byte count = r.ReadByte();
                    float now = Time.realtimeSinceStartup;
                    for (int i = 0; i < count; i++)
                    {
                        ulong id = r.ReadULong();
                        Vector3 pos = r.ReadVector3();
                        Quaternion rot = r.ReadQuaternionCompact();
                        bool atk = r.ReadBool();
                        if (_session.IsHost || _wash7SKilledGhosts.Contains(id)) continue;
                        if (!_wash7SGhostTargets.TryGetValue(id, out GhostTargetState st))
                        {
                            st = new GhostTargetState();
                            _wash7SGhostTargets[id] = st;
                        }
                        st.Pos = pos;
                        st.Rot = rot;
                        st.Attacking = atk;
                        st.LastUpdate = now;
                    }
                    if (!_session.IsHost && count > 0) Wash7SGhostPosesSynced++;
                    break;
                }
                case Wash7SOpGhostSuckPull:
                {
                    ulong id = r.ReadULong();
                    Vector3 vel = r.ReadVector3();
                    if (!_session.IsHost) return;
                    if (_wash7SGhosts.TryGetValue(id, out GhostDrone gd) && gd != null && gd.gameObject.activeInHierarchy)
                    {
                        gd.vacuumVelocity = vel;
                    }
                    break;
                }
                case Wash7SOpGhostKilled:
                {
                    ulong id = r.ReadULong();
                    Vector3 pos = r.ReadVector3();
                    if (_session.IsHost)
                    {
                        _session.SendToAllClients(PacketType.Secret7SWash, DeliveryChannel.ReliableOrdered, w =>
                        {
                            w.WriteByte(Wash7SOpGhostKilled);
                            w.WriteULong(id);
                            w.WriteVector3(pos);
                        }, fromPeer);
                    }
                    if (id != 0UL) _wash7SKilledGhosts.Add(id);
                    Wash7SGhostsKilledSynced++;
                    ApplyRemoteGhostKilled(id, pos);
                    break;
                }
            }
        }

        private void ApplyRemoteWasherSprayGpu(BloodAbsorber ab, int hitChildIdx, int hitCount)
        {
            if (ab == null || hitCount <= 0) return;
            CommandBuffer cb = F_BaCb(ab);
            Material absMat = F_BaAbsMat(ab);
            ComputeBuffer cbuff = F_BaCbuff(ab);
            MeshRenderer[] absorbers = F_BaAbsorbers(ab);
            MeshFilter[] absorberMFs = F_BaAbsorberMFs(ab);
            MaterialPropertyBlock propBlock = F_BaPropBlock(ab);
            if (cb == null || absMat == null || cbuff == null || absorbers == null || absorberMFs == null || propBlock == null ||
                ab.paintBuffer == null || ab.bloodMap == null)
                return;

            using (PerfProfiler.EnterExternalGameCall())
            {
                if (!F_BaIsWashing(ab))
                {
                    cb.Clear();
                    cb.SetRenderTarget(ab.paintBuffer);
                    cb.ClearRenderTarget(clearDepth: false, clearColor: true, Color.black);
                }
                F_BaIsWashing(ab) = true;
                int clampedCount = Mathf.Min(hitCount, cbuff.count);
                cbuff.SetData(_wash7SVec4Buf, 0, 0, clampedCount);
                F_BaIsSleeping(ab) = false;
                F_BaSleepTimer(ab) = 0f;

                absMat.SetFloat("_HitCount", clampedCount);
                absMat.SetBuffer("_HitData", cbuff);
                absMat.SetTexture("_MainTex", ab.paintBuffer);
                absMat.SetTexture("_NoiseTex", ab.noiseTex);

                cb.Clear();
                cb.SetRenderTarget(ab.paintBuffer);
                propBlock.SetFloat("_IsWashing", 1f);

                if (hitChildIdx >= 0 && hitChildIdx < absorbers.Length && absorbers[hitChildIdx] != null && absorberMFs[hitChildIdx] != null && absorberMFs[hitChildIdx].sharedMesh != null)
                {
                    MeshRenderer mr = absorbers[hitChildIdx];
                    int subMeshCount = absorberMFs[hitChildIdx].sharedMesh.subMeshCount;
                    for (int i = 0; i < subMeshCount; i++)
                    {
                        cb.DrawRenderer(mr, absMat, i, 4);
                    }
                    mr.SetPropertyBlock(propBlock);
                }
                else
                {
                    for (int j = 0; j < absorbers.Length; j++)
                    {
                        MeshRenderer mr = absorbers[j];
                        if (mr == null || absorberMFs[j] == null || absorberMFs[j].sharedMesh == null) continue;
                        int subMeshCount = absorberMFs[j].sharedMesh.subMeshCount;
                        for (int k = 0; k < subMeshCount; k++)
                        {
                            cb.DrawRenderer(mr, absMat, k, 4);
                        }
                        mr.SetPropertyBlock(propBlock);
                    }
                }

                Graphics.ExecuteCommandBuffer(cb);
                absMat.SetTexture("_VisibilityMask", ab.visibilityMask != null ? (Texture)ab.visibilityMask : Texture2D.whiteTexture);
                Graphics.Blit(ab.paintBuffer, ab.bloodMap, absMat, 3);
            }
        }

        private void ApplyRemoteAbsorberComplete(BloodAbsorber ab)
        {
            if (ab == null) return;
            using (SyncScope.EnterRemote())
            using (PerfProfiler.EnterExternalGameCall())
            {
                CommandBuffer cb = F_BaCb(ab);
                if (cb != null && ab.bloodMap != null)
                {
                    cb.Clear();
                    cb.SetRenderTarget(ab.bloodMap);
                    cb.ClearRenderTarget(clearDepth: false, clearColor: true, Color.black);
                    Graphics.ExecuteCommandBuffer(cb);
                }
                F_BaIsWashing(ab) = true;
                ab.fillAmount = 0f;
                if (!ab.isCompleted)
                {
                    ab.isCompleted = true;
                    F_BaCheckFillRoutine(ab) = null;
                    if (M_BaClearedAbsorber != null)
                    {
                        var enumerator = M_BaClearedAbsorber.Invoke(ab, null) as System.Collections.IEnumerator;
                        if (enumerator != null && ab.gameObject.activeInHierarchy)
                        {
                            ab.StartCoroutine(enumerator);
                        }
                    }
                }
            }
        }

        private void ApplyRemoteCorkPop()
        {
            using (SyncScope.EnterRemote())
            {
                Cork[] corks = UnityEngine.Object.FindObjectsOfType<Cork>(true);
                for (int i = 0; i < corks.Length; i++)
                {
                    Cork c = corks[i];
                    if (c == null) continue;
                    Rigidbody rb = F_CorkRb(c) ?? c.GetComponent<Rigidbody>();
                    if (rb != null)
                    {
                        rb.isKinematic = false;
                        rb.AddForce(Vector3.up);
                    }
                    FloatOnWater fl = F_CorkFloater(c) ?? c.GetComponent<FloatOnWater>();
                    if (fl != null) fl.enabled = true;
                    F_CorkDisallow(c) = true;
                    if (c.vortex != null) c.vortex.SetActive(true);
                    if (c.tinter != null) c.tinter.isDraining = true;
                    UnityEngine.Object.Destroy(c);
                }
                BloodCheckerManager bcm = MonoSingleton<BloodCheckerManager>.Instance;
                if (bcm != null && bcm.pond != null)
                {
                    bcm.pond.isDraining = true;
                }
            }
        }

        private void ApplyRemoteLitterCleared(Vector3 pos, byte kind)
        {
            using (SyncScope.EnterRemote())
            {
                if (kind == 0)
                {
                    // Find nearest active GoreSplatter within 7.5m and repool it
                    GoreSplatter best = null;
                    float bestDistSq = 7.5f * 7.5f;
                    GoreSplatter[] gores = UnityEngine.Object.FindObjectsOfType<GoreSplatter>(false);
                    for (int i = 0; i < gores.Length; i++)
                    {
                        GoreSplatter g = gores[i];
                        if (g == null || !g.gameObject.activeInHierarchy) continue;
                        float dSq = (g.transform.position - pos).sqrMagnitude;
                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            best = g;
                        }
                    }
                    if (best != null)
                    {
                        best.Repool();
                    }
                }
                else
                {
                    // Find nearest dead gib limb collider within 7.5m and remove it via GibDestroyer.LimbBegone
                    Collider bestCol = null;
                    float bestDistSq = 7.5f * 7.5f;
                    EnemyIdentifierIdentifier[] eids = UnityEngine.Object.FindObjectsOfType<EnemyIdentifierIdentifier>(false);
                    for (int i = 0; i < eids.Length; i++)
                    {
                        EnemyIdentifierIdentifier eii = eids[i];
                        if (eii == null || !eii.gameObject.activeInHierarchy || eii.transform.lossyScale == Vector3.zero) continue;
                        if (eii.eid == null || !eii.eid.dead) continue;
                        float dSq = (eii.transform.position - pos).sqrMagnitude;
                        if (dSq < bestDistSq && eii.TryGetComponent<Collider>(out Collider col))
                        {
                            bestDistSq = dSq;
                            bestCol = col;
                        }
                    }
                    if (bestCol != null)
                    {
                        GibDestroyer.LimbBegone(bestCol);
                    }
                }
            }
        }

        private void ApplyRemote7SRoomState(bool started, bool hiAcc, bool doorOpen, int[] litterCounts, bool[] completions)
        {
            BloodCheckerManager bcm = MonoSingleton<BloodCheckerManager>.Instance;
            if (bcm == null) return;
            using (SyncScope.EnterRemote())
            {
                if (started && !bcm.startedWashing)
                {
                    _wash7SStartedWashing = true;
                    bcm.StartCheckingBlood();
                }
                if (bcm.higherAccuracy != hiAcc)
                {
                    _wash7SHigherAccuracy = hiAcc;
                    bcm.HigherAccuracy(hiAcc);
                }

                Dictionary<GameObject, HashSet<GoreSplatter>> roomGore = F_BcmRoomGore(bcm);
                Dictionary<GameObject, HashSet<EnemyIdentifierIdentifier>> roomGibs = F_BcmRoomGibs(bcm);
                Dictionary<GameObject, List<BloodAbsorber>> rooms = F_BcmRooms(bcm);

                int totalLitter = 0;
                int n = Mathf.Min(litterCounts.Length, bcm.trackedRooms != null ? bcm.trackedRooms.Count : 0);
                for (int i = 0; i < n; i++)
                {
                    if (bcm.roomLitterCounts != null && i < bcm.roomLitterCounts.Length)
                        bcm.roomLitterCounts[i] = litterCounts[i];
                    totalLitter += Mathf.Max(0, litterCounts[i]);

                    GameObject roomObj = bcm.trackedRooms[i];
                    bool roomDone = i < completions.Length && completions[i];

                // Only sweep stray local physics gore/gibs when Host confirms the room is actually completed (roomDone == true),
                // never merely when litterCounts[i] == 0 (which happens before Host activates/enters a room and would wipe client's trash!).
                if (roomDone && litterCounts[i] <= 0 && roomObj != null)
                    {
                        if (roomGore != null && roomGore.TryGetValue(roomObj, out var gSet))
                        {
                            foreach (GoreSplatter g in gSet)
                            {
                                if (g != null && g.gameObject.activeInHierarchy) g.Repool();
                            }
                            gSet.Clear();
                        }
                        if (roomGibs != null && roomGibs.TryGetValue(roomObj, out var gibSet))
                        {
                            foreach (EnemyIdentifierIdentifier eii in gibSet)
                            {
                                if (eii != null && eii.gameObject.activeInHierarchy && eii.TryGetComponent<Collider>(out Collider col))
                                {
                                    GibDestroyer.LimbBegone(col);
                                }
                            }
                            gibSet.Clear();
                        }
                        if (bcm.pond != null && roomObj == bcm.pond.owningRoom && bcm.pondLitter != null)
                        {
                            foreach (GameObject pl in bcm.pondLitter)
                            {
                                if (pl == null) continue;
                                if (pl.TryGetComponent<GoreSplatter>(out var pg)) pg.Repool();
                                else if (pl.TryGetComponent<Collider>(out var pc)) GibDestroyer.LimbBegone(pc);
                            }
                            bcm.pondLitter.Clear();
                        }
                    }

                    if (roomDone && roomObj != null)
                    {
                        if (rooms != null && rooms.TryGetValue(roomObj, out var abList))
                        {
                            for (int j = 0; j < abList.Count; j++)
                            {
                                BloodAbsorber ab = abList[j];
                                if (ab != null && !ab.isCompleted)
                                {
                                    ApplyRemoteAbsorberComplete(ab);
                                }
                                if (ab != null && bcm.toDoEntries != null && bcm.toDoEntries.TryGetValue(ab, out GameObject td) && td != null && td.transform.childCount > 0)
                                {
                                    td.transform.GetChild(0).gameObject.SetActive(true);
                                }
                            }
                        }
                        if (bcm.pond != null && roomObj == bcm.pond.owningRoom)
                        {
                            bcm.pond.bloodFillAmount = 0f;
                            GameObject pondTd = F_BcmPondToDo(bcm);
                            if (pondTd != null && pondTd.transform.childCount > 0)
                                pondTd.transform.GetChild(0).gameObject.SetActive(true);
                        }
                    }

                    if (bcm.roomCompletions != null && i < bcm.roomCompletions.Length)
                        bcm.roomCompletions[i] = roomDone;
                    if (bcm.completedRoomStates != null && i < bcm.completedRoomStates.Count && bcm.completedRoomStates[i] != null)
                        bcm.completedRoomStates[i].SetActive(roomDone);
                }

                F_BcmTotalLitter(bcm) = totalLitter;
                if (doorOpen)
                {
                    _wash7SFinalDoorOpened = true;
                    if (bcm.finalDoorOpener != null && !bcm.finalDoorOpener.activeSelf)
                        bcm.finalDoorOpener.SetActive(true);
                }
            }
        }

        private void ApplyRemoteBookShelfSpin(ulong id)
        {
            TerribleTasteBook book = null;
            if (!_wash7SBooks.TryGetValue(id, out book) || book == null)
            {
                TerribleTasteBook[] books = UnityEngine.Object.FindObjectsOfType<TerribleTasteBook>(true);
                for (int i = 0; i < books.Length; i++)
                {
                    if (books[i] == null) continue;
                    ulong cid = StablePathId.Compute(books[i]);
                    if (cid != 0UL) _wash7SBooks[cid] = books[i];
                    if (cid == id) book = books[i];
                }
            }
            if (book != null)
            {
                using (SyncScope.EnterRemote()) book.ActivateBookShelf();
            }
        }

        private void ApplyRemoteGhostKilled(ulong id, Vector3 pos)
        {
            GhostDrone gd = null;
            if (id != 0UL && _wash7SGhosts.TryGetValue(id, out GhostDrone cached) && cached != null)
            {
                gd = cached;
            }
            if (gd == null)
            {
                GhostDrone[] all = UnityEngine.Object.FindObjectsOfType<GhostDrone>(true);
                float bestDistSq = 10f * 10f;
                for (int i = 0; i < all.Length; i++)
                {
                    GhostDrone c = all[i];
                    if (c == null) continue;
                    if (id != 0UL && StablePathId.Compute(c) == id) { gd = c; break; }
                    if (pos != Vector3.zero)
                    {
                        float dSq = (c.transform.position - pos).sqrMagnitude;
                        if (dSq < bestDistSq) { bestDistSq = dSq; gd = c; }
                    }
                }
            }
            if (id != 0UL)
            {
                _wash7SGhosts.Remove(id);
                _wash7SGhostTargets.Remove(id);
            }
            if (gd != null)
            {
                using (SyncScope.EnterRemote()) gd.KillGhost();
            }
        }
    }

    [HarmonyPatch(typeof(BloodCheckerManager), nameof(BloodCheckerManager.StartCheckingBlood))]
    internal static class Patch_BloodCheckerManager_StartCheckingBlood
    {
        private static void Postfix()
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Secrets.Broadcast7SStartWashing();
        }
    }

    [HarmonyPatch(typeof(BloodCheckerManager), nameof(BloodCheckerManager.HigherAccuracy))]
    internal static class Patch_BloodCheckerManager_HigherAccuracy
    {
        private static void Postfix(bool useHigherAccuracy)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Secrets.Broadcast7SHigherAccuracy(useHigherAccuracy);
        }
    }

    [HarmonyPatch(typeof(BloodAbsorber), nameof(BloodAbsorber.ProcessWasherSpray))]
    internal static class Patch_BloodAbsorber_ProcessWasherSpray
    {
        private static void Postfix(BloodAbsorber __instance, ref List<ParticleCollisionEvent> pEvents, Vector3 position, MeshRenderer hitChild)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Secrets.Broadcast7SWasherSpray(__instance, pEvents, position, hitChild);
        }
    }

    [HarmonyPatch(typeof(BloodAbsorber), "ClearedAbsorber")]
    internal static class Patch_BloodAbsorber_ClearedAbsorber
    {
        private static void Prefix(BloodAbsorber __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Secrets.Broadcast7SAbsorberComplete(__instance);
        }
    }

    [HarmonyPatch(typeof(GoreSplatter), nameof(GoreSplatter.Repool))]
    internal static class Patch_GoreSplatter_Repool_7S
    {
        private static void Prefix(GoreSplatter __instance)
        {
            if (SyncScope.IsApplyingRemote || __instance == null || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            if (MonoSingleton<BloodCheckerManager>.Instance == null) return;
            if (__instance.gameObject.activeInHierarchy)
            {
                MpRuntime.Instance.Secrets.Broadcast7SLitterCleared(__instance.transform.position, 0);
            }
        }
    }

    [HarmonyPatch(typeof(GibDestroyer), nameof(GibDestroyer.LimbBegone))]
    internal static class Patch_GibDestroyer_LimbBegone_7S
    {
        private static void Prefix(Collider col)
        {
            if (SyncScope.IsApplyingRemote || col == null || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            if (MonoSingleton<BloodCheckerManager>.Instance == null) return;
            MpRuntime.Instance.Secrets.Broadcast7SLitterCleared(col.transform.position, 1);
        }
    }

    [HarmonyPatch(typeof(TerribleTasteBook), nameof(TerribleTasteBook.ActivateBookShelf))]
    internal static class Patch_TerribleTasteBook_ActivateBookShelf
    {
        private static void Postfix(TerribleTasteBook __instance)
        {
            if (SyncScope.IsApplyingRemote || __instance == null || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Secrets.Broadcast7SBookShelfSpin(__instance);
        }
    }

    [HarmonyPatch(typeof(GhostDrone), nameof(GhostDrone.KillGhost))]
    internal static class Patch_GhostDrone_KillGhost
    {
        private static void Prefix(GhostDrone __instance)
        {
            if (SyncScope.IsApplyingRemote || __instance == null || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Secrets.Broadcast7SGhostKilled(__instance);
        }
    }

    [HarmonyPatch(typeof(GhostDrone), "TryFindPlayer")]
    internal static class Patch_GhostDrone_TryFindPlayer
    {
        private static bool Prefix()
        {
            // Host drives GhostDrone aggro & movement; Client interpolates from Host snapshots
            if (MpRuntime.Instance != null && MpRuntime.Instance.Session.IsClient && MpRuntime.Instance.Session.IsConnected)
                return false;
            return true;
        }
    }

    [HarmonyPatch(typeof(GhostDrone), "LateUpdate")]
    internal static class Patch_GhostDrone_LateUpdate
    {
        private static void Prefix(GhostDrone __instance)
        {
            if (SyncScope.IsApplyingRemote || __instance == null || MpRuntime.Instance == null) return;
            if (MpRuntime.Instance.Session.IsClient && MpRuntime.Instance.Session.IsConnected && __instance.vacuumVelocity.sqrMagnitude > 0.01f)
            {
                MpRuntime.Instance.Secrets.Broadcast7SGhostSuckPull(__instance, __instance.vacuumVelocity);
            }
        }
    }
}
