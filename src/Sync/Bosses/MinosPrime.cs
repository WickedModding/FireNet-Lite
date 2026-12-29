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
[HarmonyPatch(typeof(MinosPrime), "Boxing")]
internal static class Patch_MinosPrime_Boxing
{
	private static bool Prefix(MinosPrime __instance, out bool __state)
	{
		if (BossSyncManager.ShouldBlockClientAi(__instance))
		{
			__state = false;
			return false;
		}
		__state = __instance != null && BossSyncManager.F_MpPrevCombo(__instance) != MPAttack.Boxing;
		return true;
	}

	private static void Postfix(MinosPrime __instance, bool __runOriginal, bool __state)
	{
		if (__runOriginal && __state && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosAttack(__instance, 0);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "Combo")]
internal static class Patch_MinosPrime_Combo
{
	private static bool Prefix(MinosPrime __instance, out bool __state)
	{
		if (BossSyncManager.ShouldBlockClientAi(__instance))
		{
			__state = false;
			return false;
		}
		__state = __instance != null && BossSyncManager.F_MpPrevCombo(__instance) != MPAttack.Combo;
		return true;
	}

	private static void Postfix(MinosPrime __instance, bool __runOriginal, bool __state)
	{
		if (__runOriginal && __state && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosAttack(__instance, 1);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "Death")]
internal static class Patch_MinosPrime_Death
{
	private static void Prefix(MinosPrime __instance, out bool __state)
	{
		__state = __instance != null && BossSyncManager.F_MpActivated(__instance);
	}

	private static void Postfix(MinosPrime __instance, bool __state)
	{
		if (__state && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosSimple(__instance, BossOp.MinosDeath);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "DownSwing")]
internal static class Patch_MinosPrime_DownSwing
{
	private static bool Prefix(MinosPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosAttack(__instance, 8);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "DropAttack")]
internal static class Patch_MinosPrime_DropAttack
{
	private static bool Prefix(MinosPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosAttack(__instance, 7);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "DropAttackActivate")]
internal static class Patch_MinosPrime_DropAttackActivate
{
	private static bool Prefix(MinosPrime __instance, out MpPoseState __state)
	{
		__state = ((__instance != null) ? new MpPoseState
		{
			Pos = __instance.transform.position,
			Rot = __instance.transform.rotation
		} : default(MpPoseState));
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosPrime __instance, bool __runOriginal, MpPoseState __state)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosAirImpact(__instance, isDropAttack: true, __state.Pos, __state.Rot);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "Dropkick")]
internal static class Patch_MinosPrime_Dropkick
{
	private static bool Prefix(MinosPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosAttack(__instance, 2);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "Enrage")]
internal static class Patch_MinosPrime_Enrage
{
	private static bool Prefix(MinosPrime __instance)
	{
		if (BossSyncManager.ShouldBlockClientAi(__instance))
		{
			return false;
		}
		if (!(__instance == null))
		{
			return !BossSyncManager.F_MpEnraged(__instance);
		}
		return true;
	}

