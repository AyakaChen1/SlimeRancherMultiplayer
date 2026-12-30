// Batch 54d (V26) root-cause trace comparing 54b good stance (47/48) vs 54c T0 stance (21/32).
// Compares both stances side-by-side in the same host+guest pair, plus a vanilla check on the
// 54c stance. For every plort that receives PullRx > 0 yet stays alive, prints layered exact
// diagnostics: PullWindow accepts/rejects, EntityMirrors.Pull return value, exact occluding
// collider/layer/distance under mask -536887557, min distance to host nozzle, start->end pos,
// and whether vacuumPulls cleared after trigger release (NOT inferred from dr==ob!).
// Compiled only with -PairTest. Zero production changes.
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
        private IEnumerator ProbeVacuum54dTrace(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[V54D] missing -srmp-pair host|guest <port>");
                yield break;
            }
            if (args[ix + 1] == "vanilla")
            {
                IEnumerator v = RanchSession.TestVacuum54eVanilla(scene);
                while (true)
                {
                    try { if (!v.MoveNext()) break; }
                    catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                    yield return v.Current;
                }
                EndSmoke(true, "[V54E] vanilla");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestVacuum54dTrace(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[V54D] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private sealed class V54dStat
        {
            internal long Id;
            internal GameObject Obj;
            internal Vector3 StartPos;
            internal int PullRx, Occluded, OutOfRange;
            internal string FirstBlocker = "none";
            internal float MinDist = 999f;
            internal int InVacPullFrames;
            internal bool LeftInVacPullAfterRelease;
        }

        private static readonly FieldInfo V54dVacPullsField = AccessTools.Field(typeof(EntityMirrors), "vacuumPulls");

        private static void V54dInspectPull(SceneContext scene, RanchSession test, V54dStat st, out bool inVacPull)
        {
            inVacPull = false;
            if (st.Obj == null) return;
            RemoteAvatar req;
            if (!test.avatars.TryGetValue(2UL, out req) || !req.Here) return;
            Vector3 from = req.Position + Vector3.up * 1.55f;
            var col = st.Obj.GetComponent<Collider>();
            Vector3 pt = (col != null && col.enabled) ? col.bounds.center : st.Obj.transform.position;
            Vector3 mov = from - pt;
            float d = mov.magnitude;
            if (d < st.MinDist) st.MinDist = d;
            if (mov.sqrMagnitude > 110f) { st.OutOfRange++; return; }

            foreach (var hit in Physics.RaycastAll(from, -mov.normalized, d, -536887557, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.IsChildOf(st.Obj.transform) || hit.transform.GetComponent<RemoteBody>() != null ||
                    hit.transform.GetComponent<ReplicaResources>() != null ||
                    hit.transform.GetComponentInParent<SiloCatcher>() != null ||
                    (scene.Player != null && hit.transform.IsChildOf(scene.Player.transform))) continue;
                var other = hit.transform.GetComponentInParent<Identifiable>();
                if (other != null && EntityMirrors.Supports(other.id)) continue;
                st.Occluded++;
                if (st.FirstBlocker == "none")
                    st.FirstBlocker = hit.collider.name + "(L" + hit.collider.gameObject.layer + ",d=" + hit.distance.ToString("F2") + ")";
                break;
            }
            var dict = V54dVacPullsField.GetValue(test.entities) as IDictionary;
            var rb = st.Obj.GetComponent<Rigidbody>();
            if (dict != null && rb != null && dict.Contains(rb))
            {
                inVacPull = true;
                st.InVacPullFrames++;
            }
        }

        internal static IEnumerator TestVacuum54eVanilla(SceneContext scene)
        {
            EnsureV54Hooks();
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            GuestVacuumActive = false; guestSession = null; active = null;
            v54ActiveVac = scene.Player.GetComponentInChildren<WeaponVacuum>();
            Ammo ammo = scene.PlayerState.Ammo;

            string[] names = { "54B_STANCE_YAW30", "54C_STANCE_YAW90" };
            Vector3[] stances = { new Vector3(102.39f, 14.30f, -145.26f), new Vector3(99.26f, 14.83f, -145.29f) };
            float[] yaws = { 30.0f, 90.0f };
            const float settlePre = 0.6f, sweepDur = 2.5f, obsDur = 0.8f, drainDur = 0.6f;

            for (int si = 0; si < 2; si++)
            {
                ammo.Clear();
                ammo.SetAmmoSlot(0);
                float y0 = yaws[si] - 38f, y1 = yaws[si] + 38f;
                scene.Player.transform.position = stances[si];
                V54SetAim(scene.Player, y0, 18f);
                Physics.SyncTransforms();
                var row = V54SpawnRow(scene, stances[si], yaws[si], 3.5f, 8, 0.6f);
                yield return new WaitForSeconds(settlePre);

                float t0 = Time.realtimeSinceStartup;
                int sw = -1;
                v54HoldVanillaVac = true;
                while (Time.realtimeSinceStartup - t0 < sweepDur + obsDur)
                {
                    float el = Time.realtimeSinceStartup - t0;
                    V54SetAim(scene.Player, Mathf.Lerp(y0, y1, Mathf.Clamp01(el / sweepDur)), 18f);
                    if (sw < 0 && el >= sweepDur) sw = ammo.GetCount(Identifiable.Id.PINK_PLORT);
                    yield return null;
                }
                int ob = ammo.GetCount(Identifiable.Id.PINK_PLORT);
                v54HoldVanillaVac = false;
                yield return new WaitForSeconds(drainDur);
                int dr = ammo.GetCount(Identifiable.Id.PINK_PLORT);
                int alive = V54CountAlive(row);
                var missed = new List<string>();
                for (int i = 0; i < row.Count; i++)
                    if (row[i] != null) missed.Add(Identifiable.GetActorId(row[i]) + "@" + row[i].transform.position.ToString("F2"));
                Debug.Log(string.Format("[V54E] VANILLA {0} sw={1} ob={2} dr={3} alive={4} total={5} missed=[{6}]",
                    names[si], sw, ob, dr, alive, dr + alive, string.Join(";", missed.ToArray())));
                V54ClearActors(row);
                yield return new WaitForSeconds(0.2f);
            }
            v54ActiveVac = null;
        }

        internal static IEnumerator TestVacuum54dTrace(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;

            bool peerHello = false, peerAck = false, peerDone = false;
            var phases = new Queue<string>();
            var stats = new Dictionary<long, V54dStat>();

            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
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
            test.session = 5404u;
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
                            if (isHost && wf.Kind == WorldMessage.Pull)
                            {
                                V54dStat st;
                                if (stats.TryGetValue(wf.Actor, out st))
                                {
                                    st.PullRx++;
                                    bool ivp;
                                    V54dInspectPull(scene, test, st, out ivp);
                                }
                            }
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

            float nextPing = 0f, hsDl = Time.realtimeSinceStartup + 30f;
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
            for (int i = 0; i < 4; i++) { send(new[] { V54Hello }); send(new[] { V54Ack }); }
            float p0 = Time.realtimeSinceStartup + 2.0f;
            while (Time.realtimeSinceStartup < p0) { drainTick(); yield return null; }

            // Compare exact 54b good stance vs exact 54c bad stance
            string[] names = { "54B_STANCE_YAW30", "54C_STANCE_YAW90" };
            Vector3[] stances = { new Vector3(102.39f, 14.30f, -145.26f), new Vector3(99.26f, 14.83f, -145.29f) };
            float[] yaws = { 30.0f, 90.0f };
            const float settlePre = 0.6f, sweepDur = 2.5f, obsDur = 0.8f, drainDur = 0.6f;

            if (isHost)
            {
                GuestBag bag = test.bags.ContainsKey(2UL) ? test.bags[2UL] : (test.bags[2UL] = new GuestBag());
                for (int si = 0; si < 2; si++)
                {
                    bag.ClearForDeath();
                    test.SendInventory(2UL);
                    var row = V54SpawnRow(scene, stances[si], yaws[si], 3.5f, 8, 0.6f);
                    float sp = Time.realtimeSinceStartup + settlePre;
                    while (Time.realtimeSinceStartup < sp) { test.nextEntities = 0f; drainTick(); yield return null; }

                    stats.Clear();
                    var list = new List<V54dStat>();
                    for (int i = 0; i < row.Count; i++)
                    {
                        var st = new V54dStat
                        {
                            Id = Identifiable.GetActorId(row[i]),
                            Obj = row[i],
                            StartPos = row[i].transform.position
                        };
                        stats[st.Id] = st; list.Add(st);
                    }
                    V54SendPhase(send, string.Format("GO|{0}|{1:F2}|{2:F2}|{3:F2}|{4:F1}",
                        si, stances[si].x, stances[si].y, stances[si].z, yaws[si]));

                    bool done = false;
                    float w = Time.realtimeSinceStartup + 12f;
                    while (!done && Time.realtimeSinceStartup < w)
                    {
                        test.nextEntities = 0f; drainTick();
                        while (phases.Count > 0) if (phases.Dequeue() == "DONE|" + si) done = true;
                        yield return null;
                    }
                    var dict = V54dVacPullsField.GetValue(test.entities) as IDictionary;
                    int got = bag.GetCountForSync(Identifiable.Id.PINK_PLORT);
                    int alive = V54CountAlive(row);
                    Debug.Log(string.Format("[V54D] HOST {0} got={1} alive={2} total={3} vacPullsLeft={4}",
                        names[si], got, alive, got + alive, dict != null ? dict.Count : -1));
                    for (int i = 0; i < list.Count; i++)
                    {
                        var st = list[i];
                        if (st.Obj != null)
                        {
                            var rb = st.Obj.GetComponent<Rigidbody>();
                            st.LeftInVacPullAfterRelease = dict != null && rb != null && dict.Contains(rb);
                            Debug.Log(string.Format("[V54D]   MISSED id={0} rx={1} occ={2} blocker={3} oor={4} inPullF={5} minD={6:F2} leftInPull={7} s={8} e={9}",
                                st.Id, st.PullRx, st.Occluded, st.FirstBlocker, st.OutOfRange, st.InVacPullFrames, st.MinDist,
                                st.LeftInVacPullAfterRelease, st.StartPos.ToString("F2"), st.Obj.transform.position.ToString("F2")));
                        }
                    }
                    V54ClearActors(row);
                    float gap = Time.realtimeSinceStartup + 0.3f;
                    while (Time.realtimeSinceStartup < gap) { test.nextEntities = 0f; drainTick(); yield return null; }
                }
                float hEnd = Time.realtimeSinceStartup + 8f;
                while (!peerDone && Time.realtimeSinceStartup < hEnd) { drainTick(); yield return null; }
                send(new[] { V54Done });
            }
            else
            {
                Ammo ammo = scene.PlayerState.Ammo;
                for (int si = 0; si < 2; si++)
                {
                    string go = null;
                    float w = Time.realtimeSinceStartup + 15f;
                    while (go == null && Time.realtimeSinceStartup < w)
                    {
                        drainTick();
                        while (phases.Count > 0) { var ph = phases.Dequeue(); if (ph.StartsWith("GO|" + si + "|")) go = ph; }
                        yield return null;
                    }
                    var pp = go.Split('|');
                    Vector3 stPos = new Vector3(float.Parse(pp[2]), float.Parse(pp[3]), float.Parse(pp[4]));
                    float baseYaw = float.Parse(pp[5]);
                    float y0 = baseYaw - 38f, y1 = baseYaw + 38f;
                    scene.Player.transform.position = stPos;
                    V54SetAim(scene.Player, y0, 18f);
                    Physics.SyncTransforms();
                    float mw = Time.realtimeSinceStartup + 0.6f;
                    while (Time.realtimeSinceStartup < mw) { drainTick(); yield return null; }

                    float t0 = Time.realtimeSinceStartup;
                    int sw = -1;
                    MultiplayerProfile.SmokeInput = true;
                    while (Time.realtimeSinceStartup - t0 < sweepDur + obsDur)
                    {
                        float el = Time.realtimeSinceStartup - t0;
                        V54SetAim(scene.Player, Mathf.Lerp(y0, y1, Mathf.Clamp01(el / sweepDur)), 18f);
                        drainTick();
                        if (sw < 0 && el >= sweepDur) sw = ammo.GetCount(Identifiable.Id.PINK_PLORT);
                        yield return null;
                    }
                    int ob = ammo.GetCount(Identifiable.Id.PINK_PLORT);
                    MultiplayerProfile.SmokeInput = false;
                    float dr = Time.realtimeSinceStartup + drainDur;
                    while (Time.realtimeSinceStartup < dr) { drainTick(); yield return null; }
                    Debug.Log(string.Format("[V54D] GUEST {0} sw={1} ob={2} dr={3}", names[si], sw, ob, ammo.GetCount(Identifiable.Id.PINK_PLORT)));
                    V54SendPhase(send, "DONE|" + si);
                }
                send(new[] { V54Done });
            }

            MultiplayerProfile.SmokeInput = null;
            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
