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
[HarmonyPatch(typeof(FakeMassActivator), "OnEnable")]
internal static class Patch_FakeMassActivator_OnEnable
{
	private static bool Prefix(FakeMassActivator __instance, out bool __state)
	{
		StatueIntroChecker instance = MonoSingleton<StatueIntroChecker>.Instance;
		__state = instance != null && instance.beenSeen;
		if (MpRuntime.Instance != null && MpRuntime.Instance.Session.IsClient && __instance != null)
		{
			if (!SyncScope.IsApplyingRemote)
			{
				MpRuntime.Instance.Bosses?.SendMassIntroStart(__instance, fastForward: false);
			}
			return false;
		}
		return true;
	}

	private static void Postfix(FakeMassActivator __instance, bool __runOriginal, bool __state)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.SendMassIntroStart(__instance, __state);
		}
	}
}

[HarmonyPatch(typeof(Mass), "BattleSlam")]
internal static class Patch_Mass_BattleSlam
{
	private static void Postfix(Mass __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMassAttack(__instance, 3);
		}
	}
}

[HarmonyPatch(typeof(Mass), "ChooseAction")]
internal static class Patch_Mass_ChooseAction
{
	private static bool Prefix(Mass __instance, out bool __state)
	{
		if (BossSyncManager.ShouldBlockClientAi(__instance))
		{
			__state = false;
			return false;
		}
		Animator animator = ((__instance != null) ? BossSyncManager.F_MassAnim(__instance) : null);
		__state = animator != null && animator.GetBool("Crazy");
		return true;
	}

	private static void Postfix(Mass __instance, bool __runOriginal, bool __state)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && !(MpRuntime.Instance == null) && MpRuntime.Instance.Session.IsHost && !(__instance == null))
		{
			Animator animator = BossSyncManager.F_MassAnim(__instance);
			if (!__state && animator != null && animator.GetBool("Crazy"))
			{
				MpRuntime.Instance.Bosses?.HostMassAttack(__instance, 5);
			}
		}
	}
}

[HarmonyPatch(typeof(Mass), "CrazyReady")]
internal static class Patch_Mass_CrazyReady
{
	private static bool Prefix(Mass __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Mass __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMassSimple(__instance, BossOp.MassCrazyReady);
		}
	}
}

[HarmonyPatch(typeof(Mass), "CrazyShoot")]
internal static class Patch_Mass_CrazyShoot
{
	private static bool Prefix(Mass __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(Mass), "Enrage")]
internal static class Patch_Mass_Enrage
{
	private static bool Prefix(Mass __instance)
	{
		if (!(__instance == null))
		{
			return __instance.currentEnrageEffect == null;
		}
		return true;
	}

	private static void Postfix(Mass __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMassSimple(__instance, BossOp.MassEnrage);
		}
	}
}

[HarmonyPatch(typeof(Mass), "ExplosiveAttack")]
internal static class Patch_Mass_ExplosiveAttack
{
	private static void Postfix(Mass __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMassAttack(__instance, 1);
		}
	}
}

[HarmonyPatch(typeof(Mass), "HomingAttack")]
internal static class Patch_Mass_HomingAttack
{
	private static void Postfix(Mass __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMassAttack(__instance, 0);
		}
	}
}

[HarmonyPatch(typeof(Mass), "ReadySpear")]
internal static class Patch_Mass_ReadySpear
{
	private static void Postfix(Mass __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMassAttack(__instance, 4);
		}
	}
}

[HarmonyPatch(typeof(Mass), "ShootExplosive")]
internal static class Patch_Mass_ShootExplosive
{
	private static bool Prefix(Mass __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Mass __instance, bool __runOriginal, int arm)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null && !__instance.dead)
		{
			MpRuntime.Instance.Bosses?.HostMassFireProjectile(__instance, isHoming: false, arm);
		}
	}
}

[HarmonyPatch(typeof(Mass), "ShootHoming")]
internal static class Patch_Mass_ShootHoming
{
	private static bool Prefix(Mass __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Mass __instance, bool __runOriginal, int arm)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null && !__instance.dead)
		{
			MpRuntime.Instance.Bosses?.HostMassFireProjectile(__instance, isHoming: true, arm);
		}
	}
}

