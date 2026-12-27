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
        private const byte ValleyOpPlortCollected = 5;
        private const float ValleyActivateMaxDistSq = 18f * 18f;
        private const float ValleyPadMaxDistSq = 28f * 28f;
        private const int ValleyMaxAmmoPerPickup = 100;

        private static readonly FieldInfo GenModelField =
            AccessTools.Field(typeof(QuicksilverEnergyGenerator), "model");
        private static readonly MethodInfo GenSetStateMethod =
            AccessTools.Method(typeof(QuicksilverEnergyGenerator), "SetState",
                new Type[] { typeof(QuicksilverEnergyGenerator.State), typeof(bool) });

        private static bool applyingRemoteValleyState;
        private static GameObject forcedVacDisplayTimer;
        private uint valleySeqSent;
        private uint valleySeqRecv;
        private bool valleySeqSeen;
        private int lastSyncedHostValleyPlorts = -1;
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
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "BeforeQuicksilverCollectorUpdate")),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AfterHostQuicksilverCollector")));
        }

        private void ResetValley09b()
        {
            applyingRemoteValleyState = false;
            RestoreForcedVacDisplayTimerIfIdle(SceneContext.Instance, true);
            valleySeqSent = 0;
            valleySeqRecv = 0;
            valleySeqSeen = false;
            lastSyncedHostValleyPlorts = -1;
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
            if ((op != ValleyOpRequestActivate && op != ValleyOpState && op != ValleyOpAmmoPickup &&
                 op != ValleyOpRequestExtend && op != ValleyOpPlortCollected) ||
                string.IsNullOrEmpty(generatorId) || generatorId.Length > 128 ||
                (op == ValleyOpAmmoPickup ? (state == 0 || state > ValleyMaxAmmoPerPickup) :
                 op == ValleyOpPlortCollected ? (state > 250) : state > 3))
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

        private static void EnsureVacDisplayTimerActive(SceneContext scene)
        {
            if (scene == null || scene.Player == null) return;
            WeaponVacuum wv = scene.Player.GetComponentInChildren<WeaponVacuum>(true);
            if (wv == null) return;
            VacDisplayTimer vdt = wv.GetComponentInChildren<VacDisplayTimer>(true);
            // Only record and toggle nodes that were originally inactive; never disturb already-active UI.
            if (vdt != null && !vdt.gameObject.activeSelf)
            {
                vdt.gameObject.SetActive(true);
                forcedVacDisplayTimer = vdt.gameObject;
            }
        }

        private static bool AnyValleyGeneratorRacing()
        {
            for (int i = 0; i < QuicksilverEnergyGenerator.allGenerators.Count; i++)
            {
                QuicksilverEnergyGenerator g = QuicksilverEnergyGenerator.allGenerators[i];
                if (g == null) continue;
                QuicksilverEnergyGenerator.State st = g.GetState();
                if (st == QuicksilverEnergyGenerator.State.COUNTDOWN || st == QuicksilverEnergyGenerator.State.ACTIVE)
                    return true;
            }
            return false;
        }

        internal static void RestoreForcedVacDisplayTimerIfIdle(SceneContext scene, bool force = false)
        {
            if (forcedVacDisplayTimer == null) return;
            if (!force && scene != null)
            {
                bool inValley = scene.RegionRegistry != null &&
                                scene.RegionRegistry.GetCurrentRegionSetId() == RegionRegistry.RegionSetId.VALLEY;
                bool inValleyAmmo = scene.PlayerState != null &&
                                    scene.PlayerState.GetAmmoMode() == PlayerState.AmmoMode.NIMBLE_VALLEY;
                if (inValleyAmmo) return;
                if (inValley && AnyValleyGeneratorRacing()) return;
            }
            if (forcedVacDisplayTimer.activeSelf)
                forcedVacDisplayTimer.SetActive(false);
            forcedVacDisplayTimer = null;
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
            RestoreForcedVacDisplayTimerIfIdle(SceneContext.Instance);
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

        private static bool BeforeQuicksilverCollectorUpdate(out int __state)
        {
            __state = -1;
            if (GuestVacuumActive) return false;
            if (IsHostingSession && active != null && SceneContext.Instance != null && SceneContext.Instance.PlayerState != null)
            {
                Ammo valley = SceneContext.Instance.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
                if (valley != null) __state = valley.GetSlotCount(0);
            }
            return true;
        }

        private static void AfterHostQuicksilverCollector(int __state)
        {
            if (__state < 0 || !IsHostingSession || active == null || SceneContext.Instance == null || SceneContext.Instance.PlayerState == null)
                return;
            Ammo valley = SceneContext.Instance.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
            if (valley == null) return;
            int after = valley.GetSlotCount(0);
            int delta = after - __state;
            if (delta <= 0) return;
            active.SendValleyPlortCollected(delta, after);
        }

        internal void SendValleyPlortCollected(int delta, int hostTotal)
        {
            if (hostTotal < 0 || hostTotal > 250 || transport == null || !transport.IsListening) return;
            lastSyncedHostValleyPlorts = hostTotal;
            byte clampedDelta = (byte)Math.Max(0, Math.Min(Math.Abs(delta), 250));
            byte[] payload = EncodeValleyFrame(ValleyOpPlortCollected, "plort", clampedDelta, false, (double)hostTotal, 0f);
            if (payload == null) return;
            byte[] bytes = new CoopFrame
            {
                Action = CoopAction.ValleyState,
                Session = session,
                Region = lastRegion,
                Sequence = ++valleySeqSent,
                Data = payload
            }.Encode();
            foreach (var peer in avatars)
            {
                if (!bags.ContainsKey(peer.Key) || !GuestSpawns.Present(peer.Value, Time.realtimeSinceStartup)) continue;
                transport.SendWorldSyncTo(peer.Key, bytes);
            }
        }

        internal void SyncHostValleyPlortLedger(SceneContext scene, bool force)
        {
            if (scene == null || scene.PlayerState == null || transport == null || !transport.IsListening) return;
            Ammo valley = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
            if (valley == null) return;
            int current = valley.GetSlotCount(0);
            if (force || current != lastSyncedHostValleyPlorts)
                SendValleyPlortCollected(current - Math.Max(0, lastSyncedHostValleyPlorts), current);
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
                if (matchedPad == null || matchedCount <= 0)
                {
                    // Reconcile guest back to host's authoritative tempBag so guest UI never shows phantom ammo.
                    GuestBag rejectBag = GetActiveBagForPlayer(sender);
                    if (rejectBag != null && transport != null && transport.IsListening)
                        transport.SendWorldTo(sender, rejectBag.State(session, ammoId));
                    return false;
                }

                OnTempAmmoPeerRegionChanged(sender, (int)RegionRegistry.RegionSetId.VALLEY);
                GuestBag tempBag = GetActiveBagForPlayer(sender);
                if (tempBag == null) return false;
                lastValleyActionSeqByPeer[sender] = f.Sequence;
                if (scene.TimeDirector != null)
                    lastValleyReplacerUntil[matchedPad.GetInstanceID()] = scene.TimeDirector.HoursFromNow(Mathf.Max(0.01f, matchedPad.cooldownHours));
                bool claimed = tempBag.ClaimTempAmmo(ammoId, matchedCount);
                if (transport != null && transport.IsListening)
                {
                    if (tempBag.ReplacedValleyAmmo != Identifiable.Id.NONE)
                        transport.SendWorldTo(sender, tempBag.State(session, tempBag.ReplacedValleyAmmo));
                    if (claimed)
                        transport.SendWorldTo(sender, tempBag.State(session, ammoId));
                }
                return claimed;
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
            // In real VALLEY tracks, QuicksilverEnergyGenerator sits on the track root 100m+ from the button.
            // If real QuicksilverEnergyActivator buttons are wired to this generator, require proximity to the button ONLY.
            bool hasActivator = false;
            bool inRange = false;
            QuicksilverEnergyActivator[] activators = UnityEngine.Object.FindObjectsOfType<QuicksilverEnergyActivator>();
            for (int i = 0; i < activators.Length; i++)
            {
                QuicksilverEnergyActivator act = activators[i];
                if (act != null && act.generator == gen)
                {
                    hasActivator = true;
                    if ((act.transform.position - peer.Position).sqrMagnitude <= ValleyActivateMaxDistSq)
                    {
                        inRange = true;
                        break;
                    }
                }
            }
            if (!hasActivator)
                inRange = (gen.transform.position - peer.Position).sqrMagnitude <= ValleyActivateMaxDistSq;
            if (!inRange) return false;
            if (gen.GetState() != QuicksilverEnergyGenerator.State.INACTIVE)
                return false;

            lastValleyActionSeqByPeer[sender] = f.Sequence;
            EnsureVacDisplayTimerActive(scene);
            bool started = false;
            try
            {
                started = gen.Activate();
                if (started) SendSingleValleyState(gen, null);
                return started;
            }
            finally
            {
                if (!started)
                    RestoreForcedVacDisplayTimerIfIdle(scene, true);
            }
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
            if (op == ValleyOpPlortCollected)
            {
                int hostTotal = (int)Math.Round(timer);
                if (hostTotal < 0 || hostTotal > 250 || scene.PlayerState == null) return false;
                Ammo valleyAmmo = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
                if (valleyAmmo == null) return false;
                valleySeqRecv = f.Sequence;
                valleySeqSeen = true;
                int before = valleyAmmo.GetSlotCount(0);
                // Bidirectional idempotent sync to host's authoritative NIMBLE_VALLEY slot 0 count:
                // handles both collection (up) and delivery/consumption/exit (down), never duplicates, never touches DEFAULT.
                if (before > hostTotal)
                    valleyAmmo.Decrement(Identifiable.Id.QUICKSILVER_PLORT, before - hostTotal);
                while (valleyAmmo.GetSlotCount(0) < hostTotal)
                {
                    if (!valleyAmmo.MaybeAddToSlot(Identifiable.Id.QUICKSILVER_PLORT, null)) break;
                }
                int afterSlot0 = valleyAmmo.GetSlotCount(0);
                if (before != afterSlot0)
                    Debug.Log("[SRMP VALLEY] guest synced QUICKSILVER_PLORT slot0 " + before + "->" + afterSlot0 +
                        " (hostTotal=" + hostTotal + ")");
                return afterSlot0 == hostTotal;
            }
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
                if (desired == QuicksilverEnergyGenerator.State.COUNTDOWN)
                    EnsureVacDisplayTimerActive(scene);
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
                if (gen.GetState() != QuicksilverEnergyGenerator.State.COUNTDOWN &&
                    gen.GetState() != QuicksilverEnergyGenerator.State.ACTIVE)
                    RestoreForcedVacDisplayTimerIfIdle(scene);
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
            SyncHostValleyPlortLedger(scene, refresh || target.HasValue);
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
