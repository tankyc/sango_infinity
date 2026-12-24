using System;
using System.Collections.Generic;
using Sango.Render;

namespace Sango.Tools.UndoRedo
{
    // 坐标由地格遮罩纹理尺寸限定，地格区域是 ushort，其余属性是 byte 或布尔值。
    internal readonly struct GridDataChange
    {
        internal readonly ushort col, row, oldValue, newValue;

        internal GridDataChange(int col, int row, int oldValue, int newValue)
        {
            this.col = checked((ushort)col);
            this.row = checked((ushort)row);
            this.oldValue = checked((ushort)oldValue);
            this.newValue = checked((ushort)newValue);
        }
    }

    /// <summary>同一笔画中的重叠格只保留最初值和最终值。改回原值时不产生历史。</summary>
    internal sealed class GridStroke
    {
        Dictionary<int, GridDataChange> changes = new Dictionary<int, GridDataChange>();
        bool expanded;

        internal void Record(int x, int y, int before, int after)
        {
            if (before == after) return;
            int key = (y << 16) | x;
            if (changes.TryGetValue(key, out var previous)) before = previous.oldValue;
            if (before == after) changes.Remove(key);
            else changes[key] = new GridDataChange(x, y, before, after);
            if (changes.Count > 4096) expanded = true;
        }

        internal GridDataChange[] Finish()
        {
            var snapshot = changes.Count == 0 ? Array.Empty<GridDataChange>() : new GridDataChange[changes.Count];
            if (changes.Count > 0) changes.Values.CopyTo(snapshot, 0);
            // 超大笔画结束后不让工作缓冲一直占用峰值内存。
            if (expanded) changes = new Dictionary<int, GridDataChange>();
            else changes.Clear();
            expanded = false;
            return snapshot;
        }
    }

    // 导入作为一步操作保留完整的 311 扩展字段，撤销时恢复原有区域与地格标记。
    internal sealed class GridImportCommand : IUndoableCommand, IHistoryCost
    {
        readonly MapGrid grid;
        readonly GridBrush brush;
        MapGrid.Before311[] before;
        MapGrid.San11GridData[] original, imported;
        public string Description => "导入 311 地格";
        public long HistoryBytes => 4L * (before?.Length ?? 0) +
            MapGrid.RecordBytes311 * ((original?.Length ?? 0) + (imported?.Length ?? 0));

        internal GridImportCommand(MapGrid grid, GridBrush brush, string path)
        {
            this.grid = grid;
            this.brush = brush;
            imported = MapGrid.Read311(path);
            before = grid.Capture311();
            original = grid.Imported311;
        }

        public void Execute() => Redo();
        public void Redo()
        {
            grid.Apply311(imported);
            brush?.RefreshGeneratedGrid();
        }
        public void Undo()
        {
            grid.Apply311(original, before);
            brush?.RefreshGeneratedGrid();
        }
        public void Destroy()
        {
            before = null;
            original = imported = null;
        }
    }

    /// <summary>重放走和绘制相同的写入路径，当前显示的图层可能已与命令不同。</summary>
    public sealed class GridEditCommand : IUndoableCommand, IHistoryCost
    {
        GridBrush brush;
        readonly GridBrush.BrushType type;
        GridDataChange[] changes;

        internal GridEditCommand(GridBrush brush, GridBrush.BrushType type, GridDataChange[] changes, string description)
        {
            this.brush = brush;
            this.type = type;
            this.changes = changes;
            Description = description;
        }

        public string Description { get; }
        public long HistoryBytes => changes == null ? 0 : 8L * changes.Length;
        public void Execute() => Redo();
        public void Undo() => Apply(false);
        public void Redo() => Apply(true);

        void Apply(bool forward)
        {
            foreach (var cell in changes)
                brush.ApplyCell(type, cell.col, cell.row, forward ? cell.newValue : cell.oldValue, null);
            brush.FlushChanges();
        }

        public void Destroy()
        {
            changes = null;
            brush = null;
        }
    }
}
