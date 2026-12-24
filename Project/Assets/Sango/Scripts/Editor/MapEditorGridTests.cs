using NUnit.Framework;
using Sango.Hexagon;
using Sango.Render;
using Sango.Tools;
using Sango.Tools.UndoRedo;
using IO = System.IO;

namespace Sango.Tests.EditMode
{
    public sealed class MapEditorGridTests
    {
        sealed class Change : IUndoableCommand, IHistoryCost
        {
            public Change(string description, long bytes)
            {
                Description = description;
                HistoryBytes = bytes;
            }
            public int State { get; private set; }
            public int Released { get; private set; }
            public string Description { get; }
            public long HistoryBytes { get; }
            public void Execute() => State++;
            public void Undo() => State--;
            public void Redo() => State++;
            public void Destroy() => Released++;
        }

        [Test]
        public void RepeatedSamplesMergeAndRevertingProducesNoCommand()
        {
            var stroke = new GridStroke();
            stroke.Record(1, 0, 9, 21);
            stroke.Record(1, 0, 21, 65535);
            stroke.Record(0, 1, 12, 5);
            stroke.Record(0, 1, 5, 12);
            stroke.Record(1, 1, 7, 7);
            var result = stroke.Finish();
            Assert.AreEqual(1, result.Length);
            Assert.AreEqual(1, result[0].col);
            Assert.AreEqual(0, result[0].row);
            Assert.AreEqual(9, result[0].oldValue);
            Assert.AreEqual(65535, result[0].newValue);
            Assert.AreEqual(8, System.Runtime.InteropServices.Marshal.SizeOf<GridDataChange>());
            Assert.IsEmpty(stroke.Finish());
        }

        [Test]
        public void GridValuesPreserveOtherFlagsAndFullAreaRange()
        {
            var data = new MapGrid.GridData { terrainType = 4, areaId = 11 };
            GridBrush.Write(GridBrush.BrushType.Interior, data, 1);
            GridBrush.Write(GridBrush.BrushType.Defence, data, 1);
            GridBrush.Write(GridBrush.BrushType.Thief, data, 1);
            GridBrush.Write(GridBrush.BrushType.Interior, data, 0);
            GridBrush.Write(GridBrush.BrushType.Area, data, 65535);
            Assert.AreEqual(1, GridBrush.Read(GridBrush.BrushType.Defence, data));
            Assert.AreEqual(1, GridBrush.Read(GridBrush.BrushType.Thief, data));
            Assert.AreEqual(0, GridBrush.Read(GridBrush.BrushType.Interior, data));
            Assert.AreEqual(4, GridBrush.Read(GridBrush.BrushType.TerrainType, data));
            Assert.AreEqual(65535, GridBrush.Read(GridBrush.BrushType.Area, data));
            Assert.AreEqual(99, GridBrush.Normalize(GridBrush.BrushType.TerrainType, 99));
            Assert.AreEqual(255, GridBrush.Normalize(GridBrush.BrushType.TerrainType, 350));
            Assert.AreEqual(0, GridBrush.Normalize(GridBrush.BrushType.Area, -1));
            Assert.AreEqual(GridBrush.MaskColor(0, 32), GridBrush.MaskColor(data.areaId, 32));
        }

        [Test]
        public void FastDragInterpolatesAdjacentHexesAcrossOddAndEvenColumns()
        {
            var from = Coord.OffsetToCube(13, 7);
            for (int x = 0; x < 32; ++x)
                for (int y = 0; y < 20; ++y)
                {
                    Hex to = Coord.OffsetToCube(x, y);
                    Hex last = from;
                    int steps = last.Distance(to);
                    for (int i = 1; i <= steps; ++i)
                    {
                        var next = GridBrush.Interpolate(from, to, i, steps);
                        Assert.AreEqual(1, last.Distance(next));
                        last = next;
                    }
                    Assert.IsTrue(last.IsSame(to));
                }
        }

