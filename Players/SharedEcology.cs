using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private uint ecologySequence;
        private uint lastEcologySeq;
        private bool hasSentDayNight;
        private bool lastSentIsNight;
        private bool lastSentFastForward;
        private int lastSentDay;
        private bool guestIsNight;
        private bool guestFastForward;
        private float guestDayFraction;
        private double guestEcologyWorldTime;
        private EcologyEventKind lastGuestEcologyKind;
        private long lastGuestEcologyActor;
        private int lastGuestEcologyResultSpecies;
        private int lastGuestEcologyCount;
        internal bool lastGuestEcologyApplied;
        private int guestEcologyVisualsApplied;
        private readonly Dictionary<EcologyEventKind, int> guestEcologyCounts = new Dictionary<EcologyEventKind, int>();

        private static readonly MethodInfo ResourceCycleSetRottenMethod =
            AccessTools.Method(typeof(ResourceCycle), "SetRotten", new Type[] { typeof(bool) });
        private static readonly FieldInfo SlimeEatSlimeDefField =
            AccessTools.Field(typeof(SlimeEat), "slimeDefinition");
        private static readonly FieldInfo ResourceCycleModelField =
            AccessTools.Field(typeof(ResourceCycle), "model");

        internal static void InstallEcology(Harmony h)
        {
            // Prevent guest from running authoritative local ecology mutations/spawns.
            Hook(h, typeof(ResourceCycle), "RegistryUpdate", "BeforeGuestEcologySim", true);
            Hook(h, typeof(GoldSlimeProducePlorts), "ProcessCollisionEnter", "BeforeGuestEcologySim", true);
            Hook(h, typeof(LuckySlimeProduceCoins), "ProcessCollisionEnter", "BeforeGuestEcologySim", true);

            // Host-side authoritative event hooks.
            // Note: LuckySlimeProduceCoins.ProduceCoins is already patched in CoopEvents.cs (CoopAction.Coins).
            Hook(h, typeof(ResourceCycle), "SetRotten", "AfterHostCropRotten");
            Hook(h, typeof(GoldSlimeProducePlorts), "ProducePlort", "AfterHostGoldPlort");
            Hook(h, typeof(SlimeEat), "EatAndTransform", "AfterHostSlimeTransform");
        }

        private void ResetEcology()
        {
            ecologySequence = 0;
            lastEcologySeq = 0;
            hasSentDayNight = false;
            lastSentIsNight = false;
            lastSentFastForward = false;
            lastSentDay = 0;
            guestIsNight = false;
            guestFastForward = false;
            guestDayFraction = 0f;
            guestEcologyWorldTime = 0.0;
            lastGuestEcologyKind = 0;
            lastGuestEcologyActor = 0;
            lastGuestEcologyResultSpecies = 0;
            lastGuestEcologyCount = 0;
            lastGuestEcologyApplied = false;
            guestEcologyVisualsApplied = 0;
            guestEcologyCounts.Clear();
        }

        private static bool BeforeGuestEcologySim()
        {
            return !GuestVacuumActive;
        }

        private static bool ComputeIsNight(TimeDirector time)
        {
            if (time == null) return false;
            float frac = time.CurrDayFraction();
            return frac < 0.25f || frac >= 0.75f;
        }

        private static byte BuildDayNightFlags(TimeDirector time)
        {
            byte flags = 0;
            if (ComputeIsNight(time)) flags |= EcologyEventPayload.FlagIsNight;
            if (time != null && time.IsFastForwarding()) flags |= EcologyEventPayload.FlagFastForward;
            return flags;
        }

        private void SendEcology(SceneContext scene, bool refresh, ulong? target)
        {
            if (scene == null || scene.TimeDirector == null || !IsRunning || !transport.IsListening) return;

            TimeDirector time = scene.TimeDirector;
            bool isNight = ComputeIsNight(time);
            bool fastForward = time.IsFastForwarding();
            int day = time.CurrDay();

            bool changed = !hasSentDayNight || isNight != lastSentIsNight || fastForward != lastSentFastForward || day != lastSentDay;
            if (!refresh && !target.HasValue && !changed) return;

            if (!target.HasValue)
            {
                hasSentDayNight = true;
                lastSentIsNight = isNight;
                lastSentFastForward = fastForward;
                lastSentDay = day;
            }

            var payload = new EcologyEventPayload
            {
                Kind = EcologyEventKind.DayNightState,
                ActorId = 0,
                SourceSpecies = day,
                ResultSpecies = 0,
                Count = 0,
                WorldTime = time.WorldTime(),
                DayFraction = Mathf.Clamp01(time.CurrDayFraction()),
                X = 0f,
                Y = 0f,
                Z = 0f,
                Flags = BuildDayNightFlags(time)
            };
            SendEcologyPayload(payload, target);
        }

        private void EmitEcologyEvent(EcologyEventKind kind, long actorId, int sourceSpecies, int resultSpecies, int count, Vector3 pos)
        {
            if (!Hosting || active == null || !IsRunning || !transport.IsListening) return;
            SceneContext scene = SceneContext.Instance;
            TimeDirector time = scene == null ? null : scene.TimeDirector;
            var payload = new EcologyEventPayload
            {
                Kind = kind,
                ActorId = actorId,
                SourceSpecies = sourceSpecies,
                ResultSpecies = resultSpecies,
                Count = Math.Max(0, Math.Min(1000, count)),
                WorldTime = time == null ? 0.0 : time.WorldTime(),
                DayFraction = time == null ? 0f : Mathf.Clamp01(time.CurrDayFraction()),
                X = pos.x,
                Y = pos.y,
                Z = pos.z,
                Flags = BuildDayNightFlags(time)
            };
            SendEcologyPayload(payload, null);
        }

        private void SendEcologyPayload(EcologyEventPayload payload, ulong? target)
        {
            byte[] data = payload.Encode();
            if (data == null) return;

            var frame = new CoopFrame
            {
                Action = CoopAction.EcologyEvent,
                Session = session,
                Region = lastRegion,
                Sequence = ++ecologySequence,
                Data = data
            };
            byte[] bytes = frame.Encode();
            if (bytes == null) return;

            if (target.HasValue)
                transport.SendWorldSyncTo(target.Value, bytes);
            else
                transport.SendWorldSync(bytes);
        }

        private void ReceiveEcologyEvent(SceneContext scene, CoopFrame frame)
        {
            if (scene == null || frame == null || frame.Data == null) return;
            if (frame.Session != session || frame.Sequence == 0) return;
            if (scene.RegionRegistry != null && frame.Region != (int)scene.RegionRegistry.GetCurrentRegionSetId()) return;
            if (lastEcologySeq != 0 && !WorldFrame.IsNewer(frame.Sequence, lastEcologySeq)) return;

            EcologyEventPayload payload;
            if (!EcologyEventPayload.TryDecode(frame.Data, out payload)) return;

            lastEcologySeq = frame.Sequence;
            lastGuestEcologyKind = payload.Kind;
            lastGuestEcologyActor = payload.ActorId;
            lastGuestEcologyResultSpecies = payload.ResultSpecies;
            lastGuestEcologyCount = payload.Count;

            int prevCount;
            guestEcologyCounts.TryGetValue(payload.Kind, out prevCount);
            guestEcologyCounts[payload.Kind] = prevCount + 1;

            guestIsNight = (payload.Flags & EcologyEventPayload.FlagIsNight) != 0;
            guestFastForward = (payload.Flags & EcologyEventPayload.FlagFastForward) != 0;
            guestDayFraction = payload.DayFraction;
            guestEcologyWorldTime = payload.WorldTime;
            lastGuestEcologyApplied = false;

            if (payload.Kind == EcologyEventKind.DayNightState)
            {
                // Do not overwrite TimeDirector.worldModel.worldTime here; WorldMessage.Clock is authoritative.
                lastGuestEcologyApplied = true;
                guestEcologyVisualsApplied++;
                return;
            }

            GameObject actorObj = FindEcologyActor(payload.ActorId);

            if (payload.Kind == EcologyEventKind.LuckyCoins)
            {
                // Owned by CoopEvents.cs (CoopAction.Coins -> PlayCoins); do not duplicate FX or mutate currency here.
                return;
            }

            if (payload.Kind == EcologyEventKind.GoldPlort)
            {
                // FX is owned by RanchEffects.cs (Effect.Gold). Here we only trigger flee animation on the mirror actor.
                if (actorObj != null)
                {
                    GoldSlimeFlee flee = actorObj.GetComponent<GoldSlimeFlee>();
                    if (flee != null && scene.Player != null)
                    {
                        flee.StartFleeing(scene.Player);
                        lastGuestEcologyApplied = true;
                        guestEcologyVisualsApplied++;
                    }
                }
                return;
            }

            if (payload.Kind == EcologyEventKind.LargoTransform || payload.Kind == EcologyEventKind.TarrTransform)
            {
                // TransformFX is owned by RanchEffects.cs (Effect.Transform). Here we only trigger face cue on the mirror actor.
                if (actorObj != null)
                {
                    SlimeFaceAnimator face = actorObj.GetComponent<SlimeFaceAnimator>();
                    if (face != null)
                    {
                        face.SetTrigger("triggerChompOpen");
                        lastGuestEcologyApplied = true;
                        guestEcologyVisualsApplied++;
                    }
                }
                return;
            }

            if (payload.Kind == EcologyEventKind.CropRotten)
            {
                if (actorObj != null)
                {
                    ResourceCycle cycle = actorObj.GetComponent<ResourceCycle>();
                    if (cycle != null)
                    {
                        if (ResourceCycleModelField != null)
                        {
                            ProduceModel pm = ResourceCycleModelField.GetValue(cycle) as ProduceModel;
                            if (pm != null) pm.state = ResourceCycle.State.ROTTEN;
                        }
                        if (ResourceCycleSetRottenMethod != null)
                            ResourceCycleSetRottenMethod.Invoke(cycle, new object[] { true });
                        lastGuestEcologyApplied = true;
                        guestEcologyVisualsApplied++;
                    }
                }
            }
        }

        private GameObject FindEcologyActor(long actorId)
        {
            if (actorId == 0 || entities == null) return null;
            return entities.EventActor(actorId);
        }

        private static void AfterHostCropRotten(ResourceCycle __instance)
        {
            if (!Hosting || active == null || __instance == null) return;
            Identifiable ident = __instance.GetComponent<Identifiable>();
            if (ident == null) return;
            active.EmitEcologyEvent(
                EcologyEventKind.CropRotten,
                ident.GetActorId(),
                (int)ident.id,
                0,
                1,
                __instance.transform.position);
        }

        private static void AfterHostGoldPlort(GoldSlimeProducePlorts __instance)
        {
            if (!Hosting || active == null || __instance == null) return;
            Identifiable ident = __instance.GetComponent<Identifiable>();
            SceneContext scene = SceneContext.Instance;
            int plortCount = (scene != null && scene.PlayerState != null &&
                scene.PlayerState.HasUpgrade(PlayerState.Upgrade.GOLDEN_SURESHOT)) ? 3 : 1;
            active.EmitEcologyEvent(
                EcologyEventKind.GoldPlort,
                ident == null ? 0 : ident.GetActorId(),
                (int)Identifiable.Id.GOLD_SLIME,
                (int)Identifiable.Id.GOLD_PLORT,
                plortCount,
                __instance.transform.position);
        }

        private static void AfterHostSlimeTransform(SlimeEat __instance, SlimeDefinition __1)
        {
            if (!Hosting || active == null || __instance == null) return;
            Identifiable ident = __instance.GetComponent<Identifiable>();
            SlimeDefinition currentDef = SlimeEatSlimeDefField == null ? null : SlimeEatSlimeDefField.GetValue(__instance) as SlimeDefinition;
            int fromId = currentDef != null ? (int)currentDef.IdentifiableId : (ident == null ? 0 : (int)ident.id);
            int toId = __1 != null ? (int)__1.IdentifiableId : 0;
            bool isTarr = __1 != null && __1.IdentifiableId == Identifiable.Id.TARR_SLIME;
            active.EmitEcologyEvent(
                isTarr ? EcologyEventKind.TarrTransform : EcologyEventKind.LargoTransform,
                ident == null ? 0 : ident.GetActorId(),
                fromId,
                toId,
                1,
                __instance.transform.position);
        }
    }
}
