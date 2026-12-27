using System;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    public class FpkAssetImporterTests
    {
        static void WriteBE(byte[] b, int p, uint value)
        {
            b[p]=(byte)(value>>24); b[p+1]=(byte)(value>>16); b[p+2]=(byte)(value>>8); b[p+3]=(byte)value;
        }

        // Two original synthetic RenderWare entries, stored without compression.
        static byte[] MakeFpk(params (string name, byte[] data)[] entries)
        {
            int payload = 16 + 48 * entries.Length;
            var b = new byte[payload + entries.Sum(e => e.data.Length)];
            WriteBE(b,4,(uint)entries.Length); WriteBE(b,8,16); WriteBE(b,12,(uint)b.Length);
            for (int i=0;i<entries.Length;i++)
            {
                var entry=entries[i];
                int p=16+48*i;
                var name=Encoding.ASCII.GetBytes(entry.name);
                Buffer.BlockCopy(name,0,b,p,name.Length);
                WriteBE(b,p+36,(uint)payload); WriteBE(b,p+40,(uint)entry.data.Length); WriteBE(b,p+44,(uint)entry.data.Length);
                Buffer.BlockCopy(entry.data,0,b,payload,entry.data.Length);
                payload+=entry.data.Length;
            }
            return b;
        }

        [TestCase(true,1)]
        [TestCase(false,2)]
        public void ImportsAsSubAssetsAndSharesOnlyEquivalentMaterials(bool share,int expectedMaterials)
        {
            string folder="Assets/FpkSyntheticTest_"+Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets",Path.GetFileName(folder));
            string path=folder+"/unit.fpk";
            byte[] original=MakeFpk(("unit.dff",GameCubeDecoderTests.MakeModel(false,false,true)),
                ("unit.txd",GameCubeDecoderTests.MakeTexture(false)));
            try
            {
                File.WriteAllBytes(path,original);
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                var importer=AssetImporter.GetAtPath(path) as FpkAssetImporter;
                Assert.IsNotNull(importer);
                // A project preset may authorize new files; explicitly test the read-only path.
                importer.authorized=false;
                importer.SaveAndReimport();
                Assert.IsInstanceOf<TextAsset>(AssetDatabase.LoadMainAssetAtPath(path));
                importer=AssetImporter.GetAtPath(path) as FpkAssetImporter;
                importer.mode=FpkImportMode.SelectedEntries;
                importer.authorized=true;
                importer.shareIdenticalMaterials=share;
                importer.SaveAndReimport();

                var root=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.IsNotNull(root);
                Assert.AreEqual(2,root.GetComponentsInChildren<MeshRenderer>(true).Length);
                var assets=AssetDatabase.LoadAllAssetsAtPath(path);
                Assert.AreEqual(2,assets.OfType<Mesh>().Count());
                Assert.AreEqual(1,assets.OfType<Texture2D>().Count());
                Assert.AreEqual(expectedMaterials,assets.OfType<Material>().Count());
                Assert.AreEqual(1,assets.OfType<TextAsset>().Count());
                Assert.AreEqual(expectedMaterials,
                    root.GetComponentsInChildren<MeshRenderer>(true).Select(m=>m.sharedMaterial).Distinct().Count());
                foreach(var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
                    Assert.AreEqual(path,AssetDatabase.GetAssetPath(renderer.sharedMaterial));
                foreach(var filter in root.GetComponentsInChildren<MeshFilter>(true))
                    Assert.AreEqual(path,AssetDatabase.GetAssetPath(filter.sharedMesh));
                CollectionAssert.AreEqual(original,File.ReadAllBytes(path));
                // No separate mesh/material/prefab/texture files are created.
                Assert.AreEqual(1,Directory.GetFiles(folder).Count(f=>!f.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)));
                Assert.AreEqual(0,Directory.GetDirectories(folder).Length);

                var first=assets.OfType<Mesh>().OrderBy(m=>m.name).First();
                Assert.IsTrue(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(first,out string guid,out long localId));
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
                var after=AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().OrderBy(m=>m.name).First();
                Assert.IsTrue(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(after,out string guidAfter,out long idAfter));
                Assert.AreEqual(guid,guidAfter);
                Assert.AreEqual(localId,idAfter);
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }

        [TestCase(1f,false)]
        [TestCase(2f,false)]
        [TestCase(2f,true)]
        public void AuthorizedExperimentalSkinningEmbedsRigInSameArchive(float scale,bool mirror)
        {
            string folder="Assets/FpkSkinSyntheticTest_"+Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets",Path.GetFileName(folder));
            string path=folder+"/rig.fpk";
            byte[] original=MakeFpk(("synthetic/rig_model.dff",GameCubeSkinTests.MakeModel()));
            try
            {
                File.WriteAllBytes(path,original);
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                var importer=AssetImporter.GetAtPath(path) as FpkAssetImporter;
                Assert.IsNotNull(importer);
                importer.mode=FpkImportMode.SelectedEntries;
                importer.authorized=true;
                importer.experimentalSkinning=true;
                importer.modelScale=scale;
                importer.mirrorX=mirror;
                importer.SaveAndReimport();
                var root=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.IsNotNull(root);
                var rig=root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
                Assert.AreEqual(2,rig.bones.Length);
                Assert.AreEqual(4,rig.sharedMesh.boneWeights.Length);
                float expected=mirror?-scale:scale;
                Assert.AreEqual(expected,rig.sharedMesh.vertices[1].x,0.001f);
                Assert.AreEqual(expected,rig.bones[1].localPosition.x,0.001f);
                Assert.AreEqual(-expected,rig.sharedMesh.bindposes[1].m03,0.001f);
                Assert.AreEqual(1f,rig.bones[1].localScale.x,0.001f);
                Assert.AreEqual(path,AssetDatabase.GetAssetPath(rig.sharedMesh));
                Assert.AreEqual(0,root.GetComponentsInChildren<MeshRenderer>(true).Length);
                var report=AssetDatabase.LoadAllAssetsAtPath(path).OfType<TextAsset>().Single();
                StringAssert.Contains("Skinned atomics: 1",report.text);
                CollectionAssert.AreEqual(original,File.ReadAllBytes(path));
                Assert.AreEqual(1,Directory.GetFiles(folder).Count(f=>!f.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)));
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }

        [Test]
        public void AllSupportedModeImportsBothModelsOnlyAfterPermission()
        {
            string folder="Assets/FpkAllSyntheticTest_"+Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets",Path.GetFileName(folder));
            string path=folder+"/all.fpk";
            byte[] original=MakeFpk(("one.dff",GameCubeDecoderTests.MakeModel(false,false,true)),
                ("two.dff",GameCubeDecoderTests.MakeModel(false,false,true)));
            try
            {
                File.WriteAllBytes(path,original);
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                var importer=AssetImporter.GetAtPath(path) as FpkAssetImporter;
                Assert.IsNotNull(importer);
                // Explicit settings keep the test independent of a consuming project's Presets.
                importer.mode=FpkImportMode.AllSupportedEntries;
                importer.authorized=false;
                importer.experimentalSkinning=false;
                importer.SaveAndReimport();
                Assert.IsInstanceOf<TextAsset>(AssetDatabase.LoadMainAssetAtPath(path));
                importer=AssetImporter.GetAtPath(path) as FpkAssetImporter;
                importer.authorized=true;
                importer.SaveAndReimport();
                var root=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.IsNotNull(root);
                Assert.AreEqual(2,root.transform.childCount);
                Assert.AreEqual(4,root.GetComponentsInChildren<MeshRenderer>(true).Length);
                CollectionAssert.AreEqual(original,File.ReadAllBytes(path));
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }

        [Test]
        public void MaterialKeyDistinguishesTextureIdentityAndColor()
        {
            var a=new Color32(255,255,255,255);
            var b=new Color32(255,255,255,128);
            Assert.AreEqual(FpkAssetImporter.MaterialKey(a,"texture:0:0","name"),FpkAssetImporter.MaterialKey(a,"texture:0:0","alias"));
            Assert.AreNotEqual(FpkAssetImporter.MaterialKey(a,"texture:0:0","name"),FpkAssetImporter.MaterialKey(b,"texture:0:0","name"));
            Assert.AreNotEqual(FpkAssetImporter.MaterialKey(a,"texture:0:0","name"),FpkAssetImporter.MaterialKey(a,"texture:1:0","name"));
            Assert.AreNotEqual(FpkAssetImporter.MaterialKey(a,null,"missing1"),FpkAssetImporter.MaterialKey(a,null,"missing2"));
        }

        [Test]
        public void SelectionNeverGuessesAmongSeveralMatches()
        {
            using(var stream=new MemoryStream(MakeFpk(("one.dff",new byte[]{1}),("two.dff",new byte[]{2}),("only.txd",new byte[]{3}))))
            {
                var archive=FpkArchive.Read(stream);
                Assert.Throws<InvalidDataException>(()=>FpkAssetImporter.SelectEntries(archive,".dff",-2,FpkImportMode.SelectedEntries));
                CollectionAssert.AreEqual(new[]{0,1},FpkAssetImporter.SelectEntries(archive,".dff",-2,FpkImportMode.AllSupportedEntries));
                CollectionAssert.AreEqual(new[]{2},FpkAssetImporter.SelectEntries(archive,".txd",-2,FpkImportMode.SelectedEntries));
                CollectionAssert.IsEmpty(FpkAssetImporter.SelectEntries(archive,".dff",-1,FpkImportMode.SelectedEntries));
            }
        }
        [Test]
        public void PartialModeKeepsOnlyCompleteDffEntriesAndReportsFailures()
        {
            string folder="Assets/FpkPartialSyntheticTest_"+Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets",Path.GetFileName(folder));
            string path=folder+"/partial.fpk";
            byte[] original=MakeFpk(("broken.dff",new byte[]{1,2,3}),
                ("valid.dff",GameCubeDecoderTests.MakeModel(false,false)));
            try
            {
                File.WriteAllBytes(path,original);
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                var importer=(FpkAssetImporter)AssetImporter.GetAtPath(path);
                importer.mode=FpkImportMode.AllSupportedEntries;
                importer.authorized=true;
                importer.keepValidModelEntries=false;
                importer.experimentalSkinning=false;
                importer.SaveAndReimport();
                Assert.IsInstanceOf<TextAsset>(AssetDatabase.LoadMainAssetAtPath(path));
                importer=(FpkAssetImporter)AssetImporter.GetAtPath(path);
                importer.keepValidModelEntries=true;
                importer.SaveAndReimport();
                var root=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.IsNotNull(root);
                Assert.AreEqual(1,root.transform.childCount);
                Assert.AreEqual("valid_1",root.transform.GetChild(0).name);
                Assert.AreEqual(1,root.GetComponentsInChildren<MeshRenderer>(true).Length);
                var assets=AssetDatabase.LoadAllAssetsAtPath(path);
                Assert.AreEqual(1,assets.OfType<Mesh>().Count());
                StringAssert.Contains("Import partially succeeded.",assets.OfType<TextAsset>().Single().text);
                StringAssert.Contains("Skipped DFF: Entry [0] broken.dff",assets.OfType<TextAsset>().Single().text);
                CollectionAssert.AreEqual(original,File.ReadAllBytes(path));
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }

        [Test]
        public void PartialModeDoesNotCreateAnEmptyModelWhenAllEntriesFail()
        {
            string folder="Assets/FpkPartialEmptyTest_"+Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets",Path.GetFileName(folder));
            string path=folder+"/no-model.fpk";
            try
            {
                File.WriteAllBytes(path,MakeFpk(("broken1.dff",new byte[]{1}),("broken2.dff",new byte[]{2})));
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                var importer=(FpkAssetImporter)AssetImporter.GetAtPath(path);
                importer.mode=FpkImportMode.AllSupportedEntries;
                importer.authorized=true; importer.keepValidModelEntries=true;
                importer.SaveAndReimport();
                var result=AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                Assert.IsNotNull(result);
                StringAssert.Contains("All selected DFF entries failed",result.text);
                StringAssert.Contains("DFF entries skipped: 2",result.text);
                Assert.AreEqual(0,AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().Count());
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }

        static byte[] EndpointFixture(bool duplicate=false,bool intermediate=false)
        {
            using(var stream=new MemoryStream())
            using(var w=new BinaryWriter(stream))
            {
                w.Write(0x1Bu); w.Write(20u+4u*36u); w.Write(0x1803FFFFu);
                w.Write(0x100u); w.Write(1u); w.Write(4u); w.Write(0u); w.Write(2f);
                void Record(float time,float x,uint prev)
                {
                    w.Write(time); w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f);
                    w.Write(x); w.Write(0f); w.Write(0f); w.Write(prev);
                }
                Record(0,0,uint.MaxValue); Record(0,1,uint.MaxValue);
                Record(intermediate?1:2,3,36); Record(2,0,duplicate?36u:0u);
                return stream.ToArray();
            }
        }

        [Test]
        public void EndpointRecordsRequireOneToOneByteOffsetLinks()
        {
            var data=RwEndpointAnimation.Read(EndpointFixture());
            Assert.AreEqual(2,data.Tracks.Length);
            Assert.AreEqual(2f,data.Duration);
            Assert.AreEqual(0f,data.Tracks[0].End.Position.x);
            Assert.AreEqual(3f,data.Tracks[1].End.Position.x);
            Assert.Throws<InvalidDataException>(()=>RwEndpointAnimation.Read(EndpointFixture(duplicate:true)));
            Assert.Throws<InvalidDataException>(()=>RwEndpointAnimation.Read(EndpointFixture(intermediate:true)));
        }

        [Test]
        public void EndpointImportRequiresExplicitOrderConfirmationAndEmbedsClip()
        {
            string folder="Assets/FpkEndpointSyntheticTest_"+Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets",Path.GetFileName(folder));
            string path=folder+"/rig.fpk";
            byte[] original=MakeFpk(("unit_gc.dff",GameCubeSkinTests.MakeModel()),("unit.anm",EndpointFixture()));
            try
            {
                File.WriteAllBytes(path,original);
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                var importer=(FpkAssetImporter)AssetImporter.GetAtPath(path);
                importer.authorized=true; importer.mode=FpkImportMode.AllSupportedEntries;
                importer.experimentalSkinning=true; importer.mirrorX=true; importer.modelScale=2;
                importer.confirmEndpointHAnimOrder=false;
                importer.SaveAndReimport();
                Assert.AreEqual(0,AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Count());
                importer=(FpkAssetImporter)AssetImporter.GetAtPath(path);
                importer.confirmEndpointHAnimOrder=true; importer.loopEndpointAnimations=true;
                importer.SaveAndReimport();
                var clip=AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Single();
                Assert.AreEqual(path,AssetDatabase.GetAssetPath(clip));
                Assert.AreEqual(2f,clip.length,0.001f);
                var bindings=AnimationUtility.GetCurveBindings(clip);
                Assert.AreEqual(14,bindings.Length);
                var childX=bindings.Where(b=>b.propertyName=="m_LocalPosition.x")
                    .Select(b=>AnimationUtility.GetEditorCurve(clip,b)).Single(c=>Mathf.Abs(c.Evaluate(2)+6)<0.001f);
                Assert.AreEqual(-2,childX.Evaluate(0),0.001f);
                Assert.IsTrue(AnimationUtility.GetAnimationClipSettings(clip).loopTime);
                CollectionAssert.AreEqual(original,File.ReadAllBytes(path));
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }

        [Test]
        public void ExternalTextureIsReferencedNotDuplicated()
        {
            string folder="Assets/FpkSharedTextureSyntheticTest_"+Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets",Path.GetFileName(folder));
            string provider=folder+"/provider.fpk",consumer=folder+"/consumer.fpk";
            byte[] source=MakeFpk(("shared.txd",GameCubeDecoderTests.MakeTexture(false)));
            byte[] model=MakeFpk(("model.dff",GameCubeDecoderTests.MakeModel(false,false)));
            try
            {
                File.WriteAllBytes(provider,source);
                AssetDatabase.ImportAsset(provider,ImportAssetOptions.ForceSynchronousImport);
                var p=(FpkAssetImporter)AssetImporter.GetAtPath(provider);
                p.authorized=true; p.mode=FpkImportMode.AllSupportedEntries;
                p.SaveAndReimport();
                File.WriteAllBytes(consumer,model);
                AssetDatabase.ImportAsset(consumer,ImportAssetOptions.ForceSynchronousImport);
                var c=(FpkAssetImporter)AssetImporter.GetAtPath(consumer);
                c.authorized=true; c.mode=FpkImportMode.AllSupportedEntries;
                c.externalTextureArchiveGuids=new[]{AssetDatabase.AssetPathToGUID(provider)};
                c.SaveAndReimport();
                var assets=AssetDatabase.LoadAllAssetsAtPath(consumer);
                Assert.AreEqual(0,assets.OfType<Texture2D>().Count());
                var texture=assets.OfType<Material>().Single().mainTexture;
                Assert.IsNotNull(texture);
                Assert.AreEqual(provider,AssetDatabase.GetAssetPath(texture));
                CollectionAssert.AreEqual(source,File.ReadAllBytes(provider));
                CollectionAssert.AreEqual(model,File.ReadAllBytes(consumer));
                Assert.AreEqual(2,Directory.GetFiles(folder).Count(f=>!f.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)));
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }
    }
}
