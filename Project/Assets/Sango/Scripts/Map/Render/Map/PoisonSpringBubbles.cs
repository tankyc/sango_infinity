using System.Collections.Generic;
using Sango.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sango.Render
{
    /// <summary>每个有毒泉的区块只建一张静态网格。动画和朝向全在顶点着色器中计算。</summary>
    internal sealed class PoisonSpringBubbles
    {
        const int ChunkSize = 16;
        const int BubblesPerCell = 3;
        static readonly int WaterMask = Shader.PropertyToID("_PoisonSpringMask");
        static readonly int MaskTransform = Shader.PropertyToID("_PoisonSpringUV");
        Texture2D mask;
        readonly List<(Tools.Rect area, Mesh mesh)> chunks = new List<(Tools.Rect, Mesh)>();
        internal IReadOnlyList<(Tools.Rect area, Mesh mesh)> Chunks => chunks;
        Material material;

        internal void Rebuild(List<Cell> springs, float size, MapGrid grid)
        {
            Clear();
            if (springs == null || springs.Count == 0 || size <= 0) return;
            BuildWaterMask(springs, size);
            var shader = Resources.Load<Shader>("PoisonSpringBubbles");
            if (shader == null || !shader.isSupported)
            {
                Debug.LogWarning("毒泉气泡着色器不可用，已跳过特效。");
                return;
            }
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };

            var groups = new Dictionary<Vector2Int, List<Cell>>();
            foreach (Cell cell in springs)
            {
                var key = new Vector2Int(cell.x / ChunkSize, cell.y / ChunkSize);
                if (!groups.TryGetValue(key, out var group))
                    groups.Add(key, group = new List<Cell>());
                group.Add(cell);
            }

            foreach (var group in groups.Values)
            {
                Mesh mesh = BuildMesh(group, size, grid);
                Bounds bounds = mesh.bounds;
                // 地图视野的两轴依次是世界 Z、X，与内政地及植被一致。
                chunks.Add((new Tools.Rect(bounds.min.z, bounds.min.x, bounds.size.z, bounds.size.x), mesh));
            }
        }

        // 只裁取毒泉包围盒，四边各留一个空白像素。每格 4×4 像素，奇数列向下错半格。
        // 近远景共用一次上传，不占用选格/范围/迷雾贴图，也不改动地形通行性。
        void BuildWaterMask(List<Cell> springs, float size)
        {
            int minX = int.MaxValue, minY = int.MaxValue, maxX = 0, maxY = 0;
            foreach (var cell in springs)
            {
                minX = Mathf.Min(minX, cell.x);
                minY = Mathf.Min(minY, cell.y);
                maxX = Mathf.Max(maxX, cell.x);
                maxY = Mathf.Max(maxY, cell.y);
            }

            int width = (maxX - minX + 1) * 4 + 2;
            int height = (maxY - minY + 1) * 4 + 4;
            var pixels = new byte[width * height];
            foreach (var cell in springs)
            {
                int x = (cell.x - minX) * 4 + 1;
                int y = (cell.y - minY) * 4 + (cell.x & 1) * 2 + 1;
                for (int row = y; row < y + 4; row++)
                    for (int col = x; col < x + 4; col++)
                        pixels[row * width + col] = 255;
            }
            mask = new Texture2D(width, height, TextureFormat.R8, false, true)
            {
                name = "Poison spring water mask",
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            mask.LoadRawTextureData(pixels);
            mask.Apply(false, true);
            Shader.SetGlobalTexture(WaterMask, mask);
            Shader.SetGlobalVector(MaskTransform, new Vector4(4f / (size * width), 4f / (size * height),
                (1f - minX * 4) / width, (1f - minY * 4) / height));
        }

        static Mesh BuildMesh(List<Cell> group, float size, MapGrid grid)
        {
            int count = group.Count * (BubblesPerCell + 1);
            var vertices = new Vector3[count * 4];
            var corners = new Vector2[vertices.Length];
            var motion = new Vector2[vertices.Length];
            var indices = new int[count * 6];
            int v = 0, t = 0;
            foreach (Cell cell in group)
            {
                // 毒泉在行军逻辑上是陆地，Position.y 是水底。无水的岸边格则贴地。
                Vector3 surface = cell.Position;
                if (grid != null)
                    surface.y = Mathf.Max(surface.y, grid.GetGridWaterHeight(cell.x, cell.y));
                // 坐标确定相位，不消耗战局随机数。三颗气泡错开出现。
                float phase = Mathf.Repeat(cell.x * .618034f + cell.y * .414214f, 1f);
                for (int i = -1; i < BubblesPerCell; i++)
                {
                    // 第一片绘制贴水薄雾，负相位区分雾片与气泡，两者共用一次提交。
                    var data = new Vector2(i < 0 ? -1f - phase : phase + (float)i / BubblesPerCell, size);
                    for (int j = 0; j < 4; j++)
                    {
                        vertices[v + j] = surface;
                        motion[v + j] = data;
                        corners[v + j] = new Vector2((j & 1) * 2 - 1, (j & 2) - 1);
                    }
                    indices[t++] = v;
                    indices[t++] = v + 2;
                    indices[t++] = v + 1;
                    indices[t++] = v + 1;
                    indices[t++] = v + 2;
                    indices[t++] = v + 3;
                    v += 4;
                }
            }

            var mesh = new Mesh
            {
                name = "Poison spring bubbles",
                hideFlags = HideFlags.HideAndDontSave,
                vertices = vertices, uv = corners, uv2 = motion, triangles = indices
            };
            // 顶点存格心水位，留出上浮和雾片漂移的空间，避免视野边缘突然消失。
            Bounds bounds = mesh.bounds;
            bounds.center += Vector3.up * (.05f * size);
            bounds.Expand(new Vector3(size, size * .24f, size));
            mesh.bounds = bounds;
            mesh.UploadMeshData(true);
            return mesh;
        }

        internal void Draw(Tools.Rect view, Camera camera)
        {
            if (camera == null || material == null) return;
            foreach (var chunk in chunks)
            {
                if (!view.Overlaps(chunk.area)) continue;
                Graphics.DrawMesh(chunk.mesh, Matrix4x4.identity, material, MapLayers.BuildingNoOutLine,
                    camera, 0, null, ShadowCastingMode.Off, false, null, LightProbeUsage.Off);
            }
        }

        internal void Clear()
        {
            if (mask != null)
            {
                Shader.SetGlobalVector(MaskTransform, Vector4.zero);
                Shader.SetGlobalTexture(WaterMask, null);
                Release(mask);
                mask = null;
            }
            foreach (var chunk in chunks) Release(chunk.mesh);
            chunks.Clear();
            if (material != null) Release(material);
            material = null;
        }

        static void Release(UnityEngine.Object resource)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(resource);
            else UnityEngine.Object.DestroyImmediate(resource);
        }
    }
}
