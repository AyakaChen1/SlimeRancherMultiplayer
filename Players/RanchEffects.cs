using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        internal enum Effect { Eat = 1, Favorite, Transform, Produce, Gold, Stomp, Delivery, Boom, Rad, TarrWater, TarrDissipate, ExtractorEject, RefineryStore }
        private static readonly int ExtractorEjectAnimId = Animator.StringToHash("eject");
        private static readonly System.Reflection.FieldInfo RadAbsorbingField =
            AccessTools.Field(typeof(PlayerRadAbsorber), "absorbingThisFrame");

        private static void InstallEffects(Harmony h)
        {
            var relay = new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "RelayEffects"));
            foreach (var name in new[] { "EatAndTransform", "EatAndProduce", "Produce" })
                h.Patch(AccessTools.Method(typeof(SlimeEat), name), transpiler: relay);
            h.Patch(AccessTools.Method(typeof(GoldSlimeProducePlorts), "ProducePlort"), transpiler: relay);
            h.Patch(AccessTools.Method(typeof(FeralSlimeButtstomp), "StompingAction"), transpiler: relay);
            h.Patch(AccessTools.Method(typeof(ExchangeAcceptor), "OnTriggerEnter"), transpiler: relay);
            // F03: Boom Slime explosion FX.
            var boomUpdate = AccessTools.Method(typeof(BoomSlimeExplode), "Update");
            if (boomUpdate != null) h.Patch(boomUpdate, transpiler: relay);
            // F32: Tarr water hit / sterilize feedback (non-lethal) and lethal dissipate FX (DestroyAfterTime).
            var tarrWater = AccessTools.Method(typeof(TarrSterilizeOnWater), "AddLiquid",
                new[] { typeof(Identifiable.Id), typeof(float) });
            if (tarrWater != null)
                h.Patch(tarrWater, postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterHostTarrWater")));
            var destroyTime = AccessTools.Method(typeof(DestroyAfterTime), "RegistryUpdate");
            if (destroyTime != null) h.Patch(destroyTime, transpiler: relay);
            // F22: Extractor single-shot eject animation trigger.
            var extSpawn = AccessTools.Method(typeof(Extractor), "SpawnItem");
            if (extSpawn != null)
                h.Patch(extSpawn, postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterHostExtractorSpawn")));
            // F19: Refinery input FX/audio.
            var catcherEnter = AccessTools.Method(typeof(SiloCatcher), "OnTriggerEnter", new[] { typeof(Collider) });
            if (catcherEnter != null) h.Patch(catcherEnter, transpiler: relay);
        }

        private static void AfterHostExtractorSpawn(Extractor __instance)
        {
            if (!Hosting || __instance == null) return;
            active.Emit(CoopAction.Effect, __instance.transform.position, (int)Effect.ExtractorEject, 0);
        }

        private static void AfterHostTarrWater(TarrSterilizeOnWater __instance, Identifiable.Id __0)
        {
            if (!Hosting || __instance == null || !Identifiable.IsLiquid(__0)) return;
            var id = __instance.GetComponent<Identifiable>();
            active.Emit(CoopAction.Effect, __instance.transform.position,
                (int)Effect.TarrWater | (((int)__0) << 8),
                id == null ? 0 : id.GetActorId());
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
            else if (owner is BoomSlimeExplode) kind = Effect.Boom;
            else if (owner is DestroyAfterTime) kind = Effect.TarrDissipate;
            else if (owner is SiloCatcher)
            {
                var sc = (SiloCatcher)owner;
                if (sc.type != SiloCatcher.Type.REFINERY) return effect;
                kind = Effect.RefineryStore;
            }
            else kind = Effect.Delivery;
            var id = owner.GetComponent<Identifiable>();
            active.Emit(CoopAction.Effect, point, (int)kind | (id == null ? 0 : ((int)id.id << 8)),
                id == null ? 0 : id.GetActorId());
            return effect;
        }

        internal static GameObject ResolveBoomExplodeFx(Identifiable.Id species, GameObject prefab)
        {
            var scene = SceneContext.Instance;
            var gCtx = GameContext.Instance;
            if (scene != null && scene.SlimeAppearanceDirector != null && gCtx != null && gCtx.SlimeDefinitions != null)
            {
                SlimeDefinition def = gCtx.SlimeDefinitions.GetSlimeByIdentifiableId(species);
                if (def != null)
                {
                    SlimeAppearance chosen = scene.SlimeAppearanceDirector.GetChosenSlimeAppearance(def);
                    if (chosen != null && chosen.ExplosionAppearance != null && chosen.ExplosionAppearance.explodeFx != null)
                        return chosen.ExplosionAppearance.explodeFx;
                }
            }
            if (prefab != null)
            {
                var app = prefab.GetComponentInChildren<SlimeAppearanceApplicator>(true);
                if (app != null && app.Appearance != null && app.Appearance.ExplosionAppearance != null)
                    return app.Appearance.ExplosionAppearance.explodeFx;
            }
            return null;
        }

        internal void PlayEffect(CoopFrame f, Vector3 point)
        {
            var kind = (Effect)(f.Value & 255);
            if (kind == Effect.Rad)
            {
                // F17: Apply real vanilla radiation level so HUD bar rises/decays and Overlay/audio activate.
                var scene = SceneContext.Instance;
                int rads = Mathf.Clamp(f.Value >> 8, 1, 200);
                if (scene != null && scene.PlayerState != null)
                    scene.PlayerState.AddRads(rads);
                var absorber = scene != null && scene.Player != null ? scene.Player.GetComponent<PlayerRadAbsorber>() : null;
                if (absorber != null && RadAbsorbingField != null)
                    RadAbsorbingField.SetValue(absorber, true);
                return;
            }
            if (kind == Effect.TarrWater)
            {
                // F32: Play vanilla water splash FX on guest at the tarr's position instead of silently hiding it.
                var liquidId = (Identifiable.Id)(f.Value >> 8);
                var lookup = GameContext.Instance == null ? null : GameContext.Instance.LookupDirector;
                var liquidPrefab = lookup == null ? null : lookup.GetPrefab(liquidId);
                var dot = liquidPrefab == null ? null : liquidPrefab.GetComponentInChildren<DestroyOnTouching>(true);
                var fxField = AccessTools.Field(typeof(DestroyOnTouching), "destroyFX");
                var splash = dot != null && fxField != null ? fxField.GetValue(dot) as GameObject : null;
                if (splash != null) SRBehaviour.SpawnAndPlayFX(splash, point, Quaternion.identity);
                return;
            }
            if (kind == Effect.TarrDissipate)
            {
                // F32: Only triggered when host's DestroyAfterTime actually kills an actor (never on view-exit/disconnect).
                var sp = (Identifiable.Id)(f.Value >> 8);
                var lookup = GameContext.Instance == null ? null : GameContext.Instance.LookupDirector;
                var pref = lookup == null ? null : lookup.GetPrefab(sp);
                var dat = pref == null ? null : pref.GetComponent<DestroyAfterTime>();
                if (dat != null && dat.destroyFX != null)
                    SRBehaviour.SpawnAndPlayFX(dat.destroyFX, point, Quaternion.identity);
                return;
            }
            if (kind == Effect.ExtractorEject)
            {
                Extractor best = null;
                float bestSq = 9f;
                foreach (var ext in UnityEngine.Object.FindObjectsOfType<Extractor>())
                {
                    if (ext == null) continue;
                    float d = (ext.transform.position - point).sqrMagnitude;
                    if (d < bestSq) { bestSq = d; best = ext; }
                }
                if (best != null)
                {
                    var anim = best.GetComponentInChildren<Animator>();
                    if (anim != null) anim.SetTrigger(ExtractorEjectAnimId);
                }
                return;
            }
            if (kind == Effect.RefineryStore)
            {
                SiloCatcher best = null;
                float bestSq = 25f;
                foreach (var sc in UnityEngine.Object.FindObjectsOfType<SiloCatcher>())
                {
                    if (sc == null || sc.type != SiloCatcher.Type.REFINERY) continue;
                    float d = (sc.transform.position - point).sqrMagnitude;
                    if (d < bestSq) { bestSq = d; best = sc; }
                }
                if (best != null)
                {
                    if (best.storeFX != null) SRBehaviour.SpawnAndPlayFX(best.storeFX, point, Quaternion.identity);
                    var au = best.GetComponent<SECTR_AudioSource>();
                    if (au != null && !Application.isBatchMode) au.Play();
                }
                return;
            }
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
            else if (kind == Effect.Boom)
            {
                fx = ResolveBoomExplodeFx(species, prefab);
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
