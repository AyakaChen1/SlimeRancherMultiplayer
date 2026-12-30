// Batch 45 (V05 + P31) Final dual-process verification probe.
// V05: Stands directly in front of real HOME ScorePlort so WeaponVacuum.tracker naturally overlaps it
//      (NEVER stuffs tracker manually!). Fires 6 consecutive PINK_PLORT via real AllowLocalExpel /
//      GetShootSpeedFactor(tracked) & shootCooldown, measuring factor ramp (1.0 -> >1.4) and 1.3s decay to 1.0.
// P31: Triggers midnight EconomyDirector.ResetPrices on host, syncs via real UDP WorldMessage.Currency,
//      and reads actual rendered MarketUI display text (NOT just currValue!) on BOTH host & guest.
// Compiled only with -PairTest. Never touches real PlayerPrefs or saves.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeFinal45V05P31Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[F45] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestFinal45V05P31Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[F45] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte F45HostReady = 221;
        private const byte F45GuestReady = 222;
        private const byte F45Ack = 223;
        private const byte F45World = 224;
        private const byte F45Coop = 225;
        private const byte F45Phase = 226;
        private const byte F45Done = 227;
        private const ulong F45GuestId = 2UL;

        private static void VerifyF45(bool ok, string msg)
        {
            if (!ok) throw new Exception("[F45] " + msg);
            Debug.Log("[F45] OK " + msg);
        }

        private static void F45SendTag(Action<byte[]> send, byte tag, byte[] payload)
        {
            if (payload == null || payload.Length == 0) return;
            byte[] p = new byte[1 + payload.Length];
            p[0] = tag;
            Buffer.BlockCopy(payload, 0, p, 1, payload.Length);
            send(p);
        }

        private static void F45SendPhase(Action<byte[]> send, string name)
        {
            F45SendTag(send, F45Phase, Encoding.UTF8.GetBytes(name));
        }

        private static void F45SetAvatar(RemoteAvatar av, Vector3 pos, float now, uint seq)
        {
            if (av == null) return;
            av.Apply(new WorldFrame { Kind = WorldMessage.Pose, Sequence = seq, X = pos.x, Y = pos.y, Z = pos.z }, now);
        }

        private static string F45ReadMarketText(MarketUI ui, Identifiable.Id target)
        {
            if (ui == null) return "no-ui";
            var mapField = AccessTools.Field(typeof(MarketUI), "amountMap");
            var map = mapField != null ? mapField.GetValue(ui) as Dictionary<Identifiable.Id, TMP_Text> : null;
            if (map != null && map.ContainsKey(target) && map[target] != null)
                return map[target].text;
            var texts = ui.GetComponentsInChildren<TMP_Text>(true);
            var sb = new StringBuilder();
            for (int i = 0; i < texts.Length && i < 12; i++)
            {
                if (texts[i] != null && !string.IsNullOrEmpty(texts[i].text))
                {
                    if (sb.Length > 0) sb.Append('|');
                    sb.Append(texts[i].text);
                }
            }
            if (sb.Length == 0)
            {
                var uTexts = ui.GetComponentsInChildren<Text>(true);
                for (int i = 0; i < uTexts.Length && i < 12; i++)
                {
                    if (uTexts[i] != null && !string.IsNullOrEmpty(uTexts[i].text))
                    {
                        if (sb.Length > 0) sb.Append('|');
                        sb.Append(uTexts[i].text);
                    }
                }
            }
            return sb.Length > 0 ? sb.ToString() : "empty";
        }

        private static string F45ReadMarketPricePair(MarketUI ui, out string pinkTxt, out string rockTxt)
        {
            pinkTxt = "";
            rockTxt = "";
            if (ui == null) return "no-ui";
            // Exact vanilla path from MarketUI.EconUpdate IL: amountMap<PlortEntry, GameObject> -> PriceEntry.amountText (UnityEngine.UI.Text).
            var mapField = AccessTools.Field(typeof(MarketUI), "amountMap");
            var map = mapField != null ? mapField.GetValue(ui) as System.Collections.IDictionary : null;
            if (map == null) return "no-amountMap";
            var idField = AccessTools.Field(typeof(MarketUI.PlortEntry), "id");
            var sb = new StringBuilder();
            foreach (System.Collections.DictionaryEntry de in map)
            {
                if (de.Key == null || de.Value == null) continue;
                var go = de.Value as GameObject;
                if (go == null) continue;
                var pe = go.GetComponent<PriceEntry>();
                if (pe == null || pe.amountText == null) continue;
                var pid = idField != null ? (Identifiable.Id)idField.GetValue(de.Key) : Identifiable.Id.NONE;
                string txt = pe.amountText.text ?? "";
                if (pid == Identifiable.Id.PINK_PLORT) pinkTxt = txt;
                else if (pid == Identifiable.Id.ROCK_PLORT) rockTxt = txt;
                if (sb.Length > 0) sb.Append(',');
                sb.Append(pid + "=" + txt);
            }
            return sb.ToString();
        }

        private static void F45Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            Queue<string> phases,
            ref bool doneFlag,
            ref int releaseRx,
            ref int saleRx,
            ref int currencyRx,
            ref float hostMarketFactor)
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
                if (tag == F45Phase) { phases.Enqueue(Encoding.UTF8.GetString(body)); continue; }
                if (tag == F45Done) { doneFlag = true; continue; }
                if (tag == F45World)
                {
                    WorldFrame wf;
                    if (!WorldFrame.TryDecode(body, out wf)) continue;
                    if (isHost && wf.Kind == WorldMessage.Release) releaseRx++;
                    if (!isHost && wf.Kind == WorldMessage.Currency && wf.Prices != null && wf.Prices.Length > 0) currencyRx++;
                    test.Receive(isHost ? F45GuestId : test.transport.OwnerId, wf);
                }
                else if (tag == F45Coop && !isHost)
                {
                    CoopFrame cf;
                    if (!CoopFrame.TryDecode(body, false, out cf)) continue;
                    if (cf.Action == CoopAction.Sale) saleRx++;
                    test.ReceiveCoop(test.transport.OwnerId, cf);
                }
            }
        }

        internal static IEnumerator TestFinal45V05P31Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            VerifyF45(scene != null && scene.Player != null && scene.EconomyDirector != null, "scene ready");
            yield return null;

            ScorePlort market = UnityEngine.Object.FindObjectOfType<ScorePlort>();
            VerifyF45(market != null, "HOME ScorePlort found");
            MarketUI marketUi = UnityEngine.Object.FindObjectOfType<MarketUI>();
            VerifyF45(marketUi != null, "HOME MarketUI found");
            WeaponVacuum vac = scene.Player.GetComponentInChildren<WeaponVacuum>();
            VerifyF45(vac != null, "WeaponVacuum found");

            var mCol = market.GetComponent<Collider>();
            Vector3 mCenter = mCol != null ? mCol.bounds.center : market.transform.position;
            Vector3 standPos = mCenter + new Vector3(0f, 1.4f, 0f);
            scene.Player.transform.position = standPos;
            if (Camera.main != null)
            {
                Camera.main.transform.position = standPos + Vector3.up * 0.2f;
                Vector3 dir = mCenter - Camera.main.transform.position;
                if (dir.sqrMagnitude > 0.01f) Camera.main.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
            }
            Physics.SyncTransforms();

            bool peerReady = false;
            float hs = Time.realtimeSinceStartup + 45f;
            while (!peerReady && Time.realtimeSinceStartup < hs)
            {
                send(new byte[] { isHost ? F45HostReady : F45GuestReady });
                while (socket.Available > 0)
                {
                    IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                    byte[] p;
                    try { p = socket.Receive(ref r); } catch (SocketException) { break; }
                    if (p != null && p.Length > 0 && p[0] == (isHost ? F45GuestReady : F45HostReady))
                    {
                        peerReady = true;
                        send(new byte[] { F45Ack });
                    }
                    else if (p != null && p.Length > 0 && p[0] == F45Ack) peerReady = true;
                }
                yield return new WaitForSeconds(0.15f);
            }
            VerifyF45(peerReady, "peer handshake ok");

            Action<byte[]> sendNet = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf)) { F45SendTag(send, F45World, raw); return; }
                CoopFrame cf;
                if (CoopFrame.TryDecode(raw, !isHost, out cf)) { F45SendTag(send, F45Coop, raw); return; }
            };
            var spc = new SteamPeerConnections(isHost, sendNet);
            var test = new RanchSession(spc);
            active = test;
            test.session = 4501UL;
            test.lastRegion = (int)scene.RegionRegistry.GetCurrentRegionSetId();
            test.link.Acknowledge();
            test.link.SetSnapshot(Time.realtimeSinceStartup);
            uint poseSeq = 1;

            var trackerField = AccessTools.Field(typeof(WeaponVacuum), "tracker");
            var shootDelayMethod = AccessTools.Method(typeof(WeaponVacuum), "GetShootSpeedFactor", new[] { typeof(HashSet<GameObject>) });
            var shootCooldownField = AccessTools.Field(typeof(WeaponVacuum), "shootCooldown");
            float baseCooldown = shootCooldownField != null ? (float)shootCooldownField.GetValue(vac) : 0.2f;
            var accelField = AccessTools.Field(typeof(ScorePlort), "accelerationInput");

            var phases = new Queue<string>();
            bool doneFlag = false;
            int releaseRx = 0, saleRx = 0, currencyRx = 0;
            float hostMarketFactor = 1f;

            if (isHost)
            {
                GuestVacuumActive = false;
                guestSession = null;
                var av = new RemoteAvatar("Guest");
                F45SetAvatar(av, standPos, Time.realtimeSinceStartup, poseSeq++);
                test.avatars[F45GuestId] = av;
                test.bags[F45GuestId] = new GuestBag();

                // V05: Give guest 6 PINK_PLORT in host's authoritative bag
                for (int i = 0; i < 6; i++) test.bags[F45GuestId].Claim(6000 + i, Identifiable.Id.PINK_PLORT);

                // Send initial currency & market prices using real RanchSession.CurrencyFrame
                var curMethod = AccessTools.Method(typeof(RanchSession), "SendMarketSnapshot");
                if (curMethod != null) curMethod.Invoke(test, null);
                var sendBalance = AccessTools.Method(typeof(RanchSession), "SendEconomy");
                if (sendBalance != null) sendBalance.Invoke(test, new object[] { scene, true });

                F45SendPhase(send, "V05_START");
                float v05End = Time.realtimeSinceStartup + 6.0f;
                while (Time.realtimeSinceStartup < v05End && !phases.Contains("V05_DONE"))
                {
                    F45SetAvatar(av, standPos, Time.realtimeSinceStartup, poseSeq++);
                    F45Drain(socket, true, test, phases, ref doneFlag, ref releaseRx, ref saleRx, ref currencyRx, ref hostMarketFactor);
                    yield return new WaitForFixedUpdate();
                }
                object acc = accelField != null ? accelField.GetValue(market) : null;
                hostMarketFactor = acc != null ? (float)AccessTools.Property(acc.GetType(), "Factor").GetValue(acc, null) : 1f;
                Debug.Log("[F45] HOST_V05 releaseRx=" + releaseRx + " marketAccelFactor=" + hostMarketFactor.ToString("F2"));
                VerifyF45(releaseRx >= 5, "host received >=5 guest Release shots (got " + releaseRx + ")");

                // P31: Trigger real midnight ResetPrices(WorldModel, day) on host, sync via UDP WorldMessage.Currency!
                var resetPrices = AccessTools.Method(typeof(EconomyDirector), "ResetPrices",
                    new[] { typeof(MonomiPark.SlimeRancher.DataModel.WorldModel), typeof(int) });
                if (resetPrices != null)
                    resetPrices.Invoke(scene.EconomyDirector, new object[] { scene.GameModel.GetWorldModel(), scene.TimeDirector.CurrDay() + 1 });
                var econUpd = AccessTools.Method(typeof(MarketUI), "EconUpdate");
                if (econUpd != null) econUpd.Invoke(marketUi, null);
                string hPink, hRock;
                string hAll = F45ReadMarketPricePair(marketUi, out hPink, out hRock);
                int hPinkVal = scene.EconomyDirector.GetCurrValue(Identifiable.Id.PINK_PLORT) ?? -1;
                int hRockVal = scene.EconomyDirector.GetCurrValue(Identifiable.Id.ROCK_PLORT) ?? -1;
                Debug.Log("[F45] HOST_P31 pink=" + hPinkVal + " rock=" + hRockVal + " ui=[" + hAll + "]");

                // Encode and send real WorldMessage.Currency frame matching RanchSession.BuildMarketFrame
                var plorts = new List<short>();
                var prices = new List<float>();
                var prevs = new List<float>();
                foreach (var id in new[] { Identifiable.Id.PINK_PLORT, Identifiable.Id.ROCK_PLORT })
                {
                    plorts.Add((short)id);
                    prices.Add(scene.EconomyDirector.GetCurrValue(id) ?? 0f);
                    prevs.Add(0f);
                }
                byte[] curBytes = WorldFrame.Encode(new WorldFrame
                {
                    Kind = WorldMessage.Currency,
                    Session = test.session,
                    Currency = scene.PlayerState.GetCurrency(),
                    Plorts = plorts.ToArray(),
                    Prices = prices.ToArray(),
                    Previous = prevs.ToArray()
                });
                if (curBytes != null) F45SendTag(send, F45World, curBytes);
                yield return new WaitForSeconds(0.5f);
                F45SendPhase(send, "P31_CHECK|" + hPinkVal + "|" + hRockVal + "|" + hPink + "|" + hRock);
                yield return new WaitForSeconds(1.0f);
                send(new byte[] { F45Done });
                yield return new WaitForSeconds(0.25f);
            }
            else
            {
                guestSession = test;
                GuestVacuumActive = true;
                float dl = Time.realtimeSinceStartup + 25f;
                string p31HostMsg = null;
                while (!doneFlag && Time.realtimeSinceStartup < dl)
                {
                    F45Drain(socket, false, test, phases, ref doneFlag, ref releaseRx, ref saleRx, ref currencyRx, ref hostMarketFactor);
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph == "V05_START")
                        {
                            // Wait briefly for physics overlap so tracker naturally sees ScorePlort
                            for (int w = 0; w < 6; w++) { Physics.SyncTransforms(); yield return new WaitForFixedUpdate(); }
                            var tracker = trackerField != null ? trackerField.GetValue(vac) : null;
                            var currColMethod = tracker != null ? AccessTools.Method(tracker.GetType(), "CurrColliders") : null;
                            var tracked = currColMethod != null ? currColMethod.Invoke(tracker, null) as HashSet<GameObject> : new HashSet<GameObject>();
                            bool inTracker = tracked != null && tracked.Contains(market.gameObject);
                            Debug.Log("[F45] GUEST_V05_TRACKER inTracker=" + inTracker +
                                " trackedCount=" + (tracked != null ? tracked.Count : 0) +
                                " baseCooldown=" + baseCooldown.ToString("F3"));

                            // Fire 6 consecutive PINK_PLORT via real AllowLocalExpel + real GetShootSpeedFactor
                            scene.PlayerState.Ammo.Clear();
                            for (int i = 0; i < 6; i++) scene.PlayerState.Ammo.MaybeAddToSlot(Identifiable.Id.PINK_PLORT, null);
                            scene.PlayerState.Ammo.SetAmmoSlot(0);
                            float maxFactor = 1f;
                            var shotDts = new List<float>();
                            float lastShotT = 0f;
                            for (int s = 0; s < 6; s++)
                            {
                                tracked = currColMethod != null ? currColMethod.Invoke(tracker, null) as HashSet<GameObject> : tracked;
                                float fNow = (tracked != null && shootDelayMethod != null) ? (float)shootDelayMethod.Invoke(vac, new object[] { tracked }) : 1f;
                                if (fNow > maxFactor) maxFactor = fNow;
                                float delay = baseCooldown / Mathf.Max(1f, fNow);
                                AllowLocalExpel(vac);
                                float nowT = Time.realtimeSinceStartup;
                                if (lastShotT > 0f) shotDts.Add(nowT - lastShotT);
                                lastShotT = nowT;
                                Debug.Log("[F45] GUEST_SHOT #" + (s + 1) + " factor=" + fNow.ToString("F2") + " delay=" + delay.ToString("F3"));
                                yield return new WaitForSeconds(delay);
                                F45Drain(socket, false, test, phases, ref doneFlag, ref releaseRx, ref saleRx, ref currencyRx, ref hostMarketFactor);
                            }
                            yield return new WaitForSeconds(1.3f);
                            tracked = currColMethod != null ? currColMethod.Invoke(tracker, null) as HashSet<GameObject> : tracked;
                            float postFactor = (tracked != null && shootDelayMethod != null) ? (float)shootDelayMethod.Invoke(vac, new object[] { tracked }) : 1f;
                            Debug.Log("[F45] GUEST_V05_SUMMARY saleRx=" + saleRx + " inTracker=" + inTracker +
                                " maxFactor=" + maxFactor.ToString("F2") + " postDecayFactor=" + postFactor.ToString("F2"));
                            F45SendPhase(send, "V05_DONE");
                        }
                        else if (ph.StartsWith("P31_CHECK|"))
                        {
                            p31HostMsg = ph;
                            var econUpdG = AccessTools.Method(typeof(MarketUI), "EconUpdate");
                            if (econUpdG != null) econUpdG.Invoke(marketUi, null);
                            string gPink, gRock;
                            string gAll = F45ReadMarketPricePair(marketUi, out gPink, out gRock);
                            int gPinkVal = scene.EconomyDirector.GetCurrValue(Identifiable.Id.PINK_PLORT) ?? -1;
                            int gRockVal = scene.EconomyDirector.GetCurrValue(Identifiable.Id.ROCK_PLORT) ?? -1;
                            var parts = ph.Split('|');
                            Debug.Log("[F45] GUEST_P31 curRx=" + currencyRx + " pink=" + gPinkVal + " (host=" + parts[1] + ")" +
                                " rock=" + gRockVal + " (host=" + parts[2] + ") ui=[" + gAll + "]");
                            VerifyF45(currencyRx >= 1, "guest received Currency sync");
                            int hPinkI = int.Parse(parts[1]), hRockI = int.Parse(parts[2]);
                            VerifyF45(gPinkVal == hPinkI && gRockVal == hRockI,
                                "P31 guest prices match host across midnight");
                            int gPinkTxtI = 0, gRockTxtI = 0;
                            VerifyF45(int.TryParse(gPink, out gPinkTxtI) && int.TryParse(gRock, out gRockTxtI),
                                "P31 MarketUI PriceEntry.amountText parsed real ints (" + gPink + "," + gRock + ")");
                            VerifyF45(gPinkTxtI == hPinkI && gRockTxtI == hRockI && gPink == parts[3] && gRock == parts[4],
                                "P31 MarketUI displayed text matches host (" + gPink + "==" + parts[3] + ", " + gRock + "==" + parts[4] + ")");
                        }
                    }
                    yield return null;
                }
                VerifyF45(p31HostMsg != null, "guest received P31_CHECK");
                VerifyF45(doneFlag, "guest received F45Done");
            }

            GuestVacuumActive = false;
            guestSession = null;
            active = null;
        }
    }
}
