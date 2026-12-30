using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using SettingsMenu.Components;
using SettingsMenu.Models;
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

        private void BuildLobbyHub(Transform mpRoot)
        {
            _hubRoot = new GameObject("UKMP_LobbyHub", typeof(RectTransform));
            _hubRoot.transform.SetParent(mpRoot, false);
            SetRect(_hubRoot.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            BuildConnectView(_hubRoot.transform);
            BuildLobbyView(_hubRoot.transform);
        }

        private void BuildConnectView(Transform parent)
        {
            _connectView = new GameObject("ConnectView", typeof(RectTransform));
            _connectView.transform.SetParent(parent, false);
            SetRect(_connectView.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            TextMeshProUGUI title = MakeHudText(_connectView.transform, "--MULTIPLAYER--", 42f, TextAlignmentOptions.MidlineLeft);
            SetRect(title.rectTransform, new Vector2(0.04f, 0.87f), new Vector2(0.60f, 0.97f), Vector2.zero, Vector2.zero);

            // LEFT COLUMN: -- CONNECT -- + mode buttons + BACK / SETTINGS
            AddHubSectionHeader(_connectView.transform, "-- CONNECT --", 0.04f, 0.30f, 0.78f);
            string[] modes = { "HOST", "JOIN BY IP", "LAN LOBBIES" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                float yTop = 0.74f - i * 0.105f;
                Button btn = CreateNativeHubButton(_connectView.transform, modes[i], Color.white, () =>
                {
                    _connectMode = idx;
                    _lastLanSignature = "";
                    ApplyConnectMode();
                }, out Image img, out TMP_Text txt);
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(0.04f, yTop - 0.085f), new Vector2(0.30f, yTop), Vector2.zero, Vector2.zero);
                if (txt != null) txt.alignment = TextAlignmentOptions.MidlineLeft;
                _connectTabBtns[i] = btn;
                _connectTabImgs[i] = img;
                _connectTabTexts[i] = txt;
            }

            Button cBack = CreateNativeHubButton(_connectView.transform, "BACK", Color.white, () => _ui.SetPanelOpen(false), out _, out _);
            SetRect(cBack.GetComponent<RectTransform>(), new Vector2(0.04f, 0.06f), new Vector2(0.16f, 0.145f), Vector2.zero, Vector2.zero);

            Button cSettings = CreateNativeHubButton(_connectView.transform, "SETTINGS", UkRed, () => OpenSettingsSubPanel(0), out _, out _);
            SetRect(cSettings.GetComponent<RectTransform>(), new Vector2(0.17f, 0.06f), new Vector2(0.30f, 0.145f), Vector2.zero, Vector2.zero);

            // CENTER COLUMN: Branding & terminal status readout
            TextMeshProUGUI brand = MakeHudText(_connectView.transform, "ULTRAKILL\nCO-OP", 48f, TextAlignmentOptions.Center);
            brand.color = UkRed;
            SetRect(brand.rectTransform, new Vector2(0.32f, 0.56f), new Vector2(0.61f, 0.80f), Vector2.zero, Vector2.zero);

            _connectStatusText = MakeHudText(_connectView.transform, "", 15f, TextAlignmentOptions.TopLeft);
            _connectStatusText.enableWordWrapping = true;
            SetRect(_connectStatusText.rectTransform, new Vector2(0.33f, 0.22f), new Vector2(0.61f, 0.54f), Vector2.zero, Vector2.zero);

            // RIGHT COLUMN: Spacious rounded Hub form card switching cleanly by mode
            Transform rightCard = MakeCardPanel(_connectView.transform, "ConnectRightCard", 0.63f, 0.06f, 0.96f, 0.84f);

            _connectHostPanel = MakeVerticalStack(rightCard, "HostPanel", 10f);
            AddHubCardHeader(_connectHostPanel.transform, "HOST LOBBY", "Custom UDP LAN engine");
            _hostRoomInput = AddHubInputRow(_connectHostPanel.transform, "ROOM", _ui.RoomName, v => _ui.RoomName = v);
            _hostNickInput = AddHubInputRow(_connectHostPanel.transform, "NICK", _ui.Nickname, v =>
            {
                if (_suppressControlCallbacks) return;
                _ui.SetNickname(v, broadcastNow: false);
                if (_joinNickInput != null && _joinNickInput.text != v) _joinNickInput.SetTextWithoutNotify(v);
            });
            _hostPortInput = AddHubInputRow(_connectHostPanel.transform, "PORT", _ui.PortStr, v => _ui.PortStr = v);
            _hostMaxDropdown = AddHubDropdownRow(_connectHostPanel.transform, "MAX", MaxPlayerNames, 6, idx =>
            {
                if (!_suppressControlCallbacks && idx >= 0 && idx < MaxPlayerNames.Length)
                    _ui.MaxPlayersStr = MaxPlayerNames[idx];
            });
            AddHubActionButton(_connectHostPanel.transform, "CREATE LOBBY", UkRed, () =>
            {
                _ui.StartHostFromUI();
                RefreshDynamicWidgets();
                ApplyActiveView();
            });

            _connectJoinPanel = MakeVerticalStack(rightCard, "JoinPanel", 10f);
            AddHubCardHeader(_connectJoinPanel.transform, "JOIN BY IP", "Direct UDP connect");
            _joinNickInput = AddHubInputRow(_connectJoinPanel.transform, "NICK", _ui.Nickname, v =>
            {
                if (_suppressControlCallbacks) return;
                _ui.SetNickname(v, broadcastNow: false);
                if (_hostNickInput != null && _hostNickInput.text != v) _hostNickInput.SetTextWithoutNotify(v);
            });
            _joinIpInput = AddHubInputRow(_connectJoinPanel.transform, "IP", _ui.ConnectIp, v => _ui.ConnectIp = v);
            _joinPortInput = AddHubInputRow(_connectJoinPanel.transform, "PORT", _ui.ConnectPort, v => _ui.ConnectPort = v);
            AddHubActionButton(_connectJoinPanel.transform, "CONNECT", UkRed, () =>
            {
                _ui.ConnectFromUI();
                RefreshDynamicWidgets();
            });

            _connectLanPanel = MakeVerticalStack(rightCard, "LanPanel", 8f);
            AddHubCardHeader(_connectLanPanel.transform, "LAN LOBBIES", "Auto-discovery on local network");

            GameObject lanTools = new GameObject("LanTools", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            lanTools.transform.SetParent(_connectLanPanel.transform, false);
            lanTools.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 38f);
            LayoutElement ltLe = lanTools.GetComponent<LayoutElement>();
            ltLe.minHeight = 36f;
            ltLe.preferredHeight = 38f;
            ltLe.flexibleHeight = 0f;
            HorizontalLayoutGroup ltHlg = lanTools.GetComponent<HorizontalLayoutGroup>();
            ltHlg.spacing = 8f;
            ltHlg.childAlignment = TextAnchor.MiddleCenter;
            ltHlg.childControlWidth = true;
            ltHlg.childControlHeight = true;
            ltHlg.childForceExpandWidth = false;
            ltHlg.childForceExpandHeight = true;

            _lanSearchInput = CreateCompactRoundedInput(lanTools.transform, "SEARCH...", "", v =>
            {
                _lanSearchFilter = (v ?? "").Trim();
                _lastLanSignature = "";
                RefreshLanBrowser();
            });
            LayoutElement lsLe = _lanSearchInput.gameObject.AddComponent<LayoutElement>();
            lsLe.flexibleWidth = 1f;
            lsLe.minHeight = 36f;
            lsLe.preferredHeight = 38f;
            lsLe.flexibleHeight = 0f;

            Button lanRefreshBtn = CreateNativeHubButton(lanTools.transform, "REFRESH", Color.white, () =>
            {
                _session.Discovery.ForceQueryNow();
                _lastLanSignature = "";
                RefreshLanBrowser();
            }, out _, out TMP_Text lrTxt, 1.75f);
            if (lrTxt != null) lrTxt.fontSize = 14f;
            LayoutElement lrLe = lanRefreshBtn.gameObject.AddComponent<LayoutElement>();
            lrLe.minWidth = 98f;
            lrLe.preferredWidth = 104f;
            lrLe.minHeight = 36f;
            lrLe.preferredHeight = 38f;
            lrLe.flexibleWidth = 0f;
            lrLe.flexibleHeight = 0f;

            GameObject lanScrollWrap = new GameObject("LanScrollWrap", typeof(RectTransform), typeof(LayoutElement));
            lanScrollWrap.transform.SetParent(_connectLanPanel.transform, false);
            LayoutElement lwLe = lanScrollWrap.GetComponent<LayoutElement>();
            lwLe.minHeight = 160f;
            lwLe.flexibleHeight = 1f;
            _lanListContainer = MakeScrollableVerticalList(lanScrollWrap.transform, "LanScroll", out _lanScroll, controlChildHeight: false, spacing: 8f);

            ApplyConnectMode();
        }

        private void ApplyConnectMode()
        {
            if (_connectHostPanel != null) _connectHostPanel.SetActive(_connectMode == 0);
            if (_connectJoinPanel != null) _connectJoinPanel.SetActive(_connectMode == 1);
            if (_connectLanPanel != null) _connectLanPanel.SetActive(_connectMode == 2);
            for (int i = 0; i < 3; i++)
            {
                bool active = i == _connectMode;
                if (_connectTabBtns[i] != null)
                {
                    UkHubButtonHoverAnim anim = _connectTabBtns[i].GetComponent<UkHubButtonHoverAnim>();
                    if (anim != null)
                    {
                        anim.IsActiveTab = active;
                        anim.ApplyInstant();
                    }
                }
            }
            if (_connectMode == 2)
            {
                _session.EnsureLanScanning(true);
                _session.Discovery.ForceQueryNow();
                RefreshLanBrowser();
            }
        }

        private void BuildLobbyView(Transform parent)
        {
            _lobbyView = new GameObject("LobbyView", typeof(RectTransform));
            _lobbyView.transform.SetParent(parent, false);
            SetRect(_lobbyView.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            TextMeshProUGUI title = MakeHudText(_lobbyView.transform, "--MULTIPLAYER LOBBY--", 38f, TextAlignmentOptions.MidlineLeft);
            SetRect(title.rectTransform, new Vector2(0.04f, 0.88f), new Vector2(0.65f, 0.97f), Vector2.zero, Vector2.zero);

            // LEFT COLUMN: Lobby info + CONTROL
            _lobbyNameText = MakeHudText(_lobbyView.transform, "FIRENET LAN", 24f, TextAlignmentOptions.MidlineLeft);
            SetRect(_lobbyNameText.rectTransform, new Vector2(0.04f, 0.79f), new Vector2(0.31f, 0.855f), Vector2.zero, Vector2.zero);

            _lobbyAddrText = MakeHudText(_lobbyView.transform, "127.0.0.1:27777", 15f, TextAlignmentOptions.MidlineLeft);
            _lobbyAddrText.color = new Color(0.85f, 0.85f, 0.85f);
            SetRect(_lobbyAddrText.rectTransform, new Vector2(0.04f, 0.735f), new Vector2(0.225f, 0.785f), Vector2.zero, Vector2.zero);

            Button copyBtn = CreateNativeHubButton(_lobbyView.transform, "COPY", Color.white, () =>
            {
                GUIUtility.systemCopyBuffer = GetLocalConnectAddress();
                _ui.AddSystemMessage("COPIED LOBBY ADDRESS");
            }, out _, out TMP_Text copyTxt, 1.75f);
            if (copyTxt != null) copyTxt.fontSize = 14f;
            SetRect(copyBtn.GetComponent<RectTransform>(), new Vector2(0.23f, 0.738f), new Vector2(0.31f, 0.782f), Vector2.zero, Vector2.zero);

            _lobbyMetaText = MakeHudText(_lobbyView.transform, "", 14f, TextAlignmentOptions.MidlineLeft);
            _lobbyMetaText.color = new Color(0.75f, 0.75f, 0.75f);
            SetRect(_lobbyMetaText.rectTransform, new Vector2(0.04f, 0.685f), new Vector2(0.31f, 0.73f), Vector2.zero, Vector2.zero);

            AddHubSectionHeader(_lobbyView.transform, "-- CONTROL --", 0.04f, 0.31f, 0.635f);

            _selectLevelBtn = CreateNativeHubButton(_lobbyView.transform, "SELECT LEVEL", Color.white, () => ClickSelectLevel(), out _, out _selectLevelBtnText);
            SetRect(_selectLevelBtn.GetComponent<RectTransform>(), new Vector2(0.04f, 0.505f), new Vector2(0.31f, 0.595f), Vector2.zero, Vector2.zero);

            Button setBtn = CreateNativeHubButton(_lobbyView.transform, "SETTINGS & SKIN", UkRed, () => OpenSettingsSubPanel(0), out _, out _);
            SetRect(setBtn.GetComponent<RectTransform>(), new Vector2(0.04f, 0.395f), new Vector2(0.31f, 0.485f), Vector2.zero, Vector2.zero);

            Button leaveBtn = CreateNativeHubButton(_lobbyView.transform, "LEAVE LOBBY", UkRed, () =>
            {
                _session.Disconnect("Left lobby");
                _lastLobbyPlayersSig = "";
                ApplyActiveView();
            }, out _, out _closeLeaveBtnText);
            SetRect(leaveBtn.GetComponent<RectTransform>(), new Vector2(0.04f, 0.285f), new Vector2(0.31f, 0.375f), Vector2.zero, Vector2.zero);

            Button lBack = CreateNativeHubButton(_lobbyView.transform, "BACK", Color.white, () => _ui.SetPanelOpen(false), out _, out _);
            SetRect(lBack.GetComponent<RectTransform>(), new Vector2(0.04f, 0.06f), new Vector2(0.31f, 0.145f), Vector2.zero, Vector2.zero);

            // CENTER COLUMN: -- PLAYERS --
            _lobbyPlayersHeader = AddHubSectionHeader(_lobbyView.transform, "-- PLAYERS --", 0.34f, 0.66f, 0.80f);
            Transform playersCard = MakeCardPanel(_lobbyView.transform, "PlayersScrollCard", 0.34f, 0.06f, 0.66f, 0.785f);
            _lobbyPlayersContainer = MakeScrollableVerticalList(playersCard, "PlayersScroll", out _lobbyPlayersScroll, controlChildHeight: false, spacing: 8f);

            // RIGHT COLUMN: -- CHAT --
            AddHubSectionHeader(_lobbyView.transform, "-- CHAT --", 0.69f, 0.96f, 0.80f);
            Transform chatCard = MakeCardPanel(_lobbyView.transform, "LobbyChatCard", 0.69f, 0.16f, 0.96f, 0.785f);
            Transform chatContent = MakeScrollableVerticalList(chatCard, "ChatScroll", out _lobbyChatScroll, controlChildHeight: true, spacing: 4f);
            _lobbyChatText = MakeHudText(chatContent, "", 14.5f, TextAlignmentOptions.TopLeft);
            _lobbyChatText.enableWordWrapping = true;
            _lobbyChatText.overflowMode = TextOverflowModes.Overflow;
            _lobbyChatText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            // Chat input + SEND button
            GameObject inpGo = new GameObject("LobbyChatInput", typeof(RectTransform), typeof(Image));
            inpGo.transform.SetParent(_lobbyView.transform, false);
            SetRect(inpGo.GetComponent<RectTransform>(), new Vector2(0.69f, 0.06f), new Vector2(0.885f, 0.14f), Vector2.zero, Vector2.zero);
            ApplyRoundedFill(inpGo.GetComponent<Image>(), new Color(0f, 0f, 0f, 0.88f), 1.5f);
            AddRoundedBorder(inpGo.transform, Color.white, 1.5f);

            GameObject ta = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
            ta.transform.SetParent(inpGo.transform, false);
            SetRect(ta.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
            TextMeshProUGUI ph = MakeHudText(ta.transform, "TYPE MESSAGE...", 14f, TextAlignmentOptions.MidlineLeft);
            ph.color = new Color(1f, 1f, 1f, 0.45f);
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            TextMeshProUGUI ct = MakeHudText(ta.transform, "", 14f, TextAlignmentOptions.MidlineLeft);
            ct.enableWordWrapping = false;
            SetRect(ct.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            inpGo.SetActive(false);
            _lobbyChatInput = inpGo.AddComponent<TMP_InputField>();
            _lobbyChatInput.textViewport = ta.GetComponent<RectTransform>();
            _lobbyChatInput.textComponent = ct;
            _lobbyChatInput.placeholder = ph;
            if (_ukFont != null) _lobbyChatInput.fontAsset = _ukFont;
            _lobbyChatInput.pointSize = 14f;
            _lobbyChatInput.caretColor = Color.white;
            _lobbyChatInput.customCaretColor = true;
            _lobbyChatInput.selectionColor = new Color(0.8f, 0.1f, 0.1f, 0.5f);
            _lobbyChatInput.characterLimit = 220;
            WineCyrillicInput.Attach(_lobbyChatInput);
            _lobbyChatInput.onSubmit.AddListener(SendLobbyChatFromInput);
            inpGo.SetActive(true);

            Button sendBtn = CreateNativeHubButton(_lobbyView.transform, "SEND", Color.white, () =>
            {
                if (_lobbyChatInput != null) SendLobbyChatFromInput(_lobbyChatInput.text);
            }, out _, out TMP_Text sendTxt, 1.55f);
            if (sendTxt != null) sendTxt.fontSize = 16f;
            SetRect(sendBtn.GetComponent<RectTransform>(), new Vector2(0.892f, 0.06f), new Vector2(0.96f, 0.14f), Vector2.zero, Vector2.zero);
        }

        private TMP_InputField CreateCompactRoundedInput(Transform parent, string placeholder, string initialValue, Action<string> onChanged)
        {
            GameObject inpGo = new GameObject("InputField_" + placeholder, typeof(RectTransform), typeof(Image));
            inpGo.transform.SetParent(parent, false);
            ApplyRoundedFill(inpGo.GetComponent<Image>(), new Color(0.05f, 0.05f, 0.05f, 0.94f), 1.85f);
            AddRoundedBorder(inpGo.transform, Color.white, 1.85f);

            GameObject ta = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
            ta.transform.SetParent(inpGo.transform, false);
            SetRect(ta.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));

            TextMeshProUGUI ph = MakeHudText(ta.transform, placeholder, 14f, TextAlignmentOptions.MidlineLeft);
            ph.color = new Color(1f, 1f, 1f, 0.42f);
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            TextMeshProUGUI txt = MakeHudText(ta.transform, "", 14f, TextAlignmentOptions.MidlineLeft);
            txt.enableWordWrapping = false;
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            inpGo.SetActive(false);
            TMP_InputField field = inpGo.AddComponent<TMP_InputField>();
            field.textViewport = ta.GetComponent<RectTransform>();
            field.textComponent = txt;
            field.placeholder = ph;
            if (_ukFont != null) field.fontAsset = _ukFont;
            field.pointSize = 14f;
            field.caretColor = Color.white;
            field.customCaretColor = true;
            field.selectionColor = new Color(0.8f, 0.1f, 0.1f, 0.5f);
            field.text = initialValue ?? "";
            if (onChanged != null) field.onValueChanged.AddListener(v => onChanged(v));
            WineCyrillicInput.Attach(field);
            inpGo.SetActive(true);
            return field;
        }

        private void SendLobbyChatFromInput(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            _ui.SendChat(text);
            if (_lobbyChatInput != null)
            {
                _lobbyChatInput.text = "";
                _lobbyChatInput.ActivateInputField();
            }
            RefreshLobbyChat();
        }

        private void ApplyActiveView()
        {
            bool showHub = !_inSettingsView;
            bool connected = _session.IsConnected;
            if (_blockerImg != null)
            {
                _blockerImg.color = new Color(0f, 0f, 0f, 0f);
            }
            if (_hubRoot != null) _hubRoot.SetActive(showHub);
            if (_navRail != null) _navRail.gameObject.SetActive(!showHub);
            if (_pageContGo != null) _pageContGo.SetActive(!showHub);
            if (_previewPanelGo != null) _previewPanelGo.SetActive(!showHub);
            for (int i = 0; i < _settingsHeaderGos.Count; i++)
            {
                if (_settingsHeaderGos[i] != null) _settingsHeaderGos[i].SetActive(!showHub);
            }
            if (showHub)
            {
                if (_connectView != null) _connectView.SetActive(!connected);
                if (_lobbyView != null) _lobbyView.SetActive(connected);
                if (!connected && _connectMode == 2)
                {
                    _session.EnsureLanScanning(true);
                    RefreshLanBrowser();
                }
            }
        }

        private void PopulateSkinProfilePage(Transform c)
        {
            AddCategory(c, "SKIN & PROFILE", null);
            _settingsNickInput = AddInputRow(c, "NICKNAME", _ui.Nickname, v =>
            {
                if (_suppressControlCallbacks) return;
                _ui.SetNickname(v, broadcastNow: false);
            });
            if (_settingsNickInput != null)
            {
                _settingsNickInput.onEndEdit.AddListener(v =>
                {
                    if (_suppressControlCallbacks) return;
                    _ui.SetNickname(v, broadcastNow: true);
                });
                _settingsNickInput.onSubmit.AddListener(v =>
                {
                    if (_suppressControlCallbacks) return;
                    _ui.SetNickname(v, broadcastNow: true);
                });
            }
            _skinPresetDropdown = AddDropdownRow(c, "SKIN PRESET", V1Skins.PresetNames, _ui.SkinPresetIndex, idx =>
            {
                if (_suppressControlCallbacks) return;
                _ui.SetSkinPresetIndex(idx);
                SyncAppearanceDropdownValuesOnly();
            });

            AddColorSwatchRow(c, "BODY COLOR", _ui.BodyColor, out _bodyColorSwatchImg, out _bodyColorHexText);
            _bodyRSlider = AddSliderRow(c, "BODY RED", 0f, 255f, true, _ui.BodyColor.r, v =>
            {
                if (_suppressControlCallbacks) return;
                Color32 cur = _ui.BodyColor;
                cur.r = (byte)Mathf.Clamp(Mathf.RoundToInt(v), 0, 255);
                _ui.SetBodyColor(cur);
                SyncAppearanceDropdownValuesOnly();
            }, new Color(0.90f, 0.25f, 0.25f, 1f));
            _bodyGSlider = AddSliderRow(c, "BODY GREEN", 0f, 255f, true, _ui.BodyColor.g, v =>
            {
                if (_suppressControlCallbacks) return;
                Color32 cur = _ui.BodyColor;
                cur.g = (byte)Mathf.Clamp(Mathf.RoundToInt(v), 0, 255);
                _ui.SetBodyColor(cur);
                SyncAppearanceDropdownValuesOnly();
            }, new Color(0.28f, 0.85f, 0.42f, 1f));
            _bodyBSlider = AddSliderRow(c, "BODY BLUE", 0f, 255f, true, _ui.BodyColor.b, v =>
            {
                if (_suppressControlCallbacks) return;
                Color32 cur = _ui.BodyColor;
                cur.b = (byte)Mathf.Clamp(Mathf.RoundToInt(v), 0, 255);
                _ui.SetBodyColor(cur);
                SyncAppearanceDropdownValuesOnly();
            }, new Color(0.28f, 0.58f, 0.96f, 1f));

            AddColorSwatchRow(c, "WING COLOR", _ui.WingColor, out _wingColorSwatchImg, out _wingColorHexText);
            _wingRSlider = AddSliderRow(c, "WING RED", 0f, 255f, true, _ui.WingColor.r, v =>
            {
                if (_suppressControlCallbacks) return;
                Color32 cur = _ui.WingColor;
                cur.r = (byte)Mathf.Clamp(Mathf.RoundToInt(v), 0, 255);
                _ui.SetWingColor(cur);
                SyncAppearanceDropdownValuesOnly();
            }, new Color(0.90f, 0.25f, 0.25f, 1f));
            _wingGSlider = AddSliderRow(c, "WING GREEN", 0f, 255f, true, _ui.WingColor.g, v =>
            {
                if (_suppressControlCallbacks) return;
                Color32 cur = _ui.WingColor;
                cur.g = (byte)Mathf.Clamp(Mathf.RoundToInt(v), 0, 255);
                _ui.SetWingColor(cur);
                SyncAppearanceDropdownValuesOnly();
            }, new Color(0.28f, 0.85f, 0.42f, 1f));
            _wingBSlider = AddSliderRow(c, "WING BLUE", 0f, 255f, true, _ui.WingColor.b, v =>
            {
                if (_suppressControlCallbacks) return;
                Color32 cur = _ui.WingColor;
                cur.b = (byte)Mathf.Clamp(Mathf.RoundToInt(v), 0, 255);
                _ui.SetWingColor(cur);
                SyncAppearanceDropdownValuesOnly();
            }, new Color(0.28f, 0.58f, 0.96f, 1f));

            AddAvatarPickerRow(c);
            _teammateBloodToggle = AddToggleRow(c, "TEAMMATE BLOOD", Plugin.ModCfg == null || Plugin.ModCfg.TeammateBlood.Value, v =>
            {
                if (_suppressControlCallbacks) return;
                _ui.TeammateBlood = v;
            });
            int curChatPos = Plugin.ModCfg != null ? Mathf.Clamp((int)Plugin.ModCfg.ChatPosition.Value, 0, ChatPosNames.Length - 1) : 0;
            _chatPosDropdown = AddDropdownRow(c, "CHAT POSITION", ChatPosNames, curChatPos, idx =>
            {
                if (_suppressControlCallbacks) return;
                _ui.ChatPosition = (ChatHudPosition)Mathf.Clamp(idx, 0, ChatPosNames.Length - 1);
            });
        }

        private void AddColorSwatchRow(Transform parent, string labelText, Color32 initial, out Image swatchImg, out TextMeshProUGUI hexText)
        {
            GameObject row = CreateBaseItemRow(parent, labelText, out _, out TMP_Text sideNote);
            if (sideNote != null) UnityEngine.Object.DestroyImmediate(sideNote.gameObject);
            LayoutElement rowLe = row.GetComponent<LayoutElement>() ?? row.AddComponent<LayoutElement>();
            rowLe.minHeight = 40f;
            rowLe.preferredHeight = 42f;
            HorizontalLayoutGroup hlg = row.GetComponent<HorizontalLayoutGroup>();
            if (hlg != null)
            {
                hlg.childAlignment = TextAnchor.MiddleLeft;
                hlg.childControlHeight = false;
                hlg.childForceExpandHeight = false;
            }

            GameObject ctrl = new GameObject("ColorSwatchCtrl", typeof(RectTransform), typeof(LayoutElement));
            ctrl.transform.SetParent(row.transform, false);
            LayoutElement ctrlLe = ctrl.GetComponent<LayoutElement>();
            ctrlLe.minWidth = 228f;
            ctrlLe.preferredWidth = 236f;
            ctrlLe.minHeight = 32f;
            ctrlLe.preferredHeight = 32f;
            ctrlLe.flexibleWidth = 0f;
            ctrlLe.flexibleHeight = 0f;

            GameObject box = new GameObject("Swatch", typeof(RectTransform), typeof(Image));
            box.transform.SetParent(ctrl.transform, false);
            RectTransform bRt = box.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(0f, 0.5f);
            bRt.anchorMax = new Vector2(0f, 0.5f);
            bRt.pivot = new Vector2(0f, 0.5f);
            bRt.anchoredPosition = Vector2.zero;
            bRt.sizeDelta = new Vector2(126f, 26f);
            swatchImg = box.GetComponent<Image>();
            ApplyRoundedFill(swatchImg, initial, 2.2f);
            swatchImg.raycastTarget = false;
            AddRoundedBorder(box.transform, Color.white, 2.2f);

            hexText = MakeHudText(ctrl.transform, "#" + ColorUtility.ToHtmlStringRGB(initial), 15f, TextAlignmentOptions.MidlineLeft);
            hexText.color = new Color(0.85f, 0.85f, 0.85f);
            hexText.enableWordWrapping = false;
            RectTransform hRt = hexText.rectTransform;
            hRt.anchorMin = new Vector2(0f, 0f);
            hRt.anchorMax = new Vector2(1f, 1f);
            hRt.offsetMin = new Vector2(138f, 0f);
            hRt.offsetMax = Vector2.zero;
        }

        private Slider AddSliderRow(Transform parent, string labelText, float min, float max, bool wholeNumbers, float initialValue, Action<float> onChanged, Color? fillTint = null)
        {
            GameObject row = CreateBaseItemRow(parent, labelText, out _, out TMP_Text sideNote);
            if (sideNote != null) UnityEngine.Object.DestroyImmediate(sideNote.gameObject);
            GameObject ctrl = UnityEngine.Object.Instantiate(_menuAssets.sliderPrefab.gameObject, row.transform, false);
            ctrl.SetActive(true);

            SettingsSlider ss = ctrl.GetComponent<SettingsSlider>();
            Slider sl = ss != null ? F_Slider?.GetValue(ss) as Slider : ctrl.GetComponentInChildren<Slider>(true);
            SliderValueToText svt = ss != null ? F_SliderText?.GetValue(ss) as SliderValueToText : ctrl.GetComponentInChildren<SliderValueToText>(true);
            if (ss != null) UnityEngine.Object.DestroyImmediate(ss);

            if (sl != null)
            {
                sl.onValueChanged = new Slider.SliderEvent();
                sl.minValue = min;
                sl.maxValue = max;
                sl.wholeNumbers = wholeNumbers;
                sl.SetValueWithoutNotify(Mathf.Clamp(initialValue, min, max));
                if (fillTint.HasValue && sl.fillRect != null)
                {
                    Image fillImg = sl.fillRect.GetComponent<Image>();
                    if (fillImg != null) fillImg.color = fillTint.Value;
                }
                UpdateSliderFillVisibility(sl);
                sl.onValueChanged.AddListener(v =>
                {
                    UpdateSliderFillVisibility(sl);
                    onChanged?.Invoke(v);
                });
            }
            if (svt != null)
            {
                svt.decimalType = wholeNumbers ? DecimalType.NoDecimals : DecimalType.One;
                svt.multiplier = 1f;
                svt.suffix = "";
                svt.ifMax = "";
                svt.ifMin = "";
                svt.minColor = new Color(0f, 0f, 0f, 0f);
                svt.maxColor = new Color(0f, 0f, 0f, 0f);
            }
            return sl;
        }

        private static void UpdateSliderFillVisibility(Slider sl)
        {
            if (sl == null || sl.fillRect == null) return;
            Image fillImg = sl.fillRect.GetComponent<Image>();
            if (fillImg != null)
                fillImg.enabled = sl.normalizedValue > 0.0001f;
        }

        private void AddAvatarPickerRow(Transform parent)
        {
            GameObject row = CreateBaseItemRow(parent, "AVATAR", out _, out TMP_Text sideNote);
            if (sideNote != null) UnityEngine.Object.DestroyImmediate(sideNote.gameObject);
            LayoutElement rowLe = row.GetComponent<LayoutElement>() ?? row.AddComponent<LayoutElement>();
            rowLe.minHeight = 52f;
            rowLe.preferredHeight = 56f;
            HorizontalLayoutGroup hlg = row.GetComponent<HorizontalLayoutGroup>();
            if (hlg != null)
            {
                hlg.childAlignment = TextAnchor.MiddleLeft;
                hlg.childControlHeight = false;
                hlg.childForceExpandHeight = false;
            }

            GameObject ctrl = new GameObject("AvatarControls", typeof(RectTransform), typeof(LayoutElement));
            ctrl.transform.SetParent(row.transform, false);
            LayoutElement ctrlLe = ctrl.GetComponent<LayoutElement>();
            ctrlLe.minWidth = 228f;
            ctrlLe.preferredWidth = 236f;
            ctrlLe.minHeight = 42f;
            ctrlLe.preferredHeight = 42f;
            ctrlLe.flexibleWidth = 0f;
            ctrlLe.flexibleHeight = 0f;

            // 38x38 rounded thumbnail preview
            GameObject thumbWrap = new GameObject("AvatarThumb", typeof(RectTransform));
            thumbWrap.transform.SetParent(ctrl.transform, false);
            RectTransform twRt = thumbWrap.GetComponent<RectTransform>();
            twRt.anchorMin = new Vector2(0f, 0.5f);
            twRt.anchorMax = new Vector2(0f, 0.5f);
            twRt.pivot = new Vector2(0f, 0.5f);
            twRt.anchoredPosition = Vector2.zero;
            twRt.sizeDelta = new Vector2(38f, 38f);

            GameObject maskGo = new GameObject("AvatarMask", typeof(RectTransform), typeof(Image), typeof(Mask));
            maskGo.transform.SetParent(thumbWrap.transform, false);
            SetRect(maskGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Image maskImg = maskGo.GetComponent<Image>();
            ApplyRoundedFill(maskImg, new Color(0.11f, 0.11f, 0.13f, 1f), 1.9f);
            maskGo.GetComponent<Mask>().showMaskGraphic = true;

            GameObject avImgGo = new GameObject("AvatarSprite", typeof(RectTransform), typeof(Image));
            avImgGo.transform.SetParent(maskGo.transform, false);
            SetRect(avImgGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _settingsAvatarImg = avImgGo.GetComponent<Image>();
            _settingsAvatarImg.preserveAspect = true;
            _settingsAvatarImg.raycastTarget = false;
            _settingsAvatarImg.enabled = false;

            _settingsAvatarFallbackText = MakeHudText(maskGo.transform, "V", 18f, TextAlignmentOptions.Center);
            SetRect(_settingsAvatarFallbackText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            _settingsAvatarBorderImg = AddRoundedBorder(thumbWrap.transform, _ui.WingColor, 1.9f);

            Button browseBtn = CreateNativeHubButton(ctrl.transform, "BROWSE...", Color.white, () =>
            {
                MpRuntime.Instance?.Avatars?.OpenAvatarFileDialog();
            }, out _, out TMP_Text bTxt, 1.75f);
            if (bTxt != null) bTxt.fontSize = 13f;
            RectTransform bRt = browseBtn.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(0f, 0.5f);
            bRt.anchorMax = new Vector2(0f, 0.5f);
            bRt.pivot = new Vector2(0f, 0.5f);
            bRt.anchoredPosition = new Vector2(46f, 0f);
            bRt.sizeDelta = new Vector2(104f, 34f);

            Button clearBtn = CreateNativeHubButton(ctrl.transform, "CLEAR", Color.white, () =>
            {
                MpRuntime.Instance?.Avatars?.ClearLocalAvatar();
                RefreshSettingsAvatarPreview();
            }, out _, out TMP_Text cTxt, 1.75f);
            if (cTxt != null) cTxt.fontSize = 13f;
            RectTransform cRt = clearBtn.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0f, 0.5f);
            cRt.anchorMax = new Vector2(0f, 0.5f);
            cRt.pivot = new Vector2(0f, 0.5f);
            cRt.anchoredPosition = new Vector2(156f, 0f);
            cRt.sizeDelta = new Vector2(72f, 34f);

            _lastSettingsAvatarVersion = -1;
            RefreshSettingsAvatarPreview();
        }

        private void RefreshSettingsAvatarPreview()
        {
            if (_settingsAvatarImg == null) return;
            AvatarSyncManager av = MpRuntime.Instance?.Avatars;
            int ver = av != null ? av.AvatarVersion : 0;
            _lastSettingsAvatarVersion = ver;
            Sprite sp = av != null ? av.LocalAvatarSprite : null;
            if (sp != null)
            {
                _settingsAvatarImg.sprite = sp;
                _settingsAvatarImg.color = Color.white;
                _settingsAvatarImg.enabled = true;
                if (_settingsAvatarFallbackText != null) _settingsAvatarFallbackText.enabled = false;
            }
            else
            {
                _settingsAvatarImg.sprite = null;
                _settingsAvatarImg.enabled = false;
                if (_settingsAvatarFallbackText != null)
                {
                    string nick = string.IsNullOrEmpty(_ui.Nickname) ? "V" : _ui.Nickname.Trim();
                    _settingsAvatarFallbackText.text = nick.Length > 0 ? nick.Substring(0, 1).ToUpperInvariant() : "V";
                    _settingsAvatarFallbackText.color = _ui.WingColor;
                    _settingsAvatarFallbackText.enabled = true;
                }
            }
            if (_settingsAvatarBorderImg != null) _settingsAvatarBorderImg.color = _ui.WingColor;
        }

        private void PopulateVoiceChatPage(Transform c)
        {
            AddCategory(c, "VOICE CHAT", null);
            VoiceChatManager vc = MpRuntime.Instance?.Voice;
            bool enabled = vc == null || vc.VoiceEnabled;
            int modeIdx = vc != null ? (int)vc.ActivationMode : 0;
            KeyCode key = vc != null ? vc.VoiceKey : KeyCode.V;
            float vol = vc != null ? vc.VoiceVolume : 1f;
            bool prox = vc != null && vc.Proximity3D;

            _voiceEnabledToggle = AddToggleRow(c, "ENABLE VOICE CHAT", enabled, v =>
            {
                if (_suppressControlCallbacks) return;
                if (MpRuntime.Instance?.Voice != null) MpRuntime.Instance.Voice.VoiceEnabled = v;
            });

            _voiceModeDropdown = AddDropdownRow(c, "TALK MODE", VoiceModeNames, modeIdx, idx =>
            {
                if (_suppressControlCallbacks) return;
                if (MpRuntime.Instance?.Voice != null)
                    MpRuntime.Instance.Voice.ActivationMode = (VoiceActivationMode)Mathf.Clamp(idx, 0, 1);
            });

            GameObject keyRow = AddActionRow(c, "VOICE KEYBIND", VoiceChatManager.FormatKeyName(key), () =>
            {
                StartVoiceKeyRebind();
            });
            TMP_Text[] rowTexts = keyRow.GetComponentsInChildren<TMP_Text>(true);
            _voiceKeybindLabel = rowTexts.Length > 0 ? rowTexts[rowTexts.Length - 1] : null;

            _voiceVolumeDropdown = AddDropdownRow(c, "VOICE VOLUME", VoiceVolumeNames, FindNearestVoiceVolumeIndex(vol), idx =>
            {
                if (_suppressControlCallbacks) return;
                if (MpRuntime.Instance?.Voice != null && idx >= 0 && idx < VoiceVolumeValues.Length)
                    MpRuntime.Instance.Voice.VoiceVolume = VoiceVolumeValues[idx];
            });

            _voiceMicDropdown = AddDropdownRow(c, "MICROPHONE", new[] { "DEFAULT" }, 0, idx =>
            {
                if (_suppressControlCallbacks) return;
                if (MpRuntime.Instance?.Voice != null && idx >= 0 && idx < _voiceMicDeviceValues.Count)
                    MpRuntime.Instance.Voice.SelectedMicDevice = _voiceMicDeviceValues[idx];
            });
            RefreshVoiceMicOptions();

            AddActionRow(c, "DEVICES", "REFRESH MICS", () =>
            {
                RefreshVoiceMicOptions();
            });
        }

        private static int FindNearestVoiceVolumeIndex(float vol)
        {
            int best = 4; // 100%
            float bestDiff = float.MaxValue;
            for (int i = 0; i < VoiceVolumeValues.Length; i++)
            {
                float d = Mathf.Abs(VoiceVolumeValues[i] - vol);
                if (d < bestDiff) { bestDiff = d; best = i; }
            }
            return best;
        }

        private void RefreshVoiceMicOptions()
        {
            if (_voiceMicDropdown == null) return;
            _voiceMicDeviceValues.Clear();
            var labels = new List<string>();
            _voiceMicDeviceValues.Add("");
            labels.Add("DEFAULT");

            string[] devs = VoiceChatManager.GetAvailableMicrophones();
            for (int i = 0; i < devs.Length; i++)
            {
                string d = devs[i];
                if (string.IsNullOrEmpty(d)) continue;
                _voiceMicDeviceValues.Add(d);
                string shortLabel = d.Length > 22 ? d.Substring(0, 22) + "..." : d;
                labels.Add(shortLabel.ToUpperInvariant());
            }

            string selected = MpRuntime.Instance?.Voice?.SelectedMicDevice ?? "";
            int selIdx = 0;
            for (int i = 0; i < _voiceMicDeviceValues.Count; i++)
            {
                if (string.Equals(_voiceMicDeviceValues[i], selected, StringComparison.OrdinalIgnoreCase))
                {
                    selIdx = i;
                    break;
                }
            }

            bool prevSup = _suppressControlCallbacks;
            _suppressControlCallbacks = true;
            _voiceMicDropdown.ClearOptions();
            _voiceMicDropdown.AddOptions(labels);
            _voiceMicDropdown.SetValueWithoutNotify(selIdx);
            _suppressControlCallbacks = prevSup;
        }

        private void StartVoiceKeyRebind()
        {
            _rebindingVoiceKey = true;
            _rebindStartFrame = Time.frameCount;
            if (MpRuntime.Instance?.Voice != null) MpRuntime.Instance.Voice.IsRebindingKey = true;
            if (_voiceKeybindLabel != null) _voiceKeybindLabel.text = "PRESS KEY...";
        }

        private void CancelVoiceKeyRebind()
        {
            _rebindingVoiceKey = false;
            if (MpRuntime.Instance?.Voice != null) MpRuntime.Instance.Voice.IsRebindingKey = false;
            UpdateVoiceKeybindLabel();
        }

        private void UpdateVoiceKeybindLabel()
        {
            if (_voiceKeybindLabel == null) return;
            KeyCode k = MpRuntime.Instance?.Voice != null ? MpRuntime.Instance.Voice.VoiceKey : KeyCode.V;
            _voiceKeybindLabel.text = _rebindingVoiceKey ? "PRESS KEY..." : VoiceChatManager.FormatKeyName(k);
        }

        private void PollVoiceKeyRebind()
        {
            if (Time.frameCount <= _rebindStartFrame) return;
            if (!Input.anyKeyDown) return;

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                CancelVoiceKeyRebind();
                return;
            }

            foreach (KeyCode k in Enum.GetValues(typeof(KeyCode)))
            {
                if (k == KeyCode.None || k == KeyCode.Escape || k == KeyCode.F9) continue;
                int code = (int)k;
                if (code > (int)KeyCode.Mouse6) break;
                if (Input.GetKeyDown(k))
                {
                    if (MpRuntime.Instance?.Voice != null)
                    {
                        MpRuntime.Instance.Voice.VoiceKey = k;
                        MpRuntime.Instance.Voice.IsRebindingKey = false;
                    }
                    _rebindingVoiceKey = false;
                    UpdateVoiceKeybindLabel();
                    return;
                }
            }
        }

        private static int FindNearestPvpDamageIndex(int pct)
        {
            int best = 4; // 100%
            int bestDiff = int.MaxValue;
            for (int i = 0; i < PvpDamageValues.Length; i++)
            {
                int d = Mathf.Abs(PvpDamageValues[i] - pct);
                if (d < bestDiff) { bestDiff = d; best = i; }
            }
            return best;
        }

        private void PopulateSessionRulesPage(Transform c)
        {
            AddCategory(c, "HOST SETTINGS", null);
            _ffToggle = AddToggleRow(c, "FRIENDLY FIRE (PVP)", _session.FriendlyFire, v =>
            {
                if (_suppressControlCallbacks) return;
                if (_session.IsConnected && !_session.IsHost) { SyncInputsFromUIState(); return; }
                _session.FriendlyFire = v;
                if (_session.IsHost) _session.BroadcastSessionSettings();
            });
            _pvpDamageDropdown = AddDropdownRow(c, "PVP DAMAGE", PvpDamageNames, FindNearestPvpDamageIndex(_session.PvpDamagePercent), idx =>
            {
                if (_suppressControlCallbacks) return;
                if (_session.IsConnected && !_session.IsHost) { SyncInputsFromUIState(); return; }
                int val = PvpDamageValues[Mathf.Clamp(idx, 0, PvpDamageValues.Length - 1)];
                _session.PvpDamagePercent = val;
                if (Plugin.ModCfg != null) Plugin.ModCfg.PvpDamagePercent.Value = val;
                if (_session.IsHost) _session.BroadcastSessionSettings();
            });
            _whiplashTeammateToggle = AddToggleRow(c, "WHIPLASH TO TEAMMATE", _session.WhiplashTeammate, v =>
            {
                if (_suppressControlCallbacks) return;
                if (_session.IsConnected && !_session.IsHost) { SyncInputsFromUIState(); return; }
                _session.WhiplashTeammate = v;
                if (Plugin.ModCfg != null) Plugin.ModCfg.WhiplashTeammate.Value = v;
                if (_session.IsHost) _session.BroadcastSessionSettings();
            });
            _reviveDropdown = AddDropdownRow(c, "REVIVE MODE", ReviveNames, (int)_session.ReviveMode, idx =>
            {
                if (_suppressControlCallbacks) return;
                if (_session.IsConnected && !_session.IsHost) { SyncInputsFromUIState(); return; }
                _session.ReviveMode = (ReviveMode)idx;
                if (_session.IsHost) _session.BroadcastSessionSettings();
            });
            ApplySessionRulesInteractable();
        }

        private void ApplySessionRulesInteractable()
        {
            bool canEdit = !_session.IsConnected || _session.IsHost;
            if (_ffToggle != null) _ffToggle.interactable = canEdit;
            if (_pvpDamageDropdown != null) _pvpDamageDropdown.interactable = canEdit;
            if (_whiplashTeammateToggle != null) _whiplashTeammateToggle.interactable = canEdit;
            if (_sharedToggle != null) _sharedToggle.interactable = canEdit;
            if (_reviveDropdown != null) _reviveDropdown.interactable = canEdit;

            if (_tabButtons.Count > 1 && _tabButtons[1] != null)
            {
                _tabButtons[1].gameObject.SetActive(canEdit);
            }
            if (!canEdit && ActiveTab == 1)
            {
                SelectTab(0);
            }
        }

        public bool AreSessionRulesEditable => !_session.IsConnected || _session.IsHost;
        public bool IsSessionRulesUiLocked => _ffToggle != null && !_ffToggle.interactable && (_tabButtons.Count <= 1 || _tabButtons[1] == null || !_tabButtons[1].gameObject.activeSelf);

        private void AddHubCardHeader(Transform parent, string titleText, string subtitle)
        {
            GameObject go = new GameObject("HubHeader_" + titleText, typeof(RectTransform), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 48f);
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minHeight = 46f;
            le.preferredHeight = 48f;
            le.flexibleHeight = 0f;

            TextMeshProUGUI title = MakeHudText(go.transform, titleText, 22f, TextAlignmentOptions.Center);
            title.enableWordWrapping = false;
            SetRect(title.rectTransform, new Vector2(0f, 0.42f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);

            TextMeshProUGUI sub = MakeHudText(go.transform, subtitle, 12f, TextAlignmentOptions.Center);
            sub.color = new Color(0.75f, 0.75f, 0.75f);
            sub.enableWordWrapping = false;
            SetRect(sub.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0.42f), Vector2.zero, Vector2.zero);
        }

        private TMP_InputField AddHubInputRow(Transform parent, string labelText, string initialValue, Action<string> onChanged)
        {
            GameObject row = new GameObject("HubInputRow_" + labelText, typeof(RectTransform), typeof(LayoutElement));
            row.transform.SetParent(parent, false);
            row.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 38f);
            LayoutElement le = row.GetComponent<LayoutElement>();
            le.minHeight = 36f;
            le.preferredHeight = 38f;
            le.flexibleHeight = 0f;

            TextMeshProUGUI lbl = MakeHudText(row.transform, labelText, 14f, TextAlignmentOptions.MidlineLeft);
            lbl.enableWordWrapping = false;
            SetRect(lbl.rectTransform, new Vector2(0f, 0f), new Vector2(0.32f, 1f), new Vector2(4f, 0f), Vector2.zero);

            GameObject inpGo = new GameObject("InputField_" + labelText, typeof(RectTransform), typeof(Image));
            inpGo.transform.SetParent(row.transform, false);
            SetRect(inpGo.GetComponent<RectTransform>(), new Vector2(0.34f, 0.06f), new Vector2(1f, 0.94f), Vector2.zero, Vector2.zero);
            ApplyRoundedFill(inpGo.GetComponent<Image>(), new Color(0.05f, 0.05f, 0.05f, 0.94f), 1.85f);
            AddRoundedBorder(inpGo.transform, Color.white, 1.85f);

            GameObject ta = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
            ta.transform.SetParent(inpGo.transform, false);
            SetRect(ta.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));

            TextMeshProUGUI ph = MakeHudText(ta.transform, "...", 14f, TextAlignmentOptions.MidlineLeft);
            ph.color = new Color(1f, 1f, 1f, 0.40f);
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            TextMeshProUGUI txt = MakeHudText(ta.transform, "", 14f, TextAlignmentOptions.MidlineLeft);
            txt.enableWordWrapping = false;
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            inpGo.SetActive(false);
            TMP_InputField field = inpGo.AddComponent<TMP_InputField>();
            field.textViewport = ta.GetComponent<RectTransform>();
            field.textComponent = txt;
            field.placeholder = ph;
            if (_ukFont != null) field.fontAsset = _ukFont;
            field.pointSize = 14f;
            field.caretColor = Color.white;
            field.customCaretColor = true;
            field.selectionColor = new Color(0.8f, 0.1f, 0.1f, 0.5f);
            field.text = initialValue ?? "";
            field.onValueChanged.AddListener(v => onChanged?.Invoke(v));
            WineCyrillicInput.Attach(field);
            inpGo.SetActive(true);
            return field;
        }

        private TMP_Dropdown AddHubDropdownRow(Transform parent, string labelText, string[] options, int initialIdx, Action<int> onChanged)
        {
            GameObject row = new GameObject("HubDropRow_" + labelText, typeof(RectTransform), typeof(LayoutElement));
            row.transform.SetParent(parent, false);
            row.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 38f);
            LayoutElement le = row.GetComponent<LayoutElement>();
            le.minHeight = 36f;
            le.preferredHeight = 38f;
            le.flexibleHeight = 0f;

            TextMeshProUGUI lbl = MakeHudText(row.transform, labelText, 14f, TextAlignmentOptions.MidlineLeft);
            lbl.enableWordWrapping = false;
            SetRect(lbl.rectTransform, new Vector2(0f, 0f), new Vector2(0.32f, 1f), new Vector2(4f, 0f), Vector2.zero);

            GameObject ctrl = UnityEngine.Object.Instantiate(_menuAssets.dropdownPrefab.gameObject, row.transform, false);
            ctrl.SetActive(true);
            SettingsDropdown sd = ctrl.GetComponent<SettingsDropdown>();
            TMP_Dropdown dd = sd != null ? F_Dropdown?.GetValue(sd) as TMP_Dropdown : ctrl.GetComponentInChildren<TMP_Dropdown>(true);
            if (sd != null) UnityEngine.Object.DestroyImmediate(sd);
            LayoutElement ddLe = ctrl.GetComponent<LayoutElement>();
            if (ddLe != null) UnityEngine.Object.DestroyImmediate(ddLe);
            if (ctrl.transform is RectTransform cRt)
            {
                SetRect(cRt, new Vector2(0.34f, 0.06f), new Vector2(1f, 0.94f), Vector2.zero, Vector2.zero);
            }
            if (dd != null)
            {
                dd.onValueChanged = new TMP_Dropdown.DropdownEvent();
                dd.ClearOptions();
                dd.AddOptions(new List<string>(options));
                dd.SetValueWithoutNotify(Mathf.Clamp(initialIdx, 0, options.Length - 1));
                dd.onValueChanged.AddListener(idx => onChanged?.Invoke(idx));
            }
            return dd;
        }

        private Button AddHubActionButton(Transform parent, string buttonLabel, Color borderColor, Action onClick)
        {
            Button btn = CreateNativeHubButton(parent, buttonLabel, borderColor, onClick, out _, out TMP_Text txt, 1.55f);
            if (txt != null) txt.fontSize = 17f;
            btn.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 42f);
            LayoutElement le = btn.gameObject.AddComponent<LayoutElement>();
            le.minHeight = 40f;
            le.preferredHeight = 42f;
            le.flexibleHeight = 0f;
            return btn;
        }

        private GameObject AddCategory(Transform parent, string titleText, string subtitle)
        {
            GameObject go = UnityEngine.Object.Instantiate(_menuAssets.categoryTitlePrefab.gameObject, parent, false);
            go.SetActive(true);
            SettingsCategoryBuilder cb = go.GetComponent<SettingsCategoryBuilder>();
            if (cb != null)
            {
                TMP_Text t = F_CatTitle?.GetValue(cb) as TMP_Text;
                Button b = F_CatButton?.GetValue(cb) as Button;
                if (t != null) t.text = string.IsNullOrEmpty(subtitle) ? titleText : $"{titleText}\n<size=14>{subtitle}</size>";
                if (b != null) b.gameObject.SetActive(false);
                UnityEngine.Object.DestroyImmediate(cb);
            }
            return go;
        }

        private GameObject CreateBaseItemRow(Transform parent, string labelText, out TMP_Text labelComp, out TMP_Text sideNoteComp)
        {
            GameObject row = UnityEngine.Object.Instantiate(_menuAssets.itemPrefab.gameObject, parent, false);
            row.SetActive(true);
            labelComp = null;
            sideNoteComp = null;
            SettingsItemBuilder ib = row.GetComponent<SettingsItemBuilder>();
            if (ib != null)
            {
                labelComp = F_ItemLabel?.GetValue(ib) as TMP_Text;
                sideNoteComp = F_ItemSideNote?.GetValue(ib) as TMP_Text;
                GameObject blocker = F_ItemBlocker?.GetValue(ib) as GameObject;
                if (blocker != null) UnityEngine.Object.DestroyImmediate(blocker);
                UnityEngine.Object.DestroyImmediate(ib);
            }
            if (labelComp != null) labelComp.text = labelText;
            return row;
        }

        private Toggle AddToggleRow(Transform parent, string labelText, bool initial, Action<bool> onChanged)
        {
            GameObject row = CreateBaseItemRow(parent, labelText, out _, out TMP_Text sideNote);
            if (sideNote != null) UnityEngine.Object.DestroyImmediate(sideNote.gameObject);
            GameObject ctrl = UnityEngine.Object.Instantiate(_menuAssets.togglePrefab.gameObject, row.transform, false);
            ctrl.SetActive(true);
            SettingsToggle st = ctrl.GetComponent<SettingsToggle>();
            Toggle t = st != null ? F_Toggle?.GetValue(st) as Toggle : ctrl.GetComponentInChildren<Toggle>(true);
            if (st != null) UnityEngine.Object.DestroyImmediate(st);
            if (t != null)
            {
                t.onValueChanged = new Toggle.ToggleEvent();
                t.SetIsOnWithoutNotify(initial);
                t.onValueChanged.AddListener(v => onChanged?.Invoke(v));
            }
            return t;
        }

        private TMP_Dropdown AddDropdownRow(Transform parent, string labelText, string[] options, int initialIdx, Action<int> onChanged)
        {
            GameObject row = CreateBaseItemRow(parent, labelText, out _, out TMP_Text sideNote);
            if (sideNote != null) UnityEngine.Object.DestroyImmediate(sideNote.gameObject);
            GameObject ctrl = UnityEngine.Object.Instantiate(_menuAssets.dropdownPrefab.gameObject, row.transform, false);
            ctrl.SetActive(true);
            SettingsDropdown sd = ctrl.GetComponent<SettingsDropdown>();
            TMP_Dropdown dd = sd != null ? F_Dropdown?.GetValue(sd) as TMP_Dropdown : ctrl.GetComponentInChildren<TMP_Dropdown>(true);
            if (sd != null) UnityEngine.Object.DestroyImmediate(sd);
            if (dd != null)
            {
                dd.onValueChanged = new TMP_Dropdown.DropdownEvent();
                dd.ClearOptions();
                dd.AddOptions(new List<string>(options));
                dd.SetValueWithoutNotify(Mathf.Clamp(initialIdx, 0, options.Length - 1));
                dd.onValueChanged.AddListener(idx => onChanged?.Invoke(idx));
            }
            return dd;
        }

        private GameObject AddActionRow(Transform parent, string labelText, string buttonLabel, Action onClick)
        {
            GameObject row = CreateBaseItemRow(parent, labelText, out _, out TMP_Text sideNote);
            if (sideNote != null) UnityEngine.Object.DestroyImmediate(sideNote.gameObject);
            LayoutElement rowLe = row.GetComponent<LayoutElement>() ?? row.AddComponent<LayoutElement>();
            rowLe.minHeight = 46f;
            rowLe.preferredHeight = 48f;
            HorizontalLayoutGroup hlg = row.GetComponent<HorizontalLayoutGroup>();
            if (hlg != null) { hlg.childAlignment = TextAnchor.MiddleLeft; hlg.childControlHeight = false; hlg.childForceExpandHeight = false; }

            GameObject ctrl = UnityEngine.Object.Instantiate(_menuAssets.actionButtonPrefab.gameObject, row.transform, false);
            ctrl.SetActive(true);
            SettingsActionButton ab = ctrl.GetComponent<SettingsActionButton>();
            Button btn = ab != null ? F_ActBtn?.GetValue(ab) as Button : ctrl.GetComponentInChildren<Button>(true);
            TMP_Text lbl = ab != null ? F_ActLbl?.GetValue(ab) as TMP_Text : ctrl.GetComponentInChildren<TMP_Text>(true);
            if (ab != null) UnityEngine.Object.DestroyImmediate(ab);

            LayoutElement ctrlLe = ctrl.GetComponent<LayoutElement>() ?? ctrl.AddComponent<LayoutElement>();
            ctrlLe.minHeight = 36f;
            ctrlLe.preferredHeight = 38f;
            ctrlLe.minWidth = 135f;
            ctrlLe.preferredWidth = 155f;
            ctrlLe.flexibleHeight = 0f;
            ctrlLe.flexibleWidth = 0f;
            if (lbl != null) lbl.text = buttonLabel;
            if (btn != null)
            {
                btn.onClick = new Button.ButtonClickedEvent();
                btn.onClick.AddListener(() => onClick?.Invoke());
            }
            return row;
        }

        private TMP_InputField AddInputRow(Transform parent, string labelText, string initialValue, Action<string> onChanged)
        {
            GameObject row = CreateBaseItemRow(parent, labelText, out _, out TMP_Text sideNote);
            if (sideNote != null) UnityEngine.Object.DestroyImmediate(sideNote.gameObject);
            GameObject ctrl = UnityEngine.Object.Instantiate(_menuAssets.actionButtonPrefab.gameObject, row.transform, false);
            ctrl.SetActive(true);
            SettingsActionButton ab = ctrl.GetComponent<SettingsActionButton>();
            Button btn = ab != null ? F_ActBtn?.GetValue(ab) as Button : ctrl.GetComponentInChildren<Button>(true);
            TMP_Text origText = ab != null ? F_ActLbl?.GetValue(ab) as TMP_Text : ctrl.GetComponentInChildren<TMP_Text>(true);
            if (ab != null) UnityEngine.Object.DestroyImmediate(ab);

            GameObject target = btn != null ? btn.gameObject : ctrl;
            if (btn != null)
            {
                var bcs = target.GetComponent<ButtonTextColorSetter>();
                if (bcs != null) UnityEngine.Object.DestroyImmediate(bcs);
                Transform proxy = target.transform.Find("CrossFadeColorProxy");
                if (proxy != null) UnityEngine.Object.DestroyImmediate(proxy.gameObject);
                UnityEngine.Object.DestroyImmediate(btn);
            }

            Image bg = target.GetComponent<Image>();
            if (bg != null) { bg.enabled = true; bg.raycastTarget = true; }

            TMP_FontAsset font = origText != null && origText.font != null ? origText.font : _ukFont;
            float fSize = origText != null ? origText.fontSize : 18f;
            Color fCol = origText != null ? origText.color : Color.white;
            if (origText != null) UnityEngine.Object.DestroyImmediate(origText.gameObject);

            GameObject textArea = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
            textArea.transform.SetParent(target.transform, false);
            SetRect(textArea.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
            GameObject phGo = new GameObject("Placeholder", typeof(RectTransform), typeof(TextMeshProUGUI));
            phGo.transform.SetParent(textArea.transform, false);
            TextMeshProUGUI ph = phGo.GetComponent<TextMeshProUGUI>();
            ph.font = font; ph.fontSize = fSize; ph.color = new Color(fCol.r, fCol.g, fCol.b, 0.45f);
            ph.alignment = TextAlignmentOptions.MidlineLeft; ph.text = "...";
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            GameObject txtGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            txtGo.transform.SetParent(textArea.transform, false);
            TextMeshProUGUI txt = txtGo.GetComponent<TextMeshProUGUI>();
            txt.font = font; txt.fontSize = fSize; txt.color = fCol;
            txt.alignment = TextAlignmentOptions.MidlineLeft; txt.enableWordWrapping = false;
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            TMP_InputField field = target.AddComponent<TMP_InputField>();
            field.textViewport = textArea.GetComponent<RectTransform>();
            field.textComponent = txt; field.placeholder = ph; field.fontAsset = font; field.pointSize = fSize;
            field.caretColor = Color.white; field.customCaretColor = true;
            field.selectionColor = new Color(0.8f, 0.1f, 0.1f, 0.5f);
            field.text = initialValue ?? "";
            field.onValueChanged.AddListener(v => onChanged?.Invoke(v));
            return field;
        }

        private Button CreateNativeHubButton(Transform parent, string label, Color borderColor, Action onClick, out Image outImg, out TMP_Text outTxt, float ppuMult = 1.35f)
        {
            GameObject go = new GameObject("HubBtn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            ApplyRoundedFill(img, new Color(0f, 0f, 0f, 0.88f), ppuMult);
            AddRoundedBorder(go.transform, borderColor, ppuMult);
            TextMeshProUGUI txt = MakeHudText(go.transform, label, 20f, TextAlignmentOptions.Center);
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-12f, -2f));
            Button btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            btn.onClick.AddListener(() => onClick?.Invoke());
            UkHubButtonHoverAnim anim = go.AddComponent<UkHubButtonHoverAnim>();
            anim.BgImage = img;
            anim.LabelText = txt;
            anim.OwnerButton = btn;
            anim.AccentColor = borderColor;
            outImg = img;
            outTxt = txt;
            return btn;
        }

        private TextMeshProUGUI AddHubSectionHeader(Transform parent, string text, float xMin, float xMax, float y)
        {
            TextMeshProUGUI hdr = MakeHudText(parent, text, 20f, TextAlignmentOptions.MidlineLeft);
            SetRect(hdr.rectTransform, new Vector2(xMin, y), new Vector2(xMax, y + 0.055f), Vector2.zero, Vector2.zero);
            MakeBorderBar(parent, "HeaderLine", new Vector2(xMin, y - 0.004f), new Vector2(xMax, y), Vector2.zero, Vector2.zero, Color.white);
            return hdr;
        }

        private Transform MakeCardPanel(Transform parent, string name, float xMin, float yMin, float xMax, float yMax)
        {
            GameObject card = new GameObject(name, typeof(RectTransform), typeof(Image));
            card.transform.SetParent(parent, false);
            SetRect(card.GetComponent<RectTransform>(), new Vector2(xMin, yMin), new Vector2(xMax, yMax), Vector2.zero, Vector2.zero);
            ApplyRoundedFill(card.GetComponent<Image>(), new Color(0f, 0f, 0f, 0.82f), 1.2f);
            AddRoundedBorder(card.transform, Color.white, 1.2f);
            return card.transform;
        }

        private static GameObject MakeVerticalStack(Transform parent, string name, float spacing)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(VerticalLayoutGroup));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(12f, 12f), new Vector2(-12f, -12f));
            VerticalLayoutGroup vlg = go.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = spacing;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            return go;
        }

        private static void ConfigureScrollRectForWheel(ScrollRect sr, Transform container)
        {
            if (sr == null) return;

            ScrollRectMouseControl[] oldMouse = sr.GetComponentsInChildren<ScrollRectMouseControl>(true);
            for (int i = 0; i < oldMouse.Length; i++) UnityEngine.Object.DestroyImmediate(oldMouse[i]);
            ForceLayoutRebuilds[] oldRebuilds = sr.GetComponentsInChildren<ForceLayoutRebuilds>(true);
            for (int i = 0; i < oldRebuilds.Length; i++) UnityEngine.Object.DestroyImmediate(oldRebuilds[i]);

            if (sr.viewport != null && sr.viewport.GetComponent<Graphic>() == null)
            {
                Image vpImg = sr.viewport.gameObject.AddComponent<Image>();
                vpImg.color = new Color(0f, 0f, 0f, 0f);
                vpImg.raycastTarget = true;
            }
            if (sr.GetComponent<Graphic>() == null)
            {
                Image srImg = sr.gameObject.AddComponent<Image>();
                srImg.color = new Color(0f, 0f, 0f, 0f);
                srImg.raycastTarget = true;
            }

            if (sr.content != null)
            {
                if (sr.content.GetComponent<LayoutGroup>() != null)
                {
                    ContentSizeFitter csf = sr.content.GetComponent<ContentSizeFitter>() ?? sr.content.gameObject.AddComponent<ContentSizeFitter>();
                    csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                }
                if (container != null && container != sr.content && container.GetComponent<LayoutGroup>() != null)
                {
                    ContentSizeFitter cCsf = container.GetComponent<ContentSizeFitter>() ?? container.gameObject.AddComponent<ContentSizeFitter>();
                    cCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                }
            }

            sr.horizontal = false;
            sr.vertical = true;
            sr.inertia = false;
            sr.scrollSensitivity = 0f;
            sr.movementType = ScrollRect.MovementType.Clamped;

            UkScrollWheelHelper wheel = sr.gameObject.GetComponent<UkScrollWheelHelper>() ?? sr.gameObject.AddComponent<UkScrollWheelHelper>();
            wheel.Scroll = sr;
            wheel.HitArea = sr.transform as RectTransform;
            wheel.PixelsPerNotch = 84f;
        }

        private static void ForceRebuildSettingsScroll(GameObject pageGo)
        {
            if (pageGo == null) return;
            Canvas.ForceUpdateCanvases();
            LayoutGroup[] groups = pageGo.GetComponentsInChildren<LayoutGroup>(true);
            for (int i = groups.Length - 1; i >= 0; i--)
            {
                if (groups[i] != null && groups[i].transform is RectTransform grt)
                    LayoutRebuilder.ForceRebuildLayoutImmediate(grt);
            }
            ScrollRect sr = pageGo.GetComponentInChildren<ScrollRect>(true);
            if (sr != null)
            {
                if (sr.content != null) LayoutRebuilder.ForceRebuildLayoutImmediate(sr.content);
                if (sr.transform is RectTransform srt) LayoutRebuilder.ForceRebuildLayoutImmediate(srt);
                sr.verticalNormalizedPosition = 1f;
            }
        }

        private static Transform MakeScrollableVerticalList(Transform parent, string name, out ScrollRect outScroll, bool controlChildHeight = false, float spacing = 8f)
        {
            GameObject scrollGo = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(ScrollRect));
            scrollGo.transform.SetParent(parent, false);
            SetRect(scrollGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(8f, 8f), new Vector2(-8f, -8f));
            Image scrollBg = scrollGo.GetComponent<Image>();
            scrollBg.color = new Color(0f, 0f, 0f, 0f);
            scrollBg.raycastTarget = true;

            GameObject viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            RectTransform vpRt = viewportGo.GetComponent<RectTransform>();
            SetRect(vpRt, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-10f, 0f));
            Image vpImg = viewportGo.GetComponent<Image>();
            vpImg.color = new Color(0f, 0f, 0f, 0f);
            vpImg.raycastTarget = true;

            GameObject content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            content.transform.SetParent(viewportGo.transform, false);
            RectTransform cRt = content.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0f, 1f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.pivot = new Vector2(0.5f, 1f);
            cRt.offsetMin = Vector2.zero;
            cRt.offsetMax = Vector2.zero;
            VerticalLayoutGroup vlg = content.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = spacing;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = controlChildHeight;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Sleek thin vertical scrollbar (auto-hides when content fits viewport)
            GameObject sbGo = new GameObject("Scrollbar", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
            sbGo.transform.SetParent(scrollGo.transform, false);
            RectTransform sbRt = sbGo.GetComponent<RectTransform>();
            sbRt.anchorMin = new Vector2(1f, 0f);
            sbRt.anchorMax = new Vector2(1f, 1f);
            sbRt.pivot = new Vector2(1f, 0.5f);
            sbRt.anchoredPosition = Vector2.zero;
            sbRt.sizeDelta = new Vector2(6f, 0f);
            Image sbTrack = sbGo.GetComponent<Image>();
            ApplyRoundedFill(sbTrack, new Color(1f, 1f, 1f, 0.10f), 3f);

            GameObject slideArea = new GameObject("SlidingArea", typeof(RectTransform));
            slideArea.transform.SetParent(sbGo.transform, false);
            SetRect(slideArea.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            GameObject handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handleGo.transform.SetParent(slideArea.transform, false);
            RectTransform hRt = handleGo.GetComponent<RectTransform>();
            SetRect(hRt, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Image hImg = handleGo.GetComponent<Image>();
            ApplyRoundedFill(hImg, new Color(1f, 1f, 1f, 0.78f), 3f);

            Scrollbar sb = sbGo.GetComponent<Scrollbar>();
            sb.direction = Scrollbar.Direction.BottomToTop;
            sb.handleRect = hRt;
            sb.targetGraphic = hImg;
            sb.navigation = new Navigation { mode = Navigation.Mode.None };

            ScrollRect sr = scrollGo.GetComponent<ScrollRect>();
            sr.viewport = vpRt;
            sr.content = cRt;
            sr.horizontal = false;
            sr.vertical = true;
            sr.inertia = false;
            sr.scrollSensitivity = 0f;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.verticalScrollbar = sb;
            sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
            sr.verticalScrollbarSpacing = 4f;

            UkScrollWheelHelper wheel = scrollGo.AddComponent<UkScrollWheelHelper>();
            wheel.Scroll = sr;
            wheel.HitArea = scrollGo.GetComponent<RectTransform>();
            wheel.PixelsPerNotch = 84f;

            outScroll = sr;
            return content.transform;
        }

        private void BuildV1PreviewPanel(Transform mpRoot)
        {
            _previewPanelGo = new GameObject("UKMP_V1PreviewPanel", typeof(RectTransform), typeof(Image));
            _previewPanelGo.transform.SetParent(mpRoot, false);
            SetRect(_previewPanelGo.GetComponent<RectTransform>(), new Vector2(0.70f, 0.08f), new Vector2(0.97f, 0.90f), Vector2.zero, Vector2.zero);
            Image bgImg = _previewPanelGo.GetComponent<Image>();
            bgImg.sprite = FireNetTheme.SolidSprite;
            bgImg.color = new Color(0f, 0f, 0f, 0.88f);
            bgImg.raycastTarget = false;

            // Crisp sharp white 2px ULTRAKILL outline (exact ui_settings_skin.png look!)
            GameObject deco = new GameObject("Border", typeof(RectTransform), typeof(Image));
            deco.transform.SetParent(_previewPanelGo.transform, false);
            SetRect(deco.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Image decoImg = deco.GetComponent<Image>();
            decoImg.sprite = FireNetTheme.SharpFrameSprite;
            decoImg.type = Image.Type.Sliced;
            decoImg.color = Color.white;
            decoImg.raycastTarget = false;

            TextMeshProUGUI hdr = MakeHudText(_previewPanelGo.transform, "--MODEL PREVIEW--", 22f, TextAlignmentOptions.Center);
            SetRect(hdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -44f), new Vector2(-8f, -10f));

            GameObject rawGo = new GameObject("PreviewRawImage", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter), typeof(V1PreviewDragHandler));
            rawGo.transform.SetParent(_previewPanelGo.transform, false);
            SetRect(rawGo.GetComponent<RectTransform>(), new Vector2(0.05f, 0.13f), new Vector2(0.95f, 0.88f), Vector2.zero, Vector2.zero);
            _previewRawImage = rawGo.GetComponent<RawImage>();
            _previewRawImage.color = new Color(1f, 1f, 1f, 0f);
            _previewRawImage.raycastTarget = true;
            AspectRatioFitter arf = rawGo.GetComponent<AspectRatioFitter>();
            arf.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            arf.aspectRatio = 512f / 768f;
            _v1Preview.BindDragHandler(rawGo.GetComponent<V1PreviewDragHandler>());

            _previewCaptionText = MakeHudText(_previewPanelGo.transform, "", 16f, TextAlignmentOptions.Center);
            SetRect(_previewCaptionText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0.13f), new Vector2(8f, 6f), new Vector2(-8f, -4f));
            _previewCaptionText.enableWordWrapping = true;
            UpdatePreviewCaption();
        }

        private void UpdatePreviewCaption()
        {
            if (_previewCaptionText == null) return;
            string wingHex = ColorUtility.ToHtmlStringRGB(_ui.WingColor);
            string presetName = V1Skins.PresetNames[Mathf.Clamp(_ui.SkinPresetIndex, 0, V1Skins.PresetNames.Length - 1)];
            _previewCaptionText.text = $"<color=#{wingHex}>{_ui.Nickname}</color>\n{presetName}  [DRAG TO SPIN]";
        }

        private void SyncAppearanceDropdownValuesOnly()
        {
            _suppressControlCallbacks = true;
            if (_skinPresetDropdown != null) _skinPresetDropdown.SetValueWithoutNotify(_ui.SkinPresetIndex);
            if (_bodyRSlider != null) { _bodyRSlider.SetValueWithoutNotify(_ui.BodyColor.r); UpdateSliderFillVisibility(_bodyRSlider); }
            if (_bodyGSlider != null) { _bodyGSlider.SetValueWithoutNotify(_ui.BodyColor.g); UpdateSliderFillVisibility(_bodyGSlider); }
            if (_bodyBSlider != null) { _bodyBSlider.SetValueWithoutNotify(_ui.BodyColor.b); UpdateSliderFillVisibility(_bodyBSlider); }
            if (_bodyColorSwatchImg != null) _bodyColorSwatchImg.color = _ui.BodyColor;
            if (_bodyColorHexText != null) _bodyColorHexText.text = "#" + ColorUtility.ToHtmlStringRGB(_ui.BodyColor);
            if (_wingRSlider != null) { _wingRSlider.SetValueWithoutNotify(_ui.WingColor.r); UpdateSliderFillVisibility(_wingRSlider); }
            if (_wingGSlider != null) { _wingGSlider.SetValueWithoutNotify(_ui.WingColor.g); UpdateSliderFillVisibility(_wingGSlider); }
            if (_wingBSlider != null) { _wingBSlider.SetValueWithoutNotify(_ui.WingColor.b); UpdateSliderFillVisibility(_wingBSlider); }
            if (_wingColorSwatchImg != null) _wingColorSwatchImg.color = _ui.WingColor;
            if (_wingColorHexText != null) _wingColorHexText.text = "#" + ColorUtility.ToHtmlStringRGB(_ui.WingColor);
            _suppressControlCallbacks = false;
        }

        public void RefreshV1Preview()
        {
            SyncAppearanceDropdownValuesOnly();
            bool menuOpen = ClonedMenuRoot != null && ClonedMenuRoot.activeInHierarchy && _inSettingsView;
            if (menuOpen) _v1Preview.EnsureBuilt();
            _v1Preview.UpdateSkin(_ui.CurrentSkinPreset, _ui.BodyColor, _ui.WingColor);
            if (_previewRawImage != null && _v1Preview.IsModelBuilt && _v1Preview.Texture != null)
            {
                _previewRawImage.texture = _v1Preview.Texture;
                _previewRawImage.color = Color.white;
            }
            UpdatePreviewCaption();
            RefreshSettingsAvatarPreview();
        }

    }
}
