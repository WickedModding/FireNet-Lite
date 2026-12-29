using System;
using System.Reflection;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Enemies
{

    [HarmonyPatch(typeof(V2), "CheckPattern")]
    internal static class Patch_V2_CheckPattern
    {
        private static bool Prefix(V2 __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(V2), "ShootCheck")]
    internal static class Patch_V2_ShootCheck
    {
        private static bool Prefix(V2 __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(V2), "LookForCoins")]
    internal static class Patch_V2_LookForCoins
    {
        private static bool Prefix(V2 __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);
    }

    [HarmonyPatch(typeof(V2), "ThrowCoins")]
    internal static class Patch_V2_ThrowCoins
    {
        private static bool Prefix(V2 __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);

        private static void Postfix(V2 __instance, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostV2Event(__instance, 1);
        }
    }

    [HarmonyPatch(typeof(V2), "DodgeNow")]
    internal static class Patch_V2_DodgeNow
    {
        private static bool Prefix(V2 __instance) => !BossSyncManager.ShouldBlockClientAi(__instance);

        private static void Postfix(V2 __instance, Vector3 direction, bool __runOriginal)
        {
            if (__runOriginal && !SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostV2Event(__instance, 7, direction);
        }
    }

    [HarmonyPatch(typeof(V2), "Flash")]
    internal static class Patch_V2_Flash
    {
        private static void Postfix(V2 __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostV2Event(__instance, 8);
        }
    }

    [HarmonyPatch(typeof(V2), "SwitchWeapon")]
    internal static class Patch_V2_SwitchWeapon
    {
        private static void Postfix(V2 __instance, int weapon)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostV2WeaponSwitch(__instance, weapon);
        }
    }

    [HarmonyPatch(typeof(V2), nameof(V2.SwitchPattern))]
    internal static class Patch_V2_SwitchPattern
    {
        private static void Postfix(V2 __instance, V2Pattern targetPattern)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostV2PatternSwitch(__instance, (int)targetPattern);
        }
    }

    [HarmonyPatch(typeof(V2), "SharedShootWeapon")]
    internal static class Patch_V2_SharedShootWeapon
    {
        private static void Postfix(V2 __instance, bool isAlt)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostV2Shoot(__instance, isAlt);
        }
    }

    [HarmonyPatch(typeof(V2), nameof(V2.Enrage), new[] { typeof(string) })]
    internal static class Patch_V2_Enrage
    {
        private static void Postfix(V2 __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostV2Simple(__instance, BossOp.V2Enrage);
        }
    }

    [HarmonyPatch(typeof(V2), nameof(V2.UnEnrage))]
    internal static class Patch_V2_UnEnrage
    {
        private static void Postfix(V2 __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostV2Event(__instance, 6);
        }
    }

    [HarmonyPatch(typeof(V2), nameof(V2.IntroEnd))]
    internal static class Patch_V2_IntroEnd
    {
        private static void Postfix(V2 __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostV2Event(__instance, 2);
        }
    }

    [HarmonyPatch(typeof(V2), nameof(V2.KnockedOut))]
    internal static class Patch_V2_KnockedOut
    {
        private static void Postfix(V2 __instance, string triggerName)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostV2Event(__instance, 3, default, triggerName == "Flailing");
        }
    }

    [HarmonyPatch(typeof(V2), nameof(V2.Undie))]
    internal static class Patch_V2_Undie
    {
        private static void Postfix(V2 __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostV2Event(__instance, 4);
        }
    }

    [HarmonyPatch(typeof(V2), nameof(V2.SlideOnly))]
    internal static class Patch_V2_SlideOnly
    {
        private static void Postfix(V2 __instance, bool value)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostV2Event(__instance, 5, default, value);
        }
    }

    [HarmonyPatch(typeof(V2), nameof(V2.BeginEscape))]
    internal static class Patch_V2_BeginEscape
    {
        private static void Postfix(V2 __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostV2Simple(__instance, BossOp.V2BeginEscape);
        }
    }

    [HarmonyPatch(typeof(V2), nameof(V2.Die))]
    internal static class Patch_V2_Die
    {
        private static void Postfix(V2 __instance)
        {
            if (!SyncScope.IsApplyingRemote && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsHost)
                MpRuntime.Instance.Bosses?.HostV2Simple(__instance, BossOp.V2Die);
        }
    }

    public sealed partial class BossSyncManager
    {
        private static readonly MethodInfo M_V2DodgeNow = AccessTools.Method(typeof(V2), "DodgeNow", new[] { typeof(Vector3) });
        private static readonly MethodInfo M_V2Flash = AccessTools.Method(typeof(V2), "Flash");
        private static readonly AccessTools.FieldRef<V2, Animator> F_V2Anim = AccessTools.FieldRefAccess<V2, Animator>("anim");
        private static readonly AccessTools.FieldRef<V2, EnemyIdentifierIdentifier[]> F_V2Eidids = AccessTools.FieldRefAccess<V2, EnemyIdentifierIdentifier[]>("eidids");

        public void HostV2WeaponSwitch(V2 v2, int weapon)
        {
            V2EventsSynced++;
            SendBossState(BossOp.V2WeaponSwitch, GetHostBossNetId(v2), w => w.WriteInt(weapon));
        }

        public void HostV2PatternSwitch(V2 v2, int pattern)
        {
            V2EventsSynced++;
            SendBossState(BossOp.V2PatternSwitch, GetHostBossNetId(v2), w => w.WriteInt(pattern));
        }

        public void HostV2Shoot(V2 v2, bool isAlt)
        {
            uint hostBossNetId = GetHostBossNetId(v2);
            Vector3 pos = v2.transform.position;
            Quaternion rot = v2.transform.rotation;
            V2EventsSynced++;
            SendBossState(BossOp.V2Shoot, hostBossNetId, w =>
            {
                w.WriteBool(isAlt);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
            });
        }

        public void HostV2Simple(V2 v2, BossOp op)
        {
            V2EventsSynced++;
            SendBossState(op, GetHostBossNetId(v2));
        }

        public void HostV2Event(V2 v2, byte subOp, Vector3 extraVec = default, bool boolArg = false)
        {
            if (!_session.IsHost || SyncScope.IsApplyingRemote || v2 == null) return;
            uint id = GetHostBossNetId(v2);
            if (id == 0u) return;
            Vector3 pos = v2.transform.position;
            Quaternion rot = v2.transform.rotation;
            if (subOp == 1)
            {
                // Compute exact coin throw velocity so Client spawns V2's coin on the identical arc
                Transform animTr = F_V2Anim(v2) != null ? F_V2Anim(v2).transform : v2.transform;
                EnemyIdentifier v2Eid = v2.GetComponent<EnemyIdentifier>();
                Vector3 tgtPos = (v2Eid != null && v2Eid.target != null) ? v2Eid.target.position : (pos + v2.transform.forward * 10f);
                extraVec = (tgtPos - animTr.position).normalized * 20f + Vector3.up * 30f;
            }
            V2EventsSynced++;
            SendBossState(BossOp.V2Event, id, w =>
            {
                w.WriteByte(subOp);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
                w.WriteVector3(extraVec);
                w.WriteBool(boolArg);
            });
        }

        private void ApplyV2Op(BossOp op, EnemyIdentifier eid, EnemyNetState st, NetReader r)
        {
            V2 v2 = eid.GetComponent<V2>();
            if (v2 == null) return;

            switch (op)
            {
                case BossOp.V2WeaponSwitch:
                {
                    int wIdx = r.ReadInt();
                    if (!eid.dead) M_V2SwitchWeapon?.Invoke(v2, new object[] { wIdx });
                    V2EventsSynced++;
                    break;
                }
                case BossOp.V2PatternSwitch:
                {
                    int targetPattern = r.ReadInt();
                    if (v2.isActiveAndEnabled && !eid.dead && F_V2Ensims(v2) != null && F_V2WingTrails(v2) != null)
                        v2.SwitchPattern((V2Pattern)targetPattern);
                    V2EventsSynced++;
                    break;
                }
                case BossOp.V2Shoot:
                {
                    bool isAlt = r.ReadBool();
                    Vector3 pos = r.ReadVector3();
                    Quaternion rot = r.ReadQuaternionCompact();
                    if (!eid.dead)
                    {
                        SnapPose(st, pos, rot);
                        M_V2SharedShoot?.Invoke(v2, new object[] { isAlt });
                    }
                    V2EventsSynced++;
                    break;
                }
                case BossOp.V2Enrage:
                {
                    if (!v2.isEnraged) v2.Enrage();
                    V2EventsSynced++;
                    break;
                }
                case BossOp.V2BeginEscape:
                {
                    v2.BeginEscape();
                    V2EventsSynced++;
                    break;
                }
                case BossOp.V2Die:
                {
                    v2.Die();
                    V2EventsSynced++;
                    break;
                }
                case BossOp.V2Event:
                {
                    byte subOp = r.ReadByte();
                    Vector3 pos = r.ReadVector3();
                    Quaternion rot = r.ReadQuaternionCompact();
                    Vector3 extraVec = r.ReadVector3();
                    bool boolArg = r.ReadBool();

                    if (subOp == 1 || subOp == 7) SnapPose(st, pos, rot);
                    switch (subOp)
                    {
                        case 1: // ThrowCoins (spawn single coin with exact Host velocity!)
                        {
                            if (v2.coin != null)
                            {
                                GameObject cgo = UnityEngine.Object.Instantiate(v2.coin, pos, rot);
                                if (cgo.TryGetComponent<Rigidbody>(out Rigidbody crb))
                                    crb.AddForce(extraVec, ForceMode.VelocityChange);
                                if (cgo.TryGetComponent<Coin>(out Coin cComp) && cComp.flash != null && MonoSingleton<CameraController>.Instance != null)
                                {
                                    GameObject fl = UnityEngine.Object.Instantiate(cComp.flash, cComp.transform.position, MonoSingleton<CameraController>.Instance.transform.rotation);
                                    fl.transform.localScale *= 2f;
                                    fl.transform.SetParent(cgo.transform, true);
                                }
                            }
                            break;
                        }
                        case 2: // IntroEnd
                            if (F_V2Eidids(v2) == null) F_V2Eidids(v2) = v2.GetComponentsInChildren<EnemyIdentifierIdentifier>(true);
                            v2.IntroEnd();
                            break;
                        case 3: // KnockedOut
                            v2.KnockedOut(boolArg ? "Flailing" : "KnockedDown");
                            break;
                        case 4: // Undie
                            if (F_V2Eidids(v2) == null) F_V2Eidids(v2) = v2.GetComponentsInChildren<EnemyIdentifierIdentifier>(true);
                            v2.Undie();
                            break;
                        case 5: // SlideOnly
                            v2.SlideOnly(boolArg);
                            break;
                        case 6: // UnEnrage
                            v2.UnEnrage();
                            break;
                        case 7: // DodgeNow
                            if (!eid.dead) M_V2DodgeNow?.Invoke(v2, new object[] { extraVec });
                            break;
                        case 8: // Flash
                            if (!eid.dead) M_V2Flash?.Invoke(v2, null);
                            break;
                    }
                    V2EventsSynced++;
                    break;
                }
            }
        }
    }
}
