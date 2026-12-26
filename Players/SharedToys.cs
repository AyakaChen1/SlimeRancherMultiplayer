using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private const int CorporateToysUnlockLevel = 8;
        private const float ToyEjectForce = 25f;
        private const float MaxToyShopDistance = 25f;
        private const float ToyBuyCooldownSeconds = 0.25f;

        private const int ToyReceiptRejected = 0;
        private const int ToyReceiptSuccess = 1;
        private const int ToyReceiptInsufficientFunds = 2;
        private const int ToyReceiptLocked = 3;

        private static bool applyingHostAppearance;

        private readonly Dictionary<ulong, uint> lastToyBuySeqByPeer = new Dictionary<ulong, uint>();
        private uint toyBuySequence;
        private uint toyReceiptSequence;
        private uint appearanceSequence;
        private uint lastAppearanceSeq;
        private bool hasReceivedAppearance;
        private bool appearanceDirty;
        private byte[] lastAppearanceSent;
        private float nextToyBuyAllowedAt;

        internal static void InstallToys(Harmony h)
        {
            if (h == null) return;

            MethodInfo buyToyMethod = AccessTools.Method(typeof(ToyShopUI), "BuyToy",
                new Type[] { typeof(Identifiable.Id), typeof(int) });
            if (buyToyMethod != null)
                h.Patch(buyToyMethod,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "BeforeToyBuy")));

            MethodInfo selectColorMethod = AccessTools.Method(typeof(ColorShopUI), "SelectPalette",
                new Type[] { typeof(RanchDirector.PaletteType), typeof(RanchDirector.Palette) });
            if (selectColorMethod != null)
                h.Patch(selectColorMethod,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "BeforeColorShopSelect")));

            MethodInfo modelSelectPalette = AccessTools.Method(typeof(RanchModel), "SelectPalette",
                new Type[] { typeof(RanchDirector.PaletteType), typeof(RanchDirector.Palette) });
            if (modelSelectPalette != null)
                h.Patch(modelSelectPalette,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "BeforeRanchModelSelectPalette")),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterRanchModelSelectPalette")));

            MethodInfo updateSlimeAppearance = AccessTools.Method(typeof(SlimeAppearanceDirector), "UpdateChosenSlimeAppearance",
                new Type[] { typeof(SlimeDefinition), typeof(SlimeAppearance) });
            if (updateSlimeAppearance != null)
                h.Patch(updateSlimeAppearance,
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterUpdateChosenSlimeAppearance")));
        }

        private static bool BeforeToyBuy(ToyShopUI __instance, Identifiable.Id toyId)
        {
            if (!GuestVacuumActive) return true;
            if (active == null || !active.IsRunning || active.transport == null || active.transport.IsListening)
                return false;

            float now = Time.realtimeSinceStartup;
            if (now < active.nextToyBuyAllowedAt)
                return false;
            active.nextToyBuyAllowedAt = now + ToyBuyCooldownSeconds;

            SceneContext scene = SceneContext.Instance;
            if (scene == null || scene.Player == null)
                return false;

            Vector3 spawnPos = __instance != null && __instance.ejectionPoint != null
                ? __instance.ejectionPoint.transform.position
                : scene.Player.transform.position + scene.Player.transform.forward;
            Vector3 forward = __instance != null
                ? __instance.transform.forward
                : scene.Player.transform.forward;
            int regionSetId = __instance != null
                ? (int)__instance.regionSetId
                : (scene.RegionRegistry != null ? (int)scene.RegionRegistry.GetCurrentRegionSetId() : 0);

            ToyBuyPayload payload = new ToyBuyPayload
            {
                IdentCode = (int)toyId,
                RegionSetId = regionSetId < 0 ? 0 : regionSetId,
                SpawnX = spawnPos.x,
                SpawnY = spawnPos.y,
                SpawnZ = spawnPos.z,
                ForwardX = forward.x,
                ForwardY = forward.y,
                ForwardZ = forward.z
            };
            byte[] encoded = payload.Encode();
            if (encoded == null) return false;

            if (++active.toyBuySequence == 0) active.toyBuySequence++;
            byte[] packet = new CoopFrame
            {
                Action = CoopAction.ToyBuy,
                Session = active.session,
                Region = regionSetId < 0 ? 0 : regionSetId,
                Sequence = active.toyBuySequence,
                Data = encoded
            }.Encode();
            if (packet != null)
                active.transport.SendWorldSyncTo(active.transport.OwnerId, packet);

            return false;
        }

        private static bool BeforeColorShopSelect()
        {
            if (!GuestVacuumActive) return true;
            if (active != null)
                active.Status = "Only the host can change shared ranch chroma / 仅房主可切换共享配色";
            return false;
        }

        private static bool BeforeRanchModelSelectPalette()
        {
            if (!GuestVacuumActive || applyingHostAppearance) return true;
            // Allow vanilla initialization before the host's first snapshot arrives.
            if (active != null && active.hasReceivedAppearance) return false;
            return true;
        }

        private static void AfterRanchModelSelectPalette()
        {
            if (IsHostingSession && active != null && !applyingHostAppearance)
            {
                active.appearanceDirty = true;
                SceneContext scene = SceneContext.Instance;
                if (scene != null)
                    active.SendAppearance(scene, false, null);
            }
        }

        private static void AfterUpdateChosenSlimeAppearance()
        {
            if (IsHostingSession && active != null && !applyingHostAppearance)
                active.appearanceDirty = true;
        }

        private void ResetToyPeer(ulong peer)
        {
            lastToyBuySeqByPeer.Remove(peer);
        }

        private void ResetToys()
        {
            lastToyBuySeqByPeer.Clear();
            toyBuySequence = 0;
            toyReceiptSequence = 0;
            appearanceSequence = 0;
            lastAppearanceSeq = 0;
            hasReceivedAppearance = false;
            appearanceDirty = false;
            lastAppearanceSent = null;
            nextToyBuyAllowedAt = 0f;
            applyingHostAppearance = false;
        }

        private void SendAppearance(SceneContext scene, bool refresh, ulong? target)
        {
            if (scene == null || scene.GameModel == null || transport == null || !transport.IsListening)
                return;

            RanchModel ranchModel = scene.GameModel.GetRanchModel();
            AppearancesModel appearancesModel = scene.GameModel.GetAppearancesModel();

            PaletteSelectionEntry[] palettes;
            if (ranchModel != null && ranchModel.selectedPalettes != null && ranchModel.selectedPalettes.Count > 0)
            {
                List<KeyValuePair<RanchDirector.PaletteType, RanchDirector.Palette>> sortedPalettes =
                    ranchModel.selectedPalettes.OrderBy(delegate(KeyValuePair<RanchDirector.PaletteType, RanchDirector.Palette> kv) { return (int)kv.Key; }).ToList();
                palettes = new PaletteSelectionEntry[sortedPalettes.Count];
                for (int i = 0; i < sortedPalettes.Count; i++)
                {
                    palettes[i] = new PaletteSelectionEntry
                    {
                        TypeCode = (int)sortedPalettes[i].Key,
                        PaletteCode = (int)sortedPalettes[i].Value
                    };
                }
            }
            else
            {
                palettes = new PaletteSelectionEntry[0];
            }

            SlimeAppearanceEntry[] slimes;
            if (appearancesModel != null && appearancesModel.selections != null && appearancesModel.selections.Count > 0)
            {
                List<KeyValuePair<Identifiable.Id, SlimeAppearance.AppearanceSaveSet>> sortedSlimes =
                    appearancesModel.selections.OrderBy(delegate(KeyValuePair<Identifiable.Id, SlimeAppearance.AppearanceSaveSet> kv) { return (int)kv.Key; }).ToList();
                slimes = new SlimeAppearanceEntry[sortedSlimes.Count];
                for (int i = 0; i < sortedSlimes.Count; i++)
                {
                    slimes[i] = new SlimeAppearanceEntry
                    {
                        IdentCode = (int)sortedSlimes[i].Key,
                        SaveSetCode = (int)sortedSlimes[i].Value
                    };
                }
            }
            else
            {
                slimes = new SlimeAppearanceEntry[0];
            }

            AppearanceStatePayload payload = new AppearanceStatePayload
            {
                Palettes = palettes,
                Slimes = slimes
            };
            byte[] encoded = payload.Encode();
            if (encoded == null) return;

            bool unicast = target.HasValue;
            if (!unicast && !refresh && !appearanceDirty && lastAppearanceSent != null && lastAppearanceSent.SequenceEqual(encoded))
                return;

            if (++appearanceSequence == 0) appearanceSequence++;
            byte[] packet = new CoopFrame
            {
                Action = CoopAction.AppearanceState,
                Session = session,
                Region = lastRegion,
                Sequence = appearanceSequence,
                Data = encoded
            }.Encode();
            if (packet == null) return;

            if (unicast)
            {
                transport.SendWorldSyncTo(target.Value, packet);
            }
            else
            {
                lastAppearanceSent = encoded;
                appearanceDirty = false;
                transport.SendWorldSync(packet);
            }
        }

        private void ReceiveAppearanceState(SceneContext scene, CoopFrame frame)
        {
            if (scene == null || scene.GameModel == null || frame.Session != session)
                return;

            AppearanceStatePayload payload;
            if (!AppearanceStatePayload.TryDecode(frame.Data, out payload))
            {
                SyncErrors++;
                return;
            }

            if (hasReceivedAppearance && !WorldFrame.IsNewer(frame.Sequence, lastAppearanceSeq))
                return;
            lastAppearanceSeq = frame.Sequence;
            hasReceivedAppearance = true;

            applyingHostAppearance = true;
            try
            {
                RanchModel ranchModel = scene.GameModel.GetRanchModel();
                if (ranchModel != null && payload.Palettes != null)
                {
                    for (int i = 0; i < payload.Palettes.Length; i++)
                    {
                        PaletteSelectionEntry entry = payload.Palettes[i];
                        if (!Enum.IsDefined(typeof(RanchDirector.PaletteType), entry.TypeCode) ||
                            !Enum.IsDefined(typeof(RanchDirector.Palette), entry.PaletteCode))
                            continue;
                        RanchDirector.PaletteType pType = (RanchDirector.PaletteType)entry.TypeCode;
                        RanchDirector.Palette pVal = (RanchDirector.Palette)entry.PaletteCode;
                        RanchDirector.Palette existing;
                        if (!ranchModel.selectedPalettes.TryGetValue(pType, out existing) || existing != pVal)
                            ranchModel.SelectPalette(pType, pVal);
                    }
                }

                if (scene.SlimeAppearanceDirector != null && payload.Slimes != null)
                {
                    SlimeAppearanceDirector appearanceDir = scene.SlimeAppearanceDirector;
                    for (int i = 0; i < payload.Slimes.Length; i++)
                    {
                        SlimeAppearanceEntry entry = payload.Slimes[i];
                        if (!Enum.IsDefined(typeof(Identifiable.Id), entry.IdentCode) ||
                            !Enum.IsDefined(typeof(SlimeAppearance.AppearanceSaveSet), entry.SaveSetCode))
                            continue;
                        Identifiable.Id slimeId = (Identifiable.Id)entry.IdentCode;
                        SlimeDefinition slimeDef = appearanceDir.SlimeDefinitions == null
                            ? null
                            : appearanceDir.SlimeDefinitions.GetSlimeByIdentifiableId(slimeId);
                        if (slimeDef == null) continue;
                        SlimeAppearance targetAppearance = slimeDef.GetAppearanceForSet((SlimeAppearance.AppearanceSaveSet)entry.SaveSetCode);
                        if (targetAppearance == null) continue;
                        if (appearanceDir.GetChosenSlimeAppearance(slimeDef) != targetAppearance)
                            appearanceDir.UpdateChosenSlimeAppearance(slimeDef, targetAppearance);
                    }
                }
            }
            finally
            {
                applyingHostAppearance = false;
            }
        }

        private bool ReceiveToyBuy(SceneContext scene, ulong sender, CoopFrame frame)
        {
            if (scene == null || scene.PlayerState == null || scene.ProgressDirector == null ||
                GameContext.Instance == null || GameContext.Instance.LookupDirector == null ||
                GameContext.Instance.ToyDirector == null || transport == null || !transport.IsListening)
                return false;

            if (frame.Session != session || frame.Sequence == 0)
                return false;

            RemoteAvatar peer;
            if (!bags.ContainsKey(sender) || !avatars.TryGetValue(sender, out peer) ||
                !GuestSpawns.Present(peer, Time.realtimeSinceStartup))
                return false;

            uint prevSeq;
            if (lastToyBuySeqByPeer.TryGetValue(sender, out prevSeq) && !WorldFrame.IsNewer(frame.Sequence, prevSeq))
                return false;
            lastToyBuySeqByPeer[sender] = frame.Sequence;

            ToyBuyPayload payload;
            if (!ToyBuyPayload.TryDecode(frame.Data, out payload))
            {
                SyncErrors++;
                SendToyReceipt(sender, frame.Sequence, ToyReceiptRejected);
                return false;
            }

            if (!Enum.IsDefined(typeof(Identifiable.Id), payload.IdentCode) ||
                !Enum.IsDefined(typeof(RegionRegistry.RegionSetId), payload.RegionSetId))
            {
                SendToyReceipt(sender, frame.Sequence, ToyReceiptRejected);
                return false;
            }

            int partnerLevel = scene.ProgressDirector.GetProgress(ProgressDirector.ProgressType.CORPORATE_PARTNER);
            if (partnerLevel < CorporateToysUnlockLevel)
            {
                SendToyReceipt(sender, frame.Sequence, ToyReceiptLocked);
                return false;
            }

            Identifiable.Id toyId = (Identifiable.Id)payload.IdentCode;
            bool purchaseable = false;
            foreach (Identifiable.Id allowedId in GameContext.Instance.ToyDirector.GetPurchaseableToys())
            {
                if (allowedId == toyId)
                {
                    purchaseable = true;
                    break;
                }
            }
            if (!purchaseable)
            {
                SendToyReceipt(sender, frame.Sequence, ToyReceiptLocked);
                return false;
            }

            ToyDefinition toyDef = GameContext.Instance.LookupDirector.GetToyDefinition(toyId);
            if (toyDef == null || toyDef.Cost < 0)
            {
                SendToyReceipt(sender, frame.Sequence, ToyReceiptRejected);
                return false;
            }

            GameObject prefab = GameContext.Instance.LookupDirector.GetPrefab(toyId);
            if (prefab == null)
            {
                SendToyReceipt(sender, frame.Sequence, ToyReceiptRejected);
                return false;
            }

            Vector3 spawnPos;
            Quaternion spawnRot = Quaternion.identity;
            Vector3 ejectDir = new Vector3(payload.ForwardX, payload.ForwardY, payload.ForwardZ);
            if (ejectDir.sqrMagnitude > 0.0001f) ejectDir.Normalize();
            else ejectDir = Vector3.forward;

            if (!ResolveToySpawn(peer.Position, payload, out spawnPos, out spawnRot, ref ejectDir))
            {
                SendToyReceipt(sender, frame.Sequence, ToyReceiptRejected);
                return false;
            }

            int cost = toyDef.Cost;
            if (scene.PlayerState.GetCurrency() < cost)
            {
                SendToyReceipt(sender, frame.Sequence, ToyReceiptInsufficientFunds);
                return false;
            }

            GameObject spawned = SRBehaviour.InstantiateActor(prefab, (RegionRegistry.RegionSetId)payload.RegionSetId, spawnPos, spawnRot);
            if (spawned == null)
            {
                SendToyReceipt(sender, frame.Sequence, ToyReceiptRejected);
                return false;
            }
            Rigidbody body = spawned.GetComponent<Rigidbody>();
            if (body != null)
            {
                body.isKinematic = false;
                body.AddForce(ejectDir * ToyEjectForce);
            }

            scene.PlayerState.SpendCurrency(cost);
            int updatedCurrency = scene.PlayerState.GetCurrency();
            lastCurrency = updatedCurrency;
            transport.SendWorld(Balance(scene, updatedCurrency, session));
            if (scene.AchievementsDirector != null)
                scene.AchievementsDirector.AddToStat(AchievementsDirector.EnumStat.SLIME_TOYS_BOUGHT, toyId);

            SendToyReceipt(sender, frame.Sequence, ToyReceiptSuccess);
            return true;
        }

        private static bool ResolveToySpawn(Vector3 peerPos, ToyBuyPayload payload, out Vector3 spawnPos, out Quaternion spawnRot, ref Vector3 ejectDir)
        {
            spawnPos = new Vector3(payload.SpawnX, payload.SpawnY, payload.SpawnZ);
            spawnRot = Quaternion.identity;

            ToyShopUIActivator[] activators = UnityEngine.Object.FindObjectsOfType<ToyShopUIActivator>();
            ToyShopUIActivator best = null;
            float bestDistSq = MaxToyShopDistance * MaxToyShopDistance;
            for (int i = 0; i < activators.Length; i++)
            {
                ToyShopUIActivator act = activators[i];
                if (act == null || act.ejector == null) continue;
                Region reg = act.GetComponentInParent<Region>();
                if (reg != null && (int)reg.setId != payload.RegionSetId) continue;
                float distSq = (act.transform.position - peerPos).sqrMagnitude;
                if (distSq <= bestDistSq)
                {
                    bestDistSq = distSq;
                    best = act;
                }
            }

            if (best != null)
            {
                spawnPos = best.ejector.transform.position;
                spawnRot = best.ejector.transform.rotation;
                return true;
            }

            return false;
        }

        private void SendToyReceipt(ulong target, uint seq, int code)
        {
            if (transport == null || !transport.IsListening || seq == 0) return;
            byte[] packet = new CoopFrame
            {
                Action = CoopAction.ToyReceipt,
                Session = session,
                Region = lastRegion,
                Sequence = seq,
                Value = code
            }.Encode();
            if (packet != null)
                transport.SendWorldSyncTo(target, packet);
        }

        private void ReceiveToyReceipt(SceneContext scene, CoopFrame frame)
        {
            if (scene == null || frame.Session != session || frame.Sequence == 0)
                return;
            if (toyReceiptSequence != 0 && !WorldFrame.IsNewer(frame.Sequence, toyReceiptSequence))
                return;
            toyReceiptSequence = frame.Sequence;

            switch (frame.Value)
            {
                case ToyReceiptSuccess:
                    Status = "Toy purchased / 玩具购买成功";
                    break;
                case ToyReceiptInsufficientFunds:
                    Status = "Insufficient newbucks for toy / 新币不足";
                    break;
                case ToyReceiptLocked:
                    Status = "Toy locked by 7Zee level / 玩具未达到7Zee解锁门槛";
                    break;
                default:
                    Status = "Toy purchase rejected / 玩具购买被拒绝";
                    break;
            }
        }
    }
}
