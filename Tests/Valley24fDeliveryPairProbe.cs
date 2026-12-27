// Batch 24f STRICT TWO-PROCESS QUICKSILVER_PLORT delivery & double-spend protection probe (Z11).
// Compiled only with -PairTest. Preserves 24b, 24c, 24d, and 24e probes untouched.
// Verifies the SAME batch of QUICKSILVER_PLORT can only be credited and spent ONCE:
//   1. Both peers start with consistent legal baseline NIMBLE_VALLEY slot 0 = 4 (1 short of mochiRecurAmount=5).
//   2. Host delivers 5 plorts into vanilla ExchangeDirector.TryAccept(MOCHI_RECUR) while decrementing slot 0 (4->5->0 or 4->6->1).
//      (Uses real vanilla CreateMochiRecurOffer on a fresh test save, never spoofs reward results.)
//   3. Host SyncHostValleyPlortLedger broadcasts decremented hostTotal -> guest decrements slot 0 to match hostTotal EXACTLY.
//   4. Guest trying to submit the same batch locally via TryAccept is BLOCKED (SharedExchange.OwnsJobs) — zero double reward.
//   5. Replaying stale pre-delivery ValleyOpPlortCollected packet is REJECTED by sequence check.
//   6. Exiting to HOME and re-entering VALLEY preserves the post-delivery count (never restores pre-delivery count).
using System;
using System.Collections;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeValley24fDeliveryPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[VALLEY24F] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley24fDeliveryPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VALLEY24F] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V24fHostReady = 201;
        private const byte V24fGuestReady = 202;
        private const byte V24fPostDeliver = 203;
        private const byte V24fGuestVerified = 204;
        private const byte V24fHostDone = 205;

        private static void VerifyV24f(bool result, string label)
        {
            if (!result) throw new Exception("[VALLEY24F] " + label);
            Debug.Log("[VALLEY24F] OK " + label);
        }

        private static void SetValleySlot0Count(Ammo valleyAmmo, int target)
        {
            int cur = valleyAmmo.GetSlotCount(0);
            if (cur > target) valleyAmmo.Decrement(Identifiable.Id.QUICKSILVER_PLORT, cur - target);
            while (valleyAmmo.GetSlotCount(0) < target)
                if (!valleyAmmo.MaybeAddToSlot(Identifiable.Id.QUICKSILVER_PLORT, null)) break;
        }

        internal static IEnumerator TestValley24fDeliveryPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyV24f(scene != null && scene.Player != null && scene.PlayerState != null &&
                scene.ExchangeDirector != null && scene.RegionRegistry != null, role + " scene ready");

            Ammo valleyAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
            Ammo defaultAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            Vector3 homePos = scene.Player.transform.position;
            int startCurrency = scene.PlayerState.GetCurrency();

            // Legal consistent non-zero starting state: 9 QUICKSILVER_PLORT in NIMBLE_VALLEY slot 0 (1 shy of real mochiRecurAmount=10).
            SetValleySlot0Count(valleyAmmo, 9);
            VerifyV24f(valleyAmmo.GetSlotCount(0) == 9 && CountPlortInAmmo(defaultAmmo) == 0,
                role + " consistent baseline valleySlot0=9 defaultQs=0 currency=" + startCurrency);

            // Enter real VALLEY.
            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            VerifyV24f(valleyDest != null, role + " found real VALLEY TeleportDestination");
            tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
            float deadline = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < deadline && scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY)
                yield return null;
            VerifyV24f(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY, role + " entered real VALLEY");

            RanchSession test = EcoSession(scene, isHost, send);
            test.session = 2460;
            test.lastRegion = (int)RegionRegistry.RegionSetId.VALLEY;
            FieldInfo hostField = AccessTools.Field(typeof(RanchSession), "host");
            if (hostField != null) hostField.SetValue(test, isHost);

            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar guestAv = null;
            active = test;

            try
            {
                if (isHost)
                {
                    GuestVacuumActive = false;
                    guestAv = new RemoteAvatar("Guest24f");
                    guestAv.SetNearby(true);
                    guestAv.Apply(new WorldFrame
                    {
                        X = scene.Player.transform.position.x,
                        Y = scene.Player.transform.position.y,
                        Z = scene.Player.transform.position.z,
                        Sequence = 1,
                        Region = (byte)test.lastRegion
                    }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;
                    test.bags[2UL] = new GuestBag();

                    // Handshake.
                    bool guestReady = false;
                    float nextPing = 0f;
                    deadline = Time.realtimeSinceStartup + 25f;
                    while (!guestReady)
                    {
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { V24fHostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V24fGuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[VALLEY24F] host wait guestReady timeout");
                        yield return null;
                    }

                    // 1. Add 1 real earned plort (simulating QuicksilverPlortCollector completing 9->10) and sync to guest.
                    guestAv.Apply(new WorldFrame
                    {
                        X = scene.Player.transform.position.x,
                        Y = scene.Player.transform.position.y,
                        Z = scene.Player.transform.position.z,
                        Sequence = 2,
                        Region = (byte)test.lastRegion
                    }, Time.realtimeSinceStartup);
                    valleyAmmo.MaybeAddToSlot(Identifiable.Id.QUICKSILVER_PLORT, null);
                    VerifyV24f(valleyAmmo.GetSlotCount(0) == 10, "host reached 10 QUICKSILVER_PLORT before delivery");
                    test.SyncHostValleyPlortLedger(scene, true);
                    yield return new WaitForSeconds(0.25f);

                    // 2. Ensure vanilla MOCHI_RECUR offer exists via vanilla CreateMochiRecurOffer on fresh test save.
                    WorldModel wm = AccessTools.Field(typeof(ExchangeDirector), "worldModel").GetValue(scene.ExchangeDirector) as WorldModel;
                    VerifyV24f(wm != null, "host ExchangeDirector.worldModel ready");
                    if (!wm.currOffers.ContainsKey(ExchangeDirector.OfferType.MOCHI_RECUR))
                    {
                        MethodInfo createMochi = AccessTools.Method(typeof(ExchangeDirector), "CreateMochiRecurOffer", Type.EmptyTypes);
                        VerifyV24f(createMochi != null, "host resolved vanilla CreateMochiRecurOffer");
                        wm.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR] = (ExchangeDirector.Offer)createMochi.Invoke(scene.ExchangeDirector, null);
                    }
                    int beforeOfferProg = wm.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR].requests[0].progress;
                    int requiredAmount = wm.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR].requests[0].count;
                    Debug.Log("[VALLEY24F] host MOCHI_RECUR before: progress=" + beforeOfferProg + "/" + requiredAmount +
                        " slot0=" + valleyAmmo.GetSlotCount(0) + " currency=" + scene.PlayerState.GetCurrency());

                    // 3. Deliver all 5 plorts through vanilla ExchangeDirector.TryAccept(MOCHI_RECUR, QUICKSILVER_PLORT, awarders).
                    int accepted = 0;
                    for (int i = 0; i < requiredAmount; i++)
                    {
                        if (valleyAmmo.GetSlotCount(0) <= 0) break;
                        bool ok = scene.ExchangeDirector.TryAccept(ExchangeDirector.OfferType.MOCHI_RECUR, Identifiable.Id.QUICKSILVER_PLORT, new ExchangeDirector.Awarder[0]);
                        if (ok)
                        {
                            valleyAmmo.Decrement(Identifiable.Id.QUICKSILVER_PLORT, 1);
                            accepted++;
                        }
                    }
                    VerifyV24f(accepted == requiredAmount && valleyAmmo.GetSlotCount(0) == 0,
                        "host delivered " + accepted + "/" + requiredAmount + " via vanilla TryAccept(MOCHI_RECUR) -> slot0=0");
                    Debug.Log("[VALLEY24F] host MOCHI_RECUR after: accepted=" + accepted +
                        " slot0=" + valleyAmmo.GetSlotCount(0) + " currency=" + scene.PlayerState.GetCurrency() +
                        " defaultQs=" + CountPlortInAmmo(defaultAmmo));

                    // 4. Sync authoritative decremented total (0) to guest via SyncHostValleyPlortLedger.
                    guestAv.Apply(new WorldFrame
                    {
                        X = scene.Player.transform.position.x,
                        Y = scene.Player.transform.position.y,
                        Z = scene.Player.transform.position.z,
                        Sequence = 3,
                        Region = (byte)test.lastRegion
                    }, Time.realtimeSinceStartup);
                    test.SyncHostValleyPlortLedger(scene, false);
                    yield return new WaitForSeconds(0.15f);
                    send(new byte[] { V24fPostDeliver });

                    // 5. Re-send a STALE pre-delivery ValleyOpPlortCollected(count=10, seq=1) to verify replay rejection.
                    byte[] stalePayload = EncodeValleyFrame(ValleyOpPlortCollected, "plort", 1, false, 10.0, 0f);
                    byte[] stalePkt = new CoopFrame
                    {
                        Action = CoopAction.ValleyState,
                        Session = test.session,
                        Region = test.lastRegion,
                        Sequence = 1,
                        Data = stalePayload
                    }.Encode();
                    send(stalePkt);

                    // Wait for guest verification.
                    bool guestVerified = false;
                    deadline = Time.realtimeSinceStartup + 25f;
                    while (!guestVerified)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V24fGuestVerified) guestVerified = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[VALLEY24F] host wait guestVerified timeout");
                        yield return null;
                    }

                    // 6. Simulate exit HOME and re-enter VALLEY -> refresh must keep post-delivery count (0)!
                    tp.TeleportTo(homePos, RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return null;
                    tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
                    yield return null;
                    test.SendValleyStates(scene, true, 2UL);
                    yield return new WaitForSeconds(0.2f);
                    send(new byte[] { V24fHostDone });
                    VerifyV24f(valleyAmmo.GetSlotCount(0) == 0, "host slot0 stays 0 after exit+reenter");
                }
                else
                {
                    GuestVacuumActive = true;
                    bool hostReady = false;
                    deadline = Time.realtimeSinceStartup + 25f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V24fHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[VALLEY24F] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { V24fGuestReady });

                    // Receive 9->10 sync, then 10->0 delivery decrement sync, and reject stale seq=1 (count=10).
                    bool sawTen = false;
                    bool sawZero = false;
                    bool sawPostDeliver = false;
                    deadline = Time.realtimeSinceStartup + 30f;
                    while (!(sawPostDeliver && sawZero))
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V24fPostDeliver) { sawPostDeliver = true; continue; }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, false, out cf) && cf.Action == CoopAction.ValleyState)
                            {
                                bool ok = test.ReceiveValleyState(scene, cf);
                                int cur = valleyAmmo.GetSlotCount(0);
                                Debug.Log("[VALLEY24F] guest recv ValleyState seq=" + cf.Sequence + " ok=" + ok + " slot0=" + cur);
                                if (cur == 10) sawTen = true;
                                if (cur == 0) sawZero = true;
                            }
                        }
                        if (Time.realtimeSinceStartup > deadline)
                            throw new TimeoutException("[VALLEY24F] guest wait sync timeout sawTen=" + sawTen + " sawZero=" + sawZero + " slot0=" + valleyAmmo.GetSlotCount(0));
                        yield return null;
                    }
                    VerifyV24f(sawTen, "guest synced upward 9->10 on collection");
                    VerifyV24f(sawZero && valleyAmmo.GetSlotCount(0) == 0, "guest synced downward 10->0 after host delivery");

                    // Wait briefly to catch stale seq=1 (count=5) packet and verify it is rejected!
                    float staleWait = Time.realtimeSinceStartup + 0.5f;
                    while (Time.realtimeSinceStartup < staleWait)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, false, out cf) && cf.Action == CoopAction.ValleyState)
                            {
                                bool ok = test.ReceiveValleyState(scene, cf);
                                Debug.Log("[VALLEY24F] guest stale replay check seq=" + cf.Sequence + " ok=" + ok + " slot0=" + valleyAmmo.GetSlotCount(0));
                            }
                        }
                        yield return null;
                    }
                    VerifyV24f(valleyAmmo.GetSlotCount(0) == 0, "guest REJECTED stale pre-delivery replay (slot0 still 0)");

                    // Verify guest CANNOT double-submit the same batch locally via ExchangeDirector.TryAccept.
                    int curBefore = scene.PlayerState.GetCurrency();
                    bool guestTry = scene.ExchangeDirector.TryAccept(ExchangeDirector.OfferType.MOCHI_RECUR, Identifiable.Id.QUICKSILVER_PLORT, new ExchangeDirector.Awarder[0]);
                    VerifyV24f(!guestTry && scene.PlayerState.GetCurrency() == curBefore,
                        "guest duplicate TryAccept(MOCHI_RECUR) BLOCKED (currency unchanged " + curBefore + ")");
                    send(new byte[] { V24fGuestVerified });

                    // Exit to HOME and re-enter VALLEY, then verify host refresh keeps slot0 == 0!
                    tp.TeleportTo(homePos, RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return null;
                    tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
                    bool hostDone = false;
                    deadline = Time.realtimeSinceStartup + 20f;
                    while (!hostDone)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V24fHostDone) { hostDone = true; continue; }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, false, out cf) && cf.Action == CoopAction.ValleyState)
                                test.ReceiveValleyState(scene, cf);
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[VALLEY24F] guest wait hostDone timeout");
                        yield return null;
                    }
                    VerifyV24f(valleyAmmo.GetSlotCount(0) == 0 && CountPlortInAmmo(defaultAmmo) == 0,
                        "guest slot0 stays 0 after exit+reenter (defaultQs=0, no restore of old 5)");
                }
            }
            finally
            {
                if (guestAv != null) guestAv.Remove();
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }
    }
}
