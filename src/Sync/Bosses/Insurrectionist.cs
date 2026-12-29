using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;
using UnityEngine.AI;

namespace UltrakillFullMP.Sync.Enemies
{
    public sealed partial class BossSyncManager
    {
        internal static readonly AccessTools.FieldRef<Sisyphus, float> F_SyCooldown =
            AccessTools.FieldRefAccess<Sisyphus, float>("cooldown");
        internal static readonly AccessTools.FieldRef<Sisyphus, int> F_SyAttacksPerformed =
            AccessTools.FieldRefAccess<Sisyphus, int>("attacksPerformed");
        private static readonly FieldInfo FI_SyAttackType =
            AccessTools.Field(typeof(Sisyphus), "m_AttackType");
        private static readonly AccessTools.FieldRef<Sisyphus, Animator> F_SyAnim =
            AccessTools.FieldRefAccess<Sisyphus, Animator>("anim");
        private static readonly AccessTools.FieldRef<Sisyphus, NavMeshAgent> F_SyNma =
            AccessTools.FieldRefAccess<Sisyphus, NavMeshAgent>("nma");
        private static readonly AccessTools.FieldRef<Sisyphus, bool> F_SyInAction =
            AccessTools.FieldRefAccess<Sisyphus, bool>("inAction");
        private static readonly AccessTools.FieldRef<Sisyphus, float> F_SyTrackX =
            AccessTools.FieldRefAccess<Sisyphus, float>("trackingX");
        private static readonly AccessTools.FieldRef<Sisyphus, float> F_SyTrackY =
            AccessTools.FieldRefAccess<Sisyphus, float>("trackingY");
        private static readonly AccessTools.FieldRef<Sisyphus, AudioSource> F_SyAud =
            AccessTools.FieldRefAccess<Sisyphus, AudioSource>("aud");
        private static readonly AccessTools.FieldRef<Sisyphus, Transform> F_SyBoulder =
            AccessTools.FieldRefAccess<Sisyphus, Transform>("m_Boulder");
        private static readonly AccessTools.FieldRef<Sisyphus, AudioClip[]> F_SyAttackVoices =
            AccessTools.FieldRefAccess<Sisyphus, AudioClip[]>("attackVoices");
        private static readonly AccessTools.FieldRef<Sisyphus, GameObject> F_SyAttackFlash =
            AccessTools.FieldRefAccess<Sisyphus, GameObject>("attackFlash");

        private static readonly MethodInfo M_SyAirStab = AccessTools.Method(typeof(Sisyphus), "AirStab");
        private static readonly MethodInfo M_SyJumpNoEnd = AccessTools.Method(typeof(Sisyphus), "Jump", new[] { typeof(bool) });
        private static readonly MethodInfo M_SyJumpTarget = AccessTools.Method(typeof(Sisyphus), "Jump", new[] { typeof(Vector3), typeof(bool) });
        private static readonly MethodInfo M_SyCancelAirStab = AccessTools.Method(typeof(Sisyphus), "CancelAirStab");

        private static readonly int H_SyOverheadSlam = Animator.StringToHash("OverheadSlam");
        private static readonly int H_SyHorizontalSwing = Animator.StringToHash("HorizontalSwing");
        private static readonly int H_SyStab = Animator.StringToHash("Stab");

        internal static byte ReadInsurrectionistAttackType(Sisyphus sy)
        {
            if (sy == null || FI_SyAttackType == null) return 0;
            object val = FI_SyAttackType.GetValue(sy);
            return val != null ? (byte)Convert.ToInt32(val) : (byte)0;
        }

