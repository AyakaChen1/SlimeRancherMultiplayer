// Batch 53b STRICT bidirectional death isolation & guestValleyPlorts clear probe.
// Phase A: Guest falls into real VALLEY Fallthrough while host stays alive.
//   Verifies: host survivor unlocked, no day jump, host inventory untouched,
//   guest DEFAULT preserved, guest VALLEY slots 0/1/2 and host guestValleyPlorts cleared to 0
//   with NO rebound back to pre-death count.
// Between A and B: Guest re-enters VALLEY, switches naturally to NIMBLE_VALLEY, and legitimately
//   active-pulls 1 real spawned QUICKSILVER_PLORT via SmokeInput -> FindPullTargets -> UDP Pull.
//   Also replays Phase A's stale Knockout(seq=1) to verify deduplication never clears post-revive loot!
// Phase B: Host falls into real VALLEY Fallthrough while guest stays alive.
//   Verifies: guest survivor unlocked, no day jump, guest DEFAULT & newly pulled QS=1 untouched,
//   host own ammo cleared by vanilla, host's guest ledgers (normalPink=9, qs=1) untouched.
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
        private IEnumerator ProbeValley53DeathIsoPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[Z53] missing -srmp-pair host|guest <port>");
                yield break;
            }
            if (args[ix + 1] == "vanilla")
            {
                IEnumerator v = RanchSession.TestValley53cVanillaDeath(scene);
                while (true)
                {
                    try { if (!v.MoveNext()) break; }
                    catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                    yield return v.Current;
                }
                EndSmoke(true, "[Z53C] vanilla");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley53DeathIsoPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[Z53] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte Z53Hello = 181;
        private const byte Z53Ack = 182;
        private const byte Z53World = 183;
        private const byte Z53Coop = 184;
        private const byte Z53Entity = 185;
        private const byte Z53Phase = 186;
        private const byte Z53Done = 187;

        private static bool z53Hooked;
        private static string z53Role = "?";

        private static void EnsureZ53Hooks()
        {
            if (z53Hooked) return;
            z53Hooked = true;
            var h = new Harmony("srmp.test.z53");
            h.Patch(AccessTools.Method(typeof(PlayerDeathHandler), "OnDeath"),
                prefix: new HarmonyMethod(typeof(RanchSession), "Z53LogOnDeathPrefix"));
        }

        private static void Z53LogOnDeathPrefix()
        {
            var scene = SceneContext.Instance;
            string pos = scene != null && scene.Player != null ? scene.Player.transform.position.ToString("F1") : "null";
            string mode = scene != null && scene.PlayerState != null ? scene.PlayerState.GetAmmoMode().ToString() : "null";
            string reg = scene != null && scene.RegionRegistry != null ? scene.RegionRegistry.GetCurrentRegionSetId().ToString() : "null";
            Debug.Log("[Z53] ON_DEATH role=" + z53Role + " reg=" + reg + " mode=" + mode + " pos=" + pos);
        }

        private static void VerifyZ53(bool ok, string msg)
        {
            if (!ok) throw new Exception("[Z53] " + msg);
            Debug.Log("[Z53] OK " + msg);
        }

        private static void Z53SendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = Z53Phase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static string Z53AmmoState(SceneContext scene)
        {
            var ps = scene.PlayerState;
            var def = ps.GetAmmo(PlayerState.AmmoMode.DEFAULT);
            var val = ps.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
            return string.Format("mode={0} def=[{1}:{2},{3}:{4}] val=[{5}:{6},{7}:{8},{9}:{10}] t={11:F1}",
                ps.GetAmmoMode(),
                def.GetSlotName(0), def.GetSlotCount(0),
                def.GetSlotName(1), def.GetSlotCount(1),
                val.GetSlotName(0), val.GetSlotCount(0),
                val.GetSlotName(1), val.GetSlotCount(1),
                val.GetSlotName(2), val.GetSlotCount(2),
                scene.TimeDirector.WorldTime());
        }

        private static string Z53HostGuestLedgers(RanchSession test)
        {
            GuestBag normal;
            test.bags.TryGetValue(2UL, out normal);
            GuestBag temp;
            test.tempGuestBags.TryGetValue(2UL, out temp);
            int nPink = normal != null ? normal.GetCountForSync(Identifiable.Id.PINK_PLORT) : -1;
            int tA1 = temp != null ? temp.GetCountForSync(Identifiable.Id.VALLEY_AMMO_1) : -1;
            int tA2 = temp != null ? temp.GetCountForSync(Identifiable.Id.VALLEY_AMMO_2) : -1;
            int tA3 = temp != null ? temp.GetCountForSync(Identifiable.Id.VALLEY_AMMO_3) : -1;
            int qs = test.GetGuestValleyPlortCount(2UL);
            return string.Format("normalPink={0} temp=[a1={1},a2={2},a3={3}] qs={4}", nPink, tA1, tA2, tA3, qs);
        }

        private static void Z53Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            ref int poseRx,
            ref int baseRx,
            ref int knockoutRx,
            ref int clearedRx,
            ref uint firstKnockoutSeq,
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
                if (tag == Z53Hello) { peerHello = true; continue; }
                if (tag == Z53Ack) { peerAck = true; continue; }
                if (tag == Z53Done) { peerDone = true; continue; }
                if (tag == Z53Phase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                byte[] payload = new byte[pkt.Length - 1];
                Buffer.BlockCopy(pkt, 1, payload, 0, payload.Length);
                if (tag == Z53World)
                {
                    WorldFrame wf;
                    if (WorldFrame.TryDecode(payload, out wf))
                    {
                        if (wf.Kind == WorldMessage.Pose) poseRx++;
                        if (!isHost && wf.Kind == WorldMessage.Baseline) baseRx++;
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                }
                else if (tag == Z53Coop)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(payload, isHost, out cf))
                    {
                        if (isHost && cf.Action == CoopAction.Knockout)
                        {
                            knockoutRx++;
                            if (firstKnockoutSeq == 0) firstKnockoutSeq = cf.Sequence;
                            Debug.Log("[Z53] HOST KNOCKOUT_RX #" + knockoutRx + " seq=" + cf.Sequence + " reg=" + cf.Region);
                        }
                        if (!isHost && cf.Action == CoopAction.Cleared)
                        {
                            clearedRx++;
                            Debug.Log("[Z53] GUEST CLEARED_RX #" + clearedRx + " seq=" + cf.Sequence);
                        }
                        test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                    }
                }
                else if (tag == Z53Entity && !isHost)
                {
                    EntityFrame ef;
                    if (EntityFrame.TryDecode(payload, out ef))
                        test.ReceiveEntities(ef);
                }
            }
        }

        private static IEnumerator Z53EnterValleySafe(SceneContext scene, TeleportablePlayer tp, string role, Action drainTick, Action<Vector3> onPos)
        {
            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            VerifyZ53(valleyDest != null, role + " found VALLEY TeleportDestination");
            tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
            float td = Time.realtimeSinceStartup + 20f;
            while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup < td)
            { drainTick(); yield return null; }
            Vector3 safePos = V36cFindSafeValleyLanding(role, valleyDest.GetPosition());
            if (safePos != valleyDest.GetPosition())
            {
                tp.TeleportTo(safePos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                float sd = Time.realtimeSinceStartup + 5f;
                while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup < sd)
                { drainTick(); yield return null; }
            }
            float stUntil = Time.realtimeSinceStartup + 1.2f;
            while (Time.realtimeSinceStartup < stUntil)
            {
                drainTick();
                if (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY)
                { tp.TeleportTo(safePos, RegionRegistry.RegionSetId.VALLEY, null, false, false); stUntil = Time.realtimeSinceStartup + 1.2f; }
                yield return null;
            }
            onPos(safePos);
        }

        internal static IEnumerator TestValley53cVanillaDeath(SceneContext scene)
        {
            z53Role = "vanilla";
            EnsureZ53Hooks();
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            VerifyZ53(scene.Player != null && scene.ProgressDirector != null, "vanilla scene ready");
            scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_VALLEY, 1);
            scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_MOCHI_MISSIONS, 1);
            scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.ENTER_ZONE_MOCHI_RANCH, 1);

            GuestVacuumActive = false;
            guestSession = null;
            active = null;

            Ammo defAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
            defAmmo.Clear();
            for (int i = 0; i < 7; i++) defAmmo.MaybeAddToSlot(Identifiable.Id.ROCK_PLORT, null);

            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            Vector3 safePos = Vector3.zero;
            yield return Z53EnterValleySafe(scene, tp, "vanilla", delegate() { }, p => safePos = p);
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
            Ammo valAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
            valAmmo.Clear();
            for (int i = 0; i < 5; i++) valAmmo.MaybeAddToSlot(Identifiable.Id.QUICKSILVER_PLORT, null);
            for (int i = 0; i < 15; i++) valAmmo.MaybeAddToSlot(Identifiable.Id.VALLEY_AMMO_1, null);
            for (int i = 0; i < 2; i++) valAmmo.MaybeAddToSlot(Identifiable.Id.VALLEY_AMMO_2, null);

            double t0 = scene.TimeDirector.WorldTime();
            Debug.Log("[Z53C] VANILLA BEFORE " + Z53AmmoState(scene));

            PlayerDeathHandler pdh = scene.Player.GetComponent<PlayerDeathHandler>();
            var dipField = AccessTools.Field(typeof(PlayerDeathHandler), "deathInProgress");
            scene.Player.transform.position = new Vector3(-200f, 12f, -950f);
            bool sawDip = false, sawLock = false;
            float dl = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < dl)
            {
                bool dip = dipField != null && pdh != null && (bool)dipField.GetValue(pdh);
                if (dip) sawDip = true;
                if (LockOnDeath.Instance != null && LockOnDeath.Instance.Locked()) sawLock = true;
                if ((sawDip || sawLock) && !dip && LockOnDeath.Instance != null && !LockOnDeath.Instance.Locked()) break;
                yield return null;
            }
            yield return new WaitForSeconds(1.5f);
            double t1 = scene.TimeDirector.WorldTime();
            Debug.Log("[Z53C] VANILLA AFTER sawDip=" + sawDip + " sawLock=" + sawLock + " dt=" + (t1 - t0).ToString("F1") + " " + Z53AmmoState(scene));
            VerifyZ53(sawDip || sawLock, "vanilla triggered real death on fallthrough");
        }

        internal static IEnumerator TestValley53DeathIsoPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            z53Role = role;
            EnsureZ53Hooks();
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            VerifyZ53(scene.Player != null && scene.ProgressDirector != null, role + " scene ready");

            GameObject qsPrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.QUICKSILVER_PLORT);
            VerifyZ53(qsPrefab != null, role + " QUICKSILVER_PLORT prefab found");

            if (isHost)
            {
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_VALLEY, 1);
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_MOCHI_MISSIONS, 1);
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.ENTER_ZONE_MOCHI_RANCH, 1);
            }

            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    byte[] p = new byte[1 + raw.Length]; p[0] = Z53World;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p); return;
                }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                {
                    byte[] p = new byte[1 + raw.Length]; p[0] = Z53Coop;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p); return;
                }
                EntityFrame ef;
                if (EntityFrame.TryDecode(raw, out ef))
                {
                    byte[] p = new byte[1 + raw.Length]; p[0] = Z53Entity;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p);
                }
            };

            RanchSession test = new RanchSession(new SteamPeerConnections(isHost, tagged));
            test.session = 5302u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            active = test;
            if (!isHost) { GuestVacuumActive = true; guestSession = test; test.guestProfile = true; }
            else { GuestVacuumActive = false; guestSession = null; }

            int poseRx = 0, baseRx = 0, knockoutRx = 0, clearedRx = 0;
            uint firstKnockoutSeq = 0;
            bool peerHello = false, peerAck = false, peerDone = false;
            var phases = new Queue<string>();
            Action drainTick = delegate()
            {
                test.Tick(true);
                Z53Drain(socket, isHost, test, ref poseRx, ref baseRx, ref knockoutRx, ref clearedRx, ref firstKnockoutSeq, ref peerHello, ref peerAck, ref peerDone, phases);
            };

            // Handshake
            float nextPing = 0f;
            float dl = Time.realtimeSinceStartup + 30f;
            while ((!peerHello || !peerAck) && Time.realtimeSinceStartup < dl)
            {
                if (Time.realtimeSinceStartup >= nextPing)
                {
                    send(new[] { Z53Hello });
                    if (peerHello) send(new[] { Z53Ack });
                    nextPing = Time.realtimeSinceStartup + 0.2f;
                }
                Z53Drain(socket, isHost, test, ref poseRx, ref baseRx, ref knockoutRx, ref clearedRx, ref firstKnockoutSeq, ref peerHello, ref peerAck, ref peerDone, phases);
                yield return null;
            }
            VerifyZ53(peerHello && peerAck, role + " 2-way handshake");
            for (int k = 0; k < 5; k++) { send(new[] { Z53Hello }); send(new[] { Z53Ack }); }

            // HOME sync
            float p0End = Time.realtimeSinceStartup + 4.0f;
            while (Time.realtimeSinceStartup < p0End)
            {
                drainTick();
                bool okNow = isHost ? (poseRx > 0 && test.avatars.ContainsKey(2UL))
                                    : (poseRx > 0 && baseRx > 0 && test.link.IsSynchronized && test.avatars.ContainsKey(1UL));
                if (okNow && Time.realtimeSinceStartup > p0End - 2.0f) break;
                yield return null;
            }

            // Seed distinguishable non-zero DEFAULT inventories while in HOME
            Ammo defAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
            defAmmo.Clear();
            if (isHost)
            {
                for (int i = 0; i < 7; i++) defAmmo.MaybeAddToSlot(Identifiable.Id.ROCK_PLORT, null);
                GuestBag gNormal;
                if (!test.bags.TryGetValue(2UL, out gNormal)) { gNormal = new GuestBag(); test.bags[2UL] = gNormal; }
                for (int i = 0; i < 9; i++) gNormal.Claim(53000 + i, Identifiable.Id.PINK_PLORT);
            }
            else
            {
                for (int i = 0; i < 9; i++) defAmmo.MaybeAddToSlot(Identifiable.Id.PINK_PLORT, null);
            }

            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            Vector3 safePos = Vector3.zero;
            yield return Z53EnterValleySafe(scene, tp, role, drainTick, p => safePos = p);

            // Wait peer in VALLEY
            string myV = isHost ? "H_V" : "G_V";
            string peerV = isHost ? "G_V" : "H_V";
            bool sawPeerV = false;
            float nextBP = 0f;
            float bDl = Time.realtimeSinceStartup + 18f;
            while (!sawPeerV && Time.realtimeSinceStartup < bDl)
            {
                if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup >= nextBP)
                { Z53SendPhase(send, myV); nextBP = Time.realtimeSinceStartup + 0.35f; }
                drainTick();
                if (phases.Contains(peerV)) sawPeerV = true;
                yield return null;
            }
            if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY) Z53SendPhase(send, myV);
            VerifyZ53(sawPeerV, role + " saw peer in VALLEY");

            if (!isHost)
            {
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
                VerifyZ53(scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.NIMBLE_VALLEY, "guest naturally switched to NIMBLE_VALLEY");
                tp.TeleportTo(safePos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            }
            else
            {
                float vw = Time.realtimeSinceStartup + 3f;
                while (Time.realtimeSinceStartup < vw && !test.IsPeerInTempAmmo(2UL)) { drainTick(); yield return null; }
                test.OnTempAmmoPeerRegionChanged(2UL, (int)RegionRegistry.RegionSetId.VALLEY);
                tp.TeleportTo(safePos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            }

            Ammo valAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
            valAmmo.Clear();
            if (isHost)
            {
                for (int i = 0; i < 5; i++) valAmmo.MaybeAddToSlot(Identifiable.Id.QUICKSILVER_PLORT, null);
                for (int i = 0; i < 21; i++) valAmmo.MaybeAddToSlot(Identifiable.Id.VALLEY_AMMO_1, null);
                for (int i = 0; i < 2; i++) valAmmo.MaybeAddToSlot(Identifiable.Id.VALLEY_AMMO_2, null);
                GuestBag tempBag = test.GetActiveBagForPlayer(2UL);
                tempBag.ClaimTempAmmo(Identifiable.Id.VALLEY_AMMO_1, 15);
                tempBag.ClaimTempAmmo(Identifiable.Id.VALLEY_AMMO_3, 2);
                test.guestValleyPlorts[2UL] = 3;
                test.CommitGuestValleyPlortsCache();
            }
            else
            {
                for (int i = 0; i < 3; i++) valAmmo.MaybeAddToSlot(Identifiable.Id.QUICKSILVER_PLORT, null);
                for (int i = 0; i < 15; i++) valAmmo.MaybeAddToSlot(Identifiable.Id.VALLEY_AMMO_1, null);
                for (int i = 0; i < 2; i++) valAmmo.MaybeAddToSlot(Identifiable.Id.VALLEY_AMMO_3, null);
            }

            Vector3 fallPos = new Vector3(-200f, 12f, -950f);
            PlayerDeathHandler pdh = scene.Player.GetComponent<PlayerDeathHandler>();
            var dipField = AccessTools.Field(typeof(PlayerDeathHandler), "deathInProgress");

            if (isHost)
            {
                double t0 = scene.TimeDirector.WorldTime();
                Debug.Log("[Z53] HOST BASELINE " + Z53AmmoState(scene) + " | " + Z53HostGuestLedgers(test));
                Z53SendPhase(send, "PHASE_A_FALL_GUEST");

                bool survivorLocked = false;
                float aEnd = Time.realtimeSinceStartup + 22f;
                bool guestDoneA = false;
                while (!guestDoneA && Time.realtimeSinceStartup < aEnd)
                {
                    drainTick();
                    if (LockOnDeath.Instance != null && LockOnDeath.Instance.Locked()) survivorLocked = true;
                    while (phases.Count > 0)
                        if (phases.Dequeue() == "PHASE_A_GUEST_REVIVED") guestDoneA = true;
                    yield return null;
                }
                double tA = scene.TimeDirector.WorldTime();
                int qsAfterA = test.GetGuestValleyPlortCount(2UL);
                byte qsCacheAfterA = 0;
                LoadedGuestValleyPlorts.TryGetValue(2UL, out qsCacheAfterA);
                Debug.Log("[Z53] HOST AFTER_A dt=" + (tA - t0).ToString("F1") + " survivorLocked=" + survivorLocked +
                    " qsCache=" + qsCacheAfterA + " " + Z53AmmoState(scene) + " | " + Z53HostGuestLedgers(test));
                VerifyZ53(guestDoneA, "host observed PHASE_A_GUEST_REVIVED");
                VerifyZ53(!survivorLocked, "host survivor was never locked during guest death");
                VerifyZ53(Math.Abs(tA - t0) < 3600.0, "worldTime did not jump day on guest death (dt=" + (tA - t0).ToString("F1") + ")");
                VerifyZ53(defAmmo.GetSlotCount(0) == 7, "host DEFAULT ROCK_PLORT unchanged after guest death");
                VerifyZ53(valAmmo.GetSlotCount(0) == 5 && valAmmo.GetSlotCount(1) == 21 && valAmmo.GetSlotCount(2) == 2,
                    "host VALLEY ammo unchanged after guest death");
                VerifyZ53(knockoutRx >= 1, "host received guest Knockout packet (count=" + knockoutRx + ")");
                VerifyZ53(qsAfterA == 0, "host cleared guestValleyPlorts[2UL] to 0 (got " + qsAfterA + ")");
                VerifyZ53(qsCacheAfterA == 0, "host cleared savedGuestValleyPlorts[2UL] cache to 0 (got " + qsCacheAfterA + ")");
                GuestBag normAfterA; test.bags.TryGetValue(2UL, out normAfterA);
                VerifyZ53(normAfterA != null && normAfterA.GetCountForSync(Identifiable.Id.PINK_PLORT) == 0,
                    "host cleared fallen guest normal bag PINK_PLORT=0 (matches vanilla/host symmetry)");

                // Reconnect check #1 (right after death clear): real ForgetPeer(2UL) -> qs/cache/normal all stay 0!
                test.ForgetPeer(2UL);
                byte qsAfterDc1 = test.GetGuestValleyPlortCount(2UL);
                byte cacheAfterDc1 = 0; LoadedGuestValleyPlorts.TryGetValue(2UL, out cacheAfterDc1);
                GuestBag normDc1; test.bags.TryGetValue(2UL, out normDc1);
                int pinkDc1 = normDc1 != null ? normDc1.GetCountForSync(Identifiable.Id.PINK_PLORT) : -1;
                VerifyZ53(qsAfterDc1 == 0 && cacheAfterDc1 == 0 && pinkDc1 == 0,
                    "reconnect #1 after death clear stays 0 (qs=" + qsAfterDc1 + " cache=" + cacheAfterDc1 + " pink=" + pinkDc1 + ")");
                Debug.Log("[Z53] OK ForgetPeer(2UL) after death clear: qs=0 cache=0 normalPink=0");

                // Re-seed: guest returns to VALLEY and legitimately active-pulls 1 real QUICKSILVER_PLORT
                string rePullMsg = null;
                float wr = Time.realtimeSinceStartup + 18f;
                while (rePullMsg == null && Time.realtimeSinceStartup < wr)
                {
                    drainTick();
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph == "GUEST_REENTERED_VALLEY") rePullMsg = ph;
                    }
                    yield return null;
                }
                VerifyZ53(rePullMsg != null, "host saw GUEST_REENTERED_VALLEY");
                tp.TeleportTo(safePos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                Vector3 plortPos = safePos + Vector3.right * 1.6f + Vector3.up * 0.4f;
                Vector3 guestPullPos = safePos + Vector3.right * 4.4f;
                GameObject plortObj = SRBehaviour.InstantiateActor(qsPrefab, RegionRegistry.RegionSetId.VALLEY, plortPos, Quaternion.identity, false);
                var pRb = plortObj.GetComponent<Rigidbody>();
                if (pRb != null) { pRb.velocity = Vector3.zero; pRb.angularVelocity = Vector3.zero; }
                long actorId = Identifiable.GetActorId(plortObj);
                VerifyZ53(actorId > 0, "host spawned re-pull plort actorId=" + actorId);
                Z53SendPhase(send, string.Format("REPULL_PLORT|{0}|{1:F2}|{2:F2}|{3:F2}|{4:F2}|{5:F2}|{6:F2}",
                    actorId, plortPos.x, plortPos.y, plortPos.z, guestPullPos.x, guestPullPos.y, guestPullPos.z));

                float rDl = Time.realtimeSinceStartup + 14f;
                while (Time.realtimeSinceStartup < rDl && test.GetGuestValleyPlortCount(2UL) < 1)
                { test.nextEntities = 0f; drainTick(); yield return null; }
                VerifyZ53(test.GetGuestValleyPlortCount(2UL) == 1, "host recorded guest legitimate re-pull qs=1");

                // Reconnect check #2 (after post-revive legitimate re-pull qs=1): real ForgetPeer(2UL) -> qs stays 1!
                test.ForgetPeer(2UL);
                test.SendGuestValleyPlortSync(2UL);
                VerifyZ53(test.GetGuestValleyPlortCount(2UL) == 1, "reconnect #2 after re-pull keeps qs=1");
                Debug.Log("[Z53] OK ForgetPeer(2UL) after re-pull: qs stayed 1");

                // Phase B: Host falls into real void while guest stays alive with qs=1
                double tB0 = scene.TimeDirector.WorldTime();
                Z53SendPhase(send, "PHASE_B_FALL_HOST");
                yield return new WaitForSeconds(0.3f);
                scene.Player.transform.position = fallPos;
                float bWait = Time.realtimeSinceStartup + 18f;
                bool hostSawLock = false, hostSawDip = false;
                while (Time.realtimeSinceStartup < bWait)
                {
                    drainTick();
                    bool dip = dipField != null && pdh != null && (bool)dipField.GetValue(pdh);
                    if (dip) hostSawDip = true;
                    if (LockOnDeath.Instance != null && LockOnDeath.Instance.Locked()) hostSawLock = true;
                    if ((hostSawLock || hostSawDip) && !dip && LockOnDeath.Instance != null && !LockOnDeath.Instance.Locked()) break;
                    yield return null;
                }
                yield return new WaitForSeconds(1.2f);
                drainTick();
                double tB1 = scene.TimeDirector.WorldTime();
                Debug.Log("[Z53] HOST AFTER_B hostSawDip=" + hostSawDip + " hostSawLock=" + hostSawLock + " dt=" + (tB1 - tB0).ToString("F1") + " " + Z53AmmoState(scene) + " | " + Z53HostGuestLedgers(test));
                VerifyZ53(hostSawLock || hostSawDip, "host triggered real death on fallthrough");
                VerifyZ53(Math.Abs(tB1 - tB0) < 3600.0, "worldTime did not jump day on host death (dt=" + (tB1 - tB0).ToString("F1") + ")");
                VerifyZ53(test.GetGuestValleyPlortCount(2UL) == 1, "host death did NOT clear guest qs=1");
                GuestBag normAfterB; test.bags.TryGetValue(2UL, out normAfterB);
                VerifyZ53(normAfterB != null && normAfterB.GetCountForSync(Identifiable.Id.PINK_PLORT) == 0, "host death left guest normalPink=0 (unchanged)");
                Z53SendPhase(send, "PHASE_B_HOST_REVIVED");

                float hEnd = Time.realtimeSinceStartup + 12f;
                while (!peerDone && Time.realtimeSinceStartup < hEnd) { drainTick(); yield return null; }
                send(new[] { Z53Done });
            }
            else
            {
                Debug.Log("[Z53] GUEST BASELINE " + Z53AmmoState(scene));
                float wA = Time.realtimeSinceStartup + 15f;
                while (!phases.Contains("PHASE_A_FALL_GUEST") && Time.realtimeSinceStartup < wA) { drainTick(); yield return null; }
                VerifyZ53(phases.Contains("PHASE_A_FALL_GUEST"), "guest saw PHASE_A_FALL_GUEST");

                // Phase A: Guest falls into real void
                double tA0 = scene.TimeDirector.WorldTime();
                scene.Player.transform.position = fallPos;
                bool guestSawLock = false, guestSawDip = false;
                float gAW = Time.realtimeSinceStartup + 18f;
                while (Time.realtimeSinceStartup < gAW)
                {
                    drainTick();
                    bool dip = dipField != null && pdh != null && (bool)dipField.GetValue(pdh);
                    if (dip) guestSawDip = true;
                    if (LockOnDeath.Instance != null && LockOnDeath.Instance.Locked()) guestSawLock = true;
                    if ((guestSawLock || guestSawDip) && !dip && LockOnDeath.Instance != null && !LockOnDeath.Instance.Locked()) break;
                    yield return null;
                }
                // Wait 2.0s after revive to ensure NO stale rebound back to 3!
                float reboundCheck = Time.realtimeSinceStartup + 2.0f;
                while (Time.realtimeSinceStartup < reboundCheck) { drainTick(); yield return null; }
                double tA1 = scene.TimeDirector.WorldTime();
                Debug.Log("[Z53] GUEST AFTER_A guestSawDip=" + guestSawDip + " guestSawLock=" + guestSawLock +
                    " dt=" + (tA1 - tA0).ToString("F1") + " clearedRx=" + clearedRx + " " + Z53AmmoState(scene));
                VerifyZ53(guestSawLock || guestSawDip, "guest triggered real death on fallthrough");
                VerifyZ53(Math.Abs(tA1 - tA0) < 3600.0, "guest worldTime did not jump day on guest death");
                VerifyZ53(defAmmo.GetSlotCount(0) == 0, "guest DEFAULT PINK_PLORT=0 cleared after VALLEY death (matches vanilla/host symmetry)");
                VerifyZ53(valAmmo.GetSlotCount(0) == 0 && valAmmo.GetSlotCount(1) == 0 && valAmmo.GetSlotCount(2) == 0,
                    "guest VALLEY slots 0/1/2 all cleared with NO rebound (got " + valAmmo.GetSlotCount(0) + "," + valAmmo.GetSlotCount(1) + "," + valAmmo.GetSlotCount(2) + ")");
                Z53SendPhase(send, "PHASE_A_GUEST_REVIVED");

                // Re-enter VALLEY & legitimately pull 1 real QUICKSILVER_PLORT before Phase B
                yield return Z53EnterValleySafe(scene, tp, role, drainTick, p => safePos = p);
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
                VerifyZ53(scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.NIMBLE_VALLEY, "guest re-entered NIMBLE_VALLEY");
                Z53SendPhase(send, "GUEST_REENTERED_VALLEY");

                string rpMsg = null;
                float wrp = Time.realtimeSinceStartup + 15f;
                while (rpMsg == null && Time.realtimeSinceStartup < wrp)
                {
                    drainTick();
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("REPULL_PLORT|")) rpMsg = ph;
                    }
                    yield return null;
                }
                VerifyZ53(rpMsg != null, "guest received REPULL_PLORT");
                var rp = rpMsg.Split('|');
                long actorId = long.Parse(rp[1]);
                Vector3 plortPos = new Vector3(float.Parse(rp[2]), float.Parse(rp[3]), float.Parse(rp[4]));
                Vector3 guestPullPos = new Vector3(float.Parse(rp[5]), float.Parse(rp[6]), float.Parse(rp[7]));
                tp.TeleportTo(guestPullPos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                Physics.SyncTransforms();

                MultiplayerProfile.SmokeInput = true;
                float pullDl = Time.realtimeSinceStartup + 12f;
                while (Time.realtimeSinceStartup < pullDl && valAmmo.GetSlotCount(0) < 1)
                {
                    bool blk; Vector3 mPos;
                    if (Z51TryGetMirrorPullBlocked(test.entities, actorId, out blk, out mPos)) Z51AimAt(scene.Player, mPos);
                    else Z51AimAt(scene.Player, plortPos);
                    drainTick();
                    yield return null;
                }
                MultiplayerProfile.SmokeInput = false;
                VerifyZ53(valAmmo.GetSlotCount(0) == 1, "guest legitimately re-pulled qs=1 before Phase B (got " + valAmmo.GetSlotCount(0) + ")");

                // Phase B: Guest stays alive and observes host fall
                float wB = Time.realtimeSinceStartup + 15f;
                while (!phases.Contains("PHASE_B_FALL_HOST") && Time.realtimeSinceStartup < wB) { drainTick(); yield return null; }
                VerifyZ53(phases.Contains("PHASE_B_FALL_HOST"), "guest saw PHASE_B_FALL_HOST");
                double tB0 = scene.TimeDirector.WorldTime();
                bool gLocked = false, hostDoneB = false;
                float wBD = Time.realtimeSinceStartup + 22f;
                while (!hostDoneB && Time.realtimeSinceStartup < wBD)
                {
                    drainTick();
                    if (LockOnDeath.Instance != null && LockOnDeath.Instance.Locked()) gLocked = true;
                    while (phases.Count > 0)
                        if (phases.Dequeue() == "PHASE_B_HOST_REVIVED") hostDoneB = true;
                    yield return null;
                }
                double tB1 = scene.TimeDirector.WorldTime();
                Debug.Log("[Z53] GUEST AFTER_B dt=" + (tB1 - tB0).ToString("F1") + " survivorLocked=" + gLocked + " " + Z53AmmoState(scene));
                VerifyZ53(hostDoneB, "guest observed PHASE_B_HOST_REVIVED");
                VerifyZ53(!gLocked, "guest survivor was never locked during host death");
                VerifyZ53(Math.Abs(tB1 - tB0) < 3600.0, "guest worldTime did not jump day on host death");
                VerifyZ53(defAmmo.GetSlotCount(0) == 0, "guest DEFAULT PINK_PLORT=0 unchanged during host death");
                VerifyZ53(valAmmo.GetSlotCount(0) == 1, "guest post-revive qs=1 unchanged during host death");
                send(new[] { Z53Done });
            }

            MultiplayerProfile.SmokeInput = null;
            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
