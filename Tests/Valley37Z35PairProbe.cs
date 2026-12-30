// Batch 37 STRICT dual-process probe for Z35 (per-player QUICKSILVER_PLORT ownership +
// shared MOCHI_RECUR progress & single +200 reward) AND 36c exit recovery to DEFAULT with
// non-empty ordinary bags on both host and guest.
// Compiled only with -PairTest. Preserves all prior probes untouched.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using HarmonyLib;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeValley37Z35Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[Z35] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley37Z35Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[Z35] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte Z35HostHello = 249;
        private const byte Z35GuestHello = 250;
        private const byte Z35Ack = 251;
        private const byte Z35World = 252;
        private const byte Z35Coop = 253;
        private const byte Z35Phase = 254;
        private const byte Z35Done = 255;

        private static void VerifyZ35(bool ok, string msg)
        {
            if (!ok) throw new Exception("[Z35] " + msg);
            Debug.Log("[Z35] OK " + msg);
        }

        private static void Z35SendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = Z35Phase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static void Z35Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            SceneContext scene,
            ref int rewardFxRx,
            ref int rewardAmt,
            ref int currencyRx,
            ref bool peerHello,
            ref bool peerAck,
            ref bool peerDone,
            Queue<string> phases)
        {
            while (socket.Available > 0)
            {
                IPEndPoint ep = null;
                byte[] pkt;
                try { pkt = socket.Receive(ref ep); } catch (SocketException) { break; }
                if (pkt == null || pkt.Length == 0) continue;
                byte tag = pkt[0];
                if (tag == Z35HostHello || tag == Z35GuestHello) { peerHello = true; continue; }
                if (tag == Z35Ack) { peerAck = true; continue; }
                if (tag == Z35Done) { peerDone = true; continue; }
                if (tag == Z35Phase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                byte[] payload = new byte[pkt.Length - 1];
                Buffer.BlockCopy(pkt, 1, payload, 0, payload.Length);
                if (tag == Z35World)
                {
                    WorldFrame wf;
                    if (WorldFrame.TryDecode(payload, out wf))
                    {
                        if (!isHost && wf.Kind == WorldMessage.Currency)
                        {
                            currencyRx++;
                            Debug.Log("[Z35] GUEST CURRENCY_RX=" + wf.Currency + " (#" + currencyRx + ")");
                        }
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                }
                else if (tag == Z35Coop)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(payload, isHost, out cf))
                    {
                        if (!isHost && cf.Action == CoopAction.Effect)
                        {
                            Effect ek = (Effect)(cf.Value & 255);
                            if (ek == Effect.DeliveryReward)
                            {
                                rewardFxRx++;
                                rewardAmt = cf.Value >> 8;
                                Debug.Log("[Z35] GUEST REWARD_FX amt=" + rewardAmt + " (#" + rewardFxRx + ")");
                            }
                        }
                        test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                    }
                }
            }
        }

        internal static IEnumerator TestValley37Z35Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            VerifyZ35(scene.Player != null && scene.ExchangeDirector != null, role + " scene ready");

            // Seed NON-EMPTY ordinary DEFAULT bags (never empty!)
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

            // Unlock & enter VALLEY
            if (isHost)
            {
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_VALLEY, 1);
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_MOCHI_MISSIONS, 1);
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.ENTER_ZONE_MOCHI_RANCH, 1);
            }
            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            VerifyZ35(valleyDest != null, role + " found VALLEY TeleportDestination");
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
            float td = Time.realtimeSinceStartup + 20f;
            while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup < td)
                yield return null;
            yield return new WaitForSeconds(0.5f);

            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = Z35World;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                    return;
                }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = Z35Coop;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                }
            };
            RanchSession test = new RanchSession(new SteamPeerConnections(isHost, tagged));
            test.session = 3701u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.VALLEY;
            active = test;
            if (!isHost)
            {
                GuestVacuumActive = true;
                guestSession = test;
                test.guestProfile = true;
            }
            else
            {
                GuestVacuumActive = false;
                guestSession = null;
                test.bags[2UL] = new GuestBag();
                test.OnTempAmmoPeerRegionChanged(2UL, (int)RegionRegistry.RegionSetId.VALLEY);
            }

            int rewardFxRx = 0, rewardAmt = 0, currencyRx = 0;
            bool peerHello = false, peerAck = false, peerDone = false;
            var phases = new Queue<string>();

            float nextPing = 0f;
            float dl = Time.realtimeSinceStartup + 30f;
            while ((!peerHello || !peerAck) && Time.realtimeSinceStartup < dl)
            {
                if (Time.realtimeSinceStartup >= nextPing)
                {
                    send(new[] { isHost ? Z35HostHello : Z35GuestHello });
                    if (peerHello) send(new[] { Z35Ack });
                    nextPing = Time.realtimeSinceStartup + 0.2f;
                }
                Z35Drain(socket, isHost, test, scene, ref rewardFxRx, ref rewardAmt, ref currencyRx, ref peerHello, ref peerAck, ref peerDone, phases);
                yield return null;
            }
            VerifyZ35(peerHello && peerAck, role + " handshake");
            for (int k = 0; k < 5; k++) { send(new[] { isHost ? Z35HostHello : Z35GuestHello }); send(new[] { Z35Ack }); }

            Ammo valleyAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
            if (!isHost)
            {
                // Verify legacy whole-slot overwrite packet is strictly REJECTED!
                byte[] legacyOverwrite = EncodeValleyFrame(ValleyOpPlortCollected, "plort", 1, false, 99.0, 0f);
                bool accepted = test.ReceiveValleyState(scene, new CoopFrame
                {
                    Action = CoopAction.ValleyState,
                    Session = test.session,
                    Region = (int)RegionRegistry.RegionSetId.VALLEY,
                    Sequence = 50,
                    Data = legacyOverwrite
                });
                VerifyZ35(!accepted && valleyAmmo.GetSlotCount(0) == 0,
                    "legacy ValleyOpPlortCollected whole-slot overwrite rejected (slot0 stayed 0)");
            }

            if (isHost)
            {
                int startCur = scene.PlayerState.GetCurrency();
                // Establish guest avatar in VALLEY
                RemoteAvatar gav = new RemoteAvatar("Guest37");
                gav.SetNearby(true);
                gav.Apply(new WorldFrame { X = scene.Player.transform.position.x, Y = scene.Player.transform.position.y, Z = scene.Player.transform.position.z, Sequence = 1, Region = (byte)RegionRegistry.RegionSetId.VALLEY }, Time.realtimeSinceStartup);
                test.avatars[2UL] = gav;

                // 1) Host solo collect: 5 plorts for HOST ONLY (guest must stay 0!)
                for (int i = 0; i < 5; i++)
                    valleyAmmo.MaybeAddToSlot(Identifiable.Id.QUICKSILVER_PLORT, null);
                VerifyZ35(valleyAmmo.GetSlotCount(0) == 5 && test.GetGuestValleyPlortCount(2UL) == 0,
                    "host solo collect=5, guest still=0");

                // 2) Guest solo collect + CONTENTION on REAL NEGATIVE actorId=-192188!
                bool gHandled;
                bool gClaim1 = TryHostGuestClaimQuicksilver(gav, -192188L, Identifiable.Id.QUICKSILVER_PLORT, out gHandled);
                bool hClaimDup = test.TryClaimQuicksilverActor(-192188L);
                bool gClaimDup = TryHostGuestClaimQuicksilver(gav, -192188L, Identifiable.Id.QUICKSILVER_PLORT, out gHandled);
                VerifyZ35(gHandled && gClaim1 && !hClaimDup && !gClaimDup,
                    "contention on negative actorId=-192188: exactly 1 winner (zero duplication)");
                // Give guest 4 more distinct negative actors (total guest=5, host=5)
                for (long aid = -192187L; aid <= -192184L; aid++)
                    VerifyZ35(TryHostGuestClaimQuicksilver(gav, aid, Identifiable.Id.QUICKSILVER_PLORT, out gHandled), "guest claimed actor=" + aid);
                VerifyZ35(valleyAmmo.GetSlotCount(0) == 5 && test.GetGuestValleyPlortCount(2UL) == 5,
                    "split ledger verified: host=5, guest=5");

                // 2b) Verify >100 (105) and full cap 250 via dedicated ValleyOpPersonalPlort (never capped at 100!)
                test.guestValleyPlorts[2UL] = 105;
                test.SendGuestValleyPlortSync(2UL);
                test.guestValleyPlorts[2UL] = 250;
                test.SendGuestValleyPlortSync(2UL);
                bool overCap = test.AddGuestValleyPlort(2UL, 1);
                VerifyZ35(!overCap && test.GetGuestValleyPlortCount(2UL) == 250,
                    "cap 250 enforced (251 rejected)");
                // Restore back to 5 for shared delivery test
                test.guestValleyPlorts[2UL] = 5;
                test.SendGuestValleyPlortSync(2UL);

                // 3) Reconnect recovery: host unicasts guest's personal count (5), NOT host's!
                test.SendGuestValleyPlortSync(2UL);
                Z35SendPhase(send, "CHECK_SPLIT_AND_RECONNECT");

                float wCheck = Time.realtimeSinceStartup + 10f;
                while (!phases.Contains("GUEST_SPLIT_OK") && Time.realtimeSinceStartup < wCheck)
                {
                    test.Tick(true);
                    Z35Drain(socket, true, test, scene, ref rewardFxRx, ref rewardAmt, ref currencyRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
                VerifyZ35(phases.Contains("GUEST_SPLIT_OK"), "guest confirmed personal count=5 & reconnect");

                // Re-register & refresh guest avatar in avatars[] for Emit(Effect.DeliveryReward) presence window
                gav.SetNearby(true);
                gav.Apply(new WorldFrame { X = scene.Player.transform.position.x, Y = scene.Player.transform.position.y, Z = scene.Player.transform.position.z, Sequence = 2, Region = (byte)RegionRegistry.RegionSetId.VALLEY }, Time.realtimeSinceStartup);
                test.avatars[2UL] = gav;
                // 4) Shared MOCHI_RECUR delivery using REAL scene ExchangeAcceptor's Awarder[]!
                var wm = scene.GameModel.GetWorldModel();
                if (!wm.currOffers.ContainsKey(ExchangeDirector.OfferType.MOCHI_RECUR))
                {
                    MethodInfo createMochi = AccessTools.Method(typeof(ExchangeDirector), "CreateMochiRecurOffer");
                    if (createMochi != null)
                        wm.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR] = (ExchangeDirector.Offer)createMochi.Invoke(scene.ExchangeDirector, null);
                }
                int reqCount = wm.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR].requests[0].count;
                ExchangeDirector.Awarder[] awarders = new ExchangeDirector.Awarder[0];
                string accDump;
                ExchangeAcceptor mochiAcc = V31FindMochiAcceptor(out accDump);
                FieldInfo awardersF = AccessTools.Field(typeof(ExchangeAcceptor), "awarders");
                if (mochiAcc != null && awardersF != null)
                {
                    var aw = awardersF.GetValue(mochiAcc) as ExchangeDirector.Awarder[];
                    if (aw != null && aw.Length > 0) awarders = aw;
                }
                // Find REAL MOCHI_RECUR ExchangeAcceptor Awarder[] (no fake awarder!)
                VerifyZ35(awarders.Length > 0, "host found real MOCHI_RECUR ExchangeAcceptor awarders (" + awarders.Length + ")");
                Debug.Log("[Z35] host MOCHI_RECUR required=" + reqCount + " awarders=" + awarders.Length + " startCur=" + startCur);
                int hostDeliver = Math.Min(5, reqCount);
                for (int i = 0; i < hostDeliver; i++)
                {
                    bool okH = scene.ExchangeDirector.TryAccept(ExchangeDirector.OfferType.MOCHI_RECUR, Identifiable.Id.QUICKSILVER_PLORT, awarders);
                    VerifyZ35(okH, "host TryAccept #" + (i + 1));
                    valleyAmmo.Decrement(Identifiable.Id.QUICKSILVER_PLORT, 1);
                }
                VerifyZ35(valleyAmmo.GetSlotCount(0) == 0, "host slot0 emptied after 5 deliveries");
                // Guest contributes remaining 5 from guest's personal ledger -> reaches threshold 10 -> +200 ONCE!
                int guestDeliver = Math.Max(0, reqCount - hostDeliver);
                for (int i = 0; i < guestDeliver; i++)
                {
                    byte owned = test.GetGuestValleyPlortCount(2UL);
                    VerifyZ35(owned > 0, "guest owned > 0 before delivery #" + (i + 1));
                    bool okG = scene.ExchangeDirector.TryAccept(ExchangeDirector.OfferType.MOCHI_RECUR, Identifiable.Id.QUICKSILVER_PLORT, awarders);
                    VerifyZ35(okG, "guest TryAccept #" + (i + 1));
                    test.guestValleyPlorts[2UL] = (byte)(owned - 1);
                    test.SendGuestValleyPlortSync(2UL);
                }
                int endCur = scene.PlayerState.GetCurrency();
                VerifyZ35(test.GetGuestValleyPlortCount(2UL) == 0 && endCur == startCur + 200,
                    "shared MOCHI_RECUR hit threshold 10 -> single +200 reward (" + startCur + "->" + endCur + ")");

                // Let Tick(true) broadcast currency natively
                float wCur = Time.realtimeSinceStartup + 2.5f;
                while (Time.realtimeSinceStartup < wCur)
                {
                    test.Tick(true);
                    Z35Drain(socket, true, test, scene, ref rewardFxRx, ref rewardAmt, ref currencyRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
                // Verify non-empty HOME DEFAULT bag untouched
                VerifyZ35(defaultAmmo.GetCount(Identifiable.Id.PINK_PLORT) == 2, "host HOME DEFAULT PINK_PLORT==2 untouched");
                Z35SendPhase(send, "DONE_DELIVERY");
                float hEnd = Time.realtimeSinceStartup + 8f;
                while (!peerDone && Time.realtimeSinceStartup < hEnd)
                {
                    test.Tick(true);
                    Z35Drain(socket, true, test, scene, ref rewardFxRx, ref rewardAmt, ref currencyRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
                send(new[] { Z35Done });
            }
            else
            {
                float dl1 = Time.realtimeSinceStartup + 15f;
                while (!phases.Contains("CHECK_SPLIT_AND_RECONNECT") && Time.realtimeSinceStartup < dl1)
                {
                    test.Tick(true);
                    Z35Drain(socket, false, test, scene, ref rewardFxRx, ref rewardAmt, ref currencyRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
                VerifyZ35(valleyAmmo.GetSlotCount(0) == 5,
                    "guest received ONLY personal 5 plorts (got " + valleyAmmo.GetSlotCount(0) + ")");

                // Test 36c exit recovery: VALLEY -> HOME with non-empty DEFAULT bag (no manual SetAmmoMode!)
                scene.PlayerState.SetAmmoMode(PlayerState.AmmoMode.NIMBLE_VALLEY);
                tp.TeleportTo(homePos, RegionRegistry.RegionSetId.HOME, Vector3.zero, false, false);
                float wHome = Time.realtimeSinceStartup + 12f;
                while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.HOME && Time.realtimeSinceStartup < wHome)
                    yield return null;
                test.Tick(true);
                VerifyZ35(scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.DEFAULT,
                    "36c exit recovery: VALLEY->HOME automatically restored DEFAULT ammoMode");
                VerifyZ35(defaultAmmo.GetCount(Identifiable.Id.CARROT_VEGGIE) == 3,
                    "guest non-empty DEFAULT CARROT_VEGGIE==3 preserved across VALLEY exit");

                // 37b: Verify late ValleyOpPersonalPlort arriving in HOME writes to NIMBLE_VALLEY slot0 (cap 250)
                // and NEVER touches DEFAULT bag, AND stale low-seq replay is strictly rejected!
                uint savedRev = test.guestValleyPlortRevisionRecv;
                byte[] late250 = EncodeValleyFrame(ValleyOpPersonalPlort, "plort", 250, false, 0.0, 0f);
                bool lateOk = test.ReceiveValleyState(scene, new CoopFrame
                {
                    Action = CoopAction.ValleyState,
                    Session = test.session,
                    Region = (int)RegionRegistry.RegionSetId.VALLEY,
                    Sequence = savedRev + 100,
                    Data = late250
                });
                VerifyZ35(lateOk && valleyAmmo.GetSlotCount(0) == 250 && defaultAmmo.GetCount(Identifiable.Id.CARROT_VEGGIE) == 3,
                    "37b late ValleyOpPersonalPlort(250) in HOME updated slot0=250 without touching DEFAULT");
                byte[] stale1 = EncodeValleyFrame(ValleyOpPersonalPlort, "plort", 1, false, 0.0, 0f);
                bool staleOk = test.ReceiveValleyState(scene, new CoopFrame
                {
                    Action = CoopAction.ValleyState,
                    Session = test.session,
                    Region = (int)RegionRegistry.RegionSetId.VALLEY,
                    Sequence = savedRev + 1,
                    Data = stale1
                });
                VerifyZ35(!staleOk && valleyAmmo.GetSlotCount(0) == 250,
                    "37b stale low-seq replay strictly rejected (slot0 stayed 250)");
                // Restore guest recv cursor & slot0=5 so real host delivery updates (next seqs) apply cleanly!
                test.guestValleyPlortRevisionRecv = savedRev;
                byte[] reset5 = EncodeValleyFrame(ValleyOpPersonalPlort, "plort", 5, false, 0.0, 0f);
                test.ReceiveValleyState(scene, new CoopFrame
                {
                    Action = CoopAction.ValleyState,
                    Session = test.session,
                    Region = (int)RegionRegistry.RegionSetId.VALLEY,
                    Sequence = savedRev + 1,
                    Data = reset5
                });
                test.guestValleyPlortRevisionRecv = savedRev;

                // Re-enter VALLEY & confirm personal count didn't mix with DEFAULT
                tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
                float wV = Time.realtimeSinceStartup + 12f;
                while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup < wV)
                    yield return null;
                VerifyZ35(valleyAmmo.GetSlotCount(0) == 5, "guest personal count=5 preserved on re-entry");
                Z35SendPhase(send, "GUEST_SPLIT_OK");

                // Wait for shared MOCHI_RECUR delivery & reward FX
                float dl2 = Time.realtimeSinceStartup + 18f;
                while (!phases.Contains("DONE_DELIVERY") && Time.realtimeSinceStartup < dl2)
                {
                    test.Tick(true);
                    Z35Drain(socket, false, test, scene, ref rewardFxRx, ref rewardAmt, ref currencyRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
                VerifyZ35(valleyAmmo.GetSlotCount(0) == 0, "guest personal slot0 emptied to 0 after delivery");
                VerifyZ35(rewardFxRx == 1 && rewardAmt == 200,
                    "guest received single DeliveryReward FX (count=" + rewardFxRx + ", amount=" + rewardAmt + ")");
                VerifyZ35(scene.PlayerState.GetCurrency() == 450,
                    "guest currency synced to shared 450 (got " + scene.PlayerState.GetCurrency() + ")");
                send(new[] { Z35Done });
            }

            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
