using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    // 09 Batch 1 — World & Progress fixes:
    // - P13: Skip opening IntroUI cutscene as soon as guest joins (guestProfile=true before LoadNew),
    //        never touching single-player or host first start, and guard OnDisable to prevent underflow.
    // - P10: Sync real host MARKET tutorial completion via ZoneStatePayload.FlagMarketTutorialDone
    //        so different ranches from the same host stay isolated and new saves keep their tutorial.
    // - P31: Push full market balance (prices + previous) immediately on EconomyDirector.ResetPrices.
    // - Z23: Refresh WorldStateMasterSwitch slaves/switchables when applying remote/queued switch states.
    // - Z28: Refresh PuzzleSlot activateOnFill/lockable even if model.filled was pre-seeded while inactive.
    internal sealed partial class RanchSession
    {
        private static bool skippingGuestIntro;
        private bool hostMarketTutorialDone;
        private static readonly MethodInfo SwitchSetStateForAll =
            AccessTools.Method(typeof(WorldStateMasterSwitch), "SetStateForAll",
                new[] { typeof(SwitchHandler.State), typeof(bool) });
        private static readonly FieldInfo SwitchHandlerField =
            AccessTools.Field(typeof(WorldStateMasterSwitch), "switchHandler");
        private static readonly MethodInfo SlotOnFilledChanged =
            AccessTools.Method(typeof(PuzzleSlot), "OnFilledChanged");

        internal static bool SkippingGuestIntroForTest
        {
            get { return skippingGuestIntro; }
        }

        // True from Join() (SwitchToGuest + guestProfile = true, before LoadNew finishes)
        // through active guest gameplay. Always false for single-player and hosts.
        internal static bool IsGuestJoiningOrActive
        {
            get { return GuestVacuumActive || (active != null && active.guestProfile); }
        }

        internal static void InstallWorld09(Harmony h)
        {
            if (h == null) return;

            MethodInfo introEnable = AccessTools.Method(typeof(IntroUI), "OnEnable");
            if (introEnable != null)
                h.Patch(introEnable,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuardGuestIntroOnEnable")));

            MethodInfo introDisable = AccessTools.Method(typeof(IntroUI), "OnDisable");
            if (introDisable != null)
                h.Patch(introDisable,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuardGuestIntroOnDisable")));

            MethodInfo maybePopup = AccessTools.Method(typeof(TutorialDirector), "MaybeShowPopup",
                new[] { typeof(TutorialDirector.Id) });
            if (maybePopup != null)
                h.Patch(maybePopup,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuardGuestMarketTutorialPopup")));

            MethodInfo econUpdate = AccessTools.Method(typeof(EconomyDirector), "Update");
            if (econUpdate != null)
                h.Patch(econUpdate,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuardGuestEconomyUpdate")));

            MethodInfo resetPrices = AccessTools.Method(typeof(EconomyDirector), "ResetPrices",
                new[] { typeof(WorldModel), typeof(int) });
            if (resetPrices != null)
                h.Patch(resetPrices,
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterEconomyResetPrices")));
        }

        private void ResetWorld09()
        {
            skippingGuestIntro = false;
            hostMarketTutorialDone = false;
        }

        private static bool GuardGuestIntroOnEnable(IntroUI __instance)
        {
            if (!IsGuestJoiningOrActive || __instance == null) return true;
            skippingGuestIntro = true;
            try
            {
                __instance.gameObject.SetActive(false);
            }
            finally
            {
                skippingGuestIntro = false;
            }
            return false;
        }

        private static bool GuardGuestIntroOnDisable()
        {
            if (!skippingGuestIntro) return true;
            skippingGuestIntro = false;
            return false;
        }

        private static bool IsGuestMarketTutorialSuppressed()
        {
            return GuestVacuumActive && active != null && active.hostMarketTutorialDone;
        }

        private static bool GuardGuestMarketTutorialPopup(TutorialDirector.Id __0)
        {
            if (__0 != TutorialDirector.Id.MARKET) return true;
            return !IsGuestMarketTutorialSuppressed();
        }

        internal void ApplyHostFirestormMode(SceneContext scene, int mode)
        {
            if (scene == null || scene.GameModel == null || scene.GameModel.GetWorldModel() == null) return;
            if (mode < 0 || mode > 2) return;
            var wm = scene.GameModel.GetWorldModel();
            var desired = (FirestormActivator.Mode)mode;
            bool changed = wm.currFirestormMode != desired;
            // Z30: Let the guest's vanilla FirestormActivator drive overlay, ambiance, music, and wind.
            wm.currFirestormMode = desired;
            if (changed)
            {
                var activators = UnityEngine.Object.FindObjectsOfType<FirestormActivator>();
                for (int i = 0; i < activators.Length; i++)
                    if (activators[i] != null) activators[i].RequestPlayerStateUpdate();
            }
        }

        internal void ApplyHostMarketTutorialState(SceneContext scene, bool completed)
        {
            hostMarketTutorialDone = completed;
            if (completed && scene != null && scene.TutorialDirector != null &&
                !scene.TutorialDirector.IsCompleted(TutorialDirector.Id.MARKET))
            {
                scene.TutorialDirector.MarkTutorialCompleted(TutorialDirector.Id.MARKET);
            }
        }

        internal static void MarkGuestMarketTutorialCompleted(SceneContext scene)
        {
            if (active != null && active.transport != null && !active.transport.IsListening)
                active.hostMarketTutorialDone = true;
            if (scene != null && scene.TutorialDirector != null &&
                !scene.TutorialDirector.IsCompleted(TutorialDirector.Id.MARKET))
            {
                scene.TutorialDirector.MarkTutorialCompleted(TutorialDirector.Id.MARKET);
            }
        }

        private static bool GuardGuestEconomyUpdate()
        {
            return !GuestVacuumActive;
        }

        private static void AfterEconomyResetPrices()
        {
            if (!Hosting || active == null) return;
            active.nextCurrencyRefresh = 0f;
            active.PushMarketBalanceNow();
        }

        internal void PushMarketBalanceNow()
        {
            var scene = SceneContext.Instance;
            if (!IsRunning || !transport.IsListening || scene == null || scene.PlayerState == null) return;
            int currency = scene.PlayerState.GetCurrency();
            if (currency < 0) return;
            lastCurrency = currency;
            nextCurrencyRefresh = Time.realtimeSinceStartup + 5f;
            transport.SendWorld(Balance(scene, currency, session));
        }

        internal static bool RefreshSwitchComponents(GameObject switchObj, SwitchHandler.State state)
        {
            if (switchObj == null) return false;
            var sw = switchObj.GetComponent<WorldStateMasterSwitch>();
            if (sw == null) return false;
            if (SwitchHandlerField != null && SwitchHandlerField.GetValue(sw) == null) return false;
            if (SwitchSetStateForAll == null) return false;
            SwitchSetStateForAll.Invoke(sw, new object[] { state, true });
            return true;
        }

        internal static bool RefreshSlotComponents(GameObject slotObj)
        {
            if (slotObj == null) return false;
            var slot = slotObj.GetComponent<PuzzleSlot>();
            if (slot == null || SlotOnFilledChanged == null) return false;
            SlotOnFilledChanged.Invoke(slot, null);
            return true;
        }

        internal string DescribeEntity(SceneContext scene, long id)
        {
            if (entities == null || scene == null || scene.Player == null || scene.RegionRegistry == null)
                return "no-context";
            return entities.DescribeActor(scene, id, scene.Player.transform.position,
                (byte)scene.RegionRegistry.GetCurrentRegionSetId());
        }
    }
}
