using System;
using System.Collections.Generic;
using Sango.Core;
using Sango.Tools.UndoRedo;
using UnityEngine;
using Box = UnityEngine.Rect;

namespace Sango.Tools
{
    public partial class MapEditor
    {
        MapCorrectionLog correctionLog;
        internal MapAreaAudit AreaReport { get; private set; }
        List<MapRouteAudit.Issue> routeReport;
        int faultIndex, routeIndex, correctionSession;
        bool logOnly, inspectingFault;
        string targetArea = "", scanError;
        Vector3 faultPoint;
        string markerCaption;
        int FaultCount => logOnly ? AreaReport.LogMatched : AreaReport.Cells.Length;

        void ResetCorrections()
        {
            correctionSession++;
            correctionLog = null;
            logOnly = false;
            correctionTab = CheckTab.Areas;
            overrideWidth = null;
            LockedBorder = 0;
            InvalidateCorrections();
        }

        void InvalidateCorrections()
        {
            ClearIslandHighlight();
            AreaReport = null;
            routeReport = null;
            BorderReport = null;
            IslandReport = null;
            borderIndex = obstacleIndex = islandIndex = 0;
            scanError = null;
            inspectingFault = false;
            targetArea = "";
            faultIndex = routeIndex = 0;
        }

        internal void OpenCorrection()
        {
            // Inspection uses pan mode so locating or scrolling cannot paint a cell.
            if (tool != Tool.Pan) SelectTool(Tool.Pan);
            OpenDrawer(Drawer.Correction);
            correctionTab = CheckTab.Areas;
            ScanCorrections();
        }

        internal void ScanCorrections()
        {
            InvalidateCorrections();
            try
            {
                var grid = map.mapGrid;
                int w = grid.bounds.x, h = grid.bounds.y;
                var fixes = MapAreaAudit.ReadFixes(map.FileName);
                reserve = EffectiveWidth;
                widthText = RequestedWidth.ToString();
                BorderReport = CheckBorder(fixes);
                IslandReport = CheckIslands(fixes);
                if (scenario == null) return;
                AreaReport = MapAreaAudit.Scan(w, h, grid.GetGridData, scenario, correctionLog, fixes, reserve);
                routeReport = MapRouteAudit.Scan(scenario, correctionLog?.Routes);
                SelectFault(0);
            }
            catch (Exception e)
            {
                InvalidateCorrections();
                scanError = "检查失败，请核对剧本和 MapFix 配置。 " + e.Message;
            }
        }

        internal void UseCorrectionLog(MapCorrectionLog log)
        {
            correctionLog = log;
            logOnly = log != null && log.Hits.Count != 0;
            correctionTab = log != null && !logOnly ? CheckTab.Routes : CheckTab.Areas;
            ScanCorrections();
        }

        void PickCorrectionLog()
        {
            int session = correctionSession;
            void Error(string why)
            {
                if (this && session == correctionSession) autoSave.ShowSaveNotification(why);
            }
            NativeFilePicker.ReadLogFile(path =>
            {
                if (!this || session != correctionSession) return;
                try { UseCorrectionLog(MapCorrectionLog.Read(path)); }
                catch (Exception e) { Error("日志读取失败  " + e.Message); }
            }, Error);
        }

        void SelectFault(int index)
        {
            faultIndex = FaultCount == 0 ? 0 : (index + FaultCount) % FaultCount;
            int id = FaultCount == 0 ? 0 : AreaReport.Cells[faultIndex].Suggested;
            targetArea = id == 0 ? "" : id.ToString();
        }

        string AreaName(int id) => $"{scenario.citySet.Get(id)?.Name} #{id}";

        void AskCorrect(bool batch, int area = 0)
        {
            var report = AreaReport;
            bool filtered = logOnly;
            int index = faultIndex;
            int count = batch ? filtered ? report.LoggedSuggestions : report.Suggested : 1;
            string prompt = batch
                ? $"将按周边唯一归属修正{(filtered ? "日志命中的" : "全图的")} {count} 格。不同归属的边界和孤立区域保持原状。"
                : $"将 ({report.Cells[index].X},{report.Cells[index].Y}) 的归属改为 {AreaName(area)}。";
            windows.ConfirmCorrection(prompt + " 可整步撤销，保存后写入地图。", () =>
            {
                if (report != AreaReport || !ApplyCorrections(batch, filtered, index, area))
                {
                    ScanCorrections();
                    autoSave.ShowSaveNotification("数据已变化，请查看最新结果");
                }
            });
        }

