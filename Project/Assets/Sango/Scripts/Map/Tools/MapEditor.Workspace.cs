using Sango.Render;
using UnityEngine;
using Edit = Sango.Tools.UndoRedo.TerrainEditCommand.EditType;
using Box = UnityEngine.Rect;
using Palette = Sango.Tools.MapEditorTheme;

namespace Sango.Tools
{
    public partial class MapEditor
    {
        enum Drawer { None, Properties, File, View, Exit, ClearHistory, Correction }
        static readonly string[] ToolNames = { "漫游", "地形", "地格", "模型", "标记", "城池", "天空", "特效" };
        static readonly string[] Seasons = { "秋", "春", "夏", "冬" };
        static readonly string[] ToolTips =
        {
            "拖动平移地图", "拖动绘制地形", "拖动涂绘地格", "选择模型后点按放置", "点按标记可选中并移动", "点按城池选择目标", "选择分区后拖动涂绘", "点选标记或放置特效"
        };
        const string LeftKey = "MapStudio.PanelLeft";
        Drawer drawer;
        MapEditorTheme theme;
        Vector2 scrollPosition;
        PanelSwipe panelSwipe;
        bool leftHand;
        string status, document;
        int lastColumn = int.MinValue, lastRow, lastTool = -1;
        string lastPath;
        bool wasDirty;
        MapWorkspaceLayout Layout => new MapWorkspaceLayout(Screen.width, Screen.height, Screen.safeArea,
            Screen.dpi, TouchMode, leftHand);
        internal static Box GuiBounds => Active ? Active.Layout.Bounds : new Box(0, 0, Screen.width, Screen.height);
        internal static float GuiScale => Active ? Active.Layout.Scale : 1;
        internal static GUISkin WorkspaceSkin => Active ? Active.theme?.Skin : null;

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
            panelSwipe = default;
            scrollPosition = Vector2.zero;
            mouseValid = false;
            if (Event.current != null) GUI.FocusControl(null);
        }

        void ToggleDrawer(Drawer next) => OpenDrawer(drawer == next ? Drawer.None : next);

