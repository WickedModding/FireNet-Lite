using System;
using System.Collections.Generic;
using System.Text;
using Train;
using UnityEngine;

namespace UltrakillFullMP.Core
{
    public static class StablePathId
    {
        private const ulong FnvOffset = 14695981039346656037UL;
        private const ulong FnvPrime = 1099511628211UL;

        private sealed class SiblingTable
        {
            public int ChildCount;
            public int TemplateVersion;
            public readonly Dictionary<Transform, int> Indices = new Dictionary<Transform, int>(32);
        }

        private static readonly HashSet<GameObject> CheckpointTemplates = new HashSet<GameObject>();
        private static readonly Dictionary<Transform, (Transform Parent, string Path)> PathCache = new Dictionary<Transform, (Transform, string)>(512);
        private static readonly Dictionary<Transform, SiblingTable> SiblingCache = new Dictionary<Transform, SiblingTable>(64);
        private static readonly Dictionary<string, int> SiblingCountScratch = new Dictionary<string, int>(64, StringComparer.Ordinal);
        private static readonly Dictionary<string, int> SiblingTplCountScratch = new Dictionary<string, int>(16, StringComparer.Ordinal);
        private static readonly List<Transform> AncestorScratch = new List<Transform>(32);
        private static readonly List<string> PathParts = new List<string>(16);
        private static readonly List<Component> SameTypeScratch = new List<Component>(4);
        private static readonly StringBuilder PathSb = new StringBuilder(128);
        private static bool _templatesInitialized;
        private static int _templateVersion;

        public static void ClearPathCache()
        {
            PathCache.Clear();
            SiblingCache.Clear();
        }

        public static void InvalidateCheckpointTemplates()
        {
            CheckpointTemplates.Clear();
            PathCache.Clear();
            SiblingCache.Clear();
            _templatesInitialized = false;
            _templateVersion++;
        }

        public static void AddCheckpointTemplates(CheckPoint cp)
        {
            if (cp == null || cp.defaultRooms == null) return;
            _templatesInitialized = true;
            bool added = false;
            for (int j = 0; j < cp.defaultRooms.Count; j++)
            {
                GameObject room = cp.defaultRooms[j];
                if (room != null && CheckpointTemplates.Add(room)) added = true;
            }
            if (added)
            {
                _templateVersion++;
                PathCache.Clear();
                SiblingCache.Clear();
            }
        }

        public static void AddCheckpointTemplate(GameObject room)
        {
            if (room == null) return;
            _templatesInitialized = true;
            if (CheckpointTemplates.Add(room))
            {
                _templateVersion++;
                PathCache.Clear();
                SiblingCache.Clear();
            }
        }

        public static void RefreshCheckpointTemplates(bool force = false)
        {
            if (!force && _templatesInitialized) return;
            _templatesInitialized = true;
            CheckpointTemplates.Clear();
            PathCache.Clear();
            SiblingCache.Clear();
            _templateVersion++;
            CheckPoint[] cps = UnityEngine.Object.FindObjectsOfType<CheckPoint>(true);
            for (int i = 0; i < cps.Length; i++)
            {
                CheckPoint cp = cps[i];
                if (cp == null || cp.defaultRooms == null)
                    continue;
                for (int j = 0; j < cp.defaultRooms.Count; j++)
                {
                    GameObject room = cp.defaultRooms[j];
                    if (room != null) CheckpointTemplates.Add(room);
                }
            }
        }

        public static bool IsInCheckpointTemplate(Transform t)
        {
            if (t == null) return false;
            if (!_templatesInitialized) RefreshCheckpointTemplates(false);
            if (CheckpointTemplates.Count == 0) return false;
            Transform cur = t;
            int safety = 0;
            while (cur != null && safety++ < 64)
            {
                if (CheckpointTemplates.Contains(cur.gameObject))
                    return true;
                cur = cur.parent;
            }
            return false;
        }

