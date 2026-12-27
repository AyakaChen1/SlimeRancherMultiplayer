// Batch 20 rework dual-process physical collector ejection probe (V04/V25/V18).
// Compiled only with -PairTest. Uses real HandleGuestPlotTake(requester, out actorId, out pos) & UDP snapshots.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeBatch20CollectorPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[B20-COL] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestBatch20CollectorPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[B20-COL] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte B20HostReady = 231;
        private const byte B20GuestReady = 232;
        private const byte B20EjectedId = 233;
        private const byte B20Done = 234;

        private static void VerifyB20(bool result, string label)
        {
            if (!result) throw new Exception("[B20-COL] " + label);
            Debug.Log("[B20-COL] OK " + label);
        }

        internal static IEnumerator TestBatch20CollectorPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            VerifyB20(scene != null && scene.GameModel != null && scene.Player != null, "scene ready");
            Vector3 origin = scene.Player.transform.position + Vector3.up * 1.5f;
            Vector3 fwd = scene.Player.transform.forward.normalized;

            if (isHost)
            {
                LandPlotModel plot = null;
                string plotKey = null;
                foreach (var entry in scene.GameModel.AllLandPlots())
                    if (RanchPlots.IsLoaded(entry.Value)) { plot = entry.Value; plotKey = entry.Key; break; }
                VerifyB20(plot != null, "found loaded LandPlotModel");

                bool guestReady = false;
                bool hasGuestReq = false;
                float deadline = Time.realtimeSinceStartup + 25f;
                float nextPing = 0f;
                while (!(guestReady && hasGuestReq))
                {
                    if (!guestReady && Time.realtimeSinceStartup >= nextPing) { send(new byte[] { B20HostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                    while (socket.Available > 0)
                    {
                        IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                        byte[] pkt;
                        try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                        if (pkt != null && pkt.Length == 1 && pkt[0] == B20GuestReady) { guestReady = true; continue; }
                        WorldSyncFrame wf;
                        if (WorldSyncFrame.TryDecode(pkt, true, out wf) && wf.Action == WorldSyncAction.RequestPlotTake)
                            hasGuestReq = true;
                    }
                    if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[B20-COL] host wait timeout ready=" + guestReady + " req=" + hasGuestReq);
                    yield return null;
                }

                var prevSilo = plot.siloAmmo;
                bool prevDupe = AllowDupe;
                RemoteAvatar guestAv = new RemoteAvatar("Guest");
                guestAv.Apply(new WorldFrame { X = origin.x, Y = origin.y - 1.5f, Z = origin.z, Sequence = 1 }, Time.realtimeSinceStartup);
                guestAv.Aim = fwd;
                GameObject catcherGo = null;
                try
                {
                    SetAllowDupe(false);
                    if (plot.siloAmmo == null) plot.siloAmmo = new Dictionary<SiloStorage.StorageType, AmmoModel>();
                    AmmoModel testAmmo = new AmmoModel();
                    testAmmo.slots = new Ammo.Slot[4];
                    testAmmo.slots[0] = new Ammo.Slot(Identifiable.Id.PINK_PLORT, 1);
                    plot.siloAmmo[SiloStorage.StorageType.NON_SLIMES] = testAmmo;
                    byte packed = (byte)(((int)SiloStorage.StorageType.NON_SLIMES << 4) | 0);
                    WorldSyncFrame req = new WorldSyncFrame { Session = 2010, Action = WorldSyncAction.RequestPlotTake, Location = plotKey, State = packed };

                    RanchWorldSync ws = new RanchWorldSync();
                    // Fail-closed: NO matching loaded SiloCatcher MUST refuse and preserve stock=1!
                    long noCatcherId; Vector3 noCatcherPos;
                    bool noCatcherOk = ws.HandleGuestPlotTake(scene, req, guestAv, out noCatcherId, out noCatcherPos);
                    VerifyB20(!noCatcherOk && noCatcherId == 0 && testAmmo.slots[0].count == 1,
                        "fail-closed: missing SiloCatcher rejected, stock=1 preserved");

                    // Attach a real SiloStorage + SiloCatcher bound to this loaded LandPlotModel.
                    catcherGo = new GameObject("SRMP_RealProbeCatcher");
                    catcherGo.SetActive(false);
                    catcherGo.transform.position = origin + fwd * 3.0f;
                    SiloStorage storage = catcherGo.AddComponent<SiloStorage>();
                    storage.type = SiloStorage.StorageType.NON_SLIMES;
                    SiloCatcher catcher = catcherGo.AddComponent<SiloCatcher>();
                    catcher.slotIdx = 0;
                    HarmonyLib.AccessTools.Field(typeof(SiloStorage), "model").SetValue(storage, plot);
                    HarmonyLib.AccessTools.Field(typeof(SiloCatcher), "storageSilo").SetValue(catcher, storage);
                    catcherGo.SetActive(true);
                    // Re-assign after SetActive in case Awake cleared storageSilo.
                    HarmonyLib.AccessTools.Field(typeof(SiloStorage), "model").SetValue(storage, plot);
                    HarmonyLib.AccessTools.Field(typeof(SiloCatcher), "storageSilo").SetValue(catcher, storage);

                    // Far-away check: > 6.5m MUST refuse and preserve stock=1.
                    guestAv.Apply(new WorldFrame { X = origin.x + 25f, Y = origin.y - 1.5f, Z = origin.z, Sequence = 2 }, Time.realtimeSinceStartup);
                    long farId; Vector3 farPos;
                    VerifyB20(!ws.HandleGuestPlotTake(scene, req, guestAv, out farId, out farPos) && testAmmo.slots[0].count == 1,
                        "fail-closed: far-away guest rejected, stock=1 preserved");

                    // Solid wall check: BoxCollider between guest and catcher MUST refuse and preserve stock=1.
                    guestAv.Apply(new WorldFrame { X = origin.x, Y = origin.y - 1.5f, Z = origin.z, Sequence = 3 }, Time.realtimeSinceStartup);
                    GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    wall.transform.position = origin + fwd * 1.5f;
                    wall.transform.localScale = new Vector3(3f, 3f, 0.4f);
                    wall.layer = 0;
                    yield return new WaitForFixedUpdate();
                    long wallId; Vector3 wallPos;
                    VerifyB20(!ws.HandleGuestPlotTake(scene, req, guestAv, out wallId, out wallPos) && testAmmo.slots[0].count == 1,
                        "fail-closed: solid wall blocked ejection, stock=1 preserved");
                    UnityEngine.Object.Destroy(wall);
                    yield return new WaitForFixedUpdate();

                    // Case A: Physical ejection at real SiloCatcher chute on stock=1 (silo=0, world=1, bag=0 while in flight!).
                    long ejectedId;
                    Vector3 ejectedPos;
                    bool ejected = ws.HandleGuestPlotTake(scene, req, guestAv, out ejectedId, out ejectedPos);
                    int siloLeft = testAmmo.slots[0] == null ? 0 : testAmmo.slots[0].count;
                    VerifyB20(ejected && ejectedId > 0 && siloLeft == 0,
                        "CaseA physical eject at real SiloCatcher actorId=" + ejectedId + " pos=" + ejectedPos.ToString("F2") + " siloLeft=" + siloLeft);

                    // Case C: Duplicate / second-guest request on depleted slot MUST fail (total stays 1).
                    long dupId; Vector3 dupPos;
                    bool dupOk = ws.HandleGuestPlotTake(scene, req, guestAv, out dupId, out dupPos);
                    VerifyB20(!dupOk && dupId == 0, "CaseC duplicate request rejected (silo=0, world=1, total=1)");

                    // Stream real in-flight actor snapshot to guest.
                    yield return null;
                    byte[] idPkt = new byte[9];
                    idPkt[0] = B20EjectedId;
                    Buffer.BlockCopy(BitConverter.GetBytes(ejectedId), 0, idPkt, 1, 8);
                    send(idPkt);
                    EntityMirrors hm = new EntityMirrors();
                    hm.BuildSnapshot(scene, 2010UL, 2UL, origin, send, true);

                    // Case B: Full-bag guest STILL pulls physical actor out into the world, cannot swallow into full bag.
                    testAmmo.slots[0] = new Ammo.Slot(Identifiable.Id.PINK_PLORT, 1);
                    GuestBag fullBag = new GuestBag();
                    fullBag.Claim(101, Identifiable.Id.ROCK_PLORT);
                    fullBag.Claim(102, Identifiable.Id.TABBY_PLORT);
                    fullBag.Claim(103, Identifiable.Id.RAD_PLORT);
                    fullBag.Claim(104, Identifiable.Id.BOOM_PLORT);
                    long fullId; Vector3 fullPos;
                    bool fullEjected = ws.HandleGuestPlotTake(scene, req, guestAv, out fullId, out fullPos);
                    int siloAfterFull = testAmmo.slots[0] == null ? 0 : testAmmo.slots[0].count;
                    VerifyB20(fullEjected && fullId > 0 && siloAfterFull == 0 && !fullBag.CanTake(Identifiable.Id.PINK_PLORT),
                        "CaseB full-bag pulled actorId=" + fullId + " to world; bag full rejects swallow (total=1)");

                    send(new byte[] { B20Done });
                    ActorModel m1, m2;
                    if (scene.GameModel.AllActors().TryGetValue(ejectedId, out m1) && m1 != null)
                    {
                        var t1 = HarmonyLib.AccessTools.Field(typeof(ActorModel), "transform").GetValue(m1) as Transform;
                        if (t1 != null) Destroyer.DestroyActor(t1.gameObject, "B20Probe");
                    }
                    if (scene.GameModel.AllActors().TryGetValue(fullId, out m2) && m2 != null)
                    {
                        var t2 = HarmonyLib.AccessTools.Field(typeof(ActorModel), "transform").GetValue(m2) as Transform;
                        if (t2 != null) Destroyer.DestroyActor(t2.gameObject, "B20Probe");
                    }
                }
                finally
                {
                    if (catcherGo != null) UnityEngine.Object.Destroy(catcherGo);
                    plot.siloAmmo = prevSilo;
                    SetAllowDupe(prevDupe);
                    guestAv.Remove();
                }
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
                        if (pkt != null && pkt.Length == 1 && pkt[0] == B20HostReady) hostReady = true;
                    }
                    if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[B20-COL] host ready timeout");
                    yield return null;
                }
                send(new byte[] { B20GuestReady });

                // Send real RequestPlotTake over UDP.
                send(new WorldSyncFrame { Session = 2010, Action = WorldSyncAction.RequestPlotTake, Location = "plot_probe", State = 0 }.Encode());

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
                        if (pkt.Length == 1 && pkt[0] == B20Done) { done = true; continue; }
                        if (pkt.Length == 9 && pkt[0] == B20EjectedId) { expectedId = BitConverter.ToInt64(pkt, 1); continue; }
                        EntityFrame ef;
                        if (EntityFrame.TryDecode(pkt, out ef))
                        {
                            gm.Receive(ef, scene);
                            gotSnap = true;
                        }
                    }
                    if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[B20-COL] guest timeout");
                    yield return null;
                }
                VerifyB20(gm.HasActor(expectedId), "guest mirrored real in-flight ejected actorId=" + expectedId);
            }
        }
    }
}