        // Revalidate the preview, including the active override and the entire boundary,
        // before creating a single undoable command. A stale plan never partially applies.
        internal bool ApplyCorrections(bool batch, bool filtered, int index = 0, int area = 0)
        {
            if (AreaReport == null || scenario == null || undoRedoManager.MaxHistoryCount == 0 ||
                undoRedoManager.MaxHistoryBytes == 0) return false;
            if (!CurrentWidth) return false;
            var live = MapAreaAudit.Scan(map, scenario, correctionLog, reserve);
            GridDataChange[] changes;
            if (batch)
            {
                changes = AreaReport.Plan(filtered);
                if (changes.Length == 0 || changes.Length != (filtered ? live.LoggedSuggestions : live.Suggested))
                    return false;
                int pos = 0;
                foreach (var cell in live.Cells)
                {
                    if (cell.Suggested == 0 || filtered && cell.Hits == 0) continue;
                    var change = changes[pos++];
                    if (change.col != cell.X || change.row != cell.Y ||
                        change.oldValue != cell.Before || change.newValue != cell.Suggested) return false;
                }
            }
            else
            {
                if (!MapAreaAudit.Valid(scenario, area) || (uint)index >= AreaReport.Cells.Length ||
                    (uint)index >= live.Cells.Length) return false;
                var old = AreaReport.Cells[index];
                var now = live.Cells[index];
                if (old.Locked || now.Locked || old.X != now.X || old.Y != now.Y || old.Before != now.Before ||
                    old.First != now.First || old.Second != now.Second) return false;
                changes = new[] { new GridDataChange(old.X, old.Y, old.Before, area) };
            }

            undoRedoManager.AddCommand(new GridEditCommand(grid_brush, GridBrush.BrushType.Area, changes,
                $"纠正地格归属 · {changes.Length} 格"), true);
            ScanCorrections();
            if (!batch && AreaReport != null && FaultCount > 0) SelectFault(Math.Min(index, FaultCount - 1));
            autoSave.ShowSaveNotification($"已修正 {changes.Length} 格 · 可撤销");
            return true;
        }

