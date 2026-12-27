using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    [CustomEditor(typeof(FpkAssetImporter))]
    public sealed class FpkAssetImporterEditor : ScriptedImporterEditor
    {
        FpkArchive archive;
        string manifestError = "";
        string cachedPath;
        DateTime cachedWriteTime;

        void LoadManifest()
        {
            var importer = (FpkAssetImporter)target;
            string path = importer.assetPath;
            try
            {
                DateTime writeTime = File.GetLastWriteTimeUtc(path);
                if (cachedPath == path && cachedWriteTime == writeTime) return;
                cachedPath = path; cachedWriteTime = writeTime;
                archive = null; manifestError = "";
                archive = FpkArchive.ReadFile(path);
            }
            catch (Exception ex) { archive = null; manifestError = ex.Message; }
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

        public override void OnInspectorGUI()
        {
            LoadManifest();
            serializedObject.Update();
            EditorGUILayout.HelpBox("The FPK is the source container. Its import artifacts appear as expandable sub-assets in the Project window. No RW_* folder or extracted files are created.", MessageType.Info);
            if (archive != null) EditorGUILayout.LabelField("Archive entries", archive.Entries.Count.ToString());
            if (manifestError.Length > 0) EditorGUILayout.HelpBox(manifestError, MessageType.Warning);

            var mode = serializedObject.FindProperty("mode");
            EditorGUILayout.PropertyField(mode, new GUIContent("Import Mode"));
            if (mode.enumValueIndex != (int)FpkImportMode.ManifestOnly)
            {
                if (mode.enumValueIndex == (int)FpkImportMode.SelectedEntries)
                {
                    EntryPopup("dffEntry", "DFF entry", ".dff");
                    EntryPopup("txdEntry", "TXD entry", ".txd");
                }
                else EditorGUILayout.HelpBox("Attempts all non-empty DFF/TXD entries, within the archive budgets. Unsupported entries cause a diagnostic-only result; ANM and other file types are not imported.", MessageType.Info);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("mirrorX"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("shareIdenticalMaterials"));
                var skinning=serializedObject.FindProperty("experimentalSkinning");
                EditorGUILayout.PropertyField(skinning, new GUIContent("Experimental Skinning"));
                EditorGUILayout.HelpBox(skinning.boolValue
                    ? "Attempts strict native GameCube Skin/HAnim binding. Invalid or unmatched skin layouts remain static with a reason in the import report. ANM is not imported."
                    : "Mesh is static: skin weights are disabled. Animation is not imported. Materials share identical supported settings.",
                    MessageType.Warning);
                var authorized = serializedObject.FindProperty("authorized");
                authorized.boolValue = EditorGUILayout.ToggleLeft("I have permission to import and use these assets.", authorized.boolValue);
                if (!authorized.boolValue) EditorGUILayout.HelpBox("Until permission is confirmed, only the archive manifest is imported.", MessageType.Info);
            }
            serializedObject.ApplyModifiedProperties();
            ApplyRevertGUI();
        }
    }
}
