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
    }
}
