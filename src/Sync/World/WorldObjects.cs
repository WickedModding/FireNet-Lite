using System;
using System.Collections.Generic;
using HarmonyLib;
using Logic;
using Train;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Players;
using UnityEngine;

namespace UltrakillFullMP.Sync.World
{
    public enum ItemOp : byte
    {
        RequestPickup = 1,
        HeldByPlayer = 2,
        PlacedOnPedestal = 3,
        DroppedInWorld = 4,
        PickupDenied = 5
    }

    public sealed class WorldObjectsSync
    {
        private readonly SessionManager _session;
        private readonly SceneRegistry _registry;
        private sealed class ClientTramTarget
        {
            public bool HasPath;
            public TrainTrackPoint StartPt;
            public TrainTrackPoint EndPt;
            public TrainTrackPoint CurrentPt;
            public float DistanceTravelled;
            public float SegmentTotal;
            public float HostSpeed;
            public bool PoweredOn;
            public float ZapAmount;
            public int SpeedStep;
            public byte AckedCmdSeq;
            public byte PendingCmdSeq;
            public float PendingCmdSentAt;
            public float ReceivedAt;
            public bool ForceSnap;
        }

        private readonly Dictionary<ulong, byte> _itemHolders = new Dictionary<ulong, byte>();
        private readonly Dictionary<byte, ulong> _heldByPeer = new Dictionary<byte, ulong>();
        private readonly Dictionary<ItemIdentifier, ulong> _knownItemIds = new Dictionary<ItemIdentifier, ulong>();
        private readonly HashSet<ulong> _brokenBreakableIds = new HashSet<ulong>();
        private readonly Dictionary<Tram, ClientTramTarget> _clientTramTargets = new Dictionary<Tram, ClientTramTarget>();
        private readonly Dictionary<Tram, float> _hostTramLastSendAt = new Dictionary<Tram, float>();
        private readonly Dictionary<Tram, byte> _hostTramLastCmdSeq = new Dictionary<Tram, byte>();
        private readonly Dictionary<TramControl, float> _hostTramCmdGraceUntil = new Dictionary<TramControl, float>();
        private float _nextTramSendTime;
        private float _nextCountdownSendTime;

        internal static readonly AccessTools.FieldRef<Countdown, float> CountdownTimeRef = AccessTools.FieldRefAccess<Countdown, float>("time");
        internal static readonly AccessTools.FieldRef<Countdown, bool> CountdownDoneRef = AccessTools.FieldRefAccess<Countdown, bool>("done");
        internal static readonly AccessTools.FieldRef<TramControl, Tram> TramControlTargetRef = AccessTools.FieldRefAccess<TramControl, Tram>("targetTram");

        public int ActiveTramCount => _registry.Trams.Count;
        public int TramControlsSynced { get; private set; }
        public int ItemEventsReceived { get; private set; }
        public int PickupDenials { get; private set; }
        public int BreakableEventsReceived { get; private set; }
        public int CountdownEventsReceived { get; private set; }
        public int ElevatorEventsReceived { get; private set; }

        public byte GetItemHolder(ulong itemId)
        {
            return _itemHolders.TryGetValue(itemId, out byte h) ? h : (byte)255;
        }

        public WorldObjectsSync(SessionManager session, SceneRegistry registry)
        {
            _session = session;
            _registry = registry;
            _session.RegisterHandler(PacketType.BreakableEvent, OnBreakableReceived);
            _session.RegisterHandler(PacketType.GlassShatter, OnGlassShatterReceived);
            _session.RegisterHandler(PacketType.BonusPickup, OnBonusPickupReceived);
            _session.RegisterHandler(PacketType.BloodFillerState, OnBloodFillerReceived);
            _session.RegisterHandler(PacketType.TramState, OnTramStateReceived);
            _session.RegisterHandler(PacketType.MapVarSync, OnMapVarSyncReceived);
            _session.RegisterHandler(PacketType.PedestalState, OnPedestalStateReceived);
            _session.RegisterHandler(PacketType.ItemState, OnItemStateReceived);
            _session.RegisterHandler(PacketType.CountdownState, OnCountdownStateReceived);
            _session.RegisterHandler(PacketType.HookPointEvent, OnHookPointEventReceived);
            _session.RegisterHandler(PacketType.ElevatorState, OnElevatorStateReceived);
            _session.RegisterHandler(PacketType.LimboSwitchEvent, OnLimboSwitchEventReceived);
            _session.OnPlayerLeft += HandlePlayerLeft;
        }

        public void OnSceneLoaded()
        {
            _itemHolders.Clear();
            _heldByPeer.Clear();
            _knownItemIds.Clear();
            _brokenBreakableIds.Clear();
            _clientTramTargets.Clear();
            _hostTramLastSendAt.Clear();
            _hostTramLastCmdSeq.Clear();
            _hostTramCmdGraceUntil.Clear();
            ItemEventsReceived = 0;
            TramControlsSynced = 0;
            PickupDenials = 0;
            BreakableEventsReceived = 0;
            CountdownEventsReceived = 0;
            ElevatorEventsReceived = 0;
        }

        private ulong GetOrTrackItemId(ItemIdentifier itid)
        {
            if (itid == null) return 0UL;
            if (_knownItemIds.TryGetValue(itid, out ulong cached) && cached != 0UL)
                return cached;
            ulong id = _registry.GetId(itid);
            if (id != 0UL)
                _knownItemIds[itid] = id;
            return id;
        }

