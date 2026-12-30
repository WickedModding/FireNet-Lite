using System;
using System.Collections.Generic;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;
using UnityEngine.Events;

namespace UltrakillFullMP.Sync.World
{
    public sealed class CheckpointSync
    {
        private sealed class KeptCheckpointRooms
        {
            public CheckPoint Cp;
            public List<GameObject> NewRooms;
            public List<GameObject> DefaultRooms;
            public GameObject StandIn;
            public GameObject StandInCopy;
            public GameObject ToActivate;
            public UnityEvent OnRestart;
        }

        private readonly SessionManager _session;
        private readonly SceneRegistry _registry;
        private KeptCheckpointRooms _kept;
        private ulong _lastActivatedCheckpointId;
        private Vector3 _lastActivatedCheckpointPos;
        public bool IsPartyWipeRespawn { get; private set; }
        public int SoloRespawnsPreserved { get; private set; }
        public int PartyWipeRespawns { get; private set; }

        public CheckpointSync(SessionManager session, SceneRegistry registry)
        {
            _session = session;
            _registry = registry;
            _session.RegisterHandler(PacketType.CheckpointActivate, OnCheckpointActivateReceived);
            _session.RegisterHandler(PacketType.CheckpointRespawn, OnCheckpointRespawnReceived);
        }

        public void OnSceneLoaded()
        {
            RestoreKeptRooms();
            _lastActivatedCheckpointId = 0UL;
            _lastActivatedCheckpointPos = Vector3.zero;
            IsPartyWipeRespawn = false;
            SoloRespawnsPreserved = 0;
            PartyWipeRespawns = 0;
        }

