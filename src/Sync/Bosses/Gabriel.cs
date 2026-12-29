using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ULTRAKILL.Enemy;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Players;
using UnityEngine;

namespace UltrakillFullMP.Sync.Enemies
{
[HarmonyPatch(typeof(Gabriel), "AxeThrow")]
internal static class Patch_Gabriel_AxeThrow
{
	private static bool Prefix(Gabriel __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Gabriel __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielAttack(__instance, 0);
		}
	}
}

[HarmonyPatch(typeof(Gabriel), "CheckForThrown")]
internal static class Patch_Gabriel_CheckForThrown
{
	private static bool Prefix(Gabriel __instance, out GameObject __state)
	{
		__state = ((__instance != null) ? BossSyncManager.F_G1ThrownObject(__instance) : null);
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Gabriel __instance, bool __runOriginal, GameObject __state)
	{
		if (__runOriginal && __state != null && !__state.activeSelf && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielCheckForThrown(__instance);
		}
	}
}

[HarmonyPatch(typeof(Gabriel), "ChooseAttack")]
internal static class Patch_Gabriel_ChooseAttack
{
	private static bool Prefix(Gabriel __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(Gabriel), "SpearAttack")]
internal static class Patch_Gabriel_SpearAttack
{
	private static bool Prefix(Gabriel __instance, out int __state)
	{
		__state = ((__instance != null) ? BossSyncManager.F_G1SpearAttacks(__instance) : 0);
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Gabriel __instance, bool __runOriginal, int __state)
	{
		if (__runOriginal && __state > 0 && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null && __instance.gabe != null && !__instance.gabe.juggled)
		{
			byte subOp = ((!BossSyncManager.F_GabOverrideRotation(__instance.gabe)) ? ((byte)1) : ((byte)0));
			MpRuntime.Instance.Bosses?.HostGabrielSpearAction(__instance, subOp);
		}
	}
}

[HarmonyPatch(typeof(Gabriel), "SpearCombo")]
internal static class Patch_Gabriel_SpearCombo
{
	private static bool Prefix(Gabriel __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Gabriel __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielAttack(__instance, 1);
		}
	}
}

[HarmonyPatch(typeof(Gabriel), "SpearFlash")]
internal static class Patch_Gabriel_SpearFlash
{
	private static bool Prefix(Gabriel __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Gabriel __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielSpearAction(__instance, 4);
		}
	}
}

[HarmonyPatch(typeof(Gabriel), "SpearGo")]
internal static class Patch_Gabriel_SpearGo
{
	private static bool Prefix(Gabriel __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Gabriel __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielSpearAction(__instance, 2, BossSyncManager.HostInSpearHorizontal);
		}
	}
}

[HarmonyPatch(typeof(Gabriel), "SpearGoHorizontal")]
internal static class Patch_Gabriel_SpearGoHorizontal
{
	private static bool Prefix(Gabriel __instance)
	{
		if (BossSyncManager.ShouldBlockClientAi(__instance))
		{
			return false;
		}
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			BossSyncManager.HostInSpearHorizontal = true;
		}
		return true;
	}

	private static void Postfix()
	{
		BossSyncManager.HostInSpearHorizontal = false;
	}
}

[HarmonyPatch(typeof(Gabriel), "SpearThrow")]
internal static class Patch_Gabriel_SpearThrow
{
	private static bool Prefix(Gabriel __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Gabriel __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielSpearAction(__instance, 3);
		}
	}
}

[HarmonyPatch(typeof(Gabriel), "StingerCombo")]
internal static class Patch_Gabriel_StingerCombo
{
	private static bool Prefix(Gabriel __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Gabriel __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielAttack(__instance, 2);
		}
	}
}

[HarmonyPatch(typeof(Gabriel), "ThrowWeapon")]
internal static class Patch_Gabriel_ThrowWeapon
{
	private static bool Prefix(Gabriel __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Gabriel __instance, bool __runOriginal, GameObject projectile)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && projectile != null)
		{
			MpRuntime.Instance.Bosses?.HostGabrielThrowWeapon(__instance, projectile);
		}
	}
}

[HarmonyPatch(typeof(Gabriel), "ZweiCombo")]
internal static class Patch_Gabriel_ZweiCombo
{
	private static bool Prefix(Gabriel __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Gabriel __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielAttack(__instance, 4);
		}
	}
}

