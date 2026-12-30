// Batch 29 TWO-PROCESS vacuum probe: V18 (full-bag nozzle hold/release/recapture), V24 (open vs corral barrier vs solid wall vs range),
// and V04/V25 (real corral PlortCollector eject when bag is full -> drop -> free slot -> recapture conservation).
// Compiled only with -PairTest. Preserves all prior probes untouched.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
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
        private IEnumerator ProbeVacuum29Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[VAC29] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestVacuum29Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VAC29] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V29HostReady = 221;
        private const byte V29GuestReady = 222;
        private const byte V29World = 223;
        private const byte V29Sync = 224;
        private const byte V29Cmd = 225;
        private const byte V29Ack = 226;
        private const byte V29Done = 227;

        private static void VerifyV29(bool ok, string msg)
        {
            if (!ok) throw new Exception("[VAC29] " + msg);
            Debug.Log("[VAC29] OK " + msg);
        }

        private static int V29BagCount(GuestBag bag, ulong session, Identifiable.Id sp)
        {
            foreach (WorldFrame wf in bag.Snapshot(session))
                if (wf.Kind == WorldMessage.Inventory && (Identifiable.Id)wf.Species == sp)
                    return wf.Count;
            return 0;
        }

        private static void FillBagSameSpeciesFull(GuestBag bag, ulong session, Identifiable.Id sp, int cap)
        {
            int cur = V29BagCount(bag, session, sp);
            int seq = 50000;
            while (cur < cap)
            {
                if (!bag.Claim(seq++, sp)) break;
                cur++;
            }
        }

        private static void FillBag4SlotsFull(GuestBag bag, ulong session)
        {
            Identifiable.Id[] four = new Identifiable.Id[] {
                Identifiable.Id.ROCK_PLORT,
                Identifiable.Id.TABBY_PLORT,
                Identifiable.Id.HONEY_PLORT,
                Identifiable.Id.RAD_PLORT
            };
            int seq = 60000;
            for (int i = 0; i < four.Length; i++)
                bag.Claim(seq++, four[i]);
        }

        internal static IEnumerator TestVacuum29Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyV29(MultiplayerProfile.Isolated, role + " isolated profile active");
            VerifyV29(scene != null && scene.Player != null && scene.GameModel != null, role + " scene ready");

            Action<byte[]> worldSend = delegate(byte[] raw)
            {
                WorldFrame wfTmp;
                if (raw != null && raw.Length > 0 && WorldFrame.TryDecode(raw, out wfTmp))
                {
                    byte[] wrap = new byte[raw.Length + 1];
                    wrap[0] = V29World;
                    Buffer.BlockCopy(raw, 0, wrap, 1, raw.Length);
                    send(wrap);
                    return;
                }
                send(raw);
            };

            RanchSession test = EcoSession(scene, isHost, worldSend);
            test.session = 2901u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar guestAv = null;
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            active = test;

            try
            {
                if (isHost)
                {
                    GuestVacuumActive = false;
                    bool guestReady = false;
                    float nextPing = 0f;
                    float dl = Time.realtimeSinceStartup + 35f;
                    while (!guestReady)
                    {
                        if (Time.realtimeSinceStartup >= nextPing) { send(new byte[] { V29HostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V29GuestReady) guestReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[VAC29] host wait guestReady timeout");
                        yield return null;
                    }

                    // Open ground spot in ranch
                    Vector3 ground = new Vector3(54f, 12.5f, -15f);
                    RaycastHit gh;
                    if (Physics.Raycast(ground + Vector3.up * 8f, Vector3.down, out gh, 25f, ~0, QueryTriggerInteraction.Ignore))
                        ground = gh.point;
                    Vector3 stand = ground + new Vector3(0f, 0f, 4.5f);
                    Vector3 nozzle = stand + Vector3.up * 1.55f;
                    tp.TeleportTo(ground + new Vector3(6f, 1f, 6f), RegionRegistry.RegionSetId.HOME, null, false, false);

                    guestAv = new RemoteAvatar("Guest29");
                    guestAv.SetNearby(true);
                    uint pseq = 1;
                    guestAv.Apply(new WorldFrame { X = stand.x, Y = stand.y, Z = stand.z, Sequence = pseq, Region = 0 }, Time.realtimeSinceStartup);
                    test.avatars[2UL] = guestAv;

                    // ==== V18a: Full 4-slot different-items bag -> hold at nozzle -> release drop -> free 1 slot -> capture! ====
                    GuestBag bag4 = new GuestBag();
                    FillBag4SlotsFull(bag4, test.session);
                    test.bags[2UL] = bag4;
                    VerifyV29(!bag4.CanTake(Identifiable.Id.PINK_PLORT), "4-slot full bag rejects new PINK_PLORT");

                    GameObject pogoPlortPref = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_PLORT);
                    GameObject plortA = SRBehaviour.InstantiateActor(pogoPlortPref, RegionRegistry.RegionSetId.HOME, ground + Vector3.up * 0.6f, Quaternion.identity);
                    long idA = plortA.GetComponent<Identifiable>().GetActorId();
                    float d0 = Vector3.Distance(plortA.transform.position, nozzle);
                    yield return new WaitForSeconds(0.1f);

                    // Pull for 0.8s while FULL: must approach nozzle AND NOT enter bag!
                    float minD = d0;
                    for (int k = 0; k < 10; k++)
                    {
                        guestAv.Apply(new WorldFrame { X = stand.x, Y = stand.y, Z = stand.z, Sequence = ++pseq, Region = 0 }, Time.realtimeSinceStartup);
                        test.entities.Pull(scene, idA, stand, bag4, guestAv);
                        for (int f = 0; f < 4; f++)
                        {
                            test.entities.UpdateVacuumPulls(Time.realtimeSinceStartup);
                            yield return new WaitForFixedUpdate();
                        }
                        if (plortA != null)
                        {
                            float dc = Vector3.Distance(plortA.transform.position, nozzle);
                            if (dc < minD) minD = dc;
                        }
                    }
                    int bagAfterFullHold = V29BagCount(bag4, test.session, Identifiable.Id.PINK_PLORT);
                    float dAfterHold = plortA == null ? -1f : Vector3.Distance(plortA.transform.position, nozzle);
                    Debug.Log("[VAC29] V18_4SLOT_HOLD id=" + idA + " dStart=" + d0.ToString("F2") +
                        " minD=" + minD.ToString("F2") + " dEnd=" + dAfterHold.ToString("F2") +
                        " alive=" + (plortA != null) + " pinkBag=" + bagAfterFullHold);
                    VerifyV29(plortA != null && bagAfterFullHold == 0, "V18 4-slot full bag keeps PINK_PLORT alive & bag==0");
                    VerifyV29(minD < d0 - 1.5f && minD < 2.5f, "V18 full-bag pull physically brought plort to nozzle (" + d0.ToString("F2") + "->" + minD.ToString("F2") + ")");

                    // Release suction -> wait for gravity drop!
                    float yAtRelease = plortA.transform.position.y;
                    yield return new WaitForSeconds(0.9f);
                    float yAfterDrop = plortA == null ? -999f : plortA.transform.position.y;
                    Debug.Log("[VAC29] V18_4SLOT_RELEASE yRelease=" + yAtRelease.ToString("F2") + " yAfterDrop=" + yAfterDrop.ToString("F2") + " alive=" + (plortA != null));
                    VerifyV29(plortA != null && yAfterDrop < yAtRelease - 0.3f, "V18 releasing suction drops plort cleanly (" + yAtRelease.ToString("F2") + "->" + yAfterDrop.ToString("F2") + ")");

                    // ==== V18b: Same-species full stack (20/20 PINK_PLORT) ====
                    GuestBag bagFull = new GuestBag();
                    int cap = 20;
                    if (scene.GameModel != null && scene.GameModel.GetPlayerModel() != null)
                        cap = Mathf.Clamp(scene.GameModel.GetPlayerModel().maxAmmo, 20, 100);
                    FillBagSameSpeciesFull(bagFull, test.session, Identifiable.Id.PINK_PLORT, cap);
                    VerifyV29(!bagFull.CanTake(Identifiable.Id.PINK_PLORT), "same-species full stack (" + cap + "/" + cap + ") rejects PINK_PLORT");
                    bool samePulled = test.entities.Pull(scene, idA, stand, bagFull, guestAv);
                    int sameAfter = V29BagCount(bagFull, test.session, Identifiable.Id.PINK_PLORT);
                    Debug.Log("[VAC29] V18_SAME_STACK cap=" + cap + " pulled=" + samePulled + " bag=" + sameAfter + " alive=" + (plortA != null));
                    VerifyV29(samePulled && plortA != null && sameAfter == cap, "V18 same-species full stack holds without over-capturing");
                    yield return new WaitForSeconds(0.3f);

                    // Free 1 slot (fresh empty bag) & recapture -> strict +1, actor destroyed!
                    GuestBag bagFree = new GuestBag();
                    test.bags[2UL] = bagFree;
                    for (int k = 0; k < 12 && plortA != null; k++)
                    {
                        guestAv.Apply(new WorldFrame { X = stand.x, Y = stand.y, Z = stand.z, Sequence = ++pseq, Region = 0 }, Time.realtimeSinceStartup);
                        test.entities.Pull(scene, idA, stand, bagFree, guestAv);
                        test.entities.UpdateVacuumPulls(Time.realtimeSinceStartup);
                        yield return new WaitForFixedUpdate();
                        yield return new WaitForFixedUpdate();
                    }
                    int bagRecap = V29BagCount(bagFree, test.session, Identifiable.Id.PINK_PLORT);
                    Debug.Log("[VAC29] V18_RECAPTURE alive=" + (plortA != null) + " pinkBag=" + bagRecap);
                    VerifyV29(plortA == null && bagRecap == 1, "V18 freeing 1 slot recaptures exact same plort (0->1, actor gone)");

                    // ==== V24: Open air vs Solid wall vs Out-of-range vs Real Corral barrier ====
                    // 1. Open air
                    GameObject pOpen = SRBehaviour.InstantiateActor(pogoPlortPref, RegionRegistry.RegionSetId.HOME, ground + Vector3.up * 0.6f, Quaternion.identity);
                    long idOpen = pOpen.GetComponent<Identifiable>().GetActorId();
                    yield return null;
                    bool okOpen = test.entities.Pull(scene, idOpen, stand, bagFree, guestAv);

                    // 2. Out-of-range (> sqrt(110) = 10.49m)
                    Vector3 farStand = ground + new Vector3(0f, 0f, 15f);
                    bool okFar = test.entities.Pull(scene, idOpen, farStand, bagFree, guestAv);

                    // 3. Solid wall collider on Default layer between stand and plort
                    GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    wall.name = "VAC29_SolidWall";
                    wall.layer = 0;
                    wall.transform.position = (nozzle + pOpen.transform.position) * 0.5f;
                    wall.transform.localScale = new Vector3(4f, 4f, 0.3f);
                    Physics.SyncTransforms();
                    bool okWall = test.entities.Pull(scene, idOpen, stand, bagFree, guestAv);
                    UnityEngine.Object.Destroy(wall);
                    Physics.SyncTransforms();

                    // 4. Real Corral barrier (teleport host to wake rPlot's region first!)
                    LandPlotLocation rPlot = FindRanchPlot27(0);
                    Vector3 cPos = rPlot.transform.position;
                    Vector3 outsideCorral = cPos + new Vector3(0f, 0.5f, 6.2f);
                    tp.TeleportTo(outsideCorral + new Vector3(3.0f, 1.0f, 1.0f), RegionRegistry.RegionSetId.HOME, null, false, false);
                    yield return new WaitForSeconds(0.6f);
                    GameObject corralPref = GameContext.Instance.LookupDirector.GetPlotPrefab(LandPlot.Id.CORRAL);
                    LandPlot corral = rPlot.Replace(rPlot.GetComponentInChildren<LandPlot>(true), corralPref).GetComponent<LandPlot>();
                    corral.AddUpgrade(LandPlot.Upgrade.WALLS);
                    corral.AddUpgrade(LandPlot.Upgrade.PLORT_COLLECTOR);
                    yield return new WaitForSeconds(0.5f);
                    GameObject pCorral = SRBehaviour.InstantiateActor(pogoPlortPref, RegionRegistry.RegionSetId.HOME, cPos + Vector3.up * 2.2f, Quaternion.identity);
                    long idCorral = pCorral.GetComponent<Identifiable>().GetActorId();
                    yield return new WaitForSeconds(0.15f);
                    // Wait until pCorral settles inside corral but check state before pulling through barrier.
                    bool okCorral = test.entities.Pull(scene, idCorral, outsideCorral, bagFree, guestAv);
                    string corralHits = "";
                    string pCorralState = "alive=" + (pCorral != null);
                    if (pCorral != null)
                    {
                        Vacuumable pv = pCorral.GetComponent<Vacuumable>();
                        pCorralState += " act=" + pCorral.activeInHierarchy + " cap=" + (pv != null && pv.isCaptive()) + " canCap=" + (pv != null && pv.canCapture()) + " pos=" + pCorral.transform.position;
                    }
                    Vector3 cFrom = outsideCorral + Vector3.up * 1.55f;
                    Vector3 cMv = cFrom - (pCorral == null ? cPos : pCorral.transform.position);
                    foreach (var rh in Physics.RaycastAll(cFrom, -cMv.normalized, cMv.magnitude, -536887557, QueryTriggerInteraction.Ignore))
                        corralHits += rh.transform.name + "(L" + rh.transform.gameObject.layer + "),";
                    Debug.Log("[VAC29] V24_OCCLUSION open=" + okOpen + " far(15m)=" + okFar + " solidWall=" + okWall + " corralBarrier=" + okCorral + " dist=" + cMv.magnitude.ToString("F2") + " pCorral=[" + pCorralState + "] corralHits=[" + corralHits + "]");
                    VerifyV29(okOpen == true, "V24 open air pull allowed");
                    VerifyV29(okFar == false, "V24 out-of-range (15m) pull blocked");
                    VerifyV29(okWall == false, "V24 solid wall pull blocked");
                    VerifyV29(okCorral == true, "V24 real corral barrier pull allowed (vanilla mask -536887557)");
                    Destroyer.DestroyActor(pOpen, "VAC29 cleanup");
                    Destroyer.DestroyActor(pCorral, "VAC29 cleanup");

                    // ==== V04/V25: Real built Corral PlortCollector full-bag eject -> zero swallow/duplication ====
                    LandPlotModel cModel = scene.GameModel.GetLandPlotModel(rPlot.id);
                    SiloStorage storage = corral.GetComponentInChildren<SiloStorage>(true);
                    bool inserted = storage != null && storage.MaybeAddIdentifiable(Identifiable.Id.ROCK_PLORT);
                    VerifyV29(inserted, "V04/V25 inserted 1 ROCK_PLORT into real corral PlortCollector");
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
                    // Guest with FULL 4-slot bag requests plot take from collector!
                    GuestBag fullCollectorBag = new GuestBag();
                    FillBag4SlotsFull(fullCollectorBag, test.session);
                    // (Ensure ROCK_PLORT is at cap so collector ejects physically into world!)
                    FillBagSameSpeciesFull(fullCollectorBag, test.session, Identifiable.Id.ROCK_PLORT, cap);
                    test.bags[2UL] = fullCollectorBag;
                    long ejectedId = 0;
                    Vector3 ejectedPos = Vector3.zero;
                    WorldSyncFrame takeReq = new WorldSyncFrame
                    {
                        Session = test.session,
                        Action = WorldSyncAction.RequestPlotTake,
                        Location = rPlot.id,
                        State = (byte)(((int)SiloStorage.StorageType.PLORT << 4) | 0)
                    };
                    guestAv.Apply(new WorldFrame { X = takeStand.x, Y = takeStand.y, Z = takeStand.z, Sequence = ++pseq, Region = 0 }, Time.realtimeSinceStartup);
                    bool ejected = test.worldSync.HandleGuestPlotTake(scene, takeReq, guestAv, out ejectedId, out ejectedPos);
                    Debug.Log("[VAC29] V04_V25_STAND catcher=" + (plortCatcher == null ? "null" : plortCatcher.name + "@" + plortCatcher.transform.position) +
                        " takeStand=" + takeStand + " dist=" + (plortCatcher == null ? -1f : Vector3.Distance(takeStand, plortCatcher.transform.position)));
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
                    Debug.Log("[VAC29] V04_V25_COLLECTOR ejected=" + ejected + " ejectedId=" + ejectedId +
                        " slot=" + slotBefore + "->" + slotAfter + " spawnedWorldRocks=" + newRockCount +
                        " guestRockBag=" + V29BagCount(fullCollectorBag, test.session, Identifiable.Id.ROCK_PLORT));
                    VerifyV29(ejected && slotBefore - slotAfter == 1 && newRockCount == 1,
                        "V04/V25 collector ejected 1 physical ROCK_PLORT when guest bag full (slot " + slotBefore + "->" + slotAfter + ", spawned=" + newRockCount + ")");

                    send(new byte[] { V29Done });
                }
                else
                {
                    GuestVacuumActive = true;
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
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V29HostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[VAC29] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { V29GuestReady });

                    bool done = false;
                    dl = Time.realtimeSinceStartup + 85f;
                    while (!done)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref r); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V29Done) { done = true; break; }
                        }
                        if (Time.realtimeSinceStartup > dl) throw new TimeoutException("[VAC29] guest timeout");
                        yield return null;
                    }
                    test.entities.Clear(true);
                }
            }
            finally
            {
                if (guestAv != null) guestAv.Remove();
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }
    }
}
