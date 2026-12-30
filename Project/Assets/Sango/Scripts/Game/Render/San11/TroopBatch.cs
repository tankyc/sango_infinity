using UnityEngine;
using UnityEngine.Rendering;

namespace Sango.Render
{
    // Fixed arrays also keep the property block capacity stable as casualties reduce count.
    internal sealed class TroopBatch
    {
        readonly Matrix4x4[] transforms;
        readonly Vector4[] frames, colors;
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        static readonly int Frame = Shader.PropertyToID("_Frame");
        static readonly int Tint = Shader.PropertyToID("_Tint");
        int count;
        TroopBatch overflow;

        internal TroopBatch(int capacity)
        {
            transforms = new Matrix4x4[capacity];
            frames = new Vector4[capacity];
            colors = new Vector4[capacity];
        }

        internal void Put(Matrix4x4 transform, Vector4 frame, Color color)
        {
            if (count == transforms.Length)
            {
                overflow ??= new TroopBatch(transforms.Length);
                overflow.Put(transform,frame,color);
                return;
            }
            transforms[count] = transform;
            frames[count] = frame;
            colors[count++] = color;
        }

        internal void Flush(Mesh quad, Material material, Camera camera, int layer)
        {
            int n = count;
            count = 0;
            if (n == 0) return;
            if (!camera || !material || !quad)
            {
                overflow?.Flush(quad,material,camera,layer);
                return;
            }
            layer = MapLayers.TroopVisual(layer);
            if (SystemInfo.supportsInstancing && material.enableInstancing)
            {
                block.SetVectorArray(Frame, frames);
                block.SetVectorArray(Tint, colors);
                Graphics.DrawMeshInstanced(quad, 0, material, transforms, n, block,
                    ShadowCastingMode.Off, false, layer, camera, LightProbeUsage.Off);
            }
            else
            {
                for (int i = 0; i < n; ++i)
                {
                    block.SetVector(Frame, frames[i]);
                    block.SetVector(Tint, colors[i]);
                    Graphics.DrawMesh(quad, transforms[i], material, layer, camera, 0, block,
                        ShadowCastingMode.Off, false);
                }
            }
            overflow?.Flush(quad,material,camera,layer);
        }
    }
}
