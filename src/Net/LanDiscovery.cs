using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;

namespace UltrakillFullMP.Net
{
    public sealed class LanDiscovery : IDisposable
    {
        private struct RawDiscoveryPacket
        {
            public IPEndPoint Remote;
            public byte[] Data;
            public int Length;
            public double RecvTime;
        }

        private Socket _hostSocket;
        private Thread _hostRxThread;
        private volatile bool _hostRunning;

        private Socket _clientSocket;
        private Thread _clientRxThread;
        private volatile bool _clientRunning;
        private readonly ConcurrentQueue<RawDiscoveryPacket> _clientQueue = new ConcurrentQueue<RawDiscoveryPacket>();
        private readonly ConcurrentQueue<RawDiscoveryPacket> _hostQueue = new ConcurrentQueue<RawDiscoveryPacket>();
        private readonly Dictionary<string, LanServerEntry> _servers = new Dictionary<string, LanServerEntry>();
        private readonly List<LanServerEntry> _cachedList = new List<LanServerEntry>();
        private readonly List<string> _staleKeys = new List<string>();
        private readonly NetWriter _writer = new NetWriter(256);
        private readonly NetWriter _beaconWriter = new NetWriter(256);
        private readonly object _beaconBuildLock = new object();
        private volatile byte[] _cachedBeaconFrame;

        private static volatile IPAddress[] _cachedBroadcastTargets = { IPAddress.Loopback, IPAddress.Broadcast };
        private static double _nextTargetsRefreshAt;
        private static int _targetsRefreshing;

        private volatile int _discoveryPort = NetConstants.DiscoveryPort;
        private int _gamePort = NetConstants.DefaultGamePort;
        private string _hostName = "Host";
        private string _sceneName = "Main Menu";
        private int _difficulty = 2;
        private int _playerCount = 1;
        private int _maxPlayers = NetConstants.MaxPlayersDefault;
        private string _buildTag = "1.0.0";
        private int _forceQueryFlag;
        private int _forceBeaconFlag;

        public IReadOnlyList<LanServerEntry> DiscoveredServers => _cachedList;
        public bool IsAdvertising => _hostRunning;
        public bool IsScanning => _clientRunning;

        public void UpdateHostMetadata(string hostName, string sceneName, int difficulty, int playerCount, int maxPlayers, string buildTag = "1.0.0")
        {
            string hn = string.IsNullOrEmpty(hostName) ? "Host" : hostName;
            string sn = string.IsNullOrEmpty(sceneName) ? "Main Menu" : sceneName;
            string bt = string.IsNullOrEmpty(buildTag) ? "1.0.0" : buildTag;
            bool changed;
            lock (_beaconBuildLock)
            {
                changed = _cachedBeaconFrame == null ||
                    _hostName != hn || _sceneName != sn ||
                    _difficulty != difficulty || _playerCount != playerCount ||
                    _maxPlayers != maxPlayers || _buildTag != bt;
                _hostName = hn;
                _sceneName = sn;
                _difficulty = difficulty;
                _playerCount = playerCount;
                _maxPlayers = maxPlayers;
                _buildTag = bt;
                if (changed)
                {
                    _cachedBeaconFrame = BuildBeaconBytesLocked(0.0);
                }
            }
        }

        public bool StartHostBeacon(int gamePort, string hostName, string sceneName, int difficulty, int playerCount, int maxPlayers, int discoveryPort = NetConstants.DiscoveryPort)
        {
            StopHostBeacon();
            lock (_beaconBuildLock)
            {
                _gamePort = gamePort;
                _cachedBeaconFrame = null;
            }
            _discoveryPort = discoveryPort;
            UpdateHostMetadata(hostName, sceneName, difficulty, playerCount, maxPlayers);
            TriggerBroadcastTargetsRefreshIfNeeded();

            try
            {
                _hostSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                CustomUdpTransport.DisableUdpConnReset(_hostSocket);
                _hostSocket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _hostSocket.EnableBroadcast = true;
                _hostSocket.Bind(new IPEndPoint(IPAddress.Any, _discoveryPort));
                _hostRunning = true;
                Interlocked.Exchange(ref _forceBeaconFlag, 1);
                _hostRxThread = new Thread(HostRxLoop)
                {
                    IsBackground = true,
                    Name = "UKMP_DiscHost"
                };
                _hostRxThread.Start();
                return true;
            }
            catch
            {
                StopHostBeacon();
                return false;
            }
        }

