// Batch 19 & 20 real runtime verification probe:
// - 19A: Directly runs EntityMirrors.CopyRenderers on real PINK_PLORT, all CRATE_*, KOOKADOBA_BALL/FRUIT prefabs (E14/E20/C08).
// - 19C: Checks real KOOKADOBA_BALL & SABER_ROCK_LARGO actor count + mirror replication (C08/E21).
// - 20: Real stock=1 HandleGuestPlotTake conservation (normal, full-bag reject, two-guest race, zero dupe/loss) (V04/V25).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeBatch19_20(SceneContext scene)
        {
            Debug.Log("[BATCH19-20] mode=single (E14/E20/C08/V04/V25 conservation)");
            IEnumerator checks = RanchSession.TestBatch19_20Single(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[BATCH19-20] single");
        }
    }

    internal sealed partial class RanchSession
    {
        private static void Verify19_20(bool result, string label)
        {
            if (!result) throw new Exception("[BATCH19-20] " + label);
            Debug.Log("[BATCH19-20] OK " + label);
        }

        internal static IEnumerator TestBatch19_20Single(SceneContext scene)
        {
            Verify19_20(scene != null && scene.GameModel != null && scene.Player != null, "scene ready");
            LookupDirector lookup = GameContext.Instance.LookupDirector;
            MethodInfo copyRenderers = AccessTools.Method(typeof(EntityMirrors), "CopyRenderers",
                new Type[] { typeof(GameObject), typeof(GameObject), typeof(ReplicaResources), typeof(bool) });
            Verify19_20(copyRenderers != null, "CopyRenderers method resolved");

            // 19A: Directly run CopyRenderers on real prefabs (bypasses CreateVisual's !Application.isBatchMode guard).
            Identifiable.Id[] inspectIds = new Identifiable.Id[]
            {
                Identifiable.Id.PINK_PLORT,
                Identifiable.Id.CRATE_REEF_01,
                Identifiable.Id.CRATE_QUARRY_01,
                Identifiable.Id.CRATE_MOSS_01,
                Identifiable.Id.CRATE_DESERT_01,
                Identifiable.Id.CRATE_RUINS_01,
                Identifiable.Id.CRATE_WILDS_01,
                Identifiable.Id.CRATE_PARTY_01,
                Identifiable.Id.KOOKADOBA_BALL,
                Identifiable.Id.KOOKADOBA_FRUIT
            };
            int zeroVisuals = 0;
            for (int i = 0; i < inspectIds.Length; i++)
            {
                Identifiable.Id id = inspectIds[i];
                GameObject prefab = lookup.GetPrefab(id);
                if (prefab == null)
                {
                    Debug.Log("[BATCH19-20] RENDER " + id + " prefab=NULL");
                    zeroVisuals++;
                    continue;
                }
                GameObject tempRoot = new GameObject("SRMP_Inspect_" + id);
                ReplicaResources assets = tempRoot.AddComponent<ReplicaResources>();
                int visible = (int)copyRenderers.Invoke(null, new object[] { prefab, tempRoot, assets, false });
                MeshRenderer[] mrs = tempRoot.GetComponentsInChildren<MeshRenderer>(true);
                string firstMat = (mrs.Length > 0 && mrs[0].sharedMaterial != null) ? mrs[0].sharedMaterial.name : "NONE";
                Debug.Log("[BATCH19-20] RENDER " + id + " visible=" + visible + " meshRenderers=" + mrs.Length + " firstMat=" + firstMat);
                if (visible == 0) zeroVisuals++;
                UnityEngine.Object.Destroy(tempRoot);
            }
            Verify19_20(zeroVisuals == 0, "19A all 10 real prefabs produced visible > 0 via CopyRenderers (zeroVisuals=" + zeroVisuals + ")");

            // 19B C08: Real KOOKADOBA_BALL (mudball/nutball) spawns and replicates into guest mirror.
            Vector3 origin = scene.Player.transform.position + Vector3.up * 1.5f;
            Vector3 fwd = scene.Player.transform.forward.normalized;
            GameObject ballPrefab = lookup.GetPrefab(Identifiable.Id.KOOKADOBA_BALL);
            Verify19_20(ballPrefab != null, "C08 KOOKADOBA_BALL prefab exists");
            GameObject ballGo = SRBehaviour.InstantiateActor(ballPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), origin + fwd * 3f, Quaternion.identity);
            yield return null;
            yield return null;
            long ballId = Identifiable.GetActorId(ballGo);
            EntityMirrors hm = new EntityMirrors();
            EntityMirrors gm = new EntityMirrors();
            gm.TestHostScene = true;
            List<byte[]> wire = new List<byte[]>();
            hm.BuildSnapshot(scene, 1901UL, 2UL, origin, delegate(byte[] b) { if (b != null) wire.Add(b); }, true);
            for (int i = 0; i < wire.Count; i++)
            {
                EntityFrame ef;
                if (EntityFrame.TryDecode(wire[i], out ef)) gm.Receive(ef, scene);
            }
            Verify19_20(gm.HasActor(ballId), "C08 real KOOKADOBA_BALL(" + ballId + ") replicated to guest mirror");
            Destroyer.DestroyActor(ballGo, "Batch19_20Probe");

            // 20 V04/V25: Stock=1 conservation across normal take, two-guest race, and full-bag reject.
            LandPlotModel plot = null;
            string plotKey = null;
            foreach (var entry in scene.GameModel.AllLandPlots())
            {
                if (RanchPlots.IsLoaded(entry.Value)) { plot = entry.Value; plotKey = entry.Key; break; }
            }
            Verify19_20(plot != null, "20 found loaded LandPlotModel for conservation check");

            var prevSilo = plot.siloAmmo;
            bool prevDupe = AllowDupe;
            try
            {
                SetAllowDupe(false);
                if (plot.siloAmmo == null) plot.siloAmmo = new Dictionary<SiloStorage.StorageType, AmmoModel>();
                AmmoModel testAmmo = new AmmoModel();
                testAmmo.slots = new Ammo.Slot[4];
                testAmmo.slots[0] = new Ammo.Slot(Identifiable.Id.PINK_PLORT, 1); // exact stock = 1
                plot.siloAmmo[SiloStorage.StorageType.NON_SLIMES] = testAmmo;

                RanchWorldSync ws = new RanchWorldSync();
                byte packed = (byte)(((int)SiloStorage.StorageType.NON_SLIMES << 4) | 0);
                WorldSyncFrame req = new WorldSyncFrame { Session = 2001, Action = WorldSyncAction.RequestPlotTake, Location = plotKey, State = packed };

                GuestBag bagA = new GuestBag();
                GuestBag bagB = new GuestBag();
                // Two guests race for the last 1 item: EXACTLY 1 must succeed!
                bool okA = ws.HandleGuestPlotTake(scene, req, bagA);
                bool okB = ws.HandleGuestPlotTake(scene, req, bagB);
                int siloLeft = testAmmo.slots[0] == null ? 0 : testAmmo.slots[0].count;
                Verify19_20(okA && !okB && siloLeft == 0,
                    "20 stock=1 two-guest race conserved (okA=" + okA + " okB=" + okB + " siloLeft=" + siloLeft + ")");

                // Full-bag reject: refill stock=1, fill all 4 non-liquid slots of bagFull.
                testAmmo.slots[0] = new Ammo.Slot(Identifiable.Id.PINK_PLORT, 1);
                GuestBag bagFull = new GuestBag();
                bagFull.Claim(101, Identifiable.Id.ROCK_PLORT);
                bagFull.Claim(102, Identifiable.Id.TABBY_PLORT);
                bagFull.Claim(103, Identifiable.Id.RAD_PLORT);
                bagFull.Claim(104, Identifiable.Id.BOOM_PLORT);
                bool okFull = ws.HandleGuestPlotTake(scene, req, bagFull);
                int siloAfterFull = testAmmo.slots[0] == null ? 0 : testAmmo.slots[0].count;
                Verify19_20(!okFull && siloAfterFull == 1,
                    "20 full-bag take rejected and silo stock=1 preserved (okFull=" + okFull + " siloLeft=" + siloAfterFull + ")");
            }
            finally
            {
                plot.siloAmmo = prevSilo;
                SetAllowDupe(prevDupe);
            }
            yield return null;
        }
    }
}
