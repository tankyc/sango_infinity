using System;
using System.Collections.Generic;
using Sango.Core;
using Sango.Tools.UndoRedo;
using UnityEngine;

namespace Sango.Tools
{
    public partial class MapEditor
    {
        enum CheckTab { Areas, Islands, Border, Routes }
        CheckTab correctionTab;
        int? overrideWidth;
        int reserve, islandIndex, borderIndex, obstacleIndex;
        string widthText;
        internal int LockedBorder { get; private set; }
        internal MapBorderAudit BorderReport { get; private set; }
        internal List<MapIslandAudit.Issue> IslandReport { get; private set; }
        int CameraReserve => Mathf.Clamp(GameSetting.Instance.MapEdgeReserveCells, 0, 120);
        int RequestedWidth => overrideWidth ?? CameraReserve;
        int EffectiveWidth => RequestedWidth <= MapBorderAudit.Limit(map.mapGrid.bounds.x,map.mapGrid.bounds.y)
            ? RequestedWidth : 0;
        bool CurrentWidth => reserve == EffectiveWidth;

        internal bool IsProtectedBorder(int x, int y) => LockedBorder > 0 &&
            MapBorderAudit.Contains(x,y,map.mapGrid.bounds.x,map.mapGrid.bounds.y,LockedBorder);

        internal void OpenBorderCheck()
        {
            OpenCorrection();
            correctionTab = CheckTab.Border;
        }

        internal void SetCheckWidth(int? width)
        {
            if (width.HasValue && (width.Value < 0 ||
                width.Value > MapBorderAudit.Limit(map.mapGrid.bounds.x,map.mapGrid.bounds.y)))
                throw new ArgumentOutOfRangeException(nameof(width));
            overrideWidth = width;
            ScanCorrections();
        }

        MapBorderAudit CheckBorder(List<MapCellFixItem> fixes)
        {
            var grid = map.mapGrid;
            return MapBorderAudit.Scan(grid.bounds.x, grid.bounds.y, reserve, grid.GetGridData,
                scenario?.CommonData ?? GameData.Instance.ScenarioCommonData, scenario, fixes);
        }

        List<MapIslandAudit.Issue> CheckIslands(List<MapCellFixItem> fixes)
        {
            var grid = map.mapGrid;
            HashSet<int> exceptions = null;
            if (fixes != null)
                foreach (var fix in fixes)
                {
                    if (fix == null || !fix.area.HasValue || grid.GetGridData(fix.x, fix.y) == null) continue;
                    exceptions ??= new();
                    exceptions.Add(fix.x * grid.bounds.y + fix.y);
                }
            return MapIslandAudit.Scan(grid.bounds.x,grid.bounds.y,grid.GetGridData,scenario,reserve,exceptions);
        }

        void DrawCheckTabs()
        {
            var grid = map.mapGrid;
            GUILayout.Label($"{scenario?.Name ?? "未关联剧本"}    {grid.bounds.x} × {grid.bounds.y} 格    保留 {reserve} 圈");
            if (scenario != null && !string.IsNullOrEmpty(map.FileName) && !MapEditorStorage.FileComparer.Equals(
                System.IO.Path.GetFileNameWithoutExtension(map.FileName), scenario.Info?.mapType))
                GUILayout.Label("剧本地图名与当前文件不同，请核对所选剧本。");
            void Tab(CheckTab tab, string name, int? count)
            {
                if (GUILayout.Toggle(correctionTab == tab, count.HasValue ? $"{name} {count}" : name, GUI.skin.button))
                    correctionTab = tab;
            }
            GUILayout.BeginHorizontal();
            Tab(CheckTab.Areas, "归属", AreaReport?.Cells.Length);
            Tab(CheckTab.Islands, "孤岛", IslandReport.Count);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            Tab(CheckTab.Border, "边缘", BorderReport.Dirty.Count);
            Tab(CheckTab.Routes, "城路", routeReport?.Count);
            GUILayout.EndHorizontal();
        }

