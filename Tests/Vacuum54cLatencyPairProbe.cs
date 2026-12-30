// Batch 54c (V26) bidirectional in-process channel-aware latency/jitter vacuum-sweep probe.
// Matches SteamPeerConnections channel mapping:
//   - Unreliable: WorldMessage.Pose, WorldMessage.Pull, EntityFrame (!NeedsDelivery)
//   - Reliable ordered (FIFO, lossless): Inventory/Baseline/Ready/etc., EntityFrame (NeedsDelivery)
// Tests 3 tiers x 4 rounds each (2 L->R, 2 R->L) in a single host+guest process pair:
//   - T0:   0ms extra one-way (0ms jitter)
//   - T100: ~100ms RTT (50ms +/- 10ms deterministic jitter)
//   - T200: ~200ms RTT (100ms +/- 20ms deterministic jitter)
// Separately records counts at: sweep end (2.5s), obs end (+0.8s), and post-release drain (+0.6s).
// Does NOT modify system networking, real Steam, or pause Tick.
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
        private IEnumerator ProbeVacuum54cLatency(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[V54C] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestVacuum54cLatency(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[V54C] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private sealed class V54cQueuedPkt
        {
            internal byte Tag;
            internal byte[] Payload;
            internal float EnqueuedAt;
            internal float DueAt;
        }

        private sealed class V54cDelayPipe
        {
            private readonly List<V54cQueuedPkt> unreliable = new List<V54cQueuedPkt>();
            private readonly Queue<V54cQueuedPkt> reliable = new Queue<V54cQueuedPkt>();
            private float lastRelDue;
            private uint rng = 0x54C12345u;
            internal float OneWayMs;
            internal float JitterMs;
            internal double SumActualMs;
            internal float MaxActualMs;
            internal int Delivered;

            internal void ResetStats(float oneWayMs, float jitterMs)
            {
                OneWayMs = oneWayMs;
                JitterMs = jitterMs;
                SumActualMs = 0.0;
                MaxActualMs = 0f;
                Delivered = 0;
            }

            private float NextDelaySec()
            {
                if (OneWayMs <= 0f) return 0f;
                rng = rng * 1664525u + 1013904223u;
                float u = ((rng >> 8) & 0xFFFF) / 65535f; // 0..1
                float ms = OneWayMs + (u * 2f - 1f) * JitterMs;
                return Mathf.Max(0f, ms) * 0.001f;
            }

            internal void Enqueue(byte tag, byte[] payload, bool isReliable, float now)
            {
                float d = NextDelaySec();
                float due = now + d;
                var item = new V54cQueuedPkt { Tag = tag, Payload = payload, EnqueuedAt = now, DueAt = due };
                if (isReliable)
                {
                    if (due < lastRelDue) { due = lastRelDue; item.DueAt = due; }
                    lastRelDue = due;
                    reliable.Enqueue(item);
                }
                else
                {
                    unreliable.Add(item);
                }
            }

            internal void DrainDue(float now, Action<byte, byte[]> deliver)
            {
                while (reliable.Count > 0 && reliable.Peek().DueAt <= now)
                {
                    var it = reliable.Dequeue();
                    float act = (now - it.EnqueuedAt) * 1000f;
                    SumActualMs += act;
                    if (act > MaxActualMs) MaxActualMs = act;
                    Delivered++;
                    deliver(it.Tag, it.Payload);
                }
                for (int i = unreliable.Count - 1; i >= 0; i--)
                {
                    if (unreliable[i].DueAt <= now)
                    {
                        var it = unreliable[i];
                        unreliable.RemoveAt(i);
                        float act = (now - it.EnqueuedAt) * 1000f;
                        SumActualMs += act;
                        if (act > MaxActualMs) MaxActualMs = act;
                        Delivered++;
                        deliver(it.Tag, it.Payload);
                    }
                }
            }

            internal string StatsSummary()
            {
                float avg = Delivered > 0 ? (float)(SumActualMs / Delivered) : 0f;
                return string.Format("deliv={0} avg={1:F1}ms max={2:F1}ms", Delivered, avg, MaxActualMs);
            }
        }

        internal static IEnumerator TestVacuum54cLatency(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;

            bool peerHello = false, peerAck = false, peerDone = false;
            var phases = new Queue<string>();
            var activeStats = new Dictionary<long, V54bItemStat>();
            var outPipe = new V54cDelayPipe();
            var inPipe = new V54cDelayPipe();

            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                float now = Time.realtimeSinceStartup;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    if (!isHost && wf.Kind == WorldMessage.Pull)
                    {
                        V54bItemStat st;
                        if (activeStats.TryGetValue(wf.Actor, out st)) st.PullSent++;
                    }
                    bool rel = wf.Kind != WorldMessage.Pose && wf.Kind != WorldMessage.Pull;
                    byte[] copy = new byte[raw.Length]; Buffer.BlockCopy(raw, 0, copy, 0, raw.Length);
                    outPipe.Enqueue(V54World, copy, rel, now);
                    return;
                }
                EntityFrame ef;
                if (EntityFrame.TryDecode(raw, out ef))
                {
                    bool rel = EntityFrame.NeedsDelivery(raw);
                    byte[] copy = new byte[raw.Length]; Buffer.BlockCopy(raw, 0, copy, 0, raw.Length);
                    outPipe.Enqueue(V54Entity, copy, rel, now);
                }
            };

            RanchSession test = new RanchSession(new SteamPeerConnections(isHost, tagged));
            test.session = 5403u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            active = test;
            if (!isHost) { GuestVacuumActive = true; guestSession = test; test.guestProfile = true; }
            else { GuestVacuumActive = false; guestSession = null; }

            Action<byte, byte[]> rawSend = delegate(byte tag, byte[] payload)
            {
                byte[] p = new byte[1 + payload.Length]; p[0] = tag;
                Buffer.BlockCopy(payload, 0, p, 1, payload.Length); send(p);
            };
            Action<byte, byte[]> deliverIn = delegate(byte tag, byte[] payload)
            {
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
            };

            Action drainOnly = delegate()
            {
                float now = Time.realtimeSinceStartup;
                outPipe.DrainDue(now, rawSend);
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
                    bool rel = true;
                    if (tag == V54World)
                    {
                        WorldFrame wf;
                        if (WorldFrame.TryDecode(payload, out wf))
                            rel = wf.Kind != WorldMessage.Pose && wf.Kind != WorldMessage.Pull;
                    }
                    else if (tag == V54Entity)
                    {
                        rel = EntityFrame.NeedsDelivery(payload);
                    }
                    inPipe.Enqueue(tag, payload, rel, now);
                }
                inPipe.DrainDue(now, deliverIn);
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
            float p0 = Time.realtimeSinceStartup + 2.0f;
            while (Time.realtimeSinceStartup < p0) { drainTick(); yield return null; }

            // 3 tiers: 0ms, 100ms RTT (50+/-10ms one-way), 200ms RTT (100+/-20ms one-way)
            // Note: latency is split equally across outPipe (half) and inPipe (half) so total one-way is 0/50/100ms
            // (each peer applies oneWay/2 on send and oneWay/2 on receive => exact 0/50/100ms one-way, 0/100/200ms RTT!).
            string[] tierNames = { "T0_0ms", "T100_100rtt", "T200_200rtt" };
            float[] oneWayHalf = { 0f, 25f, 50f };
            float[] jitterHalf = { 0f, 5f, 10f };
            const float settlePre = 0.6f, sweepDur = 2.5f, obsDur = 0.8f, drainDur = 0.6f;

            if (isHost)
            {
                Vector3 stance; float baseYaw;
                V54FindClearStance(scene.Player, out stance, out baseYaw);
                Debug.Log("[V54C] HOST STANCE pos=" + stance.ToString("F2") + " baseYaw=" + baseYaw.ToString("F1"));
                GuestBag bag = test.bags.ContainsKey(2UL) ? test.bags[2UL] : (test.bags[2UL] = new GuestBag());

                for (int ti = 0; ti < tierNames.Length; ti++)
                {
                    outPipe.ResetStats(oneWayHalf[ti], jitterHalf[ti]);
                    inPipe.ResetStats(oneWayHalf[ti], jitterHalf[ti]);
                    int minGot = 99, maxGot = -1;
                    var perRound = new List<string>();
                    for (int r = 0; r < 4; r++)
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
                            var st = new V54bItemStat { Id = Identifiable.GetActorId(row[i]) };
                            statsArr[i] = st; activeStats[st.Id] = st; idList.Add(st.Id.ToString());
                        }
                        V54SendPhase(send, string.Format("GO|{0}|{1}|{2}|{3:F2}|{4:F2}|{5:F2}|{6:F1}|{7}",
                            ti, r, leftToRight ? 1 : 0, stance.x, stance.y, stance.z, baseYaw, string.Join(",", idList.ToArray())));

                        bool doneR = false;
                        float wR = Time.realtimeSinceStartup + 10f;
                        while (!doneR && Time.realtimeSinceStartup < wR)
                        {
                            test.nextEntities = 0f; drainTick();
                            while (phases.Count > 0) if (phases.Dequeue() == "DONE|" + ti + "|" + r) doneR = true;
                            yield return null;
                        }
                        int got = bag.GetCountForSync(Identifiable.Id.PINK_PLORT);
                        int alive = V54CountAlive(row);
                        VerifyV54(got + alive == 8, tierNames[ti] + " R" + r + " conservation (" + got + "+" + alive + "==8)");
                        if (got < minGot) minGot = got;
                        if (got > maxGot) maxGot = got;
                        var missed = new List<string>();
                        for (int i = 0; i < row.Count; i++)
                            if (row[i] != null) missed.Add(statsArr[i].Id + "(rx=" + statsArr[i].PullRx + ")");
                        perRound.Add("R" + r + ":" + got + (missed.Count > 0 ? "[" + string.Join(",", missed.ToArray()) + "]" : ""));
                        V54ClearActors(row);
                        float gap = Time.realtimeSinceStartup + 0.35f;
                        while (Time.realtimeSinceStartup < gap) { test.nextEntities = 0f; drainTick(); yield return null; }
                    }
                    Debug.Log(string.Format("[V54C] HOST {0} min={1} max={2} rounds=[{3}] out({4}) in({5})",
                        tierNames[ti], minGot, maxGot, string.Join(" ", perRound.ToArray()), outPipe.StatsSummary(), inPipe.StatsSummary()));
                }
                float hEnd = Time.realtimeSinceStartup + 8f;
                while (!peerDone && Time.realtimeSinceStartup < hEnd) { drainTick(); yield return null; }
                send(new[] { V54Done });
            }
            else
            {
                Ammo ammo = scene.PlayerState.Ammo;
                for (int ti = 0; ti < tierNames.Length; ti++)
                {
                    outPipe.ResetStats(oneWayHalf[ti], jitterHalf[ti]);
                    inPipe.ResetStats(oneWayHalf[ti], jitterHalf[ti]);
                    int minGot = 99, maxGot = -1;
                    var perRound = new List<string>();
                    for (int r = 0; r < 4; r++)
                    {
                        string goMsg = null;
                        float wGo = Time.realtimeSinceStartup + 15f;
                        while (goMsg == null && Time.realtimeSinceStartup < wGo)
                        {
                            drainTick();
                            while (phases.Count > 0)
                            {
                                var ph = phases.Dequeue();
                                if (ph.StartsWith("GO|" + ti + "|" + r + "|")) goMsg = ph;
                            }
                            yield return null;
                        }
                        VerifyV54(goMsg != null, "guest got GO|" + ti + "|" + r);
                        var pp = goMsg.Split('|');
                        bool leftToRight = pp[3] == "1";
                        Vector3 stance = new Vector3(float.Parse(pp[4]), float.Parse(pp[5]), float.Parse(pp[6]));
                        float baseYaw = float.Parse(pp[7]);
                        float y0 = leftToRight ? baseYaw - 38f : baseYaw + 38f;
                        float y1 = leftToRight ? baseYaw + 38f : baseYaw - 38f;
                        scene.Player.transform.position = stance;
                        V54SetAim(scene.Player, y0, 18f);
                        Physics.SyncTransforms();

                        float mw = Time.realtimeSinceStartup + 0.7f;
                        while (Time.realtimeSinceStartup < mw) { drainTick(); yield return null; }

                        float tStart = Time.realtimeSinceStartup;
                        int swCnt = -1, obCnt = -1;
                        MultiplayerProfile.SmokeInput = true;
                        while (Time.realtimeSinceStartup - tStart < sweepDur + obsDur)
                        {
                            float el = Time.realtimeSinceStartup - tStart;
                            V54SetAim(scene.Player, Mathf.Lerp(y0, y1, Mathf.Clamp01(el / sweepDur)), 18f);
                            drainTick();
                            if (swCnt < 0 && el >= sweepDur) swCnt = ammo.GetCount(Identifiable.Id.PINK_PLORT);
                            yield return null;
                        }
                        obCnt = ammo.GetCount(Identifiable.Id.PINK_PLORT);
                        MultiplayerProfile.SmokeInput = false;

                        float drEnd = Time.realtimeSinceStartup + drainDur;
                        while (Time.realtimeSinceStartup < drEnd) { drainTick(); yield return null; }
                        int drCnt = ammo.GetCount(Identifiable.Id.PINK_PLORT);
                        if (drCnt < minGot) minGot = drCnt;
                        if (drCnt > maxGot) maxGot = drCnt;
                        perRound.Add(string.Format("R{0}({1}):{2}/{3}/{4}", r, leftToRight ? "L>R" : "R>L", swCnt, obCnt, drCnt));
                        V54SendPhase(send, "DONE|" + ti + "|" + r);
                    }
                    Debug.Log(string.Format("[V54C] GUEST {0} min={1} max={2} rounds(sw/ob/dr)=[{3}] out({4}) in({5})",
                        tierNames[ti], minGot, maxGot, string.Join(" ", perRound.ToArray()), outPipe.StatsSummary(), inPipe.StatsSummary()));
                }
                send(new[] { V54Done });
            }

            MultiplayerProfile.SmokeInput = null;
            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