        public static ulong HashString(string s, ulong hash = FnvOffset)
        {
            if (string.IsNullOrEmpty(s)) return hash;
            for (int i = 0; i < s.Length; i++)
            {
                hash ^= s[i];
                hash *= FnvPrime;
            }
            return hash;
        }

        public static ulong HashInt(int v, ulong hash)
        {
            unchecked
            {
                uint u = (uint)v;
                hash ^= u & 0xFF; hash *= FnvPrime;
                hash ^= (u >> 8) & 0xFF; hash *= FnvPrime;
                hash ^= (u >> 16) & 0xFF; hash *= FnvPrime;
                hash ^= (u >> 24) & 0xFF; hash *= FnvPrime;
                return hash;
            }
        }

        public static string CleanName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            int idx = name.IndexOf("(Clone)", StringComparison.Ordinal);
            if (idx >= 0) return name.Remove(idx, 7).Trim();
            if (!char.IsWhiteSpace(name[0]) && !char.IsWhiteSpace(name[name.Length - 1]))
                return name;
            return name.Trim();
        }

        private static bool CleanNameEquals(string rawName, string cleanTarget)
        {
            if (string.IsNullOrEmpty(rawName)) return string.IsNullOrEmpty(cleanTarget);
            if (rawName.Length == cleanTarget.Length && string.Equals(rawName, cleanTarget, StringComparison.Ordinal))
                return true;
            if (!char.IsWhiteSpace(rawName[0]) && !char.IsWhiteSpace(rawName[rawName.Length - 1]) &&
                rawName.IndexOf("(Clone)", StringComparison.Ordinal) < 0)
                return false;
            return string.Equals(CleanName(rawName), cleanTarget, StringComparison.Ordinal);
        }

        private static int GetSameNameSiblingIndex(Transform parent, Transform node, string cname, bool hasTemplates)
        {
            int childCount = parent.childCount;
            if (childCount <= 8)
            {
                int same = 0;
                bool curIsTemplate = hasTemplates && CheckpointTemplates.Contains(node.gameObject);
                int sibIdx = node.GetSiblingIndex();
                for (int i = 0; i < sibIdx; i++)
                {
                    Transform sibling = parent.GetChild(i);
                    if (hasTemplates)
                    {
                        bool sibIsTemplate = CheckpointTemplates.Contains(sibling.gameObject);
                        if (sibIsTemplate != curIsTemplate) continue;
                    }
                    if (CleanNameEquals(sibling.name, cname)) same++;
                }
                return same;
            }

            if (!SiblingCache.TryGetValue(parent, out SiblingTable table) ||
                table.ChildCount != childCount ||
                table.TemplateVersion != _templateVersion)
            {
                if (table == null)
                {
                    if (SiblingCache.Count >= 512) SiblingCache.Clear();
                    table = new SiblingTable();
                    SiblingCache[parent] = table;
                }
                else
                {
                    table.Indices.Clear();
                }
                table.ChildCount = childCount;
                table.TemplateVersion = _templateVersion;
                SiblingCountScratch.Clear();
                SiblingTplCountScratch.Clear();
                for (int i = 0; i < childCount; i++)
                {
                    Transform ch = parent.GetChild(i);
                    string cn = CleanName(ch.name);
                    bool isTpl = hasTemplates && CheckpointTemplates.Contains(ch.gameObject);
                    var counts = isTpl ? SiblingTplCountScratch : SiblingCountScratch;
                    counts.TryGetValue(cn, out int curIdx);
                    table.Indices[ch] = curIdx;
                    counts[cn] = curIdx + 1;
                }
            }
            return table.Indices.TryGetValue(node, out int idx) ? idx : 0;
        }

