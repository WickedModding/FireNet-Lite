using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using HarmonyLib;
using SettingsMenu.Components;
using SettingsMenu.Models;
using TMPro;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Players;
using UltrakillFullMP.Sync.World;
using UltrakillFullMP.UI.FireNet;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace UltrakillFullMP.UI
{
    internal sealed class UkHubButtonHoverAnim : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        public Image BgImage;
        public TMP_Text LabelText;
        public Button OwnerButton;
        public Color AccentColor = Color.white;
        public bool IsActiveTab;

        private bool _hovered;
        private bool _pressed;
        private static readonly Color IdleBg = new Color(0f, 0f, 0f, 0.88f);
        private static readonly Color DisabledBg = new Color(0f, 0f, 0f, 0.45f);
        private static readonly Color RedAccentRef = new Color(0.86f, 0.22f, 0.20f, 1f);

        public void OnPointerEnter(PointerEventData eventData) { _hovered = true; }
        public void OnPointerExit(PointerEventData eventData) { _hovered = false; _pressed = false; }
        public void OnPointerDown(PointerEventData eventData) { _pressed = true; }
        public void OnPointerUp(PointerEventData eventData) { _pressed = false; }

        private void OnDisable()
        {
            _hovered = false;
            _pressed = false;
            ApplyInstant();
        }

        public void ApplyInstant()
        {
            if (BgImage == null) return;
            ComputeTargets(out Color bg, out Color txt);
            BgImage.color = bg;
            if (LabelText != null) LabelText.color = txt;
        }

        private void ComputeTargets(out Color targetBg, out Color targetTxt)
        {
            bool interactable = OwnerButton == null || OwnerButton.interactable;
            if (!interactable)
            {
                targetBg = DisabledBg;
                targetTxt = new Color(1f, 1f, 1f, 0.38f);
                return;
            }
            if (IsActiveTab)
            {
                targetBg = Color.white;
                targetTxt = Color.black;
                return;
            }
            if (_hovered || _pressed)
            {
                bool isRed = Mathf.Abs(AccentColor.r - RedAccentRef.r) < 0.12f && AccentColor.g < 0.35f;
                float pressMul = _pressed ? 0.78f : 1f;
                if (isRed)
                {
                    targetBg = new Color(AccentColor.r * pressMul, AccentColor.g * pressMul, AccentColor.b * pressMul, 0.96f);
                    targetTxt = Color.white;
                }
                else
                {
                    targetBg = new Color(pressMul, pressMul, pressMul, 0.96f);
                    targetTxt = Color.black;
                }
                return;
            }
            targetBg = IdleBg;
            targetTxt = Color.white;
        }

        private void Update()
        {
            if (BgImage == null) return;
            float dt = Mathf.Clamp01(Time.unscaledDeltaTime * 16f);
            ComputeTargets(out Color targetBg, out Color targetTxt);
            BgImage.color = Color.Lerp(BgImage.color, targetBg, dt);
            if (LabelText != null) LabelText.color = Color.Lerp(LabelText.color, targetTxt, dt);
        }
    }

    internal sealed class UkScrollWheelHelper : MonoBehaviour, IScrollHandler
    {
        public ScrollRect Scroll;
        public RectTransform HitArea;
        public float PixelsPerNotch = 84f;

        private int _lastProcessedFrame = -1;

        public void OnScroll(PointerEventData eventData)
        {
            if (eventData == null) return;
            float raw = eventData.scrollDelta.y;
            if (Mathf.Abs(raw) < 0.001f) return;
            ApplyScrollNotches(NormalizeWheel(raw));
            _lastProcessedFrame = Time.frameCount;
        }

        private static float NormalizeWheel(float raw)
        {
            // Windows New Input System returns +-120 per detent; legacy/Linux may return +-1 or +-3
            if (Mathf.Abs(raw) >= 24f) return raw / 120f;
            return raw;
        }

        private void Update()
        {
            if (Scroll == null || !Scroll.vertical || Scroll.content == null || !Scroll.isActiveAndEnabled) return;
            if (Time.frameCount == _lastProcessedFrame) return;

            float raw = 0f;
            try
            {
                if (Mouse.current != null) raw = Mouse.current.scroll.y.ReadValue();
            }
            catch { }

            float notches = Mathf.Abs(raw) > 0.001f ? NormalizeWheel(raw) : Input.mouseScrollDelta.y;
            if (Mathf.Abs(notches) < 0.001f) return;

            RectTransform hit = HitArea != null ? HitArea : (Scroll.viewport != null ? Scroll.viewport : Scroll.transform as RectTransform);
            if (hit == null) return;

            Canvas canvas = Scroll.GetComponentInParent<Canvas>();
            Camera cam = (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay) ? canvas.worldCamera : null;
            Vector2 mousePos = Input.mousePosition;
            try
            {
                if (Mouse.current != null) mousePos = Mouse.current.position.ReadValue();
            }
            catch { }

            if (!RectTransformUtility.RectangleContainsScreenPoint(hit, mousePos, cam)) return;

            ApplyScrollNotches(notches);
            _lastProcessedFrame = Time.frameCount;
        }

        private void ApplyScrollNotches(float notches)
        {
            if (Scroll == null || !Scroll.vertical || Scroll.content == null) return;
            RectTransform vp = Scroll.viewport != null ? Scroll.viewport : Scroll.transform as RectTransform;
            if (vp == null) return;

            float contentH = Scroll.content.rect.height;
            float vpH = vp.rect.height;
            float scrollable = contentH - vpH;
            if (scrollable <= 1f) return;

            Scroll.velocity = Vector2.zero;
            float deltaNorm = (notches * PixelsPerNotch) / scrollable;
            Scroll.verticalNormalizedPosition = Mathf.Clamp01(Scroll.verticalNormalizedPosition + deltaNorm);
        }
    }

    public sealed partial class UkMenuCloner
    {
        public GameObject ClonedMenuRoot { get; private set; }
        public GameObject InjectedButton { get; private set; }
        public GameObject HudCanvasGo { get; private set; }

        public bool IsMenuInjected => InjectedButton != null;
        public bool IsMenuButtonVisible => InjectedButton != null && InjectedButton.activeInHierarchy && (_anchorButton == null || _anchorButton.gameObject.activeInHierarchy);
        public bool IsNativePanelBuilt => ClonedMenuRoot != null && _pages.Count >= 2 && _hubRoot != null;
        public bool IsClonedFromOptions { get; private set; }
        public bool HasNativeFont => _ukFont != null;
        public int ActiveTab { get; private set; }
        public int PageCount => _pages.Count;
        public bool IsV1PreviewBuilt => _v1Preview.IsModelBuilt;
        public TMP_FontAsset NativeFont => _ukFont;
        public bool IsUnderlyingUiBlocked => _blockedSiblingGroups.Count > 0;
        public bool IsLobbyHubVisible => ClonedMenuRoot != null && ClonedMenuRoot.activeInHierarchy && !_inSettingsView && _session.IsConnected;
        public bool IsSettingsSubPanelVisible => ClonedMenuRoot != null && ClonedMenuRoot.activeInHierarchy && _inSettingsView;
        public bool WantsLanScanning => !_inSettingsView && !_session.IsConnected && _connectMode == 2;

        private readonly MultiplayerUI _ui;
        private readonly SessionManager _session;
        private readonly V1MenuPreview _v1Preview = new V1MenuPreview();

        // Root & shared chrome
        private TMP_FontAsset _ukFont;
        private SettingsMenuAssets _menuAssets;
        private GameObject _hostMenuContainer;
        private Button _anchorButton;
        private Button _nativePlayButton;
        private Button _restartMissionBtn;
        private Button _restartCheckpointBtn;
        private bool _anchorIsMainMenu;
        private bool _hostMenuWasHiddenByUs;
        private bool _loggedCloneDiag;
        private bool _heldDontUnpause;
        private bool _prevDontUnpause;
        private int _closedFrame = -10;
        private bool _pendingOpenNativePlay;
        private float _pendingPlayAt;
        private readonly HashSet<GameObject> _expandedPauseMenus = new HashSet<GameObject>();

        // View switching: Lobby Hub (Connect / Lobby) vs native Settings & Skin sub-panel
        private bool _inSettingsView;
        private int _connectMode; // 0 = Host, 1 = Join by IP, 2 = LAN Lobbies
        private Image _blockerImg;
        private GameObject _hubRoot;
        private GameObject _connectView;
        private GameObject _lobbyView;
        private GameObject _connectHostPanel;
        private GameObject _connectJoinPanel;
        private GameObject _connectLanPanel;
        private readonly Button[] _connectTabBtns = new Button[3];
        private readonly Image[] _connectTabImgs = new Image[3];
        private readonly TMP_Text[] _connectTabTexts = new TMP_Text[3];
        private TMP_InputField _lanSearchInput;
        private string _lanSearchFilter = "";

        // Settings sub-panel elements (cloned native OptionsMenu)
        private Transform _navRail;
        private GameObject _pageContGo;
        private readonly List<GameObject> _settingsHeaderGos = new List<GameObject>(4);
        private Sprite _navPressedSprite;
        private Sprite _navNormalSprite;
        private readonly List<GameObject> _pages = new List<GameObject>(2);
        private readonly List<Transform> _pageContainers = new List<Transform>(2);
        private readonly List<Button> _tabButtons = new List<Button>(2);
        private readonly List<Image> _tabImages = new List<Image>(2);
        private readonly List<TMP_Text> _tabTexts = new List<TMP_Text>(2);

        // 3D V1 preview inside Settings sub-panel
        private GameObject _previewPanelGo;
        private RawImage _previewRawImage;
        private TextMeshProUGUI _previewCaptionText;

        // Connect view widgets
        private TextMeshProUGUI _connectStatusText;
        private TMP_InputField _hostRoomInput;
        private TMP_InputField _hostNickInput;
        private TMP_InputField _hostPortInput;
        private TMP_Dropdown _hostMaxDropdown;
        private TMP_InputField _joinNickInput;
        private TMP_InputField _joinIpInput;
        private TMP_InputField _joinPortInput;
        private Transform _lanListContainer;
        private ScrollRect _lanScroll;
        private readonly List<GameObject> _lanRows = new List<GameObject>();
        private string _lastLanSignature = "";

        // Lobby view widgets (3 columns: Control | Players | Chat)
        private TextMeshProUGUI _lobbyNameText;
        private TextMeshProUGUI _lobbyAddrText;
        private TextMeshProUGUI _lobbyMetaText;
        private TextMeshProUGUI _lobbyPlayersHeader;
        private Button _selectLevelBtn;
        private TMP_Text _selectLevelBtnText;
        private TMP_Text _closeLeaveBtnText;
        private Transform _lobbyPlayersContainer;
        private ScrollRect _lobbyPlayersScroll;
        private readonly List<GameObject> _lobbyPlayerRows = new List<GameObject>();
        private string _lastLobbyPlayersSig = "";
        private Button _lastTpButton;
        private TextMeshProUGUI _lobbyChatText;
        private ScrollRect _lobbyChatScroll;
        private TMP_InputField _lobbyChatInput;
        private int _lastLobbyChatVersion = -1;

        // Settings & Skin widgets
        private TMP_InputField _settingsNickInput;
        private TMP_Dropdown _skinPresetDropdown;
        private Image _bodyColorSwatchImg;
        private TextMeshProUGUI _bodyColorHexText;
        private Slider _bodyRSlider;
        private Slider _bodyGSlider;
        private Slider _bodyBSlider;
        private Image _wingColorSwatchImg;
        private TextMeshProUGUI _wingColorHexText;
        private Slider _wingRSlider;
        private Slider _wingGSlider;
        private Slider _wingBSlider;
        private Image _settingsAvatarImg;
        private TextMeshProUGUI _settingsAvatarFallbackText;
        private Image _settingsAvatarBorderImg;
        private int _lastSettingsAvatarVersion = -1;
        private Toggle _ffToggle;
        private TMP_Dropdown _pvpDamageDropdown;
        private Toggle _whiplashTeammateToggle;
        private Toggle _sharedToggle;
        private Toggle _legacyProjToggle;
        private Toggle _teammateBloodToggle;
        private TMP_Dropdown _chatPosDropdown;
        private TMP_Dropdown _reviveDropdown;
        private Toggle _voiceEnabledToggle;
        private TMP_Dropdown _voiceModeDropdown;
        private TMP_Text _voiceKeybindLabel;
        private TMP_Dropdown _voiceVolumeDropdown;
        private Toggle _voiceProximityToggle;
        private TMP_Dropdown _voiceMicDropdown;
        private readonly List<string> _voiceMicDeviceValues = new List<string>();
        private bool _rebindingVoiceKey;
        private int _rebindStartFrame;
        private bool _suppressControlCallbacks;
        private readonly List<(CanvasGroup Group, bool PrevInteractable, bool PrevBlocksRaycasts)> _blockedSiblingGroups = new List<(CanvasGroup, bool, bool)>();

        // Procedural 9-slice anti-aliased rounded sprites for Lobby Hub & Voice HUD
        private static Sprite _roundedFillSprite;
        private static Sprite _roundedOutlineSprite;
        private static Sprite _micActiveSprite;
        private static Sprite _micMutedSprite;

        private sealed class VoiceBadgeWidget
        {
            public GameObject Root;
            public Image Bg;
            public Image Border;
            public Image Icon;
            public TextMeshProUGUI Label;
            public RectTransform LevelFill;
            public Image LevelImg;
        }

        // In-game minimal HUD overlays (F3 / TAB / FireNet T-chat / Voice)
        private GameObject _hudBarGo;
        private Canvas _hudCanvas;
        private TextMeshProUGUI _hudBarText;
        private GameObject _voiceHudGo;
        private readonly List<VoiceBadgeWidget> _voiceBadges = new List<VoiceBadgeWidget>(8);
        private GameObject _scoreboardGo;
        private TextMeshProUGUI _scoreboardText;
        private GameObject _chatPanelGo;
        private GameObject _chatFeedBgGo;
        private RectTransform _chatBgRt;
        private CanvasGroup _chatBgGroup;
        private TextMeshProUGUI _chatFeedText;
        private GameObject _chatInfoBgGo;
        private RectTransform _chatInfoBgRt;
        private CanvasGroup _chatInfoBgGroup;
        private TextMeshProUGUI _chatInfoText;
        private TMP_InputField _chatInput;
        private bool _chatHasText;
        private float _chatLastMsgTime = -100f;
        private float _chatFlashUntil = -1f;
        private Color _chatFlashColor = Color.white;

        private float _nextLiveRefresh;
        private float _nextBuildAttempt;
        private int _buildAttempts;
        private bool _wasPausedLastFrame;
        private string _cachedLocalIp;
        private static TMP_FontAsset _cachedGlobalFont;

        private static readonly string[] DiffNames = { "HARMLESS", "LENIENT", "STANDARD", "VIOLENT", "BRUTAL", "UKMD" };
        private static readonly string[] ReviveNames = { "SPECTATE", "TIMED", "INSTANT" };
        private static readonly string[] ChatPosNames = { "BOTTOM LEFT", "TOP LEFT", "TOP RIGHT", "BOTTOM RIGHT" };
        private static readonly string[] PvpDamageNames = { "10%", "25%", "50%", "75%", "100%", "150%", "200%" };
        private static readonly int[] PvpDamageValues = { 10, 25, 50, 75, 100, 150, 200 };
        private static readonly string[] VoiceModeNames = { "PUSH TO TALK", "TOGGLE TO TALK" };
        private static readonly string[] VoiceVolumeNames = { "0%", "25%", "50%", "75%", "100%", "125%", "150%", "200%" };
        private static readonly float[] VoiceVolumeValues = { 0f, 0.25f, 0.50f, 0.75f, 1.0f, 1.25f, 1.50f, 2.0f };
        private static readonly string[] MaxPlayerNames = { "2", "3", "4", "5", "6", "7", "8" };
        private static readonly string[] SettingsTabTitles = { "SKIN & PROFILE", "HOST SETTINGS", "VOICE CHAT" };
        private static readonly Color UkRed = new Color(0.86f, 0.22f, 0.20f, 1f);

        private static readonly FieldInfo F_NavRail = AccessTools.Field(typeof(SettingsMenu.Components.SettingsMenu), "navigationRail");
        private static readonly FieldInfo F_PageContainer = AccessTools.Field(typeof(SettingsMenu.Components.SettingsMenu), "pageContainer");
        private static readonly FieldInfo F_TargetContainer = AccessTools.Field(typeof(SettingsPageBuilder), "targetContainer");
        private static readonly FieldInfo F_CatTitle = AccessTools.Field(typeof(SettingsCategoryBuilder), "title");
        private static readonly FieldInfo F_CatButton = AccessTools.Field(typeof(SettingsCategoryBuilder), "button");
        private static readonly FieldInfo F_ItemLabel = AccessTools.Field(typeof(SettingsItemBuilder), "label");
        private static readonly FieldInfo F_ItemSideNote = AccessTools.Field(typeof(SettingsItemBuilder), "sideNote");
        private static readonly FieldInfo F_ItemBlocker = AccessTools.Field(typeof(SettingsItemBuilder), "blocker");
        private static readonly FieldInfo F_Toggle = AccessTools.Field(typeof(SettingsToggle), "toggle");
        private static readonly FieldInfo F_Dropdown = AccessTools.Field(typeof(SettingsDropdown), "dropdown");
        private static readonly FieldInfo F_Slider = AccessTools.Field(typeof(SettingsSlider), "slider");
        private static readonly FieldInfo F_SliderText = AccessTools.Field(typeof(SettingsSlider), "sliderValueToText");
        private static readonly FieldInfo F_ActBtn = AccessTools.Field(typeof(SettingsActionButton), "button");
        private static readonly FieldInfo F_ActLbl = AccessTools.Field(typeof(SettingsActionButton), "label");
        private static readonly FieldInfo F_BhpPressed = AccessTools.Field(typeof(ButtonHighlightParent), "pressedVersion");

        public UkMenuCloner(MultiplayerUI ui, SessionManager session)
        {
            _ui = ui;
            _session = session;
        }

        public void QueueOpenNativePlayMenu()
        {
            _pendingOpenNativePlay = true;
            _pendingPlayAt = Time.realtimeSinceStartup + 0.6f;
        }

        public void OnSceneLoaded()
        {
            InjectedButton = null;
            ClonedMenuRoot = null;
            IsClonedFromOptions = false;
            _hostMenuContainer = null;
            _anchorButton = null;
            _nativePlayButton = null;
            _restartMissionBtn = null;
            _restartCheckpointBtn = null;
            _anchorIsMainMenu = false;
            _hostMenuWasHiddenByUs = false;
            _navRail = null;
            _pageContGo = null;
            _settingsHeaderGos.Clear();
            _blockerImg = null;
            _hubRoot = null;
            _connectView = null;
            _lobbyView = null;
            _connectMode = 0;
            _connectHostPanel = null;
            _connectJoinPanel = null;
            _connectLanPanel = null;
            for (int i = 0; i < 3; i++)
            {
                _connectTabBtns[i] = null;
                _connectTabImgs[i] = null;
                _connectTabTexts[i] = null;
            }
            _joinNickInput = null;
            _lanScroll = null;
            _lobbyPlayersScroll = null;
            _lanSearchInput = null;
            _lanSearchFilter = "";
            _menuAssets = null;
            _pages.Clear();
            _pageContainers.Clear();
            _tabButtons.Clear();
            _tabImages.Clear();
            _tabTexts.Clear();
            _lanRows.Clear();
            _lobbyPlayerRows.Clear();
            _lastLanSignature = "";
            _lastLobbyPlayersSig = "";
            _lastLobbyChatVersion = -1;
            _loggedCloneDiag = false;
            _previewPanelGo = null;
            _previewRawImage = null;
            _previewCaptionText = null;
            _settingsAvatarImg = null;
            _settingsAvatarFallbackText = null;
            _settingsAvatarBorderImg = null;
            _lastSettingsAvatarVersion = -1;
            _lastTpButton = null;
            _expandedPauseMenus.Clear();
            _blockedSiblingGroups.Clear();
            _v1Preview.Dispose();
            _buildAttempts = 0;
            _wasPausedLastFrame = false;
            _nextBuildAttempt = Time.realtimeSinceStartup + 0.15f;

            // Procedural FireNetTheme sprites load on demand
            
            ExtractFont();
            EnsureHudCanvas();
            if (_ukFont != null) ApplyFontToHud();
            TryBuildClonedMenuAndInjectButton();
        }

        public void Update()
        {
            float now = Time.realtimeSinceStartup;
            bool pausedNow = MonoSingleton<OptionsManager>.Instance != null && MonoSingleton<OptionsManager>.Instance.paused;
            bool justPaused = pausedNow && !_wasPausedLastFrame;
            _wasPausedLastFrame = pausedNow;

            bool needCloneCheck = ShouldEagerBuildClonedMenu(SessionManager.GetSafeSceneName()) && ClonedMenuRoot == null;
            if ((InjectedButton == null || needCloneCheck || _ukFont == null) && (justPaused || now >= _nextBuildAttempt))
            {
                _buildAttempts++;
                // After initial scene load attempts, back off heavily during unpaused gameplay to avoid FindObjectsOfType spikes!
                bool inMenu = SessionManager.GetSafeSceneName() == "Main Menu";
                float delay = (inMenu || pausedNow || _buildAttempts <= 3) ? 0.5f : 4.0f;
                _nextBuildAttempt = now + delay;
                ExtractFont();
                if (HudCanvasGo == null) EnsureHudCanvas();
                else if (_ukFont != null) ApplyFontToHud();
                TryBuildClonedMenuAndInjectButton();
            }

            if (FireNetUI.Built && _chatPanelGo != null && _chatPanelGo.activeSelf)
            {
                _chatPanelGo.SetActive(false);
                SyncHudCanvasEnabled();
            }

            if (_pendingOpenNativePlay && now >= _pendingPlayAt && SessionManager.GetSafeSceneName() == "Main Menu")
            {
                if (_nativePlayButton != null && _nativePlayButton.gameObject.activeInHierarchy)
                {
                    _pendingOpenNativePlay = false;
                    _ui.SetPanelOpen(false);
                    _nativePlayButton.onClick?.Invoke();
                }
            }

            if (ClonedMenuRoot != null && ClonedMenuRoot.activeInHierarchy && !_inSettingsView && _session.IsConnected)
            {
                RefreshLobbyChat();
            }

            if (_chatFlashUntil > 0f && _chatInput != null && _chatInput.textComponent != null)
            {
                float rem = _chatFlashUntil - now;
                if (rem <= 0f)
                {
                    _chatFlashUntil = -1f;
                    _chatInput.textComponent.color = FireNetSurface.White;
                }
                else
                {
                    float t = 1f - Mathf.Clamp01(rem / 0.4f);
                    _chatInput.textComponent.color = Color.Lerp(_chatFlashColor, FireNetSurface.White, t);
                }
            }

            if (now >= _nextLiveRefresh)
            {
                _nextLiveRefresh = now + 0.25f;
                if (ClonedMenuRoot != null && ClonedMenuRoot.activeInHierarchy)
                {
                    RefreshDynamicWidgets();
                }
            }

            if (_heldDontUnpause && (ClonedMenuRoot == null || !ClonedMenuRoot.activeInHierarchy) && Time.frameCount > _closedFrame + 1)
            {
                _heldDontUnpause = false;
                if (MonoSingleton<OptionsManager>.Instance != null)
                {
                    MonoSingleton<OptionsManager>.Instance.dontUnpause = _prevDontUnpause;
                }
            }

            if (ClonedMenuRoot != null && ClonedMenuRoot.activeInHierarchy)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                bool wantPreview = _inSettingsView;
                if (_inSettingsView && _rebindingVoiceKey)
                {
                    PollVoiceKeyRebind();
                }
                if (wantPreview)
                {
                    _v1Preview.SetActive(true);
                    _v1Preview.Update(Time.unscaledDeltaTime);
                    if (_v1Preview.IsModelBuilt && _previewRawImage != null && _v1Preview.Texture != null &&
                        (_previewRawImage.texture != _v1Preview.Texture || _previewRawImage.color.a < 0.99f))
                    {
                        _previewRawImage.texture = _v1Preview.Texture;
                        _previewRawImage.color = Color.white;
                    }
                }
                else
                {
                    _v1Preview.SetActive(false);
                }
            }
            else
            {
                _v1Preview.SetActive(false);
            }

            if (_anchorIsMainMenu && _anchorButton != null && InjectedButton != null && _anchorButton.gameObject.activeSelf && !InjectedButton.activeSelf)
            {
                InjectedButton.SetActive(true);
            }
            if (_restartMissionBtn != null)
            {
                bool canRestart = !_session.IsConnected || _session.IsHost;
                if (_restartMissionBtn.interactable != canRestart)
                    _restartMissionBtn.interactable = canRestart;
            }
            if (_restartCheckpointBtn != null)
            {
                bool canRestartCp = !_session.IsConnected || _session.IsHost;
                if (_restartCheckpointBtn.interactable != canRestartCp)
                    _restartCheckpointBtn.interactable = canRestartCp;
            }
        }

        public bool HandleEscape()
        {
            if (_rebindingVoiceKey)
            {
                CancelVoiceKeyRebind();
                return true;
            }
            if (_inSettingsView)
            {
                OpenLobbyHub();
                return true;
            }
            return false;
        }

        public void OpenSettingsSubPanel(int tab = 0)
        {
            if (ClonedMenuRoot == null) TryCloneOriginalOptionsMenu(SessionManager.GetSafeSceneName());
            _inSettingsView = true;
            ActiveTab = Mathf.Clamp(tab, 0, Mathf.Max(0, _pages.Count - 1));
            ApplyActiveView();
            RefreshV1Preview();
            _v1Preview.SetActive(ClonedMenuRoot != null && ClonedMenuRoot.activeInHierarchy);
            SelectTab(ActiveTab);
        }

        public void OpenLobbyHub()
        {
            if (ClonedMenuRoot == null) TryCloneOriginalOptionsMenu(SessionManager.GetSafeSceneName());
            if (_rebindingVoiceKey) CancelVoiceKeyRebind();
            if (_inSettingsView && _settingsNickInput != null)
            {
                _ui.SetNickname(_settingsNickInput.text, broadcastNow: true);
            }
            if (_inSettingsView && _session.IsConnected)
            {
                _session.BroadcastLocalAppearance();
            }
            _inSettingsView = false;
            _v1Preview.SetActive(false);
            ApplyActiveView();
            RefreshDynamicWidgets();
        }

        public void InvalidateLobbyPlayers()
        {
            _lastLobbyPlayersSig = "";
        }

        public bool ClickSelectLevel()
        {
            if (!_session.IsHost) return false;
            string scene = SessionManager.GetSafeSceneName();
            if (scene == "Main Menu")
            {
                _ui.SetPanelOpen(false);
                if (_nativePlayButton == null)
                {
                    TryFindNativePlayButton();
                }
                if (_nativePlayButton != null)
                {
                    _nativePlayButton.onClick?.Invoke();
                    return true;
                }
                return false;
            }
            _ui.OpenNativeLevelSelectOnMainMenu = true;
            _ui.SetPanelOpen(false);
            if (MonoSingleton<OptionsManager>.Instance != null)
            {
                MonoSingleton<OptionsManager>.Instance.QuitMission();
                return true;
            }
            return false;
        }

        public bool IsPauseButtonInsideFrame()
        {
            if (_anchorIsMainMenu || InjectedButton == null || _hostMenuContainer == null) return false;
            RectTransform btnRt = InjectedButton.GetComponent<RectTransform>();
            RectTransform frameRt = _hostMenuContainer.GetComponent<RectTransform>();
            if (btnRt == null || frameRt == null) return false;
            Canvas.ForceUpdateCanvases();
            Vector3[] bc = new Vector3[4];
            Vector3[] fc = new Vector3[4];
            btnRt.GetWorldCorners(bc);
            frameRt.GetWorldCorners(fc);
            float bMinX = float.MaxValue, bMaxX = float.MinValue, bMinY = float.MaxValue, bMaxY = float.MinValue;
            float fMinX = float.MaxValue, fMaxX = float.MinValue, fMinY = float.MaxValue, fMaxY = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                Vector3 bp = frameRt.InverseTransformPoint(bc[i]);
                Vector3 fp = frameRt.InverseTransformPoint(fc[i]);
                if (bp.x < bMinX) bMinX = bp.x;
                if (bp.x > bMaxX) bMaxX = bp.x;
                if (bp.y < bMinY) bMinY = bp.y;
                if (bp.y > bMaxY) bMaxY = bp.y;
                if (fp.x < fMinX) fMinX = fp.x;
                if (fp.x > fMaxX) fMaxX = fp.x;
                if (fp.y < fMinY) fMinY = fp.y;
                if (fp.y > fMaxY) fMaxY = fp.y;
            }
            return bMinX >= fMinX - 1f && bMaxX <= fMaxX + 1f && bMinY >= fMinY - 1f && bMaxY <= fMaxY + 1f;
        }

        public float GetTpButtonHeight()
        {
            if (_lastTpButton == null) return 0f;
            Canvas.ForceUpdateCanvases();
            RectTransform rt = _lastTpButton.transform as RectTransform;
            return rt != null ? rt.rect.height : 0f;
        }

        private void ExtractFont()
        {
            if (_ukFont != null)
            {
                WineCyrillicInput.EnsureCyrillicFallbackFont(_ukFont);
                return;
            }
            if (_cachedGlobalFont != null)
            {
                _ukFont = _cachedGlobalFont;
                WineCyrillicInput.EnsureCyrillicFallbackFont(_ukFont);
                return;
            }
            TMP_FontAsset[] fonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            TMP_FontAsset fallback = null;
            for (int i = 0; i < fonts.Length; i++)
            {
                TMP_FontAsset f = fonts[i];
                if (f == null) continue;
                if (fallback == null) fallback = f;
                if (f.name != null && (f.name.IndexOf("VCR", StringComparison.OrdinalIgnoreCase) >= 0 || f.name.IndexOf("OSD", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    _ukFont = f;
                    break;
                }
            }
            if (_ukFont == null)
            {
                TMP_Text[] texts = UnityEngine.Object.FindObjectsOfType<TMP_Text>(true);
                for (int i = 0; i < texts.Length; i++)
                {
                    if (texts[i] != null && texts[i].font != null)
                    {
                        _ukFont = texts[i].font;
                        if (_ukFont.name.IndexOf("VCR", StringComparison.OrdinalIgnoreCase) >= 0) break;
                    }
                }
            }
            if (_ukFont == null) _ukFont = fallback;
            if (_ukFont != null)
            {
                if (_ukFont.name != null && (_ukFont.name.IndexOf("VCR", StringComparison.OrdinalIgnoreCase) >= 0 || _ukFont.name.IndexOf("OSD", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    _cachedGlobalFont = _ukFont;
                }
                WineCyrillicInput.EnsureCyrillicFallbackFont(_ukFont);
            }
        }

        private void TryFindNativePlayButton()
        {
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                Transform main = root.transform.Find("Main Menu (1)");
                Transform left = main != null ? main.Find("LeftSide") : null;
                Transform cont = left != null ? left.Find("Continue") : null;
                if (cont != null && cont.TryGetComponent<Button>(out Button b))
                {
                    _nativePlayButton = b;
                    return;
                }
            }
            _nativePlayButton = FindButtonAcrossCanvases("PLAY", "CONTINUE");
        }

        private static bool ShouldEagerBuildClonedMenu(string scene)
        {
            // During normal gameplay we use FireNetUI (F1/F2/F3/F4/T), so cloning the entire native OptionsMenu
            // on every level load wastes hundreds of GameObjects & milliseconds. Build lazily on demand instead!
            return !string.IsNullOrEmpty(Plugin.Cli.TestScenario) && scene == "Main Menu";
        }

        private void TryBuildClonedMenuAndInjectButton()
        {
            string scene = SessionManager.GetSafeSceneName();
            if (scene == "Bootstrap" || scene == "Intro") return;
            if (scene == "Main Menu" && _nativePlayButton == null) TryFindNativePlayButton();
            if (ClonedMenuRoot == null && ShouldEagerBuildClonedMenu(scene)) TryCloneOriginalOptionsMenu(scene);
            if (InjectedButton == null) TryInjectMainOrPauseButton(scene);
        }

        private void TryInjectMainOrPauseButton(string scene)
        {
            bool isMainMenu = scene == "Main Menu";
            Button anchor = null;

            if (isMainMenu)
            {
                Transform mainMenu1 = null;
                foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                {
                    Transform t = root.transform.Find("Main Menu (1)");
                    if (t != null) { mainMenu1 = t; break; }
                }
                Transform leftSideTr = mainMenu1 != null ? mainMenu1.Find("LeftSide") : null;
                GameObject leftSide = leftSideTr != null ? leftSideTr.gameObject : GameObject.Find("LeftSide");
                if (leftSide != null)
                {
                    anchor = FindButtonUnder(leftSide.transform, "OPTIONS", "PLAY", "CREDITS", "QUIT");
                    if (anchor != null) _hostMenuContainer = leftSide;
                }
                if (anchor == null)
                {
                    anchor = FindButtonAcrossCanvases("OPTIONS", "PLAY", "CREDITS", "QUIT");
                    if (anchor != null && _hostMenuContainer == null) _hostMenuContainer = anchor.transform.parent?.gameObject;
                }
            }
            else
            {
                GameObject pause = MonoSingleton<OptionsMenuToManager>.Instance != null ? MonoSingleton<OptionsMenuToManager>.Instance.pauseMenu : null;
                if (pause != null)
                {
                    anchor = FindButtonUnder(pause.transform, "OPTIONS", "RESUME", "QUIT MISSION");
                    _hostMenuContainer = pause;
                }
            }

            if (anchor == null || anchor.transform.parent == null) return;
            Transform parent = anchor.transform.parent;

            Transform existing = parent.Find("UKMP_MenuButton");
            if (existing != null)
            {
                InjectedButton = existing.gameObject;
                _anchorButton = anchor;
                _anchorIsMainMenu = isMainMenu;
                return;
            }

            GameObject clone = UnityEngine.Object.Instantiate(anchor.gameObject, parent, false);
            clone.name = "UKMP_MenuButton";

            if (isMainMenu)
            {
                Transform play = parent.Find("Continue") ?? FindButtonUnder(parent, "PLAY")?.transform;
                Transform options = parent.Find("Options") ?? anchor.transform;
                RectTransform optionsRt = options as RectTransform;
                RectTransform playRt = play as RectTransform;
                float step = (playRt != null && optionsRt != null) ? (playRt.anchoredPosition.y - optionsRt.anchoredPosition.y) : 75f;
                if (step < 20f || step > 200f) step = 75f;

                if (optionsRt != null)
                {
                    float refY = optionsRt.anchoredPosition.y;
                    foreach (Transform child in parent)
                    {
                        if (child == clone.transform) continue;
                        if (child is RectTransform crt && crt != optionsRt && crt.anchoredPosition.y < refY - 1f)
                        {
                            crt.anchoredPosition -= new Vector2(0f, step);
                        }
                    }
                    RectTransform cloneRt = clone.transform as RectTransform;
                    if (cloneRt != null)
                    {
                        cloneRt.anchoredPosition = new Vector2(optionsRt.anchoredPosition.x, refY - step);
                    }
                }
                clone.transform.SetSiblingIndex(Mathf.Clamp(options.GetSiblingIndex() + 1, 0, parent.childCount - 1));
                ObjectActivateInSequence seq = parent.GetComponent<ObjectActivateInSequence>();
                if (seq != null && seq.objectsToActivate != null)
                {
                    var list = new List<GameObject>(seq.objectsToActivate);
                    int at = list.IndexOf(options.gameObject);
                    list.Insert(at >= 0 ? at + 1 : list.Count, clone);
                    seq.objectsToActivate = list.ToArray();
                }
                clone.SetActive(options.gameObject.activeSelf);
            }
            else
            {
                // Expand the chamfered ULTRAKILL pause frame by exactly 1 button row and place MULTIPLAYER cleanly between OPTIONS and QUIT MISSION!
                RectTransform panelRt = parent as RectTransform;
                RectTransform optRt = (parent.Find("Options") ?? anchor.transform) as RectTransform;
                RectTransform cloneRt = clone.transform as RectTransform;
                if (panelRt != null && optRt != null && cloneRt != null && _expandedPauseMenus.Add(parent.gameObject))
                {
                    float oldH = panelRt.rect.height;
                    var vanillaBtns = new List<RectTransform>();
                    foreach (Transform t in parent)
                    {
                        if (t == clone.transform || !t.gameObject.activeSelf) continue;
                        if (t.GetComponent<Button>() != null && !t.name.StartsWith("UKMP_", StringComparison.Ordinal))
                        {
                            vanillaBtns.Add((RectTransform)t);
                        }
                    }
                    vanillaBtns.Sort((a, b) => TopOf(b, oldH).CompareTo(TopOf(a, oldH)));

                    float step = 62f;
                    if (vanillaBtns.Count >= 2)
                    {
                        float d = Mathf.Abs(TopOf(vanillaBtns[0], oldH) - TopOf(vanillaBtns[1], oldH));
                        if (d >= 36f && d <= 140f) step = d;
                    }

                    float optTop = TopOf(optRt, oldH);
                    var savedTops = new Dictionary<RectTransform, float>();
                    foreach (Transform t in parent)
                    {
                        if (t == clone.transform) continue;
                        if (t is RectTransform rt && Mathf.Abs(rt.anchorMin.y - rt.anchorMax.y) < 0.001f)
                        {
                            savedTops[rt] = TopOf(rt, oldH);
                        }
                    }

                    panelRt.sizeDelta += new Vector2(0f, step);
                    panelRt.anchoredPosition += new Vector2(0f, (0.5f - panelRt.pivot.y) * step);
                    float newH = oldH + step;

                    foreach (var kv in savedTops)
                    {
                        float rel = kv.Value;
                        if (rel < optTop - 1f)
                        {
                            SetTopOf(kv.Key, rel - step, newH);
                        }
                        else
                        {
                            SetTopOf(kv.Key, rel, newH);
                        }
                    }

                    cloneRt.anchorMin = optRt.anchorMin;
                    cloneRt.anchorMax = optRt.anchorMax;
                    cloneRt.pivot = optRt.pivot;
                    cloneRt.sizeDelta = optRt.sizeDelta;
                    cloneRt.anchoredPosition = new Vector2(optRt.anchoredPosition.x, 0f);
                    SetTopOf(cloneRt, optTop - step, newH);
                    clone.transform.SetSiblingIndex(Mathf.Clamp(optRt.GetSiblingIndex() + 1, 0, parent.childCount - 1));
                    clone.SetActive(true);
                }
            }

            CleanClonedButton(clone, true);
            Button btn = clone.GetComponent<Button>();
            if (btn != null)
            {
                btn.onClick = new Button.ButtonClickedEvent();
                btn.onClick.AddListener(() =>
                {
                    _ui.TogglePanel();
                });
            }
            SetButtonText(clone, "MULTIPLAYER");
            if (!isMainMenu)
            {
                _restartMissionBtn = FindButtonUnder(parent, "RESTART MISSION");
                if (_restartMissionBtn != null)
                {
                    _restartMissionBtn.interactable = !_session.IsConnected || _session.IsHost;
                }
                _restartCheckpointBtn = FindButtonUnder(parent, "RESTART CHECKPOINT");
                if (_restartCheckpointBtn != null)
                {
                    _restartCheckpointBtn.interactable = !_session.IsConnected || _session.IsHost;
                }
            }
            InjectedButton = clone;
            _anchorButton = anchor;
            _anchorIsMainMenu = isMainMenu;
            Plugin.Log?.LogInfo($"[UI] Cloned real ULTRAKILL '{GetButtonLabel(anchor)}' button -> 'MULTIPLAYER' under '{parent.name}' (scene='{scene}', active={clone.activeSelf}).");
        }

        private static float TopOf(RectTransform rt, float parentH) => -(1f - rt.anchorMin.y) * parentH + rt.anchoredPosition.y;
        private static void SetTopOf(RectTransform rt, float rel, float parentH) =>
            rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, rel + (1f - rt.anchorMin.y) * parentH);

        private void TryCloneOriginalOptionsMenu(string scene)
        {
            OptionsMenuToManager omtm = MonoSingleton<OptionsMenuToManager>.Instance;
            SettingsMenu.Components.SettingsMenu origSettings = omtm != null ? omtm.optionsMenu : null;
            if (origSettings == null)
            {
                origSettings = UnityEngine.Object.FindObjectOfType<SettingsMenu.Components.SettingsMenu>(true);
            }
            if (origSettings == null) return;

            Transform origNav = F_NavRail?.GetValue(origSettings) as Transform;
            Transform origPageCont = F_PageContainer?.GetValue(origSettings) as Transform;
            if (origNav == null || origPageCont == null)
            {
                if (!_loggedCloneDiag)
                {
                    _loggedCloneDiag = true;
                    Plugin.Log?.LogWarning($"[UI] origSettings found but navRail={origNav != null}, pageCont={origPageCont != null}");
                }
                return;
            }

            SettingsPageBuilder[] builders = origPageCont.GetComponentsInChildren<SettingsPageBuilder>(true);
            SettingsPageBuilder templateBuilder = null;
            for (int i = 0; i < builders.Length; i++)
            {
                if (builders[i] != null && builders[i].assets != null)
                {
                    Transform tc = F_TargetContainer?.GetValue(builders[i]) as Transform;
                    if (tc != null) { templateBuilder = builders[i]; break; }
                }
            }
            if (templateBuilder == null) return;

            _menuAssets = templateBuilder.assets;
            GameObject origGo = origSettings.gameObject;
            Transform cloneParent = origGo.transform.parent;

            bool wasActive = origGo.activeSelf;
            if (wasActive) origGo.SetActive(false);

            GameObject mpRoot = UnityEngine.Object.Instantiate(origGo, cloneParent, false);
            mpRoot.name = "UKMP_ClonedOptionsMenu";
            mpRoot.SetActive(false);

            if (wasActive) origGo.SetActive(true);

            SettingsMenu.Components.SettingsMenu clonedSm = mpRoot.GetComponent<SettingsMenu.Components.SettingsMenu>();
            _navRail = clonedSm != null ? F_NavRail?.GetValue(clonedSm) as Transform : null;
            Transform clonedPageCont = clonedSm != null ? F_PageContainer?.GetValue(clonedSm) as Transform : null;
            _pageContGo = clonedPageCont != null ? clonedPageCont.gameObject : null;

            int templatePageIdx = -1;
            Transform cur = templateBuilder.transform;
            while (cur != null && cur.parent != origPageCont) cur = cur.parent;
            if (cur != null) templatePageIdx = cur.GetSiblingIndex();

            if (_navRail == null || clonedPageCont == null || templatePageIdx < 0 || templatePageIdx >= clonedPageCont.childCount)
            {
                UnityEngine.Object.DestroyImmediate(mpRoot);
                return;
            }

            GameObject rawTemplatePage = clonedPageCont.GetChild(templatePageIdx).gameObject;
            SettingsPageBuilder rawPb = rawTemplatePage.GetComponentInChildren<SettingsPageBuilder>(true);
            Transform rawTc = rawPb != null ? F_TargetContainer?.GetValue(rawPb) as Transform : null;
            string tcRelPath = rawTc != null ? GetRelativePath(rawTemplatePage.transform, rawTc) : null;

            ButtonHighlightParent bhp = _navRail.GetComponentInChildren<ButtonHighlightParent>(true);
            if (bhp != null)
            {
                _navPressedSprite = F_BhpPressed?.GetValue(bhp) as Sprite;
                UnityEngine.Object.DestroyImmediate(bhp);
            }

            StripSettingsLogicRecursively(mpRoot);

            MenuEsc[] escs = mpRoot.GetComponentsInChildren<MenuEsc>(true);
            for (int i = 0; i < escs.Length; i++)
            {
                escs[i].HardClose = false;
                escs[i].DontClose = true;
                escs[i].previousPage = null;
            }

            TMP_Text[] allTexts = mpRoot.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < allTexts.Length; i++)
            {
                if (allTexts[i] == null) continue;
                string up = allTexts[i].text != null ? allTexts[i].text.Trim().ToUpperInvariant() : "";
                if (up.Contains("OPTIONS") || up.Contains("SETTINGS"))
                {
                    allTexts[i].text = "--SETTINGS--";
                    allTexts[i].enableWordWrapping = false;
                    if (_ukFont == null && allTexts[i].font != null)
                    {
                        _ukFont = allTexts[i].font;
                    }
                    _settingsHeaderGos.Add(allTexts[i].gameObject);
                }
            }

            RebuildNavigationRail();

            // Build 2 native Settings pages: SKIN & PROFILE, SESSION RULES
            GameObject pageTemplateCopy = UnityEngine.Object.Instantiate(rawTemplatePage, clonedPageCont, false);
            pageTemplateCopy.name = "UKMP_PageTemplate";
            pageTemplateCopy.SetActive(false);

            for (int i = clonedPageCont.childCount - 1; i >= 0; i--)
            {
                GameObject ch = clonedPageCont.GetChild(i).gameObject;
                if (ch != pageTemplateCopy) UnityEngine.Object.DestroyImmediate(ch);
            }

            for (int i = 0; i < SettingsTabTitles.Length; i++)
            {
                GameObject pg = UnityEngine.Object.Instantiate(pageTemplateCopy, clonedPageCont, false);
                pg.name = $"UKMP_SettingsPage_{SettingsTabTitles[i]}";
                pg.SetActive(false);

                Transform container = !string.IsNullOrEmpty(tcRelPath) ? pg.transform.Find(tcRelPath) : null;
                if (container == null)
                {
                    VerticalLayoutGroup vlg = pg.GetComponentInChildren<VerticalLayoutGroup>(true);
                    container = vlg != null ? vlg.transform : pg.transform;
                }
                for (int c = container.childCount - 1; c >= 0; c--)
                {
                    UnityEngine.Object.DestroyImmediate(container.GetChild(c).gameObject);
                }

                if (pg.transform is RectTransform pgRt) SetRect(pgRt, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                ScrollRect sr = pg.GetComponentInChildren<ScrollRect>(true);
                if (sr != null)
                {
                    ConfigureScrollRectForWheel(sr, container);
                    sr.verticalNormalizedPosition = 1f;
                    if (sr.transform is RectTransform srRt && srRt != pg.transform)
                        SetRect(srRt, Vector2.zero, Vector2.one, new Vector2(4f, 4f), new Vector2(-4f, -4f));
                    if (sr.viewport != null)
                        SetRect(sr.viewport, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(sr.verticalScrollbar != null ? -26f : 0f, 0f));
                    if (sr.verticalScrollbar != null && sr.verticalScrollbar.transform is RectTransform sbRt)
                    {
                        sbRt.anchorMin = new Vector2(1f, 0f);
                        sbRt.anchorMax = new Vector2(1f, 1f);
                        sbRt.pivot = new Vector2(1f, 0.5f);
                        sbRt.anchoredPosition = Vector2.zero;
                        sbRt.sizeDelta = new Vector2(20f, 0f);
                    }
                }
                _pages.Add(pg);
                _pageContainers.Add(container);
            }
            UnityEngine.Object.DestroyImmediate(pageTemplateCopy);

            PopulateSkinProfilePage(_pageContainers[0]);
            PopulateSessionRulesPage(_pageContainers[1]);
            PopulateVoiceChatPage(_pageContainers[2]);

            if (clonedPageCont is RectTransform pageContRt)
            {
                SetRect(pageContRt, new Vector2(0.22f, 0.04f), new Vector2(0.68f, 0.87f), Vector2.zero, Vector2.zero);
            }

            // Transparent raycast blocker behind MP menu so native ULTRAKILL V1 schematic & frame stay 100% crisp
            GameObject blockerGo = new GameObject("UKMP_InputBlocker", typeof(RectTransform), typeof(Image));
            blockerGo.transform.SetParent(mpRoot.transform, false);
            blockerGo.transform.SetSiblingIndex(0);
            SetRect(blockerGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _blockerImg = blockerGo.GetComponent<Image>();
            _blockerImg.color = new Color(0f, 0f, 0f, 0f);
            _blockerImg.raycastTarget = true;

            BuildV1PreviewPanel(mpRoot.transform);
            BuildLobbyHub(mpRoot.transform);

            ClonedMenuRoot = mpRoot;
            IsClonedFromOptions = true;

            SyncInputsFromUIState();
            SelectTab(0);
            ApplyActiveView();

            Plugin.Log?.LogInfo($"[UI] Built Lobby Hub + native Settings & Skin sub-panel (font='{_ukFont?.name}', scene='{scene}').");
        }

        private void RebuildNavigationRail()
        {
            Button[] railBtns = _navRail.GetComponentsInChildren<Button>(true);
            Button backBtn = null;
            Button tabTemplate = null;

            for (int i = 0; i < railBtns.Length; i++)
            {
                Button b = railBtns[i];
                if (b == null) continue;
                string lbl = GetButtonLabel(b).ToUpperInvariant();
                if (lbl == "BACK" || lbl == "RETURN" || b.name.IndexOf("Back", StringComparison.OrdinalIgnoreCase) >= 0)
                    backBtn = b;
                else if (tabTemplate == null)
                    tabTemplate = b;
            }
            if (tabTemplate == null) return;
            Image tImg = tabTemplate.GetComponent<Image>();
            if (tImg != null) _navNormalSprite = tImg.sprite;

            Transform btnParent = tabTemplate.transform.parent;
            GameObject templateCopy = UnityEngine.Object.Instantiate(tabTemplate.gameObject, btnParent, false);
            templateCopy.SetActive(false);

            List<GameObject> toDestroy = new List<GameObject>();
            for (int i = 0; i < btnParent.childCount; i++)
            {
                Transform ch = btnParent.GetChild(i);
                if (ch.gameObject == templateCopy) continue;
                if (backBtn != null && (ch == backBtn.transform || ch.IsChildOf(backBtn.transform) || backBtn.transform.IsChildOf(ch)))
                    continue;
                toDestroy.Add(ch.gameObject);
            }
            for (int i = 0; i < toDestroy.Count; i++) UnityEngine.Object.DestroyImmediate(toDestroy[i]);

            for (int i = 0; i < SettingsTabTitles.Length; i++)
            {
                int tabIdx = i;
                GameObject tGo = UnityEngine.Object.Instantiate(templateCopy, btnParent, false);
                tGo.name = $"UKMP_Tab_{SettingsTabTitles[i]}";
                tGo.SetActive(true);
                tGo.transform.SetSiblingIndex(i);
                CleanClonedButton(tGo, false);
                Button b = tGo.GetComponent<Button>();
                Image img = tGo.GetComponent<Image>();
                TMP_Text txt = tGo.GetComponentInChildren<TMP_Text>(true);
                if (b != null)
                {
                    b.onClick = new Button.ButtonClickedEvent();
                    b.onClick.AddListener(() => SelectTab(tabIdx));
                }
                if (txt != null)
                {
                    txt.text = SettingsTabTitles[i];
                    if (_ukFont == null && txt.font != null)
                    {
                        _ukFont = txt.font;
                    }
                }
                _tabButtons.Add(b);
                _tabImages.Add(img);
                _tabTexts.Add(txt);
            }
            UnityEngine.Object.DestroyImmediate(templateCopy);

            if (backBtn != null)
            {
                CleanClonedButton(backBtn.gameObject, true);
                SetButtonText(backBtn.gameObject, "BACK TO LOBBY");
                backBtn.onClick = new Button.ButtonClickedEvent();
                backBtn.onClick.AddListener(OpenLobbyHub);
                backBtn.transform.SetAsLastSibling();
            }
        }

    }
}
