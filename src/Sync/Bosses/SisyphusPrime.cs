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
[HarmonyPatch(typeof(SisyphusPrime), "AirKick")]
internal static class Patch_SisyphusPrime_AirKick
{
	private static bool Prefix(SisyphusPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(SisyphusPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostSisyphusAttack(__instance, 6);
		}
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "AirStomp")]
internal static class Patch_SisyphusPrime_AirStomp
{
	private static bool Prefix(SisyphusPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(SisyphusPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostSisyphusAttack(__instance, 5);
		}
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "CancelIntoSecondary")]
internal static class Patch_SisyphusPrime_CancelSec
{
	private static bool Prefix(SisyphusPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "Chop")]
internal static class Patch_SisyphusPrime_Chop
{
	private static bool Prefix(SisyphusPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(SisyphusPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostSisyphusAttack(__instance, 3);
		}
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "Clap")]
internal static class Patch_SisyphusPrime_Clap
{
	private static bool Prefix(SisyphusPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(SisyphusPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostSisyphusAttack(__instance, 4);
		}
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "Death")]
internal static class Patch_SisyphusPrime_Death
{
	private static void Prefix(SisyphusPrime __instance, out bool __state)
	{
		__state = __instance != null && BossSyncManager.F_SpActivated(__instance);
	}

	private static void Postfix(SisyphusPrime __instance, bool __state)
	{
		if (__state && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostSisyphusSimple(__instance, BossOp.SisyphusDeath);
		}
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "DelayedExplosion")]
internal static class Patch_SisyphusPrime_DelayedExplosion
{
	private static bool Prefix(SisyphusPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(SisyphusPrime __instance, bool __runOriginal, Vector3 target)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostSisyphusDelayedExplosion(__instance, target);
		}
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "DropAttackActivate")]
internal static class Patch_SisyphusPrime_DropAttackActivate
{
	private static bool Prefix(SisyphusPrime __instance, out MpPoseState __state)
	{
		__state = ((__instance != null) ? new MpPoseState
		{
			Pos = __instance.transform.position,
			Rot = __instance.transform.rotation
		} : default(MpPoseState));
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(SisyphusPrime __instance, bool __runOriginal, MpPoseState __state)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostSisyphusDropAttack(__instance, __state.Pos, __state.Rot);
		}
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "Enrage")]
internal static class Patch_SisyphusPrime_Enrage
{
	private static bool Prefix(SisyphusPrime __instance)
	{
		if (BossSyncManager.ShouldBlockClientAi(__instance))
		{
			return false;
		}
		if (!(__instance == null))
		{
			return !BossSyncManager.F_SpEnraged(__instance);
		}
		return true;
	}

	private static void Postfix(SisyphusPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && !(MpRuntime.Instance == null) && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostSisyphusSimple(__instance, BossOp.SisyphusEnrage);
		}
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "ExplodeAttack")]
internal static class Patch_SisyphusPrime_ExplodeAttack
{
	private static bool Prefix(SisyphusPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(SisyphusPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostSisyphusAttack(__instance, 2);
		}
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "GotParried")]
internal static class Patch_SisyphusPrime_GotParried
{
	private static void Postfix(SisyphusPrime __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
		{
			MpRuntime.Instance.Bosses?.SendSisyphusGotParried(__instance);
		}
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "OutroEnd")]
internal static class Patch_SisyphusPrime_OutroEnd
{
	private static void Postfix(SisyphusPrime __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostSisyphusSimple(__instance, BossOp.SisyphusOutroEnd);
		}
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "PickAnyAttack")]
internal static class Patch_SisyphusPrime_PickAny
{
	private static bool Prefix(SisyphusPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "PickPrimaryAttack", new Type[] { })]
internal static class Patch_SisyphusPrime_PickPrimary
{
	private static bool Prefix(SisyphusPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "PickSecondaryAttack", new Type[] { })]
internal static class Patch_SisyphusPrime_PickSecondary
{
	private static bool Prefix(SisyphusPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "StompCombo")]
