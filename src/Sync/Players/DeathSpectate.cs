using System.Collections.Generic;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.UI.FireNet;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UltrakillFullMP.Sync.Players
{
    public sealed class DeathSpectateSync
    {
        private readonly SessionManager _session;
        private readonly PlayerSyncManager _players;
        private readonly List<byte> _aliveBuffer = new List<byte>(8);
        public bool IsSpectating { get; private set; }
        public bool IsFirstPerson { get; private set; }
        public byte SpectateTargetId { get; private set; }
        public bool IsDeathScreenActive
        {
            get
            {
                NewMovement nm = MonoSingleton<NewMovement>.Instance;
                return nm != null && nm.deathSequence != null && nm.deathSequence.gameObject.activeInHierarchy;
            }
        }
        public int LocalReviveCount { get; private set; }
        private float _reviveTimer;
        private float _orbitYaw;
        private float _orbitPitch = 18f;
        private bool _snapCamera = true;
        private RemotePlayerAvatar _hiddenFirstPersonTarget;

        public DeathSpectateSync(SessionManager session, PlayerSyncManager players)
        {
            _session = session;
            _players = players;
            _session.RegisterHandler(PacketType.PlayerDeath, OnPlayerDeathReceived);
            _session.RegisterHandler(PacketType.PlayerRevive, OnPlayerReviveReceived);
        }

        public void OnSceneLoaded()
        {
            StopSpectating(restoreKinematic: true);
        }

        public void Update()
        {
            if (!_session.IsConnected)
            {
                StopSpectating(restoreKinematic: true);
                return;
            }

            if (!IsSpectating)
                return;

            if (_reviveTimer > 0f)
            {
                _reviveTimer -= Time.unscaledDeltaTime;
                if (_reviveTimer <= 0f)
                {
                    ReviveLocal(GetLivingTeammatePosition());
                    return;
                }
            }

            if (IsLevelEndOrTransitioning())
                return;

            if (_players.AreAllPlayersDead())
            {
                StopSpectating(restoreKinematic: true);
                if (_session.IsHost)
                {
                    MpRuntime.Instance?.CheckpointSync?.TriggerPartyRespawn();
                }
                return;
            }

            if (CanAcceptSpectateInput())
            {
                // LMB: silently cycle between alive teammates when 2+ teammates are alive (3+ players in match)
                bool lmbPressed = false;
                try { if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame) lmbPressed = true; } catch { }
                if (!lmbPressed && Input.GetMouseButtonDown(0)) lmbPressed = true;
                if (lmbPressed)
                {
                    CycleSpectateTarget();
                }

                // Mouse wheel: scroll up -> 1st person (watch teammate's aim), scroll down -> 3rd person (default)
                float wheelRaw = 0f;
                try { if (Mouse.current != null) wheelRaw = Mouse.current.scroll.y.ReadValue(); } catch { }
                float wheel = Mathf.Abs(wheelRaw) > 0.001f
                    ? (Mathf.Abs(wheelRaw) >= 24f ? wheelRaw / 120f : wheelRaw)
                    : Input.mouseScrollDelta.y;
                if (wheel > 0.01f && !IsFirstPerson)
                {
                    IsFirstPerson = true;
                    _snapCamera = true;
                }
                else if (wheel < -0.01f && IsFirstPerson)
                {
                    IsFirstPerson = false;
                    _snapCamera = true;
                    RemotePlayerAvatar cur = FindAliveTarget();
                    if (cur != null)
                    {
                        _orbitYaw = cur.CurrentBodyRotation.eulerAngles.y;
                        _orbitPitch = 18f;
                    }
                }
            }
        }

        private static bool CanAcceptSpectateInput()
        {
            if (MonoSingleton<OptionsManager>.Instance != null && MonoSingleton<OptionsManager>.Instance.paused)
                return false;
            if (MpRuntime.Instance?.UI != null && (MpRuntime.Instance.UI.IsPanelOpen || MpRuntime.Instance.UI.IsChatOpen))
                return false;
            if (FireNetUI.AnyDialog || FireNetUI.Focused)
                return false;
            if (GameConsole.Console.IsOpen)
                return false;
            return true;
        }

        private void CycleSpectateTarget()
        {
            _aliveBuffer.Clear();
            foreach (var kv in _players.Avatars)
            {
                if (kv.Value != null && !kv.Value.IsDead && kv.Value.gameObject.activeInHierarchy)
                {
                    _aliveBuffer.Add(kv.Key);
                }
            }
            if (_aliveBuffer.Count < 2) return;
            _aliveBuffer.Sort();

            int curIdx = _aliveBuffer.IndexOf(SpectateTargetId);
            int nextIdx = curIdx >= 0 ? (curIdx + 1) % _aliveBuffer.Count : 0;
            byte nextId = _aliveBuffer[nextIdx];
            if (nextId == SpectateTargetId) return;

            SetHiddenFirstPersonTarget(null);
            SpectateTargetId = nextId;
            _snapCamera = true;

            if (_players.Avatars.TryGetValue(nextId, out RemotePlayerAvatar nextAv) && nextAv != null)
            {
                _orbitYaw = nextAv.CurrentBodyRotation.eulerAngles.y;
                if (MonoSingleton<HudMessageReceiver>.Instance != null)
                {
                    string name = string.IsNullOrEmpty(nextAv.PlayerName) ? $"P{nextId}" : nextAv.PlayerName.ToUpperInvariant();
                    MonoSingleton<HudMessageReceiver>.Instance.SendHudMessage($"SPECTATING {name}", "", "", 0, silent: true);
                }
            }
        }

        private void SetHiddenFirstPersonTarget(RemotePlayerAvatar target)
        {
            if (_hiddenFirstPersonTarget == target) return;
            if (_hiddenFirstPersonTarget != null)
            {
                _hiddenFirstPersonTarget.SetFirstPersonSpectated(false);
            }
            _hiddenFirstPersonTarget = target;
            if (_hiddenFirstPersonTarget != null)
            {
                _hiddenFirstPersonTarget.SetFirstPersonSpectated(true);
            }
        }

        private static bool IsLevelEndOrTransitioning()
        {
            if (MpRuntime.Instance?.Levels != null && MpRuntime.Instance.Levels.IsLevelFinishing)
                return true;
            if (!string.IsNullOrEmpty(SceneHelper.PendingScene))
                return true;
            StatsManager sm = MonoSingleton<StatsManager>.Instance;
            if (sm != null && sm.infoSent)
                return true;
            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm != null && nm.levelOver)
                return true;
            return false;
        }

        public void LateUpdate()
        {
            if (!_session.IsConnected || !IsSpectating)
            {
                SetHiddenFirstPersonTarget(null);
                return;
            }

            RemotePlayerAvatar target = FindAliveTarget();
            CameraController cc = MonoSingleton<CameraController>.Instance;
            if (target == null || cc == null || cc.cam == null)
            {
                SetHiddenFirstPersonTarget(null);
                return;
            }

            Transform camT = cc.cam.transform;
            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.0001f, 0.1f);

            if (IsFirstPerson)
            {
                SetHiddenFirstPersonTarget(target);

                Vector3 eyePos;
                if (target.IsPlatformer)
                {
                    eyePos = target.transform.position + Vector3.up * 3.8f;
                }
                else
                {
                    Vector3 eyeLocal = cc.originalPos.sqrMagnitude > 0.001f ? cc.originalPos : new Vector3(0f, 0.625f, 0f);
                    if ((target.Flags & PlayerFlags.Sliding) != 0)
                    {
                        eyeLocal -= Vector3.up * 0.625f;
                    }
                    eyePos = target.transform.position + target.CurrentBodyRotation * eyeLocal;
                }

                Quaternion aimRot = target.CurrentLookRotation;
                if (_snapCamera || Vector3.Distance(camT.position, eyePos) > 12f)
                {
                    camT.position = eyePos;
                    camT.rotation = aimRot;
                    _snapCamera = false;
                }
                else
                {
                    camT.position = Vector3.Lerp(camT.position, eyePos, 1f - Mathf.Exp(-35f * dt));
                    camT.rotation = Quaternion.Slerp(camT.rotation, aimRot, 1f - Mathf.Exp(-28f * dt));
                }
            }
            else
            {
                SetHiddenFirstPersonTarget(null);

                if (CanAcceptSpectateInput())
                {
                    float dx = 0f;
                    float dy = 0f;
                    try
                    {
                        if (Mouse.current != null)
                        {
                            Vector2 d = Mouse.current.delta.ReadValue();
                            dx = d.x * 0.18f;
                            dy = d.y * 0.18f;
                        }
                    }
                    catch { }
                    if (Mathf.Abs(dx) < 0.0001f && Mathf.Abs(dy) < 0.0001f)
                    {
                        dx = Input.GetAxis("Mouse X") * 2.5f;
                        dy = Input.GetAxis("Mouse Y") * 2.5f;
                    }
                    _orbitYaw += dx;
                    _orbitPitch = Mathf.Clamp(_orbitPitch - dy, -30f, 75f);
                }

                Vector3 center = target.transform.position + Vector3.up * (target.IsPlatformer ? 2.5f : 1.35f);
                Quaternion rot = Quaternion.Euler(_orbitPitch, _orbitYaw, 0f);
                Vector3 desiredPos = center + rot * new Vector3(0f, 0.35f, -5.8f);

                // Prevent 3rd-person spectator camera from clipping through level walls
                Vector3 toCam = desiredPos - center;
                float dist = toCam.magnitude;
                Vector3 camPos = desiredPos;
                if (dist > 0.25f)
                {
                    LayerMask envMask = LayerMaskDefaults.Get(LMD.Environment);
                    if (Physics.SphereCast(center, 0.28f, toCam / dist, out RaycastHit hit, dist, envMask, QueryTriggerInteraction.Ignore))
                    {
                        camPos = center + (toCam / dist) * Mathf.Max(0.6f, hit.distance - 0.15f);
                    }
                }

                if (_snapCamera || Vector3.Distance(camT.position, camPos) > 18f)
                {
                    camT.position = camPos;
                    _snapCamera = false;
                }
                else
                {
                    camT.position = Vector3.Lerp(camT.position, camPos, 1f - Mathf.Exp(-14f * dt));
                }
                camT.LookAt(center);
            }
        }

        public void OnLocalDeath()
        {
            if (!_session.IsConnected) return;
            byte myId = _session.LocalPlayerId;
            Vector3 myPos = MonoSingleton<NewMovement>.Instance != null ? MonoSingleton<NewMovement>.Instance.transform.position : Vector3.zero;
            if (_session.Players.TryGetValue(myId, out PlayerInfo me))
            {
                me.Dead = true;
                me.Hp = 0;
                if (_session.IsHost)
                {
                    me.Deaths++;
                    MpRuntime.Instance?.StatsSync?.MarkDirty();
                    MpRuntime.Instance?.WorldObjects?.DropPlayerHeldItemOnDeath(0, myPos);
                }
            }
            _session.Broadcast(PacketType.PlayerDeath, DeliveryChannel.ReliableOrdered, w => w.WriteByte(myId));

            if (_players.AreAllPlayersDead())
            {
                if (_session.IsHost)
                {
                    MpRuntime.Instance?.CheckpointSync?.TriggerPartyRespawn();
                }
                return;
            }

            if (_session.ReviveMode == ReviveMode.InstantRespawn)
            {
                ReviveLocal(GetLivingTeammatePosition());
                return;
            }

            IsSpectating = true;
            IsFirstPerson = false;
            _orbitPitch = 18f;
            _snapCamera = true;
            RemotePlayerAvatar initTarget = FindAliveTarget();
            if (initTarget != null)
            {
                _orbitYaw = initTarget.CurrentBodyRotation.eulerAngles.y;
            }
            _reviveTimer = _session.ReviveMode == ReviveMode.TimedRespawn
                ? (Plugin.ModCfg != null ? Plugin.ModCfg.TimedRespawnSeconds.Value : 10f)
                : 0f;

            // Hide laughing skull DeathSequence cleanly (OnDisable restores shader/post-process/pitch/deathScreen)
            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm != null)
            {
                if (nm.deathSequence != null) nm.deathSequence.gameObject.SetActive(false);
                if (nm.rb != null)
                {
                    nm.rb.velocity = Vector3.zero;
                    nm.rb.angularVelocity = Vector3.zero;
                    nm.rb.isKinematic = true;
                }
                nm.transform.rotation = Quaternion.identity;
            }
            if (MonoSingleton<TimeController>.Instance != null)
            {
                MonoSingleton<TimeController>.Instance.controlPitch = true;
                MonoSingleton<TimeController>.Instance.SetAllPitch(1f);
            }

            if (MonoSingleton<HudMessageReceiver>.Instance != null)
            {
                string msg = _reviveTimer > 0f
                    ? $"SPECTATING - REVIVING IN {_reviveTimer:F0}s"
                    : "SPECTATING TEAMMATE - CHECKPOINT/WAVE REVIVES";
                MonoSingleton<HudMessageReceiver>.Instance.SendHudMessage(msg, "", "", 0, silent: true);
            }
        }

        public void ReviveLocal(Vector3? pos = null, bool preserveStyle = false)
        {
            if (MonoSingleton<NewMovement>.Instance == null) return;
            StopSpectating(restoreKinematic: true);
            Vector3? targetPos = pos ?? GetLivingTeammatePosition();
            using (SyncScope.EnterRemote())
            {
                NewMovement nm = MonoSingleton<NewMovement>.Instance;
                StatsManager sm = MonoSingleton<StatsManager>.Instance;
                int savedStyle = sm != null ? sm.stylePoints : 0;
                if (nm.deathSequence != null) nm.deathSequence.gameObject.SetActive(false);
                if (nm.rb != null)
                {
                    nm.rb.isKinematic = false;
                    nm.rb.angularVelocity = Vector3.zero;
                }
                nm.transform.rotation = Quaternion.identity;
                sm?.UnhideShit();

                nm.Respawn();
                if (preserveStyle && sm != null)
                {
                    sm.stylePoints = savedStyle;
                }
                if (nm.rb != null)
                {
                    nm.rb.isKinematic = false;
                }
                nm.hp = 100;
                nm.antiHp = 0f;
                nm.dead = false;
                nm.activated = true;
                bool paused = MonoSingleton<OptionsManager>.Instance != null && MonoSingleton<OptionsManager>.Instance.paused;
                if (nm.cc != null)
                {
                    nm.cc.enabled = true;
                    if (!paused)
                    {
                        nm.cc.activated = true;
                    }
                    nm.cc.transform.localPosition = nm.cc.defaultPos;
                    nm.cc.transform.localRotation = Quaternion.identity;
                }
                if (!paused)
                {
                    GunControl gc = MonoSingleton<GunControl>.Instance;
                    if (gc != null && !gc.stayUnarmed)
                        gc.activated = true;
                    if (MonoSingleton<FistControl>.Instance != null)
                        MonoSingleton<FistControl>.Instance.activated = true;
                }
                if (targetPos.HasValue)
                {
                    nm.transform.position = targetPos.Value + Vector3.up * 0.5f;
                    if (nm.rb != null) nm.rb.velocity = Vector3.zero;
                }
            }
            LocalReviveCount++;
            byte myId = _session.LocalPlayerId;
            if (_session.Players.TryGetValue(myId, out PlayerInfo me))
            {
                me.Dead = false;
                me.Hp = 100;
            }
            _session.Broadcast(PacketType.PlayerRevive, DeliveryChannel.ReliableOrdered, w => w.WriteByte(myId));
        }

        public void ReviveAllOnPartyEvent(Vector3? pos = null)
        {
            if (IsSpectating || (MonoSingleton<NewMovement>.Instance != null && MonoSingleton<NewMovement>.Instance.dead))
            {
                ReviveLocal(pos);
            }
        }

        public void StopSpectating(bool restoreKinematic = false)
        {
            SetHiddenFirstPersonTarget(null);
            IsSpectating = false;
            IsFirstPerson = false;
            _orbitPitch = 18f;
            _snapCamera = true;
            _reviveTimer = 0f;
            if (restoreKinematic)
            {
                NewMovement nm = MonoSingleton<NewMovement>.Instance;
                if (nm != null && nm.rb != null && nm.rb.isKinematic)
                {
                    nm.rb.isKinematic = false;
                }
            }
        }

        private RemotePlayerAvatar FindAliveTarget()
        {
            if (_players.Avatars.TryGetValue(SpectateTargetId, out RemotePlayerAvatar cur) && cur != null && !cur.IsDead && cur.gameObject.activeInHierarchy)
                return cur;
            foreach (var kv in _players.Avatars)
            {
                if (kv.Value != null && !kv.Value.IsDead && kv.Value.gameObject.activeInHierarchy)
                {
                    SpectateTargetId = kv.Key;
                    return kv.Value;
                }
            }
            return null;
        }

        public Vector3? GetLivingTeammatePosition()
        {
            RemotePlayerAvatar t = FindAliveTarget();
            return t != null ? t.transform.position : (Vector3?)null;
        }

        private void OnPlayerDeathReceived(byte fromPeer, NetReader r)
        {
            byte playerId = r.ReadByte();
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.PlayerDeath, DeliveryChannel.ReliableOrdered, w => w.WriteByte(playerId), fromPeer);
            }
            if (_session.Players.TryGetValue(playerId, out PlayerInfo p))
            {
                p.Dead = true;
                p.Hp = 0;
                if (_session.IsHost)
                {
                    p.Deaths++;
                    MpRuntime.Instance?.StatsSync?.MarkDirty();
                    MpRuntime.Instance?.WorldObjects?.DropPlayerHeldItemOnDeath(playerId, p.Position);
                }
            }
            if (!IsLevelEndOrTransitioning() && _players.AreAllPlayersDead() && _session.IsHost)
            {
                MpRuntime.Instance?.CheckpointSync?.TriggerPartyRespawn();
            }
        }

        private void OnPlayerReviveReceived(byte fromPeer, NetReader r)
        {
            byte playerId = r.ReadByte();
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.PlayerRevive, DeliveryChannel.ReliableOrdered, w => w.WriteByte(playerId), fromPeer);
            }
            if (_session.Players.TryGetValue(playerId, out PlayerInfo p))
            {
                p.Dead = false;
                p.Hp = 100;
            }
        }
    }

    [HarmonyPatch(typeof(NewMovement), nameof(NewMovement.GetHurt))]
    internal static class Patch_NewMovement_GetHurt
    {
        private static bool _wasDeadBefore;

        private static void Prefix(NewMovement __instance)
        {
            _wasDeadBefore = __instance.dead;
        }

        private static void Postfix(NewMovement __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return;
            if (!_wasDeadBefore && (__instance.dead || __instance.hp <= 0))
            {
                MpRuntime.Instance.DeathSync.OnLocalDeath();
            }
        }
    }

    [HarmonyPatch(typeof(NewMovement), nameof(NewMovement.Respawn))]
    internal static class Patch_NewMovement_Respawn
    {
        private static bool Prefix()
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return true;
            if (MpRuntime.Instance.DeathSync.IsSpectating && !MpRuntime.Instance.Players.AreAllPlayersDead())
            {
                // Keep spectating unless explicitly revived or everyone died.
                return false;
            }
            return true;
        }

        private static void Postfix(NewMovement __instance)
        {
            // NewMovement.Respawn never clears rb.isKinematic (which spectator mode enables)
            // and never restores CameraController.activated if the player paused/unpaused while dead.
            if (__instance != null && __instance.rb != null)
            {
                __instance.rb.isKinematic = false;
            }
            if (__instance != null && MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected)
            {
                bool paused = MonoSingleton<OptionsManager>.Instance != null && MonoSingleton<OptionsManager>.Instance.paused;
                if (!paused)
                {
                    if (__instance.cc != null)
                    {
                        __instance.cc.enabled = true;
                        __instance.cc.activated = true;
                    }
                    GunControl gc = MonoSingleton<GunControl>.Instance;
                    if (gc != null && !gc.stayUnarmed)
                    {
                        gc.activated = true;
                    }
                    if (MonoSingleton<FistControl>.Instance != null)
                    {
                        MonoSingleton<FistControl>.Instance.activated = true;
                    }
                }
            }
        }
    }

    [HarmonyPatch(typeof(StatsManager), nameof(StatsManager.Restart))]
    internal static class Patch_StatsManager_Restart_DeathBlock
    {
        private static bool Prefix()
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected)
                return true;
            if (MpRuntime.Instance.Session.IsClient)
            {
                MpRuntime.Instance.Levels?.RecordClientRestartBlocked();
                return false;
            }
            if (MpRuntime.Instance.Session.IsHost)
            {
                if (!MpRuntime.Instance.Players.AreAllPlayersDead())
                    return false;
                if (MonoSingleton<StatsManager>.Instance != null && MonoSingleton<StatsManager>.Instance.currentCheckPoint != null)
                    MpRuntime.Instance.CheckpointSync?.TriggerPartyRespawn();
                else
                    MpRuntime.Instance.Levels?.HostRestartMission();
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(FinalCyberRank), nameof(FinalCyberRank.GameOver))]
    internal static class Patch_FinalCyberRank_GameOver
    {
        private static bool Prefix()
        {
            if (MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected && !MpRuntime.Instance.Players.AreAllPlayersDead())
                return false;
            return true;
        }
    }

    [HarmonyPatch(typeof(DeathSequence), "OnEnable")]
    internal static class Patch_DeathSequence_OnEnable
    {
        private static void Postfix(DeathSequence __instance)
        {
            if (MpRuntime.Instance != null && MpRuntime.Instance.Session.IsConnected && MpRuntime.Instance.DeathSync.IsSpectating)
            {
                __instance.gameObject.SetActive(false);
            }
        }
    }
}
