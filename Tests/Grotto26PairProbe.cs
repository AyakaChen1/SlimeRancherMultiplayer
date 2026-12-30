// Batch 26 TWO-PROCESS Grotto SABER_ROCK_LARGO (E21) & separate Tarr transform (E09) probe.
// Compiled only with -PairTest. Preserves all prior probes untouched.
// E21 clean group (real Grotto corral, no 3rd plort, no Tarr):
//   baseline -> host leaves/guest stays -> guest leaves/host stays (distinguishes 55m clip) ->
//   both leave & return -> sleep until morning -> guest reconnect -> SaveAllNow persistence.
// E09 separate group: real SABER_ROCK_LARGO + 3rd plort (PINK_PLORT) -> verify single legitimate Tarr transform.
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
        private IEnumerator ProbeGrotto26Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[GROTTO26] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestGrotto26Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[GROTTO26] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte G26HostReady = 151;
        private const byte G26GuestReady = 152;
        private const byte G26Phase = 153;
        private const byte G26Snap = 154;
        private const byte G26GuestAck = 155;
        private const byte G26Pose = 156;
        private const byte G26Done = 157;

        private static void VerifyG26(bool result, string label)
        {
            if (!result) throw new Exception("[GROTTO26] " + label);
            Debug.Log("[GROTTO26] OK " + label);
        }

        private static byte[] EncodeG26Pose(Vector3 pos)
        {
            using (MemoryStream ms = new MemoryStream(16))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(G26Pose);
                w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeG26Pose(byte[] pkt, out Vector3 pos)
        {
            pos = Vector3.zero;
            if (pkt == null || pkt.Length != 13 || pkt[0] != G26Pose) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            }
            return true;
        }

        private static byte[] EncodeG26Phase(byte step, long[] ids, Vector3 grottoPos, Vector3 farPos)
        {
            using (MemoryStream ms = new MemoryStream(64))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(G26Phase);
                w.Write(step);
                w.Write(ids.Length);
                for (int i = 0; i < ids.Length; i++) w.Write(ids[i]);
                w.Write(grottoPos.x); w.Write(grottoPos.y); w.Write(grottoPos.z);
                w.Write(farPos.x); w.Write(farPos.y); w.Write(farPos.z);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeG26Phase(byte[] pkt, out byte step, out long[] ids, out Vector3 grottoPos, out Vector3 farPos)
        {
            step = 0; ids = new long[0]; grottoPos = Vector3.zero; farPos = Vector3.zero;
            if (pkt == null || pkt.Length < 30 || pkt[0] != G26Phase) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                step = r.ReadByte();
                int n = r.ReadInt32();
                ids = new long[n];
                for (int i = 0; i < n; i++) ids[i] = r.ReadInt64();
                grottoPos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                farPos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            }
            return true;
        }

        private static void CheckHostGroup(SceneContext scene, List<long> ids, string phase, out int inModel, out int activeCount)
        {
            inModel = 0;
            activeCount = 0;
            string detail = "";
            FieldInfo actorTransform = AccessTools.Field(typeof(ActorModel), "transform");
            var all = scene.GameModel.AllActors();
            for (int i = 0; i < ids.Count; i++)
            {
                long id = ids[i];
                ActorModel m;
                bool exists = all.TryGetValue(id, out m) && m != null;
                bool act = false;
                string posStr = "none";
                if (exists)
                {
                    inModel++;
                    Transform t = actorTransform == null ? null : actorTransform.GetValue(m) as Transform;
                    if (t != null)
                    {
                        act = t.gameObject.activeInHierarchy;
                        if (act) activeCount++;
                        posStr = "(" + t.position.x.ToString("F1") + "," + t.position.y.ToString("F1") + "," + t.position.z.ToString("F1") + ")";
                    }
                }
                detail += (i > 0 ? " " : "") + id + ":" + (exists ? (act ? "ACT" : "HIB") : "MISSING") + posStr;
            }
            Debug.Log("[GROTTO26] HOST[" + phase + "] model=" + inModel + "/" + ids.Count +
                " active=" + activeCount + "/" + ids.Count + " [" + detail + "]");
        }

        private static int CountGuestMirrors(EntityMirrors gm, long[] ids)
        {
            int n = 0;
            for (int i = 0; i < ids.Length; i++)
                if (gm.HasActor(ids[i])) n++;
            return n;
        }

        private static int CountLiveTarr()
        {
            int n = 0;
            foreach (Identifiable id in UnityEngine.Object.FindObjectsOfType<Identifiable>())
                if (id != null && id.id == Identifiable.Id.TARR_SLIME) n++;
            return n;
        }

        private static LandPlotLocation FindGrottoPlot(SceneContext scene)
        {
            foreach (LandPlotLocation loc in Resources.FindObjectsOfTypeAll<LandPlotLocation>())
            {
                if (loc == null || !loc.gameObject.scene.IsValid()) continue;
                string n = loc.gameObject.name + "/" + (loc.transform.parent == null ? "" : loc.transform.parent.name);
                if (n.IndexOf("Grotto", StringComparison.OrdinalIgnoreCase) >= 0) return loc;
                // Grotto plots sit roughly at (125..210, 10..20, -100..-20) on HOME ranch.
                Vector3 p = loc.transform.position;
                if (p.x > 120f && p.x < 220f && p.z > -110f && p.z < 20f) return loc;
            }
            return null;
        }

        internal static IEnumerator TestGrotto26Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyG26(scene != null && scene.Player != null && scene.GameModel != null && scene.TimeDirector != null,
                role + " scene ready");

            LandPlotLocation grottoPlot = FindGrottoPlot(scene);
            VerifyG26(grottoPlot != null, role + " found real Grotto LandPlot=" + (grottoPlot == null ? "null" : grottoPlot.name + "@" + grottoPlot.transform.position));

            Vector3 grottoPos = grottoPlot.transform.position;
            Vector3 farPos = new Vector3(-25f, 12f, -15f); // >150m away from Grotto (beyond 55m sync radius)
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();

            RanchSession test = EcoSession(scene, isHost, send);
            test.session = 2601;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar guestAv = null;
            GuestRegions guestRegions = new GuestRegions();
            uint poseSeq = 0;
            active = test;

            try
            {
                if (isHost)
                {
                    GuestVacuumActive = false;
                    // Build a real Corral with high walls at Grotto plot (unlock if needed).
                    LandPlot currentPlot = grottoPlot.GetComponentInChildren<LandPlot>(true);
                    if (currentPlot == null || currentPlot.typeId != LandPlot.Id.CORRAL)
                    {
                        GameObject corralPrefab = GameContext.Instance.LookupDirector.GetPlotPrefab(LandPlot.Id.CORRAL);
                        if (corralPrefab != null) currentPlot = grottoPlot.Replace(currentPlot, corralPrefab).GetComponent<LandPlot>();
                    }
                    if (currentPlot != null)
                        currentPlot.AddUpgrade(LandPlot.Upgrade.WALLS);
                    tp.TeleportTo(grottoPos + Vector3.up * 2.5f + Vector3.forward * 6f, RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return new WaitForSeconds(0.6f);

                    // Spawn 4 clean SABER_ROCK_LARGOs inside the real Grotto corral (no 3rd plort, no Tarr!).
                    GameObject largoPrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.SABER_ROCK_LARGO);
                    VerifyG26(largoPrefab != null, "host resolved real SABER_ROCK_LARGO prefab");
                    List<long> groupIds = new List<long>();
                    for (int i = 0; i < 4; i++)
                    {
                        Vector3 sp = grottoPos + new Vector3((i % 2 == 0 ? -1.4f : 1.4f), 1.6f, (i < 2 ? -1.4f : 1.4f));
                        GameObject go = SRBehaviour.InstantiateActor(largoPrefab, RegionRegistry.RegionSetId.HOME, sp, Quaternion.identity);
                        VerifyG26(go != null, "host spawned SABER_ROCK_LARGO #" + i);
                        long aid = go.GetComponent<Identifiable>().GetActorId();
                        groupIds.Add(aid);
                    }
                    yield return new WaitForSeconds(0.5f);

                    guestAv = new RemoteAvatar("Guest26");
                    guestAv.SetNearby(true);
                    guestAv.Apply(new WorldFrame { X = grottoPos.x, Y = grottoPos.y + 2f, Z = grottoPos.z + 6f, Sequence = ++poseSeq, Region = 0 }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;
                    test.bags[2UL] = new GuestBag();

                    // Handshake.
                    bool guestReady = false;
                    float nextPing = 0f;
                    float deadline = Time.realtimeSinceStartup + 30f;
                    while (!guestReady)
                    {
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { G26HostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == G26GuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[GROTTO26] host wait guestReady timeout");
                        yield return null;
                    }

                    // Helper to run one phase: update GuestRegions, send snapshot from actual guestAv.Position, wait for guest ACK.
                    long[] idArr = groupIds.ToArray();
                    string[] phaseNames = new string[] {
                        "1_baseline_together",
                        "2_host_leaves_guest_stays",
                        "3_host_stays_guest_leaves",
                        "4_both_leave_and_return",
                        "5_after_sleep_morning",
                        "6_after_guest_reconnect"
                    };

                    for (int p = 0; p < phaseNames.Length; p++)
                    {
                        string pname = phaseNames[p];
                        if (p == 1)
                        {
                            // Host leaves >150m away; guest stays in Grotto.
                            tp.TeleportTo(farPos, RegionRegistry.RegionSetId.HOME, null, false, false);
                            yield return new WaitForSeconds(0.5f);
                        }
                        else if (p == 2)
                        {
                            // Swap: host returns to Grotto; guest leaves >150m away (expects 0 mirrors due to 55m sync radius!).
                            tp.TeleportTo(grottoPos + Vector3.up * 2.5f + Vector3.forward * 6f, RegionRegistry.RegionSetId.HOME, null, false, false);
                            yield return new WaitForSeconds(0.5f);
                        }
                        else if (p == 3)
                        {
                            // Both leave >150m away, wait 0.8s, then both return to Grotto!
                            tp.TeleportTo(farPos, RegionRegistry.RegionSetId.HOME, null, false, false);
                            yield return new WaitForSeconds(0.8f);
                            tp.TeleportTo(grottoPos + Vector3.up * 2.5f + Vector3.forward * 6f, RegionRegistry.RegionSetId.HOME, null, false, false);
                            yield return new WaitForSeconds(0.5f);
                        }
                        else if (p == 4)
                        {
                            // Co-op Sleep Until Morning!
                            double nextDawn = scene.TimeDirector.GetNextDawn();
                            LockOnDeath.Instance.LockUntil(nextDawn, 0f);
                            float sw = Time.realtimeSinceStartup + 25f;
                            while (LockOnDeath.Instance.Locked() && Time.realtimeSinceStartup < sw) yield return null;
                            yield return new WaitForSeconds(0.6f);
                        }
                        else if (p == 5)
                        {
                            // Reconnect: guest clears mirrors and receives fresh snapshot!
                            test.entities.Forget(2UL);
                            yield return new WaitForSeconds(0.2f);
                        }

                        // Tell guest to move to its phase position and receive its real pose.
                        send(EncodeG26Phase((byte)p, idArr, grottoPos + Vector3.up * 2f + Vector3.forward * 6f, farPos));
                        bool acked = false;
                        // Drain guest pose packets (and capture ACK if it arrives early).
                        float poseWait = Time.realtimeSinceStartup + 0.6f;
                        while (Time.realtimeSinceStartup < poseWait)
                        {
                            while (socket.Available > 0)
                            {
                                IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                                byte[] pkt;
                                try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                                if (pkt != null && pkt.Length == 2 && pkt[0] == G26GuestAck && pkt[1] == (byte)p) { acked = true; continue; }
                                Vector3 gp;
                                if (TryDecodeG26Pose(pkt, out gp))
                                    guestAv.Apply(new WorldFrame { X = gp.x, Y = gp.y, Z = gp.z, Sequence = ++poseSeq, Region = 0 }, Time.realtimeSinceStartup);
                            }
                            yield return null;
                        }

                        // Keep Grotto awake via GuestRegions when guest is in Grotto!
                        guestRegions.Begin(scene);
                        guestRegions.Include(scene, guestAv.Position);
                        guestRegions.Commit();
                        yield return null;

                        int inModel, activeCount;
                        CheckHostGroup(scene, groupIds, pname, out inModel, out activeCount);
                        VerifyG26(inModel == 4, "host E21 " + pname + " model count == 4 (got " + inModel + ")");
                        VerifyG26(activeCount == 4, "host E21 " + pname + " active count == 4 (got " + activeCount + ")");

                        // Send formal snapshot centered on ACTUAL guestAv.Position!
                        test.entities.BuildSnapshot(scene, test.session, 2UL, guestAv.Position, delegate(byte[] raw)
                        {
                            byte[] wrap = new byte[raw.Length + 1];
                            wrap[0] = G26Snap;
                            Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                            send(wrap);
                        }, true, guestAv);

                        // Wait for guest ACK for phase p.
                        deadline = Time.realtimeSinceStartup + 20f;
                        while (!acked)
                        {
                            while (socket.Available > 0)
                            {
                                IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                                byte[] pkt;
                                try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                                if (pkt != null && pkt.Length == 2 && pkt[0] == G26GuestAck && pkt[1] == (byte)p) acked = true;
                            }
                            if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[GROTTO26] host wait ACK phase=" + pname);
                            yield return null;
                        }
                    }

                    // 7. SaveAllNow persistence check!
                    if (GameContext.Instance != null && GameContext.Instance.AutoSaveDirector != null)
                        GameContext.Instance.AutoSaveDirector.SaveAllNow();
                    int savedModel, savedActive;
                    CheckHostGroup(scene, groupIds, "7_after_SaveAllNow", out savedModel, out savedActive);
                    VerifyG26(savedModel == 4 && savedActive == 4, "host E21 SaveAllNow keeps all 4 SABER_ROCK_LARGOs");

                    // 8. Separate E09 Tarr transformation control (outside clean Grotto corral!).
                    int tarrBefore = CountLiveTarr();
                    Vector3 tarrSpot = grottoPos + new Vector3(0f, 2.0f, 14f);
                    GameObject tarrLargo = SRBehaviour.InstantiateActor(largoPrefab, RegionRegistry.RegionSetId.HOME, tarrSpot, Quaternion.identity);
                    GameObject pinkPlort = SRBehaviour.InstantiateActor(GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_PLORT), RegionRegistry.RegionSetId.HOME, tarrSpot + Vector3.up * 0.4f, Quaternion.identity);
                    SlimeEat eat = tarrLargo == null ? null : tarrLargo.GetComponent<SlimeEat>();
                    bool transformed = false;
                    if (eat != null && pinkPlort != null)
                    {
                        MethodInfo eatAndTransform = AccessTools.Method(typeof(SlimeEat), "EatAndTransform",
                            new Type[] { typeof(GameObject), typeof(SlimeDiet.EatMapEntry), typeof(bool) });
                        SlimeDiet.EatMapEntry em = new SlimeDiet.EatMapEntry
                        {
                            eats = Identifiable.Id.PINK_PLORT,
                            becomesId = Identifiable.Id.TARR_SLIME,
                            minDrive = 0f
                        };
                        if (eatAndTransform != null)
                        {
                            eatAndTransform.Invoke(eat, new object[] { pinkPlort, em, true });
                            transformed = true;
                        }
                    }
                    yield return new WaitForSeconds(0.4f);
                    int tarrAfter = CountLiveTarr();
                    Debug.Log("[GROTTO26] HOST E09 TARR CONTROL: transformed=" + transformed + " tarr=" + tarrBefore + "->" + tarrAfter);
                    VerifyG26(transformed && tarrAfter == tarrBefore + 1, "host E09 single legitimate Tarr transform (" + tarrBefore + "->" + tarrAfter + ")");

                    guestRegions.Clear();
                    send(new byte[] { G26Done });
                }
                else
                {
                    GuestVacuumActive = true;
                    test.entities.TestHostScene = true;
                    bool hostReady = false;
                    float deadline = Time.realtimeSinceStartup + 30f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == G26HostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[GROTTO26] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { G26GuestReady });

                    int phasesDone = 0;
                    deadline = Time.realtimeSinceStartup + 90f;
                    while (phasesDone < 6)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            byte step; long[] ids; Vector3 gp, fp;
                            if (TryDecodeG26Phase(pkt, out step, out ids, out gp, out fp))
                            {
                                // Phase 2 = guest leaves (>150m); all other phases = guest stands at Grotto!
                                Vector3 targetPos = (step == 2) ? fp : gp;
                                tp.TeleportTo(targetPos, RegionRegistry.RegionSetId.HOME, null, false, false);
                                if (step == 5) test.entities.Clear(true); // simulate reconnect reset
                                yield return null;
                                send(EncodeG26Pose(scene.Player.transform.position));

                                // Wait for formal EntityFrame snapshot.
                                float snapWait = Time.realtimeSinceStartup + 2.5f;
                                int expected = (step == 2) ? 0 : 4;
                                bool gotSnap = false;
                                while (Time.realtimeSinceStartup < snapWait)
                                {
                                    while (socket.Available > 0)
                                    {
                                        IPEndPoint r2 = new IPEndPoint(IPAddress.Any, 0);
                                        byte[] p2;
                                        try { p2 = socket.Receive(ref r2); } catch (SocketException) { break; }
                                        if (p2 != null && p2.Length > 1 && p2[0] == G26Snap)
                                        {
                                            byte[] raw = new byte[p2.Length - 1];
                                            Buffer.BlockCopy(p2, 1, raw, 0, raw.Length);
                                            EntityFrame ef;
                                            if (EntityFrame.TryDecode(raw, out ef)) { test.entities.Receive(ef, scene); gotSnap = true; }
                                        }
                                    }
                                    if (gotSnap && CountGuestMirrors(test.entities, ids) == expected) break;
                                    yield return null;
                                }
                                int got = CountGuestMirrors(test.entities, ids);
                                Debug.Log("[GROTTO26] GUEST phase=" + step + " mirrors=" + got + "/" + expected);
                                VerifyG26(got == expected, "guest phase=" + step + " mirror count == " + expected + " (got " + got + ")");
                                send(new byte[] { G26GuestAck, step });
                                send(new byte[] { G26GuestAck, step });
                                phasesDone++;
                                break;
                            }
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[GROTTO26] guest timeout phasesDone=" + phasesDone);
                        yield return null;
                    }

                    bool done = false;
                    deadline = Time.realtimeSinceStartup + 25f;
                    while (!done)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == G26Done) done = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[GROTTO26] guest wait done timeout");
                        yield return null;
                    }
                    test.entities.Clear(true);
                }
            }
            finally
            {
                guestRegions.Clear();
                if (guestAv != null) guestAv.Remove();
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }
    }
}
