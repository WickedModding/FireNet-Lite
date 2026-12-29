using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Modes
{
    public sealed class CyberGrindSync
    {
        private readonly SessionManager _session;

        private static readonly MethodInfo LoadPatternMethod = AccessTools.Method(typeof(EndlessGrid), "LoadPattern", new[] { typeof(ArenaPattern) });
        private static readonly MethodInfo NextWaveMethod = AccessTools.Method(typeof(EndlessGrid), "NextWave");
        private static readonly MethodInfo SetGlowColorMethod = AccessTools.Method(typeof(EndlessGrid), "SetGlowColor", new[] { typeof(bool) });

        private static readonly AccessTools.FieldRef<EndlessGrid, PrefabDatabase> PrefabsRef = AccessTools.FieldRefAccess<EndlessGrid, PrefabDatabase>("prefabs");
        private static readonly AccessTools.FieldRef<EndlessGrid, ActivateNextWave> AnwRef = AccessTools.FieldRefAccess<EndlessGrid, ActivateNextWave>("anw");
        internal static readonly AccessTools.FieldRef<EndlessGrid, List<GameObject>> SpawnedEnemiesRef = AccessTools.FieldRefAccess<EndlessGrid, List<GameObject>>("spawnedEnemies");
        private static readonly AccessTools.FieldRef<EndlessGrid, List<GameObject>> SpawnedPrefabsRef = AccessTools.FieldRefAccess<EndlessGrid, List<GameObject>>("spawnedPrefabs");
        private static readonly AccessTools.FieldRef<EndlessGrid, int> IncompletePrefabsRef = AccessTools.FieldRefAccess<EndlessGrid, int>("incompletePrefabs");
        private static readonly AccessTools.FieldRef<EndlessGrid, float> OffsetRef = AccessTools.FieldRefAccess<EndlessGrid, float>("offset");
        private static readonly AccessTools.FieldRef<EndlessGrid, GoreZone> GzRef = AccessTools.FieldRefAccess<EndlessGrid, GoreZone>("gz");
        internal static readonly AccessTools.FieldRef<EndlessGrid, CyberGrindNavHelper> NvmHlprRef = AccessTools.FieldRefAccess<EndlessGrid, CyberGrindNavHelper>("nvmhlpr");

        public int CurrentWaveSynced { get; private set; }
        public int GridHash { get; private set; }
        public string LastHeights { get; private set; } = "";
        public string LastPrefabs { get; private set; } = "";

        private int _lastSentWave = -1;
        private int _lastSentTempEnemies = -1;
        private int _lastSentDeadEnemies = -1;
        private float _nextWaveHeartbeatTime;
        private readonly List<uint> _aliveIdsBuf = new List<uint>(64);
        private readonly HashSet<uint> _recvAliveIds = new HashSet<uint>();
        private ArenaPattern _synPattern;

        public CyberGrindSync(SessionManager session)
        {
            _session = session;
            _session.RegisterHandler(PacketType.CyberGrindGrid, OnGridReceived);
            _session.RegisterHandler(PacketType.CyberGrindWave, OnWaveReceived);
            _session.RegisterHandler(PacketType.CyberGrindTrigger, OnTriggerReceived);
        }

        public void OnSceneLoaded()
        {
            CurrentWaveSynced = 0;
            GridHash = 0;
            LastHeights = "";
            LastPrefabs = "";
            _lastSentWave = -1;
            _lastSentTempEnemies = -1;
            _lastSentDeadEnemies = -1;
            _nextWaveHeartbeatTime = 0f;
        }

        private static Vector3 GetSafeWaveRevivePosition(EndlessGrid grid)
        {
            Vector3? mate = MpRuntime.Instance?.DeathSync?.GetLivingTeammatePosition();
            if (mate.HasValue) return mate.Value + Vector3.up * 1.5f;
            if (grid != null)
            {
                float off = OffsetRef(grid);
                return grid.transform.position + new Vector3(off * 7.5f, 18f, off * 7.5f);
            }
            return new Vector3(0f, 18f, 0f);
        }

        public void Update()
        {
            if (SessionManager.GetSafeSceneName() != "Endless") return;
            EndlessGrid grid = MonoSingleton<EndlessGrid>.Instance;
            if (grid == null) return;
            if (!_session.IsConnected)
            {
                if (grid.enemyAmount >= 999999 && grid.tempEnemyAmount > 0)
                {
                    grid.enemyAmount = grid.tempEnemyAmount;
                }
                return;
            }
            if (!_session.IsHost) return;
            ActivateNextWave anw = AnwRef(grid);
            int dead = anw != null ? anw.deadEnemies : 0;
            float now = Time.realtimeSinceStartup;
            if (grid.currentWave != _lastSentWave || grid.tempEnemyAmount != _lastSentTempEnemies || dead != _lastSentDeadEnemies || (grid.currentWave > 0 && now >= _nextWaveHeartbeatTime))
            {
                _nextWaveHeartbeatTime = now + 1.0f;
                HostBroadcastWave(grid);
            }
        }

        public GameObject TryGetCyberGrindPrefab(EnemyType enemyType, string prefabName)
        {
            EndlessGrid grid = MonoSingleton<EndlessGrid>.Instance;
            if (grid == null) return null;
            PrefabDatabase db = PrefabsRef(grid);
            if (db == null) return null;

            string cleanWant = StablePathId.CleanName(prefabName ?? "");

            // Pass 1: exact prefab name match (critical for variants/specials)
            if (!string.IsNullOrEmpty(cleanWant))
            {
                if (db.hideousMass != null && StablePathId.CleanName(db.hideousMass.name) == cleanWant)
                    return db.hideousMass;
                GameObject byName = FindPrefabByName(db.meleeEnemies, cleanWant)
                    ?? FindPrefabByName(db.projectileEnemies, cleanWant)
                    ?? FindPrefabByName(db.uncommonEnemies, cleanWant)
                    ?? FindPrefabByName(db.specialEnemies, cleanWant);
                if (byName != null) return byName;
            }

            // Pass 2: match by EnemyType
            if (enemyType == EnemyType.HideousMass && db.hideousMass != null)
                return db.hideousMass;
            return FindPrefabByType(db.meleeEnemies, enemyType)
                ?? FindPrefabByType(db.projectileEnemies, enemyType)
                ?? FindPrefabByType(db.uncommonEnemies, enemyType)
                ?? FindPrefabByType(db.specialEnemies, enemyType);
        }

        private static GameObject FindPrefabByName(EndlessEnemy[] list, string cleanWant)
        {
            if (list == null) return null;
            for (int i = 0; i < list.Length; i++)
            {
                if (list[i] != null && list[i].prefab != null && StablePathId.CleanName(list[i].prefab.name) == cleanWant)
                    return list[i].prefab;
            }
            return null;
        }

        private static GameObject FindPrefabByType(EndlessEnemy[] list, EnemyType enemyType)
        {
            if (list == null) return null;
            for (int i = 0; i < list.Length; i++)
            {
                if (list[i] != null && list[i].enemyType == enemyType && list[i].prefab != null)
                    return list[i].prefab;
            }
            return null;
        }

        public void RegisterClientSpawnedEnemy(GameObject go)
        {
            if (go == null) return;
            EndlessGrid grid = MonoSingleton<EndlessGrid>.Instance;
            if (grid == null) return;
            go.transform.SetParent(grid.transform, true);
            List<GameObject> spawned = SpawnedEnemiesRef(grid);
            if (spawned != null && !spawned.Contains(go))
            {
                spawned.Add(go);
            }
        }

        public void HostBroadcastPattern(EndlessGrid grid, ArenaPattern pattern)
        {
            if (!_session.IsHost || grid == null || pattern == null) return;
            LastHeights = pattern.heights ?? "";
            LastPrefabs = pattern.prefabs ?? "";
            GridHash = ComputePatternHash(LastHeights, LastPrefabs);
            CurrentWaveSynced = grid.currentWave;

            _session.SendToAllClients(PacketType.CyberGrindGrid, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteInt(grid.currentWave);
                w.WriteString(LastHeights);
                w.WriteString(LastPrefabs);
                w.WriteInt(GridHash);
            });
            HostBroadcastWave(grid);
        }

        public void HostBroadcastWave(EndlessGrid grid)
        {
            if (!_session.IsHost || grid == null) return;
            ActivateNextWave anw = AnwRef(grid);
            int dead = anw != null ? anw.deadEnemies : 0;
            CurrentWaveSynced = grid.currentWave;
            _lastSentWave = grid.currentWave;
            _lastSentTempEnemies = grid.tempEnemyAmount;
            _lastSentDeadEnemies = dead;
            _aliveIdsBuf.Clear();
            MpRuntime.Instance?.Enemies?.CollectAliveDynamicIds(_aliveIdsBuf);

            _session.SendToAllClients(PacketType.CyberGrindWave, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteInt(grid.currentWave);
                w.WriteInt(grid.tempEnemyAmount);
                w.WriteInt(dead);
                int c = Mathf.Min(_aliveIdsBuf.Count, 600);
                w.WriteUShort((ushort)c);
                for (int i = 0; i < c; i++) w.WriteUInt(_aliveIdsBuf[i]);
            });
            if (dead == 0 && grid.tempEnemyAmount == 0)
            {
                MpRuntime.Instance?.DeathSync?.ReviveAllOnPartyEvent(GetSafeWaveRevivePosition(grid));
            }
        }

        public void TriggerWaveFromAnyPlayer(EndlessGrid grid)
        {
            if (!_session.IsConnected || grid == null) return;
            if (_session.IsHost)
            {
                // Do NOT wrap in SyncScope.EnterRemote() so Patch_EndlessGrid_LoadPattern fires and broadcasts the pattern!
                NextWaveMethod?.Invoke(grid, null);
            }
            else
            {
                _session.SendToHost(PacketType.CyberGrindTrigger, DeliveryChannel.ReliableOrdered, w => w.WriteByte(1));
            }
        }

        public void SendStateSnapshotToPeer(byte peerId)
        {
            if (!_session.IsHost || string.IsNullOrEmpty(LastHeights)) return;
            EndlessGrid grid = MonoSingleton<EndlessGrid>.Instance;
            int total = grid != null ? grid.tempEnemyAmount : 0;
            int dead = (grid != null && AnwRef(grid) != null) ? AnwRef(grid).deadEnemies : 0;
            _session.SendPacket(peerId, PacketType.CyberGrindGrid, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteInt(CurrentWaveSynced);
                w.WriteString(LastHeights);
                w.WriteString(LastPrefabs);
                w.WriteInt(GridHash);
            });
            _session.SendPacket(peerId, PacketType.CyberGrindWave, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteInt(CurrentWaveSynced);
                w.WriteInt(total);
                w.WriteInt(dead);
            });
        }

        public int GetWaveEnemyHudTotal(EndlessGrid grid)
        {
            if (grid == null) return 0;
            return grid.tempEnemyAmount;
        }

        public int GetSpawnedPrefabsCount(EndlessGrid grid)
        {
            if (grid == null) return 0;
            List<GameObject> list = SpawnedPrefabsRef(grid);
            return list != null ? list.Count : 0;
        }

        public static int ComputePatternHash(string heights, string prefabs)
        {
            ulong h = StablePathId.HashString(heights ?? "");
            h = StablePathId.HashString("|", h);
            h = StablePathId.HashString(prefabs ?? "", h);
            return (int)(h ^ (h >> 32));
        }

        public int ComputeLiveGridHash(EndlessGrid grid)
        {
            if (grid == null || grid.cubes == null) return GridHash;
            if (GridHash != 0) return GridHash;
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < grid.cubes.Length; i++)
            {
                if (grid.cubes[i] == null) continue;
                for (int j = 0; j < grid.cubes[i].Length; j++)
                {
                    EndlessCube c = grid.cubes[i][j];
                    if (c == null) continue;
                    h = StablePathId.HashInt(Mathf.RoundToInt(c.transform.localPosition.y * 10f), h);
                }
            }
            return (int)(h ^ (h >> 32));
        }

        private void OnGridReceived(byte fromPeer, NetReader r)
        {
            if (_session.IsHost) return;
            int wave = r.ReadInt();
            string heights = r.ReadString();
            string prefabs = r.ReadString();
            int hash = r.ReadInt();

            CurrentWaveSynced = wave;
            LastHeights = heights;
            LastPrefabs = prefabs;
            GridHash = hash;

            EndlessGrid grid = MonoSingleton<EndlessGrid>.Instance;
            if (grid == null || LoadPatternMethod == null) return;

            if (_synPattern == null)
            {
                _synPattern = ScriptableObject.CreateInstance<ArenaPattern>();
                _synPattern.hideFlags = HideFlags.HideAndDontSave;
            }
            _synPattern.name = $"UKMP_Wave_{wave}";
            _synPattern.heights = heights;
            _synPattern.prefabs = prefabs;

            using (SyncScope.EnterRemote())
            using (PerfProfiler.EnterExternalGameCall())
            {
                Collider startCol = grid.GetComponent<Collider>();
                if (startCol != null) startCol.enabled = false;
                if (grid.waveNumberText != null && grid.waveNumberText.transform.parent != null && grid.waveNumberText.transform.parent.parent != null)
                {
                    grid.waveNumberText.transform.parent.parent.gameObject.SetActive(true);
                }

                // Retract & clear previous wave's spawned prefabs (stairs / jump pads)
                List<GameObject> spawnedPrefabs = SpawnedPrefabsRef(grid);
                if (spawnedPrefabs != null)
                {
                    for (int i = 0; i < spawnedPrefabs.Count; i++)
                    {
                        GameObject sp = spawnedPrefabs[i];
                        if (sp != null && sp.TryGetComponent<EndlessPrefabAnimator>(out EndlessPrefabAnimator epa))
                        {
                            epa.reverse = true;
                        }
                    }
                    spawnedPrefabs.Clear();
                }
                IncompletePrefabsRef(grid) = 0;

                // Clear previous wave's dynamic enemies (alive AND dead corpses) cleanly
                MpRuntime.Instance?.Enemies?.ClearDynamicEnemiesForNewWave(wave);

                // Restore Client player vitals between waves just like Host
                NewMovement nmov = MonoSingleton<NewMovement>.Instance;
                if (nmov != null && nmov.hp > 0 && !nmov.dead)
                {
                    nmov.ResetHardDamage();
                    nmov.exploded = false;
                    nmov.GetHealth(999, silent: true);
                    nmov.FullStamina();
                }
                MonoSingleton<WeaponCharges>.Instance?.MaxCharges();
                GoreZone gz = GzRef(grid);
                if (gz != null) gz.ResetGibs();

                ActivateNextWave anw = AnwRef(grid);
                if (anw != null) anw.deadEnemies = 0;

                grid.currentWave = wave;
                grid.enemyAmount = 999999; // Host controls wave completion
                grid.tempEnemyAmount = 0;
                try { SetGlowColorMethod?.Invoke(grid, new object[] { false }); } catch { }
                LoadPatternMethod.Invoke(grid, new object[] { _synPattern });
                if (grid.waveNumberText != null) grid.waveNumberText.text = wave.ToString();
                if (grid.enemiesLeftText != null) grid.enemiesLeftText.text = "0";
            }
            MpRuntime.Instance?.DeathSync?.ReviveAllOnPartyEvent(GetSafeWaveRevivePosition(grid));
        }

        private void OnWaveReceived(byte fromPeer, NetReader r)
        {
            if (_session.IsHost) return;
            int wave = r.ReadInt();
            int totalEnemies = r.ReadInt();
            int deadEnemies = r.Remaining >= 4 ? r.ReadInt() : 0;
            _recvAliveIds.Clear();
            bool hasAliveList = false;
            if (r.Remaining >= 2)
            {
                int aliveCount = r.ReadUShort();
                hasAliveList = true;
                for (int i = 0; i < aliveCount && r.Remaining >= 4; i++)
                {
                    _recvAliveIds.Add(r.ReadUInt());
                }
            }
            CurrentWaveSynced = wave;

            EndlessGrid grid = MonoSingleton<EndlessGrid>.Instance;
            if (grid != null)
            {
                grid.currentWave = wave;
                grid.tempEnemyAmount = totalEnemies;
                grid.enemyAmount = 999999; // Host controls wave transitions
                ActivateNextWave anw = AnwRef(grid);
                if (anw != null) anw.deadEnemies = deadEnemies;
                if (grid.waveNumberText != null) grid.waveNumberText.text = wave.ToString();
                if (grid.enemiesLeftText != null) grid.enemiesLeftText.text = Mathf.Max(0, totalEnemies - deadEnemies).ToString();
            }
            if (hasAliveList)
            {
                MpRuntime.Instance?.Enemies?.ReconcileCyberGrindWaveEnemies(wave, _recvAliveIds);
            }
        }

        private void OnTriggerReceived(byte fromPeer, NetReader r)
        {
            if (!_session.IsHost) return;
            EndlessGrid grid = MonoSingleton<EndlessGrid>.Instance;
            if (grid != null && grid.currentWave == 0)
            {
                NextWaveMethod?.Invoke(grid, null);
            }
        }
    }

    [HarmonyPatch(typeof(EndlessGrid), "NextWave")]
    internal static class Patch_EndlessGrid_NextWave
    {
        private static bool Prefix()
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return true;
            return MpRuntime.Instance.Session.IsHost;
        }

        private static void Postfix(EndlessGrid __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost)
                return;
            MpRuntime.Instance.CyberGrind.HostBroadcastWave(__instance);
        }
    }

    [HarmonyPatch(typeof(EndlessGrid), "LoadPattern")]
    internal static class Patch_EndlessGrid_LoadPattern
    {
        private static void Postfix(EndlessGrid __instance, ArenaPattern pattern)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost)
                return;
            MpRuntime.Instance.CyberGrind.HostBroadcastPattern(__instance, pattern);
        }
    }

    [HarmonyPatch(typeof(EndlessGrid), "GetEnemies")]
    internal static class Patch_EndlessGrid_GetEnemies
    {
        private static bool Prefix(EndlessGrid __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || MpRuntime.Instance.Session.IsHost)
                return true;

            // On Client: rebuild NavMesh & jump links for the synced pattern, then skip local random enemy generation!
            try
            {
                __instance.nms?.BuildNavMesh();
                CyberGrindSync.NvmHlprRef(__instance)?.GenerateLinks(__instance.cubes);
                __instance.enemyAmount = 999999;
                MpRuntime.Instance?.Enemies?.OnClientCyberGrindGridSettled();
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[CyberGrind] Client NavMesh rebuild warning: {ex.Message}");
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(EndlessGrid), "SpawnOnGrid")]
    internal static class Patch_EndlessGrid_SpawnOnGrid
    {
        private static bool Prefix(bool enemy)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return true;
            if (!MpRuntime.Instance.Session.IsHost && enemy)
                return false;
            return true;
        }

        private static void Postfix(EndlessGrid __instance, GameObject obj, bool enemy, GameObject __result, bool radiant)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost)
                return;
            if (!enemy || __result == null) return;
            EnemyIdentifier eid = __result.GetComponentInChildren<EnemyIdentifier>(true);
            if (eid != null)
            {
                uint netId = MpRuntime.Instance.Enemies.ForceAssignDynamicIdForHost(eid);
                string prefabName = obj != null ? StablePathId.CleanName(obj.name) : StablePathId.CleanName(__result.name);
                MpRuntime.Instance.Enemies.BroadcastEnemySpawn(
                    eid, netId, __result.transform.position, __result.transform.rotation,
                    radiant, eid.puppet, eid.sandified, prefabName, isCyberGrind: true, activeSelf: __result.activeSelf, spawnWave: __instance.currentWave);
            }
        }
    }

    [HarmonyPatch(typeof(EndlessGrid), "OnTriggerEnter")]
    internal static class Patch_EndlessGrid_OnTriggerEnter
    {
        private static void Postfix(EndlessGrid __instance, Collider other)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsClient) return;
            if (other != null && other.CompareTag("Player") && __instance.currentWave == 0)
            {
                MpRuntime.Instance.CyberGrind.TriggerWaveFromAnyPlayer(__instance);
            }
        }
    }

    [HarmonyPatch(typeof(EndlessGrid), "OneDone")]
    internal static class Patch_EndlessGrid_OneDone
    {
        // On Client, Host's EnemySpawn packets for the new wave can arrive before the Client's cubes finish rising.
        // Vanilla OneDone() destroys everything in spawnedEnemies when incompleteBlocks hits 0; protect live Host-synced enemies!
        private static void Prefix(EndlessGrid __instance, out List<GameObject> __state)
        {
            __state = null;
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || MpRuntime.Instance.Session.IsHost)
                return;
            List<GameObject> spawned = CyberGrindSync.SpawnedEnemiesRef(__instance);
            if (spawned != null && spawned.Count > 0)
            {
                var enemies = MpRuntime.Instance.Enemies;
                int curWave = __instance.currentWave;
                for (int i = 0; i < spawned.Count; i++)
                {
                    GameObject go = spawned[i];
                    if (go == null) continue;
                    EnemyIdentifier eid = go.GetComponentInChildren<EnemyIdentifier>(true);
                    if (eid == null || eid.dead) continue;
                    if (enemies != null && enemies.ByEid.TryGetValue(eid, out var st) && st.SpawnWave > 0 && st.SpawnWave < curWave)
                        continue;
                    if (__state == null) __state = new List<GameObject>();
                    __state.Add(go);
                }
                spawned.Clear();
            }
        }

        private static void Postfix(EndlessGrid __instance, List<GameObject> __state)
        {
            if (__state == null || __state.Count == 0) return;
            List<GameObject> spawned = CyberGrindSync.SpawnedEnemiesRef(__instance);
            if (spawned == null) return;
            for (int i = 0; i < __state.Count; i++)
            {
                GameObject go = __state[i];
                if (go != null && !spawned.Contains(go))
                {
                    spawned.Add(go);
                }
            }
        }
    }
}
