// Offline Ecology tests, compiled only with -PairTest and run using disposable profiles.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeEcology08(SceneContext scene)
        {
            IEnumerator checks = RanchSession.TestEcology08(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[ECOLOGY-08] single");
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifyEcology(bool result, string label)
        {
            if (!result) throw new Exception("[ECOLOGY-08] " + label);
            Debug.Log("[ECOLOGY-08] OK " + label);
        }

        internal static IEnumerator TestEcology08(SceneContext scene)
        {
            VerifyEcology(scene != null && scene.TimeDirector != null, "scene and TimeDirector ready");

            List<byte[]> wire = new List<byte[]>();
            RanchSession host = new RanchSession(new SteamPeerConnections(true, delegate(byte[] pkt) { wire.Add(pkt); }));
            RanchSession guest = new RanchSession(new SteamPeerConnections(false, delegate(byte[] pkt) { }));

            host.session = 88;
            guest.session = 88;
            host.lastRegion = guest.lastRegion = (int)scene.RegionRegistry.GetCurrentRegionSetId();
            host.bags[2] = GuestBag.All[2] = new GuestBag();
            host.avatars[2] = new RemoteAvatar("EcoGuest");
            host.avatars[2].Apply(new WorldFrame
            {
                X = scene.Player.transform.position.x,
                Y = scene.Player.transform.position.y,
                Z = scene.Player.transform.position.z,
                Region = (byte)host.lastRegion
            }, Time.realtimeSinceStartup);
            guest.link.Acknowledge();
            guest.link.SetSnapshot(Time.realtimeSinceStartup);

            GameObject tempGold = null;
            GameObject tempCrop = null;

            try
            {
                active = host;
                GuestVacuumActive = false;
                guestSession = null;

                // 1. Round-trip encoding and bounds check on EcologyEventPayload
                var badPayload = new EcologyEventPayload { Kind = (EcologyEventKind)99, WorldTime = 1.0, DayFraction = 0.5f };
                VerifyEcology(badPayload.Encode() == null, "invalid kind rejected by Encode");

                var daySample = new EcologyEventPayload
                {
                    Kind = EcologyEventKind.DayNightState,
                    WorldTime = 43200.0,
                    DayFraction = 0.5f,
                    SourceSpecies = 1,
                    Flags = 0
                };
                byte[] encoded = daySample.Encode();
                EcologyEventPayload decoded;
                VerifyEcology(encoded != null && EcologyEventPayload.TryDecode(encoded, out decoded) && decoded.Kind == EcologyEventKind.DayNightState, "EcologyEventPayload round-trip");

                // 2. Day/Night state sync + WorldMessage.Clock authority preserved + anti-rollback
                int currencyBefore = scene.PlayerState.GetCurrency();
                double originalWorldTime = scene.TimeDirector.WorldTime();
                double targetWorldTime = originalWorldTime + 120.0;
                FieldInfo wmField = AccessTools.Field(typeof(TimeDirector), "worldModel");
                WorldModel wm = wmField == null ? null : wmField.GetValue(scene.TimeDirector) as WorldModel;
                if (wm != null) wm.worldTime = targetWorldTime;

                wire.Clear();
                host.SendEcology(scene, true, null);
                VerifyEcology(wire.Count == 1, "host SendEcology emitted DayNightState");

                byte[] dayPacket = wire[0];
                CoopFrame dayFrame;
                VerifyEcology(CoopFrame.TryDecode(dayPacket, false, out dayFrame) && dayFrame.Action == CoopAction.EcologyEvent, "decoded DayNightState frame");

                if (wm != null) wm.worldTime = originalWorldTime;
                guest.ReceiveEcologyEvent(scene, dayFrame);
                VerifyEcology(guest.lastGuestEcologyKind == EcologyEventKind.DayNightState && guest.lastEcologySeq == dayFrame.Sequence && guest.lastGuestEcologyApplied, "guest applied DayNightState");
                VerifyEcology(wm == null || Math.Abs(scene.TimeDirector.WorldTime() - originalWorldTime) < 0.01, "DayNightState did not overwrite WorldMessage.Clock worldTime");
                VerifyEcology(Math.Abs(guest.guestEcologyWorldTime - targetWorldTime) < 2.0, "guest recorded host day/night WorldTime");

                uint prevGuestSeq = guest.lastEcologySeq;
                guest.ReceiveEcologyEvent(scene, dayFrame);
                int dayCount;
                guest.guestEcologyCounts.TryGetValue(EcologyEventKind.DayNightState, out dayCount);
                VerifyEcology(guest.lastEcologySeq == prevGuestSeq && dayCount == 1, "replayed DayNightState rejected");

                // 3. Real GoldSlimeProducePlorts.ProducePlort() triggers production hook (no hand-built EmitEcologyEvent)
                LookupDirector lookup = GameContext.Instance.LookupDirector;
                GameObject goldPrefab = lookup.GetPrefab(Identifiable.Id.GOLD_SLIME);
                VerifyEcology(goldPrefab != null, "GOLD_SLIME prefab available");
                Vector3 spawnPos = scene.Player.transform.position + Vector3.up * 2f;
                tempGold = SRBehaviour.InstantiateActor(goldPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), spawnPos, Quaternion.identity);
                yield return null;

                GoldSlimeProducePlorts goldComp = tempGold.GetComponent<GoldSlimeProducePlorts>();
                MethodInfo producePlort = AccessTools.Method(typeof(GoldSlimeProducePlorts), "ProducePlort");
                VerifyEcology(goldComp != null && producePlort != null, "real GoldSlimeProducePlorts.ProducePlort ready");

                wire.Clear();
                producePlort.Invoke(goldComp, null);
                yield return null;

                CoopFrame capturedGoldFrame = FindEcologyFrame(wire, EcologyEventKind.GoldPlort);
                VerifyEcology(capturedGoldFrame != null, "real ProducePlort emitted GoldPlort EcologyEvent");
                guest.ReceiveEcologyEvent(scene, capturedGoldFrame);
                VerifyEcology(guest.lastGuestEcologyKind == EcologyEventKind.GoldPlort && guest.lastGuestEcologyResultSpecies == (int)Identifiable.Id.GOLD_PLORT, "guest received real GoldPlort event");
                VerifyEcology(scene.PlayerState.GetCurrency() == currencyBefore, "GoldPlort did not mutate local currency");

                // 4. Real ResourceCycle.SetRotten(true) triggers production hook (no hand-built EmitEcologyEvent)
                GameObject fruitPrefab = lookup.GetPrefab(Identifiable.Id.POGO_FRUIT);
                VerifyEcology(fruitPrefab != null, "POGO_FRUIT prefab available");
                tempCrop = SRBehaviour.InstantiateActor(fruitPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), spawnPos + Vector3.right, Quaternion.identity);
                yield return null;

                ResourceCycle cycle = tempCrop.GetComponent<ResourceCycle>();
                MethodInfo setRotten = AccessTools.Method(typeof(ResourceCycle), "SetRotten", new Type[] { typeof(bool) });
                VerifyEcology(cycle != null && setRotten != null, "real ResourceCycle.SetRotten ready");

                wire.Clear();
                setRotten.Invoke(cycle, new object[] { true });
                yield return null;

                CoopFrame capturedRotFrame = FindEcologyFrame(wire, EcologyEventKind.CropRotten);
                VerifyEcology(capturedRotFrame != null, "real SetRotten emitted CropRotten EcologyEvent");
                guest.ReceiveEcologyEvent(scene, capturedRotFrame);
                VerifyEcology(guest.lastGuestEcologyKind == EcologyEventKind.CropRotten, "guest received real CropRotten event");

                // 5. Guest simulation guard & single-owner currency check
                MethodInfo simGuard = AccessTools.Method(typeof(RanchSession), "BeforeGuestEcologySim");
                VerifyEcology(simGuard != null, "BeforeGuestEcologySim method present");
                GuestVacuumActive = true;
                VerifyEcology(!(bool)simGuard.Invoke(null, null), "guest ecology simulation blocked");
                GuestVacuumActive = false;
                VerifyEcology((bool)simGuard.Invoke(null, null), "host ecology simulation allowed");
                VerifyEcology(scene.PlayerState.GetCurrency() == currencyBefore, "guest currency unchanged across all ecology events");
            }
            finally
            {
                active = null;
                guestSession = null;
                GuestVacuumActive = false;
                if (tempGold != null) Destroyer.DestroyActor(tempGold, "Ecology08Probe.cleanup");
                if (tempCrop != null) Destroyer.DestroyActor(tempCrop, "Ecology08Probe.cleanup");
            }
        }

        private static CoopFrame FindEcologyFrame(List<byte[]> wire, EcologyEventKind kind)
        {
            for (int i = 0; i < wire.Count; i++)
            {
                CoopFrame frame;
                if (!CoopFrame.TryDecode(wire[i], false, out frame) || frame.Action != CoopAction.EcologyEvent)
                    continue;
                EcologyEventPayload payload;
                if (EcologyEventPayload.TryDecode(frame.Data, out payload) && payload.Kind == kind)
                    return frame;
            }
            return null;
        }
    }
}
