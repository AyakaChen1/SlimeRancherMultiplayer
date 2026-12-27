// Offline 09 Batch 1 (World & Progress) single-process and two-process UDP pair probes.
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
        private IEnumerator ProbeWorld09(SceneContext scene)
        {
            Debug.Log("[WORLD09] mode=single (E21/P13/P10/P31/Z23/Z28/Z11)");
            IEnumerator checks = RanchSession.TestWorld09Single(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[WORLD09] single");
        }

        private IEnumerator ProbeWorld09Pair(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            if (ix < 0 || ix + 2 >= args.Length)
            {
                EndSmoke(false, "[WORLD09-PAIR] missing -srmp-pair host|guest <port>");
                yield break;
            }
            source = args[ix + 1] == "host";
            int port = int.Parse(args[ix + 2]);
            pair = new UdpClient(new IPEndPoint(IPAddress.Loopback, source ? port : port + 1));
            pair.Connect(IPAddress.Loopback, source ? port + 1 : port);

            IEnumerator checks = RanchSession.TestWorld09Pair(scene, source, PairSend, pair);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[WORLD09-PAIR] " + (source ? "host" : "guest"));
        }
    }

    internal sealed partial class RanchSession
    {
        private const byte World09PairGuestReady = 247;
        private const byte World09PairHostSent = 248;
        private const byte World09PairGuestDone = 249;
        private const byte World09PairLargoId = 246;

        private static void VerifyWorld09(bool result, string label)
        {
            if (!result) throw new Exception("[WORLD09] " + label);
            Debug.Log("[WORLD09] OK " + label);
        }

        private static void VerifyWorld09Pair(bool result, string label)
        {
            if (!result) throw new Exception("[WORLD09-PAIR] " + label);
            Debug.Log("[WORLD09-PAIR] OK " + label);
        }

        private static bool ReceiveWorld09Tag(UdpClient socket, byte tag)
        {
            while (socket.Available > 0)
            {
                IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                byte[] pkt = socket.Receive(ref remote);
                if (pkt != null && pkt.Length > 0 && pkt[0] == tag) return true;
            }
            return false;
        }

        private static float ReadPlortPrice(SceneContext scene, Identifiable.Id id)
        {
            if (scene == null || scene.EconomyDirector == null || marketValues == null) return -1f;
            IDictionary map = marketValues.GetValue(scene.EconomyDirector) as IDictionary;
            if (map == null || !map.Contains(id)) return -1f;
            object row = map[id];
            if (row == null) return -1f;
            return (float)AccessTools.Field(row.GetType(), "currValue").GetValue(row);
        }

        private static void SetPlortPrice(SceneContext scene, Identifiable.Id id, float value, float prev)
        {
            IDictionary map = marketValues.GetValue(scene.EconomyDirector) as IDictionary;
            object row = map[id];
            AccessTools.Field(row.GetType(), "currValue").SetValue(row, value);
            AccessTools.Field(row.GetType(), "prevValue").SetValue(row, prev);
        }

        private static int CountActorsByIdent(SceneContext scene, Identifiable.Id id)
        {
            int count = 0;
            foreach (ActorModel m in scene.GameModel.AllActors().Values)
                if (m != null && m.ident == id) count++;
            return count;
        }

        private static void DeliverEntityPackets(EntityMirrors dst, SceneContext scene, List<byte[]> packets)
        {
            for (int i = 0; i < packets.Count; i++)
            {
                EntityFrame ef;
                if (EntityFrame.TryDecode(packets[i], out ef))
                    dst.Receive(ef, scene);
            }
        }

        private sealed class ProbeSwitchable : SwitchHandler.Switchable
        {
            internal SwitchHandler.State LastState = SwitchHandler.State.UP;
            internal int Calls;
            public override void SetState(SwitchHandler.State state, bool immediate)
            {
                LastState = state;
                Calls++;
            }
        }

        internal static IEnumerator TestWorld09Single(SceneContext scene)
        {
            VerifyWorld09(scene != null && scene.GameModel != null && scene.Player != null &&
                scene.EconomyDirector != null && scene.TutorialDirector != null,
                "scene, EconomyDirector, and TutorialDirector ready");

            // --- E21: Real SABER_ROCK_LARGO spawn -> separate -> return -> dropped frame -> destroy ---
            LookupDirector lookup = GameContext.Instance.LookupDirector;
            GameObject largoPrefab = lookup.GetPrefab(Identifiable.Id.SABER_ROCK_LARGO);
            VerifyWorld09(largoPrefab != null, "SABER_ROCK_LARGO prefab exists");
            Vector3 nearPos = scene.Player.transform.position + scene.Player.transform.forward * 6f;
            nearPos.y += 1.5f;
            int beforeLargos = CountActorsByIdent(scene, Identifiable.Id.SABER_ROCK_LARGO);
            GameObject largoGo = SRBehaviour.InstantiateActor(largoPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), nearPos, Quaternion.identity);
            yield return null;
            yield return null;
            VerifyWorld09(largoGo != null && largoGo.activeInHierarchy, "real SABER_ROCK_LARGO spawned and active");
            long largoId = Identifiable.GetActorId(largoGo);
            VerifyWorld09(CountActorsByIdent(scene, Identifiable.Id.SABER_ROCK_LARGO) == beforeLargos + 1, "host actor count incremented");

            EntityMirrors hostMirrors = new EntityMirrors();
            EntityMirrors guestMirrors = new EntityMirrors();
            guestMirrors.TestHostScene = true;
            byte region = (byte)scene.RegionRegistry.GetCurrentRegionSetId();
            ulong probeSession = 901UL;
            ulong guestId = 222UL;
            List<byte[]> wire = new List<byte[]>();
            Action<byte[]> capture = delegate(byte[] b) { if (b != null) wire.Add(b); };

            hostMirrors.BuildSnapshot(scene, probeSession, guestId, nearPos, capture, true);
            VerifyWorld09(wire.Count > 0, "host snapshot built near SABER_ROCK_LARGO (" + wire.Count + " pkts)");
            string diagNear = hostMirrors.DescribeActor(scene, largoId, nearPos, region);
            VerifyWorld09(diagNear.Contains("supported=True") && diagNear.Contains("inWindow=True"),
                "SABER_ROCK_LARGO visible in window: " + diagNear);
            DeliverEntityPackets(guestMirrors, scene, wire);
            VerifyWorld09(guestMirrors.HasActor(largoId), "guest mirror created for SABER_ROCK_LARGO");

            // Separate (>120m away) — host keeps the real largo, guest snapshot excludes it from window.
            wire.Clear();
            Vector3 farPos = nearPos + new Vector3(120f, 0f, 0f);
            hostMirrors.BuildSnapshot(scene, probeSession, guestId, farPos, capture, true);
            VerifyWorld09(CountActorsByIdent(scene, Identifiable.Id.SABER_ROCK_LARGO) == beforeLargos + 1,
                "host preserves SABER_ROCK_LARGO while guest separated");
            DeliverEntityPackets(guestMirrors, scene, wire);

            // Return after a dropped snapshot — next reliable snapshot must recover guest mirror.
            wire.Clear();
            hostMirrors.BuildSnapshot(scene, probeSession, guestId, nearPos, delegate(byte[] dropped) { }, false);
            hostMirrors.BuildSnapshot(scene, probeSession, guestId, nearPos, capture, true);
            VerifyWorld09(wire.Count > 0, "recovery snapshot built after packet drop");
            DeliverEntityPackets(guestMirrors, scene, wire);
            VerifyWorld09(guestMirrors.HasActor(largoId), "guest mirror recovered after separation and packet drop");

            // Destroy on host — guest must remove mirror and never resurrect it.
            Destroyer.DestroyActor(largoGo, "World09Probe");
            yield return null;
            yield return null;
            VerifyWorld09(CountActorsByIdent(scene, Identifiable.Id.SABER_ROCK_LARGO) == beforeLargos, "host SABER_ROCK_LARGO destroyed");
            wire.Clear();
            hostMirrors.BuildSnapshot(scene, probeSession, guestId, nearPos, capture, true);
            DeliverEntityPackets(guestMirrors, scene, wire);
            VerifyWorld09(!guestMirrors.HasActor(largoId), "destroyed SABER_ROCK_LARGO does not resurrect on guest");

            // --- P13: IntroUI skipped from Join() (guestProfile=true BEFORE GuestVacuumActive) ---
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar hostTestAvatar = null;
            try
            {
                active = null;
                GuestVacuumActive = false;
                VerifyWorld09(!IsGuestJoiningOrActive, "single-player has IsGuestJoiningOrActive=false");
                bool spAllowed = GuardGuestIntroOnEnable(null);
                VerifyWorld09(spAllowed && !SkippingGuestIntroForTest, "IntroUI NOT suppressed in single-player");

                // Simulate the exact Join() timing BEFORE RanchSession.Update sets GuestVacuumActive.
                RanchSession guest = EcoSession(scene, false, delegate(byte[] b) { });
                guest.session = 902;
                guest.guestProfile = true;
                active = guest;
                GuestVacuumActive = false;
                VerifyWorld09(IsGuestJoiningOrActive && !GuestVacuumActive,
                    "IsGuestJoiningOrActive=true during early Join/load before GuestVacuumActive");

                GameObject introGo = new GameObject("SRMP_TestIntroUI");
                introGo.SetActive(false);
                introGo.AddComponent<IntroUI>();
                introGo.SetActive(true); // Harmony prefix must immediately deactivate & guard OnDisable
                VerifyWorld09(!introGo.activeSelf && !SkippingGuestIntroForTest,
                    "IntroUI deactivated cleanly during guest load without OnDisable underflow");
                UnityEngine.Object.Destroy(introGo);

                // --- P10: Host MARKET completion synced via ZoneStatePayload (ranch-isolated) ---
                GuestVacuumActive = true;
                FieldInfo tutModelField = AccessTools.Field(typeof(TutorialDirector), "tutModel");
                TutorialsModel tutModel = tutModelField.GetValue(scene.TutorialDirector) as TutorialsModel;
                VerifyWorld09(tutModel != null, "TutorialsModel accessible");

                // Brand-new host save (MARKET NOT completed) must NOT suppress guest tutorial.
                tutModel.completedIds.Remove(TutorialDirector.Id.MARKET);
                guest.ApplyHostMarketTutorialState(scene, false);
                VerifyWorld09(!scene.TutorialDirector.IsCompleted(TutorialDirector.Id.MARKET) &&
                    GuardGuestMarketTutorialPopup(TutorialDirector.Id.MARKET),
                    "new host save keeps MARKET tutorial enabled for guest");

                // Established host save (MARKET completed) suppresses guest tutorial via ZoneStatePayload.
                guest.ApplyHostMarketTutorialState(scene, true);
                VerifyWorld09(scene.TutorialDirector.IsCompleted(TutorialDirector.Id.MARKET) &&
                    !GuardGuestMarketTutorialPopup(TutorialDirector.Id.MARKET),
                    "completed host MARKET state suppresses guest MARKET popup");

                // Switching to a brand-new host ranch resets suppression cleanly (no OwnerId leak).
                guest.ResetWorld09();
                tutModel.completedIds.Remove(TutorialDirector.Id.MARKET);
                guest.ApplyHostMarketTutorialState(scene, false);
                VerifyWorld09(GuardGuestMarketTutorialPopup(TutorialDirector.Id.MARKET),
                    "new ranch session does not leak previous ranch MARKET completion");

                // Verify ZoneStatePayload round-trips FlagMarketTutorialDone.
                ZoneStatePayload zp = new ZoneStatePayload
                {
                    HostRegionSetId = (int)RegionRegistry.RegionSetId.HOME,
                    AllowedRegionMask = SharedRegionWhitelistMask,
                    IsolatedBagRegionMask = DedicatedBagIsolationMask,
                    ActivePeerCount = 1,
                    Flags = ZoneStatePayload.FlagAllowSeparateInHome |
                            ZoneStatePayload.FlagAllowWilds |
                            ZoneStatePayload.FlagDedicatedBagIsolation |
                            ZoneStatePayload.FlagMarketTutorialDone
                };
                byte[] zpBytes = zp.Encode();
                ZoneStatePayload zpOut;
                VerifyWorld09(zpBytes != null && ZoneStatePayload.TryDecode(zpBytes, out zpOut) &&
                    (zpOut.Flags & ZoneStatePayload.FlagMarketTutorialDone) != 0,
                    "ZoneStatePayload FlagMarketTutorialDone round-trip");

                // --- P31: EconomyDirector.ResetPrices pushes full Balance immediately ---
                List<WorldFrame> sentPrices = new List<WorldFrame>();
                RanchSession host = EcoSession(scene, true, delegate(byte[] raw)
                {
                    WorldFrame wf;
                    if (WorldFrame.TryDecode(raw, out wf) && wf.Kind == WorldMessage.Currency && wf.Prices != null)
                        sentPrices.Add(wf);
                });
                host.session = 903;
                hostTestAvatar = new RemoteAvatar("Guest");
                host.avatars[222UL] = hostTestAvatar;
                host.bags[222UL] = new GuestBag();
                host.nextCurrencyRefresh = Time.realtimeSinceStartup + 120f;
                active = host;
                SetPlortPrice(scene, Identifiable.Id.PINK_PLORT, 77f, 12f);
                scene.EconomyDirector.ResetPrices(scene.GameModel.GetWorldModel(), 2);
                VerifyWorld09(sentPrices.Count >= 1 && sentPrices[sentPrices.Count - 1].Plorts != null,
                    "EconomyDirector.ResetPrices immediately broadcast full Balance");
                WorldFrame pushed = sentPrices[sentPrices.Count - 1];
                float hostPink = ReadPlortPrice(scene, Identifiable.Id.PINK_PLORT);

                // Corrupt guest local price and verify ApplyBalance restores exact host quote.
                SetPlortPrice(scene, Identifiable.Id.PINK_PLORT, 5f, 5f);
                active = guest;
                ApplyBalance(scene, pushed);
                float guestPink = ReadPlortPrice(scene, Identifiable.Id.PINK_PLORT);
                VerifyWorld09(Mathf.Abs(guestPink - hostPink) < 0.01f,
                    "ApplyBalance aligned PINK_PLORT price (" + guestPink + " == " + hostPink + ")");

                // --- Z23: WorldStateMasterSwitch real switchable component refresh ---
                FieldInfo idDictField = AccessTools.Field(typeof(IdDirector), "persistenceDict");
                GameObject swGo = new GameObject("SRMP_TestMasterSwitch");
                swGo.SetActive(false);
                IdDirector swDir = swGo.AddComponent<IdDirector>();
                swGo.AddComponent<Animator>();
                WorldStateMasterSwitch sw = swGo.AddComponent<WorldStateMasterSwitch>();
                sw.slaves = new WorldStateSlaveSwitch[0];
                ProbeSwitchable switchable = swGo.AddComponent<ProbeSwitchable>();
                sw.switchables = new SwitchHandler.Switchable[] { switchable };
                var swDict = idDictField.GetValue(swDir) as Dictionary<IdHandler, string>;
                swDict[sw] = "switch_probe_09";
                swGo.SetActive(true);
                MasterSwitchModel swModel = new MasterSwitchModel();
                sw.InitModel(swModel);
                sw.SetModel(swModel);
                scene.GameModel.AllSwitches()[sw.id] = swModel;
                swModel.state = SwitchHandler.State.DOWN;
                bool refreshed = RefreshSwitchComponents(swGo, SwitchHandler.State.DOWN);
                VerifyWorld09(refreshed && switchable.LastState == SwitchHandler.State.DOWN && switchable.Calls > 0,
                    "WorldStateMasterSwitch RefreshSwitchComponents updated real switchable component");
                scene.GameModel.AllSwitches().Remove(sw.id);
                UnityEngine.Object.Destroy(swGo);

                // --- Z28: PuzzleSlot real slot + activateOnFill door refresh ---
                GameObject slotGo = new GameObject("SRMP_TestPuzzleSlot");
                slotGo.SetActive(false);
                IdDirector slotDir = slotGo.AddComponent<IdDirector>();
                GameObject doorGo = new GameObject("SRMP_TestRuinsDoor");
                doorGo.SetActive(false);
                PuzzleSlot slot = slotGo.AddComponent<PuzzleSlot>();
                slot.activateOnFill = new GameObject[] { doorGo };
                var slotDict = idDictField.GetValue(slotDir) as Dictionary<IdHandler, string>;
                slotDict[slot] = "puz_probe_09";
                slotGo.SetActive(true);
                PuzzleSlotModel slotModel = new PuzzleSlotModel();
                slot.SetModel(slotModel);
                slotModel.filled = true;
                bool slotRefreshed = RefreshSlotComponents(slotGo);
                VerifyWorld09(slotRefreshed && slotModel.filled && !slot.IsLocked() && doorGo.activeSelf,
                    "PuzzleSlot RefreshSlotComponents updated slot (unlocked) and activated real door");
                UnityEngine.Object.Destroy(doorGo);
                UnityEngine.Object.Destroy(slotGo);

                // --- Z11: Quicksilver boundary check ---
                VerifyWorld09(IsTemporaryAmmoId(Identifiable.Id.VALLEY_AMMO_1) &&
                    !IsTemporaryAmmoId(Identifiable.Id.QUICKSILVER_PLORT),
                    "Z11 temp ammo protects VALLEY_AMMO while keeping QUICKSILVER_PLORT carryable");
            }
            finally
            {
                if (hostTestAvatar != null) hostTestAvatar.Remove();
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }

        internal static IEnumerator TestWorld09Pair(SceneContext scene, bool isHost, Action<byte[]> send, UdpClient socket)
        {
            VerifyWorld09Pair(scene != null && scene.GameModel != null && scene.Player != null &&
                scene.EconomyDirector != null, "scene initialized");

            RanchSession test = EcoSession(scene, isHost, send);
            test.session = 909;
            if (!isHost) test.guestProfile = true;
            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar hostTestAvatar = null;
            active = test;
            try
            {
                if (isHost)
                {
                    hostTestAvatar = new RemoteAvatar("Guest");
                    test.avatars[222UL] = hostTestAvatar;
                    test.bags[222UL] = new GuestBag();

                    float deadline = Time.realtimeSinceStartup + 25f;
                    while (!ReceiveWorld09Tag(socket, World09PairGuestReady))
                    {
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WORLD09-PAIR] guest ready timeout");
                        yield return null;
                    }

                    // Spawn a real SABER_ROCK_LARGO and trigger EconomyDirector.ResetPrices.
                    GameObject largoPrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.SABER_ROCK_LARGO);
                    Vector3 spawnPos = scene.Player.transform.position + scene.Player.transform.forward * 5f;
                    spawnPos.y += 1.5f;
                    GameObject largoGo = SRBehaviour.InstantiateActor(largoPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), spawnPos, Quaternion.identity);
                    yield return null;
                    yield return null;
                    long largoId = Identifiable.GetActorId(largoGo);
                    VerifyWorld09Pair(largoId > 0, "host spawned SABER_ROCK_LARGO id=" + largoId);

                    SetPlortPrice(scene, Identifiable.Id.PINK_PLORT, 88f, 15f);
                    scene.EconomyDirector.ResetPrices(scene.GameModel.GetWorldModel(), 3);
                    float hostPrice = ReadPlortPrice(scene, Identifiable.Id.PINK_PLORT);
                    WorldFrame bal = Balance(scene, scene.PlayerState.GetCurrency(), test.session);
                    send(WorldFrame.Encode(bal));

                    byte[] idPkt = new byte[9];
                    idPkt[0] = World09PairLargoId;
                    Buffer.BlockCopy(BitConverter.GetBytes(largoId), 0, idPkt, 1, 8);
                    send(idPkt);
                    EntityMirrors hostMirrors = new EntityMirrors();
                    hostMirrors.BuildSnapshot(scene, test.session, 222UL, spawnPos, send, true);
                    send(new byte[] { World09PairHostSent });
                    Debug.Log("[WORLD09-PAIR] host sent PINK_PLORT=" + hostPrice + " largoId=" + largoId);

                    deadline = Time.realtimeSinceStartup + 25f;
                    while (!ReceiveWorld09Tag(socket, World09PairGuestDone))
                    {
                        if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("[WORLD09-PAIR] guest done timeout");
                        yield return null;
                    }
                    Destroyer.DestroyActor(largoGo, "World09PairProbe");
                }
                else
                {
                    // Set a deliberately wrong price on guest first.
                    SetPlortPrice(scene, Identifiable.Id.PINK_PLORT, 9f, 9f);
                    // Verify guest skips IntroUI during early Join/load (guestProfile=true).
                    GameObject introGo = new GameObject("SRMP_PairTestIntroUI");
                    introGo.SetActive(false);
                    introGo.AddComponent<IntroUI>();
                    introGo.SetActive(true);
                    VerifyWorld09Pair(!introGo.activeSelf && !SkippingGuestIntroForTest, "guest skipped IntroUI");
                    UnityEngine.Object.Destroy(introGo);

                    send(new byte[] { World09PairGuestReady });

                    bool gotBalance = false;
                    bool gotSnapshot = false;
                    bool hostDone = false;
                    long expectedLargoId = 0;
                    EntityMirrors guestMirrors = new EntityMirrors();
                    float expectedPrice = -1f;
                    float deadline = Time.realtimeSinceStartup + 25f;
                    while (!(gotBalance && gotSnapshot && expectedLargoId > 0 && hostDone))
                    {
                        while (socket.Available > 0)
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt = socket.Receive(ref remote);
                            if (pkt == null || pkt.Length == 0) continue;
                            if (pkt.Length == 1 && pkt[0] == World09PairHostSent) { hostDone = true; continue; }
                            if (pkt.Length == 9 && pkt[0] == World09PairLargoId)
                            {
                                expectedLargoId = BitConverter.ToInt64(pkt, 1);
                                continue;
                            }
                            WorldFrame wf;
                            if (WorldFrame.TryDecode(pkt, out wf) && wf.Kind == WorldMessage.Currency && wf.Prices != null)
                            {
                                ApplyBalance(scene, wf);
                                for (int i = 0; i < wf.Plorts.Length; i++)
                                    if ((Identifiable.Id)wf.Plorts[i] == Identifiable.Id.PINK_PLORT)
                                        expectedPrice = wf.Prices[i];
                                gotBalance = true;
                                continue;
                            }
                            EntityFrame ef;
                            if (EntityFrame.TryDecode(pkt, out ef))
                            {
                                guestMirrors.Receive(ef, scene);
                                gotSnapshot = true;
                            }
                        }
                        if (Time.realtimeSinceStartup > deadline)
                            throw new TimeoutException("[WORLD09-PAIR] timeout balance=" + gotBalance + " snap=" + gotSnapshot + " largoId=" + expectedLargoId + " hostSent=" + hostDone);
                        yield return null;
                    }

                    float guestPrice = ReadPlortPrice(scene, Identifiable.Id.PINK_PLORT);
                    VerifyWorld09Pair(expectedPrice > 0f && Mathf.Abs(guestPrice - expectedPrice) < 0.01f,
                        "guest MarketUI PINK_PLORT matched host (" + guestPrice + " == " + expectedPrice + ")");
                    VerifyWorld09Pair(guestMirrors.HasActor(expectedLargoId),
                        "guest mirrored exact SABER_ROCK_LARGO id=" + expectedLargoId);

                    send(new byte[] { World09PairGuestDone });
                }
            }
            finally
            {
                if (hostTestAvatar != null) hostTestAvatar.Remove();
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }
    }
}
