using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace UltrakillFullMP.UI
{
    public sealed class FireNetChat : MonoBehaviour
    {
        private const int MaxFeedEntries = 16;
        private const int ClosedFeedEntries = 4;
        private const int MaxHistoryEntries = 64;
        private const int MaxMessageLength = 256;
        private const float FeedWidth = 640f;
        private const float FadeDelaySeconds = 8f;
        private const float FadeSpeed = 12f;

        private static readonly Color PanelTint = new Color(0f, 0f, 0f, 0.72f);
        private static readonly Color TextWhite = Color.white;
        private static readonly Color HintGray = new Color(0.68f, 0.68f, 0.68f, 0.9f);
        private static readonly Color FlashError = new Color(1f, 0.30f, 0.28f, 1f);
        private static readonly Color FlashHistory = new Color(0.35f, 1f, 0.55f, 1f);

        private static readonly Dictionary<string, string> NamedColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "orange", "#FFA024" },
            { "coral",  "#FF6E5A" },
            { "green",  "#4CE676" },
            { "yellow", "#FFD84A" },
            { "red",    "#FF4242" },
            { "cyan",   "#4AE8FF" },
            { "blue",   "#4D94FF" },
            { "white",  "#FFFFFF" },
            { "gray",   "#B0B0B0" },
            { "grey",   "#B0B0B0" }
        };

        private static Sprite _roundedPanelSprite;

        private readonly List<string> _feedLines = new List<string>(MaxFeedEntries + 2);
        private readonly List<string> _sentHistory = new List<string>(MaxHistoryEntries);

        private Action<string> _onSubmitCallback;
        private Action _onOpenOtherClose;
        private Action _onVisibilityChanged;
        private Func<int> _getLocation;
        private Func<bool> _getSkipWelcome;
        private Func<string> _getWelcomeHints;
        private Func<bool> _suppressFeed;

        private Canvas _canvas;
        private RectTransform _feedPanel;
        private TextMeshProUGUI _feedLabel;
        private CanvasGroup _feedGroup;

        private RectTransform _statusPanel;
        private TextMeshProUGUI _statusLabel;
        private CanvasGroup _statusGroup;

        private GameObject _inputHolder;
        private TMP_InputField _inputField;

        private float _lastActivityTime = -100f;
        private int _openedFrame = -10;
        private int _historyCursor = -1;
        private string _historyDraft = "";
        private string _customStatusText;
        private bool _suppressEndEdit;
        private bool _welcomedOnce;

        private string _cachedFeed;
        private string _cachedStatus;
        private int _cachedLocation = -1;
        private bool _cachedOpen;

        public bool Shown { get; private set; }
        public string CurrentFeedText => _feedLabel != null ? (_feedLabel.text ?? "") : "";
        public bool IsFeedVisible =>
            gameObject.activeInHierarchy &&
            (Shown || (_feedLabel != null && !string.IsNullOrEmpty(_feedLabel.text) && Time.time - _lastActivityTime < FadeDelaySeconds));
        public bool UsesNativeFont =>
            _feedLabel != null && _feedLabel.font != null && _inputField != null && _inputField.fontAsset != null;

        public static FireNetChat Create(
            Transform parent,
            Action<string> onSubmit,
            Action onOpenCloseOthers,
            Action onVisibilityChanged,
            Func<int> getLocation,
            Func<bool> getSkipWelcome,
            Func<string> getWelcomeHints,
            Func<bool> suppressFeed = null)
        {
            GameObject go = new GameObject("FireNet_ChatOverlay");
            if (parent != null) go.transform.SetParent(parent, false);
            else DontDestroyOnLoad(go);

            FireNetChat chat = go.AddComponent<FireNetChat>();
            chat.Initialize(onSubmit, onOpenCloseOthers, onVisibilityChanged, getLocation, getSkipWelcome, getWelcomeHints, suppressFeed);
            return chat;
        }

        private void Initialize(
            Action<string> onSubmit,
            Action onOpenCloseOthers,
            Action onVisibilityChanged,
            Func<int> getLocation,
            Func<bool> getSkipWelcome,
            Func<string> getWelcomeHints,
            Func<bool> suppressFeed)
        {
            _onSubmitCallback = onSubmit;
            _onOpenOtherClose = onOpenCloseOthers;
            _onVisibilityChanged = onVisibilityChanged;
            _getLocation = getLocation;
            _getSkipWelcome = getSkipWelcome;
            _getWelcomeHints = getWelcomeHints;
            _suppressFeed = suppressFeed;

            _canvas = gameObject.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 32740;

            CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            gameObject.AddComponent<GraphicRaycaster>();

            TMP_FontAsset font = ResolveGameFont();
            Sprite bgSprite = GetRoundedPanelSprite();

            // 1) Message feed panel
            _feedPanel = CreatePanel(transform, "FeedPanel", bgSprite, out _feedGroup);
            _feedLabel = CreateLabel(_feedPanel, "FeedText", font, 16f, TextWhite, TextAlignmentOptions.MidlineLeft, wrap: true);
            SetStretch(_feedLabel.rectTransform, 8f, 0f, -8f, 0f);
            _feedLabel.overflowMode = TextOverflowModes.Overflow;

            // 2) Typing / status pill
            _statusPanel = CreatePanel(transform, "StatusPanel", bgSprite, out _statusGroup);
            _statusLabel = CreateLabel(_statusPanel, "StatusText", font, 16f, TextWhite, TextAlignmentOptions.MidlineLeft, wrap: false);
            SetStretch(_statusLabel.rectTransform, 8f, 0f, -8f, 0f);

            // 3) Bottom input bar
            _inputHolder = BuildInputBar(transform, bgSprite, font, out _inputField);
            _inputHolder.SetActive(false);

            Rebuild();
            UpdateFade();
        }

        public void OnSceneLoaded()
        {
            string activeScene = SessionManager.GetSafeSceneName();
            if (SessionManager.IsNonLevelSceneName(activeScene))
            {
                if (!Shown) _lastActivityTime = -100f;
                return;
            }
            if (!_welcomedOnce && (_getSkipWelcome == null || !_getSkipWelcome()))
            {
                _welcomedOnce = true;
                ShowWelcome();
            }
        }

        public void ShowWelcome()
        {
            string msg = _getWelcomeHints != null
                ? _getWelcomeHints()
                : "Welcome to [orange]FireNet[]! Press [orange][F1][] for Lobby, [orange][F2][] for Players, [orange][F3][] for Settings, [orange][T][] for Chat.";
            Receive(msg, true);
            _lastActivityTime = Time.time + FadeDelaySeconds;
        }

        public void Toggle()
        {
            if (Shown)
            {
                Cancel();
                return;
            }

            Shown = true;
            _openedFrame = Time.frameCount;
            _historyCursor = -1;
            _historyDraft = "";

            if (_canvas != null && !_canvas.enabled) _canvas.enabled = true;
            if (_inputHolder != null) _inputHolder.SetActive(true);

            _onOpenOtherClose?.Invoke();
            Rebuild();
            _onVisibilityChanged?.Invoke();

            if (_inputField != null)
            {
                if (_inputField.textComponent != null) _inputField.textComponent.color = TextWhite;
                _inputField.text = "";
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(_inputField.gameObject);
                _inputField.Select();
                _inputField.ActivateInputField();
                StartCoroutine(RefocusNextFrame());
            }
        }

        public void Cancel()
        {
            if (!Shown)
            {
                if (_inputHolder != null && _inputHolder.activeSelf) _inputHolder.SetActive(false);
                return;
            }

            _suppressEndEdit = true;
            Shown = false;
            _historyCursor = -1;
            _historyDraft = "";

            if (_inputField != null)
            {
                _inputField.text = "";
                _inputField.DeactivateInputField();
                if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == _inputField.gameObject)
                    EventSystem.current.SetSelectedGameObject(null);
            }
            if (_inputHolder != null) _inputHolder.SetActive(false);
            _suppressEndEdit = false;

            Rebuild();
            _onVisibilityChanged?.Invoke();
        }

        public bool HandleOpenKeys()
        {
            if (!Shown || _inputField == null) return false;
            if (Time.frameCount <= _openedFrame) return true;

            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                SubmitCurrent(_inputField.text);
                return true;
            }
            if (!_inputField.isFocused && _inputField.gameObject.activeInHierarchy)
            {
                _inputField.ActivateInputField();
            }
            return false;
        }

        public void Scroll(bool older)
        {
            if (!Shown || _inputField == null || _sentHistory.Count == 0) return;

            if (older)
            {
                if (_historyCursor == -1)
                {
                    _historyDraft = _inputField.text ?? "";
                    _historyCursor = _sentHistory.Count - 1;
                }
                else if (_historyCursor > 0)
                {
                    _historyCursor--;
                }
                else return;

                _inputField.text = _sentHistory[_historyCursor];
            }
            else
            {
                if (_historyCursor == -1) return;
                if (_historyCursor < _sentHistory.Count - 1)
                {
                    _historyCursor++;
                    _inputField.text = _sentHistory[_historyCursor];
                }
                else
                {
                    _historyCursor = -1;
                    _inputField.text = _historyDraft;
                }
            }

            _inputField.caretPosition = _inputField.text.Length;
            StartCoroutine(FlashInputColor(FlashHistory));
        }

        public void UpdateFade()
        {
            if (_feedGroup == null || _statusGroup == null) return;

            bool hiddenByHub = _suppressFeed != null && _suppressFeed();
            bool wantFeed = !hiddenByHub && _feedLabel != null && !string.IsNullOrEmpty(_feedLabel.text) &&
                            (Shown || Time.time - _lastActivityTime < FadeDelaySeconds);
            bool wantStatus = !hiddenByHub && _statusLabel != null && !string.IsNullOrEmpty(_statusLabel.text);

            StepAlpha(_feedGroup, wantFeed ? 1f : 0f);
            StepAlpha(_statusGroup, wantStatus ? 1f : 0f);

            if (_canvas != null)
            {
                bool active = Shown || wantFeed || wantStatus || _feedGroup.alpha > 0.001f || _statusGroup.alpha > 0.001f;
                if (_canvas.enabled != active) _canvas.enabled = active;
            }
        }

        public void Receive(string message, bool parseMarkup = true)
        {
            string line = parseMarkup ? ConvertMarkup(message ?? "") : (message ?? "");
            _feedLines.Add(line);
            while (_feedLines.Count > MaxFeedEntries) _feedLines.RemoveAt(0);

            _lastActivityTime = Time.time;
            if (_canvas != null && !_canvas.enabled) _canvas.enabled = true;
            Rebuild();
        }

        public void Receive(string message, string hexColor, string author, string prefix = null)
        {
            string safeAuthor = SanitizeUserText(author ?? "V1");
            string safeMsg = SanitizeUserText(message ?? "");
            string colorHex = string.IsNullOrEmpty(hexColor) ? "#FFFFFF" : hexColor;
            string pfx = string.IsNullOrEmpty(prefix) ? "" : prefix;
            string line = $"<b><color={colorHex}>{pfx}{safeAuthor}</color><color=#FF6E5A>:</color></b> {safeMsg}";
            Receive(line, false);
        }

        public void ReceiveSystem(string message)
        {
            Receive(message, true);
        }

        public void DisplayStatus(string message, bool parseMarkup = true)
        {
            _customStatusText = string.IsNullOrEmpty(message) ? null : (parseMarkup ? ConvertMarkup(message) : message);
            Rebuild();
        }

        public void OpenForTest()
        {
            if (!Shown) Toggle();
            _openedFrame = Time.frameCount - 2;
        }

        public void SubmitForTest(string text)
        {
            if (!Shown) OpenForTest();
            SubmitCurrent(text ?? "");
        }

        public void Rebuild()
        {
            if (_feedLabel == null || _statusLabel == null || _feedPanel == null || _statusPanel == null) return;

            int visibleCount = Shown ? MaxFeedEntries : ClosedFeedEntries;
            int start = Math.Max(0, _feedLines.Count - visibleCount);
            string feedText = _feedLines.Count > 0 ? string.Join("\n", _feedLines.GetRange(start, _feedLines.Count - start)) : "";
            string statusText = _customStatusText ?? (Shown ? "You are typing..." : "");
            int loc = _getLocation != null ? _getLocation() : 0;

            if (loc == _cachedLocation &&
                Shown == _cachedOpen &&
                string.Equals(feedText, _cachedFeed, StringComparison.Ordinal) &&
                string.Equals(statusText, _cachedStatus, StringComparison.Ordinal))
            {
                return;
            }

            _cachedLocation = loc;
            _cachedOpen = Shown;
            _cachedFeed = feedText;
            _cachedStatus = statusText;

            if (_canvas != null && !_canvas.enabled && (Shown || feedText.Length > 0 || statusText.Length > 0))
                _canvas.enabled = true;

            _feedLabel.text = feedText;
            _statusLabel.text = statusText;

            // 0 = Bottom-Left, 1 = Bottom-Middle, 2 = Bottom-Right, 3 = Top-Left, 4 = Top-Right
            bool topAnchor = loc >= 3;
            float colSlot = (loc == 0 || loc == 3) ? 0f : (loc == 1 ? 1f : 2f);

            Vector2 feedAnchor = new Vector2(colSlot * 0.5f, topAnchor ? 1f : 0f);
            Vector2 statusAnchor = new Vector2(colSlot * 0.5f, 0f);

            _feedPanel.anchorMin = _feedPanel.anchorMax = feedAnchor;
            _statusPanel.anchorMin = _statusPanel.anchorMax = statusAnchor;

            float innerWidth = FeedWidth - 16f;
            float feedHeight = string.IsNullOrEmpty(feedText) ? 20f : _feedLabel.GetPreferredValues(feedText, innerWidth, 0f).y;
            float statusWidth = string.IsNullOrEmpty(statusText) ? 0f : _statusLabel.GetPreferredValues(statusText).x;

            _feedPanel.sizeDelta = new Vector2(FeedWidth, 16f + feedHeight);
            _statusPanel.sizeDelta = new Vector2(16f + statusWidth, 32f);

            float centerX = 336f - 336f * colSlot;
            float feedY = topAnchor ? -(64f + _feedPanel.sizeDelta.y * 0.5f) : (128f + feedHeight * 0.5f);
            _feedPanel.anchoredPosition = new Vector2(centerX, feedY);
            _statusPanel.anchoredPosition = new Vector2(centerX - FeedWidth * 0.5f + _statusPanel.sizeDelta.x * 0.5f, 88f);
        }

        private void OnInputEndEdit(string text)
        {
            if (_suppressEndEdit || !Shown) return;
            if ((Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) && !string.IsNullOrEmpty(text))
            {
                SubmitCurrent(text);
                return;
            }
            StartCoroutine(CancelNextFrame());
        }

        private void SubmitCurrent(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                Cancel();
                return;
            }

            string trimmed = text.Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                if (_inputField != null && _inputField.gameObject.activeInHierarchy)
                {
                    StartCoroutine(FlashInputColor(FlashError));
                    _inputField.ActivateInputField();
                    StartCoroutine(RefocusNextFrame());
                }
                return;
            }

            _sentHistory.Add(trimmed);
            while (_sentHistory.Count > MaxHistoryEntries) _sentHistory.RemoveAt(0);
            _historyCursor = -1;
            _historyDraft = "";

            if (_inputField != null) _inputField.text = "";
            Cancel();
            _onSubmitCallback?.Invoke(trimmed);
        }

        private IEnumerator RefocusNextFrame()
        {
            yield return null;
            if (Shown && _inputField != null && _inputField.gameObject.activeInHierarchy)
            {
                _inputField.ActivateInputField();
                _inputField.caretPosition = _inputField.text.Length;
            }
        }

        private IEnumerator CancelNextFrame()
        {
            yield return null;
            if (Shown) Cancel();
        }

        private IEnumerator FlashInputColor(Color flashColor)
        {
            float t0 = Time.unscaledTime;
            while (Time.unscaledTime - t0 < 0.35f)
            {
                if (_inputField != null && _inputField.textComponent != null)
                    _inputField.textComponent.color = Color.Lerp(flashColor, TextWhite, (Time.unscaledTime - t0) / 0.35f);
                yield return null;
            }
            if (_inputField != null && _inputField.textComponent != null)
                _inputField.textComponent.color = TextWhite;
        }

        private static void StepAlpha(CanvasGroup group, float target)
        {
            float diff = Mathf.Abs(group.alpha - target);
            if (diff <= 0.002f)
            {
                if (group.alpha != target) group.alpha = target;
                return;
            }
            float next = Mathf.Lerp(group.alpha, target, Mathf.Clamp01(Time.unscaledDeltaTime * FadeSpeed));
            group.alpha = Mathf.Abs(next - target) <= 0.002f ? target : next;
        }

        private static RectTransform CreatePanel(Transform parent, string name, Sprite sprite, out CanvasGroup group)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            go.transform.SetParent(parent, false);

            Image img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
            img.color = PanelTint;
            img.raycastTarget = false;

            group = go.GetComponent<CanvasGroup>();
            group.alpha = 0f;
            group.blocksRaycasts = false;
            group.interactable = false;

            RectTransform rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(FeedWidth, 32f);
            return rt;
        }

        private static TextMeshProUGUI CreateLabel(
            Transform parent, string name, TMP_FontAsset font, float fontSize, Color color, TextAlignmentOptions align, bool wrap)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);

            TextMeshProUGUI tmp = go.GetComponent<TextMeshProUGUI>();
            if (font != null) tmp.font = font;
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = align;
            tmp.enableWordWrapping = wrap;
            tmp.richText = true;
            tmp.raycastTarget = false;
            return tmp;
        }

        private GameObject BuildInputBar(Transform parent, Sprite bgSprite, TMP_FontAsset font, out TMP_InputField field)
        {
            GameObject go = new GameObject("ChatInputBar", typeof(RectTransform), typeof(Image), typeof(TMP_InputField));
            go.transform.SetParent(parent, false);

            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(-32f, 40f);
            rt.anchoredPosition = new Vector2(0f, 36f);

            Image bg = go.GetComponent<Image>();
            bg.sprite = bgSprite;
            bg.type = Image.Type.Sliced;
            bg.color = PanelTint;

            GameObject viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewport.transform.SetParent(go.transform, false);
            RectTransform vpRt = viewport.GetComponent<RectTransform>();
            SetStretch(vpRt, 12f, 4f, -12f, -4f);

            TextMeshProUGUI placeholder = CreateLabel(viewport.transform, "Placeholder", font, 24f, HintGray, TextAlignmentOptions.MidlineLeft, wrap: false);
            SetStretch(placeholder.rectTransform, 0f, 0f, 0f, 0f);
            placeholder.text = "Type a message...";

            TextMeshProUGUI textComp = CreateLabel(viewport.transform, "Text", font, 24f, TextWhite, TextAlignmentOptions.MidlineLeft, wrap: false);
            SetStretch(textComp.rectTransform, 0f, 0f, 0f, 0f);
            textComp.richText = false;

            field = go.GetComponent<TMP_InputField>();
            field.textViewport = vpRt;
            field.textComponent = textComp;
            field.placeholder = placeholder;
            field.fontAsset = font;
            field.pointSize = 24f;
            field.characterLimit = MaxMessageLength;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.restoreOriginalTextOnEscape = false;
            field.caretColor = TextWhite;
            field.selectionColor = new Color(1f, 0.55f, 0.2f, 0.35f);
            field.onSubmit.AddListener(SubmitCurrent);
            field.onEndEdit.AddListener(OnInputEndEdit);

            return go;
        }

        private static void SetStretch(RectTransform rt, float left, float bottom, float right, float top)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(right, top);
        }

        private static TMP_FontAsset ResolveGameFont()
        {
            TMP_FontAsset fallback = null;
            TMP_FontAsset[] loaded = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            for (int i = 0; i < loaded.Length; i++)
            {
                TMP_FontAsset f = loaded[i];
                if (f == null) continue;
                if (f.name.IndexOf("VCR", StringComparison.OrdinalIgnoreCase) >= 0)
                    return f;
                if (fallback == null) fallback = f;
            }
            return TMP_Settings.defaultFontAsset != null ? TMP_Settings.defaultFontAsset : fallback;
        }

        private static Sprite GetRoundedPanelSprite()
        {
            if (_roundedPanelSprite != null) return _roundedPanelSprite;

            const int size = 24;
            const float radius = 5f;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Math.Max(0f, Math.Max(radius - x, x - (size - 1 - radius)));
                    float dy = Math.Max(0f, Math.Max(radius - y, y - (size - 1 - radius)));
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(radius + 0.5f - dist);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, true);

            _roundedPanelSprite = Sprite.Create(
                tex,
                new UnityEngine.Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f),
                100f,
                0u,
                SpriteMeshType.FullRect,
                new Vector4(6f, 6f, 6f, 6f));
            return _roundedPanelSprite;
        }

        private static string SanitizeUserText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            return raw.Replace("<", "\u2039").Replace(">", "\u203A");
        }

        private static string ConvertMarkup(string input)
        {
            if (string.IsNullOrEmpty(input) || input.IndexOf('[') < 0) return input ?? "";

            var sb = new StringBuilder(input.Length + 32);
            var openTags = new Stack<string>();
            int i = 0;
            while (i < input.Length)
            {
                if (input[i] == '\\' && i + 1 < input.Length && (input[i + 1] == '[' || input[i + 1] == ']'))
                {
                    sb.Append(input[i + 1]);
                    i += 2;
                    continue;
                }
                if (input[i] == '[')
                {
                    int close = input.IndexOf(']', i + 1);
                    if (close > i)
                    {
                        string token = input.Substring(i + 1, close - i - 1);
                        if (token.Length == 0)
                        {
                            if (openTags.Count > 0) sb.Append(openTags.Pop());
                            i = close + 1;
                            continue;
                        }
                        if (token.Equals("b", StringComparison.OrdinalIgnoreCase))
                        {
                            sb.Append("<b>");
                            openTags.Push("</b>");
                            i = close + 1;
                            continue;
                        }
                        if (token.StartsWith("#", StringComparison.Ordinal) && (token.Length == 7 || token.Length == 9))
                        {
                            sb.Append("<color=").Append(token).Append('>');
                            openTags.Push("</color>");
                            i = close + 1;
                            continue;
                        }
                        if (NamedColors.TryGetValue(token, out string hex))
                        {
                            sb.Append("<color=").Append(hex).Append('>');
                            openTags.Push("</color>");
                            i = close + 1;
                            continue;
                        }
                    }
                }
                sb.Append(input[i]);
                i++;
            }
            while (openTags.Count > 0) sb.Append(openTags.Pop());
            return sb.ToString();
        }
    }
}
