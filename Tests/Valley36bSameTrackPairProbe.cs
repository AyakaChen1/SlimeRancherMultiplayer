// Batch 36b STRICT same-track Nimble Valley probe (ZERO EcoSession fakes!).
// Uses clean `new RanchSession(new SteamPeerConnections(isHost, tagged))`:
//   - NO fake Shopper avatar, NO fake Acknowledge/SetSnapshot, NO fake bag ammo,
//   - NO manual SetAmmoMode, NO manual OnTempAmmoPeerRegionChanged, NO hand-crafted Release.
// Hard-asserts bidirectional Pose, host peerTemp=True, guest Baseline/sync=True/hostHere=True.
// Walks real Mochi entrance -> inspects AmmoModeTrigger parent hierarchy & collider bounds ->
// same track qseg1697547952 -> guest real Activate() (verified on host!) -> real QuicksilverAmmoReplacer ->
// real AllowLocalExpel() consumption & host Release receipt.
// Compiled only with -PairTest. Preserves all prior probes untouched.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using HarmonyLib;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeValley36bSameTrackPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[V36B] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley36bSameTrackPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[V36B] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V36bHostHello = 231;
        private const byte V36bGuestHello = 232;
        private const byte V36bAck = 233;
        private const byte V36bWorld = 234;
        private const byte V36bCoop = 235;
        private const byte V36bEntity = 236;
        private const byte V36bPhase = 237;
        private const byte V36bDone = 238;

        private static void VerifyV36b(bool ok, string msg)
        {
            if (!ok) throw new Exception("[V36B] " + msg);
            Debug.Log("[V36B] OK " + msg);
        }

        private static void V36bSendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = V36bPhase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static string V36bHierarchy(Transform t)
        {
            var parts = new List<string>();
            int depth = 0;
            while (t != null && depth++ < 8)
            {
                parts.Add(t.name + (t.gameObject.activeSelf ? "(1)" : "(0)"));
                t = t.parent;
            }
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }

        private static void V36bDrain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            SceneContext scene,
            ref int poseRx,
            ref int readyRx,
            ref int baseRx,
            ref int relRx,
            ref int pullRx,
            ref int invRx,
            ref int valActionRx,
            ref int valStateRx,
            ref int entityRx,
            ref bool peerHello,
            ref bool peerAck,
            ref bool peerDone,
            Queue<string> phases)
        {
            while (socket.Available > 0)
            {
                IPEndPoint ep = null;
                byte[] pkt;
                try { pkt = socket.Receive(ref ep); } catch (SocketException) { break; }
                if (pkt == null || pkt.Length == 0) continue;
                byte tag = pkt[0];
                if (tag == V36bHostHello || tag == V36bGuestHello) { peerHello = true; continue; }
                if (tag == V36bAck) { peerAck = true; continue; }
                if (tag == V36bDone) { peerDone = true; continue; }
                if (tag == V36bPhase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                byte[] payload = new byte[pkt.Length - 1];
                Buffer.BlockCopy(pkt, 1, payload, 0, payload.Length);
                if (tag == V36bWorld)
                {
                    WorldFrame wf;
                    if (WorldFrame.TryDecode(payload, out wf))
                    {
                        if (wf.Kind == WorldMessage.Pose) poseRx++;
                        if (isHost && wf.Kind == WorldMessage.Ready) readyRx++;
                        if (!isHost && wf.Kind == WorldMessage.Baseline) baseRx++;
                        if (isHost && wf.Kind == WorldMessage.Release)
                        {
                            relRx++;
                            Debug.Log("[V36B] HOST RELEASE_RX #" + relRx + " sp=" + (Identifiable.Id)wf.Species + " seq=" + wf.Sequence);
                        }
                        if (isHost && wf.Kind == WorldMessage.Pull) pullRx++;
                        if (!isHost && wf.Kind == WorldMessage.Inventory)
                        {
                            invRx++;
                            Debug.Log("[V36B] GUEST INV_RX #" + invRx + " sp=" + (Identifiable.Id)wf.Species + " cnt=" + wf.Count);
                        }
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                }
                else if (tag == V36bCoop)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(payload, isHost, out cf))
                    {
                        if (isHost && cf.Action == CoopAction.ValleyAction)
                        {
                            valActionRx++;
                            Debug.Log("[V36B] HOST VALLEY_ACTION_RX #" + valActionRx + " reg=" + cf.Region + " hostReg=" + test.lastRegion + " seq=" + cf.Sequence);
                        }
                        if (!isHost && cf.Action == CoopAction.ValleyState)
                        {
                            valStateRx++;
                            Debug.Log("[V36B] GUEST VALLEY_STATE_RX #" + valStateRx + " reg=" + cf.Region + " guestReg=" + (int)scene.RegionRegistry.GetCurrentRegionSetId());
                        }
                        test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                    }
                }
                else if (tag == V36bEntity && !isHost)
                {
                    EntityFrame ef;
                    if (EntityFrame.TryDecode(payload, out ef))
                    {
                        entityRx++;
                        test.ReceiveEntities(ef);
                    }
                }
            }
        }

        private static string V36bDump(string label, RanchSession test, SceneContext scene, bool isHost)
        {
            int reg = (int)scene.RegionRegistry.GetCurrentRegionSetId();
            PlayerState.AmmoMode mode = scene.PlayerState.GetAmmoMode();
            Ammo a = scene.PlayerState.Ammo;
            string slots = "s0=" + a.GetSlotName(0) + ":" + a.GetSlotCount(0) +
                           " s1=" + a.GetSlotName(1) + ":" + a.GetSlotCount(1) +
                           " s2=" + a.GetSlotName(2) + ":" + a.GetSlotCount(2);
            string extra;
            if (isHost)
            {
                RemoteAvatar ga;
                bool has = test.avatars.TryGetValue(2UL, out ga);
                extra = "peerTemp=" + test.IsPeerInTempAmmo(2UL) + " hasGuestAv=" + has +
                        " guestHere=" + (has ? ga.Here.ToString() : "n/a") +
                        " guestReg=" + (has ? ga.Region.ToString() : "n/a");
            }
            else
            {
                RemoteAvatar ha;
                bool has = test.avatars.TryGetValue(1UL, out ha);
                extra = "inDiff=" + test.InDifferentWorld + " sync=" + test.link.IsSynchronized +
                        " hasHostAv=" + has + " hostHere=" + (has ? ha.Here.ToString() : "n/a") +
                        " hostReg=" + (has ? ha.Region.ToString() : "n/a");
            }
            string s = "[V36B] " + label + " reg=" + reg + " mode=" + mode + " " + slots + " " + extra;
            Debug.Log(s);
            return s;
        }

        internal static IEnumerator TestValley36bSameTrackPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            VerifyV36b(scene.Player != null && scene.RegionRegistry != null, role + " scene ready");

            // CLEAN RanchSession — ZERO EcoSession fake avatars, ZERO fake Acknowledge/SetSnapshot, ZERO fake ammo!
            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = V36bWorld;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                    return;
                }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = V36bCoop;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                    return;
                }
                EntityFrame ef;
                if (EntityFrame.TryDecode(raw, out ef))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = V36bEntity;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                }
            };
            RanchSession test = new RanchSession(new SteamPeerConnections(isHost, tagged));
            test.session = 3602u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            active = test;
            if (!isHost)
            {
                GuestVacuumActive = true;
                guestSession = test;
                test.guestProfile = true;
            }
            else
            {
                GuestVacuumActive = false;
                guestSession = null;
            }

            int poseRx = 0, readyRx = 0, baseRx = 0, relRx = 0, pullRx = 0, invRx = 0, valActionRx = 0, valStateRx = 0, entityRx = 0;
            bool peerHello = false, peerAck = false, peerDone = false;
            var phases = new Queue<string>();

            // Strict 2-way handshake (Hello <-> Ack) so neither side drops the first packets!
            float nextPing = 0f;
            float dl = Time.realtimeSinceStartup + 30f;
            while ((!peerHello || !peerAck) && Time.realtimeSinceStartup < dl)
            {
                if (Time.realtimeSinceStartup >= nextPing)
                {
                    send(new[] { isHost ? V36bHostHello : V36bGuestHello });
                    if (peerHello) send(new[] { V36bAck });
                    nextPing = Time.realtimeSinceStartup + 0.2f;
                }
                V36bDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                yield return null;
            }
            VerifyV36b(peerHello && peerAck, role + " 2-way UDP handshake complete");
            for (int k = 0; k < 5; k++) { send(new[] { isHost ? V36bHostHello : V36bGuestHello }); send(new[] { V36bAck }); }

            // Phase 0: HOME bidirectional sync (HARD ASSERT real Pose + Ready + Baseline + sync=True!)
            float p0End = Time.realtimeSinceStartup + 4.5f;
            float nextReAck = 0f;
            while (Time.realtimeSinceStartup < p0End)
            {
                if (poseRx == 0 && Time.realtimeSinceStartup >= nextReAck)
                {
                    send(new[] { isHost ? V36bHostHello : V36bGuestHello });
                    send(new[] { V36bAck });
                    nextReAck = Time.realtimeSinceStartup + 0.25f;
                }
                test.Tick(true);
                V36bDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                bool okNow = isHost ? (poseRx > 0 && readyRx > 0 && test.avatars.ContainsKey(2UL))
                                    : (poseRx > 0 && baseRx > 0 && test.link.IsSynchronized && test.avatars.ContainsKey(1UL));
                if (okNow && Time.realtimeSinceStartup > p0End - 2.0f) break;
                yield return null;
            }
            V36bDump(role + " HOME_SYNC", test, scene, isHost);
            VerifyV36b(poseRx > 0, role + " received real Pose in HOME (poseRx=" + poseRx + ")");
            if (isHost)
            {
                VerifyV36b(readyRx > 0, "host received guest Ready in HOME (readyRx=" + readyRx + ")");
                VerifyV36b(test.avatars.ContainsKey(2UL) && test.avatars[2UL].Here, "host has real guest avatar Here=True");
            }
            else
            {
                VerifyV36b(baseRx > 0, "guest received real Baseline in HOME (baseRx=" + baseRx + ")");
                VerifyV36b(test.link.IsSynchronized, "guest naturally reached sync=True in HOME");
                VerifyV36b(test.avatars.ContainsKey(1UL) && test.avatars[1UL].Here, "guest has real host avatar Here=True");
            }

            // Phase 1: Both enter real VALLEY via Mochi entrance TeleportDestination
            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            VerifyV36b(valleyDest != null, role + " found VALLEY TeleportDestination");
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
            float td = Time.realtimeSinceStartup + 20f;
            while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup < td)
            {
                test.Tick(true);
                V36bDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                yield return null;
            }
            VerifyV36b(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY, role + " entered VALLEY");

            // Wait for natural VALLEY re-sync (peerTemp=True on host, sync=True + hostHere=True on guest!)
            int baseBeforeV = baseRx;
            float vSyncEnd = Time.realtimeSinceStartup + 6.0f;
            while (Time.realtimeSinceStartup < vSyncEnd)
            {
                test.Tick(true);
                V36bDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                bool okV = isHost ? (test.IsPeerInTempAmmo(2UL) && test.avatars.ContainsKey(2UL) && test.avatars[2UL].Here)
                                  : (baseRx > baseBeforeV && test.link.IsSynchronized && !test.InDifferentWorld && test.avatars.ContainsKey(1UL) && test.avatars[1UL].Here);
                if (okV && Time.realtimeSinceStartup > vSyncEnd - 4.0f) break;
                yield return null;
            }
            V36bDump(role + " VALLEY_SYNC", test, scene, isHost);
            if (isHost)
            {
                VerifyV36b(test.avatars.ContainsKey(2UL) && test.avatars[2UL].Here && test.avatars[2UL].Region == 2,
                    "host sees real guest Pose in VALLEY (reg=2)");
                VerifyV36b(test.IsPeerInTempAmmo(2UL), "host naturally set peerTemp=True from guest Pose(reg=2)");
            }
            else
            {
                VerifyV36b(baseRx > baseBeforeV && test.link.IsSynchronized && !test.InDifferentWorld,
                    "guest naturally re-synced in VALLEY (baseDelta=" + (baseRx - baseBeforeV) + " sync=" + test.link.IsSynchronized + " inDiff=" + test.InDifferentWorld + ")");
                VerifyV36b(test.avatars.ContainsKey(1UL) && test.avatars[1UL].Here && test.avatars[1UL].Region == 2,
                    "guest sees real host avatar Here=True reg=2 in VALLEY");
            }

            // Phase 2: Inspect ALL AmmoModeTrigger hierarchies & colliders on BOTH host and guest!
            var allTrigs = new List<AmmoModeTrigger>();
            foreach (AmmoModeTrigger t in Resources.FindObjectsOfTypeAll<AmmoModeTrigger>())
                if (t != null && t.gameObject.scene.IsValid()) allTrigs.Add(t);
            allTrigs.Sort((a, b) => Vector3.Distance(a.transform.position, scene.Player.transform.position).CompareTo(Vector3.Distance(b.transform.position, scene.Player.transform.position)));
            for (int i = 0; i < allTrigs.Count; i++)
            {
                AmmoModeTrigger t = allTrigs[i];
                Collider c = t.GetComponent<Collider>();
                string cInfo = c == null ? "noCol" : (c.GetType().Name + " trig=" + c.isTrigger + " ctr=" + c.bounds.center.ToString("F1") + " size=" + c.bounds.size.ToString("F1"));
                Debug.Log("[V36B] " + role + " TRIG[" + i + "] enter=" + t.onEnter + " exit=" + t.onExit + " act=" + t.gameObject.activeInHierarchy +
                    " self=" + t.gameObject.activeSelf +
                    " dist=" + Vector3.Distance(t.transform.position, scene.Player.transform.position).ToString("F1") +
                    " col=(" + cInfo + ") path=" + V36bHierarchy(t.transform));
            }

            // Move both onto real track2 (qseg1697547952) button platform via Mochi entrance trigger!
            AmmoModeTrigger mochiTrig = allTrigs.Count > 0 ? allTrigs[0] : null;
            if (mochiTrig != null && !isHost)
            {
                Debug.Log("[V36B] guest walking into nearest Mochi AmmoModeTrigger pos=" + mochiTrig.transform.position.ToString("F1"));
                scene.Player.transform.position = mochiTrig.transform.position;
                yield return new WaitForFixedUpdate();
                float wt = Time.realtimeSinceStartup + 1.5f;
                while (Time.realtimeSinceStartup < wt)
                {
                    test.Tick(true);
                    V36bDrain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
                V36bDump("guest AFTER_MOCHI_TRIG", test, scene, false);
            }

            // Stream track2 generator & stand on real button
            float gDl = Time.realtimeSinceStartup + 12f;
            while (Time.realtimeSinceStartup < gDl && QuicksilverEnergyGenerator.allGenerators.Count == 0)
            {
                test.Tick(true);
                V36bDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                yield return null;
            }
            QuicksilverEnergyGenerator realGen = FindGeneratorById("qseg1697547952");
            if (realGen == null && QuicksilverEnergyGenerator.allGenerators.Count > 0)
                realGen = QuicksilverEnergyGenerator.allGenerators[0];
            VerifyV36b(realGen != null, role + " found realGen");

            tp.TeleportTo(realGen.transform.position + Vector3.up * 1.5f + Vector3.forward * 2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            float sWait = Time.realtimeSinceStartup + 1.0f;
            while (Time.realtimeSinceStartup < sWait)
            {
                test.Tick(true);
                V36bDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                yield return null;
            }
            QuicksilverEnergyActivator realBtn = null;
            foreach (QuicksilverEnergyActivator a in UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyActivator>())
                if (a != null && a.generator == realGen) { realBtn = a; break; }
            VerifyV36b(realBtn != null, role + " found realBtn on " + realGen.id);
            tp.TeleportTo(realBtn.transform.position + Vector3.up * 1.2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            float bWait = Time.realtimeSinceStartup + 1.2f;
            while (Time.realtimeSinceStartup < bWait)
            {
                test.Tick(true);
                V36bDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                yield return null;
            }

            if (isHost)
            {
                V36bSendPhase(send, "HOST_ON_BTN");
                float hEnd = Time.realtimeSinceStartup + 22f;
                QuicksilverEnergyGenerator.State lastSt = realGen.GetState();
                Debug.Log("[V36B] host gen initial state=" + lastSt);
                while (!peerDone && Time.realtimeSinceStartup < hEnd)
                {
                    test.Tick(true);
                    V36bDrain(socket, true, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    QuicksilverEnergyGenerator.State curSt = realGen.GetState();
                    if (curSt != lastSt)
                    {
                        lastSt = curSt;
                        Debug.Log("[V36B] host gen state -> " + curSt);
                    }
                    yield return null;
                }
                V36bDump("host END", test, scene, true);
                Debug.Log("[V36B] host SUMMARY poseRx=" + poseRx + " readyRx=" + readyRx + " valActionRx=" + valActionRx +
                    " relRx=" + relRx + " pullRx=" + pullRx + " finalGenState=" + realGen.GetState() + " peerTemp=" + test.IsPeerInTempAmmo(2UL));
                VerifyV36b(valActionRx > 0, "host received guest ValleyOpRequestActivate (valActionRx=" + valActionRx + ")");
                send(new[] { V36bDone });
            }
            else
            {
                float wHost = Time.realtimeSinceStartup + 12f;
                while (!phases.Contains("HOST_ON_BTN") && Time.realtimeSinceStartup < wHost)
                {
                    test.Tick(true);
                    V36bDrain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
                VerifyV36b(phases.Contains("HOST_ON_BTN"), "guest confirmed host on same track button");

                // Guest presses real button (prefix returns false by design because it forwards request to host!)
                bool prefixRet = realGen.Activate();
                Debug.Log("[V36B] guest Activate() prefixReturned=" + prefixRet + " (expected false, forwarding to host)");

                // Wait for real COUNTDOWN -> ACTIVE from host
                float wActive = Time.realtimeSinceStartup + 14f;
                QuicksilverEnergyGenerator.State lastSt = realGen.GetState();
                while (Time.realtimeSinceStartup < wActive && lastSt != QuicksilverEnergyGenerator.State.ACTIVE)
                {
                    test.Tick(true);
                    V36bDrain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    QuicksilverEnergyGenerator.State curSt = realGen.GetState();
                    if (curSt != lastSt)
                    {
                        lastSt = curSt;
                        Debug.Log("[V36B] guest gen state -> " + curSt);
                    }
                    yield return null;
                }
                Debug.Log("[V36B] guest after wait genState=" + realGen.GetState() + " valStateRx=" + valStateRx);
                V36bDump("guest AFTER_ACTIVATE", test, scene, false);

                // Check AmmoModeTrigger state AFTER arriving on track2 AND check activePad details!
                for (int i = 0; i < allTrigs.Count; i++)
                {
                    AmmoModeTrigger t = allTrigs[i];
                    if (t == null) continue;
                    Debug.Log("[V36B] guest TRIG_ON_TRACK[" + i + "] act=" + t.gameObject.activeInHierarchy + " self=" + t.gameObject.activeSelf + " path=" + V36bHierarchy(t.transform));
                }

                // Walk onto active QuicksilverAmmoReplacer (NO manual ammo injection!)
                QuicksilverAmmoReplacer activePad = null;
                foreach (QuicksilverAmmoReplacer p in UnityEngine.Object.FindObjectsOfType<QuicksilverAmmoReplacer>())
                    if (p != null && p.generator == realGen) { activePad = p; break; }
                string padInfo = "null";
                if (activePad != null)
                {
                    MethodInfo isReadyM = AccessTools.Method(typeof(QuicksilverAmmoReplacer), "IsReady");
                    bool ready = isReadyM != null && (bool)isReadyM.Invoke(activePad, null);
                    Collider pc = activePad.GetComponent<Collider>();
                    padInfo = activePad.name + "@" + activePad.transform.position.ToString("F1") + " ready=" + ready +
                              " genState=" + activePad.generator.GetState() +
                              " col=" + (pc == null ? "null" : (pc.GetType().Name + ",trig=" + pc.isTrigger + ",ctr=" + pc.bounds.center.ToString("F1") + ",sz=" + pc.bounds.size.ToString("F1")));
                }
                Debug.Log("[V36B] guest activePad=" + padInfo);
                if (activePad != null)
                {
                    scene.Player.transform.position = activePad.transform.position + Vector3.up * 0.4f;
                    yield return new WaitForFixedUpdate();
                    yield return new WaitForFixedUpdate();
                    float wPad = Time.realtimeSinceStartup + 2.0f;
                    while (Time.realtimeSinceStartup < wPad)
                    {
                        test.Tick(true);
                        V36bDrain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                        yield return null;
                    }
                }
                V36bDump("guest AFTER_REPLACER", test, scene, false);

                WeaponVacuum vac = scene.Player.GetComponentInChildren<WeaponVacuum>();
                bool hasSel = scene.PlayerState.Ammo.HasSelectedAmmo();
                if (hasSel) AllowLocalExpel(vac);
                float wExp = Time.realtimeSinceStartup + 1.0f;
                while (Time.realtimeSinceStartup < wExp)
                {
                    test.Tick(true);
                    V36bDrain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
                Debug.Log("[V36B] guest SUMMARY poseRx=" + poseRx + " baseRx=" + baseRx + " entityRx=" + entityRx +
                    " valStateRx=" + valStateRx + " invRx=" + invRx + " mode=" + scene.PlayerState.GetAmmoMode() +
                    " hasSelected=" + hasSel + " sync=" + test.link.IsSynchronized + " inDiff=" + test.InDifferentWorld);
                send(new[] { V36bDone });
            }

            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
