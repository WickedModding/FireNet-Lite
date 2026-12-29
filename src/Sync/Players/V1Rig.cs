using System;
using System.Collections.Generic;
using HarmonyLib;
using UltrakillFullMP.Core;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Rendering;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace UltrakillFullMP.Sync.Players
{
    public enum V1SkinPreset : byte
    {
        V1 = 0,
        V2 = 1,
        V2Enraged = 2,
        Gold = 3,
        Ghost = 4,
        Stealth = 5,
        Custom = 6
    }

    internal static class V1Tuning
    {
        public const float RunClipSpeed = 15f;
        public const float VelocityDamp = 0.04f;
        public const float LegSpeedMin = 0.6f;
        public const float LegSpeedMax = 1.8f;
        public const float LegSpeedEase = 10f;
        public const float SlamLean = 28f;
        public const float HookArmEase = 12f;
        public const float EventFallbackWindow = 0.25f;
    }

    public static class V1Skins
    {
        public static readonly string[] PresetNames =
        {
            "V1", "V2", "V2 ENRAGED", "V1 GOLD", "V1 GHOST", "V1 STEALTH", "CUSTOM"
        };

        public static readonly string[] ColorNames =
        {
            "V1 BLUE", "V2 RED", "CYAN", "GOLD", "EMERALD", "PURPLE", "WHITE", "OBSIDIAN"
        };

        public static readonly Color32[] ColorPalette =
        {
            new Color32(0x2B, 0x5A, 0xA8, 0xFF), // V1 BLUE
            new Color32(0xC8, 0x28, 0x28, 0xFF), // V2 RED
            new Color32(0x00, 0xD4, 0xFF, 0xFF), // CYAN
            new Color32(0xFF, 0xC4, 0x00, 0xFF), // GOLD
            new Color32(0x3C, 0xE8, 0x78, 0xFF), // EMERALD
            new Color32(0xB8, 0x5C, 0xFF, 0xFF), // PURPLE
            new Color32(0xE8, 0xEC, 0xF2, 0xFF), // WHITE
            new Color32(0x22, 0x25, 0x2C, 0xFF)  // OBSIDIAN
        };

        public static void GetPresetDefaults(V1SkinPreset preset, out int bodyIdx, out int wingIdx)
        {
            switch (preset)
            {
                case V1SkinPreset.V1: bodyIdx = 0; wingIdx = 3; break;
                case V1SkinPreset.V2: bodyIdx = 1; wingIdx = 3; break;
                case V1SkinPreset.V2Enraged: bodyIdx = 1; wingIdx = 1; break;
                case V1SkinPreset.Gold: bodyIdx = 3; wingIdx = 3; break;
                case V1SkinPreset.Ghost: bodyIdx = 6; wingIdx = 2; break;
                case V1SkinPreset.Stealth: bodyIdx = 7; wingIdx = 5; break;
                default: bodyIdx = 0; wingIdx = 2; break;
            }
        }

        public static int FindNearestColorIndex(Color32 c)
        {
            int best = 0;
            int bestDist = int.MaxValue;
            for (int i = 0; i < ColorPalette.Length; i++)
            {
                Color32 p = ColorPalette[i];
                int dr = c.r - p.r;
                int dg = c.g - p.g;
                int db = c.b - p.b;
                int d = dr * dr + dg * dg + db * db;
                if (d < bestDist) { bestDist = d; best = i; }
            }
            return best;
        }

        private static readonly HashSet<string> VariantParts = new HashSet<string>
        {
            "Revolver_Cylinder", "MinosRevolver", "MinosRevolver_Cyllinder",
            "Barrel_L", "Barrel_R", "Nailgun New", "ImpactHammer", "Railcannon"
        };

        private static readonly Color[] DefaultVariants =
        {
            new Color(0.25f, 0.65f, 1f),
            new Color(0.3f, 1f, 0.3f),
            new Color(1f, 0.2f, 0.2f),
            new Color(1f, 0.85f, 0.2f)
        };

        public static int MaterialsVersion { get; private set; }
        public static bool HasOfficialV1Material => _v1Mat != null;
        public static bool HasOfficialV1WingMaterial => _v1WingMat != null;
        public static int LocalSkinAppliedCount { get; private set; }
        public static string LastLocalSkinKey { get; private set; } = "";

        private static readonly Dictionary<string, Material> WingMatCache = new Dictionary<string, Material>();
        private static readonly Dictionary<string, Material> BodyMatCache = new Dictionary<string, Material>();
        private static readonly Dictionary<string, Texture2D> HsvTexCache = new Dictionary<string, Texture2D>();
        private struct CachedSourceTex
        {
            public int W;
            public int H;
            public FilterMode Filter;
            public TextureWrapMode Wrap;
            public string Name;
            public Color32[] Pixels;
        }
        private static readonly Dictionary<int, CachedSourceTex> SourceTexCache = new Dictionary<int, CachedSourceTex>();
        private static readonly HashSet<string> LocalArmTextures = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "T_MainArm", "T_Feedbacker", "Blue Arm"
        };
        private static readonly Dictionary<Renderer, (Material[] Original, Material[] Applied)> LocalArms =
            new Dictionary<Renderer, (Material[], Material[])>();
        private static readonly List<Renderer> LocalArmScan = new List<Renderer>(32);
        private static readonly List<Renderer> DeadArmRenderers = new List<Renderer>(8);
        private static Material[] _localBodyOriginal;
        private static SkinnedMeshRenderer _localBodySmr;
        private static bool _localBodyScanned;
        private static bool _localArmsAppliedNonDefault;
        private static string _lastLocalBodyKey = "";
        private static Material[] _localPlatformerOriginal;
        private static SkinnedMeshRenderer _localPlatformerSmr;
        private static string _lastLocalPlatformerKey = "";
        private static string _lastLocalArmsKey = "";
        private static int _lastLocalMatVer = -1;
        private static bool _hasLastLocalSkin;
        private static V1SkinPreset _lastLocalPreset;
        private static Color32 _lastLocalArmBody;
        private static Color32 _lastLocalWingColor;
        private static bool _officialMatsStarted;
        private static AsyncOperationHandle<Material> _v1MatHandle;
        private static AsyncOperationHandle<Material> _v1WingMatHandle;
        private static AsyncOperationHandle<Material> _v2MatHandle;
        private static AsyncOperationHandle<Material> _v2EnragedMatHandle;
        private static Material _v1Mat;
        private static Material _v1WingMat;
        private static Material _v2Mat;
        private static Material _v2EnragedMat;

        public sealed class Part
        {
            public Renderer R;
            public Material[] Default;
            public Material[] Colored;
            public int Weapon;
            public bool Alt;
            public bool Variant;
        }

        public static Color VariantColor(int v)
        {
            try
            {
                ColorBlindSettings cbs = MonoSingleton<ColorBlindSettings>.Instance;
                if (cbs != null && cbs.variationColors != null && v >= 0 && v < cbs.variationColors.Length)
                {
                    return cbs.variationColors[v];
                }
            }
            catch { }
            return DefaultVariants[Mathf.Clamp(v, 0, DefaultVariants.Length - 1)];
        }

        public static List<Part> Collect(GameObject root)
        {
            var parts = new List<Part>();
            if (root == null) return parts;
            foreach (GunColorGetter g in root.GetComponentsInChildren<GunColorGetter>(true))
            {
                if (g == null) continue;
                Renderer r = g.GetComponent<Renderer>();
                if (r == null) continue;
                parts.Add(new Part
                {
                    R = r,
                    Default = g.defaultMaterials != null && g.defaultMaterials.Length > 0 ? (Material[])g.defaultMaterials.Clone() : r.sharedMaterials,
                    Colored = g.coloredMaterials != null ? (Material[])g.coloredMaterials.Clone() : new Material[0],
                    Weapon = g.weaponNumber,
                    Alt = g.altVersion,
                    Variant = VariantParts.Contains(r.name)
                });
            }
            return parts;
        }

        public static void PaintVariant(List<Part> parts, int weapon0Based, bool alt, int variant)
        {
            if (parts == null || weapon0Based < 0 || weapon0Based > 4 || variant < 0) return;
            var block = new MaterialPropertyBlock();
            Color c = VariantColor(variant);
            foreach (Part p in parts)
            {
                if (p == null || p.R == null || !p.Variant || p.Weapon != weapon0Based + 1 || p.Alt != alt) continue;
                try
                {
                    if (p.Default != null && p.Default.Length > 0)
                    {
                        p.R.sharedMaterials = p.Default;
                    }
                    block.Clear();
                    Material m = p.R.sharedMaterial;
                    string prop = m != null && m.HasProperty("_EmissiveColor") ? "_EmissiveColor"
                        : (m != null && m.HasProperty("_EmissionColor") ? "_EmissionColor" : "_Color");
                    block.SetColor(prop, c);
                    p.R.SetPropertyBlock(block);
                }
                catch { }
            }
        }

        public static void PreloadOfficialMaterialsAsync()
        {
            StartLoadOfficialMaterialsAsync();
        }

        private static void StartLoadOfficialMaterialsAsync()
        {
            if (_officialMatsStarted) return;
            _officialMatsStarted = true;
            try
            {
                _v1MatHandle = Addressables.LoadAssetAsync<Material>("Assets/Models/V1/V1.mat");
                _v1MatHandle.Completed += op =>
                {
                    if (op.Status == AsyncOperationStatus.Succeeded && op.Result != null)
                    {
                        _v1Mat = op.Result;
                        MaterialsVersion++;
                        Plugin.Log?.LogInfo("[V1Skins] Loaded official V1.mat asynchronously.");
                    }
                    else
                    {
                        Plugin.Log?.LogWarning("[V1Skins] Async load of V1.mat did not succeed.");
                    }
                };
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[V1Skins] Could not start async load of V1.mat: {ex.Message}");
            }

            try
            {
                _v1WingMatHandle = Addressables.LoadAssetAsync<Material>("Assets/Models/V1/V1Wing.mat");
                _v1WingMatHandle.Completed += op =>
                {
                    if (op.Status == AsyncOperationStatus.Succeeded && op.Result != null)
                    {
                        _v1WingMat = op.Result;
                        MaterialsVersion++;
                        Plugin.Log?.LogInfo("[V1Skins] Loaded official V1Wing.mat asynchronously.");
                    }
                    else
                    {
                        Plugin.Log?.LogWarning("[V1Skins] Async load of V1Wing.mat did not succeed.");
                    }
                };
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[V1Skins] Could not start async load of V1Wing.mat: {ex.Message}");
            }

            try
            {
                _v2MatHandle = Addressables.LoadAssetAsync<Material>("Assets/Models/V1/V2.mat");
                _v2MatHandle.Completed += op =>
                {
                    if (op.Status == AsyncOperationStatus.Succeeded && op.Result != null)
                    {
                        _v2Mat = op.Result;
                        MaterialsVersion++;
                        Plugin.Log?.LogInfo("[V1Skins] Loaded official V2.mat asynchronously.");
                    }
                    else
                    {
                        Plugin.Log?.LogWarning("[V1Skins] Async load of V2.mat did not succeed; using tinted fallback.");
                    }
                };
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[V1Skins] Could not start async load of V2.mat: {ex.Message}");
            }

            try
            {
                _v2EnragedMatHandle = Addressables.LoadAssetAsync<Material>("Assets/Models/V1/V2 Enraged.mat");
                _v2EnragedMatHandle.Completed += op =>
                {
                    if (op.Status == AsyncOperationStatus.Succeeded && op.Result != null)
                    {
                        _v2EnragedMat = op.Result;
                        MaterialsVersion++;
                        Plugin.Log?.LogInfo("[V1Skins] Loaded official V2 Enraged.mat asynchronously.");
                    }
                    else
                    {
                        Plugin.Log?.LogWarning("[V1Skins] Async load of V2 Enraged.mat did not succeed; using tinted fallback.");
                    }
                };
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[V1Skins] Could not start async load of V2 Enraged.mat: {ex.Message}");
            }
        }

        private static readonly Dictionary<Material, Material> OriginOf = new Dictionary<Material, Material>();

        private static Color ReplaceHsvShade(float sat, float val, Color32 target)
        {
            Color.RGBToHSV(target, out float th, out float ts, out float tv);
            return Color.HSVToRGB(th, Mathf.Lerp(sat, ts, 0.8f), Mathf.Clamp01(val * Mathf.Lerp(0.25f, 1.5f, tv)));
        }

        private static Color32 QuantizeColorForTex(Color32 c)
        {
            return new Color32((byte)(c.r & 0xFC), (byte)(c.g & 0xFC), (byte)(c.b & 0xFC), 255);
        }

        private static bool TryGetSourcePixels(Texture src, out CachedSourceTex data)
        {
            int id = src.GetInstanceID();
            if (SourceTexCache.TryGetValue(id, out data) && data.Pixels != null)
                return true;

            RenderTexture rt = null;
            RenderTexture prev = RenderTexture.active;
            try
            {
                int w = Mathf.Clamp(src.width, 64, 512);
                int h = Mathf.Clamp(src.height, 64, 512);
                rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                Texture2D tmp = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
                tmp.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                Color32[] px = tmp.GetPixels32();
                UnityEngine.Object.DestroyImmediate(tmp);

                data = new CachedSourceTex
                {
                    W = w,
                    H = h,
                    Filter = src.filterMode,
                    Wrap = src.wrapMode,
                    Name = src.name ?? "Tex",
                    Pixels = px
                };
                SourceTexCache[id] = data;
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[V1Skins] Failed to read source pixels for '{src.name}': {ex.Message}");
                data = default;
                return false;
            }
            finally
            {
                RenderTexture.active = prev;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
            }
        }

        private static Texture2D RecolourTextureHsv(Texture src, Color32 bodyColor)
        {
            if (src == null || src.width <= 0 || src.height <= 0) return null;
            Color32 qCol = QuantizeColorForTex(bodyColor);
            string key = src.GetInstanceID() + "|" + ColorUtility.ToHtmlStringRGB(qCol);
            if (HsvTexCache.TryGetValue(key, out Texture2D cached) && cached != null)
                return cached;

            if (!TryGetSourcePixels(src, out CachedSourceTex srcData))
                return null;

            try
            {
                Color32[] orig = srcData.Pixels;
                Color32[] px = new Color32[orig.Length];
                for (int i = 0; i < orig.Length; i++)
                {
                    Color32 c = orig[i];
                    Color.RGBToHSV(c, out float hue, out float sat, out float val);
                    // Only recolor V1's blue armor plates & wing mounts; preserve dark metal joints, shading, and yellow lights/eyes.
                    if (sat > 0.14f && hue > 0.50f && hue < 0.78f)
                    {
                        Color o = ReplaceHsvShade(sat, val, bodyColor);
                        px[i] = new Color32((byte)(o.r * 255f), (byte)(o.g * 255f), (byte)(o.b * 255f), c.a);
                    }
                    else
                    {
                        px[i] = c;
                    }
                }
                Texture2D copy = new Texture2D(srcData.W, srcData.H, TextureFormat.RGBA32, true, false)
                {
                    filterMode = srcData.Filter,
                    wrapMode = srcData.Wrap,
                    name = srcData.Name + " (UKMP HSV)",
                    hideFlags = HideFlags.HideAndDontSave
                };
                copy.SetPixels32(px);
                copy.Apply(true, true);
                HsvTexCache[key] = copy;
                return copy;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[V1Skins] HSV recolor failed for '{src.name}': {ex.Message}");
                return null;
            }
        }

        private static bool IsLocalArmMaterial(Material m)
        {
            if (m == null || !m.HasProperty("_MainTex")) return false;
            Texture t = m.GetTexture("_MainTex");
            return t != null && LocalArmTextures.Contains(t.name);
        }

        private static bool AnyLocalArmMaterial(Material[] mats)
        {
            if (mats == null) return false;
            for (int i = 0; i < mats.Length; i++)
            {
                if (IsLocalArmMaterial(mats[i])) return true;
            }
            return false;
        }

        private static bool SameMaterials(Material[] a, Material[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        private static Material GetHsvBodyMaterial(Material src, V1SkinPreset preset, Color32 bodyColor)
        {
            Color32 qCol = QuantizeColorForTex(bodyColor);
            string key = src.GetInstanceID() + "|HSV|" + (int)preset + "|" + ColorUtility.ToHtmlStringRGB(qCol);
            if (!BodyMatCache.TryGetValue(key, out Material cached) || cached == null)
            {
                cached = new Material(src)
                {
                    name = src.name + $" (UKMP {preset} HSV)",
                    hideFlags = HideFlags.HideAndDontSave
                };
                Texture srcTex = src.HasProperty("_MainTex") ? src.GetTexture("_MainTex") : null;
                Texture2D recolored = RecolourTextureHsv(srcTex, bodyColor);
                if (recolored != null && cached.HasProperty("_MainTex"))
                {
                    cached.SetTexture("_MainTex", recolored);
                }
                if (preset == V1SkinPreset.V2Enraged)
                {
                    Color glow = new Color(1f, 0.15f, 0.12f, 1f);
                    if (cached.HasProperty("_EmissiveColor")) cached.SetColor("_EmissiveColor", glow);
                    else if (cached.HasProperty("_EmissionColor"))
                    {
                        cached.EnableKeyword("_EMISSION");
                        cached.SetColor("_EmissionColor", glow);
                    }
                }
                BodyMatCache[key] = cached;
                OriginOf[cached] = src;
            }
            return cached;
        }

        public static void ApplyLocalPlayerSkin(V1SkinPreset preset, Color32 bodyColor, Color32 wingColor, bool force = false)
        {
            if (preset == V1SkinPreset.V2 || preset == V1SkinPreset.V2Enraged)
            {
                StartLoadOfficialMaterialsAsync();
            }

            Color32 effectiveArmBody = bodyColor;
            if (preset == V1SkinPreset.V2 || preset == V1SkinPreset.V2Enraged)
            {
                effectiveArmBody = ColorPalette[1]; // V2 Red on first-person arm plates
            }

            bool matVerChanged = _lastLocalMatVer != MaterialsVersion;
            bool skinChanged = !_hasLastLocalSkin ||
                _lastLocalPreset != preset ||
                _lastLocalArmBody.r != effectiveArmBody.r || _lastLocalArmBody.g != effectiveArmBody.g || _lastLocalArmBody.b != effectiveArmBody.b ||
                _lastLocalWingColor.r != wingColor.r || _lastLocalWingColor.g != wingColor.g || _lastLocalWingColor.b != wingColor.b;

            bool needPlatformerInit = MonoSingleton<PlatformerMovement>.Instance != null && _localPlatformerSmr == null;
            bool needBodyInit = !_localBodyScanned && MonoSingleton<PlayerAnimations>.Instance != null;
            if (!force && !matVerChanged && !skinChanged && !needBodyInit && !needPlatformerInit)
            {
                return;
            }

            _hasLastLocalSkin = true;
            _lastLocalPreset = preset;
            _lastLocalArmBody = effectiveArmBody;
            _lastLocalWingColor = wingColor;
            _lastLocalMatVer = MaterialsVersion;
            string key = $"{(int)preset}|{ColorUtility.ToHtmlStringRGB(effectiveArmBody)}|{ColorUtility.ToHtmlStringRGB(wingColor)}";

            // 1. Local first-person arms (skip entirely when using default V1 skin and no custom skin was ever applied!)
            bool isPlain = preset == V1SkinPreset.V1;
            if ((force || matVerChanged || key != _lastLocalArmsKey) && (!isPlain || _localArmsAppliedNonDefault))
            {
                _lastLocalArmsKey = key;
                try
                {
                    LocalArmScan.Clear();
                    GunControl gc = MonoSingleton<GunControl>.Instance;
                    FistControl fc = MonoSingleton<FistControl>.Instance;
                    if (gc != null) LocalArmScan.AddRange(gc.GetComponentsInChildren<Renderer>(true));
                    if (fc != null) LocalArmScan.AddRange(fc.GetComponentsInChildren<Renderer>(true));

                    DeadArmRenderers.Clear();
                    foreach (var r in LocalArms.Keys)
                    {
                        if (r == null) DeadArmRenderers.Add(r);
                    }
                    for (int i = 0; i < DeadArmRenderers.Count; i++) LocalArms.Remove(DeadArmRenderers[i]);

                    int touched = 0;
                    for (int i = 0; i < LocalArmScan.Count; i++)
                    {
                        Renderer r = LocalArmScan[i];
                        if (r == null || (!(r is SkinnedMeshRenderer) && !(r is MeshRenderer))) continue;
                        Material[] has = r.sharedMaterials;
                        LocalArms.TryGetValue(r, out var prev);
                        Material[] original = (prev.Applied != null && SameMaterials(has, prev.Applied))
                            ? prev.Original
                            : ResolveOrigins(has);
                        if (!AnyLocalArmMaterial(original))
                        {
                            LocalArms.Remove(r);
                            continue;
                        }
                        Material[] want = original;
                        if (!isPlain)
                        {
                            want = new Material[original.Length];
                            for (int m = 0; m < original.Length; m++)
                            {
                                Material origMat = Origin(original[m]);
                                want[m] = IsLocalArmMaterial(origMat) ? GetHsvBodyMaterial(origMat, preset, effectiveArmBody) : origMat;
                            }
                        }
                        if (!SameMaterials(has, want))
                        {
                            r.sharedMaterials = want;
                        }
                        LocalArms[r] = (original, want);
                        touched++;
                    }
                    if (!isPlain && touched > 0) _localArmsAppliedNonDefault = true;
                    else if (isPlain) _localArmsAppliedNonDefault = false;
                    if (touched > 0)
                    {
                        LocalSkinAppliedCount++;
                        LastLocalSkinKey = key;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"[V1Skins] Failed to skin local first-person arms: {ex.Message}");
                }
            }

            // 2. Local 3D V1 body (PlayerAnimations / third-person)
            try
            {
                PlayerAnimations pa = MonoSingleton<PlayerAnimations>.Instance;
                if (pa != null)
                {
                    if (!_localBodyScanned || (_localBodySmr != null && (_localBodySmr.transform == null || !_localBodySmr.transform.IsChildOf(pa.transform))))
                    {
                        _localBodyScanned = true;
                        _localBodySmr = null;
                        _localBodyOriginal = null;
                        foreach (SkinnedMeshRenderer smr in pa.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        {
                            if (smr != null && smr.name == "v1_mdl")
                            {
                                _localBodySmr = smr;
                                _localBodyOriginal = ResolveOrigins(smr.sharedMaterials);
                                _lastLocalBodyKey = "";
                                break;
                            }
                        }
                    }
                    if (_localBodySmr != null && _localBodyOriginal != null && (force || matVerChanged || key != _lastLocalBodyKey))
                    {
                        _lastLocalBodyKey = key;
                        ApplySkin(_localBodySmr, _localBodyOriginal, preset, effectiveArmBody, wingColor);
                        LocalSkinAppliedCount++;
                        LastLocalSkinKey = key;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[V1Skins] Failed to skin local 3D V1 body: {ex.Message}");
            }
            // 3. Local 4-S Platformer V1 body (preserve submeshes 1..N-1 for UpdateWings() property blocks)
            try
            {
                PlatformerMovement pm = MonoSingleton<PlatformerMovement>.Instance;
                if (pm != null)
                {
                    Transform pRoot = pm.playerModel != null ? pm.playerModel : pm.transform;
                    if (_localPlatformerSmr == null || _localPlatformerSmr.transform == null || !_localPlatformerSmr.transform.IsChildOf(pm.transform))
                    {
                        _localPlatformerSmr = pRoot.GetComponentInChildren<SkinnedMeshRenderer>(true);
                        _localPlatformerOriginal = _localPlatformerSmr != null ? ResolveOrigins(_localPlatformerSmr.sharedMaterials) : null;
                        _lastLocalPlatformerKey = "";
                    }
                    if (_localPlatformerSmr != null && _localPlatformerOriginal != null && (force || matVerChanged || key != _lastLocalPlatformerKey))
                    {
                        _lastLocalPlatformerKey = key;
                        ApplyPlatformerBodySkin(_localPlatformerSmr, _localPlatformerOriginal, preset, effectiveArmBody);
                        LocalSkinAppliedCount++;
                        LastLocalSkinKey = key;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[V1Skins] Failed to skin local 4-S Platformer V1 body: {ex.Message}");
            }
        }

        public static void ApplyPlatformerBodySkin(SkinnedMeshRenderer smr, Material[] originalMats, V1SkinPreset preset, Color32 bodyColor)
        {
            if (smr == null || originalMats == null || originalMats.Length == 0) return;
            StartLoadOfficialMaterialsAsync();

            var mats = new Material[originalMats.Length];
            for (int i = 0; i < originalMats.Length; i++)
            {
                mats[i] = Origin(originalMats[i]);
            }

            // Replace ONLY submesh 0 (body armor); keep submeshes 1..N-1 intact for PlatformerMovement.UpdateWings()
            Material src = mats[0];
            if (src != null)
            {
                if ((!src.HasProperty("_MainTex") || src.GetTexture("_MainTex") == null) && _v1Mat != null)
                {
                    if (!OriginOf.ContainsKey(_v1Mat)) OriginOf[_v1Mat] = src;
                    src = _v1Mat;
                }

                if (preset == V1SkinPreset.V1)
                {
                    mats[0] = src;
                }
                else if (preset == V1SkinPreset.V2 && _v2Mat != null)
                {
                    if (!OriginOf.ContainsKey(_v2Mat)) OriginOf[_v2Mat] = src;
                    mats[0] = _v2Mat;
                }
                else if (preset == V1SkinPreset.V2Enraged && _v2EnragedMat != null)
                {
                    if (!OriginOf.ContainsKey(_v2EnragedMat)) OriginOf[_v2EnragedMat] = src;
                    mats[0] = _v2EnragedMat;
                }
                else
                {
                    Color32 col = (preset == V1SkinPreset.V2 || preset == V1SkinPreset.V2Enraged) ? ColorPalette[1] : bodyColor;
                    mats[0] = GetHsvBodyMaterial(src, preset, col);
                }
            }

            // Also recolor blue wing mount plates on wing submeshes (keeping _EmissiveColor untouched for UpdateWings())
            if (preset != V1SkinPreset.V1)
            {
                Color32 mountCol = (preset == V1SkinPreset.V2 || preset == V1SkinPreset.V2Enraged)
                    ? new Color32(0xC8, 0x26, 0x1E, 0xFF)
                    : bodyColor;
                for (int i = 1; i < mats.Length; i++)
                {
                    Material wSrc = mats[i];
                    if (wSrc == null || wSrc.name == null || wSrc.name.IndexOf("Wing", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if ((!wSrc.HasProperty("_MainTex") || wSrc.GetTexture("_MainTex") == null) && _v1WingMat != null)
                    {
                        if (!OriginOf.ContainsKey(_v1WingMat)) OriginOf[_v1WingMat] = wSrc;
                        wSrc = _v1WingMat;
                    }
                    string wKey = wSrc.GetInstanceID() + "|PLATMOUNT|" + ColorUtility.ToHtmlStringRGB(QuantizeColorForTex(mountCol));
                    if (!WingMatCache.TryGetValue(wKey, out Material wCached) || wCached == null)
                    {
                        wCached = new Material(wSrc) { name = wSrc.name + " (UKMP Mount)", hideFlags = HideFlags.HideAndDontSave };
                        Texture wTex = wSrc.HasProperty("_MainTex") ? wSrc.GetTexture("_MainTex") : null;
                        Texture2D rec = RecolourTextureHsv(wTex, mountCol);
                        if (rec != null && wCached.HasProperty("_MainTex")) wCached.SetTexture("_MainTex", rec);
                        WingMatCache[wKey] = wCached;
                        OriginOf[wCached] = wSrc;
                    }
                    mats[i] = wCached;
                }
            }

            smr.sharedMaterials = mats;
        }

        public static void OnSceneLoaded()
        {
            LocalArms.Clear();
            _localBodySmr = null;
            _localBodyOriginal = null;
            _localBodyScanned = false;
            _localArmsAppliedNonDefault = false;
            _localPlatformerSmr = null;
            _localPlatformerOriginal = null;
            _lastLocalArmsKey = "";
            _lastLocalBodyKey = "";
            _lastLocalPlatformerKey = "";
            _hasLastLocalSkin = false;
        }

        public static void ApplyWingColor(SkinnedMeshRenderer bodySmr, Material[] originalMats, Color32 wingColor)
        {
            ApplySkin(bodySmr, originalMats, V1SkinPreset.V1, ColorPalette[0], wingColor);
        }

        public static void ApplySkin(SkinnedMeshRenderer bodySmr, Material[] originalMats, V1SkinPreset preset, Color32 bodyColor, Color32 wingColor)
        {
            if (bodySmr == null || originalMats == null || originalMats.Length == 0) return;
            StartLoadOfficialMaterialsAsync();

            var mats = new Material[originalMats.Length];
            for (int i = 0; i < originalMats.Length; i++)
            {
                Material src = Origin(originalMats[i]);
                if (src == null)
                {
                    mats[i] = null;
                    continue;
                }
                bool isWing = src.name != null && src.name.IndexOf("Wing", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isWing)
                {
                    if ((!src.HasProperty("_MainTex") || src.GetTexture("_MainTex") == null) && _v1WingMat != null)
                    {
                        if (!OriginOf.ContainsKey(_v1WingMat)) OriginOf[_v1WingMat] = src;
                        src = _v1WingMat;
                    }
                    bool recolorMount = preset != V1SkinPreset.V1;
                    Color32 mountBodyColor = (preset == V1SkinPreset.V2 || preset == V1SkinPreset.V2Enraged)
                        ? new Color32(0xC8, 0x26, 0x1E, 0xFF)
                        : bodyColor;
                    string mountHex = recolorMount ? ColorUtility.ToHtmlStringRGB(QuantizeColorForTex(mountBodyColor)) : "ORIG";
                    string key = src.GetInstanceID() + "|" + mountHex + "|" + ColorUtility.ToHtmlStringRGB(wingColor);
                    if (!WingMatCache.TryGetValue(key, out Material cached) || cached == null)
                    {
                        cached = new Material(src) { name = src.name + " (UKMP Wing)", hideFlags = HideFlags.HideAndDontSave };
                        if (recolorMount && src.HasProperty("_MainTex"))
                        {
                            Texture srcTex = src.GetTexture("_MainTex");
                            Texture2D recoloredMount = RecolourTextureHsv(srcTex, mountBodyColor);
                            if (recoloredMount != null)
                            {
                                cached.SetTexture("_MainTex", recoloredMount);
                            }
                        }
                        if (cached.HasProperty("_EmissiveColor"))
                        {
                            cached.SetColor("_EmissiveColor", wingColor);
                        }
                        else if (cached.HasProperty("_EmissionColor"))
                        {
                            cached.EnableKeyword("_EMISSION");
                            cached.SetColor("_EmissionColor", wingColor);
                        }
                        else if (cached.HasProperty("_Color"))
                        {
                            cached.SetColor("_Color", wingColor);
                        }
                        WingMatCache[key] = cached;
                        OriginOf[cached] = src;
                    }
                    mats[i] = cached;
                    continue;
                }

                // Body armor material: substitute official V1.mat when raw FBX material has no _MainTex
                if ((!src.HasProperty("_MainTex") || src.GetTexture("_MainTex") == null) && _v1Mat != null)
                {
                    if (!OriginOf.ContainsKey(_v1Mat)) OriginOf[_v1Mat] = src;
                    src = _v1Mat;
                }

                if (preset == V1SkinPreset.V1)
                {
                    mats[i] = src;
                }
                else if (preset == V1SkinPreset.V2 && _v2Mat != null)
                {
                    if (!OriginOf.ContainsKey(_v2Mat)) OriginOf[_v2Mat] = src;
                    mats[i] = _v2Mat;
                }
                else if (preset == V1SkinPreset.V2Enraged && _v2EnragedMat != null)
                {
                    if (!OriginOf.ContainsKey(_v2EnragedMat)) OriginOf[_v2EnragedMat] = src;
                    mats[i] = _v2EnragedMat;
                }
                else
                {
                    Color32 col = (preset == V1SkinPreset.V2 || preset == V1SkinPreset.V2Enraged) ? ColorPalette[1] : bodyColor;
                    mats[i] = GetHsvBodyMaterial(src, preset, col);
                }
            }
            bodySmr.sharedMaterials = mats;
        }

        public static Material[] ResolveOrigins(Material[] mats)
        {
            if (mats == null) return new Material[0];
            var o = new Material[mats.Length];
            for (int i = 0; i < mats.Length; i++) o[i] = Origin(mats[i]);
            return o;
        }

        private static Material Origin(Material m)
        {
            for (int i = 0; i < 4 && m != null && OriginOf.TryGetValue(m, out Material o) && o != null; i++)
            {
                m = o;
            }
            return m;
        }

        public static void ClearCaches()
        {
            WingMatCache.Clear();
            BodyMatCache.Clear();
            HsvTexCache.Clear();
            SourceTexCache.Clear();
            OriginOf.Clear();
            OnSceneLoaded();
        }
    }

    internal sealed class V1Motion
    {
        private Transform _found;
        private Transform _leftFoot;
        private Transform _rightFoot;
        private float _lean;
        private float _roll;
        private float _twist;
        private float _swing;
        private float _legSpan = 1f;
        private float _lastYaw;
        private float _turn;
        private float _kickPitch;
        private float _kickYaw;
        private float _breath;
        private bool _haveYaw;
        private float _legSpeed = 1f;
        private float _hookArm;

        public void Kick(float pitch, float yaw)
        {
            _kickPitch = Mathf.Max(_kickPitch, pitch);
            _kickYaw += yaw;
        }

        public void Run(
            Transform body,
            Transform basis,
            Vector3 velocity,
            bool ground,
            bool still,
            Transform chest,
            Transform head,
            Transform rightArm,
            Transform leftArm,
            bool leftFree,
            Animator anim,
            float dt,
            bool slam,
            bool hooked,
            Vector3 look,
            float legScale = 1f)
        {
            if (body == null || basis == null || chest == null || head == null || rightArm == null) return;
            if (body != _found) FindFeet(body);

            dt = Mathf.Clamp(dt, 1e-4f, 0.1f);
            Vector3 local = basis.InverseTransformDirection(velocity);
            float speed = new Vector2(local.x, local.z).magnitude;
            float run = ground && !still ? Mathf.Clamp01(speed / 16f) : 0f;

            float yaw = basis.eulerAngles.y;
            float yawRate = _haveYaw ? Mathf.DeltaAngle(_lastYaw, yaw) / dt : 0f;
            _lastYaw = yaw;
            _haveYaw = true;
            _turn = Mathf.Lerp(_turn, Mathf.Clamp(yawRate / 240f, -1f, 1f), 1f - Mathf.Exp(-dt * 8f));

            float stride = 0f;
            if (_leftFoot != null && _rightFoot != null)
            {
                float ahead = Vector3.Dot(_leftFoot.position - _rightFoot.position, basis.forward);
                _legSpan = Mathf.Max(_legSpan * (1f - dt * 0.5f), Mathf.Abs(ahead), 0.3f);
                stride = Mathf.Clamp(ahead / _legSpan, -1f, 1f);
            }

            float k = 1f - Mathf.Exp(-dt * 12f);
            float leanTo = slam ? V1Tuning.SlamLean
                : ground ? Mathf.Clamp(local.z / 16f, -1f, 1f) * 15f * (still ? 0f : 1f)
                : Mathf.Clamp(-local.y * 0.5f, -14f, 12f);
            float rollTo = slam ? 0f : Mathf.Clamp(-local.x / 16f, -1f, 1f) * (ground ? 10f : 6f) - _turn * 10f * Mathf.Max(run, 0.3f);
            _lean = Mathf.Lerp(_lean, leanTo, k);
            _roll = Mathf.Lerp(_roll, rollTo, k);
            _twist = Mathf.Lerp(_twist, -stride * 14f * run, 1f - Mathf.Exp(-dt * 20f));
            _swing = Mathf.Lerp(_swing, stride * 38f * run, 1f - Mathf.Exp(-dt * 20f));
            _kickPitch = Mathf.MoveTowards(_kickPitch, 0f, dt * Mathf.Max(40f, _kickPitch * 9f));
            _kickYaw = Mathf.MoveTowards(_kickYaw, 0f, dt * Mathf.Max(60f, Mathf.Abs(_kickYaw) * 8f));

            _breath += dt * Mathf.Lerp(1.6f, 4f, run);
            float breathe = Mathf.Sin(_breath) * Mathf.Lerp(1.8f, 0.6f, run) * (ground ? 1f : 0.3f);

            Quaternion headAim = head.rotation;
            Quaternion armAim = rightArm.rotation;
            Transform aimer = rightArm.childCount > 0 ? rightArm.GetChild(0) : null;
            Quaternion aimerAim = aimer != null ? aimer.rotation : Quaternion.identity;

            chest.rotation = Quaternion.AngleAxis(_twist + _kickYaw, basis.up)
                * Quaternion.AngleAxis(_lean + breathe - _kickPitch, basis.right)
                * Quaternion.AngleAxis(_roll, basis.forward)
                * chest.rotation;
            head.rotation = headAim;
            rightArm.rotation = armAim;
            if (aimer != null) aimer.rotation = aimerAim;

            if (leftArm != null && leftFree)
            {
                float air = ground ? 0f : -25f;
                leftArm.rotation = Quaternion.AngleAxis(_swing + air + breathe * 2f, basis.right) * leftArm.rotation;
                _hookArm = Mathf.Lerp(_hookArm, hooked ? 1f : 0f, 1f - Mathf.Exp(-dt * V1Tuning.HookArmEase));
                if (_hookArm > 0.01f && look.sqrMagnitude > 0.01f)
                {
                    Quaternion reach = Quaternion.LookRotation(look, basis.up) * Quaternion.AngleAxis(90f, Vector3.right) * Quaternion.AngleAxis(180f, Vector3.up);
                    leftArm.rotation = Quaternion.Slerp(leftArm.rotation, reach, _hookArm);
                }
            }
            else
            {
                _hookArm = 0f;
            }

            if (anim != null)
            {
                float want = run < 0.2f ? 1f
                    : Mathf.Clamp(Mathf.Max(1f, speed / V1Tuning.RunClipSpeed) / Mathf.Max(legScale, 0.1f), V1Tuning.LegSpeedMin, V1Tuning.LegSpeedMax);
                _legSpeed = Mathf.Lerp(_legSpeed, want, 1f - Mathf.Exp(-dt * V1Tuning.LegSpeedEase));
                anim.speed = _legSpeed;
            }
        }

        private void FindFeet(Transform body)
        {
            _found = body;
            _leftFoot = null;
            _rightFoot = null;
            int bestL = 0;
            int bestR = 0;
            foreach (Transform t in body.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                int rank = n.Contains("foot") || n.Contains("ankle") ? 3
                    : (n.Contains("calf") || n.Contains("shin") || n.Contains("knee") || n.Contains("lowerleg") ? 2
                    : (n.Contains("leg") || n.Contains("thigh") ? 1 : 0));
                if (rank == 0) continue;
                int side = Side(n);
                if (side < 0 && rank > bestL)
                {
                    bestL = rank;
                    _leftFoot = t;
                }
                else if (side > 0 && rank > bestR)
                {
                    bestR = rank;
                    _rightFoot = t;
                }
            }
        }

        private static int Side(string n)
        {
            if (n.Contains("left") || n.EndsWith(".l") || n.EndsWith("_l") || n.EndsWith(" l") || n.StartsWith("l_") || n.StartsWith("l.") || n.Contains("_l_") || n.Contains(".l."))
                return -1;
            if (n.Contains("right") || n.EndsWith(".r") || n.EndsWith("_r") || n.EndsWith(" r") || n.StartsWith("r_") || n.StartsWith("r.") || n.Contains("_r_") || n.Contains(".r."))
                return 1;
            return 0;
        }
    }

    internal sealed class V1VariantGuns
    {
        private readonly GameObject[] _weapons;
        private readonly GameObject[] _altWeapons;
        private readonly Renderer[][] _baseParts = new Renderer[10][];
        private readonly Dictionary<string, GameObject> _models = new Dictionary<string, GameObject>();
        private string _key = "";
        private static readonly HashSet<string> Failed = new HashSet<string>();
        private static readonly Dictionary<string, GameObject> LoadedPrefabs = new Dictionary<string, GameObject>();
        private static readonly HashSet<string> LoadingKeys = new HashSet<string>();
        private static int _prefabVersion;
        private int _seenPrefabVersion = -1;
        private static readonly HashSet<string> ExtraParts = new HashSet<string> { "Chainsaw", "Chainsaw_Blade", "Spear", "Blade (1)" };
        private static readonly Dictionary<Material, Material> WorldLitCache = new Dictionary<Material, Material>();

        private GameObject _checking;
        private Transform _checkBone;
        private float _checkAt;

        public List<V1Skins.Part> Made = new List<V1Skins.Part>();

        public V1VariantGuns(GameObject[] weapons, GameObject[] altWeapons)
        {
            _weapons = weapons ?? new GameObject[0];
            _altWeapons = altWeapons ?? new GameObject[0];
            for (int i = 0; i < 5; i++)
            {
                _baseParts[i] = i < _weapons.Length && _weapons[i] != null ? _weapons[i].GetComponentsInChildren<Renderer>(true) : new Renderer[0];
                _baseParts[i + 5] = i < _altWeapons.Length && _altWeapons[i] != null ? _altWeapons[i].GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            }
        }

        public bool Show(byte weapon, bool alt, int variant)
        {
            if (_seenPrefabVersion != _prefabVersion)
            {
                _seenPrefabVersion = _prefabVersion;
                _key = "";
            }
            string want = weapon > 4 || variant < 0 || variant > 2 || !V1BodyRig.EnableVariantGuns ? "" : $"{weapon}|{alt}|{variant}";
            if (want == _key)
            {
                if (_checking != null && Time.unscaledTime > _checkAt) Check();
                return false;
            }
            _checking = null;

            foreach (GameObject m in _models.Values)
            {
                if (m != null) m.SetActive(false);
            }
            for (int i = 0; i < _baseParts.Length; i++)
            {
                Renderer[] list = _baseParts[i];
                for (int j = 0; j < list.Length; j++)
                {
                    if (list[j] != null) list[j].forceRenderingOff = false;
                }
            }
            if (want.Length == 0) { _key = want; return false; }

            GameObject[] set = alt ? _altWeapons : _weapons;
            GameObject holder = weapon < set.Length ? set[weapon] : null;
            if (holder == null) { _key = want; return false; }

            bool made = false;
            if (!_models.TryGetValue(want, out GameObject model))
            {
                if (Failed.Contains(want))
                {
                    _models[want] = null;
                    model = null;
                }
                else
                {
                    GameObject prefab = TryGetPrefabAsync(weapon, alt, variant, want);
                    if (prefab == null)
                    {
                        if (Failed.Contains(want)) _models[want] = null;
                        // Keep base weapon visible until async Addressables load completes (never block or pump re-entrantly!)
                        return false;
                    }
                    model = Make(weapon, alt, variant, holder, want, prefab);
                    _models[want] = model;
                    made = model != null;
                    if (made)
                    {
                        _checking = model;
                        _checkBone = model.transform.parent;
                        _checkAt = Time.unscaledTime + 0.4f;
                    }
                }
            }
            _key = want;
            if (model == null) return false;

            model.SetActive(true);
            foreach (Renderer r in _baseParts[weapon + (alt ? 5 : 0)])
            {
                if (r != null) r.forceRenderingOff = true;
            }
            return made;
        }

        private void Check()
        {
            GameObject model = _checking;
            _checking = null;
            if (model == null || _checkBone == null || !_checkBone.gameObject.activeInHierarchy) return;

            string wrong = null;
            if (!model.activeInHierarchy)
            {
                wrong = "switched off";
            }
            else
            {
                bool any = false;
                Bounds b = default;
                foreach (Renderer r in model.GetComponentsInChildren<Renderer>(false))
                {
                    if (!r.enabled) continue;
                    if (!any) { b = r.bounds; any = true; }
                    else b.Encapsulate(r.bounds);
                }
                float far = any ? (b.center - _checkBone.position).magnitude : 0f;
                float size = any ? b.size.magnitude : 0f;
                if (!any) wrong = "nothing drawn";
                else if (far > 4f || size > 12f || size < 0.05f) wrong = $"{far:0.0} from hand, {size:0.00} across";
            }
            if (wrong == null) return;

            Plugin.Log?.LogWarning($"[V1Body] Variant gun '{model.name}' came out wrong ({wrong}); using base third-person gun.");
            string was = _key;
            Failed.Add(was);
            _models[was] = null;
            UnityEngine.Object.Destroy(model);
            _key = "";
            string[] k = was.Split('|');
            if (k.Length == 3 && byte.TryParse(k[0], out byte w) && bool.TryParse(k[1], out bool a) && int.TryParse(k[2], out int v))
            {
                Show(w, a, v);
            }
        }

        private GameObject Make(int weapon, bool alt, int variant, GameObject holder, string want, GameObject prefab)
        {
            var box = new GameObject("UKMP_VariantGun_Temp");
            box.SetActive(false);
            try
            {
                if (prefab == null) throw new Exception("No prefab loaded for variant gun");

                GameObject inst;
                using (PerfProfiler.EnterExternalGameCall())
                {
                    inst = UnityEngine.Object.Instantiate(prefab, box.transform, false);
                }
                inst.name = $"{prefab.name} (UKMP third person)";
                foreach (Canvas c in inst.GetComponentsInChildren<Canvas>(true))
                {
                    if (c != null) UnityEngine.Object.DestroyImmediate(c.gameObject);
                }

                var keep = new HashSet<Renderer>();
                foreach (GunColorGetter g in inst.GetComponentsInChildren<GunColorGetter>(true))
                {
                    if (g == null) continue;
                    Renderer r = g.GetComponent<Renderer>();
                    if (r is MeshRenderer || r is SkinnedMeshRenderer) keep.Add(r);
                }
                foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    if ((r is MeshRenderer || r is SkinnedMeshRenderer) && ExtraParts.Contains(r.name)) keep.Add(r);
                }

                Transform mine = null;
                Transform theirs = null;
                var holderParts = new List<SkinnedMeshRenderer>();
                foreach (SkinnedMeshRenderer hp in holder.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (!IsOurs(hp.transform)) holderParts.Add(hp);
                }
                foreach (Renderer r in keep)
                {
                    if (!(r is SkinnedMeshRenderer smr)) continue;
                    foreach (SkinnedMeshRenderer other in holderParts)
                    {
                        if (other.name != smr.name || other.bones == null || smr.bones == null || other.bones.Length != smr.bones.Length) continue;
                        for (int b = 0; b < smr.bones.Length && mine == null; b++)
                        {
                            if (smr.bones[b] != null && other.bones[b] != null && smr.bones[b].name == other.bones[b].name)
                            {
                                mine = smr.bones[b];
                                theirs = other.bones[b];
                            }
                        }
                        if (mine != null) break;
                    }
                    if (mine != null) break;
                }
                if (mine == null)
                {
                    foreach (Renderer r in keep)
                    {
                        if (r is SkinnedMeshRenderer smr)
                        {
                            foreach (Transform cand in new[] { smr.rootBone, smr.transform })
                            {
                                Transform t = cand != null ? FindIn(holder.transform, cand.name) : null;
                                if (t != null && mine == null)
                                {
                                    mine = cand;
                                    theirs = t;
                                }
                            }
                        }
                    }
                }
                if (mine == null || theirs == null) throw new Exception("No matching bone found on third-person gun");

                Matrix4x4 local = mine.worldToLocalMatrix * inst.transform.localToWorldMatrix;
                List<V1Skins.Part> parts = V1Skins.Collect(inst);
                parts.RemoveAll(part => !keep.Contains(part.R));
                foreach (V1Skins.Part part in parts)
                {
                    part.Default = WorldLit(part.Default);
                    part.Colored = WorldLit(part.Colored);
                }
                foreach (ParticleSystem ps in inst.GetComponentsInChildren<ParticleSystem>(true))
                {
                    ParticleSystem.EmissionModule em = ps.emission;
                    em.enabled = false;
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
                using (PerfProfiler.EnterExternalGameCall())
                {
                    V1BodyRig.Strip(inst);
                }
                foreach (Animator a in inst.GetComponentsInChildren<Animator>(true))
                {
                    UnityEngine.Object.DestroyImmediate(a);
                }
                foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    if (!keep.Contains(r))
                    {
                        r.enabled = false;
                        continue;
                    }
                    for (Transform up = r.transform; up != null && up != inst.transform; up = up.parent)
                    {
                        up.gameObject.SetActive(true);
                    }
                    r.enabled = true;
                    r.forceRenderingOff = false;
                    r.sharedMaterials = WorldLit(r.sharedMaterials);
                    r.shadowCastingMode = ShadowCastingMode.On;
                    if (r is SkinnedMeshRenderer s2) s2.updateWhenOffscreen = true;
                }
                foreach (Transform t in inst.GetComponentsInChildren<Transform>(true))
                {
                    t.gameObject.layer = 0;
                }

                Transform it = inst.transform;
                it.SetParent(theirs, false);
                Vector3 x = local.GetColumn(0);
                Vector3 y = local.GetColumn(1);
                Vector3 z = local.GetColumn(2);
                it.localPosition = local.GetColumn(3);
                it.localRotation = Quaternion.LookRotation(z, y);
                float sx = Vector3.Dot(Vector3.Cross(y, z), x) < 0f ? -x.magnitude : x.magnitude;
                it.localScale = new Vector3(sx, y.magnitude, z.magnitude);
                Made = parts;
                return inst;
            }
            catch (Exception ex)
            {
                Failed.Add(want);
                Plugin.Log?.LogWarning($"[V1Body] Variant gun fallback (w={weapon}, alt={alt}, v={variant}): {ex.Message}");
                return null;
            }
            finally
            {
                UnityEngine.Object.Destroy(box);
            }
        }

        private static GameObject TryGetPrefabAsync(int weapon, bool alt, int variant, string want)
        {
            if (LoadedPrefabs.TryGetValue(want, out GameObject cached))
                return cached;
            if (LoadingKeys.Contains(want) || Failed.Contains(want))
                return null;
            try
            {
                GunSetter gs = MonoSingleton<GunSetter>.Instance;
                if (gs == null) return null;
                AssetReference[][] byVariant;
                switch (weapon)
                {
                    case 0: byVariant = new[] { gs.revolverPierce, gs.revolverRicochet, gs.revolverTwirl }; break;
                    case 1: byVariant = new[] { gs.shotgunGrenade, gs.shotgunPump, gs.shotgunRed }; break;
                    case 2: byVariant = new[] { gs.nailMagnet, gs.nailOverheat, gs.nailRed }; break;
                    case 3: byVariant = new[] { gs.railCannon, gs.railHarpoon, gs.railMalicious }; break;
                    case 4: byVariant = new[] { gs.rocketBlue, gs.rocketGreen, gs.rocketRed }; break;
                    default: Failed.Add(want); return null;
                }
                if (variant < 0 || variant >= byVariant.Length) { Failed.Add(want); return null; }
                AssetReference[] refs = byVariant[variant];
                int at = alt ? 1 : 0;
                if (refs == null || refs.Length <= at || refs[at] == null || !refs[at].RuntimeKeyIsValid())
                {
                    Failed.Add(want);
                    return null;
                }
                LoadingKeys.Add(want);
                AsyncOperationHandle<GameObject> handle = Addressables.LoadAssetAsync<GameObject>(refs[at]);
                handle.Completed += op =>
                {
                    LoadingKeys.Remove(want);
                    if (op.Status == AsyncOperationStatus.Succeeded && op.Result != null)
                    {
                        LoadedPrefabs[want] = op.Result;
                    }
                    else
                    {
                        Failed.Add(want);
                    }
                    _prefabVersion++;
                };
                return null;
            }
            catch
            {
                LoadingKeys.Remove(want);
                Failed.Add(want);
                return null;
            }
        }

        private static Material[] WorldLit(Material[] mats)
        {
            if (mats == null) return null;
            var lit = new Material[mats.Length];
            for (int i = 0; i < mats.Length; i++) lit[i] = WorldLit(mats[i]);
            return lit;
        }

        private static Material WorldLit(Material m)
        {
            if (m == null || !m.IsKeywordEnabled("VERTEX_LIGHTING")) return m;
            if (WorldLitCache.TryGetValue(m, out Material done) && done != null) return done;
            var copy = new Material(m) { name = m.name + " (UKMP world lit)" };
            copy.DisableKeyword("VERTEX_LIGHTING");
            if (copy.HasProperty("_VertexLighting")) copy.SetFloat("_VertexLighting", 0f);
            WorldLitCache[m] = copy;
            return copy;
        }

        private static bool IsOurs(Transform t)
        {
            for (; t != null; t = t.parent)
            {
                if (t.name.EndsWith("(UKMP third person)", StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static Transform FindIn(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == name && !IsOurs(t)) return t;
            }
            return null;
        }

        public static void ClearCaches()
        {
            WorldLitCache.Clear();
            Failed.Clear();
        }

        public void Destroy()
        {
            Show(255, false, -1);
            foreach (GameObject m in _models.Values)
            {
                if (m != null) UnityEngine.Object.Destroy(m);
            }
            _models.Clear();
        }
    }

    public sealed class V1BodyRig
    {
        public const byte MoveShoot = 0;
        public const byte MovePunch = 1;
        public const byte MoveCoin = 2;
        public const byte MoveJump = 3;
        public const byte MoveLand = 4;
        public const byte WeaponNone = 255;

        public static bool EnableVariantGuns = true;

        private static readonly AccessTools.FieldRef<PlayerAnimations, Transform> ChestOf = AccessTools.FieldRefAccess<PlayerAnimations, Transform>("chest");
        private static readonly AccessTools.FieldRef<PlayerAnimations, Transform> HeadOf = AccessTools.FieldRefAccess<PlayerAnimations, Transform>("head");
        private static readonly AccessTools.FieldRef<PlayerAnimations, Transform> RightArmOf = AccessTools.FieldRefAccess<PlayerAnimations, Transform>("rightArm");
        private static readonly AccessTools.FieldRef<PlayerAnimations, Transform> LeftArmOf = AccessTools.FieldRefAccess<PlayerAnimations, Transform>("leftArm");
        private static readonly AccessTools.FieldRef<PlayerAnimations, GameObject[]> WeaponsOf = AccessTools.FieldRefAccess<PlayerAnimations, GameObject[]>("weapons");
        private static readonly AccessTools.FieldRef<PlayerAnimations, GameObject[]> AltWeaponsOf = AccessTools.FieldRefAccess<PlayerAnimations, GameObject[]>("altweapons");

        private static GameObject _makeOffHolder;
        private static bool _loggedParts;
        private static bool _noneHere;

        public GameObject Root { get; private set; }
        public Transform Head => _head;
        public Transform LeftArm => _leftArm;
        public Transform RightArm => _rightArm;
        public Transform Chest => _chest;
        public bool HeardMoves { get; private set; }

        private Transform _avatarTransform;
        private Transform _model;
        private Transform _chest;
        private Transform _head;
        private Transform _rightArm;
        private Transform _leftArm;
        private Quaternion _restRotation;
        private Animator _anim;
        private GameObject[] _weapons;
        private GameObject[] _altWeapons;
        private SkinnedMeshRenderer _bodySmr;
        private Material[] _originalBodyMats;
        private List<V1Skins.Part> _parts = new List<V1Skins.Part>();
        private V1VariantGuns _guns;
        private readonly V1Motion _motion = new V1Motion();

        private float _directionLerp;
        private float _aimerWeight = 1f;
        private float _aimerSpeed = 1f;
        private float _leftArmWeight;
        private int _shownWeapon = -2;
        private bool _shownAlt;
        private string _paintedKey = "";

        private Vector3 _velocity;
        private bool _onGround = true;
        private bool _still;
        private bool _slamming;
        private bool _hooked;
        private float _dt = 1f / 60f;
        private Color32 _wingColor;
        private Color32 _bodyColor = new Color32(43, 90, 168, 255);
        private V1SkinPreset _skinPreset = V1SkinPreset.V1;
        private int _appliedMatVersion = -1;

        public static void OnSceneLoaded()
        {
            _noneHere = false;
            if (_makeOffHolder != null)
            {
                UnityEngine.Object.Destroy(_makeOffHolder);
                _makeOffHolder = null;
            }
            V1Skins.ClearCaches();
            V1VariantGuns.ClearCaches();
        }

        private static GameObject MakeOff(GameObject prefab)
        {
            if (_makeOffHolder == null)
            {
                _makeOffHolder = new GameObject("UKMP_V1_MakeOffHolder");
                _makeOffHolder.SetActive(false);
            }
            return UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity, _makeOffHolder.transform);
        }

        public static V1BodyRig TryCreate(Transform avatarTransform, Color32 wingColor, V1SkinPreset preset = V1SkinPreset.V1, Color32? bodyColor = null)
        {
            if (_noneHere || avatarTransform == null) return null;

            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            PlayerAnimations mine = MonoSingleton<PlayerAnimations>.Instance;
            if (nm == null || mine == null)
            {
                if (nm != null && mine == null)
                {
                    _noneHere = true;
                    Plugin.Log?.LogInfo("[V1Body] This scene's player has no PlayerAnimations; using fallback rig.");
                }
                return null;
            }

            var rig = new V1BodyRig
            {
                _avatarTransform = avatarTransform,
                _wingColor = wingColor,
                _skinPreset = preset,
                _bodyColor = bodyColor ?? V1Skins.ColorPalette[0]
            };
            try
            {
                rig.Build(nm, mine);
                return rig;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[V1Body] Failed to copy V1 body: {ex.Message}");
                if (rig.Root != null) UnityEngine.Object.Destroy(rig.Root);
                _noneHere = true;
                return null;
            }
        }

        private void Build(NewMovement nm, PlayerAnimations mine)
        {
            Transform source = mine.transform;
            Vector3 offset = nm.transform.InverseTransformPoint(source.position);
            _restRotation = Quaternion.Inverse(nm.transform.rotation) * source.rotation;
            Vector3 scale = source.lossyScale;

            GameObject copy;
            using (PerfProfiler.EnterExternalGameCall())
            {
                copy = MakeOff(source.gameObject);
            }
            copy.name = "v1_combined (UKMP remote player)";

            PlayerAnimations theirs = copy.GetComponent<PlayerAnimations>();
            if (theirs == null)
            {
                UnityEngine.Object.DestroyImmediate(copy);
                throw new Exception("Copied object missing PlayerAnimations");
            }

            _chest = ChestOf(theirs);
            _head = HeadOf(theirs);
            _rightArm = RightArmOf(theirs);
            _leftArm = LeftArmOf(theirs);
            _weapons = WeaponsOf(theirs) ?? new GameObject[0];
            _altWeapons = AltWeaponsOf(theirs) ?? new GameObject[0];

            if (_chest == null || _head == null || _rightArm == null || _leftArm == null || _rightArm.childCount == 0)
            {
                UnityEngine.Object.DestroyImmediate(copy);
                throw new Exception("PlayerAnimations bone references incomplete");
            }

            _parts = V1Skins.Collect(copy);
            using (PerfProfiler.EnterExternalGameCall())
            {
                Strip(copy);
            }
            _guns = new V1VariantGuns(_weapons, _altWeapons);

            var partNames = new List<string>();
            foreach (Transform t in copy.GetComponentsInChildren<Transform>(true))
            {
                t.gameObject.layer = 0;
            }
            foreach (Renderer rd in copy.GetComponentsInChildren<Renderer>(true))
            {
                if (rd == null) continue;
                rd.enabled = true;
                rd.shadowCastingMode = ShadowCastingMode.On;
                rd.forceRenderingOff = false;
                if (rd is SkinnedMeshRenderer smr)
                {
                    smr.updateWhenOffscreen = true;
                    smr.gameObject.SetActive(true);
                    if (smr.name == "v1_mdl")
                    {
                        _bodySmr = smr;
                        _originalBodyMats = V1Skins.ResolveOrigins(smr.sharedMaterials);
                    }
                }
                partNames.Add(rd.name);
            }

            foreach (GameObject w in _weapons)
            {
                if (w != null) w.SetActive(false);
            }
            foreach (GameObject w in _altWeapons)
            {
                if (w != null) w.SetActive(false);
            }

            Root = new GameObject("UKMP_V1Body");
            _model = copy.transform;
            _model.SetParent(Root.transform, false);
            _model.localPosition = offset;
            _model.localRotation = _restRotation;
            _model.localScale = scale; // Exact 1:1 native ULTRAKILL scale!
            copy.SetActive(true);

            ApplySkin(_skinPreset, _bodyColor, _wingColor);

            _anim = copy.GetComponent<Animator>();
            if (_anim != null)
            {
                _anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                _anim.applyRootMotion = false;
                _anim.updateMode = AnimatorUpdateMode.UnscaledTime;
            }

            if (!_loggedParts)
            {
                _loggedParts = true;
                Plugin.Log?.LogInfo($"[V1Body] Cloned native ULTRAKILL V1 third-person model (1:1 scale, weapons={_weapons.Length}, alt={_altWeapons.Length}, anim={_anim != null}, offset={offset}, parts=[{string.Join(", ", partNames)}])");
            }
        }

        internal static void Strip(GameObject go)
        {
            if (go == null) return;
            for (int pass = 0; pass < 3; pass++)
            {
                foreach (Behaviour c in go.GetComponentsInChildren<Behaviour>(true))
                {
                    if (c != null && !(c is Animator) && !(pass == 0 && c is Canvas))
                    {
                        UnityEngine.Object.DestroyImmediate(c);
                    }
                }
            }
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
            {
                if (c != null) UnityEngine.Object.DestroyImmediate(c);
            }
            foreach (Rigidbody rb in go.GetComponentsInChildren<Rigidbody>(true))
            {
                if (rb != null) UnityEngine.Object.DestroyImmediate(rb);
            }
        }

        public void ApplyWingColor(Color32 wingColor)
        {
            ApplySkin(_skinPreset, _bodyColor, wingColor);
        }

        public void ApplySkin(V1SkinPreset preset, Color32 bodyColor, Color32 wingColor)
        {
            _skinPreset = preset;
            _bodyColor = bodyColor;
            _wingColor = wingColor;
            _appliedMatVersion = V1Skins.MaterialsVersion;
            if (_bodySmr != null && _originalBodyMats != null)
            {
                V1Skins.ApplySkin(_bodySmr, _originalBodyMats, preset, bodyColor, wingColor);
            }
        }

        public void Pose(Vector3 velocity, bool ground, bool sliding, bool dodging, bool slam, bool hook, byte weaponSlot0Based, bool alt, int variant, float dt)
        {
            if (_anim == null || Root == null || !_anim.isActiveAndEnabled) return;
            if (_appliedMatVersion != V1Skins.MaterialsVersion)
            {
                ApplySkin(_skinPreset, _bodyColor, _wingColor);
            }

            _dt = dt = Mathf.Clamp(dt, 1e-4f, 0.1f);
            ShowWeapon(weaponSlot0Based, alt, variant);
            if (_anim == null || Root == null || !_anim.isActiveAndEnabled) return;

            _velocity = velocity;
            _onGround = ground;
            _still = sliding || dodging;
            _slamming = slam && !ground;
            _hooked = hook;

            _anim.SetBool("Dodging", dodging);
            _anim.SetBool("InAir", !ground);
            _anim.SetBool("Sliding", sliding);

            float land = _anim.layerCount > 1 ? _anim.GetLayerWeight(1) : 0f;
            if (land > 0f) _anim.SetLayerWeight(1, Mathf.MoveTowards(land, 0f, dt * 3f));

            if (_leftArmWeight > 0f)
            {
                _leftArmWeight = Mathf.MoveTowards(_leftArmWeight, 0f, dt * 3f);
                if (_anim.layerCount > 3) _anim.SetLayerWeight(3, Mathf.Min(_leftArmWeight, 1f));
            }

            _directionLerp = Mathf.MoveTowards(_directionLerp, sliding ? 1f : 0f, dt * 10f);
            Transform basis = _avatarTransform != null ? _avatarTransform : Root.transform;
            Quaternion rest = basis.rotation * _restRotation;
            _model.rotation = _directionLerp > 0f && velocity.sqrMagnitude > 0.01f
                ? Quaternion.Lerp(rest, Quaternion.LookRotation(velocity.normalized, basis.up), _directionLerp)
                : rest;

            Vector3 local = Quaternion.Inverse(basis.rotation) * (velocity / V1Tuning.RunClipSpeed);
            if (dodging)
            {
                Vector3 dodge = new Vector3(local.x, 0f, local.z).normalized;
                _anim.SetFloat("VelX", dodge.x);
                _anim.SetFloat("VelY", dodge.z);
            }
            else
            {
                _anim.SetFloat("VelX", local.x, V1Tuning.VelocityDamp, dt);
                _anim.SetFloat("VelY", local.z, V1Tuning.VelocityDamp, dt);
            }
        }

        public void Late(Vector3 lookDir)
        {
            if (_anim == null || _chest == null || _head == null || _rightArm == null || _leftArm == null) return;
            if (lookDir.sqrMagnitude < 0.001f) lookDir = _avatarTransform != null ? _avatarTransform.forward : Vector3.forward;

            Transform basis = _avatarTransform != null ? _avatarTransform : Root.transform;
            Vector3 up = basis.up.sqrMagnitude > 0.01f ? basis.up : Vector3.up;
            Quaternion camRot = Quaternion.LookRotation(lookDir.normalized, up);
            Quaternion camLocal = Quaternion.Inverse(basis.rotation) * camRot;

            Quaternion chestWas = _chest.rotation;
            Quaternion headWas = _head.rotation;

            if (_directionLerp > 0f)
            {
                Quaternion leftWas = _leftArm.rotation;
                _chest.localRotation *= camLocal;
                _chest.rotation = Quaternion.RotateTowards(_chest.rotation, Quaternion.Inverse(_model.localRotation), 45f);
                _leftArm.rotation = leftWas;
            }
            else
            {
                _chest.localRotation *= camLocal;
            }
            _head.rotation = camRot;

            if (_aimerWeight < 1f) _aimerWeight = Mathf.MoveTowards(_aimerWeight, 1f, _dt * (5f * _aimerSpeed));
            if (_shownWeapon < 2) Aim(_rightArm, camRot);
            if (_rightArm.childCount > 0) Aim(_rightArm.GetChild(0), camRot);

            if (_leftArmWeight > 0f)
            {
                _chest.rotation = Quaternion.Lerp(_chest.rotation, chestWas, _leftArmWeight);
                _head.rotation = Quaternion.Lerp(_head.rotation, headWas, _leftArmWeight);
            }

            _motion.Run(_model, basis, _velocity, _onGround, _still, _chest, _head, _rightArm, _leftArm,
                _leftArmWeight <= 0.01f, _anim, _dt, _slamming, _hooked, lookDir.normalized, 1f);
        }

        private void Aim(Transform aimer, Quaternion camRot)
        {
            Quaternion was = aimer.rotation;
            aimer.rotation = camRot;
            aimer.Rotate(Vector3.right, 90f, Space.Self);
            aimer.Rotate(Vector3.up, 180f, Space.Self);
            if (_aimerWeight < 1f) aimer.rotation = Quaternion.Lerp(was, aimer.rotation, _aimerWeight);
        }

        private void ShowWeapon(byte weapon, bool alt, int variant)
        {
            int num = weapon == WeaponNone || weapon > 4 ? -1 : weapon;
            if (num != _shownWeapon || alt != _shownAlt)
            {
                bool first = _shownWeapon == -2;
                _shownWeapon = num;
                _shownAlt = alt;
                for (int i = 0; i < _weapons.Length; i++)
                {
                    if (_weapons[i] != null) _weapons[i].SetActive(i == num && !alt);
                    if (i < _altWeapons.Length && _altWeapons[i] != null) _altWeapons[i].SetActive(i == num && alt);
                }
                if (_anim != null)
                {
                    _anim.SetBool("BigWeapon", num >= 2);
                    if (!first)
                    {
                        _anim.SetTrigger("ChangeWeapon");
                        _aimerWeight = 0f;
                    }
                }
                _paintedKey = "";
            }

            if (_guns != null && _guns.Show(weapon, alt, variant))
            {
                _parts.AddRange(_guns.Made);
                _paintedKey = "";
            }

            if (num >= 0 && variant >= 0)
            {
                string key = $"{num}|{alt}|{variant}";
                if (key != _paintedKey)
                {
                    _paintedKey = key;
                    V1Skins.PaintVariant(_parts, num, alt, variant);
                }
            }
        }

        public void Move(byte move, float value, bool heard = true)
        {
            HeardMoves |= heard;
            if (_anim == null) return;
            switch (move)
            {
                case MoveShoot:
                    Shoot(value);
                    break;
                case MovePunch:
                    _anim.SetTrigger("Punch");
                    _anim.SetFloat("PunchSpeed", Mathf.Max(0.1f, value));
                    _leftArmWeight = 2f / Mathf.Max(value, 0.1f);
                    _motion.Kick(4f, 16f);
                    break;
                case MoveCoin:
                    _anim.SetTrigger("CoinToss");
                    _leftArmWeight = 1f;
                    break;
                case MoveJump:
                    _anim.SetTrigger("Jump");
                    break;
                case MoveLand:
                    if (_anim.layerCount > 1) _anim.SetLayerWeight(1, Mathf.Clamp01(value));
                    break;
            }
        }

        public void Shoot(float speed)
        {
            if (_anim == null) return;
            _anim.SetTrigger("Shoot");
            _anim.SetFloat("ShootSpeed", Mathf.Max(0.1f, speed));
            _aimerWeight = 0f;
            _aimerSpeed = Mathf.Max(0.1f, speed);
            _motion.Kick(_shownWeapon >= 3 ? 12f : (_shownWeapon == 1 ? 9f : 5f), 0f);
        }

        public void Dispose()
        {
            _guns?.Destroy();
            if (Root != null)
            {
                UnityEngine.Object.Destroy(Root);
                Root = null;
            }
        }
    }

    [HarmonyPatch(typeof(PlayerAnimations), nameof(PlayerAnimations.Shoot))]
    internal static class Patch_PlayerAnimations_Shoot
    {
        private static void Postfix(PlayerAnimations __instance, float speed)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            if (__instance == MonoSingleton<PlayerAnimations>.Instance)
                MpRuntime.Instance.Players.SendLocalV1Move(V1BodyRig.MoveShoot, speed);
        }
    }

    [HarmonyPatch(typeof(PlayerAnimations), nameof(PlayerAnimations.Punch))]
    internal static class Patch_PlayerAnimations_Punch
    {
        private static void Postfix(PlayerAnimations __instance, float speed)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            if (__instance == MonoSingleton<PlayerAnimations>.Instance)
                MpRuntime.Instance.Players.SendLocalV1Move(V1BodyRig.MovePunch, speed);
        }
    }

    [HarmonyPatch(typeof(PlayerAnimations), nameof(PlayerAnimations.CoinToss))]
    internal static class Patch_PlayerAnimations_CoinToss
    {
        private static void Postfix(PlayerAnimations __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            if (__instance == MonoSingleton<PlayerAnimations>.Instance)
                MpRuntime.Instance.Players.SendLocalV1Move(V1BodyRig.MoveCoin, 0f);
        }
    }

    [HarmonyPatch(typeof(PlayerAnimations), nameof(PlayerAnimations.Jump))]
    internal static class Patch_PlayerAnimations_Jump
    {
        private static void Postfix(PlayerAnimations __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            if (__instance == MonoSingleton<PlayerAnimations>.Instance)
                MpRuntime.Instance.Players.SendLocalV1Move(V1BodyRig.MoveJump, 0f);
        }
    }

    [HarmonyPatch(typeof(PlayerAnimations), nameof(PlayerAnimations.Land))]
    internal static class Patch_PlayerAnimations_Land
    {
        private static void Postfix(PlayerAnimations __instance, float force)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            if (__instance == MonoSingleton<PlayerAnimations>.Instance)
                MpRuntime.Instance.Players.SendLocalV1Move(V1BodyRig.MoveLand, force);
        }
    }
}
