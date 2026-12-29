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
[HarmonyPatch(typeof(LeviathanController), "BeginMainPhase")]
internal static class Patch_Leviathan_BeginMainPhase
{
	private static bool Prefix(LeviathanController __instance, out bool __state)
	{
		__state = __instance != null && __instance.secondPhase;
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(LeviathanController __instance, bool __state, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null && !__state && __instance.secondPhase)
		{
			MpRuntime.Instance.Bosses?.HostLeviathanSecondPhase(__instance);
		}
	}
}

[HarmonyPatch(typeof(LeviathanController), "BeginSubPhase")]
internal static class Patch_Leviathan_BeginSubPhase
{
	private static bool Prefix(LeviathanController __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(LeviathanController), "DeathEnd")]
internal static class Patch_Leviathan_DeathEnd
{
	private static void Postfix(LeviathanController __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostLeviathanDeath(__instance, isDeathEnd: true);
		}
	}
}

[HarmonyPatch(typeof(LeviathanController), "GotParried")]
internal static class Patch_Leviathan_GotParried
{
	private static bool Prefix(LeviathanController __instance)
	{
		if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || __instance == null)
		{
			return true;
		}
		if (MpRuntime.Instance.Session.IsClient)
		{
			MpRuntime.Instance.Bosses?.BroadcastLeviathanGotParried(__instance);
			__instance.head?.GotParried();
			return false;
		}
		return true;
	}

	private static void Postfix(LeviathanController __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.BroadcastLeviathanGotParried(__instance);
		}
	}
}

[HarmonyPatch(typeof(LeviathanController), "MainPhaseOver")]
internal static class Patch_Leviathan_MainPhaseOver
{
	private static bool Prefix(LeviathanController __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(LeviathanController), "SpecialDeath")]
internal static class Patch_Leviathan_SpecialDeath
{
	private static void Postfix(LeviathanController __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostLeviathanDeath(__instance, isDeathEnd: false);
		}
	}
}

[HarmonyPatch(typeof(LeviathanController), "SubAttack")]
internal static class Patch_Leviathan_SubAttack
{
	private static bool Prefix(LeviathanController __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(LeviathanController), "SubAttackOver")]
internal static class Patch_Leviathan_SubAttackOver
{
	private static bool Prefix(LeviathanController __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(LeviathanController), "Update")]
internal static class Patch_Leviathan_Update
{
	private static bool Prefix(LeviathanController __instance)
	{
		if (!BossSyncManager.ShouldBlockClientAi(__instance))
		{
			return true;
		}
		if (BossSyncManager.F_LcShaking(__instance))
		{
			__instance.transform.localPosition = BossSyncManager.F_LcDefaultPos(__instance) + UnityEngine.Random.onUnitSphere * 0.5f;
		}
		return false;
	}
}

[HarmonyPatch(typeof(LeviathanHead), "BeamAttack")]
internal static class Patch_LeviathanHead_BeamAttack
{
	private static bool Prefix(LeviathanHead __instance)
	{
		if (!(__instance == null) && !(__instance.lcon == null))
		{
			return !BossSyncManager.ShouldBlockClientAi(__instance.lcon);
		}
		return true;
	}

	private static void Postfix(LeviathanHead __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostLeviathanHeadAction(__instance, 6);
		}
	}
}

[HarmonyPatch(typeof(LeviathanHead), "BeamStart")]
internal static class Patch_LeviathanHead_BeamStart
{
	private static void Postfix(LeviathanHead __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostLeviathanHeadAction(__instance, 8);
		}
	}
}

[HarmonyPatch(typeof(LeviathanHead), "BeamStop")]
internal static class Patch_LeviathanHead_BeamStop
{
	private static void Postfix(LeviathanHead __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostLeviathanHeadAction(__instance, 9);
		}
	}
}

[HarmonyPatch(typeof(LeviathanHead), "BeamTurn")]
internal static class Patch_LeviathanHead_BeamTurn
{
	private static void Postfix(LeviathanHead __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostLeviathanHeadAction(__instance, 7);
		}
	}
}

[HarmonyPatch(typeof(LeviathanHead), "Bite")]
internal static class Patch_LeviathanHead_Bite
{
	private static bool Prefix(LeviathanHead __instance)
	{
		if (!(__instance == null) && !(__instance.lcon == null))
		{
			return !BossSyncManager.ShouldBlockClientAi(__instance.lcon);
		}
		return true;
	}

