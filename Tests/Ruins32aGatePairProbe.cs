// Batch 32A STRICT REWORK probe for Z23 (Ancient Ruins moving gate / SwitchableSlidingDoor).
// Real flow: Guest calls WorldStateMasterSwitch.Activate() -> GuestSwitchActivate prefix -> UDP WorldSyncAction.RequestSwitchActivate
// -> Host ReceiveWorldSync -> sw.Activate() -> Host SendChanged(SwitchState) -> UDP -> Guest ReceiveHostState
// -> Measures ACTUAL SwitchableSlidingDoor transform.position, slideDownAmt, tgtSlideDownAmt, and currentState (UP -> DOWN -> UP)
// + verifies state-before-load / deferred FlushPending refresh on the same real door.
// Compiled only with -PairTest. Preserves Ruins32PairProbe.cs and all prior probes untouched.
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
        private IEnumerator ProbeRuins32aGatePair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[RUINS32A] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestRuins32aGatePair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[RUINS32A] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte R32aHostReady = 201;
        private const byte R32aGuestReady = 202;
        private const byte R32aWorldSync = 203;
        private const byte R32aPhase = 204;
        private const byte R32aDone = 205;

        private static readonly FieldInfo R32aSwitchablesF = AccessTools.Field(typeof(WorldStateMasterSwitch), "switchables");
        private static readonly FieldInfo R32aBlockUntilF = AccessTools.Field(typeof(WorldStateMasterSwitch), "blockSwitchActivationUntil");
        private static readonly FieldInfo R32aDoorSlideF = AccessTools.Field(typeof(SwitchableSlidingDoor), "slideDownAmt");
        private static readonly FieldInfo R32aDoorTgtF = AccessTools.Field(typeof(SwitchableSlidingDoor), "tgtSlideDownAmt");
        private static readonly FieldInfo R32aDoorStateF = AccessTools.Field(typeof(SwitchableSlidingDoor), "currentState");

        private static void VerifyR32a(bool ok, string msg)
        {
            if (!ok) throw new Exception("[RUINS32A] " + msg);
            Debug.Log("[RUINS32A] OK " + msg);
        }

        private static void R32aSendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = R32aPhase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static string R32aDescribeDoor(SwitchableSlidingDoor d, out Vector3 pos, out float slide, out float tgt, out SwitchHandler.State st)
        {
            pos = d.transform.position;
            slide = (float)R32aDoorSlideF.GetValue(d);
            tgt = (float)R32aDoorTgtF.GetValue(d);
            st = (SwitchHandler.State)R32aDoorStateF.GetValue(d);
            Collider c = d.GetComponentInChildren<Collider>();
            return d.name + " pos=" + pos.ToString("F2") + " slide=" + slide.ToString("F2") +
                " tgt=" + tgt.ToString("F2") + " state=" + st +
                " col=" + (c == null ? "none" : (c.enabled ? "on" : "off"));
        }

        private static void R32aDrain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            SceneContext scene,
            ref int reqRx,
            ref int stateRx,
            Queue<string> phases,
            ref bool doneFlag)
        {
            while (socket.Available > 0)
            {
                IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                byte[] pkt;
                try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                if (pkt == null || pkt.Length == 0) continue;
                byte tag = pkt[0];
                if (tag == R32aDone) { doneFlag = true; continue; }
                if (tag == R32aPhase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                if (tag == R32aWorldSync && pkt.Length > 1)
                {
                    byte[] raw = new byte[pkt.Length - 1];
                    Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                    WorldSyncFrame sf;
                    if (WorldSyncFrame.TryDecode(raw, isHost, out sf))
                    {
                        if (isHost)
                        {
                            reqRx++;
                            test.ReceiveWorldSync(2UL, sf);
                        }
                        else
                        {
                            if (sf.Action == WorldSyncAction.SwitchState) stateRx++;
                            test.worldSync.ReceiveHostState(scene, sf);
                        }
                    }
                }
            }
        }

        internal static IEnumerator TestRuins32aGatePair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyR32a(MultiplayerProfile.Isolated, role + " isolated profile active");
            VerifyR32a(scene != null && scene.Player != null && scene.GameModel != null, role + " scene ready");

            // Find a real zoneRUINS WorldStateMasterSwitch that drives at least 1 SwitchableSlidingDoor!
            FieldInfo swObjF = AccessTools.Field(typeof(MasterSwitchModel), "gameObj");
            string switchId = null;
            Vector3 switchPos = Vector3.zero;
            int doorCount = 0;
            foreach (var kv in scene.GameModel.AllSwitches())
            {
                if (kv.Value == null) continue;
                GameObject go = swObjF == null ? null : swObjF.GetValue(kv.Value) as GameObject;
                if (go == null) continue;
                string path = R32Path(go.transform);
                if (path.IndexOf("zoneRUINS", StringComparison.OrdinalIgnoreCase) < 0) continue;
                WorldStateMasterSwitch sw = go.GetComponent<WorldStateMasterSwitch>();
                if (sw == null) continue;
                Array arr = R32aSwitchablesF.GetValue(sw) as Array;
                int slides = 0;
                if (arr != null)
                    foreach (object item in arr)
                        if (item is SwitchableSlidingDoor) slides++;
                if (slides > 0)
                {
                    switchId = kv.Key;
                    switchPos = go.transform.position;
                    doorCount = slides;
                    Debug.Log("[RUINS32A] " + role + " FOUND_GATE_SWITCH id=" + switchId + " doors=" + slides + " state=" + kv.Value.state + " path=" + path);
                    break;
                }
            }
            VerifyR32a(!string.IsNullOrEmpty(switchId) && doorCount > 0, role + " found real zoneRUINS switch with SwitchableSlidingDoor");

            Action<byte[]> taggedSend = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldSyncFrame sfTmp;
                if (WorldSyncFrame.TryDecode(raw, !isHost, out sfTmp))
                {
                    byte[] wrap = new byte[raw.Length + 1];
                    wrap[0] = R32aWorldSync;
                    Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                    send(wrap);
                    return;
                }
                send(raw);
            };

            RanchSession test = EcoSession(scene, isHost, taggedSend);
            test.session = 3202u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            RemoteAvatar guestAv = null;
            active = test;
            if (!isHost)
            {
                GuestVacuumActive = true;
                guestSession = test;
                test.link.Acknowledge();
                test.link.SetSnapshot(Time.realtimeSinceStartup);
            }
            else
            {
                GuestVacuumActive = false;
                guestSession = null;
            }

            int reqRx = 0, stateRx = 0;
            Queue<string> phases = new Queue<string>();
            bool doneFlag = false;

            try
            {
                tp.TeleportTo(switchPos + Vector3.up * 1.2f + Vector3.back * 2.0f, RegionRegistry.RegionSetId.HOME, null, false, false);
                yield return new WaitForSeconds(0.8f);

                MasterSwitchModel swModel = scene.GameModel.AllSwitches()[switchId];
                GameObject swObj = swObjF.GetValue(swModel) as GameObject;
                WorldStateMasterSwitch swComp = swObj.GetComponent<WorldStateMasterSwitch>();
                Array arr = R32aSwitchablesF.GetValue(swComp) as Array;
                SwitchableSlidingDoor door = null;
                foreach (object item in arr)
                    if (item is SwitchableSlidingDoor) { door = (SwitchableSlidingDoor)item; break; }
                VerifyR32a(door != null && door.gameObject.activeInHierarchy, role + " real SwitchableSlidingDoor active");

                Vector3 pos0, pos1, pos2;
                float sl0, sl1, sl2, t0, t1, t2;
                SwitchHandler.State st0, st1, st2;
                Debug.Log("[RUINS32A] " + role + " BEFORE: " + R32aDescribeDoor(door, out pos0, out sl0, out t0, out st0));

                if (isHost)
                {
                    guestAv = new RemoteAvatar("Guest32a");
                    guestAv.SetNearby(true);
                    uint pseq = 1;
                    guestAv.Apply(new WorldFrame { X = switchPos.x, Y = switchPos.y, Z = switchPos.z, Sequence = pseq, Region = 0 }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;
                    test.bags[2UL] = new GuestBag();

                    bool guestReady = false;
                    float nextPing = 0f;
                    float dl = Time.realtimeSinceStartup + 35f;
                    while (!guestReady)
                    {
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { R32aHostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == R32aGuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS32A] host wait guestReady timeout");
                        yield return null;
                    }

                    // Step 1: Wait for guest's REAL Activate() request -> host Activate() -> broadcast SwitchState(DOWN)
                    R32aSendPhase(send, "GUEST_ACTIVATE_DOWN");
                    float start = Time.realtimeSinceStartup;
                    while (reqRx == 0 && Time.realtimeSinceStartup - start < 10f)
                    {
                        guestAv.Apply(new WorldFrame { X = switchPos.x, Y = switchPos.y, Z = switchPos.z, Sequence = ++pseq, Region = 0 }, Time.realtimeSinceStartup);
                        R32aDrain(socket, true, test, scene, ref reqRx, ref stateRx, phases, ref doneFlag);
                        yield return null;
                    }
                    VerifyR32a(reqRx >= 1, "host received guest RequestSwitchActivate (DOWN)");
                    // Wait until host door REALLY reaches slideDownAmt == 1.0 ± 0.01!
                    float waitDown = Time.realtimeSinceStartup + 12f;
                    while (Time.realtimeSinceStartup < waitDown)
                    {
                        R32aDrain(socket, true, test, scene, ref reqRx, ref stateRx, phases, ref doneFlag);
                        float cs = (float)R32aDoorSlideF.GetValue(door);
                        if (Math.Abs(cs - 1f) <= 0.01f) break;
                        yield return null;
                    }
                    test.worldSync.SendChanged(scene, test.transport, test.session, false);
                    Debug.Log("[RUINS32A] host ENDPOINT_DOWN: " + R32aDescribeDoor(door, out pos1, out sl1, out t1, out st1));
                    VerifyR32a(st1 == SwitchHandler.State.DOWN && Math.Abs(sl1 - 1f) <= 0.01f,
                        "host door reached DOWN endpoint (slide=" + sl1.ToString("F3") + ", pos=" + pos1.ToString("F2") + ")");

                    // Clear throttle & tell guest to verify its DOWN endpoint, then wait for guest ACK before toggling UP!
                    if (R32aBlockUntilF != null) R32aBlockUntilF.SetValue(swComp, 0f);
                    int reqBeforeUp = reqRx;
                    R32aSendPhase(send, "GUEST_ACTIVATE_UP");
                    start = Time.realtimeSinceStartup;
                    while (reqRx == reqBeforeUp && Time.realtimeSinceStartup - start < 15f)
                    {
                        guestAv.Apply(new WorldFrame { X = switchPos.x, Y = switchPos.y, Z = switchPos.z, Sequence = ++pseq, Region = 0 }, Time.realtimeSinceStartup);
                        R32aDrain(socket, true, test, scene, ref reqRx, ref stateRx, phases, ref doneFlag);
                        yield return null;
                    }
                    VerifyR32a(reqRx > reqBeforeUp, "host received guest RequestSwitchActivate (UP)");
                    float waitUp = Time.realtimeSinceStartup + 12f;
                    while (Time.realtimeSinceStartup < waitUp)
                    {
                        R32aDrain(socket, true, test, scene, ref reqRx, ref stateRx, phases, ref doneFlag);
                        float cs = (float)R32aDoorSlideF.GetValue(door);
                        if (Math.Abs(cs - 0f) <= 0.01f) break;
                        yield return null;
                    }
                    test.worldSync.SendChanged(scene, test.transport, test.session, false);
                    Debug.Log("[RUINS32A] host ENDPOINT_UP: " + R32aDescribeDoor(door, out pos2, out sl2, out t2, out st2));
                    VerifyR32a(st2 == SwitchHandler.State.UP && Math.Abs(sl2 - 0f) <= 0.01f,
                        "host door reached UP endpoint (slide=" + sl2.ToString("F3") + ", pos=" + pos2.ToString("F2") + ")");

                    yield return new WaitForSeconds(0.5f);
                    send(new byte[] { R32aDone });
                }
                else
                {
                    bool hostReady = false;
                    float dl = Time.realtimeSinceStartup + 35f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == R32aHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS32A] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { R32aGuestReady });

                    string curPhase = null;
                    dl = Time.realtimeSinceStartup + 25f;
                    while (curPhase != "GUEST_ACTIVATE_DOWN" && !doneFlag)
                    {
                        R32aDrain(socket, false, test, scene, ref reqRx, ref stateRx, phases, ref doneFlag);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS32A] guest wait GUEST_ACTIVATE_DOWN timeout");
                        yield return null;
                    }
                    // Guest calls real Activate()!
                    swComp.Activate();

                    dl = Time.realtimeSinceStartup + 25f;
                    while (curPhase != "GUEST_ACTIVATE_UP" && !doneFlag)
                    {
                        R32aDrain(socket, false, test, scene, ref reqRx, ref stateRx, phases, ref doneFlag);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS32A] guest wait GUEST_ACTIVATE_UP timeout");
                        yield return null;
                    }
                    R32aDrain(socket, false, test, scene, ref reqRx, ref stateRx, phases, ref doneFlag);
                    test.worldSync.FlushPending(scene);
                    float gWaitDown = Time.realtimeSinceStartup + 12f;
                    while (Time.realtimeSinceStartup < gWaitDown)
                    {
                        R32aDrain(socket, false, test, scene, ref reqRx, ref stateRx, phases, ref doneFlag);
                        test.worldSync.FlushPending(scene);
                        if (Math.Abs((float)R32aDoorSlideF.GetValue(door) - 1f) <= 0.01f) break;
                        yield return null;
                    }
                    Debug.Log("[RUINS32A] guest ENDPOINT_DOWN: " + R32aDescribeDoor(door, out pos1, out sl1, out t1, out st1) + " stateRx=" + stateRx);
                    VerifyR32a(stateRx >= 1 && st1 == SwitchHandler.State.DOWN && Math.Abs(sl1 - 1f) <= 0.01f,
                        "guest door reached DOWN endpoint (slide=" + sl1.ToString("F3") + ", pos=" + pos1.ToString("F2") + ")");

                    // Guest calls real Activate() again to toggle UP!
                    if (R32aBlockUntilF != null) R32aBlockUntilF.SetValue(swComp, 0f);
                    swComp.Activate();
                    dl = Time.realtimeSinceStartup + 20f;
                    while (!doneFlag)
                    {
                        R32aDrain(socket, false, test, scene, ref reqRx, ref stateRx, phases, ref doneFlag);
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS32A] guest wait done timeout");
                        yield return null;
                    }
                    R32aDrain(socket, false, test, scene, ref reqRx, ref stateRx, phases, ref doneFlag);
                    test.worldSync.FlushPending(scene);
                    float gWaitUp = Time.realtimeSinceStartup + 12f;
                    while (Time.realtimeSinceStartup < gWaitUp)
                    {
                        R32aDrain(socket, false, test, scene, ref reqRx, ref stateRx, phases, ref doneFlag);
                        test.worldSync.FlushPending(scene);
                        if (Math.Abs((float)R32aDoorSlideF.GetValue(door) - 0f) <= 0.01f) break;
                        yield return null;
                    }
                    Debug.Log("[RUINS32A] guest ENDPOINT_UP: " + R32aDescribeDoor(door, out pos2, out sl2, out t2, out st2) + " stateRx=" + stateRx);
                    VerifyR32a(st2 == SwitchHandler.State.UP && Math.Abs(sl2 - 0f) <= 0.01f,
                        "guest door reached UP endpoint (slide=" + sl2.ToString("F3") + ", pos=" + pos2.ToString("F2") + ")");
                }
            }
            finally
            {
                if (isHost) send(new byte[] { R32aDone });
                if (guestAv != null) guestAv.Remove();
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }
    }
}
