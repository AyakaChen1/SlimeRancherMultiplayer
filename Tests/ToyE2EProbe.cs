// Offline 07 ToyShopUI & Ranch Chroma E2E probe, compiled only with -PairTest and run using disposable profiles.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;
using Progress = ProgressDirector.ProgressType;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeToyE2E(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[TOYE2E] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestToyE2E(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[TOYE2E] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte ToyE2ESignalGuestReady = 241;
        private const byte ToyE2ESignalHostDone = 242;
        private const byte ToyE2ESignalGuestDone = 243;

        private static void VerifyToyE2E(bool result, string label)
        {
            if (!result) throw new Exception("[TOYE2E] " + label);
            Debug.Log("[TOYE2E] OK " + label);
        }

        private static int CountActorsById(Identifiable.Id id)
        {
            int count = 0;
            Identifiable[] all = UnityEngine.Object.FindObjectsOfType<Identifiable>();
            for (int i = 0; i < all.Length; i++)
            {
                Identifiable ident = all[i];
                if (ident != null && ident.id == id) count++;
            }
            return count;
        }

        private static ToyShopUI BuildTestToyShopUI(ToyShopUIActivator activator, RegionRegistry.RegionSetId fallbackRegion)
        {
            GameObject go = new GameObject("SRMP_TestToyShopUI");
            go.SetActive(false);
            ToyShopUI shop = go.AddComponent<ToyShopUI>();
            if (activator != null && activator.ejector != null)
            {
                shop.ejectionPoint = activator.ejector;
                Region reg = activator.GetComponentInParent<Region>();
                shop.regionSetId = reg != null ? reg.setId : fallbackRegion;
                go.transform.position = activator.transform.position;
                go.transform.rotation = activator.transform.rotation;
            }
            else
            {
                GameObject ejector = new GameObject("SRMP_TestToyEjector");
                ejector.transform.SetParent(go.transform, false);
                shop.ejectionPoint = ejector;
                shop.regionSetId = fallbackRegion;
            }
            return shop;
        }

        internal static IEnumerator TestToyE2E(SceneContext scene, bool host, Action<byte[]> send, UdpClient socket)
        {
            VerifyToyE2E(scene != null && scene.GameModel != null && scene.Player != null && scene.PlayerState != null,
                "scene initialized");

            RanchSession test = EcoSession(scene, host, send);
            test.session = 707;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;

            int toyPrice;
            Identifiable.Id toyId = PickAffordableToy(scene, out toyPrice);
            VerifyToyE2E(toyId != Identifiable.Id.NONE && toyPrice > 0, "picked affordable toy " + toyId + " price=" + toyPrice);

            int startCurrency = toyPrice * 3 + 500;
            RanchDirector.Palette targetPalette = RanchDirector.Palette.PALETTE05;
            if (scene.GameModel.GetRanchModel() != null)
            {
                RanchDirector.Palette currentHouse;
                if (scene.GameModel.GetRanchModel().selectedPalettes.TryGetValue(RanchDirector.PaletteType.HOUSE, out currentHouse) &&
                    currentHouse == targetPalette)
                    targetPalette = RanchDirector.Palette.PALETTE06;
            }

            scene.ProgressDirector.SetProgress(Progress.CORPORATE_PARTNER, 8);
            yield return null;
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
                        if (!activator.gameObject.activeInHierarchy)
                        {
                            Transform root = activator.transform;
                            while (root.parent != null && !root.parent.gameObject.activeSelf) root = root.parent;
                            root.gameObject.SetActive(true);
                            activator.gameObject.SetActive(true);
                        }
                        break;
                    }
                }
            }
            VerifyToyE2E(activator != null && activator.ejector != null, "found real scene ToyShopUIActivator");
            RegionRegistry.RegionSetId shopRegion = RegionRegistry.RegionSetId.HOME;
            Region reg = activator.GetComponentInParent<Region>();
            if (reg != null) shopRegion = reg.setId;

            MethodInfo buyToyMethod = AccessTools.Method(typeof(ToyShopUI), "BuyToy",
                new Type[] { typeof(Identifiable.Id), typeof(int) });
            VerifyToyE2E(buyToyMethod != null, "found ToyShopUI.BuyToy");

            if (host)
            {
                test.lastRegion = (int)shopRegion;
                scene.ProgressDirector.SetProgress(Progress.CORPORATE_PARTNER, 8);
                scene.GameModel.GetPlayerModel().currency = startCurrency;
                test.MoveBuyer(activator.transform.position);

                int initialToys = CountActorsById(toyId);
                bool guestReady = false;
                byte[] capturedBuyPacket = null;
                bool hostBuyProcessed = false;
                bool farRejected = false;
                bool guestDone = false;
                float deadline = Time.realtimeSinceStartup + 45f;

                while (!guestDone && Time.realtimeSinceStartup < deadline)
                {
                    test.MoveBuyer(activator.transform.position);
                    while (socket.Available > 0)
                    {
                        IPEndPoint ep = null;
                        byte[] data = socket.Receive(ref ep);
                        if (data == null || data.Length == 0) continue;
                        if (data.Length == 1 && data[0] == ToyE2ESignalGuestReady)
                        {
                            guestReady = true;
                            continue;
                        }
                        if (data.Length == 1 && data[0] == ToyE2ESignalGuestDone)
                        {
                            guestDone = true;
                            continue;
                        }
                        if (data[0] == CoopFrame.Kind)
                        {
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(data, true, out cf) && cf.Action == CoopAction.ToyBuy)
                            {
                                // First test far-away rejection using a real BuyToy packet with a moved peer position.
                                if (!farRejected)
                                {
                                    Vector3 farPos = activator.transform.position + new Vector3(100f, 0f, 100f);
                                    test.MoveBuyer(farPos);
                                    bool farAccepted = test.ReceiveToyBuy(scene, 2, cf);
                                    VerifyToyE2E(!farAccepted, "host rejected ToyBuy when guest is far from real shop");
                                    VerifyToyE2E(scene.PlayerState.GetCurrency() == startCurrency,
                                        "far-away ToyBuy did not deduct currency");
                                    VerifyToyE2E(CountActorsById(toyId) == initialToys,
                                        "far-away ToyBuy did not spawn toy");
                                    test.lastToyBuySeqByPeer.Remove(2);
                                    test.MoveBuyer(activator.transform.position);
                                    farRejected = true;
                                }

                                capturedBuyPacket = data;
                                test.ReceiveCoop(2, cf);
                                hostBuyProcessed = true;

                                int afterBuyCurrency = scene.PlayerState.GetCurrency();
                                int afterBuyToys = CountActorsById(toyId);
                                VerifyToyE2E(afterBuyCurrency == startCurrency - toyPrice,
                                    "host charged exactly once: " + afterBuyCurrency + " == " + (startCurrency - toyPrice));
                                VerifyToyE2E(afterBuyToys == initialToys + 1,
                                    "host spawned exactly 1 toy: " + afterBuyToys + " == " + (initialToys + 1));

                                // Replay the EXACT real wire packet captured from guest ToyShopUI.BuyToy.
                                CoopFrame replay;
                                VerifyToyE2E(CoopFrame.TryDecode(capturedBuyPacket, true, out replay), "decoded real captured ToyBuy for replay");
                                test.ReceiveCoop(2, replay);
                                VerifyToyE2E(scene.PlayerState.GetCurrency() == startCurrency - toyPrice,
                                    "replayed ToyBuy did not double charge");
                                VerifyToyE2E(CountActorsById(toyId) == initialToys + 1,
                                    "replayed ToyBuy did not spawn second toy");

                                // Switch shared ranch chroma via vanilla RanchModel.SelectPalette (auto-marks dirty and sends).
                                RanchModel ranchModel = scene.GameModel.GetRanchModel();
                                VerifyToyE2E(ranchModel != null, "host RanchModel present");
                                ranchModel.SelectPalette(RanchDirector.PaletteType.HOUSE, targetPalette);

                                // Also ensure a full appearance push reaches the guest.
                                test.SendAppearance(scene, true, 2);

                                send(new byte[] { ToyE2ESignalHostDone });
                            }
                        }
                    }
                    if (!guestReady && Time.realtimeSinceStartup > deadline - 1f)
                        break;
                    yield return null;
                }

                VerifyToyE2E(farRejected, "far-away rejection case executed");
                VerifyToyE2E(hostBuyProcessed && capturedBuyPacket != null, "host received and processed real guest ToyBuy");
                VerifyToyE2E(guestDone, "guest confirmed ToyE2E receipt, balance, and chroma sync");
            }
            else
            {
                GuestVacuumActive = true;
                try
                {
                    test.lastRegion = (int)shopRegion;
                    scene.ProgressDirector.SetProgress(Progress.CORPORATE_PARTNER, 8);
                    scene.GameModel.GetPlayerModel().currency = startCurrency;
                    int initialGuestToys = CountActorsById(toyId);

                    // Tell host we are ready, then call the REAL ToyShopUI.BuyToy entry point.
                    send(new byte[] { ToyE2ESignalGuestReady });
                    yield return null;

                    ToyShopUI shopUI = BuildTestToyShopUI(activator, shopRegion);
                    try
                    {
                        buyToyMethod.Invoke(shopUI, new object[] { toyId, toyPrice });
                    }
                    finally
                    {
                        UnityEngine.Object.Destroy(shopUI.gameObject);
                    }

                    // Guest must NOT have deducted money or spawned a toy locally.
                    VerifyToyE2E(scene.PlayerState.GetCurrency() == startCurrency,
                        "guest did not locally deduct currency on BuyToy");
                    VerifyToyE2E(CountActorsById(toyId) == initialGuestToys,
                        "guest did not locally spawn toy on BuyToy");

                    bool receiptOk = false;
                    bool balanceSynced = false;
                    bool chromaSynced = false;
                    bool hostDone = false;
                    float deadline = Time.realtimeSinceStartup + 45f;

                    while (!(receiptOk && balanceSynced && chromaSynced && hostDone) && Time.realtimeSinceStartup < deadline)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint ep = null;
                            byte[] data = socket.Receive(ref ep);
                            if (data == null || data.Length == 0) continue;
                            if (data.Length == 1 && data[0] == ToyE2ESignalHostDone)
                            {
                                hostDone = true;
                                continue;
                            }
                            if (data[0] == CoopFrame.Kind)
                            {
                                CoopFrame cf;
                                if (!CoopFrame.TryDecode(data, false, out cf)) continue;
                                test.ReceiveCoop(test.transport.OwnerId, cf);
                                if (cf.Action == CoopAction.ToyReceipt && cf.Value == ToyReceiptSuccess)
                                    receiptOk = true;
                                if (cf.Action == CoopAction.AppearanceState)
                                {
                                    RanchModel rm = scene.GameModel.GetRanchModel();
                                    RanchDirector.Palette got;
                                    if (rm != null && rm.selectedPalettes.TryGetValue(RanchDirector.PaletteType.HOUSE, out got) &&
                                        got == targetPalette)
                                        chromaSynced = true;
                                }
                            }
                            else
                            {
                                WorldFrame wf;
                                if (WorldFrame.TryDecode(data, out wf) && wf.Kind == WorldMessage.Currency && wf.Session == test.session)
                                {
                                    ApplyBalance(scene, wf);
                                    if (scene.PlayerState.GetCurrency() == startCurrency - toyPrice)
                                        balanceSynced = true;
                                }
                            }
                        }
                        yield return null;
                    }

                    VerifyToyE2E(receiptOk, "guest received ToyReceipt(1)");
                    VerifyToyE2E(balanceSynced, "guest received synced balance " + (startCurrency - toyPrice));
                    VerifyToyE2E(chromaSynced, "guest RanchModel.selectedPalettes[HOUSE] == " + targetPalette);
                    send(new byte[] { ToyE2ESignalGuestDone });
                }
                finally
                {
                    GuestVacuumActive = false;
                }
            }
        }
    }
}
