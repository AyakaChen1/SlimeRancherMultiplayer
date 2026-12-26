// Offline Extractor E2E test, compiled only with -PairTest and run using disposable profiles.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeExtractorE2E(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[EXT-E2E] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(System.Net.IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestExtractorE2E(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[EXT-E2E] extractor interact, reject immature, replay guard, exact drops, final destroy");
        }
    }

    internal sealed partial class RanchSession
    {
        private static readonly FieldInfo ProbePendingDestroyField = AccessTools.Field(typeof(Extractor), "isPendingDestroy");
        private static Extractor probeTargetExtractor;
        private static int probeSpawnedCount;

        private static void OnProbeExtractorSpawnItem(Extractor __instance)
        {
            if (probeTargetExtractor != null && __instance == probeTargetExtractor)
                probeSpawnedCount++;
        }

        private static void VerifyExt(bool result, string label)
        {
            if (!result) throw new Exception("[EXT-E2E] " + label);
            Debug.Log("[EXT-E2E] OK " + label);
        }

        private static void LogExtState(string tag, SceneContext scene, GadgetSiteModel site, ExtractorModel model, int spawnedCount, int expectedBatch)
        {
            bool pendingDestroy = false;
            if (model != null && model.transform != null && ProbePendingDestroyField != null)
            {
                Extractor comp = model.transform.GetComponent<Extractor>();
                if (comp != null) pendingDestroy = (bool)ProbePendingDestroyField.GetValue(comp);
            }
            double worldTime = (scene != null && scene.TimeDirector != null) ? scene.TimeDirector.WorldTime() : -1.0;
            Debug.Log("[EXT-E2E] DIAG " + tag +
                " siteNull=" + (site == null) +
                " attachedNull=" + (model == null) +
                " cyclesRemaining=" + (model == null ? -1 : model.cyclesRemaining) +
                " queuedToProduce=" + (model == null ? -1 : model.queuedToProduce) +
                " cycleEndTime=" + (model == null ? -1.0 : model.cycleEndTime) +
                " nextProduceTime=" + (model == null ? -1.0 : model.nextProduceTime) +
                " worldTime=" + worldTime +
                " pendingDestroy=" + pendingDestroy +
                " spawnedCount=" + spawnedCount +
                " expectedBatch=" + expectedBatch +
                " timeScale=" + Time.timeScale);
        }

        private static KeyValuePair<string, GadgetSiteModel> FindOrPlaceExtractorSite(SceneContext scene, Gadget.Id device)
        {
            GadgetDefinition def = GameContext.Instance.LookupDirector.GetGadgetDefinition(device);
            foreach (KeyValuePair<string, GadgetSiteModel> entry in scene.GameModel.AllGadgetSites().OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (entry.Value == null || entry.Value.transform == null || !entry.Value.transform.gameObject.activeInHierarchy) continue;
                if (entry.Value.attached != null) continue;
                GadgetSite siteComp = entry.Value.transform.GetComponent<GadgetSite>();
                if (siteComp != null && scene.GadgetDirector.CanPlaceGadget(siteComp, device))
                {
                    scene.GameModel.InstantiateGadget(def.prefab, entry.Value);
                    return entry;
                }
            }
            return new KeyValuePair<string, GadgetSiteModel>(null, null);
        }

        internal static IEnumerator TestExtractorE2E(SceneContext scene, bool host, Action<byte[]> send, System.Net.Sockets.UdpClient socket)
        {
            const Gadget.Id device = Gadget.Id.EXTRACTOR_PUMP_NOVICE;
            RanchSession test = EcoSession(scene, host, send);
            string siteId = null;
            int step = 0;
            bool done = false;
            bool sawHarvesting = false;
            bool hostFinalized = false;
            bool guestConfirmed = false;
            bool midReplayChecked = false;
            bool immatureReplayChecked = false;
            int expectedBatch = 0;
            uint immatureSeq = 0;
            Vector3 hostSitePos = Vector3.zero;
            byte[] immaturePacket = null;
            byte[] capturedInteractPacket = null;
            float nextPing = 0f;
            float nextHostSync = 0f;
            float nextDiag = 0f;
            float timeout = Time.realtimeSinceStartup + 55f;
            Harmony probeHarmony = null;

            try
            {
                if (host)
                {
                    KeyValuePair<string, GadgetSiteModel> placed = FindOrPlaceExtractorSite(scene, device);
                    VerifyExt(!string.IsNullOrEmpty(placed.Key) && placed.Value.attached is ExtractorModel, "host placed novice pump");
                    siteId = placed.Key;
                    hostSitePos = placed.Value.transform.position + Vector3.forward;
                    ExtractorModel placedModel = (ExtractorModel)placed.Value.attached;
                    probeTargetExtractor = placedModel.transform != null ? placedModel.transform.GetComponent<Extractor>() : null;
                    probeSpawnedCount = 0;
                    probeHarmony = new Harmony("srmp.probe.extractor");
                    MethodInfo spawnMethod = AccessTools.Method(typeof(Extractor), "SpawnItem");
                    if (spawnMethod != null)
                        probeHarmony.Patch(spawnMethod, postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "OnProbeExtractorSpawnItem")));

                    test.MoveBuyer(hostSitePos);
                    yield return null;
                    if (probeTargetExtractor == null && placedModel.transform != null)
                        probeTargetExtractor = placedModel.transform.GetComponent<Extractor>();
                }

                while (!done && Time.realtimeSinceStartup < timeout)
                {
                    float now = Time.realtimeSinceStartup;
                    if (host && !string.IsNullOrEmpty(siteId))
                        test.MoveBuyer(hostSitePos);
                    while (socket.Available > 0)
                    {
                        System.Net.IPEndPoint remote = null;
                        byte[] packet;
                        try { packet = socket.Receive(ref remote); }
                        catch (System.Net.Sockets.SocketException) { continue; }

                        if (host && packet[0] == 246)
                        {
                            byte[] name = Encoding.UTF8.GetBytes(siteId);
                            byte[] reply = new byte[name.Length + 1];
                            reply[0] = 247;
                            Buffer.BlockCopy(name, 0, reply, 1, name.Length);
                            send(reply);
                            test.SendExtractors(scene, true, null);
                            continue;
                        }
                        if (!host && packet[0] == 247)
                        {
                            if (string.IsNullOrEmpty(siteId))
                                siteId = Encoding.UTF8.GetString(packet, 1, packet.Length - 1);
                            GadgetSiteModel site;
                            if (scene.GameModel.AllGadgetSites().TryGetValue(siteId, out site) && site != null && site.attached == null)
                            {
                                GadgetDefinition def = GameContext.Instance.LookupDirector.GetGadgetDefinition(device);
                                scene.GameModel.InstantiateGadget(def.prefab, site);
                            }
                            continue;
                        }
                        if (host && packet[0] == 248)
                        {
                            // In vanilla Extractor.StartNewCycleOrDestroy(), cyclesRemaining is decremented BEFORE the cycle runs.
                            // So cyclesRemaining == 0 is the true final cycle that triggers AnimAndDestroy() when queuedToProduce reaches 0.
                            ExtractorModel model = scene.GameModel.AllGadgetSites()[siteId].attached as ExtractorModel;
                            model.cyclesRemaining = 0;
                            model.queuedToProduce = 0;
                            model.cycleEndTime = scene.TimeDirector.WorldTime() - 10.0;
                            probeSpawnedCount = 0;
                            LogExtState("host-ready-final", scene, scene.GameModel.AllGadgetSites()[siteId], model, probeSpawnedCount, expectedBatch);

                            // Replay the previously received immature packet AFTER the extractor becomes ready.
                            // Because sequence was recorded prior to readiness checks, it must still be rejected with no harvest.
                            if (immaturePacket != null && !immatureReplayChecked)
                            {
                                immatureReplayChecked = true;
                                test.transport.ProbePacket(immaturePacket);
                                VerifyExt(model.queuedToProduce == 0 && !double.IsPositiveInfinity(model.cycleEndTime) && probeSpawnedCount == 0,
                                    "host rejected replayed immature packet after extractor became ready");
                            }

                            test.SendExtractors(scene, true, null);
                            send(new byte[] { 249 });
                            continue;
                        }
                        if (!host && packet[0] == 249 && step == 1)
                        {
                            step = 2;
                            continue;
                        }
                        if (!host && packet[0] == 250)
                        {
                            hostFinalized = true;
                            continue;
                        }
                        if (host && packet[0] == 251)
                        {
                            guestConfirmed = true;
                            continue;
                        }
                        if (host && packet[0] == CoopFrame.Kind)
                        {
                            test.MoveBuyer(hostSitePos);
                            CoopAction action = (CoopAction)packet[1];
                            if (action == CoopAction.ExtractorInteract)
                            {
                                if (immaturePacket == null && !immatureReplayChecked)
                                {
                                    // First packet arrives while extractor is immature.
                                    ExtractorModel modelNow = scene.GameModel.AllGadgetSites()[siteId].attached as ExtractorModel;
                                    if (modelNow != null && modelNow.cycleEndTime > scene.TimeDirector.WorldTime())
                                    {
                                        immaturePacket = packet;
                                        CoopFrame decodedImmature;
                                        VerifyExt(CoopFrame.TryDecode(packet, true, out decodedImmature) && decodedImmature.Sequence != 0,
                                            "decoded immature ExtractorInteract packet");
                                        immatureSeq = decodedImmature.Sequence;
                                        VerifyExt(GuestSpawns.Present(test.avatars[2], Time.realtimeSinceStartup),
                                            "guest avatar present before immature interact");
                                        test.transport.ProbePacket(packet);
                                        uint recordedImmatureSeq;
                                        VerifyExt(test.lastExtractorInteractSeq.TryGetValue(2, out recordedImmatureSeq) && recordedImmatureSeq == immatureSeq,
                                            "host recorded immature interact sequence: expected=" + immatureSeq + " actual=" + recordedImmatureSeq);
                                        VerifyExt(modelNow.queuedToProduce == 0 && !double.IsPositiveInfinity(modelNow.cycleEndTime),
                                            "host rejected immature interact packet");
                                        continue;
                                    }
                                }

                                if (capturedInteractPacket == null)
                                {
                                    capturedInteractPacket = packet;
                                    // Replay the exact same packet twice immediately to verify sequence/state idempotency.
                                    test.transport.ProbePacket(packet);
                                    test.transport.ProbePacket(packet);
                                    ExtractorModel modelAfter = scene.GameModel.AllGadgetSites()[siteId].attached as ExtractorModel;
                                    if (modelAfter != null)
                                    {
                                        expectedBatch = modelAfter.queuedToProduce;
                                        VerifyExt(expectedBatch > 0, "host accepted ready interact expectedBatch=" + expectedBatch);
                                    }
                                }
                                else
                                {
                                    test.transport.ProbePacket(packet);
                                }
                            }
                            continue;
                        }
                        if (!host && packet[0] == CoopFrame.Kind)
                        {
                            test.transport.ProbePacket(packet);
                            continue;
                        }
                    }

                    if (!host && string.IsNullOrEmpty(siteId) && now >= nextPing)
                    {
                        send(new byte[] { 246 });
                        nextPing = now + 0.3f;
                    }
                    else if (!host && !string.IsNullOrEmpty(siteId))
                    {
                        GadgetSiteModel site;
                        if (scene.GameModel.AllGadgetSites().TryGetValue(siteId, out site) && site != null)
                        {
                            ExtractorModel model = site.attached as ExtractorModel;
                            Extractor comp = (model != null && model.transform != null) ? model.transform.GetComponent<Extractor>() : null;
                            if (comp != null && step == 0 && model.cycleEndTime > scene.TimeDirector.WorldTime())
                            {
                                // Step 0: Calling real OnInteract while NOT ready must be rejected by host.
                                comp.OnInteract();
                                VerifyExt(model.queuedToProduce == 0, "guest immature OnInteract does not start local harvest");
                                send(new byte[] { 248 });
                                step = 1;
                            }
                            else if (comp != null && step == 2 && model.cycleEndTime <= scene.TimeDirector.WorldTime())
                            {
                                // Step 2: Ready! Call real guest OnInteract (must send ExtractorInteract, NOT produce locally).
                                comp.OnInteract();
                                VerifyExt(model.queuedToProduce == 0, "guest waits for host on ready OnInteract");
                                step = 3;
                            }
                            else if (step == 3 && model != null && (model.queuedToProduce > 0 || double.IsPositiveInfinity(model.cycleEndTime)))
                            {
                                if (!sawHarvesting)
                                {
                                    sawHarvesting = true;
                                    VerifyExt(true, "guest observed host-authorized harvest state");
                                }
                            }

                            if (step == 3 && sawHarvesting && hostFinalized)
                            {
                                bool finalGuestState = model == null || (model.cyclesRemaining == 0 && model.queuedToProduce == 0 && double.IsPositiveInfinity(model.cycleEndTime));
                                LogExtState("guest-final", scene, site, model, 0, 0);
                                VerifyExt(finalGuestState, "guest observed final cycle completion state");
                                for (int i = 0; i < 3; i++) send(new byte[] { 251 });
                                done = true;
                            }
                        }
                    }

                    if (host && capturedInteractPacket != null && !hostFinalized)
                    {
                        GadgetSiteModel site = scene.GameModel.AllGadgetSites()[siteId];
                        ExtractorModel model = site.attached as ExtractorModel;

                        if (model != null && !midReplayChecked && (model.queuedToProduce > 0 || double.IsPositiveInfinity(model.cycleEndTime)))
                        {
                            midReplayChecked = true;
                            int queuedBefore = model.queuedToProduce;
                            test.transport.ProbePacket(capturedInteractPacket);
                            VerifyExt(model.queuedToProduce == queuedBefore, "host rejected replay during harvest");
                        }

                        if (now >= nextHostSync)
                        {
                            test.SendExtractors(scene, true, null);
                            nextHostSync = now + 0.25f;
                        }
                        if (now >= nextDiag)
                        {
                            LogExtState("host-poll", scene, site, model, probeSpawnedCount, expectedBatch);
                            nextDiag = now + 2f;
                        }

                        bool pendingDestroy = false;
                        if (model != null && model.transform != null && ProbePendingDestroyField != null)
                        {
                            Extractor comp = model.transform.GetComponent<Extractor>();
                            if (comp != null) pendingDestroy = (bool)ProbePendingDestroyField.GetValue(comp);
                        }

                        bool cleared = model == null || pendingDestroy;
                        if (cleared)
                        {
                            LogExtState("host-cleared", scene, site, model, probeSpawnedCount, expectedBatch);
                            VerifyExt(probeSpawnedCount == expectedBatch && expectedBatch > 0,
                                "host spawned exact batch count: spawned=" + probeSpawnedCount + " expected=" + expectedBatch);
                            test.SendExtractors(scene, true, null);
                            hostFinalized = true;
                            for (int i = 0; i < 3; i++) send(new byte[] { 250 });
                        }
                    }

                    if (host && hostFinalized && guestConfirmed)
                        done = true;

                    yield return null;
                }

                if (!done && !string.IsNullOrEmpty(siteId))
                {
                    GadgetSiteModel site;
                    scene.GameModel.AllGadgetSites().TryGetValue(siteId, out site);
                    ExtractorModel model = site == null ? null : site.attached as ExtractorModel;
                    LogExtState(host ? "host-timeout" : "guest-timeout", scene, site, model, probeSpawnedCount, expectedBatch);
                }
                VerifyExt(done, "extractor E2E finished before timeout");
            }
            finally
            {
                probeTargetExtractor = null;
                if (probeHarmony != null)
                    probeHarmony.UnpatchAll("srmp.probe.extractor");
            }
        }
    }
}
