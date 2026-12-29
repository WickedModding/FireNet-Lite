using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using ULTRAKILL.Enemy;
using ULTRAKILL.Portal;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Enemies;
using UltrakillFullMP.Sync.Players;
using UnityEngine;

namespace UltrakillFullMP.Sync.Combat
{
    /// <summary>
    /// Registers a remote player's invisible PvP EnemyIdentifier in ULTRAKILL's PortalManagerV2.TargetTracker
    /// so Marksman Coins and targeting queries find and ricochet onto teammates' heads natively.
    /// </summary>
    internal sealed class PvpVisionTarget : MonoBehaviour, ITarget
    {
        public EnemyIdentifier Eid;
        public Transform Body;
        public Transform Head;

        private CancellationTokenSource _cts;
        private Vector3 _position;
        private Vector3 _headPosition;
        private Vector3 _velocity;
        private Vector3 _lastPos;
        private Quaternion _rotation = Quaternion.identity;

        public int Id => GetInstanceID();
        public TargetType Type => TargetType.ENEMY;
        public EnemyIdentifier EID => Eid;
        public GameObject GameObject => this == null ? null : gameObject;
        public Rigidbody Rigidbody => null;
        public Transform Transform => transform;
        public Vector3 Position => _position;
        public Vector3 HeadPosition => _headPosition;

        public void SetData(ref TargetData data)
        {
            data.position = _position;
            data.realPosition = _position;
            data.headPosition = _headPosition;
            data.realHeadPosition = _headPosition;
            data.rotation = _rotation;
            data.velocity = _velocity;
        }

        public void UpdateCachedTransformData()
        {
            if (this == null) return;
            Vector3 now = Body != null ? Body.position : transform.position;
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            _velocity = (now - _lastPos) / dt;
            _lastPos = now;
            _position = now;
            _headPosition = Head != null ? Head.position : now;
            _rotation = transform.rotation;
        }

        private void OnEnable()
        {
            UpdateCachedTransformData();
            _velocity = Vector3.zero;
            try
            {
                if (PortalManagerV2.TryGetInstance(out PortalManagerV2 pm) && pm != null && pm.TargetTracker != null)
                {
                    _cts = new CancellationTokenSource();
                    pm.TargetTracker.RegisterTarget(this, _cts.Token);
                }
            }
            catch
            {
                _cts = null;
            }
        }

        private void OnDisable()
        {
            if (_cts != null)
            {
                try
                {
                    _cts.Cancel();
                    _cts.Dispose();
                }
                catch { }
                _cts = null;
            }
        }
    }

    /// <summary>
    /// Native ULTRAKILL PvP architecture:
    /// Every alive remote player gets an invisible harmless EnemyIdentifier (EnemyType.V2) with
    /// Layer 10 Body & Head EnemyIdentifierIdentifiers, Layer 2 center trigger for Explosions,
    /// Layer 12 Grab trigger for Whiplash, and PvpVisionTarget for Marksman Coins.
    /// Every ULTRAKILL weapon (Revolver, Coins, Shotgun, Jackhammer, Nailgun, Magnets, Sawblades,
    /// Railcannon, Screwdriver, Rockets, Cannonball, Chainsaw, Punches, Ground Slam, Whiplash)
    /// hits teammates natively with authentic hitstop, bounce-back, blood healing, PvP Parries, and ULTRAPARRY!
    /// </summary>
    public sealed class PvpSyncManager
    {
        public const byte KindBeam = 0;
        public const byte KindMelee = 1;
        public const byte KindShot = 2;
        public const byte KindBlast = 3;
        public const byte KindRail = 4;

        private const float ToV1 = 10f;
        private const float RailHit = 70f;
        private const float BlastCap = 45f;
        private const float HitCap = 55f;
        private const float FrameCap = 80f;
        private const float ParryWindow = 0.30f;
        private const float UltraParryWindow = 0.45f;
        private const float PunchProjectileReach = 8.0f;
        private const string UltraParryStyleId = "firenet.ultraparry";

        private sealed class PvpTarget
        {
            public byte PeerId;
            public GameObject Root;
            public EnemyIdentifier Eid;
            public Transform Body;
            public Transform Head;
            public Transform Grab;
            public CapsuleCollider BodyShape;
            public SphereCollider HeadShape;
            public CapsuleCollider GrabShape;
            public SphereCollider Middle;
            public bool Seen;
        }

        private sealed class PendingHit
        {
            public float Hp;
            public float Once;
            public byte Kind;
            public float Biggest;
            public Vector3 Push;
            public Vector3 At;
        }

        private static readonly HashSet<string> WeaponHitters = new HashSet<string>(StringComparer.Ordinal)
        {
            "revolver", "coin", "lightningbolt", "railcannon", "shotgun", "shotgunzone", "nail", "sawblade",
            "chainsaw", "chainsawbounce", "chainsawzone", "chainsawprojectile", "explosion", "ffexplosion",
            "punch", "heavypunch", "hammer", "hammerzone", "drill", "drillpunch", "harpoon", "cannonball",
            "projectile", "ground slam", "zapper", "zap", "aftershock"
        };

