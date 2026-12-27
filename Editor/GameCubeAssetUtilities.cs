using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    internal static class GameCubeAssetUtilities
    {
        // Uniform change of coordinate units: S * M * inverse(S) preserves the
        // rotation/scale block and multiplies only translations. Using the same
        // operation on inverse binds keeps the rest-space skin validation valid.
        internal static void ApplyUnitScale(GameCubeMeshDecoder.Model model, float scale)
        {
            if(float.IsNaN(scale)||float.IsInfinity(scale)||scale<0.000001f||scale>1000000f)
                throw new InvalidDataException("Model scale must be finite and between 0.000001 and 1000000.");
            if(scale==1f) return;

            foreach(var frame in model.Frames)
                frame.Local=ScaleTranslation(frame.Local,scale);
            foreach(var geometry in model.Geometries)
            {
                for(int i=0;i<geometry.Positions.Count;i++)
                    geometry.Positions[i]=ScalePosition(geometry.Positions[i],scale);
                if(geometry.Skin!=null)
                    for(int i=0;i<geometry.Skin.InverseBindMatrices.Length;i++)
                        geometry.Skin.InverseBindMatrices[i]=ScaleTranslation(geometry.Skin.InverseBindMatrices[i],scale);
            }
        }

        static Vector3 ScalePosition(Vector3 position,float scale)
        {
            Vector3 value=position*scale;
            if(float.IsNaN(value.x)||float.IsNaN(value.y)||float.IsNaN(value.z)||
               float.IsInfinity(value.x)||float.IsInfinity(value.y)||float.IsInfinity(value.z))
                throw new InvalidDataException("Model scale overflows a source position or matrix translation.");
            return value;
        }

        static Matrix4x4 ScaleTranslation(Matrix4x4 matrix,float scale)
        {
            Vector3 position=ScalePosition(new Vector3(matrix.m03,matrix.m13,matrix.m23),scale);
            matrix.m03=position.x; matrix.m13=position.y; matrix.m23=position.z;
            return matrix;
        }

        internal static void SetTransform(Transform t, Matrix4x4 m, bool mirror)
        {
            if (mirror)
            {
                var flip = Matrix4x4.Scale(new Vector3(-1, 1, 1));
                m = flip * m * flip;
            }
            Vector3 x = m.GetColumn(0), y = m.GetColumn(1), z = m.GetColumn(2);
            Vector3 scale = new Vector3(x.magnitude, y.magnitude, z.magnitude);
            if (scale.x < 1e-7f || scale.y < 1e-7f || scale.z < 1e-7f)
                throw new InvalidDataException("Degenerate frame matrix.");
            x /= scale.x; y /= scale.y; z /= scale.z;
            if (Mathf.Abs(Vector3.Dot(x, y)) > 0.001f || Mathf.Abs(Vector3.Dot(y, z)) > 0.001f || Mathf.Abs(Vector3.Dot(z, x)) > 0.001f)
                throw new InvalidDataException("Frame contains shear that cannot be represented by Unity Transform.");
            if (Vector3.Dot(Vector3.Cross(x, y), z) < 0) { scale.x = -scale.x; x = -x; }
            t.localPosition = m.GetColumn(3); t.localRotation = Quaternion.LookRotation(z, y); t.localScale = scale;
        }

        internal static Material MakeMaterial(GameCubeMeshDecoder.MaterialInfo info, Texture2D texture)
        {
            string pipeline = GraphicsSettings.currentRenderPipeline?.GetType().Name ?? "";
            Shader shader = pipeline.Contains("Universal") ? Shader.Find("Universal Render Pipeline/Lit") :
                pipeline.Contains("HDRender") ? Shader.Find("HDRP/Lit") : Shader.Find("Standard");
            if (shader == null) throw new InvalidOperationException("No supported Lit shader found for current render pipeline.");
            var m = new Material(shader);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", info.Color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", info.Color);
            if (texture != null)
            {
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", texture);
                if (m.HasProperty("_BaseColorMap")) m.SetTexture("_BaseColorMap", texture);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", texture);
            }
            return m;
        }
    }
}