        public void HostInsurrectionistAction(Sisyphus sy, byte subOp, Vector3 extraVec = default, bool boolArg = false)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || sy == null) return;
            uint id = GetHostBossNetId(sy);
            if (id == 0u) return;
            Vector3 pos = sy.transform.position;
            Quaternion rot = sy.transform.rotation;
            byte targetPid = GetTargetPlayerIdForBoss(id);
            InsurrectionistActionsSynced++;
            SendBossState(BossOp.InsurrectionistAction, id, w =>
            {
                w.WriteByte(subOp);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
                w.WriteByte(targetPid);
                w.WriteVector3(extraVec);
                w.WriteBool(boolArg);
            });
        }

        public void BroadcastInsurrectionistGotParried(Sisyphus sy)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || sy == null) return;
            EnemyIdentifier eid = sy.GetComponent<EnemyIdentifier>();
            if (eid == null || MpRuntime.Instance?.Enemies == null) return;
            if (!MpRuntime.Instance.Enemies.ByEid.TryGetValue(eid, out EnemyNetState st) || st == null || st.NetId == 0u)
                return;
            uint netId = st.NetId;
            InsurrectionistParriesSynced++;
            BossEventsSent++;
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.InsurrectionistGotParried);
                    w.WriteUInt(netId);
                });
            }
            else
            {
                _session.SendToHost(PacketType.BossState, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte((byte)BossOp.InsurrectionistGotParried);
                    w.WriteUInt(netId);
                });
            }
        }

        private void ApplyInsurrectionistOp(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            Sisyphus sy = eid.GetComponent<Sisyphus>();
            if (sy == null) return;

            switch (op)
            {
                case BossOp.InsurrectionistAction:
                {
                    byte subOp = r.ReadByte();
                    Vector3 pos = r.ReadVector3();
                    Quaternion rot = r.ReadQuaternionCompact();
                    byte targetPid = r.ReadByte();
                    Vector3 extraVec = r.ReadVector3();
                    bool boolArg = r.ReadBool();

                    EnemyTarget resolvedTarget = ResolveEnemyTargetForPlayer(targetPid);
                    if (resolvedTarget != null) eid.target = resolvedTarget;
                    if (subOp != 7) SnapPose(st, pos, rot);
                    _bossActionUntil[st.NetId] = Time.realtimeSinceStartup + 1.1f;

                    switch (subOp)
                    {
                        case 0: // OverheadSlam
                        case 1: // HorizontalSwing
                        case 2: // Stab
                        case 3: // AirStab
                        {
                            Animator anim = F_SyAnim(sy);
                            NavMeshAgent nma = F_SyNma(sy);
                            if (!sy.stationary && nma != null && nma.isOnNavMesh)
                                nma.SetDestination(sy.transform.position);
                            F_SyInAction(sy) = true;
                            if (FI_SyAttackType != null)
                            {
                                object enumVal = Enum.ToObject(FI_SyAttackType.FieldType, (int)subOp);
                                FI_SyAttackType.SetValue(sy, enumVal);
                            }
                            if (subOp == 0)
                            {
                                if (anim != null) anim.SetTrigger(H_SyOverheadSlam);
                                F_SyTrackX(sy) = 1f;
                                F_SyTrackY(sy) = 0.15f;
                            }
                            else if (subOp == 1)
                            {
                                if (anim != null) anim.SetTrigger(H_SyHorizontalSwing);
                                F_SyTrackX(sy) = 0f;
                                F_SyTrackY(sy) = 1f;
                            }
                            else if (subOp == 2)
                            {
                                if (anim != null) anim.SetTrigger(H_SyStab);
                                F_SyTrackX(sy) = 0.9f;
                                F_SyTrackY(sy) = 0.5f;
                            }
                            else if (subOp == 3)
                            {
                                if (M_SyAirStab?.Invoke(sy, null) is IEnumerator routine)
                                    sy.StartCoroutine(routine);
                                M_SyJumpNoEnd?.Invoke(sy, new object[] { true });
                                F_SyTrackX(sy) = 0f;
                                F_SyTrackY(sy) = 0.9f;
                            }
                            if (subOp != 3)
                            {
                                AudioSource aud = F_SyAud(sy);
                                AudioClip[] voices = F_SyAttackVoices(sy);
                                if (aud != null && voices != null && subOp < voices.Length && voices[subOp] != null)
                                {
                                    aud.SetPitch(subOp == 1 ? 1.5f : 1f);
                                    aud.PlayOneShot(voices[subOp], tracked: true);
                                }
                                Transform boulder = F_SyBoulder(sy);
                                GameObject flash = F_SyAttackFlash(sy);
                                if (flash != null && boulder != null)
                                    UnityEngine.Object.Instantiate(flash, boulder);
                            }
                            break;
                        }
                        case 4: // Jump(target, noEnd)
                            M_SyJumpTarget?.Invoke(sy, new object[] { extraVec, boolArg });
                            break;
                        case 5: // CancelAirStab
                            M_SyCancelAirStab?.Invoke(sy, null);
                            break;
                        case 6: // Knockdown(boulderPos)
                            sy.Knockdown(extraVec);
                            break;
                        case 7: // Death
                            sy.Death();
                            break;
                    }
                    InsurrectionistActionsSynced++;
                    break;
                }
                case BossOp.InsurrectionistGotParried:
                {
                    sy.GotParried();
                    InsurrectionistParriesSynced++;
                    break;
                }
            }
        }
    }

    [HarmonyPatch(typeof(Sisyphus), "FixedUpdate")]
    internal static class Patch_Sisyphus_FixedUpdate
    {
        private static void Prefix(Sisyphus __instance, out int __state)
        {
            __state = BossSyncManager.F_SyAttacksPerformed(__instance);
            if (BossSyncManager.ShouldBlockClientAi(__instance))
                BossSyncManager.F_SyCooldown(__instance) = 999f;
        }

        private static void Postfix(Sisyphus __instance, int __state)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsHost) return;
            int nowPerformed = BossSyncManager.F_SyAttacksPerformed(__instance);
            if (nowPerformed > __state)
            {
                byte atkType = BossSyncManager.ReadInsurrectionistAttackType(__instance);
                MpRuntime.Instance.Bosses?.HostInsurrectionistAction(__instance, atkType);
            }
        }
    }

    [HarmonyPatch(typeof(Sisyphus), "Jump", new[] { typeof(Vector3), typeof(bool) })]
    internal static class Patch_Sisyphus_JumpTarget
    {
        private static bool Prefix(Sisyphus __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);

        private static void Postfix(Sisyphus __instance, Vector3 target, bool noEnd, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostInsurrectionistAction(__instance, 4, target, noEnd);
        }
    }

    [HarmonyPatch(typeof(Sisyphus), "CancelAirStab")]
    internal static class Patch_Sisyphus_CancelAirStab
    {
        private static bool Prefix(Sisyphus __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);

        private static void Postfix(Sisyphus __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostInsurrectionistAction(__instance, 5);
        }
    }

    [HarmonyPatch(typeof(Sisyphus), nameof(Sisyphus.Knockdown))]
    internal static class Patch_Sisyphus_Knockdown
    {
        private static void Postfix(Sisyphus __instance, Vector3 boulderPos)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostInsurrectionistAction(__instance, 6, boulderPos);
        }
    }

    [HarmonyPatch(typeof(Sisyphus), nameof(Sisyphus.Death))]
    internal static class Patch_Sisyphus_Death
    {
        private static void Postfix(Sisyphus __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostInsurrectionistAction(__instance, 7);
        }
    }

    [HarmonyPatch(typeof(Sisyphus), nameof(Sisyphus.GotParried))]
    internal static class Patch_Sisyphus_GotParried
    {
        private static void Postfix(Sisyphus __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
                MpRuntime.Instance.Bosses?.BroadcastInsurrectionistGotParried(__instance);
        }
    }
}
