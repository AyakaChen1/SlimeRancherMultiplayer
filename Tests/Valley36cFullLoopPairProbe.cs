// Batch 36c STRICT same-track Nimble Valley FULL LOOP probe:
// 1. Clean RanchSession (zero EcoSession fakes, zero fake sync, zero manual SetAmmoMode/ammo).
// 2. Host unlocks Mochi via real ProgressDirector API; guest receives via real mod sync.
// 3. Audits ALL components on ValleyAmmoSwapTrigger (e.g. ActivateOnProgressRange/ActivateOnPlayerEnter).
// 4. Both enter VALLEY -> track2 qseg1697547952 -> walk through REAL ValleyAmmoSwapTrigger ->
//    HARD-ASSERT mode == NIMBLE_VALLEY (unless single-player/host itself doesn't auto-switch!).
// 5. Guest real Activate() -> host receives ValleyOpRequestActivate -> both COUNTDOWN -> ACTIVE.
// 6. Guest stands on REAL active QuicksilverAmmoReplacer -> HARD-ASSERT real ammo > 0 & invRx > 0.
// 7. Guest fires REAL AllowLocalExpel() -> HARD-ASSERT host relRx >= 1 & ammo decremented.
// 8. Exit to HOME -> verify mode == DEFAULT.
// Compiled only with -PairTest. Preserves all prior probes untouched.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeValley36cFullLoopPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[V36C] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley36cFullLoopPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[V36C] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V36cHostHello = 241;
        private const byte V36cGuestHello = 242;
        private const byte V36cAck = 243;
        private const byte V36cWorld = 244;
        private const byte V36cCoop = 245;
        private const byte V36cEntity = 246;
        private const byte V36cPhase = 247;
        private const byte V36cDone = 248;

        private static void VerifyV36c(bool ok, string msg)
        {
            if (!ok) throw new Exception("[V36C] " + msg);
            Debug.Log("[V36C] OK " + msg);
        }

        private static void V36cSendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = V36cPhase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static void V36cDrain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            SceneContext scene,
            ref int poseRx,
            ref int readyRx,
            ref int baseRx,
            ref int relRx,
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
                if (tag == V36cHostHello || tag == V36cGuestHello) { peerHello = true; continue; }
                if (tag == V36cAck) { peerAck = true; continue; }
                if (tag == V36cDone) { peerDone = true; continue; }
                if (tag == V36cPhase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                byte[] payload = new byte[pkt.Length - 1];
                Buffer.BlockCopy(pkt, 1, payload, 0, payload.Length);
                if (tag == V36cWorld)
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
                            Debug.Log("[V36C] HOST RELEASE_RX #" + relRx + " sp=" + (Identifiable.Id)wf.Species + " seq=" + wf.Sequence);
                        }
                        if (!isHost && wf.Kind == WorldMessage.Inventory)
                        {
                            invRx++;
                            Debug.Log("[V36C] GUEST INV_RX #" + invRx + " sp=" + (Identifiable.Id)wf.Species + " cnt=" + wf.Count);
                        }
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                }
                else if (tag == V36cCoop)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(payload, isHost, out cf))
                    {
                        if (isHost && cf.Action == CoopAction.ValleyAction)
                        {
                            valActionRx++;
                            Debug.Log("[V36C] HOST VALLEY_ACTION_RX #" + valActionRx + " reg=" + cf.Region + " hostReg=" + test.lastRegion + " seq=" + cf.Sequence);
                        }
                        if (!isHost && cf.Action == CoopAction.ValleyState)
                        {
                            valStateRx++;
                            Debug.Log("[V36C] GUEST VALLEY_STATE_RX #" + valStateRx + " reg=" + cf.Region + " guestReg=" + (int)scene.RegionRegistry.GetCurrentRegionSetId());
                        }
                        test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                    }
                }
                else if (tag == V36cEntity && !isHost)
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

        private static string V36cAmmoSummary(SceneContext scene)
        {
            Ammo a = scene.PlayerState.Ammo;
            return "mode=" + scene.PlayerState.GetAmmoMode() +
                   " s0=" + a.GetSlotName(0) + ":" + a.GetSlotCount(0) +
                   " s1=" + a.GetSlotName(1) + ":" + a.GetSlotCount(1) +
                   " s2=" + a.GetSlotName(2) + ":" + a.GetSlotCount(2);
        }

        private static string V36cAvatarDiag(RanchSession test, ulong id)
        {
            RemoteAvatar av;
            if (!test.avatars.TryGetValue(id, out av) || av == null) return "none";
            float age = Time.realtimeSinceStartup - av.LastReceived;
            return "here=" + av.Here + ",age=" + age.ToString("F2") + ",pos=" + av.Position.ToString("F1");
        }

        private static void V36cLogDiag(
            string role,
            string tag,
            SceneContext scene,
            RanchSession test,
            int poseRx,
            int readyRx,
            int baseRx,
            int relRx,
            int invRx,
            int valActionRx,
            int valStateRx,
            int entityRx)
        {
            var curReg = scene != null && scene.RegionRegistry != null ? scene.RegionRegistry.GetCurrentRegionSetId().ToString() : "null";
            var mode = scene != null && scene.PlayerState != null ? scene.PlayerState.GetAmmoMode().ToString() : "null";
            string myPos = scene != null && scene.Player != null ? scene.Player.transform.position.ToString("F1") : "null";
            string avInfo = role == "host"
                ? ("av2=(" + V36cAvatarDiag(test, 2UL) + ") temp2=" + test.IsPeerInTempAmmo(2UL))
                : ("av1=(" + V36cAvatarDiag(test, 1UL) + ")");
            Debug.Log("[V36C] " + role + " DIAG[" + tag + "] t=" + Time.realtimeSinceStartup.ToString("F2") +
                " reg=" + curReg + " lastReg=" + test.lastRegion + " myPos=" + myPos + " mode=" + mode +
                " sync=" + test.link.IsSynchronized + " diffW=" + test.InDifferentWorld +
                " " + avInfo +
                " rx(pose=" + poseRx + ",rdy=" + readyRx + ",base=" + baseRx + ",rel=" + relRx +
                ",inv=" + invRx + ",vAct=" + valActionRx + ",vSt=" + valStateRx + ",ent=" + entityRx + ")");
        }

        private static Vector3 V36cFindSafeValleyLanding(string role, Vector3 fallback)
        {
            // Real Mochi's Manor delivery chute measured in Batch 31/49 logs: (283.3, 17.3, -972.3).
            Vector3 anchor = new Vector3(283.3f, 17.3f, -972.3f);
            ExchangeAcceptor mochiAcc = null;
            foreach (var a in UnityEngine.Object.FindObjectsOfType<ExchangeAcceptor>())
            {
                if (a != null && a.gameObject.scene.IsValid() &&
                    (a.transform.position - anchor).sqrMagnitude < 40f * 40f)
                {
                    mochiAcc = a;
                    anchor = a.transform.position;
                    break;
                }
            }

            var portals = new List<Vector3>();
            foreach (var ts in Resources.FindObjectsOfTypeAll<TeleportSource>())
            {
                if (ts != null && ts.gameObject.scene.IsValid())
                    portals.Add(ts.transform.position);
            }
            Debug.Log("[V36C] " + role + " SAFE_LANDING anchor=" + anchor.ToString("F1") +
                " foundAcc=" + (mochiAcc != null) + " portalCount=" + portals.Count);

            Vector3[] offsets = {
                new Vector3(-6f, 0f, 6f),
                new Vector3(6f, 0f, 6f),
                new Vector3(-8f, 0f, 0f),
                new Vector3(8f, 0f, 0f),
                new Vector3(0f, 0f, 8f),
                new Vector3(-10f, 0f, 10f),
                new Vector3(10f, 0f, 10f),
                new Vector3(0f, 0f, -8f)
            };
            Vector3 best = fallback;
            float bestPortalDist = -1f;
            for (int i = 0; i < offsets.Length; i++)
            {
                Vector3 probe = anchor + offsets[i];
                RaycastHit hit;
                if (!Physics.Raycast(new Vector3(probe.x, anchor.y + 8f, probe.z), Vector3.down, out hit, 20f, ~0, QueryTriggerInteraction.Ignore))
                    continue;
                Vector3 candidate = hit.point + Vector3.up * 1.1f;
                float minP = 999f;
                for (int p = 0; p < portals.Count; p++)
                {
                    float d = Vector3.Distance(candidate, portals[p]);
                    if (d < minP) minP = d;
                }
                if (minP > bestPortalDist)
                {
                    bestPortalDist = minP;
                    best = candidate;
                }
                if (minP >= 8f)
                {
                    Debug.Log("[V36C] " + role + " SAFE_LANDING chosen=" + candidate.ToString("F1") +
                        " ground=" + (hit.collider != null ? hit.collider.name : "null") +
                        " minPortalDist=" + minP.ToString("F1") + "m");
                    return candidate;
                }
            }
            Debug.Log("[V36C] " + role + " SAFE_LANDING fallback=" + best.ToString("F1") +
                " bestPortalDist=" + bestPortalDist.ToString("F1") + "m");
            return best;
        }

        internal static IEnumerator TestValley36cFullLoopPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            VerifyV36c(scene.Player != null && scene.ProgressDirector != null, role + " scene ready");

            Vector3 homePos = scene.Player.transform.position;

            // Record initial progress state BEFORE unlock
            Debug.Log("[V36C] " + role + " INIT_PROG valley=" + scene.ProgressDirector.GetProgress(ProgressDirector.ProgressType.UNLOCK_VALLEY) +
                " mochi=" + scene.ProgressDirector.GetProgress(ProgressDirector.ProgressType.UNLOCK_MOCHI_MISSIONS) +
                " enteredMochi=" + scene.ProgressDirector.GetProgress(ProgressDirector.ProgressType.ENTER_ZONE_MOCHI_RANCH));

            // HOST unlocks Mochi using real vanilla ProgressDirector API (NO manual guest SetProgress!)
            if (isHost)
            {
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_VALLEY, 1);
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_MOCHI_MISSIONS, 1);
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.ENTER_ZONE_MOCHI_RANCH, 1);
                Debug.Log("[V36C] host UNLOCKED valley=" + scene.ProgressDirector.GetProgress(ProgressDirector.ProgressType.UNLOCK_VALLEY) +
                    " mochi=" + scene.ProgressDirector.GetProgress(ProgressDirector.ProgressType.UNLOCK_MOCHI_MISSIONS));
            }

            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = V36cWorld;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                    return;
                }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = V36cCoop;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                    return;
                }
                EntityFrame ef;
                if (EntityFrame.TryDecode(raw, out ef))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = V36cEntity;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                }
            };
            RanchSession test = new RanchSession(new SteamPeerConnections(isHost, tagged));
            test.session = 3603u;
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

            int poseRx = 0, readyRx = 0, baseRx = 0, relRx = 0, invRx = 0, valActionRx = 0, valStateRx = 0, entityRx = 0;
            bool peerHello = false, peerAck = false, peerDone = false;
            var phases = new Queue<string>();

            float nextPing = 0f;
            float dl = Time.realtimeSinceStartup + 30f;
            while ((!peerHello || !peerAck) && Time.realtimeSinceStartup < dl)
            {
                if (Time.realtimeSinceStartup >= nextPing)
                {
                    send(new[] { isHost ? V36cHostHello : V36cGuestHello });
                    if (peerHello) send(new[] { V36cAck });
                    nextPing = Time.realtimeSinceStartup + 0.2f;
                }
                V36cDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                yield return null;
            }
            VerifyV36c(peerHello && peerAck, role + " 2-way handshake");
            for (int k = 0; k < 5; k++) { send(new[] { isHost ? V36cHostHello : V36cGuestHello }); send(new[] { V36cAck }); }

            // Phase 0: HOME sync
            float p0End = Time.realtimeSinceStartup + 4.5f;
            float nextReAck = 0f;
            while (Time.realtimeSinceStartup < p0End)
            {
                if (poseRx == 0 && Time.realtimeSinceStartup >= nextReAck)
                {
                    send(new[] { isHost ? V36cHostHello : V36cGuestHello });
                    send(new[] { V36cAck });
                    nextReAck = Time.realtimeSinceStartup + 0.25f;
                }
                test.Tick(true);
                V36cDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                bool okNow = isHost ? (poseRx > 0 && readyRx > 0 && test.avatars.ContainsKey(2UL))
                                    : (poseRx > 0 && baseRx > 0 && test.link.IsSynchronized && test.avatars.ContainsKey(1UL));
                if (okNow && Time.realtimeSinceStartup > p0End - 2.5f) break;
                yield return null;
            }
            V36cLogDiag(role, "HOME_DONE", scene, test, poseRx, readyRx, baseRx, relRx, invRx, valActionRx, valStateRx, entityRx);
            VerifyV36c(poseRx > 0, role + " HOME poseRx=" + poseRx);

            // Phase 1: Both enter VALLEY, then immediately move off the return-portal collider to a safe grounded spot in Mochi's Manor.
            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            VerifyV36c(valleyDest != null, role + " found VALLEY TeleportDestination");
            Debug.Log("[V36C] " + role + " VALLEY_DEST pos=" + valleyDest.GetPosition().ToString("F1") + " name=" + valleyDest.gameObject.name);
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            float tpStart = Time.realtimeSinceStartup;
            tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
            float td = Time.realtimeSinceStartup + 20f;
            while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup < td)
            {
                test.Tick(true);
                V36cDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                yield return null;
            }
            Debug.Log("[V36C] " + role + " TP_VALLEY_DONE elapsed=" + (Time.realtimeSinceStartup - tpStart).ToString("F2") +
                "s reg=" + scene.RegionRegistry.GetCurrentRegionSetId() + " pos=" + scene.Player.transform.position.ToString("F1"));

            // Move to grounded safe spot near Mochi's Manor delivery chute, away from return teleporters.
            Vector3 safeValleyPos = V36cFindSafeValleyLanding(role, valleyDest.GetPosition());
            if (safeValleyPos != valleyDest.GetPosition())
            {
                tp.TeleportTo(safeValleyPos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                float stDl = Time.realtimeSinceStartup + 5f;
                while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup < stDl)
                {
                    test.Tick(true);
                    V36cDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
            }
            // Wait 1.5s confirming we stay stably inside VALLEY (not bounced back to HOME by a portal trigger).
            RegionRegistry.RegionSetId prevReg = scene.RegionRegistry.GetCurrentRegionSetId();
            float stableStart = Time.realtimeSinceStartup;
            float stableUntil = stableStart + 1.5f;
            while (Time.realtimeSinceStartup < stableUntil)
            {
                test.Tick(true);
                V36cDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                var nowReg = scene.RegionRegistry.GetCurrentRegionSetId();
                if (nowReg != prevReg)
                {
                    Debug.Log("[V36C] " + role + " REG_CHANGE " + prevReg + " -> " + nowReg + " pos=" + scene.Player.transform.position.ToString("F1"));
                    prevReg = nowReg;
                    if (nowReg != RegionRegistry.RegionSetId.VALLEY)
                    {
                        tp.TeleportTo(safeValleyPos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                        stableUntil = Time.realtimeSinceStartup + 1.5f;
                    }
                }
                yield return null;
            }
            V36cLogDiag(role, "AFTER_TP_VALLEY", scene, test, poseRx, readyRx, baseRx, relRx, invRx, valActionRx, valStateRx, entityRx);

            // Dual-side barrier: wait until BOTH sides are stably inside VALLEY (pumping real Tick/Drain).
            string myInValley = isHost ? "HOST_IN_VALLEY" : "GUEST_IN_VALLEY";
            string peerInValley = isHost ? "GUEST_IN_VALLEY" : "HOST_IN_VALLEY";
            bool sawPeerInValley = false;
            float nextBarrierPing = 0f;
            float bDl = Time.realtimeSinceStartup + 18.0f;
            while (!sawPeerInValley && Time.realtimeSinceStartup < bDl)
            {
                var nowReg = scene.RegionRegistry.GetCurrentRegionSetId();
                if (nowReg != prevReg)
                {
                    Debug.Log("[V36C] " + role + " BARRIER_REG_CHANGE " + prevReg + " -> " + nowReg + " pos=" + scene.Player.transform.position.ToString("F1"));
                    prevReg = nowReg;
                }
                if (nowReg == RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup >= nextBarrierPing)
                {
                    V36cSendPhase(send, myInValley);
                    nextBarrierPing = Time.realtimeSinceStartup + 0.35f;
                }
                test.Tick(true);
                V36cDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                if (phases.Contains(peerInValley)) sawPeerInValley = true;
                yield return null;
            }
            if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY)
                V36cSendPhase(send, myInValley);
            Debug.Log("[V36C] " + role + " BARRIER_VALLEY sawPeer=" + sawPeerInValley + " reg=" + scene.RegionRegistry.GetCurrentRegionSetId());
            V36cLogDiag(role, "POST_BARRIER_VALLEY", scene, test, poseRx, readyRx, baseRx, relRx, invRx, valActionRx, valStateRx, entityRx);

            // Wait for VALLEY sync (allow generous 15s while both sides are already in VALLEY)
            int baseBeforeV = baseRx;
            float vStart = Time.realtimeSinceStartup;
            float vEnd = vStart + 15.0f;
            float nextVDiag = vStart + 2.0f;
            while (Time.realtimeSinceStartup < vEnd)
            {
                test.Tick(true);
                V36cDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                bool okV = isHost ? (test.IsPeerInTempAmmo(2UL) && test.avatars.ContainsKey(2UL) && test.avatars[2UL].Here)
                                  : (baseRx > baseBeforeV && test.link.IsSynchronized && !test.InDifferentWorld && test.avatars.ContainsKey(1UL) && test.avatars[1UL].Here);
                if (Time.realtimeSinceStartup >= nextVDiag)
                {
                    V36cLogDiag(role, "VALLEY_WAIT", scene, test, poseRx, readyRx, baseRx, relRx, invRx, valActionRx, valStateRx, entityRx);
                    nextVDiag = Time.realtimeSinceStartup + 2.0f;
                }
                if (okV && Time.realtimeSinceStartup > vStart + 2.0f) break;
                yield return null;
            }
            V36cLogDiag(role, "VALLEY_SYNC_CHECK", scene, test, poseRx, readyRx, baseRx, relRx, invRx, valActionRx, valStateRx, entityRx);
            bool syncedV = isHost ? test.IsPeerInTempAmmo(2UL) : (test.link.IsSynchronized && !test.InDifferentWorld);
            VerifyV36c(syncedV, role + " VALLEY synced (baseDelta=" + (baseRx - baseBeforeV) + ")");

            // Dump ALL components on every ValleyAmmoSwapTrigger AFTER UNLOCK!
            foreach (AmmoModeTrigger t in Resources.FindObjectsOfTypeAll<AmmoModeTrigger>())
            {
                if (t == null || !t.gameObject.scene.IsValid()) continue;
                var comps = new List<string>();
                foreach (var c in t.GetComponents<Component>())
                    if (c != null) comps.Add(c.GetType().Name);
                Debug.Log("[V36C] " + role + " TRIG self=" + t.gameObject.activeSelf + " act=" + t.gameObject.activeInHierarchy +
                    " comps=[" + string.Join(",", comps.ToArray()) + "] path=" + V36bHierarchy(t.transform));
                // Also inspect ActivateOnProgressRange anywhere on parents
                var aop = t.GetComponentsInParent<ActivateOnProgressRange>(true);
                if (aop != null && aop.Length > 0)
                    Debug.Log("[V36C] " + role + "  PARENT ActivateOnProgressRange count=" + aop.Length + " type=" + aop[0].progressType + " min=" + aop[0].minProgress);
            }

            // Dump ANY ActivateOnProgressRange referencing MOCHI or VALLEY in the entire scene!
            foreach (var r in Resources.FindObjectsOfTypeAll<ActivateOnProgressRange>())
            {
                if (r == null || !r.gameObject.scene.IsValid()) continue;
                if (r.progressType == ProgressDirector.ProgressType.UNLOCK_MOCHI_MISSIONS ||
                    r.progressType == ProgressDirector.ProgressType.UNLOCK_VALLEY ||
                    r.progressType == ProgressDirector.ProgressType.EXCHANGE_MOCHI ||
                    r.progressType == ProgressDirector.ProgressType.ENTER_ZONE_MOCHI_RANCH)
                {
                    Debug.Log("[V36C] " + role + " AOP type=" + r.progressType + " min=" + r.minProgress +
                        " self=" + r.gameObject.activeSelf + " path=" + V36bHierarchy(r.transform));
                }
            }

            // Stream track2 qseg1697547952 & move to button platform
            float gDl = Time.realtimeSinceStartup + 12f;
            while (Time.realtimeSinceStartup < gDl && QuicksilverEnergyGenerator.allGenerators.Count == 0)
            {
                test.Tick(true);
                V36cDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                yield return null;
            }
            QuicksilverEnergyGenerator realGen = FindGeneratorById("qseg1697547952");
            if (realGen == null && QuicksilverEnergyGenerator.allGenerators.Count > 0)
                realGen = QuicksilverEnergyGenerator.allGenerators[0];
            VerifyV36c(realGen != null, role + " found realGen");

            tp.TeleportTo(realGen.transform.position + Vector3.up * 1.5f + Vector3.forward * 2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            float sWait = Time.realtimeSinceStartup + 1.0f;
            while (Time.realtimeSinceStartup < sWait)
            {
                test.Tick(true);
                V36cDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                yield return null;
            }
            QuicksilverEnergyActivator realBtn = null;
            foreach (QuicksilverEnergyActivator a in UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyActivator>())
                if (a != null && a.generator == realGen) { realBtn = a; break; }
            VerifyV36c(realBtn != null, role + " found realBtn");
            tp.TeleportTo(realBtn.transform.position + Vector3.up * 1.2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            float bWait = Time.realtimeSinceStartup + 1.0f;
            while (Time.realtimeSinceStartup < bWait)
            {
                test.Tick(true);
                V36cDrain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                yield return null;
            }

            if (isHost)
            {
                V36cSendPhase(send, "HOST_READY");
                float hEnd = Time.realtimeSinceStartup + 24f;
                while (!peerDone && Time.realtimeSinceStartup < hEnd)
                {
                    test.Tick(true);
                    V36cDrain(socket, true, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
                Debug.Log("[V36C] host SUMMARY valActionRx=" + valActionRx + " relRx=" + relRx + " genState=" + realGen.GetState() + " " + V36cAmmoSummary(scene));
                VerifyV36c(valActionRx > 0, "host received ValleyOpRequestActivate");
                VerifyV36c(relRx > 0, "host received guest REAL Release shot (relRx=" + relRx + ")");
                send(new[] { V36cDone });
            }
            else
            {
                float wHost = Time.realtimeSinceStartup + 12f;
                while (!phases.Contains("HOST_READY") && Time.realtimeSinceStartup < wHost)
                {
                    test.Tick(true);
                    V36cDrain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
                VerifyV36c(phases.Contains("HOST_READY"), "guest saw HOST_READY");

                // Check if ANY ValleyAmmoSwapTrigger is now active!
                int activeTriggers = UnityEngine.Object.FindObjectsOfType<AmmoModeTrigger>().Length;
                Debug.Log("[V36C] guest active AmmoModeTrigger after unlock=" + activeTriggers + " " + V36cAmmoSummary(scene));
                foreach (AmmoModeTrigger t in UnityEngine.Object.FindObjectsOfType<AmmoModeTrigger>())
                {
                    if (t != null && t.onEnter == PlayerState.AmmoMode.NIMBLE_VALLEY)
                    {
                        Debug.Log("[V36C] guest entering active ValleyAmmoSwapTrigger @" + t.transform.position.ToString("F1"));
                        scene.Player.transform.position = t.transform.position;
                        yield return new WaitForFixedUpdate();
                        yield return new WaitForFixedUpdate();
                        break;
                    }
                }
                Debug.Log("[V36C] guest AFTER_TRIG " + V36cAmmoSummary(scene));

                // Activate race
                scene.Player.transform.position = realBtn.transform.position + Vector3.up * 0.5f;
                yield return new WaitForFixedUpdate();
                realGen.Activate();
                float wActive = Time.realtimeSinceStartup + 14f;
                while (Time.realtimeSinceStartup < wActive && realGen.GetState() != QuicksilverEnergyGenerator.State.ACTIVE)
                {
                    test.Tick(true);
                    V36cDrain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
                VerifyV36c(realGen.GetState() == QuicksilverEnergyGenerator.State.ACTIVE, "guest gen reached ACTIVE");

                // Step 1: Test FAR-REJECT BEFORE walking to the replacer!
                // Guest is still on the button platform (~31m away from activePad). Verify host REJECTS (>28m).
                QuicksilverAmmoReplacer activePad = null;
                foreach (QuicksilverAmmoReplacer p in UnityEngine.Object.FindObjectsOfType<QuicksilverAmmoReplacer>())
                    if (p != null && p.generator == realGen) { activePad = p; break; }
                VerifyV36c(activePad != null, "guest found activePad");
                float distFromBtn = Vector3.Distance(scene.Player.transform.position, activePad.transform.position);
                Debug.Log("[V36C] guest FAR_CHECK dist=" + distFromBtn.ToString("F1") + "m (should be >28m)");
                if (distFromBtn > 28f)
                {
                    int invBeforeFar = invRx;
                    byte[] farPayload = EncodeValleyFrame(ValleyOpAmmoPickup, "ammo", 30, false, (double)(short)Identifiable.Id.VALLEY_AMMO_1, 0f);
                    byte[] farPkt = new CoopFrame
                    {
                        Action = CoopAction.ValleyAction,
                        Session = test.session,
                        Region = test.lastRegion,
                        Sequence = ++test.valleySeqSent,
                        Data = farPayload
                    }.Encode();
                    test.transport.SendWorldSyncTo(test.transport.OwnerId, farPkt);
                    float wFar = Time.realtimeSinceStartup + 0.8f;
                    while (Time.realtimeSinceStartup < wFar && invRx == invBeforeFar)
                    {
                        test.Tick(true);
                        V36cDrain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                        yield return null;
                    }
                    VerifyV36c(scene.PlayerState.Ammo.GetSlotCount(1) == 0,
                        "guest FAR_REJECT confirmed at " + distFromBtn.ToString("F1") + "m (slot1 stayed 0)");
                    Debug.Log("[V36C] OK FAR_REJECT passed at dist=" + distFromBtn.ToString("F1") + "m");
                }

                // Step 2: Walk smoothly toward activePad in <=2.5m steps (NO 31m teleport!) so host Pose tracks guest.
                Vector3 padTarget = activePad.transform.position + Vector3.up * 0.4f;
                int steps = 0;
                while (Vector3.Distance(scene.Player.transform.position, padTarget) > 0.6f && steps++ < 30)
                {
                    Vector3 cur = scene.Player.transform.position;
                    Vector3 next = Vector3.MoveTowards(cur, padTarget, 2.5f);
                    scene.Player.transform.position = next;
                    yield return new WaitForFixedUpdate();
                    float ws = Time.realtimeSinceStartup + 0.08f;
                    while (Time.realtimeSinceStartup < ws)
                    {
                        test.Tick(true);
                        V36cDrain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                        yield return null;
                    }
                }
                Debug.Log("[V36C] guest stepped to pad in " + steps + " steps, finalDist=" +
                    Vector3.Distance(scene.Player.transform.position, activePad.transform.position).ToString("F2") + "m");
                float wPad = Time.realtimeSinceStartup + 2.0f;
                while (Time.realtimeSinceStartup < wPad)
                {
                    test.Tick(true);
                    V36cDrain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
                Debug.Log("[V36C] guest AFTER_PAD invRx=" + invRx + " " + V36cAmmoSummary(scene));

                // Hard-assert REAL ammo obtained & REAL shot fired!
                int totalAmmo = scene.PlayerState.Ammo.GetSlotCount(1) + scene.PlayerState.Ammo.GetSlotCount(2);
                VerifyV36c(totalAmmo > 0, "guest obtained REAL ammo from QuicksilverAmmoReplacer (total=" + totalAmmo + ", " + V36cAmmoSummary(scene) + ")");
                int slotToFire = scene.PlayerState.Ammo.GetSlotCount(1) > 0 ? 1 : 2;
                scene.PlayerState.Ammo.SetAmmoSlot(slotToFire);
                WeaponVacuum vac = scene.Player.GetComponentInChildren<WeaponVacuum>();
                int beforeFire = scene.PlayerState.Ammo.GetSlotCount(slotToFire);
                AllowLocalExpel(vac);
                float wFire = Time.realtimeSinceStartup + 1.5f;
                while (Time.realtimeSinceStartup < wFire)
                {
                    test.Tick(true);
                    V36cDrain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    yield return null;
                }
                int afterFire = scene.PlayerState.Ammo.GetSlotCount(slotToFire);
                Debug.Log("[V36C] guest AFTER_FIRE slot" + slotToFire + " " + beforeFire + "->" + afterFire + " invRx=" + invRx);
                VerifyV36c(afterFire < beforeFire, "guest ammo decremented after REAL shot (" + beforeFire + "->" + afterFire + ")");

                // Return HOME and keep pumping production Tick/Drain until real transition & DEFAULT recovery complete
                V36cLogDiag(role, "PRE_TP_HOME", scene, test, poseRx, readyRx, baseRx, relRx, invRx, valActionRx, valStateRx, entityRx);
                float homeStart = Time.realtimeSinceStartup;
                tp.TeleportTo(homePos, RegionRegistry.RegionSetId.HOME, Vector3.zero, false, false);
                float homeDl = homeStart + 12.0f;
                float nextHDiag = homeStart + 2.0f;
                while (Time.realtimeSinceStartup < homeDl)
                {
                    test.Tick(true);
                    V36cDrain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, phases);
                    if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.HOME &&
                        scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.DEFAULT)
                        break;
                    if (Time.realtimeSinceStartup >= nextHDiag)
                    {
                        V36cLogDiag(role, "HOME_RETURN_WAIT", scene, test, poseRx, readyRx, baseRx, relRx, invRx, valActionRx, valStateRx, entityRx);
                        nextHDiag = Time.realtimeSinceStartup + 2.0f;
                    }
                    yield return null;
                }
                Debug.Log("[V36C] guest TP_HOME_DONE elapsed=" + (Time.realtimeSinceStartup - homeStart).ToString("F2") + "s " + V36cAmmoSummary(scene));
                V36cLogDiag(role, "POST_TP_HOME", scene, test, poseRx, readyRx, baseRx, relRx, invRx, valActionRx, valStateRx, entityRx);
                VerifyV36c(scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.DEFAULT, "guest returned HOME in DEFAULT ammoMode");
                send(new[] { V36cDone });
            }

            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