        public static string GetHierarchyPath(Transform t)
        {
            if (t == null) return "";
            if (!_templatesInitialized) RefreshCheckpointTemplates(false);
            if (PathCache.TryGetValue(t, out var hit) && hit.Parent == t.parent)
                return hit.Path;

            AncestorScratch.Clear();
            Transform cur = t;
            string basePath = null;
            int safety = 0;
            while (cur != null && safety++ < 64)
            {
                if (PathCache.TryGetValue(cur, out var cached) && cached.Parent == cur.parent)
                {
                    basePath = cached.Path;
                    break;
                }
                AncestorScratch.Add(cur);
                cur = cur.parent;
            }

            bool hasTemplates = CheckpointTemplates.Count > 0;
            string currentPath = basePath;
            for (int a = AncestorScratch.Count - 1; a >= 0; a--)
            {
                Transform node = AncestorScratch[a];
                string cname = CleanName(node.name);
                int sameNameIndex = 0;
                Transform parent = node.parent;
                if (parent != null)
                {
                    sameNameIndex = GetSameNameSiblingIndex(parent, node, cname, hasTemplates);
                }
                PathSb.Length = 0;
                if (!string.IsNullOrEmpty(currentPath))
                {
                    PathSb.Append(currentPath);
                    PathSb.Append('/');
                }
                PathSb.Append(cname);
                if (sameNameIndex > 0)
                {
                    PathSb.Append('#');
                    PathSb.Append(sameNameIndex);
                }
                currentPath = PathSb.ToString();
                if (PathCache.Count < 16384)
                {
                    PathCache[node] = (parent, currentPath);
                }
            }
            return currentPath ?? "";
        }

        public static string GetRelativePath(Transform root, Transform child)
        {
            if (root == null || child == null || root == child) return "";
            if (!child.IsChildOf(root)) return "";
            PathParts.Clear();
            Transform cur = child;
            int safety = 0;
            while (cur != null && cur != root && safety++ < 64)
            {
                string cname = CleanName(cur.name);
                int idx = 0;
                Transform parent = cur.parent;
                if (parent != null)
                {
                    int sibIdx = cur.GetSiblingIndex();
                    for (int i = 0; i < sibIdx; i++)
                    {
                        Transform sib = parent.GetChild(i);
                        if (CleanNameEquals(sib.name, cname)) idx++;
                    }
                }
                PathParts.Add(idx > 0 ? $"{cname}#{idx}" : cname);
                cur = parent;
            }
            if (cur != root) return "";
            PathSb.Length = 0;
            for (int i = PathParts.Count - 1; i >= 0; i--)
            {
                if (PathSb.Length > 0) PathSb.Append('/');
                PathSb.Append(PathParts[i]);
            }
            return PathSb.ToString();
        }

        public static Transform FindByRelativePath(Transform root, string relPath)
        {
            if (root == null) return null;
            if (string.IsNullOrEmpty(relPath)) return root;
            Transform cur = root;
            int len = relPath.Length;
            int start = 0;
            while (start < len)
            {
                int slash = relPath.IndexOf('/', start);
                int end = slash >= 0 ? slash : len;
                int segLen = end - start;
                if (segLen > 0)
                {
                    int hash = relPath.LastIndexOf('#', end - 1, segLen);
                    string name;
                    int wantIdx = 0;
                    if (hash >= start)
                    {
                        name = relPath.Substring(start, hash - start);
                        for (int k = hash + 1; k < end; k++)
                        {
                            char ch = relPath[k];
                            if (ch >= '0' && ch <= '9') wantIdx = wantIdx * 10 + (ch - '0');
                            else { wantIdx = 0; break; }
                        }
                    }
                    else
                    {
                        name = (start == 0 && end == len) ? relPath : relPath.Substring(start, segLen);
                    }
                    Transform next = null;
                    int cc = cur.childCount;
                    for (int i = 0; i < cc; i++)
                    {
                        Transform ch = cur.GetChild(i);
                        if (CleanNameEquals(ch.name, name) && wantIdx-- == 0)
                        {
                            next = ch;
                            break;
                        }
                    }
                    if (next == null) return root;
                    cur = next;
                }
                start = slash >= 0 ? slash + 1 : len;
            }
            return cur;
        }

