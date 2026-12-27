using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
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
            public string LayoutEvidence, TriangleEvidence;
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

        public static Model Decode(byte[] data,bool decodeSkin=false)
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
                if(decodeSkin && frameExtensions.Count==count)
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
                else if(decodeSkin) frame.HAnimIssue="Frame extensions cannot be associated unambiguously.";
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
            long cornerTotal=0,skinSourceTotal=0;
            foreach(var c in r.Children(gl))
                if(c.Type==0x0F)
                {
                    var g=ReadGeometryWithContext(r,c,decodeSkin,model.Geometries.Count);
                    cornerTotal+=g.Positions.Count;
                    if(cornerTotal>2000000) throw new InvalidDataException("Model vertex budget exceeded.");
                    if(g.Skin!=null)
                    {
                        skinSourceTotal+=g.Skin.SourceWeights.Length;
                        if(skinSourceTotal>2000000)
                        {
                            g.Skin=null;
                            g.SkinIssue="Model source skin weight budget exceeded.";
                        }
                    }
                    model.Geometries.Add(g);
                }
            if(model.Geometries.Count!=geomCount) throw new InvalidDataException("Geometry list count mismatch.");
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
            public int Declared, Checked, Valid, Failed, SkinFallbacks, EvidenceResolved, StripBudgetMatches, SplitFooterMatches;
            public bool Truncated;
            public readonly List<string> Issues=new List<string>();
        }

        // Read-only diagnostic: validate every bounded geometry independently.
        // Never creates Unity assets, never returns mesh data, and retains only issue summaries.
        public static GeometryAudit AuditGeometryLayouts(byte[] data,bool checkSkin=true,int maximumGeometries=4096)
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
            foreach(var c in chunks)
            {
                if(c.Type!=0x0F) continue;
                if(audit.Checked>=maximumGeometries) { audit.Truncated=true; break; }
                int index=audit.Checked++;
                try
                {
                    var geometry=ReadGeometryWithContext(r,c,checkSkin,index);
                    audit.Valid++;
                    if(!string.IsNullOrEmpty(geometry.LayoutEvidence)) audit.EvidenceResolved++;
                    if(!string.IsNullOrEmpty(geometry.TriangleEvidence)) audit.StripBudgetMatches++;
                    if(geometry.Skin!=null&&geometry.Skin.Layout.IndexOf("validated split footer",StringComparison.Ordinal)>=0) audit.SplitFooterMatches++;
                    if(checkSkin&&geometry.HasSkin&&geometry.Skin==null)
                    {
                        audit.SkinFallbacks++;
                        if(audit.Issues.Count<80) audit.Issues.Add("Geometry "+index+" skin: "+geometry.SkinIssue);
                    }
                }
                catch(InvalidDataException ex)
                {
                    audit.Failed++;
                    if(audit.Issues.Count<80) audit.Issues.Add(ex.Message);
                }
                catch(OverflowException ex)
                {
                    audit.Failed++;
                    if(audit.Issues.Count<80) audit.Issues.Add("Geometry "+index+" numeric overflow: "+ex.Message);
                }
            }
            return audit;
        }

        static Geometry ReadGeometryWithContext(RwImportReader r,RwImportReader.Chunk c,bool decodeSkin,int index)
        {
            try { return ReadGeometry(r,c,decodeSkin); }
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

        static Geometry ReadGeometry(RwImportReader r,RwImportReader.Chunk c,bool decodeSkin)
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
            try { plain=ReadLists(r,body,sections,splits,mat,posIndex,triangles,0,skin,binTotal); }
            catch(InvalidDataException e) { plainFailure=e.Message; }
            try { selected=ReadLists(r,body,sections,splits,mat,posIndex,triangles,1,skin,binTotal); }
            catch(InvalidDataException e) { selectorFailure=e.Message; }

            Geometry decoded=plain??selected;
            bool ambiguousSkinIndices=false,ambiguousSelectors=false;
            if(decoded==null)
                throw new InvalidDataException("Unsupported GX display list: no-selector: "+plainFailure+
                    " | selector: "+selectorFailure);
            if(plain!=null&&selected!=null && (plain.TriangleEvidence==null)!=(selected.TriangleEvidence==null))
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
                    if(!exact && !EquivalentGeometryByPermutation(plain,selected,false))
                        throw new InvalidDataException("Ambiguous GX corner layout. "+
                            CandidateSummary(plain,selected,sections,splits,binTotal,plainBin,selectedBin,matrixEvidence));
                    if(!exact) decoded.LayoutEvidence="Equivalent GX geometry under exact vertex permutation and winding-preserving triangle mapping";
                    ambiguousSelectors=true;
                    ambiguousSkinIndices=decodeSkin&&skin&&!EqualGeometry(plain,selected,true)&&
                        !EquivalentGeometryByPermutation(plain,selected,true);
                }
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
            MaterialInfo[] materials,int position,int expected,int extra,bool skin,uint binTotal)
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
                                        case 10:g.Normals.Add(r.Vec3(at,false,stop));break;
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
                else
                    throw new InvalidDataException("Decoded triangle count "+triangleCount+" differs from declared "+expected+
                        "; raw="+g.RawTriangles+", degenerate="+g.DegenerateTriangles+
                        ", only strip degenerates="+onlyStripDegenerates+", BinMesh exact="+binMatches+".");
            }
            return g;
        }
    }
}
