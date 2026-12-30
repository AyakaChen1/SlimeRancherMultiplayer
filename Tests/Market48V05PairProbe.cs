// Batch 48 (V05) Strict market selling vac-shoot acceleration probe.
// Inspects real HOME ScorePlort + WeaponVacuum.vacRegion/tracker geometry/layers/triggers,
// then runs BOTH a single-process vanilla control AND a dual-process real GuestWorld test
// using normal ammo slots + unmodified WeaponVacuum.Update() hold-to-shoot loop.
// Only simulates holding the fire trigger (#if SRMP_PAIR_TEST) — NEVER tweaks Factor,
// NEVER injects into tracker, and NEVER hand-timers shots.
// Compiled only with -PairTest. Preserves all existing probes untouched.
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
        private IEnumerator ProbeMarket48V05Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 1 >= args.Length)
            {
                EndSmoke(false, "[V48] missing -srmp-pair vanilla|host|guest [port]");
                yield break;
            }
            string role = args[ix + 1];
            if (role == "vanilla")
            {
                IEnumerator v = RanchSession.TestMarket48V05Vanilla(scene);
                while (true)
                {
                    try { if (!v.MoveNext()) break; }
                    catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                    yield return v.Current;
                }
                EndSmoke(true, "[V48] vanilla");
                yield break;
            }
            if (ix + 2 >= args.Length)
            {
                EndSmoke(false, "[V48] missing port for " + role);
                yield break;
            }
            source = role == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestMarket48V05Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[V48] " + role);
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V48HostReady = 231;
        private const byte V48GuestReady = 232;
        private const byte V48Ack = 233;
        private const byte V48World = 234;
        private const byte V48Coop = 235;
        private const byte V48Phase = 236;
        private const byte V48Done = 237;
        private const ulong V48GuestId = 2UL;

        private static bool v48Hooked;
        private static bool v48HoldAttack;
        private static int v48ExpelCount;
        private static float v48LastExpelTime;
        private static float v48TestStart;
        private static readonly List<string> v48ShotLogs = new List<string>();
        private static readonly List<float> v48ShotTimes = new List<float>();
        private static ScorePlort v48ActiveMarket;
        private static WeaponVacuum v48ActiveVac;
        private static TrackCollisions v48ActiveTracker;
        private static MethodInfo v48GetFactor = AccessTools.Method(typeof(WeaponVacuum), "GetShootSpeedFactor", new[] { typeof(HashSet<GameObject>) });
        private static FieldInfo v48VacModeField = AccessTools.Field(typeof(WeaponVacuum), "vacMode");
        private static FieldInfo v48VacRegionField = AccessTools.Field(typeof(WeaponVacuum), "vacRegion");
        private static FieldInfo v48VacTrackerField = AccessTools.Field(typeof(WeaponVacuum), "tracker");
        private static FieldInfo v48VacCooldownField = AccessTools.Field(typeof(WeaponVacuum), "shootCooldown");
        private static FieldInfo v48VacNextShotField = AccessTools.Field(typeof(WeaponVacuum), "nextShot");
        private static FieldInfo v48VacAnimField = AccessTools.Field(typeof(WeaponVacuum), "vacAnimator");
        private static FieldInfo v48ScoreSoldField = AccessTools.Field(typeof(ScorePlort), "soldCount");
        private static FieldInfo v48ScoreAccelField = AccessTools.Field(typeof(ScorePlort), "accelerationInput");

        private static void EnsureV48Hooks()
        {
            if (v48Hooked) return;
            v48Hooked = true;
            var h = new Harmony("srmp.test.v48");
            h.Patch(AccessTools.Method(typeof(WeaponVacuum), "UpdateVacModeForInputs"),
                prefix: new HarmonyMethod(typeof(RanchSession), "V48SimulateHeldAttackPrefix"));
            h.Patch(AccessTools.Method(typeof(WeaponVacuum), "Expel", new[] { typeof(HashSet<GameObject>) }),
                prefix: new HarmonyMethod(typeof(RanchSession), "V48RecordExpelPrefix"));
            h.Patch(AccessTools.Method(typeof(ScorePlort), "OnTriggerEnter"),
                postfix: new HarmonyMethod(typeof(RanchSession), "V48LogScorePostfix"));
        }

        private static void V48LogScorePostfix(ScorePlort __instance, Collider __0, int ___soldCount)
        {
            if (v48ActiveMarket == null || __instance != v48ActiveMarket) return;
            Debug.Log(string.Format("[V48] SCORE_ENTER t={0:F3} obj={1} soldCount={2} mF={3:F2}",
                Time.realtimeSinceStartup - v48TestStart, __0 != null ? __0.name : "null", ___soldCount, V48ReadFactor(__instance)));
        }

        private static bool V48SimulateHeldAttackPrefix(WeaponVacuum __instance)
        {
            if (!v48HoldAttack || __instance != v48ActiveVac) return true;
            // Only simulate holding the vanilla shoot trigger (VacMode.SHOOT = 1).
            v48VacModeField.SetValue(__instance, Enum.ToObject(v48VacModeField.FieldType, 1));
            return false;
        }

        [HarmonyPriority(Priority.First)]
        private static void V48RecordExpelPrefix(WeaponVacuum __instance, HashSet<GameObject> __0)
        {
            if (!v48HoldAttack || __instance != v48ActiveVac) return;
            float now = Time.realtimeSinceStartup;
            float dt = v48LastExpelTime > 0f ? (now - v48LastExpelTime) : 0f;
            v48LastExpelTime = now;
            v48ExpelCount++;
            v48ShotTimes.Add(now - v48TestStart);
            bool inTr = v48ActiveMarket != null && __0 != null && __0.Contains(v48ActiveMarket.gameObject);
            float vacF = v48GetFactor != null && __0 != null ? (float)v48GetFactor.Invoke(__instance, new object[] { __0 }) : -1f;
            float mF = V48ReadFactor(v48ActiveMarket);
            Animator anim = v48VacAnimField != null ? v48VacAnimField.GetValue(__instance) as Animator : null;
            float aSpd = anim != null ? anim.speed : -1f;
            int ammo = SceneContext.Instance != null && SceneContext.Instance.PlayerState != null
                ? SceneContext.Instance.PlayerState.Ammo.GetSlotCount(0) : -1;
            bool gOk = guestSession != null;
            bool syncOk = gOk && guestSession.link.IsSynchronized;
            string line = string.Format("shot#{0} t={1:F3} dt={2:F3} inTr={3} vacF={4:F2} mF={5:F2} animSpd={6:F2} ammo={7} gOk={8} sync={9} blk={10} oPos={11} oUp={12}",
                v48ExpelCount, now - v48TestStart, dt, inTr, vacF, mF, aSpd, ammo, gOk, syncOk, InputBlocked,
                __instance.vacOrigin != null ? __instance.vacOrigin.transform.position.ToString("F2") : "null",
                __instance.vacOrigin != null ? __instance.vacOrigin.transform.up.ToString("F2") : "null");
            v48ShotLogs.Add(line);
            Debug.Log("[V48] " + line);
        }

        private static float V48ReadFactor(ScorePlort market)
        {
            if (market == null || v48ScoreAccelField == null) return -1f;
            var helper = v48ScoreAccelField.GetValue(market) as VacAccelerationHelper;
            return helper != null ? helper.Factor : -1f;
        }

        private static string V48Path(Transform t)
        {
            if (t == null) return "null";
            var parts = new List<string>();
            while (t != null && parts.Count < 6) { parts.Add(t.name); t = t.parent; }
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }

        private static void V48DumpGeometry(ScorePlort[] markets, WeaponVacuum vac, GameObject player)
        {
            GameObject vacRegion = v48VacRegionField != null ? v48VacRegionField.GetValue(vac) as GameObject : null;
            Debug.Log("[V48] GEO playerPos=" + player.transform.position.ToString("F2") + " layer=" + player.layer + "(" + LayerMask.LayerToName(player.layer) + ")");
            Debug.Log("[V48] GEO marketsCount=" + markets.Length + " vacOrigin=" + (vac.vacOrigin != null ? vac.vacOrigin.transform.position.ToString("F2") : "null") +
                " baseCooldown=" + (float)v48VacCooldownField.GetValue(vac));
            if (vacRegion != null)
            {
                var vrCols = vacRegion.GetComponents<Collider>();
                var vrRb = vacRegion.GetComponentInParent<Rigidbody>();
                Debug.Log("[V48] GEO vacRegion=" + V48Path(vacRegion.transform) + " active=" + vacRegion.activeInHierarchy +
                    " layer=" + vacRegion.layer + "(" + LayerMask.LayerToName(vacRegion.layer) + ")" +
                    " localPos=" + vacRegion.transform.localPosition.ToString("F2") + " worldPos=" + vacRegion.transform.position.ToString("F2") +
                    " cols=" + vrCols.Length + " rb=" + (vrRb != null ? (vrRb.name + ",kin=" + vrRb.isKinematic) : "null"));
                for (int i = 0; i < vrCols.Length; i++)
                {
                    var c = vrCols[i];
                    Debug.Log("[V48] GEO   vrCol[" + i + "] " + c.GetType().Name + " trig=" + c.isTrigger + " en=" + c.enabled +
                        " center=" + c.bounds.center.ToString("F2") + " size=" + c.bounds.size.ToString("F2"));
                }
            }
            for (int mi = 0; mi < markets.Length; mi++)
            {
                var m = markets[mi];
                bool ignore = vacRegion != null && Physics.GetIgnoreLayerCollision(vacRegion.layer, m.gameObject.layer);
                var mCols = m.GetComponents<Collider>();
                var mRb = m.GetComponent<Rigidbody>();
                Debug.Log("[V48] GEO market[" + mi + "]=" + V48Path(m.transform) + " pos=" + m.transform.position.ToString("F2") +
                    " fwd=" + m.transform.forward.ToString("F2") + " layer=" + m.gameObject.layer + "(" + LayerMask.LayerToName(m.gameObject.layer) + ")" +
                    " ignoreVsVacRegion=" + ignore + " cols=" + mCols.Length + " rb=" + (mRb != null ? ("kin=" + mRb.isKinematic) : "null"));
                for (int ci = 0; ci < mCols.Length; ci++)
                {
                    var c = mCols[ci];
                    Debug.Log("[V48] GEO   mCol[" + ci + "] " + c.GetType().Name + " trig=" + c.isTrigger + " en=" + c.enabled +
                        " center=" + c.bounds.center.ToString("F2") + " size=" + c.bounds.size.ToString("F2"));
                }
            }
        }

        private static void V48AimCameraAt(GameObject player, Vector3 target)
        {
            var fpCam = player != null ? player.GetComponentInChildren<vp_FPCamera>() : null;
            Vector3 eye = Camera.main != null ? Camera.main.transform.position : (player != null ? player.transform.position + Vector3.up * 0.5f : Vector3.zero);
            Vector3 look = target - eye;
            if (look.sqrMagnitude <= 0.01f) return;
            Quaternion q = Quaternion.LookRotation(look.normalized, Vector3.up);
            Vector3 euler = q.eulerAngles;
            float pitch = euler.x > 180f ? euler.x - 360f : euler.x;
            if (fpCam != null) { fpCam.Yaw = euler.y; fpCam.Pitch = pitch; }
            if (player != null) player.transform.rotation = Quaternion.Euler(0f, euler.y, 0f);
            if (Camera.main != null) Camera.main.transform.rotation = q;
        }

        private static IEnumerator V48FindMarketStanceCoroutine(ScorePlort market, WeaponVacuum vac, GameObject player, Action<bool, Vector3, Vector3, Vector3, string> done)
        {
            var col = market.GetComponent<Collider>();
            Vector3 mCenter = col != null ? col.bounds.center : market.transform.position;
            var tracker = v48VacTrackerField.GetValue(vac) as TrackCollisions;
            var cc = player.GetComponent<CharacterController>();
            var fpc = player.GetComponent<vp_FPController>();
            var fpCam = player.GetComponentInChildren<vp_FPCamera>();
            Vector3[] horizDirs = {
                market.transform.forward, -market.transform.forward,
                market.transform.right, -market.transform.right
            };
            float[] dists = { 2.5f, 2.0f, 3.0f, 1.5f, 3.5f };

            for (int di = 0; di < dists.Length; di++)
            {
                for (int ri = 0; ri < horizDirs.Length; ri++)
                {
                    Vector3 d = horizDirs[ri]; d.y = 0f;
                    if (d.sqrMagnitude < 0.01f) continue;
                    d.Normalize();
                    Vector3 probe = mCenter + d * dists[di];
                    RaycastHit hit;
                    bool grounded = Physics.Raycast(new Vector3(probe.x, mCenter.y + 4.0f, probe.z), Vector3.down, out hit, 8.0f, ~0, QueryTriggerInteraction.Ignore);
                    if (!grounded) continue;
                    Vector3 feet = new Vector3(probe.x, hit.point.y, probe.z);
                    Vector3 p = new Vector3(probe.x, hit.point.y + (cc != null ? cc.height * 0.5f + 0.05f : 1.0f), probe.z);
                    if (fpc != null) fpc.SetPosition(p);
                    else player.transform.position = p;

                    Vector3 eye = Camera.main != null ? Camera.main.transform.position : p + Vector3.up * 0.5f;
                    Vector3 look = mCenter - eye;
                    if (look.sqrMagnitude > 0.01f)
                    {
                        Quaternion q = Quaternion.LookRotation(look.normalized, Vector3.up);
                        Vector3 euler = q.eulerAngles;
                        float pitch = euler.x > 180f ? euler.x - 360f : euler.x;
                        if (fpCam != null) { fpCam.Yaw = euler.y; fpCam.Pitch = pitch; }
                        player.transform.rotation = Quaternion.Euler(0f, euler.y, 0f);
                        if (Camera.main != null) Camera.main.transform.rotation = q;
                    }
                    Physics.SyncTransforms();
                    for (int w = 0; w < 3; w++) yield return new WaitForFixedUpdate();
                    var cur = tracker != null ? tracker.CurrColliders() : null;
                    bool hasM = cur != null && cur.Contains(market.gameObject);
                    Debug.Log(string.Format("[V48] TRY dist={0:F1} dir={1} pos={2} groundY={3:F2} hitObj={4} hasMarket={5} inVac={6}",
                        dists[di], d.ToString("F1"), p.ToString("F2"), hit.point.y, hit.collider != null ? hit.collider.name : "null",
                        hasM, cur != null ? cur.Count : -1));
                    if (hasM)
                    {
                        done(true, p, feet, mCenter, string.Format("dist={0:F1} dir={1} ground={2} y={3:F2}", dists[di], d.ToString("F1"), hit.collider.name, hit.point.y));
                        yield break;
                    }
                }
            }
            done(false, player.transform.position, player.transform.position, mCenter, "no grounded stance overlapped tracker");
        }

        private static void VerifyV48(bool ok, string msg)
        {
            if (!ok) throw new Exception("[V48] " + msg);
            Debug.Log("[V48] OK " + msg);
        }

        internal static IEnumerator TestMarket48V05Vanilla(SceneContext scene)
        {
            EnsureV48Hooks();
            int guard = 0;
            while ((scene == null || scene.Player == null || scene.EconomyDirector == null) && guard++ < 120) yield return null;
            VerifyV48(scene != null && scene.Player != null, "vanilla scene ready");

            double wt = scene.TimeDirector.WorldTime();
            scene.TimeDirector.FastForwardTo(Math.Ceiling(wt / 86400.0) * 86400.0 + 43200.0);
            for (int i = 0; i < 4; i++) yield return null;

            ScorePlort[] markets = UnityEngine.Object.FindObjectsOfType<ScorePlort>();
            VerifyV48(markets.Length > 0, "HOME ScorePlort found");
            ScorePlort market = markets[0];
            WeaponVacuum vac = scene.Player.GetComponentInChildren<WeaponVacuum>();
            VerifyV48(vac != null, "WeaponVacuum found");
            V48DumpGeometry(markets, vac, scene.Player);

            v48ActiveMarket = market;
            v48ActiveVac = vac;
            v48ActiveTracker = v48VacTrackerField.GetValue(vac) as TrackCollisions;
            bool found = false; Vector3 standPos = Vector3.zero, feetPos = Vector3.zero, aimPt = Vector3.zero; string detail = "";
            yield return V48FindMarketStanceCoroutine(market, vac, scene.Player, (ok, p, f, a, d) => { found = ok; standPos = p; feetPos = f; aimPt = a; detail = d; });
            VerifyV48(found, "vanilla grounded stance overlaps ScorePlort: " + detail);
            Debug.Log("[V48] VANILLA_STANCE " + detail);

            GuestVacuumActive = false;
            guestSession = null;
            active = null;
            scene.PlayerState.Ammo.Clear();
            for (int i = 0; i < 8; i++) scene.PlayerState.Ammo.MaybeAddToSlot(Identifiable.Id.PINK_PLORT, null);
            scene.PlayerState.Ammo.SetAmmoSlot(0);
            int sold0 = (int)v48ScoreSoldField.GetValue(market);
            int cur0 = scene.PlayerState.GetCurrency();
            int price = scene.EconomyDirector.GetCurrValue(Identifiable.Id.PINK_PLORT) ?? 0;

            float peakF = 1f;
            v48ExpelCount = 0; v48LastExpelTime = 0f; v48ShotLogs.Clear(); v48ShotTimes.Clear();
            v48TestStart = Time.realtimeSinceStartup;
            v48HoldAttack = true;
            float dl = Time.realtimeSinceStartup + 6.0f;
            while (v48ExpelCount < 8 && Time.realtimeSinceStartup < dl)
            {
                V48AimCameraAt(scene.Player, aimPt);
                float fSample = V48ReadFactor(market);
                if (fSample > peakF) peakF = fSample;
                yield return null;
            }
            v48HoldAttack = false;
            yield return new WaitForSeconds(0.5f);
            float endSample = V48ReadFactor(market);
            if (endSample > peakF) peakF = endSample;
            int sold1 = (int)v48ScoreSoldField.GetValue(market);
            int cur1 = scene.PlayerState.GetCurrency();
            int rem = scene.PlayerState.Ammo.GetSlotCount(0);
            float earlyAvg = 0f, lateAvg = 0f;
            if (v48ShotTimes.Count >= 7)
            {
                earlyAvg = ((v48ShotTimes[1] - v48ShotTimes[0]) + (v48ShotTimes[2] - v48ShotTimes[1]) + (v48ShotTimes[3] - v48ShotTimes[2])) / 3f;
                int n = v48ShotTimes.Count;
                lateAvg = ((v48ShotTimes[n - 1] - v48ShotTimes[n - 2]) + (v48ShotTimes[n - 2] - v48ShotTimes[n - 3]) + (v48ShotTimes[n - 3] - v48ShotTimes[n - 4])) / 3f;
            }
            yield return new WaitForSeconds(1.5f);
            float decayedF = V48ReadFactor(market);
            Debug.Log(string.Format("[V48] VANILLA_SUMMARY fired={0} soldDelta={1} price={2} curDelta={3} rem={4} earlyDt={5:F3} lateDt={6:F3} peakF={7:F2} decayedF={8:F2}",
                v48ExpelCount, sold1 - sold0, price, cur1 - cur0, rem, earlyAvg, lateAvg, peakF, decayedF));
            VerifyV48(sold1 - sold0 >= 6, "vanilla sold >= 6 (got " + (sold1 - sold0) + ")");
            VerifyV48(earlyAvg > 0f && lateAvg > 0f && lateAvg < earlyAvg, "vanilla lateDt < earlyDt (" + lateAvg.ToString("F3") + " < " + earlyAvg.ToString("F3") + ")");
        }

        private static void V48SendTag(Action<byte[]> send, byte tag, byte[] payload)
        {
            if (payload == null || payload.Length == 0) return;
            byte[] p = new byte[1 + payload.Length];
            p[0] = tag;
            Buffer.BlockCopy(payload, 0, p, 1, payload.Length);
            send(p);
        }

        private static void V48SendPhase(Action<byte[]> send, string name)
        {
            V48SendTag(send, V48Phase, Encoding.UTF8.GetBytes(name));
        }

        private static void V48Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            Queue<string> phases,
            ref bool doneFlag,
            ref int releaseRx,
            ref int saleRx,
            ref int saleLocalRx,
            ScorePlort guestMarket)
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
                if (tag == V48Phase) { phases.Enqueue(Encoding.UTF8.GetString(body)); continue; }
                if (tag == V48Done) { doneFlag = true; continue; }
                if (tag == V48World)
                {
                    WorldFrame wf;
                    if (!WorldFrame.TryDecode(body, out wf)) continue;
                    if (isHost && wf.Kind == WorldMessage.Release) releaseRx++;
                    test.Receive(isHost ? V48GuestId : test.transport.OwnerId, wf);
                }
                else if (tag == V48Coop && !isHost)
                {
                    CoopFrame cf;
                    if (!CoopFrame.TryDecode(body, false, out cf)) continue;
                    if (cf.Action == CoopAction.Sale)
                    {
                        saleRx++;
                        bool isLocal = cf.Actor != 0 && unchecked((ulong)cf.Actor) == test.transport.LocalPlayerId;
                        if (isLocal) saleLocalRx++;
                        float beforeF = V48ReadFactor(guestMarket);
                        test.ReceiveCoop(test.transport.OwnerId, cf);
                        float afterF = V48ReadFactor(guestMarket);
                        Debug.Log(string.Format("[V48] GUEST_SALE_RX #{0} seq={1} actor={2} local={3} amt={4} f={5:F2}->{6:F2}",
                            saleRx, cf.Sequence, cf.Actor, isLocal, cf.Value, beforeF, afterF));
                    }
                    else
                    {
                        test.ReceiveCoop(test.transport.OwnerId, cf);
                    }
                }
            }
        }

        internal static IEnumerator TestMarket48V05Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            EnsureV48Hooks();
            int guard = 0;
            while ((scene == null || scene.Player == null || scene.EconomyDirector == null) && guard++ < 120) yield return null;
            VerifyV48(scene != null && scene.Player != null, "scene ready");

            double wt = scene.TimeDirector.WorldTime();
            scene.TimeDirector.FastForwardTo(Math.Ceiling(wt / 86400.0) * 86400.0 + 43200.0);
            for (int i = 0; i < 4; i++) yield return null;

            ScorePlort[] markets = UnityEngine.Object.FindObjectsOfType<ScorePlort>();
            VerifyV48(markets.Length > 0, "HOME ScorePlort found");
            ScorePlort market = markets[0];
            WeaponVacuum vac = scene.Player.GetComponentInChildren<WeaponVacuum>();
            VerifyV48(vac != null, "WeaponVacuum found");
            v48ActiveMarket = market;
            v48ActiveVac = vac;
            v48ActiveTracker = v48VacTrackerField.GetValue(vac) as TrackCollisions;

            bool peerReady = false;
            float hs = Time.realtimeSinceStartup + 45f;
            while (!peerReady && Time.realtimeSinceStartup < hs)
            {
                send(new byte[] { isHost ? V48HostReady : V48GuestReady });
                while (socket.Available > 0)
                {
                    IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                    byte[] p;
                    try { p = socket.Receive(ref r); } catch (SocketException) { break; }
                    if (p != null && p.Length > 0 && p[0] == (isHost ? V48GuestReady : V48HostReady))
                    {
                        peerReady = true;
                        send(new byte[] { V48Ack });
                    }
                    else if (p != null && p.Length > 0 && p[0] == V48Ack) peerReady = true;
                }
                yield return new WaitForSeconds(0.15f);
            }
            VerifyV48(peerReady, "peer handshake ok");

            Action<byte[]> sendNet = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf)) { V48SendTag(send, V48World, raw); return; }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf)) { V48SendTag(send, V48Coop, raw); return; }
            };
            var spc = new SteamPeerConnections(isHost, sendNet);
            var test = new RanchSession(spc);
            active = test;
            test.session = 4801UL;
            test.lastRegion = (int)scene.RegionRegistry.GetCurrentRegionSetId();
            test.link.Acknowledge();
            test.link.SetSnapshot(Time.realtimeSinceStartup);

            var phases = new Queue<string>();
            bool doneFlag = false;
            int releaseRx = 0, saleRx = 0, saleLocalRx = 0;

            if (isHost)
            {
                GuestVacuumActive = false;
                guestSession = null;
                var av = new RemoteAvatar("Guest48");
                av.SetNearby(true);
                test.avatars[V48GuestId] = av;
                var bag = new GuestBag();
                test.bags[V48GuestId] = bag;
                for (int i = 0; i < 8; i++) bag.Claim(8000 + i, Identifiable.Id.PINK_PLORT);

                int sold0 = (int)v48ScoreSoldField.GetValue(market);
                int cur0 = scene.PlayerState.GetCurrency();
                int price = scene.EconomyDirector.GetCurrValue(Identifiable.Id.PINK_PLORT) ?? 0;

                // Push initial currency/market snapshot via production Tick(true)
                test.nextWorldState = 0f;
                test.Tick(true);
                V48SendPhase(send, "GO|" + cur0 + "|" + price);
                float waitEnd = Time.realtimeSinceStartup + 22f;
                int lastSold = sold0;
                float maxHostF = 1f;
                float nextTick = 0f;
                bool sentSync = false;
                while (Time.realtimeSinceStartup < waitEnd && !doneFlag)
                {
                    V48Drain(socket, true, test, phases, ref doneFlag, ref releaseRx, ref saleRx, ref saleLocalRx, market);
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph == "REQ_SYNC")
                        {
                            test.nextWorldState = 0f;
                            test.Tick(true);
                            int sd = (int)v48ScoreSoldField.GetValue(market) - sold0;
                            int cd = scene.PlayerState.GetCurrency() - cur0;
                            V48SendPhase(send, "SYNC|" + sd + "|" + price + "|" + cd);
                            sentSync = true;
                        }
                    }
                    if (Time.realtimeSinceStartup >= nextTick)
                    {
                        test.nextWorldState = 0f;
                        test.Tick(true);
                        nextTick = Time.realtimeSinceStartup + 0.25f;
                    }
                    int sNow = (int)v48ScoreSoldField.GetValue(market);
                    float hf = V48ReadFactor(market);
                    if (hf > maxHostF) maxHostF = hf;
                    if (sNow != lastSold)
                    {
                        lastSold = sNow;
                        Debug.Log(string.Format("[V48] HOST_SOLD count={0} delta={1} factor={2:F2} cur={3}",
                            sNow, sNow - sold0, hf, scene.PlayerState.GetCurrency()));
                    }
                    yield return null;
                }
                int soldDelta = (int)v48ScoreSoldField.GetValue(market) - sold0;
                int curDelta = scene.PlayerState.GetCurrency() - cur0;
                int bagRem = 0;
                var countsF = AccessTools.Field(typeof(GuestBag), "counts");
                var dict = countsF != null ? countsF.GetValue(bag) as Dictionary<Identifiable.Id, byte> : null;
                if (dict != null && dict.ContainsKey(Identifiable.Id.PINK_PLORT)) bagRem = dict[Identifiable.Id.PINK_PLORT];
                Debug.Log(string.Format("[V48] HOST_SUMMARY releaseRx={0} soldDelta={1} price={2} curDelta={3} bagRem={4} maxHostF={5:F2} sentSync={6}",
                    releaseRx, soldDelta, price, curDelta, bagRem, maxHostF, sentSync));
                VerifyV48(soldDelta >= 6, "host sold >= 6 (got " + soldDelta + ")");
                VerifyV48(curDelta == soldDelta * price, "host curDelta == sold*price (" + curDelta + " == " + (soldDelta * price) + ")");
                VerifyV48(soldDelta + bagRem == 8, "host conservation sold+bagRem==8 (" + soldDelta + "+" + bagRem + ")");
            }
            else
            {
                guestSession = test;
                GuestVacuumActive = true;
                float dl = Time.realtimeSinceStartup + 20f;
                string goMsg = null;
                while (goMsg == null && Time.realtimeSinceStartup < dl)
                {
                    V48Drain(socket, false, test, phases, ref doneFlag, ref releaseRx, ref saleRx, ref saleLocalRx, market);
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("GO|")) goMsg = ph;
                    }
                    yield return null;
                }
                VerifyV48(goMsg != null, "guest got GO");
                int hostCur0 = int.Parse(goMsg.Split('|')[1]);
                int hostPrice = int.Parse(goMsg.Split('|')[2]);
                // Allow initial Currency packet from host Tick() to apply before reading cur0
                float syncWait = Time.realtimeSinceStartup + 1.0f;
                while (scene.PlayerState.GetCurrency() != hostCur0 && Time.realtimeSinceStartup < syncWait)
                {
                    V48Drain(socket, false, test, phases, ref doneFlag, ref releaseRx, ref saleRx, ref saleLocalRx, market);
                    yield return null;
                }

                V48DumpGeometry(markets, vac, scene.Player);
                bool found = false; Vector3 standPos = Vector3.zero, feetPos = Vector3.zero, aimPt = Vector3.zero; string detail = "";
                yield return V48FindMarketStanceCoroutine(market, vac, scene.Player, (ok, p, f, a, d) => { found = ok; standPos = p; feetPos = f; aimPt = a; detail = d; });
                VerifyV48(found, "guest grounded stance overlaps ScorePlort: " + detail);
                Debug.Log("[V48] GUEST_STANCE " + detail + " feet=" + feetPos.ToString("F2"));

                // Send real ground feet position via Pose heartbeat so host keeps requester fresh (<= 0.6s)
                uint poseSeq = 2;
                Action sendPose = delegate()
                {
                    test.transport.SendWorld(new WorldFrame
                    {
                        Kind = WorldMessage.Pose,
                        Session = test.session,
                        Sequence = ++poseSeq,
                        Region = (byte)test.lastRegion,
                        X = feetPos.x,
                        Y = feetPos.y,
                        Z = feetPos.z
                    });
                };
                sendPose();
                yield return new WaitForSeconds(0.15f);

                // Refresh guest link snapshot timestamp after stance search so link.IsSynchronized stays true
                test.link.Acknowledge();
                test.link.SetSnapshot(Time.realtimeSinceStartup);
                // Seed normal local ammo slot 0 with 8 PINK_PLORT
                scene.PlayerState.Ammo.Clear();
                for (int i = 0; i < 8; i++) scene.PlayerState.Ammo.MaybeAddToSlot(Identifiable.Id.PINK_PLORT, null);
                scene.PlayerState.Ammo.SetAmmoSlot(0);
                int cur0 = scene.PlayerState.GetCurrency();

                float peakF = 1f;
                v48ExpelCount = 0; v48LastExpelTime = 0f; v48ShotLogs.Clear(); v48ShotTimes.Clear();
                v48TestStart = Time.realtimeSinceStartup;
                float nextPose = 0f;
                v48HoldAttack = true;
                float shootEnd = Time.realtimeSinceStartup + 8.0f;
                while (v48ExpelCount < 8 && Time.realtimeSinceStartup < shootEnd)
                {
                    if (Time.realtimeSinceStartup >= nextPose) { sendPose(); nextPose = Time.realtimeSinceStartup + 0.1f; }
                    V48Drain(socket, false, test, phases, ref doneFlag, ref releaseRx, ref saleRx, ref saleLocalRx, market);
                    V48AimCameraAt(scene.Player, aimPt);
                    float fSample = V48ReadFactor(market);
                    if (fSample > peakF) peakF = fSample;
                    yield return null;
                }
                v48HoldAttack = false;
                float drainEnd = Time.realtimeSinceStartup + 0.5f;
                while (Time.realtimeSinceStartup < drainEnd)
                {
                    if (Time.realtimeSinceStartup >= nextPose) { sendPose(); nextPose = Time.realtimeSinceStartup + 0.1f; }
                    V48Drain(socket, false, test, phases, ref doneFlag, ref releaseRx, ref saleRx, ref saleLocalRx, market);
                    float fSample = V48ReadFactor(market);
                    if (fSample > peakF) peakF = fSample;
                    yield return null;
                }
                int rem = scene.PlayerState.Ammo.GetSlotCount(0);
                // Request final Currency sync from host production Tick()
                V48SendPhase(send, "REQ_SYNC");
                string syncMsg = null;
                float syncDl = Time.realtimeSinceStartup + 3.0f;
                while (syncMsg == null && Time.realtimeSinceStartup < syncDl)
                {
                    V48Drain(socket, false, test, phases, ref doneFlag, ref releaseRx, ref saleRx, ref saleLocalRx, market);
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("SYNC|")) syncMsg = ph;
                    }
                    yield return null;
                }
                VerifyV48(syncMsg != null, "guest received SYNC");
                var sp = syncMsg.Split('|');
                int hSold = int.Parse(sp[1]), hPrice = int.Parse(sp[2]), hCurDelta = int.Parse(sp[3]);
                // Give UDP Currency packet a brief moment to apply
                float curDl = Time.realtimeSinceStartup + 1.0f;
                while (scene.PlayerState.GetCurrency() - cur0 != hCurDelta && Time.realtimeSinceStartup < curDl)
                {
                    V48Drain(socket, false, test, phases, ref doneFlag, ref releaseRx, ref saleRx, ref saleLocalRx, market);
                    yield return null;
                }
                int cur1 = scene.PlayerState.GetCurrency();
                int gCurDelta = cur1 - cur0;
                float earlyAvg = 0f, lateAvg = 0f;
                if (v48ShotTimes.Count >= 7)
                {
                    earlyAvg = ((v48ShotTimes[1] - v48ShotTimes[0]) + (v48ShotTimes[2] - v48ShotTimes[1]) + (v48ShotTimes[3] - v48ShotTimes[2])) / 3f;
                    int n = v48ShotTimes.Count;
                    lateAvg = ((v48ShotTimes[n - 1] - v48ShotTimes[n - 2]) + (v48ShotTimes[n - 2] - v48ShotTimes[n - 3]) + (v48ShotTimes[n - 3] - v48ShotTimes[n - 4])) / 3f;
                }
                yield return new WaitForSeconds(1.5f);
                V48Drain(socket, false, test, phases, ref doneFlag, ref releaseRx, ref saleRx, ref saleLocalRx, market);
                float decayedF = V48ReadFactor(market);
                Debug.Log(string.Format("[V48] GUEST_SUMMARY fired={0} saleRx={1} saleLocalRx={2} cur0={3} cur1={4} curDelta={5} expected={6} rem={7} earlyDt={8:F3} lateDt={9:F3} peakF={10:F2} decayedF={11:F2}",
                    v48ExpelCount, saleRx, saleLocalRx, cur0, cur1, gCurDelta, hSold * hPrice, rem, earlyAvg, lateAvg, peakF, decayedF));
                VerifyV48(saleLocalRx >= 6, "guest received >= 6 local Sale events (got " + saleLocalRx + ")");
                VerifyV48(gCurDelta == hSold * hPrice && gCurDelta == hCurDelta,
                    "guest curDelta == sold*price == host (" + gCurDelta + " == " + (hSold * hPrice) + " == " + hCurDelta + ")");
                VerifyV48(earlyAvg > 0f && lateAvg > 0f && lateAvg < earlyAvg,
                    "guest lateDt strictly shorter than earlyDt (" + lateAvg.ToString("F3") + " < " + earlyAvg.ToString("F3") + ")");
                VerifyV48(peakF >= 1.40f, "guest market acceleration factor ramped >= 1.40 (got " + peakF.ToString("F2") + ")");
                VerifyV48(Mathf.Abs(decayedF - 1.0f) < 0.05f, "guest market acceleration factor decayed to 1.00 (got " + decayedF.ToString("F2") + ")");
                send(new byte[] { V48Done });
                yield return new WaitForSeconds(0.25f);
            }

            v48HoldAttack = false;
            GuestVacuumActive = false;
            guestSession = null;
            active = null;
        }
    }
}
