// Batch 29b TWO-PROCESS REAL GUEST INPUT CHAIN probe:
// Drives the guest via MultiplayerProfile.SmokeInput -> RanchSession.Tick -> EntityMirrors.FindPullTargets / MarkPull
// -> transport.SendWorld(Pull) -> UDP -> Host RanchSession.Receive -> EntityMirrors.Pull / UpdateVacuumPulls
// -> Host BuildSnapshot (EntityFrame) -> UDP -> Guest ReceiveEntities -> Mirror movement & Inventory capture.
// Also performs V24 all-layer + trigger (~0, Collide) raycast proof across a real corral barrier,
// and drives PLORT_COLLECTOR via real AllowLocalConsume -> TryTakeFromCatcher -> SendWorldSync(RequestPlotTake).
// Compiled only with -PairTest. Preserves Vacuum29PairProbe.cs untouched as host-physics-only check.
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
        private IEnumerator ProbeVacuum29bGuestChain(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[VAC29B] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestVacuum29bGuestChain(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VAC29B] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V29bHostReady = 231;
        private const byte V29bGuestReady = 232;
        private const byte V29bWorld = 233;
        private const byte V29bEntities = 234;
        private const byte V29bWorldSync = 235;
        private const byte V29bPose = 236;
        private const byte V29bPhase = 237;
        private const byte V29bDone = 238;

        private static readonly FieldInfo V29bMirrorsField = AccessTools.Field(typeof(EntityMirrors), "mirrors");
        private static readonly Identifiable.Id[] V29bFullFour = new Identifiable.Id[] {
            Identifiable.Id.ROCK_PLORT,
            Identifiable.Id.TABBY_PLORT,
            Identifiable.Id.HONEY_PLORT,
            Identifiable.Id.RAD_PLORT
        };

        private static void VerifyV29b(bool ok, string msg)
        {
            if (!ok) throw new Exception("[VAC29B] " + msg);
            Debug.Log("[VAC29B] OK " + msg);
        }

        private static int V29bHostBagCount(GuestBag bag, ulong session, Identifiable.Id sp)
        {
            foreach (WorldFrame wf in bag.Snapshot(session))
                if (wf.Kind == WorldMessage.Inventory && (Identifiable.Id)wf.Species == sp)
                    return wf.Count;
            return 0;
        }

        private static int V29bGuestAmmoCount(Ammo ammo, Identifiable.Id sp)
        {
            return ammo == null ? -1 : ammo.GetCount(sp);
        }

        private static void V29bClearAmmo(Ammo ammo)
        {
            if (ammo == null) return;
            for (int i = 0; i < V29bFullFour.Length; i++)
            {
                int cnt = ammo.GetCount(V29bFullFour[i]);
                if (cnt > 0) ammo.Decrement(V29bFullFour[i], cnt);
            }
            int pink = ammo.GetCount(Identifiable.Id.PINK_PLORT);
            if (pink > 0) ammo.Decrement(Identifiable.Id.PINK_PLORT, pink);
        }

        private static bool V29bFindMirrorBySpecies(EntityMirrors em, Identifiable.Id sp, Vector3 near, float maxDist, out long id, out Vector3 pos)
        {
            id = 0;
            pos = Vector3.zero;
            float best = maxDist;
            var dict = V29bMirrorsField.GetValue(em) as IDictionary;
            if (dict == null) return false;
            foreach (DictionaryEntry de in dict)
            {
                object val = de.Value;
                if (val == null) continue;
                FieldInfo spF = val.GetType().GetField("Species", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                FieldInfo rtF = val.GetType().GetField("Root", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (spF == null || rtF == null) continue;
                short s = (short)spF.GetValue(val);
                if ((Identifiable.Id)s != sp) continue;
                GameObject root = rtF.GetValue(val) as GameObject;
                if (root == null) continue;
                float d = Vector3.Distance(near, root.transform.position);
                if (d < best)
                {
                    best = d;
                    id = (long)de.Key;
                    pos = root.transform.position;
                }
            }
            return id != 0;
        }

        private static bool V29bTryGetMirrorPos(EntityMirrors em, long id, out Vector3 pos)
        {
            pos = Vector3.zero;
            var dict = V29bMirrorsField.GetValue(em) as IDictionary;
            if (dict == null || !dict.Contains(id)) return false;
            object val = dict[id];
            if (val == null) return false;
            FieldInfo rtF = val.GetType().GetField("Root", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            GameObject root = rtF == null ? null : rtF.GetValue(val) as GameObject;
            if (root == null) return false;
            pos = root.transform.position;
            return true;
        }

        private static void V29bSendPhase(Action<byte[]> send, string name)
        {
            byte[] str = Encoding.UTF8.GetBytes(name);
            byte[] pkt = new byte[1 + str.Length];
            pkt[0] = V29bPhase;
            Buffer.BlockCopy(str, 0, pkt, 1, str.Length);
            send(pkt);
        }

        private static void V29bSendPose(Action<byte[]> send, Vector3 pos)
        {
            byte[] pkt = new byte[13];
            pkt[0] = V29bPose;
            Buffer.BlockCopy(BitConverter.GetBytes(pos.x), 0, pkt, 1, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(pos.y), 0, pkt, 5, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(pos.z), 0, pkt, 9, 4);
            send(pkt);
        }

        private static void V29bAimCameraAt(Vector3 eyePos, Vector3 targetPos)
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            cam.transform.position = eyePos;
            Vector3 dir = targetPos - eyePos;
            if (dir.sqrMagnitude > 0.0001f)
                cam.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
        }

        private static void V29bDrainUdp(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            RemoteAvatar guestAv,
            ref uint poseSeq,
            ref int pullCounter,
            ref long lastPullActor,
            ref int invCounter,
            ref int syncCounter,
            ref int entitySnapCounter,
            Queue<string> phases,
            ref bool doneFlag)
        {
            while (socket.Available > 0)
            {
                IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                byte[] pkt;
                try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                if (pkt == null || pkt.Length == 0) continue;
                byte tag = pkt[0];
                if (tag == V29bDone)
                {
                    doneFlag = true;
                    continue;
                }
                if (tag == V29bPhase)
                {
                    phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1));
                    continue;
                }
                if (tag == V29bPose && isHost && guestAv != null && pkt.Length >= 13)
                {
                    float x = BitConverter.ToSingle(pkt, 1);
                    float y = BitConverter.ToSingle(pkt, 5);
                    float z = BitConverter.ToSingle(pkt, 9);
                    guestAv.Apply(new WorldFrame { X = x, Y = y, Z = z, Sequence = ++poseSeq, Region = 0 }, Time.realtimeSinceStartup);
                    continue;
                }
                if (tag == V29bWorld && pkt.Length > 1)
                {
                    byte[] raw = new byte[pkt.Length - 1];
                    Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                    WorldFrame wf;
                    if (WorldFrame.TryDecode(raw, out wf))
                    {
                        if (isHost && wf.Kind == WorldMessage.Pull)
                        {
                            pullCounter++;
                            lastPullActor = wf.Actor;
                        }
                        if (!isHost && wf.Kind == WorldMessage.Inventory)
                            invCounter++;
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                    continue;
                }
                if (tag == V29bEntities && !isHost && pkt.Length > 1)
                {
                    byte[] raw = new byte[pkt.Length - 1];
                    Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                    EntityFrame ef;
                    if (EntityFrame.TryDecode(raw, out ef))
                    {
                        entitySnapCounter++;
                        test.ReceiveEntities(ef);
                    }
                    continue;
                }
                if (tag == V29bWorldSync && isHost && pkt.Length > 1)
                {
                    byte[] raw = new byte[pkt.Length - 1];
                    Buffer.BlockCopy(pkt, 1, raw, 0, raw.Length);
                    WorldSyncFrame sf;
                    if (WorldSyncFrame.TryDecode(raw, true, out sf))
                    {
                        syncCounter++;
                        test.ReceiveWorldSync(2UL, sf);
                    }
                    continue;
                }
            }
        }

        private static string V29bDescribeRaycastAll(Vector3 from, Vector3 to)
        {
            Vector3 diff = to - from;
            float dist = diff.magnitude;
            if (dist < 0.001f) return "empty";
            RaycastHit[] hits = Physics.RaycastAll(from, diff / dist, dist, ~0, QueryTriggerInteraction.Collide);
            Array.Sort(hits, delegate(RaycastHit a, RaycastHit b) { return a.distance.CompareTo(b.distance); });
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < hits.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                Collider c = hits[i].collider;
                sb.Append(hits[i].transform.name)
                  .Append("(L").Append(hits[i].transform.gameObject.layer)
                  .Append(c != null && c.isTrigger ? ",T" : ",S")
                  .Append(",d=").Append(hits[i].distance.ToString("F2"))
                  .Append(")");
            }
            return sb.Length == 0 ? "none" : sb.ToString();
        }

        internal static IEnumerator TestVacuum29bGuestChain(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyV29b(MultiplayerProfile.Isolated, role + " isolated profile active");
            VerifyV29b(scene != null && scene.Player != null && scene.GameModel != null, role + " scene ready");

            int guestPullsSent = 0;
            long guestLastPullActor = 0;
            int hostPullsRecv = 0;
            long hostLastPullActor = 0;
            int guestInvRecv = 0;
            int hostSyncRecv = 0;
            int guestEntitySnaps = 0;

            // Wrap SteamPeerConnections probeSend to tag packets by type for UDP routing.
            Action<byte[]> taggedSend = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wfTmp;
                if (WorldFrame.TryDecode(raw, out wfTmp))
                {
                    if (!isHost && wfTmp.Kind == WorldMessage.Pull)
                    {
                        guestPullsSent++;
                        guestLastPullActor = wfTmp.Actor;
                    }
                    byte[] wrap = new byte[raw.Length + 1];
                    wrap[0] = V29bWorld;
                    Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                    send(wrap);
                    return;
                }
                EntityFrame efTmp;
                if (EntityFrame.TryDecode(raw, out efTmp))
                {
                    byte[] wrap = new byte[raw.Length + 1];
                    wrap[0] = V29bEntities;
                    Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                    send(wrap);
                    return;
                }
                WorldSyncFrame sfTmp;
                if (WorldSyncFrame.TryDecode(raw, !isHost, out sfTmp))
                {
                    byte[] wrap = new byte[raw.Length + 1];
                    wrap[0] = V29bWorldSync;
                    Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                    send(wrap);
                    return;
                }
                send(raw);
            };

            RanchSession test = EcoSession(scene, isHost, taggedSend);
            test.session = 2902u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            bool? prevSmoke = MultiplayerProfile.SmokeInput;
            RemoteAvatar guestAv = null;
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            active = test;
            if (!isHost)
            {
                GuestVacuumActive = true;
                guestSession = test;
                test.link.Acknowledge();
                test.link.SetSnapshot(Time.realtimeSinceStartup);
            }
            else
            {
                GuestVacuumActive = false;
                guestSession = null;
            }

            uint poseSeq = 1;
            Queue<string> phases = new Queue<string>();
            bool doneFlag = false;

            try
            {
                // Compute deterministic ranch ground point on both sides.
                Vector3 ground = new Vector3(54f, 12.5f, -15f);
                RaycastHit gh;
                if (Physics.Raycast(ground + Vector3.up * 8f, Vector3.down, out gh, 25f, ~0, QueryTriggerInteraction.Ignore))
                    ground = gh.point;
                Vector3 stand = ground + new Vector3(0f, 0f, 4.5f);
                Vector3 eye = stand + Vector3.up * 1.55f;

                if (isHost)
                {
                    bool guestReady = false;
                    float nextPing = 0f;
                    float dl = Time.realtimeSinceStartup + 35f;
                    while (!guestReady)
                    {
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { V29bHostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V29bGuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[VAC29B] host wait guestReady timeout");
                        yield return null;
                    }

                    tp.TeleportTo(ground + new Vector3(6f, 1f, 6f), RegionRegistry.RegionSetId.HOME, null, false, false);
                    guestAv = new RemoteAvatar("Guest29b");
                    guestAv.SetNearby(true);
                    guestAv.Apply(new WorldFrame { X = stand.x, Y = stand.y, Z = stand.z, Sequence = ++poseSeq, Region = 0 }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;

                    // Matching 4-slot full bag on host (and send snapshot to guest).
                    GuestBag bag = new GuestBag();
                    int seq = 60000;
                    for (int i = 0; i < V29bFullFour.Length; i++)
                    {
                        bag.Claim(seq++, V29bFullFour[i]);
                        test.transport.SendWorldTo(2UL, bag.State(test.session, V29bFullFour[i]));
                    }
                    test.bags[2UL] = bag;
                    VerifyV29b(!bag.CanTake(Identifiable.Id.PINK_PLORT), "host 4-slot bag full rejects PINK_PLORT");

                    // Spawn legal PINK_PLORT on open ground in front of guest.
                    GameObject pinkPref = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_PLORT);
                    GameObject plortA = SRBehaviour.InstantiateActor(pinkPref, RegionRegistry.RegionSetId.HOME, ground + Vector3.up * 0.6f, Quaternion.identity);
                    long idA = plortA.GetComponent<Identifiable>().GetActorId();
                    float dStart = Vector3.Distance(plortA.transform.position, eye);
                    Debug.Log("[VAC29B] HOST SPAWN id=" + idA + " pos=" + plortA.transform.position + " dStart=" + dStart.ToString("F2"));
                    yield return new WaitForSeconds(0.15f);

                    // Send initial snapshots & tell guest Phase 1 (4-slot full hold) is ready.
                    test.entities.BuildSnapshot(scene, test.session, 2UL, stand, taggedSend, true, guestAv);
                    V29bSendPhase(send, "P1_FULL_HOLD");

                    // Run host loop while guest pulls with FULL 4-slot bag for ~1.4s.
                    float t0 = Time.realtimeSinceStartup;
                    float minD = dStart;
                    float nextSnap = 0f;
                    float nextLog = 0f;
                    while (Time.realtimeSinceStartup - t0 < 1.5f)
                    {
                        V29bDrainUdp(socket, true, test, guestAv, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                        test.entities.UpdateVacuumPulls(Time.realtimeSinceStartup);
                        if (Time.realtimeSinceStartup >= nextSnap)
                        {
                            test.entities.BuildSnapshot(scene, test.session, 2UL, stand, taggedSend, false, guestAv);
                            nextSnap = Time.realtimeSinceStartup + 0.05f;
                        }
                        if (plortA != null)
                        {
                            float d = Vector3.Distance(plortA.transform.position, eye);
                            if (d < minD) minD = d;
                            if (Time.realtimeSinceStartup >= nextLog)
                            {
                                Debug.Log("[VAC29B] HOST P1 t=" + (Time.realtimeSinceStartup - t0).ToString("F2") +
                                    " id=" + idA + " dist=" + d.ToString("F2") +
                                    " pullsRecv=" + hostPullsRecv + " lastActor=" + hostLastPullActor +
                                    " hostPink=" + V29bHostBagCount(bag, test.session, Identifiable.Id.PINK_PLORT));
                                nextLog = Time.realtimeSinceStartup + 0.25f;
                            }
                        }
                        yield return new WaitForFixedUpdate();
                    }
                    int hostPinkAfterP1 = V29bHostBagCount(bag, test.session, Identifiable.Id.PINK_PLORT);
                    float yAtRelease = plortA == null ? -999f : plortA.transform.position.y;
                    float dEndP1 = plortA == null ? -1f : Vector3.Distance(plortA.transform.position, eye);
                    VerifyV29b(hostPullsRecv > 0 && hostLastPullActor == idA, "host received real Pull frames for id=" + idA + " (count=" + hostPullsRecv + ")");
                    VerifyV29b(plortA != null && hostPinkAfterP1 == 0, "P1 full-bag kept PINK_PLORT alive & hostBag==0");
                    VerifyV29b(minD < dStart - 1.5f && minD < 2.2f, "P1 real guest pull brought plort to nozzle (" + dStart.ToString("F2") + "->" + minD.ToString("F2") + ", end=" + dEndP1.ToString("F2") + ")");

                    // Phase 2: Release suction -> gravity drop.
                    V29bSendPhase(send, "P2_RELEASE");
                    t0 = Time.realtimeSinceStartup;
                    nextSnap = 0f;
                    nextLog = 0f;
                    while (Time.realtimeSinceStartup - t0 < 1.0f)
                    {
                        V29bDrainUdp(socket, true, test, guestAv, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                        test.entities.UpdateVacuumPulls(Time.realtimeSinceStartup);
                        if (Time.realtimeSinceStartup >= nextSnap)
                        {
                            test.entities.BuildSnapshot(scene, test.session, 2UL, stand, taggedSend, false, guestAv);
                            nextSnap = Time.realtimeSinceStartup + 0.05f;
                        }
                        if (plortA != null && Time.realtimeSinceStartup >= nextLog)
                        {
                            Debug.Log("[VAC29B] HOST P2 t=" + (Time.realtimeSinceStartup - t0).ToString("F2") +
                                " y=" + plortA.transform.position.y.ToString("F2") + " alive=True");
                            nextLog = Time.realtimeSinceStartup + 0.25f;
                        }
                        yield return new WaitForFixedUpdate();
                    }
                    float yAfterDrop = plortA == null ? -999f : plortA.transform.position.y;
                    VerifyV29b(plortA != null && yAfterDrop < yAtRelease - 0.3f, "P2 release dropped plort cleanly (" + yAtRelease.ToString("F2") + "->" + yAfterDrop.ToString("F2") + ")");

                    // Phase 3: Free 1 slot on the SAME GuestBag (monotonic sequence!) via Release, then sync to guest.
                    Vector3 relAim = Vector3.forward;
                    test.bags[2UL] = bag;
                    bag.Changed = Identifiable.Id.NONE;
                    bool freed = bag.Release(scene, ground + new Vector3(12f, 0f, 12f), new WorldFrame
                    {
                        Kind = WorldMessage.Release,
                        Session = test.session,
                        Sequence = 1,
                        Species = (short)Identifiable.Id.RAD_PLORT,
                        X = relAim.x, Y = relAim.y, Z = relAim.z
                    }, 2UL);
                    VerifyV29b(freed, "P3 freed 1 slot (RAD_PLORT) on same monotonic GuestBag");
                    test.transport.SendWorldTo(2UL, bag.State(test.session, Identifiable.Id.RAD_PLORT));
                    int pullsBeforeP3 = hostPullsRecv;
                    V29bSendPhase(send, "P3_FREE_CAPTURE");
                    t0 = Time.realtimeSinceStartup;
                    nextSnap = 0f;
                    while (Time.realtimeSinceStartup - t0 < 2.2f && plortA != null)
                    {
                        V29bDrainUdp(socket, true, test, guestAv, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                        test.entities.UpdateVacuumPulls(Time.realtimeSinceStartup);
                        if (Time.realtimeSinceStartup >= nextSnap)
                        {
                            test.entities.BuildSnapshot(scene, test.session, 2UL, stand, taggedSend, false, guestAv);
                            nextSnap = Time.realtimeSinceStartup + 0.05f;
                        }
                        yield return new WaitForFixedUpdate();
                    }
                    // Send a final reliable snapshot so guest sees plortA removed.
                    test.entities.BuildSnapshot(scene, test.session, 2UL, stand, taggedSend, true, guestAv);
                    int hostPinkAfterP3 = V29bHostBagCount(bag, test.session, Identifiable.Id.PINK_PLORT);
                    Debug.Log("[VAC29B] HOST P3 id=" + idA + " alive=" + (plortA != null) +
                        " hostPink=" + hostPinkAfterP3 + " pullsInP3=" + (hostPullsRecv - pullsBeforeP3));
                    VerifyV29b(plortA == null && hostPinkAfterP3 == 1 && hostPullsRecv > pullsBeforeP3,
                        "P3 freeing 1 slot captured exact same plort via real Pull (hostPink=1, alive=False)");

                    // Phase 4: V24 Corral barrier occlusion proof (all-layer + trigger ~0 raycast) + guest-to-host check!
                    LandPlotLocation rPlot = FindRanchPlot27(0);
                    Vector3 cPos = rPlot.transform.position;
                    Vector3 outsideCorral = cPos + new Vector3(0f, 0.5f, 6.2f);
                    tp.TeleportTo(outsideCorral + new Vector3(3.0f, 1.0f, 1.0f), RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return new WaitForSeconds(0.5f);
                    GameObject corralPref = GameContext.Instance.LookupDirector.GetPlotPrefab(LandPlot.Id.CORRAL);
                    LandPlot corral = rPlot.Replace(rPlot.GetComponentInChildren<LandPlot>(true), corralPref).GetComponent<LandPlot>();
                    corral.AddUpgrade(LandPlot.Upgrade.WALLS);
                    corral.AddUpgrade(LandPlot.Upgrade.PLORT_COLLECTOR);
                    yield return new WaitForSeconds(0.4f);

                    GameObject pCorral = SRBehaviour.InstantiateActor(pinkPref, RegionRegistry.RegionSetId.HOME, cPos + Vector3.up * 1.4f, Quaternion.identity);
                    long idCorral = pCorral.GetComponent<Identifiable>().GetActorId();
                    // Solid wall test on Layer 0
                    GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    wall.name = "VAC29B_SolidWall";
                    wall.layer = 0;
                    Vector3 outsideEye = outsideCorral + Vector3.up * 1.55f;
                    wall.transform.position = (outsideEye + pCorral.transform.position) * 0.5f;
                    wall.transform.localScale = new Vector3(5f, 5f, 0.4f);
                    Physics.SyncTransforms();
                    bool hostWallBlocked = !test.entities.Pull(scene, idCorral, outsideCorral, bag, guestAv);
                    wall.SetActive(false);
                    UnityEngine.Object.Destroy(wall);
                    Physics.SyncTransforms();

                    string allLayerHits = V29bDescribeRaycastAll(outsideEye, pCorral.transform.position);
                    string prodMaskHits = "";
                    Vector3 cDiff = pCorral.transform.position - outsideEye;
                    foreach (var rh in Physics.RaycastAll(outsideEye, cDiff.normalized, cDiff.magnitude, -536887557, QueryTriggerInteraction.Ignore))
                        prodMaskHits += rh.transform.name + "(L" + rh.transform.gameObject.layer + "),";
                    Debug.Log("[VAC29B] HOST V24_RAYCAST dist=" + cDiff.magnitude.ToString("F2") +
                        " solidWallBlocked=" + hostWallBlocked +
                        " allLayerTriggerHits=[" + allLayerHits + "]" +
                        " prodMaskIgnoreTriggerHits=[" + prodMaskHits + "]");
                    VerifyV29b(hostWallBlocked, "V24 solid Layer 0 wall blocks host Pull");

                    // Let guest see corral plort & pull it via real guest input chain!
                    guestAv.Apply(new WorldFrame { X = outsideCorral.x, Y = outsideCorral.y, Z = outsideCorral.z, Sequence = ++poseSeq, Region = 0 }, Time.realtimeSinceStartup);
                    bool okCorralPull = test.entities.Pull(scene, idCorral, outsideCorral, bag, guestAv);
                    VerifyV29b(okCorralPull, "V24 real corral barrier pull allowed on host (before guest loop)");
                    test.entities.BuildSnapshot(scene, test.session, 2UL, outsideCorral, taggedSend, true, guestAv);
                    int pullsBeforeP4 = hostPullsRecv;
                    V29bSendPhase(send, "P4_CORRAL_PULL");
                    t0 = Time.realtimeSinceStartup;
                    nextSnap = 0f;
                    while (Time.realtimeSinceStartup - t0 < 1.2f)
                    {
                        V29bDrainUdp(socket, true, test, guestAv, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                        test.entities.UpdateVacuumPulls(Time.realtimeSinceStartup);
                        if (Time.realtimeSinceStartup >= nextSnap)
                        {
                            test.entities.BuildSnapshot(scene, test.session, 2UL, outsideCorral, taggedSend, false, guestAv);
                            nextSnap = Time.realtimeSinceStartup + 0.05f;
                        }
                        yield return new WaitForFixedUpdate();
                    }
                    Debug.Log("[VAC29B] HOST P4_CORRAL id=" + idCorral + " pullsInP4=" + (hostPullsRecv - pullsBeforeP4) + " hostPullAllowed=" + okCorralPull + " aliveAfter=" + (pCorral != null));
                    if (pCorral != null) Destroyer.DestroyActor(pCorral, "VAC29B cleanup");

                    // Phase 5: PLORT_COLLECTOR via real guest AllowLocalConsume -> TryTakeFromCatcher -> UDP RequestPlotTake -> Host ReceiveWorldSync!
                    SiloStorage storage = corral.GetComponentInChildren<SiloStorage>(true);
                    bool inserted = storage != null && storage.MaybeAddIdentifiable(Identifiable.Id.ROCK_PLORT);
                    VerifyV29b(inserted, "P5 inserted 1 ROCK_PLORT into host corral PlortCollector");
                    LandPlotModel cModel = scene.GameModel.GetLandPlotModel(rPlot.id);
                    int slotBefore = 0;
                    if (cModel != null && cModel.siloAmmo != null)
                    {
                        AmmoModel am;
                        if (cModel.siloAmmo.TryGetValue(SiloStorage.StorageType.PLORT, out am) && am.slots != null && am.slots[0] != null)
                            slotBefore = am.slots[0].count;
                    }
                    HashSet<long> preRock = SnapshotActorIds(scene, Identifiable.Id.ROCK_PLORT, cPos, 20f);
                    SiloCatcher plortCatcher = corral.GetComponentInChildren<SiloCatcher>(true);
                    Vector3 takeStand = plortCatcher != null ? (plortCatcher.transform.position + Vector3.up * -0.5f + plortCatcher.transform.forward * 1.5f) : outsideCorral;
                    // Fill host bag full for ROCK_PLORT so collector ejects physically into world!
                    GuestBag fullBag = new GuestBag();
                    int cap = Mathf.Clamp(scene.GameModel.GetPlayerModel().maxAmmo, 20, 100);
                    int s3 = 80000;
                    for (int i = 0; i < V29bFullFour.Length; i++) fullBag.Claim(s3++, V29bFullFour[i]);
                    int curRock = V29bHostBagCount(fullBag, test.session, Identifiable.Id.ROCK_PLORT);
                    while (curRock < cap) { if (!fullBag.Claim(s3++, Identifiable.Id.ROCK_PLORT)) break; curRock++; }
                    test.bags[2UL] = fullBag;
                    guestAv.Apply(new WorldFrame { X = takeStand.x, Y = takeStand.y, Z = takeStand.z, Sequence = ++poseSeq, Region = 0 }, Time.realtimeSinceStartup);

                    int syncBeforeP5 = hostSyncRecv;
                    V29bSendPhase(send, "P5_COLLECTOR_TAKE");
                    t0 = Time.realtimeSinceStartup;
                    while (Time.realtimeSinceStartup - t0 < 1.8f && hostSyncRecv == syncBeforeP5)
                    {
                        V29bDrainUdp(socket, true, test, guestAv, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                        yield return null;
                    }
                    yield return new WaitForSeconds(0.25f);
                    int slotAfter = 0;
                    if (cModel != null && cModel.siloAmmo != null)
                    {
                        AmmoModel am;
                        if (cModel.siloAmmo.TryGetValue(SiloStorage.StorageType.PLORT, out am) && am.slots != null && am.slots[0] != null)
                            slotAfter = am.slots[0].count;
                    }
                    int newRockCount = 0;
                    foreach (long rid in SnapshotActorIds(scene, Identifiable.Id.ROCK_PLORT, cPos, 20f))
                        if (!preRock.Contains(rid)) newRockCount++;
                    Debug.Log("[VAC29B] HOST P5_COLLECTOR syncRecv=" + (hostSyncRecv - syncBeforeP5) +
                        " slot=" + slotBefore + "->" + slotAfter + " spawnedWorldRocks=" + newRockCount);
                    VerifyV29b(hostSyncRecv > syncBeforeP5, "P5 host received RequestPlotTake via real guest AllowLocalConsume/TryTakeFromCatcher");
                    VerifyV29b(slotBefore - slotAfter == 1 && newRockCount == 1,
                        "P5 collector ejected 1 physical ROCK_PLORT (slot " + slotBefore + "->" + slotAfter + ", spawned=" + newRockCount + ")");

                    send(new byte[] { V29bDone });
                }
                else
                {
                    // ==== GUEST ====
                    test.entities.BeginGuestWorld(scene);
                    bool hostReady = false;
                    float dl = Time.realtimeSinceStartup + 35f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V29bHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[VAC29B] guest wait hostReady timeout");
                        yield return null;
                    }
                    tp.TeleportTo(stand, RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return new WaitForSeconds(0.1f);
                    V29bSendPose(send, stand);
                    send(new byte[] { V29bGuestReady });

                    // Wait for P1_FULL_HOLD
                    string curPhase = null;
                    dl = Time.realtimeSinceStartup + 35f;
                    while (curPhase != "P1_FULL_HOLD")
                    {
                        V29bDrainUdp(socket, false, test, null, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[VAC29B] guest wait P1_FULL_HOLD timeout");
                        yield return null;
                    }

                    // Ensure matching starting 4-slot full bag on guest (wait briefly for host Inventory frames).
                    yield return new WaitForSeconds(0.1f);
                    V29bDrainUdp(socket, false, test, null, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                    // Verify guest received mirror from host snapshot!
                    long targetId = 0;
                    Vector3 mirrorPos = Vector3.zero;
                    dl = Time.realtimeSinceStartup + 10f;
                    while (targetId == 0)
                    {
                        V29bDrainUdp(socket, false, test, null, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                        V29bFindMirrorBySpecies(test.entities, Identifiable.Id.PINK_PLORT, ground, 6f, out targetId, out mirrorPos);
                        if (targetId == 0 && Time.realtimeSinceStartup > dl) throw new Exception("[VAC29B] guest never received PINK_PLORT mirror");
                        if (targetId == 0) yield return null;
                    }
                    float gDist0 = Vector3.Distance(mirrorPos, eye);
                    Debug.Log("[VAC29B] GUEST P1 START mirrorId=" + targetId + " gDist0=" + gDist0.ToString("F2") +
                        " guestInvRecv=" + guestInvRecv + " snaps=" + guestEntitySnaps +
                        " guestPink=" + V29bGuestAmmoCount(scene.PlayerState.Ammo, Identifiable.Id.PINK_PLORT));

                    // Drive real guest vacuum input!
                    MultiplayerProfile.SmokeInput = true;
                    float gMinDist = gDist0;
                    float nextLog = 0f;
                    float nextPose = 0f;
                    int pullsAtStart = guestPullsSent;
                    while (curPhase != "P2_RELEASE" && !doneFlag)
                    {
                        V29bDrainUdp(socket, false, test, null, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup >= nextPose) { V29bSendPose(send, stand); nextPose = Time.realtimeSinceStartup + 0.1f; }
                        Vector3 mPos;
                        if (V29bTryGetMirrorPos(test.entities, targetId, out mPos))
                        {
                            V29bAimCameraAt(eye, mPos);
                            float gd = Vector3.Distance(mPos, eye);
                            if (gd < gMinDist) gMinDist = gd;
                            if (Time.realtimeSinceStartup >= nextLog)
                            {
                                Debug.Log("[VAC29B] GUEST P1 id=" + targetId + " gDist=" + gd.ToString("F2") +
                                    " pullsSent=" + (guestPullsSent - pullsAtStart) +
                                    " guestPink=" + V29bGuestAmmoCount(scene.PlayerState.Ammo, Identifiable.Id.PINK_PLORT));
                                nextLog = Time.realtimeSinceStartup + 0.25f;
                            }
                        }
                        test.Tick(true);
                        yield return null;
                    }
                    VerifyV29b(guestPullsSent > pullsAtStart && guestLastPullActor == targetId,
                        "GUEST P1 real Tick sent Pull frames for mirror id=" + targetId + " (sent=" + (guestPullsSent - pullsAtStart) + ")");
                    VerifyV29b(gMinDist < gDist0 - 1.5f && gMinDist < 2.3f,
                        "GUEST P1 mirror approached nozzle (" + gDist0.ToString("F2") + "->" + gMinDist.ToString("F2") + ")");
                    VerifyV29b(V29bGuestAmmoCount(scene.PlayerState.Ammo, Identifiable.Id.PINK_PLORT) == 0,
                        "GUEST P1 full bag kept guest PINK_PLORT==0");

                    // Phase 2: Release!
                    MultiplayerProfile.SmokeInput = false;
                    float yRel = 0f;
                    V29bTryGetMirrorPos(test.entities, targetId, out mirrorPos);
                    yRel = mirrorPos.y;
                    nextLog = 0f;
                    while (curPhase != "P3_FREE_CAPTURE" && !doneFlag)
                    {
                        V29bDrainUdp(socket, false, test, null, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup >= nextPose) { V29bSendPose(send, stand); nextPose = Time.realtimeSinceStartup + 0.1f; }
                        if (V29bTryGetMirrorPos(test.entities, targetId, out mirrorPos) && Time.realtimeSinceStartup >= nextLog)
                        {
                            Debug.Log("[VAC29B] GUEST P2 mirrorY=" + mirrorPos.y.ToString("F2") + " (yRel=" + yRel.ToString("F2") + ")");
                            nextLog = Time.realtimeSinceStartup + 0.25f;
                        }
                        test.Tick(true);
                        yield return null;
                    }

                    // Phase 3: Let host's real Inventory update (RAD_PLORT 1->0) free the slot on guest — DO NOT manually clear ammo!
                    yield return null;
                    V29bDrainUdp(socket, false, test, null, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                    MultiplayerProfile.SmokeInput = true;
                    int pullsP3 = guestPullsSent;
                    while (curPhase != "P4_CORRAL_PULL" && !doneFlag)
                    {
                        V29bDrainUdp(socket, false, test, null, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup >= nextPose) { V29bSendPose(send, stand); nextPose = Time.realtimeSinceStartup + 0.1f; }
                        Vector3 mPos;
                        if (V29bTryGetMirrorPos(test.entities, targetId, out mPos))
                            V29bAimCameraAt(eye, mPos);
                        test.Tick(true);
                        yield return null;
                    }
                    MultiplayerProfile.SmokeInput = false;
                    // Drain any trailing Inventory/EntityFrame packets from P3.
                    V29bDrainUdp(socket, false, test, null, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                    Vector3 goneCheck;
                    bool mirrorStillExists = V29bTryGetMirrorPos(test.entities, targetId, out goneCheck);
                    int guestPinkAfterP3 = V29bGuestAmmoCount(scene.PlayerState.Ammo, Identifiable.Id.PINK_PLORT);
                    Debug.Log("[VAC29B] GUEST P3 id=" + targetId + " mirrorExists=" + mirrorStillExists +
                        " guestPink=" + guestPinkAfterP3 + " pullsSent=" + (guestPullsSent - pullsP3));
                    VerifyV29b(!mirrorStillExists && guestPinkAfterP3 == 1,
                        "GUEST P3 exact same plort captured: guestPink==1 & mirror disappeared");

                    // Phase 4: Corral barrier guest selection & pull!
                    LandPlotLocation rPlot = FindRanchPlot27(0);
                    Vector3 cPos = rPlot.transform.position;
                    Vector3 outsideCorral = cPos + new Vector3(0f, 0.5f, 6.2f);
                    Vector3 outsideEye = outsideCorral + Vector3.up * 1.55f;
                    tp.TeleportTo(outsideCorral, RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return new WaitForSeconds(0.25f);
                    GameObject corralPref = GameContext.Instance.LookupDirector.GetPlotPrefab(LandPlot.Id.CORRAL);
                    LandPlot corral = rPlot.Replace(rPlot.GetComponentInChildren<LandPlot>(true), corralPref).GetComponent<LandPlot>();
                    corral.AddUpgrade(LandPlot.Upgrade.WALLS);
                    corral.AddUpgrade(LandPlot.Upgrade.PLORT_COLLECTOR);
                    yield return new WaitForSeconds(0.25f);

                    long cId = 0;
                    Vector3 cMirror = Vector3.zero;
                    dl = Time.realtimeSinceStartup + 8f;
                    while (cId == 0)
                    {
                        V29bDrainUdp(socket, false, test, null, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                        V29bFindMirrorBySpecies(test.entities, Identifiable.Id.PINK_PLORT, cPos, 6f, out cId, out cMirror);
                        if (cId == 0 && Time.realtimeSinceStartup > dl) throw new Exception("[VAC29B] guest never received corral PINK_PLORT mirror");
                        if (cId == 0) yield return null;
                    }
                    string gAllHits = V29bDescribeRaycastAll(outsideEye, cMirror);
                    long[] found = new long[EntityMirrors.PullLimit];
                    int openCount = test.entities.FindPullTargets(scene.PlayerState.Ammo, new Ray(outsideEye, (cMirror - outsideEye).normalized), found);
                    int farCount = test.entities.FindPullTargets(scene.PlayerState.Ammo, new Ray(outsideEye + new Vector3(0f, 0f, 15f), (cMirror - (outsideEye + new Vector3(0f, 0f, 15f))).normalized), found);
                    Debug.Log("[VAC29B] GUEST V24_SELECT mirrorId=" + cId + " corralCount=" + openCount + " far15mCount=" + farCount + " allLayerTriggerHits=[" + gAllHits + "]");
                    VerifyV29b(openCount > 0 && found[0] == cId && farCount == 0, "GUEST V24 selects corral plort & rejects 15m");

                    MultiplayerProfile.SmokeInput = true;
                    while (curPhase != "P5_COLLECTOR_TAKE" && !doneFlag)
                    {
                        V29bDrainUdp(socket, false, test, null, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                        if (phases.Count > 0) curPhase = phases.Dequeue();
                        if (Time.realtimeSinceStartup >= nextPose) { V29bSendPose(send, outsideCorral); nextPose = Time.realtimeSinceStartup + 0.1f; }
                        if (V29bTryGetMirrorPos(test.entities, cId, out cMirror))
                            V29bAimCameraAt(outsideEye, cMirror);
                        test.Tick(true);
                        yield return null;
                    }
                    MultiplayerProfile.SmokeInput = false;

                    // Phase 5: Drive real AllowLocalConsume against guest corral SiloCatcher (with matching replicated slot count=1)!
                    SiloStorage gStorage = corral.GetComponentInChildren<SiloStorage>(true);
                    bool gInserted = gStorage != null && gStorage.MaybeAddIdentifiable(Identifiable.Id.ROCK_PLORT);
                    VerifyV29b(gInserted, "GUEST P5 replicated 1 ROCK_PLORT into local corral SiloStorage");
                    SiloCatcher catcher = corral.GetComponentInChildren<SiloCatcher>(true);
                    VerifyV29b(catcher != null, "GUEST P5 found local corral SiloCatcher");
                    Vector3 takeStand = catcher.transform.position + Vector3.up * -0.5f + catcher.transform.forward * 1.5f;
                    tp.TeleportTo(takeStand, RegionRegistry.RegionSetId.HOME, null, false, false);
                    V29bSendPose(send, takeStand);
                    yield return new WaitForSeconds(0.1f);
                    V29bAimCameraAt(takeStand + Vector3.up * 1.55f, catcher.transform.position);
                    WeaponVacuum guestVac = scene.Player.GetComponentInChildren<WeaponVacuum>(true);
                    test.nextSiloTake = 0f;
                    MultiplayerProfile.SmokeInput = true;
                    bool passThrough = AllowLocalConsume(guestVac, new HashSet<GameObject> { catcher.gameObject });
                    Debug.Log("[VAC29B] GUEST P5_ALLOW_LOCAL_CONSUME returned=" + passThrough + " catcher=" + catcher.name + "@" + catcher.transform.position);
                    MultiplayerProfile.SmokeInput = false;

                    dl = Time.realtimeSinceStartup + 20f;
                    while (!doneFlag)
                    {
                        V29bDrainUdp(socket, false, test, null, ref poseSeq, ref hostPullsRecv, ref hostLastPullActor, ref guestInvRecv, ref hostSyncRecv, ref guestEntitySnaps, phases, ref doneFlag);
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[VAC29B] guest wait done timeout");
                        yield return null;
                    }
                    test.entities.Clear(true);
                }
            }
            finally
            {
                if (isHost) send(new byte[] { V29bDone });
                MultiplayerProfile.SmokeInput = prevSmoke;
                if (guestAv != null) guestAv.Remove();
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }
    }
}
