// Batch 27c TWO-PROCESS wild Ancient Ruins PhaseSite continuity & LemonPhasor real-physics exchange probe.
// Compiled only with -PairTest. Preserves all prior probes untouched.
// Covers:
//   1. Real GuestWorld.Begin(scene) + formal ws.ReceiveHostState() path.
//   2. Periodic 15s SendPhaseSites(refresh: true, unicast: false) x2:
//      - Asserts ZERO State=2 (ClearSites) packets are sent on periodic refresh.
//      - Asserts guest's loaded PhaseableObject InstanceID stays IDENTICAL (no teardown/flicker/reset).
//      - Asserts live Phase(from, to) switch clears old site and activates new site (8/8 match).
//   3. Real active LemonPhasor discovery in zoneRUINS (using FindObjectsOfType<LemonPhasor>, NOT only exSite child):
//      - Drops a real POGO_FRUIT physically into LemonPhasor's trigger (NO reflection OnTriggerEnter!).
//      - Tracks offer consumption and real LEMON_FRUIT spawn count honestly.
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
        private IEnumerator ProbeWildPhase27cPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[PHASE27C] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestWildPhase27cPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[PHASE27C] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte P27cHostReady = 201;
        private const byte P27cGuestReady = 202;
        private const byte P27cSync = 203;
        private const byte P27cCheck = 204;
        private const byte P27cAck = 205;
        private const byte P27cDone = 206;

        private static void VerifyP27c(bool ok, string msg)
        {
            if (!ok) throw new Exception("[PHASE27C] " + msg);
            Debug.Log("[PHASE27C] OK " + msg);
        }

        private static int GetSitePhaseableInstanceId(string siteId)
        {
            PhaseSiteDirector dir = UnityEngine.Object.FindObjectOfType<PhaseSiteDirector>();
            if (dir == null) return 0;
            FieldInfo fOcc = AccessTools.Field(typeof(PhaseSiteDirector), "occupiedPhaseSites");
            var occList = fOcc == null ? null : fOcc.GetValue(dir) as IList;
            if (occList == null) return 0;
            for (int i = 0; i < occList.Count; i++)
            {
                PhaseSite ps = occList[i] as PhaseSite;
                if (ps != null && ps.id == siteId)
                    return ps.phaseableObject == null ? 0 : ps.phaseableObject.GetInstanceID();
            }
            return 0;
        }

        private static byte[] EncodeP27cCheck(byte tag, string focusSiteId, List<string> expectedIds)
        {
            using (MemoryStream ms = new MemoryStream(160))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(P27cCheck);
                w.Write(tag);
                w.Write(focusSiteId ?? "");
                w.Write(expectedIds.Count);
                for (int i = 0; i < expectedIds.Count; i++) w.Write(expectedIds[i]);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeP27cCheck(byte[] pkt, out byte tag, out string focusSiteId, out List<string> expectedIds)
        {
            tag = 0; focusSiteId = ""; expectedIds = new List<string>();
            if (pkt == null || pkt.Length < 8 || pkt[0] != P27cCheck) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                tag = r.ReadByte();
                focusSiteId = r.ReadString();
                int n = r.ReadInt32();
                for (int i = 0; i < n; i++) expectedIds.Add(r.ReadString());
            }
            return true;
        }

        internal static IEnumerator TestWildPhase27cPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyP27c(MultiplayerProfile.Isolated, role + " isolated profile active");
            VerifyP27c(scene != null && scene.Player != null && scene.GameModel != null, role + " scene ready");

            RanchSession test = EcoSession(scene, isHost, send);
            test.session = 2721u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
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
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { P27cHostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == P27cGuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[PHASE27C] host wait guestReady timeout");
                        yield return null;
                    }

                    PhaseSiteDirector pDir = UnityEngine.Object.FindObjectOfType<PhaseSiteDirector>();
                    FieldInfo fAvail = AccessTools.Field(typeof(PhaseSiteDirector), "availablePhaseSites");
                    FieldInfo fOcc = AccessTools.Field(typeof(PhaseSiteDirector), "occupiedPhaseSites");
                    var occList = fOcc.GetValue(pDir) as IList;
                    var availList = fAvail.GetValue(pDir) as IList;
                    PhaseSite focusSite = occList[0] as PhaseSite;
                    string focusId = focusSite.id;
                    Vector3 focusPos = focusSite.transform.position;

                    // Teleport host to the actual wild Ancient Ruins PhaseSite to wake/load it!
                    tp.TeleportTo(focusPos + Vector3.up * 2f + Vector3.forward * 4f, RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return new WaitForSeconds(0.8f);

                    int clearSentOnInitial = 0, clearSentOnRefresh = 0;
                    int phaseCountRef = 0;
                    bool countingRefresh = false;
                    Action<byte[]> sendPhase = delegate(byte[] raw)
                    {
                        WorldSyncFrame wf;
                        if (WorldSyncFrame.TryDecode(raw, false, out wf) && wf.Action == WorldSyncAction.PhaseSite)
                        {
                            if (wf.State == 2) { if (countingRefresh) clearSentOnRefresh++; else clearSentOnInitial++; }
                            if (countingRefresh) phaseCountRef++;
                        }
                        byte[] wrap = new byte[raw.Length + 1];
                        wrap[0] = P27cSync;
                        Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                        send(wrap);
                    };

                    // 1. Initial sync (allows exactly 1 State=2).
                    List<string> expected = GetOccupiedPhaseSiteIds();
                    ws.SendPhaseSites(test.session, true, false, sendPhase);
                    send(EncodeP27cCheck(0, focusId, expected));
                    yield return WaitP27cAck(socket, 0);
                    Debug.Log("[PHASE27C] HOST INITIAL clearSent=" + clearSentOnInitial + " focusId=" + focusId +
                        " hostPhaseableId=" + GetSitePhaseableInstanceId(focusId));

                    // 2. TWO periodic 15s-style refreshes (refresh=true, unicast=false): MUST send ZERO State=2!
                    countingRefresh = true;
                    ws.SendPhaseSites(test.session, true, false, sendPhase);
                    send(EncodeP27cCheck(1, focusId, expected));
                    yield return WaitP27cAck(socket, 1);

                    ws.SendPhaseSites(test.session, true, false, sendPhase);
                    send(EncodeP27cCheck(2, focusId, expected));
                    yield return WaitP27cAck(socket, 2);
                    countingRefresh = false;
                    Debug.Log("[PHASE27C] HOST REFRESH_CHECK clearSentOnRefresh=" + clearSentOnRefresh + " msgs=" + phaseCountRef);
                    VerifyP27c(clearSentOnRefresh == 0, "periodic refresh sent ZERO State=2 ClearSites (got " + clearSentOnRefresh + ")");

                    // 3. Real Phase(focusSite, toSite) switch -> old site cleared, new site occupied.
                    PhaseSite toSite = availList[0] as PhaseSite;
                    string toId = toSite.id;
                    pDir.Phase(focusSite, toSite);
                    List<string> afterSwitch = GetOccupiedPhaseSiteIds();
                    ws.SendPhaseSites(test.session, false, false, sendPhase);
                    send(EncodeP27cCheck(3, toId, afterSwitch));
                    yield return WaitP27cAck(socket, 3);
                    Debug.Log("[PHASE27C] HOST SWITCHED " + focusId + " -> " + toId + " count=" + afterSwitch.Count);

                    // 4. Find REAL active LemonPhasor in zoneRUINS and inspect/test real-physics POGO_FRUIT throw!
                    // Teleport to the newly occupied site so it's awake.
                    tp.TeleportTo(toSite.transform.position + Vector3.up * 2f + Vector3.forward * 4f, RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return new WaitForSeconds(0.8f);
                    LemonPhasor bestPhasor = null;
                    float bestDist = float.MaxValue;
                    int totalPhasors = 0;
                    foreach (LemonPhasor lp in UnityEngine.Object.FindObjectsOfType<LemonPhasor>())
                    {
                        if (lp == null) continue;
                        totalPhasors++;
                        float d = Vector3.Distance(lp.transform.position, toSite.transform.position);
                        if (d < bestDist) { bestDist = d; bestPhasor = lp; }
                    }
                    if (bestPhasor == null)
                    {
                        Debug.Log("[PHASE27C] HOST LEMON_PHASOR totalActive=0 (site=" + toId + " phaseable=" + (toSite.phaseableObject != null) + ")");
                    }
                    else
                    {
                        FieldInfo fSr = AccessTools.Field(typeof(LemonPhasor), "spawnResource");
                        SpawnResource sr = fSr == null ? null : fSr.GetValue(bestPhasor) as SpawnResource;
                        int lemonBefore = 0;
                        foreach (var kv in scene.GameModel.AllActors())
                            if (kv.Value != null && kv.Value.ident == Identifiable.Id.LEMON_FRUIT &&
                                Vector3.Distance(kv.Value.GetPos(), bestPhasor.transform.position) < 20f)
                                lemonBefore++;

                        // Advance time slightly so wild tree spawns fruits if empty.
                        if (sr != null)
                        {
                            scene.TimeDirector.FastForwardTo(scene.TimeDirector.WorldTime() + 3600.0 * 4.0);
                            yield return new WaitForSeconds(0.8f);
                        }
                        Collider trig = bestPhasor.GetComponent<Collider>();
                        Vector3 dropPos = bestPhasor.transform.position + Vector3.up * 0.4f;
                        GameObject offer = SRBehaviour.InstantiateActor(
                            GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.POGO_FRUIT),
                            RegionRegistry.RegionSetId.HOME, dropPos, Quaternion.identity);
                        long offerId = offer.GetComponent<Identifiable>().GetActorId();
                        // Let real Unity physics run (NO reflection OnTriggerEnter!).
                        yield return new WaitForSeconds(1.2f);
                        bool offerAlive = scene.GameModel.AllActors().ContainsKey(offerId);
                        int lemonAfter = 0;
                        foreach (var kv in scene.GameModel.AllActors())
                            if (kv.Value != null && kv.Value.ident == Identifiable.Id.LEMON_FRUIT &&
                                Vector3.Distance(kv.Value.GetPos(), bestPhasor.transform.position) < 20f)
                                lemonAfter++;
                        Debug.Log("[PHASE27C] HOST LEMON_PHASOR path=" + GetHierarchyPath(bestPhasor.transform) +
                            " totalActive=" + totalPhasors + " dist=" + bestDist.ToString("F1") +
                            " hasTrigger=" + (trig != null && trig.isTrigger) +
                            " offerId=" + offerId + " offerAlive=" + offerAlive +
                            " lemonNear=" + lemonBefore + "->" + lemonAfter);
                    }

                    send(new byte[] { P27cDone });
                }
                else
                {
                    GuestVacuumActive = true;
                    test.entities.BeginGuestWorld(scene);
                    VerifyP27c(test.entities.IsGuestWorld, "real GuestWorld active on guest");

                    bool hostReady = false;
                    float dl = Time.realtimeSinceStartup + 35f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == P27cHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[PHASE27C] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { P27cGuestReady });

                    int savedFocusPhaseableId = 0;
                    bool done = false;
                    dl = Time.realtimeSinceStartup + 75f;
                    while (!done)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt == null || pkt.Length == 0) continue;
                            if (pkt[0] == P27cDone && pkt.Length == 1) { done = true; break; }
                            if (pkt[0] == P27cSync && pkt.Length > 1)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                WorldSyncFrame wsf;
                                if (WorldSyncFrame.TryDecode(raw, false, out wsf))
                                    ws.ReceiveHostState(scene, wsf);
                            }
                            else if (pkt[0] == P27cCheck)
                            {
                                byte tag; string focusId; List<string> expected;
                                if (TryDecodeP27cCheck(pkt, out tag, out focusId, out expected))
                                {
                                    List<string> actual = GetOccupiedPhaseSiteIds();
                                    string expCsv = string.Join(",", expected.ToArray());
                                    string actCsv = string.Join(",", actual.ToArray());
                                    int curObjId = GetSitePhaseableInstanceId(focusId);
                                    Debug.Log("[PHASE27C] GUEST CHECK tag=" + tag + " match=" + (expCsv == actCsv) +
                                        " count=" + actual.Count + "/" + expected.Count +
                                        " focus=" + focusId + " phaseableObjId=" + curObjId);
                                    VerifyP27c(expCsv == actCsv, "guest PhaseSites match host (tag=" + tag + ")");
                                    if (tag == 0) savedFocusPhaseableId = curObjId;
                                    else if (tag == 1 || tag == 2)
                                        VerifyP27c(curObjId == savedFocusPhaseableId && curObjId != 0,
                                            "guest PhaseableObject InstanceID unchanged on periodic refresh tag=" + tag + " (" + savedFocusPhaseableId + "==" + curObjId + ")");
                                    send(new byte[] { P27cAck, tag });
                                    send(new byte[] { P27cAck, tag });
                                }
                            }
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[PHASE27C] guest timeout");
                        yield return null;
                    }
                    test.entities.Clear(true);
                }
            }
            finally
            {
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }

        private static IEnumerator WaitP27cAck(UdpClient socket, byte tag)
        {
            float dl = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < dl)
            {
                while (socket.Available > 0)
                {
                    IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                    byte[] pkt;
                    try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                    if (pkt != null && pkt.Length == 2 && pkt[0] == P27cAck && pkt[1] == tag) yield break;
                }
                yield return null;
            }
            throw new TimeoutException("[PHASE27C] host wait ACK tag=" + tag);
        }
    }
}
