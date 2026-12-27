using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    // 09b (srmp/27): Co-op Nimble Valley (QuicksilverEnergyGenerator) when host & guest share VALLEY,
    // plus on-demand local E21 entity diagnostic helper (zero PII).
    internal sealed partial class RanchSession
    {
        private const byte ValleyOpRequestActivate = 1;
        private const byte ValleyOpState = 2;
        private const byte ValleyOpAmmoPickup = 3;
        private const byte ValleyOpRequestExtend = 4;
        private const float ValleyActivateMaxDistSq = 18f * 18f;
        private const float ValleyPadMaxDistSq = 14f * 14f;
        private const int ValleyMaxAmmoPerPickup = 20;

        private static readonly FieldInfo GenModelField =
            AccessTools.Field(typeof(QuicksilverEnergyGenerator), "model");
        private static readonly MethodInfo GenSetStateMethod =
            AccessTools.Method(typeof(QuicksilverEnergyGenerator), "SetState",
                new Type[] { typeof(QuicksilverEnergyGenerator.State), typeof(bool) });

        private static bool applyingRemoteValleyState;
        private uint valleySeqSent;
        private uint valleySeqRecv;
        private bool valleySeqSeen;
        private readonly Dictionary<ulong, uint> lastValleyActionSeqByPeer = new Dictionary<ulong, uint>();
        private readonly Dictionary<int, double> lastValleyReplacerUntil = new Dictionary<int, double>();
        private readonly Dictionary<int, double> lastValleyCheckpointUntil = new Dictionary<int, double>();
        private readonly Dictionary<string, float> lastValleySentTime = new Dictionary<string, float>();
        internal string LastEntityDiagnosticSummary;

        internal static void InstallValley09b(Harmony h)
        {
            if (h == null) return;

            MethodInfo genActivate = AccessTools.Method(typeof(QuicksilverEnergyGenerator), "Activate");
            if (genActivate != null)
                h.Patch(genActivate,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuardValleyGeneratorActivate")));

            if (GenSetStateMethod != null)
                h.Patch(GenSetStateMethod,
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterValleyGeneratorSetState")));

            MethodInfo genExtend = AccessTools.Method(typeof(QuicksilverEnergyGenerator), "ExtendActiveDuration",
                new Type[] { typeof(float) });
            if (genExtend != null)
                h.Patch(genExtend,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuardValleyGeneratorExtend")),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterValleyGeneratorExtend")));

            MethodInfo replaceAmmo = AccessTools.Method(typeof(Ammo), "ReplaceWithQuicksilverAmmo",
                new Type[] { typeof(Identifiable.Id), typeof(int) });
            if (replaceAmmo != null)
                h.Patch(replaceAmmo,
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterGuestQuicksilverAmmoReplace")));

            MethodInfo plortCollectorUpdate = AccessTools.Method(typeof(QuicksilverPlortCollector), "Update");
            if (plortCollectorUpdate != null)
                h.Patch(plortCollectorUpdate,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuardGuestQuicksilverCollector")));
        }

        private void ResetValley09b()
        {
            applyingRemoteValleyState = false;
            valleySeqSent = 0;
            valleySeqRecv = 0;
            valleySeqSeen = false;
            lastValleyActionSeqByPeer.Clear();
            lastValleyReplacerUntil.Clear();
            lastValleyCheckpointUntil.Clear();
            lastValleySentTime.Clear();
        }

        private void ResetValley09bPeer(ulong peer)
        {
            lastValleyActionSeqByPeer.Remove(peer);
        }

        private static byte[] EncodeValleyFrame(byte op, string generatorId, byte state, bool hasTimer, double timer, float countdownMinutes)
        {
            if (string.IsNullOrEmpty(generatorId) || generatorId.Length > 128) return null;
            using (MemoryStream ms = new MemoryStream(64))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(op);
                w.Write(generatorId);
                w.Write(state);
                w.Write(hasTimer ? (byte)1 : (byte)0);
                w.Write(timer);
                w.Write(countdownMinutes);
                return ms.ToArray();
            }
        }

        private static bool TryDecodeValleyFrame(byte[] data, out byte op, out string generatorId, out byte state,
            out bool hasTimer, out double timer, out float countdownMinutes)
        {
            op = 0; generatorId = null; state = 0; hasTimer = false; timer = 0.0; countdownMinutes = 0f;
            if (data == null || data.Length < 16) return false;
            try
            {
                using (MemoryStream ms = new MemoryStream(data, false))
                using (BinaryReader r = new BinaryReader(ms))
                {
                    op = r.ReadByte();
                    generatorId = r.ReadString();
                    state = r.ReadByte();
                    hasTimer = r.ReadByte() != 0;
                    timer = r.ReadDouble();
                    countdownMinutes = r.ReadSingle();
                }
            }
            catch (Exception)
            {
                return false;
            }
            if ((op != ValleyOpRequestActivate && op != ValleyOpState && op != ValleyOpAmmoPickup && op != ValleyOpRequestExtend) ||
                string.IsNullOrEmpty(generatorId) || generatorId.Length > 128 ||
                (op == ValleyOpAmmoPickup ? (state == 0 || state > ValleyMaxAmmoPerPickup) : state > 3))
                return false;
            return true;
        }

        private static QuicksilverEnergyGenerator FindGeneratorById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < QuicksilverEnergyGenerator.allGenerators.Count; i++)
            {
                QuicksilverEnergyGenerator gen = QuicksilverEnergyGenerator.allGenerators[i];
                if (gen != null && gen.id == id) return gen;
            }
            return null;
        }

        private static bool GuardValleyGeneratorActivate(QuicksilverEnergyGenerator __instance, ref bool __result)
        {
            if (!GuestVacuumActive) return true;
            if (applyingRemoteValleyState) return true;
            __result = false;
            if (active == null || __instance == null || active.transport == null || active.transport.IsListening)
                return false;
            if (active.InDifferentWorld) return false;
            string genId = __instance.id;
            if (string.IsNullOrEmpty(genId)) return false;
            // Only forward request to host when generator is currently INACTIVE.
            if (__instance.GetState() != QuicksilverEnergyGenerator.State.INACTIVE) return false;
            byte[] payload = EncodeValleyFrame(ValleyOpRequestActivate, genId, 0, false, 0.0, __instance.countdownMinutes);
            if (payload == null) return false;
            byte[] pkt = new CoopFrame
            {
                Action = CoopAction.ValleyAction,
                Session = active.session,
                Region = active.lastRegion,
                Sequence = ++active.valleySeqSent,
                Data = payload
            }.Encode();
            active.transport.SendWorldSyncTo(active.transport.OwnerId, pkt);
            return false;
        }

        private static void AfterValleyGeneratorSetState(QuicksilverEnergyGenerator __instance)
        {
            if (!IsHostingSession || active == null || __instance == null || applyingRemoteValleyState) return;
            active.SendSingleValleyState(__instance, null);
        }

        private static bool GuardValleyGeneratorExtend(QuicksilverEnergyGenerator __instance, float __0, ref bool __result)
        {
            if (!GuestVacuumActive || applyingRemoteValleyState) return true;
            __result = false;
            if (active == null || __instance == null || active.transport == null || active.transport.IsListening)
                return false;
            if (active.InDifferentWorld || __instance.GetState() != QuicksilverEnergyGenerator.State.ACTIVE)
                return false;
            if (__0 <= 0f || __0 > 1.5f || string.IsNullOrEmpty(__instance.id)) return false;
            byte[] payload = EncodeValleyFrame(ValleyOpRequestExtend, __instance.id, 0, false, 0.0, __0);
            if (payload == null) return false;
            byte[] pkt = new CoopFrame
            {
                Action = CoopAction.ValleyAction,
                Session = active.session,
                Region = active.lastRegion,
                Sequence = ++active.valleySeqSent,
                Data = payload
            }.Encode();
            active.transport.SendWorldSyncTo(active.transport.OwnerId, pkt);
            return false;
        }

        private static void AfterGuestQuicksilverAmmoReplace(Identifiable.Id __0, int __1, bool __result)
        {
            if (!__result || !GuestVacuumActive || active == null || active.transport == null || active.transport.IsListening)
                return;
            if (!IsTemporaryAmmoId(__0) || __1 <= 0) return;
            int clamped = Math.Min(__1, ValleyMaxAmmoPerPickup);
            byte[] payload = EncodeValleyFrame(ValleyOpAmmoPickup, "ammo", (byte)clamped, false, (double)(short)__0, 0f);
            if (payload == null) return;
            byte[] pkt = new CoopFrame
            {
                Action = CoopAction.ValleyAction,
                Session = active.session,
                Region = active.lastRegion,
                Sequence = ++active.valleySeqSent,
                Data = payload
            }.Encode();
            active.transport.SendWorldSyncTo(active.transport.OwnerId, pkt);
        }

        private static void AfterValleyGeneratorExtend(QuicksilverEnergyGenerator __instance, bool __result)
        {
            if (!__result || !IsHostingSession || active == null || __instance == null || applyingRemoteValleyState) return;
            active.SendSingleValleyState(__instance, null);
        }

        private static bool GuardGuestQuicksilverCollector()
        {
            // Host owns quicksilver plort collection so guests never locally destroy/duplicate reward plorts.
            return !GuestVacuumActive;
        }

        internal bool ReceiveValleyAction(SceneContext scene, ulong sender, CoopFrame f)
        {
            if (scene == null || transport == null || !transport.IsListening || f.Session != session) return false;
            RemoteAvatar peer;
            if (!bags.ContainsKey(sender) || !avatars.TryGetValue(sender, out peer) ||
                !GuestSpawns.Present(peer, Time.realtimeSinceStartup))
                return false;
            if (f.Region != lastRegion) return false;

            byte op, state;
            string genId;
            bool hasTimer;
            double timer;
            float countdownMinutes;
            if (!TryDecodeValleyFrame(f.Data, out op, out genId, out state, out hasTimer, out timer, out countdownMinutes))
                return false;

            uint prevSeq;
            if (lastValleyActionSeqByPeer.TryGetValue(sender, out prevSeq) && !WorldFrame.IsNewer(f.Sequence, prevSeq))
                return false;

            if (op == ValleyOpAmmoPickup)
            {
                if (f.Region != (int)RegionRegistry.RegionSetId.VALLEY) return false;
                Identifiable.Id ammoId = (Identifiable.Id)(short)timer;
                int requestedCount = state;
                if (!IsTemporaryAmmoId(ammoId) || requestedCount <= 0 || requestedCount > ValleyMaxAmmoPerPickup) return false;

                // Validate against a real nearby host QuicksilverAmmoReplacer (distance, active generator, cooldown, ammo table).
                QuicksilverAmmoReplacer matchedPad = null;
                int matchedCount = 0;
                double worldNow = scene.TimeDirector != null ? scene.TimeDirector.WorldTime() : 0.0;
                QuicksilverAmmoReplacer[] pads = UnityEngine.Object.FindObjectsOfType<QuicksilverAmmoReplacer>();
                for (int i = 0; i < pads.Length; i++)
                {
                    QuicksilverAmmoReplacer pad = pads[i];
                    if (pad == null || pad.generator == null || pad.ammo == null) continue;
                    if (pad.generator.GetState() != QuicksilverEnergyGenerator.State.ACTIVE) continue;
                    if ((pad.transform.position - peer.Position).sqrMagnitude > ValleyPadMaxDistSq) continue;
                    double padReadyAt;
                    if (lastValleyReplacerUntil.TryGetValue(pad.GetInstanceID(), out padReadyAt) && worldNow < padReadyAt) continue;
                    for (int j = 0; j < pad.ammo.Count; j++)
                    {
                        QuicksilverAmmoReplacer.WeightedAmmo w = pad.ammo[j];
                        if (w != null && w.id == ammoId && w.count > 0)
                        {
                            matchedPad = pad;
                            matchedCount = Mathf.Min(requestedCount, Mathf.Min(w.count, ValleyMaxAmmoPerPickup));
                            break;
                        }
                    }
                    if (matchedPad != null) break;
                }
                if (matchedPad == null || matchedCount <= 0) return false;

                OnTempAmmoPeerRegionChanged(sender, (int)RegionRegistry.RegionSetId.VALLEY);
                GuestBag tempBag = GetActiveBagForPlayer(sender);
                if (tempBag == null) return false;
                lastValleyActionSeqByPeer[sender] = f.Sequence;
                if (scene.TimeDirector != null)
                    lastValleyReplacerUntil[matchedPad.GetInstanceID()] = scene.TimeDirector.HoursFromNow(Mathf.Max(0.01f, matchedPad.cooldownHours));
                return tempBag.ClaimTempAmmo(ammoId, matchedCount);
            }

            if (op == ValleyOpRequestExtend)
            {
                QuicksilverEnergyGenerator extGen = FindGeneratorById(genId);
                if (extGen == null || extGen.GetState() != QuicksilverEnergyGenerator.State.ACTIVE) return false;

                // Validate against a real nearby host QuicksilverEnergyCheckpoint; use host's own extensionHours.
                QuicksilverEnergyCheckpoint matchedCp = null;
                double worldNow = scene.TimeDirector != null ? scene.TimeDirector.WorldTime() : 0.0;
                QuicksilverEnergyCheckpoint[] cps = UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyCheckpoint>();
                for (int i = 0; i < cps.Length; i++)
                {
                    QuicksilverEnergyCheckpoint cp = cps[i];
                    if (cp == null || cp.generator != extGen) continue;
                    if ((cp.transform.position - peer.Position).sqrMagnitude > ValleyPadMaxDistSq) continue;
                    double cpReadyAt;
                    if (lastValleyCheckpointUntil.TryGetValue(cp.GetInstanceID(), out cpReadyAt) && worldNow < cpReadyAt) continue;
                    if (cp.extensionHours <= 0f) continue;
                    matchedCp = cp;
                    break;
                }
                if (matchedCp == null) return false;

                lastValleyActionSeqByPeer[sender] = f.Sequence;
                if (scene.TimeDirector != null)
                    lastValleyCheckpointUntil[matchedCp.GetInstanceID()] = scene.TimeDirector.HoursFromNow(Mathf.Max(0.01f, matchedCp.cooldownHours));
                bool extended = extGen.ExtendActiveDuration(matchedCp.extensionHours);
                if (extended) SendSingleValleyState(extGen, null);
                return extended;
            }

            if (op != ValleyOpRequestActivate) return false;

            QuicksilverEnergyGenerator gen = FindGeneratorById(genId);
            if (gen == null) return false;
            if ((gen.transform.position - peer.Position).sqrMagnitude > ValleyActivateMaxDistSq)
                return false;
            if (gen.GetState() != QuicksilverEnergyGenerator.State.INACTIVE)
                return false;

            lastValleyActionSeqByPeer[sender] = f.Sequence;
            bool started = gen.Activate();
            if (started) SendSingleValleyState(gen, null);
            return started;
        }

        internal bool ReceiveValleyState(SceneContext scene, CoopFrame f)
        {
            if (scene == null || f.Session != session || f.Region != (int)scene.RegionRegistry.GetCurrentRegionSetId())
                return false;
            if (valleySeqSeen && !WorldFrame.IsNewer(f.Sequence, valleySeqRecv)) return false;

            byte op, state;
            string genId;
            bool hasTimer;
            double timer;
            float countdownMinutes;
            if (!TryDecodeValleyFrame(f.Data, out op, out genId, out state, out hasTimer, out timer, out countdownMinutes))
                return false;
            if (op != ValleyOpState) return false;

            QuicksilverEnergyGenerator gen = FindGeneratorById(genId);
            if (gen == null) return false;

            valleySeqRecv = f.Sequence;
            valleySeqSeen = true;

            QuicksilverEnergyGenerator.State desired = (QuicksilverEnergyGenerator.State)state;
            QuicksilverEnergyGenerator.State current = gen.GetState();
            QuicksilverEnergyGeneratorModel model = GenModelField == null ? null : GenModelField.GetValue(gen) as QuicksilverEnergyGeneratorModel;

            applyingRemoteValleyState = true;
            try
            {
                if (current != desired && GenSetStateMethod != null)
                    GenSetStateMethod.Invoke(gen, new object[] { desired, true });

                // Preserve host's authoritative world-time deadline (critical for mid-race late joiners).
                if (model != null)
                {
                    if (hasTimer) model.timer = timer;
                    else model.timer = null;
                }

                if (GameContext.Instance != null && GameContext.Instance.MusicDirector != null)
                {
                    bool racing = desired == QuicksilverEnergyGenerator.State.COUNTDOWN ||
                                  desired == QuicksilverEnergyGenerator.State.ACTIVE;
                    GameContext.Instance.MusicDirector.SetValleyRaceMode(racing);
                }
            }
            finally
            {
                applyingRemoteValleyState = false;
            }
            return true;
        }

        internal void SendSingleValleyState(QuicksilverEnergyGenerator gen, ulong? target)
        {
            if (gen == null || transport == null || !transport.IsListening || string.IsNullOrEmpty(gen.id)) return;
            QuicksilverEnergyGeneratorModel model = GenModelField == null ? null : GenModelField.GetValue(gen) as QuicksilverEnergyGeneratorModel;
            bool hasTimer = model != null && model.timer.HasValue;
            double timer = hasTimer ? model.timer.Value : 0.0;
            byte[] payload = EncodeValleyFrame(ValleyOpState, gen.id, (byte)gen.GetState(), hasTimer, timer, gen.countdownMinutes);
            if (payload == null) return;

            byte[] bytes = new CoopFrame
            {
                Action = CoopAction.ValleyState,
                Session = session,
                Region = lastRegion,
                Sequence = ++valleySeqSent,
                Data = payload
            }.Encode();

            if (target.HasValue)
            {
                transport.SendWorldSyncTo(target.Value, bytes);
                return;
            }
            foreach (var peer in avatars)
            {
                if (!bags.ContainsKey(peer.Key) || !GuestSpawns.Present(peer.Value, Time.realtimeSinceStartup)) continue;
                transport.SendWorldSyncTo(peer.Key, bytes);
            }
            lastValleySentTime[gen.id] = Time.realtimeSinceStartup;
        }

        internal void SendValleyStates(SceneContext scene, bool refresh, ulong? target)
        {
            if (scene == null || transport == null || !transport.IsListening) return;
            if (QuicksilverEnergyGenerator.allGenerators.Count == 0) return;
            float now = Time.realtimeSinceStartup;
            for (int i = 0; i < QuicksilverEnergyGenerator.allGenerators.Count; i++)
            {
                QuicksilverEnergyGenerator gen = QuicksilverEnergyGenerator.allGenerators[i];
                if (gen == null || string.IsNullOrEmpty(gen.id)) continue;
                float lastSent;
                if (!refresh && !target.HasValue && lastValleySentTime.TryGetValue(gen.id, out lastSent) && now - lastSent < 4f)
                    continue;
                SendSingleValleyState(gen, target);
            }
        }

        // On-demand, non-PII local entity diagnostic for E21 (wired to Settings button in PartyPanel).
        internal string DumpNearbyEntityDiagnostic(SceneContext scene)
        {
            if (scene == null || scene.Player == null || scene.GameModel == null || scene.RegionRegistry == null)
            {
                LastEntityDiagnosticSummary = "No active scene";
                return LastEntityDiagnosticSummary;
            }
            Vector3 playerPos = scene.Player.transform.position;
            byte zone = (byte)scene.RegionRegistry.GetCurrentRegionSetId();
            int total = 0;
            int nearbyCount = 0;
            int largoCount = 0;
            int logged = 0;
            foreach (var pair in scene.GameModel.AllActors())
            {
                ActorModel model = pair.Value;
                if (model == null) continue;
                total++;
                bool isLargo = Identifiable.IsLargo(model.ident);
                if (isLargo) largoCount++;
                Transform tr = null;
                var actorField = AccessTools.Field(typeof(ActorModel), "transform");
                if (actorField != null) tr = actorField.GetValue(model) as Transform;
                if (tr == null) continue;
                float distSq = (tr.position - playerPos).sqrMagnitude;
                if (distSq <= 55f * 55f)
                {
                    nearbyCount++;
                    if (logged < 12 || isLargo)
                    {
                        Debug.Log("[SRMP DIAG] " + entities.DescribeActor(scene, pair.Key, playerPos, zone));
                        logged++;
                    }
                }
            }
            LastEntityDiagnosticSummary = "zone=" + zone + " total=" + total + " nearby=" + nearbyCount + " largos=" + largoCount + " logged=" + logged;
            Debug.Log("[SRMP DIAG] SUMMARY " + LastEntityDiagnosticSummary);
            return LastEntityDiagnosticSummary;
        }
    }
}
