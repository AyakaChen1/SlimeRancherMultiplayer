using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;
using Progress = ProgressDirector.ProgressType;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private byte[] lastLedger;
        private uint ledgerId, appliedLedger;
        private float nextLedger, repeatLedger;

        private void SyncLedger(SceneContext scene, float now, bool force)
        {
            nextLedger = now + .45f;
            var data = PackLedger(scene);
            if (!force && now < repeatLedger && lastLedger != null && data.SequenceEqual(lastLedger)) return;
            if (data.Length + 42 > CoopFrame.MaximumSize)
            {
                Debug.LogWarning("[SRMP] Science inventory too large for this version");
                nextLedger = now + 10f;
                return;
            }
            lastLedger = data;
            repeatLedger = now + 6f;
            var f = new CoopFrame { Action = CoopAction.Ledger, Sequence = ++ledgerId, Session = session,
                Value = scene.PlayerState.GetCurrency(), Data = data };
            transport.SendWorldSync(f.Encode());
        }

        // A complete inventory replaces previous counts, including consumed items.
        // Placed counts are derived by the game's site lifecycle on each machine.
        internal static byte[] PackLedger(SceneContext scene)
        {
            var m = scene.GameModel.GetGadgetsModel();
            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write(scene.RanchDirector.IsPartnerUnlocked());
                w.Write(scene.ProgressDirector.GetProgress(Progress.CORPORATE_PARTNER));
                var ids = new HashSet<Gadget.Id>(m.blueprints);
                ids.UnionWith(m.availBlueprints);
                ids.UnionWith(m.registeredBlueprints);
                ids.UnionWith(m.gadgets.Keys);
                w.Write((ushort)ids.Count);
                foreach (var id in ids.OrderBy(id => (int)id))
                {
                    int count;
                    m.gadgets.TryGetValue(id,out count);
                    w.Write((int)id);
                    w.Write((byte)((m.blueprints.Contains(id) ? 1 : 0) | (m.availBlueprints.Contains(id) ? 2 : 0)
                        | (m.registeredBlueprints.Contains(id) ? 4 : 0)));
                    w.Write(count);
                }
                w.Write((ushort)m.craftMatCounts.Count);
                foreach (var entry in m.craftMatCounts.OrderBy(x => (int)x.Key))
                {
                    w.Write((int)entry.Key);
                    w.Write(entry.Value);
                }
                return stream.ToArray();
            }
        }

        private static bool DecodeLedger(byte[] packet, GadgetsModel model, out bool unlocked, out int rank)
        {
            unlocked = false;
            rank = 0;
            using (var r = new BinaryReader(new MemoryStream(packet,false)))
            {
                if (packet.Length < 9 || packet[0] > 1) return false;
                unlocked = r.ReadBoolean();
                rank = r.ReadInt32();
                int count = r.ReadUInt16();
                if (rank < 0 || rank > 28 || count * 9 + 9 > packet.Length) return false;
                var seen = new HashSet<Gadget.Id>();
                for (int i = 0; i < count; i++)
                {
                    var id = (Gadget.Id)r.ReadInt32();
                    int flags = r.ReadByte(), n = r.ReadInt32();
                    if (!seen.Add(id) || flags > 7 || n < 0 || n > 1000000 || !Enum.IsDefined(typeof(Gadget.Id),id)) return false;
                    if ((flags & 1) != 0) model.blueprints.Add(id);
                    if ((flags & 2) != 0) model.availBlueprints.Add(id);
                    if ((flags & 4) != 0) model.registeredBlueprints.Add(id);
                    if (n > 0) model.gadgets[id] = n;
                }
                int materials = r.ReadUInt16();
                if (r.BaseStream.Position + materials * 8 != packet.Length) return false;
                for (int i = 0; i < materials; i++)
                {
                    var id = (Identifiable.Id)r.ReadInt32();
                    int n = r.ReadInt32();
                    if (model.craftMatCounts.ContainsKey(id) || !Enum.IsDefined(typeof(Identifiable.Id),id) || n < 0 || n > 1000000)
                        return false;
                    model.craftMatCounts[id] = n;
                }
            }
            return true;
        }

        private void ApplyLedger(SceneContext scene, CoopFrame f)
        {
            if (appliedLedger != 0 && !WorldFrame.IsNewer(f.Sequence,appliedLedger)) return;
            var data = new GadgetsModel();
            bool unlocked;
            int rank;
            if (f.Value < 0 || !DecodeLedger(f.Data,data,out unlocked,out rank)) { SyncErrors++; return; }
            appliedLedger = f.Sequence;
            var p = scene.ProgressDirector;
            var m = scene.GameModel.GetGadgetsModel();
            bool changed = !m.blueprints.SetEquals(data.blueprints) || !m.availBlueprints.SetEquals(data.availBlueprints) ||
                !m.registeredBlueprints.SetEquals(data.registeredBlueprints) || !SameCounts(m.gadgets,data.gadgets) ||
                !SameCounts(m.craftMatCounts,data.craftMatCounts);
            bool refresh = lastLedger == null || unlocked != scene.RanchDirector.IsPartnerUnlocked() ||
                rank != BitConverter.ToInt32(lastLedger,1) || scene.PlayerState.GetCurrency() != f.Value;
            if (unlocked) p.SetUniqueProgress(Progress.CORPORATE_PARTNER_UNLOCK);
            if (rank != p.GetProgress(Progress.CORPORATE_PARTNER)) p.SetProgress(Progress.CORPORATE_PARTNER,rank);
            if (lastLedger == null || rank != BitConverter.ToInt32(lastLedger,1)) ClubUnlocks(scene,rank);
            lastLedger = f.Data;
            scene.GameModel.GetPlayerModel().currency = f.Value;
            if (refresh) RefreshClub();
            if (!changed) return;
            m.blueprints.Clear(); m.blueprints.UnionWith(data.blueprints);
            m.availBlueprints.Clear(); m.availBlueprints.UnionWith(data.availBlueprints);
            m.registeredBlueprints.Clear(); m.registeredBlueprints.UnionWith(data.registeredBlueprints);
            m.gadgets.Clear();
            foreach (var item in data.gadgets) m.gadgets.Add(item.Key,item.Value);
            m.craftMatCounts.Clear();
            foreach (var item in data.craftMatCounts) m.craftMatCounts.Add(item.Key,item.Value);
            foreach (var shop in UnityEngine.Object.FindObjectsOfType<GadgetBlueprintUI>()) shop.RebuildUI();
            foreach (var shop in UnityEngine.Object.FindObjectsOfType<FabricateGadgetUI>()) shop.BuildUI();
        }

        private static bool SameCounts<T>(Dictionary<T,int> a, Dictionary<T,int> b)
        {
            if (a.Count != b.Count) return false;
            int n;
            foreach (var item in a)
                if (!b.TryGetValue(item.Key,out n) || n != item.Value) return false;
            return true;
        }
    }
}