[HarmonyPatch(typeof(Mass), "ShootSpear")]
internal static class Patch_Mass_ShootSpear
{
	private static bool Prefix(Mass __instance)
	{
		if (BossSyncManager.ShouldBlockClientAi(__instance))
		{
			return false;
		}
		BossSyncManager.EnsureMassTailSpear(__instance);
		return true;
	}

	private static void Postfix(Mass __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null && __instance.tempSpear != null)
		{
			MpRuntime.Instance.Bosses?.HostMassShootSpear(__instance);
		}
	}
}

[HarmonyPatch(typeof(Mass), "SlamImpact")]
internal static class Patch_Mass_SlamImpact
{
	private static bool Prefix(Mass __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Mass __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null && !__instance.dead)
		{
			MpRuntime.Instance.Bosses?.HostMassWaveImpact(__instance, isSwing: false);
		}
	}
}

[HarmonyPatch(typeof(Mass), "SpearParried")]
internal static class Patch_Mass_SpearParried
{
	private static void Postfix(Mass __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMassSimple(__instance, BossOp.MassSpearParried);
		}
	}
}

[HarmonyPatch(typeof(Mass), "SwingAttack")]
internal static class Patch_Mass_SwingAttack
{
	private static void Postfix(Mass __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMassAttack(__instance, 2);
		}
	}
}

[HarmonyPatch(typeof(Mass), "SwingEnd")]
internal static class Patch_Mass_SwingEnd
{
	private static bool Prefix(Mass __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Mass __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null && !__instance.dead)
		{
			MpRuntime.Instance.Bosses?.HostMassWaveImpact(__instance, isSwing: true);
		}
	}
}

[HarmonyPatch(typeof(Mass), "ToBattle")]
internal static class Patch_Mass_ToBattle
{
	private static bool Prefix(Mass __instance, out bool __state)
	{
		if (BossSyncManager.ShouldBlockClientAi(__instance))
		{
			__state = false;
			return false;
		}
		__state = __instance != null && BossSyncManager.F_MassBattleMode(__instance);
		return true;
	}

	private static void Postfix(Mass __instance, bool __runOriginal, bool __state)
	{
		if (__runOriginal && !__state && __instance != null && BossSyncManager.F_MassBattleMode(__instance) && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMassToBattle(__instance);
		}
	}
}

[HarmonyPatch(typeof(Mass), "ToScout")]
internal static class Patch_Mass_ToScout
{
	private static bool Prefix(Mass __instance, out bool __state)
	{
		if (BossSyncManager.ShouldBlockClientAi(__instance))
		{
			__state = false;
			return false;
		}
		__state = __instance != null && BossSyncManager.F_MassBattleMode(__instance);
		return true;
	}

	private static void Postfix(Mass __instance, bool __runOriginal, bool __state)
	{
		if (__runOriginal && __state && __instance != null && !BossSyncManager.F_MassBattleMode(__instance) && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMassToScout(__instance);
		}
	}
}

[HarmonyPatch(typeof(MassAnimationReceiver), "SpawnMass")]
internal static class Patch_MassAnimationReceiver_SpawnMass
{
	private static bool Prefix(MassAnimationReceiver __instance)
	{
		if (__instance != null && __instance.fakeMass && BossSyncManager.ShouldBlockClientAi(__instance))
		{
			return false;
		}
		return true;
	}

	private static void Postfix(MassAnimationReceiver __instance, bool __runOriginal)
	{
		if (__runOriginal && __instance != null && __instance.fakeMass && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMassSpawnReal(__instance);
		}
	}
}

[HarmonyPatch(typeof(MassAnimationReceiver), "Start")]
internal static class Patch_MassAnimationReceiver_Start
{
	private static void Postfix(MassAnimationReceiver __instance)
	{
		if (MpRuntime.Instance?.Bosses == null || __instance == null || !__instance.fakeMass || !MpRuntime.Instance.Bosses.TryGetStartedFakeMass(__instance.GetInstanceID(), out var fastForward))
		{
			return;
		}
		Animator component = __instance.GetComponent<Animator>();
		if (component != null)
		{
			component.speed = 1f;
			if (fastForward)
			{
				component.Play("Intro", 0, 0.715f);
			}
		}
	}
}

[HarmonyPatch(typeof(MassSpear), "Deflected")]
internal static class Patch_MassSpear_Deflected
{
	private static void Prefix(MassSpear __instance, out bool __state)
	{
		__state = __instance == null || BossSyncManager.F_MassSpearDeflected(__instance);
	}