        [Test]
        public void DiscardingBranchReleasesItOnceAndKeepsCursorInSync()
        {
            var history = new UndoRedoManager();
            var a = new Change("a", 7);
            var b = new Change("b", 11);
            var c = new Change("c", 4);
            history.AddCommand(a, true);
            history.AddCommand(b, true);
            Assert.IsTrue(history.Undo());
            Assert.IsTrue(history.Undo());
            Assert.IsFalse(history.Undo());
            Assert.AreEqual(2, history.Count);
            Assert.AreEqual(0, history.AppliedCount);
            Assert.AreEqual(18, history.HistoryBytes);
            Assert.AreEqual("a", history.GetNextRedoDescription());
            Assert.IsTrue(history.Redo());
            history.AddCommand(c, true);
            Assert.AreEqual(1, b.Released);
            Assert.AreEqual(0, b.State);
            Assert.AreEqual(1, a.State);
            Assert.AreEqual(11, history.HistoryBytes);
            Assert.IsFalse(history.CanRedo);
            Assert.AreSame(c, history[1]);
            history.Undo();
            history.ClearHistory();
            Assert.AreEqual(1, a.Released);
            Assert.AreEqual(1, b.Released);
            Assert.AreEqual(1, c.Released);
            Assert.AreEqual(0, history.HistoryBytes);
            Assert.IsFalse(history.CanUndo || history.CanRedo);
        }

        [Test]
        public void CountAndMemoryLimitsEvictOldestAndAllowOneLargeStroke()
        {
            var history = new UndoRedoManager { MaxHistoryBytes = 10, MaxHistoryCount = 2 };
            var a = new Change("a", 2);
            var b = new Change("b", 3);
            var c = new Change("c", 4);
            var d = new Change("d", 20);
            history.AddCommand(a);
            history.AddCommand(b);
            history.AddCommand(c);
            Assert.AreEqual(1, a.Released);
            Assert.AreEqual(7, history.HistoryBytes);
            history.MaxHistoryBytes = 6;
            Assert.AreEqual(1, b.Released);
            Assert.AreEqual(4, history.HistoryBytes);
            history.AddCommand(d);
            Assert.AreEqual(1, c.Released);
            Assert.AreEqual(1, history.AppliedCount);
            Assert.AreEqual(20, history.HistoryBytes);
            history.Undo();
            history.MaxHistoryCount = 0;
            Assert.AreEqual(1, d.Released);
            Assert.AreEqual(0, history.Count);
            var e = new Change("e", 1);
            history.AddCommand(e, true);
            Assert.AreEqual(1, e.State);
            Assert.AreEqual(1, e.Released);
            Assert.IsFalse(history.CanUndo);
        }

        [Test]
        public void TimelineJumpPublishesOnceAndHandlesTrimWithRedoPending()
        {
            var history = new UndoRedoManager();
            for (int i = 0; i < 8; ++i) history.AddCommand(new Change(i.ToString(), 17), true);
            int notifications = 0;
            history.HistoryChanged += () => ++notifications;
            Assert.IsTrue(history.MoveTo(3));
            Assert.AreEqual(1, notifications);
            Assert.IsFalse(history.MoveTo(3));
            Assert.IsFalse(history.MoveTo(-1));
            Assert.IsFalse(history.MoveTo(9));
            Assert.AreEqual(1, notifications);
            history.MaxHistoryCount = 4;
            Assert.AreEqual("2", history.GetNextUndoDescription());
            Assert.AreEqual("3", history.GetNextRedoDescription());
            Assert.AreEqual(68, history.HistoryBytes);
            Assert.IsTrue(history.MoveTo(0));
            Assert.IsTrue(history.MoveTo(history.Count));
            Assert.AreEqual(4, notifications);
            for (int i = 0; i < history.Count; ++i)
                Assert.AreEqual(1, ((Change)history[i]).State);
        }

        static MapGrid TestGrid(int width = 228)
        {
            var grid = new MapGrid(null) { bounds = new UnityEngine.Vector2Int(width, 228) };
            grid.InitializeCells();
            return grid;
        }

        static byte[] Make311()
        {
            var bytes = new byte[8 + 200 * 200 * 11];
            System.Text.Encoding.ASCII.GetBytes("SHEX0008").CopyTo(bytes, 0);
            int offset = 8 + (200 * 1 + 7) * 11;
            new byte[] { 4, 255, 42, 12, 6, 1, 0, 1, 9, 13, 2 }.CopyTo(bytes, offset);
            return bytes;
        }

