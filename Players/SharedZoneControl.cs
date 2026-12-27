using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        // Region sets allowed for shared co-op exploration without separate physics worlds.
        // HOME (0) contains the main ranch/world cells and Wilds (Ogden's Retreat).
        // VALLEY (2), VIKTOR_LAB (3), and SLIMULATIONS (4) remain guarded by InDifferentWorld.
        private const int SharedRegionWhitelistMask =
            (1 << (int)RegionRegistry.RegionSetId.HOME) |
            (1 << (int)RegionRegistry.RegionSetId.DESERT);

        private const int DedicatedBagIsolationMask =
            (1 << (int)RegionRegistry.RegionSetId.VALLEY) |
            (1 << (int)RegionRegistry.RegionSetId.SLIMULATIONS);

        private readonly Dictionary<ulong, int> peerActiveRegion = new Dictionary<ulong, int>();
        private readonly Dictionary<ulong, HashSet<Region>> peerInterestRegions = new Dictionary<ulong, HashSet<Region>>();
        private List<Region> zoneQueryHits = new List<Region>(32);
        private uint zoneStateSequence;
        private uint lastZoneStateSeq;
        private bool hasReceivedZoneState;
        private byte[] lastZoneStateSent;
        private ZoneStatePayload currentZoneState;

        internal static void InstallZoneControl(Harmony h)
        {
            if (h == null) return;
            // Read-only audit: do NOT disable vanilla RegionRegistry checks or touch host Player singleton.
            // Observe region set changes safely to mark zone state dirty on host / track guest transitions.
            var regionChanged = AccessTools.Method(typeof(RegionRegistry), "RegionSetChanged",
                new Type[] { typeof(RegionRegistry.RegionSetId), typeof(RegionRegistry.RegionSetId) });
            if (regionChanged != null)
            {
                h.Patch(regionChanged,
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterRegionSetChanged")));
            }
        }

        private static void AfterRegionSetChanged(RegionRegistry.RegionSetId previous, RegionRegistry.RegionSetId current)
        {
            if (active == null || !active.IsRunning) return;
            if (active.transport != null && active.transport.IsListening)
            {
                active.lastZoneStateSent = null;
                SceneContext scene = SceneContext.Instance;
                if (scene != null) active.SendZoneControl(scene, true, null);
            }
        }

        private void ResetZoneControl()
        {
            peerActiveRegion.Clear();
            peerInterestRegions.Clear();
            zoneQueryHits.Clear();
            zoneStateSequence = 0;
            lastZoneStateSeq = 0;
            hasReceivedZoneState = false;
            lastZoneStateSent = null;
            currentZoneState = new ZoneStatePayload
            {
                HostRegionSetId = (int)RegionRegistry.RegionSetId.HOME,
                AllowedRegionMask = SharedRegionWhitelistMask,
                IsolatedBagRegionMask = DedicatedBagIsolationMask,
                ActivePeerCount = 0,
                Flags = ZoneStatePayload.FlagAllowSeparateInHome |
                        ZoneStatePayload.FlagAllowWilds |
                        ZoneStatePayload.FlagDedicatedBagIsolation
            };
        }

        private void ResetZonePeer(ulong peer)
        {
            peerActiveRegion.Remove(peer);
            peerInterestRegions.Remove(peer);
            lastZoneStateSent = null;
        }

        // Called by host after RemoteAvatar.Apply(frame, now) or during entity tick.
        // Preserves the peer's real pose Region (never inferred from host Here).
        private void RecordPeerPoseRegion(ulong peer, byte poseRegion)
        {
            peerActiveRegion[peer] = (int)poseRegion;
            OnTempAmmoPeerRegionChanged(peer, (int)poseRegion);
        }

        // Called by host between regions.Begin(scene) and regions.Commit().
        // Reuses zoneQueryHits without allocating, drives GuestRegions.Include directly,
        // and clears stale interest + marks pendingBaselines when a peer leaves the host's RegionSetId or times out.
        private bool UpdatePeerInterestRegions(SceneContext scene, ulong peer, RemoteAvatar avatar, GuestRegions targetRegions)
        {
            if (scene == null || scene.RegionRegistry == null || avatar == null)
            {
                MarkPeerInterestLost(peer);
                return false;
            }

            int hostRegion = (int)scene.RegionRegistry.GetCurrentRegionSetId();
            int peerRegion = (int)avatar.Region;
            peerActiveRegion[peer] = peerRegion;

            if (peerRegion != hostRegion || !GuestSpawns.Present(avatar, Time.realtimeSinceStartup))
            {
                MarkPeerInterestLost(peer);
                return false;
            }

            if (targetRegions != null)
                targetRegions.Include(scene, avatar.Position);

            HashSet<Region> set;
            if (!peerInterestRegions.TryGetValue(peer, out set))
            {
                set = new HashSet<Region>();
                peerInterestRegions[peer] = set;
            }
            set.Clear();

            zoneQueryHits.Clear();
            scene.RegionRegistry.GetContaining(ref zoneQueryHits, new Bounds(avatar.Position, new Vector3(112f, 100f, 112f)));
            for (int i = 0; i < zoneQueryHits.Count; i++)
            {
                Region r = zoneQueryHits[i];
                if (r != null && r.root != null) set.Add(r);
            }
            return set.Count > 0;
        }

        private void MarkPeerInterestLost(ulong peer)
        {
            HashSet<Region> existing;
            if (peerInterestRegions.TryGetValue(peer, out existing) && existing.Count > 0)
            {
                existing.Clear();
                pendingBaselines.Add(peer);
            }
            peerInterestRegions.Remove(peer);
        }

        private bool IsActorInPeerInterest(ulong peer, Vector3 pos)
        {
            HashSet<Region> set;
            if (!peerInterestRegions.TryGetValue(peer, out set) || set.Count == 0)
                return false;
            foreach (Region r in set)
            {
                if (r != null && r.bounds.Contains(pos)) return true;
            }
            return false;
        }

        internal static bool IsRegionAllowedForCoop(int regionSetId)
        {
            int bit = ZoneStatePayload.RegionBit(regionSetId);
            return bit != 0 && (SharedRegionWhitelistMask & bit) != 0;
        }

        internal static bool RequiresDedicatedBagIsolation(int regionSetId)
        {
            int bit = ZoneStatePayload.RegionBit(regionSetId);
            return bit != 0 && (DedicatedBagIsolationMask & bit) != 0;
        }

        private bool IsGuestInAllowedZone(ulong peer, int hostRegionSetId)
        {
            if (!IsRegionAllowedForCoop(hostRegionSetId)) return false;
            int guestRegion;
            if (peerActiveRegion.TryGetValue(peer, out guestRegion))
                return guestRegion == hostRegionSetId && IsRegionAllowedForCoop(guestRegion);
            return true;
        }

        private bool ShouldIsolatePeerBag(int peerRegionSetId, int hostRegionSetId)
        {
            return peerRegionSetId != hostRegionSetId || RequiresDedicatedBagIsolation(peerRegionSetId);
        }

        private ZoneStatePayload BuildZoneStatePayload(SceneContext scene)
        {
            int hostRegion = scene != null && scene.RegionRegistry != null
                ? (int)scene.RegionRegistry.GetCurrentRegionSetId()
                : (int)RegionRegistry.RegionSetId.HOME;
            if (!ZoneStatePayload.IsValidRegionSetId(hostRegion))
                hostRegion = (int)RegionRegistry.RegionSetId.HOME;

            int activePeers = 0;
            foreach (KeyValuePair<ulong, RemoteAvatar> entry in avatars)
            {
                if (entry.Value == null) continue;
                int peerRegion = (int)entry.Value.Region;
                peerActiveRegion[entry.Key] = peerRegion;
                if (peerRegion == hostRegion && entry.Value.Here) activePeers++;
            }

            if (activePeers > 64) activePeers = 64;

            byte flags = ZoneStatePayload.FlagDedicatedBagIsolation;
            if (hostRegion == (int)RegionRegistry.RegionSetId.HOME)
            {
                flags |= ZoneStatePayload.FlagAllowSeparateInHome;
                flags |= ZoneStatePayload.FlagAllowWilds;
            }
            if (scene != null && scene.TutorialDirector != null &&
                scene.TutorialDirector.IsCompleted(TutorialDirector.Id.MARKET))
            {
                flags |= ZoneStatePayload.FlagMarketTutorialDone;
            }
            if (scene != null && scene.GameModel != null && scene.GameModel.GetWorldModel() != null)
            {
                int fsMode = (int)scene.GameModel.GetWorldModel().currFirestormMode;
                if (fsMode >= 1 && fsMode <= 2)
                    flags |= (byte)((fsMode << ZoneStatePayload.FirestormModeShift) & ZoneStatePayload.FirestormModeMask);
            }

            return new ZoneStatePayload
            {
                HostRegionSetId = hostRegion,
                AllowedRegionMask = SharedRegionWhitelistMask,
                IsolatedBagRegionMask = DedicatedBagIsolationMask,
                ActivePeerCount = activePeers,
                Flags = flags
            };
        }

        private void SendZoneControl(SceneContext scene, bool refresh, ulong? target)
        {
            if (scene == null || transport == null || !transport.IsListening)
                return;

            ZoneStatePayload payload = BuildZoneStatePayload(scene);
            byte[] encoded = payload.Encode();
            if (encoded == null) return;

            bool unicast = target.HasValue;
            if (!unicast && !refresh && lastZoneStateSent != null && lastZoneStateSent.SequenceEqual(encoded))
                return;

            if (++zoneStateSequence == 0) zoneStateSequence++;
            byte[] packet = new CoopFrame
            {
                Action = CoopAction.ZoneState,
                Session = session,
                Region = payload.HostRegionSetId,
                Sequence = zoneStateSequence,
                Data = encoded
            }.Encode();
            if (packet == null) return;

            currentZoneState = payload;
            if (unicast)
            {
                transport.SendWorldSyncTo(target.Value, packet);
            }
            else
            {
                lastZoneStateSent = encoded;
                transport.SendWorldSync(packet);
            }
        }

        private void ReceiveZoneState(SceneContext scene, CoopFrame frame)
        {
            if (scene == null || frame.Session != session)
                return;

            ZoneStatePayload payload;
            if (!ZoneStatePayload.TryDecode(frame.Data, out payload))
            {
                SyncErrors++;
                return;
            }

            if (hasReceivedZoneState && !WorldFrame.IsNewer(frame.Sequence, lastZoneStateSeq))
                return;

            lastZoneStateSeq = frame.Sequence;
            hasReceivedZoneState = true;
            currentZoneState = payload;
            ApplyHostMarketTutorialState(scene, (payload.Flags & ZoneStatePayload.FlagMarketTutorialDone) != 0);
            ApplyHostFirestormMode(scene, (payload.Flags & ZoneStatePayload.FirestormModeMask) >> ZoneStatePayload.FirestormModeShift);
        }
    }
}
