// Batch 50 (Z11) STRICT same-track Nimble Valley real input-chain probe:
// Reuses Batch 49's safe valley landing, natural AmmoModeTrigger switch, real Tick sync,
// real generator activation, and real QuicksilverAmmoReplacer pickup.
// Then borrows Batch 48's hold-trigger simulation (WeaponVacuum.UpdateVacModeForInputs prefix)
// so unmodified WeaponVacuum.Update() fires >= 3 consecutive shots.
// Verifies: host received exact species & count, guest local ammo and host GuestBag decremented
// identically, and exit to HOME restores AmmoMode.DEFAULT.
// NEVER calls AllowLocalExpel/Expel directly, NEVER forges packets, NEVER manually sets AmmoMode.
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
        private IEnumerator ProbeValley50Z11Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[Z11] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley50Z11Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[Z11] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte Z11HostHello = 211;
        private const byte Z11GuestHello = 212;
        private const byte Z11Ack = 213;
        private const byte Z11World = 214;
        private const byte Z11Coop = 215;
        private const byte Z11Entity = 216;
        private const byte Z11Phase = 217;
        private const byte Z11Done = 218;

        private static bool z11Hooked;
        private static bool z11HoldAttack;
        private static WeaponVacuum z11ActiveVac;
        private static int z11ExpelCount;
        private static float z11LastExpelTime;
        private static float z11FireStart;
        private static readonly List<Identifiable.Id> z11FiredIds = new List<Identifiable.Id>();
        private static readonly List<float> z11ShotTimes = new List<float>();
        private static FieldInfo z11VacModeField = AccessTools.Field(typeof(WeaponVacuum), "vacMode");

        private static void EnsureZ11Hooks()
        {
            if (z11Hooked) return;
            z11Hooked = true;
            var h = new Harmony("srmp.test.z11");
            h.Patch(AccessTools.Method(typeof(WeaponVacuum), "UpdateVacModeForInputs"),
                prefix: new HarmonyMethod(typeof(RanchSession), "Z11SimulateHeldAttackPrefix"));
            h.Patch(AccessTools.Method(typeof(WeaponVacuum), "Expel", new[] { typeof(HashSet<GameObject>) }),
                prefix: new HarmonyMethod(typeof(RanchSession), "Z11RecordExpelPrefix"));
        }

        private static bool Z11SimulateHeldAttackPrefix(WeaponVacuum __instance)
        {
            if (!z11HoldAttack || __instance != z11ActiveVac) return true;
            // Only simulate holding the vanilla shoot trigger (VacMode.SHOOT = 1).
            z11VacModeField.SetValue(__instance, Enum.ToObject(z11VacModeField.FieldType, 1));
            return false;
        }

        [HarmonyPriority(Priority.First)]
        private static void Z11RecordExpelPrefix(WeaponVacuum __instance)
        {
            if (!z11HoldAttack || __instance != z11ActiveVac) return;
            var scene = SceneContext.Instance;
            Identifiable.Id sel = scene != null && scene.PlayerState != null && scene.PlayerState.Ammo.HasSelectedAmmo()
                ? scene.PlayerState.Ammo.GetSelectedId()
                : Identifiable.Id.NONE;
            int cnt = scene != null && scene.PlayerState != null
                ? scene.PlayerState.Ammo.GetSlotCount(scene.PlayerState.Ammo.GetSelectedAmmoIdx())
                : -1;
            float now = Time.realtimeSinceStartup;
            float dt = z11LastExpelTime > 0f ? (now - z11LastExpelTime) : 0f;
            z11LastExpelTime = now;
            z11ExpelCount++;
            z11FiredIds.Add(sel);
            z11ShotTimes.Add(now - z11FireStart);
            bool syncOk = guestSession != null && guestSession.link.IsSynchronized;
            Debug.Log(string.Format("[Z11] SHOT #{0} t={1:F3} dt={2:F3} id={3} selCnt={4} sync={5} blk={6}",
                z11ExpelCount, now - z11FireStart, dt, sel, cnt, syncOk, InputBlocked));
        }

        private static void VerifyZ11(bool ok, string msg)
        {
            if (!ok) throw new Exception("[Z11] " + msg);
            Debug.Log("[Z11] OK " + msg);
        }

        private static void Z11SendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = Z11Phase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static void Z11Drain(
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
            List<Identifiable.Id> hostRelIds,
            Queue<string> phases)
        {
            while (socket.Available > 0)
            {
                IPEndPoint ep = null;
                byte[] pkt;
                try { pkt = socket.Receive(ref ep); } catch (SocketException) { break; }
                if (pkt == null || pkt.Length == 0) continue;
                byte tag = pkt[0];
                if (tag == Z11HostHello || tag == Z11GuestHello) { peerHello = true; continue; }
                if (tag == Z11Ack) { peerAck = true; continue; }
                if (tag == Z11Done) { peerDone = true; continue; }
                if (tag == Z11Phase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                byte[] payload = new byte[pkt.Length - 1];
                Buffer.BlockCopy(pkt, 1, payload, 0, payload.Length);
                if (tag == Z11World)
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
                            Identifiable.Id rid = (Identifiable.Id)wf.Species;
                            if (hostRelIds != null) hostRelIds.Add(rid);
                            GuestBag bag = test.GetActiveBagForPlayer(2UL);
                            int bagCnt = bag != null ? bag.GetCountForSync(rid) : -1;
                            Debug.Log("[Z11] HOST RELEASE_RX #" + relRx + " sp=" + rid + " seq=" + wf.Sequence + " bagBefore=" + bagCnt);
                            test.Receive(2UL, wf);
                            int bagAfter = bag != null ? bag.GetCountForSync(rid) : -1;
                            Debug.Log("[Z11] HOST RELEASE_DONE #" + relRx + " sp=" + rid + " bagAfter=" + bagAfter);
                            continue;
                        }
                        if (!isHost && wf.Kind == WorldMessage.Inventory)
                        {
                            invRx++;
                            Debug.Log("[Z11] GUEST INV_RX #" + invRx + " sp=" + (Identifiable.Id)wf.Species + " cnt=" + wf.Count);
                        }
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                }
                else if (tag == Z11Coop)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(payload, isHost, out cf))
                    {
                        if (isHost && cf.Action == CoopAction.ValleyAction)
                        {
                            valActionRx++;
                            Debug.Log("[Z11] HOST VALLEY_ACTION_RX #" + valActionRx + " reg=" + cf.Region + " hostReg=" + test.lastRegion + " seq=" + cf.Sequence);
                        }
                        if (!isHost && cf.Action == CoopAction.ValleyState)
                        {
                            valStateRx++;
                            Debug.Log("[Z11] GUEST VALLEY_STATE_RX #" + valStateRx + " reg=" + cf.Region + " guestReg=" + (int)scene.RegionRegistry.GetCurrentRegionSetId());
                        }
                        test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                    }
                }
                else if (tag == Z11Entity && !isHost)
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

        private static string Z11AmmoSummary(SceneContext scene)
        {
            Ammo a = scene.PlayerState.Ammo;
            return "mode=" + scene.PlayerState.GetAmmoMode() +
                   " s0=" + a.GetSlotName(0) + ":" + a.GetSlotCount(0) +
                   " s1=" + a.GetSlotName(1) + ":" + a.GetSlotCount(1) +
                   " s2=" + a.GetSlotName(2) + ":" + a.GetSlotCount(2);
        }

        internal static IEnumerator TestValley50Z11Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            EnsureZ11Hooks();
            string role = isHost ? "host" : "guest";
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            VerifyZ11(scene.Player != null && scene.ProgressDirector != null, role + " scene ready");

            Vector3 homePos = scene.Player.transform.position;

            if (isHost)
            {
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_VALLEY, 1);
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_MOCHI_MISSIONS, 1);
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.ENTER_ZONE_MOCHI_RANCH, 1);
                Debug.Log("[Z11] host UNLOCKED valley & mochi");
            }

            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = Z11World;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                    return;
                }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = Z11Coop;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                    return;
                }
                EntityFrame ef;
                if (EntityFrame.TryDecode(raw, out ef))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = Z11Entity;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                }
            };
            RanchSession test = new RanchSession(new SteamPeerConnections(isHost, tagged));
            test.session = 5011u;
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
            var hostRelIds = isHost ? new List<Identifiable.Id>() : null;
            var phases = new Queue<string>();

            float nextPing = 0f;
            float dl = Time.realtimeSinceStartup + 30f;
            while ((!peerHello || !peerAck) && Time.realtimeSinceStartup < dl)
            {
                if (Time.realtimeSinceStartup >= nextPing)
                {
                    send(new[] { isHost ? Z11HostHello : Z11GuestHello });
                    if (peerHello) send(new[] { Z11Ack });
                    nextPing = Time.realtimeSinceStartup + 0.2f;
                }
                Z11Drain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                yield return null;
            }
            VerifyZ11(peerHello && peerAck, role + " 2-way handshake");
            for (int k = 0; k < 5; k++) { send(new[] { isHost ? Z11HostHello : Z11GuestHello }); send(new[] { Z11Ack }); }

            // Phase 0: HOME sync
            float p0End = Time.realtimeSinceStartup + 4.5f;
            float nextReAck = 0f;
            while (Time.realtimeSinceStartup < p0End)
            {
                if (poseRx == 0 && Time.realtimeSinceStartup >= nextReAck)
                {
                    send(new[] { isHost ? Z11HostHello : Z11GuestHello });
                    send(new[] { Z11Ack });
                    nextReAck = Time.realtimeSinceStartup + 0.25f;
                }
                test.Tick(true);
                Z11Drain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                bool okNow = isHost ? (poseRx > 0 && readyRx > 0 && test.avatars.ContainsKey(2UL))
                                    : (poseRx > 0 && baseRx > 0 && test.link.IsSynchronized && test.avatars.ContainsKey(1UL));
                if (okNow && Time.realtimeSinceStartup > p0End - 2.5f) break;
                yield return null;
            }
            VerifyZ11(poseRx > 0, role + " HOME poseRx=" + poseRx);

            // Phase 1: Enter VALLEY using Batch 49's safe landing & dual-side barrier
            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            VerifyZ11(valleyDest != null, role + " found VALLEY TeleportDestination");
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
            float td = Time.realtimeSinceStartup + 20f;
            while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup < td)
            {
                test.Tick(true);
                Z11Drain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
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
                    Z11Drain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                    yield return null;
                }
            }
            float stableUntil = Time.realtimeSinceStartup + 1.5f;
            while (Time.realtimeSinceStartup < stableUntil)
            {
                test.Tick(true);
                Z11Drain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                if (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY)
                {
                    tp.TeleportTo(safeValleyPos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                    stableUntil = Time.realtimeSinceStartup + 1.5f;
                }
                yield return null;
            }

            string myInValley = isHost ? "HOST_IN_VALLEY" : "GUEST_IN_VALLEY";
            string peerInValley = isHost ? "GUEST_IN_VALLEY" : "HOST_IN_VALLEY";
            bool sawPeerInValley = false;
            float nextBarrierPing = 0f;
            float bDl = Time.realtimeSinceStartup + 18.0f;
            while (!sawPeerInValley && Time.realtimeSinceStartup < bDl)
            {
                if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup >= nextBarrierPing)
                {
                    Z11SendPhase(send, myInValley);
                    nextBarrierPing = Time.realtimeSinceStartup + 0.35f;
                }
                test.Tick(true);
                Z11Drain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                if (phases.Contains(peerInValley)) sawPeerInValley = true;
                yield return null;
            }
            if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY)
                Z11SendPhase(send, myInValley);
            VerifyZ11(sawPeerInValley, role + " saw peer in VALLEY");

            // Wait for real VALLEY sync
            int baseBeforeV = baseRx;
            float vStart = Time.realtimeSinceStartup;
            float vEnd = vStart + 15.0f;
            while (Time.realtimeSinceStartup < vEnd)
            {
                test.Tick(true);
                Z11Drain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                bool okV = isHost ? (test.IsPeerInTempAmmo(2UL) && test.avatars.ContainsKey(2UL) && test.avatars[2UL].Here)
                                  : (baseRx > baseBeforeV && test.link.IsSynchronized && !test.InDifferentWorld && test.avatars.ContainsKey(1UL) && test.avatars[1UL].Here);
                if (okV && Time.realtimeSinceStartup > vStart + 2.0f) break;
                yield return null;
            }
            bool syncedV = isHost ? test.IsPeerInTempAmmo(2UL) : (test.link.IsSynchronized && !test.InDifferentWorld);
            VerifyZ11(syncedV, role + " VALLEY synced (baseDelta=" + (baseRx - baseBeforeV) + ")");

            // Locate track2 generator & activator button
            float gDl = Time.realtimeSinceStartup + 12f;
            while (Time.realtimeSinceStartup < gDl && QuicksilverEnergyGenerator.allGenerators.Count == 0)
            {
                test.Tick(true);
                Z11Drain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                yield return null;
            }
            QuicksilverEnergyGenerator realGen = FindGeneratorById("qseg1697547952");
            if (realGen == null && QuicksilverEnergyGenerator.allGenerators.Count > 0)
                realGen = QuicksilverEnergyGenerator.allGenerators[0];
            VerifyZ11(realGen != null, role + " found realGen");

            tp.TeleportTo(realGen.transform.position + Vector3.up * 1.5f + Vector3.forward * 2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            float sWait = Time.realtimeSinceStartup + 1.0f;
            while (Time.realtimeSinceStartup < sWait)
            {
                test.Tick(true);
                Z11Drain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                yield return null;
            }
            QuicksilverEnergyActivator realBtn = null;
            foreach (QuicksilverEnergyActivator a in UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyActivator>())
                if (a != null && a.generator == realGen) { realBtn = a; break; }
            VerifyZ11(realBtn != null, role + " found realBtn");
            tp.TeleportTo(realBtn.transform.position + Vector3.up * 1.2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            float bWait = Time.realtimeSinceStartup + 1.0f;
            while (Time.realtimeSinceStartup < bWait)
            {
                test.Tick(true);
                Z11Drain(socket, isHost, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                yield return null;
            }

            if (isHost)
            {
                Z11SendPhase(send, "HOST_READY");
                int hostBagBefore = -1;
                Identifiable.Id firedSpecies = Identifiable.Id.NONE;
                string guestFireSummary = null;
                float hEnd = Time.realtimeSinceStartup + 35f;
                while (!peerDone && guestFireSummary == null && Time.realtimeSinceStartup < hEnd)
                {
                    test.Tick(true);
                    Z11Drain(socket, true, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("PRE_FIRE|"))
                        {
                            var parts = ph.Split('|');
                            firedSpecies = (Identifiable.Id)int.Parse(parts[1]);
                            GuestBag bag = test.GetActiveBagForPlayer(2UL);
                            hostBagBefore = bag != null ? bag.GetCountForSync(firedSpecies) : -1;
                            Debug.Log("[Z11] HOST PRE_FIRE sp=" + firedSpecies + " hostBagBefore=" + hostBagBefore);
                            Z11SendPhase(send, "HOST_PRE_FIRE_ACK|" + hostBagBefore);
                        }
                        else if (ph.StartsWith("POST_FIRE|"))
                        {
                            guestFireSummary = ph;
                        }
                    }
                    yield return null;
                }
                VerifyZ11(guestFireSummary != null, "host received POST_FIRE summary");
                var gp = guestFireSummary.Split('|');
                int guestFired = int.Parse(gp[1]);
                int guestBefore = int.Parse(gp[2]);
                int guestAfter = int.Parse(gp[3]);
                Identifiable.Id guestSp = (Identifiable.Id)int.Parse(gp[4]);
                GuestBag finalBag = test.GetActiveBagForPlayer(2UL);
                int hostBagAfter = finalBag != null ? finalBag.GetCountForSync(guestSp) : -1;
                int hostDelta = hostBagBefore - hostBagAfter;
                int guestDelta = guestBefore - guestAfter;

                Debug.Log(string.Format("[Z11] HOST_SUMMARY valActionRx={0} relRx={1} guestFired={2} sp={3} guestAmmo={4}->{5}(-{6}) hostBag={7}->{8}(-{9}) genState={10}",
                    valActionRx, relRx, guestFired, guestSp, guestBefore, guestAfter, guestDelta, hostBagBefore, hostBagAfter, hostDelta, realGen.GetState()));

                VerifyZ11(valActionRx > 0, "host received ValleyOpRequestActivate");
                VerifyZ11(guestFired >= 3, "guest fired >= 3 via WeaponVacuum.Update (got " + guestFired + ")");
                VerifyZ11(relRx == guestFired, "host relRx == guestFired (" + relRx + " == " + guestFired + ")");
                for (int i = 0; i < hostRelIds.Count; i++)
                    VerifyZ11(hostRelIds[i] == guestSp, "host rel[" + i + "] species matches " + guestSp + " (got " + hostRelIds[i] + ")");
                VerifyZ11(hostBagBefore == guestBefore, "initial ammo matches guest (" + hostBagBefore + " == " + guestBefore + ")");
                VerifyZ11(guestDelta == guestFired, "guest ammo decremented by shotCount (" + guestDelta + " == " + guestFired + ")");
                VerifyZ11(hostDelta == guestFired, "host bag decremented by shotCount (" + hostDelta + " == " + guestFired + ")");
                VerifyZ11(hostBagAfter == guestAfter, "final ammo matches guest (" + hostBagAfter + " == " + guestAfter + ")");

                Z11SendPhase(send, "HOST_CHECK|" + relRx + "|" + hostBagBefore + "|" + hostBagAfter);
                float hDoneDl = Time.realtimeSinceStartup + 18f;
                while (!peerDone && Time.realtimeSinceStartup < hDoneDl)
                {
                    test.Tick(true);
                    Z11Drain(socket, true, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                    yield return null;
                }
                send(new[] { Z11Done });
            }
            else
            {
                float wHost = Time.realtimeSinceStartup + 15f;
                while (!phases.Contains("HOST_READY") && Time.realtimeSinceStartup < wHost)
                {
                    test.Tick(true);
                    Z11Drain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                    yield return null;
                }
                VerifyZ11(phases.Contains("HOST_READY"), "guest saw HOST_READY");

                // Natural AmmoModeTrigger switch (NO manual SetAmmoMode!)
                foreach (AmmoModeTrigger t in UnityEngine.Object.FindObjectsOfType<AmmoModeTrigger>())
                {
                    if (t != null && t.onEnter == PlayerState.AmmoMode.NIMBLE_VALLEY)
                    {
                        Debug.Log("[Z11] guest entering active ValleyAmmoSwapTrigger @" + t.transform.position.ToString("F1"));
                        scene.Player.transform.position = t.transform.position;
                        yield return new WaitForFixedUpdate();
                        yield return new WaitForFixedUpdate();
                        break;
                    }
                }
                Debug.Log("[Z11] guest AFTER_TRIG " + Z11AmmoSummary(scene));
                VerifyZ11(scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.NIMBLE_VALLEY,
                    "guest naturally switched to NIMBLE_VALLEY");

                // Activate race
                scene.Player.transform.position = realBtn.transform.position + Vector3.up * 0.5f;
                yield return new WaitForFixedUpdate();
                realGen.Activate();
                float wActive = Time.realtimeSinceStartup + 14f;
                while (Time.realtimeSinceStartup < wActive && realGen.GetState() != QuicksilverEnergyGenerator.State.ACTIVE)
                {
                    test.Tick(true);
                    Z11Drain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                    yield return null;
                }
                VerifyZ11(realGen.GetState() == QuicksilverEnergyGenerator.State.ACTIVE, "guest gen reached ACTIVE");

                // Find active replacer and walk toward it in <=2.5m steps
                QuicksilverAmmoReplacer activePad = null;
                foreach (QuicksilverAmmoReplacer p in UnityEngine.Object.FindObjectsOfType<QuicksilverAmmoReplacer>())
                    if (p != null && p.generator == realGen) { activePad = p; break; }
                VerifyZ11(activePad != null, "guest found activePad");

                Vector3 padTarget = activePad.transform.position + Vector3.up * 0.4f;
                int steps = 0;
                while (Vector3.Distance(scene.Player.transform.position, padTarget) > 0.6f && steps++ < 30)
                {
                    scene.Player.transform.position = Vector3.MoveTowards(scene.Player.transform.position, padTarget, 2.5f);
                    yield return new WaitForFixedUpdate();
                    float ws = Time.realtimeSinceStartup + 0.08f;
                    while (Time.realtimeSinceStartup < ws)
                    {
                        test.Tick(true);
                        Z11Drain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                        yield return null;
                    }
                }
                float wPad = Time.realtimeSinceStartup + 2.5f;
                while (Time.realtimeSinceStartup < wPad)
                {
                    test.Tick(true);
                    Z11Drain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                    yield return null;
                }
                Debug.Log("[Z11] guest AFTER_PAD invRx=" + invRx + " " + Z11AmmoSummary(scene));

                int slot1Cnt = scene.PlayerState.Ammo.GetSlotCount(1);
                int slot2Cnt = scene.PlayerState.Ammo.GetSlotCount(2);
                VerifyZ11(invRx > 0 && (slot1Cnt >= 3 || slot2Cnt >= 3),
                    "guest obtained >= 3 REAL ammo in a single slot (invRx=" + invRx + ", " + Z11AmmoSummary(scene) + ")");
                int slotToFire = slot1Cnt >= 3 ? 1 : 2;
                scene.PlayerState.Ammo.SetAmmoSlot(slotToFire);
                Identifiable.Id fireId = scene.PlayerState.Ammo.GetSlotName(slotToFire);
                int beforeFire = scene.PlayerState.Ammo.GetSlotCount(slotToFire);
                int targetShots = Math.Min(4, beforeFire);

                // Sync PRE_FIRE snapshot with host before pulling trigger
                Z11SendPhase(send, "PRE_FIRE|" + (int)fireId);
                string preAck = null;
                float preDl = Time.realtimeSinceStartup + 3.0f;
                while (preAck == null && Time.realtimeSinceStartup < preDl)
                {
                    test.Tick(true);
                    Z11Drain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("HOST_PRE_FIRE_ACK|")) preAck = ph;
                    }
                    yield return null;
                }
                VerifyZ11(preAck != null, "guest got HOST_PRE_FIRE_ACK");
                int hostBefore = int.Parse(preAck.Split('|')[1]);
                Debug.Log("[Z11] guest PRE_FIRE slot=" + slotToFire + " id=" + fireId + " guestBefore=" + beforeFire + " hostBefore=" + hostBefore + " targetShots=" + targetShots);

                // Hold shoot trigger via WeaponVacuum.UpdateVacModeForInputs prefix ONLY —
                // real WeaponVacuum.Update() handles cadence, Expel(), AllowLocalExpel(), and Release send!
                WeaponVacuum vac = scene.Player.GetComponentInChildren<WeaponVacuum>();
                VerifyZ11(vac != null, "guest WeaponVacuum found");
                z11ActiveVac = vac;
                z11ExpelCount = 0;
                z11LastExpelTime = 0f;
                z11FiredIds.Clear();
                z11ShotTimes.Clear();
                z11FireStart = Time.realtimeSinceStartup;
                z11HoldAttack = true;

                float fireDl = Time.realtimeSinceStartup + 6.0f;
                while (z11ExpelCount < targetShots && Time.realtimeSinceStartup < fireDl)
                {
                    test.Tick(true);
                    Z11Drain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                    yield return null;
                }
                z11HoldAttack = false;

                // Drain so host processes all Release packets and sends back Inventory updates
                float settleDl = Time.realtimeSinceStartup + 2.0f;
                while (Time.realtimeSinceStartup < settleDl)
                {
                    test.Tick(true);
                    Z11Drain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                    yield return null;
                }
                int afterFire = scene.PlayerState.Ammo.GetSlotCount(slotToFire);
                Debug.Log(string.Format("[Z11] GUEST_FIRE_SUMMARY fired={0} sp={1} slot{2}={3}->{4} invRx={5}",
                    z11ExpelCount, fireId, slotToFire, beforeFire, afterFire, invRx));
                VerifyZ11(z11ExpelCount >= 3, "guest fired >= 3 consecutive shots via WeaponVacuum.Update (got " + z11ExpelCount + ")");
                for (int i = 0; i < z11FiredIds.Count; i++)
                    VerifyZ11(z11FiredIds[i] == fireId, "guest shot[" + i + "] id matches " + fireId + " (got " + z11FiredIds[i] + ")");

                Z11SendPhase(send, "POST_FIRE|" + z11ExpelCount + "|" + beforeFire + "|" + afterFire + "|" + (int)fireId);

                // Wait for host cross-check
                string hostCheck = null;
                float hcDl = Time.realtimeSinceStartup + 5.0f;
                while (hostCheck == null && Time.realtimeSinceStartup < hcDl)
                {
                    test.Tick(true);
                    Z11Drain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("HOST_CHECK|")) hostCheck = ph;
                    }
                    yield return null;
                }
                VerifyZ11(hostCheck != null, "guest received HOST_CHECK");
                var hc = hostCheck.Split('|');
                Debug.Log("[Z11] guest HOST_CHECK relRx=" + hc[1] + " hostBag=" + hc[2] + "->" + hc[3]);
                VerifyZ11(int.Parse(hc[1]) == z11ExpelCount, "host relRx matches guest shots (" + hc[1] + " == " + z11ExpelCount + ")");
                VerifyZ11(int.Parse(hc[3]) == afterFire, "host bagAfter matches guest afterFire (" + hc[3] + " == " + afterFire + ")");

                // Return HOME and verify AmmoMode.DEFAULT via production Tick/Drain
                float homeStart = Time.realtimeSinceStartup;
                tp.TeleportTo(homePos, RegionRegistry.RegionSetId.HOME, Vector3.zero, false, false);
                float homeDl = homeStart + 12.0f;
                while (Time.realtimeSinceStartup < homeDl)
                {
                    test.Tick(true);
                    Z11Drain(socket, false, test, scene, ref poseRx, ref readyRx, ref baseRx, ref relRx, ref invRx, ref valActionRx, ref valStateRx, ref entityRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                    if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.HOME &&
                        scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.DEFAULT)
                        break;
                    yield return null;
                }
                Debug.Log("[Z11] guest TP_HOME_DONE elapsed=" + (Time.realtimeSinceStartup - homeStart).ToString("F2") + "s " + Z11AmmoSummary(scene));
                VerifyZ11(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.HOME, "guest returned to HOME region");
                VerifyZ11(scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.DEFAULT, "guest returned HOME in DEFAULT ammoMode");
                send(new[] { Z11Done });
            }

            z11HoldAttack = false;
            z11ActiveVac = null;
            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
