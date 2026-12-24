using Sango.Render;
using UnityEngine;
using Edit = Sango.Tools.UndoRedo.TerrainEditCommand.EditType;
using Box = UnityEngine.Rect;

namespace Sango.Tools
{
    public partial class MapEditor
    {
        enum Drawer { None, Properties, File, View, Exit, ClearHistory, Correction, Scenario }
        static readonly string[] ToolNames = { "漫游", "地形", "地格", "模型", "标记", "城池", "天空", "特效" };
        static readonly string[] Seasons = { "秋", "春", "夏", "冬" };
        static readonly string[] ToolTips =
        {
            "拖动平移地图", "拖动绘制地形", "拖动涂绘地格", "选择模型后点按放置", "点按标记可选中并移动", "点按城池选择目标", "选择分区后拖动涂绘", "点选标记或放置特效"
        };
        const string LeftKey = "MapStudio.PanelLeft";
        Drawer drawer;
        MapEditorTheme theme;
        Studio studio;
        internal StudioForm form => studio.Panel;
        internal bool EditingText => UnityEngine.EventSystems.EventSystem.current &&
            UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject is { } current && current &&
            current.TryGetComponent<UnityEngine.UI.InputField>(out var field) && field.isFocused;
        bool leftHand;
        string status, document;
        int lastColumn = int.MinValue, lastRow, lastTool = -1;
        string lastPath;
        bool wasDirty;
        MapWorkspaceLayout Layout => new MapWorkspaceLayout(Screen.width, Screen.height, Screen.safeArea,
            Screen.dpi, TouchMode, leftHand);
        internal static Box GuiBounds => Active ? Active.Layout.Bounds : new Box(0, 0, Screen.width, Screen.height);
        internal static float GuiScale => Active ? Active.Layout.Scale : 1;
        internal static GUISkin WorkspaceSkin => Active ? (Active.theme ??= new MapEditorTheme()).Skin : null;

        const string HistoryKey = "MapStudio.History.";
        void LoadLayout()
        {
            leftHand = PlayerPrefs.GetInt(LeftKey, 0) != 0;
            var window = operationHistoryWindow.window;
            window.windowRect.x = PlayerPrefs.GetFloat(HistoryKey + "X", window.windowRect.x);
            window.windowRect.y = PlayerPrefs.GetFloat(HistoryKey + "Y", window.windowRect.y);
        }

        void SaveLayout()
        {
            var window = operationHistoryWindow.window;
            PlayerPrefs.SetInt(LeftKey, leftHand ? 1 : 0);
            PlayerPrefs.SetFloat(HistoryKey + "X", window.windowRect.x);
            PlayerPrefs.SetFloat(HistoryKey + "Y", window.windowRect.y);
            PlayerPrefs.SetInt(HistoryKey + "Visible", window.visible ? 1 : 0);
            PlayerPrefs.Save();
            autoSave.ShowSaveNotification("已保存面板停靠和历史窗口布局");
        }
        bool Confirming => drawer == Drawer.Exit || drawer == Drawer.ClearHistory;

        bool WorkspaceCovers(Vector2 point)
        {
            var layout = Layout;
            var pos = new Vector2(point.x, Screen.height - point.y) / layout.Scale;
            return !IsMapReady || (inspectingFault && CorrectionBar(layout).Contains(pos)) || layout.Covers(pos, drawer != Drawer.None, Confirming);
        }

        void OpenDrawer(Drawer next)
        {
            FinishStroke();
            ClearIslandHighlight();
            inspectingFault = false;
            drawer = next;
            studio?.Panel.Reset();
            mouseValid = false;
        }

        void ToggleDrawer(Drawer next) => OpenDrawer(drawer == next ? Drawer.None : next);

        internal static void DrawSection(string text)
        {
            GUILayout.Space(5);
            GUILayout.Label(text, Active?.theme?.Section ?? GUI.skin.label, GUILayout.Height(24));
        }

