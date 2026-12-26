using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using MonomiPark.SlimeRancher.DataModel;
using Job = ExchangeDirector.OfferType;
using Offer = ExchangeDirector.Offer;
using Item = ExchangeDirector.ItemEntry;
using Request = ExchangeDirector.RequestedItemEntry;
using Special = ExchangeDirector.NonIdentReward;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private byte[] jobState;
        private uint revision;
        private float nextJobs, refreshJobs, requestUntil;
        private int pendingJob = -1;
        private bool remoteChat;
        private readonly Dictionary<ulong, float> lastChoice = new Dictionary<ulong, float>();

        private static void InstallJobs(Harmony h)
        {
            foreach (string method in new[] { "Update", "TryAccept", "RewardsDidSpawn" })
                Hook(h, typeof(ExchangeDirector), method, "OwnsJobs", true);
            Hook(h, typeof(ExchangeDirector), "SelectDailyOffer", "SelectDaily", true);
            Hook(h, typeof(ExchangeDirector), "MaybeStartNext", "StartSpecial", true);
            Hook(h, typeof(ExchangeDirector), "CreateRancherChatUI", "RouteChat", true);
            Hook(h, typeof(ExchangeDirector), "OfferDidChange", "JobsChanged");
        }

        private static bool OwnsJobs() { return !GuestVacuumActive; }
        private static void JobsChanged() { if (Hosting) active.nextJobs = 0; }

        private static bool RouteChat(Job __0, ref bool __result)
        {
            if (Hosting && active.remoteChat)
            {
                // Vanilla unlocks the area in the dialogue close handler. A remote
                // acceptance must not open a blocking chat on the host's screen.
                var progress = SceneContext.Instance.ProgressDirector;
                if (__0 == Job.OGDEN) progress.SetUniqueProgress(ProgressDirector.ProgressType.UNLOCK_WILDS);
                if (__0 == Job.MOCHI) progress.SetUniqueProgress(ProgressDirector.ProgressType.UNLOCK_VALLEY);
                if (__0 == Job.VIKTOR) progress.SetUniqueProgress(ProgressDirector.ProgressType.UNLOCK_SLIMULATIONS);
                __result = true;
                return false;
            }
            return guestSession == null || guestSession.pendingJob != (int)__0 || Time.realtimeSinceStartup >= guestSession.requestUntil;
        }

        private static bool SelectDaily(string __0)
        {
            if (!GuestVacuumActive) return true;
            var world = SceneContext.Instance.GameModel.GetWorldModel();
            int index = world.pendingOfferRancherIds.IndexOf(__0);
            if (index >= 0) guestSession.RequestJob(Job.GENERAL, index);
            return false;
        }

        private static bool StartSpecial(ExchangeDirector __instance, Job __0, ref bool __result)
        {
            if (!GuestVacuumActive) return true;
            var scene = SceneContext.Instance;
            if (scene.GameModel.GetWorldModel().currOffers.ContainsKey(__0)) return false;
            foreach (var entry in __instance.progressOffers)
                if (entry.specialOfferType == __0 && scene.ProgressDirector.GetProgress(entry.progressType) < entry.rewardLevels.Length)
                {
                    guestSession.RequestJob(__0, (int)__0);
                    __result = true;
                    break;
                }
            return false;
        }

        private void RequestJob(Job job, int index)
        {
            if (jobState == null || InDifferentWorld || (pendingJob >= 0 && Time.realtimeSinceStartup < requestUntil)) return;
            pendingJob = (int)job;
            requestUntil = Time.realtimeSinceStartup + 4f;
            transport.SendWorldSync(new CoopFrame { Action = job == Job.GENERAL ? CoopAction.Choose : CoopAction.StartJob,
                Session = session, Region = lastRegion, Sequence = revision, Value = index }.Encode());
        }

        private void ChooseJob(SceneContext scene, ulong sender, CoopFrame f)
        {
            float now = Time.realtimeSinceStartup;
            float last;
            if (lastChoice.TryGetValue(sender, out last) && now - last < .2f) return;
            lastChoice[sender] = now;
            var world = scene.GameModel.GetWorldModel();
            var directory = scene.ExchangeDirector;
            // Check the actual live board too. A local acceptance can be newer
            // than the last broadcast in the very same frame.
            if (f.Sequence == revision && jobState != null && PackJobs(world).SequenceEqual(jobState))
            {
                var types = f.Action == CoopAction.Choose ? Job.GENERAL : (Job)f.Value;
                bool nearby = false;
                foreach (var station in UnityEngine.Object.FindObjectsOfType<ExchangeChatActivator>())
                    if (station.offerTypes != null && Array.IndexOf(station.offerTypes, types) >= 0 &&
                        (station.transform.position - avatars[sender].Position).sqrMagnitude < 144f)
                    { nearby = true; break; }
                if (nearby && f.Action == CoopAction.Choose && f.Value < world.pendingOfferRancherIds.Count)
                    directory.SelectDailyOffer(world.pendingOfferRancherIds[f.Value], world.pendingOfferRancherIds.Count == 1);
                if (nearby && f.Action == CoopAction.StartJob && (types == Job.OGDEN || types == Job.MOCHI || types == Job.VIKTOR))
                {
                    remoteChat = true;
                    try { directory.MaybeStartNext(types); }
                    finally { remoteChat = false; }
                }
            }
            SyncJobs(scene, now, sender, true);
        }

        private void SyncJobs(SceneContext scene, float now, ulong target = 0, bool reply = false)
        {
            if (target == 0 && now < nextJobs) return;
            nextJobs = now + 1f;
            var data = PackJobs(scene.GameModel.GetWorldModel());
            if (data.Length + 42 > CoopFrame.MaximumSize) return;
            bool changed = jobState == null || !data.SequenceEqual(jobState);
            if (changed) { revision++; jobState = data; }
            bool all = changed || now >= refreshJobs;
            if (!all && target == 0) return;
            if (all) refreshJobs = now + 10f;
            var frame = new CoopFrame { Action = CoopAction.Offers, Session = session, Region = lastRegion,
                Sequence = revision, Data = data, Actor = reply ? unchecked((long)target) : 0 };
            if (all) transport.SendWorldSync(frame.Encode());
            else transport.SendWorldSyncTo(target, frame.Encode());
        }

        private void ApplyJobs(SceneContext scene, CoopFrame f)
        {
            if (jobState != null && f.Sequence != revision && !WorldFrame.IsNewer(f.Sequence, revision)) return;
            var world = scene.GameModel.GetWorldModel();
            bool changed = jobState == null || !f.Data.SequenceEqual(jobState) || !PackJobs(world).SequenceEqual(f.Data);
            if (changed && !UnpackJobs(world, f.Data)) return;
            jobState = f.Data;
            revision = f.Sequence;
            if (changed && scene.ExchangeDirector.onOfferChanged != null) scene.ExchangeDirector.onOfferChanged();
            if (pendingJob < 0 || (f.Actor == 0 || unchecked((ulong)f.Actor) != transport.LocalPlayerId)) return;
            var job = (Job)pendingJob;
            pendingJob = -1;
            if (Time.realtimeSinceStartup < requestUntil && world.currOffers.ContainsKey(job))
                scene.ExchangeDirector.CreateRancherChatUI(job, job != Job.GENERAL);
        }

        // Encode item lists explicitly. Deserializing a board must never call
        // TryAccept, awarders, generators, mail, or the economy a second time.
        internal static byte[] PackJobs(WorldModel w)
        {
            using (var stream = new MemoryStream())
            using (var b = new BinaryWriter(stream))
            {
                b.Write(w.nextDailyOfferCreateTime);
                foreach (var names in new[] { w.pendingOfferRancherIds, w.lastOfferRancherIds })
                {
                    b.Write((byte)names.Count);
                    foreach (var name in names) b.Write(name ?? "");
                }
                b.Write((byte)w.currOffers.Count);
                foreach (var pair in w.currOffers.OrderBy(p => p.Key))
                {
                    var o = pair.Value;
                    b.Write((byte)pair.Key);
                    b.Write(o.offerId ?? ""); b.Write(o.rancherId ?? "");
                    b.Write(o.expireTime); b.Write(o.earlyExchangeTime);
                    b.Write((byte)o.requests.Count);
                    foreach (var item in o.requests) { WriteItem(b, item); b.Write(item.progress); }
                    b.Write((byte)o.rewards.Count);
                    foreach (var item in o.rewards) WriteItem(b, item);
                }
                return stream.ToArray();
            }
        }
        private static void WriteItem(BinaryWriter b, Item item)
        {
            b.Write((int)item.id); b.Write(item.count); b.Write((int)item.specReward);
        }
        private static Item ReadItem(BinaryReader b)
        {
            var id = (Identifiable.Id)b.ReadInt32();
            int count = b.ReadInt32();
            var special = (Special)b.ReadInt32();
            if (count < 0 || count > 1000000 || (int)id < 0 || !Enum.IsDefined(typeof(Special), special))
                throw new InvalidDataException();
            return new Item(id, count, special);
        }

        internal static bool UnpackJobs(WorldModel w, byte[] bytes)
        {
            // Validate the entire message before replacing the previous board.
            try
            {
                using (var b = new BinaryReader(new MemoryStream(bytes, false)))
                {
                    double time = b.ReadDouble();
                    if (double.IsNaN(time)) return false;
                    var pending = new List<string>();
                    var last = new List<string>();
                    foreach (var names in new[] { pending, last })
                    {
                        int n = b.ReadByte();
                        if (n > 16) return false;
                        for (int i = 0; i < n; i++) names.Add(b.ReadString());
                    }
                    int size = b.ReadByte();
                    if (size > 7) return false;
                    var offers = new Dictionary<Job, Offer>();
                    for (int i = 0; i < size; i++)
                    {
                        var type = (Job)b.ReadByte();
                        if (!Enum.IsDefined(typeof(Job), type) || offers.ContainsKey(type)) return false;
                        string key = b.ReadString(), rancher = b.ReadString();
                        double expires = b.ReadDouble(), early = b.ReadDouble();
                        if (key.Length > 256 || rancher.Length > 64 || double.IsNaN(expires) || double.IsNaN(early)) return false;
                        var requests = new List<Request>();
                        var rewards = new List<Item>();
                        int count = b.ReadByte();
                        if (count > 32) return false;
                        for (int j = 0; j < count; j++)
                        {
                            var it = ReadItem(b);
                            int progress = b.ReadInt32();
                            if (progress < 0 || progress > it.count) return false;
                            requests.Add(new Request(it.id, it.count, progress, it.specReward));
                        }
                        count = b.ReadByte();
                        if (count > 32) return false;
                        for (int j = 0; j < count; j++) rewards.Add(ReadItem(b));
                        offers.Add(type, new Offer(key, rancher, expires, early, requests, rewards));
                    }
                    if (b.BaseStream.Position != bytes.Length) return false;
                    w.nextDailyOfferCreateTime = time;
                    w.pendingOfferRancherIds = pending; w.lastOfferRancherIds = last;
                    w.currOffers = offers;
                    return true;
                }
            }
            catch (IOException) { return false; }
            catch (InvalidDataException) { return false; }
            catch (FormatException) { return false; }
            catch (ArgumentException) { return false; }
        }
    }
}
