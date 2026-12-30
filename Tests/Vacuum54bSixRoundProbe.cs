// Batch 54b (V26) 6-round vacuum-sweep diagnostic probe (reuses Vacuum54SweepPairProbe helpers).
// Vanilla & dual-process guest each run 6 identical rounds (3 L->R, 3 R->L) at a fixed clear
// stance: spawn 8 real PINK_PLORT -> wait 0.6s to settle on ground -> smooth 2.5s yaw sweep
// -> 0.8s hold-vac observation window. Records low-overhead in-memory per-ID telemetry:
// start pos/vel, mirror seen, Pull sent/rx, capture time (sweep vs obs vs missed), final pos.
// Compiled only with -PairTest. Preserves all prior probes untouched.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeVacuum54bSweep(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 1 >= args.Length)
            {
                EndSmoke(false, "[V54B] missing -srmp-pair vanilla|host|guest [port]");
                yield break;
            }
            string role = args[ix + 1];
            if (role == "vanilla")
            {
                IEnumerator v = RanchSession.TestVacuum54bVanilla(scene);
                while (true)
                {
                    try { if (!v.MoveNext()) break; }
                    catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                    yield return v.Current;
                }
                EndSmoke(true, "[V54B] vanilla");
                yield break;
            }
            source = role == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestVacuum54bPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[V54B] " + role);
        }
    }

    internal sealed partial class RanchSession
    {
        private sealed class V54bItemStat
        {
            internal long Id;
            internal Vector3 StartPos, StartVel;
            internal bool MirrorSeen;
            internal int PullSent, PullRx;
            internal float CapAt = -1f; // relative to sweep start; >2.5 => obs window
        }

        internal static IEnumerator TestVacuum54bVanilla(SceneContext scene)
        {
            EnsureV54Hooks();
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            GuestVacuumActive = false; guestSession = null; active = null;
            v54ActiveVac = scene.Player.GetComponentInChildren<WeaponVacuum>();
            Vector3 stance; float baseYaw;
            V54FindClearStance(scene.Player, out stance, out baseYaw);
            Debug.Log("[V54B] VANILLA STANCE pos=" + stance.ToString("F2") + " baseYaw=" + baseYaw.ToString("F1"));

            Ammo ammo = scene.PlayerState.Ammo;
            const float settlePre = 0.6f, sweepDur = 2.5f, obsDur = 0.8f;
            int minGot = 99, maxGot = -1;
            int worstRound = -1;
            for (int r = 0; r < 6; r++)
            {
                bool leftToRight = (r % 2 == 0);
                float y0 = leftToRight ? baseYaw - 38f : baseYaw + 38f;
                float y1 = leftToRight ? baseYaw + 38f : baseYaw - 38f;
                scene.Player.transform.position = stance;
                V54SetAim(scene.Player, y0, 18f);
                ammo.Clear();
                ammo.SetAmmoSlot(0);
                var row = V54SpawnRow(scene, stance, baseYaw, 3.5f, 8, 0.6f);
                yield return new WaitForSeconds(settlePre);

                var stats = new V54bItemStat[row.Count];
                for (int i = 0; i < row.Count; i++)
                {
                    var rb = row[i].GetComponent<Rigidbody>();
                    stats[i] = new V54bItemStat
                    {
                        Id = Identifiable.GetActorId(row[i]),
                        StartPos = row[i].transform.position,
                        StartVel = rb != null ? rb.velocity : Vector3.zero
                    };
                }

                float tStart = Time.realtimeSinceStartup, maxDt = 0f, prevT = tStart, maxGap = 0f, lastCap = 0f;
                int inSweep = 0, inObs = 0;
                v54HoldVanillaVac = true;
                while (Time.realtimeSinceStartup - tStart < sweepDur + obsDur)
                {
                    float now = Time.realtimeSinceStartup;
                    float el = now - tStart;
                    float dt = now - prevT; prevT = now;
                    if (dt > maxDt) maxDt = dt;
                    float frac = Mathf.Clamp01(el / sweepDur);
                    V54SetAim(scene.Player, Mathf.Lerp(y0, y1, frac), 18f);
                    for (int i = 0; i < row.Count; i++)
                    {
                        if (row[i] == null && stats[i].CapAt < 0f)
                        {
                            stats[i].CapAt = el;
                            if (el <= sweepDur) inSweep++; else inObs++;
                            if (el - lastCap > maxGap) maxGap = el - lastCap;
                            lastCap = el;
                        }
                    }
                    yield return null;
                }
                v54HoldVanillaVac = false;
                int got = ammo.GetCount(Identifiable.Id.PINK_PLORT);
                int alive = V54CountAlive(row);
                if (got < minGot) { minGot = got; worstRound = r; }
                if (got > maxGot) maxGot = got;
                var missed = new List<string>();
                for (int i = 0; i < row.Count; i++)
                {
                    if (row[i] != null)
                        missed.Add("id=" + stats[i].Id + "@s" + stats[i].StartPos.ToString("F1") + "->e" + row[i].transform.position.ToString("F1"));
                }
                Debug.Log(string.Format("[V54B] VANILLA R{0} dir={1} got={2}(sw={3},ob={4}) alive={5} maxDt={6:F3} maxGap={7:F2} missed=[{8}]",
                    r, leftToRight ? "L>R" : "R>L", got, inSweep, inObs, alive, maxDt, maxGap, string.Join(";", missed.ToArray())));
                V54ClearActors(row);
                yield return new WaitForSeconds(0.15f);
            }
            Debug.Log("[V54B] VANILLA SUMMARY min=" + minGot + " max=" + maxGot + " worst=R" + worstRound);
        }

        internal static IEnumerator TestVacuum54bPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;

            bool peerHello = false, peerAck = false, peerDone = false;
            var phases = new Queue<string>();
            var activeStats = new Dictionary<long, V54bItemStat>();

            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    if (!isHost && wf.Kind == WorldMessage.Pull)
                    {
                        V54bItemStat st;
                        if (activeStats.TryGetValue(wf.Actor, out st)) st.PullSent++;
                    }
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
            test.session = 5402u;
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
                                V54bItemStat st;
                                if (activeStats.TryGetValue(wf.Actor, out st)) st.PullRx++;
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
            VerifyV54(peerHello && peerAck, (isHost ? "host" : "guest") + " handshake");
            for (int i = 0; i < 4; i++) { send(new[] { V54Hello }); send(new[] { V54Ack }); }
            float p0 = Time.realtimeSinceStartup + 2.5f;
            while (Time.realtimeSinceStartup < p0) { drainTick(); yield return null; }

            const float settlePre = 0.6f, sweepDur = 2.5f, obsDur = 0.8f;

            if (isHost)
            {
                Vector3 stance; float baseYaw;
                V54FindClearStance(scene.Player, out stance, out baseYaw);
                Debug.Log("[V54B] HOST STANCE pos=" + stance.ToString("F2") + " baseYaw=" + baseYaw.ToString("F1"));
                GuestBag bag = test.bags.ContainsKey(2UL) ? test.bags[2UL] : (test.bags[2UL] = new GuestBag());
                int minGot = 99, maxGot = -1, worstRound = -1;

                for (int r = 0; r < 6; r++)
                {
                    bool leftToRight = (r % 2 == 0);
                    bag.ClearForDeath();
                    test.SendInventory(2UL);
                    var row = V54SpawnRow(scene, stance, baseYaw, 3.5f, 8, 0.6f);
                    float spEnd = Time.realtimeSinceStartup + settlePre;
                    while (Time.realtimeSinceStartup < spEnd) { test.nextEntities = 0f; drainTick(); yield return null; }

                    activeStats.Clear();
                    var idList = new List<string>(row.Count);
                    var statsArr = new V54bItemStat[row.Count];
                    for (int i = 0; i < row.Count; i++)
                    {
                        var rb = row[i].GetComponent<Rigidbody>();
                        var st = new V54bItemStat
                        {
                            Id = Identifiable.GetActorId(row[i]),
                            StartPos = row[i].transform.position,
                            StartVel = rb != null ? rb.velocity : Vector3.zero
                        };
                        statsArr[i] = st;
                        activeStats[st.Id] = st;
                        idList.Add(st.Id.ToString());
                    }

                    V54SendPhase(send, string.Format("GO|{0}|{1}|{2:F2}|{3:F2}|{4:F2}|{5:F1}|{6}",
                        r, leftToRight ? 1 : 0, stance.x, stance.y, stance.z, baseYaw, string.Join(",", idList.ToArray())));

                    bool doneR = false;
                    float wR = Time.realtimeSinceStartup + 10f;
                    float tStart = Time.realtimeSinceStartup;
                    while (!doneR && Time.realtimeSinceStartup < wR)
                    {
                        test.nextEntities = 0f;
                        drainTick();
                        float el = Time.realtimeSinceStartup - tStart;
                        for (int i = 0; i < row.Count; i++)
                            if (row[i] == null && statsArr[i].CapAt < 0f) statsArr[i].CapAt = el;
                        while (phases.Count > 0)
                            if (phases.Dequeue() == "DONE|" + r) doneR = true;
                        yield return null;
                    }
                    int got = bag.GetCountForSync(Identifiable.Id.PINK_PLORT);
                    int alive = V54CountAlive(row);
                    if (got < minGot) { minGot = got; worstRound = r; }
                    if (got > maxGot) maxGot = got;
                    var details = new List<string>();
                    for (int i = 0; i < row.Count; i++)
                    {
                        var st = statsArr[i];
                        if (row[i] != null)
                            details.Add(st.Id + "(rx=" + st.PullRx + ",s=" + st.StartPos.ToString("F1") + ",e=" + row[i].transform.position.ToString("F1") + ")");
                    }
                    Debug.Log(string.Format("[V54B] HOST R{0} dir={1} got={2} alive={3} total={4} missed=[{5}]",
                        r, leftToRight ? "L>R" : "R>L", got, alive, got + alive, string.Join(";", details.ToArray())));
                    V54ClearActors(row);
                    float gap = Time.realtimeSinceStartup + 0.3f;
                    while (Time.realtimeSinceStartup < gap) { test.nextEntities = 0f; drainTick(); yield return null; }
                }
                Debug.Log("[V54B] HOST SUMMARY min=" + minGot + " max=" + maxGot + " worst=R" + worstRound);
                float hEnd = Time.realtimeSinceStartup + 8f;
                while (!peerDone && Time.realtimeSinceStartup < hEnd) { drainTick(); yield return null; }
                send(new[] { V54Done });
            }
            else
            {
                Ammo ammo = scene.PlayerState.Ammo;
                int minGot = 99, maxGot = -1, worstRound = -1;
                for (int r = 0; r < 6; r++)
                {
                    string goMsg = null;
                    float wGo = Time.realtimeSinceStartup + 15f;
                    while (goMsg == null && Time.realtimeSinceStartup < wGo)
                    {
                        drainTick();
                        while (phases.Count > 0) { var ph = phases.Dequeue(); if (ph.StartsWith("GO|" + r + "|")) goMsg = ph; }
                        yield return null;
                    }
                    VerifyV54(goMsg != null, "guest got GO|" + r);
                    var pp = goMsg.Split('|');
                    bool leftToRight = pp[2] == "1";
                    Vector3 stance = new Vector3(float.Parse(pp[3]), float.Parse(pp[4]), float.Parse(pp[5]));
                    float baseYaw = float.Parse(pp[6]);
                    var ids = pp[7].Split(',');
                    activeStats.Clear();
                    var statsArr = new V54bItemStat[ids.Length];
                    for (int i = 0; i < ids.Length; i++)
                    {
                        long id = long.Parse(ids[i]);
                        var st = new V54bItemStat { Id = id };
                        statsArr[i] = st;
                        activeStats[id] = st;
                    }
                    float y0 = leftToRight ? baseYaw - 38f : baseYaw + 38f;
                    float y1 = leftToRight ? baseYaw + 38f : baseYaw - 38f;
                    scene.Player.transform.position = stance;
                    V54SetAim(scene.Player, y0, 18f);
                    Physics.SyncTransforms();

                    // Wait briefly for all mirrors to appear before starting sweep
                    float mw = Time.realtimeSinceStartup + 0.5f;
                    while (Time.realtimeSinceStartup < mw)
                    {
                        drainTick();
                        for (int i = 0; i < statsArr.Length; i++)
                        {
                            bool blk; Vector3 mp;
                            if (Z51TryGetMirrorPullBlocked(test.entities, statsArr[i].Id, out blk, out mp))
                                statsArr[i].MirrorSeen = true;
                        }
                        yield return null;
                    }

                    int seenCnt = 0;
                    for (int i = 0; i < statsArr.Length; i++) if (statsArr[i].MirrorSeen) seenCnt++;
                    float tStart = Time.realtimeSinceStartup, prevT = tStart, maxDt = 0f, maxGap = 0f, lastCap = 0f;
                    int prevCnt = 0, inSweep = 0, inObs = 0;
                    MultiplayerProfile.SmokeInput = true;
                    while (Time.realtimeSinceStartup - tStart < sweepDur + obsDur)
                    {
                        float now = Time.realtimeSinceStartup;
                        float el = now - tStart;
                        float dt = now - prevT; prevT = now;
                        if (dt > maxDt) maxDt = dt;
                        float frac = Mathf.Clamp01(el / sweepDur);
                        V54SetAim(scene.Player, Mathf.Lerp(y0, y1, frac), 18f);
                        drainTick();
                        int cur = ammo.GetCount(Identifiable.Id.PINK_PLORT);
                        if (cur > prevCnt)
                        {
                            int delta = cur - prevCnt;
                            if (el <= sweepDur) inSweep += delta; else inObs += delta;
                            if (el - lastCap > maxGap) maxGap = el - lastCap;
                            lastCap = el;
                            prevCnt = cur;
                        }
                        yield return null;
                    }
                    MultiplayerProfile.SmokeInput = false;
                    int got = ammo.GetCount(Identifiable.Id.PINK_PLORT);
                    if (got < minGot) { minGot = got; worstRound = r; }
                    if (got > maxGot) maxGot = got;
                    var sentInfo = new List<string>();
                    for (int i = 0; i < statsArr.Length; i++)
                        sentInfo.Add(statsArr[i].Id + ":m=" + (statsArr[i].MirrorSeen ? 1 : 0) + ",s=" + statsArr[i].PullSent);
                    Debug.Log(string.Format("[V54B] GUEST R{0} dir={1} sync={2} seen={3}/8 got={4}(sw={5},ob={6}) maxDt={7:F3} maxGap={8:F2} [{9}]",
                        r, leftToRight ? "L>R" : "R>L", test.link.IsSynchronized, seenCnt, got, inSweep, inObs, maxDt, maxGap, string.Join(" ", sentInfo.ToArray())));
                    V54SendPhase(send, "DONE|" + r);
                }
                Debug.Log("[V54B] GUEST SUMMARY min=" + minGot + " max=" + maxGot + " worst=R" + worstRound);
                send(new[] { V54Done });
            }

            MultiplayerProfile.SmokeInput = null;
            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