[HarmonyPatch(typeof(Gabriel), "ZweiDash")]
internal static class Patch_Gabriel_ZweiDash
{
	private static bool Prefix(Gabriel __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Gabriel __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielAttack(__instance, 3);
		}
	}
}

[HarmonyPatch(typeof(GabrielBase), "DashAttack")]
internal static class Patch_GabrielBase_DashAttack
{
	private static bool Prefix(GabrielBase __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(GabrielBase), "Death")]
internal static class Patch_GabrielBase_Death
{
	private static bool Prefix(GabrielBase __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(GabrielBase __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielSimple(__instance, BossOp.GabrielDeath);
		}
	}
}

[HarmonyPatch(typeof(GabrielBase), "EnrageNow")]
internal static class Patch_GabrielBase_EnrageNow
{
	private static bool Prefix(GabrielBase __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(GabrielBase __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielSimple(__instance, BossOp.GabrielEnrage);
		}
	}
}

[HarmonyPatch(typeof(GabrielBase), "EnrageTeleport")]
internal static class Patch_GabrielBase_EnrageTeleport
{
	private static bool Prefix(GabrielBase __instance)
	{
		if (BossSyncManager.ShouldBlockClientAi(__instance))
		{
			return false;
		}
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			BossSyncManager.HostInEnrageTeleport = true;
		}
		return true;
	}

	private static void Postfix()
	{
		BossSyncManager.HostInEnrageTeleport = false;
	}
}

[HarmonyPatch(typeof(GabrielBase), "JuggleStart")]
internal static class Patch_GabrielBase_JuggleStart
{
	private static bool Prefix(GabrielBase __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(GabrielBase __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielJuggleStart(__instance);
		}
	}
}

[HarmonyPatch(typeof(GabrielBase), "JuggleStop")]
internal static class Patch_GabrielBase_JuggleStop
{
	private static bool Prefix(GabrielBase __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(GabrielBase __instance, bool __runOriginal, bool enrage)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielJuggleStop(__instance, enrage);
		}
	}
}

[HarmonyPatch(typeof(GabrielBase), "OnTriggerEnter")]
internal static class Patch_GabrielBase_OnTriggerEnter
{
	private static bool Prefix(GabrielBase __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(GabrielBase), "SpawnSummonedSwords")]
internal static class Patch_GabrielBase_SpawnSummonedSwords
{
	private static bool Prefix(GabrielBase __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(GabrielBase __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielSummonedSwords(__instance, 1);
		}
	}
}

[HarmonyPatch(typeof(GabrielBase), "SpawnSummonedSwordsWindup")]
internal static class Patch_GabrielBase_SpawnSummonedSwordsWindup
{
	private static bool Prefix(GabrielBase __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(GabrielBase __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielSummonedSwords(__instance, 0);
		}
	}
}

[HarmonyPatch(typeof(GabrielBase), "Teleport")]
internal static class Patch_GabrielBase_Teleport
{
	private static bool Prefix(GabrielBase __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(GabrielBase), "TeleportTo")]
internal static class Patch_GabrielBase_TeleportTo
{
	private static bool Prefix(GabrielBase __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(GabrielBase __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && !(MpRuntime.Instance == null) && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielTeleport(__instance, BossSyncManager.HostInEnrageTeleport);
		}
	}
}

[HarmonyPatch(typeof(GabrielBase), "UnEnrage")]
internal static class Patch_GabrielBase_UnEnrage
{
	private static bool Prefix(GabrielBase __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(GabrielBase __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielSimple(__instance, BossOp.GabrielUnEnrage);
		}
	}
}

[HarmonyPatch(typeof(GabrielBase), "Update")]
internal static class Patch_GabrielBase_Update
{
	private static bool Prefix(GabrielBase __instance, out bool __state)
	{
		__state = __instance != null && __instance.secondPhase;
		if (BossSyncManager.ShouldBlockClientAi(__instance))
		{
			if (__instance != null)
			{
				BossSyncManager.M_GabUpdateRbSettings?.Invoke(__instance, null);
				if (!__instance.juggled && __instance.eid != null && __instance.eid.target != null)
				{
					BossSyncManager.M_GabUpdateRotation?.Invoke(__instance, null);
				}
			}
			return false;
		}
		return true;
	}

