using Sango.Render;
using System.Collections.Generic;
using UnityEngine;

namespace Sango.Tools.UndoRedo
{
    /// <summary>单笔顶点差分。保留同一顶点的首次值和末次值，并记录实际触及的块。</summary>
    public sealed class TerrainEditCommand : IUndoableCommand, IHistoryCost
    {
        public enum EditType { Height, Texture, Water }

        internal struct Change
        {
            internal int index;
            internal byte before, after;
        }

        readonly MapRender map;
        readonly EditType type;
        Change[] changes;
        KeyValuePair<int, RectInt>[] cells;
        public string Description { get; }
        public long HistoryBytes => 128L + (changes?.Length ?? 0) * 8L + (cells?.Length ?? 0) * 20L;

        internal TerrainEditCommand(MapRender map, EditType type, string description,
                                    Dictionary<int, Change> edits, Dictionary<int, RectInt> affected)
        {
            this.map = map;
            this.type = type;
            Description = description;
            changes = new Change[edits.Count];
            edits.Values.CopyTo(changes, 0);
            cells = new KeyValuePair<int, RectInt>[affected.Count];
            int i = 0;
            foreach (var cell in affected) cells[i++] = cell;
        }

        internal static ref byte Value(ref MapData.VertexData vertex, EditType type)
        {
            if (type == EditType.Water) return ref vertex.water;
            if (type == EditType.Texture) return ref vertex.textureIndex;
            return ref vertex.height;
        }

        public void Execute() => Apply(true);
        public void Undo() => Apply(false);
        public void Redo() => Apply(true);

        void Apply(bool forward)
        {
            int stride = map.mapData.vertex_width + 1;
            var vertices = map.mapData.vertexDatas;
            foreach (var change in changes)
            {
                ref var v = ref vertices[change.index % stride][change.index / stride];
                Value(ref v, type) = forward ? change.after : change.before;
            }
            if (type == EditType.Water) map.mapModels?.effects?.RefreshAnchors();
            var terrain = map.mapTerrain;
            if (terrain == null) return;
            terrain.FlushHeightColliders();
            foreach (var cell in cells) terrain.RefreshEditCell(cell.Key, type, cell.Value);
            terrain.FlushEdits();
        }

        public void Destroy()
        {
            changes = null;
            cells = null;
        }
    }

    /// <summary>一笔内复用工作区。每个输入帧可补多个点，地形块每帧仅刷新一次。</summary>
    internal sealed class TerrainStroke
    {
        readonly Dictionary<int, TerrainEditCommand.Change> edits = new Dictionary<int, TerrainEditCommand.Change>();
        readonly HashSet<int> pending = new HashSet<int>();
        readonly Dictionary<int, RectInt> affected = new Dictionary<int, RectInt>();
        int minX, minY, maxX, maxY;
        MapRender map;
        TerrainEditCommand.EditType type;

        internal void Begin(MapRender map, TerrainEditCommand.EditType type)
        {
            this.map = map;
            this.type = type;
            edits.Clear();
            pending.Clear();
            affected.Clear();
            ResetBounds();
        }

        void ResetBounds()
        {
            minX = minY = int.MaxValue;
            maxX = maxY = -1;
        }

        internal void Write(int x, int y, byte next)
        {
            var data = map.mapData;
            ref byte value = ref TerrainEditCommand.Value(ref data.vertexDatas[x][y], type);
            if (value == next) return;
            // 顶点网格两端都包含，最后一列不能与下一行首列共用键。
            int index = x + (data.vertex_width + 1) * y;
            if (!edits.TryGetValue(index, out var edit))
            {
                edit.index = index;
                edit.before = value;
            }
            value = next;
            if (edit.before == next) edits.Remove(index);
            else
            {
                edit.after = next;
                edits[index] = edit;
            }

            var terrain = map.mapTerrain;
            if (terrain?.terrainCells == null || terrain.terrainCells.Length == 0) return;
            int size = terrain.cellSize;
            int cols = data.vertex_width / size;
            int rows = data.vertex_height / size;
            // MapTerrain.CreateCells 按 y * cols + x 存放。共享边和相邻法线需要一起更新。
            minX = Mathf.Min(minX, x);
            minY = Mathf.Min(minY, y);
            maxX = Mathf.Max(maxX, x);
            maxY = Mathf.Max(maxY, y);
            int pad = type == TerrainEditCommand.EditType.Texture ? 0 : 1;
            int xEnd = Mathf.Min(cols - 1, (x + pad) / size);
            int yEnd = Mathf.Min(rows - 1, (y + pad) / size);
            for (int j = Mathf.Max(0, y - pad - 1) / size; j <= yEnd; j++)
                for (int i = Mathf.Max(0, x - pad - 1) / size; i <= xEnd; i++)
                    pending.Add(j * cols + i);
        }

