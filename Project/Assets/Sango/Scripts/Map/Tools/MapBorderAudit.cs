using System;
using System.Collections.Generic;
using Sango.Core;
using Sango.MapGen;
using Sango.Render;
using Sango.Tools.UndoRedo;

namespace Sango.Tools
{
    internal sealed class MapBorderAudit
    {
        internal const byte Outside = MapSkeleton.OutsideTerrain;
        internal readonly struct Entry
        {
            internal readonly int X, Y, State;
            internal readonly ushort Area;
            internal readonly byte Terrain;
            internal readonly bool Walkable;

            internal Entry(int x, int y, MapGrid.GridData cell, bool walkable)
            {
                X = x; Y = y;
                State = cell.terrainState;
                Area = cell.areaId;
                Terrain = cell.terrainType;
                Walkable = walkable;
            }

            internal void Write(MapGrid.GridData cell, bool clear)
            {
                cell.terrainType = clear ? Outside : Terrain;
                cell.areaId = clear ? (ushort)0 : Area;
                cell.terrainState = clear ? 0 : State;
            }
        }

        internal readonly List<Entry> Dirty = new();
        internal readonly List<(int x, int y, string name)> Obstacles = new();
        internal int Total, Walkable, WithArea, WithFlags;
        internal bool UnsafeTerrain;
        internal bool CanClear => !UnsafeTerrain && Obstacles.Count == 0 && Dirty.Count > 0;

        internal static bool Contains(int x, int y, int width, int height, int border) =>
            x < border || y < border || x >= width - border || y >= height - border;

        internal static int Limit(int width, int height) => Math.Max(0, (Math.Min(width, height) - 1) / 2);

        internal static MapBorderAudit Scan(int width, int height, int border,
            Func<int, int, MapGrid.GridData> read, ScenarioCommonData common,
            Scenario scenario = null, IList<MapCellFixItem> fixes = null)
        {
            if (border < 0 || border > Limit(width, height)) throw new ArgumentOutOfRangeException(nameof(border));
            var result = new MapBorderAudit();
            if (border == 0) return result;
            var terrain = common.TerrainTypes;
            var fallback = terrain.Get(0);
            result.UnsafeTerrain = (terrain.Get(Outside) ?? fallback)?.moveable != false;
            bool InBand(int x, int y) => (uint)x < width && (uint)y < height && Contains(x,y,width,height,border);
            void Check(int x, int y)
            {
                result.Total++;
                var data = read(x,y) ?? throw new InvalidOperationException($"地格 ({x},{y}) 未加载");
                bool walkable = (terrain.Get(data.terrainType) ?? fallback)?.moveable == true;
                if (walkable) result.Walkable++;
                if (data.areaId != 0) result.WithArea++;
                if (data.terrainState != 0) result.WithFlags++;
                if (walkable || data.terrainType != Outside || data.areaId != 0 || data.terrainState != 0)
                    result.Dirty.Add(new Entry(x, y, data, walkable));
            }
            for (int x = 0; x < width; x++)
            {
                int end = x < border || x >= width - border ? height : border;
                for (int y = 0; y < end; y++) Check(x, y);
                if (end != height)
                    for (int y = height - border; y < height; y++) Check(x, y);
            }

            void Protect(int x, int y, string label)
            {
                if (InBand(x, y)) result.Obstacles.Add((x, y, label));
            }
            if (scenario?.citySet != null)
                foreach (City city in scenario.citySet)
                    if (city != null && city.Id > 0) Protect(city.x, city.y, city.Name ?? $"据点 #{city.Id}");
            if (scenario?.buildingSet != null)
                foreach (Building b in scenario.buildingSet)
                    if (b != null && b.Id > 0) Protect(b.x, b.y, $"建筑 #{b.Id}");
            if (scenario?.troopsSet != null)
                foreach (Troop troop in scenario.troopsSet)
                    if (troop != null && troop.Id > 0) Protect(troop.cellPos.x, troop.cellPos.y, $"部队 #{troop.Id}");
            if (fixes != null)
                foreach (var fix in fixes)
                    if (fix != null && (fix.moveAble == true || fix.area > 0 ||
                        (fix.state ?? fix.terrainState ?? 0) != 0 || fix.terrain.HasValue && fix.terrain != Outside))
                        Protect(fix.x, fix.y, "MapFix 覆盖");
            return result;
        }

        internal bool SameChanges(MapBorderAudit live)
        {
            if (!CanClear || !live.CanClear || live.Dirty.Count != Dirty.Count) return false;
            for (int i = 0; i < Dirty.Count; i++)
            {
                var a = Dirty[i]; var b = live.Dirty[i];
                if (a.X != b.X || a.Y != b.Y || a.Area != b.Area || a.State != b.State ||
                    a.Terrain != b.Terrain || a.Walkable != b.Walkable) return false;
            }
            return true;
        }

        internal sealed class Command : IUndoableCommand, IHistoryCost
        {
            readonly MapGrid grid;
            readonly GridBrush brush;
            Entry[] entries;
            public string Description { get; }
            public long HistoryBytes => 16L * (entries?.Length ?? 0);

            internal Command(MapGrid grid, GridBrush brush, MapBorderAudit report)
            {
                this.grid = grid;
                this.brush = brush;
                entries = report.Dirty.ToArray();
                Description = $"清理边缘保留格 · {entries.Length} 格";
            }

            public void Execute() => Apply(true);
            public void Redo() => Apply(true);
            public void Undo() => Apply(false);
            public void Destroy() => entries = null;

            void Apply(bool clear)
            {
                foreach (var entry in entries)
                {
                    entry.Write(grid.GetGridData(entry.X, entry.Y), clear);
                    grid.BeginUpdateMovable(entry.X, entry.Y);
                }
                grid.EndUpdateMovable();
                brush?.RefreshGeneratedGrid();
            }
        }
    }
}
