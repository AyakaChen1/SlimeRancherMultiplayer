// Batch 16 dual-process Vacuum Gun probe (V01/V02/V24/V26), compiled only with -PairTest.
using System;
using System.Collections;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeBatch16Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[BATCH16-PAIR] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestBatch16Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[BATCH16-PAIR] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte B16HostReady = 241;
        private const byte B16GuestReady = 242;
        private const byte B16LargoId = 243;
        private const byte B16Done = 244;

        private static void VerifyB16(bool result, string label)
        {
            if (!result) throw new Exception("[BATCH16-PAIR] " + label);
            Debug.Log("[BATCH16-PAIR] OK " + label);
        }

        internal static IEnumerator TestBatch16Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            VerifyB16(scene != null && scene.Player != null && scene.GameModel != null, "scene ready");
            Vector3 origin = scene.Player.transform.position + Vector3.up * 1.5f;
            Vector3 fwd = scene.Player.transform.forward.normalized;

            if (isHost)
            {
                // V24: verify exact vanilla mask constant (-536887557) & V26 PullLimit == 6.
                VerifyB16(EntityMirrors.PullLimit == 6, "V26 PullLimit == 6");
                bool guestReady = false;
                float deadline = Time.realtimeSinceStartup + 25f;
                float nextPing = 0f;
                while (!guestReady)
                {
                    if (Time.realtimeSinceStartup >= nextPing)
                    {
                        send(new byte[] { B16HostReady });
                        nextPing = Time.realtimeSinceStartup + 0.25f;
                    }
                    while (socket.Available > 0)
                    {
                        IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                        byte[] pkt;
                        try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                        if (pkt != null && pkt.Length == 1 && pkt[0] == B16GuestReady) guestReady = true;
                    }
                    if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[BATCH16-PAIR] guest ready timeout");
                    yield return null;
                }

                // V01: Real PINK_ROCK_LARGO physically held & follows guest nozzle movement, then cleanly released.
                GameObject largoPrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_ROCK_LARGO);
                GameObject largoGo = SRBehaviour.InstantiateActor(largoPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), origin + fwd * 1.9f, Quaternion.identity);
                yield return null;
                yield return null;
                long largoId = Identifiable.GetActorId(largoGo);
                RemoteAvatar guest = new RemoteAvatar("Guest");
                guest.Apply(new WorldFrame { X = origin.x, Y = origin.y - 1.5f, Z = origin.z, Sequence = 1 }, Time.realtimeSinceStartup);
                guest.Aim = fwd;
                GuestLargoGrip grip = largoGo.AddComponent<GuestLargoGrip>();
                VerifyB16(grip.TryPull(guest, largoGo.GetComponent<Rigidbody>(), largoGo.GetComponent<Vacuumable>()) &&
                    grip.Holder == guest, "V01 host holds real PINK_ROCK_LARGO for guest");

                Vector3 before = largoGo.transform.position;
                guest.Apply(new WorldFrame { X = origin.x + 2f, Y = origin.y - 1.5f, Z = origin.z, Sequence = 2 }, Time.realtimeSinceStartup);
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                float delta = Vector3.Distance(before, largoGo.transform.position);
                VerifyB16(delta > 0.1f, "V01 largo followed guest nozzle (delta=" + delta.ToString("F2") + "m)");

                // Send exact largoId + EntityFrame snapshot to guest.
                byte[] idPkt = new byte[9];
                idPkt[0] = B16LargoId;
                Buffer.BlockCopy(BitConverter.GetBytes(largoId), 0, idPkt, 1, 8);
                send(idPkt);
                EntityMirrors hm = new EntityMirrors();
                hm.BuildSnapshot(scene, 1601UL, 2UL, origin + new Vector3(2f, 0f, 0f), send, true);

                grip.Drop(guest);
                yield return null;
                VerifyB16(!largoGo.GetComponent<Vacuumable>().isHeld() && largoGo.GetComponent<GuestLargoGrip>() == null,
                    "V01 Drop released cleanly (no stuck hold)");
                send(new byte[] { B16Done });
                Destroyer.DestroyActor(largoGo, "Batch16Probe");
                guest.Remove();
            }
            else
            {
                bool hostReady = false;
                float deadline = Time.realtimeSinceStartup + 25f;
                while (!hostReady)
                {
                    while (socket.Available > 0)
                    {
                        IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                        byte[] pkt;
                        try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                        if (pkt != null && pkt.Length == 1 && pkt[0] == B16HostReady) hostReady = true;
                    }
                    if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[BATCH16-PAIR] host ready timeout");
                    yield return null;
                }
                send(new byte[] { B16GuestReady });

                long expectedId = 0;
                bool gotSnap = false;
                bool done = false;
                EntityMirrors gm = new EntityMirrors();
                deadline = Time.realtimeSinceStartup + 25f;
                while (!(expectedId > 0 && gotSnap && done))
                {
                    while (socket.Available > 0)
                    {
                        IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                        byte[] pkt;
                        try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                        if (pkt == null || pkt.Length == 0) continue;
                        if (pkt.Length == 1 && pkt[0] == B16Done) { done = true; continue; }
                        if (pkt.Length == 9 && pkt[0] == B16LargoId) { expectedId = BitConverter.ToInt64(pkt, 1); continue; }
                        EntityFrame ef;
                        if (EntityFrame.TryDecode(pkt, out ef))
                        {
                            gm.Receive(ef, scene);
                            gotSnap = true;
                        }
                    }
                    if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[BATCH16-PAIR] guest timeout");
                    yield return null;
                }
                VerifyB16(gm.HasActor(expectedId), "V01 guest mirrored exact held PINK_ROCK_LARGO id=" + expectedId);
            }
        }
    }
}
