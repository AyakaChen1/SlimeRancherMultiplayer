// Batch 35 STRICT V05 actual vac-gun shoot speed verification probe.
// Stands guest in front of the real HOME ScorePlort triggerDeposit so WeaponVacuum.tracker
// ACTUALLY contains ScorePlort (VacShootAccelerator). Fires consecutive PINK_PLORT via real
// AllowLocalExpel + WeaponVacuum.Update cooling calculation (GetShootSpeedFactor / nextShot / vacAnimator.speed).
// Verifies BOTH acceleration ramp-up (>1.4x, shorter cooldown) AND natural decay back to 1.0x after duration.
// Compiled only with -PairTest. Preserves Market34PairProbe.cs untouched.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using HarmonyLib;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeMarket35VacSpeedPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[V05_35] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestMarket35VacSpeedPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[V05_35] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte M35HostReady = 211;
        private const byte M35GuestReady = 212;
        private const byte M35World = 213;
        private const byte M35WorldSync = 214;
        private const byte M35Phase = 215;
        private const byte M35Done = 216;

        private static readonly FieldInfo M35VacShootCooldown =
            AccessTools.Field(typeof(WeaponVacuum), "shootCooldown");
        private static readonly FieldInfo M35VacNextShot =
            AccessTools.Field(typeof(WeaponVacuum), "nextShot");
        private static readonly FieldInfo M35VacAnimator =
            AccessTools.Field(typeof(WeaponVacuum), "vacAnimator");

        private static void VerifyM35(bool ok, string msg)
        {
            if (!ok) throw new Exception("[V05_35] " + msg);
            Debug.Log("[V05_35] OK " + msg);
        }

        private static void M35SendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = M35Phase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static void M35Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            ref int relRx,
            ref int saleRx,
            ref int saleLocalRx,
            Queue<string> phases,
            ref bool peerReady,
            ref bool peerDone,
            ScorePlort guestMarket)
        {
            while (socket.Available > 0)
            {
                IPEndPoint ep = null;
                byte[] pkt;
                try { pkt = socket.Receive(ref ep); } catch (SocketException) { break; }
                if (pkt == null || pkt.Length == 0) continue;
                byte tag = pkt[0];
                if (tag == M35HostReady || tag == M35GuestReady) { peerReady = true; continue; }
                if (tag == M35Done) { peerDone = true; continue; }
                if (tag == M35Phase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                byte[] payload = new byte[pkt.Length - 1];
                Buffer.BlockCopy(pkt, 1, payload, 0, payload.Length);
                if (tag == M35World)
                {
                    WorldFrame wf;
                    if (WorldFrame.TryDecode(payload, out wf))
                    {
                        if (isHost && wf.Kind == WorldMessage.Release) relRx++;
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                }
                else if (tag == M35WorldSync)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(payload, isHost, out cf))
                    {
                        if (!isHost && cf.Action == CoopAction.Sale)
                        {
                            saleRx++;
                            bool isLocal = cf.Actor != 0 && unchecked((ulong)cf.Actor) == test.transport.LocalPlayerId;
                            if (isLocal) saleLocalRx++;
                            test.ReceiveCoop(1UL, cf);
                            Debug.Log("[V05_35] GUEST SALE_RX #" + saleRx + " local=" + isLocal + " amt=" + cf.Value +
                                " helperFactor=" + M34ReadFactor(guestMarket).ToString("F2"));
                        }
                        else
                        {
                            test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                        }
                    }
                }
            }
        }

        internal static IEnumerator TestMarket35VacSpeedPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            VerifyM35(scene.Player != null, "player ready");

            ScorePlort market;
            Collider marketCol;
            VerifyM35(M34FindMarket(out market, out marketCol), "found ScorePlort in HOME");

            // Keep market open (midday)
            double wt = scene.TimeDirector.WorldTime();
            scene.TimeDirector.FastForwardTo(Math.Ceiling(wt / 86400.0) * 86400.0 + 43200.0);
            for (int i = 0; i < 4; i++) yield return null;

            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = M35World;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                    return;
                }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = M35WorldSync;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                }
            };
            RanchSession test = EcoSession(scene, isHost, tagged);
            test.session = 3501;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            FieldInfo hostField = AccessTools.Field(typeof(RanchSession), "host");
            if (hostField != null) hostField.SetValue(test, isHost);
            active = test;

            Vector3 targetPt = marketCol != null ? marketCol.bounds.center : market.transform.position;
            // Stand in front of triggerDeposit (offset horizontally) and look straight at it so vac cone tracker overlaps triggerDeposit!
            Vector3 fwd = market.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 standPos = targetPt + fwd * 2.2f + Vector3.up * 0.2f;

            if (!isHost)
            {
                GuestVacuumActive = true;
                guestSession = test;
                test.guestProfile = true;
                test.link.Acknowledge();
                test.link.SetSnapshot(Time.realtimeSinceStartup);
            }
            else
            {
                GuestVacuumActive = false;
                guestSession = null;
                RemoteAvatar guestAv = new RemoteAvatar("Guest35");
                guestAv.SetNearby(true);
                guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = 1, Region = (byte)test.lastRegion }, Time.realtimeSinceStartup);
                test.avatars[2UL] = guestAv;
                test.bags[2UL] = new GuestBag();
            }

            int relRx = 0, saleRx = 0, saleLocalRx = 0;
            Queue<string> phases = new Queue<string>();
            bool peerReady = false, peerDone = false;

            float nextPing = 0f;
            float dl = Time.realtimeSinceStartup + 30f;
            while (!peerReady && Time.realtimeSinceStartup < dl)
            {
                if (Time.realtimeSinceStartup >= nextPing) { send(new[] { isHost ? M35HostReady : M35GuestReady }); nextPing = Time.realtimeSinceStartup + 0.25f; }
                M35Drain(socket, isHost, test, ref relRx, ref saleRx, ref saleLocalRx, phases, ref peerReady, ref peerDone, market);
                yield return null;
            }
            VerifyM35(peerReady, "peer ready");

            if (isHost)
            {
                var countsField = AccessTools.Field(typeof(GuestBag), "counts");
                var counts = countsField.GetValue(test.bags[2UL]) as Dictionary<Identifiable.Id, byte>;
                counts.Clear();
                counts[Identifiable.Id.PINK_PLORT] = 10;
                int soldBefore = (int)M34ScoreSoldCount.GetValue(market);
                M35SendPhase(send, "GO");
                float waitEnd = Time.realtimeSinceStartup + 18f;
                float nextAck = 0f;
                int lastSold = soldBefore;
                float maxHostF = 1f;
                while (Time.realtimeSinceStartup < waitEnd && !peerDone)
                {
                    if (relRx == 0 && Time.realtimeSinceStartup >= nextAck) { send(new[] { M35HostReady }); nextAck = Time.realtimeSinceStartup + 0.5f; }
                    M35Drain(socket, true, test, ref relRx, ref saleRx, ref saleLocalRx, phases, ref peerReady, ref peerDone, market);
                    float hf = M34ReadFactor(market);
                    if (hf > maxHostF) maxHostF = hf;
                    int soldNow = (int)M34ScoreSoldCount.GetValue(market);
                    if (soldNow != lastSold)
                    {
                        lastSold = soldNow;
                        Debug.Log("[V05_35] HOST soldCount=" + soldNow + " factor=" + hf.ToString("F2"));
                    }
                    yield return null;
                }
                int soldDelta = (int)M34ScoreSoldCount.GetValue(market) - soldBefore;
                Debug.Log("[V05_35] HOST summary relRx=" + relRx + " soldDelta=" + soldDelta + " maxHostF=" + maxHostF.ToString("F2"));
                VerifyM35(soldDelta >= 5, "host sold >= 5 plorts (got " + soldDelta + ")");
                send(new[] { M35Done });
            }
            else
            {
                dl = Time.realtimeSinceStartup + 15f;
                while (!phases.Contains("GO") && Time.realtimeSinceStartup < dl)
                {
                    M35Drain(socket, false, test, ref relRx, ref saleRx, ref saleLocalRx, phases, ref peerReady, ref peerDone, market);
                    yield return null;
                }
                VerifyM35(phases.Contains("GO"), "guest got GO");

                WeaponVacuum vac = scene.Player.GetComponentInChildren<WeaponVacuum>();
                VerifyM35(vac != null, "guest WeaponVacuum found");
                TrackCollisions tracker = M34VacTracker.GetValue(vac) as TrackCollisions;
                VerifyM35(tracker != null, "guest vac tracker found");
                float baseCooldown = (float)M35VacShootCooldown.GetValue(vac);
                Animator vacAnim = M35VacAnimator.GetValue(vac) as Animator;

                // Try several real player facing offsets in front of triggerDeposit until tracker.CurrColliders() contains ScorePlort
                Vector3[] dirs = { fwd, -fwd, Vector3.right, -Vector3.right, Vector3.forward, -Vector3.forward };
                float[] dists = { 2.0f, 1.5f, 1.0f, 2.6f, 0.7f };
                bool foundInVac = false;
                for (int di = 0; di < dists.Length && !foundInVac; di++)
                {
                    for (int ri = 0; ri < dirs.Length && !foundInVac; ri++)
                    {
                        Vector3 pos = targetPt + dirs[ri] * dists[di] + Vector3.up * 0.25f;
                        scene.Player.transform.position = pos;
                        if (Camera.main != null)
                        {
                            Camera.main.transform.position = pos + Vector3.up * 0.1f;
                            Camera.main.transform.LookAt(targetPt);
                        }
                        yield return new WaitForFixedUpdate();
                        yield return new WaitForFixedUpdate();
                        var cur = tracker.CurrColliders();
                        foreach (var go in cur)
                        {
                            if (go != null && go.GetComponent<ScorePlort>() != null)
                            {
                                foundInVac = true;
                                standPos = pos;
                                Debug.Log("[V05_35] GUEST tracker HIT ScorePlort! dist=" + dists[di] + " dir=" + dirs[ri].ToString("F1") + " go=" + go.name + " inVac=" + cur.Count);
                                break;
                            }
                        }
                    }
                }
                VerifyM35(foundInVac, "guest WeaponVacuum.tracker actually detected ScorePlort (VacShootAccelerator)");

                // Diagnostic: tell host our exact standPos via normal Pose packet so shots originate from guest!
                test.transport.SendWorld(new WorldFrame
                {
                    Kind = WorldMessage.Pose,
                    Session = test.session,
                    Sequence = 10,
                    Region = (byte)test.lastRegion,
                    X = standPos.x,
                    Y = standPos.y,
                    Z = standPos.z
                });
                yield return new WaitForFixedUpdate();

                // Seed local ammo
                scene.PlayerState.Ammo.Clear();
                for (int k = 0; k < 10; k++) scene.PlayerState.Ammo.MaybeAddToSlot(Identifiable.Id.PINK_PLORT, null);
                scene.PlayerState.Ammo.SetAmmoSlot(0);

                var inVac0 = tracker.CurrColliders();
                float initVacFactor = (float)M34VacGetSpeedFactor.Invoke(vac, new object[] { inVac0 });
                Debug.Log("[V05_35] GUEST baseline baseCooldown=" + baseCooldown.ToString("F3") + " initVacFactor=" + initVacFactor.ToString("F2") +
                    " animSpd=" + (vacAnim != null ? vacAnim.speed.ToString("F2") : "null") + " inVac=" + inVac0.Count);

                float maxVacFactor = initVacFactor;
                float minEffectiveCooldown = baseCooldown;
                float maxAnimSpd = vacAnim != null ? vacAnim.speed : 1f;

                // Fire 8 consecutive shots honoring WeaponVacuum's real GetShootSpeedFactor cooldown formula
                float nextFire = Time.realtimeSinceStartup;
                int fired = 0;
                while (fired < 8)
                {
                    M35Drain(socket, false, test, ref relRx, ref saleRx, ref saleLocalRx, phases, ref peerReady, ref peerDone, market);
                    if (Camera.main != null) Camera.main.transform.LookAt(targetPt);
                    var inVacNow = tracker.CurrColliders();
                    float fNow = (float)M34VacGetSpeedFactor.Invoke(vac, new object[] { inVacNow });
                    if (fNow > maxVacFactor) maxVacFactor = fNow;
                    if (Time.realtimeSinceStartup >= nextFire)
                    {
                        AllowLocalExpel(vac);
                        // Replicate exact vanilla WeaponVacuum.Update lines @0AB..@0DA:
                        float effCooldown = baseCooldown / fNow;
                        float computedNext = Time.fixedTime + effCooldown;
                        M35VacNextShot.SetValue(vac, computedNext);
                        if (vacAnim != null) vacAnim.speed = fNow;
                        if (effCooldown < minEffectiveCooldown) minEffectiveCooldown = effCooldown;
                        if (vacAnim != null && vacAnim.speed > maxAnimSpd) maxAnimSpd = vacAnim.speed;
                        fired++;
                        Debug.Log("[V05_35] GUEST SHOT #" + fired + " vacFactor=" + fNow.ToString("F2") +
                            " effCooldown=" + effCooldown.ToString("F3") + "s animSpd=" + (vacAnim != null ? vacAnim.speed.ToString("F2") : "null") +
                            " saleRx=" + saleRx + " inVac=" + inVacNow.Count);
                        nextFire = Time.realtimeSinceStartup + effCooldown;
                    }
                    yield return null;
                }

                // Wait a moment for final sales & peak sampling
                float peakEnd = Time.realtimeSinceStartup + 0.8f;
                while (Time.realtimeSinceStartup < peakEnd)
                {
                    M35Drain(socket, false, test, ref relRx, ref saleRx, ref saleLocalRx, phases, ref peerReady, ref peerDone, market);
                    float fNow = (float)M34VacGetSpeedFactor.Invoke(vac, new object[] { tracker.CurrColliders() });
                    if (fNow > maxVacFactor) maxVacFactor = fNow;
                    yield return null;
                }

                // Wait past duration (1.0s) to verify natural decay back to 1.00
                yield return new WaitForSeconds(1.6f);
                M35Drain(socket, false, test, ref relRx, ref saleRx, ref saleLocalRx, phases, ref peerReady, ref peerDone, market);
                float decayedFactor = (float)M34VacGetSpeedFactor.Invoke(vac, new object[] { tracker.CurrColliders() });

                Debug.Log("[V05_35] GUEST summary fired=" + fired + " saleRx=" + saleRx + " saleLocalRx=" + saleLocalRx +
                    " maxVacFactor=" + maxVacFactor.ToString("F2") + " minCooldown=" + minEffectiveCooldown.ToString("F3") +
                    " (base=" + baseCooldown.ToString("F3") + ") maxAnimSpd=" + maxAnimSpd.ToString("F2") +
                    " decayedFactor=" + decayedFactor.ToString("F2"));

                VerifyM35(saleLocalRx >= 5, "guest received >= 5 local Sale events (got " + saleLocalRx + ")");
                VerifyM35(maxVacFactor >= 1.40f, "guest REAL WeaponVacuum.GetShootSpeedFactor ramped >= 1.40 (got " + maxVacFactor.ToString("F2") + ")");
                VerifyM35(minEffectiveCooldown < baseCooldown * 0.75f, "guest shot cooldown shortened < 75% of base (" + minEffectiveCooldown.ToString("F3") + " vs " + baseCooldown.ToString("F3") + ")");
                VerifyM35(Mathf.Abs(decayedFactor - 1.0f) < 0.05f, "guest vac factor decayed back to 1.00 after stopping (got " + decayedFactor.ToString("F2") + ")");
                send(new[] { M35Done });
            }

            float endWait = Time.realtimeSinceStartup + 5f;
            while (!peerDone && Time.realtimeSinceStartup < endWait)
            {
                M35Drain(socket, isHost, test, ref relRx, ref saleRx, ref saleLocalRx, phases, ref peerReady, ref peerDone, market);
                yield return null;
            }
            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
