// Batch 25b REAL WILDS KOOKADOBA_BALL (mudball) overnight / aux-item spawn & replication probe.
// Compiled only with -PairTest. Preserves 25 probe untouched.
// Inspects zoneWILDS.auxItems / auxItemsFullClear / auxItemSpawners, runs vanilla SleepUntilMorning
// (LockOnDeath.LockUntil -> next dawn past 5:00 AM), verifies if real KOOKADOBA_BALL spawns naturally,
// replicates via formal EntityFrame to guest, and logs exact vanilla calls/values.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeWilds25bPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[WILDS25B] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestWilds25bPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[WILDS25B] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte W25bHostReady = 181;
        private const byte W25bGuestReady = 182;
        private const byte W25bSnap = 183;
        private const byte W25bDone = 184;

        private static readonly FieldInfo ZDAuxSpawnersField =
            AccessTools.Field(typeof(ZoneDirector), "auxItemSpawners");

        private static void VerifyW25b(bool result, string label)
        {
            if (!result) throw new Exception("[WILDS25B] " + label);
            Debug.Log("[WILDS25B] OK " + label);
        }

        private static string DumpZoneAux(ZoneDirector zd)
        {
            if (zd == null) return "null";
            string items = "";
            if (zd.auxItems != null)
            {
                for (int i = 0; i < zd.auxItems.Length; i++)
                {
                    if (zd.auxItems[i] == null) continue;
                    items += (i > 0 ? "," : "") + zd.auxItems[i].item + "(w=" + zd.auxItems[i].weight + ")";
                }
            }
            List<DirectedAuxItemSpawner> sp = ZDAuxSpawnersField == null ? null : ZDAuxSpawnersField.GetValue(zd) as List<DirectedAuxItemSpawner>;
            string regStr = "err";
            try { regStr = zd.regionSetId.ToString(); } catch (Exception ex) { regStr = "EX:" + ex.GetType().Name + ":" + ex.Message; }
            return "zone=" + zd.zone + " reg=" + regStr +
                " active=" + zd.gameObject.activeInHierarchy +
                " min=" + zd.minAuxItems + " max=" + zd.maxAuxItems +
                " fullClear=" + zd.auxItemsFullClear +
                " spawners=" + (sp == null ? -1 : sp.Count) +
                " items=[" + items + "]";
        }

        internal static IEnumerator TestWilds25bPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyW25b(scene != null && scene.Player != null && scene.TimeDirector != null, role + " scene ready");

            // 1. Inspect ALL ZoneDirectors' auxItems across the whole HOME scene (including inactive ones!).
            ZoneDirector wildsZd = null;
            List<ZoneDirector> allZds = new List<ZoneDirector>();
            foreach (ZoneDirector zd in Resources.FindObjectsOfTypeAll<ZoneDirector>())
            {
                if (zd == null || !zd.gameObject.scene.IsValid()) continue;
                allZds.Add(zd);
                if (zd.zone == ZoneDirector.Zone.WILDS) wildsZd = zd;
                if (isHost && (zd.zone == ZoneDirector.Zone.WILDS || (zd.auxItems != null && zd.auxItems.Length > 0)))
                    Debug.Log("[WILDS25B] host ZD: " + DumpZoneAux(zd));
            }
            // Count ALL DirectedAuxItemSpawner in scene (including inactive!).
            int allAuxSp = 0;
            Vector3 firstAuxPos = Vector3.zero;
            foreach (DirectedAuxItemSpawner sp in Resources.FindObjectsOfTypeAll<DirectedAuxItemSpawner>())
            {
                if (sp == null || !sp.gameObject.scene.IsValid()) continue;
                ZoneDirector pzd = sp.GetComponentInParent<ZoneDirector>();
                if (pzd != null && pzd.zone == ZoneDirector.Zone.WILDS)
                {
                    if (allAuxSp == 0) firstAuxPos = sp.transform.position;
                    allAuxSp++;
                }
            }
            Debug.Log("[WILDS25B] " + role + " PRE-SLEEP: wt=" + scene.TimeDirector.WorldTime().ToString("F1") +
                " day=" + scene.TimeDirector.CurrDay() +
                " hour=" + scene.TimeDirector.CurrHour().ToString("F2") +
                " wildsZD=" + (wildsZd != null ? "found" : "null") +
                " wildsAuxSpawnersInScene=" + allAuxSp +
                " liveBalls=" + CountLiveBalls() +
                " liveFruits=" + CountLiveFruits());

            // 2. Teleport into WILDS briefly so DirectedAuxItemSpawner.Start() runs and registers into wildsZD!
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            if (allAuxSp > 0)
            {
                tp.TeleportTo(firstAuxPos + Vector3.up * 2f + Vector3.forward * 2f, RegionRegistry.RegionSetId.HOME, null, false, false);
                yield return new WaitForSeconds(0.8f);
            }
            if (isHost && wildsZd != null)
                Debug.Log("[WILDS25B] host AFTER-VISIT WILDS: " + DumpZoneAux(wildsZd) +
                    " liveBalls=" + CountLiveBalls() + " liveFruits=" + CountLiveFruits());

            // 3. Test REAL vanilla SleepUntilMorning (LockOnDeath.LockUntil(nextDawn, 0f)) past 5:00 AM!
            if (isHost)
            {
                double nextDawn = scene.TimeDirector.GetNextDawn();
                Debug.Log("[WILDS25B] host SLEEPING: wt=" + scene.TimeDirector.WorldTime().ToString("F1") +
                    " hour=" + scene.TimeDirector.CurrHour().ToString("F2") +
                    " -> nextDawn=" + nextDawn.ToString("F1"));
                LockOnDeath.Instance.LockUntil(nextDawn, 0f);
                float sleepWait = Time.realtimeSinceStartup + 25f;
                while (LockOnDeath.Instance.Locked() && Time.realtimeSinceStartup < sleepWait)
                    yield return null;
                yield return new WaitForSeconds(0.8f);
                Debug.Log("[WILDS25B] host POST-SLEEP: wt=" + scene.TimeDirector.WorldTime().ToString("F1") +
                    " day=" + scene.TimeDirector.CurrDay() +
                    " hour=" + scene.TimeDirector.CurrHour().ToString("F2") +
                    " locked=" + LockOnDeath.Instance.Locked() +
                    " liveBalls=" + CountLiveBalls() +
                    " liveFruits=" + CountLiveFruits());
                Debug.Log("[WILDS25B] host POST-SLEEP ZD: " + DumpZoneAux(wildsZd));

                // Check all scene KOOKADOBA_BALL objects (even in unstreamed/inactive regions!).
                int inactiveBalls = 0;
                Vector3 foundBallPos = Vector3.zero;
                long foundBallId = 0;
                foreach (Identifiable id in Resources.FindObjectsOfTypeAll<Identifiable>())
                {
                    if (id == null || !id.gameObject.scene.IsValid() || id.id != Identifiable.Id.KOOKADOBA_BALL) continue;
                    inactiveBalls++;
                    foundBallPos = id.transform.position;
                    foundBallId = id.GetActorId();
                    Debug.Log("[WILDS25B] host FOUND REAL BALL #" + inactiveBalls + " actorId=" + foundBallId +
                        " active=" + id.gameObject.activeInHierarchy + " " + DescribeActorPhysics(id.gameObject));
                }
                Debug.Log("[WILDS25B] host TOTAL REAL KOOKADOBA_BALL IN SCENE=" + inactiveBalls);

                // Handshake with guest and replicate found ball via formal EntityFrame!
                bool guestReady = false;
                float nextPing = 0f;
                float deadline = Time.realtimeSinceStartup + 25f;
                while (!guestReady)
                {
                    if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { W25bHostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                    while (socket.Available > 0)
                    {
                        IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                        byte[] pkt;
                        try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                        if (pkt != null && pkt.Length == 1 && pkt[0] == W25bGuestReady) guestReady = true;
                    }
                    if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WILDS25B] host wait guestReady timeout");
                    yield return null;
                }

                if (foundBallId != 0)
                {
                    tp.TeleportTo(foundBallPos + Vector3.up * 2f + Vector3.forward * 2.5f, RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return new WaitForSeconds(0.5f);
                    EntityMirrors em = new EntityMirrors();
                    em.BuildSnapshot(scene, 2502, 2UL, foundBallPos, delegate(byte[] raw)
                    {
                        byte[] wrap = new byte[raw.Length + 1];
                        wrap[0] = W25bSnap;
                        Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                        send(wrap);
                    }, true, null);
                }

                bool guestDone = false;
                deadline = Time.realtimeSinceStartup + 25f;
                while (!guestDone)
                {
                    while (socket.Available > 0)
                    {
                        IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                        byte[] pkt;
                        try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                        if (pkt != null && pkt.Length == 1 && pkt[0] == W25bDone) guestDone = true;
                    }
                    if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WILDS25B] host wait guestDone timeout");
                    yield return null;
                }
                VerifyW25b(true, "host 25b diagnostic completed (balls=" + inactiveBalls + ")");
            }
            else
            {
                bool hostReady = false;
                float deadline = Time.realtimeSinceStartup + 45f;
                while (!hostReady)
                {
                    while (socket.Available > 0)
                    {
                        IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                        byte[] pkt;
                        try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                        if (pkt != null && pkt.Length == 1 && pkt[0] == W25bHostReady) hostReady = true;
                    }
                    if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WILDS25B] guest wait hostReady timeout");
                    yield return null;
                }
                send(new byte[] { W25bGuestReady });

                EntityMirrors gm = new EntityMirrors();
                gm.TestHostScene = true;
                int replicatedBalls = 0;
                float waitSnap = Time.realtimeSinceStartup + 3.0f;
                while (Time.realtimeSinceStartup < waitSnap)
                {
                    while (socket.Available > 0)
                    {
                        IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                        byte[] pkt;
                        try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                        if (pkt != null && pkt.Length > 1 && pkt[0] == W25bSnap)
                        {
                            byte[] raw = new byte[pkt.Length - 1];
                            Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                            EntityFrame ef;
                            if (EntityFrame.TryDecode(raw, out ef))
                            {
                                gm.Receive(ef, scene);
                                for (int ei = 0; ei < ef.Records.Length; ei++)
                                {
                                    if ((Identifiable.Id)ef.Records[ei].Species == Identifiable.Id.KOOKADOBA_BALL)
                                    {
                                        replicatedBalls++;
                                        Debug.Log("[WILDS25B] OK guest REPLICATED REAL KOOKADOBA_BALL id=" + ef.Records[ei].Id +
                                            " pos=(" + ef.Records[ei].X.ToString("F1") + "," + ef.Records[ei].Y.ToString("F1") + "," + ef.Records[ei].Z.ToString("F1") + ")");
                                    }
                                }
                            }
                        }
                    }
                    yield return null;
                }
                gm.Clear(true);
                send(new byte[] { W25bDone });
                VerifyW25b(true, "guest 25b completed (replicatedBalls=" + replicatedBalls + ")");
            }
        }
    }
}
