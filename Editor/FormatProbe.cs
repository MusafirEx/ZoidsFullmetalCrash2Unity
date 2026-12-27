using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    // Signature hits are hints, not validated container or model structures.
    public static class FormatProbe
    {
        public const int MaxBytes = 1024 * 1024;
        const int MaxHits = 32;
        static readonly Dictionary<byte, List<Magic>> Magics = BuildMagics();

        sealed class Magic
        {
            public string Label;
            public byte[] Bytes;
        }

        static Dictionary<byte, List<Magic>> BuildMagics()
        {
            var result = new Dictionary<byte, List<Magic>>();
            Action<string, byte[]> add = (label, bytes) =>
            {
                if (!result.TryGetValue(bytes[0], out var bucket))
                    result[bytes[0]] = bucket = new List<Magic>();
                bucket.Add(new Magic { Label = label, Bytes = bytes });
            };
            Action<string, string> ascii = (label, value) => add(label, Encoding.ASCII.GetBytes(value));
            ascii("FPK text marker", "FPK");
            ascii("TMO text marker", "TMO");
            ascii("SSM text marker", "SSM");
            ascii("BRRES", "bres");
            ascii("J3D BMD", "J3D2bmd3");
            ascii("J3D BDL", "J3D2bdl4");
            ascii("J3D BCK", "J3D1bck1");
            ascii("Yaz0", "Yaz0");
            ascii("Yay0", "Yay0");
            ascii("RARC", "RARC");
            ascii("DDS", "DDS ");
            ascii("NARC", "NARC");
            add("Nintendo TPL magic", new byte[] { 0x00, 0x20, 0xAF, 0x30 });
            add("Nintendo U8 magic", new byte[] { 0x55, 0xAA, 0x38, 0x2D });
            add("PNG", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
            return result;
        }

        public static string InspectFile(string path, string displayPath, int maxBytes = 262144)
        {
            if (maxBytes < 1 || maxBytes > MaxBytes)
                throw new ArgumentOutOfRangeException(nameof(maxBytes));
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                long length = stream.Length;
                var data = new byte[(int)Math.Min(length, maxBytes)];
                int count = 0;
                while (count < data.Length)
                {
                    int read = stream.Read(data, count, data.Length - count);
                    if (read == 0) break;
                    count += read;
                }
                if (count != data.Length) Array.Resize(ref data, count);
                return Describe(data, length, displayPath);
            }
        }

        public static string Describe(byte[] data, long fileLength, string displayPath)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (fileLength < data.Length) throw new ArgumentOutOfRangeException(nameof(fileLength));
            var sb = new StringBuilder();
            sb.AppendLine(displayPath);
            sb.AppendLine("Size: " + fileLength + " bytes; scanned: " + data.Length + " bytes" +
                (data.Length < fileLength ? " (prefix only)" : " (entire file)"));
            int header = Math.Min(data.Length, 64);
            sb.AppendLine("Header (hex): " + (header == 0 ? "(empty)" : BitConverter.ToString(data, 0, header).Replace('-', ' ')));
            var words = new StringBuilder();
            for (int i = 0; i + 4 <= Math.Min(32, data.Length); i += 4)
            {
                uint be = ReadU32(data, i, false);
                uint le = ReadU32(data, i, true);
                if (words.Length > 0) words.Append(" | ");
                words.Append(i.ToString("X2")).Append(": BE=").Append(be.ToString("X8"))
                    .Append(" LE=").Append(le.ToString("X8"));
            }
            sb.AppendLine("Header words (hex, endian unconfirmed): " + words);
            int hits = 0;
            for (int i = 0; i < data.Length && hits < MaxHits; i++)
            {
                if (!Magics.TryGetValue(data[i], out var candidates)) continue;
                foreach (var candidate in candidates)
                {
                    if (candidate.Bytes.Length > data.Length - i) continue;
                    bool matches = true;
                    for (int j = 0; j < candidate.Bytes.Length; j++)
                        if (data[i + j] != candidate.Bytes[j]) { matches = false; break; }
                    if (!matches) continue;
                    sb.AppendLine("Signature hint @ 0x" + i.ToString("X") + ": " + candidate.Label);
                    if (++hits == MaxHits) break;
                }
            }
            if (hits == 0) sb.AppendLine("No known signature in scanned bytes.");
            if (hits == MaxHits) sb.AppendLine("Signature hit limit reached.");
            return sb.ToString();
        }

        public static uint ReadU32(byte[] data, int offset, bool littleEndian)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (offset < 0 || offset > data.Length - 4) throw new ArgumentOutOfRangeException(nameof(offset));
            if (littleEndian)
                return (uint)data[offset] | ((uint)data[offset + 1] << 8) |
                       ((uint)data[offset + 2] << 16) | ((uint)data[offset + 3] << 24);
            return ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) |
                   ((uint)data[offset + 2] << 8) | data[offset + 3];
        }
    }
}
