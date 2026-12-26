using System;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;
using UpgradePlot = LandPlot.Upgrade;
using Kind = LandPlot.Id;
using Progress = ProgressDirector.ProgressType;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private static void InstallPlots(Harmony h)
        {
            Hook(h,typeof(LandPlotUI),"BuyPlot","BuyPlot",true);
            Hook(h,typeof(LandPlotUI),"Upgrade","ImprovePlot",true);
            // The original Demolish methods spend money BEFORE calling Replace.
            foreach (var type in new[] {typeof(CorralUI),typeof(GardenUI),typeof(CoopUI),
                typeof(SiloUI),typeof(PondUI),typeof(IncineratorUI)})
                Hook(h,type,"Demolish","DemolishPlot",true);
            Hook(h,typeof(GardenUI),"ClearCrop","ClearPlant",true);
        }

        private static bool BuyPlot(LandPlotUI __instance,LandPlotUI.PlotPurchaseItem __0)
        {
            if (!GuestVacuumActive) return true;
            if (__0 != null && __0.plotPrefab != null)
                SubmitPlot(__instance,RanchOrder.Build,(int)__0.plotPrefab.GetComponent<LandPlot>().typeId);
            return false;
        }
        private static bool ImprovePlot(LandPlotUI __instance,UpgradePlot __0)
        {
            return SubmitPlot(__instance,RanchOrder.Upgrade,(int)__0);
        }
        private static bool DemolishPlot(LandPlotUI __instance) { return SubmitPlot(__instance,RanchOrder.Demolish,0); }
        private static bool ClearPlant(GardenUI __instance) { return SubmitPlot(__instance,RanchOrder.ClearCrop,0); }

        private static int PlotStamp(LandPlotModel plot)
        {
            return (int)plot.typeId | ((int)plot.attachedId << 4) | ((int)RanchPlots.UpgradesOf(plot) << 12);
        }
        private static bool SubmitPlot(LandPlotUI ui,RanchOrder kind,int item)
        {
            if (!GuestVacuumActive) return true;
            var scene = SceneContext.Instance;
            string key = RanchWorldSync.FindPlotKey(scene,RanchWorldSync.GetPlot(ui));
            if (!string.IsNullOrEmpty(key))
                guestSession.Order(kind,item,PlotStamp(scene.GameModel.GetLandPlotModel(key)),key,ui);
            return false;
        }

        private static LandPlotUI PlotMenu(LandPlot plot)
        {
            foreach (var terminal in plot.GetComponentsInChildren<UIActivator>(true))
            {
                var menu = terminal.uiPrefab == null ? null : terminal.uiPrefab.GetComponent<LandPlotUI>();
                if (menu != null) return menu;
            }
            return null;
        }
        private static LandPlotUI.PurchaseItem PlotItem(SceneContext scene, LandPlotUI menu, LandPlotModel model,
            RanchOrder order, int item)
        {
            if (order == RanchOrder.Build)
            {
                if (!(menu is EmptyPlotUI) || model.typeId != Kind.EMPTY || item <= (int)Kind.EMPTY || item > (int)Kind.INCINERATOR)
                    return null;
                foreach (var field in typeof(EmptyPlotUI).GetFields())
                {
                    if (field.FieldType != typeof(LandPlotUI.PlotPurchaseItem)) continue;
                    var entry = (LandPlotUI.PlotPurchaseItem)field.GetValue(menu);
                    if (entry != null && entry.plotPrefab != null && (int)entry.plotPrefab.GetComponent<LandPlot>().typeId == item)
                        return entry;
                }
                return null;
            }
            if (model.typeId == Kind.EMPTY) return null;
            if (order == RanchOrder.Demolish)
            {
                if (menu is CorralUI && !scene.TutorialDirector.IsCompletedOrDisabled(TutorialDirector.Id.SHOOTING) &&
                    !scene.GameModeConfig.GetModeSettings().assumeExperiencedUser) return null;
                var field = menu.GetType().GetField("demolish");
                return field == null ? null : field.GetValue(menu) as LandPlotUI.PlotPurchaseItem;
            }
            if (order == RanchOrder.ClearCrop)
                return menu is GardenUI && (int)model.attachedId != 0 ? ((GardenUI)menu).clearCrop : null;
            if (order != RanchOrder.Upgrade || item < 1 || item > (int)UpgradePlot.DELUXE_COOP) return null;
            var upgrade = (UpgradePlot)item;
            if (model.upgrades.Contains(upgrade)) return null;
            var c = menu as CorralUI;
            var g = menu as GardenUI;
            var coop = menu as CoopUI;
            var silo = menu as SiloUI;
            switch (upgrade)
            {
                case UpgradePlot.WALLS: return c != null ? c.walls : coop != null ? coop.walls : null;
                case UpgradePlot.FEEDER: return c != null ? c.feeder : coop != null ? coop.feeder : null;
                case UpgradePlot.AIR_NET: return c == null ? null : c.airNet;
                case UpgradePlot.PLORT_COLLECTOR: return c == null ? null : c.plortCollector;
                case UpgradePlot.SOLAR_SHIELD: return c == null ? null : c.solarShield;
                case UpgradePlot.MUSIC_BOX: return c == null ? null : c.musicBox;
                case UpgradePlot.STORAGE2: return silo == null ? null : silo.storage2;
                case UpgradePlot.STORAGE3: return silo != null && model.upgrades.Contains(UpgradePlot.STORAGE2) ? silo.storage3 : null;
                case UpgradePlot.STORAGE4: return silo != null && model.upgrades.Contains(UpgradePlot.STORAGE3) ? silo.storage4 : null;
                case UpgradePlot.VITAMIZER: return coop == null ? null : coop.vitamizer;
                case UpgradePlot.DELUXE_COOP: return coop != null && scene.ProgressDirector.GetProgress(Progress.MOCHI_REWARDS)>=2 ? coop.deluxe : null;
                case UpgradePlot.ASH_TROUGH: return menu is IncineratorUI ? ((IncineratorUI)menu).ashTrough : null;
                case UpgradePlot.SOIL: return g == null ? null : g.soil;
                case UpgradePlot.SPRINKLER: return g == null ? null : g.sprinkler;
                case UpgradePlot.SCARESLIME: return g == null ? null : g.scareslime;
                case UpgradePlot.MIRACLE_MIX: return g != null && scene.ProgressDirector.GetProgress(Progress.OGDEN_REWARDS)>=1 ? g.miracleMix : null;
                case UpgradePlot.DELUXE_GARDEN: return g != null && scene.ProgressDirector.GetProgress(Progress.OGDEN_REWARDS)>=2 ? g.deluxe : null;
                default: return null;
            }
        }

        private static int CommitPlot(SceneContext scene,RemoteAvatar buyer,RanchOrder kind,int item,int expected,string key)
        {
            LandPlotModel m;
            if (!scene.GameModel.AllLandPlots().TryGetValue(key,out m) || !RanchPlots.IsLoaded(m) || PlotStamp(m)!=expected) return 0;
            var plot = RanchPlots.Current(m);
            if (plot == null || plot.typeId != m.typeId || (plot.transform.position-buyer.Position).sqrMagnitude > 400f) return 0;
            var menu = PlotMenu(plot);
            if (menu == null) return 0;
            var entry = PlotItem(scene,menu,m,kind,item);
            if (entry == null || entry.cost < 0) return 0;
            if (entry.cost > scene.PlayerState.GetCurrency()) return 2;
            var building = entry as LandPlotUI.PlotPurchaseItem;
            var site = plot.transform.parent.GetComponent<LandPlotLocation>();
            if (building != null && (site == null || building.plotPrefab == null)) return 0;
            foreach (var ui in UnityEngine.Object.FindObjectsOfType<LandPlotUI>())
                if (RanchWorldSync.GetPlot(ui) == plot) ui.Close();
            if (building != null) site.Replace(plot,building.plotPrefab);
            else if (kind == RanchOrder.Upgrade) plot.AddUpgrade((UpgradePlot)item);
            else plot.DestroyAttached();
            scene.PlayerState.SpendCurrency(entry.cost);
            return 1;
        }
    }
}
