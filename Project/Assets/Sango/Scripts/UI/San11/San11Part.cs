using System.Collections.Generic;
using UnityEngine;
using static Sango.Core.San11.Data;

namespace Sango.Core.San11
{
    // One draw per part. Keep WKMD vertices in their original space, including the
    // different matrix preceding each bone in a blended batch (44B0E0, 44AFF0).
    internal sealed class San11Part
    {
        public const int PaletteSize = 32;
        public readonly List<int> Bones = new List<int>();
        public readonly List<Matrix4x4> Local = new List<Matrix4x4>();
        public readonly List<Vector3> Positions = new List<Vector3>();
        public readonly List<Vector3> Normals = new List<Vector3>();
        public readonly List<Color32> Colors;
        public readonly List<Vector2> UV = new List<Vector2>();
        public readonly List<Vector4> Indices = new List<Vector4>();
        public readonly List<Vector4> Weights = new List<Vector4>();
        public readonly List<int> Triangles = new List<int>();
        public readonly Color32[] Pixels;
        public readonly int Width, Height;

        public San11Part(Data mesh, Data texture, int bones, int layer = -1, bool vertexColors = false)
        {
            if (vertexColors) Colors = new List<Color32>();
            Pixels = texture.Pixels(out Width, out Height, layer);
            Check(mesh.Int(8) == mesh.Length, "WKMD size");
            int groups = mesh.Int(68);
            mesh.Range(80, 80, groups);
            int table = 80 * (1 + groups);
            int batches = checked(mesh.Int(72) + mesh.Int(76));
            mesh.Range(table, 4, batches);
            var keys = new Dictionary<int, int>();
            for (int i = 0; i < batches; i++)
            {
                int batch = mesh.Int(table + 4 * i);
                mesh.Range(batch, 24);
                if (layer >= 0 && mesh.U16(batch + 6) != layer) continue;
                int flags = mesh.U16(batch + 2);
                int weights = (flags & 4) != 0 ? 3 : (flags & 2) != 0 ? 1 : 0;
                int group = mesh.Int(batch + 16), draws = mesh.Int(batch + 20);
                Check(group < groups, "WKMD group");
                mesh.Range(batch + 24, 20, draws);
                Vector4 palette = default;
                for (int j = 0; j <= weights; j++)
                {
                    int key = weights == 0 ? ~mesh.U16(batch) : mesh.U16(batch + 8 + 2 * j);
                    if (!keys.TryGetValue(key, out int index))
                    {
                        index = Bones.Count;
                        keys.Add(key, index);
                        AddMatrix(mesh, key, bones);
                    }
                    palette[j] = index;
                }

                for (int j = 0; j < draws; j++)
                    Draw(mesh, 80 * (group + 1), batch + 24 + 20 * j, weights, palette);
            }
            // Multi-image scene banks can contain unused layers (1743, image 6).
            Check(layer >= 0 || Triangles.Count > 0, "WKMD empty");
        }

        void AddMatrix(Data mesh, int key, int count)
        {
            Check(Bones.Count < PaletteSize, "WKMD palette");
            int bone = key == 0 ? -1 : ~key; // Matrix 0 is identity. Rigid keys encode ~bone.
            Matrix4x4 before = Matrix4x4.identity;
            if (key > 0)
            {
                int matrices = mesh.Int(52), size = mesh.Int(48);
                mesh.Range(matrices, 68, size);
                Check(key < size, "WKMD matrix");
                int mapping = matrices + 64 * size + 4 * key;
                bone = mesh.U16(mapping + 2);
                if (mesh.U16(mapping) != bone) before = mesh.Matrix(matrices + 64 * key);
            }
            Check(bone < count, "WKMD bone");
            Bones.Add(bone);
            Local.Add(before);
        }

        void Draw(Data m, int g, int d, int weights, Vector4 palette)
        {
            int stride = m.Int(g + 4), vertices = m.Int(g + 12), indices = m.Int(g + 40);
            // 44AC27 binds the group's separate D3DCOLOR stream to v3.
            int colors = Colors == null ? 0 : m.Int(g + 16);
            if (colors != 0) m.Range(colors, 4, m.Int(g + 8));
            int first = m.Int(d + 4), count = m.Int(d + 8), start = m.Int(d + 12), primitives = m.Int(d + 16);
            Check(stride == 32 + 4 * weights && m.Int(g + 32) == 101 && m.Int(d) == 5, "WKMD layout");
            m.Range(vertices, stride, m.Int(g + 8));
            m.Range(indices, 2, m.Int(g + 36));
            Check((long)first + count <= m.Int(g + 8) && (long)start + primitives + 2 <= m.Int(g + 36)
                && count <= 65535 && Triangles.Count + 3L * primitives <= 196605, "WKMD draw");

            int[] remap = new int[count];
            for (int i = 0; i < primitives; i++)
            {
                int p = indices + 2 * (start + i);
                int a = m.U16(p), b = m.U16(p + 2), c = m.U16(p + 4);
                if (a == b || b == c || a == c) continue;
                if ((i & 1) != 0) (a, b) = (b, a);
                Emit(a);
                Emit(b);
                Emit(c);
            }

            void Emit(int original)
            {
                int index = original - first;
                Check((uint)index < count, "WKMD vertex");
                if (remap[index] == 0)
                {
                    int p = vertices + original * stride;
                    Positions.Add(m.Vec(p));
                    int n = p + 12 + 4 * weights;
                    Normals.Add(m.Vec(n));
                    if (Colors != null)
                    {
                        int c = colors + 4 * original;
                        Colors.Add(colors == 0 ? new Color32(191, 191, 191, 255) :
                            new Color32(m.Byte(c + 2), m.Byte(c + 1), m.Byte(c), m.Byte(c + 3)));
                    }
                    UV.Add(new Vector2(m.Float(n + 12), m.Float(n + 16)));
                    Indices.Add(palette);
                    Vector4 w = default;
                    float left = 1;
                    for (int k = 0; k < weights; k++)
                    {
                        w[k] = m.Float(p + 12 + 4 * k);
                        left -= w[k];
                    }
                    w[weights] = left;
                    Weights.Add(w);
                    Check(Positions.Count <= 65535, "WKMD vertex count");
                    remap[index] = Positions.Count;
                }
                Triangles.Add(remap[index] - 1);
            }
        }
    }
}
