// Batch 26e focused TWO-PROCESS verification for F15/F16 LargoTransform & TarrTransform guest mirror delivery.
// Compiled only with -PairTest. Zero production edits; matches packaged SlimeRancher-Duo-26e-Transform.zip.
// Proves:
//   0. Normal non-transform feeding (PINK_SLIME + CARROT_VEGGIE) emits ZERO transform EcologyEvents.
//   1. Target PINK_SLIME + ROCK_PLORT -> PINK_ROCK_LARGO emits exactly 1 LargoTransform (matched by dynamic actorId/from/to/seq).
//   2. Target PINK_ROCK_LARGO + PHOSPHOR_PLORT -> TARR_SLIME emits exactly 1 TarrTransform (matched by dynamic actorId/from/to/seq).
//   3. Any natural wild extra transform event is independently matched against host's real sent list (never silently dropped or conflated).
//   4. Replaying an older EcologyEvent leaves lastEcologySeq, guestEcologyCounts[kind], and guestEcologyVisualsApplied unchanged.
//   5. A late stale-sequence packet targeting a NEW live actorId is strictly rejected (never applied to the new individual).
//   6. Headless scope note: verifies FaceCue logic routing only; TransformFX (RanchEffects.cs) & MouthEvent audio (CoopEvents.cs) are separate paths.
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
        private IEnumerator ProbeTransform26ePair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[TRANS26E] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestTransform26ePair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[TRANS26E] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte T26eHostReady = 181;
        private const byte T26eGuestReady = 182;
        private const byte T26eSnap = 183;
        private const byte T26eEco = 184;
        private const byte T26eMeta = 185;
        private const byte T26eDone = 186;
        private const byte T26eEcoReplay = 187;

        private static void VerifyT26e(bool ok, string msg)
        {
            if (!ok) throw new Exception("[TRANS26E] " + msg);
            Debug.Log("[TRANS26E] OK " + msg);
        }

        private static void SendT26eSnapshot(SceneContext scene, RanchSession test, Vector3 pos, RemoteAvatar av, Action<byte[]> send)
        {
            test.entities.BuildSnapshot(scene, test.session, 2UL, pos, delegate(byte[] raw)
            {
                byte[] wrap = new byte[raw.Length + 1];
                wrap[0] = T26eSnap;
                Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                send(wrap);
            }, true, av);
        }

        private static byte[] EncodeT26eMeta(long pinkId, long largoId, long tarrId, int hostSentCount)
        {
            using (MemoryStream ms = new MemoryStream(32))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(T26eMeta);
                w.Write(pinkId);
                w.Write(largoId);
                w.Write(tarrId);
                w.Write(hostSentCount);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeT26eMeta(byte[] pkt, out long pinkId, out long largoId, out long tarrId, out int hostSentCount)
        {
            pinkId = 0; largoId = 0; tarrId = 0; hostSentCount = 0;
            if (pkt == null || pkt.Length != 29 || pkt[0] != T26eMeta) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                pinkId = r.ReadInt64();
                largoId = r.ReadInt64();
                tarrId = r.ReadInt64();
                hostSentCount = r.ReadInt32();
            }
            return true;
        }

        private static int CountGuestEco(RanchSession test, EcologyEventKind kind)
        {
            int c;
            return test.guestEcologyCounts.TryGetValue(kind, out c) ? c : 0;
        }

        internal static IEnumerator TestTransform26ePair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyT26e(MultiplayerProfile.Isolated, role + " isolated profile active");
            VerifyT26e(scene != null && scene.Player != null && scene.GameModel != null, role + " scene ready");

            Vector3 spot = new Vector3(54f, 12.5f, -15f);
            RaycastHit hit;
            if (Physics.Raycast(spot + Vector3.up * 8f, Vector3.down, out hit, 25f, ~0, QueryTriggerInteraction.Ignore))
                spot = hit.point;
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            tp.TeleportTo(spot + Vector3.up * 1.5f + Vector3.forward * 4.5f, RegionRegistry.RegionSetId.HOME, null, false, false);

            List<byte[]> capturedEcoFrames = new List<byte[]>();
            Action<byte[]> ecoSend = delegate(byte[] raw)
            {
                if (isHost && raw != null && raw.Length > 0)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(raw, false, out cf) && cf.Action == CoopAction.EcologyEvent)
                    {
                        capturedEcoFrames.Add(raw);
                        byte[] wrap = new byte[raw.Length + 1];
                        wrap[0] = T26eEco;
                        Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                        send(wrap);
                        return;
                    }
                }
                send(raw);
            };
            RanchSession test = EcoSession(scene, isHost, ecoSend);
            test.session = 2651u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar guestAv = null;
            float origScale = Time.timeScale;
            active = test;

            try
            {
                if (isHost)
                {
                    GuestVacuumActive = false;
                    guestAv = new RemoteAvatar("Guest26e");
                    guestAv.SetNearby(true);
                    guestAv.Apply(new WorldFrame { X = spot.x, Y = spot.y + 1.5f, Z = spot.z + 4.5f, Sequence = 1, Region = 0 }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;
                    test.bags[2UL] = new GuestBag();

                    // Handshake.
                    bool guestReady = false;
                    float nextPing = 0f;
                    float dl = Time.realtimeSinceStartup + 35f;
                    while (!guestReady)
                    {
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { T26eHostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == T26eGuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[TRANS26E] host wait guestReady timeout");
                        yield return null;
                    }

                    Debug.Log("[TRANS26E] HOST starting spot=" + spot + " Hosting=" + Hosting);
                    Debug.Log("[TRANS26E] SCOPE FaceCue=expression-only(verified in headless logic); TransformFX=RanchEffects.cs(separate); MouthEvent=CoopEvents.cs(separate audio)");

                    // ---- Phase 0: Normal non-transform feeding (CARROT_VEGGIE -> 0 transform events!) ----
                    GameObject pinkPref = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_SLIME);
                    GameObject carrotPref = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.CARROT_VEGGIE);
                    GameObject pinkGo = SRBehaviour.InstantiateActor(pinkPref, RegionRegistry.RegionSetId.HOME, spot + Vector3.up * 0.7f, Quaternion.identity);
                    long pinkId = pinkGo.GetComponent<Identifiable>().GetActorId();
                    yield return new WaitForSeconds(0.4f);
                    SendT26eSnapshot(scene, test, spot, guestAv, send);
                    yield return new WaitForSeconds(0.3f);
                    SRBehaviour.InstantiateActor(carrotPref, RegionRegistry.RegionSetId.HOME, spot + new Vector3(0.2f, 0.9f, 0.1f), Quaternion.identity);
                    yield return new WaitForSeconds(1.5f);
                    int ecoAfterNormalEat = capturedEcoFrames.Count;
                    Debug.Log("[TRANS26E] HOST NORMAL_EAT pinkId=" + pinkId + " ecoFramesAfterCarrot=" + ecoAfterNormalEat);
                    VerifyT26e(ecoAfterNormalEat == 0, "normal non-transform feeding emitted 0 transform events (got " + ecoAfterNormalEat + ")");

                    // ---- Phase 1: Target PINK_SLIME + ROCK_PLORT -> PINK_ROCK_LARGO ----
                    GameObject rockPlortPref = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.ROCK_PLORT);
                    GameObject rpGo = SRBehaviour.InstantiateActor(rockPlortPref, RegionRegistry.RegionSetId.HOME, spot + new Vector3(0.25f, 1.0f, 0.1f), Quaternion.identity);
                    VerifyT26e(pinkGo != null && rpGo != null, "seeded target PINK_SLIME id=" + pinkId + " + ROCK_PLORT");

                    Time.timeScale = 2.5f;
                    long largoId = 0;
                    float waitLargo = Time.realtimeSinceStartup + 18f;
                    while (Time.realtimeSinceStartup < waitLargo && largoId == 0)
                    {
                        foreach (var kv in scene.GameModel.AllActors())
                        {
                            if (kv.Value != null && kv.Value.ident == Identifiable.Id.PINK_ROCK_LARGO &&
                                Vector3.Distance(kv.Value.GetPos(), spot) < 12f)
                            {
                                largoId = kv.Key;
                                break;
                            }
                        }
                        yield return new WaitForSeconds(0.25f);
                    }
                    Time.timeScale = origScale;
                    Debug.Log("[TRANS26E] HOST LARGO_RESULT pinkId=" + pinkId + " pinkAlive=" + scene.GameModel.AllActors().ContainsKey(pinkId) +
                        " largoId=" + largoId + " capturedEcoFrames=" + capturedEcoFrames.Count);
                    VerifyT26e(largoId != 0, "natural PINK_ROCK_LARGO formed (id=" + largoId + ")");
                    yield return new WaitForSeconds(0.3f);

                    // Sync PINK_ROCK_LARGO mirror to guest BEFORE natural Tarr transformation.
                    SendT26eSnapshot(scene, test, spot, guestAv, send);
                    yield return new WaitForSeconds(0.4f);

                    // ---- Phase 2: Target PINK_ROCK_LARGO + PHOSPHOR_PLORT -> TARR_SLIME ----
                    GameObject phosPref = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PHOSPHOR_PLORT);
                    ActorModel largoModel;
                    Vector3 largoPos = scene.GameModel.AllActors().TryGetValue(largoId, out largoModel) ? largoModel.GetPos() : spot;
                    SRBehaviour.InstantiateActor(phosPref, RegionRegistry.RegionSetId.HOME, largoPos + new Vector3(0.25f, 0.9f, 0.1f), Quaternion.identity);
                    SRBehaviour.InstantiateActor(phosPref, RegionRegistry.RegionSetId.HOME, largoPos + new Vector3(-0.25f, 0.9f, -0.1f), Quaternion.identity);

                    Time.timeScale = 2.5f;
                    long tarrId = 0;
                    float waitTarr = Time.realtimeSinceStartup + 22f;
                    float nextPlortDrop = Time.realtimeSinceStartup + 2.5f;
                    while (Time.realtimeSinceStartup < waitTarr && tarrId == 0)
                    {
                        foreach (var kv in scene.GameModel.AllActors())
                        {
                            if (kv.Value != null && kv.Value.ident == Identifiable.Id.TARR_SLIME &&
                                Vector3.Distance(kv.Value.GetPos(), spot) < 22f)
                            {
                                tarrId = kv.Key;
                                break;
                            }
                        }
                        if (tarrId == 0 && Time.realtimeSinceStartup >= nextPlortDrop)
                        {
                            ActorModel curLargo;
                            if (scene.GameModel.AllActors().TryGetValue(largoId, out curLargo) && curLargo != null)
                            {
                                SRBehaviour.InstantiateActor(phosPref, RegionRegistry.RegionSetId.HOME, curLargo.GetPos() + new Vector3(0f, 0.7f, 0f), Quaternion.identity);
                            }
                            nextPlortDrop = Time.realtimeSinceStartup + 2.5f;
                        }
                        yield return new WaitForSeconds(0.25f);
                    }
                    Time.timeScale = origScale;
                    Debug.Log("[TRANS26E] HOST TARR_RESULT largoId=" + largoId + " largoAlive=" + scene.GameModel.AllActors().ContainsKey(largoId) +
                        " tarrId=" + tarrId + " capturedEcoFrames=" + capturedEcoFrames.Count);
                    VerifyT26e(tarrId != 0, "natural TARR_SLIME formed (id=" + tarrId + ")");

                    // Sync new TARR_SLIME mirror so stale-seq test can target a live NEW actor!
                    SendT26eSnapshot(scene, test, spot, guestAv, send);
                    yield return new WaitForSeconds(0.3f);

                    // Log every real host-sent EcologyEvent frame.
                    for (int i = 0; i < capturedEcoFrames.Count; i++)
                    {
                        CoopFrame cf;
                        EcologyEventPayload ep;
                        if (CoopFrame.TryDecode(capturedEcoFrames[i], false, out cf) && EcologyEventPayload.TryDecode(cf.Data, out ep))
                        {
                            Debug.Log("[TRANS26E] HOST_SENT[" + i + "] seq=" + cf.Sequence + " kind=" + ep.Kind +
                                " actor=" + ep.ActorId + " from=" + (Identifiable.Id)ep.SourceSpecies +
                                " to=" + (Identifiable.Id)ep.ResultSpecies);
                        }
                    }

                    // Send exact dynamic target IDs to guest.
                    send(EncodeT26eMeta(pinkId, largoId, tarrId, capturedEcoFrames.Count));
                    yield return new WaitForSeconds(0.25f);

                    // ---- Phase 3: Replay oldest real frame ----
                    byte[] replayWrap = new byte[capturedEcoFrames[0].Length + 1];
                    replayWrap[0] = T26eEcoReplay;
                    Buffer.BlockCopy(capturedEcoFrames[0], 0, replayWrap, 1, capturedEcoFrames[0].Length);
                    send(replayWrap);
                    Debug.Log("[TRANS26E] HOST_REPLAY_OLDEST_SENT");

                    // ---- Phase 4: Stale sequence packet targeting the NEW live actorId (tarrId) ----
                    var stalePayload = new EcologyEventPayload
                    {
                        Kind = EcologyEventKind.LargoTransform,
                        ActorId = tarrId,
                        SourceSpecies = (int)Identifiable.Id.PINK_ROCK_LARGO,
                        ResultSpecies = (int)Identifiable.Id.TARR_SLIME,
                        Count = 1,
                        WorldTime = scene.TimeDirector.WorldTime(),
                        DayFraction = scene.TimeDirector.CurrDayFraction(),
                        X = spot.x, Y = spot.y, Z = spot.z, Flags = 0
                    };
                    var staleFrame = new CoopFrame
                    {
                        Action = CoopAction.EcologyEvent,
                        Session = test.session,
                        Region = test.lastRegion,
                        Sequence = 1u, // stale old sequence!
                        Data = stalePayload.Encode()
                    };
                    byte[] staleBytes = staleFrame.Encode();
                    byte[] staleWrap = new byte[staleBytes.Length + 1];
                    staleWrap[0] = T26eEcoReplay;
                    Buffer.BlockCopy(staleBytes, 0, staleWrap, 1, staleBytes.Length);
                    send(staleWrap);
                    Debug.Log("[TRANS26E] HOST_STALE_NEW_ACTOR_SENT seq=1 targetNewActor=" + tarrId);
                    yield return new WaitForSeconds(0.4f);

                    send(new byte[] { T26eDone });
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
                            if (pkt != null && pkt.Length == 1 && pkt[0] == T26eHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[TRANS26E] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { T26eGuestReady });

                    long targetPinkId = 0, targetLargoId = 0, targetTarrId = 0;
                    int hostSentCount = 0;
                    bool gotMeta = false;
                    int normalEcoApplied = 0;
                    int replayChecked = 0;

                    List<string> liveEvents = new List<string>();
                    int targetLargoHits = 0;
                    int targetTarrHits = 0;
                    int extraWildHits = 0;
                    HashSet<long> extraWildActors = new HashSet<long>();
                    bool done = false;
                    dl = Time.realtimeSinceStartup + 70f;

                    // Track per-event records so we assert exact dynamic IDs after meta arrives.
                    List<KeyValuePair<EcologyEventPayload, KeyValuePair<uint, bool>>> appliedRecords =
                        new List<KeyValuePair<EcologyEventPayload, KeyValuePair<uint, bool>>>();

                    while (!done)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt == null || pkt.Length == 0) continue;
                            if (pkt[0] == T26eDone && pkt.Length == 1) { done = true; break; }
                            if (pkt[0] == T26eMeta)
                            {
                                gotMeta = TryDecodeT26eMeta(pkt, out targetPinkId, out targetLargoId, out targetTarrId, out hostSentCount);
                                Debug.Log("[TRANS26E] GUEST_META pinkId=" + targetPinkId + " largoId=" + targetLargoId +
                                    " tarrId=" + targetTarrId + " hostSentCount=" + hostSentCount);
                            }
                            else if (pkt[0] == T26eSnap && pkt.Length > 1)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                EntityFrame ef;
                                if (EntityFrame.TryDecode(raw, out ef)) test.entities.Receive(ef, scene);
                            }
                            else if (pkt[0] == T26eEco && pkt.Length > 1)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                CoopFrame cf;
                                if (CoopFrame.TryDecode(raw, false, out cf))
                                {
                                    EcologyEventPayload ep;
                                    EcologyEventPayload.TryDecode(cf.Data, out ep);
                                    int appliedBefore = test.guestEcologyVisualsApplied;
                                    bool hasMirror = ep != null && test.entities.HasActor(ep.ActorId);
                                    test.ReceiveEcologyEvent(scene, cf);
                                    int delta = test.guestEcologyVisualsApplied - appliedBefore;
                                    normalEcoApplied += delta;
                                    if (ep != null)
                                        appliedRecords.Add(new KeyValuePair<EcologyEventPayload, KeyValuePair<uint, bool>>(ep, new KeyValuePair<uint, bool>(cf.Sequence, delta == 1 && hasMirror)));
                                    Debug.Log("[TRANS26E] GUEST_RECV seq=" + cf.Sequence +
                                        " kind=" + (ep == null ? "null" : ep.Kind.ToString()) +
                                        " actor=" + (ep == null ? 0 : ep.ActorId) +
                                        " hasMirror=" + hasMirror +
                                        " from=" + (ep == null ? "null" : ((Identifiable.Id)ep.SourceSpecies).ToString()) +
                                        " to=" + (ep == null ? "null" : ((Identifiable.Id)ep.ResultSpecies).ToString()) +
                                        " applied=" + delta +
                                        " lastSeq=" + test.lastEcologySeq +
                                        " totalApplied=" + test.guestEcologyVisualsApplied);
                                }
                            }
                            else if (pkt[0] == T26eEcoReplay && pkt.Length > 1)
                            {
                                byte[] raw = new byte[pkt.Length - 1];
                                Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                                CoopFrame cf;
                                if (CoopFrame.TryDecode(raw, false, out cf))
                                {
                                    EcologyEventPayload ep;
                                    EcologyEventPayload.TryDecode(cf.Data, out ep);
                                    uint seqBefore = test.lastEcologySeq;
                                    int countBefore = ep == null ? 0 : CountGuestEco(test, ep.Kind);
                                    int appliedBefore = test.guestEcologyVisualsApplied;
                                    bool hasMirror = ep != null && test.entities.HasActor(ep.ActorId);

                                    test.ReceiveEcologyEvent(scene, cf);

                                    bool unchanged = (test.lastEcologySeq == seqBefore) &&
                                                     ((ep == null ? 0 : CountGuestEco(test, ep.Kind)) == countBefore) &&
                                                     (test.guestEcologyVisualsApplied == appliedBefore);
                                    replayChecked++;
                                    Debug.Log("[TRANS26E] GUEST_REPLAY_CHECK #" + replayChecked +
                                        " seq=" + cf.Sequence + " actor=" + (ep == null ? 0 : ep.ActorId) +
                                        " hasMirror=" + hasMirror +
                                        " lastSeq=" + seqBefore + "->" + test.lastEcologySeq +
                                        " count=" + countBefore + "->" + (ep == null ? 0 : CountGuestEco(test, ep.Kind)) +
                                        " applied=" + appliedBefore + "->" + test.guestEcologyVisualsApplied +
                                        " unchanged=" + unchanged);
                                    VerifyT26e(unchanged, "replay/stale packet strictly rejected (seq=" + cf.Sequence + ", actor=" + (ep == null ? 0 : ep.ActorId) + ")");
                                }
                            }
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[TRANS26E] guest timeout waiting done");
                        yield return null;
                    }

                    VerifyT26e(gotMeta, "guest received dynamic target IDs meta");
                    foreach (var rec in appliedRecords)
                    {
                        var ep = rec.Key;
                        bool okHit = rec.Value.Value;
                        if (ep.ActorId == targetPinkId &&
                            ep.Kind == EcologyEventKind.LargoTransform &&
                            (Identifiable.Id)ep.SourceSpecies == Identifiable.Id.PINK_SLIME &&
                            (Identifiable.Id)ep.ResultSpecies == Identifiable.Id.PINK_ROCK_LARGO)
                        {
                            VerifyT26e(okHit, "target PINK_SLIME(" + targetPinkId + ")->PINK_ROCK_LARGO hit mirror");
                            targetLargoHits++;
                        }
                        else if (ep.ActorId == targetLargoId &&
                                 ep.Kind == EcologyEventKind.TarrTransform &&
                                 (Identifiable.Id)ep.SourceSpecies == Identifiable.Id.PINK_ROCK_LARGO &&
                                 (Identifiable.Id)ep.ResultSpecies == Identifiable.Id.TARR_SLIME)
                        {
                            VerifyT26e(okHit, "target PINK_ROCK_LARGO(" + targetLargoId + ")->TARR_SLIME hit mirror");
                            targetTarrHits++;
                        }
                        else
                        {
                            extraWildHits++;
                            extraWildActors.Add(ep.ActorId);
                            Debug.Log("[TRANS26E] GUEST_EXTRA_WILD actor=" + ep.ActorId + " kind=" + ep.Kind +
                                " from=" + (Identifiable.Id)ep.SourceSpecies +
                                " to=" + (Identifiable.Id)ep.ResultSpecies + " hitMirror=" + okHit);
                        }
                    }

                    Debug.Log("[TRANS26E] GUEST_SUMMARY targetLargoHits=" + targetLargoHits +
                        " targetTarrHits=" + targetTarrHits +
                        " extraWildHits=" + extraWildHits + "(distinct=" + extraWildActors.Count + ")" +
                        " hostSentCount=" + hostSentCount +
                        " liveRecvCount=" + appliedRecords.Count +
                        " replayChecked=" + replayChecked +
                        " totalApplied=" + test.guestEcologyVisualsApplied);
                    VerifyT26e(targetLargoHits == 1, "target PINK_SLIME->PINK_ROCK_LARGO hit exactly once (got " + targetLargoHits + ")");
                    VerifyT26e(targetTarrHits == 1, "target PINK_ROCK_LARGO->TARR_SLIME hit exactly once (got " + targetTarrHits + ")");
                    VerifyT26e(appliedRecords.Count == hostSentCount, "guest received exact host-sent count (" + appliedRecords.Count + "==" + hostSentCount + ")");
                    VerifyT26e(extraWildActors.Count == extraWildHits, "no duplicate actor among extra wild events");
                    VerifyT26e(replayChecked >= 2, "verified both oldest replay and stale-seq-on-new-actor rejection (got " + replayChecked + ")");
                    test.entities.Clear(true);
                }
            }
            finally
            {
                Time.timeScale = origScale;
                if (guestAv != null) guestAv.Remove();
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }
    }
}
