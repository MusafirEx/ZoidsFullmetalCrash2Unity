using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    /// <summary>Decoder for a bounded native GameCube Skin layout; no guessed skin weights.</summary>
    public static class GameCubeSkinDecoder
    {
        public sealed class SkinData
        {
            public int BoneCount;
            public int[] UsedBones;
            public BoneWeight[] SourceWeights;
            public Matrix4x4[] InverseBindMatrices;
            public string Layout;
            public int DeclaredPositionCount;
            public bool AlternativeLayout;
        }

        internal static void ReadHAnim(RwImportReader r, RwImportReader.Chunk plugin, GameCubeMeshDecoder.Frame frame)
        {
            int p = plugin.Start;
            r.Need(p, 12, plugin.End);
            // This version uses 12-byte node records (ID, bone index, hierarchy flags).
            if (r.U32(p, true, plugin.End) != 0x100u)
                throw new InvalidDataException("Unsupported HAnim header version.");
            frame.HAnimId = unchecked((int)r.U32(p + 4, true, plugin.End));
            int count = r.Int(p + 8, true, plugin.End);
            if (count == 0) return;
            if (count > 4096) throw new InvalidDataException("HAnim node budget exceeded.");
            r.Need(p, checked(20 + 12 * count), plugin.End);
            var ids = new int[count];
            var seenIndices = new bool[count];
            var seenIds = new HashSet<int>();
            for (int i = 0; i < count; i++)
            {
                int offset = p + 20 + i * 12;
                int id = unchecked((int)r.U32(offset, true, plugin.End));
                int index = r.Int(offset + 4, true, plugin.End);
                if (index >= count || seenIndices[index] || !seenIds.Add(id))
                    throw new InvalidDataException("HAnim bone indices/IDs are not a unique mapping.");
                seenIndices[index] = true;
                ids[index] = id;
            }
            frame.HAnimNodeIds = ids;
        }

        // A layout only describes byte ranges. The actual indices, weights and matrices
        // are still checked before a candidate is accepted.
        sealed class Layout
        {
            public int Vertices, IndexBytes, WeightBytes, End;
            public string Name;
            public bool Alternative, MatrixSelectors;
        }

        static bool ZeroTail(RwImportReader r, int start, int end)
        {
            if (start < 0 || end < start || end > r.Data.Length) return false;
            for (int i = start; i < end; i++) if (r.Data[i] != 0) return false;
            return true;
        }

        static int Expected(int bones, int used, Layout layout) =>
            checked(4 + used + layout.IndexBytes + layout.WeightBytes + bones * 64);

        internal static SkinData ReadSkin(RwImportReader r, RwImportReader.Chunk plugin,
            int sourceVertexCount, IList<int> sourceIndices, IDictionary<int,int> matrixSelectors=null, int expectedSplits=0)
        {
            // Prefer an already validated explicit/prefix/index-only representation.
            // Only attempt the matrix-table-only form when stored arrays cannot be read.
            try { return ReadStoredSkin(r,plugin,sourceVertexCount,sourceIndices); }
            catch (InvalidDataException storedError)
            {
                var inner=r.At(plugin.Start,plugin.End);
                if(inner.Type!=1 || r.U32(inner.Start,true,inner.End)!=6) throw;
                int p=inner.Start+4;
                r.Need(p,4,inner.End);
                int bones=r.Data[p],used=r.Data[p+1],weights=r.Data[p+2];
                if(bones<1||used<1||used>bones||weights!=1||r.Data[p+3]!=0||
                   sourceVertexCount<1||sourceVertexCount>1000000) throw;
                int fixedBytes=checked(4+used+bones*64);
                if(inner.End!=plugin.End||inner.End-p<fixedBytes) throw;

                // A public RenderWare split-skin layout uses three count fields, a
                // bone remap table, per-mesh run ranges and bone runs. Do not assume
                // a GameCube payload uses it solely because the byte count matches.
                // Require exact bounds, matching split count and consistent used bones.
                string footerDiagnostic="";
                bool splitFooter=false;
                int[] selectorPalette=null;
                if(inner.End-p>fixedBytes+12 && expectedSplits>0)
                {
                    splitFooter=CheckSplitFooter(r,p,p+fixedBytes,inner.End,bones,used,expectedSplits,out footerDiagnostic,out selectorPalette);
                    if(splitFooter && used==1)
                    {
                        try
                        {
                            return Decode(r,p,bones,used,weights,sourceVertexCount,
                                new Layout { Vertices=sourceVertexCount,End=p+fixedBytes,
                                    Name="single-bone rigid (validated split footer)",Alternative=true });
                        }
                        catch(InvalidDataException ex)
                        {
                            throw new InvalidDataException(ex.Message+" | "+footerDiagnostic+" | "+storedError.Message);
                        }
                    }
                }
                if(used<2 || (!splitFooter && (inner.End-p!=fixedBytes+12 || !ZeroTail(r,p+fixedBytes,inner.End))))
                {
                    if(footerDiagnostic.Length>0) throw new InvalidDataException(storedError.Message+" | "+footerDiagnostic);
                    throw;
                }
                try
                {
                    // For a multi-bone footer, only one mesh is supported and the
                    // footer's validated bone-to-slot map defines the palette.
                    // CheckSplitFooter has verified that mapping. No guessed remap.
                    if(splitFooter && expectedSplits!=1)
                        throw new InvalidDataException("Multi-bone split footer requires independently validated single-split palette.");
                    if(matrixSelectors==null||matrixSelectors.Count!=sourceVertexCount||sourceIndices==null||sourceIndices.Count==0)
                        throw new InvalidDataException("GX matrix selectors are absent, ambiguous, conflicting or incomplete.");
                    foreach(int source in sourceIndices)
                        if(source<0||source>=sourceVertexCount)
                            throw new InvalidDataException("Source position index is outside declared geometry count.");
                    var palette=selectorPalette;
                    if(palette==null)
                    {
                        palette=new int[used];
                        for(int i=0;i<used;i++) palette[i]=r.Data[p+4+i];
                    }
                    var covered=new HashSet<int>();
                    for(int i=0;i<sourceVertexCount;i++)
                    {
                        if(!matrixSelectors.TryGetValue(i,out int selector)||selector<0||
                           selector%3!=0||selector/3>=palette.Length||palette[selector/3]<0)
                            throw new InvalidDataException("GX matrix selector is outside the used-bone palette.");
                        covered.Add(palette[selector/3]);
                    }
                    for(int i=0;i<used;i++)
                        if(!covered.Contains(r.Data[p+4+i]))
                            throw new InvalidDataException("GX matrix selectors do not cover the used-bone palette.");
                    return Decode(r,p,bones,used,weights,sourceVertexCount,
                        new Layout { Vertices=sourceVertexCount,End=splitFooter?p+fixedBytes:inner.End,
                            Name=splitFooter?"GX matrix-selector rigid palette (validated split footer)":"GX matrix-selector rigid palette",
                            Alternative=true,MatrixSelectors=true },matrixSelectors,palette);
                }
                catch(InvalidDataException ex)
                {
                    throw new InvalidDataException(ex.Message+" | "+storedError.Message+
                        (footerDiagnostic.Length>0?" | "+footerDiagnostic:""));
                }
            }
        }

        // Independently implemented from the public, generic RenderWare split-skin
        // layout. Footer metadata is validated; it never supplies invented weights.
        static bool CheckSplitFooter(RwImportReader r,int skinStart,int footer,int end,int bones,int used,
            int expectedSplits,out string diagnostic,out int[] palette)
        {
            palette=null;
            int bytes=end-footer;
            if(bytes<12)
            {
                diagnostic="Split footer candidate too short ("+bytes+" bytes).";
                return false;
            }
            string littleInfo,bigInfo;
            bool little=CheckSplitFooterOrder(r,skinStart,footer,end,bones,used,expectedSplits,true,out littleInfo,out int[] littlePalette);
            bool big=CheckSplitFooterOrder(r,skinStart,footer,end,bones,used,expectedSplits,false,out bigInfo,out int[] bigPalette);
            diagnostic="Split footer candidate: bytes="+bytes+", expected meshes="+expectedSplits+
                ", LE "+littleInfo+", BE "+bigInfo;
            if(little==big) return false;  // reject conflicting or absent endian evidence
            palette=little?littlePalette:bigPalette;
            return true;
        }

        static bool CheckSplitFooterOrder(RwImportReader r,int skinStart,int footer,int end,int bones,int used,
            int expectedSplits,bool little,out string diagnostic,out int[] palette)
        {
            palette=null;
            uint limit=r.U32(footer,little,end), meshes=r.U32(footer+4,little,end), runs=r.U32(footer+8,little,end);
            diagnostic="limit="+limit+", meshes="+meshes+", runs="+runs;
            if(limit<1 || limit>255 || meshes<1 || meshes>4096 || meshes!=(uint)expectedSplits ||
               runs<1 || runs>256 || 12L+bones+2L*(meshes+runs)!=end-footer)
            { diagnostic+=" (invalid counts/extent)"; return false; }
            if(used>1 && meshes!=1)
            { diagnostic+=" (multi-split palette not supported)"; return false; }
            var expected=new bool[bones];
            for(int i=0;i<used;i++)
            {
                int bone=r.Data[skinStart+4+i];
                if(bone>=bones||expected[bone]) { diagnostic+=" (invalid used bones)"; return false; }
                expected[bone]=true;
            }
            int remap=footer+12, meshRanges=remap+bones, boneRuns=meshRanges+2*(int)meshes;
            var union=new bool[bones];
            var referencedRuns=new bool[(int)runs];
            for(int mesh=0;mesh<(int)meshes;mesh++)
            {
                int start=r.Data[meshRanges+mesh*2], count=r.Data[meshRanges+mesh*2+1];
                if(count<1||start+count>(int)runs) { diagnostic+=" (invalid mesh run range)"; return false; }
                var seenBones=new bool[bones]; var seenSlots=new bool[(int)limit];
                int boneCount=0;
                for(int j=start;j<start+count;j++)
                {
                    referencedRuns[j]=true;
                    int first=r.Data[boneRuns+j*2], length=r.Data[boneRuns+j*2+1];
                    if(length<1||first+length>bones) { diagnostic+=" (invalid bone run)"; return false; }
                    for(int bone=first;bone<first+length;bone++)
                    {
                        int slot=r.Data[remap+bone];
                        if(!expected[bone]||seenBones[bone]||slot>=limit||seenSlots[slot])
                        { diagnostic+=" (bone/remap conflict)"; return false; }
                        seenBones[bone]=true; seenSlots[slot]=true; union[bone]=true; boneCount++;
                    }
                }
                if(boneCount<1 || boneCount>limit) { diagnostic+=" (invalid mesh bone count)"; return false; }
            }
            foreach(bool present in referencedRuns)
                if(!present) { diagnostic+=" (unreferenced bone run)"; return false; }
            for(int bone=0;bone<bones;bone++)
                if(union[bone]!=expected[bone]) { diagnostic+=" (incomplete used-bone coverage)"; return false; }
            if(used>1)
            {
                // A validated single-mesh footer describes the actual bone-to-slot
                // mapping. Invert it rather than assuming stored used-bone order.
                // Sparse slots remain unmapped and are rejected by selector validation.
                palette=new int[(int)limit];
                for(int i=0;i<palette.Length;i++) palette[i]=-1;
                for(int i=0;i<used;i++)
                {
                    int bone=r.Data[skinStart+4+i],slot=r.Data[remap+bone];
                    if(slot>=palette.Length||palette[slot]!=-1) { diagnostic+=" (invalid palette mapping)"; return false; }
                    palette[slot]=bone;
                }
            }
            diagnostic+=" (validated)";
            return true;
        }

        static SkinData ReadStoredSkin(RwImportReader r, RwImportReader.Chunk plugin,
            int sourceVertexCount, IList<int> sourceIndices)
        {
            var inner = r.At(plugin.Start, plugin.End);
            if (inner.Type != 1 || r.U32(inner.Start, true, inner.End) != 6)
                throw new InvalidDataException("Skin native platform is not GameCube.");
            int p = inner.Start + 4;
            r.Need(p, 4, inner.End);
            int bones = r.Data[p], used = r.Data[p + 1], weights = r.Data[p + 2];
            int highest = -1;
            if (sourceIndices == null) throw new InvalidDataException("No source position indices for Skin.");
            foreach (int original in sourceIndices)
            {
                if (original < 0 || original >= sourceVertexCount)
                    throw new InvalidDataException("Source position index is outside declared geometry count.");
                if (original > highest) highest = original;
            }

            int innerBytes = inner.End - p, outerBytes = plugin.End - p;
            string header = "Skin @0x" + p.ToString("X") + ": bones=" + bones + ", used=" + used +
                ", maxWeights=" + weights + ", positions=" + sourceVertexCount +
                ", highestReferencedPosition=" + highest + ", innerBytes=" + innerBytes +
                ", outerBytes=" + outerBytes + ", headerByte3=0x" + r.Data[p + 3].ToString("X2");
            if (bones < 1 || used < 1 || used > bones || weights < 1 || weights > 4 ||
                sourceVertexCount < 1 || sourceVertexCount > 1000000 || highest < 0)
                throw new InvalidDataException("Unsupported native Skin counts. " + header);

            int indexBytes = used > 1 ? checked(sourceVertexCount * weights) : 0;
            var standard = new Layout {
                Vertices = sourceVertexCount, IndexBytes = indexBytes, WeightBytes = indexBytes, End = inner.End,
                Name = used == 1 ? "single-bone rigid" : "explicit indices + weights"
            };
            int required = Expected(bones, used, standard);
            string diagnostic = header + ", standardBytes=" + required +
                ", innerDeficit=" + (required - innerBytes) + ", outerDeficit=" + (required - outerBytes);

            // Preserve the proven primary path, including its existing short zero padding rules.
            if (innerBytes >= required)
            {
                try
                {
                    if (innerBytes - required > 31 || plugin.End - inner.End > 31 ||
                        !ZeroTail(r,p + required,plugin.End))
                        throw new InvalidDataException("Unsupported native Skin trailing data.");
                    return Decode(r,p,bones,used,weights,sourceVertexCount,standard);
                }
                catch (InvalidDataException ex) { throw new InvalidDataException(ex.Message + " | " + diagnostic); }
            }

            // The native payload is bounded by the outer Skin plugin. Some wrappers may
            // declare a shorter Struct. Never read beyond the outer plugin; only accept a
            // complete payload with a short, verified zero-filled tail.
            if (outerBytes >= required)
            {
                if (outerBytes - required > 31 || !ZeroTail(r,p + required,plugin.End))
                    throw new InvalidDataException("Skin Struct is short and outer payload is not an exact supported layout. " + diagnostic);
                standard.End = plugin.End;
                standard.Name += " (outer plugin extent)";
                standard.Alternative = true;
                try { return Decode(r,p,bones,used,weights,sourceVertexCount,standard); }
                catch (InvalidDataException ex) { throw new InvalidDataException(ex.Message + " | " + diagnostic); }
            }

            // A smaller payload must justify its exact vertex-array byte budget. Do not
            // synthesize influences for any rendered position. Only test two constrained
            // alternatives: explicit arrays for a referenced prefix, or index-only
            // rigid arrays when maxWeights is exactly one.
            if (used <= 1)
                throw new InvalidDataException("Skin payload is shorter than the required rigid matrix table. " + diagnostic);

            int fixedBytes = checked(4 + used + bones * 64);
            var candidates = new List<Layout>();
            for (int padding = 0; padding <= 31; padding++)
            {
                int end = plugin.End - padding;
                if (end < p + fixedBytes || !ZeroTail(r,end,plugin.End)) continue;
                int variableBytes = end - p - fixedBytes;
                int explicitStride = 2 * weights;
                if (variableBytes % explicitStride == 0)
                {
                    int count = variableBytes / explicitStride;
                    if (count > highest && count < sourceVertexCount)
                        candidates.Add(new Layout { Vertices=count,IndexBytes=count*weights,WeightBytes=count*weights,
                            End=end,Name="explicit referenced-prefix arrays",Alternative=true });
                }
                if (weights == 1)
                {
                    int count = variableBytes;
                    if (count > highest && count <= sourceVertexCount)
                        candidates.Add(new Layout { Vertices=count,IndexBytes=count,WeightBytes=0,
                            End=end,Name="one-influence index-only rigid",Alternative=true });
                }
            }
            if (candidates.Count == 0)
                throw new InvalidDataException("No supported short Skin layout covers every referenced source position. " + diagnostic);

            // Bound total speculative work. Matrix and index checks precede weight allocation.
            if (candidates.Count > 32 || (long)candidates.Count * sourceVertexCount > 8000000)
                throw new InvalidDataException("Short Skin layout candidate budget exceeded. " + diagnostic);

            SkinData accepted = null;
            string rejection = "";
            foreach (var candidate in candidates)
            {
                SkinData decoded;
                try
                {
                    decoded = Decode(r,p,bones,used,weights,sourceVertexCount,candidate);
                }
                catch (InvalidDataException ex)
                {
                    rejection = candidate.Name + ": " + ex.Message;
                    continue;
                }
                if (accepted != null)
                    throw new InvalidDataException("Ambiguous short Skin layouts; static fallback retained. " + diagnostic);
                accepted = decoded;
            }
            if (accepted == null)
                throw new InvalidDataException("No short Skin layout validated (" + rejection + "). " + diagnostic);
            return accepted;
        }

        static SkinData Decode(RwImportReader r,int p,int bones,int used,int weights,int declared,Layout layout,IDictionary<int,int> matrixSelectors=null,int[] selectorPalette=null)
        {
            r.Need(p,Expected(bones,used,layout),layout.End);
            var result = new SkinData
            {
                BoneCount = bones,
                UsedBones = new int[used],
                InverseBindMatrices = new Matrix4x4[bones],
                Layout = layout.Name,
                DeclaredPositionCount = declared,
                AlternativeLayout = layout.Alternative
            };
            var usedMap = new bool[bones];
            for (int i = 0; i < used; i++)
            {
                int bone = r.Data[p + 4 + i];
                if (bone >= bones || usedMap[bone])
                    throw new InvalidDataException("Invalid or duplicate native Skin used-bone index.");
                result.UsedBones[i] = bone;
                usedMap[bone] = true;
            }

            int indices = p + 4 + used;
            int weightStart = indices + layout.IndexBytes;
            int matrices = weightStart + layout.WeightBytes;
            // Check the matrix region before allocating or expanding vertex arrays.
            for (int i = 0; i < bones; i++)
            {
                var matrix = Matrix4x4.identity;
                for (int col = 0; col < 4; col++)
                {
                    Vector3 v = r.Vec3(matrices + i * 64 + col * 16, false, layout.End);
                    matrix.SetColumn(col, new Vector4(v.x, v.y, v.z, col == 3 ? 1f : 0f));
                }
                float det = matrix.determinant;
                if (usedMap[i] && (float.IsNaN(det) || float.IsInfinity(det) || Mathf.Abs(det) < 1e-8f))
                    throw new InvalidDataException("Used bone has a singular inverse bind matrix.");
                result.InverseBindMatrices[i] = matrix;
            }

            result.SourceWeights = new BoneWeight[layout.Vertices];
            if (layout.MatrixSelectors)
            {
                // GX position matrices use three rows per palette entry. The palette
                // contains skeleton indices, not HAnim frame IDs or bone array offsets.
                for(int i=0;i<layout.Vertices;i++)
                    result.SourceWeights[i]=new BoneWeight {
                        boneIndex0=(selectorPalette??result.UsedBones)[matrixSelectors[i]/3],weight0=1f };
            }
            else if (used == 1)
            {
                var rigid = new BoneWeight { boneIndex0 = result.UsedBones[0], weight0 = 1f };
                for (int i = 0; i < layout.Vertices; i++) result.SourceWeights[i] = rigid;
            }
            else if (layout.WeightBytes == 0)
            {
                // A single stored bone index is sufficient only if the header explicitly
                // declares one influence. No weights are manufactured for multi-influence data.
                if (weights != 1 || layout.IndexBytes != layout.Vertices)
                    throw new InvalidDataException("Index-only Skin requires exactly one influence per position.");
                for (int i = 0; i < layout.Vertices; i++)
                {
                    int bone = r.Data[indices + i];
                    if (bone >= bones || !usedMap[bone])
                        throw new InvalidDataException("Index-only native Skin contains an invalid bone index.");
                    result.SourceWeights[i] = new BoneWeight { boneIndex0=bone,weight0=1f };
                }
            }
            else
            {
                var ids = new int[4];
                var values = new int[4];
                for (int vertex = 0; vertex < layout.Vertices; vertex++)
                {
                    Array.Clear(ids, 0, ids.Length);
                    Array.Clear(values, 0, values.Length);
                    int sum = 0, count = 0;
                    for (int j = 0; j < weights; j++)
                    {
                        int i = vertex * weights + j;
                        int bone = r.Data[indices + i], value = r.Data[weightStart + i];
                        if (value == 0) continue;
                        if (value > 128 || bone >= bones || !usedMap[bone])
                            throw new InvalidDataException("Invalid native Skin vertex influence.");
                        int at = 0;
                        while (at < count && ids[at] != bone) at++;
                        if (at == count) { ids[count] = bone; count++; }
                        values[at] += value;
                        sum += value;
                    }
                    if (sum < 125 || sum > 131)
                        throw new InvalidDataException("Native Skin weight sum is not compatible with 1/128 quantization.");
                    for (int a = 0; a < count; a++)
                        for (int b = a + 1; b < count; b++)
                            if (values[b] > values[a])
                            {
                                int temp = values[a]; values[a] = values[b]; values[b] = temp;
                                temp = ids[a]; ids[a] = ids[b]; ids[b] = temp;
                            }
                    result.SourceWeights[vertex] = new BoneWeight
                    {
                        boneIndex0 = ids[0], boneIndex1 = ids[1], boneIndex2 = ids[2], boneIndex3 = ids[3],
                        weight0 = values[0] / (float)sum, weight1 = values[1] / (float)sum,
                        weight2 = values[2] / (float)sum, weight3 = values[3] / (float)sum
                    };
                }
            }
            return result;
        }

        public static BoneWeight[] ExpandWeights(SkinData data, IList<int> sourceIndices)
        {
            if (data == null || data.SourceWeights == null || sourceIndices == null)
                throw new InvalidDataException("Missing source skin weights or position indices.");
            var output = new BoneWeight[sourceIndices.Count];
            for (int i = 0; i < output.Length; i++)
            {
                int source = sourceIndices[i];
                if (source < 0 || source >= data.SourceWeights.Length)
                    throw new InvalidDataException("Source position index outside skin array.");
                output[i] = data.SourceWeights[source];
            }
            return output;
        }
    }
}