        internal static void DrawScrollButtons(ref Vector2 scroll)
        {
            if (!TouchMode) return;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("上翻")) scroll.y = Mathf.Max(0, scroll.y - 120);
            if (GUILayout.Button("下翻")) scroll.y += 120;
            GUILayout.EndHorizontal();
        }

        void LateUpdate()
        {
            if (Active != this || windows == null) return;
            studio ??= new Studio(this);
            studio.Sync(Layout);
        }

        void BindDrawer()
        {
            switch (drawer)
            {
                case Drawer.Correction: DrawCorrections(); break;
                case Drawer.File: DrawFiles(); break;
                case Drawer.Scenario: DrawScenario(); break;
                case Drawer.View: DrawView(); break;
                case Drawer.Properties: DrawProperties(); break;
            }
        }

        void DrawFiles()
        {
            form.Section("地图文件");
            form.BeginRow();
            if (form.Button("新建")) windows.ShowNewMapWindow();
            if (form.Button("打开")) OpenMapDialog();
            if (form.Button("另存为")) SaveMapAsDialog();
            form.EndRow();
            if (form.Button("地图纠错 · 归属 / 孤岛 / 边缘 / 城路")) OpenCorrection();
            if (form.Button("程序化生成地形")) windows.ShowMapGenWindow();
            if (form.Button("放大两倍导出")) SaveScaleMapDialog();
            form.Section("关联剧本");
            if (form.Button("从剧本打开地图")) OpenScenarioDialog(true);
            if (form.Button("向当前地图载入剧本")) OpenScenarioDialog(false);
            if (form.Button("剧本编辑器")) OpenDrawer(Drawer.Scenario);
            form.Section("编辑记录");
            if (form.Button("查看历史记录")) operationHistoryWindow.ToggleWindow();
            if (form.Button("清空历史记录")) OpenDrawer(Drawer.ClearHistory);
            #if UNITY_STANDALONE_WIN
            {
                form.Section("原版 311 地格");
                form.BeginRow();
                if (form.Button("导入地格")) grid_brush.Load311GridData();
                if (form.Button("导出地格")) grid_brush.SaveTo311GridData();
                form.EndRow();
            }
            #endif
            form.Section("工作区");
            if (form.Button("编辑器设置")) windows.ShowSettingsWindow();
            if (form.Button("返回主菜单")) OpenDrawer(Drawer.Exit);
        }

        void DrawView()
        {
            form.Section("相机");
            if (form.Button("回到地图中心")) ResetCamera();
            if (!TouchMode && form.Button(ViewIs311Camera ? "切换到自由相机" : "切换到游戏相机"))
                SetCameraControlType(ViewIs311Camera ? 0 : 1);
            form.BeginRow();
            if (form.Button("左转")) map.mapCamera.RotateCamera(new Vector2(-300, 0));
            if (form.Button("俯视")) map.mapCamera.lookRotate = new Vector3(90, MapCamera.NorthYaw, 0);
            if (form.Button("右转")) map.mapCamera.RotateCamera(new Vector2(300, 0));
            form.EndRow();
            form.Section("季节与光照");
            int season = form.Choices(map.curSeason, Seasons, 4);
            if (season != map.curSeason)
            {
                map.curSeason = season;
                foreach (var brush in brushes) brush.OnSeasonChanged(season);
            }
            form.BeginRow();
            if (form.Button("灯光")) windows.ShowLightWindow();
            if (form.Button("雾效")) windows.ShowFogWindow();
            if (form.Button(RenderSettings.fog ? "关闭雾" : "开启雾")) RenderSettings.fog = !RenderSettings.fog;
            form.EndRow();
            form.Section("导入 BMP 位图");
            form.BeginRow();
            if (form.Button("高度")) SelectBitmap(Edit.Height);
            if (form.Button("图层")) SelectBitmap(Edit.Texture);
            if (form.Button("水域")) SelectBitmap(Edit.Water);
            form.EndRow();
            DrawBitmapList();
            form.Section("布局");
            if (form.Button("保存布局")) SaveLayout();
            if (form.Button(leftHand ? "面板停靠到右侧" : "面板停靠到左侧"))
            {
                leftHand = !leftHand;
                PlayerPrefs.SetInt(LeftKey, leftHand ? 1 : 0);
            }
        }

