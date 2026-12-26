using System;
using System.IO;

namespace SlimeRancherMultiplayer
{
    internal struct ToyBuyPayload
    {
        internal const int EncodedSize = 32;

        internal int IdentCode;
        internal int RegionSetId;
        internal float SpawnX;
        internal float SpawnY;
        internal float SpawnZ;
        internal float ForwardX;
        internal float ForwardY;
        internal float ForwardZ;

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsValidCoord(float value)
        {
            return IsFinite(value) && Math.Abs(value) < 100000f;
        }

        private static bool IsValidForward(float value)
        {
            return IsFinite(value) && Math.Abs(value) <= 10f;
        }

        internal byte[] Encode()
        {
            if (IdentCode == 0 || RegionSetId < 0)
                return null;
            if (!IsValidCoord(SpawnX) || !IsValidCoord(SpawnY) || !IsValidCoord(SpawnZ))
                return null;
            if (!IsValidForward(ForwardX) || !IsValidForward(ForwardY) || !IsValidForward(ForwardZ))
                return null;

            using (MemoryStream stream = new MemoryStream(EncodedSize))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(IdentCode);
                writer.Write(RegionSetId);
                writer.Write(SpawnX);
                writer.Write(SpawnY);
                writer.Write(SpawnZ);
                writer.Write(ForwardX);
                writer.Write(ForwardY);
                writer.Write(ForwardZ);
                return stream.ToArray();
            }
        }

        internal static bool TryDecode(byte[] data, out ToyBuyPayload payload)
        {
            payload = new ToyBuyPayload();
            if (data == null || data.Length != EncodedSize || data.Length > CoopFrame.MaximumSize - 42)
                return false;

            try
            {
                using (MemoryStream stream = new MemoryStream(data, false))
                using (BinaryReader reader = new BinaryReader(stream))
                {
                    int identCode = reader.ReadInt32();
                    int regionSetId = reader.ReadInt32();
                    float spawnX = reader.ReadSingle();
                    float spawnY = reader.ReadSingle();
                    float spawnZ = reader.ReadSingle();
                    float forwardX = reader.ReadSingle();
                    float forwardY = reader.ReadSingle();
                    float forwardZ = reader.ReadSingle();

                    if (identCode == 0 || regionSetId < 0)
                        return false;
                    if (!IsValidCoord(spawnX) || !IsValidCoord(spawnY) || !IsValidCoord(spawnZ))
                        return false;
                    if (!IsValidForward(forwardX) || !IsValidForward(forwardY) || !IsValidForward(forwardZ))
                        return false;

                    payload.IdentCode = identCode;
                    payload.RegionSetId = regionSetId;
                    payload.SpawnX = spawnX;
                    payload.SpawnY = spawnY;
                    payload.SpawnZ = spawnZ;
                    payload.ForwardX = forwardX;
                    payload.ForwardY = forwardY;
                    payload.ForwardZ = forwardZ;
                    return true;
                }
            }
            catch (EndOfStreamException)
            {
                return false;
            }
        }
    }

    internal struct PaletteSelectionEntry
    {
        internal int TypeCode;
        internal int PaletteCode;
    }

    internal struct SlimeAppearanceEntry
    {
        internal int IdentCode;
        internal int SaveSetCode;
    }

    internal struct AppearanceStatePayload
    {
        internal const byte FormatVersion = 1;
        internal const int MaxPalettes = 64;
        internal const int MaxSlimes = 256;
        internal const int HeaderSize = 5;

        internal PaletteSelectionEntry[] Palettes;
        internal SlimeAppearanceEntry[] Slimes;

        internal byte[] Encode()
        {
            int paletteCount = Palettes == null ? 0 : Palettes.Length;
            int slimeCount = Slimes == null ? 0 : Slimes.Length;
            if (paletteCount > MaxPalettes || slimeCount > MaxSlimes)
                return null;

            int totalBytes = HeaderSize + (paletteCount + slimeCount) * 8;
            if (totalBytes > CoopFrame.MaximumSize - 42)
                return null;

            using (MemoryStream stream = new MemoryStream(totalBytes))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(FormatVersion);
                writer.Write((ushort)paletteCount);
                for (int i = 0; i < paletteCount; i++)
                {
                    if (Palettes[i].TypeCode < 0 || Palettes[i].PaletteCode < 0)
                        return null;
                    writer.Write(Palettes[i].TypeCode);
                    writer.Write(Palettes[i].PaletteCode);
                }
                writer.Write((ushort)slimeCount);
                for (int i = 0; i < slimeCount; i++)
                {
                    if (Slimes[i].IdentCode == 0 || Slimes[i].SaveSetCode < 0)
                        return null;
                    writer.Write(Slimes[i].IdentCode);
                    writer.Write(Slimes[i].SaveSetCode);
                }
                return stream.ToArray();
            }
        }

        internal static bool TryDecode(byte[] data, out AppearanceStatePayload payload)
        {
            payload = new AppearanceStatePayload();
            if (data == null || data.Length < HeaderSize || data.Length > CoopFrame.MaximumSize - 42)
                return false;

            try
            {
                using (MemoryStream stream = new MemoryStream(data, false))
                using (BinaryReader reader = new BinaryReader(stream))
                {
                    byte version = reader.ReadByte();
                    if (version != FormatVersion)
                        return false;

                    int paletteCount = reader.ReadUInt16();
                    if (paletteCount > MaxPalettes)
                        return false;
                    if (HeaderSize + paletteCount * 8 > data.Length)
                        return false;

                    PaletteSelectionEntry[] palettes = new PaletteSelectionEntry[paletteCount];
                    for (int i = 0; i < paletteCount; i++)
                    {
                        int typeCode = reader.ReadInt32();
                        int paletteCode = reader.ReadInt32();
                        if (typeCode < 0 || paletteCode < 0)
                            return false;
                        palettes[i] = new PaletteSelectionEntry { TypeCode = typeCode, PaletteCode = paletteCode };
                    }

                    int slimeCount = reader.ReadUInt16();
                    if (slimeCount > MaxSlimes)
                        return false;
                    if (HeaderSize + (paletteCount + slimeCount) * 8 != data.Length)
                        return false;

                    SlimeAppearanceEntry[] slimes = new SlimeAppearanceEntry[slimeCount];
                    for (int i = 0; i < slimeCount; i++)
                    {
                        int identCode = reader.ReadInt32();
                        int saveSetCode = reader.ReadInt32();
                        if (identCode == 0 || saveSetCode < 0)
                            return false;
                        slimes[i] = new SlimeAppearanceEntry { IdentCode = identCode, SaveSetCode = saveSetCode };
                    }

                    payload.Palettes = palettes;
                    payload.Slimes = slimes;
                    return true;
                }
            }
            catch (EndOfStreamException)
            {
                return false;
            }
        }
    }
}
