using System.Collections.Generic;
using HarmonyLib;
using Logic;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Players;
using UnityEngine;

namespace UltrakillFullMP.Sync.World
{
    public sealed class LevelSyncManager
    {
        private readonly SessionManager _session;
        private readonly HashSet<byte> _loadedPeers = new HashSet<byte>();
        private float _barrierStartTime;
        private bool _waitingForPeers;
        private string _queuedSceneName;
        private bool _queuedForceReload;
        private float _sceneLoadedAt;
        private int _hostLoadedEpoch;
        private bool _checkedMissedActivator;
        private static readonly AccessTools.FieldRef<PlayerActivator, bool> F_PaActivated =
            AccessTools.FieldRefAccess<PlayerActivator, bool>("activated");
        internal bool SuppressNextLoadSceneAsync;
        private float _lastClientNextLevelRequestTime;
        public bool IsLevelFinishing { get; private set; }
        public bool IsTransitioningScene => IsLevelFinishing || (_session.IsHost && _hostLoadedEpoch != _session.SceneEpoch);
        public string LastCommandedScene { get; private set; } = "";
        public string QueuedScene => _queuedSceneName;
        public int ClientRestartBlockedCount { get; private set; }
        public int DeadFinalPitRevives { get; private set; }
        public int ClientNextLevelRequestsHandled { get; private set; }

        public LevelSyncManager(SessionManager session)
        {
            _session = session;
            _session.RegisterHandler(PacketType.SceneLoadCmd, OnSceneLoadCmdReceived);
            _session.RegisterHandler(PacketType.SceneLoadedAck, OnSceneLoadedAckReceived);
            _session.RegisterHandler(PacketType.FinalPitEvent, OnFinalPitEventReceived);
        }

        public void MarkLevelFinishing()
        {
            IsLevelFinishing = true;
        }

