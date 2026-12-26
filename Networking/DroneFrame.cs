using System;
using System.IO;
using System.Text;

namespace SlimeRancherMultiplayer
{
    internal sealed class DroneProgramData
    {
        internal string Target;
        internal string Source;
        internal string Destination;
    }

    internal sealed class DroneStatePayload
    {
        internal const int MaxPrograms = 8;
        internal const int MaxTextBytes = 128;
        internal const int MaxPayloadBytes = CoopFrame.MaximumSize - 42;

        internal string SiteId;
        internal int GadgetCode;
        internal double BatteryDepleteTime;
        internal DroneProgramData[] Programs;

        internal byte[] Encode()
        {
            if (string.IsNullOrEmpty(SiteId)) return null;
            if (GadgetCode < 0) return null;
            if (double.IsNaN(BatteryDepleteTime) || double.IsInfinity(BatteryDepleteTime)) return null;

            byte[] siteBytes = EncodeText(SiteId);
            if (siteBytes == null || siteBytes.Length == 0) return null;

            int count = Programs == null ? 0 : Programs.Length;
            if (count < 0 || count > MaxPrograms) return null;

            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write((byte)1);
                w.Write((ushort)siteBytes.Length);
                w.Write(siteBytes);
                w.Write(GadgetCode);
                w.Write(BatteryDepleteTime);
                w.Write((byte)count);

                for (int i = 0; i < count; i++)
                {
                    DroneProgramData p = Programs[i];
                    byte[] targetBytes = EncodeText(p == null ? "" : (p.Target ?? ""));
                    byte[] sourceBytes = EncodeText(p == null ? "" : (p.Source ?? ""));
                    byte[] destBytes = EncodeText(p == null ? "" : (p.Destination ?? ""));
                    if (targetBytes == null || sourceBytes == null || destBytes == null) return null;

                    w.Write((ushort)targetBytes.Length);
                    if (targetBytes.Length > 0) w.Write(targetBytes);
                    w.Write((ushort)sourceBytes.Length);
                    if (sourceBytes.Length > 0) w.Write(sourceBytes);
                    w.Write((ushort)destBytes.Length);
                    if (destBytes.Length > 0) w.Write(destBytes);
                }

                byte[] result = stream.ToArray();
                if (result.Length > MaxPayloadBytes) return null;
                return result;
            }
        }

