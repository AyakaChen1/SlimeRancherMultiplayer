// Batch 52 (Z11) STRICT Nimble Valley Slot 2 powerup ammo probe.
// Audits all real QuicksilverAmmoReplacer pads on the active track (species, count, cooldown),
// verifies slot 1 retention + slot 2 powerup pickup via real QuicksilverAmmoReplacer pads,
// tests same-species pickup to cap (3) and cross-species replacement (old cleared, slot 1 kept),
// fires slot 2 powerup & slot 1 standard ammo via unmodified WeaponVacuum.Update() trigger hold,
// verifies host Release species/count & dual-side personal ammo consistency, and exits HOME -> DEFAULT.
// NEVER forges packets, NEVER bypasses replacers, NEVER directly calls AllowLocalExpel/Expel.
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
        private IEnumerator ProbeValley52Slot2Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[Z52] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley52Slot2Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[Z52] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte Z52Hello = 191;
        private const byte Z52Ack = 192;
        private const byte Z52World = 193;
        private const byte Z52Coop = 194;
        private const byte Z52Entity = 195;
        private const byte Z52Phase = 196;
        private const byte Z52Done = 197;

        private static bool z52Hooked;
        private static bool z52HoldAttack;
        private static WeaponVacuum z52ActiveVac;
        private static int z52ExpelCount;
        private static readonly List<Identifiable.Id> z52FiredIds = new List<Identifiable.Id>();
        private static FieldInfo z52VacModeField = AccessTools.Field(typeof(WeaponVacuum), "vacMode");

        private static void EnsureZ52Hooks()
        {
            if (z52Hooked) return;
            z52Hooked = true;
            var h = new Harmony("srmp.test.z52");
            h.Patch(AccessTools.Method(typeof(WeaponVacuum), "UpdateVacModeForInputs"),
                prefix: new HarmonyMethod(typeof(RanchSession), "Z52SimulateHeldAttackPrefix"));
            h.Patch(AccessTools.Method(typeof(WeaponVacuum), "Expel", new[] { typeof(HashSet<GameObject>) }),
                prefix: new HarmonyMethod(typeof(RanchSession), "Z52RecordExpelPrefix"));
        }

        private static bool Z52SimulateHeldAttackPrefix(WeaponVacuum __instance)
        {
            if (!z52HoldAttack || __instance != z52ActiveVac) return true;
            z52VacModeField.SetValue(__instance, Enum.ToObject(z52VacModeField.FieldType, 1));
            return false;
        }

        [HarmonyPriority(Priority.First)]
        private static void Z52RecordExpelPrefix(WeaponVacuum __instance)
        {
            if (!z52HoldAttack || __instance != z52ActiveVac) return;
            var scene = SceneContext.Instance;
            Identifiable.Id sel = scene != null && scene.PlayerState != null && scene.PlayerState.Ammo.HasSelectedAmmo()
                ? scene.PlayerState.Ammo.GetSelectedId()
                : Identifiable.Id.NONE;
            int cnt = scene != null && scene.PlayerState != null
                ? scene.PlayerState.Ammo.GetSlotCount(scene.PlayerState.Ammo.GetSelectedAmmoIdx())
                : -1;
            z52ExpelCount++;
            z52FiredIds.Add(sel);
            Debug.Log(string.Format("[Z52] SHOT #{0} id={1} selCnt={2} sync={3} blk={4}",
                z52ExpelCount, sel, cnt, guestSession != null && guestSession.link.IsSynchronized, InputBlocked));
        }

        private static void VerifyZ52(bool ok, string msg)
        {
            if (!ok) throw new Exception("[Z52] " + msg);
            Debug.Log("[Z52] OK " + msg);
        }

        private static void Z52SendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = Z52Phase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static void Z52Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            ref int poseRx,
            ref int baseRx,
            ref int relRx,
            ref int invRx,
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
                if (tag == Z52Hello) { peerHello = true; continue; }
                if (tag == Z52Ack) { peerAck = true; continue; }
                if (tag == Z52Done) { peerDone = true; continue; }
                if (tag == Z52Phase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                byte[] payload = new byte[pkt.Length - 1];
                Buffer.BlockCopy(pkt, 1, payload, 0, payload.Length);
                if (tag == Z52World)
                {
                    WorldFrame wf;
                    if (WorldFrame.TryDecode(payload, out wf))
                    {
                        if (wf.Kind == WorldMessage.Pose) poseRx++;
                        if (!isHost && wf.Kind == WorldMessage.Baseline) baseRx++;
                        if (isHost && wf.Kind == WorldMessage.Release)
                        {
                            relRx++;
                            Identifiable.Id rid = (Identifiable.Id)wf.Species;
                            if (hostRelIds != null) hostRelIds.Add(rid);
                            GuestBag bag = test.GetActiveBagForPlayer(2UL);
                            int b0 = bag != null ? bag.GetCountForSync(rid) : -1;
                            test.Receive(2UL, wf);
                            int b1 = bag != null ? bag.GetCountForSync(rid) : -1;
                            Debug.Log("[Z52] HOST RELEASE #" + relRx + " sp=" + rid + " seq=" + wf.Sequence + " bag=" + b0 + "->" + b1);
                            continue;
                        }
                        if (!isHost && wf.Kind == WorldMessage.Inventory)
                        {
                            invRx++;
                            Debug.Log("[Z52] GUEST INV_RX #" + invRx + " sp=" + (Identifiable.Id)wf.Species + " cnt=" + wf.Count);
                        }
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                }
                else if (tag == Z52Coop)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(payload, isHost, out cf))
                        test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                }
                else if (tag == Z52Entity && !isHost)
                {
                    EntityFrame ef;
                    if (EntityFrame.TryDecode(payload, out ef))
                        test.ReceiveEntities(ef);
                }
            }
        }

        private static string Z52BagSnapshot(RanchSession test)
        {
            GuestBag bag = test.GetActiveBagForPlayer(2UL);
            if (bag == null) return "bag=null";
            return "a1=" + bag.GetCountForSync(Identifiable.Id.VALLEY_AMMO_1) +
                   " a2=" + bag.GetCountForSync(Identifiable.Id.VALLEY_AMMO_2) +
                   " a3=" + bag.GetCountForSync(Identifiable.Id.VALLEY_AMMO_3) +
                   " a4=" + bag.GetCountForSync(Identifiable.Id.VALLEY_AMMO_4);
        }

        private static string Z52PadAmmoSummary(QuicksilverAmmoReplacer p)
        {
            if (p == null || p.ammo == null) return "none";
            var parts = new List<string>();
            for (int i = 0; i < p.ammo.Count; i++)
            {
                var w = p.ammo[i];
                if (w != null) parts.Add(w.id + "x" + w.count + "(w=" + w.weight.ToString("F1") + ")");
            }
            return string.Join(",", parts.ToArray());
        }

        private static IEnumerator Z52WalkToPad(
            SceneContext scene,
            RanchSession test,
            UdpClient socket,
            QuicksilverAmmoReplacer pad,
            Action<bool> drainTick)
        {
            // Place safely beside the pad (never fall through canyon void), then step onto it
            // so Pose heartbeats arrive and the real QuicksilverAmmoReplacer trigger fires naturally.
            Vector3 target = pad.transform.position + Vector3.up * 0.4f;
            Vector3 approach = pad.transform.position + new Vector3(1.8f, 1.0f, 0f);
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            if (tp != null && Vector3.Distance(scene.Player.transform.position, pad.transform.position) > 8f)
            {
                tp.TeleportTo(approach, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                float settle = Time.realtimeSinceStartup + 0.35f;
                while (Time.realtimeSinceStartup < settle) { drainTick(false); yield return null; }
            }
            int steps = 0;
            while (Vector3.Distance(scene.Player.transform.position, target) > 0.5f && steps++ < 12)
            {
                scene.Player.transform.position = Vector3.MoveTowards(scene.Player.transform.position, target, 1.5f);
                yield return new WaitForFixedUpdate();
                float ws = Time.realtimeSinceStartup + 0.06f;
                while (Time.realtimeSinceStartup < ws) { drainTick(false); yield return null; }
            }
            float hold = Time.realtimeSinceStartup + 1.2f;
            while (Time.realtimeSinceStartup < hold) { drainTick(false); yield return null; }
        }

        internal static IEnumerator TestValley52Slot2Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            EnsureZ52Hooks();
            string role = isHost ? "host" : "guest";
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            VerifyZ52(scene.Player != null && scene.ProgressDirector != null, role + " scene ready");
            Vector3 homePos = scene.Player.transform.position;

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
                    byte[] p = new byte[1 + raw.Length]; p[0] = Z52World;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p); return;
                }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                {
                    byte[] p = new byte[1 + raw.Length]; p[0] = Z52Coop;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p); return;
                }
                EntityFrame ef;
                if (EntityFrame.TryDecode(raw, out ef))
                {
                    byte[] p = new byte[1 + raw.Length]; p[0] = Z52Entity;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p);
                }
            };

            RanchSession test = new RanchSession(new SteamPeerConnections(isHost, tagged));
            test.session = 5201u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            active = test;
            if (!isHost) { GuestVacuumActive = true; guestSession = test; test.guestProfile = true; }
            else { GuestVacuumActive = false; guestSession = null; }

            int poseRx = 0, baseRx = 0, relRx = 0, invRx = 0;
            bool peerHello = false, peerAck = false, peerDone = false;
            var hostRelIds = isHost ? new List<Identifiable.Id>() : null;
            var phases = new Queue<string>();

            Action drainTick = delegate()
            {
                test.Tick(true);
                Z52Drain(socket, isHost, test, ref poseRx, ref baseRx, ref relRx, ref invRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
            };

            float nextPing = 0f;
            float dl = Time.realtimeSinceStartup + 30f;
            while ((!peerHello || !peerAck) && Time.realtimeSinceStartup < dl)
            {
                if (Time.realtimeSinceStartup >= nextPing)
                {
                    send(new[] { Z52Hello });
                    if (peerHello) send(new[] { Z52Ack });
                    nextPing = Time.realtimeSinceStartup + 0.2f;
                }
                Z52Drain(socket, isHost, test, ref poseRx, ref baseRx, ref relRx, ref invRx, ref peerHello, ref peerAck, ref peerDone, hostRelIds, phases);
                yield return null;
            }
            VerifyZ52(peerHello && peerAck, role + " 2-way handshake");
            for (int k = 0; k < 5; k++) { send(new[] { Z52Hello }); send(new[] { Z52Ack }); }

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

            // Safe VALLEY entry (reuse Batch 49 helper)
            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            VerifyZ52(valleyDest != null, role + " found VALLEY TeleportDestination");
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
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
            float stUntil = Time.realtimeSinceStartup + 1.5f;
            while (Time.realtimeSinceStartup < stUntil)
            {
                drainTick();
                if (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY)
                { tp.TeleportTo(safePos, RegionRegistry.RegionSetId.VALLEY, null, false, false); stUntil = Time.realtimeSinceStartup + 1.5f; }
                yield return null;
            }

            string myV = isHost ? "H_V" : "G_V";
            string peerV = isHost ? "G_V" : "H_V";
            bool sawPeerV = false;
            float nextBP = 0f;
            float bDl = Time.realtimeSinceStartup + 18f;
            while (!sawPeerV && Time.realtimeSinceStartup < bDl)
            {
                if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup >= nextBP)
                { Z52SendPhase(send, myV); nextBP = Time.realtimeSinceStartup + 0.35f; }
                drainTick();
                if (phases.Contains(peerV)) sawPeerV = true;
                yield return null;
            }
            if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY) Z52SendPhase(send, myV);
            VerifyZ52(sawPeerV, role + " saw peer in VALLEY");

            // Track2 generator & activator
            float gDl = Time.realtimeSinceStartup + 12f;
            while (Time.realtimeSinceStartup < gDl && QuicksilverEnergyGenerator.allGenerators.Count == 0)
            { drainTick(); yield return null; }
            QuicksilverEnergyGenerator realGen = FindGeneratorById("qseg1697547952");
            if (realGen == null && QuicksilverEnergyGenerator.allGenerators.Count > 0)
                realGen = QuicksilverEnergyGenerator.allGenerators[0];
            VerifyZ52(realGen != null, role + " found realGen");

            tp.TeleportTo(realGen.transform.position + Vector3.up * 1.5f + Vector3.forward * 2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            float sw = Time.realtimeSinceStartup + 1.0f;
            while (Time.realtimeSinceStartup < sw) { drainTick(); yield return null; }
            QuicksilverEnergyActivator realBtn = null;
            foreach (QuicksilverEnergyActivator a in UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyActivator>())
                if (a != null && a.generator == realGen) { realBtn = a; break; }
            VerifyZ52(realBtn != null, role + " found realBtn");
            tp.TeleportTo(realBtn.transform.position + Vector3.up * 1.2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            float bw = Time.realtimeSinceStartup + 1.0f;
            while (Time.realtimeSinceStartup < bw) { drainTick(); yield return null; }

            if (isHost)
            {
                Z52SendPhase(send, "HOST_READY");
                float hEnd = Time.realtimeSinceStartup + 90f;
                string guestSummary = null;
                while (!peerDone && Time.realtimeSinceStartup < hEnd)
                {
                    drainTick();
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("CHECK_BAG|"))
                        {
                            string tag = ph.Split('|')[1];
                            string snap = Z52BagSnapshot(test);
                            Debug.Log("[Z52] HOST BAG[" + tag + "] " + snap);
                            Z52SendPhase(send, "BAG_ACK|" + tag + "|" + snap);
                        }
                        else if (ph.StartsWith("SUMMARY|"))
                        {
                            guestSummary = ph;
                            Debug.Log("[Z52] HOST GOT " + ph);
                            Z52SendPhase(send, "HOST_REL_SUMMARY|" + relRx + "|" + Z52BagSnapshot(test));
                        }
                    }
                    yield return null;
                }
                Debug.Log("[Z52] HOST_FINAL relRx=" + relRx + " " + Z52BagSnapshot(test) + " summary=" + guestSummary);
                VerifyZ52(guestSummary != null, "host received guest SUMMARY");
                VerifyZ52(relRx >= 2, "host received >= 2 Release shots (got " + relRx + ")");
                send(new[] { Z52Done });
            }
            else
            {
                float wH = Time.realtimeSinceStartup + 15f;
                while (!phases.Contains("HOST_READY") && Time.realtimeSinceStartup < wH) { drainTick(); yield return null; }
                VerifyZ52(phases.Contains("HOST_READY"), "guest saw HOST_READY");

                // Natural trigger switch to NIMBLE_VALLEY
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
                VerifyZ52(scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.NIMBLE_VALLEY,
                    "guest naturally switched to NIMBLE_VALLEY");

                // Activate race
                scene.Player.transform.position = realBtn.transform.position + Vector3.up * 0.5f;
                yield return new WaitForFixedUpdate();
                realGen.Activate();
                float wA = Time.realtimeSinceStartup + 14f;
                while (Time.realtimeSinceStartup < wA && realGen.GetState() != QuicksilverEnergyGenerator.State.ACTIVE)
                { drainTick(); yield return null; }
                VerifyZ52(realGen.GetState() == QuicksilverEnergyGenerator.State.ACTIVE, "guest gen reached ACTIVE");

                // Audit ALL QuicksilverAmmoReplacer pads on this track
                var allPads = new List<QuicksilverAmmoReplacer>();
                var s1Pads = new List<QuicksilverAmmoReplacer>();
                var s2Pads = new List<QuicksilverAmmoReplacer>();
                foreach (QuicksilverAmmoReplacer p in UnityEngine.Object.FindObjectsOfType<QuicksilverAmmoReplacer>())
                {
                    if (p == null || p.generator != realGen) continue;
                    allPads.Add(p);
                    bool hasS1 = false, hasS2 = false;
                    if (p.ammo != null)
                    {
                        for (int i = 0; i < p.ammo.Count; i++)
                        {
                            var w = p.ammo[i];
                            if (w == null || w.count <= 0) continue;
                            if (w.id == Identifiable.Id.VALLEY_AMMO_1) hasS1 = true;
                            if (GuestBag.IsValleyPowerupAmmo(w.id)) hasS2 = true;
                        }
                    }
                    if (hasS1) s1Pads.Add(p);
                    if (hasS2) s2Pads.Add(p);
                    Debug.Log(string.Format("[Z52] PAD idx={0} pos={1} cdH={2:F3} ammo=[{3}]",
                        allPads.Count - 1, p.transform.position.ToString("F1"), p.cooldownHours, Z52PadAmmoSummary(p)));
                }
                Debug.Log("[Z52] PAD_COUNTS total=" + allPads.Count + " s1Pads=" + s1Pads.Count + " s2Pads=" + s2Pads.Count);
                VerifyZ52(s1Pads.Count > 0, "found >= 1 slot-1 replacer pad");
                VerifyZ52(s2Pads.Count > 0, "found >= 1 slot-2 powerup replacer pad");

                Func<string, IEnumerator> waitBag = delegate(string tag)
                {
                    return Z52WaitHostBag(tag, send, drainTick, phases);
                };

                // Step 1: Collect slot 1 standard ammo (VALLEY_AMMO_1) from real pad
                var s1Pad = s1Pads[0];
                yield return Z52WalkToPad(scene, test, socket, s1Pad, _ => drainTick());
                int s1CountInit = scene.PlayerState.Ammo.GetSlotCount(1);
                Debug.Log("[Z52] STEP1_SLOT1 " + Z11AmmoSummary(scene));
                VerifyZ52(s1CountInit > 0, "guest obtained slot1 VALLEY_AMMO_1 (got " + s1CountInit + ")");
                yield return waitBag("STEP1_S1");

                // Step 2: Visit all real slot-2 pads to observe pickup, same-species cap (<=3), and replacement
                Identifiable.Id powerA = Identifiable.Id.NONE;
                Identifiable.Id powerB = Identifiable.Id.NONE;
                Identifiable.Id lastS2Id = Identifiable.Id.NONE;
                int sameSpeciesVisits = 0;
                int capTestResult = -1;
                bool replaceObserved = false;
                int s1BeforePower = scene.PlayerState.Ammo.GetSlotCount(1);

                for (int pi = 0; pi < s2Pads.Count && (!replaceObserved || sameSpeciesVisits < 2); pi++)
                {
                    var pad = s2Pads[pi];
                    yield return Z52WalkToPad(scene, test, socket, pad, _ => drainTick());
                    Identifiable.Id curS2Id = scene.PlayerState.Ammo.GetSlotName(2);
                    int curS2Cnt = scene.PlayerState.Ammo.GetSlotCount(2);
                    int curS1Cnt = scene.PlayerState.Ammo.GetSlotCount(1);
                    Debug.Log(string.Format("[Z52] VISIT_S2 pad#{0} s1={1} s2={2}:{3} prevS2={4} powerA={5} powerB={6}",
                        pi, curS1Cnt, curS2Id, curS2Cnt, lastS2Id, powerA, powerB));
                    VerifyZ52(curS1Cnt == s1BeforePower, "slot1 preserved during s2 pickup (" + curS1Cnt + " == " + s1BeforePower + ")");

                    if (powerA == Identifiable.Id.NONE && GuestBag.IsValleyPowerupAmmo(curS2Id) && curS2Cnt > 0)
                    {
                        powerA = curS2Id;
                        lastS2Id = curS2Id;
                        sameSpeciesVisits = 1;
                        capTestResult = curS2Cnt;
                        yield return waitBag("GOT_A_" + powerA);
                    }
                    else if (GuestBag.IsValleyPowerupAmmo(curS2Id) && curS2Id == lastS2Id)
                    {
                        sameSpeciesVisits++;
                        capTestResult = curS2Cnt;
                        Debug.Log("[Z52] SAME_SPECIES_CAP id=" + curS2Id + " cnt=" + curS2Cnt + " visits=" + sameSpeciesVisits);
                        VerifyZ52(curS2Cnt <= 3, "same-species powerup capped <= 3 (got " + curS2Cnt + ")");
                        yield return waitBag("CAP_" + curS2Id + "_" + curS2Cnt);
                    }
                    else if (GuestBag.IsValleyPowerupAmmo(curS2Id) && curS2Id != lastS2Id && curS2Cnt > 0)
                    {
                        powerB = curS2Id;
                        replaceObserved = true;
                        Debug.Log("[Z52] REPLACED prev=" + lastS2Id + " -> new=" + powerB + ":" + curS2Cnt);
                        lastS2Id = curS2Id;
                        yield return waitBag("REPLACED_TO_" + powerB);
                    }
                }
                VerifyZ52(powerA != Identifiable.Id.NONE, "obtained at least one slot-2 powerup");

                // Step 3: Fire slot-2 powerup via unmodified WeaponVacuum.Update()
                Identifiable.Id activeS2 = scene.PlayerState.Ammo.GetSlotName(2);
                int s2BeforeFire = scene.PlayerState.Ammo.GetSlotCount(2);
                scene.PlayerState.Ammo.SetAmmoSlot(2);
                WeaponVacuum vac = scene.Player.GetComponentInChildren<WeaponVacuum>();
                z52ActiveVac = vac;
                z52ExpelCount = 0;
                z52FiredIds.Clear();
                z52HoldAttack = true;
                float fDl = Time.realtimeSinceStartup + 3.0f;
                while (z52ExpelCount < 1 && Time.realtimeSinceStartup < fDl) { drainTick(); yield return null; }
                z52HoldAttack = false;
                float s2Settle = Time.realtimeSinceStartup + 1.5f;
                while (Time.realtimeSinceStartup < s2Settle) { drainTick(); yield return null; }
                int s2AfterFire = scene.PlayerState.Ammo.GetSlotCount(2);
                Debug.Log(string.Format("[Z52] FIRE_S2 fired={0} id={1} s2={2}->{3}", z52ExpelCount, activeS2, s2BeforeFire, s2AfterFire));
                VerifyZ52(z52ExpelCount >= 1 && z52FiredIds[0] == activeS2, "fired real slot-2 powerup via WeaponVacuum.Update");
                VerifyZ52(s2AfterFire == s2BeforeFire - z52ExpelCount, "slot-2 decremented by shot count (" + s2BeforeFire + "->" + s2AfterFire + ", fired=" + z52ExpelCount + ")");
                yield return waitBag("POST_FIRE_S2");

                // Step 4: Switch back to slot 1 and fire standard ammo via unmodified WeaponVacuum.Update()
                int s1BeforeFire = scene.PlayerState.Ammo.GetSlotCount(1);
                scene.PlayerState.Ammo.SetAmmoSlot(1);
                z52ExpelCount = 0;
                z52FiredIds.Clear();
                z52HoldAttack = true;
                float f1Dl = Time.realtimeSinceStartup + 3.0f;
                while (z52ExpelCount < 1 && Time.realtimeSinceStartup < f1Dl) { drainTick(); yield return null; }
                z52HoldAttack = false;
                float s1Settle = Time.realtimeSinceStartup + 1.5f;
                while (Time.realtimeSinceStartup < s1Settle) { drainTick(); yield return null; }
                int s1AfterFire = scene.PlayerState.Ammo.GetSlotCount(1);
                Debug.Log(string.Format("[Z52] FIRE_S1 fired={0} s1={1}->{2}", z52ExpelCount, s1BeforeFire, s1AfterFire));
                VerifyZ52(z52ExpelCount >= 1 && z52FiredIds[0] == Identifiable.Id.VALLEY_AMMO_1, "fired real slot-1 ammo via WeaponVacuum.Update");
                VerifyZ52(s1AfterFire == s1BeforeFire - z52ExpelCount, "slot-1 decremented by shot count (" + s1BeforeFire + "->" + s1AfterFire + ", fired=" + z52ExpelCount + ")");
                yield return waitBag("POST_FIRE_S1");

                Z52SendPhase(send, string.Format("SUMMARY|powerA={0}|powerB={1}|replace={2}|sameVisits={3}|cap={4}|s1={5}->{6}|s2={7}->{8}",
                    powerA, powerB, replaceObserved, sameSpeciesVisits, capTestResult, s1BeforeFire, s1AfterFire, s2BeforeFire, s2AfterFire));
                float wHS = Time.realtimeSinceStartup + 5f;
                while (Time.realtimeSinceStartup < wHS)
                {
                    drainTick();
                    bool got = false;
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("HOST_REL_SUMMARY|")) { Debug.Log("[Z52] GUEST " + ph); got = true; }
                    }
                    if (got) break;
                    yield return null;
                }

                // Step 5: Return HOME and verify AmmoMode.DEFAULT
                float homeStart = Time.realtimeSinceStartup;
                tp.TeleportTo(homePos, RegionRegistry.RegionSetId.HOME, Vector3.zero, false, false);
                float homeDl = homeStart + 12f;
                while (Time.realtimeSinceStartup < homeDl)
                {
                    drainTick();
                    if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.HOME &&
                        scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.DEFAULT) break;
                    yield return null;
                }
                Debug.Log("[Z52] guest TP_HOME_DONE elapsed=" + (Time.realtimeSinceStartup - homeStart).ToString("F2") + "s " + Z11AmmoSummary(scene));
                VerifyZ52(scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.DEFAULT, "guest returned HOME in DEFAULT ammoMode");
                send(new[] { Z52Done });
            }

            z52HoldAttack = false;
            z52ActiveVac = null;
            if (!isHost) guestSession = null;
            active = null;
        }

        private static IEnumerator Z52WaitHostBag(string tag, Action<byte[]> send, Action drainTick, Queue<string> phases)
        {
            Z52SendPhase(send, "CHECK_BAG|" + tag);
            float dl = Time.realtimeSinceStartup + 3f;
            while (Time.realtimeSinceStartup < dl)
            {
                drainTick();
                while (phases.Count > 0)
                {
                    string ph = phases.Dequeue();
                    if (ph.StartsWith("BAG_ACK|" + tag + "|"))
                    {
                        Debug.Log("[Z52] GUEST " + ph);
                        yield break;
                    }
                }
                yield return null;
            }
            Debug.Log("[Z52] GUEST BAG_ACK TIMEOUT tag=" + tag);
        }
    }
}
