// Batch 26b TWO-ROUND, FOUR-PROCESS Grotto SABER_ROCK_LARGO (E21) unload/overnight/disk-save/cold-reload/reconnect probe.
// Compiled only with -PairTest. Preserves Grotto26PairProbe.cs (Batch 26) untouched.
// Round 1 (no -srmp-smoke-resume):
//   - Verify real Grotto LandPlotLocation by hierarchy path, region, access door & corral+walls.
//   - Spawn 4 clean SABER_ROCK_LARGOs (no E09, no Tarr, no 3rd plort).
//   - Baseline together -> BOTH leave + release GuestRegions + observe real Region Hibernated/Proxied ->
//     sleep until morning while away -> both return -> verify 4/4 species/pos/height/region -> SaveAllNow() -> exit.
// Round 2 (-srmp-smoke-resume, brand-new host2 + brand-new guest2 processes):
//   - Load the exact same isolated save from disk (NEVER LoadNew, NEVER rebuild corral, NEVER spawn slimes).
//   - Verify saved Corral + Walls + 4 SABER_ROCK_LARGOs (exact IDs & species & pos/height & no Tarr/escape).
//   - Fresh guest2 connects, receives formal EntityFrame snapshot, verifies all 4 IDs & species.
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
        private IEnumerator ProbeGrotto26bReloadPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[GROTTO26B] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestGrotto26bReloadPair(scene, source, resumeSmoke, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[GROTTO26B] " + (resumeSmoke ? "reload-" : "save-") + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte G26bHostReady = 161;
        private const byte G26bGuestReady = 162;
        private const byte G26bPhase = 163;
        private const byte G26bSnap = 164;
        private const byte G26bGuestAck = 165;
        private const byte G26bPose = 166;
        private const byte G26bDone = 167;

        private static void VerifyG26b(bool result, string label)
        {
            if (!result) throw new Exception("[GROTTO26B] " + label);
            Debug.Log("[GROTTO26B] OK " + label);
        }

        private static string GetHierarchyPath(Transform t)
        {
            if (t == null) return "";
            string path = t.name;
            Transform cur = t.parent;
            while (cur != null)
            {
                path = cur.name + "/" + path;
                cur = cur.parent;
            }
            return path;
        }

        private static LandPlotLocation FindRealGrottoPlot(SceneContext scene, string preferredPath, Vector3? preferredPos, string preferredId, bool logAll)
        {
            LandPlotLocation preferred = null;
            LandPlotLocation bestGrotto = null;
            foreach (LandPlotLocation loc in Resources.FindObjectsOfTypeAll<LandPlotLocation>())
            {
                if (loc == null || !loc.gameObject.scene.IsValid()) continue;
                string path = GetHierarchyPath(loc.transform);
                bool hasGrotto = path.IndexOf("Grotto", StringComparison.OrdinalIgnoreCase) >= 0;
                if (logAll && hasGrotto)
                {
                    Region r = FindContainingRegion(scene, loc.transform.position);
                    LandPlot lp = loc.GetComponentInChildren<LandPlot>(true);
                    Debug.Log("[GROTTO26B] CANDIDATE plot=" + loc.name + " id=" + loc.id + " path=" + path +
                        " pos=" + loc.transform.position +
                        " region=" + (r == null ? "null" : r.name) +
                        " plotType=" + (lp == null ? "null" : lp.typeId.ToString()));
                }
                if (preferred == null && hasGrotto)
                {
                    bool idMatch = !string.IsNullOrEmpty(preferredId) && loc.id == preferredId;
                    bool posMatch = preferredPos.HasValue && Vector3.Distance(loc.transform.position, preferredPos.Value) < 0.5f;
                    if (idMatch || posMatch)
                        preferred = loc;
                }
                if (bestGrotto == null && hasGrotto)
                    bestGrotto = loc;
            }
            return preferred != null ? preferred : bestGrotto;
        }

        private static Region FindContainingRegion(SceneContext scene, Vector3 pos)
        {
            if (scene == null || scene.RegionRegistry == null) return null;
            List<Region> hits = new List<Region>(8);
            scene.RegionRegistry.GetContaining(ref hits, new Bounds(pos, new Vector3(1f, 1f, 1f)));
            for (int i = 0; i < hits.Count; i++)
                if (hits[i] != null) return hits[i];
            return null;
        }

        private static string DescribeRegion(Region r)
        {
            if (r == null) return "region=null";
            int nonHib = -1, nonProx = -1;
            FieldInfo fHib = AccessTools.Field(typeof(Region), "nonHibernateReferences");
            FieldInfo fProx = AccessTools.Field(typeof(Region), "nonProxiedReferences");
            if (fHib == null) fHib = AccessTools.Field(typeof(Region), "hibernateRefs");
            if (fHib != null) try { nonHib = Convert.ToInt32(fHib.GetValue(r)); } catch { }
            if (fProx != null) try { nonProx = Convert.ToInt32(fProx.GetValue(r)); } catch { }
            return "region=" + r.name + " set=" + r.setId +
                " Hibernated=" + r.Hibernated + " Proxied=" + r.Proxied +
                " rootActive=" + (r.root != null && r.root.activeInHierarchy) +
                (nonHib >= 0 ? " nonHibRef=" + nonHib : "") +
                (nonProx >= 0 ? " nonProxRef=" + nonProx : "");
        }

        private static void CheckHostGroup26b(
            SceneContext scene,
            List<long> ids,
            Vector3 plotPos,
            Region plotRegion,
            string phase,
            out int inModel,
            out int speciesOk,
            out int inCorralBounds,
            out int activeCount)
        {
            inModel = 0;
            speciesOk = 0;
            inCorralBounds = 0;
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
                bool inside = false;
                string posStr = "none";
                string identStr = "MISSING";
                string regStr = "none";
                if (exists)
                {
                    inModel++;
                    identStr = m.ident.ToString();
                    if (m.ident == Identifiable.Id.SABER_ROCK_LARGO) speciesOk++;
                    Vector3 pos = m.GetPos();
                    Transform t = actorTransform == null ? null : actorTransform.GetValue(m) as Transform;
                    if (t != null)
                    {
                        act = t.gameObject.activeInHierarchy;
                        if (act) activeCount++;
                        pos = t.position;
                    }
                    float dx = pos.x - plotPos.x;
                    float dy = pos.y - plotPos.y;
                    float dz = pos.z - plotPos.z;
                    inside = Math.Abs(dx) <= 6.5f && Math.Abs(dz) <= 6.5f && dy >= -2.0f && dy <= 9.0f;
                    if (inside) inCorralBounds++;
                    Region ar = FindContainingRegion(scene, pos);
                    regStr = ar == null ? "null" : ar.name + (ar == plotRegion ? "(SAME)" : "(DIFF)");
                    posStr = "(" + pos.x.ToString("F1") + "," + pos.y.ToString("F1") + "," + pos.z.ToString("F1") + ",dy=" + dy.ToString("F1") + ")";
                }
                detail += (i > 0 ? " " : "") + id + ":" + identStr + "/" + (exists ? (act ? "ACT" : "HIB") : "MISSING") +
                    "/" + (inside ? "IN" : "OUT") + "/" + regStr + posStr;
            }
            int tarrCount = CountLiveTarr();
            int nearLargo = 0;
            foreach (var kv in all)
            {
                ActorModel m = kv.Value;
                if (m == null || m.ident != Identifiable.Id.SABER_ROCK_LARGO) continue;
                Vector3 p = m.GetPos();
                if (Math.Abs(p.x - plotPos.x) <= 10f && Math.Abs(p.z - plotPos.z) <= 10f) nearLargo++;
            }
            Debug.Log("[GROTTO26B] HOST[" + phase + "] model=" + inModel + "/" + ids.Count +
                " speciesOk=" + speciesOk + "/" + ids.Count +
                " inCorral=" + inCorralBounds + "/" + ids.Count +
                " active=" + activeCount + "/" + ids.Count +
                " nearSaberRock=" + nearLargo + " liveTarr=" + tarrCount +
                " " + DescribeRegion(plotRegion) +
                " [" + detail + "]");
        }

        private static string SaveDirSummary(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return "dir-missing";
            string[] files = Directory.GetFiles(dir, "*", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            List<string> parts = new List<string>();
            for (int i = 0; i < files.Length; i++)
            {
                FileInfo fi = new FileInfo(files[i]);
                parts.Add(fi.Name + "(" + fi.Length + "B@" + fi.LastWriteTimeUtc.ToString("HH:mm:ss") + "Z)");
            }
            return string.Join(", ", parts.ToArray());
        }

        private static int CountGuestMirrorsWithSpecies(EntityMirrors gm, long[] ids, Identifiable.Id expectedSpecies, out string detail)
        {
            int n = 0;
            detail = "";
            FieldInfo fMirrors = AccessTools.Field(typeof(EntityMirrors), "mirrors");
            IDictionary dict = fMirrors == null ? null : fMirrors.GetValue(gm) as IDictionary;
            for (int i = 0; i < ids.Length; i++)
            {
                long id = ids[i];
                bool has = gm.HasActor(id);
                string sp = "missing";
                if (has && dict != null && dict.Contains(id))
                {
                    object mirror = dict[id];
                    FieldInfo fSp = mirror == null ? null : AccessTools.Field(mirror.GetType(), "Species");
                    if (fSp != null)
                    {
                        Identifiable.Id actual = (Identifiable.Id)Convert.ToInt32(fSp.GetValue(mirror));
                        sp = actual.ToString();
                        if (actual == expectedSpecies) n++;
                    }
                    else
                    {
                        sp = "no-field";
                    }
                }
                else if (has)
                {
                    sp = "unknown";
                }
                detail += (i > 0 ? " " : "") + id + ":" + sp;
            }
            return n;
        }

        private static byte[] EncodeG26bPose(Vector3 pos)
        {
            using (MemoryStream ms = new MemoryStream(16))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(G26bPose);
                w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeG26bPose(byte[] pkt, out Vector3 pos)
        {
            pos = Vector3.zero;
            if (pkt == null || pkt.Length != 13 || pkt[0] != G26bPose) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            }
            return true;
        }

        private static byte[] EncodeG26bPhase(byte step, long[] ids, Vector3 grottoPos, Vector3 farPos)
        {
            using (MemoryStream ms = new MemoryStream(64))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(G26bPhase);
                w.Write(step);
                w.Write(ids.Length);
                for (int i = 0; i < ids.Length; i++) w.Write(ids[i]);
                w.Write(grottoPos.x); w.Write(grottoPos.y); w.Write(grottoPos.z);
                w.Write(farPos.x); w.Write(farPos.y); w.Write(farPos.z);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeG26bPhase(byte[] pkt, out byte step, out long[] ids, out Vector3 grottoPos, out Vector3 farPos)
        {
            step = 0; ids = new long[0]; grottoPos = Vector3.zero; farPos = Vector3.zero;
            if (pkt == null || pkt.Length < 30 || pkt[0] != G26bPhase) return false;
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

        internal static IEnumerator TestGrotto26bReloadPair(SceneContext scene, bool isHost, bool isResume, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            bool isReloadRound = isResume || (!isHost && Array.IndexOf(Environment.GetCommandLineArgs(), "-srmp-26b-expect-reload") >= 0);
            string round = isReloadRound ? "reload" : "save";
            VerifyG26b(MultiplayerProfile.Isolated && !string.IsNullOrEmpty(MultiplayerProfile.ActiveDirectory),
                role + " isolated profile active: " + MultiplayerProfile.ActiveDirectory);
            VerifyG26b(scene != null && scene.Player != null && scene.GameModel != null && scene.TimeDirector != null,
                role + " scene ready (round=" + round + ")");

            string saveDir = MultiplayerProfile.ActiveDirectory;
            string markerPath = Path.Combine(saveDir, "grotto26b-state.txt");
            string preferredPlotPath = null;
            string preferredPlotId = null;
            Vector3? preferredPlotPos = null;
            List<long> savedIds = new List<long>();
            if (isHost && isResume)
            {
                VerifyG26b(File.Exists(markerPath), "reload marker file exists: " + markerPath);
                string[] lines = File.ReadAllLines(markerPath);
                VerifyG26b(lines.Length >= 2, "reload marker valid lines=" + lines.Length);
                preferredPlotPath = lines[0].Trim();
                foreach (string tok in lines[1].Trim().Split(','))
                    if (!string.IsNullOrEmpty(tok)) savedIds.Add(long.Parse(tok));
                for (int li = 2; li < lines.Length; li++)
                {
                    string ln = lines[li].Trim();
                    if (ln.StartsWith("plotId=")) preferredPlotId = ln.Substring(7);
                    else if (ln.StartsWith("plotPos="))
                    {
                        string[] c = ln.Substring(8).Split(',');
                        if (c.Length == 3)
                            preferredPlotPos = new Vector3(float.Parse(c[0]), float.Parse(c[1]), float.Parse(c[2]));
                    }
                }
                Debug.Log("[GROTTO26B] RELOAD diskBefore=" + SaveDirSummary(saveDir) +
                    " markerPlot=" + preferredPlotPath +
                    " markerPlotId=" + preferredPlotId +
                    " markerIds=[" + string.Join(",", savedIds.ConvertAll(x => x.ToString()).ToArray()) + "]" +
                    " loadedActors=" + scene.GameModel.AllActors().Count);
            }

            LandPlotLocation grottoPlot = FindRealGrottoPlot(scene, preferredPlotPath, preferredPlotPos, preferredPlotId, isHost);
            VerifyG26b(grottoPlot != null, role + " found real Grotto LandPlotLocation");
            string plotPath = GetHierarchyPath(grottoPlot.transform);
            VerifyG26b(plotPath.IndexOf("Grotto", StringComparison.OrdinalIgnoreCase) >= 0,
                role + " plot path confirms Grotto: " + plotPath);
            Region grottoRegion = FindContainingRegion(scene, grottoPlot.transform.position);
            Debug.Log("[GROTTO26B] " + role + " SELECTED plotId=" + grottoPlot.id + " plotPath=" + plotPath +
                " pos=" + grottoPlot.transform.position +
                " " + DescribeRegion(grottoRegion));

            Vector3 grottoPos = grottoPlot.transform.position;
            Vector3 farPos = new Vector3(-25f, 12f, -15f); // >150m away on HOME ranch
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();

            RanchSession test = EcoSession(scene, isHost, send);
            test.session = isResume ? 2612u : 2611u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar guestAv = null;
            GuestRegions guestRegions = new GuestRegions();
            uint[] poseSeq = new uint[] { 0 };
            active = test;

            try
            {
                if (isHost)
                {
                    GuestVacuumActive = false;
                    LandPlot currentPlot = grottoPlot.GetComponentInChildren<LandPlot>(true);
                    if (!isResume)
                    {
                        // Unlock Grotto AccessDoor if present and locked.
                        foreach (AccessDoor door in Resources.FindObjectsOfTypeAll<AccessDoor>())
                        {
                            if (door == null || !door.gameObject.scene.IsValid()) continue;
                            if (door.name.IndexOf("Grotto", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                if (door.CurrState == AccessDoor.State.LOCKED)
                                {
                                    door.CurrState = AccessDoor.State.OPEN;
                                    Debug.Log("[GROTTO26B] HOST unlocked AccessDoor " + door.name + " id=" + door.id);
                                }
                            }
                        }
                        // Build real Corral + high Walls (Round 1 only).
                        if (currentPlot == null || currentPlot.typeId != LandPlot.Id.CORRAL)
                        {
                            GameObject corralPrefab = GameContext.Instance.LookupDirector.GetPlotPrefab(LandPlot.Id.CORRAL);
                            if (corralPrefab != null) currentPlot = grottoPlot.Replace(currentPlot, corralPrefab).GetComponent<LandPlot>();
                        }
                        if (currentPlot != null)
                            currentPlot.AddUpgrade(LandPlot.Upgrade.WALLS);
                        VerifyG26b(currentPlot != null && currentPlot.typeId == LandPlot.Id.CORRAL && currentPlot.HasUpgrade(LandPlot.Upgrade.WALLS),
                            "round-1 Grotto Corral + WALLS enabled");

                        tp.TeleportTo(grottoPos + Vector3.up * 2.5f + Vector3.forward * 6f, RegionRegistry.RegionSetId.HOME, null, false, false);
                        yield return new WaitForSeconds(0.6f);

                        // Spawn 4 clean SABER_ROCK_LARGOs (no E09, no Tarr, no 3rd plort).
                        GameObject largoPrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.SABER_ROCK_LARGO);
                        VerifyG26b(largoPrefab != null, "host resolved SABER_ROCK_LARGO prefab");
                        for (int i = 0; i < 4; i++)
                        {
                            Vector3 sp = grottoPos + new Vector3((i % 2 == 0 ? -1.4f : 1.4f), 1.6f, (i < 2 ? -1.4f : 1.4f));
                            GameObject go = SRBehaviour.InstantiateActor(largoPrefab, RegionRegistry.RegionSetId.HOME, sp, Quaternion.identity);
                            VerifyG26b(go != null, "round-1 spawned SABER_ROCK_LARGO #" + i);
                            savedIds.Add(go.GetComponent<Identifiable>().GetActorId());
                        }
                        yield return new WaitForSeconds(0.5f);
                    }
                    else
                    {
                        // Round 2: STRICTLY NO rebuild, NO unlock, NO spawn!
                        Debug.Log("[GROTTO26B] RELOAD plotCheck type=" + (currentPlot == null ? "null" : currentPlot.typeId.ToString()) +
                            " hasWalls=" + (currentPlot != null && currentPlot.HasUpgrade(LandPlot.Upgrade.WALLS)));
                        VerifyG26b(currentPlot != null && currentPlot.typeId == LandPlot.Id.CORRAL,
                            "reloaded Grotto plot persisted as CORRAL");
                        VerifyG26b(currentPlot.HasUpgrade(LandPlot.Upgrade.WALLS),
                            "reloaded Grotto corral persisted WALLS upgrade");

                        tp.TeleportTo(grottoPos + Vector3.up * 2.5f + Vector3.forward * 6f, RegionRegistry.RegionSetId.HOME, null, false, false);
                        yield return new WaitForSeconds(0.8f);
                    }

                    guestAv = new RemoteAvatar(isResume ? "Guest26bReload" : "Guest26bSave");
                    guestAv.SetNearby(true);
                    guestAv.Apply(new WorldFrame { X = grottoPos.x, Y = grottoPos.y + 2f, Z = grottoPos.z + 6f, Sequence = ++poseSeq[0], Region = 0 }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;
                    test.bags[2UL] = new GuestBag();

                    // Handshake.
                    bool guestReady = false;
                    float nextPing = 0f;
                    float deadline = Time.realtimeSinceStartup + 35f;
                    while (!guestReady)
                    {
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { G26bHostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == G26bGuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[GROTTO26B] host wait guestReady timeout");
                        yield return null;
                    }

                    long[] idArr = savedIds.ToArray();
                    if (!isResume)
                    {
                        // Phase 0: baseline together at Grotto.
                        yield return RunG26bPhase(0, "1_baseline_together", scene, savedIds, idArr, grottoPos, farPos, grottoRegion, test, guestAv, guestRegions, send, socket, poseSeq, true, 4);

                        // Phase 1: BOTH genuinely leave >150m & release GuestRegions; observe real Region hibernation/proxy!
                        tp.TeleportTo(farPos, RegionRegistry.RegionSetId.HOME, null, false, false);
                        guestRegions.Clear();
                        yield return RunG26bPhase(1, "2_both_leave_far", scene, savedIds, idArr, grottoPos, farPos, grottoRegion, test, guestAv, guestRegions, send, socket, poseSeq, false, 0);

                        bool observedUnload = false;
                        float waitStart = Time.realtimeSinceStartup;
                        float nextLog = 0f;
                        while (Time.realtimeSinceStartup - waitStart < 10f)
                        {
                            if (grottoRegion != null && (grottoRegion.Hibernated || grottoRegion.Proxied))
                            {
                                observedUnload = true;
                                break;
                            }
                            if (Time.realtimeSinceStartup >= nextLog)
                            {
                                int im, sp, ic, ac;
                                CheckHostGroup26b(scene, savedIds, grottoPos, grottoRegion, "wait_unload_" + (Time.realtimeSinceStartup - waitStart).ToString("F1") + "s", out im, out sp, out ic, out ac);
                                nextLog = Time.realtimeSinceStartup + 2.0f;
                            }
                            yield return new WaitForSeconds(0.25f);
                        }
                        int uim, usp, uic, uac;
                        CheckHostGroup26b(scene, savedIds, grottoPos, grottoRegion, observedUnload ? "after_REAL_UNLOAD" : "still_resident_after_10s", out uim, out usp, out uic, out uac);
                        Debug.Log("[GROTTO26B] UNLOAD_OBSERVATION observedUnload=" + observedUnload +
                            " elapsed=" + (Time.realtimeSinceStartup - waitStart).ToString("F2") + "s " +
                            DescribeRegion(grottoRegion));
                        VerifyG26b(uim == 4 && usp == 4 && uic == 4, "model retains 4/4 SABER_ROCK_LARGOs while both away");

                        // Phase 2: Sleep until morning while BOTH are far away!
                        double nextDawn = scene.TimeDirector.GetNextDawn();
                        double beforeTime = scene.TimeDirector.WorldTime();
                        LockOnDeath.Instance.LockUntil(nextDawn, 0f);
                        float sw = Time.realtimeSinceStartup + 25f;
                        while (LockOnDeath.Instance.Locked() && Time.realtimeSinceStartup < sw) yield return null;
                        yield return new WaitForSeconds(0.8f);
                        int sim, ssp, sic, sac;
                        CheckHostGroup26b(scene, savedIds, grottoPos, grottoRegion, "after_sleep_while_away", out sim, out ssp, out sic, out sac);
                        Debug.Log("[GROTTO26B] SLEEP_WHILE_AWAY worldTime=" + beforeTime.ToString("F0") + "->" + scene.TimeDirector.WorldTime().ToString("F0"));
                        VerifyG26b(sim == 4 && ssp == 4 && sic == 4, "4/4 SABER_ROCK_LARGOs intact after sleeping while away");

                        // Phase 3: Both return to Grotto!
                        tp.TeleportTo(grottoPos + Vector3.up * 2.5f + Vector3.forward * 6f, RegionRegistry.RegionSetId.HOME, null, false, false);
                        float retWait = Time.realtimeSinceStartup + 5f;
                        while (grottoRegion != null && (grottoRegion.Hibernated || grottoRegion.Proxied) && Time.realtimeSinceStartup < retWait)
                            yield return new WaitForSeconds(0.2f);
                        yield return new WaitForSeconds(0.5f);
                        yield return RunG26bPhase(2, "3_both_return_after_sleep", scene, savedIds, idArr, grottoPos, farPos, grottoRegion, test, guestAv, guestRegions, send, socket, poseSeq, true, 4);

                        // Phase 4: SaveAllNow to isolated disk profile & record exact evidence!
                        bool savedOk = GameContext.Instance.AutoSaveDirector.SaveAllNow();
                        VerifyG26b(savedOk, "AutoSaveDirector.SaveAllNow() returned true");
                        yield return new WaitForSeconds(1.5f);
                        var cont = GameContext.Instance.AutoSaveDirector.GetSaveToContinue();
                        Debug.Log("[GROTTO26B] SAVED slot=" + (cont == null ? "null" : cont.name + "/" + cont.saveName) +
                            " worldTime=" + scene.TimeDirector.WorldTime().ToString("F0") +
                            " files=" + SaveDirSummary(saveDir));
                        File.WriteAllText(markerPath,
                            plotPath + "\n" +
                            string.Join(",", savedIds.ConvertAll(x => x.ToString()).ToArray()) + "\n" +
                            "plotId=" + grottoPlot.id + "\n" +
                            "plotPos=" + grottoPos.x.ToString("R") + "," + grottoPos.y.ToString("R") + "," + grottoPos.z.ToString("R") + "\n" +
                            "worldTime=" + scene.TimeDirector.WorldTime().ToString("F0") + "\n");
                        VerifyG26b(File.Exists(markerPath), "marker written: " + markerPath);
                        send(new byte[] { G26bDone });
                    }
                    else
                    {
                        // Round 2: Cold reload from disk! Verify exact IDs, species, corral bounds & fresh guest2 baseline.
                        int rim, rsp, ric, rac;
                        CheckHostGroup26b(scene, savedIds, grottoPos, grottoRegion, "reload_initial", out rim, out rsp, out ric, out rac);
                        if (rim != 4)
                        {
                            // Log all live SABER_ROCK_LARGOs so we can see if vanilla reassigned IDs on load!
                            List<string> found = new List<string>();
                            foreach (var kv in scene.GameModel.AllActors())
                            {
                                if (kv.Value != null && kv.Value.ident == Identifiable.Id.SABER_ROCK_LARGO)
                                    found.Add(kv.Key + "@" + kv.Value.GetPos());
                            }
                            Debug.Log("[GROTTO26B] RELOAD_ID_MISMATCH liveSaberRocks=" + found.Count + " [" + string.Join("; ", found.ToArray()) + "]");
                        }
                        VerifyG26b(rim == 4, "cold reload preserved all 4/4 actor IDs (got " + rim + ")");
                        VerifyG26b(rsp == 4, "cold reload preserved all 4/4 SABER_ROCK_LARGO species (got " + rsp + ")");
                        VerifyG26b(ric == 4, "cold reload kept all 4/4 inside Grotto corral bounds (got " + ric + ")");
                        VerifyG26b(rac == 4, "cold reload woke all 4/4 actors activeInHierarchy (got " + rac + ")");

                        yield return RunG26bPhase(0, "reload_fresh_guest2", scene, savedIds, idArr, grottoPos, farPos, grottoRegion, test, guestAv, guestRegions, send, socket, poseSeq, true, 4);
                        send(new byte[] { G26bDone });
                    }
                }
                else
                {
                    GuestVacuumActive = true;
                    test.entities.TestHostScene = true;
                    bool hostReady = false;
                    float deadline = Time.realtimeSinceStartup + 35f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == G26bHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[GROTTO26B] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { G26bGuestReady });

                    int expectedPhases = isReloadRound ? 1 : 3;
                    int phasesDone = 0;
                    deadline = Time.realtimeSinceStartup + 95f;
                    while (phasesDone < expectedPhases)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            byte step; long[] ids; Vector3 gp, fp;
                            if (TryDecodeG26bPhase(pkt, out step, out ids, out gp, out fp))
                            {
                                bool isAway = (!isReloadRound && step == 1);
                                Vector3 targetPos = isAway ? fp : gp;
                                tp.TeleportTo(targetPos, RegionRegistry.RegionSetId.HOME, null, false, false);
                                yield return null;
                                send(EncodeG26bPose(scene.Player.transform.position));

                                float snapWait = Time.realtimeSinceStartup + 3.0f;
                                int expected = isAway ? 0 : 4;
                                bool gotSnap = false;
                                string spDetail = "";
                                while (Time.realtimeSinceStartup < snapWait)
                                {
                                    while (socket.Available > 0)
                                    {
                                        IPEndPoint r2 = new IPEndPoint(IPAddress.Any, 0);
                                        byte[] p2;
                                        try { p2 = socket.Receive(ref r2); } catch (SocketException) { break; }
                                        if (p2 != null && p2.Length > 1 && p2[0] == G26bSnap)
                                        {
                                            byte[] raw = new byte[p2.Length - 1];
                                            Buffer.BlockCopy(p2, 1, raw, 0, raw.Length);
                                            EntityFrame ef;
                                            if (EntityFrame.TryDecode(raw, out ef)) { test.entities.Receive(ef, scene); gotSnap = true; }
                                        }
                                    }
                                    if (gotSnap && CountGuestMirrorsWithSpecies(test.entities, ids, Identifiable.Id.SABER_ROCK_LARGO, out spDetail) == expected) break;
                                    yield return null;
                                }
                                int got = CountGuestMirrorsWithSpecies(test.entities, ids, Identifiable.Id.SABER_ROCK_LARGO, out spDetail);
                                Debug.Log("[GROTTO26B] GUEST[" + round + "] phase=" + step +
                                    " mirrorsWithSpecies=" + got + "/" + expected + " [" + spDetail + "]");
                                VerifyG26b(got == expected, "guest " + round + " phase=" + step + " mirror+species count == " + expected + " (got " + got + ")");
                                send(new byte[] { G26bGuestAck, step });
                                send(new byte[] { G26bGuestAck, step });
                                phasesDone++;
                                break;
                            }
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[GROTTO26B] guest timeout phasesDone=" + phasesDone);
                        yield return null;
                    }

                    bool done = false;
                    deadline = Time.realtimeSinceStartup + 35f;
                    while (!done)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == G26bDone) done = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[GROTTO26B] guest wait done timeout");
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

        private static IEnumerator RunG26bPhase(
            byte step,
            string pname,
            SceneContext scene,
            List<long> savedIds,
            long[] idArr,
            Vector3 grottoPos,
            Vector3 farPos,
            Region grottoRegion,
            RanchSession test,
            RemoteAvatar guestAv,
            GuestRegions guestRegions,
            Action<byte[]> send,
            UdpClient socket,
            uint[] poseSeq,
            bool useGuestRegions,
            int expectedActive)
        {
            send(EncodeG26bPhase(step, idArr, grottoPos + Vector3.up * 2f + Vector3.forward * 6f, farPos));
            bool acked = false;
            float poseWait = Time.realtimeSinceStartup + 0.7f;
            while (Time.realtimeSinceStartup < poseWait)
            {
                while (socket.Available > 0)
                {
                    IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    byte[] pkt;
                    try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                    if (pkt != null && pkt.Length == 2 && pkt[0] == G26bGuestAck && pkt[1] == step) { acked = true; continue; }
                    Vector3 gp;
                    if (TryDecodeG26bPose(pkt, out gp))
                        guestAv.Apply(new WorldFrame { X = gp.x, Y = gp.y, Z = gp.z, Sequence = ++poseSeq[0], Region = 0 }, Time.realtimeSinceStartup);
                }
                yield return null;
            }

            if (useGuestRegions)
            {
                guestRegions.Begin(scene);
                guestRegions.Include(scene, guestAv.Position);
                guestRegions.Commit();
            }
            else
            {
                guestRegions.Clear();
            }
            yield return null;

            int im, sp, ic, ac;
            CheckHostGroup26b(scene, savedIds, grottoPos, grottoRegion, pname, out im, out sp, out ic, out ac);
            VerifyG26b(im == 4 && sp == 4 && ic == 4, "host " + pname + " 4/4 SABER_ROCK_LARGO inside corral");
            if (expectedActive == 4)
                VerifyG26b(ac == 4, "host " + pname + " active count == 4 (got " + ac + ")");

            test.entities.BuildSnapshot(scene, test.session, 2UL, guestAv.Position, delegate(byte[] raw)
            {
                byte[] wrap = new byte[raw.Length + 1];
                wrap[0] = G26bSnap;
                Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                send(wrap);
            }, true, guestAv);

            float deadline = Time.realtimeSinceStartup + 25f;
            while (!acked)
            {
                while (socket.Available > 0)
                {
                    IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    byte[] pkt;
                    try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                    if (pkt != null && pkt.Length == 2 && pkt[0] == G26bGuestAck && pkt[1] == step) acked = true;
                }
                if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[GROTTO26B] host wait ACK phase=" + pname);
                yield return null;
            }
        }
    }
}
