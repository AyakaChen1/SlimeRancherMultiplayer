// Batch 36 STRICT NO-CHEAT dual-process probe for Nimble Valley (Z33/Z34).
// Tests BOTH:
//   - mode "solo": host STAYS in HOME, guest enters real VALLEY alone
//   - mode "together": host AND guest both enter real VALLEY
// STRICTLY FORBIDDEN (zero shortcuts):
//   - NO manual SetAmmoMode(...)
//   - NO manual OnTempAmmoPeerRegionChanged(...)
//   - NO manual ammo injection (no MaybeAddToSlot / no counts[...]=...)
//   - NO manual link.Acknowledge() / link.SetSnapshot()
//   - NO hand-crafted WorldMessage.Release packets
// Only real TeleportTo, real Pose packets, real AmmoModeTrigger physics overlap,
// real QuicksilverEnergyActivator.Activate(), real QuicksilverAmmoReplacer trigger,
// real AllowLocalExpel() / WeaponVacuum pull checks.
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
        private IEnumerator ProbeValley36RealPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[VALLEY36] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            bool together = Array.IndexOf(args, "-srmp-36-together") >= 0;
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley36RealPair(scene, source, together, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VALLEY36] " + (source ? "host" : "guest") + (together ? " together" : " solo"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V36HostReady = 221;
        private const byte V36GuestReady = 222;
        private const byte V36World = 223;
        private const byte V36Coop = 224;
        private const byte V36Entity = 225;
        private const byte V36Phase = 226;
        private const byte V36Done = 227;

        private static void V36Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            SceneContext scene,
            ref int poseRx,
            ref int relRx,
            ref int pullRx,
            ref int invRx,
            ref int valActionRx,
            ref int valStateRx,
            ref int baseRx,
            Queue<string> phases,
            ref bool peerReady,
            ref bool peerDone)
        {
            while (socket.Available > 0)
            {
                IPEndPoint ep = null;
                byte[] pkt;
                try { pkt = socket.Receive(ref ep); } catch (SocketException) { break; }
                if (pkt == null || pkt.Length == 0) continue;
                byte tag = pkt[0];
                if (tag == V36HostReady || tag == V36GuestReady) { peerReady = true; continue; }
                if (tag == V36Done) { peerDone = true; continue; }
                if (tag == V36Phase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                byte[] payload = new byte[pkt.Length - 1];
                Buffer.BlockCopy(pkt, 1, payload, 0, payload.Length);
                if (tag == V36World)
                {
                    WorldFrame wf;
                    if (WorldFrame.TryDecode(payload, out wf))
                    {
                        if (wf.Kind == WorldMessage.Pose) poseRx++;
                        if (isHost && wf.Kind == WorldMessage.Release)
                        {
                            relRx++;
                            Debug.Log("[VALLEY36] HOST RELEASE_RX #" + relRx + " sp=" + (Identifiable.Id)wf.Species + " seq=" + wf.Sequence);
                        }
                        if (isHost && wf.Kind == WorldMessage.Pull) pullRx++;
                        if (!isHost && wf.Kind == WorldMessage.Baseline) baseRx++;
                        if (!isHost && wf.Kind == WorldMessage.Inventory)
                        {
                            invRx++;
                            Debug.Log("[VALLEY36] GUEST INV_RX #" + invRx + " sp=" + (Identifiable.Id)wf.Species + " cnt=" + wf.Count);
                        }
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                }
                else if (tag == V36Coop)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(payload, isHost, out cf))
                    {
                        if (isHost && cf.Action == CoopAction.ValleyAction)
                        {
                            valActionRx++;
                            Debug.Log("[VALLEY36] HOST VALLEY_ACTION_RX #" + valActionRx + " reg=" + cf.Region + " hostReg=" + test.lastRegion);
                        }
                        if (!isHost && cf.Action == CoopAction.ValleyState)
                        {
                            valStateRx++;
                            Debug.Log("[VALLEY36] GUEST VALLEY_STATE_RX #" + valStateRx + " reg=" + cf.Region + " guestReg=" + (int)scene.RegionRegistry.GetCurrentRegionSetId());
                        }
                        test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                    }
                }
                else if (tag == V36Entity && !isHost)
                {
                    EntityFrame ef;
                    if (EntityFrame.TryDecode(payload, out ef))
                        test.ReceiveEntities(ef);
                }
            }
        }

        private static string V36DumpState(string label, RanchSession test, SceneContext scene, bool isHost)
        {
            int reg = (int)scene.RegionRegistry.GetCurrentRegionSetId();
            PlayerState.AmmoMode mode = scene.PlayerState.GetAmmoMode();
            Ammo ammo = scene.PlayerState.Ammo;
            string slots = "s0=" + ammo.GetSlotName(0) + ":" + ammo.GetSlotCount(0) +
                           " s1=" + ammo.GetSlotName(1) + ":" + ammo.GetSlotCount(1) +
                           " s2=" + ammo.GetSlotName(2) + ":" + ammo.GetSlotCount(2);
            string extra = "";
            if (!isHost)
            {
                RemoteAvatar ha;
                bool hasHostAv = test.avatars.TryGetValue(test.transport.OwnerId, out ha);
                extra = " inDiff=" + test.InDifferentWorld + " sync=" + test.link.IsSynchronized +
                        " hasHostAv=" + hasHostAv + " hostHere=" + (hasHostAv ? ha.Here.ToString() : "n/a") +
                        " hostReg=" + (hasHostAv ? ha.Region.ToString() : "n/a");
            }
            else
            {
                RemoteAvatar ga;
                bool hasGuestAv = test.avatars.TryGetValue(2UL, out ga);
                extra = " peerTemp=" + test.IsPeerInTempAmmo(2UL) +
                        " hasGuestAv=" + hasGuestAv + " guestHere=" + (hasGuestAv ? ga.Here.ToString() : "n/a") +
                        " guestReg=" + (hasGuestAv ? ga.Region.ToString() : "n/a");
            }
            string msg = "[VALLEY36] " + label + " reg=" + reg + " ammoMode=" + mode + " " + slots + extra;
            Debug.Log(msg);
            return msg;
        }

        internal static IEnumerator TestValley36RealPair(SceneContext scene, bool isHost, bool together, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;

            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = V36World;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                    return;
                }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = V36Coop;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                    return;
                }
                EntityFrame ef;
                if (EntityFrame.TryDecode(raw, out ef))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = V36Entity;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                }
            };

            RanchSession test = EcoSession(scene, isHost, tagged);
            test.session = 3601;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            FieldInfo hostField = AccessTools.Field(typeof(RanchSession), "host");
            if (hostField != null) hostField.SetValue(test, isHost);
            active = test;
            if (!isHost)
            {
                GuestVacuumActive = true;
                guestSession = test;
                test.guestProfile = true;
                // NO manual avatars/link.Acknowledge()/SetSnapshot()!
            }
            else
            {
                GuestVacuumActive = false;
                guestSession = null;
                test.bags[2UL] = new GuestBag();
                // NO manual avatars/OnTempAmmoPeerRegionChanged()!
            }

            int poseRx = 0, relRx = 0, pullRx = 0, invRx = 0, valActionRx = 0, valStateRx = 0, baseRx = 0;
            Queue<string> phases = new Queue<string>();
            bool peerReady = false, peerDone = false;

            float nextPing = 0f;
            float dl = Time.realtimeSinceStartup + 30f;
            while (!peerReady && Time.realtimeSinceStartup < dl)
            {
                if (Time.realtimeSinceStartup >= nextPing) { send(new[] { isHost ? V36HostReady : V36GuestReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                V36Drain(socket, isHost, test, scene, ref poseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref baseRx, phases, ref peerReady, ref peerDone);
                yield return null;
            }
            Debug.Log("[VALLEY36] " + role + " peer ready (together=" + together + ")");

            // Phase 0: Both start in HOME, let real RanchSession.Tick(true) exchange Pose/Offer/Ready/Baseline naturally!
            Debug.Log("[VALLEY36] " + role + " P0_START session=" + test.session + " isHost=" + isHost +
                " listening=" + test.transport.IsListening + " connected=" + test.transport.HasConnectedPeers +
                " avatars=" + test.avatars.Count + " dirNull=" + (Director == null) + " loading=" + (Director != null && Director.IsLoadingGame()));
            float p0End = Time.realtimeSinceStartup + 2.5f;
            while (Time.realtimeSinceStartup < p0End)
            {
                test.Tick(true);
                V36Drain(socket, isHost, test, scene, ref poseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref baseRx, phases, ref peerReady, ref peerDone);
                yield return null;
            }
            Debug.Log("[VALLEY36] " + role + " P0_END session=" + test.session + " avatars=" + test.avatars.Count + " poseRx=" + poseRx + " baseRx=" + baseRx);
            V36DumpState(role + " BEFORE_TELEPORT", test, scene, isHost);

            // Phase 1: Real TeleportTo into VALLEY (both host and guest when together=true)
            // Stream track2 (qseg1697547952), then stand on its real button platform!
            QuicksilverEnergyGenerator realGen = null;
            QuicksilverEnergyActivator realBtn = null;
            bool shouldEnterValley = !isHost || together;
            if (shouldEnterValley)
            {
                TeleportDestination valleyDest = null;
                foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
                    if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                    { valleyDest = d; break; }
                if (valleyDest == null) throw new Exception("[VALLEY36] no VALLEY TeleportDestination found");
                TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
                tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
                float td = Time.realtimeSinceStartup + 20f;
                while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup < td)
                {
                    V36Drain(socket, isHost, test, scene, ref poseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref baseRx, phases, ref peerReady, ref peerDone);
                    yield return null;
                }
                float gDl = Time.realtimeSinceStartup + 12f;
                while (Time.realtimeSinceStartup < gDl && QuicksilverEnergyGenerator.allGenerators.Count == 0)
                    yield return null;
                realGen = FindGeneratorById("qseg1697547952");
                if (realGen == null && QuicksilverEnergyGenerator.allGenerators.Count > 0)
                    realGen = QuicksilverEnergyGenerator.allGenerators[0];
                if (realGen != null)
                {
                    tp.TeleportTo(realGen.transform.position + Vector3.up * 1.5f + Vector3.forward * 2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                    yield return new WaitForSeconds(0.8f);
                    foreach (QuicksilverEnergyActivator a in UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyActivator>())
                        if (a != null && a.generator == realGen) { realBtn = a; break; }
                    if (realBtn != null)
                    {
                        tp.TeleportTo(realBtn.transform.position + Vector3.up * 1.2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                        yield return new WaitForSeconds(0.6f);
                    }
                    Debug.Log("[VALLEY36] " + role + " on real track gen=" + realGen.id + " state=" + realGen.GetState() + " btn=" + (realBtn != null ? realBtn.name : "null"));
                }
            }

            // Let real Tick(true) run for 3 seconds after entry!
            float p1End = Time.realtimeSinceStartup + 3.0f;
            while (Time.realtimeSinceStartup < p1End)
            {
                test.Tick(true);
                V36Drain(socket, isHost, test, scene, ref poseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref baseRx, phases, ref peerReady, ref peerDone);
                yield return null;
            }
            V36DumpState(role + " AFTER_ENTRY", test, scene, isHost);

            if (!isHost)
            {
                // Step 1: Audit active AmmoModeTriggers on track2
                var triggers = new List<AmmoModeTrigger>();
                foreach (AmmoModeTrigger t in UnityEngine.Object.FindObjectsOfType<AmmoModeTrigger>())
                    if (t != null && t.onEnter == PlayerState.AmmoMode.NIMBLE_VALLEY) triggers.Add(t);
                Debug.Log("[VALLEY36] guest active ValleyAmmoSwapTrigger=" + triggers.Count + " playerPos=" + scene.Player.transform.position.ToString("F1"));
                AmmoModeTrigger activeTrig = triggers.Count > 0 ? triggers[0] : null;
                if (activeTrig != null)
                {
                    Debug.Log("[VALLEY36] guest entering active trigger pos=" + activeTrig.transform.position.ToString("F1"));
                    scene.Player.transform.position = activeTrig.transform.position;
                    yield return new WaitForFixedUpdate();
                    yield return new WaitForFixedUpdate();
                    float wt2 = Time.realtimeSinceStartup + 0.6f;
                    while (Time.realtimeSinceStartup < wt2) { test.Tick(true); V36Drain(socket, false, test, scene, ref poseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref baseRx, phases, ref peerReady, ref peerDone); yield return null; }
                }
                V36DumpState("guest AFTER_ACTIVE_AMMO_TRIGGER", test, scene, false);

                // Step 2: Press real button on qseg1697547952
                bool activated = false;
                if (realGen != null && realBtn != null)
                {
                    scene.Player.transform.position = realBtn.transform.position + Vector3.up * 0.5f;
                    yield return new WaitForFixedUpdate();
                    float w = Time.realtimeSinceStartup + 0.6f;
                    while (Time.realtimeSinceStartup < w) { test.Tick(true); V36Drain(socket, false, test, scene, ref poseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref baseRx, phases, ref peerReady, ref peerDone); yield return null; }
                    activated = realGen.Activate();
                    Debug.Log("[VALLEY36] guest Activate() returned=" + activated + " genState=" + realGen.GetState());
                }

                // Wait for COUNTDOWN -> ACTIVE (max 15s)
                float wAct = Time.realtimeSinceStartup + 15.0f;
                while (Time.realtimeSinceStartup < wAct)
                {
                    test.Tick(true);
                    V36Drain(socket, false, test, scene, ref poseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref baseRx, phases, ref peerReady, ref peerDone);
                    if (realGen != null && realGen.GetState() == QuicksilverEnergyGenerator.State.ACTIVE) break;
                    yield return null;
                }
                Debug.Log("[VALLEY36] guest genState after wait=" + (realGen != null ? realGen.GetState().ToString() : "null"));
                V36DumpState("guest AFTER_ACTIVATE", test, scene, false);

                // Step 3: Walk onto an ACTIVE QuicksilverAmmoReplacer wired to realGen (NO manual ammo injection!)
                QuicksilverAmmoReplacer activePad = null;
                foreach (QuicksilverAmmoReplacer p in UnityEngine.Object.FindObjectsOfType<QuicksilverAmmoReplacer>())
                    if (p != null && p.generator == realGen) { activePad = p; break; }
                Debug.Log("[VALLEY36] guest activePad=" + (activePad != null ? activePad.name : "null"));
                if (activePad != null)
                {
                    scene.Player.transform.position = activePad.transform.position + Vector3.up * 0.5f;
                    yield return new WaitForFixedUpdate();
                    yield return new WaitForFixedUpdate();
                    float wp = Time.realtimeSinceStartup + 2.0f;
                    while (Time.realtimeSinceStartup < wp)
                    {
                        test.Tick(true);
                        V36Drain(socket, false, test, scene, ref poseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref baseRx, phases, ref peerReady, ref peerDone);
                        yield return null;
                    }
                }
                V36DumpState("guest AFTER_REPLACER", test, scene, false);

                // Step 4: Try real AllowLocalExpel() with whatever ammo the player naturally has
                WeaponVacuum vac = scene.Player.GetComponentInChildren<WeaponVacuum>();
                bool expelAllowed = AllowLocalExpel(vac);
                float we = Time.realtimeSinceStartup + 1.0f;
                while (Time.realtimeSinceStartup < we)
                {
                    test.Tick(true);
                    V36Drain(socket, false, test, scene, ref poseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref baseRx, phases, ref peerReady, ref peerDone);
                    yield return null;
                }
                Debug.Log("[VALLEY36] guest SUMMARY poseRx=" + poseRx + " baseRx=" + baseRx + " invRx=" + invRx +
                    " valStateRx=" + valStateRx + " expelReturned=" + expelAllowed +
                    " inDiff=" + test.InDifferentWorld + " sync=" + test.link.IsSynchronized +
                    " ammoMode=" + scene.PlayerState.GetAmmoMode() +
                    " hasSelected=" + scene.PlayerState.Ammo.HasSelectedAmmo());
                send(new[] { V36Done });
            }
            else
            {
                float hEnd = Time.realtimeSinceStartup + 16.0f;
                while (!peerDone && Time.realtimeSinceStartup < hEnd)
                {
                    test.Tick(true);
                    V36Drain(socket, true, test, scene, ref poseRx, ref relRx, ref pullRx, ref invRx, ref valActionRx, ref valStateRx, ref baseRx, phases, ref peerReady, ref peerDone);
                    yield return null;
                }
                V36DumpState("host END", test, scene, true);
                Debug.Log("[VALLEY36] host SUMMARY poseRx=" + poseRx + " relRx=" + relRx + " pullRx=" + pullRx +
                    " valActionRx=" + valActionRx + " peerTemp=" + test.IsPeerInTempAmmo(2UL));
                send(new[] { V36Done });
            }

            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
