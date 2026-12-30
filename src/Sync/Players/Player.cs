using System.Collections.Generic;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Players
{
    public sealed class PlayerSyncManager
    {
        public readonly Dictionary<byte, RemotePlayerAvatar> Avatars = new Dictionary<byte, RemotePlayerAvatar>();
        private readonly SessionManager _session;
        private static readonly AccessTools.FieldRef<HookArm, Vector3> HookPointRef = AccessTools.FieldRefAccess<HookArm, Vector3>("hookPoint");
        private static readonly AccessTools.FieldRef<HookArm, Vector3> HookThrowDirRef = AccessTools.FieldRefAccess<HookArm, Vector3>("throwDirection");
        private static readonly AccessTools.FieldRef<HookArm, bool> HookReturningRef = AccessTools.FieldRefAccess<HookArm, bool>("returning");
        private static readonly AccessTools.FieldRef<HookArm, LayerMask> HookEnviroMaskRef = AccessTools.FieldRefAccess<HookArm, LayerMask>("enviroMask");
        private static readonly AccessTools.FieldRef<HookArm, Transform> HookCaughtTransformRef = AccessTools.FieldRefAccess<HookArm, Transform>("caughtTransform");
        private static readonly AccessTools.FieldRef<HookArm, Vector3> HookCaughtPointRef = AccessTools.FieldRefAccess<HookArm, Vector3>("caughtPoint");
        private static readonly AccessTools.FieldRef<HookArm, Collider> HookCaughtColliderRef = AccessTools.FieldRefAccess<HookArm, Collider>("caughtCollider");
        private static readonly AccessTools.FieldRef<HookArm, EnemyIdentifier> HookCaughtEidRef = AccessTools.FieldRefAccess<HookArm, EnemyIdentifier>("caughtEid");
        private static readonly AccessTools.FieldRef<HookArm, HookPoint> HookCaughtHookRef = AccessTools.FieldRefAccess<HookArm, HookPoint>("caughtHook");
        private static readonly AccessTools.FieldRef<HookArm, GroundCheckEnemy> HookEnemyGroundCheckRef = AccessTools.FieldRefAccess<HookArm, GroundCheckEnemy>("enemyGroundCheck");
        private static readonly AccessTools.FieldRef<HookArm, Rigidbody> HookEnemyRbRef = AccessTools.FieldRefAccess<HookArm, Rigidbody>("enemyRigidbody");
        private static readonly AccessTools.FieldRef<HookArm, bool> HookLightTargetRef = AccessTools.FieldRefAccess<HookArm, bool>("lightTarget");
        private static readonly AccessTools.FieldRef<HookArm, Vector3> HookCaughtDirRef = AccessTools.FieldRefAccess<HookArm, Vector3>("caughtDir");
        private static readonly AccessTools.FieldRef<HookArm, AudioSource> HookAudRef = AccessTools.FieldRefAccess<HookArm, AudioSource>("aud");

        public int PvpHitsSent => MpRuntime.Instance?.Pvp?.PvpHitsSent ?? 0;
        public int PvpHitsReceived => MpRuntime.Instance?.Pvp?.PvpHitsReceived ?? 0;
        public int LastPvpDamageReceived => MpRuntime.Instance?.Pvp?.LastPvpDamageReceived ?? 0;
        public int TeammateWhiplashCatches { get; private set; }
        private EnemyIdentifier _lastHookedPvpEid;
        private static readonly AccessTools.FieldRef<PlatformerMovement, bool> PmSpinningRef = AccessTools.FieldRefAccess<PlatformerMovement, bool>("spinning");
        private static readonly AccessTools.FieldRef<PlatformerMovement, bool> PmSlammingRef = AccessTools.FieldRefAccess<PlatformerMovement, bool>("slamming");
        private static readonly AccessTools.FieldRef<PlatformerMovement, bool> PmBoostRef = AccessTools.FieldRefAccess<PlatformerMovement, bool>("boost");
        private static readonly AccessTools.FieldRef<PlatformerMovement, bool> PmJumpingRef = AccessTools.FieldRefAccess<PlatformerMovement, bool>("jumping");
        private static readonly AccessTools.FieldRef<PlatformerMovement, bool> PmAboutToSlamRef = AccessTools.FieldRefAccess<PlatformerMovement, bool>("aboutToSlam");
        private static readonly AccessTools.FieldRef<PlatformerMovement, bool> PmInvincibleRef = AccessTools.FieldRefAccess<PlatformerMovement, bool>("invincible");
        private static readonly AccessTools.FieldRef<PlatformerMovement, float> PmSuperTimerRef = AccessTools.FieldRefAccess<PlatformerMovement, float>("superTimer");
        private static readonly AccessTools.FieldRef<PlatformerMovement, float> PmBoostChargeRef = AccessTools.FieldRefAccess<PlatformerMovement, float>("boostCharge");
        private static readonly AccessTools.FieldRef<PlatformerMovement, Vector3> PmMoveDirRef = AccessTools.FieldRefAccess<PlatformerMovement, Vector3>("movementDirection");
        private float _nextSendTime;
        private float _nextPortalRetry;
        private float _nextLocalSkinCheck;
        private bool _wasWhiplashActive;
        private bool _prevPmBoost;
        private bool _prevPmAboutToSlam;
        private uint _lastWhiplashPullNetId;
        private float _nextWhiplashPullSendTime;

        public bool AnyRemoteAvatarMoved
        {
            get
            {
                foreach (var kv in Avatars)
                {
                    if (kv.Value != null && kv.Value.HasMovedSinceSpawn)
                        return true;
                }
                return false;
            }
        }

        public bool AnyRemoteAvatarRealV1
        {
            get
            {
                foreach (var kv in Avatars)
                {
                    if (kv.Value != null && kv.Value.HasRealV1Model)
                        return true;
                }
                return false;
            }
        }

        public PlayerSyncManager(SessionManager session)
        {
            _session = session;
            _session.RegisterHandler(PacketType.PlayerPose, OnPlayerPoseReceived);
            _session.RegisterHandler(PacketType.PlayerAction, OnPlayerActionReceived);
            _session.RegisterHandler(PacketType.PlayerAppearance, OnPlayerAppearanceReceived);
            _session.RegisterHandler(PacketType.WhiplashState, OnWhiplashStateReceived);
            _session.RegisterHandler(PacketType.PlatformerState, OnPlatformerStateReceived);
            _session.RegisterHandler(PacketType.TeleportPlayer, OnTeleportPlayerReceived);
            _session.OnPlayerLeft += HandlePlayerLeft;
            _session.OnSessionChanged += HandleSessionChanged;
        }

        public void OnSceneLoaded()
        {
            ClearAvatars();
            V1BodyRig.OnSceneLoaded();
            PlatformerBodyRig.OnSceneLoaded();
            V1Skins.OnSceneLoaded();
            _nextPortalRetry = Time.realtimeSinceStartup + 0.5f;
            _nextLocalSkinCheck = 0f;
            _prevPmBoost = false;
            _prevPmAboutToSlam = false;
            _lastWhiplashPullNetId = 0u;
            _nextWhiplashPullSendTime = 0f;
        }

        public void ClearAvatars()
        {
            foreach (var kv in Avatars)
            {
                if (kv.Value != null)
                {
                    kv.Value.UnregisterTargetTracker();
                    UnityEngine.Object.Destroy(kv.Value.gameObject);
                }
            }
            Avatars.Clear();
        }

        public void OnPeerSceneChanged(byte peerId, string newScene)
        {
            if (peerId == _session.LocalPlayerId) return;
            if (_session.Players.TryGetValue(peerId, out PlayerInfo info))
            {
                info.SceneName = newScene ?? "";
            }
            if (Avatars.TryGetValue(peerId, out RemotePlayerAvatar av))
            {
                string curScene = SessionManager.GetSafeSceneName();
                bool sameScene = string.IsNullOrEmpty(newScene) || newScene == curScene;
                if (!sameScene)
                {
                    if (av != null)
                    {
                        av.UnregisterTargetTracker();
                        UnityEngine.Object.Destroy(av.gameObject);
                    }
                    Avatars.Remove(peerId);
                }
                else if (av != null)
                {
                    av.SceneName = newScene;
                }
            }
        }

        private void HandlePlayerLeft(byte peerId, string reason)
        {
            if (Avatars.TryGetValue(peerId, out RemotePlayerAvatar av))
            {
                if (av != null)
                {
                    av.UnregisterTargetTracker();
                    UnityEngine.Object.Destroy(av.gameObject);
                }
                Avatars.Remove(peerId);
            }
        }

        private void HandleSessionChanged()
        {
            if (!_session.IsActive)
            {
                ClearAvatars();
            }
        }

        public void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (now >= _nextLocalSkinCheck)
            {
                _nextLocalSkinCheck = now + 1.5f;
                V1Skins.ApplyLocalPlayerSkin((V1SkinPreset)_session.LocalSkinPreset, _session.LocalBodyColor, _session.LocalWingColor);
            }

            if (!_session.IsConnected)
                return;

            if (_session.IsHost && _session.Transport.ConnectedPeerCount == 0)
                return;

            PlayerTracker ptCheck = MonoSingleton<PlayerTracker>.Instance;
            if (ptCheck != null && ptCheck.playerType == PlayerType.Platformer && MonoSingleton<PlatformerMovement>.Instance != null)
            {
                PlatformerMovement pmFx = MonoSingleton<PlatformerMovement>.Instance;
                bool boostDash = PmBoostRef(pmFx) && !pmFx.sliding;
                if (boostDash && !_prevPmBoost)
                {
                    Vector3 fwd = pmFx.playerModel != null ? pmFx.playerModel.forward : Vector3.forward;
                    SendLocalPlatformerFx(PlatformerFxOp.Dash, fwd, (byte)Mathf.Clamp(pmFx.extraHits, 0, 3));
                }
                _prevPmBoost = boostDash;

                bool aboutSlam = PmAboutToSlamRef(pmFx);
                if (aboutSlam && !_prevPmAboutToSlam)
                {
                    SendLocalPlatformerFx(PlatformerFxOp.SlamWindUp, Vector3.down, (byte)Mathf.Clamp(pmFx.extraHits, 0, 3));
                }
                _prevPmAboutToSlam = aboutSlam;
            }
            else
            {
                _prevPmBoost = false;
                _prevPmAboutToSlam = false;
            }

            if (now >= _nextSendTime)
            {
                _nextSendTime = now + (1f / 30f);
                SendLocalPose();
                SendWhiplashIfChanged();
            }

            // Client -> Host Whiplash pull enemy sync
            if (_session.IsClient)
            {
                UpdateClientWhiplashPull(now);
            }

            // Per-avatar jitter-buffered local playout clock (no fragile RTT offset drift)
            NetPeerStats st = _session.Transport.GetAggregateStats();

            bool retryPortal = now >= _nextPortalRetry;
            if (retryPortal) _nextPortalRetry = now + 2.0f;
            string curScene = SessionManager.GetSafeSceneName();

            List<byte> staleScenePeers = null;
            foreach (var kv in Avatars)
            {
                RemotePlayerAvatar av = kv.Value;
                if (av == null) continue;
                string peerScene = av.SceneName;
                if (_session.Players.TryGetValue(kv.Key, out PlayerInfo pInfo) && !string.IsNullOrEmpty(pInfo.SceneName))
                {
                    peerScene = pInfo.SceneName;
                    av.SceneName = peerScene;
                }
                bool sameScene = string.IsNullOrEmpty(peerScene) || peerScene == curScene;
                if (!sameScene)
                {
                    av.UnregisterTargetTracker();
                    UnityEngine.Object.Destroy(av.gameObject);
                    if (staleScenePeers == null) staleScenePeers = new List<byte>(2);
                    staleScenePeers.Add(kv.Key);
                    continue;
                }
                if (retryPortal && (!av.IsTargetTrackerRegistered || !av.HasPortalAwareRenderer))
                {
                    av.TryRegisterPortalAndTargetSystems();
                }
                if (!av.gameObject.activeSelf)
                    av.gameObject.SetActive(true);
                av.SampleAndApply(st.JitterMs);
            }
            if (staleScenePeers != null)
            {
                for (int i = 0; i < staleScenePeers.Count; i++)
                    Avatars.Remove(staleScenePeers[i]);
            }
        }

        private void UpdateClientWhiplashPull(float now)
        {
            var enemies = MpRuntime.Instance?.Enemies;
            if (enemies == null) return;
            HookArm hook = MonoSingleton<HookArm>.Instance;
            EnemyIdentifier caught = (hook != null && hook.state == HookState.Pulling && HookLightTargetRef(hook)) ? HookCaughtEidRef(hook) : null;
            uint netId = 0u;
            if (caught != null && !caught.dead)
            {
                enemies.TryGetNetId(caught, out netId);
            }

            if (netId != 0u)
            {
                bool started = _lastWhiplashPullNetId != netId;
                if (started && _lastWhiplashPullNetId != 0u)
                {
                    SendWhiplashPull(_lastWhiplashPullNetId, 0, Vector3.zero, Vector3.up, DeliveryChannel.ReliableOrdered);
                }
                _lastWhiplashPullNetId = netId;
                enemies.LocalWhiplashPullNetId = netId;
                if (started || now >= _nextWhiplashPullSendTime)
                {
                    _nextWhiplashPullSendTime = now + (1f / 30f);
                    NewMovement nm = MonoSingleton<NewMovement>.Instance;
                    Vector3 pullPos = nm != null ? nm.transform.position : hook.transform.position;
                    Vector3 cDir = HookCaughtDirRef(hook);
                    if (cDir.sqrMagnitude < 0.01f) cDir = Vector3.up;
                    SendWhiplashPull(netId, 1, pullPos, cDir, started ? DeliveryChannel.ReliableOrdered : DeliveryChannel.UnreliableSequenced);
                }
            }
            else if (_lastWhiplashPullNetId != 0u)
            {
                SendWhiplashPull(_lastWhiplashPullNetId, 0, Vector3.zero, Vector3.up, DeliveryChannel.ReliableOrdered);
                _lastWhiplashPullNetId = 0u;
                enemies.LocalWhiplashPullNetId = 0u;
            }
        }

        private void SendWhiplashPull(uint enemyNetId, byte phase, Vector3 pullTargetPos, Vector3 caughtDir, DeliveryChannel channel)
        {
            byte myId = _session.LocalPlayerId;
            _session.SendToHost(PacketType.WhiplashPullEnemy, channel, w =>
            {
                w.WriteByte(myId);
                w.WriteUInt(enemyNetId);
                w.WriteByte(phase);
                w.WriteVector3(pullTargetPos);
                w.WriteVector3(caughtDir);
            });
        }

        public void SendLocalPlatformerFx(PlatformerFxOp op, Vector3 dir, byte extraHits)
        {
            if (!_session.IsConnected) return;
            byte myId = _session.LocalPlayerId;
            _session.Broadcast(PacketType.PlatformerState, DeliveryChannel.ReliableUnordered, w =>
            {
                w.WriteByte(myId);
                w.WriteByte((byte)op);
                w.WriteVector3(dir);
                w.WriteByte(extraHits);
            });
        }

        private void OnPlatformerStateReceived(byte fromPeer, NetReader r)
        {
            byte playerId = r.ReadByte();
            byte op = r.ReadByte();
            Vector3 dir = r.ReadVector3();
            byte extraHits = r.Remaining > 0 ? r.ReadByte() : (byte)0;

            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.PlatformerState, DeliveryChannel.ReliableUnordered, w =>
                {
                    w.WriteByte(playerId);
                    w.WriteByte(op);
                    w.WriteVector3(dir);
                    w.WriteByte(extraHits);
                }, fromPeer);
            }

            if (playerId != _session.LocalPlayerId && Avatars.TryGetValue(playerId, out RemotePlayerAvatar av) && av != null)
            {
                av.PlayPlatformerEffect((PlatformerFxOp)op, dir, extraHits);
            }
        }

        public void SendLocalV1Move(byte moveKind, float value)
        {
            if (!_session.IsConnected) return;
            byte myId = _session.LocalPlayerId;
            _session.Broadcast(PacketType.PlayerAction, DeliveryChannel.Unreliable, w =>
            {
                w.WriteByte(myId);
                w.WriteByte(moveKind);
                w.WriteFloat(value);
            });
        }

        private void OnPlayerActionReceived(byte fromPeer, NetReader r)
        {
            byte playerId = r.ReadByte();
            byte moveKind = r.ReadByte();
            float value = r.ReadFloat();

            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.PlayerAction, DeliveryChannel.Unreliable, w =>
                {
                    w.WriteByte(playerId);
                    w.WriteByte(moveKind);
                    w.WriteFloat(value);
                }, fromPeer);
            }

            if (playerId != _session.LocalPlayerId && Avatars.TryGetValue(playerId, out RemotePlayerAvatar av) && av != null)
            {
                av.PlayV1Move(moveKind, value, true);
            }
        }

        private void SendLocalPose()
        {
            string scene = SessionManager.GetSafeSceneName();
            Vector3 pos = Vector3.zero;
            Vector3 vel = Vector3.zero;
            Quaternion bodyRot = Quaternion.identity;
            float lookYaw = 0f;
            float lookPitch = 0f;
            Vector3 gravDir = Vector3.down;
            int hp = 100;
            float antiHp = 0f;
            byte flags = 0;
            byte wSlot = V1BodyRig.WeaponNone;
            byte wVar = 255;
            byte extraFlags = 0;

            PlayerTracker pt = MonoSingleton<PlayerTracker>.Instance;
            if (pt != null && pt.playerType == PlayerType.Platformer && MonoSingleton<PlatformerMovement>.Instance != null)
            {
                PlatformerMovement pm = MonoSingleton<PlatformerMovement>.Instance;
                pos = pm.transform.position;
                vel = pm.rb != null ? pm.rb.velocity : Vector3.zero;
                bodyRot = pm.playerModel != null ? pm.playerModel.rotation : pm.transform.rotation;
                lookYaw = bodyRot.eulerAngles.y;
                hp = pm.dead ? 0 : 100;
                antiHp = PmBoostChargeRef(pm);
                flags |= PlayerFlags.Platformer;
                if (pm.dead) flags |= PlayerFlags.Dead;
                if (pm.groundCheck != null && pm.groundCheck.onGround) flags |= PlayerFlags.Grounded;
                if (pm.sliding) flags |= PlayerFlags.Sliding;
                if (PmBoostRef(pm)) flags |= PlayerFlags.Dashing;
                wSlot = (byte)Mathf.Clamp(pm.extraHits, 0, 3);
                byte pBits = 0;
                Vector3 mDir = PmMoveDirRef(pm);
                float hSpdSq = vel.x * vel.x + vel.z * vel.z;
                if (mDir.sqrMagnitude > 0.01f || hSpdSq > 0.25f) pBits |= 1;
                if (PmJumpingRef(pm)) pBits |= 2;
                if (PmAboutToSlamRef(pm)) pBits |= 4;
                if (PmInvincibleRef(pm) && pm.extraHits < 3) pBits |= 8;
                if (PmSuperTimerRef(pm) > 0f || pm.extraHits >= 3) pBits |= 16;
                wVar = pBits;
                if (PmSlammingRef(pm)) extraFlags |= 2;
                if (PmSpinningRef(pm)) extraFlags |= 4;
            }
            else if (MonoSingleton<NewMovement>.Instance != null)
            {
                NewMovement nm = MonoSingleton<NewMovement>.Instance;
                pos = nm.transform.position;
                vel = nm.rb != null ? nm.rb.velocity : Vector3.zero;
                bodyRot = nm.transform.rotation;
                if (nm.cc != null)
                {
                    lookYaw = nm.cc.rotationY;
                    lookPitch = nm.cc.rotationX;
                    // Combine yaw with body up for full Layer 8 gravity support
                    bodyRot = Quaternion.FromToRotation(Vector3.up, nm.transform.up) * Quaternion.Euler(0f, lookYaw, 0f);
                }
                if (nm.rb != null)
                {
                    gravDir = nm.rb.GetGravityDirection();
                }
                hp = nm.hp;
                antiHp = nm.antiHp;
                if (nm.gc != null && nm.gc.onGround) flags |= PlayerFlags.Grounded;
                if (nm.sliding) flags |= PlayerFlags.Sliding;
                if (nm.boost) flags |= PlayerFlags.Dashing;
                if (nm.dead) flags |= PlayerFlags.Dead;
                if (MonoSingleton<HookArm>.Instance != null && MonoSingleton<HookArm>.Instance.state != HookState.Ready)
                    flags |= PlayerFlags.Whiplash;
                if (nm.gc != null && nm.gc.heavyFall)
                    extraFlags |= 2;
                if (MonoSingleton<PowerUpMeter>.Instance != null && MonoSingleton<PowerUpMeter>.Instance.juice > 0f)
                    flags |= PlayerFlags.DualWield;
                if (MonoSingleton<GunControl>.Instance != null)
                {
                    GunControl gc = MonoSingleton<GunControl>.Instance;
                    GameObject curW = gc.currentWeapon;
                    if (curW != null && curW.activeInHierarchy)
                    {
                        int slot0 = gc.currentSlotIndex - 1;
                        wSlot = (slot0 >= 0 && slot0 <= 4) ? (byte)slot0 : V1BodyRig.WeaponNone;
                        if (curW.TryGetComponent(out WeaponIdentifier wid) && wid.alternateVersion)
                            extraFlags |= 1;
                        if (curW.TryGetComponent(out WeaponIcon icon) && icon.weaponDescriptor != null)
                            wVar = (byte)icon.weaponDescriptor.variationColor;
                        else
                            wVar = (byte)Mathf.Clamp(gc.currentVariationIndex, 0, 255);
                    }
                    else
                    {
                        wSlot = V1BodyRig.WeaponNone;
                        wVar = 255;
                    }
                }
            }
            else
            {
                return;
            }

            if (_session.Players.TryGetValue(_session.LocalPlayerId, out PlayerInfo me))
            {
                me.Position = pos;
                me.Hp = hp;
                me.Dead = (flags & PlayerFlags.Dead) != 0;
                me.SceneName = scene;
            }

            double st = _session.ServerTime;
            byte myId = _session.LocalPlayerId;
            _session.Broadcast(PacketType.PlayerPose, DeliveryChannel.UnreliableSequenced, w =>
            {
                w.WriteByte(myId);
                w.WriteDouble(st);
                w.WriteString(scene);
                w.WriteVector3(pos);
                w.WriteVector3(vel);
                w.WriteQuaternionCompact(bodyRot);
                w.WriteFloat(lookYaw);
                w.WriteFloat(lookPitch);
                w.WriteVector3(gravDir);
                w.WriteShort((short)Mathf.Clamp(hp, -100, 1000));
                w.WriteFloat(antiHp);
                w.WriteByte(flags);
                w.WriteByte(wSlot);
                w.WriteByte(wVar);
                w.WriteByte(extraFlags);
            });
        }

        private void SendWhiplashIfChanged()
        {
            HookArm hook = MonoSingleton<HookArm>.Instance;
            if (hook == null) return;
            bool returning = HookReturningRef(hook);
            byte state = 0;
            if (hook.state == HookState.Throwing) state = 1;
            else if (hook.state == HookState.Caught || hook.state == HookState.Pulling) state = 2;
            else if (returning) state = 3;

            bool active = state != 0;
            if (!active && !_wasWhiplashActive) return;
            bool edge = active != _wasWhiplashActive;
            _wasWhiplashActive = active;
            byte myId = _session.LocalPlayerId;
            Vector3 target = HookPointRef(hook);
            DeliveryChannel ch = edge ? DeliveryChannel.ReliableUnordered : DeliveryChannel.Unreliable;
            _session.Broadcast(PacketType.WhiplashState, ch, w =>
            {
                w.WriteByte(myId);
                w.WriteBool(active);
                w.WriteVector3(target);
                w.WriteByte(state);
            });
        }

        private void OnPlayerPoseReceived(byte fromPeer, NetReader r)
        {
            byte playerId = r.ReadByte();
            double serverTime = r.ReadDouble();
            string scene = r.ReadString();
            Vector3 pos = r.ReadVector3();
            Vector3 vel = r.ReadVector3();
            Quaternion bodyRot = r.ReadQuaternionCompact();
            float lookYaw = r.ReadFloat();
            float lookPitch = r.ReadFloat();
            Vector3 gravDir = r.ReadVector3();
            int hp = r.ReadShort();
            float antiHp = r.ReadFloat();
            byte flags = r.ReadByte();
            byte wSlot = r.ReadByte();
            byte wVar = r.ReadByte();
            byte extraFlags = r.Remaining > 0 ? r.ReadByte() : (byte)0;
            bool altWeapon = (extraFlags & 1) != 0;
            bool slam = (extraFlags & 2) != 0;
            bool spinning = (extraFlags & 4) != 0;

            // Host relays poses to all other clients
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.PlayerPose, DeliveryChannel.UnreliableSequenced, w =>
                {
                    w.WriteByte(playerId);
                    w.WriteDouble(serverTime);
                    w.WriteString(scene);
                    w.WriteVector3(pos);
                    w.WriteVector3(vel);
                    w.WriteQuaternionCompact(bodyRot);
                    w.WriteFloat(lookYaw);
                    w.WriteFloat(lookPitch);
                    w.WriteVector3(gravDir);
                    w.WriteShort((short)Mathf.Clamp(hp, -100, 1000));
                    w.WriteFloat(antiHp);
                    w.WriteByte(flags);
                    w.WriteByte(wSlot);
                    w.WriteByte(wVar);
                    w.WriteByte(extraFlags);
                }, fromPeer);
            }

            if (playerId == _session.LocalPlayerId)
                return;

            if (_session.Players.TryGetValue(playerId, out PlayerInfo info))
            {
                info.Position = pos;
                info.Hp = hp;
                info.Dead = (flags & PlayerFlags.Dead) != 0;
                info.SceneName = scene;
            }

            // Never instantiate heavy 3D V1 avatars while in Main Menu / Intro / Bootstrap, during async scene loads, or when peer is on another map!
            if (SessionManager.IsActiveSceneLoadingOrNonLevel())
                return;
            string curScene = SessionManager.GetSafeSceneName();
            if (!string.IsNullOrEmpty(scene) && scene != curScene)
            {
                OnPeerSceneChanged(playerId, scene);
                return;
            }

            RemotePlayerAvatar av = GetOrCreateAvatar(playerId);
            av.SceneName = scene;
            av.PushPose(new PlayerPoseSnapshot
            {
                ServerTime = serverTime,
                Position = pos,
                Velocity = vel,
                BodyRotation = bodyRot,
                LookYaw = lookYaw,
                LookPitch = lookPitch,
                GravityDir = gravDir,
                Hp = hp,
                AntiHp = antiHp,
                Flags = flags,
                WeaponSlot = wSlot,
                WeaponVar = wVar,
                AltWeapon = altWeapon,
                Slam = slam,
                Spinning = spinning
            });
        }

        private void OnPlayerAppearanceReceived(byte fromPeer, NetReader r)
        {
            byte playerId = r.ReadByte();
            string name = r.ReadString();
            Color32 col = r.ReadColor32();
            byte skinPreset = r.Remaining > 0 ? r.ReadByte() : (byte)0;
            Color32 bodyCol = r.Remaining >= 4 ? r.ReadColor32() : V1Skins.ColorPalette[0];
            if (!_session.Players.TryGetValue(playerId, out PlayerInfo info))
            {
                info = new PlayerInfo { Id = playerId };
                _session.Players[playerId] = info;
            }
            info.Name = name;
            info.WingColor = col;
            info.SkinPreset = skinPreset;
            info.BodyColor = bodyCol;

            if (Avatars.TryGetValue(playerId, out RemotePlayerAvatar av) && av != null)
            {
                av.ApplyAppearance(name, col, skinPreset, bodyCol);
            }
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.PlayerAppearance, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(playerId);
                    w.WriteString(name);
                    w.WriteNetColor32(col);
                    w.WriteByte(skinPreset);
                    w.WriteNetColor32(bodyCol);
                }, fromPeer);
                _session.BroadcastRoster();
            }
        }

        private void OnWhiplashStateReceived(byte fromPeer, NetReader r)
        {
            byte playerId = r.ReadByte();
            bool active = r.ReadBool();
            Vector3 target = r.ReadVector3();
            byte hookState = r.Remaining > 0 ? r.ReadByte() : (byte)(active ? 2 : 0);
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.WhiplashState, DeliveryChannel.Unreliable, w =>
                {
                    w.WriteByte(playerId);
                    w.WriteBool(active);
                    w.WriteVector3(target);
                    w.WriteByte(hookState);
                }, fromPeer);
            }
            if (playerId != _session.LocalPlayerId && Avatars.TryGetValue(playerId, out RemotePlayerAvatar av) && av != null)
            {
                av.SetWhiplash(active, target, hookState);
            }
        }

        public void TeleportLocalPlayer(Vector3 pos, string reason = null)
        {
            if (MonoSingleton<NewMovement>.Instance != null)
            {
                NewMovement nm = MonoSingleton<NewMovement>.Instance;
                nm.transform.position = pos;
                if (nm.rb != null) nm.rb.velocity = Vector3.zero;
                if (!string.IsNullOrEmpty(reason) && MonoSingleton<HudMessageReceiver>.Instance != null)
                {
                    MonoSingleton<HudMessageReceiver>.Instance.SendHudMessage(reason, "", "", 0, silent: true);
                }
            }
        }

        public void SendTeleportPlayer(byte targetId, Vector3 pos, string reason)
        {
            if (targetId == _session.LocalPlayerId)
            {
                TeleportLocalPlayer(pos, reason);
                return;
            }
            _session.Broadcast(PacketType.TeleportPlayer, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(targetId);
                w.WriteVector3(pos);
                w.WriteString(reason ?? "");
            });
        }

        private void OnTeleportPlayerReceived(byte fromPeer, NetReader r)
        {
            byte targetId = r.ReadByte();
            Vector3 pos = r.ReadVector3();
            string reason = r.ReadString();
            if (_session.IsHost && targetId != 0)
            {
                _session.SendPacket(targetId, PacketType.TeleportPlayer, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(targetId);
                    w.WriteVector3(pos);
                    w.WriteString(reason);
                });
                return;
            }
            if (targetId == _session.LocalPlayerId)
            {
                TeleportLocalPlayer(pos, reason);
            }
        }

        public void SendPvpHit(byte targetId, int rawBaseDamage, Vector3 force, Vector3? hitPoint = null)
        {
            if (!_session.IsConnected || !_session.FriendlyFire || targetId == _session.LocalPlayerId || rawBaseDamage <= 0)
                return;
            if (hitPoint.HasValue && Avatars.TryGetValue(targetId, out RemotePlayerAvatar hitAv) && hitAv != null)
            {
                SpawnLocalPvpHitBlood(hitPoint.Value);
            }
            Vector3 origin = Camera.main != null ? Camera.main.transform.position : (hitPoint ?? Vector3.zero);
            MpRuntime.Instance?.Pvp?.SendDirectPvpHit(targetId, rawBaseDamage, Combat.PvpSyncManager.KindBeam, origin, force);
        }

        private static void SpawnLocalPvpHitBlood(Vector3 pos)
        {
            try
            {
                BloodsplatterManager bsm = MonoSingleton<BloodsplatterManager>.Instance;
                if (bsm == null) return;
                GameObject gore = bsm.GetGore(GoreType.Small, false, false, false, null, false);
                if (gore == null) return;
                gore.transform.position = pos;
                Bloodsplatter sp = gore.GetComponent<Bloodsplatter>();
                if (sp != null) sp.GetReady();
            }
            catch { }
        }

        // Exact closest point between segment (a,b) and avatar vertical capsule [y-1.35 .. y+1.45], radius = 0.65 + extraRadius
        private static bool TestSegmentAgainstAvatarCapsule(RemotePlayerAvatar av, Vector3 a, Vector3 b, float extraRadius, out Vector3 hitPoint, out bool isHeadshot, out float tAlongSeg)
        {
            hitPoint = Vector3.zero;
            isHeadshot = false;
            tAlongSeg = 0f;
            if (av == null || !av.gameObject.activeInHierarchy || av.IsDead) return false;

            Vector3 avPos = av.transform.position;
            float minY = avPos.y - 1.35f;
            float maxY = avPos.y + 1.45f;
            Vector3 seg = b - a;
            float segLenSq = seg.sqrMagnitude;
            float bestDistSq = float.MaxValue;
            Vector3 bestPt = avPos;
            float bestT = 0f;

            // Evaluate closest point on segment (a,b) to 3 vertical anchor levels + analytical XZ projection
            float xzDenom = seg.x * seg.x + seg.z * seg.z;
            if (xzDenom > 1e-6f)
            {
                float tXz = Mathf.Clamp01(((avPos.x - a.x) * seg.x + (avPos.z - a.z) * seg.z) / xzDenom);
                Vector3 p = a + seg * tXz;
                float cy = Mathf.Clamp(p.y, minY, maxY);
                Vector3 capPt = new Vector3(avPos.x, cy, avPos.z);
                float dSq = (p - capPt).sqrMagnitude;
                if (dSq < bestDistSq) { bestDistSq = dSq; bestPt = p; bestT = tXz; }
            }
            if (segLenSq > 1e-6f)
            {
                for (int k = 0; k < 2; k++)
                {
                    Vector3 capEnd = new Vector3(avPos.x, k == 0 ? minY : maxY, avPos.z);
                    float t = Mathf.Clamp01(Vector3.Dot(capEnd - a, seg) / segLenSq);
                    Vector3 p = a + seg * t;
                    float cy = Mathf.Clamp(p.y, minY, maxY);
                    Vector3 capPt = new Vector3(avPos.x, cy, avPos.z);
                    float dSq = (p - capPt).sqrMagnitude;
                    if (dSq < bestDistSq) { bestDistSq = dSq; bestPt = p; bestT = t; }
                }
            }
            else
            {
                float cy = Mathf.Clamp(a.y, minY, maxY);
                Vector3 capPt = new Vector3(avPos.x, cy, avPos.z);
                bestDistSq = (a - capPt).sqrMagnitude;
                bestPt = a;
                bestT = 0f;
            }

            float rad = 0.65f + extraRadius;
            if (bestDistSq > rad * rad) return false;

            hitPoint = bestPt;
            isHeadshot = bestPt.y > avPos.y + 0.85f;
            tAlongSeg = bestT;
            return true;
        }

        public bool TrySweepProjectilePvp(Vector3 prevPos, Vector3 curPos, float radius, out RemotePlayerAvatar hitAv, out Vector3 hitPoint, out bool isHeadshot)
        {
            hitAv = null;
            hitPoint = Vector3.zero;
            isHeadshot = false;
            if (!_session.IsConnected || !_session.FriendlyFire || Avatars.Count == 0) return false;

            float bestT = float.MaxValue;
            LayerMask envMask = LayerMaskDefaults.Get(LMD.Environment);
            foreach (var kv in Avatars)
            {
                RemotePlayerAvatar av = kv.Value;
                if (!TestSegmentAgainstAvatarCapsule(av, prevPos, curPos, radius, out Vector3 pt, out bool head, out float t))
                    continue;
                if (t >= bestT) continue;
                Vector3 toPt = pt - prevPos;
                float dist = toPt.magnitude;
                if (dist > 0.45f && Physics.Raycast(prevPos, toPt / dist, dist - 0.25f, envMask, QueryTriggerInteraction.Ignore))
                    continue;
                bestT = t;
                hitAv = av;
                hitPoint = pt;
                isHeadshot = head;
            }
            return hitAv != null;
        }

        public bool TryFindJackhammerPvpTarget(Vector3 camPos, Vector3 dir, out RemotePlayerAvatar hitAv, out Vector3 hitPoint)
        {
            hitAv = null;
            hitPoint = Vector3.zero;
            if (!_session.IsConnected || !_session.FriendlyFire || Avatars.Count == 0) return false;
            if (dir.sqrMagnitude < 0.001f) return false;
            dir.Normalize();

            LayerMask envMask = LayerMaskDefaults.Get(LMD.Environment);
            float maxDist = 8.0f;
            if (Physics.Raycast(camPos, dir, out RaycastHit envHit, maxDist, envMask, QueryTriggerInteraction.Ignore))
                maxDist = envHit.distance;

            // Never steal a hit from a real living mob that is closer in front of the player
            float closestEnemyDist = maxDist;
            if (Physics.Raycast(camPos, dir, out RaycastHit mobHit, maxDist, LayerMaskDefaults.Get(LMD.Enemies), QueryTriggerInteraction.Collide))
            {
                EnemyIdentifier meid = mobHit.transform.GetComponentInParent<EnemyIdentifier>();
                if (meid != null && !meid.dead && !Combat.PvpSyncManager.IsPvpTarget(meid)) closestEnemyDist = mobHit.distance;
            }

            Vector3 endPt = camPos + dir * closestEnemyDist;
            float bestT = float.MaxValue;
            foreach (var kv in Avatars)
            {
                RemotePlayerAvatar av = kv.Value;
                if (!TestSegmentAgainstAvatarCapsule(av, camPos, endPt, 0.35f, out Vector3 pt, out _, out float t))
                    continue;
                if (t < bestT)
                {
                    bestT = t;
                    hitAv = av;
                    hitPoint = pt;
                }
            }
            if (hitAv != null) return true;

            // Fallback matching vanilla ShotgunHammer 2.5m-radius sphere/cone in front of camera
            Vector3 sphereCenter = camPos + dir * 2.5f;
            float bestDist = 3.2f;
            foreach (var kv in Avatars)
            {
                RemotePlayerAvatar av = kv.Value;
                if (av == null || !av.gameObject.activeInHierarchy || av.IsDead) continue;
                Vector3 avCenter = av.transform.position + Vector3.up * 0.25f;
                float d = Vector3.Distance(sphereCenter, avCenter);
                if (d > bestDist) continue;
                Vector3 toAv = avCenter - camPos;
                float camToAv = toAv.magnitude;
                if (camToAv > closestEnemyDist || (camToAv > 0.5f && Vector3.Dot(dir, toAv / camToAv) < 0.35f)) continue;
                if (camToAv > 0.45f && Physics.Raycast(camPos, toAv / camToAv, camToAv - 0.35f, envMask, QueryTriggerInteraction.Ignore))
                    continue;
                bestDist = d;
                hitAv = av;
                hitPoint = avCenter;
            }
            return hitAv != null;
        }

        public void CheckHitscanPvp(Vector3 a, Vector3 b, int baseDamage, float beamRadius = 0.25f, float knockback = 10f)
        {
            if (!_session.IsConnected || !_session.FriendlyFire || baseDamage <= 0 || Avatars.Count == 0)
                return;
            Vector3 seg = b - a;
            float segLenSq = seg.sqrMagnitude;
            if (segLenSq < 0.001f) return;
            Vector3 dir = seg / Mathf.Sqrt(segLenSq);
            LayerMask envMask = LayerMaskDefaults.Get(LMD.Environment);

            foreach (var kv in Avatars)
            {
                RemotePlayerAvatar av = kv.Value;
                if (!TestSegmentAgainstAvatarCapsule(av, a, b, beamRadius, out Vector3 hitPt, out bool isHead, out _))
                    continue;

                Vector3 toHit = hitPt - a;
                float distToHit = toHit.magnitude;
                if (distToHit > 0.5f && Physics.Raycast(a, toHit / distToHit, distToHit - 0.35f, envMask, QueryTriggerInteraction.Ignore))
                    continue;

                int dmg = isHead ? Mathf.RoundToInt(baseDamage * 1.5f) : baseDamage;
                SendPvpHit(av.PeerId, dmg, dir * knockback, hitPt);
            }
        }

        public void CheckExplosionPvp(Vector3 center, float radius, int baseDamage, float knockback = 18f)
        {
            if (!_session.IsConnected || !_session.FriendlyFire || baseDamage <= 0 || radius <= 0.1f || Avatars.Count == 0)
                return;
            LayerMask envMask = LayerMaskDefaults.Get(LMD.Environment);
            foreach (var kv in Avatars)
            {
                RemotePlayerAvatar av = kv.Value;
                if (av == null || !av.gameObject.activeInHierarchy || av.IsDead) continue;
                Vector3 avCenter = av.transform.position + Vector3.up * 0.25f;
                Vector3 diff = avCenter - center;
                float dist = diff.magnitude;
                if (dist > radius) continue;
                if (dist > 0.5f && Physics.Raycast(center, diff / dist, dist - 0.35f, envMask, QueryTriggerInteraction.Ignore))
                    continue;

                float falloff = Mathf.Clamp(1f - (dist / (radius * 1.25f)), 0.35f, 1f);
                int dmg = Mathf.Max(1, Mathf.RoundToInt(baseDamage * falloff));
                Vector3 pushDir = dist > 0.05f ? (diff / dist) : Vector3.up;
                SendPvpHit(av.PeerId, dmg, (pushDir + Vector3.up * 0.25f).normalized * (knockback * falloff), avCenter);
            }
        }

        public void CheckMeleePvp(Vector3 origin, Vector3 dir, float range, int baseDamage, float knockback = 14f)
        {
            if (!_session.IsConnected || !_session.FriendlyFire || baseDamage <= 0 || Avatars.Count == 0)
                return;
            if (dir.sqrMagnitude < 0.001f) return;
            dir.Normalize();
            LayerMask envMask = LayerMaskDefaults.Get(LMD.Environment);
            foreach (var kv in Avatars)
            {
                RemotePlayerAvatar av = kv.Value;
                if (av == null || !av.gameObject.activeInHierarchy || av.IsDead) continue;
                Vector3 avCenter = av.transform.position + Vector3.up * 0.25f;
                Vector3 toAv = avCenter - origin;
                float dist = toAv.magnitude;
                if (dist > range || dist < 0.01f) continue;
                if (Vector3.Dot(dir, toAv / dist) < 0.40f) continue;
                if (dist > 0.45f && Physics.Raycast(origin, toAv / dist, dist - 0.35f, envMask, QueryTriggerInteraction.Ignore))
                    continue;
                SendPvpHit(av.PeerId, baseDamage, dir * knockback, avCenter);
            }
        }

        internal bool ValidateTeammateWhiplashState(HookArm hook)
        {
            if (hook == null) return true;
            if (hook.state != HookState.Caught && hook.state != HookState.Pulling)
            {
                _lastHookedPvpEid = null;
                return true;
            }
            EnemyIdentifier caughtEid = HookCaughtEidRef(hook);
            if (caughtEid != null && Combat.PvpSyncManager.IsPvpTarget(caughtEid))
            {
                if (_lastHookedPvpEid != caughtEid)
                {
                    _lastHookedPvpEid = caughtEid;
                    TeammateWhiplashCatches++;
                }
                if (!_session.IsConnected || !_session.WhiplashTeammate || !caughtEid.gameObject.activeInHierarchy)
                {
                    hook.StopThrow(1f);
                    return false;
                }
                return true;
            }
            Transform ct = HookCaughtTransformRef(hook);
            if (ct == null) return true;
            if (!ct.TryGetComponent<RemotePlayerAvatar>(out RemotePlayerAvatar av)) return true;
            if (!_session.IsConnected || !_session.WhiplashTeammate || av.IsDead || !av.gameObject.activeInHierarchy)
            {
                hook.StopThrow(1f);
                return false;
            }
            return true;
        }

        internal bool TryCatchTeammateWithWhiplash(HookArm hook)
        {
            if (hook == null || !_session.IsConnected || !_session.WhiplashTeammate || Avatars.Count == 0)
                return false;
            if (hook.state != HookState.Throwing || HookReturningRef(hook))
                return false;

            Vector3 curPt = HookPointRef(hook);
            Vector3 throwDir = HookThrowDirRef(hook);
            Vector3 nextPt = throwDir.sqrMagnitude > 0.001f
                ? curPt + throwDir.normalized * (250f * Time.fixedDeltaTime + 0.5f)
                : curPt;
            Vector3 seg = nextPt - curPt;
            float segLenSq = seg.sqrMagnitude;
            LayerMask envMask = HookEnviroMaskRef(hook);

            RemotePlayerAvatar bestAv = null;
            float bestDistSq = float.MaxValue;
            Vector3 bestTargetPos = Vector3.zero;

            foreach (var kv in Avatars)
            {
                RemotePlayerAvatar av = kv.Value;
                if (av == null || !av.gameObject.activeInHierarchy || av.IsDead) continue;
                Vector3 avCenter = av.transform.position + Vector3.up * 0.35f;
                Vector3 closest = segLenSq > 0.0001f
                    ? curPt + seg * Mathf.Clamp01(Vector3.Dot(avCenter - curPt, seg) / segLenSq)
                    : curPt;
                float playerToAv = Vector3.Distance(hook.transform.position, avCenter);
                float catchRadius = Mathf.Clamp(playerToAv / 16f, 0.90f, 2.25f);
                float dSq = (closest - avCenter).sqrMagnitude;
                if (dSq > catchRadius * catchRadius) continue;

                Vector3 rayFrom = hook.hand != null ? hook.hand.position : hook.transform.position;
                Vector3 toAv = avCenter - rayFrom;
                float rayDist = toAv.magnitude;
                if (rayDist > 0.6f && Physics.Raycast(rayFrom, toAv / rayDist, rayDist - 0.45f, envMask, QueryTriggerInteraction.Ignore))
                    continue;

                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestAv = av;
                    bestTargetPos = avCenter;
                }
            }

            if (bestAv == null) return false;
            Collider avCol = bestAv.GetComponent<Collider>();
            if (avCol == null) return false;

            HookCaughtTransformRef(hook) = bestAv.transform;
            HookCaughtColliderRef(hook) = avCol;
            HookCaughtEidRef(hook) = null;
            HookCaughtHookRef(hook) = null;
            HookEnemyGroundCheckRef(hook) = null;
            HookEnemyRbRef(hook) = null;
            HookLightTargetRef(hook) = false;
            HookCaughtPointRef(hook) = new Vector3(0f, 0.35f, 0f);
            HookCaughtDirRef(hook) = Vector3.up;
            HookPointRef(hook) = bestTargetPos;
            hook.state = HookState.Caught;

            AudioSource aud = HookAudRef(hook);
            if (aud != null) aud.Stop();
            if (hook.hitSound != null) UnityEngine.Object.Instantiate(hook.hitSound);
            TeammateWhiplashCatches++;
            return true;
        }

        public RemotePlayerAvatar GetOrCreateAvatar(byte peerId)
        {
            if (Avatars.TryGetValue(peerId, out RemotePlayerAvatar existing) && existing != null)
                return existing;

            string name = $"Player{peerId}";
            Color32 col = SessionManager.PickDefaultColor(peerId);
            byte skin = 0;
            Color32 bodyCol = V1Skins.ColorPalette[0];
            if (_session.Players.TryGetValue(peerId, out PlayerInfo info))
            {
                name = info.Name;
                col = info.WingColor;
                skin = info.SkinPreset;
                bodyCol = info.BodyColor;
            }

            GameObject go = new GameObject($"UKMP_RemotePlayer_{peerId}");
            RemotePlayerAvatar av = go.AddComponent<RemotePlayerAvatar>();
            av.Initialize(peerId, name, col, skin, bodyCol);
            Avatars[peerId] = av;
            return av;
        }

        public Vector3 GetNearestAlivePlayerPosition(Vector3 from, out byte playerId, out Transform targetTransform, out EnemyTarget enemyTarget)
        {
            float bestDistSq = float.MaxValue;
            Vector3 bestPos = from;
            playerId = _session.LocalPlayerId;
            targetTransform = MonoSingleton<NewMovement>.Instance != null ? MonoSingleton<NewMovement>.Instance.transform : null;
            enemyTarget = null;

            if (MonoSingleton<NewMovement>.Instance != null && !MonoSingleton<NewMovement>.Instance.dead)
            {
                Vector3 lp = MonoSingleton<NewMovement>.Instance.transform.position;
                bestDistSq = (lp - from).sqrMagnitude;
                bestPos = lp;
                playerId = _session.LocalPlayerId;
                targetTransform = MonoSingleton<NewMovement>.Instance.transform;
                enemyTarget = EnemyTarget.TrackPlayer();
            }

            foreach (var kv in Avatars)
            {
                RemotePlayerAvatar av = kv.Value;
                if (av == null || !av.gameObject.activeInHierarchy || av.IsDead)
                    continue;
                float dSq = (av.transform.position - from).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestPos = av.transform.position;
                    playerId = av.PeerId;
                    targetTransform = av.transform;
                    enemyTarget = av.AsEnemyTarget;
                }
            }

            return bestPos;
        }

        public bool IsAnyPlayerNear(Vector3 pos, float radius)
        {
            float rSq = radius * radius;
            if (MonoSingleton<NewMovement>.Instance != null)
            {
                if ((MonoSingleton<NewMovement>.Instance.transform.position - pos).sqrMagnitude <= rSq)
                    return true;
            }
            foreach (var kv in Avatars)
            {
                if (kv.Value != null && kv.Value.gameObject.activeInHierarchy)
                {
                    if ((kv.Value.transform.position - pos).sqrMagnitude <= rSq)
                        return true;
                }
            }
            return false;
        }

        public bool AreAllPlayersDead()
        {
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsLevelFinishing)
                return false;
            if (!string.IsNullOrEmpty(SceneHelper.PendingScene))
                return false;
            StatsManager sm = MonoSingleton<StatsManager>.Instance;
            if (sm != null && sm.infoSent)
                return false;
            if (MonoSingleton<NewMovement>.Instance != null && (!MonoSingleton<NewMovement>.Instance.dead || MonoSingleton<NewMovement>.Instance.levelOver))
                return false;
            foreach (var kv in _session.Players)
            {
                if (kv.Key == _session.LocalPlayerId) continue;
                if (kv.Value.SceneName == SessionManager.GetSafeSceneName() && !kv.Value.Dead)
                    return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(HookArm), "FixedUpdate")]
    internal static class Patch_HookArm_FixedUpdate_TeammateGrapple
    {
        private static bool Prefix(HookArm __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return true;
            if (!MpRuntime.Instance.Players.ValidateTeammateWhiplashState(__instance)) return false;
            if (MpRuntime.Instance.Players.TryCatchTeammateWithWhiplash(__instance)) return false;
            return true;
        }
    }
}
