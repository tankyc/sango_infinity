using System.Collections;
using NUnit.Framework;
using Sango.Core;
using Sango.Render;
using Sango.Tools;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using IO = System.IO;
using Cell = Sango.Render.MapGrid.GridData;

namespace Sango.Tests.EditMode
{
    public sealed class MapCorrectionTests
    {
        static Scenario ScenarioData()
        {
            var source = new Scenario { CommonData = new ScenarioCommonData() };
            source.CommonData.TerrainTypes.Add(new TerrainType { Id = 0, moveable = false });
            source.CommonData.TerrainTypes.Add(new TerrainType { Id = 1, moveable = true });
            source.citySet.Add(new City { Id = 1 });
            source.citySet.Add(new Gate { Id = 2, BelongCityId = 1 });
            return source;
        }

        static Cell[,] Grid(int w = 7, int h = 5)
        {
            var cells = new Cell[w,h];
            for (int x=0; x<w; x++)
            for (int y=0; y<h; y++)
                cells[x,y] = new Cell { terrainType = 1, areaId = 1, terrainState = 123 };
            return cells;
        }

        static MapAreaAudit Scan(Cell[,] cells, MapCorrectionLog log = null, MapCellFixItem[] fixes = null) =>
            MapAreaAudit.Scan(cells.GetLength(0), cells.GetLength(1), (x,y) => cells[x,y], ScenarioData(), log, fixes);

        static MapCorrectionLog Parse(string text) => MapCorrectionLog.Parse(new IO.StringReader(text));

        [Test]
        public void LogCountsMessagesDeduplicatesAndDoesNotTrustMissingOrInvalidCoordinates()
        {
            const string line = "[Troop] 地块没有所属城池:3,2!!!\n";
            const string route = "[Person] *甲 找不到 增城 -> 揭阳城 的路径，已强制结束移动\n";
            var log = Parse(line + "#1 random\n" + line + route + route +
                "地块没有所属城池:2,3!!!\n地块没有所属城池:-1,1!!!\n地块没有所属城池:5,2!!!\n" +
                "地块没有所属城池:99,1!!!\n地块没有所属城池:1,1!!!");
            Assert.AreEqual(7, log.CellMessages);
            Assert.AreEqual(6, log.Hits.Count);
            Assert.AreEqual(2, log.RouteMessages);
            Assert.AreEqual(("增城","揭阳城"), log.Routes[0]);
            Assert.AreEqual(1, log.Routes.Count);
            var cells = Grid();
            cells[2,3].areaId = 0;
            cells[3,2].areaId = 11;
            cells[5,2].terrainType = 0;
            cells[6,3].areaId = 0;
            var report = Scan(cells, log);
            Assert.AreEqual(2, report.LogOutside);
            Assert.AreEqual(1, report.LogBlocked);
            Assert.AreEqual(1, report.LogValid);
            Assert.AreEqual(2, report.LogMatched);
            Assert.AreEqual(2, report.Cells[0].Hits);
            Assert.AreEqual(3, report.Cells[0].X);
            Assert.AreEqual(2, report.Plan(true).Length);
            Assert.AreEqual(3, report.Plan(false).Length);
        }

        [TestCase("无错误")]
        [TestCase("地块没有所属城池:0.3,6!!!")]
        [TestCase("地块没有所属城池:2147483648,1!!!")]
        public void UnrelatedTextIsRejected(string text) =>
            Assert.Throws<IO.InvalidDataException>(() => Parse(text));

        [Test]
        public void OnlyPassableOrphansAreProposedAndAllFieldsStayIntactDuringPreview()
        {
            var cells = Grid();
            cells[1,2].areaId = 0;
            cells[2,2].areaId = ushort.MaxValue;
            cells[5,1].areaId = 2;
            cells[5,2].areaId = 0;
            cells[5,2].terrainType = 255;
            var result = Scan(cells);
            Assert.AreEqual(1, result.Invalid);
            Assert.AreEqual(1, result.Missing);
            Assert.AreEqual(2, result.Suggested);
            Assert.AreEqual(0, cells[1,2].areaId);
            Assert.AreEqual(ushort.MaxValue, cells[2,2].areaId);
            Assert.AreEqual(123, cells[2,2].terrainState);
            Assert.AreEqual(2, cells[5,1].areaId);
            Assert.AreEqual(ushort.MaxValue, result.Plan(false)[1].oldValue);
        }

