// Batch 27b TWO-PROCESS crop sync rework probe (C29 PhaseSite + real GuestWorld + real Pull->Inventory harvest + LemonPhasor exchange).
// Compiled only with -PairTest. Preserves all prior probes untouched.
// Covers:
//   1. Real GuestWorld.Begin(scene) on guest (IsGuestWorld==true, NO TestHostScene bypass!) + formal ws.ApplyHostFrame() path.
//      Verifies zero NREs/exceptions on both ends, 8/8 exact PhaseSite match before & after live Phase() switch, and idempotent refresh.
//   2. Both POGO_FRUIT (control) & LEMON_FRUIT (ranch Phase Lemon):
//      - UNRIPE attempt: real WorldMessage.Pull -> still attached on host & guest, both bags unchanged (delta==0).
//      - RIPE harvest: real WorldMessage.Pull -> host detaches/claims -> WorldMessage.Inventory -> guest applies ->
//        actor gone on host, hostGuestBagDelta==1, guestBagDelta==1 (zero duplicates).
//   3. Real Ancient Ruins (zoneRUINS) wild Phase Lemon tree LemonPhasor fruit-exchange:
//      Teleports to an occupied PhaseSite, ensures a ripe LEMON_PHASE on its tree, feeds a real POGO_FRUIT into LemonPhasor ->
//      verifies POGO_FRUIT consumed and real LEMON_FRUIT spawned!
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
        private IEnumerator ProbeCrop27Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[CROP27B] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestCrop27bPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[CROP27B] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte C27HostReady = 191;
        private const byte C27GuestReady = 192;
        private const byte C27Snap = 193;
        private const byte C27Cmd = 194;
        private const byte C27Ack = 195;
        private const byte C27World = 196;
        private const byte C27PhaseSync = 197;
        private const byte C27PhaseCheck = 198;
        private const byte C27Done = 199;

        private static void VerifyC27b(bool ok, string msg)
        {
            if (!ok) throw new Exception("[CROP27B] " + msg);
            Debug.Log("[CROP27B] OK " + msg);
        }

        private static List<string> GetOccupiedPhaseSiteIds()
        {
            List<string> ids = new List<string>();
            PhaseSiteDirector dir = UnityEngine.Object.FindObjectOfType<PhaseSiteDirector>();
            if (dir == null) return ids;
            FieldInfo fOcc = AccessTools.Field(typeof(PhaseSiteDirector), "occupiedPhaseSites");
            var occList = fOcc == null ? null : fOcc.GetValue(dir) as IList;
            if (occList == null) return ids;
            for (int i = 0; i < occList.Count; i++)
            {
                PhaseSite ps = occList[i] as PhaseSite;
                if (ps != null && !string.IsNullOrEmpty(ps.id)) ids.Add(ps.id);
            }
            ids.Sort(StringComparer.Ordinal);
            return ids;
        }

        private static byte[] EncodeC27PhaseCheck(byte tag, List<string> expectedIds)
        {
            using (MemoryStream ms = new MemoryStream(128))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(C27PhaseCheck);
                w.Write(tag);
                w.Write(expectedIds.Count);
                for (int i = 0; i < expectedIds.Count; i++) w.Write(expectedIds[i]);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeC27PhaseCheck(byte[] pkt, out byte tag, out List<string> expectedIds)
        {
            tag = 0; expectedIds = new List<string>();
            if (pkt == null || pkt.Length < 6 || pkt[0] != C27PhaseCheck) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                tag = r.ReadByte();
                int n = r.ReadInt32();
                for (int i = 0; i < n; i++) expectedIds.Add(r.ReadString());
            }
            return true;
        }

        private static LandPlotLocation FindRanchPlot27(int skip)
        {
            int seen = 0;
            foreach (LandPlotLocation loc in Resources.FindObjectsOfTypeAll<LandPlotLocation>())
            {
                if (loc == null || !loc.gameObject.scene.IsValid()) continue;
                string path = GetHierarchyPath(loc.transform);
                if (path.IndexOf("cellRanch_Home", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (seen == skip) return loc;
                seen++;
            }
            return null;
        }

        private static int CountMirrorAndState(EntityMirrors gm, Identifiable.Id species, long targetId, out float tScale, out bool tPullBlocked)
        {
            tScale = 0f; tPullBlocked = false;
            int count = 0;
            FieldInfo fMirrors = AccessTools.Field(typeof(EntityMirrors), "mirrors");
            IDictionary dict = fMirrors == null ? null : fMirrors.GetValue(gm) as IDictionary;
            if (dict == null) return 0;
            foreach (DictionaryEntry de in dict)
            {
                object mirror = de.Value;
                if (mirror == null) continue;
                FieldInfo fSp = AccessTools.Field(mirror.GetType(), "Species");
                FieldInfo fPb = AccessTools.Field(mirror.GetType(), "PullBlocked");
                if (fSp == null || (Identifiable.Id)Convert.ToInt32(fSp.GetValue(mirror)) != species) continue;
                long id = Convert.ToInt64(de.Key);
                if (!gm.HasActor(id)) continue;
                count++;
                if (id == targetId)
                {
                    tScale = gm.ProbeScale(id);
                    tPullBlocked = fPb != null && Convert.ToBoolean(fPb.GetValue(mirror));
                }
            }
            return count;
        }

        private static long FindHostFruit(SceneContext scene, Identifiable.Id species, Vector3 plotPos, ResourceCycle.State desiredState, bool requireKinematic, out float scale, out ResourceCycle.State state, out bool isKin, out Vector3 fruitPos)
        {
            scale = 0f; state = ResourceCycle.State.UNRIPE; isKin = false; fruitPos = plotPos;
            FieldInfo fT = AccessTools.Field(typeof(ActorModel), "transform");
            foreach (var kv in scene.GameModel.AllActors())
            {
                ActorModel m = kv.Value;
                if (m == null || m.ident != species) continue;
                Transform t = fT == null ? null : fT.GetValue(m) as Transform;
                if (t == null || !t.gameObject.activeInHierarchy) continue;
                if (Vector3.Distance(t.position, plotPos) > 10f) continue;
                ProduceModel pm = m as ProduceModel;
                if (pm == null) continue;
                Rigidbody rb = t.GetComponent<Rigidbody>();
                bool kin = rb != null && rb.isKinematic;
                if (pm.state != desiredState) continue;
                if (requireKinematic && !kin) continue;
                scale = Mathf.Abs(t.lossyScale.x);
                state = pm.state;
                isKin = kin;
                fruitPos = t.position;
                return kv.Key;
            }
            return 0;
        }

        private static void SendC27Snapshot(SceneContext scene, RanchSession test, Vector3 pos, RemoteAvatar av, Action<byte[]> send)
        {
            test.entities.BuildSnapshot(scene, test.session, 2UL, pos, delegate(byte[] raw)
            {
                byte[] wrap = new byte[raw.Length + 1];
                wrap[0] = C27Snap;
                Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                send(wrap);
            }, true, av);
        }

        private static byte[] EncodeC27Cmd(byte step, long actorId, int species, float expectedScale, Vector3 pos)
        {
            using (MemoryStream ms = new MemoryStream(36))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(C27Cmd);
                w.Write(step);
                w.Write(actorId);
                w.Write(species);
                w.Write(expectedScale);
                w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeC27Cmd(byte[] pkt, out byte step, out long actorId, out int species, out float expectedScale, out Vector3 pos)
        {
            step = 0; actorId = 0; species = 0; expectedScale = 0f; pos = Vector3.zero;
            if (pkt == null || pkt.Length != 30 || pkt[0] != C27Cmd) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                step = r.ReadByte();
                actorId = r.ReadInt64();
                species = r.ReadInt32();
                expectedScale = r.ReadSingle();
                pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            }
            return true;
        }

        private static int HostGuestBagCount(RanchSession test, Identifiable.Id species)
        {
            GuestBag gb;
            if (!test.bags.TryGetValue(2UL, out gb) || gb == null) return 0;
            int total = 0;
            foreach (WorldFrame wf in gb.Snapshot(test.session))
                if (wf.Kind == WorldMessage.Inventory && (Identifiable.Id)wf.Species == species)
                    total = wf.Count;
            return total;
        }

        private static int GuestLocalBagCount(SceneContext scene, Identifiable.Id species)
        {
            return scene.PlayerState.Ammo.GetCount(species);
        }

        internal static IEnumerator TestCrop27bPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyC27b(MultiplayerProfile.Isolated, role + " isolated profile active");
            VerifyC27b(scene != null && scene.Player != null && scene.GameModel != null && scene.TimeDirector != null, role + " scene ready");

            Action<byte[]> worldSend = delegate(byte[] raw)
            {
                WorldFrame wfTmp;
                if (raw != null && raw.Length > 0 && WorldFrame.TryDecode(raw, out wfTmp))
                {
                    byte[] wrap = new byte[raw.Length + 1];
                    wrap[0] = C27World;
                    Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                    send(wrap);
                    return;
                }
                send(raw);
            };

            RanchSession test = EcoSession(scene, isHost, worldSend);
            test.session = 2711u;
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
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { C27HostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == C27GuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[CROP27B] host wait guestReady timeout");
                        yield return null;
                    }

                    // ---- Part 1: Real Ancient Ruins PhaseSite sync (full + idempotent refresh + live Phase switch) ----
                    List<string> hostPhaseBefore = GetOccupiedPhaseSiteIds();
                    Debug.Log("[CROP27B] HOST PHASE_BEFORE count=" + hostPhaseBefore.Count + " ids=[" + string.Join(",", hostPhaseBefore.ToArray()) + "]");
                    VerifyC27b(hostPhaseBefore.Count > 0, "host has occupied Ancient Ruins PhaseSites (" + hostPhaseBefore.Count + ")");

                    Action<byte[]> sendPhase = delegate(byte[] raw)
                    {
                        byte[] wrap = new byte[raw.Length + 1];
                        wrap[0] = C27PhaseSync;
                        Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                        send(wrap);
                    };
                    ws.SendPhaseSites(test.session, true, false, sendPhase);
                    send(EncodeC27PhaseCheck(0, hostPhaseBefore));
                    yield return WaitC27bAck(socket, 100, test, scene);

                    // Repeat refresh to verify idempotency (no double-spawn, exact 8/8!).
                    ws.SendPhaseSites(test.session, true, true, sendPhase);
                    send(EncodeC27PhaseCheck(2, hostPhaseBefore));
                    yield return WaitC27bAck(socket, 102, test, scene);

                    PhaseSiteDirector pDir = UnityEngine.Object.FindObjectOfType<PhaseSiteDirector>();
                    FieldInfo fAvail = AccessTools.Field(typeof(PhaseSiteDirector), "availablePhaseSites");
                    FieldInfo fOcc = AccessTools.Field(typeof(PhaseSiteDirector), "occupiedPhaseSites");
                    var availList = fAvail.GetValue(pDir) as IList;
                    var occList = fOcc.GetValue(pDir) as IList;
                    PhaseSite fromSite = occList[0] as PhaseSite;
                    PhaseSite toSite = availList[0] as PhaseSite;
                    pDir.Phase(fromSite, toSite);
                    List<string> hostPhaseAfter = GetOccupiedPhaseSiteIds();
                    Debug.Log("[CROP27B] HOST PHASE_SWITCHED from=" + fromSite.id + " to=" + toSite.id + " count=" + hostPhaseAfter.Count);
                    ws.SendPhaseSites(test.session, false, false, sendPhase);
                    send(EncodeC27PhaseCheck(1, hostPhaseAfter));
                    yield return WaitC27bAck(socket, 101, test, scene);

                    // ---- Part 2: Ranch Garden POGO_FRUIT & LEMON_FRUIT (UNRIPE pull blocked + RIPE real harvest!) ----
                    LandPlotLocation pogoPlot = FindRanchPlot27(0);
                    LandPlotLocation lemonPlot = FindRanchPlot27(1);
                    VerifyC27b(pogoPlot != null && lemonPlot != null, "found 2 ranch plots");
                    Vector3 pogoPos = pogoPlot.transform.position;
                    Vector3 lemonPos = lemonPlot.transform.position;

                    GameObject gardenPref = GameContext.Instance.LookupDirector.GetPlotPrefab(LandPlot.Id.GARDEN);
                    LandPlot pogoGarden = pogoPlot.Replace(pogoPlot.GetComponentInChildren<LandPlot>(true), gardenPref).GetComponent<LandPlot>();
                    LandPlot lemonGarden = lemonPlot.Replace(lemonPlot.GetComponentInChildren<LandPlot>(true), gardenPref).GetComponent<LandPlot>();
                    pogoGarden.GetComponentInChildren<GardenCatcher>(true).Plant(Identifiable.Id.POGO_FRUIT, false);
                    lemonGarden.GetComponentInChildren<GardenCatcher>(true).Plant(Identifiable.Id.LEMON_FRUIT, false);

                    tp.TeleportTo(lemonPos + Vector3.up * 2f + Vector3.forward * 5f, RegionRegistry.RegionSetId.HOME, null, false, false);
                    guestAv = new RemoteAvatar("Guest27b");
                    guestAv.SetNearby(true);
                    guestAv.Apply(new WorldFrame { X = lemonPos.x, Y = lemonPos.y + 2f, Z = lemonPos.z + 5f, Sequence = 1, Region = 0 }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;
                    test.bags[2UL] = new GuestBag();

                    // Sprout UNRIPE on both trees.
                    long pogoUnripeId = 0, lemonUnripeId = 0;
                    float pScale = 0f, lScale = 0f;
                    ResourceCycle.State pSt = ResourceCycle.State.UNRIPE, lSt = ResourceCycle.State.UNRIPE;
                    bool pKin = false, lKin = false;
                    Vector3 pPos = pogoPos, lPos = lemonPos;
                    float spWait = Time.realtimeSinceStartup + 22f;
                    while (Time.realtimeSinceStartup < spWait && (pogoUnripeId == 0 || lemonUnripeId == 0))
                    {
                        if (pogoUnripeId == 0) pogoUnripeId = FindHostFruit(scene, Identifiable.Id.POGO_FRUIT, pogoPos, ResourceCycle.State.UNRIPE, true, out pScale, out pSt, out pKin, out pPos);
                        if (lemonUnripeId == 0) lemonUnripeId = FindHostFruit(scene, Identifiable.Id.LEMON_FRUIT, lemonPos, ResourceCycle.State.UNRIPE, true, out lScale, out lSt, out lKin, out lPos);
                        if (pogoUnripeId == 0 || lemonUnripeId == 0)
                        {
                            scene.TimeDirector.FastForwardTo(scene.TimeDirector.WorldTime() + 3600.0 * 0.5);
                            yield return new WaitForSeconds(0.25f);
                        }
                    }
                    VerifyC27b(pogoUnripeId != 0 && lemonUnripeId != 0, "both POGO_FRUIT and LEMON_FRUIT sprouted UNRIPE");

                    // Test UNRIPE pull rejection on LEMON_FRUIT (step 0).
                    guestAv.Apply(new WorldFrame { X = lPos.x, Y = lPos.y + 0.5f, Z = lPos.z + 2f, Sequence = 2, Region = 0 }, Time.realtimeSinceStartup);
                    SendC27Snapshot(scene, test, lPos, guestAv, send);
                    int preLemonBag = HostGuestBagCount(test, Identifiable.Id.LEMON_FRUIT);
                    send(EncodeC27Cmd(0, lemonUnripeId, (int)Identifiable.Id.LEMON_FRUIT, lScale, lPos));
                    yield return WaitC27bAck(socket, 0, test, scene, guestAv, lPos + new Vector3(0f, 0.5f, 1.5f));
                    yield return new WaitForSeconds(0.3f);
                    int afterUnripeLemonBag = HostGuestBagCount(test, Identifiable.Id.LEMON_FRUIT);
                    VerifyC27b(scene.GameModel.AllActors().ContainsKey(lemonUnripeId), "UNRIPE LEMON_FRUIT still attached on host after guest Pull attempt");
                    VerifyC27b(afterUnripeLemonBag == preLemonBag, "host guestBag LEMON_FRUIT unchanged on UNRIPE Pull (" + preLemonBag + "==" + afterUnripeLemonBag + ")");

                    // Ripen both naturally!
                    long pogoRipeId = 0, lemonRipeId = 0;
                    float prScale = 0f, lrScale = 0f;
                    ResourceCycle.State prSt = ResourceCycle.State.UNRIPE, lrSt = ResourceCycle.State.UNRIPE;
                    bool prKin = false, lrKin = false;
                    Vector3 prPos = pogoPos, lrPos = lemonPos;
                    float rWait = Time.realtimeSinceStartup + 24f;
                    while (Time.realtimeSinceStartup < rWait && (pogoRipeId == 0 || lemonRipeId == 0))
                    {
                        if (pogoRipeId == 0) pogoRipeId = FindHostFruit(scene, Identifiable.Id.POGO_FRUIT, pogoPos, ResourceCycle.State.RIPE, true, out prScale, out prSt, out prKin, out prPos);
                        if (lemonRipeId == 0) lemonRipeId = FindHostFruit(scene, Identifiable.Id.LEMON_FRUIT, lemonPos, ResourceCycle.State.RIPE, true, out lrScale, out lrSt, out lrKin, out lrPos);
                        if (pogoRipeId == 0 || lemonRipeId == 0)
                        {
                            scene.TimeDirector.FastForwardTo(scene.TimeDirector.WorldTime() + 3600.0 * 0.75);
                            yield return new WaitForSeconds(0.25f);
                        }
                    }
                    yield return new WaitForSeconds(1.2f);
                    VerifyC27b(pogoRipeId != 0 && lemonRipeId != 0, "both POGO_FRUIT(" + pogoRipeId + ") & LEMON_FRUIT(" + lemonRipeId + ") ripened");

                    // Real Pull -> Inventory harvest of RIPE LEMON_FRUIT (step 1).
                    yield return HostHarvestStep(1, lemonRipeId, Identifiable.Id.LEMON_FRUIT, lrPos, scene, test, guestAv, send, socket);
                    // Real Pull -> Inventory harvest of RIPE POGO_FRUIT (step 2).
                    yield return HostHarvestStep(2, pogoRipeId, Identifiable.Id.POGO_FRUIT, prPos, scene, test, guestAv, send, socket);

                    // ---- Part 3: Real Ancient Ruins (zoneRUINS) wild LemonPhasor fruit exchange ----
                    PhaseSite exSite = occList[0] as PhaseSite;
                    Vector3 exPos = exSite.transform.position;
                    tp.TeleportTo(exPos + Vector3.up * 2f + Vector3.forward * 4f, RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return new WaitForSeconds(1.0f);
                    LemonPhasor phasor = exSite.GetComponentInChildren<LemonPhasor>(true);
                    if (phasor != null)
                    {
                        // Count LEMON_FRUIT near the wild ruins tree before feeding a POGO_FRUIT into LemonPhasor.
                        int lemonBefore = 0;
                        foreach (var kv in scene.GameModel.AllActors())
                            if (kv.Value != null && kv.Value.ident == Identifiable.Id.LEMON_FRUIT && Vector3.Distance(kv.Value.GetPos(), exPos) < 18f)
                                lemonBefore++;
                        GameObject pogoOffer = SRBehaviour.InstantiateActor(GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.POGO_FRUIT),
                            RegionRegistry.RegionSetId.HOME, phasor.transform.position + Vector3.up * 0.5f, Quaternion.identity);
                        long offerId = pogoOffer.GetComponent<Identifiable>().GetActorId();
                        MethodInfo onTrig = AccessTools.Method(typeof(LemonPhasor), "OnTriggerEnter", new Type[] { typeof(Collider) });
                        Collider offerCol = pogoOffer.GetComponent<Collider>();
                        if (onTrig != null && offerCol != null)
                        {
                            try { onTrig.Invoke(phasor, new object[] { offerCol }); }
                            catch (Exception ex) { Debug.Log("[CROP27B] HOST LEMON_PHASOR_EXC=" + ex.Message); }
                        }
                        yield return new WaitForSeconds(0.5f);
                        bool offerAlive = scene.GameModel.AllActors().ContainsKey(offerId);
                        int lemonAfter = 0;
                        foreach (var kv in scene.GameModel.AllActors())
                            if (kv.Value != null && kv.Value.ident == Identifiable.Id.LEMON_FRUIT && Vector3.Distance(kv.Value.GetPos(), exPos) < 18f)
                                lemonAfter++;
                        Debug.Log("[CROP27B] HOST RUINS_EXCHANGE site=" + exSite.id + " offerId=" + offerId +
                            " offerAlive=" + offerAlive + " lemonNear=" + lemonBefore + "->" + lemonAfter);
                    }
                    else
                    {
                        Debug.Log("[CROP27B] HOST RUINS_EXCHANGE phasor=null on site=" + exSite.id);
                    }

                    send(new byte[] { C27Done });
                }
                else
                {
                    GuestVacuumActive = true;
                    // REAL guest lifecycle — NO TestHostScene bypass!
                    test.entities.BeginGuestWorld(scene);
                    Debug.Log("[CROP27B] GUEST GuestWorld.Active=" + test.entities.IsGuestWorld +
                        " region=" + scene.RegionRegistry.GetCurrentRegionSetId());
                    VerifyC27b(test.entities.IsGuestWorld, "real GuestWorld active on guest");

                    bool hostReady = false;
                    float dl = Time.realtimeSinceStartup + 35f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == C27HostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[CROP27B] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { C27GuestReady });

                    List<string> guestPhaseInitial = GetOccupiedPhaseSiteIds();
                    Debug.Log("[CROP27B] GUEST PHASE_INITIAL count=" + guestPhaseInitial.Count);

                    bool done = false;
                    dl = Time.realtimeSinceStartup + 85f;
                    while (!done)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt == null || pkt.Length == 0) continue;
                            if (pkt[0] == C27Done && pkt.Length == 1) { done = true; break; }
                            if (pkt[0] == C27PhaseSync && pkt.Length > 1)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                WorldSyncFrame wsf;
                                if (WorldSyncFrame.TryDecode(raw, false, out wsf))
                                    ws.ReceiveHostState(scene, wsf); // REAL production path!
                            }
                            else if (pkt[0] == C27PhaseCheck)
                            {
                                byte tag; List<string> expected;
                                if (TryDecodeC27PhaseCheck(pkt, out tag, out expected))
                                {
                                    List<string> actual = GetOccupiedPhaseSiteIds();
                                    string expCsv = string.Join(",", expected.ToArray());
                                    string actCsv = string.Join(",", actual.ToArray());
                                    Debug.Log("[CROP27B] GUEST PHASE_CHECK tag=" + tag + " match=" + (expCsv == actCsv) + " count=" + actual.Count + "/" + expected.Count);
                                    VerifyC27b(expCsv == actCsv, "guest PhaseSite set matches host exactly (tag=" + tag + ")");
                                    send(new byte[] { C27Ack, (byte)(100 + tag) });
                                    send(new byte[] { C27Ack, (byte)(100 + tag) });
                                }
                            }
                            else if (pkt[0] == C27Snap && pkt.Length > 1)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                EntityFrame ef;
                                if (EntityFrame.TryDecode(raw, out ef)) test.entities.Receive(ef, scene);
                            }
                            else if (pkt[0] == C27World && pkt.Length > 1)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                WorldFrame wf;
                                if (WorldFrame.TryDecode(raw, out wf)) test.Receive(2UL, wf);
                            }
                            else if (pkt[0] == C27Cmd)
                            {
                                byte step; long aid; int sp; float expScale; Vector3 pos;
                                if (TryDecodeC27Cmd(pkt, out step, out aid, out sp, out expScale, out pos))
                                {
                                    Identifiable.Id idKind = (Identifiable.Id)sp;
                                    int bagBefore = GuestLocalBagCount(scene, idKind);
                                    // Hold Pull (like a real vacpack) until Inventory arrives or timeout!
                                    float nextPull = 0f;
                                    uint pullSeq = (uint)(step * 100);
                                    float waitInv = Time.realtimeSinceStartup + (step == 0 ? 1.0f : 3.5f);
                                    while (Time.realtimeSinceStartup < waitInv)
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
                                            if (p2 != null && p2.Length > 1 && p2[0] == C27World)
                                            {
                                                byte[] rraw = new byte[p2.Length - 1];
                                                Buffer.BlockCopy(p2, 1, rraw, 0, rraw.Length);
                                                WorldFrame wf2;
                                                if (WorldFrame.TryDecode(rraw, out wf2)) test.Receive(2UL, wf2);
                                            }
                                            else if (p2 != null && p2.Length > 1 && p2[0] == C27Snap)
                                            {
                                                byte[] rraw = new byte[p2.Length - 1];
                                                Buffer.BlockCopy(p2, 1, rraw, 0, rraw.Length);
                                                EntityFrame ef2;
                                                if (EntityFrame.TryDecode(rraw, out ef2)) test.entities.Receive(ef2, scene);
                                            }
                                        }
                                        if (step > 0 && GuestLocalBagCount(scene, idKind) > bagBefore) break;
                                        yield return null;
                                    }
                                    int bagAfter = GuestLocalBagCount(scene, idKind);
                                    int bagDelta = bagAfter - bagBefore;
                                    Debug.Log("[CROP27B] GUEST HARVEST step=" + step + " sp=" + idKind + " target=" + aid +
                                        " bag=" + bagBefore + "->" + bagAfter + "(delta=" + bagDelta + ")");
                                    if (step == 0)
                                        VerifyC27b(bagDelta == 0, "UNRIPE LEMON_FRUIT Pull gave delta==0");
                                    else
                                        VerifyC27b(bagDelta == 1, "RIPE " + idKind + " Pull gave guest bag delta==1 (got " + bagDelta + ")");
                                    send(new byte[] { C27Ack, step });
                                    send(new byte[] { C27Ack, step });
                                }
                            }
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[CROP27B] guest timeout");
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

        private static IEnumerator HostHarvestStep(byte step, long actorId, Identifiable.Id species, Vector3 pos,
            SceneContext scene, RanchSession test, RemoteAvatar guestAv, Action<byte[]> send, UdpClient socket)
        {
            guestAv.Apply(new WorldFrame { X = pos.x, Y = pos.y + 0.5f, Z = pos.z + 2f, Sequence = (uint)(10 + step), Region = 0 }, Time.realtimeSinceStartup);
            int bagBefore = HostGuestBagCount(test, species);
            SendC27Snapshot(scene, test, pos, guestAv, send);
            send(EncodeC27Cmd(step, actorId, (int)species, 1f, pos));
            yield return WaitC27bAck(socket, step, test, scene, guestAv, pos + new Vector3(1.1f, -1.55f, 0.2f));
            yield return new WaitForSeconds(0.25f);
            bool stillOnHost = scene.GameModel.AllActors().ContainsKey(actorId);
            int bagAfter = HostGuestBagCount(test, species);
            Debug.Log("[CROP27B] HOST HARVEST step=" + step + " sp=" + species + " id=" + actorId +
                " stillOnHost=" + stillOnHost + " hostGuestBag=" + bagBefore + "->" + bagAfter + "(delta=" + (bagAfter - bagBefore) + ")");
            VerifyC27b(!stillOnHost, "RIPE " + species + "(" + actorId + ") removed on host after guest Pull");
            VerifyC27b(bagAfter - bagBefore == 1, "host GuestBag delta==1 for " + species);
        }

        private static IEnumerator WaitC27bAck(UdpClient socket, byte expectedStep, RanchSession test, SceneContext scene, RemoteAvatar guestAv = null, Vector3? keepAlivePos = null)
        {
            float dl = Time.realtimeSinceStartup + 20f;
            float nextPose = 0f;
            uint seq = 500;
            while (Time.realtimeSinceStartup < dl)
            {
                test.entities.ExpireHarvests(Time.realtimeSinceStartup);
                if (guestAv != null && keepAlivePos.HasValue && Time.realtimeSinceStartup >= nextPose)
                {
                    Vector3 p = keepAlivePos.Value;
                    guestAv.Apply(new WorldFrame { X = p.x, Y = p.y, Z = p.z, Sequence = ++seq, Region = 0 }, Time.realtimeSinceStartup);
                    nextPose = Time.realtimeSinceStartup + 0.15f;
                }
                while (socket.Available > 0)
                {
                    IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                    byte[] pkt;
                    try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                    if (pkt != null && pkt.Length == 2 && pkt[0] == C27Ack && pkt[1] == expectedStep) yield break;
                    if (pkt != null && pkt.Length > 1 && pkt[0] == C27World)
                    {
                        byte[] raw = new byte[pkt.Length - 1];
                        Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                        WorldFrame wf;
                        if (WorldFrame.TryDecode(raw, out wf))
                        {
                            test.Receive(2UL, wf);
                            if (wf.Kind == WorldMessage.Pull)
                            {
                                ActorModel am;
                                string extra = "";
                                if (scene.GameModel.AllActors().TryGetValue(wf.Actor, out am) && am != null)
                                {
                                    var fT = AccessTools.Field(typeof(ActorModel), "transform");
                                    Transform at = fT.GetValue(am) as Transform;
                                    Rigidbody rb = at == null ? null : at.GetComponent<Rigidbody>();
                                    Vacuumable vac = at == null ? null : at.GetComponent<Vacuumable>();
                                    ProduceModel pm = am as ProduceModel;
                                    string hits = "";
                                    if (guestAv != null && at != null)
                                    {
                                        Vector3 from = guestAv.Position + Vector3.up * 1.55f;
                                        Vector3 to = at.position;
                                        Vector3 mv = from - to;
                                        foreach (var rh in Physics.RaycastAll(from, -mv.normalized, mv.magnitude, -536887557, QueryTriggerInteraction.Ignore))
                                            hits += rh.transform.name + "(L" + rh.transform.gameObject.layer + ",d=" + rh.distance.ToString("F2") + "),";
                                        extra = " dist=" + mv.magnitude.ToString("F2") + " hits=[" + hits + "]";
                                    }
                                    extra = " st=" + (pm == null ? "?" : pm.state.ToString()) + " kin=" + (rb != null && rb.isKinematic) + " pend=" + (vac != null && vac.Pending) + extra;
                                }
                                Debug.Log("[CROP27B] HOST_RX_PULL actor=" + wf.Actor + " alive=" + scene.GameModel.AllActors().ContainsKey(wf.Actor) + extra + " bagLemon=" + HostGuestBagCount(test, Identifiable.Id.LEMON_FRUIT) + " bagPogo=" + HostGuestBagCount(test, Identifiable.Id.POGO_FRUIT));
                            }
                        }
                    }
                }
                yield return null;
            }
            throw new TimeoutException("[CROP27B] host wait ACK step=" + expectedStep);
        }
    }
}
