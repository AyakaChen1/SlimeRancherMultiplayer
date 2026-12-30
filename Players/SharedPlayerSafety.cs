using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        // Tracks remote guest exposure to vanilla hazard components that only target the host's PlayerDamageable/PlayerRadAbsorber.
        private readonly Dictionary<int, HashSet<ulong>> safetyRadContacts = new Dictionary<int, HashSet<ulong>>();
        private readonly Dictionary<int, HashSet<ulong>> safetyTriggerContacts = new Dictionary<int, HashSet<ulong>>();
        private readonly Dictionary<ulong, float> safetyRadAccum = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, float> safetyRadPulseAccum = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, float> safetyRadNextPulse = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, float> safetyRadNextHit = new Dictionary<ulong, float>();
        private readonly Dictionary<long, float> safetyHazardCooldown = new Dictionary<long, float>();
        private readonly List<ulong> safetyPrunePeers = new List<ulong>();

        private const float SafetyRadThreshold = 25f;
        private const float SafetyRadCooldown = 0.5f;
        private const float SafetyRadPulseInterval = 0.10f;
        private const float SafetyHazardDefaultCooldown = 0.4f;
        private const int SafetyMaxSingleDamage = 500;

        internal static void InstallPlayerSafety(Harmony h)
        {
            if (h == null) return;

            // 1. Radiation fields (RadSlime / RadSource).
            h.Patch(AccessTools.Method(typeof(RadSource), "OnTriggerEnter", new[] { typeof(Collider) }),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "SafetyRadEnter")));
            h.Patch(AccessTools.Method(typeof(RadSource), "OnTriggerExit", new[] { typeof(Collider) }),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "SafetyRadExit")));
            h.Patch(AccessTools.Method(typeof(RadSource), "OnDisable"),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "SafetyRadDisable")));
            h.Patch(AccessTools.Method(typeof(RadSource), "FixedUpdate"),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "SafetyRadTick")));

            // 2. Contact / spike hazards (Fire/Mosaic/Tarr/Rock touch & Crystal spikes).
            h.Patch(AccessTools.Method(typeof(DamagePlayerOnTouch), "TryToDamage", new[] { typeof(GameObject) }),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "SafetyTouchDamage")));
            h.Patch(AccessTools.Method(typeof(CrystalSpikesLifecycle), "OnTriggerEnter", new[] { typeof(Collider) }),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "SafetyCrystalSpike")));

            // 3. Continuous trigger hazards (fire columns / lava / trigger damage).
            h.Patch(AccessTools.Method(typeof(DamagePlayerOnTouch_Trigger), "OnTriggerEnter", new[] { typeof(Collider) }),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "SafetyTriggerEnter")));
            h.Patch(AccessTools.Method(typeof(DamagePlayerOnTouch_Trigger), "OnTriggerExit", new[] { typeof(Collider) }),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "SafetyTriggerExit")));
            h.Patch(AccessTools.Method(typeof(DamagePlayerOnTouch_Trigger), "RegistryUpdate"),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "SafetyTriggerTick")));

            // 4. Water tank MAGIC_WATER_LIQUID replacement & full-tank guard on guest Apply.
            h.Patch(AccessTools.Method(typeof(GuestBag), "Apply", new[] { typeof(Ammo), typeof(WorldFrame) }),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "SafetyBeforeGuestBagApply")));
        }

        private void ResetPlayerSafety()
        {
            safetyRadContacts.Clear();
            safetyTriggerContacts.Clear();
            safetyRadAccum.Clear();
            safetyRadPulseAccum.Clear();
            safetyRadNextPulse.Clear();
            safetyRadNextHit.Clear();
            safetyHazardCooldown.Clear();
            safetyPrunePeers.Clear();
        }

        private void ResetPlayerSafetyPeer(ulong peer)
        {
            safetyRadAccum.Remove(peer);
            safetyRadPulseAccum.Remove(peer);
            safetyRadNextPulse.Remove(peer);
            safetyRadNextHit.Remove(peer);
            foreach (KeyValuePair<int, HashSet<ulong>> pair in safetyRadContacts)
                pair.Value.Remove(peer);
            foreach (KeyValuePair<int, HashSet<ulong>> pair in safetyTriggerContacts)
                pair.Value.Remove(peer);
        }

        private static long SafetyHazardKey(int sourceInstanceId, ulong peer)
        {
            unchecked
            {
                return (((long)sourceInstanceId) << 32) ^ (long)(peer & 0xFFFFFFFFUL) ^ (long)(peer >> 32);
            }
        }

        private static ulong FindPresentPeerByHitbox(GameObject obj, float now)
        {
            if (active == null || obj == null || !Remote(obj)) return 0;
            foreach (KeyValuePair<ulong, RemoteAvatar> pair in active.avatars)
            {
                if (GuestSpawns.Present(pair.Value, now) && pair.Value.Hitbox != null && pair.Value.Hitbox.gameObject == obj)
                    return pair.Key;
            }
            return 0;
        }

        private static bool AddContact(Dictionary<int, HashSet<ulong>> table, int sourceId, ulong peer)
        {
            HashSet<ulong> set;
            if (!table.TryGetValue(sourceId, out set))
            {
                set = new HashSet<ulong>();
                table.Add(sourceId, set);
            }
            return set.Add(peer);
        }

        private static void RemoveContact(Dictionary<int, HashSet<ulong>> table, int sourceId, ulong peer)
        {
            HashSet<ulong> set;
            if (table.TryGetValue(sourceId, out set))
            {
                set.Remove(peer);
                if (set.Count == 0) table.Remove(sourceId);
            }
        }

        private static bool SafetyRadEnter(RadSource __instance, Collider __0)
        {
            if (__0 == null || !Remote(__0.gameObject)) return true;
            if (Hosting && __instance != null)
            {
                ulong peer = FindPresentPeerByHitbox(__0.gameObject, Time.realtimeSinceStartup);
                if (peer != 0) AddContact(active.safetyRadContacts, __instance.GetInstanceID(), peer);
            }
            return false;
        }

        private static bool SafetyRadExit(RadSource __instance, Collider __0)
        {
            if (__0 == null || !Remote(__0.gameObject)) return true;
            if (active != null && __instance != null)
            {
                ulong peer = FindPresentPeerByHitbox(__0.gameObject, Time.realtimeSinceStartup);
                if (peer != 0) RemoveContact(active.safetyRadContacts, __instance.GetInstanceID(), peer);
            }
            return false;
        }

        private static void SafetyRadDisable(RadSource __instance)
        {
            if (active != null && __instance != null)
                active.safetyRadContacts.Remove(__instance.GetInstanceID());
        }

        private static void SafetyRadTick(RadSource __instance)
        {
            if (!Hosting || __instance == null || !__instance.enabled) return;
            int sourceId = __instance.GetInstanceID();
            HashSet<ulong> peers;
            if (!active.safetyRadContacts.TryGetValue(sourceId, out peers) || peers.Count == 0) return;

            float now = Time.realtimeSinceStartup;
            float maxDist = 12f;
            SphereCollider sphere = __instance.GetComponent<SphereCollider>();
            if (sphere != null)
                maxDist = Mathf.Max(2f, sphere.radius * Mathf.Max(Mathf.Abs(__instance.transform.lossyScale.x),
                    Mathf.Max(Mathf.Abs(__instance.transform.lossyScale.y), Mathf.Abs(__instance.transform.lossyScale.z))) + 1.5f);
            float maxDistSqr = maxDist * maxDist;
            long actorId = SafeActorId(__instance.gameObject);

            active.safetyPrunePeers.Clear();
            foreach (ulong peer in peers)
            {
                RemoteAvatar avatar;
                if (!active.avatars.TryGetValue(peer, out avatar) || !GuestSpawns.Present(avatar, now) ||
                    (avatar.Position - __instance.transform.position).sqrMagnitude > maxDistSqr)
                {
                    active.safetyPrunePeers.Add(peer);
                    continue;
                }
                ApplyRadExposureForGuest(active, peer, __instance.radPerSecond, Time.fixedDeltaTime, __instance.transform.position, actorId, now);
            }
            for (int i = 0; i < active.safetyPrunePeers.Count; i++)
                peers.Remove(active.safetyPrunePeers[i]);
            if (peers.Count == 0) active.safetyRadContacts.Remove(sourceId);
        }

        internal static bool ApplyRadExposureForGuest(RanchSession host, ulong peer, float radPerSecond, float dt, Vector3 sourcePos, long actorId, float now)
        {
            if (host == null || peer == 0 || radPerSecond <= 0f || dt <= 0f) return false;
            float delta = radPerSecond * dt;

            // F39: Emit lightweight continuous Effect.Rad pulses so guest RadMeter and green Overlay respond immediately
            // and stay active while exposed, decoupled from the damage threshold/cooldown below.
            float pulseAcc;
            host.safetyRadPulseAccum.TryGetValue(peer, out pulseAcc);
            pulseAcc += delta;
            float nextPulse;
            host.safetyRadNextPulse.TryGetValue(peer, out nextPulse);
            if (now >= nextPulse && pulseAcc >= 1f)
            {
                int radPulse = Mathf.Clamp(Mathf.FloorToInt(pulseAcc), 1, 200);
                host.safetyRadPulseAccum[peer] = Mathf.Max(0f, pulseAcc - radPulse);
                host.safetyRadNextPulse[peer] = now + SafetyRadPulseInterval;
                host.Emit(CoopAction.Effect, sourcePos, (int)Effect.Rad | (radPulse << 8), actorId, peer);
            }
            else
            {
                host.safetyRadPulseAccum[peer] = Mathf.Min(pulseAcc, 200f);
            }

            float acc;
            host.safetyRadAccum.TryGetValue(peer, out acc);
            acc += delta;

            float nextHit;
            host.safetyRadNextHit.TryGetValue(peer, out nextHit);
            if (acc >= SafetyRadThreshold && now >= nextHit)
            {
                int dmg = Mathf.Clamp(Mathf.RoundToInt(acc * 0.2f), 5, 25);
                host.safetyRadAccum[peer] = Mathf.Max(0f, acc - SafetyRadThreshold);
                host.safetyRadNextHit[peer] = now + SafetyRadCooldown;
                host.Emit(CoopAction.Bite, sourcePos, dmg, actorId, peer);
                return true;
            }
            host.safetyRadAccum[peer] = Mathf.Min(acc, 200f);
            return false;
        }

        private static bool SafetyTouchDamage(DamagePlayerOnTouch __instance, GameObject __0, bool ___blocked)
        {
            if (__0 == null || !Remote(__0)) return true;
            if (!Hosting || __instance == null || ___blocked || __instance.damagePerTouch <= 0) return false;

            float now = Time.realtimeSinceStartup;
            ulong peer = FindPresentPeerByHitbox(__0, now);
            if (peer == 0) return false;

            float cooldown = Mathf.Max(0.25f, __instance.repeatTime);
            TryEmitHazardDamage(active, __instance.GetInstanceID(), peer, __instance.damagePerTouch,
                cooldown, __instance.transform.position, SafeActorId(__instance.gameObject), now);
            return false;
        }

        private static bool SafetyCrystalSpike(CrystalSpikesLifecycle __instance, Collider __0)
        {
            if (__0 == null || !Remote(__0.gameObject)) return true;
            if (!Hosting || __instance == null || __instance.damagePerHit <= 0) return false;

            float now = Time.realtimeSinceStartup;
            ulong peer = FindPresentPeerByHitbox(__0.gameObject, now);
            if (peer == 0) return false;

            TryEmitHazardDamage(active, __instance.GetInstanceID(), peer, __instance.damagePerHit,
                SafetyHazardDefaultCooldown, __instance.transform.position, 0, now);
            return false;
        }

        private static bool SafetyTriggerEnter(DamagePlayerOnTouch_Trigger __instance, Collider __0)
        {
            if (__0 == null || !Remote(__0.gameObject)) return true;
            if (Hosting && __instance != null)
            {
                ulong peer = FindPresentPeerByHitbox(__0.gameObject, Time.realtimeSinceStartup);
                if (peer != 0) AddContact(active.safetyTriggerContacts, __instance.GetInstanceID(), peer);
            }
            return false;
        }

        private static bool SafetyTriggerExit(DamagePlayerOnTouch_Trigger __instance, Collider __0)
        {
            if (__0 == null || !Remote(__0.gameObject)) return true;
            if (active != null && __instance != null)
            {
                ulong peer = FindPresentPeerByHitbox(__0.gameObject, Time.realtimeSinceStartup);
                if (peer != 0) RemoveContact(active.safetyTriggerContacts, __instance.GetInstanceID(), peer);
            }
            return false;
        }

        private static void SafetyTriggerTick(DamagePlayerOnTouch_Trigger __instance)
        {
            if (!Hosting || __instance == null || !__instance.enabled || __instance.damagePerTick <= 0) return;
            int sourceId = __instance.GetInstanceID();
            HashSet<ulong> peers;
            if (!active.safetyTriggerContacts.TryGetValue(sourceId, out peers) || peers.Count == 0) return;

            float now = Time.realtimeSinceStartup;
            float cooldown = Mathf.Max(0.25f, __instance.cooldownPerTick);
            long actorId = SafeActorId(__instance.gameObject);

            active.safetyPrunePeers.Clear();
            foreach (ulong peer in peers)
            {
                RemoteAvatar avatar;
                if (!active.avatars.TryGetValue(peer, out avatar) || !GuestSpawns.Present(avatar, now))
                {
                    active.safetyPrunePeers.Add(peer);
                    continue;
                }
                TryEmitHazardDamage(active, sourceId, peer, __instance.damagePerTick, cooldown, __instance.transform.position, actorId, now);
            }
            for (int i = 0; i < active.safetyPrunePeers.Count; i++)
                peers.Remove(active.safetyPrunePeers[i]);
            if (peers.Count == 0) active.safetyTriggerContacts.Remove(sourceId);
        }

        private static long SafeActorId(GameObject go)
        {
            if (go == null) return 0L;
            return go.GetComponent<Identifiable>() != null ? Identifiable.GetActorId(go) : 0L;
        }

        internal static bool TryEmitHazardDamage(RanchSession host, int sourceId, ulong peer, int rawDamage,
            float cooldown, Vector3 sourcePos, long actorId, float now)
        {
            if (host == null || peer == 0 || rawDamage <= 0) return false;
            long key = SafetyHazardKey(sourceId, peer);
            float nextAllowed;
            if (host.safetyHazardCooldown.TryGetValue(key, out nextAllowed) && now < nextAllowed) return false;
            host.safetyHazardCooldown[key] = now + Mathf.Max(0.1f, cooldown);
            int clamped = Mathf.Clamp(rawDamage, 1, SafetyMaxSingleDamage);
            host.Emit(CoopAction.Bite, sourcePos, clamped, actorId, peer);
            return true;
        }

        // Guard against out-of-order MAGIC_WATER_LIQUID arriving before WATER_LIQUID=0,
        // and reject liquid counts exceeding maxAmmo before looping in MaybeAddToSlot.
        private static bool SafetyBeforeGuestBagApply(Ammo __0, WorldFrame __1, ref bool __result)
        {
            if (__0 == null) return true;
            Identifiable.Id id = (Identifiable.Id)__1.Species;
            if (!Identifiable.IsLiquid(id)) return true;

            __result = ApplyLiquidFrameSafe(__0, __1);
            return false;
        }

        internal static bool ApplyLiquidFrameSafe(Ammo ammo, WorldFrame frame)
        {
            if (ammo == null) return false;
            Identifiable.Id id = (Identifiable.Id)frame.Species;
            if (!Identifiable.IsLiquid(id)) return false;

            SceneContext scene = SceneContext.Instance;
            int maxCap = (scene == null || scene.GameModel == null)
                ? 20
                : Mathf.Clamp(scene.GameModel.GetPlayerModel().maxAmmo, 20, 100);
            if (frame.Count > maxCap) return false;

            // Vanilla magic water replaces normal water in the dedicated liquid tank.
            if (id == Identifiable.Id.MAGIC_WATER_LIQUID && frame.Count > 0)
            {
                int normalWater = ammo.GetCount(Identifiable.Id.WATER_LIQUID);
                if (normalWater > 0) ammo.Decrement(Identifiable.Id.WATER_LIQUID, normalWater);
            }
            // Reject normal water silently overwriting non-empty magic water.
            if (id == Identifiable.Id.WATER_LIQUID && frame.Count > 0 && ammo.GetCount(Identifiable.Id.MAGIC_WATER_LIQUID) > 0)
                return false;

            int old = ammo.GetCount(id);
            if (old > frame.Count)
            {
                ammo.Decrement(id, old - frame.Count);
            }
            else if (old < frame.Count)
            {
                int need = frame.Count - old;
                int slotIdx = -1;
                int usable = ammo.GetUsableSlotCount();
                // Prefer existing matching liquid slot, otherwise first empty slot accepting this liquid.
                for (int i = 0; i < usable; i++)
                {
                    if (ammo.GetSlotName(i) == id) { slotIdx = i; break; }
                }
                if (slotIdx < 0)
                {
                    for (int i = 0; i < usable; i++)
                    {
                        if (ammo.GetSlotCount(i) == 0 && ammo.CouldAddToSlot(id, i, false))
                        {
                            slotIdx = i;
                            break;
                        }
                    }
                }
                if (slotIdx < 0) return false;
                if (!ammo.MaybeAddToSpecificSlot(id, null, slotIdx, need, false)) return false;
            }
            return ammo.GetCount(id) == frame.Count;
        }
    }
}