        public void OnLocalSceneLoaded(string sceneName)
        {
            IsLevelFinishing = false;
            SuppressNextLoadSceneAsync = false;
            _lastClientNextLevelRequestTime = 0f;
            _sceneLoadedAt = Time.realtimeSinceStartup;
            _hostLoadedEpoch = _session.SceneEpoch;
            _checkedMissedActivator = false;
            if (!_session.IsConnected) return;
            byte myId = _session.LocalPlayerId;
            int epoch = _session.SceneEpoch;
            if (_session.Players.TryGetValue(myId, out PlayerInfo me))
            {
                me.SceneName = sceneName;
            }
            if (_session.IsClient)
            {
                _session.SendToHost(PacketType.SceneLoadedAck, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(myId);
                    w.WriteString(sceneName);
                    w.WriteInt(epoch);
                });
            }
            else if (_session.IsHost)
            {
                _loadedPeers.Add(0);
                _session.SendToAllClients(PacketType.SceneLoadedAck, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(0);
                    w.WriteString(sceneName);
                    w.WriteInt(epoch);
                });
            }
        }

        public void HostChangeLevel(string sceneName, bool forceReload = false)
        {
            if (!_session.IsHost) return;
            if (string.IsNullOrEmpty(sceneName)) return;
            string cur = SessionManager.GetSafeSceneName();
            if (!forceReload && cur == sceneName) return;

            IsLevelFinishing = true;
            _session.SceneEpoch++;
            _session.RandomSeed = UnityEngine.Random.Range(1, int.MaxValue);
            LastCommandedScene = sceneName;
            _loadedPeers.Clear();
            _loadedPeers.Add(0);
            _waitingForPeers = _session.Transport.ConnectedPeerCount > 0;
            _barrierStartTime = Time.realtimeSinceStartup;

            _session.SendToAllClients(PacketType.SceneLoadCmd, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteString(sceneName);
                w.WriteInt(_session.SessionDifficulty);
                w.WriteInt(_session.RandomSeed);
                w.WriteInt(_session.SceneEpoch);
                w.WriteBool(forceReload);
            });

            _queuedSceneName = sceneName;
            _queuedForceReload = forceReload;

            if (sceneName != "Main Menu")
            {
                MpRuntime.Instance?.UI?.SetPanelOpen(false);
            }
            TryFlushQueuedScene();
        }

        public void HostBroadcastSceneLoadOnly(string sceneName)
        {
            if (!_session.IsHost || string.IsNullOrEmpty(sceneName) || sceneName == "Main Menu") return;
            IsLevelFinishing = true;
            _session.SceneEpoch++;
            _session.RandomSeed = UnityEngine.Random.Range(1, int.MaxValue);
            LastCommandedScene = sceneName;
            _loadedPeers.Clear();
            _loadedPeers.Add(0);
            _waitingForPeers = _session.Transport.ConnectedPeerCount > 0;
            _barrierStartTime = Time.realtimeSinceStartup;
            SuppressNextLoadSceneAsync = true;

            _session.SendToAllClients(PacketType.SceneLoadCmd, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteString(sceneName);
                w.WriteInt(_session.SessionDifficulty);
                w.WriteInt(_session.RandomSeed);
                w.WriteInt(_session.SceneEpoch);
                w.WriteBool(false);
            });
            Plugin.Log?.LogInfo($"[LevelSync] Host broadcasted next level '{sceneName}' (epoch={_session.SceneEpoch}, seed={_session.RandomSeed})");
        }

        public void SendClientRequestNextLevel(string targetLevelName, bool rankless)
        {
            if (!_session.IsClient || !_session.IsConnected || string.IsNullOrEmpty(targetLevelName)) return;
            float now = Time.realtimeSinceStartup;
            if (now - _lastClientNextLevelRequestTime < 1.0f) return;
            _lastClientNextLevelRequestTime = now;
            IsLevelFinishing = true;
            _session.SendToHost(PacketType.FinalPitEvent, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(1);
                w.WriteString(targetLevelName);
                w.WriteBool(rankless);
            });
            Plugin.Log?.LogInfo($"[LevelSync] Client requested next level '{targetLevelName}' (rankless={rankless}) from Host.");
        }

        public void BroadcastFinalPitEntered(FinalPit pit)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || pit == null || pit.fakeEnd) return;
            IsLevelFinishing = true;
            Vector3 pos = pit.transform.position;
            bool secondPit = pit.secondPit;
            string targetLevel = pit.targetLevelName ?? "";
            bool rankless = pit.rankless;
            _session.Broadcast(PacketType.FinalPitEvent, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(0);
                w.WriteVector3(pos);
                w.WriteBool(secondPit);
                w.WriteString(targetLevel);
                w.WriteBool(rankless);
            });
            if (_session.IsHost)
            {
                MpRuntime.Instance?.StatsSync?.BroadcastStats(true, true);
            }
        }

        private void OnFinalPitEventReceived(byte fromPeer, NetReader r)
        {
            byte op = r.ReadByte();
            if (op == 1)
            {
                string reqLevel = r.ReadString();
                bool rankless = r.Remaining >= 1 && r.ReadBool();
                if (!_session.IsHost) return;
                IsLevelFinishing = true;
                ClientNextLevelRequestsHandled++;

                FinalRank fr = MonoSingleton<FinalRank>.Instance;
                string target = !string.IsNullOrEmpty(reqLevel) ? reqLevel : (fr != null ? fr.targetLevelName : "");
                if (string.IsNullOrEmpty(target)) return;

                Plugin.Log?.LogInfo($"[LevelSync] Host handling client next-level request -> '{target}' (rankless={rankless}, frActive={fr != null && fr.gameObject.activeInHierarchy})");
                if (fr != null && fr.gameObject.activeInHierarchy && !SceneHelper.IsPlayingCustom)
                {
                    fr.targetLevelName = target;
                    if (rankless)
                        fr.RanklessNextLevel(target);
                    else
                        fr.LevelChange();
                }
                else
                {
                    HostChangeLevel(target, false);
                }
                return;
            }

            if (op != 0) return;
            Vector3 pitPos = r.ReadVector3();
            bool secondPit = r.Remaining >= 1 && r.ReadBool();
            string targetLevel = r.Remaining >= 2 ? r.ReadString() : "";
            bool isRankless = r.Remaining >= 1 && r.ReadBool();

            IsLevelFinishing = true;

            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.FinalPitEvent, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(0);
                    w.WriteVector3(pitPos);
                    w.WriteBool(secondPit);
                    w.WriteString(targetLevel ?? "");
                    w.WriteBool(isRankless);
                }, fromPeer);
                MpRuntime.Instance?.StatsSync?.BroadcastStats(true, true);
            }

            PullLocalPlayerIntoFinalPit(pitPos, secondPit);
        }

        private void PullLocalPlayerIntoFinalPit(Vector3 pitPos, bool secondPit)
        {
            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm == null) return;

            // Find matching FinalPit (even if its parent room was inactive because we died earlier)
            FinalPit bestPit = null;
            float bestDistSq = float.MaxValue;
            FinalPit[] pits = UnityEngine.Object.FindObjectsOfType<FinalPit>(true);
            for (int i = 0; i < pits.Length; i++)
            {
                FinalPit p = pits[i];
                if (p == null || p.fakeEnd) continue;
                float dSq = (p.transform.position - pitPos).sqrMagnitude;
                bool modeMatch = p.secondPit == secondPit;
                float score = modeMatch ? dSq : (dSq + 1e9f);
                if (score < bestDistSq)
                {
                    bestDistSq = score;
                    bestPit = p;
                }
            }

            Vector3 enterPos = pitPos + Vector3.up * 1.0f;
            if (bestPit != null)
            {
                if (!bestPit.gameObject.activeInHierarchy)
                {
                    DoorAndArenaSync.WakeTransformChain(bestPit.transform);
                }
                Collider col = bestPit.GetComponent<Collider>();
                if (col != null)
                {
                    enterPos = col.bounds.center;
                }
                else
                {
                    enterPos = bestPit.transform.position;
                }
            }

            DeathSpectateSync deathSync = MpRuntime.Instance?.DeathSync;
            bool wasDeadOrSpectating = (deathSync != null && deathSync.IsSpectating) || nm.dead || nm.hp <= 0;
            if (wasDeadOrSpectating && deathSync != null)
            {
                DeadFinalPitRevives++;
                Plugin.Log?.LogInfo($"[LevelSync] Reviving dead/spectating local player into FinalPit at {enterPos} (secondPit={secondPit})");
                deathSync.ReviveLocal(enterPos, preserveStyle: true);
            }

            if (!nm.levelOver)
            {
                if (nm.rb != null)
                {
                    nm.rb.isKinematic = false;
                    nm.rb.velocity = new Vector3(0f, -15f, 0f);
                }
                nm.transform.position = enterPos;
            }
            else if (secondPit)
            {
                FinalRank fr = MonoSingleton<FinalRank>.Instance;
                if (fr != null && !fr.reachedSecondPit)
                {
                    if (nm.rb != null)
                    {
                        nm.rb.isKinematic = false;
                        nm.rb.velocity = new Vector3(0f, -15f, 0f);
                    }
                    nm.transform.position = enterPos;
                }
            }
        }

        public void HostRestartMission()
        {
            if (!_session.IsHost) return;
            string cur = AngryLevelBridge.TryGetCurrentPayload(out string angryPayload)
                ? angryPayload
                : SessionManager.GetSafeSceneName();
            if (string.IsNullOrEmpty(cur) || cur == "Main Menu" || cur == "Bootstrap" || cur == "Intro") return;

            IsLevelFinishing = true;
            _session.SceneEpoch++;
            _session.RandomSeed = UnityEngine.Random.Range(1, int.MaxValue);
            LastCommandedScene = cur;
            _loadedPeers.Clear();
            _loadedPeers.Add(0);
            _waitingForPeers = _session.Transport.ConnectedPeerCount > 0;
            _barrierStartTime = Time.realtimeSinceStartup;
            SuppressNextLoadSceneAsync = true;

            // Immediately clear old-run snapshot caches so a fast-reloading client can NEVER receive
            // stale pre-restart deaths, doors, arenas, or activators while Host is still reloading!
            MpRuntime.Instance?.Doors?.OnSceneLoaded();
            MpRuntime.Instance?.CheckpointSync?.OnSceneLoaded();
            MpRuntime.Instance?.Enemies?.OnSceneLoaded(false);

            _session.SendToAllClients(PacketType.SceneLoadCmd, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteString(cur);
                w.WriteInt(_session.SessionDifficulty);
                w.WriteInt(_session.RandomSeed);
                w.WriteInt(_session.SceneEpoch);
                w.WriteBool(true);
            });

            MpRuntime.Instance?.UI?.AddSystemMessage("HOST RESTARTED MISSION");
            Plugin.Log?.LogInfo($"[LevelSync] Host restarted mission '{cur}' (epoch={_session.SceneEpoch}, seed={_session.RandomSeed})");
        }

        public void RecordClientRestartBlocked()
        {
            ClientRestartBlockedCount++;
            Plugin.Log?.LogInfo("[LevelSync] Blocked client RestartMission (host only).");
        }

        public void HostSendSceneToNewPeer(byte peerId)
        {
            if (!_session.IsHost) return;
            string cur = AngryLevelBridge.TryGetCurrentPayload(out string angryPayload)
                ? angryPayload
                : SessionManager.GetSafeSceneName();
            if (cur == "Main Menu" || cur == "Bootstrap" || cur == "Intro" || cur == "EarlyAccessEnd") return;
            _session.SendPacket(peerId, PacketType.SceneLoadCmd, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteString(cur);
                w.WriteInt(_session.SessionDifficulty);
                w.WriteInt(_session.RandomSeed);
                w.WriteInt(_session.SceneEpoch);
                w.WriteBool(false);
            });
        }

        public void HostPullAllToCurrentScene()
        {
            if (!_session.IsHost) return;
            string cur = AngryLevelBridge.TryGetCurrentPayload(out string angryPayload)
                ? angryPayload
                : SessionManager.GetSafeSceneName();
            _session.SceneEpoch++;
            _hostLoadedEpoch = _session.SceneEpoch;
            _session.SendToAllClients(PacketType.SceneLoadCmd, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteString(cur);
                w.WriteInt(_session.SessionDifficulty);
                w.WriteInt(_session.RandomSeed);
                w.WriteInt(_session.SceneEpoch);
                w.WriteBool(false);
            });
        }

        public static void ClearStalePlayerPosInfo()
        {
            try
            {
                GameObject ppi = GameObject.FindWithTag("PlayerPosInfo");
                if (ppi != null)
                {
                    UnityEngine.Object.Destroy(ppi);
                    Plugin.Log?.LogInfo("[LevelSync] Destroyed stale PlayerPosInfo before scene load.");
                }
            }
            catch { }
        }

        public static void EnsurePlayerAndHudActivated(string reason)
        {
            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm == null || nm.dead || nm.levelOver) return;

            bool triggeredAny = false;
            PlayerActivator[] activators = UnityEngine.Object.FindObjectsOfType<PlayerActivator>(true);
            for (int i = 0; i < activators.Length; i++)
            {
                PlayerActivator pa = activators[i];
                if (pa != null && !F_PaActivated(pa))
                {
                    if (!pa.gameObject.activeInHierarchy)
                        DoorAndArenaSync.WakeTransformChain(pa.transform);
                    pa.Activate();
                    triggeredAny = true;
                }
            }

            GameStateManager gsm = GameStateManager.Instance;
            if (gsm != null && gsm.IsStateActive("pit-falling"))
            {
                gsm.PopState("pit-falling");
            }

            if (!nm.activated)
            {
                nm.activated = true;
                if (nm.cc != null)
                {
                    nm.cc.activated = true;
                    nm.cc.enabled = true;
                }
            }
            if (nm.rb != null && nm.rb.isKinematic)
            {
                nm.rb.isKinematic = false;
            }

            bool hideStock = MapInfoBase.Instance != null && MapInfoBase.Instance.hideStockHUD;
            if (!hideStock)
            {
                GunControl gc = MonoSingleton<GunControl>.Instance;
                if (gc != null && gc.noWeapons)
                {
                    gc.YesWeapon();
                }
                FistControl fc = MonoSingleton<FistControl>.Instance;
                if (fc != null)
                {
                    fc.YesFist();
                }
                if (!triggeredAny && MonoSingleton<PlayerActivatorRelay>.Instance != null)
                {
                    MonoSingleton<PlayerActivatorRelay>.Instance.ResetIndex();
                    MonoSingleton<PlayerActivatorRelay>.Instance.Activate();
                }
                StatsManager sm = MonoSingleton<StatsManager>.Instance;
                if (sm != null)
                {
                    sm.UnhideShit();
                }
                if (HudController.Instance != null)
                {
                    if (HudController.Instance.gunCanvas != null && !HudController.Instance.gunCanvas.activeSelf)
                        HudController.Instance.gunCanvas.SetActive(true);
                    HudController.Instance.CheckSituation();
                }
            }

            Plugin.Log?.LogInfo($"[LevelSync] Restored player activation & HUD ({reason}, activators={triggeredAny}).");
        }

        public void Update()
        {
            if (_waitingForPeers && Time.realtimeSinceStartup - _barrierStartTime > 12f)
            {
                _waitingForPeers = false;
            }
            TryFlushQueuedScene();
            CheckMissedPlayerActivator();
        }

        private void CheckMissedPlayerActivator()
        {
            if (_checkedMissedActivator || !_session.IsConnected) return;
            if (!string.IsNullOrEmpty(SceneHelper.PendingScene)) return;
            string scene = SessionManager.GetSafeSceneName();
            if (scene == "Main Menu" || scene == "Bootstrap" || scene == "Intro" || scene == "EarlyAccessEnd")
            {
                _checkedMissedActivator = true;
                return;
            }
            float elapsed = Time.realtimeSinceStartup - _sceneLoadedAt;
            bool inSandbox = scene == "uk_construct";
            if (elapsed < (inSandbox ? 0.6f : 1.5f)) return;

            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm == null) return;
            if (nm.dead || nm.levelOver)
            {
                _checkedMissedActivator = true;
                return;
            }

            OptionsManager om = MonoSingleton<OptionsManager>.Instance;
            if (om != null && (om.paused || om.inIntro)) return;

            if (nm.activated)
            {
                // Player is activated; verify HUD wasn't left hidden in uk_construct
                if (inSandbox && HudController.Instance != null &&
                    HudController.Instance.gunCanvas != null && !HudController.Instance.gunCanvas.activeSelf &&
                    (MapInfoBase.Instance == null || !MapInfoBase.Instance.hideStockHUD))
                {
                    EnsurePlayerAndHudActivated("uk_construct_hud_hidden");
                }
                _checkedMissedActivator = true;
                return;
            }

            // Player is still unactivated after load. In uk_construct (or if stationary on ground),
            // a missed PlayerActivator / stale PlayerPosInfo froze the player with no weapon and no HUD.
            bool stationary = nm.rb == null || nm.rb.velocity.sqrMagnitude < 1.0f;
            if (inSandbox || (stationary && elapsed >= 3.0f))
            {
                _checkedMissedActivator = true;
                EnsurePlayerAndHudActivated($"missed_activator_{scene}_t{elapsed:F1}s");
            }
        }

        private void TryFlushQueuedScene()
        {
            if (string.IsNullOrEmpty(_queuedSceneName)) return;
            if (MonoSingleton<SceneHelper>.Instance == null) return;
            if (!string.IsNullOrEmpty(SceneHelper.PendingScene)) return;

            string target = _queuedSceneName;
            bool force = _queuedForceReload;
            _queuedSceneName = null;
            _queuedForceReload = false;

            if (target.StartsWith(AngryLevelBridge.Prefix, System.StringComparison.Ordinal))
            {
                // Always reload Angry custom levels cleanly through AngryLevelBridge (SceneHelper.RestartScene leaves stale mobs/corpses)
                AngryLevelBridge.LoadOrDownloadForClient(target);
                return;
            }

            if (!force && SessionManager.GetSafeSceneName() == target)
                return;

            Plugin.Log?.LogInfo($"[LevelSync] Loading queued scene '{target}' (force={force}, diff={_session.SessionDifficulty}, epoch={_session.SceneEpoch}, seed={_session.RandomSeed})");
            ClearStalePlayerPosInfo();
            if (target != "Main Menu")
            {
                MpRuntime.Instance?.UI?.SetPanelOpen(false);
            }
            using (SyncScope.EnterRemote())
            {
                // Always use SceneHelper.LoadScene(target, false) even on forceReload so all mobs, corpses, and rooms reset cleanly
                SceneHelper.LoadScene(target, false);
            }
        }

        private void OnSceneLoadCmdReceived(byte fromPeer, NetReader r)
        {
            if (_session.IsHost) return;
            string sceneName = r.ReadString();
            int difficulty = r.ReadInt();
            int seed = r.ReadInt();
            int epoch = r.ReadInt();
            bool forceReload = r.Remaining >= 1 && r.ReadBool();

            _session.SessionDifficulty = Mathf.Clamp(difficulty, 0, 5);
            InstanceIsolation.SessionDifficultyOverride = _session.SessionDifficulty;
            _session.RandomSeed = seed;
            _session.SceneEpoch = epoch;
            IsLevelFinishing = true;
            LastCommandedScene = sceneName;
            _queuedSceneName = sceneName;
            _queuedForceReload = forceReload;

            MpRuntime.Instance?.DeathSync?.StopSpectating(restoreKinematic: true);
            MpRuntime.Instance?.StatsSync?.HideAndResetFinalRankPanel();

            if (sceneName != "Main Menu")
            {
                MpRuntime.Instance?.UI?.SetPanelOpen(false);
            }

            OptionsManager om = MonoSingleton<OptionsManager>.Instance;
            if (om != null && om.paused && !om.mainMenu)
            {
                om.UnPause();
            }
            Time.timeScale = 1f;

            if (forceReload)
            {
                if (MonoSingleton<MapVarManager>.Instance != null)
                {
                    MonoSingleton<MapVarManager>.Instance.ResetStores();
                }
                MpRuntime.Instance?.UI?.AddSystemMessage("HOST RESTARTED MISSION");
            }

            Plugin.Log?.LogInfo($"[LevelSync] Queued '{sceneName}' (force={forceReload}, diff={difficulty}, epoch={epoch}, seed={seed}, pending='{SceneHelper.PendingScene}')");
            TryFlushQueuedScene();
        }

        private void OnSceneLoadedAckReceived(byte fromPeer, NetReader r)
        {
            byte pid = r.ReadByte();
            string scene = r.ReadString();
            int epoch = r.ReadInt();
            if (_session.Players.TryGetValue(pid, out PlayerInfo info))
            {
                info.SceneName = scene;
            }
            if (_session.IsHost)
            {
                // Relay scene change to all other clients so everyone immediately hides/removes avatars of peers who left the level
                _session.SendToAllClients(PacketType.SceneLoadedAck, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(pid);
                    w.WriteString(scene);
                    w.WriteInt(epoch);
                }, fromPeer);
            }
            MpRuntime.Instance?.Players?.OnPeerSceneChanged(pid, scene);

            if (!_session.IsHost) return;
            if (epoch != _session.SceneEpoch)
                return;
            if (string.IsNullOrEmpty(scene) || scene == "Main Menu" || scene == "Bootstrap" || scene == "Intro")
                return;

            _loadedPeers.Add(pid);
            if (_loadedPeers.Count >= _session.PlayerCount)
            {
                _waitingForPeers = false;
            }
            // NEVER send a late-join snapshot while Host is still transitioning/reloading into this epoch,
            // or during the first 1.0s of a synchronized restart/level-load (prevents pre-restart state leakage!).
            if (IsTransitioningScene || _hostLoadedEpoch != _session.SceneEpoch)
                return;
            if (Time.realtimeSinceStartup - _sceneLoadedAt < 1.0f)
                return;

            MpRuntime.Instance?.SendLateJoinSnapshotToPeer(pid);
        }
    }

    [HarmonyPatch(typeof(SceneHelper), nameof(SceneHelper.LoadSceneAsync))]
    internal static class Patch_SceneHelper_LoadSceneAsync
    {
        private static bool Prefix(string sceneName)
        {
            if (sceneName == "uk_construct" || sceneName == "Endless" || sceneName == "Main Menu")
            {
                LevelSyncManager.ClearStalePlayerPosInfo();
            }
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return true;
            if (MpRuntime.Instance.Session.IsHost && !string.IsNullOrEmpty(sceneName) && sceneName != "Main Menu")
            {
                if (MpRuntime.Instance.Levels.SuppressNextLoadSceneAsync)
                {
                    MpRuntime.Instance.Levels.SuppressNextLoadSceneAsync = false;
                    return true;
                }
                MpRuntime.Instance.Levels.HostBroadcastSceneLoadOnly(sceneName);
                MpRuntime.Instance.Levels.SuppressNextLoadSceneAsync = false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(FinalRank), nameof(FinalRank.LevelChange))]
    internal static class Patch_FinalRank_LevelChange
    {
        private static bool Prefix(FinalRank __instance)
        {
            if (MpRuntime.Instance == null) return true;
            if (SyncScope.IsApplyingRemote || !MpRuntime.Instance.Session.IsConnected)
            {
                MpRuntime.Instance.StatsSync.HideAndResetFinalRankPanel();
                return true;
            }
            if (SceneHelper.IsPlayingCustom)
            {
                MpRuntime.Instance.StatsSync.HideAndResetFinalRankPanel();
                return true;
            }
            string target = __instance != null ? __instance.targetLevelName : "";
            if (MpRuntime.Instance.Session.IsClient)
            {
                if (!string.IsNullOrEmpty(target))
                {
                    MpRuntime.Instance.Levels.SendClientRequestNextLevel(target, false);
                }
                return false;
            }
            MpRuntime.Instance.StatsSync.HideAndResetFinalRankPanel();
            if (!string.IsNullOrEmpty(target))
            {
                MpRuntime.Instance.Levels.HostBroadcastSceneLoadOnly(target);
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(FinalRank), nameof(FinalRank.RanklessNextLevel))]
    internal static class Patch_FinalRank_RanklessNextLevel
    {
        private static bool Prefix(string lvlname)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return true;
            if (string.IsNullOrEmpty(lvlname))
                return true;
            if (MpRuntime.Instance.Session.IsClient)
            {
                MpRuntime.Instance.Levels.SendClientRequestNextLevel(lvlname, true);
                return false;
            }
            MpRuntime.Instance.StatsSync.HideAndResetFinalRankPanel();
            MpRuntime.Instance.Levels.HostBroadcastSceneLoadOnly(lvlname);
            return true;
        }
    }

    [HarmonyPatch(typeof(OptionsManager), nameof(OptionsManager.RestartMission))]
    internal static class Patch_OptionsManager_RestartMission
    {
        private static bool Prefix()
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return true;
            if (!MpRuntime.Instance.Session.IsHost)
            {
                MpRuntime.Instance.Levels.RecordClientRestartBlocked();
                return false;
            }
            MpRuntime.Instance.Levels.HostRestartMission();
            return true;
        }
    }

    [HarmonyPatch(typeof(DifficultySelectButton), nameof(DifficultySelectButton.SetDifficulty))]
    internal static class Patch_DifficultySelectButton_SetDifficulty
    {
        private static void Postfix(DifficultySelectButton __instance)
        {
            if (__instance == null || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost)
                return;
            int diff = Mathf.Clamp(__instance.difficulty, 0, 5);
            MpRuntime.Instance.Session.SessionDifficulty = diff;
            InstanceIsolation.SessionDifficultyOverride = diff;
            MpRuntime.Instance.Session.BroadcastSessionSettings();
        }
    }

    [HarmonyPatch(typeof(OptionsManager), nameof(OptionsManager.QuitMission))]
    internal static class Patch_OptionsManager_QuitMission
    {
        private static void Prefix()
        {
            LevelSyncManager.ClearStalePlayerPosInfo();
            if (MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
            {
                MpRuntime.Instance.UI.OpenLobbyOnMainMenu = true;
            }
        }
    }

    [HarmonyPatch(typeof(FinalPit), "OnTriggerEnter")]
    internal static class Patch_FinalPit_OnTriggerEnter
    {
        private static void Postfix(FinalPit __instance, Collider other)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return;
            if (__instance == null || __instance.fakeEnd || other == null)
                return;
            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm != null && other.gameObject == nm.gameObject && nm.hp > 0)
            {
                MpRuntime.Instance.Levels.BroadcastFinalPitEntered(__instance);
            }
        }
    }
}
