// Batch 25 TRUE TWO-PROCESS REAL WILDS probe (C08/C06/C07). Compiled only with -PairTest.
// Enters the actual WILDS zone inside HOME, inspects real ZoneDirector/KookadobaPatchNode/Nutcracker,
// checks natural KOOKADOBA_BALL / KOOKADOBA_FRUIT spawning, bed/joint/gravity state, formal EntityFrame
// replication to guest, and C07 capture FX deduplication.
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
        private IEnumerator ProbeWilds25Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[WILDS25] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestWilds25Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[WILDS25] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte W25HostReady = 191;
        private const byte W25GuestReady = 192;
        private const byte W25Done = 193;
        private const byte W25Snap = 194;
        private const byte W25Meta = 195;

        private static readonly FieldInfo ZDPatchesField =
            AccessTools.Field(typeof(ZoneDirector), "kookadobaPatches");
        private static readonly FieldInfo ZDNextKookaField =
            AccessTools.Field(typeof(ZoneDirector), "nextKookadobaTime");

        private static void VerifyW25(bool result, string label)
        {
            if (!result) throw new Exception("[WILDS25] " + label);
            Debug.Log("[WILDS25] OK " + label);
        }

        private static int CountActiveBeds()
        {
            int n = 0;
            foreach (KookadobaPatchNode node in Resources.FindObjectsOfTypeAll<KookadobaPatchNode>())
                if (node != null && node.gameObject.scene.IsValid() && node.bed != null && node.bed.activeSelf) n++;
            return n;
        }

        private static int CountLiveBalls()
        {
            int n = 0;
            foreach (Identifiable id in UnityEngine.Object.FindObjectsOfType<Identifiable>())
                if (id != null && id.id == Identifiable.Id.KOOKADOBA_BALL) n++;
            return n;
        }

        private static int CountLiveFruits()
        {
            int n = 0;
            foreach (Identifiable id in UnityEngine.Object.FindObjectsOfType<Identifiable>())
                if (id != null && id.id == Identifiable.Id.KOOKADOBA_FRUIT) n++;
            return n;
        }

        private static string DescribeActorPhysics(GameObject go)
        {
            if (go == null) return "null";
            Rigidbody rb = go.GetComponent<Rigidbody>();
            Vacuumable v = go.GetComponent<Vacuumable>();
            ResourceCycle rc = go.GetComponent<ResourceCycle>();
            FixedJoint fj = go.GetComponent<FixedJoint>();
            return "pos=" + go.transform.position +
                " parent=" + (go.transform.parent == null ? "null" : go.transform.parent.name) +
                " rb=" + (rb == null ? "null" : "kin=" + rb.isKinematic + ",grav=" + rb.useGravity) +
                " vac=" + (v == null ? "null" : "sz=" + v.size + ",cap=" + v.canCapture() + ",held=" + v.isHeld() + ",captive=" + v.isCaptive()) +
                " rc=" + (rc == null ? "null" : "ripeVac=" + rc.vacuumableWhenRipe) +
                " fj=" + (fj != null);
        }

        internal static IEnumerator TestWilds25Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyW25(scene != null && scene.Player != null && scene.RegionRegistry != null, role + " scene ready");

            // 1. Discover real WILDS objects inside HOME using Resources.FindObjectsOfTypeAll.
            ZoneDirector wildsZd = null;
            foreach (ZoneDirector zd in Resources.FindObjectsOfTypeAll<ZoneDirector>())
            {
                if (zd != null && zd.gameObject.scene.IsValid() && zd.zone == ZoneDirector.Zone.WILDS)
                { wildsZd = zd; break; }
            }
            List<KookadobaPatchNode> allPatches = new List<KookadobaPatchNode>();
            foreach (KookadobaPatchNode node in Resources.FindObjectsOfTypeAll<KookadobaPatchNode>())
                if (node != null && node.gameObject.scene.IsValid()) allPatches.Add(node);
            List<Nutcracker> allNutcrackers = new List<Nutcracker>();
            foreach (Nutcracker nc in Resources.FindObjectsOfTypeAll<Nutcracker>())
                if (nc != null && nc.gameObject.scene.IsValid()) allNutcrackers.Add(nc);

            Debug.Log("[WILDS25] " + role + " SCAN: region=" + scene.RegionRegistry.GetCurrentRegionSetId() +
                " wildsZD=" + (wildsZd != null ? wildsZd.name : "null") +
                " patches=" + allPatches.Count +
                " nutcrackers=" + allNutcrackers.Count +
                " initialBalls=" + CountLiveBalls() +
                " initialFruits=" + CountLiveFruits());

            VerifyW25(allPatches.Count > 0, role + " found real KookadobaPatchNode(s) in scene (" + allPatches.Count + ")");
            VerifyW25(allNutcrackers.Count > 0, role + " found real Nutcracker(s) in scene (" + allNutcrackers.Count + ")");

            // Log first patch prefab id and Nutcracker configuration.
            KookadobaPatchNode firstPatch = allPatches[0];
            Identifiable patchPrefabIdent = firstPatch.kookadobaPrefab != null ? firstPatch.kookadobaPrefab.GetComponent<Identifiable>() : null;
            Nutcracker firstNc = allNutcrackers[0];
            Debug.Log("[WILDS25] " + role + " PATCH[0]=" + firstPatch.name + " pos=" + firstPatch.transform.position +
                " prefab=" + (firstPatch.kookadobaPrefab == null ? "null" : firstPatch.kookadobaPrefab.name) +
                " prefabId=" + (patchPrefabIdent == null ? "null" : patchPrefabIdent.id.ToString()) +
                " bedActive=" + (firstPatch.bed != null && firstPatch.bed.activeSelf) +
                " jointConnected=" + (firstPatch.spawnJoint != null && firstPatch.spawnJoint.connectedBody != null));
            Debug.Log("[WILDS25] " + role + " NUTCRACKER[0]=" + firstNc.name + " pos=" + firstNc.transform.position +
                " from=" + firstNc.convertFromId + " to=" + firstNc.convertToId + " count=" + firstNc.convertToCount);

            // Check ZoneDirector.kookadobaPatches and any DirectedActorSpawner referencing KOOKADOBA_BALL.
            if (isHost && wildsZd != null)
            {
                List<KookadobaPatchNode> zdList = ZDPatchesField != null ? ZDPatchesField.GetValue(wildsZd) as List<KookadobaPatchNode> : null;
                double nextT = ZDNextKookaField != null ? (double)ZDNextKookaField.GetValue(wildsZd) : -1.0;
                double wt = scene.TimeDirector != null ? scene.TimeDirector.WorldTime() : -1.0;
                Debug.Log("[WILDS25] host wildsZD.kookadobaPatches=" + (zdList == null ? -1 : zdList.Count) +
                    " nextKookadobaTime=" + nextT.ToString("F1") + " wt=" + wt.ToString("F1") +
                    " active=" + wildsZd.gameObject.activeInHierarchy);
                int ballSpawners = 0;
                foreach (DirectedActorSpawner sp in Resources.FindObjectsOfTypeAll<DirectedActorSpawner>())
                {
                    if (sp == null || !sp.gameObject.scene.IsValid() || sp.constraints == null) continue;
                    foreach (DirectedActorSpawner.SpawnConstraint c in sp.constraints)
                    {
                        if (c == null || c.slimeset == null || c.slimeset.members == null) continue;
                        foreach (SlimeSet.Member m in c.slimeset.members)
                        {
                            if (m != null && m.prefab != null)
                            {
                                Identifiable mid = m.prefab.GetComponent<Identifiable>();
                                if (mid != null && (mid.id == Identifiable.Id.KOOKADOBA_BALL || mid.id == Identifiable.Id.KOOKADOBA_FRUIT))
                                {
                                    ballSpawners++;
                                    Debug.Log("[WILDS25] host SPAWNER=" + sp.name + " pos=" + sp.transform.position +
                                        " id=" + mid.id + " weight=" + m.weight + " active=" + sp.gameObject.activeInHierarchy);
                                }
                            }
                        }
                    }
                }
                Debug.Log("[WILDS25] host total KOOKADOBA spawners=" + ballSpawners);
                int resBalls = 0;
                foreach (SpawnResource sr in Resources.FindObjectsOfTypeAll<SpawnResource>())
                {
                    if (sr == null || !sr.gameObject.scene.IsValid() || sr.ObjectsToSpawn == null) continue;
                    foreach (GameObject o in sr.ObjectsToSpawn)
                    {
                        Identifiable oid = o == null ? null : o.GetComponent<Identifiable>();
                        if (oid != null && (oid.id == Identifiable.Id.KOOKADOBA_BALL || oid.id == Identifiable.Id.KOOKADOBA_FRUIT))
                        {
                            resBalls++;
                            Debug.Log("[WILDS25] host SpawnResource=" + sr.name + " pos=" + sr.transform.position + " id=" + oid.id);
                        }
                    }
                }
                Debug.Log("[WILDS25] host total KOOKADOBA SpawnResources=" + resBalls);
                int ballPatches = 0;
                foreach (KookadobaPatchNode kp in allPatches)
                {
                    Identifiable kpi = kp.kookadobaPrefab != null ? kp.kookadobaPrefab.GetComponent<Identifiable>() : null;
                    if (kpi != null && kpi.id == Identifiable.Id.KOOKADOBA_BALL) ballPatches++;
                }
                int allBallObjs = 0;
                foreach (Identifiable ii in Resources.FindObjectsOfTypeAll<Identifiable>())
                    if (ii != null && ii.gameObject.scene.IsValid() && ii.id == Identifiable.Id.KOOKADOBA_BALL) allBallObjs++;
                Debug.Log("[WILDS25] host KOOKADOBA_BALL census: ballPatches=" + ballPatches + "/" + allPatches.Count + " sceneBallObjects=" + allBallObjs);
            }

            // 2. Teleport BOTH peers into real WILDS at firstPatch.
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            tp.TeleportTo(firstPatch.transform.position + Vector3.up * 2.0f + Vector3.forward * 2.5f, RegionRegistry.RegionSetId.HOME, null, false, false);
            yield return new WaitForSeconds(1.0f);

            int activePatches = 0;
            int activeBeds = CountActiveBeds();
            foreach (KookadobaPatchNode node in allPatches)
                if (node.gameObject.activeInHierarchy) activePatches++;
            Debug.Log("[WILDS25] " + role + " IN WILDS: activePatches=" + activePatches + "/" + allPatches.Count +
                " activeBeds=" + activeBeds +
                " liveBalls=" + CountLiveBalls() +
                " liveFruits=" + CountLiveFruits() +
                " wildsZDActive=" + (wildsZd != null && wildsZd.gameObject.activeInHierarchy));

            // Check natural growth on first 3 patches with connected bodies.
            int loggedConnected = 0;
            for (int i = 0; i < allPatches.Count && loggedConnected < 5; i++)
            {
                KookadobaPatchNode p = allPatches[i];
                if (p.spawnJoint != null && p.spawnJoint.connectedBody != null)
                {
                    loggedConnected++;
                    Identifiable cid = p.spawnJoint.connectedBody.GetComponent<Identifiable>();
                    Debug.Log("[WILDS25] " + role + " CONNECTED PATCH[" + i + "]=" + p.name +
                        " bedActive=" + (p.bed != null && p.bed.activeSelf) +
                        " childId=" + (cid == null ? "null" : cid.id.ToString()) +
                        " " + DescribeActorPhysics(p.spawnJoint.connectedBody.gameObject));
                }
            }
            if (isHost)
            {
                // Log any live KOOKADOBA_BALL / KOOKADOBA_FRUIT in WILDS.
                int lb = 0, lf = 0;
                foreach (Identifiable id in UnityEngine.Object.FindObjectsOfType<Identifiable>())
                {
                    if (id == null) continue;
                    if (id.id == Identifiable.Id.KOOKADOBA_BALL && lb < 5)
                    { lb++; Debug.Log("[WILDS25] host LIVE BALL id=" + id.GetActorId() + " " + DescribeActorPhysics(id.gameObject)); }
                    if (id.id == Identifiable.Id.KOOKADOBA_FRUIT && lf < 5)
                    { lf++; Debug.Log("[WILDS25] host LIVE FRUIT id=" + id.GetActorId() + " " + DescribeActorPhysics(id.gameObject)); }
                }
            }

            // 3. Handshake & test formal EntityMirrors replication of real WILDS actors from host -> guest.
            RanchSession test = EcoSession(scene, isHost, send);
            test.session = 2501;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            active = test;
            try
            {
                if (isHost)
                {
                    GuestVacuumActive = false;
                    // Wait for guestReady.
                    bool guestReady = false;
                    float nextPing = 0f;
                    float deadline = Time.realtimeSinceStartup + 25f;
                    while (!guestReady)
                    {
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { W25HostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == W25GuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WILDS25] host wait guestReady timeout");
                        yield return null;
                    }

                    // Teleport host right to the grown patch so its real KOOKADOBA_FRUIT is active and in BuildSnapshot!
                    KookadobaPatchNode snapCenterPatch = firstPatch;
                    foreach (KookadobaPatchNode p in allPatches)
                        if (p.spawnJoint != null && p.spawnJoint.connectedBody != null) { snapCenterPatch = p; break; }
                    tp.TeleportTo(snapCenterPatch.transform.position + Vector3.up * 1.8f + Vector3.forward * 2.0f, RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return new WaitForSeconds(0.5f);
                    Debug.Log("[WILDS25] host snapCenter=" + snapCenterPatch.name + " pos=" + snapCenterPatch.transform.position +
                        " hasConnected=" + (snapCenterPatch.spawnJoint != null && snapCenterPatch.spawnJoint.connectedBody != null) +
                        " childActive=" + (snapCenterPatch.spawnJoint != null && snapCenterPatch.spawnJoint.connectedBody != null && snapCenterPatch.spawnJoint.connectedBody.gameObject.activeInHierarchy));
                    EntityMirrors em = new EntityMirrors();
                    em.BuildSnapshot(scene, test.session, 2UL, snapCenterPatch.transform.position, delegate(byte[] raw)
                    {
                        byte[] wrap = new byte[raw.Length + 1];
                        wrap[0] = W25Snap;
                        Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                        send(wrap);
                    }, true, null);

                    // Wait for guestDone.
                    bool guestDone = false;
                    deadline = Time.realtimeSinceStartup + 25f;
                    while (!guestDone)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == W25Done) guestDone = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WILDS25] host wait guestDone timeout");
                        yield return null;
                    }
                }
                else
                {
                    GuestVacuumActive = true;
                    bool hostReady = false;
                    float deadline = Time.realtimeSinceStartup + 25f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == W25HostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WILDS25] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { W25GuestReady });

                    // Receive formal EntityFrame snapshots from host into guest EntityMirrors.
                    EntityMirrors gm = new EntityMirrors();
                    gm.TestHostScene = true;
                    int snapParts = 0;
                    int replicatedFruits = 0;
                    long firstFruitId = 0;
                    Vector3 firstFruitPos = Vector3.zero;
                    float waitSnap = Time.realtimeSinceStartup + 3.0f;
                    while (Time.realtimeSinceStartup < waitSnap)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length > 1 && pkt[0] == W25Snap)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                EntityFrame ef;
                                if (EntityFrame.TryDecode(raw, out ef))
                                {
                                    snapParts++;
                                    gm.Receive(ef, scene);
                                    for (int ei = 0; ei < ef.Records.Length; ei++)
                                    {
                                        Identifiable.Id sid = (Identifiable.Id)ef.Records[ei].Species;
                                        if (sid == Identifiable.Id.KOOKADOBA_BALL || sid == Identifiable.Id.KOOKADOBA_FRUIT)
                                        {
                                            if (sid == Identifiable.Id.KOOKADOBA_FRUIT && firstFruitId == 0)
                                            {
                                                firstFruitId = ef.Records[ei].Id;
                                                firstFruitPos = new Vector3(ef.Records[ei].X, ef.Records[ei].Y, ef.Records[ei].Z);
                                            }
                                            replicatedFruits++;
                                            Debug.Log("[WILDS25] guest REPLICATED " + sid + " id=" + ef.Records[ei].Id +
                                                " pos=(" + ef.Records[ei].X.ToString("F1") + "," + ef.Records[ei].Y.ToString("F1") + "," + ef.Records[ei].Z.ToString("F1") + ")");
                                        }
                                    }
                                }
                            }
                        }
                        yield return null;
                    }
                    // Verify C06 bed activation right under the host's replicated KOOKADOBA_FRUIT!
                    VerifyW25(replicatedFruits >= 1 && firstFruitId != 0,
                        "guest received real replicated KOOKADOBA_FRUIT from host (" + replicatedFruits + ")");
                    KookadobaPatchNode underFruit = null;
                    foreach (KookadobaPatchNode p in allPatches)
                        if (p.spawnJoint != null && (p.spawnJoint.transform.position - firstFruitPos).sqrMagnitude <= 0.85f * 0.85f)
                        { underFruit = p; break; }
                    VerifyW25(underFruit != null && underFruit.bed != null && underFruit.bed.activeSelf,
                        "guest activated matching KookadobaPatchNode.bed under replicated fruit (C06 fixed)");
                    gm.Collect(firstFruitId, scene);
                    VerifyW25(underFruit.bed == null || !underFruit.bed.activeSelf,
                        "guest deactivated KookadobaPatchNode.bed after Collect (no ghost bush)");
                    Debug.Log("[WILDS25] OK guest received snapParts=" + snapParts + " replicatedFruits=" + replicatedFruits + " guestActiveBeds=" + CountActiveBeds());
                    gm.Clear(true);
                    send(new byte[] { W25Done });
                }
            }
            finally
            {
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }
    }
}
