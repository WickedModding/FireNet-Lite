using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ULTRAKILL.Enemy;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Players;
using UltrakillFullMP.Sync.World;
using UnityEngine;

namespace UltrakillFullMP.Sync.Enemies
{
internal struct MpPoseState
{
	public Vector3 Pos;

	public Quaternion Rot;
}

public enum BossOp : byte
{
	FleshPrisonAttack = 1,
	FleshPrisonSpawnDrone = 2,
	FleshPrisonHealStart = 3,
	FleshPrisonForceDronesOff = 4,
	FleshPrisonFirstHeal = 5,
	MinosAttack = 10,
	MinosTeleport = 11,
	MinosEnrage = 12,
	MinosDeath = 13,
	MinosOutroEnd = 14,
	MinosProjectileShoot = 15,
	MinosAirImpact = 16,
	MinosGotParried = 17,
	SisyphusAttack = 20,
	SisyphusTeleport = 21,
	SisyphusEnrage = 22,
	SisyphusDeath = 23,
	SisyphusOutroEnd = 24,
	SisyphusDelayedExplosion = 25,
	SisyphusDropAttack = 26,
	SisyphusGotParried = 27,
	GabrielAttack = 30,
	GabrielTeleport = 31,
	GabrielSecondPhase = 32,
	GabrielEnrage = 33,
	GabrielDeath = 34,
	GabrielJuggleStart = 35,
	GabrielJuggleStop = 36,
	GabrielUnEnrage = 37,
	GabrielSummonedSwords = 38,
	GabrielSpearAction = 39,
	GabrielThrowWeapon = 46,
	GabrielCheckForThrown = 47,
	GabrielOutroEvent = 48,
	V2WeaponSwitch = 40,
	V2PatternSwitch = 41,
	V2Shoot = 42,
	V2Enrage = 43,
	V2BeginEscape = 44,
	V2Die = 45,
	FerrymanPhaseChange = 50,
	MinosBossPhaseChange = 51,
	LeviathanSecondPhase = 52,
	MinosArmAction = 53,
	MinosArmSlamWave = 54,
	MinosBossAttack = 55,
	MinosBossBlackHole = 56,
	MinosBossGotParried = 57,
	MinosBossSpawnParasites = 58,
	MinosBossDeath = 59,
	MinosParasiteAction = 64,
	GeryonAttack = 60,
	GeryonStun = 61,
	GeryonUnstun = 62,
	GeryonDeath = 63,
	PowerAttack = 70,
	PowerTeleport = 71,
	PowerJuggle = 72,
	PowerEnrage = 73,
	PowerDeath = 74,
	MirrorReaperAttack = 80,
	MirrorReaperTeleport = 81,
	MirrorReaperDeath = 82,
	MassIntroStart = 90,
	MassSpawnReal = 91,
	MassToScout = 92,
	MassToBattle = 93,
	MassAttack = 94,
	MassShootSpear = 95,
	MassSpearDeflected = 96,
	MassSpearParried = 97,
	MassSpearHurt = 98,
	MassEnrage = 99,
	MassCrazyReady = 100,
	MassCrazyShoot = 101,
	MassFireProjectile = 102,
	MassWaveImpact = 103,
	MassSpearHitPlayer = 104,
	MassSpearReturn = 105,
	LeviathanHeadAction = 110,
	LeviathanTailAction = 111,
	LeviathanGotParried = 112,
	FerrymanAttack = 113,
	FerrymanLightning = 114,
	FerrymanGotParried = 115,
	FerrymanFakeEvent = 116,
	MinotaurChaseAction = 117,
	MinotaurAttack = 118,
	MinotaurGotParried = 119,
	InsurrectionistAction = 120,
	InsurrectionistGotParried = 121,
	V2Event = 122,
	SwordsmachineAction = 123,
	CerberusAction = 124,
	EarthmoverMortar = 125,
	MindflayerAction = 126,
	MindflayerTeleport = 127,
	GuttermanAction = 128,
	GuttertankAction = 129,
	SentryAction = 130,
	MannequinAction = 131,
	IdolEvent = 132
}

public sealed partial class BossSyncManager
{
	private readonly SessionManager _session;

	private readonly Dictionary<uint, float> _bossActionUntil = new Dictionary<uint, float>();

	private readonly HashSet<uint> _syncedBossSeen = new HashSet<uint>();

	private readonly Dictionary<uint, float> _bossLastSyncedAt = new Dictionary<uint, float>();

	private readonly Dictionary<int, bool> _startedFakeMassFastForward = new Dictionary<int, bool>();

	private static readonly Dictionary<string, GameObject> _gabrielThrownPrefabs = new Dictionary<string, GameObject>();

	internal static bool HostInEnrageTeleport;

	internal static bool HostInSpearHorizontal;

	internal static bool SuppressNextSisyphusTeleport;

	private static readonly MethodInfo M_FpSpawnInsignia = AccessTools.Method(typeof(FleshPrison), "SpawnInsignia");

	private static readonly MethodInfo M_FpHoming = AccessTools.Method(typeof(FleshPrison), "HomingProjectileAttack");

	private static readonly MethodInfo M_FpBlackHole = AccessTools.Method(typeof(FleshPrison), "SpawnBlackHole");

	private static readonly MethodInfo M_FpStartHealing = AccessTools.Method(typeof(FleshPrison), "StartHealing");

	private static readonly AccessTools.FieldRef<FleshPrison, int> F_FpPrevAttack = AccessTools.FieldRefAccess<FleshPrison, int>("previousAttack");

	internal static readonly AccessTools.FieldRef<FleshPrison, bool> F_FpInAction = AccessTools.FieldRefAccess<FleshPrison, bool>("inAction");

	private static readonly AccessTools.FieldRef<FleshPrison, float> F_FpAttackCooldown = AccessTools.FieldRefAccess<FleshPrison, float>("attackCooldown");

	internal static readonly AccessTools.FieldRef<FleshPrison, int> F_FpTimesHealed = AccessTools.FieldRefAccess<FleshPrison, int>("timesHealed");

	internal static readonly AccessTools.FieldRef<FleshPrison, float> F_FpDroneCooldown = AccessTools.FieldRefAccess<FleshPrison, float>("fleshDroneCooldown");

	internal static readonly AccessTools.FieldRef<MinosPrime, bool> F_MpEnraged = AccessTools.FieldRefAccess<MinosPrime, bool>("enraged");

	internal static readonly AccessTools.FieldRef<MinosPrime, MPAttack> F_MpPrevCombo = AccessTools.FieldRefAccess<MinosPrime, MPAttack>("previousCombo");

	internal static readonly AccessTools.FieldRef<MinosPrime, bool> F_MpActivated = AccessTools.FieldRefAccess<MinosPrime, bool>("activated");

	internal static readonly MethodInfo M_MpDropkick = AccessTools.Method(typeof(MinosPrime), "Dropkick");

	internal static readonly MethodInfo M_MpProjectilePunch = AccessTools.Method(typeof(MinosPrime), "ProjectilePunch");

	private static readonly MethodInfo M_MpJump = AccessTools.Method(typeof(MinosPrime), "Jump");

	private static readonly MethodInfo M_MpUppercut = AccessTools.Method(typeof(MinosPrime), "Uppercut");

	internal static readonly MethodInfo M_MpRiderKick = AccessTools.Method(typeof(MinosPrime), "RiderKick");

	internal static readonly MethodInfo M_MpDropAttack = AccessTools.Method(typeof(MinosPrime), "DropAttack");

	private static readonly MethodInfo M_MpDownSwing = AccessTools.Method(typeof(MinosPrime), "DownSwing");

	internal static readonly MethodInfo M_MpRiderKickActivate = AccessTools.Method(typeof(MinosPrime), "RiderKickActivate");

	internal static readonly MethodInfo M_MpDropAttackActivate = AccessTools.Method(typeof(MinosPrime), "DropAttackActivate");

	internal static readonly MethodInfo M_FpChooseAttack = AccessTools.Method(typeof(FleshPrison), "ChooseAttack");

	internal static readonly AccessTools.FieldRef<SisyphusPrime, bool> F_SpEnraged = AccessTools.FieldRefAccess<SisyphusPrime, bool>("enraged");

