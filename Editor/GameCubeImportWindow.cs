using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    public sealed class GameCubeImportWindow : EditorWindow
    {
        string dff="",txd="",archivePath="";
        FpkArchive archive;
        int archiveDff=-1,archiveTxd=-1;
        bool mirrorX=true,authorized;
        string status="";
        [MenuItem("Tools/Zoids Full Metal Crash/RenderWare GameCube Import (Preview)")]
        static void Open() => GetWindow<GameCubeImportWindow>("GameCube Import");

        void FileRow(string label,string ext,ref string path)
        {
            using(new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(label,GUILayout.Width(70));
                path=EditorGUILayout.TextField(path);
                if(GUILayout.Button("Browse",GUILayout.Width(65)))
                {
                    string selected=EditorUtility.OpenFilePanel("Select authorized "+ext.ToUpperInvariant(),Application.dataPath,ext);
                    if(!string.IsNullOrEmpty(selected)) path=selected;
                }
            }
        }
        void OnGUI()
        {
            EditorGUILayout.HelpBox("Independent RenderWare importer for authorized local DFF/TXD files or selected archive entries. Static native meshes only; C4/C8 palette textures; no skinning or animation. Source files are never changed.",MessageType.Info);
            if(GUILayout.Button("Use selected FPK archive")) LoadArchive();
            if(archive!=null)
            {
                EditorGUILayout.LabelField(archivePath,EditorStyles.wordWrappedLabel);
                archiveDff=EntryPopup("DFF entry",".dff",archiveDff);
                archiveTxd=EntryPopup("TXD entry",".txd",archiveTxd);
                if(GUILayout.Button("Use standalone files instead")) { archive=null; authorized=false; }
            }
            else
            {
                FileRow("DFF","dff",ref dff); FileRow("TXD","txd",ref txd);
            }
            mirrorX=EditorGUILayout.Toggle("Mirror X (handedness)",mirrorX);
            authorized=EditorGUILayout.ToggleLeft("I have permission to import and use these assets.",authorized);
            bool hasInput=archive!=null?(archiveDff>=0||archiveTxd>=0):(!string.IsNullOrWhiteSpace(dff)||!string.IsNullOrWhiteSpace(txd));
            using(new EditorGUI.DisabledScope(!authorized || !hasInput))
                if(GUILayout.Button("Import to new Assets folder")) Run();
            if(status.Length>0) EditorGUILayout.HelpBox(status,MessageType.Info);
        }
        void LoadArchive()
        {
            try
            {
                string path=AssetDatabase.GetAssetPath(Selection.activeObject);
                if(string.IsNullOrEmpty(path)||!path.StartsWith("Assets/",StringComparison.Ordinal)||
                    !string.Equals(Path.GetExtension(path),".fpk",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Select an FPK file in the Project window.");
                archivePath=Path.Combine(Directory.GetParent(Application.dataPath).FullName,path);
                archive=FpkArchive.ReadFile(archivePath);
                archiveDff=-1; archiveTxd=-1; authorized=false;
                // Only select automatically if there is exactly one non-empty candidate.
                archiveDff=SingleEntry(".dff"); archiveTxd=SingleEntry(".txd");
                status="Archive manifest loaded. Select entries to import.";
            }
            catch(Exception ex) { archive=null; authorized=false; status="Archive read failed: "+ex.Message; }
        }
        int SingleEntry(string extension)
        {
            int result=-1;
            for(int i=0;i<archive.Entries.Count;i++)
                if(archive.Entries[i].UnpackedSize>0 && string.Equals(Path.GetExtension(archive.Entries[i].Name),extension,StringComparison.OrdinalIgnoreCase))
                { if(result>=0) return -1; result=i; }
            return result;
        }
        int EntryPopup(string label,string extension,int current)
        {
            var labels=new List<string>{"(None)"}; var values=new List<int>{-1};
            for(int i=0;i<archive.Entries.Count;i++)
                if(archive.Entries[i].UnpackedSize>0 && string.Equals(Path.GetExtension(archive.Entries[i].Name),extension,StringComparison.OrdinalIgnoreCase))
                { labels.Add(i+": "+archive.Entries[i].Name); values.Add(i); }
            return EditorGUILayout.IntPopup(label,current,labels.ToArray(),values.ToArray());
        }
        static byte[] Read(string path)
        {
            if(new FileInfo(path).Length>64L*1024*1024) throw new InvalidDataException("File exceeds 64 MiB limit.");
            return File.ReadAllBytes(path);
        }
        static string Clean(string name)
        {
            if(string.IsNullOrWhiteSpace(name)) return "Asset";
            foreach(char c in Path.GetInvalidFileNameChars()) name=name.Replace(c,'_');
            name=name.Replace('/','_').Replace('\\','_').Trim().Trim('.');
            if(name.Length>80) name=name.Substring(0,80);
            return name.Length==0?"Asset":name;
        }
        static string Save(UnityEngine.Object asset,string folder,string name,string ext)
        {
            string path=AssetDatabase.GenerateUniqueAssetPath(folder+"/"+Clean(name)+ext);
            AssetDatabase.CreateAsset(asset,path);
            return path;
        }
        static void SetTransform(Transform t,Matrix4x4 m,bool mirror)
        {
            if(mirror)
            {
                var flip=Matrix4x4.Scale(new Vector3(-1,1,1));
                m=flip*m*flip;
            }
            Vector3 x=m.GetColumn(0),y=m.GetColumn(1),z=m.GetColumn(2);
            Vector3 scale=new Vector3(x.magnitude,y.magnitude,z.magnitude);
            if(scale.x<1e-7f||scale.y<1e-7f||scale.z<1e-7f) throw new InvalidDataException("Degenerate frame matrix.");
            x/=scale.x; y/=scale.y; z/=scale.z;
            if(Mathf.Abs(Vector3.Dot(x,y))>0.001f||Mathf.Abs(Vector3.Dot(y,z))>0.001f||Mathf.Abs(Vector3.Dot(z,x))>0.001f)
                throw new InvalidDataException("Frame contains shear that cannot be represented by Unity Transform.");
            if(Vector3.Dot(Vector3.Cross(x,y),z)<0) { scale.x=-scale.x; x=-x; }
            t.localPosition=m.GetColumn(3); t.localRotation=Quaternion.LookRotation(z,y); t.localScale=scale;
        }
        static Material MakeMaterial(GameCubeMeshDecoder.MaterialInfo info,Dictionary<string,Texture2D> textures, HashSet<string> missing)
        {
            string pipeline=GraphicsSettings.currentRenderPipeline?.GetType().Name ?? "";
            Shader shader=pipeline.Contains("Universal")?Shader.Find("Universal Render Pipeline/Lit"):
                pipeline.Contains("HDRender")?Shader.Find("HDRP/Lit"):Shader.Find("Standard");
            if(shader==null) throw new InvalidOperationException("No supported Lit shader found for current render pipeline.");
            var m=new Material(shader);
            if(m.HasProperty("_BaseColor")) m.SetColor("_BaseColor",info.Color);
            if(m.HasProperty("_Color")) m.SetColor("_Color",info.Color);
            if(!string.IsNullOrEmpty(info.TextureName))
            {
                if(textures.TryGetValue(info.TextureName,out Texture2D t))
                {
                    if(m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap",t);
                    if(m.HasProperty("_BaseColorMap")) m.SetTexture("_BaseColorMap",t);
                    if(m.HasProperty("_MainTex")) m.SetTexture("_MainTex",t);
                }
                else missing.Add(info.TextureName);
            }
            return m;
        }
        void Run()
        {
            string folder=null; GameObject root=null;
            try
            {
                // Parse all selected inputs before creating any project assets.
                byte[] modelBytes=null,textureBytes=null;
                string inputName;
                if(archive!=null)
                {
                    using(var stream=File.OpenRead(archivePath))
                    {
                        var fresh=FpkArchive.Read(stream);
                        if(fresh.Entries.Count!=archive.Entries.Count||fresh.ArchiveSize!=archive.ArchiveSize)
                            throw new InvalidDataException("Archive changed; reload the manifest.");
                        foreach(int idx in new[]{archiveDff,archiveTxd})
                            if(idx>=0 && fresh.Entries[idx].ToString()!=archive.Entries[idx].ToString())
                                throw new InvalidDataException("Archive entry changed; reload the manifest.");
                        if(archiveDff>=0) modelBytes=FpkArchive.ReadEntry(stream,archiveDff);
                        if(archiveTxd>=0) textureBytes=FpkArchive.ReadEntry(stream,archiveTxd);
                    }
                    inputName=archive.Entries[archiveDff>=0?archiveDff:archiveTxd].Name;
                }
                else
                {
                    if(!string.IsNullOrWhiteSpace(dff)) modelBytes=Read(dff);
                    if(!string.IsNullOrWhiteSpace(txd)) textureBytes=Read(txd);
                    inputName=modelBytes==null?txd:dff;
                }
                var model=modelBytes==null?null:GameCubeMeshDecoder.Decode(modelBytes);
                var images=textureBytes==null?new List<GameCubeTextureDecoder.Image>():GameCubeTextureDecoder.Decode(textureBytes);
                if(model==null && images.Count==0) throw new InvalidDataException("No importable content.");
                string name=Clean(Path.GetFileNameWithoutExtension(inputName));
                string candidate=AssetDatabase.GenerateUniqueAssetPath("Assets/RW_"+name);
                string guid=AssetDatabase.CreateFolder("Assets",Path.GetFileName(candidate));
                if(string.IsNullOrEmpty(guid)) throw new IOException("Could not create output folder.");
                folder=AssetDatabase.GUIDToAssetPath(guid);
                var textures=new Dictionary<string,Texture2D>(StringComparer.OrdinalIgnoreCase);
                var missing=new HashSet<string>();
                foreach(var image in images)
                {
                    if(textures.ContainsKey(image.Name)) throw new InvalidDataException("Duplicate texture name: "+image.Name);
                    var t=image.CreateTexture(); Save(t,folder,image.Name,".asset"); textures.Add(image.Name,t);
                }
                bool skin=false;
                GameObject prefab=null;
                if(model!=null)
                {
                    root=new GameObject(name);
                    var frames=new Transform[model.Frames.Count];
                    var meshes=new Mesh[model.Geometries.Count];
                    var materials=new Material[meshes.Length][];
                    var shared=new Dictionary<GameCubeMeshDecoder.MaterialInfo,Material>();
                    // Create frames with a common root first; parents may follow children.
                    for(int i=0;i<frames.Length;i++)
                    {
                        frames[i]=new GameObject(Clean(model.Frames[i].Name)).transform;
                        frames[i].SetParent(root.transform,false);
                    }
                    for(int i=0;i<frames.Length;i++)
                    {
                        var frame=model.Frames[i];
                        frames[i].SetParent(frame.Parent<0?root.transform:frames[frame.Parent],false);
                        SetTransform(frames[i],frame.Local,mirrorX);
                    }
                    for(int i=0;i<meshes.Length;i++)
                    {
                        var g=model.Geometries[i]; skin|=g.HasSkin;
                        meshes[i]=g.CreateMesh(mirrorX); meshes[i].name="Geometry_"+i;
                        Save(meshes[i],folder,meshes[i].name,".asset");
                        materials[i]=new Material[g.Materials.Length];
                        for(int j=0;j<g.Materials.Length;j++)
                        {
                            var info=g.Materials[j];
                            if(!shared.TryGetValue(info,out Material m))
                            {
                                m=MakeMaterial(info,textures,missing);
                                m.name=string.IsNullOrEmpty(info.TextureName)?"Material_"+i+"_"+j:info.TextureName;
                                Save(m,folder,m.name,".mat"); shared.Add(info,m);
                            }
                            materials[i][j]=m;
                        }
                    }
                    for(int i=0;i<model.Atomics.Count;i++)
                    {
                        var a=model.Atomics[i]; var obj=new GameObject("Atomic_"+i);
                        obj.transform.SetParent(frames[a.Frame],false);
                        obj.AddComponent<MeshFilter>().sharedMesh=meshes[a.Geometry];
                        obj.AddComponent<MeshRenderer>().sharedMaterials=materials[a.Geometry];
                    }
                    prefab=PrefabUtility.SaveAsPrefabAsset(root,folder+"/"+name+".prefab");
                    if(prefab==null) throw new IOException("Prefab save failed.");
                }
                AssetDatabase.SaveAssets();
                Selection.activeObject=prefab!=null?(UnityEngine.Object)prefab:AssetDatabase.LoadAssetAtPath<DefaultAsset>(folder);
                status="Imported to "+folder+". Textures: "+images.Count+", meshes: "+(model?.Geometries.Count??0)+
                    ". Base mip only; materials use opaque Lit shading."+
                    (skin?" Skin data detected but NOT applied: static geometry only, pose may differ.":"")+
                    (missing.Count>0?" Unresolved textures: "+string.Join(", ",missing):"");
                Debug.Log("[RW GC] "+status);
            }
            catch(Exception ex)
            {
                if(folder!=null && AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
                status="Import failed: "+ex.Message;
                Debug.LogWarning("[RW GC] "+status);
            }
            finally { if(root!=null) DestroyImmediate(root); }
        }
    }
}