        void DrawBorderCheck()
        {
            var report = BorderReport;
            var size = map.mapGrid.bounds;
            int max = MapBorderAudit.Limit(size.x, size.y);
            DrawSection($"四边保留宽度    相机设置 {CameraReserve} 格");
            GUILayout.BeginHorizontal();
            widthText = GUILayout.TextField(widthText, 5, GUILayout.Width(70));
            if (GUILayout.Button("预览宽度"))
            {
                if (int.TryParse(widthText, out int n) && n >= 0 && n <= max) SetCheckWidth(n);
                else autoSave.ShowSaveNotification($"保留宽度可填 0 至 {max}");
            }
            if (GUILayout.Button("跟随相机")) SetCheckWidth(null);
            GUILayout.EndHorizontal();
            if (report != BorderReport) return;
            if (overrideWidth.HasValue) GUILayout.Label("本次检查使用自定宽度，不改变相机设置。");
            if (LockedBorder > 0 && GUILayout.Button($"已保护外 {LockedBorder} 圈 · 解除笔刷保护")) LockedBorder = 0;
            if (reserve == 0) { GUILayout.Label("当前检查不划保留格。"); return; }
            if (LockedBorder != reserve && GUILayout.Button($"保护外 {reserve} 圈，防止地格笔刷误刷")) LockedBorder = reserve;
            GUILayout.Label($"保留 {report.Total} 格    需清理 {report.Dirty.Count} 格\n可通行 {report.Walkable}    有归属 {report.WithArea}    有状态 {report.WithFlags}");
            if (report.UnsafeTerrain)
                GUILayout.Label("当前地类配置不能保证域外地类 32 禁行，已停止清理。");
            if (report.Obstacles.Count > 0)
            {
                var item = report.Obstacles[obstacleIndex];
                GUILayout.Label($"有 {report.Obstacles.Count} 处占用或配置冲突，已阻止清理。请调整范围、据点或覆盖配置。");
                GUILayout.Label($"{item.name}    ({item.x},{item.y})");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("查看占用")) LocateCorrection(item.x,item.y);
                if (GUILayout.Button("下一个占用")) obstacleIndex = (obstacleIndex + 1) % report.Obstacles.Count;
                GUILayout.EndHorizontal();
            }
            if (report.Dirty.Count == 0) { GUILayout.Label("保留格均为域外地类，归属与状态已清空。"); return; }
            var c = report.Dirty[borderIndex];
            GUILayout.Label($"({c.X},{c.Y})    地类 {c.Terrain}    区域 {c.Area}    状态 {c.State}" +
                (c.Walkable ? "    可通行" : ""));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("上一格")) borderIndex = (borderIndex + report.Dirty.Count - 1) % report.Dirty.Count;
            if (GUILayout.Button("定位")) LocateCorrection(c.X,c.Y);
            if (GUILayout.Button("下一格")) borderIndex = (borderIndex + 1) % report.Dirty.Count;
            GUILayout.EndHorizontal();
            GUILayout.Label("清理会改为域外地类 32，清零区域编号和全部地格状态。地表高度、水面、贴图和模型保持原样。");
            if (scenario == null) GUILayout.Label("未关联剧本，无法排查边缘据点和部队，建议先载入剧本。");
            if (report.CanClear && GUILayout.Button($"清理并保护 {report.Dirty.Count} 格"))
            {
                string warning = scenario == null ? "未核对剧本占用。" : "";
                windows.ConfirmCorrection($"{warning}清理外 {reserve} 圈的 {report.Dirty.Count} 格（含 {report.Walkable} 个可通行格），并保护地格笔刷。可撤销。", () =>
                {
                    if (report != BorderReport || !ClearBorder())
                    {
                        ScanCorrections();
                        autoSave.ShowSaveNotification("地格或配置已变化，请重新核对");
                    }
                });
            }
        }

        internal bool ClearBorder()
        {
            if (!CurrentWidth || BorderReport?.CanClear != true || undoRedoManager.MaxHistoryCount == 0 ||
                undoRedoManager.MaxHistoryBytes == 0) return false;
            var live = CheckBorder(MapAreaAudit.ReadFixes(map.FileName));
            if (!BorderReport.SameChanges(live)) return false;
            undoRedoManager.AddCommand(new MapBorderAudit.Command(map.mapGrid, grid_brush, live), true);
            LockedBorder = reserve;
            ScanCorrections();
            autoSave.ShowSaveNotification($"已清理 {live.Dirty.Count} 格，外 {reserve} 圈笔刷保护已开启");
            return true;
        }

        void DrawIslandCheck()
        {
            GUILayout.Label("同一编号中，只列出比最大连通块小的区域。并列最大块保留。点击定位查看，确认误刷后再改。");
            if (IslandReport.Count == 0) { GUILayout.Label("可用区未发现区域孤岛。"); return; }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("上一块")) islandIndex = (islandIndex + IslandReport.Count - 1) % IslandReport.Count;
            if (GUILayout.Button($"定位 {islandIndex+1}/{IslandReport.Count}"))
            {
                var here = IslandReport[islandIndex];
                LocateCorrection(here.X,here.Y);
                islandHighlight = here.Indices;
                TintIsland(MapEditorTheme.Gold);
            }
            if (GUILayout.Button("下一块")) islandIndex = (islandIndex + 1) % IslandReport.Count;
            GUILayout.EndHorizontal();
            var item = IslandReport[islandIndex];
            string name = MapAreaAudit.Valid(scenario, item.Area) ? AreaName(item.Area) : $"区域 #{item.Area}";
            DrawSection($"{name}    ({item.X},{item.Y})");
            GUILayout.Label($"孤岛 {item.Size} 格，最大块 {item.Largest} 格。{item.Reason}。");
            if (item.Suggested > 0 && GUILayout.Button($"将此块改为 {AreaName(item.Suggested)}"))
            {
                int index = islandIndex;
                var report = IslandReport;
                windows.ConfirmCorrection($"确认此处为误刷？将 {name} 的这 {item.Size} 格改为 {AreaName(item.Suggested)}。其他分块保留，可撤销。", () =>
                {
                    if (report != IslandReport || !CorrectIsland(index))
                    {
                        ScanCorrections();
                        autoSave.ShowSaveNotification("区域已变化，请重新检查");
                    }
                });
            }
            if (scenario == null && GUILayout.Button("关联剧本核对归属")) OpenScenarioDialog(false);
            if (GUILayout.Button("用区域笔刷手动调整"))
            {
                FocusCorrection(item.X, item.Y);
                grid_brush.brushType = GridBrush.BrushType.Area;
                grid_brush.size = 0;
                grid_brush.opacity = item.Suggested > 0 ? item.Suggested : item.Area;
                SelectTool(Tool.Grid);
            }
        }

        internal bool CorrectIsland(int index)
        {
            if (IslandReport == null || !CurrentWidth || (uint)index >= IslandReport.Count ||
                undoRedoManager.MaxHistoryCount == 0 || undoRedoManager.MaxHistoryBytes == 0) return false;
            var item = IslandReport[index];
            if (item.Suggested <= 0) return false;
            var live = CheckIslands(MapAreaAudit.ReadFixes(map.FileName));
            if ((uint)index >= live.Count) return false;
            var now = live[index];
            if (item.Area != now.Area || item.Size != now.Size || item.Suggested != now.Suggested) return false;
            var before = item.Indices;
            var cells = now.Indices;
            int height = map.mapGrid.bounds.y;
            var changes = new GridDataChange[cells.Length];
            for (int i = 0; i < cells.Length; ++i)
            {
                if (before[i] != cells[i]) return false;
                changes[i] = new GridDataChange(cells[i] / height, cells[i] % height, now.Area, now.Suggested);
            }
            undoRedoManager.AddCommand(new GridEditCommand(grid_brush, GridBrush.BrushType.Area,
                changes, $"修正区域孤岛 · {cells.Length} 格"), true);
            ScanCorrections();
            if (IslandReport?.Count > 0) islandIndex = Math.Min(index,IslandReport.Count-1);
            autoSave.ShowSaveNotification($"已修正孤岛 {cells.Length} 格 · 可撤销");
            return true;
        }

        int[] islandHighlight;
        void TintIsland(Color32 color)
        {
            var grid = map?.mapGrid;
            if (islandHighlight == null || grid == null || !grid.RangeMaskTexture) return;
            var texture = grid.RangeMaskTexture;
            var pixels = texture.GetPixelData<Color32>(0);
            int h = texture.height, w = texture.width;
            foreach (int index in islandHighlight)
                pixels[(h - 1 - index % h) * w + index / h] = color;
            grid.ApplyRangMask();
        }

        void ClearIslandHighlight()
        {
            if (islandHighlight == null) return;
            TintIsland(Color.clear);
            islandHighlight = null;
        }
    }
}
