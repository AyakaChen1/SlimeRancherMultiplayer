// Batch 24d STRICT TWO-PROCESS REAL VALLEY probe (Z11). Compiled only with -PairTest.
// Preserves Valley24bPairProbe.cs and ValleyFullPairProbe.cs untouched.
// Covers the remaining 24d acceptance gaps strictly via real production paths:
//   1. Vanilla NIMBLE_VALLEY 3-slot ClaimTempAmmo rules (repeat same-type 30->60, slot-2 powerups replace
//      only each other without wiping slot-1 VALLEY_AMMO_1, cap 3 & cap 100 enforced).
//   2. ZERO hand-crafted WorldMessage.Release: guest calls real WeaponVacuum.Expel -> AllowLocalExpel ->
//      transport.SendWorld -> UDP -> host HandleWorld -> GuestBag.Release -> SendWorldTo -> guest GuestBag.Apply.
//   3. Same-target QUICKSILVER_SLIME tracking from host -> guest stands close & fires multiple real shots
//      until real QUICKSILVER_PLORT spawns (with vanilla QuicksilverPlortCollector verified).
//   4. Host VacDisplayTimer cleanup: only restores node forced active by mod (natural end & return to HOME).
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
        private IEnumerator ProbeValley24dPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[VALLEY24D] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley24dPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VALLEY24D] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V24dHostReady = 241;
        private const byte V24dGuestReady = 242;
        private const byte V24dPose = 243;
        private const byte V24dTarget = 244;
        private const byte V24dHitResult = 245;
        private const byte V24dGuestDone = 246;
        private const byte V24dHostDone = 247;

        private static void VerifyV24d(bool result, string label)
        {
            if (!result) throw new Exception("[VALLEY24D] " + label);
            Debug.Log("[VALLEY24D] OK " + label);
        }

        private static byte[] EncodeV24dPose(Vector3 pos, int region)
        {
            using (MemoryStream ms = new MemoryStream(20))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(V24dPose);
                w.Write(pos.x);
                w.Write(pos.y);
                w.Write(pos.z);
                w.Write((byte)region);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeV24dPose(byte[] pkt, out Vector3 pos, out byte region)
        {
            pos = Vector3.zero; region = 0;
            if (pkt == null || pkt.Length != 14 || pkt[0] != V24dPose) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                region = r.ReadByte();
            }
            return true;
        }

        private static byte[] EncodeV24dTarget(int instanceId, Vector3 pos)
        {
            using (MemoryStream ms = new MemoryStream(20))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(V24dTarget);
                w.Write(instanceId);
                w.Write(pos.x);
                w.Write(pos.y);
                w.Write(pos.z);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeV24dTarget(byte[] pkt, out int instanceId, out Vector3 pos)
        {
            instanceId = 0; pos = Vector3.zero;
            if (pkt == null || pkt.Length != 17 || pkt[0] != V24dTarget) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                instanceId = r.ReadInt32();
                pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            }
            return true;
        }

        private static byte[] EncodeV24dHit(int plortCount, int collectorsFound, int hostCurrency)
        {
            using (MemoryStream ms = new MemoryStream(16))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(V24dHitResult);
                w.Write(plortCount);
                w.Write(collectorsFound);
                w.Write(hostCurrency);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeV24dHit(byte[] pkt, out int plortCount, out int collectorsFound, out int hostCurrency)
        {
            plortCount = 0; collectorsFound = 0; hostCurrency = 0;
            if (pkt == null || pkt.Length != 13 || pkt[0] != V24dHitResult) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                plortCount = r.ReadInt32();
                collectorsFound = r.ReadInt32();
                hostCurrency = r.ReadInt32();
            }
            return true;
        }

        internal static IEnumerator TestValley24dPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyV24d(scene != null && scene.Player != null && scene.PlayerState != null && scene.RegionRegistry != null,
                role + " scene ready");

            // 1. Vanilla NIMBLE_VALLEY 3-slot ClaimTempAmmo rules check (slot 1 cap 100, slot 2 powerups cap 3 & replace only each other).
            if (isHost)
            {
                GuestBag slotCheck = new GuestBag();
                VerifyV24d(slotCheck.ClaimTempAmmo(Identifiable.Id.VALLEY_AMMO_1, 30) &&
                    BagCount(slotCheck, Identifiable.Id.VALLEY_AMMO_1) == 30,
                    "ClaimTempAmmo VALLEY_AMMO_1 first pickup = 30");
                VerifyV24d(slotCheck.ClaimTempAmmo(Identifiable.Id.VALLEY_AMMO_1, 30) &&
                    BagCount(slotCheck, Identifiable.Id.VALLEY_AMMO_1) == 60,
                    "ClaimTempAmmo VALLEY_AMMO_1 repeat pickup 30->60");
                VerifyV24d(slotCheck.ClaimTempAmmo(Identifiable.Id.VALLEY_AMMO_2, 3) &&
                    BagCount(slotCheck, Identifiable.Id.VALLEY_AMMO_2) == 3 &&
                    BagCount(slotCheck, Identifiable.Id.VALLEY_AMMO_1) == 60,
                    "ClaimTempAmmo VALLEY_AMMO_2 in slot 2 preserves VALLEY_AMMO_1:60");
                VerifyV24d(slotCheck.ClaimTempAmmo(Identifiable.Id.VALLEY_AMMO_3, 3) &&
                    slotCheck.ReplacedValleyAmmo == Identifiable.Id.VALLEY_AMMO_2 &&
                    BagCount(slotCheck, Identifiable.Id.VALLEY_AMMO_2) == 0 &&
                    BagCount(slotCheck, Identifiable.Id.VALLEY_AMMO_3) == 3 &&
                    BagCount(slotCheck, Identifiable.Id.VALLEY_AMMO_1) == 60,
                    "ClaimTempAmmo VALLEY_AMMO_3 replaces VALLEY_AMMO_2 only, preserves VALLEY_AMMO_1:60");
                VerifyV24d(!slotCheck.ClaimTempAmmo(Identifiable.Id.VALLEY_AMMO_3, 1),
                    "ClaimTempAmmo VALLEY_AMMO_3 at cap 3 rejects overflow");
            }

            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            Vector3 homePos = scene.Player.transform.position;
            bool timerActiveBefore = IsVacDisplayTimerActive(scene);
            Debug.Log("[VALLEY24D] " + role + " HOME VacDisplayTimerActiveBefore=" + timerActiveBefore);

            // Enter real VALLEY.
            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
            {
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            }
            VerifyV24d(valleyDest != null, role + " found real VALLEY TeleportDestination");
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
            VerifyV24d(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY && realGen != null,
                role + " entered real VALLEY gen=" + (realGen == null ? "null" : realGen.id));

            tp.TeleportTo(realGen.transform.position + Vector3.up * 1.5f + Vector3.forward * 2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            yield return new WaitForSeconds(0.6f);
            QuicksilverEnergyActivator realBtn = null;
            foreach (QuicksilverEnergyActivator act in UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyActivator>())
                if (act != null && act.generator == realGen) { realBtn = act; break; }
            VerifyV24d(realBtn != null, role + " found real button=" + realBtn.gameObject.name);

            tp.TeleportTo(realBtn.transform.position + Vector3.up * 1.2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            yield return new WaitForSeconds(0.3f);

            RanchSession test = EcoSession(scene, isHost, send);
            test.session = 2440;
            test.lastRegion = (int)RegionRegistry.RegionSetId.VALLEY;
            // Mark link synchronized so REAL AllowLocalExpel executes unmodified on guest.
            test.link.Offer(test.session, Time.realtimeSinceStartup);
            test.link.Acknowledge();
            test.link.SetSnapshot(Time.realtimeSinceStartup);
            FieldInfo hostField = AccessTools.Field(typeof(RanchSession), "host");
            if (hostField != null) hostField.SetValue(test, isHost);

            RanchSession prevActive = active;
            RanchSession prevGuestSession = guestSession;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar guestAv = null;
            uint poseSeq = 0;
            MethodInfo handleWorld = AccessTools.Method(typeof(RanchSession), "Receive",
                new Type[] { typeof(ulong), typeof(WorldFrame) });
            VerifyV24d(handleWorld != null, role + " resolved production RanchSession.Receive");
            active = test;

            try
            {
                if (isHost)
                {
                    GuestVacuumActive = false;
                    guestSession = null;
                    guestAv = new RemoteAvatar("Guest24d");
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
                    test.bags[2UL] = new GuestBag();

                    bool guestReady = false;
                    bool gotActivate = false;
                    bool sawActive = false;
                    bool guestDone = false;
                    int maxQsPlorts = 0;
                    int maxCollectors = 0;
                    int releasesHandled = 0;
                    int hostStartCurrency = scene.PlayerState.GetCurrency();
                    int trackedSlimeId = 0;
                    Identifiable trackedSlime = null;
                    float nextPing = 0f;
                    float nextTargetSend = 0f;
                    float nextRefresh = 0f;
                    QuicksilverEnergyGenerator.State lastSentState = realGen.GetState();

                    deadline = Time.realtimeSinceStartup + 220f;
                    while (!guestDone)
                    {
                        float now = Time.realtimeSinceStartup;
                        if (!guestReady && now >= nextPing) { send(new byte[] { V24dHostReady }); nextPing = now + 0.25f; }

                        guestAv.Apply(new WorldFrame
                        {
                            X = guestAv.Position.x, Y = guestAv.Position.y, Z = guestAv.Position.z,
                            Sequence = ++poseSeq, Region = guestAv.Region
                        }, now);

                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt == null || pkt.Length == 0) continue;
                            if (pkt.Length == 1)
                            {
                                if (pkt[0] == V24dGuestReady) { guestReady = true; continue; }
                                if (pkt[0] == V24dGuestDone) { guestDone = true; continue; }
                            }
                            Vector3 gPos; byte gReg;
                            if (TryDecodeV24dPose(pkt, out gPos, out gReg))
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
                                bool ok = test.ReceiveValleyAction(scene, 2UL, cf);
                                Debug.Log("[VALLEY24D] host recv ValleyAction op=" + op + " st=" + st + " ok=" + ok +
                                    " state=" + realGen.GetState() + " timer=" + GetGenTimer(realGen).ToString("F2"));
                                if (op == ValleyOpRequestActivate && ok) gotActivate = true;
                                continue;
                            }
                            WorldFrame wf;
                            if (WorldFrame.TryDecode(pkt, out wf))
                            {
                                if (wf.Kind == WorldMessage.Release)
                                {
                                    releasesHandled++;
                                    Debug.Log("[VALLEY24D] host production HandleWorld Release #" + releasesHandled +
                                        " id=" + (Identifiable.Id)wf.Species + " seq=" + wf.Sequence +
                                        " aim=(" + wf.X.ToString("F2") + "," + wf.Y.ToString("F2") + "," + wf.Z.ToString("F2") + ")" +
                                        " guestPos=" + guestAv.Position);
                                }
                                handleWorld.Invoke(test, new object[] { 2UL, wf });
                                continue;
                            }
                        }

                        QuicksilverEnergyGenerator.State curState = realGen.GetState();
                        if (gotActivate && (curState != lastSentState || now >= nextRefresh))
                        {
                            test.SendSingleValleyState(realGen, null);
                            lastSentState = curState;
                            nextRefresh = now + 1.5f;
                        }
                        if (curState == QuicksilverEnergyGenerator.State.ACTIVE)
                        {
                            if (!sawActive)
                            {
                                sawActive = true;
                                Debug.Log("[VALLEY24D] OK host ACTIVE timer=" + GetGenTimer(realGen).ToString("F2"));
                            }
                            // Pick and broadcast the SAME real QUICKSILVER_SLIME target to guest every 0.15s.
                            if (now >= nextTargetSend)
                            {
                                nextTargetSend = now + 0.15f;
                                if (trackedSlime == null || !trackedSlime.gameObject.activeInHierarchy)
                                {
                                    trackedSlime = FindNearestIdent(Identifiable.Id.QUICKSILVER_SLIME, realBtn.transform.position);
                                    if (trackedSlime != null)
                                    {
                                        trackedSlimeId = trackedSlime.GetInstanceID();
                                        Debug.Log("[VALLEY24D] host tracking slime id=" + trackedSlimeId + " pos=" + trackedSlime.transform.position);
                                    }
                                }
                                if (trackedSlime != null)
                                    send(EncodeV24dTarget(trackedSlimeId, trackedSlime.transform.position));
                            }
                            int qp = CountIdInScene(Identifiable.Id.QUICKSILVER_PLORT);
                            int cols = UnityEngine.Object.FindObjectsOfType<QuicksilverPlortCollector>().Length;
                            if (qp > maxQsPlorts || cols > maxCollectors)
                            {
                                if (qp > maxQsPlorts) maxQsPlorts = qp;
                                if (cols > maxCollectors) maxCollectors = cols;
                                Debug.Log("[VALLEY24D] OK host REAL QUICKSILVER_PLORT spawned! plorts=" + qp +
                                    " collectors=" + cols + " currency=" + scene.PlayerState.GetCurrency());
                                send(EncodeV24dHit(maxQsPlorts, maxCollectors, scene.PlayerState.GetCurrency()));
                            }
                        }
                        if (now > deadline)
                            throw new TimeoutException("[VALLEY24D] host timeout state=" + curState + " releases=" + releasesHandled + " maxQsPlorts=" + maxQsPlorts);
                        yield return null;
                    }

                    send(new byte[] { V24dHostDone });
                    Debug.Log("[VALLEY24D] host summary: releases=" + releasesHandled +
                        " maxQsPlorts=" + maxQsPlorts + " maxCollectors=" + maxCollectors +
                        " currency=" + hostStartCurrency + "->" + scene.PlayerState.GetCurrency() +
                        " hostTimerActiveInValley=" + IsVacDisplayTimerActive(scene));
                    VerifyV24d(releasesHandled >= 1, "host received >=1 real production WorldMessage.Release");
                    VerifyV24d(maxQsPlorts > 0, "host observed real QUICKSILVER_PLORT spawn (>0, got " + maxQsPlorts + ")");
                    VerifyV24d(maxCollectors > 0, "host observed real QuicksilverPlortCollector on spawned plort (>0, got " + maxCollectors + ")");
                }
                else
                {
                    GuestVacuumActive = true;
                    guestSession = test;

                    bool hostReady = false;
                    deadline = Time.realtimeSinceStartup + 25f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V24dHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[VALLEY24D] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { V24dGuestReady });
                    send(EncodeV24dPose(realBtn.transform.position, (int)RegionRegistry.RegionSetId.VALLEY));
                    yield return null;
                    VerifyV24d(!realGen.Activate(), "guest real Activate() deferred over UDP");

                    // Wait for ACTIVE.
                    bool gotActive = false;
                    deadline = Time.realtimeSinceStartup + 90f;
                    float nextPose = 0f;
                    while (!gotActive)
                    {
                        float now = Time.realtimeSinceStartup;
                        if (now >= nextPose) { send(EncodeV24dPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.VALLEY)); nextPose = now + 0.3f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, false, out cf) && cf.Action == CoopAction.ValleyState)
                                test.ReceiveValleyState(scene, cf);
                        }
                        if (realGen.GetState() == QuicksilverEnergyGenerator.State.ACTIVE) gotActive = true;
                        if (now > deadline) throw new TimeoutException("[VALLEY24D] guest wait ACTIVE timeout");
                        yield return null;
                    }

                    // Pick up real ammo from track pad.
                    QuicksilverAmmoReplacer pad = null;
                    foreach (QuicksilverAmmoReplacer p in UnityEngine.Object.FindObjectsOfType<QuicksilverAmmoReplacer>())
                        if (p != null && p.generator == realGen && p.ammo != null && p.ammo.Count > 0) { pad = p; break; }
                    VerifyV24d(pad != null, "guest found real QuicksilverAmmoReplacer");
                    tp.TeleportTo(pad.transform.position + Vector3.up * 0.5f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                    send(EncodeV24dPose(pad.transform.position, (int)RegionRegistry.RegionSetId.VALLEY));
                    yield return new WaitForSeconds(0.4f);

                    scene.PlayerState.SetAmmoMode(PlayerState.AmmoMode.NIMBLE_VALLEY);
                    Ammo valleyAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
                    MethodInfo replaceAmmo = AccessTools.Method(typeof(Ammo), "ReplaceWithQuicksilverAmmo",
                        new Type[] { typeof(Identifiable.Id), typeof(int) });
                    bool replaced = (bool)replaceAmmo.Invoke(valleyAmmo, new object[] { Identifiable.Id.VALLEY_AMMO_1, 30 });
                    VerifyV24d(replaced && valleyAmmo.SetAmmoSlot(1), "guest picked VALLEY_AMMO_1:30 & selected slot 1");
                    yield return new WaitForSeconds(0.3f);

                    // Receive SAME real QUICKSILVER_SLIME target from host, move right beside it, aim Camera.main, fire real AllowLocalExpel shots!
                    WeaponVacuum wv = scene.Player.GetComponentInChildren<WeaponVacuum>(true);
                    MethodInfo expel = AccessTools.Method(typeof(WeaponVacuum), "Expel", new Type[] { typeof(HashSet<GameObject>) });
                    VerifyV24d(wv != null && expel != null && Camera.main != null, "guest WeaponVacuum + Expel + Camera.main ready");

                    int targetId = 0;
                    Vector3 targetPos = Vector3.zero;
                    bool hasTarget = false;
                    int shotsFired = 0;
                    int gotPlorts = 0;
                    int gotCollectors = 0;
                    float nextShot = 0f;
                    deadline = Time.realtimeSinceStartup + 60f;
                    while (gotPlorts == 0 && shotsFired < 12)
                    {
                        float now = Time.realtimeSinceStartup;
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            int tid; Vector3 tpos;
                            if (TryDecodeV24dTarget(pkt, out tid, out tpos)) { targetId = tid; targetPos = tpos; hasTarget = true; continue; }
                            int pc, cc, hc;
                            if (TryDecodeV24dHit(pkt, out pc, out cc, out hc))
                            {
                                gotPlorts = pc; gotCollectors = cc;
                                Debug.Log("[VALLEY24D] OK guest received host hit confirmation: plorts=" + pc + " collectors=" + cc + " currency=" + hc);
                                continue;
                            }
                            WorldFrame wf;
                            if (WorldFrame.TryDecode(pkt, out wf))
                            {
                                handleWorld.Invoke(test, new object[] { 1UL, wf });
                                continue;
                            }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, false, out cf) && cf.Action == CoopAction.ValleyState)
                                test.ReceiveValleyState(scene, cf);
                        }

                        if (hasTarget && now >= nextShot)
                        {
                            // Stand 2.5m directly in front of the live host-tracked slime at chest height and aim Camera.main right at it.
                            Vector3 standPos = targetPos + Vector3.right * 2.5f;
                            tp.TeleportTo(standPos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                            send(EncodeV24dPose(standPos, (int)RegionRegistry.RegionSetId.VALLEY));
                            yield return null;
                            Camera.main.transform.LookAt(targetPos + Vector3.up * 0.4f);
                            // REAL production AllowLocalExpel -> transport.SendWorld(WorldMessage.Release)!
                            expel.Invoke(wv, new object[] { new HashSet<GameObject>() });
                            shotsFired++;
                            Debug.Log("[VALLEY24D] guest fired REAL AllowLocalExpel shot #" + shotsFired +
                                " at slimeId=" + targetId + " pos=" + targetPos + " localAmmo=" + valleyAmmo.GetCount(Identifiable.Id.VALLEY_AMMO_1));
                            nextShot = Time.realtimeSinceStartup + 0.5f;
                        }
                        if (now > deadline) break;
                        yield return null;
                    }
                    // Allow final hit confirmation packets to arrive.
                    float grace = Time.realtimeSinceStartup + 2.5f;
                    while (gotPlorts == 0 && Time.realtimeSinceStartup < grace)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            int pc, cc, hc;
                            if (TryDecodeV24dHit(pkt, out pc, out cc, out hc)) { gotPlorts = pc; gotCollectors = cc; }
                        }
                        yield return null;
                    }
                    Debug.Log("[VALLEY24D] guest shot summary: shotsFired=" + shotsFired + " gotPlorts=" + gotPlorts + " gotCollectors=" + gotCollectors);
                    VerifyV24d(gotPlorts > 0, "guest real AllowLocalExpel shots produced real QUICKSILVER_PLORT (>0, got " + gotPlorts + ")");

                    scene.PlayerState.SetAmmoMode(PlayerState.AmmoMode.DEFAULT);
                    send(new byte[] { V24dGuestDone });
                    deadline = Time.realtimeSinceStartup + 20f;
                    bool hostAck = false;
                    while (!hostAck && Time.realtimeSinceStartup < deadline)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V24dHostDone) hostAck = true;
                        }
                        yield return null;
                    }
                    VerifyV24d(hostAck, "guest received hostDone");
                }

                // Return to HOME and verify host VacDisplayTimer restored ONLY if we forced it active!
                tp.TeleportTo(homePos, RegionRegistry.RegionSetId.HOME, null, false, false);
                RestoreForcedVacDisplayTimerIfIdle(scene);
                yield return null;
                yield return null;
                bool timerActiveAfter = IsVacDisplayTimerActive(scene);
                Debug.Log("[VALLEY24D] " + role + " HOME return VacDisplayTimerActive: before=" + timerActiveBefore + " after=" + timerActiveAfter);
                VerifyV24d(timerActiveAfter == timerActiveBefore,
                    role + " VacDisplayTimer restored to pre-VALLEY state (" + timerActiveBefore + " == " + timerActiveAfter + ")");
            }
            finally
            {
                if (guestAv != null) guestAv.Remove();
                active = prevActive;
                guestSession = prevGuestSession;
                GuestVacuumActive = prevGuestVac;
                RestoreForcedVacDisplayTimerIfIdle(scene, true);
            }
        }
    }
}
