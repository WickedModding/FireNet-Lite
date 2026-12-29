using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using UltrakillFullMP.Core;
using ULTRAKILL.Enemy;
using ULTRAKILL.Portal;
using UnityEngine;

namespace UltrakillFullMP.Sync.Players
{
    public struct PlayerPoseSnapshot
    {
        public double ServerTime;
        public Vector3 Position;
        public Vector3 Velocity;
        public Quaternion BodyRotation;
        public float LookYaw;
        public float LookPitch;
        public Vector3 GravityDir;
        public int Hp;
        public float AntiHp;
        public byte Flags;
        public byte WeaponSlot;
        public byte WeaponVar;
        public bool AltWeapon;
        public bool Slam;
        public bool Spinning;
    }

    public static class PlayerFlags
    {
        public const byte Grounded = 1 << 0;
        public const byte Sliding = 1 << 1;
        public const byte Dashing = 1 << 2;
        public const byte Dead = 1 << 3;
        public const byte Platformer = 1 << 4;
        public const byte Whiplash = 1 << 5;
        public const byte DualWield = 1 << 6;
        public const byte AltWeapon = 1 << 7;
    }

    public sealed class RemotePlayerAvatar : MonoBehaviour, ITarget
    {
        public byte PeerId;
        public string PlayerName = "Player";
        public Color32 WingColor = new Color32(0, 212, 255, 255);
        public byte SkinPreset;
        public Color32 BodyColor = new Color32(43, 90, 168, 255);
        public string SceneName = "";
        public int Hp = 100;
        public float AntiHp;
        public byte Flags;
        public byte WeaponSlot = V1BodyRig.WeaponNone;
        public byte WeaponVar = 255;
        public bool AltWeapon;
        public bool Slam;
        public bool Spinning;
        public bool IsDead => (Flags & PlayerFlags.Dead) != 0;
        public bool IsPlatformer => (Flags & PlayerFlags.Platformer) != 0;
        public bool HasPlatformerRig => _platformerRig != null && _platformerRig.Root != null;
        public PlatformerBodyRig PlatformerRig => _platformerRig;
        public bool HasRealV1Model => _v1Rig != null && _v1Rig.Root != null;
        public bool IsTargetTrackerRegistered { get; private set; }
        public bool HasPortalAwareRenderer { get; private set; }
        public Vector3 LastReceivedPosition { get; private set; }
        public int PoseCountReceived { get; private set; }
        public Vector3 InitialPosition { get; private set; }
        public bool HasInitialPosition { get; private set; }
        public bool HasMovedSinceSpawn => HasInitialPosition && Vector3.Distance(InitialPosition, LastReceivedPosition) > 0.35f;
        public float MaxFrameJumpMeters { get; private set; }
        public int JitterReversals { get; private set; }

        public void ResetJitterMetrics()
        {
            MaxFrameJumpMeters = 0f;
            JitterReversals = 0;
            _lastLargeStepTime = -10f;
            _lastStepDir = Vector3.zero;
        }

        private readonly PlayerPoseSnapshot[] _ring = new PlayerPoseSnapshot[16];
        private int _ringHead;
        private int _ringCount;
        private bool _hasPlayoutClock;
        private double _playoutTime;
        private Vector3 _smoothedPos;
        private bool _hasSmoothedPos;
        private Vector3 _lastStepDir;
        private float _lastLargeStepTime = -10f;

        private Transform _visualRoot;
        private V1BodyRig _v1Rig;
        private PlatformerBodyRig _platformerRig;
        private GameObject _fallbackRig;
        private float _nextV1RetryTime;
        private float _nextPlatformerRetryTime;
        private bool _wasPlatformerMode;
        private bool _wasGrounded = true;
        private float _lastJumpMoveAt = -100f;
        private float _lastLandMoveAt = -100f;
        private float _lastShotFlashAt = -100f;

        private Transform _head;
        private Transform _leftArm;
        private Transform _rightArm;
        private Transform _leftLeg;
        private Transform _rightLeg;
        private Transform _gunIndicator;
        private readonly List<Renderer> _wingRenderers = new List<Renderer>(8);
        private readonly List<Renderer> _bodyRenderers = new List<Renderer>(8);
        private LineRenderer _whiplashLine;
        private MaterialPropertyBlock _whiplashPropBlock;
        private GameObject _whiplashHookHead;
        private bool _whiplashNativeCloned;
        private Vector3 _whiplashTarget;
        private Vector3 _whiplashShownTarget;
        private bool _whiplashHasShownTarget;
        private float _whiplashThrowWarp;
        private bool _whiplashActive;
        private Transform _nameplateTr;
        private TextMesh _nameText;
        private Transform _hpBarFill;
        private Transform _heldItemTr;
        private float _walkPhase;
        private Vector3 _cachedPos;
        private Vector3 _cachedHeadPos;
        private Vector3 _cachedVel;
        private Quaternion _cachedRot = Quaternion.identity;
        private Quaternion _cachedLookRot = Quaternion.identity;
        private Vector3 _lookDir = Vector3.forward;
        public bool IsFirstPersonSpectated { get; private set; }
        public Quaternion CurrentBodyRotation => _cachedRot;
        public Quaternion CurrentLookRotation => _cachedLookRot;

        public void SetFirstPersonSpectated(bool active)
        {
            if (IsFirstPersonSpectated == active) return;
            IsFirstPersonSpectated = active;
            if (_visualRoot != null)
            {
                _visualRoot.gameObject.SetActive(!active && !IsDead);
            }
            if (_nameplateTr != null && active)
            {
                _nameplateTr.gameObject.SetActive(false);
            }
        }
        private Rigidbody _rb;
        private CancellationTokenSource _targetCts;
        private Material _bodyMat;
        private Material _accentMat;
        private Material _wingMat;
        private Material _visorMat;
        private Material _hpMat;
        private EnemyTarget _cachedEnemyTarget;
        private Camera _cachedCam;
        private bool _lastNameplateDead;
        private string _lastNameplateName;
        private readonly Dictionary<int, float> _pvpHitProjectileCooldowns = new Dictionary<int, float>(16);

