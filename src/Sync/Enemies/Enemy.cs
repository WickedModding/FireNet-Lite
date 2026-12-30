using System;
using System.Collections.Generic;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;
using UnityEngine.AI;

namespace UltrakillFullMP.Sync.Enemies
{
    public sealed class EnemyNetState
    {
        public uint NetId;
        public EnemyIdentifier Eid;
        public Enemy BaseEnemy;
        public IEnrage Enrageable;
        public NavMeshAgent Agent;
        public Rigidbody Rb;
        public Animator Anim;
        public bool IsDynamic;
        public bool IsBoss;
        public float LastHp;
        public bool DeadSent;
        public byte LastAttackerPeerId;
        public Vector3 LastSentPos;
        public Quaternion LastSentRot = Quaternion.identity;
        public float LastSentTime;
        public float LastSentHp = -1f;
        public ushort LastSentFlags;
        public byte LastSentTarget = 255;
        public int LastSentAnimHash;
        public Vector3 TargetPos;
        public Quaternion TargetRot = Quaternion.identity;
        public Vector3 TargetVel;
        public bool HasTargetPose;
        public byte TargetPlayerId = 255;
        public ushort LastFlags;
        public int TargetAnimHash;
        public float TargetAnimTime;
        public float LastAnimCrossFadeTime;
        public float LastSeenSnapshotTime;
        public uint LastSnapshotTick;
        public float LastDamageLocalTime;
        public float LastHostHitConfirmTime;
        public float LastWakeSentTime;
        public int UnseenWakeAttempts;
        public float LastAgentWarpTime;
        public float LastTargetEvalTime;
        public int SpawnWave;
        public bool PendingCgGridSettle;
        public bool OriginalKinematic;
    }

    internal struct ActiveClientPull
    {
        public uint EnemyNetId;
        public Vector3 PullTargetPos;
        public Vector3 CaughtDir;
        public float LastUpdateTime;
        public byte Phase;
    }

    internal struct PendingDamageRequest
    {
        public byte FromPeer;
        public uint NetId;
        public EnemyType EnemyType;
        public Vector3 ClientEnemyPos;
        public string PartPath;
        public Vector3 LocalOffset;
        public Vector3 Force;
        public float Dmg;
        public float Crit;
        public string Hitter;
        public bool TryExplode;
        public bool IgnoreMult;
        public bool FromExplosion;
        public bool InstaKill;
        public bool Splatter;
        public float QueuedAt;
    }

    internal struct PendingRemoteDeath
    {
        public uint NetId;
        public bool Exploded;
        public Vector3 Force;
        public byte KillerPeerId;
        public float QueuedAt;
    }

    public sealed partial class EnemySyncManager
    {
        public const ushort FlagDead = 1 << 0;
        public const ushort FlagExploded = 1 << 1;
        public const ushort FlagSandified = 1 << 2;
        public const ushort FlagBlessed = 1 << 3;
        public const ushort FlagPuppet = 1 << 4;
        public const ushort FlagEnraged = 1 << 5;
        public const ushort FlagBurning = 1 << 6;
        public const ushort FlagParryable = 1 << 7;
        public const ushort FlagSpeedBuff = 1 << 8;
        public const ushort FlagHealthBuff = 1 << 9;
        public const ushort FlagDamageBuff = 1 << 10;
        public const ushort FlagDontDie = 1 << 11;

        public readonly Dictionary<uint, EnemyNetState> ByNetId = new Dictionary<uint, EnemyNetState>();
        public readonly Dictionary<EnemyIdentifier, EnemyNetState> ByEid = new Dictionary<EnemyIdentifier, EnemyNetState>();
        private readonly HashSet<uint> _deadNetIds = new HashSet<uint>();
        private readonly Dictionary<uint, bool> _pendingDeadNetIds = new Dictionary<uint, bool>();
        private readonly HashSet<EnemyType> _deadUniqueBossTypes = new HashSet<EnemyType>();
        private readonly HashSet<uint> _missingResolveQueue = new HashSet<uint>();
        private readonly Dictionary<uint, float> _missingFirstSeenAt = new Dictionary<uint, float>();
        private readonly Dictionary<uint, float> _missingLastReqAt = new Dictionary<uint, float>();
        private readonly List<uint> _missingResolvedTmp = new List<uint>(32);
        private readonly Dictionary<EnemyType, GameObject> _scenePrefabFallbacks = new Dictionary<EnemyType, GameObject>();

        private readonly SessionManager _session;
        private uint _nextDynamicId = 0x80000001u;
        private uint _snapshotTick;
        private float _nextSnapshotTime;
        private float _nextMissingResolveTime;
        private float _nextWakeScanTime;
        private float _nextClientWakeCheckTime;
        private float _lastMissingFullScanTime = -100f;
        private int _lastMissingScanSignature;
        private float _sceneEnteredAt;
        private float _lastHostWakeRescanAt = -100f;
        private readonly List<Vector3> _playerPosBuf = new List<Vector3>(8);
        private float _lastTeammateHitBloodTime = -10f;
        private float _lastTeammateKillBloodTime = -10f;
        private int _damageRequestsFrame = -1;
        private int _damageRequestsThisFrame;
        private int _deathsAppliedFrame = -1;
        private int _deathsAppliedThisFrame;
        private static int _clientBloodFrame = -1;
        private static int _clientBloodThisFrame;
        private int _totalConfirmedDamageEvents;
        private int _totalDeathEventsReceived;
        private int _totalSpawnEventsReceived;

        public int SyncedEnemyCount => ByNetId.Count;
        public int ConfirmedDamageEvents => _totalConfirmedDamageEvents;
        public int DeathEventsReceived => _totalDeathEventsReceived;
        public int SpawnEventsReceived => _totalSpawnEventsReceived;
        public int TeammateBloodBurstsSpawned { get; private set; }
        public static bool SuppressRemoteBlood;
        internal static Nail ActiveClientNail;
        internal static readonly AccessTools.FieldRef<Nail, bool> F_NailLaunched = AccessTools.FieldRefAccess<Nail, bool>("launched");