	private static void Postfix(LeviathanHead __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostLeviathanHeadAction(__instance, 3);
		}
	}
}

[HarmonyPatch(typeof(LeviathanHead), "BiteStopTracking")]
internal static class Patch_LeviathanHead_BiteStopTracking
{
	private static void Postfix(LeviathanHead __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostLeviathanHeadAction(__instance, 4);
		}
	}
}

[HarmonyPatch(typeof(LeviathanHead), "CenterPosition")]
internal static class Patch_LeviathanHead_CenterPosition
{
	private static bool Prefix(LeviathanHead __instance)
	{
		if (!(__instance == null) && !(__instance.lcon == null))
		{
			return !BossSyncManager.ShouldBlockClientAi(__instance.lcon);
		}
		return true;
	}

	private static void Postfix(LeviathanHead __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostLeviathanHeadAction(__instance, 1);
		}
	}
}

[HarmonyPatch(typeof(LeviathanHead), "ChangePosition")]
internal static class Patch_LeviathanHead_ChangePosition
{
	private static bool Prefix(LeviathanHead __instance)
	{
		if (!(__instance == null) && !(__instance.lcon == null))
		{
			return !BossSyncManager.ShouldBlockClientAi(__instance.lcon);
		}
		return true;
	}

	private static void Postfix(LeviathanHead __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostLeviathanHeadAction(__instance, 0);
		}
	}
}

[HarmonyPatch(typeof(LeviathanHead), "Descend")]
internal static class Patch_LeviathanHead_Descend
{
	private static bool Prefix(LeviathanHead __instance)
	{
		if (!(__instance == null) && !(__instance.lcon == null))
		{
			return !BossSyncManager.ShouldBlockClientAi(__instance.lcon);
		}
		return true;
	}

	private static void Postfix(LeviathanHead __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostLeviathanHeadAction(__instance, 2);
		}
	}
}

[HarmonyPatch(typeof(LeviathanHead), "LateUpdate")]
internal static class Patch_LeviathanHead_LateUpdate
{
	private static void Postfix(LeviathanHead __instance)
	{
		if (!(__instance == null) && __instance.active && !(__instance.lcon == null) && (BossSyncManager.F_LhRotateBody(__instance) || __instance.lcon.secondPhase) && BossSyncManager.F_LhBeamTime(__instance) <= 0f && __instance.transform.localRotation.eulerAngles.x > 180f)
		{
			__instance.transform.position = BossSyncManager.F_LhDefaultPos(__instance);
		}
	}
}

[HarmonyPatch(typeof(LeviathanHead), "ProjectileBurst")]
internal static class Patch_LeviathanHead_ProjectileBurst
{
	private static bool Prefix(LeviathanHead __instance)
	{
		if (!(__instance == null) && !(__instance.lcon == null))
		{
			return !BossSyncManager.ShouldBlockClientAi(__instance.lcon);
		}
		return true;
	}

	private static void Postfix(LeviathanHead __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostLeviathanHeadAction(__instance, 5);
		}
	}
}

[HarmonyPatch(typeof(LeviathanHead), "Update")]
internal static class Patch_LeviathanHead_Update
{
	private static bool Prefix(LeviathanHead __instance)
	{
		if (__instance == null || __instance.lcon == null || !BossSyncManager.ShouldBlockClientAi(__instance.lcon))
		{
			return true;
		}
		if (__instance.active && __instance.lcon.secondPhase && __instance.Target != null)
		{
			Vector3 forward = __instance.transform.position - new Vector3(__instance.Target.position.x, __instance.transform.position.y, __instance.Target.position.z);
			if (forward.sqrMagnitude > 0.001f)
			{
				BossSyncManager.F_LhDefaultBodyRot(__instance) = Quaternion.LookRotation(forward);
			}
		}
		return false;
	}
}

[HarmonyPatch(typeof(LeviathanTail), "ChangePosition")]
internal static class Patch_LeviathanTail_ChangePosition
{
	private static bool Prefix(LeviathanTail __instance)
	{
		if (!(__instance == null) && !(__instance.lcon == null))
		{
			return !BossSyncManager.ShouldBlockClientAi(__instance.lcon);
		}
		return true;
	}

