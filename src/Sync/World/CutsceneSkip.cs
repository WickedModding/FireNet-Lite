using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.World
{
    public sealed class CutsceneSkipSync
    {
        private readonly SessionManager _session;
        private readonly SceneRegistry _registry;
        private readonly Dictionary<ulong, HashSet<byte>> _votes = new Dictionary<ulong, HashSet<byte>>();
        private readonly HashSet<ulong> _executedSkips = new HashSet<ulong>();
        private readonly HashSet<int> _completedInstances = new HashSet<int>();
        private string _origSkipText;
        private bool _capturedOrigText;

        internal static readonly AccessTools.FieldRef<CutsceneSkip, bool> WaitingForInputRef = AccessTools.FieldRefAccess<CutsceneSkip, bool>("waitingForInput");
        internal static readonly AccessTools.FieldRef<CutsceneSkip, float> TimeLeftRef = AccessTools.FieldRefAccess<CutsceneSkip, float>("timeLeft");
        internal static readonly AccessTools.FieldRef<CutsceneSkip, bool> PrintLengthRef = AccessTools.FieldRefAccess<CutsceneSkip, bool>("printLengthOfCutscene");
        private static readonly AccessTools.FieldRef<CutsceneSkipText, TMP_Text> SkipTextRef = AccessTools.FieldRefAccess<CutsceneSkipText, TMP_Text>("txt");

        public int LastVoteCount { get; private set; }
        public int LastVotesNeeded { get; private set; }
        public int CutscenesSkippedCount { get; private set; }

        public CutsceneSkipSync(SessionManager session, SceneRegistry registry)
        {
            _session = session;
            _registry = registry;
            _session.RegisterHandler(PacketType.CutsceneSkipVote, OnVoteReceived);
            _session.RegisterHandler(PacketType.CutsceneSkipExecute, OnExecuteReceived);
        }

        public void OnSceneLoaded()
        {
            _votes.Clear();
            _executedSkips.Clear();
            _completedInstances.Clear();
            LastVoteCount = 0;
            LastVotesNeeded = 0;
            CutscenesSkippedCount = 0;
            RestoreOriginalText();
        }

        public bool HasActiveCutscene(bool introOnly = false)
        {
            CutsceneSkip[] all = UnityEngine.Object.FindObjectsOfType<CutsceneSkip>(false);
            for (int i = 0; i < all.Length; i++)
            {
                CutsceneSkip cs = all[i];
                if (cs == null || !cs.isActiveAndEnabled || !WaitingForInputRef(cs)) continue;
                if (introOnly && cs.name.IndexOf("Outro", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                return true;
            }
            return false;
        }

        internal bool ConsumePendingSkip(ulong id)
        {
            return id != 0UL && _executedSkips.Contains(id);
        }

        public int ComputeVotesNeeded()
        {
            string scene = SessionManager.GetSafeSceneName();
            int count = 0;
            foreach (var kv in _session.Players)
            {
                if (string.IsNullOrEmpty(kv.Value.SceneName) || kv.Value.SceneName == scene)
                    count++;
            }
            if (count < 1) count = 1;
            return (count / 2) + 1;
        }

        public ulong GetCutsceneId(CutsceneSkip cs)
        {
            if (cs == null) return 0UL;
            ulong id = _registry.GetId(cs);
            if (id != 0UL) return id;
            return StablePathId.Compute(cs);
        }

        private CutsceneSkip ResolveCutscene(ulong id)
        {
            CutsceneSkip cs = _registry.Resolve(_registry.CutsceneSkips, id);
            if (cs != null) return cs;
            CutsceneSkip[] all = UnityEngine.Object.FindObjectsOfType<CutsceneSkip>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && GetCutsceneId(all[i]) == id)
                    return all[i];
            }
            return null;
        }

        private void EnsureOriginalText()
        {
            if (_capturedOrigText) return;
            CutsceneSkipText cst = MonoSingleton<CutsceneSkipText>.Instance;
            TMP_Text txt = cst != null ? SkipTextRef(cst) : null;
            if (txt != null)
            {
                _origSkipText = txt.text;
                _capturedOrigText = true;
            }
        }

        private void RestoreOriginalText()
        {
            if (!_capturedOrigText) return;
            CutsceneSkipText cst = MonoSingleton<CutsceneSkipText>.Instance;
            TMP_Text txt = cst != null ? SkipTextRef(cst) : null;
            if (txt != null && _origSkipText != null)
            {
                txt.text = _origSkipText;
            }
        }

        public void UpdateSkipText(ulong id)
        {
            EnsureOriginalText();
            CutsceneSkipText cst = MonoSingleton<CutsceneSkipText>.Instance;
            TMP_Text txt = cst != null ? SkipTextRef(cst) : null;
            if (txt == null) return;
            int votes = _votes.TryGetValue(id, out HashSet<byte> set) ? set.Count : 0;
            int needed = ComputeVotesNeeded();
            LastVoteCount = votes;
            LastVotesNeeded = needed;
            string baseText = _origSkipText ?? "PRESS PAUSE TO SKIP";
            txt.text = $"{baseText}  <color=#FF4444>SKIP VOTE {votes}/{needed}</color>";
        }

        public void ClearVotes(ulong id)
        {
            _votes.Remove(id);
            RestoreOriginalText();
        }

        public void CastVote(ulong id)
        {
            if (!_session.IsConnected || id == 0UL) return;
            byte myId = _session.LocalPlayerId;
            if (_session.IsHost)
            {
                RegisterAndBroadcastVote(id, myId);
            }
            else
            {
                _session.SendToHost(PacketType.CutsceneSkipVote, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteULong(id);
                    w.WriteByte(myId);
                    w.WriteByte(0); // request
                });
            }
        }

        public bool CastLocalSkipVoteForTest()
        {
            CutsceneSkip[] all = UnityEngine.Object.FindObjectsOfType<CutsceneSkip>(false);
            for (int i = 0; i < all.Length; i++)
            {
                CutsceneSkip cs = all[i];
                if (cs != null && cs.isActiveAndEnabled && WaitingForInputRef(cs))
                {
                    CastVote(GetCutsceneId(cs));
                    return true;
                }
            }
            return false;
        }

        private void RegisterAndBroadcastVote(ulong id, byte voterId)
        {
            if (!_votes.TryGetValue(id, out HashSet<byte> set))
            {
                set = new HashSet<byte>();
                _votes[id] = set;
            }
            if (!set.Add(voterId)) return;

            int votes = set.Count;
            int needed = ComputeVotesNeeded();
            LastVoteCount = votes;
            LastVotesNeeded = needed;

            string voterName = _session.Players.TryGetValue(voterId, out PlayerInfo pi) ? pi.Name : $"P{voterId}";
            MpRuntime.Instance?.UI?.AddSystemMessage($"{voterName} VOTED TO SKIP ({votes}/{needed})");

            _session.SendToAllClients(PacketType.CutsceneSkipVote, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteULong(id);
                w.WriteByte(voterId);
                w.WriteByte((byte)votes);
                w.WriteByte((byte)needed);
            });
            UpdateSkipText(id);

            if (votes >= needed)
            {
                _session.SendToAllClients(PacketType.CutsceneSkipExecute, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteULong(id);
                });
                ExecuteSkip(id);
            }
        }

        private void OnVoteReceived(byte fromPeer, NetReader r)
        {
            ulong id = r.ReadULong();
            byte voterId = r.ReadByte();
            byte voteCount = r.ReadByte();
            if (_session.IsHost)
            {
                RegisterAndBroadcastVote(id, fromPeer);
                return;
            }
            byte needed = r.Remaining >= 1 ? r.ReadByte() : (byte)ComputeVotesNeeded();
            if (!_votes.TryGetValue(id, out HashSet<byte> set))
            {
                set = new HashSet<byte>();
                _votes[id] = set;
            }
            set.Add(voterId);
            LastVoteCount = voteCount > 0 ? voteCount : set.Count;
            LastVotesNeeded = needed > 0 ? needed : ComputeVotesNeeded();
            string voterName = _session.Players.TryGetValue(voterId, out PlayerInfo pi) ? pi.Name : $"P{voterId}";
            MpRuntime.Instance?.UI?.AddSystemMessage($"{voterName} VOTED TO SKIP ({LastVoteCount}/{LastVotesNeeded})");
            UpdateSkipText(id);
        }

        private void OnExecuteReceived(byte fromPeer, NetReader r)
        {
            if (_session.IsHost) return;
            ulong id = r.ReadULong();
            _executedSkips.Add(id);
            ExecuteSkip(id);
        }

        public void ExecuteSkip(ulong id)
        {
            _executedSkips.Add(id);
            CutsceneSkip cs = ResolveCutscene(id);
            if (cs == null || !cs.isActiveAndEnabled) return;
            if (!_completedInstances.Add(cs.GetInstanceID())) return;

            WaitingForInputRef(cs) = false;
            PrintLengthRef(cs) = false;
            _votes.Remove(id);

            if (MonoSingleton<OptionsManager>.Instance != null && MonoSingleton<OptionsManager>.Instance.paused)
            {
                MonoSingleton<OptionsManager>.Instance.UnPause();
            }

            using (SyncScope.EnterRemote())
            using (PerfProfiler.EnterExternalGameCall())
            {
                cs.onSkip?.Invoke();
            }

            CutsceneSkipText cst = MonoSingleton<CutsceneSkipText>.Instance;
            if (cst != null) cst.Hide();
            RestoreOriginalText();

            float timeLeft = TimeLeftRef(cs);
            if (timeLeft > 0f)
            {
                if (MonoSingleton<StatsManager>.Instance != null)
                    MonoSingleton<StatsManager>.Instance.seconds += timeLeft;
                MonoSingleton<WeaponCharges>.Instance?.Charge(timeLeft);
            }

            CutscenesSkippedCount++;
            MpRuntime.Instance?.UI?.AddSystemMessage("CUTSCENE SKIPPED");
        }

        public void ForceSkipActiveCutsceneIfAny(bool introOnly = true)
        {
            if (!_session.IsConnected) return;
            List<ulong> pending = null;
            foreach (var kv in _registry.CutsceneSkips)
            {
                CutsceneSkip cs = kv.Value;
                if (cs == null || !cs.isActiveAndEnabled || !WaitingForInputRef(cs)) continue;
                if (introOnly && cs.name.IndexOf("Outro", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (pending == null) pending = new List<ulong>(2);
                pending.Add(kv.Key);
            }
            if (pending == null && _registry.CutsceneSkips.Count == 0)
            {
                CutsceneSkip[] all = UnityEngine.Object.FindObjectsOfType<CutsceneSkip>(false);
                for (int i = 0; i < all.Length; i++)
                {
                    CutsceneSkip cs = all[i];
                    if (cs == null || !cs.isActiveAndEnabled || !WaitingForInputRef(cs)) continue;
                    if (introOnly && cs.name.IndexOf("Outro", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (pending == null) pending = new List<ulong>(2);
                    pending.Add(GetCutsceneId(cs));
                }
            }
            if (pending != null)
            {
                for (int i = 0; i < pending.Count; i++)
                {
                    ExecuteSkip(pending[i]);
                }
            }
        }
    }

    [HarmonyPatch(typeof(CutsceneSkip), "Start")]
    internal static class Patch_CutsceneSkip_Start
    {
        private static void Postfix(CutsceneSkip __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || __instance == null) return;
            CutsceneSkipSync.WaitingForInputRef(__instance) = true;
            CutsceneSkipSync.TimeLeftRef(__instance) = __instance.addToTimer;
            ulong id = MpRuntime.Instance.CutsceneSkip.GetCutsceneId(__instance);
            if (MpRuntime.Instance.CutsceneSkip.ConsumePendingSkip(id))
            {
                MpRuntime.Instance.CutsceneSkip.ExecuteSkip(id);
                return;
            }
            MonoSingleton<CutsceneSkipText>.Instance?.Show();
            MpRuntime.Instance.CutsceneSkip.UpdateSkipText(id);
        }
    }

    [HarmonyPatch(typeof(CutsceneSkip), "OnEnable")]
    internal static class Patch_CutsceneSkip_OnEnable
    {
        private static void Postfix(CutsceneSkip __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || __instance == null) return;
            CutsceneSkipSync.WaitingForInputRef(__instance) = true;
            if (CutsceneSkipSync.TimeLeftRef(__instance) <= 0f)
                CutsceneSkipSync.TimeLeftRef(__instance) = __instance.addToTimer;
            ulong id = MpRuntime.Instance.CutsceneSkip.GetCutsceneId(__instance);
            if (MpRuntime.Instance.CutsceneSkip.ConsumePendingSkip(id))
            {
                MpRuntime.Instance.CutsceneSkip.ExecuteSkip(id);
                return;
            }
            MonoSingleton<CutsceneSkipText>.Instance?.Show();
            MpRuntime.Instance.CutsceneSkip.UpdateSkipText(id);
        }
    }

    [HarmonyPatch(typeof(CutsceneSkip), "Update")]
    internal static class Patch_CutsceneSkip_Update
    {
        private static bool Prefix(CutsceneSkip __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || __instance == null)
                return true;

            // Keep waitingForInput active even while dead/spectating so spectating players can vote to skip cutscenes with teammates.
            if (CutsceneSkipSync.WaitingForInputRef(__instance) &&
                MonoSingleton<StatsManager>.Instance != null &&
                MonoSingleton<StatsManager>.Instance.timer)
            {
                CutsceneSkipSync.TimeLeftRef(__instance) = Mathf.MoveTowards(CutsceneSkipSync.TimeLeftRef(__instance), 0f, Time.deltaTime);
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(CutsceneSkip), "LateUpdate")]
    internal static class Patch_CutsceneSkip_LateUpdate
    {
        private static bool Prefix(CutsceneSkip __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || __instance == null) return true;
            if (!CutsceneSkipSync.WaitingForInputRef(__instance)) return false;
            ulong id = MpRuntime.Instance.CutsceneSkip.GetCutsceneId(__instance);
            MpRuntime.Instance.CutsceneSkip.UpdateSkipText(id);
            if (MonoSingleton<InputManager>.Instance != null &&
                MonoSingleton<InputManager>.Instance.InputSource.Pause.WasPerformedThisFrame)
            {
                if (MonoSingleton<OptionsManager>.Instance != null && MonoSingleton<OptionsManager>.Instance.paused)
                {
                    MonoSingleton<OptionsManager>.Instance.UnPause();
                }
                MpRuntime.Instance.CutsceneSkip.CastVote(id);
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(CutsceneSkip), "OnDisable")]
    internal static class Patch_CutsceneSkip_OnDisable
    {
        private static void Postfix(CutsceneSkip __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || __instance == null) return;
            ulong id = MpRuntime.Instance.CutsceneSkip.GetCutsceneId(__instance);
            MpRuntime.Instance.CutsceneSkip.ClearVotes(id);
        }
    }
}
