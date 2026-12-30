// Batch 40 (F36 / F37) Tarr combat music & Tarr mirror FX/animations dual-process probe.
// F36: Real AdjustMusicOnSlimesNearby & MusicDirector.SetTarrMode hook counts + tarrMode state across:
//   1. same region far away (host off, guest off)
//   2. guest-only encounter (guest on, host off)
//   3. host-only encounter (host on, guest off)
//   4. both near Tarr (host on, guest on)
//   5. last Tarr dies / removed (both off)
// F37: Real guest mirror FX spawns and order:
//   - Effect.Transform (FX object + ParticleSystem)
//   - Effect.TarrWater (real host TarrSterilizeOnWater.AddLiquid -> guest splash FX + flash/hit)
//   - Effect.TarrDissipate (real host DestroyAfterTime -> guest dissipate FX + PS)
// Compiled only with -PairTest.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeTarr40MusicFxPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[T40] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestTarr40MusicFxPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[T40] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte T40HostReady = 171;
        private const byte T40GuestReady = 172;
        private const byte T40Ack = 173;
        private const byte T40Coop = 174;
        private const byte T40Entity = 175;
        private const byte T40Phase = 176;
        private const byte T40Done = 177;
        private const ulong T40GuestId = 2UL;

        private static void VerifyT40(bool ok, string msg)
        {
            if (!ok) throw new Exception("[T40] " + msg);
            Debug.Log("[T40] OK " + msg);
        }

        private static void T40SendTag(Action<byte[]> send, byte tag, byte[] payload)
        {
            if (payload == null || payload.Length == 0) return;
            byte[] p = new byte[1 + payload.Length];
            p[0] = tag;
            Buffer.BlockCopy(payload, 0, p, 1, payload.Length);
            send(p);
        }

        private static void T40SendPhase(Action<byte[]> send, string name)
        {
            T40SendTag(send, T40Phase, Encoding.UTF8.GetBytes(name));
        }

        private static void T40SetAvatarPose(RemoteAvatar avatar, Vector3 pos, float now, uint seq)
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

        private static bool T40GetTarrMode(AdjustMusicOnSlimesNearby adj)
        {
            if (adj == null) return false;
            var f = AccessTools.Field(typeof(AdjustMusicOnSlimesNearby), "tarrMode");
            return f != null && (bool)f.GetValue(adj);
        }

        private static IEnumerator T40NaturalRethink(AdjustMusicOnSlimesNearby adj)
        {
            if (adj == null) yield break;
            var rf = AccessTools.Field(typeof(AdjustMusicOnSlimesNearby), "rethinkTime");
            if (rf != null) rf.SetValue(adj, 0f);
            yield return null;
            yield return null;
            if (rf != null) rf.SetValue(adj, 0f);
            yield return null;
        }

        private static List<string> T40DiffNewFx(HashSet<int> before, out int totalPs)
        {
            var names = new List<string>();
            totalPs = 0;
            foreach (var tr in UnityEngine.Object.FindObjectsOfType<Transform>())
            {
                if (tr == null || tr.gameObject == null) continue;
                if (tr.parent != null) continue;
                if (!before.Contains(tr.gameObject.GetInstanceID()))
                {
                    names.Add(tr.name);
                    totalPs += tr.GetComponentsInChildren<ParticleSystem>(true).Length;
                }
            }
            return names;
        }

        private static void T40Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            SceneContext scene,
            Queue<string> phases,
            ref bool doneFlag,
            List<string> fxOrder,
            ref int waterFxObj, ref int waterFxPs,
            ref int dissipateFxObj, ref int dissipateFxPs,
            ref int transformFxObj, ref int transformFxPs)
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
                if (tag == T40Phase)
                {
                    phases.Enqueue(Encoding.UTF8.GetString(body));
                }
                else if (tag == T40Done)
                {
                    doneFlag = true;
                }
                else if (tag == T40Entity && !isHost)
                {
                    EntityFrame ef;
                    if (EntityFrame.TryDecode(body, out ef))
                        test.entities.Receive(ef, scene);
                }
                else if (tag == T40Coop && !isHost)
                {
                    CoopFrame cf;
                    if (!CoopFrame.TryDecode(body, false, out cf)) continue;
                    if (cf.Action == CoopAction.Effect)
                    {
                        Effect ek = (Effect)(cf.Value & 255);
                        if (ek == Effect.TarrWater || ek == Effect.TarrDissipate || ek == Effect.Transform)
                        {
                            var before = new HashSet<int>();
                            foreach (var tr in UnityEngine.Object.FindObjectsOfType<Transform>())
                                if (tr != null && tr.gameObject != null && tr.parent == null)
                                    before.Add(tr.gameObject.GetInstanceID());
                            bool preSter = false, preMat = false;
                            float preFlash = 0f;
                            if (ek == Effect.TarrWater)
                                test.entities.GetTarrVisualState(cf.Actor, out preSter, out preFlash, out preMat);
                            test.ReceiveCoop(test.transport.OwnerId, cf);
                            if (ek == Effect.TarrWater)
                            {
                                bool postSter = false, postMat = false;
                                float postFlash = 0f;
                                bool foundM = test.entities.GetTarrVisualState(cf.Actor, out postSter, out postFlash, out postMat);
                                Debug.Log("[T40] GUEST_TARR_VISUAL actor=" + cf.Actor + " found=" + foundM +
                                    " ster=" + preSter + "->" + postSter +
                                    " flash=" + preFlash.ToString("F2") + "->" + postFlash.ToString("F2") +
                                    " mat=" + postMat + " rinfo=[" + test.entities.DescribeTarrRenderers(cf.Actor) + "]");
                                VerifyT40(foundM && postSter && postFlash >= 0.99f && postMat,
                                    "F37 TarrWater applied sterile ramp & _HitFlash=1.0 on real mirror");
                            }
                            int psCount;
                            var created = T40DiffNewFx(before, out psCount);
                            fxOrder.Add(ek.ToString() + "(obj=" + created.Count + ",ps=" + psCount + ")");
                            if (ek == Effect.TarrWater) { waterFxObj += created.Count; waterFxPs += psCount; }
                            if (ek == Effect.TarrDissipate) { dissipateFxObj += created.Count; dissipateFxPs += psCount; }
                            if (ek == Effect.Transform) { transformFxObj += created.Count; transformFxPs += psCount; }
                            Debug.Log("[T40] GUEST_FX " + ek + " created=[" + string.Join(",", created.ToArray()) + "] ps=" + psCount);
                            continue;
                        }
                    }
                    test.ReceiveCoop(test.transport.OwnerId, cf);
                }
            }
        }

        internal static IEnumerator TestTarr40MusicFxPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            VerifyT40(scene != null && scene.GameModel != null && scene.Player != null, "scene/player ready");
            yield return null;

            AdjustMusicOnSlimesNearby adj = scene.Player.GetComponent<AdjustMusicOnSlimesNearby>();
            if (adj == null) adj = UnityEngine.Object.FindObjectOfType<AdjustMusicOnSlimesNearby>();
            VerifyT40(adj != null, "AdjustMusicOnSlimesNearby found");

            Vector3 origin = scene.Player.transform.position;
            Vector3 hostFarPos = origin + new Vector3(0f, 0f, 0f);
            Vector3 guestSpot = origin + new Vector3(60f, 0f, 0f);
            Vector3 tarrNearGuest = guestSpot + new Vector3(5f, 0f, 0f);
            Vector3 tarrNearHost = hostFarPos + new Vector3(5f, 0f, 0f);

            bool peerReady = false;
            float hsDeadline = Time.realtimeSinceStartup + 45f;
            while (!peerReady && Time.realtimeSinceStartup < hsDeadline)
            {
                send(new byte[] { isHost ? T40HostReady : T40GuestReady });
                while (socket.Available > 0)
                {
                    IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                    byte[] p;
                    try { p = socket.Receive(ref r); } catch (SocketException) { break; }
                    if (p != null && p.Length > 0 && p[0] == (isHost ? T40GuestReady : T40HostReady))
                    {
                        peerReady = true;
                        send(new byte[] { T40Ack });
                    }
                    else if (p != null && p.Length > 0 && p[0] == T40Ack)
                    {
                        peerReady = true;
                    }
                }
                yield return new WaitForSeconds(0.15f);
            }
            VerifyT40(peerReady, "peer handshake ok");

            Action<byte[]> taggedCoopSend = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                    T40SendTag(send, T40Coop, raw);
            };
            Action<byte[]> taggedEntitySend = delegate(byte[] raw)
            {
                T40SendTag(send, T40Entity, raw);
            };
            var spc = new SteamPeerConnections(isHost, taggedCoopSend);
            var test = new RanchSession(spc);
            active = test;
            test.session = 4001UL;
            test.lastRegion = (int)scene.RegionRegistry.GetCurrentRegionSetId();
            test.link.Acknowledge();
            test.link.SetSnapshot(Time.realtimeSinceStartup);
            uint poseSeq = 1;

            if (isHost)
            {
                var av = new RemoteAvatar("Guest");
                T40SetAvatarPose(av, guestSpot, Time.realtimeSinceStartup, poseSeq++);
                test.avatars[T40GuestId] = av;
                test.bags[T40GuestId] = new GuestBag();
                GuestVacuumActive = false;
                guestSession = null;
            }
            else
            {
                guestSession = test;
                GuestVacuumActive = true;
                EntityMirrors.ForceVisualInTest = true;
            }

            var phases = new Queue<string>();
            bool doneFlag = false;
            var fxOrder = new List<string>();
            int waterFxObj = 0, waterFxPs = 0, dissipateFxObj = 0, dissipateFxPs = 0, transformFxObj = 0, transformFxPs = 0;

            if (isHost)
            {
                // Spawn real TARR_SLIME far from both (at origin + (35,0,35))
                GameObject tarrPrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.TARR_SLIME);
                VerifyT40(tarrPrefab != null, "TARR_SLIME prefab found");
                var datPrefab = tarrPrefab.GetComponent<DestroyAfterTime>();
                Debug.Log("[T40] TARR_PREFAB destroyFX=" + (datPrefab != null && datPrefab.destroyFX != null ? datPrefab.destroyFX.name : "null"));

                Vector3 farTarrPos = origin + new Vector3(30f, 0f, 45f);
                GameObject tarrGo = SRBehaviour.InstantiateActor(tarrPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), farTarrPos, Quaternion.identity);
                VerifyT40(tarrGo != null, "real TARR_SLIME spawned");
                Rigidbody tarrRb = tarrGo.GetComponent<Rigidbody>();
                if (tarrRb != null) tarrRb.isKinematic = true;

                // S1: Same region far away
                scene.Player.transform.position = hostFarPos;
                T40SetAvatarPose(test.avatars[T40GuestId], guestSpot, Time.realtimeSinceStartup, poseSeq++);
                tarrGo.transform.position = farTarrPos;
                test.entities.BuildSnapshot(scene, test.session, T40GuestId, guestSpot, taggedEntitySend, true, test.avatars[T40GuestId]);
                yield return new WaitForSeconds(0.25f);
                yield return T40NaturalRethink(adj);
                bool hS1 = T40GetTarrMode(adj);
                var setTarrList = new List<string>();
                int sphereCount = 0;
                var tbsArrField = AccessTools.Field(typeof(TarrBoundingSphere), "tarrBoundingSpheres");
                var tbsCntField = AccessTools.Field(typeof(TarrBoundingSphere), "tarrBoundingSphereCount");
                var allTbs = UnityEngine.Object.FindObjectsOfType<TarrBoundingSphere>();
                sphereCount = tbsCntField != null ? (int)tbsCntField.GetValue(null) : -1;
                Debug.Log("[T40] HOST S1_FAR cullTarrMode=" + hS1 + " realDist=" +
                    Vector3.Distance(adj.transform.position, tarrGo.transform.position).ToString("F1") +
                    " allTbs=" + allTbs.Length + " sphereCnt=" + sphereCount +
                    " adjPos=" + adj.transform.position + " tarrPos=" + tarrGo.transform.position);
                T40SendPhase(send, "S1_CHECK");
                yield return new WaitForSeconds(0.4f);

                // S2: Only guest near Tarr (host 60m away!)
                tarrGo.transform.position = tarrNearGuest;
                test.entities.BuildSnapshot(scene, test.session, T40GuestId, guestSpot, taggedEntitySend, true, test.avatars[T40GuestId]);
                yield return new WaitForSeconds(0.25f);
                yield return T40NaturalRethink(adj);
                bool hS2 = T40GetTarrMode(adj);
                Debug.Log("[T40] HOST S2_GUEST_ONLY cullTarrMode=" + hS2 + " realDist=" +
                    Vector3.Distance(adj.transform.position, tarrGo.transform.position).ToString("F1"));
                T40SendPhase(send, "S2_CHECK");
                yield return new WaitForSeconds(0.5f);

                // S3: Only host near Tarr (guest 60m away!)
                tarrGo.transform.position = tarrNearHost;
                test.entities.BuildSnapshot(scene, test.session, T40GuestId, guestSpot, taggedEntitySend, true, test.avatars[T40GuestId]);
                yield return new WaitForSeconds(0.25f);
                yield return T40NaturalRethink(adj);
                bool hS3 = T40GetTarrMode(adj);
                Debug.Log("[T40] HOST S3_HOST_ONLY cullTarrMode=" + hS3 + " realDist=" +
                    Vector3.Distance(adj.transform.position, tarrGo.transform.position).ToString("F1"));
                T40SendPhase(send, "S3_CHECK");
                yield return new WaitForSeconds(0.5f);

                // S4: Both near Tarr
                T40SetAvatarPose(test.avatars[T40GuestId], tarrNearHost + new Vector3(3f, 0f, 0f), Time.realtimeSinceStartup, poseSeq++);
                test.entities.BuildSnapshot(scene, test.session, T40GuestId, tarrNearHost, taggedEntitySend, true, test.avatars[T40GuestId]);
                yield return new WaitForSeconds(0.25f);
                yield return T40NaturalRethink(adj);
                bool hS4 = T40GetTarrMode(adj);
                Debug.Log("[T40] HOST S4_BOTH cullTarrMode=" + hS4 + " realDist=" +
                    Vector3.Distance(adj.transform.position, tarrGo.transform.position).ToString("F1"));
                T40SendPhase(send, "S4_CHECK");
                yield return new WaitForSeconds(0.5f);

                // F37: Real TarrWater hit + decay window (0.65s @ 2.0/s) + 2 more hits + real TarrDissipate!
                var sterilize = tarrGo.GetComponent<TarrSterilizeOnWater>();
                if (sterilize != null) sterilize.AddLiquid(Identifiable.Id.WATER_LIQUID, 1f);
                yield return new WaitForSeconds(0.65f);

                // Also kill via real TarrSterilizeOnWater water hits (3 hits) OR DestroyAfterTime.RegistryUpdate.
                var dat = tarrGo.GetComponent<DestroyAfterTime>();
                if (dat != null)
                {
                    var dtField = AccessTools.Field(typeof(DestroyAfterTime), "deathTime");
                    if (sterilize != null)
                    {
                        sterilize.AddLiquid(Identifiable.Id.WATER_LIQUID, 1f);
                        sterilize.AddLiquid(Identifiable.Id.WATER_LIQUID, 1f);
                    }
                    // Use WorldTime() - 1.0 (NOT 0.0) so vanilla doesn't take the >3600s skippedFX branch.
                    double deathAt = scene.TimeDirector != null ? scene.TimeDirector.WorldTime() - 1.0 : 0.0;
                    if (dtField != null) dtField.SetValue(dat, deathAt);
                    var regUpd = AccessTools.Method(typeof(DestroyAfterTime), "RegistryUpdate");
                    if (regUpd != null) regUpd.Invoke(dat, null);
                }
                yield return new WaitForSeconds(0.8f);
                // S5: Last Tarr destroyed/gone
                if (tarrGo != null) Destroyer.DestroyActor(tarrGo, "T40 cleanup");
                test.entities.BuildSnapshot(scene, test.session, T40GuestId, tarrNearHost, taggedEntitySend, true, test.avatars[T40GuestId]);
                yield return new WaitForSeconds(0.3f);
                yield return T40NaturalRethink(adj);
                bool hS5 = T40GetTarrMode(adj);
                Debug.Log("[T40] HOST S5_AFTER_DEATH tarrMode=" + hS5);
                T40SendPhase(send, "S5_CHECK");
                yield return new WaitForSeconds(0.4f);

                VerifyT40(!hS1, "host S1 far == False");
                VerifyT40(!hS2, "host S2 guest-only == False");
                VerifyT40(hS3, "host S3 host-only == True");
                VerifyT40(hS4, "host S4 both == True");
                VerifyT40(!hS5, "host S5 after last Tarr dies == False");

                send(new byte[] { T40Done });
                yield return new WaitForSeconds(0.25f);
            }
            else
            {
                bool gS1 = false, gS2 = false, gS3 = false, gS4 = false, gS5 = false;
                float deadline = Time.realtimeSinceStartup + 25f;
                while (!doneFlag && Time.realtimeSinceStartup < deadline)
                {
                    T40Drain(socket, false, test, scene, phases, ref doneFlag, fxOrder,
                        ref waterFxObj, ref waterFxPs, ref dissipateFxObj, ref dissipateFxPs,
                        ref transformFxObj, ref transformFxPs);
                    test.entities.Tick(scene);
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph == "S1_CHECK")
                        {
                            scene.Player.transform.position = guestSpot;
                            yield return T40NaturalRethink(adj);
                            gS1 = T40GetTarrMode(adj);
                            Debug.Log("[T40] GUEST S1_FAR tarrMode=" + gS1);
                        }
                        else if (ph == "S2_CHECK")
                        {
                            scene.Player.transform.position = guestSpot;
                            yield return T40NaturalRethink(adj);
                            gS2 = T40GetTarrMode(adj);
                            Debug.Log("[T40] GUEST S2_GUEST_ONLY tarrMode=" + gS2);
                        }
                        else if (ph == "S3_CHECK")
                        {
                            scene.Player.transform.position = guestSpot;
                            yield return T40NaturalRethink(adj);
                            gS3 = T40GetTarrMode(adj);
                            Debug.Log("[T40] GUEST S3_HOST_ONLY tarrMode=" + gS3);
                        }
                        else if (ph == "S4_CHECK")
                        {
                            scene.Player.transform.position = tarrNearHost + new Vector3(3f, 0f, 0f);
                            yield return T40NaturalRethink(adj);
                            gS4 = T40GetTarrMode(adj);
                            Debug.Log("[T40] GUEST S4_BOTH tarrMode=" + gS4);
                        }
                        else if (ph == "S5_CHECK")
                        {
                            yield return T40NaturalRethink(adj);
                            gS5 = T40GetTarrMode(adj);
                            Debug.Log("[T40] GUEST S5_AFTER_DEATH tarrMode=" + gS5);
                        }
                    }
                    yield return null;
                }

                Debug.Log("[T40] GUEST_FX_ORDER=[" + string.Join(" -> ", fxOrder.ToArray()) + "]");
                Debug.Log("[T40] GUEST_FX_COUNTS water=(" + waterFxObj + "," + waterFxPs + ") dissipate=(" + dissipateFxObj + "," + dissipateFxPs + ")");
                VerifyT40(!gS1, "guest S1 far == False");
                VerifyT40(gS2, "guest S2 guest-only == True");
                VerifyT40(!gS3, "guest S3 host-only == False");
                VerifyT40(gS4, "guest S4 both == True");
                VerifyT40(!gS5, "guest S5 after last Tarr dies == False");
                VerifyT40(waterFxObj >= 1 && waterFxPs >= 1, "F37 TarrWater spawned splash FX with PS");
                VerifyT40(dissipateFxObj >= 1 && dissipateFxPs >= 1, "F37 TarrDissipate spawned FX with PS");
                VerifyT40(doneFlag, "guest received T40Done");
            }

            EntityMirrors.ForceVisualInTest = false;
            GuestVacuumActive = false;
            guestSession = null;
            active = null;
        }
    }
}