        private readonly List<EnemyNetState> _batchList = new List<EnemyNetState>(64);
        private readonly List<EnemyNetState> _activeClientStates = new List<EnemyNetState>(64);
        private readonly HashSet<uint> _activeClientIds = new HashSet<uint>();
        private readonly HashSet<uint> _seenThisTick = new HashSet<uint>();
        private readonly List<uint> _cleanupList = new List<uint>(32);
        private readonly Dictionary<byte, ActiveClientPull> _activeClientPulls = new Dictionary<byte, ActiveClientPull>();
        private readonly List<byte> _expiredPullKeys = new List<byte>(8);
        private readonly HashSet<uint> _tempAliveCgIds = new HashSet<uint>();
        private readonly List<PendingDamageRequest> _pendingDamageQueue = new List<PendingDamageRequest>(16);
        private readonly List<PendingRemoteDeath> _pendingRemoteDeaths = new List<PendingRemoteDeath>(16);

        private struct ClientHitStyleInfo
        {
            public string Hitter;
            public string EnemyType;
            public string HitLimb;
            public GameObject SourceWeapon;
            public float HitAt;
            public int NailMagnetCount;
            public bool NailLaunched;
            public bool NailSawblade;
        }

        private readonly Dictionary<uint, ClientHitStyleInfo> _clientLastHits = new Dictionary<uint, ClientHitStyleInfo>();

        private static readonly AccessTools.FieldRef<EndlessGrid, int> CgIncompleteBlocksRef = AccessTools.FieldRefAccess<EndlessGrid, int>("incompleteBlocks");
        private static readonly AccessTools.FieldRef<EndlessGrid, int> CgIncompletePrefabsRef = AccessTools.FieldRefAccess<EndlessGrid, int>("incompletePrefabs");
        private static readonly AccessTools.FieldRef<EndlessGrid, List<GameObject>> CgSpawnedEnemiesRef = AccessTools.FieldRefAccess<EndlessGrid, List<GameObject>>("spawnedEnemies");
        private static readonly AccessTools.FieldRef<Idol, bool> IdolDeadRef = AccessTools.FieldRefAccess<Idol, bool>("dead");
        private static readonly AccessTools.FieldRef<Deathcatcher, bool> DeathcatcherDeadRef = AccessTools.FieldRefAccess<Deathcatcher, bool>("dead");
        private static readonly AccessTools.FieldRef<Enemy, EnemyIdentifier> EnemyEidRef = AccessTools.FieldRefAccess<Enemy, EnemyIdentifier>("eid");
        private static readonly AccessTools.FieldRef<Drone, EnemyIdentifier> DroneEidRef = AccessTools.FieldRefAccess<Drone, EnemyIdentifier>("eid");
        private static readonly AccessTools.FieldRef<Drone, Rigidbody> DroneRbRef = AccessTools.FieldRefAccess<Drone, Rigidbody>("rb");
        private static readonly System.Reflection.MethodInfo EnemyAwakeMethod = AccessTools.Method(typeof(Enemy), "Awake");
        private static readonly System.Reflection.MethodInfo DroneAwakeMethod = AccessTools.Method(typeof(Drone), "Awake");
        private readonly HashSet<int> _loggedUnreadyEnemies = new HashSet<int>();

        public uint LocalWhiplashPullNetId;
        public int HostWhiplashPullsApplied { get; private set; }

        public int DynamicEnemyObjectCount
        {
            get
            {
                int count = 0;
                foreach (var kv in ByNetId)
                {
                    if (kv.Value != null && kv.Value.IsDynamic && kv.Value.Eid != null)
                        count++;
                }
                return count;
            }
        }

        public bool TryGetNetId(EnemyIdentifier eid, out uint netId)
        {
            if (eid != null && ByEid.TryGetValue(eid, out EnemyNetState st) && st != null && st.NetId != 0u)
            {
                netId = st.NetId;
                return true;
            }
            netId = 0u;
            return false;
        }

        public void CollectAliveDynamicIds(List<uint> outList)
        {
            outList.Clear();
            foreach (var kv in ByNetId)
            {
                EnemyNetState st = kv.Value;
                if (st != null && st.IsDynamic && st.Eid != null && !st.Eid.dead)
                {
                    outList.Add(st.NetId);
                }
            }
        }

        private static bool IsUniqueBossType(EnemyType t)
        {
            return t == EnemyType.FleshPrison || t == EnemyType.FleshPanopticon ||
                   t == EnemyType.MinosPrime || t == EnemyType.SisyphusPrime ||
                   t == EnemyType.Gabriel || t == EnemyType.GabrielSecond ||
                   t == EnemyType.V2 || t == EnemyType.V2Second ||
                   t == EnemyType.Geryon || t == EnemyType.Leviathan;
        }

        public EnemySyncManager(SessionManager session)
        {
            _session = session;
            _session.RegisterHandler(PacketType.EnemyBatchSnapshot, OnEnemyBatchReceived);
            _session.RegisterHandler(PacketType.EnemySpawn, OnEnemySpawnReceived);
            _session.RegisterHandler(PacketType.EnemyDamageRequest, OnEnemyDamageRequestReceived);
            _session.RegisterHandler(PacketType.EnemyDamageConfirm, OnEnemyDamageConfirmReceived);
            _session.RegisterHandler(PacketType.EnemyDeath, OnEnemyDeathReceived);
            _session.RegisterHandler(PacketType.EnemyIdolLink, OnEnemyIdolLinkReceived);
            _session.RegisterHandler(PacketType.EnemyWake, OnEnemyWakeReceived);
            _session.RegisterHandler(PacketType.EnemyReconcile, OnEnemyReconcileReceived);
            _session.RegisterHandler(PacketType.WhiplashPullEnemy, OnWhiplashPullEnemyReceived);
        }

        public void OnSceneLoaded(bool scanScene = true)
        {
            ByNetId.Clear();
            ByEid.Clear();
            _deadNetIds.Clear();
            _pendingDeadNetIds.Clear();
            _deadUniqueBossTypes.Clear();
            _missingResolveQueue.Clear();
            _missingFirstSeenAt.Clear();
            _missingLastReqAt.Clear();
            _scenePrefabFallbacks.Clear();
            _nextDynamicId = 0x80000001u;
            _snapshotTick = 0;
            _totalConfirmedDamageEvents = 0;
            _totalDeathEventsReceived = 0;
            _totalSpawnEventsReceived = 0;
            _activeClientPulls.Clear();
            _activeClientStates.Clear();
            _activeClientIds.Clear();
            _pendingDamageQueue.Clear();
            _pendingRemoteDeaths.Clear();
            _clientLastHits.Clear();
            _loggedUnreadyEnemies.Clear();
            LocalWhiplashPullNetId = 0u;
            HostWhiplashPullsApplied = 0;
            if (scanScene)
            {
                ScanSceneEnemies();
            }
            _sceneEnteredAt = Time.realtimeSinceStartup;
            _nextMissingResolveTime = _sceneEnteredAt + 0.5f;
            _nextWakeScanTime = 0f;
            _nextClientWakeCheckTime = 0f;
            _lastMissingFullScanTime = -100f;
            _lastHostWakeRescanAt = -100f;
            _lastMissingScanSignature = 0;
            _lastTeammateHitBloodTime = -10f;
            _lastTeammateKillBloodTime = -10f;
        }

