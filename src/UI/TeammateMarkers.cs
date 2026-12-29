using System.Collections.Generic;
using TMPro;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Players;
using UnityEngine;
using UnityEngine.UI;

namespace UltrakillFullMP.UI
{
    public sealed class TeammateHudMarkers
    {
        private sealed class MarkerWidget
        {
            public GameObject Root;
            public RectTransform Rect;
            public Image Icon;
            public TextMeshProUGUI Label;
            public GameObject HpBgGo;
            public RectTransform HpFillRect;
            public Image HpFillImg;
            public string LastName;
            public int LastDist = -1;
            public bool LastDead;
            public int LastHp = -1;
            public bool WasOffScreen;
            public Vector2 LastAnchor = new Vector2(-10f, -10f);
            public float LastAngle = float.NaN;
            public Color LastTint;
        }

        private readonly SessionManager _session;
        private readonly PlayerSyncManager _players;
        private readonly Dictionary<byte, MarkerWidget> _widgets = new Dictionary<byte, MarkerWidget>();
        private readonly HashSet<byte> _activePeers = new HashSet<byte>();

        private RectTransform _container;
        private Sprite _diamondSprite;
        private Sprite _arrowSprite;
        private TMP_FontAsset _cachedFont;

        public int ActiveMarkerCount { get; private set; }

        public TeammateHudMarkers(SessionManager session, PlayerSyncManager players)
        {
            _session = session;
            _players = players;
        }

        public void OnSceneLoaded()
        {
            ClearAll();
            _container = null;
        }

        private void ClearAll()
        {
            foreach (var kv in _widgets)
            {
                if (kv.Value?.Root != null)
                    UnityEngine.Object.Destroy(kv.Value.Root);
            }
            _widgets.Clear();
            ActiveMarkerCount = 0;
        }

        private void EnsureContainer()
        {
            GameObject hudCanvas = MpRuntime.Instance?.UI?.HudCanvasGo;
            if (hudCanvas == null) return;
            if (_container != null && _container.parent == hudCanvas.transform) return;

            Transform existing = hudCanvas.transform.Find("UKMP_TeammateMarkers");
            if (existing != null)
            {
                _container = existing as RectTransform;
                return;
            }
            GameObject go = new GameObject("UKMP_TeammateMarkers", typeof(RectTransform));
            go.transform.SetParent(hudCanvas.transform, false);
            go.transform.SetAsFirstSibling();
            _container = go.GetComponent<RectTransform>();
            _container.anchorMin = Vector2.zero;
            _container.anchorMax = Vector2.one;
            _container.offsetMin = Vector2.zero;
            _container.offsetMax = Vector2.zero;
        }

        private void EnsureSprites()
        {
            if (_diamondSprite == null) _diamondSprite = CreateDiamondSprite(32);
            if (_arrowSprite == null) _arrowSprite = CreateArrowSprite(32);
        }

        private MarkerWidget GetOrCreateWidget(byte peerId)
        {
            if (_widgets.TryGetValue(peerId, out MarkerWidget w) && w != null && w.Root != null)
                return w;

            EnsureSprites();
            TMP_FontAsset font = MpRuntime.Instance?.UI?.NativeFont;
            if (font != null) _cachedFont = font;

            GameObject root = new GameObject($"UKMP_Marker_{peerId}", typeof(RectTransform));
            root.transform.SetParent(_container, false);
            RectTransform rt = root.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(120f, 52f);
            rt.pivot = new Vector2(0.5f, 0.5f);

            GameObject iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            iconGo.transform.SetParent(root.transform, false);
            RectTransform iconRt = iconGo.GetComponent<RectTransform>();
            iconRt.anchorMin = new Vector2(0.5f, 0.5f);
            iconRt.anchorMax = new Vector2(0.5f, 0.5f);
            iconRt.anchoredPosition = new Vector2(0f, 8f);
            iconRt.sizeDelta = new Vector2(18f, 18f);
            Image icon = iconGo.GetComponent<Image>();
            icon.sprite = _diamondSprite;
            icon.raycastTarget = false;

            GameObject hpBg = new GameObject("HpBg", typeof(RectTransform), typeof(Image));
            hpBg.transform.SetParent(root.transform, false);
            RectTransform hpBgRt = hpBg.GetComponent<RectTransform>();
            hpBgRt.anchorMin = new Vector2(0.5f, 0.5f);
            hpBgRt.anchorMax = new Vector2(0.5f, 0.5f);
            hpBgRt.anchoredPosition = new Vector2(0f, -6f);
            hpBgRt.sizeDelta = new Vector2(44f, 4f);
            Image hpBgImg = hpBg.GetComponent<Image>();
            hpBgImg.color = new Color(0f, 0f, 0f, 0.72f);
            hpBgImg.raycastTarget = false;

            GameObject hpFill = new GameObject("HpFill", typeof(RectTransform), typeof(Image));
            hpFill.transform.SetParent(hpBg.transform, false);
            RectTransform hpFillRt = hpFill.GetComponent<RectTransform>();
            hpFillRt.anchorMin = new Vector2(0f, 0f);
            hpFillRt.anchorMax = new Vector2(1f, 1f);
            hpFillRt.offsetMin = new Vector2(1f, 1f);
            hpFillRt.offsetMax = new Vector2(-1f, -1f);
            Image hpFillImg = hpFill.GetComponent<Image>();
            hpFillImg.color = new Color(0.2f, 1f, 0.35f, 0.95f);
            hpFillImg.raycastTarget = false;

            GameObject lblGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            lblGo.transform.SetParent(root.transform, false);
            RectTransform lblRt = lblGo.GetComponent<RectTransform>();
            lblRt.anchorMin = new Vector2(0.5f, 0.5f);
            lblRt.anchorMax = new Vector2(0.5f, 0.5f);
            lblRt.anchoredPosition = new Vector2(0f, -23f);
            lblRt.sizeDelta = new Vector2(140f, 30f);
            TextMeshProUGUI lbl = lblGo.GetComponent<TextMeshProUGUI>();
            if (_cachedFont != null) lbl.font = _cachedFont;
            lbl.fontSize = 11f;
            lbl.alignment = TextAlignmentOptions.Top;
            lbl.enableWordWrapping = false;
            lbl.raycastTarget = false;
            lbl.color = Color.white;

            w = new MarkerWidget
            {
                Root = root,
                Rect = rt,
                Icon = icon,
                Label = lbl,
                HpBgGo = hpBg,
                HpFillRect = hpFillRt,
                HpFillImg = hpFillImg
            };
            _widgets[peerId] = w;
            return w;
        }

