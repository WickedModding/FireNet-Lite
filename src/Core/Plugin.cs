using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Combat;
using UltrakillFullMP.Sync.Enemies;
using UltrakillFullMP.Sync.Modes;
using UltrakillFullMP.Sync.Players;
using UltrakillFullMP.Sync.World;
using UltrakillFullMP.Test;
using UltrakillFullMP.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UltrakillFullMP.Core
{
    public sealed class CliOptions
    {
        public string Role;
        public int Port = NetConstants.DefaultGamePort;
        public string ConnectAddr;
        public string Name;
        public float LagMs;
        public float JitterMs;
        public float LossPct;
        public float ReorderPct;
        public string TestScenario;
        public string ReportPath;
        public string ThunderstoreIndexUrl;
        public int[] WindowPos; // x, y, w, h
    }

    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency("com.eternalUnion.angryLevelLoader", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.pampers228.firenet";
        public const string PluginName = "FireNet";
        public const string PluginVersion = "1.0.0";

        public static ManualLogSource Log;
        public static ModConfig ModCfg;
        public static CliOptions Cli = new CliOptions();
        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;
            PlatformDetector.DetectAndLog();
            ModCfg = new ModConfig(Config);
            ParseCliArgs();
            InstanceIsolation.DetectMultiProcess();

            _harmony = new Harmony(PluginGuid);
            _harmony.PatchAll();
            AngryLevelBridge.TryInit(_harmony);

            GameObject root = new GameObject("FireNet_Runtime");
            DontDestroyOnLoad(root);
            root.hideFlags = HideFlags.HideAndDontSave;
            MpRuntime runtime = root.AddComponent<MpRuntime>();
            runtime.Initialize();

            Log.LogInfo($"FireNet v{PluginVersion} loaded (role={Cli.Role ?? "none"}, scenario={Cli.TestScenario ?? "none"}, multiProc={InstanceIsolation.IsSecondaryProcess})");
        }

        private void ParseCliArgs()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string next = i + 1 < args.Length ? args[i + 1] : null;
                switch (a)
                {
                    case "--ukmp-role":
                        if (next != null) { Cli.Role = next.ToLowerInvariant(); i++; }
                        break;
                    case "--ukmp-port":
                        if (next != null && int.TryParse(next, out int p)) { Cli.Port = p; i++; }
                        break;
                    case "--ukmp-connect":
                        if (next != null) { Cli.ConnectAddr = next; i++; }
                        break;
                    case "--ukmp-name":
                        if (next != null) { Cli.Name = next; i++; }
                        break;
                    case "--ukmp-prefs":
                        if (next != null) { InstanceIsolation.OverridePrefsDir = next; i++; }
                        break;
                    case "--ukmp-saves":
                        if (next != null) { InstanceIsolation.OverrideSavesDir = next; i++; }
                        break;
                    case "--ukmp-no-steam":
                        InstanceIsolation.ForceNoSteam = true;
                        break;
                    case "--ukmp-lag-ms":
                        if (next != null && float.TryParse(next, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float lm)) { Cli.LagMs = lm; i++; }
                        break;
                    case "--ukmp-jitter-ms":
                        if (next != null && float.TryParse(next, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float jm)) { Cli.JitterMs = jm; i++; }
                        break;
                    case "--ukmp-loss-pct":
                        if (next != null && float.TryParse(next, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float lp)) { Cli.LossPct = lp; i++; }
                        break;
                    case "--ukmp-reorder-pct":
                        if (next != null && float.TryParse(next, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float rp)) { Cli.ReorderPct = rp; i++; }
                        break;
                    case "--ukmp-test-scenario":
                        if (next != null) { Cli.TestScenario = next; i++; }
                        break;
                    case "--ukmp-report":
                        if (next != null) { Cli.ReportPath = next; i++; }
                        break;
                    case "--ukmp-thunderstore-url":
                        if (next != null) { Cli.ThunderstoreIndexUrl = next; i++; }
                        break;
                    case "--ukmp-window-pos":
                        if (next != null)
                        {
                            string[] parts = next.Split(',');
                            if (parts.Length == 4 &&
                                int.TryParse(parts[0], out int wx) &&
                                int.TryParse(parts[1], out int wy) &&
                                int.TryParse(parts[2], out int ww) &&
                                int.TryParse(parts[3], out int wh))
                            {
                                Cli.WindowPos = new[] { wx, wy, ww, wh };
                            }
                            i++;
                        }
                        break;
                }
            }
        }
    }

    public sealed class MpRuntime : MonoBehaviour
    {
        public static MpRuntime Instance { get; private set; }

        public SessionManager Session;
        public SceneRegistry Registry;
        public PlayerSyncManager Players;
        public AvatarSyncManager Avatars;
        public VoiceChatManager Voice;
        public DeathSpectateSync DeathSync;
        public EnemySyncManager Enemies;
        public BossSyncManager Bosses;
        public WeaponSyncManager Weapons;
        public PvpSyncManager Pvp;
        public CoinSyncManager Coins;
        public ProjectileSyncManager Projectiles;
        public StyleAndStatsSync StatsSync;
        public LevelSyncManager Levels;
        public DoorAndArenaSync Doors;
        public CheckpointSync CheckpointSync;
        public WorldObjectsSync WorldObjects;
        public CyberGrindSync CyberGrind;
        public SandboxSync Sandbox;
        public SecretLevelsSync Secrets;
        public CutsceneSkipSync CutsceneSkip;
        public MultiplayerUI UI;
        public HostCommandManager Commands;
        public TeammateHudMarkers Markers;
        public AutoTestController AutoTest;

        private bool _windowPositioned;
        private bool _checkpointLayoutDirty;
        private bool _templatesPruneDirty;
        private bool _needsPostStartSceneIndex;
        private bool _needsInitialSceneIndex;
        private readonly List<GameObject> _pendingCheckpointNewRooms = new List<GameObject>(16);
        public int CaughtExceptions { get; private set; }

        public void MarkCheckpointLayoutDirty()
        {
            _checkpointLayoutDirty = true;
        }

        public void MarkTemplatesPruneDirty()
        {
            if (Session == null || !Session.IsActive) return;
            _templatesPruneDirty = true;
        }

        public void QueueCheckpointNewRooms(List<GameObject> newRooms)
        {
            if (Session == null || !Session.IsActive) return;
            _templatesPruneDirty = true;
            if (newRooms == null || newRooms.Count == 0) return;
            for (int i = 0; i < newRooms.Count; i++)
            {
                GameObject room = newRooms[i];
                if (room != null && !_pendingCheckpointNewRooms.Contains(room))
                    _pendingCheckpointNewRooms.Add(room);
            }
        }

        public void QueueCheckpointNewRoom(GameObject newRoom)
        {
            if (Session == null || !Session.IsActive) return;
            _templatesPruneDirty = true;
            if (newRoom != null && !_pendingCheckpointNewRooms.Contains(newRoom))
                _pendingCheckpointNewRooms.Add(newRoom);
        }

        public void FlushPendingCheckpointRoomsIfNeeded()
        {
            if (!_templatesPruneDirty || _needsPostStartSceneIndex || _checkpointLayoutDirty) return;
            _templatesPruneDirty = false;
            if (Session == null || !Session.IsActive)
            {
                _pendingCheckpointNewRooms.Clear();
                return;
            }
            long t0 = PerfProfiler.NowTicks();
            long e0 = PerfProfiler.NowExternalTicks();
            if (_pendingCheckpointNewRooms.Count > 0)
            {
                Registry.RefreshRespawnedRooms(_pendingCheckpointNewRooms);
                Enemies.IndexRoomEnemies(_pendingCheckpointNewRooms);
                _pendingCheckpointNewRooms.Clear();
            }
            else
            {
                Registry.PruneTemplates();
                Enemies.PruneTemplateEnemies();
            }
            PerfProfiler.RecordSection("Layout", t0, e0);
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        public void Initialize()
        {
            Instance = this;
            Session = new SessionManager();
            Registry = new SceneRegistry();
            Players = new PlayerSyncManager(Session);
            Avatars = new AvatarSyncManager(Session);
            Voice = new VoiceChatManager(Session, Players);
            DeathSync = new DeathSpectateSync(Session, Players);
            Enemies = new EnemySyncManager(Session);
            Bosses = new BossSyncManager(Session);
            Weapons = new WeaponSyncManager(Session);
            Pvp = new PvpSyncManager(Session);
            Coins = new CoinSyncManager(Session);
            Projectiles = new ProjectileSyncManager(Session);
            StatsSync = new StyleAndStatsSync(Session);
            Levels = new LevelSyncManager(Session);
            Doors = new DoorAndArenaSync(Session, Registry);
            CheckpointSync = new CheckpointSync(Session, Registry);
            WorldObjects = new WorldObjectsSync(Session, Registry);
            CyberGrind = new CyberGrindSync(Session);
            Sandbox = new SandboxSync(Session);
            Secrets = new SecretLevelsSync(Session, Registry);
            CutsceneSkip = new CutsceneSkipSync(Session, Registry);
            UI = new MultiplayerUI(Session);
            Commands = new HostCommandManager(Session, UI);
            Markers = new TeammateHudMarkers(Session, Players);

            Application.logMessageReceived += HandleUnityLog;
            SceneManager.sceneLoaded += HandleSceneLoaded;
            Session.OnSessionChanged += HandleSessionChanged;

            // Apply CLI lag simulator settings if provided
            if (Plugin.Cli.LagMs > 0f || Plugin.Cli.JitterMs > 0f || Plugin.Cli.LossPct > 0f || Plugin.Cli.ReorderPct > 0f)
            {
                Session.Transport.LagSimulator.ConfigureAddedRtt(Plugin.Cli.LagMs, Plugin.Cli.JitterMs, Plugin.Cli.LossPct, Plugin.Cli.ReorderPct, 0f);
                Plugin.Log?.LogInfo($"[LagSim] Enabled from CLI: RTT+{Plugin.Cli.LagMs}ms Jitter={Plugin.Cli.JitterMs}ms Loss={Plugin.Cli.LossPct}% Reorder={Plugin.Cli.ReorderPct}%");
            }
            else if (Plugin.ModCfg != null && (Plugin.ModCfg.DefaultLagMs.Value > 0f || Plugin.ModCfg.DefaultLossPct.Value > 0f))
            {
                Session.Transport.LagSimulator.ConfigureAddedRtt(Plugin.ModCfg.DefaultLagMs.Value, Plugin.ModCfg.DefaultJitterMs.Value, Plugin.ModCfg.DefaultLossPct.Value);
            }

            if (!string.IsNullOrEmpty(Plugin.Cli.TestScenario))
            {
                Application.runInBackground = true;
                AutoTest = new AutoTestController(this, Plugin.Cli);
            }
            else if (Plugin.Cli.Role == "host")
            {
                Session.StartHost(Plugin.Cli.Port, 8, "ULTRAKILL LAN", Plugin.Cli.Name ?? "Host", new Color32(255, 196, 0, 255), 2);
            }
            else if (Plugin.Cli.Role == "client" && !string.IsNullOrEmpty(Plugin.Cli.ConnectAddr))
            {
                string ip = Plugin.Cli.ConnectAddr;
                int port = Plugin.Cli.Port;
                int colon = ip.LastIndexOf(':');
                if (colon > 0 && int.TryParse(ip.Substring(colon + 1), out int cp))
                {
                    port = cp;
                    ip = ip.Substring(0, colon);
                }
                Session.StartClient(ip, port, Plugin.Cli.Name ?? "Client", new Color32(0, 212, 255, 255));
            }
        }

        private int _loggedUnityExcs;

        private void HandleUnityLog(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Exception)
            {
                if ((!string.IsNullOrEmpty(stackTrace) && stackTrace.Contains("UltrakillFullMP")) ||
                    (condition != null && condition.Contains("UltrakillFullMP")))
                {
                    CaughtExceptions++;
                    if (_loggedUnityExcs < 5)
                    {
                        _loggedUnityExcs++;
                        Plugin.Log?.LogWarning($"[UnityExc #{CaughtExceptions}] {condition}\n{stackTrace}");
                    }
                }
            }
        }

        private void HandleSessionChanged()
        {
            if (Session != null && Session.IsActive && _needsInitialSceneIndex)
            {
                _needsInitialSceneIndex = false;
                try
                {
                    Registry.Rebuild();
                    Enemies.ScanSceneEnemies();
                }
                catch (Exception ex)
                {
                    CaughtExceptions++;
                    Plugin.Log?.LogError($"[MpRuntime] Deferred scene index error: {ex}");
                }
            }
        }

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            try
            {
                if (mode == LoadSceneMode.Additive)
                {
                    MarkCheckpointLayoutDirty();
                    return;
                }
                _checkpointLayoutDirty = false;
                _templatesPruneDirty = false;
                _pendingCheckpointNewRooms.Clear();
                StablePathId.InvalidateCheckpointTemplates();
                Registry.Clear();
                bool isLevel = !SessionManager.IsNonLevelSceneName(scene.name);
                if (isLevel && Session.IsActive)
                {
                    _needsInitialSceneIndex = false;
                    // Defer initial Registry.Rebuild + Enemy scan by 1 frame so all initial CheckPoint.Start()
                    // calls finish cloning defaultRooms -> newRooms first (zero template churn, 100% accurate IDs).
                    _needsPostStartSceneIndex = true;
                }
                else
                {
                    _needsPostStartSceneIndex = false;
                    _needsInitialSceneIndex = isLevel;
                }
                PerfProfiler.OnSceneLoaded();
                Players.OnSceneLoaded();
                Voice.OnSceneLoaded();
                DeathSync.OnSceneLoaded();
                Enemies.OnSceneLoaded(false);
                Bosses.OnSceneLoaded();
                Weapons.OnSceneLoaded();
                Pvp.OnSceneLoaded();
                Coins.OnSceneLoaded();
                Projectiles.OnSceneLoaded();
                Doors.OnSceneLoaded();
                CheckpointSync.OnSceneLoaded();
                WorldObjects.OnSceneLoaded();
                StatsSync.OnSceneLoaded();
                CyberGrind.OnSceneLoaded();
                Sandbox.OnSceneLoaded();
                Secrets.OnSceneLoaded();
                CutsceneSkip.OnSceneLoaded();
                UI.OnSceneLoaded();
                Markers.OnSceneLoaded();
                Levels.OnLocalSceneLoaded(SessionManager.GetSafeSceneName());
                AutoTest?.OnSceneLoaded(SessionManager.GetSafeSceneName());
            }
            catch (Exception ex)
            {
                CaughtExceptions++;
                Plugin.Log?.LogError($"[MpRuntime] OnSceneLoaded error: {ex}");
            }
        }

        public void OnHostPeerJoined(byte peerId)
        {
            Levels.HostSendSceneToNewPeer(peerId);
            Avatars.SendAllAvatarsToPeer(peerId);
        }

        public void SendLateJoinSnapshotToPeer(byte peerId)
        {
            Doors.SendStateSnapshotToPeer(peerId);
            CheckpointSync.SendStateSnapshotToPeer(peerId);
            WorldObjects.SendStateSnapshotToPeer(peerId);
            CyberGrind.SendStateSnapshotToPeer(peerId);
            Secrets.SendStateSnapshotToPeer(peerId);
            Enemies.SendFullStateSnapshotToPeer(peerId);
            Bosses.SendFerrymanStateSnapshotToPeer(peerId);
        }

        private void Update()
        {
            if (!_windowPositioned && Plugin.Cli.WindowPos != null && Time.realtimeSinceStartup > 0.8f)
            {
                _windowPositioned = true;
                try
                {
                    IntPtr hwnd = Process.GetCurrentProcess().MainWindowHandle;
                    if (hwnd != IntPtr.Zero)
                    {
                        var wp = Plugin.Cli.WindowPos;
                        SetWindowPos(hwnd, IntPtr.Zero, wp[0], wp[1], wp[2], wp[3], 0x0044);
                    }
                }
                catch { }
            }

            try
            {
                PerfProfiler.BeginFrame();
                long t0;
                long e0;
                if (_needsPostStartSceneIndex || _checkpointLayoutDirty)
                {
                    _needsPostStartSceneIndex = false;
                    _checkpointLayoutDirty = false;
                    _templatesPruneDirty = false;
                    _pendingCheckpointNewRooms.Clear();
                    t0 = PerfProfiler.NowTicks();
                    e0 = PerfProfiler.NowExternalTicks();
                    StablePathId.RefreshCheckpointTemplates(true);
                    if (Session.IsActive)
                    {
                        _needsInitialSceneIndex = false;
                        Registry.Rebuild(SceneManager.GetActiveScene().name);
                        Enemies.PruneAndRescanSceneEnemies();
                    }
                    else
                    {
                        _needsInitialSceneIndex = true;
                    }
                    PerfProfiler.RecordSection("Layout", t0, e0);
                }
                else if (_templatesPruneDirty)
                {
                    FlushPendingCheckpointRoomsIfNeeded();
                }
                t0 = PerfProfiler.NowTicks();
                e0 = PerfProfiler.NowExternalTicks();
                Session.Update();
                PerfProfiler.RecordSection("Session", t0, e0);

                t0 = PerfProfiler.NowTicks();
                e0 = PerfProfiler.NowExternalTicks();
                Players.Update();
                Avatars.Update();
                Voice.Update();
                DeathSync.Update();
                PerfProfiler.RecordSection("Players", t0, e0);

                t0 = PerfProfiler.NowTicks();
                e0 = PerfProfiler.NowExternalTicks();
                Enemies.Update();
                PerfProfiler.RecordSection("Enemies", t0, e0);

                t0 = PerfProfiler.NowTicks();
                e0 = PerfProfiler.NowExternalTicks();
                Weapons.Update();
                Pvp.Update();
                PerfProfiler.RecordSection("Combat", t0, e0);

                t0 = PerfProfiler.NowTicks();
                e0 = PerfProfiler.NowExternalTicks();
                StatsSync.Update();
                Levels.Update();
                Doors.Update();
                WorldObjects.Update();
                CyberGrind.Update();
                Secrets.Update();
                PerfProfiler.RecordSection("World", t0, e0);

                t0 = PerfProfiler.NowTicks();
                e0 = PerfProfiler.NowExternalTicks();
                UI.Update();
                PerfProfiler.RecordSection("UI", t0, e0);

                PerfProfiler.EndFrame(false);
                AutoTest?.Update();
            }
            catch (Exception ex)
            {
                CaughtExceptions++;
                Plugin.Log?.LogError($"[MpRuntime] Update error: {ex}");
            }
        }

        private void FixedUpdate()
        {
            try
            {
                Enemies?.FixedUpdate();
            }
            catch (Exception ex)
            {
                CaughtExceptions++;
                Plugin.Log?.LogError($"[MpRuntime] FixedUpdate error: {ex}");
            }
        }

        private void LateUpdate()
        {
            try
            {
                PerfProfiler.BeginFrame();
                long t0 = PerfProfiler.NowTicks();
                long e0 = PerfProfiler.NowExternalTicks();
                Enemies.LateUpdate();
                PerfProfiler.RecordSection("EnemyLate", t0, e0);
                DeathSync.LateUpdate();
                Markers.LateUpdate();
                PerfProfiler.EndFrame(true);
            }
            catch (Exception ex)
            {
                CaughtExceptions++;
                Plugin.Log?.LogError($"[MpRuntime] LateUpdate error: {ex}");
            }
        }

        private void OnApplicationQuit()
        {
            Voice?.Dispose();
            Avatars?.Dispose();
            Session?.Dispose();
        }
    }
}
