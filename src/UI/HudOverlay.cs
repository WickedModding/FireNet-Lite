using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Players;
using UltrakillFullMP.UI.FireNet;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace UltrakillFullMP.UI
{
    public sealed partial class UkMenuCloner
    {

        private void EnsureHudCanvas()
        {
            if (HudCanvasGo != null) return;
            // Procedural FireNetTheme sprites load on demand

            HudCanvasGo = new GameObject("UKMP_HudCanvas");
            UnityEngine.Object.DontDestroyOnLoad(HudCanvasGo);
            Canvas c = HudCanvasGo.AddComponent<Canvas>();
            _hudCanvas = c;
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = 450;
            CanvasScaler cs = HudCanvasGo.AddComponent<CanvasScaler>();
            cs.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            cs.referenceResolution = new Vector2(1280f, 720f);
            cs.matchWidthOrHeight = 0.5f;
            HudCanvasGo.AddComponent<GraphicRaycaster>();

            _hudBarGo = new GameObject("NetMiniHud", typeof(RectTransform), typeof(Image));
            _hudBarGo.transform.SetParent(HudCanvasGo.transform, false);
            SetRect(_hudBarGo.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-590f, -34f), new Vector2(-10f, -8f));
            FireNetSurface.Apply(_hudBarGo.GetComponent<Image>(), FireNetSurfaceKind.Fill, FireNetSurface.Semi, 3.5f);
            _hudBarText = MakeHudText(_hudBarGo.transform, "", 13f, TextAlignmentOptions.MidlineRight);
            SetRect(_hudBarText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));
            _hudBarGo.SetActive(false);

            // Ultra-minimalist top-left voice indicator stack (no boxes, no borders, no clutter)
            _voiceBadges.Clear();
            _voiceHudGo = new GameObject("VoiceHud", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            _voiceHudGo.transform.SetParent(HudCanvasGo.transform, false);
            RectTransform vhRt = _voiceHudGo.GetComponent<RectTransform>();
            vhRt.anchorMin = new Vector2(0f, 1f);
            vhRt.anchorMax = new Vector2(0f, 1f);
            vhRt.pivot = new Vector2(0f, 1f);
            vhRt.anchoredPosition = new Vector2(16f, -14f);
            vhRt.sizeDelta = new Vector2(220f, 0f);
            VerticalLayoutGroup vhVlg = _voiceHudGo.GetComponent<VerticalLayoutGroup>();
            vhVlg.childAlignment = TextAnchor.UpperLeft;
            vhVlg.spacing = 4f;
            vhVlg.childControlWidth = false;
            vhVlg.childControlHeight = false;
            vhVlg.childForceExpandWidth = false;
            vhVlg.childForceExpandHeight = false;
            ContentSizeFitter vhCsf = _voiceHudGo.GetComponent<ContentSizeFitter>();
            vhCsf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            vhCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _voiceHudGo.SetActive(false);

            // FireNet-styled TAB Scoreboard
            _scoreboardGo = new GameObject("Scoreboard", typeof(RectTransform), typeof(Image));
            _scoreboardGo.transform.SetParent(HudCanvasGo.transform, false);
            SetRect(_scoreboardGo.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-350f, -150f), new Vector2(350f, 150f));
            FireNetSurface.Apply(_scoreboardGo.GetComponent<Image>(), FireNetSurfaceKind.Back, FireNetSurface.Semi, 2f);
            GameObject sbDeco = new GameObject("Deco", typeof(RectTransform), typeof(Image));
            sbDeco.transform.SetParent(_scoreboardGo.transform, false);
            SetRect(sbDeco.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(-10f, -10f), new Vector2(10f, 10f));
            Image sbDecoImg = sbDeco.GetComponent<Image>();
            FireNetSurface.Apply(sbDecoImg, FireNetSurfaceKind.BorderLarge, FireNetSurface.Semi, 2f);
            sbDecoImg.raycastTarget = false;
            _scoreboardText = MakeHudText(_scoreboardGo.transform, "", 14f, TextAlignmentOptions.TopLeft);
            SetRect(_scoreboardText.rectTransform, Vector2.zero, Vector2.one, new Vector2(20f, 18f), new Vector2(-20f, -18f));
            _scoreboardGo.SetActive(false);

            _chatPanelGo = new GameObject("ChatPanel", typeof(RectTransform));
            _chatPanelGo.transform.SetParent(HudCanvasGo.transform, false);
            SetRect(_chatPanelGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            // 1. Dynamic-height translucent chat feed box (FireNet Tex.Fill + Pal.Invi + smooth CanvasGroup fade)
            GameObject feedBg = new GameObject("ChatFeedBg", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            feedBg.transform.SetParent(_chatPanelGo.transform, false);
            Image feedBgImg = feedBg.GetComponent<Image>();
            FireNetSurface.Apply(feedBgImg, FireNetSurfaceKind.Fill, FireNetSurface.Invi, 3.5f);
            feedBgImg.raycastTarget = false;
            _chatFeedBgGo = feedBg;
            _chatBgRt = feedBg.GetComponent<RectTransform>();
            _chatBgGroup = feedBg.GetComponent<CanvasGroup>();
            _chatBgGroup.alpha = 0f;
            _chatBgGroup.blocksRaycasts = false;
            FireNetPanelFader chatFader = feedBg.AddComponent<FireNetPanelFader>();
            chatFader.Group = _chatBgGroup;
            chatFader.Speed = 12f;
            chatFader.TargetVisible = () => _chatHasText && (_ui.IsChatOpen || Time.realtimeSinceStartup - _chatLastMsgTime < 8f);

            _chatFeedText = MakeHudText(feedBg.transform, "", 13f, TextAlignmentOptions.MidlineLeft);
            _chatFeedText.color = FireNetSurface.White;
            _chatFeedText.enableWordWrapping = true;
            _chatFeedText.overflowMode = TextOverflowModes.Overflow;
            SetRect(_chatFeedText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 6f), new Vector2(-10f, -6f));

            // 2. Typing indicator pill (FireNet infoBg: Tex.Fill + Pal.Invi, sits right above full-width input bar)
            GameObject infoBg = new GameObject("ChatInfoBg", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            infoBg.transform.SetParent(_chatPanelGo.transform, false);
            Image infoBgImg = infoBg.GetComponent<Image>();
            FireNetSurface.Apply(infoBgImg, FireNetSurfaceKind.Fill, FireNetSurface.Invi, 3.5f);
            infoBgImg.raycastTarget = false;
            _chatInfoBgGo = infoBg;
            _chatInfoBgRt = infoBg.GetComponent<RectTransform>();
            _chatInfoBgGroup = infoBg.GetComponent<CanvasGroup>();
            _chatInfoBgGroup.alpha = 0f;
            _chatInfoBgGroup.blocksRaycasts = false;
            FireNetPanelFader infoFader = infoBg.AddComponent<FireNetPanelFader>();
            infoFader.Group = _chatInfoBgGroup;
            infoFader.Speed = 12f;
            infoFader.TargetVisible = () => _ui.IsChatOpen;

            _chatInfoText = MakeHudText(infoBg.transform, "You are typing...", 12f, TextAlignmentOptions.MidlineLeft);
            _chatInfoText.color = FireNetSurface.White;
            _chatInfoText.enableWordWrapping = false;
            SetRect(_chatInfoText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));

            // 3. Full-width bottom input bar (exact FireNet Chat.cs bottom strip!)
            GameObject inpGo = new GameObject("ChatInput", typeof(RectTransform), typeof(Image));
            inpGo.transform.SetParent(_chatPanelGo.transform, false);
            SetRect(inpGo.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(16f, 12f), new Vector2(-16f, 44f));
            Image inpBg = inpGo.GetComponent<Image>();
            FireNetSurface.Apply(inpBg, FireNetSurfaceKind.Fill, FireNetSurface.InputBg, 3.5f);

            GameObject ta = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
            ta.transform.SetParent(inpGo.transform, false);
            SetRect(ta.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-12f, -2f));
            TextMeshProUGUI ph = MakeHudText(ta.transform, "Type a message or /help...", 15f, TextAlignmentOptions.MidlineLeft);
            ph.color = FireNetSurface.Light;
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            TextMeshProUGUI ct = MakeHudText(ta.transform, "", 15f, TextAlignmentOptions.MidlineLeft);
            ct.color = FireNetSurface.White;
            ct.enableWordWrapping = false;
            SetRect(ct.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            // Deactivate BEFORE AddComponent<TMP_InputField> so TMP initializes with valid textComponent & textViewport!
            inpGo.SetActive(false);
            _chatInput = inpGo.AddComponent<TMP_InputField>();
            _chatInput.targetGraphic = inpBg;
            _chatInput.textViewport = ta.GetComponent<RectTransform>();
            _chatInput.textComponent = ct;
            _chatInput.placeholder = ph;
            if (_ukFont != null) _chatInput.fontAsset = _ukFont;
            _chatInput.pointSize = 15f;
            _chatInput.caretColor = FireNetSurface.White;
            _chatInput.customCaretColor = true;
            _chatInput.selectionColor = new Color(1f, 0.2f, 0.14f, 0.45f);
            _chatInput.lineType = TMP_InputField.LineType.SingleLine;
            _chatInput.restoreOriginalTextOnEscape = false;
            _chatInput.resetOnDeActivation = false;
            _chatInput.characterLimit = 256;
            _chatInput.onSubmit.AddListener(v => _ui.SubmitHudChat(v));
            WineCyrillicInput.Attach(_chatInput, () => _ui.IsChatOpeningFrame);
            ApplyChatPosition();
            if (FireNetUI.Built && _chatPanelGo != null) _chatPanelGo.SetActive(false);
            SyncHudCanvasEnabled();
        }

        private void SyncHudCanvasEnabled()
        {
            if (_hudCanvas == null) return;
            bool markersActive = MpRuntime.Instance?.Markers != null && MpRuntime.Instance.Markers.ActiveMarkerCount > 0;
            bool need = markersActive ||
                        (_hudBarGo != null && _hudBarGo.activeSelf) ||
                        (_voiceHudGo != null && _voiceHudGo.activeSelf) ||
                        (_scoreboardGo != null && _scoreboardGo.activeSelf) ||
                        (!FireNetUI.Built && _chatPanelGo != null && _chatPanelGo.activeSelf);
            if (_hudCanvas.enabled != need)
                _hudCanvas.enabled = need;
        }

        public void ApplyChatPosition()
        {
            if (_chatBgRt == null || _chatInfoBgRt == null) return;

            ChatHudPosition pos = Plugin.ModCfg != null ? Plugin.ModCfg.ChatPosition.Value : ChatHudPosition.BottomLeft;
            const float feedWidth = 440f;
            const float edgeX = 16f;
            const float bottomInfoY = 50f;
            const float infoH = 24f;
            const float bottomFeedY = 80f;
            const float topEdgeY = 40f;

            float prefH = 28f;
            if (_chatFeedText != null && !string.IsNullOrEmpty(_chatFeedText.text))
            {
                Vector2 pref = _chatFeedText.GetPreferredValues(_chatFeedText.text, feedWidth - 20f, 0f);
                prefH = Mathf.Clamp(pref.y + 14f, 28f, 340f);
            }

            float infoW = 160f;
            if (_chatInfoText != null)
            {
                Vector2 ipref = _chatInfoText.GetPreferredValues(_chatInfoText.text);
                infoW = Mathf.Clamp(ipref.x + 22f, 120f, 320f);
            }

            switch (pos)
            {
                case ChatHudPosition.TopLeft:
                    _chatBgRt.anchorMin = _chatBgRt.anchorMax = new Vector2(0f, 1f);
                    _chatBgRt.pivot = new Vector2(0f, 1f);
                    _chatBgRt.sizeDelta = new Vector2(feedWidth, prefH);
                    _chatBgRt.anchoredPosition = new Vector2(edgeX, -topEdgeY);

                    _chatInfoBgRt.anchorMin = _chatInfoBgRt.anchorMax = new Vector2(0f, 0f);
                    _chatInfoBgRt.pivot = new Vector2(0f, 0f);
                    _chatInfoBgRt.sizeDelta = new Vector2(infoW, infoH);
                    _chatInfoBgRt.anchoredPosition = new Vector2(edgeX, bottomInfoY);

                    if (_chatFeedText != null) _chatFeedText.alignment = TextAlignmentOptions.TopLeft;
                    break;

                case ChatHudPosition.TopRight:
                    _chatBgRt.anchorMin = _chatBgRt.anchorMax = new Vector2(1f, 1f);
                    _chatBgRt.pivot = new Vector2(1f, 1f);
                    _chatBgRt.sizeDelta = new Vector2(feedWidth, prefH);
                    _chatBgRt.anchoredPosition = new Vector2(-edgeX, -topEdgeY);

                    _chatInfoBgRt.anchorMin = _chatInfoBgRt.anchorMax = new Vector2(1f, 0f);
                    _chatInfoBgRt.pivot = new Vector2(1f, 0f);
                    _chatInfoBgRt.sizeDelta = new Vector2(infoW, infoH);
                    _chatInfoBgRt.anchoredPosition = new Vector2(-edgeX, bottomInfoY);

                    if (_chatFeedText != null) _chatFeedText.alignment = TextAlignmentOptions.TopRight;
                    break;

                case ChatHudPosition.BottomRight:
                    _chatBgRt.anchorMin = _chatBgRt.anchorMax = new Vector2(1f, 0f);
                    _chatBgRt.pivot = new Vector2(1f, 0f);
                    _chatBgRt.sizeDelta = new Vector2(feedWidth, prefH);
                    _chatBgRt.anchoredPosition = new Vector2(-edgeX, bottomFeedY);

                    _chatInfoBgRt.anchorMin = _chatInfoBgRt.anchorMax = new Vector2(1f, 0f);
                    _chatInfoBgRt.pivot = new Vector2(1f, 0f);
                    _chatInfoBgRt.sizeDelta = new Vector2(infoW, infoH);
                    _chatInfoBgRt.anchoredPosition = new Vector2(-edgeX, bottomInfoY);

                    if (_chatFeedText != null) _chatFeedText.alignment = TextAlignmentOptions.BottomRight;
                    break;

                default: // BottomLeft (exact FireNet default placement right above infoBg + input bar)
                    _chatBgRt.anchorMin = _chatBgRt.anchorMax = new Vector2(0f, 0f);
                    _chatBgRt.pivot = new Vector2(0f, 0f);
                    _chatBgRt.sizeDelta = new Vector2(feedWidth, prefH);
                    _chatBgRt.anchoredPosition = new Vector2(edgeX, bottomFeedY);

                    _chatInfoBgRt.anchorMin = _chatInfoBgRt.anchorMax = new Vector2(0f, 0f);
                    _chatInfoBgRt.pivot = new Vector2(0f, 0f);
                    _chatInfoBgRt.sizeDelta = new Vector2(infoW, infoH);
                    _chatInfoBgRt.anchoredPosition = new Vector2(edgeX, bottomInfoY);

                    if (_chatFeedText != null) _chatFeedText.alignment = TextAlignmentOptions.BottomLeft;
                    break;
            }
        }

        public void SetPanelVisible(bool open)
        {
            if (open && ClonedMenuRoot == null)
            {
                TryCloneOriginalOptionsMenu(SessionManager.GetSafeSceneName());
                if (InjectedButton == null) TryInjectMainOrPauseButton(SessionManager.GetSafeSceneName());
            }
            if (ClonedMenuRoot == null) return;

            OptionsManager om = MonoSingleton<OptionsManager>.Instance;
            GameStateManager gsm = GameStateManager.Instance;

            if (open)
            {
                _inSettingsView = false;
                ClonedMenuRoot.SetActive(true);
                ClonedMenuRoot.transform.SetAsLastSibling();
                BlockUnderlyingUi(true);
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);

                if (gsm != null)
                {
                    if (gsm.IsStateActive("ukmp_menu")) gsm.PopState("ukmp_menu");
                    gsm.RegisterState(new GameState("ukmp_menu", ClonedMenuRoot)
                    {
                        cursorLock = LockMode.Unlock,
                        cameraInputLock = LockMode.Lock,
                        playerInputLock = LockMode.Lock,
                        priority = 20
                    });
                }
                if (om != null && !_heldDontUnpause)
                {
                    _prevDontUnpause = om.dontUnpause;
                    om.dontUnpause = true;
                    _heldDontUnpause = true;
                }
                if (_hostMenuContainer != null && _hostMenuContainer.activeSelf)
                {
                    _hostMenuContainer.SetActive(false);
                    _hostMenuWasHiddenByUs = true;
                }
                if (_chatPanelGo != null) _chatPanelGo.SetActive(false);
                if (_hudBarGo != null) _hudBarGo.SetActive(false);
                if (_voiceHudGo != null) _voiceHudGo.SetActive(false);

                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;

                _v1Preview.SetActive(false);
                SyncInputsFromUIState();
                ApplyActiveView();
                RefreshDynamicWidgets();
            }
            else
            {
                if (_rebindingVoiceKey) CancelVoiceKeyRebind();
                _v1Preview.SetActive(false);
                if (_hostMenuWasHiddenByUs && _hostMenuContainer != null)
                    _hostMenuContainer.SetActive(true);
                _hostMenuWasHiddenByUs = false;

                if (om != null && om.paused && !om.mainMenu)
                {
                    if (om.pauseMenu != null && !om.pauseMenu.activeSelf)
                        om.pauseMenu.SetActive(true);
                    if (gsm != null && !gsm.IsStateActive("pause") && om.pauseMenu != null && om.optionsMenu != null)
                    {
                        gsm.RegisterState(new GameState("pause", new GameObject[2] { om.pauseMenu, om.optionsMenu.gameObject })
                        {
                            cursorLock = LockMode.Unlock,
                            cameraInputLock = LockMode.Lock,
                            playerInputLock = LockMode.Lock
                        });
                    }
                }
                ClonedMenuRoot.SetActive(false);
                BlockUnderlyingUi(false);
                if (gsm != null && gsm.IsStateActive("ukmp_menu")) gsm.PopState("ukmp_menu");
                if (om != null && om.paused && !om.mainMenu)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
                _closedFrame = Time.frameCount;
                if (_chatPanelGo != null) _chatPanelGo.SetActive(true);
            }
        }

        public void SelectTab(int tab)
        {
            if (_pages.Count == 0) return;
            ActiveTab = Mathf.Clamp(tab, 0, _pages.Count - 1);
            for (int i = 0; i < _pages.Count; i++)
            {
                _pages[i].SetActive(i == ActiveTab);
                if (i == ActiveTab)
                {
                    ForceRebuildSettingsScroll(_pages[i]);
                }
            }
            for (int i = 0; i < _tabImages.Count; i++)
            {
                bool active = i == ActiveTab;
                if (_tabImages[i] != null)
                {
                    if (_navPressedSprite != null) _tabImages[i].sprite = active ? _navPressedSprite : _navNormalSprite;
                    else _tabImages[i].fillCenter = active;
                }
                if (_tabTexts[i] != null) _tabTexts[i].color = active ? Color.black : Color.white;
            }
        }

        private void SyncInputsFromUIState()
        {
            _suppressControlCallbacks = true;
            if (_hostRoomInput != null) _hostRoomInput.text = _ui.RoomName;
            if (_hostNickInput != null) _hostNickInput.text = _ui.Nickname;
            if (_hostPortInput != null) _hostPortInput.text = _ui.PortStr;
            if (_hostMaxDropdown != null)
            {
                int.TryParse(_ui.MaxPlayersStr, out int mp);
                _hostMaxDropdown.SetValueWithoutNotify(Mathf.Clamp(mp - 2, 0, MaxPlayerNames.Length - 1));
            }
            if (_joinNickInput != null) _joinNickInput.text = _ui.Nickname;
            if (_joinIpInput != null) _joinIpInput.text = _ui.ConnectIp;
            if (_joinPortInput != null) _joinPortInput.text = _ui.ConnectPort;
            if (_settingsNickInput != null) _settingsNickInput.text = _ui.Nickname;
            SyncAppearanceDropdownValuesOnly();
            _suppressControlCallbacks = true;
            if (_ffToggle != null) _ffToggle.SetIsOnWithoutNotify(_session.FriendlyFire);
            if (_pvpDamageDropdown != null) _pvpDamageDropdown.SetValueWithoutNotify(FindNearestPvpDamageIndex(_session.PvpDamagePercent));
            if (_whiplashTeammateToggle != null) _whiplashTeammateToggle.SetIsOnWithoutNotify(_session.WhiplashTeammate);
            if (_sharedToggle != null) _sharedToggle.SetIsOnWithoutNotify(_session.SharedPickups);
            if (_legacyProjToggle != null) _legacyProjToggle.SetIsOnWithoutNotify(Plugin.ModCfg != null && Plugin.ModCfg.LegacyProjectiles.Value);
            if (_teammateBloodToggle != null) _teammateBloodToggle.SetIsOnWithoutNotify(Plugin.ModCfg == null || Plugin.ModCfg.TeammateBlood.Value);
            if (_chatPosDropdown != null) _chatPosDropdown.SetValueWithoutNotify(Plugin.ModCfg != null ? Mathf.Clamp((int)Plugin.ModCfg.ChatPosition.Value, 0, ChatPosNames.Length - 1) : 0);
            if (_reviveDropdown != null) _reviveDropdown.SetValueWithoutNotify((int)_session.ReviveMode);
            VoiceChatManager vc = MpRuntime.Instance?.Voice;
            if (vc != null)
            {
                if (_voiceEnabledToggle != null) _voiceEnabledToggle.SetIsOnWithoutNotify(vc.VoiceEnabled);
                if (_voiceModeDropdown != null) _voiceModeDropdown.SetValueWithoutNotify((int)vc.ActivationMode);
                if (_voiceVolumeDropdown != null) _voiceVolumeDropdown.SetValueWithoutNotify(FindNearestVoiceVolumeIndex(vc.VoiceVolume));
                if (_voiceProximityToggle != null) _voiceProximityToggle.SetIsOnWithoutNotify(vc.Proximity3D);
                UpdateVoiceKeybindLabel();
            }
            ApplySessionRulesInteractable();
            _suppressControlCallbacks = false;
        }

        private void RefreshDynamicWidgets()
        {
            ApplyActiveView();
            ApplySessionRulesInteractable();
            if (_inSettingsView)
            {
                if (_ffToggle != null) _ffToggle.SetIsOnWithoutNotify(_session.FriendlyFire);
                if (_pvpDamageDropdown != null) _pvpDamageDropdown.SetValueWithoutNotify(FindNearestPvpDamageIndex(_session.PvpDamagePercent));
                if (_whiplashTeammateToggle != null) _whiplashTeammateToggle.SetIsOnWithoutNotify(_session.WhiplashTeammate);
                if (_sharedToggle != null) _sharedToggle.SetIsOnWithoutNotify(_session.SharedPickups);
                if (_legacyProjToggle != null) _legacyProjToggle.SetIsOnWithoutNotify(Plugin.ModCfg != null && Plugin.ModCfg.LegacyProjectiles.Value);
                if (_teammateBloodToggle != null) _teammateBloodToggle.SetIsOnWithoutNotify(Plugin.ModCfg == null || Plugin.ModCfg.TeammateBlood.Value);
                if (_reviveDropdown != null) _reviveDropdown.SetValueWithoutNotify((int)_session.ReviveMode);
                VoiceChatManager vc = MpRuntime.Instance?.Voice;
                if (vc != null)
                {
                    if (_voiceEnabledToggle != null) _voiceEnabledToggle.SetIsOnWithoutNotify(vc.VoiceEnabled);
                    if (_voiceModeDropdown != null) _voiceModeDropdown.SetValueWithoutNotify((int)vc.ActivationMode);
                    if (_voiceVolumeDropdown != null) _voiceVolumeDropdown.SetValueWithoutNotify(FindNearestVoiceVolumeIndex(vc.VoiceVolume));
                    if (_voiceProximityToggle != null) _voiceProximityToggle.SetIsOnWithoutNotify(vc.Proximity3D);
                    UpdateVoiceKeybindLabel();
                }
                int avVer = MpRuntime.Instance?.Avatars?.AvatarVersion ?? 0;
                if (avVer != _lastSettingsAvatarVersion) RefreshSettingsAvatarPreview();
                return;
            }
            if (!_session.IsConnected)
            {
                if (_connectStatusText != null)
                {
                    string preset = V1Skins.PresetNames[Mathf.Clamp(_ui.SkinPresetIndex, 0, V1Skins.PresetNames.Length - 1)];
                    string status = string.IsNullOrEmpty(_session.LastStatus) ? "IDLE" : _session.LastStatus.ToUpperInvariant();
                    _connectStatusText.text =
                        $"INIT <color=#DB3A34>[ ULTRAKILL MP ]</color> ...OK\n" +
                        $"LAN UDP ENGINE ...OK\n" +
                        $"SKIN PRESET ...{preset}\n" +
                        $"PLAYER ...{_ui.Nickname}\n\n" +
                        $"STATUS: {status}";
                }
                if (_connectMode == 2) RefreshLanBrowser();
            }
            else
            {
                RefreshLobbyView();
            }
        }

        private void RefreshLobbyView()
        {
            bool isHost = _session.IsHost;
            bool inMenu = SessionManager.GetSafeSceneName() == "Main Menu";
            string diff = DiffNames[Mathf.Clamp(_session.SessionDifficulty, 0, DiffNames.Length - 1)];

            if (_lobbyNameText != null) _lobbyNameText.text = (_session.RoomName ?? "FIRENET LAN").ToUpperInvariant();
            if (_lobbyAddrText != null) _lobbyAddrText.text = GetLocalConnectAddress();
            if (_lobbyMetaText != null) _lobbyMetaText.text = $"{(isHost ? "HOSTING" : "CONNECTED")}  |  {diff}  |  {SessionManager.GetSafeSceneName().ToUpperInvariant()}";
            if (_lobbyPlayersHeader != null) _lobbyPlayersHeader.text = $"-- PLAYERS ({_session.PlayerCount}/{_session.MaxPlayers}) --";
            if (_closeLeaveBtnText != null) _closeLeaveBtnText.text = isHost ? "CLOSE LOBBY" : "LEAVE LOBBY";
            if (_selectLevelBtn != null) _selectLevelBtn.interactable = isHost;
            if (_selectLevelBtnText != null)
                _selectLevelBtnText.text = isHost ? (inMenu ? "SELECT LEVEL" : "LEVEL SELECT") : "HOST PICKS LEVEL";

            RefreshLobbyPlayers(inMenu);
            RefreshLobbyChat();
        }

        private void RefreshLobbyPlayers(bool inMenu)
        {
            if (_lobbyPlayersContainer == null) return;
            var inv = CultureInfo.InvariantCulture;
            int avVer = MpRuntime.Instance?.Avatars?.AvatarVersion ?? 0;
            string sig = (inMenu ? "M|" : "G|") + (_session.IsHost ? "H|" : "C|") + "AV" + avVer + "|";
            foreach (var kv in _session.Players)
            {
                PlayerInfo p = kv.Value;
                sig += string.Format(inv, "{0}|{1}|{2}|{3}|{4}|{5:F0}|{6};",
                    p.Id, p.Name, p.SceneName, p.Hp, p.Dead ? 1 : 0, p.PingMs, ColorUtility.ToHtmlStringRGB(p.WingColor));
            }
            if (sig == _lastLobbyPlayersSig) return;
            _lastLobbyPlayersSig = sig;

            for (int i = 0; i < _lobbyPlayerRows.Count; i++)
                if (_lobbyPlayerRows[i] != null) UnityEngine.Object.Destroy(_lobbyPlayerRows[i]);
            _lobbyPlayerRows.Clear();
            _lastTpButton = null;

            foreach (var kv in _session.Players)
            {
                PlayerInfo p = kv.Value;
                GameObject card = new GameObject($"PlayerCard_{p.Id}", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                card.transform.SetParent(_lobbyPlayersContainer, false);
                card.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 78f);
                Image cardBg = card.GetComponent<Image>();
                ApplyRoundedFill(cardBg, new Color(0.06f, 0.06f, 0.07f, 0.90f), 1.6f);
                cardBg.raycastTarget = false;
                LayoutElement le = card.GetComponent<LayoutElement>();
                le.minHeight = 76f;
                le.preferredHeight = 78f;
                AddRoundedBorder(card.transform, new Color(1f, 1f, 1f, 0.30f), 1.6f);

                // Smooth rounded left wing-color accent pill
                GameObject stripe = new GameObject("WingStripe", typeof(RectTransform), typeof(Image));
                stripe.transform.SetParent(card.transform, false);
                SetRect(stripe.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(4f, 8f), new Vector2(10f, -8f));
                Image stripeImg = stripe.GetComponent<Image>();
                ApplyRoundedFill(stripeImg, p.WingColor, 3.0f);
                stripeImg.raycastTarget = false;

                // 48x48 framed rounded avatar
                GameObject avWrap = new GameObject("AvatarFrame", typeof(RectTransform));
                avWrap.transform.SetParent(card.transform, false);
                RectTransform avRt = avWrap.GetComponent<RectTransform>();
                avRt.anchorMin = new Vector2(0f, 0.5f);
                avRt.anchorMax = new Vector2(0f, 0.5f);
                avRt.pivot = new Vector2(0f, 0.5f);
                avRt.anchoredPosition = new Vector2(18f, 0f);
                avRt.sizeDelta = new Vector2(48f, 48f);

                GameObject avMaskGo = new GameObject("AvatarMask", typeof(RectTransform), typeof(Image), typeof(Mask));
                avMaskGo.transform.SetParent(avWrap.transform, false);
                SetRect(avMaskGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                Image avMaskImg = avMaskGo.GetComponent<Image>();
                ApplyRoundedFill(avMaskImg, new Color(0.08f, 0.08f, 0.10f, 1f), 2.2f);
                avMaskImg.raycastTarget = false;
                avMaskGo.GetComponent<Mask>().showMaskGraphic = true;

                Sprite avSp = MpRuntime.Instance?.Avatars?.GetAvatarSprite(p.Id);
                if (avSp != null)
                {
                    GameObject avImgGo = new GameObject("AvatarImage", typeof(RectTransform), typeof(Image));
                    avImgGo.transform.SetParent(avMaskGo.transform, false);
                    SetRect(avImgGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                    Image avImg = avImgGo.GetComponent<Image>();
                    avImg.sprite = avSp;
                    avImg.preserveAspect = false;
                    avImg.color = Color.white;
                    avImg.raycastTarget = false;
                }
                else
                {
                    string initName = string.IsNullOrEmpty(p.Name) ? "V" : p.Name.Trim();
                    string ch = initName.Length > 0 ? initName.Substring(0, 1).ToUpperInvariant() : "V";
                    TextMeshProUGUI initTxt = MakeHudText(avMaskGo.transform, ch, 22f, TextAlignmentOptions.Center);
                    initTxt.color = p.WingColor;
                    SetRect(initTxt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                }

                AddRoundedBorder(avWrap.transform, p.WingColor, 2.2f);

                string tag = p.IsHost ? $"  <color={FireNetSurface.YellowHex}>[HOST]</color>" : (p.Id == _session.LocalPlayerId ? $"  <color={FireNetSurface.LightHex}>(YOU)</color>" : "");
                float textRight = p.Id == _session.LocalPlayerId ? -14f : (_session.IsHost && !inMenu ? -146f : -84f);
                TextMeshProUGUI nameT = MakeHudText(card.transform, (p.Name ?? $"P{p.Id}") + tag, 18f, TextAlignmentOptions.MidlineLeft);
                nameT.enableWordWrapping = false;
                nameT.overflowMode = TextOverflowModes.Truncate;
                SetRect(nameT.rectTransform, new Vector2(0f, 0.50f), new Vector2(1f, 0.92f), new Vector2(78f, 0f), new Vector2(textRight, 0f));

                string statusLine = p.Dead ? $"<color={FireNetSurface.RedHex}>DEAD</color>" : $"{p.Hp} HP";
                TextMeshProUGUI subT = MakeHudText(card.transform, $"{(p.SceneName ?? "MAIN MENU").ToUpperInvariant()}   |   {statusLine}   |   {p.PingMs:F0}ms", 12.5f, TextAlignmentOptions.MidlineLeft);
                subT.color = FireNetSurface.Light;
                subT.enableWordWrapping = false;
                subT.overflowMode = TextOverflowModes.Truncate;
                SetRect(subT.rectTransform, new Vector2(0f, 0.08f), new Vector2(1f, 0.48f), new Vector2(78f, 0f), new Vector2(textRight, 0f));

                if (p.Id != _session.LocalPlayerId)
                {
                    Vector3 tpPos = p.Position;
                    string tpName = p.Name;
                    byte kickId = p.Id;
                    float rightEdge = -12f;
                    if (_session.IsHost)
                    {
                        Button kickBtn = CreateNativeHubButton(card.transform, "KICK", UkRed, () => _session.KickPlayer(kickId), out _, out TMP_Text kTxt, 1.75f);
                        if (kTxt != null) kTxt.fontSize = 13f;
                        SetRect(kickBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-76f, -17f), new Vector2(-12f, 17f));
                        rightEdge = -84f;
                    }
                    if (!inMenu)
                    {
                        Button tpBtn = CreateNativeHubButton(card.transform, "TP", Color.white, () =>
                        {
                            _ui.SetPanelOpen(false);
                            MpRuntime.Instance?.Players.TeleportLocalPlayer(tpPos + Vector3.up, $"Teleported to {tpName}");
                        }, out _, out TMP_Text tpTxt, 1.75f);
                        if (tpTxt != null) tpTxt.fontSize = 13f;
                        SetRect(tpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(rightEdge - 50f, -17f), new Vector2(rightEdge, 17f));
                        _lastTpButton = tpBtn;
                    }
                }
                _lobbyPlayerRows.Add(card);
            }

            if (_lobbyPlayersContainer is RectTransform pRt)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(pRt);
            }
        }

        private void RefreshLobbyChat()
        {
            if (_lobbyChatText == null || _lastLobbyChatVersion == _ui.ChatVersion) return;
            _lastLobbyChatVersion = _ui.ChatVersion;
            _lobbyChatText.text = _ui.BuildLobbyChatText();
            if (_lobbyChatScroll != null)
            {
                Canvas.ForceUpdateCanvases();
                if (_lobbyChatScroll.content != null) LayoutRebuilder.ForceRebuildLayoutImmediate(_lobbyChatScroll.content);
                Canvas.ForceUpdateCanvases();
                _lobbyChatScroll.verticalNormalizedPosition = 0f;
            }
        }

        private void RefreshLanBrowser()
        {
            if (_lanListContainer == null) return;
            var list = _session.Discovery.DiscoveredServers;
            var inv = CultureInfo.InvariantCulture;
            string sig = _lanSearchFilter + "|";
            for (int i = 0; i < list.Count; i++)
                sig += string.Format(inv, "{0}|{1}|{2}|{3}|{4:F0};", list[i].AddressKey, list[i].HostName, list[i].SceneName, list[i].PlayerCount, list[i].PingMs);
            if (sig == _lastLanSignature) return;
            _lastLanSignature = sig;

            for (int i = 0; i < _lanRows.Count; i++)
                if (_lanRows[i] != null) UnityEngine.Object.Destroy(_lanRows[i]);
            _lanRows.Clear();

            string filter = _lanSearchFilter;
            int shown = 0;
            for (int i = 0; i < list.Count; i++)
            {
                LanServerEntry e = list[i];
                string hostName = e.HostName ?? "FIRENET LAN";
                if (!string.IsNullOrEmpty(filter) && hostName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                shown++;
                string ip = e.EndPoint.Address.ToString();
                int port = e.GamePort;
                string countCol = e.PlayerCount <= 2 ? FireNetSurface.GreenHex : (e.PlayerCount <= 4 ? FireNetSurface.YellowHex : (e.PlayerCount <= 6 ? FireNetSurface.OrangeHex : FireNetSurface.RedHex));
                string rightInfo = $"<color={FireNetSurface.LightHex}>{(e.SceneName ?? "Menu").ToUpperInvariant()}</color>  <color={countCol}>{e.PlayerCount}/{e.MaxPlayers}</color>  <color={FireNetSurface.LightHex}>{e.PingMs:F0}ms</color>";

                Button b = CreateNativeHubButton(_lanListContainer, hostName, Color.white, () =>
                {
                    _session.StartClient(ip, port, _ui.Nickname, _ui.WingColor);
                }, out _, out TMP_Text leftT, 1.65f);
                GameObject btnGo = b.gameObject;
                btnGo.name = "LanEntry_" + i;
                btnGo.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 40f);
                LayoutElement le = btnGo.AddComponent<LayoutElement>();
                le.minHeight = 38f;
                le.preferredHeight = 40f;

                if (leftT != null)
                {
                    leftT.fontSize = 14.5f;
                    leftT.alignment = TextAlignmentOptions.MidlineLeft;
                    leftT.enableWordWrapping = false;
                    leftT.overflowMode = TextOverflowModes.Truncate;
                    SetRect(leftT.rectTransform, new Vector2(0f, 0f), new Vector2(0.55f, 1f), new Vector2(12f, 0f), Vector2.zero);
                }

                TextMeshProUGUI rightT = MakeHudText(btnGo.transform, rightInfo, 13.5f, TextAlignmentOptions.MidlineRight);
                rightT.enableWordWrapping = false;
                SetRect(rightT.rectTransform, new Vector2(0.52f, 0f), new Vector2(1f, 1f), Vector2.zero, new Vector2(-12f, 0f));

                _lanRows.Add(btnGo);
            }

            if (shown == 0)
            {
                GameObject emptyGo = new GameObject("LanEmpty", typeof(RectTransform), typeof(LayoutElement));
                emptyGo.transform.SetParent(_lanListContainer, false);
                emptyGo.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 44f);
                emptyGo.GetComponent<LayoutElement>().minHeight = 40f;
                emptyGo.GetComponent<LayoutElement>().preferredHeight = 44f;
                TextMeshProUGUI emptyT = MakeHudText(emptyGo.transform, string.IsNullOrEmpty(filter) ? "NO LAN LOBBIES FOUND - SCANNING..." : "NO MATCHING LOBBIES", 14f, TextAlignmentOptions.Center);
                emptyT.color = FireNetSurface.Light;
                SetRect(emptyT.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                _lanRows.Add(emptyGo);
            }

            if (_lanListContainer is RectTransform lRt)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(lRt);
            }
        }

        public void SetChatOpen(bool open)
        {
            GameStateManager gsm = GameStateManager.Instance;
            if (_chatInput == null)
            {
                if (!open && gsm != null && gsm.IsStateActive("ukmp_chat")) gsm.PopState("ukmp_chat");
                return;
            }
            if (open)
            {
                if (_ukFont != null) ApplyFontToHud();
                if (_chatPanelGo != null) _chatPanelGo.SetActive(true);
                _chatInput.gameObject.SetActive(true);
                if (_chatInput.textComponent != null) _chatInput.textComponent.color = FireNetSurface.White;
                _chatFlashUntil = -1f;
                if (gsm != null)
                {
                    if (gsm.IsStateActive("ukmp_chat")) gsm.PopState("ukmp_chat");
                    gsm.RegisterState(new GameState("ukmp_chat", _chatInput.gameObject)
                    {
                        cursorLock = LockMode.Unlock,
                        cameraInputLock = LockMode.Lock,
                        playerInputLock = LockMode.Lock,
                        priority = 25
                    });
                }
                _chatInput.text = "";
                ApplyChatPosition();
            }
            else
            {
                _chatInput.DeactivateInputField();
                if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == _chatInput.gameObject)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                }
                _chatInput.gameObject.SetActive(false);
                if (gsm != null && gsm.IsStateActive("ukmp_chat")) gsm.PopState("ukmp_chat");
                ApplyChatPosition();
            }
        }

        public void NotifyChatMessageReceived()
        {
            _chatLastMsgTime = Time.realtimeSinceStartup;
        }

        public string GetChatInputText()
        {
            return _chatInput != null ? (_chatInput.text ?? "") : "";
        }

        public void SetChatInputTextAndFlash(string text, Color flashColor)
        {
            if (_chatInput == null) return;
            _chatInput.text = text ?? "";
            _chatInput.caretPosition = _chatInput.text.Length;
            _chatInput.MoveTextEnd(false);
            _chatFlashColor = flashColor;
            _chatFlashUntil = Time.realtimeSinceStartup + 0.4f;
            if (_chatInput.textComponent != null) _chatInput.textComponent.color = flashColor;
        }

        public void FocusChatInputNow()
        {
            if (_chatInput == null || !_chatInput.gameObject.activeInHierarchy) return;
            _chatInput.text = "";
            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(_chatInput.gameObject);
            }
            _chatInput.Select();
            _chatInput.ActivateInputField();
            _chatInput.MoveTextEnd(false);
        }

        public void EnsureChatInputFocused()
        {
            if (_chatInput == null || !_chatInput.gameObject.activeInHierarchy) return;
            if (!_chatInput.isFocused)
            {
                if (EventSystem.current != null)
                {
                    EventSystem.current.SetSelectedGameObject(_chatInput.gameObject);
                }
                _chatInput.Select();
                _chatInput.ActivateInputField();
            }
        }

        public string ChatFeedCurrentText => _chatFeedText != null ? (_chatFeedText.text ?? "") : "";
        public bool IsChatHudVisible => _chatPanelGo != null && _chatPanelGo.activeInHierarchy && (_ui.IsChatOpen || (_chatHasText && Time.realtimeSinceStartup - _chatLastMsgTime < 8f));
        public bool IsChatHudUsingNativeFont => _ukFont != null && _chatFeedText != null && _chatFeedText.font == _ukFont && _chatInput != null && _chatInput.fontAsset == _ukFont;
        public void SimulateChatInputSubmit(string text)
        {
            if (_chatInput == null) return;
            _chatInput.text = text ?? "";
            _chatInput.onSubmit?.Invoke(_chatInput.text);
        }

        public string GetAndClearChatInput()
        {
            if (_chatInput == null) return "";
            string s = _chatInput.text;
            _chatInput.text = "";
            return s;
        }

        public void UpdateChatFeed(string text)
        {
            string val = text ?? "";
            _chatHasText = !string.IsNullOrEmpty(val);
            if (_chatFeedText != null) _chatFeedText.text = val;
            ApplyChatPosition();
            if (_chatPanelGo != null)
            {
                // When authentic FireNet Chat is built, hide the legacy HUD chat panel so only FireNet Chat renders!
                bool useLegacy = !FireNetUI.Built;
                bool menuOpen = ClonedMenuRoot != null && ClonedMenuRoot.activeInHierarchy;
                bool show = useLegacy && !menuOpen && (_ui.IsChatOpen || _chatHasText);
                if (show != _chatPanelGo.activeSelf) _chatPanelGo.SetActive(show);
            }
            SyncHudCanvasEnabled();
        }

        public void SetMiniHud(bool visible, string text)
        {
            if (_hudBarGo == null) return;
            bool show = visible && (ClonedMenuRoot == null || !ClonedMenuRoot.activeInHierarchy);
            if (_hudBarGo.activeSelf != show) _hudBarGo.SetActive(show);
            if (show && _hudBarText != null) _hudBarText.text = text;
            SyncHudCanvasEnabled();
        }

        public void SetVoiceBadges(List<VoiceSpeakerInfo> badges)
        {
            if (_voiceHudGo == null) return;
            bool menuOpen = ClonedMenuRoot != null && ClonedMenuRoot.activeInHierarchy;
            int count = (!menuOpen && badges != null) ? badges.Count : 0;
            bool show = count > 0;
            if (_voiceHudGo.activeSelf != show) _voiceHudGo.SetActive(show);
            SyncHudCanvasEnabled();
            if (!show) return;

            EnsureRoundedSprites();
            EnsureMicSprites();

            while (_voiceBadges.Count < count)
            {
                _voiceBadges.Add(CreateVoiceBadgeWidget(_voiceHudGo.transform));
            }

            for (int i = 0; i < _voiceBadges.Count; i++)
            {
                VoiceBadgeWidget w = _voiceBadges[i];
                if (w?.Root == null) continue;
                bool active = i < count;
                if (w.Root.activeSelf != active) w.Root.SetActive(active);
                if (!active) continue;

                VoiceSpeakerInfo info = badges[i];
                if (info.IsMuted)
                {
                    w.Icon.sprite = _micMutedSprite;
                    w.Icon.color = new Color(1f, 1f, 1f, 0.38f);
                    w.Label.color = new Color(1f, 1f, 1f, 0.38f);
                    w.Label.text = "MIC OFF";
                }
                else
                {
                    float alpha = 0.78f + 0.22f * Mathf.Clamp01(info.Level);
                    w.Icon.sprite = _micActiveSprite;
                    w.Icon.color = info.IsLocal
                        ? new Color(1f, 1f, 1f, alpha)
                        : new Color(info.AccentColor.r / 255f, info.AccentColor.g / 255f, info.AccentColor.b / 255f, alpha);
                    w.Label.color = new Color(1f, 1f, 1f, alpha);
                    w.Label.text = info.IsLocal ? "MIC" : info.Name;
                }
            }
        }

        private VoiceBadgeWidget CreateVoiceBadgeWidget(Transform parent)
        {
            GameObject root = new GameObject("VoiceBadge", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
            root.transform.SetParent(parent, false);

            HorizontalLayoutGroup hlg = root.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(2, 2, 1, 1);
            hlg.spacing = 6f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            ContentSizeFitter csf = root.GetComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Minimalist 14px monochrome microphone icon (no box, no border, no level bar)
            GameObject iconGo = new GameObject("MicIcon", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            iconGo.transform.SetParent(root.transform, false);
            RectTransform iconRt = iconGo.GetComponent<RectTransform>();
            iconRt.sizeDelta = new Vector2(14f, 14f);
            LayoutElement iconLe = iconGo.GetComponent<LayoutElement>();
            iconLe.minWidth = 14f;
            iconLe.preferredWidth = 14f;
            iconLe.minHeight = 14f;
            iconLe.preferredHeight = 14f;
            Image iconImg = iconGo.GetComponent<Image>();
            iconImg.preserveAspect = true;
            iconImg.raycastTarget = false;

            // Clean monochrome VCR label
            TextMeshProUGUI lbl = MakeHudText(root.transform, "", 13f, TextAlignmentOptions.MidlineLeft);
            lbl.enableWordWrapping = false;
            lbl.overflowMode = TextOverflowModes.Overflow;
            ContentSizeFitter lblCsf = lbl.gameObject.AddComponent<ContentSizeFitter>();
            lblCsf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            lblCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            return new VoiceBadgeWidget
            {
                Root = root,
                Icon = iconImg,
                Label = lbl
            };
        }

        private static void EnsureMicSprites()
        {
            if (_micActiveSprite == null) _micActiveSprite = CreateMicIconSprite(32, false);
            if (_micMutedSprite == null) _micMutedSprite = CreateMicIconSprite(32, true);
        }

        private static Sprite CreateMicIconSprite(int size, bool muted)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            Color32[] px = new Color32[size * size];
            float cx = size * 0.5f;

            for (int y = 0; y < size; y++)
            {
                float fy = (y + 0.5f) / size; // 0 bottom -> 1 top
                for (int x = 0; x < size; x++)
                {
                    float fx = (x + 0.5f) / size;
                    float dx = fx - 0.5f;

                    // Capsule head: centered at x=0.5, y in [0.46..0.82], radius 0.14
                    float capY = Mathf.Clamp(fy, 0.56f, 0.72f);
                    float capDist = Mathf.Sqrt(dx * dx + (fy - capY) * (fy - capY));
                    bool inCapsule = capDist <= 0.135f;

                    // U-cradle arc around bottom of capsule: center (0.5, 0.54), radius 0.24, y <= 0.56
                    float arcDist = Mathf.Sqrt(dx * dx + (fy - 0.54f) * (fy - 0.54f));
                    bool inArc = fy <= 0.56f && fy >= 0.28f && Mathf.Abs(arcDist - 0.23f) <= 0.042f;

                    // Stem + base stand
                    bool inStem = Mathf.Abs(dx) <= 0.042f && fy >= 0.14f && fy <= 0.31f;
                    bool inBase = Mathf.Abs(dx) <= 0.18f && fy >= 0.11f && fy <= 0.17f;

                    bool draw = inCapsule || inArc || inStem || inBase;

                    // Slash line for muted mic
                    if (muted)
                    {
                        float diag = Mathf.Abs((fx - 0.16f) - (1f - fy - 0.16f));
                        if (diag <= 0.055f && fx >= 0.14f && fx <= 0.86f && fy >= 0.14f && fy <= 0.86f)
                            draw = true;
                    }

                    px[y * size + x] = new Color32(255, 255, 255, (byte)(draw ? 255 : 0));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            Sprite sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            sp.hideFlags = HideFlags.HideAndDontSave;
            return sp;
        }

        public void SetScoreboard(bool visible, string text)
        {
            if (_scoreboardGo == null) return;
            if (_scoreboardGo.activeSelf != visible) _scoreboardGo.SetActive(visible);
            if (visible && _scoreboardText != null) _scoreboardText.text = text;
            SyncHudCanvasEnabled();
        }

        public string GetLocalConnectAddressPublic() => GetLocalConnectAddress();

        private string GetLocalConnectAddress()
        {
            if (string.IsNullOrEmpty(_cachedLocalIp))
            {
                try
                {
                    using (Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0))
                    {
                        s.Connect("8.8.8.8", 65530);
                        IPEndPoint ep = s.LocalEndPoint as IPEndPoint;
                        _cachedLocalIp = ep?.Address?.ToString() ?? "127.0.0.1";
                    }
                }
                catch { _cachedLocalIp = "127.0.0.1"; }
            }
            int port = _session.Transport.LocalPort;
            if (port <= 0)
            {
                if (!int.TryParse(_ui.PortStr, out port) || port <= 0) port = NetConstants.DefaultGamePort;
            }
            return $"{_cachedLocalIp}:{port}";
        }

        private TextMeshProUGUI MakeHudText(Transform parent, string text, float size, TextAlignmentOptions align)
        {
            GameObject go = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI t = go.GetComponent<TextMeshProUGUI>();
            if (_ukFont != null) t.font = _ukFont;
            t.text = text; t.fontSize = size; t.color = Color.white; t.alignment = align; t.raycastTarget = false;
            return t;
        }

        private void ApplyFontToHud()
        {
            if (HudCanvasGo == null || _ukFont == null) return;
            TMP_Text[] all = HudCanvasGo.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < all.Length; i++)
                if (all[i] != null && all[i].font != _ukFont) all[i].font = _ukFont;
            if (_chatInput != null && _chatInput.fontAsset != _ukFont) _chatInput.fontAsset = _ukFont;
        }

        private static void EnsureRoundedSprites()
        {
            if (_roundedFillSprite == null) _roundedFillSprite = CreateRoundedSprite(64, 14f, 0f, false);
            if (_roundedOutlineSprite == null) _roundedOutlineSprite = CreateRoundedSprite(64, 14f, 2.5f, true);
        }

        private static Sprite CreateRoundedSprite(int size, float radius, float strokeWidth, bool outlineOnly)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            Color32[] pixels = new Color32[size * size];
            float half = size * 0.5f;
            float b = half - radius - 1f;
            for (int y = 0; y < size; y++)
            {
                float py = (y + 0.5f) - half;
                float ay = Mathf.Abs(py) - b;
                for (int x = 0; x < size; x++)
                {
                    float px = (x + 0.5f) - half;
                    float ax = Mathf.Abs(px) - b;
                    float dx = Mathf.Max(ax, 0f);
                    float dy = Mathf.Max(ay, 0f);
                    float d = Mathf.Sqrt(dx * dx + dy * dy) + Mathf.Min(Mathf.Max(ax, ay), 0f) - radius;
                    float alpha;
                    if (outlineOnly)
                    {
                        float outer = Mathf.Clamp01(0.5f - d);
                        float inner = Mathf.Clamp01(d + strokeWidth + 0.5f);
                        alpha = outer * inner;
                    }
                    else
                    {
                        alpha = Mathf.Clamp01(0.5f - d);
                    }
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(16f, 16f, 16f, 16f));
            sp.hideFlags = HideFlags.HideAndDontSave;
            return sp;
        }

        private static void ApplyRoundedFill(Image img, Color color, float ppuMult = 1.35f)
        {
            if (img == null) return;
            EnsureRoundedSprites();
            img.sprite = _roundedFillSprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = ppuMult;
            img.color = color;
        }

        private static Image AddRoundedBorder(Transform parent, Color color, float ppuMult = 1.35f)
        {
            EnsureRoundedSprites();
            GameObject go = new GameObject("RoundedBorder", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Image img = go.GetComponent<Image>();
            img.sprite = _roundedOutlineSprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = ppuMult;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        private static void AddBorderFrame(Transform parent, Color color, float thickness)
        {
            MakeBorderBar(parent, "BorderTop", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -thickness), Vector2.zero, color);
            MakeBorderBar(parent, "BorderBottom", new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, thickness), color);
            MakeBorderBar(parent, "BorderLeft", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(thickness, 0f), color);
            MakeBorderBar(parent, "BorderRight", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-thickness, 0f), Vector2.zero, color);
        }

        private static void MakeBorderBar(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
            Image img = go.GetComponent<Image>();
            img.color = color; img.raycastTarget = false;
        }

        private static void StripSettingsLogicRecursively(GameObject root)
        {
            MonoBehaviour[] all = root.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < all.Length; i++)
            {
                MonoBehaviour mb = all[i];
                if (mb == null) continue;
                string tn = mb.GetType().Name;
                string ns = mb.GetType().Namespace ?? "";
                if (ns.StartsWith("SettingsMenu") || tn == "SettingsMenu" || tn == "SettingsPageBuilder" ||
                    tn == "SettingsRestoreDefaultButton" || tn == "DropdownCombinationRestoreDefaultButton" ||
                    tn == "GamepadObjectSelector" || tn == "BackSelectOverride" || tn == "BackSelectEvent" ||
                    tn == "MenuNavigationBuilder")
                {
                    UnityEngine.Object.DestroyImmediate(mb);
                }
            }
        }

        private static void CleanClonedButton(GameObject clone, bool keepButtonTextColorSetter)
        {
            Transform proxy = clone.transform.Find("CrossFadeColorProxy");
            Image baseImg = clone.GetComponent<Image>();
            Button btn = clone.GetComponent<Button>();
            if (proxy != null)
            {
                UnityEngine.Object.DestroyImmediate(proxy.gameObject);
                if (btn != null && baseImg != null) btn.targetGraphic = baseImg;
            }
            MonoBehaviour[] mbs = clone.GetComponents<MonoBehaviour>();
            for (int i = 0; i < mbs.Length; i++)
            {
                MonoBehaviour mb = mbs[i];
                if (mb == null) continue;
                string tn = mb.GetType().Name;
                if (tn == "ButtonTextColorSetter") { if (!keepButtonTextColorSetter) UnityEngine.Object.DestroyImmediate(mb); continue; }
                if (tn == "ShopButton" || tn == "MenuActSelect" || tn == "ChapterSelectButton" ||
                    tn == "DifficultySelectButton" || tn == "CustomContentButton" || tn == "PlayerPrefButton" ||
                    tn == "WebButton" || tn == "EventTrigger" || tn == "SettingsActionButton" ||
                    tn == "GamepadObjectSelector" || tn == "BackSelectOverride" || tn == "BackSelectEvent")
                {
                    UnityEngine.Object.DestroyImmediate(mb);
                }
            }
        }

        private static Button FindButtonAcrossCanvases(params string[] labels)
        {
            Canvas[] canvases = UnityEngine.Object.FindObjectsOfType<Canvas>(true);
            for (int i = 0; i < canvases.Length; i++)
            {
                Canvas c = canvases[i];
                if (c == null || c.name.StartsWith("UKMP_")) continue;
                Button b = FindButtonUnder(c.transform, labels);
                if (b != null) return b;
            }
            return null;
        }

        private static Button FindButtonUnder(Transform root, params string[] labels)
        {
            Button[] buttons = root.GetComponentsInChildren<Button>(true);
            for (int l = 0; l < labels.Length; l++)
            {
                string want = labels[l];
                for (int i = 0; i < buttons.Length; i++)
                {
                    Button b = buttons[i];
                    if (b == null || b.gameObject.name.StartsWith("UKMP_")) continue;
                    if (string.Equals(GetButtonLabel(b), want, StringComparison.OrdinalIgnoreCase)) return b;
                }
            }
            return null;
        }

        private static string GetButtonLabel(Button b)
        {
            TMP_Text t = b.GetComponentInChildren<TMP_Text>(true);
            if (t != null && !string.IsNullOrEmpty(t.text)) return t.text.Trim();
            Text leg = b.GetComponentInChildren<Text>(true);
            if (leg != null && !string.IsNullOrEmpty(leg.text)) return leg.text.Trim();
            return "";
        }

        private static void SetButtonText(GameObject go, string text)
        {
            TMP_Text t = go.GetComponentInChildren<TMP_Text>(true);
            if (t != null) { t.text = text; return; }
            Text leg = go.GetComponentInChildren<Text>(true);
            if (leg != null) leg.text = text;
        }

        private static string GetRelativePath(Transform root, Transform target)
        {
            if (root == null || target == null) return "";
            List<string> parts = new List<string>();
            Transform cur = target;
            while (cur != null && cur != root) { parts.Add(cur.name); cur = cur.parent; }
            if (cur != root) return "";
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }

        private void BlockUnderlyingUi(bool block)
        {
            // Always restore previously recorded groups first to prevent double-recording
            for (int i = 0; i < _blockedSiblingGroups.Count; i++)
            {
                var entry = _blockedSiblingGroups[i];
                if (entry.Group != null)
                {
                    entry.Group.interactable = entry.PrevInteractable;
                    entry.Group.blocksRaycasts = entry.PrevBlocksRaycasts;
                }
            }
            _blockedSiblingGroups.Clear();
            if (!block || ClonedMenuRoot == null) return;

            var seen = new HashSet<CanvasGroup>();
            Transform mpParent = ClonedMenuRoot.transform.parent;
            if (mpParent != null)
            {
                for (int i = 0; i < mpParent.childCount; i++)
                {
                    Transform ch = mpParent.GetChild(i);
                    if (ch == null || ch == ClonedMenuRoot.transform) continue;
                    if (HudCanvasGo != null && ch == HudCanvasGo.transform) continue;
                    if (!ch.gameObject.activeInHierarchy) continue;
                    CanvasGroup cg = ch.GetComponent<CanvasGroup>();
                    if (cg == null) cg = ch.gameObject.AddComponent<CanvasGroup>();
                    if (seen.Add(cg))
                    {
                        _blockedSiblingGroups.Add((cg, cg.interactable, cg.blocksRaycasts));
                        cg.interactable = false;
                        cg.blocksRaycasts = false;
                    }
                }
            }

            Canvas ownCanvas = ClonedMenuRoot.GetComponentInParent<Canvas>(true);
            Canvas hudCanvas = HudCanvasGo != null ? HudCanvasGo.GetComponent<Canvas>() : null;
            Canvas[] allCanvases = UnityEngine.Object.FindObjectsOfType<Canvas>(false);
            for (int i = 0; i < allCanvases.Length; i++)
            {
                Canvas c = allCanvases[i];
                if (c == null || !c.isRootCanvas) continue;
                if (c == ownCanvas || c == hudCanvas) continue;
                if (c.name.StartsWith("UKMP_", StringComparison.Ordinal)) continue;
                if (c.GetComponentInChildren<Selectable>(false) == null) continue;
                CanvasGroup cg = c.GetComponent<CanvasGroup>();
                if (cg == null) cg = c.gameObject.AddComponent<CanvasGroup>();
                if (seen.Add(cg))
                {
                    _blockedSiblingGroups.Add((cg, cg.interactable, cg.blocksRaycasts));
                    cg.interactable = false;
                    cg.blocksRaycasts = false;
                }
            }
        }

        private static void SetRect(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
        }
    }

    [HarmonyPatch(typeof(MenuEsc), "Update")]
    internal static class Patch_MenuEsc_Update_UkmpBlock
    {
        private static bool Prefix()
        {
            var ui = MpRuntime.Instance?.UI;
            if ((ui != null && (ui.IsPanelOpen || ui.IsChatBlockingEsc)) || FireNetUI.IsBlockingEsc) return false;
            return true;
        }
    }

    [HarmonyPatch(typeof(OptionsManager), "Update")]
    internal static class Patch_OptionsManager_Update_UkmpBlock
    {
        private static bool Prefix()
        {
            var ui = MpRuntime.Instance?.UI;
            if ((ui != null && (ui.IsPanelOpen || ui.IsChatBlockingEsc)) || FireNetUI.IsBlockingEsc) return false;
            return true;
        }
    }
}