        public void OnCheckpointRoomsReset(List<GameObject> respawnedRooms = null)
        {
            _deadNetIds.Clear();
            _pendingDeadNetIds.Clear();
            _deadUniqueBossTypes.Clear();
            _missingResolveQueue.Clear();
            _missingFirstSeenAt.Clear();
            _missingLastReqAt.Clear();
            _pendingRemoteDeaths.Clear();
            if (respawnedRooms != null && respawnedRooms.Count > 0)
            {
                PruneInvalidEntries();
                for (int r = 0; r < respawnedRooms.Count; r++)
                {
                    GameObject room = respawnedRooms[r];
                    if (room == null || StablePathId.IsInCheckpointTemplate(room.transform)) continue;
                    EnemyIdentifier[] found = room.GetComponentsInChildren<EnemyIdentifier>(true);
                    for (int i = 0; i < found.Length; i++)
                    {
                        EnemyIdentifier eid = found[i];
                        if (eid == null || StablePathId.IsInCheckpointTemplate(eid.transform)) continue;
                        if (eid.transform.position.x > 8000f && !eid.gameObject.activeInHierarchy) continue;
                        RegisterOrGetEnemy(eid, 0u, false);
                    }
                }
            }
            else
            {
                PruneAndRescanSceneEnemies();
            }
        }

        public void PruneTemplateEnemies()
        {
            PruneInvalidEntries();
        }

        public void IndexRoomEnemies(List<GameObject> rooms)
        {
            PruneInvalidEntries();
            if (rooms == null || rooms.Count == 0) return;
            for (int r = 0; r < rooms.Count; r++)
            {
                GameObject room = rooms[r];
                if (room == null || StablePathId.IsInCheckpointTemplate(room.transform)) continue;
                EnemyIdentifier[] found = room.GetComponentsInChildren<EnemyIdentifier>(true);
                for (int i = 0; i < found.Length; i++)
                {
                    EnemyIdentifier eid = found[i];
                    if (eid == null || StablePathId.IsInCheckpointTemplate(eid.transform)) continue;
                    if (eid.transform.position.x > 8000f && !eid.gameObject.activeInHierarchy) continue;
                    RegisterOrGetEnemy(eid, 0u, false);
                }
            }
        }

        public void QueueMissingEnemyResolve(uint netId)
        {
            if (netId == 0u || _deadNetIds.Contains(netId)) return;
            _missingResolveQueue.Add(netId);
            if (!_missingFirstSeenAt.ContainsKey(netId))
                _missingFirstSeenAt[netId] = Time.realtimeSinceStartup;
        }

        public void ResetCountersForScenario()
        {
            _totalConfirmedDamageEvents = 0;
            _totalDeathEventsReceived = 0;
            _totalSpawnEventsReceived = 0;
        }

        public bool IsMarkedDead(uint netId) => _deadNetIds.Contains(netId);

        public void ClearDynamicEnemiesForNewWave(int keepWave = -1)
        {
            _cleanupList.Clear();
            foreach (var kv in ByNetId)
            {
                EnemyNetState st = kv.Value;
                if (kv.Key >= 0x80000000u && (keepWave < 0 || st == null || st.SpawnWave != keepWave))
                    _cleanupList.Add(kv.Key);
            }
            for (int i = 0; i < _cleanupList.Count; i++)
            {
                uint id = _cleanupList[i];
                if (ByNetId.TryGetValue(id, out EnemyNetState st))
                {
                    if (st != null && st.Eid != null)
                    {
                        ByEid.Remove(st.Eid);
                        UnityEngine.Object.Destroy(st.Eid.gameObject);
                    }
                    ByNetId.Remove(id);
                }
                _deadNetIds.Remove(id);
                _pendingDeadNetIds.Remove(id);
            }
            // Prune any lingering dead corpses or destroyed refs from EndlessGrid.spawnedEnemies
            EndlessGrid grid = MonoSingleton<EndlessGrid>.Instance;
            if (grid != null)
            {
                List<GameObject> cgList = CgSpawnedEnemiesRef(grid);
                if (cgList != null)
                {
                    for (int i = cgList.Count - 1; i >= 0; i--)
                    {
                        GameObject go = cgList[i];
                        if (go == null) { cgList.RemoveAt(i); continue; }
                        EnemyIdentifier eid = go.GetComponentInChildren<EnemyIdentifier>(true);
                        if (eid == null || eid.dead)
                        {
                            if (eid != null) ByEid.Remove(eid);
                            UnityEngine.Object.Destroy(go);
                            cgList.RemoveAt(i);
                        }
                        else if (keepWave >= 0 && ByEid.TryGetValue(eid, out EnemyNetState cst) && cst.SpawnWave > 0 && cst.SpawnWave != keepWave)
                        {
                            ByEid.Remove(eid);
                            ByNetId.Remove(cst.NetId);
                            UnityEngine.Object.Destroy(go);
                            cgList.RemoveAt(i);
                        }
                    }
                }
            }
        }

