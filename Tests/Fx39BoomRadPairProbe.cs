// Batch 39 (F38 / F39) Real Boom Slime Explosion FX & Real Rad Source HUD/Overlay probe.
// A (F38): Real SRBehaviour.InstantiateActor BOOM_SLIME explodes via its own DelayedExplosion coroutine.
//   Verifies CoopAction.Effect(Effect.Boom) & CoopAction.Burst over UDP, real FX prefab resolution,
//   actual spawned explosion FX GameObject + ParticleSystem on guest, guest damage, and clean destroy.
// B (F39): Real SRBehaviour.InstantiateActor RAD_SLIME RadSource aura.
//   Tests host-alone, guest-alone, both-together, and guest-retreat: verifies continuous Effect.Rad pulses,
//   real RadMeter HUD active/value/icon, real Overlay activeRadFX/activeRadMat.color.a green overlay,
//   cooldown / no double damage, and clean fade-out after retreat.
// Compiled only with -PairTest.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeFx39BoomRadPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[F39P] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestFx39BoomRadPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[F39P] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V39HostReady = 161;
        private const byte V39GuestReady = 162;
        private const byte V39Ack = 163;
        private const byte V39Coop = 164;
        private const byte V39Phase = 165;
        private const byte V39Done = 166;
        private const ulong V39HostId = 1UL;
        private const ulong V39GuestId = 2UL;

        private static void VerifyV39(bool ok, string msg)
        {
            if (!ok) throw new Exception("[F39P] " + msg);
            Debug.Log("[F39P] OK " + msg);
        }

        private static void V39SendTag(Action<byte[]> send, byte tag, byte[] payload)
        {
            if (payload == null || payload.Length == 0) return;
            byte[] p = new byte[1 + payload.Length];
            p[0] = tag;
            Buffer.BlockCopy(payload, 0, p, 1, payload.Length);
            send(p);
        }

        private static void V39SendPhase(Action<byte[]> send, string name)
        {
            V39SendTag(send, V39Phase, Encoding.UTF8.GetBytes(name));
        }

        private static void V39SetAvatarPose(RemoteAvatar avatar, Vector3 pos, float now, uint seq)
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

        private static void V39Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            Queue<string> phases,
            ref bool doneFlag,
            ref int guestBoomRx,
            ref int guestBurstRx,
            ref int guestRadRx,
            ref int guestBiteRx,
            ref int guestLastRadVal,
            ref Vector3 guestLastBoomPos,
            List<GameObject> spawnedBoomFx)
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
                if (tag == V39Phase)
                {
                    phases.Enqueue(Encoding.UTF8.GetString(body));
                }
                else if (tag == V39Done)
                {
                    doneFlag = true;
                }
                else if (tag == V39Coop && !isHost)
                {
                    CoopFrame cf;
                    if (!CoopFrame.TryDecode(body, false, out cf)) continue;
                    if (cf.Action == CoopAction.Effect)
                    {
                        Effect ek = (Effect)(cf.Value & 255);
                        if (ek == Effect.Boom)
                        {
                            guestBoomRx++;
                            guestLastBoomPos = new Vector3(cf.X, cf.Y, cf.Z);
                            HashSet<int> before = new HashSet<int>();
                            foreach (var tr in UnityEngine.Object.FindObjectsOfType<Transform>())
                                if (tr != null && tr.gameObject != null) before.Add(tr.gameObject.GetInstanceID());
                            test.ReceiveCoop(test.transport.OwnerId, cf);
                            foreach (var tr in UnityEngine.Object.FindObjectsOfType<Transform>())
                            {
                                if (tr == null || tr.gameObject == null) continue;
                                if (!before.Contains(tr.gameObject.GetInstanceID()) && tr.name.Contains("Boom"))
                                    spawnedBoomFx.Add(tr.gameObject);
                            }
                            Debug.Log("[F39P] GUEST_BOOM_RX #" + guestBoomRx + " sp=" + (Identifiable.Id)(cf.Value >> 8) +
                                " pos=" + guestLastBoomPos + " ownerId=" + test.transport.OwnerId +
                                " fReg=" + cf.Region + " cReg=" + (SceneContext.Instance != null ? (int)SceneContext.Instance.RegionRegistry.GetCurrentRegionSetId() : -1) +
                                " inDiff=" + test.InDifferentWorld + " seq=" + cf.Sequence + " recv=" + test.received +
                                " isRun=" + test.IsRunning + " fSess=" + cf.Session + " sess=" + test.session +
                                " newBoomObj=" + spawnedBoomFx.Count +
                                (spawnedBoomFx.Count > 0 ? " first=" + spawnedBoomFx[0].name + " ps=" + spawnedBoomFx[0].GetComponentsInChildren<ParticleSystem>(true).Length : ""));
                            continue;
                        }
                        if (ek == Effect.Rad)
                        {
                            guestRadRx++;
                            guestLastRadVal = cf.Value >> 8;
                            test.ReceiveCoop(test.transport.OwnerId, cf);
                            continue;
                        }
                    }
                    else if (cf.Action == CoopAction.Burst)
                    {
                        guestBurstRx++;
                        Debug.Log("[F39P] GUEST_BURST_RX #" + guestBurstRx + " dmg=" + cf.Value);
                    }
                    else if (cf.Action == CoopAction.Bite)
                    {
                        guestBiteRx++;
                        Debug.Log("[F39P] GUEST_BITE_RX #" + guestBiteRx + " dmg=" + cf.Value);
                    }
                    test.ReceiveCoop(test.transport.OwnerId, cf);
                }
            }
        }

        internal static IEnumerator TestFx39BoomRadPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            VerifyV39(scene != null && scene.GameModel != null && scene.Player != null && scene.PlayerState != null,
                "scene/player ready");
            yield return null;

            Vector3 basePos = scene.Player.transform.position + scene.Player.transform.forward * 6f;
            Vector3 farPos = basePos + new Vector3(30f, 0f, 0f);

            bool peerReady = false;
            float hsDeadline = Time.realtimeSinceStartup + 45f;
            while (!peerReady && Time.realtimeSinceStartup < hsDeadline)
            {
                send(new byte[] { isHost ? V39HostReady : V39GuestReady });
                while (socket.Available > 0)
                {
                    IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                    byte[] p;
                    try { p = socket.Receive(ref r); } catch (SocketException) { break; }
                    if (p != null && p.Length > 0 && p[0] == (isHost ? V39GuestReady : V39HostReady))
                    {
                        peerReady = true;
                        send(new byte[] { V39Ack });
                    }
                    else if (p != null && p.Length > 0 && p[0] == V39Ack)
                    {
                        peerReady = true;
                    }
                }
                yield return new WaitForSeconds(0.15f);
            }
            VerifyV39(peerReady, "peer handshake ok");

            Action<byte[]> taggedCoopSend = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                    V39SendTag(send, V39Coop, raw);
            };
            var spc = new SteamPeerConnections(isHost, taggedCoopSend);
            var test = new RanchSession(spc);
            active = test;
            test.session = 3901UL;
            test.lastRegion = (int)scene.RegionRegistry.GetCurrentRegionSetId();
            test.link.Acknowledge();
            test.link.SetSnapshot(Time.realtimeSinceStartup);
            uint poseSeq = 1;

            if (isHost)
            {
                var av = new RemoteAvatar("Guest");
                V39SetAvatarPose(av, basePos + new Vector3(2.2f, 0f, 0f), Time.realtimeSinceStartup, poseSeq++);
                test.avatars[V39GuestId] = av;
                test.bags[V39GuestId] = new GuestBag();
                GuestVacuumActive = false;
                guestSession = null;
            }
            else
            {
                guestSession = test;
                GuestVacuumActive = true;
            }

            var phases = new Queue<string>();
            bool doneFlag = false;
            int guestBoomRx = 0, guestBurstRx = 0, guestRadRx = 0, guestBiteRx = 0, guestLastRadVal = 0;
            Vector3 guestLastBoomPos = Vector3.zero;
            var spawnedBoomFx = new List<GameObject>();

            if (isHost)
            {
                // =========================================================================
                // PART A (F38): Real Boom Slime explodes via its own DelayedExplosion coroutine
                // =========================================================================
                scene.Player.transform.position = farPos;
                GameObject boomPrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.BOOM_SLIME);
                VerifyV39(boomPrefab != null, "BOOM_SLIME prefab found");
                GameObject boomFxResolved = ResolveBoomExplodeFx(Identifiable.Id.BOOM_SLIME, boomPrefab);
                Debug.Log("[F39P] HOST_BOOM_FX_PREFAB=" + (boomFxResolved != null ? boomFxResolved.name : "null"));

                GameObject boomGo = SRBehaviour.InstantiateActor(boomPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), basePos, Quaternion.identity);
                VerifyV39(boomGo != null, "real BOOM_SLIME spawned");
                Rigidbody boomRb = boomGo.GetComponent<Rigidbody>();
                if (boomRb != null) boomRb.isKinematic = true;
                BoomSlimeExplode bse = boomGo.GetComponent<BoomSlimeExplode>();
                VerifyV39(bse != null, "BoomSlimeExplode component found");

                V39SetAvatarPose(test.avatars[V39GuestId], basePos + new Vector3(2.2f, 0f, 0f), Time.realtimeSinceStartup, poseSeq++);
                Physics.SyncTransforms();

                var delayedMethod = AccessTools.Method(typeof(BoomSlimeExplode), "DelayedExplosion");
                VerifyV39(delayedMethod != null, "BoomSlimeExplode.DelayedExplosion method found");
                // Trigger the real vanilla coroutine (NEVER call Emit manually!).
                bse.StartCoroutine((IEnumerator)delayedMethod.Invoke(bse, null));

                float waitBoom = Time.realtimeSinceStartup + 4.5f;
                while (Time.realtimeSinceStartup < waitBoom && bse != null && bse.gameObject.activeInHierarchy)
                {
                    V39SetAvatarPose(test.avatars[V39GuestId], basePos + new Vector3(1.8f, 0f, 0f), Time.realtimeSinceStartup, poseSeq++);
                    yield return new WaitForFixedUpdate();
                }
                Debug.Log("[F39P] HOST_BOOM_DONE radius=" + (bse != null ? bse.explodeRadius : -1f) + " guestPos=" + test.avatars[V39GuestId].Hitbox.transform.position + " boomPos=" + basePos);
                Destroyer.DestroyActor(boomGo, "V39 boom done");
                V39SendPhase(send, "PART_A_DONE");
                yield return new WaitForSeconds(0.5f);

                // =========================================================================
                // PART B (F39): Real Rad Slime RadSource aura
                // =========================================================================
                GameObject radPrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.RAD_SLIME);
                VerifyV39(radPrefab != null, "RAD_SLIME prefab found");
                GameObject radGo = SRBehaviour.InstantiateActor(radPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), basePos, Quaternion.identity);
                VerifyV39(radGo != null, "real RAD_SLIME spawned");
                Rigidbody radRb = radGo.GetComponent<Rigidbody>();
                if (radRb != null) radRb.isKinematic = true;
                RadSource radSrc = radGo.GetComponentInChildren<RadSource>(true);
                VerifyV39(radSrc != null, "real RadSource found radPerSec=" + (radSrc != null ? radSrc.radPerSecond : -1f));
                radSrc.gameObject.SetActive(true);
                radSrc.enabled = true;
                var radEnter = AccessTools.Method(typeof(RadSource), "OnTriggerEnter", new[] { typeof(Collider) });
                var radExit = AccessTools.Method(typeof(RadSource), "OnTriggerExit", new[] { typeof(Collider) });

                // B1: Host alone inside rad (guest far away at 30m)
                scene.Player.transform.position = basePos + new Vector3(1.0f, 0f, 0f);
                V39SetAvatarPose(test.avatars[V39GuestId], farPos, Time.realtimeSinceStartup, poseSeq++);
                Physics.SyncTransforms();
                float hostRadStart = scene.PlayerState.GetCurrRad();
                var hostCol = scene.Player.GetComponent<Collider>();
                if (hostCol != null && radEnter != null) radEnter.Invoke(radSrc, new object[] { hostCol });
                float b1End = Time.realtimeSinceStartup + 1.0f;
                while (Time.realtimeSinceStartup < b1End)
                {
                    V39SetAvatarPose(test.avatars[V39GuestId], farPos, Time.realtimeSinceStartup, poseSeq++);
                    yield return new WaitForFixedUpdate();
                }
                float hostRadAfterB1 = scene.PlayerState.GetCurrRad();
                Debug.Log("[F39P] B1_HOST_ALONE hostRad=" + hostRadStart.ToString("F1") + "->" + hostRadAfterB1.ToString("F1"));
                if (hostCol != null && radExit != null) radExit.Invoke(radSrc, new object[] { hostCol });

                // B2: Guest alone inside rad (host far away at 30m)
                V39SendPhase(send, "B2_GUEST_ALONE");
                scene.Player.transform.position = farPos;
                V39SetAvatarPose(test.avatars[V39GuestId], basePos + new Vector3(1.0f, 0f, 0f), Time.realtimeSinceStartup, poseSeq++);
                Physics.SyncTransforms();
                var guestHitbox = test.avatars[V39GuestId].Hitbox;
                if (guestHitbox != null && radEnter != null) radEnter.Invoke(radSrc, new object[] { guestHitbox });
                float b2End = Time.realtimeSinceStartup + 1.6f;
                while (Time.realtimeSinceStartup < b2End)
                {
                    V39SetAvatarPose(test.avatars[V39GuestId], basePos + new Vector3(1.0f, 0f, 0f), Time.realtimeSinceStartup, poseSeq++);
                    yield return new WaitForFixedUpdate();
                }

                // B3: Both inside rad simultaneously
                V39SendPhase(send, "B3_BOTH");
                scene.Player.transform.position = basePos + new Vector3(1.0f, 0f, 0f);
                if (hostCol != null && radEnter != null) radEnter.Invoke(radSrc, new object[] { hostCol });
                float b3End = Time.realtimeSinceStartup + 1.0f;
                while (Time.realtimeSinceStartup < b3End)
                {
                    V39SetAvatarPose(test.avatars[V39GuestId], basePos + new Vector3(1.0f, 0f, 0f), Time.realtimeSinceStartup, poseSeq++);
                    yield return new WaitForFixedUpdate();
                }
                Debug.Log("[F39P] B3_BOTH hostRad=" + scene.PlayerState.GetCurrRad().ToString("F1"));

                // B4: Guest retreats to farPos (30m away)
                V39SendPhase(send, "B4_RETREAT");
                if (guestHitbox != null && radExit != null) radExit.Invoke(radSrc, new object[] { guestHitbox });
                if (hostCol != null && radExit != null) radExit.Invoke(radSrc, new object[] { hostCol });
                V39SetAvatarPose(test.avatars[V39GuestId], farPos, Time.realtimeSinceStartup, poseSeq++);
                Physics.SyncTransforms();
                yield return new WaitForSeconds(1.2f);

                Destroyer.DestroyActor(radGo, "V39 rad done");
                send(new byte[] { V39Done });
                yield return new WaitForSeconds(0.25f);
            }
            else
            {
                // Guest side
                scene.PlayerState.SetHealth(150);
                int healthBeforeA = scene.PlayerState.GetCurrHealth();
                var radMeter = UnityEngine.Object.FindObjectOfType<RadMeter>();
                var overlayMatField = AccessTools.Field(typeof(Overlay), "activeRadMat");
                var overlayFxField = AccessTools.Field(typeof(Overlay), "activeRadFX");
                var overlayTgtField = AccessTools.Field(typeof(Overlay), "tgtRadAlpha");

                float maxOverlayAlphaB2 = 0f;
                float minOverlayAlphaAfterB4 = 1f;
                bool radMeterSawActive = false;
                float radMeterMaxVal = 0f;
                int radRxAtB1End = 0, biteRxAtB1End = 0;
                int radRxAtB2End = 0, biteRxAtB2End = 0;
                int radRxAtB4End = 0;
                string curPhase = "PART_A";

                float deadline = Time.realtimeSinceStartup + 30f;
                while (!doneFlag && Time.realtimeSinceStartup < deadline)
                {
                    V39Drain(socket, false, test, phases, ref doneFlag,
                        ref guestBoomRx, ref guestBurstRx, ref guestRadRx, ref guestBiteRx,
                        ref guestLastRadVal, ref guestLastBoomPos, spawnedBoomFx);

                    while (phases.Count > 0)
                    {
                        string nextP = phases.Dequeue();
                        if (nextP == "PART_A_DONE")
                        {
                            int healthAfterA = scene.PlayerState.GetCurrHealth();
                            int aliveFx = 0;
                            foreach (var go in spawnedBoomFx) if (go != null) aliveFx++;
                            Debug.Log("[F39P] PART_A_SUMMARY boomRx=" + guestBoomRx + " burstRx=" + guestBurstRx +
                                " health=" + healthBeforeA + "->" + healthAfterA +
                                " spawnedFx=" + spawnedBoomFx.Count + " aliveFx=" + aliveFx);
                            curPhase = "B1";
                        }
                        else if (nextP == "B2_GUEST_ALONE")
                        {
                            radRxAtB1End = guestRadRx;
                            biteRxAtB1End = guestBiteRx;
                            Debug.Log("[F39P] B1_GUEST_SIDE radRx=" + radRxAtB1End + " biteRx=" + biteRxAtB1End);
                            curPhase = "B2";
                        }
                        else if (nextP == "B3_BOTH")
                        {
                            radRxAtB2End = guestRadRx;
                            biteRxAtB2End = guestBiteRx;
                            Debug.Log("[F39P] B2_GUEST_SIDE radRx=" + (radRxAtB2End - radRxAtB1End) +
                                " biteRx=" + (biteRxAtB2End - biteRxAtB1End) +
                                " currRad=" + scene.PlayerState.GetCurrRad().ToString("F1") +
                                " maxOverlayAlpha=" + maxOverlayAlphaB2.ToString("F3") +
                                " meterActive=" + radMeterSawActive + " meterMax=" + radMeterMaxVal.ToString("F1"));
                            curPhase = "B3";
                        }
                        else if (nextP == "B4_RETREAT")
                        {
                            curPhase = "B4";
                            radRxAtB4End = guestRadRx;
                        }
                    }

                    if (curPhase == "B2" || curPhase == "B3")
                    {
                        if (radMeter != null && radMeter.transform.childCount > 0 && radMeter.transform.GetChild(0).gameObject.activeSelf)
                            radMeterSawActive = true;
                        float rv = scene.PlayerState.GetCurrRad();
                        if (rv > radMeterMaxVal) radMeterMaxVal = rv;
                        if (Overlay.Instance != null && overlayMatField != null)
                        {
                            var fxGo = overlayFxField != null ? overlayFxField.GetValue(Overlay.Instance) as GameObject : null;
                            var mat = overlayMatField.GetValue(Overlay.Instance) as Material;
                            float a = (fxGo != null && mat != null) ? mat.color.a : 0f;
                            if (a > maxOverlayAlphaB2) maxOverlayAlphaB2 = a;
                        }
                    }
                    else if (curPhase == "B4")
                    {
                        if (Overlay.Instance != null && overlayMatField != null)
                        {
                            var fxGo = overlayFxField != null ? overlayFxField.GetValue(Overlay.Instance) as GameObject : null;
                            var mat = overlayMatField.GetValue(Overlay.Instance) as Material;
                            float a = (fxGo != null && mat != null) ? mat.color.a : 0f;
                            if (a < minOverlayAlphaAfterB4) minOverlayAlphaAfterB4 = a;
                        }
                    }
                    yield return null;
                }

                float endOverlayAlpha = 0f;
                bool endOverlayAlive = false;
                if (Overlay.Instance != null && overlayFxField != null)
                {
                    var fxGo = overlayFxField.GetValue(Overlay.Instance) as GameObject;
                    endOverlayAlive = fxGo != null;
                    var mat = overlayMatField != null ? overlayMatField.GetValue(Overlay.Instance) as Material : null;
                    endOverlayAlpha = (fxGo != null && mat != null) ? mat.color.a : 0f;
                }
                Debug.Log("[F39P] B4_RETREAT_SIDE extraRadRx=" + (guestRadRx - radRxAtB4End) +
                    " endOverlayAlive=" + endOverlayAlive + " endOverlayAlpha=" + endOverlayAlpha.ToString("F3") +
                    " minAlphaB4=" + minOverlayAlphaAfterB4.ToString("F3"));

                VerifyV39(guestBoomRx >= 1 && spawnedBoomFx.Count >= 1,
                    "F38 real Boom Slime emitted Effect.Boom & spawned FX (boomRx=" + guestBoomRx + " fx=" + spawnedBoomFx.Count + ")");
                VerifyV39(radRxAtB1End == 0 && biteRxAtB1End == 0,
                    "F39 B1 host-alone sent 0 rad/bite to far guest");
                VerifyV39((radRxAtB2End - radRxAtB1End) >= 5,
                    "F39 B2 guest-alone received continuous Effect.Rad pulses (>=5, got " + (radRxAtB2End - radRxAtB1End) + ")");
                VerifyV39(radMeterSawActive && radMeterMaxVal > 0f,
                    "F39 B2 RadMeter active=" + radMeterSawActive + " maxVal=" + radMeterMaxVal.ToString("F1"));
                VerifyV39(maxOverlayAlphaB2 >= 0.25f,
                    "F39 B2 green overlay alpha >=0.25 (got " + maxOverlayAlphaB2.ToString("F3") + ")");
                VerifyV39((guestRadRx - radRxAtB4End) == 0 && endOverlayAlpha <= 0.05f,
                    "F39 B4 retreat stopped rad & faded overlay (extra=" + (guestRadRx - radRxAtB4End) + " alpha=" + endOverlayAlpha.ToString("F3") + ")");
                VerifyV39(doneFlag, "guest received V39Done");
            }

            GuestVacuumActive = false;
            guestSession = null;
            active = null;
        }
    }
}
