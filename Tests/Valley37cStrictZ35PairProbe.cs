// Batch 37c STRICT Z35 end-to-end physical delivery & real auto-collect allocation probe.
// Built on the proven Valley31bReworkPairProbe pattern (original file preserved untouched):
//   1. Real SRBehaviour.InstantiateActor QUICKSILVER_PLORT auto-collect allocation (NO fake negative IDs!):
//      - plort near guest (12m from host) -> expires -> guest ONLY (+1), host stays 0, duplicate claim rejected
//      - plort near host (12m from guest) -> expires -> host ONLY (+1), guest stays 1
//   2. Split personal stock: host slot0=5, guest guestValleyPlorts=5.
//   3. Host physically launches 5 real plorts into mochiAcc trigger (ZERO direct TryAccept / manual reward!).
//   4. Mid-way hard assert: host slot0=0, guest still=5, MOCHI_RECUR progress=5/10, currency unchanged (250).
//   5. Guest fires 5 real AllowLocalExpel shots -> UDP WorldMessage.Release -> host ReleaseGuestValleyPlort
//      into same mochiAcc trigger, WITH non-zero replay of seq=1 (4->4).
//   6. Final hard assert: both slot0=0, currency 250->450 (+200), deliveryFxRecv=10, rewardFxRecv=1 (amt=200).
// Note: region re-entry is NOT full disconnect/reconnect; documented honestly.
// Compiled only with -PairTest. Preserves Valley31bReworkPairProbe.cs & Valley37Z35PairProbe.cs untouched.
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
        private IEnumerator ProbeValley37cStrictZ35Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[Z35C] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley37cStrictZ35Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[Z35C] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V37cHostReady = 141;
        private const byte V37cGuestReady = 142;
        private const byte V37cWorld = 143;
        private const byte V37cCoop = 144;
        private const byte V37cPhase = 145;
        private const byte V37cDone = 146;

        private static void VerifyV37c(bool ok, string msg)
        {
            if (!ok) throw new Exception("[Z35C] " + msg);
            Debug.Log("[Z35C] OK " + msg);
        }

        private static void V37cSendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = V37cPhase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static void V37cDrain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            SceneContext scene,
            ref int releaseRecv,
            ref int deliveryFxRecv,
            ref int rewardFxRecv,
            ref int rewardAmt,
            ref int currencyRecv,
            Queue<string> phases,
            ref bool doneFlag,
            List<WorldFrame> capturedReleases,
            ref bool replayTestedNonZero,
            ref int guestBeforeReplay,
            ref int guestAfterReplay)
        {
            while (socket.Available > 0)
            {
                IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                byte[] pkt;
                try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                if (pkt == null || pkt.Length == 0) continue;
                byte tag = pkt[0];
                if (tag == V37cDone) { doneFlag = true; continue; }
                if (tag == V37cPhase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                if (tag == V37cWorld && pkt.Length > 1)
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
                            Debug.Log("[Z35C] HOST RELEASE_RX #" + releaseRecv + " seq=" + wf.Sequence +
                                " sp=" + (Identifiable.Id)wf.Species + " guestOwnedBefore=" + test.GetGuestValleyPlortCount(2UL));
                            test.Receive(2UL, wf);
                            Debug.Log("[Z35C] HOST AFTER_RECEIVE #" + releaseRecv + " guestOwnedAfter=" + test.GetGuestValleyPlortCount(2UL) +
                                " allowDupe=" + AllowDupe + " hostHere=" + (test.avatars.ContainsKey(2UL) ? test.avatars[2UL].Here.ToString() : "none") +
                                " age=" + (test.avatars.ContainsKey(2UL) ? (Time.realtimeSinceStartup - test.avatars[2UL].LastReceived).ToString("F2") : "n/a"));
                            if (!replayTestedNonZero && capturedReleases.Count == 1 && test.GetGuestValleyPlortCount(2UL) > 0)
                            {
                                replayTestedNonZero = true;
                                guestBeforeReplay = test.GetGuestValleyPlortCount(2UL);
                                test.Receive(2UL, capturedReleases[0]);
                                guestAfterReplay = test.GetGuestValleyPlortCount(2UL);
                                Debug.Log("[Z35C] HOST NONZERO_REPLAY seq=" + capturedReleases[0].Sequence +
                                    " guestOwned=" + guestBeforeReplay + "->" + guestAfterReplay);
                            }
                            continue;
                        }
                        if (!isHost && wf.Kind == WorldMessage.Currency)
                        {
                            currencyRecv++;
                            Debug.Log("[Z35C] GUEST CURRENCY_RX=" + wf.Currency + " (#" + currencyRecv + ")");
                        }
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                    continue;
                }
                if (tag == V37cCoop && pkt.Length > 1)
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
                                rewardAmt = cf.Value >> 8;
                                Debug.Log("[Z35C] GUEST REWARD_FX amt=" + rewardAmt + " seq=" + cf.Sequence + " (#" + rewardFxRecv + ")");
                            }
                        }
                        if (!isHost && cf.Action == CoopAction.ValleyState)
                            test.ReceiveValleyState(scene, cf);
                        else
                            test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                    }
                }
            }
        }

        internal static IEnumerator TestValley37cStrictZ35Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyV37c(MultiplayerProfile.Isolated, role + " isolated profile active");
            VerifyV37c(scene != null && scene.Player != null && scene.GameModel != null && scene.ExchangeDirector != null, role + " scene ready");

            // Non-empty ordinary DEFAULT bags on both ends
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
            VerifyV37c(valleyDest != null, role + " found VALLEY TeleportDestination");
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
            float dlEnter = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < dlEnter && scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY)
                yield return null;
            yield return new WaitForSeconds(0.5f);
            VerifyV37c(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY, role + " entered real VALLEY");

            string accDump;
            ExchangeAcceptor mochiAcc = V31FindMochiAcceptor(out accDump);
            VerifyV37c(mochiAcc != null, role + " found real MOCHI_RECUR ExchangeAcceptor");
            Vector3 accPos = mochiAcc.transform.position;
            Vector3 standPos = accPos + mochiAcc.transform.forward * 2.6f;
            RaycastHit gh;
            if (Physics.Raycast(standPos + Vector3.up * 3f, Vector3.down, out gh, 10f, ~0, QueryTriggerInteraction.Ignore))
                standPos = gh.point;
            else
                standPos = accPos + new Vector3(0f, -1.2f, 2.6f);
            tp.TeleportTo(standPos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            yield return new WaitForSeconds(0.4f);
            Vector3 eyePos = standPos + Vector3.up * 1.55f;
            scene.Player.transform.position = standPos;
            scene.PlayerState.SetAmmoMode(PlayerState.AmmoMode.NIMBLE_VALLEY);
            yield return new WaitForSeconds(0.2f);
            V31AimAt(eyePos, accPos);

            Action<byte[]> taggedSend = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = V37cWorld;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                    return;
                }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = V37cCoop;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                }
            };

            RanchSession test = EcoSession(scene, isHost, taggedSend);
            test.session = 3703u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.VALLEY;
            FieldInfo hostField = AccessTools.Field(typeof(RanchSession), "host");
            if (hostField != null) hostField.SetValue(test, isHost);
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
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

            int releaseRecv = 0, deliveryFxRecv = 0, rewardFxRecv = 0, rewardAmt = 0, currencyRecv = 0;
            bool replayTestedNonZero = false;
            int guestBeforeReplay = -1, guestAfterReplay = -1;
            Queue<string> phases = new Queue<string>();
            bool doneFlag = false;
            List<WorldFrame> capturedReleases = new List<WorldFrame>();
            Ammo valleyAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);

            try
            {
                if (isHost)
                {
                    RemoteAvatar guestAv = new RemoteAvatar("Guest37c");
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
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { V37cHostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V37cGuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[Z35C] host wait guestReady timeout");
                        yield return null;
                    }

                    // ========== PART A: REAL InstantiateActor auto-collect allocation (NO fake negative IDs!) ==========
                    GameObject qPrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.QUICKSILVER_PLORT);
                    VerifyV37c(qPrefab != null, "host got real QUICKSILVER_PLORT prefab");
                    Vector3 hostSpot = scene.Player.transform.position;
                    Vector3 guestSpot = hostSpot + Vector3.right * 14f;
                    guestAv.Apply(new WorldFrame { X = guestSpot.x, Y = guestSpot.y, Z = guestSpot.z, Sequence = ++pseq, Region = (byte)test.lastRegion }, Time.realtimeSinceStartup);
                    V31SetSlot0Count(valleyAmmo, 0);

                    // 1) Spawn real plort near GUEST (14m from host) -> force timer expired -> native collector Update allocates to GUEST ONLY!
                    GameObject plortG = SRBehaviour.InstantiateActor(qPrefab, RegionRegistry.RegionSetId.VALLEY, guestSpot + Vector3.up * 0.5f, Quaternion.identity);
                    long realIdG = Identifiable.GetActorId(plortG);
                    QuicksilverPlortCollector colG = plortG.GetComponent<QuicksilverPlortCollector>();
                    VerifyV37c(colG != null && realIdG != 0, "real plortG created with collector actorId=" + realIdG);
                    QuicksilverCollectorTimerField.SetValue(colG, scene.TimeDirector.WorldTime() - 1.0);
                    yield return null;
                    yield return null;
                    int hAfterG = valleyAmmo.GetSlotCount(0);
                    int gAfterG = test.GetGuestValleyPlortCount(2UL);
                    bool dupClaim = test.TryClaimQuicksilverActor(realIdG);
                    Debug.Log("[Z35C] AUTO_COLLECT_NEAR_GUEST actorId=" + realIdG + " host=" + hAfterG + " guest=" + gAfterG + " dupClaimAllowed=" + dupClaim);
                    VerifyV37c(hAfterG == 0 && gAfterG == 1 && !dupClaim,
                        "real plortG went strictly to GUEST ONLY (host=0, guest=1, dup rejected)");

                    // 2) Spawn real plort near HOST (14m from guest) -> force timer expired -> native collector Update allocates to HOST ONLY!
                    GameObject plortH = SRBehaviour.InstantiateActor(qPrefab, RegionRegistry.RegionSetId.VALLEY, hostSpot + Vector3.up * 0.5f, Quaternion.identity);
                    long realIdH = Identifiable.GetActorId(plortH);
                    QuicksilverPlortCollector colH = plortH.GetComponent<QuicksilverPlortCollector>();
                    VerifyV37c(colH != null && realIdH != 0, "real plortH created with collector actorId=" + realIdH);
                    QuicksilverCollectorTimerField.SetValue(colH, scene.TimeDirector.WorldTime() - 1.0);
                    yield return null;
                    yield return null;
                    int hAfterH = valleyAmmo.GetSlotCount(0);
                    int gAfterH = test.GetGuestValleyPlortCount(2UL);
                    Debug.Log("[Z35C] AUTO_COLLECT_NEAR_HOST actorId=" + realIdH + " host=" + hAfterH + " guest=" + gAfterH);
                    VerifyV37c(hAfterH == 1 && gAfterH == 1,
                        "real plortH went strictly to HOST ONLY (host=1, guest=1)");

                    // ========== PART B: Split 5+5 physical delivery into real MOCHI_RECUR ExchangeAcceptor ==========
                    guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = ++pseq, Region = (byte)test.lastRegion }, Time.realtimeSinceStartup);
                    WorldModel wm = AccessTools.Field(typeof(ExchangeDirector), "worldModel").GetValue(scene.ExchangeDirector) as WorldModel;
                    if (!wm.currOffers.ContainsKey(ExchangeDirector.OfferType.MOCHI_RECUR))
                    {
                        MethodInfo createMochi = AccessTools.Method(typeof(ExchangeDirector), "CreateMochiRecurOffer", Type.EmptyTypes);
                        wm.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR] = (ExchangeDirector.Offer)createMochi.Invoke(scene.ExchangeDirector, null);
                    }
                    int required = wm.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR].requests[0].count;
                    VerifyV37c(required == 10, "MOCHI_RECUR required=10");
                    int curBefore = scene.PlayerState.GetCurrency();
                    V31SetSlot0Count(valleyAmmo, 5);
                    test.guestValleyPlorts[2UL] = 5;
                    test.SendGuestValleyPlortSync(2UL);
                    test.nextWorldState = 0f;
                    test.Tick(true);

                    // Host physically throws 5 plorts into mochiAcc matching ReleaseGuestValleyPlort launch physics (ZERO direct TryAccept!)
                    Vector3 aimDir = (accPos - eyePos).normalized;
                    for (int h = 0; h < 5; h++)
                    {
                        GameObject shot = SRBehaviour.InstantiateActor(qPrefab, RegionRegistry.RegionSetId.VALLEY, eyePos + aimDir * 1.15f, Quaternion.identity);
                        var vacComp = shot.GetComponent<Vacuumable>();
                        if (vacComp != null) vacComp.Launch(Vacuumable.LaunchSource.PLAYER);
                        float spd = 18f;
                        var hostVac = scene.Player == null ? null : scene.Player.GetComponentInChildren<WeaponVacuum>();
                        if (hostVac != null && hostVac.ejectSpeed > 1f) spd = hostVac.ejectSpeed;
                        shot.GetComponent<Rigidbody>().velocity = aimDir * spd;
                        valleyAmmo.Decrement(Identifiable.Id.QUICKSILVER_PLORT, 1);
                        float wShot = Time.realtimeSinceStartup + 0.35f;
                        while (Time.realtimeSinceStartup < wShot)
                        {
                            guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = ++pseq, Region = (byte)test.lastRegion }, Time.realtimeSinceStartup);
                            test.Tick(true);
                            yield return new WaitForFixedUpdate();
                        }
                    }
                    float wMid = Time.realtimeSinceStartup + 0.8f;
                    while (Time.realtimeSinceStartup < wMid)
                    {
                        guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = ++pseq, Region = (byte)test.lastRegion }, Time.realtimeSinceStartup);
                        test.Tick(true);
                        yield return new WaitForFixedUpdate();
                    }
                    int midHostSlot = valleyAmmo.GetSlotCount(0);
                    int midGuestOwned = test.GetGuestValleyPlortCount(2UL);
                    int midProg = wm.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR].requests[0].progress;
                    int midCur = scene.PlayerState.GetCurrency();
                    Debug.Log("[Z35C] MIDWAY hostSlot0=" + midHostSlot + " guestOwned=" + midGuestOwned + " prog=" + midProg + "/" + required + " cur=" + midCur);
                    VerifyV37c(midHostSlot == 0 && midGuestOwned == 5 && midProg == 5 && midCur == curBefore,
                        "MIDWAY split verified: host=0, guest=5, progress=5/10, cur unchanged=" + midCur);

                    // Guest fires 5 real AllowLocalExpel shots -> UDP Release -> ReleaseGuestValleyPlort into same mochiAcc!
                    V37cSendPhase(send, "GUEST_FIRE_5");
                    float t0 = Time.realtimeSinceStartup;
                    float nextPose = 0f;
                    while (Time.realtimeSinceStartup - t0 < 14f)
                    {
                        if (Time.realtimeSinceStartup >= nextPose)
                        {
                            guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = ++pseq, Region = (byte)test.lastRegion }, Time.realtimeSinceStartup);
                            nextPose = Time.realtimeSinceStartup + 0.1f;
                        }
                        V37cDrain(socket, true, test, scene, ref releaseRecv, ref deliveryFxRecv, ref rewardFxRecv, ref rewardAmt, ref currencyRecv, phases, ref doneFlag, capturedReleases, ref replayTestedNonZero, ref guestBeforeReplay, ref guestAfterReplay);
                        test.Tick(true);
                        if (scene.PlayerState.GetCurrency() > curBefore) break;
                        yield return new WaitForFixedUpdate();
                    }
                    float settle = Time.realtimeSinceStartup;
                    while (Time.realtimeSinceStartup - settle < 0.8f)
                    {
                        guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = ++pseq, Region = (byte)test.lastRegion }, Time.realtimeSinceStartup);
                        test.Tick(true);
                        yield return null;
                    }
                    int curAfter = scene.PlayerState.GetCurrency();
                    VerifyV37c(replayTestedNonZero && guestBeforeReplay > 0 && guestAfterReplay == guestBeforeReplay,
                        "NON-ZERO REPLAY BLOCKED: guestOwned stayed " + guestBeforeReplay + "->" + guestAfterReplay);
                    VerifyV37c(releaseRecv == 5 && test.GetGuestValleyPlortCount(2UL) == 0,
                        "guest 5 real releases consumed (releaseRecv=" + releaseRecv + ", guestOwned=0)");
                    VerifyV37c(curAfter == curBefore + 200,
                        "shared MOCHI_RECUR single +200 reward (" + curBefore + "->" + curAfter + ")");
                    VerifyV37c(defaultAmmo.GetCount(Identifiable.Id.PINK_PLORT) == 2,
                        "host HOME DEFAULT PINK_PLORT==2 untouched");

                    V37cSendPhase(send, "DONE_CHECK");
                    yield return new WaitForSeconds(0.4f);
                    send(new byte[] { V37cDone });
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
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V37cHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[Z35C] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { V37cGuestReady });

                    string curPhase = null;
                    dl = Time.realtimeSinceStartup + 25f;
                    while (curPhase != "GUEST_FIRE_5")
                    {
                        test.link.Acknowledge();
                        test.link.SetSnapshot(Time.realtimeSinceStartup);
                        V37cDrain(socket, false, test, scene, ref releaseRecv, ref deliveryFxRecv, ref rewardFxRecv, ref rewardAmt, ref currencyRecv, phases, ref doneFlag, capturedReleases, ref replayTestedNonZero, ref guestBeforeReplay, ref guestAfterReplay);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[Z35C] guest wait GUEST_FIRE_5 timeout");
                        yield return null;
                    }
                    // Verify guest has personal 5 plorts (NOT 0, NOT 10!)
                    VerifyV37c(valleyAmmo.GetSlotCount(0) == 5,
                        "guest mid-way personal slot0==5 (got " + valleyAmmo.GetSlotCount(0) + ")");
                    VerifyV37c(deliveryFxRecv == 5 && rewardFxRecv == 0,
                        "guest saw 5 host deliveries and 0 premature rewards (del=" + deliveryFxRecv + ", rew=" + rewardFxRecv + ")");

                    // Fire 5 real AllowLocalExpel shots into mochiAcc!
                    test.link.Acknowledge();
                    test.link.SetSnapshot(Time.realtimeSinceStartup);
                    scene.PlayerState.Ammo.SetAmmoSlot(0);
                    WeaponVacuum guestVac = scene.Player.GetComponentInChildren<WeaponVacuum>(true);
                    Debug.Log("[Z35C] GUEST firing 5: mode=" + scene.PlayerState.GetAmmoMode() +
                        " hasSel=" + scene.PlayerState.Ammo.HasSelectedAmmo() +
                        " selId=" + (scene.PlayerState.Ammo.HasSelectedAmmo() ? scene.PlayerState.Ammo.GetSelectedId().ToString() : "NONE") +
                        " slot0=" + valleyAmmo.GetSlotCount(0) + " blocked=" + InputBlocked + " sync=" + test.link.IsSynchronized);
                    for (int s = 0; s < 5; s++)
                    {
                        V31AimAt(eyePos, accPos);
                        bool ret = AllowLocalExpel(guestVac);
                        Debug.Log("[Z35C] GUEST SHOT #" + (s + 1) + " AllowLocalExpel=" + ret);
                        yield return new WaitForSeconds(0.35f);
                        V37cDrain(socket, false, test, scene, ref releaseRecv, ref deliveryFxRecv, ref rewardFxRecv, ref rewardAmt, ref currencyRecv, phases, ref doneFlag, capturedReleases, ref replayTestedNonZero, ref guestBeforeReplay, ref guestAfterReplay);
                    }
                    dl = Time.realtimeSinceStartup + 20f;
                    while (curPhase != "DONE_CHECK" && !doneFlag)
                    {
                        V37cDrain(socket, false, test, scene, ref releaseRecv, ref deliveryFxRecv, ref rewardFxRecv, ref rewardAmt, ref currencyRecv, phases, ref doneFlag, capturedReleases, ref replayTestedNonZero, ref guestBeforeReplay, ref guestAfterReplay);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[Z35C] guest wait DONE_CHECK timeout");
                        yield return null;
                    }
                    yield return new WaitForSeconds(0.25f);
                    V37cDrain(socket, false, test, scene, ref releaseRecv, ref deliveryFxRecv, ref rewardFxRecv, ref rewardAmt, ref currencyRecv, phases, ref doneFlag, capturedReleases, ref replayTestedNonZero, ref guestBeforeReplay, ref guestAfterReplay);

                    Debug.Log("[Z35C] GUEST FINAL slot0=" + valleyAmmo.GetSlotCount(0) + " cur=" + scene.PlayerState.GetCurrency() +
                        " deliveryFx=" + deliveryFxRecv + " rewardFx=" + rewardFxRecv + " rewardAmt=" + rewardAmt);
                    VerifyV37c(valleyAmmo.GetSlotCount(0) == 0, "guest final personal slot0==0");
                    VerifyV37c(scene.PlayerState.GetCurrency() == 450, "guest shared currency==450");
                    VerifyV37c(deliveryFxRecv == 10, "guest saw all 10 Delivery FX (got " + deliveryFxRecv + ")");
                    VerifyV37c(rewardFxRecv == 1 && rewardAmt == 200, "guest saw single DeliveryReward FX amt=200 (got cnt=" + rewardFxRecv + ", amt=" + rewardAmt + ")");
                    VerifyV37c(defaultAmmo.GetCount(Identifiable.Id.CARROT_VEGGIE) == 3, "guest HOME DEFAULT CARROT_VEGGIE==3 untouched");
                    send(new byte[] { V37cDone });
                }
            }
            finally
            {
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
                if (!isHost) guestSession = null;
            }
        }
    }
}