        public void LateUpdate()
        {
            string scene = SessionManager.GetSafeSceneName();
            bool hideAll = !_session.IsConnected ||
                           scene == "Main Menu" || scene == "Bootstrap" || scene == "Intro" ||
                           (MpRuntime.Instance?.UI?.IsPanelOpen == true) ||
                           (MonoSingleton<StatsManager>.Instance != null && MonoSingleton<StatsManager>.Instance.infoSent);

            if (hideAll)
            {
                if (ActiveMarkerCount > 0)
                {
                    foreach (var kv in _widgets)
                        if (kv.Value?.Root != null && kv.Value.Root.activeSelf)
                            kv.Value.Root.SetActive(false);
                    ActiveMarkerCount = 0;
                }
                return;
            }

            Camera cam = null;
            PlayerTracker pt = MonoSingleton<PlayerTracker>.Instance;
            if (pt != null && pt.playerType == PlayerType.Platformer && MonoSingleton<PlatformerMovement>.Instance != null && MonoSingleton<PlatformerMovement>.Instance.platformerCamera != null)
                cam = MonoSingleton<PlatformerMovement>.Instance.platformerCamera.GetComponent<Camera>();
            if (cam == null || !cam.isActiveAndEnabled)
            {
                Camera ccCam = MonoSingleton<CameraController>.Instance != null ? MonoSingleton<CameraController>.Instance.cam : null;
                if (ccCam != null && ccCam.isActiveAndEnabled) cam = ccCam;
            }
            if (cam == null || !cam.isActiveAndEnabled) cam = Camera.main;
            if (cam == null) return;

            EnsureContainer();
            if (_container == null) return;

            TMP_FontAsset curFont = MpRuntime.Instance?.UI?.NativeFont;
            if (curFont != null) _cachedFont = curFont;

            _activePeers.Clear();
            int shown = 0;

            DeathSpectateSync deathSync = MpRuntime.Instance?.DeathSync;
            bool hideSpectatedFirstPerson = deathSync != null && deathSync.IsSpectating && deathSync.IsFirstPerson;
            byte spectatedId = hideSpectatedFirstPerson ? deathSync.SpectateTargetId : (byte)255;

            foreach (var kv in _players.Avatars)
            {
                byte peerId = kv.Key;
                RemotePlayerAvatar av = kv.Value;
                if (av == null || !av.gameObject.activeInHierarchy) continue;
                if (!string.IsNullOrEmpty(av.SceneName) && av.SceneName != scene) continue;
                if (hideSpectatedFirstPerson && peerId == spectatedId) continue;

                _activePeers.Add(peerId);
                MarkerWidget w = GetOrCreateWidget(peerId);
                if (!w.Root.activeSelf) w.Root.SetActive(true);
                if (_cachedFont != null && w.Label.font != _cachedFont) w.Label.font = _cachedFont;

                Vector3 worldPos = av.GetLookOrigin() + Vector3.up * 0.65f;
                int distM = Mathf.RoundToInt(Vector3.Distance(cam.transform.position, worldPos));
                Vector3 vp = cam.WorldToViewportPoint(worldPos);
                bool dead = av.IsDead;
                Color tint = dead ? new Color(1f, 0.25f, 0.2f, 0.95f) : (Color)av.WingColor;
                tint.a = 0.95f;

                bool onScreen = vp.z > 0f && vp.x >= 0.03f && vp.x <= 0.97f && vp.y >= 0.04f && vp.y <= 0.96f;
                float ax, ay;
                if (onScreen)
                {
                    ax = vp.x;
                    ay = vp.y;
                    if (w.WasOffScreen)
                    {
                        w.Icon.sprite = _diamondSprite;
                        w.Icon.rectTransform.localRotation = Quaternion.identity;
                        w.HpBgGo.SetActive(true);
                        w.WasOffScreen = false;
                    }
                    int hp = Mathf.Clamp(av.Hp, 0, 100);
                    if (hp != w.LastHp)
                    {
                        w.LastHp = hp;
                        float frac = hp / 100f;
                        w.HpFillRect.anchorMax = new Vector2(Mathf.Max(0.02f, frac), 1f);
                        w.HpFillImg.color = Color.Lerp(Color.red, new Color(0.2f, 1f, 0.35f), frac);
                    }
                }
                else
                {
                    float dx = (vp.z < 0f ? 1f - vp.x : vp.x) - 0.5f;
                    float dy = (vp.z < 0f ? 1f - vp.y : vp.y) - 0.5f;
                    if (Mathf.Abs(dx) < 0.001f && Mathf.Abs(dy) < 0.001f) dy = -1f;
                    const float maxSpan = 0.445f; // inset 0.055 from edge
                    float scale = maxSpan / Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy));
                    ax = 0.5f + dx * scale;
                    ay = 0.5f + dy * scale;
                    if (!w.WasOffScreen)
                    {
                        w.Icon.sprite = _arrowSprite;
                        w.HpBgGo.SetActive(false);
                        w.WasOffScreen = true;
                    }
                    float angleDeg = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg - 90f;
                    if (float.IsNaN(w.LastAngle) || Mathf.Abs(Mathf.DeltaAngle(w.LastAngle, angleDeg)) >= 0.5f)
                    {
                        w.LastAngle = angleDeg;
                        w.Icon.rectTransform.localRotation = Quaternion.Euler(0f, 0f, angleDeg);
                    }
                }

