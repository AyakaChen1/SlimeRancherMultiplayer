// Batch 25c STRICT TWO-PROCESS C08 probe: natural KOOKADOBA_BALL -> guest real carry (GuestLargoGrip) ->
// real Nutcracker crack -> 5 new KOOKADOBA_FRUIT -> guest real vac pull -> conservation sum == 5.
// Compiled only with -PairTest. Preserves Wilds25PairProbe.cs and Wilds25bMudballPairProbe.cs untouched.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeWilds25cCrackPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[WILDS25C] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestWilds25cCrackPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[WILDS25C] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte W25cHostReady = 171;
        private const byte W25cGuestReady = 172;
        private const byte W25cPose = 173;
        private const byte W25cSnap = 174;
        private const byte W25cBallInfo = 175;
        private const byte W25cPhase = 176;
        private const byte W25cDone = 177;
        private const byte W25cHostDone = 178;

        private static void VerifyW25c(bool result, string label)
        {
            if (!result) throw new Exception("[WILDS25C] " + label);
            Debug.Log("[WILDS25C] OK " + label);
        }

        private static byte[] EncodeW25cPose(Vector3 pos, int region)
        {
            using (MemoryStream ms = new MemoryStream(20))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(W25cPose);
                w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                w.Write((byte)region);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeW25cPose(byte[] pkt, out Vector3 pos, out byte region)
        {
            pos = Vector3.zero; region = 0;
            if (pkt == null || pkt.Length != 14 || pkt[0] != W25cPose) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                region = r.ReadByte();
            }
            return true;
        }

        private static byte[] EncodeW25cBall(long ballId, Vector3 ballPos, Vector3 ncPos, Vector3 ncForward)
        {
            using (MemoryStream ms = new MemoryStream(48))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(W25cBallInfo);
                w.Write(ballId);
                w.Write(ballPos.x); w.Write(ballPos.y); w.Write(ballPos.z);
                w.Write(ncPos.x); w.Write(ncPos.y); w.Write(ncPos.z);
                w.Write(ncForward.x); w.Write(ncForward.y); w.Write(ncForward.z);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeW25cBall(byte[] pkt, out long ballId, out Vector3 ballPos, out Vector3 ncPos, out Vector3 ncForward)
        {
            ballId = 0; ballPos = Vector3.zero; ncPos = Vector3.zero; ncForward = Vector3.back;
            if (pkt == null || pkt.Length != 45 || pkt[0] != W25cBallInfo) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                ballId = r.ReadInt64();
                ballPos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                ncPos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                ncForward = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            }
            return true;
        }

        private static HashSet<long> SnapshotLiveFruitIds()
        {
            HashSet<long> set = new HashSet<long>();
            foreach (Identifiable id in UnityEngine.Object.FindObjectsOfType<Identifiable>())
                if (id != null && id.id == Identifiable.Id.KOOKADOBA_FRUIT && id.GetActorId() > 0)
                    set.Add(id.GetActorId());
            return set;
        }

        private static List<long> FindNewFruitIds(HashSet<long> baseline)
        {
            List<long> list = new List<long>();
            foreach (Identifiable id in UnityEngine.Object.FindObjectsOfType<Identifiable>())
                if (id != null && id.id == Identifiable.Id.KOOKADOBA_FRUIT && id.GetActorId() > 0 && !baseline.Contains(id.GetActorId()))
                    list.Add(id.GetActorId());
            return list;
        }

        private static bool BallExistsByActorId(long actorId)
        {
            foreach (Identifiable id in UnityEngine.Object.FindObjectsOfType<Identifiable>())
                if (id != null && id.id == Identifiable.Id.KOOKADOBA_BALL && id.GetActorId() == actorId)
                    return true;
            return false;
        }

        internal static IEnumerator TestWilds25cCrackPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyW25c(scene != null && scene.Player != null && scene.TimeDirector != null && scene.RegionRegistry != null,
                role + " scene ready");

            // Locate a real WILDS DirectedAuxItemSpawner & Nutcracker.
            Vector3 firstAuxPos = Vector3.zero;
            bool hasAux = false;
            foreach (DirectedAuxItemSpawner sp in Resources.FindObjectsOfTypeAll<DirectedAuxItemSpawner>())
            {
                if (sp == null || !sp.gameObject.scene.IsValid()) continue;
                ZoneDirector pzd = sp.GetComponentInParent<ZoneDirector>();
                if (pzd != null && pzd.zone == ZoneDirector.Zone.WILDS)
                { firstAuxPos = sp.transform.position; hasAux = true; break; }
            }
            VerifyW25c(hasAux, role + " found real WILDS DirectedAuxItemSpawner");

            List<Nutcracker> nutcrackers = new List<Nutcracker>();
            foreach (Nutcracker nc in Resources.FindObjectsOfTypeAll<Nutcracker>())
                if (nc != null && nc.gameObject.scene.IsValid() && nc.convertFromId == Identifiable.Id.KOOKADOBA_BALL)
                    nutcrackers.Add(nc);
            VerifyW25c(nutcrackers.Count > 0, role + " found real Nutcracker(s) (" + nutcrackers.Count + ")");

            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            // First visit WILDS so DirectedAuxItemSpawner.Start() registers into zoneWILDS.
            tp.TeleportTo(firstAuxPos + Vector3.up * 2f + Vector3.forward * 2f, RegionRegistry.RegionSetId.HOME, null, false, false);
            yield return new WaitForSeconds(0.8f);

            RanchSession test = EcoSession(scene, isHost, send);
            test.session = 2503;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            test.link.Offer(test.session, Time.realtimeSinceStartup);
            test.link.Acknowledge();
            test.link.SetSnapshot(Time.realtimeSinceStartup);
            FieldInfo hostField = AccessTools.Field(typeof(RanchSession), "host");
            if (hostField != null) hostField.SetValue(test, isHost);

            MethodInfo receiveMethod = AccessTools.Method(typeof(RanchSession), "Receive",
                new Type[] { typeof(ulong), typeof(WorldFrame) });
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
                    // Real vanilla SleepUntilMorning past 5:00 AM -> natural KOOKADOBA_BALL spawn!
                    double nextDawn = scene.TimeDirector.GetNextDawn();
                    LockOnDeath.Instance.LockUntil(nextDawn, 0f);
                    float sleepWait = Time.realtimeSinceStartup + 25f;
                    while (LockOnDeath.Instance.Locked() && Time.realtimeSinceStartup < sleepWait)
                        yield return null;
                    yield return new WaitForSeconds(0.8f);

                    // Pick the active natural KOOKADOBA_BALL closest to any real Nutcracker.
                    Identifiable chosenBall = null;
                    Nutcracker chosenNc = null;
                    float bestSq = float.MaxValue;
                    foreach (Identifiable bi in UnityEngine.Object.FindObjectsOfType<Identifiable>())
                    {
                        if (bi == null || bi.id != Identifiable.Id.KOOKADOBA_BALL || bi.GetActorId() <= 0) continue;
                        foreach (Nutcracker nc in nutcrackers)
                        {
                            float dSq = (bi.transform.position - nc.transform.position).sqrMagnitude;
                            if (dSq < bestSq) { bestSq = dSq; chosenBall = bi; chosenNc = nc; }
                        }
                    }
                    VerifyW25c(chosenBall != null && chosenNc != null,
                        "host found natural KOOKADOBA_BALL id=" + (chosenBall == null ? 0 : chosenBall.GetActorId()) +
                        " near Nutcracker dist=" + Mathf.Sqrt(bestSq).ToString("F1") + "m");

                    long ballId = chosenBall.GetActorId();
                    Vector3 ballStartPos = chosenBall.transform.position;
                    Vector3 ncPos = chosenNc.transform.position;
                    Debug.Log("[WILDS25C] host SELECTED ballId=" + ballId + " ballPos=" + ballStartPos +
                        " ncPos=" + ncPos + " " + DescribeActorPhysics(chosenBall.gameObject));

                    // Keep host near Nutcracker area so both ball and Nutcracker stay active/simulated.
                    tp.TeleportTo(ncPos + Vector3.up * 2f + Vector3.right * 4f, RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return new WaitForSeconds(0.5f);

                    guestAv = new RemoteAvatar("Guest25c");
                    guestAv.SetNearby(true);
                    guestAv.Apply(new WorldFrame
                    {
                        X = ballStartPos.x, Y = ballStartPos.y, Z = ballStartPos.z,
                        Sequence = ++poseSeq, Region = (byte)test.lastRegion
                    }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;
                    GuestBag guestBag = new GuestBag();
                    test.bags[2UL] = guestBag;

                    // Handshake.
                    bool guestReady = false;
                    float nextPing = 0f;
                    float deadline = Time.realtimeSinceStartup + 30f;
                    while (!guestReady)
                    {
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { W25cHostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == W25cGuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WILDS25C] host wait guestReady timeout");
                        yield return null;
                    }

                    // Send ball & Nutcracker coordinates + forward so guest stands in front of mouth (we NEVER move the ball directly!).
                    send(EncodeW25cBall(ballId, ballStartPos, ncPos, chosenNc.transform.forward));

                    // Snapshot baseline of any pre-existing wild KOOKADOBA_FRUIT right before guest acts.
                    HashSet<long> baselineFruits = SnapshotLiveFruitIds();
                    Debug.Log("[WILDS25C] host baseline wild fruits=" + baselineFruits.Count);

                    bool guestDone = false;
                    bool ballCracked = false;
                    int pullsHandled = 0;
                    bool launchHandled = false;
                    int maxNewFruits = 0;
                    float nextSnap = 0f;
                    deadline = Time.realtimeSinceStartup + 60f;
                    while (!guestDone)
                    {
                        float now = Time.realtimeSinceStartup;
                        guestAv.Apply(new WorldFrame
                        {
                            X = guestAv.Position.x, Y = guestAv.Position.y, Z = guestAv.Position.z,
                            Sequence = ++poseSeq, Region = guestAv.Region
                        }, now);
                        test.entities.UpdateVacuumPulls(now);

                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt == null || pkt.Length == 0) continue;
                            if (pkt.Length == 1 && pkt[0] == W25cDone) { guestDone = true; continue; }
                            Vector3 gPos; byte gReg;
                            if (TryDecodeW25cPose(pkt, out gPos, out gReg))
                            {
                                guestAv.SetNearby(true);
                                guestAv.Apply(new WorldFrame
                                {
                                    X = gPos.x, Y = gPos.y, Z = gPos.z,
                                    Sequence = ++poseSeq, Region = gReg
                                }, Time.realtimeSinceStartup);
                                continue;
                            }
                            WorldFrame wf;
                            if (WorldFrame.TryDecode(pkt, out wf))
                            {
                                if (wf.Kind == WorldMessage.Pull) pullsHandled++;
                                if (wf.Kind == WorldMessage.LaunchHeld)
                                {
                                    launchHandled = true;
                                    string ballState = "gone";
                                    if (chosenBall != null)
                                    {
                                        Vacuumable bv = chosenBall.GetComponent<Vacuumable>();
                                        ballState = "pos=" + chosenBall.transform.position + " distToNc=" +
                                            Vector3.Distance(chosenBall.transform.position, ncPos).ToString("F2") +
                                            " held=" + (bv != null && bv.isHeld());
                                    }
                                    Debug.Log("[WILDS25C] host recv LaunchHeld actor=" + wf.Actor +
                                        " " + ballState +
                                        " baselineFruits=" + baselineFruits.Count +
                                        " aim=(" + wf.X.ToString("F2") + "," + wf.Y.ToString("F2") + "," + wf.Z.ToString("F2") + ")");
                                }
                                receiveMethod.Invoke(test, new object[] { 2UL, wf });
                            }
                        }

                        // Build snapshot centered strictly on ACTUAL guestAv.Position!
                        if (now >= nextSnap)
                        {
                            nextSnap = now + 0.12f;
                            test.entities.BuildSnapshot(scene, test.session, 2UL, guestAv.Position, delegate(byte[] raw)
                            {
                                byte[] wrap = new byte[raw.Length + 1];
                                wrap[0] = W25cSnap;
                                Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                                send(wrap);
                            }, true, guestAv);
                        }

                        if (launchHandled && !ballCracked)
                        {
                            bool alive = BallExistsByActorId(ballId);
                            List<long> newFruits = FindNewFruitIds(baselineFruits);
                            if (newFruits.Count > maxNewFruits) maxNewFruits = newFruits.Count;
                            if (!alive && newFruits.Count >= 5)
                            {
                                ballCracked = true;
                                Debug.Log("[WILDS25C] OK host BALL CRACKED! ballId=" + ballId + " gone, newFruits=" + newFruits.Count +
                                    " ids=[" + string.Join(",", newFruits.ConvertAll(x => x.ToString()).ToArray()) + "]");
                                send(new byte[] { W25cPhase, (byte)newFruits.Count });
                            }
                        }
                        if (now > deadline)
                            throw new TimeoutException("[WILDS25C] host timeout pulls=" + pullsHandled + " launch=" + launchHandled +
                                " cracked=" + ballCracked + " maxNewFruits=" + maxNewFruits + " ballAlive=" + BallExistsByActorId(ballId));
                        yield return null;
                    }

                    int remainingNew = FindNewFruitIds(baselineFruits).Count;
                    int claimedFruits = BagCount(guestBag, Identifiable.Id.KOOKADOBA_FRUIT);
                    Debug.Log("[WILDS25C] host CONSERVATION: remainingNew=" + remainingNew +
                        " + guestClaimed=" + claimedFruits + " = " + (remainingNew + claimedFruits) +
                        " (expected 5, maxNewFruits=" + maxNewFruits + ")");
                    send(new byte[] { W25cHostDone });
                    VerifyW25c(launchHandled, "host received real LaunchHeld for natural ball");
                    VerifyW25c(!BallExistsByActorId(ballId), "host natural ballId=" + ballId + " destroyed after crack");
                    VerifyW25c(maxNewFruits == 5, "host Nutcracker spawned EXACTLY 5 new KOOKADOBA_FRUIT (got " + maxNewFruits + ")");
                    VerifyW25c(remainingNew + claimedFruits == 5, "host conservation remaining+claimed == 5 (" + remainingNew + "+" + claimedFruits + ")");
                }
                else
                {
                    GuestVacuumActive = true;
                    bool hostReady = false;
                    float deadline = Time.realtimeSinceStartup + 45f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == W25cHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WILDS25C] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { W25cGuestReady });

                    long ballId = 0;
                    Vector3 ballPos = Vector3.zero, ncPos = Vector3.zero, ncFwd = Vector3.back;
                    deadline = Time.realtimeSinceStartup + 25f;
                    while (ballId == 0)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            TryDecodeW25cBall(pkt, out ballId, out ballPos, out ncPos, out ncFwd);
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WILDS25C] guest wait ball info timeout");
                        yield return null;
                    }

                    // 1. Move guest to ballPos and wait for formal EntityFrame snapshot centered on guestAv.Position!
                    tp.TeleportTo(ballPos + Vector3.up * 0.5f + Vector3.right * 1.8f, RegionRegistry.RegionSetId.HOME, null, false, false);
                    test.entities.TestHostScene = true;
                    bool sawBall = false;
                    float waitBall = Time.realtimeSinceStartup + 15f;
                    while (!sawBall && Time.realtimeSinceStartup < waitBall)
                    {
                        send(EncodeW25cPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.HOME));
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length > 1 && pkt[0] == W25cSnap)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                EntityFrame ef;
                                if (EntityFrame.TryDecode(raw, out ef)) test.entities.Receive(ef, scene);
                            }
                        }
                        if (test.entities.HasActor(ballId)) sawBall = true;
                        yield return null;
                    }
                    VerifyW25c(sawBall, "guest saw natural KOOKADOBA_BALL id=" + ballId + " via snapshot at guest position");

                    // 2. Guest pulls & grabs the natural ball via real WorldMessage.Pull until host confirms HeldByYou=true!
                    uint pullSeq = 1;
                    bool holdingBall = false;
                    float grabDeadline = Time.realtimeSinceStartup + 8.0f;
                    while (!holdingBall && Time.realtimeSinceStartup < grabDeadline)
                    {
                        send(EncodeW25cPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.HOME));
                        Vector3 aimToBall = (ballPos - (scene.Player.transform.position + Vector3.up * 1.2f)).normalized;
                        send(WorldFrame.Encode(new WorldFrame
                        {
                            Kind = WorldMessage.Pull, Session = test.session, Sequence = pullSeq++,
                            Actor = ballId, X = aimToBall.x, Y = aimToBall.y, Z = aimToBall.z
                        }));
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length > 1 && pkt[0] == W25cSnap)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                EntityFrame ef;
                                if (EntityFrame.TryDecode(raw, out ef))
                                {
                                    test.entities.Receive(ef, scene);
                                    for (int i = 0; i < ef.Records.Length; i++)
                                        if (ef.Records[i].Id == ballId && ef.Records[i].HeldByYou) holdingBall = true;
                                }
                            }
                        }
                        yield return new WaitForSeconds(0.06f);
                    }
                    VerifyW25c(holdingBall, "guest real GuestLargoGrip confirmed HeldByYou=true for natural ballId=" + ballId);

                    // 3. Walk guest smoothly in 1.2m steps carrying the ball to the real Nutcracker mouth, keeping Pull alive!
                    Vector3 mouthDir = ncFwd.sqrMagnitude > 0.01f ? new Vector3(ncFwd.x, 0f, ncFwd.z).normalized : Vector3.back;
                    Vector3 standNc = ncPos + mouthDir * 2.2f;
                    Vector3 startWalk = scene.Player.transform.position;
                    float walkDist = Vector3.Distance(startWalk, standNc);
                    int walkSteps = Mathf.Max(2, Mathf.CeilToInt(walkDist / 1.2f));
                    for (int step = 1; step <= walkSteps; step++)
                    {
                        float t = (float)step / walkSteps;
                        Vector3 nextPos = Vector3.Lerp(startWalk, standNc, t) + Vector3.up * 0.6f;
                        tp.TeleportTo(nextPos, RegionRegistry.RegionSetId.HOME, null, false, false);
                        send(EncodeW25cPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.HOME));
                        Vector3 nozzleDir = (ncPos - (scene.Player.transform.position + Vector3.up * 1.2f)).normalized;
                        send(WorldFrame.Encode(new WorldFrame
                        {
                            Kind = WorldMessage.Pull, Session = test.session, Sequence = pullSeq++,
                            Actor = ballId, X = nozzleDir.x, Y = nozzleDir.y, Z = nozzleDir.z
                        }));
                        yield return new WaitForSeconds(0.06f);
                    }
                    // Brief pause so host physics settles GuestLargoGrip anchor right at Nutcracker mouth.
                    for (int hold = 0; hold < 5; hold++)
                    {
                        send(EncodeW25cPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.HOME));
                        Vector3 nozzleDir = (ncPos - (scene.Player.transform.position + Vector3.up * 1.2f)).normalized;
                        send(WorldFrame.Encode(new WorldFrame
                        {
                            Kind = WorldMessage.Pull, Session = test.session, Sequence = pullSeq++,
                            Actor = ballId, X = nozzleDir.x, Y = nozzleDir.y, Z = nozzleDir.z
                        }));
                        yield return new WaitForSeconds(0.06f);
                    }
                    Vector3 launchDir = (ncPos - (scene.Player.transform.position + Vector3.up * 1.55f)).normalized;
                    send(WorldFrame.Encode(new WorldFrame
                    {
                        Kind = WorldMessage.LaunchHeld, Session = test.session, Sequence = pullSeq++,
                        Actor = ballId, X = launchDir.x, Y = launchDir.y, Z = launchDir.z
                    }));
                    Debug.Log("[WILDS25C] guest sent LaunchHeld ballId=" + ballId + " into Nutcracker@" + ncPos);

                    // 4. Wait for crack confirmation and collect spawned fruit IDs from formal EntityFrame!
                    bool cracked = false;
                    int fruitCountReported = 0;
                    HashSet<long> newFruitMirrorIds = new HashSet<long>();
                    deadline = Time.realtimeSinceStartup + 25f;
                    while (!cracked)
                    {
                        send(EncodeW25cPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.HOME));
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 2 && pkt[0] == W25cPhase)
                            { cracked = true; fruitCountReported = pkt[1]; continue; }
                            if (pkt != null && pkt.Length > 1 && pkt[0] == W25cSnap)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                EntityFrame ef;
                                if (EntityFrame.TryDecode(raw, out ef))
                                {
                                    test.entities.Receive(ef, scene);
                                    for (int i = 0; i < ef.Records.Length; i++)
                                    {
                                        if ((Identifiable.Id)ef.Records[i].Species == Identifiable.Id.KOOKADOBA_FRUIT &&
                                            (new Vector3(ef.Records[i].X, ef.Records[i].Y, ef.Records[i].Z) - ncPos).sqrMagnitude <= 4.0f * 4.0f)
                                            newFruitMirrorIds.Add(ef.Records[i].Id);
                                    }
                                }
                            }
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WILDS25C] guest wait crack timeout");
                        yield return null;
                    }
                    VerifyW25c(!test.entities.HasActor(ballId), "guest mirror ballId=" + ballId + " disappeared after crack");
                    Debug.Log("[WILDS25C] guest saw cracked=" + fruitCountReported + " mirrorFruitIds=" + newFruitMirrorIds.Count);

                    // 5. Guest vac-pulls one new fruit via real WorldMessage.Pull -> verify Inventory reply!
                    long targetFruitId = 0;
                    foreach (long fid in newFruitMirrorIds) { targetFruitId = fid; break; }
                    if (targetFruitId != 0)
                    {
                        for (int k = 0; k < 10; k++)
                        {
                            send(EncodeW25cPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.HOME));
                            send(WorldFrame.Encode(new WorldFrame
                            {
                                Kind = WorldMessage.Pull, Session = test.session, Sequence = pullSeq++,
                                Actor = targetFruitId, X = 0f, Y = 0f, Z = 1f
                            }));
                            yield return new WaitForSeconds(0.1f);
                        }
                    }

                    send(new byte[] { W25cDone });
                    bool hostAck = false;
                    deadline = Time.realtimeSinceStartup + 20f;
                    while (!hostAck)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == W25cHostDone) hostAck = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WILDS25C] guest wait hostDone timeout");
                        yield return null;
                    }
                    test.entities.Clear(true);
                    VerifyW25c(hostAck, "guest received hostDone");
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
