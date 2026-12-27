using System;
using System.IO;
using MonomiPark.SlimeRancher.Regions;

namespace SlimeRancherMultiplayer
{
    // Host-authoritative policy snapshot for cross-region / Wilds isolation.
    // Bits match RegionRegistry.RegionSetId values:
    //   bit 0 = HOME (includes main world & Wilds / Ogden's Retreat)
    //   bit 1 = DESERT
    //   bit 2 = VALLEY (Mochi's Manor / Quicksilver race - kept isolated)
    //   bit 3 = VIKTOR_LAB (kept isolated)
    //   bit 4 = SLIMULATIONS (Glitch simulation - kept isolated)
    internal struct ZoneStatePayload
    {
        internal const byte FormatVersion = 1;
        internal const byte FlagAllowSeparateInHome = 1;
        internal const byte FlagAllowWilds = 2;
        internal const byte FlagDedicatedBagIsolation = 4;
        internal const byte FlagMarketTutorialDone = 8;
        internal const byte FirestormModeShift = 4;
        internal const byte FirestormModeMask = 48; // bits 4..5: FirestormActivator.Mode (0=IDLE, 1=PREPARING, 2=ACTIVE)
        internal const byte FlagValidMask = FlagAllowSeparateInHome | FlagAllowWilds | FlagDedicatedBagIsolation | FlagMarketTutorialDone | FirestormModeMask;
        internal const int EncodedSize = 18;

        internal int HostRegionSetId;
        internal int AllowedRegionMask;
        internal int IsolatedBagRegionMask;
        internal int ActivePeerCount;
        internal byte Flags;

        internal static bool IsValidRegionSetId(int regionSetId)
        {
            return regionSetId >= (int)RegionRegistry.RegionSetId.HOME &&
                   regionSetId <= (int)RegionRegistry.RegionSetId.SLIMULATIONS;
        }

        internal static int RegionBit(int regionSetId)
        {
            if (!IsValidRegionSetId(regionSetId)) return 0;
            return 1 << regionSetId;
        }

        internal byte[] Encode()
        {
            if (!IsValidRegionSetId(HostRegionSetId)) return null;
            if ((AllowedRegionMask & ~0x1F) != 0) return null;
            if ((IsolatedBagRegionMask & ~0x1F) != 0) return null;
            if (ActivePeerCount < 0 || ActivePeerCount > 64) return null;
            if ((Flags & ~FlagValidMask) != 0) return null;

            using (MemoryStream stream = new MemoryStream(EncodedSize))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(FormatVersion);
                writer.Write(HostRegionSetId);
                writer.Write(AllowedRegionMask);
                writer.Write(IsolatedBagRegionMask);
                writer.Write(ActivePeerCount);
                writer.Write(Flags);
                return stream.ToArray();
            }
        }

        internal static bool TryDecode(byte[] data, out ZoneStatePayload payload)
        {
            payload = new ZoneStatePayload();
            if (data == null || data.Length != EncodedSize || data.Length > CoopFrame.MaximumSize - 42)
                return false;

            try
            {
                using (MemoryStream stream = new MemoryStream(data, false))
                using (BinaryReader reader = new BinaryReader(stream))
                {
                    byte version = reader.ReadByte();
                    if (version != FormatVersion) return false;

                    int hostRegion = reader.ReadInt32();
                    int allowedMask = reader.ReadInt32();
                    int isolatedBagMask = reader.ReadInt32();
                    int peerCount = reader.ReadInt32();
                    byte flags = reader.ReadByte();

                    if (!IsValidRegionSetId(hostRegion)) return false;
                    if ((allowedMask & ~0x1F) != 0) return false;
                    if ((isolatedBagMask & ~0x1F) != 0) return false;
                    if (peerCount < 0 || peerCount > 64) return false;
                    if ((flags & ~FlagValidMask) != 0) return false;

                    payload.HostRegionSetId = hostRegion;
                    payload.AllowedRegionMask = allowedMask;
                    payload.IsolatedBagRegionMask = isolatedBagMask;
                    payload.ActivePeerCount = peerCount;
                    payload.Flags = flags;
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