	private static void Postfix(MinosPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && !(MpRuntime.Instance == null) && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosSimple(__instance, BossOp.MinosEnrage);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "GotParried")]
internal static class Patch_MinosPrime_GotParried
{
	private static void Postfix(MinosPrime __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
		{
			MpRuntime.Instance.Bosses?.SendMinosGotParried(__instance);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "Jump")]
internal static class Patch_MinosPrime_Jump
{
	private static bool Prefix(MinosPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosAttack(__instance, 4);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "OutroEnd")]
internal static class Patch_MinosPrime_OutroEnd
{
	private static void Postfix(MinosPrime __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosSimple(__instance, BossOp.MinosOutroEnd);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "PickAirAttack")]
internal static class Patch_MinosPrime_PickAir
{
	private static bool Prefix(MinosPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(MinosPrime), "PickGroundedAttack")]
internal static class Patch_MinosPrime_PickGrounded
{
	private static bool Prefix(MinosPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(MinosPrime), "ProjectilePunch")]
internal static class Patch_MinosPrime_ProjectilePunch
{
	private static bool Prefix(MinosPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosAttack(__instance, 5);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "ProjectileShoot")]
internal static class Patch_MinosPrime_ProjectileShoot
{
	private static bool Prefix(MinosPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosProjectileShoot(__instance);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "RiderKick")]
internal static class Patch_MinosPrime_RiderKick
{
	private static bool Prefix(MinosPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosAttack(__instance, 6);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "RiderKickActivate")]
internal static class Patch_MinosPrime_RiderKickActivate
{
	private static bool Prefix(MinosPrime __instance, out MpPoseState __state)
	{
		__state = ((__instance != null) ? new MpPoseState
		{
			Pos = __instance.transform.position,
			Rot = __instance.transform.rotation
		} : default(MpPoseState));
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosPrime __instance, bool __runOriginal, MpPoseState __state)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosAirImpact(__instance, isDropAttack: false, __state.Pos, __state.Rot);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "Teleport", new Type[]
{
	typeof(Vector3),
	typeof(Vector3)
})]
internal static class Patch_MinosPrime_Teleport
{
	private static bool Prefix(MinosPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && !(MpRuntime.Instance == null) && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosTeleport(__instance);
		}
	}
}

[HarmonyPatch(typeof(MinosPrime), "Uppercut")]
internal static class Patch_MinosPrime_Uppercut
{
	private static bool Prefix(MinosPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosAttack(__instance, 3);
		}
	}
}

    public sealed partial class BossSyncManager
    {
	public void HostMinosAttack(MinosPrime mp, byte attackId)
	{
		uint hostBossNetId = GetHostBossNetId(mp);
		Vector3 pos = mp.transform.position;
		Quaternion rot = mp.transform.rotation;
		SendBossState(BossOp.MinosAttack, hostBossNetId, delegate(NetWriter w)
		{
			w.WriteByte(attackId);
			w.WriteVector3(pos);
			w.WriteQuaternionCompact(rot);
		});
	}

	public void HostMinosTeleport(MinosPrime mp)
	{
		uint hostBossNetId = GetHostBossNetId(mp);
		Vector3 pos = mp.transform.position;
		Quaternion rot = mp.transform.rotation;
		SendBossState(BossOp.MinosTeleport, hostBossNetId, delegate(NetWriter w)
		{
			w.WriteVector3(pos);
			w.WriteQuaternionCompact(rot);
		});
	}

	public void HostMinosSimple(MinosPrime mp, BossOp op)
	{
		SendBossState(op, GetHostBossNetId(mp));
	}

	public void HostMinosProjectileShoot(MinosPrime mp)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || mp == null)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(mp);
		if (hostBossNetId != 0)
		{
			byte targetPlayerId = _session.LocalPlayerId;
			if (MpRuntime.Instance?.Enemies != null && MpRuntime.Instance.Enemies.ByNetId.TryGetValue(hostBossNetId, out var value) && value != null && value.TargetPlayerId != byte.MaxValue)
			{
				targetPlayerId = value.TargetPlayerId;
			}
			Vector3 pos = mp.transform.position;
			EnemyTarget enemyTarget = ResolveEnemyTargetForPlayer(targetPlayerId);
			Vector3 targetPos = enemyTarget?.position ?? (pos + mp.transform.forward * 10f);
			if (targetPlayerId != _session.LocalPlayerId)
			{
				FixNewestSnakeTarget(mp.transform, enemyTarget, targetPos);
			}
			MinosSnakesSynced++;
			SendBossState(BossOp.MinosProjectileShoot, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteByte(targetPlayerId);
				w.WriteVector3(pos);
				w.WriteVector3(targetPos);
			});
		}
	}

	private static void FixNewestSnakeTarget(Transform minosTr, EnemyTarget target, Vector3 targetPos)
	{
		if (minosTr == null || target == null)
		{
			return;
		}
		GoreZone goreZone = GoreZone.ResolveGoreZone(minosTr);
		if (goreZone == null || goreZone.transform.childCount == 0)
		{
			return;
		}
		Transform child = goreZone.transform.GetChild(goreZone.transform.childCount - 1);
		if (!(child == null))
		{
			Vector3 forward = targetPos - (minosTr.position + Vector3.up);
			if (forward.sqrMagnitude > 0.01f)
			{
				child.rotation = Quaternion.LookRotation(forward);
			}
			Projectile componentInChildren = child.GetComponentInChildren<Projectile>();
			if (componentInChildren != null)
			{
				componentInChildren.target = target;
			}
		}
	}

	public void HostMinosAirImpact(MinosPrime mp, bool isDropAttack, Vector3 prePos, Quaternion preRot)
	{
		if (_session.IsHost && !SyncScope.IsApplyingRemote && !(mp == null))
		{
			MinosAirImpactsSynced++;
			SendBossState(BossOp.MinosAirImpact, GetHostBossNetId(mp), delegate(NetWriter w)
			{
				w.WriteBool(isDropAttack);
				w.WriteVector3(prePos);
				w.WriteQuaternionCompact(preRot);
			});
		}
	}

	public void SendMinosGotParried(MinosPrime mp)
	{
		if (!_session.IsConnected || SyncScope.IsApplyingRemote || mp == null || MpRuntime.Instance?.Enemies == null)
		{
			return;
		}
		EnemyIdentifier component = mp.GetComponent<EnemyIdentifier>();
		if (component == null)
		{
			return;
		}
		uint netId = 0u;
		if (MpRuntime.Instance.Enemies.ByEid.TryGetValue(component, out var value) && value != null)
		{
			netId = value.NetId;
		}
		else if (_session.IsHost)
		{
			netId = GetHostBossNetId(mp);
		}
		if (netId == 0)
		{
			return;
		}
		MinosParriesSynced++;
		BossEventsSent++;
		if (_session.IsHost)
		{
			_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(17);
				w.WriteUInt(netId);
			});
		}
		else
		{
			_session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(17);
				w.WriteUInt(netId);
			});
		}
	}


        private void ApplyMinosPrimeOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            switch (op)
            {
		case BossOp.MinosAttack:
		{
			byte b13 = r.ReadByte();
			Vector3 pos7 = r.ReadVector3();
			Quaternion rot11 = r.ReadQuaternionCompact();
			MinosPrime component44 = eid.GetComponent<MinosPrime>();
			if (!(component44 == null) && !eid.dead)
			{
				SnapPose(st, pos7, rot11);
				switch (b13)
				{
				case 0:
					F_MpPrevCombo(component44) = MPAttack.Jump;
					component44.Boxing();
					break;
				case 1:
					F_MpPrevCombo(component44) = MPAttack.Jump;
					component44.Combo();
					break;
				case 2:
					M_MpDropkick?.Invoke(component44, null);
					break;
				case 3:
					M_MpUppercut?.Invoke(component44, null);
					break;
				case 4:
					M_MpJump?.Invoke(component44, null);
					break;
				case 5:
					M_MpProjectilePunch?.Invoke(component44, null);
					break;
				case 6:
					M_MpRiderKick?.Invoke(component44, null);
					break;
				case 7:
					M_MpDropAttack?.Invoke(component44, null);
					break;
				case 8:
					M_MpDownSwing?.Invoke(component44, null);
					break;
				}
				MinosAttacksSynced++;
			}
			break;
		}
		case BossOp.MinosTeleport:
		{
			Vector3 vector14 = r.ReadVector3();
			Quaternion rot4 = r.ReadQuaternionCompact();
			MinosPrime component20 = eid.GetComponent<MinosPrime>();
			if (!(component20 == null) && !eid.dead)
			{
				SnapPose(st, vector14, rot4);
				if (component20.swoosh != null)
				{
					UnityEngine.Object.Instantiate(component20.swoosh, vector14, Quaternion.identity);
				}
				MinosTeleportsSynced++;
			}
			break;
		}
		case BossOp.MinosEnrage:
		{
			MinosPrime component52 = eid.GetComponent<MinosPrime>();
			if (component52 != null && !F_MpEnraged(component52))
			{
				component52.Enrage();
			}
			break;
		}
		case BossOp.MinosDeath:
		{
			MinosPrime component11 = eid.GetComponent<MinosPrime>();
			if (component11 != null && F_MpActivated(component11))
			{
				component11.Death();
			}
			break;
		}
		case BossOp.MinosOutroEnd:
		{
			MinosPrime component63 = eid.GetComponent<MinosPrime>();
			if (component63 != null)
			{
				MinosOutroSynced++;
				component63.OutroEnd();
			}
			break;
		}
		case BossOp.MinosProjectileShoot:
		{
			byte b9 = r.ReadByte();
			Vector3 vector15 = r.ReadVector3();
			Vector3 targetPos = r.ReadVector3();
			MinosPrime component25 = eid.GetComponent<MinosPrime>();
			if (!(component25 == null) && !eid.dead)
			{
				if ((component25.transform.position - vector15).sqrMagnitude > 2.25f)
				{
					component25.transform.position = vector15;
				}
				EnemyTarget target2 = (eid.target = ResolveEnemyTargetForPlayer(b9));
				component25.ProjectileShoot();
				if (b9 != _session.LocalPlayerId)
				{
					FixNewestSnakeTarget(component25.transform, target2, targetPos);
				}
				MinosSnakesSynced++;
			}
			break;
		}
		case BossOp.MinosAirImpact:
		{
			bool flag7 = r.ReadBool();
			Vector3 pos6 = r.ReadVector3();
			Quaternion rot10 = r.ReadQuaternionCompact();
			MinosPrime component37 = eid.GetComponent<MinosPrime>();
			if (!(component37 == null) && !eid.dead)
			{
				SnapPose(st, pos6, rot10);
				component37.CancelInvoke(flag7 ? "DropAttackActivate" : "RiderKickActivate");
				if (flag7)
				{
					M_MpDropAttackActivate?.Invoke(component37, null);
				}
				else
				{
					M_MpRiderKickActivate?.Invoke(component37, null);
				}
				MinosAirImpactsSynced++;
			}
			break;
		}
		case BossOp.MinosGotParried:
		{
			MinosPrime component74 = eid.GetComponent<MinosPrime>();
			if (component74 != null && !eid.dead)
			{
				component74.GotParried();
				MinosParriesSynced++;
			}
			break;
		}
            }
        }
    }
}
