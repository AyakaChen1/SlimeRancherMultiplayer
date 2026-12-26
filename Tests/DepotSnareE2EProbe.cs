// Offline Depot & Snare E2E tests, compiled only with -PairTest and run using disposable profiles.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeDepotSnareE2E(SceneContext scene)
        {
            IEnumerator checks = RanchSession.TestDepotSnareE2E(scene, true, PairSend, null);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[DEPOT-SNARE] single");
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifyDepotSnare(bool result, string label)
        {
            if (!result) throw new Exception("[DEPOT-SNARE] " + label);
            Debug.Log("[DEPOT-SNARE] OK " + label);
        }

        internal static IEnumerator TestDepotSnareE2E(SceneContext scene, bool isHost, Action<byte[]> send, System.Net.Sockets.UdpClient socket)
        {
            List<string> emptySites = FindEmptyGadgetSites(scene, 3);
            VerifyDepotSnare(emptySites.Count >= 3, "need at least 3 loaded empty gadget sites");

            string siteA = emptySites[0];
            string siteB = emptySites[1];
            string siteC = emptySites[2];

            LookupDirector lookup = GameContext.Instance.LookupDirector;
            GadgetDefinition depotDef = lookup.GetGadgetDefinition(Gadget.Id.WARP_DEPOT_RED);
            GadgetDefinition snareDef = lookup.GetGadgetDefinition(Gadget.Id.GORDO_SNARE_NOVICE);
            VerifyDepotSnare(depotDef != null && depotDef.prefab != null, "red warp depot prefab");
            VerifyDepotSnare(snareDef != null && snareDef.prefab != null, "novice gordo snare prefab");

            List<byte[]> hostToGuest = new List<byte[]>();
            List<byte[]> guestToHost = new List<byte[]>();

            RanchSession host = new RanchSession(new SteamPeerConnections(true, delegate(byte[] pkt) { hostToGuest.Add(pkt); }));
            RanchSession guest = new RanchSession(new SteamPeerConnections(false, delegate(byte[] pkt) { guestToHost.Add(pkt); }));
            host.session = 77;
            guest.session = 77;
            guest.link.Acknowledge();
            guest.link.SetSnapshot(Time.realtimeSinceStartup);
            host.lastRegion = guest.lastRegion = (int)scene.RegionRegistry.GetCurrentRegionSetId();
            host.bags[2] = GuestBag.All[2] = new GuestBag();
            host.avatars[2] = new RemoteAvatar("DepotGuest");

            var sites = scene.GameModel.AllGadgetSites();
            GadgetSiteModel modelA = sites[siteA];
            GadgetSiteModel modelB = sites[siteB];
            GadgetSiteModel modelC = sites[siteC];

            try
            {
                // Place real red warp depot pair (A & B) and novice gordo snare (C)
                scene.GameModel.InstantiateGadget(depotDef.prefab, modelA);
                scene.GameModel.InstantiateGadget(depotDef.prefab, modelB);
                scene.GameModel.InstantiateGadget(snareDef.prefab, modelC);
                yield return null;
                yield return null;

                WarpDepotModel depotA = modelA.attached as WarpDepotModel;
                WarpDepotModel depotB = modelB.attached as WarpDepotModel;
                SnareModel snareC = modelC.attached as SnareModel;
                VerifyDepotSnare(depotA != null && depotB != null, "warp depot pair models attached");
                VerifyDepotSnare(snareC != null, "snare model attached");

                host.avatars[2].Apply(new WorldFrame
                {
                    X = modelB.transform.position.x,
                    Y = modelB.transform.position.y,
                    Z = modelB.transform.position.z,
                    Region = (byte)host.lastRegion
                }, Time.realtimeSinceStartup);

                SiloCatcher catcherA = modelA.attached.transform.GetComponentInChildren<SiloCatcher>();
                SiloCatcher catcherB = modelB.attached.transform.GetComponentInChildren<SiloCatcher>();
                GordoSnare snareComp = modelC.attached.transform.GetComponentInChildren<GordoSnare>();
                VerifyDepotSnare(catcherA != null && catcherB != null, "depot catchers present");
                VerifyDepotSnare(snareComp != null, "snare component present");

                // 1. Physical deposit of 1 real fruit into depot A via SiloCatcher.OnTriggerEnter
                active = host;
                GuestVacuumActive = false;
                guestSession = null;

                GameObject fruitPrefab = lookup.GetPrefab(Identifiable.Id.POGO_FRUIT);
                GameObject fruit1 = SRBehaviour.InstantiateActor(fruitPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), catcherA.transform.position, Quaternion.identity);
                yield return null;
                Collider fruitCol1 = fruit1.GetComponent<Collider>();
                VerifyDepotSnare(fruitCol1 != null, "fruit collider present");

                var onEnter = AccessTools.Method(typeof(SiloCatcher), "OnTriggerEnter");
                onEnter.Invoke(catcherA, new object[] { fruitCol1 });
                yield return null;

                WarpDepotModel primary = ResolvePrimaryDepot(sites, depotA);
                VerifyDepotSnare(primary.ammo != null && primary.ammo.slots != null && primary.ammo.slots[0] != null && primary.ammo.slots[0].count == 1, "deposit into depot A sets primary count to 1");

                // Sync depot state to guest view
                hostToGuest.Clear();
                host.SendDepots(scene, true, null);
                int depotSyncCount = hostToGuest.Count;
                VerifyDepotSnare(depotSyncCount >= 2, "SendDepots emitted frames for both linked depots");

                // 2. Withdraw 1 from depot B via real TryTakeFromCatcher entry point on guest
                active = guest;
                GuestVacuumActive = true;
                guestSession = guest;
                guest.nextSiloTake = 0f;
                guestToHost.Clear();

                WeaponVacuum vac = scene.Player == null ? null : scene.Player.GetComponentInChildren<WeaponVacuum>();
                var tryTakeMethod = AccessTools.Method(typeof(RanchSession), "TryTakeFromCatcher");
                object[] takeArgs = new object[] { scene, catcherB, vac, Time.realtimeSinceStartup };
                bool takeResult = (bool)tryTakeMethod.Invoke(guest, takeArgs);
                if (!takeResult)
                {
                    Debug.Log("[DEPOT-SNARE] DIAG isSync=" + guest.IsSynchronized
                        + " running=" + guest.IsRunning
                        + " vacNull=" + (vac == null)
                        + " storageField=" + (SiloCatcherStorageField != null)
                        + " linkedModelField=" + (LinkedDepotModelField != null)
                        + " linkedNull=" + (SiloCatcherStorageField == null || (SiloCatcherStorageField.GetValue(catcherB) as LinkedSiloStorage) == null)
                        + " slotCount=" + ((primary.ammo != null && primary.ammo.slots != null && primary.ammo.slots[0] != null) ? primary.ammo.slots[0].count : -1)
                        + " couldAdd=" + (scene.PlayerState != null && scene.PlayerState.Ammo != null && scene.PlayerState.Ammo.CouldAddToSlot(Identifiable.Id.POGO_FRUIT)));
                }
                VerifyDepotSnare(takeResult, "guest TryTakeFromCatcher accepted depot B");
                VerifyDepotSnare(guestToHost.Count == 1, "guest emitted exactly 1 DepotAction packet");

                byte[] capturedWithdraw = guestToHost[0];
                CoopFrame withdrawFrame;
                VerifyDepotSnare(CoopFrame.TryDecode(capturedWithdraw, true, out withdrawFrame) && withdrawFrame.Action == CoopAction.DepotAction, "decoded guest DepotAction");

                // Process on host
                active = host;
                GuestVacuumActive = false;
                guestSession = null;
                bool hostAccepted = host.ReceiveDepotAction(scene, 2, withdrawFrame);
                VerifyDepotSnare(hostAccepted, "host accepted withdraw from depot B");

                int depotCountAfter = (primary.ammo.slots[0] == null ? 0 : primary.ammo.slots[0].count);
                int bagCountAfter = GetGuestBagCount(host.bags[2], Identifiable.Id.POGO_FRUIT);
                VerifyDepotSnare(depotCountAfter == 0 && bagCountAfter == 1, "conservation after B withdraw: depot=0 bag=1");

                // Replay same withdraw packet -> rejected
                bool replayAccepted = host.ReceiveDepotAction(scene, 2, withdrawFrame);
                VerifyDepotSnare(!replayAccepted && GetGuestBagCount(host.bags[2], Identifiable.Id.POGO_FRUIT) == 1, "replayed DepotAction rejected");

                // 3. Full bag rejection: put 1 fruit back into primary, fill guest bag to capacity, try withdraw
                primary.ammo.slots[0] = new Ammo.Slot(Identifiable.Id.POGO_FRUIT, 1);
                var counts = GetGuestBagCounts(host.bags[2]);
                counts[Identifiable.Id.POGO_FRUIT] = (byte)GetGuestBagCapacity(scene);

                active = guest;
                GuestVacuumActive = true;
                guestSession = guest;
                guest.nextSiloTake = 0f;
                guestToHost.Clear();

                // Even if a packet arrives when bag is full, host must refuse and keep depot count == 1
                var fullPayload = new DepotActionPayload
                {
                    SiteId = depotB.siteId,
                    GadgetCode = (int)depotB.ident,
                    Op = DepotActionPayload.OpWithdraw,
                    IdentCode = (int)Identifiable.Id.POGO_FRUIT,
                    Amount = 1
                };
                var fullFrame = new CoopFrame
                {
                    Action = CoopAction.DepotAction,
                    Session = host.session,
                    Region = host.lastRegion,
                    Sequence = withdrawFrame.Sequence + 1,
                    Data = fullPayload.Encode()
                };
                active = host;
                GuestVacuumActive = false;
                guestSession = null;
                bool fullRejected = !host.ReceiveDepotAction(scene, 2, fullFrame);
                VerifyDepotSnare(fullRejected && primary.ammo.slots[0] != null && primary.ammo.slots[0].count == 1, "full guest bag rejected without deducting depot");

                // 4. Reject client-initiated remote OpDeposit
                var depositPayload = new DepotActionPayload
                {
                    SiteId = depotA.siteId,
                    GadgetCode = (int)depotA.ident,
                    Op = DepotActionPayload.OpDeposit,
                    IdentCode = (int)Identifiable.Id.POGO_FRUIT,
                    Amount = 1
                };
                var depositFrame = new CoopFrame
                {
                    Action = CoopAction.DepotAction,
                    Session = host.session,
                    Region = host.lastRegion,
                    Sequence = withdrawFrame.Sequence + 2,
                    Data = depositPayload.Encode()
                };
                VerifyDepotSnare(!host.ReceiveDepotAction(scene, 2, depositFrame), "remote OpDeposit rejected in favor of physical release");

                // 5. Snare baiting & occupied protection via real GordoSnare.OnTriggerEnter
                GameObject bait1 = SRBehaviour.InstantiateActor(lookup.GetPrefab(Identifiable.Id.POGO_FRUIT), scene.RegionRegistry.GetCurrentRegionSetId(), snareComp.transform.position, Quaternion.identity);
                yield return null;
                snareComp.OnTriggerEnter(bait1.GetComponent<Collider>());
                VerifyDepotSnare(snareC.baitTypeId == Identifiable.Id.POGO_FRUIT, "snare accepted first bait");

                GameObject bait2 = SRBehaviour.InstantiateActor(lookup.GetPrefab(Identifiable.Id.CARROT_VEGGIE), scene.RegionRegistry.GetCurrentRegionSetId(), snareComp.transform.position, Quaternion.identity);
                yield return null;
                snareComp.OnTriggerEnter(bait2.GetComponent<Collider>());
                VerifyDepotSnare(snareC.baitTypeId == Identifiable.Id.POGO_FRUIT, "occupied snare refused second bait overwrite");
                Destroyer.DestroyActor(bait2, "DepotSnareE2EProbe.cleanup");

                // Reject client-initiated remote SnareAction
                var snareAction = new CoopFrame
                {
                    Action = CoopAction.SnareAction,
                    Session = host.session,
                    Region = host.lastRegion,
                    Sequence = 1,
                    Data = new SnareActionPayload
                    {
                        SiteId = snareC.siteId,
                        GadgetCode = (int)snareC.ident,
                        Op = SnareActionPayload.OpSetBait,
                        BaitTypeId = (int)Identifiable.Id.CARROT_VEGGIE
                    }.Encode()
                };
                VerifyDepotSnare(!host.ReceiveSnareAction(scene, 2, snareAction), "remote SnareAction rejected in favor of physical release");
            }
            finally
            {
                active = null;
                guestSession = null;
                GuestVacuumActive = false;
                if (modelA.attached != null && modelA.attached.transform != null)
                    scene.GameModel.DestroyGadgetModel(siteA, modelA.attached.transform.gameObject);
                if (modelB.attached != null && modelB.attached.transform != null)
                    scene.GameModel.DestroyGadgetModel(siteB, modelB.attached.transform.gameObject);
                if (modelC.attached != null && modelC.attached.transform != null)
                    scene.GameModel.DestroyGadgetModel(siteC, modelC.attached.transform.gameObject);
            }
        }

        private static List<string> FindEmptyGadgetSites(SceneContext scene, int needed)
        {
            List<string> result = new List<string>();
            if (scene == null || scene.GameModel == null) return result;
            foreach (var entry in scene.GameModel.AllGadgetSites().OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                GadgetSiteModel site = entry.Value;
                if (site != null && site.attached == null && site.transform != null && site.transform.gameObject.activeInHierarchy)
                {
                    result.Add(entry.Key);
                    if (result.Count >= needed) break;
                }
            }
            return result;
        }
    }
}
