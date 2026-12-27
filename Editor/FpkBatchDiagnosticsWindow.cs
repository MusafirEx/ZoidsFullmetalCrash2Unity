using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    // Diagnostics only: no AssetDatabase import/refresh, no extracted files, no Unity model or texture objects.
    public sealed class FpkBatchDiagnosticsWindow : EditorWindow
    {
        const int MaxFiles = 512, MaxPayloads = 4096, MaxConsoleFiles = 120;
        const long MaxDecodedBytes = 512L * 1024 * 1024;
        const int MaxDetails = 2 * 1024 * 1024;
        string report = "";
        bool checkPayloads = true;
        Vector2 scroll;

        sealed class ScanState
        {
            public int Payloads, PayloadFailures, Skipped, Geometries, GeometryFailures, SkinFallbacks, Resolved, StripBudgetMatches, SplitFooterMatches, NormalRecoveries, CountRecoveries, ContextualLayouts;
            public long Bytes;
            public bool Cancelled, DetailsCapped;
            public readonly StringBuilder Details = new StringBuilder();
            public readonly SortedDictionary<string, int> Statuses = new SortedDictionary<string, int>(StringComparer.Ordinal);

            public void Detail(string message)
            {
                if (Details.Length + message.Length + 2 <= MaxDetails) Details.AppendLine(message);
                else DetailsCapped = true;
            }

            public void Status(string status)
            {
                Statuses.TryGetValue(status, out int count);
                Statuses[status] = count + 1;
            }
        }

        [MenuItem("Tools/Zoids Full Metal Crash/Batch FPK Diagnostics")]
        static void Open() => GetWindow<FpkBatchDiagnosticsWindow>("ZFC Batch Diagnostics");

        [MenuItem("Assets/Zoids Full Metal Crash/Batch FPK Diagnostics", false, 2001)]
        static void OpenSelection() => Open();

        void OnGUI()
        {
            EditorGUILayout.HelpBox("Select folders or FPK files in the Project window. Scan recursively, compare the last imported asset with its current settings, and optionally validate supported payloads in memory. No source or import settings are changed.", MessageType.Info);
            checkPayloads = EditorGUILayout.ToggleLeft("Validate DFF / TXD / ANM payloads (read-only)", checkPayloads);
            if (GUILayout.Button("Scan current selection")) Scan();
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(report)))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Copy report")) EditorGUIUtility.systemCopyBuffer = report;
                if (GUILayout.Button("Save report..."))
                {
                    string path = EditorUtility.SaveFilePanel("Save batch diagnostic report", "", "ZFC-fpk-batch-report", "txt");
                    if (!string.IsNullOrEmpty(path))
                    {
                        try { File.WriteAllText(path, report, Encoding.UTF8); }
                        catch (Exception ex) { EditorUtility.DisplayDialog("Save failed", ex.Message, "OK"); }
                    }
                }
            }
            string preview = report.Length > 24000 ? report.Substring(0, 24000) + "\n\n[Preview capped; copy or save complete report.]" : report;
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.SelectableLabel(preview, EditorStyles.wordWrappedLabel,
                GUILayout.MinHeight(Mathf.Max(100, EditorStyles.wordWrappedLabel.CalcHeight(new GUIContent(preview), Mathf.Max(100, position.width - 35)))));
            EditorGUILayout.EndScrollView();
        }

        static string Short(string value, int maximum = 500)
        {
            value = (value ?? "").Replace('\r', ' ').Replace('\n', ' ');
            return value.Length > maximum ? value.Substring(0, maximum) + "..." : value;
        }

        static string ReportFailure(string reportText)
        {
            if (string.IsNullOrEmpty(reportText)) return "";
            const string prefix = "Import not completed: ";
            foreach (string line in reportText.Split('\n'))
                if (line.StartsWith(prefix, StringComparison.Ordinal)) return Short(line.Substring(prefix.Length));
            return "";
        }

        // Old imports are not recomputed by this diagnostic. Keep actual main-asset state separate from source checks.
        internal static string Classify(bool isModel, bool hasImporter, bool manifestOnly, bool authorized,
            int models, int textures, int selectedModels, int selectedTextures, string configurationError, string failure, bool previousSuccess)
        {
            if (isModel) return "Model present";
            if (!hasImporter) return "No FPK importer";
            if (manifestOnly) return "Manifest only";
            if (!authorized) return "Permission not confirmed";
            if (!string.IsNullOrEmpty(configurationError)) return "Entry selection invalid";
            if (models == 0 && textures == 0) return "No non-empty DFF/TXD";
            if (selectedModels == 0 && selectedTextures == 0) return "No supported entries selected";
            if (!string.IsNullOrEmpty(failure)) return "Import failed";
            if (selectedModels == 0 && selectedTextures > 0)
                return previousSuccess ? "Texture-only import" : "Texture-only selected (not verified)";
            return "Model absent / result unknown";
        }

        string InspectArchive(string path, ScanState state, int fileIndex, int fileCount, out string status)
        {
            status = "Archive or diagnostic read failed";
            var importer = AssetImporter.GetAtPath(path) as FpkAssetImporter;
            Type mainType = AssetDatabase.GetMainAssetTypeAtPath(path);
            TextAsset lastResult = null;
            if (importer != null)
            {
                if (mainType == typeof(TextAsset)) lastResult = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                else if (mainType == typeof(GameObject))
                    lastResult = AssetDatabase.LoadAllAssetRepresentationsAtPath(path).OfType<TextAsset>()
                        .FirstOrDefault(x=>x.name.EndsWith("_ImportReport",StringComparison.Ordinal));
            }
            string oldReport = lastResult != null ? lastResult.text : "";
            string failure = ReportFailure(oldReport);
            bool partial = oldReport.IndexOf("\nImport partially succeeded.", StringComparison.Ordinal) >= 0;
            string recoveryLine=oldReport.Split('\n').FirstOrDefault(x=>x.StartsWith("Recovery warnings: ",StringComparison.Ordinal));
            bool recovered=recoveryLine!=null && recoveryLine.Trim()!="Recovery warnings: 0";
            bool oldSuccess = oldReport.IndexOf("\nImport succeeded.", StringComparison.Ordinal) >= 0;
            using (var stream = File.OpenRead(path))
            {
                var archive = FpkArchive.Read(stream);
                int dff = 0, txd = 0, anm = 0, other = 0, empty = 0, compressed = 0;
                foreach (var entry in archive.Entries)
                {
                    if (entry.IsCompressed) compressed++;
                    if (entry.UnpackedSize == 0) { empty++; continue; }
                    if (FpkAssetImporter.IsCandidate(entry, ".dff")) dff++;
                    else if (FpkAssetImporter.IsCandidate(entry, ".txd")) txd++;
                    else if (FpkAssetImporter.IsCandidate(entry, ".anm")) anm++;
                    else other++;
                }
                int chosenDff = 0, chosenTxd = 0;
                string configurationError = "";
                if (importer != null)
                {
                    try
                    {
                        if (importer.mode != FpkImportMode.ManifestOnly && importer.mode != FpkImportMode.SelectedEntries &&
                            importer.mode != FpkImportMode.AllSupportedEntries) throw new InvalidDataException("Unknown import mode.");
                        chosenDff = FpkAssetImporter.SelectEntries(archive, ".dff", importer.dffEntry, importer.mode).Count;
                        chosenTxd = FpkAssetImporter.SelectEntries(archive, ".txd", importer.txdEntry, importer.mode).Count;
                    }
                    catch (InvalidDataException ex) { configurationError = Short(ex.Message); }
                }
                status = Classify(mainType == typeof(GameObject), importer != null,
                    importer != null && importer.mode == FpkImportMode.ManifestOnly, importer != null && importer.authorized,
                    dff, txd, chosenDff, chosenTxd, configurationError, failure, oldSuccess);
                if (mainType == typeof(GameObject) && partial) status = "Partial model present";
                else if (mainType == typeof(GameObject) && recovered) status = "Recovered model present";
                var line = new StringBuilder(path).Append(" | ").Append(status)
                    .Append(" | main=").Append(mainType == null ? "(none)" : mainType.Name)
                    .Append(" | entries=").Append(archive.Entries.Count).Append(", DFF=").Append(dff)
                    .Append(", TXD=").Append(txd).Append(", ANM=").Append(anm).Append(", other=").Append(other)
                    .Append(", empty=").Append(empty).Append(", compressed=").Append(compressed);
                if (importer != null)
                    line.Append(" | mode=").Append(importer.mode).Append(", permission=").Append(importer.authorized)
                        .Append(", skin=").Append(importer.experimentalSkinning).Append(", GX mode=").Append(importer.gxAmbiguityMode)
                        .Append(", recover normals=").Append(importer.recoverInvalidNormals).Append(", recover counts=").Append(importer.recoverTriangleCounts).Append(", keep valid DFF=").Append(importer.keepValidModelEntries).Append(", selected DFF/TXD=").Append(chosenDff).Append('/').Append(chosenTxd)
                        .Append(", texture sources=").Append(importer.externalTextureArchiveGuids?.Length??0)
                        .Append(", endpoint order confirmed=").Append(importer.confirmEndpointHAnimOrder);
                if(recovered) line.Append(" | ").Append(Short(recoveryLine));
                if (partial)
                {
                    string skippedLine = oldReport.Split('\n').FirstOrDefault(x=>x.StartsWith("DFF entries skipped: ",StringComparison.Ordinal));
                    if (skippedLine != null) line.Append(" | ").Append(Short(skippedLine));
                }
                if (configurationError.Length > 0) line.Append(" | selection: ").Append(configurationError);
                if (failure.Length > 0) line.Append(" | previous report: ").Append(failure);
                if (!checkPayloads) return line.ToString();
                int before = state.Payloads, failures = state.PayloadFailures, skipped = state.Skipped;
                int geometry = state.Geometries, geometryFailures = state.GeometryFailures, skinFallbacks = state.SkinFallbacks, resolved = state.Resolved, stripBudgets = state.StripBudgetMatches, splitFooters = state.SplitFooterMatches, normalRecoveries = state.NormalRecoveries, countRecoveries = state.CountRecoveries, contextual = state.ContextualLayouts;
                string firstIssue = "";
                for (int i = 0; i < archive.Entries.Count; i++)
                {
                    if (state.Cancelled) break;
                    var entry = archive.Entries[i];
                    if (entry.UnpackedSize == 0 || !RenderWareProbe.Supports(entry.Name)) continue;
                    if (state.Payloads >= MaxPayloads || entry.UnpackedSize > FpkArchive.MaxDecodedBytes ||
                        state.Bytes + entry.UnpackedSize > MaxDecodedBytes)
                    {
                        state.Skipped++;
                        continue;
                    }
                    if (EditorUtility.DisplayCancelableProgressBar("ZFC batch diagnostics", path + " [" + i + "]",
                        (fileIndex + (float)i / Math.Max(1, archive.Entries.Count)) / fileCount))
                    { state.Cancelled = true; break; }
                    state.Payloads++;
                    state.Bytes += entry.UnpackedSize;
                    string subject = path + " [" + i + "] " + Short(entry.Name, 160);
                    try
                    {
                        byte[] data = FpkArchive.ReadEntry(stream, i);
                        string ext = Path.GetExtension(entry.Name).ToLowerInvariant();
                        if (ext == ".dff")
                        {
                            var audit = GameCubeMeshDecoder.AuditGeometryLayouts(data,true,4096,
                                importer!=null?importer.gxAmbiguityMode:GxAmbiguityMode.Strict,
                                importer!=null&&importer.recoverInvalidNormals,importer!=null&&importer.recoverTriangleCounts);
                            state.Geometries += audit.Checked;
                            state.GeometryFailures += audit.Failed;
                            state.SkinFallbacks += audit.SkinFallbacks;
                            state.Resolved += audit.EvidenceResolved;
                            state.StripBudgetMatches += audit.StripBudgetMatches;
                            state.SplitFooterMatches += audit.SplitFooterMatches;
                            state.NormalRecoveries += audit.NormalRecoveries;
                            state.CountRecoveries += audit.CountRecoveries;
                            state.ContextualLayouts += audit.ContextualLayouts;
                            if (audit.Failed > 0) state.PayloadFailures++;
                            state.Detail(subject + ": geometry checked=" + audit.Checked + "/" + audit.Declared +
                                ", valid=" + audit.Valid + ", failed=" + audit.Failed + ", skin layout fallbacks=" + audit.SkinFallbacks +
                                ", evidence-resolved=" + audit.EvidenceResolved + ", strip budgets=" + audit.StripBudgetMatches + ", split footers=" + audit.SplitFooterMatches + ", normal recovery=" + audit.NormalRecoveries + ", count recovery=" + audit.CountRecoveries + ", contextual=" + audit.ContextualLayouts + ", capped=" + audit.Truncated);
                            foreach (string issue in audit.Issues) state.Detail("  " + Short(issue, 1000));
                            if (audit.Issues.Count > 0 && firstIssue.Length == 0) firstIssue = Short(audit.Issues[0], 250);
                        }
                        else if (ext == ".txd")
                        {
                            state.Detail(subject + ": " + CheckTextures(data));
                        }
                        else
                        {
                            var reader = new RwImportReader(data);
                            var root = reader.Root(0x1B);
                            state.Detail(subject + ": " + Short(GameCubeNativeMetadata.Animation(data, root.Start, root.Size), 900));
                        }
                    }
                    catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is OverflowException || ex is ArgumentException)
                    {
                        state.PayloadFailures++;
                        string reason = Short(ex.Message);
                        state.Detail(subject + ": validation failed: " + reason);
                        if (firstIssue.Length == 0) firstIssue = reason;
                    }
                }
                line.Append(" | checked payloads=").Append(state.Payloads - before)
                    .Append(", failed=").Append(state.PayloadFailures - failures)
                    .Append(", skipped=").Append(state.Skipped - skipped)
                    .Append(", geometries=").Append(state.Geometries - geometry)
                    .Append(", geometry failures=").Append(state.GeometryFailures - geometryFailures)
                    .Append(", skin layout fallbacks=").Append(state.SkinFallbacks - skinFallbacks)
                    .Append(", evidence-resolved=").Append(state.Resolved - resolved)
                    .Append(", strip budgets=").Append(state.StripBudgetMatches - stripBudgets)
                    .Append(", split footers=").Append(state.SplitFooterMatches - splitFooters)
                    .Append(", normal recovery=").Append(state.NormalRecoveries-normalRecoveries)
                    .Append(", count recovery=").Append(state.CountRecoveries-countRecoveries)
                    .Append(", contextual=").Append(state.ContextualLayouts-contextual);
                if (firstIssue.Length > 0) line.Append(" | check: ").Append(firstIssue);
                return line.ToString();
            }
        }

        // Validate texture metadata, decoder format support and budgets without allocating pixels.
        static string CheckTextures(byte[] data)
        {
            var r = new RwImportReader(data);
            var root = r.Root(0x16);
            var header = r.First(root, 1);
            r.Need(header.Start, 4, header.End);
            int declared = data[header.Start] | (data[header.Start + 1] << 8);
            int count = 0;
            long pixels = 0;
            var formats = new SortedSet<int>();
            foreach (var child in r.Children(root))
            {
                if (child.Type != 0x15) continue;
                var chunk = r.First(child, 1);
                int p = chunk.Start;
                string metadata = GameCubeNativeMetadata.Texture(data, p, chunk.Size, chunk.Stamp);
                int format = data[p + 98], depth = data[p + 96], palette = unchecked((sbyte)data[p + 99]);
                formats.Add(format);
                bool indexed = format == 8 || format == 9, direct = format == 4 || format == 5;
                if (!indexed && !direct) throw new InvalidDataException("Unsupported texture format " + format + " (native index " + count + ").");
                if (direct && (depth != 16 || palette != -1)) throw new InvalidDataException("Inconsistent direct texture fields at native index " + count + ".");
                if (indexed && palette != 1 && palette != 2) throw new InvalidDataException("Unsupported palette type " + palette + " at native index " + count + ".");
                if (!metadata.EndsWith("match=True", StringComparison.Ordinal)) throw new InvalidDataException("Tiled mip byte budget mismatch at native index " + count + ".");
                int width = r.U16(p + 92, chunk.End), height = r.U16(p + 94, chunk.End);
                pixels += (long)width * height;
                if (width > 4096 || height > 4096 || pixels > 16777216)
                    throw new InvalidDataException("Texture decode pixel limit exceeded.");
                count++;
            }
            if (count != declared) throw new InvalidDataException("Texture dictionary count mismatch.");
            return "Texture headers and mip budgets valid: " + count + "; GX format IDs=" + string.Join(",", formats) + "; base pixels=" + pixels;
        }

        void Scan()
        {
            var selected = Selection.objects.Select(AssetDatabase.GetAssetPath)
                .Where(p => !string.IsNullOrEmpty(p) && (p == "Assets" || p.StartsWith("Assets/", StringComparison.Ordinal)))
                .Distinct(StringComparer.Ordinal).ToArray();
            if (selected.Length == 0) { report = "Select an FPK file or folder under Assets first."; return; }
            var directories = selected.Where(AssetDatabase.IsValidFolder).ToArray();
            var paths = new SortedSet<string>(selected.Where(p => !AssetDatabase.IsValidFolder(p)), StringComparer.Ordinal);
            foreach (string path in AssetDatabase.GetAllAssetPaths())
                if (directories.Any(d => path.StartsWith(d + "/", StringComparison.Ordinal))) paths.Add(path);
            var candidates = paths.Where(p => string.Equals(Path.GetExtension(p), ".fpk", StringComparison.OrdinalIgnoreCase) && File.Exists(p)).ToArray();
            int limit = Math.Min(candidates.Length, MaxFiles), scanned = 0;
            var state = new ScanState();
            var summaries = new StringBuilder();
            try
            {
                for (int i = 0; i < limit; i++)
                {
                    string path = candidates[i];
                    if (EditorUtility.DisplayCancelableProgressBar("ZFC batch diagnostics", path, (float)i / limit))
                    { state.Cancelled = true; break; }
                    string summary;
                    try { summary = InspectArchive(path, state, i, limit, out string status); state.Status(status); }
                    catch (Exception ex)
                    {
                        state.Status("Archive or diagnostic read failed");
                        summary = path + " | Archive or diagnostic read failed: " + Short(ex.Message);
                    }
                    summaries.AppendLine(summary);
                    if (i < MaxConsoleFiles) Debug.Log("[ZFC Batch] " + summary);
                    scanned++;
                    if (state.Cancelled) break;
                }
            }
            finally { EditorUtility.ClearProgressBar(); }

            var header = new StringBuilder("ZFC FPK batch diagnostics\n")
                .AppendLine("Selected: " + string.Join(", ", selected))
                .AppendLine("Archives found=" + candidates.Length + ", scanned=" + scanned + ", cancelled=" + state.Cancelled +
                    ", file limit exceeded=" + (candidates.Length > MaxFiles))
                .AppendLine("Import status (last main asset / current settings; does not prove visual correctness):");
            foreach (var status in state.Statuses) header.AppendLine("  " + status.Key + ": " + status.Value);
            if (checkPayloads)
                header.AppendLine("Read-only checks: payloads attempted=" + state.Payloads + ", failed=" + state.PayloadFailures +
                    ", budget-skipped=" + state.Skipped + ", bytes budget used=" + state.Bytes + ", geometries checked=" + state.Geometries +
                    ", geometry failures=" + state.GeometryFailures + ", skin layout fallbacks=" + state.SkinFallbacks +
                    ", GX ambiguities resolved=" + state.Resolved + ", strip triangle budgets=" + state.StripBudgetMatches + ", split-skin footers=" + state.SplitFooterMatches +
                    ", normal recoveries=" + state.NormalRecoveries + ", count recoveries=" + state.CountRecoveries +
                    ", contextual layouts=" + state.ContextualLayouts)
                    .AppendLine("DFF checks are per-geometry, not a full clump, HAnim hierarchy or renderer-binding audit. TXD checks are header/mip budgets, not pixel rendering. ANM is metadata only.");
            if (scanned > MaxConsoleFiles) header.AppendLine("Console limited to first " + MaxConsoleFiles + " archives. Copy/save all summaries.");
            if (state.DetailsCapped) header.AppendLine("Payload detail text capped; summary counts are retained.");
            report = header.ToString() + "\nARCHIVE SUMMARIES\n" + summaries + "\nPAYLOAD DETAILS\n" + state.Details;
            Debug.Log("[ZFC Batch] " + header.ToString());
            Repaint();
        }
    }
}
