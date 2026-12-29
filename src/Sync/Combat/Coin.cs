using System.Collections.Generic;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Combat
{
    public sealed class CoinSyncManager
    {
        private readonly SessionManager _session;
        private readonly Dictionary<uint, Coin> _byId = new Dictionary<uint, Coin>();
        private readonly Dictionary<Coin, uint> _byCoin = new Dictionary<Coin, uint>();
        private readonly HashSet<int> _remoteShotCoinIds = new HashSet<int>();
        private uint _nextLocalCoinSeq = 1;
        private int _remoteCoinsSpawned;
        public int RemoteCoinsSpawned => _remoteCoinsSpawned;
        private GameObject _coinTemplate;
        private Coin _lastLocalSpawnedCoin;

        internal static bool InRemoteCoinReflect;

        public CoinSyncManager(SessionManager session)
        {
            _session = session;
            _session.RegisterHandler(PacketType.CoinSpawn, OnCoinSpawnReceived);
            _session.RegisterHandler(PacketType.CoinShoot, OnCoinShootReceived);
        }

        public void OnSceneLoaded()
        {
            _byId.Clear();
            _byCoin.Clear();
            _remoteShotCoinIds.Clear();
            InRemoteCoinReflect = false;
            _remoteCoinsSpawned = 0;
            _coinTemplate = null;
            _lastLocalSpawnedCoin = null;
        }

        internal void OnLocalCoinStart(Coin c)
        {
            if (c != null) _lastLocalSpawnedCoin = c;
        }

        internal void MarkRemoteShotCoin(Coin c)
        {
            if (c != null) _remoteShotCoinIds.Add(c.GetInstanceID());
        }

        internal bool ConsumeRemoteShotCoin(Coin c)
        {
            return c != null && _remoteShotCoinIds.Remove(c.GetInstanceID());
        }

        public uint RegisterCoin(Coin c, uint explicitId = 0u)
        {
            if (c == null) return 0u;
            if (_byCoin.TryGetValue(c, out uint existing)) return existing;
            uint id = explicitId != 0u ? explicitId : (((uint)_session.LocalPlayerId << 24) | (_nextLocalCoinSeq++ & 0x00FFFFFFu));
            _byId[id] = c;
            _byCoin[c] = id;
            return id;
        }

        public void BroadcastLocalCoinThrown(Revolver rev)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || rev == null) return;
            if (rev.coin != null) _coinTemplate = rev.coin;

            Camera cam = Camera.main;
            Vector3 pos = cam != null ? cam.transform.position + cam.transform.forward * 0.5f : rev.transform.position;
            Vector3 dir = cam != null ? cam.transform.forward : rev.transform.forward;
            Vector3 playerVel = MonoSingleton<NewMovement>.Instance != null && MonoSingleton<NewMovement>.Instance.rb != null
                ? MonoSingleton<NewMovement>.Instance.rb.velocity
                : Vector3.zero;
            Vector3 coinVel = dir * 20f + Vector3.up * 13.5f + playerVel;
            uint coinId = ((uint)_session.LocalPlayerId << 24) | (_nextLocalCoinSeq++ & 0x00FFFFFFu);

            // Match the just-spawned Coin via Patch_Coin_Start (no FindObjectsOfType<Coin> scene scan!)
            Coin closest = _lastLocalSpawnedCoin;
            _lastLocalSpawnedCoin = null;
            if (closest != null && (_byCoin.ContainsKey(closest) || (closest.transform.position - pos).sqrMagnitude > 25f))
            {
                closest = null;
            }
            if (closest != null)
            {
                _byId[coinId] = closest;
                _byCoin[closest] = coinId;
                coinVel = closest.rb != null ? closest.rb.velocity : coinVel;
                pos = closest.transform.position;
            }

            byte ownerId = _session.LocalPlayerId;
            _session.Broadcast(PacketType.CoinSpawn, DeliveryChannel.ReliableUnordered, w =>
            {
                w.WriteUInt(coinId);
                w.WriteByte(ownerId);
                w.WriteVector3(pos);
                w.WriteVector3(coinVel);
            });
        }

        public void BroadcastCoinShot(Coin coin, Vector3 hitPoint)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || coin == null) return;
            if (!_byCoin.TryGetValue(coin, out uint coinId)) return;
            _session.Broadcast(PacketType.CoinShoot, DeliveryChannel.ReliableUnordered, w =>
            {
                w.WriteUInt(coinId);
                w.WriteVector3(hitPoint);
            });
        }

        private void OnCoinSpawnReceived(byte fromPeer, NetReader r)
        {
            uint coinId = r.ReadUInt();
            byte ownerId = r.ReadByte();
            Vector3 pos = r.ReadVector3();
            Vector3 vel = r.ReadVector3();

            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.CoinSpawn, DeliveryChannel.ReliableUnordered, w =>
                {
                    w.WriteUInt(coinId);
                    w.WriteByte(ownerId);
                    w.WriteVector3(pos);
                    w.WriteVector3(vel);
                }, fromPeer);
            }
            if (ownerId == _session.LocalPlayerId || _byId.ContainsKey(coinId)) return;

            GameObject prefab = _coinTemplate;
            if (prefab == null)
            {
                GunControl gc = MonoSingleton<GunControl>.Instance;
                if (gc != null && gc.allWeapons != null)
                {
                    for (int i = 0; i < gc.allWeapons.Count; i++)
                    {
                        GameObject w = gc.allWeapons[i];
                        if (w != null && w.TryGetComponent<Revolver>(out Revolver rev) && rev.coin != null)
                        {
                            prefab = rev.coin;
                            _coinTemplate = prefab;
                            break;
                        }
                    }
                }
            }

            if (prefab != null)
            {
                using (SyncScope.EnterRemote())
                {
                    GameObject go = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity);
                    go.SetActive(true);
                    Coin c = go.GetComponent<Coin>();
                    if (c != null)
                    {
                        if (c.rb != null) c.rb.velocity = vel;
                        _byId[coinId] = c;
                        _byCoin[c] = coinId;
                    }
                }
            }
            else
            {
                // Fallback visible spinning coin proxy when Revolver prefab isn't loaded
                GameObject proxy = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                proxy.name = $"UKMP_Coin_{coinId}";
                proxy.transform.position = pos;
                proxy.transform.localScale = new Vector3(0.32f, 0.04f, 0.32f);
                var rb = proxy.AddComponent<Rigidbody>();
                rb.velocity = vel;
                var mr = proxy.GetComponent<Renderer>();
                if (mr != null) mr.material.color = new Color(1f, 0.85f, 0.1f);
                UnityEngine.Object.Destroy(proxy, 4f);
            }
            _remoteCoinsSpawned++;
        }

        private void OnCoinShootReceived(byte fromPeer, NetReader r)
        {
            uint coinId = r.ReadUInt();
            Vector3 hitPoint = r.ReadVector3();
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.CoinShoot, DeliveryChannel.ReliableUnordered, w =>
                {
                    w.WriteUInt(coinId);
                    w.WriteVector3(hitPoint);
                }, fromPeer);
            }
            if (_byId.TryGetValue(coinId, out Coin coin) && coin != null && !coin.shot)
            {
                MarkRemoteShotCoin(coin);
                using (SyncScope.EnterRemote())
                {
                    coin.DelayedReflectRevolver(hitPoint, null);
                }
            }
        }

        internal void TryCoinPvpRicochet(Coin coin)
        {
            if (!_session.IsConnected || !_session.FriendlyFire || coin == null || InRemoteCoinReflect) return;
            if (MpRuntime.Instance?.Players == null || MpRuntime.Instance.Players.Avatars.Count == 0) return;

            Vector3 origin = coin.transform.position;
            LayerMask envMask = LayerMaskDefaults.Get(LMD.Environment);
            Players.RemotePlayerAvatar bestAv = null;
            float bestDistSq = 900f; // 30m max PvP ricoshot range
            Vector3 bestTarget = Vector3.zero;

            foreach (var kv in MpRuntime.Instance.Players.Avatars)
            {
                Players.RemotePlayerAvatar av = kv.Value;
                if (av == null || !av.gameObject.activeInHierarchy || av.IsDead) continue;
                Vector3 target = av.transform.position + Vector3.up * 0.65f;
                Vector3 diff = target - origin;
                float dSq = diff.sqrMagnitude;
                if (dSq >= bestDistSq || dSq < 0.04f) continue;
                float dist = Mathf.Sqrt(dSq);
                if (Physics.Raycast(origin, diff / dist, dist - 0.35f, envMask, QueryTriggerInteraction.Ignore))
                    continue;
                bestDistSq = dSq;
                bestAv = av;
                bestTarget = target;
            }
            if (bestAv == null) return;

            int baseDmg = Mathf.Clamp(Mathf.RoundToInt(22f + coin.ricochets * 10f + coin.power * 6f), 20, 75);
            Vector3 dir = (bestTarget - origin).normalized;
            MpRuntime.Instance.Players.SendPvpHit(bestAv.PeerId, baseDmg, dir * 12f, bestTarget);

            if (coin.refBeam != null)
            {
                GameObject beamGo = UnityEngine.Object.Instantiate(coin.refBeam, origin, Quaternion.identity);
                LineRenderer lr = beamGo.GetComponent<LineRenderer>();
                if (lr != null)
                {
                    lr.SetPosition(0, origin);
                    lr.SetPosition(1, bestTarget);
                }
            }
        }
    }

    [HarmonyPatch(typeof(Coin), "Start")]
    internal static class Patch_Coin_Start
    {
        private static void Postfix(Coin __instance)
        {
            if (SyncScope.IsApplyingRemote || __instance == null || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Coins.OnLocalCoinStart(__instance);
        }
    }

    [HarmonyPatch(typeof(Revolver), "ThrowCoin")]
    internal static class Patch_Revolver_ThrowCoin
    {
        private static void Postfix(Revolver __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Coins.BroadcastLocalCoinThrown(__instance);
        }
    }

    [HarmonyPatch(typeof(Coin), nameof(Coin.DelayedReflectRevolver))]
    internal static class Patch_Coin_DelayedReflectRevolver
    {
        private static void Prefix(Coin __instance)
        {
            if (CoinSyncManager.InRemoteCoinReflect && __instance != null && MpRuntime.Instance?.Coins != null)
            {
                // Propagate visual-only remote tag across multi-coin chains so remote peers never deal duplicate damage.
                MpRuntime.Instance.Coins.MarkRemoteShotCoin(__instance);
            }
        }

        private static void Postfix(Coin __instance, Vector3 hitp)
        {
            if (SyncScope.IsApplyingRemote || CoinSyncManager.InRemoteCoinReflect || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Coins.BroadcastCoinShot(__instance, hitp);
        }
    }

    [HarmonyPatch(typeof(Coin), nameof(Coin.ReflectRevolver))]
    internal static class Patch_Coin_ReflectRevolver
    {
        private static void Prefix(Coin __instance, out bool __state)
        {
            __state = __instance != null && MpRuntime.Instance?.Coins != null && MpRuntime.Instance.Coins.ConsumeRemoteShotCoin(__instance);
            if (__state)
            {
                CoinSyncManager.InRemoteCoinReflect = true;
            }
        }

        private static void Finalizer(bool __state)
        {
            if (__state)
            {
                CoinSyncManager.InRemoteCoinReflect = false;
            }
        }
    }
}
