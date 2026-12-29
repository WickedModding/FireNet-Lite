using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Players;
using UltrakillFullMP.UI.FireNet;
using UnityEngine;

namespace UltrakillFullMP.UI
{
    public sealed class MultiplayerUI
    {
        private readonly SessionManager _session;
        private readonly UkMenuCloner _cloner;
        private bool _panelOpen;
        private bool _uiStartedScan;
        private bool _showNetHud = true;
        private bool _chatOpen;
        private int _chatOpenedFrame = -10;
        private int _chatClosedFrame = -10;
        private bool _pendingChatFocus;
        private float _nextHudUpdateTime;
        private string _lastHudText = "";
        private int _chatVersion;
        private int _lastSentChatVersion = -1;
        private int _lastVisibleChatCount = -1;
        public bool OpenLobbyOnMainMenu;
        public bool OpenNativeLevelSelectOnMainMenu;

        public string RoomName = "FIRENET LAN";
        public string Nickname = "V1";
        public string PortStr = NetConstants.DefaultGamePort.ToString();
        public string MaxPlayersStr = "8";
        public int HostDiff = 2;
        public string ConnectIp = "127.0.0.1";
        public string ConnectPort = NetConstants.DefaultGamePort.ToString();
        public Color32 WingColor = new Color32(255, 196, 0, 255);
        public int WingColorIndex = 3;
        public Color32 BodyColor = new Color32(43, 90, 168, 255);
        public int BodyColorIndex;
        public int SkinPresetIndex;
        public V1SkinPreset CurrentSkinPreset => (V1SkinPreset)Mathf.Clamp(SkinPresetIndex, 0, V1Skins.PresetNames.Length - 1);

        public void SetSkinPresetIndex(int idx)
        {
            SkinPresetIndex = Mathf.Clamp(idx, 0, V1Skins.PresetNames.Length - 1);
            V1SkinPreset preset = CurrentSkinPreset;
            if (preset != V1SkinPreset.Custom)
            {
                V1Skins.GetPresetDefaults(preset, out int bIdx, out int wIdx);
                BodyColorIndex = bIdx;
                WingColorIndex = wIdx;
                BodyColor = V1Skins.ColorPalette[bIdx];
                WingColor = V1Skins.ColorPalette[wIdx];
            }
            PersistAndBroadcastAppearance();
        }

        private float _nextAppearanceBroadcastTime;

        public void SetBodyColorIndex(int idx)
        {
            BodyColorIndex = Mathf.Clamp(idx, 0, V1Skins.ColorPalette.Length - 1);
            SetBodyColor(V1Skins.ColorPalette[BodyColorIndex]);
        }

        public void SetWingColorIndex(int idx)
        {
            WingColorIndex = Mathf.Clamp(idx, 0, V1Skins.ColorPalette.Length - 1);
            SetWingColor(V1Skins.ColorPalette[WingColorIndex]);
        }

        public void SetBodyColor(Color32 color)
        {
            color.a = 255;
            BodyColor = color;
            BodyColorIndex = V1Skins.FindNearestColorIndex(color);
            SkinPresetIndex = (int)V1SkinPreset.Custom;
            PersistAndBroadcastAppearance(throttleNet: true);
        }

        public void SetWingColor(Color32 color)
        {
            color.a = 255;
            WingColor = color;
            WingColorIndex = V1Skins.FindNearestColorIndex(color);
            PersistAndBroadcastAppearance(throttleNet: true);
        }

        public void SetNickname(string newName, bool broadcastNow = true)
        {
            string clean = (newName ?? "").Trim();
            if (clean.Length > 24) clean = clean.Substring(0, 24);
            if (string.IsNullOrEmpty(clean)) clean = "V1";

            bool changed = !string.Equals(Nickname, clean, StringComparison.Ordinal) ||
                           !string.Equals(_session.LocalPlayerName, clean, StringComparison.Ordinal);
            Nickname = clean;
            _session.LocalPlayerName = clean;
            if (Plugin.ModCfg != null)
            {
                Plugin.ModCfg.PlayerName.Value = clean;
            }
            if (_session.IsConnected && _session.Players.TryGetValue(_session.LocalPlayerId, out PlayerInfo me))
            {
                me.Name = clean;
            }
            if (broadcastNow && _session.IsConnected && changed)
            {
                _session.BroadcastLocalAppearance();
            }
            _cloner?.RefreshV1Preview();
            _cloner?.InvalidateLobbyPlayers();
        }

