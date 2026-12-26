// Offline tests, compiled only with -PairTest and run using disposable profiles.
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Progress = ProgressDirector.ProgressType;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeEconomy(SceneContext scene)
        {
            var args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args,"-srmp-pair");
            bool dual = Array.IndexOf(args,"-srmp-economy-pair") >= 0;
            if (dual)
            {
                source = args[ix+1]=="host";
                int port = int.Parse(args[ix+2]);
                pair = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback,source?port:port+1));
                pair.Connect(System.Net.IPAddress.Loopback,source?port+1:port);
            }
            var checks = dual ? RanchSession.TestEcoPair(scene,source,PairSend,pair) : RanchSession.TestEconomy(scene,resumeSmoke);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false,ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[ECO] " + (resumeSmoke ? "reload" : "economy, time and inventory"));
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifyEco(bool result,string label)
        {
            if (!result) throw new Exception("[ECO] " + label);
            Debug.Log("[ECO] OK " + label);
        }

        private void MoveBuyer(Vector3 pos)
        {
            avatars[2].Apply(new WorldFrame { X=pos.x,Y=pos.y,Z=pos.z,Region=(byte)lastRegion },Time.realtimeSinceStartup);
        }

        private static RanchSession EcoSession(SceneContext scene,bool host,Action<byte[]> send)
        {
            var test = new RanchSession(new SteamPeerConnections(host,send));
            active = test;
            test.session = 45;
            test.lastRegion = (int)scene.RegionRegistry.GetCurrentRegionSetId();
            GuestVacuumActive = !host;
            guestSession = host ? null : test;
            if (host)
            {
                test.bags[2] = GuestBag.All[2] = new GuestBag();
                test.avatars[2] = new RemoteAvatar("Shopper");
                test.MoveBuyer(scene.Player.transform.position);
            }
            else
            {
                test.link.Acknowledge();
                test.link.SetSnapshot(Time.realtimeSinceStartup);
            }
            return test;
        }

        internal static IEnumerator TestEcoPair(SceneContext scene,bool host,Action<byte[]> send,System.Net.Sockets.UdpClient socket)
        {
            var test = EcoSession(scene,host,send);
            var progress = scene.ProgressDirector;
            var player = scene.GameModel.GetPlayerModel();
            var time = scene.TimeDirector;
            var native = ClubRanks();
            const int initial = 2000000;
            const Gadget.Id device = Gadget.Id.EXTRACTOR_PUMP_NOVICE;
            var def=GameContext.Instance.LookupDirector.GetGadgetDefinition(device);
            int goal = initial - native[0].cost - def.blueprintCost;
            var land=scene.GameModel.AllLandPlots().Where(x=>x.Value.typeId==LandPlot.Id.EMPTY && RanchPlots.IsLoaded(x.Value))
                .OrderBy(x=>x.Key,StringComparer.Ordinal).First();
            Vector3 buyerPos=RanchPlots.Current(land.Value).transform.position;
            var terminal=(EmptyPlotUI)PlotMenu(RanchPlots.Current(land.Value));
            var gardenPrefab=terminal.garden.plotPrefab.GetComponent<LandPlot>();
            var gardenMenu=(GardenUI)PlotMenu(gardenPrefab);
            int finalMoney=goal-terminal.garden.cost-gardenMenu.soil.cost-gardenMenu.demolish.cost;
            GardenUI garden=null;
            if (host)
            {
                player.currency = initial;
                progress.SetUniqueProgress(Progress.CORPORATE_PARTNER_UNLOCK);
                var m = scene.GameModel.GetGadgetsModel();
                m.blueprints.Remove(device);
                m.availBlueprints.Add(device);
                foreach (var cost in def.craftCosts) m.craftMatCounts[cost.id]=cost.amount;
                test.bags[2].Claim(88,Identifiable.Id.HEN);
                scene.PlayerState.Ammo.MaybeAddToSlot(Identifiable.Id.POGO_FRUIT,null);
            }
            int state = 0, dawn = (int)Math.Round(time.GetNextDawn());
            double before = 0;
            float next=0;
            CorporatePartnerUI store = null;
            while (true)
            {
                float now = Time.realtimeSinceStartup;
                if (host) test.MoveBuyer(buyerPos);
                while (socket.Available>0)
                {
                    System.Net.IPEndPoint remote = null;
                    byte[] packet;
                    try { packet = socket.Receive(ref remote); }
                    catch (System.Net.Sockets.SocketException) { continue; }
                    if (host && packet[0]==241) { test.SyncLedger(scene,now,true); continue; }
                    if (host && packet[0]==242)
                    {
                        VerifyEco(progress.GetProgress(Progress.CORPORATE_PARTNER)==1 && player.currency==finalMoney &&
                            scene.GadgetDirector.GetGadgetCount(device)==1,"host sees single charge and one pump");
                        VerifyEco(test.bags[2].Snapshot(45).All(x=>x.Count==0) &&
                            scene.PlayerState.Ammo.GetCount(Identifiable.Id.POGO_FRUIT)==1,"host keeps own inventory");
                        VerifyEco(!LockOnDeath.Instance.Locked() && !time.IsFastForwarding() &&
                            time.WorldTime()>=dawn && time.WorldTime()-dawn<2400,"host shares one dawn");
                        yield return new WaitForSeconds(.8f);
                        yield break;
                    }
                    if (!host && packet[0]==PlotFrame.Kind)
                    {
                        PlotFrame frame;
                        if (!PlotFrame.TryDecode(packet,out frame)) throw new Exception("plot decode");
                        test.ReceivePlot(frame);
                        continue;
                    }
                    if(packet[0]!=CoopFrame.Kind)continue;
                    var action=(CoopAction)packet[1];
                    Debug.Log("[ECO] received "+action);
                    test.transport.ProbePacket(packet);
                    test.transport.ProbePacket(packet);
                }
                if (!host)
                {
                    test.RetryKnockout(now);
                    if (state==0 && test.appliedLedger==0 && now>=next)
                    {
                        send(new byte[]{241}); next=now+.25f;
                    }
                    if (state==0 && test.appliedLedger>0)
                    {
                        VerifyEco(player.currency==initial && scene.RanchDirector.IsPartnerUnlocked(),"guest initial balance and unlock");
                        store = UnityEngine.Object.Instantiate(Resources.FindObjectsOfTypeAll<CorporatePartnerUI>().First());
                        store.Purchase();
                        store.Purchase();
                        VerifyEco(test.pendingOrder!=0 && progress.GetProgress(Progress.CORPORATE_PARTNER)==0 && player.currency==initial,"guest waits for host");
                        state=1;
                    }
                    else if (state==1 && test.pendingOrder==0)
                    {
                        VerifyEco(progress.GetProgress(Progress.CORPORATE_PARTNER)==1 && player.currency==initial-native[0].cost
                            && store.currRankNumberText.text=="1","guest purchase and live rank label");
                        store.Close();
                        var shop=UnityEngine.Object.Instantiate(Resources.FindObjectsOfTypeAll<GadgetBlueprintUI>().First());
                        shop.BuyBlueprint(device);
                        VerifyEco(test.pendingOrder!=0,"guest requests blueprint");
                        state=2;
                    }
                    else if (state==2 && test.pendingOrder==0)
                    {
                        var lab=UnityEngine.Object.Instantiate(Resources.FindObjectsOfTypeAll<FabricateGadgetUI>().First());
                        lab.Fabricate(device);
                        VerifyEco(scene.GadgetDirector.HasBlueprint(device) && player.currency==goal &&
                            test.pendingOrder!=0,"guest blueprint and fabrication");
                        state=3;
                    }
                    else if (state==3 && test.pendingOrder==0)
                    {
                        VerifyEco(scene.GadgetDirector.GetGadgetCount(device)==1 &&
                            def.craftCosts.All(x=>scene.GadgetDirector.GetRefineryCount(x.id)==0),"guest inventory and material cost");
                        UnityEngine.Object.FindObjectOfType<FabricateGadgetUI>().Close();
                        var empty=RanchPlots.Current(land.Value).GetComponentInChildren<UIActivator>().Activate().GetComponent<EmptyPlotUI>();
                        empty.BuyGarden();
                        VerifyEco(test.pendingOrder!=0 && player.currency==goal,"guest build waits for host");
                        state=6;
                    }
                    else if(state==6 && test.pendingOrder==0)
                    {
                        VerifyEco(land.Value.typeId==LandPlot.Id.GARDEN && player.currency==goal-terminal.garden.cost,"guest garden built");
                        garden=RanchPlots.Current(land.Value).GetComponentInChildren<UIActivator>().Activate().GetComponent<GardenUI>();
                        garden.UpgradeSoil();
                        VerifyEco(test.pendingOrder!=0,"guest orders soil");
                        state=7;
                    }
                    else if(state==7 && test.pendingOrder==0)
                    {
                        VerifyEco(land.Value.upgrades.Contains(LandPlot.Upgrade.SOIL) && garden!=null,"upgrade keeps menu open");
                        garden.Demolish();
                        VerifyEco(test.pendingOrder!=0 && player.currency==finalMoney+gardenMenu.demolish.cost,"demolition awaits host");
                        state=8;
                    }
                    else if(state==8 && test.pendingOrder==0)
                    {
                        VerifyEco(land.Value.typeId==LandPlot.Id.EMPTY && player.currency==finalMoney,"guest demolition charged once");
                        var house = UnityEngine.Object.Instantiate(Resources.FindObjectsOfTypeAll<RanchHouseUI>().First());
                        house.SleepUntilMorning();
                        VerifyEco(test.pendingOrder!=0 && !time.IsFastForwarding(),"guest sleep waits for host");
                        state=4;
                    }
                    else if (state==4 && test.pendingOrder==0 && !LockOnDeath.Instance.Locked())
                    {
                        VerifyEco(time.WorldTime()>=dawn && time.WorldTime()-dawn<150,"guest reached same dawn");
                        UnityEngine.Object.FindObjectOfType<RanchHouseUI>().Close();
                        before=time.WorldTime();
                        scene.PlayerState.Ammo.MaybeAddToSlot(Identifiable.Id.HEN,null);
                        scene.Player.GetComponent<PlayerDeathHandler>().OnDeath(DeathHandler.Source.SLIME_ATTACK_PLAYER,scene.Player,"probe");
                        VerifyEco(test.clearingBag!=0,"guest reports fall");
                        state=5;
                    }
                    else if (state==5 && test.clearingBag==0 && !LockOnDeath.Instance.Locked())
                    {
                        VerifyEco(!time.IsFastForwarding() && time.WorldTime()-before<1800 && player.currency==finalMoney &&
                            scene.PlayerState.Ammo.GetCount(Identifiable.Id.HEN)==0,"guest death without time or coin loss");
                        for(int i=0;i<3;i++) send(new byte[]{242});
                        yield break;
                    }
                }
                yield return null;
            }
        }

        internal static IEnumerator TestEconomy(SceneContext scene,bool resume)
        {
            var model = scene.GameModel;
            var player = model.GetPlayerModel();
            var progress = scene.ProgressDirector;
            var gadgets = model.GetGadgetsModel();
            var time = scene.TimeDirector;
            const Gadget.Id device = Gadget.Id.EXTRACTOR_PUMP_NOVICE;
            if (resume)
            {
                VerifyEco(progress.GetProgress(Progress.CORPORATE_PARTNER) == 28 && scene.RanchDirector.IsPartnerUnlocked(),"reload rank 28");
                VerifyEco(scene.PediaDirector.IsUnlocked(PediaDirector.Id.CHROMA) && scene.PediaDirector.IsUnlocked(PediaDirector.Id.SLIME_TOYS),"reload color and toy entries");
                VerifyEco(scene.GadgetDirector.HasBlueprint(device),"reload blueprint");
                VerifyEco(GuestBag.All.ContainsKey(2) && GuestBag.All[2].Snapshot(45).Single(x=>x.Count>0).Species==(short)Identifiable.Id.HEN,"reload guest bag");
                yield break;
            }
            var wire = new List<byte[]>();
            var host = EcoSession(scene,true,wire.Add);
            var ranks = ClubRanks();
            VerifyEco(ranks!=null && ranks.Length>=8, "native price list "+(ranks==null?0:ranks.Length));
            VerifyEco(host.CommitClub(scene,1)==0,"locked club");
            progress.SetUniqueProgress(Progress.CORPORATE_PARTNER_UNLOCK);
            player.currency=0;
            VerifyEco(host.CommitClub(scene,1)==2 && progress.GetProgress(Progress.CORPORATE_PARTNER)==0,"no credit");
            player.currency=20000000;
            for (int n=1;n<=ranks.Length;n++)
            {
                int cash = player.currency;
                VerifyEco(host.CommitClub(scene,n)==1 && host.CommitClub(scene,n)==0 &&
                    player.currency==cash-ranks[n-1].cost && progress.GetProgress(Progress.CORPORATE_PARTNER)==n,"rank "+n+" paid once");
            }

            VerifyEco(host.CommitClub(scene,ranks.Length+1)==0,"maximum level");
            var plot = model.AllLandPlots().First(x=>x.Value.typeId==LandPlot.Id.EMPTY && RanchPlots.IsLoaded(x.Value));
            var root = RanchPlots.Current(plot.Value);
            var customer = host.avatars[2];
            host.MoveBuyer(root.transform.position);
            var menu = PlotMenu(root);
            VerifyEco(menu is EmptyPlotUI,"loaded empty terminal");
            int stamp = PlotStamp(plot.Value);
            var entry = PlotItem(scene,menu,plot.Value,RanchOrder.Build,(int)LandPlot.Id.GARDEN);
            int money=player.currency;
            VerifyEco(CommitPlot(scene,customer,RanchOrder.Build,(int)LandPlot.Id.GARDEN,stamp,plot.Key)==1 &&
                player.currency==money-entry.cost,"build garden");
            yield return null;
            var garden=model.GetLandPlotModel(plot.Key);
            int soil=(int)LandPlot.Upgrade.SOIL;
            VerifyEco(CommitPlot(scene,customer,RanchOrder.Upgrade,soil,stamp,plot.Key)==0,"stale garden stamp");
            VerifyEco(CommitPlot(scene,customer,RanchOrder.Upgrade,soil,PlotStamp(garden),plot.Key)==1 &&
                garden.upgrades.Contains(LandPlot.Upgrade.SOIL),"soil upgrade");
            var removal=PlotItem(scene,PlotMenu(RanchPlots.Current(garden)),garden,RanchOrder.Demolish,0);
            money=player.currency;
            VerifyEco(CommitPlot(scene,customer,RanchOrder.Demolish,0,PlotStamp(garden),plot.Key)==1 &&
                model.GetLandPlotModel(plot.Key).typeId==LandPlot.Id.EMPTY && player.currency==money-removal.cost,"demolish paid");

            var def=GameContext.Instance.LookupDirector.GetGadgetDefinition(device);
            foreach(var kind in new[]{ LandPlot.Id.CORRAL, LandPlot.Id.COOP, LandPlot.Id.POND, LandPlot.Id.INCINERATOR, LandPlot.Id.SILO })
            {
                var land=model.GetLandPlotModel(plot.Key);
                VerifyEco(CommitPlot(scene,customer,RanchOrder.Build,(int)kind,PlotStamp(land),plot.Key)==1,"build "+kind);
                yield return null;
                land=model.GetLandPlotModel(plot.Key);
                if (kind==LandPlot.Id.SILO)
                {
                    var slot = land.siloAmmo[SiloStorage.StorageType.NON_SLIMES].slots;
                    slot[0]=new Ammo.Slot(Identifiable.Id.POGO_FRUIT,7);
                    var original = RanchPlots.Current(land);
                    VerifyEco(RanchPlots.Apply(scene,new PlotFrame { Session=45, Type=(byte)kind,
                        Location=plot.Key, Upgrades=1u<<(int)LandPlot.Upgrade.STORAGE2 }),"silo upgrade received");
                    VerifyEco(original==RanchPlots.Current(land) &&
                        land.siloAmmo[SiloStorage.StorageType.NON_SLIMES].slots[0].count==7,"silo kept 7 fruit");
                }
                if(kind==LandPlot.Id.CORRAL && !scene.TutorialDirector.IsCompletedOrDisabled(TutorialDirector.Id.SHOOTING))
                {
                    VerifyEco(CommitPlot(scene,customer,RanchOrder.Demolish,0,PlotStamp(land),plot.Key)==0,"tutorial protects corral");
                    RanchPlots.Apply(scene,new PlotFrame{ Session=45, Type=(byte)LandPlot.Id.EMPTY,Location=plot.Key });
                }
                else VerifyEco(CommitPlot(scene,customer,RanchOrder.Demolish,0,PlotStamp(land),plot.Key)==1,"demolish "+kind);
                yield return null;
            }
            gadgets.blueprints.Remove(device);
            gadgets.availBlueprints.Add(device);
            money=player.currency;
            VerifyEco(CommitScience(scene,customer,RanchOrder.Blueprint,(int)device,0,"")==1 &&
                player.currency==money-def.blueprintCost && CommitScience(scene,customer,RanchOrder.Blueprint,(int)device,0,"")==0,"buy blueprint");
            VerifyEco(CommitScience(scene,customer,RanchOrder.Fabricate,(int)device,0,"")==0,"insufficient refinery");
            foreach(var cost in def.craftCosts) gadgets.craftMatCounts[cost.id]=cost.amount;
            VerifyEco(CommitScience(scene,customer,RanchOrder.Fabricate,(int)device,0,"")==1 && gadgets.gadgets[device]==1 &&
                def.craftCosts.All(c=>gadgets.craftMatCounts[c.id]==0),"native recipe");
            var site=model.AllGadgetSites().First(x=>x.Value.transform!=null && x.Value.transform.gameObject.activeInHierarchy &&
                x.Value.attached==null && scene.GadgetDirector.CanPlaceGadget(x.Value.transform.GetComponent<GadgetSite>(),device));
            host.MoveBuyer(site.Value.transform.position+Vector3.forward);
            VerifyEco(CommitScience(scene,customer,RanchOrder.Place,(int)device,0,site.Key)==1 && site.Value.attached!=null &&
                scene.GadgetDirector.GetGadgetCount(device)==0,"place pump");
            yield return null;
            host.MoveBuyer(site.Value.transform.position+Vector3.forward);
            VerifyEco(host.TurnGadget(scene,2,new WorldSyncFrame{Location=site.Key,Value=(int)device,Extra=719}) &&
                RanchWorldSync.Angle(site.Value)==719,"rotate pump");
            host.worldSync.ReceiveHostState(scene,new WorldSyncFrame{Action=WorldSyncAction.GadgetSite,Location=site.Key,Value=(int)device,Extra=2503});
            VerifyEco(RanchWorldSync.Angle(site.Value)==2503,"mirror pump rotation");
            VerifyEco(CommitScience(scene,customer,RanchOrder.Remove,(int)device,0,site.Key)==1 && site.Value.attached==null,"remove pump");
            bool unlocked;
            int rank;
            var mirror=new MonomiPark.SlimeRancher.DataModel.GadgetsModel();
            VerifyEco(DecodeLedger(PackLedger(scene),mirror,out unlocked,out rank) && unlocked && rank==28 && mirror.blueprints.Contains(device),"complete ledger");

            int dawn=(int)Math.Round(time.GetNextDawn());
            VerifyEco(host.RequestDawn(scene,dawn) && !host.RequestDawn(scene,dawn),"one sleep");
            float limit=Time.realtimeSinceStartup+20f;
            while(LockOnDeath.Instance.Locked() && Time.realtimeSinceStartup<limit) yield return null;
            VerifyEco(!LockOnDeath.Instance.Locked() && Math.Abs(time.WorldTime()-dawn)<150 && !host.RequestDawn(scene,dawn),"wake at dawn");

            var guest=host.bags[2];
            guest.Claim(2,Identifiable.Id.POGO_FRUIT);
            var fall=new CoopFrame { Action=CoopAction.Knockout,Sequence=1,Session=45 }.Encode();
            host.transport.ProbePacket(fall);
            VerifyEco(guest.Snapshot(45).All(x=>x.Count==0),"guest bag cleared");
            guest.Claim(3,Identifiable.Id.HEN);
            host.transport.ProbePacket(fall);
            VerifyEco(guest.Snapshot(45).Any(x=>x.Count==1),"late duplicate ignored");
            var ammo=scene.PlayerState.Ammo;
            ammo.MaybeAddToSlot(Identifiable.Id.HEN,null);
            money=player.currency;
            double before=time.WorldTime();
            var death=scene.Player.GetComponent<PlayerDeathHandler>();
            death.OnDeath(DeathHandler.Source.SLIME_ATTACK_PLAYER,scene.Player,"probe");
            scene.PlayerState.SpendCurrency(9,true);
            yield return new WaitForSeconds(6.1f);
            VerifyEco(!LockOnDeath.Instance.Locked() && !time.IsFastForwarding() && time.WorldTime()-before<1800 &&
                player.currency==money && ammo.GetCount(Identifiable.Id.HEN)==0 && guest.Snapshot(45).Any(x=>x.Count==1),"host death isolated");
            VerifyEco(Director.SaveAllNow(),"save after purchases");
        }
    }
}
