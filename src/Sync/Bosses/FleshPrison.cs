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
[HarmonyPatch(typeof(FleshPrison), "ChooseAttack")]
internal static class Patch_FleshPrison_ChooseAttack
{
	private static readonly AccessTools.FieldRef<FleshPrison, int> PrevAtk = AccessTools.FieldRefAccess<FleshPrison, int>("previousAttack");

	private static bool Prefix(FleshPrison __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(FleshPrison __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && !(MpRuntime.Instance == null) && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostFleshPrisonAttack(__instance, PrevAtk(__instance));
		}
	}
}

[HarmonyPatch(typeof(FleshPrison), "ForceDronesOff")]
internal static class Patch_FleshPrison_ForceDronesOff
{
	private static void Postfix(FleshPrison __instance)
	{
		if (!SyncScope.IsApplyingRemote && !(MpRuntime.Instance == null) && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostFleshPrisonForceDronesOff(__instance);
		}
	}
}

[HarmonyPatch(typeof(FleshPrison), "HealFromDrone")]
internal static class Patch_FleshPrison_HealFromDrone
{
	private static bool Prefix(FleshPrison __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(FleshPrison), "SpawnFleshDrones")]
internal static class Patch_FleshPrison_SpawnFleshDrones
{
	private static bool Prefix(FleshPrison __instance, out int __state)
	{
		__state = ((__instance != null && __instance.currentDrones != null) ? __instance.currentDrones.Count : 0);
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(FleshPrison __instance, bool __runOriginal, int __state)
	{
		if (!__runOriginal || SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost || __instance == null || __instance.currentDrones == null)
		{
			return;
		}
		for (int i = __state; i < __instance.currentDrones.Count; i++)
		{
			DroneFlesh droneFlesh = __instance.currentDrones[i];
			if (droneFlesh != null)
			{
				MpRuntime.Instance.Bosses?.HostFleshPrisonSpawnDrone(__instance, droneFlesh);
			}
		}
	}
}

[HarmonyPatch(typeof(FleshPrison), "StartHealing")]
internal static class Patch_FleshPrison_StartHealing
{
	private static bool Prefix(FleshPrison __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(FleshPrison __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && !(MpRuntime.Instance == null) && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostFleshPrisonHealStart(__instance);
		}
	}
}

[HarmonyPatch(typeof(FleshPrison), "StartSpawningFleshDrones")]
internal static class Patch_FleshPrison_StartSpawningFleshDrones
{
	private static bool Prefix(FleshPrison __instance, out int __state)
	{
		__state = ((__instance != null) ? BossSyncManager.F_FpTimesHealed(__instance) : 0);
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(FleshPrison __instance, bool __runOriginal, int __state)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && !(MpRuntime.Instance == null) && MpRuntime.Instance.Session.IsHost && __instance != null && __state < 2 && BossSyncManager.F_FpTimesHealed(__instance) >= 2)
		{
			MpRuntime.Instance.Bosses?.HostFleshPrisonFirstHeal(__instance);
		}
	}
}

    public sealed partial class BossSyncManager
    {
	public void HostFleshPrisonAttack(FleshPrison fp, int attackIdx)
	{
		uint hostBossNetId = GetHostBossNetId(fp);
		SendBossState(BossOp.FleshPrisonAttack, hostBossNetId, delegate(NetWriter w)
		{
			w.WriteInt(attackIdx);
		});
	}

	public void HostFleshPrisonSpawnDrone(FleshPrison fp, DroneFlesh drone)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || fp == null || drone == null)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(fp);
		EnemyIdentifier component = drone.GetComponent<EnemyIdentifier>();
		if (hostBossNetId == 0 || component == null)
		{
			return;
		}
		uint droneId = MpRuntime.Instance.Enemies.ForceAssignDynamicIdForHost(component);
		if (droneId != 0)
		{
			bool isSkull = drone.gameObject.name.IndexOf("Skull", StringComparison.OrdinalIgnoreCase) >= 0;
			Vector3 pos = drone.transform.position;
			Quaternion rot = drone.transform.rotation;
			float hp = EnemySyncManager.ReadEnemyHealth(component);
			byte radFlags = (byte)((component.speedBuff ? 1u : 0u) | (component.healthBuff ? 2u : 0u) | (component.damageBuff ? 4u : 0u));
			float radTier = component.radianceTier;
			SendBossState(BossOp.FleshPrisonSpawnDrone, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteUInt(droneId);
				w.WriteBool(isSkull);
				w.WriteVector3(pos);
				w.WriteQuaternionCompact(rot);
				w.WriteFloat(hp);
				w.WriteByte(radFlags);
				w.WriteFloat(radTier);
			});
		}
	}

	public void HostFleshPrisonHealStart(FleshPrison fp)
	{
		SendBossState(BossOp.FleshPrisonHealStart, GetHostBossNetId(fp));
	}

	public void HostFleshPrisonForceDronesOff(FleshPrison fp)
	{
		SendBossState(BossOp.FleshPrisonForceDronesOff, GetHostBossNetId(fp));
	}

	public void HostFleshPrisonFirstHeal(FleshPrison fp)
	{
		if (_session.IsHost && !SyncScope.IsApplyingRemote && !(fp == null))
		{
			FleshPrisonFirstHealSynced++;
			SendBossState(BossOp.FleshPrisonFirstHeal, GetHostBossNetId(fp));
		}
	}


        private void ApplyFleshPrisonOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            switch (op)
            {
		case BossOp.FleshPrisonAttack:
		{
			int num10 = r.ReadInt();
			FleshPrison component53 = eid.GetComponent<FleshPrison>();
			if (component53 == null || eid.dead)
			{
				break;
			}
			F_FpInAction(component53) = true;
			F_FpAttackCooldown(component53) = num10 switch
			{
				1 => 1f, 
				0 => 4f, 
				_ => 2f, 
			};
			Color color = num10 switch
			{
				1 => component53.altVersion ? new Color(1f, 0.75f, 0f) : new Color(0f, 1f, 0.9f), 
				0 => Color.white, 
				_ => new Color(1f, 0f, 1f), 
			};
			if (component53.attackWindUp != null && component53.rotationBone != null && eid.target != null)
			{
				GameObject gameObject5 = UnityEngine.Object.Instantiate(component53.attackWindUp, component53.rotationBone.position, Quaternion.LookRotation(eid.target.position - component53.rotationBone.position));
				if (gameObject5.TryGetComponent<Light>(out var component54))
				{
					component54.color = color;
				}
				if (gameObject5.TryGetComponent<SpriteRenderer>(out var component55))
				{
					component55.color = color;
				}
			}
			float time = 1f / Mathf.Max(0.1f, eid.totalSpeedModifier);
			if (num10 == 0 && M_FpSpawnInsignia != null)
			{
				component53.Invoke("SpawnInsignia", time);
			}
			else if (num10 == 1 && M_FpHoming != null)
			{
				component53.Invoke("HomingProjectileAttack", time);
			}
			else if (num10 == 2 && M_FpBlackHole != null)
			{
				component53.Invoke("SpawnBlackHole", time);
			}
			FleshPrisonAttacksSynced++;
			break;
		}
		case BossOp.FleshPrisonSpawnDrone:
		{
			uint num = r.ReadUInt();
			bool flag3 = r.ReadBool();
			Vector3 vector6 = r.ReadVector3();
			Quaternion quaternion3 = r.ReadQuaternionCompact();
			float num2 = r.ReadFloat();
			byte b4 = r.ReadByte();
			float b5 = r.ReadFloat();
			FleshPrison component7 = eid.GetComponent<FleshPrison>();
			if (component7 == null || MpRuntime.Instance.Enemies.IsMarkedDead(num) || (MpRuntime.Instance.Enemies.ByNetId.TryGetValue(num, out var value) && value.Eid != null))
			{
				break;
			}
			GameObject gameObject = ((flag3 && component7.skullDrone != null) ? component7.skullDrone : component7.fleshDrone);
			if (gameObject == null)
			{
				break;
			}
			GameObject gameObject2 = UnityEngine.Object.Instantiate(gameObject, vector6, quaternion3);
			gameObject2.transform.SetParent(component7.transform, worldPositionStays: true);
			EnemyIdentifier component8 = gameObject2.GetComponent<EnemyIdentifier>();
			if (component8 != null)
			{
				component8.dontCountAsKills = true;
				component8.speedBuff = (b4 & 1) != 0;
				component8.healthBuff = (b4 & 2) != 0;
				component8.damageBuff = (b4 & 4) != 0;
				component8.radianceTier = Mathf.Max(1f, b5);
				EnemyNetState enemyNetState = MpRuntime.Instance.Enemies.RegisterOrGetEnemy(component8, num, isDynamic: true);
				if (num2 > 0f)
				{
					EnemySyncManager.ApplyEnemyHpDirect(component8, num2);
				}
				if (enemyNetState != null)
				{
					enemyNetState.TargetPos = vector6;
					enemyNetState.TargetRot = quaternion3;
					enemyNetState.HasTargetPose = true;
					enemyNetState.LastSeenSnapshotTime = Time.realtimeSinceStartup;
				}
			}
			if (gameObject2.TryGetComponent<DroneFlesh>(out var component9))
			{
				component7.currentDrones.Add(component9);
			}
			FleshDronesSynced++;
			break;
		}
		case BossOp.FleshPrisonHealStart:
		{
			FleshPrison component62 = eid.GetComponent<FleshPrison>();
			if (component62 != null && !eid.dead)
			{
				M_FpStartHealing?.Invoke(component62, null);
			}
			break;
		}
		case BossOp.FleshPrisonForceDronesOff:
		{
			FleshPrison component73 = eid.GetComponent<FleshPrison>();
			if (component73 != null)
			{
				component73.ForceDronesOff();
			}
			break;
		}
		case BossOp.FleshPrisonFirstHeal:
		{
			FleshPrison component41 = eid.GetComponent<FleshPrison>();
			if (component41 != null && F_FpTimesHealed(component41) < 2)
			{
				F_FpTimesHealed(component41) = 2;
				FleshPrisonFirstHealSynced++;
				component41.onFirstHeal?.Invoke();
			}
			break;
		}
            }
        }
    }
}