	internal static readonly AccessTools.FieldRef<SisyphusPrime, bool> F_SpActivated = AccessTools.FieldRefAccess<SisyphusPrime, bool>("activated");

	internal static readonly MethodInfo M_SpChop = AccessTools.Method(typeof(SisyphusPrime), "Chop");

	internal static readonly MethodInfo M_SpClap = AccessTools.Method(typeof(SisyphusPrime), "Clap");

	internal static readonly MethodInfo M_SpAirStomp = AccessTools.Method(typeof(SisyphusPrime), "AirStomp");

	internal static readonly MethodInfo M_SpAirKick = AccessTools.Method(typeof(SisyphusPrime), "AirKick");

	internal static readonly MethodInfo M_SpExplodeAttack = AccessTools.Method(typeof(SisyphusPrime), "ExplodeAttack");

	internal static readonly MethodInfo M_SpDropAttackActivate = AccessTools.Method(typeof(SisyphusPrime), "DropAttackActivate");

	private static readonly AccessTools.FieldRef<GabrielBase, GabrielVoice> F_GabVoice = AccessTools.FieldRefAccess<GabrielBase, GabrielVoice>("voice");

	internal static readonly AccessTools.FieldRef<GabrielBase, GameObject> F_GabCurrentEnrage = AccessTools.FieldRefAccess<GabrielBase, GameObject>("currentEnrageEffect");

	private static readonly AccessTools.FieldRef<GabrielBase, GameObject> F_GabCurrentSwords = AccessTools.FieldRefAccess<GabrielBase, GameObject>("currentSwords");

	private static readonly AccessTools.FieldRef<GabrielBase, GameObject> F_GabCurrentWindup = AccessTools.FieldRefAccess<GabrielBase, GameObject>("currentWindup");

	private static readonly AccessTools.FieldRef<GabrielBase, bool> F_GabDashing = AccessTools.FieldRefAccess<GabrielBase, bool>("dashing");

	internal static readonly AccessTools.FieldRef<GabrielBase, bool> F_GabOverrideRotation = AccessTools.FieldRefAccess<GabrielBase, bool>("overrideRotation");

	private static readonly MethodInfo M_GabSetValues = AccessTools.Method(typeof(GabrielBase), "SetValues");

	internal static readonly MethodInfo M_GabUpdateRbSettings = AccessTools.Method(typeof(GabrielBase), "UpdateRigidbodySettings");

	internal static readonly MethodInfo M_GabUpdateRotation = AccessTools.Method(typeof(GabrielBase), "UpdateRotation");

	private static readonly MethodInfo M_GabJuggleStart = AccessTools.Method(typeof(GabrielBase), "JuggleStart");

	private static readonly MethodInfo M_GabJuggleStop = AccessTools.Method(typeof(GabrielBase), "JuggleStop");

	private static readonly MethodInfo M_GabSpawnSwordsWindup = AccessTools.Method(typeof(GabrielBase), "SpawnSummonedSwordsWindup");

	private static readonly MethodInfo M_GabSpawnSwords = AccessTools.Method(typeof(GabrielBase), "SpawnSummonedSwords");

	internal static readonly AccessTools.FieldRef<Gabriel, int> F_G1SpearAttacks = AccessTools.FieldRefAccess<Gabriel, int>("spearAttacks");

	private static readonly AccessTools.FieldRef<Gabriel, int> F_G1Throws = AccessTools.FieldRefAccess<Gabriel, int>("throws");

	internal static readonly AccessTools.FieldRef<Gabriel, GameObject> F_G1ThrownObject = AccessTools.FieldRefAccess<Gabriel, GameObject>("thrownObject");

	private static readonly AccessTools.FieldRef<Gabriel, SwingCheck2> F_G1RightSwingCheck = AccessTools.FieldRefAccess<Gabriel, SwingCheck2>("rightSwingCheck");

	private static readonly MethodInfo M_G1AxeThrow = AccessTools.Method(typeof(Gabriel), "AxeThrow");

	private static readonly MethodInfo M_G1SpearCombo = AccessTools.Method(typeof(Gabriel), "SpearCombo");

	private static readonly MethodInfo M_G1StingerCombo = AccessTools.Method(typeof(Gabriel), "StingerCombo");

	private static readonly MethodInfo M_G1ZweiDash = AccessTools.Method(typeof(Gabriel), "ZweiDash");

	private static readonly MethodInfo M_G1SpearAttack = AccessTools.Method(typeof(Gabriel), "SpearAttack");

	private static readonly MethodInfo M_G1SpearFlash = AccessTools.Method(typeof(Gabriel), "SpearFlash");

	private static readonly MethodInfo M_G1SpearGo = AccessTools.Method(typeof(Gabriel), "SpearGo");

	private static readonly MethodInfo M_G1SpearThrow = AccessTools.Method(typeof(Gabriel), "SpearThrow");

	private static readonly MethodInfo M_G1ThrowWeapon = AccessTools.Method(typeof(Gabriel), "ThrowWeapon", new Type[1] { typeof(GameObject) });

	private static readonly MethodInfo M_G1CheckForThrown = AccessTools.Method(typeof(Gabriel), "CheckForThrown");

	private static readonly MethodInfo M_G2CombineSwords = AccessTools.Method(typeof(GabrielSecond), "CombineSwords");

	private static readonly MethodInfo M_G2FastComboDash = AccessTools.Method(typeof(GabrielSecond), "FastComboDash");

	private static readonly MethodInfo M_G2BasicCombo = AccessTools.Method(typeof(GabrielSecond), "BasicCombo");

	private static readonly MethodInfo M_G2ThrowCombo = AccessTools.Method(typeof(GabrielSecond), "ThrowCombo");

	private static readonly MethodInfo M_G2FastCombo = AccessTools.Method(typeof(GabrielSecond), "FastCombo");

	private static readonly AccessTools.FieldRef<GabrielOutro, Animator> F_GoutAnim = AccessTools.FieldRefAccess<GabrielOutro, Animator>("anim");

	private static readonly AccessTools.FieldRef<GabrielOutro, Transform> F_GoutTarget = AccessTools.FieldRefAccess<GabrielOutro, Transform>("target");

	private static readonly MethodInfo M_V2SwitchWeapon = AccessTools.Method(typeof(V2), "SwitchWeapon");

	private static readonly MethodInfo M_V2SharedShoot = AccessTools.Method(typeof(V2), "SharedShootWeapon");

	private static readonly AccessTools.FieldRef<V2, EnemySimplifier[]> F_V2Ensims = AccessTools.FieldRefAccess<V2, EnemySimplifier[]>("ensims");

	private static readonly AccessTools.FieldRef<V2, TrailRenderer[]> F_V2WingTrails = AccessTools.FieldRefAccess<V2, TrailRenderer[]>("wingTrails");

	private static readonly MethodInfo M_MinosBossPhase = AccessTools.Method(typeof(MinosBoss), "PhaseChange");

	private static readonly MethodInfo M_LeviathanMainPhase = AccessTools.Method(typeof(LeviathanController), "BeginMainPhase");

	internal static readonly AccessTools.FieldRef<LeviathanController, bool> F_LcTailAddPhase = AccessTools.FieldRefAccess<LeviathanController, bool>("tailAddPhase");

	internal static readonly AccessTools.FieldRef<LeviathanController, bool> F_LcInSubPhase = AccessTools.FieldRefAccess<LeviathanController, bool>("inSubPhase");

	internal static readonly AccessTools.FieldRef<LeviathanController, bool> F_LcTailAttacking = AccessTools.FieldRefAccess<LeviathanController, bool>("tailAttacking");

	internal static readonly AccessTools.FieldRef<LeviathanController, bool> F_LcShaking = AccessTools.FieldRefAccess<LeviathanController, bool>("shaking");

	internal static readonly AccessTools.FieldRef<LeviathanController, Vector3> F_LcDefaultPos = AccessTools.FieldRefAccess<LeviathanController, Vector3>("defaultPosition");

	internal static readonly AccessTools.FieldRef<LeviathanController, Transform> F_LcHeadWeakPoint = AccessTools.FieldRefAccess<LeviathanController, Transform>("headWeakPoint");

	internal static readonly AccessTools.FieldRef<LeviathanController, Transform> F_LcTailWeakPoint = AccessTools.FieldRefAccess<LeviathanController, Transform>("tailWeakPoint");

