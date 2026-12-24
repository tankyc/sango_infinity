using System.Collections.Generic;
using System.IO;
using Sango.Core;
using Sango.Hexagon;
using Sango.Render;
using Sango.Tools.UndoRedo;
using UnityEngine;
using static Sango.Render.MapGrid;

namespace Sango.Tools
{
    /// <summary>地格工具共用单击、插值涂绘和命令回放的写入路径。</summary>
    public sealed partial class GridBrush : BrushBase, System.IDisposable
    {
        public enum BrushType { TerrainType, Area, Interior, Defence, Thief, Unknown }

        static readonly string[] Modes = { "地类", "区域", "内政", "防守", "贼兵", "查看" };
        static readonly string[] Flags = { "清除", "设置" };
        readonly int[] values = { 0, 1, 1, 1, 1, 0 };
        readonly string[] terrainNames = new string[32];
        readonly GridStroke stroke = new GridStroke();
        readonly List<Hex> footprint = new List<Hex>();
        readonly List<Hex> preview = new List<Hex>();
        readonly EditorWindow infoWindow;
        public BrushType brushType = BrushType.TerrainType;
        public int size;
        public int opacity
        {
            get => values[(int)brushType];
            set => values[(int)brushType] = Normalize(brushType, value);
        }

        BrushType painting;
        Hex previous, hover;
        int previousValue, previousSize, hoverSize = -1;
        bool active, hasSample, maskDirty, movementDirty, showGrid = true;
        float alpha = 1;
        MapGrid Grid => editor.map.mapGrid;

        public GridBrush(MapEditor editor) : base(editor)
        {
            infoWindow = EditorWindow.AddWindow(1101, new UnityEngine.Rect(20, 70, 266, 295),
                DrawInfo, "地格信息图");
            infoWindow.visible = false;
            var types = GameData.Instance.ScenarioCommonData.TerrainTypes;
            for (int i = 0; i < terrainNames.Length; i++)
                terrainNames[i] = types.Get(i)?.Name ?? i.ToString();
        }

        public override void OnEnter()
        {
            active = true;
            Shader.SetGlobalFloat("_terrainTypeAlpha", alpha);
            Shader.SetGlobalFloat("_GridFlag", showGrid ? 1 : 0);
            OnBrushTypeChange();
        }

        public override void Clear()
        {
            FinishStroke();
            ClearBrushShow();
            active = false;
            showLocalFiles = false;
            localFiles.Clear();
            infoWindow.visible = false;
            Shader.SetGlobalFloat("_TerrainTypeShowFlag", 0);
            ReleaseOverlay();
        }

        public void Dispose()
        {
            if (active) Clear();
            EditorWindow.RemoveWindow(infoWindow);
        }

        public override void SuckValue(Vector3 center, MapEditor editor)
        {
            var coord = Grid.PositionToCoords(center);
            var data = Grid.GetGridData(coord.x, coord.y);
            if (data == null || brushType == BrushType.Unknown) return;
            opacity = Read(brushType, data);
            string value = IsFlag(brushType) ? Flags[opacity] : opacity.ToString();
            editor.autoSave?.ShowSaveNotification($"已取{Modes[(int)brushType]}  {value}");
        }

        public override void Modify(Vector3 center, MapEditor editor)
        {
            OnDragStart(center);
            OnDragEnd(center);
        }

        public override void OnDragStart(Vector3 center)
        {
            painting = brushType;
            hasSample = false;
            OnDrag(center);
        }

        public override void OnDrag(Vector3 center)
        {
            if (painting == BrushType.Unknown) return;
            var current = Grid.hexWorld.PositionToHex(center);
            int value = values[(int)painting];
            if (editor.AlternateHeld && IsFlag(painting)) value = 1 - value;
            int steps = hasSample ? current.Distance(previous) : 0;
            if (steps == 0 && hasSample && previousValue == value && previousSize == size) return;
            if (steps == 0) Paint(current, value);
            else
                for (int i = 1; i <= steps; ++i)
                    Paint(Interpolate(previous, current, i, steps), value);

            FlushChanges();
            previousValue = value;
            previousSize = size;
            previous = current;
            hasSample = true;
        }

