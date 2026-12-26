using System;
using System.IO;
using System.Text;

namespace SlimeRancherMultiplayer
{
    internal struct ExtractorStatePayload
    {
        internal const byte FlagPendingDestroy = 1;
        internal const byte FlagCycleEndInfinite = 2;
        internal const int MaxSiteIdBytes = 128;

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal string SiteId;
        internal int GadgetCode;
        internal int CyclesRemaining;
        internal int ProducesRemaining;
        internal double CycleEndTime;
        internal double NextProduceTime;
        internal byte Flags;

        private static bool IsValidTime(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        internal byte[] Encode()
        {
            if (string.IsNullOrEmpty(SiteId) || GadgetCode < 0 || CyclesRemaining < 0 || ProducesRemaining < 0)
                return null;
            byte[] siteBytes = Utf8.GetBytes(SiteId);
            if (siteBytes.Length == 0 || siteBytes.Length > MaxSiteIdBytes)
                return null;

            byte flags = (byte)(Flags & FlagPendingDestroy);
            double encodedCycleEnd = CycleEndTime;
            if (double.IsPositiveInfinity(encodedCycleEnd))
            {
                flags |= FlagCycleEndInfinite;
                encodedCycleEnd = 0.0;
            }
            if (!IsValidTime(encodedCycleEnd) || !IsValidTime(NextProduceTime))
                return null;

            using (MemoryStream stream = new MemoryStream(31 + siteBytes.Length))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write((byte)siteBytes.Length);
                writer.Write(siteBytes);
                writer.Write(GadgetCode);
                writer.Write(CyclesRemaining);
                writer.Write(ProducesRemaining);
                writer.Write(encodedCycleEnd);
                writer.Write(NextProduceTime);
                writer.Write(flags);
                byte[] result = stream.ToArray();
                if (result.Length > CoopFrame.MaximumSize - 42)
                    return null;
                return result;
            }
        }

        internal static bool TryDecode(byte[] data, out ExtractorStatePayload payload)
        {
            payload = new ExtractorStatePayload();
            if (data == null || data.Length < 31 || data.Length > CoopFrame.MaximumSize - 42)
                return false;

            try
            {
                using (MemoryStream stream = new MemoryStream(data, false))
                using (BinaryReader reader = new BinaryReader(stream))
                {
                    int siteLen = reader.ReadByte();
                    if (siteLen <= 0 || siteLen > MaxSiteIdBytes || 30 + siteLen != data.Length)
                        return false;
                    byte[] siteBytes = reader.ReadBytes(siteLen);
                    string siteId = Utf8.GetString(siteBytes);
                    for (int i = 0; i < siteId.Length; i++)
                        if (char.IsControl(siteId[i])) return false;

                    int gadgetCode = reader.ReadInt32();
                    int cyclesRemaining = reader.ReadInt32();
                    int producesRemaining = reader.ReadInt32();
                    double cycleEndTime = reader.ReadDouble();
                    double nextProduceTime = reader.ReadDouble();
                    byte flags = reader.ReadByte();

                    if (gadgetCode < 0 || cyclesRemaining < 0 || producesRemaining < 0)
                        return false;
                    if ((flags & ~(FlagPendingDestroy | FlagCycleEndInfinite)) != 0)
                        return false;
                    if (!IsValidTime(cycleEndTime) || !IsValidTime(nextProduceTime))
                        return false;
                    if ((flags & FlagCycleEndInfinite) != 0)
                        cycleEndTime = double.PositiveInfinity;

                    payload.SiteId = siteId;
                    payload.GadgetCode = gadgetCode;
                    payload.CyclesRemaining = cyclesRemaining;
                    payload.ProducesRemaining = producesRemaining;
                    payload.CycleEndTime = cycleEndTime;
                    payload.NextProduceTime = nextProduceTime;
                    payload.Flags = flags;
                    return true;
                }
            }
            catch (DecoderFallbackException)
            {
                return false;
            }
            catch (EndOfStreamException)
            {
                return false;
            }
        }
    }

    internal struct ExtractorInteractPayload
    {
        internal const int MaxSiteIdBytes = 128;

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal string SiteId;
        internal int GadgetCode;

        internal byte[] Encode()
        {
            if (string.IsNullOrEmpty(SiteId) || GadgetCode <= 0)
                return null;
            byte[] siteBytes = Utf8.GetBytes(SiteId);
            if (siteBytes.Length == 0 || siteBytes.Length > MaxSiteIdBytes)
                return null;

            using (MemoryStream stream = new MemoryStream(5 + siteBytes.Length))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write((byte)siteBytes.Length);
                writer.Write(siteBytes);
                writer.Write(GadgetCode);
                byte[] result = stream.ToArray();
                if (result.Length > CoopFrame.MaximumSize - 42)
                    return null;
                return result;
            }
        }

        internal static bool TryDecode(byte[] data, out ExtractorInteractPayload payload)
        {
            payload = new ExtractorInteractPayload();
            if (data == null || data.Length < 6 || data.Length > CoopFrame.MaximumSize - 42)
                return false;

            try
            {
                using (MemoryStream stream = new MemoryStream(data, false))
                using (BinaryReader reader = new BinaryReader(stream))
                {
                    int siteLen = reader.ReadByte();
                    if (siteLen <= 0 || siteLen > MaxSiteIdBytes || 5 + siteLen != data.Length)
                        return false;
                    byte[] siteBytes = reader.ReadBytes(siteLen);
                    string siteId = Utf8.GetString(siteBytes);
                    for (int i = 0; i < siteId.Length; i++)
                        if (char.IsControl(siteId[i])) return false;

                    int gadgetCode = reader.ReadInt32();
                    if (gadgetCode <= 0)
                        return false;

                    payload.SiteId = siteId;
                    payload.GadgetCode = gadgetCode;
                    return true;
                }
            }
            catch (DecoderFallbackException)
            {
                return false;
            }
            catch (EndOfStreamException)
            {
                return false;
            }
        }
    }
}