	private static readonly MethodInfo M_LcGotParried = AccessTools.Method(typeof(LeviathanController), "GotParried");

	internal static readonly AccessTools.FieldRef<LeviathanHead, Animator> F_LhAnim = AccessTools.FieldRefAccess<LeviathanHead, Animator>("anim");

	internal static readonly AccessTools.FieldRef<LeviathanHead, Vector3> F_LhDefaultPos = AccessTools.FieldRefAccess<LeviathanHead, Vector3>("defaultPosition");

	internal static readonly AccessTools.FieldRef<LeviathanHead, Quaternion> F_LhDefaultBodyRot = AccessTools.FieldRefAccess<LeviathanHead, Quaternion>("defaultBodyRotation");

	internal static readonly AccessTools.FieldRef<LeviathanHead, bool> F_LhRotateBody = AccessTools.FieldRefAccess<LeviathanHead, bool>("rotateBody");

	internal static readonly AccessTools.FieldRef<LeviathanHead, bool> F_LhBodyRotOverride = AccessTools.FieldRefAccess<LeviathanHead, bool>("bodyRotationOverride");

	internal static readonly AccessTools.FieldRef<LeviathanHead, Vector3> F_LhBodyRotOverrideTarget = AccessTools.FieldRefAccess<LeviathanHead, Vector3>("bodyRotationOverrideTarget");

	internal static readonly AccessTools.FieldRef<LeviathanHead, float> F_LhBeamTime = AccessTools.FieldRefAccess<LeviathanHead, float>("beamTime");

	internal static readonly AccessTools.FieldRef<LeviathanHead, bool> F_LhPredictPlayer = AccessTools.FieldRefAccess<LeviathanHead, bool>("predictPlayer");

	internal static readonly AccessTools.FieldRef<LeviathanHead, bool> F_LhInAction = AccessTools.FieldRefAccess<LeviathanHead, bool>("inAction");

	private static readonly MethodInfo M_LhResetDefaults = AccessTools.Method(typeof(LeviathanHead), "ResetDefaults");

	private static readonly MethodInfo M_LhAscend = AccessTools.Method(typeof(LeviathanHead), "Ascend");

	private static readonly MethodInfo M_LhDescend = AccessTools.Method(typeof(LeviathanHead), "Descend");

	private static readonly MethodInfo M_LhBite = AccessTools.Method(typeof(LeviathanHead), "Bite");

	private static readonly MethodInfo M_LhProjectileBurst = AccessTools.Method(typeof(LeviathanHead), "ProjectileBurst");

	private static readonly MethodInfo M_LhBeamAttack = AccessTools.Method(typeof(LeviathanHead), "BeamAttack");

	private static readonly MethodInfo M_LhBeamStart = AccessTools.Method(typeof(LeviathanHead), "BeamStart");

	private static readonly MethodInfo M_LhBeamStop = AccessTools.Method(typeof(LeviathanHead), "BeamStop");

	private static readonly AccessTools.FieldRef<LeviathanTail, Animator> F_LtAnim = AccessTools.FieldRefAccess<LeviathanTail, Animator>("anim");

	private static readonly AccessTools.FieldRef<LeviathanTail, AudioSource[]> F_LtSpawnAuds = AccessTools.FieldRefAccess<LeviathanTail, AudioSource[]>("spawnAuds");

	private static readonly AccessTools.FieldRef<LeviathanTail, AudioClip> F_LtSwingHighSound = AccessTools.FieldRefAccess<LeviathanTail, AudioClip>("swingHighSound");

	private static readonly AccessTools.FieldRef<LeviathanTail, AudioClip> F_LtSwingLowSound = AccessTools.FieldRefAccess<LeviathanTail, AudioClip>("swingLowSound");

	private static readonly MethodInfo M_LtGetAnimSpeed = AccessTools.Method(typeof(LeviathanTail), "GetAnimSpeed");

	private static readonly AccessTools.FieldRef<MinosArm, float> F_MaAttackCooldown = AccessTools.FieldRefAccess<MinosArm, float>("attackCooldown");

	private static readonly AccessTools.FieldRef<MinosArm, float> F_MaSpeedState = AccessTools.FieldRefAccess<MinosArm, float>("speedState");

	private static readonly AccessTools.FieldRef<MinosArm, float> F_MaOrigAnimSpeed = AccessTools.FieldRefAccess<MinosArm, float>("originalAnimSpeed");

	private static readonly AccessTools.FieldRef<MinosArm, Animator> F_MaAnim = AccessTools.FieldRefAccess<MinosArm, Animator>("anim");

	internal static readonly AccessTools.FieldRef<MinosArm, bool> F_MaShaking = AccessTools.FieldRefAccess<MinosArm, bool>("shaking");

	private static readonly MethodInfo M_MaSlamDown = AccessTools.Method(typeof(MinosArm), "SlamDown");

	private static readonly MethodInfo M_MaSlamLeft = AccessTools.Method(typeof(MinosArm), "SlamLeft");

	private static readonly MethodInfo M_MaSlamRight = AccessTools.Method(typeof(MinosArm), "SlamRight");

	private static readonly MethodInfo M_MaFlinch = AccessTools.Method(typeof(MinosArm), "Flinch");

	private static readonly AccessTools.FieldRef<MinosBoss, float> F_MbCooldown = AccessTools.FieldRefAccess<MinosBoss, float>("cooldown");

	private static readonly AccessTools.FieldRef<MinosBoss, float> F_MbBhCooldown = AccessTools.FieldRefAccess<MinosBoss, float>("blackHoleCooldown");

	private static readonly AccessTools.FieldRef<MinosBoss, bool> F_MbInAction = AccessTools.FieldRefAccess<MinosBoss, bool>("inAction");

	private static readonly AccessTools.FieldRef<MinosBoss, bool> F_MbInPhaseChange = AccessTools.FieldRefAccess<MinosBoss, bool>("inPhaseChange");

	private static readonly AccessTools.FieldRef<MinosBoss, bool> F_MbAttackingRight = AccessTools.FieldRefAccess<MinosBoss, bool>("attackingRight");

	private static readonly AccessTools.FieldRef<MinosBoss, bool> F_MbAttackingLeft = AccessTools.FieldRefAccess<MinosBoss, bool>("attackingLeft");

	internal static readonly AccessTools.FieldRef<MinosBoss, float> F_MbLowMiddleChance = AccessTools.FieldRefAccess<MinosBoss, float>("lowMiddleChance");

	internal static readonly AccessTools.FieldRef<MinosBoss, bool> F_MbDead = AccessTools.FieldRefAccess<MinosBoss, bool>("dead");

	internal static readonly AccessTools.FieldRef<MinosBoss, Animator> F_MbAnim = AccessTools.FieldRefAccess<MinosBoss, Animator>("anim");

	internal static readonly AccessTools.FieldRef<MinosBoss, BlackHoleProjectile> F_MbCurrentBh = AccessTools.FieldRefAccess<MinosBoss, BlackHoleProjectile>("currentBlackHole");

	private static readonly MethodInfo M_MbSlamRight = AccessTools.Method(typeof(MinosBoss), "SlamRight");

	private static readonly MethodInfo M_MbSlamLeft = AccessTools.Method(typeof(MinosBoss), "SlamLeft");

	private static readonly MethodInfo M_MbSlamMiddle = AccessTools.Method(typeof(MinosBoss), "SlamMiddle");

	private static readonly MethodInfo M_MbBlackHole = AccessTools.Method(typeof(MinosBoss), "BlackHole");

	private static readonly AccessTools.FieldRef<Parasite, float> F_ParCooldown = AccessTools.FieldRefAccess<Parasite, float>("cooldown");

	internal static readonly AccessTools.FieldRef<Parasite, int> F_ParShootType = AccessTools.FieldRefAccess<Parasite, int>("shootType");

	private static readonly AccessTools.FieldRef<Parasite, Animator> F_ParAnim = AccessTools.FieldRefAccess<Parasite, Animator>("anim");

	private static readonly AccessTools.FieldRef<Parasite, GoreZone> F_ParGz = AccessTools.FieldRefAccess<Parasite, GoreZone>("gz");

