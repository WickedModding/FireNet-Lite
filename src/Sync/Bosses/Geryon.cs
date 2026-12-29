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
[HarmonyPatch(typeof(Geryon), "BowForward")]
internal static class Patch_Geryon_BowForward
{
	private static void Postfix(Geryon __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGeryonAttack(__instance, 1);
		}
	}
}

[HarmonyPatch(typeof(Geryon), "BowUp")]
internal static class Patch_Geryon_BowUp
{
	private static void Postfix(Geryon __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGeryonAttack(__instance, 0);
		}
	}
}

[HarmonyPatch(typeof(Geryon), "Death")]
internal static class Patch_Geryon_Death
{
	private static void Postfix(Geryon __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGeryonSimple(__instance, BossOp.GeryonDeath);
		}
	}
}

[HarmonyPatch(typeof(Geryon), "PalmProjectiles")]
internal static class Patch_Geryon_PalmProjectiles
{
	private static void Postfix(Geryon __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGeryonAttack(__instance, 3);
		}
	}
}

[HarmonyPatch(typeof(Geryon), "PickAttack")]
internal static class Patch_Geryon_PickAttack
{
	private static bool Prefix(Geryon __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(Geryon), "RandomizeDirection")]
internal static class Patch_Geryon_RandomizeDirection
{
	private static bool Prefix(Geryon __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(Geryon), "Stun")]
internal static class Patch_Geryon_Stun
{
	private static void Postfix(Geryon __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGeryonSimple(__instance, BossOp.GeryonStun);
		}
	}
}

[HarmonyPatch(typeof(Geryon), "Unstun")]
internal static class Patch_Geryon_Unstun
{
	private static void Postfix(Geryon __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGeryonSimple(__instance, BossOp.GeryonUnstun);
		}
	}
}

[HarmonyPatch(typeof(Geryon), "WaveClap")]
internal static class Patch_Geryon_WaveClap
{
	private static void Postfix(Geryon __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostGeryonAttack(__instance, 2);
		}
	}
}

    public sealed partial class BossSyncManager
    {
	public void HostGeryonAttack(Geryon g, byte attackId)
	{
		uint hostBossNetId = GetHostBossNetId(g);
		Vector3 pos = g.transform.position;
		Quaternion rot = g.transform.rotation;
		float heat = F_GeryonHeat(g);
		float stun = F_GeryonStunTime(g);
		bool p2 = F_GeryonSecondPhase(g);
		SendBossState(BossOp.GeryonAttack, hostBossNetId, delegate(NetWriter w)
		{
			w.WriteByte(attackId);
			w.WriteVector3(pos);
			w.WriteQuaternionCompact(rot);
			w.WriteFloat(heat);
			w.WriteFloat(stun);
			w.WriteBool(p2);
		});
	}

	public void HostGeryonSimple(Geryon g, BossOp op)
	{
		bool p2 = F_GeryonSecondPhase(g);
		float stun = F_GeryonStunTime(g);
		SendBossState(op, GetHostBossNetId(g), delegate(NetWriter w)
		{
			w.WriteFloat(stun);
			w.WriteBool(p2);
		});
	}


        private void ApplyGeryonOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            switch (op)
            {
		case BossOp.GeryonAttack:
		{
			byte b16 = r.ReadByte();
			Vector3 pos8 = r.ReadVector3();
			Quaternion rot12 = r.ReadQuaternionCompact();
			float num6 = r.ReadFloat();
			float num7 = r.ReadFloat();
			bool flag10 = r.ReadBool();
			Geryon component46 = eid.GetComponent<Geryon>();
			if (!(component46 == null) && !eid.dead)
			{
				SnapPose(st, pos8, rot12);
				F_GeryonHeat(component46) = num6;
				F_GeryonStunTime(component46) = num7;
				F_GeryonSecondPhase(component46) = flag10;
				switch (b16)
				{
				case 0:
					M_GeryonBowUp?.Invoke(component46, null);
					break;
				case 1:
					M_GeryonBowForward?.Invoke(component46, null);
					break;
				case 2:
					M_GeryonWaveClap?.Invoke(component46, null);
					break;
				case 3:
					M_GeryonPalmProjectiles?.Invoke(component46, null);
					break;
				}
			}
			break;
		}
		case BossOp.GeryonStun:
		{
			float num4 = r.ReadFloat();
			bool flag9 = r.ReadBool();
			Geryon component42 = eid.GetComponent<Geryon>();
			if (component42 != null && !eid.dead)
			{
				F_GeryonStunTime(component42) = num4;
				F_GeryonSecondPhase(component42) = flag9;
				M_GeryonStun?.Invoke(component42, null);
			}
			break;
		}
		case BossOp.GeryonUnstun:
		{
			r.ReadFloat();
			bool flag8 = r.ReadBool();
			Geryon component38 = eid.GetComponent<Geryon>();
			if (component38 != null && !eid.dead)
			{
				F_GeryonSecondPhase(component38) = flag8;
				M_GeryonUnstun?.Invoke(component38, null);
			}
			break;
		}
		case BossOp.GeryonDeath:
		{
			r.ReadFloat();
			r.ReadBool();
			Geryon component36 = eid.GetComponent<Geryon>();
			if (component36 != null)
			{
				component36.Death();
			}
			break;
		}
            }
        }
    }
}
