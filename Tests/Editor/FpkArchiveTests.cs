using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace MusafirEx.ZoidsFullmetalCrash2Unity.Tests
{
    public class FpkArchiveTests
    {
        static void WriteU32(byte[] target, int index, uint value)
        {
            target[index] = (byte)(value >> 24);
            target[index + 1] = (byte)(value >> 16);
            target[index + 2] = (byte)(value >> 8);
            target[index + 3] = (byte)value;
        }

        static byte[] Archive(int recordSize, byte[] packed, uint unpackedSize)
        {
            int offset = 16 + recordSize;
            var bytes = new byte[offset + packed.Length];
            WriteU32(bytes, 0, 0x1234);
            WriteU32(bytes, 4, 1);
            WriteU32(bytes, 8, 16);
            WriteU32(bytes, 12, (uint)bytes.Length);
            var name = Encoding.ASCII.GetBytes(recordSize == 48 ? "example/folder/data.bin" : "data.bin");
            Buffer.BlockCopy(name, 0, bytes, 16, name.Length);
            WriteU32(bytes, offset - 12, (uint)offset);
            WriteU32(bytes, offset - 8, (uint)packed.Length);
            WriteU32(bytes, offset - 4, unpackedSize);
            Buffer.BlockCopy(packed, 0, bytes, offset, packed.Length);
            return bytes;
        }

        [TestCase(32)]
        [TestCase(48)]
        public void ReadsManifestAndStoredEntry(int recordSize)
        {
            var data = new byte[] { 1, 2, 3 };
            using (var stream = new MemoryStream(Archive(recordSize, data, 3)))
            {
                var a = FpkArchive.Read(stream);
                Assert.AreEqual(recordSize, a.RecordSize);
                Assert.AreEqual(0x1234u, a.HeaderValue);
                Assert.AreEqual(1, a.Entries.Count);
                Assert.AreEqual((uint)(16 + recordSize), a.Entries[0].Offset);
                Assert.IsFalse(a.Entries[0].IsCompressed);
                CollectionAssert.AreEqual(data, FpkArchive.ReadEntry(stream, 0));
            }
        }

        [Test]
        public void ReadsCompressedEntry()
        {
            // One literal then a five-byte overlapping short copy.
            var packed = new byte[] { 0x98, 0x41, 0xFF };
            using (var stream = new MemoryStream(Archive(48, packed, 6)))
                CollectionAssert.AreEqual(Encoding.ASCII.GetBytes("AAAAAA"), FpkArchive.ReadEntry(stream, 0));
        }

        [Test]
        public void RejectsBadArchiveLengthAndOffset()
        {
            var data = Archive(48, new byte[] { 1 }, 1);
            WriteU32(data, 12, 16);
            Assert.Throws<InvalidDataException>(() => FpkArchive.Read(new MemoryStream(data)));
            WriteU32(data, 12, (uint)data.Length);
            WriteU32(data, 52, 999999u);
            Assert.Throws<InvalidDataException>(() => FpkArchive.Read(new MemoryStream(data)));
        }

        [Test]
        public void PrsLiteralLongAndExtendedCopy()
        {
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, EightingPrs.Decode(new byte[] { 0xE0, 1, 2, 3 }, 3));
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, EightingPrs.Decode(new byte[] { 0xFF, 1, 2, 3, 4, 5, 6, 7, 8, 0x80, 9 }, 9));
            CollectionAssert.AreEqual(Encoding.ASCII.GetBytes("AAAA"), EightingPrs.Decode(new byte[] { 0xA0, 0x41, 0xFF, 0xF9 }, 4));
            CollectionAssert.AreEqual(Encoding.ASCII.GetBytes("AAAAAAAAA"), EightingPrs.Decode(new byte[] { 0xA0, 0x41, 0xFF, 0xF8, 7 }, 9));
        }

        [Test]
        public void PrsRejectsMalformedStreams()
        {
            Assert.Throws<EndOfStreamException>(() => EightingPrs.Decode(new byte[] { 0x80 }, 1));
            Assert.Throws<InvalidDataException>(() => EightingPrs.Decode(new byte[] { 0, 0xFF }, 2));
            Assert.Throws<InvalidDataException>(() => EightingPrs.Decode(new byte[] { 0x98, 0x41, 0xFF }, 2));
        }
    }
}
