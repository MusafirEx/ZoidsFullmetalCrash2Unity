using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    /// <summary>Read-only metadata reader for Eighting-style big-endian FPK archives.</summary>
    public sealed class FpkArchive
    {
        public const int MaxEntries = 16384;
        public const int MaxDecodedBytes = 64 * 1024 * 1024;
        public uint HeaderValue { get; private set; }
        public uint ArchiveSize { get; private set; }
        public int RecordSize { get; private set; }
        public IReadOnlyList<Entry> Entries { get; private set; }

        public sealed class Entry
        {
            public string Name { get; internal set; }
            public uint Offset { get; internal set; }
            public uint PackedSize { get; internal set; }
            public uint UnpackedSize { get; internal set; }
            public bool IsCompressed => PackedSize < UnpackedSize;
            public override string ToString() =>
                Name + " | offset 0x" + Offset.ToString("X") +
                " | packed " + PackedSize + " | unpacked " + UnpackedSize +
                (IsCompressed ? " | compressed" : " | stored");
        }

        public static FpkArchive ReadFile(string path)
        {
            using (var stream = File.OpenRead(path)) return Read(stream);
        }

        // The stream must represent the whole archive and be readable and seekable.
        // The first word is retained as-is; its checksum interpretation is not verified.
        public static FpkArchive Read(Stream stream)
        {
            if (stream == null || !stream.CanRead || !stream.CanSeek)
                throw new ArgumentException("A readable, seekable stream is required.", nameof(stream));
            if (stream.Length < 16 || stream.Length > uint.MaxValue)
                throw new InvalidDataException("FPK length is outside the supported range.");
            stream.Position = 0;
            var header = ReadExact(stream, 16);
            uint headerValue = U32(header, 0);
            uint count = U32(header, 4);
            uint headerSize = U32(header, 8);
            uint archiveSize = U32(header, 12);
            if (headerSize != 16 || archiveSize != stream.Length || count > MaxEntries)
                throw new InvalidDataException("Not a supported big-endian FPK header, or entry limit exceeded.");
            if (count == 0)
            {
                if (archiveSize != 16) throw new InvalidDataException("Unexpected data in an empty archive.");
                return new FpkArchive
                {
                    HeaderValue = headerValue, ArchiveSize = archiveSize,
                    RecordSize = 0, Entries = Array.Empty<Entry>()
                };
            }
            var wide = TryReadTable(stream, (int)count, 48);
            var shortTable = TryReadTable(stream, (int)count, 32);
            if (wide != null && shortTable != null)
                throw new InvalidDataException("Ambiguous FPK entry layout (both 32 and 48 bytes validate).");
            if (wide == null && shortTable == null)
                throw new InvalidDataException("Neither supported FPK entry layout validates.");
            return new FpkArchive
            {
                HeaderValue = headerValue, ArchiveSize = archiveSize,
                RecordSize = wide != null ? 48 : 32, Entries = (wide ?? shortTable).AsReadOnly()
            };
        }

        static List<Entry> TryReadTable(Stream stream, int count, int recordSize)
        {
            long tableEnd = 16L + (long)count * recordSize;
            if (tableEnd > stream.Length) return null;
            stream.Position = 16;
            int nameSize = recordSize - 16;
            var entries = new List<Entry>(count);
            for (int i = 0; i < count; i++)
            {
                var record = ReadExact(stream, recordSize);
                int nameLength = Array.IndexOf(record, (byte)0, 0, nameSize);
                if (nameLength < 0) nameLength = nameSize;
                if (nameLength == 0) return null;
                for (int n = 0; n < nameLength; n++)
                    if (record[n] < 0x20 || record[n] == 0x7F) return null;
                uint reserved = U32(record, nameSize);
                uint offset = U32(record, nameSize + 4);
                uint packed = U32(record, nameSize + 8);
                uint unpacked = U32(record, nameSize + 12);
                if (reserved != 0 || packed > unpacked || (packed == 0 && unpacked != 0))
                    return null;
                if (packed > 0 && (offset < tableEnd || (long)offset + packed > stream.Length))
                    return null;
                if (packed == 0 && offset != 0 && (offset < tableEnd || offset > stream.Length))
                    return null;
                entries.Add(new Entry
                {
                    Name = DecodeName(record, nameLength),
                    Offset = offset, PackedSize = packed, UnpackedSize = unpacked
                });
            }
            return entries;
        }

        static string DecodeName(byte[] record, int length)
        {
            try
            {
                return Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)
                    .GetString(record, 0, length);
            }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            // Preserve non-ASCII bytes visibly if code page 932 is unavailable.
            var result = new StringBuilder();
            for (int i = 0; i < length; i++)
            {
                byte b = record[i];
                if (b < 0x80) result.Append((char)b);
                else result.Append("\\x").Append(b.ToString("X2"));
            }
            return result.ToString();
        }

        static uint U32(byte[] bytes, int index) => FormatProbe.ReadU32(bytes, index, false);

        internal static byte[] ReadExact(Stream stream, int size)
        {
            var buffer = new byte[size];
            int done = 0;
            while (done < size)
            {
                int n = stream.Read(buffer, done, size - done);
                if (n == 0) throw new EndOfStreamException("Truncated FPK input.");
                done += n;
            }
            return buffer;
        }

        public string Describe(int maximumEntries = 100)
        {
            var sb = new StringBuilder();
            sb.AppendLine("FPK: big-endian; archive bytes " + ArchiveSize +
                "; header value 0x" + HeaderValue.ToString("X8") + "; entry bytes " + RecordSize +
                "; files " + Entries.Count);
            int compressed = 0;
            foreach (var entry in Entries) if (entry.IsCompressed) compressed++;
            sb.AppendLine("Compressed entries: " + compressed);
            int count = Math.Min(Entries.Count, Math.Max(0, maximumEntries));
            for (int i = 0; i < count; i++) sb.AppendLine("  [" + i + "] " + Entries[i]);
            if (count < Entries.Count) sb.AppendLine("Entry list capped in this report.");
            return sb.ToString();
        }

        /// <summary>Revalidates the archive and reads one entry into memory; no files are created.</summary>
        public static byte[] ReadEntry(Stream stream, int index)
        {
            var archive = Read(stream);
            if (index < 0 || index >= archive.Entries.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            var entry = archive.Entries[index];
            if (entry.PackedSize > MaxDecodedBytes || entry.UnpackedSize > MaxDecodedBytes)
                throw new InvalidDataException("Entry exceeds the 64 MiB in-memory safety limit.");
            if (entry.PackedSize == 0) return Array.Empty<byte>();
            stream.Position = entry.Offset;
            var packed = ReadExact(stream, (int)entry.PackedSize);
            return entry.IsCompressed ? EightingPrs.Decode(packed, (int)entry.UnpackedSize) : packed;
        }
    }
}