	private static readonly AccessTools.FieldRef<Parasite, EnemyTarget> F_ParLocalTarget = AccessTools.FieldRefAccess<Parasite, EnemyTarget>("localTarget");

	private static readonly MethodInfo M_ParShoot1 = AccessTools.Method(typeof(Parasite), "Shoot1");

	private static readonly MethodInfo M_ParShoot2 = AccessTools.Method(typeof(Parasite), "Shoot2");

	private static readonly MethodInfo M_GeryonBowUp = AccessTools.Method(typeof(Geryon), "BowUp");

	private static readonly MethodInfo M_GeryonBowForward = AccessTools.Method(typeof(Geryon), "BowForward");

	private static readonly MethodInfo M_GeryonWaveClap = AccessTools.Method(typeof(Geryon), "WaveClap");

	private static readonly MethodInfo M_GeryonPalmProjectiles = AccessTools.Method(typeof(Geryon), "PalmProjectiles");

	private static readonly MethodInfo M_GeryonStun = AccessTools.Method(typeof(Geryon), "Stun");

	private static readonly MethodInfo M_GeryonUnstun = AccessTools.Method(typeof(Geryon), "Unstun");

	private static readonly AccessTools.FieldRef<Geryon, float> F_GeryonHeat = AccessTools.FieldRefAccess<Geryon, float>("currentHeat");

	private static readonly AccessTools.FieldRef<Geryon, float> F_GeryonStunTime = AccessTools.FieldRefAccess<Geryon, float>("stunTime");

	private static readonly AccessTools.FieldRef<Geryon, bool> F_GeryonSecondPhase = AccessTools.FieldRefAccess<Geryon, bool>("secondPhase");

	private static readonly MethodInfo M_MrSwingTriple = AccessTools.Method(typeof(MirrorReaper), "SwingTriple");

	private static readonly MethodInfo M_MrSwingVertical = AccessTools.Method(typeof(MirrorReaper), "SwingVertical");

	private static readonly MethodInfo M_MrSwingSpree = AccessTools.Method(typeof(MirrorReaper), "SwingSpree");

	private static readonly MethodInfo M_MrGroundWave = AccessTools.Method(typeof(MirrorReaper), "GroundWave");

	private static readonly MethodInfo M_MrProjectileBarrage = AccessTools.Method(typeof(MirrorReaper), "ProjectileBarrage");

	private static readonly MethodInfo M_MrTeleportPos = AccessTools.Method(typeof(MirrorReaper), "Teleport", new Type[1] { typeof(Vector3) });

	internal static readonly AccessTools.FieldRef<Mass, Animator> F_MassAnim = AccessTools.FieldRefAccess<Mass, Animator>("anim");

	internal static readonly AccessTools.FieldRef<Mass, bool> F_MassBattleMode = AccessTools.FieldRefAccess<Mass, bool>("battleMode");

	private static readonly AccessTools.FieldRef<Mass, Vector3> F_MassTargetPos = AccessTools.FieldRefAccess<Mass, Vector3>("targetPos");

	private static readonly AccessTools.FieldRef<Mass, bool> F_MassInSemiAction = AccessTools.FieldRefAccess<Mass, bool>("inSemiAction");

	private static readonly AccessTools.FieldRef<Mass, GameObject> F_MassTailSpear = AccessTools.FieldRefAccess<Mass, GameObject>("tailSpear");

	internal static readonly AccessTools.FieldRef<Mass, int> F_MassCrazyPoint = AccessTools.FieldRefAccess<Mass, int>("crazyPoint");

	private static readonly MethodInfo M_MassReadySpear = AccessTools.Method(typeof(Mass), "ReadySpear");

	private static readonly AccessTools.FieldRef<MassSpear, Mass> F_MassSpearMass = AccessTools.FieldRefAccess<MassSpear, Mass>("mass");

	internal static readonly AccessTools.FieldRef<MassSpear, bool> F_MassSpearDeflected = AccessTools.FieldRefAccess<MassSpear, bool>("deflected");

	internal static readonly AccessTools.FieldRef<MassSpear, bool> F_MassSpearReturning = AccessTools.FieldRefAccess<MassSpear, bool>("returning");

	private static readonly AccessTools.FieldRef<MassSpear, Rigidbody> F_MassSpearRb = AccessTools.FieldRefAccess<MassSpear, Rigidbody>("rb");

	private static readonly AccessTools.FieldRef<MassSpear, AudioSource> F_MassSpearAud = AccessTools.FieldRefAccess<MassSpear, AudioSource>("aud");

	private static readonly MethodInfo M_MassSpearReturn = AccessTools.Method(typeof(MassSpear), "Return");

	public int BossEventsReceived { get; private set; }

	public int BossEventsSent { get; private set; }

	public int FleshDronesSynced { get; private set; }

	public int FleshPrisonAttacksSynced { get; private set; }

	public int FleshPrisonFirstHealSynced { get; private set; }

	public int MinosAttacksSynced { get; private set; }

	public int MinosTeleportsSynced { get; private set; }

	public int MinosSnakesSynced { get; private set; }

	public int MinosAirImpactsSynced { get; private set; }

	public int MinosParriesSynced { get; private set; }

	public int MinosOutroSynced { get; private set; }

	public int SisyphusAttacksSynced { get; private set; }

	public int SisyphusTeleportsSynced { get; private set; }

	public int SisyphusExplosionsSynced { get; private set; }

	public int SisyphusAirImpactsSynced { get; private set; }

	public int SisyphusParriesSynced { get; private set; }

	public int SisyphusEnragesSynced { get; private set; }

	public int SisyphusOutroSynced { get; private set; }

	public int GabrielAttacksSynced { get; private set; }

	public int GabrielTeleportsSynced { get; private set; }

	public int GabrielSpearActionsSynced { get; private set; }

	public int GabrielThrowsSynced { get; private set; }

	public int GabrielJugglesSynced { get; private set; }

	public int GabrielEnragesSynced { get; private set; }

	public int GabrielSwordsSynced { get; private set; }

	public int GabrielOutrosSynced { get; private set; }

	public int MinosArmActionsSynced { get; private set; }

	public int MinosArmWavesSynced { get; private set; }

	public int MinosBossAttacksSynced { get; private set; }

	public int MinosBossBlackHolesSynced { get; private set; }

	public int MinosBossParriesSynced { get; private set; }

	public int MinosBossDeathsSynced { get; private set; }

	public int MinosParasiteShotsSynced { get; private set; }

	public int MassEventsReceived { get; private set; }

	public int MassSpearsSynced { get; private set; }

	public int MassSpearDeflectsSynced { get; private set; }

	public int MassSpearStickSynced { get; private set; }

	public int MassExplosivesSynced { get; private set; }

	public int MassHomingsSynced { get; private set; }

	public int MassSwingsSynced { get; private set; }

	public int MassSlamsSynced { get; private set; }

	public int LeviathanPhase2Synced { get; private set; }

	public int LeviathanHeadActionsSynced { get; private set; }

	public int LeviathanTailActionsSynced { get; private set; }

	public int LeviathanParriesSynced { get; private set; }

	public int LeviathanDeathsSynced { get; private set; }

	public int FerrymanAttacksSynced { get; private set; }

	public int FerrymanLightningsSynced { get; private set; }

	public int FerrymanParriesSynced { get; private set; }

	public int FerrymanPhaseChangesSynced { get; private set; }

	public int FerrymanFakeEventsSynced { get; private set; }

	public int MinotaurChaseActionsSynced { get; private set; }

	public int MinotaurAttacksSynced { get; private set; }

	public int MinotaurParriesSynced { get; private set; }

	public int InsurrectionistActionsSynced { get; private set; }

	public int InsurrectionistParriesSynced { get; private set; }

	public int V2EventsSynced { get; private set; }

	public int SwordsmachineActionsSynced { get; private set; }

	public int CerberusActionsSynced { get; private set; }

	public int EarthmoverMortarsSynced { get; private set; }

	public int MindflayerActionsSynced { get; private set; }

	public int GuttermanActionsSynced { get; private set; }

	public int GuttertankActionsSynced { get; private set; }

	public int SentryActionsSynced { get; private set; }

	public int MannequinActionsSynced { get; private set; }

