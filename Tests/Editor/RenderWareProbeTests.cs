using System;
using System.IO;
using NUnit.Framework;

namespace MusafirEx.ZoidsFullmetalCrash2Unity.Tests
{
    public class RenderWareProbeTests
    {
        static byte[] Chunk(uint type, params byte[] body)
        {
            var data = new byte[12 + body.Length];
            Write(data, 0, type);
            Write(data, 4, (uint)body.Length);
            Write(data, 8, 0x1C020037u);
            Buffer.BlockCopy(body, 0, data, 12, body.Length);
            return data;
        }

        static void Write(byte[] data, int at, uint value)
        {
            data[at] = (byte)value;
            data[at + 1] = (byte)(value >> 8);
            data[at + 2] = (byte)(value >> 16);
            data[at + 3] = (byte)(value >> 24);
        }

        [Test]
        public void ReadsContainerAndOpaqueStruct()
        {
            var body = Chunk(1, 3, 0, 0, 0);
            var payload = Chunk(0x10, body);
            string text = RenderWareProbe.Inspect(payload, "synthetic.dff");
            StringAssert.Contains("Chunks validated: 2", text);
            StringAssert.Contains("declared count = 3", text);
            StringAssert.Contains("decoded version 3.7.0.2", text);
        }

        [Test]
        public void AnimationIsOpaqueNotRecursed()
        {
            var payload = Chunk(0x1B, 1, 2, 3, 4, 5);
            string text = RenderWareProbe.Inspect(payload, "synthetic.anm");
            StringAssert.Contains("Chunks validated: 1", text);
        }

        [Test]
        public void RejectsBadChildBoundsAndWrongRoot()
        {
            var body = Chunk(1, 0, 0, 0, 0);
            Write(body, 4, uint.MaxValue);
            Assert.Throws<InvalidDataException>(() => RenderWareProbe.Inspect(Chunk(0x10, body), "bad.dff"));
            Assert.Throws<InvalidDataException>(() => RenderWareProbe.Inspect(Chunk(0x10), "bad.txd"));
        }

        [Test]
        public void VersionStamps()
        {
            Assert.AreEqual("3.7.0.2", RenderWareProbe.DecodeVersion(0x1C020037));
            Assert.AreEqual("3.6.0.3", RenderWareProbe.DecodeVersion(0x1803FFFF));
        }
    }
}
