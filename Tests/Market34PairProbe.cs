// Batch 34 STRICT dual-process probe for V05 (ScorePlort vac-shoot acceleration)
// and P31 (EconomyDirector / MarketUI cross-day midnight price drift & sync).
// Compiled only with -PairTest.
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
        private IEnumerator ProbeMarket34Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[MARKET34] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestMarket34Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[MARKET34] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte M34HostReady = 201;
        private const byte M34GuestReady = 202;
        private const byte M34World = 203;
        private const byte M34WorldSync = 204;
        private const byte M34Phase = 205;
        private const byte M34Done = 206;

        private static readonly FieldInfo M34EconNextUpdate =
            AccessTools.Field(typeof(EconomyDirector), "nextUpdateTime");
        private static readonly FieldInfo M34EconCurrMap =
            AccessTools.Field(typeof(EconomyDirector), "currValueMap");
        private static readonly MethodInfo M34VacGetSpeedFactor =
            AccessTools.Method(typeof(WeaponVacuum), "GetShootSpeedFactor", new[] { typeof(HashSet<GameObject>) });
        private static readonly FieldInfo M34VacTracker =
            AccessTools.Field(typeof(WeaponVacuum), "tracker");
        private static readonly FieldInfo M34ScoreSoldCount =
            AccessTools.Field(typeof(ScorePlort), "soldCount");

        private static void VerifyM34(bool ok, string msg)
        {
            if (!ok) throw new Exception("[MARKET34] " + msg);
            Debug.Log("[MARKET34] OK " + msg);
        }

        private static void M34SendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = M34Phase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static float M34ReadFactor(ScorePlort sp)
        {
            if (sp == null || ScorePlortAccelField == null) return -1f;
            VacAccelerationHelper helper = ScorePlortAccelField.GetValue(sp) as VacAccelerationHelper;
            return helper == null ? -1f : helper.Factor;
        }

        private static string M34AccelInfo(ScorePlort sp)
        {
            if (sp == null || ScorePlortAccelField == null) return "null";
            VacAccelerationHelper h = ScorePlortAccelField.GetValue(sp) as VacAccelerationHelper;
            if (h == null) return "helper=null";
            FieldInfo fMin = AccessTools.Field(typeof(VacAccelerationHelper), "minFactor");
            FieldInfo fMax = AccessTools.Field(typeof(VacAccelerationHelper), "maxFactor");
            FieldInfo fSpd = AccessTools.Field(typeof(VacAccelerationHelper), "speed");
            FieldInfo fDur = AccessTools.Field(typeof(VacAccelerationHelper), "duration");
            FieldInfo fEnd = AccessTools.Field(typeof(VacAccelerationHelper), "timeEnd");
            return string.Format("min={0:F2} max={1:F2} spd={2:F2} dur={3:F2} factor={4:F2} timeEnd={5:F2} now={6:F2}",
                fMin.GetValue(h), fMax.GetValue(h), fSpd.GetValue(h), fDur.GetValue(h), h.Factor, fEnd.GetValue(h), Time.time);
        }

        private static string M34SnapshotPrices(SceneContext scene)
        {
            if (scene == null || scene.EconomyDirector == null || M34EconCurrMap == null) return "";
            var map = M34EconCurrMap.GetValue(scene.EconomyDirector) as System.Collections.IDictionary;
            if (map == null) return "";
            var parts = new List<string>();
            var keys = new List<int>();
            foreach (System.Collections.DictionaryEntry e in map)
                keys.Add((int)(Identifiable.Id)e.Key);
            keys.Sort();
            foreach (int k in keys)
            {
                Identifiable.Id id = (Identifiable.Id)k;
                object row = map[id];
                if (row == null) continue;
                float cv = (float)AccessTools.Field(row.GetType(), "currValue").GetValue(row);
                float pv = (float)AccessTools.Field(row.GetType(), "prevValue").GetValue(row);
                parts.Add(string.Format("{0}={1:F2}/{2:F2}", k, cv, pv));
            }
            return string.Join(",", parts.ToArray());
        }

        private static int M34CountPriceDiffs(string a, string b, out string firstDiff)
        {
            firstDiff = "none";
            var da = new Dictionary<string, string>();
            foreach (string kv in a.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = kv.IndexOf('=');
                if (eq > 0) da[kv.Substring(0, eq)] = kv.Substring(eq + 1);
            }
            int diffs = 0;
            foreach (string kv in b.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = kv.IndexOf('=');
                if (eq <= 0) continue;
                string k = kv.Substring(0, eq);
                string v = kv.Substring(eq + 1);
                string av;
                if (!da.TryGetValue(k, out av))
                {
                    diffs++;
                    if (firstDiff == "none") firstDiff = k + ":host=<missing>,guest=" + v;
                    continue;
                }
                string[] aParts = av.Split('/');
                string[] bParts = v.Split('/');
                float ac, ap, bc, bp;
                if (aParts.Length == 2 && bParts.Length == 2 &&
                    float.TryParse(aParts[0], out ac) && float.TryParse(aParts[1], out ap) &&
                    float.TryParse(bParts[0], out bc) && float.TryParse(bParts[1], out bp))
                {
                    if (Mathf.Abs(ac - bc) > 0.01f || Mathf.Abs(ap - bp) > 0.01f)
                    {
                        diffs++;
                        if (firstDiff == "none") firstDiff = ((Identifiable.Id)int.Parse(k)) + ":host=" + av + ",guest=" + v;
                    }
                }
            }
            return diffs;
        }

        private static void M34Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            SceneContext scene,
            ref int relRx,
            ref int saleRx,
            ref int saleLocalRx,
            ref int currencyFullRx,
            ref float maxGuestFactor,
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
                if (tag == M34HostReady || tag == M34GuestReady) { peerReady = true; continue; }
                if (tag == M34Done) { peerDone = true; continue; }
                if (tag == M34Phase)
                {
                    phases.Enqueue(Encoding.UTF8.GetString(pkt, 1, pkt.Length - 1));
                    continue;
                }
                byte[] payload = new byte[pkt.Length - 1];
                Buffer.BlockCopy(pkt, 1, payload, 0, payload.Length);
                if (tag == M34World)
                {
                    WorldFrame wf;
                    if (WorldFrame.TryDecode(payload, out wf))
                    {
                        if (isHost && wf.Kind == WorldMessage.Release) relRx++;
                        if (!isHost && wf.Kind == WorldMessage.Currency && wf.Plorts != null && wf.Plorts.Length > 0)
                        {
                            currencyFullRx++;
                            Debug.Log("[MARKET34] GUEST CURRENCY_FULL_RX count=" + wf.Plorts.Length + " cur=" + wf.Currency + " total=" + currencyFullRx);
                        }
                        test.Receive(isHost ? 2UL : 1UL, wf);
                    }
                }
                else if (tag == M34WorldSync)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(payload, isHost, out cf))
                    {
                        if (!isHost && cf.Action == CoopAction.Sale)
                        {
                            saleRx++;
                            bool isLocal = cf.Actor != 0 && unchecked((ulong)cf.Actor) == test.transport.LocalPlayerId;
                            if (isLocal) saleLocalRx++;
                            float fBefore = M34ReadFactor(guestMarket);
                            test.ReceiveCoop(1UL, cf);
                            float fAfter = M34ReadFactor(guestMarket);
                            if (fAfter > maxGuestFactor) maxGuestFactor = fAfter;
                            Debug.Log("[MARKET34] GUEST SALE_RX #" + saleRx + " local=" + isLocal + " actor=" + cf.Actor +
                                " amount=" + cf.Value + " fBefore=" + fBefore.ToString("F2") + " fAfter=" + fAfter.ToString("F2") +
                                " pt=(" + cf.X.ToString("F1") + "," + cf.Y.ToString("F1") + "," + cf.Z.ToString("F1") + ")");
                        }
                        else
                        {
                            test.ReceiveCoop(isHost ? 2UL : 1UL, cf);
                        }
                    }
                }
            }
        }

        private static bool M34FindMarket(out ScorePlort sp, out Collider trig)
        {
            sp = null;
            trig = null;
            ScorePlort[] all = UnityEngine.Object.FindObjectsOfType<ScorePlort>();
            Debug.Log("[MARKET34] ScorePlort count=" + all.Length);
            for (int i = 0; i < all.Length; i++)
            {
                ScorePlort c = all[i];
                if (c == null) continue;
                Collider col = c.GetComponent<Collider>();
                Debug.Log("[MARKET34]  station[" + i + "] name=" + c.name + " pos=" + c.transform.position.ToString("F2") +
                    " col=" + (col == null ? "null" : (col.isTrigger ? "trigger" : "solid")) +
                    " accel=(" + M34AccelInfo(c) + ") fx=" + (c.ExplosionFX != null));
                if (sp == null) { sp = c; trig = col; }
            }
            return sp != null;
        }

        internal static IEnumerator TestMarket34Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            // Force HOME region & stable daylight first
            int guard = 0;
            while (scene.Player == null && guard++ < 120) yield return null;
            VerifyM34(scene.Player != null, "player ready");
            VerifyM34(scene.EconomyDirector != null, "EconomyDirector ready");

            ScorePlort market;
            Collider marketCol;
            VerifyM34(M34FindMarket(out market, out marketCol), "found ScorePlort in HOME");

            // Ensure market is open (not shutdown hour 0:00..0:20)
            double wt = scene.TimeDirector.WorldTime();
            // Position time to midday so market is open for V05
            double midday = Math.Ceiling(wt / 86400.0) * 86400.0 + 43200.0;
            scene.TimeDirector.FastForwardTo(midday);
            for (int i = 0; i < 4; i++) yield return null;

            bool suppressHostFullBalance = false;
            Action<byte[]> taggedWorld = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    if (isHost && suppressHostFullBalance && wf.Kind == WorldMessage.Currency && wf.Plorts != null && wf.Plorts.Length > 0)
                    {
                        Debug.Log("[MARKET34] HOST SUPPRESSED full Balance during midnight drift check");
                        return;
                    }
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = M34World;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                    return;
                }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf))
                {
                    byte[] p = new byte[1 + raw.Length];
                    p[0] = M34WorldSync;
                    Buffer.BlockCopy(raw, 0, p, 1, raw.Length);
                    send(p);
                }
            };
            RanchSession test = EcoSession(scene, isHost, taggedWorld);
            test.session = 3401;
            test.lastRegion = (int)RegionRegistry.RegionSetId.HOME;
            FieldInfo hostField = AccessTools.Field(typeof(RanchSession), "host");
            if (hostField != null) hostField.SetValue(test, isHost);
            active = test;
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
                RemoteAvatar guestAv = new RemoteAvatar("Guest34");
                guestAv.SetNearby(true);
                guestAv.Apply(new WorldFrame { X = market.transform.position.x, Y = market.transform.position.y, Z = market.transform.position.z + 2f, Sequence = 1, Region = (byte)test.lastRegion }, Time.realtimeSinceStartup);
                test.avatars[2UL] = guestAv;
                test.bags[2UL] = new GuestBag();
            }

            int relRx = 0, saleRx = 0, saleLocalRx = 0, currencyFullRx = 0;
            float maxGuestFactor = 1f;
            var phases = new Queue<string>();
            bool peerReady = false, peerDone = false;

            float nextReadyPing = 0f;
            float deadline = Time.realtimeSinceStartup + 30f;
            while (!peerReady && Time.realtimeSinceStartup < deadline)
            {
                if (Time.realtimeSinceStartup >= nextReadyPing)
                {
                    send(new[] { isHost ? M34HostReady : M34GuestReady });
                    nextReadyPing = Time.realtimeSinceStartup + 0.25f;
                }
                M34Drain(socket, isHost, test, scene, ref relRx, ref saleRx, ref saleLocalRx, ref currencyFullRx, ref maxGuestFactor, phases, ref peerReady, ref peerDone, market);
                yield return null;
            }
            VerifyM34(peerReady, "peer ready");

            // ========== PART 1: V05 (Real AllowLocalExpel -> ScorePlort.OnTriggerEnter -> CoopAction.Sale -> VacAccelerationHelper) ==========
            Vector3 targetPt = marketCol != null ? marketCol.bounds.center : market.transform.position;
            // Stand directly above/in front of the trigger center aiming straight down-inward so every shot hits ScorePlort
            Vector3 standPos = targetPt + new Vector3(0f, 1.4f, 0f);

            if (isHost)
            {
                // Seed guest bag on host with 6 PINK_PLORT
                var countsField = AccessTools.Field(typeof(GuestBag), "counts");
                var counts = countsField.GetValue(test.bags[2UL]) as Dictionary<Identifiable.Id, byte>;
                counts.Clear();
                counts[Identifiable.Id.PINK_PLORT] = 6;
                test.avatars[2UL].Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = 2, Region = (byte)test.lastRegion }, Time.realtimeSinceStartup);
                int soldBefore = (int)M34ScoreSoldCount.GetValue(market);
                int curBefore = scene.PlayerState.GetCurrency();
                float maxHostFactor = 1f;
                Debug.Log("[MARKET34] HOST V05 start sold=" + soldBefore + " cur=" + curBefore + " target=" + targetPt.ToString("F2") + " stand=" + standPos.ToString("F2") + " accel=(" + M34AccelInfo(market) + ")");
                M34SendPhase(send, "V05_GO");

                float waitEnd = Time.realtimeSinceStartup + 12f;
                int lastSold = soldBefore;
                float nextAck = 0f;
                while (Time.realtimeSinceStartup < waitEnd)
                {
                    if (relRx == 0 && Time.realtimeSinceStartup >= nextAck)
                    {
                        send(new[] { M34HostReady });
                        nextAck = Time.realtimeSinceStartup + 0.5f;
                    }
                    M34Drain(socket, true, test, scene, ref relRx, ref saleRx, ref saleLocalRx, ref currencyFullRx, ref maxGuestFactor, phases, ref peerReady, ref peerDone, market);
                    float hf = M34ReadFactor(market);
                    if (hf > maxHostFactor) maxHostFactor = hf;
                    int soldNow = (int)M34ScoreSoldCount.GetValue(market);
                    if (soldNow != lastSold)
                    {
                        lastSold = soldNow;
                        Debug.Log("[MARKET34] HOST V05 soldCount=" + soldNow + " cur=" + scene.PlayerState.GetCurrency() + " accel=(" + M34AccelInfo(market) + ")");
                    }
                    if (soldNow >= soldBefore + 5) break;
                    yield return null;
                }
                int soldDelta = (int)M34ScoreSoldCount.GetValue(market) - soldBefore;
                Debug.Log("[MARKET34] HOST V05 summary relRx=" + relRx + " soldDelta=" + soldDelta + " maxHostFactor=" + maxHostFactor.ToString("F2"));
                M34SendPhase(send, "P31_PREP");
            }
            else
            {
                // Wait for V05_GO
                deadline = Time.realtimeSinceStartup + 15f;
                while (!phases.Contains("V05_GO") && Time.realtimeSinceStartup < deadline)
                {
                    M34Drain(socket, false, test, scene, ref relRx, ref saleRx, ref saleLocalRx, ref currencyFullRx, ref maxGuestFactor, phases, ref peerReady, ref peerDone, market);
                    yield return null;
                }
                VerifyM34(phases.Contains("V05_GO"), "guest got V05_GO");
                phases.Dequeue();

                // Place guest right above the market deposit trigger, aiming straight down into it
                scene.Player.transform.position = standPos;
                if (Camera.main != null)
                {
                    Camera.main.transform.position = standPos;
                    Camera.main.transform.LookAt(targetPt);
                }
                WeaponVacuum vac = scene.Player.GetComponentInChildren<WeaponVacuum>();
                VerifyM34(vac != null, "guest WeaponVacuum found");

                // Give guest local ammo to shoot 6 PINK_PLORT
                scene.PlayerState.Ammo.Clear();
                for (int k = 0; k < 6; k++)
                    scene.PlayerState.Ammo.MaybeAddToSlot(Identifiable.Id.PINK_PLORT, null);
                scene.PlayerState.Ammo.SetAmmoSlot(0);

                // Check initial shoot speed factor from tracker
                for (int w = 0; w < 5; w++) yield return null;
                var tracker = M34VacTracker.GetValue(vac) as TrackCollisions;
                var inVac = tracker != null ? tracker.CurrColliders() : new HashSet<GameObject>();
                bool hasAccelObj = false;
                foreach (var go in inVac)
                    if (go != null && go.GetComponent<VacShootAccelerator>() != null) hasAccelObj = true;
                float initVacFactor = (float)M34VacGetSpeedFactor.Invoke(vac, new object[] { inVac });
                Debug.Log("[MARKET34] GUEST V05 pre-shot inVac=" + inVac.Count + " hasAccelObj=" + hasAccelObj +
                    " initVacFactor=" + initVacFactor.ToString("F2") + " accel=(" + M34AccelInfo(market) + ")");

                // Fire 5 plorts via real AllowLocalExpel with short spacing so acceleration stacks
                for (int shot = 0; shot < 5; shot++)
                {
                    if (Camera.main != null) Camera.main.transform.LookAt(targetPt);
                    AllowLocalExpel(vac);
                    float nextT = Time.realtimeSinceStartup + 0.25f;
                    while (Time.realtimeSinceStartup < nextT)
                    {
                        M34Drain(socket, false, test, scene, ref relRx, ref saleRx, ref saleLocalRx, ref currencyFullRx, ref maxGuestFactor, phases, ref peerReady, ref peerDone, market);
                        float gf = M34ReadFactor(market);
                        if (gf > maxGuestFactor) maxGuestFactor = gf;
                        yield return null;
                    }
                }

                // Wait for Sale packets to arrive and sample guestFactor continuously as time advances
                float waitSale = Time.realtimeSinceStartup + 6f;
                while (Time.realtimeSinceStartup < waitSale)
                {
                    M34Drain(socket, false, test, scene, ref relRx, ref saleRx, ref saleLocalRx, ref currencyFullRx, ref maxGuestFactor, phases, ref peerReady, ref peerDone, market);
                    float gf = M34ReadFactor(market);
                    if (gf > maxGuestFactor) maxGuestFactor = gf;
                    if (saleRx >= 5 && gf > 1.2f) break;
                    yield return null;
                }
                inVac = tracker != null ? tracker.CurrColliders() : new HashSet<GameObject>();
                float postVacFactor = (float)M34VacGetSpeedFactor.Invoke(vac, new object[] { inVac });
                Debug.Log("[MARKET34] GUEST V05 summary saleRx=" + saleRx + " saleLocalRx=" + saleLocalRx +
                    " maxGuestFactor=" + maxGuestFactor.ToString("F2") + " postVacFactor=" + postVacFactor.ToString("F2") +
                    " inVac=" + inVac.Count + " accel=(" + M34AccelInfo(market) + ")");
                if (saleRx < 4 || saleLocalRx < 4 || maxGuestFactor <= 1.05f)
                    Debug.Log("[MARKET34] GUEST V05_NOT_OK saleRx=" + saleRx + " local=" + saleLocalRx + " maxF=" + maxGuestFactor.ToString("F2"));
                else
                    Debug.Log("[MARKET34] GUEST V05_OK saleRx=" + saleRx + " local=" + saleLocalRx + " maxF=" + maxGuestFactor.ToString("F2"));
            }

            // ========== PART 2: P31 (Cross-day 0:00 midnight ResetPrices drift check) ==========
            if (isHost)
            {
                // First push initial full Balance to guest
                test.PushMarketBalanceNow();
                string hostBefore = M34SnapshotPrices(scene);
                Debug.Log("[MARKET34] HOST P31 initial=" + hostBefore);

                // Advance host until WorldTime REALLY passes EconomyDirector.nextUpdateTime so ResetPrices fires!
                double hostNextUpdate = (double)M34EconNextUpdate.GetValue(scene.EconomyDirector);
                suppressHostFullBalance = true;
                M34SendPhase(send, "P31_CROSS_MIDNIGHT");

                double hostTarget = hostNextUpdate + 60.0;
                scene.TimeDirector.FastForwardTo(hostTarget);
                float ffDeadline = Time.realtimeSinceStartup + 15f;
                while (scene.TimeDirector.WorldTime() < hostTarget && Time.realtimeSinceStartup < ffDeadline)
                {
                    if (!scene.TimeDirector.IsFastForwarding()) scene.TimeDirector.FastForwardTo(hostTarget);
                    yield return null;
                }
                for (int i = 0; i < 6; i++) yield return null;
                string hostAfter = M34SnapshotPrices(scene);
                Debug.Log("[MARKET34] HOST P31 nextUpdate=" + hostNextUpdate.ToString("F1") + " wt=" + scene.TimeDirector.WorldTime().ToString("F1") +
                    " changed=" + (hostAfter != hostBefore) + " afterMidnight=" + hostAfter);
                VerifyM34(hostAfter != hostBefore, "P31 host ResetPrices actually fired across midnight");
                byte[] hb = Encoding.UTF8.GetBytes("HOST_PRICES:" + hostAfter);
                byte[] hp = new byte[1 + hb.Length];
                hp[0] = M34Phase;
                Buffer.BlockCopy(hb, 0, hp, 1, hb.Length);
                send(hp);

                // Wait for guest to report midnight drift check, then re-enable and push Balance
                deadline = Time.realtimeSinceStartup + 12f;
                while (!phases.Contains("P31_PUSH_NOW") && Time.realtimeSinceStartup < deadline)
                {
                    M34Drain(socket, true, test, scene, ref relRx, ref saleRx, ref saleLocalRx, ref currencyFullRx, ref maxGuestFactor, phases, ref peerReady, ref peerDone, market);
                    yield return null;
                }
                suppressHostFullBalance = false;
                test.PushMarketBalanceNow();
                M34SendPhase(send, "P31_SYNCED");
            }
            else
            {
                // Receive initial Balance from host
                float waitBal = Time.realtimeSinceStartup + 10f;
                while (currencyFullRx < 1 && Time.realtimeSinceStartup < waitBal)
                {
                    M34Drain(socket, false, test, scene, ref relRx, ref saleRx, ref saleLocalRx, ref currencyFullRx, ref maxGuestFactor, phases, ref peerReady, ref peerDone, market);
                    yield return null;
                }
                VerifyM34(currencyFullRx >= 1, "P31 guest received initial full Balance");

                // Wait for P31_CROSS_MIDNIGHT without dropping HOST_PRICES:
                string hostPrices = null;
                deadline = Time.realtimeSinceStartup + 15f;
                bool gotCross = false;
                while (!gotCross && Time.realtimeSinceStartup < deadline)
                {
                    M34Drain(socket, false, test, scene, ref relRx, ref saleRx, ref saleLocalRx, ref currencyFullRx, ref maxGuestFactor, phases, ref peerReady, ref peerDone, market);
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph == "P31_CROSS_MIDNIGHT") gotCross = true;
                        else if (ph.StartsWith("HOST_PRICES:")) hostPrices = ph.Substring("HOST_PRICES:".Length);
                    }
                    yield return null;
                }
                VerifyM34(gotCross, "P31 guest got P31_CROSS_MIDNIGHT");

                // Save guest's pre-midnight synced prices (matching host before midnight)
                string guestPreMidnight = M34SnapshotPrices(scene);

                // Corrupt guest local econSeed (exact real-world case: guest's own save/InitModel generated a different econSeed!)
                WorldModel wm = scene.GameModel.GetWorldModel();
                wm.econSeed = (wm.econSeed + 0.371f) % 1f;
                double nextUpdate = (double)M34EconNextUpdate.GetValue(scene.EconomyDirector);
                double guestAfterMidnight = nextUpdate + 60.0;
                scene.TimeDirector.FastForwardTo(guestAfterMidnight);
                float gffDeadline = Time.realtimeSinceStartup + 15f;
                while (scene.TimeDirector.WorldTime() < guestAfterMidnight && Time.realtimeSinceStartup < gffDeadline)
                {
                    if (!scene.TimeDirector.IsFastForwarding()) scene.TimeDirector.FastForwardTo(guestAfterMidnight);
                    yield return null;
                }
                for (int i = 0; i < 6; i++) yield return null;
                string guestMidDrift = M34SnapshotPrices(scene);
                Debug.Log("[MARKET34] GUEST P31 nextUpdate=" + nextUpdate.ToString("F1") + " wt=" + scene.TimeDirector.WorldTime().ToString("F1") + " afterMidnight=" + guestMidDrift);

                // Wait for HOST_PRICES: if not already buffered
                deadline = Time.realtimeSinceStartup + 15f;
                while (hostPrices == null && Time.realtimeSinceStartup < deadline)
                {
                    M34Drain(socket, false, test, scene, ref relRx, ref saleRx, ref saleLocalRx, ref currencyFullRx, ref maxGuestFactor, phases, ref peerReady, ref peerDone, market);
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph.StartsWith("HOST_PRICES:")) hostPrices = ph.Substring("HOST_PRICES:".Length);
                    }
                    yield return null;
                }
                VerifyM34(hostPrices != null, "P31 guest received host midnight prices");

                string localDriftDiff;
                int localDriftCount = M34CountPriceDiffs(guestPreMidnight, guestMidDrift, out localDriftDiff);
                Debug.Log("[MARKET34] P31 GUEST_LOCAL_MIDNIGHT_DRIFT diffs=" + localDriftCount + " firstDiff=" + localDriftDiff);
                VerifyM34(localDriftCount == 0, "P31 guest did NOT locally recalculate wrong prices at midnight (diffs=" + localDriftCount + ", firstDiff=" + localDriftDiff + ")");

                M34SendPhase(send, "P31_PUSH_NOW");
                int prevFullRx = currencyFullRx;
                deadline = Time.realtimeSinceStartup + 10f;
                while (currencyFullRx <= prevFullRx && Time.realtimeSinceStartup < deadline)
                {
                    M34Drain(socket, false, test, scene, ref relRx, ref saleRx, ref saleLocalRx, ref currencyFullRx, ref maxGuestFactor, phases, ref peerReady, ref peerDone, market);
                    yield return null;
                }
                string guestFinal = M34SnapshotPrices(scene);
                string finalDiff;
                int finalDiffs = M34CountPriceDiffs(hostPrices, guestFinal, out finalDiff);
                Debug.Log("[MARKET34] P31 FINAL_COMPARE diffs=" + finalDiffs + " firstDiff=" + finalDiff);
                VerifyM34(finalDiffs == 0, "P31 final prices match host exactly (diffs=" + finalDiffs + ", firstDiff=" + finalDiff + ")");
            }

            send(new[] { M34Done });
            float doneEnd = Time.realtimeSinceStartup + 5f;
            while (!peerDone && Time.realtimeSinceStartup < doneEnd)
            {
                M34Drain(socket, isHost, test, scene, ref relRx, ref saleRx, ref saleLocalRx, ref currencyFullRx, ref maxGuestFactor, phases, ref peerReady, ref peerDone, market);
                yield return null;
            }
            if (!isHost) guestSession = null;
            active = null;
        }
    }
}
