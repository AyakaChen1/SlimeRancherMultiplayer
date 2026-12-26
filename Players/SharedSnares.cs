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
        private const float MaxSnareInteractDistSqr = 144f;

        private readonly Dictionary<string, byte[]> sentSnares = new Dictionary<string, byte[]>();
        private readonly HashSet<string> dirtySnares = new HashSet<string>();
        private readonly Dictionary<string, uint> lastSnareStateSeq = new Dictionary<string, uint>();
        private readonly Dictionary<ulong, uint> lastSnareActionSeq = new Dictionary<ulong, uint>();
        private uint snareSequence;
        private static bool applyingSnareState;

        private static readonly FieldInfo SnareModelField = AccessTools.Field(typeof(GordoSnare), "model");
        private static readonly MethodInfo SnareAttachBaitMethod = AccessTools.Method(typeof(GordoSnare), "AttachBait", new Type[] { typeof(Identifiable.Id) });
        private static readonly MethodInfo SnareGordoByIdMethod = AccessTools.Method(typeof(GordoSnare), "SnareGordo", new Type[] { typeof(Identifiable.Id) });
        private static readonly MethodInfo SnareClearBaitMethod = AccessTools.Method(typeof(GordoSnare), "ClearBait");

        internal static void InstallSnares(Harmony h)
        {
            Hook(h, typeof(GordoSnare), "OnTriggerEnter", "BeforeSnareTrigger", true);
            h.Patch(AccessTools.Method(typeof(GordoSnare), "SnareGordo", new Type[0]),
                new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "BeforeSnareCapture")),
                new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterSnareCapture")));
            Hook(h, typeof(GordoSnare), "AttachBait", "AfterSnareChanged");
            Hook(h, typeof(GordoSnare), "ClearBait", "AfterSnareChanged");
        }

        private void ResetSnares()
        {
            sentSnares.Clear();
            dirtySnares.Clear();
            lastSnareStateSeq.Clear();
            lastSnareActionSeq.Clear();
            snareSequence = 0;
            applyingSnareState = false;
        }

        private void ResetSnarePeer(ulong peer)
        {
            lastSnareActionSeq.Remove(peer);
        }

        private static bool BeforeSnareTrigger()
        {
            return !GuestVacuumActive;
        }

        private static bool BeforeSnareCapture()
        {
            return !GuestVacuumActive;
        }

        private static void AfterSnareCapture(GordoSnare __instance, bool __result)
        {
            if (__result) AfterSnareChanged(__instance);
        }

        private static void AfterSnareChanged(GordoSnare __instance)
        {
            if (applyingSnareState || !Hosting || active == null || __instance == null || SnareModelField == null) return;
            SnareModel model = SnareModelField.GetValue(__instance) as SnareModel;
            if (model != null && !string.IsNullOrEmpty(model.siteId))
                active.dirtySnares.Add(model.siteId);
        }

        private void SendSnares(SceneContext scene, bool refresh, ulong? target)
        {
            if (scene == null || scene.GameModel == null || !IsRunning || !transport.IsListening) return;

            var sites = scene.GameModel.AllGadgetSites();
            if (sites == null) return;

            if (refresh) sentSnares.Clear();

            foreach (var entry in sites)
            {
                GadgetSiteModel site = entry.Value;
                if (site == null) continue;
                SnareModel snare = site.attached as SnareModel;
                if (snare == null)
                {
                    if (!target.HasValue) sentSnares.Remove(entry.Key);
                    dirtySnares.Remove(entry.Key);
                    continue;
                }

                var payload = new SnareStatePayload
                {
                    SiteId = entry.Key,
                    GadgetCode = (int)snare.ident,
                    BaitTypeId = (int)snare.baitTypeId,
                    SnaredTypeId = (int)snare.gordoTypeId
                };
                byte[] data = payload.Encode();
                if (data == null) continue;

                bool forced = refresh || target.HasValue || dirtySnares.Contains(entry.Key);
                byte[] prev;
                if (!forced && sentSnares.TryGetValue(entry.Key, out prev) && prev != null && prev.SequenceEqual(data))
                    continue;

                if (!target.HasValue)
                {
                    sentSnares[entry.Key] = data;
                    dirtySnares.Remove(entry.Key);
                }

                var frame = new CoopFrame
                {
                    Action = CoopAction.SnareState,
                    Session = session,
                    Region = lastRegion,
                    Sequence = ++snareSequence,
                    Data = data
                };
                byte[] bytes = frame.Encode();
                if (bytes == null) continue;

                if (target.HasValue)
                    transport.SendWorldSyncTo(target.Value, bytes);
                else
                    transport.SendWorldSync(bytes);
            }
        }

        private void ReceiveSnareState(SceneContext scene, CoopFrame frame)
        {
            if (scene == null || scene.GameModel == null || frame == null || frame.Data == null) return;
            if (frame.Session != session || frame.Sequence == 0) return;
            if (scene.RegionRegistry != null && frame.Region != (int)scene.RegionRegistry.GetCurrentRegionSetId()) return;

            SnareStatePayload payload;
            if (!SnareStatePayload.TryDecode(frame.Data, out payload)) return;

            uint prevSeq;
            if (lastSnareStateSeq.TryGetValue(payload.SiteId, out prevSeq) && !WorldFrame.IsNewer(frame.Sequence, prevSeq))
                return;

            GadgetSiteModel site;
            if (!scene.GameModel.AllGadgetSites().TryGetValue(payload.SiteId, out site) || site == null) return;

            SnareModel snare = site.attached as SnareModel;
            if (snare == null || payload.GadgetCode != (int)snare.ident) return;

            lastSnareStateSeq[payload.SiteId] = frame.Sequence;

            Identifiable.Id newBait = (Identifiable.Id)payload.BaitTypeId;
            Identifiable.Id newGordo = (Identifiable.Id)payload.SnaredTypeId;
            bool baitChanged = snare.baitTypeId != newBait;
            bool gordoChanged = snare.gordoTypeId != newGordo;

            snare.baitTypeId = newBait;
            snare.gordoTypeId = newGordo;

            if (site.attached.transform == null) return;
            GordoSnare comp = site.attached.transform.GetComponentInChildren<GordoSnare>();
            if (comp == null) return;

            bool prevGuard = applyingSnareState;
            applyingSnareState = true;
            try
            {
                if (gordoChanged && newGordo != Identifiable.Id.NONE && !comp.HasSnaredGordo())
                {
                    if (SnareGordoByIdMethod != null)
                        SnareGordoByIdMethod.Invoke(comp, new object[] { newGordo });
                }
                else if (baitChanged)
                {
                    if (newBait == Identifiable.Id.NONE)
                    {
                        if (SnareClearBaitMethod != null)
                            SnareClearBaitMethod.Invoke(comp, null);
                    }
                    else if (!comp.HasSnaredGordo() && SnareAttachBaitMethod != null)
                    {
                        SnareAttachBaitMethod.Invoke(comp, new object[] { newBait });
                    }
                }
            }
            finally
            {
                applyingSnareState = prevGuard;
            }
        }

        private bool ReceiveSnareAction(SceneContext scene, ulong sender, CoopFrame frame)
        {
            // Baiting goes through the single physical path (WorldMessage.Release -> host GordoSnare.OnTriggerEnter).
            // Reject client-initiated remote bait deduction requests.
            return false;
        }
    }
}