        internal static void Fill(Box area, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(area, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        internal static void DrawPanel(Box area)
        {
            Fill(area, Palette.Panel);
            Fill(new Box(area.x, area.y, area.width, 2), Palette.Jade);
        }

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

        bool Button(Box rect, string text, bool chosen = false, bool enabled = true)
        {
            bool previous = GUI.enabled;
            GUI.enabled = previous && enabled;
            bool result = GUI.Button(rect, text, chosen ? theme.Chosen : theme.Button);
            GUI.enabled = previous;
            return result;
        }

        void OnGUI()
        {
            if (Active != this || windows == null) return;
            var layout = Layout;
            if (Event.current.type == EventType.MouseMove) return;
            theme ??= new MapEditorTheme();
            var previous = GUI.skin;
            var matrix = GUI.matrix;
            var enabled = GUI.enabled;
            var color = GUI.color;
            var background = GUI.backgroundColor;
            try
            {
                GUI.matrix = Matrix4x4.Scale(new Vector3(layout.Scale, layout.Scale, 1));
                GUI.skin = theme.Skin;
                GUI.enabled = enabled && !windows.IsModalOpen && !Confirming;
                if (!IsMapReady) DrawStart(layout);
                else
                {
                    if (Event.current.type == EventType.Repaint && !windows.IsModalOpen && !Confirming)
                    {
                        if (tool == Tool.Model) model_brush.DrawSelectionHud();
                        if (tool == Tool.Sky) skyBrush.DrawOverlay();
                        if (tool == Tool.Effect) effectBrush.DrawOverlay(sceneCamera, layout);
                    }
                    DrawHeader(layout);
                    DrawTools(layout);
                    if (drawer == Drawer.None)
                    {
                        if (inspectingFault) DrawCorrectionMarker(layout);
                        else if (!terrain_brush.ReadingScreen) DrawStatus(layout);
                    }
                    else if (!Confirming) DrawDrawer(layout);
                }
                GUI.enabled = enabled;
                GUI.backgroundColor = background;
                GUI.color = color;
                if (Confirming) DrawConfirm(layout);
                if (windows.IsModalOpen)
                {
                    Fill(layout.Bounds, new Color(0, .05f, .07f, .62f));
                    windows.Draw();
                }
                if (!terrain_brush.ReadingScreen) autoSave.DrawSaveNotification();
            }
            finally
            {
                GUI.enabled = enabled;
                GUI.color = color;
                GUI.backgroundColor = background;
                GUI.skin = previous;
                GUI.matrix = matrix;
            }
        }

        void DrawStart(MapWorkspaceLayout layout)
        {
            theme.DrawContours(new Box(0, 0, Screen.width / layout.Scale, Screen.height / layout.Scale));
            var card = layout.Center(510, 324);
            DrawPanel(card);
            float x = card.x + 24, y = card.y + 18, w = card.width - 48;
            GUI.Label(new Box(x, y, w, 22), "无限三国    /    地图工坊", theme.Section);
            GUI.Label(new Box(x, y + 32, w, 46), "地图编辑器", theme.Hero);
            GUI.Label(new Box(x, y + 85, w, 24), "新建一张地图，或继续编辑已有的地图与剧本。", theme.Hint);
            if (Button(new Box(x, y + 125, w, 50), "打开地图", true)) OpenMapDialog();
            float half = (w - 10) * .5f;
            if (Button(new Box(x, y + 185, half, 46), "新建地图")) windows.ShowNewMapWindow();
            if (Button(new Box(x + half + 10, y + 185, half, 46), "从剧本打开")) OpenScenarioDialog(true);
            if (Button(new Box(x, y + 246, half, 38), "编辑器设置")) windows.ShowSettingsWindow();
            if (Button(new Box(x + half + 10, y + 246, half, 38), "返回主菜单")) ExitWorkspace();
        }

        void DrawHeader(MapWorkspaceLayout layout)
        {
            Box bar = layout.Header;
            Fill(bar, Palette.Ink);
            float x = bar.x + 6, y = bar.y + 6;
            bool narrow = bar.width < 630;
            float unit = narrow ? (bar.width - 32) / 6 : 72;
            Box Cell(int i) => new Box(x + (unit + 4) * i, y, unit, 42);
            if (Button(Cell(0), "文件", drawer == Drawer.File)) ToggleDrawer(Drawer.File);
            if (Button(Cell(1), "视图", drawer == Drawer.View)) ToggleDrawer(Drawer.View);
            if (!narrow)
            {
                if (lastPath != lastSavedPath || document == null || wasDirty != autoSave.IsDirty)
                {
                    lastPath = lastSavedPath;
                    wasDirty = autoSave.IsDirty;
                    string name = string.IsNullOrEmpty(lastPath) ? map.WorkContent :
                        System.IO.Path.GetFileNameWithoutExtension(lastPath);
                    document = (wasDirty ? "●  " : "") + name + "    " + map.mapWidth + " × " + map.mapHeight;
                }
                GUI.Label(new Box(x + 163, y, bar.width - 490, 42), document, theme.Section);
            }
            x = bar.xMax - 6 - 4 * unit - 12;
            if (Button(Cell(0), "撤销", false, undoRedoManager.CanUndo)) Undo();
            if (Button(Cell(1), "重做", false, undoRedoManager.CanRedo)) Redo();
            if (Button(Cell(2), drawer == Drawer.Properties ? "收起" : "属性", drawer == Drawer.Properties))
                ToggleDrawer(Drawer.Properties);
            if (Button(Cell(3), autoSave.IsDirty ? "保存*" : "保存", true)) Save();
        }

        void DrawTools(MapWorkspaceLayout layout)
        {
            Box strip = layout.Tools;
            Fill(strip, Palette.Ink);
            for (int i = 0; i < ToolNames.Length; ++i)
                if (Button(layout.ToolButton(i), ToolNames[i], (int)tool == i)) SelectTool((Tool)i);
        }

        void DrawStatus(MapWorkspaceLayout layout)
        {
            var bar = layout.Status;
            Fill(bar, Palette.Panel);
            if (status == null || lastColumn != SelectedCoord.col || lastRow != SelectedCoord.row || lastTool != (int)tool)
            {
                lastColumn = SelectedCoord.col;
                lastRow = SelectedCoord.row;
                lastTool = (int)tool;
                status = $"{lastColumn}, {lastRow}    " + (tool == Tool.Pan && !TouchMode
                    ? "中键平移 · 滚轮缩放 · 右键旋转" : ToolTips[lastTool]);
            }
            string hint = SamplingArmed ? (TouchMode ? "松开取样 · 双指取消" : "松开鼠标取样")
                : tool == Tool.Effect ? effectBrush.Hint : tool == Tool.Model ? model_brush.Hint : status;
            GUI.Label(new Box(bar.x + 10, bar.y, bar.width - 16, bar.height), hint, theme.Caption);
        }

        void DrawDrawer(MapWorkspaceLayout layout)
        {
            Box p = layout.Panel;
            DrawPanel(p);
            string title = drawer == Drawer.Correction ? "地图纠错" : drawer == Drawer.File ? "地图与剧本" : drawer == Drawer.View ? "视图与显示" : ToolNames[(int)tool];
            GUI.Label(new Box(p.x + 14, p.y + 5, 152, 40), title, theme.Title);
            if (TouchMode)
            {
                float jump = Mathf.Max(50, p.height - 92);
                if (Button(new Box(p.xMax - 198, p.y + 4, 60, 44), "上翻")) scrollPosition.y = Mathf.Max(0, scrollPosition.y - jump);
                if (Button(new Box(p.xMax - 134, p.y + 4, 60, 44), "下翻")) scrollPosition.y += jump;
            }
            if (Button(new Box(p.xMax - 70, p.y + 4, 62, 44), "收起"))
            {
                OpenDrawer(Drawer.None);
                return;
            }
            var viewport = new Box(p.x + 8, p.y + 51, p.width - 16, p.height - 59);
            panelSwipe.Handle(viewport, ref scrollPosition);
            GUILayout.BeginArea(viewport);
            scrollPosition = GUILayout.BeginScrollView(scrollPosition, false, true);
            switch (drawer)
            {
                case Drawer.Correction: DrawCorrections(); break;
                case Drawer.File: DrawFiles(); break;
                case Drawer.View: DrawView(); break;
                case Drawer.Properties: DrawProperties(); break;
            }
            GUILayout.Space(14);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        void DrawFiles()
        {
            DrawSection("地图文件");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("新建")) windows.ShowNewMapWindow();
            if (GUILayout.Button("打开")) OpenMapDialog();
            if (GUILayout.Button("另存为")) SaveMapAsDialog();
            GUILayout.EndHorizontal();
            if (GUILayout.Button("地图纠错 · 归属 / 孤岛 / 边缘 / 城路")) OpenCorrection();
            if (GUILayout.Button("程序化生成地形")) windows.ShowMapGenWindow();
            if (GUILayout.Button("放大两倍导出")) SaveScaleMapDialog();
            DrawSection("关联剧本");
            if (GUILayout.Button("从剧本打开地图")) OpenScenarioDialog(true);
            if (GUILayout.Button("向当前地图载入剧本")) OpenScenarioDialog(false);
            if (GUILayout.Button("剧本编辑器")) OpenScenarioMakerWindow();
            DrawSection("编辑记录");
            if (GUILayout.Button("查看历史记录")) operationHistoryWindow.ToggleWindow();
            if (GUILayout.Button("清空历史记录")) OpenDrawer(Drawer.ClearHistory);
            #if UNITY_STANDALONE_WIN
            {
                DrawSection("原版 311 地格");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("导入地格")) grid_brush.Load311GridData();
                if (GUILayout.Button("导出地格")) grid_brush.SaveTo311GridData();
                GUILayout.EndHorizontal();
            }
            #endif
            DrawSection("工作区");
            if (GUILayout.Button("编辑器设置")) windows.ShowSettingsWindow();
            if (GUILayout.Button("返回主菜单")) OpenDrawer(Drawer.Exit);
        }

        void DrawView()
        {
            DrawSection("相机");
            if (GUILayout.Button("回到地图中心")) ResetCamera();
            if (!TouchMode && GUILayout.Button(ViewIs311Camera ? "切换到自由相机" : "切换到游戏相机"))
                SetCameraControlType(ViewIs311Camera ? 0 : 1);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("左转")) map.mapCamera.RotateCamera(new Vector2(-300, 0));
            if (GUILayout.Button("俯视")) map.mapCamera.lookRotate = new Vector3(90, MapCamera.NorthYaw, 0);
            if (GUILayout.Button("右转")) map.mapCamera.RotateCamera(new Vector2(300, 0));
            GUILayout.EndHorizontal();
            DrawSection("季节与光照");
            int season = GUILayout.SelectionGrid(map.curSeason, Seasons, 4);
            if (season != map.curSeason)
            {
                map.curSeason = season;
                foreach (var brush in brushes) brush.OnSeasonChanged(season);
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("灯光")) windows.ShowLightWindow();
            if (GUILayout.Button("雾效")) windows.ShowFogWindow();
            if (GUILayout.Button(RenderSettings.fog ? "关闭雾" : "开启雾")) RenderSettings.fog = !RenderSettings.fog;
            GUILayout.EndHorizontal();
            DrawSection("导入 BMP 位图");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("高度")) SelectBitmap(Edit.Height);
            if (GUILayout.Button("图层")) SelectBitmap(Edit.Texture);
            if (GUILayout.Button("水域")) SelectBitmap(Edit.Water);
            GUILayout.EndHorizontal();
            DrawBitmapList();
            DrawSection("布局");
            if (GUILayout.Button("保存布局")) SaveLayout();
            if (GUILayout.Button(leftHand ? "面板停靠到右侧" : "面板停靠到左侧"))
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
            GUILayout.Label(bitmapFiles.Length == 0 ? "请把 BMP 放入 CustomEdit/MapExports" :
                "选择导入的" + (bitmapType == Edit.Height ? "高度" : bitmapType == Edit.Texture ? "图层" : "水域") + "文件");
            int end = Mathf.Min((bitmapPage + 1) * 6, bitmapFiles.Length);
            for (int i = bitmapPage * 6; i < end; i++)
            {
                if (!GUILayout.Button(System.IO.Path.GetFileName(bitmapFiles[i]))) continue;
                ImportBitmap(bitmapFiles[i]);
                bitmapFiles = null;
                return;
            }
            GUILayout.BeginHorizontal();
            if (bitmapPage > 0 && GUILayout.Button("上一页")) bitmapPage--;
            if (end < bitmapFiles.Length && GUILayout.Button("下一页")) bitmapPage++;
            if (GUILayout.Button("取消")) bitmapFiles = null;
            GUILayout.EndHorizontal();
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
                GUILayout.Label(TouchMode ? "单指拖动画布，双指平移或缩放。选择笔刷后，用一根手指绘制，双指仍可导航。"
                    : "中键平移，右键旋转，滚轮缩放。Ctrl + S 保存，Ctrl + Z 撤销，Ctrl + Y 重做。");
                DrawView();
                return;
            }
            if (tool == Tool.City && scenario == null)
            {
                GUILayout.Label("载入剧本后，可在当前地图上创建、移动和连接城池。");
                if (GUILayout.Button("载入剧本")) OpenScenarioDialog(false);
                return;
            }
            GUILayout.BeginHorizontal();
            if (tool == Tool.Grid || tool == Tool.Terrain || tool == Tool.Sky) DrawSampleToggle();
            if (tool == Tool.Grid || tool == Tool.Terrain)
                alternate = GUILayout.Toggle(alternate, TouchMode ? "反向" : "反向 (Shift)", GUI.skin.button);
            else if (tool == Tool.Label || tool == Tool.Effect || tool == Tool.Model || tool == Tool.City)
                alternate = GUILayout.Toggle(alternate, "连续放置", GUI.skin.button);
            if (GUILayout.Button("取消操作")) CancelTool();
            GUILayout.EndHorizontal();
            CheckBrush().OnGUI();
        }

        void DrawConfirm(MapWorkspaceLayout layout)
        {
            Fill(layout.Bounds, new Color(0, .05f, .07f, .72f));
            var box = layout.Center(400, 172);
            DrawPanel(box);
            bool exit = drawer == Drawer.Exit;
            GUI.Label(new Box(box.x + 16, box.y + 12, box.width - 32, 38),
                exit ? "返回主菜单？" : "清空历史记录？", theme.Title);
            GUI.Label(new Box(box.x + 16, box.y + 53, box.width - 32, 30),
                exit ? "未保存的更改将丢失。" : "清空后将无法再撤销之前的操作。", theme.Caption);
            float w = (box.width - 42) * .5f;
            if (Button(new Box(box.x + 16, box.y + 108, w, 44), "继续编辑", true)) OpenDrawer(Drawer.None);
            if (Button(new Box(box.xMax - 16 - w, box.y + 108, w, 44), exit ? "离开" : "清空"))
            {
                if (exit) ExitWorkspace();
                else { undoRedoManager.ClearHistory(); OpenDrawer(Drawer.None); }
            }
        }

        void ExitWorkspace()
        {
            Destroy(gameObject);
            Window.Instance.Open("window_start");
        }
    }
}