        private void PersistAndBroadcastAppearance(bool throttleNet = false)
        {
            _session.LocalSkinPreset = (byte)SkinPresetIndex;
            _session.LocalBodyColor = BodyColor;
            _session.LocalWingColor = WingColor;
            if (Plugin.ModCfg != null)
            {
                Plugin.ModCfg.SkinPreset.Value = SkinPresetIndex;
                Plugin.ModCfg.BodyColorHex.Value = "#" + ColorUtility.ToHtmlStringRGB(BodyColor);
                Plugin.ModCfg.WingColorHex.Value = "#" + ColorUtility.ToHtmlStringRGB(WingColor);
            }
            // Immediately apply skin to local player's first-person arms & 3D V1 body!
            V1Skins.ApplyLocalPlayerSkin(CurrentSkinPreset, BodyColor, WingColor, true);
            _cloner?.RefreshV1Preview();
            _cloner?.InvalidateLobbyPlayers();
            if (_session.IsConnected)
            {
                float now = Time.realtimeSinceStartup;
                if (!throttleNet || now >= _nextAppearanceBroadcastTime)
                {
                    _nextAppearanceBroadcastTime = now + 0.08f;
                    _session.BroadcastLocalAppearance();
                }
            }
        }

        public static readonly Color32[] ColorPresets = V1Skins.ColorPalette;

        private readonly List<(float Time, string Text)> _chatLog = new List<(float, string)>();
        private readonly List<string> _sentChatHistory = new List<string>(32);
        private int _sentHistoryIdx = -1;
        private string _sentDraftBeforeScroll = "";
        private int _chatAckCount;
        public int ChatMessagesReceived { get; private set; }
        public int ChatAckCount => _chatAckCount;

