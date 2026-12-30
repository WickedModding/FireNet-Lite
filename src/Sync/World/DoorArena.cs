using System.Collections.Generic;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.World
{
    public enum DoorOp : byte
    {
        Open = 1,
        Close = 2,
        Lock = 3,
        Unlock = 4,
        LockOpen = 5,
        LockClose = 6
    }

    public sealed class DoorAndArenaSync
    {
        private struct RoomBoundsCache
        {
            public bool Valid;
            public bool IsRoomCandidate;
            public bool IsGiant;
            public Bounds WorldBounds;
        }

        private readonly SessionManager _session;
        private readonly SceneRegistry _registry;
        private readonly HashSet<ulong> _openedDoors = new HashSet<ulong>();
        private readonly HashSet<ulong> _lockedDoors = new HashSet<ulong>();
        private readonly HashSet<ulong> _activatedArenas = new HashSet<ulong>();
        private readonly HashSet<ulong> _activatedObjectActivators = new HashSet<ulong>();
        private readonly Dictionary<GameObject, int> _deferredDeactivateRooms = new Dictionary<GameObject, int>(16);
        private readonly Dictionary<int, RoomBoundsCache> _roomBoundsCache = new Dictionary<int, RoomBoundsCache>(64);
        private readonly List<GameObject> _tmpDeferredCheck = new List<GameObject>(16);
        private readonly List<Vector3> _playerPosBuf = new List<Vector3>(8);
        private readonly List<Collider> _colScratch = new List<Collider>(64);
        private readonly Collider[] _roomProbeCols = new Collider[32];
        private float _nextDeferredCullAt;
        private float _pendingLockoutTpTime = -1f;
        private Vector3 _pendingLockoutPos;

        public int DoorEventsReceived { get; private set; }
        public int ArenaEventsReceived { get; private set; }
        public int ActivatorEventsReceived { get; private set; }
        public int DeferredRoomsProtectedCount { get; private set; }
        public int DeferredRoomsUnloadedCount { get; private set; }
        public int CurrentDeferredRoomCount => _deferredDeactivateRooms.Count;
        internal static bool IsApplyingRemoteWaveAdvance;

        public DoorAndArenaSync(SessionManager session, SceneRegistry registry)
        {
            _session = session;
            _registry = registry;
            _session.RegisterHandler(PacketType.DoorState, OnDoorStateReceived);
            _session.RegisterHandler(PacketType.ArenaActivate, OnArenaActivateReceived);
            _session.RegisterHandler(PacketType.WaveAdvance, OnWaveAdvanceReceived);
            _session.RegisterHandler(PacketType.ActivateNextWaveHpEvent, OnWaveHpReceived);
            _session.RegisterHandler(PacketType.ObjectActivatorEvent, OnObjectActivatorReceived);
        }

        public void OnSceneLoaded()
        {
            OnCheckpointRoomsReset();
            DoorEventsReceived = 0;
            ArenaEventsReceived = 0;
            ActivatorEventsReceived = 0;
            DeferredRoomsProtectedCount = 0;
            DeferredRoomsUnloadedCount = 0;
        }

        public void OnCheckpointRoomsReset()
        {
            _openedDoors.Clear();
            _lockedDoors.Clear();
            _activatedArenas.Clear();
            _activatedObjectActivators.Clear();
            _deferredDeactivateRooms.Clear();
            _roomBoundsCache.Clear();
            _pendingLockoutTpTime = -1f;
        }

        public void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (_pendingLockoutTpTime > 0f && now >= _pendingLockoutTpTime)
            {
                _pendingLockoutTpTime = -1f;
                MpRuntime.Instance?.Players.TeleportLocalPlayer(_pendingLockoutPos, "PULLED INTO ARENA");
            }
            if (_deferredDeactivateRooms.Count > 0 && now >= _nextDeferredCullAt)
            {
                _nextDeferredCullAt = now + 0.35f;
                ProcessDeferredRoomDeactivations();
            }
        }

        public void CancelDeferredDeactivation(Door door)
        {
            if (door == null || door.activatedRooms == null || _deferredDeactivateRooms.Count == 0) return;
            for (int i = 0; i < door.activatedRooms.Length; i++)
            {
                GameObject room = door.activatedRooms[i];
                if (room != null) _deferredDeactivateRooms.Remove(room);
            }
        }

        public void BroadcastDoorOp(Door door, DoorOp op, bool flag = false)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || door == null) return;
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene) return;
            ulong id = _registry.GetId(door);
            if (id == 0UL) return;

            if (op == DoorOp.Open) _openedDoors.Add(id);
            else if (op == DoorOp.Close) _openedDoors.Remove(id);
            else if (op == DoorOp.Lock) _lockedDoors.Add(id);
            else if (op == DoorOp.Unlock) _lockedDoors.Remove(id);

            _session.Broadcast(PacketType.DoorState, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteULong(id);
                w.WriteByte((byte)op);
                w.WriteBool(flag);
            });
        }

        public void BroadcastArenaActivate(ActivateArena arena)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || arena == null) return;
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene) return;
            ulong id = _registry.GetId(arena);
            if (id == 0UL)
            {
                Plugin.Log?.LogWarning($"[DoorSync] BroadcastArenaActivate id=0 for '{arena.name}'");
                return;
            }
            if (!_activatedArenas.Add(id)) return;
            Vector3 activatorPos = MonoSingleton<NewMovement>.Instance != null
                ? MonoSingleton<NewMovement>.Instance.transform.position
                : arena.transform.position;

            _session.Broadcast(PacketType.ArenaActivate, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteULong(id);
                w.WriteVector3(activatorPos);
            });
        }

        public void BroadcastWaveAdvance(ActivateNextWave anw, int deadEnemies)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || anw == null) return;
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene) return;
            ulong id = _registry.GetId(anw);
            if (id == 0UL) return;
            _session.SendToAllClients(PacketType.WaveAdvance, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteULong(id);
                w.WriteInt(deadEnemies);
            });
        }

        public void BroadcastWaveHpActivated(ActivateNextWaveHP hpWave)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || hpWave == null) return;
            ulong id = _registry.GetId(hpWave);
            if (id == 0UL) return;
            _session.SendToAllClients(PacketType.ActivateNextWaveHpEvent, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteULong(id);
            });
        }

        private static bool IsRuntimeSpawnedEntity(Transform t)
        {
            if (t == null) return true;
            if (t.GetComponentInParent<EnemyIdentifier>() != null) return true;
            if (t.GetComponentInParent<Sandbox.SandboxProp>() != null) return true;
            return false;
        }

        public void BroadcastObjectActivator(ObjectActivator oa, byte op)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || oa == null) return;
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene) return;
            if (StablePathId.IsInCheckpointTemplate(oa.transform)) return;
            if (!_registry.TryGetRegisteredId(oa, out ulong id))
            {
                if (IsRuntimeSpawnedEntity(oa.transform)) return;
                id = _registry.GetId(oa);
            }
            if (id == 0UL) return;
            if (op == 0 && oa.oneTime && !_activatedObjectActivators.Add(id)) return;
            if (op == 0) _activatedObjectActivators.Add(id);
            else if (op == 1) _activatedObjectActivators.Remove(id);
            _session.Broadcast(PacketType.ObjectActivatorEvent, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteULong(id);
                w.WriteByte(op);
            });
        }

        public void SendStateSnapshotToPeer(byte peerId)
        {
            foreach (ulong id in _openedDoors)
            {
                _session.SendPacket(peerId, PacketType.DoorState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteULong(id);
                    w.WriteByte((byte)DoorOp.Open);
                    w.WriteBool(true);
                });
            }
            foreach (ulong id in _lockedDoors)
            {
                _session.SendPacket(peerId, PacketType.DoorState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteULong(id);
                    w.WriteByte((byte)DoorOp.Lock);
                    w.WriteBool(false);
                });
            }
            foreach (ulong id in _activatedArenas)
            {
                _session.SendPacket(peerId, PacketType.ArenaActivate, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteULong(id);
                    w.WriteVector3(Vector3.zero);
                });
            }
            foreach (ulong id in _activatedObjectActivators)
            {
                _session.SendPacket(peerId, PacketType.ObjectActivatorEvent, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteULong(id);
                    w.WriteByte(0);
                });
            }
        }

        private static bool IsNonLevelScene()
        {
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene)
                return true;
            return SessionManager.IsActiveSceneLoadingOrNonLevel();
        }

        private void OnDoorStateReceived(byte fromPeer, NetReader r)
        {
            ulong id = r.ReadULong();
            DoorOp op = (DoorOp)r.ReadByte();
            bool flag = r.ReadBool();
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.DoorState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteULong(id);
                    w.WriteByte((byte)op);
                    w.WriteBool(flag);
                }, fromPeer);
            }
            DoorEventsReceived++;

            if (op == DoorOp.Open) _openedDoors.Add(id);
            else if (op == DoorOp.Close) _openedDoors.Remove(id);
            else if (op == DoorOp.Lock) _lockedDoors.Add(id);
            else if (op == DoorOp.Unlock) _lockedDoors.Remove(id);

            if (IsNonLevelScene()) return;
            Door door = _registry.Resolve(_registry.Doors, id);
            if (door == null) return;
            using (SyncScope.EnterRemote())
            using (PerfProfiler.EnterExternalGameCall())
            {
                switch (op)
                {
                    case DoorOp.Open:
                        if (!door.gameObject.activeInHierarchy) WakeTransformChain(door.transform);
                        door.Open(false, flag);
                        break;
                    case DoorOp.Close: door.Close(flag); break;
                    case DoorOp.Lock: door.Lock(); break;
                    case DoorOp.Unlock: door.Unlock(); break;
                    case DoorOp.LockOpen: door.LockOpen(); break;
                    case DoorOp.LockClose: door.LockClose(); break;
                }
            }
        }

        private void OnArenaActivateReceived(byte fromPeer, NetReader r)
        {
            ulong id = r.ReadULong();
            Vector3 activatorPos = r.ReadVector3();
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.ArenaActivate, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteULong(id);
                    w.WriteVector3(activatorPos);
                }, fromPeer);
            }
            ArenaEventsReceived++;
            _activatedArenas.Add(id);

            if (IsNonLevelScene()) return;
            ActivateArena arena = _registry.Resolve(_registry.Arenas, id);
            if (arena == null)
            {
                Plugin.Log?.LogWarning($"[DoorSync] ArenaActivate id={id} unresolved (arenas={_registry.Arenas.Count})");
            }
            else if (!arena.activated)
            {
                using (SyncScope.EnterRemote())
                using (PerfProfiler.EnterExternalGameCall())
                {
                    if (!StablePathId.IsInCheckpointTemplate(arena.transform))
                    {
                        WakeTransformChain(arena.transform);
                        if (arena.enemies != null)
                        {
                            for (int i = 0; i < arena.enemies.Length; i++)
                            {
                                GameObject e = arena.enemies[i];
                                if (e != null && e.transform.parent != null && !StablePathId.IsInCheckpointTemplate(e.transform))
                                {
                                    WakeTransformChain(e.transform.parent);
                                }
                            }
                        }
                    }
                    arena.Activate();
                }
            }

            // Lockout guard: pull teammate in only for a live locking arena with valid activator position
            if (activatorPos.sqrMagnitude > 0.01f && arena != null && arena.doors != null && arena.doors.Length > 0 &&
                MonoSingleton<NewMovement>.Instance != null && !MonoSingleton<NewMovement>.Instance.dead)
            {
                float dist = Vector3.Distance(MonoSingleton<NewMovement>.Instance.transform.position, activatorPos);
                if (dist > 25f)
                {
                    _pendingLockoutPos = activatorPos + Vector3.up * 0.5f;
                    _pendingLockoutTpTime = Time.realtimeSinceStartup + 1.5f;
                    if (MonoSingleton<HudMessageReceiver>.Instance != null)
                    {
                        MonoSingleton<HudMessageReceiver>.Instance.SendHudMessage("ARENA LOCKED - PULLING IN 1.5s", "", "", 0, silent: true);
                    }
                }
            }
        }

        private void OnWaveAdvanceReceived(byte fromPeer, NetReader r)
        {
            if (_session.IsHost) return;
            if (IsNonLevelScene()) return;
            ulong id = r.ReadULong();
            int deadCount = r.ReadInt();
            ActivateNextWave anw = _registry.Resolve(_registry.Waves, id);
            if (anw == null) return;
            using (SyncScope.EnterRemote())
            using (PerfProfiler.EnterExternalGameCall())
            {
                if (!StablePathId.IsInCheckpointTemplate(anw.transform))
                    WakeTransformChain(anw.transform);
                IsApplyingRemoteWaveAdvance = true;
                try
                {
                    int steps = 0;
                    while (anw.deadEnemies < deadCount && !anw.activated && steps++ < 64)
                    {
                        anw.AddDeadEnemy();
                    }
                    if (deadCount > anw.deadEnemies)
                        anw.deadEnemies = deadCount;
                }
                finally
                {
                    IsApplyingRemoteWaveAdvance = false;
                }
            }
        }

        private static readonly AccessTools.FieldRef<ActivateNextWaveHP, bool> WaveHpActivatedRef = AccessTools.FieldRefAccess<ActivateNextWaveHP, bool>("activated");

        private void OnWaveHpReceived(byte fromPeer, NetReader r)
        {
            if (_session.IsHost) return;
            ulong id = r.ReadULong();
            ActivateNextWaveHP hpWave = _registry.Resolve(_registry.WaveHps, id);
            if (hpWave == null || WaveHpActivatedRef(hpWave)) return;
            using (SyncScope.EnterRemote())
            using (PerfProfiler.EnterExternalGameCall())
            {
                if (!StablePathId.IsInCheckpointTemplate(hpWave.transform))
                    WakeTransformChain(hpWave.transform);
                // Clearing target triggers vanilla ActivateNextWaveHP.Update() progression cleanly
                hpWave.target = null;
                hpWave.enabled = true;
            }
        }

        private void OnObjectActivatorReceived(byte fromPeer, NetReader r)
        {
            ulong id = r.ReadULong();
            byte op = r.ReadByte();
            if (_session.IsHost)
            {
                if (op == 0) _activatedObjectActivators.Add(id);
                else if (op == 1) _activatedObjectActivators.Remove(id);
                _session.SendToAllClients(PacketType.ObjectActivatorEvent, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteULong(id);
                    w.WriteByte(op);
                }, fromPeer);
            }
            ActivatorEventsReceived++;
            if (IsNonLevelScene()) return;
            ObjectActivator oa = _registry.Resolve(_registry.Activators, id);
            if (oa == null) return;
            if (op == 0 && oa.activated && oa.oneTime) return;
            using (SyncScope.EnterRemote())
            using (PerfProfiler.EnterExternalGameCall())
            {
                try
                {
                    if (op == 0)
                    {
                        if (!StablePathId.IsInCheckpointTemplate(oa.transform))
                        {
                            WakeTransformChain(oa.transform);
                        }
                        oa.Activate(true);
                    }
                    else if (op == 1)
                    {
                        oa.Deactivate();
                    }
                    else
                    {
                        oa.Switch();
                    }
                }
            catch (System.Exception ex)
            {
                Plugin.Log?.LogWarning($"[DoorSync] ObjectActivator '{oa.name}' op={op} threw safely caught error: {ex.Message}");
            }
        }
    }

        private void GatherAlivePlayerPositions(string myScene)
        {
            _playerPosBuf.Clear();
            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm != null && !nm.dead && nm.gameObject.activeInHierarchy)
            {
                _playerPosBuf.Add(nm.transform.position);
            }
            else
            {
                PlatformerMovement pm = MonoSingleton<PlatformerMovement>.Instance;
                if (pm != null && !pm.dead && pm.gameObject.activeInHierarchy)
                    _playerPosBuf.Add(pm.transform.position);
            }
            if (MpRuntime.Instance?.Players != null)
            {
                foreach (var kv in MpRuntime.Instance.Players.Avatars)
                {
                    var av = kv.Value;
                    if (av == null || av.IsDead || !av.gameObject.activeInHierarchy) continue;
                    if (!string.IsNullOrEmpty(av.SceneName) && av.SceneName != myScene) continue;
                    _playerPosBuf.Add(av.transform.position);
                }
            }
        }

        private bool AnySameScenePlayerDead(string myScene)
        {
            if (MonoSingleton<NewMovement>.Instance != null && MonoSingleton<NewMovement>.Instance.dead) return true;
            if (MpRuntime.Instance?.Players != null)
            {
                foreach (var kv in MpRuntime.Instance.Players.Avatars)
                {
                    var av = kv.Value;
                    if (av != null && av.IsDead && (string.IsNullOrEmpty(av.SceneName) || av.SceneName == myScene))
                        return true;
                }
            }
            return false;
        }

        private RoomBoundsCache GetOrBuildRoomBounds(GameObject room, bool forceRoom)
        {
            int id = room.GetInstanceID();
            if (_roomBoundsCache.TryGetValue(id, out RoomBoundsCache cached))
                return cached;

            bool hasGoreZone = room.GetComponent<GoreZone>() != null;
            bool disqualified = !forceRoom && !hasGoreZone && (
                room.transform.childCount < 3 ||
                room.GetComponent<Collider>() != null ||
                room.GetComponent<Door>() != null ||
                room.GetComponent<EnemyIdentifier>() != null ||
                room.GetComponent<ObjectActivator>() != null ||
                room.GetComponent<ActivateArena>() != null ||
                room.GetComponent<HurtZone>() != null);

            if (disqualified)
            {
                RoomBoundsCache neg = default;
                _roomBoundsCache[id] = neg;
                return neg;
            }

            _colScratch.Clear();
            room.GetComponentsInChildren<Collider>(false, _colScratch);
            int envMask = LayerMaskDefaults.Get(LMD.Environment);
            Bounds b = default;
            int envCols = 0;
            for (int i = 0; i < _colScratch.Count; i++)
            {
                Collider col = _colScratch[i];
                if (col == null || !col.enabled || col.isTrigger) continue;
                int bit = 1 << col.gameObject.layer;
                if ((envMask & bit) == 0) continue;
                if (envCols == 0) b = col.bounds;
                else b.Encapsulate(col.bounds);
                envCols++;
            }

            // Fallback for Door.deactivatedRooms that use non-default floor layers
            if (envCols == 0 && forceRoom)
            {
                for (int i = 0; i < _colScratch.Count; i++)
                {
                    Collider col = _colScratch[i];
                    if (col == null || !col.enabled || col.isTrigger) continue;
                    int layer = col.gameObject.layer;
                    if (layer == 2 || layer == 10 || layer == 11 || layer == 12 || layer == 14 || layer == 15) continue;
                    if (envCols == 0) b = col.bounds;
                    else b.Encapsulate(col.bounds);
                    envCols++;
                }
            }
            _colScratch.Clear();

            Vector3 sz = b.size;
            bool valid = envCols > 0 && (sz.x > 0.1f || sz.y > 0.1f || sz.z > 0.1f);
            bool isLarge = sz.x >= 8f || sz.z >= 8f || sz.y >= 10f;
            RoomBoundsCache res = new RoomBoundsCache
            {
                Valid = valid,
                IsRoomCandidate = forceRoom || (valid && (hasGoreZone || (envCols >= 2 && isLarge))),
                IsGiant = valid && (sz.x > 55f || sz.z > 55f || sz.y > 45f),
                WorldBounds = b
            };
            _roomBoundsCache[id] = res;
            return res;
        }

        private static bool IsPointInExpandedBounds(Vector3 pos, in Bounds b, float marginXZ, float marginUp, float marginDown)
        {
            Vector3 min = b.min;
            Vector3 max = b.max;
            return pos.x >= min.x - marginXZ && pos.x <= max.x + marginXZ &&
                   pos.z >= min.z - marginXZ && pos.z <= max.z + marginXZ &&
                   pos.y >= min.y - marginDown && pos.y <= max.y + marginUp;
        }

        private bool IsPlayerInRoomPhysics(Vector3 pos, Transform roomTr, LayerMask envMask)
        {
            int hits = Physics.OverlapSphereNonAlloc(pos, 10.0f, _roomProbeCols, envMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits; i++)
            {
                Collider col = _roomProbeCols[i];
                _roomProbeCols[i] = null;
                if (col != null && col.transform.IsChildOf(roomTr))
                    return true;
            }
            if (Physics.Raycast(pos + Vector3.up * 0.5f, Vector3.down, out RaycastHit downHit, 75f, envMask, QueryTriggerInteraction.Ignore) &&
                downHit.collider != null && downHit.collider.transform.IsChildOf(roomTr))
            {
                return true;
            }
            return false;
        }

        private static bool DoesBoundsIntersectSegmentBox(in Bounds b, Vector3 a, Vector3 c, float margin)
        {
            float minX = (a.x < c.x ? a.x : c.x) - margin;
            float maxX = (a.x > c.x ? a.x : c.x) + margin;
            float minY = (a.y < c.y ? a.y : c.y) - margin;
            float maxY = (a.y > c.y ? a.y : c.y) + margin;
            float minZ = (a.z < c.z ? a.z : c.z) - margin;
            float maxZ = (a.z > c.z ? a.z : c.z) + margin;
            Vector3 bMin = b.min;
            Vector3 bMax = b.max;
            return bMax.x >= minX && bMin.x <= maxX &&
                   bMax.y >= minY && bMin.y <= maxY &&
                   bMax.z >= minZ && bMin.z <= maxZ;
        }

        private bool IsRoomOccupied(GameObject room, in RoomBoundsCache info, CheckPoint curCp, bool anyDead, LayerMask envMask)
        {
            if (room == null || !room.activeInHierarchy) return false;
            // Keep active checkpoint room alive if someone is dead (about to respawn there)
            if (anyDead && curCp != null && (curCp.transform.IsChildOf(room.transform) || curCp.toActivate == room))
                return true;

            int count = _playerPosBuf.Count;
            if (count == 0) return false;

            if (!info.Valid)
            {
                for (int i = 0; i < count; i++)
                {
                    if (IsPlayerInRoomPhysics(_playerPosBuf[i], room.transform, envMask))
                        return true;
                }
                return false;
            }

            // 1. Direct occupancy: any player currently inside or mid-air above this room
            for (int i = 0; i < count; i++)
            {
                Vector3 p = _playerPosBuf[i];
                if (!IsPointInExpandedBounds(p, info.WorldBounds, 6.0f, 20.0f, 10.0f))
                    continue;
                // Compact rooms: O(1) AABB hit is exact (zero physics calls, 100% mid-air/jump safe!)
                if (!info.IsGiant)
                    return true;
                // Giant rooms: keep alive if physics confirms OR if players are split across rooms
                if (IsPlayerInRoomPhysics(p, room.transform, envMask))
                    return true;
            }

            // 2. Corridor / middle-room protection (e.g. Level P-1 spinal staircase when fast player reaches Flesh Prison
            //    while trailing player is still in FirstRoom): if any two players are separated (>15m) and this room's
            //    bounds lie between them, keep the connecting room active until the trailing player passes through!
            if (count >= 2)
            {
                for (int i = 0; i < count; i++)
                {
                    Vector3 pi = _playerPosBuf[i];
                    for (int j = i + 1; j < count; j++)
                    {
                        Vector3 pj = _playerPosBuf[j];
                        if ((pi - pj).sqrMagnitude <= 225f) continue; // <= 15m apart: already together
                        if (DoesBoundsIntersectSegmentBox(info.WorldBounds, pi, pj, 10.0f))
                            return true;
                    }
                }
            }
            return false;
        }

        public bool HandleDoorOptimizeCoop(Door door)
        {
            if (!_session.IsConnected || door == null || door.deactivatedRooms == null || door.deactivatedRooms.Length == 0)
                return false;
            if (MpRuntime.Instance == null || MpRuntime.Instance.Players.Avatars.Count == 0)
                return false;

            string myScene = SessionManager.GetSafeSceneName();
            CheckPoint curCp = MonoSingleton<StatsManager>.Instance != null ? MonoSingleton<StatsManager>.Instance.currentCheckPoint : null;
            bool anyDead = AnySameScenePlayerDead(myScene);
            LayerMask envMask = LayerMaskDefaults.Get(LMD.Environment);
            GatherAlivePlayerPositions(myScene);

            for (int i = 0; i < door.deactivatedRooms.Length; i++)
            {
                GameObject room = door.deactivatedRooms[i];
                if (room == null) continue;
                RoomBoundsCache info = GetOrBuildRoomBounds(room, forceRoom: true);
                if (IsRoomOccupied(room, info, curCp, anyDead, envMask))
                {
                    if (!_deferredDeactivateRooms.ContainsKey(room))
                        DeferredRoomsProtectedCount++;
                    _deferredDeactivateRooms[room] = 0;
                }
                else
                {
                    _deferredDeactivateRooms.Remove(room);
                    room.SetActive(false);
                }
            }
            return true;
        }

        public bool HandleUltrakillEventInvokeCoop(UltrakillEvent ev)
        {
            if (!_session.IsConnected || ev == null) return false;
            if (MpRuntime.Instance == null || MpRuntime.Instance.Players.Avatars.Count == 0)
                return false;

            // If this event re-activates any deferred room, cancel its pending deactivation immediately
            if (ev.toActivateObjects != null && _deferredDeactivateRooms.Count > 0)
            {
                for (int i = 0; i < ev.toActivateObjects.Length; i++)
                {
                    GameObject act = ev.toActivateObjects[i];
                    if (act != null) _deferredDeactivateRooms.Remove(act);
                }
            }

            GameObject[] toDeact = ev.toDisActivateObjects;
            if (toDeact == null || toDeact.Length == 0) return false;

            // Fast pre-check: does toDisActivateObjects contain ANY active room candidate?
            bool anyCandidate = false;
            for (int i = 0; i < toDeact.Length; i++)
            {
                GameObject go = toDeact[i];
                if (go == null || !go.activeInHierarchy) continue;
                RoomBoundsCache info = GetOrBuildRoomBounds(go, forceRoom: false);
                if (info.IsRoomCandidate)
                {
                    anyCandidate = true;
                    break;
                }
            }
            if (!anyCandidate) return false;

            string myScene = SessionManager.GetSafeSceneName();
            CheckPoint curCp = MonoSingleton<StatsManager>.Instance != null ? MonoSingleton<StatsManager>.Instance.currentCheckPoint : null;
            bool anyDead = AnySameScenePlayerDead(myScene);
            LayerMask envMask = LayerMaskDefaults.Get(LMD.Environment);
            GatherAlivePlayerPositions(myScene);

            bool deferredAny = false;
            for (int i = 0; i < toDeact.Length; i++)
            {
                GameObject go = toDeact[i];
                if (go == null || !go.activeInHierarchy) continue;
                RoomBoundsCache info = GetOrBuildRoomBounds(go, forceRoom: false);
                if (info.IsRoomCandidate && IsRoomOccupied(go, info, curCp, anyDead, envMask))
                {
                    if (!_deferredDeactivateRooms.ContainsKey(go))
                        DeferredRoomsProtectedCount++;
                    _deferredDeactivateRooms[go] = 0;
                    deferredAny = true;
                }
            }
            if (!deferredAny) return false;

            // Execute remaining UltrakillEvent actions identically to vanilla, skipping only the occupied rooms!
            for (int i = 0; i < toDeact.Length; i++)
            {
                GameObject go = toDeact[i];
                if (go != null && !_deferredDeactivateRooms.ContainsKey(go))
                {
                    go.SetActive(false);
                }
            }
            if (ev.toActivateObjects != null)
            {
                for (int i = 0; i < ev.toActivateObjects.Length; i++)
                {
                    GameObject act = ev.toActivateObjects[i];
                    if (act != null) act.SetActive(true);
                }
            }
            ev.onActivate?.Invoke();
            return true;
        }

        private void ProcessDeferredRoomDeactivations()
        {
            if (!_session.IsConnected)
            {
                _deferredDeactivateRooms.Clear();
                return;
            }
            string myScene = SessionManager.GetSafeSceneName();
            CheckPoint curCp = MonoSingleton<StatsManager>.Instance != null ? MonoSingleton<StatsManager>.Instance.currentCheckPoint : null;
            bool anyDead = AnySameScenePlayerDead(myScene);
            LayerMask envMask = LayerMaskDefaults.Get(LMD.Environment);
            GatherAlivePlayerPositions(myScene);

            _tmpDeferredCheck.Clear();
            foreach (var kv in _deferredDeactivateRooms)
            {
                _tmpDeferredCheck.Add(kv.Key);
            }
            for (int i = 0; i < _tmpDeferredCheck.Count; i++)
            {
                GameObject room = _tmpDeferredCheck[i];
                if (room == null || !room.activeSelf)
                {
                    _deferredDeactivateRooms.Remove(room);
                    continue;
                }
                RoomBoundsCache info = GetOrBuildRoomBounds(room, forceRoom: true);
                if (IsRoomOccupied(room, info, curCp, anyDead, envMask))
                {
                    _deferredDeactivateRooms[room] = 0;
                }
                else
                {
                    int strikes = _deferredDeactivateRooms[room] + 1;
                    if (strikes >= 2)
                    {
                        _deferredDeactivateRooms.Remove(room);
                        room.SetActive(false);
                        DeferredRoomsUnloadedCount++;
                    }
                    else
                    {
                        _deferredDeactivateRooms[room] = strikes;
                    }
                }
            }
        }

        public static void WakeTransformChain(Transform t)
        {
            if (t == null) return;
            var chain = new List<GameObject>(8);
            Transform cur = t;
            while (cur != null)
            {
                if (!cur.gameObject.activeSelf) chain.Add(cur.gameObject);
                cur = cur.parent;
            }
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                chain[i].SetActive(true);
            }
        }
    }

    [HarmonyPatch(typeof(Door), nameof(Door.Open))]
    internal static class Patch_Door_Open
    {
        private static void Postfix(Door __instance, bool skull)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Doors.CancelDeferredDeactivation(__instance);
            if (SyncScope.IsApplyingRemote) return;
            MpRuntime.Instance.Doors.BroadcastDoorOp(__instance, DoorOp.Open, skull);
        }
    }

    [HarmonyPatch(typeof(Door), nameof(Door.Close))]
    internal static class Patch_Door_Close
    {
        private static void Postfix(Door __instance, bool force)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Doors.BroadcastDoorOp(__instance, DoorOp.Close, force);
        }
    }

    [HarmonyPatch(typeof(Door), nameof(Door.Lock))]
    internal static class Patch_Door_Lock
    {
        private static void Postfix(Door __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Doors.BroadcastDoorOp(__instance, DoorOp.Lock, false);
        }
    }

    [HarmonyPatch(typeof(Door), nameof(Door.Unlock))]
    internal static class Patch_Door_Unlock
    {
        private static void Postfix(Door __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Doors.BroadcastDoorOp(__instance, DoorOp.Unlock, false);
        }
    }

    [HarmonyPatch(typeof(Door), nameof(Door.Optimize))]
    internal static class Patch_Door_Optimize
    {
        private static bool Prefix(Door __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return true;
            // Smart zero-alloc cached-bounds + deferred deactivation while any teammate is inside or jumping above the room.
            if (MpRuntime.Instance.Doors.HandleDoorOptimizeCoop(__instance))
                return false;
            return true;
        }
    }

    [HarmonyPatch(typeof(UltrakillEvent), nameof(UltrakillEvent.Invoke))]
    internal static class Patch_UltrakillEvent_Invoke
    {
        private static bool Prefix(UltrakillEvent __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return true;
            if (MpRuntime.Instance.Doors.HandleUltrakillEventInvokeCoop(__instance))
                return false;
            return true;
        }
    }

    [HarmonyPatch(typeof(ActivateArena), nameof(ActivateArena.Activate))]
    internal static class Patch_ActivateArena_Activate
    {
        private static void Postfix(ActivateArena __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Doors.BroadcastArenaActivate(__instance);
        }
    }

    [HarmonyPatch(typeof(ActivateNextWave), nameof(ActivateNextWave.AddDeadEnemy))]
    internal static class Patch_ActivateNextWave_AddDeadEnemy
    {
        private static bool Prefix()
        {
            // Host is the single source of truth for arena wave dead-enemy counts.
            // Without this guard, out-of-order WaveAdvance + EnemyDeath packets double-count a kill on Client
            // and prematurely unlock arena doors while 1+ enemies are still alive.
            if (MpRuntime.Instance != null && MpRuntime.Instance.Session.IsClient && !DoorAndArenaSync.IsApplyingRemoteWaveAdvance)
                return false;
            return true;
        }

        private static void Postfix(ActivateNextWave __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost) return;
            MpRuntime.Instance.Doors.BroadcastWaveAdvance(__instance, __instance.deadEnemies);
        }
    }

    [HarmonyPatch(typeof(ActivateNextWave), "FixedUpdate")]
    internal static class Patch_ActivateNextWave_FixedUpdate
    {
        private static void Prefix(ActivateNextWave __instance, out bool __state)
        {
            __state = __instance != null && __instance.activated;
        }

        private static void Postfix(ActivateNextWave __instance, bool __state)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost) return;
            if (__instance != null && !__state && __instance.activated)
            {
                MpRuntime.Instance.Doors.BroadcastWaveAdvance(__instance, __instance.enemyCount);
            }
        }
    }

    [HarmonyPatch(typeof(ActivateNextWaveHP), "Update")]
    internal static class Patch_ActivateNextWaveHP_Update
    {
        private static readonly AccessTools.FieldRef<ActivateNextWaveHP, bool> ActivatedRef = AccessTools.FieldRefAccess<ActivateNextWaveHP, bool>("activated");

        private static void Prefix(ActivateNextWaveHP __instance, out bool __state)
        {
            __state = __instance != null && ActivatedRef(__instance);
        }

        private static void Postfix(ActivateNextWaveHP __instance, bool __state)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost) return;
            if (__instance != null && !__state && ActivatedRef(__instance))
            {
                MpRuntime.Instance.Doors.BroadcastWaveHpActivated(__instance);
            }
        }
    }

    [HarmonyPatch(typeof(ObjectActivator), nameof(ObjectActivator.Activate), new System.Type[] { typeof(bool) })]
    internal static class Patch_ObjectActivator_Activate
    {
        private static void Prefix(ObjectActivator __instance, out bool __state)
        {
            __state = __instance != null && __instance.activated;
        }

        private static void Postfix(ObjectActivator __instance, bool __state)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            if (__instance == null || __state || !__instance.activated) return;
            MpRuntime.Instance.Doors.BroadcastObjectActivator(__instance, 0);
        }
    }

    [HarmonyPatch(typeof(ObjectActivator), nameof(ObjectActivator.Deactivate))]
    internal static class Patch_ObjectActivator_Deactivate
    {
        private static void Postfix(ObjectActivator __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Doors.BroadcastObjectActivator(__instance, 1);
        }
    }

    // Level 8-4 / Fraud teleport safety: prevent remote ObjectActivator-triggered relative/offset teleports
    // from flinging a distant teammate out of bounds into the void, and ignore remote OOB teleports.
    [HarmonyPatch(typeof(TeleportPlayer), "PerformTheTeleport", new System.Type[] { typeof(Transform) })]
    internal static class Patch_TeleportPlayer_PerformTheTeleport
    {
        private static bool Prefix(TeleportPlayer __instance, Transform target)
        {
            if (!SyncScope.IsApplyingRemote || __instance == null || target == null) return true;
            if (__instance.OOBTeleport) return false;
            if (!__instance.affectPosition) return true;

            bool usesRelativeToPlayer = (!__instance.notRelative && !__instance.relativeToCollider) ||
                                        (__instance.notRelative && __instance.includeOffsetFromCollider);
            if (!usesRelativeToPlayer) return true;

            float distFromTrigger = Vector3.Distance(target.position, __instance.transform.position);
            if (distFromTrigger <= 12f) return true;

            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm != null && nm.dead) return false;
            if (nm != null && nm.ridingRocket != null)
            {
                try { nm.ridingRocket.PlayerRideEnd(); } catch { }
            }

            Vector3 safeDest = __instance.notRelative
                ? __instance.objectivePosition
                : __instance.transform.position + __instance.relativePosition;

            target.position = safeDest;
            if (nm != null)
            {
                nm.StopMovement();
                if (nm.rb != null) nm.rb.velocity = Vector3.zero;
                if (__instance.cancelGroundSlam && nm.gc != null) nm.gc.heavyFall = false;
            }
            if (__instance.teleportEffect != null)
            {
                UnityEngine.Object.Instantiate(__instance.teleportEffect, safeDest, Quaternion.identity);
            }
            try { __instance.onTeleportPlayer?.Invoke(); } catch { }
            return false;
        }
    }
}
