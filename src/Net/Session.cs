using System;
using System.Collections.Generic;
using System.Net;
using UltrakillFullMP.Core;
using UnityEngine;

namespace UltrakillFullMP.Net
{
    public sealed class PlayerInfo
    {
        public byte Id;
        public string Name;
        public Color32 WingColor;
        public byte SkinPreset;
        public Color32 BodyColor = new Color32(43, 90, 168, 255);
        public string SceneName;
        public int Hp = 100;
        public bool Dead;
        public float PingMs;
        public int Kills;
        public int StylePoints;
        public int Deaths;
        public Vector3 Position;
        public bool IsHost => Id == 0;
    }

    public sealed class SessionManager : IDisposable
    {
        public readonly CustomUdpTransport Transport = new CustomUdpTransport();
        public readonly LanDiscovery Discovery = new LanDiscovery();
        public readonly Dictionary<byte, PlayerInfo> Players = new Dictionary<byte, PlayerInfo>();
        public readonly Dictionary<PacketType, Action<byte, NetReader>> Handlers = new Dictionary<PacketType, Action<byte, NetReader>>();

        public string RoomName = "ULTRAKILL LAN";
        public string LocalPlayerName = "V1";
        public Color32 LocalWingColor = new Color32(255, 196, 0, 255);
        public byte LocalSkinPreset;
        public Color32 LocalBodyColor = new Color32(43, 90, 168, 255);
        public int HostPort = NetConstants.DefaultGamePort;
        public int MaxPlayers = NetConstants.MaxPlayersDefault;
        public string LastConnectIp { get; private set; } = "127.0.0.1";
        public int LastConnectPort { get; private set; } = NetConstants.DefaultGamePort;
        public int SessionDifficulty = 2;
        public bool FriendlyFire;
        public int PvpDamagePercent = 100;
        public bool WhiplashTeammate = true;
        public bool SharedPickups = true;
        public ReviveMode ReviveMode = ReviveMode.SpectateUntilCheckpoint;
        public int SceneEpoch;
        public int RandomSeed = 1337;
        public bool DiscoveredHostViaLan;
        public string LastStatus = "Idle";

        public static volatile bool IsConnectedFast;

        public bool IsHost => Transport.IsRunning && Transport.IsHost;
        public bool IsClient => Transport.IsRunning && Transport.IsClient;
        public bool IsConnected => Transport.IsRunning && (Transport.IsHost || Transport.IsConnected);
        public bool IsActive => Transport.IsRunning;
        public byte LocalPlayerId => Transport.LocalPeerId;
        public double ServerTime => Transport.HostServerTime;
        public int PlayerCount => Players.Count;

        public event Action OnSessionChanged;
        public event Action<byte, PlayerInfo> OnPlayerJoined;
        public event Action<byte, string> OnPlayerLeft;

        private readonly NetWriter _writer = new NetWriter(256);
        private float _nextMetaTime;
        private float _nextRosterTime;
        private float _nextPingKeepalive;

        public SessionManager()
        {
            Transport.OnPeerConnected += HandlePeerConnected;
            Transport.OnPeerDisconnected += HandlePeerDisconnected;
            Transport.OnConnectRejected += HandleConnectRejected;
            Transport.OnMessageReceived += HandleRawMessage;
            Transport.OnLog += msg => Plugin.Log?.LogInfo($"[Net] {msg}");

            RegisterHandler(PacketType.PlayerRoster, OnRosterReceived);
            RegisterHandler(PacketType.PlayerJoin, OnPlayerJoinReceived);
            RegisterHandler(PacketType.PlayerLeave, OnPlayerLeaveReceived);
            RegisterHandler(PacketType.SessionSettings, OnSessionSettingsReceived);
            RegisterHandler(PacketType.KickPlayer, OnKickReceived);
        }

        public void RegisterHandler(PacketType type, Action<byte, NetReader> handler)
        {
            Handlers[type] = handler;
        }

