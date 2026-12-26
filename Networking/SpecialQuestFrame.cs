using System;
using System.IO;

namespace SlimeRancherMultiplayer
{
    internal struct SpecialQuestStatePayload
    {
        internal const ushort FlagOgdenMissions = 1 << 0;
        internal const ushort FlagWilds = 1 << 1;
        internal const ushort FlagOgdenFinalChat = 1 << 2;
        internal const ushort FlagOgdenInviteMail = 1 << 3;
        internal const ushort FlagMochiMissions = 1 << 4;
        internal const ushort FlagValley = 1 << 5;
        internal const ushort FlagMochiFinalChat = 1 << 6;
        internal const ushort FlagMochiInviteMail = 1 << 7;
        internal const ushort FlagViktorMissions = 1 << 8;
        internal const ushort FlagSlimulations = 1 << 9;
        internal const ushort FlagViktorFinalChat = 1 << 10;
        internal const ushort FlagViktorInviteMail = 1 << 11;
        internal const ushort AllValidFlags = 0x0FFF;

        internal const byte OfferOgden = 1 << 0;
        internal const byte OfferOgdenRecur = 1 << 1;
        internal const byte OfferMochi = 1 << 2;
        internal const byte OfferMochiRecur = 1 << 3;
        internal const byte OfferViktor = 1 << 4;
        internal const byte OfferViktorRecur = 1 << 5;
        internal const byte AllValidOfferBits = 0x3F;

        private const int WireSize = 27;

        internal int OgdenProgress;
        internal int MochiProgress;
        internal int ViktorProgress;
        internal int OgdenOfferProgress;
        internal int MochiOfferProgress;
        internal int ViktorOfferProgress;
        internal ushort UnlockFlags;
        internal byte ActiveOfferMask;

        internal byte[] Encode()
        {
            if (OgdenProgress < 0 || OgdenProgress > 3 ||
                MochiProgress < 0 || MochiProgress > 3 ||
                ViktorProgress < 0 || ViktorProgress > 3)
                return null;
            if (OgdenOfferProgress < 0 || OgdenOfferProgress > 1000 ||
                MochiOfferProgress < 0 || MochiOfferProgress > 1000 ||
                ViktorOfferProgress < 0 || ViktorOfferProgress > 1000)
                return null;
            if ((UnlockFlags & ~AllValidFlags) != 0 || (ActiveOfferMask & ~AllValidOfferBits) != 0)
                return null;

            using (MemoryStream stream = new MemoryStream(WireSize))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(OgdenProgress);
                writer.Write(MochiProgress);
                writer.Write(ViktorProgress);
                writer.Write(OgdenOfferProgress);
                writer.Write(MochiOfferProgress);
                writer.Write(ViktorOfferProgress);
                writer.Write(UnlockFlags);
                writer.Write(ActiveOfferMask);
                return stream.ToArray();
            }
        }

        internal static bool TryDecode(byte[] data, out SpecialQuestStatePayload payload)
        {
            payload = new SpecialQuestStatePayload();
            if (data == null || data.Length != WireSize)
                return false;

            try
            {
                using (MemoryStream stream = new MemoryStream(data, false))
                using (BinaryReader reader = new BinaryReader(stream))
                {
                    int ogden = reader.ReadInt32();
                    int mochi = reader.ReadInt32();
                    int viktor = reader.ReadInt32();
                    int ogdenOffer = reader.ReadInt32();
                    int mochiOffer = reader.ReadInt32();
                    int viktorOffer = reader.ReadInt32();
                    ushort flags = reader.ReadUInt16();
                    byte offerMask = reader.ReadByte();

                    if (ogden < 0 || ogden > 3 || mochi < 0 || mochi > 3 || viktor < 0 || viktor > 3)
                        return false;
                    if (ogdenOffer < 0 || ogdenOffer > 1000 || mochiOffer < 0 || mochiOffer > 1000 || viktorOffer < 0 || viktorOffer > 1000)
                        return false;
                    if ((flags & ~AllValidFlags) != 0 || (offerMask & ~AllValidOfferBits) != 0)
                        return false;

                    payload.OgdenProgress = ogden;
                    payload.MochiProgress = mochi;
                    payload.ViktorProgress = viktor;
                    payload.OgdenOfferProgress = ogdenOffer;
                    payload.MochiOfferProgress = mochiOffer;
                    payload.ViktorOfferProgress = viktorOffer;
                    payload.UnlockFlags = flags;
                    payload.ActiveOfferMask = offerMask;
                    return true;
                }
            }
            catch (EndOfStreamException)
            {
                return false;
            }
        }
    }

    internal struct SpecialQuestActionPayload
    {
        internal const byte OpDeliver = 1;
        internal const byte OpStart = 2;
        private const int WireSize = 10;

        internal byte OfferType;
        internal byte Op;
        internal int IdentCode;
        internal int ExpectedStage;

        internal byte[] Encode()
        {
            if (OfferType < 1 || OfferType > 6) return null;
            if (Op != OpDeliver && Op != OpStart) return null;
            if (ExpectedStage < 0 || ExpectedStage > 3) return null;
            if (Op == OpDeliver && IdentCode <= 0) return null;
            if (Op == OpStart && IdentCode != 0) return null;

            using (MemoryStream stream = new MemoryStream(WireSize))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(OfferType);
                writer.Write(Op);
                writer.Write(IdentCode);
                writer.Write(ExpectedStage);
                return stream.ToArray();
            }
        }

        internal static bool TryDecode(byte[] data, out SpecialQuestActionPayload payload)
        {
            payload = new SpecialQuestActionPayload();
            if (data == null || data.Length != WireSize)
                return false;

            try
            {
                using (MemoryStream stream = new MemoryStream(data, false))
                using (BinaryReader reader = new BinaryReader(stream))
                {
                    byte offerType = reader.ReadByte();
                    byte op = reader.ReadByte();
                    int identCode = reader.ReadInt32();
                    int expectedStage = reader.ReadInt32();

                    if (offerType < 1 || offerType > 6) return false;
                    if (op != OpDeliver && op != OpStart) return false;
                    if (expectedStage < 0 || expectedStage > 3) return false;
                    if (op == OpDeliver && identCode <= 0) return false;
                    if (op == OpStart && identCode != 0) return false;

                    payload.OfferType = offerType;
                    payload.Op = op;
                    payload.IdentCode = identCode;
                    payload.ExpectedStage = expectedStage;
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
