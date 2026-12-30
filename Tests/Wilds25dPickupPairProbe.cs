// Batch 25d STRICT TWO-PROCESS C08 pickup verification:
// Reuses natural KOOKADOBA_BALL -> carry (HeldByYou=true) -> LaunchHeld -> real Nutcracker (5 new fruits) ->
// guest picks ONLY a NEW cracked fruit ID (excluding pre-launch wild fruit mirrors), moves close (~1.6m),
// continuously pumps bidirectional UDP (Pull -> host Receive -> GuestBag.Claim -> WorldMessage.Inventory -> guest Receive/Apply),
// asserts guestLocalDelta == hostBagClaimed >= 1, claimed IDs vanish on BOTH peers, and remaining + claimed == 5 (5+0 FAILS!).
// Compiled only with -PairTest. Preserves 25, 25b, and 25c probes untouched.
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
        private IEnumerator ProbeWilds25dPickupPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[WILDS25D] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestWilds25dPickupPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[WILDS25D] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte W25dHostReady = 161;
        private const byte W25dGuestReady = 162;
        private const byte W25dPose = 163;
        private const byte W25dSnap = 164;
        private const byte W25dBallInfo = 165;
        private const byte W25dPhase = 166;
        private const byte W25dDone = 167;
        private const byte W25dHostDone = 168;

        private static void VerifyW25d(bool result, string label)
        {
            if (!result) throw new Exception("[WILDS25D] " + label);
            Debug.Log("[WILDS25D] OK " + label);
        }

        private static byte[] EncodeW25dPose(Vector3 pos, int region)
        {
            using (MemoryStream ms = new MemoryStream(20))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(W25dPose);
                w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                w.Write((byte)region);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeW25dPose(byte[] pkt, out Vector3 pos, out byte region)
        {
            pos = Vector3.zero; region = 0;
            if (pkt == null || pkt.Length != 14 || pkt[0] != W25dPose) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                region = r.ReadByte();
            }
            return true;
        }

        private static byte[] EncodeW25dBall(long ballId, Vector3 ballPos, Vector3 ncPos, Vector3 ncForward)
        {
            using (MemoryStream ms = new MemoryStream(48))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(W25dBallInfo);
                w.Write(ballId);
                w.Write(ballPos.x); w.Write(ballPos.y); w.Write(ballPos.z);
                w.Write(ncPos.x); w.Write(ncPos.y); w.Write(ncPos.z);
                w.Write(ncForward.x); w.Write(ncForward.y); w.Write(ncForward.z);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeW25dBall(byte[] pkt, out long ballId, out Vector3 ballPos, out Vector3 ncPos, out Vector3 ncForward)
        {
            ballId = 0; ballPos = Vector3.zero; ncPos = Vector3.zero; ncForward = Vector3.back;
            if (pkt == null || pkt.Length != 45 || pkt[0] != W25dBallInfo) return false;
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

        internal static IEnumerator TestWilds25dPickupPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyW25d(scene != null && scene.Player != null && scene.PlayerState != null && scene.TimeDirector != null && scene.RegionRegistry != null,
                role + " scene ready");

            Vector3 firstAuxPos = Vector3.zero;
            bool hasAux = false;
            foreach (DirectedAuxItemSpawner sp in Resources.FindObjectsOfTypeAll<DirectedAuxItemSpawner>())
            {
                if (sp == null || !sp.gameObject.scene.IsValid()) continue;
                ZoneDirector pzd = sp.GetComponentInParent<ZoneDirector>();
                if (pzd != null && pzd.zone == ZoneDirector.Zone.WILDS)
                { firstAuxPos = sp.transform.position; hasAux = true; break; }
            }
            VerifyW25d(hasAux, role + " found real WILDS DirectedAuxItemSpawner");

            List<Nutcracker> nutcrackers = new List<Nutcracker>();
            foreach (Nutcracker nc in Resources.FindObjectsOfTypeAll<Nutcracker>())
                if (nc != null && nc.gameObject.scene.IsValid() && nc.convertFromId == Identifiable.Id.KOOKADOBA_BALL)
                    nutcrackers.Add(nc);
            VerifyW25d(nutcrackers.Count > 0, role + " found real Nutcracker(s) (" + nutcrackers.Count + ")");

            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            tp.TeleportTo(firstAuxPos + Vector3.up * 2f + Vector3.forward * 2f, RegionRegistry.RegionSetId.HOME, null, false, false);
            yield return new WaitForSeconds(0.8f);

            RanchSession test = EcoSession(scene, isHost, send);
            test.session = 2504;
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
                    double nextDawn = scene.TimeDirector.GetNextDawn();
                    LockOnDeath.Instance.LockUntil(nextDawn, 0f);
                    float sleepWait = Time.realtimeSinceStartup + 25f;
                    while (LockOnDeath.Instance.Locked() && Time.realtimeSinceStartup < sleepWait)
                        yield return null;
                    yield return new WaitForSeconds(0.8f);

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
                    VerifyW25d(chosenBall != null && chosenNc != null, "host found natural KOOKADOBA_BALL near Nutcracker");

                    long ballId = chosenBall.GetActorId();
                    Vector3 ballStartPos = chosenBall.transform.position;
                    Vector3 ncPos = chosenNc.transform.position;
                    tp.TeleportTo(ncPos + Vector3.up * 2f + Vector3.right * 4f, RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return new WaitForSeconds(0.5f);

                    guestAv = new RemoteAvatar("Guest25d");
                    guestAv.SetNearby(true);
                    guestAv.Apply(new WorldFrame
                    {
                        X = ballStartPos.x, Y = ballStartPos.y, Z = ballStartPos.z,
                        Sequence = ++poseSeq, Region = (byte)test.lastRegion
                    }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;
                    GuestBag guestBag = new GuestBag();
                    test.bags[2UL] = guestBag;

                    bool guestReady = false;
                    float nextPing = 0f;
                    float deadline = Time.realtimeSinceStartup + 30f;
                    while (!guestReady)
                    {
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { W25dHostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == W25dGuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WILDS25D] host wait guestReady timeout");
                        yield return null;
                    }

                    send(EncodeW25dBall(ballId, ballStartPos, ncPos, chosenNc.transform.forward));
                    HashSet<long> baselineFruits = SnapshotLiveFruitIds();
                    List<long> crackedIds = new List<long>();
                    bool guestDone = false;
                    bool launchHandled = false;
                    bool ballCracked = false;
                    int maxNewFruits = 0;
                    float nextSnap = 0f;
                    deadline = Time.realtimeSinceStartup + 70f;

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
                            if (pkt.Length == 1 && pkt[0] == W25dDone) { guestDone = true; continue; }
                            Vector3 gPos; byte gReg;
                            if (TryDecodeW25dPose(pkt, out gPos, out gReg))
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
                                if (wf.Kind == WorldMessage.LaunchHeld)
                                {
                                    launchHandled = true;
                                    string bState = "gone";
                                    if (chosenBall != null)
                                    {
                                        Vacuumable bv = chosenBall.GetComponent<Vacuumable>();
                                        bState = "pos=" + chosenBall.transform.position + " distToNc=" +
                                            Vector3.Distance(chosenBall.transform.position, ncPos).ToString("F2") +
                                            " held=" + (bv != null && bv.isHeld());
                                    }
                                    Debug.Log("[WILDS25D] host recv LaunchHeld actor=" + wf.Actor + " " + bState +
                                        " baselineFruits=" + baselineFruits.Count);
                                }
                                receiveMethod.Invoke(test, new object[] { 2UL, wf });
                            }
                        }

                        if (now >= nextSnap)
                        {
                            nextSnap = now + 0.10f;
                            test.entities.BuildSnapshot(scene, test.session, 2UL, guestAv.Position, delegate(byte[] raw)
                            {
                                byte[] wrap = new byte[raw.Length + 1];
                                wrap[0] = W25dSnap;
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
                                crackedIds = newFruits;
                                Debug.Log("[WILDS25D] OK host cracked ballId=" + ballId + " newCount=" + newFruits.Count + " newIds=[" +
                                    string.Join(",", crackedIds.ConvertAll(x => x.ToString()).ToArray()) + "]");
                                send(new byte[] { W25dPhase, (byte)crackedIds.Count });
                            }
                        }
                        if (now > deadline)
                            throw new TimeoutException("[WILDS25D] host timeout cracked=" + ballCracked + " maxNewFruits=" + maxNewFruits);
                        yield return null;
                    }

                    List<long> remainingIds = FindNewFruitIds(baselineFruits);
                    int hostClaimed = BagCount(guestBag, Identifiable.Id.KOOKADOBA_FRUIT);
                    Debug.Log("[WILDS25D] host FINAL: cracked=5 remaining=" + remainingIds.Count +
                        " hostBagClaimed=" + hostClaimed + " sum=" + (remainingIds.Count + hostClaimed) +
                        " remainingIds=[" + string.Join(",", remainingIds.ConvertAll(x => x.ToString()).ToArray()) + "]");
                    send(new byte[] { W25dHostDone, (byte)hostClaimed });
                    VerifyW25d(ballCracked && maxNewFruits == 5, "host Nutcracker spawned exactly 5 new fruits");
                    VerifyW25d(hostClaimed >= 1, "host GuestBag claimed >= 1 NEW cracked fruit (5+0 rejected, got " + hostClaimed + ")");
                    VerifyW25d(remainingIds.Count + hostClaimed == 5, "host conservation remaining+claimed == 5 (" + remainingIds.Count + "+" + hostClaimed + ")");
                }
                else
                {
                    GuestVacuumActive = true;
                    Ammo defaultAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
                    defaultAmmo.Clear();
                    int startFruitInBag = defaultAmmo.GetCount(Identifiable.Id.KOOKADOBA_FRUIT);

                    bool hostReady = false;
                    float deadline = Time.realtimeSinceStartup + 45f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == W25dHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WILDS25D] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { W25dGuestReady });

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
                            TryDecodeW25dBall(pkt, out ballId, out ballPos, out ncPos, out ncFwd);
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WILDS25D] guest wait ball info timeout");
                        yield return null;
                    }

                    // 1. Move guest to ball and wait for formal snapshot at guest position.
                    tp.TeleportTo(ballPos + Vector3.up * 0.5f + Vector3.right * 1.8f, RegionRegistry.RegionSetId.HOME, null, false, false);
                    test.entities.TestHostScene = true;
                    bool sawBall = false;
                    float waitBall = Time.realtimeSinceStartup + 15f;
                    while (!sawBall && Time.realtimeSinceStartup < waitBall)
                    {
                        send(EncodeW25dPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.HOME));
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length > 1 && pkt[0] == W25dSnap)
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
                    VerifyW25d(sawBall, "guest saw natural ballId=" + ballId);

                    // 2. Grab ball via real Pull until HeldByYou=true.
                    uint pullSeq = 1;
                    bool holdingBall = false;
                    float grabDeadline = Time.realtimeSinceStartup + 8.0f;
                    while (!holdingBall && Time.realtimeSinceStartup < grabDeadline)
                    {
                        send(EncodeW25dPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.HOME));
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
                            if (pkt != null && pkt.Length > 1 && pkt[0] == W25dSnap)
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
                    VerifyW25d(holdingBall, "guest HeldByYou=true for ballId=" + ballId);

                    // 3. Smoothly walk to Nutcracker mouth and record PRE-LAUNCH wild fruit mirror IDs!
                    Vector3 mouthDir = ncFwd.sqrMagnitude > 0.01f ? new Vector3(ncFwd.x, 0f, ncFwd.z).normalized : Vector3.back;
                    Vector3 standNc = ncPos + mouthDir * 2.2f;
                    Vector3 startWalk = scene.Player.transform.position;
                    int walkSteps = Mathf.Max(2, Mathf.CeilToInt(Vector3.Distance(startWalk, standNc) / 1.2f));
                    for (int step = 1; step <= walkSteps; step++)
                    {
                        float t = (float)step / walkSteps;
                        tp.TeleportTo(Vector3.Lerp(startWalk, standNc, t) + Vector3.up * 0.6f, RegionRegistry.RegionSetId.HOME, null, false, false);
                        send(EncodeW25dPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.HOME));
                        Vector3 nozzleDir = (ncPos - (scene.Player.transform.position + Vector3.up * 1.2f)).normalized;
                        send(WorldFrame.Encode(new WorldFrame
                        {
                            Kind = WorldMessage.Pull, Session = test.session, Sequence = pullSeq++,
                            Actor = ballId, X = nozzleDir.x, Y = nozzleDir.y, Z = nozzleDir.z
                        }));
                        yield return new WaitForSeconds(0.06f);
                    }

                    // Wait 12 ticks (0.7s) at Nutcracker mouth so GuestLargoGrip settles while draining pre-launch wild fruit snapshots.
                    HashSet<long> preLaunchMirrorFruits = new HashSet<long>();
                    float drainPre = Time.realtimeSinceStartup + 0.7f;
                    while (Time.realtimeSinceStartup < drainPre)
                    {
                        send(EncodeW25dPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.HOME));
                        Vector3 nozzleDir = (ncPos - (scene.Player.transform.position + Vector3.up * 1.2f)).normalized;
                        send(WorldFrame.Encode(new WorldFrame
                        {
                            Kind = WorldMessage.Pull, Session = test.session, Sequence = pullSeq++,
                            Actor = ballId, X = nozzleDir.x, Y = nozzleDir.y, Z = nozzleDir.z
                        }));
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length > 1 && pkt[0] == W25dSnap)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                EntityFrame ef;
                                if (EntityFrame.TryDecode(raw, out ef))
                                {
                                    test.entities.Receive(ef, scene);
                                    for (int i = 0; i < ef.Records.Length; i++)
                                        if ((Identifiable.Id)ef.Records[i].Species == Identifiable.Id.KOOKADOBA_FRUIT)
                                            preLaunchMirrorFruits.Add(ef.Records[i].Id);
                                }
                            }
                        }
                        yield return null;
                    }
                    Debug.Log("[WILDS25D] guest preLaunchMirrorFruits=" + preLaunchMirrorFruits.Count);

                    Vector3 launchDir = (ncPos - (scene.Player.transform.position + Vector3.up * 1.55f)).normalized;
                    send(WorldFrame.Encode(new WorldFrame
                    {
                        Kind = WorldMessage.LaunchHeld, Session = test.session, Sequence = pullSeq++,
                        Actor = ballId, X = launchDir.x, Y = launchDir.y, Z = launchDir.z
                    }));

                    // 4. Wait for crack and collect ONLY NEW cracked fruit IDs (not in preLaunchMirrorFruits)!
                    bool cracked = false;
                    Dictionary<long, Vector3> newFruitsMap = new Dictionary<long, Vector3>();
                    deadline = Time.realtimeSinceStartup + 25f;
                    while (!cracked || newFruitsMap.Count == 0)
                    {
                        send(EncodeW25dPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.HOME));
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 2 && pkt[0] == W25dPhase) { cracked = true; continue; }
                            if (pkt != null && pkt.Length > 1 && pkt[0] == W25dSnap)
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
                                            !preLaunchMirrorFruits.Contains(ef.Records[i].Id))
                                            newFruitsMap[ef.Records[i].Id] = new Vector3(ef.Records[i].X, ef.Records[i].Y, ef.Records[i].Z);
                                    }
                                }
                            }
                        }
                        if (Time.realtimeSinceStartup > deadline)
                            throw new TimeoutException("[WILDS25D] guest wait new cracked fruit timeout cracked=" + cracked + " newFruits=" + newFruitsMap.Count);
                        yield return null;
                    }
                    VerifyW25d(newFruitsMap.Count > 0, "guest detected NEW cracked fruit mirror IDs (" + newFruitsMap.Count + ")");

                    // 5. Pick ONE NEW cracked fruit, move close (~1.4m), continuously Pull AND process Inventory replies!
                    long targetId = 0;
                    Vector3 targetPos = Vector3.zero;
                    foreach (var kv in newFruitsMap) { targetId = kv.Key; targetPos = kv.Value; break; }
                    Debug.Log("[WILDS25D] guest targeting NEW fruitId=" + targetId + " pos=" + targetPos);

                    int invReplies = 0;
                    float pullEnd = Time.realtimeSinceStartup + 6.0f;
                    float nextPull = 0f;
                    while (defaultAmmo.GetCount(Identifiable.Id.KOOKADOBA_FRUIT) == startFruitInBag && Time.realtimeSinceStartup < pullEnd)
                    {
                        Vector3 standFruit = targetPos + Vector3.right * 1.3f;
                        tp.TeleportTo(standFruit, RegionRegistry.RegionSetId.HOME, null, false, false);
                        send(EncodeW25dPose(scene.Player.transform.position, (int)RegionRegistry.RegionSetId.HOME));
                        float now = Time.realtimeSinceStartup;
                        if (now >= nextPull)
                        {
                            nextPull = now + 0.06f;
                            Vector3 aim = (targetPos - (scene.Player.transform.position + Vector3.up * 1.0f)).normalized;
                            send(WorldFrame.Encode(new WorldFrame
                            {
                                Kind = WorldMessage.Pull, Session = test.session, Sequence = pullSeq++,
                                Actor = targetId, X = aim.x, Y = aim.y, Z = aim.z
                            }));
                        }
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length > 1 && pkt[0] == W25dSnap)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                EntityFrame ef;
                                if (EntityFrame.TryDecode(raw, out ef))
                                {
                                    test.entities.Receive(ef, scene);
                                    for (int i = 0; i < ef.Records.Length; i++)
                                        if (ef.Records[i].Id == targetId)
                                            targetPos = new Vector3(ef.Records[i].X, ef.Records[i].Y, ef.Records[i].Z);
                                }
                                continue;
                            }
                            WorldFrame wf;
                            if (WorldFrame.TryDecode(pkt, out wf))
                            {
                                if (wf.Kind == WorldMessage.Inventory)
                                {
                                    invReplies++;
                                    Debug.Log("[WILDS25D] guest recv Inventory id=" + (Identifiable.Id)wf.Species + " count=" + wf.Count + " actor=" + wf.Actor);
                                }
                                receiveMethod.Invoke(test, new object[] { 1UL, wf });
                            }
                        }
                        yield return null;
                    }

                    // Drain final snapshots to verify claimed fruit mirror disappeared on guest too.
                    float drainEnd = Time.realtimeSinceStartup + 0.8f;
                    while (Time.realtimeSinceStartup < drainEnd)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length > 1 && pkt[0] == W25dSnap)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                EntityFrame ef;
                                if (EntityFrame.TryDecode(raw, out ef)) test.entities.Receive(ef, scene);
                            }
                            WorldFrame wf;
                            if (WorldFrame.TryDecode(pkt, out wf)) receiveMethod.Invoke(test, new object[] { 1UL, wf });
                        }
                        yield return null;
                    }

                    int afterFruitInBag = defaultAmmo.GetCount(Identifiable.Id.KOOKADOBA_FRUIT);
                    int guestDelta = afterFruitInBag - startFruitInBag;
                    send(new byte[] { W25dDone });
                    int hostClaimedReported = -1;
                    deadline = Time.realtimeSinceStartup + 20f;
                    while (hostClaimedReported < 0)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 2 && pkt[0] == W25dHostDone) hostClaimedReported = pkt[1];
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WILDS25D] guest wait hostDone timeout");
                        yield return null;
                    }

                    Debug.Log("[WILDS25D] guest FINAL: targetId=" + targetId + " invReplies=" + invReplies +
                        " guestBagDelta=" + guestDelta + " hostBagClaimed=" + hostClaimedReported +
                        " mirrorGone=" + !test.entities.HasActor(targetId));
                    VerifyW25d(guestDelta >= 1, "guest local bag gained >= 1 NEW KOOKADOBA_FRUIT (5+0 rejected, got " + guestDelta + ")");
                    VerifyW25d(guestDelta == hostClaimedReported, "guest local bag delta == host GuestBag claimed (" + guestDelta + " == " + hostClaimedReported + ")");
                    VerifyW25d(!test.entities.HasActor(targetId), "claimed NEW fruitId=" + targetId + " mirror disappeared on guest");
                    test.entities.Clear(true);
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