	internal bool TryGetStartedFakeMass(int instanceId, out bool fastForward)
	{
		return _startedFakeMassFastForward.TryGetValue(instanceId, out fastForward);
	}

	public BossSyncManager(SessionManager session)
	{
		_session = session;
		_session.RegisterHandler(PacketType.BossState, OnBossStateReceived);
	}

	public void OnSceneLoaded()
	{
		_bossActionUntil.Clear();
		_syncedBossSeen.Clear();
		_bossLastSyncedAt.Clear();
		_startedFakeMassFastForward.Clear();
		_gabrielThrownPrefabs.Clear();
		HostInEnrageTeleport = false;
		HostInSpearHorizontal = false;
		SuppressNextSisyphusTeleport = false;
		BossEventsReceived = 0;
		BossEventsSent = 0;
		FleshDronesSynced = 0;
		FleshPrisonAttacksSynced = 0;
		FleshPrisonFirstHealSynced = 0;
		MinosAttacksSynced = 0;
		MinosTeleportsSynced = 0;
		MinosSnakesSynced = 0;
		MinosAirImpactsSynced = 0;
		MinosParriesSynced = 0;
		MinosOutroSynced = 0;
		SisyphusAttacksSynced = 0;
		SisyphusTeleportsSynced = 0;
		SisyphusExplosionsSynced = 0;
		SisyphusAirImpactsSynced = 0;
		SisyphusParriesSynced = 0;
		SisyphusEnragesSynced = 0;
		SisyphusOutroSynced = 0;
		GabrielAttacksSynced = 0;
		GabrielTeleportsSynced = 0;
		GabrielSpearActionsSynced = 0;
		GabrielThrowsSynced = 0;
		GabrielJugglesSynced = 0;
		GabrielEnragesSynced = 0;
		GabrielSwordsSynced = 0;
		GabrielOutrosSynced = 0;
		MinosArmActionsSynced = 0;
		MinosArmWavesSynced = 0;
		MinosBossAttacksSynced = 0;
		MinosBossBlackHolesSynced = 0;
		MinosBossParriesSynced = 0;
		MinosBossDeathsSynced = 0;
		MinosParasiteShotsSynced = 0;
		MassEventsReceived = 0;
		MassSpearsSynced = 0;
		MassSpearDeflectsSynced = 0;
		MassSpearStickSynced = 0;
		MassExplosivesSynced = 0;
		MassHomingsSynced = 0;
		MassSwingsSynced = 0;
		MassSlamsSynced = 0;
		LeviathanPhase2Synced = 0;
		LeviathanHeadActionsSynced = 0;
		LeviathanTailActionsSynced = 0;
		LeviathanParriesSynced = 0;
		LeviathanDeathsSynced = 0;
		FerrymanAttacksSynced = 0;
		FerrymanLightningsSynced = 0;
		FerrymanParriesSynced = 0;
		FerrymanPhaseChangesSynced = 0;
		FerrymanFakeEventsSynced = 0;
		MinotaurChaseActionsSynced = 0;
		MinotaurAttacksSynced = 0;
		MinotaurParriesSynced = 0;
		InsurrectionistActionsSynced = 0;
		InsurrectionistParriesSynced = 0;
		V2EventsSynced = 0;
		SwordsmachineActionsSynced = 0;
		CerberusActionsSynced = 0;
		EarthmoverMortarsSynced = 0;
		MindflayerActionsSynced = 0;
		GuttermanActionsSynced = 0;
		GuttertankActionsSynced = 0;
		SentryActionsSynced = 0;
		MannequinActionsSynced = 0;
		ResetFerrymanSceneState();
	}

	public bool IsBossInSyncedAction(uint netId)
	{
		if (_bossActionUntil.TryGetValue(netId, out var value))
		{
			return Time.realtimeSinceStartup < value;
		}
		return false;
	}

	public bool IsBossControlledByHost(EnemyIdentifier eid)
	{
		if (!_session.IsClient || eid == null || MpRuntime.Instance?.Enemies == null)
		{
			return false;
		}
		if (!MpRuntime.Instance.Enemies.ByEid.TryGetValue(eid, out var value))
		{
			return false;
		}
		if (!_syncedBossSeen.Contains(value.NetId))
		{
			return Time.realtimeSinceStartup - value.LastSeenSnapshotTime < 4f;
		}
		return true;
	}

	private uint GetHostBossNetId(Component comp)
	{
		if (comp == null || MpRuntime.Instance?.Enemies == null)
		{
			return 0u;
		}
		EnemyIdentifier component = comp.GetComponent<EnemyIdentifier>();
		if (component == null)
		{
			return 0u;
		}
		return MpRuntime.Instance.Enemies.RegisterOrGetEnemy(component)?.NetId ?? 0;
	}

