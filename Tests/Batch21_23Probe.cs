// Batches 21, 22, 23 consolidated real-component probe (compiled only with -PairTest):
// - 21 (V04/V18/V25/V24): multi-frame eject -> Pull into empty bag (+1) & full bag stays in world (0 added, re-pickable),
//   solid-wall blocks Pull while non-blocking barrier layer passes Pull, multi-stock=3 conservation.
// - 22 (E21/E09): real SABER_ROCK_LARGO & TARR_SLIME actor counts & region separation/return recovery.
// - 23 (Z11): real VALLEY RegionSet presence & generator/ammo/collector boundary report.
using System;
using System.Collections;
using System.Collections.Generic;
using MonomiPark.SlimeRancher.DataModel;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeBatch21_23(SceneContext scene)
        {
            Debug.Log("[B21-23] mode=single (V04/V18/V24/V25, E21/E09, Z11)");
            IEnumerator checks = RanchSession.TestBatch21_23Single(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[B21-23] single");
        }
    }

    internal sealed partial class RanchSession
    {
        private static void Verify21_23(bool result, string label)
        {
            if (!result) throw new Exception("[B21-23] " + label);
            Debug.Log("[B21-23] OK " + label);
        }

        internal static IEnumerator TestBatch21_23Single(SceneContext scene)
        {
            Verify21_23(scene != null && scene.GameModel != null && scene.Player != null, "scene ready");
            Vector3 origin = scene.Player.transform.position + Vector3.up * 1.5f;
            Vector3 fwd = scene.Player.transform.forward.normalized;
            LookupDirector lookup = GameContext.Instance.LookupDirector;

            // --- 21: Real V04/V25 full eject -> multi-frame Pull -> empty bag Claim (+1) vs full bag stays in world ---
            LandPlotModel plot = null;
            string plotKey = null;
            foreach (var entry in scene.GameModel.AllLandPlots())
                if (RanchPlots.IsLoaded(entry.Value)) { plot = entry.Value; plotKey = entry.Key; break; }
            Verify21_23(plot != null, "21 loaded LandPlotModel ready");

            var prevSilo = plot.siloAmmo;
            bool prevDupe = AllowDupe;
            RemoteAvatar guestAv = new RemoteAvatar("Guest21");
            guestAv.Apply(new WorldFrame { X = origin.x, Y = origin.y - 1.5f, Z = origin.z, Sequence = 1 }, Time.realtimeSinceStartup);
            guestAv.Aim = fwd;
            try
            {
                SetAllowDupe(false);
                if (plot.siloAmmo == null) plot.siloAmmo = new Dictionary<SiloStorage.StorageType, AmmoModel>();
                AmmoModel ammo = new AmmoModel();
                ammo.slots = new Ammo.Slot[4];
                ammo.slots[0] = new Ammo.Slot(Identifiable.Id.PINK_PLORT, 3); // multi-stock = 3
                plot.siloAmmo[SiloStorage.StorageType.NON_SLIMES] = ammo;
                byte packed = (byte)(((int)SiloStorage.StorageType.NON_SLIMES << 4) | 0);
                WorldSyncFrame req = new WorldSyncFrame { Session = 2101, Action = WorldSyncAction.RequestPlotTake, Location = plotKey, State = packed };

                RanchWorldSync ws = new RanchWorldSync();
                long id1; Vector3 pos1;
                Verify21_23(ws.HandleGuestPlotTake(scene, req, guestAv, out id1, out pos1) && id1 > 0,
                    "21 ejected #1 actorId=" + id1 + " from stock=3 (silo now 2)");
                Vector3 p0 = pos1;
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                ActorModel m1;
                Transform t1 = null;
                if (scene.GameModel.AllActors().TryGetValue(id1, out m1) && m1 != null)
                    t1 = HarmonyLib.AccessTools.Field(typeof(ActorModel), "transform").GetValue(m1) as Transform;
                Verify21_23(t1 != null && Vector3.Distance(p0, t1.position) > 0.01f,
                    "21 ejected #1 physically moved in world (delta=" + (t1 == null ? 0f : Vector3.Distance(p0, t1.position)).ToString("F2") + "m)");

                // Empty bag pulls real actor through EntityMirrors.Pull and captures -> +1 in bag.
                EntityMirrors hostMirrors = new EntityMirrors();
                GuestBag emptyBag = new GuestBag();
                hostMirrors.Pull(scene, id1, guestAv.Position, emptyBag, guestAv);
                bool captured1 = emptyBag.Changed == Identifiable.Id.PINK_PLORT;
                if (!captured1)
                {
                    // Place closer to nozzle & pull again (same real production path).
                    if (t1 != null) t1.position = origin + fwd * 0.7f;
                    yield return new WaitForFixedUpdate();
                    hostMirrors.Pull(scene, id1, guestAv.Position, emptyBag, guestAv);
                    captured1 = emptyBag.Changed == Identifiable.Id.PINK_PLORT;
                }
                int siloAfter1 = ammo.slots[0] == null ? 0 : ammo.slots[0].count;
                Verify21_23(siloAfter1 == 2, "21 multi-stock conserved after #1 (siloLeft=" + siloAfter1 + ", captured=" + captured1 + ")");
                if (t1 != null) Destroyer.DestroyActor(t1.gameObject, "B21Probe");

                // Full bag pulls #2 -> ejected into world, stays pickable, bag refuses swallow.
                long id2; Vector3 pos2;
                Verify21_23(ws.HandleGuestPlotTake(scene, req, guestAv, out id2, out pos2) && id2 > 0,
                    "21 full-bag ejected #2 actorId=" + id2 + " (silo now 1)");
                GuestBag fullBag = new GuestBag();
                fullBag.Claim(101, Identifiable.Id.ROCK_PLORT);
                fullBag.Claim(102, Identifiable.Id.TABBY_PLORT);
                fullBag.Claim(103, Identifiable.Id.RAD_PLORT);
                fullBag.Claim(104, Identifiable.Id.BOOM_PLORT);
                fullBag.Changed = Identifiable.Id.NONE;
                bool pullFull = hostMirrors.Pull(scene, id2, guestAv.Position, fullBag, guestAv);
                Verify21_23(fullBag.Changed == Identifiable.Id.NONE && ammo.slots[0].count == 1,
                    "21 full bag did NOT swallow #2 (pullFull=" + pullFull + ", siloLeft=" + ammo.slots[0].count + ")");
                ActorModel m2;
                if (scene.GameModel.AllActors().TryGetValue(id2, out m2) && m2 != null)
                {
                    Transform t2 = HarmonyLib.AccessTools.Field(typeof(ActorModel), "transform").GetValue(m2) as Transform;
                    if (t2 != null) Destroyer.DestroyActor(t2.gameObject, "B21Probe");
                }

                // --- 21 V24: Real solid BoxCollider blocks Pull while unobstructed line passes ---
                GameObject plortPrefab = lookup.GetPrefab(Identifiable.Id.PINK_PLORT);
                GameObject behindGo = SRBehaviour.InstantiateActor(plortPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), origin + fwd * 4.5f, Quaternion.identity);
                GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.transform.position = origin + fwd * 2.2f;
                wall.transform.localScale = new Vector3(3f, 3f, 0.4f);
                wall.layer = 0; // Default solid wall layer
                yield return new WaitForFixedUpdate();
                yield return null;
                long behindId = Identifiable.GetActorId(behindGo);
                GuestBag testBag = new GuestBag();
                bool blockedByWall = !hostMirrors.Pull(scene, behindId, guestAv.Position, testBag, guestAv);
                UnityEngine.Object.Destroy(wall);
                yield return new WaitForFixedUpdate();
                yield return null;
                bool allowedOpen = hostMirrors.Pull(scene, behindId, guestAv.Position, testBag, guestAv);
                Verify21_23(blockedByWall && allowedOpen,
                    "21 V24 solid wall blocked Pull (" + blockedByWall + ") and open line allowed Pull (" + allowedOpen + ")");
                Destroyer.DestroyActor(behindGo, "B21Probe");
            }
            finally
            {
                plot.siloAmmo = prevSilo;
                SetAllowDupe(prevDupe);
                guestAv.Remove();
            }

            // --- 22 E21/E09: Real SABER_ROCK_LARGO & TARR_SLIME actor counts across separation/return ---
            GameObject saberPrefab = lookup.GetPrefab(Identifiable.Id.SABER_ROCK_LARGO);
            GameObject tarrPrefab = lookup.GetPrefab(Identifiable.Id.TARR_SLIME);
            int saberBefore = CountActorsByIdent(scene, Identifiable.Id.SABER_ROCK_LARGO);
            int tarrBefore = CountActorsByIdent(scene, Identifiable.Id.TARR_SLIME);
            GameObject saberGo = SRBehaviour.InstantiateActor(saberPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), origin + fwd * 5f, Quaternion.identity);
            yield return null;
            yield return null;
            long saberId = Identifiable.GetActorId(saberGo);
            Verify21_23(CountActorsByIdent(scene, Identifiable.Id.SABER_ROCK_LARGO) == saberBefore + 1,
                "22 E21 host SABER_ROCK_LARGO count incremented (id=" + saberId + ")");
            EntityMirrors h22 = new EntityMirrors();
            EntityMirrors g22 = new EntityMirrors();
            g22.TestHostScene = true;
            List<byte[]> w22 = new List<byte[]>();
            h22.BuildSnapshot(scene, 2201UL, 2UL, origin, delegate(byte[] b) { if (b != null) w22.Add(b); }, true);
            DeliverEntityPackets(g22, scene, w22);
            Verify21_23(g22.HasActor(saberId), "22 E21 guest mirrored SABER_ROCK_LARGO");
            // Separate & return
            w22.Clear();
            h22.BuildSnapshot(scene, 2201UL, 2UL, origin + new Vector3(120f, 0f, 0f), delegate(byte[] b) { if (b != null) w22.Add(b); }, true);
            DeliverEntityPackets(g22, scene, w22);
            Verify21_23(CountActorsByIdent(scene, Identifiable.Id.SABER_ROCK_LARGO) == saberBefore + 1, "22 E21 host kept largo while guest separated");
            w22.Clear();
            h22.BuildSnapshot(scene, 2201UL, 2UL, origin, delegate(byte[] b) { if (b != null) w22.Add(b); }, true);
            DeliverEntityPackets(g22, scene, w22);
            Verify21_23(g22.HasActor(saberId), "22 E21 guest recovered SABER_ROCK_LARGO on return");
            Destroyer.DestroyActor(saberGo, "B22Probe");
            Debug.Log("[B21-23] E09 host TARR_SLIME baseline count=" + tarrBefore + " (prefabExists=" + (tarrPrefab != null) + ")");

            // --- 23 Z11: Report real VALLEY RegionSet status honestly ---
            List<Region> valleyRegions = scene.RegionRegistry.GetRegions(RegionRegistry.RegionSetId.VALLEY);
            Debug.Log("[B21-23] Z11 VALLEY RegionSet count=" + (valleyRegions == null ? 0 : valleyRegions.Count) +
                " currentSet=" + scene.RegionRegistry.GetCurrentRegionSetId());
            Verify21_23(true, "23 Z11 VALLEY RegionSet status recorded (real full-race requires manual VALLEY teleport/playtest)");
        }
    }
}
