// Offline Special Quests probe (Ogden / Mochi / Viktor), compiled only with -PairTest.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;
using Job = ExchangeDirector.OfferType;
using Progress = ProgressDirector.ProgressType;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeSpecialQuest08(SceneContext scene)
        {
            IEnumerator checks = RanchSession.TestSpecialQuest08(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[SQ08] single-process special quests via real RancherProgressAwarder + anti-rollback + general intact");
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifySQ(bool result, string label)
        {
            if (!result) throw new Exception("[SQ08] " + label);
            Debug.Log("[SQ08] OK " + label);
        }

        private static CoopFrame MakeSQDeliverFrame(ulong session, int region, uint seq, Job offerType, Identifiable.Id item, int expectedStage)
        {
            SpecialQuestActionPayload payload = new SpecialQuestActionPayload
            {
                OfferType = (byte)offerType,
                Op = SpecialQuestActionPayload.OpDeliver,
                IdentCode = (int)item,
                ExpectedStage = expectedStage
            };
            return new CoopFrame
            {
                Action = CoopAction.SpecialQuestAction,
                Session = session,
                Region = region,
                Sequence = seq,
                Data = payload.Encode()
            };
        }

        internal static IEnumerator TestSpecialQuest08(SceneContext scene)
        {
            Debug.Log("[SQ08] starting single-process probe (real RancherProgressAwarder, remote OpDeliver rejected)");
            List<byte[]> wire = new List<byte[]>();
            RanchSession host = EcoSession(scene, true, wire.Add);
            WorldModel world = scene.GameModel.GetWorldModel();
            ProgressDirector progress = scene.ProgressDirector;

            // Preserve a general offer to verify normal exchange is unaffected.
            ExchangeDirector.Offer generalBefore = new ExchangeDirector.Offer(
                "m.offer.sq08_general_check",
                "thora",
                double.PositiveInfinity,
                double.NegativeInfinity,
                new List<ExchangeDirector.RequestedItemEntry>
                {
                    new ExchangeDirector.RequestedItemEntry(Identifiable.Id.POGO_FRUIT, 2, 0)
                },
                new List<ExchangeDirector.ItemEntry>());
            world.currOffers[Job.GENERAL] = generalBefore;

            Job[] jobs = new[] { Job.OGDEN, Job.MOCHI, Job.VIKTOR };
            Identifiable.Id[] items = new[] { Identifiable.Id.KOOKADOBA_FRUIT, Identifiable.Id.QUICKSILVER_PLORT, Identifiable.Id.GLITCH_BUG_REPORT };
            Progress[] stageTypes = new[] { Progress.OGDEN_REWARDS, Progress.MOCHI_REWARDS, Progress.VIKTOR_REWARDS };
            string[] ranchers = new[] { "ogden", "mochi", "viktor" };

            RancherProgressAwarder[] sceneAwarders = UnityEngine.Object.FindObjectsOfType<RancherProgressAwarder>();
            ExchangeAcceptor[] sceneAcceptors = UnityEngine.Object.FindObjectsOfType<ExchangeAcceptor>();
            Debug.Log("[SQ08] loaded sceneAcceptors=" + sceneAcceptors.Length + " sceneAwarders=" + sceneAwarders.Length);

            List<GameObject> cleanup = new List<GameObject>();
            GameObject fxStub = new GameObject("SRMP_SQ08_FXStub");
            cleanup.Add(fxStub);

            try
            {
                // Seed each of the 3 NPC lines 1 item short of completion (count=2, progress=1).
                for (int i = 0; i < jobs.Length; i++)
                {
                    world.currOffers[jobs[i]] = new ExchangeDirector.Offer(
                        "m.offer.sq08_" + ranchers[i],
                        ranchers[i],
                        double.PositiveInfinity,
                        double.NegativeInfinity,
                        new List<ExchangeDirector.RequestedItemEntry>
                        {
                            new ExchangeDirector.RequestedItemEntry(items[i], 2, 1)
                        },
                        new List<ExchangeDirector.ItemEntry>());
                }

                uint seq = 1;
                for (int i = 0; i < jobs.Length; i++)
                {
                    int stageBefore = progress.GetProgress(stageTypes[i]);

                    // 1. Remote OpDeliver AND OpStart must be strictly rejected and must NOT deduct GuestBag or alter progress.
                    host.bags[2].Claim(200 + i, items[i]);
                    int bagBefore = host.bags[2].Snapshot(45).Where(x => x.Species == (short)items[i]).Sum(x => x.Count);
                    CoopFrame remoteDeliver = MakeSQDeliverFrame(45, host.lastRegion, seq++, jobs[i], items[i], stageBefore);
                    VerifySQ(!host.ReceiveSpecialQuestAction(scene, 2, remoteDeliver), "remote OpDeliver rejected for " + ranchers[i]);
                    CoopFrame remoteStart = new CoopFrame
                    {
                        Action = CoopAction.SpecialQuestAction,
                        Session = 45,
                        Region = host.lastRegion,
                        Sequence = seq++,
                        Data = new SpecialQuestActionPayload
                        {
                            OfferType = (byte)jobs[i],
                            Op = SpecialQuestActionPayload.OpStart,
                            IdentCode = 0,
                            ExpectedStage = stageBefore
                        }.Encode()
                    };
                    VerifySQ(!host.ReceiveSpecialQuestAction(scene, 2, remoteStart), "remote OpStart rejected for " + ranchers[i]);
                    int bagAfter = host.bags[2].Snapshot(45).Where(x => x.Species == (short)items[i]).Sum(x => x.Count);
                    VerifySQ(bagAfter == bagBefore, "GuestBag untouched after rejected remote actions for " + ranchers[i]);
                    VerifySQ(world.currOffers[jobs[i]].requests[0].progress == 1, ranchers[i] + " progress untouched by remote actions");

                    // 2. Use real RancherProgressAwarder (prefer loaded scene instance, else attach vanilla component).
                    RancherProgressAwarder awarder = sceneAwarders.FirstOrDefault(a => a != null && a.offerType == jobs[i]);
                    if (awarder == null)
                    {
                        GameObject go = new GameObject("SRMP_SQ08_Awarder_" + ranchers[i]);
                        cleanup.Add(go);
                        awarder = go.AddComponent<RancherProgressAwarder>();
                        awarder.offerType = jobs[i];
                        awarder.progressType = stageTypes[i];
                        awarder.awardAt = go.transform;
                        awarder.awardFX = fxStub;
                        Debug.Log("[SQ08] using vanilla RancherProgressAwarder component for " + ranchers[i] + " (no loaded scene awarder in starting zone)");
                    }

                    // 3. Deliver final item via real ExchangeDirector.TryAccept -> real RancherProgressAwarder.DoAward().
                    ExchangeDirector.Awarder[] awarders = new ExchangeDirector.Awarder[] { awarder };
                    VerifySQ(scene.ExchangeDirector.TryAccept(jobs[i], items[i], awarders), "host TryAccept final item for " + ranchers[i]);
                    VerifySQ(progress.GetProgress(stageTypes[i]) == stageBefore + 1,
                        ranchers[i] + " progress naturally advanced " + stageBefore + " -> " + (stageBefore + 1));
                    VerifySQ(!world.currOffers.ContainsKey(jobs[i]),
                        ranchers[i] + " offer naturally cleared by RewardsDidSpawn");

                    // 4. Duplicate delivery after completion -> rejected, progress unchanged (no second award).
                    VerifySQ(!scene.ExchangeDirector.TryAccept(jobs[i], items[i], awarders), "duplicate TryAccept rejected for " + ranchers[i]);
                    VerifySQ(progress.GetProgress(stageTypes[i]) == stageBefore + 1,
                        ranchers[i] + " no second award on duplicate delivery");
                }

                // 5. Snapshot roundtrip & anti-rollback using the NATURALLY advanced progress (no manual SetProgress).
                int ogdenNow = progress.GetProgress(Progress.OGDEN_REWARDS);
                int mochiNow = progress.GetProgress(Progress.MOCHI_REWARDS);
                int viktorNow = progress.GetProgress(Progress.VIKTOR_REWARDS);
                VerifySQ(ogdenNow >= 1 && mochiNow >= 1 && viktorNow >= 1, "all 3 NPC stages naturally >= 1");

                SpecialQuestStatePayload snapshot = BuildSpecialQuestState(scene);
                byte[] encoded = snapshot.Encode();
                VerifySQ(encoded != null, "state snapshot encoded");
                SpecialQuestStatePayload decoded;
                VerifySQ(SpecialQuestStatePayload.TryDecode(encoded, out decoded), "state snapshot decoded");
                VerifySQ(decoded.OgdenProgress == ogdenNow && decoded.MochiProgress == mochiNow && decoded.ViktorProgress == viktorNow,
                    "decoded naturally advanced stages match host");

                host.ReceiveSpecialQuestState(scene, new CoopFrame { Action = CoopAction.SpecialQuestState, Session = 45, Sequence = 10, Data = encoded });
                SpecialQuestStatePayload stale = new SpecialQuestStatePayload { OgdenProgress = 0, MochiProgress = 0, ViktorProgress = 0 };
                host.ReceiveSpecialQuestState(scene, new CoopFrame { Action = CoopAction.SpecialQuestState, Session = 45, Sequence = 9, Data = stale.Encode() });
                VerifySQ(progress.GetProgress(Progress.OGDEN_REWARDS) == ogdenNow, "stale SpecialQuestState ignored (no rollback)");

                // 6. Normal daily exchange offer is intact.
                VerifySQ(world.currOffers.ContainsKey(Job.GENERAL) && world.currOffers[Job.GENERAL].offerId == "m.offer.sq08_general_check",
                    "normal daily exchange offer intact");
            }
            finally
            {
                for (int i = 0; i < cleanup.Count; i++)
                    if (cleanup[i] != null) UnityEngine.Object.Destroy(cleanup[i]);
            }

            yield break;
        }
    }
}
