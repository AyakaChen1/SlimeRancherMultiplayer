using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal static class SharedDoors
    {
        private static readonly FieldInfo DoorObject = AccessTools.Field(typeof(AccessDoorModel), "gameObj");
        private static readonly FieldInfo DoorPurchaseField = AccessTools.Field(typeof(AccessDoor), "doorPurchase");
        private static readonly FieldInfo DoorLinkedField = AccessTools.Field(typeof(AccessDoor), "linkedDoors");
        private static readonly FieldInfo PurchaseCostField = AccessTools.Field(typeof(AccessDoor.DoorPurchaseItem), "cost");
        private static readonly FieldInfo DoorUiDoorField = AccessTools.Field(typeof(AccessDoorUI), "door");
        private static readonly FieldInfo SessionActiveField = AccessTools.Field(typeof(RanchSession), "active");

        internal static void InstallDoors(Harmony h)
        {
            if (h == null) return;
            MethodInfo unlockMethod = AccessTools.Method(typeof(AccessDoorUI), "UnlockDoor");
            if (unlockMethod != null)
                h.Patch(unlockMethod, prefix: new HarmonyMethod(AccessTools.Method(typeof(SharedDoors), "HostDoorUnlock")));
            MethodInfo setDoorMethod = AccessTools.Method(typeof(AccessDoorUI), "SetAccessDoor", new[] { typeof(AccessDoor) });
            if (setDoorMethod != null)
                h.Patch(setDoorMethod, prefix: new HarmonyMethod(AccessTools.Method(typeof(SharedDoors), "GuestSetAccessDoor")));
            MethodInfo gateMethod = AccessTools.Method(typeof(SlimeGateActivator), "Activate");
            if (gateMethod != null)
                h.Patch(gateMethod, prefix: new HarmonyMethod(AccessTools.Method(typeof(SharedDoors), "HostGateActivate")));
        }

        private static bool IsActiveHost()
        {
            if (RanchSession.GuestVacuumActive || SessionActiveField == null) return false;
            RanchSession session = SessionActiveField.GetValue(null) as RanchSession;
            return session != null && session.IsRunning;
        }

        private static bool HostDoorUnlock(AccessDoorUI __instance)
        {
            if (!IsActiveHost()) return true;
            AccessDoor door = RanchWorldSync.GetDoor(__instance);
            SceneContext scene = SceneContext.Instance;
            if (door != null && !string.IsNullOrEmpty(door.id) && scene != null && scene.PlayerState != null)
            {
                if (door.CurrState == AccessDoor.State.LOCKED && GetPurchaseCost(door) > 0)
                    return true;
                TryUnlockOrOpen(scene, door.id);
            }
            if (__instance != null) __instance.Close();
            return false;
        }

        private static bool GuestSetAccessDoor(AccessDoorUI __instance, AccessDoor door)
        {
            if (!RanchSession.GuestVacuumActive) return true;
            if (door == null || door.CurrState != AccessDoor.State.CLOSED) return true;
            if (DoorUiDoorField != null && __instance != null)
                DoorUiDoorField.SetValue(__instance, door);
            RanchSession.GuestDoorUnlock(__instance);
            SceneContext scene = SceneContext.Instance;
            if (scene != null && scene.PediaDirector != null)
                scene.PediaDirector.ShowPedia(door.lockedRegionId);
            return false;
        }

        private static bool HostGateActivate(SlimeGateActivator __instance)
        {
            if (!IsActiveHost()) return true;
            AccessDoor door = RanchWorldSync.GetGateDoor(__instance);
            SceneContext scene = SceneContext.Instance;
            if (door != null && !string.IsNullOrEmpty(door.id) && scene != null)
                TryUnlockOrOpen(scene, door.id);
            return false;
        }

        internal static bool TryUnlockOrOpen(SceneContext scene, string location)
        {
            if (scene == null || scene.GameModel == null || scene.PlayerState == null || string.IsNullOrEmpty(location))
                return false;

            AccessDoorModel doorModel;
            if (!scene.GameModel.AllDoors().TryGetValue(location, out doorModel) || doorModel == null)
                return false;

            if (doorModel.state == AccessDoor.State.OPEN)
                return false;

            AccessDoor door = GetDoor(doorModel);
            if (door == null)
                return false;

            if (doorModel.state == AccessDoor.State.CLOSED)
            {
                door.CurrState = AccessDoor.State.OPEN;
                SaveAfterDoorChange();
                return true;
            }

            if (doorModel.state != AccessDoor.State.LOCKED)
                return false;

            int cost = GetPurchaseCost(door);
            if (cost > 0)
            {
                if (scene.PlayerState.GetCurrency() < cost) return false;
                scene.PlayerState.SpendCurrency(cost);
                OpenAndLinkDoors(door);
                SaveAfterDoorChange();
                return true;
            }

            if (!IsSlimeGate(door))
                return false;

            if (scene.PlayerState.GetKeys() <= 0) return false;
            if (!RanchSession.AllowDupe && !scene.PlayerState.SpendKey()) return false;
            OpenAndLinkDoors(door);
            if (scene.AchievementsDirector != null)
                scene.AchievementsDirector.AddToStat(AchievementsDirector.IntStat.OPENED_SLIME_GATES, 1);
            SaveAfterDoorChange();
            return true;
        }

        internal static AccessDoor GetDoor(AccessDoorModel model)
        {
            if (model == null || DoorObject == null) return null;
            GameObject doorObj = DoorObject.GetValue(model) as GameObject;
            return doorObj == null ? null : doorObj.GetComponent<AccessDoor>();
        }

        internal static int GetPurchaseCost(AccessDoor door)
        {
            if (door == null || DoorPurchaseField == null) return 0;
            object purchase = DoorPurchaseField.GetValue(door);
            if (purchase == null || PurchaseCostField == null) return 0;
            return (int)PurchaseCostField.GetValue(purchase);
        }

        internal static bool IsSlimeGate(AccessDoor door)
        {
            if (door == null) return false;
            SlimeGateActivator[] local = door.GetComponentsInChildren<SlimeGateActivator>(true);
            for (int i = 0; i < local.Length; i++)
                if (local[i] != null && RanchWorldSync.GetGateDoor(local[i]) == door) return true;
            SlimeGateActivator[] parent = door.GetComponentsInParent<SlimeGateActivator>(true);
            for (int i = 0; i < parent.Length; i++)
                if (parent[i] != null && RanchWorldSync.GetGateDoor(parent[i]) == door) return true;
            SlimeGateActivator[] all = UnityEngine.Object.FindObjectsOfType<SlimeGateActivator>();
            for (int i = 0; i < all.Length; i++)
                if (all[i] != null && RanchWorldSync.GetGateDoor(all[i]) == door) return true;
            return false;
        }

        private static void OpenAndLinkDoors(AccessDoor door)
        {
            door.CurrState = AccessDoor.State.OPEN;
            if (DoorLinkedField == null) return;
            AccessDoor[] linked = DoorLinkedField.GetValue(door) as AccessDoor[];
            if (linked == null) return;
            for (int i = 0; i < linked.Length; i++)
            {
                AccessDoor other = linked[i];
                if (other != null && other.CurrState == AccessDoor.State.LOCKED)
                    other.CurrState = AccessDoor.State.CLOSED;
            }
        }

        private static void SaveAfterDoorChange()
        {
            AutoSaveDirector director = GameContext.Instance == null ? null : GameContext.Instance.AutoSaveDirector;
            if (director != null && !director.IsLoadingGame() && !director.SaveAllNow())
                Debug.LogWarning("[SRMP] Door state applied, immediate save unavailable");
        }
    }
}
