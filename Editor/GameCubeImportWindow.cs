using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    public sealed class GameCubeImportWindow : EditorWindow
    {
        string dff="",txd="";
        bool mirrorX=true,authorized,shareIdenticalMaterials=true,experimentalSkinning;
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
            EditorGUILayout.HelpBox("FPK archives now import directly as sub-assets. Select the FPK in the Project window, choose its Import Mode in the Inspector, and click Apply. This window is only for standalone authorized DFF/TXD files.",MessageType.Info);
            FileRow("DFF","dff",ref dff); FileRow("TXD","txd",ref txd);
            mirrorX=EditorGUILayout.Toggle("Mirror X (handedness)",mirrorX);
            shareIdenticalMaterials=EditorGUILayout.Toggle("Share identical materials",shareIdenticalMaterials);
            experimentalSkinning=EditorGUILayout.Toggle("Experimental Skinning",experimentalSkinning);
            authorized=EditorGUILayout.ToggleLeft("I have permission to import and use these assets.",authorized);
            bool hasInput=!string.IsNullOrWhiteSpace(dff)||!string.IsNullOrWhiteSpace(txd);
            using(new EditorGUI.DisabledScope(!authorized || !hasInput))
                if(GUILayout.Button("Import to new Assets folder")) Run();
            if(status.Length>0) EditorGUILayout.HelpBox(status,MessageType.Info);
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
        void Run()
        {
            string folder=null; GameObject root=null;
            try
            {
                // Parse all selected inputs before creating any project assets.
                byte[] modelBytes=string.IsNullOrWhiteSpace(dff)?null:Read(dff);
                byte[] textureBytes=string.IsNullOrWhiteSpace(txd)?null:Read(txd);
                string inputName=modelBytes==null?txd:dff;
                var model=modelBytes==null?null:GameCubeMeshDecoder.Decode(modelBytes,experimentalSkinning);
                var images=textureBytes==null?new List<GameCubeTextureDecoder.Image>():GameCubeTextureDecoder.Decode(textureBytes);
                if(model==null && images.Count==0) throw new InvalidDataException("No importable content.");
                string name=Clean(Path.GetFileNameWithoutExtension(inputName));
                string candidate=AssetDatabase.GenerateUniqueAssetPath("Assets/RW_"+name);
                string guid=AssetDatabase.CreateFolder("Assets",Path.GetFileName(candidate));
                if(string.IsNullOrEmpty(guid)) throw new IOException("Could not create output folder.");
                folder=AssetDatabase.GUIDToAssetPath(guid);
                var textures=new Dictionary<string,Texture2D>(StringComparer.OrdinalIgnoreCase);
                var missing=new HashSet<string>();
                string textureFolder=AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(folder,"Textures"));
                string meshFolder=model==null?folder:AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(folder,"Meshes"));
                string materialFolder=model==null?folder:AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(folder,"Materials"));
                if(string.IsNullOrEmpty(textureFolder)||string.IsNullOrEmpty(meshFolder)||string.IsNullOrEmpty(materialFolder))
                    throw new IOException("Could not create asset subfolders.");
                foreach(var image in images)
                {
                    if(textures.ContainsKey(image.Name)) throw new InvalidDataException("Duplicate texture name: "+image.Name);
                    var t=image.CreateTexture(); Save(t,textureFolder,image.Name,".asset"); textures.Add(image.Name,t);
                }
                bool skin=false;
                int skinned=0,skinFallbacks=0;
                long skinWork=0;
                GameObject prefab=null;
                if(model!=null)
                {
                    root=new GameObject(name);
                    var frames=new Transform[model.Frames.Count];
                    var meshes=new Mesh[model.Geometries.Count];
                    var materials=new Material[meshes.Length][];
                    var shared=new Dictionary<string,Material>(StringComparer.Ordinal);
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
                        GameCubeAssetUtilities.SetTransform(frames[i],frame.Local,mirrorX);
                    }
                    for(int i=0;i<meshes.Length;i++)
                    {
                        var g=model.Geometries[i]; skin|=g.HasSkin;
                        meshes[i]=g.CreateMesh(mirrorX); meshes[i].name="Geometry_"+i;
                        Save(meshes[i],meshFolder,meshes[i].name,".asset");
                        materials[i]=new Material[g.Materials.Length];
                        for(int j=0;j<g.Materials.Length;j++)
                        {
                            var info=g.Materials[j];
                            Texture2D texture=null;
                            if(!string.IsNullOrEmpty(info.TextureName) && !textures.TryGetValue(info.TextureName,out texture))
                                missing.Add(info.TextureName);
                            string key=FpkAssetImporter.MaterialKey(info.Color,texture==null?null:info.TextureName.ToUpperInvariant(),info.TextureName);
                            if(!shareIdenticalMaterials) key+="|slot:"+i+":"+j;
                            if(!shared.TryGetValue(key,out Material m))
                            {
                                m=GameCubeAssetUtilities.MakeMaterial(info,texture);
                                m.name=string.IsNullOrEmpty(info.TextureName)?"Material_"+i+"_"+j:info.TextureName;
                                Save(m,materialFolder,m.name,".mat"); shared.Add(key,m);
                            }
                            materials[i][j]=m;
                        }
                    }
                    int hierarchyCount=0;
                    foreach(var f in model.Frames) if(f.HAnimNodeIds!=null) hierarchyCount++;
                    for(int i=0;i<model.Atomics.Count;i++)
                    {
                        var a=model.Atomics[i]; var obj=new GameObject("Atomic_"+i);
                        obj.transform.SetParent(frames[a.Frame],false);
                        var g=model.Geometries[a.Geometry];
                        if(experimentalSkinning && g.HasSkin)
                        {
                            skinWork+=(long)model.Frames.Count*Math.Max(1,hierarchyCount);
                            string reason;
                            if(skinWork>16777216) reason="Skin binding work budget exceeded.";
                            else if(GameCubeSkinBinding.TryApply(model,g,meshes[a.Geometry],frames,root.transform,a.Frame,
                                obj,materials[a.Geometry],mirrorX,out reason))
                            {
                                skinned++;
                                EditorUtility.SetDirty(meshes[a.Geometry]);
                                continue;
                            }
                            skinFallbacks++;
                            if(skinFallbacks<=40) Debug.LogWarning("[RW GC Skin] Atomic "+i+": "+reason);
                        }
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
                    (experimentalSkinning?" Skinned atomics: "+skinned+"; skin fallbacks: "+skinFallbacks+".":
                    skin?" Skin data detected but NOT applied: enable Experimental Skinning.":"")+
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
