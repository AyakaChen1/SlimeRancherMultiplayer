// Offline 08 player safety & liquid tank regression probe, compiled only with -PairTest.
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
        private IEnumerator ProbePlayerSafety08(SceneContext scene)
        {
            Debug.Log("[SAFETY08] mode=single (verifies real DamagePlayerOnTouch -> CoopAction.Bite -> HP loss and GuestBag.Apply liquid transitions)");
            IEnumerator checks = RanchSession.TestPlayerSafety08Single(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[SAFETY08] single");
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifySafety08(bool result, string label)
        {
            if (!result) throw new Exception("[SAFETY08] " + label);
            Debug.Log("[SAFETY08] OK " + label);
        }

        internal static IEnumerator TestPlayerSafety08Single(SceneContext scene)
        {
            VerifySafety08(scene != null && scene.GameModel != null && scene.PlayerState != null
                && scene.PlayerState.Ammo != null && scene.Player != null,
                "scene, GameModel, PlayerState, Ammo, Player ready");

            List<byte[]> emitted = new List<byte[]>();
            RanchSession host = EcoSession(scene, true, delegate(byte[] b) { emitted.Add(b); });
            host.ResetPlayerSafety();
            const ulong peerId = 2UL;
            RemoteAvatar guestAvatar = host.avatars[peerId];
            VerifySafety08(guestAvatar != null && guestAvatar.Hitbox != null, "guest RemoteAvatar hitbox ready");

            // 1. Real DamagePlayerOnTouch production entry -> Harmony SafetyTouchDamage -> CoopAction.Bite -> ApplyHit HP loss.
            int savedHealth = scene.PlayerState.GetCurrHealth();
            int maxHealth = scene.PlayerState.GetMaxHealth();
            SRInput srInput = SRInput.Instance;
            SRInput.InputMode savedMode = srInput != null ? srInput.GetInputMode() : SRInput.InputMode.DEFAULT;
            GameObject hazardObj = new GameObject("SRMP_Safety08_Hazard");
            int inputHandle = 0;
            try
            {
                scene.PlayerState.SetHealth(Mathf.Max(50, maxHealth));
                int startHealth = scene.PlayerState.GetCurrHealth();
                bool fastForward = scene.TimeDirector != null && scene.TimeDirector.IsFastForwarding();
                if (srInput != null && savedMode != SRInput.InputMode.DEFAULT)
                {
                    inputHandle = 987654;
                    srInput.SetInputMode(SRInput.InputMode.DEFAULT, inputHandle);
                }
                Debug.Log("[SAFETY08] damage gate: savedMode=" + savedMode + " fastForward=" + fastForward + " canBeDamaged=" + scene.PlayerState.CanBeDamaged());

                hazardObj.transform.position = guestAvatar.Position;
                DamagePlayerOnTouch touch = hazardObj.AddComponent<DamagePlayerOnTouch>();
                touch.damagePerTouch = 20;
                touch.repeatTime = 0.5f;

                MethodInfo tryDamage = AccessTools.Method(typeof(DamagePlayerOnTouch), "TryToDamage", new[] { typeof(GameObject) });
                VerifySafety08(tryDamage != null, "DamagePlayerOnTouch.TryToDamage found");

                // First hit through real vanilla entry must emit exactly one CoopAction.Bite packet.
                tryDamage.Invoke(touch, new object[] { guestAvatar.Hitbox.gameObject });
                VerifySafety08(emitted.Count == 1, "real DamagePlayerOnTouch emitted 1 Bite packet");

                // Immediate second hit inside repeatTime cooldown must NOT emit another packet.
                tryDamage.Invoke(touch, new object[] { guestAvatar.Hitbox.gameObject });
                VerifySafety08(emitted.Count == 1, "real DamagePlayerOnTouch throttled duplicate inside cooldown");

                CoopFrame decodedBite;
                VerifySafety08(CoopFrame.TryDecode(emitted[0], false, out decodedBite)
                    && decodedBite.Action == CoopAction.Bite
                    && decodedBite.Value == 20,
                    "decoded CoopAction.Bite value=20");

                VerifySafety08(scene.PlayerState.CanBeDamaged(), "PlayerState.CanBeDamaged() is true in DEFAULT input mode");

                // Apply decoded packet on guest side and verify real HP decreased once.
                ApplyHit(scene, decodedBite, Vector3.zero, null);
                int afterHealth = scene.PlayerState.GetCurrHealth();
                VerifySafety08(afterHealth == startHealth - 20,
                    "guest HP dropped once via ApplyHit (" + startHealth + " -> " + afterHealth + ")");
            }
            finally
            {
                if (srInput != null && inputHandle != 0)
                    srInput.ClearInputMode(inputHandle);
                scene.PlayerState.SetHealth(savedHealth);
                UnityEngine.Object.Destroy(hazardObj);
            }

            // 2. Radiation exposure accumulation, threshold, cooldown, and peer cleanup.
            emitted.Clear();
            Vector3 srcPos = new Vector3(10f, 1f, 10f);
            bool earlyHit = ApplyRadExposureForGuest(host, peerId, 20f, 0.5f, srcPos, 101L, 1.0f);
            VerifySafety08(!earlyHit && emitted.Count == 0, "radiation below threshold does not emit damage");

            bool thresholdHit = ApplyRadExposureForGuest(host, peerId, 30f, 0.5f, srcPos, 101L, 1.1f);
            VerifySafety08(thresholdHit && emitted.Count == 1, "radiation reaching threshold emits Bite damage");

            bool cooledHit = ApplyRadExposureForGuest(host, peerId, 100f, 0.5f, srcPos, 101L, 1.2f);
            VerifySafety08(!cooledHit && emitted.Count == 1, "radiation respects 0.5s cooldown");

            host.ResetPlayerSafetyPeer(peerId);
            VerifySafety08(!host.safetyRadAccum.ContainsKey(peerId) && !host.safetyRadNextHit.ContainsKey(peerId),
                "ResetPlayerSafetyPeer clears rad state");

            // 3. Liquid tank validation through real GuestBag.Apply (with LIQUID_SLOT upgrade installed, NO branches skipped).
            Ammo ammo = scene.PlayerState.Ammo;
            PlayerModel playerModel = scene.GameModel.GetPlayerModel();
            bool hadLiquidUpgrade = scene.PlayerState.HasUpgrade(PlayerState.Upgrade.LIQUID_SLOT);
            int savedWater = ammo.GetCount(Identifiable.Id.WATER_LIQUID);
            int savedMagic = ammo.GetCount(Identifiable.Id.MAGIC_WATER_LIQUID);
            try
            {
                if (!hadLiquidUpgrade)
                {
                    scene.PlayerState.AddUpgrade(PlayerState.Upgrade.LIQUID_SLOT, true);
                }
                VerifySafety08(scene.PlayerState.HasUpgrade(PlayerState.Upgrade.LIQUID_SLOT),
                    "LIQUID_SLOT upgrade active for test");

                // Start from empty liquid slot.
                int m0 = ammo.GetCount(Identifiable.Id.MAGIC_WATER_LIQUID);
                if (m0 > 0) ammo.Decrement(Identifiable.Id.MAGIC_WATER_LIQUID, m0);
                int w0 = ammo.GetCount(Identifiable.Id.WATER_LIQUID);
                if (w0 > 0) ammo.Decrement(Identifiable.Id.WATER_LIQUID, w0);

                // (a) Normal water enters slot.
                bool waterIn = GuestBag.Apply(ammo, new WorldFrame
                {
                    Kind = WorldMessage.Inventory,
                    Species = (short)Identifiable.Id.WATER_LIQUID,
                    Count = 1
                });
                VerifySafety08(waterIn && ammo.GetCount(Identifiable.Id.WATER_LIQUID) == 1,
                    "GuestBag.Apply added WATER_LIQUID=1");

                // (b) Magic water replaces normal water even without prior WATER_LIQUID=0 packet.
                bool magicReplace = GuestBag.Apply(ammo, new WorldFrame
                {
                    Kind = WorldMessage.Inventory,
                    Species = (short)Identifiable.Id.MAGIC_WATER_LIQUID,
                    Count = 1
                });
                VerifySafety08(magicReplace
                    && ammo.GetCount(Identifiable.Id.MAGIC_WATER_LIQUID) == 1
                    && ammo.GetCount(Identifiable.Id.WATER_LIQUID) == 0,
                    "GuestBag.Apply MAGIC_WATER_LIQUID replaced WATER_LIQUID");

                // (c) Normal water cannot silently overwrite active magic water.
                bool downgradeBlocked = GuestBag.Apply(ammo, new WorldFrame
                {
                    Kind = WorldMessage.Inventory,
                    Species = (short)Identifiable.Id.WATER_LIQUID,
                    Count = 1
                });
                VerifySafety08(!downgradeBlocked
                    && ammo.GetCount(Identifiable.Id.MAGIC_WATER_LIQUID) == 1,
                    "GuestBag.Apply blocked WATER_LIQUID overwriting MAGIC_WATER_LIQUID");

                // (d) Clearing magic water allows restoring normal water.
                bool magicCleared = GuestBag.Apply(ammo, new WorldFrame
                {
                    Kind = WorldMessage.Inventory,
                    Species = (short)Identifiable.Id.MAGIC_WATER_LIQUID,
                    Count = 0
                });
                VerifySafety08(magicCleared && ammo.GetCount(Identifiable.Id.MAGIC_WATER_LIQUID) == 0,
                    "GuestBag.Apply cleared MAGIC_WATER_LIQUID=0");

                bool waterRestored = GuestBag.Apply(ammo, new WorldFrame
                {
                    Kind = WorldMessage.Inventory,
                    Species = (short)Identifiable.Id.WATER_LIQUID,
                    Count = 1
                });
                VerifySafety08(waterRestored && ammo.GetCount(Identifiable.Id.WATER_LIQUID) == 1,
                    "GuestBag.Apply restored WATER_LIQUID=1 after clearing magic water");

                // (e) Overflow (> maxAmmo) rejected.
                int maxCap = Mathf.Clamp(playerModel.maxAmmo, 20, 100);
                bool overflowBlocked = GuestBag.Apply(ammo, new WorldFrame
                {
                    Kind = WorldMessage.Inventory,
                    Species = (short)Identifiable.Id.WATER_LIQUID,
                    Count = (byte)(maxCap + 1)
                });
                VerifySafety08(!overflowBlocked, "GuestBag.Apply rejected count > maxAmmo");
            }
            finally
            {
                int curMagic = ammo.GetCount(Identifiable.Id.MAGIC_WATER_LIQUID);
                if (curMagic > 0) ammo.Decrement(Identifiable.Id.MAGIC_WATER_LIQUID, curMagic);
                int curWater = ammo.GetCount(Identifiable.Id.WATER_LIQUID);
                if (curWater > 0) ammo.Decrement(Identifiable.Id.WATER_LIQUID, curWater);
                for (int i = 0; i < savedWater; i++) ammo.MaybeAddToSlot(Identifiable.Id.WATER_LIQUID, null);
                for (int i = 0; i < savedMagic; i++) ammo.MaybeAddToSlot(Identifiable.Id.MAGIC_WATER_LIQUID, null);
                if (!hadLiquidUpgrade && playerModel.upgrades != null)
                {
                    playerModel.upgrades.Remove(PlayerState.Upgrade.LIQUID_SLOT);
                }
                host.ResetPlayerSafety();
            }

            yield break;
        }
    }
}
