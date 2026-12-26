using System;
using System.IO;
using System.Text;

namespace SlimeRancherMultiplayer
{
    internal struct DecorizerSlotEntry
    {
        internal int IdentCode;
        internal int Count;
    }

    internal struct DecorizerSelectionEntry
    {
        internal string StorageId;
        internal int SelectedIdentCode;
    }

    internal sealed class DecorizerStatePayload
    {
        internal const byte FormatVersion = 1;
        internal const int MaxSlots = 256;
        internal const int MaxSelections = 32;
        internal const int MaxTextBytes = 128;
        internal const int MaxCount = 99999;
        internal const int MaxPayloadBytes = CoopFrame.MaximumSize - 42;

        internal DecorizerSlotEntry[] Slots;
        internal DecorizerSelectionEntry[] Selections;

        internal byte[] Encode()
        {
            int slotCount = Slots == null ? 0 : Slots.Length;
            int selCount = Selections == null ? 0 : Selections.Length;
            if (slotCount > MaxSlots || selCount > MaxSelections) return null;

            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write(FormatVersion);
                w.Write((ushort)slotCount);
                for (int i = 0; i < slotCount; i++)
                {
                    if (Slots[i].IdentCode <= 0 || Slots[i].Count < 0 || Slots[i].Count > MaxCount)
                        return null;
                    w.Write(Slots[i].IdentCode);
                    w.Write(Slots[i].Count);
                }

                w.Write((ushort)selCount);
                for (int i = 0; i < selCount; i++)
                {
                    byte[] idBytes = EncodeText(Selections[i].StorageId);
                    if (idBytes == null || idBytes.Length == 0 || Selections[i].SelectedIdentCode < 0)
                        return null;
                    w.Write((ushort)idBytes.Length);
                    w.Write(idBytes);
                    w.Write(Selections[i].SelectedIdentCode);
                }

                byte[] result = stream.ToArray();
                if (result.Length > MaxPayloadBytes) return null;
                return result;
            }
        }

        internal static bool TryDecode(byte[] data, out DecorizerStatePayload payload)
        {
            payload = null;
            if (data == null || data.Length < 5 || data.Length > MaxPayloadBytes) return false;

            try
            {
                using (var stream = new MemoryStream(data, false))
                using (var r = new BinaryReader(stream))
                {
                    if (r.ReadByte() != FormatVersion) return false;

                    int slotCount = r.ReadUInt16();
                    if (slotCount > MaxSlots) return false;
                    if (stream.Position + (long)slotCount * 8 + 2 > data.Length) return false;

                    var slots = new DecorizerSlotEntry[slotCount];
                    for (int i = 0; i < slotCount; i++)
                    {
                        int identCode = r.ReadInt32();
                        int count = r.ReadInt32();
                        if (identCode <= 0 || count < 0 || count > MaxCount) return false;
                        slots[i] = new DecorizerSlotEntry { IdentCode = identCode, Count = count };
                    }

                    int selCount = r.ReadUInt16();
                    if (selCount > MaxSelections) return false;

                    var selections = new DecorizerSelectionEntry[selCount];
                    for (int i = 0; i < selCount; i++)
                    {
                        string storageId = ReadText(r, data.Length);
                        if (string.IsNullOrEmpty(storageId)) return false;
                        if (stream.Position + 4 > data.Length) return false;
                        int selectedCode = r.ReadInt32();
                        if (selectedCode < 0) return false;
                        selections[i] = new DecorizerSelectionEntry
                        {
                            StorageId = storageId,
                            SelectedIdentCode = selectedCode
                        };
                    }

                    if (stream.Position != data.Length) return false;

                    payload = new DecorizerStatePayload
                    {
                        Slots = slots,
                        Selections = selections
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

    internal sealed class DecorizerActionPayload
    {
        internal const byte FormatVersion = 1;
        internal const byte OpSelect = 1;
        internal const byte OpWithdraw = 2;
        internal const byte MaxAmount = 10;

        internal string StorageId;
        internal byte Op;
        internal int IdentCode;
        internal byte Amount;

        internal byte[] Encode()
        {
            if (string.IsNullOrEmpty(StorageId)) return null;
            if (Op != OpSelect && Op != OpWithdraw) return null;
            if (Op == OpSelect && IdentCode < 0) return null;
            if (Op == OpWithdraw && (IdentCode <= 0 || Amount == 0 || Amount > MaxAmount)) return null;
            if (Op == OpSelect && Amount > MaxAmount) return null;

            byte[] idBytes = DecorizerStatePayload.EncodeText(StorageId);
            if (idBytes == null || idBytes.Length == 0) return null;

            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write(FormatVersion);
                w.Write((ushort)idBytes.Length);
                w.Write(idBytes);
                w.Write(Op);
                w.Write(IdentCode);
                w.Write(Amount);

                byte[] result = stream.ToArray();
                if (result.Length > DecorizerStatePayload.MaxPayloadBytes) return null;
                return result;
            }
        }

        internal static bool TryDecode(byte[] data, out DecorizerActionPayload payload)
        {
            payload = null;
            if (data == null || data.Length < 10 || data.Length > DecorizerStatePayload.MaxPayloadBytes) return false;

            try
            {
                using (var stream = new MemoryStream(data, false))
                using (var r = new BinaryReader(stream))
                {
                    if (r.ReadByte() != FormatVersion) return false;
                    string storageId = DecorizerStatePayload.ReadText(r, data.Length);
                    if (string.IsNullOrEmpty(storageId)) return false;
                    if (stream.Position + 6 != data.Length) return false;

                    byte op = r.ReadByte();
                    int identCode = r.ReadInt32();
                    byte amount = r.ReadByte();

                    if (op != OpSelect && op != OpWithdraw) return false;
                    if (op == OpSelect && (identCode < 0 || amount > MaxAmount)) return false;
                    if (op == OpWithdraw && (identCode <= 0 || amount == 0 || amount > MaxAmount)) return false;

                    payload = new DecorizerActionPayload
                    {
                        StorageId = storageId,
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
}
