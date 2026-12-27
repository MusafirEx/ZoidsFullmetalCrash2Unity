using System;
using System.IO;
using NUnit.Framework;

namespace MusafirEx.ZoidsFullmetalCrash2Unity.Tests
{
    public class GameCubeNativeMetadataTests
    {
        static void LE(byte[] data, int p, uint v)
        {
            for (int i = 0; i < 4; i++) data[p+i] = (byte)(v >> (8*i));
        }
        static void BE(byte[] data, int p, uint v)
        {
            for (int i = 0; i < 4; i++) data[p+i] = (byte)(v >> (24-8*i));
        }

        [Test]
        public void NativeGeometryChecksMixedEndianDescriptors()
        {
            // Synthetic wrapper, one position array, one four-byte display-list range.
            var bytes = new byte[68];
            LE(bytes, 0, 1); LE(bytes, 4, 56); LE(bytes, 8, 0x1C020037);
            LE(bytes, 12, 6); LE(bytes, 16, 28); LE(bytes, 20, 16);
            BE(bytes, 32, 1);
            BE(bytes, 36, 0); bytes[40] = 9; bytes[41] = 12;
            BE(bytes, 44, 12); BE(bytes, 48, 4);
            var result = GameCubeNativeMetadata.Geometry(bytes, 0, bytes.Length, 1);
            StringAssert.Contains("sections=1", result);
            StringAssert.Contains("Position", result);
            BE(bytes, 48, 100);
            Assert.Throws<InvalidDataException>(() => GameCubeNativeMetadata.Geometry(bytes, 0, bytes.Length, 1));
        }

        [Test]
        public void TextureHeaderChecksTiledByteBudget()
        {
            // Synthetic 4x4 RGB565, one mip; no game pixel data.
            var bytes = new byte[140];
            BE(bytes, 0, 6); bytes[93] = 4; bytes[95] = 4;
            bytes[96] = 16; bytes[97] = 1; bytes[98] = 4; bytes[99] = 255;
            BE(bytes, 104, 32);
            string result = GameCubeNativeMetadata.Texture(bytes, 0, bytes.Length, 0x1C020037);
            StringAssert.Contains("4x4", result);
            StringAssert.Contains("format=RGB565", result);
            StringAssert.Contains("match=True", result);
        }

        [Test]
        public void AnimationBudgetAndSkinCounts()
        {
            var anim = new byte[92];
            LE(anim, 0, 0x100); LE(anim, 4, 1); LE(anim, 8, 2); LE(anim, 16, 0x3F800000);
            StringAssert.Contains("36-byte keyframe budget matches=True", GameCubeNativeMetadata.Animation(anim, 0, anim.Length));
            var skin = new byte[21];
            LE(skin, 0, 1); LE(skin, 4, 9); LE(skin, 12, 6);
            skin[16] = 3; skin[17] = 1; skin[18] = 1;
            StringAssert.Contains("bones=3, used bones=1", GameCubeNativeMetadata.Skin(skin, 0, skin.Length));
        }

        // Original synthetic stream: two linked three-key cycles with distinct times.
        static byte[] MakeAnimation(bool byteOffsets,bool invalidLink=false)
        {
            var bytes=new byte[20+6*36];
            LE(bytes,0,0x100); LE(bytes,4,1); LE(bytes,8,6); LE(bytes,16,0x40000000);
            uint[] times={0,0,0x3f800000,0x3f000000,0x40000000,0x40000000};
            uint[] prev={4,5,0,1,2,3};
            if(invalidLink) prev[5]=2;
            for(int i=0;i<6;i++)
            {
                int p=20+i*36;
                LE(bytes,p,times[i]);
                LE(bytes,p+16,0x3f800000); // identity quaternion
                LE(bytes,p+32,byteOffsets?prev[i]*36:prev[i]);
            }
            return bytes;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AnimationAuditFindsLinkedCyclesWithoutClaimingBoneBindings(bool byteOffsets)
        {
            byte[] bytes=MakeAnimation(byteOffsets);
            string report=GameCubeNativeMetadata.Animation(bytes,0,bytes.Length);
            StringAssert.Contains("time in duration=6/6, at zero=2, at end=2, near-unit quaternions=6/6",report);
            StringAssert.Contains((byteOffsets?"36-byte offsets":"record indices")+
                ": links in range=6/6, unique predecessor targets=6, cycles=2, keys per cycle=3..3, nonchronological cycles=0",report);
            StringAssert.Contains("not verified bone bindings",report);
        }

        [Test]
        public void AnimationAuditDoesNotInferTracksFromDuplicateLinks()
        {
            byte[] bytes=MakeAnimation(false,true);
            string report=GameCubeNativeMetadata.Animation(bytes,0,bytes.Length);
            StringAssert.Contains("record indices: links in range=6/6, unique predecessor targets=5, not a one-to-one link graph",report);
            StringAssert.DoesNotContain("cycles=",report);
        }
        [Test]
        public void AnimationEndpointLinksAreReportedWithoutInventingClosedCycles()
        {
            var bytes=new byte[20+4*36];
            LE(bytes,0,0x100); LE(bytes,4,1); LE(bytes,8,4); LE(bytes,16,0x3f800000);
            for(int i=0;i<4;i++)
            {
                int p=20+i*36;
                LE(bytes,p,i<2?0u:0x3f800000u);
                LE(bytes,p+16,0x3f800000);
                LE(bytes,p+32,i<2?uint.MaxValue:(uint)(i-2)*36);
            }
            string report=GameCubeNativeMetadata.Animation(bytes,0,bytes.Length);
            StringAssert.Contains("endpoint-only candidate",report);
            StringAssert.Contains("offset=2/2 unique=2",report);
            StringAssert.Contains("start raw FFFFFFFF=2",report);
            StringAssert.DoesNotContain("cycles=",report);
        }
    }
}
