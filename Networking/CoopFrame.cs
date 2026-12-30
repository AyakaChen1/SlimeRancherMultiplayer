using System;
using System.IO;

namespace SlimeRancherMultiplayer
{
    internal enum CoopAction : byte
    {
        Sale = 1, Chomp, Coins, Bite, Burst, Offers, Choose, StartJob, Effect, Journal,
        Order, Receipt, Ledger, Dawn, Knockout, Cleared, DroneState, DroneProgram, DronePose,
        ExtractorState, ExtractorInteract, WarpDepotState, DepotAction, SnareState, SnareAction, ToyBuy, ToyReceipt, AppearanceState,
        SpecialQuestState, SpecialQuestAction, EcologyEvent, ZoneState, DecorizerState, DecorizerAction,
        ValleyAction, ValleyState
    }

    internal enum RanchOrder : byte
    {
        Club = 1, Build, Upgrade, Demolish, ClearCrop, Blueprint, Fabricate,
        Place, PickUp, Remove, RemovePair, Sleep
    }

    // Reliable one-shot events have their own sequence, independent of lossy poses.
    // Only the host sends effects, damage, time and authoritative balances.
    // Clients send selections, purchase requests and their own knockouts.
    internal sealed class CoopFrame
    {
        internal const byte Kind = 27;
        internal const int MaximumSize = 4096;
        internal CoopAction Action;
        internal ulong Session;
        internal long Actor;
        internal uint Sequence;
        internal int Value, Region;
        internal float X, Y, Z;
        internal byte[] Data;

        internal byte[] Encode()
        {
            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write(Kind); w.Write((byte)Action); w.Write(Session); w.Write(Sequence);
                w.Write(Region); w.Write(Value); w.Write(X); w.Write(Y); w.Write(Z); w.Write(Actor);
                if (Data != null) w.Write(Data);
                return stream.ToArray();
            }
        }

        internal static bool TryDecode(byte[] bytes, bool host, out CoopFrame frame)
        {
            frame = null;
            if (bytes == null || bytes.Length < 42 || bytes.Length > MaximumSize || bytes[0] != Kind) return false;
            var action = (CoopAction)bytes[1];
            if (action < CoopAction.Sale || action > CoopAction.ValleyState ||
                host != (action == CoopAction.Choose || action == CoopAction.StartJob || action == CoopAction.Journal ||
                         action == CoopAction.Order || action == CoopAction.Knockout || action == CoopAction.DroneProgram ||
                         action == CoopAction.ExtractorInteract ||
                         action == CoopAction.DepotAction || action == CoopAction.SnareAction || action == CoopAction.ToyBuy ||
                         action == CoopAction.SpecialQuestAction || action == CoopAction.DecorizerAction ||
                         action == CoopAction.ValleyAction) ||
                (action == CoopAction.Offers || action == CoopAction.Ledger || action == CoopAction.Order ||
                 action == CoopAction.DroneState || action == CoopAction.DroneProgram || action == CoopAction.DronePose ||
                 action == CoopAction.ExtractorState || action == CoopAction.ExtractorInteract ||
                 action == CoopAction.WarpDepotState || action == CoopAction.DepotAction ||
                 action == CoopAction.SnareState || action == CoopAction.SnareAction || action == CoopAction.ToyBuy ||
                 action == CoopAction.AppearanceState ||
                 action == CoopAction.SpecialQuestState || action == CoopAction.SpecialQuestAction ||
                 action == CoopAction.EcologyEvent || action == CoopAction.ZoneState ||
                 action == CoopAction.DecorizerState || action == CoopAction.DecorizerAction ||
                 action == CoopAction.ValleyAction || action == CoopAction.ValleyState) != (bytes.Length > 42)) return false;
            using (var r = new BinaryReader(new MemoryStream(bytes, false)))
            {
                r.ReadUInt16();
                var f = new CoopFrame { Action = action, Session = r.ReadUInt64(), Sequence = r.ReadUInt32(),
                    Region = r.ReadInt32(), Value = r.ReadInt32(), X = r.ReadSingle(), Y = r.ReadSingle(), Z = r.ReadSingle(), Actor = r.ReadInt64() };
                if (f.Session == 0 || !(Math.Abs(f.X) < 100000 && Math.Abs(f.Y) < 100000 && Math.Abs(f.Z) < 100000)) return false;
                if (bytes.Length > 42) f.Data = r.ReadBytes(bytes.Length - 42);
                if (action == CoopAction.Order && (f.Sequence == 0 || f.Value < 1 || f.Value > (int)RanchOrder.Sleep ||
                    f.Actor < 0 || f.Actor > int.MaxValue || f.Data.Length < 4 || f.Data.Length > 100)) return false;
                if (action == CoopAction.DroneState && (f.Data == null || f.Data.Length < 4 || f.Data.Length > MaximumSize - 42)) return false;
                if (action == CoopAction.DroneProgram && (f.Data == null || f.Data.Length < 4 || f.Data.Length > MaximumSize - 42)) return false;
                if (action == CoopAction.DronePose && (f.Data == null || f.Data.Length < 20 || f.Data.Length > 512)) return false;
                if ((action == CoopAction.ExtractorState || action == CoopAction.ExtractorInteract ||
                     action == CoopAction.WarpDepotState || action == CoopAction.DepotAction ||
                     action == CoopAction.SnareState || action == CoopAction.SnareAction || action == CoopAction.ToyBuy ||
                     action == CoopAction.AppearanceState ||
                     action == CoopAction.SpecialQuestState || action == CoopAction.SpecialQuestAction ||
                     action == CoopAction.EcologyEvent || action == CoopAction.ZoneState ||
                     action == CoopAction.DecorizerState || action == CoopAction.DecorizerAction ||
                     action == CoopAction.ValleyAction || action == CoopAction.ValleyState) &&
                    (f.Data == null || f.Data.Length < 4 || f.Data.Length > MaximumSize - 42)) return false;
                if (action == CoopAction.ToyReceipt && (f.Sequence == 0 || f.Value < 0 || f.Value > 3)) return false;
                if (action == CoopAction.Receipt && (f.Actor < 1 || f.Actor > (int)RanchOrder.Sleep || f.Value < 0 || f.Value > 2)) return false;
                if (action == CoopAction.Dawn && (f.Actor <= 0 || f.Actor > 1000000000000L)) return false;
                if ((action == CoopAction.Knockout || action == CoopAction.Cleared) &&
                    (f.Sequence == 0 || f.Actor <= 0 || f.Actor > uint.MaxValue)) return false;
                if (action == CoopAction.Bite && (f.Value <= 0 || f.Value > 500)) return false;
                if (action == CoopAction.Sale && (f.Value < 0 || f.Value > 1000000)) return false;
                if (action == CoopAction.Chomp && (f.Value < 0 || f.Value > 2)) return false;
                if (action == CoopAction.Burst && (f.Value < 0 || f.Value > 500 || Math.Abs(f.X) > 5 || Math.Abs(f.Y) > 5 || Math.Abs(f.Z) > 5)) return false;
                if (action == CoopAction.Coins && (f.Value < 1 || f.Value > 6)) return false;
                if (action == CoopAction.Effect && ((f.Value & 255) < 1 || (f.Value & 255) > 14 ||
                    f.Value < 0 || (f.Value >> 8) > short.MaxValue)) return false;
                if (host && (f.Value < 0 || f.Value > 15)) return false;
                frame = f;
                return true;
            }
        }
    }
}
