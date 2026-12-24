using System.Collections.Generic;
using Sango.Render;
using Sango.Tools.UndoRedo;
using UnityEngine;
using Box = UnityEngine.Rect;
using Area = Sango.Render.MapSkyBox.SkyArea;

namespace Sango.Tools
{
    internal sealed class SkyBrush : BrushBase
    {
        static readonly int[] Radii = { 0, 1, 2, 4 };
        static readonly string[] Widths = { "1 格", "3 格", "5 格", "9 格" };
        static readonly Color32[] Colors = MakeColors();
        readonly List<Area> palette = new();
        readonly Vector3[] corners = new Vector3[4];
        MapSkyBox sky;
        UndoRedoManager history;
        San11Sky Table => sky?.SkyTable;
        SkyStroke stroke;
        Area sampled;
        Vector3 hover, corner;
        bool hovered, framing;
        int width, selected;
        Texture2D preview;
        int previewRevision = -1;
        internal int Selected
        {
            get => selected;
            set => selected = Mathf.Clamp(value, 0, Mathf.Max(0, Count - 1));
        }
        int Count => Table == null ? palette.Count : San11Sky.NoTarget;

        internal SkyBrush(MapEditor editor) : base(editor) { }

        static Color32[] MakeColors()
        {
            var colors = new Color32[San11Sky.NoTarget];
            for (int i = 0; i < colors.Length; i++)
                colors[i] = Color.HSVToRGB(i * 7 % colors.Length / (float)colors.Length, .68f, i < 8 ? 1f : .72f);
            return colors;
        }

        public override void OnEnter() => Attach(editor.map.mapSkyBox, editor.undoRedoManager);

        internal void Attach(MapSkyBox owner, UndoRedoManager manager)
        {
            Clear();
            sky = owner;
            history = manager;
            if (Table == null && !sky.InvalidSky)
                foreach (var area in sky.allAreas) AddChoice(area);
            Selected = selected;
        }

        public override void Clear()
        {
            FinishStroke();
            stroke = null;
            sampled = null;
            framing = hovered = false;
            palette.Clear();
            if (preview)
            {
                if (UnityEngine.Application.isPlaying) UnityEngine.Object.Destroy(preview);
                else UnityEngine.Object.DestroyImmediate(preview);
            }
            preview = null;
            previewRevision = -1;
            sky = null;
            history = null;
        }

        int ChoiceOf(Area area)
        {
            for (int i = 0; i < palette.Count; i++)
            {
                int s = 0;
                while (s < 4 && palette[i].seasonTextureNames[s] == area.seasonTextureNames[s]) ++s;
                if (s == 4) return i;
            }
            return -1;
        }

        void AddChoice(Area area)
        {
            for (int s = 0; s < 4; s++)
                if (string.IsNullOrEmpty(area.seasonTextureNames[s]) || !area.seasonTextures[s] ||
                    area.seasonTextures[s] == Texture2D.whiteTexture) return;
            if (ChoiceOf(area) < 0) palette.Add(area);
        }

        // Resolve real seasonal images through the same asset path as MapSkyBox.OnLoad.
        // Merely opening the brush does not load any extra images or modify the map.
        void LoadChoices()
        {
            int old = palette.Count;
            for (int i = 0; i < 9; i++)
            {
                var names = new string[4];
                for (int s = 0; s < 4; s++) names[s] = $"{San11Sky.SeasonEntries[s]}山_{i}";
                var area = new Area(sky);
                area.SetTextrueNames(names);
                AddChoice(area);
            }
            if (old == palette.Count) Notice(old == 0 ? "未找到完整的四季天空贴图" : "没有新的四季贴图");
        }

        void Notice(string text) => editor?.autoSave?.ShowSaveNotification(text);

        public override void DrawGizmos(Vector3 center)
        {
            hover = center;
            hovered = true;
        }

        public override void SuckValue(Vector3 center, MapEditor map)
        {
            if (sky == null || sky.InvalidSky) return;
            int value;
            if (Table != null) value = Table.RegionAt(center);
            else
            {
                int index = sky.AreaAt(center);
                sampled = index < 0 ? null : sky.allAreas[index];
                value = sampled == null ? -1 : ChoiceOf(sampled);
            }
            if (value < 0) { sampled = null; Notice("此处没有可取样的天空分区"); return; }
            Selected = value;
            Notice($"已取样天空分区 {value}");
        }

