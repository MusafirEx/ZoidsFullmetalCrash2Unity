using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    /// <summary>
    /// Optional strict native skin binding. A candidate is usable only when the source
    /// bone IDs and inverse bind matrices agree with the imported frame transforms.
    /// </summary>
    public static class GameCubeSkinBinding
    {
        sealed class Candidate
        {
            public Transform[] Bones;
            public Transform HierarchyRoot;
            public Transform SourceSpace;
            public string SpaceName;
        }

        static bool Close(Matrix4x4 a, Matrix4x4 b)
        {
            for (int i = 0; i < 16; i++)
            {
                float x = a[i], y = b[i];
                if (float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y) ||
                    Mathf.Abs(x - y) > 0.001f + 0.0001f * Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)))
                    return false;
            }
            return true;
        }

        static Matrix4x4[] ConvertedBindposes(GameCubeSkinDecoder.SkinData skin, bool mirrorX)
        {
            var output = (Matrix4x4[])skin.InverseBindMatrices.Clone();
            if (mirrorX)
            {
                var flip = Matrix4x4.Scale(new Vector3(-1f, 1f, 1f));
                for (int i = 0; i < output.Length; i++) output[i] = flip * output[i] * flip;
            }
            return output;
        }

        static bool Consistent(Transform[] bones, int[] usedBones, Matrix4x4[] bindposes, Transform source)
        {
            Matrix4x4 expected = source.localToWorldMatrix;
            foreach (int i in usedBones)
                if (!Close(bones[i].localToWorldMatrix * bindposes[i], expected)) return false;
            return true;
        }

        static Transform[] MapBones(GameCubeMeshDecoder.Model model, Transform[] frames, int hierarchyIndex, int boneCount)
        {
            var hierarchy = model.Frames[hierarchyIndex];
            if (hierarchy.HAnimNodeIds == null || hierarchy.HAnimNodeIds.Length != boneCount) return null;
            var root = frames[hierarchyIndex];
            var idMap = new Dictionary<int, Transform>();
            for (int i = 0; i < model.Frames.Count; i++)
            {
                var f = model.Frames[i];
                if (!f.HAnimId.HasValue || (frames[i] != root && !frames[i].IsChildOf(root))) continue;
                int id = f.HAnimId.Value;
                // A duplicated ID inside this hierarchy cannot be resolved unambiguously.
                if (idMap.ContainsKey(id)) idMap[id] = null;
                else idMap.Add(id, frames[i]);
            }
            var bones = new Transform[boneCount];
            for (int i = 0; i < bones.Length; i++)
            {
                if (!idMap.TryGetValue(hierarchy.HAnimNodeIds[i], out var bone) || bone == null)
                    return null;
                bones[i] = bone;
            }
            return bones;
        }

        static Candidate FindCandidate(GameCubeMeshDecoder.Model model, GameCubeSkinDecoder.SkinData skin,
            Matrix4x4[] bindposes, Transform[] frames, Transform atomicFrame, Transform modelRoot, out string reason)
        {
            Candidate result = null;
            int considered = 0, mapped = 0;
            foreach (var f in model.Frames)
                if (f.HAnimNodeIds != null && ++considered > 64)
                {
                    reason = "HAnim hierarchy candidate budget exceeded.";
                    return null;
                }
            for (int i = 0; i < model.Frames.Count; i++)
            {
                Transform[] bones = MapBones(model, frames, i, skin.BoneCount);
                if (bones == null) continue;
                mapped++;
                var hierarchyRoot = frames[i];
                Transform source;
                string space;
                // Test known coordinate spaces against the inverse binds. Never choose a space
                // from the number of weights, relative file names or bone order alone.
                if (Consistent(bones, skin.UsedBones, bindposes, atomicFrame))
                { source = atomicFrame; space = "atomic"; }
                else if (Consistent(bones, skin.UsedBones, bindposes, modelRoot))
                { source = modelRoot; space = "clump"; }
                else if (Consistent(bones, skin.UsedBones, bindposes, hierarchyRoot))
                { source = hierarchyRoot; space = "HAnim root"; }
                else continue;
                if (result != null)
                {
                    reason = "Multiple HAnim hierarchies match this skin; binding would be ambiguous.";
                    return null;
                }
                result = new Candidate { Bones = bones, HierarchyRoot = hierarchyRoot, SourceSpace = source, SpaceName = space };
            }
            reason = result != null ? "" : mapped == 0 ?
                "No complete unique HAnim ID-to-bone-index mapping matches the native Skin bone count." :
                "Inverse bind matrices do not match the atomic, clump or HAnim-root rest transforms.";
            if(result==null && mapped==0)
                foreach(var frame in model.Frames)
                    if(!string.IsNullOrEmpty(frame.HAnimIssue))
                    {
                        reason+=" "+frame.HAnimIssue;
                        break;
                    }
            return result;
        }

        /// <summary>
        /// Attach a skinned renderer only after validation; otherwise leave the object ready
        /// for the caller's existing static MeshFilter/MeshRenderer path.
        /// </summary>
        public static bool TryApply(GameCubeMeshDecoder.Model model, GameCubeMeshDecoder.Geometry geometry,
            Mesh mesh, Transform[] frames, Transform modelRoot, int atomicFrame, GameObject atomicObject,
            Material[] materials, bool mirrorX, out string reason)
        {
            reason = geometry.SkinIssue ?? "No decoded supported Skin plugin.";
            var skin = geometry.Skin;
            if (skin == null) return false;
            if(skin.BoneCount<1 || skin.InverseBindMatrices==null || skin.InverseBindMatrices.Length!=skin.BoneCount ||
               skin.UsedBones==null || skin.UsedBones.Length==0 || skin.SourceWeights==null)
            { reason="Incomplete native Skin data."; return false; }
            foreach(int i in skin.UsedBones)
                if(i<0 || i>=skin.BoneCount) { reason="Invalid used-bone index."; return false; }
            if (frames == null || frames.Length != model.Frames.Count || modelRoot == null ||
                atomicFrame < 0 || atomicFrame >= frames.Length || frames[atomicFrame] == null ||
                atomicObject == null || mesh == null || geometry.SourcePositionIndices.Count != mesh.vertexCount)
            {
                reason = "Input mesh/frame references are incomplete.";
                return false;
            }
            var bindposes = ConvertedBindposes(skin, mirrorX);
            var c = FindCandidate(model, skin, bindposes, frames, frames[atomicFrame], modelRoot, out reason);
            if (c == null) return false;

            var t = atomicObject.transform;
            Vector3 previousPosition = t.localPosition, previousScale = t.localScale;
            Quaternion previousRotation = t.localRotation;
            SkinnedMeshRenderer renderer = null;
            try
            {
                // Keep the atomic parent association. If the verified source space is clump
                // or HAnim-root relative, express it as a local TRS under the original parent.
                Matrix4x4 targetLocal = t.parent == null ? c.SourceSpace.localToWorldMatrix :
                    t.parent.worldToLocalMatrix * c.SourceSpace.localToWorldMatrix;
                GameCubeAssetUtilities.SetTransform(t, targetLocal, false);
                if (!Close(t.localToWorldMatrix, c.SourceSpace.localToWorldMatrix))
                    throw new InvalidDataException("Verified skin space cannot be represented as an atomic Transform.");

                var weights = GameCubeSkinDecoder.ExpandWeights(skin, geometry.SourcePositionIndices);
                mesh.bindposes = bindposes;
                mesh.boneWeights = weights;

                renderer = atomicObject.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.bones = c.Bones;
                renderer.rootBone = c.HierarchyRoot;
                renderer.sharedMaterials = materials;
                renderer.quality = SkinQuality.Bone4;
                // Experimental rig: prefer correct visibility while animation/bounds are not decoded.
                renderer.updateWhenOffscreen = true;
                renderer.localBounds = mesh.bounds;
                reason = "Bound " + skin.BoneCount + " bones in " + c.SpaceName + " space; " +
                    (skin.Layout ?? "standard") + ", position weights " + skin.SourceWeights.Length + "/" +
                    skin.DeclaredPositionCount + ".";
                return true;
            }
            catch (Exception ex)
            {
                if (renderer != null) Object.DestroyImmediate(renderer);
                t.localPosition = previousPosition; t.localRotation = previousRotation; t.localScale = previousScale;
                reason = "Skin renderer not created: " + ex.Message;
                return false;
            }
        }
    }
}