	private static void Postfix(LeviathanTail __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostLeviathanTailAction(__instance);
		}
	}
}

    public sealed partial class BossSyncManager
    {
	public void HostLeviathanSecondPhase(LeviathanController lc)
	{
		if (_session.IsHost && !SyncScope.IsApplyingRemote && !(lc == null))
		{
			LeviathanPhase2Synced++;
			SendBossState(BossOp.LeviathanSecondPhase, GetHostBossNetId(lc));
		}
	}

	private byte GetHostTargetPlayerId(LeviathanController lc)
	{
		if (lc == null)
		{
			return 0;
		}
		uint hostBossNetId = GetHostBossNetId(lc);
		if (hostBossNetId != 0 && MpRuntime.Instance?.Enemies != null && MpRuntime.Instance.Enemies.ByNetId.TryGetValue(hostBossNetId, out var value) && value != null && value.TargetPlayerId != byte.MaxValue)
		{
			return value.TargetPlayerId;
		}
		return 0;
	}

	public void HostLeviathanHeadAction(LeviathanHead head, byte subOp)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || head == null || head.lcon == null)
		{
			return;
		}
		LeviathanController lcon = head.lcon;
		uint hostBossNetId = GetHostBossNetId(lcon);
		if (hostBossNetId == 0)
		{
			return;
		}
		byte targetPid = GetHostTargetPlayerId(lcon);
		Vector3 localPos = head.transform.localPosition;
		Quaternion worldRot = head.transform.rotation;
		Vector3 defaultPos = F_LhDefaultPos(head);
		Vector3 overrideTarget = F_LhBodyRotOverrideTarget(head);
		bool tailAdd = F_LcTailAddPhase(lcon);
		bool p2 = lcon.secondPhase;
		bool predict = F_LhPredictPlayer(head);
		LeviathanHeadActionsSynced++;
		SendBossState(BossOp.LeviathanHeadAction, hostBossNetId, delegate(NetWriter w)
		{
			w.WriteByte(subOp);
			w.WriteByte(targetPid);
			w.WriteBool(tailAdd);
			w.WriteBool(p2);
			if (subOp == 0 || subOp == 1)
			{
				w.WriteVector3(localPos);
				w.WriteQuaternionCompact(worldRot);
				w.WriteVector3(defaultPos);
			}
			else if (subOp == 4 || subOp == 6 || subOp == 7 || subOp == 9)
			{
				w.WriteVector3(overrideTarget);
			}
			else if (subOp == 5)
			{
				w.WriteBool(predict);
			}
			else if (subOp == 8)
			{
				w.WriteQuaternionCompact(worldRot);
				w.WriteVector3(defaultPos);
			}
		});
	}

	public void HostLeviathanTailAction(LeviathanTail tail)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || tail == null || tail.lcon == null)
		{
			return;
		}
		LeviathanController lcon = tail.lcon;
		uint hostBossNetId = GetHostBossNetId(lcon);
		if (hostBossNetId != 0)
		{
			Vector3 localPos = tail.transform.localPosition;
			Vector3 localScale = tail.transform.localScale;
			Quaternion worldRot = tail.transform.rotation;
			bool isLowSwing = localScale.x < 0f;
			bool p2 = lcon.secondPhase;
			bool tailAdd = F_LcTailAddPhase(lcon);
			LeviathanTailActionsSynced++;
			SendBossState(BossOp.LeviathanTailAction, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteVector3(localPos);
				w.WriteVector3(localScale);
				w.WriteQuaternionCompact(worldRot);
				w.WriteBool(isLowSwing);
				w.WriteBool(p2);
				w.WriteBool(tailAdd);
			});
		}
	}

	public void BroadcastLeviathanGotParried(LeviathanController lc)
	{
		if (!_session.IsConnected || SyncScope.IsApplyingRemote || lc == null)
		{
			return;
		}
		uint netId = 0u;
		if (lc.eid != null && MpRuntime.Instance?.Enemies != null)
		{
			MpRuntime.Instance.Enemies.TryGetNetId(lc.eid, out netId);
		}
		if (netId == 0 && _session.IsHost)
		{
			netId = GetHostBossNetId(lc);
		}
		if (netId == 0)
		{
			return;
		}
		LeviathanParriesSynced++;
		BossEventsSent++;
		if (_session.IsHost)
		{
			_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(112);
				w.WriteUInt(netId);
			});
		}
		else
		{
			_session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(112);
				w.WriteUInt(netId);
			});
		}
	}

	public void HostLeviathanDeath(LeviathanController lc, bool isDeathEnd)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || lc == null)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(lc);
		if (hostBossNetId != 0)
		{
			LeviathanDeathsSynced++;
			byte subOp = (byte)(isDeathEnd ? 12 : 11);
			SendBossState(BossOp.LeviathanHeadAction, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteByte(subOp);
				w.WriteByte(0);
				w.WriteBool(F_LcTailAddPhase(lc));
				w.WriteBool(lc.secondPhase);
			});
		}
	}


        private void ApplyLeviathanOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            switch (op)
            {
		case BossOp.LeviathanSecondPhase:
		{
			LeviathanController component35 = eid.GetComponent<LeviathanController>();
			if (component35 != null && !component35.secondPhase)
			{
				eid.totalDamageTakenMultiplier = 1f;
				component35.readyForSecondPhase = false;
				component35.secondPhase = true;
				component35.stopTail = false;
				component35.onEnterSecondPhase?.Invoke();
				Transform transform2 = F_LcHeadWeakPoint(component35);
				if (transform2 != null)
				{
					eid.weakPoint = transform2.gameObject;
				}
				LeviathanPhase2Synced++;
			}
			break;
		}
		case BossOp.LeviathanGotParried:
		{
			LeviathanController component31 = eid.GetComponent<LeviathanController>();
			if (component31 != null && component31.head != null)
			{
				component31.head.GotParried();
				LeviathanParriesSynced++;
			}
			break;
		}
		case BossOp.LeviathanHeadAction:
		{
			byte b8 = r.ReadByte();
			byte playerId5 = r.ReadByte();
			bool flag4 = r.ReadBool();
			bool flag5 = r.ReadBool();
			LeviathanController component19 = eid.GetComponent<LeviathanController>();
			if (component19 == null)
			{
				break;
			}
			F_LcTailAddPhase(component19) = flag4;
			if (flag5 && !component19.secondPhase)
			{
				eid.totalDamageTakenMultiplier = 1f;
				component19.readyForSecondPhase = false;
				component19.secondPhase = true;
				component19.onEnterSecondPhase?.Invoke();
				LeviathanPhase2Synced++;
			}
			switch (b8)
			{
			case 11:
				component19.SpecialDeath();
				LeviathanDeathsSynced++;
				break;
			case 12:
				component19.DeathEnd();
				LeviathanDeathsSynced++;
				break;
			default:
			{
				LeviathanHead head = component19.head;
				if (head == null)
				{
					break;
				}
				if (component19.eid == null)
				{
					component19.eid = eid;
				}
				if (head.lcon == null)
				{
					head.lcon = component19;
				}
				if (!head.gameObject.activeInHierarchy && (b8 == 0 || b8 == 1 || b8 == 3 || b8 == 5 || b8 == 6))
				{
					head.gameObject.SetActive(value: true);
				}
				if (F_LhAnim(head) == null)
				{
					head.SetSpeed();
				}
				EnemyTarget enemyTarget = ResolveEnemyTargetForPlayer(playerId5) ?? EnemyTarget.TrackPlayer();
				if (enemyTarget != null)
				{
					eid.target = enemyTarget;
				}
				switch (b8)
				{
				case 0:
				case 1:
				{
					Vector3 localPosition = r.ReadVector3();
					Quaternion quaternion4 = r.ReadQuaternionCompact();
					Vector3 vector12 = r.ReadVector3();
					if (!flag4)
					{
						F_LcInSubPhase(component19) = false;
					}
					Transform transform = F_LcHeadWeakPoint(component19);
					if (transform != null)
					{
						eid.weakPoint = transform.gameObject;
					}
					head.transform.localPosition = localPosition;
					head.transform.rotation = quaternion4;
					head.gameObject.SetActive(value: true);
					M_LhResetDefaults?.Invoke(head, null);
					F_LhDefaultPos(head) = vector12;
					F_LhDefaultBodyRot(head) = quaternion4;
					M_LhAscend?.Invoke(head, null);
					LeviathanHeadActionsSynced++;
					break;
				}
				case 2:
					M_LhDescend?.Invoke(head, null);
					LeviathanHeadActionsSynced++;
					break;
				case 3:
					if (!head.gameObject.activeSelf)
					{
						head.gameObject.SetActive(value: true);
					}
					M_LhBite?.Invoke(head, null);
					LeviathanHeadActionsSynced++;
					break;
				case 4:
				{
					Vector3 vector9 = r.ReadVector3();
					F_LhBodyRotOverride(head) = true;
					F_LhBodyRotOverrideTarget(head) = vector9;
					LeviathanHeadActionsSynced++;
					break;
				}
				case 5:
				{
					bool flag6 = r.ReadBool();
					if (!head.gameObject.activeSelf)
					{
						head.gameObject.SetActive(value: true);
					}
					M_LhProjectileBurst?.Invoke(head, null);
					F_LhPredictPlayer(head) = flag6;
					LeviathanHeadActionsSynced++;
					break;
				}
				case 6:
				{
					Vector3 vector10 = r.ReadVector3();
					if (!head.gameObject.activeSelf)
					{
						head.gameObject.SetActive(value: true);
					}
					M_LhBeamAttack?.Invoke(head, null);
					F_LhBodyRotOverride(head) = true;
					F_LhBodyRotOverrideTarget(head) = vector10;
					LeviathanHeadActionsSynced++;
					break;
				}
				case 7:
				{
					Vector3 vector13 = r.ReadVector3();
					F_LhBodyRotOverride(head) = true;
					F_LhBodyRotOverrideTarget(head) = vector13;
					LeviathanHeadActionsSynced++;
					break;
				}
				case 8:
				{
					Quaternion rotation5 = r.ReadQuaternionCompact();
					Vector3 vector11 = r.ReadVector3();
					F_LhDefaultPos(head) = vector11;
					head.transform.SetPositionAndRotation(vector11, rotation5);
					if (F_LhBeamTime(head) <= 0f)
					{
						M_LhBeamStart?.Invoke(head, null);
					}
					LeviathanHeadActionsSynced++;
					break;
				}
				case 9:
				{
					Vector3 vector8 = r.ReadVector3();
					if (F_LhBeamTime(head) > 0f)
					{
						F_LhBeamTime(head) = 0f;
						M_LhBeamStop?.Invoke(head, null);
					}
					F_LhBodyRotOverrideTarget(head) = vector8;
					LeviathanHeadActionsSynced++;
					break;
				}
				}
				break;
			}
			}
			break;
		}
		case BossOp.LeviathanTailAction:
		{
			Vector3 localPosition2 = r.ReadVector3();
			Vector3 localScale = r.ReadVector3();
			Quaternion rotation6 = r.ReadQuaternionCompact();
			bool flag11 = r.ReadBool();
			bool flag12 = r.ReadBool();
			bool flag13 = r.ReadBool();
			if (_session.IsHost)
			{
				break;
			}
			LeviathanController component50 = eid.GetComponent<LeviathanController>();
			if (component50 == null || component50.tail == null)
			{
				break;
			}
			F_LcTailAddPhase(component50) = flag13;
			if (!flag13)
			{
				Transform transform3 = F_LcTailWeakPoint(component50);
				if (transform3 != null)
				{
					eid.weakPoint = transform3.gameObject;
				}
				F_LcInSubPhase(component50) = true;
			}
			if (flag12 && !component50.secondPhase)
			{
				eid.totalDamageTakenMultiplier = 1f;
				component50.readyForSecondPhase = false;
				component50.secondPhase = true;
				component50.onEnterSecondPhase?.Invoke();
				LeviathanPhase2Synced++;
			}
			LeviathanTail tail = component50.tail;
			if (component50.eid == null)
			{
				component50.eid = eid;
			}
			if (tail.lcon == null)
			{
				tail.lcon = component50;
			}
			tail.transform.localPosition = localPosition2;
			tail.transform.localScale = localScale;
			tail.transform.rotation = rotation6;
			AudioSource[] array = F_LtSpawnAuds(tail);
			if (component50.difficulty <= 2 && array != null && array.Length != 0 && array[0] != null)
			{
				array[0].clip = (flag11 ? F_LtSwingLowSound(tail) : F_LtSwingHighSound(tail));
			}
			tail.gameObject.SetActive(value: true);
			Animator animator2 = F_LtAnim(tail);
			if (animator2 != null)
			{
				animator2.Rebind();
				animator2.Update(0f);
				float num9 = ((M_LtGetAnimSpeed != null) ? ((float)M_LtGetAnimSpeed.Invoke(tail, null)) : 1f);
				animator2.speed = num9 * eid.totalSpeedModifier;
			}
			if (array != null)
			{
				for (int i = 0; i < array.Length; i++)
				{
					if (array[i] != null)
					{
						array[i].Play(tracked: true);
					}
				}
			}
			LeviathanTailActionsSynced++;
			break;
		}
            }
        }
    }
}