        public override void Modify(Vector3 center, MapEditor map)
        {
            if (sky == null || sky.InvalidSky) return;
            if (Table != null)
            {
                OnDragStart(center);
                OnDragEnd(center);
                return;
            }
            if (Count == 0) { Notice("请先载入四季天空贴图"); return; }
            int index = sky.AreaAt(center);
            if (index < 0) { Notice("此处尚无天空，请拖动框选区域"); return; }
            var area = sky.allAreas[index];
            if (ChoiceOf(area) != Selected)
                history.AddCommand(new AreaChange(sky, index, area.bounds, palette[Selected]), true);
        }

        public override void OnDragStart(Vector3 center)
        {
            if (sky == null || sky.InvalidSky) return;
            if (Table != null)
            {
                stroke = new SkyStroke(Table, Selected, Radii[width]);
                stroke.Add(center);
            }
            else if (Count > 0)
            {
                corner = hover = center;
                framing = true;
            }
        }

        public override void OnDrag(Vector3 center)
        {
            hover = center;
            stroke?.Add(center);
        }

        public override void OnDragEnd(Vector3 center)
        {
            if (stroke != null)
            {
                var completed = stroke;
                stroke = null;
                if (completed.Count > 0) history.AddCommand(completed);
                else if (Table.IndexAt(center) < 0) Notice("这里超出原版天空分区范围");
            }
            else if (framing)
            {
                framing = false;
                var bounds = Frame(corner, center);
                if (bounds.width < 1 || bounds.height < 1) { Notice("请沿对角线拖出有宽度和高度的区域"); return; }
                history.AddCommand(new AreaChange(sky, -1, bounds, palette[Selected]), true);
            }
        }

        static Box Frame(Vector3 a, Vector3 b) => Box.MinMaxRect(
            Mathf.Min(a.z, b.z), Mathf.Min(a.x, b.x), Mathf.Max(a.z, b.z), Mathf.Max(a.x, b.x));

        public override void OnGUI()
        {
            if (sky == null) return;
            if (sky.InvalidSky)
            {
                GUILayout.Label("天空文件与地图不匹配或已损坏。请修复同名 .sky 文件后重新打开地图。");
                return;
            }
            if (Table == null && Count == 0)
            {
                GUILayout.Label("这张地图没有可用的天空分区。载入四季贴图后，点按替换整块天空，或沿对角线拖出新区。");
                if (GUILayout.Button("载入四季天空贴图")) LoadChoices();
                return;
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("上一分区")) Selected = (Selected + Count - 1) % Count;
            GUILayout.Label($"分区 {Selected}", GUILayout.Width(80));
            if (GUILayout.Button("下一分区")) Selected = (Selected + 1) % Count;
            GUILayout.EndHorizontal();
            if (Table != null) width = GUILayout.SelectionGrid(width, Widths, 4);
            DrawTextures();
            int first = Selected / 16 * 16;
            for (int i = first; i < Mathf.Min(first + 16, Count); i += 4)
            {
                GUILayout.BeginHorizontal();
                for (int j = i; j < Mathf.Min(i + 4, Count); j++)
                {
                    if (GUILayout.Toggle(Selected == j, j.ToString(), GUI.skin.button)) Selected = j;
                    if (Event.current.type != EventType.Repaint) continue;
                    var cell = GUILayoutUtility.GetLastRect();
                    MapEditor.Fill(new Box(cell.x + 3, cell.yMax - 5, cell.width - 6, 4), Colors[j % Colors.Length]);
                }
                GUILayout.EndHorizontal();
            }
            if (Table == null)
            {
                GUILayout.Label("点按替换整块天空，沿对角线拖出新区。后画的区域优先显示。");
                if (sky.allAreas.Count > 1 && GUILayout.Button("移除取样的矩形 · 可撤销")) RemoveSampled();
                if (GUILayout.Button("载入更多四季贴图")) LoadChoices();
            }
            else
            {
                MapEditor.DrawSection("天空分区图 · 200 × 200");
                DrawPreview();
            }
        }

