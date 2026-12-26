// Compiled only for the isolated, offline game probes.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Job = ExchangeDirector.OfferType;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private RanchSession boardProbe;
        private bool ProbeExchange(SceneContext scene)
        {
            for (int i=0;i<64 && pair.Available>0;i++)
            {
                System.Net.IPEndPoint remote=null;
                byte[] packet;
                try {packet=pair.Receive(ref remote);}
                catch(System.Net.Sockets.SocketException){continue;}
                if (source && packet[0] == 242)
                {
                    boardProbe.ProbeBoardDone(scene);
                    pairCompleteAt=Time.realtimeSinceStartup+.75f;
                    return true;
                }
                if (source && packet[0] == 243) { boardProbe.StartBoardWire(scene); continue; }
                boardProbe.BoardPacket(packet);
            }
            if (Time.realtimeSinceStartup >= nextPair)
            {
                nextPair = Time.realtimeSinceStartup + .25f;
                if (!source && !boardProbe.BoardReady) PairSend(new byte[]{243});
                if (boardProbe.BoardTick(scene) && !source)
                {
                    for (int i=0;i<3;i++) PairSend(new byte[]{242});
                    pair.Close();
                    EndSmoke(true,"[PAIR] guest confirmed offers, sale and targeted bite");
                }
            }
            return true;
        }

        private IEnumerator ProbeSystems(SceneContext scene)
        {
            var checks = RanchSession.ProbeSystems(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "controls, jump, jobs, guest AI, held attack, coins");
        }
    }

    internal sealed partial class RanchSession
    {
        private sealed class CountRewards : ExchangeDirector.Awarder
        {
            public int awards;
            public void AwardIfType(Job type) { awards++; }
        }

        private int startHealth, startMoney, stage;
        private GameObject producingSlime;
        private bool sawProduction;
        private WorldFrame poseSample;
        private CountRewards rewardCheck = new CountRewards();
        internal bool BoardReady { get { return jobState != null; } }

        internal static RanchSession NewBoardProbe(SceneContext scene, bool host, Action<byte[]> send)
        {
            var test = new RanchSession(new SteamPeerConnections(host,send));
            active = test;
            test.session=45;
            test.lastRegion=(int)scene.RegionRegistry.GetCurrentRegionSetId();
            test.startHealth=scene.PlayerState.GetCurrHealth();
            test.startMoney=scene.PlayerState.GetCurrency();
            if (host)
            {
                var w=scene.GameModel.GetWorldModel();
                w.currOffers.Clear(); w.pendingOfferRancherIds.Clear();
                w.pendingOfferRancherIds.Add(scene.ExchangeDirector.ranchers[0].name);
                var station=UnityEngine.Object.FindObjectsOfType<ExchangeChatActivator>()
                    .First(x=>x.offerTypes.Contains(Job.GENERAL));
                var p=station.transform.position;
                test.poseSample=new WorldFrame { X=p.x, Y=p.y, Z=p.z, Region=(byte)test.lastRegion };
                test.bags[2]=new GuestBag();
                test.avatars[2]=new RemoteAvatar("Board Guest");
                test.avatars[2].Apply(test.poseSample,Time.realtimeSinceStartup);
            }
            else { guestSession=test; GuestVacuumActive=true; }
            return test;
        }
        internal void StartBoardWire(SceneContext scene)
        {
            if (stage>0) return;
            stage=1;
            var peer=avatars[2];
            peer.Apply(poseSample,Time.realtimeSinceStartup);
            var lookup=GameContext.Instance.LookupDirector;
            var slime=SRBehaviour.InstantiateActor(lookup.GetPrefab(Identifiable.Id.PINK_TABBY_LARGO),
                scene.RegionRegistry.GetCurrentRegionSetId(),peer.Position+Vector3.up*3,Quaternion.identity);
            producingSlime=slime;
            var attack=slime.GetComponent<AttackPlayer>();
            attack.damagePerAttack=17;
            AccessTools.Method(typeof(AttackPlayer),"DoDamage").Invoke(attack,new object[]{peer.Hitbox.gameObject,false});
            var receiver=UnityEngine.Object.FindObjectOfType<ScorePlort>();
            var plort=SRBehaviour.InstantiateActor(lookup.GetPrefab(Identifiable.Id.PINK_PLORT),
                scene.RegionRegistry.GetCurrentRegionSetId(),receiver.transform.position,Quaternion.identity);
            var tag=plort.AddComponent<GuestTutorialShot>(); tag.Session=session;tag.Shooter=2;
            AccessTools.Method(typeof(ScorePlort),"OnTriggerEnter").Invoke(receiver,new object[]{plort.GetComponent<Collider>()});
            Emit(CoopAction.Coins,peer.Position,2,Identifiable.GetActorId(slime));
            SyncJobs(scene,Time.realtimeSinceStartup,2);
            Debug.Log("[PAIR] sent bite, native market sale, coin burst, board");
        }
        internal void BoardPacket(byte[] packet)
        {
            if(packet[0]!=CoopFrame.Kind)return;
            Debug.Log("[PAIR] wire " + (CoopAction)packet[1]);
            if ((CoopAction)packet[1]==CoopAction.Effect) sawProduction=true;
            transport.ProbePacket(packet);
            // A duplicate must not charge twice, redeliver or reset a choice.
            transport.ProbePacket(packet);
        }
        internal bool BoardTick(SceneContext scene)
        {
            var w=scene.GameModel.GetWorldModel();
            OfferProbe(scene);
            if(transport.IsListening)
            {
                avatars[2].Apply(poseSample,Time.realtimeSinceStartup);
                if(stage==0 || !w.currOffers.ContainsKey(Job.GENERAL))return false;
                var requests=w.currOffers[Job.GENERAL].requests;
                if(stage==1)
                {
                    AccessTools.Method(typeof(SlimeEat),"Produce").Invoke(producingSlime.GetComponent<SlimeEat>(),
                        new object[]{1,GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_PLORT)});
                    if(!scene.ExchangeDirector.TryAccept(Job.GENERAL,requests[0].id,
                        new ExchangeDirector.Awarder[]{rewardCheck}))throw new Exception("host delivery");
                    stage=2;
                    SyncJobs(scene,Time.realtimeSinceStartup,2);
                }
                else if(stage==2)
                {
                    foreach(var item in requests)
                        while(!item.IsComplete())
                            if(!scene.ExchangeDirector.TryAccept(Job.GENERAL,item.id,
                                new ExchangeDirector.Awarder[]{rewardCheck}))throw new Exception("reward failure");
                    stage=3;
                    SyncJobs(scene,Time.realtimeSinceStartup,2);
                }
                return false;
            }
            if(!BoardReady)return false;
            if(stage==0)
            {
                if(scene.PlayerState.GetCurrHealth()!=startHealth-17 || scene.PlayerState.GetCurrency()!=startMoney || market==null)
                    throw new Exception("guest damage, market or money " + scene.PlayerState.GetCurrHealth()+" / "+
                        scene.PlayerState.GetCurrency()+" / "+market);
                Debug.Log("[PAIR] duplicate hit ignored, guest hp " + scene.PlayerState.GetCurrHealth() + ", coins " + scene.PlayerState.GetCurrency());
                scene.ExchangeDirector.SelectDailyOffer(w.pendingOfferRancherIds[0],true);
                if(w.currOffers.ContainsKey(Job.GENERAL))throw new Exception("guest generated own offer");
                stage=1;
            }
            if (w.currOffers.ContainsKey(Job.GENERAL) && w.currOffers[Job.GENERAL].IsComplete() && !sawProduction)
                throw new Exception("production effect missing");
            return w.currOffers.ContainsKey(Job.GENERAL) && w.currOffers[Job.GENERAL].IsComplete() &&
                scene.PlayerState.GetCurrency()==startMoney;
        }
        private void OfferProbe(SceneContext scene)
        {
            if(Time.realtimeSinceStartup>85f)throw new Exception("job timeout "+stage);
        }
        internal void ProbeBoardDone(SceneContext scene)
        {
            if(rewardCheck.awards!=1 || scene.PlayerState.GetCurrHealth()!=startHealth || scene.PlayerState.GetCurrency()<=startMoney)
                throw new Exception("incorrect host settlement");
            Debug.Log("[PAIR] single reward, host hp "+scene.PlayerState.GetCurrHealth()+", native market balance "+scene.PlayerState.GetCurrency());
        }

        private static void ProbeBoard(SceneContext scene)
        {
            var w = scene.GameModel.GetWorldModel();
            var original = PackJobs(w);
            var d = scene.ExchangeDirector;
            int balance = scene.PlayerState.GetCurrency();
            var check = new CountRewards();
            try
            {
                w.currOffers.Clear();
                w.pendingOfferRancherIds.Clear();
                w.pendingOfferRancherIds.Add(d.ranchers[0].name);
                if (!d.SelectDailyOffer(d.ranchers[0].name, true) || d.SelectDailyOffer(d.ranchers[0].name, true))
                    throw new Exception("daily choice");
                var daily = w.currOffers[Job.GENERAL];
                w.currOffers[Job.OGDEN_RECUR] = (ExchangeDirector.Offer)AccessTools.Method(typeof(ExchangeDirector),
                    "CreateOgdenRecurOffer").Invoke(d, null);
                byte[] board = PackJobs(w);
                if (UnpackJobs(w, board.Take(board.Length - 1).ToArray()) || w.currOffers[Job.GENERAL] != daily)
                    throw new Exception("partial board applied");
                var awards = new ExchangeDirector.Awarder[] { check };
                var id = daily.requests[0].id;
                GuestVacuumActive = true;
                if (d.TryAccept(Job.GENERAL, id, awards)) throw new Exception("client minted delivery");
                GuestVacuumActive = false;
                if (!d.TryAccept(Job.GENERAL, id, awards)) throw new Exception("delivery refused");
                byte[] partial = PackJobs(w);
                if (!UnpackJobs(w, board) || !UnpackJobs(w, partial) || !partial.SequenceEqual(PackJobs(w)) ||
                    w.currOffers[Job.GENERAL].requests[0].progress != 1 ||
                    !double.IsPositiveInfinity(w.currOffers[Job.OGDEN_RECUR].expireTime))
                    throw new Exception("missing board progress");
                foreach (var requested in w.currOffers[Job.GENERAL].requests)
                    while (!requested.IsComplete())
                        if (!d.TryAccept(Job.GENERAL, requested.id, awards)) throw new Exception("incomplete");
                if (d.TryAccept(Job.GENERAL, id, awards) || check.awards != 1) throw new Exception("duplicate reward");
                board = PackJobs(w);
                UnpackJobs(w, board); UnpackJobs(w, board);
                if (check.awards != 1 || scene.PlayerState.GetCurrency()!=balance) throw new Exception("replayed reward");
                Debug.Log("[SYS] board bytes " + board.Length + " requests " + daily.requests.Count + " reward calls " + check.awards);
            }
            finally { GuestVacuumActive = false; UnpackJobs(w, original); }
        }

        internal static IEnumerator ProbeSystems(SceneContext scene)
        {
            var player = scene.Player;
            var input = GameContext.Instance.InputDirector;
            var fp = player.GetComponentInChildren<vp_FPInput>();
            var controller = player.GetComponent<vp_FPController>();
            var guest = new RemoteAvatar("Remote probe");
            var lookup = GameContext.Instance.LookupDirector;
            var zone = scene.RegionRegistry.GetCurrentRegionSetId();
            var now = Time.realtimeSinceStartup;
            while ((scene.TimeDirector.HasPauser() || !controller.Grounded) && Time.realtimeSinceStartup < now + 6f) yield return null;
            Debug.Log("[SYS] jump force " + controller.MotorJumpForce + " hold " + controller.MotorJumpForceHold +
                " mode " + SRInput.Instance.GetInputMode() + " grounded " + controller.Grounded);
            liveTest = true;
            try
            {
                scene.TimeDirector.Pause();
                try
                {
                    input.Update();
                    if (Time.timeScale <= 0 || !InputBlocked || GateMovement(fp) ||
                        SRInput.Instance.GetInputMode() != SRInput.InputMode.PAUSE) throw new Exception("menu focus");
                }
                finally { scene.TimeDirector.Unpause(); }
                yield return null;
                input.Update();
                if (InputBlocked) throw new Exception("menu stayed locked " + SRInput.Instance.GetInputMode());
                Debug.Log("[SYS] PAUSE with world running, DEFAULT restored");
                var journal = Resources.FindObjectsOfTypeAll<JournalEntry>().First(j => j.gameObject.scene.IsValid() && j.uiPrefab != null);
                var terminal = UnityEngine.Object.FindObjectsOfType<UIActivator>().First(a=>a.uiPrefab!=null &&
                    a.uiPrefab.GetComponent<LandPlotUI>()!=null);
                foreach (var opener in new UIActivator[] {journal,terminal})
                {
                    GameObject panel = opener.Activate();
                    yield return null;
                    input.Update();
                    Debug.Log("[SYS] " + panel.name + " mode " + SRInput.Instance.GetInputMode() + " blockers " + Modal);
                    if (!InputBlocked || Time.timeScale<=0 || opener.CanActivate() ||
                        SRInput.Instance.GetInputMode()!=SRInput.InputMode.PAUSE) throw new Exception("modal controls " + panel.name);
                    if (opener==journal && journal.Activate()!=panel) throw new Exception("duplicate journal");
                    AccessTools.Method(typeof(BaseUI),"OnCancelPressed").Invoke(panel.GetComponent<BaseUI>(),null);
                    yield return null; yield return null;
                    input.Update();
                    if (panel!=null || InputBlocked) throw new Exception("panel close " + panel);
                }
                var beacon = Resources.FindObjectsOfTypeAll<MapDataEntry>().First(b=>b.gameObject.scene.IsValid() &&
                    b.hologram!=null && !scene.PlayerState.HasUnlockedMap(b.zone));
                if ((Collider)BeaconCollider.GetValue(beacon)==null) beacon.Start();
                var old = Team(scene,46);
                scene.PlayerState.UnlockMap(beacon.zone);
                if (beacon.hologram.activeSelf || beacon.activeFx.activeSelf || beacon.GetComponent<Collider>().enabled)
                    throw new Exception("beacon remained on");
                ApplyTeam(scene,old);
                if(!beacon.hologram.activeSelf || !beacon.GetComponent<Collider>().enabled) throw new Exception("beacon restore");
                Debug.Log("[SYS] map beacon hologram, fx, collider refreshed");
                fp.enabled = false;
                for (int pass = 0; pass < 4; pass++)
                {
                    liveTest = pass >= 2;
                    for (int t=0;t<20;t++) yield return new WaitForFixedUpdate();
                    float y = player.transform.position.y, high = 0;
                    if (!fp.FPPlayer.Jump.TryStart()) throw new Exception("cannot jump " + pass);
                    for (int t=0;t<80;t++)
                    {
                        yield return new WaitForFixedUpdate();
                        if (t == (pass % 2 == 0 ? 1 : 28)) fp.FPPlayer.Jump.Stop();
                        high = Mathf.Max(high, player.transform.position.y-y);
                    }
                    Debug.Log("[SYS] jump " + pass + " peak " + high);
                }
                fp.enabled = true;
                ProbeBoard(scene);
                var coin = lookup.GetPrefab(Identifiable.Id.LUCKY_SLIME).GetComponent<LuckySlimeProduceCoins>().coinsPrefab;
                int before = scene.PlayerState.GetCurrency();
                var clone = CosmeticCoins(coin, player.transform.position+Vector3.up*2);
                if (clone.GetComponentInChildren<ConvertToCurrency>(true) != null) throw new Exception("coin converter active");
                yield return new WaitForSeconds(.45f);
                if (scene.PlayerState.GetCurrency() != before) throw new Exception("cosmetic coin credited");
                Debug.Log("[SYS] cosmetic coin balance " + before + " -> " + scene.PlayerState.GetCurrency());
                Vector3 point = player.transform.position + Vector3.forward*9 + Vector3.up*3;
                var pose = new WorldFrame { X = point.x, Y = point.y, Z = point.z, Region=(byte)zone };
                var slime = SRBehaviour.InstantiateActor(lookup.GetPrefab(Identifiable.Id.PINK_TABBY_LARGO), zone,
                    point + Vector3.forward*2 + Vector3.up, Quaternion.identity);
                yield return null;
                guest.Apply(pose,Time.realtimeSinceStartup);
                Physics.SyncTransforms();
                guest.Spawns.Sample(scene);
                var body = guest.Hitbox.gameObject;
                if (Identifiable.GetId(body)==Identifiable.Id.PLAYER || scene.Player!=player) throw new Exception("singleton");
                slime.GetComponent<SlimeFeral>().SetFeral();
                var target = slime.GetComponent<GotoPlayer>();
                target.shouldGotoPlayer = true;
                target.extraDrive = 2;
                target.UpdateSearchIds();
                float drive = target.Relevancy(true);
                if (drive<=0 || (GameObject)AccessTools.Field(typeof(GotoPlayer),"target").GetValue(target)!=body)
                    throw new Exception("guest not targeted " + drive);
                var attack = slime.GetComponent<AttackPlayer>();
                if (!attack.DoesAttack(body)) throw new Exception("guest not recognized for bite");
                int hp=scene.PlayerState.GetCurrHealth();
                AccessTools.Method(typeof(AttackPlayer),"DoDamage").Invoke(attack, new object[]{body,false});
                if (scene.PlayerState.GetCurrHealth()!=hp) throw new Exception("host took guest bite");
                var vac=slime.GetComponent<Vacuumable>();
                var gun=player.GetComponentInChildren<WeaponVacuum>();
                bool camera=gun.cameraHeld.activeSelf;
                var grip=slime.AddComponent<GuestLargoGrip>();
                var rb=slime.GetComponent<Rigidbody>();
                rb.position=point+Vector3.up*1.55f+guest.Aim*1.8f;
                Physics.SyncTransforms();
                if(!grip.TryPull(guest,rb,vac) || !vac.isHeld() || PlayerFor(scene,attack)!=body ||
                    gun.cameraHeld.activeSelf!=camera) throw new Exception("hold or camera");
                attack.shouldAttackPlayer=true;
                var mouth = slime.GetComponent<Chomper>();
                Debug.Log("[SYS] new feral ready to bite " + mouth.CanChomp());
                AccessTools.Field(typeof(Chomper),"nextChompTime").SetValue(mouth,0f);
                attack.RegistryUpdate();
                if (!mouth.IsChomping()) throw new Exception("held chomp");
                var bite = AccessTools.Field(typeof(Chomper),"metadata").GetValue(mouth);
                if ((GameObject)AccessTools.Field(bite.GetType(),"gameObject").GetValue(bite)!=body)
                    throw new Exception("wrong bite target");
                mouth.BiteComplete();
                if (scene.PlayerState.GetCurrHealth()!=hp) throw new Exception("held bite damaged host");
                long heldId=Identifiable.GetActorId(slime);
                var hostWorld=new EntityMirrors();
                EntityState heldState=new EntityState();
                Action<byte[]> readGrip = packet =>
                {
                    EntityFrame decoded;
                    if (!EntityFrame.TryDecode(packet,out decoded)) throw new Exception("held packet");
                    foreach (var state in decoded.Records) if (state.Id==heldId) heldState=state;
                };
                hostWorld.BuildSnapshot(scene,45,2,point,readGrip,true,guest);
                if (!heldState.HeldByYou || heldState.PullBlocked) throw new Exception("missing owner confirmation");
                hostWorld.BuildSnapshot(scene,45,3,point,readGrip,true,null);
                if (heldState.HeldByYou || !heldState.PullBlocked) throw new Exception("grip offered to spectator");
                grip.Drop(guest);
                if (vac.isHeld() || gun.cameraHeld.activeSelf!=camera) throw new Exception("drop");
                Debug.Log("[SYS] feral targeted guest, isolated hold and damage, release OK");
                var bag = new GuestBag();
                foreach (var kind in new[] { Identifiable.Id.HEN, Identifiable.Id.CARROT_VEGGIE, Identifiable.Id.PINK_SLIME, Identifiable.Id.PINK_PLORT })
                    if (!bag.Claim(100+(int)kind,kind)) throw new Exception("bag setup");
                if (bag.CanTake(Identifiable.Id.POGO_FRUIT)) throw new Exception("fifth slot");
                var fruit=SRBehaviour.InstantiateActor(lookup.GetPrefab(Identifiable.Id.POGO_FRUIT),zone,
                    point+Vector3.up*1.1f+Vector3.left*1.5f,Quaternion.identity);
                yield return null;
                var fruitId=Identifiable.GetActorId(fruit);
                bag.Changed=Identifiable.Id.NONE;
                var mirrors=new EntityMirrors();
                if(!mirrors.Pull(scene,fruitId,point,bag) || bag.Changed!=Identifiable.Id.NONE ||
                    fruit.GetComponent<Rigidbody>().velocity.x <= 0 || !scene.GameModel.AllActors().ContainsKey(fruitId))
                    throw new Exception("full bag pull");
                Debug.Log("[SYS] full bag pulled fifth item, no pickup");
                var gold=SRBehaviour.InstantiateActor(lookup.GetPrefab(Identifiable.Id.GOLD_SLIME),zone,
                    point+Vector3.right*1.8f+Vector3.up,Quaternion.identity);
                var lucky=SRBehaviour.InstantiateActor(lookup.GetPrefab(Identifiable.Id.LUCKY_SLIME),zone,
                    point+Vector3.left*1.8f+Vector3.up,Quaternion.identity);
                yield return null;
                Physics.SyncTransforms();
                guest.Apply(pose,Time.realtimeSinceStartup);
                GuestSpawns.ClearGuests();
                guest.Spawns.Sample(scene);
                bool goldAway=gold.GetComponent<GoldSlimeFlee>().IsFleeing();
                bool luckyAway=lucky.GetComponent<LuckySlimeFlee>().Relevancy(false)>0f;
                Debug.Log("[SYS] flee gold " + goldAway + " lucky " + luckyAway);
                if (!goldAway || !luckyAway) throw new Exception("guest proximity flee");

                var view=new EntityMirrors();
                heldState.PullBlocked=false;
                var gripFrame=new EntityFrame { Session=45,Sequence=1,Parts=1,Records=new[]{heldState} };
                try
                {
                    view.Receive(gripFrame,scene);
                    view.MarkPull(heldId,Time.realtimeSinceStartup,point);
                    if(view.HoldingConfirmed) throw new Exception("premature grip");
                    heldState.HeldByYou=true;
                    gripFrame.Sequence=2; gripFrame.Records[0]=heldState;
                    view.Receive(gripFrame,scene);
                    if(!view.HoldingConfirmed) throw new Exception("grip not locked");
                    view.BeginLocalLaunch(heldId,Vector3.forward,24,Time.realtimeSinceStartup);
                    if(view.HoldingConfirmed || view.ActiveHeldLarge!=0) throw new Exception("grip stuck");
                }
                finally { view.Clear(); }
                Debug.Log("[SYS] owner-only hold lock, release on launch");
            }
            finally
            {
                fp.enabled = true;
                liveTest = false;
                GuestSpawns.ClearGuests();
                guest.Remove();
            }
        }
    }
}