        // 在立方坐标中沿线取样，修正舍入误差最大的轴，保证 q + r + s = 0。
        internal static Hex Interpolate(Hex a, Hex b, int i, int steps)
        {
            if (i >= steps) return b;
            float t = (float)i / steps;
            float x = a.q + (b.q - a.q) * t;
            float y = a.r + (b.r - a.r) * t;
            float z = a.s + (b.s - a.s) * t;
            int q = Mathf.RoundToInt(x), r = Mathf.RoundToInt(y), s = Mathf.RoundToInt(z);
            float dq = Mathf.Abs(q - x), dr = Mathf.Abs(r - y), ds = Mathf.Abs(s - z);
            if (dq > dr && dq > ds) q = -r - s;
            else if (dr > ds) r = -q - s;
            else s = -q - r;
            return new Hex(q, r, s);
        }

        void Paint(Hex hex, int value)
        {
            footprint.Clear();
            hex.Spiral(size, footprint);
            foreach (var cell in footprint)
            {
                var coord = Coord.OffsetFromCube(cell);
                ApplyCell(painting, coord.col, coord.row, value, stroke);
            }
        }

        public override void OnDragEnd(Vector3 center)
        {
            hasSample = false;
            var changes = stroke.Finish();
            if (changes.Length == 0) return;
            string description = $"地格 · {Modes[(int)painting]}    {changes.Length} 格";
            editor.undoRedoManager.AddCommand(new GridEditCommand(this, painting, changes, description));
        }

        internal static int Normalize(BrushType type, int value)
        {
            if (type == BrushType.Area) return Mathf.Clamp(value, 0, ushort.MaxValue);
            if (type == BrushType.TerrainType) return Mathf.Clamp(value, 0, byte.MaxValue);
            return value > 0 ? 1 : 0;
        }

        static bool IsFlag(BrushType type) =>
            type == BrushType.Interior || type == BrushType.Defence || type == BrushType.Thief;

        internal static int Read(BrushType type, GridData data)
        {
            switch (type)
            {
                case BrushType.TerrainType: return data.terrainType;
                case BrushType.Area: return data.areaId;
                case BrushType.Interior: return data.HasGridState(GridState.Interior) ? 1 : 0;
                case BrushType.Defence: return data.HasGridState(GridState.Defence) ? 1 : 0;
                case BrushType.Thief: return data.HasGridState(GridState.Thief) ? 1 : 0;
                default: return 0;
            }
        }

        internal static void Write(BrushType type, GridData data, int value)
        {
            switch (type)
            {
                case BrushType.TerrainType: data.terrainType = (byte)value; break;
                case BrushType.Area: data.areaId = (ushort)value; break;
                case BrushType.Interior: data.SetGridState(GridState.Interior, value > 0); break;
                case BrushType.Defence: data.SetGridState(GridState.Defence, value > 0); break;
                case BrushType.Thief: data.SetGridState(GridState.Thief, value > 0); break;
            }
        }

        internal void ApplyCell(BrushType type, int x, int y, int value, GridStroke record)
        {
            var grid = Grid;
            if (record != null && editor.IsProtectedBorder(x, y)) return;
            var data = grid.GetGridData(x, y);
            if (data == null) return; // 地图边缘的部分笔刷足迹在界外。
            int before = Read(type, data);
            if (before == value) return;
            if (record != null && type == BrushType.TerrainType &&
                GameData.Instance.ScenarioCommonData.TerrainTypes.Get(value) == null) return;
            record?.Record(x, y, before, value);
            Write(type, data, value);
            if (type == BrushType.TerrainType)
            {
                grid.BeginUpdateMovable(x, y);
                movementDirty = true;
            }
            if (!active) return;
            if (type == overlay && mask)
            {
                mask.SetPixel(x, mask.height - 1 - y, MaskColor(value, columns));
                maskDirty = true;
            }
            if (type != BrushType.Area && viewport.Contains(new Vector2Int(x, y)))
                RefreshLabel(x, y, data);
        }

        internal void FlushChanges()
        {
            if (maskDirty && mask) mask.Apply(false);
            if (movementDirty) Grid.EndUpdateMovable();
            maskDirty = movementDirty = false;
        }

        public override void DrawGizmos(Vector3 center)
        {
            if (SampleAtPress) { ClearBrushShow(); return; }
            Hex hex = Grid.hexWorld.PositionToHex(center);
            if (hex.IsSame(hover) && hoverSize == size) return;
            bool changed = TintPreview(Color.clear);
            preview.Clear();
            hex.Spiral(size, preview);
            changed |= TintPreview(Color.cyan);
            if (changed) Grid.ApplyRangMask();
            hover = hex;
            hoverSize = size;
        }