	private static void Postfix(GabrielBase __instance, bool __runOriginal, bool __state)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && !(MpRuntime.Instance == null) && MpRuntime.Instance.Session.IsHost && __instance != null && !__state && __instance.secondPhase)
		{
			MpRuntime.Instance.Bosses?.HostGabrielSimple(__instance, BossOp.GabrielSecondPhase);
		}
	}
}

[HarmonyPatch(typeof(GabrielOutro), "Disappear")]
internal static class Patch_GabrielOutro_Disappear
{
	private static bool Prefix(GabrielOutro __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(GabrielOutro __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielOutro(__instance, 1);
		}
	}
}

[HarmonyPatch(typeof(GabrielOutro), "ToEndAnimation")]
internal static class Patch_GabrielOutro_ToEndAnimation
{
	private static bool Prefix(GabrielOutro __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(GabrielOutro __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielOutro(__instance, 0);
		}
	}
}

[HarmonyPatch(typeof(GabrielSecond), "BasicCombo")]
internal static class Patch_GabrielSecond_BasicCombo
{
	private static bool Prefix(GabrielSecond __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(GabrielSecond __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielAttack(__instance, 12);
		}
	}
}

[HarmonyPatch(typeof(GabrielSecond), "ChooseAttack")]
internal static class Patch_GabrielSecond_ChooseAttack
{
	private static bool Prefix(GabrielSecond __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(GabrielSecond), "CombineSwords")]
internal static class Patch_GabrielSecond_CombineSwords
{
	private static bool Prefix(GabrielSecond __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(GabrielSecond __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielAttack(__instance, 10);
		}
	}
}

[HarmonyPatch(typeof(GabrielSecond), "FastCombo")]
internal static class Patch_GabrielSecond_FastCombo
{
	private static bool Prefix(GabrielSecond __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(GabrielSecond __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielAttack(__instance, 14);
		}
	}
}

[HarmonyPatch(typeof(GabrielSecond), "FastComboDash")]
internal static class Patch_GabrielSecond_FastComboDash
{
	private static bool Prefix(GabrielSecond __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(GabrielSecond __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielAttack(__instance, 11);
		}
	}
}

