using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace UltrakillFullMP.UI.FireNet
{
    public static class FireNetUI
    {
        public static bool Built { get; private set; }
        public static MultiplayerUI MpUI { get; private set; }
        public static SessionManager Session { get; private set; }
        public static FireNetChat Chat { get; private set; }

        private static bool _buildAttempted;
        private static GameObject _rootObj;
        private static int _escClosedFrame = -10;
        private static bool _stateLocked;
        private static bool _inputSourceDisabled;

        private static string CurrentScene => SessionManager.GetSafeSceneName();

        public static bool Focused =>
            EventSystem.current != null &&
            EventSystem.current.currentSelectedGameObject != null &&
            ((EventSystem.current.currentSelectedGameObject.TryGetComponent(out InputField f) && f.isActiveAndEnabled && f.isFocused) ||
             (EventSystem.current.currentSelectedGameObject.TryGetComponent(out TMPro.TMP_InputField tf) && tf.isActiveAndEnabled && tf.isFocused));

        public static bool AnyDialog => Built && Chat != null && Chat.Shown;
        public static bool IsBlockingEsc => AnyDialog || Time.frameCount <= _escClosedFrame + 1;

        public static void Init(MultiplayerUI mpUi, SessionManager session)
        {
            MpUI = mpUi;
            Session = session;
        }

        private static void EnsureBuilt()
        {
            if (Built || _buildAttempted || Session == null || MpUI == null) return;
            string sc = CurrentScene;
            if (sc == "Bootstrap" || sc == "Intro") return;
            if (FireNetTheme.Font == null) return;

            _buildAttempted = true;
            _rootObj = new GameObject("FireNet_ChatRoot");
            Object.DontDestroyOnLoad(_rootObj);

            Chat = FireNetChat.Create(
                _rootObj.transform,
                msg => MpUI?.SendChat(msg),
                null,
                UpdateInputLock,
                GetChatLocationIndex,
                () => false,
                () => "Welcome to [orange]FireNet[]! Press [orange]\\[T][] for Chat, or open [orange]MULTIPLAYER[] in the Pause Menu.",
                () => MpUI != null && MpUI.IsPanelOpen);

            Built = true;
            Plugin.Log?.LogInfo("[FireNetUI] Built clean-room FireNetChat overlay.");
            Chat.OnSceneLoaded();
        }

        private static int GetChatLocationIndex()
        {
            if (Plugin.ModCfg == null) return 0;
            switch (Plugin.ModCfg.ChatPosition.Value)
            {
                case ChatHudPosition.TopLeft: return 3;
                case ChatHudPosition.TopRight: return 4;
                case ChatHudPosition.BottomRight: return 2;
                default: return 0;
            }
        }

        public static void OnSceneLoaded()
        {
            EnsureBuilt();
            if (!Built) return;
            if (Chat != null && Chat.Shown) Chat.Cancel();
            Chat?.OnSceneLoaded();
            UpdateInputLock();
        }

        public static void CloseAll()
        {
            if (!Built) return;
            if (Chat != null && Chat.Shown)
            {
                Chat.Cancel();
                _escClosedFrame = Time.frameCount;
            }
            UpdateInputLock();
        }

        public static void NotifyChatLine(string formattedLine)
        {
            // Lobby chat inside UkMenuCloner reads directly from MultiplayerUI._chatLog
        }

        public static void Update()
        {
            if (!Built)
            {
                EnsureBuilt();
                if (!Built) return;
            }

            Chat?.UpdateFade();

            if (Chat != null && Chat.Shown)
            {
                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    CloseAll();
                    return;
                }
                if (Input.GetKeyDown(KeyCode.UpArrow)) Chat.Scroll(true);
                if (Input.GetKeyDown(KeyCode.DownArrow)) Chat.Scroll(false);
                if (Chat.HandleOpenKeys()) return;
            }

            if (Focused) return;
            if (GameConsole.Console.IsOpen) return;
            if (MpUI != null && MpUI.IsPanelOpen) return;

            string scene = CurrentScene;
            if (scene != "Bootstrap" && scene != "Intro")
            {
                bool inMainMenu = scene == "Main Menu";
                bool paused = !inMainMenu && MonoSingleton<OptionsManager>.Instance != null && MonoSingleton<OptionsManager>.Instance.paused;
                if (!paused && Session.IsConnected && Input.GetKeyDown(KeyCode.T))
                {
                    Chat?.Toggle();
                }
            }
        }

        public static void UpdateInputLock()
        {
            GameStateManager gsm = GameStateManager.Instance;
            bool needLock = AnyDialog;
            string scene = CurrentScene;
            bool inMenu = scene == "Main Menu" || scene == "Bootstrap" || scene == "Intro";

            if (needLock)
            {
                if (gsm != null && (!_stateLocked || !gsm.IsStateActive("firenet_chat")))
                {
                    if (gsm.IsStateActive("firenet_chat")) gsm.PopState("firenet_chat");
                    gsm.RegisterState(new GameState("firenet_chat", _rootObj)
                    {
                        cursorLock = LockMode.Unlock,
                        cameraInputLock = LockMode.Lock,
                        playerInputLock = LockMode.Lock,
                        priority = 25
                    });
                    _stateLocked = true;
                }
                if (!inMenu && !_inputSourceDisabled && MonoSingleton<InputManager>.Instance?.InputSource != null)
                {
                    MonoSingleton<InputManager>.Instance.InputSource.Disable();
                    _inputSourceDisabled = true;
                }
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else
            {
                if (_inputSourceDisabled)
                {
                    _inputSourceDisabled = false;
                    MonoSingleton<InputManager>.Instance?.InputSource?.Enable();
                }
                if (_stateLocked)
                {
                    _stateLocked = false;
                    if (gsm != null && gsm.IsStateActive("firenet_chat"))
                        gsm.PopState("firenet_chat");
                    if (!inMenu)
                    {
                        OptionsManager om = MonoSingleton<OptionsManager>.Instance;
                        if (om == null || !om.paused)
                        {
                            Cursor.lockState = CursorLockMode.Locked;
                            Cursor.visible = false;
                        }
                    }
                }
            }
        }
    }
}
