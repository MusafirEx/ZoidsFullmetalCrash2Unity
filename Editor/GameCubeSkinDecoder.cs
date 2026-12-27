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

        internal static SkinData ReadSkin(RwImportReader r, RwImportReader.Chunk plugin, int sourceVertexCount)
        {
            var inner = r.At(plugin.Start, plugin.End);
            if (inner.Type != 1 || r.U32(inner.Start, true, inner.End) != 6)
                throw new InvalidDataException("Skin native platform is not GameCube.");
            int p = inner.Start + 4;
            r.Need(p, 4, inner.End);
            int bones = r.Data[p], used = r.Data[p + 1], weights = r.Data[p + 2];
            if (bones < 1 || used < 1 || used > bones || weights < 1 || weights > 4 ||
                sourceVertexCount < 1 || sourceVertexCount > 1000000)
                throw new InvalidDataException("Unsupported native Skin counts.");
            int indexBytes = used > 1 ? checked(sourceVertexCount * weights) : 0;
            int expected = checked(4 + used + indexBytes * 2 + bones * 64);
            r.Need(p, expected, inner.End);
            // Permit a short zero-filled alignment tail; reject any unknown nonzero trailing layout.
            if (inner.End - p - expected > 31 || plugin.End - inner.End > 31)
                throw new InvalidDataException("Unrecognized trailing native Skin data.");
            for (int i = p + expected; i < plugin.End; i++)
                if (r.Data[i] != 0) throw new InvalidDataException("Unsupported native Skin trailing data.");

            var result = new SkinData
            {
                BoneCount = bones,
                UsedBones = new int[used],
                SourceWeights = new BoneWeight[sourceVertexCount],
                InverseBindMatrices = new Matrix4x4[bones]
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
            int weightStart = indices + indexBytes;
            if (used == 1)
            {
                var rigid = new BoneWeight { boneIndex0 = result.UsedBones[0], weight0 = 1f };
                for (int i = 0; i < sourceVertexCount; i++) result.SourceWeights[i] = rigid;
            }
            else
            {
                // This native layout encodes source-position influences as byte indices and
                // fixed-point weights with 128 representing 1.0. Validate quantization and normalize.
                var ids = new int[4];
                var values = new int[4];
                for (int vertex = 0; vertex < sourceVertexCount; vertex++)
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

            int matrices = weightStart + indexBytes;
            for (int i = 0; i < bones; i++)
            {
                // RenderWare RwMatrix stores four vectors in sequence, with fourth words
                // reserved for flags/padding. Unity takes basis vectors as matrix columns.
                var matrix = Matrix4x4.identity;
                for (int col = 0; col < 4; col++)
                {
                    Vector3 v = r.Vec3(matrices + i * 64 + col * 16, false, inner.End);
                    matrix.SetColumn(col, new Vector4(v.x, v.y, v.z, col == 3 ? 1f : 0f));
                }
                float det = matrix.determinant;
                if (usedMap[i] && (float.IsNaN(det) || float.IsInfinity(det) || Mathf.Abs(det) < 1e-8f))
                    throw new InvalidDataException("Used bone has a singular inverse bind matrix.");
                result.InverseBindMatrices[i] = matrix;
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