        private static readonly HashSet<string> NonWeaponHitters = new HashSet<string>(StringComparer.Ordinal)
        {
            "enemy", "hook", "blocked", "fire", "deathzone", "environment", "acid", "secret", "maurice"
        };

        private readonly SessionManager _session;
        private readonly Dictionary<byte, PvpTarget> _targets = new Dictionary<byte, PvpTarget>();
        private static readonly HashSet<int> TargetEidIds = new HashSet<int>();
        private readonly Dictionary<byte, PendingHit> _pending = new Dictionary<byte, PendingHit>();
        private readonly Dictionary<byte, float> _immuneFrom = new Dictionary<byte, float>();
        private readonly List<(byte Owner, uint Id, string Name)> _punchedBuf = new List<(byte, uint, string)>(16);
        private readonly List<byte> _goneBuf = new List<byte>(8);
        private readonly Dictionary<byte, (List<uint> Ids, float Back)> _parryByOwner = new Dictionary<byte, (List<uint>, float)>();

        private float _punchedAt = -100f;
        private float _bledAt = -100f;
        private float _bledAmount;
        private Vector3 _bledWhere;
        private byte _bledBy = 255;
        private StyleHUD _registeredUltraParryStyleOn;

        internal static bool InPvpTakeDamage;
        internal static byte CurrentHitByPeer = 255;
        internal static int LocalHpBeforeHurt;

        public int PvpHitsSent { get; private set; }
        public int PvpHitsReceived { get; private set; }
        public int LastPvpDamageReceived { get; private set; }
        public int PvpParriesTriggered { get; private set; }
        public int ActiveTargetCount => _targets.Count;

        public bool IsPvpOn => _session.IsConnected && _session.FriendlyFire;

        public static bool IsPvpTarget(EnemyIdentifier eid)
        {
            return eid != null && TargetEidIds.Count > 0 && TargetEidIds.Contains(eid.GetInstanceID());
        }

        public PvpSyncManager(SessionManager session)
        {
            _session = session;
            _session.RegisterHandler(PacketType.PvpHit, OnPvpHitReceived);
            _session.RegisterHandler(PacketType.PvpParried, OnPvpParriedReceived);
            _session.RegisterHandler(PacketType.PvpShotParried, OnPvpShotParriedReceived);
            _session.RegisterHandler(PacketType.PlayerBled, OnPlayerBledReceived);
            _session.OnSessionChanged += HandleSessionChanged;
        }

        private void HandleSessionChanged()
        {
            if (!_session.IsActive)
            {
                ClearAllTargets();
            }
        }

        public void OnSceneLoaded()
        {
            ClearAllTargets();
            _pending.Clear();
            _immuneFrom.Clear();
            _bledAmount = 0f;
            _bledBy = 255;
            _registeredUltraParryStyleOn = null;
            PvpHitsSent = 0;
            PvpHitsReceived = 0;
            LastPvpDamageReceived = 0;
            PvpParriesTriggered = 0;
        }

        private void ClearAllTargets()
        {
            foreach (var kv in _targets)
            {
                RemoveTarget(kv.Value);
            }
            _targets.Clear();
            TargetEidIds.Clear();
        }

        private static void RemoveTarget(PvpTarget t)
        {
            if (t == null) return;
            if (t.Eid != null)
            {
                TargetEidIds.Remove(t.Eid.GetInstanceID());
                try
                {
                    MonoSingleton<EnemyTracker>.Instance?.RemoveEnemy(t.Eid);
                }
                catch { }
            }
            if (t.Root != null)
            {
                UnityEngine.Object.Destroy(t.Root);
            }
        }

        public bool TryGetTargetEid(byte peerId, out EnemyIdentifier eid)
        {
            if (_targets.TryGetValue(peerId, out PvpTarget t) && t != null && t.Eid != null && t.Root != null && t.Root.activeInHierarchy)
            {
                eid = t.Eid;
                return true;
            }
            eid = null;
            return false;
        }

        public void Update()
        {
            if (!_session.IsConnected)
            {
                if (_targets.Count > 0) ClearAllTargets();
                _pending.Clear();
                return;
            }

            UpdateTargetColliders();
            FlushPendingHits();
            FlushPendingBlood();
        }