        public void StopHostBeacon()
        {
            _hostRunning = false;
            try { _hostSocket?.Close(); } catch { }
            _hostSocket = null;
            if (_hostRxThread != null)
            {
                try
                {
                    if (Thread.CurrentThread != _hostRxThread)
                        _hostRxThread.Join(200);
                }
                catch { }
                _hostRxThread = null;
            }
            while (_hostQueue.TryDequeue(out _)) { }
        }

        public bool StartClientScan(int discoveryPort = NetConstants.DiscoveryPort)
        {
            StopClientScan();
            _discoveryPort = discoveryPort;
            _servers.Clear();
            _cachedList.Clear();

            TriggerBroadcastTargetsRefreshIfNeeded();

            try
            {
                _clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                CustomUdpTransport.DisableUdpConnReset(_clientSocket);
                _clientSocket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _clientSocket.EnableBroadcast = true;
                _clientSocket.Bind(new IPEndPoint(IPAddress.Any, 0));
                _clientRunning = true;
                Interlocked.Exchange(ref _forceQueryFlag, 1);
                _clientRxThread = new Thread(ClientRxLoop)
                {
                    IsBackground = true,
                    Name = "UKMP_DiscClient"
                };
                _clientRxThread.Start();
                return true;
            }
            catch
            {
                StopClientScan();
                return false;
            }
        }

        public void StopClientScan()
        {
            _clientRunning = false;
            try { _clientSocket?.Close(); } catch { }
            _clientSocket = null;
            if (_clientRxThread != null)
            {
                try
                {
                    if (Thread.CurrentThread != _clientRxThread)
                        _clientRxThread.Join(200);
                }
                catch { }
                _clientRxThread = null;
            }
            while (_clientQueue.TryDequeue(out _)) { }
        }

        public void ClearServers()
        {
            _servers.Clear();
            _cachedList.Clear();
        }

        public void ForceQueryNow()
        {
            Interlocked.Exchange(ref _forceQueryFlag, 1);
        }

        public void Poll()
        {
            double now = NetLagSimulator.NowSeconds;

            if (_hostRunning)
            {
                while (_hostQueue.TryDequeue(out RawDiscoveryPacket pkt))
                {
                    HandleHostQuery(pkt);
                }
            }

            if (_clientRunning)
            {
                while (_clientQueue.TryDequeue(out RawDiscoveryPacket pkt))
                {
                    HandleClientBeacon(pkt);
                }

                // Prune stale entries (> 5s)
                bool dirty = false;
                _staleKeys.Clear();
                foreach (var kv in _servers)
                {
                    if (now - kv.Value.LastSeenTime > 5.0)
                    {
                        _staleKeys.Add(kv.Key);
                        dirty = true;
                    }
                }
                for (int i = 0; i < _staleKeys.Count; i++)
                {
                    _servers.Remove(_staleKeys[i]);
                }
                if (dirty)
                {
                    RebuildCachedList();
                }
            }
        }