internal static class Patch_SisyphusPrime_StompCombo
{
	private static bool Prefix(SisyphusPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(SisyphusPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostSisyphusAttack(__instance, 1);
		}
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "Taunt")]
internal static class Patch_SisyphusPrime_Taunt
{
	private static bool Prefix(SisyphusPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(SisyphusPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostSisyphusAttack(__instance, 7);
		}
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "Teleport", new Type[]
{
	typeof(Vector3),
	typeof(Vector3)
})]
internal static class Patch_SisyphusPrime_Teleport
{
	private static bool Prefix(SisyphusPrime __instance)
	{
		if (BossSyncManager.SuppressNextSisyphusTeleport)
		{
			return false;
		}
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(SisyphusPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && !(MpRuntime.Instance == null) && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostSisyphusTeleport(__instance);
		}
	}
}

[HarmonyPatch(typeof(SisyphusPrime), "UppercutCombo")]
internal static class Patch_SisyphusPrime_UppercutCombo
{
	private static bool Prefix(SisyphusPrime __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(SisyphusPrime __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostSisyphusAttack(__instance, 0);
		}
	}
}

    public sealed partial class BossSyncManager
    {
	public void HostSisyphusAttack(SisyphusPrime sp, byte attackId)
	{
		uint hostBossNetId = GetHostBossNetId(sp);
		if (hostBossNetId != 0)
		{
			byte targetPlayerId = GetTargetPlayerIdForBoss(hostBossNetId);
			Vector3 pos = sp.transform.position;
			Quaternion rot = sp.transform.rotation;
			SisyphusAttacksSynced++;
			SendBossState(BossOp.SisyphusAttack, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteByte(attackId);
				w.WriteByte(targetPlayerId);
				w.WriteVector3(pos);
				w.WriteQuaternionCompact(rot);
			});
		}
	}

	public void HostSisyphusTeleport(SisyphusPrime sp)
	{
		uint hostBossNetId = GetHostBossNetId(sp);
		if (hostBossNetId != 0)
		{
			Vector3 pos = sp.transform.position;
			Quaternion rot = sp.transform.rotation;
			SisyphusTeleportsSynced++;
			SendBossState(BossOp.SisyphusTeleport, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteVector3(pos);
				w.WriteQuaternionCompact(rot);
			});
		}
	}

	public void HostSisyphusSimple(SisyphusPrime sp, BossOp op)
	{
		switch (op)
		{
		case BossOp.SisyphusEnrage:
			SisyphusEnragesSynced++;
			break;
		case BossOp.SisyphusOutroEnd:
			SisyphusOutroSynced++;
			break;
		}
		SendBossState(op, GetHostBossNetId(sp));
	}

	public void HostSisyphusDelayedExplosion(SisyphusPrime sp, Vector3 targetPos)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || sp == null)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(sp);
		if (hostBossNetId != 0)
		{
			SisyphusExplosionsSynced++;
			SendBossState(BossOp.SisyphusDelayedExplosion, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteVector3(targetPos);
			});
		}
	}

	public void HostSisyphusDropAttack(SisyphusPrime sp, Vector3 prePos, Quaternion preRot)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || sp == null)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(sp);
		if (hostBossNetId != 0)
		{
			SisyphusAirImpactsSynced++;
			SendBossState(BossOp.SisyphusDropAttack, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteVector3(prePos);
				w.WriteQuaternionCompact(preRot);
			});
		}
	}

	public void SendSisyphusGotParried(SisyphusPrime sp)
	{
		if (!_session.IsConnected || SyncScope.IsApplyingRemote || sp == null || MpRuntime.Instance?.Enemies == null)
		{
			return;
		}
		EnemyIdentifier component = sp.GetComponent<EnemyIdentifier>();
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
			netId = GetHostBossNetId(sp);
		}
		if (netId == 0)
		{
			return;
		}
		SisyphusParriesSynced++;
		BossEventsSent++;
		if (_session.IsHost)
		{
			_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(27);
				w.WriteUInt(netId);
			});
		}
		else
		{
			_session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(27);
				w.WriteUInt(netId);
			});
		}
	}


        private void ApplySisyphusPrimeOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            switch (op)
            {
		case BossOp.SisyphusAttack:
		{
			byte b17 = r.ReadByte();
			byte playerId9 = r.ReadByte();
			Vector3 pos12 = r.ReadVector3();
			Quaternion rot17 = r.ReadQuaternionCompact();
			SisyphusPrime component68 = eid.GetComponent<SisyphusPrime>();
			if (component68 == null || eid.dead)
			{
				break;
			}
			eid.target = ResolveEnemyTargetForPlayer(playerId9);
			SnapPose(st, pos12, rot17);
			SuppressNextSisyphusTeleport = true;
			try
			{
				switch (b17)
				{
				case 0:
					component68.UppercutCombo();
					break;
				case 1:
					component68.StompCombo();
					break;
				case 2:
					M_SpExplodeAttack?.Invoke(component68, null);
					break;
				case 3:
					M_SpChop?.Invoke(component68, null);
					break;
				case 4:
					M_SpClap?.Invoke(component68, null);
					break;
				case 5:
					M_SpAirStomp?.Invoke(component68, null);
					break;
				case 6:
					M_SpAirKick?.Invoke(component68, null);
					break;
				case 7:
					component68.Taunt();
					break;
				}
			}
			finally
			{
				SuppressNextSisyphusTeleport = false;
			}
			SnapPose(st, pos12, rot17);
			SisyphusAttacksSynced++;
			break;
		}
		case BossOp.SisyphusTeleport:
		{
			Vector3 vector17 = r.ReadVector3();
			Quaternion rot8 = r.ReadQuaternionCompact();
			SisyphusPrime component32 = eid.GetComponent<SisyphusPrime>();
			if (!(component32 == null) && !eid.dead)
			{
				SnapPose(st, vector17, rot8);
				if (component32.swoosh != null)
				{
					UnityEngine.Object.Instantiate(component32.swoosh, vector17, Quaternion.identity);
				}
				SisyphusTeleportsSynced++;
			}
			break;
		}
		case BossOp.SisyphusEnrage:
		{
			SisyphusPrime component40 = eid.GetComponent<SisyphusPrime>();
			if (component40 != null && !F_SpEnraged(component40))
			{
				component40.Enrage();
				SisyphusEnragesSynced++;
			}
			break;
		}
		case BossOp.SisyphusDeath:
		{
			SisyphusPrime component26 = eid.GetComponent<SisyphusPrime>();
			if (component26 != null && F_SpActivated(component26))
			{
				component26.Death();
			}
			break;
		}
		case BossOp.SisyphusOutroEnd:
		{
			SisyphusPrime component17 = eid.GetComponent<SisyphusPrime>();
			if (component17 != null)
			{
				SisyphusOutroSynced++;
				component17.OutroEnd();
			}
			break;
		}
		case BossOp.SisyphusDelayedExplosion:
		{
			Vector3 target3 = r.ReadVector3();
			SisyphusPrime component75 = eid.GetComponent<SisyphusPrime>();
			if (!(component75 == null) && !eid.dead)
			{
				component75.DelayedExplosion(target3);
				SisyphusExplosionsSynced++;
			}
			break;
		}
		case BossOp.SisyphusDropAttack:
		{
			Vector3 pos10 = r.ReadVector3();
			Quaternion rot14 = r.ReadQuaternionCompact();
			SisyphusPrime component60 = eid.GetComponent<SisyphusPrime>();
			if (!(component60 == null) && !eid.dead)
			{
				SnapPose(st, pos10, rot14);
				M_SpDropAttackActivate?.Invoke(component60, null);
				SisyphusAirImpactsSynced++;
			}
			break;
		}
		case BossOp.SisyphusGotParried:
		{
			SisyphusPrime component57 = eid.GetComponent<SisyphusPrime>();
			if (component57 != null && !eid.dead)
			{
				component57.GotParried();
				SisyphusParriesSynced++;
			}
			break;
		}
            }
        }
    }
}
