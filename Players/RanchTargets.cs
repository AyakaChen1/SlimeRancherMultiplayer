using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        // Keep the singleton local. Only targeting code sees a remote player.
        private static void InstallTargets(Harmony h)
        {
            var select = new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "SelectPlayer"));
            foreach (var type in new[] { typeof(GlareAtPlayer), typeof(FeralSlimeButtstomp) })
            {
                h.Patch(AccessTools.Method(type, "Relevancy"), transpiler: select);
                h.Patch(AccessTools.Method(type, type == typeof(GlareAtPlayer) ? "Action" : "LaunchAction"), transpiler: select);
            }
            foreach (var type in new[] { typeof(GoldSlimeProducePlorts), typeof(LuckySlimeProduceCoins) })
                h.Patch(AccessTools.Method(type, "ProcessCollisionEnter"), transpiler: select);
            h.Patch(AccessTools.Method(typeof(AttackPlayer), "RegistryUpdate"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "HolderPresent")), transpiler: select);
            h.Patch(AccessTools.Method(typeof(FindConsumable), "FindNearestConsumable", new[] { typeof(float).MakeByRefType() }),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "SearchPlayers")));
            Hook(h, typeof(SlimeSubbehaviour), "GetGotoPos", "RemoteAim");
            Hook(h, typeof(AttackPlayer), "ExtractOtherId", "RemoteIdentity", true);
            Hook(h, typeof(AttackPlayer), "MaybeSpinAndChomp", "SafeBite", true);
            Hook(h, typeof(AttackPlayer), "MaybeChomp", "FreeBite", true);
            Hook(h, typeof(AttackPlayer), "FinishChomp", "LocalOverlay", true);
            Hook(h, typeof(AttackPlayer), "DoDamage", "RouteBite", true);
            Hook(h, typeof(PhysicsUtil), "Explode", "RouteExplosion");
        }

        private static IEnumerable<CodeInstruction> SelectPlayer(IEnumerable<CodeInstruction> code)
        {
            var read = AccessTools.PropertyGetter(typeof(SceneContext), "Player");
            foreach (var op in code)
            {
                if (op.Calls(read))
                {
                    var load = new CodeInstruction(OpCodes.Ldarg_0);
                    load.labels.AddRange(op.labels);
                    op.labels.Clear();
                    yield return load;
                    op.opcode = OpCodes.Call;
                    op.operand = AccessTools.Method(typeof(RanchSession), "PlayerFor");
                }
                yield return op;
            }
        }

        private static bool HolderPresent(AttackPlayer __instance)
        {
            if (!__instance.shouldAttackPlayer) return true;
            var grip = __instance.GetComponent<GuestLargoGrip>();
            return grip == null || grip.Holder == null || GuestSpawns.Present(grip.Holder, Time.realtimeSinceStartup);
        }

        private static GameObject PlayerFor(SceneContext scene, Component actor)
        {
            var local = scene.Player;
            if (actor is AttackPlayer)
            {
                var grip = actor.GetComponent<GuestLargoGrip>();
                if (grip == null || grip.Holder == null) return local;
                return grip.Holder.Hitbox == null ? null : grip.Holder.Hitbox.gameObject;
            }
            var point = actor.transform.position;
            var remote = GuestSpawns.Closest(point, 0, (local.transform.position + Vector3.up - point).sqrMagnitude);
            return remote != null ? remote : local;
        }

        private static void SearchPlayers(FindConsumable __instance, ref GameObject __result, ref float __0,
            Dictionary<Identifiable.Id, DriveCalculator> ___searchIds)
        {
            if (!GuestSpawns.HasGuests || !(__instance is GotoPlayer) || ___searchIds == null) return;
            DriveCalculator search;
            if (!___searchIds.TryGetValue(Identifiable.Id.PLAYER, out search)) return;
            float drive = search.Drive(__instance.GetComponent<SlimeEmotions>(), Identifiable.Id.PLAYER);
            if (drive <= 0) return;
            var point = __instance.transform.position;
            float limit = __instance.maxSearchRad * __instance.maxSearchRad * drive;
            if (__result != null) limit = Mathf.Min(limit, (SlimeSubbehaviour.GetGotoPos(__result) - point).sqrMagnitude);
            var remote = GuestSpawns.Closest(point, __instance.minDist * __instance.minDist, limit);
            if (remote == null) return;
            __result = remote;
            __0 = Mathf.Clamp01(drive);
        }

        private static bool Remote(GameObject obj) { return obj != null && obj.GetComponent<RemoteBody>() != null; }
        private static void RemoteAim(GameObject __0, ref Vector3 __result)
        {
            if (GuestSpawns.HasGuests && Remote(__0)) __result += Vector3.up;
        }
        private static bool RemoteIdentity(GameObject __0, ref Identifiable.Id __result)
        {
            if (!Remote(__0)) return true;
            __result = Identifiable.Id.PLAYER;
            return false;
        }
        // When held, RegistryUpdate is the sole source of bites. A second
        // player brushing past the nozzle must not steal the attack.
        private static bool FreeBite(AttackPlayer __instance, GameObject __0)
        {
            if (!GuestSpawns.HasGuests) return true;
            var vac = __instance.GetComponent<Vacuumable>();
            if (vac == null || !vac.isHeld()) return true;
            return !Remote(__0) && __instance.GetComponent<GuestLargoGrip>() == null;
        }
        private static bool SafeBite(AttackPlayer __instance, GameObject __0, ref bool __result)
        {
            if (!FreeBite(__instance, __0)) return false;
            if (!Remote(__0)) return true;
            // A quick bite creates a physics joint. Never attach the network avatar.
            __result = __instance.MaybeChomp(__0);
            return false;
        }
        private static void LocalOverlay(GameObject __0, ref bool __2)
        {
            if (__0 == null || Remote(__0)) __2 = false;
        }

        private static bool RouteBite(AttackPlayer __instance, GameObject __0, ref bool __result)
        {
            if (!Remote(__0)) return true;
            __result = false;
            if (Hosting)
                foreach (var pair in active.avatars)
                    if (GuestSpawns.Present(pair.Value, Time.realtimeSinceStartup) && pair.Value.Hitbox.gameObject == __0)
                        active.Emit(CoopAction.Bite, __instance.transform.position, __instance.damagePerAttack,
                            Identifiable.GetActorId(__instance.gameObject), pair.Key);
            return false;
        }

        private static void RouteExplosion(GameObject __0, float __1, float __2, float __3, float __4)
        {
            if (!Hosting || __0 == null || __1 <= 0) return;
            foreach (var pair in active.avatars)
            {
                var guest = pair.Value;
                if (!GuestSpawns.Present(guest, Time.realtimeSinceStartup)) continue;
                var delta = guest.Hitbox.transform.position + Vector3.up - __0.transform.position;
                if (delta.sqrMagnitude > __1 * __1) continue;
                float t = 1f - delta.magnitude / __1;
                var push = Vector3.ClampMagnitude(delta.normalized * (__2 * t * .001f), 5f);
                active.Emit(CoopAction.Burst, push, Mathf.RoundToInt(Mathf.Lerp(__3, __4, t)), 0, pair.Key);
            }
        }

        private static void ApplyHit(SceneContext scene, CoopFrame f, Vector3 vector, GameObject actor)
        {
            bool burst = f.Action == CoopAction.Burst;
            if (burst)
            {
                var controller = scene.Player.GetComponent<vp_FPController>();
                if (controller != null) controller.AddForce(vector);
            }
            else if (GuestLocked && guestSession.entities.ActiveHeldLarge == f.Actor && Overlay.Instance != null)
                Overlay.Instance.PlayChomp();
            var damage = scene.Player.GetComponent<PlayerDamageable>();
            if (f.Value > 0 && damage != null && damage.Damage(f.Value, actor))
                DeathHandler.Kill(scene.Player, burst ? DeathHandler.Source.SLIME_EXPLODE :
                    DeathHandler.Source.SLIME_ATTACK_PLAYER, actor, "SRMP.CoopHit");
        }
    }
}