        private void HostRxLoop()
        {
            byte[] buf = new byte[512];
            double nextBeaconTime = 0.0;
            while (_hostRunning)
            {
                Socket s = _hostSocket;
                if (s == null) break;
                try
                {
                    double now = NetLagSimulator.NowSeconds;
                    if (Interlocked.Exchange(ref _forceBeaconFlag, 0) != 0 || now >= nextBeaconTime)
                    {
                        nextBeaconTime = now + 1.0;
                        TriggerBroadcastTargetsRefreshIfNeeded();
                        byte[] beacon = _cachedBeaconFrame;
                        if (beacon != null)
                        {
                            SendFrameToTargets(s, beacon, beacon.Length, _discoveryPort);
                        }
                    }

                    if (!s.Poll(250000, SelectMode.SelectRead))
                        continue;

                    EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    int n = s.ReceiveFrom(buf, 0, buf.Length, SocketFlags.None, ref remote);
                    if (n <= 0) continue;
                    byte[] copy = new byte[n];
                    Buffer.BlockCopy(buf, 0, copy, 0, n);
                    _hostQueue.Enqueue(new RawDiscoveryPacket
                    {
                        Remote = (IPEndPoint)remote,
                        Data = copy,
                        Length = n,
                        RecvTime = NetLagSimulator.NowSeconds
                    });
                }
                catch (SocketException)
                {
                    if (!_hostRunning) break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
            }
        }

        private void ClientRxLoop()
        {
            byte[] buf = new byte[512];
            NetWriter queryWriter = new NetWriter(32);
            double nextQueryTime = 0.0;
            while (_clientRunning)
            {
                Socket s = _clientSocket;
                if (s == null) break;
                try
                {
                    double now = NetLagSimulator.NowSeconds;
                    if (Interlocked.Exchange(ref _forceQueryFlag, 0) != 0 || now >= nextQueryTime)
                    {
                        nextQueryTime = now + 1.0;
                        TriggerBroadcastTargetsRefreshIfNeeded();
                        queryWriter.Reset();
                        queryWriter.WriteUInt(NetConstants.ProtocolMagic);
                        queryWriter.WriteByte((byte)ControlOp.LanQuery);
                        queryWriter.WriteUShort(NetConstants.ProtocolVersion);
                        queryWriter.WriteDouble(now);
                        SendFrameToTargets(s, queryWriter.Buffer, queryWriter.Length, _discoveryPort);
                    }

                    if (!s.Poll(250000, SelectMode.SelectRead))
                        continue;

                    EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    int n = s.ReceiveFrom(buf, 0, buf.Length, SocketFlags.None, ref remote);
                    if (n <= 0) continue;
                    byte[] copy = new byte[n];
                    Buffer.BlockCopy(buf, 0, copy, 0, n);
                    _clientQueue.Enqueue(new RawDiscoveryPacket
                    {
                        Remote = (IPEndPoint)remote,
                        Data = copy,
                        Length = n,
                        RecvTime = NetLagSimulator.NowSeconds
                    });
                }
                catch (SocketException)
                {
                    if (!_clientRunning) break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
            }
        }

        private static void SendFrameToTargets(Socket s, byte[] data, int length, int port)
        {
            IPAddress[] targets = _cachedBroadcastTargets;
            for (int i = 0; i < targets.Length; i++)
            {
                try
                {
                    s.SendTo(data, 0, length, SocketFlags.None, new IPEndPoint(targets[i], port));
                }
                catch { }
            }
        }

        private void HandleHostQuery(RawDiscoveryPacket pkt)
        {
            if (pkt.Length < 15) return;
            try
            {
                NetReader r = new NetReader(pkt.Data, 0, pkt.Length);
                if (r.ReadUInt() != NetConstants.ProtocolMagic) return;
                byte op = r.ReadByte();
                if (op != (byte)ControlOp.LanQuery) return;
                ushort ver = r.ReadUShort();
                if (ver != NetConstants.ProtocolVersion) return;
                double queryTimestamp = r.ReadDouble();
                byte[] beacon = BuildBeaconBytes(queryTimestamp);
                _hostSocket?.SendTo(beacon, 0, beacon.Length, SocketFlags.None, pkt.Remote);
            }
            catch { }
        }

        private byte[] BuildBeaconBytes(double echoTimestamp)
        {
            lock (_beaconBuildLock)
            {
                return BuildBeaconBytesLocked(echoTimestamp);
            }
        }

        private byte[] BuildBeaconBytesLocked(double echoTimestamp)
        {
            _beaconWriter.Reset();
            _beaconWriter.WriteUInt(NetConstants.ProtocolMagic);
            _beaconWriter.WriteByte((byte)ControlOp.LanBeacon);
            _beaconWriter.WriteUShort(NetConstants.ProtocolVersion);
            _beaconWriter.WriteDouble(echoTimestamp);
            _beaconWriter.WriteInt(_gamePort);
            _beaconWriter.WriteString(_hostName);
            _beaconWriter.WriteString(_sceneName);
            _beaconWriter.WriteInt(_difficulty);
            _beaconWriter.WriteInt(_playerCount);
            _beaconWriter.WriteInt(_maxPlayers);
            _beaconWriter.WriteString(_buildTag);
            return _beaconWriter.ToArray();
        }

        private void HandleClientBeacon(RawDiscoveryPacket pkt)
        {
            if (pkt.Length < 19) return;
            try
            {
                NetReader r = new NetReader(pkt.Data, 0, pkt.Length);
                if (r.ReadUInt() != NetConstants.ProtocolMagic) return;
                byte op = r.ReadByte();
                if (op != (byte)ControlOp.LanBeacon) return;
                if (r.ReadUShort() != NetConstants.ProtocolVersion) return;
                double echoTs = r.ReadDouble();
                int gamePort = r.ReadInt();
                string hostName = r.ReadString();
                string sceneName = r.ReadString();
                int difficulty = r.ReadInt();
                int playerCount = r.ReadInt();
                int maxPlayers = r.ReadInt();
                string buildTag = r.ReadString();

                float pingMs = echoTs > 0.0 ? (float)Math.Max(0.0, (pkt.RecvTime - echoTs) * 1000.0) : -1f;
                string key = $"{pkt.Remote.Address}:{gamePort}";

                if (!_servers.TryGetValue(key, out LanServerEntry entry))
                {
                    entry = new LanServerEntry();
                    _servers[key] = entry;
                }
                entry.EndPoint = new IPEndPoint(pkt.Remote.Address, gamePort);
                entry.GamePort = gamePort;
                entry.HostName = hostName;
                entry.SceneName = sceneName;
                entry.Difficulty = difficulty;
                entry.PlayerCount = playerCount;
                entry.MaxPlayers = maxPlayers;
                entry.BuildTag = buildTag;
                if (pingMs >= 0f) entry.PingMs = pingMs;
                entry.LastSeenTime = pkt.RecvTime;

                RebuildCachedList();
            }
            catch { }
        }

        private void RebuildCachedList()
        {
            _cachedList.Clear();
            foreach (var kv in _servers)
            {
                _cachedList.Add(kv.Value);
            }
            _cachedList.Sort((a, b) => string.Compare(a.HostName, b.HostName, StringComparison.OrdinalIgnoreCase));
        }

        private static void TriggerBroadcastTargetsRefreshIfNeeded()
        {
            double now = NetLagSimulator.NowSeconds;
            if (now < _nextTargetsRefreshAt) return;
            if (Interlocked.CompareExchange(ref _targetsRefreshing, 1, 0) != 0) return;
            _nextTargetsRefreshAt = now + 30.0;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    _cachedBroadcastTargets = ComputeBroadcastTargets();
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _targetsRefreshing, 0);
                }
            });
        }

        public static List<IPAddress> GetBroadcastTargets()
        {
            TriggerBroadcastTargetsRefreshIfNeeded();
            return new List<IPAddress>(_cachedBroadcastTargets);
        }

        private static IPAddress[] ComputeBroadcastTargets()
        {
            List<IPAddress> list = new List<IPAddress>(8)
            {
                IPAddress.Loopback,
                IPAddress.Broadcast
            };

            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic.OperationalStatus != OperationalStatus.Up)
                        continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        continue;
                    IPInterfaceProperties props = nic.GetIPProperties();
                    foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork)
                            continue;
                        IPAddress mask = ua.IPv4Mask;
                        if (mask == null) continue;
                        byte[] ipBytes = ua.Address.GetAddressBytes();
                        byte[] maskBytes = mask.GetAddressBytes();
                        byte[] bcast = new byte[4];
                        for (int b = 0; b < 4; b++)
                        {
                            bcast[b] = (byte)(ipBytes[b] | (~maskBytes[b] & 0xFF));
                        }
                        IPAddress addr = new IPAddress(bcast);
                        if (!list.Contains(addr))
                            list.Add(addr);
                    }
                }
            }
            catch { }

            return list.ToArray();
        }

        public void Dispose()
        {
            StopHostBeacon();
            StopClientScan();
        }
    }
}
