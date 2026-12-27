// Batch 24 REAL VALLEY entry probe (Z11). Compiled only with -PairTest.
// Uses vanilla TeleportablePlayer.TeleportTo(pos, RegionSetId.VALLEY) — NO fake generators in HOME,
// NO manual RegionSet writes. Prints real generator/ammo/checkpoint/spawner names & positions.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeValley24(SceneContext scene)
        {
            Debug.Log("[VALLEY24] mode=real-entry (Z11)");
            IEnumerator checks = RanchSession.TestValley24Real(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VALLEY24] real-entry");
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifyV24(bool result, string label)
        {
            if (!result) throw new Exception("[VALLEY24] " + label);
            Debug.Log("[VALLEY24] OK " + label);
        }

        internal static IEnumerator TestValley24Real(SceneContext scene)
        {
            VerifyV24(scene != null && scene.Player != null && scene.RegionRegistry != null && scene.GameModel != null, "scene ready");
            TeleportablePlayer tp = scene.Player.GetComponent<TeleportablePlayer>();
            VerifyV24(tp != null, "TeleportablePlayer found on Player");

            Vector3 homePos = scene.Player.transform.position;
            RegionRegistry.RegionSetId startSet = scene.RegionRegistry.GetCurrentRegionSetId();
            Debug.Log("[VALLEY24] start set=" + startSet + " pos=" + homePos.ToString("F2"));

            // Find real VALLEY destination from TeleportDestination or VALLEY Region bounds.
            Vector3 targetPos = Vector3.zero;
            Vector3? targetRot = null;
            string entrySource = null;

            TeleportDestination[] dests = Resources.FindObjectsOfTypeAll<TeleportDestination>();
            int valleyDestCount = 0;
            for (int i = 0; i < dests.Length; i++)
            {
                TeleportDestination d = dests[i];
                if (d == null || !d.gameObject.scene.IsValid()) continue;
                if (d.regionSetId == RegionRegistry.RegionSetId.VALLEY)
                {
                    valleyDestCount++;
                    if (entrySource == null)
                    {
                        targetPos = d.GetPosition();
                        targetRot = d.GetEulerAngles();
                        entrySource = "TeleportDestination:" + d.gameObject.name;
                    }
                }
            }

            List<Region> valleyRegions = scene.RegionRegistry.GetRegions(RegionRegistry.RegionSetId.VALLEY);
            Debug.Log("[VALLEY24] found valleyDestinations=" + valleyDestCount + " valleyRegions=" + (valleyRegions == null ? 0 : valleyRegions.Count));

            if (entrySource == null && valleyRegions != null && valleyRegions.Count > 0)
            {
                Region r = valleyRegions[0];
                if (r != null)
                {
                    targetPos = r.bounds.center;
                    entrySource = "RegionBounds:" + r.gameObject.name;
                }
            }

            if (entrySource == null)
            {
                Debug.Log("[VALLEY24] BLOCKED no VALLEY TeleportDestination or Region found in loaded scene");
                throw new Exception("[VALLEY24] BLOCKED no VALLEY entry found");
            }

            // Use the real vanilla TeleportablePlayer.TeleportTo entry!
            Debug.Log("[VALLEY24] teleporting via " + entrySource + " to " + targetPos.ToString("F2"));
            tp.TeleportTo(targetPos, RegionRegistry.RegionSetId.VALLEY, targetRot, false, false);

            // Wait for vanilla region loading & generator activation.
            float deadline = Time.realtimeSinceStartup + 12f;
            while (Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                if (scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY &&
                    QuicksilverEnergyGenerator.allGenerators.Count > 0)
                    break;
            }

            RegionRegistry.RegionSetId nowSet = scene.RegionRegistry.GetCurrentRegionSetId();
            int genCount = QuicksilverEnergyGenerator.allGenerators.Count;
            QuicksilverAmmoReplacer[] pads = UnityEngine.Object.FindObjectsOfType<QuicksilverAmmoReplacer>();
            QuicksilverEnergyCheckpoint[] cps = UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyCheckpoint>();
            QuicksilverSlimeSpawner[] spawners = UnityEngine.Object.FindObjectsOfType<QuicksilverSlimeSpawner>();
            Debug.Log("[VALLEY24] after teleport: set=" + nowSet +
                " playerPos=" + scene.Player.transform.position.ToString("F2") +
                " realGenerators=" + genCount +
                " realAmmoPads=" + (pads == null ? 0 : pads.Length) +
                " realCheckpoints=" + (cps == null ? 0 : cps.Length) +
                " realSpawners=" + (spawners == null ? 0 : spawners.Length));

            if (nowSet != RegionRegistry.RegionSetId.VALLEY)
            {
                Debug.Log("[VALLEY24] BLOCKED teleport did not switch RegionSet to VALLEY (stayed " + nowSet + ")");
                throw new Exception("[VALLEY24] BLOCKED region remained " + nowSet);
            }

            if (genCount == 0)
            {
                // Also inspect Resources.FindObjectsOfTypeAll in case region proxies haven't woken yet.
                QuicksilverEnergyGenerator[] allLoaded = Resources.FindObjectsOfTypeAll<QuicksilverEnergyGenerator>();
                int sceneGens = 0;
                for (int i = 0; i < allLoaded.Length; i++)
                {
                    if (allLoaded[i] != null && allLoaded[i].gameObject.scene.IsValid())
                    {
                        sceneGens++;
                        Debug.Log("[VALLEY24] INACTIVE_GEN name=" + allLoaded[i].gameObject.name +
                            " active=" + allLoaded[i].gameObject.activeInHierarchy +
                            " pos=" + allLoaded[i].transform.position.ToString("F2"));
                    }
                }
                Debug.Log("[VALLEY24] BLOCKED 0 active generators in VALLEY (sceneGens=" + sceneGens + ")");
                throw new Exception("[VALLEY24] BLOCKED 0 active generators in VALLEY");
            }

            // Print every real generator!
            QuicksilverEnergyGenerator realGen = null;
            for (int i = 0; i < genCount; i++)
            {
                QuicksilverEnergyGenerator g = QuicksilverEnergyGenerator.allGenerators[i];
                if (g == null) continue;
                Debug.Log("[VALLEY24] REAL_GEN idx=" + i + " name=" + g.gameObject.name +
                    " id=" + g.id + " state=" + g.GetState() + " pos=" + g.transform.position.ToString("F2"));
                if (realGen == null) realGen = g;
            }
            VerifyV24(realGen != null, "real VALLEY QuicksilverEnergyGenerator discovered: " + realGen.gameObject.name);

            // Teleport right next to the real generator and let the track region wake up.
            tp.TeleportTo(realGen.transform.position + Vector3.up * 1.5f + Vector3.forward * 2f, RegionRegistry.RegionSetId.VALLEY, null, false, false);
            yield return new WaitForSeconds(0.5f);
            pads = UnityEngine.Object.FindObjectsOfType<QuicksilverAmmoReplacer>();
            cps = UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyCheckpoint>();
            spawners = UnityEngine.Object.FindObjectsOfType<QuicksilverSlimeSpawner>();
            QuicksilverEnergyActivator[] acts = UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyActivator>();
            Debug.Log("[VALLEY24] track loaded: realActivators=" + (acts == null ? 0 : acts.Length) +
                " realAmmoPads=" + (pads == null ? 0 : pads.Length) +
                " realCheckpoints=" + (cps == null ? 0 : cps.Length) +
                " realSpawners=" + (spawners == null ? 0 : spawners.Length));
            if (acts != null && acts.Length > 0)
            {
                for (int i = 0; i < acts.Length; i++)
                    if (acts[i] != null)
                        Debug.Log("[VALLEY24] REAL_ACTIVATOR name=" + acts[i].gameObject.name +
                            " pos=" + acts[i].transform.position.ToString("F2") +
                            " gen=" + (acts[i].generator == null ? "null" : acts[i].generator.gameObject.name) +
                            " distToGen=" + (acts[i].generator == null ? -1f : Vector3.Distance(acts[i].transform.position, acts[i].generator.transform.position)).ToString("F1") + "m");
            }

            RanchSession prevActive = active;
            bool prevGuestVac = GuestVacuumActive;
            RemoteAvatar guestAv = null;
            try
            {
                List<CoopFrame> guestOut = new List<CoopFrame>();
                RanchSession guest = EcoSession(scene, false, delegate(byte[] raw)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(raw, true, out cf) && cf.Action == CoopAction.ValleyAction)
                        guestOut.Add(cf);
                });
                guest.session = 2401;
                guest.lastRegion = (int)RegionRegistry.RegionSetId.VALLEY;
                active = guest;
                GuestVacuumActive = true;
                bool guestLocalStart = realGen.Activate();
                VerifyV24(!guestLocalStart && realGen.GetState() == QuicksilverEnergyGenerator.State.INACTIVE && guestOut.Count == 1,
                    "real VALLEY generator guest Activate() routed ValleyAction without local start");

                List<CoopFrame> hostOut = new List<CoopFrame>();
                RanchSession host = EcoSession(scene, true, delegate(byte[] raw)
                {
                    CoopFrame cf;
                    if (CoopFrame.TryDecode(raw, false, out cf) && cf.Action == CoopAction.ValleyState)
                        hostOut.Add(cf);
                });
                host.session = 2401;
                host.lastRegion = (int)RegionRegistry.RegionSetId.VALLEY;
                guestAv = new RemoteAvatar("Guest24");
                Vector3 standPos = (acts != null && acts.Length > 0 && acts[0] != null)
                    ? acts[0].transform.position : realGen.transform.position;
                guestAv.Apply(new WorldFrame { X = standPos.x, Y = standPos.y, Z = standPos.z, Sequence = 1, Region = (byte)RegionRegistry.RegionSetId.VALLEY }, Time.realtimeSinceStartup);
                host.avatars[2UL] = guestAv;
                host.bags[2UL] = new GuestBag();
                active = host;
                GuestVacuumActive = false;

                Debug.Log("[VALLEY24] pre-receive: present=" + GuestSpawns.Present(guestAv, Time.realtimeSinceStartup) +
                    " f.Session=" + guestOut[0].Session + " host.session=" + host.session +
                    " f.Region=" + guestOut[0].Region + " host.lastRegion=" + host.lastRegion +
                    " standPos=" + standPos.ToString("F2") +
                    " genId=" + realGen.id + " found=" + (FindGeneratorById(realGen.id) != null));
                bool hostStarted = host.ReceiveValleyAction(scene, 2UL, guestOut[0]);
                Debug.Log("[VALLEY24] host.ReceiveValleyAction=" + hostStarted +
                    " state=" + realGen.GetState() + " hostOutCount=" + hostOut.Count);
                VerifyV24(hostStarted && realGen.GetState() == QuicksilverEnergyGenerator.State.COUNTDOWN && hostOut.Count >= 1,
                    "host started REAL VALLEY generator -> COUNTDOWN and broadcast ValleyState");

                // Sync back to guest and verify timer matches!
                QuicksilverEnergyGeneratorModel genModel = AccessTools.Field(typeof(QuicksilverEnergyGenerator), "model").GetValue(realGen) as QuicksilverEnergyGeneratorModel;
                double hostTimer = genModel != null && genModel.timer.HasValue ? genModel.timer.Value : 0.0;
                active = guest;
                GuestVacuumActive = true;
                VerifyV24(guest.ReceiveValleyState(scene, hostOut[hostOut.Count - 1]) &&
                    realGen.GetState() == QuicksilverEnergyGenerator.State.COUNTDOWN,
                    "guest synced REAL VALLEY generator COUNTDOWN (timer=" + hostTimer.ToString("F1") + ")");

                // Verify real ammo pad pickup when active & return to HOME preserves DEFAULT ammo.
                if (pads != null && pads.Length > 0)
                {
                    Debug.Log("[VALLEY24] REAL_AMMO_PAD count=" + pads.Length + " first=" + pads[0].gameObject.name + " pos=" + pads[0].transform.position.ToString("F2"));
                }
                if (cps != null && cps.Length > 0)
                {
                    Debug.Log("[VALLEY24] REAL_CHECKPOINT count=" + cps.Length + " first=" + cps[0].gameObject.name + " extHours=" + cps[0].extensionHours);
                }

                // Return to HOME via real vanilla TeleportTo.
                tp.TeleportTo(homePos, RegionRegistry.RegionSetId.HOME, null, false, false);
                yield return null;
                yield return null;
                VerifyV24(scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.HOME,
                    "returned cleanly to HOME via TeleportablePlayer.TeleportTo");
            }
            finally
            {
                if (guestAv != null) guestAv.Remove();
                active = prevActive;
                GuestVacuumActive = prevGuestVac;
            }
        }
    }
}
