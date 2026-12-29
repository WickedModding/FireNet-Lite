using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Logic;
using TMPro;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UltrakillFullMP.Sync.Players;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;

namespace UltrakillFullMP.Sync.Modes
{
    public sealed partial class SecretLevelsSync
    {
        public void BroadcastPuzzleSolved(PuzzleController pc)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || pc == null) return;
            if (StablePathId.IsInCheckpointTemplate(pc.transform)) return;
            ulong id = _registry.GetId(pc);
            if (id == 0UL) id = StablePathId.Compute(pc);
            if (id == 0UL || _solvedPuzzles.ContainsKey(id)) return;

            PuzzlePanel[] panels = F_PcPanels(pc) ?? pc.GetComponentsInChildren<PuzzlePanel>(true);
            List<ushort> indices = new List<ushort>(pc.activatedPanels != null ? pc.activatedPanels.Count : 0);
            List<byte> colors = new List<byte>(pc.activatedPanels != null ? pc.activatedPanels.Count : 0);
            if (panels != null && pc.activatedPanels != null)
            {
                for (int i = 0; i < pc.activatedPanels.Count; i++)
                {
                    PuzzlePanel ap = pc.activatedPanels[i];
                    if (ap == null) continue;
                    int idx = System.Array.IndexOf(panels, ap);
                    if (idx < 0 || idx > ushort.MaxValue) continue;
                    byte col = (pc.activatedColors != null && i < pc.activatedColors.Count) ? (byte)pc.activatedColors[i] : (byte)TileColor.None;
                    indices.Add((ushort)idx);
                    colors.Add(col);
                }
            }

            SolvedPuzzleData data = new SolvedPuzzleData
            {
                PanelIndices = indices.ToArray(),
                Colors = colors.ToArray()
            };
            _solvedPuzzles[id] = data;

