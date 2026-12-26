using System;
using System.IO;
using System.Text;

namespace SlimeRancherMultiplayer
{
    internal sealed class WarpDepotStatePayload
    {
        internal const int MaxTextBytes = 128;
        internal const int MaxPayloadBytes = CoopFrame.MaximumSize - 42;
        internal const int MaxSlotCount = 1000;

        internal string SiteId;
        internal int GadgetCode;
        internal bool IsPrimary;
        internal int IdentCode;
        internal int Count;

        internal byte[] Encode()
        {
            if (string.IsNullOrEmpty(SiteId)) return null;
            if (GadgetCode < 0 || IdentCode < 0 || Count < 0 || Count > MaxSlotCount) return null;

            byte[] siteBytes = EncodeText(SiteId);
            if (siteBytes == null || siteBytes.Length == 0) return null;

            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write((byte)1);
                w.Write((ushort)siteBytes.Length);
                w.Write(siteBytes);
                w.Write(GadgetCode);
                w.Write((byte)(IsPrimary ? 1 : 0));
                w.Write(IdentCode);
                w.Write(Count);

                byte[] result = stream.ToArray();
                if (result.Length > MaxPayloadBytes) return null;
                return result;
            }
        }

        internal static bool TryDecode(byte[] data, out WarpDepotStatePayload payload)
        {
            payload = null;
            if (data == null || data.Length < 17 || data.Length > MaxPayloadBytes) return false;

            try
            {
                using (var stream = new MemoryStream(data, false))
                using (var r = new BinaryReader(stream))
                {
                    if (r.ReadByte() != 1) return false;
                    string siteId = ReadText(r, data.Length);
                    if (string.IsNullOrEmpty(siteId)) return false;
                    if (stream.Position + 13 > data.Length) return false;

                    int gadgetCode = r.ReadInt32();
                    byte isPrimaryByte = r.ReadByte();
                    int identCode = r.ReadInt32();
                    int count = r.ReadInt32();

                    if (stream.Position != data.Length) return false;
                    if (gadgetCode < 0 || isPrimaryByte > 1 || identCode < 0 || count < 0 || count > MaxSlotCount)
                        return false;

                    payload = new WarpDepotStatePayload
                    {
                        SiteId = siteId,
                        GadgetCode = gadgetCode,
                        IsPrimary = isPrimaryByte == 1,
                        IdentCode = identCode,
                        Count = count
                    };
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        internal static byte[] EncodeText(string value)
        {
            if (value == null) return null;
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            if (bytes.Length > MaxTextBytes) return null;
            for (int i = 0; i < bytes.Length; i++)
                if (bytes[i] < 32 || bytes[i] == 127) return null;
            return bytes;
        }

        internal static string ReadText(BinaryReader r, int totalLength)
        {
            if (r.BaseStream.Position + 2 > totalLength) return null;
            int len = r.ReadUInt16();
            if (len > MaxTextBytes || r.BaseStream.Position + len > totalLength) return null;
            if (len == 0) return "";
            byte[] bytes = r.ReadBytes(len);
            for (int i = 0; i < bytes.Length; i++)
                if (bytes[i] < 32 || bytes[i] == 127) return null;
            return Encoding.UTF8.GetString(bytes);
        }
    }

    internal sealed class DepotActionPayload
    {
        internal const byte OpDeposit = 1;
        internal const byte OpWithdraw = 2;
        internal const byte MaxAmount = 100;

        internal string SiteId;
        internal int GadgetCode;
        internal byte Op;
        internal int IdentCode;
        internal byte Amount;

        internal byte[] Encode()
        {
            if (string.IsNullOrEmpty(SiteId)) return null;
            if (GadgetCode < 0 || (Op != OpDeposit && Op != OpWithdraw)) return null;
            if (IdentCode <= 0 || Amount == 0 || Amount > MaxAmount) return null;

            byte[] siteBytes = WarpDepotStatePayload.EncodeText(SiteId);
            if (siteBytes == null || siteBytes.Length == 0) return null;

            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write((byte)1);
                w.Write((ushort)siteBytes.Length);
                w.Write(siteBytes);
                w.Write(GadgetCode);
                w.Write(Op);
                w.Write(IdentCode);
                w.Write(Amount);

                byte[] result = stream.ToArray();
                if (result.Length > WarpDepotStatePayload.MaxPayloadBytes) return null;
                return result;
            }
        }

        internal static bool TryDecode(byte[] data, out DepotActionPayload payload)
        {
            payload = null;
            if (data == null || data.Length < 14 || data.Length > WarpDepotStatePayload.MaxPayloadBytes) return false;

            try
            {
                using (var stream = new MemoryStream(data, false))
                using (var r = new BinaryReader(stream))
                {
                    if (r.ReadByte() != 1) return false;
                    string siteId = WarpDepotStatePayload.ReadText(r, data.Length);
                    if (string.IsNullOrEmpty(siteId)) return false;
                    if (stream.Position + 10 > data.Length) return false;

                    int gadgetCode = r.ReadInt32();
                    byte op = r.ReadByte();
                    int identCode = r.ReadInt32();
                    byte amount = r.ReadByte();

                    if (stream.Position != data.Length) return false;
                    if (gadgetCode < 0 || (op != OpDeposit && op != OpWithdraw) ||
                        identCode <= 0 || amount == 0 || amount > MaxAmount)
                        return false;

                    payload = new DepotActionPayload
                    {
                        SiteId = siteId,
                        GadgetCode = gadgetCode,
                        Op = op,
                        IdentCode = identCode,
                        Amount = amount
                    };
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }
    }

    internal sealed class SnareStatePayload
    {
        internal string SiteId;
        internal int GadgetCode;
        internal int BaitTypeId;
        internal int SnaredTypeId;

        internal byte[] Encode()
        {
            if (string.IsNullOrEmpty(SiteId)) return null;
            if (GadgetCode < 0 || BaitTypeId < 0 || SnaredTypeId < 0) return null;

            byte[] siteBytes = WarpDepotStatePayload.EncodeText(SiteId);
            if (siteBytes == null || siteBytes.Length == 0) return null;

            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write((byte)1);
                w.Write((ushort)siteBytes.Length);
                w.Write(siteBytes);
                w.Write(GadgetCode);
                w.Write(BaitTypeId);
                w.Write(SnaredTypeId);

                byte[] result = stream.ToArray();
                if (result.Length > WarpDepotStatePayload.MaxPayloadBytes) return null;
                return result;
            }
        }

        internal static bool TryDecode(byte[] data, out SnareStatePayload payload)
        {
            payload = null;
            if (data == null || data.Length < 16 || data.Length > WarpDepotStatePayload.MaxPayloadBytes) return false;

            try
            {
                using (var stream = new MemoryStream(data, false))
                using (var r = new BinaryReader(stream))
                {
                    if (r.ReadByte() != 1) return false;
                    string siteId = WarpDepotStatePayload.ReadText(r, data.Length);
                    if (string.IsNullOrEmpty(siteId)) return false;
                    if (stream.Position + 12 > data.Length) return false;

                    int gadgetCode = r.ReadInt32();
                    int baitTypeId = r.ReadInt32();
                    int snaredTypeId = r.ReadInt32();

                    if (stream.Position != data.Length) return false;
                    if (gadgetCode < 0 || baitTypeId < 0 || snaredTypeId < 0) return false;

                    payload = new SnareStatePayload
                    {
                        SiteId = siteId,
                        GadgetCode = gadgetCode,
                        BaitTypeId = baitTypeId,
                        SnaredTypeId = snaredTypeId
                    };
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }
    }

    internal sealed class SnareActionPayload
    {
        internal const byte OpSetBait = 1;

        internal string SiteId;
        internal int GadgetCode;
        internal byte Op;
        internal int BaitTypeId;

        internal byte[] Encode()
        {
            if (string.IsNullOrEmpty(SiteId)) return null;
            if (GadgetCode < 0 || Op != OpSetBait || BaitTypeId <= 0) return null;

            byte[] siteBytes = WarpDepotStatePayload.EncodeText(SiteId);
            if (siteBytes == null || siteBytes.Length == 0) return null;

            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write((byte)1);
                w.Write((ushort)siteBytes.Length);
                w.Write(siteBytes);
                w.Write(GadgetCode);
                w.Write(Op);
                w.Write(BaitTypeId);

                byte[] result = stream.ToArray();
                if (result.Length > WarpDepotStatePayload.MaxPayloadBytes) return null;
                return result;
            }
        }

        internal static bool TryDecode(byte[] data, out SnareActionPayload payload)
        {
            payload = null;
            if (data == null || data.Length < 13 || data.Length > WarpDepotStatePayload.MaxPayloadBytes) return false;

            try
            {
                using (var stream = new MemoryStream(data, false))
                using (var r = new BinaryReader(stream))
                {
                    if (r.ReadByte() != 1) return false;
                    string siteId = WarpDepotStatePayload.ReadText(r, data.Length);
                    if (string.IsNullOrEmpty(siteId)) return false;
                    if (stream.Position + 9 > data.Length) return false;

                    int gadgetCode = r.ReadInt32();
                    byte op = r.ReadByte();
                    int baitTypeId = r.ReadInt32();

                    if (stream.Position != data.Length) return false;
                    if (gadgetCode < 0 || op != OpSetBait || baitTypeId <= 0) return false;

                    payload = new SnareActionPayload
                    {
                        SiteId = siteId,
                        GadgetCode = gadgetCode,
                        Op = op,
                        BaitTypeId = baitTypeId
                    };
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