        public void BroadcastActivate(CheckPoint cp)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || cp == null) return;
            ulong id = _registry.GetId(cp);
            if (id == 0UL) return;
            Vector3 pos = cp.transform.position;
            _lastActivatedCheckpointId = id;
            _lastActivatedCheckpointPos = pos;
            _session.Broadcast(PacketType.CheckpointActivate, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteULong(id);
                w.WriteVector3(pos);
            });
            // Revive any local spectating player if triggered locally
            MpRuntime.Instance?.DeathSync?.ReviveAllOnPartyEvent(pos);
            MpRuntime.Instance?.StatsSync?.OnCheckpointActivated();
        }

        public void SendStateSnapshotToPeer(byte peerId)
        {
            if (!_session.IsHost) return;
            ulong id = _lastActivatedCheckpointId;
            Vector3 pos = _lastActivatedCheckpointPos;
            if (id == 0UL && MonoSingleton<StatsManager>.Instance != null && MonoSingleton<StatsManager>.Instance.currentCheckPoint != null)
            {
                CheckPoint cur = MonoSingleton<StatsManager>.Instance.currentCheckPoint;
                id = _registry.GetId(cur);
                pos = cur.transform.position;
            }
            if (id == 0UL) return;
            _session.SendPacket(peerId, PacketType.CheckpointActivate, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteULong(id);
                w.WriteVector3(pos);
            });
        }

        public void TriggerPartyRespawn()
        {
            if (!_session.IsHost) return;
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsLevelFinishing) return;
            StatsManager sm = MonoSingleton<StatsManager>.Instance;
            if (sm != null && sm.infoSent) return;
            CheckPoint cp = sm != null ? sm.currentCheckPoint : null;
            ulong id = cp != null ? _registry.GetId(cp) : 0UL;
            _session.SendToAllClients(PacketType.CheckpointRespawn, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteULong(id);
            });
            ExecuteLocalRespawn(cp);
        }

        private void OnCheckpointActivateReceived(byte fromPeer, NetReader r)
        {
            ulong id = r.ReadULong();
            Vector3 pos = r.ReadVector3();
            _lastActivatedCheckpointId = id;
            _lastActivatedCheckpointPos = pos;
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.CheckpointActivate, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteULong(id);
                    w.WriteVector3(pos);
                }, fromPeer);
            }
            if (SessionManager.IsActiveSceneLoadingOrNonLevel()) return;
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene) return;
            CheckPoint cp = _registry.Resolve(_registry.CheckPoints, id);
            if (cp != null && !cp.activated)
            {
                using (SyncScope.EnterRemote())
                {
                    cp.ActivateCheckPoint();
                }
            }
            MpRuntime.Instance?.DeathSync?.ReviveAllOnPartyEvent(pos);
            MpRuntime.Instance?.StatsSync?.OnCheckpointActivated();
        }

        private void OnCheckpointRespawnReceived(byte fromPeer, NetReader r)
        {
            ulong id = r.ReadULong();
            if (SessionManager.IsActiveSceneLoadingOrNonLevel()) return;
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsTransitioningScene) return;
            CheckPoint cp = _registry.Resolve(_registry.CheckPoints, id);
            if (cp == null && MonoSingleton<StatsManager>.Instance != null)
                cp = MonoSingleton<StatsManager>.Instance.currentCheckPoint;
            ExecuteLocalRespawn(cp);
        }

        private void ExecuteLocalRespawn(CheckPoint cp)
        {
            PartyWipeRespawns++;
            MpRuntime.Instance?.DeathSync?.StopSpectating(restoreKinematic: true);
            MpRuntime.Instance?.Doors?.OnCheckpointRoomsReset();
            foreach (var kv in _session.Players)
            {
                kv.Value.Dead = false;
                kv.Value.Hp = 100;
            }
            IsPartyWipeRespawn = true;
            try
            {
                using (SyncScope.EnterRemote())
                {
                    if (cp != null)
                    {
                        // Count a mission restart ONLY on full party wipe (everyone dead), never on solo death + teammate revive
                        if (_session.IsHost && MonoSingleton<StatsManager>.Instance != null)
                        {
                            MonoSingleton<StatsManager>.Instance.restarts++;
                        }
                        cp.OnRespawn();
                        if (cp.toActivate != null)
                        {
                            DoorAndArenaSync.WakeTransformChain(cp.toActivate.transform);
                        }
                    }
                    else
                    {
                        SceneHelper.RestartScene();
                    }
                }
            }
            finally
            {
                IsPartyWipeRespawn = false;
            }
            _registry.RoomGeneration++;
            StablePathId.RefreshCheckpointTemplates(true);
            if (cp != null && cp.newRooms != null && cp.newRooms.Count > 0)
            {
                _registry.RefreshRespawnedRooms(cp.newRooms);
                MpRuntime.Instance?.Enemies?.OnCheckpointRoomsReset(cp.newRooms);
            }
            else
            {
                _registry.Rebuild();
                MpRuntime.Instance?.Enemies?.OnCheckpointRoomsReset(null);
            }
            MpRuntime.Instance?.StatsSync?.OnCheckpointRestored();
        }

        internal void BeginSoloRespawnRoomKeep(CheckPoint cp)
        {
            RestoreKeptRooms();
            if (!_session.IsConnected || IsPartyWipeRespawn || _session.PlayerCount <= 1 ||
                MpRuntime.Instance == null || MpRuntime.Instance.Players.AreAllPlayersDead() ||
                cp == null || cp.newRooms == null || cp.newRooms.Count == 0)
                return;

            // Ensure checkpoint room geometry & toActivate chain stay active so floor collision and room meshes remain loaded
            if (cp.toActivate != null)
            {
                DoorAndArenaSync.WakeTransformChain(cp.toActivate.transform);
            }
            for (int i = 0; i < cp.newRooms.Count; i++)
            {
                GameObject room = cp.newRooms[i];
                if (room == null) continue;
                DoorAndArenaSync.WakeTransformChain(room.transform);
            }

            GameObject standIn = new GameObject("UKMP_KeptRooms_Active");
            GameObject copy = new GameObject("UKMP_KeptRooms_Template");
            copy.SetActive(false);

            _kept = new KeptCheckpointRooms
            {
                Cp = cp,
                NewRooms = cp.newRooms,
                DefaultRooms = cp.defaultRooms,
                StandIn = standIn,
                StandInCopy = copy,
                ToActivate = cp.toActivate,
                OnRestart = cp.onRestart
            };

            // Swap with empty stand-in so CheckPoint.OnRespawn resets player/HP/camera without resurrecting killed bosses/mobs
            cp.newRooms = new List<GameObject> { standIn };
            cp.defaultRooms = new List<GameObject> { copy };
            cp.toActivate = null;
            cp.onRestart = null;
            SoloRespawnsPreserved++;
            Plugin.Log?.LogInfo($"[Checkpoint] Solo respawn at '{cp.name}' preserving live rooms & killed enemies.");
        }

        internal void RestoreKeptRooms()
        {
            KeptCheckpointRooms k = _kept;
            if (k == null) return;
            _kept = null;

            CheckPoint cp = k.Cp;
            if (cp != null)
            {
                if (cp.newRooms != null)
                {
                    for (int i = 0; i < cp.newRooms.Count; i++)
                    {
                        if (cp.newRooms[i] != null) UnityEngine.Object.Destroy(cp.newRooms[i]);
                    }
                }
                cp.newRooms = k.NewRooms;
                cp.defaultRooms = k.DefaultRooms;
                cp.toActivate = k.ToActivate;
                cp.onRestart = k.OnRestart;
            }
            if (k.StandIn != null) UnityEngine.Object.Destroy(k.StandIn);
            if (k.StandInCopy != null) UnityEngine.Object.Destroy(k.StandInCopy);
        }
    }

    [HarmonyPatch(typeof(CheckPoint), nameof(CheckPoint.ActivateCheckPoint))]
    internal static class Patch_CheckPoint_ActivateCheckPoint
    {
        private static void Postfix(CheckPoint __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.CheckpointSync.BroadcastActivate(__instance);
        }
    }

    [HarmonyPatch(typeof(CheckPoint), "Start")]
    internal static class Patch_CheckPoint_Start
    {
        private static void Postfix(CheckPoint __instance)
        {
            if (MpRuntime.Instance == null || __instance == null) return;
            StablePathId.AddCheckpointTemplates(__instance);
            MpRuntime.Instance.QueueCheckpointNewRooms(__instance.newRooms);
        }
    }

    [HarmonyPatch(typeof(CheckPoint), nameof(CheckPoint.InheritRoom))]
    internal static class Patch_CheckPoint_InheritRoom
    {
        private static void Postfix(CheckPoint __instance, GameObject targetRoom)
        {
            if (MpRuntime.Instance == null || targetRoom == null) return;
            StablePathId.AddCheckpointTemplate(targetRoom);
            if (__instance != null && __instance.newRooms != null && __instance.newRooms.Count > 0)
            {
                MpRuntime.Instance.QueueCheckpointNewRoom(__instance.newRooms[__instance.newRooms.Count - 1]);
            }
            else
            {
                MpRuntime.Instance.MarkTemplatesPruneDirty();
            }
        }
    }

    [HarmonyPatch(typeof(CheckPoint), nameof(CheckPoint.OnRespawn))]
    internal static class Patch_CheckPoint_OnRespawn
    {
        private static void Prefix(CheckPoint __instance)
        {
            MpRuntime.Instance?.CheckpointSync?.BeginSoloRespawnRoomKeep(__instance);
        }

        private static void Postfix()
        {
            if (MpRuntime.Instance == null) return;
            MpRuntime.Instance.CheckpointSync.RestoreKeptRooms();
            // If checkpoint respawn occurred before PlayerActivator ran (e.g. Sandbox), restore HUD & crosshair cleanly
            if (HudController.Instance != null && HudController.Instance.gunCanvas != null &&
                !HudController.Instance.gunCanvas.activeSelf &&
                (MapInfoBase.Instance == null || !MapInfoBase.Instance.hideStockHUD))
            {
                LevelSyncManager.EnsurePlayerAndHudActivated("checkpoint_respawn_hud_restore");
            }
        }

        private static Exception Finalizer(Exception __exception)
        {
            MpRuntime.Instance?.CheckpointSync?.RestoreKeptRooms();
            return __exception;
        }
    }

    [HarmonyPatch(typeof(OptionsManager), nameof(OptionsManager.RestartCheckpoint))]
    internal static class Patch_OptionsManager_RestartCheckpoint
    {
        private static bool Prefix(OptionsManager __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return true;
            if (!MpRuntime.Instance.Session.IsHost)
                return false;
            __instance.UnPause();
            StatsManager sm = MonoSingleton<StatsManager>.Instance;
            if (sm != null && !sm.infoSent)
            {
                MpRuntime.Instance.CheckpointSync.TriggerPartyRespawn();
            }
            return false;
        }
    }
}