        internal void Flush()
        {
            if (pending.Count == 0) return;
            var terrain = map.mapTerrain;
            int size = terrain.cellSize;
            int cols = map.mapData.vertex_width / size;
            int pad = type == TerrainEditCommand.EditType.Texture ? 0 : 1;
            foreach (int index in pending)
            {
                int x = index % cols * size, y = index / cols * size;
                // 顶点包含右侧、下侧共享边。高度法线和岸线回退需要额外一圈邻点。
                var bounds = new RectInt();
                bounds.SetMinMax(new Vector2Int(Mathf.Max(x, minX - pad), Mathf.Max(y, minY - pad)),
                    new Vector2Int(Mathf.Min(x + size, maxX + pad) + 1, Mathf.Min(y + size, maxY + pad) + 1));
                terrain.RefreshEditCell(index, type, bounds, true);
                if (affected.TryGetValue(index, out var previous))
                    bounds.SetMinMax(Vector2Int.Min(previous.min, bounds.min), Vector2Int.Max(previous.max, bounds.max));
                affected[index] = bounds;
            }
            terrain.FlushEdits();
            if (type == TerrainEditCommand.EditType.Height) terrain.FlushHeightColliders(pending);
            pending.Clear();
            ResetBounds();
        }

        internal TerrainEditCommand Finish(string description)
        {
            Flush();
            map?.mapTerrain?.FlushHeightColliders();
            var command = edits.Count == 0 ? null : new TerrainEditCommand(map, type, description, edits, affected);
            if (command != null && type == TerrainEditCommand.EditType.Water) map.mapModels?.effects?.RefreshAnchors();
            // 避免一次超长拖动让常驻字典长期持有峰值容量。
            int count = edits.Count;
            edits.Clear();
            if (count > 16384) edits.TrimExcess();
            affected.Clear();
            map = null;
            return command;
        }
    }

    /// <summary>全图调整按顶点保留一字节，避免数千万条字典记录；饱和截断后也能精确撤销。</summary>
    internal sealed class TerrainHeightOffset : IUndoableCommand, IHistoryCost
    {
        readonly MapRender map;
        readonly int delta;
        byte[] before;
        public string Description => "调整全图高度";
        public long HistoryBytes => 64L + (before?.LongLength ?? 0);

        internal TerrainHeightOffset(MapRender map, int delta)
        {
            this.map = map;
            this.delta = Mathf.Clamp(delta, -255, 255);
        }

        public void Execute()
        {
            var data = map.mapData;
            before = new byte[checked((data.vertex_width + 1) * (data.vertex_height + 1))];
            int i = 0;
            foreach (var row in data.vertexDatas)
                for (int y = 0; y < row.Length; y++)
                    before[i++] = row[y].height;
            Redo();
        }

        public void Undo() => Apply(0);
        public void Redo() => Apply(delta);
        void Apply(int offset)
        {
            int i = 0;
            foreach (var row in map.mapData.vertexDatas)
                for (int y = 0; y < row.Length; y++)
                    row[y].height = (byte)Mathf.Clamp(before[i++] + offset, 0, 255);
            map.mapTerrain?.RefreshAllHeights();
        }

        public void Destroy() => before = null;
    }
}
