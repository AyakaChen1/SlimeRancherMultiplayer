// Batch 51 STRICT real guest active-pull QUICKSILVER_PLORT probe.
// Reuses Batch 49/50 safe valley landing, natural NIMBLE_VALLEY trigger switch, and Batch 29b's
// MultiplayerProfile.SmokeInput hold-vac simulation so traffic flows through the real pipeline:
// Tick -> FindPullTargets -> UDP Pull -> Host Receive -> EntityMirrors.Pull -> personal sync.
// Host stands CLOSER to the plort than guest without pulling, verifying active pull beats
// proximity-based expiry auto-collect, and verifies zero double-count after native expiry.
// NEVER calls TryHostGuestClaimQuicksilver directly, NEVER forges Pull packets, NEVER alters timer.
// Compiled only with -PairTest. Preserves all prior probes untouched.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeValley51QsPullPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[Z51] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley51QsPullPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[Z51] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte Z51Hello = 201;
        private const byte Z51Ack = 202;
        private const byte Z51World = 203;
        private const byte Z51Coop = 204;
        private const byte Z51Entity = 205;
        private const byte Z51Phase = 206;
        private const byte Z51Done = 207;

        private static void VerifyZ51(bool ok, string msg)
        {
            if (!ok) throw new Exception("[Z51] " + msg);
            Debug.Log("[Z51] OK " + msg);
        }

        private static void Z51SendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = Z51Phase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static void Z51AimAt(GameObject player, Vector3 target)
        {
            var fpCam = player != null ? player.GetComponentInChildren<vp_FPCamera>() : null;
            Vector3 eye = Camera.main != null ? Camera.main.transform.position : (player != null ? player.transform.position + Vector3.up * 1.4f : Vector3.zero);
            Vector3 look = target - eye;
            if (look.sqrMagnitude <= 0.001f) return;
            Quaternion q = Quaternion.LookRotation(look.normalized, Vector3.up);
            Vector3 euler = q.eulerAngles;
            float pitch = euler.x > 180f ? euler.x - 360f : euler.x;
            if (fpCam != null) { fpCam.Yaw = euler.y; fpCam.Pitch = pitch; }
            if (player != null) player.transform.rotation = Quaternion.Euler(0f, euler.y, 0f);
            if (Camera.main != null) Camera.main.transform.rotation = q;
        }

        private static void Z51Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            ref int poseRx,
            ref int pullRx,
            ref int invRx,
            ref int baseRx,
            ref int entityRx,
            ref bool peerHello,
            ref bool peerAck,
            ref bool peerDone,
            long watchActorId,
            ref int pullWatchRx,
            Queue<string> phases)
        {
            while (socket.Available > 0)
            {
                IPEndPoint ep = null;
                byte[] pkt;
                try { pkt = socket.Receive(ref ep); } catch (SocketException) { break; }
                if (pkt == null || pkt.Length == 0) continue;
                byte tag = pkt[0];
                if (tag == Z51Hello) { peerHello = true; continue; }
                if (tag == Z51Ack) { peerAck = true; continue; }
                if (tag == Z51Done) { peerDone = true; continue; }
                if (tag == Z51Phase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                byte[] payload = new byte[pkt.Length - 1];
                Buffer.BlockCopy(pkt, 1, payload, 0, payload.Length);
                if (tag == Z51World)
                {
                    WorldFrame wf;
                    if (WorldFrame.TryDecode(payload, out wf))
                    {
                        if (wf.Kind == WorldMessage.Pose) poseRx++;
                        if (!isHost && wf.Kind == WorldMessage.Baseline) baseRx++;
                        if (isHost && wf.Kind == WorldMessage.Pull)
                        {
                            pullRx++;
                            if (watchActorId != 0 && wf.Actor == watchActorId)
                            {
                                pullWatchRx++;
                                if (pullWatchRx <= 5 || pullWatchRx % 10 == 0)
                                    Debug.Log("[Z51] HOST PULL_RX #" + pullWatchRx + " actor=" + wf.Actor);
                            }
                        }
                        if (!isHost && wf.Kind == WorldMessage.Inventory)
                        {
                            invRx++;
                            Debug.Log("[Z51] GUEST INV_RX #" + invRx + " sp=" + (Identifiable.Id)wf.Species + " cnt=" + wf.Count + " seq=" + wf.Sequence);
                        }
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                }
                else if (tag == Z51Coop)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(payload, isHost, out cf))
                        test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                }
                else if (tag == Z51Entity && !isHost)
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

        private static bool Z51TryGetMirrorPullBlocked(EntityMirrors em, long id, out bool blocked, out Vector3 pos)
        {
            blocked = true;
            pos = Vector3.zero;
            var dict = V29bMirrorsField.GetValue(em) as IDictionary;
            if (dict == null || !dict.Contains(id)) return false;
            object val = dict[id];
            if (val == null) return false;
            var rtF = val.GetType().GetField("Root", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            var pbF = val.GetType().GetField("PullBlocked", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            GameObject root = rtF != null ? rtF.GetValue(val) as GameObject : null;
            if (root == null) return false;
            pos = root.transform.position;
            blocked = pbF != null && (bool)pbF.GetValue(val);
            return true;
        }

        internal static IEnumerator TestValley51QsPullPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            VerifyZ51(scene.Player != null && scene.ProgressDirector != null, role + " scene ready");

            // Check vanilla prefab capabilities first
            GameObject qsPrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.QUICKSILVER_PLORT);
            VerifyZ51(qsPrefab != null, role + " QUICKSILVER_PLORT prefab found");
            var pfVac = qsPrefab.GetComponent<Vacuumable>();
            var pfCol = qsPrefab.GetComponent<QuicksilverPlortCollector>();
            var pfRb = qsPrefab.GetComponent<Rigidbody>();
            Debug.Log("[Z51] " + role + " PREFAB supports=" + EntityMirrors.Supports(Identifiable.Id.QUICKSILVER_PLORT) +
                " vac=" + (pfVac != null) + " vacSize=" + (pfVac != null ? pfVac.size.ToString() : "none") +
                " vacEn=" + (pfVac != null && pfVac.enabled) + " canCap=" + (pfVac != null && pfVac.canCapture()) +
                " rb=" + (pfRb != null) + " kin=" + (pfRb != null && pfRb.isKinematic) +
                " hasCollector=" + (pfCol != null));

            if (isHost)
            {
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_VALLEY, 1);
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_MOCHI_MISSIONS, 1);
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.ENTER_ZONE_MOCHI_RANCH, 1);
            }

            int guestPullSent = 0;
            long watchActorId = 0;
            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    if (!isHost && wf.Kind == WorldMessage.Pull && watchActorId != 0 && wf.Actor == watchActorId)
                        guestPullSent++;
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = Z51World;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                    return;
                }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = Z51Coop;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                    return;
                }
                EntityFrame ef;
                if (EntityFrame.TryDecode(raw, out ef))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = Z51Entity;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                }
            };

            RanchSession test = new RanchSession(new SteamPeerConnections(isHost, tagged));
            test.session = 5101u;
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

            int poseRx = 0, pullRx = 0, invRx = 0, baseRx = 0, entityRx = 0, pullWatchRx = 0;
            bool peerHello = false, peerAck = false, peerDone = false;
            var phases = new Queue<string>();

            float nextPing = 0f;
            float dl = Time.realtimeSinceStartup + 30f;
            while ((!peerHello || !peerAck) && Time.realtimeSinceStartup < dl)
            {
                if (Time.realtimeSinceStartup >= nextPing)
                {
                    send(new[] { Z51Hello });
                    if (peerHello) send(new[] { Z51Ack });
                    nextPing = Time.realtimeSinceStartup + 0.2f;
                }
                Z51Drain(socket, isHost, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                yield return null;
            }
            VerifyZ51(peerHello && peerAck, role + " 2-way handshake");
            for (int k = 0; k < 5; k++) { send(new[] { Z51Hello }); send(new[] { Z51Ack }); }

            // Phase 0: HOME sync
            float p0End = Time.realtimeSinceStartup + 4.0f;
            while (Time.realtimeSinceStartup < p0End)
            {
                test.Tick(true);
                Z51Drain(socket, isHost, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                bool okNow = isHost ? (poseRx > 0 && test.avatars.ContainsKey(2UL))
                                    : (poseRx > 0 && baseRx > 0 && test.link.IsSynchronized && test.avatars.ContainsKey(1UL));
                if (okNow && Time.realtimeSinceStartup > p0End - 2.0f) break;
                yield return null;
            }
            VerifyZ51(poseRx > 0, role + " HOME poseRx=" + poseRx);

            // Phase 1: Safe entry into VALLEY (reuse Batch 49 helper)
            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            VerifyZ51(valleyDest != null, role + " found VALLEY TeleportDestination");
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
            float td = Time.realtimeSinceStartup + 20f;
            while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup < td)
            {
                test.Tick(true);
                Z51Drain(socket, isHost, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                yield return null;
            }
            Vector3 safeValleyPos = V36cFindSafeValleyLanding(role, valleyDest.GetPosition());
            if (safeValleyPos != valleyDest.GetPosition())
            {
                tp.TeleportTo(safeValleyPos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                float stDl = Time.realtimeSinceStartup + 5f;
                while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup < stDl)
                {
                    test.Tick(true);
                    Z51Drain(socket, isHost, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                    yield return null;
                }
            }
            float stableUntil = Time.realtimeSinceStartup + 1.5f;
            while (Time.realtimeSinceStartup < stableUntil)
            {
                test.Tick(true);
                Z51Drain(socket, isHost, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                if (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY)
                {
                    tp.TeleportTo(safeValleyPos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                    stableUntil = Time.realtimeSinceStartup + 1.5f;
                }
                yield return null;
            }

            string myInV = isHost ? "HOST_V" : "GUEST_V";
            string peerInV = isHost ? "GUEST_V" : "HOST_V";
            bool sawPeerV = false;
            float nextBP = 0f;
            float bDl = Time.realtimeSinceStartup + 18f;
            while (!sawPeerV && Time.realtimeSinceStartup < bDl)
            {
                if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup >= nextBP)
                {
                    Z51SendPhase(send, myInV);
                    nextBP = Time.realtimeSinceStartup + 0.35f;
                }
                test.Tick(true);
                Z51Drain(socket, isHost, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                if (phases.Contains(peerInV)) sawPeerV = true;
                yield return null;
            }
            if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY)
                Z51SendPhase(send, myInV);
            VerifyZ51(sawPeerV, role + " saw peer in VALLEY");

            // Wait for VALLEY sync
            float vStart = Time.realtimeSinceStartup;
            float vEnd = vStart + 12f;
            while (Time.realtimeSinceStartup < vEnd)
            {
                test.Tick(true);
                Z51Drain(socket, isHost, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                bool okV = isHost ? (test.IsPeerInTempAmmo(2UL) && test.avatars.ContainsKey(2UL) && test.avatars[2UL].Here)
                                  : (test.link.IsSynchronized && !test.InDifferentWorld && test.avatars.ContainsKey(1UL) && test.avatars[1UL].Here);
                if (okV && Time.realtimeSinceStartup > vStart + 2f) break;
                yield return null;
            }
            VerifyZ51(isHost ? test.IsPeerInTempAmmo(2UL) : (test.link.IsSynchronized && !test.InDifferentWorld), role + " VALLEY synced");

            if (isHost)
            {
                // Host waits for guest to confirm natural NIMBLE_VALLEY switch
                string guestPosMsg = null;
                float wg = Time.realtimeSinceStartup + 15f;
                while (guestPosMsg == null && Time.realtimeSinceStartup < wg)
                {
                    test.Tick(true);
                    Z51Drain(socket, true, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("GUEST_READY|")) guestPosMsg = ph;
                    }
                    yield return null;
                }
                VerifyZ51(guestPosMsg != null, "host received GUEST_READY");

                // Choose spawn point near safeValleyPos: host stands CLOSER (~1.6m) without pulling,
                // guest stands slightly farther (~3.0m) in range to actively pull!
                Vector3 hostPos = safeValleyPos;
                Vector3 plortPos = hostPos + Vector3.right * 1.6f + Vector3.up * 0.4f;
                Vector3 guestPos = hostPos + Vector3.right * 4.6f; // ~3.0m from plort (further than host's 1.6m)
                tp.TeleportTo(hostPos, RegionRegistry.RegionSetId.VALLEY, null, false, false);

                GameObject plortObj = SRBehaviour.InstantiateActor(qsPrefab, RegionRegistry.RegionSetId.VALLEY, plortPos, Quaternion.identity, false);
                VerifyZ51(plortObj != null, "host spawned real QUICKSILVER_PLORT");
                var pRb = plortObj.GetComponent<Rigidbody>();
                if (pRb != null) { pRb.velocity = Vector3.zero; pRb.angularVelocity = Vector3.zero; }
                watchActorId = Identifiable.GetActorId(plortObj);
                VerifyZ51(watchActorId > 0, "host plort has valid actorId=" + watchActorId);

                var col = plortObj.GetComponent<QuicksilverPlortCollector>();
                var vac = plortObj.GetComponent<Vacuumable>();
                double worldNow = scene.TimeDirector.WorldTime();
                double nativeTimer = (col != null && QuicksilverCollectorTimerField != null)
                    ? (double)QuicksilverCollectorTimerField.GetValue(col)
                    : -1.0;
                double remSec = nativeTimer > 0.0 ? (nativeTimer - worldNow) : -1.0;
                Debug.Log(string.Format("[Z51] HOST SPAWN actorId={0} pos={1} vacSize={2} vacEn={3} canCap={4} worldNow={5:F2} nativeTimer={6:F2} remSec={7:F2}",
                    watchActorId, plortPos.ToString("F2"), vac != null ? vac.size.ToString() : "none",
                    vac != null && vac.enabled, vac != null && vac.canCapture(), worldNow, nativeTimer, remSec));

                Ammo hostValley = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
                int hostSlot0Before = hostValley != null ? hostValley.GetSlotCount(0) : -1;
                int hostAcctBefore = test.GetGuestValleyPlortCount(2UL);

                Z51SendPhase(send, string.Format("PLORT|{0}|{1:F2}|{2:F2}|{3:F2}|{4:F2}|{5:F2}|{6:F2}|{7:F2}",
                    watchActorId, plortPos.x, plortPos.y, plortPos.z, guestPos.x, guestPos.y, guestPos.z, remSec));

                // Pump snapshots while host stands close and does NOT pull
                float captureDeadline = Time.realtimeSinceStartup + 14f;
                bool actorGone = false;
                double captureWorldNow = -1.0;
                while (Time.realtimeSinceStartup < captureDeadline)
                {
                    test.nextEntities = 0f;
                    test.Tick(true);
                    Z51Drain(socket, true, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                    if (plortObj == null || !scene.GameModel.AllActors().ContainsKey(watchActorId))
                    {
                        actorGone = true;
                        captureWorldNow = scene.TimeDirector.WorldTime();
                        break;
                    }
                    yield return null;
                }
                int hostSlot0After = hostValley != null ? hostValley.GetSlotCount(0) : -1;
                int hostAcctAfter = test.GetGuestValleyPlortCount(2UL);
                float hostDist = Vector3.Distance(scene.Player.transform.position, plortPos);
                float guestDist = test.avatars.ContainsKey(2UL) ? Vector3.Distance(test.avatars[2UL].Position, plortPos) : -1f;
                Debug.Log(string.Format("[Z51] HOST AFTER_CAPTURE gone={0} pullWatchRx={1} hostDist={2:F2} guestDist={3:F2} hostSlot0={4}->{5} guestAcct={6}->{7} capWorld={8:F2} nativeTimer={9:F2}",
                    actorGone, pullWatchRx, hostDist, guestDist, hostSlot0Before, hostSlot0After, hostAcctBefore, hostAcctAfter, captureWorldNow, nativeTimer));

                VerifyZ51(actorGone, "host plort entity destroyed on active pull");
                VerifyZ51(pullWatchRx > 0, "host received network Pull for actorId=" + watchActorId + " (count=" + pullWatchRx + ")");
                VerifyZ51(nativeTimer < 0.0 || captureWorldNow < nativeTimer, "captured BEFORE native expiry (" + captureWorldNow.ToString("F2") + " < " + nativeTimer.ToString("F2") + ")");
                VerifyZ51(hostAcctAfter == hostAcctBefore + 1, "host guestAccount incremented by exactly 1 (" + hostAcctBefore + "->" + hostAcctAfter + ")");
                VerifyZ51(hostSlot0After == hostSlot0Before, "host own slot0 unchanged (" + hostSlot0Before + "->" + hostSlot0After + ")");

                // Push fresh entity snapshot so guest sees disappearance immediately
                for (int i = 0; i < 6; i++)
                {
                    test.nextEntities = 0f;
                    test.Tick(true);
                    yield return new WaitForSeconds(0.08f);
                }

                // Verify NO double-count after native expiry timestamp passes
                if (nativeTimer > 0.0)
                {
                    double nowAfter = scene.TimeDirector.WorldTime();
                    if (nowAfter <= nativeTimer)
                    {
                        double waitGame = nativeTimer - nowAfter;
                        Debug.Log("[Z51] host advancing check past nativeTimer in real/timeScale wait (gameRem=" + waitGame.ToString("F2") + "s)");
                        if (waitGame <= 15.0)
                        {
                            float wExp = Time.realtimeSinceStartup + (float)waitGame + 2.0f;
                            while (scene.TimeDirector.WorldTime() < nativeTimer + 1.0 && Time.realtimeSinceStartup < wExp)
                            {
                                test.Tick(true);
                                Z51Drain(socket, true, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                                yield return null;
                            }
                        }
                        else
                        {
                            scene.TimeDirector.FastForwardTo(nativeTimer + 2.0);
                            for (int f = 0; f < 5; f++) { test.Tick(true); yield return null; }
                        }
                    }
                    int hostSlot0PostExp = hostValley != null ? hostValley.GetSlotCount(0) : -1;
                    int hostAcctPostExp = test.GetGuestValleyPlortCount(2UL);
                    Debug.Log(string.Format("[Z51] HOST POST_EXPIRY worldNow={0:F2} timer={1:F2} hostSlot0={2} guestAcct={3}",
                        scene.TimeDirector.WorldTime(), nativeTimer, hostSlot0PostExp, hostAcctPostExp));
                    VerifyZ51(hostAcctPostExp == hostAcctAfter, "no double-count after expiry (guestAcct=" + hostAcctPostExp + ")");
                    VerifyZ51(hostSlot0PostExp == hostSlot0Before, "host slot0 unchanged after expiry (" + hostSlot0PostExp + ")");
                }

                Z51SendPhase(send, "HOST_DONE|" + pullWatchRx + "|" + hostAcctBefore + "|" + hostAcctAfter + "|" + hostSlot0Before + "|" + hostSlot0After);
                float hEnd = Time.realtimeSinceStartup + 12f;
                while (!peerDone && Time.realtimeSinceStartup < hEnd)
                {
                    test.Tick(true);
                    Z51Drain(socket, true, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                    yield return null;
                }
                send(new[] { Z51Done });
            }
            else
            {
                // Natural AmmoModeTrigger switch (NO manual SetAmmoMode!)
                foreach (AmmoModeTrigger t in UnityEngine.Object.FindObjectsOfType<AmmoModeTrigger>())
                {
                    if (t != null && t.onEnter == PlayerState.AmmoMode.NIMBLE_VALLEY)
                    {
                        Debug.Log("[Z51] guest entering active ValleyAmmoSwapTrigger @" + t.transform.position.ToString("F1"));
                        scene.Player.transform.position = t.transform.position;
                        yield return new WaitForFixedUpdate();
                        yield return new WaitForFixedUpdate();
                        break;
                    }
                }
                VerifyZ51(scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.NIMBLE_VALLEY,
                    "guest naturally switched to NIMBLE_VALLEY");
                int guestSlot0Before = scene.PlayerState.Ammo.GetSlotCount(0);
                Z51SendPhase(send, "GUEST_READY|" + guestSlot0Before);

                // Wait for host to spawn real QUICKSILVER_PLORT
                string plortMsg = null;
                float wp = Time.realtimeSinceStartup + 15f;
                while (plortMsg == null && Time.realtimeSinceStartup < wp)
                {
                    test.Tick(true);
                    Z51Drain(socket, false, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("PLORT|")) plortMsg = ph;
                    }
                    yield return null;
                }
                VerifyZ51(plortMsg != null, "guest received PLORT info");
                var pp = plortMsg.Split('|');
                watchActorId = long.Parse(pp[1]);
                Vector3 plortPos = new Vector3(float.Parse(pp[2]), float.Parse(pp[3]), float.Parse(pp[4]));
                Vector3 guestPos = new Vector3(float.Parse(pp[5]), float.Parse(pp[6]), float.Parse(pp[7]));
                tp.TeleportTo(guestPos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                Physics.SyncTransforms();

                // Wait for mirror of this exact actorId to arrive
                bool mirrorFound = false;
                bool pullBlocked = true;
                Vector3 mirrorPos = plortPos;
                float wm = Time.realtimeSinceStartup + 8f;
                while (Time.realtimeSinceStartup < wm)
                {
                    test.Tick(true);
                    Z51Drain(socket, false, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                    if (Z51TryGetMirrorPullBlocked(test.entities, watchActorId, out pullBlocked, out mirrorPos))
                    {
                        mirrorFound = true;
                        break;
                    }
                    yield return null;
                }
                Debug.Log("[Z51] guest MIRROR actorId=" + watchActorId + " found=" + mirrorFound + " pullBlocked=" + pullBlocked + " pos=" + mirrorPos.ToString("F2") + " dist=" + Vector3.Distance(scene.Player.transform.position, mirrorPos).ToString("F2"));
                VerifyZ51(mirrorFound, "guest received mirror for actorId=" + watchActorId);
                VerifyZ51(!pullBlocked, "guest mirror is pullable (pullBlocked=false)");

                // Hold vac input via MultiplayerProfile.SmokeInput (same mechanism as Batch 29b)
                int invBefore = invRx;
                MultiplayerProfile.SmokeInput = true;
                float pullDl = Time.realtimeSinceStartup + 10f;
                while (Time.realtimeSinceStartup < pullDl)
                {
                    Vector3 curMirrorPos;
                    bool blkNow;
                    if (Z51TryGetMirrorPullBlocked(test.entities, watchActorId, out blkNow, out curMirrorPos))
                        Z51AimAt(scene.Player, curMirrorPos);
                    else
                        Z51AimAt(scene.Player, plortPos);
                    test.Tick(true);
                    Z51Drain(socket, false, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                    if (scene.PlayerState.Ammo.GetSlotCount(0) > guestSlot0Before)
                        break;
                    yield return null;
                }
                MultiplayerProfile.SmokeInput = false;

                // Drain mirror removal snapshot
                float settle = Time.realtimeSinceStartup + 2.0f;
                while (Time.realtimeSinceStartup < settle)
                {
                    test.Tick(true);
                    Z51Drain(socket, false, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                    yield return null;
                }

                int guestSlot0After = scene.PlayerState.Ammo.GetSlotCount(0);
                bool mirrorStillExists = Z51TryGetMirrorPullBlocked(test.entities, watchActorId, out pullBlocked, out mirrorPos);
                Debug.Log(string.Format("[Z51] GUEST AFTER_PULL sentPull={0} invRx={1}->{2} slot0={3}->{4} mirrorStillExists={5}",
                    guestPullSent, invBefore, invRx, guestSlot0Before, guestSlot0After, mirrorStillExists));

                VerifyZ51(guestPullSent > 0, "guest sent network Pull via FindPullTargets (count=" + guestPullSent + ")");
                VerifyZ51(guestSlot0After == guestSlot0Before + 1, "guest personal slot0 incremented by exactly 1 (" + guestSlot0Before + "->" + guestSlot0After + ")");
                VerifyZ51(!mirrorStillExists, "guest mirror disappeared after capture");

                string hostDoneMsg = null;
                float whd = Time.realtimeSinceStartup + 25f;
                while (hostDoneMsg == null && Time.realtimeSinceStartup < whd)
                {
                    test.Tick(true);
                    Z51Drain(socket, false, test, ref poseRx, ref pullRx, ref invRx, ref baseRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, watchActorId, ref pullWatchRx, phases);
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("HOST_DONE|")) hostDoneMsg = ph;
                    }
                    yield return null;
                }
                VerifyZ51(hostDoneMsg != null, "guest received HOST_DONE");
                int guestSlot0PostExp = scene.PlayerState.Ammo.GetSlotCount(0);
                Debug.Log("[Z51] GUEST POST_EXPIRY slot0=" + guestSlot0PostExp + " hostSummary=" + hostDoneMsg);
                VerifyZ51(guestSlot0PostExp == guestSlot0After, "guest slot0 unchanged after expiry (" + guestSlot0PostExp + ")");
                send(new[] { Z51Done });
            }

            MultiplayerProfile.SmokeInput = null;
            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