        private void UpdateTargetColliders()
        {
            if (!IsPvpOn)
            {
                if (_targets.Count > 0) ClearAllTargets();
                return;
            }

            PlayerSyncManager players = MpRuntime.Instance?.Players;
            if (players == null) return;

            foreach (var kv in _targets) kv.Value.Seen = false;

            string myScene = SessionManager.GetSafeSceneName();
            bool allowWhiplash = _session.WhiplashTeammate;

            foreach (var kv in players.Avatars)
            {
                byte peerId = kv.Key;
                RemotePlayerAvatar av = kv.Value;
                if (av == null || av.IsDead || !av.gameObject.activeInHierarchy) continue;
                if (!string.IsNullOrEmpty(av.SceneName) && av.SceneName != myScene) continue;

                if (_targets.TryGetValue(peerId, out PvpTarget existing) && existing.Root != null && (existing.Eid == null || existing.Eid.dead))
                {
                    RemoveTarget(existing);
                    _targets.Remove(peerId);
                }
                if (!_targets.TryGetValue(peerId, out PvpTarget t) || t.Root == null)
                {
                    t = CreateTarget(peerId);
                    if (t == null) continue;
                    _targets[peerId] = t;
                }

                t.Seen = true;
                bool sliding = (av.Flags & PlayerFlags.Sliding) != 0;
                bool plat = av.IsPlatformer;

                // Match native ULTRAKILL V1 scale (standing ~3.55u, sliding ~1.85u, platformer ~4.5u)
                float tall = plat ? 4.5f : (sliding ? 1.85f : 3.55f);
                float radius = plat ? 0.85f : 0.65f;
                float headRad = Mathf.Min(0.42f, tall * 0.22f);

                t.BodyShape.radius = radius;
                t.BodyShape.height = Mathf.Max(tall - headRad * 1.2f, radius * 2f);
                t.Body.localPosition = new Vector3(0f, t.BodyShape.height * 0.5f, 0f);

                t.HeadShape.radius = headRad;
                t.Head.localPosition = new Vector3(0f, tall - headRad, 0f);

                if (t.GrabShape != null)
                {
                    t.GrabShape.enabled = allowWhiplash;
                    t.GrabShape.radius = radius * 1.25f;
                    t.GrabShape.height = tall;
                    t.Grab.localPosition = new Vector3(0f, tall * 0.5f, 0f);
                }

                if (t.Middle != null)
                {
                    t.Middle.center = new Vector3(0f, tall * 0.5f, 0f);
                }

                Vector3 feet = plat ? av.transform.position : (av.transform.position - Vector3.up * 1.55f);
                float yaw = av.transform.eulerAngles.y;
                t.Root.transform.SetPositionAndRotation(feet, Quaternion.Euler(0f, yaw, 0f));
                if (!t.Root.activeSelf) t.Root.SetActive(true);
            }

            _goneBuf.Clear();
            foreach (var kv in _targets)
            {
                PvpTarget t = kv.Value;
                if (t.Root == null)
                {
                    _goneBuf.Add(kv.Key);
                }
                else if (!t.Seen && t.Root.activeSelf)
                {
                    t.Root.SetActive(false);
                }
            }
            for (int i = 0; i < _goneBuf.Count; i++)
            {
                byte id = _goneBuf[i];
                RemoveTarget(_targets[id]);
                _targets.Remove(id);
            }
        }

        private PvpTarget CreateTarget(byte peerId)
        {
            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm == null) return null;

            GameObject root = new GameObject($"FireNet_PvpTarget_{peerId}");
            root.SetActive(false);
            var t = new PvpTarget { PeerId = peerId, Root = root };
            try
            {
                EnemyIdentifier eid = root.AddComponent<EnemyIdentifier>();
                eid.enemyType = EnemyType.V2; // Heavy target -> Whiplash pulls V1 to teammate!
                eid.enemyClass = EnemyClass.Machine;
                eid.dontUnlockBestiary = true;
                eid.dontCountAsKills = true;
                eid.ignorePlayer = true;
                eid.flammables = new List<Flammable>();
                eid.burners = new List<Flammable>();
                eid.weaknesses = new string[0];
                eid.weaknessMultipliers = new float[0];
                eid.activateOnDeath = new GameObject[0];
                eid.health = 999f;
                t.Eid = eid;

                t.Body = CreatePart(root.transform, eid, "Body", out GameObject body);
                t.BodyShape = body.AddComponent<CapsuleCollider>();

                t.Head = CreatePart(root.transform, eid, "Head", out GameObject head);
                t.HeadShape = head.AddComponent<SphereCollider>();
                eid.weakPoint = head;

                // Layer 2 center trigger collider so ULTRAKILL's Explosion LOS check hits teammates natively
                root.layer = 2;
                t.Middle = root.AddComponent<SphereCollider>();
                t.Middle.isTrigger = true;
                t.Middle.radius = 0.05f;

                // Layer 12 Grab trigger collider so ULTRAKILL's Whiplash (HookArm) catches teammates natively
                GameObject grab = new GameObject("Grab") { layer = 12 };
                grab.transform.SetParent(root.transform, false);
                Rigidbody grabRb = grab.AddComponent<Rigidbody>();
                grabRb.isKinematic = true;
                grabRb.useGravity = false;
                t.GrabShape = grab.AddComponent<CapsuleCollider>();
                t.GrabShape.isTrigger = true;
                t.Grab = grab.transform;

                // Register in PortalManagerV2.TargetTracker so Marksman Coins auto-aim onto teammates' heads
                PvpVisionTarget vis = root.AddComponent<PvpVisionTarget>();
                vis.Eid = eid;
                vis.Body = t.Body;
                vis.Head = t.Head;

                if (nm.playerCollider != null)
                {
                    Physics.IgnoreCollision(t.BodyShape, nm.playerCollider, true);
                    Physics.IgnoreCollision(t.HeadShape, nm.playerCollider, true);
                    Physics.IgnoreCollision(t.GrabShape, nm.playerCollider, true);
                }
                TargetEidIds.Add(eid.GetInstanceID());
                return t;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[PvP] Failed to create target for peer {peerId}: {ex.Message}");
                UnityEngine.Object.Destroy(root);
                return null;
            }
        }