        public static ulong Compute(Component comp)
        {
            if (comp == null) return 0UL;
            Type t = comp.GetType();
            string tag = t.Name;
            if (t == typeof(ActivateNextWave) || t == typeof(ActivateNextWaveHP) || t == typeof(ObjectActivator) || t == typeof(CutsceneSkip))
            {
                SameTypeScratch.Clear();
                comp.GetComponents(t, SameTypeScratch);
                if (SameTypeScratch.Count > 1)
                {
                    int idx = SameTypeScratch.IndexOf(comp);
                    if (idx >= 0) tag = tag + "#" + idx;
                }
            }
            return Compute(comp.transform, tag);
        }

        public static ulong Compute(GameObject go, string typeTag = "GO")
        {
            if (go == null) return 0UL;
            return Compute(go.transform, typeTag);
        }

        public static ulong Compute(Transform t, string typeTag = "")
        {
            if (t == null) return 0UL;
            string path = GetHierarchyPath(t);
            ulong h = HashString(typeTag, FnvOffset);
            h = HashString("|", h);
            h = HashString(path, h);
            return h == 0UL ? 1UL : h;
        }

        public static ulong ComputeSpatialFallback(Transform t, string typeTag)
        {
            if (t == null) return 0UL;
            Vector3 p = t.position;
            ulong h = HashString(typeTag, FnvOffset);
            h = HashString("@", h);
            h = HashInt(Mathf.RoundToInt(p.x * 2f), h);
            h = HashInt(Mathf.RoundToInt(p.y * 2f), h);
            h = HashInt(Mathf.RoundToInt(p.z * 2f), h);
            return h == 0UL ? 1UL : h;
        }

