using System;
using System.Collections;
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
        private const float MaxDecorizerInteractDistSqr = 144f;

        private byte[] sentDecorizerState;
        private bool dirtyDecorizer;
        private uint lastDecorizerStateSeq;
        private readonly Dictionary<ulong, uint> lastDecorizerActionSeq = new Dictionary<ulong, uint>();
        private uint decorizerSequence;
        private static bool applyingDecorizerState;

        private static readonly FieldInfo SiloCatcherDecorizerField = AccessTools.Field(typeof(SiloCatcher), "storageDecorizer");
        private static readonly FieldInfo DecorizerContentsField = AccessTools.Field(typeof(DecorizerModel), "contents");
        private static readonly FieldInfo DecorizerSettingsField = AccessTools.Field(typeof(DecorizerModel), "settings");
        private static readonly FieldInfo DecorizerStorageModelField = AccessTools.Field(typeof(DecorizerStorage), "model");
        private static readonly PropertyInfo DecorizerUIStorageProp = AccessTools.Property(typeof(DecorizerUI), "storage");

        internal static void InstallDecorizer(Harmony h)
        {
            Hook(h, typeof(SiloCatcher), "OnTriggerEnter", "BeforeDecorizerTrigger", true);
            Hook(h, typeof(SiloCatcher), "OnTriggerStay", "BeforeDecorizerTrigger", true);
            Hook(h, typeof(SiloCatcher), "Insert", "AfterDecorizerMutate");
            Hook(h, typeof(SiloCatcher), "Remove", "AfterDecorizerMutate");
            Hook(h, typeof(RanchSession), "TryTakeFromCatcher", "BeforeTryTakeFromDecorizerCatcher", true);
            Hook(h, typeof(DecorizerModel), "Add", "AfterDecorizerModelMutate");
            Hook(h, typeof(DecorizerModel), "Remove", "AfterDecorizerModelMutate");
            Hook(h, typeof(DecorizerStorage), "Cleanup", "BeforeDecorizerCleanup", true);
            Hook(h, typeof(DecorizerUI), "OnButtonPressed_Retrieve_Entry", "BeforeDecorizerRetrieveEntry", true);
        }

        private void ResetDecorizer()
        {
            sentDecorizerState = null;
            dirtyDecorizer = false;
            lastDecorizerStateSeq = 0;
            lastDecorizerActionSeq.Clear();
            decorizerSequence = 0;
            applyingDecorizerState = false;
        }

        private void ResetDecorizerPeer(ulong peer)
        {
            lastDecorizerActionSeq.Remove(peer);
        }

        private static bool IsDecorizerItem(Identifiable.Id id)
        {
            if (id == Identifiable.Id.NONE) return false;
            return Identifiable.IsEcho(id) || Identifiable.IsEchoNote(id) || Identifiable.IsOrnament(id);
        }

        private static bool BeforeDecorizerTrigger(SiloCatcher __instance)
        {
            if (!GuestVacuumActive || __instance == null || SiloCatcherDecorizerField == null) return true;
            DecorizerStorage storage = SiloCatcherDecorizerField.GetValue(__instance) as DecorizerStorage;
            if (storage == null) return true;
            // Deposits go strictly through the host's physical path (WorldMessage.Release -> host SiloCatcher.OnTriggerEnter).
            return false;
        }

        private static bool BeforeDecorizerCleanup(DecorizerStorage __instance)
        {
            if (!GuestVacuumActive || __instance == null) return true;
            return false;
        }

        private static bool BeforeDecorizerRetrieveEntry(DecorizerUI __instance, Identifiable.Id id)
        {
            if (!GuestVacuumActive || __instance == null || DecorizerUIStorageProp == null) return true;
            RanchSession sessionObj = guestSession != null ? guestSession : active;
            if (sessionObj == null) return true;

            DecorizerStorage storage = DecorizerUIStorageProp.GetValue(__instance, null) as DecorizerStorage;
            if (storage == null || string.IsNullOrEmpty(storage.id)) return true;
            if (id != Identifiable.Id.NONE && !IsDecorizerItem(id)) return false;

            SceneContext scene = SceneContext.Instance;
            if (!sessionObj.IsSynchronized || scene == null || scene.GameModel == null) return false;

            // Update selection on host first.
            var selectPayload = new DecorizerActionPayload
            {
                StorageId = storage.id,
                Op = DecorizerActionPayload.OpSelect,
                IdentCode = (int)id,
                Amount = 0
            };
            sessionObj.SendDecorizerAction(selectPayload);

            // Mirror selection locally and close UI, matching vanilla DecorizerUI.OnButtonPressed_Retrieve_Entry.
            DecorizerModel dm = null;
            if (DecorizerStorageModelField != null)
                dm = DecorizerStorageModelField.GetValue(storage) as DecorizerModel;
            if (dm == null) dm = scene.GameModel.GetDecorizerModel();
            if (dm != null)
            {
                DecorizerModel.Settings st = dm.GetSettings(storage.id);
                if (st != null) st.selected = id;
            }
            if (__instance != null) __instance.Close();

            return false;
        }

        private static bool BeforeTryTakeFromDecorizerCatcher(RanchSession __instance, SceneContext scene, SiloCatcher catcher, WeaponVacuum vac, float now, ref bool __result)
        {
            if (catcher == null || SiloCatcherDecorizerField == null) return true;
            DecorizerStorage storage = SiloCatcherDecorizerField.GetValue(catcher) as DecorizerStorage;
            if (storage == null) return true;

            __result = false;
            if (__instance == null || scene == null || scene.GameModel == null || !GuestVacuumActive || !__instance.IsSynchronized)
                return false;
            if (string.IsNullOrEmpty(storage.id)) return false;

            DecorizerModel model = scene.GameModel.GetDecorizerModel();
            if (model == null) return false;
            DecorizerModel.Settings st = model.GetSettings(storage.id);
            if (st == null || st.selected == Identifiable.Id.NONE || !IsDecorizerItem(st.selected)) return false;
            if (model.GetCount(st.selected) <= 0) return false;
            if (scene.PlayerState == null || scene.PlayerState.Ammo == null || !scene.PlayerState.Ammo.CouldAddToSlot(st.selected))
                return false;

            var payload = new DecorizerActionPayload
            {
                StorageId = storage.id,
                Op = DecorizerActionPayload.OpWithdraw,
                IdentCode = (int)st.selected,
                Amount = 1
            };
            if (!__instance.SendDecorizerAction(payload)) return false;

            __instance.nextSiloTake = now + 0.11f;
            if (vac != null && vac.captureFX != null && vac.vacOrigin != null)
                SRBehaviour.SpawnAndPlayFX(vac.captureFX, vac.vacOrigin, Vector3.zero, Quaternion.identity);
            __result = true;
            return false;
        }

        private bool SendDecorizerAction(DecorizerActionPayload payload)
        {
            if (payload == null || !IsSynchronized) return false;
            byte[] data = payload.Encode();
            if (data == null) return false;
            var frame = new CoopFrame
            {
                Action = CoopAction.DecorizerAction,
                Session = session,
                Region = lastRegion,
                Sequence = ++decorizerSequence,
                Data = data
            };
            byte[] bytes = frame.Encode();
            if (bytes == null) return false;
            transport.SendWorldSync(bytes);
            return true;
        }

        private static void AfterDecorizerMutate(SiloCatcher __instance)
        {
            if (applyingDecorizerState || !Hosting || active == null || __instance == null || SiloCatcherDecorizerField == null) return;
            DecorizerStorage storage = SiloCatcherDecorizerField.GetValue(__instance) as DecorizerStorage;
            if (storage == null) return;
            active.dirtyDecorizer = true;
            active.SendDecorizer(SceneContext.Instance, false, null);
        }

        private static void AfterDecorizerModelMutate()
        {
            if (applyingDecorizerState || !Hosting || active == null) return;
            active.dirtyDecorizer = true;
        }

        private static DecorizerStatePayload BuildDecorizerState(DecorizerModel model)
        {
            var slotList = new List<DecorizerSlotEntry>();
            if (DecorizerContentsField != null)
            {
                object refCount = DecorizerContentsField.GetValue(model);
                if (refCount != null)
                {
                    FieldInfo dictField = refCount.GetType().GetField("dictionary", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    IDictionary dict = dictField == null ? null : dictField.GetValue(refCount) as IDictionary;
                    if (dict != null)
                    {
                        foreach (DictionaryEntry entry in dict)
                        {
                            Identifiable.Id id = (Identifiable.Id)entry.Key;
                            int count = Convert.ToInt32(entry.Value);
                            if (id == Identifiable.Id.NONE || count <= 0 || !IsDecorizerItem(id)) continue;
                            if (count > DecorizerStatePayload.MaxCount) count = DecorizerStatePayload.MaxCount;
                            slotList.Add(new DecorizerSlotEntry { IdentCode = (int)id, Count = count });
                            if (slotList.Count >= DecorizerStatePayload.MaxSlots) break;
                        }
                    }
                }
            }
            slotList.Sort(delegate(DecorizerSlotEntry a, DecorizerSlotEntry b) { return a.IdentCode.CompareTo(b.IdentCode); });

            var selList = new List<DecorizerSelectionEntry>();
            if (DecorizerSettingsField != null)
            {
                IDictionary settings = DecorizerSettingsField.GetValue(model) as IDictionary;
                if (settings != null)
                {
                    foreach (DictionaryEntry entry in settings)
                    {
                        string storageId = entry.Key as string;
                        DecorizerModel.Settings st = entry.Value as DecorizerModel.Settings;
                        if (string.IsNullOrEmpty(storageId) || st == null) continue;
                        if (DecorizerStatePayload.EncodeText(storageId) == null) continue;
                        selList.Add(new DecorizerSelectionEntry
                        {
                            StorageId = storageId,
                            SelectedIdentCode = (int)st.selected
                        });
                        if (selList.Count >= DecorizerStatePayload.MaxSelections) break;
                    }
                }
            }
            selList.Sort(delegate(DecorizerSelectionEntry a, DecorizerSelectionEntry b) { return string.CompareOrdinal(a.StorageId, b.StorageId); });

            return new DecorizerStatePayload
            {
                Slots = slotList.ToArray(),
                Selections = selList.ToArray()
            };
        }

        private void SendDecorizer(SceneContext scene, bool refresh, ulong? target)
        {
            if (scene == null || scene.GameModel == null || !IsRunning || !transport.IsListening) return;
            DecorizerModel model = scene.GameModel.GetDecorizerModel();
            if (model == null) return;

            if (refresh) sentDecorizerState = null;

            DecorizerStatePayload payload = BuildDecorizerState(model);
            byte[] data = payload.Encode();
            if (data == null) return;

            bool forced = refresh || target.HasValue || dirtyDecorizer;
            if (!forced && sentDecorizerState != null && sentDecorizerState.SequenceEqual(data))
                return;

            if (!target.HasValue)
            {
                sentDecorizerState = data;
                dirtyDecorizer = false;
            }

            var frame = new CoopFrame
            {
                Action = CoopAction.DecorizerState,
                Session = session,
                Region = lastRegion,
                Sequence = ++decorizerSequence,
                Data = data
            };
            byte[] bytes = frame.Encode();
            if (bytes == null) return;

            if (target.HasValue)
                transport.SendWorldSyncTo(target.Value, bytes);
            else
                transport.SendWorldSync(bytes);
        }

        private void ReceiveDecorizerState(SceneContext scene, CoopFrame frame)
        {
            if (scene == null || scene.GameModel == null || frame == null || frame.Data == null) return;
            if (frame.Session != session || frame.Sequence == 0) return;

            DecorizerStatePayload payload;
            if (!DecorizerStatePayload.TryDecode(frame.Data, out payload)) return;

            if (lastDecorizerStateSeq != 0 && !WorldFrame.IsNewer(frame.Sequence, lastDecorizerStateSeq))
                return;

            DecorizerModel model = scene.GameModel.GetDecorizerModel();
            if (model == null || DecorizerContentsField == null) return;

            object refCount = DecorizerContentsField.GetValue(model);
            if (refCount == null) return;
            FieldInfo dictField = refCount.GetType().GetField("dictionary", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            IDictionary dict = dictField == null ? null : dictField.GetValue(refCount) as IDictionary;
            if (dict == null) return;

            lastDecorizerStateSeq = frame.Sequence;

            bool prevGuard = applyingDecorizerState;
            applyingDecorizerState = true;
            try
            {
                dict.Clear();
                if (payload.Slots != null)
                {
                    for (int i = 0; i < payload.Slots.Length; i++)
                    {
                        Identifiable.Id id = (Identifiable.Id)payload.Slots[i].IdentCode;
                        if (payload.Slots[i].Count > 0 && IsDecorizerItem(id))
                            dict[id] = payload.Slots[i].Count;
                    }
                }

                if (payload.Selections != null)
                {
                    for (int i = 0; i < payload.Selections.Length; i++)
                    {
                        DecorizerModel.Settings st = model.GetSettings(payload.Selections[i].StorageId);
                        if (st != null)
                            st.selected = (Identifiable.Id)payload.Selections[i].SelectedIdentCode;
                    }
                }

                model.NotifyParticipants();
            }
            finally
            {
                applyingDecorizerState = prevGuard;
            }
        }

        private bool ReceiveDecorizerAction(SceneContext scene, ulong sender, CoopFrame frame)
        {
            if (scene == null || scene.GameModel == null || frame == null || frame.Data == null) return false;
            if (frame.Session != session || frame.Sequence == 0) return false;
            if (frame.Region != lastRegion) return false;

            RemoteAvatar peer;
            if (!avatars.TryGetValue(sender, out peer) || !GuestSpawns.Present(peer, Time.realtimeSinceStartup))
                return false;

            uint prevSeq;
            if (lastDecorizerActionSeq.TryGetValue(sender, out prevSeq) && !WorldFrame.IsNewer(frame.Sequence, prevSeq))
                return false;

            DecorizerActionPayload payload;
            if (!DecorizerActionPayload.TryDecode(frame.Data, out payload)) return false;

            DecorizerModel model = scene.GameModel.GetDecorizerModel();
            if (model == null) return false;

            DecorizerStorage targetStorage = FindDecorizerStorage(payload.StorageId);
            if (targetStorage == null || targetStorage.transform == null) return false;
            if ((targetStorage.transform.position - peer.Position).sqrMagnitude > MaxDecorizerInteractDistSqr)
                return false;

            if (payload.Op == DecorizerActionPayload.OpSelect)
            {
                Identifiable.Id selected = (Identifiable.Id)payload.IdentCode;
                if (selected != Identifiable.Id.NONE && (!Enum.IsDefined(typeof(Identifiable.Id), selected) || !IsDecorizerItem(selected)))
                    return false;

                lastDecorizerActionSeq[sender] = frame.Sequence;
                DecorizerModel.Settings st = model.GetSettings(payload.StorageId);
                if (st != null) st.selected = selected;
                dirtyDecorizer = true;
                SendDecorizer(scene, false, null);
                return true;
            }

            if (payload.Op == DecorizerActionPayload.OpWithdraw)
            {
                Identifiable.Id itemId = (Identifiable.Id)payload.IdentCode;
                if (!Enum.IsDefined(typeof(Identifiable.Id), itemId) || !IsDecorizerItem(itemId)) return false;

                GuestBag bag;
                if (!bags.TryGetValue(sender, out bag) || bag == null) return false;

                int amount = payload.Amount;
                if (model.GetCount(itemId) < amount) return false;
                if (!CanGuestBagAccept(scene, bag, itemId, amount)) return false;

                lastDecorizerActionSeq[sender] = frame.Sequence;

                int removed = 0;
                for (int i = 0; i < amount; i++)
                {
                    if (model.Remove(itemId)) removed++;
                    else break;
                }
                if (removed <= 0) return false;

                if (!TryAddToGuestBag(scene, bag, itemId, removed))
                {
                    for (int i = 0; i < removed; i++) model.Add(itemId);
                    return false;
                }

                if (bag.Changed != Identifiable.Id.NONE)
                {
                    WorldFrame inv = bag.State(session, bag.Changed);
                    if (!transport.SendWorldTo(sender, inv)) unsentBags.Add(sender);
                }

                dirtyDecorizer = true;
                SendDecorizer(scene, false, null);
                return true;
            }

            return false;
        }

        private static DecorizerStorage FindDecorizerStorage(string storageId)
        {
            if (string.IsNullOrEmpty(storageId)) return null;
            DecorizerStorage[] all = UnityEngine.Object.FindObjectsOfType<DecorizerStorage>();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && string.Equals(all[i].id, storageId, StringComparison.Ordinal))
                    return all[i];
            }
            return null;
        }
    }
}
