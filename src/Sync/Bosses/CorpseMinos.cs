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
[HarmonyPatch(typeof(MinosBoss), "BlackHole")]
internal static class Patch_MinosBoss_BlackHole
{
	private static bool Prefix(MinosBoss __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosBoss __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostMinosBossBlackHole(__instance, 0, __instance.transform.position, __instance.transform.rotation);
		}
	}
}

[HarmonyPatch(typeof(MinosBoss), "DeathOver")]
internal static class Patch_MinosBoss_DeathOver
{
	private static bool Prefix(MinosBoss __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosBoss __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosBossDeath(__instance, isDeathOver: true);
		}
	}
}

[HarmonyPatch(typeof(MinosBoss), "GotParried")]
internal static class Patch_MinosBoss_GotParried
{
	private static void Postfix(MinosBoss __instance)
	{
		if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected && __instance != null)
		{
			MpRuntime.Instance.Bosses?.SendMinosBossGotParried(__instance);
		}
	}
}

[HarmonyPatch(typeof(MinosBoss), "LaunchBlackHole")]
internal static class Patch_MinosBoss_LaunchBlackHole
{
	private static bool Prefix(MinosBoss __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosBoss __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && !(MpRuntime.Instance == null) && MpRuntime.Instance.Session.IsHost && !(__instance == null))
		{
			BlackHoleProjectile blackHoleProjectile = BossSyncManager.F_MbCurrentBh(__instance);
			Vector3 pos = ((blackHoleProjectile != null) ? blackHoleProjectile.transform.position : ((__instance.blackHoleSpawnPos != null) ? __instance.blackHoleSpawnPos.position : __instance.transform.position));
			Quaternion rot = ((blackHoleProjectile != null) ? blackHoleProjectile.transform.rotation : Quaternion.identity);
			MpRuntime.Instance.Bosses?.HostMinosBossBlackHole(__instance, 2, pos, rot);
		}
	}
}

[HarmonyPatch(typeof(MinosBoss), "PhaseChange")]
internal static class Patch_MinosBoss_PhaseChange
{
	private static bool Prefix(MinosBoss __instance, int targetPhase, out bool __state)
	{
		__state = __instance != null && __instance.phase >= targetPhase;
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosBoss __instance, int targetPhase, bool __runOriginal, bool __state)
	{
		if (__runOriginal && !__state && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null && __instance.phase == targetPhase)
		{
			MpRuntime.Instance.Bosses?.HostMinosBossPhaseChange(__instance, targetPhase);
		}
	}
}

[HarmonyPatch(typeof(MinosBoss), "SlamLeft")]
internal static class Patch_MinosBoss_SlamLeft
{
	private static bool Prefix(MinosBoss __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosBoss __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosBossAttack(__instance, 1);
		}
	}
}

[HarmonyPatch(typeof(MinosBoss), "SlamMiddle")]
internal static class Patch_MinosBoss_SlamMiddle
{
	private static bool Prefix(MinosBoss __instance, out float __state)
	{
		__state = ((__instance != null) ? BossSyncManager.F_MbLowMiddleChance(__instance) : 0.5f);
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosBoss __instance, bool __runOriginal, float __state)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && !(MpRuntime.Instance == null) && MpRuntime.Instance.Session.IsHost && !(__instance == null))
		{
			byte subAtk = (byte)((BossSyncManager.F_MbLowMiddleChance(__instance) > __state) ? 2 : 3);
			MpRuntime.Instance.Bosses?.HostMinosBossAttack(__instance, subAtk);
		}
	}
}

[HarmonyPatch(typeof(MinosBoss), "SlamRight")]
internal static class Patch_MinosBoss_SlamRight
{
	private static bool Prefix(MinosBoss __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosBoss __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosBossAttack(__instance, 0);
		}
	}
}

[HarmonyPatch(typeof(MinosBoss), "SpawnBlackHole")]
internal static class Patch_MinosBoss_SpawnBlackHole
{
	private static bool Prefix(MinosBoss __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosBoss __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && !(MpRuntime.Instance == null) && MpRuntime.Instance.Session.IsHost && !(__instance == null))
		{
			BlackHoleProjectile blackHoleProjectile = BossSyncManager.F_MbCurrentBh(__instance);
			if (blackHoleProjectile != null)
			{
				MpRuntime.Instance.Bosses?.HostMinosBossBlackHole(__instance, 1, blackHoleProjectile.transform.position, blackHoleProjectile.transform.rotation);
			}
		}
	}
}

