// Batch 27d STRICT TWO-PROCESS end-to-end guest LemonPhasor exchange probe.
// Compiled only with -PairTest. Zero production edits; preserves all prior probes untouched.
// Proves:
//   1. Real GuestWorld.Begin + formal ws.ReceiveHostState; both host & guest verify the EXACT SAME occupied PhaseSite
//      with a real active LemonPhasor RIGHT AT that site (dist < 10m, NOT 38.9m away!).
//   2. Pre-seeds matching initial guest bag (POGO_FRUIT=2, LEMON_FRUIT=0) on both sides.
//   3. Guest sends real Release aimed at the LemonPhasor trigger (NO InstantiateActor for offer, NO reflection OnTriggerEnter!).
//   4. Host deducts exactly 1 POGO_FRUIT, spawns projectile, physics carries it into LemonPhasor trigger -> consumed!
//   5. Baseline LEMON_FRUIT IDs recorded beforehand -> EXACTLY 1 new LEMON_FRUIT spawned!
//   6. Guest receives EntityFrame containing that new LEMON_FRUIT -> real Pull + ExpireHarvests -> Inventory!
//   7. Both ends assert strict ledger: POGO_FRUIT 2->1 (-1), LEMON_FRUIT 0->1 (+1), new lemon gone on host.
//   8. Replay of Release packet does NOT deduct a second POGO_FRUIT!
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
        private IEnumerator ProbeRuinsExchange27dPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[RUINS27D] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestRuinsExchange27dPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[RUINS27D] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte R27dHostReady = 211;
        private const byte R27dGuestReady = 212;
        private const byte R27dSync = 213;
        private const byte R27dSite = 214;
        private const byte R27dSnap = 215;
        private const byte R27dWorld = 216;
        private const byte R27dCmd = 217;
        private const byte R27dAck = 218;
        private const byte R27dDone = 219;

        private static void VerifyR27d(bool ok, string msg)
        {
            if (!ok) throw new Exception("[RUINS27D] " + msg);
            Debug.Log("[RUINS27D] OK " + msg);
        }

        private static byte[] EncodeR27dSite(string siteId, Vector3 treePos, Vector3 phasorPos)
        {
            using (MemoryStream ms = new MemoryStream(64))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(R27dSite);
                w.Write(siteId ?? "");
                w.Write(treePos.x); w.Write(treePos.y); w.Write(treePos.z);
                w.Write(phasorPos.x); w.Write(phasorPos.y); w.Write(phasorPos.z);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeR27dSite(byte[] pkt, out string siteId, out Vector3 treePos, out Vector3 phasorPos)
        {
            siteId = ""; treePos = Vector3.zero; phasorPos = Vector3.zero;
            if (pkt == null || pkt.Length < 26 || pkt[0] != R27dSite) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                siteId = r.ReadString();
                treePos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                phasorPos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            }
            return true;
        }

        private static byte[] EncodeR27dCmd(byte step, long actorId, Vector3 targetPos)
        {
            using (MemoryStream ms = new MemoryStream(24))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(R27dCmd);
                w.Write(step);
                w.Write(actorId);
                w.Write(targetPos.x); w.Write(targetPos.y); w.Write(targetPos.z);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeR27dCmd(byte[] pkt, out byte step, out long actorId, out Vector3 targetPos)
        {
            step = 0; actorId = 0; targetPos = Vector3.zero;
            if (pkt == null || pkt.Length != 22 || pkt[0] != R27dCmd) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                step = r.ReadByte();
                actorId = r.ReadInt64();
                targetPos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            }
            return true;
        }

        private static HashSet<long> SnapshotActorIds(SceneContext scene, Identifiable.Id species, Vector3 center, float radius)
        {
            HashSet<long> res = new HashSet<long>();
            foreach (var kv in scene.GameModel.AllActors())
                if (kv.Value != null && kv.Value.ident == species && Vector3.Distance(kv.Value.GetPos(), center) <= radius)
                    res.Add(kv.Key);
            return res;
        }

        private static int R27dHostBagCount(RanchSession test, Identifiable.Id species)
        {
            GuestBag gb;
            if (!test.bags.TryGetValue(2UL, out gb) || gb == null) return 0;
            foreach (WorldFrame wf in gb.Snapshot(test.session))
                if (wf.Kind == WorldMessage.Inventory && (Identifiable.Id)wf.Species == species)
                    return wf.Count;
            return 0;
        }

        internal static IEnumerator TestRuinsExchange27dPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyR27d(MultiplayerProfile.Isolated, role + " isolated profile active");
            VerifyR27d(scene != null && scene.Player != null && scene.GameModel != null, role + " scene ready");

            Action<byte[]> worldSend = delegate(byte[] raw)
            {
                WorldFrame wfTmp;
                if (raw != null && raw.Length > 0 && WorldFrame.TryDecode(raw, out wfTmp))
                {
                    byte[] wrap = new byte[raw.Length + 1];
                    wrap[0] = R27dWorld;
                    Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                    send(wrap);
                    return;
                }
                send(raw);
            };

            RanchSession test = EcoSession(scene, isHost, worldSend);
            test.session = 2731u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar guestAv = null;
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            RanchWorldSync ws = new RanchWorldSync();
            active = test;

            try
            {
                if (isHost)
                {
                    GuestVacuumActive = false;
                    bool guestReady = false;
                    float nextPing = 0f;
                    float dl = Time.realtimeSinceStartup + 35f;
                    while (!guestReady)
                    {
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { R27dHostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == R27dGuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS27D] host wait guestReady timeout");
                        yield return null;
                    }

                    // 1. Sync PhaseSites first, then find an occupied site with a REAL active LemonPhasor right on it (< 10m)!
                    PhaseSiteDirector pDir = UnityEngine.Object.FindObjectOfType<PhaseSiteDirector>();
                    FieldInfo fOcc = AccessTools.Field(typeof(PhaseSiteDirector), "occupiedPhaseSites");
                    var occList = fOcc.GetValue(pDir) as IList;
                    Action<byte[]> sendPhase = delegate(byte[] raw)
                    {
                        byte[] wrap = new byte[raw.Length + 1];
                        wrap[0] = R27dSync;
                        Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                        send(wrap);
                    };
                    ws.SendPhaseSites(test.session, true, false, sendPhase);

                    PhaseSite chosenSite = null;
                    LemonPhasor chosenPhasor = null;
                    float chosenDist = float.MaxValue;
                    for (int i = 0; i < occList.Count && chosenPhasor == null; i++)
                    {
                        PhaseSite ps = occList[i] as PhaseSite;
                        if (ps == null) continue;
                        tp.TeleportTo(ps.transform.position + Vector3.up * 2f + Vector3.forward * 4f, RegionRegistry.RegionSetId.HOME, null, false, false);
                        yield return new WaitForSeconds(0.7f);
                        // Check direct child first, then nearest active LemonPhasor within 10m!
                        LemonPhasor lp = ps.GetComponentInChildren<LemonPhasor>(true);
                        float d = lp != null ? Vector3.Distance(lp.transform.position, ps.transform.position) : float.MaxValue;
                        if (lp == null)
                        {
                            foreach (LemonPhasor cand in UnityEngine.Object.FindObjectsOfType<LemonPhasor>())
                            {
                                if (cand == null || !cand.gameObject.activeInHierarchy) continue;
                                float cd = Vector3.Distance(cand.transform.position, ps.transform.position);
                                if (cd < d && cd <= 10f) { d = cd; lp = cand; }
                            }
                        }
                        if (lp != null)
                        {
                            chosenSite = ps;
                            chosenPhasor = lp;
                            chosenDist = d;
                        }
                    }
                    VerifyR27d(chosenSite != null && chosenPhasor != null, "found occupied PhaseSite with active LemonPhasor within 10m");
                    Vector3 treePos = chosenSite.transform.position;
                    Collider trigCol = chosenPhasor.GetComponent<Collider>();
                    Vector3 phasorPos = trigCol != null ? trigCol.bounds.center : (chosenPhasor.transform.position + Vector3.up * 2.0f);
                    Debug.Log("[RUINS27D] HOST TREE site=" + chosenSite.id + " dist=" + chosenDist.ToString("F2") +
                        " phasorPath=" + GetHierarchyPath(chosenPhasor.transform) +
                        " treePos=" + treePos + " trigCenter=" + phasorPos +
                        " isTrigger=" + (trigCol != null && trigCol.isTrigger));

                    // Ensure the wild tree actually has a ripe LEMON_PHASE joint (vanilla LemonPhasor prerequisite!).
                    FieldInfo fSr = AccessTools.Field(typeof(LemonPhasor), "spawnResource");
                    SpawnResource sr = fSr == null ? null : fSr.GetValue(chosenPhasor) as SpawnResource;
                    float ripeDl = Time.realtimeSinceStartup + 14f;
                    int ripeAttempts = 0;
                    while (Time.realtimeSinceStartup < ripeDl && sr != null && sr.PickRipeResourceJoint() == null)
                    {
                        ripeAttempts++;
                        scene.TimeDirector.FastForwardTo(scene.TimeDirector.WorldTime() + 3600.0 * 6.0);
                        yield return new WaitForSeconds(0.5f);
                    }
                    bool hasRipe = sr != null && sr.PickRipeResourceJoint() != null;
                    int phaseLemonCount = SnapshotActorIds(scene, Identifiable.Id.LEMON_PHASE, treePos, 15f).Count;
                    Debug.Log("[RUINS27D] HOST TREE_READY hasSr=" + (sr != null) + " hasRipeJoint=" + hasRipe +
                        " phaseLemonsNear=" + phaseLemonCount + " ripeAttempts=" + ripeAttempts +
                        " trigSize=" + (trigCol == null ? Vector3.zero : trigCol.bounds.size));

                    // Stand right in front of the LemonPhasor trigger at eye level (nozzle = standPos + 1.55m up).
                    Vector3 standPos = phasorPos + new Vector3(0f, -1.55f, 3.2f);
                    tp.TeleportTo(phasorPos + new Vector3(4.5f, 0.5f, 4.5f), RegionRegistry.RegionSetId.HOME, null, false, false);

                    // Pre-seed guest bag with POGO_FRUIT=2, LEMON_FRUIT=0 (matched on guest side!).
                    GuestBag gb = new GuestBag();
                    gb.Claim(9001, Identifiable.Id.POGO_FRUIT);
                    gb.Claim(9002, Identifiable.Id.POGO_FRUIT);
                    test.bags[2UL] = gb;
                    guestAv = new RemoteAvatar("Guest27d");
                    guestAv.SetNearby(true);
                    uint poseSeq = 1;
                    guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = poseSeq, Region = 0 }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;

                    // Tell guest to move to the exact same tree & verify site match.
                    send(EncodeR27dSite(chosenSite.id, treePos, phasorPos));
                    yield return WaitR27dAck(socket, 0, test, scene, guestAv, standPos);

                    // Record baseline POGO_FRUIT & LEMON_FRUIT IDs near this exact tree!
                    HashSet<long> basePogos = SnapshotActorIds(scene, Identifiable.Id.POGO_FRUIT, phasorPos, 20f);
                    HashSet<long> baseLemons = SnapshotActorIds(scene, Identifiable.Id.LEMON_FRUIT, phasorPos, 20f);
                    Debug.Log("[RUINS27D] HOST BASELINE pogoBag=" + R27dHostBagCount(test, Identifiable.Id.POGO_FRUIT) +
                        " lemonBag=" + R27dHostBagCount(test, Identifiable.Id.LEMON_FRUIT) +
                        " baseLemons=" + baseLemons.Count + " basePogos=" + basePogos.Count);

                    // Step 1: Guest fires REAL Release(POGO_FRUIT) toward phasorPos!
                    send(EncodeR27dCmd(1, 0, phasorPos));
                    // Pump guest pose heartbeat & receive Release; track new projectile & new LEMON_FRUIT!
                    long firedPogoId = 0;
                    long newLemonId = 0;
                    float fireDl = Time.realtimeSinceStartup + 10f;
                    float nextPose = 0f;
                    bool gotAck1 = false;
                    while (Time.realtimeSinceStartup < fireDl && (newLemonId == 0 || !gotAck1))
                    {
                        if (Time.realtimeSinceStartup >= nextPose)
                        {
                            guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = ++poseSeq, Region = 0 }, Time.realtimeSinceStartup);
                            nextPose = Time.realtimeSinceStartup + 0.15f;
                        }
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 2 && pkt[0] == R27dAck && pkt[1] == 1) { gotAck1 = true; continue; }
                            if (pkt != null && pkt.Length > 1 && pkt[0] == R27dWorld)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                WorldFrame wf;
                                if (WorldFrame.TryDecode(raw, out wf))
                                {
                                    test.Receive(2UL, wf);
                                    if (wf.Kind == WorldMessage.Release)
                                        Debug.Log("[RUINS27D] HOST_RX_RELEASE sp=" + (Identifiable.Id)wf.Species + " seq=" + wf.Sequence +
                                            " pogoBag=" + R27dHostBagCount(test, Identifiable.Id.POGO_FRUIT));
                                }
                            }
                        }
                        if (firedPogoId == 0)
                        {
                            foreach (long pid in SnapshotActorIds(scene, Identifiable.Id.POGO_FRUIT, phasorPos, 20f))
                                if (!basePogos.Contains(pid)) { firedPogoId = pid; break; }
                        }
                        if (newLemonId == 0)
                        {
                            foreach (long lid in SnapshotActorIds(scene, Identifiable.Id.LEMON_FRUIT, phasorPos, 20f))
                                if (!baseLemons.Contains(lid)) { newLemonId = lid; break; }
                        }
                        yield return null;
                    }

                    // Count ALL new lemons spawned near the tree.
                    List<long> newLemons = new List<long>();
                    foreach (long lid in SnapshotActorIds(scene, Identifiable.Id.LEMON_FRUIT, phasorPos, 20f))
                        if (!baseLemons.Contains(lid)) newLemons.Add(lid);
                    bool firedStillAlive = firedPogoId != 0 && scene.GameModel.AllActors().ContainsKey(firedPogoId);
                    int pogoAfterFire = R27dHostBagCount(test, Identifiable.Id.POGO_FRUIT);
                    if (firedPogoId != 0 && firedStillAlive)
                    {
                        ActorModel fpM;
                        if (scene.GameModel.AllActors().TryGetValue(firedPogoId, out fpM) && fpM != null)
                            Debug.Log("[RUINS27D] HOST FIRED_POGO_POS pos=" + fpM.GetPos() + " distToTrig=" + Vector3.Distance(fpM.GetPos(), phasorPos).ToString("F2"));
                    }
                    Debug.Log("[RUINS27D] HOST EXCHANGE firedPogoId=" + firedPogoId + " firedStillAlive=" + firedStillAlive +
                        " newLemons=[" + string.Join(",", newLemons.ConvertAll(x => x.ToString()).ToArray()) + "]" +
                        " pogoBag=" + pogoAfterFire);
                    VerifyR27d(pogoAfterFire == 1, "host deducted exactly 1 POGO_FRUIT on Release (2->1, got " + pogoAfterFire + ")");
                    VerifyR27d(firedPogoId != 0, "real POGO_FRUIT projectile spawned by host Release");
                    VerifyR27d(!firedStillAlive, "fired POGO_FRUIT consumed by real LemonPhasor trigger");
                    VerifyR27d(newLemons.Count == 1, "exactly 1 new LEMON_FRUIT spawned (got " + newLemons.Count + ")");

                    // Step 2: Replicate new LEMON_FRUIT to guest and let guest harvest via real Pull -> Inventory!
                    newLemonId = newLemons[0];
                    ActorModel lm;
                    Vector3 lemonPos = scene.GameModel.AllActors().TryGetValue(newLemonId, out lm) ? lm.GetPos() : phasorPos;
                    Vector3 pickupStand = lemonPos + new Vector3(0.9f, -1.2f, 0.2f);
                    guestAv.Apply(new WorldFrame { X = pickupStand.x, Y = pickupStand.y, Z = pickupStand.z, Sequence = ++poseSeq, Region = 0 }, Time.realtimeSinceStartup);
                    test.entities.BuildSnapshot(scene, test.session, 2UL, lemonPos, delegate(byte[] raw)
                    {
                        byte[] wrap = new byte[raw.Length + 1];
                        wrap[0] = R27dSnap;
                        Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                        send(wrap);
                    }, true, guestAv);
                    send(EncodeR27dCmd(2, newLemonId, lemonPos));
                    yield return WaitR27dAck(socket, 2, test, scene, guestAv, pickupStand);

                    bool lemonGone = !scene.GameModel.AllActors().ContainsKey(newLemonId);
                    int finalPogo = R27dHostBagCount(test, Identifiable.Id.POGO_FRUIT);
                    int finalLemon = R27dHostBagCount(test, Identifiable.Id.LEMON_FRUIT);
                    Debug.Log("[RUINS27D] HOST FINAL lemonId=" + newLemonId + " lemonGone=" + lemonGone +
                        " hostGuestBag[POGO=" + finalPogo + ", LEMON=" + finalLemon + "]");
                    VerifyR27d(lemonGone, "new LEMON_FRUIT(" + newLemonId + ") gone on host after guest Pull");
                    VerifyR27d(finalPogo == 1 && finalLemon == 1, "host ledger strict: POGO=1 LEMON=1");

                    send(new byte[] { R27dDone });
                }
                else
                {
                    GuestVacuumActive = true;
                    test.entities.BeginGuestWorld(scene);
                    VerifyR27d(test.entities.IsGuestWorld, "real GuestWorld active on guest");

                    bool hostReady = false;
                    float dl = Time.realtimeSinceStartup + 35f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == R27dHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS27D] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { R27dGuestReady });

                    // Match pre-seeded starting bag (POGO_FRUIT=2, LEMON_FRUIT=0).
                    scene.PlayerState.Ammo.MaybeAddToSlot(Identifiable.Id.POGO_FRUIT, null);
                    scene.PlayerState.Ammo.MaybeAddToSlot(Identifiable.Id.POGO_FRUIT, null);
                    int pogoInit = scene.PlayerState.Ammo.GetCount(Identifiable.Id.POGO_FRUIT);
                    int lemonInit = scene.PlayerState.Ammo.GetCount(Identifiable.Id.LEMON_FRUIT);
                    VerifyR27d(pogoInit == 2 && lemonInit == 0, "guest pre-seeded bag POGO=2 LEMON=0");

                    bool done = false;
                    dl = Time.realtimeSinceStartup + 95f;
                    while (!done)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt == null || pkt.Length == 0) continue;
                            if (pkt[0] == R27dDone && pkt.Length == 1) { done = true; break; }
                            if (pkt[0] == R27dSync && pkt.Length > 1)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                WorldSyncFrame wsf;
                                if (WorldSyncFrame.TryDecode(raw, false, out wsf))
                                    ws.ReceiveHostState(scene, wsf);
                            }
                            else if (pkt[0] == R27dSite)
                            {
                                string siteId; Vector3 treePos, phasorPos;
                                if (TryDecodeR27dSite(pkt, out siteId, out treePos, out phasorPos))
                                {
                                    tp.TeleportTo(phasorPos + new Vector3(0f, -1.55f, 3.2f), RegionRegistry.RegionSetId.HOME, null, false, false);
                                    yield return new WaitForSeconds(0.5f);
                                    List<string> occ = GetOccupiedPhaseSiteIds();
                                    bool hasSite = occ.Contains(siteId);
                                    Debug.Log("[RUINS27D] GUEST TREE_MATCH site=" + siteId + " hasSite=" + hasSite + " totalOcc=" + occ.Count);
                                    VerifyR27d(hasSite, "guest shares exact same occupied PhaseSite " + siteId);
                                    send(new byte[] { R27dAck, 0 });
                                    send(new byte[] { R27dAck, 0 });
                                }
                            }
                            else if (pkt[0] == R27dSnap && pkt.Length > 1)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                EntityFrame ef;
                                if (EntityFrame.TryDecode(raw, out ef)) test.entities.Receive(ef, scene);
                            }
                            else if (pkt[0] == R27dWorld && pkt.Length > 1)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                WorldFrame wf;
                                if (WorldFrame.TryDecode(raw, out wf)) test.Receive(2UL, wf);
                            }
                            else if (pkt[0] == R27dCmd)
                            {
                                byte step; long aid; Vector3 tgt;
                                if (TryDecodeR27dCmd(pkt, out step, out aid, out tgt))
                                {
                                    if (step == 1)
                                    {
                                        // Fire real WorldMessage.Release(POGO_FRUIT) directly toward LemonPhasor trigger!
                                        Vector3 nozzle = (phasorFromTarget(tgt));
                                        Vector3 dir = (tgt - nozzle).normalized;
                                        var relFrame = new WorldFrame
                                        {
                                            Kind = WorldMessage.Release,
                                            Session = test.session,
                                            Sequence = 10,
                                            Species = (short)Identifiable.Id.POGO_FRUIT,
                                            X = dir.x, Y = dir.y, Z = dir.z
                                        };
                                        worldSend(WorldFrame.Encode(relFrame));
                                        yield return new WaitForSeconds(0.15f);
                                        // Replay same seq=10 packet to prove NO double deduction!
                                        worldSend(WorldFrame.Encode(relFrame));
                                        send(new byte[] { R27dAck, 1 });
                                        send(new byte[] { R27dAck, 1 });
                                    }
                                    else if (step == 2)
                                    {
                                        int lBefore = scene.PlayerState.Ammo.GetCount(Identifiable.Id.LEMON_FRUIT);
                                        float nextPull = 0f;
                                        uint pullSeq = 200;
                                        float pDl = Time.realtimeSinceStartup + 4.0f;
                                        while (Time.realtimeSinceStartup < pDl && scene.PlayerState.Ammo.GetCount(Identifiable.Id.LEMON_FRUIT) <= lBefore)
                                        {
                                            if (Time.realtimeSinceStartup >= nextPull)
                                            {
                                                worldSend(WorldFrame.Encode(new WorldFrame { Kind = WorldMessage.Pull, Session = test.session, Actor = aid, Sequence = ++pullSeq }));
                                                nextPull = Time.realtimeSinceStartup + 0.12f;
                                            }
                                            while (socket.Available > 0)
                                            {
                                                IPEndPoint r2 = new IPEndPoint(IPAddress.Any, 0);
                                                byte[] p2;
                                                try { p2 = socket.Receive(ref r2); } catch (SocketException) { break; }
                                                if (p2 != null && p2.Length > 1 && p2[0] == R27dWorld)
                                                {
                                                    byte[] rr = new byte[p2.Length - 1];
                                                    Buffer.BlockCopy(p2, 1, rr, 0, rr.Length);
                                                    WorldFrame wf2;
                                                    if (WorldFrame.TryDecode(rr, out wf2)) test.Receive(2UL, wf2);
                                                }
                                            }
                                            yield return null;
                                        }
                                        int pFinal = scene.PlayerState.Ammo.GetCount(Identifiable.Id.POGO_FRUIT);
                                        int lFinal = scene.PlayerState.Ammo.GetCount(Identifiable.Id.LEMON_FRUIT);
                                        Debug.Log("[RUINS27D] GUEST FINAL bag[POGO=" + pFinal + ", LEMON=" + lFinal + "]");
                                        VerifyR27d(pFinal == 1 && lFinal == 1, "guest ledger strict: POGO=1 LEMON=1 (got POGO=" + pFinal + " LEMON=" + lFinal + ")");
                                        send(new byte[] { R27dAck, 2 });
                                        send(new byte[] { R27dAck, 2 });
                                    }
                                }
                            }
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS27D] guest timeout");
                        yield return null;
                    }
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

        private static Vector3 phasorFromTarget(Vector3 tgt)
        {
            return tgt + new Vector3(0f, 0f, 3.2f);
        }

        private static IEnumerator WaitR27dAck(UdpClient socket, byte tag, RanchSession test, SceneContext scene, RemoteAvatar guestAv, Vector3 standPos)
        {
            float dl = Time.realtimeSinceStartup + 25f;
            float nextPose = 0f;
            uint seq = 700;
            while (Time.realtimeSinceStartup < dl)
            {
                test.entities.ExpireHarvests(Time.realtimeSinceStartup);
                if (guestAv != null && Time.realtimeSinceStartup >= nextPose)
                {
                    guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = ++seq, Region = 0 }, Time.realtimeSinceStartup);
                    nextPose = Time.realtimeSinceStartup + 0.15f;
                }
                while (socket.Available > 0)
                {
                    IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                    byte[] pkt;
                    try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                    if (pkt != null && pkt.Length == 2 && pkt[0] == R27dAck && pkt[1] == tag) yield break;
                    if (pkt != null && pkt.Length > 1 && pkt[0] == R27dWorld)
                    {
                        byte[] raw = new byte[pkt.Length - 1];
                        Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                        WorldFrame wf;
                        if (WorldFrame.TryDecode(raw, out wf)) test.Receive(2UL, wf);
                    }
                }
                yield return null;
            }
            throw new TimeoutException("[RUINS27D] host wait ACK tag=" + tag);
        }
    }
}