        [TestCase(2, 1, 1)]
        [TestCase(3, 4, 3)]
        public void HexParityAndMixedBoundaryBlockTheEntireFill(int x, int neighborX, int neighborY)
        {
            var cells = Grid();
            cells[x,2].areaId = cells[x,3].areaId = 0;
            cells[neighborX,neighborY].areaId = 2;
            var report = Scan(cells);
            Assert.AreEqual(2, report.Cells.Length);
            Assert.Greater(report.Cells[0].Second, 0);
            Assert.IsEmpty(report.Plan(false));
        }

        [Test]
        public void NoJumpAcrossBlockedCellsAndNoGuessOnBlankMap()
        {
            var cells = Grid(4,3);
            foreach (var c in cells) c.areaId = 0;
            cells[3,0].areaId = 2;
            for (int y=0; y<3; y++) cells[2,y].terrainType = 0;
            var report = Scan(cells);
            Assert.AreEqual(8, report.Cells.Length);
            Assert.AreEqual(2, report.Suggested);
            foreach (var change in report.Plan(false))
            {
                Assert.AreEqual(3, change.col);
                Assert.AreEqual(2, change.newValue);
            }
            cells[3,0].areaId = 0;
            Assert.Zero(Scan(cells).Suggested);
        }

        [Test]
        public void RuntimeOverridesAreReadInOrderAndNeverOverwritten()
        {
            var cells = Grid();
            cells[1,1].areaId = cells[2,1].areaId = cells[3,1].areaId = 0;
            var report = Scan(cells, null, new[] {
                new MapCellFixItem { x=1,y=1,area=2 },
                new MapCellFixItem { x=1,y=1,area=998 },
                new MapCellFixItem { x=2,y=1,terrain=0 },
                new MapCellFixItem { x=3,y=1,moveAble=false },
                new MapCellFixItem { x=3,y=1,terrain=1 },
                new MapCellFixItem { x=4,y=1,area=0 },
                new MapCellFixItem { x=-1,y=2,area=1 }
            });
            Assert.AreEqual(1,report.Locked);
            Assert.AreEqual(1,report.Missing);
            Assert.AreEqual(1,report.Covered);
            Assert.AreEqual(3,report.Plan(false)[0].col);
            Assert.AreEqual(1,cells[4,1].areaId);
        }

        [Test]
        public void ReserveUsesAllFourSidesNoDuplicateCornersAndSuppressesAreaRepairs()
        {
            var cells = Grid(9,7);
            foreach (var c in cells) { c.terrainType = 32; c.terrainState = 0; c.areaId = 0; }
            cells[0,0].terrainType = 1;
            cells[8,6].areaId = 42;
            cells[3,1].terrainState = int.MinValue;
            cells[3,5].terrainType = 0;
            cells[2,2].terrainType = 1;
            var common = ScenarioData().CommonData;
            var report = MapBorderAudit.Scan(9,7,2,(x,y)=>cells[x,y],common);
            Assert.AreEqual(9*7 - 5*3, report.Total);
            Assert.AreEqual(4, report.Dirty.Count);
            Assert.AreEqual(1, report.WithArea);
            Assert.AreEqual(1, report.Walkable);
            Assert.AreEqual(1, report.WithFlags);
            Assert.IsTrue(report.CanClear);
            var log = Parse("地块没有所属城池:0,0!!!");
            var areas = MapAreaAudit.Scan(9,7,(x,y)=>cells[x,y],ScenarioData(),log,null,2);
            Assert.AreEqual(1,areas.LogReserved);
            Assert.AreEqual(1,areas.Missing);
            foreach (var old in report.Dirty) old.Write(cells[old.X,old.Y], true);
            Assert.Zero(MapBorderAudit.Scan(9,7,2,(x,y)=>cells[x,y],common).Dirty.Count);
            Assert.AreEqual(1,cells[2,2].terrainType);
            foreach (var old in report.Dirty) old.Write(cells[old.X,old.Y], false);
            Assert.AreEqual(int.MinValue,cells[3,1].terrainState);
            Assert.AreEqual(42,cells[8,6].areaId);
            Assert.IsTrue(report.SameChanges(MapBorderAudit.Scan(9,7,2,(x,y)=>cells[x,y],common)));
            cells[8,6].terrainState = 10;
            Assert.IsFalse(report.SameChanges(MapBorderAudit.Scan(9,7,2,(x,y)=>cells[x,y],common)));
        }