        public static uint ComputeEnemyId(EnemyIdentifier eid)
        {
            ulong h = Compute(eid.transform, "EID_" + (int)eid.enemyType);
            uint id = (uint)(h ^ (h >> 32));
            // Reserve high bit (>= 0x80000000u) for host-assigned dynamic enemies.
            id &= 0x7FFFFFFFu;
            return id == 0u ? 1u : id;
        }
    }

    public sealed class SceneRegistry
    {
        public readonly Dictionary<ulong, Door> Doors = new Dictionary<ulong, Door>();
        public readonly Dictionary<ulong, ActivateArena> Arenas = new Dictionary<ulong, ActivateArena>();
        public readonly Dictionary<ulong, ActivateNextWave> Waves = new Dictionary<ulong, ActivateNextWave>();
        public readonly Dictionary<ulong, ObjectActivator> Activators = new Dictionary<ulong, ObjectActivator>();
        public readonly Dictionary<ulong, CheckPoint> CheckPoints = new Dictionary<ulong, CheckPoint>();
        public readonly Dictionary<ulong, ItemPlaceZone> Pedestals = new Dictionary<ulong, ItemPlaceZone>();
        public readonly Dictionary<ulong, ItemIdentifier> Items = new Dictionary<ulong, ItemIdentifier>();
        public readonly Dictionary<ulong, Breakable> Breakables = new Dictionary<ulong, Breakable>();
        public readonly Dictionary<ulong, Glass> Glasses = new Dictionary<ulong, Glass>();
        public readonly Dictionary<ulong, Bonus> Bonuses = new Dictionary<ulong, Bonus>();
        public readonly Dictionary<ulong, BloodFiller> BloodFillers = new Dictionary<ulong, BloodFiller>();
        public readonly Dictionary<ulong, Tram> Trams = new Dictionary<ulong, Tram>();
        public readonly Dictionary<ulong, TramControl> TramControls = new Dictionary<ulong, TramControl>();
        public readonly Dictionary<ulong, Train.TrainTrackPoint> TrackPoints = new Dictionary<ulong, Train.TrainTrackPoint>();
        public readonly Dictionary<ulong, BloodAbsorber> BloodAbsorbers = new Dictionary<ulong, BloodAbsorber>();
        public readonly Dictionary<ulong, Countdown> Countdowns = new Dictionary<ulong, Countdown>();
        public readonly Dictionary<ulong, HookPoint> HookPoints = new Dictionary<ulong, HookPoint>();
        public readonly Dictionary<ulong, Elevator> Elevators = new Dictionary<ulong, Elevator>();
        public readonly Dictionary<ulong, LimboSwitch> LimboSwitches = new Dictionary<ulong, LimboSwitch>();
        public readonly Dictionary<ulong, CutsceneSkip> CutsceneSkips = new Dictionary<ulong, CutsceneSkip>();
        public readonly Dictionary<ulong, ActivateNextWaveHP> WaveHps = new Dictionary<ulong, ActivateNextWaveHP>();
        public readonly Dictionary<ulong, PuzzleController> Puzzles = new Dictionary<ulong, PuzzleController>();

        private readonly Dictionary<object, ulong> _reverse = new Dictionary<object, ulong>();
        private readonly HashSet<Type> _indexedTypes = new HashSet<Type>();
        private readonly Dictionary<Type, float> _lastTypeScanAt = new Dictionary<Type, float>();
        private readonly Dictionary<KeyValuePair<Type, ulong>, float> _missingIds = new Dictionary<KeyValuePair<Type, ulong>, float>();
        private readonly List<ulong> _pruneKeys = new List<ulong>(64);
        private float _rebuiltAt;
        private float _lastCustomRescanAt = -100f;

        public int RoomGeneration { get; set; }

        public void Clear()
        {
            Doors.Clear();
            Arenas.Clear();
            Waves.Clear();
            Activators.Clear();
            CheckPoints.Clear();
            Pedestals.Clear();
            Items.Clear();
            Breakables.Clear();
            Glasses.Clear();
            Bonuses.Clear();
            BloodFillers.Clear();
            Trams.Clear();
            TramControls.Clear();
            TrackPoints.Clear();
            BloodAbsorbers.Clear();
            Countdowns.Clear();
            HookPoints.Clear();
            Elevators.Clear();
            LimboSwitches.Clear();
            CutsceneSkips.Clear();
            WaveHps.Clear();
            Puzzles.Clear();
            _reverse.Clear();
            _indexedTypes.Clear();
            _lastTypeScanAt.Clear();
            _missingIds.Clear();
            StablePathId.ClearPathCache();
        }

        public void ClearMissingCache()
        {
            _lastTypeScanAt.Clear();
            _missingIds.Clear();
        }

        public void Rebuild(string sceneName = null)
        {
            Clear();
            // Index level-flow & world-object types ONCE on Frame 1 (after initial CheckPoint.Start() has created
            // defaultRooms/newRooms, still behind the level fade-in) using O(N) SiblingCache + zero-alloc GetComponents,
            // so opening doors, breaking glass, grabbing orbs, or riding elevators mid-combat NEVER causes a 20-90ms
            // FindObjectsOfType hitch on huge maps (7-3, 7-2, 5-4, 8-4).
            string scene = !string.IsNullOrEmpty(sceneName)
                ? sceneName
                : UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (Net.SessionManager.IsNonLevelSceneName(scene)) return;
            _rebuiltAt = Time.realtimeSinceStartup;
            _lastCustomRescanAt = -100f;
            IndexAll(Doors);
            IndexAll(Activators);
            IndexAll(CheckPoints);
            IndexAll(Arenas);
            IndexAll(Waves);
            IndexAll(WaveHps);
            IndexAll(Breakables);
            IndexAll(Glasses);
            IndexAll(Bonuses);
            IndexAll(Items);
            IndexAll(Pedestals);
            IndexAll(BloodFillers);
            IndexAll(Trams);
            IndexAll(TramControls);
            IndexAll(TrackPoints);
            IndexAll(Countdowns);
            IndexAll(HookPoints);
            IndexAll(Elevators);
            IndexAll(LimboSwitches);
            IndexAll(CutsceneSkips);
            IndexAll(Puzzles);
            if (scene == "Level 7-S")
            {
                IndexAll(BloodAbsorbers);
            }
        }

        public void PruneTemplates()
        {
            StablePathId.ClearPathCache();
            PruneMap(Doors);
            PruneMap(Arenas);
            PruneMap(Waves);
            PruneMap(Activators);
            PruneMap(CheckPoints);
            PruneMap(Pedestals);
            PruneMap(Items);
            PruneMap(Breakables);
            PruneMap(Glasses);
            PruneMap(Bonuses);
            PruneMap(BloodFillers);
            PruneMap(Trams);
            PruneMap(TramControls);
            PruneMap(TrackPoints);
            PruneMap(BloodAbsorbers);
            PruneMap(Countdowns);
            PruneMap(HookPoints);
            PruneMap(Elevators);
            PruneMap(LimboSwitches);
            PruneMap(CutsceneSkips);
            PruneMap(WaveHps);
            PruneMap(Puzzles);
        }

        public void RefreshRespawnedRooms(List<GameObject> rooms)
        {
            PruneTemplates();
            ClearMissingCache();
            if (rooms == null || rooms.Count == 0) return;

            for (int r = 0; r < rooms.Count; r++)
            {
                GameObject room = rooms[r];
                if (room == null || StablePathId.IsInCheckpointTemplate(room.transform)) continue;
                IndexRoomIfActive(room, Doors);
                IndexRoomIfActive(room, Arenas);
                IndexRoomIfActive(room, Waves);
                IndexRoomIfActive(room, Activators);
                IndexRoomIfActive(room, CheckPoints);
                IndexRoomIfActive(room, Pedestals);
                IndexRoomIfActive(room, Items);
                IndexRoomIfActive(room, Breakables);
                IndexRoomIfActive(room, Glasses);
                IndexRoomIfActive(room, Bonuses);
                IndexRoomIfActive(room, BloodFillers);
                IndexRoomIfActive(room, Trams);
                IndexRoomIfActive(room, TramControls);
                IndexRoomIfActive(room, TrackPoints);
                IndexRoomIfActive(room, BloodAbsorbers);
                IndexRoomIfActive(room, Countdowns);
                IndexRoomIfActive(room, HookPoints);
                IndexRoomIfActive(room, Elevators);
                IndexRoomIfActive(room, LimboSwitches);
                IndexRoomIfActive(room, CutsceneSkips);
                IndexRoomIfActive(room, WaveHps);
                IndexRoomIfActive(room, Puzzles);
            }
        }

        private void PruneMap<T>(Dictionary<ulong, T> map) where T : Component
        {
            if (map.Count == 0) return;
            _pruneKeys.Clear();
            foreach (var kv in map)
            {
                T c = kv.Value;
                if (c == null || StablePathId.IsInCheckpointTemplate(c.transform))
                {
                    _pruneKeys.Add(kv.Key);
                    if (c != null) _reverse.Remove(c);
                }
            }
            for (int i = 0; i < _pruneKeys.Count; i++)
            {
                map.Remove(_pruneKeys[i]);
            }
        }

        private void IndexRoomIfActive<T>(GameObject room, Dictionary<ulong, T> map) where T : Component
        {
            if (!_indexedTypes.Contains(typeof(T))) return;
            T[] found = room.GetComponentsInChildren<T>(true);
            for (int i = 0; i < found.Length; i++)
            {
                T c = found[i];
                if (c == null || _reverse.ContainsKey(c)) continue;
                if (StablePathId.IsInCheckpointTemplate(c.transform)) continue;
                ulong id = RegisterComponent(map, c);
                if (id != 0UL)
                    _reverse[c] = id;
            }
        }

        private void IndexAll<T>(Dictionary<ulong, T> map) where T : Component
        {
            _indexedTypes.Add(typeof(T));
            T[] found = UnityEngine.Object.FindObjectsOfType<T>(true);
            for (int i = 0; i < found.Length; i++)
            {
                T c = found[i];
                if (c == null) continue;
                // Skip CheckPoint.defaultRooms archived template copies
                if (StablePathId.IsInCheckpointTemplate(c.transform))
                    continue;
                ulong id = RegisterComponent(map, c);
                if (id != 0UL)
                    _reverse[c] = id;
            }
        }

        private static ulong RegisterComponent<T>(Dictionary<ulong, T> map, T c) where T : Component
        {
            ulong id = StablePathId.Compute(c);
            if (!map.ContainsKey(id))
            {
                map[id] = c;
                return id;
            }
            // Disambiguate rare identical paths (e.g., multiple cloned siblings with same name) using quantized pos + salt.
            ulong fb = StablePathId.ComputeSpatialFallback(c.transform, typeof(T).Name);
            for (int salt = 0; salt < 64; salt++)
            {
                ulong cand = fb ^ (ulong)(salt * 2654435761u);
                if (cand == 0UL) cand = 1UL;
                if (!map.ContainsKey(cand))
                {
                    map[cand] = c;
                    return cand;
                }
            }
            return 0UL;
        }

        public bool TryGetRegisteredId(Component c, out ulong id)
        {
            if (c != null && _reverse.TryGetValue(c, out id) && id != 0UL)
                return true;
            id = 0UL;
            return false;
        }

        public ulong GetId(Component c)
        {
            if (c == null) return 0UL;
            if (_reverse.TryGetValue(c, out ulong cached))
                return cached;
            ulong id = StablePathId.Compute(c);
            _reverse[c] = id;
            return id;
        }

        private void IndexMissing<T>(Dictionary<ulong, T> map) where T : Component
        {
            _indexedTypes.Add(typeof(T));
            T[] found = UnityEngine.Object.FindObjectsOfType<T>(true);
            for (int i = 0; i < found.Length; i++)
            {
                T c = found[i];
                if (c == null || _reverse.ContainsKey(c)) continue;
                if (StablePathId.IsInCheckpointTemplate(c.transform)) continue;
                ulong id = RegisterComponent(map, c);
                if (id != 0UL)
                    _reverse[c] = id;
            }
        }

        public T Resolve<T>(Dictionary<ulong, T> map, ulong id) where T : Component
        {
            if (id == 0UL) return null;
            if (map.TryGetValue(id, out T c) && c != null && !StablePathId.IsInCheckpointTemplate(c.transform))
                return c;

            // If CheckPoint.Start() / InheritRoom() just instantiated newRooms on this frame, index ONLY those rooms (<0.5ms)
            MpRuntime.Instance?.FlushPendingCheckpointRoomsIfNeeded();
            if (map.TryGetValue(id, out c) && c != null && !StablePathId.IsInCheckpointTemplate(c.transform))
                return c;

            if (!_indexedTypes.Contains(typeof(T)))
            {
                map.Clear();
                IndexAll(map);
                if (map.TryGetValue(id, out c) && c != null)
                    return c;
            }

            // In AngryLevelLoader custom levels (or when late CheckPoint/scripts instantiate new rooms/arenas/doors
            // after Frame 1), allow a throttled incremental rescan (at most once per 3.0s per type) so dynamically
            // spawned arenas, waves, checkpoints, doors, and activators never fail to resolve!
            if (SceneHelper.IsPlayingCustom || Sync.World.AngryLevelBridge.IsInCustomLevel())
            {
                float now = Time.realtimeSinceStartup;
                Type t = typeof(T);
                if (now - _rebuiltAt >= 1.5f && now - _lastCustomRescanAt >= 4.0f &&
                    (!_lastTypeScanAt.TryGetValue(t, out float lastAt) || now - lastAt >= 5.0f))
                {
                    _lastCustomRescanAt = now;
                    _lastTypeScanAt[t] = now;
                    StablePathId.RefreshCheckpointTemplates(true);
                    PruneMap(map);
                    IndexMissing(map);
                    if (map.TryGetValue(id, out c) && c != null && !StablePathId.IsInCheckpointTemplate(c.transform))
                        return c;
                }
            }

            return null;
        }
    }
}
