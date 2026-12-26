using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Progress = ProgressDirector.ProgressType;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        // All changes are committed on Unity's host thread. The client supplies
        // the intended purchase and the state it saw, never a price or a reward.
        private sealed class OrderRecord
        {
            internal uint Id;
            internal byte[] Reply;
        }
        private readonly Dictionary<ulong, OrderRecord> orders = new Dictionary<ulong, OrderRecord>();
        private uint nextOrder, pendingOrder;
        private float orderDeadline, clubCooldown;
        private BaseUI orderUI;
        private static readonly UTF8Encoding LocationEncoding = new UTF8Encoding(false,true);

        private static void InstallEconomy(Harmony h)
        {
            Hook(h, typeof(CorporatePartnerUI), "Purchase", "ClubPurchase", true);
            InstallPlots(h);
            InstallScience(h);
        }

        private void ResetEconomy()
        {
            orders.Clear();
            nextOrder = pendingOrder = ledgerId = appliedLedger = 0;
            orderUI = null;
            lastLedger = null;
            orderDeadline = clubCooldown = nextLedger = repeatLedger = 0;
            turn = null;
            ResetTimeRules();
        }

        private void TickEconomy(SceneContext scene, float now, bool host)
        {
            if (host)
            {
                if (bags.Count > 0 && now >= nextLedger) SyncLedger(scene, now, false);
                return;
            }
            if (pendingOrder != 0 && now > orderDeadline)
            {
                pendingOrder = 0;
                orderUI = null;
                Resync();
            }
            if (turn.HasValue && now >= turnDue) SendTurn();
            RetryKnockout(now);
        }

        private bool Order(RanchOrder kind, int item, int expected, string location, BaseUI ui)
        {
            if (!IsSynchronized || InDifferentWorld || pendingOrder != 0 || clearingBag != 0) return false;
            var name = LocationEncoding.GetBytes(location ?? "");
            if (name.Length > 96 || item < 0) return false;
            var data = new byte[name.Length + 4];
            BitConverter.GetBytes(expected).CopyTo(data,0);
            name.CopyTo(data,4);
            if (++nextOrder == 0) nextOrder++;
            pendingOrder = nextOrder;
            orderUI = ui;
            orderDeadline = Time.realtimeSinceStartup + 5f;
            transport.SendWorldSync(new CoopFrame { Action = CoopAction.Order, Session = session, Region = lastRegion,
                Sequence = pendingOrder, Value = (int)kind, Actor = item, Data = data }.Encode());
            return true;
        }

        private void ReceiveOrder(SceneContext scene, ulong sender, CoopFrame frame)
        {
            if (!bags.ContainsKey(sender)) return;
            OrderRecord prior;
            if (orders.TryGetValue(sender,out prior) && !WorldFrame.IsNewer(frame.Sequence,prior.Id))
            {
                if (prior.Id == frame.Sequence && prior.Reply != null) transport.SendWorldSyncTo(sender,prior.Reply);
                return;
            }
            var record = new OrderRecord { Id = frame.Sequence };
            orders[sender] = record;
            var kind = (RanchOrder)frame.Value;
            int result = 0;
            RemoteAvatar peer;
            if (frame.Region == lastRegion && avatars.TryGetValue(sender,out peer) &&
                GuestSpawns.Present(peer, Time.realtimeSinceStartup))
            {
                try
                {
                    string key = LocationEncoding.GetString(frame.Data,4,frame.Data.Length-4);
                    int expected = BitConverter.ToInt32(frame.Data,0);
                    int item = (int)frame.Actor;
                    if (kind == RanchOrder.Club) result = CommitClub(scene,item);
                    else if (kind == RanchOrder.Sleep) result = RequestDawn(scene,item) ? 1 : 0;
                    else if (kind >= RanchOrder.Build && kind <= RanchOrder.ClearCrop)
                        result = CommitPlot(scene,peer,kind,item,expected,key);
                    else result = CommitScience(scene,peer,kind,item,expected,key);
                }
                catch (DecoderFallbackException) { return; }
                catch (Exception ex) { SyncErrors++; Debug.LogException(ex); }
            }
            // Send authoritative values even for a rejected or stale order.
            nextPlots = nextWorldState = 0f;
            if (result == 1 && kind >= RanchOrder.Build && kind <= RanchOrder.ClearCrop)
                plots.SendChanged(scene,transport,session,false);
            SyncLedger(scene,Time.realtimeSinceStartup,true);
            record.Reply = new CoopFrame { Action = CoopAction.Receipt, Session = session, Region = lastRegion,
                Sequence = frame.Sequence, Actor = frame.Value, Value = result }.Encode();
            transport.SendWorldSyncTo(sender,record.Reply);
        }

        private void CompleteOrder(CoopFrame f)
        {
            if (pendingOrder == 0 || f.Sequence != pendingOrder) return;
            var ui = orderUI;
            pendingOrder = 0;
            orderUI = null;
            if (ui == null || !ui.isActiveAndEnabled) return;
            if (f.Value != 1)
            {
                ui.PlayErrorCue();
                if (f.Value == 2) ui.Error("e.insuf_coins");
                if (ui is CorporatePartnerUI) ((CorporatePartnerUI)ui).RebuildUI();
                if (ui is LandPlotUI || ui is PlaceGadgetUI) ui.Close();
                return;
            }
            if (ui is CorporatePartnerUI)
            {
                var club = (CorporatePartnerUI)ui;
                club.RebuildUI();
                AccessTools.Method(typeof(CorporatePartnerUI),"PlayPurchaseCue").Invoke(club,null);
                club.PlayPurchaseFX();
            }
            else if (ui is FabricateGadgetUI)
            {
                AccessTools.Method(typeof(FabricateGadgetUI),"PlayPurchaseCue").Invoke(ui,null);
                ui.ClearStatus();
            }
            else if (ui is LandPlotUI && (RanchOrder)f.Actor == RanchOrder.Upgrade)
            {
                AccessTools.Method(typeof(LandPlotUI),"PlayPurchaseUpgradeCue").Invoke(ui,null);
                var menu = ui.GetComponentInChildren<PurchaseUI>();
                if (menu != null) menu.PlayPurchaseFX();
            }
            else if (!(ui is RanchHouseUI))
            {
                if (ui is GadgetBlueprintUI || (ui is PlaceGadgetUI && (RanchOrder)f.Actor == RanchOrder.Place))
                    AccessTools.Method(ui.GetType(),"PlayPurchaseCue").Invoke(ui,null);
                ui.Close();
            }
        }

        private static bool ClubPurchase(CorporatePartnerUI __instance, bool ___waitForPedia)
        {
            if (!Live || ___waitForPedia) return true;
            var scene = SceneContext.Instance;
            int rank = scene.ProgressDirector.GetProgress(Progress.CORPORATE_PARTNER);
            if (rank < 0 || rank >= __instance.ranks.Length || !scene.RanchDirector.IsPartnerUnlocked()) return false;
            if (!GuestVacuumActive)
                return active == null || Time.realtimeSinceStartup >= active.clubCooldown;
            guestSession.Order(RanchOrder.Club,rank+1,0,null,__instance);
            return false;
        }

        private static CorporatePartnerUI.RankEntry[] ClubRanks()
        {
            // The house prefab carries the complete, version-specific price table
            // even if the host is exploring away from the ranch.
            foreach (var ui in Resources.FindObjectsOfTypeAll<CorporatePartnerUI>())
                if (ui != null && ui.ranks != null && ui.ranks.Length > 0) return ui.ranks;
            return null;
        }

        private int CommitClub(SceneContext scene, int target)
        {
            int rank = scene.ProgressDirector.GetProgress(Progress.CORPORATE_PARTNER);
            if (!scene.RanchDirector.IsPartnerUnlocked() || target != rank + 1 || target < 1) return 0;
            var ranks = ClubRanks();
            if (ranks == null || target > ranks.Length) return 0;
            int cost = ranks[target - 1].cost;
            if (cost < 0 || scene.PlayerState.GetCurrency() < cost) return 2;
            scene.PlayerState.SpendCurrency(cost);
            scene.ProgressDirector.AddProgress(Progress.CORPORATE_PARTNER);
            ClubUnlocks(scene,target);
            scene.AchievementsDirector.AddToStat(AchievementsDirector.IntStat.REWARD_LEVELS,1);
            clubCooldown = Time.realtimeSinceStartup + .35f;
            RefreshClub();
            if (Director != null && !Director.IsLoadingGame() && !Director.SaveAllNow())
                Debug.LogWarning("[SRMP] 7Zee purchase applied, immediate save unavailable");
            return 1;
        }

        private static void ClubUnlocks(SceneContext scene,int rank)
        {
            if (rank >= 5) scene.PediaDirector.UnlockWithoutPopup(PediaDirector.Id.CHROMA);
            if (rank >= 8) scene.PediaDirector.UnlockWithoutPopup(PediaDirector.Id.SLIME_TOYS);
        }

        private static void RefreshClub()
        {
            foreach (var store in UnityEngine.Object.FindObjectsOfType<CorporatePartnerUI>()) store.RebuildUI();
            foreach (var house in UnityEngine.Object.FindObjectsOfType<RanchHouseUI>()) house.OnButtonsEnabled();
        }
    }
}