        [Test]
        public void UnsafeWidthWalkableOutsideAndScenarioObjectsStopBorderCleaning()
        {
            var cells = Grid();
            var scenario = ScenarioData();
            var common = scenario.CommonData;
            Assert.AreEqual(2,MapBorderAudit.Limit(7,5));
            Assert.Throws<System.ArgumentOutOfRangeException>(()=>MapBorderAudit.Scan(7,5,3,(x,y)=>cells[x,y],common));
            Assert.IsFalse(MapBorderAudit.Scan(7,5,0,(x,y)=>cells[x,y],common).CanClear);
            scenario.citySet.Get(1).x = scenario.citySet.Get(1).y = 0;
            scenario.citySet.Get(2).x = scenario.citySet.Get(2).y = 2;
            scenario.buildingSet.Add(new Building { Id=1,x=6,y=4 });
            scenario.troopsSet.Add(new Troop { Id=1,cellPos=new CellXY(0,3) });
            var report = MapBorderAudit.Scan(7,5,1,(x,y)=>cells[x,y],common,scenario,
                new [] { new MapCellFixItem{ x=2,y=0,moveAble=true } });
            Assert.IsFalse(report.CanClear);
            Assert.AreEqual(4,report.Obstacles.Count);
            common.TerrainTypes.Add(new TerrainType { Id=32,moveable=true });
            Assert.IsFalse(MapBorderAudit.Scan(7,5,1,(x,y)=>cells[x,y],common).CanClear);
        }

        static void CheckIslandAndBorder(MapEditor editor)
        {
            var grid = editor.map.mapGrid;
            var history = editor.undoRedoManager;
            var cell = grid.GetGridData(0,0);
            cell.terrainType = 1;
            cell.areaId = 1;
            cell.terrainState = unchecked((int)0x80001034);
            editor.OpenBorderCheck();
            int width = GameSetting.Instance.MapEdgeReserveCells;
            Assert.AreEqual(256*256 - (256-2*width)*(256-2*width),editor.BorderReport.Total);
            editor.SetCheckWidth(1);
            Assert.IsTrue(editor.BorderReport.CanClear);
            cell.areaId = 2;
            Assert.IsFalse(editor.ClearBorder());
            editor.ScanCorrections();
            Assert.IsTrue(editor.ClearBorder());
            Assert.Zero(editor.BorderReport.Dirty.Count);
            Assert.AreEqual(32,cell.terrainType);
            Assert.Zero(cell.terrainState);
            Assert.Zero(cell.areaId);
            Assert.IsFalse(grid.GetMovable(cell));
            Assert.AreEqual(1,editor.LockedBorder);
            editor.grid_brush.ApplyCell(GridBrush.BrushType.Area,0,0,55,new Sango.Tools.UndoRedo.GridStroke());
            Assert.Zero(cell.areaId);
            Assert.IsTrue(history.Undo());
            Assert.AreEqual(2,cell.areaId);
            Assert.AreEqual(1,cell.terrainType);
            Assert.AreEqual(unchecked((int)0x80001034),cell.terrainState);
            Assert.IsTrue(history.Redo());
            Assert.Zero(cell.areaId);
            Assert.AreEqual(width,GameSetting.Instance.MapEdgeReserveCells);

            // Use the actual main component of #1. A second artificial island around
            // the target must not be treated as evidence for a correction.
            var island = grid.GetGridData(194,32);
            Assert.AreEqual(1,island.areaId);
            island.areaId = 2;
            int state = island.terrainState;
            editor.ScanCorrections();
            int index = editor.IslandReport.FindIndex(issue=>issue.X==194 && issue.Y==32);
            Assert.GreaterOrEqual(index,0);
            Assert.AreEqual(1,editor.IslandReport[index].Suggested, editor.IslandReport[index].Reason);
            Assert.AreEqual(2,island.areaId);
            Assert.IsTrue(editor.CorrectIsland(index));
            Assert.AreEqual(1,island.areaId);
            Assert.AreEqual(state,island.terrainState);
            Assert.IsTrue(history.Undo());
            Assert.AreEqual(2,island.areaId);
            Assert.IsTrue(history.Redo());
            Assert.AreEqual(1,island.areaId);
            TestContext.WriteLine($"Camera reserve {width}, cleaned border, protected brush, island correction and history passed.");
        }

