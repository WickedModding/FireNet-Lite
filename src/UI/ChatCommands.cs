using System;
using System.Collections.Generic;
using System.Globalization;
using ULTRAKILL.Cheats;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Enemies;
using UnityEngine;

namespace UltrakillFullMP.UI
{
    public enum HostAdminOp : byte
    {
        SetCheats = 1,
        SetSpawnerArm = 2,
        Heal = 3,
        Revive = 4,
        SetGodMode = 5,
        SetNoclip = 6,
        SetNoCooldown = 7
    }

    public sealed class HostCommandManager
    {
        private readonly SessionManager _session;
        private readonly MultiplayerUI _ui;

        public int CommandsExecuted { get; private set; }
        public int RemoteAdminOpsApplied { get; private set; }
        public string LastAppliedOp { get; private set; } = "";

        private static readonly Dictionary<string, string> LevelAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "cg", "Endless" },
            { "cybergrind", "Endless" },
            { "cyber", "Endless" },
            { "endless", "Endless" },
            { "sandbox", "uk_construct" },
            { "sb", "uk_construct" },
            { "construct", "uk_construct" },
            { "uk_construct", "uk_construct" },
            { "museum", "CreditsMuseum2" },
            { "credits", "CreditsMuseum2" },
            { "menu", "Main Menu" },
            { "main", "Main Menu" },
            { "lobby", "Main Menu" }
        };

        public HostCommandManager(SessionManager session, MultiplayerUI ui)
        {
            _session = session;
            _ui = ui;
            _session.RegisterHandler(PacketType.HostAdminCmd, OnHostAdminCmdReceived);
        }

        public bool TryExecute(string rawCommand)
        {
            if (string.IsNullOrWhiteSpace(rawCommand)) return false;
            string[] parts = rawCommand.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return false;

            string op = parts[0].ToLowerInvariant();
            switch (op)
            {
                case "/help":
                case "/cmds":
                case "/commands":
                    PrintHelp();
                    return true;

                case "/tp":
                    CmdTpTo(parts);
                    return true;

                case "/lag":
                    CmdLag(parts);
                    return true;

                case "/level":
                case "/lvl":
                case "/map":
                    if (!RequireHost(op)) return true;
                    CmdLevel(parts);
                    return true;

                case "/cheats":
                case "/cheat":
                    if (!RequireHost(op)) return true;
                    CmdTargetCheat(parts, HostAdminOp.SetCheats, "Cheats");
                    return true;

                case "/arm":
                case "/spawner":
                    if (!RequireHost(op)) return true;
                    CmdTargetCheat(parts, HostAdminOp.SetSpawnerArm, "Spawner Arm");
                    return true;

                case "/god":
                case "/invincible":
                    if (!RequireHost(op)) return true;
                    CmdTargetCheat(parts, HostAdminOp.SetGodMode, "God Mode");
                    return true;

                case "/noclip":
                    if (!RequireHost(op)) return true;
                    CmdTargetCheat(parts, HostAdminOp.SetNoclip, "Noclip");
                    return true;

                case "/nocooldown":
                case "/nocd":
                    if (!RequireHost(op)) return true;
                    CmdTargetCheat(parts, HostAdminOp.SetNoCooldown, "No Cooldown");
                    return true;

                case "/heal":
                    if (!RequireHost(op)) return true;
                    CmdSimpleTargetOp(parts, HostAdminOp.Heal, "Healed");
                    return true;

                case "/revive":
                    if (!RequireHost(op)) return true;
                    CmdRevive(parts);
                    return true;

                case "/tphere":
                case "/bring":
                    if (!RequireHost(op)) return true;
                    CmdTpHere(parts);
                    return true;

                case "/killall":
                case "/clear":
                    if (!RequireHost(op)) return true;
                    CmdKillAll();
                    return true;

                case "/restart":
                    if (!RequireHost(op)) return true;
                    CmdRestart();
                    return true;

                case "/kick":
                    if (!RequireHost(op)) return true;
                    CmdKick(parts);
                    return true;

                default:
                    _ui.AddSystemMessage($"Unknown command '{op}'. Type /help for commands.");
                    return true;
            }
        }

        private bool RequireHost(string op)
        {
            if (!_session.IsConnected)
            {
                _ui.AddSystemMessage("You must be in a multiplayer lobby to use this command.");
                return false;
            }
            if (!_session.IsHost)
            {
                _ui.AddSystemMessage($"Only the host can use {op}.");
                return false;
            }
            return true;
        }

        private void PrintHelp()
        {
            if (_session.IsHost || !_session.IsConnected)
            {
                _ui.AddSystemMessage("HOST COMMANDS:");
                _ui.AddSystemMessage("  /level <1-4|p-1|4-s|cg|sandbox|menu> - load level for everyone");
                _ui.AddSystemMessage("  /cheats [nick|all] [on|off] - grant/toggle sandbox cheats");
                _ui.AddSystemMessage("  /arm [nick|all] [on|off] - grant/toggle Spawner Arm");
                _ui.AddSystemMessage("  /god | /noclip | /nocd [nick|all] [on|off] - toggle cheat");
                _ui.AddSystemMessage("  /heal [nick|all]  |  /revive [nick|all]  |  /killall");
                _ui.AddSystemMessage("  /tphere [nick|all]  |  /tp [nick]  |  /restart  |  /kick <nick>");
            }
            else
            {
                _ui.AddSystemMessage("COMMANDS: /tp [nick], /help");
            }
        }

        private static bool SceneExists(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (Application.CanStreamedLevelBeLoaded(key)) return true;
            try
            {
                foreach (var loc in UnityEngine.AddressableAssets.Addressables.ResourceLocators)
                {
                    if (loc != null &&
                        loc.Locate(key, typeof(UnityEngine.ResourceManagement.ResourceProviders.SceneInstance), out var list) &&
                        list != null && list.Count > 0)
                    {
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public static string ResolveLevelSceneName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string trimmed = raw.Trim();
            if (LevelAliases.TryGetValue(trimmed, out string alias) && SceneExists(alias))
                return alias;

            // Exact scene key (e.g. "Level 1-4", "Endless", "uk_construct")
            if (SceneExists(trimmed))
                return trimmed;

            // Short code like "1-4", "0-1", "p-1", "4-s", "0-e" -> "Level 1-4", "Level P-1", "Level 4-S", "Level 0-E"
            string upper = trimmed.ToUpperInvariant();
            if (!upper.StartsWith("LEVEL ", StringComparison.Ordinal))
            {
                string withPrefix = "Level " + upper;
                if (SceneExists(withPrefix))
                    return withPrefix;
            }
            else
            {
                string normalized = "Level " + upper.Substring(6).Trim();
                if (SceneExists(normalized))
                    return normalized;
            }
            return null;
        }

        private void CmdLevel(string[] parts)
        {
            if (parts.Length < 2)
            {
                _ui.AddSystemMessage("Usage: /level <1-4|p-1|4-s|cg|sandbox|menu>");
                return;
            }
            string raw = string.Join(" ", parts, 1, parts.Length - 1);
            string resolved = ResolveLevelSceneName(raw);
            if (string.IsNullOrEmpty(resolved))
            {
                _ui.AddSystemMessage($"Unknown level '{raw}'. Examples: 0-1, 1-4, 3-2, 4-s, p-1, cg, sandbox, menu");
                return;
            }
            CommandsExecuted++;
            MpRuntime.Instance?.Levels?.HostChangeLevel(resolved, true);
        }

        private bool TryParseTargetAndMode(string[] parts, out List<byte> targets, out byte mode, out string targetLabel)
        {
            targets = new List<byte>();
            mode = 2; // 0=off, 1=on, 2=toggle
            targetLabel = _session.LocalPlayerName ?? "Host";

            if (parts.Length == 1)
            {
                targets.Add(_session.LocalPlayerId);
                return true;
            }

            // Check if last token is on/off
            int argEnd = parts.Length;
            string last = parts[parts.Length - 1].ToLowerInvariant();
            if (last == "on" || last == "true" || last == "1")
            {
                mode = 1;
                argEnd = parts.Length - 1;
            }
            else if (last == "off" || last == "false" || last == "0")
            {
                mode = 0;
                argEnd = parts.Length - 1;
            }

            if (argEnd <= 1)
            {
                targets.Add(_session.LocalPlayerId);
                return true;
            }

            string who = string.Join(" ", parts, 1, argEnd - 1).Trim();
            return ResolveTargets(who, out targets, out targetLabel);
        }

        private bool ResolveTargets(string who, out List<byte> targets, out string label)
        {
            targets = new List<byte>();
            label = "";
            if (string.IsNullOrWhiteSpace(who) || who.Equals("me", StringComparison.OrdinalIgnoreCase) || who.Equals("self", StringComparison.OrdinalIgnoreCase))
            {
                targets.Add(_session.LocalPlayerId);
                label = _session.LocalPlayerName ?? "Host";
                return true;
            }
            if (who.Equals("all", StringComparison.OrdinalIgnoreCase) || who == "*")
            {
                foreach (var kv in _session.Players) targets.Add(kv.Key);
                label = "ALL PLAYERS";
                return targets.Count > 0;
            }

            // 1. Exact case-insensitive match
            foreach (var kv in _session.Players)
            {
                if (string.Equals(kv.Value.Name, who, StringComparison.OrdinalIgnoreCase))
                {
                    targets.Add(kv.Key);
                    label = kv.Value.Name;
                    return true;
                }
            }
            // 2. Prefix or substring match
            foreach (var kv in _session.Players)
            {
                if (!string.IsNullOrEmpty(kv.Value.Name) && kv.Value.Name.IndexOf(who, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    targets.Add(kv.Key);
                    label = kv.Value.Name;
                    return true;
                }
            }
            // 3. Peer ID match
            if (byte.TryParse(who, out byte pid) && _session.Players.TryGetValue(pid, out PlayerInfo pi))
            {
                targets.Add(pid);
                label = pi.Name ?? $"P{pid}";
                return true;
            }

            _ui.AddSystemMessage($"Player '{who}' not found.");
            return false;
        }

        private void CmdTargetCheat(string[] parts, HostAdminOp op, string displayName)
        {
            if (SessionManager.GetSafeSceneName() == "Main Menu")
            {
                _ui.AddSystemMessage($"{displayName} can only be toggled inside a level.");
                return;
            }
            if (!TryParseTargetAndMode(parts, out List<byte> targets, out byte mode, out string targetLabel))
                return;

            CommandsExecuted++;
            for (int i = 0; i < targets.Count; i++)
            {
                DispatchAdminOp(targets[i], op, mode, Vector3.zero);
            }
        }

        private void CmdSimpleTargetOp(string[] parts, HostAdminOp op, string verb)
        {
            string who = parts.Length >= 2 ? string.Join(" ", parts, 1, parts.Length - 1) : "";
            if (!ResolveTargets(who, out List<byte> targets, out _))
                return;
            CommandsExecuted++;
            for (int i = 0; i < targets.Count; i++)
            {
                DispatchAdminOp(targets[i], op, 1, Vector3.zero);
            }
        }

        private void CmdRevive(string[] parts)
        {
            string who = parts.Length >= 2 ? string.Join(" ", parts, 1, parts.Length - 1) : "";
            if (!ResolveTargets(who, out List<byte> targets, out _))
                return;
            Vector3 hostPos = MonoSingleton<NewMovement>.Instance != null
                ? MonoSingleton<NewMovement>.Instance.transform.position + Vector3.up * 0.5f
                : Vector3.zero;
            CommandsExecuted++;
            for (int i = 0; i < targets.Count; i++)
            {
                DispatchAdminOp(targets[i], HostAdminOp.Revive, 1, hostPos);
            }
        }

        private void CmdTpTo(string[] parts)
        {
            if (!_session.IsConnected)
            {
                _ui.AddSystemMessage("Not connected to a lobby.");
                return;
            }
            if (parts.Length >= 2)
            {
                string who = string.Join(" ", parts, 1, parts.Length - 1);
                if (!ResolveTargets(who, out List<byte> targets, out _)) return;
                byte tid = targets[0];
                if (tid == _session.LocalPlayerId)
                {
                    _ui.AddSystemMessage("Cannot teleport to yourself.");
                    return;
                }
                if (_session.Players.TryGetValue(tid, out PlayerInfo pi))
                {
                    MpRuntime.Instance?.Players?.TeleportLocalPlayer(pi.Position + Vector3.up, $"Teleported to {pi.Name}");
                }
                return;
            }
            foreach (var kv in _session.Players)
            {
                if (kv.Key != _session.LocalPlayerId)
                {
                    MpRuntime.Instance?.Players?.TeleportLocalPlayer(kv.Value.Position + Vector3.up, $"Teleported to {kv.Value.Name}");
                    return;
                }
            }
            _ui.AddSystemMessage("No other players to teleport to.");
        }

        private void CmdTpHere(string[] parts)
        {
            if (MonoSingleton<NewMovement>.Instance == null)
            {
                _ui.AddSystemMessage("Must be inside a level to teleport players.");
                return;
            }
            string who = parts.Length >= 2 ? string.Join(" ", parts, 1, parts.Length - 1) : "all";
            if (!ResolveTargets(who, out List<byte> targets, out _))
                return;
            Vector3 dest = MonoSingleton<NewMovement>.Instance.transform.position + Vector3.up * 0.5f;
            for (int i = 0; i < targets.Count; i++)
            {
                byte pid = targets[i];
                if (pid == _session.LocalPlayerId) continue;
                MpRuntime.Instance?.Players?.SendTeleportPlayer(pid, dest, $"Teleported to {_session.LocalPlayerName}");
            }
            CommandsExecuted++;
        }

        private void CmdKillAll()
        {
            EnemyTracker et = MonoSingleton<EnemyTracker>.Instance;
            if (et == null) return;
            List<EnemyIdentifier> list = et.GetCurrentEnemies();
            if (list != null)
            {
                var snapshot = new List<EnemyIdentifier>(list);
                for (int i = 0; i < snapshot.Count; i++)
                {
                    EnemyIdentifier e = snapshot[i];
                    if (e == null || e.dead || !e.gameObject.activeInHierarchy || StablePathId.IsInCheckpointTemplate(e.transform))
                        continue;
                    try
                    {
                        e.InstaKill();
                    }
                    catch { }
                }
            }
            CommandsExecuted++;
        }

        private void CmdRestart()
        {
            string scene = SessionManager.GetSafeSceneName();
            if (scene == "Main Menu") return;
            CommandsExecuted++;
            if (MonoSingleton<OptionsManager>.Instance != null)
                MonoSingleton<OptionsManager>.Instance.RestartMission();
            else
                MpRuntime.Instance?.Levels?.HostChangeLevel(scene, true);
        }

        private void CmdKick(string[] parts)
        {
            if (parts.Length < 2)
            {
                _ui.AddSystemMessage("Usage: /kick <nick>");
                return;
            }
            string who = string.Join(" ", parts, 1, parts.Length - 1);
            if (!ResolveTargets(who, out List<byte> targets, out _)) return;
            byte tid = targets[0];
            if (tid == 0) return;
            CommandsExecuted++;
            _session.KickPlayer(tid);
        }

        private void CmdLag(string[] parts)
        {
            if (parts.Length < 2)
            {
                _ui.AddSystemMessage("Usage: /lag <rttMs> [jitterMs] [lossPct]");
                return;
            }
            float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float rtt);
            float jit = parts.Length >= 3 && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float j) ? j : 0f;
            float loss = parts.Length >= 4 && float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float l) ? l : 0f;
            _session.Transport.LagSimulator.ConfigureAddedRtt(rtt, jit, loss);
            _ui.AddSystemMessage($"[LagSim] RTT={rtt:F0}ms Jitter={jit:F0}ms Loss={loss:F0}%");
        }

        private void DispatchAdminOp(byte targetPeerId, HostAdminOp op, byte arg, Vector3 pos)
        {
            if (targetPeerId == _session.LocalPlayerId)
            {
                ApplyAdminOpLocally(op, arg, pos);
                return;
            }
            _session.SendPacket(targetPeerId, PacketType.HostAdminCmd, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte((byte)op);
                w.WriteByte(arg);
                w.WriteVector3(pos);
            });
        }

        private void OnHostAdminCmdReceived(byte fromPeer, NetReader r)
        {
            // Strict security: only Host (peer 0) may issue admin commands!
            if (_session.IsHost || fromPeer != 0) return;
            HostAdminOp op = (HostAdminOp)r.ReadByte();
            byte arg = r.ReadByte();
            Vector3 pos = r.Remaining >= 12 ? r.ReadVector3() : Vector3.zero;
            ApplyAdminOpLocally(op, arg, pos);
        }

        private void ApplyAdminOpLocally(HostAdminOp op, byte arg, Vector3 pos)
        {
            RemoteAdminOpsApplied++;
            LastAppliedOp = op.ToString();

            switch (op)
            {
                case HostAdminOp.SetCheats:
                    ApplyLocalCheats(arg);
                    break;
                case HostAdminOp.SetSpawnerArm:
                    ApplyLocalSpecificCheat<SummonSandboxArm>(arg, "SPAWNER ARM");
                    break;
                case HostAdminOp.SetGodMode:
                    ApplyLocalSpecificCheat<Invincibility>(arg, "GOD MODE");
                    break;
                case HostAdminOp.SetNoclip:
                    ApplyLocalSpecificCheat<Noclip>(arg, "NOCLIP");
                    break;
                case HostAdminOp.SetNoCooldown:
                    ApplyLocalSpecificCheat<NoWeaponCooldown>(arg, "NO COOLDOWN");
                    break;
                case HostAdminOp.Heal:
                    ApplyLocalHeal();
                    break;
                case HostAdminOp.Revive:
                    ApplyLocalRevive(pos);
                    break;
            }
        }

        private void ApplyLocalCheats(byte mode)
        {
            CheatsController cc = MonoSingleton<CheatsController>.Instance;
            if (cc == null)
            {
                _ui.AddSystemMessage("CheatsController not available in this scene.");
                return;
            }
            bool targetState = mode == 1 ? true : (mode == 0 ? false : !cc.cheatsEnabled);
            if (targetState)
            {
                cc.ActivateCheats();
                try { cc.PlayToggleSound(true); } catch { }
                SendHudNotice("CHEATS ENABLED BY HOST (PRESS ~ OR HOME)");
            }
            else
            {
                DisableAllLocalCheats(cc);
                SendHudNotice("CHEATS DISABLED BY HOST");
            }
        }

        private void ApplyLocalSpecificCheat<T>(byte mode, string label) where T : class, ICheat
        {
            CheatsController cc = MonoSingleton<CheatsController>.Instance;
            CheatsManager cm = MonoSingleton<CheatsManager>.Instance;
            if (cc == null || cm == null)
            {
                _ui.AddSystemMessage($"{label} is only available inside a level.");
                return;
            }
            T cheat = cm.GetCheatInstance<T>();
            if (cheat == null)
            {
                _ui.AddSystemMessage($"{label} is not registered in this scene.");
                return;
            }
            bool targetState = mode == 1 ? true : (mode == 0 ? false : !cheat.IsActive);
            if (targetState && !cc.cheatsEnabled)
            {
                cc.ActivateCheats();
            }
            cm.SetCheatActive(cheat, targetState, saveState: false);
            try
            {
                cm.RefreshCheatStates();
                cc.PlayToggleSound(targetState);
            }
            catch { }
            SendHudNotice($"{label} {(targetState ? "ENABLED" : "DISABLED")} BY HOST");
        }

        private static void DisableAllLocalCheats(CheatsController cc)
        {
            CheatsManager cm = MonoSingleton<CheatsManager>.Instance;
            if (cm != null)
            {
                try
                {
                    cm.DisableCheat("ultrakill.spawner-arm");
                    cm.DisableCheat("ultrakill.invincibility");
                    cm.DisableCheat("ultrakill.noclip");
                    cm.DisableCheat("ultrakill.flight");
                    cm.DisableCheat("ultrakill.no-weapon-cooldown");
                    cm.DisableCheat("ultrakill.infinite-wall-jumps");
                    cm.DisableCheat("ultrakill.infinite-power-ups");
                    cm.DisableCheat("ultrakill.full-bright");
                    cm.DisableCheat("ultrakill.blind-enemies");
                    cm.DisableCheat("ultrakill.enemy-ignore-player");
                    cm.HideMenu();
                    cm.RefreshCheatStates();
                }
                catch { }
            }
            if (MonoSingleton<AssistController>.Instance != null)
                MonoSingleton<AssistController>.Instance.cheatsEnabled = false;
            cc.cheatsEnabled = false;
            try { cc.PlayToggleSound(false); } catch { }
        }

        private static void ApplyLocalHeal()
        {
            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm == null || nm.dead) return;
            nm.ForceAntiHP(0f, silent: true);
            nm.GetHealth(200, silent: false);
            SendHudNotice("HEALED BY HOST");
        }

        private static void ApplyLocalRevive(Vector3 hostPos)
        {
            MpRuntime.Instance?.DeathSync?.ReviveLocal(hostPos.sqrMagnitude > 0.01f ? hostPos : (Vector3?)null);
        }

        private static void SendHudNotice(string msg)
        {
            try
            {
                if (MonoSingleton<HudMessageReceiver>.Instance != null)
                    MonoSingleton<HudMessageReceiver>.Instance.SendHudMessage(msg, "", "", 0, silent: true);
            }
            catch { }
        }
    }
}