        public bool StartHost(int port, int maxPlayers, string roomName, string playerName, Color32 wingColor, int difficulty)
        {
            Disconnect();
            HostPort = port;
            MaxPlayers = Mathf.Clamp(maxPlayers, 2, 8);
            RoomName = string.IsNullOrEmpty(roomName) ? "ULTRAKILL LAN" : roomName;
            LocalPlayerName = string.IsNullOrEmpty(playerName) ? "Host" : playerName;
            LocalWingColor = wingColor;
            SessionDifficulty = Mathf.Clamp(difficulty, 0, 5);
            InstanceIsolation.SessionDifficultyOverride = SessionDifficulty;
            Application.runInBackground = true;

            if (!Transport.StartHost(port, MaxPlayers, LocalPlayerName))
            {
                LastStatus = $"Failed to bind UDP port {port}";
                InstanceIsolation.SessionDifficultyOverride = null;
                return false;
            }

            if (Plugin.ModCfg != null)
            {
                PvpDamagePercent = Mathf.Clamp(Plugin.ModCfg.PvpDamagePercent.Value, 1, 500);
                WhiplashTeammate = Plugin.ModCfg.WhiplashTeammate.Value;
            }

            Players.Clear();
            Players[0] = new PlayerInfo
            {
                Id = 0,
                Name = LocalPlayerName,
                WingColor = LocalWingColor,
                SkinPreset = LocalSkinPreset,
                BodyColor = LocalBodyColor,
                SceneName = GetSafeSceneName(),
                Hp = 100
            };

            Discovery.StartHostBeacon(Transport.LocalPort, RoomName, GetSafeSceneName(), SessionDifficulty, 1, MaxPlayers);
            IsConnectedFast = true;
            LastStatus = $"Hosting on UDP :{Transport.LocalPort}";
            Plugin.Log?.LogInfo($"[Session] Hosting '{RoomName}' on port {Transport.LocalPort} (diff={SessionDifficulty}, max={MaxPlayers})");
            OnSessionChanged?.Invoke();
            return true;
        }

        public bool StartClient(string ip, int port, string playerName, Color32 wingColor)
        {
            Disconnect();
            LastConnectIp = ip ?? "127.0.0.1";
            LastConnectPort = port;
            LocalPlayerName = string.IsNullOrEmpty(playerName) ? "Client" : playerName;
            LocalWingColor = wingColor;
            Application.runInBackground = true;

            if (!Transport.StartClient(ip, port, LocalPlayerName))
            {
                LastStatus = $"Failed to connect to {ip}:{port}";
                return false;
            }

            Players.Clear();
            LastStatus = $"Connecting to {ip}:{port}...";
            Plugin.Log?.LogInfo($"[Session] Connecting to {ip}:{port} as '{LocalPlayerName}'");
            OnSessionChanged?.Invoke();
            return true;
        }

        public void Disconnect(string status = "Disconnected")
        {
            bool wasActive = Transport.IsRunning;
            Discovery.StopHostBeacon();
            if (wasActive)
            {
                Transport.Stop(true);
            }
            Players.Clear();
            IsConnectedFast = false;
            InstanceIsolation.SessionDifficultyOverride = null;
            LastStatus = status;
            if (wasActive)
            {
                OnSessionChanged?.Invoke();
            }
        }

        public void EnsureLanScanning(bool enabled)
        {
            if (enabled)
            {
                if (!Discovery.IsScanning)
                    Discovery.StartClientScan();
            }
            else
            {
                Discovery.StopClientScan();
            }
        }

        public void Update()
        {
            Transport.Poll();
            Discovery.Poll();
            IsConnectedFast = IsConnected;

            if (!IsActive)
                return;

            float now = Time.realtimeSinceStartup;
            if (IsHost)
            {
                if (now >= _nextMetaTime)
                {
                    _nextMetaTime = now + 0.5f;
                    string scene = GetSafeSceneName();
                    if (Players.TryGetValue(0, out PlayerInfo hp))
                    {
                        hp.SceneName = scene;
                    }
                    Discovery.UpdateHostMetadata(RoomName, scene, SessionDifficulty, Players.Count, MaxPlayers);
                }

                if (now >= _nextRosterTime && Players.Count > 1)
                {
                    _nextRosterTime = now + 1.0f;
                    UpdatePingsOnHost();
                    BroadcastRoster();
                }
            }
            else if (IsConnected && now >= _nextPingKeepalive)
            {
                _nextPingKeepalive = now + 0.5f;
                if (Transport.GetPeerStats(0, out NetPeerStats st) && Players.TryGetValue(LocalPlayerId, out PlayerInfo me))
                {
                    me.PingMs = st.SmoothedRttMs;
                    me.SceneName = GetSafeSceneName();
                }
            }
        }