[HarmonyPatch(typeof(GabrielSecond), "ThrowCombo")]
internal static class Patch_GabrielSecond_ThrowCombo
{
	private static bool Prefix(GabrielSecond __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(GabrielSecond __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGabrielAttack(__instance, 13);
		}
	}
}

    public sealed partial class BossSyncManager
    {
	internal static GameObject FindGabrielThrownPrefab(Gabriel g1, string prefabNameOrSubstr)
	{
		if (!string.IsNullOrEmpty(prefabNameOrSubstr) && _gabrielThrownPrefabs.TryGetValue(prefabNameOrSubstr, out var value) && value != null)
		{
			return value;
		}
		if (g1 != null && g1.gabe != null && g1.gabe.anim != null && g1.gabe.anim.runtimeAnimatorController != null)
		{
			AnimationClip[] animationClips = g1.gabe.anim.runtimeAnimatorController.animationClips;
			foreach (AnimationClip animationClip in animationClips)
			{
				if (animationClip == null)
				{
					continue;
				}
				UnityEngine.AnimationEvent[] events = animationClip.events;
				foreach (UnityEngine.AnimationEvent animationEvent in events)
				{
					if (animationEvent != null && animationEvent.functionName == "ThrowWeapon" && animationEvent.objectReferenceParameter is GameObject gameObject && gameObject != null)
					{
						_gabrielThrownPrefabs[gameObject.name] = gameObject;
					}
				}
			}
		}
		if (!string.IsNullOrEmpty(prefabNameOrSubstr))
		{
			if (_gabrielThrownPrefabs.TryGetValue(prefabNameOrSubstr, out var value2) && value2 != null)
			{
				return value2;
			}
			foreach (KeyValuePair<string, GameObject> gabrielThrownPrefab in _gabrielThrownPrefabs)
			{
				if (gabrielThrownPrefab.Value != null && gabrielThrownPrefab.Key.IndexOf(prefabNameOrSubstr, StringComparison.OrdinalIgnoreCase) >= 0)
				{
					return gabrielThrownPrefab.Value;
				}
			}
			return null;
		}
		foreach (KeyValuePair<string, GameObject> gabrielThrownPrefab2 in _gabrielThrownPrefabs)
		{
			if (gabrielThrownPrefab2.Value != null)
			{
				return gabrielThrownPrefab2.Value;
			}
		}
		return null;
	}

	private static GabrielOutro FindGabrielOutro(ulong outroId)
	{
		GabrielOutro[] array = UnityEngine.Object.FindObjectsOfType<GabrielOutro>(includeInactive: true);
		GabrielOutro gabrielOutro = null;
		GabrielOutro gabrielOutro2 = null;
		foreach (GabrielOutro gabrielOutro3 in array)
		{
			if (!(gabrielOutro3 == null) && !StablePathId.IsInCheckpointTemplate(gabrielOutro3.transform))
			{
				if (outroId != 0L && StablePathId.Compute(gabrielOutro3) == outroId)
				{
					return gabrielOutro3;
				}
				if (gabrielOutro3.gameObject.activeInHierarchy && gabrielOutro == null)
				{
					gabrielOutro = gabrielOutro3;
				}
				if (gabrielOutro2 == null)
				{
					gabrielOutro2 = gabrielOutro3;
				}
			}
		}
		return gabrielOutro ?? gabrielOutro2;
	}

	public void HostGabrielAttack(Component gab, byte attackId)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || gab == null)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(gab);
		if (hostBossNetId != 0)
		{
			byte targetPlayerId = GetTargetPlayerIdForBoss(hostBossNetId);
			Vector3 pos = gab.transform.position;
			Quaternion rot = gab.transform.rotation;
			GabrielAttacksSynced++;
			SendBossState(BossOp.GabrielAttack, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteByte(attackId);
				w.WriteByte(targetPlayerId);
				w.WriteVector3(pos);
				w.WriteQuaternionCompact(rot);
			});
		}
	}

	public void HostGabrielTeleport(GabrielBase gab, bool pauseAnim)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || gab == null)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(gab);
		if (hostBossNetId != 0)
		{
			Vector3 pos = gab.transform.position;
			Quaternion rot = gab.transform.rotation;
			GabrielTeleportsSynced++;
			SendBossState(BossOp.GabrielTeleport, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteVector3(pos);
				w.WriteQuaternionCompact(rot);
				w.WriteBool(pauseAnim);
			});
		}
	}

	public void HostGabrielSimple(GabrielBase gab, BossOp op)
	{
		if (_session.IsHost && !SyncScope.IsApplyingRemote && !(gab == null))
		{
			if (op == BossOp.GabrielEnrage)
			{
				GabrielEnragesSynced++;
			}
			SendBossState(op, GetHostBossNetId(gab));
		}
	}

	public void HostGabrielJuggleStart(GabrielBase gab)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || gab == null)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(gab);
		if (hostBossNetId != 0)
		{
			bool isP2 = gab.secondPhase;
			Vector3 pos = gab.transform.position;
			Quaternion rot = gab.transform.rotation;
			GabrielJugglesSynced++;
			SendBossState(BossOp.GabrielJuggleStart, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteBool(isP2);
				w.WriteVector3(pos);
				w.WriteQuaternionCompact(rot);
			});
		}
	}

	public void HostGabrielJuggleStop(GabrielBase gab, bool enrage)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || gab == null)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(gab);
		if (hostBossNetId != 0)
		{
			Vector3 pos = gab.transform.position;
			Quaternion rot = gab.transform.rotation;
			GabrielJugglesSynced++;
			SendBossState(BossOp.GabrielJuggleStop, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteBool(enrage);
				w.WriteVector3(pos);
				w.WriteQuaternionCompact(rot);
			});
		}
	}

	public void HostGabrielSummonedSwords(GabrielBase gab, byte subOp)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || gab == null)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(gab);
		if (hostBossNetId != 0)
		{
			byte targetPlayerId = GetTargetPlayerIdForBoss(hostBossNetId);
			if (subOp == 1)
			{
				GabrielSwordsSynced++;
			}
			SendBossState(BossOp.GabrielSummonedSwords, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteByte(subOp);
				w.WriteByte(targetPlayerId);
			});
		}
	}

	public void HostGabrielSpearAction(Gabriel g1, byte subOp, bool isHorizontal = false)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || g1 == null)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(g1);
		if (hostBossNetId != 0)
		{
			byte targetPlayerId = GetTargetPlayerIdForBoss(hostBossNetId);
			Vector3 pos = g1.transform.position;
			Quaternion rot = g1.transform.rotation;
			GabrielSpearActionsSynced++;
			SendBossState(BossOp.GabrielSpearAction, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteByte(subOp);
				w.WriteBool(isHorizontal);
				w.WriteByte(targetPlayerId);
				w.WriteVector3(pos);
				w.WriteQuaternionCompact(rot);
			});
		}
	}

	public void HostGabrielThrowWeapon(Gabriel g1, GameObject projectile)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || g1 == null || projectile == null)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(g1);
		if (hostBossNetId != 0)
		{
			_gabrielThrownPrefabs[projectile.name] = projectile;
			byte targetPlayerId = GetTargetPlayerIdForBoss(hostBossNetId);
			Vector3 pos = g1.transform.position;
			Quaternion rot = g1.transform.rotation;
			GabrielThrowsSynced++;
			SendBossState(BossOp.GabrielThrowWeapon, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteString(projectile.name);
				w.WriteByte(targetPlayerId);
				w.WriteVector3(pos);
				w.WriteQuaternionCompact(rot);
			});
		}
	}

	public void HostGabrielCheckForThrown(Gabriel g1)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || g1 == null)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(g1);
		if (hostBossNetId != 0)
		{
			byte targetPlayerId = GetTargetPlayerIdForBoss(hostBossNetId);
			Vector3 pos = g1.transform.position;
			Quaternion rot = g1.transform.rotation;
			GabrielThrowsSynced++;
			SendBossState(BossOp.GabrielCheckForThrown, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteByte(targetPlayerId);
				w.WriteVector3(pos);
				w.WriteQuaternionCompact(rot);
			});
		}
	}

	public void HostGabrielOutro(GabrielOutro go, byte subOp)
	{
		if (_session.IsHost && !SyncScope.IsApplyingRemote && !(go == null))
		{
			ulong outroId = StablePathId.Compute(go);
			Vector3 pos = go.transform.position;
			GabrielOutrosSynced++;
			BossEventsSent++;
			_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(48);
				w.WriteUInt(0u);
				w.WriteULong(outroId);
				w.WriteByte(subOp);
				w.WriteVector3(pos);
			});
		}
	}


        private void ApplyGabrielOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            switch (op)
            {
		case BossOp.GabrielAttack:
		{
			byte b6 = r.ReadByte();
			byte playerId4 = r.ReadByte();
			Vector3 pos = r.ReadVector3();
			Quaternion rot2 = r.ReadQuaternionCompact();
			if (eid.dead)
			{
				break;
			}
			GabrielBase component14 = eid.GetComponent<GabrielBase>();
			if (component14 != null)
			{
				M_GabSetValues?.Invoke(component14, null);
			}
			eid.target = ResolveEnemyTargetForPlayer(playerId4);
			SnapPose(st, pos, rot2);
			if (b6 < 10)
			{
				Gabriel component15 = eid.GetComponent<Gabriel>();
				if (component15 == null)
				{
					break;
				}
				switch (b6)
				{
				case 0:
					M_G1AxeThrow?.Invoke(component15, null);
					break;
				case 1:
					M_G1SpearCombo?.Invoke(component15, null);
					break;
				case 2:
					M_G1StingerCombo?.Invoke(component15, null);
					break;
				case 3:
					M_G1ZweiDash?.Invoke(component15, null);
					break;
				case 4:
					if (component14 != null)
					{
						F_GabDashing(component14) = false;
					}
					component15.ZweiCombo();
					break;
				}
			}
			else
			{
				GabrielSecond component16 = eid.GetComponent<GabrielSecond>();
				if (component16 == null)
				{
					break;
				}
				switch (b6)
				{
				case 10:
					M_G2CombineSwords?.Invoke(component16, null);
					break;
				case 11:
					M_G2FastComboDash?.Invoke(component16, null);
					break;
				case 12:
					M_G2BasicCombo?.Invoke(component16, null);
					break;
				case 13:
					M_G2ThrowCombo?.Invoke(component16, null);
					break;
				case 14:
					if (component14 != null)
					{
						F_GabDashing(component14) = false;
					}
					M_G2FastCombo?.Invoke(component16, null);
					break;
				}
			}
			GabrielAttacksSynced++;
			break;
		}
		case BossOp.GabrielTeleport:
		{
			Vector3 vector18 = r.ReadVector3();
			Quaternion rot16 = r.ReadQuaternionCompact();
			bool flag16 = r.ReadBool();
			GabrielBase component67 = eid.GetComponent<GabrielBase>();
			if (!(component67 == null) && !eid.dead)
			{
				M_GabSetValues?.Invoke(component67, null);
				component67.TeleportTo(vector18);
				SnapPose(st, vector18, rot16);
				if (flag16 && component67.anim != null)
				{
					component67.anim.speed = 0f;
					component67.CancelInvoke("ResetAnimSpeed");
					component67.Invoke("ResetAnimSpeed", 0.25f / Mathf.Max(0.1f, eid.totalSpeedModifier));
				}
				GabrielTeleportsSynced++;
			}
			break;
		}
		case BossOp.GabrielSecondPhase:
		{
			GabrielBase component51 = eid.GetComponent<GabrielBase>();
			if (component51 != null && !component51.secondPhase)
			{
				component51.secondPhase = true;
				GabrielVoice gabrielVoice2 = F_GabVoice(component51);
				if (gabrielVoice2 != null)
				{
					gabrielVoice2.secondPhase = true;
				}
				component51.onSecondPhaseStart?.Invoke();
			}
			break;
		}
		case BossOp.GabrielJuggleStart:
		{
			bool secondPhase = r.ReadBool();
			Vector3 pos4 = r.ReadVector3();
			Quaternion rot6 = r.ReadQuaternionCompact();
			GabrielBase component28 = eid.GetComponent<GabrielBase>();
			if (!(component28 == null) && !eid.dead)
			{
				M_GabSetValues?.Invoke(component28, null);
				component28.secondPhase = secondPhase;
				GabrielVoice gabrielVoice = F_GabVoice(component28);
				if (gabrielVoice != null)
				{
					gabrielVoice.secondPhase = secondPhase;
				}
				SnapPose(st, pos4, rot6);
				if (!component28.juggled)
				{
					M_GabJuggleStart?.Invoke(component28, null);
				}
				GabrielJugglesSynced++;
			}
			break;
		}
		case BossOp.GabrielJuggleStop:
		{
			bool flag17 = r.ReadBool();
			Vector3 pos13 = r.ReadVector3();
			Quaternion rot18 = r.ReadQuaternionCompact();
			GabrielBase component70 = eid.GetComponent<GabrielBase>();
			if (!(component70 == null) && !eid.dead)
			{
				M_GabSetValues?.Invoke(component70, null);
				SnapPose(st, pos13, rot18);
				if (component70.juggled)
				{
					M_GabJuggleStop?.Invoke(component70, new object[1] { flag17 });
				}
				GabrielJugglesSynced++;
			}
			break;
		}
		case BossOp.GabrielEnrage:
		{
			GabrielBase component56 = eid.GetComponent<GabrielBase>();
			if (component56 != null)
			{
				M_GabSetValues?.Invoke(component56, null);
				if (F_GabCurrentEnrage(component56) == null)
				{
					component56.EnrageNow();
				}
				GabrielEnragesSynced++;
			}
			break;
		}
		case BossOp.GabrielUnEnrage:
		{
			GabrielBase component43 = eid.GetComponent<GabrielBase>();
			if (component43 != null)
			{
				M_GabSetValues?.Invoke(component43, null);
				if (F_GabCurrentEnrage(component43) != null || component43.enraged)
				{
					component43.UnEnrage();
				}
			}
			break;
		}
		case BossOp.GabrielSummonedSwords:
		{
			byte b3 = r.ReadByte();
			byte playerId3 = r.ReadByte();
			GabrielBase component6 = eid.GetComponent<GabrielBase>();
			if (!(component6 == null) && !eid.dead)
			{
				M_GabSetValues?.Invoke(component6, null);
				if (b3 == 0 && F_GabCurrentWindup(component6) == null)
				{
					M_GabSpawnSwordsWindup?.Invoke(component6, null);
				}
				else if (b3 == 1 && F_GabCurrentSwords(component6) == null)
				{
					eid.target = ResolveEnemyTargetForPlayer(playerId3);
					M_GabSpawnSwords?.Invoke(component6, null);
					GabrielSwordsSynced++;
				}
			}
			break;
		}
		case BossOp.GabrielSpearAction:
		{
			byte b18 = r.ReadByte();
			bool flag18 = r.ReadBool();
			byte playerId10 = r.ReadByte();
			Vector3 pos14 = r.ReadVector3();
			Quaternion rot19 = r.ReadQuaternionCompact();
			GabrielBase component76 = eid.GetComponent<GabrielBase>();
			Gabriel component77 = eid.GetComponent<Gabriel>();
			if (component76 == null || component77 == null || eid.dead)
			{
				break;
			}
			M_GabSetValues?.Invoke(component76, null);
			eid.target = ResolveEnemyTargetForPlayer(playerId10);
			SnapPose(st, pos14, rot19);
			switch (b18)
			{
			case 0:
				component76.spearing = true;
				component76.goForward = false;
				component76.LookAtTarget();
				component76.anim?.Play("SpearDown");
				break;
			case 1:
				component76.spearing = true;
				component76.goForward = false;
				component76.FollowTarget();
				component76.anim?.Play("SpearStinger");
				break;
			case 2:
				if (flag18)
				{
					component76.LookAtTarget();
				}
				if (F_G1RightSwingCheck(component77) != null)
				{
					M_G1SpearGo?.Invoke(component77, null);
				}
				break;
			case 3:
				component76.spearing = false;
				component77.DamageStopRight(0);
				component76.FollowTarget();
				component76.anim?.Play("SpearThrow");
				break;
			case 4:
				M_G1SpearFlash?.Invoke(component77, null);
				break;
			}
			GabrielSpearActionsSynced++;
			break;
		}
		case BossOp.GabrielThrowWeapon:
		{
			string prefabNameOrSubstr = r.ReadString();
			byte playerId8 = r.ReadByte();
			Vector3 pos9 = r.ReadVector3();
			Quaternion rot13 = r.ReadQuaternionCompact();
			GabrielBase component47 = eid.GetComponent<GabrielBase>();
			Gabriel component48 = eid.GetComponent<Gabriel>();
			if (!(component47 == null) && !(component48 == null) && !eid.dead)
			{
				M_GabSetValues?.Invoke(component47, null);
				SnapPose(st, pos9, rot13);
				eid.target = ResolveEnemyTargetForPlayer(playerId8);
				GameObject gameObject4 = FindGabrielThrownPrefab(component48, prefabNameOrSubstr);
				if (gameObject4 != null)
				{
					F_G1Throws(component48) = 0;
					M_G1ThrowWeapon?.Invoke(component48, new object[1] { gameObject4 });
					GabrielThrowsSynced++;
				}
			}
			break;
		}
		case BossOp.GabrielCheckForThrown:
		{
			byte playerId6 = r.ReadByte();
			Vector3 pos3 = r.ReadVector3();
			Quaternion rot5 = r.ReadQuaternionCompact();
			GabrielBase component22 = eid.GetComponent<GabrielBase>();
			Gabriel component23 = eid.GetComponent<Gabriel>();
			if (!(component22 == null) && !(component23 == null) && !eid.dead)
			{
				M_GabSetValues?.Invoke(component22, null);
				SnapPose(st, pos3, rot5);
				eid.target = ResolveEnemyTargetForPlayer(playerId6);
				GameObject gameObject3 = F_G1ThrownObject(component23);
				if (gameObject3 != null)
				{
					gameObject3.SetActive(value: false);
					UnityEngine.Object.Destroy(gameObject3);
				}
				if (component22.anim != null)
				{
					component22.anim.speed = 0f;
					component22.CancelInvoke("ResetAnimSpeed");
					component22.Invoke("ResetAnimSpeed", 0.25f / Mathf.Max(0.1f, eid.totalSpeedModifier));
					component22.anim.Play("ZweiCombo", -1, 0.5f);
				}
				GabrielThrowsSynced++;
			}
			break;
		}
		case BossOp.GabrielDeath:
		{
			GabrielBase component13 = eid.GetComponent<GabrielBase>();
			if (component13 != null)
			{
				component13.Death();
			}
			break;
		}
            }
        }
    }
}