	private void SendBossState(BossOp op, uint netId, Action<NetWriter> writeExtra = null)
	{
		if (_session.IsHost && !SyncScope.IsApplyingRemote && netId != 0)
		{
			BossEventsSent++;
			_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte((byte)op);
				w.WriteUInt(netId);
				writeExtra?.Invoke(w);
			});
		}
	}


	private byte GetTargetPlayerIdForBoss(uint netId)
	{
		if (netId != 0 && MpRuntime.Instance?.Enemies != null && MpRuntime.Instance.Enemies.ByNetId.TryGetValue(netId, out var value) && value != null && value.TargetPlayerId != byte.MaxValue)
		{
			return value.TargetPlayerId;
		}
		return _session.LocalPlayerId;
	}


	private TargetHandle ResolveTargetHandleForPlayer(byte playerId)
	{
		if (playerId == _session.LocalPlayerId && MonoSingleton<NewMovement>.Instance != null)
		{
			return new TargetHandle(MonoSingleton<NewMovement>.Instance);
		}
		if (MpRuntime.Instance?.Players != null && MpRuntime.Instance.Players.Avatars.TryGetValue(playerId, out var value) && value != null)
		{
			return new TargetHandle(value);
		}
		if (!(MonoSingleton<NewMovement>.Instance != null))
		{
			return null;
		}
		return new TargetHandle(MonoSingleton<NewMovement>.Instance);
	}

	private EnemyTarget ResolveEnemyTargetForPlayer(byte playerId)
	{
		if (playerId == _session.LocalPlayerId)
		{
			return EnemyTarget.TrackPlayer();
		}
		if (MpRuntime.Instance?.Players != null && MpRuntime.Instance.Players.Avatars.TryGetValue(playerId, out var value) && value != null && value.gameObject.activeInHierarchy)
		{
			return value.AsEnemyTarget;
		}
		return EnemyTarget.TrackPlayer();
	}


	private void OnBossStateReceived(byte fromPeer, NetReader r)
	{
		BossOp bossOp = (BossOp)r.ReadByte();
		uint netId = r.ReadUInt();
		EnemySyncManager enemySyncManager = MpRuntime.Instance?.Enemies;
		if (_session.IsHost)
		{
			switch (bossOp)
			{
			case BossOp.MassIntroStart:
			{
				ulong actId = r.ReadULong();
				r.ReadBool();
				FakeMassActivator fakeMassActivator = FindFakeMassActivator(actId);
				if (fakeMassActivator != null && fakeMassActivator.transform.parent != null)
				{
					DoorAndArenaSync.WakeTransformChain(fakeMassActivator.transform.parent);
					fakeMassActivator.gameObject.SetActive(value: true);
					fakeMassActivator.enabled = true;
				}
				return;
			}
			case BossOp.MassSpearDeflected:
			{
				if (enemySyncManager == null)
				{
					break;
				}
				if (enemySyncManager.ByNetId.TryGetValue(netId, out var value) && value?.Eid != null && value.Eid.TryGetComponent<Mass>(out var component) && component.tempSpear != null && component.tempSpear.TryGetComponent<MassSpear>(out var component2) && !F_MassSpearDeflected(component2))
				{
					using (SyncScope.EnterRemote())
					{
						component2.Deflected();
					}
					MassSpearDeflectsSynced++;
					_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
					{
						w.WriteByte(96);
						w.WriteUInt(netId);
					}, fromPeer);
				}
				return;
			}
			}
			EnemyNetState value8;
			LeviathanController component10;
			if (bossOp == BossOp.MassSpearHurt && enemySyncManager != null)
			{
				float dmg = r.ReadFloat();
				if (enemySyncManager.ByNetId.TryGetValue(netId, out var value2) && value2?.Eid != null && value2.Eid.TryGetComponent<Mass>(out var component3) && component3.tempSpear != null && component3.tempSpear.TryGetComponent<MassSpear>(out var component4) && !F_MassSpearDeflected(component4))
				{
					using (SyncScope.EnterRemote())
					{
						component4.GetHurt(dmg);
					}
					_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
					{
						w.WriteByte(98);
						w.WriteUInt(netId);
						w.WriteFloat(dmg);
					}, fromPeer);
				}
			}
			else if (bossOp == BossOp.MassSpearHitPlayer && enemySyncManager != null)
			{
				byte victimId = r.ReadByte();
				if (enemySyncManager.ByNetId.TryGetValue(netId, out var value3) && value3?.Eid != null && value3.Eid.TryGetComponent<Mass>(out var component5))
				{
					using (SyncScope.EnterRemote())
					{
						ApplyRemoteSpearStickToAvatar(component5, victimId);
					}
					_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
					{
						w.WriteByte(104);
						w.WriteUInt(netId);
						w.WriteByte(victimId);
					}, fromPeer);
				}
			}
			else if (bossOp == BossOp.MassSpearReturn && enemySyncManager != null)
			{
				if (enemySyncManager.ByNetId.TryGetValue(netId, out var value4) && value4?.Eid != null && value4.Eid.TryGetComponent<Mass>(out var component6))
				{
					using (SyncScope.EnterRemote())
					{
						ApplyRemoteSpearReturn(component6);
					}
					_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
					{
						w.WriteByte(105);
						w.WriteUInt(netId);
					}, fromPeer);
				}
			}
			else if (bossOp == BossOp.MinosGotParried && enemySyncManager != null)
			{
				if (enemySyncManager.ByNetId.TryGetValue(netId, out var value5) && value5?.Eid != null && !value5.Eid.dead && value5.Eid.TryGetComponent<MinosPrime>(out var component7))
				{
					using (SyncScope.EnterRemote())
					{
						component7.GotParried();
					}
					MinosParriesSynced++;
					_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
					{
						w.WriteByte(17);
						w.WriteUInt(netId);
					}, fromPeer);
				}
			}
			else if (bossOp == BossOp.SisyphusGotParried && enemySyncManager != null)
			{
				if (enemySyncManager.ByNetId.TryGetValue(netId, out var value6) && value6?.Eid != null && !value6.Eid.dead && value6.Eid.TryGetComponent<SisyphusPrime>(out var component8))
				{
					using (SyncScope.EnterRemote())
					{
						component8.GotParried();
					}
					SisyphusParriesSynced++;
					_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
					{
						w.WriteByte(27);
						w.WriteUInt(netId);
					}, fromPeer);
				}
			}
			else if (bossOp == BossOp.MinosBossGotParried && enemySyncManager != null)
			{
				if (!enemySyncManager.ByNetId.TryGetValue(netId, out var value7) || !(value7?.Eid != null) || value7.Eid.dead || !value7.Eid.TryGetComponent<MinosBoss>(out var component9) || !(component9.rightArm != null))
				{
					return;
				}
				using (SyncScope.EnterRemote())
				{
					if (!F_MbAttackingRight(component9) && !F_MbAttackingLeft(component9))
					{
						F_MbAttackingRight(component9) = true;
					}
					component9.GotParried();
				}
				enemySyncManager.BroadcastBossHpConfirm(netId, EnemySyncManager.ReadEnemyHealth(value7.Eid), component9.transform.position);
				MinosBossParriesSynced++;
				_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
				{
					w.WriteByte(57);
					w.WriteUInt(netId);
				}, fromPeer);
			}
			else if (bossOp == BossOp.LeviathanGotParried && enemySyncManager != null && enemySyncManager.ByNetId.TryGetValue(netId, out value8) && value8?.Eid != null && !value8.Eid.dead && value8.Eid.TryGetComponent<LeviathanController>(out component10))
			{
				using (SyncScope.EnterRemote())
				{
					M_LcGotParried?.Invoke(component10, null);
				}
				enemySyncManager.BroadcastBossHpConfirm(netId, EnemySyncManager.ReadEnemyHealth(value8.Eid), component10.transform.position);
				LeviathanParriesSynced++;
				_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
				{
					w.WriteByte(112);
					w.WriteUInt(netId);
				}, fromPeer);
			}
			else if (bossOp == BossOp.FerrymanGotParried && enemySyncManager != null && enemySyncManager.ByNetId.TryGetValue(netId, out EnemyNetState fmSt) && fmSt?.Eid != null && !fmSt.Eid.dead && fmSt.Eid.TryGetComponent<Ferryman>(out Ferryman fmComp))
			{
				using (SyncScope.EnterRemote())
				{
					fmComp.GotParried();
				}
				enemySyncManager.BroadcastBossHpConfirm(netId, EnemySyncManager.ReadEnemyHealth(fmSt.Eid), fmComp.transform.position);
				FerrymanParriesSynced++;
				_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
				{
					w.WriteByte((byte)BossOp.FerrymanGotParried);
					w.WriteUInt(netId);
				}, fromPeer);
			}
			else if (bossOp == BossOp.FerrymanFakeEvent)
			{
				ulong fakeId = r.ReadULong();
				byte fakeSubOp = r.ReadByte();
				ApplyFerrymanFakeEvent(fakeId, fakeSubOp);
				FerrymanFakeEventsSynced++;
				_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
				{
					w.WriteByte((byte)BossOp.FerrymanFakeEvent);
					w.WriteUInt(0u);
					w.WriteULong(fakeId);
					w.WriteByte(fakeSubOp);
				}, fromPeer);
			}
			else if (bossOp == BossOp.MinotaurGotParried && enemySyncManager != null && enemySyncManager.ByNetId.TryGetValue(netId, out EnemyNetState mnSt) && mnSt?.Eid != null && !mnSt.Eid.dead && mnSt.Eid.TryGetComponent<Minotaur>(out Minotaur mnComp))
			{
				byte parrySubOp = r.Remaining > 0 ? r.ReadByte() : (byte)0;
				using (SyncScope.EnterRemote())
				{
					ApplyMinotaurParryLocal(mnComp, parrySubOp);
				}
				enemySyncManager.BroadcastBossHpConfirm(netId, EnemySyncManager.ReadEnemyHealth(mnSt.Eid), mnComp.transform.position);
				MinotaurParriesSynced++;
				_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
				{
					w.WriteByte((byte)BossOp.MinotaurGotParried);
					w.WriteUInt(netId);
					w.WriteByte(parrySubOp);
				}, fromPeer);
			}
			else if (bossOp == BossOp.InsurrectionistGotParried && enemySyncManager != null && enemySyncManager.ByNetId.TryGetValue(netId, out EnemyNetState sySt) && sySt?.Eid != null && !sySt.Eid.dead && sySt.Eid.TryGetComponent<Sisyphus>(out Sisyphus syComp))
			{
				using (SyncScope.EnterRemote())
				{
					syComp.GotParried();
				}
				enemySyncManager.BroadcastBossHpConfirm(netId, EnemySyncManager.ReadEnemyHealth(sySt.Eid), syComp.transform.position);
				InsurrectionistParriesSynced++;
				_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
				{
					w.WriteByte((byte)BossOp.InsurrectionistGotParried);
					w.WriteUInt(netId);
				}, fromPeer);
			}
			else if (bossOp == BossOp.GuttermanAction && enemySyncManager != null && enemySyncManager.ByNetId.TryGetValue(netId, out EnemyNetState gmSt) && gmSt?.Eid != null && !gmSt.Eid.dead && gmSt.Eid.TryGetComponent<Gutterman>(out Gutterman gmComp))
			{
				byte gmSub = r.ReadByte();
				byte gmPid = r.ReadByte();
				byte gmFlags = r.ReadByte();
				if (gmSub == 0 || gmSub == 2)
				{
					using (SyncScope.EnterRemote())
					{
						if (gmSub == 0 && gmComp.hasShield) gmComp.ShieldBreak(player: false, flash: false);
						else if (gmSub == 2) gmComp.GotParried();
					}
					GuttermanActionsSynced++;
					_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
					{
						w.WriteByte((byte)BossOp.GuttermanAction);
						w.WriteUInt(netId);
						w.WriteByte(gmSub);
						w.WriteByte(gmPid);
						w.WriteByte(gmFlags);
					}, fromPeer);
				}
			}
			else if (bossOp == BossOp.GuttertankAction && enemySyncManager != null && enemySyncManager.ByNetId.TryGetValue(netId, out EnemyNetState gtSt) && gtSt?.Eid != null && !gtSt.Eid.dead && gtSt.Eid.TryGetComponent<Guttertank>(out Guttertank gtComp))
			{
				byte gtSub = r.ReadByte();
				byte gtPid = r.ReadByte();
				Vector3 gtVec = r.ReadVector3();
				Quaternion gtRot = r.ReadQuaternionCompact();
				if (gtSub == 5)
				{
					using (SyncScope.EnterRemote())
					{
						M_GtGotParried?.Invoke(gtComp, null);
					}
					GuttertankActionsSynced++;
					_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
					{
						w.WriteByte((byte)BossOp.GuttertankAction);
						w.WriteUInt(netId);
						w.WriteByte(gtSub);
						w.WriteByte(gtPid);
						w.WriteVector3(gtVec);
						w.WriteQuaternionCompact(gtRot);
					}, fromPeer);
				}
			}
			else if (bossOp == BossOp.SentryAction && enemySyncManager != null && enemySyncManager.ByNetId.TryGetValue(netId, out EnemyNetState turSt) && turSt?.Eid != null && !turSt.Eid.dead && turSt.Eid.TryGetComponent<Turret>(out Turret turComp))
			{
				byte turSub = r.ReadByte();
				byte turPid = r.ReadByte();
				byte turFlags = r.ReadByte();
				Quaternion turRot = r.ReadQuaternionCompact();
				if (turSub == 5 || turSub == 6)
				{
					using (SyncScope.EnterRemote())
					{
						if (turSub == 5) turComp.Interrupt();
						else turComp.Unlodge();
					}
					SentryActionsSynced++;
					_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
					{
						w.WriteByte((byte)BossOp.SentryAction);
						w.WriteUInt(netId);
						w.WriteByte(turSub);
						w.WriteByte(turPid);
						w.WriteByte(turFlags);
						w.WriteQuaternionCompact(turRot);
					}, fromPeer);
				}
			}
			else if (bossOp == BossOp.IdolEvent)
			{
				byte idolSub = r.ReadByte();
				ulong idolStableId = r.ReadULong();
				Vector3 idolPos = r.ReadVector3();
				if (idolSub == 0)
				{
					ApplyIdolEvent(netId, 0, idolStableId, idolPos, 0u);
					_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
					{
						w.WriteByte((byte)BossOp.IdolEvent);
						w.WriteUInt(netId);
						w.WriteByte(0);
						w.WriteULong(idolStableId);
						w.WriteVector3(idolPos);
					}, fromPeer);
				}
			}
			return;
		}
		BossEventsReceived++;
		if (enemySyncManager == null)
		{
			return;
		}
		switch (bossOp)
		{
		case BossOp.MassIntroStart:
		{
			ulong actId2 = r.ReadULong();
			bool flag = r.ReadBool();
			MassEventsReceived++;
			FakeMassActivator fakeMassActivator2 = FindFakeMassActivator(actId2);
			if (!(fakeMassActivator2 != null) || !(fakeMassActivator2.transform.parent != null))
			{
				return;
			}
			using (SyncScope.EnterRemote())
			{
				DoorAndArenaSync.WakeTransformChain(fakeMassActivator2.transform.parent);
				MassAnimationReceiver componentInChildren = fakeMassActivator2.transform.parent.GetComponentInChildren<MassAnimationReceiver>(includeInactive: true);
				if (componentInChildren != null)
				{
					_startedFakeMassFastForward[componentInChildren.GetInstanceID()] = flag;
					componentInChildren.gameObject.SetActive(value: true);
					Animator component11 = componentInChildren.GetComponent<Animator>();
					if (component11 != null)
					{
						component11.speed = 1f;
						if (flag)
						{
							component11.Play("Intro", 0, 0.715f);
						}
					}
				}
				if (MonoSingleton<StatueIntroChecker>.Instance != null)
				{
					MonoSingleton<StatueIntroChecker>.Instance.beenSeen = true;
				}
				fakeMassActivator2.enabled = false;
				return;
			}
		}
		case BossOp.MassSpawnReal:
		{
			ulong recId = r.ReadULong();
			MassEventsReceived++;
			EnemyNetState value9;
			GameObject gameObject = ((netId != 0 && enemySyncManager.ByNetId.TryGetValue(netId, out value9) && value9?.Eid != null) ? value9.Eid.gameObject : null);
			MassAnimationReceiver massAnimationReceiver = FindFakeMassReceiver(recId, gameObject);
			if (massAnimationReceiver != null)
			{
				using (SyncScope.EnterRemote())
				{
					if (massAnimationReceiver.transform.parent != null)
					{
						DoorAndArenaSync.WakeTransformChain(massAnimationReceiver.transform.parent);
					}
					massAnimationReceiver.SpawnMass();
					if (massAnimationReceiver.realMass != null)
					{
						EnemyIdentifier componentInChildren2 = massAnimationReceiver.realMass.GetComponentInChildren<EnemyIdentifier>(includeInactive: true);
						if (componentInChildren2 != null && netId != 0)
						{
							enemySyncManager.RegisterOrGetEnemy(componentInChildren2, netId);
						}
					}
				}
				if (netId != 0)
				{
					_syncedBossSeen.Add(netId);
					_bossLastSyncedAt[netId] = Time.realtimeSinceStartup;
				}
			}
			else if (gameObject != null)
			{
				DisableMatchingFakeMass(gameObject);
				EnemySyncManager.WakeEnemy(gameObject.GetComponent<EnemyIdentifier>());
			}
			return;
		}
		case BossOp.GabrielOutroEvent:
		{
			ulong outroId = r.ReadULong();
			byte b = r.ReadByte();
			r.ReadVector3();
			GabrielOutro gabrielOutro = FindGabrielOutro(outroId);
			if (!(gabrielOutro != null))
			{
				return;
			}
			using (SyncScope.EnterRemote())
			{
				if (!gabrielOutro.gameObject.activeInHierarchy)
				{
					DoorAndArenaSync.WakeTransformChain(gabrielOutro.transform);
				}
				if (F_GoutAnim(gabrielOutro) == null)
				{
					F_GoutAnim(gabrielOutro) = gabrielOutro.GetComponent<Animator>();
				}
				if (F_GoutTarget(gabrielOutro) == null && MonoSingleton<NewMovement>.Instance != null)
				{
					F_GoutTarget(gabrielOutro) = MonoSingleton<NewMovement>.Instance.transform;
				}
				switch (b)
				{
				case 0:
					gabrielOutro.CancelInvoke("ToEndAnimation");
					gabrielOutro.ToEndAnimation();
					break;
				case 1:
					gabrielOutro.Disappear();
					break;
				}
			}
			GabrielOutrosSynced++;
			return;
		}
		case BossOp.FerrymanFakeEvent:
		{
			ulong fakeId = r.ReadULong();
			byte fakeSubOp = r.ReadByte();
			ApplyFerrymanFakeEvent(fakeId, fakeSubOp);
			FerrymanFakeEventsSynced++;
			return;
		}
		case BossOp.IdolEvent:
		{
			byte idolSub = r.ReadByte();
			ulong idolStableId = r.ReadULong();
			Vector3 idolPos = r.ReadVector3();
			uint targetNetId = idolSub == 1 && r.Remaining >= 4 ? r.ReadUInt() : 0u;
			ApplyIdolEvent(netId, idolSub, idolStableId, idolPos, targetNetId);
			return;
		}
		}
		_syncedBossSeen.Add(netId);
		float realtimeSinceStartup = Time.realtimeSinceStartup;
		_bossLastSyncedAt[netId] = realtimeSinceStartup;
		_bossActionUntil[netId] = realtimeSinceStartup + 0.65f;
		if (!enemySyncManager.ByNetId.TryGetValue(netId, out var value10) || value10.Eid == null)
		{
			enemySyncManager.QueueMissingEnemyResolve(netId);
			return;
		}
		EnemyIdentifier eid = value10.Eid;
		if (enemySyncManager.IsMarkedDead(netId) && bossOp != BossOp.FleshPrisonForceDronesOff && bossOp != BossOp.FleshPrisonFirstHeal && bossOp != BossOp.MinosDeath && bossOp != BossOp.MinosOutroEnd && bossOp != BossOp.MinosArmAction && bossOp != BossOp.MinosBossDeath && bossOp != BossOp.SisyphusDeath && bossOp != BossOp.SisyphusOutroEnd && bossOp != BossOp.GabrielDeath && bossOp != BossOp.V2Die && bossOp != BossOp.V2Event && bossOp != BossOp.GeryonDeath && bossOp != BossOp.PowerDeath && bossOp != BossOp.MirrorReaperDeath && bossOp != BossOp.LeviathanHeadAction && bossOp != BossOp.MinotaurChaseAction && bossOp != BossOp.MinotaurAttack && bossOp != BossOp.InsurrectionistAction && bossOp != BossOp.MindflayerAction && bossOp != BossOp.GuttermanAction)
		{
			return;
		}
		if (!eid.gameObject.activeInHierarchy && !StablePathId.IsInCheckpointTemplate(eid.transform))
		{
			EnemySyncManager.WakeEnemy(eid);
		}
		using (SyncScope.EnterRemote())
		{
			try
			{
				using (PerfProfiler.EnterExternalGameCall())
				{
					ApplyBossOp(bossOp, eid, value10, r);
				}
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning($"[BossSync] Error applying {bossOp} on #{netId} ({eid.name}): {ex.Message}");
			}
		}
	}


	private void ApplyBossOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
	{
		switch (op)
		{
		case BossOp.FleshPrisonAttack:
		case BossOp.FleshPrisonSpawnDrone:
		case BossOp.FleshPrisonHealStart:
		case BossOp.FleshPrisonForceDronesOff:
		case BossOp.FleshPrisonFirstHeal:
			ApplyFleshPrisonOp(op, eid, st, r);
			break;
		case BossOp.MinosAttack:
		case BossOp.MinosTeleport:
		case BossOp.MinosEnrage:
		case BossOp.MinosDeath:
		case BossOp.MinosOutroEnd:
		case BossOp.MinosProjectileShoot:
		case BossOp.MinosAirImpact:
		case BossOp.MinosGotParried:
			ApplyMinosPrimeOp(op, eid, st, r);
			break;
		case BossOp.SisyphusAttack:
		case BossOp.SisyphusTeleport:
		case BossOp.SisyphusEnrage:
		case BossOp.SisyphusDeath:
		case BossOp.SisyphusOutroEnd:
		case BossOp.SisyphusDelayedExplosion:
		case BossOp.SisyphusDropAttack:
		case BossOp.SisyphusGotParried:
			ApplySisyphusPrimeOp(op, eid, st, r);
			break;
		case BossOp.GabrielAttack:
		case BossOp.GabrielTeleport:
		case BossOp.GabrielSecondPhase:
		case BossOp.GabrielJuggleStart:
		case BossOp.GabrielJuggleStop:
		case BossOp.GabrielEnrage:
		case BossOp.GabrielUnEnrage:
		case BossOp.GabrielSummonedSwords:
		case BossOp.GabrielSpearAction:
		case BossOp.GabrielThrowWeapon:
		case BossOp.GabrielCheckForThrown:
		case BossOp.GabrielDeath:
			ApplyGabrielOp(op, eid, st, r);
			break;
		case BossOp.V2WeaponSwitch:
		case BossOp.V2PatternSwitch:
		case BossOp.V2Shoot:
		case BossOp.V2Enrage:
		case BossOp.V2BeginEscape:
		case BossOp.V2Die:
		case BossOp.V2Event:
			ApplyV2Op(op, eid, st, r);
			break;
		case BossOp.FerrymanPhaseChange:
		case BossOp.FerrymanAttack:
		case BossOp.FerrymanLightning:
		case BossOp.FerrymanGotParried:
			ApplyFerrymanOp(op, eid, st, r);
			break;
		case BossOp.MinotaurChaseAction:
		case BossOp.MinotaurAttack:
		case BossOp.MinotaurGotParried:
			ApplyMinotaurOp(op, eid, st, r);
			break;
		case BossOp.InsurrectionistAction:
		case BossOp.InsurrectionistGotParried:
			ApplyInsurrectionistOp(op, eid, st, r);
			break;
		case BossOp.SwordsmachineAction:
			ApplySwordsmachineOp(op, eid, st, r);
			break;
		case BossOp.CerberusAction:
			ApplyCerberusOp(op, eid, st, r);
			break;
		case BossOp.EarthmoverMortar:
			ApplyEarthmoverOp(op, eid, st, r);
			break;
		case BossOp.MindflayerAction:
		case BossOp.MindflayerTeleport:
			ApplyMindflayerOp(op, eid, st, r);
			break;
		case BossOp.GuttermanAction:
			ApplyGuttermanOp(op, eid, st, r);
			break;
		case BossOp.GuttertankAction:
			ApplyGuttertankOp(op, eid, st, r);
			break;
		case BossOp.SentryAction:
			ApplySentryOp(op, eid, st, r);
			break;
		case BossOp.MannequinAction:
			ApplyMannequinOp(op, eid, st, r);
			break;
		case BossOp.MinosArmAction:
		case BossOp.MinosArmSlamWave:
			ApplyMinosArmOp(op, eid, st, r);
			break;
		case BossOp.MinosBossPhaseChange:
		case BossOp.MinosBossAttack:
		case BossOp.MinosBossBlackHole:
		case BossOp.MinosBossGotParried:
		case BossOp.MinosBossSpawnParasites:
		case BossOp.MinosBossDeath:
		case BossOp.MinosParasiteAction:
			ApplyCorpseMinosOp(op, eid, st, r);
			break;
		case BossOp.LeviathanSecondPhase:
		case BossOp.LeviathanGotParried:
		case BossOp.LeviathanHeadAction:
		case BossOp.LeviathanTailAction:
			ApplyLeviathanOp(op, eid, st, r);
			break;
		case BossOp.GeryonAttack:
		case BossOp.GeryonStun:
		case BossOp.GeryonUnstun:
		case BossOp.GeryonDeath:
			ApplyGeryonOp(op, eid, st, r);
			break;
		case BossOp.PowerAttack:
		case BossOp.PowerTeleport:
		case BossOp.PowerJuggle:
		case BossOp.PowerEnrage:
		case BossOp.PowerDeath:
			ApplyPowerOp(op, eid, st, r);
			break;
		case BossOp.MirrorReaperAttack:
		case BossOp.MirrorReaperTeleport:
		case BossOp.MirrorReaperDeath:
			ApplyMirrorReaperOp(op, eid, st, r);
			break;
		case BossOp.MassToScout:
		case BossOp.MassToBattle:
		case BossOp.MassAttack:
		case BossOp.MassShootSpear:
		case BossOp.MassSpearDeflected:
		case BossOp.MassSpearParried:
		case BossOp.MassSpearHurt:
		case BossOp.MassEnrage:
		case BossOp.MassCrazyReady:
		case BossOp.MassCrazyShoot:
		case BossOp.MassFireProjectile:
		case BossOp.MassWaveImpact:
		case BossOp.MassSpearHitPlayer:
		case BossOp.MassSpearReturn:
			ApplyHideousMassOp(op, eid, st, r);
			break;
		}
	}

	private static void SnapPose(EnemyNetState st, Vector3 pos, Quaternion rot)
	{
		if (!(st?.Eid == null))
		{
			st.Eid.transform.SetPositionAndRotation(pos, rot);
			st.TargetPos = pos;
			st.TargetRot = rot;
			st.HasTargetPose = true;
			st.LastSeenSnapshotTime = Time.realtimeSinceStartup;
			if (st.Rb != null && !st.Rb.isKinematic)
			{
				st.Rb.position = pos;
			}
		}
	}

	internal static bool ShouldBlockClientAi(Component comp)
	{
		if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsClient || comp == null)
		{
			return false;
		}
		return true;
	}
}
}
