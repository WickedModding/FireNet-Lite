using System;
using System.Collections.Generic;
using UltrakillFullMP.Core;
using UltrakillFullMP.Sync.Players;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace UltrakillFullMP.UI
{
    public sealed class V1PreviewDragHandler : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public V1MenuPreview Owner;
        public bool IsDragging { get; private set; }

        public void OnBeginDrag(PointerEventData eventData)
        {
            IsDragging = true;
        }

        public void OnDrag(PointerEventData eventData)
        {
            Owner?.AddYaw(-eventData.delta.x * 0.65f);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            IsDragging = false;
        }
    }

    public sealed class V1MenuPreview : IDisposable
    {
        public const int PreviewLayer = 31;

        public RenderTexture Texture { get; private set; }
        public bool IsModelBuilt { get; private set; }
        public float BuiltAtTime { get; private set; }

        private static GameObject _cachedFbxAsset;
        private static AsyncOperationHandle<GameObject> _fbxHandle;
        private static bool _fbxLoadStarted;
        private static bool _fbxFallbackStarted;
        private static bool _fbxLoadFailed;

        private GameObject _stage;
        private Transform _turntable;
        private Camera _cam;
        private SkinnedMeshRenderer _bodySmr;
        private Material[] _originalBodyMats;
        private float _yaw = 180f;
        private bool _dragging;
        private bool _wantVisible;
        private V1SkinPreset _lastPreset = V1SkinPreset.V1;
        private Color32 _lastBodyColor = new Color32(43, 90, 168, 255);
        private Color32 _lastWingColor = new Color32(255, 196, 0, 255);
        private int _appliedMatVersion = -1;
        private V1PreviewDragHandler _dragHandler;
        private bool _loggedStatus;

        public void BindDragHandler(V1PreviewDragHandler handler)
        {
            _dragHandler = handler;
            if (_dragHandler != null) _dragHandler.Owner = this;
        }

        public void AddYaw(float deltaDeg)
        {
            _yaw += deltaDeg;
            if (_turntable != null)
            {
                _turntable.localRotation = Quaternion.Euler(0f, _yaw, 0f);
            }
        }

        public void EnsureBuilt()
        {
            if (IsModelBuilt && _stage != null && Texture != null) return;

            GameObject modelSource = null;
            string sourceTag = null;
            if (_cachedFbxAsset != null)
            {
                modelSource = _cachedFbxAsset;
                sourceTag = "PreviewV1_FBX";
            }
            else
            {
                StartLoadFbxAsync();
                return;
            }

            Dispose();

            Texture = new RenderTexture(512, 768, 24, RenderTextureFormat.ARGB32)
            {
                name = "UKMP_V1PreviewRT",
                antiAliasing = 2,
                filterMode = FilterMode.Bilinear
            };
            Texture.Create();

            _stage = new GameObject("UKMP_V1PreviewStage");
            UnityEngine.Object.DontDestroyOnLoad(_stage);
            _stage.transform.position = new Vector3(-4000f, -4000f, -4000f);

            GameObject pivotGo = new GameObject("TurntablePivot");
            pivotGo.transform.SetParent(_stage.transform, false);
            _turntable = pivotGo.transform;

            GameObject model = null;
            try
            {
                bool prevActive = modelSource.activeSelf;
                model = UnityEngine.Object.Instantiate(modelSource, _turntable, false);
                model.name = sourceTag;
                model.SetActive(true);
                if (sourceTag == "PreviewV1_InGame" && !prevActive)
                {
                    modelSource.SetActive(false);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[V1Preview] Failed to instantiate preview model '{sourceTag}': {ex.Message}");
                Dispose();
                return;
            }

            SetupPreviewModel(model);
            BuildCameraAndLights();
            IsModelBuilt = true;
            BuiltAtTime = Time.realtimeSinceStartup;
            _turntable.localRotation = Quaternion.Euler(0f, _yaw, 0f);
            _stage.SetActive(_wantVisible);
            if (_cam != null) _cam.enabled = _wantVisible;

            if (!_loggedStatus)
            {
                _loggedStatus = true;
                var matNames = new List<string>();
                if (_originalBodyMats != null)
                {
                    for (int i = 0; i < _originalBodyMats.Length; i++)
                    {
                        matNames.Add(_originalBodyMats[i] != null ? _originalBodyMats[i].name : "null");
                    }
                }
                Plugin.Log?.LogInfo($"[V1Preview] Built isolated 3D V1 preview stage on layer {PreviewLayer} (src={sourceTag}, bodySmr={_bodySmr != null}, mats={_originalBodyMats?.Length ?? 0} [{string.Join(", ", matNames)}]).");
            }
        }

        private static void StartLoadFbxAsync()
        {
            if (_fbxLoadStarted || _fbxLoadFailed || _cachedFbxAsset != null) return;
            _fbxLoadStarted = true;
            V1Skins.PreloadOfficialMaterialsAsync();
            try
            {
                Plugin.Log?.LogInfo("[V1Preview] Starting async load of Assets/Models/V1/v1_combined.fbx...");
                _fbxHandle = Addressables.LoadAssetAsync<GameObject>("Assets/Models/V1/v1_combined.fbx");
                _fbxHandle.Completed += op =>
                {
                    if (op.Status == AsyncOperationStatus.Succeeded && op.Result != null)
                    {
                        _cachedFbxAsset = op.Result;
                        Plugin.Log?.LogInfo("[V1Preview] Async loaded Assets/Models/V1/v1_combined.fbx.");
                    }
                    else
                    {
                        Plugin.Log?.LogWarning("[V1Preview] Async load of v1_combined.fbx failed; trying v2_combined.fbx...");
                        StartFallbackFbxAsync();
                    }
                };
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[V1Preview] Could not start async load of v1_combined.fbx: {ex.Message}");
                StartFallbackFbxAsync();
            }
        }

        private static void StartFallbackFbxAsync()
        {
            if (_fbxFallbackStarted || _cachedFbxAsset != null) return;
            _fbxFallbackStarted = true;
            try
            {
                _fbxHandle = Addressables.LoadAssetAsync<GameObject>("Assets/Models/V1/v2_combined.fbx");
                _fbxHandle.Completed += op =>
                {
                    if (op.Status == AsyncOperationStatus.Succeeded && op.Result != null)
                    {
                        _cachedFbxAsset = op.Result;
                        Plugin.Log?.LogInfo("[V1Preview] Async loaded fallback Assets/Models/V1/v2_combined.fbx.");
                    }
                    else
                    {
                        _fbxLoadFailed = true;
                        Plugin.Log?.LogWarning("[V1Preview] Fallback async load of v2_combined.fbx failed.");
                    }
                };
            }
            catch (Exception ex)
            {
                _fbxLoadFailed = true;
                Plugin.Log?.LogWarning($"[V1Preview] Could not start fallback async load of v2_combined.fbx: {ex.Message}");
            }
        }

        private static readonly HashSet<string> ClutterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Pumpkin", "Christmas", "Easter",
            "Revolver_Body", "Revolver_Cylinder", "MinosRevolver", "MinosRevolver_Cyllinder", "MinosRevolver_Hammer",
            "Shotgun_New", "Barrel_L", "Barrel_R", "Nailgun New", "BigPip", "Pips_1", "Pips_2", "Pips_3", "Pips_4",
            "Railcannon", "RocketLauncher", "ImpactHammer", "Blade", "Sawblade Launcher"
        };

        private void SetupPreviewModel(GameObject model)
        {
            V1BodyRig.Strip(model);
            Animator[] anims = model.GetComponentsInChildren<Animator>(true);
            for (int i = 0; i < anims.Length; i++)
            {
                if (anims[i] != null) UnityEngine.Object.DestroyImmediate(anims[i]);
            }

            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;

            Transform[] trs = model.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < trs.Length; i++)
            {
                if (trs[i] != null) trs[i].gameObject.layer = PreviewLayer;
            }

            SkinnedMeshRenderer bestBody = null;
            float bestVol = -1f;

            Renderer[] rends = model.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rends.Length; i++)
            {
                Renderer r = rends[i];
                if (r == null) continue;
                bool isClutter = ClutterNames.Contains(r.gameObject.name);
                if (isClutter)
                {
                    r.enabled = false;
                    r.gameObject.SetActive(false);
                    continue;
                }
                r.enabled = true;
                r.forceRenderingOff = false;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                if (r is SkinnedMeshRenderer smr)
                {
                    smr.updateWhenOffscreen = true;
                    float vol = smr.bounds.size.magnitude;
                    if (smr.name.Equals("v1_mdl", StringComparison.OrdinalIgnoreCase))
                    {
                        bestBody = smr;
                        bestVol = float.MaxValue;
                    }
                    else if (vol > bestVol)
                    {
                        bestBody = smr;
                        bestVol = vol;
                    }
                }
            }

            _bodySmr = bestBody;
            if (_bodySmr != null)
            {
                _originalBodyMats = V1Skins.ResolveOrigins(_bodySmr.sharedMaterials);
            }

            bool any = false;
            Bounds bounds = default;
            for (int i = 0; i < rends.Length; i++)
            {
                Renderer r = rends[i];
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (!any) { bounds = r.bounds; any = true; }
                else bounds.Encapsulate(r.bounds);
            }

            if (any && bounds.size.y > 0.01f)
            {
                float scale = 3.0f / bounds.size.y;
                model.transform.localScale = model.transform.localScale * scale;
                any = false;
                for (int i = 0; i < rends.Length; i++)
                {
                    Renderer r = rends[i];
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    if (!any) { bounds = r.bounds; any = true; }
                    else bounds.Encapsulate(r.bounds);
                }
                if (any)
                {
                    model.transform.position += (_turntable.position - bounds.center);
                }
            }
        }

        private void BuildCameraAndLights()
        {
            GameObject camGo = new GameObject("PreviewCamera");
            camGo.transform.SetParent(_stage.transform, false);
            _cam = camGo.AddComponent<Camera>();
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            _cam.cullingMask = 1 << PreviewLayer;
            _cam.fieldOfView = 30f;
            _cam.nearClipPlane = 0.05f;
            _cam.farClipPlane = 50f;
            _cam.allowHDR = false;
            _cam.targetTexture = Texture;

            float fovRad = _cam.fieldOfView * Mathf.Deg2Rad;
            float dist = (3.0f / (2f * Mathf.Tan(fovRad * 0.5f))) * 1.32f;
            camGo.transform.localPosition = new Vector3(0f, 0.08f, -dist);
            camGo.transform.LookAt(_turntable.position);

            GameObject keyGo = new GameObject("KeyLight");
            keyGo.transform.SetParent(_stage.transform, false);
            keyGo.transform.localRotation = Quaternion.Euler(25f, -35f, 0f);
            Light key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.color = new Color(1f, 0.96f, 0.90f);
            key.intensity = 1.55f;
            key.cullingMask = 1 << PreviewLayer;

            GameObject rimGo = new GameObject("RimLight");
            rimGo.transform.SetParent(_stage.transform, false);
            rimGo.transform.localRotation = Quaternion.Euler(15f, 145f, 0f);
            Light rim = rimGo.AddComponent<Light>();
            rim.type = LightType.Directional;
            rim.color = new Color(0.68f, 0.85f, 1f);
            rim.intensity = 0.95f;
            rim.cullingMask = 1 << PreviewLayer;
        }

        public void SetActive(bool visible)
        {
            if (!visible && !_wantVisible && (_stage == null || !_stage.activeSelf) && (_cam == null || !_cam.enabled))
                return;
            _wantVisible = visible;
            if (visible && !IsModelBuilt)
            {
                EnsureBuilt();
                if (IsModelBuilt)
                {
                    UpdateSkin(_lastPreset, _lastBodyColor, _lastWingColor);
                }
            }
            if (_stage != null)
            {
                _stage.SetActive(visible && IsModelBuilt);
            }
            if (_cam != null)
            {
                _cam.enabled = visible && IsModelBuilt;
            }
        }

        public void UpdateSkin(V1SkinPreset preset, Color32 bodyColor, Color32 wingColor)
        {
            _lastPreset = preset;
            _lastBodyColor = bodyColor;
            _lastWingColor = wingColor;
            if (!IsModelBuilt || _bodySmr == null || _originalBodyMats == null) return;
            V1Skins.ApplySkin(_bodySmr, _originalBodyMats, preset, bodyColor, wingColor);
            _appliedMatVersion = V1Skins.MaterialsVersion;
        }

        public void Update(float unscaledDt)
        {
            if (_wantVisible && !IsModelBuilt && _cachedFbxAsset != null)
            {
                EnsureBuilt();
                if (IsModelBuilt)
                {
                    UpdateSkin(_lastPreset, _lastBodyColor, _lastWingColor);
                    if (_stage != null) _stage.SetActive(true);
                    if (_cam != null) _cam.enabled = true;
                }
            }

            if (IsModelBuilt && _appliedMatVersion != V1Skins.MaterialsVersion)
            {
                UpdateSkin(_lastPreset, _lastBodyColor, _lastWingColor);
            }

            if (_stage == null || !_stage.activeSelf || _turntable == null) return;
            _dragging = _dragHandler != null && _dragHandler.IsDragging;
            if (!_dragging)
            {
                _yaw = (_yaw + unscaledDt * 24f) % 360f;
                _turntable.localRotation = Quaternion.Euler(0f, _yaw, 0f);
            }
        }

        public void Dispose()
        {
            IsModelBuilt = false;
            _bodySmr = null;
            _originalBodyMats = null;
            _appliedMatVersion = -1;
            _cam = null;
            _turntable = null;
            if (_stage != null)
            {
                UnityEngine.Object.Destroy(_stage);
                _stage = null;
            }
            if (Texture != null)
            {
                Texture.Release();
                UnityEngine.Object.Destroy(Texture);
                Texture = null;
            }
        }
    }
}