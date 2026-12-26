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
        private const float MaxDepotInteractDistSqr = 144f;
        private const int DefaultDepotSlotMax = 100;

        private readonly Dictionary<string, byte[]> sentDepots = new Dictionary<string, byte[]>();
        private readonly HashSet<string> dirtyDepots = new HashSet<string>();
        private readonly Dictionary<string, uint> lastDepotStateSeq = new Dictionary<string, uint>();
        private readonly Dictionary<ulong, uint> lastDepotActionSeq = new Dictionary<ulong, uint>();
        private uint depotSequence;

        private static readonly FieldInfo SiloCatcherStorageField = AccessTools.Field(typeof(SiloCatcher), "storageSilo");
        private static readonly FieldInfo LinkedDepotModelField = AccessTools.Field(typeof(LinkedSiloStorage), "model");
        private static readonly FieldInfo GuestBagCountsField = AccessTools.Field(typeof(GuestBag), "counts");

        internal static void InstallDepots(Harmony h)
        {
            Hook(h, typeof(SiloCatcher), "OnTriggerEnter", "BeforeDepotTrigger", true);
            Hook(h, typeof(SiloCatcher), "OnTriggerStay", "BeforeDepotTrigger", true);
            Hook(h, typeof(SiloCatcher), "Insert", "AfterDepotMutate");
            Hook(h, typeof(SiloCatcher), "Remove", "AfterDepotMutate");
            Hook(h, typeof(RanchSession), "TryTakeFromCatcher", "BeforeTryTakeFromDepotCatcher", true);
        }

        private void ResetDepots()
        {
            sentDepots.Clear();
            dirtyDepots.Clear();
            lastDepotStateSeq.Clear();
            lastDepotActionSeq.Clear();
            depotSequence = 0;
        }

        private void ResetDepotPeer(ulong peer)
        {
            lastDepotActionSeq.Remove(peer);
        }

        private static bool BeforeDepotTrigger(SiloCatcher __instance)
        {
            if (!GuestVacuumActive || __instance == null || SiloCatcherStorageField == null) return true;
            LinkedSiloStorage linked = SiloCatcherStorageField.GetValue(__instance) as LinkedSiloStorage;
            if (linked == null) return true;
            return false;
        }

        private static bool BeforeTryTakeFromDepotCatcher(RanchSession __instance, SceneContext scene, SiloCatcher catcher, WeaponVacuum vac, float now, ref bool __result)
        {
            if (catcher == null || SiloCatcherStorageField == null) return true;
            LinkedSiloStorage linked = SiloCatcherStorageField.GetValue(catcher) as LinkedSiloStorage;
            if (linked == null) return true;

            __result = false;
            if (__instance == null || scene == null || scene.GameModel == null || !GuestVacuumActive || !__instance.IsSynchronized)
                return false;
            if (LinkedDepotModelField == null) return false;
            WarpDepotModel model = LinkedDepotModelField.GetValue(linked) as WarpDepotModel;
            if (model == null || string.IsNullOrEmpty(model.siteId)) return false;

            WarpDepotModel authority = ResolvePrimaryDepot(scene.GameModel.AllGadgetSites(), model);
            if (authority == null || authority.ammo == null || authority.ammo.slots == null || authority.ammo.slots.Length == 0)
                return false;
            Ammo.Slot slot = authority.ammo.slots[0];
            if (slot == null || slot.count <= 0 || slot.id == Identifiable.Id.NONE) return false;
            if (scene.PlayerState == null || scene.PlayerState.Ammo == null || !scene.PlayerState.Ammo.CouldAddToSlot(slot.id))
                return false;

            var payload = new DepotActionPayload
            {
                SiteId = model.siteId,
                GadgetCode = (int)model.ident,
                Op = DepotActionPayload.OpWithdraw,
                IdentCode = (int)slot.id,
                Amount = 1
            };
            byte[] data = payload.Encode();
            if (data == null) return false;

            __instance.nextSiloTake = now + 0.11f;
            var frame = new CoopFrame
            {
                Action = CoopAction.DepotAction,
                Session = __instance.session,
                Region = __instance.lastRegion,
                Sequence = ++__instance.depotSequence,
                Data = data
            };
            byte[] bytes = frame.Encode();
            if (bytes != null) __instance.transport.SendWorldSync(bytes);
            if (vac != null && vac.captureFX != null && vac.vacOrigin != null)
                SRBehaviour.SpawnAndPlayFX(vac.captureFX, vac.vacOrigin, Vector3.zero, Quaternion.identity);
            __result = true;
            return false;
        }

        private static void AfterDepotMutate(SiloCatcher __instance)
        {
            if (!Hosting || active == null || __instance == null || SiloCatcherStorageField == null) return;
            LinkedSiloStorage linked = SiloCatcherStorageField.GetValue(__instance) as LinkedSiloStorage;
            if (linked == null || LinkedDepotModelField == null) return;
            WarpDepotModel model = LinkedDepotModelField.GetValue(linked) as WarpDepotModel;
            if (model == null || string.IsNullOrEmpty(model.siteId)) return;
            SceneContext scene = SceneContext.Instance;
            active.MarkDepotGroupDirty(scene, model.ident, model.siteId);
            active.SendDepots(scene, false, null);
        }

        private void MarkDepotGroupDirty(SceneContext scene, Gadget.Id ident, string siteId)
        {
            dirtyDepots.Add(siteId);
            if (scene == null || scene.GameModel == null) return;
            foreach (var entry in scene.GameModel.AllGadgetSites())
            {
                WarpDepotModel other = entry.Value == null ? null : entry.Value.attached as WarpDepotModel;
                if (other != null && other.ident == ident)
                    dirtyDepots.Add(entry.Key);
            }
        }

        private void SendDepots(SceneContext scene, bool refresh, ulong? target)
        {
            if (scene == null || scene.GameModel == null || !IsRunning || !transport.IsListening) return;

            var sites = scene.GameModel.AllGadgetSites();
            if (sites == null) return;

            if (refresh) sentDepots.Clear();

            foreach (var entry in sites)
            {
                GadgetSiteModel site = entry.Value;
                if (site == null) continue;
                WarpDepotModel depot = site.attached as WarpDepotModel;
                if (depot == null)
                {
                    if (!target.HasValue) sentDepots.Remove(entry.Key);
                    dirtyDepots.Remove(entry.Key);
                    continue;
                }

                WarpDepotModel authority = ResolvePrimaryDepot(sites, depot);
                int identCode = 0;
                int count = 0;
                if (authority != null && authority.ammo != null && authority.ammo.slots != null && authority.ammo.slots.Length > 0)
                {
                    Ammo.Slot slot = authority.ammo.slots[0];
                    if (slot != null && slot.count > 0 && slot.id != Identifiable.Id.NONE)
                    {
                        identCode = (int)slot.id;
                        count = Math.Min(slot.count, WarpDepotStatePayload.MaxSlotCount);
                    }
                }

                var payload = new WarpDepotStatePayload
                {
                    SiteId = entry.Key,
                    GadgetCode = (int)depot.ident,
                    IsPrimary = depot.isPrimary,
                    IdentCode = identCode,
                    Count = count
                };
                byte[] data = payload.Encode();
                if (data == null) continue;

                bool forced = refresh || target.HasValue || dirtyDepots.Contains(entry.Key);
                byte[] prev;
                if (!forced && sentDepots.TryGetValue(entry.Key, out prev) && prev != null && prev.SequenceEqual(data))
                    continue;

                if (!target.HasValue)
                {
                    sentDepots[entry.Key] = data;
                    dirtyDepots.Remove(entry.Key);
                }

                var frame = new CoopFrame
                {
                    Action = CoopAction.WarpDepotState,
                    Session = session,
                    Region = lastRegion,
                    Sequence = ++depotSequence,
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

        private void ReceiveDepotState(SceneContext scene, CoopFrame frame)
        {
            if (scene == null || scene.GameModel == null || frame == null || frame.Data == null) return;
            if (frame.Session != session || frame.Sequence == 0) return;
            if (scene.RegionRegistry != null && frame.Region != (int)scene.RegionRegistry.GetCurrentRegionSetId()) return;

            WarpDepotStatePayload payload;
            if (!WarpDepotStatePayload.TryDecode(frame.Data, out payload)) return;

            uint prevSeq;
            if (lastDepotStateSeq.TryGetValue(payload.SiteId, out prevSeq) && !WorldFrame.IsNewer(frame.Sequence, prevSeq))
                return;

            GadgetSiteModel site;
            if (!scene.GameModel.AllGadgetSites().TryGetValue(payload.SiteId, out site) || site == null) return;

            WarpDepotModel depot = site.attached as WarpDepotModel;
            if (depot == null || payload.GadgetCode != (int)depot.ident) return;

            lastDepotStateSeq[payload.SiteId] = frame.Sequence;
            depot.isPrimary = payload.IsPrimary;

            if (depot.ammo == null) depot.ammo = new AmmoModel();
            if (depot.ammo.slots == null || depot.ammo.slots.Length == 0)
                depot.ammo.slots = new Ammo.Slot[1];

            if (payload.Count <= 0 || payload.IdentCode <= 0)
                depot.ammo.slots[0] = null;
            else
                depot.ammo.slots[0] = new Ammo.Slot((Identifiable.Id)payload.IdentCode, payload.Count);
        }

        private bool ReceiveDepotAction(SceneContext scene, ulong sender, CoopFrame frame)
        {
            if (scene == null || scene.GameModel == null || frame == null || frame.Data == null) return false;
            if (frame.Session != session || frame.Sequence == 0) return false;
            if (frame.Region != lastRegion) return false;

            RemoteAvatar peer;
            if (!avatars.TryGetValue(sender, out peer) || !GuestSpawns.Present(peer, Time.realtimeSinceStartup))
                return false;

            uint prevSeq;
            if (lastDepotActionSeq.TryGetValue(sender, out prevSeq) && !WorldFrame.IsNewer(frame.Sequence, prevSeq))
                return false;

            DepotActionPayload payload;
            if (!DepotActionPayload.TryDecode(frame.Data, out payload)) return false;

            var sites = scene.GameModel.AllGadgetSites();
            GadgetSiteModel site;
            if (!sites.TryGetValue(payload.SiteId, out site) || site == null) return false;
            if (site.transform == null || (site.transform.position - peer.Position).sqrMagnitude > MaxDepotInteractDistSqr)
                return false;

            WarpDepotModel depot = site.attached as WarpDepotModel;
            if (depot == null || payload.GadgetCode != (int)depot.ident) return false;

            GuestBag bag;
            if (!bags.TryGetValue(sender, out bag) || bag == null) return false;

            Identifiable.Id itemId = (Identifiable.Id)payload.IdentCode;
            if (!Enum.IsDefined(typeof(Identifiable.Id), itemId) || itemId == Identifiable.Id.NONE) return false;
            if (!EntityMirrors.Supports(itemId) || EntityMirrors.IsHoldableLarge(itemId)) return false;

            WarpDepotModel authority = ResolvePrimaryDepot(sites, depot);
            if (authority == null) return false;
            if (authority.ammo == null) authority.ammo = new AmmoModel();
            if (authority.ammo.slots == null || authority.ammo.slots.Length == 0)
                authority.ammo.slots = new Ammo.Slot[1];

            int amount = payload.Amount;
            Ammo.Slot slot = authority.ammo.slots[0];
            int maxSlotCount = GetDepotSlotMax(authority, itemId);

            if (payload.Op == DepotActionPayload.OpWithdraw)
            {
                if (slot == null || slot.count < amount || slot.id != itemId) return false;
                if (!CanGuestBagAccept(scene, bag, itemId, amount)) return false;

                lastDepotActionSeq[sender] = frame.Sequence;

                int remaining = slot.count - amount;
                authority.ammo.slots[0] = remaining <= 0 ? null : new Ammo.Slot(itemId, remaining);

                if (!TryAddToGuestBag(scene, bag, itemId, amount))
                {
                    authority.ammo.slots[0] = new Ammo.Slot(itemId, remaining + amount);
                    return false;
                }
            }
            else
            {
                // Deposits go through the single physical path (WorldMessage.Release -> host SiloCatcher.OnTriggerEnter).
                return false;
            }

            if (bag.Changed != Identifiable.Id.NONE)
            {
                WorldFrame inv = bag.State(session, bag.Changed);
                if (!transport.SendWorldTo(sender, inv)) unsentBags.Add(sender);
            }

            MarkDepotGroupDirty(scene, depot.ident, payload.SiteId);
            SendDepots(scene, false, null);
            return true;
        }

        private static WarpDepotModel ResolvePrimaryDepot(Dictionary<string, GadgetSiteModel> sites, WarpDepotModel depot)
        {
            if (depot == null) return null;
            if (depot.isPrimary) return depot;
            foreach (var entry in sites)
            {
                WarpDepotModel other = entry.Value == null ? null : entry.Value.attached as WarpDepotModel;
                if (other != null && other.ident == depot.ident && other.isPrimary)
                    return other;
            }
            return depot;
        }

        private static int GetDepotSlotMax(WarpDepotModel depot, Identifiable.Id itemId)
        {
            if (depot != null && depot.transform != null)
            {
                LinkedSiloStorage linked = depot.transform.GetComponentInChildren<LinkedSiloStorage>();
                if (linked != null && linked.maxAmmo > 0)
                    return Math.Min(linked.maxAmmo, WarpDepotStatePayload.MaxSlotCount);
            }
            return DefaultDepotSlotMax;
        }

        private static Dictionary<Identifiable.Id, byte> GetGuestBagCounts(GuestBag bag)
        {
            if (bag == null || GuestBagCountsField == null) return null;
            return GuestBagCountsField.GetValue(bag) as Dictionary<Identifiable.Id, byte>;
        }

        private static int GetGuestBagCount(GuestBag bag, Identifiable.Id itemId)
        {
            var counts = GetGuestBagCounts(bag);
            if (counts == null) return 0;
            byte value;
            return counts.TryGetValue(itemId, out value) ? value : 0;
        }

        private static int GetGuestBagCapacity(SceneContext scene)
        {
            if (scene == null || scene.GameModel == null) return 20;
            return Mathf.Clamp(scene.GameModel.GetPlayerModel().maxAmmo, 20, 100);
        }

        private static bool CanGuestBagAccept(SceneContext scene, GuestBag bag, Identifiable.Id itemId, int amount)
        {
            var counts = GetGuestBagCounts(bag);
            if (counts == null || amount <= 0 || !bag.CanTake(itemId)) return false;
            byte existing;
            counts.TryGetValue(itemId, out existing);
            return existing + amount <= GetGuestBagCapacity(scene);
        }

        private static bool TryTakeFromGuestBag(GuestBag bag, Identifiable.Id itemId, int amount)
        {
            var counts = GetGuestBagCounts(bag);
            if (counts == null || amount <= 0) return false;
            byte existing;
            if (!counts.TryGetValue(itemId, out existing) || existing < amount) return false;
            counts[itemId] = (byte)(existing - amount);
            bag.Changed = itemId;
            return true;
        }

        private static bool TryAddToGuestBag(SceneContext scene, GuestBag bag, Identifiable.Id itemId, int amount)
        {
            var counts = GetGuestBagCounts(bag);
            if (counts == null || amount <= 0 || !CanGuestBagAccept(scene, bag, itemId, amount)) return false;
            byte existing;
            counts.TryGetValue(itemId, out existing);
            counts[itemId] = (byte)(existing + amount);
            bag.Changed = itemId;
            return true;
        }
    }
}
