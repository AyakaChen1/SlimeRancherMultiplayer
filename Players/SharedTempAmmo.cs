using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    // Tracks peers inside dedicated minigame regions (VALLEY / SLIMULATIONS) without ever clearing
    // or mutating the peer's regular GuestBag. Protects local DEFAULT ammo across AmmoMode switches.
    internal sealed partial class RanchSession
    {
        private readonly Dictionary<ulong, int> peerTempRegion = new Dictionary<ulong, int>();
        private readonly Dictionary<ulong, GuestBag> tempGuestBags = new Dictionary<ulong, GuestBag>();

        private static bool tempAmmoSnapshotArmed;
        private static PlayerState.AmmoMode lastObservedAmmoMode = PlayerState.AmmoMode.DEFAULT;
        private static readonly Dictionary<Identifiable.Id, int> localNormalSnapshot =
            new Dictionary<Identifiable.Id, int>();

        internal static void InstallTempAmmo(Harmony h)
        {
            if (h == null) return;

            MethodInfo setAmmoMode = AccessTools.Method(typeof(PlayerState), "SetAmmoMode",
                new Type[] { typeof(PlayerState.AmmoMode) });
            if (setAmmoMode != null)
            {
                h.Patch(setAmmoMode,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "BeforeSetAmmoMode")),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterSetAmmoMode")));
            }
        }

        // Activity-only minigame ammo that cannot be carried in the normal ranch bag.
        // QUICKSILVER_PLORT is intentionally NOT listed here so normal reward plorts stay carryable.
        private static bool IsTemporaryAmmoId(Identifiable.Id id)
        {
            return id == Identifiable.Id.VALLEY_AMMO_1 ||
                   id == Identifiable.Id.VALLEY_AMMO_2 ||
                   id == Identifiable.Id.VALLEY_AMMO_3 ||
                   id == Identifiable.Id.VALLEY_AMMO_4 ||
                   id == Identifiable.Id.GLITCH_SLIME ||
                   id == Identifiable.Id.GLITCH_DEBUG_SPRAY_LIQUID;
        }

        private static bool IsDedicatedTempRegion(int regionSetId)
        {
            return regionSetId == (int)RegionRegistry.RegionSetId.VALLEY ||
                   regionSetId == (int)RegionRegistry.RegionSetId.SLIMULATIONS;
        }

        private static bool IsDedicatedTempMode(PlayerState.AmmoMode mode)
        {
            return mode != PlayerState.AmmoMode.DEFAULT;
        }

        private static void BeforeSetAmmoMode(PlayerState __instance, PlayerState.AmmoMode mode)
        {
            if (__instance == null || !GuestVacuumActive) return;
            PlayerState.AmmoMode prev = __instance.GetAmmoMode();
            if (prev == PlayerState.AmmoMode.DEFAULT && IsDedicatedTempMode(mode))
            {
                CaptureLocalDefaultAmmo(__instance);
            }
            lastObservedAmmoMode = prev;
        }

        private static void AfterSetAmmoMode(PlayerState __instance, PlayerState.AmmoMode mode)
        {
            if (__instance == null || !GuestVacuumActive) return;
            if (IsDedicatedTempMode(lastObservedAmmoMode) && mode == PlayerState.AmmoMode.DEFAULT && tempAmmoSnapshotArmed)
            {
                // One-shot consume: never restore twice from a stale snapshot.
                // Do NOT restore DEFAULT ammo during a real death respawn — vanilla clears
                // all ammo modes (including DEFAULT) on VALLEY fallthrough death.
                tempAmmoSnapshotArmed = false;
                if (!Dying(SceneContext.Instance != null ? SceneContext.Instance.Player : null))
                    RestoreLocalDefaultAmmo(__instance);
                localNormalSnapshot.Clear();
            }
            lastObservedAmmoMode = mode;
        }

        private static void CaptureLocalDefaultAmmo(PlayerState playerState)
        {
            localNormalSnapshot.Clear();
            Ammo defaultAmmo = playerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
            if (defaultAmmo == null)
            {
                tempAmmoSnapshotArmed = false;
                return;
            }
            int usable = defaultAmmo.GetUsableSlotCount();
            for (int i = 0; i < usable; i++)
            {
                Identifiable.Id id = defaultAmmo.GetSlotName(i);
                int count = defaultAmmo.GetSlotCount(i);
                if (count <= 0 || id == Identifiable.Id.NONE) continue;
                if (IsTemporaryAmmoId(id)) continue;
                int existing;
                localNormalSnapshot.TryGetValue(id, out existing);
                localNormalSnapshot[id] = existing + count;
            }
            tempAmmoSnapshotArmed = true;
        }

        private static void RestoreLocalDefaultAmmo(PlayerState playerState)
        {
            Ammo defaultAmmo = playerState.GetAmmo(PlayerState.AmmoMode.DEFAULT);
            if (defaultAmmo == null) return;

            foreach (KeyValuePair<Identifiable.Id, int> entry in localNormalSnapshot)
            {
                int current = defaultAmmo.GetCount(entry.Key);
                int missing = entry.Value - current;
                for (int i = 0; i < missing; i++)
                {
                    if (!defaultAmmo.MaybeAddToSlot(entry.Key, null)) break;
                }
            }
        }

        private void ResetTempAmmo()
        {
            peerTempRegion.Clear();
            tempGuestBags.Clear();
            localNormalSnapshot.Clear();
            tempAmmoSnapshotArmed = false;
            lastObservedAmmoMode = PlayerState.AmmoMode.DEFAULT;
        }

        private void ResetTempAmmoPeer(ulong peer)
        {
            peerTempRegion.Remove(peer);
            tempGuestBags.Remove(peer);
        }

        // Driven directly from RecordPeerPoseRegion / host pose updates.
        // Temp bags are isolated in tempGuestBags and NEVER registered in GuestBag.All.
        private void OnTempAmmoPeerRegionChanged(ulong peer, int newRegionSetId)
        {
            if (IsDedicatedTempRegion(newRegionSetId))
            {
                peerTempRegion[peer] = newRegionSetId;
                if (!tempGuestBags.ContainsKey(peer))
                    tempGuestBags[peer] = new GuestBag();
            }
            else if (peerTempRegion.Remove(peer))
            {
                tempGuestBags.Remove(peer);
                if (transport != null && transport.IsListening && bags.ContainsKey(peer))
                    SendInventory(peer);
            }
        }

        private bool IsPeerInTempAmmo(ulong peer)
        {
            return peerTempRegion.ContainsKey(peer);
        }

        // Routes Pull/Release/State to the isolated temp GuestBag while in a minigame zone,
        // leaving the persisted regular GuestBag in GuestBag.All untouched.
        private GuestBag GetActiveBagForPlayer(ulong peer)
        {
            if (IsPeerInTempAmmo(peer))
            {
                GuestBag tempBag;
                if (!tempGuestBags.TryGetValue(peer, out tempBag))
                {
                    tempBag = new GuestBag();
                    tempGuestBags[peer] = tempBag;
                }
                return tempBag;
            }
            GuestBag normalBag;
            return bags.TryGetValue(peer, out normalBag) ? normalBag : null;
        }

        private bool IsClaimAllowedInCurrentAmmoContext(ulong peer, Identifiable.Id id)
        {
            if (IsPeerInTempAmmo(peer))
                return IsTemporaryAmmoId(id) || id == Identifiable.Id.QUICKSILVER_PLORT;
            return !IsTemporaryAmmoId(id);
        }

        // Clears only the active bag on death so minigame deaths do not wipe regular GuestBag.
        // Uses deathRegion from the reliable Knockout frame as fallback in case the respawn HOME
        // pose cleared peerTempRegion before Knockout arrived. In VALLEY, also clears the fallen
        // guest's personal guestValleyPlorts ledger and sends an authoritative zero sync.
        private bool ClearTempAmmoOnDeath(ulong peer)
        {
            return ClearTempAmmoOnDeath(peer, -1);
        }

        private bool ClearTempAmmoOnDeath(ulong peer, int deathRegion)
        {
            int activeTempRegion;
            bool inTemp = peerTempRegion.TryGetValue(peer, out activeTempRegion);
            bool tempByPacket = IsDedicatedTempRegion(deathRegion);
            if (!inTemp && !tempByPacket) return false;
            GuestBag tempBag;
            if (tempGuestBags.TryGetValue(peer, out tempBag) && tempBag != null)
                tempBag.ClearForDeath();
            int effectiveRegion = tempByPacket ? deathRegion : activeTempRegion;
            if (effectiveRegion == (int)MonomiPark.SlimeRancher.Regions.RegionRegistry.RegionSetId.VALLEY)
            {
                if (GetGuestValleyPlortCount(peer) > 0)
                {
                    guestValleyPlorts[peer] = 0;
                    CommitGuestValleyPlortsCache();
                }
                SendGuestValleyPlortSync(peer, 0);
            }
            return true;
        }
    }
}
