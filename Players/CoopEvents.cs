using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private uint emitted, received;
        private bool seenCue;
        private ScorePlort market;
        private static readonly System.Reflection.FieldInfo ScorePlortAccelField =
            AccessTools.Field(typeof(ScorePlort), "accelerationInput");
        private static bool Hosting
        {
            get { return active != null && active.IsRunning && active.transport.IsListening && active.avatars.Count > 0 && active.bags.Count > 0; }
        }
        internal static bool IsHostingSession
        {
            get { return active != null && active.IsRunning && active.transport.IsListening; }
        }

        private static void InstallCoop(Harmony h)
        {
            InstallTargets(h);
            InstallEffects(h);
            SharedDoors.InstallDoors(h);
            InstallDrones(h);
            InstallExtractors(h);
            InstallDepots(h);
            InstallSnares(h);
            InstallToys(h);
            InstallSpecialQuests(h);
            InstallEcology(h);
            InstallZoneControl(h);
            InstallDecorizer(h);
            InstallAdventure(h);
            InstallPlayerSafety(h);
            InstallTempAmmo(h);
            InstallWorld09(h);
            InstallValley09b(h);
            h.Patch(AccessTools.Method(typeof(ScorePlort), "OnTriggerEnter"),
                new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "BeforeSale")),
                new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterSale")));
            Hook(h, typeof(Chomper), "StartChomp", "MouthOpened");
            Hook(h, typeof(SlimeEat), "FinishChomp", "MouthClosed", true);
            h.Patch(AccessTools.Method(typeof(LuckySlimeProduceCoins), "ProduceCoins"),
                new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "BeforeCoins")),
                new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterCoins")));
        }

        private void ResetCoop()
        {
            emitted = received = 0;
            seenCue = false;
            market = null;
            releaseUntilUp = false;
            jobState = null;
            pendingJob = -1;
            requestUntil = 0;
            lastChoice.Clear();
            nextJobs = refreshJobs = 0;
            revision = 0;
            ResetEconomy();
            ResetDrones();
            ResetExtractors();
            ResetDepots();
            ResetSnares();
            ResetToys();
            ResetSpecialQuests();
            ResetEcology();
            ResetZoneControl();
            ResetDecorizer();
            ResetAdventure();
            ResetPlayerSafety();
            ResetTempAmmo();
            ResetWorld09();
            ResetValley09b();
        }

        private void Emit(CoopAction action, Vector3 point, int value, long actor, ulong target = 0)
        {
            byte[] bytes = null;
            foreach (var peer in avatars)
            {
                if ((target != 0 && target != peer.Key) || !bags.ContainsKey(peer.Key) ||
                    !GuestSpawns.Present(peer.Value, Time.realtimeSinceStartup)) continue;
                if (target == 0 && (point - peer.Value.Position).sqrMagnitude > 75f * 75f) continue;
                if (bytes == null)
                    bytes = new CoopFrame { Action = action, Session = session, Region = lastRegion, Sequence = ++emitted,
                        Actor = actor, Value = value, X = point.x, Y = point.y, Z = point.z }.Encode();
                transport.SendWorldSyncTo(peer.Key, bytes);
            }
        }

        private void ReceiveCoop(ulong sender, CoopFrame f)
        {
            var scene = SceneContext.Instance;
            if (!IsRunning || f.Session != session || scene == null || scene.Player == null || Levels.isMainMenu()) return;
            if (transport.IsListening)
            {
                if (f.Action == CoopAction.Knockout) { ClearGuestBag(sender, f); return; }
                if (f.Action == CoopAction.Order) { ReceiveOrder(scene, sender, f); return; }
                if (f.Action == CoopAction.DroneProgram) { ReceiveDroneProgram(scene, sender, f); return; }
                if (f.Action == CoopAction.ExtractorInteract) { ReceiveExtractorInteract(scene, sender, f); return; }
                if (f.Action == CoopAction.DepotAction) { ReceiveDepotAction(scene, sender, f); return; }
                if (f.Action == CoopAction.SnareAction) { ReceiveSnareAction(scene, sender, f); return; }
                if (f.Action == CoopAction.ToyBuy) { ReceiveToyBuy(scene, sender, f); return; }
                if (f.Action == CoopAction.SpecialQuestAction) { ReceiveSpecialQuestAction(scene, sender, f); return; }
                if (f.Action == CoopAction.DecorizerAction) { ReceiveDecorizerAction(scene, sender, f); return; }
                if (f.Action == CoopAction.ValleyAction) { ReceiveValleyAction(scene, sender, f); return; }
                RemoteAvatar peer;
                if (bags.ContainsKey(sender) && avatars.TryGetValue(sender, out peer) &&
                    GuestSpawns.Present(peer, Time.realtimeSinceStartup) && f.Region == lastRegion)
                {
                    if (f.Action == CoopAction.Journal) ReadJournal(scene, peer, f);
                    else ChooseJob(scene, sender, f);
                }
                return;
            }
            if (sender != transport.OwnerId) return;
            if (f.Action == CoopAction.Ledger) { ApplyLedger(scene, f); return; }
            if (f.Action == CoopAction.Receipt) { CompleteOrder(f); return; }
            if (f.Action == CoopAction.Dawn) { JoinSleep(scene, f); return; }
            if (f.Action == CoopAction.Cleared) { ConfirmClear(f); return; }
            if (f.Action == CoopAction.Offers) { ApplyJobs(scene, f); return; }
            if (f.Action == CoopAction.DroneState) { ReceiveDroneState(scene, f); return; }
            if (f.Action == CoopAction.DronePose) { ReceiveDronePose(scene, f); return; }
            if (f.Action == CoopAction.ExtractorState) { ReceiveExtractorState(scene, f); return; }
            if (f.Action == CoopAction.WarpDepotState) { ReceiveDepotState(scene, f); return; }
            if (f.Action == CoopAction.SnareState) { ReceiveSnareState(scene, f); return; }
            if (f.Action == CoopAction.ToyReceipt) { ReceiveToyReceipt(scene, f); return; }
            if (f.Action == CoopAction.AppearanceState) { ReceiveAppearanceState(scene, f); return; }
            if (f.Action == CoopAction.SpecialQuestState) { ReceiveSpecialQuestState(scene, f); return; }
            if (f.Action == CoopAction.EcologyEvent) { ReceiveEcologyEvent(scene, f); return; }
            if (f.Action == CoopAction.ZoneState) { ReceiveZoneState(scene, f); return; }
            if (f.Action == CoopAction.DecorizerState) { ReceiveDecorizerState(scene, f); return; }
            if (f.Action == CoopAction.ValleyState) { ReceiveValleyState(scene, f); return; }
            if (f.Region != (int)scene.RegionRegistry.GetCurrentRegionSetId() || InDifferentWorld ||
                (seenCue && !WorldFrame.IsNewer(f.Sequence, received))) return;
            received = f.Sequence;
            seenCue = true;
            var point = new Vector3(f.X, f.Y, f.Z);
            switch (f.Action)
            {
                case CoopAction.Bite:
                case CoopAction.Burst:
                    ApplyHit(scene, f, point, entities.EventActor(f.Actor));
                    break;
                case CoopAction.Sale:
                    PlaySale(scene, point, f.Actor != 0 && unchecked((ulong)f.Actor) == transport.LocalPlayerId, f.Value);
                    break;
                case CoopAction.Chomp:
                    entities.MouthEvent(f.Actor, f.Value, scene.Player.transform.position);
                    break;
                case CoopAction.Effect:
                    PlayEffect(f, point);
                    break;
                case CoopAction.Coins:
                    scene.TimeDirector.StartCoroutine(PlayCoins(f.Actor, point, f.Value, session));
                    break;
            }
        }

        private struct Sale
        {
            internal int Count, Balance;
            internal Vector3 Point;
            internal long Shooter;
        }
        private static void BeforeSale(Collider __0, int ___soldCount, out Sale __state)
        {
            __state = new Sale { Count = ___soldCount };
            if (!Hosting || __0 == null) return;
            __state.Point = __0.transform.position;
            __state.Balance = SceneContext.Instance.PlayerState.GetCurrency();
            var shot = __0.GetComponent<GuestTutorialShot>();
            if (shot != null && shot.Session == active.session) __state.Shooter = unchecked((long)shot.Shooter);
        }

        private static void AfterSale(int ___soldCount, Sale __state)
        {
            if (Hosting && ___soldCount > __state.Count)
                active.Emit(CoopAction.Sale, __state.Point,
                    SceneContext.Instance.PlayerState.GetCurrency() - __state.Balance, __state.Shooter);
        }

        private void PlaySale(SceneContext scene, Vector3 point, bool local, int amount)
        {
            if (local || amount > 0) MarkGuestMarketTutorialCompleted(scene);
            if (local && scene.TutorialDirector != null) scene.TutorialDirector.OnPlortSold();
            if (amount > 0 && PopupElementsUI.Instance != null)
                PopupElementsUI.Instance.CreateCoinsPopup(amount, PlayerState.CoinsType.NORM);
            if (market == null || (market.transform.position - point).sqrMagnitude > 36f)
            {
                market = null;
                float best = 36f;
                foreach (var station in UnityEngine.Object.FindObjectsOfType<ScorePlort>())
                {
                    float d = (station.transform.position - point).sqrMagnitude;
                    if (d < best) { best = d; market = station; }
                }
            }
            if (market == null) return;
            // V05: Trigger vanilla ScorePlort vac-shoot acceleration on the guest's local market station
            // so consecutive plort sales ramp up firing speed just like single-player.
            if (local && ScorePlortAccelField != null)
            {
                VacAccelerationHelper helper = ScorePlortAccelField.GetValue(market) as VacAccelerationHelper;
                if (helper != null) helper.OnTriggered();
            }
            if (market.ExplosionFX != null) SRBehaviour.SpawnAndPlayFX(market.ExplosionFX, point, Quaternion.identity);
            var audio = market.GetComponent<SECTR_AudioSource>();
            if (audio != null && !Application.isBatchMode) audio.Play();
        }

        private static void MouthOpened(Chomper __instance, Identifiable.Id __1)
        {
            if (Hosting && __instance.GetComponent<Identifiable>() != null)
                active.Emit(CoopAction.Chomp, __instance.transform.position, __1 == Identifiable.Id.PLAYER ? 1 : 0,
                    Identifiable.GetActorId(__instance.gameObject));
        }
        private static void MouthClosed(SlimeEat __instance)
        {
            if (Hosting && __instance.GetComponent<Identifiable>() != null)
                active.Emit(CoopAction.Chomp, __instance.transform.position, 2, Identifiable.GetActorId(__instance.gameObject));
        }

        private static void BeforeCoins(int ___coinSetsProduced, out int __state) { __state = ___coinSetsProduced; }
        private static void AfterCoins(LuckySlimeProduceCoins __instance, int ___coinSetsProduced,
            int ___coinPrefabsLastHit, int __state)
        {
            if (Hosting && ___coinSetsProduced > __state)
                active.Emit(CoopAction.Coins, __instance.transform.position, ___coinPrefabsLastHit,
                    Identifiable.GetActorId(__instance.gameObject));
        }

        private IEnumerator PlayCoins(long actor, Vector3 point, int count, ulong token)
        {
            var prefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.LUCKY_SLIME);
            var lucky = prefab == null ? null : prefab.GetComponent<LuckySlimeProduceCoins>();
            if (lucky == null || lucky.coinsPrefab == null) yield break;
            yield return new WaitForSeconds(.35f);
            for (int i = 0; i < count && session == token && lucky != null; i++)
            {
                var slime = entities.EventActor(actor);
                if (slime != null) point = slime.transform.position;
                CosmeticCoins(lucky.coinsPrefab, point);
                var currency = lucky.coinsPrefab.GetComponentInChildren<ConvertToCurrency>(true);
                if (currency != null && currency.amount > 0)
                    SceneContext.Instance.TimeDirector.StartCoroutine(ShowCoinAmount(currency.amount, currency.delay, token));
                yield return new WaitForSeconds(.1f);
            }
        }

        private IEnumerator ShowCoinAmount(int amount, float delay, ulong token)
        {
            yield return new WaitForSeconds(delay);
            if (session == token && PopupElementsUI.Instance != null)
                PopupElementsUI.Instance.CreateCoinsPopup(amount, PlayerState.CoinsType.NORM);
        }

        // ConvertToCurrency credits money in Awake. Remove it BEFORE enabling the clone.
        internal static GameObject CosmeticCoins(GameObject prefab, Vector3 point)
        {
            var stage = new GameObject("SRMP coin effect");
            stage.SetActive(false);
            stage.transform.position = point;
            var coins = UnityEngine.Object.Instantiate(prefab, stage.transform, false);
            foreach (var converter in coins.GetComponentsInChildren<ConvertToCurrency>(true))
                UnityEngine.Object.DestroyImmediate(converter);
            foreach (var collider in coins.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            UnityEngine.Object.Destroy(stage, 4.25f);
            coins.SetActive(true);
            stage.SetActive(true);
            return coins;
        }
    }
}
