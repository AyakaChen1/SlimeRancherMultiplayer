using System.Collections.Generic;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private static readonly System.Reflection.FieldInfo GordoModelField =
            AccessTools.Field(typeof(GordoEat), "gordoModel");
        private static readonly System.Reflection.FieldInfo GordoObjectField =
            AccessTools.Field(typeof(GordoModel), "gameObj");
        private const byte GordoStrainState = 255;
        private readonly HashSet<string> burstGordos = new HashSet<string>();
        private readonly HashSet<string> sentGordos = new HashSet<string>();
        private readonly HashSet<string> strainingGordos = new HashSet<string>();
        private readonly HashSet<string> playingBurstGordos = new HashSet<string>();

        internal static void InstallGordoSync(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(GordoEat), "SetEatenCount"),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "RecordGordoBurst")));
            var willBurst = AccessTools.Method(typeof(GordoEat), "WillStartBurst");
            if (willBurst != null)
                harmony.Patch(willBurst,
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "RecordGordoStrain")));
        }

        // F41: Notify currently present nearby guests when the host begins the vanilla 2.0s Gordo swell/burst animation.
        private static void RecordGordoStrain(GordoEat __instance)
        {
            var owner = active;
            var scene = SceneContext.Instance;
            if (__instance == null || owner == null || !owner.transport.IsListening || scene == null) return;
            var model = (GordoModel)GordoModelField.GetValue(__instance);
            if (model == null) return;
            string gordoId = null;
            foreach (var entry in scene.GameModel.AllGordos())
            {
                if (entry.Value != model) continue;
                gordoId = entry.Key;
                break;
            }
            if (string.IsNullOrEmpty(gordoId) || !owner.strainingGordos.Add(gordoId)) return;
            byte[] packet = new DoorFrame { Session = owner.session, Location = gordoId, Feeding = true, State = GordoStrainState }.Encode();
            if (packet == null) return;
            float now = Time.realtimeSinceStartup;
            Vector3 pos = __instance.transform.position;
            foreach (var peer in owner.avatars)
            {
                if (!owner.bags.ContainsKey(peer.Key) || !GuestSpawns.Present(peer.Value, now)) continue;
                if ((peer.Value.Position - pos).sqrMagnitude > 75f * 75f) continue;
                owner.transport.SendDoorTo(peer.Key, packet);
            }
        }

        // Capture the model before the game's destruction callback can unregister it.
        private static void RecordGordoBurst(GordoEat __instance, int __0)
        {
            var owner = active;
            var scene = SceneContext.Instance;
            if (__0 != -1 || owner == null || !owner.transport.IsListening || scene == null) return;
            var model = (GordoModel)GordoModelField.GetValue(__instance);
            if (model == null) return;
            foreach (var entry in scene.GameModel.AllGordos())
            {
                if (entry.Value != model) continue;
                owner.burstGordos.Add(entry.Key);
                break;
            }
        }

        private readonly Dictionary<string,byte> meals = new Dictionary<string,byte>();

        private static void ApplyMeals(SceneContext scene,string id,byte count)
        {
            if (count >= GordoStrainState) return;
            GordoModel model;
            if (!scene.GameModel.AllGordos().TryGetValue(id,out model) || model == null ||
                model.HasPopped() || model.gordoEatenCount >= count) return;
            model.gordoEatenCount = count;
        }

        private void SendGordoBursts(SceneContext scene, ulong target, bool refresh)
        {
            foreach (var entry in scene.GameModel.AllGordos())
            {
                if (entry.Value == null) continue;
                if (entry.Value.HasPopped()) burstGordos.Add(entry.Key);
                int value = entry.Value.gordoEatenCount;
                byte previous;
                if (value <= 0 || value >= GordoStrainState || burstGordos.Contains(entry.Key) ||
                    (target == 0 && !refresh && meals.TryGetValue(entry.Key,out previous) && previous == value)) continue;
                var feed = new DoorFrame { Session=session, Location=entry.Key, Feeding=true, State=(byte)value }.Encode();
                if (feed == null) continue;
                if (target != 0) transport.SendDoorTo(target,feed);
                else { transport.SendDoor(feed); meals[entry.Key]=(byte)value; }
            }

            foreach (string id in burstGordos)
            {
                if (target == 0 && !refresh && sentGordos.Contains(id)) continue;
                byte[] packet = new DoorFrame { Session = session, Location = id, GordoBurst = true }.Encode();
                if (packet == null) continue;
                if (target != 0) transport.SendDoorTo(target, packet);
                else
                {
                    transport.SendDoor(packet);
                    sentGordos.Add(id);
                }
            }
        }

        private void ApplyGordoBursts(SceneContext scene)
        {
            foreach (var meal in meals) ApplyMeals(scene,meal.Key,meal.Value);
            foreach (string id in burstGordos)
                if (!playingBurstGordos.Contains(id)) HideGordo(scene, id);
        }

        // F41: Visual-only guest Gordo burst animation (swell -> strain -> 2.0s -> burst FX + recolor -> hide).
        // Never calls GiveRewards/ImmediateReachedTarget/Achievements/Pedia so zero duplicate rewards occur.
        private void StartGuestGordoBurst(SceneContext scene, string id)
        {
            if (scene == null || string.IsNullOrEmpty(id) || burstGordos.Contains(id) || playingBurstGordos.Contains(id)) return;
            GordoModel model;
            if (!scene.GameModel.AllGordos().TryGetValue(id, out model) || model == null || model.HasPopped()) return;
            var root = (GameObject)GordoObjectField.GetValue(model);
            if (root == null || !root.activeInHierarchy) return;
            var gordo = root.GetComponent<GordoEat>();
            if (gordo == null) return;
            playingBurstGordos.Add(id);
            gordo.StartCoroutine(PlayGuestGordoBurst(gordo, model, id));
        }

        private System.Collections.IEnumerator PlayGuestGordoBurst(GordoEat gordo, GordoModel model, string id)
        {
            if (gordo != null)
            {
                var face = gordo.GetComponent<GordoFaceAnimator>();
                if (face != null) face.SetTrigger("Strain");
                if (gordo.strainCue != null && !Application.isBatchMode)
                    SECTR_AudioSystem.Play(gordo.strainCue, gordo.transform.position, false);
            }
            yield return new WaitForSeconds(2.0f);
            if (gordo != null && gordo.gameObject != null)
            {
                if (gordo.burstCue != null && !Application.isBatchMode)
                    SECTR_AudioSystem.Play(gordo.burstCue, gordo.transform.position, false);
                if (gordo.destroyFX != null)
                {
                    var fx = SRBehaviour.SpawnAndPlayFX(gordo.destroyFX, gordo.transform.position + Vector3.up * 2f, gordo.transform.rotation);
                    var ident = gordo.gameObject.GetComponent<Identifiable>();
                    if (fx != null && ident != null)
                    {
                        var colors = SlimeUtil.GetColors(gordo.gameObject, ident.id, true);
                        if (colors != null && colors.Length >= 3)
                            foreach (var recolor in fx.GetComponentsInChildren<RecolorSlimeMaterial>())
                                recolor.SetColors(colors[0], colors[1], colors[2]);
                    }
                }
                model.gordoEatenCount = -1;
                gordo.gameObject.SetActive(false);
            }
            playingBurstGordos.Remove(id);
            burstGordos.Add(id);
        }

        private static void HideGordo(SceneContext scene, string id)
        {
            GordoModel model;
            if (!scene.GameModel.AllGordos().TryGetValue(id, out model) || model == null) return;
            model.gordoEatenCount = -1;
            var root = (GameObject)GordoObjectField.GetValue(model);
            // The host produces the rewards. The guest only updates the model and visibility.
            if (root != null && root.activeSelf) root.SetActive(false);
        }
    }
}