        public void ReconcileCyberGrindWaveEnemies(int wave, HashSet<uint> hostAliveIds)
        {
            if (!_session.IsClient) return;
            float now = Time.realtimeSinceStartup;
            _cleanupList.Clear();
            foreach (var kv in ByNetId)
            {
                EnemyNetState st = kv.Value;
                if (st == null || !st.IsDynamic) continue;
                if (st.Eid == null)
                {
                    _cleanupList.Add(kv.Key);
                    continue;
                }
                if (st.SpawnWave > 0 && st.SpawnWave < wave)
                {
                    _cleanupList.Add(kv.Key);
                    continue;
                }
                if (hostAliveIds != null && !hostAliveIds.Contains(st.NetId) && !st.Eid.dead && now - st.LastSeenSnapshotTime > 1.5f)
                {
                    ApplyRemoteDeath(st, false, Vector3.zero);
                }
            }
            for (int i = 0; i < _cleanupList.Count; i++)
            {
                uint id = _cleanupList[i];
                if (ByNetId.TryGetValue(id, out EnemyNetState st))
                {
                    if (st?.Eid != null)
                    {
                        ByEid.Remove(st.Eid);
                        UnityEngine.Object.Destroy(st.Eid.gameObject);
                    }
                    ByNetId.Remove(id);
                }
                _deadNetIds.Remove(id);
                _pendingDeadNetIds.Remove(id);
            }
        }

        public void OnClientCyberGrindGridSettled()
        {
            if (!_session.IsClient) return;
            foreach (var kv in ByNetId)
            {
                EnemyNetState st = kv.Value;
                if (st == null || !st.PendingCgGridSettle || st.Eid == null || st.Eid.dead) continue;
                st.PendingCgGridSettle = false;
                Vector3 pos = st.HasTargetPose ? st.TargetPos : st.Eid.transform.position;
                st.Eid.transform.position = pos;
                if (st.Rb != null)
                {
                    st.Rb.isKinematic = st.OriginalKinematic;
                    if (!st.Rb.isKinematic) st.Rb.velocity = Vector3.zero;
                }
                if (st.Agent != null)
                {
                    st.Agent.enabled = true;
                    if (NavMesh.SamplePosition(pos, out NavMeshHit hit, 6f, NavMesh.AllAreas))
                    {
                        st.Agent.Warp(hit.position);
                    }
                }
            }
        }

        public void PruneAndRescanSceneEnemies()
        {
            StablePathId.RefreshCheckpointTemplates(true);
            PruneInvalidEntries();
            ScanSceneEnemies();
        }

        private void PruneInvalidEntries()
        {
            _cleanupList.Clear();
            foreach (var kv in ByNetId)
            {
                EnemyNetState st = kv.Value;
                if (st == null || st.Eid == null ||
                    (!st.IsDynamic && StablePathId.IsInCheckpointTemplate(st.Eid.transform)) ||
                    (!st.IsDynamic && st.Eid.transform.position.x > 8000f))
                {
                    _cleanupList.Add(kv.Key);
                }
            }
            for (int i = 0; i < _cleanupList.Count; i++)
            {
                uint id = _cleanupList[i];
                if (ByNetId.TryGetValue(id, out EnemyNetState st))
                {
                    if (st != null && st.Eid != null)
                        ByEid.Remove(st.Eid);
                    ByNetId.Remove(id);
                }
            }

            List<EnemyIdentifier> badEids = null;
            foreach (var kv in ByEid)
            {
                if (kv.Key == null || kv.Value == null ||
                    !ByNetId.TryGetValue(kv.Value.NetId, out EnemyNetState cur) || cur != kv.Value)
                {
                    if (badEids == null) badEids = new List<EnemyIdentifier>();
                    badEids.Add(kv.Key);
                }
            }
            if (badEids != null)
            {
                for (int i = 0; i < badEids.Count; i++)
                    ByEid.Remove(badEids[i]);
            }
        }

        public void ScanSceneEnemies()
        {
            StablePathId.RefreshCheckpointTemplates(false);
            PruneInvalidEntries();
            EnemyIdentifier[] all = UnityEngine.Object.FindObjectsOfType<EnemyIdentifier>(true);
            for (int i = 0; i < all.Length; i++)
            {
                EnemyIdentifier eid = all[i];
                if (eid == null) continue;
                if (StablePathId.IsInCheckpointTemplate(eid.transform)) continue;
                if (eid.transform.position.x > 8000f && !eid.gameObject.activeInHierarchy) continue;
                RegisterOrGetEnemy(eid, 0u, false);
            }
        }

        public EnemyNetState RegisterOrGetEnemy(EnemyIdentifier eid, uint explicitId = 0u, bool isDynamic = false)
        {
            if (eid == null || Combat.PvpSyncManager.IsPvpTarget(eid)) return null;
            if (explicitId == 0u && StablePathId.IsInCheckpointTemplate(eid.transform)) return null;
            if (ByEid.TryGetValue(eid, out EnemyNetState existing) && existing.Eid == eid)
            {
                if (explicitId != 0u && existing.NetId != explicitId)
                {
                    if (ByNetId.TryGetValue(existing.NetId, out EnemyNetState curPrev) && curPrev == existing)
                        ByNetId.Remove(existing.NetId);
                    existing.NetId = explicitId;
                    existing.IsDynamic = isDynamic || explicitId >= 0x80000000u;
                    ByNetId[explicitId] = existing;
                }
                ResolveBaseEnemy(eid, existing);
                if (!existing.IsBoss && eid.isBoss) existing.IsBoss = true;
                return existing;
            }

            uint id = explicitId;
            if (id == 0u)
            {
                if (isDynamic)
                {
                    id = _nextDynamicId++;
                }
                else
                {
                    id = StablePathId.ComputeEnemyId(eid);
                    if (ByNetId.TryGetValue(id, out EnemyNetState col) && col.Eid != null && col.Eid != eid)
                    {
                        bool colInvalid = !col.IsDynamic && (col.Eid.dead || StablePathId.IsInCheckpointTemplate(col.Eid.transform) || col.Eid.transform.position.x > 8000f);
                        bool colInactive = !col.Eid.gameObject.activeInHierarchy && eid.gameObject.activeInHierarchy;
                        if (colInvalid || colInactive)
                        {
                            ByEid.Remove(col.Eid);
                        }
                        else if (!eid.gameObject.activeInHierarchy)
                        {
                            // Keep canonical live instance mapped to this ID
                            return col;
                        }
                    }
                }
            }

            Enemy resolvedBase = ResolveBaseEnemy(eid);
            EnemyNetState st = new EnemyNetState
            {
                NetId = id,
                Eid = eid,
                BaseEnemy = resolvedBase,
                Enrageable = eid.GetComponent<IEnrage>(),
                Agent = eid.GetComponent<NavMeshAgent>(),
                Rb = eid.GetComponent<Rigidbody>(),
                Anim = eid.GetComponentInChildren<Animator>(),
                IsDynamic = isDynamic || id >= 0x80000000u,
                IsBoss = eid.isBoss || eid.GetComponent<BossHealthBar>() != null,
                LastHp = ReadEnemyHealth(eid),
                LastSentPos = eid.transform.position,
                LastSentTime = Time.realtimeSinceStartup,
                TargetPos = eid.transform.position,
                TargetRot = eid.transform.rotation
            };
            ByNetId[id] = st;
            ByEid[eid] = st;

            if (!_scenePrefabFallbacks.ContainsKey(eid.enemyType) && eid.gameObject.activeInHierarchy)
            {
                _scenePrefabFallbacks[eid.enemyType] = eid.gameObject;
            }
            if (_session.IsClient)
            {
                if (_pendingDeadNetIds.TryGetValue(id, out bool exp))
                {
                    _pendingDeadNetIds.Remove(id);
                    ApplyRemoteDeath(st, exp, Vector3.zero);
                }
                else if (!st.IsDynamic && _deadNetIds.Contains(id) && !eid.dead && eid.gameObject.activeInHierarchy)
                {
                    ApplyRemoteDeath(st, false, Vector3.zero);
                }
            }
            return st;
        }

