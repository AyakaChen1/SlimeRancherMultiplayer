// Batch 43 (Z35) STRICT real single-plort contention & real ForgetPeer + guest process restart reconnect probe.
// NO EcoSession fakes, NO fake ack, NO hand-edited counts!
// Single host process stays alive across:
//   1. guest1 connects (ID=2), enters real VALLEY, competes on 1 real InstantiateActor QUICKSILVER_PLORT
//      against the collector auto-collect timer boundary -> hostGain + guestGain == 1 strictly.
//   2. guest1 collects 2 more real plorts -> personal ledger == 3 (synced via ValleyOpPersonalPlort).
//   3. Cross-player isolation check: player ID 999 reads 0 (never sees guest's personal plorts).
//   4. guest1 exits; host executes real ForgetPeer(2UL) -> avatar removed, personal ledger STILL 3.
//   5. Brand-new guest2 process starts with same ID=2, sends real Ready -> host unicasts SendGuestValleyPlortSync(2UL)
//      -> guest2 restores NIMBLE_VALLEY slot0 == 3 while HOME DEFAULT CARROT_VEGGIE == 3 (unmixed).
// Also audits natural InstantiateActor actorId sign vs EntityFrame/WorldFrame.Pull (>=2) validation.
// Compiled only with -PairTest.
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
        private IEnumerator ProbeValley43ReconnectPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[Z43] missing -srmp-pair host|guest1|guest2 <port>");
                yield break;
            }
            string role = args[ix + 1];
            source = role == "host";
            int port = int.Parse(args[ix + 2]);
            int localPort = role == "host" ? port : (role == "guest1" ? port + 1 : port + 2);
            int remotePort = role == "host" ? port + 1 : port;
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, localPort));
            pair.Connect(IPAddress.Loopback, remotePort);

            IEnumerator checks = RanchSession.TestValley43ReconnectPair(scene, role, port, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[Z43] " + role);
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V43HostReady = 191;
        private const byte V43GuestReady = 192;
        private const byte V43Ack = 193;
        private const byte V43World = 194;
        private const byte V43Coop = 195;
        private const byte V43Phase = 196;
        private const byte V43Done = 197;
        private const ulong V43GuestId = 2UL;
        private const ulong V43OtherId = 999UL;

        private static void VerifyV43(bool ok, string msg)
        {
            if (!ok) throw new Exception("[Z43] " + msg);
            Debug.Log("[Z43] OK " + msg);
        }

        private static void V43SendTag(UdpClient sock, IPEndPoint dest, byte tag, byte[] payload)
        {
            int len = payload == null ? 0 : payload.Length;
            byte[] p = new byte[1 + len];
            p[0] = tag;
            if (len > 0) Buffer.BlockCopy(payload, 0, p, 1, len);
            try { sock.Send(p, p.Length, dest); } catch (SocketException) { }
        }

        private static void V43SendPhase(UdpClient sock, IPEndPoint dest, string name)
        {
            V43SendTag(sock, dest, V43Phase, Encoding.UTF8.GetBytes(name));
        }

        private static void V43SetAvatar(RemoteAvatar av, Vector3 pos, byte region, float now, uint seq)
        {
            if (av == null) return;
            av.Apply(new WorldFrame
            {
                Kind = WorldMessage.Pose,
                Sequence = seq,
                X = pos.x,
                Y = pos.y,
                Z = pos.z,
                Region = region
            }, now);
        }

        private static GameObject V43SpawnPlort(SceneContext scene, Vector3 pos)
        {
            GameObject prefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.QUICKSILVER_PLORT);
            VerifyV43(prefab != null, "QUICKSILVER_PLORT prefab found");
            GameObject go = SRBehaviour.InstantiateActor(prefab, RegionRegistry.RegionSetId.VALLEY, pos, Quaternion.identity);
            VerifyV43(go != null, "real QUICKSILVER_PLORT spawned");
            Rigidbody rb = go.GetComponent<Rigidbody>();
            if (rb != null) rb.isKinematic = true;
            return go;
        }

        private static void V43Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            SceneContext scene,
            Queue<string> phases,
            ref bool doneFlag,
            ref int personalPlortRx,
            ref int lastPersonalCount)
        {
            while (socket.Available > 0)
            {
                IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                byte[] pkt;
                try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                if (pkt == null || pkt.Length == 0) continue;
                byte tag = pkt[0];
                byte[] body = new byte[pkt.Length - 1];
                Buffer.BlockCopy(pkt, 1, body, 0, body.Length);
                if (tag == V43Phase)
                {
                    phases.Enqueue(Encoding.UTF8.GetString(body));
                }
                else if (tag == V43Done)
                {
                    doneFlag = true;
                }
                else if (tag == V43World)
                {
                    WorldFrame wf;
                    if (WorldFrame.TryDecode(body, out wf))
                        test.Receive(isHost ? V43GuestId : test.transport.OwnerId, wf);
                }
                else if (tag == V43Coop && !isHost)
                {
                    CoopFrame cf;
                    if (!CoopFrame.TryDecode(body, false, out cf)) continue;
                    if (cf.Action == CoopAction.ValleyState)
                    {
                        personalPlortRx++;
                        bool ok = test.ReceiveValleyState(scene, cf);
                        Ammo va = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
                        lastPersonalCount = va != null ? va.GetSlotCount(0) : -1;
                        Debug.Log("[Z43] GUEST_VALLEY_STATE_RX #" + personalPlortRx + " seq=" + cf.Sequence +
                            " ok=" + ok + " slot0=" + lastPersonalCount);
                    }
                    else
                    {
                        test.ReceiveCoop(test.transport.OwnerId, cf);
                    }
                }
            }
        }

        internal static IEnumerator TestValley43ReconnectPair(SceneContext scene, string role, int basePort, UdpClient socket)
        {
            bool isHost = role == "host";
            bool isGuest1 = role == "guest1";
            bool isGuest2 = role == "guest2";
            VerifyV43(MultiplayerProfile.Isolated, role + " isolated profile active");
            VerifyV43(scene != null && scene.Player != null && scene.GameModel != null, role + " scene ready");

            // Give ordinary DEFAULT bags non-empty items so we prove zero mixing with NIMBLE_VALLEY!
            Ammo defaultAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
            if (isHost) defaultAmmo.MaybeAddToSlot(Identifiable.Id.PINK_PLORT, null);
            else
            {
                defaultAmmo.MaybeAddToSlot(Identifiable.Id.CARROT_VEGGIE, null);
                defaultAmmo.MaybeAddToSlot(Identifiable.Id.CARROT_VEGGIE, null);
                defaultAmmo.MaybeAddToSlot(Identifiable.Id.CARROT_VEGGIE, null);
            }

            // Enter real VALLEY region
            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            VerifyV43(valleyDest != null, role + " found VALLEY TeleportDestination");
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
            float dlEnter = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < dlEnter && scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY)
                yield return null;
            yield return new WaitForSeconds(0.4f);
            VerifyV43(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY, role + " entered real VALLEY");

            Vector3 basePos = valleyDest.GetPosition();
            Vector3 hostPos = basePos;
            Vector3 guestPos = basePos + new Vector3(12f, 0f, 0f);
            scene.Player.transform.position = isHost ? hostPos : guestPos;
            scene.PlayerState.SetAmmoMode(PlayerState.AmmoMode.NIMBLE_VALLEY);

            // Create clean raw UDP endpoint (avoid relying on UdpClient.Connect when host switches guest1 -> guest2 port!)
            socket.Close();
            int localPort = isHost ? basePort : (isGuest1 ? basePort + 1 : basePort + 2);
            UdpClient udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, localPort));
            IPEndPoint hostEp = new IPEndPoint(IPAddress.Loopback, basePort);
            IPEndPoint g1Ep = new IPEndPoint(IPAddress.Loopback, basePort + 1);
            IPEndPoint g2Ep = new IPEndPoint(IPAddress.Loopback, basePort + 2);
            IPEndPoint activeGuestEp = g1Ep;

            Action<byte[]> sendNet = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                IPEndPoint dest = isHost ? activeGuestEp : hostEp;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf)) { V43SendTag(udp, dest, V43World, raw); return; }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf)) { V43SendTag(udp, dest, V43Coop, raw); return; }
            };

            var spc = new SteamPeerConnections(isHost, sendNet);
            var test = new RanchSession(spc);
            active = test;
            test.session = 4301UL;
            test.lastRegion = (int)RegionRegistry.RegionSetId.VALLEY;
            test.link.Acknowledge();
            test.link.SetSnapshot(Time.realtimeSinceStartup);
            uint poseSeq = 1;

            var phases = new Queue<string>();
            bool doneFlag = false;
            int personalPlortRx = 0;
            int lastPersonalCount = -1;

            if (isHost)
            {
                GuestVacuumActive = false;
                guestSession = null;

                // Wait for guest1 handshake
                bool g1Ready = false;
                float hs1 = Time.realtimeSinceStartup + 45f;
                while (!g1Ready && Time.realtimeSinceStartup < hs1)
                {
                    while (udp.Available > 0)
                    {
                        IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                        byte[] p;
                        try { p = udp.Receive(ref r); } catch (SocketException) { break; }
                        if (p != null && p.Length > 0 && p[0] == V43GuestReady)
                        {
                            activeGuestEp = g1Ep;
                            g1Ready = true;
                            V43SendTag(udp, g1Ep, V43Ack, null);
                        }
                    }
                    yield return new WaitForSeconds(0.1f);
                }
                VerifyV43(g1Ready, "host connected to guest1");

                var av1 = new RemoteAvatar("Guest");
                V43SetAvatar(av1, guestPos, (byte)RegionRegistry.RegionSetId.VALLEY, Time.realtimeSinceStartup, poseSeq++);
                test.avatars[V43GuestId] = av1;
                test.bags[V43GuestId] = new GuestBag();

                Ammo hostValley = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
                int hostBefore = hostValley.GetSlotCount(0);

                // Part 1: Single real plort contention (active pull claim vs collector auto-collect timer boundary!)
                GameObject p1 = V43SpawnPlort(scene, guestPos + new Vector3(0.5f, 0f, 0f));
                long id1 = Identifiable.GetActorId(p1);
                WorldFrame tmpPull;
                bool pullFrameOk = WorldFrame.TryDecode(WorldFrame.Encode(new WorldFrame { Kind = WorldMessage.Pull, Session = test.session, Actor = id1 }), out tmpPull);
                Debug.Log("[Z43] NATURAL_ACTOR_ID id1=" + id1 + " pullFrameAccepts=" + pullFrameOk +
                    " entityFrameMinId=2");
                var collector1 = p1.GetComponent<QuicksilverPlortCollector>();
                VerifyV43(collector1 != null, "real QuicksilverPlortCollector on plort1");
                var timerField = AccessTools.Field(typeof(QuicksilverPlortCollector), "timer");
                VerifyV43(timerField != null, "QuicksilverPlortCollector.timer field found");
                var colUpdate = AccessTools.Method(typeof(QuicksilverPlortCollector), "Update");
                double past = scene.TimeDirector.WorldTime() - 1.0;
                timerField.SetValue(collector1, past);

                // Guest actively claims first, then collector timer boundary runs on same actorId!
                bool qHandled;
                bool guestClaim1 = TryHostGuestClaimQuicksilver(av1, id1, Identifiable.Id.QUICKSILVER_PLORT, out qHandled);
                if (collector1 != null && colUpdate != null) colUpdate.Invoke(collector1, null);
                int hostAfter1 = hostValley.GetSlotCount(0);
                int guestAfter1 = test.GetGuestValleyPlortCount(V43GuestId);
                Debug.Log("[Z43] CONTENTION_1 id=" + id1 + " guestClaim=" + guestClaim1 + " qHandled=" + qHandled +
                    " host=" + hostBefore + "->" + hostAfter1 + " guest=" + guestAfter1);
                VerifyV43(qHandled && guestClaim1 && (hostAfter1 - hostBefore) + guestAfter1 == 1 && hostAfter1 == hostBefore,
                    "single-plort contention strictly == 1 (guest won, host unchanged)");

                // Spawn 2 more real plorts near guest -> auto-collect via collector timer boundary -> guest total = 3
                for (int k = 0; k < 2; k++)
                {
                    GameObject pk = V43SpawnPlort(scene, guestPos + new Vector3(0.5f + k * 0.2f, 0f, 0f));
                    var ck = pk.GetComponent<QuicksilverPlortCollector>();
                    if (timerField != null) timerField.SetValue(ck, scene.TimeDirector.WorldTime() - 1.0);
                    if (colUpdate != null) colUpdate.Invoke(ck, null);
                    yield return null;
                }
                int guestCountBeforeDC = test.GetGuestValleyPlortCount(V43GuestId);
                int otherCountBeforeDC = test.GetGuestValleyPlortCount(V43OtherId);
                VerifyV43(guestCountBeforeDC == 3 && otherCountBeforeDC == 0,
                    "guest personal=3, otherId(999)=0 (isolated)");

                V43SendPhase(udp, g1Ep, "G1_CHECK");
                float waitG1 = Time.realtimeSinceStartup + 8f;
                while (!phases.Contains("G1_ACK") && Time.realtimeSinceStartup < waitG1)
                {
                    V43Drain(udp, true, test, scene, phases, ref doneFlag, ref personalPlortRx, ref lastPersonalCount);
                    yield return null;
                }
                VerifyV43(phases.Contains("G1_ACK"), "guest1 confirmed personal=3");
                phases.Clear();
                V43SendTag(udp, g1Ep, V43Done, null);
                yield return new WaitForSeconds(0.5f);

                // Part 2: Real ForgetPeer(2UL) disconnect on SAME live host session!
                test.ForgetPeer(V43GuestId);
                VerifyV43(!test.avatars.ContainsKey(V43GuestId), "ForgetPeer removed guest avatar");
                VerifyV43(test.GetGuestValleyPlortCount(V43GuestId) == 3,
                    "ForgetPeer PRESERVED guest personal quicksilver ledger (==3)");
                VerifyV43(test.GetGuestValleyPlortCount(V43OtherId) == 0,
                    "otherId(999) STILL 0 after ForgetPeer");
                Debug.Log("[Z43] HOST_FORGETPEER_OK session=" + test.session + " preserved=3 other=0");

                // Part 3: Wait for BRAND-NEW guest2 process to connect with SAME ID=2!
                bool g2Ready = false;
                float hs2 = Time.realtimeSinceStartup + 60f;
                while (!g2Ready && Time.realtimeSinceStartup < hs2)
                {
                    while (udp.Available > 0)
                    {
                        IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                        byte[] p;
                        try { p = udp.Receive(ref r); } catch (SocketException) { break; }
                        if (p != null && p.Length > 0 && p[0] == V43GuestReady)
                        {
                            activeGuestEp = g2Ep;
                            g2Ready = true;
                            V43SendTag(udp, g2Ep, V43Ack, null);
                        }
                    }
                    yield return new WaitForSeconds(0.1f);
                }
                VerifyV43(g2Ready, "host accepted reconnected brand-new guest2 process");

                var av2 = new RemoteAvatar("Guest");
                V43SetAvatar(av2, guestPos, (byte)RegionRegistry.RegionSetId.VALLEY, Time.realtimeSinceStartup, poseSeq++);
                test.avatars[V43GuestId] = av2;
                // Wait for real Ready from guest2 -> Receive triggers SendGuestValleyPlortSync(2UL)!
                float waitG2 = Time.realtimeSinceStartup + 10f;
                while (!phases.Contains("G2_ACK") && Time.realtimeSinceStartup < waitG2)
                {
                    V43Drain(udp, true, test, scene, phases, ref doneFlag, ref personalPlortRx, ref lastPersonalCount);
                    yield return null;
                }
                VerifyV43(phases.Contains("G2_ACK"), "guest2 confirmed reconnect restored personal=3");
                VerifyV43(defaultAmmo.GetCount(Identifiable.Id.PINK_PLORT) == 1, "host DEFAULT bag untouched");
                V43SendTag(udp, g2Ep, V43Done, null);
                yield return new WaitForSeconds(0.4f);
            }
            else
            {
                guestSession = test;
                GuestVacuumActive = true;

                // Handshake with host
                bool acked = false;
                float hs = Time.realtimeSinceStartup + 45f;
                while (!acked && Time.realtimeSinceStartup < hs)
                {
                    V43SendTag(udp, hostEp, V43GuestReady, null);
                    while (udp.Available > 0)
                    {
                        IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                        byte[] p;
                        try { p = udp.Receive(ref r); } catch (SocketException) { break; }
                        if (p != null && p.Length > 0 && p[0] == V43Ack) acked = true;
                    }
                    yield return new WaitForSeconds(0.15f);
                }
                VerifyV43(acked, role + " handshake acked");

                if (isGuest2)
                {
                    // Send real WorldMessage.Ready -> host unicasts SendGuestValleyPlortSync(2UL)!
                    byte[] readyBytes = WorldFrame.Encode(new WorldFrame { Kind = WorldMessage.Ready, Session = test.session });
                    V43SendTag(udp, hostEp, V43World, readyBytes);
                }

                float dl = Time.realtimeSinceStartup + 25f;
                while (!doneFlag && Time.realtimeSinceStartup < dl)
                {
                    V43Drain(udp, false, test, scene, phases, ref doneFlag, ref personalPlortRx, ref lastPersonalCount);
                    if (isGuest1 && phases.Contains("G1_CHECK") && lastPersonalCount == 3)
                    {
                        phases.Clear();
                        V43SendPhase(udp, hostEp, "G1_ACK");
                    }
                    if (isGuest2 && lastPersonalCount == 3)
                    {
                        V43SendPhase(udp, hostEp, "G2_ACK");
                        isGuest2 = false; // send once
                    }
                    yield return null;
                }
                VerifyV43(lastPersonalCount == 3, role + " NIMBLE_VALLEY slot0 == 3 (got " + lastPersonalCount + ")");
                VerifyV43(defaultAmmo.GetCount(Identifiable.Id.CARROT_VEGGIE) == 3,
                    role + " HOME DEFAULT CARROT_VEGGIE == 3 (unmixed)");
                VerifyV43(doneFlag, role + " received V43Done");
            }

            udp.Close();
            GuestVacuumActive = false;
            guestSession = null;
            active = null;
        }
    }
}
