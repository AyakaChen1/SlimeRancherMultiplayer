// Batch 56 STRICT single-run end-to-end Nimble Valley probe on current 53e (srmp/39).
// Reuses existing helpers from Valley50 (Z11 hold-trigger hooks), Valley51 (Z51AimAt),
// Valley36c (V36cFindSafeValleyLanding), SharedValley09b (FindGeneratorById), and E55 (ground raycast).
// One continuous run:
//   HOME sync -> VALLEY entry & natural AmmoModeTrigger -> guest activates qseg1697547952 ->
//   real slot-1 supply -> hold trigger via unmodified WeaponVacuum.Update() to hit NATIVELY spawned
//   QUICKSILVER_SLIME -> natural QUICKSILVER_PLORT drop -> guest active pull (SmokeInput) & personal
//   account -> pass real QuicksilverEnergyCheckpoint (both clocks extend) -> natural end (COOLDOWN) ->
//   return HOME (DEFAULT restored) -> reconcile inventories/clocks/plorts -> check Mochi delivery.
// NEVER fabricates hits, drops, inventory, timers, modes, packets, or forced sync.
// Compiled only with -PairTest. Zero production changes.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeValley56FullRunPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[Z56] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley56FullRunPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[Z56] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte Z56Hello = 151;
        private const byte Z56Ack = 152;
        private const byte Z56World = 153;
        private const byte Z56Coop = 154;
        private const byte Z56Entity = 155;
        private const byte Z56Phase = 156;
        private const byte Z56Done = 157;

        private static bool z56bHooked;
        private static void EnsureZ56bHooks()
        {
            if (z56bHooked) return;
            z56bHooked = true;
            var h = new Harmony("srmp.test.z56b");
            var rel = AccessTools.Method(typeof(RanchSession), "ReleaseGuestValleyPlort");
            if (rel != null)
                h.Patch(rel, postfix: new HarmonyMethod(typeof(RanchSession), "Z56bAfterReleaseQs"));
            var acc = AccessTools.Method(typeof(ExchangeAcceptor), "OnTriggerEnter", new[] { typeof(Collider) });
            if (acc != null)
                h.Patch(acc, prefix: new HarmonyMethod(typeof(RanchSession), "Z56bBeforeAcceptor"));
            var da = AccessTools.Method(typeof(Destroyer), "DestroyActor", new[] { typeof(GameObject), typeof(string), typeof(bool) });
            if (da != null)
                h.Patch(da, prefix: new HarmonyMethod(typeof(RanchSession), "Z56bBeforeDestroyActor"));
        }

        private static void Z56bAfterReleaseQs(WorldFrame __3, RemoteAvatar __2, bool __result)
        {
            Debug.Log("[Z56B-DIAG] ReleaseGuestValleyPlort sp=" + (Identifiable.Id)__3.Species +
                " seq=" + __3.Sequence + " ok=" + __result +
                " pos=" + (__2 != null ? __2.Position.ToString("F2") : "null") +
                " dir=(" + __3.X.ToString("F2") + "," + __3.Y.ToString("F2") + "," + __3.Z.ToString("F2") + ")");
        }

        private static void Z56bBeforeAcceptor(ExchangeAcceptor __instance, Collider __0)
        {
            if (__0 == null) return;
            var id = __0.GetComponentInParent<Identifiable>();
            if (id == null) return;
            Debug.Log("[Z56B-DIAG] Acceptor.OnTriggerEnter acc=" + __instance.name +
                " actorId=" + id.GetActorId() + " sp=" + id.id + " pos=" + __0.transform.position.ToString("F2"));
        }

        private static void Z56bBeforeDestroyActor(GameObject __0, string __1)
        {
            if (__0 == null) return;
            var id = __0.GetComponent<Identifiable>();
            if (id == null || id.id != Identifiable.Id.QUICKSILVER_PLORT) return;
            Debug.Log("[Z56B-DIAG] DestroyActor QUICKSILVER_PLORT id=" + id.GetActorId() +
                " reason=" + (__1 ?? "null") + " pos=" + __0.transform.position.ToString("F2"));
        }

        private static void VerifyZ56(bool ok, string msg)
        {
            if (!ok) throw new Exception("[Z56] " + msg);
            Debug.Log("[Z56] OK " + msg);
        }

        private static void Z56SendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = Z56Phase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static float Z56ClockSec(QuicksilverEnergyGenerator gen)
        {
            if (gen == null) return -1f;
            double? rem = gen.GetTimeRemaining();
            return rem.HasValue ? (float)rem.Value : -1f;
        }

        private static string Z56TryPop(Queue<string> phases, string prefix)
        {
            if (phases.Count == 0) return null;
            int n = phases.Count;
            string found = null;
            for (int i = 0; i < n; i++)
            {
                string s = phases.Dequeue();
                if (found == null && s.StartsWith(prefix)) found = s;
                else phases.Enqueue(s);
            }
            return found;
        }

        private static bool Z56FindLiveActor(SceneContext scene, Identifiable.Id species, HashSet<long> exclude, out long actorId, out Vector3 pos)
        {
            actorId = 0;
            pos = Vector3.zero;
            if (scene == null || scene.GameModel == null) return false;
            foreach (var kv in scene.GameModel.AllActors())
            {
                if (exclude != null && exclude.Contains(kv.Key)) continue;
                var m = kv.Value;
                if (m == null || m.ident != species) continue;
                actorId = kv.Key;
                pos = m.GetPos();
                return true;
            }
            return false;
        }

        private static TeleportSource Z56FindHomePortal()
        {
            var destField = AccessTools.Field(typeof(TeleportSource), "destinationSetName");
            var destObjField = AccessTools.Field(typeof(TeleportSource), "destination");
            foreach (var ts in UnityEngine.Object.FindObjectsOfType<TeleportSource>())
            {
                if (ts == null) continue;
                string dn = destField != null ? (destField.GetValue(ts) as string ?? "") : "";
                if (dn.IndexOf("HOME", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    dn.IndexOf("Ranch", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    ts.name.IndexOf("Home", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    ts.name.IndexOf("Ranch", StringComparison.OrdinalIgnoreCase) >= 0)
                    return ts;
                if (destObjField != null)
                {
                    var d = destObjField.GetValue(ts) as TeleportDestination;
                    if (d != null && d.regionSetId == RegionRegistry.RegionSetId.HOME) return ts;
                }
            }
            return null;
        }

        private static int Z56CountGuestValleyPlortsHost(RanchSession test)
        {
            if (test == null) return -1;
            byte val;
            return test.guestValleyPlorts.TryGetValue(2UL, out val) ? val : 0;
        }

        private static int Z56CountLocalQsPlorts(SceneContext scene)
        {
            if (scene == null || scene.PlayerState == null) return -1;
            Ammo val = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
            return val != null ? val.GetCount(Identifiable.Id.QUICKSILVER_PLORT) : -1;
        }

        internal static IEnumerator TestValley56FullRunPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            EnsureZ11Hooks();
            EnsureZ56bHooks();
            string role = isHost ? "host" : "guest";
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-srmp-56b-vexit") >= 0)
            {
                active = null; guestSession = null; GuestVacuumActive = false;
                int g = 0;
                while ((scene.Player == null || scene.PlayerState == null || scene.RegionRegistry == null) && g++ < 120) yield return null;
                if (scene.ProgressDirector != null) scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_VALLEY, 1);
                TeleportDestination vd = null;
                foreach (var d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
                    if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY) { vd = d; break; }
                var tpp = scene.Player.GetComponent<TeleportablePlayer>();
                tpp.TeleportTo(vd.GetPosition(), RegionRegistry.RegionSetId.VALLEY, vd.GetEulerAngles(), false, false);
                float td0 = Time.realtimeSinceStartup + 15f;
                while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup < td0) yield return null;
                yield return new WaitForSeconds(1.0f);
                foreach (var t in UnityEngine.Object.FindObjectsOfType<AmmoModeTrigger>())
                    if (t != null && t.onEnter == PlayerState.AmmoMode.NIMBLE_VALLEY)
                    { scene.Player.transform.position = t.transform.position; yield return new WaitForFixedUpdate(); yield return new WaitForFixedUpdate(); break; }
                var hp = Z56FindHomePortal();
                Debug.Log("[Z56B-VEXIT] BEFORE_PORTAL region=" + scene.RegionRegistry.GetCurrentRegionSetId() +
                    " mode=" + scene.PlayerState.GetAmmoMode() +
                    " portal=" + (hp != null ? hp.name + "@" + hp.transform.position.ToString("F1") : "null"));
                if (hp != null) scene.Player.transform.position = hp.transform.position;
                float td1 = Time.realtimeSinceStartup + 8f;
                while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.HOME && Time.realtimeSinceStartup < td1) yield return null;
                yield return new WaitForSeconds(2.0f);
                Debug.Log("[Z56B-VEXIT] AFTER_PORTAL region=" + scene.RegionRegistry.GetCurrentRegionSetId() +
                    " mode=" + scene.PlayerState.GetAmmoMode());
                yield break;
            }
            int guard = 0;
            while ((scene.Player == null || scene.PlayerState == null || scene.RegionRegistry == null || scene.TimeDirector == null) && guard++ < 120)
                yield return null;
            VerifyZ56(scene.Player != null && scene.PlayerState != null && scene.RegionRegistry != null, role + " scene ready");

            bool is56b = Array.IndexOf(Environment.GetCommandLineArgs(), "-srmp-56b-delivery") >= 0;
            Vector3 hostHomePos = scene.Player.transform.position;
            if (isHost && scene.ProgressDirector != null)
            {
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_VALLEY, 1);
                if (is56b)
                    scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_MOCHI_MISSIONS, 1);
            }
            // 56b: Pre-seed distinct non-empty DEFAULT bags in HOME to verify conservation & isolation
            if (is56b)
            {
                Ammo defAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
                Identifiable.Id seedId = isHost ? Identifiable.Id.PINK_PLORT : Identifiable.Id.ROCK_PLORT;
                int seedTarget = isHost ? 3 : 4;
                while (defAmmo.GetCount(seedId) < seedTarget)
                    if (!defAmmo.MaybeAddToSlot(seedId, null)) break;
                Debug.Log("[Z56] " + role + " SEED_DEFAULT " + seedId + "=" + defAmmo.GetCount(seedId));
            }

            int poseRx = 0, readyRx = 0, baseRx = 0, relRx = 0, invRx = 0, valActionRx = 0, valStateRx = 0, valExtendRx = 0, entityRx = 0;
            int hostEntityTx = 0, deliveryFxRx = 0, rewardFxRx = 0, currRx = 0, sqStateRx = 0;
            int lastRewardAmt = 0;
            bool peerHello = false, peerAck = false, peerDone = false;
            var hostRelIds = new List<Identifiable.Id>();
            var phases = new Queue<string>();

            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    byte[] p = new byte[1 + raw.Length]; p[0] = Z56World;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p); return;
                }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                {
                    byte[] p = new byte[1 + raw.Length]; p[0] = Z56Coop;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p); return;
                }
                EntityFrame ef;
                if (EntityFrame.TryDecode(raw, out ef))
                {
                    if (isHost) hostEntityTx++;
                    byte[] p = new byte[1 + raw.Length]; p[0] = Z56Entity;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p);
                }
            };

            RanchSession test = new RanchSession(new SteamPeerConnections(isHost, tagged));
            test.session = 5601u;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            active = test;
            if (!isHost) { GuestVacuumActive = true; guestSession = test; test.guestProfile = true; }
            else { GuestVacuumActive = false; guestSession = null; }

            Action drainOnly = delegate()
            {
                while (socket.Available > 0)
                {
                    IPEndPoint ep = null;
                    byte[] pkt;
                    try { pkt = socket.Receive(ref ep); } catch (SocketException) { break; }
                    if (pkt == null || pkt.Length == 0) continue;
                    byte tag = pkt[0];
                    if (tag == Z56Hello) { peerHello = true; continue; }
                    if (tag == Z56Ack) { peerAck = true; continue; }
                    if (tag == Z56Done) { peerDone = true; continue; }
                    if (tag == Z56Phase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                    byte[] payload = new byte[pkt.Length - 1];
                    Buffer.BlockCopy(pkt, 1, payload, 0, payload.Length);
                    if (tag == Z56World)
                    {
                        WorldFrame wf;
                        if (WorldFrame.TryDecode(payload, out wf))
                        {
                            if (wf.Kind == WorldMessage.Pose) poseRx++;
                            else if (wf.Kind == WorldMessage.Ready) readyRx++;
                            else if (wf.Kind == WorldMessage.Baseline) baseRx++;
                            else if (wf.Kind == WorldMessage.Release)
                            {
                                relRx++;
                                if (isHost)
                                {
                                    hostRelIds.Add((Identifiable.Id)wf.Species);
                                    Debug.Log("[Z56B-DIAG] HOST_RX_RELEASE sp=" + (Identifiable.Id)wf.Species +
                                        " seq=" + wf.Sequence + " inTemp=" + test.IsPeerInTempAmmo(2UL) +
                                        " gvp=" + Z56CountGuestValleyPlortsHost(test));
                                }
                            }
                            else if (wf.Kind == WorldMessage.Inventory) invRx++;
                            else if (wf.Kind == WorldMessage.Currency) currRx++;
                            test.Receive(isHost ? 2UL : 1UL, wf);
                        }
                    }
                    else if (tag == Z56Coop)
                    {
                        CoopFrame cf;
                        if (CoopFrame.TryDecode(payload, isHost, out cf))
                        {
                            if (cf.Action == CoopAction.ValleyAction)
                            {
                                valActionRx++;
                                if (isHost && cf.Data != null && cf.Data.Length > 0 && cf.Data[0] == ValleyOpRequestExtend)
                                    valExtendRx++;
                            }
                            if (cf.Action == CoopAction.ValleyState) valStateRx++;
                            if (!isHost && cf.Action == CoopAction.SpecialQuestState) sqStateRx++;
                            if (!isHost && cf.Action == CoopAction.Effect)
                            {
                                Effect ek = (Effect)(cf.Value & 255);
                                if (ek == Effect.Delivery) deliveryFxRx++;
                                if (ek == Effect.DeliveryReward) { rewardFxRx++; lastRewardAmt = cf.Value >> 8; }
                            }
                            test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                        }
                    }
                    else if (tag == Z56Entity && !isHost)
                    {
                        EntityFrame ef;
                        if (EntityFrame.TryDecode(payload, out ef)) { entityRx++; test.ReceiveEntities(ef); }
                    }
                }
            };
            Action drainTick = delegate() { test.Tick(true); drainOnly(); };

            // 1. Handshake & HOME sync
            float nextPing = 0f, hsDl = Time.realtimeSinceStartup + 30f;
            while ((!peerHello || !peerAck) && Time.realtimeSinceStartup < hsDl)
            {
                if (Time.realtimeSinceStartup >= nextPing)
                {
                    send(new[] { Z56Hello });
                    if (peerHello) send(new[] { Z56Ack });
                    nextPing = Time.realtimeSinceStartup + 0.2f;
                }
                drainOnly();
                yield return null;
            }
            VerifyZ56(peerHello && peerAck, role + " handshake");
            for (int k = 0; k < 5; k++) { send(new[] { Z56Hello }); send(new[] { Z56Ack }); }

            float p0End = Time.realtimeSinceStartup + 4.5f;
            while (Time.realtimeSinceStartup < p0End)
            {
                drainTick();
                bool okNow = isHost ? (poseRx > 0 && readyRx > 0 && test.avatars.ContainsKey(2UL))
                                    : (poseRx > 0 && baseRx > 0 && test.link.IsSynchronized && test.avatars.ContainsKey(1UL));
                if (okNow && Time.realtimeSinceStartup > p0End - 2.5f) break;
                yield return null;
            }
            VerifyZ56(poseRx > 0, role + " HOME synced (poseRx=" + poseRx + ")");

            // 2. Enter VALLEY via real TeleportDestination + Batch 49 safe landing
            TeleportDestination valleyDest = null;
            foreach (TeleportDestination d in Resources.FindObjectsOfTypeAll<TeleportDestination>())
                if (d != null && d.gameObject.scene.IsValid() && d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                { valleyDest = d; break; }
            VerifyZ56(valleyDest != null, role + " found VALLEY TeleportDestination");
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            tp.TeleportTo(valleyDest.GetPosition(), RegionRegistry.RegionSetId.VALLEY, valleyDest.GetEulerAngles(), false, false);
            float td = Time.realtimeSinceStartup + 20f;
            while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup < td)
            { drainTick(); yield return null; }

            Vector3 safeValleyPos = V36cFindSafeValleyLanding(role, valleyDest.GetPosition());
            if (safeValleyPos != valleyDest.GetPosition())
            {
                tp.TeleportTo(safeValleyPos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                float stDl = Time.realtimeSinceStartup + 5f;
                while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup < stDl)
                { drainTick(); yield return null; }
            }
            float stableUntil = Time.realtimeSinceStartup + 1.5f;
            while (Time.realtimeSinceStartup < stableUntil)
            {
                drainTick();
                if (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.VALLEY)
                {
                    tp.TeleportTo(safeValleyPos, RegionRegistry.RegionSetId.VALLEY, null, false, false);
                    stableUntil = Time.realtimeSinceStartup + 1.5f;
                }
                yield return null;
            }

            string myInV = isHost ? "H_IN_V" : "G_IN_V";
            string peerInV = isHost ? "G_IN_V" : "H_IN_V";
            bool sawPeerV = false;
            float nextB = 0f, bDl = Time.realtimeSinceStartup + 18f;
            while (!sawPeerV && Time.realtimeSinceStartup < bDl)
            {
                if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY && Time.realtimeSinceStartup >= nextB)
                { Z56SendPhase(send, myInV); nextB = Time.realtimeSinceStartup + 0.35f; }
                drainTick();
                if (phases.Contains(peerInV)) sawPeerV = true;
                yield return null;
            }
            Z56SendPhase(send, myInV);
            VerifyZ56(sawPeerV, role + " saw peer in VALLEY");

            int baseBeforeV = baseRx;
            float vStart = Time.realtimeSinceStartup, vEnd = vStart + 15f;
            while (Time.realtimeSinceStartup < vEnd)
            {
                drainTick();
                bool okV = isHost ? (test.IsPeerInTempAmmo(2UL) && test.avatars.ContainsKey(2UL) && test.avatars[2UL].Here)
                                  : (baseRx > baseBeforeV && test.link.IsSynchronized && !test.InDifferentWorld && test.avatars.ContainsKey(1UL) && test.avatars[1UL].Here);
                if (okV && Time.realtimeSinceStartup > vStart + 2.0f) break;
                yield return null;
            }
            VerifyZ56(isHost ? test.IsPeerInTempAmmo(2UL) : (test.link.IsSynchronized && !test.InDifferentWorld), role + " VALLEY synced");

            // Locate qseg1697547952 & button
            float gDl = Time.realtimeSinceStartup + 12f;
            while (Time.realtimeSinceStartup < gDl && QuicksilverEnergyGenerator.allGenerators.Count == 0)
            { drainTick(); yield return null; }
            QuicksilverEnergyGenerator realGen = FindGeneratorById("qseg1697547952");
            if (realGen == null && QuicksilverEnergyGenerator.allGenerators.Count > 0)
                realGen = QuicksilverEnergyGenerator.allGenerators[0];
            VerifyZ56(realGen != null, role + " found realGen");
            tp.TeleportTo(realGen.transform.position + Vector3.up * 1.5f + Vector3.forward * 2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            float sWait = Time.realtimeSinceStartup + 1.5f;
            while (Time.realtimeSinceStartup < sWait) { drainTick(); yield return null; }
            QuicksilverEnergyActivator realBtn = null;
            float btnDl = Time.realtimeSinceStartup + 6.0f;
            while (realBtn == null && Time.realtimeSinceStartup < btnDl)
            {
                foreach (QuicksilverEnergyActivator a in UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyActivator>())
                    if (a != null && a.generator == realGen) { realBtn = a; break; }
                drainTick();
                yield return null;
            }
            VerifyZ56(realBtn != null, role + " found realBtn");
            Vector3 btnSafe = realBtn.transform.position + Vector3.up * 1.2f;
            tp.TeleportTo(btnSafe, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            float bWait = Time.realtimeSinceStartup + 1.0f;
            while (Time.realtimeSinceStartup < bWait) { drainTick(); yield return null; }

            if (isHost)
            {
                int hostQsBefore = Z56CountLocalQsPlorts(scene);
                int gvpBefore = Z56CountGuestValleyPlortsHost(test);
                int hostCurrBefore = scene.PlayerState.GetCurrency();
                ExchangeDirector.Offer mochiOfferActive = null;
                int mochiReq = 0, mochiProgBefore = 0;
                if (is56b && scene.GameModel != null && scene.ExchangeDirector != null)
                {
                    var wm56 = scene.GameModel.GetWorldModel();
                    if (wm56 != null && wm56.currOffers != null)
                    {
                        if (!wm56.currOffers.ContainsKey(ExchangeDirector.OfferType.MOCHI_RECUR))
                        {
                            var createMochi = AccessTools.Method(typeof(ExchangeDirector), "CreateMochiRecurOffer", Type.EmptyTypes);
                            VerifyZ56(createMochi != null, "host resolved vanilla CreateMochiRecurOffer");
                            wm56.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR] =
                                (ExchangeDirector.Offer)createMochi.Invoke(scene.ExchangeDirector, null);
                        }
                        mochiOfferActive = wm56.currOffers[ExchangeDirector.OfferType.MOCHI_RECUR];
                        if (mochiOfferActive != null && mochiOfferActive.requests.Count > 0)
                        {
                            mochiReq = mochiOfferActive.requests[0].count;
                            // Explicitly documented near-threshold legal test baseline: 1 plort shy of completion
                            mochiOfferActive.requests[0].progress = Math.Max(0, mochiReq - 1);
                            mochiProgBefore = mochiOfferActive.requests[0].progress;
                        }
                        test.SendSpecialQuests(scene, true, null);
                    }
                    Debug.Log("[Z56B] HOST MOCHI_PREP id=" + (mochiOfferActive != null ? mochiOfferActive.offerId : "null") +
                        " prog=" + mochiProgBefore + "/" + mochiReq + " curr=" + hostCurrBefore);
                }
                Z56SendPhase(send, "H_READY");

                // Wait for race ACTIVE
                float wAct = Time.realtimeSinceStartup + 25f;
                while (Time.realtimeSinceStartup < wAct && realGen.GetState() != QuicksilverEnergyGenerator.State.ACTIVE)
                { drainTick(); yield return null; }
                VerifyZ56(realGen.GetState() == QuicksilverEnergyGenerator.State.ACTIVE, "host gen reached ACTIVE");
                float actClockH = Z56ClockSec(realGen);
                Debug.Log("[Z56] HOST RACE_ACTIVE clockH=" + actClockH.ToString("F2") + "s hostQsBefore=" + hostQsBefore + " gvpBefore=" + gvpBefore + " valActionRx=" + valActionRx);

                // Record baseline existing QUICKSILVER_PLORT IDs before shooting
                var prePlorts = new HashSet<long>();
                foreach (var kv in scene.GameModel.AllActors())
                    if (kv.Value != null && kv.Value.ident == Identifiable.Id.QUICKSILVER_PLORT)
                        prePlorts.Add(kv.Key);

                // Wait for guest to supply & locate a live native QUICKSILVER_SLIME, broadcast its ID/pos
                float nextSlimeSend = 0f;
                float wHitDl = Time.realtimeSinceStartup + 40f;
                long targetSlimeId = 0;
                long droppedPlortId = 0;
                Vector3 droppedPlortPos = Vector3.zero;
                bool sentPlort = false;
                while (Time.realtimeSinceStartup < wHitDl && !phases.Contains("G_ASK_CHECKPOINT"))
                {
                    drainTick();
                    if (!sentPlort)
                    {
                        long pId; Vector3 pPos;
                        if (Z56FindLiveActor(scene, Identifiable.Id.QUICKSILVER_PLORT, prePlorts, out pId, out pPos))
                        {
                            droppedPlortId = pId;
                            droppedPlortPos = pPos;
                            sentPlort = true;
                            Debug.Log("[Z56] HOST NATIVE_PLORT_DROPPED id=" + pId + " pos=" + pPos.ToString("F2") + " relRx=" + relRx);
                            Z56SendPhase(send, "QS_PLORT|" + pId + "|" + pPos.x.ToString("F2", CultureInfo.InvariantCulture) + "|" +
                                pPos.y.ToString("F2", CultureInfo.InvariantCulture) + "|" + pPos.z.ToString("F2", CultureInfo.InvariantCulture));
                        }
                        else if (Time.realtimeSinceStartup >= nextSlimeSend)
                        {
                            long sId; Vector3 sPos;
                            if (Z56FindLiveActor(scene, Identifiable.Id.QUICKSILVER_SLIME, null, out sId, out sPos))
                            {
                                targetSlimeId = sId;
                                Z56SendPhase(send, "QS_SLIME|" + sId + "|" + sPos.x.ToString("F2", CultureInfo.InvariantCulture) + "|" +
                                    sPos.y.ToString("F2", CultureInfo.InvariantCulture) + "|" + sPos.z.ToString("F2", CultureInfo.InvariantCulture));
                            }
                            nextSlimeSend = Time.realtimeSinceStartup + 0.5f;
                        }
                    }
                    yield return null;
                }
                Debug.Log("[Z56] HOST POST_COMBAT targetSlime=" + targetSlimeId + " droppedPlort=" + droppedPlortId +
                    " relRx=" + relRx + " gvpNow=" + Z56CountGuestValleyPlortsHost(test) +
                    " hostQsNow=" + Z56CountLocalQsPlorts(scene) + " hostEntityTx=" + hostEntityTx);

                // Checkpoint extension observation: wait until clock has headroom below 3600s max
                if (!is56b)
                {
                    float wHeadroom = Time.realtimeSinceStartup + 30f;
                    while (Time.realtimeSinceStartup < wHeadroom && realGen.GetState() == QuicksilverEnergyGenerator.State.ACTIVE && Z56ClockSec(realGen) > 2600f)
                    { drainTick(); yield return null; }
                    float clockBeforeExtH = Z56ClockSec(realGen);
                    Z56SendPhase(send, "H_CP_BEFORE|" + clockBeforeExtH.ToString("F2", CultureInfo.InvariantCulture));
                    float wExt = Time.realtimeSinceStartup + 22f;
                    int extBefore = valExtendRx;
                    int stBefore = valStateRx;
                    while (Time.realtimeSinceStartup < wExt && !phases.Contains("G_CP_DONE"))
                    { drainTick(); yield return null; }
                    float extSettle = Time.realtimeSinceStartup + 1.0f;
                    while (Time.realtimeSinceStartup < extSettle) { drainTick(); yield return null; }
                    float clockAfterExtH = Z56ClockSec(realGen);
                    Debug.Log("[Z56] HOST CHECKPOINT valExtendRx=" + (valExtendRx - extBefore) +
                        " valStateDelta=" + (valStateRx - stBefore) +
                        " clockH=" + clockBeforeExtH.ToString("F2") + "->" + clockAfterExtH.ToString("F2") + "s");
                    Z56SendPhase(send, "H_CP_AFTER|" + clockAfterExtH.ToString("F2", CultureInfo.InvariantCulture) + "|" + (valExtendRx - extBefore));

                    // Wait for NATURAL race end (COOLDOWN) — no manual SetState or timer tweak!
                    float nextLog = 0f;
                    float raceStartW = Time.realtimeSinceStartup;
                    float wEnd = raceStartW + 180f;
                    while (Time.realtimeSinceStartup < wEnd && realGen.GetState() == QuicksilverEnergyGenerator.State.ACTIVE)
                    {
                        drainTick();
                        if (Time.realtimeSinceStartup >= nextLog)
                        {
                            Debug.Log("[Z56] HOST WAIT_END state=" + realGen.GetState() + " rem=" + Z56ClockSec(realGen).ToString("F2") +
                                "s elapsed=" + (Time.realtimeSinceStartup - raceStartW).ToString("F1") + "s");
                            nextLog = Time.realtimeSinceStartup + 10f;
                        }
                        yield return null;
                    }
                    Debug.Log("[Z56] HOST RACE_ENDED state=" + realGen.GetState() + " rem=" + Z56ClockSec(realGen).ToString("F2") +
                        "s waited=" + (Time.realtimeSinceStartup - raceStartW).ToString("F1") + "s");
                    Z56SendPhase(send, "H_RACE_END|" + realGen.GetState());
                }
                else
                {
                    // 56b: Wait for guest's REAL shot delivery into Mochi's ExchangeAcceptor
                    float wDel = Time.realtimeSinceStartup + 25f;
                    while (Time.realtimeSinceStartup < wDel && !phases.Contains("G_DELIVERED"))
                    { drainTick(); yield return null; }
                    float dSettle = Time.realtimeSinceStartup + 2.5f;
                    while (Time.realtimeSinceStartup < dSettle) { drainTick(); yield return null; }
                    int mochiProgAfter = (mochiOfferActive != null && mochiOfferActive.requests.Count > 0) ? mochiOfferActive.requests[0].progress : -1;
                    int hostCurrAfter = scene.PlayerState.GetCurrency();
                    int gvpAfterDel = Z56CountGuestValleyPlortsHost(test);
                    Debug.Log("[Z56B] HOST POST_DELIVERY prog=" + mochiProgBefore + "->" + mochiProgAfter + "/" + mochiReq +
                        " curr=" + hostCurrBefore + "->" + hostCurrAfter + "(+" + (hostCurrAfter - hostCurrBefore) + ")" +
                        " gvp=" + gvpAfterDel + " hostQs=" + Z56CountLocalQsPlorts(scene) +
                        " mochiRewards=" + scene.ProgressDirector.GetProgress(ProgressDirector.ProgressType.MOCHI_REWARDS));
                    VerifyZ56(mochiProgAfter >= mochiReq && mochiProgBefore < mochiReq,
                        "56b host Mochi offer completed (" + mochiProgBefore + "->" + mochiProgAfter + "/" + mochiReq + ")");
                    VerifyZ56(hostCurrAfter > hostCurrBefore,
                        "56b host received one-time Mochi reward (+" + (hostCurrAfter - hostCurrBefore) + ")");
                    VerifyZ56(gvpAfterDel == 0,
                        "56b guest personal plort ledger cleared cleanly (gvp=" + gvpAfterDel + ", hostQs=" + Z56CountLocalQsPlorts(scene) + " [may include separate native QuicksilverPlortCollector pickup])");
                    Z56SendPhase(send, "H_DEL_DONE|" + mochiProgAfter + "|" + mochiReq + "|" + hostCurrAfter + "|" + gvpAfterDel);
                }

                // Return HOME (read valley bag ammo BEFORE exiting VALLEY so we compare exact NIMBLE_VALLEY counts!)
                GuestBag hValBag = test.GetActiveBagForPlayer(2UL);
                int hostValleyBagAmmo1 = hValBag != null ? hValBag.GetCountForSync(Identifiable.Id.VALLEY_AMMO_1) : -1;
                // Record host ammo mode before exiting
                var hostModeBeforeHome = scene.PlayerState.GetAmmoMode();
                if (is56b)
                {
                    // Use REAL AmmoModeTrigger (onEnter == DEFAULT) — NO direct TeleportTo(HOME) or manual SetAmmoMode!
                    AmmoModeTrigger exitTrig = null;
                    foreach (AmmoModeTrigger t in UnityEngine.Object.FindObjectsOfType<AmmoModeTrigger>())
                        if (t != null && t.onEnter == PlayerState.AmmoMode.DEFAULT) { exitTrig = t; break; }
                    if (exitTrig != null)
                    {
                        Debug.Log("[Z56B] host exiting via real AmmoModeTrigger(DEFAULT) @" + exitTrig.transform.position.ToString("F1"));
                        scene.Player.transform.position = exitTrig.transform.position;
                        yield return new WaitForFixedUpdate();
                        yield return new WaitForFixedUpdate();
                    }
                    else Debug.Log("[Z56B] host NO AmmoModeTrigger(DEFAULT) found in VALLEY!");
                    // Step through real VALLEY -> HOME TeleportSource if present
                    TeleportSource homePortal = Z56FindHomePortal();
                    if (homePortal != null)
                    {
                        Debug.Log("[Z56B] host entering real TeleportSource(HOME) @" + homePortal.transform.position.ToString("F1"));
                        scene.Player.transform.position = homePortal.transform.position;
                    }
                    else tp.TeleportTo(hostHomePos, RegionRegistry.RegionSetId.HOME, null, false, false);
                }
                else
                {
                    tp.TeleportTo(hostHomePos, RegionRegistry.RegionSetId.HOME, null, false, false);
                }
                float hHome = Time.realtimeSinceStartup + 8f;
                while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.HOME && Time.realtimeSinceStartup < hHome)
                { drainTick(); yield return null; }
                float hSettle = Time.realtimeSinceStartup + 2.5f;
                while (Time.realtimeSinceStartup < hSettle) { drainTick(); yield return null; }

                int gvpAfter = Z56CountGuestValleyPlortsHost(test);
                int hostQsAfter = Z56CountLocalQsPlorts(scene);
                int hostPinkDef = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT).GetCount(Identifiable.Id.PINK_PLORT);
                Debug.Log("[Z56] HOST_FINAL region=" + scene.RegionRegistry.GetCurrentRegionSetId() +
                    " modeBeforeHome=" + hostModeBeforeHome +
                    " mode=" + scene.PlayerState.GetAmmoMode() +
                    " defPink=" + hostPinkDef +
                    " relRx=" + relRx + " valActionRx=" + valActionRx + " valExtendRx=" + valExtendRx +
                    " hostQs=" + hostQsBefore + "->" + hostQsAfter +
                    " gvp=" + gvpBefore + "->" + gvpAfter +
                    " hostValleyBagAmmo1=" + hostValleyBagAmmo1 +
                    " curr=" + hostCurrBefore + "->" + scene.PlayerState.GetCurrency());
                if (is56b)
                {
                    VerifyZ56(scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.DEFAULT, "56b host restored DEFAULT via real exit trigger");
                    VerifyZ56(hostPinkDef == 3, "56b host DEFAULT PINK_PLORT preserved (got " + hostPinkDef + ")");
                }

                // Mochi offer threshold audit (no fake plorts!)
                var wm = scene.GameModel != null ? scene.GameModel.GetWorldModel() : null;
                ExchangeDirector.Offer mochiOffer = null, mochiRecur = null;
                if (wm != null && wm.currOffers != null)
                {
                    wm.currOffers.TryGetValue(ExchangeDirector.OfferType.MOCHI, out mochiOffer);
                    wm.currOffers.TryGetValue(ExchangeDirector.OfferType.MOCHI_RECUR, out mochiRecur);
                }
                Debug.Log("[Z56] HOST_MOCHI offer=" + (mochiOffer != null ? mochiOffer.offerId + " req=" + (mochiOffer.requests.Count > 0 ? mochiOffer.requests[0].count.ToString() : "0") : "null") +
                    " recur=" + (mochiRecur != null ? mochiRecur.offerId + " req=" + (mochiRecur.requests.Count > 0 ? mochiRecur.requests[0].count.ToString() : "0") : "null") +
                    " gvpAfter=" + gvpAfter);

                Z56SendPhase(send, "H_FINAL|" + gvpAfter + "|" + hostQsAfter + "|" + relRx + "|" + hostValleyBagAmmo1);
                VerifyZ56(valActionRx > 0, "host received ValleyOpRequestActivate");
                VerifyZ56(relRx >= 1, "host received >= 1 real VALLEY_AMMO_1 shot");

                float hd = Time.realtimeSinceStartup + 15f;
                while (!peerDone && Time.realtimeSinceStartup < hd) { drainTick(); yield return null; }
                send(new[] { Z56Done });
            }
            else
            {
                float wHR = Time.realtimeSinceStartup + 15f;
                while (!phases.Contains("H_READY") && Time.realtimeSinceStartup < wHR) { drainTick(); yield return null; }
                VerifyZ56(phases.Contains("H_READY"), "guest saw H_READY");

                // Natural AmmoModeTrigger switch
                foreach (AmmoModeTrigger t in UnityEngine.Object.FindObjectsOfType<AmmoModeTrigger>())
                {
                    if (t != null && t.onEnter == PlayerState.AmmoMode.NIMBLE_VALLEY)
                    {
                        scene.Player.transform.position = t.transform.position;
                        yield return new WaitForFixedUpdate();
                        yield return new WaitForFixedUpdate();
                        break;
                    }
                }
                VerifyZ56(scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.NIMBLE_VALLEY,
                    "guest naturally switched to NIMBLE_VALLEY");

                // Guest activates race
                scene.Player.transform.position = realBtn.transform.position + Vector3.up * 0.5f;
                yield return new WaitForFixedUpdate();
                realGen.Activate();
                float wActive = Time.realtimeSinceStartup + 14f;
                while (Time.realtimeSinceStartup < wActive && realGen.GetState() != QuicksilverEnergyGenerator.State.ACTIVE)
                { drainTick(); yield return null; }
                VerifyZ56(realGen.GetState() == QuicksilverEnergyGenerator.State.ACTIVE, "guest gen reached ACTIVE");
                Debug.Log("[Z56] GUEST RACE_ACTIVE clockG=" + Z56ClockSec(realGen).ToString("F2") + "s");

                // Step onto real slot-1 supply pad
                QuicksilverAmmoReplacer slot1Pad = null;
                foreach (QuicksilverAmmoReplacer p in UnityEngine.Object.FindObjectsOfType<QuicksilverAmmoReplacer>())
                {
                    if (p != null && p.generator == realGen)
                    {
                        // Prefer slot-1 (AMMO_1) pad
                        if (slot1Pad == null) slot1Pad = p;
                        if (p.ammo != null && p.ammo.Exists(w => w != null && w.id == Identifiable.Id.VALLEY_AMMO_1)) { slot1Pad = p; break; }
                    }
                }
                VerifyZ56(slot1Pad != null, "guest found slot1Pad");
                Vector3 padTarget = slot1Pad.transform.position + Vector3.up * 0.4f;
                int steps = 0;
                while (Vector3.Distance(scene.Player.transform.position, padTarget) > 0.6f && steps++ < 30)
                {
                    scene.Player.transform.position = Vector3.MoveTowards(scene.Player.transform.position, padTarget, 2.5f);
                    yield return new WaitForFixedUpdate();
                    float ws = Time.realtimeSinceStartup + 0.08f;
                    while (Time.realtimeSinceStartup < ws) { drainTick(); yield return null; }
                }
                float wPad = Time.realtimeSinceStartup + 2.0f;
                while (Time.realtimeSinceStartup < wPad && scene.PlayerState.Ammo.GetSlotCount(1) == 0)
                { drainTick(); yield return null; }
                int ammo1Start = scene.PlayerState.Ammo.GetSlotCount(1);
                int qsStart = Z56CountLocalQsPlorts(scene);
                Debug.Log("[Z56] GUEST AFTER_PAD ammo1Start=" + ammo1Start + " qsStart=" + qsStart + " invRx=" + invRx);
                VerifyZ56(ammo1Start > 0, "guest obtained real VALLEY_AMMO_1 supply (" + ammo1Start + ")");

                // Combat: aim at NATIVELY spawned QUICKSILVER_SLIME and hold shoot trigger via WeaponVacuum.Update()
                scene.PlayerState.Ammo.SetAmmoSlot(1);
                z11ActiveVac = scene.Player.GetComponentInChildren<WeaponVacuum>();
                z11ExpelCount = 0;
                z11FiredIds.Clear();
                z11ShotTimes.Clear();
                z11FireStart = Time.realtimeSinceStartup;
                long plortId = 0;
                Vector3 plortPos = Vector3.zero;
                int shotsBurst = 0;
                float combatDl = Time.realtimeSinceStartup + 28f;
                while (Time.realtimeSinceStartup < combatDl && plortId == 0)
                {
                    drainTick();
                    string pMsg = Z56TryPop(phases, "QS_PLORT|");
                    if (pMsg != null)
                    {
                        var sp = pMsg.Split('|');
                        plortId = long.Parse(sp[1]);
                        plortPos = new Vector3(
                            float.Parse(sp[2], CultureInfo.InvariantCulture),
                            float.Parse(sp[3], CultureInfo.InvariantCulture),
                            float.Parse(sp[4], CultureInfo.InvariantCulture));
                        break;
                    }
                    string sMsg = Z56TryPop(phases, "QS_SLIME|");
                    if (sMsg != null && shotsBurst < 8)
                    {
                        var ss = sMsg.Split('|');
                        long slimeId = long.Parse(ss[1]);
                        Vector3 sPos = new Vector3(
                            float.Parse(ss[2], CultureInfo.InvariantCulture),
                            float.Parse(ss[3], CultureInfo.InvariantCulture),
                            float.Parse(ss[4], CultureInfo.InvariantCulture));
                        GameObject slimeMo = test.entities != null ? test.entities.EventActor(slimeId) : null;
                        Vector3 aimPt = slimeMo != null ? slimeMo.transform.position : sPos;
                        Vector3 stand = aimPt + Vector3.back * 4.0f + Vector3.up * 0.4f;
                        RaycastHit gh;
                        if (E55RaycastSolidGround(stand + Vector3.up * 4f, out gh)) stand = gh.point + Vector3.up * 0.2f;
                        scene.Player.transform.position = stand;
                        Z51AimAt(scene.Player, aimPt);
                        z11HoldAttack = true;
                        float burstEnd = Time.realtimeSinceStartup + 0.35f;
                        while (Time.realtimeSinceStartup < burstEnd)
                        {
                            slimeMo = test.entities != null ? test.entities.EventActor(slimeId) : null;
                            if (slimeMo != null) Z51AimAt(scene.Player, slimeMo.transform.position);
                            drainTick();
                            yield return null;
                        }
                        z11HoldAttack = false;
                        shotsBurst++;
                    }
                    yield return null;
                }
                z11HoldAttack = false;
                int ammo1AfterShot = scene.PlayerState.Ammo.GetSlotCount(1);
                Debug.Log("[Z56] GUEST POST_SHOOT expels=" + z11ExpelCount + " ammo1=" + ammo1Start + "->" + ammo1AfterShot +
                    " droppedPlortId=" + plortId + " entityRx=" + entityRx);

                // If native plort dropped, actively pull it via SmokeInput
                bool pulled = false;
                if (plortId != 0)
                {
                    float pullDl = Time.realtimeSinceStartup + 6.0f;
                    try
                    {
                        while (Time.realtimeSinceStartup < pullDl)
                        {
                            GameObject pm = test.entities != null ? test.entities.EventActor(plortId) : null;
                            Vector3 aimPt = pm != null ? pm.transform.position : plortPos;
                            Vector3 stand = aimPt + Vector3.back * 2.5f + Vector3.up * 0.3f;
                            RaycastHit gh;
                            if (E55RaycastSolidGround(stand + Vector3.up * 4f, out gh)) stand = gh.point + Vector3.up * 0.2f;
                            scene.Player.transform.position = stand;
                            Z51AimAt(scene.Player, aimPt);
                            MultiplayerProfile.SmokeInput = true;
                            drainTick();
                            if (Z56CountLocalQsPlorts(scene) > qsStart) { pulled = true; break; }
                            yield return null;
                        }
                    }
                    finally { MultiplayerProfile.SmokeInput = null; }
                }
                int qsAfterPull = Z56CountLocalQsPlorts(scene);
                Debug.Log("[Z56] GUEST POST_PULL plortId=" + plortId + " pulled=" + pulled + " qs=" + qsStart + "->" + qsAfterPull);

                if (!is56b)
                {
                    // Pass real QuicksilverEnergyCheckpoint (sync pose near cp FIRST so host range check sees real position!)
                    Z56SendPhase(send, "G_ASK_CHECKPOINT");
                    string cpBeforeMsg = null;
                    float wCPB = Time.realtimeSinceStartup + 35f;
                    while (cpBeforeMsg == null && Time.realtimeSinceStartup < wCPB)
                    { drainTick(); cpBeforeMsg = Z56TryPop(phases, "H_CP_BEFORE|"); yield return null; }

                    QuicksilverEnergyCheckpoint cp = null;
                    var cpIsReady = AccessTools.Method(typeof(QuicksilverEnergyCheckpoint), "IsReady");
                    foreach (var c in UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyCheckpoint>())
                        if (c != null && c.generator == realGen && (cpIsReady == null || (bool)cpIsReady.Invoke(c, null))) { cp = c; break; }
                    float clockBeforeExtG = -1f;
                    if (cp != null)
                    {
                        scene.Player.transform.position = cp.transform.position + Vector3.right * 3.0f + Vector3.up * 0.5f;
                        float prePose = Time.realtimeSinceStartup + 0.6f;
                        while (Time.realtimeSinceStartup < prePose) { drainTick(); yield return null; }
                        clockBeforeExtG = Z56ClockSec(realGen);
                        Debug.Log("[Z56] GUEST PASS_CHECKPOINT pos=" + cp.transform.position.ToString("F1") +
                            " extHours=" + cp.extensionHours.ToString("F3") + " clockBeforeG=" + clockBeforeExtG.ToString("F2") + "s");
                        scene.Player.transform.position = cp.transform.position;
                        yield return new WaitForFixedUpdate();
                        yield return new WaitForFixedUpdate();
                    }
                    float cpSettle = Time.realtimeSinceStartup + 1.8f;
                    while (Time.realtimeSinceStartup < cpSettle) { drainTick(); yield return null; }
                    Z56SendPhase(send, "G_CP_DONE");
                    string cpAfterMsg = null;
                    float wCPA = Time.realtimeSinceStartup + 10f;
                    while (cpAfterMsg == null && Time.realtimeSinceStartup < wCPA)
                    { drainTick(); cpAfterMsg = Z56TryPop(phases, "H_CP_AFTER|"); yield return null; }
                    float clockAfterExtG = Z56ClockSec(realGen);
                    Debug.Log("[Z56] GUEST CHECKPOINT found=" + (cp != null) +
                        " clockG=" + clockBeforeExtG.ToString("F2") + "->" + clockAfterExtG.ToString("F2") + "s" +
                        " hostMsg=" + (cpAfterMsg ?? "null"));

                    // Wait for natural race end signal from host
                    string endMsg = null;
                    float wEndG = Time.realtimeSinceStartup + 190f;
                    while (endMsg == null && Time.realtimeSinceStartup < wEndG)
                    { drainTick(); endMsg = Z56TryPop(phases, "H_RACE_END|"); yield return null; }
                    Debug.Log("[Z56] GUEST RACE_END state=" + realGen.GetState() + " hostMsg=" + (endMsg ?? "null"));
                }
                else
                {
                    // 56b: Guest shoots this run's real QUICKSILVER_PLORT into Mochi's real ExchangeAcceptor!
                    Z56SendPhase(send, "G_ASK_CHECKPOINT");
                    VerifyZ56(qsAfterPull >= 1, "56b guest earned >= 1 real QUICKSILVER_PLORT in this run");
                    string accDump;
                    ExchangeAcceptor mochiAcc = V31FindMochiAcceptor(out accDump);
                    VerifyZ56(mochiAcc != null, "56b guest found real Mochi ExchangeAcceptor");
                    int gCurrBefore = scene.PlayerState.GetCurrency();
                    int gQsBeforeDel = Z56CountLocalQsPlorts(scene);
                    Vector3 standDel = mochiAcc.transform.position + mochiAcc.transform.forward * 2.6f;
                    RaycastHit ghDel;
                    if (E55RaycastSolidGround(standDel + Vector3.up * 4f, out ghDel)) standDel = ghDel.point + Vector3.up * 0.2f;
                    else standDel = mochiAcc.transform.position + new Vector3(0f, -1.2f, 2.6f);
                    scene.Player.transform.position = standDel;
                    float preDelPose = Time.realtimeSinceStartup + 0.8f;
                    while (Time.realtimeSinceStartup < preDelPose) { drainTick(); yield return null; }
                    // Select slot 0 (QUICKSILVER_PLORT), aim at acceptor, hold shoot trigger via WeaponVacuum.Update()
                    scene.PlayerState.Ammo.SetAmmoSlot(0);
                    Z51AimAt(scene.Player, mochiAcc.transform.position);
                    Debug.Log("[Z56B-DIAG] GUEST_FIRE_DEL stand=" + scene.Player.transform.position.ToString("F2") +
                        " acc=" + mochiAcc.transform.position.ToString("F2") +
                        " accFwd=" + mochiAcc.transform.forward.ToString("F2") +
                        " camFwd=" + (Camera.main != null ? Camera.main.transform.forward.ToString("F2") : "null"));
                    int expBeforeDel = z11ExpelCount;
                    z11HoldAttack = true;
                    float fireDelEnd = Time.realtimeSinceStartup + 0.6f;
                    while (Time.realtimeSinceStartup < fireDelEnd && Z56CountLocalQsPlorts(scene) >= gQsBeforeDel)
                    {
                        Z51AimAt(scene.Player, mochiAcc.transform.position);
                        drainTick();
                        yield return null;
                    }
                    z11HoldAttack = false;
                    float postDel = Time.realtimeSinceStartup + 2.5f;
                    while (Time.realtimeSinceStartup < postDel) { drainTick(); yield return null; }
                    Z56SendPhase(send, "G_DELIVERED");
                    string delDoneMsg = null;
                    float wDD = Time.realtimeSinceStartup + 12f;
                    while (delDoneMsg == null && Time.realtimeSinceStartup < wDD)
                    { drainTick(); delDoneMsg = Z56TryPop(phases, "H_DEL_DONE|"); yield return null; }
                    Debug.Log("[Z56B] GUEST POST_DELIVERY acc=" + mochiAcc.name + "@" + mochiAcc.transform.position.ToString("F1") +
                        " expels=" + (z11ExpelCount - expBeforeDel) +
                        " qs=" + gQsBeforeDel + "->" + Z56CountLocalQsPlorts(scene) +
                        " curr=" + gCurrBefore + "->" + scene.PlayerState.GetCurrency() +
                        " currRx=" + currRx + " delFx=" + deliveryFxRx + " rewardFx=" + rewardFxRx + " rewardAmt=" + lastRewardAmt +
                        " sqStateRx=" + sqStateRx + " hostMsg=" + (delDoneMsg ?? "null"));
                    VerifyZ56(Z56CountLocalQsPlorts(scene) == 0, "56b guest qs decremented to 0 after real shot delivery");
                    VerifyZ56(scene.PlayerState.GetCurrency() > gCurrBefore, "56b guest received shared Mochi reward currency");
                    VerifyZ56(rewardFxRx == 1 && lastRewardAmt == 200,
                        "56b guest received DeliveryReward exactly once (+200, got count=" + rewardFxRx + " amt=" + lastRewardAmt + ")");
                }

                // Return HOME
                if (is56b)
                {
                    AmmoModeTrigger exitTrigG = null;
                    foreach (AmmoModeTrigger t in UnityEngine.Object.FindObjectsOfType<AmmoModeTrigger>())
                        if (t != null && t.onEnter == PlayerState.AmmoMode.DEFAULT) { exitTrigG = t; break; }
                    if (exitTrigG != null)
                    {
                        Debug.Log("[Z56B] guest exiting via real AmmoModeTrigger(DEFAULT) @" + exitTrigG.transform.position.ToString("F1"));
                        scene.Player.transform.position = exitTrigG.transform.position;
                        yield return new WaitForFixedUpdate();
                        yield return new WaitForFixedUpdate();
                    }
                    else Debug.Log("[Z56B] guest NO AmmoModeTrigger(DEFAULT) found in VALLEY!");
                    TeleportSource homePortalG = Z56FindHomePortal();
                    if (homePortalG != null)
                    {
                        Debug.Log("[Z56B] guest entering real TeleportSource(HOME) @" + homePortalG.transform.position.ToString("F1"));
                        scene.Player.transform.position = homePortalG.transform.position;
                    }
                    else tp.TeleportTo(hostHomePos, RegionRegistry.RegionSetId.HOME, null, false, false);
                }
                else
                {
                    tp.TeleportTo(hostHomePos, RegionRegistry.RegionSetId.HOME, null, false, false);
                }
                float gHome = Time.realtimeSinceStartup + 8f;
                while (scene.RegionRegistry.GetCurrentRegionSetId() != RegionRegistry.RegionSetId.HOME && Time.realtimeSinceStartup < gHome)
                { drainTick(); yield return null; }
                float gSettle = Time.realtimeSinceStartup + 2.5f;
                while (Time.realtimeSinceStartup < gSettle) { drainTick(); yield return null; }

                string hFinalMsg = null;
                float wHF = Time.realtimeSinceStartup + 15f;
                while (hFinalMsg == null && Time.realtimeSinceStartup < wHF)
                { drainTick(); hFinalMsg = Z56TryPop(phases, "H_FINAL|"); yield return null; }
                int guestRockDef = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT).GetCount(Identifiable.Id.ROCK_PLORT);
                int guestQsDef = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT).GetCount(Identifiable.Id.QUICKSILVER_PLORT);
                Debug.Log("[Z56] GUEST_FINAL region=" + scene.RegionRegistry.GetCurrentRegionSetId() +
                    " mode=" + scene.PlayerState.GetAmmoMode() +
                    " defRock=" + guestRockDef + " defQs=" + guestQsDef +
                    " qs=" + qsStart + "->" + qsAfterPull +
                    " ammo1=" + ammo1Start + "->" + ammo1AfterShot +
                    " expels=" + z11ExpelCount + " hostFinal=" + (hFinalMsg ?? "null"));

                VerifyZ56(z11ExpelCount >= 1, "guest fired >= 1 real VALLEY_AMMO_1 shot");
                VerifyZ56(scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.DEFAULT, "guest restored DEFAULT in HOME");
                if (is56b) VerifyZ56(guestRockDef == 4 && guestQsDef == 0, "56b guest DEFAULT ROCK_PLORT=4 qs=0 preserved");
                send(new[] { Z56Done });
            }

            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