        internal static bool TryDecode(byte[] data, out DroneStatePayload payload)
        {
            payload = null;
            if (data == null || data.Length < 16 || data.Length > MaxPayloadBytes) return false;

            try
            {
                using (var stream = new MemoryStream(data, false))
                using (var r = new BinaryReader(stream))
                {
                    byte version = r.ReadByte();
                    if (version != 1) return false;

                    string siteId = ReadText(r, data.Length);
                    if (string.IsNullOrEmpty(siteId)) return false;

                    if (stream.Position + 13 > data.Length) return false;
                    int gadgetCode = r.ReadInt32();
                    double batteryDepleteTime = r.ReadDouble();
                    int count = r.ReadByte();

                    if (gadgetCode < 0) return false;
                    if (double.IsNaN(batteryDepleteTime) || double.IsInfinity(batteryDepleteTime)) return false;
                    if (count < 0 || count > MaxPrograms) return false;

                    DroneProgramData[] programs = new DroneProgramData[count];
                    for (int i = 0; i < count; i++)
                    {
                        string target = ReadText(r, data.Length);
                        string source = ReadText(r, data.Length);
                        string dest = ReadText(r, data.Length);
                        if (target == null || source == null || dest == null) return false;
                        programs[i] = new DroneProgramData
                        {
                            Target = target,
                            Source = source,
                            Destination = dest
                        };
                    }

                    if (stream.Position != data.Length) return false;

                    payload = new DroneStatePayload
                    {
                        SiteId = siteId,
                        GadgetCode = gadgetCode,
                        BatteryDepleteTime = batteryDepleteTime,
                        Programs = programs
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

    internal sealed class DroneProgramPayload
    {
        internal const int MaxProgramIndex = 7;

        internal string SiteId;
        internal int ProgramIndex;
        internal string Target;
        internal string Source;
        internal string Destination;

        internal byte[] Encode()
        {
            if (string.IsNullOrEmpty(SiteId)) return null;
            if (ProgramIndex < 0 || ProgramIndex > MaxProgramIndex) return null;

            byte[] siteBytes = DroneStatePayload.EncodeText(SiteId);
            byte[] targetBytes = DroneStatePayload.EncodeText(Target ?? "");
            byte[] sourceBytes = DroneStatePayload.EncodeText(Source ?? "");
            byte[] destBytes = DroneStatePayload.EncodeText(Destination ?? "");
            if (siteBytes == null || siteBytes.Length == 0 || targetBytes == null || sourceBytes == null || destBytes == null)
                return null;

            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write((byte)1);
                w.Write((ushort)siteBytes.Length);
                w.Write(siteBytes);
                w.Write((byte)ProgramIndex);
                w.Write((ushort)targetBytes.Length);
                if (targetBytes.Length > 0) w.Write(targetBytes);
                w.Write((ushort)sourceBytes.Length);
                if (sourceBytes.Length > 0) w.Write(sourceBytes);
                w.Write((ushort)destBytes.Length);
                if (destBytes.Length > 0) w.Write(destBytes);

                byte[] result = stream.ToArray();
                if (result.Length > DroneStatePayload.MaxPayloadBytes) return null;
                return result;
            }
        }

        internal static bool TryDecode(byte[] data, out DroneProgramPayload payload)
        {
            payload = null;
            if (data == null || data.Length < 10 || data.Length > DroneStatePayload.MaxPayloadBytes) return false;

            try
            {
                using (var stream = new MemoryStream(data, false))
                using (var r = new BinaryReader(stream))
                {
                    byte version = r.ReadByte();
                    if (version != 1) return false;

                    string siteId = DroneStatePayload.ReadText(r, data.Length);
                    if (string.IsNullOrEmpty(siteId)) return false;

                    if (stream.Position + 1 > data.Length) return false;
                    int index = r.ReadByte();
                    if (index < 0 || index > MaxProgramIndex) return false;

                    string target = DroneStatePayload.ReadText(r, data.Length);
                    string source = DroneStatePayload.ReadText(r, data.Length);
                    string dest = DroneStatePayload.ReadText(r, data.Length);
                    if (target == null || source == null || dest == null) return false;

                    if (stream.Position != data.Length) return false;

                    payload = new DroneProgramPayload
                    {
                        SiteId = siteId,
                        ProgramIndex = index,
                        Target = target,
                        Source = source,
                        Destination = dest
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

    internal sealed class DronePosePayload
    {
        internal const int MaxPayloadBytes = 512;

        internal string SiteId;
        internal float X;
        internal float Y;
        internal float Z;
        internal float RotY;

        internal byte[] Encode()
        {
            if (string.IsNullOrEmpty(SiteId)) return null;
            if (!IsFiniteCoord(X) || !IsFiniteCoord(Y) || !IsFiniteCoord(Z) || !IsFiniteAngle(RotY)) return null;

            byte[] siteBytes = DroneStatePayload.EncodeText(SiteId);
            if (siteBytes == null || siteBytes.Length == 0) return null;

            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write((byte)1);
                w.Write((ushort)siteBytes.Length);
                w.Write(siteBytes);
                w.Write(X);
                w.Write(Y);
                w.Write(Z);
                w.Write(RotY);

                byte[] result = stream.ToArray();
                if (result.Length > MaxPayloadBytes) return null;
                return result;
            }
        }

        internal static bool TryDecode(byte[] data, out DronePosePayload payload)
        {
            payload = null;
            if (data == null || data.Length < 20 || data.Length > MaxPayloadBytes) return false;

            try
            {
                using (var stream = new MemoryStream(data, false))
                using (var r = new BinaryReader(stream))
                {
                    byte version = r.ReadByte();
                    if (version != 1) return false;

                    string siteId = DroneStatePayload.ReadText(r, data.Length);
                    if (string.IsNullOrEmpty(siteId)) return false;

                    if (stream.Position + 16 > data.Length) return false;
                    float x = r.ReadSingle();
                    float y = r.ReadSingle();
                    float z = r.ReadSingle();
                    float rotY = r.ReadSingle();

                    if (stream.Position != data.Length) return false;
                    if (!IsFiniteCoord(x) || !IsFiniteCoord(y) || !IsFiniteCoord(z) || !IsFiniteAngle(rotY)) return false;

                    payload = new DronePosePayload
                    {
                        SiteId = siteId,
                        X = x,
                        Y = y,
                        Z = z,
                        RotY = rotY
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

        private static bool IsFiniteAngle(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && Math.Abs(value) <= 3600f;
        }
    }
}
