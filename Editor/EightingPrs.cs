using System;
using System.IO;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    /// <summary>
    /// Size-bounded Eighting PRS variant, with MSB-first control bits and overlapping copy commands.
    /// The expected output size comes from the validated archive entry, not from the compressed stream.
    /// </summary>
    public static class EightingPrs
    {
        public static byte[] Decode(byte[] input, int expectedSize)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            if (expectedSize < 0 || expectedSize > FpkArchive.MaxDecodedBytes)
                throw new ArgumentOutOfRangeException(nameof(expectedSize));
            var output = new byte[expectedSize];
            var reader = new BitReader(input);
            int pos = 0;
            while (pos < output.Length)
            {
                if (reader.Bit() != 0)
                {
                    output[pos++] = reader.Byte();
                    continue;
                }
                int distance;
                int length;
                if (reader.Bit() == 0)
                {
                    length = ((reader.Bit() << 1) | reader.Bit()) + 2;
                    distance = 256 - reader.Byte();
                }
                else
                {
                    int hi = reader.Byte();
                    int lo = reader.Byte();
                    int value = (hi << 8) | lo;
                    distance = 8192 - (value >> 3);
                    int low = lo & 7;
                    length = low == 0 ? reader.Byte() + 1 : low + 2;
                }
                if (distance <= 0 || distance > pos || length > output.Length - pos)
                    throw new InvalidDataException("Invalid PRS back-reference or decoded size overflow.");
                for (int j = 0; j < length; j++)
                {
                    output[pos] = output[pos - distance];
                    pos++;
                }
            }
            return output;
        }

        sealed class BitReader
        {
            readonly byte[] data;
            int offset;
            int mask;
            int flags;
            public BitReader(byte[] data) { this.data = data; }
            public byte Byte()
            {
                if (offset >= data.Length) throw new EndOfStreamException("Truncated PRS stream.");
                return data[offset++];
            }
            public int Bit()
            {
                if (mask == 0) { flags = Byte(); mask = 0x80; }
                int bit = (flags & mask) != 0 ? 1 : 0;
                mask >>= 1;
                return bit;
            }
        }
    }
}