[HarmonyPatch(typeof(MinosBoss), "SpawnParasites")]
internal static class Patch_MinosBoss_SpawnParasites
{
	private static bool Prefix(MinosBoss __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosBoss __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosBossSpawnParasites(__instance);
		}
	}
}

[HarmonyPatch(typeof(MinosBoss), "SpecialDeath")]
internal static class Patch_MinosBoss_SpecialDeath
{
	private static bool Prefix(MinosBoss __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(MinosBoss __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostMinosBossDeath(__instance, isDeathOver: false);
		}
	}
}

[HarmonyPatch(typeof(MinosBoss), "Update")]
internal static class Patch_MinosBoss_Update
{
	private static bool Prefix(MinosBoss __instance)
	{
		if (BossSyncManager.ShouldBlockClientAi(__instance))
		{
			if (__instance != null && BossSyncManager.F_MbDead(__instance))
			{
				Animator animator = BossSyncManager.F_MbAnim(__instance);
				if (animator != null && !animator.GetCurrentAnimatorStateInfo(0).IsName("Death"))
				{
					animator.Play("Death");
				}
			}
			return false;
		}
		return true;
	}
}

[HarmonyPatch(typeof(Parasite), "Shoot1")]
internal static class Patch_Parasite_Shoot1
{
	private static bool Prefix(Parasite __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Parasite __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostParasiteAction(__instance, 0);
		}
	}
}

[HarmonyPatch(typeof(Parasite), "Shoot2")]
internal static class Patch_Parasite_Shoot2
{
	private static bool Prefix(Parasite __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Parasite __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
		{
			MpRuntime.Instance.Bosses?.HostParasiteAction(__instance, 1);
		}
	}
}

[HarmonyPatch(typeof(Parasite), "ShootProjectile")]
internal static class Patch_Parasite_ShootProjectile
{
	private static bool Prefix(Parasite __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}

	private static void Postfix(Parasite __instance, bool __runOriginal)
	{
		if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost && __instance != null)
		{
			MpRuntime.Instance.Bosses?.HostParasiteAction(__instance, 2, BossSyncManager.F_ParShootType(__instance));
		}
	}
}