        public uint GetOrAssignDynamicIdForHost(EnemyIdentifier eid)
        {
            return ForceAssignDynamicIdForHost(eid);
        }

        public uint ForceAssignDynamicIdForHost(EnemyIdentifier eid)
        {
            if (eid == null) return 0u;
            if (ByEid.TryGetValue(eid, out EnemyNetState st) && st.IsDynamic && st.NetId >= 0x80000000u)
                return st.NetId;
            st = RegisterOrGetEnemy(eid, _nextDynamicId++, true);
            return st != null ? st.NetId : 0u;
        }

        public void BroadcastEnemySpawn(
            EnemyIdentifier eid,
            uint netId,
            Vector3 pos,
            Quaternion rot,
            bool radiant,
            bool puppet,
            bool sandified,
            string prefabName = "",
            bool isCyberGrind = false,
            bool activeSelf = true,
            int spawnWave = 0)
        {
            if (!_session.IsHost || eid == null || netId == 0u) return;
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene) return;
            bool spd = radiant || eid.speedBuff;
            bool hpb = radiant || eid.healthBuff;
            bool dmg = radiant || eid.damageBuff;
            float hp = ReadEnemyHealth(eid);
            float tier = eid.radianceTier;
            if (spawnWave == 0 && isCyberGrind && MonoSingleton<EndlessGrid>.Instance != null)
                spawnWave = MonoSingleton<EndlessGrid>.Instance.currentWave;
            if (ByNetId.TryGetValue(netId, out EnemyNetState st) && st != null && spawnWave > 0)
                st.SpawnWave = spawnWave;

