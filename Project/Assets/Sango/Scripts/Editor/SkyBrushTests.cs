using System;
using NUnit.Framework;
using Sango.Render;
using Sango.Tools;
using Sango.Tools.UndoRedo;
using UnityEngine;
using IO = System.IO;
using Step = Sango.Tools.MapEditorGesture.Action;

namespace Sango.Tests.EditMode
{
    public sealed class SkyBrushTests
    {
        static string Original => IO.Path.GetFullPath(IO.Path.Combine(UnityEngine.Application.dataPath,
            "../../Build/Content/Map/DefaultMap.bin"));
        string folder;

        [SetUp]
        public void CreateFolder()
        {
            folder = IO.Path.Combine(IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            IO.Directory.CreateDirectory(folder);
        }

        [TearDown]
        public void RemoveFiles()
        {
            foreach (string path in IO.Directory.GetFiles(folder)) IO.File.Delete(path);
            IO.Directory.Delete(folder);
        }

        static MapRender MakeMap(string file, int factor, int areas = 8)
        {
            var map = new MapRender { FileName = file, mapWidth = 1024 * factor, mapHeight = 1024 * factor };
            map.mapGrid = new MapGrid(map) { gridSize = 20 };
            map.mapData = new MapData(map);
            var sky = map.mapSkyBox = new MapSkyBox(map);
            for (int i = 0; i < areas; ++i)
            {
                var area = new MapSkyBox.SkyArea(sky) { bounds = new UnityEngine.Rect(120 * i, 0, 120, 100) };
                for (int season = 0; season < 4; ++season)
                {
                    area.seasonTextureNames[season] = $"{San11Sky.SeasonEntries[season]}山_{i}";
                    area.seasonTextures[season] = Texture2D.blackTexture;
                }
                sky.allAreas.Add(area);
            }
            sky.LoadDistantView();
            return map;
        }

        [TestCase(1)]
        [TestCase(2)]
        public void TapAndSampleUseTheSourceGridAndOnlyPaintAddsHistory(int scale)
        {
            var map = MakeMap(Original, scale);
            var sky = map.mapSkyBox;
            var point = new Vector3(1850, 0, 580) * scale;
            var previous = new Vector3(1849.99f, 0, 580) * scale;
            var history = new UndoRedoManager();
            var brush = new SkyBrush(null);
            brush.Attach(sky, history);
            brush.DispatchPointer(Step.Begin, previous, false, true);
            brush.DispatchPointer(Step.Release, point, true, false);
            Assert.AreEqual(4, brush.Selected);
            Assert.Zero(history.Count);
            Assert.IsFalse(sky.SkyDirty);
            brush.DispatchPointer(Step.Begin, previous, false, false);
            brush.DispatchPointer(Step.Release, previous, false, false);
            Assert.AreEqual(4, sky.SkyTable.RegionAt(previous));
            Assert.AreEqual(1, history.Count);
            Assert.IsTrue(sky.SkyDirty);
            brush.Modify(previous, null);
            brush.Modify(Vector3.zero, null);
            Assert.AreEqual(1, history.Count);
            brush.Clear();
            Assert.IsTrue(history.Undo());
            Assert.AreEqual(3, sky.SkyTable.RegionAt(previous));
            Assert.IsTrue(history.Redo());
            Assert.AreEqual(4, sky.SkyTable.RegionAt(previous));
        }

        [Test]
        public void FastDragClipsAtTheBorderAndDoesNotRecordRepeatedStamps()
        {
            byte[] data = IO.File.ReadAllBytes(San11Sky.Locate(Original));
            Array.Clear(data, San11Sky.DistanceBytes, San11Sky.Size * San11Sky.Size);
            var table = new San11Sky(data);
            var stroke = new SkyBrush.SkyStroke(table, 15, 1);
            var start = new Vector3(570, 0, 570);
            var end = new Vector3(4550, 0, 570);
            stroke.Add(start);
            Assert.AreEqual(4, stroke.Count);
            stroke.Add(end);
            stroke.Add(start);
            Assert.AreEqual(400, stroke.Count);
            Assert.Less(stroke.HistoryBytes, San11Sky.FileSize);
            for (int i = 0; i < 400; ++i) Assert.AreEqual(15, table.Region(i));
            table.MarkSaved();
            stroke.Undo();
            Assert.IsTrue(table.Dirty);
            for (int i = 0; i < 400; ++i) Assert.Zero(table.Region(i));
            stroke.Redo();
            Assert.AreEqual(15, table.Region(399));
            Assert.Zero(table.Region(400));
            Assert.Throws<ArgumentOutOfRangeException>(() => table.SetRegion(-1, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => table.SetRegion(0, 16));
        }

        [TestCase(1, 8)]
        [TestCase(2, 0)]
        public void SavesEditedRegionEvenWithoutSeasonImagesAndNeverChangesSource(int scale, int images)
        {
            var original = IO.File.ReadAllBytes(San11Sky.Locate(Original));
            var map = MakeMap(Original, 1, images);
            var sky = map.mapSkyBox;
            var brush = new SkyBrush(null);
            brush.Attach(sky, new UndoRedoManager());
            var point = new Vector3(1560, 0, 2560);
            int index = sky.SkyTable.IndexAt(point);
            brush.Selected = 14;
            brush.Modify(point, null);
            string path = IO.Path.Combine(folder, "远景.副本.bin");
            string output = IO.Path.ChangeExtension(path, ".sky");
            Assert.IsTrue(San11Sky.WriteScaled(map, scale, output));
            Assert.IsTrue(sky.SkyDirty, "写暂存文件不能提交保存状态");
            CollectionAssert.AreEqual(original, IO.File.ReadAllBytes(San11Sky.Locate(Original)));
            original[San11Sky.DistanceBytes + index] = 14;
            CollectionAssert.AreEqual(original, IO.File.ReadAllBytes(output));
            var reopened = MakeMap(path, scale);
            Assert.AreEqual(14, reopened.mapSkyBox.SkyTable.RegionAt(point * scale));
            sky.MarkSkySaved();
            Assert.IsFalse(sky.SkyDirty);
        }

        [Test]
        public void CorruptSiblingCannotBePaintedOrSilentlyOverwritten()
        {
            string file = IO.Path.Combine(folder, "损坏.bin");
            string skyFile = IO.Path.ChangeExtension(file, ".sky");
            IO.File.WriteAllText(skyFile, "damaged");
            var map = MakeMap(file, 1);
            Assert.IsTrue(map.mapSkyBox.InvalidSky);
            var brush = new SkyBrush(null);
            var history = new UndoRedoManager();
            brush.Attach(map.mapSkyBox, history);
            brush.Modify(new Vector3(12, 0, 138), null);
            Assert.Zero(history.Count);
            Assert.Throws<IO.InvalidDataException>(() => San11Sky.WriteScaled(map, 1, skyFile));
            Assert.AreEqual("damaged", IO.File.ReadAllText(skyFile));
        }

        [Test]
        public void EmbeddedAreasPickTheLastRectangleAndRoundTripAllFourNames()
        {
            var map = MakeMap(null, 1, 2);
            var sky = map.mapSkyBox;
            var history = new UndoRedoManager();
            var brush = new SkyBrush(null);
            brush.Attach(sky, history);
            var point = new Vector3(30, 0, 30);
            var first = sky.allAreas[0];
            var names = sky.allAreas[1].seasonTextureNames;
            brush.SuckValue(new Vector3(30, 0, 170), null);
            Assert.AreEqual(1, brush.Selected);
            brush.Modify(point, null);
            Assert.AreSame(names, sky.allAreas[0].seasonTextureNames);
            Assert.IsTrue(history.Undo());
            Assert.AreSame(first, sky.allAreas[0]);
            brush.DispatchPointer(Step.Begin, new Vector3(80, 0, 60), false, false);
            brush.DispatchPointer(Step.Stroke, new Vector3(10, 0, 20), true, false);
            brush.DispatchPointer(Step.Release, new Vector3(10, 0, 20), true, false);
            brush.FinishStroke();
            Assert.AreEqual(2, sky.AreaAt(point));
            Assert.AreEqual(0, sky.AreaAt(new Vector3(5, 0, 5)));
            Assert.AreEqual(1, history.Count);
            Assert.IsTrue(history.Undo());
            Assert.AreEqual(0, sky.AreaAt(point));
            Assert.IsTrue(history.Redo());
            Assert.AreEqual(2, sky.AreaAt(point));
            brush.SuckValue(point, null);
            brush.DrawGizmos(new Vector3(30, 0, 170));
            brush.RemoveSampled();
            Assert.AreEqual(0, sky.AreaAt(point));
            Assert.IsTrue(history.Undo());
            Assert.AreEqual(2, sky.AreaAt(point));
            Assert.IsFalse(sky.SkyDirty, "内置矩形仅写地图文件");
            using var stream = new IO.MemoryStream();
            using var writer = new IO.BinaryWriter(stream);
            sky.OnSaveScale(writer, 2);
            writer.Flush();
            stream.Position = 8;
            using var reader = new IO.BinaryReader(stream);
            Assert.AreEqual(3, reader.ReadInt32());
            for (int i = 0; i < 3; ++i)
            {
                var rect = new UnityEngine.Rect(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                if (i == 2) Assert.AreEqual(new UnityEngine.Rect(40, 20, 80, 140), rect);
                for (int season = 0; season < 4; season++)
                    Assert.AreEqual(i == 0 ? first.seasonTextureNames[season] : names[season], reader.ReadString());
            }
            Assert.AreEqual(stream.Length, stream.Position);
        }
    }
}