        // ITarget implementation for Fraud/Revamp TargetTracker
        public int Id => 900000 + PeerId;
        public TargetType Type => TargetType.PLAYER;
        public EnemyIdentifier EID => null;
        public GameObject GameObject => gameObject;
        public Rigidbody Rigidbody => _rb;
        public Transform Transform => transform;
        public Vector3 Position => _cachedPos;
        public Vector3 HeadPosition => _cachedHeadPos;

        public EnemyTarget AsEnemyTarget
        {
            get
            {
                if (_cachedEnemyTarget == null)
                {
                    _cachedEnemyTarget = new EnemyTarget(transform)
                    {
                        isPlayer = true,
                        rigidbody = _rb
                    };
                }
                return _cachedEnemyTarget;
            }
        }

        public void SetData(ref TargetData data)
        {
            data.position = _cachedPos;
            data.headPosition = _cachedHeadPos;
            data.realPosition = _cachedPos;
            data.realHeadPosition = _cachedHeadPos;
            data.velocity = _cachedVel;
            data.rotation = _cachedRot;
        }

        public void UpdateCachedTransformData()
        {
            _cachedPos = transform.position;
            _cachedHeadPos = _head != null ? _head.position : _cachedPos + transform.up * 1.4f;
            _cachedRot = transform.rotation;
        }

        public void Initialize(byte peerId, string playerName, Color32 wingColor, byte skinPreset = 0, Color32? bodyColor = null)
        {
            PeerId = peerId;
            PlayerName = string.IsNullOrEmpty(playerName) ? $"P{peerId}" : playerName;
            WingColor = wingColor;
            SkinPreset = skinPreset;
            BodyColor = bodyColor ?? V1Skins.ColorPalette[0];

            gameObject.name = $"UKMP_RemotePlayer_{peerId}_{PlayerName}";
            gameObject.tag = "Untagged"; // Keep distinct from local Player tag for solo triggers!
            gameObject.layer = 15; // Player-ignore-self layer

            _rb = gameObject.AddComponent<Rigidbody>();
            _rb.isKinematic = true;
            _rb.useGravity = false;

            CapsuleCollider col = gameObject.AddComponent<CapsuleCollider>();
            col.isTrigger = true;
            col.height = 3.2f;
            col.radius = 0.6f;
            col.center = new Vector3(0f, 0f, 0f);

            BuildRig();
            ApplyAppearance(PlayerName, WingColor, SkinPreset, BodyColor);
            TryRegisterPortalAndTargetSystems();
        }

        private void OnTriggerEnter(Collider other)
        {
            // All player projectiles (Shotgun pellets, Nails, Sawblades, Rockets, Cannonballs, Harpoons, Chainsaws)
            // are swept accurately in WeaponSyncManager.ProcessLocalProjectilePvp to avoid Layer 14/15 misses and double hits.
        }

        private Material MakeMat(Color color, Color? emission = null)
        {
            Shader sh = null;
            if (DefaultReferenceManager.Instance != null && DefaultReferenceManager.Instance.masterShader != null)
                sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            Material m = new Material(sh);
            m.color = color;
            if (emission.HasValue && m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
            }
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.35f);
            return m;
        }

