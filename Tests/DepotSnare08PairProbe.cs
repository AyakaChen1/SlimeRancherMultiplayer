// Offline 08 Depot & Snare two-process UDP pair probe, compiled only with -PairTest and run using disposable profiles.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using MonomiPark.SlimeRancher.DataModel;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeDepotSnare08Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[DEPOTSNARE08-PAIR] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestDepotSnare08Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[DEPOTSNARE08-PAIR] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte DepotSnarePairGuestReady = 244;
        private const byte DepotSnarePairHostPushed = 245;
        private const byte DepotSnarePairGuestDone = 246;

        private static void VerifyDepotSnarePair(bool result, string label)
        {
            if (!result) throw new Exception("[DEPOTSNARE08-PAIR] " + label);
            Debug.Log("[DEPOTSNARE08-PAIR] OK " + label);
        }

        internal static IEnumerator TestDepotSnare08Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            VerifyDepotSnarePair(scene != null && scene.GameModel != null && scene.Player != null, "scene initialized");

            List<string> emptySites = FindEmptyGadgetSites(scene, 2);
            VerifyDepotSnarePair(emptySites.Count >= 2, "need at least 2 loaded empty gadget sites");
            string depotSiteId = emptySites[0];
            string snareSiteId = emptySites[1];

            LookupDirector lookup = GameContext.Instance.LookupDirector;
            GadgetDefinition depotDef = lookup.GetGadgetDefinition(Gadget.Id.WARP_DEPOT_RED);
            GadgetDefinition snareDef = lookup.GetGadgetDefinition(Gadget.Id.GORDO_SNARE_NOVICE);
            VerifyDepotSnarePair(depotDef != null && depotDef.prefab != null, "warp depot prefab present");
            VerifyDepotSnarePair(snareDef != null && snareDef.prefab != null, "gordo snare prefab present");

            RanchSession test = EcoSession(scene, isHost, send);
            test.session = 809;
            test.lastRegion = (int)scene.RegionRegistry.GetCurrentRegionSetId();

            var sites = scene.GameModel.AllGadgetSites();
            GadgetSiteModel depotSite = sites[depotSiteId];
            GadgetSiteModel snareSite = sites[snareSiteId];

            try
            {
                scene.GameModel.InstantiateGadget(depotDef.prefab, depotSite);
                scene.GameModel.InstantiateGadget(snareDef.prefab, snareSite);
                yield return null;
                yield return null;

                WarpDepotModel depotModel = depotSite.attached as WarpDepotModel;
                SnareModel snareModel = snareSite.attached as SnareModel;
                VerifyDepotSnarePair(depotModel != null && snareModel != null, "depot and snare attached");

                if (isHost)
                {
                    depotModel.isPrimary = true;
                    if (depotModel.ammo == null) depotModel.ammo = new AmmoModel();
                    if (depotModel.ammo.slots == null || depotModel.ammo.slots.Length == 0)
                        depotModel.ammo.slots = new Ammo.Slot[1];
                    depotModel.ammo.slots[0] = new Ammo.Slot(Identifiable.Id.POGO_FRUIT, 5);
                    snareModel.baitTypeId = Identifiable.Id.POGO_FRUIT;
                    snareModel.gordoTypeId = Identifiable.Id.NONE;

                    bool guestReady = false;
                    bool guestDone = false;
                    float deadline = Time.realtimeSinceStartup + 45f;

                    while (!guestDone && Time.realtimeSinceStartup < deadline)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint ep = null;
                            byte[] data = socket.Receive(ref ep);
                            if (data == null || data.Length == 0) continue;
                            if (data.Length == 1 && data[0] == DepotSnarePairGuestReady)
                            {
                                guestReady = true;
                                // Targeted late-join resend to peer 2
                                test.SendDepots(scene, true, 2);
                                test.SendSnares(scene, true, 2);
                                send(new byte[] { DepotSnarePairHostPushed });
                            }
                            else if (data.Length == 1 && data[0] == DepotSnarePairGuestDone)
                            {
                                guestDone = true;
                            }
                        }
                        yield return null;
                    }

                    VerifyDepotSnarePair(guestReady, "host observed guest ready");
                    VerifyDepotSnarePair(guestDone, "host confirmed guest received late-join depot & snare state");
                }
                else
                {
                    // Start cleared on guest to verify late-join snapshot fills everything cleanly.
                    if (depotModel.ammo != null && depotModel.ammo.slots != null && depotModel.ammo.slots.Length > 0)
                        depotModel.ammo.slots[0] = null;
                    snareModel.baitTypeId = Identifiable.Id.NONE;
                    snareModel.gordoTypeId = Identifiable.Id.NONE;

                    send(new byte[] { DepotSnarePairGuestReady });

                    bool gotDepot = false;
                    bool gotSnare = false;
                    bool hostPushed = false;
                    uint firstDepotSeq = 0;
                    CoopFrame firstDepotFrame = null;
                    float deadline = Time.realtimeSinceStartup + 45f;

                    while (!(gotDepot && gotSnare && hostPushed) && Time.realtimeSinceStartup < deadline)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint ep = null;
                            byte[] data = socket.Receive(ref ep);
                            if (data == null || data.Length == 0) continue;
                            if (data.Length == 1 && data[0] == DepotSnarePairHostPushed)
                            {
                                hostPushed = true;
                                continue;
                            }
                            if (data[0] == CoopFrame.Kind)
                            {
                                CoopFrame cf;
                                if (!CoopFrame.TryDecode(data, false, out cf)) continue;
                                if (cf.Action == CoopAction.WarpDepotState)
                                {
                                    test.ReceiveDepotState(scene, cf);
                                    if (depotModel.ammo != null && depotModel.ammo.slots != null && depotModel.ammo.slots[0] != null &&
                                        depotModel.ammo.slots[0].id == Identifiable.Id.POGO_FRUIT && depotModel.ammo.slots[0].count == 5)
                                    {
                                        gotDepot = true;
                                        firstDepotSeq = cf.Sequence;
                                        firstDepotFrame = cf;
                                    }
                                }
                                else if (cf.Action == CoopAction.SnareState)
                                {
                                    test.ReceiveSnareState(scene, cf);
                                    if (snareModel.baitTypeId == Identifiable.Id.POGO_FRUIT)
                                        gotSnare = true;
                                }
                            }
                        }
                        yield return null;
                    }

                    VerifyDepotSnarePair(gotDepot, "guest received late-join WarpDepotState (5 POGO_FRUIT)");
                    VerifyDepotSnarePair(gotSnare, "guest received late-join SnareState (POGO_FRUIT bait)");

                    // Verify replay/rollback rejection on guest
                    if (firstDepotFrame != null)
                    {
                        depotModel.ammo.slots[0] = new Ammo.Slot(Identifiable.Id.POGO_FRUIT, 9);
                        test.ReceiveDepotState(scene, firstDepotFrame);
                        VerifyDepotSnarePair(depotModel.ammo.slots[0].count == 9 && test.lastDepotStateSeq[depotSiteId] == firstDepotSeq,
                            "stale/replayed WarpDepotState did not roll back guest state");
                    }

                    send(new byte[] { DepotSnarePairGuestDone });
                }
            }
            finally
            {
                active = null;
                guestSession = null;
                GuestVacuumActive = false;
                if (depotSite.attached != null && depotSite.attached.transform != null)
                    scene.GameModel.DestroyGadgetModel(depotSiteId, depotSite.attached.transform.gameObject);
                if (snareSite.attached != null && snareSite.attached.transform != null)
                    scene.GameModel.DestroyGadgetModel(snareSiteId, snareSite.attached.transform.gameObject);
            }
        }
    }
}
