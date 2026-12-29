using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace UltrakillFullMP.Net
{
    public sealed class CustomUdpTransport : IDisposable
    {
        private const byte FlagFragmented = 1;
        private const byte FlagAckOnly = 2;
        private const int MaxInboundQueueDepth = 8192;
        private const int OrderedRecvWindow = 256;
        private const int DuplicateBitmapWords = 4; // 256 bits

        private struct RawDatagram
        {
            public IPEndPoint EndPoint;
            public byte[] Data;
            public int Length;
            public double RecvTime;
            public bool Pooled;
        }

        private sealed class PendingReliable
        {
            public ushort Seq;
            public byte[] Frame;
            public int Length;
            public double FirstSent;
            public double LastSent;
            public int Attempts;
            public uint LastAckedSeen;
        }

        private sealed class ReliableChannelState
        {
            public readonly DeliveryChannel Channel;
            public ushort NextSendSeq = 1;
            public readonly Dictionary<ushort, PendingReliable> InFlight = new Dictionary<ushort, PendingReliable>();
            public readonly Queue<QueuedMessage> SendBacklog = new Queue<QueuedMessage>();

            // Receiver state
            public bool HasRecvAny;
            public ushort HighestRecvSeq;
            public uint RecvMask32; // bits for HighestRecvSeq - 1 .. HighestRecvSeq - 32
            public bool AckDirty;
            public double FirstUnackedTime;
            public double LastAckSentTime;

            // Ordered receiver state
            public bool HasDeliveredAnyOrdered;
            public ushort NextExpectedOrderedSeq = 1;
            public readonly Dictionary<ushort, ReorderEntry> ReorderBuffer = new Dictionary<ushort, ReorderEntry>();

            // Unordered receiver duplicate filter (256-bit window behind HighestRecvSeq)
            public readonly ulong[] DupBits = new ulong[DuplicateBitmapWords];

            public ReliableChannelState(DeliveryChannel channel)
            {
                Channel = channel;
            }

            public void Reset()
            {
                NextSendSeq = 1;
                InFlight.Clear();
                SendBacklog.Clear();
                HasRecvAny = false;
                HighestRecvSeq = 0;
                RecvMask32 = 0;
                AckDirty = false;
                FirstUnackedTime = 0;
                LastAckSentTime = 0;
                HasDeliveredAnyOrdered = false;
                NextExpectedOrderedSeq = 1;
                ReorderBuffer.Clear();
                Array.Clear(DupBits, 0, DupBits.Length);
            }

            public ushort BuildAck(out uint ackBits)
            {
                if (!HasRecvAny)
                {
                    ackBits = 0;
                    return 0;
                }
                if (Channel == DeliveryChannel.ReliableOrdered)
                {
                    ushort cumAck = HasDeliveredAnyOrdered ? PrevSeq(NextExpectedOrderedSeq) : (ushort)0;
                    uint sack = 0u;
                    if (ReorderBuffer.Count > 0)
                    {
                        ushort probe = NextSeq(NextExpectedOrderedSeq);
                        for (int b = 0; b < 32; b++)
                        {
                            if (ReorderBuffer.ContainsKey(probe))
                                sack |= (1u << b);
                            probe = NextSeq(probe);
                        }
                    }
                    ackBits = sack;
                    return cumAck;
                }
                ackBits = RecvMask32;
                return HighestRecvSeq;
            }

            public void RecordReceivedForAck(ushort seq, double now)
            {
                if (!HasRecvAny)
                {
                    HasRecvAny = true;
                    HighestRecvSeq = seq;
                    RecvMask32 = 0;
                    MarkDirty(now);
                    return;
                }

                short diff = SeqMath.Diff(seq, HighestRecvSeq);
                if (diff > 0)
                {
                    if (diff < 32)
                    {
                        RecvMask32 = (RecvMask32 << diff) | (1u << (diff - 1));
                    }
                    else if (diff == 32)
                    {
                        RecvMask32 = 1u << 31;
                    }
                    else
                    {
                        RecvMask32 = 0;
                    }
                    HighestRecvSeq = seq;
                }
                else if (diff < 0)
                {
                    int back = -diff;
                    if (back <= 32)
                    {
                        RecvMask32 |= (1u << (back - 1));
                    }
                }
                MarkDirty(now);
            }

            private void MarkDirty(double now)
            {
                if (!AckDirty)
                {
                    AckDirty = true;
                    FirstUnackedTime = now;
                }
            }

            public bool CheckAndMarkUnorderedDup(ushort seq)
            {
                if (!HasRecvAny)
                {
                    return false;
                }
                short diff = SeqMath.Diff(seq, HighestRecvSeq);
                if (diff > 0)
                {
                    ShiftDupBits(diff);
                    return false;
                }
                if (diff == 0)
                {
                    return true;
                }
                int back = -diff;
                if (back >= 256)
                {
                    return true; // Too old, drop as dup/stale.
                }
                int word = back >> 6;
                int bit = back & 63;
                ulong mask = 1UL << bit;
                if ((DupBits[word] & mask) != 0UL)
                    return true;
                DupBits[word] |= mask;
                return false;
            }

            public void InitializeFirstUnordered(ushort seq)
            {
                Array.Clear(DupBits, 0, DupBits.Length);
                DupBits[0] = 1UL;
            }

            private void ShiftDupBits(int shift)
            {
                if (shift >= 256)
                {
                    Array.Clear(DupBits, 0, DupBits.Length);
                    DupBits[0] = 1UL;
                    return;
                }
                int wordShift = shift >> 6;
                int bitShift = shift & 63;
                for (int i = DuplicateBitmapWords - 1; i >= 0; i--)
                {
                    int src = i - wordShift;
                    ulong val = 0UL;
                    if (src >= 0)
                    {
                        val = DupBits[src] << bitShift;
                        if (bitShift > 0 && src - 1 >= 0)
                        {
                            val |= DupBits[src - 1] >> (64 - bitShift);
                        }
                    }
                    DupBits[i] = val;
                }
                DupBits[0] |= 1UL;
            }
        }

        private struct ReorderEntry
        {
            public bool Fragmented;
            public ushort FragGroupId;
            public byte FragIndex;
            public byte FragCount;
            public byte[] Payload;
        }

        private struct QueuedMessage
        {
            public byte[] Payload;
            public int Offset;
            public int Length;
            public bool Fragmented;
            public ushort FragGroupId;
            public byte FragIndex;
            public byte FragCount;
        }

        private sealed class FragmentAssembly
        {
            public byte[][] Parts;
            public int Received;
            public int TotalBytes;
            public double LastUpdateTime;
        }

        private sealed class PeerState
        {
            public byte PeerId;
            public ushort SessionToken;
            public ulong ClientNonce;
            public string Name;
            public IPEndPoint EndPoint;
            public bool Connected;
            public double LastRecvTime;
            public double LastPingSentTime;

            // Unreliable sequenced
            public ushort NextUnrelSendSeq = 1;
            public bool HasUnrelRecv;
            public ushort LastUnrelRecvSeq;

            // Reliable channels
            public readonly ReliableChannelState Ordered = new ReliableChannelState(DeliveryChannel.ReliableOrdered);
            public readonly ReliableChannelState Unordered = new ReliableChannelState(DeliveryChannel.ReliableUnordered);
            public ushort NextFragGroupId = 1;
            public readonly Dictionary<uint, FragmentAssembly> Fragments = new Dictionary<uint, FragmentAssembly>();

            // Timing & stats
            public bool HasRttSample;
            public double RttSec = 0.025;
            public double SrttSec = 0.025;
            public double RttVarSec = 0.015;
            public double ClockOffsetSec;
            public bool HasClockOffset;

            public long PacketsSent;
            public long PacketsRecv;
            public long Retransmissions;
            public long DroppedOutOfOrder;
            public long BytesSentWindow;
            public long BytesRecvWindow;
            public double WindowStartTime;
            public float BytesSentPerSec;
            public float BytesRecvPerSec;
            public long SentReliableCount;
            public long RetriedReliableCount;

            public double GetRtoSeconds()
            {
                double rto = SrttSec + 4.0 * RttVarSec;
                if (rto < 0.050) rto = 0.050;
                if (rto > 1.500) rto = 1.500;
                return rto;
            }

            public void UpdateRtt(double rttSec, double t1, double t2, double t3, double t4)
            {
                if (rttSec < 0.0) rttSec = 0.0;
                if (rttSec > 10.0) rttSec = 10.0;
                RttSec = rttSec;
                if (!HasRttSample)
                {
                    HasRttSample = true;
                    SrttSec = rttSec;
                    RttVarSec = rttSec * 0.5;
                }
                else
                {
                    double err = Math.Abs(SrttSec - rttSec);
                    RttVarSec = 0.75 * RttVarSec + 0.25 * err;
                    SrttSec = 0.875 * SrttSec + 0.125 * rttSec;
                }

                double offset = ((t2 - t1) + (t3 - t4)) * 0.5;
                if (!HasClockOffset)
                {
                    HasClockOffset = true;
                    ClockOffsetSec = offset;
                }
                else
                {
                    ClockOffsetSec = 0.85 * ClockOffsetSec + 0.15 * offset;
                }
            }

            public void TickBandwidth(double now)
            {
                double dt = now - WindowStartTime;
                if (dt >= 1.0)
                {
                    BytesSentPerSec = (float)(BytesSentWindow / dt);
                    BytesRecvPerSec = (float)(BytesRecvWindow / dt);
                    BytesSentWindow = 0;
                    BytesRecvWindow = 0;
                    WindowStartTime = now;
                }
            }

            public NetPeerStats ToStats(long crcFailures)
            {
                float lossPct = 0f;
                if (SentReliableCount > 0)
                {
                    lossPct = (float)Math.Min(100.0, (RetriedReliableCount * 100.0) / SentReliableCount);
                }
                return new NetPeerStats
                {
                    RttMs = (float)(RttSec * 1000.0),
                    SmoothedRttMs = (float)(SrttSec * 1000.0),
                    JitterMs = (float)(RttVarSec * 1000.0),
                    ClockOffsetSec = ClockOffsetSec,
                    PacketLossPct = lossPct,
                    PacketsSent = PacketsSent,
                    PacketsRecv = PacketsRecv,
                    Retransmissions = Retransmissions,
                    BytesSentPerSec = BytesSentPerSec,
                    BytesRecvPerSec = BytesRecvPerSec,
                    ReliableInFlight = Ordered.InFlight.Count + Unordered.InFlight.Count,
                    PendingFragments = Fragments.Count,
                    DroppedOutOfOrder = DroppedOutOfOrder,
                    CrcFailures = crcFailures
                };
            }
        }

        private Socket _socket;
        private Thread _rxThread;
        private volatile bool _running;
        private readonly ConcurrentQueue<RawDatagram> _rawInbound = new ConcurrentQueue<RawDatagram>();
        private readonly ConcurrentBag<byte[]> _rxBufPool = new ConcurrentBag<byte[]>();
        private int _rxPoolCount;
        private readonly byte[] _unrelTxBuf = new byte[2048];
        private int _rawInboundCount;
        private readonly List<NetLagSimulator.DelayedPacket> _dueInbound = new List<NetLagSimulator.DelayedPacket>(64);
        private readonly List<NetLagSimulator.DelayedPacket> _dueOutbound = new List<NetLagSimulator.DelayedPacket>(64);
        private readonly List<ushort> _tmpRemoveSeqs = new List<ushort>(64);
        private readonly List<uint> _tmpRemoveFrags = new List<uint>(16);
        private readonly List<byte> _tmpPeerIds = new List<byte>(16);
        private readonly NetWriter _txScratch = new NetWriter(NetConstants.MaxDatagramBytes);
        private readonly Random _tokenRng = new Random(Environment.TickCount ^ Guid.NewGuid().GetHashCode());

        private readonly Dictionary<byte, PeerState> _peersById = new Dictionary<byte, PeerState>();
        private readonly Dictionary<IPEndPoint, PeerState> _peersByEp = new Dictionary<IPEndPoint, PeerState>();

        private bool _isHost;
        private bool _isClient;
        private int _maxPeers = NetConstants.MaxPlayersDefault;
        private int _localPort;
        private double _timeoutSec = NetConstants.DefaultTimeoutSec;
        private long _crcFailures;
        private long _totalSent;
        private long _totalRecv;

        // Client connect state
        private IPEndPoint _targetHostEp;
        private string _localName = "Player";
        private ulong _clientNonce;
        private bool _connecting;
        private double _nextConnectReqTime;
        private int _connectAttempts;
        private byte _assignedLocalPeerId;
        private ushort _clientSessionToken;

        public NetLagSimulator LagSimulator { get; } = new NetLagSimulator();
        public bool IsRunning => _running;
        public bool IsHost => _isHost;
        public bool IsClient => _isClient;
        public bool IsConnected => _isClient && _peersById.TryGetValue(0, out PeerState hp) && hp.Connected;
        public int LocalPort => _localPort;
        public byte LocalPeerId => _isHost ? (byte)0 : _assignedLocalPeerId;
        public int ConnectedPeerCount
        {
            get
            {
                int c = 0;
                foreach (var kv in _peersById)
                {
                    if (kv.Value.Connected) c++;
                }
                return c;
            }
        }
        public double TimeoutSeconds
        {
            get => _timeoutSec;
            set => _timeoutSec = Math.Max(1.0, value);
        }
        public double HostServerTime
        {
            get
            {
                double now = NetLagSimulator.NowSeconds;
                if (_isClient && _peersById.TryGetValue(0, out PeerState hp) && hp.HasClockOffset)
                {
                    return now + hp.ClockOffsetSec;
                }
                return now;
            }
        }

        public event Action<byte, string, IPEndPoint> OnPeerConnected;
        public event Action<byte, string> OnPeerDisconnected;
        public event Action<string> OnConnectRejected;
        public event Action<byte, DeliveryChannel, byte[], int, int> OnMessageReceived;
        public event Action<string> OnLog;

        public static void DisableUdpConnReset(Socket socket)
        {
            try
            {
                const int SIO_UDP_CONNRESET = unchecked((int)0x9800000C);
                socket.IOControl(SIO_UDP_CONNRESET, new byte[] { 0, 0, 0, 0 }, null);
            }
            catch
            {
                // Ignore on non-Windows platforms.
            }
        }

        public bool StartHost(int port, int maxPeers = NetConstants.MaxPlayersDefault, string hostName = "Host")
        {
            Stop();
            try
            {
                _isHost = true;
                _isClient = false;
                _maxPeers = Math.Max(1, Math.Min(32, maxPeers));
                _localName = string.IsNullOrEmpty(hostName) ? "Host" : hostName;
                _assignedLocalPeerId = 0;
                BindSocket(port);
                return true;
            }
            catch (Exception ex)
            {
                Log($"StartHost failed on port {port}: {ex.Message}");
                Stop();
                return false;
            }
        }

        public bool StartClient(string host, int port, string playerName = "Player")
        {
            Stop();
            try
            {
                IPAddress ip;
                if (!IPAddress.TryParse(host, out ip))
                {
                    IPAddress[] addrs = Dns.GetHostAddresses(host);
                    ip = null;
                    for (int i = 0; i < addrs.Length; i++)
                    {
                        if (addrs[i].AddressFamily == AddressFamily.InterNetwork)
                        {
                            ip = addrs[i];
                            break;
                        }
                    }
                    if (ip == null)
                        throw new Exception($"Could not resolve IPv4 address for '{host}'");
                }

                _isHost = false;
                _isClient = true;
                _localName = string.IsNullOrEmpty(playerName) ? "Player" : playerName;
                _targetHostEp = new IPEndPoint(ip, port);
                _clientNonce = NextNonce();
                _connecting = true;
                _connectAttempts = 0;
                _nextConnectReqTime = 0.0;
                _assignedLocalPeerId = 0;
                _clientSessionToken = 0;

                BindSocket(0);
                return true;
            }
            catch (Exception ex)
            {
                Log($"StartClient failed ({host}:{port}): {ex.Message}");
                Stop();
                return false;
            }
        }

        private void BindSocket(int port)
        {
            _socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            DisableUdpConnReset(_socket);
            _socket.SendBufferSize = 1024 * 1024;
            _socket.ReceiveBufferSize = 1024 * 1024;
            _socket.EnableBroadcast = true;
            _socket.Bind(new IPEndPoint(IPAddress.Any, port));
            _localPort = ((IPEndPoint)_socket.LocalEndPoint).Port;
            _running = true;
            _rxThread = new Thread(ReceiveLoop)
            {
                IsBackground = true,
                Name = "UKMP_UdpRx"
            };
            _rxThread.Start();
        }

        public void Stop(bool sendDisconnect = true)
        {
            if (sendDisconnect && _running && _socket != null)
            {
                SendDisconnectBurst();
            }

            _running = false;
            _connecting = false;

            try
            {
                _socket?.Close();
            }
            catch { }
            _socket = null;

            if (_rxThread != null)
            {
                try
                {
                    if (Thread.CurrentThread != _rxThread)
                        _rxThread.Join(300);
                }
                catch { }
                _rxThread = null;
            }

            while (_rawInbound.TryDequeue(out _)) { }
            _rawInboundCount = 0;
            LagSimulator.Clear();
            _peersById.Clear();
            _peersByEp.Clear();
            _isHost = false;
            _isClient = false;
            _localPort = 0;
        }

        public void Dispose()
        {
            Stop(true);
        }

        private void SendDisconnectBurst()
        {
            foreach (var kv in _peersById)
            {
                PeerState peer = kv.Value;
                if (!peer.Connected) continue;
                byte[] frame = BuildControlFrame(peer.SessionToken, ControlOp.Disconnect, null, 0);
                for (int i = 0; i < 3; i++)
                {
                    SendRawImmediate(peer.EndPoint, frame, frame.Length);
                }
            }
        }

        public void DisconnectPeer(byte peerId, string reason = "Kicked")
        {
            if (!_peersById.TryGetValue(peerId, out PeerState peer))
                return;
            byte[] frame = BuildControlFrame(peer.SessionToken, ControlOp.Disconnect, null, 0);
            for (int i = 0; i < 3; i++)
            {
                SendRawImmediate(peer.EndPoint, frame, frame.Length);
            }
            RemovePeer(peer, reason);
        }

        public bool GetPeerStats(byte peerId, out NetPeerStats stats)
        {
            if (_peersById.TryGetValue(peerId, out PeerState peer))
            {
                stats = peer.ToStats(Interlocked.Read(ref _crcFailures));
                return true;
            }
            stats = default;
            return false;
        }

        public NetPeerStats GetAggregateStats()
        {
            NetPeerStats agg = new NetPeerStats();
            int count = 0;
            foreach (var kv in _peersById)
            {
                NetPeerStats s = kv.Value.ToStats(0);
                agg.RttMs += s.RttMs;
                agg.SmoothedRttMs += s.SmoothedRttMs;
                agg.JitterMs += s.JitterMs;
                agg.PacketLossPct += s.PacketLossPct;
                agg.PacketsSent += s.PacketsSent;
                agg.PacketsRecv += s.PacketsRecv;
                agg.Retransmissions += s.Retransmissions;
                agg.BytesSentPerSec += s.BytesSentPerSec;
                agg.BytesRecvPerSec += s.BytesRecvPerSec;
                agg.ReliableInFlight += s.ReliableInFlight;
                agg.PendingFragments += s.PendingFragments;
                agg.DroppedOutOfOrder += s.DroppedOutOfOrder;
                count++;
            }
            if (count > 0)
            {
                agg.RttMs /= count;
                agg.SmoothedRttMs /= count;
                agg.JitterMs /= count;
                agg.PacketLossPct /= count;
            }
            agg.CrcFailures = Interlocked.Read(ref _crcFailures);
            return agg;
        }

        public IEnumerable<byte> GetConnectedPeerIds()
        {
            _tmpPeerIds.Clear();
            foreach (var kv in _peersById)
            {
                if (kv.Value.Connected)
                    _tmpPeerIds.Add(kv.Key);
            }
            return _tmpPeerIds;
        }

        public bool Send(byte peerId, DeliveryChannel channel, byte[] payload, int offset, int length)
        {
            if (!_running || payload == null || length < 0)
                return false;
            if (!_peersById.TryGetValue(peerId, out PeerState peer) || !peer.Connected)
                return false;
            if (length > NetConstants.MaxFragmentedMessageBytes)
            {
                Log($"Message too large ({length} > {NetConstants.MaxFragmentedMessageBytes})");
                return false;
            }

            double now = NetLagSimulator.NowSeconds;

            if (channel == DeliveryChannel.UnreliableSequenced)
            {
                if (length > NetConstants.MaxPayloadPerDatagram)
                {
                    Log($"UnreliableSequenced payload too large ({length} > {NetConstants.MaxPayloadPerDatagram})");
                    return false;
                }
                ushort seq = peer.NextUnrelSendSeq++;
                if (peer.NextUnrelSendSeq == 0) peer.NextUnrelSendSeq = 1;
                if (!LagSimulator.Enabled)
                {
                    int frameLen = WriteDataFrameInto(_unrelTxBuf, DeliveryChannel.UnreliableSequenced, 0, peer.SessionToken, seq, 0, 0, false, 0, 0, 0, payload, offset, length);
                    QueueOutboundFast(peer, _unrelTxBuf, frameLen);
                }
                else
                {
                    byte[] frame = BuildDataFrame(DeliveryChannel.UnreliableSequenced, 0, peer.SessionToken, seq, 0, 0, false, 0, 0, 0, payload, offset, length);
                    QueueOutbound(peer, frame, frame.Length, now);
                }
                return true;
            }

            if (channel == DeliveryChannel.Unreliable)
            {
                if (length > NetConstants.MaxPayloadPerDatagram)
                {
                    Log($"Unreliable payload too large ({length} > {NetConstants.MaxPayloadPerDatagram})");
                    return false;
                }
                if (!LagSimulator.Enabled)
                {
                    int frameLen = WriteDataFrameInto(_unrelTxBuf, DeliveryChannel.Unreliable, 0, peer.SessionToken, 0, 0, 0, false, 0, 0, 0, payload, offset, length);
                    QueueOutboundFast(peer, _unrelTxBuf, frameLen);
                }
                else
                {
                    byte[] frame = BuildDataFrame(DeliveryChannel.Unreliable, 0, peer.SessionToken, 0, 0, 0, false, 0, 0, 0, payload, offset, length);
                    QueueOutbound(peer, frame, frame.Length, now);
                }
                return true;
            }

            ReliableChannelState ch = channel == DeliveryChannel.ReliableOrdered ? peer.Ordered : peer.Unordered;

            if (length <= NetConstants.MaxPayloadPerDatagram)
            {
                byte[] copy = new byte[length];
                if (length > 0)
                    Buffer.BlockCopy(payload, offset, copy, 0, length);
                EnqueueReliablePiece(peer, ch, new QueuedMessage
                {
                    Payload = copy,
                    Offset = 0,
                    Length = length,
                    Fragmented = false
                }, now);
            }
            else
            {
                int chunkSize = NetConstants.MaxPayloadPerDatagram;
                int fragCount = (length + chunkSize - 1) / chunkSize;
                if (fragCount > 255)
                {
                    Log($"Too many fragments: {fragCount}");
                    return false;
                }
                ushort groupId = peer.NextFragGroupId++;
                if (peer.NextFragGroupId == 0) peer.NextFragGroupId = 1;
                for (int i = 0; i < fragCount; i++)
                {
                    int srcOff = offset + i * chunkSize;
                    int chunkLen = Math.Min(chunkSize, length - i * chunkSize);
                    byte[] copy = new byte[chunkLen];
                    Buffer.BlockCopy(payload, srcOff, copy, 0, chunkLen);
                    EnqueueReliablePiece(peer, ch, new QueuedMessage
                    {
                        Payload = copy,
                        Offset = 0,
                        Length = chunkLen,
                        Fragmented = true,
                        FragGroupId = groupId,
                        FragIndex = (byte)i,
                        FragCount = (byte)fragCount
                    }, now);
                }
            }

            return true;
        }

        public void SendToAll(DeliveryChannel channel, byte[] payload, int offset, int length, int excludePeerId = -1)
        {
            _tmpPeerIds.Clear();
            foreach (var kv in _peersById)
            {
                if (kv.Value.Connected && kv.Key != excludePeerId)
                    _tmpPeerIds.Add(kv.Key);
            }
            for (int i = 0; i < _tmpPeerIds.Count; i++)
            {
                Send(_tmpPeerIds[i], channel, payload, offset, length);
            }
        }

        public void SendToHost(DeliveryChannel channel, byte[] payload, int offset, int length)
        {
            if (_isClient)
            {
                Send(0, channel, payload, offset, length);
            }
        }

        private static ushort NextSeq(ushort s) => s == 65535 ? (ushort)1 : (ushort)(s + 1);
        private static ushort PrevSeq(ushort s) => s <= 1 ? (ushort)65535 : (ushort)(s - 1);

        private static ushort AdvanceSeq(ushort s, int steps)
        {
            ushort cur = s;
            for (int i = 0; i < steps; i++) cur = NextSeq(cur);
            return cur;
        }

        private static bool CanSendOnChannel(ReliableChannelState ch)
        {
            if (ch.Channel == DeliveryChannel.ReliableOrdered)
            {
                return ch.InFlight.Count < NetConstants.MaxReliableInFlight;
            }
            if (ch.InFlight.Count >= 32)
            {
                return false;
            }
            if (ch.InFlight.Count > 0)
            {
                ushort oldest = 0;
                bool hasOldest = false;
                foreach (var kv in ch.InFlight)
                {
                    if (!hasOldest || SeqMath.Diff(oldest, kv.Key) > 0)
                    {
                        oldest = kv.Key;
                        hasOldest = true;
                    }
                }
                if (hasOldest && SeqMath.Diff(ch.NextSendSeq, oldest) >= 31)
                {
                    return false;
                }
            }
            return true;
        }

        private void EnqueueReliablePiece(PeerState peer, ReliableChannelState ch, QueuedMessage msg, double now)
        {
            if (CanSendOnChannel(ch) && ch.SendBacklog.Count == 0)
            {
                TransmitReliablePiece(peer, ch, msg, now);
            }
            else
            {
                ch.SendBacklog.Enqueue(msg);
            }
        }

        private void TransmitReliablePiece(PeerState peer, ReliableChannelState ch, QueuedMessage msg, double now)
        {
            ushort seq = ch.NextSendSeq++;
            if (ch.NextSendSeq == 0) ch.NextSendSeq = 1;
            ushort ack = ch.BuildAck(out uint ackBits);
            ch.AckDirty = false;
            ch.LastAckSentTime = now;

            byte flags = msg.Fragmented ? FlagFragmented : (byte)0;
            byte[] frame = BuildDataFrame(
                ch.Channel,
                flags,
                peer.SessionToken,
                seq,
                ack,
                ackBits,
                msg.Fragmented,
                msg.FragGroupId,
                msg.FragIndex,
                msg.FragCount,
                msg.Payload,
                msg.Offset,
                msg.Length);

            ch.InFlight[seq] = new PendingReliable
            {
                Seq = seq,
                Frame = frame,
                Length = frame.Length,
                FirstSent = now,
                LastSent = now,
                Attempts = 1,
                LastAckedSeen = 0
            };
            peer.SentReliableCount++;
            QueueOutbound(peer, frame, frame.Length, now);
        }

        private static int WriteDataFrameInto(
            byte[] buf,
            DeliveryChannel channel,
            byte flags,
            ushort sessionToken,
            ushort seq,
            ushort ack,
            uint ackBits,
            bool fragmented,
            ushort fragGroupId,
            byte fragIndex,
            byte fragCount,
            byte[] payload,
            int payloadOffset,
            int payloadLength)
        {
            int totalHeader = NetConstants.HeaderSize + (fragmented ? NetConstants.FragHeaderSize : 0);
            int totalLen = totalHeader + payloadLength + NetConstants.CrcSize;

            NetWriter.WriteUIntAt(buf, 0, NetConstants.ProtocolMagic);
            buf[4] = (byte)(((flags & 0x0F) << 4) | ((byte)channel & 0x0F));
            NetWriter.WriteUShortAt(buf, 5, sessionToken);
            NetWriter.WriteUShortAt(buf, 7, seq);
            NetWriter.WriteUShortAt(buf, 9, ack);
            NetWriter.WriteUIntAt(buf, 11, ackBits);
            int off = NetConstants.HeaderSize;
            if (fragmented)
            {
                NetWriter.WriteUShortAt(buf, off, fragGroupId);
                buf[off + 2] = fragIndex;
                buf[off + 3] = fragCount;
                off += NetConstants.FragHeaderSize;
            }
            if (payloadLength > 0 && payload != null)
            {
                Buffer.BlockCopy(payload, payloadOffset, buf, off, payloadLength);
            }
            uint crc = Crc32.Compute(buf, 0, totalLen - NetConstants.CrcSize);
            NetWriter.WriteUIntAt(buf, totalLen - NetConstants.CrcSize, crc);
            return totalLen;
        }

        private byte[] BuildDataFrame(
            DeliveryChannel channel,
            byte flags,
            ushort sessionToken,
            ushort seq,
            ushort ack,
            uint ackBits,
            bool fragmented,
            ushort fragGroupId,
            byte fragIndex,
            byte fragCount,
            byte[] payload,
            int payloadOffset,
            int payloadLength)
        {
            int totalHeader = NetConstants.HeaderSize + (fragmented ? NetConstants.FragHeaderSize : 0);
            int totalLen = totalHeader + payloadLength + NetConstants.CrcSize;
            byte[] buf = new byte[totalLen];
            WriteDataFrameInto(buf, channel, flags, sessionToken, seq, ack, ackBits, fragmented, fragGroupId, fragIndex, fragCount, payload, payloadOffset, payloadLength);
            return buf;
        }

        private void QueueOutboundFast(PeerState peer, byte[] frame, int length)
        {
            peer.PacketsSent++;
            peer.BytesSentWindow += length;
            Interlocked.Increment(ref _totalSent);
            SendRawImmediate(peer.EndPoint, frame, length);
        }

        private byte[] BuildControlFrame(ushort sessionToken, ControlOp op, byte[] body, int bodyLen)
        {
            return BuildDataFrame(DeliveryChannel.Control, 0, sessionToken, (ushort)op, 0, 0, false, 0, 0, 0, body, 0, bodyLen);
        }

        private void QueueOutbound(PeerState peer, byte[] frame, int length, double now)
        {
            peer.PacketsSent++;
            peer.BytesSentWindow += length;
            Interlocked.Increment(ref _totalSent);
            if (!LagSimulator.TryEnqueueOutbound(peer.EndPoint, frame, length, now))
            {
                SendRawImmediate(peer.EndPoint, frame, length);
            }
        }

        private void SendRawImmediate(IPEndPoint ep, byte[] data, int length)
        {
            Socket sock = _socket;
            if (sock == null || !_running)
                return;
            try
            {
                sock.SendTo(data, 0, length, SocketFlags.None, ep);
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        private void ReceiveLoop()
        {
            byte[] buf = new byte[2048];
            while (_running)
            {
                Socket sock = _socket;
                if (sock == null) break;
                try
                {
                    EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    int n = sock.ReceiveFrom(buf, 0, buf.Length, SocketFlags.None, ref remote);
                    if (n <= 0) continue;

                    double recvTime = NetLagSimulator.NowSeconds;
                    if (Interlocked.Increment(ref _rawInboundCount) > MaxInboundQueueDepth)
                    {
                        Interlocked.Decrement(ref _rawInboundCount);
                        continue;
                    }
                    byte[] copy;
                    bool pooled = false;
                    if (!LagSimulator.Enabled && n <= 2048)
                    {
                        if (_rxBufPool.TryTake(out copy))
                        {
                            Interlocked.Decrement(ref _rxPoolCount);
                        }
                        else
                        {
                            copy = new byte[2048];
                        }
                        pooled = true;
                    }
                    else
                    {
                        copy = new byte[n];
                    }
                    Buffer.BlockCopy(buf, 0, copy, 0, n);
                    _rawInbound.Enqueue(new RawDatagram
                    {
                        EndPoint = (IPEndPoint)remote,
                        Data = copy,
                        Length = n,
                        RecvTime = recvTime,
                        Pooled = pooled
                    });
                }
                catch (SocketException ex)
                {
                    if (!_running) break;
                    if (ex.SocketErrorCode == SocketError.Interrupted ||
                        ex.SocketErrorCode == SocketError.ConnectionReset ||
                        ex.SocketErrorCode == SocketError.MessageSize ||
                        ex.SocketErrorCode == SocketError.WouldBlock ||
                        ex.SocketErrorCode == SocketError.TimedOut)
                    {
                        continue;
                    }
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch
                {
                    if (!_running) break;
                }
            }
        }

        public void Poll()
        {
            if (!_running)
                return;

            double now = NetLagSimulator.NowSeconds;

            // 1. Drain raw UDP datagrams from RX thread into lag simulator or immediate processing
            while (_rawInbound.TryDequeue(out RawDatagram dg))
            {
                Interlocked.Decrement(ref _rawInboundCount);
                if (!LagSimulator.TryEnqueueInbound(dg.EndPoint, dg.Data, dg.Length, now))
                {
                    ProcessDatagram(dg.EndPoint, dg.Data, dg.Length, now);
                    if (dg.Pooled && dg.Data != null && Interlocked.Increment(ref _rxPoolCount) <= 128)
                    {
                        _rxBufPool.Add(dg.Data);
                    }
                    else if (dg.Pooled)
                    {
                        Interlocked.Decrement(ref _rxPoolCount);
                    }
                }
            }

            // 2. Drain due simulated inbound packets
            LagSimulator.DrainDueInbound(now, _dueInbound);
            for (int i = 0; i < _dueInbound.Count; i++)
            {
                var p = _dueInbound[i];
                ProcessDatagram(p.EndPoint, p.Data, p.Length, now);
            }

            // 3. Client connection retries
            if (_isClient && _connecting)
            {
                if (now >= _nextConnectReqTime)
                {
                    if (_connectAttempts >= NetConstants.MaxConnectAttempts)
                    {
                        _connecting = false;
                        OnConnectRejected?.Invoke("Connection timed out");
                    }
                    else
                    {
                        _connectAttempts++;
                        _nextConnectReqTime = now + NetConstants.ConnectRetrySec;
                        _txScratch.Reset();
                        _txScratch.WriteUShort(NetConstants.ProtocolVersion);
                        _txScratch.WriteULong(_clientNonce);
                        _txScratch.WriteString(_localName);
                        byte[] frame = BuildControlFrame(0, ControlOp.ConnectReq, _txScratch.Buffer, _txScratch.Length);
                        if (!LagSimulator.TryEnqueueOutbound(_targetHostEp, frame, frame.Length, now))
                        {
                            SendRawImmediate(_targetHostEp, frame, frame.Length);
                        }
                    }
                }
            }

            // 4. Maintain peers: ACKs, backlog flush, retransmissions, pings, stale fragments, timeouts
            _tmpPeerIds.Clear();
            foreach (var kv in _peersById)
            {
                _tmpPeerIds.Add(kv.Key);
            }
            for (int i = 0; i < _tmpPeerIds.Count; i++)
            {
                if (!_peersById.TryGetValue(_tmpPeerIds[i], out PeerState peer))
                    continue;
                if (!peer.Connected)
                    continue;

                if (now - peer.LastRecvTime > _timeoutSec)
                {
                    RemovePeer(peer, "Timed out");
                    continue;
                }

                // Heartbeat / clock sync ping
                if (now - peer.LastPingSentTime >= NetConstants.PingIntervalSec)
                {
                    peer.LastPingSentTime = now;
                    _txScratch.Reset();
                    _txScratch.WriteDouble(now);
                    byte[] pingFrame = BuildControlFrame(peer.SessionToken, ControlOp.Ping, _txScratch.Buffer, _txScratch.Length);
                    QueueOutbound(peer, pingFrame, pingFrame.Length, now);
                }

                TickReliableChannel(peer, peer.Ordered, now);
                TickReliableChannel(peer, peer.Unordered, now);

                // Clean up stale incomplete fragment groups
                if (peer.Fragments.Count > 0)
                {
                    _tmpRemoveFrags.Clear();
                    foreach (var fk in peer.Fragments)
                    {
                        if (now - fk.Value.LastUpdateTime > NetConstants.FragmentTimeoutSec)
                            _tmpRemoveFrags.Add(fk.Key);
                    }
                    for (int f = 0; f < _tmpRemoveFrags.Count; f++)
                    {
                        peer.Fragments.Remove(_tmpRemoveFrags[f]);
                    }
                }

                peer.TickBandwidth(now);
            }

            // 5. Flush due simulated outbound packets
            LagSimulator.DrainDueOutbound(now, _dueOutbound);
            for (int i = 0; i < _dueOutbound.Count; i++)
            {
                var p = _dueOutbound[i];
                SendRawImmediate(p.EndPoint, p.Data, p.Length);
            }
        }

        private void TickReliableChannel(PeerState peer, ReliableChannelState ch, double now)
        {
            // Flush backlog if window freed up
            while (ch.SendBacklog.Count > 0 && CanSendOnChannel(ch))
            {
                TransmitReliablePiece(peer, ch, ch.SendBacklog.Dequeue(), now);
            }

            // Retransmit unacked packets past adaptive RTO
            if (ch.InFlight.Count > 0)
            {
                double baseRto = peer.GetRtoSeconds();
                foreach (var kv in ch.InFlight)
                {
                    PendingReliable pr = kv.Value;
                    double rto = baseRto * Math.Pow(1.4, Math.Min(pr.Attempts - 1, 5));
                    if (rto > 1.500) rto = 1.500;
                    if (now - pr.LastSent >= rto)
                    {
                        // Refresh piggybacked ACK in header + CRC before retransmitting
                        ushort ack = ch.BuildAck(out uint ackBits);
                        NetWriter.WriteUShortAt(pr.Frame, 9, ack);
                        NetWriter.WriteUIntAt(pr.Frame, 11, ackBits);
                        uint crc = Crc32.Compute(pr.Frame, 0, pr.Length - NetConstants.CrcSize);
                        NetWriter.WriteUIntAt(pr.Frame, pr.Length - NetConstants.CrcSize, crc);
                        ch.AckDirty = false;
                        ch.LastAckSentTime = now;

                        pr.LastSent = now;
                        pr.Attempts++;
                        peer.Retransmissions++;
                        peer.RetriedReliableCount++;
                        QueueOutbound(peer, pr.Frame, pr.Length, now);
                    }
                }
            }

            // Send standalone ACK if pending > AckFlushDelaySec
            if (ch.AckDirty && now - ch.FirstUnackedTime >= NetConstants.AckFlushDelaySec)
            {
                ushort ack = ch.BuildAck(out uint ackBits);
                ch.AckDirty = false;
                ch.LastAckSentTime = now;
                if (!LagSimulator.Enabled)
                {
                    int len = WriteDataFrameInto(_unrelTxBuf, ch.Channel, FlagAckOnly, peer.SessionToken, 0, ack, ackBits, false, 0, 0, 0, null, 0, 0);
                    QueueOutboundFast(peer, _unrelTxBuf, len);
                }
                else
                {
                    byte[] ackFrame = BuildDataFrame(ch.Channel, FlagAckOnly, peer.SessionToken, 0, ack, ackBits, false, 0, 0, 0, null, 0, 0);
                    QueueOutbound(peer, ackFrame, ackFrame.Length, now);
                }
            }
        }

        private void ProcessDatagram(IPEndPoint ep, byte[] data, int length, double now)
        {
            if (length < NetConstants.HeaderSize + NetConstants.CrcSize)
                return;

            uint magic = NetReader.ReadUIntAt(data, 0);
            if (magic != NetConstants.ProtocolMagic)
                return;

            uint expectedCrc = NetReader.ReadUIntAt(data, length - NetConstants.CrcSize);
            uint actualCrc = Crc32.Compute(data, 0, length - NetConstants.CrcSize);
            if (expectedCrc != actualCrc)
            {
                Interlocked.Increment(ref _crcFailures);
                return;
            }

            Interlocked.Increment(ref _totalRecv);

            byte flagsAndCh = data[4];
            byte flags = (byte)((flagsAndCh >> 4) & 0x0F);
            DeliveryChannel channel = (DeliveryChannel)(flagsAndCh & 0x0F);
            ushort token = NetReader.ReadUShortAt(data, 5);
            ushort seq = NetReader.ReadUShortAt(data, 7);
            ushort ack = NetReader.ReadUShortAt(data, 9);
            uint ackBits = NetReader.ReadUIntAt(data, 11);

            int payloadOff = NetConstants.HeaderSize;
            int payloadEnd = length - NetConstants.CrcSize;

            if (channel == DeliveryChannel.Control)
            {
                HandleControlPacket(ep, token, (ControlOp)seq, data, payloadOff, payloadEnd - payloadOff, now);
                return;
            }

            if (!_peersByEp.TryGetValue(ep, out PeerState peer) || !peer.Connected || peer.SessionToken != token)
                return;

            peer.LastRecvTime = now;
            peer.PacketsRecv++;
            peer.BytesRecvWindow += length;

            if (channel == DeliveryChannel.UnreliableSequenced)
            {
                if (!peer.HasUnrelRecv || SeqMath.IsNewer(seq, peer.LastUnrelRecvSeq))
                {
                    peer.HasUnrelRecv = true;
                    peer.LastUnrelRecvSeq = seq;
                    OnMessageReceived?.Invoke(peer.PeerId, channel, data, payloadOff, payloadEnd - payloadOff);
                }
                else
                {
                    peer.DroppedOutOfOrder++;
                }
                return;
            }

            if (channel == DeliveryChannel.Unreliable)
            {
                OnMessageReceived?.Invoke(peer.PeerId, channel, data, payloadOff, payloadEnd - payloadOff);
                return;
            }

            if (channel != DeliveryChannel.ReliableOrdered && channel != DeliveryChannel.ReliableUnordered)
                return;

            ReliableChannelState ch = channel == DeliveryChannel.ReliableOrdered ? peer.Ordered : peer.Unordered;

            // Process piggybacked or AckOnly ACK info
            ProcessAck(peer, ch, ack, ackBits, now);
            if ((flags & FlagAckOnly) != 0)
                return;

            bool fragmented = (flags & FlagFragmented) != 0;
            ushort fragGroupId = 0;
            byte fragIndex = 0;
            byte fragCount = 0;
            if (fragmented)
            {
                if (payloadEnd - payloadOff < NetConstants.FragHeaderSize)
                    return;
                fragGroupId = NetReader.ReadUShortAt(data, payloadOff);
                fragIndex = data[payloadOff + 2];
                fragCount = data[payloadOff + 3];
                payloadOff += NetConstants.FragHeaderSize;
                if (fragCount == 0 || fragIndex >= fragCount)
                    return;
            }

            int payloadLen = payloadEnd - payloadOff;

            if (channel == DeliveryChannel.ReliableOrdered)
            {
                ch.RecordReceivedForAck(seq, now);
                short rel = SeqMath.Diff(seq, ch.NextExpectedOrderedSeq);
                if (rel < 0 || rel >= OrderedRecvWindow)
                {
                    peer.DroppedOutOfOrder++;
                    return; // Duplicate or out-of-window
                }

                byte[] copy = new byte[payloadLen];
                if (payloadLen > 0)
                    Buffer.BlockCopy(data, payloadOff, copy, 0, payloadLen);

                if (rel == 0)
                {
                    ch.HasDeliveredAnyOrdered = true;
                    DeliverOrReassemble(peer, channel, fragmented, fragGroupId, fragIndex, fragCount, copy, payloadLen, now);
                    ch.NextExpectedOrderedSeq++;
                    if (ch.NextExpectedOrderedSeq == 0) ch.NextExpectedOrderedSeq = 1;

                    while (ch.ReorderBuffer.TryGetValue(ch.NextExpectedOrderedSeq, out ReorderEntry next))
                    {
                        ch.ReorderBuffer.Remove(ch.NextExpectedOrderedSeq);
                        DeliverOrReassemble(peer, channel, next.Fragmented, next.FragGroupId, next.FragIndex, next.FragCount, next.Payload, next.Payload.Length, now);
                        ch.NextExpectedOrderedSeq++;
                        if (ch.NextExpectedOrderedSeq == 0) ch.NextExpectedOrderedSeq = 1;
                    }
                }
                else
                {
                    if (!ch.ReorderBuffer.ContainsKey(seq))
                    {
                        ch.ReorderBuffer[seq] = new ReorderEntry
                        {
                            Fragmented = fragmented,
                            FragGroupId = fragGroupId,
                            FragIndex = fragIndex,
                            FragCount = fragCount,
                            Payload = copy
                        };
                    }
                }
            }
            else // ReliableUnordered
            {
                bool firstEver = !ch.HasRecvAny;
                bool isDup;
                if (firstEver)
                {
                    isDup = false;
                    ch.RecordReceivedForAck(seq, now);
                    ch.InitializeFirstUnordered(seq);
                }
                else
                {
                    isDup = ch.CheckAndMarkUnorderedDup(seq);
                    ch.RecordReceivedForAck(seq, now);
                }

                if (isDup)
                {
                    peer.DroppedOutOfOrder++;
                    return;
                }

                if (fragmented)
                {
                    byte[] copy = new byte[payloadLen];
                    if (payloadLen > 0)
                        Buffer.BlockCopy(data, payloadOff, copy, 0, payloadLen);
                    DeliverOrReassemble(peer, channel, true, fragGroupId, fragIndex, fragCount, copy, payloadLen, now);
                }
                else
                {
                    OnMessageReceived?.Invoke(peer.PeerId, channel, data, payloadOff, payloadLen);
                }
            }
        }

        private void ProcessAck(PeerState peer, ReliableChannelState ch, ushort ack, uint ackBits, double now)
        {
            if ((ack == 0 && ackBits == 0) || ch.InFlight.Count == 0)
                return;

            _tmpRemoveSeqs.Clear();
            bool anyAcked = false;

            if (ch.Channel == DeliveryChannel.ReliableOrdered)
            {
                if (ack != 0)
                {
                    foreach (var kv in ch.InFlight)
                    {
                        PendingReliable pr = kv.Value;
                        if (SeqMath.Diff(ack, pr.Seq) >= 0)
                        {
                            if (pr.Seq == ack && pr.Attempts == 1 && !peer.HasRttSample)
                            {
                                double sample = now - pr.FirstSent;
                                peer.SrttSec = Math.Max(0.005, sample);
                                peer.RttVarSec = peer.SrttSec * 0.5;
                                peer.HasRttSample = true;
                            }
                            _tmpRemoveSeqs.Add(pr.Seq);
                            anyAcked = true;
                        }
                    }
                }

                ushort missingSeq = ack != 0 ? NextSeq(ack) : (ushort)1;
                ushort highestSacked = 0;
                int sackedCount = 0;
                for (int bit = 0; bit < 32; bit++)
                {
                    if ((ackBits & (1u << bit)) == 0u)
                        continue;
                    ushort s = AdvanceSeq(missingSeq, bit + 1);
                    if (ch.InFlight.ContainsKey(s))
                    {
                        _tmpRemoveSeqs.Add(s);
                        highestSacked = s;
                        sackedCount++;
                        anyAcked = true;
                    }
                }

                for (int i = 0; i < _tmpRemoveSeqs.Count; i++)
                {
                    ch.InFlight.Remove(_tmpRemoveSeqs[i]);
                }

                if (anyAcked && ch.InFlight.Count > 0 && sackedCount >= 2)
                {
                    double minFastGap = Math.Max(0.030, peer.SrttSec * 0.65);
                    foreach (var kv in ch.InFlight)
                    {
                        PendingReliable pr = kv.Value;
                        if (SeqMath.Diff(highestSacked, pr.Seq) >= 2 && now - pr.LastSent >= minFastGap)
                        {
                            ushort curAck = ch.BuildAck(out uint curBits);
                            NetWriter.WriteUShortAt(pr.Frame, 9, curAck);
                            NetWriter.WriteUIntAt(pr.Frame, 11, curBits);
                            uint crc = Crc32.Compute(pr.Frame, 0, pr.Length - NetConstants.CrcSize);
                            NetWriter.WriteUIntAt(pr.Frame, pr.Length - NetConstants.CrcSize, crc);
                            ch.AckDirty = false;
                            ch.LastAckSentTime = now;

                            pr.LastSent = now;
                            pr.Attempts++;
                            peer.Retransmissions++;
                            peer.RetriedReliableCount++;
                            QueueOutbound(peer, pr.Frame, pr.Length, now);
                        }
                    }
                }
                return;
            }

            if (ack == 0)
                return;

            ushort newestAck = ack;

            if (ch.InFlight.TryGetValue(ack, out PendingReliable exact))
            {
                if (exact.Attempts == 1)
                {
                    double sample = now - exact.FirstSent;
                    if (!peer.HasRttSample)
                    {
                        peer.SrttSec = Math.Max(0.005, sample);
                        peer.RttVarSec = peer.SrttSec * 0.5;
                        peer.HasRttSample = true;
                    }
                }
                _tmpRemoveSeqs.Add(ack);
                anyAcked = true;
            }

            // Walk sequence numbers skipping 0 (sequence space wraps 65535 -> 1)
            for (int bit = 0; bit < 32; bit++)
            {
                if ((ackBits & (1u << bit)) == 0u)
                    continue;
                int dist = bit + 1;
                ushort s = ack;
                for (int k = 0; k < dist; k++)
                {
                    s--;
                    if (s == 0) s = 65535;
                }
                if (ch.InFlight.ContainsKey(s))
                {
                    _tmpRemoveSeqs.Add(s);
                    anyAcked = true;
                }
            }

            for (int i = 0; i < _tmpRemoveSeqs.Count; i++)
            {
                ch.InFlight.Remove(_tmpRemoveSeqs[i]);
            }

            // Fast retransmit for holes >= 3 behind newest ACK
            if (anyAcked && ch.InFlight.Count > 0)
            {
                double minFastGap = Math.Max(0.030, peer.SrttSec * 0.65);
                foreach (var kv in ch.InFlight)
                {
                    PendingReliable pr = kv.Value;
                    short behind = SeqMath.Diff(newestAck, pr.Seq);
                    if (behind >= 3 && now - pr.LastSent >= minFastGap)
                    {
                        ushort curAck = ch.BuildAck(out uint curBits);
                        NetWriter.WriteUShortAt(pr.Frame, 9, curAck);
                        NetWriter.WriteUIntAt(pr.Frame, 11, curBits);
                        uint crc = Crc32.Compute(pr.Frame, 0, pr.Length - NetConstants.CrcSize);
                        NetWriter.WriteUIntAt(pr.Frame, pr.Length - NetConstants.CrcSize, crc);
                        ch.AckDirty = false;
                        ch.LastAckSentTime = now;

                        pr.LastSent = now;
                        pr.Attempts++;
                        peer.Retransmissions++;
                        peer.RetriedReliableCount++;
                        QueueOutbound(peer, pr.Frame, pr.Length, now);
                    }
                }
            }
        }

        private void DeliverOrReassemble(
            PeerState peer,
            DeliveryChannel channel,
            bool fragmented,
            ushort fragGroupId,
            byte fragIndex,
            byte fragCount,
            byte[] payload,
            int payloadLen,
            double now)
        {
            if (!fragmented)
            {
                OnMessageReceived?.Invoke(peer.PeerId, channel, payload, 0, payloadLen);
                return;
            }

            uint key = ((uint)channel << 16) | fragGroupId;
            if (!peer.Fragments.TryGetValue(key, out FragmentAssembly fa))
            {
                fa = new FragmentAssembly
                {
                    Parts = new byte[fragCount][],
                    Received = 0,
                    TotalBytes = 0,
                    LastUpdateTime = now
                };
                peer.Fragments[key] = fa;
            }
            if (fa.Parts.Length != fragCount || fa.Parts[fragIndex] != null)
                return;

            fa.Parts[fragIndex] = payload;
            fa.Received++;
            fa.TotalBytes += payloadLen;
            fa.LastUpdateTime = now;

            if (fa.TotalBytes > NetConstants.MaxFragmentedMessageBytes)
            {
                peer.Fragments.Remove(key);
                return;
            }

            if (fa.Received == fa.Parts.Length)
            {
                peer.Fragments.Remove(key);
                byte[] full = new byte[fa.TotalBytes];
                int writeOff = 0;
                for (int i = 0; i < fa.Parts.Length; i++)
                {
                    byte[] part = fa.Parts[i];
                    Buffer.BlockCopy(part, 0, full, writeOff, part.Length);
                    writeOff += part.Length;
                }
                OnMessageReceived?.Invoke(peer.PeerId, channel, full, 0, full.Length);
            }
        }

        private void HandleControlPacket(IPEndPoint ep, ushort token, ControlOp op, byte[] data, int off, int len, double now)
        {
            try
            {
                switch (op)
                {
                    case ControlOp.ConnectReq:
                        if (!_isHost) return;
                        HandleConnectReq(ep, data, off, len, now);
                        break;

                    case ControlOp.ConnectAccept:
                        if (!_isClient || !_connecting) return;
                        HandleConnectAccept(ep, data, off, len, now);
                        break;

                    case ControlOp.ConnectReject:
                        if (!_isClient || !_connecting) return;
                        {
                            NetReader r = new NetReader(data, off, len);
                            string reason = r.ReadString();
                            _connecting = false;
                            OnConnectRejected?.Invoke(reason);
                        }
                        break;

                    case ControlOp.Disconnect:
                        if (_peersByEp.TryGetValue(ep, out PeerState dp) && dp.SessionToken == token)
                        {
                            RemovePeer(dp, "Disconnected");
                        }
                        break;

                    case ControlOp.Ping:
                        if (_peersByEp.TryGetValue(ep, out PeerState pp) && pp.SessionToken == token && len >= 8)
                        {
                            pp.LastRecvTime = now;
                            NetReader r = new NetReader(data, off, len);
                            double t1 = r.ReadDouble();
                            _txScratch.Reset();
                            _txScratch.WriteDouble(t1);
                            _txScratch.WriteDouble(now);
                            _txScratch.WriteDouble(now);
                            byte[] pong = BuildControlFrame(pp.SessionToken, ControlOp.Pong, _txScratch.Buffer, _txScratch.Length);
                            QueueOutbound(pp, pong, pong.Length, now);
                        }
                        break;

                    case ControlOp.Pong:
                        if (_peersByEp.TryGetValue(ep, out PeerState qp) && qp.SessionToken == token && len >= 24)
                        {
                            qp.LastRecvTime = now;
                            NetReader r = new NetReader(data, off, len);
                            double t1 = r.ReadDouble();
                            double t2 = r.ReadDouble();
                            double t3 = r.ReadDouble();
                            double rtt = (now - t1) - (t3 - t2);
                            qp.UpdateRtt(rtt, t1, t2, t3, now);
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                Log($"Control packet error ({op}): {ex.Message}");
            }
        }

        private void HandleConnectReq(IPEndPoint ep, byte[] data, int off, int len, double now)
        {
            NetReader r = new NetReader(data, off, len);
            ushort clientVersion = r.ReadUShort();
            ulong clientNonce = r.ReadULong();
            string name = r.ReadString();
            if (string.IsNullOrEmpty(name)) name = "Player";

            if (clientVersion != NetConstants.ProtocolVersion)
            {
                _txScratch.Reset();
                _txScratch.WriteString($"Protocol mismatch (server={NetConstants.ProtocolVersion}, client={clientVersion})");
                byte[] rej = BuildControlFrame(0, ControlOp.ConnectReject, _txScratch.Buffer, _txScratch.Length);
                SendRawImmediate(ep, rej, rej.Length);
                return;
            }

            // Idempotent reconnect/duplicate ConnectReq while ConnectAccept was in flight
            if (_peersByEp.TryGetValue(ep, out PeerState existing))
            {
                if (existing.ClientNonce == clientNonce && existing.Connected)
                {
                    existing.LastRecvTime = now;
                    SendConnectAccept(existing, now);
                    return;
                }
                RemovePeer(existing, "Replaced by new connection");
            }

            byte newId = AllocatePeerId();
            if (newId == 0)
            {
                _txScratch.Reset();
                _txScratch.WriteString("Server is full");
                byte[] rej = BuildControlFrame(0, ControlOp.ConnectReject, _txScratch.Buffer, _txScratch.Length);
                SendRawImmediate(ep, rej, rej.Length);
                return;
            }

            ushort sessionToken = NextToken();
            PeerState peer = new PeerState
            {
                PeerId = newId,
                SessionToken = sessionToken,
                ClientNonce = clientNonce,
                Name = name,
                EndPoint = ep,
                Connected = true,
                LastRecvTime = now,
                LastPingSentTime = now,
                WindowStartTime = now
            };
            _peersById[newId] = peer;
            _peersByEp[ep] = peer;
            SendConnectAccept(peer, now);
            OnPeerConnected?.Invoke(newId, name, ep);
        }

        private void SendConnectAccept(PeerState peer, double now)
        {
            _txScratch.Reset();
            _txScratch.WriteByte(peer.PeerId);
            _txScratch.WriteUShort(peer.SessionToken);
            _txScratch.WriteDouble(now);
            byte[] acc = BuildControlFrame(0, ControlOp.ConnectAccept, _txScratch.Buffer, _txScratch.Length);
            QueueOutbound(peer, acc, acc.Length, now);
        }

        private void HandleConnectAccept(IPEndPoint ep, byte[] data, int off, int len, double now)
        {
            NetReader r = new NetReader(data, off, len);
            byte assignedId = r.ReadByte();
            ushort token = r.ReadUShort();
            double serverNow = r.ReadDouble();

            _connecting = false;
            _assignedLocalPeerId = assignedId;
            _clientSessionToken = token;

            PeerState hostPeer = new PeerState
            {
                PeerId = 0,
                SessionToken = token,
                Name = "Host",
                EndPoint = ep,
                Connected = true,
                LastRecvTime = now,
                LastPingSentTime = 0.0, // Send ping right away for fast RTT/clock lock
                WindowStartTime = now,
                HasClockOffset = true,
                ClockOffsetSec = serverNow - now
            };
            _peersById[0] = hostPeer;
            _peersByEp[ep] = hostPeer;
            OnPeerConnected?.Invoke(0, "Host", ep);
        }

        private void RemovePeer(PeerState peer, string reason)
        {
            if (!peer.Connected)
                return;
            peer.Connected = false;
            _peersById.Remove(peer.PeerId);
            _peersByEp.Remove(peer.EndPoint);
            OnPeerDisconnected?.Invoke(peer.PeerId, reason);
        }

        private byte AllocatePeerId()
        {
            for (int i = 1; i <= _maxPeers; i++)
            {
                if (!_peersById.ContainsKey((byte)i))
                    return (byte)i;
            }
            return 0;
        }

        private ushort NextToken()
        {
            int v = _tokenRng.Next(1, 65535);
            return (ushort)v;
        }

        private ulong NextNonce()
        {
            byte[] b = new byte[8];
            _tokenRng.NextBytes(b);
            return BitConverter.ToUInt64(b, 0);
        }

        private void Log(string msg)
        {
            OnLog?.Invoke(msg);
        }
    }
}