        private void UpdatePingsOnHost()
        {
            foreach (var kv in Players)
            {
                if (kv.Key == 0) continue;
                if (Transport.GetPeerStats(kv.Key, out NetPeerStats st))
                {
                    kv.Value.PingMs = st.SmoothedRttMs;
                }
            }
        }

        public void SendPacket(byte peerId, PacketType type, DeliveryChannel channel, Action<NetWriter> writeBody)
        {
            if (!IsActive) return;
            _writer.Reset();
            _writer.WriteByte((byte)type);
            writeBody?.Invoke(_writer);
            Transport.Send(peerId, channel, _writer.Buffer, 0, _writer.Length);
        }

        public void SendToHost(PacketType type, DeliveryChannel channel, Action<NetWriter> writeBody)
        {
            if (!IsClient || !IsConnected) return;
            SendPacket(0, type, channel, writeBody);
        }

        public void SendToAllClients(PacketType type, DeliveryChannel channel, Action<NetWriter> writeBody, int excludePeerId = -1)
        {
            if (!IsHost) return;
            _writer.Reset();
            _writer.WriteByte((byte)type);
            writeBody?.Invoke(_writer);
            Transport.SendToAll(channel, _writer.Buffer, 0, _writer.Length, excludePeerId);
        }

        // Sends to host if client, or to all clients if host.
        public void Broadcast(PacketType type, DeliveryChannel channel, Action<NetWriter> writeBody, int excludePeerId = -1)
        {
            if (!IsConnected) return;
            if (IsHost) SendToAllClients(type, channel, writeBody, excludePeerId);
            else SendToHost(type, channel, writeBody);
        }

        public void BroadcastSessionSettings()
        {
            if (!IsHost) return;
            SendToAllClients(PacketType.SessionSettings, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteInt(SessionDifficulty);
                w.WriteBool(FriendlyFire);
                w.WriteBool(SharedPickups);
                w.WriteByte((byte)ReviveMode);
                w.WriteInt(PvpDamagePercent);
                w.WriteBool(WhiplashTeammate);
            });
        }

        public void KickPlayer(byte peerId)
        {
            if (!IsHost || peerId == 0) return;
            SendPacket(peerId, PacketType.KickPlayer, DeliveryChannel.ReliableOrdered, w => w.WriteString("Kicked by host"));
            Transport.DisconnectPeer(peerId, "Kicked by host");
        }

