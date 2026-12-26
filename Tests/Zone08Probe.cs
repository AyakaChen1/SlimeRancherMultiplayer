// Offline 08 cross-region & HOME separate exploration probe, compiled only with -PairTest.
using System;
using System.Collections;
using System.Collections.Generic;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeZone08(SceneContext scene)
        {
            Debug.Log("[ZONE08] mode=single (C3 offline -> cross-set -> return + entity retention)");
            IEnumerator checks = RanchSession.TestZone08Single(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[ZONE08] single");
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifyZone08(bool result, string label)
        {
            if (!result) throw new Exception("[ZONE08] " + label);
            Debug.Log("[ZONE08] OK " + label);
        }

        internal static IEnumerator TestZone08Single(SceneContext scene)
        {
            VerifyZone08(scene != null && scene.RegionRegistry != null && scene.Player != null &&
                GameContext.Instance != null && GameContext.Instance.LookupDirector != null,
                "scene, RegionRegistry, Player, and LookupDirector ready");

            // 1. Frame round-trip & direction validation.
            ZoneStatePayload sample = new ZoneStatePayload
            {
                HostRegionSetId = (int)RegionRegistry.RegionSetId.HOME,
                AllowedRegionMask = SharedRegionWhitelistMask,
                IsolatedBagRegionMask = DedicatedBagIsolationMask,
                ActivePeerCount = 1,
                Flags = ZoneStatePayload.FlagAllowSeparateInHome |
                        ZoneStatePayload.FlagAllowWilds |
                        ZoneStatePayload.FlagDedicatedBagIsolation
            };
            byte[] encoded = sample.Encode();
            ZoneStatePayload decoded;
            VerifyZone08(encoded != null && ZoneStatePayload.TryDecode(encoded, out decoded) &&
                decoded.HostRegionSetId == sample.HostRegionSetId &&
                decoded.AllowedRegionMask == sample.AllowedRegionMask &&
                decoded.IsolatedBagRegionMask == sample.IsolatedBagRegionMask &&
                decoded.ActivePeerCount == 1 &&
                decoded.Flags == sample.Flags,
                "ZoneStatePayload round-trip");

            ZoneStatePayload invalid = sample;
            invalid.HostRegionSetId = (int)RegionRegistry.RegionSetId.UNSET;
            VerifyZone08(invalid.Encode() == null, "invalid region rejected on encode");

            byte[] coopPkt = new CoopFrame
            {
                Action = CoopAction.ZoneState,
                Session = 808,
                Region = (int)RegionRegistry.RegionSetId.HOME,
                Sequence = 1,
                Data = encoded
            }.Encode();
            CoopFrame parsed;
            VerifyZone08(CoopFrame.TryDecode(coopPkt, false, out parsed) && !CoopFrame.TryDecode(coopPkt, true, out parsed),
                "CoopFrame ZoneState direction enforced");

            // 2. Locate distant HOME region (>180m from host) and verify C3 single-pass loading.
            VerifyZone08(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.HOME, "running in HOME RegionSet");
            Vector3 hostPos = scene.Player.transform.position;
            List<Region> allHome = scene.RegionRegistry.GetRegions(RegionRegistry.RegionSetId.HOME);
            VerifyZone08(allHome != null && allHome.Count > 1, "HOME has multiple regions (" + (allHome == null ? 0 : allHome.Count) + ")");

            Region hostRegion = null;
            Region farRegion = null;
            float bestDistSq = 180f * 180f;
            for (int i = 0; i < allHome.Count; i++)
            {
                Region r = allHome[i];
                if (r == null || r.root == null) continue;
                float dSq = (r.bounds.center - hostPos).sqrMagnitude;
                if (hostRegion == null && r.bounds.Contains(hostPos)) hostRegion = r;
                if (dSq > bestDistSq)
                {
                    bestDistSq = dSq;
                    farRegion = r;
                }
            }
            VerifyZone08(farRegion != null, "found distant HOME region for separate exploration");
            bool hostWasProxied = hostRegion != null && hostRegion.Proxied;
            bool farWasProxied = farRegion.Proxied;
            Vector3 farPos = farRegion.bounds.center;

            byte[] captured = null;
            RanchSession host = EcoSession(scene, true, delegate(byte[] b) { captured = b; });
            host.session = 808;
            host.ResetZoneControl();
            GuestRegions guestRegions = new GuestRegions();
            GameObject probeActor = null;
            try
            {
                // Step A: guest enters far HOME region; UpdatePeerInterestRegions drives GuestRegions directly.
                host.MoveBuyer(farPos);
                host.RecordPeerPoseRegion(2, (byte)RegionRegistry.RegionSetId.HOME);
                guestRegions.Begin(scene);
                bool loaded = host.UpdatePeerInterestRegions(scene, 2, host.avatars[2], guestRegions);
                guestRegions.Commit();
                yield return null;

                VerifyZone08(loaded && host.peerInterestRegions.ContainsKey(2) && host.peerInterestRegions[2].Count > 0,
                    "guest interest set populated and drove GuestRegions");
                VerifyZone08(!farRegion.Proxied, "distant guest HOME region loaded via production path");
                if (hostRegion != null)
                    VerifyZone08(hostRegion.Proxied == hostWasProxied, "host HOME region untouched while guest explores far away");

                // Spawn a real actor near the distant guest and verify it stays in EntityMirrors snapshots across 3 rounds.
                GameObject pinkPrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_SLIME);
                VerifyZone08(pinkPrefab != null, "PINK_SLIME prefab available");
                probeActor = SRBehaviour.InstantiateActor(pinkPrefab, RegionRegistry.RegionSetId.HOME, farPos + Vector3.up * 2f, Quaternion.identity);
                VerifyZone08(probeActor != null, "spawned real actor near distant guest");
                Identifiable probeIdent = probeActor.GetComponent<Identifiable>();
                VerifyZone08(probeIdent != null, "probe actor has Identifiable");
                long probeActorId = probeIdent.GetActorId();
                VerifyZone08(probeActorId > 0, "probe actor registered id=" + probeActorId);
                yield return null;

                for (int round = 0; round < 3; round++)
                {
                    host.MoveBuyer(farPos);
                    guestRegions.Begin(scene);
                    host.UpdatePeerInterestRegions(scene, 2, host.avatars[2], guestRegions);
                    guestRegions.Commit();

                    bool sawActor = false;
                    host.entities.BuildSnapshot(scene, host.session, 2, farPos, delegate(byte[] pkt)
                    {
                        EntityFrame ef;
                        if (!EntityFrame.TryDecode(pkt, out ef) || ef.Records == null) return;
                        for (int k = 0; k < ef.Records.Length; k++)
                        {
                            if (ef.Records[k].Id == probeActorId) sawActor = true;
                        }
                    }, round == 0, host.avatars[2]);

                    VerifyZone08(!farRegion.Proxied, "round " + round + " kept distant guest region loaded");
                    VerifyZone08(sawActor, "round " + round + " snapshot retained distant guest entity " + probeActorId);
                    yield return null;
                }

                // Step B: Cross-set transition (guest moves to DESERT) -> clears interest & marks pendingBaselines.
                host.pendingBaselines.Clear();
                host.avatars[2].Apply(new WorldFrame
                {
                    Kind = WorldMessage.Pose,
                    Session = host.session,
                    Player = 2,
                    Sequence = host.avatars[2].Sequence + 1,
                    Region = (byte)RegionRegistry.RegionSetId.DESERT,
                    X = farPos.x,
                    Y = farPos.y,
                    Z = farPos.z
                }, Time.realtimeSinceStartup);
                host.RecordPeerPoseRegion(2, (byte)RegionRegistry.RegionSetId.DESERT);
                guestRegions.Begin(scene);
                bool stillInHome = host.UpdatePeerInterestRegions(scene, 2, host.avatars[2], guestRegions);
                guestRegions.Commit();
                VerifyZone08(!stillInHome && !host.peerInterestRegions.ContainsKey(2),
                    "cross-set DESERT cleared guest HOME interest");
                VerifyZone08(host.pendingBaselines.Contains(2),
                    "cross-set DESERT marked pendingBaselines for return resync");
                int desertStored;
                VerifyZone08(host.peerActiveRegion.TryGetValue(2, out desertStored) && desertStored == (int)RegionRegistry.RegionSetId.DESERT,
                    "RecordPeerPoseRegion preserved real guest DESERT region");

                // Step C: Guest returns to HOME -> interest restored and baseline pending ready.
                host.avatars[2].Apply(new WorldFrame
                {
                    Kind = WorldMessage.Pose,
                    Session = host.session,
                    Player = 2,
                    Sequence = host.avatars[2].Sequence + 1,
                    Region = (byte)RegionRegistry.RegionSetId.HOME,
                    X = farPos.x,
                    Y = farPos.y,
                    Z = farPos.z
                }, Time.realtimeSinceStartup);
                host.RecordPeerPoseRegion(2, (byte)RegionRegistry.RegionSetId.HOME);
                guestRegions.Begin(scene);
                bool returnedLoaded = host.UpdatePeerInterestRegions(scene, 2, host.avatars[2], guestRegions);
                guestRegions.Commit();
                VerifyZone08(returnedLoaded && host.peerInterestRegions.ContainsKey(2),
                    "return to HOME restored guest interest regions");
                VerifyZone08(host.pendingBaselines.Contains(2),
                    "pendingBaselines preserved until host emits return baseline");

                // Step D: Disconnect cleanup releases extra region references cleanly.
                guestRegions.Clear();
                host.ResetZonePeer(2);
                VerifyZone08(!host.peerActiveRegion.ContainsKey(2) && !host.peerInterestRegions.ContainsKey(2),
                    "disconnect released peerActiveRegion and peerInterestRegions");
                if (farWasProxied)
                    VerifyZone08(farRegion.Proxied, "distant guest region returned to proxied after clear");

                // Step E: SendZoneControl & guest rollback guard.
                host.SendZoneControl(scene, true, 2);
                VerifyZone08(captured != null && captured[0] == CoopFrame.Kind, "host emitted ZoneState");

                RanchSession guest = EcoSession(scene, false, delegate(byte[] b) { });
                guest.session = 808;
                guest.ResetZoneControl();
                CoopFrame fresh;
                VerifyZone08(CoopFrame.TryDecode(captured, false, out fresh), "decoded host ZoneState");
                guest.ReceiveZoneState(scene, fresh);
                VerifyZone08(guest.hasReceivedZoneState && guest.lastZoneStateSeq == fresh.Sequence, "guest applied ZoneState");

                uint seqBefore = guest.lastZoneStateSeq;
                guest.ReceiveZoneState(scene, new CoopFrame
                {
                    Action = CoopAction.ZoneState,
                    Session = 808,
                    Region = (int)RegionRegistry.RegionSetId.HOME,
                    Sequence = seqBefore,
                    Data = encoded
                });
                VerifyZone08(guest.lastZoneStateSeq == seqBefore, "stale ZoneState rejected");
            }
            finally
            {
                guestRegions.Clear();
                if (probeActor != null) Destroyer.DestroyActor(probeActor, "Zone08Probe.cleanup");
            }
        }
    }
}
