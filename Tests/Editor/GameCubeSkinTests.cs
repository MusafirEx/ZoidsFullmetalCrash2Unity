using System;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    public class GameCubeSkinTests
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
        static byte[] S(string name)=>Cat(Encoding.ASCII.GetBytes(name),new byte[]{0});
        static byte[] Frame(float x,int parent)=>Cat(LF(1,0,0,0,1,0,0,0,1,x,0,0),LE(unchecked((uint)parent),0));
        static byte[] Inv(float x)=>BF(1,0,0,0,0,1,0,0,0,0,1,0,x,0,0,1);

        // Independent synthetic two-bone strip/list with a UV seam at source position zero.
        // No source-game geometry, texture or animation is included.
        internal static byte[] MakeModel(bool rigid=false,bool badBind=false,bool badWeight=false,bool clumpSpace=false,
            bool compact=false,bool prefix=false,bool shortWrapper=false,bool truncate=false,
            int paletteMode=0,int splitFooter=0)
        {
            var display=new byte[32];
            byte[] commands={0x90,0,6,0,0,1,1,2,2,0,3,2,2,1,1};
            // Palette order is deliberately reversed; the raw GX selector is not a bone ID.
            // Modes: 1=valid, 2=conflicting seam, 3=not a matrix row,
            // 4=out-of-range slot, 5=missing selector, 6=unused palette entry.
            if(paletteMode>0&&paletteMode!=5)
            {
                byte a=(byte)(paletteMode==3?4:paletteMode==4?6:paletteMode==6?0:3);
                byte seam=(byte)(paletteMode==2?0:a);
                commands=new byte[]{0x90,0,6,a,0,0,0,1,1,a,2,2,seam,0,3,a,2,2,0,1,1};
            }
            commands.CopyTo(display,0);
            uint positionCount=prefix?4u:3u;
            byte[] header=Cat(new byte[8],BE(2),BE(32),new byte[]{9,12,2,0},
                BE(32+12*positionCount),new byte[]{13,8,2,0},BE(0,32));
            byte[] positions=prefix?BF(0,0,0,1,0,0,0,1,0,2,2,2):BF(0,0,0,1,0,0,0,1,0);
            byte[] gx=Cat(display,positions,BF(0,0,1,0,0,1,0.5f,0.5f));
            byte[] skinBody=rigid?Cat(new byte[]{2,1,1,0,1},Inv(0),Inv(badBind?-3:-1)):
                Cat(new byte[]{2,2,2,0,0,1},new byte[]{0,1,1,0,0,1},
                    new byte[]{(byte)(badWeight?80:128),0,128,0,64,64},Inv(0),Inv(badBind?-3:-1));
            if(compact) skinBody=Cat(new byte[]{2,2,1,0,0,1},new byte[]{0,1,(byte)(badWeight?99:0)},Inv(0),Inv(-1));
            if(paletteMode>0) skinBody=Cat(new byte[]{2,2,1,0,1,0},
                Inv(0),Inv(badBind?-3:-1),new byte[12]);
            // Independent synthetic split footer, exact mesh/run counts and remap.
            // 1=LE single/multi, 2=BE, 3=invalid extent, 4=invalid remap order, 5=invalid run.
            if(splitFooter>0)
            {
                byte[] footer;
                bool multi=paletteMode>0;
                if(multi) skinBody=skinBody.Take(skinBody.Length-12).ToArray();
                uint runs=multi?2u:1u;
                byte[] counts=splitFooter==2?BE(2,1,runs):LE(2,1,runs);
                byte[] remap=multi?new byte[]{1,0}:new byte[]{255,0};
                if(splitFooter==4) remap=multi?new byte[]{0,1}:new byte[]{255,2};
                if(splitFooter==6) remap=new byte[]{0,0};
                byte[] ranges=new byte[]{0,(byte)runs};
                byte[] boneRuns=multi?new byte[]{0,1,1,1}:new byte[]{1,1};
                if(splitFooter==5) boneRuns[0]=2;
                footer=Cat(counts,remap,ranges,boneRuns);
                if(splitFooter==3) Array.Resize(ref footer,footer.Length-1);
                skinBody=Cat(skinBody,footer);
            }
            if(truncate) Array.Resize(ref skinBody,skinBody.Length-5);
            byte[] wrappedSkin=shortWrapper?Cat(LE(1,(uint)(skinBody.Length+4-8),Stamp),LE(6),skinBody):
                Chunk(1,LE(6),skinBody);
            var material=Chunk(7,Chunk(1,LE(0,0xffffffff,0,0)),Chunk(3));
            var geometry=Chunk(0xf,Chunk(1,LE(0x01000000,2,positionCount,1)),
                Chunk(8,Chunk(1,LE(1,0xffffffff)),material),
                Chunk(3,Chunk(0x50e,LE(0,1,6,6,0)),
                    Chunk(0x510,Chunk(1,LE(6,(uint)header.Length,(uint)gx.Length),header,gx)),
                    Chunk(0x116,wrappedSkin)));
            // HAnim records deliberately out of node-index order.
            return Chunk(0x10,Chunk(1,LE(1,0,0)),
                Chunk(0x0e,Chunk(1,LE(2),Frame(0,-1),Frame(1,0)),
                    Chunk(3,Chunk(0x253F2FE,S("root joint")),Chunk(0x11e,LE(0x100,10,2,0,36,11,1,0,10,0,0))),
                    Chunk(3,Chunk(0x253F2FE,S("child joint")),Chunk(0x11e,LE(0x100,11,0)))),
                Chunk(0x1a,Chunk(1,LE(1)),geometry),
                Chunk(0x14,Chunk(1,LE(clumpSpace?1u:0u,0,4,0)),Chunk(3)),Chunk(3));
        }

        [Test]
        public void HAnimIndexMappingAndSeamWeights()
        {
            var model=GameCubeMeshDecoder.Decode(MakeModel(),true);
            var geometry=model.Geometries.Single();
            Assert.IsNotNull(geometry.Skin,geometry.SkinIssue);
            CollectionAssert.AreEqual(new[]{10,11},model.Frames[0].HAnimNodeIds);
            CollectionAssert.AreEqual(new[]{0,1,2,0},geometry.SourcePositionIndices);
            Assert.AreEqual(3,geometry.Skin.SourceWeights.Length);
            var weights=GameCubeSkinDecoder.ExpandWeights(geometry.Skin,geometry.SourcePositionIndices);
            Assert.AreEqual(4,weights.Length);
            Assert.AreEqual(0,weights[0].boneIndex0);
            Assert.AreEqual(1,weights[1].boneIndex0);
            Assert.AreEqual(0.5f,weights[2].weight0);
            Assert.AreEqual(0.5f,weights[2].weight1);
            Assert.AreEqual(weights[0].boneIndex0,weights[3].boneIndex0);
            Assert.AreEqual(weights[0].weight0,weights[3].weight0);
            Assert.AreEqual(-1f,geometry.Skin.InverseBindMatrices[1].m03);
        }

        [Test]
        public void RigidSkinDoesNotRequirePerVertexArrays()
        {
            var g=GameCubeMeshDecoder.Decode(MakeModel(rigid:true),true).Geometries.Single();
            Assert.IsNotNull(g.Skin,g.SkinIssue);
            foreach(var weight in g.Skin.SourceWeights)
            {
                Assert.AreEqual(1,weight.boneIndex0);
                Assert.AreEqual(1f,weight.weight0);
            }
        }

        [Test]
        public void InvalidSkinDoesNotDiscardStaticGeometry()
        {
            var g=GameCubeMeshDecoder.Decode(MakeModel(badWeight:true),true).Geometries.Single();
            Assert.IsTrue(g.HasSkin);
            Assert.IsNull(g.Skin);
            StringAssert.Contains("weight sum",g.SkinIssue);
            Assert.AreEqual(4,g.Positions.Count);
            Assert.AreEqual(6,g.Indices[0].Count);
        }

        [Test]
        public void CompactSingleInfluenceLayoutUsesStoredIndices()
        {
            var g=GameCubeMeshDecoder.Decode(MakeModel(compact:true),true).Geometries.Single();
            Assert.IsNotNull(g.Skin,g.SkinIssue);
            Assert.AreEqual("one-influence index-only rigid",g.Skin.Layout);
            Assert.IsTrue(g.Skin.AlternativeLayout);
            var expanded=GameCubeSkinDecoder.ExpandWeights(g.Skin,g.SourcePositionIndices);
            CollectionAssert.AreEqual(new[]{0,1,0,0},expanded.Select(x=>x.boneIndex0).ToArray());
            Assert.IsTrue(expanded.All(x=>x.weight0==1f));
        }

        [Test]
        public void MatrixTableOnlySkinUsesGxPaletteAndPreservesSeams()
        {
            var g=GameCubeMeshDecoder.Decode(MakeModel(paletteMode:1),true).Geometries.Single();
            Assert.IsNotNull(g.Skin,g.SkinIssue);
            Assert.AreEqual("GX matrix-selector rigid palette",g.Skin.Layout);
            Assert.IsTrue(g.Skin.AlternativeLayout);
            CollectionAssert.AreEqual(new[]{1,0},g.Skin.UsedBones);
            var expanded=GameCubeSkinDecoder.ExpandWeights(g.Skin,g.SourcePositionIndices);
            CollectionAssert.AreEqual(new[]{0,1,0,0},expanded.Select(w=>w.boneIndex0));
            Assert.IsTrue(expanded.All(w=>w.weight0==1f));
        }

        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        public void InvalidOrMissingMatrixSelectorsKeepStaticGeometry(int mode)
        {
            var g=GameCubeMeshDecoder.Decode(MakeModel(paletteMode:mode),true).Geometries.Single();
            Assert.IsTrue(g.HasSkin);
            Assert.IsNull(g.Skin);
            StringAssert.Contains("GX matrix selector",g.SkinIssue);
            Assert.AreEqual(4,g.Positions.Count);
            Assert.AreEqual(6,g.Indices[0].Count);
        }

        [Test]
        public void ExplicitPrefixOnlyDecodesWeightsForPresentPositions()
        {
            var g=GameCubeMeshDecoder.Decode(MakeModel(prefix:true),true).Geometries.Single();
            Assert.IsNotNull(g.Skin,g.SkinIssue);
            Assert.AreEqual("explicit referenced-prefix arrays",g.Skin.Layout);
            Assert.IsTrue(g.Skin.AlternativeLayout);
            Assert.AreEqual(4,g.Skin.DeclaredPositionCount);
            Assert.AreEqual(3,g.Skin.SourceWeights.Length);
            Assert.AreEqual(4,GameCubeSkinDecoder.ExpandWeights(g.Skin,g.SourcePositionIndices).Length);
        }

        [Test]
        public void ShortStructCanUseExactOuterPluginExtent()
        {
            var g=GameCubeMeshDecoder.Decode(MakeModel(shortWrapper:true),true).Geometries.Single();
            Assert.IsNotNull(g.Skin,g.SkinIssue);
            StringAssert.Contains("outer plugin extent",g.Skin.Layout);
            Assert.IsTrue(g.Skin.AlternativeLayout);
            Assert.AreEqual(3,g.Skin.SourceWeights.Length);
        }

        [Test]
        public void TruncatedOrInvalidCompactSkinStaysStaticWithByteBudget()
        {
            foreach(var input in new[]{MakeModel(truncate:true),MakeModel(compact:true,badWeight:true)})
            {
                var g=GameCubeMeshDecoder.Decode(input,true).Geometries.Single();
                Assert.IsTrue(g.HasSkin);
                Assert.IsNull(g.Skin);
                StringAssert.Contains("innerBytes=",g.SkinIssue);
                StringAssert.Contains("standardBytes=",g.SkinIssue);
                StringAssert.Contains("highestReferencedPosition=2",g.SkinIssue);
            }
        }

        [TestCase(false,false,0)]
        [TestCase(true,false,0)]
        [TestCase(false,true,0)]
        [TestCase(true,true,0)]
        [TestCase(false,false,1)]
        [TestCase(true,false,1)]
        [TestCase(false,true,1)]
        [TestCase(true,true,1)]
        public void BindposeAndRendererValidation(bool mirror,bool clumpSpace,int paletteMode)
        {
            var model=GameCubeMeshDecoder.Decode(MakeModel(clumpSpace:clumpSpace,paletteMode:paletteMode),true);
            var g=model.Geometries.Single();
            var root=new GameObject("Synthetic Root");
            root.transform.position=new Vector3(3,5,7);
            var frames=new[]{new GameObject("Synthetic Joint 0").transform,new GameObject("Synthetic Joint 1").transform};
            frames[0].SetParent(root.transform,false); frames[1].SetParent(frames[0],false);
            frames[1].localPosition=new Vector3(mirror?-1:1,0,0);
            var atomic=new GameObject("Synthetic Atomic");
            int frame=model.Atomics[0].Frame;
            atomic.transform.SetParent(frames[frame],false);
            Mesh mesh=g.CreateMesh(mirror),baked=new Mesh();
            try
            {
                Assert.IsTrue(GameCubeSkinBinding.TryApply(model,g,mesh,frames,root.transform,frame,atomic,
                    new Material[0],mirror,out string reason),reason);
                var renderer=atomic.GetComponent<SkinnedMeshRenderer>();
                Assert.IsNotNull(renderer);
                Assert.AreEqual(frames[0],renderer.rootBone);
                CollectionAssert.AreEqual(frames,renderer.bones);
                Assert.AreEqual(2,mesh.bindposes.Length);
                Assert.AreEqual(4,mesh.boneWeights.Length);
                Assert.AreEqual(mirror?1:-1,mesh.bindposes[1].m03,0.001f);
                Assert.AreEqual(root.transform.position.x,atomic.transform.position.x,0.001f);
                Assert.AreEqual(frames[frame],atomic.transform.parent);
                if(!clumpSpace)
                {
                    // A test-only bone displacement proves weights are applied, not merely stored.
                    float before=mesh.vertices[1].x;
                    frames[1].localPosition+=Vector3.right;
                    renderer.BakeMesh(baked);
                    Assert.AreEqual(before+1f,baked.vertices[1].x,0.001f);
                    Assert.AreEqual(mesh.vertices[2].x+(paletteMode==0?0.5f:0f),baked.vertices[2].x,0.001f);
                }
            }
            finally { Object.DestroyImmediate(root); Object.DestroyImmediate(mesh); Object.DestroyImmediate(baked); }
        }

        [TestCase(0)]
        [TestCase(1)]
        public void InconsistentBindPoseFallsBackWithoutRenderer(int paletteMode)
        {
            var model=GameCubeMeshDecoder.Decode(MakeModel(badBind:true,paletteMode:paletteMode),true);
            var g=model.Geometries.Single();
            var root=new GameObject("Synthetic Root");
            var frame0=new GameObject("Synthetic Joint 0").transform;
            var frame1=new GameObject("Synthetic Joint 1").transform;
            frame0.SetParent(root.transform,false); frame1.SetParent(frame0,false); frame1.localPosition=Vector3.right;
            var obj=new GameObject("Synthetic Atomic"); obj.transform.SetParent(frame0,false);
            var mesh=g.CreateMesh(false);
            try
            {
                Assert.IsFalse(GameCubeSkinBinding.TryApply(model,g,mesh,new[]{frame0,frame1},root.transform,0,obj,
                    new Material[0],false,out string reason));
                StringAssert.Contains("Inverse bind",reason);
                Assert.IsNull(obj.GetComponent<SkinnedMeshRenderer>());
                Assert.AreEqual(0,mesh.bindposes.Length);
                Assert.AreEqual(Vector3.zero,obj.transform.localPosition);
            }
            finally { Object.DestroyImmediate(root); Object.DestroyImmediate(mesh); }
        }
        [TestCase(1)]
        [TestCase(2)]
        public void ValidatedSingleBoneSplitFooterSupportsBothByteOrders(int footer)
        {
            var input=MakeModel(rigid:true,splitFooter:footer);
            var g=GameCubeMeshDecoder.Decode(input,true).Geometries.Single();
            Assert.IsNotNull(g.Skin,g.SkinIssue);
            Assert.AreEqual(1,GameCubeMeshDecoder.AuditGeometryLayouts(input).SplitFooterMatches);
            Assert.That(g.Skin.Layout,Does.Contain("validated split footer"));
            Assert.IsTrue(g.Skin.SourceWeights.All(w=>w.boneIndex0==1 && w.weight0==1f));
        }

        [TestCase(1)]
        [TestCase(2)]
        public void MatrixPaletteSplitFooterMustAgreeWithStoredUsedBoneOrder(int footer)
        {
            var g=GameCubeMeshDecoder.Decode(MakeModel(paletteMode:1,splitFooter:footer),true).Geometries.Single();
            Assert.IsNotNull(g.Skin,g.SkinIssue);
            Assert.That(g.Skin.Layout,Does.Contain("validated split footer"));
            CollectionAssert.AreEqual(new[]{0,1,0},g.Skin.SourceWeights.Select(w=>w.boneIndex0));
        }

        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void InvalidSplitFooterKeepsStaticSkinFallback(int footer)
        {
            var g=GameCubeMeshDecoder.Decode(MakeModel(rigid:true,splitFooter:footer),true).Geometries.Single();
            Assert.IsNull(g.Skin);
            StringAssert.Contains("Split footer candidate",g.SkinIssue);
        }

        [Test]
        public void MultiBoneFooterUsesValidatedRemapInsteadOfUsedBoneOrder()
        {
            var g=GameCubeMeshDecoder.Decode(MakeModel(paletteMode:1,splitFooter:4),true).Geometries.Single();
            Assert.IsNotNull(g.Skin,g.SkinIssue);
            CollectionAssert.AreEqual(new[]{1,0,1},g.Skin.SourceWeights.Select(w=>w.boneIndex0));
        }

        [Test]
        public void MultiBoneFooterRejectsDuplicateRemapSlots()
        {
            var g=GameCubeMeshDecoder.Decode(MakeModel(paletteMode:1,splitFooter:6),true).Geometries.Single();
            Assert.IsNull(g.Skin);
            StringAssert.Contains("bone/remap conflict",g.SkinIssue);
        }
    }
}
