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
        private readonly SessionManager _session;
        private readonly SceneRegistry _registry;

        private struct UnlockedFishEntry
        {
            public string AssetName;
            public string FishName;
        }

        private struct PendingFishUnlock
        {
            public string AssetName;
            public string FishName;
            public string CatcherName;
        }

        private readonly Dictionary<string, UnlockedFishEntry> _unlockedFishEntries = new Dictionary<string, UnlockedFishEntry>();
        private readonly List<PendingFishUnlock> _pendingFishUnlocks = new List<PendingFishUnlock>();

        private struct SolvedPuzzleData
        {
            public ushort[] PanelIndices;
            public byte[] Colors;
        }

        private struct PendingPuzzleSolve
        {
            public ulong PuzzleId;
            public SolvedPuzzleData Data;
            public float QueuedAt;
        }

        private readonly Dictionary<ulong, SolvedPuzzleData> _solvedPuzzles = new Dictionary<ulong, SolvedPuzzleData>();
        private readonly List<PendingPuzzleSolve> _pendingPuzzleSolves = new List<PendingPuzzleSolve>();

        private static readonly AccessTools.FieldRef<CrateCounter, int> CcCurrentCratesRef = AccessTools.FieldRefAccess<CrateCounter, int>("currentCrates");
        private static readonly AccessTools.FieldRef<CrateCounter, int> CcUnsavedCratesRef = AccessTools.FieldRefAccess<CrateCounter, int>("unsavedCrates");
        private static readonly AccessTools.FieldRef<CrateCounter, int> CcCurrentCoinsRef = AccessTools.FieldRefAccess<CrateCounter, int>("currentCoins");
        private static readonly AccessTools.FieldRef<CrateCounter, int> CcSavedCoinsRef = AccessTools.FieldRefAccess<CrateCounter, int>("savedCoins");
        private static readonly System.Reflection.MethodInfo M_CcUpdateDisplay = AccessTools.Method(typeof(CrateCounter), "UpdateDisplay");
        private static readonly AccessTools.FieldRef<Breakable, float> F_BreakableDefaultHeight = AccessTools.FieldRefAccess<Breakable, float>("defaultHeight");
        private static readonly AccessTools.FieldRef<PlatformerMovement, AudioClip> F_PmBounceSound = AccessTools.FieldRefAccess<PlatformerMovement, AudioClip>("bounceSound");
        private static readonly AccessTools.FieldRef<FishManager, int> F_FmNewFoundFishes = AccessTools.FieldRefAccess<FishManager, int>("newFoundFishes");
        internal static readonly AccessTools.FieldRef<FishingHUD, Dictionary<FishObject, Image>> F_FhudIcons =
            AccessTools.FieldRefAccess<FishingHUD, Dictionary<FishObject, Image>>("fishHudIcons");
        internal static readonly AccessTools.FieldRef<FishEncyclopedia, GameObject> F_EncInfoContainer =
            AccessTools.FieldRefAccess<FishEncyclopedia, GameObject>("fishInfoContainer");
        internal static readonly ConditionalWeakTable<FishEncyclopedia, FishObject> EncSelectedFish =
            new ConditionalWeakTable<FishEncyclopedia, FishObject>();

        private static readonly AccessTools.FieldRef<PuzzleController, UnityEngine.UI.Image> F_PcImg = AccessTools.FieldRefAccess<PuzzleController, UnityEngine.UI.Image>("img");
        private static readonly AccessTools.FieldRef<PuzzleController, PuzzlePanel[]> F_PcPanels = AccessTools.FieldRefAccess<PuzzleController, PuzzlePanel[]>("panels");
        private static readonly AccessTools.FieldRef<PuzzlePanel, UnityEngine.UI.Image> F_PanelImg = AccessTools.FieldRefAccess<PuzzlePanel, UnityEngine.UI.Image>("img");

        // 0-S Something Wicked fields & sync state
        private const byte WickedOpState = 0;
        private const byte WickedOpHitReq = 1;
        private const byte WickedOpHitWarp = 2;
        private const byte WickedOpAlwaysRunning = 3;
        private const byte WickedOpWake = 4;

        private static readonly AccessTools.FieldRef<Wicked, GameObject> F_WickedPlayer = AccessTools.FieldRefAccess<Wicked, GameObject>("player");
        private static readonly AccessTools.FieldRef<Wicked, AudioSource> F_WickedAud = AccessTools.FieldRefAccess<Wicked, AudioSource>("aud");
        private static readonly AccessTools.FieldRef<Wicked, NavMeshAgent> F_WickedNma = AccessTools.FieldRefAccess<Wicked, NavMeshAgent>("nma");
        private static readonly AccessTools.FieldRef<Wicked, Animator> F_WickedAnim = AccessTools.FieldRefAccess<Wicked, Animator>("anim");
        private static readonly AccessTools.FieldRef<Wicked, bool> F_WickedLos = AccessTools.FieldRefAccess<Wicked, bool>("lineOfSight");
        private static readonly AccessTools.FieldRef<Wicked, EnemyIdentifier> F_WickedEid = AccessTools.FieldRefAccess<Wicked, EnemyIdentifier>("eid");

        private Wicked _cachedWicked;
        private float _nextWickedScanTime;
        private float _nextWickedSendTime;
        private Vector3 _wickedLastSentPos;
        private float _wickedLastSentTime;
        private bool _wickedLastSentActive;
        private bool _wickedLastSentSpotted;
        private bool _wickedLastSentAlwaysRunning;
        private bool _hasWickedTargetState;
        private bool _wickedTargetActive;
        private Vector3 _wickedTargetPos;
        private Quaternion _wickedTargetRot = Quaternion.identity;
        private Vector3 _wickedTargetVel;
        private float _wickedTargetTime;
        private bool _wickedTargetRunning;
        private bool _wickedTargetAlwaysRunning;
        private bool _wickedTargetSpotted;
        private bool _wickedClientWasSpotted;

        public int FishUnlockedSyncedCount { get; private set; }
        public int CrateSyncEventsReceived { get; private set; }
        public int Solo4SDeathsSaved { get; private set; }
        public int PuzzlesSolvedSyncedCount { get; private set; }
        public int WickedSnapshotsReceived { get; private set; }
        public int WickedWarpsSynced { get; private set; }
        public int WickedAlwaysRunningSynced { get; private set; }
        public byte WickedTargetPeerId { get; private set; } = 255;
        public Vector3 LastWickedWarpPos { get; private set; }

        public SecretLevelsSync(SessionManager session, SceneRegistry registry)
        {
            _session = session;
            _registry = registry;
            _session.RegisterHandler(PacketType.Secret0SWicked, OnWickedReceived);
            _session.RegisterHandler(PacketType.Secret1SPuzzle, OnPuzzleReceived);
            _session.RegisterHandler(PacketType.Secret4SState, OnSecret4SReceived);
            _session.RegisterHandler(PacketType.Secret5SFishing, OnFishingReceived);
            _session.RegisterHandler(PacketType.Secret7SWash, OnWashReceived);
            _session.RegisterHandler(PacketType.ChessControl, OnChessControlReceived);
        }

        public void OnSceneLoaded()
        {
            _unlockedFishEntries.Clear();
            _pendingFishUnlocks.Clear();
            _solvedPuzzles.Clear();
            _pendingPuzzleSolves.Clear();
            FishUnlockedSyncedCount = 0;
            CrateSyncEventsReceived = 0;
            Solo4SDeathsSaved = 0;
            PuzzlesSolvedSyncedCount = 0;
            _cachedWicked = null;
            _nextWickedScanTime = 0f;
            _nextWickedSendTime = 0f;
            _wickedLastSentActive = false;
            _wickedLastSentSpotted = false;
            _wickedLastSentAlwaysRunning = false;
            _hasWickedTargetState = false;
            _wickedClientWasSpotted = false;
            WickedSnapshotsReceived = 0;
            WickedWarpsSynced = 0;
            WickedAlwaysRunningSynced = 0;
            WickedTargetPeerId = 255;
            OnSceneLoaded7S();
        }

        public void Update()
        {
            if (_session.IsConnected && SessionManager.GetSafeSceneName() == "Level 0-S")
            {
                UpdateWicked0S();
            }
            Update7S();

            if (_pendingFishUnlocks.Count > 0)
            {
                FishManager fm = MonoSingleton<FishManager>.Instance;
                if (fm != null && fm.recognizedFishes != null && fm.recognizedFishes.Count > 0)
                {
                    for (int i = _pendingFishUnlocks.Count - 1; i >= 0; i--)
                    {
                        PendingFishUnlock pf = _pendingFishUnlocks[i];
                        ApplyRemoteFishUnlock(pf.FishName, pf.AssetName, pf.CatcherName, allowQueue: false);
                        _pendingFishUnlocks.RemoveAt(i);
                    }
                }
            }

            if (_pendingPuzzleSolves.Count == 0) return;
            float now = Time.realtimeSinceStartup;
            for (int i = _pendingPuzzleSolves.Count - 1; i >= 0; i--)
            {
                PendingPuzzleSolve p = _pendingPuzzleSolves[i];
                bool timedOut = (now - p.QueuedAt) >= 2.0f;
                bool allowDefer = (now - p.QueuedAt) < 1.5f;
                bool applied = TryApplyRemotePuzzleSolve(p.PuzzleId, p.Data, allowDefer);
                if (applied || timedOut)
                {
                    _pendingPuzzleSolves.RemoveAt(i);
                }
            }
        }

        public void SendStateSnapshotToPeer(byte peerId)
        {
            if (!_session.IsHost) return;
            var snapshotFish = new Dictionary<string, UnlockedFishEntry>(_unlockedFishEntries);
            FishManager fm = MonoSingleton<FishManager>.Instance;
            if (fm != null && fm.recognizedFishes != null)
            {
                foreach (var kv in fm.recognizedFishes)
                {
                    FishObject fo = kv.Key;
                    if (fo == null || !kv.Value) continue;
                    string aName = fo.name ?? "";
                    string fName = fo.fishName ?? "";
                    string key = !string.IsNullOrEmpty(aName) ? aName : fName;
                    if (!string.IsNullOrEmpty(key) && !snapshotFish.ContainsKey(key))
                    {
                        snapshotFish[key] = new UnlockedFishEntry { AssetName = aName, FishName = fName };
                    }
                }
            }
            foreach (var kv in snapshotFish)
            {
                UnlockedFishEntry entry = kv.Value;
                _session.SendPacket(peerId, PacketType.Secret5SFishing, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteString(entry.FishName ?? "");
                    w.WriteString(entry.AssetName ?? "");
                    w.WriteString("");
                });
            }
            if (SessionManager.GetSafeSceneName() == "Level 4-S")
            {
                CrateCounter cc = MonoSingleton<CrateCounter>.Instance;
                if (cc != null)
                {
                    int curC = CcCurrentCratesRef(cc);
                    int unsavedC = CcUnsavedCratesRef(cc);
                    int curCoin = CcCurrentCoinsRef(cc);
                    int savedCoin = CcSavedCoinsRef(cc);
                    _session.SendPacket(peerId, PacketType.Secret4SState, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteByte(0);
                        w.WriteInt(curC);
                        w.WriteInt(unsavedC);
                        w.WriteInt(curCoin);
                        w.WriteInt(savedCoin);
                    });
                }
            }
            foreach (var kv in _solvedPuzzles)
            {
                ulong id = kv.Key;
                SolvedPuzzleData data = kv.Value;
                _session.SendPacket(peerId, PacketType.Secret1SPuzzle, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(2);
                    w.WriteULong(id);
                    ushort count = (ushort)(data.PanelIndices != null ? data.PanelIndices.Length : 0);
                    w.WriteUShort(count);
                    for (int i = 0; i < count; i++)
                    {
                        w.WriteUShort(data.PanelIndices[i]);
                        w.WriteByte(data.Colors[i]);
                    }
                });
            }
            if (SessionManager.GetSafeSceneName() == "Level 0-S")
            {
                Wicked wk = GetWicked();
                if (wk != null)
                {
                    SendWickedStateTo(peerId, wk, reliable: true);
                }
            }
            SendStateSnapshot7SToPeer(peerId);
        }

        public void BroadcastChessControl(byte op, bool flag)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote) return;
            _session.Broadcast(PacketType.ChessControl, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(op);
                w.WriteBool(flag);
            });
        }

        private void OnChessControlReceived(byte fromPeer, NetReader r)
        {
            byte op = r.ReadByte();
            bool flag = r.ReadBool();
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.ChessControl, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(op);
                    w.WriteBool(flag);
                }, fromPeer);
            }
            ChessManager cm = MonoSingleton<ChessManager>.Instance;
            if (cm == null) return;
            using (SyncScope.EnterRemote())
            {
                if (op == 0) cm.SetupNewGame();
                else if (op == 1) cm.ResetBoard();
                else if (op == 2) cm.ToggleWhiteBot(flag);
                else if (op == 3) cm.ToggleBlackBot(flag);
            }
        }
    }

    [HarmonyPatch(typeof(ChessManager), nameof(ChessManager.SetupNewGame))]
    internal static class Patch_Chess_Setup
    {
        private static void Postfix()
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Secrets.BroadcastChessControl(0, false);
        }
    }

    [HarmonyPatch(typeof(ChessManager), nameof(ChessManager.ResetBoard))]
    internal static class Patch_Chess_Reset
    {
        private static void Postfix()
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Secrets.BroadcastChessControl(1, false);
        }
    }
}
