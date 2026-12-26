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
        private const string DroneDefaultTarget = "drone.target.none";
        private const string DroneDefaultBehaviour = "drone.behaviour.none";
        private const float MaxDroneInteractDistSqr = 144f;
        private const float DronePoseInterval = 0.2f;
        private const float DronePoseRangeSqr = 75f * 75f;
        private const float DronePoseMoveThresholdSqr = 0.08f * 0.08f;
        private const float DronePoseYawThreshold = 2f;
        private const float DronePoseTeleportDistSqr = 10f * 10f;

        private struct DronePoseCache
        {
            internal Vector3 Position;
            internal float Yaw;
        }

        private struct DronePoseTarget
        {
            internal Vector3 Position;
            internal float Yaw;
        }

        private readonly Dictionary<string, byte[]> sentDrones = new Dictionary<string, byte[]>();
        private readonly HashSet<string> dirtyDrones = new HashSet<string>();
        private readonly Dictionary<ulong, uint> lastDroneProgSeq = new Dictionary<ulong, uint>();
        private readonly Dictionary<string, uint> lastDroneStateSeq = new Dictionary<string, uint>();
        private readonly Dictionary<string, DronePoseCache> sentDronePoses = new Dictionary<string, DronePoseCache>();
        private readonly Dictionary<string, DronePoseTarget> targetDronePoses = new Dictionary<string, DronePoseTarget>();
        private readonly Dictionary<string, uint> lastDronePoseSeq = new Dictionary<string, uint>();
        private readonly List<string> staleDronePoses = new List<string>();
        private float nextDronePoseSend;
        private uint dronePoseSequence;
        private uint droneSequence;
        private static bool applyingDroneState;

        private static readonly FieldInfo DroneGadgetModelField = AccessTools.Field(typeof(DroneGadget), "droneModel");
        private static readonly FieldInfo DroneUIChangedField = AccessTools.Field(typeof(DroneUI), "programsChanged");
        private static readonly MethodInfo DroneUIResetMethod = AccessTools.Method(typeof(DroneUI), "ResetUI");
        private static readonly FieldInfo BatteryOnResetField = AccessTools.Field(typeof(DroneStationBattery), "onReset");

        internal static void InstallDrones(Harmony h)
        {
            Hook(h, typeof(DroneUI), "OnClickConfirmation", "BeforeDroneConfirm", true);
            Hook(h, typeof(DroneUI), "OnClickReset", "BeforeDroneReset", true);
            Hook(h, typeof(DroneGadget), "SetPrograms", "AfterDroneSetPrograms");
            Hook(h, typeof(DroneStationBattery), "AddLiquid", "BeforeDroneAddLiquid", true);
            Hook(h, typeof(DroneStationBattery), "AddLiquid", "AfterDroneAddLiquid");
            Hook(h, typeof(DroneSubbehaviourPlexer), "RegistryFixedUpdate", "BeforeDronePlexerUpdate", true);
        }

        private static bool BeforeDronePlexerUpdate()
        {
            return !GuestVacuumActive;
        }

        private void ResetDrones()
        {
            sentDrones.Clear();
            dirtyDrones.Clear();
            lastDroneProgSeq.Clear();
            lastDroneStateSeq.Clear();
            sentDronePoses.Clear();
            targetDronePoses.Clear();
            lastDronePoseSeq.Clear();
            staleDronePoses.Clear();
            nextDronePoseSend = 0f;
            dronePoseSequence = 0;
            droneSequence = 0;
            applyingDroneState = false;
        }

        private void ResetDronePeer(ulong peer)
        {
            lastDroneProgSeq.Remove(peer);
        }

        private static bool BeforeDroneConfirm(DroneUI __instance, DroneGadget ___gadget, DroneMetadata.Program[] ___programs)
        {
            if (!GuestVacuumActive) return true;
            var guest = guestSession;
            if (guest == null || !guest.IsSynchronized || ___gadget == null || ___programs == null) return false;

            string siteId = GetDroneSiteId(___gadget);
            if (string.IsNullOrEmpty(siteId)) return false;

            DroneMetadata metadata = ___gadget.metadata;
            if (metadata != null)
                SECTR_AudioSystem.Play(metadata.onGuiButtonActivateCue, Vector3.zero, false);

            int count = Math.Min(___programs.Length, DroneStatePayload.MaxPrograms);
            for (int i = 0; i < count; i++)
            {
                DroneMetadata.Program p = ___programs[i];
                string target = (p != null && p.target != null && p.target.id != null) ? p.target.id : DroneDefaultTarget;
                string source = (p != null && p.source != null && p.source.id != null) ? p.source.id : DroneDefaultBehaviour;
                string dest = (p != null && p.destination != null && p.destination.id != null) ? p.destination.id : DroneDefaultBehaviour;
                guest.SendDroneProgram(siteId, i, target, source, dest);
            }

            if (__instance != null) __instance.Close();
            return false;
        }

        private static bool BeforeDroneReset(DroneUI __instance, DroneGadget ___gadget, DroneMetadata.Program[] ___programs)
        {
            if (applyingDroneState) return false;
            if (!GuestVacuumActive) return true;
            var guest = guestSession;
            if (guest == null || !guest.IsSynchronized || ___gadget == null || ___programs == null) return false;

            string siteId = GetDroneSiteId(___gadget);
            if (string.IsNullOrEmpty(siteId)) return false;

            DroneMetadata metadata = ___gadget.metadata;
            if (metadata != null)
                SECTR_AudioSystem.Play(metadata.onGuiButtonResetCue, Vector3.zero, false);

            int count = Math.Min(___programs.Length, DroneStatePayload.MaxPrograms);
            for (int i = 0; i < count; i++)
            {
                if (metadata != null && ___programs[i] != null)
                {
                    ___programs[i].target = metadata.GetDefaultTarget();
                    ___programs[i].source = metadata.GetDefaultBehaviour();
                    ___programs[i].destination = metadata.GetDefaultBehaviour();
                }
                guest.SendDroneProgram(siteId, i, DroneDefaultTarget, DroneDefaultBehaviour, DroneDefaultBehaviour);
            }

            if (DroneUIChangedField != null && __instance != null)
                DroneUIChangedField.SetValue(__instance, false);
            bool prevGuard = applyingDroneState;
            applyingDroneState = true;
            try
            {
                if (DroneUIResetMethod != null && __instance != null)
                    DroneUIResetMethod.Invoke(__instance, null);
            }
            finally
            {
                applyingDroneState = prevGuard;
            }
            return false;
        }

        private static void AfterDroneSetPrograms(DroneGadget __instance)
        {
            if (applyingDroneState || !Hosting || __instance == null) return;
            string siteId = GetDroneSiteId(__instance);
            if (!string.IsNullOrEmpty(siteId) && active != null)
                active.dirtyDrones.Add(siteId);
        }

        // Guests must never refill drone batteries locally; water is fired via WorldMessage.Release
        // and physically resolved by the host's DroneStationBattery.AddLiquid.
        private static bool BeforeDroneAddLiquid()
        {
            return !GuestVacuumActive;
        }

        private static void AfterDroneAddLiquid(DroneStationBattery __instance)
        {
            if (!Hosting || __instance == null || __instance.station == null || __instance.station.gadget == null) return;
            string siteId = GetDroneSiteId(__instance.station.gadget);
            if (!string.IsNullOrEmpty(siteId) && active != null)
                active.dirtyDrones.Add(siteId);
        }

        private void SendDroneProgram(string siteId, int index, string target, string source, string destination)
        {
            var payload = new DroneProgramPayload
            {
                SiteId = siteId,
                ProgramIndex = index,
                Target = target,
                Source = source,
                Destination = destination
            };
            byte[] data = payload.Encode();
            if (data == null) return;

            var frame = new CoopFrame
            {
                Action = CoopAction.DroneProgram,
                Session = session,
                Region = lastRegion,
                Sequence = ++droneSequence,
                Data = data
            };
            byte[] bytes = frame.Encode();
            if (bytes != null) transport.SendWorldSync(bytes);
        }

        private void SendDrones(SceneContext scene, bool refresh, ulong? target)
        {
            if (scene == null || scene.GameModel == null || !IsRunning || !transport.IsListening) return;

            var sites = scene.GameModel.AllGadgetSites();
            if (sites == null) return;

            if (refresh) sentDrones.Clear();

            foreach (var entry in sites)
            {
                GadgetSiteModel site = entry.Value;
                if (site == null) continue;
                DroneModel drone = site.attached as DroneModel;
                if (drone == null)
                {
                    if (!target.HasValue) sentDrones.Remove(entry.Key);
                    dirtyDrones.Remove(entry.Key);
                    continue;
                }

                bool forced = refresh || target.HasValue || dirtyDrones.Contains(entry.Key);
                byte[] data = BuildDroneStateData(entry.Key, drone);
                if (data == null) continue;

                byte[] prev;
                if (!forced && sentDrones.TryGetValue(entry.Key, out prev) && prev != null && prev.SequenceEqual(data))
                    continue;

                if (!target.HasValue)
                {
                    sentDrones[entry.Key] = data;
                    dirtyDrones.Remove(entry.Key);
                }

                if (target.HasValue)
                {
                    sentDrones.Remove(entry.Key);
                    sentDronePoses.Remove(entry.Key);
                }

                var frame = new CoopFrame
                {
                    Action = CoopAction.DroneState,
                    Session = session,
                    Region = lastRegion,
                    Sequence = ++droneSequence,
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

        private void ReceiveDroneState(SceneContext scene, CoopFrame frame)
        {
            if (scene == null || scene.GameModel == null || frame == null || frame.Data == null) return;
            if (frame.Session != session) return;
            if (scene.RegionRegistry != null && frame.Region != (int)scene.RegionRegistry.GetCurrentRegionSetId()) return;
            if (frame.Sequence == 0) return;

            DroneStatePayload payload;
            if (!DroneStatePayload.TryDecode(frame.Data, out payload)) return;

            uint prevSeq;
            if (lastDroneStateSeq.TryGetValue(payload.SiteId, out prevSeq) && !WorldFrame.IsNewer(frame.Sequence, prevSeq))
                return;

            GadgetSiteModel site;
            if (!scene.GameModel.AllGadgetSites().TryGetValue(payload.SiteId, out site) || site == null) return;

            DroneModel droneModel = site.attached as DroneModel;
            if (droneModel == null) return;
            if (payload.GadgetCode != (int)droneModel.ident) return;

            int progCount = payload.Programs == null ? 0 : payload.Programs.Length;
            if (droneModel.programs != null && progCount != droneModel.programs.Length) return;

            lastDroneStateSeq[payload.SiteId] = frame.Sequence;

            bool batteryIncreased = payload.BatteryDepleteTime > droneModel.batteryDepleteTime + 0.01;
            droneModel.batteryDepleteTime = payload.BatteryDepleteTime;

            DroneModel.ProgramData[] dataArray = new DroneModel.ProgramData[progCount];
            for (int i = 0; i < progCount; i++)
            {
                DroneProgramData p = payload.Programs[i];
                dataArray[i] = new DroneModel.ProgramData
                {
                    target = p == null ? DroneDefaultTarget : (p.Target ?? DroneDefaultTarget),
                    source = p == null ? DroneDefaultBehaviour : (p.Source ?? DroneDefaultBehaviour),
                    destination = p == null ? DroneDefaultBehaviour : (p.Destination ?? DroneDefaultBehaviour)
                };
            }

            bool programsChanged = !ProgramsEqual(droneModel.programs, dataArray);
            if (programsChanged)
                droneModel.programs = dataArray;

            if (site.attached.transform == null) return;

            DroneGadget gadget = site.attached.transform.GetComponent<DroneGadget>();
            if (gadget != null)
            {
                if (programsChanged)
                {
                    bool prevGuard = applyingDroneState;
                    applyingDroneState = true;
                    try
                    {
                        gadget.SetPrograms(gadget.ProgramsFromData(dataArray));
                    }
                    finally
                    {
                        applyingDroneState = prevGuard;
                    }
                }

                if (batteryIncreased && gadget.station != null && gadget.station.battery != null && BatteryOnResetField != null)
                {
                    var onReset = BatteryOnResetField.GetValue(gadget.station.battery) as DroneStationBattery.OnReset;
                    if (onReset != null) onReset();
                }
            }
        }

        private static bool ProgramsEqual(DroneModel.ProgramData[] left, DroneModel.ProgramData[] right)
        {
            if (left == null && right == null) return true;
            if (left == null || right == null || left.Length != right.Length) return false;
            for (int i = 0; i < left.Length; i++)
            {
                if (left[i].target != right[i].target ||
                    left[i].source != right[i].source ||
                    left[i].destination != right[i].destination)
                    return false;
            }
            return true;
        }

        private bool ReceiveDroneProgram(SceneContext scene, ulong sender, CoopFrame frame)
        {
            if (scene == null || scene.GameModel == null || frame == null || frame.Data == null) return false;
            if (frame.Session != session || frame.Sequence == 0) return false;
            if (frame.Region != lastRegion) return false;

            RemoteAvatar peer;
            if (!avatars.TryGetValue(sender, out peer) || !GuestSpawns.Present(peer, Time.realtimeSinceStartup))
                return false;

            uint prevSeq;
            if (lastDroneProgSeq.TryGetValue(sender, out prevSeq) && !WorldFrame.IsNewer(frame.Sequence, prevSeq))
                return false;

            DroneProgramPayload payload;
            if (!DroneProgramPayload.TryDecode(frame.Data, out payload)) return false;

            GadgetSiteModel site;
            if (!scene.GameModel.AllGadgetSites().TryGetValue(payload.SiteId, out site) || site == null) return false;
            if (site.transform == null || (site.transform.position - peer.Position).sqrMagnitude > MaxDroneInteractDistSqr)
                return false;

            DroneModel droneModel = site.attached as DroneModel;
            if (droneModel == null || droneModel.programs == null) return false;
            if (payload.ProgramIndex < 0 || payload.ProgramIndex >= droneModel.programs.Length) return false;

            DroneGadget gadget = site.attached.transform == null ? null : site.attached.transform.GetComponent<DroneGadget>();
            if (gadget == null || gadget.metadata == null || !IsValidDroneProgramIds(gadget.metadata, payload))
                return false;

            lastDroneProgSeq[sender] = frame.Sequence;

            DroneModel.ProgramData existing = droneModel.programs[payload.ProgramIndex];
            if (existing.target == payload.Target &&
                existing.source == payload.Source &&
                existing.destination == payload.Destination)
            {
                return true;
            }

            droneModel.programs[payload.ProgramIndex] = new DroneModel.ProgramData
            {
                target = payload.Target,
                source = payload.Source,
                destination = payload.Destination
            };

            if (gadget != null)
            {
                bool prevGuard = applyingDroneState;
                applyingDroneState = true;
                try
                {
                    gadget.SetPrograms(gadget.ProgramsFromData(droneModel.programs));
                }
                finally
                {
                    applyingDroneState = prevGuard;
                }
            }

            dirtyDrones.Add(payload.SiteId);
            SendDrones(scene, false, null);
            return true;
        }

        private void SendDronePoses(SceneContext scene, float now)
        {
            if (scene == null || scene.GameModel == null || !IsRunning || !transport.IsListening) return;
            if (now < nextDronePoseSend || avatars.Count == 0) return;
            nextDronePoseSend = now + DronePoseInterval;

            var sites = scene.GameModel.AllGadgetSites();
            if (sites == null) return;

            foreach (var entry in sites)
            {
                GadgetSiteModel site = entry.Value;
                if (site == null) continue;
                DroneModel droneModel = site.attached as DroneModel;
                if (droneModel == null || droneModel.transform == null)
                {
                    sentDronePoses.Remove(entry.Key);
                    continue;
                }

                DroneGadget gadget = droneModel.transform.GetComponent<DroneGadget>();
                if (gadget == null || gadget.drone == null)
                {
                    sentDronePoses.Remove(entry.Key);
                    continue;
                }

                Transform droneTransform = gadget.drone.transform;
                Vector3 pos = droneTransform.position;
                bool nearPeer = false;
                foreach (var peerEntry in avatars)
                {
                    RemoteAvatar peer = peerEntry.Value;
                    if (!GuestSpawns.Present(peer, now)) continue;
                    if ((pos - peer.Position).sqrMagnitude <= DronePoseRangeSqr)
                    {
                        nearPeer = true;
                        break;
                    }
                }
                if (!nearPeer)
                {
                    sentDronePoses.Remove(entry.Key);
                    continue;
                }

                float yaw = droneTransform.eulerAngles.y;
                DronePoseCache prev;
                if (sentDronePoses.TryGetValue(entry.Key, out prev) &&
                    (pos - prev.Position).sqrMagnitude <= DronePoseMoveThresholdSqr &&
                    Mathf.Abs(Mathf.DeltaAngle(yaw, prev.Yaw)) <= DronePoseYawThreshold)
                {
                    continue;
                }

                var payload = new DronePosePayload
                {
                    SiteId = entry.Key,
                    X = pos.x,
                    Y = pos.y,
                    Z = pos.z,
                    RotY = yaw
                };
                byte[] data = payload.Encode();
                if (data == null) continue;

                var frame = new CoopFrame
                {
                    Action = CoopAction.DronePose,
                    Session = session,
                    Region = lastRegion,
                    Sequence = ++dronePoseSequence,
                    Data = data
                };
                byte[] bytes = frame.Encode();
                if (bytes == null) continue;

                sentDronePoses[entry.Key] = new DronePoseCache { Position = pos, Yaw = yaw };
                transport.SendWorldSync(bytes);
            }
        }

        private void ReceiveDronePose(SceneContext scene, CoopFrame frame)
        {
            if (scene == null || scene.GameModel == null || frame == null || frame.Data == null) return;
            if (frame.Session != session || frame.Sequence == 0) return;
            if (scene.RegionRegistry != null && frame.Region != (int)scene.RegionRegistry.GetCurrentRegionSetId()) return;

            DronePosePayload payload;
            if (!DronePosePayload.TryDecode(frame.Data, out payload)) return;

            uint prevSeq;
            if (lastDronePoseSeq.TryGetValue(payload.SiteId, out prevSeq) && !WorldFrame.IsNewer(frame.Sequence, prevSeq))
                return;

            GadgetSiteModel site;
            if (!scene.GameModel.AllGadgetSites().TryGetValue(payload.SiteId, out site) || site == null) return;
            if (!(site.attached is DroneModel)) return;

            lastDronePoseSeq[payload.SiteId] = frame.Sequence;
            targetDronePoses[payload.SiteId] = new DronePoseTarget
            {
                Position = new Vector3(payload.X, payload.Y, payload.Z),
                Yaw = payload.RotY
            };
        }

        private void TickDronePoses(SceneContext scene, float dt)
        {
            if (targetDronePoses.Count == 0) return;
            if (scene == null || scene.GameModel == null || !IsRunning || transport.IsListening || InDifferentWorld)
            {
                targetDronePoses.Clear();
                lastDronePoseSeq.Clear();
                return;
            }

            var sites = scene.GameModel.AllGadgetSites();
            if (sites == null)
            {
                targetDronePoses.Clear();
                lastDronePoseSeq.Clear();
                return;
            }

            staleDronePoses.Clear();
            float blend = Mathf.Clamp01(dt * 12f);

            foreach (var entry in targetDronePoses)
            {
                GadgetSiteModel site;
                if (!sites.TryGetValue(entry.Key, out site) || site == null)
                {
                    staleDronePoses.Add(entry.Key);
                    continue;
                }

                DroneModel droneModel = site.attached as DroneModel;
                if (droneModel == null || droneModel.transform == null)
                {
                    staleDronePoses.Add(entry.Key);
                    continue;
                }

                DroneGadget gadget = droneModel.transform.GetComponent<DroneGadget>();
                if (gadget == null || gadget.drone == null)
                {
                    staleDronePoses.Add(entry.Key);
                    continue;
                }

                Transform droneTransform = gadget.drone.transform;
                DronePoseTarget target = entry.Value;
                Quaternion targetRot = Quaternion.Euler(0f, target.Yaw, 0f);

                if ((droneTransform.position - target.Position).sqrMagnitude > DronePoseTeleportDistSqr)
                {
                    droneTransform.position = target.Position;
                    droneTransform.rotation = targetRot;
                }
                else
                {
                    droneTransform.position = Vector3.Lerp(droneTransform.position, target.Position, blend);
                    droneTransform.rotation = Quaternion.Slerp(droneTransform.rotation, targetRot, blend);
                }
            }

            for (int i = 0; i < staleDronePoses.Count; i++)
            {
                string key = staleDronePoses[i];
                targetDronePoses.Remove(key);
                lastDronePoseSeq.Remove(key);
            }
        }

        private static byte[] BuildDroneStateData(string siteId, DroneModel drone)
        {
            int count = drone.programs == null ? 0 : Math.Min(drone.programs.Length, DroneStatePayload.MaxPrograms);
            DroneProgramData[] programs = new DroneProgramData[count];
            for (int i = 0; i < count; i++)
            {
                DroneModel.ProgramData p = drone.programs[i];
                programs[i] = new DroneProgramData
                {
                    Target = p.target ?? DroneDefaultTarget,
                    Source = p.source ?? DroneDefaultBehaviour,
                    Destination = p.destination ?? DroneDefaultBehaviour
                };
            }

            var payload = new DroneStatePayload
            {
                SiteId = siteId,
                GadgetCode = (int)drone.ident,
                BatteryDepleteTime = drone.batteryDepleteTime,
                Programs = programs
            };
            return payload.Encode();
        }

        private static string GetDroneSiteId(DroneGadget gadget)
        {
            if (gadget == null || DroneGadgetModelField == null) return null;
            DroneModel model = DroneGadgetModelField.GetValue(gadget) as DroneModel;
            return model == null ? null : model.siteId;
        }

        private static bool IsValidDroneProgramIds(DroneMetadata metadata, DroneProgramPayload payload)
        {
            if (payload.Target == DroneDefaultTarget &&
                payload.Source == DroneDefaultBehaviour &&
                payload.Destination == DroneDefaultBehaviour)
            {
                return true;
            }

            DroneMetadata.Program.Target targetObj = metadata.GetDefaultTarget();
            if (payload.Target != DroneDefaultTarget)
            {
                targetObj = metadata.targets == null ? null : metadata.targets.FirstOrDefault(t => t != null && t.id == payload.Target);
                if (targetObj == null) return false;
            }

            DroneMetadata.Program.Behaviour sourceObj = metadata.GetDefaultBehaviour();
            if (payload.Source != DroneDefaultBehaviour)
            {
                if (payload.Target == DroneDefaultTarget) return false;
                sourceObj = metadata.sources == null ? null : metadata.sources.FirstOrDefault(s => s != null && s.id == payload.Source);
                if (sourceObj == null) return false;
            }

            DroneMetadata.Program.Behaviour destObj = metadata.GetDefaultBehaviour();
            if (payload.Destination != DroneDefaultBehaviour)
            {
                if (payload.Target == DroneDefaultTarget || payload.Source == DroneDefaultBehaviour) return false;
                destObj = metadata.destinations == null ? null : metadata.destinations.FirstOrDefault(d => d != null && d.id == payload.Destination);
                if (destObj == null) return false;
            }

            var workingProgram = new DroneMetadata.Program(targetObj, sourceObj, destObj);
            if (payload.Source != DroneDefaultBehaviour && sourceObj.isCompatible != null && !sourceObj.isCompatible(workingProgram))
                return false;
            if (payload.Destination != DroneDefaultBehaviour)
            {
                if (destObj.isCompatible != null && !destObj.isCompatible(workingProgram))
                    return false;
                if (destObj.id == sourceObj.id.Replace("source", "destination"))
                    return false;
            }
            return true;
        }
    }
}