            _session.Broadcast(PacketType.Secret1SPuzzle, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(2);
                w.WriteULong(id);
                ushort count = (ushort)data.PanelIndices.Length;
                w.WriteUShort(count);
                for (int i = 0; i < count; i++)
                {
                    w.WriteUShort(data.PanelIndices[i]);
                    w.WriteByte(data.Colors[i]);
                }
            });
        }

        private PuzzleController ResolvePuzzle(ulong id)
        {
            PuzzleController pc = _registry.Resolve(_registry.Puzzles, id);
            if (pc != null) return pc;
            PuzzleController[] all = UnityEngine.Object.FindObjectsOfType<PuzzleController>(true);
            for (int i = 0; i < all.Length; i++)
            {
                PuzzleController cand = all[i];
                if (cand == null || StablePathId.IsInCheckpointTemplate(cand.transform)) continue;
                if (StablePathId.Compute(cand) == id) return cand;
            }
            return null;
        }

        private bool TryApplyRemotePuzzleSolve(ulong id, SolvedPuzzleData data, bool allowDefer)
        {
            PuzzleController pc = ResolvePuzzle(id);
            if (pc == null) return false;
            if (pc.solved) return true;

            if (!pc.gameObject.activeInHierarchy)
            {
                World.DoorAndArenaSync.WakeTransformChain(pc.transform);
            }

            PuzzlePanel[] panels = F_PcPanels(pc);
            bool allPanelsReady = panels != null;
            if (allPanelsReady)
            {
                for (int i = 0; i < panels.Length; i++)
                {
                    PuzzlePanel p = panels[i];
                    if (p == null || F_PanelImg(p) == null || p.pl == null)
                    {
                        allPanelsReady = false;
                        break;
                    }
                }
            }
            bool ready = F_PcImg(pc) != null && allPanelsReady;

            if (!ready && allowDefer)
            {
                bool queued = false;
                for (int i = 0; i < _pendingPuzzleSolves.Count; i++)
                {
                    if (_pendingPuzzleSolves[i].PuzzleId == id)
                    {
                        queued = true;
                        break;
                    }
                }
                if (!queued)
                {
                    _pendingPuzzleSolves.Add(new PendingPuzzleSolve
                    {
                        PuzzleId = id,
                        Data = data,
                        QueuedAt = Time.realtimeSinceStartup
                    });
                }
                return false;
            }

            if (F_PcImg(pc) == null) F_PcImg(pc) = pc.GetComponent<UnityEngine.UI.Image>();
            if (panels == null)
            {
                panels = pc.GetComponentsInChildren<PuzzlePanel>(true);
                F_PcPanels(pc) = panels;
                allPanelsReady = false;
            }

            using (SyncScope.EnterRemote())
            {
                if (allPanelsReady)
                {
                    pc.ResetPuzzle();
                }
                else
                {
                    pc.puzzleInProgress = false;
                    pc.activatedPanels.Clear();
                    pc.activatedColors.Clear();
                }

                if (panels != null && data.PanelIndices != null && data.Colors != null)
                {
                    int len = Mathf.Min(data.PanelIndices.Length, data.Colors.Length);
                    for (int i = 0; i < len; i++)
                    {
                        int idx = data.PanelIndices[i];
                        if (idx < 0 || idx >= panels.Length) continue;
                        PuzzlePanel cur = panels[idx];
                        if (cur == null) continue;
                        TileColor col = (TileColor)data.Colors[i];

                        if (F_PanelImg(cur) != null && cur.pl != null)
                        {
                            if (i > 0 && cur.tileType != TileType.Start)
                            {
                                int prevIdx = data.PanelIndices[i - 1];
                                if (prevIdx >= 0 && prevIdx < panels.Length && panels[prevIdx] != null)
                                {
                                    PuzzlePanel prev = panels[prevIdx];
                                    if (Vector3.Distance(cur.transform.localPosition, prev.transform.localPosition) < (float)(cur.pl.length - 3))
                                    {
                                        cur.pl.DrawLine(cur.transform.localPosition, prev.transform.localPosition, col);
                                    }
                                }
                            }
                            cur.Activate(col);
                        }
                        pc.activatedPanels.Add(cur);
                        pc.activatedColors.Add(col);
                    }
                }

                if (F_PcImg(pc) != null)
                {
                    pc.Success();
                }
                else
                {
                    pc.solved = true;
                    pc.puzzleInProgress = false;
                    if (pc.toActivate != null)
                    {
                        for (int i = 0; i < pc.toActivate.Length; i++)
                        {
                            if (pc.toActivate[i] != null) pc.toActivate[i].SetActive(true);
                        }
                    }
                }
            }

            PuzzlesSolvedSyncedCount++;
            return true;
        }

        private void OnPuzzleReceived(byte fromPeer, NetReader r)
        {
            byte op = r.ReadByte();
            if (op != 2) return;
            ulong id = r.ReadULong();
            ushort count = r.ReadUShort();
            ushort[] indices = new ushort[count];
            byte[] colors = new byte[count];
            for (int i = 0; i < count; i++)
            {
                indices[i] = r.ReadUShort();
                colors[i] = r.ReadByte();
            }

            SolvedPuzzleData data = new SolvedPuzzleData
            {
                PanelIndices = indices,
                Colors = colors
            };
            bool alreadyRecorded = _solvedPuzzles.ContainsKey(id);
            _solvedPuzzles[id] = data;

            if (_session.IsHost && !alreadyRecorded)
            {
                _session.SendToAllClients(PacketType.Secret1SPuzzle, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(2);
                    w.WriteULong(id);
                    w.WriteUShort(count);
                    for (int i = 0; i < count; i++)
                    {
                        w.WriteUShort(indices[i]);
                        w.WriteByte(colors[i]);
                    }
                }, fromPeer);
            }

            TryApplyRemotePuzzleSolve(id, data, allowDefer: true);
        }

    }

    [HarmonyPatch(typeof(PuzzleController), nameof(PuzzleController.Success))]
    internal static class Patch_PuzzleController_Success
    {
        private static void Postfix(PuzzleController __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || __instance == null) return;
            MpRuntime.Instance.Secrets.BroadcastPuzzleSolved(__instance);
        }
    }

    // 5-S: Shared Fish Index ONLY; fishing rod gameplay remains 100% client-side
}
