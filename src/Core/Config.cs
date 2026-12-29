using BepInEx.Configuration;

namespace UltrakillFullMP.Core
{
    public enum ReviveMode
    {
        SpectateUntilCheckpoint = 0,
        TimedRespawn = 1,
        InstantRespawn = 2
    }

    public enum VoiceActivationMode
    {
        PushToTalk = 0,
        ToggleToTalk = 1
    }

    public enum ChatHudPosition
    {
        BottomLeft = 0,
        TopLeft = 1,
        TopRight = 2,
        BottomRight = 3
    }

    public sealed class ModConfig
    {
        public ConfigEntry<string> PlayerName;
        public ConfigEntry<int> SkinPreset;
        public ConfigEntry<string> BodyColorHex;
        public ConfigEntry<string> WingColorHex;
        public ConfigEntry<string> AvatarPath;
        public ConfigEntry<int> DefaultPort;
        public ConfigEntry<int> MaxPlayers;
        public ConfigEntry<bool> FriendlyFire;
        public ConfigEntry<bool> SharedPickups;
        public ConfigEntry<ReviveMode> ReviveModeSetting;
        public ConfigEntry<float> TimedRespawnSeconds;
        public ConfigEntry<float> DefaultLagMs;
        public ConfigEntry<float> DefaultJitterMs;
        public ConfigEntry<float> DefaultLossPct;
        public ConfigEntry<bool> ShowNetHudOnStart;
        public ConfigEntry<ChatHudPosition> ChatPosition;
        public ConfigEntry<bool> LegacyProjectiles;
        public ConfigEntry<bool> TeammateBlood;
        public ConfigEntry<int> PvpDamagePercent;
        public ConfigEntry<bool> WhiplashTeammate;
        public ConfigEntry<bool> VoiceEnabled;
        public ConfigEntry<VoiceActivationMode> VoiceMode;
        public ConfigEntry<UnityEngine.KeyCode> VoiceKey;
        public ConfigEntry<float> VoiceVolume;
        public ConfigEntry<bool> VoiceProximity;
        public ConfigEntry<string> VoiceMicDevice;

        public ModConfig(ConfigFile cfg)
        {
            PlayerName = cfg.Bind("General", "PlayerName", "V1_" + (UnityEngine.Random.Range(10, 99)), "Nickname shown to other players.");
            SkinPreset = cfg.Bind("General", "SkinPreset", 0, "V1 skin preset (0=V1, 1=V2, 2=V2Enraged, 3=Gold, 4=Ghost, 5=Stealth, 6=Custom).");
            BodyColorHex = cfg.Bind("General", "BodyColorHex", "#2B5AA8", "Hex color for your V1 body armor (used for Gold/Ghost/Stealth/Custom presets).");
            WingColorHex = cfg.Bind("General", "WingColorHex", "#FFC400", "Hex color for your V1 wings and nameplate.");
            AvatarPath = cfg.Bind("General", "AvatarPath", "", "Path to local PNG/JPG avatar image shown in the lobby.");
            DefaultPort = cfg.Bind("Network", "DefaultPort", UltrakillFullMP.Net.NetConstants.DefaultGamePort, "UDP game port used when hosting.");
            MaxPlayers = cfg.Bind("Network", "MaxPlayers", 8, "Maximum simultaneous players (2..8).");
            FriendlyFire = cfg.Bind("Gameplay", "FriendlyFire", false, "Allow players to damage each other.");
            SharedPickups = cfg.Bind("Gameplay", "SharedPickups", true, "Share Dual Wield and secret pickups with all teammates.");
            ReviveModeSetting = cfg.Bind("Gameplay", "ReviveMode", ReviveMode.SpectateUntilCheckpoint, "How dead players revive while teammates are alive.");
            TimedRespawnSeconds = cfg.Bind("Gameplay", "TimedRespawnSeconds", 10f, "Seconds before auto-revive when ReviveMode=TimedRespawn.");
            DefaultLagMs = cfg.Bind("LagSimulator", "DefaultAddedRttMs", 0f, "Default artificial added RTT (ms).");
            DefaultJitterMs = cfg.Bind("LagSimulator", "DefaultJitterMs", 0f, "Default artificial jitter (ms).");
            DefaultLossPct = cfg.Bind("LagSimulator", "DefaultPacketLossPct", 0f, "Default artificial packet loss (%).");
            ShowNetHudOnStart = cfg.Bind("UI", "ShowNetHudOnStart", true, "Show compact F3 network telemetry HUD while connected.");
            ChatPosition = cfg.Bind("UI", "ChatPosition", ChatHudPosition.BottomLeft, "Corner position for the in-game chat HUD (BottomLeft, TopLeft, TopRight, BottomRight).");
            LegacyProjectiles = cfg.Bind("UI", "LegacyProjectiles", false, "Use legacy simple colored tracer lines instead of authentic ULTRAKILL teammate projectiles and beams.");
            TeammateBlood = cfg.Bind("UI", "TeammateBlood", true, "Spawn blood splatters (and allow blood healing) when teammates damage or kill enemies.");
            PvpDamagePercent = cfg.Bind("Gameplay", "PvpDamagePercent", 100, "Host-authoritative PvP damage multiplier percent when Friendly Fire is enabled (e.g. 10..200).");
            WhiplashTeammate = cfg.Bind("Gameplay", "WhiplashTeammate", true, "Host-authoritative setting: allow grappling to teammates with the Whiplash.");
            VoiceEnabled = cfg.Bind("Voice", "VoiceEnabled", true, "Enable in-game voice chat.");
            VoiceMode = cfg.Bind("Voice", "VoiceMode", VoiceActivationMode.PushToTalk, "Voice activation mode: PushToTalk (hold key) or ToggleToTalk (press key to toggle).");
            VoiceKey = cfg.Bind("Voice", "VoiceKey", UnityEngine.KeyCode.V, "Keybind used for Push-to-Talk or Toggle-to-Talk.");
            VoiceVolume = cfg.Bind("Voice", "VoiceVolume", 1.0f, "Incoming voice chat volume multiplier (0.0 to 2.0).");
            VoiceProximity = cfg.Bind("Voice", "VoiceProximity", false, "Use 3D spatial proximity audio for teammates' voices instead of global 2D audio.");
            VoiceMicDevice = cfg.Bind("Voice", "VoiceMicDevice", "", "Microphone device name (empty = system default).");
        }
    }
}
