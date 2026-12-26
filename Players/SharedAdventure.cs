using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private static readonly FieldInfo AdventurePodModelField = AccessTools.Field(typeof(TreasurePod), "model");
        private static readonly FieldInfo AdventurePodObjectField = AccessTools.Field(typeof(TreasurePodModel), "gameObj");

        private readonly HashSet<string> openedAdventurePods = new HashSet<string>();

        internal static void InstallAdventure(Harmony h)
        {
            if (h == null) return;

            MethodInfo podActivate = AccessTools.Method(typeof(TreasurePod), "Activate");
            if (podActivate != null)
                h.Patch(podActivate,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuardHostPodActivate")));

            MethodInfo slotTrigger = AccessTools.Method(typeof(PuzzleSlot), "OnTriggerEnter", new[] { typeof(Collider) });
            if (slotTrigger != null)
                h.Patch(slotTrigger,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuardGuestPuzzleSlotTrigger")));

            MethodInfo oasisSetLive = AccessTools.Method(typeof(Oasis), "SetLive", new[] { typeof(bool) });
            if (oasisSetLive != null)
                h.Patch(oasisSetLive,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuardGuestOasisSetLive")));

            MethodInfo genActivate = AccessTools.Method(typeof(QuicksilverEnergyGenerator), "Activate");
            if (genActivate != null)
                h.Patch(genActivate,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuardGuestGeneratorActivate")));
        }

        private void ResetAdventure()
        {
            openedAdventurePods.Clear();
        }

        private void ResetAdventurePeer(ulong peer)
        {
            // No per-peer state retained; signature kept for RanchSession.ForgetPeer wiring.
            if (peer == 0) return;
        }

        // Supplements RanchWorldSync.SendAllTo for late-joining peers by seeding openedAdventurePods.
        // Story mail is already sent by RanchWorldSync.SendAllTo; do not send it twice here.
        private void SendAdventureLateJoin(SceneContext scene, ulong target)
        {
            if (scene == null || scene.GameModel == null || transport == null || !transport.IsListening || target == 0)
                return;
            foreach (KeyValuePair<string, TreasurePodModel> entry in scene.GameModel.AllPods())
            {
                if (entry.Value == null || entry.Value.state != TreasurePod.State.OPEN) continue;
                openedAdventurePods.Add(entry.Key);
            }
        }

        // Vanilla TreasurePod.Activate does not check model.state == OPEN before re-enqueuing prizes.
        // On a hosting session, block duplicate openings so loot/blueprints/coins are awarded once.
        private static bool GuardHostPodActivate(TreasurePod __instance)
        {
            if (!IsHostingSession || __instance == null) return true;
            if (AdventurePodModelField == null) return true;
            TreasurePodModel model = AdventurePodModelField.GetValue(__instance) as TreasurePodModel;
            if (model != null && model.state == TreasurePod.State.OPEN)
                return false;
            if (!string.IsNullOrEmpty(__instance.id) && active != null && active.openedAdventurePods.Contains(__instance.id))
                return false;
            return true;
        }

        // Guests must not locally fill PuzzleSlots or destroy actors via trigger collisions.
        private static bool GuardGuestPuzzleSlotTrigger()
        {
            return !GuestVacuumActive;
        }

        // Guests must not locally call Oasis.SetLive(false), which spawns duplicate wild actors
        // and increments ACTIVATED_OASES. Host state arrives via WorldSyncAction.OasisState -> SetModel(immediate: true).
        private static bool GuardGuestOasisSetLive()
        {
            return !GuestVacuumActive;
        }

        // QuicksilverEnergyGenerator resides in VALLEY (isolated by InDifferentWorld).
        // Prevent guests from starting an unsynchronized local race timer.
        private static bool GuardGuestGeneratorActivate()
        {
            return !GuestVacuumActive;
        }
    }
}
