using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Players;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace UltrakillFullMP.Sync.Combat
{
    public enum WeaponFireKind : byte
    {
        Revolver = 1,
        RevolverAlt = 2,
        Shotgun = 3,
        ShotgunAlt = 4,
        Hammer = 5,
        Nailgun = 6,
        Sawblade = 7,
        Magnet = 8,
        Zapper = 9,
        Railcannon = 10,
        Rocket = 11,
        Cannonball = 12,
        Napalm = 13,
        Punch = 14,
        Grenade = 15
    }

    internal sealed class RemoteVisualProjectile : MonoBehaviour { }

    public sealed class WeaponSyncManager
    {
        private const byte ProjOpBeam = 0;
        private const byte ProjOpSpawn = 1;
        private const byte ProjOpMove = 2;
        private const byte ProjOpGone = 3;

        private const byte ProjFlagFrozen = 1 << 0;
        private const byte ProjFlagLevelledUp = 1 << 1;
        private const byte ProjFlagSawblade = 1 << 2;
        private const byte ProjFlagMagnet = 1 << 3;
        private const byte ProjFlagStuck = 1 << 4;
        private const byte ProjFlagHeated = 1 << 5;
        private const byte ProjFlagDrilling = 1 << 6;

        private static readonly AccessTools.FieldRef<Grenade, GameObject> F_GrenadeFreezeEffect =
            AccessTools.FieldRefAccess<Grenade, GameObject>("freezeEffect");
        private static readonly AccessTools.FieldRef<Grenade, GameObject> F_GrenadeLevelUpEffect =
            AccessTools.FieldRefAccess<Grenade, GameObject>("levelUpEffect");
        private static readonly AccessTools.FieldRef<Harpoon, Magnet> F_HarpoonMagnet =
            AccessTools.FieldRefAccess<Harpoon, Magnet>("magnet");
        private static readonly AccessTools.FieldRef<Harpoon, bool> F_HarpoonStopped =
            AccessTools.FieldRefAccess<Harpoon, bool>("stopped");
        private static readonly AccessTools.FieldRef<Harpoon, bool> F_HarpoonDrilling =
            AccessTools.FieldRefAccess<Harpoon, bool>("drilling");

        // Cached ShotgunHammer reflection for authentic PvP Jackhammer hits (tiers, hitstop, bounce-back, overheat, pump explosion)
        internal static readonly AccessTools.FieldRef<ShotgunHammer, int> F_ShTier =
            AccessTools.FieldRefAccess<ShotgunHammer, int>("tier");
        internal static readonly AccessTools.FieldRef<ShotgunHammer, float> F_ShStoredSpeed =
            AccessTools.FieldRefAccess<ShotgunHammer, float>("storedSpeed");
        internal static readonly AccessTools.FieldRef<ShotgunHammer, float> F_ShHammerCooldown =
            AccessTools.FieldRefAccess<ShotgunHammer, float>("hammerCooldown");
        internal static readonly AccessTools.FieldRef<ShotgunHammer, AudioSource> F_ShHitSound =
            AccessTools.FieldRefAccess<ShotgunHammer, AudioSource>("hitSound");
        internal static readonly AccessTools.FieldRef<ShotgunHammer, Coroutine> F_ShImpactRoutine =
            AccessTools.FieldRefAccess<ShotgunHammer, Coroutine>("impactRoutine");
        internal static readonly AccessTools.FieldRef<ShotgunHammer, Vector3> F_ShDirection =
            AccessTools.FieldRefAccess<ShotgunHammer, Vector3>("direction");
        internal static readonly AccessTools.FieldRef<ShotgunHammer, Vector3> F_ShHitPosition =
            AccessTools.FieldRefAccess<ShotgunHammer, Vector3>("hitPosition");
        internal static readonly AccessTools.FieldRef<ShotgunHammer, bool> F_ShForceWeakHit =
            AccessTools.FieldRefAccess<ShotgunHammer, bool>("forceWeakHit");
        internal static readonly AccessTools.FieldRef<ShotgunHammer, WeaponIdentifier> F_ShWid =
            AccessTools.FieldRefAccess<ShotgunHammer, WeaponIdentifier>("wid");
        internal static readonly AccessTools.FieldRef<ShotgunHammer, bool> F_ShCharging =
            AccessTools.FieldRefAccess<ShotgunHammer, bool>("charging");
        internal static readonly MethodInfo M_ShImpactEffects =
            AccessTools.Method(typeof(ShotgunHammer), "ImpactEffects");
        private float _nextSawMeleePvpAt;

        private sealed class TracerVisual
        {
            public LineRenderer Line;
            public float ExpireAt;
            public float Duration;
            public bool Active;
        }

        private sealed class TrackedLocalProjectile
        {
            public Component Comp;
            public Rigidbody Rb;
            public uint Id;
            public Vector3 LastPos;
            public Vector3 LastPvpPos;
            public float NextPvpHitAt;
            public byte LastFlags;
            public bool IsMagnetHarpoon;
            public bool NeedsMoveSync;
        }

        private sealed class RemoteFlyingVisual
        {
            public GameObject Go;
            public LineRenderer Streak;
            public bool IsPooledStreak;
            public string Name;
            public GameObject FreezeEffect;
            public GameObject LevelUpEffect;
            public Vector3 TargetPos;
            public Quaternion TargetRot = Quaternion.identity;
            public Vector3 Vel;
            public Vector3 ShownPos;
            public float SpawnedAt;
            public float LastUpdateAt;
            public byte Flags;
            public bool FaceVelocity;
            public bool HasSpinComponent;
        }

        private struct QueuedProjOp
        {
            public byte SubOp;
            public uint Id;
            public string Name;
            public bool BoolFlag;
            public Vector3 PosA;
            public Vector3 PosB;
            public Quaternion Rot;
            public byte Flags;
        }

        private sealed class StrippedTemplate
        {
            public GameObject Template;
            public string FreezeEffectPath;
            public string LevelUpEffectPath;
            public bool HasSpin;
        }

        private const int TracerPoolSize = 24;
        private const int StreakPoolSize = 64;
        private const int MaxRemoteFlying = 120;
        private static Material _sharedTracerMat;

        private readonly SessionManager _session;
        private readonly TracerVisual[] _tracerPool = new TracerVisual[TracerPoolSize];
        private readonly LineRenderer[] _streakPool = new LineRenderer[StreakPoolSize];
        private readonly Dictionary<int, TrackedLocalProjectile> _localTracked = new Dictionary<int, TrackedLocalProjectile>();
        private readonly Dictionary<long, RemoteFlyingVisual> _remoteFlying = new Dictionary<long, RemoteFlyingVisual>();
        private readonly Dictionary<string, GameObject> _prefabCache = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, StrippedTemplate> _strippedPrefabs = new Dictionary<string, StrippedTemplate>(StringComparer.Ordinal);
        private static readonly HashSet<string> AsyncLoadingGuids = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> AsyncLoadedGuids = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<int> _tmpDeadLocal = new List<int>(32);
        private readonly List<long> _tmpDeadRemote = new List<long>(32);
        private readonly List<QueuedProjOp> _pendingRelOps = new List<QueuedProjOp>(32);
        private readonly List<QueuedProjOp> _pendingUnrelOps = new List<QueuedProjOp>(32);
        private readonly List<long> _tmpParryTaken = new List<long>(16);
        private GameObject _makeOffHolder;
        private int _lastLiveWeaponCount = -1;
        private bool _asyncPreloadKickedThisScene;
        private bool _beamAssetsScannedThisScene;
        private float _fastProjWindowStart = -10f;
        private int _fastProjWindowCount;
        private uint _nextLocalProjId = 1u;
        private float _nextMoveSyncAt;
        private int _nextPoolIdx;
        private int _nextStreakIdx;
        private float _lastRapidFireSentAt = -10f;
        private int _remoteFireCount;
        private int _localFireSent;

        public int RemoteFireCount => _remoteFireCount;
        public int LocalFireSent => _localFireSent;
        public int RealProjectilesRendered { get; private set; }
        public int LegacyTracersRendered { get; private set; }
        public int LocalBeamsBroadcast { get; private set; }
        public int FrozenRocketFxActivated { get; private set; }
        public int RemoteMagnetsRendered { get; private set; }
        public int RemoteSawbladesRendered { get; private set; }

        public static bool UseLegacyProjectiles => Plugin.ModCfg != null && Plugin.ModCfg.LegacyProjectiles != null && Plugin.ModCfg.LegacyProjectiles.Value;

        public WeaponSyncManager(SessionManager session)
        {
            _session = session;
            _session.RegisterHandler(PacketType.WeaponFire, OnWeaponFireReceived);
            _session.RegisterHandler(PacketType.WeaponProjectileEvent, OnWeaponProjectileEventReceived);
            _session.RegisterHandler(PacketType.WeaponProjectileBatch, OnWeaponProjectileBatchReceived);
        }

        public static bool IsRemoteVisual(Component c)
        {
            if (c == null) return false;
            return c.GetComponentInParent<RemoteVisualProjectile>() != null;
        }

        private static string CleanPrefabName(GameObject go)
        {
            if (go == null) return "";
            string n = go.name;
            while (n.EndsWith("(Clone)", StringComparison.Ordinal))
            {
                n = n.Substring(0, n.Length - 7).TrimEnd();
            }
            return n;
        }

        private static Material GetSharedTracerMaterial()
        {
            if (_sharedTracerMat != null) return _sharedTracerMat;
            Shader sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            _sharedTracerMat = new Material(sh)
            {
                name = "UKMP_SharedWeaponTracer",
                hideFlags = HideFlags.HideAndDontSave
            };
            return _sharedTracerMat;
        }

        private void EnsureMakeOffHolder()
        {
            if (_makeOffHolder != null) return;
            _makeOffHolder = new GameObject("UKMP_RemoteProjMakeOff");
            _makeOffHolder.SetActive(false);
        }

        private void ReleaseRemoteVisual(RemoteFlyingVisual rv)
        {
            if (rv == null) return;
            if (rv.IsPooledStreak)
            {
                if (rv.Streak != null) rv.Streak.enabled = false;
            }
            else if (rv.Go != null)
            {
                UnityEngine.Object.Destroy(rv.Go);
            }
        }

        public void OnSceneLoaded()
        {
            for (int i = 0; i < _tracerPool.Length; i++)
            {
                if (_tracerPool[i]?.Line != null)
                    UnityEngine.Object.Destroy(_tracerPool[i].Line.gameObject);
                _tracerPool[i] = null;
            }
            for (int i = 0; i < _streakPool.Length; i++)
            {
                if (_streakPool[i] != null)
                    UnityEngine.Object.Destroy(_streakPool[i].gameObject);
                _streakPool[i] = null;
            }
            foreach (var kv in _remoteFlying)
            {
                if (kv.Value != null && !kv.Value.IsPooledStreak && kv.Value.Go != null)
                    UnityEngine.Object.Destroy(kv.Value.Go);
            }
            _remoteFlying.Clear();
            _localTracked.Clear();
            _strippedPrefabs.Clear();
            _pendingRelOps.Clear();
            _pendingUnrelOps.Clear();
            if (_makeOffHolder != null)
            {
                UnityEngine.Object.Destroy(_makeOffHolder);
                _makeOffHolder = null;
            }
            _nextPoolIdx = 0;
            _nextStreakIdx = 0;
            _lastRapidFireSentAt = -10f;
            _fastProjWindowStart = -10f;
            _fastProjWindowCount = 0;
            _remoteFireCount = 0;
            _localFireSent = 0;
            RealProjectilesRendered = 0;
            LegacyTracersRendered = 0;
            LocalBeamsBroadcast = 0;
            FrozenRocketFxActivated = 0;
            RemoteMagnetsRendered = 0;
            RemoteSawbladesRendered = 0;
            _lastLiveWeaponCount = -1;
            _asyncPreloadKickedThisScene = false;
            _beamAssetsScannedThisScene = false;
            if (_session.IsConnected)
            {
                PreloadGunSetterPrefabsAsync();
            }
        }

        public void ResetVisualCounters()
        {
            RealProjectilesRendered = 0;
            LegacyTracersRendered = 0;
            LocalBeamsBroadcast = 0;
            FrozenRocketFxActivated = 0;
            RemoteMagnetsRendered = 0;
            RemoteSawbladesRendered = 0;
        }

        private static byte ReadProjectileStateFlags(Component comp, bool isMagnetHarpoon)
        {
            byte flags = 0;
            if (comp is Grenade g)
            {
                if (g.rocket && g.frozen) flags |= ProjFlagFrozen | ProjFlagStuck;
                if (g.rocket && g.levelledUp) flags |= ProjFlagLevelledUp;
            }
            else if (comp is Nail n)
            {
                if (n.sawblade || n.chainsaw) flags |= ProjFlagSawblade;
                if (n.heated) flags |= ProjFlagHeated;
            }
            else if (comp is Harpoon h)
            {
                if (isMagnetHarpoon) flags |= ProjFlagMagnet;
                if (F_HarpoonStopped(h)) flags |= ProjFlagStuck;
                if (F_HarpoonDrilling(h)) flags |= ProjFlagDrilling;
            }
            else if (comp is Magnet)
            {
                flags |= ProjFlagMagnet | ProjFlagStuck;
            }
            return flags;
        }

        public void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (!_asyncPreloadKickedThisScene && _session.IsConnected && MonoSingleton<GunSetter>.Instance != null)
            {
                PreloadGunSetterPrefabsAsync();
            }

            // Fade legacy / fallback tracer pool
            for (int i = 0; i < _tracerPool.Length; i++)
            {
                TracerVisual tv = _tracerPool[i];
                if (tv == null || !tv.Active) continue;
                if (tv.Line == null)
                {
                    tv.Active = false;
                    continue;
                }
                if (now >= tv.ExpireAt)
                {
                    tv.Active = false;
                    tv.Line.enabled = false;
                }
                else
                {
                    float alpha = Mathf.Clamp01((tv.ExpireAt - now) / Mathf.Max(0.05f, tv.Duration));
                    Color sc = tv.Line.startColor;
                    sc.a = alpha;
                    tv.Line.startColor = sc;
                    tv.Line.endColor = sc;
                }
            }

            // Track local flying projectiles at 10Hz MoveEvery + immediate flag changes (freeze/levelup/stick),
            // batching all ops into ONE packet per frame instead of 10-30 separate UDP datagrams!
            if (_localTracked.Count > 0)
            {
                bool sendMoves = _session.IsConnected && now >= _nextMoveSyncAt;
                if (sendMoves) _nextMoveSyncAt = now + 0.10f;

                _tmpDeadLocal.Clear();
                foreach (var kv in _localTracked)
                {
                    TrackedLocalProjectile t = kv.Value;
                    if (t.Comp == null || !t.Comp.gameObject.activeInHierarchy || !_session.IsConnected)
                    {
                        _tmpDeadLocal.Add(kv.Key);
                        if (_session.IsConnected && t.NeedsMoveSync)
                        {
                            _pendingRelOps.Add(new QueuedProjOp { SubOp = ProjOpGone, Id = t.Id });
                        }
                    }
                    else if (t.NeedsMoveSync)
                    {
                        byte flags = ReadProjectileStateFlags(t.Comp, t.IsMagnetHarpoon);
                        bool flagsChanged = flags != t.LastFlags;
                        if (sendMoves || flagsChanged)
                        {
                            Vector3 pos = t.Comp.transform.position;
                            Quaternion rot = t.Comp.transform.rotation;
                            Vector3 vel;
                            if ((flags & (ProjFlagFrozen | ProjFlagStuck)) != 0)
                            {
                                vel = Vector3.zero;
                            }
                            else
                            {
                                vel = (t.Rb != null && !t.Rb.isKinematic) ? t.Rb.velocity : (pos - t.LastPos) / 0.10f;
                            }
                            t.LastPos = pos;
                            t.LastFlags = flags;
                            var op = new QueuedProjOp
                            {
                                SubOp = ProjOpMove,
                                Id = t.Id,
                                PosA = pos,
                                Rot = rot,
                                PosB = vel,
                                Flags = flags
                            };
                            if (flagsChanged) _pendingRelOps.Add(op);
                            else _pendingUnrelOps.Add(op);
                        }
                    }
                }
                for (int i = 0; i < _tmpDeadLocal.Count; i++)
                {
                    _localTracked.Remove(_tmpDeadLocal[i]);
                }
            }

            // Flush batched projectile ops once per frame
            if (_pendingRelOps.Count > 0)
            {
                FlushProjectileBatch(_pendingRelOps, DeliveryChannel.ReliableUnordered);
                _pendingRelOps.Clear();
            }
            if (_pendingUnrelOps.Count > 0)
            {
                FlushProjectileBatch(_pendingUnrelOps, DeliveryChannel.Unreliable);
                _pendingUnrelOps.Clear();
            }

            // Animate remote authentic flying projectiles (with wall raycast clamping)
            if (_remoteFlying.Count > 0)
            {
                float dt = Mathf.Clamp(Time.deltaTime, 0f, 0.05f);
                LayerMask envMask = LayerMaskDefaults.Get(LMD.Environment);
                _tmpDeadRemote.Clear();
                foreach (var kv in _remoteFlying)
                {
                    RemoteFlyingVisual rv = kv.Value;
                    float maxLife = rv != null && rv.Streak != null ? 0.9f : 35f;
                    float maxIdle = rv != null && rv.Streak != null ? 0.9f : 10f;
                    if (rv == null || rv.Go == null || now - rv.SpawnedAt > maxLife || now - rv.LastUpdateAt > maxIdle)
                    {
                        _tmpDeadRemote.Add(kv.Key);
                        continue;
                    }
                    bool stationary = (rv.Flags & (ProjFlagFrozen | ProjFlagStuck)) != 0;
                    if (!stationary)
                    {
                        rv.TargetPos += rv.Vel * dt;
                    }
                    Vector3 prevShown = rv.ShownPos;
                    rv.ShownPos = (rv.TargetPos - rv.ShownPos).sqrMagnitude < 900f
                        ? Vector3.Lerp(rv.ShownPos, rv.TargetPos, 1f - Mathf.Exp(-24f * Mathf.Max(dt, 0.008f)))
                        : rv.TargetPos;
                    if (!stationary)
                    {
                        Vector3 step = rv.ShownPos - prevShown;
                        float stepSq = step.sqrMagnitude;
                        if (stepSq > 0.0004f && stepSq < 2500f)
                        {
                            float stepLen = Mathf.Sqrt(stepSq);
                            if (Physics.Raycast(prevShown, step / stepLen, out RaycastHit wallHit, stepLen, envMask, QueryTriggerInteraction.Ignore))
                            {
                                rv.ShownPos = wallHit.point;
                                if (rv.Streak != null)
                                {
                                    _tmpDeadRemote.Add(kv.Key);
                                    continue;
                                }
                            }
                        }
                    }
                    if (rv.Streak != null)
                    {
                        Vector3 dir = rv.Vel.sqrMagnitude > 0.01f ? rv.Vel.normalized : Vector3.forward;
                        float tailLen = Mathf.Clamp(rv.Vel.magnitude * 0.03f, 0.35f, 2.2f);
                        rv.Streak.SetPosition(0, rv.ShownPos - dir * tailLen);
                        rv.Streak.SetPosition(1, rv.ShownPos);
                    }
                    else
                    {
                        rv.Go.transform.position = rv.ShownPos;
                        if ((rv.Flags & ProjFlagDrilling) != 0)
                        {
                            rv.Go.transform.Rotate(Vector3.forward, 14400f * dt, Space.Self);
                        }
                        else if (stationary || (rv.Flags & (ProjFlagMagnet | ProjFlagSawblade)) != 0)
                        {
                            rv.Go.transform.rotation = Quaternion.Slerp(rv.Go.transform.rotation, rv.TargetRot, 1f - Mathf.Exp(-22f * Mathf.Max(dt, 0.008f)));
                        }
                        else if (rv.FaceVelocity && rv.Vel.sqrMagnitude > 1f)
                        {
                            rv.Go.transform.rotation = Quaternion.LookRotation(rv.Vel);
                        }
                        else if (!rv.FaceVelocity)
                        {
                            rv.Go.transform.Rotate(Vector3.up, 1440f * dt, Space.Self);
                        }
                    }
                }
                for (int i = 0; i < _tmpDeadRemote.Count; i++)
                {
                    long key = _tmpDeadRemote[i];
                    if (_remoteFlying.TryGetValue(key, out RemoteFlyingVisual rv))
                    {
                        ReleaseRemoteVisual(rv);
                    }
                    _remoteFlying.Remove(key);
                }
            }
        }

        private void FlushProjectileBatch(List<QueuedProjOp> ops, DeliveryChannel channel)
        {
            if (!_session.IsConnected || ops.Count == 0) return;
            byte myId = _session.LocalPlayerId;
            // Pack <= 16 ops per datagram to stay well under MaxPayloadPerDatagram (1140 bytes) without fragmentation
            const int MaxOpsPerPacket = 16;
            for (int start = 0; start < ops.Count; start += MaxOpsPerPacket)
            {
                int count = Mathf.Min(MaxOpsPerPacket, ops.Count - start);
                int sIdx = start;
                _session.Broadcast(PacketType.WeaponProjectileBatch, channel, w =>
                {
                    w.WriteByte(myId);
                    w.WriteByte((byte)count);
                    for (int i = 0; i < count; i++)
                    {
                        WriteProjOp(w, ops[sIdx + i]);
                    }
                });
            }
        }

        private static void WriteProjOp(NetWriter w, in QueuedProjOp op)
        {
            w.WriteByte(op.SubOp);
            switch (op.SubOp)
            {
                case ProjOpBeam:
                    w.WriteString(op.Name ?? "");
                    w.WriteBool(op.BoolFlag);
                    w.WriteVector3(op.PosA);
                    w.WriteVector3(op.PosB);
                    break;
                case ProjOpSpawn:
                    w.WriteUInt(op.Id);
                    w.WriteString(op.Name ?? "");
                    w.WriteVector3(op.PosA);
                    w.WriteQuaternionCompact(op.Rot);
                    w.WriteVector3(op.PosB);
                    w.WriteByte(op.Flags);
                    break;
                case ProjOpMove:
                    w.WriteUInt(op.Id);
                    w.WriteVector3(op.PosA);
                    w.WriteQuaternionCompact(op.Rot);
                    w.WriteVector3(op.PosB);
                    w.WriteByte(op.Flags);
                    break;
                case ProjOpGone:
                    w.WriteUInt(op.Id);
                    break;
            }
        }

        public void TakeNearRemoteProjectiles(Vector3 eye, Vector3 forward, float reach, List<(byte Owner, uint Id, string Name)> outList)
        {
            if (_remoteFlying.Count == 0) return;
            _tmpParryTaken.Clear();
            foreach (var kv in _remoteFlying)
            {
                RemoteFlyingVisual rv = kv.Value;
                if (rv == null || rv.Go == null || string.IsNullOrEmpty(rv.Name)) continue;
                if (rv.Name.IndexOf("Coin", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                Vector3 to = rv.ShownPos - eye;
                float d = to.magnitude;
                if (d < reach && (d < 1.5f || Vector3.Dot(forward, to / d) > 0.45f))
                {
                    _tmpParryTaken.Add(kv.Key);
                }
            }
            for (int i = 0; i < _tmpParryTaken.Count; i++)
            {
                long k = _tmpParryTaken[i];
                if (_remoteFlying.TryGetValue(k, out RemoteFlyingVisual rv))
                {
                    outList.Add(((byte)(k >> 32), (uint)(k & 0xFFFFFFFFu), rv.Name ?? ""));
                    ReleaseRemoteVisual(rv);
                    _remoteFlying.Remove(k);
                }
            }
        }

        public bool CancelLocalProjectile(uint id)
        {
            foreach (var kv in _localTracked)
            {
                if (kv.Value.Id == id && kv.Value.Comp != null)
                {
                    UnityEngine.Object.Destroy(kv.Value.Comp.gameObject);
                    return true;
                }
            }
            return false;
        }

        public void SendLocalFire(WeaponFireKind kind, byte variation = 0)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote) return;
            if (kind == WeaponFireKind.Nailgun || kind == WeaponFireKind.Sawblade || kind == WeaponFireKind.Napalm)
            {
                float now = Time.realtimeSinceStartup;
                if (now - _lastRapidFireSentAt < (1f / 15f)) return;
                _lastRapidFireSentAt = now;
            }
            Camera cam = Camera.main;
            Vector3 origin = cam != null ? cam.transform.position + cam.transform.forward * 0.4f : Vector3.zero;
            Vector3 dir = cam != null ? cam.transform.forward : Vector3.forward;
            if (MonoSingleton<NewMovement>.Instance != null && origin == Vector3.zero)
            {
                origin = MonoSingleton<NewMovement>.Instance.transform.position + Vector3.up * 1.2f;
            }
            Vector3 hitPoint = origin + dir * 80f;
            if (Physics.Raycast(origin, dir, out RaycastHit hit, 120f, LayerMaskDefaults.Get(LMD.EnvironmentAndBigEnemies)))
            {
                hitPoint = hit.point;
            }

            _localFireSent++;
            byte myId = _session.LocalPlayerId;
            _session.Broadcast(PacketType.WeaponFire, DeliveryChannel.Unreliable, w =>
            {
                w.WriteByte(myId);
                w.WriteByte((byte)kind);
                w.WriteByte(variation);
                w.WriteVector3(origin);
                w.WriteVector3(dir);
                w.WriteVector3(hitPoint);
            });
        }

        public void BroadcastLocalBeam(RevolverBeam beam)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || beam == null || IsRemoteVisual(beam)) return;
            if (beam.beamType == BeamType.Enemy || beam.fake || beam.sourceWeapon == null) return;
            LineRenderer lr = beam.GetComponent<LineRenderer>();
            if (lr == null || lr.positionCount < 2) return;

            Vector3 a = lr.GetPosition(0);
            Vector3 b = lr.GetPosition(lr.positionCount - 1);
            if (!lr.useWorldSpace)
            {
                a = lr.transform.TransformPoint(a);
                b = lr.transform.TransformPoint(b);
            }
            if ((b - a).sqrMagnitude < 0.01f) return;

            string prefabName = CleanPrefabName(beam.gameObject);
            bool isRail = beam.beamType == BeamType.Railgun;
            LocalBeamsBroadcast++;
            _pendingRelOps.Add(new QueuedProjOp
            {
                SubOp = ProjOpBeam,
                Name = prefabName,
                BoolFlag = isRail,
                PosA = a,
                PosB = b
            });
        }

        public void TrackLocalProjectile(Component comp)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || comp == null || IsRemoteVisual(comp)) return;
            int instId = comp.GetInstanceID();
            if (_localTracked.ContainsKey(instId)) return;

            uint id = _nextLocalProjId++;
            if (_nextLocalProjId == 0u) _nextLocalProjId = 1u;
            Vector3 pos = comp.transform.position;
            Quaternion rot = comp.transform.rotation;
            Rigidbody rb = comp.GetComponent<Rigidbody>();
            Vector3 vel;
            if (rb != null && !rb.isKinematic && rb.velocity.sqrMagnitude > 1f)
                vel = rb.velocity;
            else if (comp is Projectile p)
                vel = comp.transform.forward * Mathf.Max(p.speed, 50f);
            else
                vel = comp.transform.forward * 50f;

            string prefabName = CleanPrefabName(comp.gameObject);
            bool isMagnetHarpoon = comp is Harpoon hh && (F_HarpoonMagnet(hh) != null || hh.GetComponentInChildren<Magnet>(true) != null);
            byte flags = ReadProjectileStateFlags(comp, isMagnetHarpoon);
            if ((flags & (ProjFlagFrozen | ProjFlagStuck)) != 0) vel = Vector3.zero;

            // Fast straight-line pellets and regular nails only need initial spawn velocity;
            // rockets, grenades, sawblades, magnets, harpoons, chainsaws, and cannonballs get live 10Hz tracking!
            bool needsMoveSync = comp is Grenade || comp is Harpoon || comp is Magnet || comp is Cannonball || comp is Chainsaw ||
                                 (flags & (ProjFlagSawblade | ProjFlagMagnet | ProjFlagFrozen)) != 0;
            if (needsMoveSync)
            {
                _localTracked[instId] = new TrackedLocalProjectile
                {
                    Comp = comp,
                    Rb = rb,
                    Id = id,
                    LastPos = pos,
                    LastPvpPos = pos,
                    NextPvpHitAt = 0f,
                    LastFlags = flags,
                    IsMagnetHarpoon = isMagnetHarpoon,
                    NeedsMoveSync = true
                };
            }
            else
            {
                // Cap fast straight-line shotgun pellet / nail streak spawn bursts (6 per 80ms) to cut UDP & draw overhead
                float now = Time.realtimeSinceStartup;
                if (now - _fastProjWindowStart >= 0.08f)
                {
                    _fastProjWindowStart = now;
                    _fastProjWindowCount = 0;
                }
                if (_fastProjWindowCount >= 6) return;
                _fastProjWindowCount++;
            }

            var op = new QueuedProjOp
            {
                SubOp = ProjOpSpawn,
                Id = id,
                Name = prefabName,
                PosA = pos,
                Rot = rot,
                PosB = vel,
                Flags = flags
            };
            if ((flags & (ProjFlagMagnet | ProjFlagSawblade | ProjFlagFrozen)) != 0) _pendingRelOps.Add(op);
            else _pendingUnrelOps.Add(op);
        }

        private void OnWeaponFireReceived(byte fromPeer, NetReader r)
        {
            byte playerId = r.ReadByte();
            WeaponFireKind kind = (WeaponFireKind)r.ReadByte();
            byte variation = r.ReadByte();
            Vector3 origin = r.ReadVector3();
            Vector3 dir = r.ReadVector3();
            Vector3 hitPoint = r.ReadVector3();

            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.WeaponFire, DeliveryChannel.Unreliable, w =>
                {
                    w.WriteByte(playerId);
                    w.WriteByte((byte)kind);
                    w.WriteByte(variation);
                    w.WriteVector3(origin);
                    w.WriteVector3(dir);
                    w.WriteVector3(hitPoint);
                }, fromPeer);
            }

            if (playerId == _session.LocalPlayerId) return;
            _remoteFireCount++;
            if (MpRuntime.Instance != null && MpRuntime.Instance.Players.Avatars.TryGetValue(playerId, out RemotePlayerAvatar av) && av != null)
            {
                av.TriggerRemoteShotFallback();
            }
            if (UseLegacyProjectiles || kind == WeaponFireKind.Punch || kind == WeaponFireKind.Hammer)
            {
                SpawnRemoteFireVisual(kind, variation, origin, hitPoint);
            }
        }

        private void OnWeaponProjectileBatchReceived(byte fromPeer, NetReader r)
        {
            byte playerId = r.ReadByte();
            int count = r.ReadByte();
            List<QueuedProjOp> relayOps = _session.IsHost ? new List<QueuedProjOp>(count) : null;
            bool anyReliable = false;

            for (int i = 0; i < count && r.Remaining > 0; i++)
            {
                byte subOp = r.ReadByte();
                if (subOp == ProjOpBeam)
                {
                    string name = r.ReadString();
                    bool isRail = r.ReadBool();
                    Vector3 a = r.ReadVector3();
                    Vector3 b = r.ReadVector3();
                    anyReliable = true;
                    relayOps?.Add(new QueuedProjOp { SubOp = subOp, Name = name, BoolFlag = isRail, PosA = a, PosB = b });
                    if (playerId != _session.LocalPlayerId)
                    {
                        TriggerRemoteAvatarShot(playerId);
                        if (UseLegacyProjectiles) SpawnRemoteFireVisual(isRail ? WeaponFireKind.Railcannon : WeaponFireKind.Revolver, 0, a, b);
                        else ShowRealBeam(name, isRail, a, b);
                    }
                }
                else if (subOp == ProjOpSpawn)
                {
                    uint id = r.ReadUInt();
                    string name = r.ReadString();
                    Vector3 pos = r.ReadVector3();
                    Quaternion rot = r.ReadQuaternionCompact();
                    Vector3 vel = r.ReadVector3();
                    byte flags = r.ReadByte();
                    if ((flags & (ProjFlagMagnet | ProjFlagSawblade | ProjFlagFrozen)) != 0) anyReliable = true;
                    relayOps?.Add(new QueuedProjOp { SubOp = subOp, Id = id, Name = name, PosA = pos, Rot = rot, PosB = vel, Flags = flags });
                    if (playerId != _session.LocalPlayerId && !UseLegacyProjectiles)
                    {
                        if (name == null || name.IndexOf("Coin", StringComparison.OrdinalIgnoreCase) < 0)
                            TriggerRemoteAvatarShot(playerId);
                        SpawnRemoteFlyingVisual(((long)playerId << 32) | id, name, pos, rot, vel, flags);
                    }
                }
                else if (subOp == ProjOpMove)
                {
                    uint id = r.ReadUInt();
                    Vector3 pos = r.ReadVector3();
                    Quaternion rot = r.ReadQuaternionCompact();
                    Vector3 vel = r.ReadVector3();
                    byte flags = r.ReadByte();
                    relayOps?.Add(new QueuedProjOp { SubOp = subOp, Id = id, PosA = pos, Rot = rot, PosB = vel, Flags = flags });
                    if (playerId != _session.LocalPlayerId)
                    {
                        long key = ((long)playerId << 32) | id;
                        if (_remoteFlying.TryGetValue(key, out RemoteFlyingVisual rv))
                        {
                            rv.TargetPos = pos;
                            rv.TargetRot = rot;
                            rv.Vel = vel;
                            rv.LastUpdateAt = Time.realtimeSinceStartup;
                            ApplyRemoteProjectileFlags(rv, flags);
                        }
                    }
                }
                else if (subOp == ProjOpGone)
                {
                    uint id = r.ReadUInt();
                    anyReliable = true;
                    relayOps?.Add(new QueuedProjOp { SubOp = subOp, Id = id });
                    if (playerId != _session.LocalPlayerId)
                    {
                        long key = ((long)playerId << 32) | id;
                        if (_remoteFlying.TryGetValue(key, out RemoteFlyingVisual rv))
                        {
                            ReleaseRemoteVisual(rv);
                            _remoteFlying.Remove(key);
                        }
                    }
                }
            }

            if (_session.IsHost && relayOps != null && relayOps.Count > 0)
            {
                DeliveryChannel ch = anyReliable ? DeliveryChannel.ReliableUnordered : DeliveryChannel.Unreliable;
                _session.SendToAllClients(PacketType.WeaponProjectileBatch, ch, w =>
                {
                    w.WriteByte(playerId);
                    w.WriteByte((byte)relayOps.Count);
                    for (int i = 0; i < relayOps.Count; i++) WriteProjOp(w, relayOps[i]);
                }, fromPeer);
            }
        }

        private static void TriggerRemoteAvatarShot(byte playerId)
        {
            if (MpRuntime.Instance?.Players != null &&
                MpRuntime.Instance.Players.Avatars.TryGetValue(playerId, out RemotePlayerAvatar av) &&
                av != null)
            {
                av.TriggerRemoteShotFallback();
            }
        }

        private void OnWeaponProjectileEventReceived(byte fromPeer, NetReader r)
        {
            byte playerId = r.ReadByte();
            byte subOp = r.ReadByte();

            if (subOp == ProjOpBeam)
            {
                string name = r.ReadString();
                bool isRail = r.ReadBool();
                Vector3 a = r.ReadVector3();
                Vector3 b = r.ReadVector3();
                if (_session.IsHost)
                {
                    _session.SendToAllClients(PacketType.WeaponProjectileEvent, DeliveryChannel.ReliableUnordered, w =>
                    {
                        w.WriteByte(playerId);
                        w.WriteByte(subOp);
                        w.WriteString(name);
                        w.WriteBool(isRail);
                        w.WriteVector3(a);
                        w.WriteVector3(b);
                    }, fromPeer);
                }
                if (playerId == _session.LocalPlayerId) return;
                if (UseLegacyProjectiles)
                {
                    SpawnRemoteFireVisual(isRail ? WeaponFireKind.Railcannon : WeaponFireKind.Revolver, 0, a, b);
                    return;
                }
                ShowRealBeam(name, isRail, a, b);
            }
            else if (subOp == ProjOpSpawn)
            {
                uint id = r.ReadUInt();
                string name = r.ReadString();
                Vector3 pos = r.ReadVector3();
                Quaternion rot = r.ReadQuaternionCompact();
                Vector3 vel = r.ReadVector3();
                byte flags = r.Remaining >= 1 ? r.ReadByte() : (byte)0;
                if (_session.IsHost)
                {
                    DeliveryChannel relayCh = (flags & (ProjFlagMagnet | ProjFlagSawblade | ProjFlagFrozen)) != 0
                        ? DeliveryChannel.ReliableUnordered
                        : DeliveryChannel.Unreliable;
                    _session.SendToAllClients(PacketType.WeaponProjectileEvent, relayCh, w =>
                    {
                        w.WriteByte(playerId);
                        w.WriteByte(subOp);
                        w.WriteUInt(id);
                        w.WriteString(name);
                        w.WriteVector3(pos);
                        w.WriteQuaternionCompact(rot);
                        w.WriteVector3(vel);
                        w.WriteByte(flags);
                    }, fromPeer);
                }
                if (playerId == _session.LocalPlayerId) return;
                if (UseLegacyProjectiles) return;
                SpawnRemoteFlyingVisual(((long)playerId << 32) | id, name, pos, rot, vel, flags);
            }
            else if (subOp == ProjOpMove)
            {
                uint id = r.ReadUInt();
                Vector3 pos = r.ReadVector3();
                Quaternion rot = r.ReadQuaternionCompact();
                Vector3 vel = r.ReadVector3();
                byte flags = r.Remaining >= 1 ? r.ReadByte() : (byte)0;
                if (_session.IsHost)
                {
                    _session.SendToAllClients(PacketType.WeaponProjectileEvent, DeliveryChannel.Unreliable, w =>
                    {
                        w.WriteByte(playerId);
                        w.WriteByte(subOp);
                        w.WriteUInt(id);
                        w.WriteVector3(pos);
                        w.WriteQuaternionCompact(rot);
                        w.WriteVector3(vel);
                        w.WriteByte(flags);
                    }, fromPeer);
                }
                if (playerId == _session.LocalPlayerId) return;
                long key = ((long)playerId << 32) | id;
                if (_remoteFlying.TryGetValue(key, out RemoteFlyingVisual rv))
                {
                    rv.TargetPos = pos;
                    rv.TargetRot = rot;
                    rv.Vel = vel;
                    rv.LastUpdateAt = Time.realtimeSinceStartup;
                    ApplyRemoteProjectileFlags(rv, flags);
                }
            }
            else if (subOp == ProjOpGone)
            {
                uint id = r.ReadUInt();
                if (_session.IsHost)
                {
                    _session.SendToAllClients(PacketType.WeaponProjectileEvent, DeliveryChannel.ReliableUnordered, w =>
                    {
                        w.WriteByte(playerId);
                        w.WriteByte(subOp);
                        w.WriteUInt(id);
                    }, fromPeer);
                }
                if (playerId == _session.LocalPlayerId) return;
                long key = ((long)playerId << 32) | id;
                if (_remoteFlying.TryGetValue(key, out RemoteFlyingVisual rv))
                {
                    ReleaseRemoteVisual(rv);
                    _remoteFlying.Remove(key);
                }
            }
        }

        private GameObject FindPrefab(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_prefabCache.TryGetValue(name, out GameObject cached) && cached != null)
                return cached;

            // 1. Live equipped weapons (only re-scans if weapon list size changed)
            RegisterLiveWeaponPrefabs();
            if (_prefabCache.TryGetValue(name, out cached) && cached != null)
                return cached;

            // 2. Kick off non-blocking async Addressables preload for all GunSetter weapons (ZERO main-thread WaitForCompletion stall!)
            PreloadGunSetterPrefabsAsync();
            return null;
        }

        private void RegisterLiveWeaponPrefabs()
        {
            GunControl gc = MonoSingleton<GunControl>.Instance;
            if (gc == null || gc.allWeapons == null) return;
            if (gc.allWeapons.Count == _lastLiveWeaponCount) return;
            _lastLiveWeaponCount = gc.allWeapons.Count;
            for (int i = 0; i < gc.allWeapons.Count; i++)
            {
                CacheWeaponProjectiles(gc.allWeapons[i]);
            }
        }

        private void PreloadGunSetterPrefabsAsync()
        {
            if (_asyncPreloadKickedThisScene) return;
            GunSetter gs = MonoSingleton<GunSetter>.Instance;
            if (gs == null) gs = UnityEngine.Object.FindObjectOfType<GunSetter>(true);
            if (gs == null) return;
            _asyncPreloadKickedThisScene = true;
            QueueGunSetterArrayAsync(gs.revolverPierce);
            QueueGunSetterArrayAsync(gs.revolverRicochet);
            QueueGunSetterArrayAsync(gs.revolverTwirl);
            QueueGunSetterArrayAsync(gs.shotgunGrenade);
            QueueGunSetterArrayAsync(gs.shotgunPump);
            QueueGunSetterArrayAsync(gs.shotgunRed);
            QueueGunSetterArrayAsync(gs.nailMagnet);
            QueueGunSetterArrayAsync(gs.nailOverheat);
            QueueGunSetterArrayAsync(gs.nailRed);
            QueueGunSetterArrayAsync(gs.railCannon);
            QueueGunSetterArrayAsync(gs.railHarpoon);
            QueueGunSetterArrayAsync(gs.railMalicious);
            QueueGunSetterArrayAsync(gs.rocketBlue);
            QueueGunSetterArrayAsync(gs.rocketGreen);
            QueueGunSetterArrayAsync(gs.rocketRed);
        }

        private void QueueGunSetterArrayAsync(AssetReference[] refs)
        {
            if (refs == null) return;
            for (int i = 0; i < refs.Length; i++)
            {
                AssetReference ar = refs[i];
                if (ar == null || !ar.RuntimeKeyIsValid()) continue;
                string guid = ar.AssetGUID;
                if (string.IsNullOrEmpty(guid)) continue;
                if (AsyncLoadedGuids.Contains(guid) || AsyncLoadingGuids.Contains(guid)) continue;
                AsyncLoadingGuids.Add(guid);
                try
                {
                    AsyncOperationHandle<GameObject> handle = Addressables.LoadAssetAsync<GameObject>(ar);
                    handle.Completed += op =>
                    {
                        AsyncLoadingGuids.Remove(guid);
                        if (op.Status == AsyncOperationStatus.Succeeded && op.Result != null)
                        {
                            AsyncLoadedGuids.Add(guid);
                            CacheWeaponProjectiles(op.Result);
                        }
                    };
                }
                catch
                {
                    AsyncLoadingGuids.Remove(guid);
                }
            }
        }

        private static string GetRelativeChildPath(Transform root, Transform child)
        {
            if (root == null || child == null || child == root) return null;
            if (!child.IsChildOf(root)) return null;
            var stack = new List<string>(6);
            Transform cur = child;
            while (cur != null && cur != root)
            {
                stack.Add(cur.name);
                cur = cur.parent;
            }
            if (cur != root) return null;
            stack.Reverse();
            return string.Join("/", stack);
        }

        private StrippedTemplate GetOrCreateStrippedTemplate(string name)
        {
            if (_strippedPrefabs.TryGetValue(name, out StrippedTemplate existing) && existing?.Template != null)
                return existing;

            GameObject raw = FindPrefab(name);
            if (raw == null) return null;

            try
            {
                EnsureMakeOffHolder();
                using (SyncScope.EnterRemote())
                {
                    GameObject tpl = UnityEngine.Object.Instantiate(raw, Vector3.zero, Quaternion.identity, _makeOffHolder.transform);
                    tpl.name = $"UKMP_Tpl_{name}";
                    tpl.SetActive(false);
                    tpl.AddComponent<RemoteVisualProjectile>();
                    string freezePath = null;
                    string levelUpPath = null;
                    if (tpl.TryGetComponent<Grenade>(out Grenade gComp))
                    {
                        GameObject fGo = F_GrenadeFreezeEffect(gComp);
                        GameObject lGo = F_GrenadeLevelUpEffect(gComp);
                        if (fGo != null) freezePath = GetRelativeChildPath(tpl.transform, fGo.transform);
                        if (lGo != null) levelUpPath = GetRelativeChildPath(tpl.transform, lGo.transform);
                    }
                    StripProjectileLogic(tpl);
                    bool hasSpin = tpl.GetComponentInChildren<Spin>(true) != null;
                    var entry = new StrippedTemplate
                    {
                        Template = tpl,
                        FreezeEffectPath = freezePath,
                        LevelUpEffectPath = levelUpPath,
                        HasSpin = hasSpin
                    };
                    _strippedPrefabs[name] = entry;
                    return entry;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[Weapons] Failed to build stripped template for '{name}': {ex.Message}");
                return null;
            }
        }

        private LineRenderer AcquireStreakSlot(string name, Vector3 pos)
        {
            for (int tries = 0; tries < StreakPoolSize; tries++)
            {
                int idx = (_nextStreakIdx + tries) % StreakPoolSize;
                LineRenderer existing = _streakPool[idx];
                if (existing == null)
                {
                    GameObject sgo = new GameObject($"UKMP_RemoteStreak_{idx}");
                    LineRenderer lr = sgo.AddComponent<LineRenderer>();
                    lr.sharedMaterial = GetSharedTracerMaterial();
                    lr.positionCount = 2;
                    lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    lr.receiveShadows = false;
                    lr.enabled = false;
                    _streakPool[idx] = lr;
                    existing = lr;
                }
                if (!existing.enabled)
                {
                    _nextStreakIdx = (idx + 1) % StreakPoolSize;
                    bool isNail = name != null && name.StartsWith("Nail", StringComparison.Ordinal);
                    float w = isNail ? 0.05f : 0.09f;
                    existing.startWidth = w;
                    existing.endWidth = w * 0.4f;
                    Color c = isNail ? new Color(0.75f, 0.9f, 1f, 0.9f) : new Color(1f, 0.85f, 0.35f, 0.95f);
                    existing.startColor = c;
                    existing.endColor = c;
                    existing.SetPosition(0, pos);
                    existing.SetPosition(1, pos);
                    existing.enabled = true;
                    return existing;
                }
            }
            return null;
        }

        private void CacheWeaponProjectiles(GameObject w)
        {
            if (w == null) return;
            Revolver rev = w.GetComponentInChildren<Revolver>(true);
            if (rev != null)
            {
                CacheGo(rev.revolverBeam);
                CacheGo(rev.revolverBeamSuper);
            }
            Shotgun sg = w.GetComponentInChildren<Shotgun>(true);
            if (sg != null)
            {
                CacheGo(sg.bullet);
                CacheGo(sg.grenade);
            }
            Nailgun ng = w.GetComponentInChildren<Nailgun>(true);
            if (ng != null)
            {
                CacheGo(ng.nail);
                CacheGo(ng.heatedNail);
                CacheGo(ng.magnetNail);
                if (ng.zapper != null) CacheGo(ng.zapper.gameObject);
            }
            Railcannon rc = w.GetComponentInChildren<Railcannon>(true);
            if (rc != null)
            {
                CacheGo(rc.beam);
            }
            RocketLauncher rl = w.GetComponentInChildren<RocketLauncher>(true);
            if (rl != null)
            {
                CacheGo(rl.rocket);
                if (rl.cannonBall != null) CacheGo(rl.cannonBall.gameObject);
            }
        }

        private void CacheGo(GameObject go)
        {
            if (go == null) return;
            string n = CleanPrefabName(go);
            if (!string.IsNullOrEmpty(n) && !_prefabCache.ContainsKey(n))
                _prefabCache[n] = go;
        }

        private void ScanLoadedRevolverBeamAssetsOnce()
        {
            if (_beamAssetsScannedThisScene) return;
            _beamAssetsScannedThisScene = true;
            RevolverBeam[] beams = Resources.FindObjectsOfTypeAll<RevolverBeam>();
            for (int i = 0; i < beams.Length; i++)
            {
                RevolverBeam rb = beams[i];
                if (rb == null || rb.gameObject == null || rb.gameObject.scene.IsValid()) continue;
                CacheGo(rb.gameObject);
            }
        }

        private void ShowRealBeam(string name, bool isRail, Vector3 a, Vector3 b)
        {
            GameObject prefab = FindPrefab(name);
            if (prefab == null && !_beamAssetsScannedThisScene)
            {
                ScanLoadedRevolverBeamAssetsOnce();
                prefab = FindPrefab(name);
            }
            if (prefab != null && prefab.GetComponent<RevolverBeam>() != null && prefab.GetComponent<LineRenderer>() != null)
            {
                try
                {
                    EnsureMakeOffHolder();
                    Vector3 diff = b - a;
                    Quaternion rot = diff.sqrMagnitude > 0.001f ? Quaternion.LookRotation(diff) : Quaternion.identity;
                    using (SyncScope.EnterRemote())
                    {
                        GameObject go = UnityEngine.Object.Instantiate(prefab, a, rot, _makeOffHolder.transform);
                        go.AddComponent<RemoteVisualProjectile>();
                        RevolverBeam rb = go.GetComponent<RevolverBeam>();
                        rb.fake = true;
                        rb.sourceWeapon = null;
                        LineRenderer lr = go.GetComponent<LineRenderer>();
                        lr.useWorldSpace = true;
                        lr.positionCount = 2;
                        lr.SetPosition(0, a);
                        lr.SetPosition(1, b);
                        go.transform.SetParent(null, true);
                        go.SetActive(true);
                    }
                    RealProjectilesRendered++;
                    return;
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"[Weapons] Real beam fallback for '{name}': {ex.Message}");
                }
            }
            SpawnRemoteFireVisual(isRail ? WeaponFireKind.Railcannon : WeaponFireKind.Revolver, 0, a, b);
        }

        private static bool IsPelletOrNail(string name, byte flags)
        {
            if ((flags & (ProjFlagSawblade | ProjFlagMagnet | ProjFlagFrozen)) != 0)
                return false;
            if (string.IsNullOrEmpty(name)) return false;
            if (name.IndexOf("Saw", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Magnet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Harpoon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Rocket", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            return name.IndexOf("Projectile", StringComparison.OrdinalIgnoreCase) >= 0
                || (name.StartsWith("Nail", StringComparison.Ordinal) && !name.StartsWith("NailAlt", StringComparison.Ordinal));
        }

        private void ApplyRemoteProjectileFlags(RemoteFlyingVisual rv, byte flags)
        {
            if (rv == null) return;
            byte prev = rv.Flags;
            rv.Flags = flags;

            bool frozen = (flags & ProjFlagFrozen) != 0;
            bool wasFrozen = (prev & ProjFlagFrozen) != 0;
            if (rv.FreezeEffect != null && rv.FreezeEffect.activeSelf != frozen)
            {
                rv.FreezeEffect.SetActive(frozen);
                if (frozen)
                {
                    FrozenRocketFxActivated++;
                    foreach (ParticleSystem ps in rv.FreezeEffect.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        if (ps != null) ps.Play(true);
                    }
                }
            }
            else if (frozen && !wasFrozen && rv.FreezeEffect != null)
            {
                FrozenRocketFxActivated++;
            }

            bool levelled = (flags & ProjFlagLevelledUp) != 0;
            if (rv.LevelUpEffect != null && rv.LevelUpEffect.activeSelf != levelled)
            {
                rv.LevelUpEffect.SetActive(levelled);
                if (levelled)
                {
                    foreach (ParticleSystem ps in rv.LevelUpEffect.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        if (ps != null) ps.Play(true);
                    }
                }
            }

            if ((flags & ProjFlagStuck) != 0 && (prev & ProjFlagStuck) == 0 && (flags & ProjFlagMagnet) != 0 && rv.Go != null)
            {
                foreach (TrailRenderer tr in rv.Go.GetComponentsInChildren<TrailRenderer>(true))
                {
                    if (tr != null) tr.emitting = false;
                }
            }
        }

        private void SpawnRemoteFlyingVisual(long key, string name, Vector3 pos, Quaternion rot, Vector3 vel, byte flags)
        {
            if (_remoteFlying.Count >= MaxRemoteFlying) return;
            if (_remoteFlying.TryGetValue(key, out RemoteFlyingVisual old))
            {
                ReleaseRemoteVisual(old);
                _remoteFlying.Remove(key);
            }

            bool useStreak = IsPelletOrNail(name, flags);
            GameObject spawnedGo = null;
            LineRenderer streakLr = null;
            bool isPooledStreak = false;
            GameObject freezeFx = null;
            GameObject levelUpFx = null;
            bool hasSpin = false;

            if (!useStreak)
            {
                StrippedTemplate tpl = GetOrCreateStrippedTemplate(name);
                if (tpl != null && tpl.Template != null)
                {
                    try
                    {
                        using (SyncScope.EnterRemote())
                        {
                            GameObject go = UnityEngine.Object.Instantiate(tpl.Template, pos, rot);
                            go.SetActive(true);
                            if (tpl.FreezeEffectPath != null)
                            {
                                Transform ft = go.transform.Find(tpl.FreezeEffectPath);
                                if (ft != null) freezeFx = ft.gameObject;
                            }
                            if (tpl.LevelUpEffectPath != null)
                            {
                                Transform lt = go.transform.Find(tpl.LevelUpEffectPath);
                                if (lt != null) levelUpFx = lt.gameObject;
                            }
                            hasSpin = tpl.HasSpin;
                            spawnedGo = go;
                        }
                        RealProjectilesRendered++;
                        if ((flags & ProjFlagMagnet) != 0) RemoteMagnetsRendered++;
                        if ((flags & ProjFlagSawblade) != 0) RemoteSawbladesRendered++;
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log?.LogWarning($"[Weapons] Real projectile fallback for '{name}': {ex.Message}");
                    }
                }
            }

            if (spawnedGo == null)
            {
                streakLr = AcquireStreakSlot(name, pos);
                if (streakLr == null) return;
                isPooledStreak = true;
                spawnedGo = streakLr.gameObject;
                RealProjectilesRendered++;
            }

            float now = Time.realtimeSinceStartup;
            var rv = new RemoteFlyingVisual
            {
                Go = spawnedGo,
                Streak = streakLr,
                IsPooledStreak = isPooledStreak,
                Name = name ?? "",
                FreezeEffect = freezeFx,
                LevelUpEffect = levelUpFx,
                TargetPos = pos,
                TargetRot = rot,
                ShownPos = pos,
                Vel = vel,
                SpawnedAt = now,
                LastUpdateAt = now,
                Flags = 0,
                HasSpinComponent = hasSpin,
                FaceVelocity = name == null || name.IndexOf("Coin", StringComparison.OrdinalIgnoreCase) < 0
            };
            _remoteFlying[key] = rv;
            ApplyRemoteProjectileFlags(rv, flags);
        }

        private static void StripProjectileLogic(GameObject go)
        {
            foreach (Joint j in go.GetComponentsInChildren<Joint>(true))
                if (j != null) UnityEngine.Object.DestroyImmediate(j);
            for (int pass = 0; pass < 3; pass++)
            {
                foreach (MonoBehaviour mb in go.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null) continue;
                    if (mb is RemoteVisualProjectile || mb is Spin || mb is AlwaysLookAtCamera)
                        continue;
                    UnityEngine.Object.DestroyImmediate(mb);
                }
            }
            foreach (AudioSource aud in go.GetComponentsInChildren<AudioSource>(true))
            {
                if (aud != null && aud.loop)
                {
                    aud.Stop();
                    aud.enabled = false;
                }
            }
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
                if (c != null) UnityEngine.Object.DestroyImmediate(c);
            foreach (Rigidbody rb in go.GetComponentsInChildren<Rigidbody>(true))
                if (rb != null) UnityEngine.Object.DestroyImmediate(rb);
        }

        public void SpawnRemoteFireVisual(WeaponFireKind kind, byte variation, Vector3 origin, Vector3 hitPoint)
        {
            LegacyTracersRendered++;
            Color col = Color.yellow;
            float width = 0.08f;
            float duration = 0.16f;
            switch (kind)
            {
                case WeaponFireKind.Revolver:
                    col = variation == 0 ? new Color(0.2f, 0.9f, 1f) : variation == 1 ? new Color(0.3f, 1f, 0.4f) : new Color(1f, 0.35f, 0.25f);
                    width = 0.09f;
                    break;
                case WeaponFireKind.RevolverAlt:
                    col = new Color(1f, 0.95f, 0.3f);
                    width = 0.16f;
                    duration = 0.28f;
                    break;
                case WeaponFireKind.Shotgun:
                case WeaponFireKind.ShotgunAlt:
                    col = new Color(1f, 0.55f, 0.1f);
                    width = 0.14f;
                    break;
                case WeaponFireKind.Railcannon:
                    col = variation == 0 ? new Color(0.15f, 0.9f, 1f) : variation == 1 ? new Color(0.3f, 1f, 0.3f) : new Color(1f, 0.2f, 0.2f);
                    width = 0.42f;
                    duration = 0.35f;
                    break;
                case WeaponFireKind.Zapper:
                    col = new Color(0.2f, 0.95f, 1f);
                    width = 0.18f;
                    duration = 0.25f;
                    break;
                case WeaponFireKind.Rocket:
                case WeaponFireKind.Cannonball:
                    col = new Color(1f, 0.3f, 0.1f);
                    width = 0.20f;
                    break;
                case WeaponFireKind.Nailgun:
                case WeaponFireKind.Sawblade:
                    col = new Color(0.8f, 0.85f, 1f);
                    width = 0.05f;
                    duration = 0.09f;
                    break;
                case WeaponFireKind.Punch:
                case WeaponFireKind.Hammer:
                    col = new Color(1f, 0.9f, 0.4f);
                    width = 0.22f;
                    duration = 0.12f;
                    hitPoint = origin + (hitPoint - origin).normalized * 2.5f;
                    break;
            }

            TracerVisual slot = AcquireTracerSlot();
            LineRenderer lr = slot.Line;
            lr.positionCount = 2;
            lr.SetPosition(0, origin);
            lr.SetPosition(1, hitPoint);
            lr.startWidth = width;
            lr.endWidth = width * 0.5f;
            lr.startColor = col;
            lr.endColor = col;
            lr.enabled = true;
            slot.Duration = duration;
            slot.ExpireAt = Time.realtimeSinceStartup + duration;
            slot.Active = true;
        }

        private TracerVisual AcquireTracerSlot()
        {
            int idx = _nextPoolIdx;
            _nextPoolIdx = (_nextPoolIdx + 1) % TracerPoolSize;
            TracerVisual slot = _tracerPool[idx];
            if (slot == null || slot.Line == null)
            {
                GameObject go = new GameObject($"UKMP_WeaponTracer_{idx}");
                LineRenderer lr = go.AddComponent<LineRenderer>();
                lr.sharedMaterial = GetSharedTracerMaterial();
                lr.positionCount = 2;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.enabled = false;
                slot = new TracerVisual { Line = lr };
                _tracerPool[idx] = slot;
            }
            return slot;
        }
    }

    [HarmonyPatch(typeof(RevolverBeam), "Start")]
    internal static class Patch_RevolverBeam_Start
    {
        private static void Postfix(RevolverBeam __instance)
        {
            if (!SessionManager.IsConnectedFast || SyncScope.IsApplyingRemote || MpRuntime.Instance == null) return;
            if (__instance == null || __instance.fake || __instance.beamType == BeamType.Enemy) return;
            MpRuntime.Instance.Weapons.BroadcastLocalBeam(__instance);
        }
    }

    [HarmonyPatch(typeof(Chainsaw), "Start")]
    internal static class Patch_Chainsaw_Start
    {
        private static void Postfix(Chainsaw __instance)
        {
            if (!SessionManager.IsConnectedFast || SyncScope.IsApplyingRemote || MpRuntime.Instance == null) return;
            if (__instance == null) return;
            MpRuntime.Instance.Weapons.TrackLocalProjectile(__instance);
        }
    }

    [HarmonyPatch(typeof(Grenade), "Start")]
    internal static class Patch_Grenade_Start
    {
        private static void Postfix(Grenade __instance)
        {
            if (!SessionManager.IsConnectedFast || SyncScope.IsApplyingRemote || MpRuntime.Instance == null) return;
            if (__instance == null || __instance.enemy || __instance.sourceWeapon == null) return;
            MpRuntime.Instance.Weapons.TrackLocalProjectile(__instance);
        }
    }

    [HarmonyPatch(typeof(Cannonball), "Start")]
    internal static class Patch_Cannonball_Start
    {
        private static void Postfix(Cannonball __instance)
        {
            if (!SessionManager.IsConnectedFast || SyncScope.IsApplyingRemote || MpRuntime.Instance == null) return;
            if (__instance == null || __instance.sourceWeapon == null) return;
            MpRuntime.Instance.Weapons.TrackLocalProjectile(__instance);
        }
    }

    [HarmonyPatch(typeof(Harpoon), "Start")]
    internal static class Patch_Harpoon_Start
    {
        private static void Postfix(Harpoon __instance)
        {
            if (!SessionManager.IsConnectedFast || SyncScope.IsApplyingRemote || MpRuntime.Instance == null) return;
            if (__instance == null) return;
            // Note: Nailgun.ShootMagnet() leaves Harpoon.sourceWeapon == null! Track ALL player Harpoons (magnets + screwdriver drills).
            MpRuntime.Instance.Weapons.TrackLocalProjectile(__instance);
        }
    }

    [HarmonyPatch(typeof(Nail), "Start")]
    internal static class Patch_Nail_Start
    {
        private static void Postfix(Nail __instance)
        {
            if (!SessionManager.IsConnectedFast || SyncScope.IsApplyingRemote || MpRuntime.Instance == null) return;
            if (__instance == null || __instance.enemy) return;
            if (!__instance.sawblade && !__instance.chainsaw && __instance.sourceWeapon == null) return;
            MpRuntime.Instance.Weapons.TrackLocalProjectile(__instance);
        }
    }

    [HarmonyPatch(typeof(Magnet), "Start")]
    internal static class Patch_Magnet_Start
    {
        private static void Postfix(Magnet __instance)
        {
            if (!SessionManager.IsConnectedFast || SyncScope.IsApplyingRemote || MpRuntime.Instance == null) return;
            if (__instance == null) return;
            // Magnet attached to a Harpoon is already tracked via the parent Harpoon (which holds the full visual spike + field).
            if (__instance.GetComponentInParent<Harpoon>() != null) return;
            MpRuntime.Instance.Weapons.TrackLocalProjectile(__instance);
        }
    }

    [HarmonyPatch(typeof(Projectile), "Start")]
    internal static class Patch_Projectile_Start_Visual
    {
        private static void Postfix(Projectile __instance)
        {
            if (!SessionManager.IsConnectedFast || SyncScope.IsApplyingRemote || MpRuntime.Instance == null) return;
            if (__instance == null || !__instance.playerBullet || __instance.parried) return;
            MpRuntime.Instance.Weapons.TrackLocalProjectile(__instance);
        }
    }

    [HarmonyPatch(typeof(Revolver), "Shoot")]
    internal static class Patch_Revolver_Shoot
    {
        private static void Postfix(Revolver __instance, int shotType)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Weapons.SendLocalFire(shotType == 1 ? WeaponFireKind.Revolver : WeaponFireKind.RevolverAlt, (byte)__instance.gunVariation);
        }
    }

    [HarmonyPatch(typeof(Shotgun), "Shoot")]
    internal static class Patch_Shotgun_Shoot
    {
        private static void Postfix(Shotgun __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Weapons.SendLocalFire(WeaponFireKind.Shotgun, (byte)__instance.variation);
        }
    }

    [HarmonyPatch(typeof(Shotgun), "ShootSinks")]
    internal static class Patch_Shotgun_ShootSinks
    {
        private static void Postfix(Shotgun __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Weapons.SendLocalFire(WeaponFireKind.ShotgunAlt, (byte)__instance.variation);
        }
    }

    [HarmonyPatch(typeof(ShotgunHammer), "Impact")]
    internal static class Patch_ShotgunHammer_Impact
    {
        private static void Postfix(ShotgunHammer __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Weapons.SendLocalFire(WeaponFireKind.Hammer, (byte)(__instance != null ? __instance.variation : 0));
        }
    }

    [HarmonyPatch(typeof(Nailgun), "Shoot")]
    internal static class Patch_Nailgun_Shoot
    {
        private static void Postfix(Nailgun __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Weapons.SendLocalFire(__instance.altVersion ? WeaponFireKind.Sawblade : WeaponFireKind.Nailgun, (byte)__instance.variation);
        }
    }

    [HarmonyPatch(typeof(Nailgun), nameof(Nailgun.ShootMagnet))]
    internal static class Patch_Nailgun_ShootMagnet
    {
        private static void Postfix()
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Weapons.SendLocalFire(WeaponFireKind.Magnet, 0);
        }
    }

    [HarmonyPatch(typeof(Nailgun), nameof(Nailgun.ShootZapper))]
    internal static class Patch_Nailgun_ShootZapper
    {
        private static void Postfix()
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Weapons.SendLocalFire(WeaponFireKind.Zapper, 0);
        }
    }

    [HarmonyPatch(typeof(Railcannon), "Shoot")]
    internal static class Patch_Railcannon_Shoot
    {
        private static void Postfix(Railcannon __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Weapons.SendLocalFire(WeaponFireKind.Railcannon, (byte)__instance.variation);
        }
    }

    [HarmonyPatch(typeof(RocketLauncher), nameof(RocketLauncher.Shoot))]
    internal static class Patch_RocketLauncher_Shoot
    {
        private static void Postfix(RocketLauncher __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Weapons.SendLocalFire(WeaponFireKind.Rocket, (byte)__instance.variation);
        }
    }

    [HarmonyPatch(typeof(RocketLauncher), nameof(RocketLauncher.ShootCannonball))]
    internal static class Patch_RocketLauncher_ShootCannonball
    {
        private static void Postfix()
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Weapons.SendLocalFire(WeaponFireKind.Cannonball, 0);
        }
    }

    [HarmonyPatch(typeof(RocketLauncher), nameof(RocketLauncher.ShootNapalm))]
    internal static class Patch_RocketLauncher_ShootNapalm
    {
        private static void Postfix()
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Weapons.SendLocalFire(WeaponFireKind.Napalm, 0);
        }
    }

    [HarmonyPatch(typeof(Punch), nameof(Punch.PunchStart))]
    internal static class Patch_Punch_PunchStart
    {
        private static void Postfix(Punch __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Weapons.SendLocalFire(WeaponFireKind.Punch, (byte)(__instance.type == FistType.Heavy ? 1 : 0));
        }
    }
}