        public void SendStateSnapshotToPeer(byte peerId)
        {
            if (!_session.IsHost) return;
            foreach (var kv in _itemHolders)
            {
                if (kv.Value == 255) continue;
                ulong itemId = kv.Key;
                byte holder = kv.Value;
                _session.SendPacket(peerId, PacketType.ItemState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)ItemOp.HeldByPlayer);
                    w.WriteULong(itemId);
                    w.WriteByte(holder);
                });
            }
            foreach (ulong brkId in _brokenBreakableIds)
            {
                ulong id = brkId;
                _session.SendPacket(peerId, PacketType.BreakableEvent, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteULong(id);
                    w.WriteBool(true);
                });
            }
            foreach (var kv in _registry.Trams)
            {
                Tram tram = kv.Value;
                if (tram == null || !tram.gameObject.activeInHierarchy || tram.GetComponent<ConnectedTram>() != null) continue;
                SendTramStateToPeer(peerId, kv.Key, tram, forceSnap: true);
            }
            foreach (var kv in _registry.Countdowns)
            {
                Countdown cd = kv.Value;
                if (cd == null || !cd.gameObject.activeInHierarchy) continue;
                ulong id = kv.Key;
                float t = CountdownTimeRef(cd);
                bool paused = cd.paused;
                bool done = CountdownDoneRef(cd);
                _session.SendPacket(peerId, PacketType.CountdownState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteULong(id);
                    w.WriteBool(true);
                    w.WriteFloat(t);
                    w.WriteBool(paused);
                    w.WriteBool(done);
                });
            }
        }

        private void HandlePlayerLeft(byte peerId, string reason)
        {
            if (!_session.IsHost) return;
            if (_heldByPeer.TryGetValue(peerId, out ulong itemId) && itemId != 0UL)
            {
                Vector3 pos = _session.Players.TryGetValue(peerId, out PlayerInfo p) ? p.Position + Vector3.up : Vector3.zero;
                ForceDropHeldItemOnHost(peerId, itemId, pos);
            }
        }

        public void DropPlayerHeldItemOnDeath(byte peerId, Vector3 dropPos)
        {
            if (!_session.IsHost) return;
            if (_heldByPeer.TryGetValue(peerId, out ulong itemId) && itemId != 0UL)
            {
                ForceDropHeldItemOnHost(peerId, itemId, dropPos + Vector3.up * 0.5f);
            }
        }

        private void ForceDropHeldItemOnHost(byte peerId, ulong itemId, Vector3 pos)
        {
            _itemHolders[itemId] = 255;
            _heldByPeer.Remove(peerId);
            ItemIdentifier item = _registry.Resolve(_registry.Items, itemId);
            if (item != null)
            {
                _knownItemIds[item] = itemId;
                ApplyRemoteDrop(item, peerId, pos, Quaternion.identity, Vector3.zero);
            }
            _session.SendToAllClients(PacketType.ItemState, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte((byte)ItemOp.DroppedInWorld);
                w.WriteULong(itemId);
                w.WriteByte(peerId);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(Quaternion.identity);
                w.WriteVector3(Vector3.zero);
            });
        }

        public bool CanLocalPickUp(ItemIdentifier itid)
        {
            if (itid == null || itid.infiniteSource || !_session.IsConnected) return true;
            if (SessionManager.GetSafeSceneName() == "Level 5-S" && itid.GetComponent<FishObjectReference>() != null) return true;
            if (StablePathId.IsInCheckpointTemplate(itid.transform) || itid.transform.position.x > 8000f) return true;
            ulong itemId = GetOrTrackItemId(itid);
            if (itemId == 0UL) return true;
            byte holder = GetItemHolder(itemId);
            if (holder != 255 && holder != _session.LocalPlayerId)
            {
                PickupDenials++;
                if (MonoSingleton<HudMessageReceiver>.Instance != null)
                {
                    MonoSingleton<HudMessageReceiver>.Instance.SendHudMessage("ITEM HELD BY TEAMMATE", "", "", 0, silent: true);
                }
                return false;
            }
            return true;
        }

        public void OnLocalPickedUp(ItemIdentifier itid)
        {
            if (itid == null || itid.infiniteSource || !_session.IsConnected || SyncScope.IsApplyingRemote) return;
            if (SessionManager.GetSafeSceneName() == "Level 5-S" && itid.GetComponent<FishObjectReference>() != null) return;
            if (StablePathId.IsInCheckpointTemplate(itid.transform) || itid.transform.position.x > 8000f) return;
            ulong itemId = GetOrTrackItemId(itid);
            if (itemId == 0UL) return;

            byte myId = _session.LocalPlayerId;
            if (_session.IsHost)
            {
                SetItemHolder(itemId, myId);
                _session.SendToAllClients(PacketType.ItemState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)ItemOp.HeldByPlayer);
                    w.WriteULong(itemId);
                    w.WriteByte(myId);
                });
            }
            else
            {
                SetItemHolder(itemId, myId);
                _session.SendToHost(PacketType.ItemState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)ItemOp.RequestPickup);
                    w.WriteULong(itemId);
                    w.WriteByte(myId);
                });
            }
        }

        public void OnLocalPlaced(ItemIdentifier itid, ItemPlaceZone zone)
        {
            if (itid == null || itid.infiniteSource || !_session.IsConnected || SyncScope.IsApplyingRemote) return;
            if (SessionManager.GetSafeSceneName() == "Level 5-S" && itid.GetComponent<FishObjectReference>() != null) return;
            ulong itemId = GetOrTrackItemId(itid);
            ulong pedId = zone != null ? _registry.GetId(zone) : 0UL;
            if (itemId == 0UL) return;
            byte myId = _session.LocalPlayerId;
            SetItemHolder(itemId, 255);
            _session.Broadcast(PacketType.ItemState, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte((byte)ItemOp.PlacedOnPedestal);
                w.WriteULong(itemId);
                w.WriteULong(pedId);
                w.WriteByte(myId);
            });
        }

        public void OnLocalDropped(ItemIdentifier itid)
        {
            if (itid == null || itid.infiniteSource || !_session.IsConnected || SyncScope.IsApplyingRemote) return;
            if (SessionManager.GetSafeSceneName() == "Level 5-S" && itid.GetComponent<FishObjectReference>() != null) return;
            ulong itemId = GetOrTrackItemId(itid);
            if (itemId == 0UL) return;
            byte myId = _session.LocalPlayerId;
            SetItemHolder(itemId, 255);
            Vector3 pos = itid.transform.position;
            Quaternion rot = itid.transform.rotation;
            Rigidbody rb = itid.GetComponentInChildren<Rigidbody>();
            Vector3 vel = rb != null ? rb.velocity : Vector3.zero;
            _session.Broadcast(PacketType.ItemState, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte((byte)ItemOp.DroppedInWorld);
                w.WriteULong(itemId);
                w.WriteByte(myId);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
                w.WriteVector3(vel);
            });
        }

        private void SetItemHolder(ulong itemId, byte holder)
        {
            if (_itemHolders.TryGetValue(itemId, out byte oldHolder) && oldHolder != 255 && oldHolder != holder)
            {
                if (_heldByPeer.TryGetValue(oldHolder, out ulong prev) && prev == itemId)
                    _heldByPeer.Remove(oldHolder);
            }
            _itemHolders[itemId] = holder;
            if (holder != 255)
                _heldByPeer[holder] = itemId;
        }

        private static void ForceReleaseLocalIfHolding(ItemIdentifier item)
        {
            FistControl fc = MonoSingleton<FistControl>.Instance;
            if (fc == null) return;
            if (fc.heldObject == item || (fc.currentPunch != null && fc.currentPunch.heldItem == item))
            {
                if (fc.currentPunch != null)
                {
                    fc.currentPunch.heldItem = null;
                    fc.currentPunch.ResetHeldState();
                }
                fc.heldObject = null;
            }
        }

        private void AttachItemToRemoteAvatar(byte holderId, ItemIdentifier item)
        {
            if (item == null || MpRuntime.Instance == null) return;
            ItemPlaceZone oldIpz = item.ipz ?? item.GetComponentInParent<ItemPlaceZone>();
            ForceReleaseLocalIfHolding(item);
            RemotePlayerAvatar av = MpRuntime.Instance.Players.GetOrCreateAvatar(holderId);
            av.AttachHeldItem(item);
            if (oldIpz != null)
            {
                using (SyncScope.EnterRemote())
                {
                    oldIpz.CheckItem(false);
                }
            }
        }

        private static void ApplyRemoteDrop(ItemIdentifier item, byte actorId, Vector3 pos, Quaternion rot, Vector3 vel)
        {
            if (item == null) return;
            if (MpRuntime.Instance != null && MpRuntime.Instance.Players.Avatars.TryGetValue(actorId, out RemotePlayerAvatar av) && av != null)
            {
                av.DetachHeldItem(item);
            }
            item.transform.SetParent(null, true);
            item.transform.SetPositionAndRotation(pos, rot);
            item.pickedUp = false;
            item.ipz = null;
            item.transform.localScale = item.reverseTransformSettings ? Vector3.one : (item.putDownScale.sqrMagnitude > 0.001f ? item.putDownScale : Vector3.one);
            Transform[] trs = item.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < trs.Length; i++)
            {
                if (trs[i] != null) trs[i].gameObject.layer = 22;
            }
            Rigidbody[] rbs = item.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < rbs.Length; i++)
            {
                if (rbs[i] != null)
                {
                    rbs[i].isKinematic = false;
                    rbs[i].velocity = vel;
                }
            }
            Collider[] cols = item.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null) cols[i].enabled = true;
            }
            item.gameObject.SetActive(true);
            using (SyncScope.EnterRemote())
            {
                item.SendMessage("PutDown", SendMessageOptions.DontRequireReceiver);
            }
        }

        private void OnItemStateReceived(byte fromPeer, NetReader r)
        {
            ItemOp op = (ItemOp)r.ReadByte();
            ulong itemId = r.ReadULong();
            ItemEventsReceived++;

            if (op == ItemOp.RequestPickup)
            {
                byte reqPeer = r.ReadByte();
                if (!_session.IsHost) return;
                byte current = GetItemHolder(itemId);
                if (current != 255 && current != reqPeer)
                {
                    PickupDenials++;
                    _session.SendPacket(fromPeer, PacketType.ItemState, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteByte((byte)ItemOp.PickupDenied);
                        w.WriteULong(itemId);
                        w.WriteByte(current);
                    });
                    return;
                }
                SetItemHolder(itemId, reqPeer);
                ItemIdentifier item = _registry.Resolve(_registry.Items, itemId);
                if (item != null)
                {
                    _knownItemIds[item] = itemId;
                    AttachItemToRemoteAvatar(reqPeer, item);
                }
                _session.SendToAllClients(PacketType.ItemState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)ItemOp.HeldByPlayer);
                    w.WriteULong(itemId);
                    w.WriteByte(reqPeer);
                });
            }
            else if (op == ItemOp.HeldByPlayer)
            {
                byte holder = r.ReadByte();
                SetItemHolder(itemId, holder);
                if (holder != _session.LocalPlayerId)
                {
                    ItemIdentifier item = _registry.Resolve(_registry.Items, itemId);
                    if (item != null)
                    {
                        _knownItemIds[item] = itemId;
                        AttachItemToRemoteAvatar(holder, item);
                    }
                }
            }
            else if (op == ItemOp.PickupDenied)
            {
                byte holder = r.ReadByte();
                PickupDenials++;
                SetItemHolder(itemId, holder);
                ItemIdentifier item = _registry.Resolve(_registry.Items, itemId);
                if (item != null)
                {
                    _knownItemIds[item] = itemId;
                    ForceReleaseLocalIfHolding(item);
                    if (holder != 255 && holder != _session.LocalPlayerId)
                    {
                        AttachItemToRemoteAvatar(holder, item);
                    }
                }
            }
            else if (op == ItemOp.PlacedOnPedestal)
            {
                ulong pedId = r.ReadULong();
                byte actor = r.ReadByte();
                if (_session.IsHost)
                {
                    _session.SendToAllClients(PacketType.ItemState, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteByte((byte)ItemOp.PlacedOnPedestal);
                        w.WriteULong(itemId);
                        w.WriteULong(pedId);
                        w.WriteByte(actor);
                    }, fromPeer);
                }
                SetItemHolder(itemId, 255);
                if (actor != _session.LocalPlayerId)
                {
                    ItemIdentifier item = _registry.Resolve(_registry.Items, itemId);
                    ItemPlaceZone zone = _registry.Resolve(_registry.Pedestals, pedId);
                    if (item != null && zone != null)
                    {
                        _knownItemIds[item] = itemId;
                        if (MpRuntime.Instance != null && MpRuntime.Instance.Players.Avatars.TryGetValue(actor, out RemotePlayerAvatar av) && av != null)
                        {
                            av.DetachHeldItem(item);
                        }
                        item.transform.SetParent(zone.transform, false);
                        item.pickedUp = false;
                        if (item.reverseTransformSettings)
                        {
                            item.transform.localPosition = Vector3.zero;
                            item.transform.localScale = Vector3.one;
                            item.transform.localRotation = Quaternion.identity;
                        }
                        else
                        {
                            item.transform.localPosition = item.putDownPosition;
                            item.transform.localScale = item.putDownScale;
                            item.transform.localRotation = Quaternion.Euler(item.putDownRotation);
                        }
                        Transform[] trs = item.GetComponentsInChildren<Transform>(true);
                        for (int i = 0; i < trs.Length; i++)
                        {
                            if (trs[i] != null) trs[i].gameObject.layer = 22;
                        }
                        Collider[] cols = item.GetComponentsInChildren<Collider>(true);
                        for (int i = 0; i < cols.Length; i++)
                        {
                            if (cols[i] != null) cols[i].enabled = true;
                        }
                        Rigidbody[] rbs = item.GetComponentsInChildren<Rigidbody>(true);
                        for (int i = 0; i < rbs.Length; i++)
                        {
                            if (rbs[i] != null) rbs[i].isKinematic = true;
                        }
                        item.gameObject.SetActive(true);
                        using (SyncScope.EnterRemote())
                        {
                            item.SendMessage("PutDown", SendMessageOptions.DontRequireReceiver);
                            zone.CheckItem(false);
                        }
                    }
                }
            }
            else if (op == ItemOp.DroppedInWorld)
            {
                byte actor = r.ReadByte();
                Vector3 pos = r.ReadVector3();
                Quaternion rot = r.ReadQuaternionCompact();
                Vector3 vel = r.ReadVector3();
                if (_session.IsHost)
                {
                    _session.SendToAllClients(PacketType.ItemState, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteByte((byte)ItemOp.DroppedInWorld);
                        w.WriteULong(itemId);
                        w.WriteByte(actor);
                        w.WriteVector3(pos);
                        w.WriteQuaternionCompact(rot);
                        w.WriteVector3(vel);
                    }, fromPeer);
                }
                SetItemHolder(itemId, 255);
                if (actor != _session.LocalPlayerId)
                {
                    ItemIdentifier item = _registry.Resolve(_registry.Items, itemId);
                    if (item != null)
                    {
                        _knownItemIds[item] = itemId;
                        ApplyRemoteDrop(item, actor, pos, rot, vel);
                    }
                }
            }
        }

        public void Update()
        {
            if (!_session.IsHost || _session.Transport.ConnectedPeerCount == 0)
                return;
            float now = Time.realtimeSinceStartup;
            if (_registry.Trams.Count > 0 && now >= _nextTramSendTime)
            {
                _nextTramSendTime = now + 0.1f;
                foreach (var kv in _registry.Trams)
                {
                    Tram tram = kv.Value;
                    if (tram == null || !tram.gameObject.activeInHierarchy) continue;
                    // ConnectedTram wagons are driven deterministically by their lead Tram's UpdateTram(currentPath)
                    if (tram.GetComponent<ConnectedTram>() != null) continue;
                    bool moving = Mathf.Abs(tram.speed) > 0.001f || tram.zapAmount > 0.001f ||
                                  (tram.controller != null && tram.controller.currentSpeedStep != 0);
                    if (!moving && _hostTramLastSendAt.TryGetValue(tram, out float lastSent) && now - lastSent < 0.5f)
                        continue;
                    _hostTramLastSendAt[tram] = now;
                    BroadcastTramState(kv.Key, tram, DeliveryChannel.UnreliableSequenced, forceSnap: false);
                }
            }
            if (_registry.Countdowns.Count > 0 && now >= _nextCountdownSendTime)
            {
                _nextCountdownSendTime = now + 0.5f;
                foreach (var kv in _registry.Countdowns)
                {
                    Countdown cd = kv.Value;
                    if (cd == null || !cd.gameObject.activeInHierarchy) continue;
                    BroadcastCountdown(cd, true, CountdownTimeRef(cd), cd.paused, CountdownDoneRef(cd), DeliveryChannel.UnreliableSequenced);
                }
            }
        }

        private void WriteTramStatePayload(NetWriter w, ulong tramId, Tram tram, bool forceSnap)
        {
            bool hasPath = tram.currentPath != null && tram.currentPath.start != null && tram.currentPath.end != null;
            byte flags = (byte)((hasPath ? 1 : 0) | (tram.poweredOn ? 2 : 0) | (forceSnap ? 4 : 0));
            w.WriteULong(tramId);
            w.WriteByte(flags);
            if (hasPath)
            {
                w.WriteULong(_registry.GetId(tram.currentPath.start));
                w.WriteULong(_registry.GetId(tram.currentPath.end));
                w.WriteFloat(tram.currentPath.distanceTravelled);
                w.WriteFloat(tram.currentPath.DistanceTotal);
            }
            else
            {
                w.WriteULong(tram.currentPoint != null ? _registry.GetId(tram.currentPoint) : 0UL);
            }
            w.WriteFloat(tram.speed);
            w.WriteFloat(tram.zapAmount);
            w.WriteInt(tram.controller != null ? tram.controller.currentSpeedStep : 0);
            w.WriteByte(_hostTramLastCmdSeq.TryGetValue(tram, out byte seq) ? seq : (byte)0);
        }

        public void BroadcastTramState(ulong tramId, Tram tram, DeliveryChannel channel, bool forceSnap = false)
        {
            if (!_session.IsHost || tram == null || tramId == 0UL || tram.GetComponent<ConnectedTram>() != null) return;
            _session.SendToAllClients(PacketType.TramState, channel, w => WriteTramStatePayload(w, tramId, tram, forceSnap));
        }

        public void BroadcastTramStateImmediate(Tram tram, bool forceSnap = false)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || tram == null || tram.GetComponent<ConnectedTram>() != null) return;
            ulong id = _registry.GetId(tram);
            if (id == 0UL) return;
            _hostTramLastSendAt[tram] = Time.realtimeSinceStartup;
            BroadcastTramState(id, tram, DeliveryChannel.ReliableOrdered, forceSnap);
        }

        private void SendTramStateToPeer(byte peerId, ulong tramId, Tram tram, bool forceSnap)
        {
            if (!_session.IsHost || tram == null || tramId == 0UL) return;
            _session.SendPacket(peerId, PacketType.TramState, DeliveryChannel.ReliableOrdered, w => WriteTramStatePayload(w, tramId, tram, forceSnap));
        }

        private byte NextClientTramCmdSeq(TramControl ctrl)
        {
            Tram t = ctrl != null ? TramControlTargetRef(ctrl) : null;
            if (t == null) return 0;
            if (!_clientTramTargets.TryGetValue(t, out ClientTramTarget tgt))
            {
                tgt = new ClientTramTarget { PoweredOn = t.poweredOn };
                _clientTramTargets[t] = tgt;
            }
            tgt.PendingCmdSeq++;
            if (tgt.PendingCmdSeq == 0) tgt.PendingCmdSeq = 1;
            tgt.PendingCmdSentAt = Time.realtimeSinceStartup;
            return tgt.PendingCmdSeq;
        }

        public void SendTramControlStep(TramControl ctrl, int delta)
        {
            if (!_session.IsClient || SyncScope.IsApplyingRemote || ctrl == null || delta == 0) return;
            ulong id = _registry.GetId(ctrl);
            if (id == 0UL) return;
            byte seq = NextClientTramCmdSeq(ctrl);
            _session.SendToHost(PacketType.TramState, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(0); // cmd: speed step delta
                w.WriteULong(id);
                w.WriteByte((byte)(sbyte)Mathf.Clamp(delta, -127, 127));
                w.WriteByte(seq);
            });
        }

        public void SendTramControlZap(TramControl ctrl)
        {
            if (!_session.IsClient || SyncScope.IsApplyingRemote || ctrl == null) return;
            ulong id = _registry.GetId(ctrl);
            if (id == 0UL) return;
            byte seq = NextClientTramCmdSeq(ctrl);
            _session.SendToHost(PacketType.TramState, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(1); // cmd: zap
                w.WriteULong(id);
                w.WriteByte(seq);
            });
        }

        public bool IsAnyPlayerNearTramControl(TramControl ctrl)
        {
            if (ctrl == null || ctrl.maxPlayerDistance <= 0f) return true;
            if (_hostTramCmdGraceUntil.TryGetValue(ctrl, out float graceUntil) && Time.realtimeSinceStartup < graceUntil)
                return true;
            float maxDistSq = ctrl.maxPlayerDistance * ctrl.maxPlayerDistance;
            float remoteMaxDist = ctrl.maxPlayerDistance + 5.0f;
            float remoteMaxDistSq = remoteMaxDist * remoteMaxDist;
            Vector3 cPos = ctrl.transform.position;
            Transform localTr = MonoSingleton<PlayerTracker>.Instance != null ? MonoSingleton<PlayerTracker>.Instance.GetPlayer() : null;
            if (localTr != null && (localTr.position - cPos).sqrMagnitude <= maxDistSq)
                return true;
            if (MpRuntime.Instance?.Players != null)
            {
                string myScene = SessionManager.GetSafeSceneName();
                foreach (var kv in MpRuntime.Instance.Players.Avatars)
                {
                    RemotePlayerAvatar av = kv.Value;
                    if (av == null || av.IsDead || !av.gameObject.activeInHierarchy) continue;
                    if (!string.IsNullOrEmpty(av.SceneName) && av.SceneName != myScene) continue;
                    if ((av.transform.position - cPos).sqrMagnitude <= remoteMaxDistSq)
                        return true;
                }
            }
            return false;
        }

        private static bool IsLocalPlayerRidingTram(Tram tram)
        {
            PlayerMovementParenting pmp = MonoSingleton<PlayerMovementParenting>.Instance;
            if (pmp == null || !pmp.IsPlayerTracking() || tram == null) return false;
            var tracked = pmp.TrackedObjects;
            if (tracked == null) return false;
            for (int i = 0; i < tracked.Count; i++)
            {
                Transform t = tracked[i];
                if (t == null) continue;
                if (t == tram.transform || t.IsChildOf(tram.transform)) return true;
                if (tram.connectedTrams != null)
                {
                    for (int c = 0; c < tram.connectedTrams.Length; c++)
                    {
                        ConnectedTram ct = tram.connectedTrams[c];
                        if (ct != null && (t == ct.transform || t.IsChildOf(ct.transform))) return true;
                    }
                }
            }
            return false;
        }

        private static void SnapTramSafely(Tram tram, Action applySnap)
        {
            bool riding = IsLocalPlayerRidingTram(tram);
            Vector3 oldPos = tram.transform.position;
            PlayerMovementParenting pmp = riding ? MonoSingleton<PlayerMovementParenting>.Instance : null;
            if (pmp != null) pmp.LockMovementParentTeleport(true);
            try
            {
                applySnap();
                Vector3 newPos = tram.currentPath != null
                    ? tram.currentPath.GetPointOnPath(tram.currentPath.Progress)
                    : (tram.currentPoint != null ? tram.currentPoint.transform.position : oldPos);
                if (riding && MonoSingleton<NewMovement>.Instance != null)
                {
                    Vector3 delta = newPos - oldPos;
                    if (delta.sqrMagnitude > 0.0001f)
                    {
                        NewMovement nm = MonoSingleton<NewMovement>.Instance;
                        if (nm.rb != null) nm.rb.position += delta;
                        nm.transform.position += delta;
                    }
                }
            }
            finally
            {
                if (pmp != null) pmp.LockMovementParentTeleport(false);
            }
        }

        // Runs inside Tram.FixedUpdate Prefix on Client so all tram movement stays 100% rail/physics-native (rb.MovePosition)
        // and never triggers PlayerMovementParenting's >2.0m / >5deg detach safety check.
        public void ApplyClientTramPreFixedUpdate(Tram tram)
        {
            if (!_session.IsClient || tram == null || tram.GetComponent<ConnectedTram>() != null) return;
            if (!_clientTramTargets.TryGetValue(tram, out ClientTramTarget tgt) || tgt == null) return;
            if (tgt.ReceivedAt <= 0f) return;

            float now = Time.realtimeSinceStartup;
            bool awaitingCmdAck = tgt.PendingCmdSeq != 0 && tgt.AckedCmdSeq != tgt.PendingCmdSeq && (now - tgt.PendingCmdSentAt < 0.8f);

            using (SyncScope.EnterRemote())
            {
                tram.poweredOn = tgt.PoweredOn;
                if (!awaitingCmdAck)
                {
                    tram.zapAmount = tgt.ZapAmount;
                    if (tram.controller != null)
                    {
                        tram.controller.currentSpeedStep = tgt.SpeedStep;
                        tram.controller.zapAmount = tgt.ZapAmount;
                        if (Mathf.Abs(tram.speed - tgt.HostSpeed) > 1.5f || (tgt.SpeedStep == 0 && Mathf.Abs(tgt.HostSpeed) < 0.05f && Mathf.Abs(tram.speed) > 0.1f))
                        {
                            tram.speed = Mathf.MoveTowards(tram.speed, tgt.HostSpeed, 30f * Time.fixedDeltaTime);
                        }
                    }
                    else
                    {
                        tram.speed = tgt.HostSpeed;
                    }
                }
                else
                {
                    // Let our just-pressed local command run smoothly until Host echoes AckedCmdSeq (1 RTT)
                    return;
                }

                float age = Mathf.Clamp(now - tgt.ReceivedAt, 0f, 0.25f);
                float halfRtt = 0f;
                if (_session.Transport.GetPeerStats(0, out NetPeerStats ps))
                    halfRtt = Mathf.Clamp(ps.SmoothedRttMs * 0.0005f, 0f, 0.15f);
                float desiredDist = tgt.DistanceTravelled + tgt.HostSpeed * tram.inheritedSpeedMultiplier * (age + halfRtt);

                // Strictly keep native movement + convergence nudge well below PlayerMovementParenting's 2.0m detach threshold
                float nativeStepSigned = tram.computedSpeed * Time.fixedDeltaTime;
                float nativeStepAbs = Mathf.Abs(nativeStepSigned);
                float maxSameDirNudge = Mathf.Clamp(1.55f - nativeStepAbs, 0f, 0.20f);
                float maxOppDirNudge = Mathf.Min(0.20f, nativeStepAbs > 0.05f ? nativeStepAbs * 0.5f : 0.20f);

                float ClampSafeNudge(float rawDelta)
                {
                    if (Mathf.Abs(nativeStepSigned) < 0.01f)
                        return Mathf.Clamp(rawDelta, -0.20f, 0.20f);
                    bool sameDir = (rawDelta > 0f && nativeStepSigned > 0f) || (rawDelta < 0f && nativeStepSigned < 0f);
                    float lim = sameDir ? maxSameDirNudge : maxOppDirNudge;
                    return Mathf.Clamp(rawDelta, -lim, lim);
                }

                if (tgt.HasPath && tgt.StartPt != null && tgt.EndPt != null)
                {
                    float segMinDist = (tram.backwardOffset > 0f && tgt.StartPt.GetDestination(false) == null)
                        ? tram.backwardOffset : 0f;

                    if (tram.currentPath != null && tram.currentPath.start == tgt.StartPt && tram.currentPath.end == tgt.EndPt)
                    {
                        float minClamped = Mathf.Min(segMinDist, tram.currentPath.DistanceTotal);
                        float clamped = Mathf.Clamp(desiredDist, minClamped, tram.currentPath.DistanceTotal);
                        float err = clamped - tram.currentPath.distanceTravelled;
                        if (tgt.ForceSnap || Mathf.Abs(err) > 18f)
                        {
                            tgt.ForceSnap = false;
                            SnapTramSafely(tram, () => tram.currentPath.distanceTravelled = clamped);
                        }
                        else if (Mathf.Abs(err) > 0.08f)
                        {
                            float nudge = ClampSafeNudge(err * 0.12f);
                            tram.currentPath.distanceTravelled = Mathf.Clamp(tram.currentPath.distanceTravelled + nudge, minClamped, tram.currentPath.DistanceTotal);
                        }
                    }
                    else if (!tgt.ForceSnap && tram.currentPath != null && tram.currentPath.end == tgt.StartPt)
                    {
                        float distAcross = (tram.currentPath.DistanceTotal - tram.currentPath.distanceTravelled) + Mathf.Max(0f, desiredDist);
                        if (distAcross <= 18f)
                        {
                            float nudge = ClampSafeNudge(distAcross * 0.12f);
                            if (nudge > 0f)
                            {
                                tram.currentPath.distanceTravelled += nudge;
                                if (tram.currentPath.distanceTravelled >= tram.currentPath.DistanceTotal)
                                {
                                    float overflow = tram.currentPath.distanceTravelled - tram.currentPath.DistanceTotal;
                                    TramPath next = new TramPath(tgt.StartPt, tgt.EndPt);
                                    next.distanceTravelled = Mathf.Clamp(overflow, 0f, next.DistanceTotal);
                                    tram.currentPath = next;
                                    tram.currentPoint = null;
                                }
                            }
                        }
                        else
                        {
                            SnapTramSafely(tram, () =>
                            {
                                TramPath p = new TramPath(tgt.StartPt, tgt.EndPt);
                                p.distanceTravelled = Mathf.Clamp(desiredDist, Mathf.Min(segMinDist, p.DistanceTotal), p.DistanceTotal);
                                tram.currentPath = p;
                                tram.currentPoint = null;
                            });
                        }
                    }
                    else if (!tgt.ForceSnap && tram.currentPath != null && tram.currentPath.start == tgt.EndPt)
                    {
                        float segTotal = tgt.SegmentTotal > 0.01f ? tgt.SegmentTotal : 1f;
                        float distAcross = tram.currentPath.distanceTravelled + Mathf.Max(0f, segTotal - desiredDist);
                        if (distAcross <= 18f)
                        {
                            float nudge = ClampSafeNudge(-distAcross * 0.12f);
                            if (nudge < 0f)
                            {
                                tram.currentPath.distanceTravelled += nudge;
                                if (tram.currentPath.distanceTravelled <= 0f)
                                {
                                    float underflow = -tram.currentPath.distanceTravelled;
                                    TramPath prev = new TramPath(tgt.StartPt, tgt.EndPt);
                                    prev.distanceTravelled = Mathf.Clamp(prev.DistanceTotal - underflow, Mathf.Min(segMinDist, prev.DistanceTotal), prev.DistanceTotal);
                                    tram.currentPath = prev;
                                    tram.currentPoint = null;
                                }
                            }
                        }
                        else
                        {
                            SnapTramSafely(tram, () =>
                            {
                                TramPath p = new TramPath(tgt.StartPt, tgt.EndPt);
                                p.distanceTravelled = Mathf.Clamp(desiredDist, Mathf.Min(segMinDist, p.DistanceTotal), p.DistanceTotal);
                                tram.currentPath = p;
                                tram.currentPoint = null;
                            });
                        }
                    }
                    else if (!tgt.ForceSnap && tram.currentPath == null && tram.currentPoint != null &&
                             (tram.currentPoint == tgt.StartPt || tram.currentPoint == tgt.EndPt))
                    {
                        TramPath p = new TramPath(tgt.StartPt, tgt.EndPt);
                        p.distanceTravelled = tram.currentPoint == tgt.StartPt ? Mathf.Min(segMinDist, p.DistanceTotal) : p.DistanceTotal;
                        tram.currentPath = p;
                        tram.currentPoint = null;
                    }
                    else
                    {
                        tgt.ForceSnap = false;
                        SnapTramSafely(tram, () =>
                        {
                            TramPath p = new TramPath(tgt.StartPt, tgt.EndPt);
                            p.distanceTravelled = Mathf.Clamp(desiredDist, Mathf.Min(segMinDist, p.DistanceTotal), p.DistanceTotal);
                            tram.currentPath = p;
                            tram.currentPoint = null;
                        });
                    }
                }
                else if (!tgt.HasPath && tgt.CurrentPt != null)
                {
                    if (!tgt.ForceSnap && tram.currentPath != null && tram.currentPath.end == tgt.CurrentPt)
                    {
                        float rem = tram.currentPath.DistanceTotal - tram.currentPath.distanceTravelled;
                        if (rem > 0.25f && rem <= 12f)
                        {
                            tram.currentPath.distanceTravelled += Mathf.Clamp(rem * 0.18f, 0.05f, 0.20f);
                        }
                        else
                        {
                            tram.currentPoint = tgt.CurrentPt;
                            tram.currentPath = null;
                            tram.speed = 0f;
                        }
                    }
                    else if (!tgt.ForceSnap && tram.currentPath != null && tram.currentPath.start == tgt.CurrentPt)
                    {
                        float rem = tram.currentPath.distanceTravelled;
                        if (rem > 0.25f && rem <= 12f)
                        {
                            tram.currentPath.distanceTravelled -= Mathf.Clamp(rem * 0.18f, 0.05f, 0.20f);
                        }
                        else
                        {
                            tram.currentPoint = tgt.CurrentPt;
                            tram.currentPath = null;
                            tram.speed = 0f;
                        }
                    }
                    else if (tram.currentPoint != tgt.CurrentPt || tram.currentPath != null || tgt.ForceSnap)
                    {
                        tgt.ForceSnap = false;
                        SnapTramSafely(tram, () => tram.StopAndTeleport(tgt.CurrentPt));
                    }
                }
            }
        }

        public void BroadcastCountdown(Countdown cd, bool active, float time, bool paused, bool done, DeliveryChannel channel = DeliveryChannel.ReliableOrdered)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || cd == null) return;
            ulong id = _registry.GetId(cd);
            if (id == 0UL) return;
            _session.SendToAllClients(PacketType.CountdownState, channel, w =>
            {
                w.WriteULong(id);
                w.WriteBool(active);
                w.WriteFloat(time);
                w.WriteBool(paused);
                w.WriteBool(done);
            });
        }

        public void BroadcastHookPoint(HookPoint hp, byte op, Vector3 dir)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || hp == null) return;
            ulong id = _registry.GetId(hp);
            if (id == 0UL) return;
            _session.Broadcast(PacketType.HookPointEvent, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteULong(id);
                w.WriteByte(op);
                w.WriteVector3(dir);
            });
        }

        public void BroadcastElevator(Elevator el, byte op, int floor)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || el == null) return;
            ulong id = _registry.GetId(el);
            if (id == 0UL) return;
            _session.Broadcast(PacketType.ElevatorState, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteULong(id);
                w.WriteByte(op);
                w.WriteInt(floor);
            });
        }

        public void BroadcastLimboSwitch(LimboSwitch ls)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || ls == null) return;
            ulong id = _registry.GetId(ls);
            if (id == 0UL) return;
            _session.Broadcast(PacketType.LimboSwitchEvent, DeliveryChannel.ReliableOrdered, w => w.WriteULong(id));
        }

        public void BroadcastBreakable(Breakable b, bool force)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || b == null) return;
            ulong id = _registry.GetId(b);
            if (id == 0UL && !StablePathId.IsInCheckpointTemplate(b.transform))
                id = StablePathId.Compute(b);
            if (id == 0UL) return;
            if (!_brokenBreakableIds.Add(id)) return;
            _session.Broadcast(PacketType.BreakableEvent, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteULong(id);
                w.WriteBool(force);
            });
        }

        public void BroadcastGlass(Glass g)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || g == null) return;
            ulong id = _registry.GetId(g);
            if (id == 0UL) return;
            _session.Broadcast(PacketType.GlassShatter, DeliveryChannel.ReliableOrdered, w => w.WriteULong(id));
        }

        public void BroadcastBonus(Bonus b)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || b == null) return;
            ulong id = _registry.GetId(b);
            if (id == 0UL) return;
            _session.Broadcast(PacketType.BonusPickup, DeliveryChannel.ReliableOrdered, w => w.WriteULong(id));
        }

        public void BroadcastBloodFiller(BloodFiller bf, float fillAmount, bool insta)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || bf == null) return;
            ulong id = _registry.GetId(bf);
            if (id == 0UL) return;
            _session.Broadcast(PacketType.BloodFillerState, DeliveryChannel.ReliableUnordered, w =>
            {
                w.WriteULong(id);
                w.WriteFloat(fillAmount);
                w.WriteBool(insta);
            });
        }

        public void BroadcastMapVar(string key, byte typeTag, int iVal, bool bVal, float fVal, string sVal)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || string.IsNullOrEmpty(key)) return;
            _session.Broadcast(PacketType.MapVarSync, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteString(key);
                w.WriteByte(typeTag);
                if (typeTag == 0) w.WriteInt(iVal);
                else if (typeTag == 1) w.WriteBool(bVal);
                else if (typeTag == 2) w.WriteFloat(fVal);
                else w.WriteString(sVal ?? "");
            });
        }

        public void BroadcastPedestal(ItemPlaceZone zone)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || zone == null) return;
            ulong id = _registry.GetId(zone);
            if (id == 0UL) return;
            _session.Broadcast(PacketType.PedestalState, DeliveryChannel.ReliableOrdered, w => w.WriteULong(id));
        }

        private void OnBreakableReceived(byte fromPeer, NetReader r)
        {
            ulong id = r.ReadULong();
            bool force = r.ReadBool();
            if (_session.IsHost)
            {
                _brokenBreakableIds.Add(id);
                _session.SendToAllClients(PacketType.BreakableEvent, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteULong(id);
                    w.WriteBool(force);
                }, fromPeer);
            }
            else
            {
                _brokenBreakableIds.Add(id);
            }
            BreakableEventsReceived++;
            Breakable b = _registry.Resolve(_registry.Breakables, id);
            if (b != null && !b.broken)
            {
                if (!StablePathId.IsInCheckpointTemplate(b.transform))
                    DoorAndArenaSync.WakeTransformChain(b.transform);
                using (SyncScope.EnterRemote())
                {
                    b.ForceBreak();
                }
            }
        }

        private void OnCountdownStateReceived(byte fromPeer, NetReader r)
        {
            if (_session.IsHost) return;
            ulong id = r.ReadULong();
            bool active = r.ReadBool();
            float hostTime = r.ReadFloat();
            bool paused = r.ReadBool();
            bool done = r.ReadBool();
            CountdownEventsReceived++;
            Countdown cd = _registry.Resolve(_registry.Countdowns, id);
            if (cd == null) return;
            using (SyncScope.EnterRemote())
            {
                if (active && !cd.gameObject.activeInHierarchy && !StablePathId.IsInCheckpointTemplate(cd.transform))
                {
                    DoorAndArenaSync.WakeTransformChain(cd.transform);
                }
                cd.paused = paused;
                float localTime = CountdownTimeRef(cd);
                if (done || Mathf.Abs(localTime - hostTime) > 0.25f)
                {
                    CountdownTimeRef(cd) = done ? 0f : hostTime;
                }
                if (done && !CountdownDoneRef(cd))
                {
                    CountdownTimeRef(cd) = 0f;
                    CountdownDoneRef(cd) = true;
                    cd.onZero?.Invoke();
                }
            }
        }

        private void OnHookPointEventReceived(byte fromPeer, NetReader r)
        {
            ulong id = r.ReadULong();
            byte op = r.ReadByte();
            Vector3 dir = r.ReadVector3();
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.HookPointEvent, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteULong(id);
                    w.WriteByte(op);
                    w.WriteVector3(dir);
                }, fromPeer);
            }
            HookPoint hp = _registry.Resolve(_registry.HookPoints, id);
            if (hp == null) return;
            using (SyncScope.EnterRemote())
            {
                if (op == 0) hp.Hooked();
                else if (op == 1) hp.Unhooked();
                else if (op == 2) hp.Reached(dir);
                else if (op == 3) hp.SwitchPulled();
            }
        }

        private void OnElevatorStateReceived(byte fromPeer, NetReader r)
        {
            ulong id = r.ReadULong();
            byte op = r.ReadByte();
            int floor = r.ReadInt();
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.ElevatorState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteULong(id);
                    w.WriteByte(op);
                    w.WriteInt(floor);
                }, fromPeer);
            }
            ElevatorEventsReceived++;
            Elevator el = _registry.Resolve(_registry.Elevators, id);
            if (el == null) return;
            using (SyncScope.EnterRemote())
            {
                if (!StablePathId.IsInCheckpointTemplate(el.transform))
                    DoorAndArenaSync.WakeTransformChain(el.transform);
                if (op == 0) el.MoveToFloor(floor);
                else if (op == 1) el.TeleportToFloor(floor);
            }
        }

        private void OnLimboSwitchEventReceived(byte fromPeer, NetReader r)
        {
            ulong id = r.ReadULong();
            if (_session.IsHost)
                _session.SendToAllClients(PacketType.LimboSwitchEvent, DeliveryChannel.ReliableOrdered, w => w.WriteULong(id), fromPeer);
            LimboSwitch ls = _registry.Resolve(_registry.LimboSwitches, id);
            if (ls != null && !ls.beenPressed)
            {
                using (SyncScope.EnterRemote()) ls.Pressed();
            }
        }

        private void OnGlassShatterReceived(byte fromPeer, NetReader r)
        {
            ulong id = r.ReadULong();
            if (_session.IsHost)
                _session.SendToAllClients(PacketType.GlassShatter, DeliveryChannel.ReliableOrdered, w => w.WriteULong(id), fromPeer);
            Glass g = _registry.Resolve(_registry.Glasses, id);
            if (g != null && !g.broken)
            {
                using (SyncScope.EnterRemote()) g.Shatter();
            }
        }

        private void OnBonusPickupReceived(byte fromPeer, NetReader r)
        {
            ulong id = r.ReadULong();
            if (_session.IsHost)
                _session.SendToAllClients(PacketType.BonusPickup, DeliveryChannel.ReliableOrdered, w => w.WriteULong(id), fromPeer);
            Bonus b = _registry.Resolve(_registry.Bonuses, id);
            if (b != null)
            {
                using (SyncScope.EnterRemote())
                {
                    b.BeenFound();
                    if (_session.SharedPickups && b.TryGetComponent<DualWieldPickup>(out DualWieldPickup dw) && MonoSingleton<PowerUpMeter>.Instance != null)
                    {
                        MonoSingleton<PowerUpMeter>.Instance.juice = Mathf.Max(MonoSingleton<PowerUpMeter>.Instance.juice, dw.juiceAmount);
                    }
                }
            }
        }

        private void OnBloodFillerReceived(byte fromPeer, NetReader r)
        {
            ulong id = r.ReadULong();
            float amt = r.ReadFloat();
            bool insta = r.ReadBool();
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.BloodFillerState, DeliveryChannel.ReliableUnordered, w =>
                {
                    w.WriteULong(id);
                    w.WriteFloat(amt);
                    w.WriteBool(insta);
                }, fromPeer);
            }
            BloodFiller bf = _registry.Resolve(_registry.BloodFillers, id);
            if (bf == null) return;
            using (SyncScope.EnterRemote())
            {
                if (insta && !bf.fullyFilled) bf.InstaFill();
                else if (amt > bf.fillAmount) bf.FillBloodSlider(amt - bf.fillAmount, bf.transform.position, 0);
            }
        }

        private void OnTramStateReceived(byte fromPeer, NetReader r)
        {
            if (_session.IsHost)
            {
                byte cmd = r.ReadByte();
                ulong ctrlId = r.ReadULong();
                TramControl ctrl = _registry.Resolve(_registry.TramControls, ctrlId);
                byte cmdSeq = 0;
                if (cmd == 0)
                {
                    sbyte delta = (sbyte)r.ReadByte();
                    cmdSeq = r.Remaining >= 1 ? r.ReadByte() : (byte)0;
                    if (ctrl == null) return;
                    _hostTramCmdGraceUntil[ctrl] = Time.realtimeSinceStartup + 0.6f;
                    using (SyncScope.EnterRemote())
                    {
                        if (delta > 0) ctrl.SpeedUp(delta);
                        else if (delta < 0) ctrl.SpeedDown(-delta);
                    }
                }
                else if (cmd == 1)
                {
                    cmdSeq = r.Remaining >= 1 ? r.ReadByte() : (byte)0;
                    if (ctrl == null) return;
                    _hostTramCmdGraceUntil[ctrl] = Time.realtimeSinceStartup + 0.6f;
                    using (SyncScope.EnterRemote())
                    {
                        ctrl.Zap();
                    }
                }
                else return;
                Tram targetTram = TramControlTargetRef(ctrl);
                if (targetTram != null)
                {
                    if (cmdSeq != 0) _hostTramLastCmdSeq[targetTram] = cmdSeq;
                    BroadcastTramStateImmediate(targetTram, forceSnap: false);
                }
                TramControlsSynced++;
                return;
            }
            ulong id = r.ReadULong();
            byte flags = r.ReadByte();
            bool hasPath = (flags & 1) != 0;
            bool powered = (flags & 2) != 0;
            bool forceSnap = (flags & 4) != 0;

            TrainTrackPoint startPt = null;
            TrainTrackPoint endPt = null;
            TrainTrackPoint curPt = null;
            float dist = 0f;
            float segTotal = 0f;
            if (hasPath)
            {
                ulong startId = r.ReadULong();
                ulong endId = r.ReadULong();
                dist = r.ReadFloat();
                segTotal = r.ReadFloat();
                startPt = _registry.Resolve(_registry.TrackPoints, startId);
                endPt = _registry.Resolve(_registry.TrackPoints, endId);
            }
            else
            {
                ulong curId = r.ReadULong();
                curPt = _registry.Resolve(_registry.TrackPoints, curId);
            }
            float speed = r.ReadFloat();
            float zap = r.ReadFloat();
            int step = r.ReadInt();
            byte ackSeq = r.Remaining >= 1 ? r.ReadByte() : (byte)0;

            Tram tram = _registry.Resolve(_registry.Trams, id);
            if (tram == null || tram.GetComponent<ConnectedTram>() != null) return;
            if (!_clientTramTargets.TryGetValue(tram, out ClientTramTarget tgt))
            {
                tgt = new ClientTramTarget();
                _clientTramTargets[tram] = tgt;
            }
            tgt.HasPath = hasPath;
            tgt.StartPt = startPt;
            tgt.EndPt = endPt;
            tgt.CurrentPt = curPt;
            tgt.DistanceTravelled = dist;
            tgt.SegmentTotal = segTotal;
            tgt.HostSpeed = speed;
            tgt.PoweredOn = powered;
            tgt.ZapAmount = zap;
            tgt.SpeedStep = step;
            tgt.AckedCmdSeq = ackSeq;
            tgt.ReceivedAt = Time.realtimeSinceStartup;
            if (forceSnap) tgt.ForceSnap = true;
            TramControlsSynced++;
        }

        private void OnMapVarSyncReceived(byte fromPeer, NetReader r)
        {
            string key = r.ReadString();
            byte tag = r.ReadByte();
            int iv = 0; bool bv = false; float fv = 0f; string sv = "";
            if (tag == 0) iv = r.ReadInt();
            else if (tag == 1) bv = r.ReadBool();
            else if (tag == 2) fv = r.ReadFloat();
            else sv = r.ReadString();

            if (key == "UniqueFishCaught") return;

            if (_session.IsHost)
                BroadcastMapVarRelay(fromPeer, key, tag, iv, bv, fv, sv);

            MapVarManager mvm = MonoSingleton<MapVarManager>.Instance;
            if (mvm == null) return;
            using (SyncScope.EnterRemote())
            {
                if (tag == 0) mvm.SetInt(key, iv, false);
                else if (tag == 1) mvm.SetBool(key, bv, false);
                else if (tag == 2) mvm.SetFloat(key, fv, false);
                else mvm.SetString(key, sv, false);
            }
        }

        private void BroadcastMapVarRelay(byte exclude, string key, byte tag, int iv, bool bv, float fv, string sv)
        {
            _session.SendToAllClients(PacketType.MapVarSync, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteString(key);
                w.WriteByte(tag);
                if (tag == 0) w.WriteInt(iv);
                else if (tag == 1) w.WriteBool(bv);
                else if (tag == 2) w.WriteFloat(fv);
                else w.WriteString(sv ?? "");
            }, exclude);
        }

        private void OnPedestalStateReceived(byte fromPeer, NetReader r)
        {
            ulong id = r.ReadULong();
            if (_session.IsHost)
                _session.SendToAllClients(PacketType.PedestalState, DeliveryChannel.ReliableOrdered, w => w.WriteULong(id), fromPeer);
            ItemPlaceZone z = _registry.Resolve(_registry.Pedestals, id);
            if (z != null)
            {
                using (SyncScope.EnterRemote()) z.CheckItem(false);
            }
        }
    }

    [HarmonyPatch(typeof(Breakable), nameof(Breakable.Bounce))]
    internal static class Patch_Breakable_Bounce
    {
        private static void Postfix(Breakable __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || __instance == null) return;
            if (__instance.crate && !__instance.broken)
            {
                MpRuntime.Instance.Secrets.BroadcastCrateBounce(__instance);
            }
        }
    }

    [HarmonyPatch(typeof(Breakable), nameof(Breakable.ForceBreak))]
    internal static class Patch_Breakable_ForceBreak
    {
        private static void Postfix(Breakable __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastBreakable(__instance, true);
        }
    }

    [HarmonyPatch(typeof(Breakable), nameof(Breakable.Break), new System.Type[] { typeof(float) })]
    internal static class Patch_Breakable_BreakFloat
    {
        private struct BreakState
        {
            public bool WasBroken;
            public bool StashedCrate;
            public int OldCoinAmount;
            public bool OldProtectorCrate;
        }

        private static void Prefix(Breakable __instance, out BreakState __state)
        {
            __state = default;
            if (!SessionManager.IsConnectedFast || __instance == null) return;
            __state.WasBroken = __instance.broken;
            // Avoid double-counting CrateCounter, spawning duplicate CrateCoins, or granting extra hits on remote crate breaks
            if (SyncScope.IsApplyingRemote && __instance.crate)
            {
                __state.StashedCrate = true;
                __state.OldCoinAmount = __instance.coinAmount;
                __state.OldProtectorCrate = __instance.protectorCrate;
                __instance.crate = false;
                __instance.coinAmount = 0;
                __instance.protectorCrate = false;
            }
        }

        private static void Postfix(Breakable __instance, BreakState __state)
        {
            if (!SessionManager.IsConnectedFast || __instance == null) return;
            if (__state.StashedCrate)
            {
                __instance.crate = true;
                __instance.coinAmount = __state.OldCoinAmount;
                __instance.protectorCrate = __state.OldProtectorCrate;
            }
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null) return;
            if (!__state.WasBroken && __instance.broken)
            {
                MpRuntime.Instance.WorldObjects.BroadcastBreakable(__instance, false);
            }
        }
    }

    [HarmonyPatch(typeof(Countdown), "OnEnable")]
    internal static class Patch_Countdown_OnEnable
    {
        private static void Postfix(Countdown __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost) return;
            MpRuntime.Instance.WorldObjects.BroadcastCountdown(__instance, true, WorldObjectsSync.CountdownTimeRef(__instance), __instance.paused, WorldObjectsSync.CountdownDoneRef(__instance));
        }
    }

    [HarmonyPatch(typeof(Countdown), nameof(Countdown.PauseState))]
    internal static class Patch_Countdown_PauseState
    {
        private static void Postfix(Countdown __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost) return;
            MpRuntime.Instance.WorldObjects.BroadcastCountdown(__instance, __instance.gameObject.activeInHierarchy, WorldObjectsSync.CountdownTimeRef(__instance), __instance.paused, WorldObjectsSync.CountdownDoneRef(__instance));
        }
    }

    [HarmonyPatch(typeof(Countdown), nameof(Countdown.ChangeTime))]
    internal static class Patch_Countdown_ChangeTime
    {
        private static void Postfix(Countdown __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost) return;
            MpRuntime.Instance.WorldObjects.BroadcastCountdown(__instance, __instance.gameObject.activeInHierarchy, WorldObjectsSync.CountdownTimeRef(__instance), __instance.paused, WorldObjectsSync.CountdownDoneRef(__instance));
        }
    }

    [HarmonyPatch(typeof(Countdown), nameof(Countdown.ResetTime))]
    internal static class Patch_Countdown_ResetTime
    {
        private static void Postfix(Countdown __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost) return;
            MpRuntime.Instance.WorldObjects.BroadcastCountdown(__instance, __instance.gameObject.activeInHierarchy, WorldObjectsSync.CountdownTimeRef(__instance), __instance.paused, WorldObjectsSync.CountdownDoneRef(__instance));
        }
    }

    [HarmonyPatch(typeof(Countdown), "Update")]
    internal static class Patch_Countdown_Update
    {
        private static bool Prefix(Countdown __instance, out bool __state)
        {
            __state = __instance != null && WorldObjectsSync.CountdownDoneRef(__instance);
            if (__instance == null || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return true;
            if (MpRuntime.Instance.Session.IsClient && !__state)
            {
                float t = WorldObjectsSync.CountdownTimeRef(__instance);
                if (t <= Time.deltaTime)
                {
                    WorldObjectsSync.CountdownTimeRef(__instance) = 0.01f;
                    return false;
                }
            }
            return true;
        }

        private static void Postfix(Countdown __instance, bool __state)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost || __instance == null) return;
            if (!__state && WorldObjectsSync.CountdownDoneRef(__instance))
            {
                MpRuntime.Instance.WorldObjects.BroadcastCountdown(__instance, true, 0f, false, true);
            }
        }
    }

    [HarmonyPatch(typeof(BloodFiller), nameof(BloodFiller.FillBloodSlider))]
    internal static class Patch_BloodFiller_FillBloodSlider
    {
        private static void Postfix(BloodFiller __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastBloodFiller(__instance, __instance.fillAmount, false);
        }
    }

    [HarmonyPatch(typeof(BloodFiller), "FullyFilled")]
    internal static class Patch_BloodFiller_FullyFilled
    {
        private static void Postfix(BloodFiller __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastBloodFiller(__instance, __instance.fullFillThreshold, true);
        }
    }

    [HarmonyPatch(typeof(HookPoint), nameof(HookPoint.Hooked))]
    internal static class Patch_HookPoint_Hooked
    {
        private static void Postfix(HookPoint __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastHookPoint(__instance, 0, Vector3.zero);
        }
    }

    [HarmonyPatch(typeof(HookPoint), nameof(HookPoint.Unhooked))]
    internal static class Patch_HookPoint_Unhooked
    {
        private static void Postfix(HookPoint __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastHookPoint(__instance, 1, Vector3.zero);
        }
    }

    [HarmonyPatch(typeof(HookPoint), nameof(HookPoint.Reached), new[] { typeof(Vector3) })]
    internal static class Patch_HookPoint_Reached
    {
        private static void Postfix(HookPoint __instance, Vector3 direction)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastHookPoint(__instance, 2, direction);
        }
    }

    [HarmonyPatch(typeof(HookPoint), nameof(HookPoint.SwitchPulled))]
    internal static class Patch_HookPoint_SwitchPulled
    {
        private static void Postfix(HookPoint __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastHookPoint(__instance, 3, Vector3.zero);
        }
    }

    [HarmonyPatch(typeof(Elevator), nameof(Elevator.MoveToFloor))]
    internal static class Patch_Elevator_MoveToFloor
    {
        private static void Postfix(Elevator __instance, int target)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastElevator(__instance, 0, target);
        }
    }

    [HarmonyPatch(typeof(Elevator), nameof(Elevator.TeleportToFloor))]
    internal static class Patch_Elevator_TeleportToFloor
    {
        private static void Postfix(Elevator __instance, int target)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastElevator(__instance, 1, target);
        }
    }

    [HarmonyPatch(typeof(LimboSwitch), nameof(LimboSwitch.Pressed))]
    internal static class Patch_LimboSwitch_Pressed
    {
        private static void Postfix(LimboSwitch __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastLimboSwitch(__instance);
        }
    }

    [HarmonyPatch(typeof(Glass), nameof(Glass.Shatter))]
    internal static class Patch_Glass_Shatter
    {
        private static void Postfix(Glass __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastGlass(__instance);
        }
    }

    [HarmonyPatch(typeof(Bonus), nameof(Bonus.BeenFound))]
    internal static class Patch_Bonus_BeenFound
    {
        private static void Prefix(Bonus __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastBonus(__instance);
        }
    }

    [HarmonyPatch(typeof(BloodFiller), nameof(BloodFiller.InstaFill))]
    internal static class Patch_BloodFiller_InstaFill
    {
        private static void Postfix(BloodFiller __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastBloodFiller(__instance, __instance.fullFillThreshold, true);
        }
    }

    [HarmonyPatch(typeof(ItemPlaceZone), nameof(ItemPlaceZone.CheckItem))]
    internal static class Patch_ItemPlaceZone_CheckItem
    {
        private static void Postfix(ItemPlaceZone __instance, bool prelim)
        {
            if (prelim || SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastPedestal(__instance);
        }
    }

    [HarmonyPatch(typeof(MapVarManager), nameof(MapVarManager.SetInt))]
    internal static class Patch_MapVar_SetInt
    {
        private static void Postfix(string key, int value)
        {
            if (key == "UniqueFishCaught") return;
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastMapVar(key, 0, value, false, 0f, null);
        }
    }

    [HarmonyPatch(typeof(MapVarManager), nameof(MapVarManager.SetBool))]
    internal static class Patch_MapVar_SetBool
    {
        private static void Postfix(string key, bool value)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastMapVar(key, 1, 0, value, 0f, null);
        }
    }

    [HarmonyPatch(typeof(MapVarManager), nameof(MapVarManager.SetFloat))]
    internal static class Patch_MapVar_SetFloat
    {
        private static void Postfix(string key, float value)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastMapVar(key, 2, 0, false, value, null);
        }
    }

    [HarmonyPatch(typeof(MapVarManager), nameof(MapVarManager.SetString))]
    internal static class Patch_MapVar_SetString
    {
        private static void Postfix(string key, string value)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.WorldObjects.BroadcastMapVar(key, 3, 0, false, 0f, value);
        }
    }

    [HarmonyPatch(typeof(Punch), nameof(Punch.ForceHold))]
    internal static class Patch_Punch_ForceHold
    {
        private static bool Prefix(ItemIdentifier itid)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return true;
            return MpRuntime.Instance.WorldObjects.CanLocalPickUp(itid);
        }

        private static void Postfix(ItemIdentifier itid, bool __runOriginal)
        {
            if (!__runOriginal || SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return;
            MpRuntime.Instance.WorldObjects.OnLocalPickedUp(itid);
        }
    }

    [HarmonyPatch(typeof(Punch), nameof(Punch.PlaceHeldObject))]
    internal static class Patch_Punch_PlaceHeldObject
    {
        private static void Prefix(Punch __instance, out ItemIdentifier __state)
        {
            __state = __instance != null ? __instance.heldItem : null;
        }

        private static void Postfix(ItemPlaceZone[] placeZones, ItemIdentifier __state)
        {
            if (__state == null || SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return;
            ItemPlaceZone z = (placeZones != null && placeZones.Length > 0) ? placeZones[0] : null;
            MpRuntime.Instance.WorldObjects.OnLocalPlaced(__state, z);
        }
    }

    [HarmonyPatch(typeof(Punch), nameof(Punch.ForceDrop))]
    internal static class Patch_Punch_ForceDrop
    {
        private static void Prefix(Punch __instance, out ItemIdentifier __state)
        {
            __state = __instance != null ? __instance.heldItem : null;
        }

        private static void Postfix(ItemIdentifier __state)
        {
            if (__state == null || SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return;
            MpRuntime.Instance.WorldObjects.OnLocalDropped(__state);
        }
    }

    [HarmonyPatch(typeof(TramControl), nameof(TramControl.SpeedUp), new[] { typeof(int) })]
    internal static class Patch_TramControl_SpeedUp
    {
        private static void Postfix(TramControl __instance, int amount, bool __result)
        {
            if (!__result || SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return;
            if (MpRuntime.Instance.Session.IsClient)
            {
                MpRuntime.Instance.WorldObjects.SendTramControlStep(__instance, amount);
            }
            else if (MpRuntime.Instance.Session.IsHost)
            {
                Tram t = WorldObjectsSync.TramControlTargetRef(__instance);
                if (t != null) MpRuntime.Instance.WorldObjects.BroadcastTramStateImmediate(t, forceSnap: false);
            }
        }
    }

    [HarmonyPatch(typeof(TramControl), nameof(TramControl.SpeedDown), new[] { typeof(int) })]
    internal static class Patch_TramControl_SpeedDown
    {
        private static void Postfix(TramControl __instance, int amount, bool __result)
        {
            if (!__result || SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return;
            if (MpRuntime.Instance.Session.IsClient)
            {
                MpRuntime.Instance.WorldObjects.SendTramControlStep(__instance, -amount);
            }
            else if (MpRuntime.Instance.Session.IsHost)
            {
                Tram t = WorldObjectsSync.TramControlTargetRef(__instance);
                if (t != null) MpRuntime.Instance.WorldObjects.BroadcastTramStateImmediate(t, forceSnap: false);
            }
        }
    }

    [HarmonyPatch(typeof(TramControl), nameof(TramControl.Zap))]
    internal static class Patch_TramControl_Zap
    {
        private static void Postfix(TramControl __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return;
            if (MpRuntime.Instance.Session.IsClient)
            {
                MpRuntime.Instance.WorldObjects.SendTramControlZap(__instance);
            }
            else if (MpRuntime.Instance.Session.IsHost)
            {
                Tram t = WorldObjectsSync.TramControlTargetRef(__instance);
                if (t != null) MpRuntime.Instance.WorldObjects.BroadcastTramStateImmediate(t, forceSnap: false);
            }
        }
    }

    [HarmonyPatch(typeof(TramControl), "FixedUpdate")]
    internal static class Patch_TramControl_FixedUpdate
    {
        private static bool Prefix(TramControl __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || __instance == null)
                return true;
            // On Client, Host owns currentSpeedStep; don't let Client's distance zero it out.
            if (MpRuntime.Instance.Session.IsClient)
                return false;
            // On Host, only auto-stop if ALL living players in this scene are beyond maxPlayerDistance.
            if (__instance.maxPlayerDistance != 0f && !MpRuntime.Instance.WorldObjects.IsAnyPlayerNearTramControl(__instance))
            {
                __instance.currentSpeedStep = 0;
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(Tram), "FixedUpdate")]
    internal static class Patch_Tram_FixedUpdate
    {
        private static void Prefix(Tram __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsClient || __instance == null)
                return;
            MpRuntime.Instance.WorldObjects.ApplyClientTramPreFixedUpdate(__instance);
        }
    }

    [HarmonyPatch(typeof(Tram), nameof(Tram.TurnOn))]
    internal static class Patch_Tram_TurnOn
    {
        private static void Postfix(Tram __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost) return;
            MpRuntime.Instance.WorldObjects.BroadcastTramStateImmediate(__instance, forceSnap: false);
        }
    }

    [HarmonyPatch(typeof(Tram), nameof(Tram.ShutDown))]
    internal static class Patch_Tram_ShutDown
    {
        private static void Postfix(Tram __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost) return;
            MpRuntime.Instance.WorldObjects.BroadcastTramStateImmediate(__instance, forceSnap: false);
        }
    }

    [HarmonyPatch(typeof(Tram), nameof(Tram.StopAndTeleport))]
    internal static class Patch_Tram_StopAndTeleport
    {
        private static void Postfix(Tram __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost) return;
            MpRuntime.Instance.WorldObjects.BroadcastTramStateImmediate(__instance, forceSnap: true);
        }
    }
}
