using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    public enum FpkImportMode { ManifestOnly, SelectedEntries, AllSupportedEntries }

    // The source archive is never rewritten. Import artifacts live in Unity's Library cache.
    [ScriptedImporter(4, "fpk")]
    public sealed class FpkAssetImporter : ScriptedImporter
    {
        public FpkImportMode mode = FpkImportMode.AllSupportedEntries;
        // Permission must be explicitly confirmed per asset or via a project-owned Preset.
        public bool authorized;
        [Tooltip("-2: automatic only if there is exactly one candidate; -1: none; otherwise an archive entry index.")]
        public int dffEntry = -2;
        [Tooltip("-2: automatic only if there is exactly one candidate; -1: none; otherwise an archive entry index.")]
        public int txdEntry = -2;
        [Tooltip("Uniform source-unit conversion. Scales vertices, frame translations and inverse bind translations together.")]
        [Min(0.000001f)] public float modelScale = 1f;
        public bool mirrorX = true;
        public bool shareIdenticalMaterials = true;
        public string externalTextureFolder = "";
        public string externalTextureVariant = "0000";
        [Tooltip("Explicitly collected texture-only FPK source GUIDs. Shared textures are referenced, never copied.")]
        public string[] externalTextureArchiveGuids = Array.Empty<string>();
        [Tooltip("Import validated two-endpoint ANM pairs only after confirming first-record order corresponds to HAnim node index order.")]
        public bool confirmEndpointHAnimOrder;
        public bool loopEndpointAnimations;
        [Tooltip("In All Supported Entries mode with multiple DFFs, keep completely decoded model entries when another DFF has a data/format error. Strict when disabled.")]
        public bool keepValidModelEntries = true;
        [Tooltip("Contextual mode uses independently validated rigid sibling geometries with the identical layout. Explicit preferences require visual review.")]
        public GxAmbiguityMode gxAmbiguityMode = GxAmbiguityMode.ConsistentSiblingEvidence;
        [Tooltip("Recalculate a geometry's normals if its otherwise validated normal attribute contains non-finite values.")]
        public bool recoverInvalidNormals = true;
        [Tooltip("Keep only fully bounded, decoded strip triangles if the declared triangle total is slightly larger (up to 5%); report the mismatch.")]
        public bool recoverTriangleCounts = true;
        [Tooltip("Experimental native Skin/HAnim binding. Unverified layouts remain static.")]
        public bool experimentalSkinning;

        internal const int MaxSelectedEntries = 128;
        internal const int MaxTextureProviders = 128;
        const long MaxInputBytes = 128L * 1024 * 1024;

        internal static bool IsCandidate(FpkArchive.Entry entry, string extension) =>
            entry.UnpackedSize > 0 && string.Equals(Path.GetExtension(entry.Name), extension, StringComparison.OrdinalIgnoreCase);

        static List<int> Candidates(FpkArchive archive, string extension)
        {
            var result = new List<int>();
            for (int i = 0; i < archive.Entries.Count; i++)
                if (IsCandidate(archive.Entries[i], extension)) result.Add(i);
            return result;
        }

        public static List<int> SelectEntries(FpkArchive archive, string extension, int requested, FpkImportMode mode)
        {
            var candidates = Candidates(archive, extension);
            if (mode == FpkImportMode.ManifestOnly) return new List<int>();
            if (mode == FpkImportMode.AllSupportedEntries) return candidates;
            if (requested == -1) return new List<int>();
            if (requested == -2)
            {
                if (candidates.Count > 1) throw new InvalidDataException("Multiple " + extension + " entries; select one explicitly or choose All Supported Entries.");
                return candidates;
            }
            if (!candidates.Contains(requested))
                throw new InvalidDataException("Selected " + extension + " entry is missing, empty or has the wrong extension.");
            return new List<int> { requested };
        }

        sealed class TextureRef
        {
            public Texture2D Object;
            public string Id;
            public bool External;
        }

        sealed class Stage
        {
            public readonly List<KeyValuePair<string, Object>> Objects = new List<KeyValuePair<string, Object>>();
            readonly HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            public GameObject Root;
            public int SkinnedAtomics, SkinFallbacks, AlternativeSkins;
            public readonly List<string> SkinDiagnostics = new List<string>();
            public readonly List<string> SkippedModels = new List<string>();
            public int ImportedModels, RecoveryWarnings, AnimationCount, AnimationSkipped, AnimationTracks;
            public readonly List<string> AnimationNotes = new List<string>();
            public readonly List<string> RecoveryNotes = new List<string>();

            public void Add(string id, Object obj)
            {
                if (!ids.Add(id))
                {
                    Object.DestroyImmediate(obj);
                    throw new InvalidDataException("Conflicting import identifier: " + id);
                }
                Objects.Add(new KeyValuePair<string, Object>(id, obj));
            }

            public void Destroy()
            {
                if (Root != null) Object.DestroyImmediate(Root);
                for (int i = Objects.Count - 1; i >= 0; i--)
                    if (Objects[i].Value != null) Object.DestroyImmediate(Objects[i].Value);
                Objects.Clear();
                Root = null;
            }
        }

        static string Stem(string entry)
        {
            string s = entry.Replace('\\', '/');
            return s.Substring(0, s.Length - Path.GetExtension(s).Length);
        }

        static TextureRef ResolveTexture(string name, int modelEntry, FpkArchive archive,
            Dictionary<int, Dictionary<string, TextureRef>> dictionaries, out bool ambiguous)
        {
            ambiguous=false;
            if (string.IsNullOrEmpty(name)) return null;
            // Prefer a dictionary with exactly matching archive path/stem, not merely a filename.
            TextureRef preferred = null;
            int preferredCount = 0;
            foreach (var pair in dictionaries)
                if (string.Equals(Stem(archive.Entries[modelEntry].Name), Stem(archive.Entries[pair.Key].Name), StringComparison.OrdinalIgnoreCase)
                    && pair.Value.TryGetValue(name, out var found))
                { preferred = found; preferredCount++; }
            if (preferredCount == 1) return preferred;
            if (preferredCount > 1) { ambiguous=true; return null; }
            // A globally unique name is safe; duplicate names across dictionaries are ambiguous.
            TextureRef unique = null;
            int count = 0;
            foreach (var pair in dictionaries)
                if (pair.Value.TryGetValue(name, out var found)) { unique = found; count++; }
            ambiguous=count>1;
            return count == 1 ? unique : null;
        }

        internal static bool IsTextureProvider(FpkArchive archive) =>
            Candidates(archive,".dff").Count==0 && Candidates(archive,".txd").Count>0;

        // Collection runs only from the Inspector; the import uses the fixed GUID list.
        internal static string[] CollectTextureProviders(string root,string variant,out string diagnostic)
        {
            if(string.IsNullOrWhiteSpace(root)||!AssetDatabase.IsValidFolder(root) ||
                !(root=="Assets"||root.StartsWith("Assets/",StringComparison.Ordinal)))
                throw new InvalidDataException("Choose an existing folder under Assets.");
            var found=AssetDatabase.FindAssets("",new[]{root}).Distinct(StringComparer.Ordinal).ToArray();
            var paths=found.Select(g=>(guid:g,path:AssetDatabase.GUIDToAssetPath(g)))
                .Where(x=>string.Equals(Path.GetExtension(x.path),".fpk",StringComparison.OrdinalIgnoreCase) &&
                    (string.IsNullOrWhiteSpace(variant)||string.Equals(Path.GetFileNameWithoutExtension(x.path),variant.Trim(),StringComparison.OrdinalIgnoreCase)))
                .OrderBy(x=>x.path,StringComparer.Ordinal).ToArray();
            if(paths.Length>512) throw new InvalidDataException("More than 512 candidate archives. Narrow the provider folder or filename filter.");
            var accepted=new List<string>();
            int rejected=0,permissionPending=0;
            foreach(var item in paths)
            {
                try
                {
                    if(!IsTextureProvider(FpkArchive.ReadFile(item.path))) { rejected++; continue; }
                    if(accepted.Count>=MaxTextureProviders) throw new InvalidOperationException("Too many texture providers. Narrow the variant filter.");
                    accepted.Add(item.guid);
                    var importer=AssetImporter.GetAtPath(item.path) as FpkAssetImporter;
                    if(importer==null||!importer.authorized||importer.mode==FpkImportMode.ManifestOnly) permissionPending++;
                }
                catch(InvalidDataException) { rejected++; }
                catch(IOException) { rejected++; }
                catch(UnauthorizedAccessException) { rejected++; }
            }
            diagnostic="Texture-only FPK providers: "+accepted.Count+"; rejected/non-provider: "+rejected+
                "; permission/import mode pending: "+permissionPending+".";
            return accepted.ToArray();
        }

        Dictionary<string,List<TextureRef>> LoadExternalTextures(AssetImportContext ctx,StringBuilder report)
        {
            var result=new Dictionary<string,List<TextureRef>>(StringComparer.OrdinalIgnoreCase);
            var guids=(externalTextureArchiveGuids??Array.Empty<string>()).Where(g=>!string.IsNullOrWhiteSpace(g))
                .Distinct(StringComparer.Ordinal).ToArray();
            if(guids.Length>MaxTextureProviders) throw new InvalidDataException("External texture provider count exceeds "+MaxTextureProviders+".");
            int sourceCount=0,textureCount=0;
            foreach(string guid in guids)
            {
                string path=AssetDatabase.GUIDToAssetPath(guid);
                if(string.IsNullOrEmpty(path)||string.Equals(path,ctx.assetPath,StringComparison.OrdinalIgnoreCase)||
                    !path.StartsWith("Assets/",StringComparison.Ordinal)||!string.Equals(Path.GetExtension(path),".fpk",StringComparison.OrdinalIgnoreCase))
                { report.AppendLine("External texture source skipped: invalid/moved/self GUID "+guid); continue; }
                try
                {
                    // Reject all model-bearing sources before declaring artifact dependencies:
                    // texture-only providers never consume external textures, so no cycles.
                    if(!IsTextureProvider(FpkArchive.ReadFile(path)))
                    { report.AppendLine("External texture source skipped (not texture-only): "+path); continue; }
                    ctx.DependsOnArtifact(path);
                    var provider=AssetImporter.GetAtPath(path) as FpkAssetImporter;
                    if(provider==null||!provider.authorized||provider.mode==FpkImportMode.ManifestOnly)
                    { report.AppendLine("External texture source permission/import pending: "+path); continue; }
                    int available=0;
                    foreach(var texture in AssetDatabase.LoadAllAssetsAtPath(path).OfType<Texture2D>())
                    {
                        if(texture==null||string.IsNullOrEmpty(texture.name)) continue;
                        if(!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(texture,out string actualGuid,out long localId)) continue;
                        if(!string.Equals(actualGuid,guid,StringComparison.OrdinalIgnoreCase)) continue;
                        if(++textureCount>8192) throw new InvalidOperationException("External texture lookup exceeds 8192 sub-assets.");
                        string id="external:"+actualGuid+":"+localId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        if(!result.TryGetValue(texture.name,out var list)) result.Add(texture.name,list=new List<TextureRef>());
                        if(!list.Any(x=>x.Id==id)) list.Add(new TextureRef { Object=texture,Id=id,External=true });
                        available++;
                    }
                    sourceCount++;
                    if(available==0) report.AppendLine("External source has no imported Texture2D sub-assets: "+path);
                }
                catch(InvalidDataException ex) { report.AppendLine("External source rejected: "+path+": "+ex.Message); }
                catch(IOException ex) { report.AppendLine("External source read failed: "+path+": "+ex.Message); }
                catch(UnauthorizedAccessException ex) { report.AppendLine("External source inaccessible: "+path+": "+ex.Message); }
            }
            report.AppendLine("External texture sources loaded: "+sourceCount+" / "+guids.Length+
                "; texture sub-assets: "+textureCount+"; ambiguous names: "+result.Count(x=>x.Value.Count>1)+".");
            return result;
        }

        public static string MaterialKey(Color32 color, string textureId, string requestedName)
        {
            string colorKey = color.r.ToString("X2") + color.g.ToString("X2") + color.b.ToString("X2") + color.a.ToString("X2");
            // Missing texture names stay distinct; do not merge unrelated unresolved materials.
            return colorKey + "|" + (textureId != null ? "resolved:" + textureId :
                "unresolved:" + (requestedName ?? "").ToUpperInvariant());
        }

        static string StableHash(string key)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-", "");
        }

        static int SumAssetCount(Stage stage, Type type) => stage.Objects.Count(x => type.IsInstanceOfType(x.Value));

        static T DecodeEntry<T>(FpkArchive archive, int index, Func<T> decode)
        {
            try { return decode(); }
            catch (Exception ex) when (ex is InvalidDataException || ex is EndOfStreamException || ex is OverflowException)
            {
                throw new InvalidDataException("Entry [" + index + "] " + archive.Entries[index].Name + ": " + ex.Message, ex);
            }
        }

        static string AnimationStem(string entry)
        {
            string s=Stem(entry);
            return s.EndsWith("_gc",StringComparison.OrdinalIgnoreCase)?s.Substring(0,s.Length-3):s;
        }
        void TryAddEndpointAnimation(Stream stream,FpkArchive archive,int entry,GameCubeMeshDecoder.Model model,Transform[] frames,Stage stage)
        {
            string stem=AnimationStem(archive.Entries[entry].Name);
            var matches=Candidates(archive,".anm").Where(i=>string.Equals(AnimationStem(archive.Entries[i].Name),stem,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(matches.Length==0) return;
            try
            {
                if(matches.Length!=1||Candidates(archive,".dff").Count(i=>string.Equals(AnimationStem(archive.Entries[i].Name),stem,StringComparison.OrdinalIgnoreCase))!=1)
                    throw new InvalidDataException("Ambiguous model/animation path match.");
                int anm=matches[0];
                if(archive.Entries[anm].UnpackedSize>RwEndpointAnimation.MaxBytes)
                    throw new InvalidDataException("Animation payload exceeds endpoint budget.");
                var data=DecodeEntry(archive,anm,()=>RwEndpointAnimation.Read(FpkArchive.ReadEntry(stream,anm)));
                if(stage.AnimationTracks+data.Tracks.Length>8192)
                    throw new InvalidDataException("Archive animation track budget exceeded.");
                var clip=RwEndpointAnimation.CreateClip(data,model,frames,stage.Root.transform,modelScale,mirrorX,
                    loopEndpointAnimations,Path.GetFileNameWithoutExtension(archive.Entries[anm].Name.Replace('\\','/')),out int restMatches);
                stage.Add("animation:"+entry+":"+anm,clip);
                stage.AnimationCount++;
                stage.AnimationTracks+=data.Tracks.Length;
                if(stage.AnimationNotes.Count<40) stage.AnimationNotes.Add("ANM ["+anm+"]: "+data.Tracks.Length+
                    " endpoint tracks; initial poses matching rest transforms: "+restMatches+"/"+data.Tracks.Length+
                    ". Track order is explicitly confirmed, not derived from links.");
            }
            catch(Exception ex) when(ex is InvalidDataException||ex is OverflowException||ex is ArgumentException)
            {
                stage.AnimationSkipped++;
                if(stage.AnimationNotes.Count<40) stage.AnimationNotes.Add("ANM for DFF ["+entry+"] skipped: "+ex.Message);
            }
        }

        void Build(Stream stream, FpkArchive archive, List<int> dff, List<int> txd, Stage stage,
            StringBuilder report, string rootName, AssetImportContext ctx)
        {
            if (dff.Count + txd.Count == 0) throw new InvalidDataException("No non-empty supported DFF/TXD entries selected.");
            if (dff.Count + txd.Count > MaxSelectedEntries) throw new InvalidDataException("Too many entries; import a selected pair instead.");
            long inputBytes = 0;
            foreach (int i in dff.Concat(txd))
            {
                inputBytes += archive.Entries[i].UnpackedSize;
                if (inputBytes > MaxInputBytes) throw new InvalidDataException("Selected payloads exceed the 128 MiB aggregate input budget.");
            }

            var dictionaries = new Dictionary<int, Dictionary<string, TextureRef>>();
            long pixels = 0, vertices = 0, skinWork = 0;
            int materialSlotCount = 0, hierarchyObjects = 0;
            bool skin = false;
            var skinNotes = stage.SkinDiagnostics;
            var successNotes = new List<string>();
            var alternativeNotes = new List<string>();
            var layoutNotes = new List<string>();
            int resolvedLayouts = 0, stripBudgetMatches = 0;
            var unresolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (int entry in txd)
            {
                var images = DecodeEntry(archive, entry, () => GameCubeTextureDecoder.Decode(FpkArchive.ReadEntry(stream, entry)));
                var dictionary = new Dictionary<string, TextureRef>(StringComparer.OrdinalIgnoreCase);
                dictionaries.Add(entry, dictionary);
                for (int i = 0; i < images.Count; i++)
                {
                    var image = images[i];
                    pixels += (long)image.Width * image.Height;
                    if (pixels > 16777216) throw new InvalidDataException("Archive texture pixel budget exceeded.");
                    if (dictionary.ContainsKey(image.Name)) throw new InvalidDataException("Duplicate texture name within dictionary: " + image.Name);
                    string id = "texture:" + entry + ":" + i;
                    var texture = image.CreateTexture();
                    stage.Add(id, texture);
                    dictionary.Add(image.Name, new TextureRef { Id = id, Object = texture });
                }
            }

            var externalTextures=dff.Count>0?LoadExternalTextures(ctx,report):new Dictionary<string,List<TextureRef>>(StringComparer.OrdinalIgnoreCase);
            var externalUsed=new HashSet<string>(StringComparer.Ordinal);
            bool isolateModelErrors = mode == FpkImportMode.AllSupportedEntries && dff.Count > 1 && keepValidModelEntries;
            var shared = new Dictionary<string, Material>(StringComparer.Ordinal);
            foreach (int entry in dff)
            {
                GameCubeMeshDecoder.Model model;
                try
                {
                    model = DecodeEntry(archive, entry, () => GameCubeMeshDecoder.Decode(FpkArchive.ReadEntry(stream, entry), experimentalSkinning, gxAmbiguityMode, recoverInvalidNormals, recoverTriangleCounts, readHAnim:confirmEndpointHAnimOrder));
                }
                catch (InvalidDataException ex) when (isolateModelErrors)
                {
                    // The decoder has created no Unity objects yet. Never skip a partially staged model.
                    stage.SkippedModels.Add(ex.Message);
                    continue;
                }
                GameCubeAssetUtilities.ApplyUnitScale(model, modelScale);
                if (stage.Root == null) stage.Root = new GameObject(rootName);
                hierarchyObjects += model.Frames.Count + model.Atomics.Count + 1;
                if (hierarchyObjects > 16384) throw new InvalidDataException("Archive hierarchy object budget exceeded.");
                Transform parent = stage.Root.transform;
                if (dff.Count > 1)
                {
                    var group = new GameObject(Path.GetFileNameWithoutExtension(archive.Entries[entry].Name.Replace('\\', '/')) + "_" + entry);
                    group.transform.SetParent(parent, false);
                    parent = group.transform;
                }

                // Create all frames first because child frames may precede their parents in the file.
                var frames = new Transform[model.Frames.Count];
                for (int i = 0; i < frames.Length; i++)
                {
                    frames[i] = new GameObject(model.Frames[i].Name).transform;
                    frames[i].SetParent(parent, false);
                }
                for (int i = 0; i < frames.Length; i++)
                {
                    var f = model.Frames[i];
                    frames[i].SetParent(f.Parent < 0 ? parent : frames[f.Parent], false);
                    GameCubeAssetUtilities.SetTransform(frames[i], f.Local, mirrorX);
                }

                var meshes = new Mesh[model.Geometries.Count];
                var mats = new Material[meshes.Length][];
                for (int i = 0; i < meshes.Length; i++)
                {
                    var geometry = model.Geometries[i];
                    skin |= geometry.HasSkin;
                    if (!string.IsNullOrEmpty(geometry.LayoutEvidence))
                    {
                        resolvedLayouts++;
                        if (layoutNotes.Count < 40) layoutNotes.Add("DFF " + entry + ", geometry " + i + ": " + geometry.LayoutEvidence);
                    }
                    if (!string.IsNullOrEmpty(geometry.TriangleEvidence))
                    {
                        stripBudgetMatches++;
                        if (layoutNotes.Count < 40) layoutNotes.Add("DFF " + entry + ", geometry " + i + ": " + geometry.TriangleEvidence);
                    }
                    if (geometry.ContextualLayout || geometry.NormalEvidence != null || geometry.CountRecoveryEvidence != null)
                    {
                        stage.RecoveryWarnings++;
                        if (stage.RecoveryNotes.Count < 40)
                            stage.RecoveryNotes.Add("DFF " + entry + ", geometry " + i + ": " +
                                string.Join(" | ",new[]{geometry.ContextualLayout?geometry.LayoutEvidence:null,geometry.NormalEvidence,geometry.CountRecoveryEvidence}.Where(x=>!string.IsNullOrEmpty(x))));
                    }
                    vertices += geometry.Positions.Count;
                    if (vertices > 2000000) throw new InvalidDataException("Archive geometry vertex budget exceeded.");
                    meshes[i] = geometry.CreateMesh(mirrorX);
                    meshes[i].name = dff.Count == 1 ? "Geometry_" + i : "Geometry_" + entry + "_" + i;
                    stage.Add("mesh:" + entry + ":" + i, meshes[i]);
                    mats[i] = new Material[geometry.Materials.Length];
                    materialSlotCount += mats[i].Length;
                    if (materialSlotCount > 16384) throw new InvalidDataException("Archive material slot budget exceeded.");
                    for (int j = 0; j < mats[i].Length; j++)
                    {
                        var info = geometry.Materials[j];
                        var texture = ResolveTexture(info.TextureName, entry, archive, dictionaries,out bool localAmbiguous);
                        if(texture==null&&!localAmbiguous&&!string.IsNullOrEmpty(info.TextureName)&&
                            externalTextures.TryGetValue(info.TextureName,out var providerMatches)&&providerMatches.Count==1)
                            texture=providerMatches[0];
                        if(texture!=null&&texture.External) externalUsed.Add(texture.Id);
                        if (texture == null && !string.IsNullOrEmpty(info.TextureName)) unresolved.Add(info.TextureName);
                        string key = MaterialKey(info.Color, texture?.Id, info.TextureName);
                        if (!shareIdenticalMaterials) key += "|slot:" + entry + ":" + i + ":" + j;
                        if (!shared.TryGetValue(key, out var material))
                        {
                            material = GameCubeAssetUtilities.MakeMaterial(info, texture?.Object);
                            material.name = string.IsNullOrEmpty(info.TextureName) ? "Material_" + i + "_" + j : info.TextureName;
                            stage.Add("material:" + StableHash(key), material);
                            shared.Add(key, material);
                        }
                        mats[i][j] = material;
                    }
                }
                int hierarchyCount = model.Frames.Count(f => f.HAnimNodeIds != null);
                for (int i = 0; i < model.Atomics.Count; i++)
                {
                    var atomic = model.Atomics[i];
                    var obj = new GameObject("Atomic_" + i);
                    obj.transform.SetParent(frames[atomic.Frame], false);
                    var g = model.Geometries[atomic.Geometry];
                    if (experimentalSkinning && g.HasSkin)
                    {
                        skinWork += (long)model.Frames.Count * Math.Max(1, hierarchyCount);
                        string reason;
                        if (skinWork > 16777216) reason = "Archive skin binding work budget exceeded.";
                        else if (GameCubeSkinBinding.TryApply(model, g, meshes[atomic.Geometry], frames, parent, atomic.Frame,
                            obj, mats[atomic.Geometry], mirrorX, out reason))
                        {
                            stage.SkinnedAtomics++;
                            if(g.Skin!=null && g.Skin.AlternativeLayout)
                            {
                                stage.AlternativeSkins++;
                                if(alternativeNotes.Count<40)
                                    alternativeNotes.Add("DFF "+entry+", atomic "+i+": "+reason);
                            }
                            else if(successNotes.Count<20)
                                successNotes.Add("DFF "+entry+", atomic "+i+": "+reason);
                            continue;
                        }
                        stage.SkinFallbacks++;
                        if (skinNotes.Count < 40)
                            skinNotes.Add("DFF " + entry + ", atomic " + i + ": " + reason);
                    }
                    obj.AddComponent<MeshFilter>().sharedMesh = meshes[atomic.Geometry];
                    obj.AddComponent<MeshRenderer>().sharedMaterials = mats[atomic.Geometry];
                }
                if(confirmEndpointHAnimOrder)
                    TryAddEndpointAnimation(stream,archive,entry,model,frames,stage);
                stage.ImportedModels++;
            }
            if (stage.SkippedModels.Count > 0)
            {
                report.AppendLine("DFF entries skipped: " + stage.SkippedModels.Count);
                foreach (string skip in stage.SkippedModels) report.AppendLine("Skipped DFF: " + skip);
            }
            if (dff.Count > 0 && stage.ImportedModels == 0)
                throw new InvalidDataException("All selected DFF entries failed; no partial model can be imported.");
            report.AppendLine().AppendLine(stage.SkippedModels.Count == 0 ? "Import succeeded." : "Import partially succeeded.")
                .Append("DFF entries: ").Append(stage.ImportedModels).Append(" / ").Append(dff.Count).Append(" selected | TXD entries: ").AppendLine(txd.Count.ToString())
                .Append("Meshes: ").Append(SumAssetCount(stage, typeof(Mesh)))
                .Append(" | Textures: ").Append(SumAssetCount(stage, typeof(Texture2D)))
                .Append(" | Material assets: ").Append(SumAssetCount(stage, typeof(Material)))
                .Append(" (").Append(materialSlotCount).AppendLine(" slots).")
                .AppendLine("Preserved frame hierarchy. Base mip only; opaque Lit materials.")
                .Append("Model scale: ").AppendLine(modelScale.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            report.AppendLine("External texture references used: " + externalUsed.Count);
            report.AppendLine("ANM clips: "+stage.AnimationCount+" | tracks: "+stage.AnimationTracks+" | skipped pairs: "+stage.AnimationSkipped+
                (confirmEndpointHAnimOrder?" | explicit HAnim-order confirmation enabled; review poses.":" | metadata only; HAnim order not confirmed."));
            foreach(var note in stage.AnimationNotes) report.AppendLine(note);
            report.AppendLine("GX layout ambiguities resolved by evidence: " + resolvedLayouts);
            report.AppendLine("GX strip triangle budgets validated: " + stripBudgetMatches);
            report.AppendLine("Recovery warnings: " + stage.RecoveryWarnings);
            foreach(var note in stage.RecoveryNotes) report.AppendLine(note);
            if(stage.RecoveryWarnings>stage.RecoveryNotes.Count) report.AppendLine("Additional recovery notes omitted.");
            foreach (var note in layoutNotes) report.AppendLine(note);
            if (resolvedLayouts + stripBudgetMatches > layoutNotes.Count) report.AppendLine("Additional layout results omitted.");
            if (experimentalSkinning)
            {
                report.Append("Skinned atomics: ").Append(stage.SkinnedAtomics)
                    .Append(" | Skin fallbacks to static: ").AppendLine(stage.SkinFallbacks.ToString());
                report.Append("Alternative skin layouts bound: ").AppendLine(stage.AlternativeSkins.ToString());
                foreach (var note in successNotes) report.AppendLine(note);
                foreach (var note in alternativeNotes) report.AppendLine(note);
                if(stage.AlternativeSkins>alternativeNotes.Count) report.AppendLine("Additional alternative layout results omitted.");
                foreach (var note in skinNotes) report.AppendLine(note);
                if (stage.SkinFallbacks > skinNotes.Count) report.AppendLine("Additional fallback reasons omitted.");
                report.AppendLine("Experimental strict HAnim/skin binding; animated bounds are not decoded.");
            }
            else if (skin) report.AppendLine("Skin data detected but NOT applied; enable Experimental Skinning to try validated binding.");
            else report.AppendLine("Static native geometry.");
            if (unresolved.Count > 0)
                report.AppendLine("Unresolved or ambiguous texture names: " + string.Join(", ", unresolved.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Take(40)));
        }

        public override void OnImportAsset(AssetImportContext ctx)
        {
            var stage = new Stage();
            var report = new StringBuilder();
            string name = Path.GetFileNameWithoutExtension(ctx.assetPath);
            bool imported = false;
            try
            {
                using (var stream = File.OpenRead(ctx.assetPath))
                {
                    var archive = FpkArchive.Read(stream);
                    report.AppendLine(archive.Describe(200));
                    if (mode != FpkImportMode.ManifestOnly && authorized)
                    {
                        if (mode != FpkImportMode.SelectedEntries && mode != FpkImportMode.AllSupportedEntries)
                            throw new InvalidDataException("Unknown import mode.");
                        var models = SelectEntries(archive, ".dff", dffEntry, mode);
                        var textures = SelectEntries(archive, ".txd", txdEntry, mode);
                        Build(stream, archive, models, textures, stage, report, name, ctx);
                        imported = true;
                    }
                    else report.AppendLine("Manifest only. Choose an import mode and confirm permission in the Inspector to import supported contents.");
                }
            }
            catch (Exception ex)
            {
                stage.Destroy();
                report.AppendLine("Import not completed: " + ex.Message);
                // Keep a readable manifest instead of breaking import for an unsupported native archive.
                // In manifest-only mode, keep diagnostics in the asset rather than spamming Console.
                if (mode != FpkImportMode.ManifestOnly && authorized)
                    ctx.LogImportWarning("[RW FPK] " + ctx.assetPath + ": " + ex.Message);
            }
            var manifest = new TextAsset(report.ToString()) { name = name + "_ImportReport" };
            ctx.AddObjectToAsset("report", manifest);
            foreach (var item in stage.Objects) ctx.AddObjectToAsset(item.Key, item.Value);
            if (stage.Root != null)
            {
                ctx.AddObjectToAsset("main", stage.Root);
                ctx.SetMainObject(stage.Root);
            }
            else ctx.SetMainObject(manifest);
            if (imported) Debug.Log("[RW FPK] Imported sub-assets in " + ctx.assetPath + ": " +
                SumAssetCount(stage, typeof(Mesh)) + " meshes, " + SumAssetCount(stage, typeof(Material)) + " materials, " +
                SumAssetCount(stage, typeof(Texture2D)) + " textures. Skinned atomics: " + stage.SkinnedAtomics +
                "; skin fallbacks: " + stage.SkinFallbacks + "; alternative layouts bound: " + stage.AlternativeSkins + ".");
            if (imported && stage.RecoveryWarnings > 0)
                ctx.LogImportWarning("[RW FPK Recovery] " + ctx.assetPath + " — " + stage.RecoveryWarnings +
                    " geometry recovery result(s); check the embedded ImportReport and visual correctness.");
            if (imported && stage.SkippedModels.Count > 0)
                ctx.LogImportWarning("[RW FPK Partial] " + ctx.assetPath + " — " + stage.ImportedModels +
                    " DFF(s) imported, " + stage.SkippedModels.Count + " skipped; see embedded ImportReport.");
            if(imported && experimentalSkinning && stage.SkinFallbacks>0)
                ctx.LogImportWarning("[RW FPK Skin] "+ctx.assetPath+" — "+stage.SkinFallbacks+
                    " static fallbacks.\n"+string.Join("\n",stage.SkinDiagnostics)+
                    (stage.SkinFallbacks>stage.SkinDiagnostics.Count?"\nAdditional reasons omitted.":""));
        }
    }
}
