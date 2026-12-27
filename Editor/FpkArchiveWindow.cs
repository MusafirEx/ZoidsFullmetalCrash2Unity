using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    public sealed class FpkArchiveWindow : EditorWindow
    {
        string assetPath = "";
        string status = "";
        string summary = "";
        string validationReport = "";
        FpkArchive archive;
        Vector2 scroll;
        int index;

        [MenuItem("Tools/Zoids Full Metal Crash/FPK Archive Inspector")]
        static void Open()
        {
            var window = GetWindow<FpkArchiveWindow>("FPK Archive Inspector");
            window.LoadSelection();
        }

        [MenuItem("Assets/Zoids Full Metal Crash/Inspect FPK archive", false, 2001)]
        static void OpenSelected() => Open();

        void OnGUI()
        {
            EditorGUILayout.HelpBox("Select an FPK file in the Project window. Read-only manifest; optional payload validation happens in memory without saving assets.", MessageType.Info);
            if (GUILayout.Button("Read selected FPK")) LoadSelection();
            if (!string.IsNullOrEmpty(assetPath)) EditorGUILayout.LabelField(assetPath, EditorStyles.wordWrappedLabel);
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.Info);
            if (archive == null) return;
            EditorGUILayout.LabelField("Entries", archive.Entries.Count.ToString());
            EditorGUILayout.LabelField("Entry size", archive.RecordSize + " bytes");
            EditorGUILayout.LabelField("Archive size", archive.ArchiveSize + " bytes");
            if (GUILayout.Button("Copy complete manifest")) EditorGUIUtility.systemCopyBuffer = summary;
            if (archive.Entries.Count > 0)
            {
                index = Mathf.Clamp(EditorGUILayout.IntField("Entry index (zero-based)", index), 0, archive.Entries.Count - 1);
                EditorGUILayout.LabelField(archive.Entries[index].ToString(), EditorStyles.wordWrappedLabel);
                if (GUILayout.Button("Validate entry and inspect RenderWare")) ValidateEntry();
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(validationReport)))
                    if (GUILayout.Button("Copy validation / RenderWare report")) EditorGUIUtility.systemCopyBuffer = validationReport;
            }
            scroll = EditorGUILayout.BeginScrollView(scroll);
            // Render only a bounded preview to avoid overloading IMGUI with huge tables.
            string preview = validationReport.Length > 0 ? validationReport : archive.Describe(100);
            if (preview.Length > 16000) preview = preview.Substring(0, 16000) + "\n[Preview capped; copy validation report for full bounded output.]";
            EditorGUILayout.SelectableLabel(preview, EditorStyles.wordWrappedLabel,
                GUILayout.MinHeight(Mathf.Max(100, EditorStyles.wordWrappedLabel.CalcHeight(new GUIContent(preview), Mathf.Max(100, position.width - 35)))));
            EditorGUILayout.EndScrollView();
        }

        static string FullPath(string path) =>
            Path.Combine(Directory.GetParent(Application.dataPath).FullName, path);

        void LoadSelection()
        {
            archive = null;
            summary = "";
            validationReport = "";
            status = "";
            assetPath = AssetDatabase.GetAssetPath(Selection.activeObject) ?? "";
            index = 0;
            if (!assetPath.StartsWith("Assets/", StringComparison.Ordinal) ||
                !string.Equals(Path.GetExtension(assetPath), ".fpk", StringComparison.OrdinalIgnoreCase))
            {
                status = "Select one .fpk file under Assets.";
                return;
            }
            try
            {
                archive = FpkArchive.ReadFile(FullPath(assetPath));
                summary = assetPath + "\n" + archive.Describe(int.MaxValue);
                status = "Manifest read successfully. Payloads not validated.";
                Debug.Log("[ZFC FPK] " + assetPath + "\n" + archive.Describe(100));
            }
            catch (Exception ex) { status = "Read failed: " + ex.Message; Debug.LogWarning("[ZFC FPK] " + status); }
            Repaint();
        }

        void ValidateEntry()
        {
            try
            {
                byte[] payload;
                using (var input = File.OpenRead(FullPath(assetPath)))
                    payload = FpkArchive.ReadEntry(input, index);
                int count = Math.Min(16, payload.Length);
                status = "Entry " + index + " produced " + payload.Length +
                    " bytes. First bytes: " + (count == 0 ? "(empty)" : BitConverter.ToString(payload, 0, count));
                Debug.Log("[ZFC FPK] " + assetPath + ": " + status);
                string name = archive.Entries[index].Name;
                validationReport = assetPath + "\n" + name + "\n" + status + "\n";
                if (RenderWareProbe.Supports(name))
                {
                    try
                    {
                        string rw = RenderWareProbe.Inspect(payload, name);
                        validationReport += "\n" + rw;
                        Debug.Log("[ZFC RW]\n" + rw);
                    }
                    catch (InvalidDataException ex)
                    {
                        validationReport += "\nRenderWare structure not validated: " + ex.Message;
                        Debug.LogWarning("[ZFC RW] " + name + ": " + ex.Message);
                    }
                }
            }
            catch (Exception ex) { status = "Entry validation failed: " + ex.Message; validationReport = assetPath + "\n" + status; Debug.LogWarning("[ZFC FPK] " + status); }
            Repaint();
        }
    }
}