        string[] bitmapFiles;
        Edit bitmapType;
        int bitmapPage;

        void SelectBitmap(Edit type)
        {
            try
            {
                bitmapType = type;
                bitmapPage = 0;
                if (Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor)
                {
                    var selected = WindowDialog.OpenFileDialog("位图 (*.bmp)|*.bmp\0");
                    if (selected?.Length > 0 && !string.IsNullOrEmpty(selected[0])) ImportBitmap(selected[0]);
                    return;
                }
                string dir = MapEditorStorage.Folder("MapExports");
                System.IO.Directory.CreateDirectory(dir);
                bitmapFiles = System.Array.FindAll(System.IO.Directory.GetFiles(dir),
                    file => file.EndsWith(".bmp", System.StringComparison.OrdinalIgnoreCase));
                System.Array.Sort(bitmapFiles, System.StringComparer.Ordinal);
            }
            catch (System.Exception e) { autoSave.ShowSaveNotification(e.Message); }
        }

        void DrawBitmapList()
        {
            if (bitmapFiles == null) return;
            form.Label(bitmapFiles.Length == 0 ? "请把 BMP 放入 CustomEdit/MapExports" :
                "选择导入的" + (bitmapType == Edit.Height ? "高度" : bitmapType == Edit.Texture ? "图层" : "水域") + "文件");
            int end = Mathf.Min((bitmapPage + 1) * 6, bitmapFiles.Length);
            for (int i = bitmapPage * 6; i < end; i++)
            {
                if (!form.Button(System.IO.Path.GetFileName(bitmapFiles[i]))) continue;
                ImportBitmap(bitmapFiles[i]);
                bitmapFiles = null;
                return;
            }
            form.BeginRow();
            if (bitmapPage > 0 && form.Button("上一页")) bitmapPage--;
            if (end < bitmapFiles.Length && form.Button("下一页")) bitmapPage++;
            if (form.Button("取消")) bitmapFiles = null;
            form.EndRow();
        }

        void ImportBitmap(string path)
        {
            try
            {
                var command = new UndoRedo.VertexBitmap(map, path, bitmapType);
                undoRedoManager.AddCommand(command, true);
                autoSave.ShowSaveNotification(command.Description + "完成，可撤销");
            }
            catch (System.Exception e) { autoSave.ShowSaveNotification(e.Message); }
        }

        void DrawProperties()
        {
            if (tool == Tool.Pan)
            {
                form.Label(TouchMode ? "单指拖动画布，双指平移或缩放。选择笔刷后，用一根手指绘制，双指仍可导航。"
                    : "中键平移，右键旋转，滚轮缩放。Ctrl + S 保存，Ctrl + Z 撤销，Ctrl + Y 重做。");
                DrawView();
                return;
            }
            if (tool == Tool.City && scenario == null)
            {
                form.Label("载入剧本后，可在当前地图上创建、移动和连接城池。");
                if (form.Button("载入剧本")) OpenScenarioDialog(false);
                return;
            }
            form.BeginRow();
            if (tool == Tool.Grid || tool == Tool.Terrain || tool == Tool.Sky) DrawSampleToggle();
            if (tool == Tool.Grid || tool == Tool.Terrain)
                alternate = form.Toggle(alternate, TouchMode ? "反向" : "反向 (Shift)");
            else if (tool == Tool.Label || tool == Tool.Effect || tool == Tool.Model || tool == Tool.City)
                alternate = form.Toggle(alternate, "连续放置");
            if (form.Button("取消操作")) CancelTool();
            form.EndRow();
            CheckBrush().BindPanel();
        }

        void ExitWorkspace()
        {
            Destroy(gameObject);
            Window.Instance.Open("window_start");
        }
    }
}
