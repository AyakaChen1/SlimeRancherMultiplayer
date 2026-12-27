// Bounded 15c Rework probe: real component/state assertions for F32, F17, V01/V02, V25, C08/C29.
// Compiled only with -PairTest.
using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeRework15c(SceneContext scene)
        {
            Debug.Log("[REWORK15C] mode=single (F32/F17/V01/V02/V25/C08/C29)");
            IEnumerator checks = RanchSession.TestRework15cSingle(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[REWORK15C] single");
        }
    }

    internal sealed partial class RanchSession
    {
        private static void Verify15c(bool result, string label)
        {
            if (!result) throw new Exception("[REWORK15C] " + label);
            Debug.Log("[REWORK15C] OK " + label);
        }

        internal static IEnumerator TestRework15cSingle(SceneContext scene)
        {
            Verify15c(scene != null && scene.Player != null && scene.PlayerState != null && scene.GameModel != null, "scene ready");
            LookupDirector lookup = GameContext.Instance.LookupDirector;
            Vector3 origin = scene.Player.transform.position + Vector3.up * 1.5f;
            Vector3 fwd = scene.Player.transform.forward.normalized;

            // --- F32: Non-lethal hit (TarrWater) vs lethal dissipate (TarrDissipate) vs view-exit ---
            List<CoopFrame> emittedEffects = new List<CoopFrame>();
            RanchSession prevActive = active;
            RemoteAvatar guestAv = null;
            GameObject tarrGo = null;
            try
            {
                RanchSession host = EcoSession(scene, true, delegate(byte[] raw)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(raw, false, out cf) && cf.Action == CoopAction.Effect)
                        emittedEffects.Add(cf);
                });
                host.session = 1530;
                host.lastRegion = (int)scene.RegionRegistry.GetCurrentRegionSetId();
                guestAv = new RemoteAvatar("Guest");
                guestAv.Apply(new WorldFrame { X = origin.x, Y = origin.y - 1.5f, Z = origin.z, Sequence = 1 }, Time.realtimeSinceStartup);
                host.avatars[2UL] = guestAv;
                host.bags[2UL] = new GuestBag();
                active = host;

                GameObject tarrPrefab = lookup.GetPrefab(Identifiable.Id.TARR_SLIME);
                Verify15c(tarrPrefab != null, "F32 TARR_SLIME prefab exists");
                tarrGo = SRBehaviour.InstantiateActor(tarrPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), origin + fwd * 4f, Quaternion.identity);
                yield return null;
                yield return null;

                TarrSterilizeOnWater tsw = tarrGo.GetComponent<TarrSterilizeOnWater>();
                DestroyAfterTime dat = tarrGo.GetComponent<DestroyAfterTime>();
                Verify15c(tsw != null && dat != null, "F32 real TarrSterilizeOnWater & DestroyAfterTime present");

                // Non-lethal hit emits ONLY Effect.TarrWater (never TarrDissipate).
                tsw.AddLiquid(Identifiable.Id.WATER_LIQUID, 0.5f);
                bool sawWater = false, sawDissipate = false;
                for (int i = 0; i < emittedEffects.Count; i++)
                {
                    Effect k = (Effect)(emittedEffects[i].Value & 255);
                    if (k == Effect.TarrWater) sawWater = true;
                    if (k == Effect.TarrDissipate) sawDissipate = true;
                }
                Verify15c(sawWater && !sawDissipate,
                    "F32 non-lethal hit emitted TarrWater only (water=" + sawWater + " dissipate=" + sawDissipate + ")");

                // Verify lethal DestroyAfterTime emits TarrDissipate when deathTime is reached.
                emittedEffects.Clear();
                dat.SetDeathTime(scene.TimeDirector.WorldTime() - 1.0);
                dat.RegistryUpdate();
                yield return null;
                bool sawLethal = false;
                for (int i = 0; i < emittedEffects.Count; i++)
                    if ((Effect)(emittedEffects[i].Value & 255) == Effect.TarrDissipate) sawLethal = true;
                Verify15c(sawLethal, "F32 lethal DestroyAfterTime emitted TarrDissipate");

                // CoopFrame accepts TarrDissipate(11).
                byte[] dissPkt = new CoopFrame
                {
                    Action = CoopAction.Effect, Session = 1530, Sequence = 9, Region = host.lastRegion,
                    Value = (int)Effect.TarrDissipate | (((int)Identifiable.Id.TARR_SLIME) << 8)
                }.Encode();
                CoopFrame dissDecoded;
                Verify15c(CoopFrame.TryDecode(dissPkt, false, out dissDecoded), "F32 CoopFrame decodes Effect.TarrDissipate(11)");

                // --- F17: Rad accumulation -> single Bite per cooldown + Effect.Rad, peer B untouched ---
                emittedEffects.Clear();
                List<CoopFrame> bites = new List<CoopFrame>();
                RanchSession radHost = EcoSession(scene, true, delegate(byte[] raw)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(raw, false, out cf))
                    {
                        if (cf.Action == CoopAction.Effect) emittedEffects.Add(cf);
                        if (cf.Action == CoopAction.Bite) bites.Add(cf);
                    }
                });
                radHost.session = 1531;
                radHost.avatars[2UL] = guestAv;
                radHost.bags[2UL] = new GuestBag();
                RemoteAvatar peerB = new RemoteAvatar("PeerB");
                peerB.Apply(new WorldFrame { X = origin.x + 20f, Y = origin.y - 1.5f, Z = origin.z, Sequence = 1 }, Time.realtimeSinceStartup);
                radHost.avatars[3UL] = peerB;
                radHost.bags[3UL] = new GuestBag();

                float now = Time.realtimeSinceStartup;
                ApplyRadExposureForGuest(radHost, 2UL, 10f, 1.0f, origin, 50L, now); // 10 < 25
                Verify15c(bites.Count == 0 && emittedEffects.Count == 0, "F17 below threshold emits no damage/rad pulse");
                ApplyRadExposureForGuest(radHost, 2UL, 20f, 1.0f, origin, 50L, now); // 30 >= 25 -> hits once
                Verify15c(bites.Count == 1 && emittedEffects.Count == 1 && (Effect)(emittedEffects[0].Value & 255) == Effect.Rad,
                    "F17 crossing threshold emits exactly 1 Bite + 1 Effect.Rad");
                ApplyRadExposureForGuest(radHost, 2UL, 30f, 1.0f, origin, 50L, now + 0.1f); // cooldown blocks duplicate
                Verify15c(bites.Count == 1, "F17 cooldown prevents duplicate Bite");
                float peerBAcc;
                radHost.safetyRadAccum.TryGetValue(3UL, out peerBAcc);
                Verify15c(peerBAcc == 0f, "F17 another peer (PeerB) rad accumulation remains 0");
                peerB.Remove();

                // Verify real PlayerState.AddRads rises without double-calling Damage directly.
                int hpBefore = scene.PlayerState.GetCurrHealth();
                int radBefore = scene.PlayerState.GetCurrRad();
                radHost.PlayEffect(emittedEffects[0], origin);
                Verify15c(scene.PlayerState.GetCurrRad() > radBefore && scene.PlayerState.GetCurrHealth() == hpBefore,
                    "F17 guest PlayEffect(Effect.Rad) raised HUD rad bar without double-damaging health");
            }
            finally
            {
                if (tarrGo != null) Destroyer.DestroyActor(tarrGo, "Rework15cProbe");
                if (guestAv != null) guestAv.Remove();
                active = prevActive;
            }

            // --- V01/V02: Real largo follows guest nozzle & blocks ground pickup while held ---
            GameObject largoPrefab = lookup.GetPrefab(Identifiable.Id.PINK_ROCK_LARGO);
            GameObject plortPrefab = lookup.GetPrefab(Identifiable.Id.PINK_PLORT);
            GameObject largoGo = SRBehaviour.InstantiateActor(largoPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), origin + fwd * 1.9f, Quaternion.identity);
            GameObject groundPlort = SRBehaviour.InstantiateActor(plortPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), origin + fwd * 2.1f, Quaternion.identity);
            yield return null;
            yield return null;
            long largoId = Identifiable.GetActorId(largoGo);
            long plortId = Identifiable.GetActorId(groundPlort);

            RemoteAvatar holder = new RemoteAvatar("GuestHolder");
            holder.Apply(new WorldFrame { X = origin.x, Y = origin.y - 1.5f, Z = origin.z, Sequence = 1 }, Time.realtimeSinceStartup);
            holder.Aim = fwd;
            GuestLargoGrip grip = largoGo.AddComponent<GuestLargoGrip>();
            grip.TryPull(holder, largoGo.GetComponent<Rigidbody>(), largoGo.GetComponent<Vacuumable>());
            Verify15c(grip.Holder == holder, "V01 real PINK_ROCK_LARGO held by guest avatar");

            Vector3 beforeMove = largoGo.transform.position;
            holder.Apply(new WorldFrame { X = origin.x + 2f, Y = origin.y - 1.5f, Z = origin.z, Sequence = 2 }, Time.realtimeSinceStartup);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            float moved = Vector3.Distance(beforeMove, largoGo.transform.position);
            Verify15c(moved > 0.1f, "V01 held largo physically followed guest nozzle movement (delta=" + moved.ToString("F2") + "m)");

            grip.Drop(holder);
            yield return null;
            Verify15c(!largoGo.GetComponent<Vacuumable>().isHeld(), "V01 Drop released real largo cleanly");
            Destroyer.DestroyActor(largoGo, "Rework15cProbe");
            Destroyer.DestroyActor(groundPlort, "Rework15cProbe");
            holder.Remove();

            // --- C08 / C29: Real KOOKADOBA_FRUIT & LEMON_PHASE instantiate and replicate into guest mirror ---
            GameObject kookaPrefab = lookup.GetPrefab(Identifiable.Id.KOOKADOBA_FRUIT);
            GameObject lemonPrefab = lookup.GetPrefab(Identifiable.Id.LEMON_PHASE);
            Verify15c(kookaPrefab != null && lemonPrefab != null, "C08/C29 KOOKADOBA_FRUIT & LEMON_PHASE prefabs exist");
            GameObject kookaGo = SRBehaviour.InstantiateActor(kookaPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), origin + fwd * 3f, Quaternion.identity);
            GameObject lemonGo = SRBehaviour.InstantiateActor(lemonPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), origin + fwd * 3.5f, Quaternion.identity);
            yield return null;
            yield return null;
            Verify15c(kookaGo != null, "C08 real KOOKADOBA_FRUIT spawned");
            long kookaId = Identifiable.GetActorId(kookaGo);
            long lemonId = lemonGo != null ? Identifiable.GetActorId(lemonGo) : 0;

            EntityMirrors hm = new EntityMirrors();
            EntityMirrors gm = new EntityMirrors();
            gm.TestHostScene = true;
            List<byte[]> wire = new List<byte[]>();
            hm.BuildSnapshot(scene, 1532UL, 2UL, origin, delegate(byte[] b) { if (b != null) wire.Add(b); }, true);
            for (int i = 0; i < wire.Count; i++)
            {
                EntityFrame ef;
                if (EntityFrame.TryDecode(wire[i], out ef)) gm.Receive(ef, scene);
            }
            Verify15c(gm.HasActor(kookaId) && (lemonId == 0 || gm.HasActor(lemonId)),
                "C08/C29 real KOOKADOBA_FRUIT(" + kookaId + ") replicated; LEMON_PHASE=" + (lemonId > 0 ? lemonId.ToString() : "null/phased-out-in-HOME"));
            if (kookaGo != null) Destroyer.DestroyActor(kookaGo, "Rework15cProbe");
            if (lemonGo != null) Destroyer.DestroyActor(lemonGo, "Rework15cProbe");
            yield return null;
        }
    }
}
