// Batch 38 (V40) SiloCatcher continuous suction baseline & dual-process probe.
// Compares vanilla single-player SiloCatcher eject/bag cadence against real dual-process guest
// AllowLocalConsume -> UDP RequestPlotTake -> Host HandleGuestPlotTake -> EntityMirrors Pull -> Bag.
// Also verifies safety invariants: release-stops-immediately, full-bag physical eject (no loss),
// out-of-range (>6.5m) reject, solid-wall occlusion reject, and last-plort dual competition.
// Compiled only with -PairTest. Zero production changes in baseline run.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeSilo38V40Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[V40] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestSilo38V40Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[V40] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte V40HostReady = 151;
        private const byte V40GuestReady = 152;
        private const byte V40World = 153;
        private const byte V40WorldSync = 154;
        private const byte V40Phase = 155;
        private const byte V40Done = 156;
        private const byte V40Ack = 157;
        private const byte V40Entity = 158;
        private const ulong V40HostId = 1UL;
        private const ulong V40GuestId = 2UL;

        private static void VerifyV40(bool ok, string msg)
        {
            if (!ok) throw new Exception("[V40] " + msg);
            Debug.Log("[V40] OK " + msg);
        }

        private static void V40SendPhase(Action<byte[]> send, string name)
        {
            byte[] b = Encoding.UTF8.GetBytes(name);
            byte[] p = new byte[1 + b.Length];
            p[0] = V40Phase;
            Buffer.BlockCopy(b, 0, p, 1, b.Length);
            send(p);
        }

        private static void V40SendTag(Action<byte[]> send, byte tag, byte[] payload)
        {
            if (payload == null || payload.Length == 0) return;
            byte[] p = new byte[1 + payload.Length];
            p[0] = tag;
            Buffer.BlockCopy(payload, 0, p, 1, payload.Length);
            send(p);
        }

        private static void V40SetAvatarPose(RemoteAvatar avatar, Vector3 pos, float yaw, float now, uint seq)
        {
            if (avatar == null) return;
            avatar.Apply(new WorldFrame
            {
                Kind = WorldMessage.Pose,
                Sequence = seq,
                X = pos.x,
                Y = pos.y,
                Z = pos.z,
                Yaw = yaw
            }, now);
        }

        private static SiloCatcher FindOrBuildCollectorCatcher(SceneContext scene, out LandPlotModel plotModel, out string plotKey, out SiloStorage storage)
        {
            plotModel = null;
            plotKey = null;
            storage = null;

            LandPlot targetPlot = null;
            foreach (var lp in UnityEngine.Object.FindObjectsOfType<LandPlot>())
            {
                if (lp == null || lp.typeId != LandPlot.Id.CORRAL) continue;
                if (lp.HasUpgrade(LandPlot.Upgrade.PLORT_COLLECTOR)) { targetPlot = lp; break; }
                if (targetPlot == null) targetPlot = lp;
            }
            if (targetPlot == null) return null;
            if (!targetPlot.HasUpgrade(LandPlot.Upgrade.PLORT_COLLECTOR))
                targetPlot.AddUpgrade(LandPlot.Upgrade.PLORT_COLLECTOR);

            plotKey = RanchWorldSync.FindPlotKey(scene, targetPlot);
            if (string.IsNullOrEmpty(plotKey)) return null;
            plotModel = scene.GameModel.GetLandPlotModel(plotKey);
            if (plotModel == null) return null;

            var scField = AccessTools.Field(typeof(SiloCatcher), "storageSilo");
            var stModelField = AccessTools.Field(typeof(SiloStorage), "model");
            foreach (var c in UnityEngine.Object.FindObjectsOfType<SiloCatcher>())
            {
                if (c == null || scField == null) continue;
                var st = scField.GetValue(c) as SiloStorage;
                if (st == null) continue;
                var m = stModelField != null ? stModelField.GetValue(st) as LandPlotModel : null;
                if (m != plotModel) continue;
                if (st.type == SiloStorage.StorageType.PLORT && c.type == SiloCatcher.Type.SILO_OUTPUT_ONLY && c.slotIdx == 0)
                {
                    storage = st;
                    return c;
                }
            }
            // Fallback: any output-only PLORT catcher on that corral
            foreach (var c in UnityEngine.Object.FindObjectsOfType<SiloCatcher>())
            {
                if (c == null || scField == null) continue;
                var st = scField.GetValue(c) as SiloStorage;
                if (st == null) continue;
                var m = stModelField != null ? stModelField.GetValue(st) as LandPlotModel : null;
                if (m != plotModel) continue;
                if (c.type == SiloCatcher.Type.SILO_OUTPUT_ONLY || c.type == SiloCatcher.Type.SILO_DEFAULT)
                {
                    storage = st;
                    return c;
                }
            }
            return null;
        }

        private static void SetCollectorStock(LandPlotModel plotModel, SiloCatcher catcher, Identifiable.Id id, int count)
        {
            if (plotModel == null || plotModel.siloAmmo == null || catcher == null) return;
            var scField = AccessTools.Field(typeof(SiloCatcher), "storageSilo");
            var st = scField != null ? scField.GetValue(catcher) as SiloStorage : null;
            if (st == null) return;
            AmmoModel ammo;
            if (!plotModel.siloAmmo.TryGetValue(st.type, out ammo) || ammo == null || ammo.slots == null) return;
            if (catcher.slotIdx < 0 || catcher.slotIdx >= ammo.slots.Length) return;
            ammo.slots[catcher.slotIdx] = count > 0 ? new Ammo.Slot(id, count) : null;
        }

        private static int GetCollectorStock(LandPlotModel plotModel, SiloCatcher catcher)
        {
            if (plotModel == null || plotModel.siloAmmo == null || catcher == null) return 0;
            var scField = AccessTools.Field(typeof(SiloCatcher), "storageSilo");
            var st = scField != null ? scField.GetValue(catcher) as SiloStorage : null;
            if (st == null) return 0;
            AmmoModel ammo;
            if (!plotModel.siloAmmo.TryGetValue(st.type, out ammo) || ammo == null || ammo.slots == null) return 0;
            if (catcher.slotIdx < 0 || catcher.slotIdx >= ammo.slots.Length) return 0;
            var s = ammo.slots[catcher.slotIdx];
            return s == null ? 0 : s.count;
        }

        private static int GetGuestBagPinkCount(GuestBag bag)
        {
            return bag == null ? 0 : bag.State(0UL, Identifiable.Id.PINK_PLORT).Count;
        }

        private static void FormatIntervals(string tag, List<float> times, out float avg, out float min, out float max)
        {
            avg = min = max = 0f;
            if (times.Count < 2)
            {
                Debug.Log("[V40] " + tag + " count=" + times.Count + " (need >=2 for intervals)");
                return;
            }
            var sb = new StringBuilder();
            min = float.MaxValue;
            float sum = 0f;
            for (int i = 1; i < times.Count; i++)
            {
                float d = times[i] - times[i - 1];
                sum += d;
                if (d < min) min = d;
                if (d > max) max = d;
                if (i > 1) sb.Append(',');
                sb.Append(d.ToString("F3"));
            }
            avg = sum / (times.Count - 1);
            Debug.Log("[V40] " + tag + " count=" + times.Count + " avg=" + avg.ToString("F3") +
                " min=" + min.ToString("F3") + " max=" + max.ToString("F3") + " dts=[" + sb.ToString() + "]");
        }

        private static void ClearNearbyPinkPlorts(SceneContext scene, Vector3 center, float radius)
        {
            if (scene == null || scene.GameModel == null) return;
            var tfField = AccessTools.Field(typeof(ActorModel), "transform");
            var toDestroy = new List<GameObject>();
            foreach (var kv in scene.GameModel.AllActors())
            {
                if (kv.Value == null || kv.Value.ident != Identifiable.Id.PINK_PLORT) continue;
                var tf = tfField != null ? tfField.GetValue(kv.Value) as Transform : null;
                if (tf == null || tf.gameObject == null) continue;
                if ((tf.position - center).sqrMagnitude <= radius * radius)
                    toDestroy.Add(tf.gameObject);
            }
            foreach (var go in toDestroy)
                Destroyer.DestroyActor(go, "V40 cleanup");
        }

        private static int CountNearbyPinkPlorts(SceneContext scene, Vector3 center, float radius)
        {
            if (scene == null || scene.GameModel == null) return 0;
            var tfField = AccessTools.Field(typeof(ActorModel), "transform");
            int n = 0;
            foreach (var kv in scene.GameModel.AllActors())
            {
                if (kv.Value == null || kv.Value.ident != Identifiable.Id.PINK_PLORT) continue;
                var tf = tfField != null ? tfField.GetValue(kv.Value) as Transform : null;
                if (tf == null || tf.gameObject == null) continue;
                if ((tf.position - center).sqrMagnitude <= radius * radius) n++;
            }
            return n;
        }

        private static void SetPlayerPose(SceneContext scene, Vector3 pos, Vector3 lookAt)
        {
            if (scene == null || scene.Player == null) return;
            scene.Player.transform.position = pos;
            Vector3 flat = lookAt - pos;
            flat.y = 0f;
            if (flat.sqrMagnitude > 0.001f)
                scene.Player.transform.rotation = Quaternion.LookRotation(flat.normalized, Vector3.up);
            if (Camera.main != null)
            {
                Vector3 dir = lookAt - Camera.main.transform.position;
                if (dir.sqrMagnitude > 0.001f)
                    Camera.main.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
            }
        }

        private static void V40Drain(
            UdpClient socket,
            bool isHost,
            RanchSession test,
            SceneContext scene,
            Queue<string> phases,
            ref bool doneFlag,
            ref int hostReqRx,
            ref int hostReqAccept,
            ref int hostReqRateDrop,
            ref int hostReqOtherDrop,
            ref int hostPullRx,
            ref int hostPullOk,
            ref int hostPullBlocked,
            List<float> hostEjectTimes,
            List<float> guestBagTimes,
            ref int guestBagLastCount,
            ref int guestWorldRx,
            ref int guestPlotRx,
            LandPlotModel plotModel,
            SiloCatcher catcher)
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

                if (tag == V40Phase)
                {
                    phases.Enqueue(Encoding.UTF8.GetString(body));
                }
                else if (tag == V40Done)
                {
                    doneFlag = true;
                }
                else if (tag == V40Entity && !isHost)
                {
                    EntityFrame ef;
                    if (EntityFrame.TryDecode(body, out ef))
                    {
                        guestWorldRx++;
                        test.entities.Receive(ef, scene);
                    }
                }
                else if (tag == V40World)
                {
                    WorldFrame wf;
                    if (!WorldFrame.TryDecode(body, out wf)) continue;
                    if (isHost)
                    {
                        if (wf.Kind == WorldMessage.Pull)
                        {
                            hostPullRx++;
                            int bagBefore = GetGuestBagPinkCount(test.bags.ContainsKey(V40GuestId) ? test.bags[V40GuestId] : null);
                            test.Receive(V40GuestId, wf);
                            int bagAfter = GetGuestBagPinkCount(test.bags.ContainsKey(V40GuestId) ? test.bags[V40GuestId] : null);
                            if (bagAfter > bagBefore) hostPullOk++;
                        }
                        else
                        {
                            test.Receive(V40GuestId, wf);
                        }
                    }
                    else
                    {
                        guestWorldRx++;
                        test.Receive(V40HostId, wf);
                        if (wf.Kind == WorldMessage.Inventory && (Identifiable.Id)wf.Species == Identifiable.Id.PINK_PLORT)
                        {
                            int cnt = wf.Count;
                            if (cnt > guestBagLastCount)
                            {
                                float now = Time.realtimeSinceStartup;
                                for (int k = guestBagLastCount; k < cnt; k++)
                                {
                                    guestBagTimes.Add(now);
                                    Debug.Log("[V40] GUEST_BAG #" + guestBagTimes.Count + " t=" + now.ToString("F3") + " cnt=" + (k + 1));
                                }
                            }
                            guestBagLastCount = cnt;
                        }
                    }
                }
                else if (tag == V40WorldSync)
                {
                    WorldSyncFrame sf;
                    if (!WorldSyncFrame.TryDecode(body, isHost, out sf)) continue;
                    if (isHost)
                    {
                        if (sf.Action == WorldSyncAction.RequestPlotTake)
                        {
                            hostReqRx++;
                            float tNow = Time.realtimeSinceStartup;
                            int stockBefore = GetCollectorStock(plotModel, catcher);
                            float allowAt;
                            bool rateBlocked = test.plotTakeAllowedAt.TryGetValue(V40GuestId, out allowAt) && tNow < allowAt;
                            test.ReceiveWorldSync(V40GuestId, sf);
                            int stockAfter = GetCollectorStock(plotModel, catcher);
                            if (stockAfter < stockBefore)
                            {
                                hostReqAccept++;
                                hostEjectTimes.Add(tNow);
                                Debug.Log("[V40] HOST_EJECT #" + hostReqAccept + " t=" + tNow.ToString("F3") +
                                    " stock=" + stockBefore + "->" + stockAfter);
                            }
                            else if (rateBlocked)
                            {
                                hostReqRateDrop++;
                                Debug.Log("[V40] HOST_RATE_DROP t=" + tNow.ToString("F3") +
                                    " allowAt=" + allowAt.ToString("F3") + " rem=" + (allowAt - tNow).ToString("F3"));
                            }
                            else
                            {
                                hostReqOtherDrop++;
                                string hitInfo = "none";
                                if (test.avatars.ContainsKey(V40GuestId) && catcher != null)
                                {
                                    Vector3 from = test.avatars[V40GuestId].Position + Vector3.up * 1.4f;
                                    Vector3 toC = catcher.transform.position - from;
                                    float dC = toC.magnitude;
                                    if (dC > 0.25f)
                                    {
                                        var sbH = new StringBuilder();
                                        foreach (var hh in Physics.RaycastAll(from, toC / dC, dC, -536887557, QueryTriggerInteraction.Ignore))
                                        {
                                            if (hh.collider == null || hh.collider.isTrigger) continue;
                                            if (hh.transform.GetComponentInParent<RemoteBody>() != null) continue;
                                            if (hh.transform.GetComponentInParent<SiloCatcher>() != null) continue;
                                            if (hh.distance < dC - 0.35f)
                                            {
                                                var idComp = hh.transform.GetComponentInParent<Identifiable>();
                                                if (sbH.Length > 0) sbH.Append('|');
                                                sbH.Append(hh.collider.name + "(d=" + hh.distance.ToString("F2") + "/D=" + dC.ToString("F2") + ",id=" + (idComp != null ? idComp.id.ToString() : "none") + ")");
                                            }
                                        }
                                        if (sbH.Length > 0) hitInfo = sbH.ToString();
                                    }
                                }
                                Debug.Log("[V40] HOST_OTHER_DROP t=" + tNow.ToString("F3") + " stock=" + stockBefore + " blocker=" + hitInfo);
                            }
                        }
                        else
                        {
                            test.ReceiveWorldSync(V40GuestId, sf);
                        }
                    }
                    else
                    {
                        guestPlotRx++;
                        test.ReceiveWorldSync(V40HostId, sf);
                    }
                }
            }
        }

        internal static IEnumerator TestSilo38V40Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            VerifyV40(scene != null && scene.GameModel != null && scene.Player != null && scene.PlayerState != null,
                "scene/player ready");
            yield return null;

            LandPlotModel plotModel;
            string plotKey;
            SiloStorage storage;
            SiloCatcher catcher = FindOrBuildCollectorCatcher(scene, out plotModel, out plotKey, out storage);
            VerifyV40(catcher != null && plotModel != null && !string.IsNullOrEmpty(plotKey) && storage != null,
                "found/built real SiloCatcher plot=" + plotKey + " slot=" + (catcher != null ? catcher.slotIdx : -1));

            Vector3 catcherPos = catcher.transform.position;
            Vector3 catcherFwd = catcher.transform.forward;
            Vector3 standPos = catcherPos + catcherFwd * 2.2f + Vector3.down * 1.1f;
            float lookYaw = Quaternion.LookRotation(-catcherFwd, Vector3.up).eulerAngles.y;
            uint poseSeq = 1;
            Debug.Log("[V40] CATCHER pos=" + catcherPos + " fwd=" + catcherFwd + " stand=" + standPos +
                " slotIdx=" + catcher.slotIdx + " type=" + catcher.type + " storage=" + storage.type + " plot=" + plotKey);

            // Wait for peer handshake.
            bool peerReady = false;
            float hsDeadline = Time.realtimeSinceStartup + 45f;
            while (!peerReady && Time.realtimeSinceStartup < hsDeadline)
            {
                send(new byte[] { isHost ? V40HostReady : V40GuestReady });
                while (socket.Available > 0)
                {
                    IPEndPoint r = new IPEndPoint(IPAddress.Any, 0);
                    byte[] p;
                    try { p = socket.Receive(ref r); } catch (SocketException) { break; }
                    if (p != null && p.Length > 0 && p[0] == (isHost ? V40GuestReady : V40HostReady))
                    {
                        peerReady = true;
                        send(new byte[] { V40Ack });
                    }
                    else if (p != null && p.Length > 0 && p[0] == V40Ack)
                    {
                        peerReady = true;
                    }
                }
                yield return new WaitForSeconds(0.15f);
            }
            VerifyV40(peerReady, "peer handshake ok");

            // Create clean RanchSession with real UDP transport.
            Action<byte[]> taggedWorldSend = delegate(byte[] raw)
            {
                if (raw == null || raw.Length == 0) return;
                WorldFrame wf;
                if (WorldFrame.TryDecode(raw, out wf))
                {
                    V40SendTag(send, V40World, raw);
                    return;
                }
                WorldSyncFrame sf;
                if (WorldSyncFrame.TryDecode(raw, !isHost, out sf))
                {
                    V40SendTag(send, V40WorldSync, raw);
                    return;
                }
            };
            var spc = new SteamPeerConnections(isHost, taggedWorldSend);
            var test = new RanchSession(spc);
            active = test;
            test.session = 3840UL;
            test.link.Acknowledge();
            test.link.SetSnapshot(Time.realtimeSinceStartup);
            if (isHost)
            {
                var av = new RemoteAvatar("Guest");
                V40SetAvatarPose(av, standPos, lookYaw, Time.realtimeSinceStartup, poseSeq++);
                test.avatars[V40GuestId] = av;
                test.bags[V40GuestId] = new GuestBag();
                GuestVacuumActive = false;
                guestSession = null;
            }
            else
            {
                guestSession = test;
                GuestVacuumActive = true;
            }

            var phases = new Queue<string>();
            bool doneFlag = false;
            int hostReqRx = 0, hostReqAccept = 0, hostReqRateDrop = 0, hostReqOtherDrop = 0;
            int hostPullRx = 0, hostPullOk = 0, hostPullBlocked = 0;
            var hostEjectTimes = new List<float>();
            var guestBagTimes = new List<float>();
            int guestBagLastCount = 0;
            int guestWorldRx = 0, guestPlotRx = 0;

            var playerVac = scene.Player.GetComponentInChildren<WeaponVacuum>();
            VerifyV40(playerVac != null, "WeaponVacuum found");

            // =========================================================================
            // PHASE A (HOST): Vanilla Single-Player Baseline (>= 12 plorts)
            // =========================================================================
            if (isHost)
            {
                ClearNearbyPinkPlorts(scene, catcherPos, 8f);
                scene.PlayerState.Ammo.Clear();
                SetCollectorStock(plotModel, catcher, Identifiable.Id.PINK_PLORT, 15);
                SetPlayerPose(scene, standPos, catcherPos);
                if (playerVac.siloActivator != null) playerVac.siloActivator.enabled = true;

                var onTriggerStay = AccessTools.Method(typeof(SiloCatcher), "OnTriggerStay", new[] { typeof(Collider) });
                var accelField = AccessTools.Field(typeof(SiloCatcher), "accelerationOutput");
                var nextEjectField = AccessTools.Field(typeof(SiloCatcher), "nextEject");
                if (nextEjectField != null) nextEjectField.SetValue(catcher, 0f);

                var vanillaEjectTimes = new List<float>();
                var vanillaBagTimes = new List<float>();
                int lastStock = GetCollectorStock(plotModel, catcher);
                int lastBag = scene.PlayerState.Ammo.GetCount(Identifiable.Id.PINK_PLORT);
                Collider siloActCol = null;
                if (playerVac.siloActivator != null)
                {
                    siloActCol = playerVac.siloActivator.GetComponentInChildren<Collider>();
                    if (siloActCol == null) siloActCol = playerVac.siloActivator.gameObject.GetComponent<Collider>();
                }
                if (siloActCol == null && playerVac.vacRegion != null)
                    siloActCol = playerVac.vacRegion.GetComponentInChildren<Collider>();
                if (siloActCol == null)
                    siloActCol = playerVac.GetComponentInChildren<Collider>();
                Debug.Log("[V40] siloActCol=" + (siloActCol != null ? siloActCol.name + " parentAct=" + (siloActCol.GetComponentInParent<SiloActivator>() != null) : "null"));
                VerifyV40(siloActCol != null, "siloActivator Collider found");
                float startA = Time.realtimeSinceStartup;
                Debug.Log("[V40] PHASE_A_START time=" + Time.time.ToString("F3") + " scale=" + Time.timeScale.ToString("F2"));
                while (Time.realtimeSinceStartup - startA < 4.5f && vanillaEjectTimes.Count < 14)
                {
                    SetPlayerPose(scene, standPos, catcherPos);
                    if (playerVac.siloActivator != null) playerVac.siloActivator.enabled = true;
                    onTriggerStay.Invoke(catcher, new object[] { siloActCol });
                    int curStock = GetCollectorStock(plotModel, catcher);
                    int curBag = scene.PlayerState.Ammo.GetCount(Identifiable.Id.PINK_PLORT);
                    float now = Time.realtimeSinceStartup;
                    if (curStock < lastStock)
                    {
                        vanillaEjectTimes.Add(now);
                        object accObj = accelField != null ? accelField.GetValue(catcher) : null;
                        float fac = accObj != null ? (float)AccessTools.Property(accObj.GetType(), "Factor").GetValue(accObj, null) : 1f;
                        Debug.Log("[V40] VANILLA_EJECT #" + vanillaEjectTimes.Count + " t=" + (now - startA).ToString("F3") +
                            " stock=" + lastStock + "->" + curStock + " factor=" + fac.ToString("F2"));
                        lastStock = curStock;
                    }
                    if (curBag > lastBag)
                    {
                        for (int k = lastBag; k < curBag; k++)
                            vanillaBagTimes.Add(now);
                        lastBag = curBag;
                    }
                    yield return new WaitForFixedUpdate();
                }
                float vEAvg, vEMin, vEMax, vBAvg, vBMin, vBMax;
                FormatIntervals("VANILLA_EJECT", vanillaEjectTimes, out vEAvg, out vEMin, out vEMax);
                FormatIntervals("VANILLA_BAG", vanillaBagTimes, out vBAvg, out vBMin, out vBMax);
                VerifyV40(vanillaEjectTimes.Count >= 12, "vanilla ejected >=12 plorts (got " + vanillaEjectTimes.Count + ")");
                ClearNearbyPinkPlorts(scene, catcherPos, 10f);
                scene.PlayerState.Ammo.Clear();
                if (playerVac.siloActivator != null) playerVac.siloActivator.enabled = false;

                // Prepare Phase B: Dual-process guest continuous hold (15 plorts).
                SetCollectorStock(plotModel, catcher, Identifiable.Id.PINK_PLORT, 15);
                test.worldSync.SendChanged(scene, spc, test.session, true);
                Action<byte[]> taggedEntitySend = delegate(byte[] raw) { V40SendTag(send, V40Entity, raw); };
                test.entities.BuildSnapshot(scene, test.session, V40GuestId, standPos, taggedEntitySend, true, test.avatars[V40GuestId]);
                V40SetAvatarPose(test.avatars[V40GuestId], standPos, lookYaw, Time.realtimeSinceStartup, poseSeq++);
                V40SendPhase(send, "PHASE_B_READY");
            }
            else
            {
                float waitB = Time.realtimeSinceStartup + 25f;
                while (!phases.Contains("PHASE_B_READY") && Time.realtimeSinceStartup < waitB)
                {
                    V40Drain(socket, false, test, scene, phases, ref doneFlag,
                        ref hostReqRx, ref hostReqAccept, ref hostReqRateDrop, ref hostReqOtherDrop,
                        ref hostPullRx, ref hostPullOk, ref hostPullBlocked, hostEjectTimes, guestBagTimes, ref guestBagLastCount,
                        ref guestWorldRx, ref guestPlotRx, plotModel, catcher);
                    yield return null;
                }
                VerifyV40(phases.Contains("PHASE_B_READY"), "received PHASE_B_READY");
                phases.Dequeue();
            }

            // =========================================================================
            // PHASE B: Real Dual-Process Guest Continuous Hold (AllowLocalConsume + Pull)
            // =========================================================================
            if (isHost)
            {
                hostReqRx = hostReqAccept = hostReqRateDrop = hostReqOtherDrop = 0;
                hostPullRx = hostPullOk = hostPullBlocked = 0;
                hostEjectTimes.Clear();
                float startB = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - startB < 5.5f && !phases.Contains("PHASE_B_DONE"))
                {
                    float now = Time.realtimeSinceStartup;
                    V40SetAvatarPose(test.avatars[V40GuestId], standPos, lookYaw, now, poseSeq++);
                    V40Drain(socket, true, test, scene, phases, ref doneFlag,
                        ref hostReqRx, ref hostReqAccept, ref hostReqRateDrop, ref hostReqOtherDrop,
                        ref hostPullRx, ref hostPullOk, ref hostPullBlocked, hostEjectTimes, guestBagTimes, ref guestBagLastCount,
                        ref guestWorldRx, ref guestPlotRx, plotModel, catcher);
                    if (now >= test.nextEntities)
                    {
                        Action<byte[]> taggedEntitySend2 = delegate(byte[] raw) { V40SendTag(send, V40Entity, raw); };
                        test.entities.BuildSnapshot(scene, test.session, V40GuestId, standPos, taggedEntitySend2, false, test.avatars[V40GuestId]);
                        test.nextEntities = now + 0.05f;
                    }
                    if (now >= test.nextPlots)
                    {
                        test.worldSync.SendChanged(scene, spc, test.session, false);
                        test.nextPlots = now + 0.1f;
                    }
                    yield return new WaitForFixedUpdate();
                }
                if (phases.Count > 0 && phases.Peek() == "PHASE_B_DONE") phases.Dequeue();
                float hEAvg, hEMin, hEMax;
                FormatIntervals("GUEST_HOST_EJECT", hostEjectTimes, out hEAvg, out hEMin, out hEMax);
                int endStock = GetCollectorStock(plotModel, catcher);
                int bagCount = GetGuestBagPinkCount(test.bags[V40GuestId]);
                int worldCount = CountNearbyPinkPlorts(scene, catcherPos, 10f);
                Debug.Log("[V40] HOST_PHASE_B_SUMMARY reqRx=" + hostReqRx + " accept=" + hostReqAccept +
                    " rateDrop=" + hostReqRateDrop + " otherDrop=" + hostReqOtherDrop +
                    " pullRx=" + hostPullRx + " pullOk=" + hostPullOk + " endStock=" + endStock +
                    " guestBag=" + bagCount + " world=" + worldCount +
                    " sum=" + (endStock + bagCount + worldCount));
                VerifyV40(endStock + bagCount + worldCount == 15,
                    "Phase B conservation == 15 (got " + (endStock + bagCount + worldCount) + ")");
                VerifyV40(hostReqAccept >= 10, "Phase B host ejected >=10 plorts (got " + hostReqAccept + ")");

                // =========================================================================
                // PHASE C (HOST): Release-stop, Full-bag, Out-of-range, Wall, Last-plort
                // =========================================================================
                int stockAfterRelease = endStock;
                float relEnd = Time.realtimeSinceStartup + 0.6f;
                int reqDuringRelease = hostReqRx;
                while (Time.realtimeSinceStartup < relEnd)
                {
                    V40SetAvatarPose(test.avatars[V40GuestId], standPos, lookYaw, Time.realtimeSinceStartup, poseSeq++);
                    V40Drain(socket, true, test, scene, phases, ref doneFlag,
                        ref hostReqRx, ref hostReqAccept, ref hostReqRateDrop, ref hostReqOtherDrop,
                        ref hostPullRx, ref hostPullOk, ref hostPullBlocked, hostEjectTimes, guestBagTimes, ref guestBagLastCount,
                        ref guestWorldRx, ref guestPlotRx, plotModel, catcher);
                    yield return null;
                }
                VerifyV40(hostReqRx == reqDuringRelease && GetCollectorStock(plotModel, catcher) == stockAfterRelease,
                    "Phase C1 release stops immediately");

                // C2: Full bag eject (does not eat stock).
                ClearNearbyPinkPlorts(scene, catcherPos, 10f);
                test.bags[V40GuestId] = new GuestBag();
                for (int i = 0; i < 20; i++) test.bags[V40GuestId].Claim(1000 + i, Identifiable.Id.PINK_PLORT);
                SetCollectorStock(plotModel, catcher, Identifiable.Id.PINK_PLORT, 3);
                test.plotTakeAllowedAt.Remove(V40GuestId);
                test.worldSync.SendChanged(scene, spc, test.session, true);
                int c2Before = GetCollectorStock(plotModel, catcher);
                V40SendPhase(send, "PHASE_C2_FULLBAG");
                float c2End = Time.realtimeSinceStartup + 1.5f;
                while (Time.realtimeSinceStartup < c2End && CountNearbyPinkPlorts(scene, catcherPos, 10f) < 2)
                {
                    V40SetAvatarPose(test.avatars[V40GuestId], standPos, lookYaw, Time.realtimeSinceStartup, poseSeq++);
                    V40Drain(socket, true, test, scene, phases, ref doneFlag,
                        ref hostReqRx, ref hostReqAccept, ref hostReqRateDrop, ref hostReqOtherDrop,
                        ref hostPullRx, ref hostPullOk, ref hostPullBlocked, hostEjectTimes, guestBagTimes, ref guestBagLastCount,
                        ref guestWorldRx, ref guestPlotRx, plotModel, catcher);
                    yield return new WaitForFixedUpdate();
                }
                int c2After = GetCollectorStock(plotModel, catcher);
                int c2World = CountNearbyPinkPlorts(scene, catcherPos, 10f);
                Debug.Log("[V40] C2_FULLBAG stock=" + c2Before + "->" + c2After + " world=" + c2World);
                VerifyV40(c2Before - c2After == c2World && c2World >= 1,
                    "C2 full-bag physical eject conserves stock");

                // C3: Out-of-range (>6.5m) reject.
                ClearNearbyPinkPlorts(scene, catcherPos, 10f);
                SetCollectorStock(plotModel, catcher, Identifiable.Id.PINK_PLORT, 2);
                test.plotTakeAllowedAt.Remove(V40GuestId);
                V40SetAvatarPose(test.avatars[V40GuestId], catcherPos + catcherFwd * 9.0f, lookYaw, Time.realtimeSinceStartup, poseSeq++);
                int c3RxBefore = hostReqRx;
                V40SendPhase(send, "PHASE_C3_RANGE");
                float c3End = Time.realtimeSinceStartup + 0.8f;
                while (Time.realtimeSinceStartup < c3End && hostReqRx == c3RxBefore)
                {
                    V40SetAvatarPose(test.avatars[V40GuestId], catcherPos + catcherFwd * 9.0f, lookYaw, Time.realtimeSinceStartup, poseSeq++);
                    V40Drain(socket, true, test, scene, phases, ref doneFlag,
                        ref hostReqRx, ref hostReqAccept, ref hostReqRateDrop, ref hostReqOtherDrop,
                        ref hostPullRx, ref hostPullOk, ref hostPullBlocked, hostEjectTimes, guestBagTimes, ref guestBagLastCount,
                        ref guestWorldRx, ref guestPlotRx, plotModel, catcher);
                    yield return null;
                }
                VerifyV40(hostReqRx > c3RxBefore && GetCollectorStock(plotModel, catcher) == 2,
                    "C3 out-of-range (9m) rejected (stock=2)");

                // C4: Solid-wall occlusion reject.
                GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.layer = 0;
                wall.transform.position = (catcherPos + (standPos + Vector3.up * 1.4f)) * 0.5f;
                wall.transform.localScale = new Vector3(3f, 3f, 0.35f);
                wall.transform.rotation = Quaternion.LookRotation(catcherFwd, Vector3.up);
                Physics.SyncTransforms();
                V40SetAvatarPose(test.avatars[V40GuestId], standPos, lookYaw, Time.realtimeSinceStartup, poseSeq++);
                test.plotTakeAllowedAt.Remove(V40GuestId);
                int c4RxBefore = hostReqRx;
                V40SendPhase(send, "PHASE_C4_WALL");
                float c4End = Time.realtimeSinceStartup + 0.8f;
                while (Time.realtimeSinceStartup < c4End && hostReqRx == c4RxBefore)
                {
                    V40SetAvatarPose(test.avatars[V40GuestId], standPos, lookYaw, Time.realtimeSinceStartup, poseSeq++);
                    V40Drain(socket, true, test, scene, phases, ref doneFlag,
                        ref hostReqRx, ref hostReqAccept, ref hostReqRateDrop, ref hostReqOtherDrop,
                        ref hostPullRx, ref hostPullOk, ref hostPullBlocked, hostEjectTimes, guestBagTimes, ref guestBagLastCount,
                        ref guestWorldRx, ref guestPlotRx, plotModel, catcher);
                    yield return null;
                }
                UnityEngine.Object.Destroy(wall);
                Physics.SyncTransforms();
                VerifyV40(hostReqRx > c4RxBefore && GetCollectorStock(plotModel, catcher) == 2,
                    "C4 solid-wall occlusion rejected (stock=2)");

                // C5: Last-plort dual competition.
                SetCollectorStock(plotModel, catcher, Identifiable.Id.PINK_PLORT, 1);
                test.bags[V40GuestId] = new GuestBag();
                test.plotTakeAllowedAt.Remove(V40GuestId);
                V40SetAvatarPose(test.avatars[V40GuestId], standPos, lookYaw, Time.realtimeSinceStartup, poseSeq++);
                ClearNearbyPinkPlorts(scene, catcherPos, 10f);
                V40SendPhase(send, "PHASE_C5_COMPETE");
                int c5HostWon = 0;
                int c5Before = GetCollectorStock(plotModel, catcher);
                var removeMethod = AccessTools.Method(typeof(SiloCatcher), "Remove");
                object[] remArgs = new object[] { Identifiable.Id.NONE };
                if (removeMethod != null && (bool)removeMethod.Invoke(catcher, remArgs)) c5HostWon = 1;
                float c5End = Time.realtimeSinceStartup + 0.6f;
                int c5RxBefore = hostReqRx;
                while (Time.realtimeSinceStartup < c5End && hostReqRx == c5RxBefore)
                {
                    V40SetAvatarPose(test.avatars[V40GuestId], standPos, lookYaw, Time.realtimeSinceStartup, poseSeq++);
                    V40Drain(socket, true, test, scene, phases, ref doneFlag,
                        ref hostReqRx, ref hostReqAccept, ref hostReqRateDrop, ref hostReqOtherDrop,
                        ref hostPullRx, ref hostPullOk, ref hostPullBlocked, hostEjectTimes, guestBagTimes, ref guestBagLastCount,
                        ref guestWorldRx, ref guestPlotRx, plotModel, catcher);
                    yield return null;
                }
                int c5World = CountNearbyPinkPlorts(scene, catcherPos, 10f);
                int c5After = GetCollectorStock(plotModel, catcher);
                Debug.Log("[V40] C5_COMPETE before=" + c5Before + " after=" + c5After +
                    " hostWon=" + c5HostWon + " guestWorld=" + c5World);
                VerifyV40(c5After == 0 && (c5HostWon + c5World) == 1,
                    "C5 last-plort zero duplicates (total=" + (c5HostWon + c5World) + ")");

                send(new byte[] { V40Done });
                yield return new WaitForSeconds(0.25f);
            }
            else
            {
                // Guest Phase B: real AllowLocalConsume + real FindPullTargets/WorldMessage.Pull loop.
                SetPlayerPose(scene, standPos, catcherPos);
                test.nextSiloTake = 0f;
                test.nextPull = 0f;
                var tracked = new HashSet<GameObject> { catcher.gameObject };
                var pullIds = new long[16];
                int guestSendCount = 0;
                var guestSendTimes = new List<float>();
                float startB = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - startB < 4.2f && guestBagLastCount < 14)
                {
                    float now = Time.realtimeSinceStartup;
                    SetPlayerPose(scene, standPos, catcherPos);
                    V40Drain(socket, false, test, scene, phases, ref doneFlag,
                        ref hostReqRx, ref hostReqAccept, ref hostReqRateDrop, ref hostReqOtherDrop,
                        ref hostPullRx, ref hostPullOk, ref hostPullBlocked, hostEjectTimes, guestBagTimes, ref guestBagLastCount,
                        ref guestWorldRx, ref guestPlotRx, plotModel, catcher);

                    float prevNext = test.nextSiloTake;
                    AllowLocalConsume(playerVac, tracked);
                    if (test.nextSiloTake > prevNext)
                    {
                        guestSendCount++;
                        guestSendTimes.Add(now);
                    }
                    if (now >= test.nextPull && Camera.main != null)
                    {
                        Vector3 nozzle = playerVac.vacOrigin != null ? playerVac.vacOrigin.transform.position : Camera.main.transform.position + Camera.main.transform.forward * 0.6f;
                        int cnt = test.entities.FindPullTargets(scene.PlayerState.Ammo, new Ray(Camera.main.transform.position, Camera.main.transform.forward), pullIds);
                        test.nextPull = now + 0.025f;
                        for (int i = 0; i < cnt; i++)
                        {
                            long tid = pullIds[i];
                            test.entities.MarkPull(tid, now, nozzle);
                            byte[] raw = WorldFrame.Encode(new WorldFrame { Kind = WorldMessage.Pull, Session = test.session, Actor = tid });
                            V40SendTag(send, V40World, raw);
                        }
                    }
                    yield return new WaitForFixedUpdate();
                }
                float gSAvg, gSMin, gSMax, gBAvg, gBMin, gBMax;
                FormatIntervals("GUEST_SEND", guestSendTimes, out gSAvg, out gSMin, out gSMax);
                FormatIntervals("GUEST_BAG", guestBagTimes, out gBAvg, out gBMin, out gBMax);
                Debug.Log("[V40] GUEST_PHASE_B_SUMMARY sends=" + guestSendCount +
                    " bagCount=" + guestBagLastCount + " worldRx=" + guestWorldRx + " plotRx=" + guestPlotRx);
                V40SendPhase(send, "PHASE_B_DONE");

                // Guest Phase C triggers.
                float cDeadline = Time.realtimeSinceStartup + 20f;
                while (!doneFlag && Time.realtimeSinceStartup < cDeadline)
                {
                    V40Drain(socket, false, test, scene, phases, ref doneFlag,
                        ref hostReqRx, ref hostReqAccept, ref hostReqRateDrop, ref hostReqOtherDrop,
                        ref hostPullRx, ref hostPullOk, ref hostPullBlocked, hostEjectTimes, guestBagTimes, ref guestBagLastCount,
                        ref guestWorldRx, ref guestPlotRx, plotModel, catcher);
                    while (phases.Count > 0)
                    {
                        string ph = phases.Dequeue();
                        if (ph == "PHASE_C2_FULLBAG")
                        {
                            for (int k = 0; k < 3; k++)
                            {
                                byte[] raw = new WorldSyncFrame { Session = test.session, Action = WorldSyncAction.RequestPlotTake, Location = plotKey, State = (byte)(((int)storage.type << 4) | (catcher.slotIdx & 15)) }.Encode();
                                V40SendTag(send, V40WorldSync, raw);
                                yield return new WaitForSeconds(0.28f);
                            }
                        }
                        else if (ph == "PHASE_C3_RANGE" || ph == "PHASE_C4_WALL" || ph == "PHASE_C5_COMPETE")
                        {
                            byte[] raw = new WorldSyncFrame { Session = test.session, Action = WorldSyncAction.RequestPlotTake, Location = plotKey, State = (byte)(((int)storage.type << 4) | (catcher.slotIdx & 15)) }.Encode();
                            V40SendTag(send, V40WorldSync, raw);
                        }
                    }
                    yield return null;
                }
                VerifyV40(doneFlag, "guest received V40Done");
            }

            GuestVacuumActive = false;
            guestSession = null;
            active = null;
        }
    }
}
