using Sango.Render;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sango.Tools.UndoRedo
{
    /// <summary>
    /// 每笔仅保存触及的底图块，各块只保留一个版本。撤销时交换画布与快照，重做反向交换。
    /// 所有读写都在 GPU 上进行，只有显式导出/保存才需要回读。
    /// </summary>
    public sealed class BaseMapEditCommand : IUndoableCommand, IHistoryCost
    {
        internal const int TileSize = 128;
        readonly Dictionary<Vector2Int, RenderTexture> tiles = new Dictionary<Vector2Int, RenderTexture>();
        readonly MapBaseColor owner;
        readonly int season;
        readonly RenderTexture canvas;
        readonly Material brush;
        bool applied = true;
        public string Description { get; }
        public long HistoryBytes { get; private set; }
        internal bool HasChanges => tiles.Count > 0;

        internal BaseMapEditCommand(MapBaseColor owner, int season, Material brush, string description)
        {
            this.owner = owner;
            this.season = season;
            canvas = (RenderTexture)owner.texture[season];
            this.brush = brush;
            Description = description;
        }

        internal static RectInt PixelBounds(int width, int height, Vector2 uv, float uvSize)
        {
            float half = uvSize * .5f;
            int left = Mathf.Clamp(Mathf.FloorToInt((uv.x - half) * width), 0, width);
            int bottom = Mathf.Clamp(Mathf.FloorToInt((uv.y - half) * height), 0, height);
            int right = Mathf.Clamp(Mathf.CeilToInt((uv.x + half) * width), 0, width);
            int top = Mathf.Clamp(Mathf.CeilToInt((uv.y + half) * height), 0, height);
            return new RectInt(left, bottom, right - left, top - bottom);
        }

        internal void Stamp(Vector2 uv, float uvSize)
        {
            var region = PixelBounds(canvas.width, canvas.height, uv, uvSize);
            if (region.width <= 0 || region.height <= 0) return;
            brush.SetVector("_BrushUV", uv);
            brush.SetFloat("_BrushSize", 1f / uvSize);
            for (int y = region.yMin / TileSize * TileSize; y < region.yMax; y += TileSize)
                for (int x = region.xMin / TileSize * TileSize; x < region.xMax; x += TileSize)
                {
                    var tile = Capture(x, y);
                    var output = RenderTexture.GetTemporary(tile.descriptor);
                    try
                    {
                        brush.SetTexture("_BeforeTile", tile);
                        brush.SetVector("_TileUV", new Vector4((float)tile.width / canvas.width,
                            (float)tile.height / canvas.height, (float)x / canvas.width, (float)y / canvas.height));
                        Blit(canvas, output, brush);
                        Copy(output, 0, 0, canvas, x, y, tile.width, tile.height);
                    }
                    finally
                    {
                        brush.SetTexture("_BeforeTile", null);
                        RenderTexture.ReleaseTemporary(output);
                    }
                }
            owner.MarkEdited(season);
        }

        // Blit 会切换全局渲染目标。还原后才能安全归还临时贴图或在换图时释放画布。
        internal static void Blit(Texture source, RenderTexture destination, Material material = null)
        {
            var previous = RenderTexture.active;
            try
            {
                if (material) Graphics.Blit(source, destination, material, 0);
                else Graphics.Blit(source, destination);
            }
            finally { RenderTexture.active = previous; }
        }

        internal void Replace(Texture source)
        {
            for (int y = 0; y < canvas.height; y += TileSize)
                for (int x = 0; x < canvas.width; x += TileSize)
                    Capture(x, y);
            Blit(source, canvas);
            owner.MarkEdited(season);
        }

        RenderTexture Capture(int x, int y)
        {
            var key = new Vector2Int(x, y);
            if (tiles.TryGetValue(key, out var tile)) return tile;
            var desc = canvas.descriptor;
            desc.width = Mathf.Min(TileSize, canvas.width - x);
            desc.height = Mathf.Min(TileSize, canvas.height - y);
            tile = new RenderTexture(desc) { filterMode = FilterMode.Point };
            if (!tile.Create())
            {
                Release(tile);
                throw new System.InvalidOperationException("无法分配底图历史贴图");
            }
            tiles.Add(key, tile);
            HistoryBytes += (long)desc.width * desc.height * 4 + 256;
            Copy(canvas, x, y, tile, 0, 0, desc.width, desc.height);
            return tile;
        }

        void Copy(RenderTexture source, int sx, int sy, RenderTexture dest, int dx, int dy, int w, int h)
        {
            if ((SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) != 0)
            {
                Graphics.CopyTexture(source, 0, 0, sx, sy, w, h, dest, 0, 0, dx, dy);
                return;
            }

            // GLES 3.0 等设备可能不支持子区域复制。用同一材质的无混合复制 pass，保留目标其他区域。
            var previous = RenderTexture.active;
            GL.PushMatrix();
            try
            {
                RenderTexture.active = dest;
                GL.LoadPixelMatrix(0, dest.width, dest.height, 0);
                var from = new UnityEngine.Rect((float)sx / source.width, (float)sy / source.height,
                    (float)w / source.width, (float)h / source.height);
                var to = new UnityEngine.Rect(dx, dest.height - dy - h, w, h);
                Graphics.DrawTexture(to, source, from, 0, 0, 0, 0, brush, 1);
            }
            finally
            {
                GL.PopMatrix();
                RenderTexture.active = previous;
            }
        }

        public void Execute() => Swap(true);
        public void Undo() => Swap(false);
        public void Redo() => Swap(true);

        void Swap(bool forward)
        {
            if (applied == forward || !canvas || canvas != owner.texture[season]) return;
            foreach (var entry in tiles)
            {
                var tile = entry.Value;
                int x = entry.Key.x, y = entry.Key.y, w = tile.width, h = tile.height;
                var scratch = RenderTexture.GetTemporary(tile.descriptor);
                try
                {
                    Copy(canvas, x, y, scratch, 0, 0, w, h);
                    Copy(tile, 0, 0, canvas, x, y, w, h);
                    Copy(scratch, 0, 0, tile, 0, 0, w, h);
                }
                finally { RenderTexture.ReleaseTemporary(scratch); }
            }
            applied = forward;
            owner.MarkEdited(season);
        }

        internal static void Release(RenderTexture texture)
        {
            if (!texture) return;
            texture.Release();
            if (Application.isPlaying) UnityEngine.Object.Destroy(texture);
            else UnityEngine.Object.DestroyImmediate(texture);
        }

        public void Destroy()
        {
            foreach (var tile in tiles.Values) Release(tile);
            tiles.Clear();
            HistoryBytes = 0;
        }
    }
}