        private GameObject CreatePart(string name, PrimitiveType type, Transform parent, Vector3 localPos, Vector3 localScale, Material mat, bool isWing = false)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            Collider c = go.GetComponent<Collider>();
            if (c != null) Destroy(c);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            Renderer r = go.GetComponent<Renderer>();
            if (r != null)
            {
                r.material = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (isWing) _wingRenderers.Add(r);
                else _bodyRenderers.Add(r);
            }
            return go;
        }

        private void BuildRig()
        {
            _bodyMat = MakeMat(new Color(0.11f, 0.22f, 0.42f));
            _accentMat = MakeMat(new Color(0.08f, 0.10f, 0.14f));
            _wingMat = MakeMat(WingColor, ((Color)WingColor) * 1.8f);
            _visorMat = MakeMat(new Color(1f, 0.9f, 0.2f), new Color(1f, 0.85f, 0.1f) * 2.2f);
            _hpMat = MakeMat(new Color(0.1f, 1f, 0.35f), new Color(0.1f, 0.8f, 0.2f));

            GameObject vis = new GameObject("VisualRig");
            vis.transform.SetParent(transform, false);
            _visualRoot = vis.transform;

            _v1Rig = V1BodyRig.TryCreate(transform, WingColor, (V1SkinPreset)SkinPreset, BodyColor);
            if (_v1Rig != null && _v1Rig.Root != null)
            {
                _v1Rig.Root.transform.SetParent(_visualRoot, false);
                _v1Rig.Root.transform.localPosition = Vector3.zero;
                _v1Rig.Root.transform.localRotation = Quaternion.identity;
            }
            else
            {
                BuildFallbackRig();
                _nextV1RetryTime = Time.realtimeSinceStartup + 0.5f;
            }

            // Whiplash rope (upgraded lazily to ULTRAKILL's authentic HookArm chain material + 3D spearhead!)
            GameObject wl = new GameObject("WhiplashLine");
            wl.transform.SetParent(transform, false);
            wl.AddComponent<PortalAwareRendererIgnore>();
            _whiplashLine = wl.AddComponent<LineRenderer>();
            _whiplashLine.positionCount = 8;
            _whiplashLine.useWorldSpace = true;
            _whiplashLine.startWidth = 0.14f;
            _whiplashLine.endWidth = 0.10f;
            _whiplashLine.material = new Material(Shader.Find("Sprites/Default"));
            _whiplashLine.startColor = new Color(0.28f, 0.92f, 0.42f, 1f);
            _whiplashLine.endColor = new Color(0.55f, 1f, 0.65f, 1f);
            _whiplashLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _whiplashLine.receiveShadows = false;
            _whiplashLine.enabled = false;
            _whiplashPropBlock = new MaterialPropertyBlock();

            // Nameplate + HP bar (ignored by portal clone)
            GameObject np = new GameObject("Nameplate");
            np.transform.SetParent(transform, false);
            np.transform.localPosition = new Vector3(0f, 1.85f, 0f);
            np.AddComponent<PortalAwareRendererIgnore>();
            _nameplateTr = np.transform;

            _nameText = np.AddComponent<TextMesh>();
            _nameText.text = PlayerName;
            _nameText.characterSize = 0.14f;
            _nameText.fontSize = 48;
            _nameText.alignment = TextAlignment.Center;
            _nameText.anchor = TextAnchor.MiddleCenter;
            _nameText.color = WingColor;

            GameObject hpFill = GameObject.CreatePrimitive(PrimitiveType.Cube);
            hpFill.name = "HPBar";
            Destroy(hpFill.GetComponent<Collider>());
            hpFill.transform.SetParent(np.transform, false);
            hpFill.transform.localPosition = new Vector3(0f, -0.28f, 0f);
            hpFill.transform.localScale = new Vector3(1.2f, 0.12f, 0.04f);
            hpFill.GetComponent<Renderer>().material = _hpMat;
            _hpBarFill = hpFill.transform;
        }

        private void BuildFallbackRig()
        {
            if (_fallbackRig != null) return;
            _fallbackRig = new GameObject("FallbackRig");
            _fallbackRig.transform.SetParent(_visualRoot, false);

            CreatePart("Torso", PrimitiveType.Cube, _fallbackRig.transform, new Vector3(0f, 0.25f, 0f), new Vector3(0.75f, 0.95f, 0.46f), _bodyMat);
            CreatePart("ChestPlate", PrimitiveType.Cube, _fallbackRig.transform, new Vector3(0f, 0.42f, 0.2f), new Vector3(0.62f, 0.45f, 0.16f), _accentMat);
            CreatePart("Pelvis", PrimitiveType.Cube, _fallbackRig.transform, new Vector3(0f, -0.35f, 0f), new Vector3(0.55f, 0.30f, 0.36f), _accentMat);

            GameObject headGo = new GameObject("Head");
            headGo.transform.SetParent(_fallbackRig.transform, false);
            headGo.transform.localPosition = new Vector3(0f, 1.05f, 0f);
            _head = headGo.transform;
            CreatePart("HeadBox", PrimitiveType.Cube, _head, Vector3.zero, new Vector3(0.46f, 0.44f, 0.56f), _bodyMat);
            CreatePart("VisorLens", PrimitiveType.Cylinder, _head, new Vector3(0f, 0.02f, 0.28f), new Vector3(0.28f, 0.07f, 0.28f), _visorMat)
                .transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

            GameObject la = new GameObject("LeftArm");
            la.transform.SetParent(_fallbackRig.transform, false);
            la.transform.localPosition = new Vector3(-0.54f, 0.58f, 0f);
            _leftArm = la.transform;
            CreatePart("LA_Mesh", PrimitiveType.Cube, _leftArm, new Vector3(0f, -0.45f, 0.05f), new Vector3(0.24f, 0.92f, 0.24f), _bodyMat);

            GameObject ra = new GameObject("RightArm");
            ra.transform.SetParent(_fallbackRig.transform, false);
            ra.transform.localPosition = new Vector3(0.54f, 0.58f, 0f);
            _rightArm = ra.transform;
            CreatePart("RA_Mesh", PrimitiveType.Cube, _rightArm, new Vector3(0f, -0.35f, 0.25f), new Vector3(0.24f, 0.26f, 0.85f), _bodyMat);
            _gunIndicator = CreatePart("GunIndicator", PrimitiveType.Cube, _rightArm, new Vector3(0f, -0.32f, 0.78f), new Vector3(0.16f, 0.20f, 0.52f), _wingMat).transform;

            GameObject ll = new GameObject("LeftLeg");
            ll.transform.SetParent(_fallbackRig.transform, false);
            ll.transform.localPosition = new Vector3(-0.22f, -0.48f, 0f);
            _leftLeg = ll.transform;
            CreatePart("LL_Mesh", PrimitiveType.Cube, _leftLeg, new Vector3(0f, -0.58f, 0f), new Vector3(0.26f, 1.15f, 0.28f), _accentMat);

            GameObject rl = new GameObject("RightLeg");
            rl.transform.SetParent(_fallbackRig.transform, false);
            rl.transform.localPosition = new Vector3(0.22f, -0.48f, 0f);
            _rightLeg = rl.transform;
            CreatePart("RL_Mesh", PrimitiveType.Cube, _rightLeg, new Vector3(0f, -0.58f, 0f), new Vector3(0.26f, 1.15f, 0.28f), _accentMat);
        }

        private void TryUpgradeToRealV1()
        {
            if (_v1Rig != null || Time.realtimeSinceStartup < _nextV1RetryTime) return;
            _nextV1RetryTime = Time.realtimeSinceStartup + 0.5f;
            V1BodyRig created = V1BodyRig.TryCreate(transform, WingColor, (V1SkinPreset)SkinPreset, BodyColor);
            if (created == null || created.Root == null) return;

            _v1Rig = created;
            _v1Rig.Root.transform.SetParent(_visualRoot, false);
            _v1Rig.Root.transform.localPosition = Vector3.zero;
            _v1Rig.Root.transform.localRotation = Quaternion.identity;
            if (_heldItemTr != null)
            {
                _heldItemTr.SetParent(GetHeldItemSocket(), false);
                _heldItemTr.localPosition = new Vector3(0f, -0.35f, 0.2f);
                _heldItemTr.localRotation = Quaternion.identity;
            }
            if (_visualRoot != null)
            {
                _visualRoot.localPosition = Vector3.zero;
                _visualRoot.localRotation = Quaternion.identity;
            }

            if (_fallbackRig != null)
            {
                Destroy(_fallbackRig);
                _fallbackRig = null;
                _head = null;
                _leftArm = null;
                _rightArm = null;
                _leftLeg = null;
                _rightLeg = null;
                _gunIndicator = null;
                _wingRenderers.Clear();
                _bodyRenderers.Clear();
            }

            // Refresh PortalAwareRenderer so Layer 8 portals clone the real V1 mesh
            if (_visualRoot != null)
            {
                PortalAwareRenderer oldPar = _visualRoot.gameObject.GetComponent<PortalAwareRenderer>();
                if (oldPar != null)
                {
                    Destroy(oldPar);
                    HasPortalAwareRenderer = false;
                }
            }
            TryRegisterPortalAndTargetSystems();
        }

        private void TryEnsurePlatformerRig()
        {
            if (_platformerRig != null || Time.realtimeSinceStartup < _nextPlatformerRetryTime) return;
            if (!string.IsNullOrEmpty(SceneName) && SceneName != UltrakillFullMP.Net.SessionManager.GetSafeSceneName()) return;
            _nextPlatformerRetryTime = Time.realtimeSinceStartup + 0.3f;
            PlatformerBodyRig created = PlatformerBodyRig.TryCreate(transform, WingColor, (V1SkinPreset)SkinPreset, BodyColor);
            if (created == null || created.Root == null) return;
            _platformerRig = created;
            _platformerRig.Root.transform.SetParent(_visualRoot, false);
            _platformerRig.Root.transform.localPosition = Vector3.zero;
            _platformerRig.Root.transform.localRotation = Quaternion.identity;
            _platformerRig.Root.SetActive(IsPlatformer);
        }

        public void PlayPlatformerEffect(PlatformerFxOp op, Vector3 dir, byte extraHits)
        {
            _platformerRig?.PlayEffect(op, dir, extraHits);
        }

        public void PlayV1Move(byte moveKind, float value, bool heard = true)
        {
            float now = Time.unscaledTime;
            if (moveKind == V1BodyRig.MoveJump) _lastJumpMoveAt = now;
            else if (moveKind == V1BodyRig.MoveLand) _lastLandMoveAt = now;
            else if (moveKind == V1BodyRig.MoveShoot) _lastShotFlashAt = now;
            _v1Rig?.Move(moveKind, value, heard);
        }

        public void TriggerRemoteShotFallback()
        {
            float now = Time.unscaledTime;
            if (now - _lastShotFlashAt < 0.08f) return;
            _lastShotFlashAt = now;
            if (_v1Rig != null && !_v1Rig.HeardMoves)
            {
                _v1Rig.Shoot(1f);
            }
        }

        public Transform GetHeldItemSocket()
        {
            if (IsPlatformer && _platformerRig != null && _platformerRig.Holder != null) return _platformerRig.Holder;
            if (_v1Rig != null && _v1Rig.LeftArm != null) return _v1Rig.LeftArm;
            if (_leftArm != null) return _leftArm;
            return transform;
        }

        public void AttachHeldItem(ItemIdentifier item)
        {
            if (item == null) return;
            _heldItemTr = item.transform;
            item.pickedUp = true;
            item.ipz = null;
            Rigidbody[] rbs = item.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < rbs.Length; i++)
            {
                if (rbs[i] != null) rbs[i].isKinematic = true;
            }
            Collider[] cols = item.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null) cols[i].enabled = false;
            }
            Transform[] trs = item.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < trs.Length; i++)
            {
                if (trs[i] != null) trs[i].gameObject.layer = 0;
            }
            item.transform.SetParent(GetHeldItemSocket(), false);
            item.transform.localPosition = new Vector3(0f, -0.35f, 0.2f);
            item.transform.localRotation = Quaternion.identity;
            Vector3 baseScale = item.putDownScale.sqrMagnitude > 0.001f ? item.putDownScale : Vector3.one;
            item.transform.localScale = baseScale * 0.7f;
            item.gameObject.SetActive(true);
        }

        public void DetachHeldItem(ItemIdentifier item)
        {
            if (item != null && _heldItemTr == item.transform)
                _heldItemTr = null;
            else if (item == null)
                _heldItemTr = null;
        }

        public void ApplyAppearance(string name, Color32 wingColor, byte skinPreset = 0, Color32? bodyColor = null)
        {
            PlayerName = string.IsNullOrEmpty(name) ? $"P{PeerId}" : name;
            WingColor = wingColor;
            SkinPreset = skinPreset;
            if (bodyColor.HasValue) BodyColor = bodyColor.Value;
            if (_nameText != null)
            {
                _nameText.text = PlayerName;
                _nameText.color = wingColor;
            }
            if (_bodyMat != null)
            {
                _bodyMat.color = BodyColor;
            }
            if (_wingMat != null)
            {
                _wingMat.color = wingColor;
                if (_wingMat.HasProperty("_EmissionColor"))
                {
                    _wingMat.SetColor("_EmissionColor", ((Color)wingColor) * 1.8f);
                }
            }
            _v1Rig?.ApplySkin((V1SkinPreset)SkinPreset, BodyColor, WingColor);
            _platformerRig?.ApplySkin((V1SkinPreset)SkinPreset, BodyColor, WingColor);
        }

        public void TryRegisterPortalAndTargetSystems()
        {
            try
            {
                if (PortalManagerV2.TryGetInstance(out PortalManagerV2 pm) && pm != null)
                {
                    if (!IsTargetTrackerRegistered && pm.TargetTracker != null)
                    {
                        _targetCts?.Cancel();
                        _targetCts?.Dispose();
                        _targetCts = new CancellationTokenSource();
                        pm.TargetTracker.RegisterTarget(this, _targetCts.Token);
                        IsTargetTrackerRegistered = true;
                    }
                    if (!HasPortalAwareRenderer && _visualRoot != null)
                    {
                        PortalAwareRenderer par = _visualRoot.gameObject.GetComponent<PortalAwareRenderer>();
                        if (par == null)
                        {
                            par = _visualRoot.gameObject.AddComponent<PortalAwareRenderer>();
                            // ObjectType.Player = 2
                            var f = AccessTools.Field(typeof(PortalAwareRenderer), "objectType");
                            f?.SetValue(par, 2);
                        }
                        HasPortalAwareRenderer = par != null;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[Avatar] Portal/TargetTracker registration skipped: {ex.Message}");
            }
        }

        public void UnregisterTargetTracker()
        {
            if (_targetCts != null)
            {
                try
                {
                    _targetCts.Cancel();
                    _targetCts.Dispose();
                }
                catch { }
                _targetCts = null;
            }
            IsTargetTrackerRegistered = false;
        }

        public void PushPose(in PlayerPoseSnapshot snap)
        {
            if (_ringCount > 0)
            {
                int prevIdx = (_ringHead - 1 + _ring.Length) % _ring.Length;
                PlayerPoseSnapshot prevNewest = _ring[prevIdx];
                if (snap.ServerTime <= prevNewest.ServerTime)
                {
                    if (prevNewest.ServerTime - snap.ServerTime > 5.0)
                    {
                        _ringCount = 0;
                        _hasPlayoutClock = false;
                    }
                    else
                    {
                        return;
                    }
                }
            }

            if (!HasInitialPosition)
            {
                HasInitialPosition = true;
                InitialPosition = snap.Position;
                _smoothedPos = snap.Position;
                _hasSmoothedPos = true;
                transform.position = snap.Position;
                transform.rotation = snap.BodyRotation;
            }
            LastReceivedPosition = snap.Position;
            PoseCountReceived++;
            Hp = snap.Hp;
            AntiHp = snap.AntiHp;
            Flags = snap.Flags;
            WeaponSlot = snap.WeaponSlot;
            WeaponVar = snap.WeaponVar;
            AltWeapon = snap.AltWeapon;
            Slam = snap.Slam;
            Spinning = snap.Spinning;

            _ring[_ringHead] = snap;
            _ringHead = (_ringHead + 1) % _ring.Length;
            if (_ringCount < _ring.Length) _ringCount++;
        }

        public void SetWhiplash(bool active, Vector3 targetPoint, byte hookState = 2)
        {
            if (active && (!_whiplashActive || hookState == 1))
            {
                if (!_whiplashActive)
                {
                    _whiplashThrowWarp = 1f;
                    _whiplashHasShownTarget = false;
                }
                else if (hookState == 1 && _whiplashThrowWarp < 0.1f)
                {
                    _whiplashThrowWarp = 0.6f;
                }
            }
            else if (!active)
            {
                _whiplashThrowWarp = 0f;
                _whiplashHasShownTarget = false;
            }
            _whiplashActive = active;
            _whiplashTarget = targetPoint;
        }

        private void EnsureNativeWhiplashVisuals()
        {
            if (_whiplashNativeCloned) return;
            HookArm arm = MonoSingleton<HookArm>.Instance;
            if (arm == null) return;
            _whiplashNativeCloned = true;
            try
            {
                LineRenderer srcLr = arm.GetComponent<LineRenderer>();
                if (srcLr != null && _whiplashLine != null)
                {
                    if (srcLr.sharedMaterial != null)
                    {
                        _whiplashLine.sharedMaterial = srcLr.sharedMaterial;
                        _whiplashLine.startColor = srcLr.startColor;
                        _whiplashLine.endColor = srcLr.endColor;
                        _whiplashLine.colorGradient = srcLr.colorGradient;
                    }
                    _whiplashLine.textureMode = srcLr.textureMode;
                    _whiplashLine.widthMultiplier = Mathf.Max(0.10f, srcLr.widthMultiplier);
                    _whiplashLine.widthCurve = srcLr.widthCurve;
                }
                if (arm.hookModel != null && _whiplashHookHead == null)
                {
                    GameObject head = Instantiate(arm.hookModel, transform, false);
                    head.name = "UKMP_WhiplashSpearhead";
                    head.AddComponent<PortalAwareRendererIgnore>();
                    foreach (MonoBehaviour mb in head.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (mb != null && !(mb is PortalAwareRendererIgnore)) DestroyImmediate(mb);
                    }
                    foreach (Collider col in head.GetComponentsInChildren<Collider>(true))
                    {
                        if (col != null) DestroyImmediate(col);
                    }
                    foreach (Transform tr in head.GetComponentsInChildren<Transform>(true))
                    {
                        if (tr != null) tr.gameObject.layer = 0;
                    }
                    foreach (Renderer rd in head.GetComponentsInChildren<Renderer>(true))
                    {
                        if (rd != null)
                        {
                            rd.enabled = true;
                            rd.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        }
                    }
                    head.transform.localScale = arm.hookModel.transform.lossyScale;
                    head.SetActive(false);
                    _whiplashHookHead = head;
                }
            }
            catch { }
        }

        public void SampleAndApply(float jitterMs)
        {
            if (_ringCount == 0)
                return;

            // Find bracketing snapshots in ring buffer
            int newestIdx = (_ringHead - 1 + _ring.Length) % _ring.Length;
            int oldestIdx = (_ringHead - _ringCount + _ring.Length) % _ring.Length;

            PlayerPoseSnapshot newest = _ring[newestIdx];
            PlayerPoseSnapshot oldest = _ring[oldestIdx];

            float frameDt = Mathf.Clamp(Time.unscaledDeltaTime, 1e-4f, 0.1f);
            double targetBuffer = Mathf.Clamp(0.070f + (jitterMs * 0.0015f), 0.070f, 0.200f);
            double idealTime = newest.ServerTime - targetBuffer;
            if (!_hasPlayoutClock || Math.Abs(_playoutTime - idealTime) > 0.35)
            {
                _playoutTime = idealTime;
                _hasPlayoutClock = true;
            }
            else
            {
                float rate = Mathf.Clamp(1f + (float)((idealTime - _playoutTime) * 2.5), 0.90f, 1.12f);
                _playoutTime += frameDt * rate;
            }
            double renderServerTime = _playoutTime;

            Vector3 targetPos;
            Vector3 targetVel;
            Quaternion targetRot;
            float lookPitch;
            bool isTeleport = false;

            if (_ringCount == 1 || renderServerTime >= newest.ServerTime)
            {
                float extrap = Mathf.Clamp((float)(renderServerTime - newest.ServerTime), 0f, 0.04f);
                Vector3 cVel = Vector3.ClampMagnitude(newest.Velocity, 45f);
                targetPos = newest.Position + cVel * extrap;
                targetVel = cVel;
                targetRot = newest.BodyRotation;
                lookPitch = newest.LookPitch;
            }
            else if (renderServerTime <= oldest.ServerTime)
            {
                targetPos = oldest.Position;
                targetVel = oldest.Velocity;
                targetRot = oldest.BodyRotation;
                lookPitch = oldest.LookPitch;
            }
            else
            {
                // Walk backwards from newest to find snapA <= renderServerTime <= snapB
                PlayerPoseSnapshot a = oldest;
                PlayerPoseSnapshot b = newest;
                for (int i = 0; i < _ringCount - 1; i++)
                {
                    int idxB = (_ringHead - 1 - i + _ring.Length) % _ring.Length;
                    int idxA = (idxB - 1 + _ring.Length) % _ring.Length;
                    if (_ring[idxA].ServerTime <= renderServerTime && renderServerTime <= _ring[idxB].ServerTime)
                    {
                        a = _ring[idxA];
                        b = _ring[idxB];
                        break;
                    }
                }
                double span = b.ServerTime - a.ServerTime;
                float t = span > 0.0001 ? Mathf.Clamp01((float)((renderServerTime - a.ServerTime) / span)) : 1f;

                // Snap across Layer 8 portals or teleports (>8m in a single sample interval)
                if ((b.Position - a.Position).sqrMagnitude > 64f)
                {
                    targetPos = t < 0.5f ? a.Position : b.Position;
                    isTeleport = true;
                }
                else
                {
                    // Clamped Cubic Hermite interpolation to prevent velocity overshoot
                    Vector3 lin = Vector3.Lerp(a.Position, b.Position, t);
                    float dt = Mathf.Clamp((float)span, 0.001f, 0.25f);
                    float t2 = t * t;
                    float t3 = t2 * t;
                    float h00 = 2f * t3 - 3f * t2 + 1f;
                    float h10 = t3 - 2f * t2 + t;
                    float h01 = -2f * t3 + 3f * t2;
                    float h11 = t3 - t2;
                    Vector3 herm = h00 * a.Position + h10 * dt * a.Velocity + h01 * b.Position + h11 * dt * b.Velocity;
                    float maxOffset = Vector3.Distance(a.Position, b.Position) * 0.25f;
                    targetPos = lin + Vector3.ClampMagnitude(herm - lin, maxOffset);
                }
                targetVel = Vector3.Lerp(a.Velocity, b.Velocity, t);
                targetRot = Quaternion.Slerp(a.BodyRotation, b.BodyRotation, t);
                lookPitch = Mathf.LerpAngle(a.LookPitch, b.LookPitch, t);
            }

            if (float.IsNaN(targetPos.x) || float.IsInfinity(targetPos.x))
                return;

            if (!_hasSmoothedPos || isTeleport || Vector3.Distance(_smoothedPos, targetPos) > 6f)
            {
                _smoothedPos = targetPos;
                _hasSmoothedPos = true;
            }
            else
            {
                Vector3 prevPos = _smoothedPos;
                _smoothedPos = Vector3.Lerp(_smoothedPos, targetPos, 1f - Mathf.Exp(-25f * frameDt));
                Vector3 delta = _smoothedPos - prevPos;
                float step = delta.magnitude;
                if (step > MaxFrameJumpMeters) MaxFrameJumpMeters = step;
                if (step > 1.5f)
                {
                    Vector3 dir = delta / step;
                    float nowT = Time.unscaledTime;
                    if (nowT - _lastLargeStepTime < 0.12f && Vector3.Dot(dir, _lastStepDir) < -0.5f)
                    {
                        JitterReversals++;
                    }
                    _lastStepDir = dir;
                    _lastLargeStepTime = nowT;
                }
            }

            bool isPlatformer = IsPlatformer;
            if (isPlatformer)
            {
                TryEnsurePlatformerRig();
            }
            else
            {
                TryUpgradeToRealV1();
            }

            bool usePlatformerRig = isPlatformer && _platformerRig != null && _platformerRig.Root != null;
            if (_platformerRig != null && _platformerRig.Root != null && _platformerRig.Root.activeSelf != usePlatformerRig)
                _platformerRig.Root.SetActive(usePlatformerRig);
            if (_v1Rig != null && _v1Rig.Root != null && _v1Rig.Root.activeSelf != !usePlatformerRig)
                _v1Rig.Root.SetActive(!usePlatformerRig);
            if (_fallbackRig != null && _fallbackRig.activeSelf != (!usePlatformerRig && _v1Rig == null))
                _fallbackRig.SetActive(!usePlatformerRig && _v1Rig == null);

            if (_wasPlatformerMode != usePlatformerRig)
            {
                _wasPlatformerMode = usePlatformerRig;
                if (_heldItemTr != null)
                {
                    _heldItemTr.SetParent(GetHeldItemSocket(), false);
                    _heldItemTr.localPosition = usePlatformerRig ? Vector3.zero : new Vector3(0f, -0.35f, 0.2f);
                    _heldItemTr.localRotation = Quaternion.identity;
                }
                if (_visualRoot != null)
                {
                    PortalAwareRenderer oldPar = _visualRoot.gameObject.GetComponent<PortalAwareRenderer>();
                    if (oldPar != null)
                    {
                        Destroy(oldPar);
                        HasPortalAwareRenderer = false;
                    }
                }
                TryRegisterPortalAndTargetSystems();
            }

            transform.position = _smoothedPos;
            transform.rotation = isPlatformer ? Quaternion.identity : targetRot;
            _cachedPos = _smoothedPos;
            _cachedVel = targetVel;
            _cachedRot = targetRot;
            if (isPlatformer)
            {
                _cachedHeadPos = _smoothedPos + Vector3.up * 4.2f;
            }
            else
            {
                Transform activeHead = _v1Rig != null && _v1Rig.Head != null ? _v1Rig.Head : _head;
                _cachedHeadPos = activeHead != null ? activeHead.position : _smoothedPos + targetRot * (Vector3.up * 1.05f);
            }
            _cachedLookRot = targetRot * Quaternion.AngleAxis(-lookPitch, Vector3.right);
            _lookDir = _cachedLookRot * Vector3.forward;

            bool dead = IsDead;
            bool grounded = (Flags & PlayerFlags.Grounded) != 0;
            bool sliding = (Flags & PlayerFlags.Sliding) != 0;
            bool dashing = (Flags & PlayerFlags.Dashing) != 0;
            bool whiplash = (Flags & PlayerFlags.Whiplash) != 0 || _whiplashActive;

            if (_visualRoot != null)
            {
                _visualRoot.gameObject.SetActive(!dead && !IsFirstPersonSpectated);
                if (usePlatformerRig)
                {
                    _visualRoot.localPosition = Vector3.zero;
                    _visualRoot.localRotation = Quaternion.identity;
                }
                else if (isPlatformer)
                {
                    // Brief fallback before PlatformerMovement clone is ready: lift to FPS torso height so V1 is never sunk into floor
                    _visualRoot.localPosition = new Vector3(0f, 1.55f, 0f);
                    _visualRoot.localRotation = targetRot;
                }
                else if (_v1Rig != null)
                {
                    _visualRoot.localPosition = Vector3.zero;
                    _visualRoot.localRotation = Quaternion.identity;
                }
                else
                {
                    _visualRoot.localPosition = sliding ? new Vector3(0f, -0.55f, 0f) : Vector3.zero;
                    _visualRoot.localRotation = sliding ? Quaternion.Euler(-22f, 0f, 0f) : Quaternion.identity;
                }
            }

            if (usePlatformerRig)
            {
                byte extraHits = WeaponSlot;
                bool running = (WeaponVar & 1) != 0;
                bool jumping = (WeaponVar & 2) != 0;
                bool aboutToSlam = (WeaponVar & 4) != 0;
                bool invBlink = (WeaponVar & 8) != 0;
                float boostCharge = AntiHp;
                _platformerRig.Pose(targetVel, targetRot, grounded, sliding, dashing, Slam, Spinning, running, jumping, aboutToSlam, invBlink, extraHits, boostCharge, frameDt);
            }
            else if (_v1Rig != null)
            {
                float now = Time.unscaledTime;
                if (!grounded && _wasGrounded && !sliding && !dashing && targetVel.y > 3f && now - _lastJumpMoveAt > V1Tuning.EventFallbackWindow)
                {
                    _lastJumpMoveAt = now;
                    _v1Rig.Move(V1BodyRig.MoveJump, 0f, false);
                }
                else if (grounded && !_wasGrounded && now - _lastLandMoveAt > V1Tuning.EventFallbackWindow)
                {
                    _lastLandMoveAt = now;
                    _v1Rig.Move(V1BodyRig.MoveLand, Mathf.Clamp01(Mathf.Max(0f, -targetVel.y) / 100f), false);
                }
                int variant = WeaponVar == 255 ? -1 : WeaponVar;
                _v1Rig.Pose(targetVel, grounded, sliding, dashing, Slam, whiplash, WeaponSlot, AltWeapon, variant, frameDt);
            }
            else
            {
                if (_head != null) _head.localRotation = Quaternion.Euler(lookPitch, 0f, 0f);
                if (_rightArm != null) _rightArm.localRotation = Quaternion.Euler(lookPitch * 0.8f, 0f, 0f);
                if (_gunIndicator != null)
                {
                    Renderer gr = _gunIndicator.GetComponent<Renderer>();
                    if (gr != null) gr.material.color = WeaponSlotColor(WeaponSlot);
                }

                float horizSpeed = new Vector3(targetVel.x, 0f, targetVel.z).magnitude;
                if (horizSpeed > 0.8f && !sliding)
                {
                    _walkPhase += Time.deltaTime * Mathf.Clamp(horizSpeed * 0.9f, 4f, 16f);
                    float swing = Mathf.Sin(_walkPhase) * 35f;
                    if (_leftLeg != null) _leftLeg.localRotation = Quaternion.Euler(swing, 0f, 0f);
                    if (_rightLeg != null) _rightLeg.localRotation = Quaternion.Euler(-swing, 0f, 0f);
                    if (_leftArm != null) _leftArm.localRotation = Quaternion.Euler(-swing * 0.6f, 0f, 0f);
                }
                else
                {
                    if (_leftLeg != null) _leftLeg.localRotation = Quaternion.Slerp(_leftLeg.localRotation, Quaternion.identity, Time.deltaTime * 10f);
                    if (_rightLeg != null) _rightLeg.localRotation = Quaternion.Slerp(_rightLeg.localRotation, Quaternion.identity, Time.deltaTime * 10f);
                    if (_leftArm != null) _leftArm.localRotation = Quaternion.Slerp(_leftArm.localRotation, Quaternion.identity, Time.deltaTime * 10f);
                }
            }
            _wasGrounded = grounded;

            if (_hpBarFill != null)
            {
                float frac = Mathf.Clamp01(Hp / 100f);
                _hpBarFill.localScale = new Vector3(1.2f * Mathf.Max(0.01f, frac), 0.12f, 0.04f);
                if (_hpMat != null)
                {
                    Color c = Color.Lerp(Color.red, Color.green, frac);
                    _hpMat.color = c;
                    if (_hpMat.HasProperty("_EmissionColor")) _hpMat.SetColor("_EmissionColor", c * 0.9f);
                }
            }
        }

        private void LateUpdate()
        {
            bool dead = IsDead;
            if (_v1Rig != null && !dead && (!IsPlatformer || _platformerRig == null))
            {
                Vector3 armDir = (_whiplashActive && (_whiplashShownTarget - transform.position).sqrMagnitude > 0.25f)
                    ? (_whiplashShownTarget - transform.position).normalized
                    : _lookDir;
                _v1Rig.Late(armDir);
            }

            if (IsPlatformer)
            {
                _cachedHeadPos = transform.position + Vector3.up * 4.2f;
            }
            else
            {
                Transform activeHead = _v1Rig != null && _v1Rig.Head != null ? _v1Rig.Head : _head;
                _cachedHeadPos = activeHead != null ? activeHead.position : transform.position + transform.up * 1.05f;
            }

            if (_nameplateTr != null)
            {
                bool useWorldNameplate = !IsFirstPersonSpectated && (MpRuntime.Instance?.Markers == null || MpRuntime.Instance.Markers.ActiveMarkerCount == 0);
                if (_nameplateTr.gameObject.activeSelf != useWorldNameplate)
                {
                    _nameplateTr.gameObject.SetActive(useWorldNameplate);
                }
                if (useWorldNameplate)
                {
                    _nameplateTr.position = _cachedHeadPos + transform.up * 0.85f;
                    if (_nameText != null)
                    {
                        Camera cam = null;
                        PlayerTracker pt = MonoSingleton<PlayerTracker>.Instance;
                        if (pt != null && pt.playerType == PlayerType.Platformer && MonoSingleton<PlatformerMovement>.Instance != null && MonoSingleton<PlatformerMovement>.Instance.platformerCamera != null)
                            cam = MonoSingleton<PlatformerMovement>.Instance.platformerCamera.GetComponent<Camera>();
                        if (cam == null || !cam.isActiveAndEnabled)
                            cam = MonoSingleton<CameraController>.Instance != null ? MonoSingleton<CameraController>.Instance.cam : null;
                        if (cam != null && cam.isActiveAndEnabled)
                        {
                            _cachedCam = cam;
                        }
                        else if (_cachedCam == null || !_cachedCam.isActiveAndEnabled)
                        {
                            _cachedCam = Camera.main;
                        }
                        if (_cachedCam != null)
                        {
                            Transform camT = _cachedCam.transform;
                            _nameplateTr.rotation = Quaternion.LookRotation(_nameplateTr.position - camT.position, camT.up);
                        }
                        if (_lastNameplateDead != dead || !string.Equals(_lastNameplateName, PlayerName, StringComparison.Ordinal))
                        {
                            _lastNameplateDead = dead;
                            _lastNameplateName = PlayerName;
                            _nameText.text = dead ? $"[DEAD] {PlayerName}" : PlayerName;
                        }
                    }
                }
            }

            if (_whiplashLine != null)
            {
                bool show = _whiplashActive && !dead;
                if (show) EnsureNativeWhiplashVisuals();
                _whiplashLine.enabled = show;
                if (_whiplashHookHead != null && _whiplashHookHead.activeSelf != show)
                    _whiplashHookHead.SetActive(show);

                if (show)
                {
                    Vector3 start;
                    if (IsFirstPersonSpectated)
                    {
                        start = _cachedHeadPos + (_cachedLookRot * new Vector3(-0.35f, -0.30f, 0.35f));
                    }
                    else
                    {
                        start = _v1Rig != null && _v1Rig.LeftArm != null
                            ? _v1Rig.LeftArm.position
                            : (_v1Rig != null && _v1Rig.Chest != null ? _v1Rig.Chest.position : transform.position + transform.up * 0.3f);
                    }

                    float dt = Mathf.Clamp(Time.deltaTime, 0f, 0.05f);
                    if (!_whiplashHasShownTarget || (_whiplashTarget - _whiplashShownTarget).sqrMagnitude > 900f)
                    {
                        _whiplashShownTarget = _whiplashTarget;
                        _whiplashHasShownTarget = true;
                    }
                    else
                    {
                        _whiplashShownTarget = Vector3.Lerp(_whiplashShownTarget, _whiplashTarget, 1f - Mathf.Exp(-34f * Mathf.Max(dt, 0.008f)));
                    }

                    _whiplashThrowWarp = Mathf.MoveTowards(_whiplashThrowWarp, 0f, dt * 6.5f);
                    Vector3 diff = _whiplashShownTarget - start;
                    float dist = diff.magnitude;
                    Vector3 dir = dist > 0.001f ? (diff / dist) : transform.forward;
                    Vector3 waveAxis = Vector3.Cross(dir, Vector3.right);
                    if (waveAxis.sqrMagnitude < 0.01f) waveAxis = Vector3.up;
                    else waveAxis.Normalize();

                    int segs = _whiplashLine.positionCount;
                    _whiplashLine.SetPosition(0, start);
                    for (int i = 1; i < segs - 1; i++)
                    {
                        float frac = (float)i / (segs - 1);
                        float amp = (i % 2 == 0 ? -1f : 1f) * (2.2f / i) * _whiplashThrowWarp * Mathf.Clamp01(dist * 0.25f);
                        _whiplashLine.SetPosition(i, Vector3.Lerp(start, _whiplashShownTarget, frac) + waveAxis * amp);
                    }
                    _whiplashLine.SetPosition(segs - 1, _whiplashShownTarget);

                    float uvDist = dist / 300f;
                    _whiplashLine.textureScale = new Vector2(uvDist + 1f, 1f);
                    if (_whiplashPropBlock != null)
                    {
                        _whiplashPropBlock.SetVector("_MainTex_ST", new Vector4(1f, 1f, -uvDist * 10f, 1f));
                        _whiplashLine.SetPropertyBlock(_whiplashPropBlock);
                    }

                    if (_whiplashHookHead != null)
                    {
                        _whiplashHookHead.transform.position = _whiplashShownTarget;
                        if (dist > 0.05f) _whiplashHookHead.transform.up = dir;
                    }
                }
            }
        }

        public Vector3 GetLookOrigin() => _cachedHeadPos != Vector3.zero ? _cachedHeadPos : transform.position + transform.up * 1.1f;
        public Vector3 GetLookDirection() => _lookDir;

        private static Color WeaponSlotColor(byte slot)
        {
            switch (slot)
            {
                case 0: return new Color(0.2f, 0.85f, 1f);   // Revolver
                case 1: return new Color(1f, 0.65f, 0.1f);   // Shotgun
                case 2: return new Color(0.3f, 1f, 0.35f);   // Nailgun
                case 3: return new Color(1f, 0.25f, 0.85f);  // Railcannon
                case 4: return new Color(1f, 0.2f, 0.2f);    // Rocket
                default: return Color.white;
            }
        }

        private void OnDisable()
        {
            UnregisterTargetTracker();
        }

        private void OnDestroy()
        {
            UnregisterTargetTracker();
            _v1Rig?.Dispose();
            _platformerRig?.Dispose();
            if (_bodyMat != null) Destroy(_bodyMat);
            if (_accentMat != null) Destroy(_accentMat);
            if (_wingMat != null) Destroy(_wingMat);
            if (_visorMat != null) Destroy(_visorMat);
            if (_hpMat != null) Destroy(_hpMat);
        }
    }
}