        public bool IsPanelOpen => _panelOpen;
        public bool IsMenuInjected => _cloner.IsMenuInjected;
        public bool IsMenuButtonVisible => _cloner.IsMenuButtonVisible;
        public bool IsNativePanelBuilt => _cloner.IsNativePanelBuilt;
        public bool IsClonedFromOptions => _cloner.IsClonedFromOptions;
        public bool HasNativeFont => _cloner.HasNativeFont;
        public int PageCount => _cloner.PageCount;
        public bool IsV1PreviewBuilt => _cloner.IsV1PreviewBuilt;
        public bool IsLobbyHubVisible => _cloner.IsLobbyHubVisible;
        public bool IsSettingsSubPanelVisible => _cloner.IsSettingsSubPanelVisible;
        public bool IsChatOpen => FireNetUI.Built && FireNetUI.Chat != null ? FireNetUI.Chat.Shown : _chatOpen;
        public bool IsChatBlockingEsc => (FireNetUI.Built && FireNetUI.IsBlockingEsc) || _chatOpen || Time.frameCount <= _chatClosedFrame + 1;
        public bool IsChatOpeningFrame => _chatOpen && Time.frameCount <= _chatOpenedFrame;
        public string GetLocalConnectAddress() => _cloner.GetLocalConnectAddressPublic();
        public void OpenNativePlayMenuFromHub()
        {
            if (SessionManager.GetSafeSceneName() == "Main Menu")
            {
                _cloner.QueueOpenNativePlayMenu();
            }
            else
            {
                OpenNativeLevelSelectOnMainMenu = true;
                SceneHelper.LoadScene("Main Menu", false);
            }
        }
        private readonly List<VoiceSpeakerInfo> _voiceBadges = new List<VoiceSpeakerInfo>(8);
        private float _nextVoiceHudUpdateTime;
        private bool _wasVoiceHudShown;
        private bool _wasScoreboardShown;
        public bool IsSessionRulesUiLocked => _cloner.IsSessionRulesUiLocked;
        public bool IsUnderlyingUiBlocked => _cloner.IsUnderlyingUiBlocked;
        public bool LegacyProjectiles
        {
            get => Plugin.ModCfg != null && Plugin.ModCfg.LegacyProjectiles.Value;
            set { if (Plugin.ModCfg != null) Plugin.ModCfg.LegacyProjectiles.Value = value; }
        }
        public bool TeammateBlood
        {
            get => Plugin.ModCfg == null || Plugin.ModCfg.TeammateBlood.Value;
            set { if (Plugin.ModCfg != null) Plugin.ModCfg.TeammateBlood.Value = value; }
        }
        public ChatHudPosition ChatPosition
        {
            get => Plugin.ModCfg != null ? Plugin.ModCfg.ChatPosition.Value : ChatHudPosition.BottomLeft;
            set
            {
                if (Plugin.ModCfg != null) Plugin.ModCfg.ChatPosition.Value = value;
                if (FireNetUI.Built && FireNetUI.Chat != null)
                {
                    FireNetUI.Chat.Rebuild();
                }
                _cloner?.ApplyChatPosition();
            }
        }
        public GameObject HudCanvasGo => _cloner.HudCanvasGo;
        public TMPro.TMP_FontAsset NativeFont => _cloner.NativeFont;
        public string ChatFeedCurrentText => FireNetUI.Built && FireNetUI.Chat != null ? FireNetUI.Chat.CurrentFeedText : _cloner.ChatFeedCurrentText;
        public bool IsChatHudVisible => FireNetUI.Built && FireNetUI.Chat != null ? FireNetUI.Chat.IsFeedVisible : _cloner.IsChatHudVisible;
        public bool IsChatHudUsingNativeFont => (FireNetUI.Built && FireNetUI.Chat != null && FireNetUI.Chat.UsesNativeFont) || _cloner.IsChatHudUsingNativeFont;
        public void OpenHudChatForTest()
        {
            if (FireNetUI.Built && FireNetUI.Chat != null)
            {
                FireNetUI.Chat.OpenForTest();
                return;
            }
            if (_chatOpen) return;
            _chatOpen = true;
            _chatOpenedFrame = Time.frameCount - 1;
            _pendingChatFocus = false;
            _cloner.SetChatOpen(true);
            _cloner.FocusChatInputNow();
            _lastSentChatVersion = -1;
        }
        public void SubmitHudChatInputForTest(string text)
        {
            if (FireNetUI.Built && FireNetUI.Chat != null)
            {
                FireNetUI.Chat.SubmitForTest(text);
                return;
            }
            _cloner.SimulateChatInputSubmit(text);
        }
        public bool IsPauseButtonInsideFrame() => _cloner.IsPauseButtonInsideFrame();
        public void OpenSettingsSubPanel(int tab = 0) => _cloner.OpenSettingsSubPanel(tab);
        public void OpenLobbyHub() => _cloner.OpenLobbyHub();
        public bool ClickSelectLevel() => _cloner.ClickSelectLevel();
        public float GetTpButtonHeight() => _cloner.GetTpButtonHeight();
        public int ChatVersion => _chatVersion;
        public string BuildLobbyChatText()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < _chatLog.Count; i++) sb.AppendLine(_chatLog[i].Text);
            return sb.ToString();
        }
        public void AddSystemMessage(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            AddChatLine(text);
            FireNetUI.Chat?.ReceiveSystem(text);
        }

        public MultiplayerUI(SessionManager session)
        {
            _session = session;
            Nickname = Plugin.ModCfg != null ? Plugin.ModCfg.PlayerName.Value : "V1";
            _showNetHud = false;
            if (Plugin.ModCfg != null)
            {
                SkinPresetIndex = Mathf.Clamp(Plugin.ModCfg.SkinPreset.Value, 0, V1Skins.PresetNames.Length - 1);
                if (ColorUtility.TryParseHtmlString(Plugin.ModCfg.BodyColorHex.Value, out Color bc))
                {
                    BodyColor = bc;
                    BodyColorIndex = V1Skins.FindNearestColorIndex(BodyColor);
                }
                if (ColorUtility.TryParseHtmlString(Plugin.ModCfg.WingColorHex.Value, out Color wc))
                {
                    WingColor = wc;
                    WingColorIndex = V1Skins.FindNearestColorIndex(WingColor);
                }
                _session.LocalSkinPreset = (byte)SkinPresetIndex;
                _session.LocalBodyColor = BodyColor;
                _session.LocalWingColor = WingColor;
            }
            _cloner = new UkMenuCloner(this, _session);
            FireNetUI.Init(this, _session);

            _session.RegisterHandler(PacketType.ChatMessage, OnChatReceived);
            _session.RegisterHandler(PacketType.PingTest, OnPingTestReceived);
            _session.RegisterHandler(PacketType.PongTest, OnPongTestReceived);
        }

        public void OnSceneLoaded()
        {
            if (_chatOpen)
            {
                _chatOpen = false;
                _pendingChatFocus = false;
                _chatClosedFrame = Time.frameCount;
            }
            _cloner.SetChatOpen(false);
            _cloner.OnSceneLoaded();
            FireNetUI.OnSceneLoaded();
            _nextHudUpdateTime = 0f;
            _lastHudText = "";
            _lastSentChatVersion = -1;
            _lastVisibleChatCount = -1;
            string scene = SessionManager.GetSafeSceneName();
            if (scene == "Main Menu" && _session.IsConnected && OpenNativeLevelSelectOnMainMenu)
            {
                OpenNativeLevelSelectOnMainMenu = false;
                OpenLobbyOnMainMenu = false;
                _cloner.QueueOpenNativePlayMenu();
            }
            else if (scene == "Main Menu" && _session.IsConnected && OpenLobbyOnMainMenu)
            {
                OpenLobbyOnMainMenu = false;
                _panelOpen = false;
                _cloner.SetPanelVisible(false);
            }
            else if (scene != "Main Menu" && scene != "Bootstrap" && scene != "Intro")
            {
                _panelOpen = false;
                _cloner.SetPanelVisible(false);
            }
            else if (_panelOpen)
            {
                _cloner.SetPanelVisible(true);
            }
        }

        public void StartHostFromUI()
        {
            int.TryParse(PortStr, out int p);
            if (p <= 0) p = NetConstants.DefaultGamePort;
            int.TryParse(MaxPlayersStr, out int mp);
            if (mp < 2) mp = 8;
            _session.LocalSkinPreset = (byte)SkinPresetIndex;
            _session.LocalBodyColor = BodyColor;
            _session.LocalWingColor = WingColor;
            _session.StartHost(p, mp, RoomName, Nickname, WingColor, HostDiff);
        }

        public void ConnectFromUI()
        {
            int.TryParse(ConnectPort, out int p);
            if (p <= 0) p = NetConstants.DefaultGamePort;
            _session.LocalSkinPreset = (byte)SkinPresetIndex;
            _session.LocalBodyColor = BodyColor;
            _session.LocalWingColor = WingColor;
            _session.StartClient(ConnectIp.Trim(), p, Nickname, WingColor);
        }

        private static string EscapeChatTmp(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string clean = s.Replace("</noparse>", "").Replace("</NOPARSE>", "");
            return $"<noparse>{clean}</noparse>";
        }

        public void SubmitHudChat(string text)
        {
            if (!_chatOpen) return;
            string msg = !string.IsNullOrEmpty(text) ? text : _cloner.GetAndClearChatInput();
            _cloner.GetAndClearChatInput();
            _chatOpen = false;
            _pendingChatFocus = false;
            _sentHistoryIdx = -1;
            _sentDraftBeforeScroll = "";
            _chatClosedFrame = Time.frameCount;
            _cloner.SetChatOpen(false);
            if (!string.IsNullOrWhiteSpace(msg))
            {
                RecordSentHistory(msg.Trim());
                SendChat(msg);
            }
            _lastSentChatVersion = -1;
        }

        public void CancelHudChat()
        {
            if (!_chatOpen) return;
            _chatOpen = false;
            _pendingChatFocus = false;
            _sentHistoryIdx = -1;
            _sentDraftBeforeScroll = "";
            _chatClosedFrame = Time.frameCount;
            _cloner.GetAndClearChatInput();
            _cloner.SetChatOpen(false);
            _lastSentChatVersion = -1;
        }

        private void RecordSentHistory(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            if (_sentChatHistory.Count == 0 || !string.Equals(_sentChatHistory[_sentChatHistory.Count - 1], msg, StringComparison.Ordinal))
            {
                _sentChatHistory.Add(msg);
                if (_sentChatHistory.Count > 64) _sentChatHistory.RemoveAt(0);
            }
        }

        private void ScrollSentChatHistory(bool up)
        {
            if (!_chatOpen || _sentChatHistory.Count == 0) return;
            if (up)
            {
                if (_sentHistoryIdx < 0)
                {
                    _sentDraftBeforeScroll = _cloner.GetChatInputText();
                    _sentHistoryIdx = _sentChatHistory.Count - 1;
                }
                else if (_sentHistoryIdx > 0)
                {
                    _sentHistoryIdx--;
                }
                else return;
                _cloner.SetChatInputTextAndFlash(_sentChatHistory[_sentHistoryIdx], FireNetTheme.AccentGreen);
            }
            else
            {
                if (_sentHistoryIdx < 0) return;
                if (_sentHistoryIdx < _sentChatHistory.Count - 1)
                {
                    _sentHistoryIdx++;
                    _cloner.SetChatInputTextAndFlash(_sentChatHistory[_sentHistoryIdx], FireNetTheme.AccentGreen);
                }
                else
                {
                    _sentHistoryIdx = -1;
                    _cloner.SetChatInputTextAndFlash(_sentDraftBeforeScroll, FireNetTheme.AccentGreen);
                }
            }
        }

        private string FormatChatLine(string sender, Color32 nameCol, string text)
        {
            string hex = ColorUtility.ToHtmlStringRGB(nameCol);
            return $"<b><color=#{hex}>{EscapeChatTmp(sender)}</color><color={FireNetSurface.CoralHex}>:</color></b> {EscapeChatTmp(text)}";
        }

        public void SendChat(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            text = text.Trim();
            if (text.StartsWith("/"))
            {
                ExecuteSlashCommand(text);
                return;
            }
            string sender = string.IsNullOrEmpty(_session.LocalPlayerName) ? "V1" : _session.LocalPlayerName;
            AddChatLine(FormatChatLine(sender, WingColor, text));
            FireNetUI.Chat?.Receive(text, "#" + ColorUtility.ToHtmlStringRGB(WingColor), sender);
            Plugin.Log?.LogInfo($"[Chat] Send (host={_session.IsHost}, conn={_session.IsConnected}, peers={_session.Transport.ConnectedPeerCount}): {sender} ({text.Length} chars)");
            _session.Broadcast(PacketType.ChatMessage, DeliveryChannel.ReliableUnordered, w =>
            {
                w.WriteString(sender);
                w.WriteString(text);
            });
        }

        public void SendPingTest(int seq)
        {
            _session.SendToHost(PacketType.PingTest, DeliveryChannel.ReliableOrdered, w => w.WriteInt(seq));
        }

        private void OnPingTestReceived(byte fromPeer, NetReader r)
        {
            int seq = r.ReadInt();
            ChatMessagesReceived++;
            if (_session.IsHost)
            {
                _session.SendPacket(fromPeer, PacketType.PongTest, DeliveryChannel.ReliableOrdered, w => w.WriteInt(seq));
            }
        }

        private void OnPongTestReceived(byte fromPeer, NetReader r)
        {
            r.ReadInt();
            _chatAckCount++;
        }

        private void OnChatReceived(byte fromPeer, NetReader r)
        {
            string sender = r.ReadString();
            string text = r.ReadString();
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.ChatMessage, DeliveryChannel.ReliableUnordered, w =>
                {
                    w.WriteString(sender);
                    w.WriteString(text);
                }, fromPeer);
            }
            ChatMessagesReceived++;
            Plugin.Log?.LogInfo($"[Chat] Recv from peer {fromPeer}: {sender} ({text?.Length ?? 0} chars)");
            Color32 col = new Color32(255, 255, 255, 255);
            if (_session.Players.TryGetValue(fromPeer, out PlayerInfo pi)) col = pi.WingColor;
            AddChatLine(FormatChatLine(sender, col, text));
            FireNetUI.Chat?.Receive(text, "#" + ColorUtility.ToHtmlStringRGB(col), sender);
        }

        private void AddChatLine(string line)
        {
            _chatLog.Add((Time.realtimeSinceStartup, line));
            while (_chatLog.Count > 32) _chatLog.RemoveAt(0);
            _chatVersion++;
            FireNetUI.NotifyChatLine(line);
            _cloner?.NotifyChatMessageReceived();
        }

        private void ExecuteSlashCommand(string cmd)
        {
            if (MpRuntime.Instance?.Commands != null)
            {
                MpRuntime.Instance.Commands.TryExecute(cmd);
                return;
            }
            AddSystemMessage("Command system unavailable.");
        }

        public void SetPanelOpen(bool open)
        {
            if (_panelOpen == open) return;
            _panelOpen = open;
            _cloner.SetPanelVisible(_panelOpen);
            if (!open)
            {
                _lastSentChatVersion = -1;
                _lastVisibleChatCount = -1;
            }
        }

        public void SelectTab(int tab)
        {
            _cloner.SelectTab(tab);
        }

        public void TogglePanel()
        {
            SetPanelOpen(!_panelOpen);
        }

        public void Update()
        {
            WineCyrillicInput.TrackFrameKey();
            _cloner.Update();
            FireNetUI.Update();

            if (_panelOpen && Input.GetKeyDown(KeyCode.Escape))
            {
                if (!_cloner.HandleEscape())
                    SetPanelOpen(false);
            }

            // Legacy fallback HUD chat only when FireNetUI hasn't finished building yet
            bool paused = MonoSingleton<OptionsManager>.Instance != null && MonoSingleton<OptionsManager>.Instance.paused;
            bool consoleOpen = GameConsole.Console.IsOpen;
            if (!FireNetUI.Built && !_panelOpen && !paused && !consoleOpen && _session.IsConnected && !_chatOpen &&
                Input.GetKeyDown(KeyCode.T) && !IsAnyOtherInputFocused())
            {
                _chatOpen = true;
                _chatOpenedFrame = Time.frameCount;
                _pendingChatFocus = true;
                _cloner.SetChatOpen(true);
                _lastSentChatVersion = -1;
            }
            if (_chatOpen)
            {
                if (_pendingChatFocus && Time.frameCount > _chatOpenedFrame)
                {
                    _pendingChatFocus = false;
                    _cloner.FocusChatInputNow();
                }
                else if (!_pendingChatFocus && Time.frameCount > _chatOpenedFrame)
                {
                    _cloner.EnsureChatInputFocused();
                }

                if (Time.frameCount > _chatOpenedFrame)
                {
                    if (Input.GetKeyDown(KeyCode.UpArrow))
                    {
                        ScrollSentChatHistory(true);
                    }
                    else if (Input.GetKeyDown(KeyCode.DownArrow))
                    {
                        ScrollSentChatHistory(false);
                    }
                    else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                    {
                        SubmitHudChat(null);
                    }
                    else if (Input.GetKeyDown(KeyCode.Escape))
                    {
                        CancelHudChat();
                    }
                }
                else if (Input.GetKeyDown(KeyCode.Escape))
                {
                    CancelHudChat();
                }
            }

            bool wantUiScan = _panelOpen && _cloner.WantsLanScanning;
            if (wantUiScan && !_uiStartedScan)
            {
                _uiStartedScan = true;
                _session.EnsureLanScanning(true);
            }
            else if (!wantUiScan && _uiStartedScan)
            {
                _uiStartedScan = false;
                _session.EnsureLanScanning(false);
            }

            float now = Time.realtimeSinceStartup;
            // Top-right FIRENET HOST bar disabled per user request
            if (_lastHudText.Length > 0)
            {
                _lastHudText = "";
                _cloner.SetMiniHud(false, "");
            }

            // Voice chat HUD badges (15 Hz for smooth mic level indicator)
            if (_session.IsConnected && MpRuntime.Instance?.Voice != null && MpRuntime.Instance.Voice.VoiceEnabled)
            {
                if (now >= _nextVoiceHudUpdateTime)
                {
                    _nextVoiceHudUpdateTime = now + 0.066f;
                    MpRuntime.Instance.Voice.GetVoiceBadges(_voiceBadges);
                    _cloner.SetVoiceBadges(_voiceBadges);
                    _wasVoiceHudShown = _voiceBadges.Count > 0;
                }
            }
            else if (_wasVoiceHudShown)
            {
                _wasVoiceHudShown = false;
                _voiceBadges.Clear();
                _cloner.SetVoiceBadges(_voiceBadges);
            }

            // Update TAB scoreboard
            bool showScore = _session.IsConnected && Input.GetKey(KeyCode.Tab) && !_panelOpen;
            if (showScore)
            {
                _wasScoreboardShown = true;
                var sb = new StringBuilder();
                sb.AppendLine("PLAYER              SCENE         HP     PING     KILLS   STYLE");
                sb.AppendLine("----------------------------------------------------------------");
                foreach (var kv in _session.Players)
                {
                    PlayerInfo p = kv.Value;
                    string nm = (p.IsHost ? "[H] " : "") + (p.Name ?? "Player");
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0,-19} {1,-12}  {2,-6} {3:F0}ms      {4,-7} {5}",
                        Trunc(nm, 19), Trunc(p.SceneName ?? "-", 12), p.Dead ? "DEAD" : p.Hp.ToString(), p.PingMs, p.Kills, p.StylePoints));
                }
                _cloner.SetScoreboard(true, sb.ToString());
            }
            else if (_wasScoreboardShown)
            {
                _wasScoreboardShown = false;
                _cloner.SetScoreboard(false, "");
            }

            // Legacy fallback HUD chat only when FireNetUI hasn't built yet
            if (!FireNetUI.Built)
            {
                int maxHudLines = _chatOpen ? 16 : 4;
                int visCount = Math.Min(_chatLog.Count, maxHudLines);
                if (_chatVersion != _lastSentChatVersion || visCount != _lastVisibleChatCount)
                {
                    _lastSentChatVersion = _chatVersion;
                    _lastVisibleChatCount = visCount;
                    var csb = new StringBuilder();
                    int start = Math.Max(0, _chatLog.Count - maxHudLines);
                    for (int i = start; i < _chatLog.Count; i++)
                    {
                        if (csb.Length > 0) csb.Append('\n');
                        csb.Append(_chatLog[i].Text);
                    }
                    _cloner.UpdateChatFeed(csb.ToString());
                }
            }
        }

        private static bool IsAnyOtherInputFocused()
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null || es.currentSelectedGameObject == null) return false;
            var tmp = es.currentSelectedGameObject.GetComponent<TMPro.TMP_InputField>();
            if (tmp != null && tmp.isFocused) return true;
            var legacy = es.currentSelectedGameObject.GetComponent<UnityEngine.UI.InputField>();
            return legacy != null && legacy.isFocused;
        }

        private static string Trunc(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= max ? s : s.Substring(0, max);
        }
    }
}
