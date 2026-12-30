// Batch 31b STRICT REWORK probe for Mochi's Manor QUICKSILVER_PLORT delivery (F12/Z11).
// Closes all three audit gaps from Batch 31:
//   1. Proves directly with sp=QUICKSILVER_PLORT & slot0=10 that legacy tempGuestBag.Release returns FALSE.
//   2. Proves replay rejection with NON-ZERO inventory (replays seq=1 while slot0==9 > 0 -> slot0 stays 9!).
//   3. ZERO manual WorldMessage.Currency crafting: relies exclusively on host RanchSession.Tick(true) broadcast.
// Compiled only with -PairTest. Preserves Valley31MochiDeliveryPairProbe.cs and all prior probes untouched.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeValley31bReworkPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[VALLEY31B] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley31bReworkPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VALLEY31B] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V31bHostReady = 247;
        private const byte V31bGuestReady = 248;
        private const byte V31bWorld = 249;
        private const byte V31bCoop = 250;
        private const byte V31bPhase = 251;
        private const byte V31bDone = 252;

        private static void VerifyV31b(bool ok, string msg)
        {
            if (!ok) throw new Exception("[VALLEY31B] " + msg);
            Debug.Log("[VALLEY31B] OK " + msg);
        }

        private static void V31bSendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = V31bPhase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static void V31bDrain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            SceneContext scene,
            ref int releaseRecv,
            ref int deliveryFxRecv,
            ref int rewardFxRecv,
            ref int currencyRecv,
            Queue<string> phases,
            ref bool doneFlag,
            List<WorldFrame> capturedReleases,
            ref bool replayTestedNonZero,
            ref int slotBeforeReplay,
            ref int slotAfterReplay)
        {
            while (socket.Available > 0)
            {
                IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                byte[] pkt;
                try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                if (pkt == null || pkt.Length == 0) continue;
                byte tag = pkt[0];
                if (tag == V31bDone) { doneFlag = true; continue; }
                if (tag == V31bPhase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                if (tag == V31bWorld && pkt.Length > 1)
                {
                    byte[] raw = new byte[pkt.Length - 1];
                    Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                    WorldFrame wf;
                    if (WorldFrame.TryDecode(raw, out wf))
                    {
                        if (isHost && wf.Kind == WorldMessage.Release)
                        {
                            releaseRecv++;
                            capturedReleases.Add(wf);
                            Ammo vAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
                            test.Receive(2UL, wf);
                            // Right after the very first valid shot (seq=1, slot0==9 > 0), REPLAY seq=1 with NON-ZERO inventory!
                            if (!replayTestedNonZero && vAmmo != null && vAmmo.GetSlotCount(0) > 0 && capturedReleases.Count == 1)
                            {
                                replayTestedNonZero = true;
                                slotBeforeReplay = vAmmo.GetSlotCount(0);
                                test.Receive(2UL, capturedReleases[0]);
                                slotAfterReplay = vAmmo.GetSlotCount(0);
                                Debug.Log("[VALLEY31B] HOST NONZERO_REPLAY seq=" + capturedReleases[0].Sequence +
                                    " sp=" + (Identifiable.Id)capturedReleases[0].Species +
                                    " slot0=" + slotBeforeReplay + "->" + slotAfterReplay);
                            }
                            continue;
                        }
                        if (!isHost && wf.Kind == WorldMessage.Currency)
                        {
                            currencyRecv++;
                            Debug.Log("[VALLEY31B] GUEST CURRENCY_RX currency=" + wf.Currency + " count=" + currencyRecv);
                        }
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                    continue;
                }
                if (tag == V31bCoop && pkt.Length > 1)
                {
                    byte[] raw = new byte[pkt.Length - 1];
                    Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(raw, isHost, out cf))
                    {
                        if (!isHost && cf.Action == CoopAction.Effect)
                        {
                            Effect ek = (Effect)(cf.Value & 255);
                            if (ek == Effect.Delivery) deliveryFxRecv++;
                            if (ek == Effect.DeliveryReward)
                            {
                                rewardFxRecv++;
                                Debug.Log("[VALLEY31B] GUEST REWARD_FX amount=" + (cf.Value >> 8) + " seq=" + cf.Sequence + " count=" + rewardFxRecv);
                            }
                        }
                        if (!isHost && cf.Action == CoopAction.ValleyState)
                            test.ReceiveValleyState(scene, cf);
                        else
                            test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                    }
                    continue;
                }
            }
        }

        internal static IEnumerator TestValley31bReworkPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyV31b(MultiplayerProfile.Isolated, role + " isolated profile active");
            VerifyV31b(scene != null && scene.Player != null && scene.GameModel != null && scene.ExchangeDirector != null, role + " scene ready");

            Ammo defaultAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
            Vector3 homePos = scene.Player.transform.position;
            if (isHost)
            {
                defaultAmmo.MaybeAddToSlot(Identifiable.Id.PINK_PLORT, null);
                defaultAmmo.MaybeAddToSlot(Identifiable.Id.PINK_PLORT, null);
            }
            else
            {
                defaultAmmo.MaybeAddToSlot(Identifiable.Id.CARROT_VEGGIE, null);
                defaultAmmo.MaybeAddToSlot(Identifiable.Id.CARROT_VEGGIE, null);
                defaultAmmo.MaybeAddToSlot(Identifiable.Id.CARROT_VEGGIE, null);
            }

            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            VerifyV31b(valleyDest != null, role + " found VALLEY TeleportDestination");
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
            float deadlineEnter = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < deadlineEnter && scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY)
                yield return null;
            yield return new WaitForSeconds(0.5f);
            VerifyV31b(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY, role + " entered real VALLEY");

            string accDump;
            ExchangeAcceptor mochiAcc = V31FindMochiAcceptor(out accDump);
            VerifyV31b(mochiAcc != null, role + " found real MOCHI_RECUR ExchangeAcceptor");
            Vector3 accPos = mochiAcc.transform.position;
            Vector3 standPos = accPos + mochiAcc.transform.forward * 2.6f;
            RaycastHit gh;
            if (Physics.Raycast(standPos + Vector3.up * 3f, Vector3.down, out gh, 10f, ~0, QueryTriggerInteraction.Ignore))
                standPos = gh.point;
            else
                standPos = accPos + new Vector3(0f, -1.2f, 2.6f);
            tp.TeleportTo(standPos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            yield return new WaitForSeconds(0.5f);
            scene.PlayerState.SetAmmoMode(PlayerState.AmmoMode.NIMBLE_VALLEY);
            Vector3 eyePos = standPos + Vector3.up * 1.55f;

            Action<byte[]> taggedSend = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wfTmp;
                if (WorldFrame.TryDecode(raw, out wfTmp))
                {
                    byte[] wrap = new byte[raw.Length + 1];
                    wrap[0] = V31bWorld;
                    Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                    send(wrap);
                    return;
                }
                CoopFrame cfTmp;
                if (CoopFrame.TryDecode(raw, !isHost, out cfTmp))
                {
                    byte[] wrap = new byte[raw.Length + 1];
                    wrap[0] = V31bCoop;
                    Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                    send(wrap);
                    return;
                }
                send(raw);
            };

            RanchSession test = EcoSession(scene, isHost, taggedSend);
            test.session = 3102u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.VALLEY;
            FieldInfo hostField = AccessTools.Field(typeof(RanchSession), "host");
            if (hostField != null) hostField.SetValue(test, isHost);

            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar guestAv = null;
            active = test;
            if (!isHost)
            {
                GuestVacuumActive = true;
                guestSession = test;
                test.link.Acknowledge();
                test.link.SetSnapshot(Time.realtimeSinceStartup);
            }
            else
            {
                GuestVacuumActive = false;
                guestSession = null;
            }

            int releaseRecv = 0, deliveryFxRecv = 0, rewardFxRecv = 0, currencyRecv = 0;
            bool replayTestedNonZero = false;
            int slotBeforeReplay = -1, slotAfterReplay = -1;
            Queue<string> phases = new Queue<string>();
            bool doneFlag = false;
            List<WorldFrame> capturedReleases = new List<WorldFrame>();
            Ammo valleyAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);

            try
            {
                if (isHost)
                {
                    guestAv = new RemoteAvatar("Guest31b");
                    guestAv.SetNearby(true);
                    uint pseq = 1;
                    guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = pseq, Region = (byte)test.lastRegion }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;
                    test.bags[2UL] = new GuestBag();
                    test.OnTempAmmoPeerRegionChanged(2UL, (int)RegionRegistry.RegionSetId.VALLEY);

                    bool guestReady = false;
                    float nextPing = 0f;
                    float dl = Time.realtimeSinceStartup + 30f;
                    while (!guestReady)
                    {
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { V31bHostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V31bGuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[VALLEY31B] host wait guestReady timeout");
                        yield return null;
                    }

                    WorldModel wm = AccessTools.Field(typeof(ExchangeDirector), "worldModel").GetValue(scene.ExchangeDirector) as WorldModel;
                    VerifyV31b(wm != null, "host ExchangeDirector.worldModel ready");
                    if (!wm.currOffers.ContainsKey(ExchangeDirector.OfferType.MOCHI_RECUR))
                    {
                        MethodInfo createMochi = AccessTools.Method(typeof(ExchangeDirector), "CreateMochiRecurOffer", Type.EmptyTypes);
                        wm.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR] = (ExchangeDirector.Offer)createMochi.Invoke(scene.ExchangeDirector, null);
                    }
                    int required = wm.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR].requests[0].count;
                    int curBefore = scene.PlayerState.GetCurrency();
                    guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = ++pseq, Region = (byte)test.lastRegion }, Time.realtimeSinceStartup);
                    V31SetSlot0Count(valleyAmmo, required);

                    // 1. Direct proof of the pre-fix disconnect with sp=QUICKSILVER_PLORT and slot0=10:
                    GuestBag legacyTempBag = test.GetActiveBagForPlayer(2UL);
                    bool legacyAccepted = legacyTempBag.Release(scene, standPos, new WorldFrame
                    {
                        Kind = WorldMessage.Release,
                        Session = test.session,
                        Sequence = 1,
                        Species = (short)Identifiable.Id.QUICKSILVER_PLORT,
                        X = 1f, Y = 0f, Z = 0f
                    }, 2UL);
                    VerifyV31b(!legacyAccepted && valleyAmmo.GetSlotCount(0) == required,
                        "PRE-FIX PROOF: legacy tempBag.Release(QUICKSILVER_PLORT) returned False with slot0=" + required);
                    // Reset legacyTempBag release seq by replacing temp bag before real guest shots.
                    test.tempGuestBags[2UL] = new GuestBag();

                    // Initial sync via real host Tick(true) + ledger!
                    test.SyncHostValleyPlortLedger(scene, true);
                    test.nextWorldState = 0f;
                    test.Tick(true);

                    V31bSendPhase(send, "FIRE_ALL");
                    float t0 = Time.realtimeSinceStartup;
                    float nextPose = 0f;
                    while (Time.realtimeSinceStartup - t0 < 8.5f)
                    {
                        if (Time.realtimeSinceStartup >= nextPose)
                        {
                            guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = ++pseq, Region = (byte)test.lastRegion }, Time.realtimeSinceStartup);
                            nextPose = Time.realtimeSinceStartup + 0.1f;
                        }
                        V31bDrain(socket, true, test, scene, ref releaseRecv, ref deliveryFxRecv, ref rewardFxRecv, ref currencyRecv, phases, ref doneFlag, capturedReleases, ref replayTestedNonZero, ref slotBeforeReplay, ref slotAfterReplay);
                        // Real production Tick broadcasts Currency/Balance automatically when currency != lastCurrency!
                        test.Tick(true);
                        if (scene.PlayerState.GetCurrency() > curBefore) break;
                        yield return new WaitForFixedUpdate();
                    }
                    // Let real Tick(true) broadcast the new currency (NO manual WorldMessage.Currency packet!).
                    float settle = Time.realtimeSinceStartup;
                    while (Time.realtimeSinceStartup - settle < 0.8f)
                    {
                        test.Tick(true);
                        yield return null;
                    }
                    int curAfter = scene.PlayerState.GetCurrency();
                    int slotAfter = valleyAmmo.GetSlotCount(0);
                    VerifyV31b(replayTestedNonZero && slotBeforeReplay > 0 && slotAfterReplay == slotBeforeReplay,
                        "NON-ZERO REPLAY BLOCKED: slot0 stayed " + slotBeforeReplay + "->" + slotAfterReplay);
                    VerifyV31b(releaseRecv == required && slotAfter == 0,
                        "all " + required + " QUICKSILVER_PLORT consumed (releaseRecv=" + releaseRecv + ", slot0=" + slotAfter + ")");
                    VerifyV31b(curAfter > curBefore, "native Awarder credited Newbucks (" + curBefore + "->" + curAfter + ")");

                    // Re-entry / HOME DEFAULT conservation.
                    scene.PlayerState.SetAmmoMode(PlayerState.AmmoMode.DEFAULT);
                    tp.TeleportTo(homePos, RegionRegistry.RegionSetId.HOME, null, false, false);
                    test.OnTempAmmoPeerRegionChanged(2UL, (int)RegionRegistry.RegionSetId.HOME);
                    VerifyV31b(defaultAmmo.GetCount(Identifiable.Id.PINK_PLORT) == 2, "host HOME DEFAULT PINK_PLORT==2 untouched");

                    V31bSendPhase(send, "DONE_CHECK");
                    yield return new WaitForSeconds(0.4f);
                    send(new byte[] { V31bDone });
                }
                else
                {
                    bool hostReady = false;
                    float dl = Time.realtimeSinceStartup + 30f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V31bHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[VALLEY31B] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { V31bGuestReady });

                    string curPhase = null;
                    dl = Time.realtimeSinceStartup + 25f;
                    while (curPhase != "FIRE_ALL")
                    {
                        V31bDrain(socket, false, test, scene, ref releaseRecv, ref deliveryFxRecv, ref rewardFxRecv, ref currencyRecv, phases, ref doneFlag, capturedReleases, ref replayTestedNonZero, ref slotBeforeReplay, ref slotAfterReplay);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[VALLEY31B] guest wait FIRE_ALL timeout");
                        yield return null;
                    }
                    dl = Time.realtimeSinceStartup + 4f;
                    while (valleyAmmo.GetSlotCount(0) < 1 && Time.realtimeSinceStartup < dl)
                    {
                        V31bDrain(socket, false, test, scene, ref releaseRecv, ref deliveryFxRecv, ref rewardFxRecv, ref currencyRecv, phases, ref doneFlag, capturedReleases, ref replayTestedNonZero, ref slotBeforeReplay, ref slotAfterReplay);
                        yield return null;
                    }
                    int gCurBefore = scene.PlayerState.GetCurrency();
                    int gSlotBefore = valleyAmmo.GetSlotCount(0);
                    VerifyV31b(gSlotBefore >= 1, "guest received synced QUICKSILVER_PLORT slot0=" + gSlotBefore);

                    scene.PlayerState.Ammo.SetAmmoSlot(0);
                    WeaponVacuum guestVac = scene.Player.GetComponentInChildren<WeaponVacuum>(true);
                    for (int s = 0; s < gSlotBefore; s++)
                    {
                        V31AimAt(eyePos, accPos);
                        AllowLocalExpel(guestVac);
                        yield return new WaitForSeconds(0.35f);
                        V31bDrain(socket, false, test, scene, ref releaseRecv, ref deliveryFxRecv, ref rewardFxRecv, ref currencyRecv, phases, ref doneFlag, capturedReleases, ref replayTestedNonZero, ref slotBeforeReplay, ref slotAfterReplay);
                    }
                    dl = Time.realtimeSinceStartup + 20f;
                    while (curPhase != "DONE_CHECK" && !doneFlag)
                    {
                        V31bDrain(socket, false, test, scene, ref releaseRecv, ref deliveryFxRecv, ref rewardFxRecv, ref currencyRecv, phases, ref doneFlag, capturedReleases, ref replayTestedNonZero, ref slotBeforeReplay, ref slotAfterReplay);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[VALLEY31B] guest wait DONE_CHECK timeout");
                        yield return null;
                    }
                    yield return new WaitForSeconds(0.2f);
                    V31bDrain(socket, false, test, scene, ref releaseRecv, ref deliveryFxRecv, ref rewardFxRecv, ref currencyRecv, phases, ref doneFlag, capturedReleases, ref replayTestedNonZero, ref slotBeforeReplay, ref slotAfterReplay);
                    int gCurAfter = scene.PlayerState.GetCurrency();
                    int gSlotAfter = valleyAmmo.GetSlotCount(0);
                    Debug.Log("[VALLEY31B] GUEST FINAL slot0=" + gSlotBefore + "->" + gSlotAfter +
                        " currency=" + gCurBefore + "->" + gCurAfter +
                        " deliveryFxRecv=" + deliveryFxRecv + " rewardFxRecv=" + rewardFxRecv + " currencyRecv=" + currencyRecv);
                    VerifyV31b(gSlotAfter == 0, "guest synced slot0==0");
                    VerifyV31b(gCurAfter > gCurBefore && currencyRecv >= 1,
                        "guest received natural Tick Currency broadcast (" + gCurBefore + "->" + gCurAfter + ", rx=" + currencyRecv + ")");
                    VerifyV31b(deliveryFxRecv == gSlotBefore, "guest received all Effect.Delivery events (" + deliveryFxRecv + "/" + gSlotBefore + ")");
                    VerifyV31b(rewardFxRecv == 1, "guest received EXACTLY 1 Effect.DeliveryReward popup event (got " + rewardFxRecv + ")");
                    scene.PlayerState.SetAmmoMode(PlayerState.AmmoMode.DEFAULT);
                    tp.TeleportTo(homePos, RegionRegistry.RegionSetId.HOME, null, false, false);
                    VerifyV31b(defaultAmmo.GetCount(Identifiable.Id.CARROT_VEGGIE) == 3, "guest HOME DEFAULT CARROT_VEGGIE==3 untouched");
                }
            }
            finally
            {
                if (isHost) send(new byte[] { V31bDone });
                if (guestAv != null) guestAv.Remove();
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }
    }
}
