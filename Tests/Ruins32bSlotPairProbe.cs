// Batch 32B STRICT REAL-EXPEL probe for Z28 (Ancient Ruins PlortSwitch_rad / PuzzleSlot).
// Guest fires REAL AllowLocalExpel(RAD_PLORT) -> UDP WorldMessage.Release -> Host spawns physical RAD_PLORT
// -> Real host PuzzleSlot.OnTriggerEnter consumes it -> Host broadcasts WorldSyncAction.PuzzleSlot
// -> Guest compares model.filled, live active/renderer/glow state, and bag consumption (1->0).
// NO direct model.filled = true or manual OnFilledChanged calls!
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
        private IEnumerator ProbeRuins32bSlotPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[RUINS32B] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestRuins32bSlotPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[RUINS32B] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte R32bHostReady = 191;
        private const byte R32bGuestReady = 192;
        private const byte R32bWorld = 193;
        private const byte R32bWorldSync = 194;
        private const byte R32bPhase = 195;
        private const byte R32bDone = 196;

        private static void VerifyR32b(bool ok, string msg)
        {
            if (!ok) throw new Exception("[RUINS32B] " + msg);
            Debug.Log("[RUINS32B] OK " + msg);
        }

        private static void R32bSendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = R32bPhase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static string R32bSlotVisualState(PuzzleSlot sl, out int activeCount)
        {
            activeCount = 0;
            if (sl == null) return "null";
            StringBuilder sb = new StringBuilder();
            if (sl.activateOnFill != null)
            {
                for (int i = 0; i < sl.activateOnFill.Length; i++)
                {
                    GameObject go = sl.activateOnFill[i];
                    if (go == null) continue;
                    bool act = go.activeSelf;
                    if (act) activeCount++;
                    sb.Append(go.name).Append("=").Append(act ? "1" : "0").Append(",");
                }
            }
            MeshRenderer mr = sl.GetComponentInChildren<MeshRenderer>(true);
            sb.Append("mr=").Append(mr == null ? "null" : (mr.enabled ? "on" : "off"));
            return sb.ToString();
        }

        private static void R32bDrain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            SceneContext scene,
            ref int relRx,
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
                if (tag == R32bDone) { doneFlag = true; continue; }
                if (tag == R32bPhase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                if (tag == R32bWorld && pkt.Length > 1)
                {
                    byte[] raw = new byte[pkt.Length - 1];
                    Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                    WorldFrame wf;
                    if (WorldFrame.TryDecode(raw, out wf))
                    {
                        if (isHost && wf.Kind == WorldMessage.Release) relRx++;
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                    continue;
                }
                if (tag == R32bWorldSync && pkt.Length > 1)
                {
                    byte[] raw = new byte[pkt.Length - 1];
                    Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                    WorldSyncFrame sf;
                    if (WorldSyncFrame.TryDecode(raw, isHost, out sf))
                    {
                        if (!isHost)
                        {
                            if (sf.Action == WorldSyncAction.PuzzleSlot) slotRx++;
                            test.worldSync.ReceiveHostState(scene, sf);
                        }
                        else
                        {
                            test.ReceiveWorldSync(2UL, sf);
                        }
                    }
                }
            }
        }

        internal static IEnumerator TestRuins32bSlotPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyR32b(MultiplayerProfile.Isolated, role + " isolated profile active");
            VerifyR32b(scene != null && scene.Player != null && scene.GameModel != null, role + " scene ready");

            FieldInfo slObjF = AccessTools.Field(typeof(PuzzleSlotModel), "gameObj");
            string slotId = null;
            Vector3 slotPos = Vector3.zero;
            Identifiable.Id reqPlort = Identifiable.Id.RAD_PLORT;
            foreach (var kv in scene.GameModel.AllSlots())
            {
                if (kv.Value == null) continue;
                GameObject go = slObjF == null ? null : slObjF.GetValue(kv.Value) as GameObject;
                if (go == null) continue;
                string path = R32Path(go.transform);
                if (path.IndexOf("PlortSwitch_rad", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    slotId = kv.Key;
                    slotPos = go.transform.position;
                    PuzzleSlot ps = go.GetComponent<PuzzleSlot>();
                    if (ps != null) reqPlort = ps.catchId;
                    Debug.Log("[RUINS32B] " + role + " FOUND_SLOT id=" + slotId + " req=" + reqPlort + " path=" + path);
                    break;
                }
            }
            VerifyR32b(!string.IsNullOrEmpty(slotId), role + " found real PlortSwitch_rad");

            Action<byte[]> taggedSend = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wfTmp;
                if (WorldFrame.TryDecode(raw, out wfTmp))
                {
                    byte[] wrap = new byte[raw.Length + 1];
                    wrap[0] = R32bWorld;
                    Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                    send(wrap);
                    return;
                }
                WorldSyncFrame sfTmp;
                if (WorldSyncFrame.TryDecode(raw, !isHost, out sfTmp))
                {
                    byte[] wrap = new byte[raw.Length + 1];
                    wrap[0] = R32bWorldSync;
                    Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                    send(wrap);
                    return;
                }
                send(raw);
            };

            RanchSession test = EcoSession(scene, isHost, taggedSend);
            test.session = 3203u;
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

            int relRx = 0, slotRx = 0;
            Queue<string> phases = new Queue<string>();
            bool doneFlag = false;

            try
            {
                // Stand 2.0m in front of PlortSwitch_rad facing directly into its collider!
                tp.TeleportTo(slotPos + Vector3.up * 0.6f + Vector3.back * 2.0f, RegionRegistry.RegionSetId.HOME, null, false, false);
                yield return new WaitForSeconds(0.7f);

                PuzzleSlotModel slModel = scene.GameModel.AllSlots()[slotId];
                GameObject slObj = slObjF.GetValue(slModel) as GameObject;
                PuzzleSlot slComp = slObj.GetComponent<PuzzleSlot>();
                VerifyR32b(slComp != null && slObj.activeInHierarchy, role + " real PlortSwitch_rad active");
                Vector3 standPos = slotPos + slComp.transform.forward * 2.0f - Vector3.up * 0.5f;
                Vector3 eyePos = standPos + Vector3.up * 1.55f;
                tp.TeleportTo(standPos, RegionRegistry.RegionSetId.HOME, null, false, false);
                yield return new WaitForSeconds(0.3f);

                int actBefore, actAfter;
                string visBefore = R32bSlotVisualState(slComp, out actBefore);
                Debug.Log("[RUINS32B] " + role + " BEFORE filled=" + slModel.filled + " vis=[" + visBefore + "] act=" + actBefore);

                if (isHost)
                {
                    guestAv = new RemoteAvatar("Guest32b");
                    guestAv.SetNearby(true);
                    uint pseq = 1;
                    guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = pseq, Region = 0 }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;

                    GuestBag bag = new GuestBag();
                    bag.Claim(50001, reqPlort);
                    test.bags[2UL] = bag;

                    bool guestReady = false;
                    float nextPing = 0f;
                    float dl = Time.realtimeSinceStartup + 35f;
                    while (!guestReady)
                    {
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { R32bHostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == R32bGuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS32B] host wait guestReady timeout");
                        yield return null;
                    }

                    // Send starting bag (1 RAD_PLORT) to guest.
                    test.transport.SendWorldTo(2UL, bag.State(test.session, reqPlort));
                    R32bSendPhase(send, "FIRE_PLORT");

                    float t0 = Time.realtimeSinceStartup;
                    while (Time.realtimeSinceStartup - t0 < 6f && !slModel.filled)
                    {
                        guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = ++pseq, Region = 0 }, Time.realtimeSinceStartup);
                        R32bDrain(socket, true, test, scene, ref relRx, ref slotRx, phases, ref doneFlag);
                        yield return new WaitForFixedUpdate();
                    }
                    string visAfter = R32bSlotVisualState(slComp, out actAfter);
                    int hostBagLeft = 0;
                    foreach (WorldFrame wf in bag.Snapshot(test.session))
                        if (wf.Kind == WorldMessage.Inventory && (Identifiable.Id)wf.Species == reqPlort) hostBagLeft = wf.Count;
                    Debug.Log("[RUINS32B] host AFTER relRx=" + relRx + " filled=" + slModel.filled + " hostBag=" + hostBagLeft + " vis=[" + visAfter + "] act=" + actBefore + "->" + actAfter);
                    VerifyR32b(relRx >= 1 && slModel.filled && hostBagLeft == 0,
                        "host real PuzzleSlot.OnTriggerEnter consumed guest RAD_PLORT (relRx=" + relRx + ", filled=" + slModel.filled + ", bag=" + hostBagLeft + ")");
                    test.worldSync.SendChanged(scene, test.transport, test.session, false);
                    yield return new WaitForSeconds(0.6f);
                    send(new byte[] { R32bDone });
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
                            if (pkt != null && pkt.Length == 1 && pkt[0] == R32bHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS32B] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { R32bGuestReady });

                    string curPhase = null;
                    dl = Time.realtimeSinceStartup + 25f;
                    while (curPhase != "FIRE_PLORT" && !doneFlag)
                    {
                        R32bDrain(socket, false, test, scene, ref relRx, ref slotRx, phases, ref doneFlag);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS32B] guest wait FIRE_PLORT timeout");
                        yield return null;
                    }
                    dl = Time.realtimeSinceStartup + 4f;
                    while (scene.PlayerState.Ammo.GetCount(reqPlort) < 1 && Time.realtimeSinceStartup < dl)
                    {
                        R32bDrain(socket, false, test, scene, ref relRx, ref slotRx, phases, ref doneFlag);
                        yield return null;
                    }
                    VerifyR32b(scene.PlayerState.Ammo.GetCount(reqPlort) == 1, "guest received 1 " + reqPlort);
                    VerifyR32b(!GuardGuestPuzzleSlotTrigger(), "guest GuardGuestPuzzleSlotTrigger blocks local trigger");

                    // Select slot holding RAD_PLORT, aim at PlortSwitch_rad, fire real AllowLocalExpel!
                    for (int s = 0; s < 4; s++)
                        if (scene.PlayerState.Ammo.GetSlotName(s) == reqPlort) { scene.PlayerState.Ammo.SetAmmoSlot(s); break; }
                    V31AimAt(eyePos, slComp.transform.position);
                    AllowLocalExpel(scene.Player.GetComponentInChildren<WeaponVacuum>(true));

                    dl = Time.realtimeSinceStartup + 15f;
                    while (!doneFlag)
                    {
                        R32bDrain(socket, false, test, scene, ref relRx, ref slotRx, phases, ref doneFlag);
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[RUINS32B] guest wait done timeout");
                        yield return null;
                    }
                    R32bDrain(socket, false, test, scene, ref relRx, ref slotRx, phases, ref doneFlag);
                    test.worldSync.FlushPending(scene);
                    yield return new WaitForSeconds(0.15f);
                    string gVisAfter = R32bSlotVisualState(slComp, out actAfter);
                    int gBagLeft = scene.PlayerState.Ammo.GetCount(reqPlort);
                    Debug.Log("[RUINS32B] guest AFTER slotRx=" + slotRx + " filled=" + slModel.filled + " guestBag=" + gBagLeft + " vis=[" + gVisAfter + "] act=" + actBefore + "->" + actAfter);
                    VerifyR32b(slotRx >= 1 && slModel.filled && gBagLeft == 0,
                        "guest synced PuzzleSlot filled=True & bag 1->0 (slotRx=" + slotRx + ", act=" + actBefore + "->" + actAfter + ")");
                }
            }
            finally
            {
                if (isHost) send(new byte[] { R32bDone });
                if (guestAv != null) guestAv.Remove();
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }
    }
}
