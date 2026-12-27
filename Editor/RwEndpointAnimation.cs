using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    // Generic, bounded RenderWare endpoint reader; no assumption about track-to-bone order.
    public static class RwEndpointAnimation
    {
        public const int MaxTracks = 4096;
        public const int MaxBytes = 12 + 20 + MaxTracks * 2 * 36;
        public struct Pose { public Quaternion Rotation; public Vector3 Position; }
        public struct Track { public Pose Start, End; }
        public sealed class Data
        {
            public float Duration;
            public Track[] Tracks;
        }
        public static Data Read(byte[] bytes)
        {
            if(bytes==null||bytes.Length>MaxBytes) throw new InvalidDataException("Endpoint animation byte budget exceeded.");
            var r=new RwImportReader(bytes);
            var c=r.Root(0x1B);
            r.Need(c.Start,20,c.End);
            if(r.U32(c.Start,true,c.End)!=0x100||r.U32(c.Start+4,true,c.End)!=1||r.U32(c.Start+12,true,c.End)!=0)
                throw new InvalidDataException("Not a supported version 0x100 type-1 animation with zero flags.");
            int count=r.Int(c.Start+8,true,c.End);
            if(count<2||count>2*MaxTracks||(count&1)!=0||c.Size!=20+count*36)
                throw new InvalidDataException("Unsupported endpoint record count or byte budget.");
            float duration=r.Float(c.Start+16,true,c.End);
            if(duration<0.000001f) throw new InvalidDataException("Invalid animation duration.");
            var poses=new Pose[count];
            var links=new uint[count];
            var starts=new List<int>();
            var ends=new List<int>();
            for(int i=0;i<count;i++)
            {
                int p=c.Start+20+i*36;
                float time=r.Float(p,true,c.End);
                if(time==0) starts.Add(i);
                else if(time==duration) ends.Add(i);
                else throw new InvalidDataException("Not a two-endpoint animation; intermediate or invalid key times.");
                var q=new Quaternion(r.Float(p+4,true,c.End),r.Float(p+8,true,c.End),r.Float(p+12,true,c.End),r.Float(p+16,true,c.End));
                float norm=Quaternion.Dot(q,q);
                if(float.IsNaN(norm)||float.IsInfinity(norm)||Mathf.Abs(norm-1f)>0.02f)
                    throw new InvalidDataException("Non-unit endpoint quaternion.");
                poses[i]=new Pose { Rotation=q.normalized,Position=r.Vec3(p+20,true,c.End) };
                links[i]=r.U32(p+32,true,c.End);
            }
            if(starts.Count!=count/2||ends.Count!=count/2) throw new InvalidDataException("Endpoint counts differ.");
            var startSet=new HashSet<int>(starts);
            var endForStart=new Dictionary<int,int>();
            foreach(int end in ends)
            {
                uint offset=links[end];
                if(offset%36!=0||offset/36>=(uint)count||!startSet.Contains((int)(offset/36))||
                    endForStart.ContainsKey((int)(offset/36)))
                    throw new InvalidDataException("End-to-start byte-offset links are not a one-to-one mapping.");
                endForStart.Add((int)(offset/36),end);
            }
            // The start-record links can be a different representation; no inference from them.
            return new Data { Duration=duration,Tracks=starts.Select(s=>new Track { Start=poses[s],End=poses[endForStart[s]] }).ToArray() };
        }
        static Pose ConvertPose(Pose pose,float scale,bool mirror)
        {
            pose.Position*=scale;
            if(mirror)
            {
                pose.Position.x=-pose.Position.x;
                pose.Rotation=new Quaternion(pose.Rotation.x,-pose.Rotation.y,-pose.Rotation.z,pose.Rotation.w);
            }
            var v=pose.Position;
            if(float.IsNaN(v.x)||float.IsNaN(v.y)||float.IsNaN(v.z)||float.IsInfinity(v.x)||float.IsInfinity(v.y)||float.IsInfinity(v.z))
                throw new InvalidDataException("Animation position conversion overflow.");
            return pose;
        }
        static void Curve(AnimationClip clip,string path,string property,float a,float b,float duration)
        {
            AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(path,typeof(Transform),property),
                AnimationCurve.Linear(0,a,duration,b));
        }

        // Caller must have independently verified that first-record order matches HAnim indices.
        internal static AnimationClip CreateClip(Data data,GameCubeMeshDecoder.Model model,Transform[] frames,
            Transform root,float modelScale,bool mirror,bool loop,string name,out int restMatches)
        {
            var hierarchies=model.Frames.Where(f=>f.HAnimNodeIds!=null&&f.HAnimNodeIds.Length==data.Tracks.Length).ToArray();
            if(hierarchies.Length!=1) throw new InvalidDataException("No unique HAnim hierarchy with the endpoint track count.");
            var ids=hierarchies[0].HAnimNodeIds;
            if(ids.Distinct().Count()!=ids.Length) throw new InvalidDataException("Duplicate HAnim node identifiers.");
            var paths=new string[ids.Length];
            var indices=new int[ids.Length];
            var usedPaths=new HashSet<string>(StringComparer.Ordinal);
            for(int i=0;i<ids.Length;i++)
            {
                var matches=Enumerable.Range(0,model.Frames.Count).Where(j=>model.Frames[j].HAnimId==ids[i]).ToArray();
                if(matches.Length!=1) throw new InvalidDataException("HAnim node does not map to exactly one frame.");
                int index=matches[0];
                if(frames[index]==null||!frames[index].IsChildOf(root)) throw new InvalidDataException("Animation frame lies outside the model.");
                string path=AnimationUtility.CalculateTransformPath(frames[index],root);
                if(string.IsNullOrEmpty(path)||root.Find(path)!=frames[index]||!usedPaths.Add(path))
                    throw new InvalidDataException("Animation frame path is ambiguous.");
                paths[i]=path; indices[i]=index;
            }
            var clip=new AnimationClip { name=name,frameRate=30,legacy=false,wrapMode=loop?WrapMode.Loop:WrapMode.Once };
            restMatches=0;
            try
            {
                for(int i=0;i<ids.Length;i++)
                {
                    var a=ConvertPose(data.Tracks[i].Start,modelScale,mirror);
                    var b=ConvertPose(data.Tracks[i].End,modelScale,mirror);
                    var frame=frames[indices[i]];
                    if(Vector3.Distance(a.Position,frame.localPosition)<=0.001f&&Quaternion.Angle(a.Rotation,frame.localRotation)<=0.1f)
                        restMatches++;
                    if(Quaternion.Dot(a.Rotation,b.Rotation)<0)
                        b.Rotation=new Quaternion(-b.Rotation.x,-b.Rotation.y,-b.Rotation.z,-b.Rotation.w);
                    string path=paths[i]; float t=data.Duration;
                    Curve(clip,path,"m_LocalPosition.x",a.Position.x,b.Position.x,t);
                    Curve(clip,path,"m_LocalPosition.y",a.Position.y,b.Position.y,t);
                    Curve(clip,path,"m_LocalPosition.z",a.Position.z,b.Position.z,t);
                    Curve(clip,path,"m_LocalRotation.x",a.Rotation.x,b.Rotation.x,t);
                    Curve(clip,path,"m_LocalRotation.y",a.Rotation.y,b.Rotation.y,t);
                    Curve(clip,path,"m_LocalRotation.z",a.Rotation.z,b.Rotation.z,t);
                    Curve(clip,path,"m_LocalRotation.w",a.Rotation.w,b.Rotation.w,t);
                }
                clip.EnsureQuaternionContinuity();
                var settings=AnimationUtility.GetAnimationClipSettings(clip);
                settings.loopTime=loop;
                AnimationUtility.SetAnimationClipSettings(clip,settings);
                return clip;
            }
            catch { UnityEngine.Object.DestroyImmediate(clip); throw; }
        }
    }
}
