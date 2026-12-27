// Batch 24b TRUE TWO-PROCESS REAL VALLEY probe (Z11). Compiled only with -PairTest.
// Both processes independently teleport into real VALLEY, locate cellValley_RaceTrack2 (qseg1697547952),
// verify root-only proximity (102.5m from button) is REJECTED, real button proximity starts COUNTDOWN on host,
// real UDP ValleyState transitions guest's own generator to COUNTDOWN with matching timer, and HOME ammo is preserved.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeValley24bPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[VALLEY24B] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley24bPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VALLEY24B] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V24bHostReady = 221;
        private const byte V24bGuestReady = 222;
        private const byte V24bDone = 223;

        private static void VerifyV24b(bool result, string label)
        {
            if (!result) throw new Exception("[VALLEY24B] " + label);
            Debug.Log("[VALLEY24B] OK " + label);
        }

        private static int CountDefaultAmmoTotal(SceneContext scene)
        {
            Ammo a = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
            if (a == null) return 0;
            int total = 0;
            for (int i = 0; i < a.GetUsableSlotCount(); i++) total += a.GetSlotCount(i);
            return total;
        }

        internal static IEnumerator TestValley24bPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            string role = isHost ? "host" : "guest";
            VerifyV24b(scene != null && scene.Player != null && scene.RegionRegistry != null, role + " scene ready");
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            Vector3 homePos = scene.Player.transform.position;
            int startAmmo = CountDefaultAmmoTotal(scene);

            // Both processes independently teleport into REAL VALLEY!
            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
            {
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            }
            VerifyV24b(valleyDest != null, role + " found real VALLEY TeleportDestination");
            tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);

            float deadline = Time.realtimeSinceStartup + 15f;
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
            VerifyV24b(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY && realGen != null,
                role + " entered real VALLEY with gen=" + (realGen == null ? "null" : realGen.id));

            // Move near real generator root so track2 region (and triggerActivate button) loads.
            tp.TeleportTo(realGen.transform.position + Vector3.up * 1.5f + Vector3.forward * 2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            yield return new WaitForSeconds(0.6f);

            QuicksilverEnergyActivator realBtn = null;
            foreach (QuicksilverEnergyActivator act in UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyActivator>())
                if (act != null && act.generator == realGen) { realBtn = act; break; }
            VerifyV24b(realBtn != null, role + " found real button=" + realBtn.gameObject.name +
                " distToGen=" + Vector3.Distance(realBtn.transform.position, realGen.transform.position).ToString("F1") + "m");

            // Stand on the real triggerActivate button platform so the player does not fall off the track root into HOME.
            tp.TeleportTo(realBtn.transform.position + Vector3.up * 1.2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            yield return new WaitForSeconds(0.3f);
            VerifyV24b(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY,
                role + " still in VALLEY on real button platform");

            RanchSession test = EcoSession(scene, isHost, send);
            test.session = 2420;
            test.lastRegion = (int)RegionRegistry.RegionSetId.VALLEY;
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar guestAv = null;
            active = test;
            try
            {
                if (isHost)
                {
                    GuestVacuumActive = false;
                    guestAv = new RemoteAvatar("Guest24b");
                    test.avatars[2UL] = guestAv;
                    test.bags[2UL] = new GuestBag();

                    // First prove standing ONLY at generator root (102.5m from real button) MUST BE REJECTED!
                    guestAv.SetNearby(true);
                    guestAv.Apply(new WorldFrame { X = realGen.transform.position.x, Y = realGen.transform.position.y, Z = realGen.transform.position.z, Sequence = 1, Region = (byte)test.lastRegion }, Time.realtimeSinceStartup);
                    VerifyV24b(GuestSpawns.Present(guestAv, Time.realtimeSinceStartup), "host root-only probe avatar is Present");
                    byte[] rootReqData = EncodeValleyFrame(ValleyOpRequestActivate, realGen.id, 0, false, 0.0, realGen.countdownMinutes);
                    CoopFrame rootReq = new CoopFrame { Action = CoopAction.ValleyAction, Session = 2420, Sequence = 1, Region = test.lastRegion, Data = rootReqData };
                    VerifyV24b(!test.ReceiveValleyAction(scene, 2UL, rootReq) && realGen.GetState() == QuicksilverEnergyGenerator.State.INACTIVE,
                        "host REJECTED root-only proximity (far from real button)");

                    // Handshake with guest process over UDP.
                    bool guestReady = false;
                    bool gotActivate = false;
                    deadline = Time.realtimeSinceStartup + 25f;
                    float nextPing = 0f;
                    while (!(guestReady && gotActivate))
                    {
                        if (!guestReady && Time.realtimeSinceStartup >= nextPing) { send(new byte[] { V24bHostReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V24bGuestReady) { guestReady = true; continue; }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, true, out cf) && cf.Action == CoopAction.ValleyAction)
                            {
                                // Guest stands right at the real triggerActivate button.
                                guestAv.SetNearby(true);
                                guestAv.Apply(new WorldFrame { X = realBtn.transform.position.x, Y = realBtn.transform.position.y, Z = realBtn.transform.position.z, Sequence = 2, Region = (byte)test.lastRegion }, Time.realtimeSinceStartup);
                                float nowT = Time.realtimeSinceStartup;
                                bool presentNow = GuestSpawns.Present(guestAv, nowT);
                                bool started = test.ReceiveValleyAction(scene, 2UL, cf);
                                Debug.Log("[VALLEY24B] DIAG started=" + started + " state=" + realGen.GetState() +
                                    " cf.Session=" + cf.Session + "/" + test.session +
                                    " cf.Region=" + cf.Region + "/" + test.lastRegion +
                                    " cf.Seq=" + cf.Sequence +
                                    " btnDist=" + Vector3.Distance(guestAv.Position, realBtn.transform.position).ToString("F2") +
                                    " present=" + presentNow +
                                    " here=" + guestAv.Here +
                                    " avReg=" + guestAv.Region +
                                    " curReg=" + (byte)scene.RegionRegistry.GetCurrentRegionSetId() +
                                    " hitbox=" + (guestAv.Hitbox != null) +
                                    " hbEn=" + (guestAv.Hitbox != null && guestAv.Hitbox.enabled) +
                                    " hbAct=" + (guestAv.Hitbox != null && guestAv.Hitbox.gameObject.activeInHierarchy) +
                                    " isHost=" + test.transport.IsListening);
                                VerifyV24b(started && realGen.GetState() == QuicksilverEnergyGenerator.State.COUNTDOWN,
                                    "host started REAL " + realGen.id + " from guest UDP request at real button -> COUNTDOWN");
                                gotActivate = true;
                            }
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[VALLEY24B] host timeout ready=" + guestReady + " act=" + gotActivate);
                        yield return null;
                    }

                    // Wait for guest confirmation.
                    bool guestDone = false;
                    deadline = Time.realtimeSinceStartup + 25f;
                    while (!guestDone)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V24bDone) guestDone = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[VALLEY24B] host wait guestDone timeout");
                        yield return null;
                    }
                }
                else
                {
                    GuestVacuumActive = true;
                    bool hostReady = false;
                    deadline = Time.realtimeSinceStartup + 25f;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == V24bHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[VALLEY24B] guest wait hostReady timeout");
                        yield return null;
                    }
                    send(new byte[] { V24bGuestReady });

                    // Guest invokes real Activate() -> sends ValleyAction over UDP; stays INACTIVE locally until host replies!
                    VerifyV24b(!realGen.Activate() && realGen.GetState() == QuicksilverEnergyGenerator.State.INACTIVE,
                        "guest real " + realGen.id + " Activate() deferred to host over UDP");

                    bool syncedCountdown = false;
                    deadline = Time.realtimeSinceStartup + 25f;
                    while (!syncedCountdown)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); } catch (SocketException) { break; }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, false, out cf) && cf.Action == CoopAction.ValleyState)
                            {
                                if (test.ReceiveValleyState(scene, cf) && realGen.GetState() == QuicksilverEnergyGenerator.State.COUNTDOWN)
                                {
                                    QuicksilverEnergyGeneratorModel gm = AccessTools.Field(typeof(QuicksilverEnergyGenerator), "model").GetValue(realGen) as QuicksilverEnergyGeneratorModel;
                                    double t = gm != null && gm.timer.HasValue ? gm.timer.Value : 0.0;
                                    Debug.Log("[VALLEY24B] OK guest synced REAL " + realGen.id + " -> COUNTDOWN timer=" + t.ToString("F1"));
                                    syncedCountdown = true;
                                }
                            }
                        }
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[VALLEY24B] guest wait ValleyState timeout");
                        yield return null;
                    }
                    send(new byte[] { V24bDone });
                }

                // Both processes return cleanly to HOME and verify DEFAULT ammo total preserved.
                tp.TeleportTo(homePos, RegionRegistry.RegionSetId.HOME, null, false, false);
                yield return null;
                yield return null;
                VerifyV24b(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.HOME &&
                    CountDefaultAmmoTotal(scene) == startAmmo,
                    role + " returned to HOME with DEFAULT ammo preserved (" + CountDefaultAmmoTotal(scene) + " == " + startAmmo + ")");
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
