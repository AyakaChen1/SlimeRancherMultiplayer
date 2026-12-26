using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private enum Effect { Eat = 1, Favorite, Transform, Produce, Gold, Stomp, Delivery }

        private static void InstallEffects(Harmony h)
        {
            var relay = new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "RelayEffects"));
            foreach (var name in new[] { "EatAndTransform", "EatAndProduce", "Produce" })
                h.Patch(AccessTools.Method(typeof(SlimeEat), name), transpiler: relay);
            h.Patch(AccessTools.Method(typeof(GoldSlimeProducePlorts), "ProducePlort"), transpiler: relay);
            h.Patch(AccessTools.Method(typeof(FeralSlimeButtstomp), "StompingAction"), transpiler: relay);
            h.Patch(AccessTools.Method(typeof(ExchangeAcceptor), "OnTriggerEnter"), transpiler: relay);
        }

        // Tap only confirmed calls to the game's FX factory, so failed attempts,
        // quick simulation and duplicate collisions have the same outcome on both ends.
        private static IEnumerable<CodeInstruction> RelayEffects(IEnumerable<CodeInstruction> code)
        {
            var spawn = AccessTools.Method(typeof(SRBehaviour), "SpawnAndPlayFX",
                new[] { typeof(GameObject), typeof(Vector3), typeof(Quaternion) });
            foreach (var op in code)
            {
                if (op.Calls(spawn))
                {
                    var owner = new CodeInstruction(OpCodes.Ldarg_0);
                    owner.labels.AddRange(op.labels);
                    op.labels.Clear();
                    yield return owner;
                    op.operand = AccessTools.Method(typeof(RanchSession), "ForwardEffect");
                }
                yield return op;
            }
        }

        private static GameObject ForwardEffect(GameObject prefab, Vector3 point, Quaternion rotation, Component owner)
        {
            var effect = SRBehaviour.SpawnAndPlayFX(prefab, point, rotation);
            if (!Hosting || owner == null || prefab == null) return effect;
            var eat = owner as SlimeEat;
            Effect kind;
            if (eat != null)
                kind = prefab == eat.TransformFX ? Effect.Transform : prefab == eat.ProduceFX ? Effect.Produce :
                    prefab == eat.EatFavoriteFX ? Effect.Favorite : Effect.Eat;
            else if (owner is GoldSlimeProducePlorts) kind = Effect.Gold;
            else if (owner is FeralSlimeButtstomp) kind = Effect.Stomp;
            else kind = Effect.Delivery;
            var id = owner.GetComponent<Identifiable>();
            active.Emit(CoopAction.Effect, point, (int)kind | (id == null ? 0 : ((int)id.id << 8)),
                id == null ? 0 : id.GetActorId());
            return effect;
        }

        private void PlayEffect(CoopFrame f, Vector3 point)
        {
            var kind = (Effect)(f.Value & 255);
            if (kind == Effect.Delivery)
            {
                ExchangeAcceptor terminal = null;
                float best = 25f;
                foreach (var item in UnityEngine.Object.FindObjectsOfType<ExchangeAcceptor>())
                {
                    float d = (point - item.transform.position).sqrMagnitude;
                    if (d < best) { terminal = item; best = d; }
                }
                if (terminal == null || terminal.storeFX == null) return;
                SRBehaviour.SpawnAndPlayFX(terminal.storeFX, point, Quaternion.identity);
                var audio = terminal.GetComponent<SECTR_AudioSource>();
                if (audio != null && !Application.isBatchMode) audio.Play();
                return;
            }
            var species = (Identifiable.Id)(f.Value >> 8);
            if (!Identifiable.IsSlime(species)) return;
            var prefab = GameContext.Instance.LookupDirector.GetPrefab(species);
            if (prefab == null) return;
            GameObject fx = null;
            var eat = prefab.GetComponent<SlimeEat>();
            if (kind == Effect.Gold)
            {
                var gold = prefab.GetComponent<GoldSlimeProducePlorts>();
                if (gold != null) fx = gold.plortFX;
            }
            else if (kind == Effect.Stomp)
            {
                var stomp = prefab.GetComponent<FeralSlimeButtstomp>();
                if (stomp != null) fx = stomp.stompFX;
            }
            else if (eat != null)
                fx = kind == Effect.Transform ? eat.TransformFX : kind == Effect.Produce ? eat.ProduceFX :
                    kind == Effect.Favorite ? eat.EatFavoriteFX : eat.EatFX;
            if (fx == null) return;
            var actor = entities.EventActor(f.Actor);
            var effect = SRBehaviour.SpawnAndPlayFX(fx, point, actor == null ? Quaternion.identity : actor.transform.rotation);
            if (kind != Effect.Produce || actor == null || effect == null) return;
            var appearance = actor.GetComponentInChildren<SlimeAppearanceApplicator>();
            if (appearance == null || appearance.Appearance == null) return;
            var palette = appearance.GetAppearancePalette();
            foreach (var color in effect.GetComponentsInChildren<RecolorSlimeMaterial>())
                color.SetColors(palette.Top, palette.Middle, palette.Bottom);
        }
    }
}