	private static void Postfix(MassSpear __instance, bool __state)
	{
		if (!__state && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected && __instance != null)
		{
			MpRuntime.Instance.Bosses?.SendMassSpearDeflected(__instance);
		}
	}
}

[HarmonyPatch(typeof(MassSpear), "DelayedPlayerCheck")]
internal static class Patch_MassSpear_DelayedPlayerCheck
{
	private static void Prefix(MassSpear __instance, out bool __state)
	{
		__state = __instance != null && __instance.hitPlayer;
	}

	private static void Postfix(MassSpear __instance, bool __state)
	{
		if (!__state && __instance != null && __instance.hitPlayer && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
		{
			MpRuntime.Instance.Bosses?.SendMassSpearHitPlayer(__instance);
		}
	}
}

[HarmonyPatch(typeof(MassSpear), "GetHurt")]
internal static class Patch_MassSpear_GetHurt
{
	private static void Postfix(MassSpear __instance, float damage)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected && __instance != null)
		{
			MpRuntime.Instance.Bosses?.SendMassSpearHurt(__instance, damage);
		}
	}
}

[HarmonyPatch(typeof(MassSpear), "Return")]
internal static class Patch_MassSpear_Return
{
	private static void Prefix(MassSpear __instance, out bool __state)
	{
		__state = __instance == null || BossSyncManager.F_MassSpearReturning(__instance);
	}