        // A desktop pointer crosses other regions on its way to the button.
        // Only remove the exact rectangle that was explicitly sampled.
        internal void RemoveSampled()
        {
            if (Table != null || sky.InvalidSky || sky.allAreas.Count <= 1) return;
            int index = sampled == null ? -1 : sky.allAreas.IndexOf(sampled);
            if (index < 0) { Notice("请先取样要移除的矩形"); return; }
            history.AddCommand(new AreaChange(sky, index, default, null), true);
            sampled = null;
        }

        void DrawTextures()
        {
            if (Table != null && !sky.RegionTexture(Selected, 0))
            {
                GUILayout.Label("四季贴图不完整，仍可按颜色编辑分区。");
                return;
            }
            var box = GUILayoutUtility.GetRect(80, 55, GUILayout.ExpandWidth(true));
            int n = Table == null ? 1 : 4;
            for (int i = 0; i < n; ++i)
            {
                var image = Table == null ? palette[Selected].GetTexture(sky.curSeason) : sky.RegionTexture(Selected, i);
                if (image) GUI.DrawTexture(new Box(box.x + i * box.width / n, box.y, box.width / n, box.height),
                    image, ScaleMode.ScaleToFit);
            }
        }

        void DrawPreview()
        {
            const int size = San11Sky.Size;
            var area = GUILayoutUtility.GetRect(100, 200, GUILayout.ExpandWidth(true));
            if (Event.current.type != EventType.Repaint) return;
            if (!preview) preview = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            if (previewRevision != Table.Revision)
            {
                var pixels = preview.GetPixelData<Color32>(0);
                for (int x = 0; x < size; ++x)
                for (int y = 0; y < size; ++y)
                    pixels[(size - 1 - y) * size + x] = Colors[Table.Region(x * size + y)];
                preview.Apply(false);
                previewRevision = Table.Revision;
            }
            var picture = new Box(area.center.x - size / 2f, area.y, size, size);
            GUI.DrawTexture(picture, preview);
            int index = hovered ? Table.IndexAt(hover) : -1;
            if (index >= 0) Mark(picture.x + index / size, picture.y + index % size, Color.white, 7);
        }

        static void Mark(float x, float y, Color color, float size)
        {
            float half = size * .5f;
            MapEditor.Fill(new Box(x - half - 1, y - half - 1, size + 2, size + 2), Color.black);
            MapEditor.Fill(new Box(x - half, y - half, size, size), color);
        }

