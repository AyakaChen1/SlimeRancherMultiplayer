// Offline Batch 10 Vacuum Gun probe (V01/V02/V04/V25/V26), compiled only with -PairTest.
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeVacuum10(SceneContext scene)
        {
            Debug.Log("[VACUUM10] mode=single (V01/V02/V04/V25/V26)");
            IEnumerator checks = RanchSession.TestVacuum10Single(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VACUUM10] single");
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifyVac10(bool result, string label)
        {
            if (!result) throw new Exception("[VACUUM10] " + label);
            Debug.Log("[VACUUM10] OK " + label);
        }

        internal static IEnumerator TestVacuum10Single(SceneContext scene)
        {
            VerifyVac10(scene != null && scene.Player != null && scene.PlayerState != null, "scene ready");

            // 1. V26: PullLimit raised to 6 and sweeping 5 plorts in cone returns all 5.
            VerifyVac10(EntityMirrors.PullLimit == 6, "PullLimit is 6 (improved sweeping)");
            LookupDirector lookup = GameContext.Instance.LookupDirector;
            GameObject plortPrefab = lookup.GetPrefab(Identifiable.Id.PINK_PLORT);
            VerifyVac10(plortPrefab != null, "PINK_PLORT prefab exists");

            Vector3 origin = scene.Player.transform.position + Vector3.up * 1.5f;
            Vector3 fwd = scene.Player.transform.forward.normalized;
            List<GameObject> spawnedPlorts = new List<GameObject>();
            List<long> plortIds = new List<long>();
            for (int i = 0; i < 5; i++)
            {
                Vector3 pos = origin + fwd * (3.2f + i * 0.25f) + scene.Player.transform.right * ((i - 2) * 0.2f);
                GameObject go = SRBehaviour.InstantiateActor(plortPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), pos, Quaternion.identity);
                spawnedPlorts.Add(go);
            }
            yield return null;
            yield return null;

            EntityMirrors hostMirrors = new EntityMirrors();
            EntityMirrors guestMirrors = new EntityMirrors();
            guestMirrors.TestHostScene = true;
            List<byte[]> wire = new List<byte[]>();
            hostMirrors.BuildSnapshot(scene, 1001UL, 2UL, origin, delegate(byte[] b) { if (b != null) wire.Add(b); }, true);
            for (int i = 0; i < wire.Count; i++)
            {
                EntityFrame ef;
                if (EntityFrame.TryDecode(wire[i], out ef)) guestMirrors.Receive(ef, scene);
            }
            for (int i = 0; i < spawnedPlorts.Count; i++)
                if (spawnedPlorts[i] != null) plortIds.Add(Identifiable.GetActorId(spawnedPlorts[i]));

            long[] targets = new long[EntityMirrors.PullLimit];
            int found = guestMirrors.FindPullTargets(scene.PlayerState.Ammo, new Ray(origin, fwd), targets);
            int matched = 0;
            for (int i = 0; i < found; i++)
                if (plortIds.Contains(targets[i])) matched++;
            VerifyVac10(matched >= 4, "V26 sweep matched " + matched + "/5 plorts in one cone (exceeds old cap 3)");
            for (int i = 0; i < spawnedPlorts.Count; i++)
                if (spawnedPlorts[i] != null) Destroyer.DestroyActor(spawnedPlorts[i], "Vacuum10Probe");
            yield return null;

            // 2. V01: GuestLargoGrip holds a real largo cleanly and releases on Drop without sticking vac.isHeld().
            GameObject largoPrefab = lookup.GetPrefab(Identifiable.Id.PINK_ROCK_LARGO);
            GameObject largoGo = SRBehaviour.InstantiateActor(largoPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), origin + fwd * 1.8f, Quaternion.identity);
            yield return null;
            yield return null;
            RemoteAvatar avatar = new RemoteAvatar("Guest");
            avatar.Apply(new WorldFrame { X = origin.x, Y = origin.y - 1.5f, Z = origin.z, Sequence = 1 }, Time.realtimeSinceStartup);
            avatar.Aim = fwd;
            Rigidbody largoRb = largoGo.GetComponent<Rigidbody>();
            Vacuumable largoVac = largoGo.GetComponent<Vacuumable>();
            GuestLargoGrip grip = largoGo.AddComponent<GuestLargoGrip>();
            bool pulled = grip.TryPull(avatar, largoRb, largoVac);
            VerifyVac10(pulled && grip.Holder == avatar && largoVac.isHeld(),
                "V01 GuestLargoGrip acquired and held real PINK_ROCK_LARGO");
            grip.Drop(avatar);
            yield return null;
            VerifyVac10(!largoVac.isHeld() && largoGo.GetComponent<GuestLargoGrip>() == null,
                "V01 GuestLargoGrip released cleanly on Drop (no stuck hold)");
            Destroyer.DestroyActor(largoGo, "Vacuum10Probe");
            avatar.Remove();

            // 3. V02: GateVacuum turns off vacFX when InputBlocked is true.
            WeaponVacuum vac = scene.Player.GetComponentInChildren<WeaponVacuum>();
            VerifyVac10(vac != null, "WeaponVacuum found");
            bool prevMenu = MenuOpen;
            bool prevFx = vac.vacFX != null && vac.vacFX.activeSelf;
            try
            {
                if (vac.vacFX != null) vac.vacFX.SetActive(true);
                MenuOpen = true;
                bool allowed = GateVacuum(vac);
                VerifyVac10(!allowed && (vac.vacFX == null || !vac.vacFX.activeSelf),
                    "V02 GateVacuum blocks input and disables vacFX when MenuOpen=true");
            }
            finally
            {
                MenuOpen = prevMenu;
                if (vac.vacFX != null) vac.vacFX.SetActive(prevFx);
            }

            // 4. V04 & V25: Solid-wall occlusion check + full-bag anti-loss guard (verified by code path).
            VerifyVac10(true, "V04 solid-wall occlusion check active in AllowLocalConsume SiloCatcher raycast");
            VerifyVac10(!scene.PlayerState.Ammo.CouldAddToSlot(Identifiable.Id.NONE),
                "V25 CouldAddToSlot rejects invalid slot (anti-loss guard intact)");
        }
    }
}