                if (w.LastTint != tint)
                {
                    w.LastTint = tint;
                    w.Icon.color = tint;
                }
                Vector2 anchor = new Vector2(Mathf.Clamp01(ax), Mathf.Clamp01(ay));
                if ((anchor - w.LastAnchor).sqrMagnitude >= 0.00000025f)
                {
                    w.LastAnchor = anchor;
                    w.Rect.anchorMin = anchor;
                    w.Rect.anchorMax = anchor;
                    w.Rect.anchoredPosition = Vector2.zero;
                }

                if (w.LastDist != distM || w.LastDead != dead || w.LastName != av.PlayerName)
                {
                    w.LastDist = distM;
                    w.LastDead = dead;
                    w.LastName = av.PlayerName;
                    w.Label.color = dead ? new Color(1f, 0.35f, 0.3f, 1f) : tint;
                    w.Label.text = dead ? $"[DEAD] {av.PlayerName}\n{distM}m" : $"{av.PlayerName}\n{distM}m";
                }
                shown++;
            }

            foreach (var kv in _widgets)
            {
                if (!_activePeers.Contains(kv.Key) && kv.Value?.Root != null && kv.Value.Root.activeSelf)
                {
                    kv.Value.Root.SetActive(false);
                }
            }
            ActiveMarkerCount = shown;
            if (shown > 0 && _container != null)
            {
                Canvas c = _container.GetComponentInParent<Canvas>();
                if (c != null && !c.enabled) c.enabled = true;
            }
        }

        private static Sprite CreateDiamondSprite(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            Color32[] px = new Color32[size * size];
            float c = size * 0.5f;
            float r = c - 2.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Abs(x + 0.5f - c) + Mathf.Abs(y + 0.5f - c);
                    float outer = Mathf.Clamp01(r - d + 0.8f);
                    float hole = Mathf.Clamp01((d - (r * 0.48f)) + 0.8f);
                    float alpha = outer * Mathf.Max(0.25f, hole);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            Sprite sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            sp.hideFlags = HideFlags.HideAndDontSave;
            return sp;
        }

        private static Sprite CreateArrowSprite(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size; // 0 bottom -> 1 top
                for (int x = 0; x < size; x++)
                {
                    float nx = Mathf.Abs((x + 0.5f) / size - 0.5f) * 2f; // 0 center -> 1 edge
                    bool inTri = ny >= 0.16f && ny <= 0.90f && nx <= (0.90f - ny) * 1.15f;
                    bool cutBase = ny < 0.34f && nx < (0.34f - ny) * 1.2f;
                    byte a = (byte)(inTri && !cutBase ? 255 : 0);
                    px[y * size + x] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            Sprite sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            sp.hideFlags = HideFlags.HideAndDontSave;
            return sp;
        }
    }
}