        bool TintPreview(Color32 color)
        {
            var grid = Grid;
            if (preview.Count == 0 || grid == null || !grid.RangeMaskTexture) return false;
            var pixels = grid.RangeMaskTexture.GetPixelData<Color32>(0);
            int width = grid.RangeMaskTexture.width, height = grid.RangeMaskTexture.height;
            bool changed = false;
            foreach (var h in preview)
            {
                var c = Coord.OffsetFromCube(h);
                if ((uint)c.col >= width || (uint)c.row >= height) continue;
                pixels[(height - 1 - c.row) * width + c.col] = color;
                changed = true;
            }
            return changed;
        }

        public void ClearBrushShow()
        {
            if (TintPreview(Color.clear)) Grid.ApplyRangMask();
            preview.Clear();
            hoverSize = -1;
        }

        public override void OnGUI()
        {
            if (editor.LockedBorder > 0 && GUILayout.Button($"已保护外 {editor.LockedBorder} 圈 · 点此调整"))
            {
                editor.OpenBorderCheck();
                return;
            }
            MapEditor.DrawSection("编辑内容");
            int mode = GUILayout.SelectionGrid((int)brushType, Modes, 3);
            if (mode != (int)brushType)
            {
                FinishStroke();
                brushType = (BrushType)mode;
                OnBrushTypeChange();
            }

            if (brushType != BrushType.Unknown)
            {
                MapEditor.DrawSection($"半径 {size}    覆盖 {1 + 3 * size * (size + 1)} 格");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("−", GUILayout.Width(44))) size = Mathf.Max(0, size - 1);
                size = Mathf.RoundToInt(GUILayout.HorizontalSlider(size, 0, 12));
                if (GUILayout.Button("＋", GUILayout.Width(44))) size = Mathf.Min(12, size + 1);
                GUILayout.EndHorizontal();
            }

            if (brushType == BrushType.TerrainType)
            {
                MapEditor.DrawSection("地类编号");
                GUILayout.BeginHorizontal();
                opacity = EditorUtility.IntField(opacity, GUILayout.Width(90));
                var type = GameData.Instance.ScenarioCommonData.TerrainTypes.Get(opacity);
                GUILayout.Label(type?.Name ?? "未定义，无法绘制");
                GUILayout.EndHorizontal();
                int pick = GUILayout.SelectionGrid(opacity < terrainNames.Length ? opacity : -1, terrainNames, 4);
                if (pick >= 0) opacity = pick;
            }
            else if (brushType == BrushType.Area)
            {
                MapEditor.DrawSection("区域编号");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("−", GUILayout.Width(44))) opacity--;
                opacity = EditorUtility.IntField(opacity);
                if (GUILayout.Button("＋", GUILayout.Width(44))) opacity++;
                GUILayout.EndHorizontal();
                if (editor.scenario != null)
                    GUILayout.Label(MapAreaAudit.Valid(editor.scenario, opacity)
                        ? "所属据点  " + editor.scenario.citySet.Get(opacity).Name : "此编号在当前剧本中无有效归属");
                if (GUILayout.Button("地图纠错 · 区域与保留格")) { editor.OpenCorrection(); return; }
                if (opacity >= 1024) GUILayout.Label("信息图仅显示 0 到 1023 号区域。");
            }
            else if (IsFlag(brushType))
            {
                MapEditor.DrawSection(Modes[(int)brushType] + "标记");
                opacity = GUILayout.SelectionGrid(opacity, Flags, 2);
                if (editor.AlternateHeld) GUILayout.Label("反向已开启，当前将" + Flags[1 - opacity] + "标记。");
            }
            else GUILayout.Label("查看地格标记，点按和拖动不会改写数据。");

            MapEditor.DrawSection("地格显示");
            GUILayout.BeginHorizontal();
            bool grid = GUILayout.Toggle(showGrid, "网格", GUI.skin.button);
            if (grid != showGrid)
            {
                showGrid = grid;
                Shader.SetGlobalFloat("_GridFlag", grid ? 1 : 0);
            }
            bool labels = GUILayout.Toggle(showLabels, "标记", GUI.skin.button);
            if (labels != showLabels)
            {
                showLabels = labels;
                ClearLabels();
            }
            infoWindow.visible = GUILayout.Toggle(infoWindow.visible, "信息图", GUI.skin.button);
            GUILayout.EndHorizontal();
            GUILayout.Label("信息图透明度");
            float next = GUILayout.HorizontalSlider(alpha, 0f, 1f);
            if (next != alpha)
            {
                alpha = next;
                Shader.SetGlobalFloat("_terrainTypeAlpha", alpha);
            }
            if (MapEditor.TouchMode) DrawLocal311();
        }

        bool Supports311()
        {
            if (Grid != null && Grid.Supports311) return true;
            editor.autoSave.ShowSaveNotification("地图过小，311 地格至少需要 228 × 228 格。");
            return false;
        }

        public void Load311GridData()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (!Supports311()) return;
            string[] paths = WindowDialog.OpenFileDialog("地格文件(*.SHEX)|*.SHEX\0");
            if (paths != null && paths.Length > 0) Import311(paths[0]);
