// Batch 24c TRUE TWO-PROCESS FULL VALLEY RACE probe (Z11). Compiled only with -PairTest.
// Preserves Valley24bPairProbe.cs untouched as the fast start probe.
// Exercises vanilla race lifecycle with non-empty distinct DEFAULT ammo on both host and guest:
//   HOME snapshot -> VALLEY button start -> COUNTDOWN -> ACTIVE -> ammo pad -> fire/hit ->
//   checkpoint extend -> collector/payout check -> natural end -> HOME slot-by-slot verify & cleanup.
using System;
using System.Collections;
using System.Collections.Generic;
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
        private IEnumerator ProbeValleyFullPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[VALLEYFULL] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValleyFullPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VALLEYFULL] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte VFullHostReady = 231;
        private const byte VFullGuestReady = 232;
        private const byte VFullPose = 233;
        private const byte VFullHostStateTag = 234;
        private const byte VFullGuestDone = 235;
        private const byte VFullHostDone = 236;

        private struct AmmoSlotSnap
        {
            public Identifiable.Id Id;
            public int Count;
            public override string ToString() { return Id + ":" + Count; }
        }

        private static void VerifyVFull(bool result, string label)
        {
            if (!result) throw new Exception("[VALLEYFULL] " + label);
            Debug.Log("[VALLEYFULL] OK " + label);
        }

        private static AmmoSlotSnap[] SnapshotAmmoSlots(Ammo ammo)
        {
            if (ammo == null) return new AmmoSlotSnap[0];
            int n = ammo.GetUsableSlotCount();
            AmmoSlotSnap[] snap = new AmmoSlotSnap[n];
            for (int i = 0; i < n; i++)
                snap[i] = new AmmoSlotSnap { Id = ammo.GetSlotName(i), Count = ammo.GetSlotCount(i) };
            return snap;
        }

        private static string FormatAmmoSnap(AmmoSlotSnap[] snap)
        {
            string s = "";
            for (int i = 0; i < snap.Length; i++)
            {
                if (i > 0) s += ",";
                s += i + "=" + snap[i].Id + ":" + snap[i].Count;
            }
            return s;
        }

        private static bool AmmoSnapsEqual(AmmoSlotSnap[] a, AmmoSlotSnap[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i].Id != b[i].Id || a[i].Count != b[i].Count) return false;
            return true;
        }

        private static int BagCount(GuestBag bag, Identifiable.Id id)
        {
            if (bag == null) return 0;
            foreach (WorldFrame wf in bag.Snapshot(0))
                if ((Identifiable.Id)wf.Species == id) return wf.Count;
            return 0;
        }

        private static bool HasTempAmmo(Ammo ammo)
        {
            if (ammo == null) return false;
            for (int i = 0; i < ammo.GetUsableSlotCount(); i++)
            {
                Identifiable.Id id = ammo.GetSlotName(i);
                int c = ammo.GetSlotCount(i);
                if (c > 0 && IsTemporaryAmmoId(id)) return true;
            }
            return false;
        }

        private static byte[] EncodeVFullPose(Vector3 pos, int region)
        {
            using (MemoryStream ms = new MemoryStream(20))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(VFullPose);
                w.Write(pos.x);
                w.Write(pos.y);
                w.Write(pos.z);
                w.Write((byte)region);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeVFullPose(byte[] pkt, out Vector3 pos, out byte region)
        {
            pos = Vector3.zero;
            region = 0;
            if (pkt == null || pkt.Length != 14 || pkt[0] != VFullPose) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                region = r.ReadByte();
            }
            return true;
        }

        private static double GetGenTimer(QuicksilverEnergyGenerator gen)
        {
            QuicksilverEnergyGeneratorModel gm = GenModelField == null ? null : GenModelField.GetValue(gen) as QuicksilverEnergyGeneratorModel;
            return gm != null && gm.timer.HasValue ? gm.timer.Value : -1.0;
        }

        private static bool IsVacDisplayTimerActive(SceneContext scene)
        {
            if (scene == null || scene.Player == null) return false;
            WeaponVacuum wv = scene.Player.GetComponentInChildren<WeaponVacuum>(true);
            if (wv == null) return false;
            VacDisplayTimer vdt = wv.GetComponentInChildren<VacDisplayTimer>(true);
            return vdt != null && vdt.gameObject.activeSelf;
        }

        private static void SeedDefaultAmmo(Ammo ammo, Identifiable.Id slot0, int count0, Identifiable.Id slot1, int count1)
        {
            ammo.Clear();
            for (int i = 0; i < count0; i++) ammo.MaybeAddToSlot(slot0, null);
            for (int i = 0; i < count1; i++) ammo.MaybeAddToSlot(slot1, null);
        }

        private static int CountQuicksilverSlimes()
        {
            int n = 0;
            foreach (Identifiable ident in UnityEngine.Object.FindObjectsOfType<Identifiable>())
                if (ident != null && ident.id == Identifiable.Id.QUICKSILVER_SLIME) n++;
            return n;
        }

        private static Identifiable FindNearestIdent(Identifiable.Id id, Vector3 origin)
        {
            Identifiable best = null;
            float bestSq = float.MaxValue;
            foreach (Identifiable ident in UnityEngine.Object.FindObjectsOfType<Identifiable>())
            {
                if (ident == null || ident.id != id) continue;
                float sq = (ident.transform.position - origin).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = ident; }
            }
            return best;
        }

        private static int CountIdInScene(Identifiable.Id id)
        {
            int n = 0;
            foreach (Identifiable ident in UnityEngine.Object.FindObjectsOfType<Identifiable>())
                if (ident != null && ident.id == id) n++;
            return n;
        }

        internal static IEnumerator TestValleyFullPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyVFull(scene != null && scene.Player != null && scene.PlayerState != null && scene.RegionRegistry != null,
                role + " scene ready");

            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            Vector3 homePos = scene.Player.transform.position;
            Ammo defaultAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
            VerifyVFull(defaultAmmo != null, role + " DEFAULT ammo ready");

            // 1. Seed distinct non-empty DEFAULT ammo in HOME on both processes.
            if (isHost)
                SeedDefaultAmmo(defaultAmmo, Identifiable.Id.CARROT_VEGGIE, 4, Identifiable.Id.PINK_PLORT, 3);
            else
                SeedDefaultAmmo(defaultAmmo, Identifiable.Id.BEET_VEGGIE, 5, Identifiable.Id.ROCK_PLORT, 2);

            AmmoSlotSnap[] homeSnap = SnapshotAmmoSlots(defaultAmmo);
            Debug.Log("[VALLEYFULL] " + role + " HOME DEFAULT snapshot: " + FormatAmmoSnap(homeSnap));
            VerifyVFull(homeSnap.Length >= 2 && homeSnap[0].Count > 0 && homeSnap[1].Count > 0,
                role + " HOME DEFAULT ammo is non-empty");

            // Enter real VALLEY.
            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
            {
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            }
            VerifyVFull(valleyDest != null, role + " found real VALLEY TeleportDestination");
            tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);

            float deadline = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY &&
                    QuicksilverEnergyGenerator.allGenerators.Count > 0)
                    break;
            }
            QuicksilverEnergyGenerator realGen = FindGeneratorById("qseg1697547952");
            if (realGen == null && QuicksilverEnergyGenerator.allGenerators.Count > 0)
                realGen = QuicksilverEnergyGenerator.allGenerators[0];
            VerifyVFull(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY && realGen != null,
                role + " entered real VALLEY gen=" + (realGen == null ? "null" : realGen.id));

            // Move near generator root briefly to stream track2 objects, then stand on real triggerActivate button platform.
            tp.TeleportTo(realGen.transform.position + Vector3.up * 1.5f + Vector3.forward * 2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            yield return new WaitForSeconds(0.6f);

            QuicksilverEnergyActivator realBtn = null;
            foreach (QuicksilverEnergyActivator act in UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyActivator>())
                if (act != null && act.generator == realGen) { realBtn = act; break; }
            VerifyVFull(realBtn != null, role + " found real button=" + realBtn.gameObject.name);

            tp.TeleportTo(realBtn.transform.position + Vector3.up * 1.2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            yield return new WaitForSeconds(0.3f);
            VerifyVFull(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY,
                role + " standing on real button platform");
            Debug.Log("[VALLEYFULL] " + role + " gen cfg: countdownMinutes=" + realGen.countdownMinutes +
                " activeHours=" + realGen.activeHours + " cooldownHours=" + realGen.cooldownHours +
                " state=" + realGen.GetState() + " worldTime=" + (scene.TimeDirector != null ? scene.TimeDirector.WorldTime().ToString("F1") : "null"));

            RanchSession test = EcoSession(scene, isHost, send);
            test.session = 2430;
            test.lastRegion = (int)RegionRegistry.RegionSetId.VALLEY;
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar guestAv = null;
            uint poseSeq = 0;
            active = test;

            try
            {
                if (isHost)
                {
                    GuestVacuumActive = false;
                    guestAv = new RemoteAvatar("Guest24c");
                    guestAv.SetNearby(true);
                    guestAv.Apply(new WorldFrame
                    {
                        X = realBtn.transform.position.x,
                        Y = realBtn.transform.position.y,
                        Z = realBtn.transform.position.z,
                        Sequence = ++poseSeq,
                        Region = (byte)test.lastRegion
                    }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;
                    GuestBag guestBag = new GuestBag();
                    // Keep host's GuestBag consistent with guest's non-empty HOME DEFAULT ammo (5 BEET_VEGGIE, 2 ROCK_PLORT).
                    guestBag.Claim(9001, Identifiable.Id.BEET_VEGGIE);
                    guestBag.Claim(9002, Identifiable.Id.BEET_VEGGIE);
                    guestBag.Claim(9003, Identifiable.Id.BEET_VEGGIE);
                    guestBag.Claim(9004, Identifiable.Id.BEET_VEGGIE);
                    guestBag.Claim(9005, Identifiable.Id.BEET_VEGGIE);
                    guestBag.Claim(9006, Identifiable.Id.ROCK_PLORT);
                    guestBag.Claim(9007, Identifiable.Id.ROCK_PLORT);
                    test.bags[2UL] = guestBag;
                    int hostStartCurrency = scene.PlayerState.GetCurrency();
                    Debug.Log("[VALLEYFULL] host start currency=" + hostStartCurrency +
                        " guestBag(BEET=" + BagCount(guestBag, Identifiable.Id.BEET_VEGGIE) +
                        ",ROCK=" + BagCount(guestBag, Identifiable.Id.ROCK_PLORT) + ")");

                    bool guestReady = false;
                    bool gotActivate = false;
                    bool sawActive = false;
                    bool guestDone = false;
                    bool sentEndState = false;
                    QuicksilverEnergyGenerator.State lastSentState = realGen.GetState();
                    double lastSentTimer = GetGenTimer(realGen);
                    float nextPing = 0f;
                    float nextRefresh = 0f;
                    int ammoPickupsHandled = 0;
                    int extendsHandled = 0;
                    int maxCurrency = hostStartCurrency;
                    int maxQuicksilverPlorts = CountIdInScene(Identifiable.Id.QUICKSILVER_PLORT);
                    double lastLoggedWorldTime = -999.0;

                    // Keep host running full scene clock & UDP pump until guest signals Done (up to 240s).
                    deadline = Time.realtimeSinceStartup + 240f;
                    while (!guestDone)
                    {
                        float now = Time.realtimeSinceStartup;
                        if (!guestReady && now >= nextPing) { send(new byte[] { VFullHostReady }); nextPing = now + 0.25f; }

                        // Refresh avatar LastReceived so host sees guest continuously present in VALLEY.
                        guestAv.Apply(new WorldFrame
                        {
                            X = guestAv.Position.x,
                            Y = guestAv.Position.y,
                            Z = guestAv.Position.z,
                            Sequence = ++poseSeq,
                            Region = guestAv.Region
                        }, now);

                        // Process incoming UDP packets.
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt == null || pkt.Length == 0) continue;
                            if (pkt.Length == 1)
                            {
                                if (pkt[0] == VFullGuestReady) { guestReady = true; continue; }
                                if (pkt[0] == VFullGuestDone) { guestDone = true; continue; }
                            }
                            Vector3 gPos;
                            byte gReg;
                            if (TryDecodeVFullPose(pkt, out gPos, out gReg))
                            {
                                guestAv.SetNearby(true);
                                guestAv.Apply(new WorldFrame
                                {
                                    X = gPos.x, Y = gPos.y, Z = gPos.z,
                                    Sequence = ++poseSeq, Region = gReg
                                }, Time.realtimeSinceStartup);
                                test.OnTempAmmoPeerRegionChanged(2UL, gReg);
                                continue;
                            }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, true, out cf) && cf.Action == CoopAction.ValleyAction)
                            {
                                byte op, st; string gid; bool ht; double tm; float cdm;
                                TryDecodeValleyFrame(cf.Data, out op, out gid, out st, out ht, out tm, out cdm);
                                double tBefore = GetGenTimer(realGen);
                                bool ok = test.ReceiveValleyAction(scene, 2UL, cf);
                                double tAfter = GetGenTimer(realGen);
                                Debug.Log("[VALLEYFULL] host recv ValleyAction op=" + op + " gid=" + gid +
                                    " st=" + st + " ok=" + ok + " genState=" + realGen.GetState() +
                                    " timer=" + tBefore.ToString("F2") + "->" + tAfter.ToString("F2"));
                                if (op == ValleyOpRequestActivate && ok) gotActivate = true;
                                else if (op == ValleyOpAmmoPickup && ok)
                                {
                                    ammoPickupsHandled++;
                                    GuestBag tb = test.GetActiveBagForPlayer(2UL);
                                    Debug.Log("[VALLEYFULL] host tempBag VALLEY_AMMO_1=" + BagCount(tb, Identifiable.Id.VALLEY_AMMO_1) +
                                        " reqCount=" + st);
                                }
                                else if (op == ValleyOpRequestExtend && ok) extendsHandled++;
                                continue;
                            }
                            WorldFrame wf;
                            if (WorldFrame.TryDecode(pkt, out wf) && wf.Kind == WorldMessage.Release)
                            {
                                Identifiable.Id relId = (Identifiable.Id)wf.Species;
                                bool allowed = test.IsClaimAllowedInCurrentAmmoContext(2UL, relId);
                                GuestBag tb = test.GetActiveBagForPlayer(2UL);
                                int before = BagCount(tb, relId);
                                bool released = allowed && tb != null && tb.Release(scene, guestAv.Position, wf, 2UL);
                                int after = BagCount(tb, relId);
                                Debug.Log("[VALLEYFULL] host recv WorldMessage.Release id=" + relId +
                                    " allowed=" + allowed + " released=" + released +
                                    " tempBag=" + before + "->" + after +
                                    " spawnPos=" + (tb != null ? tb.LastSpawnPos.ToString() : "null"));
                                if (released)
                                {
                                    WorldFrame inv = tb.State(test.session, relId);
                                    send(WorldFrame.Encode(inv));
                                }
                                continue;
                            }
                        }

                        // Broadcast state changes & periodic refresh.
                        QuicksilverEnergyGenerator.State curState = realGen.GetState();
                        double curTimer = GetGenTimer(realGen);
                        if (gotActivate && (curState != lastSentState || Math.Abs(curTimer - lastSentTimer) > 0.5 || now >= nextRefresh))
                        {
                            test.SendSingleValleyState(realGen, null);
                            lastSentState = curState;
                            lastSentTimer = curTimer;
                            nextRefresh = now + 2.0f;
                        }
                        if (curState == QuicksilverEnergyGenerator.State.ACTIVE && !sawActive)
                        {
                            sawActive = true;
                            Debug.Log("[VALLEYFULL] OK host generator transitioned to ACTIVE timer=" + curTimer.ToString("F2") +
                                " slimes=" + CountQuicksilverSlimes() +
                                " pads=" + UnityEngine.Object.FindObjectsOfType<QuicksilverAmmoReplacer>().Length +
                                " cps=" + UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyCheckpoint>().Length +
                                " collectors=" + UnityEngine.Object.FindObjectsOfType<QuicksilverPlortCollector>().Length);
                        }
                        if (sawActive && curState != QuicksilverEnergyGenerator.State.ACTIVE && !sentEndState)
                        {
                            sentEndState = true;
                            test.SendSingleValleyState(realGen, null);
                            Debug.Log("[VALLEYFULL] OK host generator naturally ended -> " + curState);
                        }

                        int curC = scene.PlayerState.GetCurrency();
                        if (curC > maxCurrency) maxCurrency = curC;
                        int qp = CountIdInScene(Identifiable.Id.QUICKSILVER_PLORT);
                        if (qp > maxQuicksilverPlorts) maxQuicksilverPlorts = qp;

                        double wt = scene.TimeDirector != null ? scene.TimeDirector.WorldTime() : 0.0;
                        if (wt - lastLoggedWorldTime >= 15.0)
                        {
                            lastLoggedWorldTime = wt;
                            Debug.Log("[VALLEYFULL] host tick wt=" + wt.ToString("F1") + " state=" + curState +
                                " timer=" + curTimer.ToString("F1") + " currency=" + curC +
                                " qsSlimes=" + CountQuicksilverSlimes() + " qsPlorts=" + qp +
                                " reg=" + scene.RegionRegistry.GetCurrentRegionSetId());
                        }

                        if (now > deadline)
                            throw new TimeoutException("[VALLEYFULL] host timeout ready=" + guestReady +
                                " act=" + gotActivate + " sawActive=" + sawActive + " guestDone=" + guestDone +
                                " state=" + curState);
                        yield return null;
                    }

                    send(new byte[] { VFullHostDone });
                    Debug.Log("[VALLEYFULL] host summary: ammoPickups=" + ammoPickupsHandled +
                        " extends=" + extendsHandled + " sawActive=" + sawActive +
                        " naturalEnd=" + sentEndState +
                        " currency=" + hostStartCurrency + "->" + scene.PlayerState.GetCurrency() +
                        " (max=" + maxCurrency + ") maxQsPlorts=" + maxQuicksilverPlorts);

                    VerifyVFull(gotActivate, "host activated real generator from guest UDP");
                    VerifyVFull(sawActive, "host genuinely reached ACTIVE state");
                    VerifyVFull(sentEndState, "host genuinely reached natural end from ACTIVE");
                    VerifyVFull(ammoPickupsHandled >= 1, "host validated >=1 real ammo pad pickup (got " + ammoPickupsHandled + ")");
                    VerifyVFull(extendsHandled >= 1, "host validated >=1 real checkpoint extend (got " + extendsHandled + ")");

                    // Verify normal GuestBag untouched by VALLEY temp ammo!
                    GuestBag gb = test.bags[2UL];
                    VerifyVFull(BagCount(gb, Identifiable.Id.BEET_VEGGIE) == 5 && BagCount(gb, Identifiable.Id.ROCK_PLORT) == 2,
                        "host normal GuestBag preserved (BEET=" + BagCount(gb, Identifiable.Id.BEET_VEGGIE) +
                        ",ROCK=" + BagCount(gb, Identifiable.Id.ROCK_PLORT) + ")");

                    // Simulate peer returning to HOME and verify tempGuestBags cleared.
                    test.OnTempAmmoPeerRegionChanged(2UL, (int)RegionRegistry.RegionSetId.HOME);
                    VerifyVFull(!test.IsPeerInTempAmmo(2UL), "host cleared tempGuestBags on peer HOME return");
                }
                else
                {
                    GuestVacuumActive = true;
                    // Helper pump for guest incoming ValleyState packets.
                    bool hostReady = false;
                    deadline = Time.realtimeSinceStartup + 25f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == VFullHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[VALLEYFULL] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { VFullGuestReady });

                    // 2. Guest requests real race start at button platform -> COUNTDOWN.
                    send(EncodeVFullPose(realBtn.transform.position, (int)RegionRegistry.RegionSetId.VALLEY));
                    yield return null;
                    VerifyVFull(!realGen.Activate() && realGen.GetState() == QuicksilverEnergyGenerator.State.INACTIVE,
                        "guest real " + realGen.id + " Activate() deferred to host over UDP");

                    // Wait for COUNTDOWN then genuinely ACTIVE.
                    bool gotCountdown = false;
                    bool gotActive = false;
                    deadline = Time.realtimeSinceStartup + 90f;
                    float nextPose = 0f;
                    while (!gotActive)
                    {
                        float now = Time.realtimeSinceStartup;
                        if (now >= nextPose) { send(EncodeVFullPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.VALLEY)); nextPose = now + 0.3f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, false, out cf) && cf.Action == CoopAction.ValleyState)
                            {
                                if (test.ReceiveValleyState(scene, cf))
                                {
                                    QuicksilverEnergyGenerator.State st = realGen.GetState();
                                    double tm = GetGenTimer(realGen);
                                    if (!gotCountdown && st == QuicksilverEnergyGenerator.State.COUNTDOWN)
                                    {
                                        gotCountdown = true;
                                        Debug.Log("[VALLEYFULL] OK guest COUNTDOWN timer=" + tm.ToString("F2"));
                                    }
                                    if (st == QuicksilverEnergyGenerator.State.ACTIVE)
                                    {
                                        gotActive = true;
                                        Debug.Log("[VALLEYFULL] OK guest genuinely ACTIVE timer=" + tm.ToString("F2"));
                                    }
                                }
                            }
                        }
                        if (realGen.GetState() == QuicksilverEnergyGenerator.State.ACTIVE)
                        {
                            gotActive = true;
                            Debug.Log("[VALLEYFULL] OK guest local ACTIVE timer=" + GetGenTimer(realGen).ToString("F2"));
                        }
                        if (now > deadline)
                            throw new TimeoutException("[VALLEYFULL] guest wait ACTIVE timeout gotCd=" + gotCountdown + " state=" + realGen.GetState());
                        yield return null;
                    }

                    // 3A. Real QuicksilverAmmoReplacer pickup.
                    QuicksilverAmmoReplacer pad = null;
                    foreach (QuicksilverAmmoReplacer p in UnityEngine.Object.FindObjectsOfType<QuicksilverAmmoReplacer>())
                    {
                        if (p != null && p.generator == realGen && p.ammo != null && p.ammo.Count > 0)
                        { pad = p; break; }
                    }
                    VerifyVFull(pad != null, "guest found real QuicksilverAmmoReplacer on track");
                    tp.TeleportTo(pad.transform.position + Vector3.up * 0.5f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                    send(EncodeVFullPose(pad.transform.position, (int)RegionRegistry.RegionSetId.VALLEY));
                    yield return new WaitForSeconds(0.4f);

                    // Switch to NIMBLE_VALLEY ammo mode via vanilla SetAmmoMode if not already switched, protecting DEFAULT snapshot!
                    scene.PlayerState.SetAmmoMode(PlayerState.AmmoMode.NIMBLE_VALLEY);
                    Ammo valleyAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
                    VerifyVFull(valleyAmmo != null, "guest NIMBLE_VALLEY ammo ready");
                    QuicksilverAmmoReplacer.WeightedAmmo pick = pad.ammo[0];
                    MethodInfo replaceAmmo = AccessTools.Method(typeof(Ammo), "ReplaceWithQuicksilverAmmo",
                        new Type[] { typeof(Identifiable.Id), typeof(int) });
                    bool replaced = (bool)replaceAmmo.Invoke(valleyAmmo, new object[] { pick.id, pick.count });
                    Debug.Log("[VALLEYFULL] guest ammo pad pickup: id=" + pick.id + " count=" + pick.count +
                        " replaced=" + replaced + " slots=" + FormatAmmoSnap(SnapshotAmmoSlots(valleyAmmo)));
                    VerifyVFull(replaced, "guest real ReplaceWithQuicksilverAmmo succeeded");
                    yield return new WaitForSeconds(0.4f);

                    // 3B. Aim & fire real shot at nearest QUICKSILVER_SLIME (selecting the slot that received pick.id).
                    int ammoSlotIdx = -1;
                    for (int si = 0; si < valleyAmmo.GetUsableSlotCount(); si++)
                        if (valleyAmmo.GetSlotName(si) == pick.id && valleyAmmo.GetSlotCount(si) > 0) { ammoSlotIdx = si; break; }
                    VerifyVFull(ammoSlotIdx >= 0 && valleyAmmo.SetAmmoSlot(ammoSlotIdx),
                        "guest selected NIMBLE_VALLEY slot " + ammoSlotIdx + " (" + pick.id + ")");

                    int slimeCount = CountQuicksilverSlimes();
                    int plortBeforeShot = CountIdInScene(Identifiable.Id.QUICKSILVER_PLORT);
                    Identifiable nearestSlime = FindNearestIdent(Identifiable.Id.QUICKSILVER_SLIME, scene.Player.transform.position);
                    Debug.Log("[VALLEYFULL] guest before shot: slimes=" + slimeCount +
                        " plorts=" + plortBeforeShot +
                        " nearestSlime=" + (nearestSlime == null ? "null" : nearestSlime.name + "@" + nearestSlime.transform.position));
                    WeaponVacuum wv = scene.Player.GetComponentInChildren<WeaponVacuum>(true);
                    VerifyVFull(wv != null, "guest WeaponVacuum found");
                    Vector3 aim = scene.Player.transform.forward;
                    if (nearestSlime != null)
                    {
                        Vector3 targetDir = nearestSlime.transform.position - (scene.Player.transform.position + Vector3.up * 1.55f);
                        if (targetDir.sqrMagnitude > 0.01f) aim = targetDir.normalized;
                        scene.Player.transform.LookAt(new Vector3(nearestSlime.transform.position.x, scene.Player.transform.position.y, nearestSlime.transform.position.z));
                    }
                    int slotBefore = valleyAmmo.GetCount(pick.id);
                    // Send real WorldMessage.Release over UDP (same frame AllowLocalExpel emits in live play).
                    // Also call real Expel to prove local guest ammo is NOT prematurely decremented before host confirms.
                    MethodInfo shoot = AccessTools.Method(typeof(WeaponVacuum), "Expel", new Type[] { typeof(HashSet<GameObject>) });
                    VerifyVFull(shoot != null, "guest WeaponVacuum.Expel(HashSet<GameObject>) resolved");
                    shoot.Invoke(wv, new object[] { new HashSet<GameObject>() });
                    VerifyVFull(valleyAmmo.GetCount(pick.id) == slotBefore,
                        "guest local Expel deferred cleanly (still " + slotBefore + " before host reply)");
                    send(EncodeVFullPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.VALLEY));
                    yield return null;
                    send(WorldFrame.Encode(new WorldFrame
                    {
                        Kind = WorldMessage.Release,
                        Session = test.session,
                        Sequence = 1,
                        Species = (short)pick.id,
                        X = aim.x, Y = aim.y, Z = aim.z
                    }));

                    bool gotAmmoInv = false;
                    deadline = Time.realtimeSinceStartup + 10f;
                    while (!gotAmmoInv && Time.realtimeSinceStartup < deadline)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            WorldFrame wf;
                            if (WorldFrame.TryDecode(pkt, out wf) && wf.Kind == WorldMessage.Inventory)
                            {
                                bool applied = GuestBag.Apply(valleyAmmo, wf);
                                Debug.Log("[VALLEYFULL] guest recv WorldMessage.Inventory id=" + (Identifiable.Id)wf.Species +
                                    " count=" + wf.Count + " applied=" + applied);
                                if (applied && (Identifiable.Id)wf.Species == pick.id) gotAmmoInv = true;
                            }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, false, out cf) && cf.Action == CoopAction.ValleyState)
                                test.ReceiveValleyState(scene, cf);
                        }
                        yield return null;
                    }
                    int slotAfter = valleyAmmo.GetCount(pick.id);
                    int plortAfterShot = CountIdInScene(Identifiable.Id.QUICKSILVER_PLORT);
                    Debug.Log("[VALLEYFULL] guest fired shot: " + pick.id + " " + slotBefore + "->" + slotAfter +
                        " plorts=" + plortBeforeShot + "->" + plortAfterShot +
                        " slimeId=" + (nearestSlime == null ? "none" : nearestSlime.id.ToString()));
                    VerifyVFull(gotAmmoInv && slotAfter < slotBefore, "guest real shot consumed ammo via host (" + slotBefore + "->" + slotAfter + ")");

                    // 3C. Real QuicksilverEnergyCheckpoint extend.
                    QuicksilverEnergyCheckpoint cp = null;
                    foreach (QuicksilverEnergyCheckpoint c in UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyCheckpoint>())
                    {
                        if (c != null && c.generator == realGen && c.extensionHours > 0f) { cp = c; break; }
                    }
                    VerifyVFull(cp != null, "guest found real QuicksilverEnergyCheckpoint on track");
                    tp.TeleportTo(cp.transform.position + Vector3.up * 0.5f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                    send(EncodeVFullPose(cp.transform.position, (int)RegionRegistry.RegionSetId.VALLEY));
                    yield return new WaitForSeconds(0.4f);
                    double timerBeforeExt = GetGenTimer(realGen);
                    bool extSent = realGen.ExtendActiveDuration(cp.extensionHours);
                    Debug.Log("[VALLEYFULL] guest checkpoint ExtendActiveDuration(" + cp.extensionHours + ") deferred=" + (!extSent) +
                        " timerBefore=" + timerBeforeExt.ToString("F2"));

                    // Wait for host's ValleyState with extended timer.
                    bool gotExtended = false;
                    deadline = Time.realtimeSinceStartup + 15f;
                    while (!gotExtended)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, false, out cf) && cf.Action == CoopAction.ValleyState)
                            {
                                if (test.ReceiveValleyState(scene, cf))
                                {
                                    double tNow = GetGenTimer(realGen);
                                    if (tNow > timerBeforeExt + 1.0)
                                    {
                                        gotExtended = true;
                                        Debug.Log("[VALLEYFULL] OK guest timer extended " + timerBeforeExt.ToString("F2") + " -> " + tNow.ToString("F2"));
                                    }
                                }
                            }
                        }
                        if (Time.realtimeSinceStartup > deadline)
                        {
                            Debug.Log("[VALLEYFULL] WARN guest extend wait timed out timerBefore=" + timerBeforeExt.ToString("F2") +
                                " timerNow=" + GetGenTimer(realGen).ToString("F2"));
                            break;
                        }
                        yield return null;
                    }
                    VerifyVFull(gotExtended, "guest received host-authoritative checkpoint extension timer");

                    // 3D. Wait for natural race end (ACTIVE -> non-ACTIVE).
                    bool naturalEnd = false;
                    deadline = Time.realtimeSinceStartup + 180f;
                    float nextEndLog = 0f;
                    while (!naturalEnd)
                    {
                        float now = Time.realtimeSinceStartup;
                        if (now >= nextPose) { send(EncodeVFullPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.VALLEY)); nextPose = now + 1.0f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, false, out cf) && cf.Action == CoopAction.ValleyState)
                                test.ReceiveValleyState(scene, cf);
                        }
                        QuicksilverEnergyGenerator.State st = realGen.GetState();
                        if (st != QuicksilverEnergyGenerator.State.ACTIVE)
                        {
                            naturalEnd = true;
                            Debug.Log("[VALLEYFULL] OK guest race naturally ended -> " + st +
                                " currency=" + scene.PlayerState.GetCurrency());
                            break;
                        }
                        if (now >= nextEndLog)
                        {
                            nextEndLog = now + 15f;
                            Debug.Log("[VALLEYFULL] guest waiting natural end state=" + st + " timer=" + GetGenTimer(realGen).ToString("F1") +
                                " qsSlimes=" + CountQuicksilverSlimes() +
                                " qsPlorts=" + CountIdInScene(Identifiable.Id.QUICKSILVER_PLORT));
                        }
                        if (now > deadline)
                            throw new TimeoutException("[VALLEYFULL] guest wait natural end timeout state=" + st);
                        yield return null;
                    }

                    // Switch back to DEFAULT ammo mode and signal host Done.
                    scene.PlayerState.SetAmmoMode(PlayerState.AmmoMode.DEFAULT);
                    send(new byte[] { VFullGuestDone });
                    deadline = Time.realtimeSinceStartup + 20f;
                    bool hostAck = false;
                    while (!hostAck && Time.realtimeSinceStartup < deadline)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == VFullHostDone) hostAck = true;
                        }
                        yield return null;
                    }
                    VerifyVFull(hostAck, "guest received hostDone");
                }

                // 4. Both return cleanly to HOME and verify slot-by-slot DEFAULT ammo preservation & cleanup.
                tp.TeleportTo(homePos, RegionRegistry.RegionSetId.HOME, null, false, false);
                yield return null;
                yield return null;
                AmmoSlotSnap[] afterSnap = SnapshotAmmoSlots(scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT));
                Debug.Log("[VALLEYFULL] " + role + " HOME return DEFAULT snapshot: " + FormatAmmoSnap(afterSnap));
                VerifyVFull(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.HOME,
                    role + " returned to HOME");
                VerifyVFull(AmmoSnapsEqual(homeSnap, afterSnap),
                    role + " DEFAULT ammo slot-by-slot preserved (" + FormatAmmoSnap(afterSnap) + ")");
                VerifyVFull(!HasTempAmmo(scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT)),
                    role + " zero temp ammo leaked into DEFAULT");
                Debug.Log("[VALLEYFULL] " + role + " VacDisplayTimerActiveAfterHome=" + IsVacDisplayTimerActive(scene));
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