            _session.SendToAllClients(PacketType.EnemySpawn, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteUInt(netId);
                w.WriteInt((int)eid.enemyType);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
                w.WriteBool(spd);
                w.WriteBool(hpb);
                w.WriteBool(dmg);
                w.WriteBool(puppet);
                w.WriteBool(sandified);
                w.WriteFloat(hp);
                w.WriteFloat(tier);
                w.WriteString(prefabName ?? "");
                w.WriteBool(isCyberGrind);
                w.WriteBool(activeSelf);
                w.WriteInt(spawnWave);
            });
        }

        public void SendFullStateSnapshotToPeer(byte peerId)
        {
            if (!_session.IsHost) return;
            // Send all dead static IDs (even if destroyed, e.g. Flesh Prison after BloodExplosion) + dynamic spawns for late-joining peer
            foreach (uint deadId in _deadNetIds)
            {
                if (deadId >= 0x80000000u) continue;
                bool exploded = ByNetId.TryGetValue(deadId, out EnemyNetState dst) && dst?.Eid != null && dst.Eid.exploded;
                _session.SendPacket(peerId, PacketType.EnemyDeath, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteUInt(deadId);
                    w.WriteBool(exploded);
                    w.WriteVector3(Vector3.zero);
                });
            }
            bool isCg = SessionManager.GetSafeSceneName() == "Endless";
            foreach (var kv in ByNetId)
            {
                EnemyNetState st = kv.Value;
                if (st.Eid == null) continue;
                if (st.Eid.dead)
                {
                    if (st.NetId < 0x80000000u && _deadNetIds.Add(st.NetId))
                    {
                        _session.SendPacket(peerId, PacketType.EnemyDeath, DeliveryChannel.ReliableOrdered, w =>
                        {
                            w.WriteUInt(st.NetId);
                            w.WriteBool(st.Eid.exploded);
                            w.WriteVector3(Vector3.zero);
                        });
                    }
                    continue;
                }
                if (st.IsDynamic)
                {
                    EnemyIdentifier e = st.Eid;
                    string pName = StablePathId.CleanName(e.gameObject.name);
                    _session.SendPacket(peerId, PacketType.EnemySpawn, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteUInt(st.NetId);
                        w.WriteInt((int)e.enemyType);
                        w.WriteVector3(e.transform.position);
                        w.WriteQuaternionCompact(e.transform.rotation);
                        w.WriteBool(e.speedBuff);
                        w.WriteBool(e.healthBuff);
                        w.WriteBool(e.damageBuff);
                        w.WriteBool(e.puppet);
                        w.WriteBool(e.sandified);
                        w.WriteFloat(ReadEnemyHealth(e));
                        w.WriteFloat(e.radianceTier);
                        w.WriteString(pName);
                        w.WriteBool(isCg);
                        w.WriteBool(e.gameObject.activeSelf);
                        w.WriteInt(st.SpawnWave);
                    });
                }
            }
        }

        public void Update()
        {
            if (!_session.IsConnected) return;

            float now = Time.realtimeSinceStartup;
            if (_session.IsHost)
            {
                if (_pendingDamageQueue.Count > 0)
                {
                    ProcessPendingDamageQueue(now);
                }
                if (now >= _nextSnapshotTime)
                {
                    _nextSnapshotTime = now + (1f / 20f);
                    BroadcastEnemySnapshots(now);
                }
            }
            else
            {
                if (_pendingRemoteDeaths.Count > 0)
                {
                    ProcessPendingRemoteDeaths(now);
                }
                if (_missingResolveQueue.Count > 0 && now >= _nextMissingResolveTime)
                {
                    _nextMissingResolveTime = now + 0.9f;
                    TryResolveMissingEnemies(now);
                }
                if (now >= _nextClientWakeCheckTime)
                {
                    _nextClientWakeCheckTime = now + 0.45f;
                    CheckClientLocalWakes(now);
                }
            }
        }

        private void TryResolveMissingEnemies(float now)
        {
            MpRuntime.Instance?.FlushPendingCheckpointRoomsIfNeeded();
            int sig = _missingResolveQueue.Count;
            unchecked
            {
                foreach (uint id in _missingResolveQueue) sig = (sig * 397) ^ (int)id;
            }
            bool hasNewIds = sig != _lastMissingScanSignature;
            if ((hasNewIds && now - _lastMissingFullScanTime >= 2.5f) || now - _lastMissingFullScanTime >= 10.0f)
            {
                _lastMissingFullScanTime = now;
                _lastMissingScanSignature = sig;
                ScanSceneEnemies();
            }

            _missingResolvedTmp.Clear();
            int requested = 0;
            foreach (uint id in _missingResolveQueue)
            {
                if (_deadNetIds.Contains(id))
                {
                    _missingResolvedTmp.Add(id);
                    continue;
                }
                if (ByNetId.TryGetValue(id, out EnemyNetState st) && st?.Eid != null && !st.Eid.dead &&
                    !StablePathId.IsInCheckpointTemplate(st.Eid.transform))
                {
                    if (!st.Eid.gameObject.activeInHierarchy)
                    {
                        WakeEnemy(st.Eid);
                    }
                    _missingResolvedTmp.Add(id);
                    continue;
                }

                if (!_missingFirstSeenAt.TryGetValue(id, out float firstAt))
                {
                    _missingFirstSeenAt[id] = now;
                    firstAt = now;
                }
                if (now - firstAt > 25.0f)
                {
                    _missingResolvedTmp.Add(id);
                    continue;
                }
                // Still unresolved after scanning: ask Host for enemy type+pos so we can rebind a mismatched local
                // enemy or spawn a host-only custom-level enemy cleanly.
                if (now - firstAt >= 0.7f && requested < 6 &&
                    (!_missingLastReqAt.TryGetValue(id, out float lastReq) || now - lastReq >= 2.2f))
                {
                    _missingLastReqAt[id] = now;
                    requested++;
                    uint reqId = id;
                    _session.SendToHost(PacketType.EnemyReconcile, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteByte(1);
                        w.WriteUInt(reqId);
                    });
                }
            }

            for (int i = 0; i < _missingResolvedTmp.Count; i++)
            {
                uint rid = _missingResolvedTmp[i];
                _missingResolveQueue.Remove(rid);
                _missingFirstSeenAt.Remove(rid);
                _missingLastReqAt.Remove(rid);
            }
        }

        public void LateUpdate()
        {
            if (!_session.IsConnected || _session.IsHost) return;
            ConvergeClientEnemies();
        }

        private void CheckClientLocalWakes(float now)
        {
            if (EnemyTracker.Instance == null || SessionManager.IsActiveSceneLoadingOrNonLevel()) return;
            MpRuntime.Instance?.FlushPendingCheckpointRoomsIfNeeded();
            List<EnemyIdentifier> active = EnemyTracker.Instance.GetCurrentEnemies();
            if (active == null) return;
            for (int i = 0; i < active.Count; i++)
            {
                EnemyIdentifier eid = active[i];
                if (eid == null || eid.dead || !eid.gameObject.activeInHierarchy || Combat.PvpSyncManager.IsPvpTarget(eid)) continue;
                if (StablePathId.IsInCheckpointTemplate(eid.transform)) continue;
                try
                {
                    EnemyNetState st = RegisterOrGetEnemy(eid, 0u, false);
                    if (st == null || st.IsDynamic) continue;
                    if (_deadNetIds.Contains(st.NetId))
                    {
                        ApplyRemoteDeath(st, false, Vector3.zero);
                        continue;
                    }
                    if (now - st.LastSeenSnapshotTime <= 1.4f)
                    {
                        st.UnseenWakeAttempts = 0;
                        continue;
                    }
                    if (now - st.LastSeenSnapshotTime > 1.5f && now - st.LastWakeSentTime > 1.8f)
                    {
                        st.LastWakeSentTime = now;
                        st.UnseenWakeAttempts++;
                        uint id = st.NetId;
                        int et = (int)eid.enemyType;
                        Vector3 pos = eid.transform.position;
                        byte attempt = (byte)Mathf.Min(255, st.UnseenWakeAttempts);
                        _session.SendToHost(PacketType.EnemyWake, DeliveryChannel.ReliableOrdered, w =>
                        {
                            w.WriteUInt(id);
                            w.WriteInt(et);
                            w.WriteVector3(pos);
                            w.WriteByte(attempt);
                        });
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"[EnemySync] CheckClientLocalWakes safely caught error on '{eid.name}': {ex.Message}");
                }
            }
        }

        public void FixedUpdate()
        {
            if (!_session.IsHost || _activeClientPulls.Count == 0) return;
            float now = Time.realtimeSinceStartup;
            _expiredPullKeys.Clear();
            foreach (var kv in _activeClientPulls)
            {
                byte peerId = kv.Key;
                ActiveClientPull pull = kv.Value;
                bool expired = pull.Phase != 1 || (now - pull.LastUpdateTime > 0.4f);
                if (!ByNetId.TryGetValue(pull.EnemyNetId, out EnemyNetState st) || st?.Eid == null || st.Eid.dead)
                {
                    _expiredPullKeys.Add(peerId);
                    continue;
                }
                Vector3 targetPos = pull.PullTargetPos;
                if (MpRuntime.Instance != null && MpRuntime.Instance.Players.Avatars.TryGetValue(peerId, out var av) && av != null && av.gameObject.activeInHierarchy)
                {
                    targetPos = av.transform.position;
                }
                Vector3 diff = targetPos - st.Eid.transform.position;
                float dist = diff.magnitude;
                if (expired || dist < 1.6f)
                {
                    ReleasePulledEnemy(st);
                    _expiredPullKeys.Add(peerId);
                    continue;
                }
                if (!st.Eid.gameObject.activeInHierarchy && !StablePathId.IsInCheckpointTemplate(st.Eid.transform))
                {
                    WakeEnemy(st.Eid);
                }
                st.Eid.hooked = true;
                if (st.Eid.gce != null) st.Eid.gce.ForceOff();
                if (st.Agent != null && st.Agent.enabled) st.Agent.enabled = false;
                if (st.Rb != null)
                {
                    st.Rb.isKinematic = false;
                    st.Rb.velocity = (diff / dist) * 60f;
                }
                Vector3 up = pull.CaughtDir.sqrMagnitude > 0.01f ? pull.CaughtDir : Vector3.up;
                Vector3 lookTarget = new Vector3(targetPos.x, st.Eid.transform.position.y, targetPos.z);
                if ((lookTarget - st.Eid.transform.position).sqrMagnitude > 0.001f)
                {
                    st.Eid.transform.LookAt(lookTarget, up);
                }
                HostWhiplashPullsApplied++;
            }
            for (int i = 0; i < _expiredPullKeys.Count; i++)
            {
                _activeClientPulls.Remove(_expiredPullKeys[i]);
            }
        }

        private static void ReleasePulledEnemy(EnemyNetState st)
        {
            if (st?.Eid == null) return;
            st.Eid.hooked = false;
            if (st.Eid.gce != null) st.Eid.gce.StopForceOff();
            if (st.Rb != null && !st.Rb.isKinematic)
            {
                bool grounded = (st.Eid.gce != null && st.Eid.gce.touchingGround) || st.Eid.underwater || st.Eid.enemyType == EnemyType.Mannequin;
                st.Rb.velocity = grounded ? Vector3.zero : Vector3.up * 15f;
            }
            if (st.Agent != null && !st.Agent.enabled && !st.Eid.dead)
            {
                if (NavMesh.SamplePosition(st.Eid.transform.position, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                {
                    st.Agent.enabled = true;
                    st.Agent.Warp(hit.position);
                }
            }
        }

        private void OnWhiplashPullEnemyReceived(byte fromPeer, NetReader r)
        {
            byte playerId = r.ReadByte();
            uint enemyNetId = r.ReadUInt();
            byte phase = r.ReadByte();
            Vector3 pullPos = r.ReadVector3();
            Vector3 caughtDir = r.ReadVector3();
            if (!_session.IsHost) return;
            if (phase == 1)
            {
                _activeClientPulls[playerId] = new ActiveClientPull
                {
                    EnemyNetId = enemyNetId,
                    PullTargetPos = pullPos,
                    CaughtDir = caughtDir,
                    LastUpdateTime = Time.realtimeSinceStartup,
                    Phase = phase
                };
            }
            else
            {
                if (_activeClientPulls.TryGetValue(playerId, out ActiveClientPull prev))
                {
                    if (ByNetId.TryGetValue(prev.EnemyNetId, out EnemyNetState st))
                        ReleasePulledEnemy(st);
                    _activeClientPulls.Remove(playerId);
                }
            }
        }

        private void BroadcastEnemySnapshots(float now)
        {
            if (_session.Transport.ConnectedPeerCount == 0) return;
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene) return;

            _batchList.Clear();
            _seenThisTick.Clear();
            bool isCg = SessionManager.GetSafeSceneName() == "Endless";
            int cgWave = (isCg && MonoSingleton<EndlessGrid>.Instance != null) ? MonoSingleton<EndlessGrid>.Instance.currentWave : 0;

            if (EnemyTracker.Instance != null)
            {
                List<EnemyIdentifier> tracked = EnemyTracker.Instance.GetCurrentEnemies();
                if (tracked != null)
                {
                    for (int i = 0; i < tracked.Count; i++)
                    {
                        EnemyIdentifier e = tracked[i];
                        if (e == null || e.dead || !e.gameObject.activeInHierarchy || Combat.PvpSyncManager.IsPvpTarget(e)) continue;
                        EnemyNetState st;
                        bool wasKnown = ByEid.TryGetValue(e, out st) && st != null && st.Eid == e;
                        if (!wasKnown)
                        {
                            if (StablePathId.IsInCheckpointTemplate(e.transform)) continue;
                            st = isCg
                                ? RegisterOrGetEnemy(e, _nextDynamicId++, true)
                                : RegisterOrGetEnemy(e, 0u, false);
                        }
                        if (st != null)
                        {
                            if (isCg && !wasKnown && st.IsDynamic)
                            {
                                st.SpawnWave = cgWave;
                                BroadcastEnemySpawn(e, st.NetId, e.transform.position, e.transform.rotation,
                                    e.speedBuff || e.healthBuff || e.damageBuff, e.puppet, e.sandified,
                                    StablePathId.CleanName(e.gameObject.name), true, e.gameObject.activeSelf, cgWave);
                            }
                            if (_seenThisTick.Add(st.NetId))
                                _batchList.Add(st);
                        }
                    }
                }
            }

            // Only do a fallback sweep of ByNetId every 5th tick (4 Hz) instead of 20 Hz to catch non-EnemyTracker bosses/deaths
            if ((_snapshotTick % 5u) == 0u)
            {
                foreach (var kv in ByNetId)
                {
                    EnemyNetState st = kv.Value;
                    if (st.DeadSent || st.Eid == null) continue;
                    if (st.Eid.dead)
                    {
                        st.DeadSent = true;
                        _deadNetIds.Add(st.NetId);
                        if (IsUniqueBossType(st.Eid.enemyType)) _deadUniqueBossTypes.Add(st.Eid.enemyType);
                        MpRuntime.Instance?.StatsSync?.RecordHostEnemyKill(st.LastAttackerPeerId, st.Eid, st.NetId);
                        BroadcastEnemyDeath(st.NetId, st.Eid.exploded, Vector3.zero, st.LastAttackerPeerId);
                        continue;
                    }
                    if (!st.Eid.gameObject.activeInHierarchy) continue;
                    if (_seenThisTick.Add(st.NetId))
                        _batchList.Add(st);
                }
            }

            // Collect active player positions once for distance-adaptive snapshot LOD on big maps (7-3, 7-2, 4-2, 5-4)
            _playerPosBuf.Clear();
            if (MonoSingleton<NewMovement>.Instance != null)
                _playerPosBuf.Add(MonoSingleton<NewMovement>.Instance.transform.position);
            if (MpRuntime.Instance?.Players != null)
            {
                foreach (var kv in MpRuntime.Instance.Players.Avatars)
                {
                    var av = kv.Value;
                    if (av != null && av.gameObject.activeInHierarchy)
                        _playerPosBuf.Add(av.transform.position);
                }
            }

            // Filter stationary / far-LOD enemies to cut Host CPU, Animator queries & UDP packet storms on huge maps
            for (int i = _batchList.Count - 1; i >= 0; i--)
            {
                EnemyNetState st = _batchList[i];
                if (st.Eid == null) { _batchList.RemoveAt(i); continue; }
                if (st.IsBoss) continue;

                float elapsed = now - st.LastSentTime;
                bool hpOrTargetChanged = st.TargetPlayerId != st.LastSentTarget ||
                                         Mathf.Abs(ReadEnemyHealth(st) - st.LastSentHp) > 0.01f;
                if (hpOrTargetChanged) continue;

                Transform tr = st.Eid.transform;
                float minDistSq = float.MaxValue;
                Vector3 ep = tr.position;
                for (int p = 0; p < _playerPosBuf.Count; p++)
                {
                    float dSq = (ep - _playerPosBuf[p]).sqrMagnitude;
                    if (dSq < minDistSq) minDistSq = dSq;
                }
                // Far enemies (>95m): 5Hz; medium-far (45..95m): 10Hz; near (<45m): full 20Hz
                float lodInterval = minDistSq > 9025f ? 0.19f : (minDistSq > 2025f ? 0.095f : 0f);
                if (lodInterval > 0f && elapsed < lodInterval)
                {
                    _batchList.RemoveAt(i);
                    continue;
                }

                if (elapsed >= 0.20f) continue;
                bool moved = (ep - st.LastSentPos).sqrMagnitude > 0.0004f ||
                             Quaternion.Angle(tr.rotation, st.LastSentRot) > 1.2f;
                if (moved) continue;
                if (st.Rb != null && !st.Rb.isKinematic && st.Rb.velocity.sqrMagnitude > 0.01f) continue;
                if (st.Agent != null && st.Agent.enabled && st.Agent.velocity.sqrMagnitude > 0.01f) continue;
                _batchList.RemoveAt(i);
            }

            // Pack <= 16 enemies per datagram on Unreliable with shared snapshot tick so reordered batches never drop each other
            const int MaxPerBatch = 16;
            uint tick = ++_snapshotTick;
            int idx = 0;
            while (idx < _batchList.Count)
            {
                int count = Mathf.Min(MaxPerBatch, _batchList.Count - idx);
                int start = idx;
                _session.SendToAllClients(PacketType.EnemyBatchSnapshot, DeliveryChannel.Unreliable, w =>
                {
                    w.WriteUInt(tick);
                    w.WriteByte((byte)count);
                    for (int i = 0; i < count; i++)
                    {
                        EnemyNetState st = _batchList[start + i];
                        EnemyIdentifier e = st.Eid;
                        Vector3 pos = e.transform.position;
                        Quaternion rot = e.transform.rotation;

                        float dt = Mathf.Max(0.01f, now - st.LastSentTime);
                        Vector3 vel;
                        if (st.Rb != null && !st.Rb.isKinematic && st.Rb.velocity.sqrMagnitude > 0.001f)
                            vel = st.Rb.velocity;
                        else if (st.Agent != null && st.Agent.enabled && st.Agent.velocity.sqrMagnitude > 0.001f)
                            vel = st.Agent.velocity;
                        else
                            vel = (pos - st.LastSentPos) / dt;
                        if (vel.sqrMagnitude > 22500f) vel = Vector3.zero;
                        st.LastSentPos = pos;
                        st.LastSentRot = rot;
                        st.LastSentTime = now;

                        ushort flags = 0;
                        if (e.dead) flags |= FlagDead;
                        if (e.exploded) flags |= FlagExploded;
                        if (e.sandified) flags |= FlagSandified;
                        if (e.blessed) flags |= FlagBlessed;
                        if (e.puppet) flags |= FlagPuppet;
                        if (st.Enrageable != null && st.Enrageable.isEnraged) flags |= FlagEnraged;
                        if (e.burners != null && e.burners.Count > 0) flags |= FlagBurning;
                        Enemy liveBase = ResolveBaseEnemy(e, st);
                        if (liveBase != null)
                        {
                            if (liveBase.parryable || liveBase.partiallyParryable) flags |= FlagParryable;
                            if (liveBase.dontDie) flags |= FlagDontDie;
                        }
                        if (!st.IsBoss && e.isBoss) st.IsBoss = true;
                        if (e.speedBuff) flags |= FlagSpeedBuff;
                        if (e.healthBuff) flags |= FlagHealthBuff;
                        if (e.damageBuff) flags |= FlagDamageBuff;

                        int animHash = st.LastSentAnimHash;
                        float animTime = 0f;
                        if ((tick & 1u) == 0u && st.Anim != null && st.Anim.isActiveAndEnabled && st.Anim.layerCount > 0)
                        {
                            bool nearPlayer = st.IsBoss || _playerPosBuf.Count == 0;
                            if (!nearPlayer)
                            {
                                for (int p = 0; p < _playerPosBuf.Count; p++)
                                {
                                    if ((pos - _playerPosBuf[p]).sqrMagnitude <= 2025f) { nearPlayer = true; break; }
                                }
                            }
                            if (nearPlayer)
                            {
                                AnimatorStateInfo info = st.Anim.GetCurrentAnimatorStateInfo(0);
                                animHash = info.shortNameHash;
                                animTime = info.normalizedTime % 1f;
                            }
                        }

                        float curHp = ReadEnemyHealth(st);
                        st.LastSentHp = curHp;
                        st.LastSentFlags = flags;
                        st.LastSentTarget = st.TargetPlayerId;
                        st.LastSentAnimHash = animHash;

                        w.WriteUInt(st.NetId);
                        w.WriteVector3(pos);
                        w.WriteQuaternionCompact(rot);
                        w.WriteVector3(vel);
                        w.WriteFloat(curHp);
                        w.WriteUShort(flags);
                        w.WriteByte(st.TargetPlayerId);
                        w.WriteInt(animHash);
                        w.WriteFloat(animTime);
                        if ((flags & (FlagSpeedBuff | FlagHealthBuff | FlagDamageBuff)) != 0)
                        {
                            w.WriteFloat(e.radianceTier);
                        }
                    }
                });
                idx += count;
            }
        }
    }
}
