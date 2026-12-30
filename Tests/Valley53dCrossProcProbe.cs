// Batch 53d STRICT 4-process cross-process reconnect probe (Host + G1 + G2 + G3, same guest ID=2UL).
// - G1: connects via real Ready/Baseline, dies on real VALLEY Fallthrough, clears normal bag & qs & temp ammo.
//       Host captures the RAW Knockout wire bytes from G1. G1 exits. Host calls real ForgetPeer(2UL).
// - G2: brand-new OS process with same ID=2UL connects via real Ready/Baseline, verifies normal bag=0 & qs=0.
//       Enters VALLEY, legitimately active-pulls 1 real QUICKSILVER_PLORT via SmokeInput -> qs=1. G2 exits.
//       Host calls real ForgetPeer(2UL).
// - G3: brand-new OS process with same ID=2UL connects via real Ready/Baseline, verifies qs=1 arrives from host.
//       Host then replays G1's unmodified RAW Knockout bytes through real ReceiveCoop(2UL, cf) to prove
//       whether the existing application-layer validator lets a stale cross-connection Knockout clear G3's qs=1.
//       (Per Codex: do NOT silently alter wire format; report evidence & real Steam vs UDP boundary.)
// Compiled only with -PairTest. Preserves all prior probes untouched.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HarmonyLib;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeValley53dCrossProc(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[Z53D] missing -srmp-pair host|guest1|guest2|guest3 <port>");
                yield break;
            }
            string role = args[ix + 1];
            source = role == "host";
            int port = int.Parse(args[ix + 2]);
            int localPort = role == "host" ? port : (role == "guest1" ? port + 1 : (role == "guest2" ? port + 2 : port + 3));
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, localPort));
            if (!source) pair.Connect(IPAddress.Loopback, port);

            IEnumerator checks = RanchSession.TestValley53dCrossProc(scene, role, port, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[Z53D] " + role);
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte Z53dHello = 171;
        private const byte Z53dAck = 172;
        private const byte Z53dWorld = 173;
        private const byte Z53dCoop = 174;
        private const byte Z53dEntity = 175;
        private const byte Z53dPhase = 176;
        private const byte Z53dDone = 177;

        private static void VerifyZ53d(bool ok, string msg)
        {
            if (!ok) throw new Exception("[Z53D] " + msg);
            Debug.Log("[Z53D] OK " + msg);
        }

        private static void Z53dSend(UdpClient sock, IPEndPoint ep, byte tag, byte[] body, bool isHost = false)
        {
            byte[] p = body == null ? new byte[1] : new byte[1 + body.Length];
            p[0] = tag;
            if (body != null && body.Length > 0) Buffer.BlockCopy(body, 0, p, 1, body.Length);
            if (ep != null) sock.Send(p, p.Length, ep);
            else if (!isHost) sock.Send(p, p.Length);
        }

        private static void Z53dSendPhase(UdpClient sock, IPEndPoint ep, string name)
        {
            Z53dSend(sock, ep, Z53dPhase, Encoding.UTF8.GetBytes(name));
        }

        private static void Z53dDrain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            ref IPEndPoint peerEp,
            ref int poseRx,
            ref int readyRx,
            ref int baseRx,
            ref int invRx,
            ref int koRx,
            ref byte[] capturedKoRaw,
            ref bool peerHello,
            ref bool peerAck,
            ref bool peerDone,
            Queue<string> phases)
        {
            while (socket.Available > 0)
            {
                IPEndPoint ep = new IPEndPoint(IPAddress.Any, 0);
                byte[] pkt;
                try { pkt = socket.Receive(ref ep); } catch (SocketException) { break; }
                if (pkt == null || pkt.Length == 0) continue;
                if (isHost && ep != null && ep.Port != 0) peerEp = ep;
                byte tag = pkt[0];
                if (tag == Z53dHello) { peerHello = true; continue; }
                if (tag == Z53dAck) { peerAck = true; continue; }
                if (tag == Z53dDone) { peerDone = true; continue; }
                if (tag == Z53dPhase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                byte[] payload = new byte[pkt.Length - 1];
                Buffer.BlockCopy(pkt, 1, payload, 0, payload.Length);
                if (tag == Z53dWorld)
                {
                    WorldFrame wf;
                    if (WorldFrame.TryDecode(payload, out wf))
                    {
                        if (wf.Kind == WorldMessage.Pose) poseRx++;
                        if (isHost && wf.Kind == WorldMessage.Ready) readyRx++;
                        if (!isHost && wf.Kind == WorldMessage.Baseline) baseRx++;
                        if (!isHost && wf.Kind == WorldMessage.Inventory)
                        {
                            invRx++;
                            Debug.Log("[Z53D] GUEST INV_RX #" + invRx + " sp=" + (Identifiable.Id)wf.Species + " cnt=" + wf.Count);
                        }
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                }
                else if (tag == Z53dCoop)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(payload, isHost, out cf))
                    {
                        if (!isHost && cf.Action == CoopAction.Cleared)
                        {
                            if (capturedKoRaw == null)
                            {
                                capturedKoRaw = new byte[payload.Length];
                                Buffer.BlockCopy(payload, 0, capturedKoRaw, 0, payload.Length);
                                Debug.Log("[Z53D] GUEST CAPTURED_RAW_CLEARED len=" + capturedKoRaw.Length + " sess=" + cf.Session + " seq=" + cf.Sequence + " epoch=" + cf.Actor);
                            }
                        }
                        if (isHost && cf.Action == CoopAction.Knockout)
                        {
                            koRx++;
                            if (capturedKoRaw == null)
                            {
                                capturedKoRaw = new byte[payload.Length];
                                Buffer.BlockCopy(payload, 0, capturedKoRaw, 0, payload.Length);
                                Debug.Log("[Z53D] HOST CAPTURED_RAW_KO len=" + capturedKoRaw.Length + " sess=" + cf.Session + " seq=" + cf.Sequence + " reg=" + cf.Region + " epoch=" + cf.Actor);
                            }
                        }
                        test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                    }
                }
                else if (tag == Z53dEntity && !isHost)
                {
                    EntityFrame ef;
                    if (EntityFrame.TryDecode(payload, out ef))
                        test.ReceiveEntities(ef);
                }
            }
        }

        internal static IEnumerator TestValley53dCrossProc(SceneContext scene, string role, int port, UdpClient socket)
        {
            bool isHost = role == "host";
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            VerifyZ53d(scene.Player != null && scene.ProgressDirector != null, role + " scene ready");

            GameObject qsPrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.QUICKSILVER_PLORT);
            if (isHost)
            {
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_VALLEY, 1);
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_MOCHI_MISSIONS, 1);
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.ENTER_ZONE_MOCHI_RANCH, 1);
            }

            IPEndPoint peerEp = isHost ? null : new IPEndPoint(IPAddress.Loopback, port);
            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf)) { Z53dSend(socket, isHost ? peerEp : null, Z53dWorld, raw, isHost); return; }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf)) { Z53dSend(socket, isHost ? peerEp : null, Z53dCoop, raw, isHost); return; }
                EntityFrame ef;
                if (EntityFrame.TryDecode(raw, out ef)) { Z53dSend(socket, isHost ? peerEp : null, Z53dEntity, raw, isHost); }
            };

            RanchSession test = new RanchSession(new SteamPeerConnections(isHost, tagged));
            test.session = 5304u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            active = test;
            if (!isHost) { GuestVacuumActive = true; guestSession = test; test.guestProfile = true; }
            else { GuestVacuumActive = false; guestSession = null; }

            int poseRx = 0, readyRx = 0, baseRx = 0, invRx = 0, koRx = 0;
            byte[] capturedKoRaw = null;
            bool peerHello = false, peerAck = false, peerDone = false;
            var phases = new Queue<string>();

            Action drainTick = delegate()
            {
                test.Tick(true);
                Z53dDrain(socket, isHost, test, ref peerEp, ref poseRx, ref readyRx, ref baseRx, ref invRx, ref koRx, ref capturedKoRaw, ref peerHello, ref peerAck, ref peerDone, phases);
            };

            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();

            if (isHost)
            {
                // Host seeds its own distinguishable inventory in HOME
                Ammo defAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
                defAmmo.Clear();
                for (int i = 0; i < 7; i++) defAmmo.MaybeAddToSlot(Identifiable.Id.ROCK_PLORT, null);

                Vector3 hostHomePos = scene.Player.transform.position;
                Vector3 safePos = Vector3.zero;
                Ammo valAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);

                // ---- G1: handshake in HOME -> G1 enters VALLEY & dies -> capture raw Knockout bytes ----
                peerEp = null; readyRx = 0; poseRx = 0; peerDone = false; phases.Clear();
                byte[] koRawLocal = null;
                yield return Z53dWaitGuest(socket, test, () => peerEp, ep => peerEp = ep, () => {
                    test.Tick(true);
                    Z53dDrain(socket, true, test, ref peerEp, ref poseRx, ref readyRx, ref baseRx, ref invRx, ref koRx, ref koRawLocal, ref peerHello, ref peerAck, ref peerDone, phases);
                }, "G1", () => peerHello, () => peerAck, () => readyRx, () => poseRx, (h, a) => { peerHello = h; peerAck = a; });
                capturedKoRaw = koRawLocal;

                float g1End = Time.realtimeSinceStartup + 35f;
                while (!peerDone && Time.realtimeSinceStartup < g1End)
                {
                    test.Tick(true);
                    Z53dDrain(socket, true, test, ref peerEp, ref poseRx, ref readyRx, ref baseRx, ref invRx, ref koRx, ref capturedKoRaw, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
                VerifyZ53d(peerDone && capturedKoRaw != null && koRx >= 1, "host captured G1 raw Knockout bytes (koRx=" + koRx + ")");
                VerifyZ53d(test.GetGuestValleyPlortCount(2UL) == 0, "after G1 death host qs=0");
                VerifyZ53d(defAmmo.GetSlotCount(0) == 7, "host own inventory untouched after G1 death");
                Debug.Log("[Z53D] HOST AFTER_G1 qs=0 hostDef=" + defAmmo.GetSlotCount(0));

                test.ForgetPeer(2UL);
                // Reset host READY flag for G2
                peerEp = null; readyRx = 0; poseRx = 0; peerDone = false; phases.Clear();
                byte[] dummyKo = null;
                yield return Z53dWaitGuest(socket, test, () => peerEp, ep => peerEp = ep, () => {
                    test.Tick(true);
                    Z53dDrain(socket, true, test, ref peerEp, ref poseRx, ref readyRx, ref baseRx, ref invRx, ref koRx, ref dummyKo, ref peerHello, ref peerAck, ref peerDone, phases);
                }, "G2", () => peerHello, () => peerAck, () => readyRx, () => poseRx, (h, a) => { peerHello = h; peerAck = a; });
                // Wait for G2 to enter VALLEY and pull 1 real QUICKSILVER_PLORT
                float g2V = Time.realtimeSinceStartup + 25f;
                bool g2InV = false;
                while (!g2InV && Time.realtimeSinceStartup < g2V)
                {
                    drainTick();
                    while (phases.Count > 0) if (phases.Dequeue() == "G2_IN_VALLEY") g2InV = true;
                    yield return null;
                }
                VerifyZ53d(g2InV, "host saw G2_IN_VALLEY");
                yield return Z53EnterValleySafe(scene, tp, "host", drainTick, p => safePos = p);
                valAmmo.Clear();
                for (int i = 0; i < 5; i++) valAmmo.MaybeAddToSlot(Identifiable.Id.QUICKSILVER_PLORT, null);
                for (int i = 0; i < 12; i++) valAmmo.MaybeAddToSlot(Identifiable.Id.VALLEY_AMMO_1, null);
                tp.TeleportTo(safePos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                Vector3 plortPos = safePos + Vector3.right * 1.6f + Vector3.up * 0.4f;
                Vector3 g2PullPos = safePos + Vector3.right * 4.4f;
                GameObject plortObj = SRBehaviour.InstantiateActor(qsPrefab, RegionRegistry.RegionSetId.VALLEY, plortPos, Quaternion.identity, false);
                var pRb = plortObj.GetComponent<Rigidbody>();
                if (pRb != null) { pRb.velocity = Vector3.zero; pRb.angularVelocity = Vector3.zero; }
                long actorId = Identifiable.GetActorId(plortObj);
                Z53dSendPhase(socket, peerEp, string.Format("REPULL|{0}|{1:F2}|{2:F2}|{3:F2}|{4:F2}|{5:F2}|{6:F2}",
                    actorId, plortPos.x, plortPos.y, plortPos.z, g2PullPos.x, g2PullPos.y, g2PullPos.z));

                float g2End = Time.realtimeSinceStartup + 25f;
                while (!peerDone && Time.realtimeSinceStartup < g2End) { test.nextEntities = 0f; drainTick(); yield return null; }
                VerifyZ53d(peerDone && test.GetGuestValleyPlortCount(2UL) == 1, "host recorded G2 legitimate re-pull qs=1");
                Debug.Log("[Z53D] HOST AFTER_G2 qs=1 hostDef=" + defAmmo.GetSlotCount(0) + " hostVal0=" + valAmmo.GetSlotCount(0));
                // Return host to its real initial grounded HOME position so G3 immediately gets HOME Baseline
                tp.TeleportTo(hostHomePos, RegionRegistry.RegionSetId.HOME, Vector3.zero, false, false);
                float hHomeDl = Time.realtimeSinceStartup + 8f;
                while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.HOME && Time.realtimeSinceStartup < hHomeDl)
                { drainTick(); yield return null; }

                // ---- G3: new process receives qs=1 -> replay G1's raw Knockout through real ReceiveCoop ----
                test.ForgetPeer(2UL);
                peerEp = null; readyRx = 0; poseRx = 0; peerDone = false; phases.Clear();
                yield return Z53dWaitGuest(socket, test, () => peerEp, ep => peerEp = ep, () => {
                    test.Tick(true);
                    Z53dDrain(socket, true, test, ref peerEp, ref poseRx, ref readyRx, ref baseRx, ref invRx, ref koRx, ref dummyKo, ref peerHello, ref peerAck, ref peerDone, phases);
                }, "G3", () => peerHello, () => peerAck, () => readyRx, () => poseRx, (h, a) => { peerHello = h; peerAck = a; });

                float g3Ack = Time.realtimeSinceStartup + 15f;
                bool g3Got1 = false;
                while (!g3Got1 && Time.realtimeSinceStartup < g3Ack)
                {
                    drainTick();
                    while (phases.Count > 0) if (phases.Dequeue() == "G3_GOT_QS1") g3Got1 = true;
                    yield return null;
                }
                VerifyZ53d(g3Got1, "host confirmed G3 received qs=1 via real Ready/Baseline");

                // Replay G1's EXACT unmodified raw Knockout bytes through formal ReceiveCoop!
                CoopFrame replayed;
                VerifyZ53d(CoopFrame.TryDecode(capturedKoRaw, true, out replayed), "decoded G1 raw Knockout bytes");
                byte qsBeforeReplay = test.GetGuestValleyPlortCount(2UL);
                bool hadClearedBefore = test.clearedDeaths.ContainsKey(2UL);
                uint g1Epoch = (uint)replayed.Actor;
                uint g3Epoch = test.GetOrAssignConnEpoch(2UL);
                VerifyZ53d(g1Epoch > 0 && g3Epoch > g1Epoch, "connEpoch strictly advanced (" + g1Epoch + " -> " + g3Epoch + ")");
                test.ReceiveCoop(2UL, replayed);
                byte qsAfterReplay = test.GetGuestValleyPlortCount(2UL);
                bool hadClearedAfter = test.clearedDeaths.ContainsKey(2UL);
                Debug.Log("[Z53D] HOST STALE_REPLAY_AUDIT g1Epoch=" + g1Epoch + " g3Epoch=" + g3Epoch +
                    " qs=" + qsBeforeReplay + "->" + qsAfterReplay + " clearedPolluted=" + (!hadClearedBefore && hadClearedAfter));
                VerifyZ53d(qsBeforeReplay == 1 && qsAfterReplay == 1, "stale G1 Knockout REJECTED by connEpoch (qs stayed 1)");
                VerifyZ53d(!hadClearedBefore && !hadClearedAfter, "stale G1 Knockout did NOT pollute clearedDeaths");

                // Also send G1's stale Cleared(epoch=g1Epoch) to G3 so guest3 verifies rejection too!
                byte[] staleCleared = new CoopFrame { Action = CoopAction.Cleared, Session = test.session, Region = (int)RegionRegistry.RegionSetId.VALLEY, Sequence = replayed.Sequence, Actor = g1Epoch }.Encode();
                Z53dSend(socket, peerEp, Z53dCoop, staleCleared, true);

                // Tell G3 to verify localQs==1 then perform G3's FIRST legitimate death (seq=1, epoch=g3Epoch)!
                Z53dSendPhase(socket, peerEp, "REPLAY_RESULT|" + qsBeforeReplay + "|" + qsAfterReplay);
                float g3End = Time.realtimeSinceStartup + 35f;
                while (!peerDone && Time.realtimeSinceStartup < g3End) { drainTick(); yield return null; }
                VerifyZ53d(peerDone, "host saw G3 done after legitimate first death");
                VerifyZ53d(test.GetGuestValleyPlortCount(2UL) == 0, "G3 legitimate first death (seq=1, epoch=" + g3Epoch + ") cleared qs to 0");
                Debug.Log("[Z53D] HOST AFTER_G3 mode=" + scene.PlayerState.GetAmmoMode() + " hostDef=" + defAmmo.GetSlotCount(0) +
                    " hostVal0=" + valAmmo.GetSlotCount(0) + " g3Qs=" + test.GetGuestValleyPlortCount(2UL));
                VerifyZ53d(defAmmo.GetSlotCount(0) == 7, "host DEFAULT ROCK_PLORT=7 untouched across G1/G2/G3");
            }
            else
            {
                // Guest handshake with host
                float dl = Time.realtimeSinceStartup + 35f;
                float nextPing = 0f;
                while ((!peerHello || !peerAck) && Time.realtimeSinceStartup < dl)
                {
                    if (Time.realtimeSinceStartup >= nextPing)
                    {
                        Z53dSend(socket, null, Z53dHello, null);
                        if (peerHello) Z53dSend(socket, null, Z53dAck, null);
                        nextPing = Time.realtimeSinceStartup + 0.2f;
                    }
                    Z53dDrain(socket, false, test, ref peerEp, ref poseRx, ref readyRx, ref baseRx, ref invRx, ref koRx, ref capturedKoRaw, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
                VerifyZ53d(peerHello && peerAck, role + " handshake with host");
                for (int i = 0; i < 4; i++) { Z53dSend(socket, null, Z53dHello, null); Z53dSend(socket, null, Z53dAck, null); }

                // Real Ready / Baseline sync
                float syncDl = Time.realtimeSinceStartup + 8f;
                while (Time.realtimeSinceStartup < syncDl && (baseRx == 0 || !test.link.IsSynchronized))
                {
                    drainTick();
                    yield return null;
                }
                VerifyZ53d(baseRx > 0 && test.link.IsSynchronized, role + " got real Baseline (baseRx=" + baseRx + ")");

                Ammo defAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
                Ammo valAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);

                if (role == "guest1")
                {
                    defAmmo.Clear();
                    for (int i = 0; i < 9; i++) defAmmo.MaybeAddToSlot(Identifiable.Id.PINK_PLORT, null);
                    Vector3 hostHomePos = scene.Player.transform.position;
                Vector3 safePos = Vector3.zero;
                    yield return Z53EnterValleySafe(scene, tp, "guest1", drainTick, p => safePos = p);
                    foreach (AmmoModeTrigger t in UnityEngine.Object.FindObjectsOfType<AmmoModeTrigger>())
                    {
                        if (t != null && t.onEnter == PlayerState.AmmoMode.NIMBLE_VALLEY)
                        {
                            scene.Player.transform.position = t.transform.position;
                            yield return new WaitForFixedUpdate();
                            yield return new WaitForFixedUpdate();
                            break;
                        }
                    }
                    valAmmo.Clear();
                    for (int i = 0; i < 3; i++) valAmmo.MaybeAddToSlot(Identifiable.Id.QUICKSILVER_PLORT, null);
                    for (int i = 0; i < 15; i++) valAmmo.MaybeAddToSlot(Identifiable.Id.VALLEY_AMMO_1, null);
                    // Trigger real VALLEY fallthrough death
                    scene.Player.transform.position = new Vector3(-200f, 12f, -950f);
                    var pdh = scene.Player.GetComponent<PlayerDeathHandler>();
                    var dipF = AccessTools.Field(typeof(PlayerDeathHandler), "deathInProgress");
                    bool saw = false;
                    float w = Time.realtimeSinceStartup + 18f;
                    while (Time.realtimeSinceStartup < w)
                    {
                        drainTick();
                        bool dip = dipF != null && pdh != null && (bool)dipF.GetValue(pdh);
                        if (dip || (LockOnDeath.Instance != null && LockOnDeath.Instance.Locked())) saw = true;
                        if (saw && !dip && LockOnDeath.Instance != null && !LockOnDeath.Instance.Locked()) break;
                        yield return null;
                    }
                    float settle = Time.realtimeSinceStartup + 1.5f;
                    while (Time.realtimeSinceStartup < settle) { drainTick(); yield return null; }
                    VerifyZ53d(saw && defAmmo.GetSlotCount(0) == 0 && valAmmo.GetSlotCount(0) == 0 && valAmmo.GetSlotCount(1) == 0,
                        "guest1 died & cleared def=0 val=0,0");
                    Debug.Log("[Z53D] G1_DONE def=" + defAmmo.GetSlotCount(0) + " val0=" + valAmmo.GetSlotCount(0) + " val1=" + valAmmo.GetSlotCount(1));
                    Z53dSend(socket, null, Z53dDone, null);
                }
                else if (role == "guest2")
                {
                    float settle0 = Time.realtimeSinceStartup + 1.2f;
                    while (Time.realtimeSinceStartup < settle0) { drainTick(); yield return null; }
                    VerifyZ53d(defAmmo.GetSlotCount(0) == 0 && valAmmo.GetSlotCount(0) == 0,
                        "guest2 after G1 death received def=0 qs=0 (got def=" + defAmmo.GetSlotCount(0) + " qs=" + valAmmo.GetSlotCount(0) + ")");
                    Debug.Log("[Z53D] G2_INITIAL def=" + defAmmo.GetSlotCount(0) + " qs=" + valAmmo.GetSlotCount(0));

                    Vector3 hostHomePos = scene.Player.transform.position;
                Vector3 safePos = Vector3.zero;
                    yield return Z53EnterValleySafe(scene, tp, "guest2", drainTick, p => safePos = p);
                    foreach (AmmoModeTrigger t in UnityEngine.Object.FindObjectsOfType<AmmoModeTrigger>())
                    {
                        if (t != null && t.onEnter == PlayerState.AmmoMode.NIMBLE_VALLEY)
                        {
                            scene.Player.transform.position = t.transform.position;
                            yield return new WaitForFixedUpdate();
                            yield return new WaitForFixedUpdate();
                            break;
                        }
                    }
                    Z53dSendPhase(socket, null, "G2_IN_VALLEY");
                    string rpMsg = null;
                    float wr = Time.realtimeSinceStartup + 20f;
                    while (rpMsg == null && Time.realtimeSinceStartup < wr)
                    {
                        drainTick();
                        while (phases.Count > 0)
                        {
                            string ph = phases.Dequeue();
                            if (ph.StartsWith("REPULL|")) rpMsg = ph;
                        }
                        yield return null;
                    }
                    VerifyZ53d(rpMsg != null, "guest2 received REPULL");
                    var rp = rpMsg.Split('|');
                    long actorId = long.Parse(rp[1]);
                    Vector3 plortPos = new Vector3(float.Parse(rp[2]), float.Parse(rp[3]), float.Parse(rp[4]));
                    Vector3 g2PullPos = new Vector3(float.Parse(rp[5]), float.Parse(rp[6]), float.Parse(rp[7]));
                    tp.TeleportTo(g2PullPos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                    Physics.SyncTransforms();
                    MultiplayerProfile.SmokeInput = true;
                    float pDl = Time.realtimeSinceStartup + 12f;
                    while (Time.realtimeSinceStartup < pDl && valAmmo.GetSlotCount(0) < 1)
                    {
                        bool blk; Vector3 mp;
                        if (Z51TryGetMirrorPullBlocked(test.entities, actorId, out blk, out mp)) Z51AimAt(scene.Player, mp);
                        else Z51AimAt(scene.Player, plortPos);
                        drainTick();
                        yield return null;
                    }
                    MultiplayerProfile.SmokeInput = false;
                    VerifyZ53d(valAmmo.GetSlotCount(0) == 1, "guest2 legitimately active-pulled qs=1");
                    Debug.Log("[Z53D] G2_DONE qs=" + valAmmo.GetSlotCount(0));
                    Z53dSend(socket, null, Z53dDone, null);
                }
                else if (role == "guest3")
                {
                    float w1 = Time.realtimeSinceStartup + 6f;
                    while (Time.realtimeSinceStartup < w1 && valAmmo.GetSlotCount(0) < 1) { drainTick(); yield return null; }
                    VerifyZ53d(valAmmo.GetSlotCount(0) == 1, "guest3 received qs=1 via real Ready/Baseline (got " + valAmmo.GetSlotCount(0) + ")");
                    Debug.Log("[Z53D] G3_INITIAL qs=" + valAmmo.GetSlotCount(0) + " def=" + defAmmo.GetSlotCount(0));
                    Z53dSendPhase(socket, null, "G3_GOT_QS1");

                    string resMsg = null;
                    float w2 = Time.realtimeSinceStartup + 10f;
                    while (resMsg == null && Time.realtimeSinceStartup < w2)
                    {
                        drainTick();
                        while (phases.Count > 0)
                        {
                            string ph = phases.Dequeue();
                            if (ph.StartsWith("REPLAY_RESULT|")) resMsg = ph;
                        }
                        yield return null;
                    }
                    VerifyZ53d(resMsg != null, "guest3 received REPLAY_RESULT");
                    float settle = Time.realtimeSinceStartup + 0.8f;
                    while (Time.realtimeSinceStartup < settle) { drainTick(); yield return null; }
                    Debug.Log("[Z53D] G3_AFTER_REPLAY " + resMsg + " localQs=" + valAmmo.GetSlotCount(0) + " epoch=" + test.activeConnEpoch);
                    VerifyZ53d(valAmmo.GetSlotCount(0) == 1, "guest3 localQs stayed 1 after stale G1 Knockout/Cleared replay");

                    // Also test client-side stale Cleared rejection directly via ReceiveCoop
                    test.clearingBag = 99u;
                    test.ReceiveCoop(1UL, new CoopFrame { Action = CoopAction.Cleared, Session = test.session, Region = 2, Sequence = 99u, Actor = Math.Max(1u, test.activeConnEpoch - 1u) });
                    VerifyZ53d(test.clearingBag == 99u, "guest3 rejected stale Cleared with old connEpoch");
                    test.clearingBag = 0u;

                    // Perform G3's FIRST legitimate death (seq=1, new connEpoch) and verify it DOES clear!
                    Vector3 hostHomePos = scene.Player.transform.position;
                Vector3 safePos = Vector3.zero;
                    yield return Z53EnterValleySafe(scene, tp, "guest3", drainTick, p => safePos = p);
                    foreach (AmmoModeTrigger t in UnityEngine.Object.FindObjectsOfType<AmmoModeTrigger>())
                    {
                        if (t != null && t.onEnter == PlayerState.AmmoMode.NIMBLE_VALLEY)
                        {
                            scene.Player.transform.position = t.transform.position;
                            yield return new WaitForFixedUpdate();
                            yield return new WaitForFixedUpdate();
                            break;
                        }
                    }
                    scene.Player.transform.position = new Vector3(-200f, 12f, -950f);
                    var pdh3 = scene.Player.GetComponent<PlayerDeathHandler>();
                    var dipF3 = AccessTools.Field(typeof(PlayerDeathHandler), "deathInProgress");
                    bool saw3 = false;
                    float w3 = Time.realtimeSinceStartup + 18f;
                    while (Time.realtimeSinceStartup < w3)
                    {
                        drainTick();
                        bool dip = dipF3 != null && pdh3 != null && (bool)dipF3.GetValue(pdh3);
                        if (dip || (LockOnDeath.Instance != null && LockOnDeath.Instance.Locked())) saw3 = true;
                        if (saw3 && !dip && LockOnDeath.Instance != null && !LockOnDeath.Instance.Locked()) break;
                        yield return null;
                    }
                    float settle3 = Time.realtimeSinceStartup + 1.5f;
                    while (Time.realtimeSinceStartup < settle3) { drainTick(); yield return null; }
                    VerifyZ53d(saw3 && defAmmo.GetSlotCount(0) == 0 && valAmmo.GetSlotCount(0) == 0,
                        "guest3 legitimate first death (seq=1, new connEpoch) cleared def=0 qs=0");
                    Debug.Log("[Z53D] G3_AFTER_OWN_DEATH def=" + defAmmo.GetSlotCount(0) + " qs=" + valAmmo.GetSlotCount(0));
                    Z53dSend(socket, null, Z53dDone, null);
                }
            }

            MultiplayerProfile.SmokeInput = null;
            if (!isHost) guestSession = null;
            active = null;
        }

        private static IEnumerator Z53dWaitGuest(
            UdpClient socket,
            RanchSession test,
            Func<IPEndPoint> getEp,
            Action<IPEndPoint> setEp,
            Action drainFn,
            string label,
            Func<bool> getHello,
            Func<bool> getAck,
            Func<int> getReady,
            Func<int> getPose,
            Action<bool, bool> resetFlags)
        {
            resetFlags(false, false);
            float dl = Time.realtimeSinceStartup + 45f;
            float nextPing = 0f;
            while ((!getHello() || !getAck()) && Time.realtimeSinceStartup < dl)
            {
                drainFn();
                IPEndPoint ep = getEp();
                if (ep != null && Time.realtimeSinceStartup >= nextPing)
                {
                    Z53dSend(socket, ep, Z53dHello, null);
                    if (getHello()) Z53dSend(socket, ep, Z53dAck, null);
                    nextPing = Time.realtimeSinceStartup + 0.2f;
                }
                yield return null;
            }
            VerifyZ53d(getHello() && getAck(), "host handshake with " + label);
            IPEndPoint curEp = getEp();
            for (int i = 0; i < 4; i++) { Z53dSend(socket, curEp, Z53dHello, null); Z53dSend(socket, curEp, Z53dAck, null); }
            float syncDl = Time.realtimeSinceStartup + 8f;
            while (Time.realtimeSinceStartup < syncDl && (getReady() == 0 || getPose() == 0))
            {
                drainFn();
                yield return null;
            }
            VerifyZ53d(getReady() > 0 && getPose() > 0, "host got Ready+Pose from " + label + " (ready=" + getReady() + " pose=" + getPose() + ")");
        }
    }
}
