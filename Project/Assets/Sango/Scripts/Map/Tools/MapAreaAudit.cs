using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Sango.Core;
using Sango.MapGen;
using Sango.Mod;
using Sango.Render;
using Sango.Tools.UndoRedo;

namespace Sango.Tools
{
    // A scan reads the live editor grid, never a second game map or Scenario.Cur.
    internal sealed class MapAreaAudit
    {
        internal readonly struct Issue
        {
            internal readonly ushort X, Y, Before, First, Second;
            internal readonly int Hits;
            internal readonly bool Locked;
            internal int Suggested => Locked || Second != 0 ? 0 : First;

            internal Issue(int x, int y, ushort before, int first, int second, int hits, bool locked)
            {
                X = checked((ushort)x);
                Y = checked((ushort)y);
                Before = before;
                First = (ushort)first;
                Second = (ushort)second;
                Hits = hits;
                Locked = locked;
            }
        }

        internal Issue[] Cells { get; private set; }
        internal int Missing, Invalid, Suggested, Locked, Covered, LogMatched, LogOutside, LogBlocked, LogValid, LogReserved;
        internal int LoggedSuggestions;
        internal static bool Valid(Scenario data, int id) =>
            id > 0 && id <= ushort.MaxValue && data?.citySet?.Get(id)?.Id == id;

        // Match Map.ApplyCellFix. Multiple entries can update different fields of one cell.
        internal static List<MapCellFixItem> ReadFixes(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            string name = MapEditorStorage.Name(System.IO.Path.GetFileNameWithoutExtension(file));
            List<MapCellFixItem> fixes = null;
            ModManager.Instance.LoadFile($"Data/MapFix/{name}.json", path =>
            {
                using var stream = System.IO.File.OpenText(path);
                using var reader = new JsonTextReader(stream) { MaxDepth = 32 };
                fixes = JsonSerializer.CreateDefault().Deserialize<List<MapCellFixItem>>(reader);
            });
            return fixes;
        }

        internal static MapAreaAudit Scan(MapRender map, Scenario scenario, MapCorrectionLog log, int border) =>
            Scan(map.mapGrid.bounds.x, map.mapGrid.bounds.y, map.mapGrid.GetGridData,
                scenario, log, ReadFixes(map.FileName), border);

