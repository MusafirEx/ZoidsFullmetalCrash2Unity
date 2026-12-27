using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Object = UnityEngine.Object;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEditor.Presets;
using UnityEngine;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    [CustomEditor(typeof(FpkAssetImporter))]
    public sealed class FpkAssetImporterEditor : ScriptedImporterEditor
    {
        static readonly string[] Tabs={ "Model", "Rig", "Animation", "Materials" };
        const int MaxShown=80;
        int activeTab;
        string meshSearch="",jointSearch="",animationSearch="",materialSearch="";
        string animationReport="";
        Vector2 animationScroll;
        int inspectedAnimation=-1;
        string inventoryPath="";
        Hash128 inventoryHash;
        bool inventoryValid;
        string inventoryError="";
        GameObject importedRoot;
        Mesh[] meshes=Array.Empty<Mesh>();
        Material[] materials=Array.Empty<Material>();
        Texture2D[] textures=Array.Empty<Texture2D>();
        AnimationClip[] clips=Array.Empty<AnimationClip>();
        SkinnedMeshRenderer[] skinned=Array.Empty<SkinnedMeshRenderer>();
        MeshRenderer[] statics=Array.Empty<MeshRenderer>();
        string[] jointPaths=Array.Empty<string>();
        TextAsset importReport;
        FpkArchive archive;
        string manifestError = "";
        string cachedPath;
        DateTime cachedWriteTime;
        long cachedLength=-1;

        void LoadManifest()
        {
            var importer = (FpkAssetImporter)target;
            string path = importer.assetPath;
            try
            {
                var info=new FileInfo(path);
                DateTime writeTime=info.LastWriteTimeUtc;
                long length=info.Length;
                if(cachedPath==path&&cachedWriteTime==writeTime&&cachedLength==length) return;
                cachedPath=path; cachedWriteTime=writeTime; cachedLength=length;
                archive=null; manifestError="";
                animationReport=""; inspectedAnimation=-1;
                inventoryValid=false;
                archive = FpkArchive.ReadFile(path);
            }
            catch (Exception ex) { archive = null; manifestError = ex.Message; animationReport=""; inspectedAnimation=-1; }
        }

        void EntryPopup(string field, string label, string extension)
        {
            SerializedProperty property = serializedObject.FindProperty(field);
            if (archive == null)
            {
                EditorGUILayout.PropertyField(property, new GUIContent(label));
                return;
            }
            var names = new List<string> { "Automatic (only one candidate)", "(None)" };
            var values = new List<int> { -2, -1 };
            for (int i = 0; i < archive.Entries.Count; i++)
                if (FpkAssetImporter.IsCandidate(archive.Entries[i], extension))
                {
                    names.Add(i + ": " + archive.Entries[i].Name);
                    values.Add(i);
                }
            if (!values.Contains(property.intValue))
            {
                names.Add("Missing or invalid entry: " + property.intValue);
                values.Add(property.intValue);
            }
            property.intValue = EditorGUILayout.IntPopup(label, property.intValue, names.ToArray(), values.ToArray());
        }

        // Use Unity's own Preset Manager rather than silently authorizing all future imports.
        // The user chooses whether (and for which project/folders) to register the preset.
        void CreateProjectPreset()
        {
            var importer=(FpkAssetImporter)target;
            if(!importer.authorized || importer.mode!=FpkImportMode.AllSupportedEntries) return;
            string path=EditorUtility.SaveFilePanelInProject("Save FPK import defaults", "FpkImportDefaults",
                "preset", "Save a preset of the current settings. Use only for files you are authorized to import.");
            if(string.IsNullOrEmpty(path)) return;
            if(File.Exists(path)||AssetDatabase.LoadMainAssetAtPath(path)!=null)
            {
                EditorUtility.DisplayDialog("Preset already exists","Choose a new filename, or update your existing preset using Unity's Preset Manager.","OK");
                return;
            }
            var preset=new Preset(importer);
            AssetDatabase.CreateAsset(preset,path);
            AssetDatabase.SaveAssets();
            Selection.activeObject=preset;
            EditorGUIUtility.PingObject(preset);
            EditorUtility.DisplayDialog("FPK preset saved",
                "Select Set as Default in the preset Inspector to use these settings for new FPK files in this project. You can restrict the preset in Project Settings > Preset Manager. Import only files you have permission to use.","OK");
            GUIUtility.ExitGUI();
        }

        void RefreshInventory()
        {
            // This runs in the Inspector, never in OnImportAsset. Inspect the last
            // applied artifact; changing a pending field does not build an extra copy.
            string path=((FpkAssetImporter)target).assetPath;
            try
            {
                Hash128 hash=AssetDatabase.GetAssetDependencyHash(path);
                if(inventoryValid&&inventoryPath==path&&inventoryHash==hash) return;
                ResetInventory();
                inventoryPath=path;
                inventoryHash=hash;
                var assets=AssetDatabase.LoadAllAssetsAtPath(path);
                importedRoot=AssetDatabase.LoadMainAssetAtPath(path) as GameObject;
                meshes=assets.OfType<Mesh>().OrderBy(x=>x.name,StringComparer.Ordinal).ToArray();
                materials=assets.OfType<Material>().OrderBy(x=>x.name,StringComparer.Ordinal).ToArray();
                textures=assets.OfType<Texture2D>().OrderBy(x=>x.name,StringComparer.Ordinal).ToArray();
                clips=assets.OfType<AnimationClip>().OrderBy(x=>x.name,StringComparer.Ordinal).ToArray();
                importReport=assets.OfType<TextAsset>().FirstOrDefault(x=>x.name.EndsWith("_ImportReport",StringComparison.Ordinal));
                if(importedRoot!=null)
                {
                    skinned=importedRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    statics=importedRoot.GetComponentsInChildren<MeshRenderer>(true);
                    var joints=new HashSet<Transform>();
                    foreach(var renderer in skinned)
                        foreach(var bone in renderer.bones)
                            if(bone!=null&&joints.Count<16384) joints.Add(bone);
                    jointPaths=joints.Select(bone=>
                            bone==importedRoot.transform||bone.IsChildOf(importedRoot.transform)?
                                AnimationUtility.CalculateTransformPath(bone,importedRoot.transform):
                                bone.name)
                        .Select(pathName=>string.IsNullOrEmpty(pathName)?"(Model root)":pathName)
                        .OrderBy(x=>x,StringComparer.Ordinal).ToArray();
                }
                inventoryValid=true;
            }
            catch(Exception ex)
            {
                ResetInventory();
                inventoryError=ex.Message;
            }
        }

        void ResetInventory()
        {
            inventoryValid=false;
            inventoryError="";
            importedRoot=null;
            importReport=null;
            meshes=Array.Empty<Mesh>();
            materials=Array.Empty<Material>();
            textures=Array.Empty<Texture2D>();
            clips=Array.Empty<AnimationClip>();
            skinned=Array.Empty<SkinnedMeshRenderer>();
            statics=Array.Empty<MeshRenderer>();
            jointPaths=Array.Empty<string>();
        }

        static bool Matches(string label,string search) =>
            string.IsNullOrWhiteSpace(search)||label.IndexOf(search.Trim(),StringComparison.OrdinalIgnoreCase)>=0;

        static void Section(string title)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(title,EditorStyles.boldLabel);
        }

        static void DrawBoundedAssets<T>(IEnumerable<T> assets,string search,Func<T,string> details) where T:Object
        {
            int matches=0;
            foreach(var item in assets)
            {
                if(item==null||!Matches(item.name,search)) continue;
                matches++;
                if(matches>MaxShown) continue;
                using(new EditorGUILayout.HorizontalScope())
                {
                    using(new EditorGUI.DisabledScope(true))
                        EditorGUILayout.ObjectField(item,typeof(T),false);
                    if(GUILayout.Button("Ping",GUILayout.Width(42))) EditorGUIUtility.PingObject(item);
                }
                string description=details(item);
                if(!string.IsNullOrEmpty(description)) EditorGUILayout.LabelField(description,EditorStyles.miniLabel);
            }
            if(matches==0) EditorGUILayout.LabelField("No matching assets.");
            else if(matches>MaxShown)
                EditorGUILayout.HelpBox("Showing "+MaxShown+" of "+matches+". Use Search to narrow the list.",MessageType.Info);
        }

        void DrawModel(bool editable)
        {
            using(new EditorGUI.DisabledScope(!editable))
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("modelScale"),new GUIContent("Scale Factor"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("mirrorX"),new GUIContent("Mirror X"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("gxAmbiguityMode"),new GUIContent("GX Ambiguity Mode"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("recoverInvalidNormals"),new GUIContent("Recover Invalid Normals"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("recoverTriangleCounts"),new GUIContent("Recover Triangle Counts"));
            }
            if(editable&&serializedObject.FindProperty("mode").enumValueIndex==(int)FpkImportMode.SelectedEntries)
                EntryPopup("dffEntry","DFF entry",".dff");

            Section("Imported mesh inventory");
            EditorGUILayout.LabelField("Meshes",meshes.Length.ToString());
            EditorGUILayout.LabelField("Vertices (unique mesh assets)",meshes.Sum(x=>(long)x.vertexCount).ToString());
            EditorGUILayout.LabelField("MeshRenderers",statics.Length.ToString());
            EditorGUILayout.LabelField("SkinnedMeshRenderers",skinned.Length.ToString());
            if(importedRoot==null) EditorGUILayout.HelpBox("No model is present in the last applied import.",MessageType.Info);
            if(importReport!=null)
            {
                string warning=importReport.text.Split('\n').FirstOrDefault(x=>x.StartsWith("Recovery warnings: ",StringComparison.Ordinal));
                if(warning!=null && warning.Trim()!="Recovery warnings: 0")
                    EditorGUILayout.HelpBox(warning+" — review the imported geometry and the detailed ImportReport.",MessageType.Warning);
            }
            meshSearch=EditorGUILayout.TextField("Search meshes",meshSearch);
            DrawBoundedAssets(meshes,meshSearch,x=>x.vertexCount+" vertices | "+x.subMeshCount+" submeshes");
        }

        void DrawRig(bool editable)
        {
            var skinning=serializedObject.FindProperty("experimentalSkinning");
            using(new EditorGUI.DisabledScope(!editable))
                EditorGUILayout.PropertyField(skinning,new GUIContent("Experimental Skinning"));
            EditorGUILayout.HelpBox(skinning.boolValue
                ? "Attempts validated native Skin/HAnim binding. Unsupported skin layouts remain static; details are in the import report."
                : "Skin weights are disabled in these settings. Apply to update the imported result.",MessageType.Info);
            Section("Imported rig");
            EditorGUILayout.LabelField("SkinnedMeshRenderers",skinned.Length.ToString());
            EditorGUILayout.LabelField("Static MeshRenderers",statics.Length.ToString());
            EditorGUILayout.LabelField("Unique referenced joints",jointPaths.Length.ToString());
            int shown=Math.Min(skinned.Length,20);
            for(int i=0;i<shown;i++)
            {
                var renderer=skinned[i];
                using(new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField(renderer,typeof(SkinnedMeshRenderer),false);
                EditorGUILayout.LabelField(renderer.bones.Length+" bone references",EditorStyles.miniLabel);
            }
            if(shown<skinned.Length) EditorGUILayout.LabelField("Showing "+shown+" of "+skinned.Length+" skinned renderers.");
            jointSearch=EditorGUILayout.TextField("Search joints",jointSearch);
            var matching=jointPaths.Where(x=>Matches(x,jointSearch)).ToArray();
            foreach(string joint in matching.Take(MaxShown)) EditorGUILayout.SelectableLabel(joint,EditorStyles.miniLabel,GUILayout.Height(16));
            if(matching.Length==0) EditorGUILayout.LabelField("No matching bound joints.");
            if(matching.Length>MaxShown) EditorGUILayout.HelpBox("Showing "+MaxShown+" of "+matching.Length+". Use Search to narrow.",MessageType.Info);
            EditorGUILayout.HelpBox("Generic Avatar creation and root-motion settings are not implemented yet.",MessageType.Info);
        }

        void InspectAnimation(int index,FpkArchive.Entry expected)
        {
            inspectedAnimation=index;
            animationScroll=Vector2.zero;
            try
            {
                using(var stream=File.OpenRead(((FpkAssetImporter)target).assetPath))
                {
                    var fresh=FpkArchive.Read(stream);
                    if(index<0||index>=fresh.Entries.Count) throw new InvalidDataException("Archive entry changed. Reselect the FPK.");
                    var entry=fresh.Entries[index];
                    if(entry.Name!=expected.Name||entry.Offset!=expected.Offset||
                       entry.PackedSize!=expected.PackedSize||entry.UnpackedSize!=expected.UnpackedSize||
                       !FpkAssetImporter.IsCandidate(entry,".anm"))
                        throw new InvalidDataException("Archive entry changed. Reselect the FPK.");
                    animationReport=RenderWareProbe.Inspect(FpkArchive.ReadEntry(stream,index),entry.Name);
                }
            }
            catch(Exception ex) { animationReport="ANM metadata inspection failed: "+ex.Message; }
        }

        void DrawAnimation(bool editable)
        {
            using(new EditorGUI.DisabledScope(!editable))
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("confirmEndpointHAnimOrder"),new GUIContent("Confirm endpoint HAnim order"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("loopEndpointAnimations"),new GUIContent("Loop endpoint clips"));
            }
            EditorGUILayout.HelpBox("Experimental: only exact two-endpoint tracks with validated byte-offset links and a unique matching HAnim hierarchy are supported. Confirm that the order of first records matches HAnim node indices before enabling. Review the resulting poses; no scale curves or intermediate source keys are invented.",MessageType.Info);
            Section("ANM archive entries");
            animationSearch=EditorGUILayout.TextField("Search entries",animationSearch);
            int total=0,matching=0;
            if(archive!=null)
                for(int i=0;i<archive.Entries.Count;i++)
                    if(FpkAssetImporter.IsCandidate(archive.Entries[i],".anm")) total++;
            EditorGUILayout.LabelField("Non-empty ANM entries",total.ToString());
            if(archive!=null)
                for(int i=0;i<archive.Entries.Count;i++)
                {
                    var entry=archive.Entries[i];
                    string label="["+i+"] "+entry.Name;
                    if(!FpkAssetImporter.IsCandidate(entry,".anm")||!Matches(label,animationSearch)) continue;
                    matching++;
                    if(matching>MaxShown) continue;
                    using(new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField(new GUIContent(label,entry.ToString()));
                        if(GUILayout.Button("Inspect",GUILayout.Width(62))) InspectAnimation(i,entry);
                    }
                    EditorGUILayout.LabelField(entry.UnpackedSize+" bytes unpacked",EditorStyles.miniLabel);
                }
            if(matching==0) EditorGUILayout.LabelField("No matching ANM entries.");
            if(matching>MaxShown) EditorGUILayout.HelpBox("Showing "+MaxShown+" of "+matching+". Use Search to narrow.",MessageType.Info);
            if(!string.IsNullOrEmpty(animationReport))
            {
                Section("Metadata for entry "+inspectedAnimation);
                animationScroll=EditorGUILayout.BeginScrollView(animationScroll,GUILayout.Height(230));
                EditorGUILayout.SelectableLabel(animationReport,EditorStyles.textArea,
                    GUILayout.Height(Mathf.Max(220,18f*(animationReport.Count(c=>c=='\n')+1))));
                EditorGUILayout.EndScrollView();
                if(GUILayout.Button("Copy ANM Metadata")) EditorGUIUtility.systemCopyBuffer=animationReport;
            }
            Section("Imported AnimationClips");
            EditorGUILayout.LabelField("Clips",clips.Length.ToString());
            DrawBoundedAssets(clips,"",x=>x.length.ToString("0.###")+" s");
        }

        string textureProviderStatus="";
        void DrawMaterials(bool editable)
        {
            using(new EditorGUI.DisabledScope(!editable))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("shareIdenticalMaterials"),new GUIContent("Share Identical Materials"));
            if(editable&&serializedObject.FindProperty("mode").enumValueIndex==(int)FpkImportMode.SelectedEntries)
                EntryPopup("txdEntry","TXD entry",".txd");
            Section("Shared texture sources");
            var folder=serializedObject.FindProperty("externalTextureFolder");
            var variant=serializedObject.FindProperty("externalTextureVariant");
            var sources=serializedObject.FindProperty("externalTextureArchiveGuids");
            using(new EditorGUI.DisabledScope(!editable))
            {
                EditorGUILayout.PropertyField(folder,new GUIContent("External Texture Folder"));
                EditorGUILayout.PropertyField(variant,new GUIContent("Exact FPK filename"));
                if(GUILayout.Button("Collect Texture Sources"))
                {
                    try
                    {
                        var guids=FpkAssetImporter.CollectTextureProviders(folder.stringValue,variant.stringValue,out textureProviderStatus);
                        sources.arraySize=guids.Length;
                        for(int i=0;i<guids.Length;i++) sources.GetArrayElementAtIndex(i).stringValue=guids[i];
                    }
                    catch(Exception ex) { textureProviderStatus=ex.Message; }
                }
                if(GUILayout.Button("Clear Sources")) { sources.arraySize=0; textureProviderStatus="Sources cleared."; }
            }
            EditorGUILayout.LabelField("Collected providers",sources.arraySize.ToString());
            for(int i=0;i<Math.Min(sources.arraySize,12);i++)
                EditorGUILayout.LabelField(AssetDatabase.GUIDToAssetPath(sources.GetArrayElementAtIndex(i).stringValue),EditorStyles.miniLabel);
            if(sources.arraySize>12) EditorGUILayout.LabelField("Additional providers not shown.");
            if(!string.IsNullOrEmpty(textureProviderStatus)) EditorGUILayout.HelpBox(textureProviderStatus,MessageType.Info);
            EditorGUILayout.HelpBox("Collect from an existing Assets folder (for example Assets/arms), with an exact archive filename such as 0000 (blank = all). Authorize and import the texture-only source FPKs separately. Local textures take priority; ambiguous external names are left unresolved. Re-collect when the source list changes.",MessageType.Info);
            Section("Imported material assets");
            EditorGUILayout.LabelField("Materials",materials.Length.ToString());
            EditorGUILayout.LabelField("Textures",textures.Length.ToString());
            materialSearch=EditorGUILayout.TextField("Search materials / textures",materialSearch);
            DrawBoundedAssets(materials,materialSearch,x=>x.shader!=null?x.shader.name:"No shader");
            Section("Imported texture assets");
            DrawBoundedAssets(textures,materialSearch,x=>x.width+" × "+x.height+" | "+x.format);
            EditorGUILayout.HelpBox("Local materials and textures remain embedded in the FPK. Shared texture references point directly at the source FPK sub-assets; no external copies are created.",MessageType.Info);
        }

        public override void OnInspectorGUI()
        {
            if(Event.current.type==EventType.Layout)
            {
                LoadManifest();
                RefreshInventory();
            }
            serializedObject.Update();
            if(archive!=null) EditorGUILayout.LabelField("Archive entries",archive.Entries.Count.ToString());
            if(manifestError.Length>0) EditorGUILayout.HelpBox(manifestError,MessageType.Warning);

            var mode=serializedObject.FindProperty("mode");
            var authorized=serializedObject.FindProperty("authorized");
            EditorGUILayout.PropertyField(mode,new GUIContent("Import Mode"));
            bool editable=mode.enumValueIndex!=(int)FpkImportMode.ManifestOnly;
            if(editable)
            {
                authorized.boolValue=EditorGUILayout.ToggleLeft("I have permission to import and use these assets.",authorized.boolValue);
                if(!authorized.boolValue) EditorGUILayout.HelpBox("Only the archive manifest is imported until permission is confirmed.",MessageType.Info);
            }
            if (mode.enumValueIndex == (int)FpkImportMode.AllSupportedEntries)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("keepValidModelEntries"),new GUIContent("Keep valid DFF entries"));
            }
            if (importReport != null && importReport.text.IndexOf("\nImport partially succeeded.", StringComparison.Ordinal) >= 0)
                EditorGUILayout.HelpBox("Partial import: some DFF entries failed. The archive contains only completely decoded models. See Import Report for skipped entries.",MessageType.Warning);
            EditorGUILayout.Space();
            activeTab=GUILayout.Toolbar(activeTab,Tabs);
            EditorGUILayout.LabelField("Results below reflect the last applied import.",EditorStyles.miniLabel);
            if(inventoryError.Length>0) EditorGUILayout.HelpBox(inventoryError,MessageType.Warning);
            switch(activeTab)
            {
                case 0: DrawModel(editable); break;
                case 1: DrawRig(editable); break;
                case 2: DrawAnimation(editable); break;
                case 3: DrawMaterials(editable); break;
            }
            Section("Import report");
            using(new EditorGUI.DisabledScope(importReport==null))
            {
                using(new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField(importReport,typeof(TextAsset),false);
                if(GUILayout.Button("Copy Last Import Report")&&importReport!=null)
                    EditorGUIUtility.systemCopyBuffer=importReport.text;
            }
            if(GUILayout.Button("Refresh Imported Results")) inventoryValid=false;
            serializedObject.ApplyModifiedProperties();
            ApplyRevertGUI();

            var current=(FpkAssetImporter)target;
            if(current.mode==FpkImportMode.AllSupportedEntries&&current.authorized)
            {
                EditorGUILayout.Space();
                if(GUILayout.Button("Create Project Default Preset...")) CreateProjectPreset();
            }
        }
    }
}
