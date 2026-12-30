// Batch 32 TWO-PROCESS Ancient Ruins real-scene probe:
//   32A (Z23): Real zoneRUINS WorldStateMasterSwitch + SwitchHandler / moving door sync over UDP.
//   32B (Z28): Real zoneRUINS PuzzleSlot fill sync over UDP + GuardGuestPuzzleSlotTrigger block.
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
        private IEnumerator ProbeRuins32Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[RUINS32] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestRuins32Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[RUINS32] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte R32HostReady = 211;
        private const byte R32GuestReady = 212;
        private const byte R32WorldSync = 213;
        private const byte R32Phase = 214;
        private const byte R32Done = 215;

        private static void VerifyR32(bool ok, string msg)
        {
            if (!ok) throw new Exception("[RUINS32] " + msg);
            Debug.Log("[RUINS32] OK " + msg);
        }

        private static void R32SendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = R32Phase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static string R32Path(Transform t)
        {
            string p = t.name;
            while (t.parent != null) { t = t.parent; p = t.name + "/" + p; }
            return p;
        }

        private static void R32Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            SceneContext scene,
            ref int swRx,
            ref int slotRx,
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
                if (tag == R32Done) { doneFlag = true; continue; }
                if (tag == R32Phase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                if (tag == R32WorldSync && pkt.Length > 1)
                {
                    byte[] raw = new byte[pkt.Length - 1];
                    Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                    WorldSyncFrame sf;
                    if (WorldSyncFrame.TryDecode(raw, isHost, out sf))
                    {
                        if (!isHost)
                        {
                            if (sf.Action == WorldSyncAction.SwitchState) swRx++;
                            if (sf.Action == WorldSyncAction.PuzzleSlot) slotRx++;
                            test.worldSync.ReceiveHostState(scene, sf);
                        }
                        else
                        {
                            test.ReceiveWorldSync(2UL, sf);
                        }
                    }
                    continue;
                }
            }
        }

        internal static IEnumerator TestRuins32Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyR32(MultiplayerProfile.Isolated, role + " isolated profile active");
            VerifyR32(scene != null && scene.Player != null && scene.GameModel != null, role + " scene ready");

            // Find a real Ancient Ruins WorldStateMasterSwitch and PuzzleSlot from GameModel / scene.
            string targetSwitchId = null;
            string targetSlotId = null;
            Vector3 switchPos = Vector3.zero;
            Vector3 slotPos = Vector3.zero;
            FieldInfo swObjF = AccessTools.Field(typeof(MasterSwitchModel), "gameObj");
            FieldInfo slObjF = AccessTools.Field(typeof(PuzzleSlotModel), "gameObj");

            foreach (var kv in scene.GameModel.AllSwitches())
            {
                if (kv.Value == null) continue;
                GameObject go = swObjF == null ? null : swObjF.GetValue(kv.Value) as GameObject;
                if (go == null) continue;
                string path = R32Path(go.transform);
                if (path.IndexOf("zoneRUINS", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    targetSwitchId = kv.Key;
                    switchPos = go.transform.position;
                    Debug.Log("[RUINS32] " + role + " FOUND_SWITCH id=" + kv.Key + " state=" + kv.Value.state + " pos=" + switchPos + " path=" + path);
                    break;
                }
            }
            foreach (var kv in scene.GameModel.AllSlots())
            {
                if (kv.Value == null) continue;
                GameObject go = slObjF == null ? null : slObjF.GetValue(kv.Value) as GameObject;
                if (go == null) continue;
                string path = R32Path(go.transform);
                if (path.IndexOf("zoneRUINS", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    targetSlotId = kv.Key;
                    slotPos = go.transform.position;
                    Debug.Log("[RUINS32] " + role + " FOUND_SLOT id=" + kv.Key + " filled=" + kv.Value.filled + " pos=" + slotPos + " path=" + path);
                    break;
                }
            }
            VerifyR32(!string.IsNullOrEmpty(targetSwitchId), role + " found real zoneRUINS MasterSwitchModel");
            VerifyR32(!string.IsNullOrEmpty(targetSlotId), role + " found real zoneRUINS PuzzleSlotModel");

            Action<byte[]> taggedSend = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldSyncFrame sfTmp;
                if (WorldSyncFrame.TryDecode(raw, !isHost, out sfTmp))
                {
                    byte[] wrap = new byte[raw.Length + 1];
                    wrap[0] = R32WorldSync;
                    Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                    send(wrap);
                    return;
                }
                send(raw);
            };

            RanchSession test = EcoSession(scene, isHost, taggedSend);
            test.session = 3201u;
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

            int swRx = 0, slotRx = 0;
            Queue<string> phases = new Queue<string>();
            bool doneFlag = false;

            try
            {
                // Teleport both into real zoneRUINS near the switch first (so regions wake up!).
                tp.TeleportTo(switchPos + Vector3.up * 2f + Vector3.back * 2f, RegionRegistry.RegionSetId.HOME, null, false, false);
                yield return new WaitForSeconds(0.7f);

                if (isHost)
                {
                    guestAv = new RemoteAvatar("Guest32");
                    guestAv.SetNearby(true);
                    guestAv.Apply(new WorldFrame { X = switchPos.x, Y = switchPos.y, Z = switchPos.z, Sequence = 1, Region = 0 }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;
                    test.bags[2UL] = new GuestBag();

                    bool guestReady = false;
                    float nextPing = 0f;
                    float dl = Time.realtimeSinceStartup + 35f;
                    while (!guestReady)
                    {
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { R32HostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == R32GuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS32] host wait guestReady timeout");
                        yield return null;
                    }

                    // 32A (Z23): Flip real zoneRUINS switch UP -> DOWN and broadcast via RanchWorldSync!
                    MasterSwitchModel swModel = scene.GameModel.AllSwitches()[targetSwitchId];
                    GameObject swObj = swObjF.GetValue(swModel) as GameObject;
                    WorldStateMasterSwitch swComp = swObj == null ? null : swObj.GetComponent<WorldStateMasterSwitch>();
                    VerifyR32(swComp != null, "host live WorldStateMasterSwitch active in zoneRUINS");
                    FieldInfo hField = AccessTools.Field(typeof(WorldStateMasterSwitch), "switchHandler");
                    SwitchHandler sh = hField == null ? null : hField.GetValue(swComp) as SwitchHandler;
                    FieldInfo shStateF = AccessTools.Field(typeof(SwitchHandler), "currState");
                    object shStateBefore = (sh == null || shStateF == null) ? null : shStateF.GetValue(sh);
                    Debug.Log("[RUINS32] HOST 32A BEFORE id=" + targetSwitchId + " model=" + swModel.state + " handler=" + (shStateBefore == null ? "null" : shStateBefore.ToString()) + " active=" + swObj.activeInHierarchy);
                    MethodInfo setAll = AccessTools.Method(typeof(WorldStateMasterSwitch), "SetStateForAll", new Type[] { typeof(SwitchHandler.State), typeof(bool) });
                    VerifyR32(setAll != null, "resolved WorldStateMasterSwitch.SetStateForAll");
                    setAll.Invoke(swComp, new object[] { SwitchHandler.State.DOWN, false });
                    yield return new WaitForSeconds(0.15f);
                    object shStateAfter = (sh == null || shStateF == null) ? null : shStateF.GetValue(sh);
                    Debug.Log("[RUINS32] HOST 32A AFTER id=" + targetSwitchId + " model=" + swModel.state + " handler=" + (shStateAfter == null ? "null" : shStateAfter.ToString()));
                    VerifyR32(swModel.state == SwitchHandler.State.DOWN, "host 32A switch model flipped to DOWN");
                    test.worldSync.SendChanged(scene, test.transport, test.session, false);
                    R32SendPhase(send, "CHECK_32A");
                    yield return new WaitForSeconds(0.8f);

                    // 32B (Z28): Teleport to real zoneRUINS PuzzleSlot, fill it via model + NotifyParticipants, broadcast!
                    tp.TeleportTo(slotPos + Vector3.up * 2f + Vector3.back * 2f, RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return new WaitForSeconds(0.6f);
                    PuzzleSlotModel slModel = scene.GameModel.AllSlots()[targetSlotId];
                    GameObject slObj = slObjF.GetValue(slModel) as GameObject;
                    PuzzleSlot slComp = slObj == null ? null : slObj.GetComponent<PuzzleSlot>();
                    VerifyR32(slComp != null, "host live PuzzleSlot active in zoneRUINS");
                    Debug.Log("[RUINS32] HOST 32B BEFORE id=" + targetSlotId + " filled=" + slModel.filled + " active=" + slObj.activeInHierarchy + " catchId=" + slComp.catchId);
                    slModel.filled = true;
                    slModel.NotifyParticipants();
                    yield return new WaitForSeconds(0.15f);
                    FieldInfo slModelF = AccessTools.Field(typeof(PuzzleSlot), "model");
                    PuzzleSlotModel liveSlModel = slModelF == null ? null : slModelF.GetValue(slComp) as PuzzleSlotModel;
                    Debug.Log("[RUINS32] HOST 32B AFTER id=" + targetSlotId + " filled=" + slModel.filled + " liveModelFilled=" + (liveSlModel != null && liveSlModel.filled));
                    VerifyR32(slModel.filled && liveSlModel != null && liveSlModel.filled, "host 32B PuzzleSlot filled");
                    test.worldSync.SendChanged(scene, test.transport, test.session, false);
                    R32SendPhase(send, "CHECK_32B");
                    yield return new WaitForSeconds(1.0f);
                    send(new byte[] { R32Done });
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
                            if (pkt != null && pkt.Length == 1 && pkt[0] == R32HostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS32] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { R32GuestReady });

                    // 32A check
                    string curPhase = null;
                    dl = Time.realtimeSinceStartup + 30f;
                    while (curPhase != "CHECK_32A" && !doneFlag)
                    {
                        R32Drain(socket, false, test, scene, ref swRx, ref slotRx, phases, ref doneFlag);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS32] guest wait CHECK_32A timeout");
                        yield return null;
                    }
                    yield return new WaitForSeconds(0.25f);
                    R32Drain(socket, false, test, scene, ref swRx, ref slotRx, phases, ref doneFlag);
                    test.worldSync.FlushPending(scene);
                    MasterSwitchModel gSwModel = scene.GameModel.AllSwitches()[targetSwitchId];
                    GameObject gSwObj = swObjF.GetValue(gSwModel) as GameObject;
                    WorldStateMasterSwitch gSwComp = gSwObj == null ? null : gSwObj.GetComponent<WorldStateMasterSwitch>();
                    FieldInfo hField = AccessTools.Field(typeof(WorldStateMasterSwitch), "switchHandler");
                    SwitchHandler gSh = (gSwComp == null || hField == null) ? null : hField.GetValue(gSwComp) as SwitchHandler;
                    FieldInfo gShStateF = AccessTools.Field(typeof(SwitchHandler), "currState");
                    object gShState = (gSh == null || gShStateF == null) ? null : gShStateF.GetValue(gSh);
                    Debug.Log("[RUINS32] GUEST 32A id=" + targetSwitchId + " swRx=" + swRx + " model=" + gSwModel.state +
                        " handler=" + (gShState == null ? "null" : gShState.ToString()) + " active=" + (gSwObj != null && gSwObj.activeInHierarchy));
                    VerifyR32(swRx >= 1 && gSwModel.state == SwitchHandler.State.DOWN && (gShState == null || (SwitchHandler.State)gShState == SwitchHandler.State.DOWN),
                        "guest 32A switch model & live SwitchHandler synced to DOWN");

                    // 32B check: teleport to slot, verify guest trigger blocked, verify host sync fills slot!
                    tp.TeleportTo(slotPos + Vector3.up * 2f + Vector3.back * 2f, RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return new WaitForSeconds(0.5f);
                    VerifyR32(!GuardGuestPuzzleSlotTrigger(), "guest 32B GuardGuestPuzzleSlotTrigger blocks local trigger");
                    dl = Time.realtimeSinceStartup + 30f;
                    while (curPhase != "CHECK_32B" && !doneFlag)
                    {
                        R32Drain(socket, false, test, scene, ref swRx, ref slotRx, phases, ref doneFlag);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS32] guest wait CHECK_32B timeout");
                        yield return null;
                    }
                    yield return new WaitForSeconds(0.25f);
                    R32Drain(socket, false, test, scene, ref swRx, ref slotRx, phases, ref doneFlag);
                    test.worldSync.FlushPending(scene);
                    PuzzleSlotModel gSlModel = scene.GameModel.AllSlots()[targetSlotId];
                    GameObject gSlObj = slObjF.GetValue(gSlModel) as GameObject;
                    PuzzleSlot gSlComp = gSlObj == null ? null : gSlObj.GetComponent<PuzzleSlot>();
                    FieldInfo gSlModelF = AccessTools.Field(typeof(PuzzleSlot), "model");
                    PuzzleSlotModel gLiveSlModel = (gSlComp == null || gSlModelF == null) ? null : gSlModelF.GetValue(gSlComp) as PuzzleSlotModel;
                    Debug.Log("[RUINS32] GUEST 32B id=" + targetSlotId + " slotRx=" + slotRx + " modelFilled=" + gSlModel.filled +
                        " liveModelFilled=" + (gLiveSlModel != null && gLiveSlModel.filled) + " active=" + (gSlObj != null && gSlObj.activeInHierarchy));
                    VerifyR32(slotRx >= 1 && gSlModel.filled && gLiveSlModel != null && gLiveSlModel.filled,
                        "guest 32B PuzzleSlot model & live component synced to filled=True");

                    dl = Time.realtimeSinceStartup + 15f;
                    while (!doneFlag)
                    {
                        R32Drain(socket, false, test, scene, ref swRx, ref slotRx, phases, ref doneFlag);
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS32] guest wait done timeout");
                        yield return null;
                    }
                }
            }
            finally
            {
                if (isHost) send(new byte[] { R32Done });
                if (guestAv != null) guestAv.Remove();
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }
    }
}