#endif
        }

        void Import311(string path)
        {
            try
            {
                editor.FinishStroke();
                editor.undoRedoManager.AddCommand(new GridImportCommand(Grid, this, path), true);
                editor.autoSave.ShowSaveNotification("已导入 311 地格，可撤销");
            }
            catch (System.Exception e) { editor.autoSave.ShowSaveNotification("地格导入失败  " + e.Message); }
        }

        public void SaveTo311GridData()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (!Supports311()) return;
            string path = WindowDialog.SaveFileDialog("4791.SHEX", "地格文件(*.SHEX)|*.SHEX\0");
            if (!string.IsNullOrEmpty(path))
                Export311(path.EndsWith(".SHEX", System.StringComparison.OrdinalIgnoreCase) ? path : path + ".SHEX");
#endif
        }

        void Export311(string path)
        {
            try
            {
                editor.FinishStroke();
                Grid.SaveTo311GridData(path);
                editor.autoSave.ShowSaveNotification("已导出  " + System.IO.Path.GetFileName(path));
            }
            catch (System.Exception e) { editor.autoSave.ShowSaveNotification("地格导出失败  " + e.Message); }
        }

        bool showLocalFiles;
        readonly List<string> localFiles = new List<string>();
        int selectedFile;

        static string LocalFolder()
        {
            string folder = MapEditorStorage.Folder("Map");
            System.IO.Directory.CreateDirectory(folder);
            if ((System.IO.File.GetAttributes(Path.CustomEditRootPath) & FileAttributes.ReparsePoint) != 0 ||
                (System.IO.File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("不能通过链接读写地格");
            return folder;
        }

        void RefreshLocalFiles()
        {
            localFiles.Clear();
            selectedFile = 0;
            try
            {
                foreach (string path in System.IO.Directory.EnumerateFiles(LocalFolder()))
                    if (path.EndsWith(".SHEX", System.StringComparison.OrdinalIgnoreCase) &&
                        (System.IO.File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                        localFiles.Add(System.IO.Path.GetFileName(path));
                localFiles.Sort(System.StringComparer.OrdinalIgnoreCase);
            }
            catch (System.Exception e) { editor.autoSave.ShowSaveNotification(e.Message); }
        }

        // 移动端复用自建地图目录。只列出本地地格文件，导出始终创建新副本。
        void DrawLocal311()
        {
            bool show = GUILayout.Toggle(showLocalFiles, "311 地格文件", GUI.skin.button);
            if (show != showLocalFiles)
            {
                showLocalFiles = show;
                if (show) RefreshLocalFiles();
            }
            if (!show) return;
            if (Grid == null || !Grid.Supports311)
            {
                GUILayout.Label("地图至少需要 228 × 228 格。");
                return;
            }
            GUILayout.Label("CustomEdit/Map    ·    .SHEX");
            if (localFiles.Count == 0) GUILayout.Label("目录内暂无地格文件。");
            else
            {
                GUILayout.Label(localFiles[selectedFile]);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("上一份")) selectedFile = (selectedFile + localFiles.Count - 1) % localFiles.Count;
                if (GUILayout.Button("下一份")) selectedFile = (selectedFile + 1) % localFiles.Count;
                if (GUILayout.Button("导入"))
                {
                    try
                    {
                        string path = System.IO.Path.Combine(LocalFolder(), localFiles[selectedFile]);
                        if ((System.IO.File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                            throw new IOException("不能通过链接读取地格");
                        Import311(path);
                    }
                    catch (System.Exception e) { editor.autoSave.ShowSaveNotification(e.Message); }
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("刷新列表")) RefreshLocalFiles();
            if (GUILayout.Button("导出新副本"))
            {
                try
                {
                    string name = "4791_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss_fff",
                        System.Globalization.CultureInfo.InvariantCulture) + ".SHEX";
                    Export311(System.IO.Path.Combine(LocalFolder(), name));
                    RefreshLocalFiles();
                    selectedFile = Mathf.Max(0, localFiles.IndexOf(name));
                }
                catch (System.Exception e) { editor.autoSave.ShowSaveNotification(e.Message); }
            }
            GUILayout.EndHorizontal();
        }
    }
}