        [Test]
        public void Import311IsUndoableAndExportKeepsOpaqueFieldsAndExistingFiles()
        {
            var grid = TestGrid();
            var cell = grid.GetGridData(29, 35);
            cell.terrainType = 213;
            cell.areaId = 60001;
            cell.terrainState = 1 << 21;
            cell.SetGridState(MapGrid.GridState.Defence, true);
            int flags = cell.terrainState;
            var input = IO.Path.GetTempFileName();
            var output = input + ".SHEX";
            var data = Make311();
            try
            {
                IO.File.WriteAllBytes(input, data);
                var history = new UndoRedoManager();
                var command = new GridImportCommand(grid, null, input);
                history.AddCommand(command, true);
                Assert.AreEqual(1, history.Count);
                Assert.AreEqual(600000, history.HistoryBytes);
                Assert.AreEqual(5, cell.terrainType);
                Assert.AreEqual(256, cell.areaId);
                Assert.IsTrue(cell.HasGridState(MapGrid.GridState.Interior));
                Assert.IsFalse(cell.HasGridState(MapGrid.GridState.Defence));
                Assert.IsTrue(cell.HasGridState(MapGrid.GridState.Thief));
                Assert.AreEqual(1 << 21, cell.terrainState & (1 << 21));
                Assert.AreEqual(31, grid.GetGridData(27, 28).terrainType);
                Assert.IsTrue(history.Undo());
                Assert.AreEqual(213, cell.terrainType);
                Assert.AreEqual(60001, cell.areaId);
                Assert.AreEqual(flags, cell.terrainState);
                Assert.IsNull(grid.Imported311);
                Assert.Throws<IO.InvalidDataException>(() => grid.SaveTo311GridData(output));
                Assert.IsFalse(IO.File.Exists(output));
                Assert.IsTrue(history.Redo());
                history.ClearHistory();
                Assert.AreEqual(0, history.HistoryBytes);
                Assert.Throws<IO.IOException>(() => grid.SaveTo311GridData(input));
                grid.SaveTo311GridData(output);
                Assert.IsTrue(System.Linq.Enumerable.SequenceEqual(data, IO.File.ReadAllBytes(input)));
                Assert.IsTrue(System.Linq.Enumerable.SequenceEqual(data, IO.File.ReadAllBytes(output)));
            }
            finally
            {
                IO.File.Delete(input);
                IO.File.Delete(output);
            }
        }

        [Test]
        public void Invalid311AndSmallMapsLeaveExistingDataIntact()
        {
            var grid = TestGrid();
            var cell = grid.GetGridData(28, 28);
            cell.areaId = 357;
            string path = IO.Path.GetTempFileName();
            try
            {
                var data = Make311();
                IO.File.WriteAllBytes(path, data);
                var small = TestGrid(227);
                Assert.Throws<IO.InvalidDataException>(() => small.LoadFrom311GridData(path));
                Assert.IsNull(small.Imported311);
                data[0] = 0;
                IO.File.WriteAllBytes(path, data);
                Assert.Throws<IO.InvalidDataException>(() => grid.LoadFrom311GridData(path));
                data[0] = (byte)'S';
                using (var file = IO.File.Create(path)) file.Write(data, 0, data.Length - 1);
                Assert.Throws<IO.InvalidDataException>(() => grid.LoadFrom311GridData(path));
                Assert.AreEqual(357, cell.areaId);
                Assert.IsNull(grid.Imported311);
            }
            finally { IO.File.Delete(path); }
        }

        [Test]
        public void ReusedColumnDoesNotReadIntoNextColumnAndRejectsTruncation()
        {
            var bytes = new byte[] { 10, 11, 12, 20, 21, 22, 30 };
            using var reader = new IO.BinaryReader(new IO.MemoryStream(bytes));
            var column = new byte[3];
            MapGrid.ReadColumn(reader, column);
            CollectionAssert.AreEqual(new byte[] { 10, 11, 12 }, column);
            MapGrid.ReadColumn(reader, column);
            CollectionAssert.AreEqual(new byte[] { 20, 21, 22 }, column);
            Assert.Throws<IO.EndOfStreamException>(() => MapGrid.ReadColumn(reader, column));
        }
    }
}