        internal static MapAreaAudit Scan(int width, int height, Func<int, int, MapGrid.GridData> read,
            Scenario scenario, MapCorrectionLog log = null, IList<MapCellFixItem> fixes = null, int border = 0)
        {
            if (scenario?.citySet == null || scenario.CommonData?.TerrainTypes == null)
                throw new InvalidDataException("请先关联带地形和城池数据的剧本");
            if (width <= 0 || height <= 0 || width > ushort.MaxValue || height > ushort.MaxValue)
                throw new InvalidDataException("地图地格尺寸无效");
            var result = new MapAreaAudit();
            var terrain = scenario.CommonData.TerrainTypes;
            var passable = new bool[256];
            for (int id = 0; id < passable.Length; id++)
                passable[id] = (terrain.Get(id) ?? terrain.Get(0))?.moveable == true;

            Dictionary<int, (int? area, bool? pass)> overrides = null;
            if (fixes != null)
                foreach (var fix in fixes)
                {
                    if (fix == null || (uint)fix.x >= width || (uint)fix.y >= height) continue;
                    int index = fix.x * height + fix.y;
                    overrides ??= new();
                    overrides.TryGetValue(index, out var item);
                    if (fix.terrain is int type && terrain.Get(type) is TerrainType t) item.pass = t.moveable;
                    if (fix.moveAble.HasValue) item.pass = fix.moveAble;
                    if (fix.area is int area)
                    {
                        if (area <= 0) item.area = 0;
                        else if (scenario.citySet.Get(area) != null) item.area = area;
                    }
                    overrides[index] = item;
                }

            const int blocked = -1, locked = -2, visited = -3, reserved = -4;
            int[] owners = new int[checked(width * height)];
            int pending = 0;
            for (int x = 0, i = 0; x < width; ++x)
            for (int y = 0; y < height; ++y, ++i)
            {
                if (MapBorderAudit.Contains(x, y, width, height, border)) { owners[i] = reserved; continue; }
                var cell = read(x, y) ?? throw new InvalidDataException($"缺少地格 ({x},{y})");
                int area = cell.areaId;
                bool movable = passable[cell.terrainType], forced = false;
                if (overrides != null && overrides.TryGetValue(i, out var item))
                {
                    movable = item.pass ?? movable;
                    forced = item.area.HasValue;
                    area = item.area ?? area;
                    if (forced && area > 0 && !Valid(scenario, cell.areaId)) result.Covered++;
                }
                if (!movable) owners[i] = blocked;
                else if (area > 0 && scenario.citySet.Get(area)?.Id == area)
                    owners[i] = area <= ushort.MaxValue ? area : blocked;
                else
                {
                    if (forced) { owners[i] = locked; result.Locked++; }
                    else if (area == 0) result.Missing++;
                    else result.Invalid++;
                    pending++;
                }
            }
            if (log != null)
                foreach (var key in log.Hits.Keys)
                {
                    if ((uint)key.x >= width || (uint)key.y >= height) result.LogOutside++;
                    else if (owners[key.x * height + key.y] == reserved) result.LogReserved++;
                    else if (owners[key.x * height + key.y] == blocked) result.LogBlocked++;
                    else if (owners[key.x * height + key.y] > 0) result.LogValid++;
                    else result.LogMatched++;
                }
            result.Cells = new Issue[pending];
            if (pending == 0) return result;

            // Flood only missing passable cells, in the game's odd-q hex layout. A whole
            // hole must have a single boundary owner. Never decide a border by scan order.
            int[] queue = new int[pending - result.Locked];
            int logged = 0, other = result.LogMatched;
            void Add(int index, int a, int b, bool isLocked)
            {
                int x = index / height, y = index % height;
                int hits = 0;
                log?.Hits.TryGetValue((x, y), out hits);
                var issue = new Issue(x, y, read(x, y).areaId, a, b, hits, isLocked);
                result.Cells[hits > 0 ? logged++ : other++] = issue;
                if (issue.Suggested == 0) return;
                result.Suggested++;
                if (hits > 0) result.LoggedSuggestions++;
            }
            for (int i = 0; i < owners.Length; i++)
            {
                if (owners[i] == locked) { Add(i, 0, 0, true); continue; }
                if (owners[i] != 0) continue;
                int tail = 1, a = 0, b = 0;
                owners[i] = visited;
                queue[0] = i;
                for (int head = 0; head < tail; head++)
                {
                    int index = queue[head];
                    int col = index / height, row = index % height;
                    for (int d = 0; d < 6; d++)
                    {
                        int next = HexNeighbors.GetNeighbor(col, row, d, width, height, out _, out _);
                        if (next < 0) continue;
                        int owner = owners[next];
                        if (owner == 0)
                        {
                            owners[next] = visited;
                            queue[tail++] = next;
                        }
                        else if (owner > 0 && owner != a)
                        {
                            if (a == 0) a = owner;
                            else if (b == 0) b = owner;
                        }
                    }
                }
                for (int j = 0; j < tail; j++) Add(queue[j], a, b, false);
            }
            if (logged > 1) Array.Sort(result.Cells, 0, logged, Comparer<Issue>.Create((a, b) =>
                a.Hits != b.Hits ? b.Hits.CompareTo(a.Hits) : a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y)));
            return result;
        }

        internal GridDataChange[] Plan(bool loggedOnly)
        {
            var changes = new GridDataChange[loggedOnly ? LoggedSuggestions : Suggested];
            int index = 0;
            foreach (var cell in Cells)
                if (cell.Suggested > 0 && (!loggedOnly || cell.Hits > 0))
                    changes[index++] = new GridDataChange(cell.X, cell.Y, cell.Before, cell.Suggested);
            return changes;
        }
    }
}
