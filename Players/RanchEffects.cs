using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        internal enum Effect { Eat = 1, Favorite, Transform, Produce, Gold, Stomp, Delivery, Boom, Rad, TarrWater, TarrDissipate, ExtractorEject, RefineryStore, DeliveryReward }
        private uint lastDeliveryRewardSeq;
        private bool deliveryRewardSeqSeen;
        private float guestRadActiveUntil;
        private static readonly int ExtractorEjectAnimId = Animator.StringToHash("eject");
        private static readonly System.Reflection.FieldInfo RadAbsorbingField =
            AccessTools.Field(typeof(PlayerRadAbsorber), "absorbingThisFrame");
        private static readonly System.Reflection.FieldInfo AdjustMusicDirField =
            AccessTools.Field(typeof(AdjustMusicOnSlimesNearby), "musicDir");
        private static readonly System.Reflection.FieldInfo AdjustTarrModeField =
            AccessTools.Field(typeof(AdjustMusicOnSlimesNearby), "tarrMode");
        private static readonly System.Reflection.FieldInfo AdjustRethinkTimeField =
            AccessTools.Field(typeof(AdjustMusicOnSlimesNearby), "rethinkTime");

        private static void InstallEffects(Harmony h)
        {
            var relay = new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "RelayEffects"));
            foreach (var name in new[] { "EatAndTransform", "EatAndProduce", "Produce" })
                h.Patch(AccessTools.Method(typeof(SlimeEat), name), transpiler: relay);
            h.Patch(AccessTools.Method(typeof(GoldSlimeProducePlorts), "ProducePlort"), transpiler: relay);
            h.Patch(AccessTools.Method(typeof(FeralSlimeButtstomp), "StompingAction"), transpiler: relay);
            h.Patch(AccessTools.Method(typeof(ExchangeAcceptor), "OnTriggerEnter"), transpiler: relay);
            // F03/F38: BoomSlimeExplode.Update does not exist; the real FX fires right before Explode() in DelayedExplosion.
            var boomExplode = AccessTools.Method(typeof(BoomSlimeExplode), "Explode");
            if (boomExplode != null)
                h.Patch(boomExplode, postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterHostBoomExplode")));
            // F39: Keep PlayerRadAbsorber.absorbingThisFrame alive between host rad pulses so green overlay & audio stay active.
            var radFixed = AccessTools.Method(typeof(PlayerRadAbsorber), "FixedUpdate");
            if (radFixed != null)
                h.Patch(radFixed, prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "KeepGuestRadAbsorbing")));
            // F36/40b: In multiplayer, evaluate Tarr combat music strictly from local player position
            // to valid active Tarrs within vanilla radius (30m + 2m) on both host and guest.
            // Leaves solo single-player completely untouched.
            var rethinkTarr = AccessTools.Method(typeof(AdjustMusicOnSlimesNearby), "RethinkMusic");
            if (rethinkTarr != null)
                h.Patch(rethinkTarr, prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "CoopRethinkTarrMusic")));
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
            // F12: Exchange completion Newbucks reward popup (emitted ONCE when currency actually increases).
            var exchangeAccept = AccessTools.Method(typeof(ExchangeDirector), "TryAccept",
                new[] { typeof(ExchangeDirector.OfferType), typeof(Identifiable.Id), typeof(ExchangeDirector.Awarder[]) });
            if (exchangeAccept != null)
                h.Patch(exchangeAccept,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "BeforeHostExchangeReward")),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterHostExchangeReward")));
        }

        private static void BeforeHostExchangeReward(out int __state)
        {
            __state = -1;
            if (!Hosting || SceneContext.Instance == null || SceneContext.Instance.PlayerState == null) return;
            __state = SceneContext.Instance.PlayerState.GetCurrency();
        }

        private static void AfterHostExchangeReward(int __state, bool __result)
        {
            if (!__result || __state < 0 || !Hosting || SceneContext.Instance == null || SceneContext.Instance.PlayerState == null) return;
            int delta = SceneContext.Instance.PlayerState.GetCurrency() - __state;
            if (delta <= 0) return;
            int clamped = Mathf.Clamp(delta, 1, short.MaxValue);
            // F12/56b: Shared exchange coin reward popup is global (not spatial 75m FX) so peers
            // turning in at Mochi's Manor receive the popup even when the host is far away on the track.
            foreach (ulong peerId in active.avatars.Keys)
                active.Emit(CoopAction.Effect, SceneContext.Instance.Player.transform.position,
                    (int)Effect.DeliveryReward | (clamped << 8), 0, peerId);
        }

        private static void AfterHostBoomExplode(BoomSlimeExplode __instance)
        {
            if (!Hosting || __instance == null) return;
            var id = __instance.GetComponent<Identifiable>();
            if (id == null) return;
            active.Emit(CoopAction.Effect, __instance.transform.position,
                (int)Effect.Boom | ((int)id.id << 8), id.GetActorId());
        }

        private static void KeepGuestRadAbsorbing(PlayerRadAbsorber __instance)
        {
            if (!GuestVacuumActive || guestSession == null || __instance == null || RadAbsorbingField == null) return;
            if (Time.realtimeSinceStartup < guestSession.guestRadActiveUntil)
                RadAbsorbingField.SetValue(__instance, true);
        }

        private static bool HasNearbyHostTarr(Vector3 position, float maxDist)
        {
            float maxSq = maxDist * maxDist;
            foreach (var tbs in UnityEngine.Object.FindObjectsOfType<TarrBoundingSphere>())
            {
                if (tbs == null || !tbs.isActiveAndEnabled) continue;
                if ((tbs.transform.position - position).sqrMagnitude <= maxSq) return true;
            }
            return false;
        }

        private static bool CoopRethinkTarrMusic(AdjustMusicOnSlimesNearby __instance)
        {
            if (__instance == null) return true;
            bool isGuest = GuestVacuumActive && guestSession != null;
            bool isHost = Hosting && active != null;
            if (!isGuest && !isHost) return true;
            if (AdjustMusicDirField == null || AdjustTarrModeField == null || AdjustRethinkTimeField == null) return false;
            var musicDir = AdjustMusicDirField.GetValue(__instance) as MusicDirector;
            if (musicDir == null) return false;
            // Match vanilla TARR_DISTANCE_FOR_MUSIC (30f) + TarrBoundingSphere radius (2f).
            Vector3 pos = __instance.transform.position;
            bool nearby = isGuest
                ? guestSession.entities.HasNearbyTarr(pos, 32f)
                : HasNearbyHostTarr(pos, 32f);
            bool prev = (bool)AdjustTarrModeField.GetValue(__instance);
            if (nearby != prev)
            {
                AdjustTarrModeField.SetValue(__instance, nearby);
                musicDir.SetTarrMode(nearby);
                AdjustRethinkTimeField.SetValue(__instance, Time.time + (nearby ? 5f : 10f));
            }
            else
            {
                AdjustRethinkTimeField.SetValue(__instance, Time.time + 0.5f);
            }
            return false;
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
                if (app != null && app.Appearance != null && app.Appearance.ExplosionAppearance != null &&
                    app.Appearance.ExplosionAppearance.explodeFx != null)
                    return app.Appearance.ExplosionAppearance.explodeFx;
                var bse = prefab.GetComponent<BoomSlimeExplode>();
                var fxField = AccessTools.Field(typeof(BoomSlimeExplode), "explodeFX");
                var bseFx = bse != null && fxField != null ? fxField.GetValue(bse) as GameObject : null;
                if (bseFx != null) return bseFx;
            }
            return null;
        }

        internal void PlayEffect(CoopFrame f, Vector3 point)
        {
            var kind = (Effect)(f.Value & 255);
            if (kind == Effect.Rad)
            {
                // F17/F39: Apply real vanilla radiation level so HUD bar rises/decays and Overlay/audio activate.
                // Discard AddRads return value because the host remains authoritative for rad damage (CoopAction.Bite).
                var scene = SceneContext.Instance;
                int rads = Mathf.Clamp(f.Value >> 8, 1, 200);
                if (scene != null && scene.PlayerState != null)
                    scene.PlayerState.AddRads(rads);
                guestRadActiveUntil = Time.realtimeSinceStartup + 0.35f;
                var absorber = scene != null && scene.Player != null ? scene.Player.GetComponent<PlayerRadAbsorber>() : null;
                if (absorber != null && RadAbsorbingField != null)
                    RadAbsorbingField.SetValue(absorber, true);
                return;
            }
            if (kind == Effect.TarrWater)
            {
                // F32/F37: Play vanilla water splash FX AND mirror vanilla TarrSterilizeOnWater visual reaction
                // (sterile ramp texture + _HitFlash decay at 2.0/s) on the guest's Tarr mirror. Visual-only.
                var liquidId = (Identifiable.Id)(f.Value >> 8);
                var lookup = GameContext.Instance == null ? null : GameContext.Instance.LookupDirector;
                var liquidPrefab = lookup == null ? null : lookup.GetPrefab(liquidId);
                var dot = liquidPrefab == null ? null : liquidPrefab.GetComponentInChildren<DestroyOnTouching>(true);
                var fxField = AccessTools.Field(typeof(DestroyOnTouching), "destroyFX");
                var splash = dot != null && fxField != null ? fxField.GetValue(dot) as GameObject : null;
                if (splash != null) SRBehaviour.SpawnAndPlayFX(splash, point, Quaternion.identity);
                var tarrPrefab = lookup == null ? null : lookup.GetPrefab(Identifiable.Id.TARR_SLIME);
                var tarrWater = tarrPrefab == null ? null : tarrPrefab.GetComponent<TarrSterilizeOnWater>();
                var rampField = AccessTools.Field(typeof(TarrSterilizeOnWater), "sterileRampTex");
                var rampTex = tarrWater != null && rampField != null ? rampField.GetValue(tarrWater) as Texture : null;
                entities.TarrWaterHit(f.Actor, rampTex);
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
            if (kind == Effect.DeliveryReward)
            {
                if (deliveryRewardSeqSeen && !WorldFrame.IsNewer(f.Sequence, lastDeliveryRewardSeq)) return;
                deliveryRewardSeqSeen = true;
                lastDeliveryRewardSeq = f.Sequence;
                int amount = f.Value >> 8;
                if (amount > 0 && PopupElementsUI.Instance != null)
                    PopupElementsUI.Instance.CreateCoinsPopup(amount, PlayerState.CoinsType.NORM);
                Debug.Log("[SRMP F12] DeliveryReward amount=" + amount + " seq=" + f.Sequence);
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
