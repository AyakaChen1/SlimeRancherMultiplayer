using System;
using System.IO;

namespace SlimeRancherMultiplayer
{
    internal enum EcologyEventKind : byte
    {
        DayNightState = 1,
        LuckyCoins = 2,
        GoldPlort = 3,
        LargoTransform = 4,
        TarrTransform = 5,
        CropRotten = 6
    }

    internal sealed class EcologyEventPayload
    {
        internal const int MaxPayloadBytes = CoopFrame.MaximumSize - 42;
        internal const byte FlagIsNight = 1;
        internal const byte FlagFastForward = 2;

        internal EcologyEventKind Kind;
        internal long ActorId;
        internal int SourceSpecies;
        internal int ResultSpecies;
        internal int Count;
        internal double WorldTime;
        internal float DayFraction;
        internal float X;
        internal float Y;
        internal float Z;
        internal byte Flags;

        internal byte[] Encode()
        {
            if (Kind < EcologyEventKind.DayNightState || Kind > EcologyEventKind.CropRotten) return null;
            if (Count < 0 || Count > 1000) return null;
            if (SourceSpecies < 0 || ResultSpecies < 0) return null;
            if (double.IsNaN(WorldTime) || double.IsInfinity(WorldTime) || WorldTime < 0.0 || WorldTime > 1e12) return null;
            if (float.IsNaN(DayFraction) || float.IsInfinity(DayFraction) || DayFraction < 0f || DayFraction > 1.001f) return null;
            if (!IsFiniteCoord(X) || !IsFiniteCoord(Y) || !IsFiniteCoord(Z)) return null;
            if ((Flags & ~(FlagIsNight | FlagFastForward)) != 0) return null;

            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write((byte)1);
                w.Write((byte)Kind);
                w.Write(ActorId);
                w.Write(SourceSpecies);
                w.Write(ResultSpecies);
                w.Write(Count);
                w.Write(WorldTime);
                w.Write(DayFraction);
                w.Write(X);
                w.Write(Y);
                w.Write(Z);
                w.Write(Flags);

                byte[] result = stream.ToArray();
                if (result.Length > MaxPayloadBytes) return null;
                return result;
            }
        }

        internal static bool TryDecode(byte[] data, out EcologyEventPayload payload)
        {
            payload = null;
            if (data == null || data.Length != 47 || data.Length > MaxPayloadBytes) return false;

            try
            {
                using (var stream = new MemoryStream(data, false))
                using (var r = new BinaryReader(stream))
                {
                    if (r.ReadByte() != 1) return false;
                    var kind = (EcologyEventKind)r.ReadByte();
                    if (kind < EcologyEventKind.DayNightState || kind > EcologyEventKind.CropRotten) return false;

                    long actorId = r.ReadInt64();
                    int sourceSpecies = r.ReadInt32();
                    int resultSpecies = r.ReadInt32();
                    int count = r.ReadInt32();
                    double worldTime = r.ReadDouble();
                    float dayFraction = r.ReadSingle();
                    float x = r.ReadSingle();
                    float y = r.ReadSingle();
                    float z = r.ReadSingle();
                    byte flags = r.ReadByte();

                    if (stream.Position != data.Length) return false;
                    if (count < 0 || count > 1000) return false;
                    if (sourceSpecies < 0 || resultSpecies < 0) return false;
                    if (double.IsNaN(worldTime) || double.IsInfinity(worldTime) || worldTime < 0.0 || worldTime > 1e12) return false;
                    if (float.IsNaN(dayFraction) || float.IsInfinity(dayFraction) || dayFraction < 0f || dayFraction > 1.001f) return false;
                    if (!IsFiniteCoord(x) || !IsFiniteCoord(y) || !IsFiniteCoord(z)) return false;
                    if ((flags & ~(FlagIsNight | FlagFastForward)) != 0) return false;

                    payload = new EcologyEventPayload
                    {
                        Kind = kind,
                        ActorId = actorId,
                        SourceSpecies = sourceSpecies,
                        ResultSpecies = resultSpecies,
                        Count = count,
                        WorldTime = worldTime,
                        DayFraction = dayFraction,
                        X = x,
                        Y = y,
                        Z = z,
                        Flags = flags
                    };
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool IsFiniteCoord(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && Math.Abs(value) < 100000f;
        }
    }
}
