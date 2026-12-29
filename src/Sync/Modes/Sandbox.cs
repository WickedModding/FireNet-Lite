using System.Collections.Generic;
using HarmonyLib;
using Sandbox;
using Sandbox.Arm;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Modes
{
    public sealed class SandboxSync
    {
        private readonly SessionManager _session;
        private readonly Dictionary<uint, GameObject> _spawnedById = new Dictionary<uint, GameObject>();
        private readonly Dictionary<GameObject, uint> _idByGo = new Dictionary<GameObject, uint>();
        private readonly Dictionary<string, SpawnableObject> _catalog = new Dictionary<string, SpawnableObject>();
        private uint _nextLocalId = 1;
        public int SpawnedPropsReceived { get; private set; }
        public int DestroyEventsReceived { get; private set; }

        public SandboxSync(SessionManager session)
        {
            _session = session;
            _session.RegisterHandler(PacketType.SandboxSpawn, OnSandboxSpawnReceived);
            _session.RegisterHandler(PacketType.SandboxDestroy, OnSandboxDestroyReceived);
            _session.RegisterHandler(PacketType.SandboxClear, OnSandboxClearReceived);
        }

        public void OnSceneLoaded()
        {
            _spawnedById.Clear();
            _idByGo.Clear();
            _catalog.Clear();
            SpawnedPropsReceived = 0;
            DestroyEventsReceived = 0;
            BuildCatalog();
        }

        private void BuildCatalog()
        {
            SpawnableObject[] all = Resources.FindObjectsOfTypeAll<SpawnableObject>();
            for (int i = 0; i < all.Length; i++)
            {
                SpawnableObject so = all[i];
                if (so == null || string.IsNullOrEmpty(so.identifier)) continue;
                if (!_catalog.ContainsKey(so.identifier))
                    _catalog[so.identifier] = so;
            }
        }

        public void BroadcastSpawn(string identifier, Vector3 pos, Quaternion rot, Vector3 scale, bool isBrush, GameObject spawnedGo = null)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || string.IsNullOrEmpty(identifier)) return;
            uint netId = ((uint)_session.LocalPlayerId << 24) | (_nextLocalId++ & 0x00FFFFFFu);
            if (spawnedGo != null)
            {
                _spawnedById[netId] = spawnedGo;
                _idByGo[spawnedGo] = netId;
            }
            _session.Broadcast(PacketType.SandboxSpawn, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteUInt(netId);
                w.WriteString(identifier);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
                w.WriteVector3(scale);
                w.WriteBool(isBrush);
            });
        }

        public void BroadcastDestroy(GameObject go)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || go == null) return;
            if (!_idByGo.TryGetValue(go, out uint netId)) return;
            _idByGo.Remove(go);
            _spawnedById.Remove(netId);
            _session.Broadcast(PacketType.SandboxDestroy, DeliveryChannel.ReliableOrdered, w => w.WriteUInt(netId));
        }

        public void BroadcastClear()
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote) return;
            _spawnedById.Clear();
            _idByGo.Clear();
            _session.Broadcast(PacketType.SandboxClear, DeliveryChannel.ReliableOrdered, null);
        }

        public void SpawnTestProp(string identifier, Vector3 pos)
        {
            if (_catalog.Count == 0) BuildCatalog();
            if (_catalog.TryGetValue(identifier, out SpawnableObject so) && so.gameObject != null)
            {
                using (SyncScope.EnterRemote())
                {
                    GameObject go = UnityEngine.Object.Instantiate(so.gameObject, pos, Quaternion.identity);
                    go.SetActive(true);
                    BroadcastSpawnForce(identifier, pos, Quaternion.identity, go.transform.localScale, false, go);
                }
            }
            else
            {
                // Spawn a universal synced crate proxy so test/fallback always works
                GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = $"UKMP_SandboxProp_{identifier}";
                cube.transform.position = pos;
                cube.transform.localScale = Vector3.one * 2f;
                BroadcastSpawnForce("__proxy_cube__", pos, Quaternion.identity, cube.transform.localScale, false, cube);
            }
        }

        private void BroadcastSpawnForce(string identifier, Vector3 pos, Quaternion rot, Vector3 scale, bool isBrush, GameObject spawnedGo)
        {
            uint netId = ((uint)_session.LocalPlayerId << 24) | (_nextLocalId++ & 0x00FFFFFFu);
            _spawnedById[netId] = spawnedGo;
            _idByGo[spawnedGo] = netId;
            _session.Broadcast(PacketType.SandboxSpawn, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteUInt(netId);
                w.WriteString(identifier);
                w.WriteVector3(pos);
                w.WriteQuaternionCompact(rot);
                w.WriteVector3(scale);
                w.WriteBool(isBrush);
            });
        }

        private void OnSandboxSpawnReceived(byte fromPeer, NetReader r)
        {
            uint netId = r.ReadUInt();
            string identifier = r.ReadString();
            Vector3 pos = r.ReadVector3();
            Quaternion rot = r.ReadQuaternionCompact();
            Vector3 scale = r.ReadVector3();
            bool isBrush = r.ReadBool();

            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.SandboxSpawn, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteUInt(netId);
                    w.WriteString(identifier);
                    w.WriteVector3(pos);
                    w.WriteQuaternionCompact(rot);
                    w.WriteVector3(scale);
                    w.WriteBool(isBrush);
                }, fromPeer);
            }
            if (_spawnedById.ContainsKey(netId)) return;

            if (_catalog.Count == 0) BuildCatalog();
            using (SyncScope.EnterRemote())
            {
                GameObject go = null;
                if (identifier == "__proxy_cube__")
                {
                    go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    go.name = $"UKMP_SandboxProp_{netId}";
                    go.transform.SetPositionAndRotation(pos, rot);
                    go.transform.localScale = scale;
                }
                else if (_catalog.TryGetValue(identifier, out SpawnableObject so) && so.gameObject != null)
                {
                    go = isBrush
                        ? SandboxUtils.CreateFinalBlock(so, pos, scale, so.isWater)
                        : UnityEngine.Object.Instantiate(so.gameObject, pos, rot);
                    if (go != null)
                    {
                        if (!isBrush) go.transform.localScale = scale;
                        go.SetActive(true);
                    }
                }
                if (go != null)
                {
                    _spawnedById[netId] = go;
                    _idByGo[go] = netId;
                    SpawnedPropsReceived++;
                }
            }
        }

        private void OnSandboxDestroyReceived(byte fromPeer, NetReader r)
        {
            uint netId = r.ReadUInt();
            if (_session.IsHost)
                _session.SendToAllClients(PacketType.SandboxDestroy, DeliveryChannel.ReliableOrdered, w => w.WriteUInt(netId), fromPeer);
            if (_spawnedById.TryGetValue(netId, out GameObject go))
            {
                _spawnedById.Remove(netId);
                if (go != null)
                {
                    _idByGo.Remove(go);
                    UnityEngine.Object.Destroy(go);
                }
                DestroyEventsReceived++;
            }
        }

        private void OnSandboxClearReceived(byte fromPeer, NetReader r)
        {
            if (_session.IsHost)
                _session.SendToAllClients(PacketType.SandboxClear, DeliveryChannel.ReliableOrdered, null, fromPeer);
            _spawnedById.Clear();
            _idByGo.Clear();
            using (SyncScope.EnterRemote())
            {
                SandboxSaver.Clear();
            }
        }
    }

    [HarmonyPatch(typeof(SandboxSaver), nameof(SandboxSaver.Clear))]
    internal static class Patch_SandboxSaver_Clear
    {
        private static void Postfix()
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Sandbox.BroadcastClear();
        }
    }

    [HarmonyPatch(typeof(PlaceMode), nameof(PlaceMode.OnPrimaryDown))]
    internal static class Patch_PlaceMode_OnPrimaryDown
    {
        private static void Postfix(PlaceMode __instance)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            var objField = AccessTools.Field(typeof(ArmModeWithHeldPreview), "currentObject");
            SpawnableObject so = objField?.GetValue(__instance) as SpawnableObject;
            if (so == null || string.IsNullOrEmpty(so.identifier)) return;
            var hostArmField = AccessTools.Field(typeof(ArmModeWithHeldPreview), "hostArm");
            SandboxArm arm = hostArmField?.GetValue(__instance) as SandboxArm;
            if (arm == null || !arm.hitSomething) return;
            MpRuntime.Instance.Sandbox.BroadcastSpawn(so.identifier, arm.hit.point, Quaternion.identity, so.gameObject != null ? so.gameObject.transform.localScale : Vector3.one, false, null);
        }
    }
}
