// Batch 54 (V26) STRICT vacuum-sweep comparison probe: vanilla single-player vs dual-process guest.
// Same flat HOME ground, same stance, same 8 real PINK_PLORT in a horizontal row, same smooth yaw
// sweep (-38 deg -> +38 deg over 2.5s) while continuously holding vac input (no release mid-sweep).
// Also tests: (2) near-full slot (2 spaces left out of 8 plorts), (3) solid-wall occlusion.
// Never forges Pull requests or bypasses FindPullTargets/EntityMirrors.Pull.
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
        private IEnumerator ProbeVacuum54Sweep(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 1 >= args.Length)
            {
                EndSmoke(false, "[V54] missing -srmp-pair vanilla|host|guest [port]");
                yield break;
            }
            string role = args[ix + 1];
            if (role == "vanilla")
            {
                IEnumerator v = RanchSession.TestVacuum54SweepVanilla(scene);
                while (true)
                {
                    try { if (!v.MoveNext()) break; }
                    catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                    yield return v.Current;
                }
                EndSmoke(true, "[V54] vanilla");
                yield break;
            }
            if (ix + 2 >= args.Length)
            {
                EndSmoke(false, "[V54] missing port for " + role);
                yield break;
            }
            source = role == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestVacuum54SweepPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[V54] " + role);
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V54Hello = 151;
        private const byte V54Ack = 152;
        private const byte V54World = 153;
        private const byte V54Entity = 154;
        private const byte V54Phase = 155;
        private const byte V54Done = 156;

        private static bool v54Hooked;
        private static bool v54HoldVanillaVac;
        private static WeaponVacuum v54ActiveVac;
        private static FieldInfo v54VacModeField = AccessTools.Field(typeof(WeaponVacuum), "vacMode");

        private static void EnsureV54Hooks()
        {
            if (v54Hooked) return;
            v54Hooked = true;
            var h = new Harmony("srmp.test.v54");
            h.Patch(AccessTools.Method(typeof(WeaponVacuum), "UpdateVacModeForInputs"),
                prefix: new HarmonyMethod(typeof(RanchSession), "V54HoldVacPrefix"));
        }

        private static bool V54HoldVacPrefix(WeaponVacuum __instance)
        {
            if (!v54HoldVanillaVac || __instance != v54ActiveVac) return true;
            // VacMode.VAC = 2
            v54VacModeField.SetValue(__instance, Enum.ToObject(v54VacModeField.FieldType, 2));
            return false;
        }

        private static void VerifyV54(bool ok, string msg)
        {
            if (!ok) throw new Exception("[V54] " + msg);
            Debug.Log("[V54] OK " + msg);
        }

        private static void V54SetAim(GameObject player, float yawDeg, float pitchDeg)
        {
            var fpCam = player != null ? player.GetComponentInChildren<vp_FPCamera>() : null;
            if (fpCam != null) { fpCam.Yaw = yawDeg; fpCam.Pitch = pitchDeg; }
            if (player != null) player.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            if (Camera.main != null) Camera.main.transform.rotation = Quaternion.Euler(pitchDeg, yawDeg, 0f);
        }

        private static List<GameObject> V54SpawnRow(SceneContext scene, Vector3 origin, float baseYaw, float dist, int count, float spacing)
        {
            GameObject prefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_PLORT);
            Vector3 fwd = Quaternion.Euler(0f, baseYaw, 0f) * Vector3.forward;
            Vector3 right = Quaternion.Euler(0f, baseYaw, 0f) * Vector3.right;
            var list = new List<GameObject>(count);
            float half = (count - 1) * 0.5f;
            for (int i = 0; i < count; i++)
            {
                Vector3 pos = origin + fwd * dist + right * ((i - half) * spacing) + Vector3.up * 0.35f;
                GameObject obj = SRBehaviour.InstantiateActor(prefab, RegionRegistry.RegionSetId.HOME, pos, Quaternion.identity, false);
                var rb = obj != null ? obj.GetComponent<Rigidbody>() : null;
                if (rb != null) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                if (obj != null) list.Add(obj);
            }
            return list;
        }

        private static void V54ClearActors(List<GameObject> objs)
        {
            for (int i = 0; i < objs.Count; i++)
                if (objs[i] != null) Destroyer.DestroyActor(objs[i], "V54 cleanup");
            objs.Clear();
        }

        private static int V54CountAlive(List<GameObject> objs)
        {
            int n = 0;
            for (int i = 0; i < objs.Count; i++) if (objs[i] != null) n++;
            return n;
        }

        private static void V54FindClearStance(GameObject player, out Vector3 stance, out float baseYaw)
        {
            stance = player.transform.position;
            baseYaw = player.transform.eulerAngles.y;
            Vector3 origin = stance + Vector3.up * 1.1f;
            for (int deg = 0; deg < 360; deg += 30)
            {
                Vector3 fwd = Quaternion.Euler(0f, deg, 0f) * Vector3.forward;
                Vector3 right = Quaternion.Euler(0f, deg, 0f) * Vector3.right;
                bool clear = !Physics.Raycast(origin, fwd, 6.0f, ~0, QueryTriggerInteraction.Ignore);
                if (!clear) continue;
                Vector3 center = stance + fwd * 3.5f;
                RaycastHit hL, hC, hR;
                if (!Physics.Raycast(center + Vector3.up * 3f, Vector3.down, out hC, 8f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (!Physics.Raycast(center - right * 2.1f + Vector3.up * 3f, Vector3.down, out hL, 8f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (!Physics.Raycast(center + right * 2.1f + Vector3.up * 3f, Vector3.down, out hR, 8f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (Mathf.Abs(hL.point.y - hC.point.y) < 0.4f && Mathf.Abs(hR.point.y - hC.point.y) < 0.4f)
                {
                    baseYaw = deg;
                    return;
                }
            }
        }

        internal static IEnumerator TestVacuum54SweepVanilla(SceneContext scene)
        {
            EnsureV54Hooks();
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            VerifyV54(scene.Player != null, "vanilla scene ready");
            GuestVacuumActive = false; guestSession = null; active = null;

            WeaponVacuum vac = scene.Player.GetComponentInChildren<WeaponVacuum>();
            VerifyV54(vac != null, "vanilla WeaponVacuum found");
            v54ActiveVac = vac;

            Vector3 stance; float baseYaw;
            V54FindClearStance(scene.Player, out stance, out baseYaw);
            Debug.Log("[V54] VANILLA STANCE pos=" + stance.ToString("F2") + " baseYaw=" + baseYaw.ToString("F1"));

            // Round 1: Empty slot, 8 PINK_PLORT in a horizontal row, smooth yaw sweep -38..+38 over 2.5s
            Ammo ammo = scene.PlayerState.Ammo;
            ammo.Clear();
            ammo.SetAmmoSlot(0);
            var row1 = V54SpawnRow(scene, stance, baseYaw, 3.5f, 8, 0.6f);
            float tStart = Time.realtimeSinceStartup, firstAt = -1f, lastAt = -1f;
            int prevCnt = 0;
            v54HoldVanillaVac = true;
            float dur = 2.5f;
            while (Time.realtimeSinceStartup - tStart < dur)
            {
                float frac = (Time.realtimeSinceStartup - tStart) / dur;
                float yaw = baseYaw - 38f + 76f * frac;
                V54SetAim(scene.Player, yaw, 18f);
                int cur = ammo.GetCount(Identifiable.Id.PINK_PLORT);
                if (cur > prevCnt)
                {
                    float dt = Time.realtimeSinceStartup - tStart;
                    if (firstAt < 0f) firstAt = dt;
                    lastAt = dt;
                    prevCnt = cur;
                }
                yield return null;
            }
            // Brief settle while staying on last yaw
            yield return new WaitForSeconds(0.6f);
            v54HoldVanillaVac = false;
            int r1Got = ammo.GetCount(Identifiable.Id.PINK_PLORT);
            int r1Alive = V54CountAlive(row1);
            Debug.Log(string.Format("[V54] VANILLA R1_SWEEP got={0} alive={1} total={2} firstAt={3:F3}s lastAt={4:F3}s",
                r1Got, r1Alive, r1Got + r1Alive, firstAt, lastAt));
            V54ClearActors(row1);

            // Round 2: Near-full slot (2 spaces left out of 8 plorts)
            int maxCap = Mathf.Clamp(scene.GameModel.GetPlayerModel().maxAmmo, 20, 100);
            ammo.Clear();
            for (int i = 0; i < maxCap - 2; i++) ammo.MaybeAddToSlot(Identifiable.Id.PINK_PLORT, null);
            int r2Before = ammo.GetCount(Identifiable.Id.PINK_PLORT);
            var row2 = V54SpawnRow(scene, stance, baseYaw, 3.5f, 8, 0.6f);
            tStart = Time.realtimeSinceStartup;
            v54HoldVanillaVac = true;
            while (Time.realtimeSinceStartup - tStart < dur)
            {
                float frac = (Time.realtimeSinceStartup - tStart) / dur;
                V54SetAim(scene.Player, baseYaw - 38f + 76f * frac, 18f);
                yield return null;
            }
            yield return new WaitForSeconds(0.5f);
            v54HoldVanillaVac = false;
            int r2Got = ammo.GetCount(Identifiable.Id.PINK_PLORT) - r2Before;
            int r2Alive = V54CountAlive(row2);
            Debug.Log(string.Format("[V54] VANILLA R2_NEAR_FULL cap={0} before={1} got={2} alive={3} total={4}",
                maxCap, r2Before, r2Got, r2Alive, r2Got + r2Alive));
            V54ClearActors(row2);

            // Round 3: Solid wall occlusion (Default layer box between nozzle and plort)
            ammo.Clear();
            GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Vector3 fwd = Quaternion.Euler(0f, baseYaw, 0f) * Vector3.forward;
            wall.transform.position = stance + fwd * 2.0f + Vector3.up * 1.0f;
            wall.transform.rotation = Quaternion.Euler(0f, baseYaw, 0f);
            wall.transform.localScale = new Vector3(4.0f, 3.0f, 0.4f);
            wall.layer = 0; // Default solid wall
            var row3 = V54SpawnRow(scene, stance, baseYaw, 3.5f, 2, 0.8f);
            Physics.SyncTransforms();
            tStart = Time.realtimeSinceStartup;
            v54HoldVanillaVac = true;
            while (Time.realtimeSinceStartup - tStart < 1.5f)
            {
                V54SetAim(scene.Player, baseYaw, 18f);
                yield return null;
            }
            v54HoldVanillaVac = false;
            int r3Got = ammo.GetCount(Identifiable.Id.PINK_PLORT);
            Debug.Log("[V54] VANILLA R3_WALL got=" + r3Got + " alive=" + V54CountAlive(row3));
            UnityEngine.Object.Destroy(wall);
            V54ClearActors(row3);
            v54ActiveVac = null;
        }

        private static void V54SendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length]; p[0] = V54Phase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length); send(p);
        }

        internal static IEnumerator TestVacuum54SweepPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            VerifyV54(scene.Player != null, (isHost ? "host" : "guest") + " scene ready");

            int poseRx = 0, pullRx = 0, pullSent = 0, invRx = 0, baseRx = 0;
            bool peerHello = false, peerAck = false, peerDone = false;
            var phases = new Queue<string>();

            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    if (!isHost && wf.Kind == WorldMessage.Pull) pullSent++;
                    byte[] p = new byte[1 + raw.Length]; p[0] = V54World;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p); return;
                }
                EntityFrame ef;
                if (EntityFrame.TryDecode(raw, out ef))
                {
                    byte[] p = new byte[1 + raw.Length]; p[0] = V54Entity;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p);
                }
            };

            RanchSession test = new RanchSession(new SteamPeerConnections(isHost, tagged));
            test.session = 5401u;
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
                    if (tag == V54Hello) { peerHello = true; continue; }
                    if (tag == V54Ack) { peerAck = true; continue; }
                    if (tag == V54Done) { peerDone = true; continue; }
                    if (tag == V54Phase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                    byte[] payload = new byte[pkt.Length - 1];
                    Buffer.BlockCopy(pkt, 1, payload, 0, payload.Length);
                    if (tag == V54World)
                    {
                        WorldFrame wf;
                        if (WorldFrame.TryDecode(payload, out wf))
                        {
                            if (wf.Kind == WorldMessage.Pose) poseRx++;
                            if (!isHost && wf.Kind == WorldMessage.Baseline) baseRx++;
                            if (isHost && wf.Kind == WorldMessage.Pull) pullRx++;
                            if (!isHost && wf.Kind == WorldMessage.Inventory) invRx++;
                            test.Receive(isHost ? 2UL : 1UL, wf);
                        }
                    }
                    else if (tag == V54Entity && !isHost)
                    {
                        EntityFrame ef;
                        if (EntityFrame.TryDecode(payload, out ef)) test.ReceiveEntities(ef);
                    }
                }
            };
            Action drainTick = delegate() { test.Tick(true); drainOnly(); };

            float nextPing = 0f;
            float hsDl = Time.realtimeSinceStartup + 30f;
            while ((!peerHello || !peerAck) && Time.realtimeSinceStartup < hsDl)
            {
                if (Time.realtimeSinceStartup >= nextPing)
                {
                    send(new[] { V54Hello });
                    if (peerHello) send(new[] { V54Ack });
                    nextPing = Time.realtimeSinceStartup + 0.2f;
                }
                drainOnly();
                yield return null;
            }
            VerifyV54(peerHello && peerAck, (isHost ? "host" : "guest") + " 2-way handshake");
            for (int i = 0; i < 4; i++) { send(new[] { V54Hello }); send(new[] { V54Ack }); }

            float p0 = Time.realtimeSinceStartup + 3.0f;
            while (Time.realtimeSinceStartup < p0) { drainTick(); yield return null; }

            if (isHost)
            {
                Vector3 stance; float baseYaw;
                V54FindClearStance(scene.Player, out stance, out baseYaw);
                // Move host slightly behind guest stance so host doesn't interfere
                Vector3 fwd = Quaternion.Euler(0f, baseYaw, 0f) * Vector3.forward;
                GuestBag bag = test.bags.ContainsKey(2UL) ? test.bags[2UL] : (test.bags[2UL] = new GuestBag());
                int maxCap = Mathf.Clamp(scene.GameModel.GetPlayerModel().maxAmmo, 20, 100);

                // Round 1: 8 plorts sweep
                var row1 = V54SpawnRow(scene, stance, baseYaw, 3.5f, 8, 0.6f);
                V54SendPhase(send, string.Format("R1|{0:F2}|{1:F2}|{2:F2}|{3:F1}", stance.x, stance.y, stance.z, baseYaw));
                float w1 = Time.realtimeSinceStartup + 12f;
                bool r1Done = false;
                while (!r1Done && Time.realtimeSinceStartup < w1)
                {
                    test.nextEntities = 0f; drainTick();
                    while (phases.Count > 0) if (phases.Dequeue() == "R1_DONE") r1Done = true;
                    yield return null;
                }
                int r1Bag = bag.GetCountForSync(Identifiable.Id.PINK_PLORT);
                int r1Alive = V54CountAlive(row1);
                Debug.Log(string.Format("[V54] HOST R1_SWEEP hostBag={0} alive={1} total={2} pullRx={3}",
                    r1Bag, r1Alive, r1Bag + r1Alive, pullRx));
                for (int i = 0; i < row1.Count; i++)
                    if (row1[i] != null)
                        Debug.Log("[V54] HOST R1_LEFT[" + i + "] id=" + Identifiable.GetActorId(row1[i]) + " pos=" + row1[i].transform.position.ToString("F2"));
                V54ClearActors(row1);

                // Round 2: Near-full slot (2 spaces left)
                bag.ClearForDeath();
                for (int i = 0; i < maxCap - 2; i++) bag.Claim(54100 + i, Identifiable.Id.PINK_PLORT);
                test.SendInventory(2UL);
                int r2Before = bag.GetCountForSync(Identifiable.Id.PINK_PLORT);
                var row2 = V54SpawnRow(scene, stance, baseYaw, 3.5f, 8, 0.6f);
                V54SendPhase(send, "R2|" + r2Before + "|" + maxCap);
                float w2 = Time.realtimeSinceStartup + 12f;
                bool r2Done = false;
                while (!r2Done && Time.realtimeSinceStartup < w2)
                {
                    test.nextEntities = 0f; drainTick();
                    while (phases.Count > 0) if (phases.Dequeue() == "R2_DONE") r2Done = true;
                    yield return null;
                }
                int r2Got = bag.GetCountForSync(Identifiable.Id.PINK_PLORT) - r2Before;
                int r2Alive = V54CountAlive(row2);
                Debug.Log(string.Format("[V54] HOST R2_NEAR_FULL cap={0} before={1} got={2} alive={3} total={4}",
                    maxCap, r2Before, r2Got, r2Alive, r2Got + r2Alive));
                VerifyV54(r2Got <= 2 && r2Got + r2Alive == 8, "R2 near-full conservation & cap");
                V54ClearActors(row2);

                // Round 3: Solid wall occlusion
                bag.ClearForDeath();
                test.SendInventory(2UL);
                GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.transform.position = stance + fwd * 2.0f + Vector3.up * 1.0f;
                wall.transform.rotation = Quaternion.Euler(0f, baseYaw, 0f);
                wall.transform.localScale = new Vector3(4.0f, 3.0f, 0.4f);
                wall.layer = 0;
                var row3 = V54SpawnRow(scene, stance, baseYaw, 3.5f, 2, 0.8f);
                Physics.SyncTransforms();
                V54SendPhase(send, "R3");
                float w3 = Time.realtimeSinceStartup + 8f;
                bool r3Done = false;
                while (!r3Done && Time.realtimeSinceStartup < w3)
                {
                    test.nextEntities = 0f; drainTick();
                    while (phases.Count > 0) if (phases.Dequeue() == "R3_DONE") r3Done = true;
                    yield return null;
                }
                int r3Got = bag.GetCountForSync(Identifiable.Id.PINK_PLORT);
                Debug.Log("[V54] HOST R3_WALL hostBag=" + r3Got + " alive=" + V54CountAlive(row3));
                VerifyV54(r3Got == 0, "R3 solid wall blocked pull");
                UnityEngine.Object.Destroy(wall);
                V54ClearActors(row3);

                float hEnd = Time.realtimeSinceStartup + 8f;
                while (!peerDone && Time.realtimeSinceStartup < hEnd) { drainTick(); yield return null; }
                send(new[] { V54Done });
            }
            else
            {
                Ammo ammo = scene.PlayerState.Ammo;
                ammo.Clear();
                string r1Msg = null;
                float w1 = Time.realtimeSinceStartup + 12f;
                while (r1Msg == null && Time.realtimeSinceStartup < w1)
                {
                    drainTick();
                    while (phases.Count > 0) { var ph = phases.Dequeue(); if (ph.StartsWith("R1|")) r1Msg = ph; }
                    yield return null;
                }
                VerifyV54(r1Msg != null, "guest received R1");
                var p1 = r1Msg.Split('|');
                Vector3 stance = new Vector3(float.Parse(p1[1]), float.Parse(p1[2]), float.Parse(p1[3]));
                float baseYaw = float.Parse(p1[4]);
                scene.Player.transform.position = stance;
                Physics.SyncTransforms();
                // Wait for row mirrors to stream in
                float mr = Time.realtimeSinceStartup + 1.0f;
                while (Time.realtimeSinceStartup < mr) { drainTick(); yield return null; }

                // Round 1 sweep: exact same yaw -38..+38 over 2.5s with continuous SmokeInput=true
                float tStart = Time.realtimeSinceStartup, firstAt = -1f, lastAt = -1f, nextDiag = 0f;
                int prevCnt = 0;
                int pullSentBefore = pullSent;
                var diagTargets = new long[EntityMirrors.PullLimit];
                MultiplayerProfile.SmokeInput = true;
                float dur = 2.5f;
                while (Time.realtimeSinceStartup - tStart < dur)
                {
                    float el = Time.realtimeSinceStartup - tStart;
                    float frac = el / dur;
                    float yaw = baseYaw - 38f + 76f * frac;
                    V54SetAim(scene.Player, yaw, 18f);
                    drainTick();
                    if (el >= nextDiag && Camera.main != null)
                    {
                        var cam = Camera.main.transform;
                        int fc = test.entities.FindPullTargets(ammo, new Ray(cam.position, cam.forward), diagTargets);
                        Debug.Log(string.Format("[V54] G_DIAG t={0:F2} yaw={1:F1} fc={2} got={3} sent={4} camPos={5} camFwd={6}",
                            el, yaw, fc, ammo.GetCount(Identifiable.Id.PINK_PLORT), pullSent - pullSentBefore,
                            cam.position.ToString("F2"), cam.forward.ToString("F2")));
                        nextDiag = el + 0.25f;
                    }
                    int cur = ammo.GetCount(Identifiable.Id.PINK_PLORT);
                    if (cur > prevCnt)
                    {
                        if (firstAt < 0f) firstAt = el;
                        lastAt = el;
                        prevCnt = cur;
                    }
                    yield return null;
                }
                float settle1 = Time.realtimeSinceStartup + 0.6f;
                while (Time.realtimeSinceStartup < settle1) { drainTick(); yield return null; }
                MultiplayerProfile.SmokeInput = false;
                Debug.Log(string.Format("[V54] GUEST R1_SWEEP got={0} pullSent={1} invRx={2} firstAt={3:F3}s lastAt={4:F3}s",
                    ammo.GetCount(Identifiable.Id.PINK_PLORT), pullSent - pullSentBefore, invRx, firstAt, lastAt));
                V54SendPhase(send, "R1_DONE");

                // Round 2 near-full
                string r2Msg = null;
                float w2 = Time.realtimeSinceStartup + 12f;
                while (r2Msg == null && Time.realtimeSinceStartup < w2)
                {
                    drainTick();
                    while (phases.Count > 0) { var ph = phases.Dequeue(); if (ph.StartsWith("R2|")) r2Msg = ph; }
                    yield return null;
                }
                VerifyV54(r2Msg != null, "guest received R2");
                int r2Before = int.Parse(r2Msg.Split('|')[1]);
                float sr2 = Time.realtimeSinceStartup + 1.0f;
                while (Time.realtimeSinceStartup < sr2) { drainTick(); yield return null; }
                tStart = Time.realtimeSinceStartup;
                MultiplayerProfile.SmokeInput = true;
                while (Time.realtimeSinceStartup - tStart < dur)
                {
                    float frac = (Time.realtimeSinceStartup - tStart) / dur;
                    V54SetAim(scene.Player, baseYaw - 38f + 76f * frac, 18f);
                    drainTick();
                    yield return null;
                }
                float settle2 = Time.realtimeSinceStartup + 0.5f;
                while (Time.realtimeSinceStartup < settle2) { drainTick(); yield return null; }
                MultiplayerProfile.SmokeInput = false;
                Debug.Log("[V54] GUEST R2_NEAR_FULL before=" + r2Before + " after=" + ammo.GetCount(Identifiable.Id.PINK_PLORT));
                V54SendPhase(send, "R2_DONE");

                // Round 3 solid wall
                float w3 = Time.realtimeSinceStartup + 12f;
                while (!phases.Contains("R3") && Time.realtimeSinceStartup < w3) { drainTick(); yield return null; }
                float sr3 = Time.realtimeSinceStartup + 1.0f;
                while (Time.realtimeSinceStartup < sr3) { drainTick(); yield return null; }
                tStart = Time.realtimeSinceStartup;
                MultiplayerProfile.SmokeInput = true;
                while (Time.realtimeSinceStartup - tStart < 1.5f)
                {
                    V54SetAim(scene.Player, baseYaw, 18f);
                    drainTick();
                    yield return null;
                }
                MultiplayerProfile.SmokeInput = false;
                Debug.Log("[V54] GUEST R3_WALL got=" + ammo.GetCount(Identifiable.Id.PINK_PLORT));
                V54SendPhase(send, "R3_DONE");
                send(new[] { V54Done });
            }

            MultiplayerProfile.SmokeInput = null;
            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
