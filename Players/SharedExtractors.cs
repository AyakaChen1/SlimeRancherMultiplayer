using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private static readonly FieldInfo ExtractorModelField = AccessTools.Field(typeof(Extractor), "model");
        private static readonly FieldInfo ExtractorAnimField = AccessTools.Field(typeof(Extractor), "anim");
        private static readonly FieldInfo ExtractorExtractedAnimField = AccessTools.Field(typeof(Extractor), "extractedAnimId");
        private static readonly FieldInfo ExtractorPendingDestroyField = AccessTools.Field(typeof(Extractor), "isPendingDestroy");
        private static readonly FieldInfo ExtractorUiBundleField = AccessTools.Field(typeof(Extractor), "uiBundle");
        private static readonly FieldInfo ExtractorTimeDirField = AccessTools.Field(typeof(Extractor), "timeDir");

        private readonly Dictionary<string, byte[]> sentExtractors = new Dictionary<string, byte[]>();
        private readonly HashSet<string> dirtyExtractors = new HashSet<string>();
        private readonly Dictionary<string, uint> lastExtractorStateSeq = new Dictionary<string, uint>();
        private readonly Dictionary<ulong, uint> lastExtractorInteractSeq = new Dictionary<ulong, uint>();
        private uint extractorSequence;
        private uint extractorInteractSequence;
        private bool applyingHostExtractorInteract;

        internal static void InstallExtractors(Harmony h)
        {
            if (h == null) return;
            MethodInfo updateMethod = AccessTools.Method(typeof(Extractor), "Update");
            if (updateMethod != null)
                h.Patch(updateMethod,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "BeforeExtractorUpdate")),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterExtractorUpdate")));

            MethodInfo interactMethod = AccessTools.Method(typeof(Extractor), "OnInteract");
            if (interactMethod != null)
                h.Patch(interactMethod,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "BeforeExtractorInteract")),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterExtractorInteract")));

            MethodInfo spawnMethod = AccessTools.Method(typeof(Extractor), "SpawnItem");
            if (spawnMethod != null)
                h.Patch(spawnMethod,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "BeforeExtractorSpawnItem")));

            MethodInfo cycleMethod = AccessTools.Method(typeof(Extractor), "StartNewCycleOrDestroy");
            if (cycleMethod != null)
                h.Patch(cycleMethod,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "BeforeExtractorNewCycle")),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterExtractorNewCycle")));
        }

        private static bool BeforeExtractorUpdate(Extractor __instance)
        {
            if (!GuestVacuumActive) return true;
            // On guests, never let Extractor advance cycles, call SpawnItem, or self-destroy.
            // Only mirror countdown text and the "extracted" animator bool from host-synced ExtractorModel.
            UpdateGuestExtractorDisplay(__instance);
            return false;
        }

        private static void AfterExtractorUpdate(Extractor __instance)
        {
            MarkExtractorDirtyIfHost(__instance);
        }

        private static bool BeforeExtractorInteract(Extractor __instance)
        {
            if (!GuestVacuumActive) return true;
            RanchSession guest = guestSession;
            if (guest == null || !guest.IsSynchronized || guest.transport == null || __instance == null)
                return false;
            ExtractorModel model = ExtractorModelField == null ? null : ExtractorModelField.GetValue(__instance) as ExtractorModel;
            if (model == null || string.IsNullOrEmpty(model.siteId) || (int)model.ident <= 0)
                return false;
            ExtractorInteractPayload payload = new ExtractorInteractPayload
            {
                SiteId = model.siteId,
                GadgetCode = (int)model.ident
            };
            byte[] encoded = payload.Encode();
            if (encoded == null) return false;
            if (++guest.extractorInteractSequence == 0) guest.extractorInteractSequence++;
            byte[] packet = new CoopFrame
            {
                Action = CoopAction.ExtractorInteract,
                Session = guest.session,
                Region = guest.lastRegion,
                Sequence = guest.extractorInteractSequence,
                Data = encoded
            }.Encode();
            if (packet != null) guest.transport.SendWorldSync(packet);
            // Guest never rolls drops or mutates cycles locally; wait for host authoritative state.
            return false;
        }

        private static void AfterExtractorInteract(Extractor __instance)
        {
            if (active != null && active.applyingHostExtractorInteract) return;
            MarkExtractorDirtyIfHost(__instance);
        }

        private static bool BeforeExtractorSpawnItem()
        {
            return !GuestVacuumActive;
        }

        private static bool BeforeExtractorNewCycle()
        {
            return !GuestVacuumActive;
        }

        private static void AfterExtractorNewCycle(Extractor __instance)
        {
            MarkExtractorDirtyIfHost(__instance);
        }

        private static void MarkExtractorDirtyIfHost(Extractor extractor)
        {
            if (GuestVacuumActive || extractor == null || active == null || !active.IsRunning || !active.transport.IsListening)
                return;
            ExtractorModel model = ExtractorModelField == null ? null : ExtractorModelField.GetValue(extractor) as ExtractorModel;
            if (model != null && !string.IsNullOrEmpty(model.siteId))
                active.dirtyExtractors.Add(model.siteId);
        }

        private static void UpdateGuestExtractorDisplay(Extractor extractor)
        {
            if (extractor == null) return;
            ExtractorModel model = ExtractorModelField == null ? null : ExtractorModelField.GetValue(extractor) as ExtractorModel;
            if (model == null) return;
            TimeDirector timeDir = ExtractorTimeDirField == null ? null : ExtractorTimeDirField.GetValue(extractor) as TimeDirector;
            if (timeDir == null && SceneContext.Instance != null) timeDir = SceneContext.Instance.TimeDirector;
            if (timeDir == null) return;

            bool ready = model.cycleEndTime == double.PositiveInfinity || timeDir.HasReached(model.cycleEndTime);
            Animator anim = ExtractorAnimField == null ? null : ExtractorAnimField.GetValue(extractor) as Animator;
            if (anim != null && ExtractorExtractedAnimField != null)
            {
                int extractedAnimId = (int)ExtractorExtractedAnimField.GetValue(extractor);
                bool shouldShowExtracted = model.queuedToProduce <= 0 && timeDir.HasReached(model.cycleEndTime);
                if (anim.GetBool(extractedAnimId) != shouldShowExtracted)
                    anim.SetBool(extractedAnimId, shouldShowExtracted);
            }

            if (extractor.countdownText != null)
            {
                MessageBundle uiBundle = ExtractorUiBundleField == null ? null : ExtractorUiBundleField.GetValue(extractor) as MessageBundle;
                if (ready)
                {
                    if (uiBundle != null) extractor.countdownText.text = uiBundle.Get("m.ready");
                }
                else
                {
                    extractor.countdownText.text = timeDir.FormatTime((int)(timeDir.HoursUntil(model.cycleEndTime) * 60.0));
                }
            }
        }

        private void ResetExtractors()
        {
            sentExtractors.Clear();
            dirtyExtractors.Clear();
            lastExtractorStateSeq.Clear();
            lastExtractorInteractSeq.Clear();
            extractorSequence = 0;
            extractorInteractSequence = 0;
            applyingHostExtractorInteract = false;
        }

        private void ResetExtractorPeer(ulong peer)
        {
            lastExtractorInteractSeq.Remove(peer);
        }

        private bool ReceiveExtractorInteract(SceneContext scene, ulong sender, CoopFrame frame)
        {
            if (scene == null || scene.GameModel == null || scene.TimeDirector == null || transport == null || !transport.IsListening)
                return false;
            if (frame.Session != session || frame.Region != lastRegion || frame.Sequence == 0)
                return false;

            ExtractorInteractPayload payload;
            if (!ExtractorInteractPayload.TryDecode(frame.Data, out payload))
            {
                SyncErrors++;
                return false;
            }

            uint prevSeq;
            if (lastExtractorInteractSeq.TryGetValue(sender, out prevSeq) && !WorldFrame.IsNewer(frame.Sequence, prevSeq))
                return false;

            RemoteAvatar peer;
            if (!avatars.TryGetValue(sender, out peer) || !GuestSpawns.Present(peer, Time.realtimeSinceStartup))
                return false;

            GadgetSiteModel site;
            if (!scene.GameModel.AllGadgetSites().TryGetValue(payload.SiteId, out site) || site == null)
                return false;
            if (site.transform == null || !site.transform.gameObject.activeInHierarchy)
                return false;
            if ((peer.Position - site.transform.position).sqrMagnitude > 144f)
                return false;

            ExtractorModel model = site.attached as ExtractorModel;
            if (model == null || (int)model.ident != payload.GadgetCode || model.transform == null)
                return false;

            Extractor comp = model.transform.GetComponent<Extractor>();
            if (comp == null || !comp.gameObject.activeInHierarchy)
                return false;

            if (ExtractorPendingDestroyField != null && (bool)ExtractorPendingDestroyField.GetValue(comp))
                return false;

            // Record the validated sequence before readiness checks so an immature request
            // cannot be replayed later once the extractor becomes ready.
            lastExtractorInteractSeq[sender] = frame.Sequence;

            // Ready check: matches vanilla Extractor.OnInteract, plus guards against re-entering an active harvest
            // (queuedToProduce > 0 or cycleEndTime == +Infinity) or interacting with a depleted extractor.
            if (model.queuedToProduce > 0 || double.IsPositiveInfinity(model.cycleEndTime))
                return false;
            if (model.cycleEndTime > scene.TimeDirector.WorldTime())
                return false;
            if (!comp.infiniteCycles && model.cyclesRemaining <= 0 && !scene.TimeDirector.HasReached(model.cycleEndTime))
                return false;

            applyingHostExtractorInteract = true;
            try
            {
                comp.OnInteract();
            }
            finally
            {
                applyingHostExtractorInteract = false;
            }

            if (model.queuedToProduce <= 0 && !double.IsPositiveInfinity(model.cycleEndTime))
                return false;

            dirtyExtractors.Add(payload.SiteId);
            SendExtractors(scene, false, null);
            return true;
        }

        private void SendExtractors(SceneContext scene, bool refresh, ulong? target)
        {
            if (scene == null || scene.GameModel == null || transport == null || !transport.IsListening)
                return;

            bool unicast = target.HasValue;
            Dictionary<string, GadgetSiteModel> sites = scene.GameModel.AllGadgetSites();
            List<string> stale = null;

            if (!unicast && !refresh && sentExtractors.Count > 0)
            {
                foreach (string key in sentExtractors.Keys)
                {
                    GadgetSiteModel site;
                    if (!sites.TryGetValue(key, out site) || site == null || !(site.attached is ExtractorModel))
                    {
                        if (stale == null) stale = new List<string>();
                        stale.Add(key);
                    }
                }
                if (stale != null)
                {
                    for (int i = 0; i < stale.Count; i++)
                    {
                        sentExtractors.Remove(stale[i]);
                        dirtyExtractors.Remove(stale[i]);
                    }
                }
            }

            foreach (KeyValuePair<string, GadgetSiteModel> entry in sites)
            {
                GadgetSiteModel site = entry.Value;
                if (site == null) continue;
                ExtractorModel model = site.attached as ExtractorModel;
                if (model == null) continue;

                byte flags = 0;
                if (double.IsPositiveInfinity(model.cycleEndTime))
                    flags |= ExtractorStatePayload.FlagCycleEndInfinite;
                if (ExtractorPendingDestroyField != null && model.transform != null)
                {
                    Extractor comp = model.transform.GetComponent<Extractor>();
                    if (comp != null && (bool)ExtractorPendingDestroyField.GetValue(comp))
                        flags |= ExtractorStatePayload.FlagPendingDestroy;
                }

                ExtractorStatePayload payload = new ExtractorStatePayload
                {
                    SiteId = entry.Key,
                    GadgetCode = (int)model.ident,
                    CyclesRemaining = model.cyclesRemaining < 0 ? 0 : model.cyclesRemaining,
                    ProducesRemaining = model.queuedToProduce < 0 ? 0 : model.queuedToProduce,
                    CycleEndTime = model.cycleEndTime,
                    NextProduceTime = model.nextProduceTime,
                    Flags = flags
                };
                byte[] encoded = payload.Encode();
                if (encoded == null) continue;

                if (!unicast && !refresh)
                {
                    byte[] prev;
                    bool dirty = dirtyExtractors.Contains(entry.Key);
                    if (!dirty && sentExtractors.TryGetValue(entry.Key, out prev) && prev != null && prev.SequenceEqual(encoded))
                        continue;
                }

                if (++extractorSequence == 0) extractorSequence++;
                byte[] packet = new CoopFrame
                {
                    Action = CoopAction.ExtractorState,
                    Session = session,
                    Region = lastRegion,
                    Sequence = extractorSequence,
                    Data = encoded
                }.Encode();
                if (packet == null) continue;

                if (unicast)
                {
                    transport.SendWorldSyncTo(target.Value, packet);
                }
                else
                {
                    sentExtractors[entry.Key] = encoded;
                    dirtyExtractors.Remove(entry.Key);
                    transport.SendWorldSync(packet);
                }
            }

            if (!unicast) dirtyExtractors.Clear();
        }

        private void ReceiveExtractorState(SceneContext scene, CoopFrame frame)
        {
            if (scene == null || scene.GameModel == null || frame.Session != session || frame.Region != lastRegion)
                return;

            ExtractorStatePayload payload;
            if (!ExtractorStatePayload.TryDecode(frame.Data, out payload))
            {
                SyncErrors++;
                return;
            }

            uint prevSeq;
            if (lastExtractorStateSeq.TryGetValue(payload.SiteId, out prevSeq) && !WorldFrame.IsNewer(frame.Sequence, prevSeq))
                return;

            GadgetSiteModel site;
            if (!scene.GameModel.AllGadgetSites().TryGetValue(payload.SiteId, out site) || site == null)
                return;
            ExtractorModel model = site.attached as ExtractorModel;
            if (model == null || (int)model.ident != payload.GadgetCode)
                return;

            lastExtractorStateSeq[payload.SiteId] = frame.Sequence;
            model.cyclesRemaining = payload.CyclesRemaining;
            model.queuedToProduce = payload.ProducesRemaining;
            model.cycleEndTime = payload.CycleEndTime;
            model.nextProduceTime = payload.NextProduceTime;

            if (model.transform != null)
            {
                Extractor comp = model.transform.GetComponent<Extractor>();
                if (comp != null) UpdateGuestExtractorDisplay(comp);
            }
        }
    }
}