	private static void Postfix(MassSpear __instance, bool __state)
	{
		if (!__state && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected && __instance != null && (MpRuntime.Instance.Session.IsHost || __instance.hitPlayer))
		{
			MpRuntime.Instance.Bosses?.SendMassSpearReturn(__instance);
		}
	}
}

    public sealed partial class BossSyncManager
    {
	internal static void EnsureMassTailSpear(Mass m)
	{
		if (m != null && F_MassTailSpear(m) == null && m.tailEnd != null && m.tailEnd.childCount > 1)
		{
			F_MassTailSpear(m) = m.tailEnd.GetChild(1).gameObject;
		}
	}

	internal static void SetMassTargetPos(Mass m, Vector3 pos)
	{
		if (m != null)
		{
			F_MassTargetPos(m) = pos;
		}
	}

	internal static void DisableMatchingFakeMass(GameObject realMassGo)
	{
		if (realMassGo == null)
		{
			return;
		}
		MassAnimationReceiver[] array = UnityEngine.Object.FindObjectsOfType<MassAnimationReceiver>(includeInactive: false);
		foreach (MassAnimationReceiver massAnimationReceiver in array)
		{
			if (massAnimationReceiver != null && massAnimationReceiver.fakeMass && massAnimationReceiver.realMass != null && (massAnimationReceiver.realMass == realMassGo || realMassGo.transform.IsChildOf(massAnimationReceiver.realMass.transform)))
			{
				massAnimationReceiver.gameObject.SetActive(value: false);
			}
		}
	}


	private static FakeMassActivator FindFakeMassActivator(ulong actId)
	{
		FakeMassActivator[] array = UnityEngine.Object.FindObjectsOfType<FakeMassActivator>(includeInactive: true);
		FakeMassActivator fakeMassActivator = null;
		foreach (FakeMassActivator fakeMassActivator2 in array)
		{
			if (!(fakeMassActivator2 == null) && !StablePathId.IsInCheckpointTemplate(fakeMassActivator2.transform))
			{
				if (actId != 0L && StablePathId.Compute(fakeMassActivator2) == actId)
				{
					return fakeMassActivator2;
				}
				if (fakeMassActivator == null)
				{
					fakeMassActivator = fakeMassActivator2;
				}
			}
		}
		return fakeMassActivator;
	}

	private static MassAnimationReceiver FindFakeMassReceiver(ulong recId, GameObject realMassFallback)
	{
		MassAnimationReceiver[] array = UnityEngine.Object.FindObjectsOfType<MassAnimationReceiver>(includeInactive: true);
		MassAnimationReceiver result = null;
		foreach (MassAnimationReceiver massAnimationReceiver in array)
		{
			if (!(massAnimationReceiver == null) && massAnimationReceiver.fakeMass && !StablePathId.IsInCheckpointTemplate(massAnimationReceiver.transform))
			{
				if (recId != 0L && StablePathId.Compute(massAnimationReceiver) == recId)
				{
					return massAnimationReceiver;
				}
				if (realMassFallback != null && massAnimationReceiver.realMass == realMassFallback)
				{
					result = massAnimationReceiver;
				}
			}
		}
		return result;
	}

	private uint GetMassNetIdFromSpear(MassSpear ms)
	{
		if (ms == null || MpRuntime.Instance?.Enemies == null)
		{
			return 0u;
		}
		Mass mass = F_MassSpearMass(ms);
		if (mass == null)
		{
			return 0u;
		}
		EnemyIdentifier enemyIdentifier = ((mass.eid != null) ? mass.eid : mass.GetComponent<EnemyIdentifier>());
		if (enemyIdentifier == null)
		{
			return 0u;
		}
		if (MpRuntime.Instance.Enemies.ByEid.TryGetValue(enemyIdentifier, out var value) && value != null)
		{
			return value.NetId;
		}
		if (!_session.IsHost)
		{
			return 0u;
		}
		return GetHostBossNetId(mass);
	}

	public void SendMassIntroStart(FakeMassActivator fma, bool fastForward)
	{
		if (!_session.IsConnected || SyncScope.IsApplyingRemote || fma == null)
		{
			return;
		}
		ulong actId = StablePathId.Compute(fma);
		if (_session.IsHost)
		{
			if (fma.transform.parent != null)
			{
				MassAnimationReceiver componentInChildren = fma.transform.parent.GetComponentInChildren<MassAnimationReceiver>(includeInactive: true);
				if (componentInChildren != null)
				{
					_startedFakeMassFastForward[componentInChildren.GetInstanceID()] = fastForward;
				}
			}
			BossEventsSent++;
			_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(90);
				w.WriteUInt(0u);
				w.WriteULong(actId);
				w.WriteBool(fastForward);
			});
		}
		else
		{
			BossEventsSent++;
			_session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(90);
				w.WriteUInt(0u);
				w.WriteULong(actId);
				w.WriteBool(v: false);
			});
		}
	}

	public void HostMassSpawnReal(MassAnimationReceiver mar)
	{
		if (_session.IsHost && !SyncScope.IsApplyingRemote && !(mar == null) && !(mar.realMass == null) && MpRuntime.Instance?.Enemies != null)
		{
			EnemyIdentifier componentInChildren = mar.realMass.GetComponentInChildren<EnemyIdentifier>(includeInactive: true);
			uint realNetId = ((componentInChildren != null) ? (MpRuntime.Instance.Enemies.RegisterOrGetEnemy(componentInChildren)?.NetId ?? 0) : 0u);
			ulong recId = StablePathId.Compute(mar);
			BossEventsSent++;
			_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(91);
				w.WriteUInt(realNetId);
				w.WriteULong(recId);
			});
		}
	}

	public void HostMassToScout(Mass m)
	{
		SendBossState(BossOp.MassToScout, GetHostBossNetId(m));
	}

	public void HostMassToBattle(Mass m)
	{
		if (!(m == null))
		{
			Vector3 tp = F_MassTargetPos(m);
			Quaternion rot = m.transform.rotation;
			SendBossState(BossOp.MassToBattle, GetHostBossNetId(m), delegate(NetWriter w)
			{
				w.WriteVector3(tp);
				w.WriteQuaternionCompact(rot);
			});
		}
	}

	public void HostMassAttack(Mass m, byte atk)
	{
		if (!(m == null))
		{
			Vector3 pos = m.transform.position;
			Quaternion rot = m.transform.rotation;
			Vector3 tp = F_MassTargetPos(m);
			SendBossState(BossOp.MassAttack, GetHostBossNetId(m), delegate(NetWriter w)
			{
				w.WriteByte(atk);
				w.WriteVector3(pos);
				w.WriteQuaternionCompact(rot);
				w.WriteVector3(tp);
			});
		}
	}

	public void HostMassShootSpear(Mass m)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || m == null || m.tailEnd == null)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(m);
		if (hostBossNetId != 0)
		{
			byte targetPlayerId = _session.LocalPlayerId;
			if (MpRuntime.Instance?.Enemies != null && MpRuntime.Instance.Enemies.ByNetId.TryGetValue(hostBossNetId, out var value) && value != null && value.TargetPlayerId != byte.MaxValue)
			{
				targetPlayerId = value.TargetPlayerId;
			}
			Vector3 tp = F_MassTargetPos(m);
			Vector3 tailPos = m.tailEnd.position;
			Quaternion tailRot = m.tailEnd.rotation;
			if (m.tempSpear != null && m.tempSpear.TryGetComponent<MassSpear>(out var component) && component.targetHandle == null)
			{
				component.targetHandle = ResolveTargetHandleForPlayer(targetPlayerId);
			}
			MassSpearsSynced++;
			SendBossState(BossOp.MassShootSpear, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteByte(targetPlayerId);
				w.WriteVector3(tp);
				w.WriteVector3(tailPos);
				w.WriteQuaternionCompact(tailRot);
			});
		}
	}

	public void SendMassSpearDeflected(MassSpear ms)
	{
		if (!_session.IsConnected || SyncScope.IsApplyingRemote || ms == null)
		{
			return;
		}
		uint netId = GetMassNetIdFromSpear(ms);
		if (netId == 0)
		{
			return;
		}
		MassSpearDeflectsSynced++;
		BossEventsSent++;
		if (_session.IsHost)
		{
			_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(96);
				w.WriteUInt(netId);
			});
		}
		else
		{
			_session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(96);
				w.WriteUInt(netId);
			});
		}
	}

	public void SendMassSpearHurt(MassSpear ms, float dmg)
	{
		if (!_session.IsConnected || SyncScope.IsApplyingRemote || ms == null)
		{
			return;
		}
		uint netId = GetMassNetIdFromSpear(ms);
		if (netId == 0)
		{
			return;
		}
		BossEventsSent++;
		if (_session.IsHost)
		{
			_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(98);
				w.WriteUInt(netId);
				w.WriteFloat(dmg);
			});
		}
		else
		{
			_session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(98);
				w.WriteUInt(netId);
				w.WriteFloat(dmg);
			});
		}
	}

	public void HostMassSimple(Mass m, BossOp op)
	{
		SendBossState(op, GetHostBossNetId(m));
	}

	public void HostMassCrazyShoot(Mass m, int arm)
	{
		SendBossState(BossOp.MassCrazyShoot, GetHostBossNetId(m), delegate(NetWriter w)
		{
			w.WriteByte((byte)arm);
		});
	}

	public void HostMassFireProjectile(Mass m, bool isHoming, int arm)
	{
		if (!(m == null))
		{
			Quaternion rot = m.transform.rotation;
			if (isHoming)
			{
				MassHomingsSynced++;
			}
			else
			{
				MassExplosivesSynced++;
			}
			SendBossState(BossOp.MassFireProjectile, GetHostBossNetId(m), delegate(NetWriter w)
			{
				w.WriteBool(isHoming);
				w.WriteByte((byte)arm);
				w.WriteQuaternionCompact(rot);
			});
		}
	}

	public void HostMassWaveImpact(Mass m, bool isSwing)
	{
		if (!(m == null))
		{
			Vector3 pos = m.transform.position;
			Quaternion rot = m.transform.rotation;
			if (isSwing)
			{
				MassSwingsSynced++;
			}
			else
			{
				MassSlamsSynced++;
			}
			SendBossState(BossOp.MassWaveImpact, GetHostBossNetId(m), delegate(NetWriter w)
			{
				w.WriteBool(isSwing);
				w.WriteVector3(pos);
				w.WriteQuaternionCompact(rot);
			});
		}
	}

	public void SendMassSpearHitPlayer(MassSpear ms)
	{
		if (!_session.IsConnected || SyncScope.IsApplyingRemote || ms == null)
		{
			return;
		}
		uint netId = GetMassNetIdFromSpear(ms);
		if (netId == 0)
		{
			return;
		}
		byte victimId = _session.LocalPlayerId;
		BossEventsSent++;
		if (_session.IsHost)
		{
			_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(104);
				w.WriteUInt(netId);
				w.WriteByte(victimId);
			});
		}
		else
		{
			_session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(104);
				w.WriteUInt(netId);
				w.WriteByte(victimId);
			});
		}
	}

	public void SendMassSpearReturn(MassSpear ms)
	{
		if (!_session.IsConnected || SyncScope.IsApplyingRemote || ms == null)
		{
			return;
		}
		uint netId = GetMassNetIdFromSpear(ms);
		if (netId == 0)
		{
			return;
		}
		BossEventsSent++;
		if (_session.IsHost)
		{
			_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(105);
				w.WriteUInt(netId);
			});
		}
		else
		{
			_session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(105);
				w.WriteUInt(netId);
			});
		}
	}

	private void ApplyRemoteSpearStickToAvatar(Mass m, byte victimId)
	{
		if (!(m == null) && victimId != _session.LocalPlayerId && !(m.tempSpear == null) && MpRuntime.Instance?.Players != null && MpRuntime.Instance.Players.Avatars.TryGetValue(victimId, out var value) && !(value == null) && m.tempSpear.TryGetComponent<MassSpear>(out var component) && !F_MassSpearDeflected(component) && !F_MassSpearReturning(component))
		{
			component.beenStopped = true;
			component.hittingPlayer = false;
			component.CancelInvoke("Return");
			component.CancelInvoke("CheckForDistance");
			component.CancelInvoke("DelayedPlayerCheck");
			Rigidbody rigidbody = F_MassSpearRb(component);
			if (rigidbody != null)
			{
				rigidbody.velocity = Vector3.zero;
				rigidbody.isKinematic = true;
			}
			component.transform.position = value.transform.position;
			component.transform.SetParent(value.transform, worldPositionStays: true);
			AudioSource audioSource = F_MassSpearAud(component);
			if (audioSource != null && component.hit != null && component.gameObject.activeInHierarchy)
			{
				audioSource.pitch = 1f;
				audioSource.clip = component.hit;
				audioSource.Play();
			}
			MassSpearStickSynced++;
		}
	}

	private static void ApplyRemoteSpearReturn(Mass m)
	{
		if (m == null || m.tempSpear == null || !m.tempSpear.TryGetComponent<MassSpear>(out var component) || F_MassSpearReturning(component) || F_MassSpearDeflected(component))
		{
			return;
		}
		if (component.transform.parent != null && !component.hitPlayer)
		{
			component.transform.SetParent(null, worldPositionStays: true);
			Rigidbody rigidbody = F_MassSpearRb(component);
			if (rigidbody != null)
			{
				rigidbody.isKinematic = false;
			}
		}
		M_MassSpearReturn?.Invoke(component, null);
	}


        private void ApplyHideousMassOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            switch (op)
            {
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
		{
			MassEventsReceived++;
			Mass component = eid.GetComponent<Mass>();
			if (component == null)
			{
				break;
			}
			if (F_MassAnim(component) == null)
			{
				F_MassAnim(component) = component.GetComponentInChildren<Animator>();
			}
			DisableMatchingFakeMass(eid.gameObject);
			switch (op)
			{
			case BossOp.MassToScout:
				if (!eid.dead)
				{
					component.ToScout();
				}
				break;
			case BossOp.MassToBattle:
			{
				Vector3 vector5 = r.ReadVector3();
				Quaternion rotation3 = r.ReadQuaternionCompact();
				if (!eid.dead)
				{
					F_MassTargetPos(component) = vector5;
					component.transform.rotation = rotation3;
					component.ToBattle();
				}
				break;
			}
			case BossOp.MassAttack:
			{
				byte b = r.ReadByte();
				Vector3 vector3 = r.ReadVector3();
				Quaternion quaternion2 = r.ReadQuaternionCompact();
				Vector3 vector4 = r.ReadVector3();
				if (!eid.dead)
				{
					F_MassTargetPos(component) = vector4;
					if ((component.transform.position - vector3).sqrMagnitude > 2.25f)
					{
						SnapPose(st, vector3, quaternion2);
					}
					else
					{
						component.transform.rotation = quaternion2;
					}
					switch (b)
					{
					case 0:
						component.HomingAttack();
						break;
					case 1:
						component.ExplosiveAttack();
						break;
					case 2:
						component.SwingAttack();
						break;
					case 3:
						component.BattleSlam();
						break;
					case 4:
						M_MassReadySpear?.Invoke(component, null);
						break;
					case 5:
						F_MassAnim(component)?.SetBool("Crazy", value: true);
						break;
					}
				}
				break;
			}
			case BossOp.MassShootSpear:
			{
				byte playerId = r.ReadByte();
				Vector3 vector2 = r.ReadVector3();
				Vector3 position = r.ReadVector3();
				Quaternion rotation = r.ReadQuaternionCompact();
				if (eid.dead)
				{
					break;
				}
				F_MassTargetPos(component) = vector2;
				if (F_MassTailSpear(component) == null && component.tailEnd != null && component.tailEnd.childCount > 1)
				{
					F_MassTailSpear(component) = component.tailEnd.GetChild(1).gameObject;
				}
				if (component.eid != null)
				{
					component.eid.target = ResolveEnemyTargetForPlayer(playerId);
				}
				if (component.tempSpear != null)
				{
					UnityEngine.Object.Destroy(component.tempSpear);
					component.tempSpear = null;
					if (F_MassTailSpear(component) != null)
					{
						component.SpearReturned();
					}
				}
				component.ShootSpear();
				if (!(component.tempSpear != null))
				{
					break;
				}
				component.tempSpear.transform.SetPositionAndRotation(position, rotation);
				component.tempSpear.transform.LookAt(vector2, component.transform.up);
				if (component.tempSpear.TryGetComponent<MassSpear>(out var component2))
				{
					TargetHandle targetHandle = ResolveTargetHandleForPlayer(playerId);
					if (targetHandle != null)
					{
						component2.targetHandle = targetHandle;
					}
				}
				MassSpearsSynced++;
				break;
			}
			case BossOp.MassSpearDeflected:
			{
				if (component.tempSpear != null && component.tempSpear.TryGetComponent<MassSpear>(out var component4) && !F_MassSpearDeflected(component4))
				{
					component4.Deflected();
					MassSpearDeflectsSynced++;
				}
				break;
			}
			case BossOp.MassSpearParried:
				if (F_MassTailSpear(component) == null && component.tailEnd != null && component.tailEnd.childCount > 1)
				{
					F_MassTailSpear(component) = component.tailEnd.GetChild(1).gameObject;
				}
				if (F_MassTailSpear(component) != null)
				{
					component.SpearParried();
				}
				break;
			case BossOp.MassSpearHurt:
			{
				float damage = r.ReadFloat();
				if (component.tempSpear != null && component.tempSpear.TryGetComponent<MassSpear>(out var component3) && !F_MassSpearDeflected(component3))
				{
					component3.GetHurt(damage);
				}
				break;
			}
			case BossOp.MassEnrage:
				if (component.currentEnrageEffect == null)
				{
					component.Enrage();
				}
				break;
			case BossOp.MassCrazyReady:
				component.inAction = false;
				F_MassInSemiAction(component) = false;
				component.crazyMode = true;
				F_MassAnim(component)?.SetBool("Crazy", value: true);
				break;
			case BossOp.MassCrazyShoot:
			{
				byte arm = r.ReadByte();
				if (!component.dead)
				{
					component.ShootExplosive(arm);
				}
				break;
			}
			case BossOp.MassFireProjectile:
			{
				bool flag2 = r.ReadBool();
				byte arm2 = r.ReadByte();
				Quaternion rotation2 = r.ReadQuaternionCompact();
				if (!eid.dead && !component.dead)
				{
					component.transform.rotation = rotation2;
					if (flag2)
					{
						component.ShootHoming(arm2);
						MassHomingsSynced++;
					}
					else
					{
						component.ShootExplosive(arm2);
						MassExplosivesSynced++;
					}
				}
				break;
			}
			case BossOp.MassWaveImpact:
			{
				bool flag = r.ReadBool();
				Vector3 vector = r.ReadVector3();
				Quaternion quaternion = r.ReadQuaternionCompact();
				if (!eid.dead && !component.dead)
				{
					if ((component.transform.position - vector).sqrMagnitude > 2.25f)
					{
						SnapPose(st, vector, quaternion);
					}
					else
					{
						component.transform.rotation = quaternion;
					}
					if (flag)
					{
						component.SwingEnd();
						MassSwingsSynced++;
					}
					else
					{
						component.SlamImpact();
						MassSlamsSynced++;
					}
				}
				break;
			}
			case BossOp.MassSpearHitPlayer:
			{
				byte victimId = r.ReadByte();
				ApplyRemoteSpearStickToAvatar(component, victimId);
				break;
			}
			case BossOp.MassSpearReturn:
				ApplyRemoteSpearReturn(component);
				break;
			}
			break;
		}
            }
        }
    }
}