        void DrawCorrections()
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("重新检查")) ScanCorrections();
            if (GUILayout.Button("导入日志")) PickCorrectionLog();
            if (correctionLog != null && GUILayout.Button("移除日志")) UseCorrectionLog(null);
            GUILayout.EndHorizontal();
            var log = correctionLog;
            if (log != null)
                GUILayout.Label($"日志共 {log.CellMessages} 次缺城、{log.Hits.Count} 格，{log.RouteMessages} 次寻路失败、{log.Routes.Count} 条路线");
            if (BorderReport == null || !CurrentWidth)
            {
                GUILayout.Label(scanError ?? "地图或历史已更改，请重新检查。");
                return;
            }
            DrawCheckTabs();
            if (RequestedWidth != reserve)
                GUILayout.Label("当前保留宽度会覆盖整张地图。边缘清理已停用，请在「边缘」选更小的宽度。");
            if (correctionTab == CheckTab.Border) { DrawBorderCheck(); return; }
            if (correctionTab == CheckTab.Islands) { DrawIslandCheck(); return; }
            if (scenario == null)
            {
                GUILayout.Label("请关联地图对应的剧本，用它核对区域编号和城池连接。可直接扫描，也可导入异常日志。");
                if (GUILayout.Button("向当前地图载入剧本")) OpenScenarioDialog(false);
                return;
            }
            if (correctionTab == CheckTab.Routes) { DrawRouteIssues(); return; }
            var report = AreaReport;
            if (log != null && log.Hits.Count > 0)
            {
                GUILayout.Label($"命中 {report.LogMatched}    已有归属 {report.LogValid}    不可通行 {report.LogBlocked}    越界 {report.LogOutside}    保留格 {report.LogReserved}");
                if (report.LogOutside > 0) GUILayout.Label("日志含图外坐标，请核对地图版本。越界格不会修改。");
                bool wasFiltered = logOnly;
                GUILayout.BeginHorizontal();
                if (GUILayout.Toggle(logOnly, "只看日志命中", GUI.skin.button)) logOnly = true;
                if (GUILayout.Toggle(!logOnly, "全图", GUI.skin.button)) logOnly = false;
                GUILayout.EndHorizontal();
                if (wasFiltered != logOnly) SelectFault(0);
            }
            GUILayout.Label($"可用区   未分配 {report.Missing}    编号失效 {report.Invalid}    配置清空 {report.Locked}");
            if (report.Covered > 0) GUILayout.Label($"另有 {report.Covered} 格由 MapFix 提供归属，另存新图后请复查。");
            if (FaultCount == 0)
            {
                GUILayout.Label(logOnly ? "当前剧本下无匹配的缺城地格。可切换到全图检查。" : "未发现可通行地格缺少所属城池。");
                return;
            }
            DrawFault();
            int count = logOnly ? report.LoggedSuggestions : report.Suggested;
            DrawSection($"批量修正   {count} / {FaultCount} 格");
            GUILayout.Label("只建议填补周边可通行地格归属一致的连片缺口。多城交界和孤立地格请手动指定。");
            if (count > 0 && GUILayout.Button($"按建议修正 {count} 格")) AskCorrect(true);
        }

        void DrawFault()
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("上一格")) SelectFault(faultIndex - 1);
            if (GUILayout.Button($"定位 {faultIndex+1}/{FaultCount}"))
            {
                var current = AreaReport.Cells[faultIndex];
                LocateCorrection(current.X, current.Y);
            }
            if (GUILayout.Button("下一格")) SelectFault(faultIndex + 1);
            GUILayout.EndHorizontal();
            var cell = AreaReport.Cells[faultIndex];
            DrawSection($"({cell.X},{cell.Y})    原区域 {cell.Before}" + (cell.Hits == 0 ? "" : $"    日志 {cell.Hits} 次"));
            if (cell.Locked)
            {
                GUILayout.Label("MapFix 明确清空了此格归属。修改地图不会生效，请检查同名覆盖文件。");
                return;
            }
            if (cell.Suggested > 0) GUILayout.Label("建议归属  " + AreaName(cell.Suggested));
            else if (cell.First == 0) GUILayout.Label("没有相邻有效区域，请核对后填写编号。");
            else
            {
                GUILayout.Label("周边归属不唯一，可选邻城或输入其他编号。");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(AreaName(cell.First))) targetArea = cell.First.ToString();
                if (GUILayout.Button(AreaName(cell.Second))) targetArea = cell.Second.ToString();
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label("归属编号", GUILayout.Width(72));
            targetArea = GUILayout.TextField(targetArea, 5, GUILayout.Width(80));
            if (int.TryParse(targetArea, out int id) && MapAreaAudit.Valid(scenario, id))
            {
                if (GUILayout.Button("改为 " + AreaName(id))) AskCorrect(false, id);
            }
            else GUILayout.Label("请输入有效据点号");
            GUILayout.EndHorizontal();
            if (GUILayout.Button("用区域笔刷手动调整"))
            {
                grid_brush.brushType = GridBrush.BrushType.Area;
                grid_brush.size = 0;
                if (MapAreaAudit.Valid(scenario, id)) grid_brush.opacity = id;
                FocusCorrection(cell.X, cell.Y);
                SelectTool(Tool.Grid);
            }
        }

        void DrawRouteIssues()
        {
            if (routeReport.Count == 0)
            {
                GUILayout.Label("未发现主城路网、邻接或关港归属异常。");
                return;
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("上一项")) routeIndex = (routeIndex + routeReport.Count - 1) % routeReport.Count;
            GUILayout.Label($"{routeIndex + 1} / {routeReport.Count}", GUILayout.Width(85));
            if (GUILayout.Button("下一项")) routeIndex = (routeIndex + 1) % routeReport.Count;
            GUILayout.EndHorizontal();
            var issue = routeReport[routeIndex];
            GUILayout.Label(issue.Message);
            GUILayout.BeginHorizontal();
            if (issue.From != null && GUILayout.Button("定位起点")) LocateCorrection(issue.From.x, issue.From.y);
            if (issue.To != null && GUILayout.Button("定位终点")) LocateCorrection(issue.To.x, issue.To.y);
            GUILayout.EndHorizontal();
            if (issue.From != null && GUILayout.Button("编辑城池连接"))
            {
                FocusCorrection(issue.From.x, issue.From.y);
                SelectTool(Tool.City);
                city_brush.InspectConnections(issue.From);
            }
            GUILayout.Label("主城之间经关港也可通行。单向连接可能是剧本设计，需核实后手动调整，不会自动跨区连线。");
        }

        bool FocusCorrection(int x, int y)
        {
            if (map.mapGrid.GetGridData(x, y) == null)
            {
                autoSave.ShowSaveNotification("据点位于地图外，请核对剧本和地图尺寸");
                return false;
            }
            faultPoint = map.CoordsToPosition(x, y);
            faultPoint.y = Mathf.Max(faultPoint.y, map.mapGrid.GetGridWaterHeight(x, y));
            SetCameraControlType(1);
            map.mapCamera.SetPoseRaw(faultPoint, 145, map.mapCamera.lookRotate);
            SelectedCoord = new Hexagon.Coord(x, y);
            markerCaption = $"({x},{y})    返回地图纠错";
            return true;
        }

        void LocateCorrection(int x, int y)
        {
            if (!FocusCorrection(x, y)) return;
            OpenDrawer(Drawer.None);
            inspectingFault = true;
        }

        static Box CorrectionBar(MapWorkspaceLayout layout)
        {
            var box = layout.Status;
            box.yMin = box.yMax - 46;
            return box;
        }

        void DrawCorrectionMarker(MapWorkspaceLayout layout)
        {
            var point = sceneCamera.WorldToScreenPoint(faultPoint);
            if (point.z > 0 && Event.current.type == EventType.Repaint)
            {
                float x = point.x / layout.Scale, y = (Screen.height - point.y) / layout.Scale;
                Fill(new Box(x-16,y-3,32,6), MapEditorTheme.Ink);
                Fill(new Box(x-3,y-16,6,32), MapEditorTheme.Ink);
                Fill(new Box(x-15,y-1,30,2), MapEditorTheme.Gold);
                Fill(new Box(x-1,y-15,2,30), MapEditorTheme.Gold);
            }
            if (Button(CorrectionBar(layout), markerCaption, true)) OpenDrawer(Drawer.Correction);
        }
    }
}
