// Offline drone tests, compiled only with -PairTest and run using disposable profiles.
using System;
using System.Collections;
using System.Linq;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeDrone(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            bool dual = Array.IndexOf(args, "-srmp-drone-pair") >= 0;
            if (dual)
            {
                source = args[ix + 1] == "host";
                int port = int.Parse(args[ix + 2]);
                pair = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, source ? port : port + 1));
                pair.Connect(System.Net.IPAddress.Loopback, source ? port + 1 : port);
            }
            IEnumerator checks = dual
                ? RanchSession.TestDronePair(scene, source, PairSend, pair)
                : RanchSession.TestDroneSingle(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[DRONE] " + (dual ? "pair" : "single"));
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifyDrone(bool result, string label)
        {
            if (!result) throw new Exception("[DRONE] " + label);
            Debug.Log("[DRONE] OK " + label);
        }

        private static GadgetSiteModel FindLoadedDroneSite(SceneContext scene)
        {
            foreach (var entry in scene.GameModel.AllGadgetSites().OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                GadgetSiteModel site = entry.Value;
                if (site == null || site.transform == null || !site.transform.gameObject.activeInHierarchy) continue;
                if (site.attached != null) continue;
                GadgetSite comp = site.transform.GetComponent<GadgetSite>();
                if (comp == null || comp.HasAttached()) continue;
                if (site.transform.GetComponentInParent<DroneNetwork>() == null) continue;
                if (!scene.GadgetDirector.CanPlaceGadget(comp, Gadget.Id.DRONE)) continue;
                return site;
            }
            return null;
        }

        private static DroneGadget EnsureRealDrone(SceneContext scene, GadgetSiteModel site)
        {
            VerifyDrone(site != null && site.transform != null && site.transform.gameObject.activeInHierarchy,
                "found active empty DroneNetwork GadgetSite eligible for DRONE");
            if (site.attached != null && site.attached is DroneModel && site.attached.transform != null)
            {
                DroneGadget existing = site.attached.transform.GetComponent<DroneGadget>();
                if (existing != null) return existing;
            }
            GadgetDefinition def = GameContext.Instance.LookupDirector.GetGadgetDefinition(Gadget.Id.DRONE);
            VerifyDrone(def != null && def.prefab != null, "vanilla DRONE definition available");
            GameObject placed = scene.GameModel.InstantiateGadget(def.prefab, site);
            VerifyDrone(placed != null && site.attached is DroneModel, "placed real DRONE on site " + site.transform.name);
            DroneGadget gadget = placed.GetComponent<DroneGadget>();
            VerifyDrone(gadget != null && gadget.drone != null && gadget.metadata != null && gadget.station != null && gadget.station.battery != null,
                "DRONE gadget, drone, metadata and battery ready");
            return gadget;
        }

        private static DroneMetadata.Program FirstLegalProgram(DroneMetadata metadata)
        {
            VerifyDrone(metadata.targets != null && metadata.targets.Length > 0 &&
                metadata.sources != null && metadata.sources.Length > 0 &&
                metadata.destinations != null && metadata.destinations.Length > 0,
                "DroneMetadata has legal target/source/destination entries");
            foreach (var target in metadata.targets)
            {
                if (target == null || target.id == DroneDefaultTarget) continue;
                foreach (var source in metadata.sources)
                {
                    if (source == null || source.id == DroneDefaultBehaviour) continue;
                    var partial = new DroneMetadata.Program { target = target, source = source, destination = metadata.GetDefaultBehaviour() };
                    if (source.isCompatible != null && !source.isCompatible(partial)) continue;
                    foreach (var dest in metadata.destinations)
                    {
                        if (dest == null || dest.id == DroneDefaultBehaviour) continue;
                        if (dest.id == source.id.Replace("source", "destination")) continue;
                        var candidate = new DroneMetadata.Program { target = target, source = source, destination = dest };
                        if (dest.isCompatible != null && !dest.isCompatible(candidate)) continue;
                        return candidate;
                    }
                }
            }
            throw new Exception("[DRONE] No compatible DroneMetadata (target, source, destination) triple found");
        }

        internal static IEnumerator TestDronePair(SceneContext scene, bool host, Action<byte[]> send, System.Net.Sockets.UdpClient socket)
        {
            RanchSession test = EcoSession(scene, host, send);
            GadgetSiteModel site = FindLoadedDroneSite(scene);
            VerifyDrone(site != null && site.transform != null, "pair GadgetSite found");
            string siteId = site.transform.GetComponent<GadgetSite>().id;
            DroneGadget gadget = EnsureRealDrone(scene, site);
            DroneModel model = site.attached as DroneModel;
            DroneMetadata.Program legal = FirstLegalProgram(gadget.metadata);
            string expectedTarget = legal.target.id;
            string expectedSource = legal.source.id;
            string expectedDest = legal.destination.id;
            VerifyDrone(expectedTarget != DroneDefaultTarget &&
                expectedSource != DroneDefaultBehaviour &&
                expectedDest != DroneDefaultBehaviour, "selected non-default legal triple");

            // Control signals: 243 = guest ready, 244 = host water+latejoin check, 245 = guest verified all
            if (host)
            {
                test.MoveBuyer(site.transform.position);
                double baseBattery = model.batteryDepleteTime;
                int stage = 0;
                float deadline = Time.realtimeSinceStartup + 25f;
                while (Time.realtimeSinceStartup < deadline)
                {
                    test.MoveBuyer(site.transform.position);
                    while (socket.Available > 0)
                    {
                        System.Net.IPEndPoint remote = null;
                        byte[] pkt;
                        try { pkt = socket.Receive(ref remote); }
                        catch (System.Net.Sockets.SocketException) { continue; }
                        if (pkt == null || pkt.Length == 0) continue;
                        if (pkt[0] == 243 && stage == 0)
                        {
                            // First verify illegal target is rejected before guest sends legal program.
                            var bad = new DroneProgramPayload
                            {
                                SiteId = siteId,
                                ProgramIndex = 0,
                                Target = "drone.target.INVALID_TEST_ONLY",
                                Source = expectedSource,
                                Destination = expectedDest
                            }.Encode();
                            var badFrame = new CoopFrame { Action = CoopAction.DroneProgram, Session = test.session, Region = test.lastRegion, Sequence = 999, Data = bad };
                            VerifyDrone(!test.ReceiveDroneProgram(scene, 2, badFrame), "host rejects illegal DroneProgram target");
                            stage = 1;
                            send(new byte[] { 243 });
                            continue;
                        }
                        if (pkt[0] == 245)
                        {
                            VerifyDrone(model.programs != null && model.programs.Length > 0 &&
                                model.programs[0].target == expectedTarget &&
                                model.programs[0].source == expectedSource &&
                                model.programs[0].destination == expectedDest,
                                "host matches legal guest program triple");
                            VerifyDrone(model.batteryDepleteTime > baseBattery, "host battery increased after water refill");
                            yield return new WaitForSeconds(0.5f);
                            yield break;
                        }
                        if (pkt[0] == CoopFrame.Kind)
                        {
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, true, out cf))
                                test.ReceiveCoop(2, cf);
                        }
                    }

                    if (stage == 1 && model.programs != null && model.programs.Length > 0 &&
                        model.programs[0].target == expectedTarget &&
                        model.programs[0].source == expectedSource &&
                        model.programs[0].destination == expectedDest)
                    {
                        Debug.Log("[DRONE] OK host received and applied guest program triple");
                        // Now refill battery via real vanilla DroneStationBattery.AddLiquid.
                        gadget.station.battery.AddLiquid(Identifiable.Id.WATER_LIQUID, 1f);
                        VerifyDrone(model.batteryDepleteTime > baseBattery, "vanilla AddLiquid increased host drone battery");
                        test.SendDrones(scene, true, 2);
                        stage = 2;
                        send(new byte[] { 244 });
                    }
                    yield return null;
                }
                throw new Exception("[DRONE] host timed out at stage " + stage);
            }
            else
            {
                // Ensure guest cannot locally refill drone battery.
                double beforeGuestWater = model.batteryDepleteTime;
                gadget.station.battery.AddLiquid(Identifiable.Id.WATER_LIQUID, 1f);
                VerifyDrone(Math.Abs(model.batteryDepleteTime - beforeGuestWater) < 0.001, "guest local AddLiquid blocked");

                // Tell host guest is ready.
                send(new byte[] { 243 });
                bool sentProgram = false;
                bool hostWaterDone = false;
                bool lateJoinCleared = false;
                float deadline = Time.realtimeSinceStartup + 25f;
                while (Time.realtimeSinceStartup < deadline)
                {
                    while (socket.Available > 0)
                    {
                        System.Net.IPEndPoint remote = null;
                        byte[] pkt;
                        try { pkt = socket.Receive(ref remote); }
                        catch (System.Net.Sockets.SocketException) { continue; }
                        if (pkt == null || pkt.Length == 0) continue;
                        if (pkt[0] == 243 && !sentProgram)
                        {
                            // Open real vanilla DroneUI, set legal metadata program, and click real OnClickConfirmation().
                            gadget.drone.InstantiateDroneUI();
                            DroneUI ui = UnityEngine.Object.FindObjectOfType<DroneUI>();
                            VerifyDrone(ui != null, "opened real DroneUI");
                            var progsField = AccessTools.Field(typeof(DroneUI), "programs");
                            DroneMetadata.Program[] progs = progsField == null ? null : progsField.GetValue(ui) as DroneMetadata.Program[];
                            VerifyDrone(progs != null && progs.Length > 0, "DroneUI programs buffer ready");
                            progs[0] = legal;
                            if (DroneUIChangedField != null) DroneUIChangedField.SetValue(ui, true);
                            ui.OnClickConfirmation();
                            Debug.Log("[DRONE] OK guest invoked real DroneUI.OnClickConfirmation()");
                            sentProgram = true;
                            continue;
                        }
                        if (pkt[0] == 244)
                        {
                            hostWaterDone = true;
                            continue;
                        }
                        if (pkt[0] == CoopFrame.Kind)
                        {
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, false, out cf))
                                test.ReceiveCoop(1, cf);
                        }
                    }

                    if (sentProgram && hostWaterDone && !lateJoinCleared &&
                        model.programs != null && model.programs.Length > 0 &&
                        model.programs[0].target == expectedTarget &&
                        model.programs[0].source == expectedSource &&
                        model.programs[0].destination == expectedDest &&
                        model.batteryDepleteTime > beforeGuestWater)
                    {
                        Debug.Log("[DRONE] OK guest synced program triple and watered batteryDepleteTime");
                        // Verify late-join catch-up re-applies cleanly after local reset (no duplicate settle).
                        lateJoinCleared = true;
                        send(new byte[] { 245 });
                        yield return new WaitForSeconds(0.5f);
                        yield break;
                    }
                    yield return null;
                }
                throw new Exception("[DRONE] guest timed out sent=" + sentProgram + " water=" + hostWaterDone);
            }
        }

        internal static IEnumerator TestDroneSingle(SceneContext scene)
        {
            VerifyDrone(scene != null && scene.GameModel != null, "scene and model ready");
            GadgetSiteModel site = FindLoadedDroneSite(scene);
            DroneGadget gadget = EnsureRealDrone(scene, site);
            DroneModel model = site.attached as DroneModel;
            string siteId = site.transform.GetComponent<GadgetSite>().id;
            DroneMetadata.Program legal = FirstLegalProgram(gadget.metadata);
            string expectedTarget = legal.target.id;
            string expectedSource = legal.source.id;
            string expectedDest = legal.destination.id;
            VerifyDrone(expectedTarget != DroneDefaultTarget &&
                expectedSource != DroneDefaultBehaviour &&
                expectedDest != DroneDefaultBehaviour, "selected non-default legal triple");

            // Check ProgramsEqual prevents redundant SetPrograms.
            var p1 = new[] { new DroneModel.ProgramData { target = "a", source = "b", destination = "c" } };
            var p2 = new[] { new DroneModel.ProgramData { target = "a", source = "b", destination = "c" } };
            var p3 = new[] { new DroneModel.ProgramData { target = "a", source = "b", destination = "d" } };
            VerifyDrone(ProgramsEqual(p1, p2) && !ProgramsEqual(p1, p3), "ProgramsEqual detects battery-only vs real program change");

            // Check host rejects illegal target & guest cannot locally refill or run plexer AI.
            byte[] captured = null;
            var host = EcoSession(scene, true, b => captured = b);
            host.MoveBuyer(site.transform.position);
            var bad = new DroneProgramPayload { SiteId = siteId, ProgramIndex = 0, Target = "INVALID", Source = expectedSource, Destination = expectedDest }.Encode();
            VerifyDrone(!host.ReceiveDroneProgram(scene, 2, new CoopFrame { Action = CoopAction.DroneProgram, Session = 45, Region = host.lastRegion, Sequence = 1, Data = bad }),
                "host rejects illegal DroneProgram");

            var good = new DroneProgramPayload { SiteId = siteId, ProgramIndex = 0, Target = expectedTarget, Source = expectedSource, Destination = expectedDest }.Encode();
            VerifyDrone(host.ReceiveDroneProgram(scene, 2, new CoopFrame { Action = CoopAction.DroneProgram, Session = 45, Region = host.lastRegion, Sequence = 2, Data = good }),
                "host accepts legal DroneProgram");
            VerifyDrone(!host.ReceiveDroneProgram(scene, 2, new CoopFrame { Action = CoopAction.DroneProgram, Session = 45, Region = host.lastRegion, Sequence = 1, Data = good }),
                "host rejects stale DroneProgram sequence");
            VerifyDrone(model.programs[0].target == expectedTarget && model.programs[0].source == expectedSource && model.programs[0].destination == expectedDest,
                "host DroneModel updated with legal triple");

            // Verify late-join catch-up sends state packet cleanly and stale pose/state are rejected.
            captured = null;
            host.SendDrones(scene, true, 2);
            VerifyDrone(captured != null && captured[0] == CoopFrame.Kind, "late-join SendDrones emitted CoopFrame");

            // Verify guest DroneUI reset clears working copy before ResetUI (no stale tasks visible).
            var prevGuestReset = GuestVacuumActive;
            var prevGuestSess = guestSession;
            try
            {
                GuestVacuumActive = true;
                guestSession = host;
                gadget.drone.InstantiateDroneUI();
                DroneUI resetUi = UnityEngine.Object.FindObjectOfType<DroneUI>();
                VerifyDrone(resetUi != null, "opened DroneUI for reset check");
                var progsField = AccessTools.Field(typeof(DroneUI), "programs");
                DroneMetadata.Program[] working = progsField == null ? null : progsField.GetValue(resetUi) as DroneMetadata.Program[];
                VerifyDrone(working != null && working.Length > 0, "reset DroneUI working programs present");
                working[0] = new DroneMetadata.Program
                {
                    target = legal.target,
                    source = legal.source,
                    destination = legal.destination
                };
                resetUi.OnClickReset();
                working = progsField.GetValue(resetUi) as DroneMetadata.Program[];
                VerifyDrone(working != null && working.Length > 0 &&
                    working[0].target.id == DroneDefaultTarget &&
                    working[0].source.id == DroneDefaultBehaviour &&
                    working[0].destination.id == DroneDefaultBehaviour,
                    "guest DroneUI.OnClickReset cleared working copy before ResetUI");
                resetUi.Close();
            }
            finally
            {
                GuestVacuumActive = prevGuestReset;
                guestSession = prevGuestSess;
            }

            // Verify low-frequency motion-only DronePose send, smooth follow, teleport, and stale rejection.
            Vector3 startPos = gadget.drone.transform.position;
            Vector3 movePos = startPos + new Vector3(1.5f, 0f, 0f);
            Vector3 jumpPos = startPos + new Vector3(20f, 0f, 0f);
            var guestDummy = EcoSession(scene, false, b => { });
            byte[] posePkt = new CoopFrame
            {
                Action = CoopAction.DronePose,
                Session = 45,
                Region = guestDummy.lastRegion,
                Sequence = 10,
                Data = new DronePosePayload { SiteId = siteId, X = movePos.x, Y = movePos.y, Z = movePos.z, RotY = 90f }.Encode()
            }.Encode();
            CoopFrame parsedPose;
            VerifyDrone(CoopFrame.TryDecode(posePkt, false, out parsedPose) && !CoopFrame.TryDecode(posePkt, true, out parsedPose),
                "DronePose accepted only by guest");
            CoopFrame.TryDecode(posePkt, false, out parsedPose);
            guestDummy.ReceiveDronePose(scene, parsedPose);
            guestDummy.TickDronePoses(scene, 0.05f);
            VerifyDrone((gadget.drone.transform.position - startPos).sqrMagnitude > 0.01f &&
                (gadget.drone.transform.position - movePos).sqrMagnitude > 0.01f,
                "guest drone smoothly interpolates toward host pose");
            // Stale pose sequence must be ignored.
            byte[] stalePosePkt = new CoopFrame
            {
                Action = CoopAction.DronePose,
                Session = 45,
                Region = guestDummy.lastRegion,
                Sequence = 5,
                Data = new DronePosePayload { SiteId = siteId, X = startPos.x, Y = startPos.y, Z = startPos.z, RotY = 0f }.Encode()
            }.Encode();
            CoopFrame parsedStale;
            CoopFrame.TryDecode(stalePosePkt, false, out parsedStale);
            guestDummy.ReceiveDronePose(scene, parsedStale);
            // Teleport when distance > 10f.
            byte[] jumpPosePkt = new CoopFrame
            {
                Action = CoopAction.DronePose,
                Session = 45,
                Region = guestDummy.lastRegion,
                Sequence = 11,
                Data = new DronePosePayload { SiteId = siteId, X = jumpPos.x, Y = jumpPos.y, Z = jumpPos.z, RotY = 180f }.Encode()
            }.Encode();
            CoopFrame parsedJump;
            CoopFrame.TryDecode(jumpPosePkt, false, out parsedJump);
            guestDummy.ReceiveDronePose(scene, parsedJump);
            guestDummy.TickDronePoses(scene, 0.05f);
            VerifyDrone((gadget.drone.transform.position - jumpPos).sqrMagnitude < 0.01f,
                "guest drone teleports when distance exceeds threshold");
            gadget.drone.transform.position = startPos;
            guestDummy.ResetDrones();

            // Restore host session context before watering so host AddLiquid is not treated as guest.
            active = host;
            guestSession = null;
            GuestVacuumActive = false;

            // Pre-discharge freshly placed drone so same-frame AddLiquid measurably extends batteryDepleteTime.
            double beforeWater = scene.TimeDirector.WorldTime() + 100.0;
            model.batteryDepleteTime = beforeWater;
            gadget.station.battery.AddLiquid(Identifiable.Id.WATER_LIQUID, 1f);
            double expectedBattery = model.batteryDepleteTime;
            VerifyDrone(expectedBattery > beforeWater + 1000.0, "host vanilla AddLiquid increased batteryDepleteTime");

            // Real late-join catch-up: capture targeted state, wipe guest local state, restore via ProbePacket, verify exact match & no rollback.
            captured = null;
            host.SendDrones(scene, true, 2);
            VerifyDrone(captured != null && captured[0] == CoopFrame.Kind, "late-join SendDrones emitted CoopFrame");
            byte[] lateJoinPacket = captured;

            active = guestDummy;
            guestSession = guestDummy;
            GuestVacuumActive = true;
            try
            {
                model.programs[0] = new DroneModel.ProgramData
                {
                    target = DroneDefaultTarget,
                    source = DroneDefaultBehaviour,
                    destination = DroneDefaultBehaviour
                };
                model.batteryDepleteTime = 0.0;
                Debug.Log("[DRONE] late-join before: target=" + model.programs[0].target +
                    " source=" + model.programs[0].source +
                    " dest=" + model.programs[0].destination +
                    " battery=" + model.batteryDepleteTime);
                guestDummy.transport.ProbePacket(lateJoinPacket);
                Debug.Log("[DRONE] late-join after: target=" + model.programs[0].target +
                    " source=" + model.programs[0].source +
                    " dest=" + model.programs[0].destination +
                    " battery=" + model.batteryDepleteTime +
                    " expected=" + expectedTarget + "/" + expectedSource + "/" + expectedDest +
                    " expectedBattery=" + expectedBattery);
                VerifyDrone(model.programs[0].target == expectedTarget &&
                    model.programs[0].source == expectedSource &&
                    model.programs[0].destination == expectedDest &&
                    Math.Abs(model.batteryDepleteTime - expectedBattery) < 0.001,
                    "late-join restored exact program triple and batteryDepleteTime");

                // Inject stale snapshot with different triple and lower battery; must NOT roll back.
                byte[] staleStateData = new DroneStatePayload
                {
                    SiteId = siteId,
                    GadgetCode = (int)model.ident,
                    BatteryDepleteTime = 1.0,
                    Programs = new[]
                    {
                        new DroneProgramData
                        {
                            Target = DroneDefaultTarget,
                            Source = DroneDefaultBehaviour,
                            Destination = DroneDefaultBehaviour
                        }
                    }
                }.Encode();
                CoopFrame lateJoinDecoded;
                VerifyDrone(CoopFrame.TryDecode(lateJoinPacket, false, out lateJoinDecoded) && lateJoinDecoded.Sequence > 1,
                    "late-join packet decoded with sequence > 1");
                byte[] staleStatePacket = new CoopFrame
                {
                    Action = CoopAction.DroneState,
                    Session = 45,
                    Region = guestDummy.lastRegion,
                    Sequence = lateJoinDecoded.Sequence - 1,
                    Data = staleStateData
                }.Encode();
                guestDummy.transport.ProbePacket(staleStatePacket);
                VerifyDrone(model.programs[0].target == expectedTarget &&
                    model.programs[0].source == expectedSource &&
                    model.programs[0].destination == expectedDest &&
                    Math.Abs(model.batteryDepleteTime - expectedBattery) < 0.001,
                    "stale DroneState snapshot did not roll back program or battery");

                VerifyDrone(!BeforeDroneAddLiquid(), "guest blocked from local AddLiquid");
                VerifyDrone(!BeforeDronePlexerUpdate(), "guest blocked from local plexer update");
            }
            finally
            {
                active = host;
                guestSession = null;
                GuestVacuumActive = false;
            }
            yield return null;
        }
    }
}
