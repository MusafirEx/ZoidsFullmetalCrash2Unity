using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    public enum GxAmbiguityMode { Strict, ConsistentSiblingEvidence, PreferSelector, PreferNoSelector }

    public static class GameCubeMeshDecoder
    {
        public sealed class MaterialInfo { public string TextureName; public Color32 Color; }
        public sealed class Geometry
        {
            public readonly List<Vector3> Positions=new List<Vector3>(), Normals=new List<Vector3>();
            public readonly List<Vector2> UV=new List<Vector2>(), UV2=new List<Vector2>();
            public readonly List<Color32> Colors=new List<Color32>();
            public List<int>[] Indices;
            public MaterialInfo[] Materials;
            public bool HasSkin;
            public GameCubeSkinDecoder.SkinData Skin;
            public string SkinIssue;
            // A corner can be split at a UV/normal seam; weights must follow the original position index.
            public readonly List<int> SourcePositionIndices=new List<int>();
            // Native rigid geometry may store a matrix row selector before each GX corner.
            // Track every occurrence, including repeated positions across UV/normal seams.
            internal Dictionary<int,int> MatrixSelectors;
            internal bool ConflictingMatrixSelectors;
            internal int[] SplitCornerCounts;
            public string LayoutEvidence, TriangleEvidence, NormalEvidence, CountRecoveryEvidence;
            internal int InvalidNormals, PrimitiveMask;
            internal bool ContextualLayout;
            internal int RawTriangles, DegenerateTriangles, PrimitiveCount, PaddingBytes, SelectorCount, SelectorNonRowCount, SelectorMax;
            internal int[] AttributeMin, AttributeMax;
            public Mesh CreateMesh(bool mirrorX)
            {
                var mesh=new Mesh { indexFormat=IndexFormat.UInt32 };
                var p=Positions.ToArray(); var n=Normals.ToArray();
                if(mirrorX)
                {
                    for(int i=0;i<p.Length;i++) p[i].x=-p[i].x;
                    for(int i=0;i<n.Length;i++) n[i].x=-n[i].x;
                }
                mesh.vertices=p;
                if(n.Length==p.Length) mesh.normals=n;
                if(UV.Count==p.Length) mesh.SetUVs(0,UV);
                if(UV2.Count==p.Length) mesh.SetUVs(1,UV2);
                if(Colors.Count==p.Length) mesh.SetColors(Colors);
                mesh.subMeshCount=Indices.Length;
                for(int s=0;s<Indices.Length;s++)
                {
                    var triangles=Indices[s].ToArray();
                    if(mirrorX) for(int i=0;i<triangles.Length;i+=3)
                    { int b=triangles[i+1]; triangles[i+1]=triangles[i+2]; triangles[i+2]=b; }
                    mesh.SetTriangles(triangles,s,false);
                }
                if(n.Length!=p.Length) mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }
        }
        public sealed class Frame
        {
            public string Name;
            public int Parent;
            public Matrix4x4 Local;
            public int? HAnimId;
            public int[] HAnimNodeIds;
            public string HAnimIssue;
        }
        public sealed class Atomic { public int Frame, Geometry; }
        public sealed class Model
        {
            public readonly List<Frame> Frames=new List<Frame>();
            public readonly List<Geometry> Geometries=new List<Geometry>();
            public readonly List<Atomic> Atomics=new List<Atomic>();
        }
        sealed class Section { public int Kind, Offset, Stride, IndexBytes, Count, DescriptorTag; }
        sealed class Split { public int Offset, Size, Material; public uint DeclaredCorners; }

        sealed class LayoutVotes
        {
            readonly Dictionary<string,int[]> votes=new Dictionary<string,int[]>();
            public void Add(string key,int extra)
            {
                if(key==null) return;
                if(!votes.TryGetValue(key,out var counts)) votes.Add(key,counts=new int[2]);
                counts[extra]++;
            }
            public int Resolve(string key)
            {
                if(key==null||!votes.TryGetValue(key,out var counts)) return -1;
                if(counts[0]>=2&&counts[1]==0) return 0;
                if(counts[1]>=2&&counts[0]==0) return 1;
                return -1;
            }
        }

        sealed class Recovery
        {
            public GxAmbiguityMode Mode;
            public bool Normals, Counts;
            public readonly LayoutVotes Votes=new LayoutVotes();
        }

        public static Model Decode(byte[] data,bool decodeSkin=false,
            GxAmbiguityMode ambiguity=GxAmbiguityMode.Strict,bool recoverNormals=false,bool recoverCounts=false,bool readHAnim=false)
        {
            var r=new RwImportReader(data);
            var clump=r.Root(0x10);
            var model=new Model();
            var frames=r.First(clump,0x0E);
            var fs=r.First(frames,1);
            int count=r.Int(fs.Start,true,fs.End);
            if(count>4096) throw new InvalidDataException("Frame count limit exceeded.");
            r.Need(fs.Start+4,checked(count*56),fs.End);
            var names=new List<string>();
            var frameExtensions=new List<RwImportReader.Chunk>();
            foreach(var ext in r.Children(frames))
            {
                if(ext.Type!=3) continue;
                string name="";
                foreach(var plug in r.Children(ext))
                    if(plug.Type==0x253F2FE) name=r.Name(plug.Start,plug.Size,plug.End);
                names.Add(name);
                frameExtensions.Add(ext);
            }
            for(int i=0;i<count;i++)
            {
                int p=fs.Start+4+56*i, parent=unchecked((int)r.U32(p+48,true,fs.End));
                if(parent < -1 || parent>=count || parent==i) throw new InvalidDataException("Invalid frame parent.");
                var matrix=Matrix4x4.identity;
                for(int j=0;j<4;j++)
                {
                    Vector3 v=r.Vec3(p+12*j,true,fs.End);
                    matrix.SetColumn(j,new Vector4(v.x,v.y,v.z,j==3?1:0));
                }
                var frame=new Frame { Name=i<names.Count && names[i].Length>0?names[i]:"Frame_"+i,Parent=parent,Local=matrix };
                if((decodeSkin||readHAnim) && frameExtensions.Count==count)
                {
                    try
                    {
                        bool seen=false;
                        foreach(var plug in r.Children(frameExtensions[i]))
                            if(plug.Type==0x11E)
                            {
                                if(seen) throw new InvalidDataException("Multiple HAnim plugins on one frame.");
                                seen=true;
                                GameCubeSkinDecoder.ReadHAnim(r,plug,frame);
                            }
                    }
                    catch(InvalidDataException ex)
                    {
                        frame.HAnimId=null; frame.HAnimNodeIds=null; frame.HAnimIssue=ex.Message;
                    }
                }
                else if(decodeSkin||readHAnim) frame.HAnimIssue="Frame extensions cannot be associated unambiguously.";
                model.Frames.Add(frame);
            }
            for(int i=0;i<count;i++)
            {
                int at=i, steps=0;
                while(at>=0)
                {
                    if(++steps>count) throw new InvalidDataException("Cyclic frame hierarchy.");
                    at=model.Frames[at].Parent;
                }
            }
            var gl=r.First(clump,0x1A);
            var gs=r.First(gl,1);
            int geomCount=r.Int(gs.Start,true,gs.End);
            if(geomCount>4096) throw new InvalidDataException("Geometry count limit exceeded.");
            var recovery=new Recovery { Mode=ambiguity,Normals=recoverNormals,Counts=recoverCounts };
            var deferred=new List<(int index,RwImportReader.Chunk chunk)>();
            long cornerTotal=0,skinSourceTotal=0;
            foreach(var c in r.Children(gl))
                if(c.Type==0x0F)
                {
                    int index=model.Geometries.Count;
                    try
                    {
                        var g=ReadGeometryWithContext(r,c,decodeSkin,index,recovery,false);
                        cornerTotal+=g.Positions.Count;
                        if(cornerTotal>2000000) throw new InvalidDataException("Model vertex budget exceeded.");
                        model.Geometries.Add(g);
                    }
                    catch(InvalidDataException ex) when(ambiguity==GxAmbiguityMode.ConsistentSiblingEvidence &&
                        ex.Message.Contains("Ambiguous GX corner layout."))
                    {
                        deferred.Add((index,c));
                        model.Geometries.Add(null);
                    }
                }
            if(model.Geometries.Count!=geomCount) throw new InvalidDataException("Geometry list count mismatch.");
            foreach(var pending in deferred)
            {
                var g=ReadGeometryWithContext(r,pending.chunk,decodeSkin,pending.index,recovery,true);
                cornerTotal+=g.Positions.Count;
                if(cornerTotal>2000000) throw new InvalidDataException("Model vertex budget exceeded.");
                model.Geometries[pending.index]=g;
            }
            foreach(var g in model.Geometries)
                if(g.Skin!=null)
                {
                    skinSourceTotal+=g.Skin.SourceWeights.Length;
                    if(skinSourceTotal>2000000)
                    {
                        g.Skin=null;
                        g.SkinIssue="Model source skin weight budget exceeded.";
                    }
                }
            foreach(var c in r.Children(clump))
            {
                if(c.Type!=0x14) continue;
                var s=r.First(c,1);
                int frame=r.Int(s.Start,true,s.End), geometry=r.Int(s.Start+4,true,s.End);
                if(frame>=count||geometry>=geomCount||model.Atomics.Count>=4096) throw new InvalidDataException("Invalid atomic reference.");
                model.Atomics.Add(new Atomic { Frame=frame,Geometry=geometry });
            }
            if(model.Atomics.Count==0) throw new InvalidDataException("No supported atomics.");
            return model;
        }

        public sealed class GeometryAudit
        {
            public int Declared, Checked, Valid, Failed, SkinFallbacks, EvidenceResolved, StripBudgetMatches, SplitFooterMatches, NormalRecoveries, CountRecoveries, ContextualLayouts;
            public bool Truncated;
            public readonly List<string> Issues=new List<string>();
        }

        // Read-only diagnostic: validate every bounded geometry independently.
        // Never creates Unity assets, never returns mesh data, and retains only issue summaries.
        public static GeometryAudit AuditGeometryLayouts(byte[] data,bool checkSkin=true,int maximumGeometries=4096,
            GxAmbiguityMode ambiguity=GxAmbiguityMode.Strict,bool recoverNormals=false,bool recoverCounts=false)
        {
            if(maximumGeometries<1||maximumGeometries>4096) throw new ArgumentOutOfRangeException(nameof(maximumGeometries));
            var r=new RwImportReader(data);
            var gl=r.First(r.Root(0x10),0x1A);
            var gs=r.First(gl,1);
            var audit=new GeometryAudit { Declared=r.Int(gs.Start,true,gs.End) };
            if(audit.Declared>4096) throw new InvalidDataException("Geometry count limit exceeded.");
            var chunks=r.Children(gl);
            int count=0;
            foreach(var c in chunks) if(c.Type==0x0F) count++;
            if(count!=audit.Declared) throw new InvalidDataException("Geometry list count mismatch.");
            var recovery=new Recovery { Mode=ambiguity,Normals=recoverNormals,Counts=recoverCounts };
            var deferred=new List<(int index,RwImportReader.Chunk chunk)>();
            foreach(var c in chunks)
            {
                if(c.Type!=0x0F) continue;
                if(audit.Checked>=maximumGeometries) { audit.Truncated=true; break; }
                int index=audit.Checked++;
                try
                {
                    var geometry=ReadGeometryWithContext(r,c,checkSkin,index,recovery,false);
                    AuditResult(audit,geometry,checkSkin,index);
                }
                catch(InvalidDataException ex)
                {
                    if(ambiguity==GxAmbiguityMode.ConsistentSiblingEvidence && ex.Message.Contains("Ambiguous GX corner layout."))
                        deferred.Add((index,c));
                    else AuditFailure(audit,ex.Message);
                }
            }
            foreach(var pending in deferred)
            {
                try { AuditResult(audit,ReadGeometryWithContext(r,pending.chunk,checkSkin,pending.index,recovery,true),checkSkin,pending.index); }
                catch(InvalidDataException ex) { AuditFailure(audit,ex.Message); }
            }
            return audit;
        }

        static void AuditFailure(GeometryAudit audit,string message)
        {
            audit.Failed++;
            if(audit.Issues.Count<80) audit.Issues.Add(message);
        }

        static void AuditResult(GeometryAudit audit,Geometry geometry,bool checkSkin,int index)
        {
            audit.Valid++;
            if(!string.IsNullOrEmpty(geometry.LayoutEvidence)) audit.EvidenceResolved++;
            if(geometry.ContextualLayout)
            {
                audit.ContextualLayouts++;
                if(audit.Issues.Count<80) audit.Issues.Add("Geometry "+index+": "+geometry.LayoutEvidence);
            }
            if(!string.IsNullOrEmpty(geometry.TriangleEvidence)) audit.StripBudgetMatches++;
            if(!string.IsNullOrEmpty(geometry.NormalEvidence)) { audit.NormalRecoveries++; if(audit.Issues.Count<80) audit.Issues.Add("Geometry "+index+": "+geometry.NormalEvidence); }
            if(!string.IsNullOrEmpty(geometry.CountRecoveryEvidence)) { audit.CountRecoveries++; if(audit.Issues.Count<80) audit.Issues.Add("Geometry "+index+": "+geometry.CountRecoveryEvidence); }
            if(geometry.Skin!=null&&geometry.Skin.Layout.IndexOf("validated split footer",StringComparison.Ordinal)>=0) audit.SplitFooterMatches++;
            if(checkSkin&&geometry.HasSkin&&geometry.Skin==null)
            {
                audit.SkinFallbacks++;
                if(audit.Issues.Count<80) audit.Issues.Add("Geometry "+index+" skin: "+geometry.SkinIssue);
            }
        }

        static Geometry ReadGeometryWithContext(RwImportReader r,RwImportReader.Chunk c,bool decodeSkin,int index,Recovery recovery,bool useVotes)
        {
            try { return ReadGeometry(r,c,decodeSkin,recovery,useVotes); }
            catch(InvalidDataException ex)
            { throw new InvalidDataException("Geometry "+index+" @0x"+(c.Start-12).ToString("X")+": "+ex.Message,ex); }
            catch(OverflowException ex)
            { throw new InvalidDataException("Geometry "+index+" @0x"+(c.Start-12).ToString("X")+": numeric overflow.",ex); }
        }

        static MaterialInfo[] ReadMaterials(RwImportReader r,RwImportReader.Chunk geometry)
        {
            var list=r.First(geometry,8); var s=r.First(list,1);
            int count=r.Int(s.Start,true,s.End);
            if(count<1||count>4096) throw new InvalidDataException("Invalid material count.");
            r.Need(s.Start+4,count*4,s.End);
            var chunks=new List<RwImportReader.Chunk>();
            foreach(var c in r.Children(list)) if(c.Type==7) chunks.Add(c);
            int next=0;
            var result=new MaterialInfo[count];
            for(int i=0;i<count;i++)
            {
                int reuse=unchecked((int)r.U32(s.Start+4+i*4,true,s.End));
                if(reuse>=0 && reuse<i) { result[i]=result[reuse]; continue; }
                if(reuse!=-1||next>=chunks.Count) throw new InvalidDataException("Invalid material reuse mapping.");
                var mat=chunks[next++]; var ms=r.First(mat,1);
                r.Need(ms.Start,16,ms.End);
                int p=ms.Start+4; var b=r.Data;
                var info=new MaterialInfo { Color=new Color32(b[p],b[p+1],b[p+2],b[p+3]),TextureName="" };
                foreach(var c in r.Children(mat))
                    if(c.Type==6)
                    {
                        var str=r.First(c,2); info.TextureName=r.Name(str.Start,str.Size,str.End);
                        break;
                    }
                result[i]=info;
            }
            if(next!=chunks.Count) throw new InvalidDataException("Material list mismatch.");
            return result;
        }

        static Geometry ReadGeometry(RwImportReader r,RwImportReader.Chunk c,bool decodeSkin,Recovery recovery,bool useVotes)
        {
            var s=r.First(c,1);
            uint flags=r.U32(s.Start,true,s.End);
            int triangles=r.Int(s.Start+4,true,s.End), vertices=r.Int(s.Start+8,true,s.End);
            if((flags&0x01000000)==0 || vertices<1 || vertices>1000000 || triangles>500000)
                throw new InvalidDataException("Only bounded native GameCube geometry is supported.");
            var mat=ReadMaterials(r,c);
            var ext=r.First(c,3);
            var bin=r.First(ext,0x50E);
            var native=r.First(ext,0x510);
            var skins=new List<RwImportReader.Chunk>();
            foreach(var p in r.Children(ext)) if(p.Type==0x116) skins.Add(p);
            bool skin=skins.Count>0;
            int numSplits=r.Int(bin.Start+4,true,bin.End);
            uint binTotal=r.U32(bin.Start+8,true,bin.End);
            if(numSplits<1||numSplits>4096) throw new InvalidDataException("Invalid split count.");
            r.Need(bin.Start+12,8*numSplits,bin.End);
            GameCubeNativeMetadata.Geometry(r.Data,native.Start,native.Size,numSplits);
            var inner=r.First(native,1);
            int start=inner.Start+4, header=r.Int(start,true,inner.End), size=r.Int(start+4,true,inner.End);
            int h=start+8, body=h+header, end=body+size;
            r.Need(body,size,inner.End);
            int ns=r.Int(h+8,false,body), stride=(header-12-8*numSplits)/ns, pos=h+12;
            var sections=new List<Section>(); var kinds=new HashSet<int>(); int posIndex=-1;
            for(int i=0;i<ns;i++,pos+=stride)
            {
                var a=new Section { Offset=r.Int(pos,false,body),Kind=r.Data[pos+4],Stride=r.Data[pos+5],IndexBytes=r.Data[pos+6]-1,DescriptorTag=r.Data[pos+7] };
                int required=a.Kind==9||a.Kind==10?12:a.Kind==11?4:a.Kind==13||a.Kind==14?8:0;
                if(required==0||a.Stride<required||a.IndexBytes<1||a.IndexBytes>2||!kinds.Add(a.Kind))
                    throw new InvalidDataException("Unsupported GX vertex attribute layout.");
                if(a.Kind==9) posIndex=i;
                sections.Add(a);
            }
            if(posIndex<0) throw new InvalidDataException("Missing position array.");
            var splits=new List<Split>();
            for(int i=0;i<numSplits;i++,pos+=8)
            {
                var sp=new Split { Offset=r.Int(pos,false,body),Size=r.Int(pos+4,false,body),Material=r.Int(bin.Start+16+i*8,true,bin.End), DeclaredCorners=r.U32(bin.Start+12+i*8,true,bin.End) };
                if(sp.Material>=mat.Length) throw new InvalidDataException("Invalid split material.");
                splits.Add(sp);
            }
            foreach(var a in sections)
            {
                int limit=size;
                foreach(var other in sections)
                {
                    if(other!=a && other.Offset==a.Offset) throw new InvalidDataException("Overlapping vertex sections.");
                    if(other.Offset>a.Offset) limit=Math.Min(limit,other.Offset);
                }
                foreach(var sp in splits)
                {
                    if(sp.Offset<=a.Offset && (long)sp.Offset+sp.Size>a.Offset) throw new InvalidDataException("Vertex section overlaps display list.");
                    if(sp.Offset>a.Offset) limit=Math.Min(limit,sp.Offset);
                }
                a.Count=(limit-a.Offset)/a.Stride;
                if(a.Kind==9)
                {
                    if(a.Count<vertices) throw new InvalidDataException("Position array truncated.");
                    a.Count=vertices;
                }
                if(a.Count<1) throw new InvalidDataException("Empty vertex array.");
            }
            Geometry plain=null,selected=null; string plainFailure="",selectorFailure="";
            try { plain=ReadLists(r,body,sections,splits,mat,posIndex,triangles,0,skin,binTotal,recovery); }
            catch(InvalidDataException e) { plainFailure=e.Message; }
            try { selected=ReadLists(r,body,sections,splits,mat,posIndex,triangles,1,skin,binTotal,recovery); }
            catch(InvalidDataException e) { selectorFailure=e.Message; }

            Geometry decoded=plain??selected;
            bool ambiguousSkinIndices=false,ambiguousSelectors=false;
            string keyBase=SiblingKey(r,skins,sections,flags,r.U32(bin.Start,true,bin.End),native.Stamp);
            bool independent=(plain==null)!=(selected==null);
            if(decoded==null)
                throw new InvalidDataException("Unsupported GX display list: no-selector: "+plainFailure+
                    " | selector: "+selectorFailure);
            if(plain!=null&&selected!=null && HasRecovery(plain)!=HasRecovery(selected))
            {
                // Prefer the candidate that passed without normal/count recovery.
                decoded=HasRecovery(plain)?selected:plain;
            }
            else if(plain!=null&&selected!=null && (plain.TriangleEvidence==null)!=(selected.TriangleEvidence==null))
            {
                // Preserve the original exact nondegenerate interpretation if it already
                // validates. The raw strip-count exception is only a recovery path.
                decoded=plain.TriangleEvidence==null?plain:selected;
            }
            else if(plain!=null&&selected!=null)
            {
                bool plainBin=MatchesBinMesh(plain,splits,binTotal);
                bool selectedBin=MatchesBinMesh(selected,splits,binTotal);
                bool matrixEvidence=false;
                if(skins.Count==1&&!selected.ConflictingMatrixSelectors&&selected.MatrixSelectors!=null)
                {
                    try
                    {
                        var candidate=GameCubeSkinDecoder.ReadSkin(r,skins[0],vertices,
                            selected.SourcePositionIndices,selected.MatrixSelectors,splits.Count);
                        // Only the exact independently validated multi-bone matrix-only
                        // layout establishes an extra selector. A one-bone skin or an
                        // explicit array is not proof of this display-list format.
                        matrixEvidence=candidate.Layout.StartsWith("GX matrix-selector rigid palette",StringComparison.Ordinal);
                    }
                    catch(InvalidDataException) { }
                }

                // A BinMesh-vs-skin conflict stays unresolved. Neither evidence source
                // is allowed to silently override contradictory evidence from the other.
                if(plainBin&&!selectedBin&&!matrixEvidence)
                {
                    decoded=plain;
                    decoded.LayoutEvidence="BinMesh split corner counts uniquely match no-selector layout";
                }
                else if(selectedBin&&!plainBin)
                {
                    decoded=selected;
                    decoded.LayoutEvidence="BinMesh split corner counts uniquely match selector layout";
                }
                else if(matrixEvidence&&plainBin==selectedBin)
                {
                    decoded=selected;
                    decoded.LayoutEvidence="Validated multi-bone GX matrix-selector rigid palette";
                }
                else if(plainBin&&!selectedBin&&matrixEvidence)
                    throw new InvalidDataException("Ambiguous GX corner layout: conflicting BinMesh and Skin evidence. "+
                        CandidateSummary(plain,selected,sections,splits,binTotal,plainBin,selectedBin,matrixEvidence));
                else
                {
                    bool exact=EqualGeometry(plain,selected,false);
                    bool equivalent=exact||EquivalentGeometryByPermutation(plain,selected,false);
                    if(!equivalent)
                    {
                        int preferred=-1;
                        bool sibling=false;
                        // Contextual inference is limited to independently valid, identically
                        // described rigid single-bone geometries with matching primitive types.
                        if(!HasRecovery(plain)&&!HasRecovery(selected)&&plainBin&&selectedBin)
                        {
                            if(recovery.Mode==GxAmbiguityMode.ConsistentSiblingEvidence&&useVotes&&
                                keyBase!=null&&plain.PrimitiveMask==selected.PrimitiveMask&&
                                selected.SelectorNonRowCount==0&&selected.SelectorMax==0&&
                                ValidRigidSkin(r,skins[0],vertices,selected,splits.Count))
                            {
                                preferred=recovery.Votes.Resolve(keyBase+"|"+plain.PrimitiveMask);
                                sibling=preferred>=0;
                            }
                            else if(recovery.Mode==GxAmbiguityMode.PreferSelector) preferred=1;
                            else if(recovery.Mode==GxAmbiguityMode.PreferNoSelector) preferred=0;
                        }
                        if(preferred<0)
                            throw new InvalidDataException("Ambiguous GX corner layout. "+
                                CandidateSummary(plain,selected,sections,splits,binTotal,plainBin,selectedBin,matrixEvidence));
                        decoded=preferred==0?plain:selected;
                        decoded.LayoutEvidence=(sibling?"Consistent sibling GX evidence: ":"Explicit ambiguity preference: ")+
                            (preferred==0?"no-selector":"selector")+"; interpretation not independently verified.";
                        decoded.ContextualLayout=true;
                        // A manual preference is not proof of source skin indices. Only
                        // the independently identified rigid single-bone case follows it.
                        ambiguousSkinIndices=decodeSkin&&skin&&keyBase==null&&!EqualGeometry(plain,selected,true)&&
                            !EquivalentGeometryByPermutation(plain,selected,true);
                    }
                    else
                    {
                        if(!exact) decoded.LayoutEvidence="Equivalent GX geometry under exact vertex permutation and winding-preserving triangle mapping";
                        ambiguousSelectors=true;
                        ambiguousSkinIndices=decodeSkin&&skin&&!EqualGeometry(plain,selected,true)&&
                            !EquivalentGeometryByPermutation(plain,selected,true);
                    }
                }
            }
            if(recovery.Mode==GxAmbiguityMode.ConsistentSiblingEvidence&&!useVotes&&independent&&keyBase!=null&&
                !HasRecovery(decoded)&&decoded.TriangleEvidence==null&&MatchesBinMesh(decoded,splits,binTotal)&&
                ValidRigidSkin(r,skins[0],vertices,decoded,splits.Count))
            {
                int extra=decoded==selected?1:0;
                if(extra==0||(decoded.SelectorMax==0&&decoded.SelectorNonRowCount==0))
                    recovery.Votes.Add(keyBase+"|"+decoded.PrimitiveMask,extra);
            }
            if(decodeSkin && skin)
            {
                try
                {
                    if(skins.Count!=1) throw new InvalidDataException("Multiple Skin plugins on one geometry.");
                    if(ambiguousSkinIndices) throw new InvalidDataException("GX source position indices are ambiguous for skin weights.");
                    decoded.Skin=GameCubeSkinDecoder.ReadSkin(r,skins[0],vertices,decoded.SourcePositionIndices,
                        ambiguousSelectors||decoded.ConflictingMatrixSelectors?null:decoded.MatrixSelectors,splits.Count);
                }
                catch(InvalidDataException ex) { decoded.SkinIssue=ex.Message; }
            }
            return decoded;
        }

        static bool HasRecovery(Geometry g) => g.NormalEvidence!=null||g.CountRecoveryEvidence!=null;

        static bool ValidRigidSkin(RwImportReader r,RwImportReader.Chunk skin,int vertices,Geometry geometry,int splits)
        {
            try
            {
                var data=GameCubeSkinDecoder.ReadSkin(r,skin,vertices,geometry.SourcePositionIndices,geometry.MatrixSelectors,splits);
                return data.UsedBones.Length==1&&data.SourceWeights.Length==vertices&&
                    data.Layout.StartsWith("single-bone rigid",StringComparison.Ordinal);
            }
            catch(InvalidDataException) { return false; }
        }

        // Same clump only; do not infer from file/path names or from other archive variants.
        static string SiblingKey(RwImportReader r,List<RwImportReader.Chunk> skins,List<Section> sections,uint flags,uint binFlags,uint stamp)
        {
            if(skins.Count!=1) return null;
            try
            {
                var inner=r.At(skins[0].Start,skins[0].End);
                if(inner.Type!=1||r.U32(inner.Start,true,inner.End)!=6) return null;
                int p=inner.Start+4;
                r.Need(p,4,inner.End);
                if(r.Data[p]<1||r.Data[p+1]!=1||r.Data[p+2]!=1||r.Data[p+3]!=0) return null;
                var key=new List<string>();
                foreach(var a in sections) key.Add(a.Kind+":"+a.Stride+":"+a.IndexBytes+":"+a.DescriptorTag);
                return flags+"|"+binFlags+"|"+stamp+"|"+r.Data[p]+"|"+string.Join(",",key);
            }
            catch(InvalidDataException) { return null; }
        }

        static bool MatchesBinMesh(Geometry geometry,List<Split> splits,uint declaredTotal)
        {
            if(declaredTotal==0||geometry.SplitCornerCounts==null||geometry.SplitCornerCounts.Length!=splits.Count)
                return false;
            long sum=0;
            for(int i=0;i<splits.Count;i++)
            {
                if(splits[i].DeclaredCorners!=(uint)geometry.SplitCornerCounts[i]) return false;
                sum+=splits[i].DeclaredCorners;
            }
            return sum==declaredTotal;
        }

        static string CandidateSummary(Geometry plain,Geometry selector,List<Section> sections,List<Split> splits,uint total,
            bool plainBin,bool selectorBin,bool skinEvidence)
        {
            int count=Math.Min(splits.Count,12);
            var rows=new List<string>();
            for(int i=0;i<count;i++)
                rows.Add(i+":"+splits[i].DeclaredCorners+"/"+plain.SplitCornerCounts[i]+"/"+selector.SplitCornerCounts[i]);
            return "BinMesh total="+total+", split corners declared/plain/selector=["+string.Join(", ",rows)+
                (splits.Count>count?", ...":"")+"], BinMesh plain="+plainBin+", selector="+selectorBin+
                ", skin palette evidence="+skinEvidence+", selector positions="+(selector.MatrixSelectors?.Count??0)+
                ", selector conflicts="+selector.ConflictingMatrixSelectors+
                ", expanded vertices plain/selector="+plain.Positions.Count+"/"+selector.Positions.Count+
                ", selector bytes="+selector.SelectorCount+", non-row selector bytes="+selector.SelectorNonRowCount+", max="+selector.SelectorMax+
                ", raw triangles plain/selector="+plain.RawTriangles+"/"+selector.RawTriangles+
                ", degenerate plain/selector="+plain.DegenerateTriangles+"/"+selector.DegenerateTriangles+
                ", primitives plain/selector="+plain.PrimitiveCount+"/"+selector.PrimitiveCount+
                ", zero padding plain/selector="+plain.PaddingBytes+"/"+selector.PaddingBytes+
                ", source position coverage plain/selector="+new HashSet<int>(plain.SourcePositionIndices).Count+"/"+new HashSet<int>(selector.SourcePositionIndices).Count+
                ", attributes="+AttributeSummary(sections,plain,selector)+".";
        }

        static string AttributeSummary(List<Section> sections,Geometry plain,Geometry selector)
        {
            var output=new List<string>();
            for(int i=0;i<sections.Count;i++)
            {
                var a=sections[i];
                output.Add("0x"+a.Kind.ToString("X")+" stride="+a.Stride+" indexBytes="+a.IndexBytes+" tag=0x"+a.DescriptorTag.ToString("X2")+
                    " count="+a.Count+" range plain="+plain.AttributeMin[i]+"-"+plain.AttributeMax[i]+
                    " selector="+selector.AttributeMin[i]+"-"+selector.AttributeMax[i]);
            }
            return string.Join("; ",output);
        }

        static bool EqualGeometry(Geometry a,Geometry b,bool compareSourceIndices)
        {
            if(a.Positions.Count!=b.Positions.Count||a.Normals.Count!=b.Normals.Count||a.UV.Count!=b.UV.Count||a.UV2.Count!=b.UV2.Count||a.Colors.Count!=b.Colors.Count) return false;
            for(int i=0;i<a.Positions.Count;i++)
                if(!a.Positions[i].Equals(b.Positions[i]) ||
                   (compareSourceIndices && a.SourcePositionIndices[i]!=b.SourcePositionIndices[i])) return false;
            for(int i=0;i<a.Normals.Count;i++) if(!a.Normals[i].Equals(b.Normals[i])) return false;
            for(int i=0;i<a.UV.Count;i++) if(!a.UV[i].Equals(b.UV[i])) return false;
            for(int i=0;i<a.UV2.Count;i++) if(!a.UV2[i].Equals(b.UV2[i])) return false;
            for(int i=0;i<a.Colors.Count;i++) if(!a.Colors[i].Equals(b.Colors[i])) return false;
            for(int i=0;i<a.Indices.Length;i++)
            {
                if(a.Indices[i].Count!=b.Indices[i].Count) return false;
                for(int j=0;j<a.Indices[i].Count;j++) if(a.Indices[i][j]!=b.Indices[i][j]) return false;
            }
            return true;
        }

        // Equal vertex arrays are not the only safe equivalence. A different first
        // occurrence order can produce the same complete vertex/triangle graph.
        // Require a unique bijection of all attributes and oriented triangle
        // multisets for each material. Never weld vertices or ignore winding.
        static bool EquivalentGeometryByPermutation(Geometry a,Geometry b,bool compareSourceIndices)
        {
            int count=a.Positions.Count;
            if(count<1||count>100000||count!=b.Positions.Count||
                a.Normals.Count!=b.Normals.Count||a.UV.Count!=b.UV.Count||
                a.UV2.Count!=b.UV2.Count||a.Colors.Count!=b.Colors.Count||
                a.Indices.Length!=b.Indices.Length) return false;
            int totalIndices=0;
            for(int i=0;i<a.Indices.Length;i++)
            {
                if(a.Indices[i].Count!=b.Indices[i].Count || (a.Indices[i].Count%3)!=0) return false;
                totalIndices+=a.Indices[i].Count;
                if(totalIndices>300000) return false;
            }
            var lookup=new Dictionary<(Vector3,Vector3,Vector2,Vector2,Color32,int),int>();
            for(int i=0;i<count;i++)
            {
                var key=VertexKey(a,i,compareSourceIndices);
                if(lookup.ContainsKey(key)) return false; // ambiguous inverse mapping
                lookup.Add(key,i);
            }
            var map=new int[count]; var seen=new bool[count];
            for(int i=0;i<count;i++)
            {
                if(!lookup.TryGetValue(VertexKey(b,i,compareSourceIndices),out int j)||seen[j]) return false;
                seen[j]=true; map[i]=j;
            }
            for(int material=0;material<a.Indices.Length;material++)
            {
                var triangles=new Dictionary<(int,int,int),int>();
                var ai=a.Indices[material]; var bi=b.Indices[material];
                for(int i=0;i<ai.Count;i+=3)
                {
                    var key=OrientedTriangle(ai[i],ai[i+1],ai[i+2]);
                    triangles.TryGetValue(key,out int occurrences);
                    triangles[key]=occurrences+1;
                }
                for(int i=0;i<bi.Count;i+=3)
                {
                    var key=OrientedTriangle(map[bi[i]],map[bi[i+1]],map[bi[i+2]]);
                    if(!triangles.TryGetValue(key,out int occurrences)||occurrences==0) return false;
                    if(occurrences==1) triangles.Remove(key);
                    else triangles[key]=occurrences-1;
                }
                if(triangles.Count!=0) return false;
            }
            return true;
        }

        static (Vector3,Vector3,Vector2,Vector2,Color32,int) VertexKey(Geometry g,int i,bool source) =>
            (g.Positions[i],g.Normals.Count==0?default(Vector3):g.Normals[i],
                g.UV.Count==0?default(Vector2):g.UV[i],g.UV2.Count==0?default(Vector2):g.UV2[i],
                g.Colors.Count==0?default(Color32):g.Colors[i],source?g.SourcePositionIndices[i]:-1);

        static (int,int,int) OrientedTriangle(int a,int b,int c)
        {
            if(a<=b&&a<=c) return (a,b,c);
            if(b<=a&&b<=c) return (b,c,a);
            return (c,a,b);
        }

        static Geometry ReadLists(RwImportReader r,int body,List<Section> sections,List<Split> splits,
            MaterialInfo[] materials,int position,int expected,int extra,bool skin,uint binTotal,Recovery recovery)
        {
            var g=new Geometry { Materials=materials,Indices=new List<int>[materials.Length],HasSkin=skin };
            for(int i=0;i<g.Indices.Length;i++) g.Indices[i]=new List<int>();
            if(extra==1&&skin) g.MatrixSelectors=new Dictionary<int,int>();
            g.SplitCornerCounts=new int[splits.Count];
            g.AttributeMin=new int[sections.Count]; g.AttributeMax=new int[sections.Count];
            for(int i=0;i<sections.Count;i++) { g.AttributeMin[i]=int.MaxValue; g.AttributeMax[i]=-1; }
            bool onlyStripDegenerates=true;
            var lookup=new Dictionary<string,int>();
            int triangleCount=0, cornerBudget=0;
            for(int splitIndex=0;splitIndex<splits.Count;splitIndex++)
            {
                var split=splits[splitIndex];
                int p=body+split.Offset, end=p+split.Size;
                while(p<end)
                {
                    int op=r.Data[p++];
                    if(op==0) { g.PaddingBytes++; continue; }
                    g.PrimitiveCount++;
                    if(op!=0x98 && op!=0x90 && op!=0xA0) throw new InvalidDataException("Unsupported GX primitive 0x"+op.ToString("X")+" in split "+splitIndex+" @0x"+(p-1).ToString("X"));
                    g.PrimitiveMask|=op==0x98?1:op==0x90?2:4;
                    int count=r.U16(p,end); p+=2;
                    if(count<3 || (op==0x90 && count%3!=0) || (cornerBudget+=count)>1500000)
                        throw new InvalidDataException("Invalid GX corner count.");
                    g.SplitCornerCounts[splitIndex]+=count;
                    var ids=new int[count]; var positions=new int[count];
                    for(int i=0;i<count;i++)
                    {
                        r.Need(p,extra,end);
                        int selector=extra==1?r.Data[p]:-1;
                        p+=extra;
                        if(extra==1)
                        {
                            g.SelectorCount++;
                            if(selector%3!=0) g.SelectorNonRowCount++;
                            g.SelectorMax=Math.Max(g.SelectorMax,selector);
                        }
                        var values=new int[sections.Count];
                        for(int j=0;j<sections.Count;j++)
                        {
                            var a=sections[j]; r.Need(p,a.IndexBytes,end);
                            int v=a.IndexBytes==1?r.Data[p]:r.U16(p,end); p+=a.IndexBytes;
                            if(v>=a.Count) throw new InvalidDataException("GX attribute index out of bounds: split "+splitIndex+", attribute 0x"+a.Kind.ToString("X")+", index "+v+", limit "+a.Count+".");
                            values[j]=v;
                            g.AttributeMin[j]=Math.Min(g.AttributeMin[j],v);
                            g.AttributeMax[j]=Math.Max(g.AttributeMax[j],v);
                        }
                        positions[i]=values[position];
                        if(g.MatrixSelectors!=null)
                        {
                            if(g.MatrixSelectors.TryGetValue(positions[i],out int prior))
                            {
                                if(prior!=selector) g.ConflictingMatrixSelectors=true;
                            }
                            else g.MatrixSelectors.Add(positions[i],selector);
                        }
                        string key=string.Join(",",values);
                        if(!lookup.TryGetValue(key,out int id))
                        {
                            id=g.Positions.Count; lookup.Add(key,id);
                            g.SourcePositionIndices.Add(values[position]);
                            for(int j=0;j<sections.Count;j++)
                            {
                                var a=sections[j]; int at=body+a.Offset+values[j]*a.Stride, stop=at+a.Stride;
                                try
                                {
                                    switch(a.Kind)
                                    {
                                        case 9:g.Positions.Add(r.Vec3(at,false,stop));break;
                                        case 10:
                                            try { g.Normals.Add(r.Vec3(at,false,stop)); }
                                            catch(InvalidDataException ex) when(recovery.Normals&&ex.Message.StartsWith("Non-finite coordinate",StringComparison.Ordinal))
                                            { g.InvalidNormals++; g.Normals.Add(Vector3.zero); }
                                            break;
                                        case 11:g.Colors.Add(new Color32(r.Data[at],r.Data[at+1],r.Data[at+2],r.Data[at+3]));break;
                                        case 13:g.UV.Add(new Vector2(r.Float(at,false,stop),1-r.Float(at+4,false,stop)));break;
                                        case 14:g.UV2.Add(new Vector2(r.Float(at,false,stop),1-r.Float(at+4,false,stop)));break;
                                    }
                                }
                                catch(InvalidDataException ex)
                                {
                                    throw new InvalidDataException("GX attribute 0x"+a.Kind.ToString("X")+
                                        ", split "+splitIndex+", source index "+values[j]+"/"+a.Count+
                                        ", stride "+a.Stride+", index bytes "+a.IndexBytes+", element @0x"+
                                        at.ToString("X")+": "+ex.Message,ex);
                                }
                            }
                        }
                        ids[i]=id;
                    }
                    int step=op==0x90?3:1;
                    for(int i=0;i+2<count;i+=step)
                    {
                        int a=op==0xA0?0:i, b=i+1, c=i+2;
                        if(op==0x98 && (i&1)!=0) { int temp=a; a=b; b=temp; }
                        g.RawTriangles++;
                        if(positions[a]==positions[b]||positions[b]==positions[c]||positions[a]==positions[c])
                        {
                            g.DegenerateTriangles++;
                            if(op!=0x98) onlyStripDegenerates=false;
                            continue;
                        }
                        if(++triangleCount>500000) throw new InvalidDataException("Triangle limit exceeded.");
                        g.Indices[split.Material].Add(ids[a]); g.Indices[split.Material].Add(ids[b]); g.Indices[split.Material].Add(ids[c]);
                    }
                }
            }
            if(triangleCount==0 || triangleCount!=expected)
            {
                bool binMatches=MatchesBinMesh(g,splits,binTotal);
                if(triangleCount>0 && g.DegenerateTriangles>0 && onlyStripDegenerates &&
                    g.RawTriangles==expected && binMatches)
                    g.TriangleEvidence="Declared "+expected+" equals raw strip triangles; "+g.DegenerateTriangles+
                        " repeated-position strip degenerates omitted; BinMesh split/total corner counts match.";
                else if(recovery.Counts && triangleCount>0 && expected>0 && triangleCount<expected &&
                    (long)(expected-triangleCount)*100<=5L*expected && onlyStripDegenerates && g.DegenerateTriangles>0)
                {
                    // This is recovery, not an exact match: retain only triangles
                    // actually contained in the fully bounded display list.
                    g.CountRecoveryEvidence="Recovered display list with triangle-count discrepancy: decoded="+triangleCount+
                        ", declared="+expected+", raw="+g.RawTriangles+", degenerate="+g.DegenerateTriangles+
                        ", BinMesh exact="+binMatches+". No missing triangles reconstructed.";
                }
                else
                    throw new InvalidDataException("Decoded triangle count "+triangleCount+" differs from declared "+expected+
                        "; raw="+g.RawTriangles+", degenerate="+g.DegenerateTriangles+
                        ", only strip degenerates="+onlyStripDegenerates+", BinMesh exact="+binMatches+".");
            }
            if(g.InvalidNormals>0)
            {
                g.Normals.Clear();
                g.NormalEvidence="Invalid normal attribute: "+g.InvalidNormals+
                    " non-finite expanded normals; recalculate normals from validated positions/triangles.";
            }
            return g;
        }
    }
}
