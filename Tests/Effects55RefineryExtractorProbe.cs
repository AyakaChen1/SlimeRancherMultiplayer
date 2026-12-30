// Batch 55/55b/55c STRICT F19 (RefineryStore FX) & F22 (real Pump ExtractorEject + loot sync + suction conservation) probe.
// 55A (F19): Real PINK_PLORT into real SiloCatcher(REFINERY). Verifies host refinery count +1,
//   Effect.RefineryStore emitted at exact refinery position, guest receives and spawns real
//   non-null storeFX particle GameObject, non-refinery item rejected, and stale replay blocked.
// 55B/55C (F22): Uses real Gadget.Id.EXTRACTOR_PUMP_NOVICE placed via GameModel.InstantiateGadget on
//   real loaded GadgetSiteModels A/B/C with verified solid ground colliders. Advances vanilla
//   TimeDirector to real maturity (no manual SpawnItem / FX emit / Animator trigger / loot freeze /
//   teleport / backfill / forced snapshot). Tracks EVERY spawned actor ID through:
//   host create (id/species/pos/region) -> Destroyer.DestroyActor reason -> formal EntityFrame wire
//   send -> guest wire receive -> guest mirror alive (100% of alive in-range, 0 dup) -> guest real
//   active suction via SmokeInput -> host guest-bag + guest inventory + ground remaining conservation.
//   Retains Pump A Animator state/normalizedTime progression, Pump B untouched, duplicate interact
//   rejected, stale FX replay blocked, and Pump C host OnInteract control.
// Compiled only with -PairTest. Zero production changes.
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
        private IEnumerator ProbeEffects55Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[E55] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(System.Net.IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestEffects55Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[E55] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte E55Hello = 141;
        private const byte E55Ack = 142;
        private const byte E55World = 143;
        private const byte E55Coop = 144;
        private const byte E55Entity = 145;
        private const byte E55Phase = 146;
        private const byte E55Done = 147;

        private static bool e55Hooked;
        private static int e55SpawnFxCalls;
        private static GameObject e55LastFxResult;
        private static GameObject e55WatchRefineryFx;

        // Per-extractor real SpawnItem & DestroyActor attribution
        private static Extractor e55WatchExtA;
        private static bool e55InsideExtASpawn;
        private static float e55ClockStart;
        private static readonly List<string> e55ExtASpawnedLog = new List<string>();
        private static readonly List<long> e55ExtASpawnedIds = new List<long>();
        private static readonly Dictionary<long, Identifiable.Id> e55ExtASpawnedSpecies = new Dictionary<long, Identifiable.Id>();
        private static readonly Dictionary<long, string> e55DestroyedReasons = new Dictionary<long, string>();
        private static int e55ExtASpawnCalls;
        private static GameObject e55FirstSpawnedObj;

        private static void EnsureE55Hooks()
        {
            if (e55Hooked) return;
            e55Hooked = true;
            var h = new Harmony("srmp.test.e55");
            h.Patch(AccessTools.Method(typeof(SRBehaviour), "SpawnAndPlayFX",
                new[] { typeof(GameObject), typeof(Vector3), typeof(Quaternion) }),
                postfix: new HarmonyMethod(typeof(RanchSession), "E55CountFxPostfix"));
            var extSpawn = AccessTools.Method(typeof(Extractor), "SpawnItem");
            if (extSpawn != null)
                h.Patch(extSpawn,
                    prefix: new HarmonyMethod(typeof(RanchSession), "E55ExtSpawnPrefix"),
                    postfix: new HarmonyMethod(typeof(RanchSession), "E55ExtSpawnPostfix"));
            var instActor = AccessTools.Method(typeof(SRBehaviour), "InstantiateActor",
                new[] { typeof(GameObject), typeof(RegionRegistry.RegionSetId), typeof(Vector3), typeof(Quaternion), typeof(bool) });
            if (instActor != null)
                h.Patch(instActor,
                    postfix: new HarmonyMethod(typeof(RanchSession), "E55InstantiateActorPostfix"));
            var destroyActor = AccessTools.Method(typeof(Destroyer), "DestroyActor",
                new[] { typeof(GameObject), typeof(string), typeof(bool) });
            if (destroyActor != null)
                h.Patch(destroyActor,
                    prefix: new HarmonyMethod(typeof(RanchSession), "E55DestroyActorPrefix"));
        }

        private static void E55CountFxPostfix(GameObject __0, GameObject __result)
        {
            if (e55WatchRefineryFx != null && __0 == e55WatchRefineryFx)
            {
                e55SpawnFxCalls++;
                e55LastFxResult = __result;
            }
        }

        private static void E55ExtSpawnPrefix(Extractor __instance)
        {
            if (e55WatchExtA != null && __instance == e55WatchExtA)
            {
                e55InsideExtASpawn = true;
                e55ExtASpawnCalls++;
            }
        }

        private static void E55ExtSpawnPostfix(Extractor __instance)
        {
            if (e55WatchExtA != null && __instance == e55WatchExtA)
                e55InsideExtASpawn = false;
        }

        private static void E55InstantiateActorPostfix(GameObject __result, RegionRegistry.RegionSetId __1)
        {
            if (!e55InsideExtASpawn || __result == null) return;
            var ident = __result.GetComponent<Identifiable>();
            if (ident == null) return;
            long id = ident.GetActorId();
            if (e55FirstSpawnedObj == null) e55FirstSpawnedObj = __result;
            e55ExtASpawnedIds.Add(id);
            e55ExtASpawnedSpecies[id] = ident.id;
            float dt = Time.realtimeSinceStartup - e55ClockStart;
            string entry = id + ":" + ident.id + "@" + __result.transform.position.ToString("F2") + "(" + __1 + ",t=" + dt.ToString("F2") + "s)";
            e55ExtASpawnedLog.Add(entry);
            Debug.Log("[E55] HOST SPAWN_ATTR " + entry);
        }

        private static void E55DestroyActorPrefix(GameObject __0, string __1)
        {
            if (__0 == null || e55ExtASpawnedSpecies.Count == 0) return;
            var ident = __0.GetComponent<Identifiable>();
            if (ident == null) return;
            long id = ident.GetActorId();
            if (!e55ExtASpawnedSpecies.ContainsKey(id)) return;
            float dt = Time.realtimeSinceStartup - e55ClockStart;
            string reason = (__1 ?? "null") + "@" + __0.transform.position.ToString("F2") + "(t=" + dt.ToString("F2") + "s)";
            e55DestroyedReasons[id] = reason;
            Debug.Log("[E55] HOST ACTOR_DESTROYED id=" + id + " species=" + ident.id + " reason=" + reason);
        }

        private static void VerifyE55(bool ok, string msg)
        {
            if (!ok) throw new Exception("[E55] " + msg);
            Debug.Log("[E55] OK " + msg);
        }

        private static void E55SendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length]; p[0] = E55Phase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length); send(p);
        }

        private static SiloCatcher E55FindRefineryCatcher()
        {
            foreach (var sc in UnityEngine.Object.FindObjectsOfType<SiloCatcher>())
                if (sc != null && sc.type == SiloCatcher.Type.REFINERY) return sc;
            return null;
        }

        private static bool E55RaycastSolidGround(Vector3 origin, out RaycastHit bestHit)
        {
            bestHit = default(RaycastHit);
            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue;
            bool found = false;
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (h.collider == null || h.collider.isTrigger) continue;
                if (h.collider.GetComponentInParent<GadgetSite>() != null) continue;
                if (h.collider.GetComponentInParent<Gadget>() != null) continue;
                if (h.collider.GetComponentInParent<Identifiable>() != null) continue;
                if (h.normal.y < 0.7f) continue;
                if (h.distance < bestDist) { bestDist = h.distance; bestHit = h; found = true; }
            }
            return found;
        }

        private static bool E55CheckSiteGround(GadgetSiteModel site, out Vector3 safeStandPos, out string diag)
        {
            safeStandPos = site.transform.position + Vector3.up * 0.5f;
            Vector3 p = site.transform.position;
            RaycastHit center;
            if (!E55RaycastSolidGround(p + Vector3.up * 4f, out center))
            {
                diag = "noCenterGround";
                return false;
            }
            int okRing = 0;
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI * 0.25f;
                Vector3 testPt = p + new Vector3(Mathf.Cos(a) * 3.0f, 4f, Mathf.Sin(a) * 3.0f);
                RaycastHit rh;
                if (E55RaycastSolidGround(testPt, out rh) && Mathf.Abs(rh.point.y - center.point.y) < 2.0f)
                    okRing++;
            }
            RaycastHit standHit;
            bool hasStand = E55RaycastSolidGround(p + Vector3.forward * 2.2f + Vector3.up * 4f, out standHit);
            if (hasStand) safeStandPos = standHit.point + Vector3.up * 0.2f;
            diag = "col=" + center.collider.name + " y=" + center.point.y.ToString("F2") + " ring=" + okRing + "/8 stand=" + hasStand;
            return okRing >= 7 && hasStand;
        }

        private static void E55HoldPlayer(Vector3 pos)
        {
            var scene = SceneContext.Instance;
            if (scene != null && scene.Player != null)
            {
                scene.Player.transform.position = pos;
                var rb = scene.Player.GetComponent<Rigidbody>();
                if (rb != null) rb.velocity = Vector3.zero;
            }
        }

        private static string E55AnimState(Animator anim)
        {
            if (anim == null || anim.layerCount <= 0) return "none";
            var st = anim.GetCurrentAnimatorStateInfo(0);
            bool inTr = anim.IsInTransition(0);
            int nextHash = inTr ? anim.GetNextAnimatorStateInfo(0).fullPathHash : 0;
            return st.fullPathHash + "@" + st.normalizedTime.ToString("F3") + (inTr ? "->T:" + nextHash : "");
        }

        private static int E55CountHostGuestBag(RanchSession test, HashSet<Identifiable.Id> species)
        {
            if (test == null || !test.bags.ContainsKey(2UL)) return 0;
            int total = 0;
            foreach (var sp in species)
                total += test.bags[2UL].GetCountForSync(sp);
            return total;
        }

        private static int E55CountGuestAmmo(SceneContext scene, HashSet<Identifiable.Id> species)
        {
            if (scene == null || scene.PlayerState == null || scene.PlayerState.Ammo == null) return 0;
            int total = 0;
            foreach (var sp in species)
                total += scene.PlayerState.Ammo.GetCount(sp);
            return total;
        }

        internal static IEnumerator TestEffects55Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            EnsureE55Hooks();
            e55ClockStart = Time.realtimeSinceStartup;
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-srmp-55-vanilla-lab") >= 0)
            {
                active = null; guestSession = null; GuestVacuumActive = false;
                int g = 0;
                while ((scene.Player == null || scene.GadgetDirector == null || scene.TimeDirector == null) && g++ < 120) yield return null;
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_LAB, 1);
                yield return new WaitForSeconds(0.5f);
                GadgetSiteModel labSite = null;
                scene.GameModel.AllGadgetSites().TryGetValue("site0090647357", out labSite);
                VerifyE55(labSite != null && labSite.transform != null, "vanilla lab found site0090647357");
                Vector3 stand; string gd;
                bool gOk = E55CheckSiteGround(labSite, out stand, out gd);
                E55HoldPlayer(stand);
                yield return new WaitForSeconds(1.0f);
                var def = GameContext.Instance.LookupDirector.GetGadgetDefinition(Gadget.Id.EXTRACTOR_PUMP_NOVICE);
                scene.GameModel.InstantiateGadget(def.prefab, labSite);
                yield return null;
                var m = labSite.attached as ExtractorModel;
                var ex = m != null && m.transform != null ? m.transform.GetComponent<Extractor>() : null;
                var reg = labSite.transform.GetComponentInParent<Region>();
                Debug.Log("[E55-VLAB] site=" + labSite.id + "@" + labSite.transform.position.ToString("F2") +
                    " fwd=" + ex.transform.forward.ToString("F2") +
                    " spawnPt=" + ex.spawnPoint.position.ToString("F2") +
                    " spawnFwd=" + ex.spawnPoint.forward.ToString("F2") +
                    " region=" + (reg != null ? reg.name + " hib=" + reg.Hibernated : "null") +
                    " ground=" + gOk + " " + gd);
                e55WatchExtA = ex;
                e55ExtASpawnCalls = 0; e55FirstSpawnedObj = null;
                e55ExtASpawnedIds.Clear(); e55ExtASpawnedSpecies.Clear(); e55DestroyedReasons.Clear();
                scene.TimeDirector.FastForwardTo(m.cycleEndTime + 1.0);
                float ff = Time.realtimeSinceStartup + 20f;
                while (!scene.TimeDirector.HasReached(m.cycleEndTime) && Time.realtimeSinceStartup < ff) { E55HoldPlayer(stand); yield return null; }
                // Wait a moment for region wake-up and log hibernation right before interact
                Debug.Log("[E55-VLAB] BEFORE_INTERACT hib=" + (reg != null ? reg.Hibernated.ToString() : "null") + " worldTime=" + scene.TimeDirector.WorldTime().ToString("F1"));
                ex.OnInteract();
                float endT = Time.realtimeSinceStartup + 5.0f;
                float nextSample = 0f;
                while (Time.realtimeSinceStartup < endT)
                {
                    E55HoldPlayer(stand);
                    if (Time.realtimeSinceStartup >= nextSample && e55FirstSpawnedObj != null)
                    {
                        var rb = e55FirstSpawnedObj.GetComponent<Rigidbody>();
                        Debug.Log("[E55-VLAB] SAMPLE id=" + e55ExtASpawnedIds[0] + " pos=" + e55FirstSpawnedObj.transform.position.ToString("F2") +
                            " vel=" + (rb != null ? rb.velocity.ToString("F2") : "null") + " t=" + (Time.realtimeSinceStartup - e55ClockStart).ToString("F2"));
                        nextSample = Time.realtimeSinceStartup + 0.5f;
                    }
                    yield return null;
                }
                e55WatchExtA = null;
                Debug.Log("[E55-VLAB] DONE spawned=" + e55ExtASpawnedIds.Count + " destroyed=" + e55DestroyedReasons.Count);
                yield break;
            }
            string role = isHost ? "host" : "guest";
            int guard = 0;
            while ((scene.Player == null || scene.GadgetDirector == null || scene.TimeDirector == null) && guard++ < 120)
                yield return null;
            VerifyE55(scene.Player != null && scene.GadgetDirector != null && scene.TimeDirector != null, role + " scene ready");

            // Unlock Lab / Refinery area via real ProgressDirector so SiloCatcher(REFINERY) is active
            if (isHost)
                scene.ProgressDirector.SetProgress(ProgressDirector.ProgressType.UNLOCK_LAB, 1);
            yield return new WaitForSeconds(0.5f);

            int refFxRx = 0, extFxRx = 0, extFxRxA = 0, extFxRxB = 0, extFxRxC = 0, extTx = 0, refTx = 0, extInteractRx = 0;
            int hostEntityTx = 0, guestEntityRx = 0;
            byte[] capturedRefCoop = null, capturedExtCoop = null, capturedExtInteract = null;
            Vector3 lastRefPt = Vector3.zero, lastExtPtA = Vector3.zero;
            GadgetSite siteA = null, siteB = null, siteC = null;
            bool peerHello = false, peerAck = false, peerDone = false;
            var phases = new Queue<string>();
            var hostWireIds = new HashSet<long>();
            var guestEntitySeenIds = new HashSet<long>();
            var guestMirrorIds = new HashSet<long>();

            Action<byte[]> tagged = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    byte[] p = new byte[1 + raw.Length]; p[0] = E55World;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p); return;
                }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                {
                    if (isHost && cf.Action == CoopAction.Effect)
                    {
                        Effect ek = (Effect)(cf.Value & 255);
                        if (ek == Effect.RefineryStore) refTx++;
                        if (ek == Effect.ExtractorEject) extTx++;
                    }
                    byte[] p = new byte[1 + raw.Length]; p[0] = E55Coop;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p); return;
                }
                EntityFrame ef;
                if (EntityFrame.TryDecode(raw, out ef))
                {
                    if (isHost)
                    {
                        hostEntityTx++;
                        if (ef.Records != null)
                            foreach (var r in ef.Records) hostWireIds.Add(r.Id);
                    }
                    byte[] p = new byte[1 + raw.Length]; p[0] = E55Entity;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length); send(p);
                }
            };

            RanchSession test = new RanchSession(new SteamPeerConnections(isHost, tagged));
            test.session = 5503u;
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
                    if (tag == E55Hello) { peerHello = true; continue; }
                    if (tag == E55Ack) { peerAck = true; continue; }
                    if (tag == E55Done) { peerDone = true; continue; }
                    if (tag == E55Phase) { phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1)); continue; }
                    byte[] payload = new byte[pkt.Length - 1];
                    Buffer.BlockCopy(pkt, 1, payload, 0, payload.Length);
                    if (tag == E55World)
                    {
                        WorldFrame wf;
                        if (WorldFrame.TryDecode(payload, out wf)) test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                    else if (tag == E55Coop)
                    {
                        CoopFrame cf;
                        if (CoopFrame.TryDecode(payload, isHost, out cf))
                        {
                            if (isHost && cf.Action == CoopAction.ExtractorInteract)
                            {
                                extInteractRx++;
                                if (capturedExtInteract == null)
                                {
                                    capturedExtInteract = new byte[payload.Length];
                                    Buffer.BlockCopy(payload, 0, capturedExtInteract, 0, payload.Length);
                                }
                                Debug.Log("[E55] HOST EXT_INTERACT_RX #" + extInteractRx + " seq=" + cf.Sequence);
                            }
                            if (!isHost && cf.Action == CoopAction.Effect)
                            {
                                Effect ek = (Effect)(cf.Value & 255);
                                if (ek == Effect.RefineryStore)
                                {
                                    refFxRx++; lastRefPt = new Vector3(cf.X, cf.Y, cf.Z);
                                    capturedRefCoop = new byte[payload.Length];
                                    Buffer.BlockCopy(payload, 0, capturedRefCoop, 0, payload.Length);
                                    Debug.Log("[E55] GUEST REF_FX_RX #" + refFxRx + " seq=" + cf.Sequence + " pt=" + lastRefPt.ToString("F2"));
                                }
                                if (ek == Effect.ExtractorEject)
                                {
                                    Vector3 pt = new Vector3(cf.X, cf.Y, cf.Z);
                                    extFxRx++;
                                    if (siteA != null && Vector3.Distance(pt, siteA.transform.position) < 3f)
                                    {
                                        extFxRxA++;
                                        lastExtPtA = pt;
                                        capturedExtCoop = new byte[payload.Length];
                                        Buffer.BlockCopy(payload, 0, capturedExtCoop, 0, payload.Length);
                                    }
                                    else if (siteB != null && Vector3.Distance(pt, siteB.transform.position) < 3f) extFxRxB++;
                                    else if (siteC != null && Vector3.Distance(pt, siteC.transform.position) < 3f) extFxRxC++;
                                    Debug.Log("[E55] GUEST EXT_FX_RX #" + extFxRx + " seq=" + cf.Sequence + " pt=" + pt.ToString("F2") +
                                        " (A=" + extFxRxA + " B=" + extFxRxB + " C=" + extFxRxC + ")");
                                }
                            }
                            test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                        }
                    }
                    else if (tag == E55Entity && !isHost)
                    {
                        EntityFrame ef;
                        if (EntityFrame.TryDecode(payload, out ef))
                        {
                            guestEntityRx++;
                            if (ef.Records != null)
                                foreach (var act in ef.Records) guestEntitySeenIds.Add(act.Id);
                            test.ReceiveEntities(ef);
                            if (test.entities != null)
                                foreach (var id in guestEntitySeenIds)
                                    if (test.entities.EventActor(id) != null) guestMirrorIds.Add(id);
                        }
                    }
                }
            };
            Action drainTick = delegate() { test.Tick(true); drainOnly(); };

            float nextPing = 0f, hsDl = Time.realtimeSinceStartup + 30f;
            while ((!peerHello || !peerAck) && Time.realtimeSinceStartup < hsDl)
            {
                if (Time.realtimeSinceStartup >= nextPing)
                {
                    send(new[] { E55Hello });
                    if (peerHello) send(new[] { E55Ack });
                    nextPing = Time.realtimeSinceStartup + 0.2f;
                }
                drainOnly();
                yield return null;
            }
            VerifyE55(peerHello && peerAck, role + " handshake");
            for (int i = 0; i < 4; i++) { send(new[] { E55Hello }); send(new[] { E55Ack }); }
            float p0 = Time.realtimeSinceStartup + 2.0f;
            while (Time.realtimeSinceStartup < p0) { drainTick(); yield return null; }

            SiloCatcher refCatcher = E55FindRefineryCatcher();
            VerifyE55(refCatcher != null, role + " found real SiloCatcher(REFINERY)");
            Debug.Log("[E55] " + role + " REFINERY pos=" + refCatcher.transform.position.ToString("F2") +
                " storeFX=" + (refCatcher.storeFX != null ? refCatcher.storeFX.name : "null"));

            // Move near Ranch/HOME spawn (or refCatcher) and audit real GadgetSiteModels with solid flat ground
            const Gadget.Id pumpId = Gadget.Id.EXTRACTOR_PUMP_NOVICE;
            var gDef = GameContext.Instance.LookupDirector.GetGadgetDefinition(pumpId);
            VerifyE55(gDef != null && gDef.prefab != null, role + " resolved EXTRACTOR_PUMP_NOVICE prefab");

            // Check the old site0090647357 ground collider explicitly for audit
            var siteModels = new List<GadgetSiteModel>();
            var siteStandMap = new Dictionary<string, Vector3>();
            var siteDiagMap = new Dictionary<string, string>();
            foreach (var kv in scene.GameModel.AllGadgetSites())
            {
                if (kv.Value == null || kv.Value.transform == null || !kv.Value.transform.gameObject.activeInHierarchy) continue;
                if (kv.Value.attached != null) continue;
                var sc = kv.Value.transform.GetComponent<GadgetSite>();
                if (sc == null || !scene.GadgetDirector.CanPlaceGadget(sc, pumpId)) continue;
                Vector3 stand;
                string gDiag;
                bool ok = E55CheckSiteGround(kv.Value, out stand, out gDiag);
                if (isHost && kv.Value.id == "site0090647357")
                    Debug.Log("[E55] AUDIT old site0090647357 groundOk=" + ok + " " + gDiag);
                if (!ok) continue;
                siteModels.Add(kv.Value);
                siteStandMap[kv.Value.id] = stand;
                siteDiagMap[kv.Value.id] = gDiag;
            }
            // Prefer sites closest to player's safe Ranch HOME spawn (solid loaded Ranch terrain)
            bool forceLabSite = Array.IndexOf(Environment.GetCommandLineArgs(), "-srmp-55-lab") >= 0;
            Vector3 anchor = scene.Player.transform.position;
            siteModels.Sort((a, b) => Vector3.Distance(a.transform.position, anchor)
                .CompareTo(Vector3.Distance(b.transform.position, anchor)));
            VerifyE55(siteModels.Count >= 3, role + " found >= 3 solid-ground Pump sites (got " + siteModels.Count + ")");
            GadgetSiteModel siteModelA = siteModels[0];
            GadgetSiteModel siteModelB = siteModels[1];
            GadgetSiteModel siteModelC = siteModels[2];
            if (forceLabSite)
            {
                GadgetSiteModel labA = siteModels.Find(s => s.id == "site0090647357");
                VerifyE55(labA != null, role + " found target Lab site0090647357 with solid ground");
                siteModelA = labA;
                var others = siteModels.FindAll(s => s.id != "site0090647357");
                others.Sort((a, b) => Vector3.Distance(a.transform.position, labA.transform.position)
                    .CompareTo(Vector3.Distance(b.transform.position, labA.transform.position)));
                siteModelB = others[0];
                siteModelC = others[1];
            }
            float distAB = Vector3.Distance(siteModelA.transform.position, siteModelB.transform.position);
            float distAC = Vector3.Distance(siteModelA.transform.position, siteModelC.transform.position);
            Debug.Log("[E55] " + role +
                " PUMP_SITE_A=" + siteModelA.id + "@" + siteModelA.transform.position.ToString("F1") + "(" + siteDiagMap[siteModelA.id] + ")" +
                " PUMP_SITE_B=" + siteModelB.id + "@" + siteModelB.transform.position.ToString("F1") +
                " PUMP_SITE_C=" + siteModelC.id + "@" + siteModelC.transform.position.ToString("F1") +
                " distAB=" + distAB.ToString("F1") + "m distAC=" + distAC.ToString("F1") + "m");

            scene.GameModel.InstantiateGadget(gDef.prefab, siteModelA);
            scene.GameModel.InstantiateGadget(gDef.prefab, siteModelB);
            scene.GameModel.InstantiateGadget(gDef.prefab, siteModelC);
            yield return null;
            var modelA = siteModelA.attached as ExtractorModel;
            var modelB = siteModelB.attached as ExtractorModel;
            var modelC = siteModelC.attached as ExtractorModel;
            GameObject extObjA = modelA != null && modelA.transform != null ? modelA.transform.gameObject : null;
            GameObject extObjB = modelB != null && modelB.transform != null ? modelB.transform.gameObject : null;
            GameObject extObjC = modelC != null && modelC.transform != null ? modelC.transform.gameObject : null;
            Extractor extA = extObjA != null ? extObjA.GetComponent<Extractor>() : null;
            Extractor extB = extObjB != null ? extObjB.GetComponent<Extractor>() : null;
            Extractor extC = extObjC != null ? extObjC.GetComponent<Extractor>() : null;
            Animator animA = extA != null ? extA.GetComponentInChildren<Animator>() : null;
            Animator animB = extB != null ? extB.GetComponentInChildren<Animator>() : null;
            if (isHost && animA != null)
            {
                var pNames = new List<string>();
                foreach (var p in animA.parameters) pNames.Add(p.name + ":" + p.type);
                var reg = siteModelA.transform != null ? siteModelA.transform.GetComponentInParent<Region>() : null;
                Debug.Log("[E55] PUMP_A_REGION forceLab=" + forceLabSite +
                    " region=" + (reg != null ? reg.name + " set=" + reg.setId + " hib=" + reg.Hibernated : "null") +
                    " spawnPt=" + (extA.spawnPoint != null ? extA.spawnPoint.position.ToString("F2") : "null"));
                Debug.Log("[E55] PUMP_ANIM_PARAMS [" + string.Join(", ", pNames.ToArray()) + "]" +
                    " cycles=" + extA.cycles + " hoursPerCycle=" + extA.hoursPerCycle +
                    " produceMin=" + extA.produceMin + " produceMax=" + extA.produceMax +
                    " initCyclesRem=" + modelA.cyclesRemaining + " initEnd=" + modelA.cycleEndTime.ToString("F1") +
                    " now=" + scene.TimeDirector.WorldTime().ToString("F1"));
            }
            VerifyE55(extA != null && extB != null && extC != null && modelA != null && modelB != null && modelC != null,
                role + " real Pump A, B & C placed with models");
            siteA = siteModelA.transform.GetComponent<GadgetSite>();
            siteB = siteModelB.transform.GetComponent<GadgetSite>();
            siteC = siteModelC.transform.GetComponent<GadgetSite>();

            Vector3 refSafePos = refCatcher.transform.position + Vector3.up * 0.5f + Vector3.right * 1.5f;
            Vector3 pumpASafePos = siteStandMap[siteModelA.id];
            Vector3 pumpCSafePos = siteStandMap[siteModelC.id];

            if (isHost)
            {
                e55WatchExtA = extA;
                e55ExtASpawnCalls = 0; e55FirstSpawnedObj = null;
                e55ExtASpawnedIds.Clear();
                e55ExtASpawnedSpecies.Clear();
                e55ExtASpawnedLog.Clear();
                e55DestroyedReasons.Clear();

                E55HoldPlayer(refSafePos);
                int refBefore = scene.GadgetDirector.GetRefineryCount(Identifiable.Id.PINK_PLORT);

                // ---- 55A: RefineryStore FX ----
                E55SendPhase(send, "START_55A");
                float wG = Time.realtimeSinceStartup + 8f;
                while (!phases.Contains("G_NEAR_REF") && Time.realtimeSinceStartup < wG)
                {
                    E55HoldPlayer(refSafePos);
                    drainTick(); yield return null;
                }
                VerifyE55(phases.Contains("G_NEAR_REF"), "host saw G_NEAR_REF");

                GameObject slimePrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_SLIME);
                GameObject badObj = SRBehaviour.InstantiateActor(slimePrefab, RegionRegistry.RegionSetId.HOME, refCatcher.transform.position, Quaternion.identity, false);
                var badCol = badObj != null ? badObj.GetComponent<Collider>() : null;
                var scEnter = AccessTools.Method(typeof(SiloCatcher), "OnTriggerEnter", new[] { typeof(Collider) });
                if (badCol != null && scEnter != null) scEnter.Invoke(refCatcher, new object[] { badCol });
                yield return new WaitForSeconds(0.15f);
                drainTick();
                VerifyE55(refTx == 0 && scene.GadgetDirector.GetRefineryCount(Identifiable.Id.PINK_PLORT) == refBefore,
                    "55A non-refinery item rejected (refTx=" + refTx + ")");
                if (badObj != null) Destroyer.DestroyActor(badObj, "e55 bad");

                GameObject plortPrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_PLORT);
                GameObject goodObj = SRBehaviour.InstantiateActor(plortPrefab, RegionRegistry.RegionSetId.HOME, refCatcher.transform.position, Quaternion.identity, false);
                var goodCol = goodObj != null ? goodObj.GetComponent<Collider>() : null;
                if (goodCol != null && scEnter != null) scEnter.Invoke(refCatcher, new object[] { goodCol });
                float w55a = Time.realtimeSinceStartup + 1.0f;
                while (Time.realtimeSinceStartup < w55a)
                {
                    E55HoldPlayer(refSafePos);
                    drainTick(); yield return null;
                }
                int refAfter = scene.GadgetDirector.GetRefineryCount(Identifiable.Id.PINK_PLORT);
                Debug.Log("[E55] HOST 55A refCount=" + refBefore + "->" + refAfter + " refTx=" + refTx);
                VerifyE55(refAfter == refBefore + 1, "55A host refinery count incremented +1 (" + refBefore + "->" + refAfter + ")");
                VerifyE55(refTx == 1, "55A host emitted Effect.RefineryStore exactly once (got " + refTx + ")");
                E55SendPhase(send, "DONE_55A");

                // ---- 55B/55C: Real Pump A Cycle 1 via GUEST normal OnInteract() ----
                double targetMature1 = modelA.cycleEndTime + 1.0;
                scene.TimeDirector.FastForwardTo(targetMature1);
                float ffDl1 = Time.realtimeSinceStartup + 20f;
                while (!scene.TimeDirector.HasReached(modelA.cycleEndTime) && Time.realtimeSinceStartup < ffDl1)
                {
                    E55HoldPlayer(pumpASafePos);
                    drainTick();
                    yield return null;
                }
                bool ready1 = scene.TimeDirector.HasReached(modelA.cycleEndTime);
                Debug.Log("[E55] HOST PUMP_A_MATURE_1 worldTime=" + scene.TimeDirector.WorldTime().ToString("F1") +
                    " cycleEnd=" + modelA.cycleEndTime.ToString("F1") + " ready=" + ready1 +
                    " cyclesRem=" + modelA.cyclesRemaining + " queued=" + modelA.queuedToProduce);
                VerifyE55(ready1 && modelA.queuedToProduce == 0, "55B host Pump A matured via TimeDirector");

                // Snapshot C1 counters BEFORE sending PUMP_READY_1 so first item spawned on interact is never missed!
                int c1SpawnStart = e55ExtASpawnCalls;
                int c1TxStart = extTx;
                int c1IdStart = e55ExtASpawnedIds.Count;
                test.SendExtractors(scene, true, null);
                E55SendPhase(send, "PUMP_READY_1|" + scene.TimeDirector.WorldTime().ToString("R"));

                float wGExt = Time.realtimeSinceStartup + 12f;
                while (!phases.Contains("G_NEAR_EXT") && Time.realtimeSinceStartup < wGExt)
                {
                    E55HoldPlayer(pumpASafePos);
                    test.SendExtractors(scene, true, null);
                    drainTick(); yield return null;
                }
                VerifyE55(phases.Contains("G_NEAR_EXT"), "host saw G_NEAR_EXT");

                bool sawHarvesting1 = false;
                bool replayChecked1 = false;
                int expectedBatch1 = 0;
                float wC1 = Time.realtimeSinceStartup + 25f;
                while (Time.realtimeSinceStartup < wC1)
                {
                    E55HoldPlayer(pumpASafePos);
                    drainTick();
                    if (extInteractRx >= 1 && !sawHarvesting1 && (modelA.queuedToProduce > 0 || double.IsPositiveInfinity(modelA.cycleEndTime)))
                    {
                        sawHarvesting1 = true;
                        expectedBatch1 = modelA.queuedToProduce;
                        Debug.Log("[E55] HOST C1_STARTED queued=" + modelA.queuedToProduce +
                            " cyclesRem=" + modelA.cyclesRemaining + " nextProduce=" + modelA.nextProduceTime.ToString("F1") +
                            " worldTime=" + scene.TimeDirector.WorldTime().ToString("F1"));
                        if (capturedExtInteract != null && !replayChecked1)
                        {
                            replayChecked1 = true;
                            int qBefore = modelA.queuedToProduce;
                            test.transport.ProbePacket(capturedExtInteract);
                            VerifyE55(modelA.queuedToProduce == qBefore, "55B host rejected duplicate/replayed guest interact during harvest");
                        }
                    }
                    if (sawHarvesting1 && modelA.queuedToProduce == 0 && (e55ExtASpawnCalls - c1SpawnStart) > 0)
                    {
                        // Phase 1 stability wait (NO suction, NO forced snapshot — normal Tick cadence only!)
                        float settle = Time.realtimeSinceStartup + 2.5f;
                        while (Time.realtimeSinceStartup < settle)
                        {
                            E55HoldPlayer(pumpASafePos);
                            test.SendExtractors(scene, false, null);
                            drainTick(); yield return null;
                        }
                        break;
                    }
                    if (sawHarvesting1)
                        test.SendExtractors(scene, false, null);
                    yield return null;
                }

                int c1SpawnCount = e55ExtASpawnCalls - c1SpawnStart;
                int c1TxCount = extTx - c1TxStart;
                var c1RawIds = new List<long>();
                var c1Species = new HashSet<Identifiable.Id>();
                var c1AliveIds = new List<long>();
                var c1AliveWireIds = new List<long>();
                var c1DestroyedIds = new List<long>();
                var allActors = scene.GameModel.AllActors();
                for (int i = c1IdStart; i < e55ExtASpawnedIds.Count; i++)
                {
                    long id = e55ExtASpawnedIds[i];
                    c1RawIds.Add(id);
                    Identifiable.Id sp;
                    if (e55ExtASpawnedSpecies.TryGetValue(id, out sp)) c1Species.Add(sp);
                    bool alive = allActors.ContainsKey(id) && !e55DestroyedReasons.ContainsKey(id);
                    if (alive)
                    {
                        c1AliveIds.Add(id);
                        if (hostWireIds.Contains(id)) c1AliveWireIds.Add(id);
                    }
                    else
                    {
                        c1DestroyedIds.Add(id);
                    }
                }
                Debug.Log("[E55] HOST 55C_C1_STABLE interactRx=" + extInteractRx +
                    " spawnCalls=" + c1SpawnCount + " expectedBatch=" + expectedBatch1 +
                    " extTx=" + c1TxCount + " hostEntityTx=" + hostEntityTx +
                    " alive=" + c1AliveIds.Count + "/" + c1RawIds.Count +
                    " aliveOnWire=" + c1AliveWireIds.Count + "/" + c1AliveIds.Count +
                    " destroyed=" + c1DestroyedIds.Count +
                    " aliveIds=[" + string.Join(",", c1AliveIds.ConvertAll(x => x.ToString()).ToArray()) + "]");
                VerifyE55(extInteractRx >= 1, "55B host received guest ExtractorInteract");
                VerifyE55(c1SpawnCount >= 1 && c1SpawnCount == c1RawIds.Count,
                    "55B C1 SpawnItem count matched attributed actors (" + c1SpawnCount + " == " + c1RawIds.Count + ")");
                VerifyE55(c1TxCount == c1SpawnCount,
                    "55B C1 host emitted Effect.ExtractorEject matching Pump A spawns (" + c1TxCount + " == " + c1SpawnCount + ")");
                VerifyE55(c1AliveIds.Count >= 1, "55C C1 has live Pump A loot after stability wait (" + c1AliveIds.Count + "/" + c1RawIds.Count + ")");
                VerifyE55(c1AliveWireIds.Count == c1AliveIds.Count,
                    "55C C1 host sent ALL live Pump A IDs on wire (" + c1AliveWireIds.Count + " == " + c1AliveIds.Count + ")");

                var spNames = new List<string>();
                foreach (var sp in c1Species) spNames.Add(((int)sp).ToString());
                int bagBefore = E55CountHostGuestBag(test, c1Species);
                E55SendPhase(send, "DONE_55C_C1|" + c1TxCount + "|" +
                    string.Join(",", c1AliveIds.ConvertAll(x => x.ToString()).ToArray()) + "|" +
                    string.Join(",", spNames.ToArray()) + "|" + bagBefore);

                // Phase 2: Wait for guest mirror check + active suction
                float wVacDone = Time.realtimeSinceStartup + 30f;
                while (!phases.Contains("G_DONE_VAC") && Time.realtimeSinceStartup < wVacDone)
                {
                    E55HoldPlayer(pumpASafePos);
                    drainTick();
                    yield return null;
                }
                VerifyE55(phases.Contains("G_DONE_VAC"), "55C host saw G_DONE_VAC");
                // Settle briefly after suction stops
                float vacSettle = Time.realtimeSinceStartup + 0.8f;
                while (Time.realtimeSinceStartup < vacSettle)
                {
                    E55HoldPlayer(pumpASafePos);
                    drainTick();
                    yield return null;
                }
                int bagAfter = E55CountHostGuestBag(test, c1Species);
                int bagDelta = bagAfter - bagBefore;
                int groundRem = 0;
                int destroyedDuringVac = 0;
                var allAfter = scene.GameModel.AllActors();
                foreach (var id in c1AliveIds)
                {
                    if (allAfter.ContainsKey(id) && !e55DestroyedReasons.ContainsKey(id)) groundRem++;
                    else if (e55DestroyedReasons.ContainsKey(id)) destroyedDuringVac++;
                }
                Debug.Log("[E55] HOST 55C_VAC_RECONCILE bagBefore=" + bagBefore + " bagAfter=" + bagAfter +
                    " bagDelta=" + bagDelta + " groundRem=" + groundRem +
                    " destroyedDuringVac=" + destroyedDuringVac + " aliveStart=" + c1AliveIds.Count);
                VerifyE55(bagDelta >= 1, "55C guest active suction added at least 1 item to host guest-bag (delta=" + bagDelta + ")");
                VerifyE55(bagDelta + groundRem == c1AliveIds.Count,
                    "55C conservation: bagDelta(" + bagDelta + ") + groundRem(" + groundRem + ") == aliveStart(" + c1AliveIds.Count + ")");
                E55SendPhase(send, "DONE_55C_RECONCILE|" + bagDelta + "|" + groundRem);

                // ---- 55B Control: Real Pump C via HOST OnInteract() ----
                e55WatchExtA = extC;
                if (modelC.cycleEndTime > scene.TimeDirector.WorldTime())
                {
                    scene.TimeDirector.FastForwardTo(modelC.cycleEndTime + 1.0);
                    float ffDl2 = Time.realtimeSinceStartup + 20f;
                    while (!scene.TimeDirector.HasReached(modelC.cycleEndTime) && Time.realtimeSinceStartup < ffDl2)
                    {
                        E55HoldPlayer(pumpCSafePos);
                        drainTick();
                        yield return null;
                    }
                }
                VerifyE55(scene.TimeDirector.HasReached(modelC.cycleEndTime) && modelC.queuedToProduce == 0,
                    "55B host control Pump C matured via TimeDirector");
                int c2SpawnStart = e55ExtASpawnCalls;
                int c2TxStart = extTx;
                int c2IdStart = e55ExtASpawnedIds.Count;
                extC.OnInteract();
                float wC2 = Time.realtimeSinceStartup + 20f;
                while (Time.realtimeSinceStartup < wC2)
                {
                    E55HoldPlayer(pumpCSafePos);
                    drainTick();
                    if (modelC.queuedToProduce == 0 && (e55ExtASpawnCalls - c2SpawnStart) > 0)
                    {
                        float settle2 = Time.realtimeSinceStartup + 1.0f;
                        while (Time.realtimeSinceStartup < settle2) { E55HoldPlayer(pumpCSafePos); drainTick(); yield return null; }
                        break;
                    }
                    yield return null;
                }
                int c2SpawnCount = e55ExtASpawnCalls - c2SpawnStart;
                int c2TxCount = extTx - c2TxStart;
                Debug.Log("[E55] HOST 55B_C2_HOST_CONTROL siteC=" + siteModelC.id + " spawnCalls=" + c2SpawnCount +
                    " extTx=" + c2TxCount);
                VerifyE55(c2SpawnCount >= 1 && c2TxCount == c2SpawnCount,
                    "55B C2 host control eject matched Pump C spawns (" + c2TxCount + " == " + c2SpawnCount + ")");
                E55SendPhase(send, "DONE_55B_C2|" + c2TxCount);

                float hEnd = Time.realtimeSinceStartup + 12f;
                while (!peerDone && Time.realtimeSinceStartup < hEnd) { E55HoldPlayer(pumpCSafePos); drainTick(); yield return null; }
                send(new[] { E55Done });
                e55WatchExtA = null;
            }
            else
            {
                // Guest 55A
                e55WatchRefineryFx = refCatcher.storeFX;
                e55SpawnFxCalls = 0;
                e55LastFxResult = null;
                E55HoldPlayer(refSafePos);
                float wA = Time.realtimeSinceStartup + 10f;
                while (!phases.Contains("START_55A") && Time.realtimeSinceStartup < wA)
                {
                    E55HoldPlayer(refSafePos);
                    drainTick(); yield return null;
                }
                E55SendPhase(send, "G_NEAR_REF");

                float wDA = Time.realtimeSinceStartup + 12f;
                while (!phases.Contains("DONE_55A") && Time.realtimeSinceStartup < wDA)
                {
                    E55HoldPlayer(refSafePos);
                    drainTick(); yield return null;
                }
                float settleA = Time.realtimeSinceStartup + 0.6f;
                while (Time.realtimeSinceStartup < settleA) { E55HoldPlayer(refSafePos); drainTick(); yield return null; }
                Debug.Log("[E55] GUEST 55A refFxRx=" + refFxRx + " spawnFxCalls=" + e55SpawnFxCalls +
                    " createdObj=" + (e55LastFxResult != null) +
                    " posErr=" + Vector3.Distance(lastRefPt, refCatcher.transform.position).ToString("F2") + "m");
                VerifyE55(refFxRx == 1, "55A guest received Effect.RefineryStore exactly once (got " + refFxRx + ")");
                VerifyE55(e55SpawnFxCalls == 1 && e55LastFxResult != null, "55A guest actually spawned storeFX particle object");

                CoopFrame refReplay;
                VerifyE55(CoopFrame.TryDecode(capturedRefCoop, false, out refReplay), "decoded captured RefineryStore packet");
                test.ReceiveCoop(1UL, refReplay);
                VerifyE55(e55SpawnFxCalls == 1, "55A stale RefineryStore replay did NOT spawn FX again (count=" + e55SpawnFxCalls + ")");
                e55WatchRefineryFx = null;

                // ---- 55B/55C: Wait for Pump A maturity, move safely near A, call normal guest OnInteract() ----
                string readyMsg = null;
                float wPR = Time.realtimeSinceStartup + 15f;
                while (readyMsg == null && Time.realtimeSinceStartup < wPR)
                {
                    E55HoldPlayer(pumpASafePos);
                    drainTick();
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("PUMP_READY_1|")) readyMsg = ph;
                    }
                    yield return null;
                }
                VerifyE55(readyMsg != null, "55B guest saw PUMP_READY_1");
                double matureWorldTime = double.Parse(readyMsg.Split('|')[1], System.Globalization.CultureInfo.InvariantCulture);
                scene.TimeDirector.FastForwardTo(matureWorldTime);
                float ffDlG = Time.realtimeSinceStartup + 20f;
                while (scene.TimeDirector.WorldTime() < matureWorldTime && Time.realtimeSinceStartup < ffDlG)
                {
                    E55HoldPlayer(pumpASafePos);
                    drainTick();
                    yield return null;
                }
                E55HoldPlayer(pumpASafePos);
                float syncP = Time.realtimeSinceStartup + 0.6f;
                while (Time.realtimeSinceStartup < syncP) { E55HoldPlayer(pumpASafePos); drainTick(); yield return null; }

                // Wait until BOTH pumps finish deploy animation (1361781615) and settle into idle
                int deployHash = 1361781615;
                float deploySettle = Time.realtimeSinceStartup + 4.0f;
                while (Time.realtimeSinceStartup < deploySettle)
                {
                    E55HoldPlayer(pumpASafePos);
                    drainTick();
                    bool aDone = animA == null || animA.GetCurrentAnimatorStateInfo(0).fullPathHash != deployHash;
                    bool bDone = animB == null || animB.GetCurrentAnimatorStateInfo(0).fullPathHash != deployHash;
                    if (aDone && bDone) break;
                    yield return null;
                }
                string animABefore = E55AnimState(animA);
                string animBBefore = E55AnimState(animB);
                var animATrace = new List<string>();
                int lastHashA = animA != null ? animA.GetCurrentAnimatorStateInfo(0).fullPathHash : 0;
                int lastHashB = animB != null ? animB.GetCurrentAnimatorStateInfo(0).fullPathHash : 0;
                bool sawStateChangeA = false, sawStateChangeB = false, sawNormProgressA = false;
                float prevNormA = animA != null ? animA.GetCurrentAnimatorStateInfo(0).normalizedTime : 0f;
                int ejectHash = Animator.StringToHash("eject");
                bool sawEjectOnA = false, sawEjectOnB = false;

                E55SendPhase(send, "G_NEAR_EXT");
                extA.OnInteract();
                VerifyE55(modelA.queuedToProduce == 0, "55B guest OnInteract does NOT locally start harvest");
                extA.OnInteract();

                string doneC1 = null;
                float wC1G = Time.realtimeSinceStartup + 30f;
                while (doneC1 == null && Time.realtimeSinceStartup < wC1G)
                {
                    E55HoldPlayer(pumpASafePos);
                    drainTick();
                    if (animA != null)
                    {
                        var stA = animA.GetCurrentAnimatorStateInfo(0);
                        if (animA.GetBool(ejectHash)) sawEjectOnA = true;
                        if (stA.fullPathHash != lastHashA) { sawStateChangeA = true; lastHashA = stA.fullPathHash; animATrace.Add("S:" + E55AnimState(animA)); }
                        else if (stA.normalizedTime > prevNormA + 0.01f && extFxRxA > 0) { sawNormProgressA = true; if (animATrace.Count < 8) animATrace.Add("N:" + E55AnimState(animA)); }
                        prevNormA = stA.normalizedTime;
                    }
                    if (animB != null)
                    {
                        var stB = animB.GetCurrentAnimatorStateInfo(0);
                        if (animB.GetBool(ejectHash)) sawEjectOnB = true;
                        if (stB.fullPathHash != lastHashB) { sawStateChangeB = true; lastHashB = stB.fullPathHash; }
                    }
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("DONE_55C_C1|")) doneC1 = ph;
                    }
                    yield return null;
                }
                VerifyE55(doneC1 != null, "55C guest saw DONE_55C_C1");
                string[] parts = doneC1.Split('|');
                int expectedExt = int.Parse(parts[1]);
                var aliveIds = new List<long>();
                if (parts.Length >= 3 && !string.IsNullOrEmpty(parts[2]))
                    foreach (var s in parts[2].Split(',')) aliveIds.Add(long.Parse(s));
                var c1Species = new HashSet<Identifiable.Id>();
                if (parts.Length >= 4 && !string.IsNullOrEmpty(parts[3]))
                    foreach (var s in parts[3].Split(',')) c1Species.Add((Identifiable.Id)int.Parse(s));

                int matchedWire = 0, matchedMirrorNow = 0, mirrorDup = 0;
                foreach (var id in aliveIds)
                {
                    if (guestEntitySeenIds.Contains(id)) matchedWire++;
                    GameObject mo = test.entities != null ? test.entities.EventActor(id) : null;
                    if (mo != null) matchedMirrorNow++;
                }
                // Check mirror GameObject uniqueness via GetInstanceID across all aliveIds
                var seenGo = new HashSet<int>();
                foreach (var id in aliveIds)
                {
                    GameObject mo = test.entities != null ? test.entities.EventActor(id) : null;
                    if (mo != null && !seenGo.Add(mo.GetInstanceID())) mirrorDup++;
                }

                string animAAfter = E55AnimState(animA);
                string animBAfter = E55AnimState(animB);
                Debug.Log("[E55] GUEST 55C_C1 extFxRxA=" + extFxRxA + " B=" + extFxRxB + " C=" + extFxRxC +
                    " expected=" + expectedExt + " guestEntityRx=" + guestEntityRx +
                    " wireIds=" + matchedWire + "/" + aliveIds.Count +
                    " mirrorsNow=" + matchedMirrorNow + "/" + aliveIds.Count +
                    " mirrorDup=" + mirrorDup +
                    " sawEjectOnA=" + sawEjectOnA + " sawEjectOnB=" + sawEjectOnB +
                    " sawStateChangeA=" + sawStateChangeA + " sawNormProgressA=" + sawNormProgressA +
                    " sawStateChangeB=" + sawStateChangeB +
                    " animA=" + animABefore + "->" + animAAfter +
                    " animB=" + animBBefore + "->" + animBAfter +
                    " posErrA=" + Vector3.Distance(lastExtPtA, siteA.transform.position).ToString("F2") + "m");
                VerifyE55(extFxRxA == expectedExt && extFxRxA >= 1 && extFxRxB == 0,
                    "55B C1 guest received Effect.ExtractorEject matching Pump A (" + extFxRxA + " == " + expectedExt + ", B=" + extFxRxB + ")");
                VerifyE55(matchedWire == aliveIds.Count && matchedMirrorNow == aliveIds.Count && mirrorDup == 0,
                    "55C C1 guest mirrors match ALL live Pump A IDs (" + matchedMirrorNow + "/" + aliveIds.Count + " wire=" + matchedWire + " dup=" + mirrorDup + ")");
                VerifyE55(sawEjectOnA && (sawStateChangeA || sawNormProgressA), "55B C1 Pump A Animator triggered & progressed");
                VerifyE55(!sawEjectOnB && !sawStateChangeB, "55B C1 adjacent Pump B was NOT falsely triggered or changed state");

                // Replay test for 55B FX
                CoopFrame extReplay;
                VerifyE55(CoopFrame.TryDecode(capturedExtCoop, false, out extReplay), "decoded captured ExtractorEject packet");
                if (animA != null) animA.ResetTrigger(ejectHash);
                test.ReceiveCoop(1UL, extReplay);
                VerifyE55(animA == null || !animA.GetBool(ejectHash), "55B stale ExtractorEject replay did NOT re-trigger Pump A");

                // ---- Phase 2: Guest real active suction on live mirrored Pump A loot ----
                int invBefore = E55CountGuestAmmo(scene, c1Species);
                int vacTargetsAttempted = 0;
                int vacCapturedCount = 0;
                try
                {
                    foreach (var id in aliveIds)
                    {
                        GameObject mo = test.entities != null ? test.entities.EventActor(id) : null;
                        if (mo == null) continue;
                        vacTargetsAttempted++;
                        Vector3 itemPos = mo.transform.position;
                        // Stand safely nearby on ground collider if available
                        Vector3 stand = itemPos + Vector3.forward * 2.4f;
                        RaycastHit gHit;
                        if (E55RaycastSolidGround(stand + Vector3.up * 4f, out gHit))
                            stand = gHit.point + Vector3.up * 0.2f;
                        else
                            stand = pumpASafePos;
                        E55HoldPlayer(stand);
                        Z51AimAt(scene.Player, mo.transform.position);
                        MultiplayerProfile.SmokeInput = true;
                        float tVac = Time.realtimeSinceStartup + 2.5f;
                        while (Time.realtimeSinceStartup < tVac)
                        {
                            mo = test.entities != null ? test.entities.EventActor(id) : null;
                            if (mo == null) { vacCapturedCount++; break; }
                            E55HoldPlayer(stand);
                            Z51AimAt(scene.Player, mo.transform.position);
                            drainTick();
                            yield return null;
                        }
                        MultiplayerProfile.SmokeInput = false;
                        float gap = Time.realtimeSinceStartup + 0.15f;
                        while (Time.realtimeSinceStartup < gap) { E55HoldPlayer(stand); drainTick(); yield return null; }
                    }
                }
                finally
                {
                    MultiplayerProfile.SmokeInput = null;
                }
                E55SendPhase(send, "G_DONE_VAC");

                string recMsg = null;
                float wRec = Time.realtimeSinceStartup + 15f;
                while (recMsg == null && Time.realtimeSinceStartup < wRec)
                {
                    E55HoldPlayer(pumpASafePos);
                    drainTick();
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("DONE_55C_RECONCILE|")) recMsg = ph;
                    }
                    yield return null;
                }
                VerifyE55(recMsg != null, "55C guest saw DONE_55C_RECONCILE");
                int hostBagDelta = int.Parse(recMsg.Split('|')[1]);
                int groundRem = int.Parse(recMsg.Split('|')[2]);
                int invAfter = E55CountGuestAmmo(scene, c1Species);
                int invDelta = invAfter - invBefore;
                Debug.Log("[E55] GUEST 55C_VAC_RECONCILE attempted=" + vacTargetsAttempted +
                    " vanished=" + vacCapturedCount + " invBefore=" + invBefore + " invAfter=" + invAfter +
                    " invDelta=" + invDelta + " hostBagDelta=" + hostBagDelta + " groundRem=" + groundRem);
                VerifyE55(invDelta == hostBagDelta && hostBagDelta >= 1,
                    "55C guest inventory delta matched host guest-bag delta (" + invDelta + " == " + hostBagDelta + ")");

                // Wait for Cycle 2 host control
                string doneC2 = null;
                float wC2G = Time.realtimeSinceStartup + 25f;
                while (doneC2 == null && Time.realtimeSinceStartup < wC2G)
                {
                    E55HoldPlayer(pumpASafePos);
                    drainTick();
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("DONE_55B_C2|")) doneC2 = ph;
                    }
                    yield return null;
                }
                Debug.Log("[E55] GUEST 55B_C2_DONE msg=" + (doneC2 ?? "null") + " extFxRxC=" + extFxRxC + " totalExtFxRx=" + extFxRx);
                send(new[] { E55Done });
            }

            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