        private static Transform CreatePart(Transform root, EnemyIdentifier eid, string tag, out GameObject go)
        {
            go = new GameObject(tag) { layer = 10 }; // Enemy limbs layer -> all ULTRAKILL weapons hit it
            try { go.tag = tag; } catch { }
            go.transform.SetParent(root, false);
            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            go.AddComponent<EnemyIdentifierIdentifier>().eid = eid;
            return go.transform;
        }

        private bool TryFindPeerOf(EnemyIdentifier eid, out byte peerId)
        {
            foreach (var kv in _targets)
            {
                if (kv.Value.Eid == eid)
                {
                    peerId = kv.Key;
                    return true;
                }
            }
            peerId = 255;
            return false;
        }

        public void HandleTargetHit(
            EnemyIdentifier eid,
            GameObject target,
            Vector3 force,
            Vector3 point,
            float multiplier,
            float crit,
            GameObject sourceWeapon,
            bool fromExplosion)
        {
            if (!IsPvpOn || eid == null) return;
            if (!TryFindPeerOf(eid, out byte peerId)) return;

            string hitter = eid.hitter ?? "";
            eid.hitter = "";
            if (multiplier <= 0f || !(WeaponHitters.Contains(hitter) || (sourceWeapon != null && !NonWeaponHitters.Contains(hitter))))
                return;

            bool head = target != null && target.CompareTag("Head");
            float hp = multiplier * (1f + (head ? Mathf.Max(crit, 0f) : 0f)) * ToV1;
            byte kind;
            switch (hitter)
            {
                case "railcannon":
                    kind = KindRail;
                    hp = RailHit;
                    break;
                case "revolver":
                case "coin":
                case "lightningbolt":
                    kind = KindBeam;
                    hp = Mathf.Min(hp, HitCap);
                    break;
                case "punch":
                case "heavypunch":
                case "hammer":
                case "hammerzone":
                case "drillpunch":
                case "chainsaw":
                case "ground slam":
                    kind = fromExplosion ? KindBlast : KindMelee;
                    hp = Mathf.Min(hp, fromExplosion ? BlastCap : HitCap);
                    break;
                default:
                    kind = fromExplosion ? KindBlast : KindShot;
                    hp = Mathf.Min(hp, fromExplosion ? BlastCap : HitCap);
                    break;
            }

            if (!_pending.TryGetValue(peerId, out PendingHit p))
            {
                _pending[peerId] = p = new PendingHit();
            }
            if (kind == KindBlast || kind == KindRail)
            {
                p.Once = Mathf.Max(p.Once, hp);
            }
            else
            {
                p.Hp += hp;
            }
            if (hp > p.Biggest)
            {
                p.Biggest = hp;
                p.Kind = kind;
                p.At = kind == KindBlast ? point : GetMyEyes();
            }
            if (force.sqrMagnitude > 1e-6f)
            {
                p.Push += force.normalized * hp;
            }

            // Close-range PvP hit blood healing (just like ULTRAKILL enemies!)
            SpillLocalHitBlood(eid, target, multiplier, head ? crit : 0f, fromExplosion);
        }

        private static void SpillLocalHitBlood(EnemyIdentifier eid, GameObject target, float mult, float crit, bool fromExplosion)
        {
            BloodsplatterManager bsm = MonoSingleton<BloodsplatterManager>.Instance;
            float amt = mult + mult * crit;
            if (bsm == null || amt <= 0f) return;
            try
            {
                GameObject gore = bsm.GetGore(amt >= 1f ? GoreType.Limb : GoreType.Small, eid, fromExplosion);
                if (gore == null) return;
                gore.transform.position = (target != null ? target.transform : eid.transform).position;
                GoreZone gz = eid.GetGoreZone();
                if (gz != null && gz.goreZone != null) gore.transform.SetParent(gz.goreZone, true);
                Bloodsplatter sp = gore.GetComponent<Bloodsplatter>();
                if (sp != null) sp.GetReady();
            }
            catch { }
        }