[HarmonyPatch(typeof(Parasite), "Update")]
internal static class Patch_Parasite_Update
{
	private static bool Prefix(Parasite __instance)
	{
		return !BossSyncManager.ShouldBlockClientAi(__instance);
	}
}

    public sealed partial class BossSyncManager
    {
	public void HostMinosBossPhaseChange(MinosBoss mb, int phase)
	{
		SendBossState(BossOp.MinosBossPhaseChange, GetHostBossNetId(mb), delegate(NetWriter w)
		{
			w.WriteInt(phase);
		});
	}

	public void HostMinosBossAttack(MinosBoss mb, byte subAtk)
	{
		if (_session.IsHost && !SyncScope.IsApplyingRemote && !(mb == null))
		{
			MinosBossAttacksSynced++;
			SendBossState(BossOp.MinosBossAttack, GetHostBossNetId(mb), delegate(NetWriter w)
			{
				w.WriteByte(subAtk);
			});
		}
	}

	public void HostMinosBossBlackHole(MinosBoss mb, byte subOp, Vector3 pos, Quaternion rot)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || mb == null)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(mb);
		if (hostBossNetId != 0)
		{
			byte targetPlayerId = _session.LocalPlayerId;
			if (MpRuntime.Instance?.Enemies != null && MpRuntime.Instance.Enemies.ByNetId.TryGetValue(hostBossNetId, out var value) && value != null && value.TargetPlayerId != byte.MaxValue)
			{
				targetPlayerId = value.TargetPlayerId;
			}
			MinosBossBlackHolesSynced++;
			SendBossState(BossOp.MinosBossBlackHole, hostBossNetId, delegate(NetWriter w)
			{
				w.WriteByte(subOp);
				w.WriteByte(targetPlayerId);
				w.WriteVector3(pos);
				w.WriteQuaternionCompact(rot);
			});
		}
	}

	public void SendMinosBossGotParried(MinosBoss mb)
	{
		if (!_session.IsConnected || SyncScope.IsApplyingRemote || mb == null || MpRuntime.Instance?.Enemies == null)
		{
			return;
		}
		EnemyIdentifier component = mb.GetComponent<EnemyIdentifier>();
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
			netId = GetHostBossNetId(mb);
		}
		if (netId == 0)
		{
			return;
		}
		MinosBossParriesSynced++;
		BossEventsSent++;
		if (_session.IsHost)
		{
			_session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(57);
				w.WriteUInt(netId);
			});
		}
		else
		{
			_session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, delegate(NetWriter w)
			{
				w.WriteByte(57);
				w.WriteUInt(netId);
			});
		}
	}

	public void HostMinosBossSpawnParasites(MinosBoss mb)
	{
		if (_session.IsHost && !SyncScope.IsApplyingRemote && !(mb == null))
		{
			SendBossState(BossOp.MinosBossSpawnParasites, GetHostBossNetId(mb));
		}
	}

	public void HostMinosBossDeath(MinosBoss mb, bool isDeathOver)
	{
		if (_session.IsHost && !SyncScope.IsApplyingRemote && !(mb == null))
		{
			MinosBossDeathsSynced++;
			SendBossState(BossOp.MinosBossDeath, GetHostBossNetId(mb), delegate(NetWriter w)
			{
				w.WriteBool(isDeathOver);
			});
		}
	}

	public void HostParasiteAction(Parasite p, byte subOp, int shootType = 0)
	{
		if (!_session.IsHost || SyncScope.IsApplyingRemote || p == null || p.parent == null)
		{
			return;
		}
		MinosBoss component = p.parent.GetComponent<MinosBoss>();
		if (component == null || component.parasites == null)
		{
			return;
		}
		int idx = Array.IndexOf(component.parasites, p);
		if (idx < 0 || idx > 255)
		{
			return;
		}
		uint hostBossNetId = GetHostBossNetId(component);
		if (hostBossNetId == 0)
		{
			return;
		}
		byte targetPlayerId = _session.LocalPlayerId;
		if (MpRuntime.Instance?.Enemies != null && MpRuntime.Instance.Enemies.ByNetId.TryGetValue(hostBossNetId, out var value) && value != null && value.TargetPlayerId != byte.MaxValue)
		{
			targetPlayerId = value.TargetPlayerId;
		}
		Vector3 targetPos = ResolveEnemyTargetForPlayer(targetPlayerId)?.position ?? (p.transform.position + p.transform.forward * 10f);
		if (subOp == 2)
		{
			MinosParasiteShotsSynced++;
		}
		SendBossState(BossOp.MinosParasiteAction, hostBossNetId, delegate(NetWriter w)
		{
			w.WriteByte((byte)idx);
			w.WriteByte(subOp);
			if (subOp == 2)
			{
				w.WriteInt(shootType);
				w.WriteByte(targetPlayerId);
				w.WriteVector3(targetPos);
			}
		});
	}


        private void ApplyCorpseMinosOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            switch (op)
            {
		case BossOp.MinosBossPhaseChange:
		{
			int num8 = r.ReadInt();
			MinosBoss component49 = eid.GetComponent<MinosBoss>();
			if (component49 != null && !eid.dead && component49.phase < num8)
			{
				M_MinosBossPhase?.Invoke(component49, new object[1] { num8 });
			}
			break;
		}
		case BossOp.MinosBossAttack:
		{
			byte b10 = r.ReadByte();
			MinosBoss component29 = eid.GetComponent<MinosBoss>();
			if (component29 == null || eid.dead)
			{
				break;
			}
			if (F_MbAnim(component29) == null)
			{
				F_MbAnim(component29) = component29.GetComponent<Animator>();
			}
			switch (b10)
			{
			case 0:
				M_MbSlamRight?.Invoke(component29, null);
				break;
			case 1:
				M_MbSlamLeft?.Invoke(component29, null);
				break;
			case 2:
			case 3:
				F_MbInAction(component29) = true;
				if (component29.windupSound != null && component29.head != null)
				{
					UnityEngine.Object.Instantiate(component29.windupSound, component29.head);
				}
				if (F_MbAnim(component29) != null)
				{
					F_MbAnim(component29).SetTrigger((b10 == 2) ? "SlamMiddle" : "SlamMiddleLow");
				}
				if (b10 == 2)
				{
					F_MbAttackingLeft(component29) = true;
				}
				else
				{
					F_MbAttackingRight(component29) = true;
				}
				break;
			}
			MinosBossAttacksSynced++;
			break;
		}
		case BossOp.MinosBossBlackHole:
		{
			byte b2 = r.ReadByte();
			byte playerId2 = r.ReadByte();
			Vector3 position2 = r.ReadVector3();
			Quaternion rotation4 = r.ReadQuaternionCompact();
			MinosBoss component5 = eid.GetComponent<MinosBoss>();
			if (component5 == null || eid.dead)
			{
				break;
			}
			if (F_MbAnim(component5) == null)
			{
				F_MbAnim(component5) = component5.GetComponent<Animator>();
			}
			EnemyTarget target = ResolveEnemyTargetForPlayer(playerId2);
			switch (b2)
			{
			case 0:
				M_MbBlackHole?.Invoke(component5, null);
				break;
			case 1:
			{
				if (F_MbCurrentBh(component5) == null && !F_MbInPhaseChange(component5))
				{
					component5.SpawnBlackHole();
				}
				BlackHoleProjectile blackHoleProjectile2 = F_MbCurrentBh(component5);
				if (blackHoleProjectile2 != null)
				{
					blackHoleProjectile2.target = target;
					blackHoleProjectile2.transform.SetPositionAndRotation(position2, rotation4);
				}
				break;
			}
			case 2:
			{
				BlackHoleProjectile blackHoleProjectile = F_MbCurrentBh(component5);
				if (blackHoleProjectile != null)
				{
					blackHoleProjectile.target = target;
					blackHoleProjectile.transform.SetPositionAndRotation(position2, rotation4);
					blackHoleProjectile.Activate();
				}
				break;
			}
			}
			MinosBossBlackHolesSynced++;
			break;
		}
		case BossOp.MinosBossGotParried:
		{
			MinosBoss component72 = eid.GetComponent<MinosBoss>();
			if (component72 != null && !eid.dead && component72.rightArm != null)
			{
				if (!F_MbAttackingRight(component72) && !F_MbAttackingLeft(component72))
				{
					F_MbAttackingRight(component72) = true;
				}
				component72.GotParried();
				MinosBossParriesSynced++;
			}
			break;
		}
		case BossOp.MinosBossSpawnParasites:
		{
			MinosBoss component69 = eid.GetComponent<MinosBoss>();
			if (component69 != null && !eid.dead)
			{
				component69.SpawnParasites();
			}
			break;
		}
		case BossOp.MinosBossDeath:
		{
			bool flag14 = r.ReadBool();
			MinosBoss component61 = eid.GetComponent<MinosBoss>();
			if (component61 != null)
			{
				if (F_MbAnim(component61) == null)
				{
					F_MbAnim(component61) = component61.GetComponent<Animator>();
				}
				if (flag14)
				{
					component61.DeathOver();
				}
				else if (!F_MbDead(component61))
				{
					component61.SpecialDeath();
				}
				MinosBossDeathsSynced++;
			}
			break;
		}
		case BossOp.MinosParasiteAction:
		{
			byte b14 = r.ReadByte();
			byte b15 = r.ReadByte();
			int num5 = 0;
			byte playerId7 = 0;
			_ = Vector3.zero;
			if (b15 == 2)
			{
				num5 = r.ReadInt();
				playerId7 = r.ReadByte();
				r.ReadVector3();
			}
			MinosBoss component45 = eid.GetComponent<MinosBoss>();
			if (component45 == null || component45.parasites == null || b14 >= component45.parasites.Length || eid.dead)
			{
				break;
			}
			Parasite parasite = component45.parasites[b14];
			if (parasite == null)
			{
				break;
			}
			if (F_ParAnim(parasite) == null)
			{
				F_ParAnim(parasite) = parasite.GetComponent<Animator>();
			}
			if (F_ParGz(parasite) == null)
			{
				F_ParGz(parasite) = GoreZone.ResolveGoreZone(parasite.transform);
			}
			switch (b15)
			{
			case 0:
				M_ParShoot1?.Invoke(parasite, null);
				break;
			case 1:
				M_ParShoot2?.Invoke(parasite, null);
				break;
			case 2:
			{
				F_ParShootType(parasite) = num5;
				EnemyTarget enemyTarget2 = F_ParLocalTarget(parasite);
				EnemyTarget enemyTarget3 = ResolveEnemyTargetForPlayer(playerId7);
				if (enemyTarget3 != null)
				{
					F_ParLocalTarget(parasite) = enemyTarget3;
				}
				try
				{
					parasite.ShootProjectile();
				}
				finally
				{
					F_ParLocalTarget(parasite) = enemyTarget2;
				}
				MinosParasiteShotsSynced++;
				break;
			}
			}
			break;
		}
            }
        }
    }
}
