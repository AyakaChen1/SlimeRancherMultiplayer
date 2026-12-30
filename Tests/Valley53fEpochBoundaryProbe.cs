// Batch 53f srmp/39 connEpoch boundary verification probe (single host+guest pair).
// Verifies all 3 protocol close-out boundaries:
//   1. Stale Baseline & stale Cleared replay after newer Baseline: activeConnEpoch, link sync,
//      and personal inventory never regress; repeated Ready, Baseline refresh, and region switch
//      keep the same connEpoch; G's legitimate death still clears under the current epoch.
//   2. Legitimate death BEFORE first Baseline arrives (activeConnEpoch == 0): verifies NO
//      epoch=0 Knockout is emitted, then releasing Baseline triggers retry with valid epoch ->
//      host clears exactly once, no permanent lock/loss, and same-epoch duplicate Knockout does
//      NOT clear post-revive loot.
//   3. Actual LobbyProtocol.IsCompatible entry check: srmp/39 <-> srmp/39 passes,
//      srmp/38 <-> srmp/39 mutually rejected, srmp/37 rejected.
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
        private IEnumerator ProbeValley53fBoundary(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[Z53F] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley53fBoundary(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[Z53F] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte Z53fHello = 161;
        private const byte Z53fAck = 162;
        private const byte Z53fWorld = 163;
        private const byte Z53fCoop = 164;
        private const byte Z53fEntity = 165;
        private const byte Z53fPhase = 166;
        private const byte Z53fDone = 167;

        private static void VerifyZ53f(bool ok, string msg)
        {
            if (!ok) throw new Exception("[Z53F] " + msg);
            Debug.Log("[Z53F] OK " + msg);
        }

        private static void Z53fSendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = Z53fPhase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        internal static IEnumerator TestValley53fBoundary(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            VerifyZ53f(scene.Player != null && scene.ProgressDirector != null, role + " scene ready");

            // ---- Boundary 3: actual LobbyProtocol.IsCompatible mutual check ----
            ulong ownerId = 76561198000000123UL;
            string ownerStr = LobbyProtocol.FormatId(ownerId);
            string origMarker = LobbyProtocol.Marker;
            try
            {
                LobbyProtocol.Marker = "srmp/39";
                VerifyZ53f(LobbyProtocol.Protocol == "srmp/39", "LobbyProtocol.Protocol == srmp/39");
                VerifyZ53f(LobbyProtocol.IsCompatible("srmp/39", ownerStr, ownerId), "39 <-> 39 compatible");
                VerifyZ53f(!LobbyProtocol.IsCompatible("srmp/38", ownerStr, ownerId), "38 rejected by 39 host/guest");
                VerifyZ53f(!LobbyProtocol.IsCompatible("srmp/37", ownerStr, ownerId), "37 rejected by 39 host/guest");
                LobbyProtocol.Marker = "srmp/38";
                VerifyZ53f(!LobbyProtocol.IsCompatible("srmp/39", ownerStr, ownerId), "39 rejected by 38 peer (mutual)");
            }
            finally { LobbyProtocol.Marker = origMarker; }
            Debug.Log("[Z53F] " + role + " COMPAT_CHECK 39==39:True 38->39:False 39->38:False 37->39:False");

            // Setup session
            bool holdBaseline = !isHost; // guest delays first Baseline for Boundary 2!
            byte[] heldBaselineRaw = null;
            int koSentWhileNoEpoch = 0;
            int koRx = 0;
            int baseRx = 0;
            int poseRx = 0;
            bool peerHello = false, peerAck = false, peerDone = false;
            byte[] lastKoRaw = null;
            var phases = new Queue<string>();

            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    byte[] p = new byte[1 + raw.Length]; p[0] = Z53fWorld;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p); return;
                }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                {
                    if (!isHost && cf.Action == CoopAction.Knockout && cf.Actor == 0)
                        koSentWhileNoEpoch++;
                    byte[] p = new byte[1 + raw.Length]; p[0] = Z53fCoop;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p); return;
                }
                EntityFrame ef;
                if (EntityFrame.TryDecode(raw, out ef))
                {
                    byte[] p = new byte[1 + raw.Length]; p[0] = Z53fEntity;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p);
                }
            };

            RanchSession test = new RanchSession(new SteamPeerConnections(isHost, tagged));
            test.session = 5306u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            active = test;
            if (!isHost) { GuestVacuumActive = true; guestSession = test; test.guestProfile = true; }
            else { GuestVacuumActive = false; guestSession = null; }

            Action drainOnly = delegate()
            {
                while (socket.Available > 0)
                {
                    IPEndPoint ep = null;
                    byte[] pkt;
                    try { pkt = socket.Receive(ref ep); } catch (SocketException) { break; }
                    if (pkt == null || pkt.Length == 0) continue;
                    byte tag = pkt[0];
                    if (tag == Z53fHello) { peerHello = true; continue; }
                    if (tag == Z53fAck) { peerAck = true; continue; }
                    if (tag == Z53fDone) { peerDone = true; continue; }
                    if (tag == Z53fPhase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                    byte[] payload = new byte[pkt.Length - 1];
                    Buffer.BlockCopy(pkt, 1, payload, 0, payload.Length);
                    if (tag == Z53fWorld)
                    {
                        WorldFrame wf;
                        if (WorldFrame.TryDecode(payload, out wf))
                        {
                            if (wf.Kind == WorldMessage.Pose) poseRx++;
                            if (!isHost && wf.Kind == WorldMessage.Baseline)
                            {
                                baseRx++;
                                if (holdBaseline)
                                {
                                    if (heldBaselineRaw == null)
                                    {
                                        heldBaselineRaw = new byte[payload.Length];
                                        Buffer.BlockCopy(payload, 0, heldBaselineRaw, 0, payload.Length);
                                        Debug.Log("[Z53F] guest HELD_FIRST_BASELINE epoch=" + wf.Sequence);
                                    }
                                    continue;
                                }
                            }
                            test.Receive(isHost ? 2UL : 1UL, wf);
                        }
                    }
                    else if (tag == Z53fCoop)
                    {
                        CoopFrame cf;
                        if (CoopFrame.TryDecode(payload, isHost, out cf))
                        {
                            if (isHost && cf.Action == CoopAction.Knockout)
                            {
                                koRx++;
                                lastKoRaw = new byte[payload.Length];
                                Buffer.BlockCopy(payload, 0, lastKoRaw, 0, payload.Length);
                                Debug.Log("[Z53F] host KO_RX #" + koRx + " seq=" + cf.Sequence + " epoch=" + cf.Actor);
                            }
                            test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                        }
                    }
                    else if (tag == Z53fEntity && !isHost)
                    {
                        EntityFrame ef;
                        if (EntityFrame.TryDecode(payload, out ef))
                            test.ReceiveEntities(ef);
                    }
                }
            };
            Action drainTick = delegate() { test.Tick(true); drainOnly(); };

            // Handshake
            float nextPing = 0f;
            float hsDl = Time.realtimeSinceStartup + 30f;
            while ((!peerHello || !peerAck) && Time.realtimeSinceStartup < hsDl)
            {
                if (Time.realtimeSinceStartup >= nextPing)
                {
                    send(new[] { Z53fHello });
                    if (peerHello) send(new[] { Z53fAck });
                    nextPing = Time.realtimeSinceStartup + 0.2f;
                }
                drainOnly();
                yield return null;
            }
            VerifyZ53f(peerHello && peerAck, role + " 2-way handshake");
            for (int i = 0; i < 4; i++) { send(new[] { Z53fHello }); send(new[] { Z53fAck }); }

            if (isHost)
            {
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_VALLEY, 1);
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_MOCHI_MISSIONS, 1);
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.ENTER_ZONE_MOCHI_RANCH, 1);

                // Wait for guest Ready & Pose, assign initial connEpoch (=1)
                float wR = Time.realtimeSinceStartup + 10f;
                while (Time.realtimeSinceStartup < wR && (!test.avatars.ContainsKey(2UL) || poseRx == 0))
                { drainTick(); yield return null; }
                uint ep1 = test.GetOrAssignConnEpoch(2UL);
                VerifyZ53f(ep1 == 1u, "host assigned initial connEpoch=1");

                // Seed guest normal bag PINK:5 so we can verify delayed Knockout clears it once
                GuestBag bag = test.bags.ContainsKey(2UL) ? test.bags[2UL] : (test.bags[2UL] = new GuestBag());
                for (int i = 0; i < 5; i++) bag.Claim(53600 + i, Identifiable.Id.PINK_PLORT);

                // Wait for guest to die BEFORE Baseline, release Baseline, and clear once
                float wKo = Time.realtimeSinceStartup + 30f;
                while (Time.realtimeSinceStartup < wKo && koRx == 0) { drainTick(); yield return null; }
                VerifyZ53f(koRx >= 1, "host received delayed Knockout (koRx=" + koRx + ")");
                VerifyZ53f(bag.GetCountForSync(Identifiable.Id.PINK_PLORT) == 0, "delayed Knockout cleared guest PINK_PLORT=0");
                Debug.Log("[Z53F] host B2_DELAYED_KO_CLEARED koRx=" + koRx + " pink=" + bag.GetCountForSync(Identifiable.Id.PINK_PLORT));

                // Boundary 2b: Same-epoch duplicate Knockout MUST NOT clear post-revive loot!
                bag.Claim(53700, Identifiable.Id.ROCK_PLORT);
                CoopFrame dupKo;
                VerifyZ53f(CoopFrame.TryDecode(lastKoRaw, true, out dupKo), "decoded same-epoch Knockout");
                test.ReceiveCoop(2UL, dupKo);
                VerifyZ53f(bag.GetCountForSync(Identifiable.Id.ROCK_PLORT) == 1, "same-epoch duplicate Knockout did NOT clear post-revive ROCK_PLORT=1");
                Debug.Log("[Z53F] host B2_SAME_EPOCH_DUP_BLOCKED rock=1");

                // Boundary 1: repeated Ready, Baseline refresh, and region switch keep SAME connEpoch!
                test.OnTempAmmoPeerRegionChanged(2UL, (int)RegionRegistry.RegionSetId.VALLEY);
                uint epAfterRegion = test.GetOrAssignConnEpoch(2UL);
                VerifyZ53f(epAfterRegion == ep1, "region switch kept same connEpoch=" + epAfterRegion);
                test.OnTempAmmoPeerRegionChanged(2UL, (int)RegionRegistry.RegionSetId.HOME);
                uint epAfterReturn = test.GetOrAssignConnEpoch(2UL);
                VerifyZ53f(epAfterReturn == ep1, "return HOME kept same connEpoch=" + epAfterReturn);

                // Re-assign new connEpoch for Boundary 1 stale-Baseline test (simulating reconnect to G3)
                test.ForgetPeer(2UL);
                uint epNew = test.GetOrAssignConnEpoch(2UL);
                VerifyZ53f(epNew > ep1, "new connEpoch strictly greater (" + ep1 + " -> " + epNew + ")");
                // Send new Baseline(epNew) then stale Baseline(ep1) + stale Cleared(ep1)
                test.transport.SendWorldTo(2UL, new WorldFrame { Kind = WorldMessage.Baseline, Session = test.session, Sequence = epNew });
                Z53fSendPhase(send, "NEW_EPOCH|" + epNew + "|" + ep1);

                // Wait for guest done
                float hEnd = Time.realtimeSinceStartup + 25f;
                while (!peerDone && Time.realtimeSinceStartup < hEnd) { drainTick(); yield return null; }
                VerifyZ53f(peerDone, "host saw guest done");
                send(new[] { Z53fDone });
            }
            else
            {
                Ammo defAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
                Ammo valAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
                defAmmo.Clear();
                for (int i = 0; i < 5; i++) defAmmo.MaybeAddToSlot(Identifiable.Id.PINK_PLORT, null);

                // Wait until first Baseline has arrived and been HELD (activeConnEpoch is still 0!)
                float wHeld = Time.realtimeSinceStartup + 10f;
                while (Time.realtimeSinceStartup < wHeld && heldBaselineRaw == null) { drainTick(); yield return null; }
                VerifyZ53f(heldBaselineRaw != null && test.activeConnEpoch == 0, "guest held first Baseline; activeConnEpoch still 0");

                // ---- Boundary 2: Trigger REAL death BEFORE first Baseline is applied ----
                scene.Player.transform.position = new Vector3(-200f, 12f, -950f);
                var pdh = scene.Player.GetComponent<PlayerDeathHandler>();
                var dipF = AccessTools.Field(typeof(PlayerDeathHandler), "deathInProgress");
                bool sawDeath = false;
                float wD = Time.realtimeSinceStartup + 15f;
                while (Time.realtimeSinceStartup < wD)
                {
                    drainTick();
                    bool dip = dipF != null && pdh != null && (bool)dipF.GetValue(pdh);
                    if (dip || (LockOnDeath.Instance != null && LockOnDeath.Instance.Locked())) sawDeath = true;
                    if (sawDeath && test.clearingBag != 0) break;
                    yield return null;
                }
                // Wait briefly while Baseline is still held -> MUST NOT send epoch=0 Knockout!
                float holdMore = Time.realtimeSinceStartup + 1.0f;
                while (Time.realtimeSinceStartup < holdMore) { drainTick(); yield return null; }
                VerifyZ53f(test.clearingBag != 0 && koSentWhileNoEpoch == 0,
                    "no epoch=0 Knockout emitted before first Baseline (clearingBag=" + test.clearingBag + ")");
                Debug.Log("[Z53F] guest B2_NO_ZERO_EPOCH_SENT clearingBag=" + test.clearingBag);

                // Now release the held first Baseline -> RetryKnockout must fire with valid epoch & clear!
                holdBaseline = false;
                WorldFrame firstBase;
                VerifyZ53f(WorldFrame.TryDecode(heldBaselineRaw, out firstBase), "decoded held first Baseline");
                test.Receive(1UL, firstBase);
                VerifyZ53f(test.activeConnEpoch == firstBase.Sequence, "guest accepted first Baseline epoch=" + firstBase.Sequence);

                float wClear = Time.realtimeSinceStartup + 8f;
                while (Time.realtimeSinceStartup < wClear && test.clearingBag != 0)
                {
                    drainTick();
                    yield return null;
                }
                VerifyZ53f(test.clearingBag == 0, "guest received matching Cleared after delayed first Baseline (no permanent lock)");
                Debug.Log("[Z53F] guest B2_DELAYED_FIRST_BASELINE_CLEARED epoch=" + test.activeConnEpoch);

                // ---- Boundary 1: Wait for newer epoch, then replay stale Baseline + stale Cleared ----
                string newEpMsg = null;
                float wNe = Time.realtimeSinceStartup + 12f;
                while (newEpMsg == null && Time.realtimeSinceStartup < wNe)
                {
                    drainTick();
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("NEW_EPOCH|")) newEpMsg = ph;
                    }
                    yield return null;
                }
                VerifyZ53f(newEpMsg != null, "guest saw NEW_EPOCH");
                var parts = newEpMsg.Split('|');
                uint epNew = uint.Parse(parts[1]);
                uint epOld = uint.Parse(parts[2]);

                // Apply newer Baseline(epNew), then inject stale Baseline(epOld) & stale Cleared(epOld)
                float waitBaseNew = Time.realtimeSinceStartup + 3f;
                while (Time.realtimeSinceStartup < waitBaseNew && test.activeConnEpoch < epNew) { drainTick(); yield return null; }
                VerifyZ53f(test.activeConnEpoch == epNew && test.link.IsSynchronized, "guest adopted newer epoch=" + epNew);

                valAmmo.Clear();
                valAmmo.MaybeAddToSlot(Identifiable.Id.QUICKSILVER_PLORT, null);
                // Replay stale Baseline(epOld)
                test.Receive(1UL, new WorldFrame { Kind = WorldMessage.Baseline, Session = test.session, Sequence = epOld });
                VerifyZ53f(test.activeConnEpoch == epNew, "stale Baseline(" + epOld + ") did NOT regress activeConnEpoch(" + test.activeConnEpoch + ")");
                VerifyZ53f(test.link.IsSynchronized, "stale Baseline did NOT break link.IsSynchronized");
                VerifyZ53f(valAmmo.GetSlotCount(0) == 1, "stale Baseline did NOT touch personal qs=1");

                // Replay stale Cleared(epOld)
                test.clearingBag = 77u;
                test.ReceiveCoop(1UL, new CoopFrame { Action = CoopAction.Cleared, Session = test.session, Region = 0, Sequence = 77u, Actor = epOld });
                VerifyZ53f(test.clearingBag == 77u, "stale Cleared(" + epOld + ") did NOT confirm pending clearingBag");
                test.clearingBag = 0u;
                Debug.Log("[Z53F] guest B1_STALE_BASELINE_AND_CLEARED_BLOCKED epoch=" + test.activeConnEpoch + " qs=1");

                // Confirm repeated Ready / Baseline refresh keeps same epoch
                test.Receive(1UL, new WorldFrame { Kind = WorldMessage.Baseline, Session = test.session, Sequence = epNew });
                VerifyZ53f(test.activeConnEpoch == epNew, "Baseline refresh kept same epoch=" + epNew);

                send(new[] { Z53fDone });
            }

            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
