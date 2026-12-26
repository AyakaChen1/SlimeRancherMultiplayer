using HarmonyLib;
using UnityEngine;
using MonomiPark.SlimeRancher.DataModel;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private WorldSyncFrame? turn;
        private float turnDue;

        internal static bool Turning(string key)
        {
            return guestSession != null && guestSession.turn.HasValue && guestSession.turn.Value.Location == key;
        }

        private static void Rotated(GadgetSite __instance)
        {
            var guest = guestSession;
            if (!GuestVacuumActive || guest == null || !guest.IsSynchronized || !__instance.HasAttached()) return;
            GadgetSiteModel site;
            if (!SceneContext.Instance.GameModel.AllGadgetSites().TryGetValue(__instance.id,out site)) return;
            // Coalesce continuous stick movement into one absolute rotation.
            if (guest.turn.HasValue && !Turning(__instance.id)) guest.SendTurn();
            guest.turn = new WorldSyncFrame { Session=guest.session, Action=WorldSyncAction.RequestGadgetTurn,
                Value=(int)__instance.GetAttachedId(), Location=__instance.id, Extra=RanchWorldSync.Angle(site) };
            guest.turnDue = Time.realtimeSinceStartup + .12f;
        }

        private void SendTurn()
        {
            var bytes = turn.Value.Encode();
            turn = null;
            if (bytes != null) transport.SendWorldSync(bytes);
        }

        private bool TurnGadget(SceneContext scene,ulong sender,WorldSyncFrame f)
        {
            RemoteAvatar peer;
            GadgetSiteModel site;
            if (!avatars.TryGetValue(sender,out peer) || !GuestSpawns.Present(peer,Time.realtimeSinceStartup) ||
                !scene.GameModel.AllGadgetSites().TryGetValue(f.Location,out site) || site == null || site.transform == null ||
                (site.transform.position-peer.Position).sqrMagnitude > 144f || site.attached == null ||
                (int)site.attached.ident != f.Value || site.attached.transform == null) return false;
            site.attached.transform.localRotation = Quaternion.Euler(0f,f.Extra*.1f,0f);
            nextWorldState = 0;
            return true;
        }

        private static void InstallScience(Harmony h)
        {
            Hook(h,typeof(GadgetSite),"OnRotateCW","Rotated");
            Hook(h,typeof(GadgetSite),"OnRotateCCW","Rotated");
            Hook(h,typeof(GadgetBlueprintUI),"BuyBlueprint","BuyBlueprint",true);
            Hook(h,typeof(FabricateGadgetUI),"Fabricate","Fabricate",true);
            Hook(h,typeof(PlaceGadgetUI),"Place","PlaceDevice",true);
            Hook(h,typeof(PlaceGadgetUI),"PickUp","PackDevice",true);
            Hook(h,typeof(PlaceGadgetUI),"Demolish","RemoveDevice",true);
            Hook(h,typeof(PlaceGadgetUI),"DemolishPair","RemoveLinked",true);
        }

        private static bool BuyBlueprint(GadgetBlueprintUI __instance,Gadget.Id __0)
        {
            if (!GuestVacuumActive) return true;
            guestSession.Order(RanchOrder.Blueprint,(int)__0,0,null,__instance);
            return false;
        }
        private static bool Fabricate(FabricateGadgetUI __instance,Gadget.Id __0)
        {
            if (!GuestVacuumActive) return true;
            guestSession.Order(RanchOrder.Fabricate,(int)__0,0,null,__instance);
            return false;
        }
        private static bool PlaceDevice(PlaceGadgetUI __instance, GadgetSite ___site, Gadget.Id __0)
        {
            if (!GuestVacuumActive) return true;
            if (___site != null && !___site.HasAttached())
                guestSession.Order(RanchOrder.Place,(int)__0,0,___site.id,__instance);
            return false;
        }
        private static bool PackDevice(PlaceGadgetUI __instance,GadgetSite ___site)
        {
            return DeviceRemoval(__instance,___site,RanchOrder.PickUp);
        }
        private static bool RemoveDevice(PlaceGadgetUI __instance,GadgetSite ___site)
        {
            return DeviceRemoval(__instance,___site,RanchOrder.Remove);
        }
        private static bool RemoveLinked(PlaceGadgetUI __instance,GadgetSite ___site)
        {
            return DeviceRemoval(__instance,___site,RanchOrder.RemovePair);
        }
        private static bool DeviceRemoval(PlaceGadgetUI ui,GadgetSite site,RanchOrder command)
        {
            if (!GuestVacuumActive) return true;
            if (site != null && site.HasAttached())
                guestSession.Order(command,(int)site.GetAttachedId(),0,site.id,ui);
            return false;
        }

        private static int CommitScience(SceneContext scene,RemoteAvatar peer,RanchOrder kind,int item,int expected,string key)
        {
            var id = (Gadget.Id)item;
            var lookup = GameContext.Instance.LookupDirector;
            var science = scene.GadgetDirector;
            if (id == Gadget.Id.NONE || !lookup.HasGadgetDefinition(id) || expected != 0 ||
                !scene.GameModeConfig.GetModeSettings().blueprintsEnabled) return 0;
            var def = lookup.GetGadgetDefinition(id);
            if (def == null || def.prefab == null) return 0;
            if (kind == RanchOrder.Blueprint)
            {
                if (!science.IsBlueprintUnlocked(id) || def.blueprintCost < 0) return 0;
                if (scene.PlayerState.GetCurrency() < def.blueprintCost) return 2;
                if (!science.AddBlueprint(id)) return 0;
                scene.PlayerState.SpendCurrency(def.blueprintCost);
                foreach (var shop in UnityEngine.Object.FindObjectsOfType<GadgetBlueprintUI>()) shop.RebuildUI();
                return 1;
            }
            if (kind == RanchOrder.Fabricate)
            {
                if (!science.HasBlueprint(id) || !science.CanAddGadget(def) || def.craftCosts == null ||
                    !science.TryToSpendFromRefinery(def.craftCosts)) return 0;
                science.AddGadget(id);
                if (def.buyInPairs) science.AddGadget(id);
                scene.AchievementsDirector.AddToStat(AchievementsDirector.GameIntStat.FABRICATED_GADGETS,1);
                foreach (var shop in UnityEngine.Object.FindObjectsOfType<FabricateGadgetUI>()) shop.BuildUI();
                return 1;
            }

            GadgetSiteModel model;
            if (string.IsNullOrEmpty(key) || !scene.GameModel.AllGadgetSites().TryGetValue(key,out model) ||
                model == null || model.transform == null ||
                (peer.Position - model.transform.position).sqrMagnitude > 144f) return 0;
            var site = model.transform.GetComponent<GadgetSite>();
            if (site == null || !site.gameObject.activeInHierarchy) return 0;
            if (kind == RanchOrder.Place)
            {
                if (site.HasAttached() || model.attached != null || science.GetGadgetCount(id) < 1 ||
                    !science.CanPlaceGadget(site,id)) return 0;
                var placed = scene.GameModel.InstantiateGadget(def.prefab,model);
                if (placed == null || model.attached == null) return 0;
                var direction = peer.Position - model.transform.position;
                direction.y = 0;
                if (direction.sqrMagnitude > .001f) placed.transform.rotation = Quaternion.LookRotation(direction);
                science.SpendGadget(id);
                return 1;
            }
            if (!site.HasAttached() || site.GetAttachedId() != id) return 0;
            if (kind == RanchOrder.RemovePair)
            {
                if (!site.DestroysLinkedPairOnRemoval()) return 0;
                site.DestroyAttachedWithPair();
                return 1;
            }
            if (site.DestroysLinkedPairOnRemoval()) return 0;
            if (kind == RanchOrder.PickUp && !site.DestroysOnRemoval())
            {
                site.DestroyAttached();
                science.AddGadget(id);
                return 1;
            }
            if (kind != RanchOrder.Remove || (!site.DestroysOnRemoval() && !GordoSnare.HasSnaredGordo(site))) return 0;
            site.DestroyAttached();
            return 1;
        }
    }
}
