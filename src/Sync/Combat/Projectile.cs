using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Portal;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Combat
{
    internal sealed class RemoteSyncedExplosion : MonoBehaviour { }

    public sealed class ProjectileSyncManager
    {
        private readonly SessionManager _session;
        private readonly List<(float Time, Vector3 Pos)> _recentExplosions = new List<(float, Vector3)>(8);
        private readonly List<(float Time, Vector3 Pos)> _recentRemoteExplosions = new List<(float, Vector3)>(8);
        private readonly Collider[] _parryOverlapBuf = new Collider[64];
        public int ParriedProjectilesSynced { get; private set; }

        public ProjectileSyncManager(SessionManager session)
        {
            _session = session;
            _session.RegisterHandler(PacketType.ProjectileParry, OnProjectileParryReceived);
            _session.RegisterHandler(PacketType.ExplosionEvent, OnExplosionEventReceived);
            _session.RegisterHandler(PacketType.ZapEvent, OnZapEventReceived);
        }

        public void OnSceneLoaded()
        {
            ParriedProjectilesSynced = 0;
            _recentExplosions.Clear();
            _recentRemoteExplosions.Clear();
        }

        private static GameObject GetParriedHitPrefab()
        {
            Punch p = MonoSingleton<FistControl>.Instance?.currentPunch;
            if (p != null && p.parriedProjectileHitObject != null)
                return p.parriedProjectileHitObject;
            return DefaultReferenceManager.Instance != null ? DefaultReferenceManager.Instance.explosion : null;
        }

        public void BroadcastProjectileParry(Vector3 pos, Vector3 dir, float speed, float damage, bool playerBullet, bool explosive, bool bigExplosion)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote) return;
            if (dir.sqrMagnitude < 0.001f) dir = Vector3.forward;
            dir.Normalize();
            float sendSpeed = Mathf.Max(speed, 100f);

            _session.Broadcast(PacketType.ProjectileParry, DeliveryChannel.ReliableUnordered, w =>
            {
                w.WriteVector3(pos);
                w.WriteVector3(dir);
                w.WriteFloat(sendSpeed);
                w.WriteFloat(damage);
                w.WriteBool(playerBullet);
                w.WriteBool(explosive);
                w.WriteBool(bigExplosion);
            });
        }

        public void BroadcastExplosion(Vector3 pos, float maxSize, int damage, bool enemy, bool harmless, bool ignite)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote || enemy) return;
            float now = Time.realtimeSinceStartup;
            for (int i = _recentExplosions.Count - 1; i >= 0; i--)
            {
                if (now - _recentExplosions[i].Time > 0.12f)
                {
                    _recentExplosions.RemoveAt(i);
                }
                else if ((_recentExplosions[i].Pos - pos).sqrMagnitude <= 6.25f)
                {
                    return;
                }
            }
            _recentExplosions.Add((now, pos));
            _session.Broadcast(PacketType.ExplosionEvent, DeliveryChannel.ReliableUnordered, w =>
            {
                w.WriteVector3(pos);
                w.WriteFloat(maxSize);
                w.WriteInt(damage);
                w.WriteBool(enemy);
                w.WriteBool(harmless);
                w.WriteBool(ignite);
            });
        }

        public void BroadcastZap(Vector3 pos, float damage)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote) return;
            _session.Broadcast(PacketType.ZapEvent, DeliveryChannel.ReliableUnordered, w =>
            {
                w.WriteVector3(pos);
                w.WriteFloat(damage);
            });
        }

        private void OnProjectileParryReceived(byte fromPeer, NetReader r)
        {
            Vector3 pos = r.ReadVector3();
            Vector3 dir = r.ReadVector3();
            float speed = r.ReadFloat();
            float damage = r.ReadFloat();
            bool playerBullet = r.ReadBool();
            bool explosive = r.ReadBool();
            bool bigExplosion = r.ReadBool();

            if (dir.sqrMagnitude < 0.001f) dir = Vector3.forward;
            dir.Normalize();
            float boostedSpeed = Mathf.Max(speed, 100f);

            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.ProjectileParry, DeliveryChannel.ReliableUnordered, w =>
                {
                    w.WriteVector3(pos);
                    w.WriteVector3(dir);
                    w.WriteFloat(boostedSpeed);
                    w.WriteFloat(damage);
                    w.WriteBool(playerBullet);
                    w.WriteBool(explosive);
                    w.WriteBool(bigExplosion);
                }, fromPeer);
            }

            ParriedProjectilesSynced++;

            // Find closest live non-parried projectile within 12m via non-alloc physics overlap (no FindObjectsOfType scene scan!)
            Projectile best = null;
            float bestDistSq = 144f;
            int hitCount = Physics.OverlapSphereNonAlloc(pos, 12f, _parryOverlapBuf, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < hitCount; i++)
            {
                Collider col = _parryOverlapBuf[i];
                _parryOverlapBuf[i] = null;
                if (col == null) continue;
                Projectile cand = col.GetComponent<Projectile>();
                if (cand == null) cand = col.GetComponentInParent<Projectile>();
                if (cand == null || cand.parried) continue;
                if (!playerBullet && cand.friendly) continue;
                float dSq = (cand.transform.position - pos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = cand;
                }
            }

            using (SyncScope.EnterRemote())
            {
                if (best != null)
                {
                    ConfigureParriedProjectile(best, pos, dir, boostedSpeed, Mathf.Max(damage, best.damage, 5f), playerBullet);
                }
                else if (DefaultReferenceManager.Instance != null && DefaultReferenceManager.Instance.projectile != null)
                {
                    // Fallback when lag caused the original projectile to expire/hit earlier on this peer
                    GameObject go = UnityEngine.Object.Instantiate(DefaultReferenceManager.Instance.projectile, pos, Quaternion.LookRotation(dir));
                    Projectile spawned = go.GetComponent<Projectile>();
                    if (spawned != null)
                    {
                        ConfigureParriedProjectile(spawned, pos, dir, Mathf.Max(boostedSpeed, 120f), Mathf.Max(damage, 5f), playerBullet);
                    }
                }
            }
        }

        private void ConfigureParriedProjectile(Projectile p, Vector3 pos, Vector3 dir, float speed, float damage, bool playerBullet)
        {
            p.transform.SetParent(null, true);
            p.transform.position = pos;
            p.transform.forward = dir;
            p.hittingPlayer = false;
            p.friendly = true;
            p.parried = true;
            p.boosted = playerBullet;
            p.homingType = HomingType.None;
            p.precheckForCollisions = true;
            p.explosive = false;
            p.speed = speed;
            // For client-originated Projectile Boost (playerBullet == true), the Client runs the local explosion and forwards
            // authoritative 1x EnemyDamageRequest + ExplosionEvent so the Client gets native +PROJECTILE BOOST / +EXPLODED / kills.
            // Keep Host's mirrored playerBullet visual-only to avoid double damage or stealing kills/style.
            bool hostDealsDamage = _session.IsHost && !playerBullet;
            p.damage = hostDealsDamage ? damage : 0f;
            p.explosionEffect = hostDealsDamage ? GetParriedHitPrefab() : null;
            try { p.SetPortalTravellerType(PortalTravellerType.PLAYER_PROJECTILE); } catch { }

            if (p.TryGetComponent<Rigidbody>(out Rigidbody rb))
            {
                rb.constraints = RigidbodyConstraints.FreezeRotation;
                try { rb.SetGravityMode(false); } catch { rb.useGravity = false; }
                rb.velocity = dir * speed;
            }

            if (p.connectedBeams != null)
            {
                for (int i = 0; i < p.connectedBeams.Count; i++)
                {
                    FlipBeam(p.connectedBeams[i]);
                }
            }
            ContinuousBeam[] childBeams = p.GetComponentsInChildren<ContinuousBeam>(true);
            for (int i = 0; i < childBeams.Length; i++)
            {
                FlipBeam(childBeams[i]);
            }
            ProjectileSpread spread = p.GetComponentInParent<ProjectileSpread>();
            if (spread != null)
            {
                try { spread.ParriedProjectile(); } catch { }
            }
        }

        private static void FlipBeam(ContinuousBeam beam)
        {
            if (beam == null) return;
            if (beam.enemy) beam.parryMultiplier = 2.5f;
            beam.enemy = false;
            beam.canHitEnemy = true;
            beam.canHitPlayer = false;
        }

        private void OnExplosionEventReceived(byte fromPeer, NetReader r)
        {
            Vector3 pos = r.ReadVector3();
            float maxSize = r.ReadFloat();
            int dmg = r.ReadInt();
            bool enemy = r.ReadBool();
            bool harmless = r.ReadBool();
            bool ignite = r.ReadBool();

            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.ExplosionEvent, DeliveryChannel.ReliableUnordered, w =>
                {
                    w.WriteVector3(pos);
                    w.WriteFloat(maxSize);
                    w.WriteInt(dmg);
                    w.WriteBool(enemy);
                    w.WriteBool(harmless);
                    w.WriteBool(ignite);
                }, fromPeer);
            }

            if (DefaultReferenceManager.Instance == null) return;
            GameObject prefab = maxSize > 16f ? DefaultReferenceManager.Instance.superExplosion : DefaultReferenceManager.Instance.explosion;
            if (prefab == null) return;

            // Deduplicate and budget incoming remote visual explosions so chain-nuke storms never stack 20 dynamic lights & debris bursts in 1 frame
            float now = Time.realtimeSinceStartup;
            for (int i = _recentRemoteExplosions.Count - 1; i >= 0; i--)
            {
                if (now - _recentRemoteExplosions[i].Time > 0.15f)
                {
                    _recentRemoteExplosions.RemoveAt(i);
                }
                else if ((_recentRemoteExplosions[i].Pos - pos).sqrMagnitude <= 6.25f)
                {
                    return;
                }
            }
            if (_recentRemoteExplosions.Count >= 5) return;
            _recentRemoteExplosions.Add((now, pos));
            bool skipDynamicLight = _recentRemoteExplosions.Count > 2;

            using (SyncScope.EnterRemote())
            {
                GameObject go = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity);
                go.AddComponent<RemoteSyncedExplosion>();
                Explosion[] allEx = go.GetComponentsInChildren<Explosion>(true);
                for (int i = 0; i < allEx.Length; i++)
                {
                    Explosion ex = allEx[i];
                    if (ex == null) continue;
                    if (ex.GetComponent<RemoteSyncedExplosion>() == null)
                        ex.gameObject.AddComponent<RemoteSyncedExplosion>();
                    if (i == 0)
                    {
                        ex.maxSize = maxSize;
                        ex.enemy = enemy;
                        ex.ignite = ignite;
                    }
                    ex.damage = 0;
                    ex.enemyDamageMultiplier = 0f;
                    ex.sourceWeapon = null;
                    ex.harmless = true; // Visual-only sync to avoid double-damaging local player/enemies
                    // Never spawn 24-30 extra Rigidbody explosionChunk debris objects for remote visual-only explosions!
                    ex.explosionChunk = null;
                    if (skipDynamicLight) ex.lowQuality = true;
                }
                Light[] lights = go.GetComponentsInChildren<Light>(true);
                for (int i = 0; i < lights.Length; i++)
                {
                    if (lights[i] != null) lights[i].shadows = LightShadows.None;
                }
            }
        }

        private void OnZapEventReceived(byte fromPeer, NetReader r)
        {
            Vector3 pos = r.ReadVector3();
            float dmg = r.ReadFloat();
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.ZapEvent, DeliveryChannel.ReliableUnordered, w =>
                {
                    w.WriteVector3(pos);
                    w.WriteFloat(dmg);
                }, fromPeer);
            }
            using (SyncScope.EnterRemote())
            {
                if (_session.IsHost)
                {
                    // Pass a non-null list because EnemyIdentifier.Zap dereferences alreadyHitObjects without a null check.
                    EnemyIdentifier.Zap(pos, dmg, new List<GameObject>());
                }
                else
                {
                    SpawnZapVisualOnly(pos);
                }
            }
        }

        private static void SpawnZapVisualOnly(Vector3 pos)
        {
            DefaultReferenceManager drm = DefaultReferenceManager.Instance;
            EnemyTracker et = MonoSingleton<EnemyTracker>.Instance;
            if (drm == null || drm.electricLine == null || et == null) return;
            List<EnemyIdentifier> enemies = et.GetCurrentEnemies();
            if (enemies == null) return;
            LayerMask envMask = LayerMaskDefaults.Get(LMD.Environment);
            for (int i = 0; i < enemies.Count; i++)
            {
                EnemyIdentifier e = enemies[i];
                if (e == null || e.dead) continue;
                Vector3 target = e.overrideCenter != null ? e.overrideCenter.position : e.transform.position;
                float dist = Vector3.Distance(pos, target);
                bool inRange = !e.flying && (dist < 30f || (pos.y > target.y && pos.y - target.y < 60f && Vector3.Distance(pos, new Vector3(target.x, pos.y, target.z)) < 30f));
                if (!inRange) continue;
                if (Physics.Raycast(pos, target - pos, dist, envMask)) continue;
                LineRenderer lr = UnityEngine.Object.Instantiate(drm.electricLine, Vector3.Lerp(pos, target, 0.5f), Quaternion.identity);
                lr.SetPosition(0, pos);
                lr.SetPosition(1, target);
                if (drm.zapImpactParticle != null)
                {
                    UnityEngine.Object.Instantiate(drm.zapImpactParticle, target, Quaternion.identity);
                }
            }
        }
    }

    [HarmonyPatch(typeof(Explosion), "Start")]
    internal static class Patch_Explosion_Start
    {
        private static void Postfix(Explosion __instance)
        {
            if (!SessionManager.IsConnectedFast || __instance == null) return;
            if (__instance.GetComponentInParent<RemoteSyncedExplosion>() != null)
            {
                // Explosion.Start() unconditionally re-enables SphereCollider; disable it on visual-only remote explosions
                // so PhysX doesn't fire 30x redundant OnTriggerEnter callbacks per explosion (FixedUpdate still reads scol.radius safely).
                if (__instance.TryGetComponent<SphereCollider>(out SphereCollider scol))
                    scol.enabled = false;
                return;
            }
            if (__instance.enemy || SyncScope.IsApplyingRemote || MpRuntime.Instance == null) return;
            MpRuntime.Instance.Projectiles.BroadcastExplosion(__instance.transform.position, __instance.maxSize, __instance.damage, __instance.enemy, __instance.harmless, __instance.ignite);
        }
    }

    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.Zap))]
    internal static class Patch_EnemyIdentifier_Zap
    {
        private static void Postfix(Vector3 position, float damage)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.Projectiles.BroadcastZap(position, damage);
        }
    }

    [HarmonyPatch(typeof(Punch), nameof(Punch.Parry))]
    internal static class Patch_Punch_Parry
    {
        private static void Postfix(EnemyIdentifier eid)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsClient) return;
            if (eid == null || eid.dead) return;
            // Forward Client melee parry stagger/damage to Host while Client gets instant local ParryFlash + heal + stamina.
            Vector3 camFwd = Camera.main != null ? Camera.main.transform.forward : Vector3.forward;
            MpRuntime.Instance.Enemies.RequestDamageFromClient(
                eid, eid.gameObject, camFwd * 5000f, eid.transform.position,
                5f, 1f, "parry", true, false, false, false, false);
        }
    }

    [HarmonyPatch(typeof(Punch), "ParryProjectile")]
    internal static class Patch_Punch_ParryProjectile
    {
        private static void Postfix(Projectile proj)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || proj == null)
                return;

            Rigidbody rb = proj.GetComponent<Rigidbody>();
            Vector3 pos = proj.transform.position;
            Vector3 dir = proj.transform.forward;
            float speed = Mathf.Max(proj.speed, rb != null ? rb.velocity.magnitude : 0f, 100f);
            float damage = Mathf.Max(proj.damage, 5f);
            bool playerBullet = proj.playerBullet;
            bool explosive = proj.explosive;
            bool bigExplosion = proj.bigExplosion;

            MpRuntime.Instance.Projectiles.BroadcastProjectileParry(pos, dir, speed, damage, playerBullet, explosive, bigExplosion);

            // For enemy projectiles parried by Client, keep visual projectile while Host deals 1x authoritative damage.
            // For Client's own Shotgun Projectile Boost (playerBullet == true), keep local explosion/damage active so
            // Explosion -> DeliverDamage -> RequestDamageFromClient delivers 1x damage on Host with full Client style & kill credit!
            if (MpRuntime.Instance.Session.IsClient && !playerBullet)
            {
                proj.damage = 0f;
                proj.explosionEffect = null;
            }
        }
    }
}
