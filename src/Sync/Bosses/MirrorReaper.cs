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
[HarmonyPatch(typeof(MirrorReaper), "Death")]
internal static class Patch_MirrorReaper_Death
{
	private static void Postfix(MirrorReaper __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMirrorReaperSimple(__instance, BossOp.MirrorReaperDeath);
		}
	}
}

[HarmonyPatch(typeof(MirrorReaper), "GroundWave")]
internal static class Patch_MirrorReaper_GroundWave
{
	private static void Postfix(MirrorReaper __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMirrorReaperAttack(__instance, 3);
		}
	}
}

[HarmonyPatch(typeof(MirrorReaper), "PickMeleeAttack")]
internal static class Patch_MirrorReaper_PickMelee
{
	private static bool Prefix(MirrorReaper __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(MirrorReaper), "PickRangedAttack")]
internal static class Patch_MirrorReaper_PickRanged
{
	private static bool Prefix(MirrorReaper __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

[HarmonyPatch(typeof(MirrorReaper), "ProjectileBarrage")]
internal static class Patch_MirrorReaper_ProjectileBarrage
{
	private static void Postfix(MirrorReaper __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMirrorReaperAttack(__instance, 4);
		}
	}
}

[HarmonyPatch(typeof(MirrorReaper), "SwingSpree")]
internal static class Patch_MirrorReaper_SwingSpree
{
	private static void Postfix(MirrorReaper __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMirrorReaperAttack(__instance, 2);
		}
	}
}

[HarmonyPatch(typeof(MirrorReaper), "SwingTriple")]
internal static class Patch_MirrorReaper_SwingTriple
{
	private static void Postfix(MirrorReaper __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMirrorReaperAttack(__instance, 0);
		}
	}
}

[HarmonyPatch(typeof(MirrorReaper), "SwingVertical")]
internal static class Patch_MirrorReaper_SwingVertical
{
	private static void Postfix(MirrorReaper __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMirrorReaperAttack(__instance, 1);
		}
	}
}

[HarmonyPatch(typeof(MirrorReaper), "Teleport", new Type[] { })]
internal static class Patch_MirrorReaper_Teleport
{
	private static bool Prefix(MirrorReaper __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MirrorReaper __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMirrorReaperTeleport(__instance);
		}
	}
}

[HarmonyPatch(typeof(MirrorReaper), "TeleportNow")]
internal static class Patch_MirrorReaper_TeleportNow
{
	private static void Postfix(MirrorReaper __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMirrorReaperTeleport(__instance);
		}
	}
}

[HarmonyPatch(typeof(MirrorReaper), "Teleport", new Type[] { typeof(Vector3) })]
internal static class Patch_MirrorReaper_TeleportPos
{
	private static bool Prefix(MirrorReaper __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MirrorReaper __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMirrorReaperTeleport(__instance);
		}
	}
}

    public sealed partial class BossSyncManager
    {
	public void HostMirrorReaperAttack(MirrorReaper mr, byte attackId)
	{
		uint hostBossNetId = GetHostBossNetId(mr);
		Vector3 pos = mr.transform.position;
		Quaternion rot = mr.transform.rotation;
		SendBossState(BossOp.MirrorReaperAttack, hostBossNetId, delegate(NetWriter w)
		{
			w.WriteByte(attackId);
			w.WriteVector3(pos);
			w.WriteQuaternionCompact(rot);
		});
	}

	public void HostMirrorReaperTeleport(MirrorReaper mr)
	{
		uint hostBossNetId = GetHostBossNetId(mr);
		Vector3 pos = mr.transform.position;
		Quaternion rot = mr.transform.rotation;
		SendBossState(BossOp.MirrorReaperTeleport, hostBossNetId, delegate(NetWriter w)
		{
			w.WriteVector3(pos);
			w.WriteQuaternionCompact(rot);
		});
	}

	public void HostMirrorReaperSimple(MirrorReaper mr, BossOp op)
	{
		SendBossState(op, GetHostBossNetId(mr));
	}


        private void ApplyMirrorReaperOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            switch (op)
            {
		case BossOp.MirrorReaperAttack:
		{
			byte b7 = r.ReadByte();
			Vector3 pos2 = r.ReadVector3();
			Quaternion rot3 = r.ReadQuaternionCompact();
			MirrorReaper component18 = eid.GetComponent<MirrorReaper>();
			if (!(component18 == null) && !eid.dead)
			{
				SnapPose(st, pos2, rot3);
				switch (b7)
				{
				case 0:
					M_MrSwingTriple?.Invoke(component18, null);
					break;
				case 1:
					M_MrSwingVertical?.Invoke(component18, null);
					break;
				case 2:
					M_MrSwingSpree?.Invoke(component18, null);
					break;
				case 3:
					M_MrGroundWave?.Invoke(component18, null);
					break;
				case 4:
					M_MrProjectileBarrage?.Invoke(component18, null);
					break;
				}
			}
			break;
		}
		case BossOp.MirrorReaperTeleport:
		{
			Vector3 vector7 = r.ReadVector3();
			Quaternion rot = r.ReadQuaternionCompact();
			MirrorReaper component12 = eid.GetComponent<MirrorReaper>();
			if (!(component12 == null) && !eid.dead)
			{
				SnapPose(st, vector7, rot);
				M_MrTeleportPos?.Invoke(component12, new object[1] { vector7 });
			}
			break;
		}
		case BossOp.MirrorReaperDeath:
		{
			MirrorReaper component10 = eid.GetComponent<MirrorReaper>();
			if (component10 != null)
			{
				component10.Death();
			}
			break;
		}
            }
        }
    }
}
