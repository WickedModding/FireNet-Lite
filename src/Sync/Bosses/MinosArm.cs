using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Enemies
{
[HarmonyPatch(typeof(MinosArm), "Start")]
internal static class Patch_MinosArm_Start
{
	private static void Postfix(MinosArm __instance)
	{
		if (__instance != null && __instance.TryGetComponent<EnemyIdentifier>(out EnemyIdentifier eid) && eid != null)
		{
			eid.dontCountAsKills = true;
		}
	}
}

[HarmonyPatch(typeof(MinosArm), "EndEncounter")]
internal static class Patch_MinosArm_EndEncounter
{
	private static bool Prefix(MinosArm __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosArm __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosArmAction(__instance, 5);
		}
	}
}

[HarmonyPatch(typeof(MinosArm), "Flinch")]
internal static class Patch_MinosArm_Flinch
{
	private static readonly AccessTools.FieldRef<MinosArm, float> SpeedStateRef = AccessTools.FieldRefAccess<MinosArm, float>("speedState");

	private static bool Prefix(MinosArm __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosArm __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostMinosArmAction(__instance, 3, SpeedStateRef(__instance));
		}
	}
}

[HarmonyPatch(typeof(MinosArm), "Retreat")]
internal static class Patch_MinosArm_Retreat
{
	private static bool Prefix(MinosArm __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosArm __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosArmAction(__instance, 4);
		}
	}
}

[HarmonyPatch(typeof(MinosArm), "Slam")]
internal static class Patch_MinosArm_Slam
{
	private static bool Prefix(MinosArm __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosArm __instance, bool __runOriginal, int type)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosArmSlamWave(__instance, type);
		}
	}
}

[HarmonyPatch(typeof(MinosArm), "SlamDown")]
internal static class Patch_MinosArm_SlamDown
{
	private static bool Prefix(MinosArm __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosArm __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosArmAction(__instance, 0);
		}
	}
}

[HarmonyPatch(typeof(MinosArm), "SlamLeft")]
internal static class Patch_MinosArm_SlamLeft
{
	private static bool Prefix(MinosArm __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosArm __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosArmAction(__instance, 1);
		}
	}
}

[HarmonyPatch(typeof(MinosArm), "SlamRight")]
internal static class Patch_MinosArm_SlamRight
{
	private static bool Prefix(MinosArm __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosArm __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosArmAction(__instance, 2);
		}
	}
}

[HarmonyPatch(typeof(MinosArm), "StartEncounter")]
internal static class Patch_MinosArm_StartEncounter
{
	private static bool Prefix(MinosArm __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosArm __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosArmAction(__instance, 6);
		}
	}
}

[HarmonyPatch(typeof(MinosArm), "Update")]
internal static class Patch_MinosArm_Update
{
	private static bool Prefix(MinosArm __instance)
	{
		if (BossSyncManager.ShouldBlockClientAi(__instance))
		{
			if (__instance != null && BossSyncManager.F_MaShaking(__instance) && MonoSingleton<CameraController>.Instance != null)
			{
				MonoSingleton<CameraController>.Instance.CameraShake(0.25f);
			}
			return false;
		}
		return true;
	}
}

    public sealed partial class BossSyncManager
    {
	public void HostMinosArmAction(MinosArm ma, byte subOp, float speedState = 0f)
	{
		if (_session.IsHost && !SyncScope.IsApplyingRemote && !(ma == null))
		{
			MinosArmActionsSynced++;
			SendBossState(BossOp.MinosArmAction, GetHostBossNetId(ma), delegate(NetWriter w)
			{
				w.WriteByte(subOp);
				w.WriteFloat(speedState);
			});
		}
	}

	public void HostMinosArmSlamWave(MinosArm ma, int type)
	{
		if (_session.IsHost && !SyncScope.IsApplyingRemote && !(ma == null))
		{
			MinosArmWavesSynced++;
			SendBossState(BossOp.MinosArmSlamWave, GetHostBossNetId(ma), delegate(NetWriter w)
			{
				w.WriteInt(type);
			});
		}
	}

        private void ApplyMinosArmOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            switch (op)
            {
		case BossOp.MinosArmAction:
		{
			byte b12 = r.ReadByte();
			float num3 = r.ReadFloat();
			MinosArm component39 = eid.GetComponent<MinosArm>();
			if (component39 == null)
			{
				break;
			}
			if (F_MaAnim(component39) == null)
			{
				F_MaAnim(component39) = component39.GetComponent<Animator>();
			}
			switch (b12)
			{
			case 0:
				M_MaSlamDown?.Invoke(component39, null);
				break;
			case 1:
				M_MaSlamLeft?.Invoke(component39, null);
				break;
			case 2:
				M_MaSlamRight?.Invoke(component39, null);
				break;
			case 3:
			{
				F_MaSpeedState(component39) = num3;
				Animator animator = F_MaAnim(component39);
				if (animator != null)
				{
					animator.speed = F_MaOrigAnimSpeed(component39) * (1f + num3 / 4f);
				}
				M_MaFlinch?.Invoke(component39, null);
				break;
			}
			case 4:
				component39.Retreat();
				break;
			case 5:
				component39.EndEncounter();
				break;
			case 6:
				component39.StartEncounter();
				break;
			}
			MinosArmActionsSynced++;
			break;
		}
		case BossOp.MinosArmSlamWave:
		{
			int type = r.ReadInt();
			MinosArm component34 = eid.GetComponent<MinosArm>();
			if (!(component34 == null))
			{
				component34.Slam(type);
				MinosArmWavesSynced++;
			}
			break;
		}
            }
        }
    }
}
