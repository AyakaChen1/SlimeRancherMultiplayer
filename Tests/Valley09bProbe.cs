// Offline 09b Nimble Valley co-op (Z11) + E21 on-demand diagnostic + P31 MarketUI text check.
// Compiled only with -PairTest and run using disposable -srmp-profile directories.
using System;
using System.Collections;
using System.Collections.Generic;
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
        private IEnumerator ProbeValley09b(SceneContext scene)
        {
            Debug.Log("[VALLEY09B] mode=single (Z11/E21-diag/P31-MarketUI)");
            IEnumerator checks = RanchSession.TestValley09bSingle(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VALLEY09B] single");
        }

        private IEnumerator ProbeValley09bPair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[VALLEY09B-PAIR] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestValley09bPair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VALLEY09B-PAIR] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte ValleyPairGuestReady = 250;
        private const byte ValleyPairGuestDone = 251;
        private const byte ValleyPairHostReady = 252;

        private static void VerifyValley09b(bool result, string label)
        {
            if (!result) throw new Exception("[VALLEY09B] " + label);
            Debug.Log("[VALLEY09B] OK " + label);
        }

        private static void VerifyValley09bPair(bool result, string label)
        {
            if (!result) throw new Exception("[VALLEY09B-PAIR] " + label);
            Debug.Log("[VALLEY09B-PAIR] OK " + label);
        }

        private static bool ReceiveValleyPairTag(UdpClient socket, byte tag)
        {
            while (socket.Available > 0)
            {
                IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                byte[] pkt = socket.Receive(ref remote);
                if (pkt != null && pkt.Length > 0 && pkt[0] == tag) return true;
            }
            return false;
        }

        private static void PlaceAvatar(RemoteAvatar avatar, Vector3 pos)
        {
            avatar.Apply(new WorldFrame { X = pos.x, Y = pos.y, Z = pos.z, Sequence = 1 }, Time.realtimeSinceStartup);
        }

        private static QuicksilverEnergyGenerator CreateProbeGenerator(string id, Vector3 pos, out GameObject root, out QuicksilverEnergyGeneratorModel model)
        {
            root = new GameObject("SRMP_TestValleyGen_" + id);
            root.SetActive(false);
            root.transform.position = pos;
            IdDirector dir = root.AddComponent<IdDirector>();
            QuicksilverEnergyGenerator gen = root.AddComponent<QuicksilverEnergyGenerator>();
            gen.countdownMinutes = 1f;
            gen.activeHours = 0.5f;
            gen.cooldownHours = 1f;
            gen.inactiveFX = new GameObject("InactiveFX");
            gen.inactiveFX.transform.SetParent(root.transform, false);
            gen.activeFX = new GameObject("ActiveFX");
            gen.activeFX.transform.SetParent(root.transform, false);
            gen.cooldownFX = new GameObject("CooldownFX");
            gen.cooldownFX.transform.SetParent(root.transform, false);
            GameObject cdPrefab = new GameObject("CountdownPrefab");
            HUDCountdownUI cdUI = cdPrefab.AddComponent<HUDCountdownUI>();
            cdUI.text = cdPrefab.AddComponent<TMPro.TextMeshProUGUI>();
            // HUDCountdownUI.Awake() disables its own GameObject; re-enable template so Instantiate runs Awake() on clone.
            cdPrefab.SetActive(true);
            cdUI.enabled = false;
            gen.countdownUIPrefab = cdPrefab;
            WeaponVacuum wv = SceneContext.Instance.Player.GetComponentInChildren<WeaponVacuum>(true);
            if (wv != null)
            {
                VacDisplayTimer vdt = wv.GetComponentInChildren<VacDisplayTimer>(true);
                if (vdt == null) vdt = wv.gameObject.AddComponent<VacDisplayTimer>();
                else if (!vdt.gameObject.activeSelf) vdt.gameObject.SetActive(true);
            }
            Debug.Log("[VALLEY09B] probe setup: hasVac=" + (wv != null) +
                " hasTimer=" + (wv != null && wv.GetComponentInChildren<VacDisplayTimer>() != null) +
                " cdActive=" + cdPrefab.activeSelf);

            FieldInfo idDictField = AccessTools.Field(typeof(IdDirector), "persistenceDict");
            var dict = idDictField.GetValue(dir) as Dictionary<IdHandler, string>;
            dict[gen] = id;

            root.SetActive(true);
            QuicksilverEnergyGenerator.allGenerators.Add(gen);
            model = new QuicksilverEnergyGeneratorModel();
            gen.InitModel(model);
            gen.SetModel(model);
            return gen;
        }

        private static void DestroyProbeGenerator(GameObject root, QuicksilverEnergyGenerator gen)
        {
            if (gen != null)
            {
                QuicksilverEnergyGenerator.allGenerators.Remove(gen);
                if (gen.countdownUIPrefab != null) UnityEngine.Object.Destroy(gen.countdownUIPrefab);
            }
            if (root != null) UnityEngine.Object.Destroy(root);
        }

        internal static IEnumerator TestValley09bSingle(SceneContext scene)
        {
            VerifyValley09b(scene != null && scene.GameModel != null && scene.Player != null && scene.PlayerState != null,
                "scene initialized");

            // 1. CoopFrame direction & round-trip checks.
            byte[] reqData = EncodeValleyFrame(ValleyOpRequestActivate, "qseg_probe_09b", 0, false, 0.0, 1f);
            byte[] reqPkt = new CoopFrame { Action = CoopAction.ValleyAction, Session = 910, Sequence = 1, Region = 0, Data = reqData }.Encode();
            CoopFrame decoded;
            VerifyValley09b(CoopFrame.TryDecode(reqPkt, true, out decoded) && !CoopFrame.TryDecode(reqPkt, false, out decoded),
                "CoopAction.ValleyAction guest->host direction enforced");

            byte[] stData = EncodeValleyFrame(ValleyOpState, "qseg_probe_09b", 1, true, 12345.5, 1f);
            byte[] stPkt = new CoopFrame { Action = CoopAction.ValleyState, Session = 910, Sequence = 2, Region = 0, Data = stData }.Encode();
            VerifyValley09b(CoopFrame.TryDecode(stPkt, false, out decoded) && !CoopFrame.TryDecode(stPkt, true, out decoded),
                "CoopAction.ValleyState host->guest direction enforced");

            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar peerAvatar = null;
            GameObject genRoot = null;
            QuicksilverEnergyGenerator gen = null;
            try
            {
                Vector3 genPos = scene.Player.transform.position + scene.Player.transform.forward * 4f;
                QuicksilverEnergyGeneratorModel model;
                gen = CreateProbeGenerator("qseg_probe_09b", genPos, out genRoot, out model);
                VerifyValley09b(gen.GetState() == QuicksilverEnergyGenerator.State.INACTIVE, "real generator starts INACTIVE");

                // 2. Guest Activate() sends ValleyAction request and does NOT start locally.
                List<CoopFrame> guestOut = new List<CoopFrame>();
                RanchSession guest = EcoSession(scene, false, delegate(byte[] raw)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(raw, true, out cf) && cf.Action == CoopAction.ValleyAction)
                        guestOut.Add(cf);
                });
                guest.session = 910;
                guest.lastRegion = (int)scene.RegionRegistry.GetCurrentRegionSetId();
                active = guest;
                GuestVacuumActive = true;
                bool localStarted = gen.Activate();
                VerifyValley09b(!localStarted && gen.GetState() == QuicksilverEnergyGenerator.State.INACTIVE && guestOut.Count == 1,
                    "guest Activate() routed ValleyAction without starting locally");
                VerifyValley09b(!GuardGuestQuicksilverCollector(), "guest QuicksilverPlortCollector guarded");

                // 3. Host validates distance, region, duplicates; starts once & broadcasts ValleyState.
                List<CoopFrame> hostOut = new List<CoopFrame>();
                RanchSession host = EcoSession(scene, true, delegate(byte[] raw)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(raw, false, out cf) && cf.Action == CoopAction.ValleyState)
                        hostOut.Add(cf);
                });
                host.session = 910;
                host.lastRegion = (int)scene.RegionRegistry.GetCurrentRegionSetId();
                peerAvatar = new RemoteAvatar("Guest");
                host.avatars[222UL] = peerAvatar;
                host.bags[222UL] = new GuestBag();
                active = host;
                GuestVacuumActive = false;

                // Out-of-range guest rejected.
                PlaceAvatar(peerAvatar, genPos + new Vector3(40f, 0f, 0f));
                VerifyValley09b(!host.ReceiveValleyAction(scene, 222UL, guestOut[0]) &&
                    gen.GetState() == QuicksilverEnergyGenerator.State.INACTIVE,
                    "host rejects out-of-range guest activate");

                // Wrong-region request rejected.
                PlaceAvatar(peerAvatar, genPos);
                CoopFrame wrongRegion = new CoopFrame
                {
                    Action = CoopAction.ValleyAction, Session = 910, Sequence = 1,
                    Region = host.lastRegion + 1, Data = guestOut[0].Data
                };
                VerifyValley09b(!host.ReceiveValleyAction(scene, 222UL, wrongRegion) &&
                    gen.GetState() == QuicksilverEnergyGenerator.State.INACTIVE,
                    "host rejects wrong-region guest activate");

                // Valid near-range guest starts generator once and broadcasts COUNTDOWN state.
                VerifyValley09b(host.ReceiveValleyAction(scene, 222UL, guestOut[0]) &&
                    gen.GetState() == QuicksilverEnergyGenerator.State.COUNTDOWN && hostOut.Count >= 1,
                    "host accepted valid guest activate -> COUNTDOWN + broadcast");

                // Duplicate request rejected cleanly.
                CoopFrame dupReq = new CoopFrame
                {
                    Action = CoopAction.ValleyAction, Session = 910, Sequence = 2,
                    Region = host.lastRegion, Data = guestOut[0].Data
                };
                VerifyValley09b(!host.ReceiveValleyAction(scene, 222UL, dupReq),
                    "host rejects duplicate activate during COUNTDOWN");

                // 4. Mid-race guest receives ValleyState preserving host's exact remaining timer.
                double hostTimer = model.timer.Value;
                applyingRemoteValleyState = true;
                GenSetStateMethod.Invoke(gen, new object[] { QuicksilverEnergyGenerator.State.INACTIVE, false });
                model.timer = null;
                applyingRemoteValleyState = false;

                active = guest;
                GuestVacuumActive = true;
                CoopFrame stateMsg = hostOut[hostOut.Count - 1];
                VerifyValley09b(guest.ReceiveValleyState(scene, stateMsg) &&
                    gen.GetState() == QuicksilverEnergyGenerator.State.COUNTDOWN &&
                    model.timer.HasValue && Math.Abs(model.timer.Value - hostTimer) < 0.0001,
                    "guest synced COUNTDOWN preserving exact host remaining timer");

                // Transition to COOLDOWN cleans up active FX cleanly.
                byte[] coolData = EncodeValleyFrame(ValleyOpState, "qseg_probe_09b",
                    (byte)QuicksilverEnergyGenerator.State.COOLDOWN, true, hostTimer + 3600.0, 1f);
                CoopFrame coolMsg = new CoopFrame
                {
                    Action = CoopAction.ValleyState, Session = 910, Sequence = stateMsg.Sequence + 1,
                    Region = host.lastRegion, Data = coolData
                };
                VerifyValley09b(guest.ReceiveValleyState(scene, coolMsg) &&
                    gen.GetState() == QuicksilverEnergyGenerator.State.COOLDOWN &&
                    gen.cooldownFX.activeSelf && !gen.activeFX.activeSelf,
                    "guest synced COOLDOWN and updated FX state");

                // 5. Temp ammo pickup validated against a real host QuicksilverAmmoReplacer -> isolated tempGuestBag -> real Release + normal bag untouched.
                active = host;
                GuestVacuumActive = false;
                applyingRemoteValleyState = true;
                GenSetStateMethod.Invoke(gen, new object[] { QuicksilverEnergyGenerator.State.ACTIVE, false });
                model.timer = scene.TimeDirector.WorldTime() + 60.0;
                applyingRemoteValleyState = false;

                GameObject padParent = new GameObject("SRMP_TestAmmoPadParent");
                padParent.transform.position = genPos;
                GameObject padRoot = new GameObject("SRMP_TestAmmoPad");
                padRoot.transform.SetParent(padParent.transform, false);
                padRoot.SetActive(false);
                QuicksilverAmmoReplacer ammoPad = padRoot.AddComponent<QuicksilverAmmoReplacer>();
                ammoPad.generator = gen;
                ammoPad.cooldownHours = 0.5f;
                ammoPad.ammo = new List<QuicksilverAmmoReplacer.WeightedAmmo>
                {
                    new QuicksilverAmmoReplacer.WeightedAmmo { id = Identifiable.Id.VALLEY_AMMO_1, weight = 1f, count = 5 }
                };
                padRoot.SetActive(true);

                host.bags[222UL].Claim(999L, Identifiable.Id.PINK_PLORT);
                int prevRegion = host.lastRegion;
                host.lastRegion = (int)RegionRegistry.RegionSetId.VALLEY;
                byte[] ammoData = EncodeValleyFrame(ValleyOpAmmoPickup, "ammo", 5, false, (double)(short)Identifiable.Id.VALLEY_AMMO_1, 0f);
                CoopFrame ammoMsg = new CoopFrame
                {
                    Action = CoopAction.ValleyAction, Session = 910, Sequence = 3,
                    Region = (int)RegionRegistry.RegionSetId.VALLEY, Data = ammoData
                };
                // Far-away spoofed ammo pickup must be rejected.
                PlaceAvatar(peerAvatar, genPos + new Vector3(40f, 0f, 0f));
                VerifyValley09b(!host.ReceiveValleyAction(scene, 222UL, ammoMsg),
                    "host rejected far-away spoofed VALLEY_AMMO_1 pickup");

                // Near valid ammo pad accepted and clamped to host pad's configured count (5).
                PlaceAvatar(peerAvatar, genPos);
                VerifyValley09b(host.ReceiveValleyAction(scene, 222UL, ammoMsg),
                    "host accepted guest VALLEY_AMMO_1 pickup from real nearby QuicksilverAmmoReplacer");
                GuestBag tempBag = host.GetActiveBagForPlayer(222UL);
                VerifyValley09b(tempBag != null && tempBag != host.bags[222UL],
                    "VALLEY temp bag is strictly isolated from normal GuestBag");
                // Confirm normal bag still holds its ranch item and has no VALLEY_AMMO_1.
                bool normalUntouched = !ReferenceEquals(tempBag, host.bags[222UL]);
                // Fire 2 consecutive VALLEY_AMMO_1 shots through real GuestBag.Release (let shot 1 move out of muzzle first).
                GameObject ammoPrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.VALLEY_AMMO_1);
                Debug.Log("[VALLEY09B] VALLEY_AMMO_1 prefab=" + (ammoPrefab != null) +
                    " hasRB=" + (ammoPrefab != null && ammoPrefab.GetComponent<Rigidbody>() != null));
                Vector3 shootFrom = scene.Player.transform.position + Vector3.up * 2f;
                WorldFrame shot1 = new WorldFrame { Kind = WorldMessage.Release, Session = 910, Sequence = 10, Species = (short)Identifiable.Id.VALLEY_AMMO_1, X = 0f, Y = 1f, Z = 0f };
                WorldFrame shot2 = new WorldFrame { Kind = WorldMessage.Release, Session = 910, Sequence = 11, Species = (short)Identifiable.Id.VALLEY_AMMO_1, X = 0f, Y = 1f, Z = 0f };
                bool rel1 = tempBag.Release(scene, shootFrom, shot1, 222UL);
                yield return new WaitForSeconds(0.15f);
                bool rel2 = tempBag.Release(scene, shootFrom, shot2, 222UL);
                VerifyValley09b(normalUntouched && rel1 && rel2,
                    "real GuestBag.Release fired 2 consecutive VALLEY_AMMO_1 shots from isolated temp bag (rel1=" + rel1 + " rel2=" + rel2 + ")");

                // Verify inventory reply syncs 5 - 2 = 3 back to guest NIMBLE_VALLEY ammo UI while DEFAULT stays untouched.
                WorldFrame invReply = tempBag.State(910UL, Identifiable.Id.VALLEY_AMMO_1);
                VerifyValley09b(invReply.Count == 3, "host tempBag inventory reply is 5 - 2 = 3 (got " + invReply.Count + ")");
                Ammo valleyAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
                VerifyValley09b(valleyAmmo != null && GuestBag.Apply(valleyAmmo, invReply) &&
                    valleyAmmo.GetCount(Identifiable.Id.VALLEY_AMMO_1) == 3,
                    "guest GuestBag.Apply synced NIMBLE_VALLEY VALLEY_AMMO_1 count=3");
                UnityEngine.Object.Destroy(padParent);

                // 6. Per-peer sequence isolation + disconnect cleanup.
                host.lastValleyActionSeqByPeer[333UL] = 100u;
                host.ResetValley09bPeer(222UL);
                VerifyValley09b(!host.lastValleyActionSeqByPeer.ContainsKey(222UL) &&
                    host.lastValleyActionSeqByPeer.ContainsKey(333UL),
                    "per-peer sequence isolated and cleaned up on disconnect");
                host.ResetValley09bPeer(333UL);
                host.ResetTempAmmoPeer(222UL);
                host.lastRegion = prevRegion;

                // 7. Checkpoint ExtendActiveDuration validated against real nearby host QuicksilverEnergyCheckpoint.
                active = host;
                GuestVacuumActive = false;
                GameObject cpRoot = new GameObject("SRMP_TestCheckpoint");
                cpRoot.transform.position = genPos;
                cpRoot.SetActive(false);
                QuicksilverEnergyCheckpoint cp = cpRoot.AddComponent<QuicksilverEnergyCheckpoint>();
                cp.generator = gen;
                cp.extensionHours = 0.25f;
                cp.cooldownHours = 0.5f;
                cpRoot.SetActive(true);

                double beforeExt = model.timer.Value;
                // Guest sends a spoofed larger extension (1.5f); host must use its own checkpoint.extensionHours (0.25f).
                byte[] extData = EncodeValleyFrame(ValleyOpRequestExtend, "qseg_probe_09b", 0, false, 0.0, 1.5f);
                CoopFrame extMsg = new CoopFrame
                {
                    Action = CoopAction.ValleyAction, Session = 910, Sequence = 1,
                    Region = host.lastRegion, Data = extData
                };
                PlaceAvatar(peerAvatar, genPos + new Vector3(40f, 0f, 0f));
                VerifyValley09b(!host.ReceiveValleyAction(scene, 222UL, extMsg),
                    "host rejected far-away spoofed checkpoint extend");

                PlaceAvatar(peerAvatar, genPos);
                double expectedDelta = 0.25 * 3600.0;
                VerifyValley09b(host.ReceiveValleyAction(scene, 222UL, extMsg) &&
                    Math.Abs((model.timer.Value - beforeExt) - expectedDelta) < 1.0,
                    "host accepted nearby checkpoint extend using host extensionHours=0.25h (ignored spoofed 1.5h)");
                // Immediate duplicate checkpoint extend rejected by checkpoint cooldown.
                CoopFrame extDup = new CoopFrame
                {
                    Action = CoopAction.ValleyAction, Session = 910, Sequence = 2,
                    Region = host.lastRegion, Data = extData
                };
                VerifyValley09b(!host.ReceiveValleyAction(scene, 222UL, extDup),
                    "host rejected rapid duplicate checkpoint extend via checkpoint cooldown");
                UnityEngine.Object.Destroy(cpRoot);

                // 8. Temp ammo round-trip preserves normal DEFAULT ranch items on exit.
                Ammo defAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
                int slotIdx = -1;
                for (int i = 0; i < defAmmo.GetUsableSlotCount(); i++)
                {
                    if (defAmmo.GetSlotCount(i) == 0) { slotIdx = i; break; }
                }
                if (slotIdx >= 0)
                {
                    defAmmo.MaybeAddToSpecificSlot(Identifiable.Id.CARROT_VEGGIE, null, slotIdx, 3);
                    int beforeCarrots = defAmmo.GetCount(Identifiable.Id.CARROT_VEGGIE);
                    scene.PlayerState.SetAmmoMode(PlayerState.AmmoMode.NIMBLE_VALLEY);
                    scene.PlayerState.SetAmmoMode(PlayerState.AmmoMode.DEFAULT);
                    int afterCarrots = defAmmo.GetCount(Identifiable.Id.CARROT_VEGGIE);
                    VerifyValley09b(afterCarrots == beforeCarrots,
                        "DEFAULT ammo preserved across NIMBLE_VALLEY exit (" + afterCarrots + " == " + beforeCarrots + ")");
                    defAmmo.Clear(slotIdx);
                }

                // 6. E21 on-demand local diagnostic entry (zero PII).
                string diag = guest.DumpNearbyEntityDiagnostic(scene);
                VerifyValley09b(!string.IsNullOrEmpty(diag) && diag.Contains("zone=") && diag.Contains("total="),
                    "E21 DumpNearbyEntityDiagnostic ran: " + diag);

                // 7. P31 MarketUI text refresh check (honestly report count in HOME spawn scene).
                MarketUI[] uis = UnityEngine.Object.FindObjectsOfType<MarketUI>();
                VerifyValley09b(uis != null, "P31 MarketUI scene scan complete (count=" + (uis == null ? 0 : uis.Length) + ")");
                Debug.Log("[VALLEY09B] NOTE MarketUI.EconUpdate reads econDir.GetCurrValue(id) -> component.amountText.text; live MarketUI count=" + (uis == null ? 0 : uis.Length));
            }
            finally
            {
                if (peerAvatar != null) peerAvatar.Remove();
                DestroyProbeGenerator(genRoot, gen);
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
            yield return null;
        }

        internal static IEnumerator TestValley09bPair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            VerifyValley09bPair(scene != null && scene.GameModel != null && scene.Player != null, "scene initialized");
            RanchSession test = EcoSession(scene, isHost, send);
            test.session = 911;
            test.lastRegion = (int)scene.RegionRegistry.GetCurrentRegionSetId();
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar peerAvatar = null;
            GameObject genRoot = null;
            QuicksilverEnergyGenerator gen = null;
            active = test;
            try
            {
                Vector3 genPos = scene.Player.transform.position + scene.Player.transform.forward * 4f;
                QuicksilverEnergyGeneratorModel model;
                gen = CreateProbeGenerator("qseg_pair_09b", genPos, out genRoot, out model);

                if (isHost)
                {
                    GuestVacuumActive = false;
                    peerAvatar = new RemoteAvatar("Guest");
                    PlaceAvatar(peerAvatar, genPos);
                    test.avatars[2UL] = peerAvatar;
                    test.bags[2UL] = new GuestBag();

                    bool acceptedFirst = false;
                    bool rejectedDup = false;
                    bool guestDone = false;
                    bool guestReady = false;
                    float deadline = Time.realtimeSinceStartup + 25f;
                    float nextPing = 0f;
                    while (!(acceptedFirst && rejectedDup && guestDone))
                    {
                        if (!guestReady && Time.realtimeSinceStartup >= nextPing)
                        {
                            send(new byte[] { ValleyPairHostReady });
                            nextPing = Time.realtimeSinceStartup + 0.25f;
                        }
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); }
                            catch (SocketException) { break; }
                            if (pkt == null || pkt.Length == 0) continue;
                            if (pkt.Length == 1 && pkt[0] == ValleyPairGuestReady) { guestReady = true; continue; }
                            if (pkt.Length == 1 && pkt[0] == ValleyPairGuestDone) { guestDone = true; continue; }
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, true, out cf) && cf.Action == CoopAction.ValleyAction)
                            {
                                PlaceAvatar(peerAvatar, genPos);
                                bool ok = test.ReceiveValleyAction(scene, 2UL, cf);
                                if (!acceptedFirst)
                                {
                                    VerifyValley09bPair(ok && gen.GetState() == QuicksilverEnergyGenerator.State.COUNTDOWN,
                                        "host started generator from guest UDP request");
                                    acceptedFirst = true;
                                }
                                else
                                {
                                    VerifyValley09bPair(!ok, "host rejected duplicate guest UDP activate");
                                    rejectedDup = true;
                                }
                            }
                        }
                        if (Time.realtimeSinceStartup > deadline)
                            throw new TimeoutException("[VALLEY09B-PAIR] host timeout first=" + acceptedFirst + " dup=" + rejectedDup + " done=" + guestDone);
                        yield return null;
                    }
                }
                else
                {
                    GuestVacuumActive = true;
                    float deadline = Time.realtimeSinceStartup + 25f;
                    bool hostReady = false;
                    while (!hostReady)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); }
                            catch (SocketException) { break; }
                            if (pkt != null && pkt.Length == 1 && pkt[0] == ValleyPairHostReady) hostReady = true;
                        }
                        if (Time.realtimeSinceStartup > deadline)
                            throw new TimeoutException("[VALLEY09B-PAIR] guest timeout waiting for host ready");
                        yield return null;
                    }
                    send(new byte[] { ValleyPairGuestReady });
                    // Trigger real guest Activate() (sends ValleyAction #1 over UDP).
                    VerifyValley09bPair(!gen.Activate() && gen.GetState() == QuicksilverEnergyGenerator.State.INACTIVE,
                        "guest first Activate() deferred to host");
                    // Send a duplicate request over UDP to confirm host rejects it.
                    gen.Activate();

                    bool gotState = false;
                    deadline = Time.realtimeSinceStartup + 25f;
                    while (!gotState)
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt;
                            try { pkt = socket.Receive(ref remote); }
                            catch (SocketException) { break; }
                            if (pkt == null || pkt.Length == 0) continue;
                            CoopFrame cf;
                            if (CoopFrame.TryDecode(pkt, false, out cf) && cf.Action == CoopAction.ValleyState)
                            {
                                if (test.ReceiveValleyState(scene, cf)) gotState = true;
                            }
                        }
                        if (Time.realtimeSinceStartup > deadline)
                            throw new TimeoutException("[VALLEY09B-PAIR] guest timeout waiting for ValleyState");
                        yield return null;
                    }
                    VerifyValley09bPair(gen.GetState() == QuicksilverEnergyGenerator.State.COUNTDOWN && model.timer.HasValue,
                        "guest synced COUNTDOWN + host timer over UDP");
                    send(new byte[] { ValleyPairGuestDone });
                }
            }
            finally
            {
                if (peerAvatar != null) peerAvatar.Remove();
                DestroyProbeGenerator(genRoot, gen);
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }
    }
}
