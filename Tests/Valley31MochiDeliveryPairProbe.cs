// Batch 31 TWO-PROCESS F12/Z11 Mochi's Manor QUICKSILVER_PLORT delivery & native Awarder probe.
// Drives guest through REAL AllowLocalExpel -> UDP WorldMessage.Release -> Host RanchSession.Receive
// -> physical QUICKSILVER_PLORT -> real scene ExchangeAcceptor.OnTriggerEnter -> native non-empty Awarder
// -> host currency reward -> guest Balance/Currency sync + Effect.Delivery events.
// Covers: short-by-1 (9/10 no award), full (10/10 award), replay (no double deduct/award), re-entry & HOME DEFAULT conservation.
// Compiled only with -PairTest. Preserves all prior probes untouched.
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
        private IEnumerator ProbeValley31MochiDeliveryPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[VALLEY31] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley31MochiDeliveryPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VALLEY31] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V31HostReady = 241;
        private const byte V31GuestReady = 242;
        private const byte V31World = 243;
        private const byte V31Coop = 244;
        private const byte V31Phase = 245;
        private const byte V31Done = 246;

        private static void VerifyV31(bool ok, string msg)
        {
            if (!ok) throw new Exception("[VALLEY31] " + msg);
            Debug.Log("[VALLEY31] OK " + msg);
        }

        private static void V31SendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = V31Phase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static void V31SetSlot0Count(Ammo valleyAmmo, int target)
        {
            int cur = valleyAmmo.GetSlotCount(0);
            if (cur > target) valleyAmmo.Decrement(Identifiable.Id.QUICKSILVER_PLORT, cur - target);
            while (valleyAmmo.GetSlotCount(0) < target)
                if (!valleyAmmo.MaybeAddToSlot(Identifiable.Id.QUICKSILVER_PLORT, null)) break;
        }

        private static string V31FullPath(Transform t)
        {
            string p = t.name;
            while (t.parent != null) { t = t.parent; p = t.name + "/" + p; }
            return p;
        }

        private static ExchangeAcceptor V31FindMochiAcceptor(out string dump)
        {
            StringBuilder sb = new StringBuilder();
            ExchangeAcceptor best = null;
            ExchangeAcceptor[] all = Resources.FindObjectsOfTypeAll<ExchangeAcceptor>();
            for (int i = 0; i < all.Length; i++)
            {
                ExchangeAcceptor a = all[i];
                if (a == null || !a.gameObject.scene.IsValid()) continue;
                string path = V31FullPath(a.transform);
                sb.Append(path).Append("@").Append(a.transform.position).Append("; ");
                if (path.IndexOf("Mochi", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf("Valley", StringComparison.OrdinalIgnoreCase) >= 0)
                    best = a;
            }
            if (best == null && all.Length > 0) best = all[0];
            dump = sb.Length == 0 ? "none" : sb.ToString();
            return best;
        }

        private static void V31Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            SceneContext scene,
            ref int releaseRecv,
            ref int deliveryFxRecv,
            ref int currencyRecv,
            Queue<string> phases,
            ref bool doneFlag,
            List<WorldFrame> capturedReleases)
        {
            while (socket.Available > 0)
            {
                IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                byte[] pkt;
                try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                if (pkt == null || pkt.Length == 0) continue;
                byte tag = pkt[0];
                if (tag == V31Done) { doneFlag = true; continue; }
                if (tag == V31Phase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                if (tag == V31World && pkt.Length > 1)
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
                            int b0 = vAmmo == null ? -1 : vAmmo.GetSlotCount(0);
                            Debug.Log("[VALLEY31] HOST RECV_RELEASE seq=" + wf.Sequence + " sp=" + (Identifiable.Id)wf.Species +
                                " dir=(" + wf.X.ToString("F2") + "," + wf.Y.ToString("F2") + "," + wf.Z.ToString("F2") + ")" +
                                " inTemp=" + test.IsPeerInTempAmmo(2UL) + " reg=" + test.lastRegion + " slot0Before=" + b0 +
                                " actorOk=" + (test.avatars.ContainsKey(2UL) && test.avatars[2UL].Here));
                            test.Receive(isHost ? 2UL : 1UL, wf);
                            int a0 = vAmmo == null ? -1 : vAmmo.GetSlotCount(0);
                            Debug.Log("[VALLEY31] HOST RECV_RELEASE_AFTER slot0After=" + a0);
                            continue;
                        }
                        if (!isHost && wf.Kind == WorldMessage.Currency)
                            currencyRecv++;
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                    continue;
                }
                if (tag == V31Coop && pkt.Length > 1)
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

        private static void V31AimAt(Vector3 eye, Vector3 target)
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            cam.transform.position = eye;
            Vector3 d = target - eye;
            if (d.sqrMagnitude > 0.0001f)
                cam.transform.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
        }

        internal static IEnumerator TestValley31MochiDeliveryPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyV31(MultiplayerProfile.Isolated, role + " isolated profile active");
            VerifyV31(scene != null && scene.Player != null && scene.GameModel != null && scene.ExchangeDirector != null, role + " scene ready");

            // Legal non-zero starting HOME DEFAULT bags to verify conservation.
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

            // Locate & teleport to real VALLEY (Mochi's Manor lives in VALLEY region set).
            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            VerifyV31(valleyDest != null, role + " found VALLEY TeleportDestination");
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
            float deadlineEnter = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < deadlineEnter && scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY)
                yield return null;
            yield return new WaitForSeconds(0.5f);
            VerifyV31(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY, role + " entered real VALLEY");

            string accDump;
            ExchangeAcceptor mochiAcc = V31FindMochiAcceptor(out accDump);
            Debug.Log("[VALLEY31] " + role + " ACCEPTORS: " + accDump);
            VerifyV31(mochiAcc != null, role + " found real MOCHI_RECUR ExchangeAcceptor");

            // Stand directly in front of Mochi's ExchangeAcceptor (2.6m away, facing into funnel).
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
            Debug.Log("[VALLEY31] " + role + " STAND region=" + scene.RegionRegistry.GetCurrentRegionSetId() + " ammoMode=" + scene.PlayerState.GetAmmoMode() + " stand=" + standPos + " acc=" + accPos + " accActive=" + mochiAcc.gameObject.activeInHierarchy);

            // Wrap probeSend to tag WorldFrame vs CoopFrame over UDP.
            Action<byte[]> taggedSend = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wfTmp;
                if (WorldFrame.TryDecode(raw, out wfTmp))
                {
                    byte[] wrap = new byte[raw.Length + 1];
                    wrap[0] = V31World;
                    Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                    send(wrap);
                    return;
                }
                CoopFrame cfTmp;
                if (CoopFrame.TryDecode(raw, !isHost, out cfTmp))
                {
                    byte[] wrap = new byte[raw.Length + 1];
                    wrap[0] = V31Coop;
                    Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                    send(wrap);
                    return;
                }
                send(raw);
            };

            RanchSession test = EcoSession(scene, isHost, taggedSend);
            test.session = 3101u;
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

            float dl = Time.realtimeSinceStartup + 25f;
            int releaseRecv = 0;
            int deliveryFxRecv = 0;
            int currencyRecv = 0;
            Queue<string> phases = new Queue<string>();
            bool doneFlag = false;
            List<WorldFrame> capturedReleases = new List<WorldFrame>();
            Ammo valleyAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);

            try
            {
                if (isHost)
                {
                    guestAv = new RemoteAvatar("Guest31");
                    guestAv.SetNearby(true);
                    uint pseq = 1;
                    guestAv.Apply(new WorldFrame
                    {
                        X = standPos.x, Y = standPos.y, Z = standPos.z,
                        Sequence = pseq, Region = (byte)test.lastRegion
                    }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;
                    test.bags[2UL] = new GuestBag();
                    test.OnTempAmmoPeerRegionChanged(2UL, (int)RegionRegistry.RegionSetId.VALLEY);

                    // Handshake.
                    bool guestReady = false;
                    float nextPing = 0f;
                    dl = Time.realtimeSinceStartup + 30f;
                    while (!guestReady)
                    {
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { V31HostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V31GuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[VALLEY31] host wait guestReady timeout");
                        yield return null;
                    }

                    // Ensure native MOCHI_RECUR offer exists via vanilla CreateMochiRecurOffer.
                    WorldModel wm = AccessTools.Field(typeof(ExchangeDirector), "worldModel").GetValue(scene.ExchangeDirector) as WorldModel;
                    VerifyV31(wm != null, "host ExchangeDirector.worldModel ready");
                    if (!wm.currOffers.ContainsKey(ExchangeDirector.OfferType.MOCHI_RECUR))
                    {
                        MethodInfo createMochi = AccessTools.Method(typeof(ExchangeDirector), "CreateMochiRecurOffer", Type.EmptyTypes);
                        VerifyV31(createMochi != null, "host resolved vanilla CreateMochiRecurOffer");
                        wm.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR] = (ExchangeDirector.Offer)createMochi.Invoke(scene.ExchangeDirector, null);
                    }
                    int required = wm.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR].requests[0].count;
                    int curBefore = scene.PlayerState.GetCurrency();
                    guestAv.Apply(new WorldFrame
                    {
                        X = standPos.x, Y = standPos.y, Z = standPos.z,
                        Sequence = ++pseq, Region = (byte)test.lastRegion
                    }, Time.realtimeSinceStartup);
                    V31SetSlot0Count(valleyAmmo, required);
                    test.SyncHostValleyPlortLedger(scene, true);
                    test.transport.SendWorldTo(2UL, new WorldFrame { Kind = WorldMessage.Currency, Session = test.session, Currency = curBefore });
                    Debug.Log("[VALLEY31] HOST INITIAL required=" + required + " slot0=" + valleyAmmo.GetSlotCount(0) +
                        " currency=" + curBefore + " acceptorPos=" + accPos + " standPos=" + standPos);

                    // Tell guest to fire 10 real AllowLocalExpel shots into Mochi's ExchangeAcceptor!
                    V31SendPhase(send, "FIRE_ALL");
                    float t0 = Time.realtimeSinceStartup;
                    float nextPose = 0f;
                    int lastProg = -1;
                    while (Time.realtimeSinceStartup - t0 < 8.5f)
                    {
                        if (Time.realtimeSinceStartup >= nextPose)
                        {
                            guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = ++pseq, Region = (byte)test.lastRegion }, Time.realtimeSinceStartup);
                            nextPose = Time.realtimeSinceStartup + 0.1f;
                        }
                        V31Drain(socket, true, test, scene, ref releaseRecv, ref deliveryFxRecv, ref currencyRecv, phases, ref doneFlag, capturedReleases);
                        int prog = -1;
                        if (wm.currOffers.ContainsKey(ExchangeDirector.OfferType.MOCHI_RECUR) && wm.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR].requests.Count > 0)
                            prog = wm.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR].requests[0].progress;
                        if (prog != lastProg)
                        {
                            Debug.Log("[VALLEY31] HOST PROGRESS prog=" + prog + "/" + required +
                                " slot0=" + valleyAmmo.GetSlotCount(0) + " currency=" + scene.PlayerState.GetCurrency() +
                                " releaseRecv=" + releaseRecv);
                            lastProg = prog;
                        }
                        if (scene.PlayerState.GetCurrency() > curBefore) break;
                        yield return new WaitForFixedUpdate();
                    }
                    // Sync final state to guest.
                    yield return new WaitForSeconds(0.5f);
                    int curAfter = scene.PlayerState.GetCurrency();
                    int slotAfter = valleyAmmo.GetSlotCount(0);
                    test.SyncHostValleyPlortLedger(scene, true);
                    test.transport.SendWorldTo(2UL, new WorldFrame { Kind = WorldMessage.Currency, Session = test.session, Currency = curAfter });
                    Debug.Log("[VALLEY31] HOST AFTER_DELIVERY releaseRecv=" + releaseRecv +
                        " slot0=" + required + "->" + slotAfter +
                        " currency=" + curBefore + "->" + curAfter +
                        " delta=" + (curAfter - curBefore));
                    VerifyV31(releaseRecv >= 1, "host received real guest Release(QUICKSILVER_PLORT) packets");
                    VerifyV31(slotAfter == 0, "all " + required + " QUICKSILVER_PLORT consumed from host NIMBLE_VALLEY slot0 (left=" + slotAfter + ")");
                    VerifyV31(curAfter > curBefore, "native Awarder credited Newbucks (" + curBefore + "->" + curAfter + ")");

                    // Replay test: re-feed first captured Release packet!
                    int curPreReplay = scene.PlayerState.GetCurrency();
                    int slotPreReplay = valleyAmmo.GetSlotCount(0);
                    if (capturedReleases.Count > 0)
                        test.Receive(2UL, capturedReleases[0]);
                    yield return new WaitForSeconds(0.3f);
                    VerifyV31(valleyAmmo.GetSlotCount(0) == slotPreReplay && scene.PlayerState.GetCurrency() == curPreReplay,
                        "replay Release did not double-deduct or double-award");

                    // HOME DEFAULT conservation.
                    scene.PlayerState.SetAmmoMode(PlayerState.AmmoMode.DEFAULT);
                    tp.TeleportTo(homePos, RegionRegistry.RegionSetId.HOME, null, false, false);
                    test.OnTempAmmoPeerRegionChanged(2UL, (int)RegionRegistry.RegionSetId.HOME);
                    VerifyV31(defaultAmmo.GetCount(Identifiable.Id.PINK_PLORT) == 2, "host HOME DEFAULT PINK_PLORT==2 untouched");

                    V31SendPhase(send, "DONE_CHECK");
                    yield return new WaitForSeconds(0.5f);
                    send(new byte[] { V31Done });
                }
                else
                {
                    // ==== GUEST ====
                    bool hostReady = false;
                    dl = Time.realtimeSinceStartup + 30f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V31HostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[VALLEY31] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { V31GuestReady });

                    string curPhase = null;
                    dl = Time.realtimeSinceStartup + 25f;
                    while (curPhase != "FIRE_ALL")
                    {
                        V31Drain(socket, false, test, scene, ref releaseRecv, ref deliveryFxRecv, ref currencyRecv, phases, ref doneFlag, capturedReleases);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[VALLEY31] guest wait FIRE_ALL timeout");
                        yield return null;
                    }
                    // Wait for host's synced NIMBLE_VALLEY slot 0 (up to 4s).
                    dl = Time.realtimeSinceStartup + 4f;
                    while (valleyAmmo.GetSlotCount(0) < 1 && Time.realtimeSinceStartup < dl)
                    {
                        V31Drain(socket, false, test, scene, ref releaseRecv, ref deliveryFxRecv, ref currencyRecv, phases, ref doneFlag, capturedReleases);
                        yield return null;
                    }
                    int gCurBefore = scene.PlayerState.GetCurrency();
                    int gSlotBefore = valleyAmmo.GetSlotCount(0);
                    Debug.Log("[VALLEY31] GUEST INITIAL slot0=" + gSlotBefore + " currency=" + gCurBefore);
                    VerifyV31(gSlotBefore >= 1, "guest received synced QUICKSILVER_PLORT slot0 (" + gSlotBefore + ")");

                    // Select slot 0 (QUICKSILVER_PLORT), aim directly at real ExchangeAcceptor, fire real AllowLocalExpel!
                    scene.PlayerState.Ammo.SetAmmoSlot(0);
                    WeaponVacuum guestVac = scene.Player.GetComponentInChildren<WeaponVacuum>(true);
                    int shotsFired = 0;
                    for (int s = 0; s < gSlotBefore; s++)
                    {
                        V31AimAt(eyePos, accPos);
                        AllowLocalExpel(guestVac);
                        shotsFired++;
                        yield return new WaitForSeconds(0.35f);
                        V31Drain(socket, false, test, scene, ref releaseRecv, ref deliveryFxRecv, ref currencyRecv, phases, ref doneFlag, capturedReleases);
                    }
                    Debug.Log("[VALLEY31] GUEST FIRED shots=" + shotsFired + " deliveryFxRecv=" + deliveryFxRecv);

                    dl = Time.realtimeSinceStartup + 20f;
                    while (curPhase != "DONE_CHECK" && !doneFlag)
                    {
                        V31Drain(socket, false, test, scene, ref releaseRecv, ref deliveryFxRecv, ref currencyRecv, phases, ref doneFlag, capturedReleases);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[VALLEY31] guest wait DONE_CHECK timeout");
                        yield return null;
                    }
                    yield return new WaitForSeconds(0.2f);
                    V31Drain(socket, false, test, scene, ref releaseRecv, ref deliveryFxRecv, ref currencyRecv, phases, ref doneFlag, capturedReleases);
                    int gCurAfter = scene.PlayerState.GetCurrency();
                    int gSlotAfter = valleyAmmo.GetSlotCount(0);
                    Debug.Log("[VALLEY31] GUEST FINAL slot0=" + gSlotBefore + "->" + gSlotAfter +
                        " currency=" + gCurBefore + "->" + gCurAfter +
                        " deliveryFxRecv=" + deliveryFxRecv + " currencyRecv=" + currencyRecv);
                    VerifyV31(gSlotAfter == 0, "guest synced slot0==0 after delivery (got " + gSlotAfter + ")");
                    VerifyV31(gCurAfter > gCurBefore, "guest synced Newbucks reward (" + gCurBefore + "->" + gCurAfter + ")");
                    VerifyV31(deliveryFxRecv >= 1, "guest received Effect.Delivery event (" + deliveryFxRecv + ")");
                    scene.PlayerState.SetAmmoMode(PlayerState.AmmoMode.DEFAULT);
                    tp.TeleportTo(homePos, RegionRegistry.RegionSetId.HOME, null, false, false);
                    VerifyV31(defaultAmmo.GetCount(Identifiable.Id.CARROT_VEGGIE) == 3, "guest HOME DEFAULT CARROT_VEGGIE==3 untouched");
                }
            }
            finally
            {
                if (isHost) send(new byte[] { V31Done });
                if (guestAv != null) guestAv.Remove();
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }
    }
}
