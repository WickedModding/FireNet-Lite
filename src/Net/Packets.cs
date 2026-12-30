using System;
using System.Net;

namespace UltrakillFullMP.Net
{
    public static class NetConstants
    {
        public const uint ProtocolMagic = 0x554B4D50u; // "UKMP"
        public const ushort ProtocolVersion = 1;
        public const int DefaultGamePort = 27777;
        public const int DiscoveryPort = 27778;
        public const int HeaderSize = 15;
        public const int FragHeaderSize = 4;
        public const int CrcSize = 4;
        public const int MaxPayloadPerDatagram = 1140;
        public const int MaxFragmentedMessageBytes = 262144;
        public const int MaxDatagramBytes = 1400;
        public const int MaxPlayersDefault = 8;
        public const int MaxReliableInFlight = 256;
        public const double PingIntervalSec = 0.25;
        public const double AckFlushDelaySec = 0.012;
        public const double FragmentTimeoutSec = 15.0;
        public const double DefaultTimeoutSec = 10.0;
        public const double ConnectRetrySec = 0.40;
        public const int MaxConnectAttempts = 20;
    }

    public enum DeliveryChannel : byte
    {
        UnreliableSequenced = 0,
        ReliableOrdered = 1,
        ReliableUnordered = 2,
        Control = 3,
        Unreliable = 4
    }

    public enum ControlOp : byte
    {
        ConnectReq = 1,
        ConnectAccept = 2,
        ConnectReject = 3,
        Disconnect = 4,
        Ping = 5,
        Pong = 6,
        AckOnly = 7,
        LanQuery = 8,
        LanBeacon = 9
    }

    public enum PacketType : byte
    {
        // Session / Lobby (1..19)
        PlayerRoster = 1,
        PlayerJoin = 2,
        PlayerLeave = 3,
        ChatMessage = 4,
        SceneLoadCmd = 5,
        SceneLoadedAck = 6,
        FullStateSnapshot = 7,
        TeleportPlayer = 8,
        PingTest = 9,
        PongTest = 10,
        SessionSettings = 11,
        KickPlayer = 12,
        HostAdminCmd = 13,

        // Player (20..39)
        PlayerPose = 20,
        PlayerAction = 21,
        PlayerVitals = 22,
        PlayerDeath = 23,
        PlayerRevive = 24,
        PlayerAppearance = 25,
        WhiplashState = 26,
        PlatformerState = 27,
        PlayerAvatar = 28,
        WhiplashPullEnemy = 29,
        VoiceData = 30,

        // Combat (40..59)
        WeaponFire = 40,
        CoinSpawn = 41,
        CoinUpdate = 42,
        CoinShoot = 43,
        ProjectileSpawn = 44,
        ProjectileUpdate = 45,
        ProjectileParry = 46,
        ProjectileDestroy = 47,
        ExplosionEvent = 48,
        ZapEvent = 49,
        StyleEvent = 50,
        PvpHit = 51,
        WeaponProjectileEvent = 52,
        PvpParried = 53,
        PvpShotParried = 54,
        PlayerBled = 55,
        WeaponProjectileBatch = 56,

        // Enemies (60..79)
        EnemyBatchSnapshot = 60,
        EnemySpawn = 61,
        EnemyDamageRequest = 62,
        EnemyDamageConfirm = 63,
        EnemyDeath = 64,
        EnemyModifiers = 65,
        BossState = 66,
        EnemyIdolLink = 67,
        EnemyWake = 68,
        EnemyReconcile = 69,

        // World (80..119)
        DoorState = 80,
        ArenaActivate = 81,
        WaveAdvance = 82,
        ObjectActivatorEvent = 83,
        CheckpointActivate = 84,
        CheckpointRespawn = 85,
        ItemState = 86,
        PedestalState = 87,
        BreakableEvent = 88,
        GlassShatter = 89,
        BonusPickup = 90,
        BloodFillerState = 91,
        TramState = 92,
        MapVarSync = 93,
        PortalSync = 94,
        FinalPitEvent = 95,
        StatsSync = 96,
        SecretFound = 97,
        CutsceneSkipVote = 98,
        CutsceneSkipExecute = 99,
        CountdownState = 100,
        HookPointEvent = 101,
        ElevatorState = 102,
        LimboSwitchEvent = 103,
        ActivateNextWaveHpEvent = 104,

        // Modes (120..149)
        CyberGrindWave = 120,
        CyberGrindGrid = 121,
        CyberGrindTrigger = 122,
        SandboxSpawn = 123,
        SandboxModify = 124,
        SandboxDestroy = 125,
        SandboxClear = 126,
        Secret0SWicked = 127,
        Secret1SPuzzle = 128,
        Secret5SFishing = 129,
        Secret7SWash = 130,
        ChessMove = 131,
        ChessControl = 132,
        Secret4SState = 133,

        // Automated 2-window test sync barrier
        TestPeerDone = 149
    }

    public static class SeqMath
    {
        public static short Diff(ushort a, ushort b)
        {
            return (short)(a - b);
        }

        public static bool IsNewer(ushort a, ushort b)
        {
            return (short)(a - b) > 0;
        }

        public static bool IsNewerOrEqual(ushort a, ushort b)
        {
            return (short)(a - b) >= 0;
        }
    }

    public struct NetPeerStats
    {
        public float RttMs;
        public float SmoothedRttMs;
        public float JitterMs;
        public double ClockOffsetSec;
        public float PacketLossPct;
        public long PacketsSent;
        public long PacketsRecv;
        public long Retransmissions;
        public float BytesSentPerSec;
        public float BytesRecvPerSec;
        public int ReliableInFlight;
        public int PendingFragments;
        public long DroppedOutOfOrder;
        public long CrcFailures;
    }

    public sealed class LanServerEntry
    {
        public IPEndPoint EndPoint;
        public int GamePort;
        public string HostName;
        public string SceneName;
        public int Difficulty;
        public int PlayerCount;
        public int MaxPlayers;
        public string BuildTag;
        public float PingMs;
        public double LastSeenTime;

        public string AddressKey => EndPoint != null ? $"{EndPoint.Address}:{GamePort}" : "";
    }
}
