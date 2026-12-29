using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;

namespace UltrakillFullMP.Net
{
    public sealed class NetLagSimulator
    {
        public struct DelayedPacket
        {
            public double DeliverTime;
            public IPEndPoint EndPoint;
            public byte[] Data;
            public int Length;
            public long EnqueueOrder;
        }

        private readonly object _lock = new object();
        private readonly List<DelayedPacket> _inbound = new List<DelayedPacket>(128);
        private readonly List<DelayedPacket> _outbound = new List<DelayedPacket>(128);
        private Random _rng;
        private long _orderCounter;
        private double _nextSpikeTime;
        private double _spikeEndTime;

        public bool Enabled;
        public float TargetAddedRttMs;
        public float JitterMs;
        public float PacketLossPercent;
        public float ReorderPercent;
        public float DuplicatePercent;
        public float SpikeIntervalSec;
        public float SpikeMs;

        public long SimulatedDropped;
        public long SimulatedReordered;
        public long SimulatedDuplicated;

        private static readonly double InvFreq = 1.0 / Stopwatch.Frequency;

        public static double NowSeconds => Stopwatch.GetTimestamp() * InvFreq;

        public NetLagSimulator(int seed = 0)
        {
            _rng = seed != 0 ? new Random(seed) : new Random(Environment.TickCount ^ Guid.NewGuid().GetHashCode());
        }

        public void SetSeed(int seed)
        {
            lock (_lock)
            {
                _rng = new Random(seed);
            }
        }

        public void ConfigureAddedRtt(float targetRttMs, float jitterMs, float lossPct, float reorderPct = 0f, float duplicatePct = 0f)
        {
            lock (_lock)
            {
                TargetAddedRttMs = Math.Max(0f, Math.Min(2000f, targetRttMs));
                JitterMs = Math.Max(0f, Math.Min(500f, jitterMs));
                PacketLossPercent = Math.Max(0f, Math.Min(50f, lossPct));
                ReorderPercent = Math.Max(0f, Math.Min(50f, reorderPct));
                DuplicatePercent = Math.Max(0f, Math.Min(25f, duplicatePct));
                Enabled = TargetAddedRttMs > 0f || JitterMs > 0f || PacketLossPercent > 0f || ReorderPercent > 0f || DuplicatePercent > 0f || SpikeMs > 0f;
            }
        }

        public void Disable()
        {
            lock (_lock)
            {
                Enabled = false;
                TargetAddedRttMs = 0f;
                JitterMs = 0f;
                PacketLossPercent = 0f;
                ReorderPercent = 0f;
                DuplicatePercent = 0f;
                SpikeMs = 0f;
            }
        }

        public void ResetStats()
        {
            lock (_lock)
            {
                SimulatedDropped = 0;
                SimulatedReordered = 0;
                SimulatedDuplicated = 0;
            }
        }

        public void Clear()
        {
            lock (_lock)
            {
                _inbound.Clear();
                _outbound.Clear();
            }
        }

        // Returns true if the packet was queued (or dropped) by the simulator, false if caller should send/process immediately.
        public bool TryEnqueueOutbound(IPEndPoint ep, byte[] data, int length, double now)
        {
            if (!Enabled)
                return false;
            return EnqueueInternal(_outbound, ep, data, length, now);
        }

        public bool TryEnqueueInbound(IPEndPoint ep, byte[] data, int length, double now)
        {
            if (!Enabled)
                return false;
            return EnqueueInternal(_inbound, ep, data, length, now);
        }

        private bool EnqueueInternal(List<DelayedPacket> list, IPEndPoint ep, byte[] data, int length, double now)
        {
            lock (_lock)
            {
                if (!Enabled)
                    return false;

                // Split loss probability symmetrically across TX and RX so PacketLossPercent approximates per-direction drop rate.
                if (PacketLossPercent > 0f)
                {
                    double pTotal = PacketLossPercent * 0.01;
                    double pDir = 1.0 - Math.Sqrt(Math.Max(0.0, 1.0 - pTotal));
                    if (_rng.NextDouble() < pDir)
                    {
                        SimulatedDropped++;
                        return true;
                    }
                }

                // Split target RTT in half for TX and half for RX.
                double delayMs = TargetAddedRttMs * 0.5;
                if (JitterMs > 0f)
                {
                    double j = (_rng.NextDouble() * 2.0 - 1.0) * (JitterMs * 0.5);
                    delayMs += j;
                }

                if (SpikeMs > 0f && SpikeIntervalSec > 0.1f)
                {
                    if (_nextSpikeTime <= 0.0)
                        _nextSpikeTime = now + SpikeIntervalSec;
                    if (now >= _nextSpikeTime)
                    {
                        _spikeEndTime = now + 0.35;
                        _nextSpikeTime = now + SpikeIntervalSec;
                    }
                    if (now < _spikeEndTime)
                        delayMs += SpikeMs * 0.5;
                }

                if (ReorderPercent > 0f)
                {
                    double pReorder = (ReorderPercent * 0.01) * 0.55;
                    if (_rng.NextDouble() < pReorder)
                    {
                        delayMs += 15.0 + _rng.NextDouble() * 45.0;
                        SimulatedReordered++;
                    }
                }

                if (delayMs < 0.0)
                    delayMs = 0.0;

                byte[] copy = new byte[length];
                Buffer.BlockCopy(data, 0, copy, 0, length);
                InsertSorted(list, new DelayedPacket
                {
                    DeliverTime = now + delayMs * 0.001,
                    EndPoint = ep,
                    Data = copy,
                    Length = length,
                    EnqueueOrder = ++_orderCounter
                });

                if (DuplicatePercent > 0f)
                {
                    double pDup = (DuplicatePercent * 0.01) * 0.55;
                    if (_rng.NextDouble() < pDup)
                    {
                        byte[] dupCopy = new byte[length];
                        Buffer.BlockCopy(data, 0, dupCopy, 0, length);
                        double extraDupMs = 2.0 + _rng.NextDouble() * 14.0;
                        InsertSorted(list, new DelayedPacket
                        {
                            DeliverTime = now + (delayMs + extraDupMs) * 0.001,
                            EndPoint = ep,
                            Data = dupCopy,
                            Length = length,
                            EnqueueOrder = ++_orderCounter
                        });
                        SimulatedDuplicated++;
                    }
                }

                return true;
            }
        }

        private static void InsertSorted(List<DelayedPacket> list, DelayedPacket item)
        {
            int idx = list.Count;
            while (idx > 0 && list[idx - 1].DeliverTime > item.DeliverTime)
            {
                idx--;
            }
            list.Insert(idx, item);
        }

        public void DrainDueOutbound(double now, List<DelayedPacket> outList)
        {
            DrainDue(_outbound, now, outList);
        }

        public void DrainDueInbound(double now, List<DelayedPacket> outList)
        {
            DrainDue(_inbound, now, outList);
        }

        private void DrainDue(List<DelayedPacket> list, double now, List<DelayedPacket> outList)
        {
            outList.Clear();
            lock (_lock)
            {
                int count = 0;
                while (count < list.Count && list[count].DeliverTime <= now)
                {
                    outList.Add(list[count]);
                    count++;
                }
                if (count > 0)
                {
                    list.RemoveRange(0, count);
                }
            }
        }
    }
}
