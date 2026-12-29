using System;
using System.Collections.Generic;
using HarmonyLib;
using UltrakillFullMP.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace UltrakillFullMP.Sync.Players
{
    public enum PlatformerFxOp : byte
    {
        SpinStart = 1,
        Jump = 2,
        Dash = 3,
        SlamWindUp = 4,
        SlamStart = 5,
        SlamImpact = 6,
        ProtectorGet = 7,
        ProtectorLose = 8,
        ProtectorOof = 9
    }

    public sealed class PlatformerBodyRig
    {
        private static readonly AccessTools.FieldRef<PlatformerMovement, GameObject> F_SpinZone =
            AccessTools.FieldRefAccess<PlatformerMovement, GameObject>("spinZone");
        private static readonly AccessTools.FieldRef<PlatformerMovement, GameObject> F_DodgeParticle =
            AccessTools.FieldRefAccess<PlatformerMovement, GameObject>("dodgeParticle");
        private static readonly AccessTools.FieldRef<PlatformerMovement, GameObject> F_SlideEffect =
            AccessTools.FieldRefAccess<PlatformerMovement, GameObject>("slideEffect");
        private static readonly AccessTools.FieldRef<PlatformerMovement, GameObject> F_FallParticle =
            AccessTools.FieldRefAccess<PlatformerMovement, GameObject>("fallParticle");
        private static readonly AccessTools.FieldRef<PlatformerMovement, GameObject> F_ImpactDust =
            AccessTools.FieldRefAccess<PlatformerMovement, GameObject>("impactDust");

        private static GameObject _makeOffHolder;
        private static bool _loggedParts;

        public GameObject Root { get; private set; }
        public Transform PlayerModel => _playerModel;
        public Transform Holder => _holder;
        public SkinnedMeshRenderer BodyRenderer => _smr;
        public int ActiveProtectorIndex { get; private set; } = -1;
        public int ActiveProtectorRendererCount { get; private set; }
        public int SpinFxCount { get; private set; }
        public int ProtectorFxCount { get; private set; }
        public int SlamFxCount { get; private set; }
        public int DashFxCount { get; private set; }

        private Transform _avatarTransform;
        private Transform _playerModel;
        private Transform _holder;
        private Transform _jumpShadow;
        private Transform _protectorAnchor;
        private GameObject[] _protectors;
        private readonly HashSet<GameObject> _followDrivenProtectors = new HashSet<GameObject>();
        private GameObject _spinZone;
        private Animator _anim;
        private SkinnedMeshRenderer _smr;
        private Material[] _originalMats;
        private MaterialPropertyBlock _wingBlock;

        private GameObject _remoteSlideEffect;
        private GameObject _remoteFallParticle;
        private V1SkinPreset _skinPreset = V1SkinPreset.V1;
        private Color32 _bodyColor = new Color32(43, 90, 168, 255);
        private Color32 _wingColor = new Color32(255, 196, 0, 255);
        private int _appliedMatVersion = -1;
        private byte _lastExtraHits = 255;
        private float _blinkTimer;
        private bool _wasSlamming;
        private bool _wasSliding;
        private bool _wasSpinning;

        public static void OnSceneLoaded()
        {
            _loggedParts = false;
            if (_makeOffHolder != null)
            {
                UnityEngine.Object.Destroy(_makeOffHolder);
                _makeOffHolder = null;
            }
        }

        private static GameObject MakeOff(GameObject prefab)
        {
            if (_makeOffHolder == null)
            {
                _makeOffHolder = new GameObject("UKMP_PlatformerV1_MakeOffHolder");
                _makeOffHolder.SetActive(false);
            }
            return UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity, _makeOffHolder.transform);
        }

        public static PlatformerBodyRig TryCreate(Transform avatarTransform, Color32 wingColor, V1SkinPreset preset, Color32 bodyColor)
        {
            if (avatarTransform == null) return null;

            PlatformerMovement src = MonoSingleton<PlatformerMovement>.Instance;
            if (src == null && MonoSingleton<PlayerTracker>.Instance != null)
                src = MonoSingleton<PlayerTracker>.Instance.pmov;
            if (src == null) return null;

            var rig = new PlatformerBodyRig
            {
                _avatarTransform = avatarTransform,
                _wingColor = wingColor,
                _skinPreset = preset,
                _bodyColor = bodyColor
            };

            try
            {
                rig.Build(src);
                return rig;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[PlatformerBody] Failed to clone 4-S V1 model: {ex.Message}");
                rig.Dispose();
                return null;
            }
        }

        private void Build(PlatformerMovement src)
        {
            Vector3 srcScale = src.transform.lossyScale;
            GameObject copy;
            using (PerfProfiler.EnterExternalGameCall())
            {
                copy = MakeOff(src.gameObject);
            }
            copy.name = "platformer_v1 (UKMP remote player)";

            PlatformerMovement clonePm = copy.GetComponent<PlatformerMovement>();
            if (clonePm == null)
            {
                UnityEngine.Object.DestroyImmediate(copy);
                throw new Exception("Cloned object missing PlatformerMovement");
            }

            Root = new GameObject("UKMP_PlatformerV1Body");
            _protectorAnchor = new GameObject("ProtectorAnchor").transform;
            _protectorAnchor.SetParent(Root.transform, false);
            _protectorAnchor.localPosition = new Vector3(0f, 2.5f, 0f);
            _protectorAnchor.localRotation = Quaternion.identity;

            _playerModel = clonePm.playerModel;
            _holder = clonePm.holder;
            _anim = copy.GetComponent<Animator>();

            GameObject rawSpinZone = F_SpinZone(clonePm);
            _spinZone = (rawSpinZone != null && rawSpinZone.transform.IsChildOf(copy.transform)) ? rawSpinZone : null;

            var protDiag = new List<string>();
            if (src.protectors != null && src.protectors.Length > 0)
            {
                _protectors = new GameObject[src.protectors.Length];
                for (int i = 0; i < src.protectors.Length; i++)
                {
                    GameObject srcProt = src.protectors[i];
                    if (srcProt == null)
                    {
                        _protectors[i] = null;
                        protDiag.Add($"p{i}=null");
                        continue;
                    }

                    string parentName = srcProt.transform.parent != null ? srcProt.transform.parent.name : "<root>";
                    bool inCopy = clonePm.protectors != null && i < clonePm.protectors.Length &&
                                  clonePm.protectors[i] != null && clonePm.protectors[i].transform.IsChildOf(copy.transform);

                    GameObject pObj;
                    if (inCopy)
                    {
                        pObj = clonePm.protectors[i];
                    }
                    else
                    {
                        using (PerfProfiler.EnterExternalGameCall())
                        {
                            pObj = MakeOff(srcProt);
                        }
                        pObj.name = $"Protector_{i} (UKMP)";
                        pObj.transform.SetParent(Root.transform, false);
                        pObj.transform.localScale = srcProt.transform.lossyScale;

                        Follow[] follows = pObj.GetComponentsInChildren<Follow>(true);
                        bool hasFollow = false;
                        for (int fIdx = 0; fIdx < follows.Length; fIdx++)
                        {
                            Follow f = follows[fIdx];
                            if (f == null) continue;
                            if (f.target == null || !f.target.IsChildOf(pObj.transform))
                            {
                                f.SetTarget(_protectorAnchor);
                                hasFollow = true;
                            }
                        }
                        if (hasFollow)
                        {
                            _followDrivenProtectors.Add(pObj);
                            pObj.transform.localPosition = _protectorAnchor.localPosition;
                            pObj.transform.localRotation = Quaternion.identity;
                        }
                        else
                        {
                            Vector3 rel = srcProt.transform.position - src.transform.position;
                            pObj.transform.localPosition = rel.sqrMagnitude < 36f ? rel : new Vector3(0f, 2.5f, 0f);
                            pObj.transform.localRotation = srcProt.transform.rotation;
                        }
                    }

                    if (!_loggedParts)
                    {
                        var comps = new HashSet<string>();
                        foreach (Component c in pObj.GetComponentsInChildren<Component>(true))
                        {
                            if (c != null && !(c is Transform)) comps.Add(c.GetType().Name);
                        }
                        protDiag.Add($"p{i}[par={parentName},inCopy={inCopy},follow={_followDrivenProtectors.Contains(pObj)}]({string.Join(",", comps)})");
                    }
                    _protectors[i] = pObj;
                }
            }
            else
            {
                _protectors = new GameObject[0];
            }

            if (clonePm.jumpShadow != null && clonePm.jumpShadow.IsChildOf(copy.transform))
            {
                _jumpShadow = clonePm.jumpShadow;
            }
            else if (src.jumpShadow != null)
            {
                GameObject jsCopy;
                using (PerfProfiler.EnterExternalGameCall())
                {
                    jsCopy = MakeOff(src.jumpShadow.gameObject);
                }
                jsCopy.name = "JumpShadow (UKMP)";
                jsCopy.transform.SetParent(Root.transform, false);
                jsCopy.transform.localScale = src.jumpShadow.lossyScale;
                StripVisualClone(jsCopy, keepFollow: false, null);
                jsCopy.SetActive(true);
                _jumpShadow = jsCopy.transform;
            }

            if (_playerModel != null)
                _smr = _playerModel.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (_smr == null)
                _smr = copy.GetComponentInChildren<SkinnedMeshRenderer>(true);

            if (!_loggedParts)
            {
                _loggedParts = true;
                var spinComps = new HashSet<string>();
                if (_spinZone != null)
                {
                    foreach (Component c in _spinZone.GetComponentsInChildren<Component>(true))
                    {
                        if (c != null && !(c is Transform)) spinComps.Add(c.GetType().Name);
                    }
                }
                int matCount = _smr != null && _smr.sharedMaterials != null ? _smr.sharedMaterials.Length : 0;
                Plugin.Log?.LogInfo($"[PlatformerBody] Cloned 4-S V1: scale={srcScale}, mats={matCount}, protectors={_protectors.Length} [{string.Join("; ", protDiag)}], spinZone=({(_spinZone != null ? string.Join(",", spinComps) : "null")}), jumpShadow={_jumpShadow != null}");
            }

            // Strip gameplay/physics/input/camera/audio/UI components while preserving visual behaviours
            StripVisualClone(copy, keepFollow: false, _smr);
            for (int i = 0; i < _protectors.Length; i++)
            {
                GameObject p = _protectors[i];
                if (p != null && !p.transform.IsChildOf(copy.transform))
                {
                    StripVisualClone(p, keepFollow: true, null);
                }
            }

            if (_smr != null)
            {
                _smr.enabled = true;
                _smr.forceRenderingOff = false;
            }

            if (_playerModel != null)
            {
                _playerModel.gameObject.SetActive(true);
            }
            for (int i = 0; i < _protectors.Length; i++)
            {
                if (_protectors[i] != null) _protectors[i].SetActive(false);
            }
            if (_spinZone != null)
            {
                _spinZone.SetActive(false);
            }

            _originalMats = _smr != null ? V1Skins.ResolveOrigins(_smr.sharedMaterials) : null;
            _wingBlock = new MaterialPropertyBlock();

            copy.transform.SetParent(Root.transform, false);
            copy.transform.localPosition = Vector3.zero;
            copy.transform.localRotation = Quaternion.identity;
            copy.transform.localScale = srcScale;
            copy.SetActive(true);

            if (_anim != null)
            {
                _anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                _anim.applyRootMotion = false;
            }

            ApplySkin(_skinPreset, _bodyColor, _wingColor);
            SetExtraHits(0);
        }

        private static void StripVisualClone(GameObject go, bool keepFollow, SkinnedMeshRenderer bodySmr)
        {
            if (go == null) return;
            using (PerfProfiler.EnterExternalGameCall())
            {
                foreach (Canvas c in go.GetComponentsInChildren<Canvas>(true))
                {
                    if (c != null) UnityEngine.Object.DestroyImmediate(c.gameObject);
                }
                for (int pass = 0; pass < 3; pass++)
                {
                    foreach (Behaviour b in go.GetComponentsInChildren<Behaviour>(true))
                    {
                        if (b == null) continue;
                        if (b is Animator || b is Spin || b is AlwaysLookAtCamera || b is Light || (keepFollow && b is Follow))
                            continue;
                        UnityEngine.Object.DestroyImmediate(b);
                    }
                }
                foreach (Collider col in go.GetComponentsInChildren<Collider>(true))
                {
                    if (col != null) UnityEngine.Object.DestroyImmediate(col);
                }
                foreach (Rigidbody rb in go.GetComponentsInChildren<Rigidbody>(true))
                {
                    if (rb != null) UnityEngine.Object.DestroyImmediate(rb);
                }
            }

            // NEVER enable disabled MeshRenderers (those are hidden collider/hitbox/groundcheck/spinzone debug meshes!)
            var keptRenderers = new List<string>();
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                bool isBody = bodySmr != null && r == bodySmr;
                if (!isBody && !r.enabled)
                {
                    if (r is MeshRenderer)
                    {
                        UnityEngine.Object.DestroyImmediate(r);
                    }
                    continue;
                }
                r.gameObject.layer = 0;
                r.enabled = true;
                r.forceRenderingOff = false;
                r.shadowCastingMode = ShadowCastingMode.On;
                if (r is SkinnedMeshRenderer smr)
                {
                    smr.updateWhenOffscreen = true;
                }
                keptRenderers.Add($"{r.gameObject.name}({r.GetType().Name})");
            }
            if (bodySmr != null)
            {
                Plugin.Log?.LogInfo($"[PlatformerBody] Kept active renderers on 4-S clone ({keptRenderers.Count}): {string.Join(", ", keptRenderers)}");
            }
        }

        public void ApplySkin(V1SkinPreset preset, Color32 bodyColor, Color32 wingColor)
        {
            _skinPreset = preset;
            _bodyColor = bodyColor;
            _wingColor = wingColor;
            _appliedMatVersion = V1Skins.MaterialsVersion;
            if (_smr != null && _originalMats != null)
            {
                V1Skins.ApplyPlatformerBodySkin(_smr, _originalMats, preset, bodyColor);
            }
            UpdateWings(300f);
        }

        private void UpdateWings(float boostCharge)
        {
            if (_smr == null || _wingBlock == null) return;
            Material[] mats = _smr.sharedMaterials;
            if (mats == null || mats.Length <= 1) return;

            bool useNativeGold = _skinPreset == V1SkinPreset.V1 &&
                                 _wingColor.r == 255 && _wingColor.g == 196 && _wingColor.b == 0;
            Color wingCol;
            if (useNativeGold)
            {
                wingCol = Color.red;
                if (boostCharge >= 300f) wingCol = new Color(1f, 0.66f, 0f);
                else if (boostCharge >= 200f) wingCol = new Color(1f, 0.33f, 0f);
            }
            else
            {
                float dim = boostCharge >= 300f ? 1f : (boostCharge >= 200f ? 0.85f : 0.65f);
                wingCol = ((Color)_wingColor) * dim;
                wingCol.a = 1f;
            }

            for (int i = 1; i < mats.Length; i++)
            {
                float intensity = 0f;
                switch (i)
                {
                    case 1:
                    case 2:
                    case 3:
                    case 6:
                        intensity = boostCharge >= 300f ? 1.2f : 0f;
                        break;
                    case 4:
                    case 7:
                        intensity = boostCharge >= 200f ? 1.2f : 0f;
                        break;
                    case 5:
                    case 8:
                        intensity = boostCharge >= 100f ? 1.2f : 0f;
                        break;
                }
                _smr.GetPropertyBlock(_wingBlock, i);
                _wingBlock.SetFloat(UKShaderProperties.EmissiveIntensity, intensity);
                _wingBlock.SetColor(UKShaderProperties.EmissiveColor, wingCol);
                _smr.SetPropertyBlock(_wingBlock, i);
            }
        }

        public void SetExtraHits(byte extraHits)
        {
            int clamped = Mathf.Clamp(extraHits, 0, 3);
            if (_lastExtraHits == clamped && ActiveProtectorIndex == clamped - 1)
                return;
            _lastExtraHits = (byte)clamped;
            ActiveProtectorIndex = -1;
            ActiveProtectorRendererCount = 0;
            if (_protectors == null) return;
            for (int i = 0; i < _protectors.Length; i++)
            {
                GameObject p = _protectors[i];
                if (p == null) continue;
                bool active = i == clamped - 1;
                if (active && !p.activeSelf && _followDrivenProtectors.Contains(p) && _protectorAnchor != null)
                {
                    p.transform.position = _protectorAnchor.position;
                }
                p.SetActive(active);
                if (active)
                {
                    ActiveProtectorIndex = i;
                    int cnt = 0;
                    foreach (Renderer r in p.GetComponentsInChildren<Renderer>(false))
                    {
                        if (r != null && r.enabled) cnt++;
                    }
                    ActiveProtectorRendererCount = cnt;
                }
            }
        }

        public void Pose(
            Vector3 velocity,
            Quaternion modelRot,
            bool grounded,
            bool sliding,
            bool dashing,
            bool slamming,
            bool spinning,
            bool running,
            bool jumping,
            bool aboutToSlam,
            bool invincibleBlink,
            byte extraHits,
            float boostCharge,
            float dt)
        {
            if (Root == null) return;
            dt = Mathf.Clamp(dt, 1e-4f, 0.1f);

            if (_appliedMatVersion != V1Skins.MaterialsVersion)
            {
                ApplySkin(_skinPreset, _bodyColor, _wingColor);
            }

            if (_anim != null && _anim.isActiveAndEnabled)
            {
                _anim.SetBool("Running", running);
                _anim.SetBool("InAir", !grounded || jumping);
                _anim.SetBool("Sliding", sliding);
                _anim.SetBool("Spinning", spinning);
            }

            if (_playerModel != null)
            {
                if (spinning)
                {
                    _playerModel.Rotate(Vector3.up, dt * 3600f, Space.Self);
                }
                else
                {
                    _playerModel.rotation = Quaternion.Slerp(_playerModel.rotation, modelRot, 1f - Mathf.Exp(-25f * dt));
                }

                if (invincibleBlink && extraHits < 3)
                {
                    _blinkTimer -= dt;
                    if (_blinkTimer <= 0f)
                    {
                        _blinkTimer = 0.05f;
                        _playerModel.gameObject.SetActive(!_playerModel.gameObject.activeSelf);
                    }
                }
                else if (!_playerModel.gameObject.activeSelf)
                {
                    _playerModel.gameObject.SetActive(true);
                }
            }

            SetExtraHits(extraHits);

            if (_spinZone != null && _wasSpinning != spinning)
            {
                _wasSpinning = spinning;
                _spinZone.SetActive(spinning);
            }

            PlatformerMovement pm = MonoSingleton<PlatformerMovement>.Instance;

            // Continuous slide particles
            bool showSlide = sliding && grounded;
            if (showSlide)
            {
                if (_remoteSlideEffect == null && pm != null)
                {
                    GameObject prefab = F_SlideEffect(pm);
                    if (prefab != null)
                    {
                        Vector3 dir = new Vector3(velocity.x, 0f, velocity.z);
                        if (dir.sqrMagnitude < 0.01f) dir = _playerModel != null ? _playerModel.forward : Vector3.forward;
                        dir.Normalize();
                        Quaternion rot = Quaternion.LookRotation(-dir);
                        _remoteSlideEffect = UnityEngine.Object.Instantiate(prefab, Root.transform.position + dir * 2f, rot);
                        SpatializeAudio(_remoteSlideEffect);
                    }
                }
                else if (_remoteSlideEffect != null)
                {
                    Vector3 dir = new Vector3(velocity.x, 0f, velocity.z);
                    if (dir.sqrMagnitude < 0.01f) dir = _playerModel != null ? _playerModel.forward : Vector3.forward;
                    dir.Normalize();
                    _remoteSlideEffect.transform.position = Root.transform.position + dir * 2f;
                }
            }
            else if (_remoteSlideEffect != null)
            {
                UnityEngine.Object.Destroy(_remoteSlideEffect);
                _remoteSlideEffect = null;
            }
            _wasSliding = showSlide;

            // Continuous slam fall particles
            if (slamming)
            {
                if (_remoteFallParticle == null && pm != null)
                {
                    GameObject prefab = F_FallParticle(pm);
                    if (prefab != null)
                    {
                        _remoteFallParticle = UnityEngine.Object.Instantiate(prefab, Root.transform);
                        SpatializeAudio(_remoteFallParticle);
                    }
                }
            }
            else if (_wasSlamming && _remoteFallParticle != null)
            {
                UnityEngine.Object.Destroy(_remoteFallParticle);
                _remoteFallParticle = null;
            }
            _wasSlamming = slamming;

            UpdateWings(boostCharge);

            if (_jumpShadow != null)
            {
                if (Physics.SphereCast(Root.transform.position + Vector3.up, 0.5f, Vector3.down, out RaycastHit hit, 150f, LayerMaskDefaults.Get(LMD.Environment), QueryTriggerInteraction.Ignore))
                {
                    _jumpShadow.position = hit.point + Vector3.up * 0.05f;
                    _jumpShadow.forward = hit.normal;
                }
                else
                {
                    _jumpShadow.position = Root.transform.position - Vector3.up * 1000f;
                    _jumpShadow.forward = Vector3.up;
                }
            }
        }

        public void PlayEffect(PlatformerFxOp op, Vector3 dir, byte extraHits)
        {
            if (Root == null) return;
            PlatformerMovement pm = MonoSingleton<PlatformerMovement>.Instance;

            switch (op)
            {
                case PlatformerFxOp.SpinStart:
                    SpinFxCount++;
                    if (_anim != null && _anim.isActiveAndEnabled)
                        _anim.Play("Spin", -1, 0f);
                    break;
                case PlatformerFxOp.Jump:
                    if (_anim != null && _anim.isActiveAndEnabled)
                        _anim.Play("Jump");
                    break;
                case PlatformerFxOp.Dash:
                    DashFxCount++;
                    if (_anim != null && _anim.isActiveAndEnabled)
                        _anim.Play("Dash", -1, 0f);
                    if (pm != null)
                    {
                        GameObject prefab = F_DodgeParticle(pm);
                        if (prefab != null)
                        {
                            Vector3 d = dir.sqrMagnitude > 0.01f ? dir.normalized : (_playerModel != null ? _playerModel.forward : Vector3.forward);
                            Quaternion rot = Quaternion.LookRotation(-d);
                            GameObject fx = UnityEngine.Object.Instantiate(prefab, Root.transform.position + Vector3.up * 2f + d * 2f, rot);
                            fx.transform.localScale *= 2f;
                            SpatializeAudio(fx);
                        }
                    }
                    break;
                case PlatformerFxOp.SlamWindUp:
                    if (_anim != null && _anim.isActiveAndEnabled)
                        _anim.Play("SlamStart", -1, 0f);
                    break;
                case PlatformerFxOp.SlamStart:
                    if (_remoteFallParticle == null && pm != null)
                    {
                        GameObject prefab = F_FallParticle(pm);
                        if (prefab != null)
                        {
                            _remoteFallParticle = UnityEngine.Object.Instantiate(prefab, Root.transform);
                            SpatializeAudio(_remoteFallParticle);
                        }
                    }
                    break;
                case PlatformerFxOp.SlamImpact:
                    SlamFxCount++;
                    if (_remoteFallParticle != null)
                    {
                        UnityEngine.Object.Destroy(_remoteFallParticle);
                        _remoteFallParticle = null;
                    }
                    if (_anim != null && _anim.isActiveAndEnabled)
                        _anim.Play("SlamEnd", -1, 0f);
                    if (pm != null)
                    {
                        GameObject prefab = F_ImpactDust(pm);
                        if (prefab != null)
                        {
                            GameObject fx = UnityEngine.Object.Instantiate(prefab, Root.transform.position, Quaternion.identity);
                            SpatializeAudio(fx);
                        }
                    }
                    MonoSingleton<SceneHelper>.Instance?.CreateEnviroGibs(Root.transform.position + Vector3.up * 0.1f, Vector3.down, 3f, 5);
                    break;
                case PlatformerFxOp.ProtectorGet:
                    ProtectorFxCount++;
                    SetExtraHits(extraHits);
                    if (pm != null && pm.protectorGet != null)
                    {
                        GameObject fx = UnityEngine.Object.Instantiate(pm.protectorGet, Root.transform.position + Vector3.up * 2.5f, Quaternion.identity, Root.transform);
                        SpatializeAudio(fx);
                    }
                    break;
                case PlatformerFxOp.ProtectorLose:
                    ProtectorFxCount++;
                    SetExtraHits(extraHits);
                    if (pm != null && pm.protectorLose != null)
                    {
                        GameObject fx = UnityEngine.Object.Instantiate(pm.protectorLose, Root.transform.position + Vector3.up * 2.5f, Quaternion.identity, Root.transform);
                        SpatializeAudio(fx);
                    }
                    break;
                case PlatformerFxOp.ProtectorOof:
                    ProtectorFxCount++;
                    if (pm != null && pm.protectorOof != null)
                    {
                        GameObject fx = UnityEngine.Object.Instantiate(pm.protectorOof, Root.transform.position + Vector3.up * 2.5f, Quaternion.identity, Root.transform);
                        SpatializeAudio(fx);
                    }
                    break;
            }
        }

        internal static void SpatializeAudio(GameObject go)
        {
            if (go == null) return;
            AudioSource[] sources = go.GetComponentsInChildren<AudioSource>(true);
            for (int i = 0; i < sources.Length; i++)
            {
                AudioSource a = sources[i];
                if (a == null) continue;
                a.spatialBlend = 1f;
                a.rolloffMode = AudioRolloffMode.Linear;
                a.maxDistance = 30f;
                a.volume *= 0.6f;
            }
        }

        public void Dispose()
        {
            if (_remoteSlideEffect != null)
            {
                UnityEngine.Object.Destroy(_remoteSlideEffect);
                _remoteSlideEffect = null;
            }
            if (_remoteFallParticle != null)
            {
                UnityEngine.Object.Destroy(_remoteFallParticle);
                _remoteFallParticle = null;
            }
            if (Root != null)
            {
                UnityEngine.Object.Destroy(Root);
                Root = null;
            }
        }
    }

    [HarmonyPatch(typeof(PlatformerMovement), "Spin")]
    internal static class Patch_PlatformerMovement_Spin
    {
        private static void Postfix(PlatformerMovement __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            if (__instance != MonoSingleton<PlatformerMovement>.Instance) return;
            Vector3 dir = __instance.playerModel != null ? __instance.playerModel.forward : Vector3.forward;
            MpRuntime.Instance.Players.SendLocalPlatformerFx(PlatformerFxOp.SpinStart, dir, (byte)Mathf.Clamp(__instance.extraHits, 0, 3));
        }
    }

    [HarmonyPatch(typeof(PlatformerMovement), nameof(PlatformerMovement.Jump))]
    internal static class Patch_PlatformerMovement_Jump
    {
        private static void Postfix(PlatformerMovement __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            if (__instance != MonoSingleton<PlatformerMovement>.Instance) return;
            MpRuntime.Instance.Players.SendLocalPlatformerFx(PlatformerFxOp.Jump, Vector3.up, (byte)Mathf.Clamp(__instance.extraHits, 0, 3));
        }
    }

    [HarmonyPatch(typeof(PlatformerMovement), nameof(PlatformerMovement.Slam))]
    internal static class Patch_PlatformerMovement_Slam
    {
        private static void Postfix(PlatformerMovement __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            if (__instance != MonoSingleton<PlatformerMovement>.Instance) return;
            MpRuntime.Instance.Players.SendLocalPlatformerFx(PlatformerFxOp.SlamStart, Vector3.down, (byte)Mathf.Clamp(__instance.extraHits, 0, 3));
        }
    }

    [HarmonyPatch(typeof(PlatformerMovement), nameof(PlatformerMovement.SlamEnd))]
    internal static class Patch_PlatformerMovement_SlamEnd
    {
        private static void Postfix(PlatformerMovement __instance, bool cancel)
        {
            if (cancel || SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            if (__instance != MonoSingleton<PlatformerMovement>.Instance) return;
            MpRuntime.Instance.Players.SendLocalPlatformerFx(PlatformerFxOp.SlamImpact, Vector3.down, (byte)Mathf.Clamp(__instance.extraHits, 0, 3));
        }
    }

    [HarmonyPatch(typeof(PlatformerMovement), nameof(PlatformerMovement.AddExtraHit))]
    internal static class Patch_PlatformerMovement_AddExtraHit
    {
        private static void Postfix(PlatformerMovement __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            if (__instance != MonoSingleton<PlatformerMovement>.Instance) return;
            MpRuntime.Instance.Players.SendLocalPlatformerFx(PlatformerFxOp.ProtectorGet, Vector3.zero, (byte)Mathf.Clamp(__instance.extraHits, 0, 3));
        }
    }

    [HarmonyPatch(typeof(PlatformerMovement), "GetHit")]
    internal static class Patch_PlatformerMovement_GetHit
    {
        private static void Postfix(PlatformerMovement __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            if (__instance != MonoSingleton<PlatformerMovement>.Instance) return;
            MpRuntime.Instance.Players.SendLocalPlatformerFx(PlatformerFxOp.ProtectorLose, Vector3.zero, (byte)Mathf.Clamp(__instance.extraHits, 0, 3));
        }
    }
}
