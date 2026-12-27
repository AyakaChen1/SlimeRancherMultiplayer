// Batch 24e TWO-PROCESS QuicksilverPlortCollector settlement probe (Z11). Compiled only with -PairTest.
// Preserves 24b, 24c, and 24d probes untouched.
// Fires real AllowLocalExpel shot -> real QUICKSILVER_PLORT spawns -> DOES NOT exit early ->
// waits for vanilla QuicksilverPlortCollector.Update() timer to expire & destroy actor ->
// logs exact before/after NIMBLE_VALLEY slot 0, DEFAULT ammo, host tempGuestBags/bags, and currency on BOTH peers.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeValley24eCollectorPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[VALLEY24E] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley24eCollectorPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VALLEY24E] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V24eHostReady = 251;
        private const byte V24eGuestReady = 252;
        private const byte V24ePose = 248;
        private const byte V24eTarget = 249;
        private const byte V24eCollected = 250;
        private const byte V24eGuestDone = 253;
        private const byte V24eHostDone = 254;

        private static readonly FieldInfo CollectorTimerField =
            AccessTools.Field(typeof(QuicksilverPlortCollector), "timer");

        private static void VerifyV24e(bool result, string label)
        {
            if (!result) throw new Exception("[VALLEY24E] " + label);
            Debug.Log("[VALLEY24E] OK " + label);
        }

        private static int CountPlortInAmmo(Ammo ammo)
        {
            if (ammo == null) return 0;
            return ammo.GetCount(Identifiable.Id.QUICKSILVER_PLORT);
        }

        private static byte[] EncodeV24eVec(byte tag, int id, Vector3 pos)
        {
            using (MemoryStream ms = new MemoryStream(20))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(tag);
                w.Write(id);
                w.Write(pos.x);
                w.Write(pos.y);
                w.Write(pos.z);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeV24eVec(byte[] pkt, byte tag, out int id, out Vector3 pos)
        {
            id = 0; pos = Vector3.zero;
            if (pkt == null || pkt.Length != 17 || pkt[0] != tag) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                id = r.ReadInt32();
                pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            }
            return true;
        }

        private static byte[] EncodeV24eCollected(int spawned, int hostValleySlot0, int hostTempBag, int hostNormalBag)
        {
            using (MemoryStream ms = new MemoryStream(20))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(V24eCollected);
                w.Write(spawned);
                w.Write(hostValleySlot0);
                w.Write(hostTempBag);
                w.Write(hostNormalBag);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeV24eCollected(byte[] pkt, out int spawned, out int hostValleySlot0, out int hostTempBag, out int hostNormalBag)
        {
            spawned = 0; hostValleySlot0 = 0; hostTempBag = 0; hostNormalBag = 0;
            if (pkt == null || pkt.Length != 17 || pkt[0] != V24eCollected) return false;
            using (MemoryStream ms = new MemoryStream(pkt, false))
            using (BinaryReader r = new BinaryReader(ms))
            {
                r.ReadByte();
                spawned = r.ReadInt32();
                hostValleySlot0 = r.ReadInt32();
                hostTempBag = r.ReadInt32();
                hostNormalBag = r.ReadInt32();
            }
            return true;
        }

        internal static IEnumerator TestValley24eCollectorPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyV24e(scene != null && scene.Player != null && scene.PlayerState != null && scene.RegionRegistry != null,
                role + " scene ready");

            Ammo defaultAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
            Ammo valleyAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
            int startValleySlot0 = valleyAmmo.GetSlotCount(0);
            int startDefaultQs = CountPlortInAmmo(defaultAmmo);
            int startCurrency = scene.PlayerState.GetCurrency();
            Debug.Log("[VALLEY24E] " + role + " INITIAL: valleySlot0=" + valleyAmmo.GetSlotName(0) + ":" + startValleySlot0 +
                " defaultQs=" + startDefaultQs + " currency=" + startCurrency);

            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            Vector3 homePos = scene.Player.transform.position;

            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
            {
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            }
            VerifyV24e(valleyDest != null, role + " found real VALLEY TeleportDestination");
            tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);

            float deadline = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY &&
                    QuicksilverEnergyGenerator.allGenerators.Count > 0)
                    break;
            }
            QuicksilverEnergyGenerator realGen = FindGeneratorById("qseg1697547952");
            if (realGen == null && QuicksilverEnergyGenerator.allGenerators.Count > 0)
                realGen = QuicksilverEnergyGenerator.allGenerators[0];
            VerifyV24e(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY && realGen != null,
                role + " entered real VALLEY gen=" + (realGen == null ? "null" : realGen.id));

            tp.TeleportTo(realGen.transform.position + Vector3.up * 1.5f + Vector3.forward * 2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            yield return new WaitForSeconds(0.6f);
            QuicksilverEnergyActivator realBtn = null;
            foreach (QuicksilverEnergyActivator act in UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyActivator>())
                if (act != null && act.generator == realGen) { realBtn = act; break; }
            VerifyV24e(realBtn != null, role + " found real button=" + realBtn.gameObject.name);
            tp.TeleportTo(realBtn.transform.position + Vector3.up * 1.2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            yield return new WaitForSeconds(0.3f);

            RanchSession test = EcoSession(scene, isHost, send);
            test.session = 2450;
            test.lastRegion = (int)RegionRegistry.RegionSetId.VALLEY;
            test.link.Offer(test.session, Time.realtimeSinceStartup);
            test.link.Acknowledge();
            test.link.SetSnapshot(Time.realtimeSinceStartup);
            FieldInfo hostField = AccessTools.Field(typeof(RanchSession), "host");
            if (hostField != null) hostField.SetValue(test, isHost);

            RanchSession prevActive = active;
            RanchSession prevGuestSession = guestSession;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar guestAv = null;
            uint poseSeq = 0;
            MethodInfo receiveMethod = AccessTools.Method(typeof(RanchSession), "Receive",
                new Type[] { typeof(ulong), typeof(WorldFrame) });
            active = test;

            try
            {
                if (isHost)
                {
                    GuestVacuumActive = false;
                    guestSession = null;
                    guestAv = new RemoteAvatar("Guest24e");
                    guestAv.SetNearby(true);
                    guestAv.Apply(new WorldFrame
                    {
                        X = realBtn.transform.position.x, Y = realBtn.transform.position.y, Z = realBtn.transform.position.z,
                        Sequence = ++poseSeq, Region = (byte)test.lastRegion
                    }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;
                    test.bags[2UL] = new GuestBag();

                    bool guestReady = false;
                    bool gotActivate = false;
                    bool sawActive = false;
                    bool sawSpawned = false;
                    bool sawCollected = false;
                    bool guestDone = false;
                    int maxSpawned = 0;
                    int trackedSlimeId = 0;
                    Identifiable trackedSlime = null;
                    float nextPing = 0f;
                    float nextTarget = 0f;
                    float nextRefresh = 0f;
                    float nextStatus = 0f;
                    QuicksilverEnergyGenerator.State lastSentState = realGen.GetState();

                    deadline = Time.realtimeSinceStartup + 240f;
                    while (!guestDone)
                    {
                        float now = Time.realtimeSinceStartup;
                        if (!guestReady && now >= nextPing) { send(new byte[] { V24eHostReady }); nextPing = now + 0.25f; }
                        guestAv.Apply(new WorldFrame
                        {
                            X = guestAv.Position.x, Y = guestAv.Position.y, Z = guestAv.Position.z,
                            Sequence = ++poseSeq, Region = guestAv.Region
                        }, now);

                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt == null || pkt.Length == 0) continue;
                            if (pkt.Length == 1)
                            {
                                if (pkt[0] == V24eGuestReady) { guestReady = true; continue; }
                                if (pkt[0] == V24eGuestDone) { guestDone = true; continue; }
                            }
                            int pid; Vector3 gPos;
                            if (TryDecodeV24eVec(pkt, V24ePose, out pid, out gPos))
                            {
                                guestAv.SetNearby(true);
                                guestAv.Apply(new WorldFrame
                                {
                                    X = gPos.x, Y = gPos.y, Z = gPos.z,
                                    Sequence = ++poseSeq, Region = (byte)pid
                                }, Time.realtimeSinceStartup);
                                test.OnTempAmmoPeerRegionChanged(2UL, pid);
                                continue;
                            }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, true, out cf) && cf.Action == CoopAction.ValleyAction)
                            {
                                bool ok = test.ReceiveValleyAction(scene, 2UL, cf);
                                Debug.Log("[VALLEY24E] host ValleyAction ok=" + ok + " state=" + realGen.GetState());
                                byte op, st; string gid; bool ht; double tm; float cdm;
                                if (ok && TryDecodeValleyFrame(cf.Data, out op, out gid, out st, out ht, out tm, out cdm) && op == ValleyOpRequestActivate)
                                    gotActivate = true;
                                continue;
                            }
                            WorldFrame wf;
                            if (WorldFrame.TryDecode(pkt, out wf))
                            {
                                receiveMethod.Invoke(test, new object[] { 2UL, wf });
                                continue;
                            }
                        }

                        QuicksilverEnergyGenerator.State curState = realGen.GetState();
                        if (gotActivate && (curState != lastSentState || now >= nextRefresh))
                        {
                            test.SendSingleValleyState(realGen, null);
                            lastSentState = curState;
                            nextRefresh = now + 1.5f;
                        }
                        if (curState == QuicksilverEnergyGenerator.State.ACTIVE)
                        {
                            if (!sawActive)
                            {
                                sawActive = true;
                                Debug.Log("[VALLEY24E] OK host ACTIVE");
                            }
                            if (!sawSpawned && now >= nextTarget)
                            {
                                nextTarget = now + 0.15f;
                                if (trackedSlime == null || !trackedSlime.gameObject.activeInHierarchy)
                                {
                                    trackedSlime = FindNearestIdent(Identifiable.Id.QUICKSILVER_SLIME, realBtn.transform.position);
                                    if (trackedSlime != null) trackedSlimeId = trackedSlime.GetInstanceID();
                                }
                                if (trackedSlime != null)
                                    send(EncodeV24eVec(V24eTarget, trackedSlimeId, trackedSlime.transform.position));
                            }
                            int qp = CountIdInScene(Identifiable.Id.QUICKSILVER_PLORT);
                            QuicksilverPlortCollector[] cols = UnityEngine.Object.FindObjectsOfType<QuicksilverPlortCollector>();
                            if (qp > maxSpawned)
                            {
                                maxSpawned = qp;
                                sawSpawned = true;
                                string timerInfo = "";
                                for (int ci = 0; ci < cols.Length; ci++)
                                {
                                    double ctm = CollectorTimerField != null ? (double)CollectorTimerField.GetValue(cols[ci]) : -1.0;
                                    timerInfo += (ci > 0 ? "," : "") + "col#" + ci + "(id=" + cols[ci].gameObject.GetInstanceID() + ",timer=" + ctm.ToString("F1") + ")";
                                }
                                double wt = scene.TimeDirector != null ? scene.TimeDirector.WorldTime() : -1.0;
                                Debug.Log("[VALLEY24E] OK host SPAWNED plorts=" + qp + " collectors=" + cols.Length +
                                    " wt=" + wt.ToString("F1") + " " + timerInfo);
                            }
                            if (sawSpawned && !sawCollected && now >= nextStatus)
                            {
                                nextStatus = now + 1.0f;
                                int hv0 = valleyAmmo.GetSlotCount(0);
                                int htb = BagCount(test.GetActiveBagForPlayer(2UL), Identifiable.Id.QUICKSILVER_PLORT);
                                int hnb = BagCount(test.bags[2UL], Identifiable.Id.QUICKSILVER_PLORT);
                                double wt = scene.TimeDirector != null ? scene.TimeDirector.WorldTime() : -1.0;
                                Debug.Log("[VALLEY24E] host wait-collect wt=" + wt.ToString("F1") +
                                    " livePlorts=" + qp + " cols=" + cols.Length +
                                    " hostValleySlot0=" + hv0 + " hostDefaultQs=" + CountPlortInAmmo(defaultAmmo) +
                                    " hostTempBagQs=" + htb + " hostNormalBagQs=" + hnb +
                                    " currency=" + scene.PlayerState.GetCurrency());
                                // Wait until ALL spawned plorts are naturally collected by vanilla QuicksilverPlortCollector.
                                if (qp == 0 && cols.Length == 0 && hv0 > startValleySlot0)
                                {
                                    sawCollected = true;
                                    Debug.Log("[VALLEY24E] HOST COLLECTED RESULT: spawned=" + maxSpawned +
                                        " livePlorts=" + qp +
                                        " hostValleySlot0=" + startValleySlot0 + "->" + hv0 +
                                        " hostDefaultQs=" + startDefaultQs + "->" + CountPlortInAmmo(defaultAmmo) +
                                        " hostTempBagQs=" + htb + " hostNormalBagQs=" + hnb +
                                        " currency=" + startCurrency + "->" + scene.PlayerState.GetCurrency());
                                    send(EncodeV24eCollected(maxSpawned, hv0, htb, hnb));
                                }
                            }
                        }
                        if (now > deadline)
                            throw new TimeoutException("[VALLEY24E] host timeout sawSpawned=" + sawSpawned + " sawCollected=" + sawCollected);
                        yield return null;
                    }

                    send(new byte[] { V24eHostDone });
                    int finalHv0 = valleyAmmo.GetSlotCount(0);
                    int finalHtb = BagCount(test.GetActiveBagForPlayer(2UL), Identifiable.Id.QUICKSILVER_PLORT);
                    int finalHnb = BagCount(test.bags[2UL], Identifiable.Id.QUICKSILVER_PLORT);
                    VerifyV24e(sawSpawned && maxSpawned > 0, "host spawned real QUICKSILVER_PLORT (" + maxSpawned + ")");
                    VerifyV24e(sawCollected, "host observed real QuicksilverPlortCollector completion");
                    Debug.Log("[VALLEY24E] HOST FINAL LEDGER: spawned=" + maxSpawned +
                        " hostValleySlot0=" + startValleySlot0 + "->" + finalHv0 +
                        " hostTempBagQs=" + finalHtb + " hostNormalBagQs=" + finalHnb +
                        " currency=" + startCurrency + "->" + scene.PlayerState.GetCurrency());
                    VerifyV24e(finalHv0 - startValleySlot0 + finalHtb + finalHnb == maxSpawned,
                        "host total credited (" + (finalHv0 - startValleySlot0) + "+temp" + finalHtb + "+bag" + finalHnb + ") == spawned (" + maxSpawned + ")");
                }
                else
                {
                    GuestVacuumActive = true;
                    guestSession = test;

                    bool hostReady = false;
                    deadline = Time.realtimeSinceStartup + 25f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V24eHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[VALLEY24E] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { V24eGuestReady });
                    send(EncodeV24eVec(V24ePose, (int)RegionRegistry.RegionSetId.VALLEY, realBtn.transform.position));
                    yield return null;
                    VerifyV24e(!realGen.Activate(), "guest Activate() deferred over UDP");

                    bool gotActive = false;
                    deadline = Time.realtimeSinceStartup + 90f;
                    float nextPose = 0f;
                    while (!gotActive)
                    {
                        float now = Time.realtimeSinceStartup;
                        if (now >= nextPose) { send(EncodeV24eVec(V24ePose, (int)RegionRegistry.RegionSetId.VALLEY, scene.Player.transform.position)); nextPose = now + 0.3f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, false, out cf) && cf.Action == CoopAction.ValleyState)
                                test.ReceiveValleyState(scene, cf);
                        }
                        if (realGen.GetState() == QuicksilverEnergyGenerator.State.ACTIVE) gotActive = true;
                        if (now > deadline) throw new TimeoutException("[VALLEY24E] guest wait ACTIVE timeout");
                        yield return null;
                    }

                    QuicksilverAmmoReplacer pad = null;
                    foreach (QuicksilverAmmoReplacer p in UnityEngine.Object.FindObjectsOfType<QuicksilverAmmoReplacer>())
                        if (p != null && p.generator == realGen && p.ammo != null && p.ammo.Count > 0) { pad = p; break; }
                    VerifyV24e(pad != null, "guest found real QuicksilverAmmoReplacer");
                    tp.TeleportTo(pad.transform.position + Vector3.up * 0.5f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                    send(EncodeV24eVec(V24ePose, (int)RegionRegistry.RegionSetId.VALLEY, pad.transform.position));
                    yield return new WaitForSeconds(0.4f);

                    scene.PlayerState.SetAmmoMode(PlayerState.AmmoMode.NIMBLE_VALLEY);
                    MethodInfo replaceAmmo = AccessTools.Method(typeof(Ammo), "ReplaceWithQuicksilverAmmo",
                        new Type[] { typeof(Identifiable.Id), typeof(int) });
                    VerifyV24e((bool)replaceAmmo.Invoke(valleyAmmo, new object[] { Identifiable.Id.VALLEY_AMMO_1, 30 }) && valleyAmmo.SetAmmoSlot(1),
                        "guest picked VALLEY_AMMO_1:30 & selected slot 1");
                    yield return new WaitForSeconds(0.3f);

                    WeaponVacuum wv = scene.Player.GetComponentInChildren<WeaponVacuum>(true);
                    MethodInfo expel = AccessTools.Method(typeof(WeaponVacuum), "Expel", new Type[] { typeof(HashSet<GameObject>) });
                    bool hasTarget = false;
                    Vector3 targetPos = Vector3.zero;
                    int shots = 0;
                    bool gotCollected = false;
                    int repSpawned = 0, repHv0 = 0, repHtb = 0, repHnb = 0;
                    float nextShot = 0f;
                    deadline = Time.realtimeSinceStartup + 120f;
                    while (!gotCollected)
                    {
                        float now = Time.realtimeSinceStartup;
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            int tid; Vector3 tpos;
                            if (TryDecodeV24eVec(pkt, V24eTarget, out tid, out tpos)) { targetPos = tpos; hasTarget = true; continue; }
                            if (TryDecodeV24eCollected(pkt, out repSpawned, out repHv0, out repHtb, out repHnb))
                            {
                                gotCollected = true;
                                continue;
                            }
                            WorldFrame wf;
                            if (WorldFrame.TryDecode(pkt, out wf))
                            {
                                receiveMethod.Invoke(test, new object[] { 1UL, wf });
                                continue;
                            }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, false, out cf) && cf.Action == CoopAction.ValleyState)
                                test.ReceiveValleyState(scene, cf);
                        }
                        if (hasTarget && shots < 6 && now >= nextShot)
                        {
                            Vector3 standPos = targetPos + Vector3.right * 2.5f;
                            tp.TeleportTo(standPos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                            send(EncodeV24eVec(V24ePose, (int)RegionRegistry.RegionSetId.VALLEY, standPos));
                            yield return null;
                            Camera.main.transform.LookAt(targetPos + Vector3.up * 0.4f);
                            expel.Invoke(wv, new object[] { new HashSet<GameObject>() });
                            shots++;
                            nextShot = Time.realtimeSinceStartup + 0.7f;
                        }
                        if (now > deadline) throw new TimeoutException("[VALLEY24E] guest wait collector timeout");
                        yield return null;
                    }

                    // Give any host->guest sync packets 0.5s to arrive after collection.
                    float grace = Time.realtimeSinceStartup + 0.5f;
                    while (Time.realtimeSinceStartup < grace)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            WorldFrame wf;
                            if (WorldFrame.TryDecode(pkt, out wf))
                                receiveMethod.Invoke(test, new object[] { 1UL, wf });
                        }
                        yield return null;
                    }

                    int afterGv0 = valleyAmmo.GetSlotCount(0);
                    int afterGDef = CountPlortInAmmo(defaultAmmo);
                    Debug.Log("[VALLEY24E] GUEST FINAL LEDGER: spawned=" + repSpawned +
                        " guestValleySlot0=" + startValleySlot0 + "->" + afterGv0 +
                        " guestDefaultQs=" + startDefaultQs + "->" + afterGDef +
                        " hostReported(hostValleySlot0=" + repHv0 + ",tempBag=" + repHtb + ",normalBag=" + repHnb + ")" +
                        " currency=" + startCurrency + "->" + scene.PlayerState.GetCurrency());

                    send(new byte[] { V24eGuestDone });
                    deadline = Time.realtimeSinceStartup + 20f;
                    bool hostAck = false;
                    while (!hostAck && Time.realtimeSinceStartup < deadline)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V24eHostDone) hostAck = true;
                        }
                        yield return null;
                    }
                    VerifyV24e(hostAck, "guest received hostDone");
                    // Strict assertion: guest MUST receive the collected plorts (no silent drop to host-only!).
                    VerifyV24e(afterGv0 - startValleySlot0 == repSpawned,
                        "guest NIMBLE_VALLEY slot 0 credited EXACTLY once (" + (afterGv0 - startValleySlot0) + " == " + repSpawned + ")");
                }

                tp.TeleportTo(homePos, RegionRegistry.RegionSetId.HOME, null, false, false);
                RestoreForcedVacDisplayTimerIfIdle(scene);
                yield return null;
            }
            finally
            {
                if (guestAv != null) guestAv.Remove();
                active = prevActive;
                guestSession = prevGuestSession;
                GuestVacuumActive = prevGuestVac;
                RestoreForcedVacDisplayTimerIfIdle(scene, true);
            }
        }
    }
}