        static void CheckDefault(MapEditor editor)
        {
            var grid = editor.map.mapGrid;
            var scenario = editor.scenario;
            var history = editor.undoRedoManager;
            // Insert two defects into a homogeneous, passable part of the live test grid.
            for (int x=2; x<grid.bounds.x-3; ++x)
            for (int y=2; y<grid.bounds.y-3; ++y)
            {
                var cell = grid.GetGridData(x,y);
                ushort id = cell.areaId;
                if (!MapAreaAudit.Valid(scenario, id)) continue;
                bool ok = true;
                for (int i=x-1; i<=x+1; ++i)
                for (int j=y-1; j<=y+2; ++j)
                {
                    var q = grid.GetGridData(i,j);
                    ok &= q.areaId == id && scenario.CommonData.TerrainTypes.Get(q.terrainType)?.moveable == true;
                }
                if (!ok) continue;
                var second = grid.GetGridData(x,y+1);
                cell.areaId = 0;
                second.areaId = ushort.MaxValue;
                var log = Parse($"[Troop] 地块没有所属城池:{x},{y}!!!");
                editor.UseCorrectionLog(log);
                Assert.AreEqual(1, editor.AreaReport.LoggedSuggestions);
                Assert.IsFalse(editor.ApplyCorrections(false, true, 0, 0));
                cell.areaId = id;
                Assert.IsFalse(editor.ApplyCorrections(true, true), "Never apply a stale preview.");
                Assert.Zero(history.Count);
                cell.areaId = 0;
                editor.ScanCorrections();
                Assert.IsTrue(editor.ApplyCorrections(true, true));
                Assert.AreEqual(id,cell.areaId);
                Assert.AreEqual(ushort.MaxValue,second.areaId);
                Assert.IsTrue(history.Undo());
                Assert.IsNull(editor.AreaReport);
                Assert.Zero(cell.areaId);
                editor.ScanCorrections();
                Assert.IsTrue(editor.ApplyCorrections(false, true, 0, id));
                Assert.IsTrue(history.Undo());
                editor.ScanCorrections();
                Assert.IsTrue(editor.ApplyCorrections(true, false));
                Assert.AreEqual(1,history.Count);
                Assert.IsTrue(editor.autoSave.IsDirty);
                Assert.AreEqual(id,cell.areaId);
                Assert.AreEqual(id,second.areaId);
                Assert.IsTrue(history.Undo());
                Assert.Zero(cell.areaId);
                Assert.AreEqual(ushort.MaxValue,second.areaId);
                Assert.IsTrue(history.Redo());
                Assert.AreEqual(id,cell.areaId);
                Assert.AreEqual(id,second.areaId);
                TestContext.WriteLine($"Repaired ({x},{y}) and ({x},{y+1}) to #{id}, log scope, manual, undo and redo passed.");
                return;
            }
            Assert.Fail("No passable sample");
        }

        [UnityTest]
        public IEnumerator PreviewApplyUndoSaveAndReopen()
        {
            yield return new EnterPlayMode();
            if (!UnityEngine.Object.FindObjectOfType<GameStart>())
                yield return SceneManager.LoadSceneAsync("Game");
            for (int i = 0; i < 120 && Window.Instance.GetWindow("window_start")?.ugui_instance == null; i++)
                yield return null;
            Game.Instance.EnterMapEditor();
            yield return null;
            yield return null;
            var editor = MapEditor.Active;
            string dir = IO.Path.Combine(IO.Path.GetTempPath(),"MapFix-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                editor.OpenDocument(IO.Path.Combine(Path.ContentRootPath,"Map","DefaultMap.bin"),false);
                editor.SelectTool(MapEditor.Tool.Grid);
                editor.OpenCorrection();
                Assert.IsNull(editor.AreaReport);
                yield return null;
                editor.LoadScenario(IO.Path.Combine(Path.ContentRootPath,"Scenario","Scenario.json"));
                Assert.IsNotNull(editor.scenario);
                Assert.IsNotNull(editor.AreaReport);
                int original = editor.AreaReport.Cells.Length;
                yield return null;
                CheckDefault(editor);
                yield return null;
                editor.ScanCorrections();
                Assert.LessOrEqual(editor.AreaReport.Cells.Length,original);
                CheckIslandAndBorder(editor);
                string path = IO.Path.Combine(dir,"修正后.bin");
                Assert.IsTrue(editor.SaveDocument(path, false));
                editor.OpenDocument(path, false);
                Assert.IsNull(editor.AreaReport);
                editor.OpenCorrection();
                yield return null;
                Assert.IsNotNull(editor.AreaReport);
                Assert.Zero(editor.map.mapGrid.GetGridData(0,0).areaId);
                Assert.Zero(editor.map.mapGrid.GetGridData(0,0).terrainState);
                Assert.AreEqual(32,editor.map.mapGrid.GetGridData(0,0).terrainType);
                Assert.AreEqual(1,editor.map.mapGrid.GetGridData(194,32).areaId);
                Assert.Zero(editor.LockedBorder);
                Assert.Zero(editor.AreaReport.LogMatched);
                Assert.Zero(editor.undoRedoManager.Count);
            }
            finally
            {
                if (editor) UnityEngine.Object.Destroy(editor.gameObject);
                if (IO.Directory.Exists(dir)) IO.Directory.Delete(dir,true);
            }
            for (int i = 0; i < 200 && MapEditor.IsEditOn; i++) yield return null;
            yield return new ExitPlayMode();
        }
    }
}
