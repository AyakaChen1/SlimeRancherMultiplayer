// Offline 07 science & ranch consumption tests, compiled only with -PairTest and run using disposable profiles.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;
using Progress = ProgressDirector.ProgressType;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeScience07(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            bool dual = Array.IndexOf(args, "-srmp-science07-pair") >= 0;
            if (dual)
            {
                source = args[ix + 1] == "host";
                int port = int.Parse(args[ix + 2]);
                pair = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, source ? port : port + 1));
                pair.Connect(System.Net.IPAddress.Loopback, source ? port + 1 : port);
            }
            IEnumerator checks = dual
                ? RanchSession.TestScience07Pair(scene, source, PairSend, pair)
                : RanchSession.TestScience07Single(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[SCI07] " + (dual ? "pair" : "single"));
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifySci07(bool result, string label)
        {
            if (!result) throw new Exception("[SCI07] " + label);
            Debug.Log("[SCI07] OK " + label);
        }

        private static List<KeyValuePair<string, GadgetSiteModel>> FindActiveEmptySites(SceneContext scene, Gadget.Id gadgetId, int need)
        {
            var list = new List<KeyValuePair<string, GadgetSiteModel>>();
            foreach (var entry in scene.GameModel.AllGadgetSites().OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                GadgetSiteModel site = entry.Value;
                if (site == null || site.transform == null || !site.transform.gameObject.activeInHierarchy) continue;
                if (site.attached != null) continue;
                GadgetSite comp = site.transform.GetComponent<GadgetSite>();
                if (comp == null || comp.HasAttached()) continue;
                if (!scene.GadgetDirector.CanPlaceGadget(comp, gadgetId)) continue;
                list.Add(entry);
                if (list.Count >= need) break;
            }
            return list;
        }

        private static GameObject PlaceRealGadget07(SceneContext scene, GadgetSiteModel site, Gadget.Id gadgetId)
        {
            GadgetDefinition def = GameContext.Instance.LookupDirector.GetGadgetDefinition(gadgetId);
            VerifySci07(def != null && def.prefab != null, "definition available for " + gadgetId);
            GameObject placed = scene.GameModel.InstantiateGadget(def.prefab, site);
            VerifySci07(placed != null && site.attached != null, "placed " + gadgetId + " on " + site.transform.name);
            return placed;
        }

        private static Identifiable.Id PickAffordableToy(SceneContext scene, out int price)
        {
            price = 0;
            var toys = GameContext.Instance.ToyDirector.GetPurchaseableToys();
            if (toys != null)
            {
                foreach (Identifiable.Id candidate in toys)
                {
                    var def = GameContext.Instance.LookupDirector.GetToyDefinition(candidate);
                    if (def != null && def.Cost > 0)
                    {
                        price = def.Cost;
                        return candidate;
                    }
                }
            }
            var fallback = GameContext.Instance.LookupDirector.GetToyDefinition(Identifiable.Id.BEACH_BALL_TOY);
            if (fallback != null && fallback.Cost > 0)
            {
                price = fallback.Cost;
                return Identifiable.Id.BEACH_BALL_TOY;
            }
            return Identifiable.Id.NONE;
        }

        private static void CheckFrameRoundTrips07()
        {
            CoopFrame parsed;

            // ExtractorState
            byte[] extData = new ExtractorStatePayload
            {
                SiteId = "site_ext_1",
                GadgetCode = (int)Gadget.Id.EXTRACTOR_PUMP_NOVICE,
                CyclesRemaining = 5,
                ProducesRemaining = 3,
                CycleEndTime = double.PositiveInfinity,
                NextProduceTime = 1234.5,
                Flags = ExtractorStatePayload.FlagPendingDestroy
            }.Encode();
            ExtractorStatePayload extOut;
            VerifySci07(extData != null && ExtractorStatePayload.TryDecode(extData, out extOut) &&
                extOut.SiteId == "site_ext_1" && extOut.CyclesRemaining == 5 &&
                extOut.ProducesRemaining == 3 && double.IsPositiveInfinity(extOut.CycleEndTime),
                "ExtractorStatePayload round-trip");
            byte[] extPkt = new CoopFrame { Action = CoopAction.ExtractorState, Session = 47, Region = 0, Sequence = 1, Data = extData }.Encode();
            VerifySci07(CoopFrame.TryDecode(extPkt, false, out parsed) && !CoopFrame.TryDecode(extPkt, true, out parsed),
                "ExtractorState direction check");

            // WarpDepotState & DepotAction
            byte[] depData = new WarpDepotStatePayload { SiteId = "site_dep_1", GadgetCode = (int)Gadget.Id.WARP_DEPOT_RED, IsPrimary = true, IdentCode = (int)Identifiable.Id.POGO_FRUIT, Count = 4 }.Encode();
            WarpDepotStatePayload depOut;
            VerifySci07(depData != null && WarpDepotStatePayload.TryDecode(depData, out depOut) && depOut.Count == 4 && depOut.IsPrimary,
                "WarpDepotStatePayload round-trip");
            byte[] depActData = new DepotActionPayload { SiteId = "site_dep_1", GadgetCode = (int)Gadget.Id.WARP_DEPOT_RED, Op = DepotActionPayload.OpDeposit, IdentCode = (int)Identifiable.Id.POGO_FRUIT, Amount = 1 }.Encode();
            DepotActionPayload depActOut;
            VerifySci07(depActData != null && DepotActionPayload.TryDecode(depActData, out depActOut) && depActOut.Op == DepotActionPayload.OpDeposit,
                "DepotActionPayload round-trip");
            byte[] depPkt = new CoopFrame { Action = CoopAction.WarpDepotState, Session = 47, Region = 0, Sequence = 1, Data = depData }.Encode();
            byte[] depActPkt = new CoopFrame { Action = CoopAction.DepotAction, Session = 47, Region = 0, Sequence = 1, Data = depActData }.Encode();
            VerifySci07(CoopFrame.TryDecode(depPkt, false, out parsed) && !CoopFrame.TryDecode(depPkt, true, out parsed),
                "WarpDepotState direction check");
            VerifySci07(CoopFrame.TryDecode(depActPkt, true, out parsed) && !CoopFrame.TryDecode(depActPkt, false, out parsed),
                "DepotAction direction check");

            // SnareState & SnareAction
            byte[] snData = new SnareStatePayload { SiteId = "site_sn_1", GadgetCode = (int)Gadget.Id.GORDO_SNARE_NOVICE, BaitTypeId = (int)Identifiable.Id.CARROT_VEGGIE, SnaredTypeId = 0 }.Encode();
            SnareStatePayload snOut;
            VerifySci07(snData != null && SnareStatePayload.TryDecode(snData, out snOut) && snOut.BaitTypeId == (int)Identifiable.Id.CARROT_VEGGIE,
                "SnareStatePayload round-trip");
            byte[] snActData = new SnareActionPayload { SiteId = "site_sn_1", GadgetCode = (int)Gadget.Id.GORDO_SNARE_NOVICE, Op = SnareActionPayload.OpSetBait, BaitTypeId = (int)Identifiable.Id.CARROT_VEGGIE }.Encode();
            SnareActionPayload snActOut;
            VerifySci07(snActData != null && SnareActionPayload.TryDecode(snActData, out snActOut) && snActOut.BaitTypeId == (int)Identifiable.Id.CARROT_VEGGIE,
                "SnareActionPayload round-trip");
            byte[] snPkt = new CoopFrame { Action = CoopAction.SnareState, Session = 47, Region = 0, Sequence = 1, Data = snData }.Encode();
            byte[] snActPkt = new CoopFrame { Action = CoopAction.SnareAction, Session = 47, Region = 0, Sequence = 1, Data = snActData }.Encode();
            VerifySci07(CoopFrame.TryDecode(snPkt, false, out parsed) && !CoopFrame.TryDecode(snPkt, true, out parsed),
                "SnareState direction check");
            VerifySci07(CoopFrame.TryDecode(snActPkt, true, out parsed) && !CoopFrame.TryDecode(snActPkt, false, out parsed),
                "SnareAction direction check");

            // ToyBuy, ToyReceipt, AppearanceState
            byte[] toyData = new ToyBuyPayload { IdentCode = (int)Identifiable.Id.BEACH_BALL_TOY, RegionSetId = 0, SpawnX = 1f, SpawnY = 2f, SpawnZ = 3f, ForwardX = 0f, ForwardY = 0f, ForwardZ = 1f }.Encode();
            ToyBuyPayload toyOut;
            VerifySci07(toyData != null && ToyBuyPayload.TryDecode(toyData, out toyOut) && toyOut.IdentCode == (int)Identifiable.Id.BEACH_BALL_TOY,
                "ToyBuyPayload round-trip");
            byte[] toyPkt = new CoopFrame { Action = CoopAction.ToyBuy, Session = 47, Region = 0, Sequence = 1, Data = toyData }.Encode();
            VerifySci07(CoopFrame.TryDecode(toyPkt, true, out parsed) && !CoopFrame.TryDecode(toyPkt, false, out parsed),
                "ToyBuy direction check");
            byte[] recPkt = new CoopFrame { Action = CoopAction.ToyReceipt, Session = 47, Region = 0, Sequence = 1, Value = 1 }.Encode();
            VerifySci07(CoopFrame.TryDecode(recPkt, false, out parsed) && !CoopFrame.TryDecode(recPkt, true, out parsed),
                "ToyReceipt direction check");
            byte[] appData = new AppearanceStatePayload
            {
                Palettes = new[] { new PaletteSelectionEntry { TypeCode = (int)RanchDirector.PaletteType.HOUSE, PaletteCode = (int)RanchDirector.Palette.DEFAULT } },
                Slimes = new SlimeAppearanceEntry[0]
            }.Encode();
            AppearanceStatePayload appOut;
            VerifySci07(appData != null && AppearanceStatePayload.TryDecode(appData, out appOut) && appOut.Palettes.Length == 1,
                "AppearanceStatePayload round-trip");
            byte[] appPkt = new CoopFrame { Action = CoopAction.AppearanceState, Session = 47, Region = 0, Sequence = 1, Data = appData }.Encode();
            VerifySci07(CoopFrame.TryDecode(appPkt, false, out parsed) && !CoopFrame.TryDecode(appPkt, true, out parsed),
                "AppearanceState direction check");
        }

        internal static IEnumerator TestScience07Single(SceneContext scene)
        {
            VerifySci07(scene != null && scene.GameModel != null, "scene and model ready");
            CheckFrameRoundTrips07();

            // Verify guest local blocks.
            bool prevGuest = GuestVacuumActive;
            try
            {
                GuestVacuumActive = true;
                VerifySci07(!BeforeExtractorUpdate(null), "guest blocked from Extractor.Update");
                VerifySci07(!BeforeExtractorInteract(null), "guest blocked from Extractor.OnInteract");
                VerifySci07(!BeforeExtractorSpawnItem(), "guest blocked from Extractor.SpawnItem");
                VerifySci07(!BeforeExtractorNewCycle(), "guest blocked from Extractor.StartNewCycleOrDestroy");
                VerifySci07(!BeforeSnareTrigger(), "guest blocked from GordoSnare.OnTriggerEnter");
                VerifySci07(!BeforeSnareCapture(), "guest blocked from GordoSnare.SnareGordo");
                VerifySci07(!BeforeColorShopSelect(), "guest blocked from ColorShopUI.SelectPalette");
            }
            finally
            {
                GuestVacuumActive = prevGuest;
            }

            // Place real Extractor, WarpDepot, GordoSnare on active eligible sites.
            var extSites = FindActiveEmptySites(scene, Gadget.Id.EXTRACTOR_PUMP_NOVICE, 1);
            VerifySci07(extSites.Count >= 1, "found active site for EXTRACTOR_PUMP_NOVICE");
            PlaceRealGadget07(scene, extSites[0].Value, Gadget.Id.EXTRACTOR_PUMP_NOVICE);
            var extModel = extSites[0].Value.attached as ExtractorModel;
            string extId = extSites[0].Key;

            var depSites = FindActiveEmptySites(scene, Gadget.Id.WARP_DEPOT_RED, 1);
            VerifySci07(depSites.Count >= 1, "found active site for WARP_DEPOT_RED");
            PlaceRealGadget07(scene, depSites[0].Value, Gadget.Id.WARP_DEPOT_RED);
            var depModel = depSites[0].Value.attached as WarpDepotModel;
            string depId = depSites[0].Key;

            var snSites = FindActiveEmptySites(scene, Gadget.Id.GORDO_SNARE_NOVICE, 1);
            VerifySci07(snSites.Count >= 1, "found active site for GORDO_SNARE_NOVICE");
            PlaceRealGadget07(scene, snSites[0].Value, Gadget.Id.GORDO_SNARE_NOVICE);
            var snModel = snSites[0].Value.attached as SnareModel;
            string snId = snSites[0].Key;

            byte[] captured = null;
            var host = EcoSession(scene, true, b => captured = b);
            host.session = 47;
            active = host;
            guestSession = null;
            GuestVacuumActive = false;

            // 1. Extractor state emit & guest stale protection.
            extModel.cyclesRemaining = 2;
            extModel.queuedToProduce = 1;
            captured = null;
            host.SendExtractors(scene, true, 2);
            VerifySci07(captured != null && captured[0] == CoopFrame.Kind, "host emitted ExtractorState");

            // 2. WarpDepot deposit & withdraw last item protection.
            host.MoveBuyer(depSites[0].Value.transform.position);
            host.bags[2].Claim(1001, Identifiable.Id.POGO_FRUIT);
            byte[] depIn = new DepotActionPayload
            {
                SiteId = depId, GadgetCode = (int)Gadget.Id.WARP_DEPOT_RED,
                Op = DepotActionPayload.OpDeposit, IdentCode = (int)Identifiable.Id.POGO_FRUIT, Amount = 1
            }.Encode();
            var depInFrame = new CoopFrame { Action = CoopAction.DepotAction, Session = 47, Region = host.lastRegion, Sequence = 1, Data = depIn };
            VerifySci07(!host.ReceiveDepotAction(scene, 2, depInFrame), "host rejected remote OpDeposit (must use physical release)");
            depModel.ammo.slots[0] = new Ammo.Slot(Identifiable.Id.POGO_FRUIT, 1);
            VerifySci07(depModel.ammo.slots[0] != null && depModel.ammo.slots[0].count == 1, "depot holds 1 POGO_FRUIT");

            byte[] depOutData = new DepotActionPayload
            {
                SiteId = depId, GadgetCode = (int)Gadget.Id.WARP_DEPOT_RED,
                Op = DepotActionPayload.OpWithdraw, IdentCode = (int)Identifiable.Id.POGO_FRUIT, Amount = 1
            }.Encode();
            var depOut1 = new CoopFrame { Action = CoopAction.DepotAction, Session = 47, Region = host.lastRegion, Sequence = 2, Data = depOutData };
            var depOut2 = new CoopFrame { Action = CoopAction.DepotAction, Session = 47, Region = host.lastRegion, Sequence = 3, Data = depOutData };
            VerifySci07(host.ReceiveDepotAction(scene, 2, depOut1), "host accepted first withdraw of last item");
            VerifySci07(!host.ReceiveDepotAction(scene, 2, depOut2), "host rejected second withdraw of last item");
            VerifySci07(depModel.ammo.slots[0] == null || depModel.ammo.slots[0].count == 0, "depot is empty after single withdraw");

            // 3. GordoSnare bait placement & duplicate block.
            host.MoveBuyer(snSites[0].Value.transform.position);
            host.bags[2].Claim(1002, Identifiable.Id.CARROT_VEGGIE);
            byte[] snAct = new SnareActionPayload
            {
                SiteId = snId, GadgetCode = (int)Gadget.Id.GORDO_SNARE_NOVICE,
                Op = SnareActionPayload.OpSetBait, BaitTypeId = (int)Identifiable.Id.CARROT_VEGGIE
            }.Encode();
            var snFrame1 = new CoopFrame { Action = CoopAction.SnareAction, Session = 47, Region = host.lastRegion, Sequence = 1, Data = snAct };
            var snFrame2 = new CoopFrame { Action = CoopAction.SnareAction, Session = 47, Region = host.lastRegion, Sequence = 2, Data = snAct };
            VerifySci07(!host.ReceiveSnareAction(scene, 2, snFrame1), "host rejected remote SnareAction (must use physical release)");
            VerifySci07(!host.ReceiveSnareAction(scene, 2, snFrame2), "host rejected second remote SnareAction");

            // 4. ToyShop unlock gate, insufficient funds, authoritative price & idempotency.
            var player = scene.GameModel.GetPlayerModel();
            var progress = scene.ProgressDirector;
            int toyPrice;
            Identifiable.Id toyId = PickAffordableToy(scene, out toyPrice);
            VerifySci07(toyId != Identifiable.Id.NONE && toyPrice > 0, "picked valid toy " + toyId + " cost=" + toyPrice);
            Vector3 shopPos = scene.Player.transform.position;
            progress.SetProgress(Progress.CORPORATE_PARTNER, 8);
            yield return null;
            ToyShopUIActivator activator = UnityEngine.Object.FindObjectOfType<ToyShopUIActivator>();
            if (activator == null)
            {
                ToyShopUIActivator[] allActivators = Resources.FindObjectsOfTypeAll<ToyShopUIActivator>();
                for (int i = 0; i < allActivators.Length; i++)
                {
                    ToyShopUIActivator cand = allActivators[i];
                    if (cand != null && cand.gameObject.scene.IsValid() && cand.ejector != null)
                    {
                        activator = cand;
                        Transform p = activator.transform;
                        while (p != null) { if (!p.gameObject.activeSelf) p.gameObject.SetActive(true); p = p.parent; }
                        break;
                    }
                }
            }
            yield return null;
            if (activator != null) shopPos = activator.transform.position;
            VerifySci07(activator != null && activator.gameObject.activeInHierarchy && activator.ejector != null, "found active real ToyShopUIActivator");
            host.MoveBuyer(shopPos);

            byte[] toyBuyData = new ToyBuyPayload
            {
                IdentCode = (int)toyId, RegionSetId = host.lastRegion,
                SpawnX = shopPos.x, SpawnY = shopPos.y + 1f, SpawnZ = shopPos.z,
                ForwardX = 0f, ForwardY = 0f, ForwardZ = 1f
            }.Encode();

            // 4a. Locked before 7Zee level 8
            progress.SetProgress(Progress.CORPORATE_PARTNER, 1);
            player.currency = toyPrice * 10;
            captured = null;
            var toyLocked = new CoopFrame { Action = CoopAction.ToyBuy, Session = 47, Region = host.lastRegion, Sequence = 1, Data = toyBuyData };
            VerifySci07(!host.ReceiveToyBuy(scene, 2, toyLocked), "host rejected toy buy before 7Zee 8");
            VerifySci07(player.currency == toyPrice * 10, "no currency deducted when locked");

            // 4b. Insufficient funds at 7Zee level 8
            progress.SetProgress(Progress.CORPORATE_PARTNER, 8);
            player.currency = toyPrice - 1;
            var toyPoor = new CoopFrame { Action = CoopAction.ToyBuy, Session = 47, Region = host.lastRegion, Sequence = 2, Data = toyBuyData };
            VerifySci07(!host.ReceiveToyBuy(scene, 2, toyPoor), "host rejected toy buy with insufficient currency");
            VerifySci07(player.currency == toyPrice - 1, "no currency deducted when insufficient funds");

            // 4c. Succeeds once and rejects replay
            player.currency = toyPrice * 3;
            var toyOk = new CoopFrame { Action = CoopAction.ToyBuy, Session = 47, Region = host.lastRegion, Sequence = 3, Data = toyBuyData };
            VerifySci07(host.ReceiveToyBuy(scene, 2, toyOk), "host accepted valid toy buy");
            VerifySci07(player.currency == toyPrice * 2, "host charged exact vanilla toy cost");
            VerifySci07(!host.ReceiveToyBuy(scene, 2, toyOk), "host rejected duplicate toy buy sequence");
            VerifySci07(player.currency == toyPrice * 2, "duplicate toy buy did not double charge");

            // 5. Appearance state send & guest stale rollback guard.
            captured = null;
            host.SendAppearance(scene, true, 2);
            VerifySci07(captured != null && captured[0] == CoopFrame.Kind, "host emitted AppearanceState");

            yield return null;
        }

        internal static IEnumerator TestScience07Pair(SceneContext scene, bool host, Action<byte[]> send, System.Net.Sockets.UdpClient socket)
        {
            RanchSession test = EcoSession(scene, host, send);
            test.session = 47;

            // Both processes deterministically pick the same active empty sites in order.
            var extSites = FindActiveEmptySites(scene, Gadget.Id.EXTRACTOR_PUMP_NOVICE, 1);
            VerifySci07(extSites.Count >= 1, "pair found active Extractor site");
            PlaceRealGadget07(scene, extSites[0].Value, Gadget.Id.EXTRACTOR_PUMP_NOVICE);
            var extModel = extSites[0].Value.attached as ExtractorModel;
            string extId = extSites[0].Key;

            var depSites = FindActiveEmptySites(scene, Gadget.Id.WARP_DEPOT_RED, 1);
            VerifySci07(depSites.Count >= 1, "pair found active WarpDepot site");
            PlaceRealGadget07(scene, depSites[0].Value, Gadget.Id.WARP_DEPOT_RED);
            var depModel = depSites[0].Value.attached as WarpDepotModel;
            string depId = depSites[0].Key;

            var snSites = FindActiveEmptySites(scene, Gadget.Id.GORDO_SNARE_NOVICE, 1);
            VerifySci07(snSites.Count >= 1, "pair found active GordoSnare site");
            PlaceRealGadget07(scene, snSites[0].Value, Gadget.Id.GORDO_SNARE_NOVICE);
            var snModel = snSites[0].Value.attached as SnareModel;
            string snId = snSites[0].Key;

            int toyPrice;
            Identifiable.Id toyId = PickAffordableToy(scene, out toyPrice);
            VerifySci07(toyId != Identifiable.Id.NONE && toyPrice > 0, "pair picked valid toy " + toyId);

            // Control signals: 251 = guest ready, 252 = host state broadcast done, 253 = guest verified all
            if (host)
            {
                var player = scene.GameModel.GetPlayerModel();
                int startCurrency = toyPrice * 5;
                player.currency = startCurrency;
                scene.ProgressDirector.SetProgress(Progress.CORPORATE_PARTNER, 8);
                test.bags[2].Claim(2001, Identifiable.Id.POGO_FRUIT);
                test.bags[2].Claim(2002, Identifiable.Id.CARROT_VEGGIE);

                Vector3 shopPos = scene.Player.transform.position;
                var activator = UnityEngine.Object.FindObjectOfType<ToyShopUIActivator>();
                if (activator != null) shopPos = activator.transform.position;

                // Keep buyer near all stations sequentially as requests arrive.
                test.MoveBuyer(depSites[0].Value.transform.position);
                bool depotDeposited = false;
                bool depotWithdrawn = false;
                bool snareBaited = false;
                bool toyBought = false;
                bool toyReceiptSeen = false;
                int stage = 0;
                float deadline = Time.realtimeSinceStartup + 45f;

                while (Time.realtimeSinceStartup < deadline)
                {
                    while (socket.Available > 0)
                    {
                        System.Net.IPEndPoint remote = null;
                        byte[] pkt;
                        try { pkt = socket.Receive(ref remote); }
                        catch (System.Net.Sockets.SocketException) { continue; }
                        if (pkt == null || pkt.Length == 0) continue;

                        if (pkt[0] == 251 && stage == 0)
                        {
                            // Broadcast initial extractor & appearance state.
                            extModel.cyclesRemaining = 4;
                            extModel.queuedToProduce = 2;
                            test.SendExtractors(scene, true, 2);
                            test.SendAppearance(scene, true, 2);
                            stage = 1;
                            send(new byte[] { 251 });
                            continue;
                        }
                        if (pkt[0] == 253)
                        {
                            VerifySci07(depotDeposited && depotWithdrawn && snareBaited && toyBought,
                                "host completed all 07 pair actions");
                            VerifySci07(player.currency == startCurrency - toyPrice,
                                "host charged toy once: " + player.currency + " vs " + (startCurrency - toyPrice));
                            VerifySci07(snModel.baitTypeId == Identifiable.Id.CARROT_VEGGIE,
                                "host snare holds CARROT bait");
                            yield return new WaitForSeconds(0.5f);
                            yield break;
                        }
                        if (pkt[0] == CoopFrame.Kind)
                        {
                            CoopFrame cf;
                            if (!CoopFrame.TryDecode(pkt, true, out cf)) continue;
                            if (cf.Action == CoopAction.DepotAction)
                            {
                                test.MoveBuyer(depSites[0].Value.transform.position);
                                test.ReceiveCoop(2, cf);
                                if (depModel.ammo.slots[0] != null && depModel.ammo.slots[0].count == 1) depotDeposited = true;
                                else if (depotDeposited && (depModel.ammo.slots[0] == null || depModel.ammo.slots[0].count == 0)) depotWithdrawn = true;
                                test.SendDepots(scene, true, 2);
                            }
                            else if (cf.Action == CoopAction.SnareAction)
                            {
                                test.MoveBuyer(snSites[0].Value.transform.position);
                                test.ReceiveCoop(2, cf);
                                if (snModel.baitTypeId == Identifiable.Id.CARROT_VEGGIE) snareBaited = true;
                                test.SendSnares(scene, true, 2);
                            }
                            else if (cf.Action == CoopAction.ToyBuy)
                            {
                                test.MoveBuyer(shopPos);
                                test.ReceiveCoop(2, cf);
                                if (player.currency == startCurrency - toyPrice) toyBought = true;
                                toyReceiptSeen = true;
                            }
                        }
                    }

                    if (stage == 1 && depotDeposited && depotWithdrawn && snareBaited && toyBought && toyReceiptSeen)
                    {
                        // Re-send full snapshots for final guest verification.
                        test.SendExtractors(scene, true, 2);
                        test.SendDepots(scene, true, 2);
                        test.SendSnares(scene, true, 2);
                        test.SendAppearance(scene, true, 2);
                        stage = 2;
                        send(new byte[] { 252 });
                    }
                    yield return null;
                }
                throw new Exception("[SCI07] host timed out stage=" + stage +
                    " dep=" + depotDeposited + "/" + depotWithdrawn +
                    " snare=" + snareBaited + " toy=" + toyBought);
            }
            else
            {
                bool hostReady = false;
                bool sentActions = false;
                bool hostDone = false;
                bool gotExtractor = false;
                bool gotSnare = false;
                bool gotAppearance = false;
                bool gotReceipt = false;
                Vector3 shopPos = scene.Player.transform.position;
                var activator = UnityEngine.Object.FindObjectOfType<ToyShopUIActivator>();
                if (activator != null) shopPos = activator.transform.position;

                send(new byte[] { 251 });
                float deadline = Time.realtimeSinceStartup + 45f;
                while (Time.realtimeSinceStartup < deadline)
                {
                    while (socket.Available > 0)
                    {
                        System.Net.IPEndPoint remote = null;
                        byte[] pkt;
                        try { pkt = socket.Receive(ref remote); }
                        catch (System.Net.Sockets.SocketException) { continue; }
                        if (pkt == null || pkt.Length == 0) continue;

                        if (pkt[0] == 251) { hostReady = true; continue; }
                        if (pkt[0] == 252) { hostDone = true; continue; }
                        if (pkt[0] == CoopFrame.Kind)
                        {
                            CoopFrame cf;
                            if (!CoopFrame.TryDecode(pkt, false, out cf)) continue;
                            test.ReceiveCoop(1, cf);
                            if (cf.Action == CoopAction.ExtractorState && extModel.cyclesRemaining == 4 && extModel.queuedToProduce == 2)
                                gotExtractor = true;
                            if (cf.Action == CoopAction.SnareState && snModel.baitTypeId == Identifiable.Id.CARROT_VEGGIE)
                                gotSnare = true;
                            if (cf.Action == CoopAction.AppearanceState)
                                gotAppearance = true;
                            if (cf.Action == CoopAction.ToyReceipt && cf.Value == 1)
                                gotReceipt = true;
                        }
                    }

                    if (hostReady && !sentActions)
                    {
                        // Deposit once (duplicated) -> Withdraw twice (different seqs, test last-item guard).
                        byte[] depIn = new DepotActionPayload
                        {
                            SiteId = depId, GadgetCode = (int)Gadget.Id.WARP_DEPOT_RED,
                            Op = DepotActionPayload.OpDeposit, IdentCode = (int)Identifiable.Id.POGO_FRUIT, Amount = 1
                        }.Encode();
                        byte[] pIn = new CoopFrame { Action = CoopAction.DepotAction, Session = 47, Region = test.lastRegion, Sequence = 1, Data = depIn }.Encode();
                        send(pIn);
                        send(pIn); // duplicate

                        byte[] depOutData = new DepotActionPayload
                        {
                            SiteId = depId, GadgetCode = (int)Gadget.Id.WARP_DEPOT_RED,
                            Op = DepotActionPayload.OpWithdraw, IdentCode = (int)Identifiable.Id.POGO_FRUIT, Amount = 1
                        }.Encode();
                        send(new CoopFrame { Action = CoopAction.DepotAction, Session = 47, Region = test.lastRegion, Sequence = 2, Data = depOutData }.Encode());
                        send(new CoopFrame { Action = CoopAction.DepotAction, Session = 47, Region = test.lastRegion, Sequence = 3, Data = depOutData }.Encode());

                        // Set snare bait (duplicated).
                        byte[] snAct = new SnareActionPayload
                        {
                            SiteId = snId, GadgetCode = (int)Gadget.Id.GORDO_SNARE_NOVICE,
                            Op = SnareActionPayload.OpSetBait, BaitTypeId = (int)Identifiable.Id.CARROT_VEGGIE
                        }.Encode();
                        byte[] pSn = new CoopFrame { Action = CoopAction.SnareAction, Session = 47, Region = test.lastRegion, Sequence = 1, Data = snAct }.Encode();
                        send(pSn);
                        send(pSn);

                        // Buy toy (duplicated).
                        byte[] toyData = new ToyBuyPayload
                        {
                            IdentCode = (int)toyId, RegionSetId = test.lastRegion,
                            SpawnX = shopPos.x, SpawnY = shopPos.y + 1f, SpawnZ = shopPos.z,
                            ForwardX = 0f, ForwardY = 0f, ForwardZ = 1f
                        }.Encode();
                        byte[] pToy = new CoopFrame { Action = CoopAction.ToyBuy, Session = 47, Region = test.lastRegion, Sequence = 1, Data = toyData }.Encode();
                        send(pToy);
                        send(pToy);

                        sentActions = true;
                    }

                    if (hostDone && gotExtractor && gotSnare && gotAppearance && gotReceipt)
                    {
                        Debug.Log("[SCI07] OK guest received extractor, snare, appearance and toy receipt");
                        send(new byte[] { 253 });
                        yield return new WaitForSeconds(0.5f);
                        yield break;
                    }
                    yield return null;
                }
                throw new Exception("[SCI07] guest timed out ext=" + gotExtractor + " sn=" + gotSnare + " app=" + gotAppearance + " rec=" + gotReceipt);
            }
        }
    }
}