        private void FlushPendingHits()
        {
            if (_pending.Count == 0) return;
            if (IsPvpOn)
            {
                foreach (var kv in _pending)
                {
                    byte targetPeer = kv.Key;
                    PendingHit p = kv.Value;
                    float rawHp = Mathf.Min(p.Hp + p.Once, Mathf.Max(FrameCap, p.Once));
                    float shove = p.Kind == KindBlast ? 28f : p.Kind == KindMelee ? 14f : p.Kind == KindRail ? 10f : 3f;
                    Vector3 push = p.Push.sqrMagnitude > 1e-6f ? p.Push.normalized * shove : Vector3.zero;
                    SendRawPvpHit(targetPeer, rawHp, p.Kind, p.At, push);
                }
            }
            _pending.Clear();
        }

        public void SendDirectPvpHit(byte targetPeer, float rawBaseHp, byte kind, Vector3 at, Vector3 push)
        {
            if (!IsPvpOn || targetPeer == _session.LocalPlayerId || rawBaseHp <= 0f) return;
            SendRawPvpHit(targetPeer, rawBaseHp, kind, at, push);
        }

        private void SendRawPvpHit(byte targetPeer, float rawHp, byte kind, Vector3 at, Vector3 push)
        {
            PvpHitsSent++;
            byte attackerId = _session.LocalPlayerId;
            if (_session.IsHost)
            {
                _session.SendPacket(targetPeer, PacketType.PvpHit, DeliveryChannel.ReliableUnordered, w =>
                {
                    w.WriteByte(targetPeer);
                    w.WriteByte(attackerId);
                    w.WriteFloat(rawHp);
                    w.WriteByte(kind);
                    w.WriteVector3(at);
                    w.WriteVector3(push);
                });
            }
            else
            {
                _session.SendToHost(PacketType.PvpHit, DeliveryChannel.ReliableUnordered, w =>
                {
                    w.WriteByte(targetPeer);
                    w.WriteByte(attackerId);
                    w.WriteFloat(rawHp);
                    w.WriteByte(kind);
                    w.WriteVector3(at);
                    w.WriteVector3(push);
                });
            }
        }

        private void OnPvpHitReceived(byte fromPeer, NetReader r)
        {
            byte targetId = r.ReadByte();
            byte attackerId = r.ReadByte();
            float rawHp = r.ReadFloat();
            byte kind = r.ReadByte();
            Vector3 at = r.ReadVector3();
            Vector3 push = r.ReadVector3();

            if (_session.IsHost && targetId != 0)
            {
                _session.SendPacket(targetId, PacketType.PvpHit, DeliveryChannel.ReliableUnordered, w =>
                {
                    w.WriteByte(targetId);
                    w.WriteByte(attackerId);
                    w.WriteFloat(rawHp);
                    w.WriteByte(kind);
                    w.WriteVector3(at);
                    w.WriteVector3(push);
                });
                return;
            }
            if (targetId != _session.LocalPlayerId || !IsPvpOn || rawHp <= 0f) return;

            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm == null || nm.dead) return;

            if ((kind == KindShot || kind == KindBlast) && _immuneFrom.TryGetValue(attackerId, out float until) && Time.unscaledTime < until)
                return;

            float scaledHp = rawHp * (_session.PvpDamagePercent / 100f);
            if (kind != KindBeam && kind != KindRail && IsParryingTowards(at, ParryWindow))
            {
                PvpParriesTriggered++;
                nm.Parry(null, "");
                SendParriedBack(attackerId, scaledHp, GetMyEyes(), -push, 1);
                return;
            }