        public void BroadcastLocalAppearance()
        {
            if (!IsConnected) return;
            byte myId = LocalPlayerId;
            if (Players.TryGetValue(myId, out PlayerInfo me))
            {
                me.Name = LocalPlayerName;
                me.WingColor = LocalWingColor;
                me.SkinPreset = LocalSkinPreset;
                me.BodyColor = LocalBodyColor;
            }
            Broadcast(PacketType.PlayerAppearance, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(myId);
                w.WriteString(LocalPlayerName ?? "V1");
                w.WriteNetColor32(LocalWingColor);
                w.WriteByte(LocalSkinPreset);
                w.WriteNetColor32(LocalBodyColor);
            });
            if (IsHost) BroadcastRoster();
        }

        public void BroadcastRoster()
        {
            if (!IsHost) return;
            SendToAllClients(PacketType.PlayerRoster, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteInt(Players.Count);
                foreach (var kv in Players)
                {
                    PlayerInfo p = kv.Value;
                    w.WriteByte(p.Id);
                    w.WriteString(p.Name ?? "Player");
                    w.WriteNetColor32(p.WingColor);
                    w.WriteByte(p.SkinPreset);
                    w.WriteNetColor32(p.BodyColor);
                    w.WriteString(p.SceneName ?? "Main Menu");
                    w.WriteInt(p.Hp);
                    w.WriteBool(p.Dead);
                    w.WriteFloat(p.PingMs);
                    w.WriteInt(p.Kills);
                    w.WriteInt(p.StylePoints);
                    w.WriteInt(p.Deaths);
                }
            });
        }

        private void HandlePeerConnected(byte peerId, string name, IPEndPoint ep)
        {
            if (IsHost)
            {
                PlayerInfo info = new PlayerInfo
                {
                    Id = peerId,
                    Name = string.IsNullOrEmpty(name) ? $"Player{peerId}" : name,
                    WingColor = PickDefaultColor(peerId),
                    SceneName = "Main Menu",
                    Hp = 100
                };
                Players[peerId] = info;
                LastStatus = $"Hosting ({Players.Count}/{MaxPlayers})";
                Plugin.Log?.LogInfo($"[Session] Peer {peerId} ({info.Name}) joined from {ep}");

                BroadcastRoster();
                BroadcastSessionSettings();
                SendToAllClients(PacketType.PlayerJoin, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(info.Id);
                    w.WriteString(info.Name);
                    w.WriteNetColor32(info.WingColor);
                    w.WriteByte(info.SkinPreset);
                    w.WriteNetColor32(info.BodyColor);
                }, peerId);

                // Tell newly joined client about the host's current scene & state.
                MpRuntime.Instance?.OnHostPeerJoined(peerId);
                OnPlayerJoined?.Invoke(peerId, info);
                OnSessionChanged?.Invoke();
            }
            else
            {
                byte myId = Transport.LocalPeerId;
                Players[0] = new PlayerInfo { Id = 0, Name = "Host", WingColor = new Color32(255, 196, 0, 255), SceneName = GetSafeSceneName() };
                Players[myId] = new PlayerInfo
                {
                    Id = myId,
                    Name = LocalPlayerName,
                    WingColor = LocalWingColor,
                    SkinPreset = LocalSkinPreset,
                    BodyColor = LocalBodyColor,
                    SceneName = GetSafeSceneName()
                };
                LastStatus = $"Connected (ID={myId})";
                IsConnectedFast = true;
                Plugin.Log?.LogInfo($"[Session] Connected to host {ep} as peer {myId}");

                // Send our chosen appearance
                SendToHost(PacketType.PlayerAppearance, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(myId);
                    w.WriteString(LocalPlayerName);
                    w.WriteNetColor32(LocalWingColor);
                    w.WriteByte(LocalSkinPreset);
                    w.WriteNetColor32(LocalBodyColor);
                });

                OnPlayerJoined?.Invoke(0, Players[0]);
                OnSessionChanged?.Invoke();
            }
        }

        private void HandlePeerDisconnected(byte peerId, string reason)
        {
            if (IsHost)
            {
                Players.Remove(peerId);
                SendToAllClients(PacketType.PlayerLeave, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(peerId);
                    w.WriteString(reason ?? "");
                });
                BroadcastRoster();
                LastStatus = $"Hosting ({Players.Count}/{MaxPlayers})";
                Plugin.Log?.LogInfo($"[Session] Peer {peerId} left: {reason}");
                OnPlayerLeft?.Invoke(peerId, reason);
                OnSessionChanged?.Invoke();
            }
            else
            {
                Plugin.Log?.LogInfo($"[Session] Disconnected from host: {reason}");
                Disconnect($"Disconnected: {reason}");
            }
        }

        private void HandleConnectRejected(string reason)
        {
            Plugin.Log?.LogWarning($"[Session] Connection rejected: {reason}");
            Disconnect($"Rejected: {reason}");
        }

        private void HandleRawMessage(byte peerId, DeliveryChannel ch, byte[] buf, int off, int len)
        {
            if (len < 1) return;
            try
            {
                NetReader r = new NetReader(buf, off, len);
                PacketType pt = (PacketType)r.ReadByte();
                if (Handlers.TryGetValue(pt, out Action<byte, NetReader> handler))
                {
                    long t0 = PerfProfiler.NowTicks();
                    long e0 = PerfProfiler.NowExternalTicks();
                    handler(peerId, r);
                    long elapsed = Math.Max(0L, (PerfProfiler.NowTicks() - t0) - (PerfProfiler.NowExternalTicks() - e0));
                    double ms = elapsed * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    if (ms > 15.0)
                    {
                        Plugin.Log?.LogInfo($"[Perf] Slow packet {pt}: {ms:F1}ms");
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogError($"[Session] Error handling packet from {peerId}: {ex}");
            }
        }

        private void OnRosterReceived(byte fromPeer, NetReader r)
        {
            if (IsHost) return;
            int count = r.ReadInt();
            var alive = new HashSet<byte>();
            for (int i = 0; i < count; i++)
            {
                byte id = r.ReadByte();
                string name = r.ReadString();
                Color32 col = r.ReadColor32();
                byte skin = r.ReadByte();
                Color32 bodyCol = r.ReadColor32();
                string scene = r.ReadString();
                int hp = r.ReadInt();
                bool dead = r.ReadBool();
                float ping = r.ReadFloat();
                int kills = r.ReadInt();
                int style = r.ReadInt();
                int deaths = r.Remaining >= 4 ? r.ReadInt() : 0;

                alive.Add(id);
                if (!Players.TryGetValue(id, out PlayerInfo p))
                {
                    p = new PlayerInfo { Id = id };
                    Players[id] = p;
                }
                p.Name = name;
                if (id != LocalPlayerId)
                {
                    p.WingColor = col;
                    p.SkinPreset = skin;
                    p.BodyColor = bodyCol;
                }
                else
                {
                    p.WingColor = LocalWingColor;
                    p.SkinPreset = LocalSkinPreset;
                    p.BodyColor = LocalBodyColor;
                }
                p.SceneName = scene;
                p.Hp = hp;
                p.Dead = dead;
                p.PingMs = ping;
                p.Kills = kills;
                p.StylePoints = style;
                p.Deaths = deaths;
            }
            var toRemove = new List<byte>();
            foreach (var kv in Players)
            {
                if (!alive.Contains(kv.Key)) toRemove.Add(kv.Key);
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                byte rem = toRemove[i];
                Players.Remove(rem);
                OnPlayerLeft?.Invoke(rem, "Left");
            }
        }

        private void OnPlayerJoinReceived(byte fromPeer, NetReader r)
        {
            byte id = r.ReadByte();
            string name = r.ReadString();
            Color32 col = r.ReadColor32();
            byte skin = r.Remaining > 0 ? r.ReadByte() : (byte)0;
            Color32 bodyCol = r.Remaining >= 4 ? r.ReadColor32() : new Color32(43, 90, 168, 255);
            if (!Players.TryGetValue(id, out PlayerInfo p))
            {
                p = new PlayerInfo { Id = id };
                Players[id] = p;
            }
            p.Name = name;
            p.WingColor = col;
            p.SkinPreset = skin;
            p.BodyColor = bodyCol;
            OnPlayerJoined?.Invoke(id, p);
        }

        private void OnPlayerLeaveReceived(byte fromPeer, NetReader r)
        {
            byte id = r.ReadByte();
            string reason = r.ReadString();
            Players.Remove(id);
            OnPlayerLeft?.Invoke(id, reason);
        }

        private void OnSessionSettingsReceived(byte fromPeer, NetReader r)
        {
            SessionDifficulty = Mathf.Clamp(r.ReadInt(), 0, 5);
            FriendlyFire = r.ReadBool();
            SharedPickups = r.ReadBool();
            ReviveMode = (ReviveMode)r.ReadByte();
            if (r.Remaining >= 4) PvpDamagePercent = Mathf.Clamp(r.ReadInt(), 1, 500);
            if (r.Remaining >= 1) WhiplashTeammate = r.ReadBool();
            InstanceIsolation.SessionDifficultyOverride = SessionDifficulty;
        }

        private void OnKickReceived(byte fromPeer, NetReader r)
        {
            string reason = r.ReadString();
            Disconnect($"Kicked: {reason}");
        }

        public static string GetSafeSceneName()
        {
            if (Sync.World.AngryLevelBridge.TryGetCurrentLevelDisplayName(out string customName))
                return customName;
            string s = SceneHelper.CurrentScene;
            if (string.IsNullOrEmpty(s))
                s = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            return string.IsNullOrEmpty(s) ? "Main Menu" : s;
        }

        public static bool IsNonLevelSceneName(string scene)
        {
            return string.IsNullOrEmpty(scene) || scene == "Main Menu" || scene == "Bootstrap" || scene == "Intro";
        }

        public static bool IsActiveSceneLoadingOrNonLevel()
        {
            if (!string.IsNullOrEmpty(SceneHelper.PendingScene)) return true;
            string active = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            return IsNonLevelSceneName(active);
        }

        public static Color32 PickDefaultColor(byte peerId)
        {
            switch (peerId % 6)
            {
                case 0: return new Color32(255, 196, 0, 255);
                case 1: return new Color32(0, 212, 255, 255);
                case 2: return new Color32(255, 64, 64, 255);
                case 3: return new Color32(64, 255, 128, 255);
                case 4: return new Color32(200, 96, 255, 255);
                default: return new Color32(255, 140, 0, 255);
            }
        }

        public void Dispose()
        {
            Disconnect();
            Discovery.Dispose();
            Transport.Dispose();
        }
    }
}
