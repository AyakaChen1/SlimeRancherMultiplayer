// Batch 26c E09 natural Tarr ecology census probe (3-mode control: solo / together / guestalone).
// Compiled only with -PairTest. Preserves all prior probes untouched.
// Compares:
//   - Natural largo -> 3rd plort -> Tarr transformation (NO direct EatAndTransform call!)
//   - Natural chain predation on nearby TABBY_SLIMEs
//   - Region Hibernated/Proxied observation on both-leave + return
//   - Survival across key day/night window & DestroyAfterTime natural despawn
//   - Actual water spray destruction (TarrSterilizeOnWater.AddLiquid)
//   - Host model vs guest mirror count (detects duplicate mirrors or guest-alone runaway)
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
        private IEnumerator ProbeTarr26c(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            string mode = "solo";
            int mix = Array.IndexOf(args, "-srmp-26c-mode");
            if (mix >= 0 && mix + 1 < args.Length) mode = args[mix + 1].ToLowerInvariant();

            bool isPair = Array.IndexOf(args, "-srmp-pair") >= 0;
            bool isHost = true;
            UdpClient udp = null;
            Action<byte[]> sender = delegate(byte[] b) { };
            if (isPair)
            {
                int ix = Array.IndexOf(args, "-srmp-pair");
                if (ix < 0 || ix + 2 >= args.Length)
                {
                    EndSmoke(false, "[TARR26C] missing -srmp-pair host|guest <port>");
                    yield break;
                }
                isHost = args[ix + 1] == "host";
                int port = int.Parse(args[ix + 2]);
                udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, isHost ? port : port + 1));
                udp.Connect(IPAddress.Loopback, isHost ? port + 1 : port);
                pair = udp;
                source = isHost;
                sender = PairSend;
            }

            IEnumerator checks = RanchSession.TestTarr26cEcology(scene, mode, isPair, isHost, sender, udp);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[TARR26C] " + mode + "-" + (isPair ? (isHost ? "host" : "guest") : "single"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte T26cHostReady = 171;
        private const byte T26cGuestReady = 172;
        private const byte T26cGuestMove = 173;
        private const byte T26cSnap = 174;
        private const byte T26cGuestReport = 175;
        private const byte T26cDone = 176;

        private static void VerifyT26c(bool result, string label)
        {
            if (!result) throw new Exception("[TARR26C] " + label);
            Debug.Log("[TARR26C] OK " + label);
        }

        private static Vector3 FindWildTarrSpot(SceneContext scene, out Region wildRegion, out string spawnerPath)
        {
            wildRegion = null;
            spawnerPath = "fallback";
            // Prefer a real DirectedSlimeSpawner in cellReef_* (Dry Reef outside ranch) on HOME.
            DirectedSlimeSpawner best = null;
            string bestPath = "";
            foreach (DirectedSlimeSpawner sp in Resources.FindObjectsOfTypeAll<DirectedSlimeSpawner>())
            {
                if (sp == null || !sp.gameObject.scene.IsValid()) continue;
                string p = GetHierarchyPath(sp.transform);
                if (p.IndexOf("cellReef_", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    best = sp;
                    bestPath = p;
                    break;
                }
            }
            if (best == null)
            {
                foreach (DirectedSlimeSpawner sp in Resources.FindObjectsOfTypeAll<DirectedSlimeSpawner>())
                {
                    if (sp == null || !sp.gameObject.scene.IsValid()) continue;
                    string p = GetHierarchyPath(sp.transform);
                    if (p.IndexOf("cellRanch_", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        best = sp;
                        bestPath = p;
                        break;
                    }
                }
            }
            Vector3 pos = best != null ? best.transform.position : new Vector3(105f, 15f, 120f);
            spawnerPath = bestPath;
            RaycastHit hit;
            if (Physics.Raycast(pos + Vector3.up * 6f, Vector3.down, out hit, 25f, ~0, QueryTriggerInteraction.Ignore))
                pos = hit.point;
            wildRegion = FindContainingRegion(scene, pos);
            return pos;
        }

        private static void InspectTarrPrefabDefaults()
        {
            GameObject pref = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.TARR_SLIME);
            if (pref == null)
            {
                Debug.Log("[TARR26C] PREFAB slimeTarr=NULL");
                return;
            }
            DestroyAfterTime dat = pref.GetComponent<DestroyAfterTime>();
            TarrSterilizeOnWater wat = pref.GetComponent<TarrSterilizeOnWater>();
            SlimeEat eat = pref.GetComponent<SlimeEat>();
            string life = dat == null ? "null" : dat.lifeTimeHours.ToString("F2");
            string night = "null";
            if (dat != null)
            {
                FieldInfo fn = AccessTools.Field(typeof(DestroyAfterTime), "nightLifeTimeFactor");
                if (fn != null) night = Convert.ToSingle(fn.GetValue(dat)).ToString("F2");
            }
            string wFactor = "null", wHours = "null";
            if (wat != null)
            {
                FieldInfo ff = AccessTools.Field(typeof(TarrSterilizeOnWater), "timeRemainingFactor");
                FieldInfo fh = AccessTools.Field(typeof(TarrSterilizeOnWater), "hoursPerHit");
                if (ff != null) wFactor = Convert.ToSingle(ff.GetValue(wat)).ToString("F2");
                if (fh != null) wHours = Convert.ToSingle(fh.GetValue(wat)).ToString("F2");
            }
            Debug.Log("[TARR26C] VANILLA_DEFAULTS lifeTimeHours=" + life +
                " nightLifeTimeFactor=" + night +
                " waterTimeRemainingFactor=" + wFactor +
                " waterHoursPerHit=" + wHours +
                " hasSlimeEat=" + (eat != null));
        }

        private static List<long> GetHostTarrIds(SceneContext scene, out int activeCount)
        {
            List<long> ids = new List<long>();
            activeCount = 0;
            FieldInfo actorTransform = AccessTools.Field(typeof(ActorModel), "transform");
            foreach (var kv in scene.GameModel.AllActors())
            {
                ActorModel m = kv.Value;
                if (m == null || m.ident != Identifiable.Id.TARR_SLIME) continue;
                ids.Add(kv.Key);
                Transform t = actorTransform == null ? null : actorTransform.GetValue(m) as Transform;
                if (t != null && t.gameObject.activeInHierarchy) activeCount++;
            }
            ids.Sort();
            return ids;
        }

        private static int CountHostSpecies(SceneContext scene, Identifiable.Id target)
        {
            int n = 0;
            foreach (var kv in scene.GameModel.AllActors())
                if (kv.Value != null && kv.Value.ident == target) n++;
            return n;
        }

        private static int CountGuestMirrorsOfSpecies(EntityMirrors gm, Identifiable.Id target, out string idsCsv)
        {
            List<long> found = new List<long>();
            FieldInfo fMirrors = AccessTools.Field(typeof(EntityMirrors), "mirrors");
            IDictionary dict = fMirrors == null ? null : fMirrors.GetValue(gm) as IDictionary;
            if (dict != null)
            {
                foreach (DictionaryEntry de in dict)
                {
                    object mirror = de.Value;
                    FieldInfo fSp = mirror == null ? null : AccessTools.Field(mirror.GetType(), "Species");
                    if (fSp != null && (Identifiable.Id)Convert.ToInt32(fSp.GetValue(mirror)) == target)
                        found.Add(Convert.ToInt64(de.Key));
                }
            }
            found.Sort();
            idsCsv = string.Join(",", found.ConvertAll(x => x.ToString()).ToArray());
            return found.Count;
        }

        private static byte[] EncodeT26cMove(Vector3 pos, bool syncNow, byte seq)
        {
            using (MemoryStream ms = new MemoryStream(16))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(T26cGuestMove);
                w.Write(seq);
                w.Write(syncNow);
                w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeT26cMove(byte[] pkt, out byte seq, out bool syncNow, out Vector3 pos)
        {
            seq = 0; syncNow = false; pos = Vector3.zero;
            if (pkt == null || pkt.Length != 15 || pkt[0] != T26cGuestMove) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                seq = r.ReadByte();
                syncNow = r.ReadBoolean();
                pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            }
            return true;
        }

        private static byte[] EncodeT26cReport(byte seq, int guestTarrCount, string idsCsv)
        {
            using (MemoryStream ms = new MemoryStream(64))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(T26cGuestReport);
                w.Write(seq);
                w.Write(guestTarrCount);
                w.Write(idsCsv ?? "");
                return ms.ToArray();
            }
        }

        private static bool TryDecodeT26cReport(byte[] pkt, out byte seq, out int guestTarrCount, out string idsCsv)
        {
            seq = 0; guestTarrCount = -1; idsCsv = "";
            if (pkt == null || pkt.Length < 6 || pkt[0] != T26cGuestReport) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                seq = r.ReadByte();
                guestTarrCount = r.ReadInt32();
                idsCsv = r.ReadString();
            }
            return true;
        }

        internal static IEnumerator TestTarr26cEcology(SceneContext scene, string mode, bool isPair, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            VerifyT26c(MultiplayerProfile.Isolated, "isolated profile active");
            VerifyT26c(scene != null && scene.Player != null && scene.GameModel != null && scene.TimeDirector != null, "scene ready");

            float origScale = Time.timeScale;
            Region wildRegion;
            string spawnerPath;
            Vector3 wildPos = FindWildTarrSpot(scene, out wildRegion, out spawnerPath);
            Vector3 farPos = new Vector3(54f, 12f, -15f); // ranch home center (>100m from Dry Reef)
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();

            if (isHost)
            {
                InspectTarrPrefabDefaults();
                Debug.Log("[TARR26C] MODE=" + mode + " isPair=" + isPair + " spawnerPath=" + spawnerPath +
                    " wildPos=" + wildPos + " " + DescribeRegion(wildRegion));
            }

            RanchSession test = isPair ? EcoSession(scene, isHost, send) : null;
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar guestAv = null;
            GuestRegions guestRegions = new GuestRegions();
            uint poseSeq = 0;
            byte moveSeq = 0;
            if (isPair)
            {
                test.session = 2621u;
                test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
                active = test;
            }

            try
            {
                if (isHost)
                {
                    if (isPair) GuestVacuumActive = false;
                    // Host stands slightly back on solid ground to reduce uncontrolled player-death interruptions (still logs HP/deaths!).
                    tp.TeleportTo(wildPos + Vector3.up * 2.0f + Vector3.forward * 7.5f, RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return new WaitForSeconds(1.0f);
                    // Re-sample wild region now that it is awake.
                    wildRegion = FindContainingRegion(scene, wildPos);

                    int initTarrActive;
                    List<long> initTarr = GetHostTarrIds(scene, out initTarrActive);
                    int initLargos = CountHostSpecies(scene, Identifiable.Id.PINK_ROCK_LARGO);
                    int initTabbies = CountHostSpecies(scene, Identifiable.Id.TABBY_SLIME);
                    Debug.Log("[TARR26C] INITIAL[" + mode + "] tarr=" + initTarr.Count + " pinkRockLargo=" + initLargos +
                        " tabby=" + initTabbies + " worldTime=" + scene.TimeDirector.WorldTime().ToString("F0") +
                        " " + DescribeRegion(wildRegion));

                    // Pair handshake if needed.
                    if (isPair)
                    {
                        guestAv = new RemoteAvatar("Guest26c");
                        guestAv.SetNearby(true);
                        guestAv.Apply(new WorldFrame { X = wildPos.x, Y = wildPos.y + 1.5f, Z = wildPos.z + 4.5f, Sequence = ++poseSeq, Region = 0 }, Time.realtimeSinceStartup);
                        test.avatars[2UL] = guestAv;
                        test.bags[2UL] = new GuestBag();

                        bool guestReady = false;
                        float nextPing = 0f;
                        float dl = Time.realtimeSinceStartup + 35f;
                        while (!guestReady)
                        {
                            if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { T26cHostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                            while (socket.Available > 0)
                            {
                                IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                                byte[] pkt;
                                try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                                if (pkt != null && pkt.Length == 1 && pkt[0] == T26cGuestReady) guestReady = true;
                            }
                            if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[TARR26C] host wait guestReady timeout");
                            yield return null;
                        }
                        // Position guest at wild spot for BOTH together & guestalone modes.
                        guestRegions.Begin(scene);
                        guestRegions.Include(scene, wildPos);
                        guestRegions.Commit();
                        yield return SyncT26cGuest(scene, test, guestAv, send, socket, wildPos + Vector3.up * 1.5f + Vector3.forward * 4.5f, ++moveSeq, true);
                    }

                    // Spawn repeatable natural-feeding group:
                    //   2 PINK_ROCK_LARGOs + 2 TABBY_SLIMEs + 4 PHOSPHOR_PLORTs (3rd plort -> natural EatAndTransform -> chain reaction!)
                    GameObject largoPref = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_ROCK_LARGO);
                    GameObject tabbyPref = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.TABBY_SLIME);
                    GameObject plortPref = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PHOSPHOR_PLORT);
                    VerifyT26c(largoPref != null && tabbyPref != null && plortPref != null, "resolved natural-feeding prefabs");

                    List<long> seededLargos = new List<long>();
                    List<long> seededTabbies = new List<long>();
                    for (int i = 0; i < 2; i++)
                    {
                        Vector3 sp = wildPos + new Vector3(i == 0 ? -0.9f : 0.9f, 0.8f, 0f);
                        GameObject lg = SRBehaviour.InstantiateActor(largoPref, RegionRegistry.RegionSetId.HOME, sp, Quaternion.identity);
                        seededLargos.Add(lg.GetComponent<Identifiable>().GetActorId());
                    }
                    for (int i = 0; i < 2; i++)
                    {
                        Vector3 sp = wildPos + new Vector3(i == 0 ? -1.4f : 1.4f, 0.7f, 1.4f);
                        GameObject tb = SRBehaviour.InstantiateActor(tabbyPref, RegionRegistry.RegionSetId.HOME, sp, Quaternion.identity);
                        seededTabbies.Add(tb.GetComponent<Identifiable>().GetActorId());
                    }
                    for (int i = 0; i < 4; i++)
                    {
                        Vector3 sp = wildPos + new Vector3((i < 2 ? -0.9f : 0.9f) + (i % 2 == 0 ? -0.25f : 0.25f), 1.1f, 0.1f);
                        SRBehaviour.InstantiateActor(plortPref, RegionRegistry.RegionSetId.HOME, sp, Quaternion.identity);
                    }
                    Debug.Log("[TARR26C] SEEDED[" + mode + "] largos=[" + string.Join(",", seededLargos.ConvertAll(x => x.ToString()).ToArray()) +
                        "] tabbies=[" + string.Join(",", seededTabbies.ConvertAll(x => x.ToString()).ToArray()) + "] phosphorPlorts=4");

                    // In guestalone mode, host leaves far away right after seeding while guest stays and GuestRegions keeps region awake!
                    if (isPair && mode == "guestalone")
                    {
                        tp.TeleportTo(farPos, RegionRegistry.RegionSetId.HOME, null, false, false);
                        yield return new WaitForSeconds(0.5f);
                        Debug.Log("[TARR26C] HOST_LEFT_FAR[" + mode + "] hostPos=" + scene.Player.transform.position + " " + DescribeRegion(wildRegion));
                    }

                    // Window A: Natural feeding & chain reaction (accelerated timeScale=3f keeping full physics frames!).
                    Time.timeScale = 3f;
                    HashSet<long> seenTarrIds = new HashSet<long>(initTarr);
                    HashSet<long> currentPrev = new HashSet<long>(initTarr);
                    int peakTarr = initTarr.Count;
                    int totalNewTarr = 0;
                    int totalRemovedTarr = 0;
                    string firstTransformNote = "none";

                    float windowStart = Time.realtimeSinceStartup;
                    int ticks = 8; // 8 * 2.0s real (~16s wall, ~48s sim time)
                    for (int k = 0; k < ticks; k++)
                    {
                        yield return new WaitForSeconds(2.0f);
                        int act;
                        List<long> nowIds = GetHostTarrIds(scene, out act);
                        HashSet<long> nowSet = new HashSet<long>(nowIds);
                        List<long> added = new List<long>();
                        List<long> gone = new List<long>();
                        foreach (long id in nowIds)
                            if (!currentPrev.Contains(id)) { added.Add(id); seenTarrIds.Add(id); totalNewTarr++; }
                        foreach (long id in currentPrev)
                            if (!nowSet.Contains(id)) { gone.Add(id); totalRemovedTarr++; }
                        currentPrev = nowSet;
                        if (nowIds.Count > peakTarr) peakTarr = nowIds.Count;
                        if (firstTransformNote == "none" && added.Count > 0)
                        {
                            int aliveSeededLargos = 0;
                            foreach (long lid in seededLargos) if (scene.GameModel.AllActors().ContainsKey(lid)) aliveSeededLargos++;
                            firstTransformNote = "t=" + (Time.realtimeSinceStartup - windowStart).ToString("F1") + "s newIds=[" +
                                string.Join(",", added.ConvertAll(x => x.ToString()).ToArray()) +
                                "] remainingSeededLargos=" + aliveSeededLargos + "/2";
                        }

                        int guestMirrors = -1;
                        string guestCsv = "";
                        if (isPair)
                        {
                            guestRegions.Begin(scene);
                            guestRegions.Include(scene, wildPos);
                            guestRegions.Commit();
                            string rep = "";
                            yield return SyncT26cGuest(scene, test, guestAv, send, socket, wildPos + Vector3.up * 1.5f + Vector3.forward * 4.5f, ++moveSeq, true, delegate(int c, string csv) { guestMirrors = c; guestCsv = csv; rep = csv; });
                        }

                        Debug.Log("[TARR26C] SAMPLE[" + mode + "] k=" + k +
                            " worldTime=" + scene.TimeDirector.WorldTime().ToString("F0") +
                            " dayFrac=" + scene.TimeDirector.CurrDayFraction().ToString("F2") +
                            " hostTarr=" + nowIds.Count + "(act=" + act + ")" +
                            " added=[" + string.Join(",", added.ConvertAll(x => x.ToString()).ToArray()) + "]" +
                            " gone=[" + string.Join(",", gone.ConvertAll(x => x.ToString()).ToArray()) + "]" +
                            (isPair ? " guestTarr=" + guestMirrors + "([" + guestCsv + "])" : "") +
                            " " + DescribeRegion(wildRegion));
                    }
                    Time.timeScale = origScale;

                    // Window B: Both leave & release GuestRegions -> observe unload/hibernation -> return!
                    tp.TeleportTo(farPos, RegionRegistry.RegionSetId.HOME, null, false, false);
                    if (isPair)
                    {
                        guestRegions.Clear();
                        yield return SyncT26cGuest(scene, test, guestAv, send, socket, farPos, ++moveSeq, true);
                    }
                    float unWait = Time.realtimeSinceStartup + 5f;
                    while (wildRegion != null && !(wildRegion.Hibernated || wildRegion.Proxied) && Time.realtimeSinceStartup < unWait)
                        yield return new WaitForSeconds(0.25f);
                    int awayAct;
                    List<long> awayIds = GetHostTarrIds(scene, out awayAct);
                    Debug.Log("[TARR26C] BOTH_AWAY[" + mode + "] hostTarr=" + awayIds.Count + "(act=" + awayAct + ") " + DescribeRegion(wildRegion));

                    // Window C: Hibernated 24h clock jump + return wake check (NOT claimed as 24h active observation!).
                    double tBefore = scene.TimeDirector.WorldTime();
                    double target = tBefore + 60.0 * 60.0 * 24.0; // +24 in-game hours (exceeds vanilla Tarr lifetime!)
                    scene.TimeDirector.FastForwardTo(target);
                    float ffDeadline = Time.realtimeSinceStartup + 25f;
                    while (scene.TimeDirector.WorldTime() < target && Time.realtimeSinceStartup < ffDeadline)
                        yield return null;
                    double tAfter = scene.TimeDirector.WorldTime();
                    double deltaHours = (tAfter - tBefore) / 3600.0;
                    int postDayAct;
                    List<long> postDayIds = GetHostTarrIds(scene, out postDayAct);
                    Debug.Log("[TARR26C] AFTER_24H_HIBERNATED_JUMP[" + mode + "] worldTime=" + tBefore.ToString("F0") + "->" + tAfter.ToString("F0") +
                        " deltaHours=" + deltaHours.ToString("F2") +
                        " hostTarr=" + postDayIds.Count + "(act=" + postDayAct + ") " + DescribeRegion(wildRegion));
                    VerifyT26c(tAfter >= target, "clock reached +24h target (" + deltaHours.ToString("F2") + "h)");

                    // Return to wild spot and wake region.
                    tp.TeleportTo(wildPos + Vector3.up * 2.0f + Vector3.forward * 7.5f, RegionRegistry.RegionSetId.HOME, null, false, false);
                    if (isPair)
                    {
                        guestRegions.Begin(scene);
                        guestRegions.Include(scene, wildPos);
                        guestRegions.Commit();
                    }
                    float wakeDl = Time.realtimeSinceStartup + 5f;
                    while (wildRegion != null && (wildRegion.Hibernated || wildRegion.Proxied) && Time.realtimeSinceStartup < wakeDl)
                        yield return new WaitForSeconds(0.2f);
                    yield return new WaitForSeconds(0.8f);
                    int retAct;
                    List<long> retIds = GetHostTarrIds(scene, out retAct);
                    Debug.Log("[TARR26C] RETURN[" + mode + "] hostTarr=" + retIds.Count + "(act=" + retAct + ") " + DescribeRegion(wildRegion));
                    VerifyT26c(retIds.Count == 0, "expired Tarr cleared after return wake (got " + retIds.Count + ")");

                    // Window D: Actual water destruction test (TarrSterilizeOnWater.AddLiquid) after real Start() init!
                    GameObject tarrPref = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.TARR_SLIME);
                    GameObject waterTarr = SRBehaviour.InstantiateActor(tarrPref, RegionRegistry.RegionSetId.HOME, wildPos + Vector3.up * 0.9f, Quaternion.identity);
                    VerifyT26c(waterTarr != null, "spawned water-kill test Tarr");
                    // Ensure Unity Start() has initialized TarrSterilizeOnWater.destroyer/flashRenderers before AddLiquid!
                    yield return null;
                    yield return new WaitForSeconds(0.35f);
                    long wtId = waterTarr.GetComponent<Identifiable>().GetActorId();
                    TarrSterilizeOnWater ster = waterTarr.GetComponent<TarrSterilizeOnWater>();
                    int hits = 0;
                    int preWaterCount, postWaterAct;
                    List<long> preW = GetHostTarrIds(scene, out preWaterCount);
                    if (isPair)
                        yield return SyncT26cGuest(scene, test, guestAv, send, socket, wildPos + Vector3.up * 1.5f + Vector3.forward * 4.5f, ++moveSeq, true);
                    while (waterTarr != null && hits < 15)
                    {
                        hits++;
                        if (ster != null) ster.AddLiquid(Identifiable.Id.WATER_LIQUID, 1f);
                        yield return new WaitForSeconds(0.15f);
                    }
                    yield return new WaitForSeconds(0.6f);
                    List<long> postW = GetHostTarrIds(scene, out postWaterAct);
                    int guestAfterWater = -1;
                    if (isPair)
                        yield return SyncT26cGuest(scene, test, guestAv, send, socket, wildPos + Vector3.up * 1.5f + Vector3.forward * 4.5f, ++moveSeq, true, delegate(int c, string csv) { guestAfterWater = c; });
                    Debug.Log("[TARR26C] WATER_KILL[" + mode + "] wtId=" + wtId + " hits=" + hits +
                        " destroyed=" + (waterTarr == null) +
                        " hostTarr=" + preW.Count + "->" + postW.Count +
                        (isPair ? " guestAfterWater=" + guestAfterWater : ""));
                    VerifyT26c(waterTarr == null && postW.Count == preW.Count - 1,
                        "water spray destroyed Tarr cleanly (" + preW.Count + "->" + postW.Count + ", hits=" + hits + ")");
                    if (isPair)
                        VerifyT26c(guestAfterWater == postW.Count,
                            "guest mirror count matches host after water kill (" + guestAfterWater + "==" + postW.Count + ")");

                    // Hard ecological assertions (don't force solo/together/guestalone counts equal!).
                    VerifyT26c(totalNewTarr >= 1, "at least 1 natural Tarr transformation occurred (got " + totalNewTarr + ")");
                    if (isPair)
                    {
                        FieldInfo fEcoSeq = AccessTools.Field(typeof(RanchSession), "ecologySequence");
                        uint ecoSeq = fEcoSeq == null ? 0u : Convert.ToUInt32(fEcoSeq.GetValue(test));
                        Debug.Log("[TARR26C] ECOLOGY_HOOK[" + mode + "] ecologySequence=" + ecoSeq);
                        VerifyT26c(ecoSeq >= 1, "host AfterHostSlimeTransform fired at least once (ecologySequence=" + ecoSeq + ")");
                    }

                    Debug.Log("[TARR26C] SUMMARY[" + mode + "] init=" + initTarr.Count +
                        " firstTransform=[" + firstTransformNote + "]" +
                        " peak=" + peakTarr +
                        " totalNew=" + totalNewTarr +
                        " totalRemoved=" + totalRemovedTarr +
                        " seenDistinct=" + seenTarrIds.Count +
                        " after24h=" + postDayIds.Count +
                        " returned=" + retIds.Count +
                        " waterKilled=" + (waterTarr == null) + "(hits=" + hits + ")");

                    if (isPair) send(new byte[] { T26cDone });
                }
                else
                {
                    GuestVacuumActive = true;
                    test.entities.TestHostScene = true;
                    bool hostReady = false;
                    float dl = Time.realtimeSinceStartup + 35f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == T26cHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[TARR26C] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { T26cGuestReady });

                    bool done = false;
                    dl = Time.realtimeSinceStartup + 140f;
                    while (!done)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == T26cDone) { done = true; break; }
                            byte seq; bool syncNow; Vector3 gp;
                            if (TryDecodeT26cMove(pkt, out seq, out syncNow, out gp))
                            {
                                tp.TeleportTo(gp, RegionRegistry.RegionSetId.HOME, null, false, false);
                                yield return null;
                                // Also receive snapshot immediately if queued.
                                float sw = Time.realtimeSinceStartup + 0.8f;
                                while (Time.realtimeSinceStartup < sw)
                                {
                                    bool gotSnap = false;
                                    while (socket.Available > 0)
                                    {
                                        IPEndPoint r2 = new IPEndPoint(IPAddress.Any, 0);
                                        byte[] p2;
                                        try { p2 = socket.Receive(ref r2); } catch (SocketException) { break; }
                                        if (p2 != null && p2.Length == 1 && p2[0] == T26cDone) { done = true; break; }
                                        if (p2 != null && p2.Length > 1 && p2[0] == T26cSnap)
                                        {
                                            byte[] raw = new byte[p2.Length - 1];
                                            Buffer.BlockCopy(p2, 1, raw, 0, raw.Length);
                                            EntityFrame ef;
                                            if (EntityFrame.TryDecode(raw, out ef)) { test.entities.Receive(ef, scene); gotSnap = true; }
                                        }
                                    }
                                    if (gotSnap || done) break;
                                    yield return null;
                                }
                                string csv;
                                int cnt = CountGuestMirrorsOfSpecies(test.entities, Identifiable.Id.TARR_SLIME, out csv);
                                send(EncodeT26cReport(seq, cnt, csv));
                            }
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[TARR26C] guest timeout waiting done");
                        yield return null;
                    }
                    test.entities.Clear(true);
                }
            }
            finally
            {
                Time.timeScale = origScale;
                guestRegions.Clear();
                if (guestAv != null) guestAv.Remove();
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }

        private static IEnumerator SyncT26cGuest(
            SceneContext scene,
            RanchSession test,
            RemoteAvatar guestAv,
            Action<byte[]> send,
            UdpClient socket,
            Vector3 guestTargetPos,
            byte seq,
            bool sendSnapshot,
            Action<int, string> onReport = null)
        {
            guestAv.Apply(new WorldFrame { X = guestTargetPos.x, Y = guestTargetPos.y, Z = guestTargetPos.z, Sequence = seq, Region = 0 }, Time.realtimeSinceStartup);
            send(EncodeT26cMove(guestTargetPos, sendSnapshot, seq));
            yield return new WaitForSeconds(0.1f);
            if (sendSnapshot)
            {
                test.entities.BuildSnapshot(scene, test.session, 2UL, guestTargetPos, delegate(byte[] raw)
                {
                    byte[] wrap = new byte[raw.Length + 1];
                    wrap[0] = T26cSnap;
                    Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                    send(wrap);
                }, true, guestAv);
            }
            float dl = Time.realtimeSinceStartup + 2.5f;
            while (Time.realtimeSinceStartup < dl)
            {
                while (socket.Available > 0)
                {
                    IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                    byte[] pkt;
                    try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                    byte rseq; int cnt; string csv;
                    if (TryDecodeT26cReport(pkt, out rseq, out cnt, out csv) && rseq == seq)
                    {
                        if (onReport != null) onReport(cnt, csv);
                        yield break;
                    }
                }
                yield return null;
            }
        }
    }
}