            ApplyLocalPvpDamage(nm, scaledHp, kind, push, attackerId);
        }

        private void OnPvpParriedReceived(byte fromPeer, NetReader r)
        {
            byte targetId = r.ReadByte();
            byte parrierId = r.ReadByte();
            float hp = r.ReadFloat();
            Vector3 at = r.ReadVector3();
            Vector3 push = r.ReadVector3();
            byte chain = r.ReadByte();

            if (_session.IsHost && targetId != 0)
            {
                _session.SendPacket(targetId, PacketType.PvpParried, DeliveryChannel.ReliableUnordered, w =>
                {
                    w.WriteByte(targetId);
                    w.WriteByte(parrierId);
                    w.WriteFloat(hp);
                    w.WriteVector3(at);
                    w.WriteVector3(push);
                    w.WriteByte(chain);
                });
                return;
            }
            if (targetId != _session.LocalPlayerId || !IsPvpOn || hp <= 0f) return;

            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm == null || nm.dead) return;

            if (chain >= 2)
            {
                SpawnUltraParryBoom(at, chain, isMine: false);
            }
            if (IsParryingTowards(at, UltraParryWindow))
            {
                TriggerUltraParryBack(nm, parrierId, hp, push, chain + 1);
                return;
            }
            ApplyLocalPvpDamage(nm, hp, KindBeam, push, parrierId);
        }

        private void OnPvpShotParriedReceived(byte fromPeer, NetReader r)
        {
            byte targetId = r.ReadByte();
            byte parrierId = r.ReadByte();
            float backDmg = r.ReadFloat();
            Vector3 at = r.ReadVector3();
            Vector3 push = r.ReadVector3();
            int count = r.ReadByte();
            uint[] ids = new uint[count];
            for (int i = 0; i < count; i++) ids[i] = r.ReadUInt();

            if (_session.IsHost && targetId != 0)
            {
                _session.SendPacket(targetId, PacketType.PvpShotParried, DeliveryChannel.ReliableUnordered, w =>
                {
                    w.WriteByte(targetId);
                    w.WriteByte(parrierId);
                    w.WriteFloat(backDmg);
                    w.WriteVector3(at);
                    w.WriteVector3(push);
                    w.WriteByte((byte)count);
                    for (int i = 0; i < count; i++) w.WriteUInt(ids[i]);
                });
                return;
            }
            if (targetId != _session.LocalPlayerId) return;

            for (int i = 0; i < ids.Length; i++)
            {
                MpRuntime.Instance?.Weapons?.CancelLocalProjectile(ids[i]);
            }

            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm == null || nm.dead || !IsPvpOn || backDmg <= 0f) return;

            if (IsParryingTowards(at, UltraParryWindow))
            {
                TriggerUltraParryBack(nm, parrierId, backDmg, push, 2);
                return;
            }
            ApplyLocalPvpDamage(nm, backDmg, KindBeam, push, parrierId);
        }

        private void ApplyLocalPvpDamage(NewMovement nm, float hp, byte kind, Vector3 push, byte attackerId)
        {
            int damage = Mathf.Clamp(Mathf.RoundToInt(hp), 1, 500);
            PvpHitsReceived++;
            LastPvpDamageReceived = damage;
            InPvpTakeDamage = true;
            CurrentHitByPeer = attackerId;
            try
            {
                nm.GetHurt(damage, true, 1f, kind == KindBlast);
            }
            finally
            {
                InPvpTakeDamage = false;
                CurrentHitByPeer = 255;
            }
            if (nm.rb != null && push.sqrMagnitude > 0.01f)
            {
                Vector3 v = push + (kind == KindBlast ? Vector3.up * (push.magnitude * 0.5f) : Vector3.zero);
                nm.rb.velocity += v;
            }
        }

        private void SendParriedBack(byte targetPeer, float hp, Vector3 at, Vector3 push, byte chain)
        {
            byte myId = _session.LocalPlayerId;
            if (_session.IsHost)
            {
                _session.SendPacket(targetPeer, PacketType.PvpParried, DeliveryChannel.ReliableUnordered, w =>
                {
                    w.WriteByte(targetPeer);
                    w.WriteByte(myId);
                    w.WriteFloat(hp);
                    w.WriteVector3(at);
                    w.WriteVector3(push);
                    w.WriteByte(chain);
                });
            }
            else
            {
                _session.SendToHost(PacketType.PvpParried, DeliveryChannel.ReliableUnordered, w =>
                {
                    w.WriteByte(targetPeer);
                    w.WriteByte(myId);
                    w.WriteFloat(hp);
                    w.WriteVector3(at);
                    w.WriteVector3(push);
                    w.WriteByte(chain);
                });
            }
        }

        private void TriggerUltraParryBack(NewMovement nm, byte targetPeer, float hp, Vector3 push, int chain)
        {
            PvpParriesTriggered++;
            nm.Parry(null, "");
            CameraController cc = MonoSingleton<CameraController>.Instance;
            Vector3 blastAt = cc != null ? cc.transform.position + cc.transform.forward * 5.0f : GetMyEyes();
            SpawnUltraParryBoom(blastAt, chain, isMine: true);

            float harder = Mathf.Min(hp * 1.5f, 250f);
            Vector3 back = -push * 1.25f;
            byte depth = (byte)Mathf.Min(chain, 255);
            SendParriedBack(targetPeer, harder, blastAt, back, depth);

            string otherName = _session.Players.TryGetValue(targetPeer, out PlayerInfo pi) ? pi.Name : $"P{targetPeer}";
            MpRuntime.Instance?.UI?.AddSystemMessage($"ULTRAPARRY x{chain - 1}! Parried {otherName}!");
        }

        private void SpawnUltraParryBoom(Vector3 at, int chain, bool isMine)
        {
            int deep = Mathf.Max(1, chain - 1);
            try
            {
                GameObject prefab = DefaultReferenceManager.Instance != null ? DefaultReferenceManager.Instance.superExplosion : null;
                if (prefab != null)
                {
                    using (SyncScope.EnterRemote())
                    {
                        GameObject go = UnityEngine.Object.Instantiate(prefab, at, Quaternion.identity);
                        go.AddComponent<RemoteSyncedExplosion>();
                        float scale = Mathf.Min(1.5f + 0.5f * deep, 4f);
                        go.transform.localScale *= scale;
                        foreach (Explosion e in go.GetComponentsInChildren<Explosion>(true))
                        {
                            if (e == null) continue;
                            e.harmless = true;
                            e.damage = 0;
                            e.enemyDamageMultiplier = 0f;
                            e.sourceWeapon = null;
                            e.explosionChunk = null;
                            e.maxSize *= scale;
                        }
                        foreach (Light l in go.GetComponentsInChildren<Light>(true))
                        {
                            if (l != null) l.shadows = LightShadows.None;
                        }
                    }
                }
            }
            catch { }

            if (!isMine) return;
            try { MonoSingleton<CameraController>.Instance?.CameraShake(1.5f + 0.5f * deep); } catch { }
            try
            {
                StyleHUD sh = MonoSingleton<StyleHUD>.Instance;
                if (sh != null)
                {
                    if (_registeredUltraParryStyleOn != sh)
                    {
                        _registeredUltraParryStyleOn = sh;
                        try { sh.RegisterStyleItem(UltraParryStyleId, "<color=#ff2020>ULTRA</color>PARRY"); } catch { }
                    }
                    sh.AddPoints(2500 * deep, UltraParryStyleId, null, null, -1, "", deep > 1 ? $" x{deep}" : "");
                }
            }
            catch { }
        }

        public void OnLocalPunchActive()
        {
            _punchedAt = Time.unscaledTime;
            if (!IsPvpOn) return;
            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            CameraController cc = MonoSingleton<CameraController>.Instance;
            if (nm == null || nm.dead || cc == null) return;

            _punchedBuf.Clear();
            MpRuntime.Instance?.Weapons?.TakeNearRemoteProjectiles(cc.transform.position, cc.transform.forward, PunchProjectileReach, _punchedBuf);
            if (_punchedBuf.Count == 0) return;

            PvpParriesTriggered++;
            nm.Parry(null, "");
            _parryByOwner.Clear();
            for (int i = 0; i < _punchedBuf.Count; i++)
            {
                var item = _punchedBuf[i];
                if (!_parryByOwner.TryGetValue(item.Owner, out var entry))
                {
                    entry = (new List<uint>(8), 0f);
                }
                entry.Ids.Add(item.Id);
                entry.Back += BackDamageForProjectile(item.Name);
                _parryByOwner[item.Owner] = entry;
            }

            byte myId = _session.LocalPlayerId;
            Vector3 eyes = cc.transform.position;
            Vector3 dirPush = cc.transform.forward * 12f;
            float scale = _session.PvpDamagePercent / 100f;

            foreach (var kv in _parryByOwner)
            {
                byte owner = kv.Key;
                List<uint> ids = kv.Value.Ids;
                float back = Mathf.Min(kv.Value.Back, 60f) * scale;
                _immuneFrom[owner] = Time.unscaledTime + 0.6f;
                int sendCount = Mathf.Min(ids.Count, 32);

                if (_session.IsHost)
                {
                    _session.SendPacket(owner, PacketType.PvpShotParried, DeliveryChannel.ReliableUnordered, w =>
                    {
                        w.WriteByte(owner);
                        w.WriteByte(myId);
                        w.WriteFloat(back);
                        w.WriteVector3(eyes);
                        w.WriteVector3(dirPush);
                        w.WriteByte((byte)sendCount);
                        for (int i = 0; i < sendCount; i++) w.WriteUInt(ids[i]);
                    });
                }
                else
                {
                    _session.SendToHost(PacketType.PvpShotParried, DeliveryChannel.ReliableUnordered, w =>
                    {
                        w.WriteByte(owner);
                        w.WriteByte(myId);
                        w.WriteFloat(back);
                        w.WriteVector3(eyes);
                        w.WriteVector3(dirPush);
                        w.WriteByte((byte)sendCount);
                        for (int i = 0; i < sendCount; i++) w.WriteUInt(ids[i]);
                    });
                }
            }
        }

        private static float BackDamageForProjectile(string name)
        {
            if (string.IsNullOrEmpty(name)) return 10f;
            if (name.IndexOf("Rocket", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Grenade", StringComparison.OrdinalIgnoreCase) >= 0) return 35f;
            if (name.IndexOf("Cannonball", StringComparison.OrdinalIgnoreCase) >= 0) return 30f;
            if (name.IndexOf("Harpoon", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Drill", StringComparison.OrdinalIgnoreCase) >= 0) return 20f;
            if (name.StartsWith("NailAlt", StringComparison.Ordinal) || name.IndexOf("Saw", StringComparison.OrdinalIgnoreCase) >= 0) return 12f;
            if (name.StartsWith("Nail", StringComparison.Ordinal)) return 3f;
            if (name.IndexOf("Projectile", StringComparison.OrdinalIgnoreCase) >= 0) return 4f;
            return 10f;
        }

        private bool IsParryingTowards(Vector3 from, float window)
        {
            if (Time.unscaledTime - _punchedAt > window) return false;
            CameraController cc = MonoSingleton<CameraController>.Instance;
            if (cc == null) return false;
            Vector3 to = from - cc.transform.position;
            return to.sqrMagnitude < 0.01f || Vector3.Dot(cc.transform.forward, to.normalized) > 0.25f;
        }

        private static Vector3 GetMyEyes()
        {
            CameraController cc = MonoSingleton<CameraController>.Instance;
            if (cc != null) return cc.transform.position;
            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            return nm != null ? nm.transform.position : Vector3.zero;
        }

        public void RecordLocalBleed(float amount, Vector3 at, byte attackerPeer)
        {
            if (!_session.IsConnected || amount <= 0f) return;
            _bledAmount += amount;
            _bledWhere = at;
            if (attackerPeer != 255) _bledBy = attackerPeer;
        }

        private void FlushPendingBlood()
        {
            if (_bledAmount <= 0f || Time.unscaledTime - _bledAt < 0.12f) return;
            _bledAt = Time.unscaledTime;
            float amt = _bledAmount;
            Vector3 at = _bledWhere;
            byte by = _bledBy;
            _bledAmount = 0f;
            _bledBy = 255;
            if (!_session.IsConnected) return;

            byte myId = _session.LocalPlayerId;
            _session.Broadcast(PacketType.PlayerBled, DeliveryChannel.Unreliable, w =>
            {
                w.WriteByte(myId);
                w.WriteFloat(amt);
                w.WriteVector3(at);
                w.WriteByte(by);
            });
        }

        private void OnPlayerBledReceived(byte fromPeer, NetReader r)
        {
            byte playerId = r.ReadByte();
            float amt = r.ReadFloat();
            Vector3 at = r.ReadVector3();
            byte by = r.ReadByte();

            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.PlayerBled, DeliveryChannel.Unreliable, w =>
                {
                    w.WriteByte(playerId);
                    w.WriteFloat(amt);
                    w.WriteVector3(at);
                    w.WriteByte(by);
                }, fromPeer);
            }

            if (playerId == _session.LocalPlayerId) return;
            if (by != 255 && by == _session.LocalPlayerId) return; // Already spilled locally on our hit
            if (Plugin.ModCfg != null && !Plugin.ModCfg.TeammateBlood.Value) return;

            EnemyIdentifier eid = null;
            if (_targets.TryGetValue(playerId, out PvpTarget t) && t.Root != null && t.Root.activeInHierarchy)
            {
                at = t.Body.position;
                eid = t.Eid;
            }
            else if (MpRuntime.Instance?.Players != null && MpRuntime.Instance.Players.Avatars.TryGetValue(playerId, out RemotePlayerAvatar av) && av != null)
            {
                at = av.transform.position;
            }

            BloodsplatterManager bsm = MonoSingleton<BloodsplatterManager>.Instance;
            if (bsm == null) return;
            try
            {
                int splashes = amt >= 30f ? 2 : 1;
                for (int i = 0; i < splashes; i++)
                {
                    GameObject gore = bsm.GetGore(amt >= 10f ? GoreType.Limb : GoreType.Small, false, false, false, eid, false);
                    if (gore == null) continue;
                    gore.transform.position = at + UnityEngine.Random.insideUnitSphere * 0.35f;
                    if (eid != null)
                    {
                        GoreZone gz = eid.GetGoreZone();
                        if (gz != null && gz.goreZone != null) gore.transform.SetParent(gz.goreZone, true);
                    }
                    Bloodsplatter sp = gore.GetComponent<Bloodsplatter>();
                    if (sp != null) sp.GetReady();
                }
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(Punch), "ActiveStart")]
    internal static class Patch_Punch_ActiveStart_Pvp
    {
        private static void Postfix()
        {
            MpRuntime.Instance?.Pvp?.OnLocalPunchActive();
        }
    }

    [HarmonyPatch(typeof(NewMovement), nameof(NewMovement.GetHurt))]
    internal static class Patch_NewMovement_GetHurt_Bleed
    {
        private static void Prefix(NewMovement __instance)
        {
            PvpSyncManager.LocalHpBeforeHurt = __instance != null ? __instance.hp : 0;
        }

        private static void Postfix(NewMovement __instance)
        {
            if (__instance == null || MpRuntime.Instance?.Pvp == null) return;
            int lost = PvpSyncManager.LocalHpBeforeHurt - __instance.hp;
            if (lost > 0)
            {
                MpRuntime.Instance.Pvp.RecordLocalBleed(lost, __instance.transform.position, PvpSyncManager.CurrentHitByPeer);
            }
        }
    }
}
