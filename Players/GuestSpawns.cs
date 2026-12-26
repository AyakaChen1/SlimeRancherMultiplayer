using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed class GuestSpawns
    {
        // Rebuilt by the host from the same peers that keep regions awake.
        private static readonly List<RemoteAvatar> guests = new List<RemoteAvatar>(7);
        private static Collider[] hits = new Collider[32];
        private readonly RemoteAvatar avatar;
        private HashSet<SpawnerTrigger> inside = new HashSet<SpawnerTrigger>();
        private HashSet<SpawnerTrigger> found = new HashSet<SpawnerTrigger>();

        internal GuestSpawns(RemoteAvatar avatar) { this.avatar = avatar; }

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(CellDirector), "GetDespawnWeight", new[] { typeof(GameObject) }),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(GuestSpawns), "NearestPlayer")));
        }

        internal static bool HasGuests { get { return guests.Count != 0; } }
        internal static void ClearGuests() { guests.Clear(); }
        internal void Leave() { inside.Clear(); found.Clear(); }

        internal void Sample(SceneContext scene)
        {
            // A late pose alone should not count as leaving and entering again.
            if (!Present(avatar, Time.realtimeSinceStartup)) return;
            guests.Add(avatar);
            // Default-layer triggers can ignore the remote body. Query just its
            // upright, unit-scale capsule, without changing any collision layers.
            var body = avatar.Hitbox;
            var center = body.transform.TransformPoint(body.center);
            var half = Vector3.up * Mathf.Max(0f, body.height * .5f - body.radius);
            int count;
            while ((count = Physics.OverlapCapsuleNonAlloc(center - half, center + half, body.radius,
                hits, Physics.AllLayers, QueryTriggerInteraction.Collide)) == hits.Length)
                hits = new Collider[hits.Length * 2];

            found.Clear();
            for (int i = 0; i < count; i++)
            {
                var collider = hits[i];
                hits[i] = null;
                if (collider == null) continue;
                if (!collider.isTrigger)
                {
                    var attack = collider.GetComponent<AttackPlayer>();
                    if (attack != null && attack.isActiveAndEnabled && attack.shouldAttackPlayer)
                        attack.MaybeChomp(body.gameObject);
                    continue;
                }
                var gold = collider.GetComponent<GoldSlimeFlee>();
                if (gold != null && gold.isActiveAndEnabled && !gold.IsFleeing()) gold.StartFleeing(body.gameObject);
                var lucky = collider.GetComponent<LuckySlimeFlee>();
                if (lucky != null && lucky.isActiveAndEnabled && lucky.Relevancy(false) == 0)
                    Flee.Invoke(lucky, new object[] { body.gameObject, false });
                var trigger = collider.GetComponent<SpawnerTrigger>();
                if (trigger != null && trigger.isActiveAndEnabled &&
                    (trigger.spawner is DirectedSlimeSpawner || trigger.spawner is DirectedAnimalSpawner))
                    found.Add(trigger);
            }
            foreach (var trigger in found)
            {
                if (inside.Contains(trigger) || trigger == null || trigger.spawner == null) continue;
                // Only this vanilla handler receives the local collider as proof
                // of player identity. It owns the probability, count and cooldown.
                var controller = scene.Player.GetComponent<CharacterController>();
                if (controller == null) continue;
                // Isolate individual trigger failures from the host's snapshot loop.
                try { trigger.OnTriggerEnter(controller); }
                catch (System.Exception error) { Debug.LogException(error, trigger); }
            }
            var previous = inside;
            inside = found;
            found = previous;
        }

        private static readonly System.Reflection.MethodInfo Flee = AccessTools.Method(typeof(LuckySlimeFlee), "Flee");

        internal static GameObject Closest(Vector3 point, float minimum, float maximum)
        {
            GameObject target = null;
            float now = Time.realtimeSinceStartup;
            foreach (var guest in guests)
            {
                if (!Present(guest, now)) continue;
                float distance = (guest.Hitbox.transform.position + Vector3.up - point).sqrMagnitude;
                if (distance < minimum || distance >= maximum) continue;
                maximum = distance;
                target = guest.Hitbox.gameObject;
            }
            return target;
        }

        internal static bool Present(RemoteAvatar avatar, float now)
        {
            return now - avatar.LastReceived <= 1.5f && avatar.Here && avatar.Hitbox != null &&
                avatar.Hitbox.enabled && avatar.Hitbox.gameObject.activeInHierarchy;
        }

        private static void NearestPlayer(GameObject __0, GameObject ___player, ref float __result)
        {
            if (guests.Count == 0 || __result <= 0 || __0 == null || ___player == null) return;
            Vector3 point = __0.transform.position;
            float host = (point - ___player.transform.position).sqrMagnitude;
            float nearest = host;
            float now = Time.realtimeSinceStartup;
            foreach (var guest in guests)
                if (Present(guest, now)) nearest = Mathf.Min(nearest, (point - guest.Position).sqrMagnitude);
            // Preserve the game's multiplier for the actor's size.
            if (nearest < host) __result *= nearest / host;
        }
    }
}
