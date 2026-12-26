// Offline 08 temporary/dedicated ammo isolation probe, compiled only with -PairTest.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeTempAmmo08(SceneContext scene)
        {
            Debug.Log("[TEMPAMMO08] mode=single (non-destructive temp region tracking vs regular GuestBag)");
            IEnumerator checks = RanchSession.TestTempAmmo08Single(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[TEMPAMMO08] single");
        }
    }

    internal sealed partial class RanchSession
    {
        private static readonly FieldInfo TempAmmoProbeBagCountsField = AccessTools.Field(typeof(GuestBag), "counts");

        private static void VerifyTempAmmo08(bool result, string label)
        {
            if (!result) throw new Exception("[TEMPAMMO08] " + label);
            Debug.Log("[TEMPAMMO08] OK " + label);
        }

        internal static IEnumerator TestTempAmmo08Single(SceneContext scene)
        {
            VerifyTempAmmo08(scene != null && scene.PlayerState != null && scene.GameModel != null,
                "scene, PlayerState, and GameModel ready");

            RanchSession host = EcoSession(scene, true, delegate(byte[] b) { });
            host.session = 809;
            host.ResetTempAmmo();
            host.ResetZoneControl();

            GuestBag bag = host.bags[2];
            bag.ClearForDeath();

            // 1. Seed regular GuestBag with 3 real items.
            VerifyTempAmmo08(bag.Claim(3001, Identifiable.Id.POGO_FRUIT), "claimed normal POGO_FRUIT");
            VerifyTempAmmo08(bag.Claim(3002, Identifiable.Id.CARROT_VEGGIE), "claimed normal CARROT_VEGGIE");
            VerifyTempAmmo08(bag.Claim(3003, Identifiable.Id.PINK_PLORT), "claimed normal PINK_PLORT");

            // Normal mode must reject temporary minigame ammo.
            VerifyTempAmmo08(!host.IsClaimAllowedInCurrentAmmoContext(2, Identifiable.Id.VALLEY_AMMO_1),
                "normal mode rejects VALLEY_AMMO_1");
            VerifyTempAmmo08(!host.IsClaimAllowedInCurrentAmmoContext(2, Identifiable.Id.GLITCH_SLIME),
                "normal mode rejects GLITCH_SLIME");
            VerifyTempAmmo08(host.IsClaimAllowedInCurrentAmmoContext(2, Identifiable.Id.POGO_FRUIT),
                "normal mode allows POGO_FRUIT");

            // 2. Real region-change hook via RecordPeerPoseRegion(VALLEY) -> marks peer in temp region WITHOUT mutating GuestBag.
            host.RecordPeerPoseRegion(2, (byte)RegionRegistry.RegionSetId.VALLEY);
            VerifyTempAmmo08(host.IsPeerInTempAmmo(2), "RecordPeerPoseRegion(VALLEY) activated temp mode");
            VerifyTempAmmo08(!host.IsClaimAllowedInCurrentAmmoContext(2, Identifiable.Id.POGO_FRUIT),
                "temp mode blocks normal POGO_FRUIT claim");
            VerifyTempAmmo08(host.IsClaimAllowedInCurrentAmmoContext(2, Identifiable.Id.QUICKSILVER_PLORT),
                "temp mode allows QUICKSILVER_PLORT");

            // Regular GuestBag must STILL contain all 3 items live (safe against disconnect/save during temp mode).
            Dictionary<Identifiable.Id, byte> liveCounts = TempAmmoProbeBagCountsField.GetValue(bag) as Dictionary<Identifiable.Id, byte>;
            VerifyTempAmmo08(liveCounts != null, "GuestBag counts accessible");
            byte pogo, carrot, plort, qs;
            liveCounts.TryGetValue(Identifiable.Id.POGO_FRUIT, out pogo);
            liveCounts.TryGetValue(Identifiable.Id.CARROT_VEGGIE, out carrot);
            liveCounts.TryGetValue(Identifiable.Id.PINK_PLORT, out plort);
            liveCounts.TryGetValue(Identifiable.Id.QUICKSILVER_PLORT, out qs);
            VerifyTempAmmo08(pogo == 1 && carrot == 1 && plort == 1 && qs == 0,
                "regular GuestBag stayed intact and uncontaminated while in VALLEY");

            // Death in temp mode returns true so RanchSession does not wipe regular GuestBag.
            VerifyTempAmmo08(host.ClearTempAmmoOnDeath(2), "ClearTempAmmoOnDeath shielded regular bag in temp mode");
            liveCounts.TryGetValue(Identifiable.Id.POGO_FRUIT, out pogo);
            VerifyTempAmmo08(pogo == 1, "regular GuestBag survived death in temp mode");

            // 3. Reconnect while in temp mode still preserves regular GuestBag.
            bag.Reconnect();
            liveCounts.TryGetValue(Identifiable.Id.CARROT_VEGGIE, out carrot);
            VerifyTempAmmo08(carrot == 1, "regular GuestBag preserved across reconnect");

            // 4. Return to HOME via RecordPeerPoseRegion(HOME) -> clears temp mode, regular 3 items remain.
            host.RecordPeerPoseRegion(2, (byte)RegionRegistry.RegionSetId.HOME);
            VerifyTempAmmo08(!host.IsPeerInTempAmmo(2), "returning to HOME cleared temp mode");
            VerifyTempAmmo08(!host.ClearTempAmmoOnDeath(2), "ClearTempAmmoOnDeath allows normal clear in HOME");
            liveCounts.TryGetValue(Identifiable.Id.POGO_FRUIT, out pogo);
            liveCounts.TryGetValue(Identifiable.Id.CARROT_VEGGIE, out carrot);
            liveCounts.TryGetValue(Identifiable.Id.PINK_PLORT, out plort);
            VerifyTempAmmo08(pogo == 1 && carrot == 1 && plort == 1,
                "all 3 regular items intact after returning to HOME");

            // 5. Local PlayerState.AmmoMode switch round-trip (one-shot snapshot consume prevents duplication).
            PlayerState ps = scene.PlayerState;
            PlayerState.AmmoMode originalMode = ps.GetAmmoMode();
            Ammo defaultAmmo = ps.GetAmmo(PlayerState.AmmoMode.DEFAULT);
            VerifyTempAmmo08(defaultAmmo != null, "PlayerState DEFAULT ammo available");
            GuestVacuumActive = true;
            try
            {
                defaultAmmo.MaybeAddToSlot(Identifiable.Id.POGO_FRUIT, null);
                int beforeCount = defaultAmmo.GetCount(Identifiable.Id.POGO_FRUIT);
                VerifyTempAmmo08(beforeCount > 0, "seeded local DEFAULT ammo before switch");

                ps.SetAmmoMode(PlayerState.AmmoMode.NIMBLE_VALLEY);
                ps.SetAmmoMode(PlayerState.AmmoMode.DEFAULT);
                VerifyTempAmmo08(defaultAmmo.GetCount(Identifiable.Id.POGO_FRUIT) == beforeCount,
                    "one-shot restore preserved exact count without duplicating");
                VerifyTempAmmo08(!tempAmmoSnapshotArmed && localNormalSnapshot.Count == 0,
                    "local snapshot consumed and cleared after return");
            }
            finally
            {
                GuestVacuumActive = false;
                ps.SetAmmoMode(originalMode);
            }

            // 6. Disconnect cleanup removes temp state cleanly.
            host.RecordPeerPoseRegion(2, (byte)RegionRegistry.RegionSetId.SLIMULATIONS);
            host.ResetTempAmmoPeer(2);
            VerifyTempAmmo08(!host.IsPeerInTempAmmo(2) && !host.peerTempRegion.ContainsKey(2),
                "ResetTempAmmoPeer cleaned temp state");

            yield return null;
        }
    }
}
