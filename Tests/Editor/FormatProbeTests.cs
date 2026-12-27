using System;
using NUnit.Framework;

namespace MusafirEx.ZoidsFullmetalCrash2Unity.Tests
{
    public class FormatProbeTests
    {
        [Test]
        public void ReadsBothEndianOrders()
        {
            var bytes = new byte[] { 0x80, 0x02, 0x03, 0x04 };
            Assert.AreEqual(0x80020304u, FormatProbe.ReadU32(bytes, 0, false));
            Assert.AreEqual(0x04030280u, FormatProbe.ReadU32(bytes, 0, true));
        }

        [Test]
        public void DetectsEmbeddedSignatureAndPartialScan()
        {
            var bytes = new byte[] { 1, 2, 0, 0x20, 0xAF, 0x30 };
            string text = FormatProbe.Describe(bytes, 64, "synthetic.fpk");
            StringAssert.Contains("prefix only", text);
            StringAssert.Contains("Signature hint @ 0x2: Nintendo TPL magic", text);
        }

        [Test]
        public void HandlesEmptyAndTruncatedInputs()
        {
            StringAssert.Contains("(empty)", FormatProbe.Describe(new byte[0], 0, "empty"));
            StringAssert.Contains("No known signature", FormatProbe.Describe(new byte[] { 0, 0x20, 0xAF }, 3, "short"));
            Assert.Throws<ArgumentOutOfRangeException>(() => FormatProbe.ReadU32(new byte[3], 0, false));
        }
    }
}