        internal void DrawOverlay()
        {
            if (!hovered || Count == 0 || Event.current.type != EventType.Repaint) return;
            var camera = editor.map.mapCamera.camera;
            if (!camera) return;
            float scale = MapEditor.GuiScale;
            if (Table != null)
            {
                int cell = Table.IndexAt(hover);
                if (cell < 0) return;
                const int size = San11Sky.Size;
                int cx = cell / size, cy = cell % size, radius = Radii[width];
                int n = Mathf.Max(2, radius);
                // Draw only the footprint and its immediate neighbours, never all 40,000 cells.
                for (int x = Mathf.Max(0, cx - n); x <= Mathf.Min(size - 1, cx + n); ++x)
                for (int y = Mathf.Max(0, cy - n); y <= Mathf.Min(size - 1, cy + n); ++y)
                {
                    float step = Table.CellSize;
                    var screen = camera.WorldToScreenPoint(new Vector3((y + 28.5f + .5f * (x & 1)) * step,
                        hover.y, (x + 28.5f) * step));
                    if (screen.z <= 0) continue;
                    bool inside = Mathf.Abs(x - cx) <= radius && Mathf.Abs(y - cy) <= radius;
                    Mark(screen.x / scale, (Screen.height - screen.y) / scale,
                        Colors[Table.Region(x * size + y)], inside ? 8 : 4);
                }
            }
            else
            {
                int index = sky.AreaAt(hover);
                if (!framing && index < 0) return;
                var bounds = framing ? Frame(corner, hover) : sky.allAreas[index].bounds;
                for (int i = 0; i < 4; ++i)
                {
                    var p = camera.WorldToScreenPoint(new Vector3(i == 0 || i == 3 ? bounds.yMin : bounds.yMax,
                        hover.y, i < 2 ? bounds.xMin : bounds.xMax));
                    corners[i] = new Vector3(p.x / scale, (Screen.height - p.y) / scale, p.z);
                }
                var matrix = GUI.matrix;
                try
                {
                    for (int i = 0; i < 4; ++i)
                    {
                        var a = corners[i];
                        var b = corners[(i + 1) & 3];
                        if (a.z <= 0 || b.z <= 0) continue;
                        Vector2 delta = b - a;
                        var rotation = Quaternion.Euler(0, 0, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
                        GUI.matrix = matrix * Matrix4x4.TRS(new Vector3(a.x, a.y, 0), rotation, Vector3.one);
                        MapEditor.Fill(new Box(0, -1.5f, delta.magnitude, 3), Colors[Selected % Colors.Length]);
                    }
                }
                finally { GUI.matrix = matrix; }
            }
        }

        // One region per gesture makes each cell idempotent. The previous byte and
        // 0..39999 index fit in a single int; overlapping stamps need no lookup table.
        internal sealed class SkyStroke : IUndoableCommand, IHistoryCost
        {
            readonly San11Sky table;
            readonly int region, radius;
            readonly List<int> changes = new();
            Vector3 previous;
            bool started;
            internal int Count => changes.Count;
            public string Description => $"天空 · 分区 {region}    {Count} 格";
            public long HistoryBytes => 4L * changes.Capacity;

            internal SkyStroke(San11Sky table, int region, int radius)
            {
                this.table = table;
                this.region = region;
                this.radius = radius;
            }

            internal void Add(Vector3 point)
            {
                int steps = started ? Mathf.Max(1, Mathf.CeilToInt(
                    Mathf.Max(Mathf.Abs(point.x - previous.x), Mathf.Abs(point.z - previous.z)) * 2f / table.CellSize)) : 1;
                for (int i = 1; i <= steps; i++)
                {
                    int cell = table.IndexAt(i == steps ? point : Vector3.Lerp(previous, point, (float)i / steps));
                    if (cell < 0) continue;
                    const int size = San11Sky.Size;
                    int cx = cell / size, cy = cell % size;
                    for (int x = Mathf.Max(0, cx - radius); x <= Mathf.Min(size - 1, cx + radius); ++x)
                    for (int y = Mathf.Max(0, cy - radius); y <= Mathf.Min(size - 1, cy + radius); ++y)
                    {
                        int index = x * size + y;
                        int before = table.Region(index);
                        if (before == region) continue;
                        changes.Add((before << 16) | index);
                        table.SetRegion(index, region);
                    }
                }
                started = true;
                previous = point;
            }

            public void Execute() => Redo();
            public void Redo() { foreach (int entry in changes) table.SetRegion(entry & 65535, region); }
            public void Undo() { foreach (int entry in changes) table.SetRegion(entry & 65535, entry >> 16); }
            public void Destroy() => changes.Clear();
        }

        sealed class AreaChange : IUndoableCommand, IHistoryCost
        {
            readonly MapSkyBox sky;
            readonly int index;
            readonly Area before, after;
            public string Description => before == null ? "天空 · 添加区域" : after == null ? "天空 · 移除区域" : "天空 · 替换区域";
            public long HistoryBytes => 128;
            internal AreaChange(MapSkyBox sky, int index, Box bounds, Area choice)
            {
                this.sky = sky;
                this.index = index < 0 ? sky.allAreas.Count : index;
                if (index >= 0) before = sky.allAreas[index];
                if (choice != null)
                    after = new Area(sky) { bounds = bounds, seasonTextureNames = choice.seasonTextureNames,
                        seasonTextures = choice.seasonTextures };
            }

            public void Execute() => Redo();
            public void Redo() => Replace(before, after);
            public void Undo() => Replace(after, before);
            void Replace(Area old, Area next)
            {
                if (old == null) sky.allAreas.Insert(index, next);
                else if (next == null) sky.allAreas.RemoveAt(index);
                else sky.allAreas[index] = next;
                sky.AreasChanged();
            }
            public void Destroy() { }
        }
    }
}
