// Batch 41 (F41) Real wild Gordo burst animation dual-process probe.
// Uses a real wild Gordo from scene.GameModel.AllGordos() (NOT a Largo or Boom Slime!).
// Verifies:
//   1. Host final-feed ReachedTarget() triggers WillStartBurst -> live DoorFrame(Feeding, State=255)
//   2. Nearby live guest plays swell ("Strain") -> 2.0s -> real destroyFX (with ParticleSystems) -> hide
//   3. Host's follow-up DoorFrame(GordoBurst=true) does NOT cut off the animation early
//   4. Guest NEVER executes GiveRewards / spawns duplicate rewards
//   5. Replay of State=255 after burst spawns 0 extra FX
//   6. Late-joiner / already-burst Gordo receiving only GordoBurst=true hides immediately with 0 FX
// Compiled only with -PairTest.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeGordo41BurstPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[G41] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestGordo41BurstPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[G41] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte G41HostReady = 181;
        private const byte G41GuestReady = 182;
        private const byte G41Ack = 183;
        private const byte G41Door = 184;
        private const byte G41Phase = 185;
        private const byte G41Done = 186;
        private const ulong G41GuestId = 2UL;

        private static void VerifyG41(bool ok, string msg)
        {
            if (!ok) throw new Exception("[G41] " + msg);
            Debug.Log("[G41] OK " + msg);
        }

        private static void G41SendTag(Action<byte[]> send, byte tag, byte[] payload)
        {
            if (payload == null || payload.Length == 0) return;
            byte[] p = new byte[1 + payload.Length];
            p[0] = tag;
            Buffer.BlockCopy(payload, 0, p, 1, payload.Length);
            send(p);
        }

        private static void G41SendPhase(Action<byte[]> send, string name)
        {
            G41SendTag(send, G41Phase, Encoding.UTF8.GetBytes(name));
        }

        private static void G41SetAvatarPose(RemoteAvatar avatar, Vector3 pos, float now, uint seq)
        {
            if (avatar == null) return;
            avatar.Apply(new WorldFrame
            {
                Kind = WorldMessage.Pose,
                Sequence = seq,
                X = pos.x,
                Y = pos.y,
                Z = pos.z
            }, now);
            if (avatar.Hitbox != null) avatar.Hitbox.transform.position = pos;
        }

        private static List<KeyValuePair<string, GordoModel>> FindRealGordos(SceneContext scene)
        {
            var list = new List<KeyValuePair<string, GordoModel>>();
            foreach (var kv in scene.GameModel.AllGordos())
            {
                if (kv.Value == null || kv.Value.HasPopped()) continue;
                var go = GordoObjectField.GetValue(kv.Value) as GameObject;
                if (go == null) continue;
                var eat = go.GetComponent<GordoEat>();
                if (eat == null) continue;
                list.Add(kv);
            }
            list.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            return list;
        }

        private static int CountGiveRewardsCalls;
        private static void G41CountRewardPrefix() { CountGiveRewardsCalls++; }

        private static void G41Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            Queue<string> phases,
            ref bool doneFlag,
            ref int strainRx,
            ref int burstRx,
            List<DoorFrame> strainFrames)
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
                if (tag == G41Phase)
                {
                    phases.Enqueue(Encoding.UTF8.GetString(body));
                }
                else if (tag == G41Done)
                {
                    doneFlag = true;
                }
                else if (tag == G41Door && !isHost)
                {
                    DoorFrame df;
                    if (!DoorFrame.TryDecode(body, out df)) continue;
                    if (df.Feeding && df.State == GordoStrainState)
                    {
                        strainRx++;
                        strainFrames.Add(df);
                        Debug.Log("[G41] GUEST_STRAIN_RX #" + strainRx + " id=" + df.Location);
                    }
                    else if (df.GordoBurst)
                    {
                        burstRx++;
                        Debug.Log("[G41] GUEST_BURST_RX #" + burstRx + " id=" + df.Location +
                            " playing=" + test.playingBurstGordos.Contains(df.Location));
                    }
                    test.ReceiveDoor(df);
                }
            }
        }

        internal static IEnumerator TestGordo41BurstPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            VerifyG41(scene != null && scene.GameModel != null && scene.Player != null, "scene/player ready");
            yield return null;

            var gordos = FindRealGordos(scene);
            VerifyG41(gordos.Count >= 2, "found >=2 real wild Gordos in scene (got " + gordos.Count + ")");
            string liveId = gordos[0].Key;
            GordoModel liveModel = gordos[0].Value;
            GameObject liveGo = GordoObjectField.GetValue(liveModel) as GameObject;
            GordoEat liveEat = liveGo.GetComponent<GordoEat>();
            string lateId = gordos[1].Key;
            GordoModel lateModel = gordos[1].Value;
            GameObject lateGo = GordoObjectField.GetValue(lateModel) as GameObject;
            GordoEat lateEat = lateGo.GetComponent<GordoEat>();
            Debug.Log("[G41] LIVE_GORDO id=" + liveId + " name=" + liveGo.name +
                " pos=" + liveGo.transform.position + " act=" + liveGo.activeInHierarchy +
                " destroyFX=" + (liveEat.destroyFX != null ? liveEat.destroyFX.name : "null") +
                " | LATE_GORDO id=" + lateId + " name=" + lateGo.name);
            // Stream in the real wild Gordo cell by moving the player nearby.
            scene.Player.transform.position = liveGo.transform.position + new Vector3(5f, 0f, 0f);
            yield return new WaitForSeconds(0.5f);
            liveGo.SetActive(true);
            lateGo.SetActive(true);
            VerifyG41(liveGo.activeInHierarchy, "live wild Gordo activeInHierarchy");

            bool peerReady = false;
            float hsDeadline = Time.realtimeSinceStartup + 45f;
            while (!peerReady && Time.realtimeSinceStartup < hsDeadline)
            {
                send(new byte[] { isHost ? G41HostReady : G41GuestReady });
                while (socket.Available > 0)
                {
                    IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                    byte[] p;
                    try { p = socket.Receive(ref r); } catch (SocketException) { break; }
                    if (p != null && p.Length > 0 && p[0] == (isHost ? G41GuestReady : G41HostReady))
                    {
                        peerReady = true;
                        send(new byte[] { G41Ack });
                    }
                    else if (p != null && p.Length > 0 && p[0] == G41Ack)
                    {
                        peerReady = true;
                    }
                }
                yield return new WaitForSeconds(0.15f);
            }
            VerifyG41(peerReady, "peer handshake ok");

            Action<byte[]> taggedDoorSend = delegate(byte[] raw)
            {
                G41SendTag(send, G41Door, raw);
            };
            var spc = new SteamPeerConnections(isHost, taggedDoorSend);
            var test = new RanchSession(spc);
            active = test;
            test.session = 4101UL;
            test.lastRegion = (int)scene.RegionRegistry.GetCurrentRegionSetId();
            test.link.Acknowledge();
            test.link.SetSnapshot(Time.realtimeSinceStartup);
            uint poseSeq = 1;

            CountGiveRewardsCalls = 0;
            var hProbe = new Harmony("srmp.g41.probe");
            var giveRewards = AccessTools.Method(typeof(GordoRewardsBase), "GiveRewards");
            if (giveRewards != null)
                hProbe.Patch(giveRewards, prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "G41CountRewardPrefix")));

            if (isHost)
            {
                var av = new RemoteAvatar("Guest");
                Vector3 guestNear = liveGo.transform.position + new Vector3(5f, 0f, 0f);
                G41SetAvatarPose(av, guestNear, Time.realtimeSinceStartup, poseSeq++);
                test.avatars[G41GuestId] = av;
                test.bags[G41GuestId] = new GuestBag();
                GuestVacuumActive = false;
                guestSession = null;

                // Trigger real vanilla ReachedTarget() coroutine on live wild Gordo!
                liveModel.gordoEatenCount = liveEat.GetTargetCount() - 1;
                var reachedMethod = AccessTools.Method(typeof(GordoEat), "ReachedTarget");
                VerifyG41(reachedMethod != null, "GordoEat.ReachedTarget method found");
                liveEat.StartCoroutine((IEnumerator)reachedMethod.Invoke(liveEat, null));

                float waitEnd = Time.realtimeSinceStartup + 3.0f;
                while (Time.realtimeSinceStartup < waitEnd)
                {
                    G41SetAvatarPose(av, guestNear, Time.realtimeSinceStartup, poseSeq++);
                    yield return new WaitForFixedUpdate();
                }
                test.SendGordoBursts(scene, G41GuestId, true);
                VerifyG41(liveModel.HasPopped() && test.burstGordos.Contains(liveId),
                    "host real wild Gordo burst & recorded (popped=" + liveModel.HasPopped() + ")");
                VerifyG41(CountGiveRewardsCalls >= 1, "host called GiveRewards (" + CountGiveRewardsCalls + ")");

                // Case 2: Late-joiner / already-burst second Gordo (send GordoBurst=true only, NO State=255!)
                G41SendPhase(send, "LATE_CHECK");
                byte[] latePkt = new DoorFrame { Session = test.session, Location = lateId, GordoBurst = true }.Encode();
                G41SendTag(send, G41Door, latePkt);
                yield return new WaitForSeconds(0.5f);

                send(new byte[] { G41Done });
                yield return new WaitForSeconds(0.25f);
            }
            else
            {
                var phases = new Queue<string>();
                bool doneFlag = false;
                int strainRx = 0, burstRx = 0;
                var strainFrames = new List<DoorFrame>();
                bool sawPlayingAlive = false;
                int liveFxCount = 0, liveFxPs = 0;
                int lateFxCount = 0;
                string fxTargetName = (liveEat.destroyFX != null ? liveEat.destroyFX.name : "Gordo");
                var initialFxIds = new HashSet<int>();
                foreach (var tr in UnityEngine.Object.FindObjectsOfType<Transform>())
                    if (tr != null && tr.gameObject != null && tr.parent == null)
                        initialFxIds.Add(tr.gameObject.GetInstanceID());

                bool checkedLate = false;
                float deadline = Time.realtimeSinceStartup + 20f;
                while (!doneFlag && Time.realtimeSinceStartup < deadline)
                {
                    G41Drain(socket, false, test, phases, ref doneFlag, ref strainRx, ref burstRx, strainFrames);
                    if (test.playingBurstGordos.Contains(liveId) && liveGo != null && liveGo.activeSelf)
                        sawPlayingAlive = true;

                    foreach (var tr in UnityEngine.Object.FindObjectsOfType<Transform>())
                    {
                        if (tr == null || tr.gameObject == null || tr.parent != null) continue;
                        if (initialFxIds.Contains(tr.gameObject.GetInstanceID())) continue;
                        if (tr.name.Contains(fxTargetName) || tr.name.Contains("Gordo"))
                        {
                            if (!checkedLate)
                            {
                                liveFxCount++;
                                liveFxPs += tr.GetComponentsInChildren<ParticleSystem>(true).Length;
                                Debug.Log("[G41] GUEST_LIVE_FX name=" + tr.name + " ps=" + tr.GetComponentsInChildren<ParticleSystem>(true).Length);
                            }
                            else
                            {
                                lateFxCount++;
                                Debug.Log("[G41] GUEST_LATE_FX name=" + tr.name);
                            }
                            initialFxIds.Add(tr.gameObject.GetInstanceID());
                        }
                    }

                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph == "LATE_CHECK") checkedLate = true;
                    }
                    yield return null;
                }

                // Case 3: Replay State=255 after live Gordo already burst -> must spawn 0 extra FX
                int fxBeforeReplay = liveFxCount + lateFxCount;
                if (strainFrames.Count > 0) test.ReceiveDoor(strainFrames[0]);
                yield return new WaitForSeconds(0.25f);
                int extraReplayFx = 0;
                foreach (var tr in UnityEngine.Object.FindObjectsOfType<Transform>())
                {
                    if (tr == null || tr.gameObject == null || tr.parent != null) continue;
                    if (initialFxIds.Contains(tr.gameObject.GetInstanceID())) continue;
                    if (tr.name.Contains(fxTargetName)) extraReplayFx++;
                }

                VerifyG41(strainRx == 1, "guest received live State=255 exactly once (got " + strainRx + ")");
                VerifyG41(sawPlayingAlive, "guest kept Gordo visible during 2.0s swell/strain animation");
                VerifyG41(liveFxCount >= 1 && liveFxPs >= 1, "guest spawned real Gordo destroyFX with PS (cnt=" + liveFxCount + " ps=" + liveFxPs + ")");
                VerifyG41(liveModel.HasPopped() && !liveGo.activeSelf, "guest hid live Gordo after burst finished");
                VerifyG41(CountGiveRewardsCalls == 0, "guest NEVER executed GiveRewards (got " + CountGiveRewardsCalls + ")");
                VerifyG41(extraReplayFx == 0, "replay State=255 spawned 0 extra FX");
                VerifyG41(lateModel.HasPopped() && !lateGo.activeSelf && lateFxCount == 0,
                    "late GordoBurst=true hid immediately with 0 FX (lateFx=" + lateFxCount + ")");
                VerifyG41(doneFlag, "guest received G41Done");
            }

            hProbe.UnpatchAll("srmp.g41.probe");
            GuestVacuumActive = false;
            guestSession = null;
            active = null;
        }
    }
}
