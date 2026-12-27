using System;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEngine;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    public class GameCubeDecoderTests
    {
        const uint Stamp=0x1C020037;
        static byte[] Cat(params byte[][] parts) => parts.SelectMany(p=>p).ToArray();
        static byte[] LE(params uint[] words) => words.SelectMany(w=>new[]{(byte)w,(byte)(w>>8),(byte)(w>>16),(byte)(w>>24)}).ToArray();
        static byte[] BE(params uint[] words) => words.SelectMany(w=>new[]{(byte)(w>>24),(byte)(w>>16),(byte)(w>>8),(byte)w}).ToArray();
        static byte[] BF(params float[] v) => BE(v.Select(x=>BitConverter.ToUInt32(BitConverter.GetBytes(x),0)).ToArray());
        static byte[] LF(params float[] v) => LE(v.Select(x=>BitConverter.ToUInt32(BitConverter.GetBytes(x),0)).ToArray());
        static byte[] Chunk(uint type,params byte[][] content)
        {
            byte[] body=Cat(content);
            return Cat(LE(type,(uint)body.Length,Stamp),body);
        }
        static byte[] S(string name) => Cat(Encoding.ASCII.GetBytes(name),new byte[]{0});
        internal static byte[] MakeTexture(bool alpha)
        {
            var header=new byte[104];
            header[3]=6;
            Encoding.ASCII.GetBytes("test swatch").CopyTo(header,24);
            header[93]=8;header[95]=4;header[96]=8;header[97]=1;header[98]=9;header[99]=(byte)(alpha?2:1);
            header[103]=(byte)(alpha?1:0);
            var palette=new byte[512];
            palette[2]=alpha?(byte)0x3f:(byte)0xf8;
            palette[3]=0;
            var pixels=new byte[32]; pixels[0]=1; pixels[31]=1;
            return Chunk(0x16,Chunk(1,LE(0x00030001)),Chunk(0x15,Chunk(1,header,palette,BE(32),pixels),Chunk(3)),Chunk(3));
        }
        [TestCase(false)]
        [TestCase(true)]
        public void PaletteTextureDecodesAndFlipsRows(bool alpha)
        {
            var image=GameCubeTextureDecoder.Decode(MakeTexture(alpha)).Single();
            Assert.AreEqual(8,image.Width);
            Assert.AreEqual(4,image.Height);
            Assert.AreEqual(255,image.Pixels[24].r);
            Assert.AreEqual(0,image.Pixels[24].g);
            Assert.AreEqual(alpha?109:255,image.Pixels[24].a);
            Assert.AreEqual(255,image.Pixels[7].r);
            Assert.AreEqual(0,image.Pixels[0].r);
        }
        [Test]
        public void C4PartialTileUsesHighNibbleFirstAndCropsPadding()
        {
            var header=new byte[104];
            header[3]=6; header[93]=7; header[95]=5;
            header[96]=4; header[97]=1; header[98]=8; header[99]=1;
            var palette=new byte[32];
            palette[2]=0xf8; palette[3]=0; // red
            palette[4]=0x07; palette[5]=0xe0; // green
            var pixels=new byte[32]; pixels[0]=0x12;
            byte[] txd=Chunk(0x16,Chunk(1,LE(1)),Chunk(0x15,Chunk(1,header,palette,BE(32),pixels),Chunk(3)),Chunk(3));
            var image=GameCubeTextureDecoder.Decode(txd).Single();
            Assert.AreEqual(35,image.Pixels.Length);
            Assert.AreEqual(255,image.Pixels[28].r);
            Assert.AreEqual(255,image.Pixels[29].g);
        }

        // Original synthetic 5x5 swatch uses four partial 4x4 tiles and one lower mip.
        static byte[] MakeDirectTexture(bool alpha,bool badBudget=false,bool badHeader=false)
        {
            var header=new byte[104];
            header[3]=6;
            Encoding.ASCII.GetBytes("direct test swatch").CopyTo(header,24);
            header[93]=5; header[95]=5;
            header[96]=(byte)(badHeader?8:16);
            header[97]=2; header[98]=(byte)(alpha?5:4); header[99]=255;
            header[103]=(byte)(alpha?1:0);
            var pixels=new byte[160];
            ushort[] values=alpha?new ushort[]{0xfc00,0x83e0,0x3f0f,0x801f}:
                new ushort[]{0xf800,0x07e0,0xffff,0x001f};
            for(int t=0;t<4;t++) { pixels[t*32]=(byte)(values[t]>>8); pixels[t*32+1]=(byte)values[t]; }
            for(int i=128;i<160;i++) pixels[i]=255;
            return Chunk(0x16,Chunk(1,LE(0x00030001)),
                Chunk(0x15,Chunk(1,header,BE(badBudget?128u:160u),pixels),Chunk(3)),Chunk(3));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Direct16BitTextureDecodesPartialTilesAndKeepsAlpha(bool alpha)
        {
            var image=GameCubeTextureDecoder.Decode(MakeDirectTexture(alpha)).Single();
            Assert.AreEqual(5,image.Width);
            Assert.AreEqual(5,image.Height);
            Assert.AreEqual(25,image.Pixels.Length);
            Assert.AreEqual(alpha,image.HasAlpha);
            Assert.AreEqual(new Color32(255,0,0,255),image.Pixels[20]);
            Assert.AreEqual(new Color32(0,255,0,255),image.Pixels[24]);
            Assert.AreEqual(alpha?new Color32(255,0,255,109):new Color32(255,255,255,255),image.Pixels[0]);
            Assert.AreEqual(new Color32(0,0,255,255),image.Pixels[4]);
        }

        [Test]
        public void DirectTextureRejectsIncorrectMipBudgetAndDepth()
        {
            Assert.Throws<InvalidDataException>(()=>GameCubeTextureDecoder.Decode(MakeDirectTexture(true,badBudget:true)));
            Assert.Throws<InvalidDataException>(()=>GameCubeTextureDecoder.Decode(MakeDirectTexture(false,badHeader:true)));
        }

        [Test]
        public void RejectsTruncatedDictionary()
        {
            byte[] source=MakeTexture(false);
            Array.Resize(ref source,source.Length-1);
            Assert.Throws<InvalidDataException>(()=>GameCubeTextureDecoder.Decode(source));
        }
        internal static byte[] MakeModel(bool extra,bool wide,bool duplicateGeometry=false,bool ambiguous=false,bool rigidEvidence=false)
        {
            // Original, synthetic unit triangle: one position array and one UV array.
            var corners=new System.Collections.Generic.List<byte>{0x98,0,3};
            if(ambiguous) corners.AddRange(new byte[]{0,1,1,3,2,2,0,0,0});
            else for(byte i=0;i<3;i++)
            {
                if(extra) corners.Add(0);
                for(int j=0;j<2;j++) { if(wide) corners.Add(0); corners.Add(i); }
            }
            while(corners.Count<32) corners.Add(0);
            int indexType=wide?3:2;
            byte[] nativeHeader=Cat(new byte[8],BE(2),
                BE(32),new byte[]{9,12,(byte)indexType,0},
                BE(68),new byte[]{13,8,(byte)indexType,0},BE(0,32));
            byte[] gxData=Cat(corners.ToArray(),BF(0,0,0,1,0,0,0,1,0),ambiguous?BF(0,0,1,0,0,1,0.5f,0.5f):BF(0,0,1,0,0,1));
            var material=Chunk(7,Chunk(1,LE(0,0xffffffff,0,1)),Chunk(6,Chunk(1,LE(0)),Chunk(2,S("test swatch")),Chunk(2,S("")),Chunk(3)),Chunk(3));
            byte[] inverseBind=BF(1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1);
            byte[] skin=rigidEvidence?Chunk(0x116,Chunk(1,LE(6),new byte[]{2,2,1,0,0,1},
                inverseBind,inverseBind,new byte[12])):Array.Empty<byte>();
            var geometry=Chunk(0x0f,Chunk(1,LE(0x01000000,1,3,1)),
                Chunk(8,Chunk(1,LE(1,0xffffffff)),material),
                Chunk(3,Chunk(0x50e,LE(1,1,3,3,0)),Chunk(0x510,Chunk(1,LE(6,(uint)nativeHeader.Length,(uint)gxData.Length),nativeHeader,gxData)),skin));
            uint count=duplicateGeometry?2u:1u;
            var list=duplicateGeometry?Chunk(0x1a,Chunk(1,LE(count)),geometry,geometry):Chunk(0x1a,Chunk(1,LE(count)),geometry);
            var second=duplicateGeometry?Chunk(0x14,Chunk(1,LE(0,1,4,0)),Chunk(3)):new byte[0];
            return Chunk(0x10,Chunk(1,LE(count,0,0)),
                Chunk(0x0e,Chunk(1,LE(1),LF(1,0,0,0,1,0,0,0,1,2,3,4),LE(0xffffffff,0)),Chunk(3,Chunk(0x253F2FE,S("test frame")))),
                list,Chunk(0x14,Chunk(1,LE(0,0,4,0)),Chunk(3)),second,Chunk(3));
        }
        [TestCase(false,false)]
        [TestCase(true,false)]
        [TestCase(false,true)]
        [TestCase(true,true)]
        public void UnitTriangleNativeIndices(bool extra,bool wide)
        {
            var model=GameCubeMeshDecoder.Decode(MakeModel(extra,wide));
            Assert.AreEqual("test frame",model.Frames[0].Name);
            Assert.AreEqual(2f,model.Frames[0].Local.m03);
            var g=model.Geometries.Single();
            CollectionAssert.AreEqual(new[]{0,1,2},g.Indices[0]);
            Assert.AreEqual(Vector3.right,g.Positions[1]);
            Assert.AreEqual(new Vector2(0,0),g.UV[2]);
            Assert.AreEqual("test swatch",g.Materials[0].TextureName);
            var mesh=g.CreateMesh(true);
            try
            {
                Assert.AreEqual(-1,mesh.vertices[1].x);
                CollectionAssert.AreEqual(new[]{0,2,1},mesh.triangles);
            }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }
        [Test]
        public void AmbiguousLayoutReportsEveryGeometryInsteadOfGuessing()
        {
            var data=MakeModel(false,false,duplicateGeometry:true,ambiguous:true);
            var audit=GameCubeMeshDecoder.AuditGeometryLayouts(data);
            Assert.AreEqual(2,audit.Checked);
            Assert.AreEqual(0,audit.Valid);
            Assert.AreEqual(2,audit.Failed);
            Assert.That(audit.Issues[0],Does.Contain("Geometry 0"));
            Assert.That(audit.Issues[1],Does.Contain("Geometry 1"));
            Assert.That(audit.Issues[0],Does.Contain("BinMesh total=3"));
            Assert.That(Assert.Throws<InvalidDataException>(()=>GameCubeMeshDecoder.Decode(data)).Message,
                Does.Contain("Ambiguous GX corner layout"));
            var bounded=GameCubeMeshDecoder.AuditGeometryLayouts(data,maximumGeometries:1);
            Assert.AreEqual(1,bounded.Checked);
            Assert.IsTrue(bounded.Truncated);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AmbiguousLayoutResolvedByValidatedRigidPalette(bool skinning)
        {
            var data=MakeModel(false,false,ambiguous:true,rigidEvidence:true);
            var geometry=GameCubeMeshDecoder.Decode(data,skinning).Geometries.Single();
            Assert.That(geometry.LayoutEvidence,Does.Contain("matrix-selector"));
            CollectionAssert.AreEqual(new[]{1,2,0},geometry.SourcePositionIndices);
            if(skinning)
            {
                Assert.IsNotNull(geometry.Skin);
                Assert.AreEqual(1,geometry.Skin.SourceWeights[2].boneIndex0);
            }
            else Assert.IsNull(geometry.Skin);
            var audit=GameCubeMeshDecoder.AuditGeometryLayouts(data);
            Assert.AreEqual(1,audit.Valid);
            Assert.AreEqual(1,audit.EvidenceResolved);
        }

        // Two independently valid streams, the same nondegenerate triangle count but
        // different raw GX corner counts (6 with selector, 9 without selector).
        static byte[] MakeBinMeshEvidenceModel(uint declaredCorners,uint declaredTriangles=3,bool equivalent=false)
        {
            var corners=new byte[32];
            byte[] display=equivalent?new byte[]{0x98,0,4,0,1,0,2,0,0,0,0}:
                new byte[]{0x98,0,6,0,0,2,1,0,2,0x90,0,3,1,1,1};
            display.CopyTo(corners,0);
            byte[] nativeHeader=Cat(new byte[8],BE(1),BE(32),new byte[]{9,12,2,0},BE(0,32));
            byte[] gxData=Cat(corners,BF(0,0,0,1,0,0,0,1,0));
            var material=Chunk(7,Chunk(1,LE(0,0xffffffff,0,0)),Chunk(3));
            var geometry=Chunk(0x0f,Chunk(1,LE(0x01000000,declaredTriangles,3,1)),
                Chunk(8,Chunk(1,LE(1,0xffffffff)),material),
                Chunk(3,Chunk(0x50e,LE(1,1,declaredCorners,declaredCorners,0)),
                    Chunk(0x510,Chunk(1,LE(6,(uint)nativeHeader.Length,(uint)gxData.Length),nativeHeader,gxData))));
            return Chunk(0x10,Chunk(1,LE(1,0,0)),
                Chunk(0x0e,Chunk(1,LE(1),LF(1,0,0,0,1,0,0,0,1,2,3,4),LE(0xffffffff,0)),Chunk(3)),
                Chunk(0x1a,Chunk(1,LE(1)),geometry),Chunk(0x14,Chunk(1,LE(0,0,4,0)),Chunk(3)),Chunk(3));
        }

        [TestCase(6u,"selector layout")]
        [TestCase(9u,"no-selector layout")]
        public void AmbiguousLayoutResolvedByUniqueBinMeshCornerCount(uint corners,string expected)
        {
            var data=MakeBinMeshEvidenceModel(corners);
            var geometry=GameCubeMeshDecoder.Decode(data).Geometries.Single();
            Assert.AreEqual("BinMesh split corner counts uniquely match "+expected,geometry.LayoutEvidence);
            Assert.AreEqual(9,geometry.Indices[0].Count);
        }

        [Test]
        public void UnmatchedBinMeshCountsDoNotResolveAmbiguity()
        {
            Assert.That(Assert.Throws<InvalidDataException>(()=>GameCubeMeshDecoder.Decode(MakeBinMeshEvidenceModel(7))).Message,
                Does.Contain("Ambiguous GX corner layout"));
        }

        [Test]
        public void RawStripBudgetCanAccountForRepeatedPositionDegenerates()
        {
            var data=MakeBinMeshEvidenceModel(6,4);
            var geometry=GameCubeMeshDecoder.Decode(data).Geometries.Single();
            Assert.That(geometry.TriangleEvidence,Does.Contain("1 repeated-position strip degenerates"));
            Assert.AreEqual(9,geometry.Indices[0].Count);
            Assert.AreEqual(1,GameCubeMeshDecoder.AuditGeometryLayouts(data).StripBudgetMatches);
        }

        [Test]
        public void RawStripBudgetRequiresExactBinMeshEvidence()
        {
            Assert.That(Assert.Throws<InvalidDataException>(()=>GameCubeMeshDecoder.Decode(MakeBinMeshEvidenceModel(7,4))).Message,
                Does.Contain("BinMesh exact=False"));
        }
        [Test]
        public void ExactWindingPreservingVertexPermutationIsSafeEquivalence()
        {
            var data=MakeBinMeshEvidenceModel(4,1,equivalent:true);
            var geometry=GameCubeMeshDecoder.Decode(data).Geometries.Single();
            CollectionAssert.AreEqual(new[]{0,1,2},geometry.SourcePositionIndices);
            StringAssert.Contains("exact vertex permutation",geometry.LayoutEvidence);
            Assert.AreEqual(3,geometry.Indices[0].Count);
        }
        static byte[] WrapSyntheticGeometries(params byte[][] geometries)
        {
            byte[] list=Chunk(0x1a,Chunk(1,LE((uint)geometries.Length)),Cat(geometries));
            byte[][] atomics=Enumerable.Range(0,geometries.Length).Select(i=>Chunk(0x14,Chunk(1,LE(0,(uint)i,4,0)),Chunk(3))).ToArray();
            return Chunk(0x10,Chunk(1,LE((uint)geometries.Length,0,0)),
                Chunk(0x0e,Chunk(1,LE(1),LF(1,0,0,0,1,0,0,0,1,0,0,0),LE(0xffffffff,0)),Chunk(3)),
                list,Cat(atomics),Chunk(3));
        }

        static byte[] NativeFixture(byte[] display,byte[] descriptors,byte[] attributes,uint sectionCount,
            uint triangles,uint positions,uint corners,byte[] skin=null)
        {
            int displayLength=display.Length;
            byte[] header=Cat(new byte[8],BE(sectionCount),descriptors,BE(0,(uint)displayLength));
            byte[] gx=Cat(display,attributes);
            return Chunk(0x0f,Chunk(1,LE(0x01000000,triangles,positions,1)),
                Chunk(8,Chunk(1,LE(1,0xffffffff)),Chunk(7,Chunk(1,LE(0,0xffffffff,0,0)),Chunk(3))),
                Chunk(3,Chunk(0x50e,LE(1,1,corners,corners,0)),
                    Chunk(0x510,Chunk(1,LE(6,(uint)header.Length,(uint)gx.Length),header,gx)),skin??Array.Empty<byte>()));
        }

        static byte[] NormalFixture(bool invalidPosition=false)
        {
            var display=new byte[32];
            new byte[]{0x90,0,3,0,0,0,1,1,1,2,2,2}.CopyTo(display,0);
            var desc=Cat(BE(32),new byte[]{9,12,2,0},BE(68),new byte[]{10,12,2,0},BE(104),new byte[]{13,8,2,0});
            var attrs=Cat(BF(invalidPosition?float.NaN:0,0,0,1,0,0,0,1,0),
                BF(0,0,1,float.NaN,0,1,0,0,1),BF(0,0,1,0,0,1));
            return WrapSyntheticGeometries(NativeFixture(display,desc,attrs,3,1,3,3));
        }

        [Test]
        public void NormalRecoveryOnlyRecalculatesNonFiniteNormals()
        {
            var input=NormalFixture();
            Assert.Throws<InvalidDataException>(()=>GameCubeMeshDecoder.Decode(input));
            var geometry=GameCubeMeshDecoder.Decode(input,recoverNormals:true).Geometries.Single();
            Assert.AreEqual(0,geometry.Normals.Count);
            Assert.That(geometry.NormalEvidence,Does.Contain("recalculate normals"));
            Assert.AreEqual(3,geometry.Positions.Count);
            Assert.AreEqual(1,GameCubeMeshDecoder.AuditGeometryLayouts(input,recoverNormals:true).NormalRecoveries);
            Assert.Throws<InvalidDataException>(()=>GameCubeMeshDecoder.Decode(NormalFixture(true),recoverNormals:true));
        }

        static byte[] CountFixture(uint declared)
        {
            var display=new byte[32];
            display[0]=0x98;display[2]=27;
            for(int i=0;i<26;i++) display[3+i]=(byte)i;
            display[29]=25;
            var desc=Cat(BE(32),new byte[]{9,12,2,0});
            var attrs=BF(Enumerable.Range(0,26).SelectMany(i=>new[]{(float)i,(float)(i%2),0f}).ToArray());
            return WrapSyntheticGeometries(NativeFixture(display,desc,attrs,1,declared,26,28));
        }

        [Test]
        public void BoundedCountRecoveryDoesNotInventMissingTriangles()
        {
            var input=CountFixture(25);
            Assert.Throws<InvalidDataException>(()=>GameCubeMeshDecoder.Decode(input));
            var geometry=GameCubeMeshDecoder.Decode(input,recoverCounts:true).Geometries.Single();
            Assert.AreEqual(24*3,geometry.Indices[0].Count);
            StringAssert.Contains("No missing triangles reconstructed",geometry.CountRecoveryEvidence);
            Assert.AreEqual(1,GameCubeMeshDecoder.AuditGeometryLayouts(input,recoverCounts:true).CountRecoveries);
            Assert.Throws<InvalidDataException>(()=>GameCubeMeshDecoder.Decode(CountFixture(26),recoverCounts:true));
        }

        static byte[] SiblingFixture(bool ambiguous)
        {
            var display=new byte[32];
            byte[] commands=ambiguous?new byte[]{0x98,0,4,0,1,1,0,2,2,0,3,0,0,0,0}:
                new byte[]{0x98,0,4,0,0,0,0,1,1,0,2,2,0,3,3};
            commands.CopyTo(display,0);
            var desc=Cat(BE(32),new byte[]{9,12,2,0},BE(80),new byte[]{13,8,2,0});
            var attrs=Cat(BF(0,0,0,1,0,0,0,1,0,1,1,0),BF(0,0,1,0,0,1,1,1));
            byte[] skin=Chunk(0x116,Chunk(1,LE(6),new byte[]{1,1,1,0,0},
                BF(1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1)));
            return NativeFixture(display,desc,attrs,2,2,4,4,skin);
        }

        [Test]
        public void ContextualInferenceRequiresTwoIndependentMatchingSiblings()
        {
            var one=WrapSyntheticGeometries(SiblingFixture(false),SiblingFixture(true));
            Assert.Throws<InvalidDataException>(()=>GameCubeMeshDecoder.Decode(one,ambiguity:GxAmbiguityMode.ConsistentSiblingEvidence));
            var input=WrapSyntheticGeometries(SiblingFixture(true),SiblingFixture(false),SiblingFixture(false));
            Assert.Throws<InvalidDataException>(()=>GameCubeMeshDecoder.Decode(input));
            var model=GameCubeMeshDecoder.Decode(input,ambiguity:GxAmbiguityMode.ConsistentSiblingEvidence);
            StringAssert.Contains("Consistent sibling GX evidence",model.Geometries[0].LayoutEvidence);
            CollectionAssert.AreEqual(new[]{1,2,3,0},model.Geometries[0].SourcePositionIndices);
            var audit=GameCubeMeshDecoder.AuditGeometryLayouts(input,ambiguity:GxAmbiguityMode.ConsistentSiblingEvidence);
            Assert.AreEqual(1,audit.ContextualLayouts);
            Assert.AreEqual(0,audit.Failed);
        }

        [Test]
        public void ExplicitSelectorPreferenceIsReported()
        {
            var geometry=GameCubeMeshDecoder.Decode(MakeModel(false,false,ambiguous:true),
                ambiguity:GxAmbiguityMode.PreferSelector).Geometries.Single();
            StringAssert.Contains("Explicit ambiguity preference",geometry.LayoutEvidence);
            CollectionAssert.AreEqual(new[]{1,2,0},geometry.SourcePositionIndices);
        }
    }
}
