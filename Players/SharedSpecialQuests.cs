using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;
using Job = ExchangeDirector.OfferType;
using Progress = ProgressDirector.ProgressType;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private byte[] lastSpecialQuestState;
        private bool specialQuestsDirty;
        private uint specialQuestStateSeq;
        private uint lastSpecialQuestStateSeq;
        private readonly Dictionary<ulong, uint> lastSpecialQuestActionSeq = new Dictionary<ulong, uint>();

        internal static void InstallSpecialQuests(Harmony h)
        {
            if (h == null) return;
            MethodInfo tryAccept = AccessTools.Method(typeof(ExchangeDirector), "TryAccept",
                new[] { typeof(Job), typeof(Identifiable.Id), typeof(ExchangeDirector.Awarder[]) });
            if (tryAccept != null)
                h.Patch(tryAccept, postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterSpecialQuestTryAccept")));

            MethodInfo setProgress = AccessTools.Method(typeof(ProgressDirector), "SetProgress",
                new[] { typeof(Progress), typeof(int) });
            if (setProgress != null)
                h.Patch(setProgress, postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterSpecialQuestProgress")));

            MethodInfo setUnique = AccessTools.Method(typeof(ProgressDirector), "SetUniqueProgress",
                new[] { typeof(Progress) });
            if (setUnique != null)
                h.Patch(setUnique, postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterSpecialQuestUniqueProgress")));
        }

        private static void AfterSpecialQuestTryAccept(Job __0, bool __result)
        {
            if (!__result || __0 == Job.GENERAL || !Hosting) return;
            active.specialQuestsDirty = true;
        }

        private static bool IsTrackedSpecialProgress(Progress type)
        {
            return type == Progress.UNLOCK_OGDEN_MISSIONS || type == Progress.UNLOCK_WILDS ||
                type == Progress.OGDEN_REWARDS || type == Progress.OGDEN_SEEN_FINAL_CHAT ||
                type == Progress.UNLOCK_MOCHI_MISSIONS || type == Progress.UNLOCK_VALLEY ||
                type == Progress.MOCHI_REWARDS || type == Progress.MOCHI_SEEN_FINAL_CHAT ||
                type == Progress.UNLOCK_VIKTOR_MISSIONS || type == Progress.UNLOCK_SLIMULATIONS ||
                type == Progress.VIKTOR_REWARDS || type == Progress.VIKTOR_SEEN_FINAL_CHAT;
        }

        private static void AfterSpecialQuestProgress(Progress __0)
        {
            if (!Hosting || !IsTrackedSpecialProgress(__0)) return;
            active.specialQuestsDirty = true;
        }

        private static void AfterSpecialQuestUniqueProgress(Progress __0)
        {
            if (!Hosting || !IsTrackedSpecialProgress(__0)) return;
            active.specialQuestsDirty = true;
        }

        private void ResetSpecialQuests()
        {
            lastSpecialQuestState = null;
            specialQuestsDirty = false;
            specialQuestStateSeq = 0;
            lastSpecialQuestStateSeq = 0;
            lastSpecialQuestActionSeq.Clear();
        }

        private void ResetSpecialQuestPeer(ulong peer)
        {
            lastSpecialQuestActionSeq.Remove(peer);
        }

        private static int ReadOfferProgress(WorldModel world, Job primary, Job recur)
        {
            if (world == null || world.currOffers == null) return 0;
            ExchangeDirector.Offer offer;
            if (world.currOffers.TryGetValue(primary, out offer) && offer != null && offer.requests != null && offer.requests.Count > 0)
                return Mathf.Clamp(offer.requests[0].progress, 0, 1000);
            if (world.currOffers.TryGetValue(recur, out offer) && offer != null && offer.requests != null && offer.requests.Count > 0)
                return Mathf.Clamp(offer.requests[0].progress, 0, 1000);
            return 0;
        }

        private static bool HasMailKey(SceneContext scene, string mailKey)
        {
            if (scene == null || scene.GameModel == null) return false;
            MailModel mailModel = scene.GameModel.GetMailModel();
            if (mailModel == null || mailModel.allMail == null) return false;
            for (int i = 0; i < mailModel.allMail.Count; i++)
                if (mailModel.allMail[i].key == mailKey) return true;
            return false;
        }

        private static void EnsureMailKey(SceneContext scene, string mailKey)
        {
            if (scene == null || scene.MailDirector == null || HasMailKey(scene, mailKey)) return;
            scene.MailDirector.SendMailIfExists(MailDirector.Type.PERSONAL, mailKey);
        }

        private static SpecialQuestStatePayload BuildSpecialQuestState(SceneContext scene)
        {
            ProgressDirector p = scene.ProgressDirector;
            WorldModel w = scene.GameModel.GetWorldModel();
            ushort flags = 0;
            if (p.HasProgress(Progress.UNLOCK_OGDEN_MISSIONS)) flags |= SpecialQuestStatePayload.FlagOgdenMissions;
            if (p.HasProgress(Progress.UNLOCK_WILDS)) flags |= SpecialQuestStatePayload.FlagWilds;
            if (p.HasProgress(Progress.OGDEN_SEEN_FINAL_CHAT)) flags |= SpecialQuestStatePayload.FlagOgdenFinalChat;
            if (HasMailKey(scene, "ogden_invite")) flags |= SpecialQuestStatePayload.FlagOgdenInviteMail;
            if (p.HasProgress(Progress.UNLOCK_MOCHI_MISSIONS)) flags |= SpecialQuestStatePayload.FlagMochiMissions;
            if (p.HasProgress(Progress.UNLOCK_VALLEY)) flags |= SpecialQuestStatePayload.FlagValley;
            if (p.HasProgress(Progress.MOCHI_SEEN_FINAL_CHAT)) flags |= SpecialQuestStatePayload.FlagMochiFinalChat;
            if (HasMailKey(scene, "mochi_invite")) flags |= SpecialQuestStatePayload.FlagMochiInviteMail;
            if (p.HasProgress(Progress.UNLOCK_VIKTOR_MISSIONS)) flags |= SpecialQuestStatePayload.FlagViktorMissions;
            if (p.HasProgress(Progress.UNLOCK_SLIMULATIONS)) flags |= SpecialQuestStatePayload.FlagSlimulations;
            if (p.HasProgress(Progress.VIKTOR_SEEN_FINAL_CHAT)) flags |= SpecialQuestStatePayload.FlagViktorFinalChat;
            if (HasMailKey(scene, "viktor_invite")) flags |= SpecialQuestStatePayload.FlagViktorInviteMail;

            byte activeOffers = 0;
            if (w != null && w.currOffers != null)
            {
                if (w.currOffers.ContainsKey(Job.OGDEN)) activeOffers |= SpecialQuestStatePayload.OfferOgden;
                if (w.currOffers.ContainsKey(Job.OGDEN_RECUR)) activeOffers |= SpecialQuestStatePayload.OfferOgdenRecur;
                if (w.currOffers.ContainsKey(Job.MOCHI)) activeOffers |= SpecialQuestStatePayload.OfferMochi;
                if (w.currOffers.ContainsKey(Job.MOCHI_RECUR)) activeOffers |= SpecialQuestStatePayload.OfferMochiRecur;
                if (w.currOffers.ContainsKey(Job.VIKTOR)) activeOffers |= SpecialQuestStatePayload.OfferViktor;
                if (w.currOffers.ContainsKey(Job.VIKTOR_RECUR)) activeOffers |= SpecialQuestStatePayload.OfferViktorRecur;
            }

            return new SpecialQuestStatePayload
            {
                OgdenProgress = Mathf.Clamp(p.GetProgress(Progress.OGDEN_REWARDS), 0, 3),
                MochiProgress = Mathf.Clamp(p.GetProgress(Progress.MOCHI_REWARDS), 0, 3),
                ViktorProgress = Mathf.Clamp(p.GetProgress(Progress.VIKTOR_REWARDS), 0, 3),
                OgdenOfferProgress = ReadOfferProgress(w, Job.OGDEN, Job.OGDEN_RECUR),
                MochiOfferProgress = ReadOfferProgress(w, Job.MOCHI, Job.MOCHI_RECUR),
                ViktorOfferProgress = ReadOfferProgress(w, Job.VIKTOR, Job.VIKTOR_RECUR),
                UnlockFlags = flags,
                ActiveOfferMask = activeOffers
            };
        }

        private void SendSpecialQuests(SceneContext scene, bool refresh, ulong? target)
        {
            if (scene == null || scene.GameModel == null || scene.ProgressDirector == null || transport == null || !transport.IsListening)
                return;

            SpecialQuestStatePayload payload = BuildSpecialQuestState(scene);
            byte[] encoded = payload.Encode();
            if (encoded == null) return;

            bool unicast = target.HasValue;
            if (!unicast && !refresh && !specialQuestsDirty && lastSpecialQuestState != null && encoded.SequenceEqual(lastSpecialQuestState))
                return;

            if (++specialQuestStateSeq == 0) specialQuestStateSeq++;
            byte[] packet = new CoopFrame
            {
                Action = CoopAction.SpecialQuestState,
                Session = session,
                Region = lastRegion,
                Sequence = specialQuestStateSeq,
                Data = encoded
            }.Encode();
            if (packet == null) return;

            if (unicast)
            {
                transport.SendWorldSyncTo(target.Value, packet);
            }
            else
            {
                lastSpecialQuestState = encoded;
                specialQuestsDirty = false;
                transport.SendWorldSync(packet);
            }
        }

        private void ReceiveSpecialQuestState(SceneContext scene, CoopFrame frame)
        {
            if (scene == null || scene.GameModel == null || scene.ProgressDirector == null || frame.Session != session)
                return;

            SpecialQuestStatePayload payload;
            if (!SpecialQuestStatePayload.TryDecode(frame.Data, out payload))
            {
                SyncErrors++;
                return;
            }

            if (lastSpecialQuestStateSeq != 0 && !WorldFrame.IsNewer(frame.Sequence, lastSpecialQuestStateSeq))
                return;

            lastSpecialQuestStateSeq = frame.Sequence;
            ProgressDirector p = scene.ProgressDirector;

            if (p.GetProgress(Progress.OGDEN_REWARDS) < payload.OgdenProgress)
                p.SetProgress(Progress.OGDEN_REWARDS, payload.OgdenProgress);
            if (p.GetProgress(Progress.MOCHI_REWARDS) < payload.MochiProgress)
                p.SetProgress(Progress.MOCHI_REWARDS, payload.MochiProgress);
            if (p.GetProgress(Progress.VIKTOR_REWARDS) < payload.ViktorProgress)
                p.SetProgress(Progress.VIKTOR_REWARDS, payload.ViktorProgress);

            if ((payload.UnlockFlags & SpecialQuestStatePayload.FlagOgdenMissions) != 0) p.SetUniqueProgress(Progress.UNLOCK_OGDEN_MISSIONS);
            if ((payload.UnlockFlags & SpecialQuestStatePayload.FlagWilds) != 0) p.SetUniqueProgress(Progress.UNLOCK_WILDS);
            if ((payload.UnlockFlags & SpecialQuestStatePayload.FlagOgdenFinalChat) != 0) p.SetUniqueProgress(Progress.OGDEN_SEEN_FINAL_CHAT);
            if ((payload.UnlockFlags & SpecialQuestStatePayload.FlagMochiMissions) != 0) p.SetUniqueProgress(Progress.UNLOCK_MOCHI_MISSIONS);
            if ((payload.UnlockFlags & SpecialQuestStatePayload.FlagValley) != 0) p.SetUniqueProgress(Progress.UNLOCK_VALLEY);
            if ((payload.UnlockFlags & SpecialQuestStatePayload.FlagMochiFinalChat) != 0) p.SetUniqueProgress(Progress.MOCHI_SEEN_FINAL_CHAT);
            if ((payload.UnlockFlags & SpecialQuestStatePayload.FlagViktorMissions) != 0) p.SetUniqueProgress(Progress.UNLOCK_VIKTOR_MISSIONS);
            if ((payload.UnlockFlags & SpecialQuestStatePayload.FlagSlimulations) != 0) p.SetUniqueProgress(Progress.UNLOCK_SLIMULATIONS);
            if ((payload.UnlockFlags & SpecialQuestStatePayload.FlagViktorFinalChat) != 0) p.SetUniqueProgress(Progress.VIKTOR_SEEN_FINAL_CHAT);

            if ((payload.UnlockFlags & SpecialQuestStatePayload.FlagOgdenInviteMail) != 0) EnsureMailKey(scene, "ogden_invite");
            if ((payload.UnlockFlags & SpecialQuestStatePayload.FlagMochiInviteMail) != 0) EnsureMailKey(scene, "mochi_invite");
            if ((payload.UnlockFlags & SpecialQuestStatePayload.FlagViktorInviteMail) != 0) EnsureMailKey(scene, "viktor_invite");
        }

        private bool ReceiveSpecialQuestAction(SceneContext scene, ulong sender, CoopFrame frame)
        {
            // Both OpDeliver and OpStart have no production client sender:
            // - Delivery uses the single physical path (WorldMessage.Release -> host ExchangeAcceptor.OnTriggerEnter).
            // - Starting special offers uses the existing distance-checked SharedExchange dialogue path (CoopAction.StartJob).
            // Unconditionally reject SpecialQuestAction packets so no remote caller can bypass distance or dialogue checks.
            if (frame.Session != session || frame.Region != lastRegion || frame.Sequence == 0)
                return false;
            SpecialQuestActionPayload payload;
            if (!SpecialQuestActionPayload.TryDecode(frame.Data, out payload))
            {
                SyncErrors++;
                return false;
            }
            return false;
        }
    }
}
