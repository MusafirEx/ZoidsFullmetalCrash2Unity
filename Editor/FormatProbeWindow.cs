using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    public sealed class FormatProbeWindow : EditorWindow
    {
        const int MaxFiles = 250;
        static readonly HashSet<string> Extensions = new HashSet<string>(
            new[] { ".fpk", ".tmo", ".ssm" }, StringComparer.OrdinalIgnoreCase);
        string report = "";
        bool fullPrefix = true;
        bool allExtensions;
        Vector2 scroll;

        [MenuItem("Tools/Zoids Full Metal Crash/Format Inspector")]
        static void Open() => GetWindow<FormatProbeWindow>("ZFC Format Inspector");

        [MenuItem("Assets/Zoids Full Metal Crash/Inspect selected files or folder", false, 2000)]
        static void ScanMenu()
        {
            var window = GetWindow<FormatProbeWindow>("ZFC Format Inspector");
            window.Scan();
        }

        void OnGUI()
        {
            EditorGUILayout.HelpBox("Select files or folders in the Project window. This tool reads binary metadata only; it does not decode or create models.", MessageType.Info);
            fullPrefix = EditorGUILayout.ToggleLeft("Scan first 1 MiB per file (otherwise 256 KiB)", fullPrefix);
            allExtensions = EditorGUILayout.ToggleLeft("Include other file extensions", allExtensions);
            if (GUILayout.Button("Inspect current selection")) Scan();
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(report)))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Copy report")) EditorGUIUtility.systemCopyBuffer = report;
                    if (GUILayout.Button("Save report..."))
                    {
                        string path = EditorUtility.SaveFilePanel("Save diagnostic report", "", "ZFC-format-report", "txt");
                        if (!string.IsNullOrEmpty(path))
                        {
                            try { File.WriteAllText(path, report, Encoding.UTF8); }
                            catch (Exception ex) { EditorUtility.DisplayDialog("Save failed", ex.Message, "OK"); }
                        }
                    }
                }
            }
            string preview = report.Length > 16000 ? report.Substring(0, 16000) + "\n\n[Preview truncated; copy or save the complete report.]" : report;
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.SelectableLabel(preview, EditorStyles.wordWrappedLabel,
                GUILayout.MinHeight(Mathf.Max(100, EditorStyles.wordWrappedLabel.CalcHeight(new GUIContent(preview), Mathf.Max(100, position.width - 35)))));
            EditorGUILayout.EndScrollView();
        }

        void Scan()
        {
            var selected = Selection.objects.Select(AssetDatabase.GetAssetPath)
                .Where(p => !string.IsNullOrEmpty(p) && (p == "Assets" || p.StartsWith("Assets/", StringComparison.Ordinal)))
                .Distinct(StringComparer.Ordinal).ToArray();
            if (selected.Length == 0)
            {
                report = "Select a file or folder in Assets first.";
                Debug.Log("[ZFC Probe] " + report);
                return;
            }
            var paths = new SortedSet<string>(StringComparer.Ordinal);
            var directories = selected.Where(AssetDatabase.IsValidFolder).ToArray();
            foreach (string path in selected.Where(p => !AssetDatabase.IsValidFolder(p)))
                paths.Add(path);
            if (directories.Length > 0)
                foreach (string path in AssetDatabase.GetAllAssetPaths())
                    if (directories.Any(d => path.StartsWith(d + "/", StringComparison.Ordinal)) &&
                        !AssetDatabase.IsValidFolder(path))
                        paths.Add(path);

            string root = Directory.GetParent(Application.dataPath).FullName;
            var candidates = paths.Where(p => allExtensions || Extensions.Contains(Path.GetExtension(p)))
                .Where(p => File.Exists(Path.Combine(root, p))).ToArray();
            int limit = Math.Min(candidates.Length, MaxFiles);
            var sb = new StringBuilder("ZFC binary format probe and FPK manifests\n");
            sb.AppendLine("Selected: " + string.Join(", ", selected));
            sb.AppendLine("Files: " + candidates.Length + "; maximum scanned: " + limit);
            bool cancelled = false;
            int scanned = 0;
            int failed = 0;
            try
            {
                for (int i = 0; i < limit; i++)
                {
                    string path = candidates[i];
                    if (EditorUtility.DisplayCancelableProgressBar("ZFC format probe", path, (float)i / limit))
                    { cancelled = true; break; }
                    string entry;
                    try
                    {
                        string fullPath = Path.Combine(root, path);
                        entry = FormatProbe.InspectFile(fullPath, path, fullPrefix ? FormatProbe.MaxBytes : 262144);
                        if (string.Equals(Path.GetExtension(path), ".fpk", StringComparison.OrdinalIgnoreCase))
                        {
                            try { entry += FpkArchive.ReadFile(fullPath).Describe(100); }
                            catch (InvalidDataException ex) { entry += "FPK manifest rejected: " + ex.Message + "\n"; }
                        }
                    }
                    catch (Exception ex) { failed++; entry = path + "\nRead failed: " + ex.Message; }
                    sb.AppendLine(entry).AppendLine();
                    scanned++;
                    // Bounded console output for remote MCP inspection. Full results stay in the window.
                    if (i < 40) Debug.Log("[ZFC Probe]\n" + entry);
                }
            }
            finally { EditorUtility.ClearProgressBar(); }

            sb.AppendLine("Attempted: " + scanned + "; read errors: " + failed +
                "; cancelled: " + cancelled + "; file limit exceeded: " + (candidates.Length > MaxFiles));
            if (scanned > 40) sb.AppendLine("Console includes first 40 entries only. Copy or save report for all results.");
            report = sb.ToString();
            Debug.Log("[ZFC Probe] Complete: " + scanned + " attempted; " + failed +
                " error(s). " + (cancelled ? "Cancelled. " : "") + "See Format Inspector for full report.");
            Repaint();
        }
    }
}
