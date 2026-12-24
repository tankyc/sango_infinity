using System;
using IO = System.IO;
using NUnit.Framework;
using Sango.Render;
using Sango.Render.TerrainSango;
using Sango.Tools;

namespace Sango.Tests.EditMode
{
    public sealed class MapEditorStorageTests
    {
        [Test]
        public void ZoomKeepsEditorFogAndViewLimitWithoutChangingGameCameraRules()
        {
            bool wasEditor = MapEditor.IsEditOn;
            float oldStart = UnityEngine.RenderSettings.fogStartDistance;
            float oldEnd = UnityEngine.RenderSettings.fogEndDistance;
            var go = new UnityEngine.GameObject("Map editor camera test") { hideFlags = UnityEngine.HideFlags.HideAndDontSave };
            try
            {
                var map = new MapRender();
                map.mapFog = new MapFog(map) { curSeason = 2 };
                map.mapFog.fog_start[2] = 75f;
                map.mapFog.fog_end[2] = 185f;
                var camera = new MapCamera(map) { camera = go.AddComponent<UnityEngine.Camera>(), EditorViewLimit = 35f };
                camera.camera.enabled = false;
                go.transform.position = UnityEngine.Vector3.up * 300f;
                go.transform.rotation = UnityEngine.Quaternion.Euler(45f, 0f, 0f);
                MapEditor.IsEditOn = true;
                foreach (float distance in new[] { 200f, 750f, 1200f })
                {
                    camera.cur_distance = distance;
                    camera.ApplyViewDistance();
                    Assert.AreEqual(35f, map.showLimitLength);
                    Assert.AreEqual(75f, UnityEngine.RenderSettings.fogStartDistance);
                    Assert.AreEqual(185f, UnityEngine.RenderSettings.fogEndDistance);
                }
                MapEditor.IsEditOn = false;
                camera.ApplyViewDistance();
                float far = camera.CalcFarClipPlane(camera.distance);
                Assert.Greater(map.showLimitLength, 35f);
                Assert.AreEqual(far * .75f, UnityEngine.RenderSettings.fogStartDistance);
                Assert.AreEqual(far + 5f, UnityEngine.RenderSettings.fogEndDistance);
            }
            finally
            {
                MapEditor.IsEditOn = wasEditor;
                UnityEngine.RenderSettings.fogStartDistance = oldStart;
                UnityEngine.RenderSettings.fogEndDistance = oldEnd;
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void DefaultMapPassesPreflightAndItsTerrainRoundTripsByteForByte()
        {
            string path = IO.Path.GetFullPath(IO.Path.Combine(UnityEngine.Application.dataPath,
                "../../Build/Content/Map/DefaultMap.bin"));
            MapEditorStorage.ValidateMap(path);
            using var input = IO.File.OpenRead(path);
            using var reader = new IO.BinaryReader(input);
            int version = reader.ReadInt32();
            Assert.AreEqual(10, version);
            Assert.AreEqual("Default", reader.ReadString());
            var map = new MapRender { mapWidth = reader.ReadInt32(), mapHeight = reader.ReadInt32() };
            Assert.AreEqual(1024, map.mapWidth);
            Assert.AreEqual(1024, map.mapHeight);
            Assert.AreEqual(20, reader.ReadInt32());
            input.Position += 7 * (map.mapWidth / 4) * (map.mapHeight / 4);
            reader.ReadString();
            long begin = input.Position;
            var data = new MapData(map);
            data.Init();
            try
            {
                data.OnLoad(version, reader);
                int length = checked((int)(input.Position - begin));
                using var saved = new IO.MemoryStream(length);
                using var writer = new IO.BinaryWriter(saved);
                data.OnSave(writer);
                Assert.AreEqual(length, saved.Length);
                input.Position = begin;
                byte[] row = new byte[8192];
                for (int i = 0; i < length;)
                {
                    int count = input.Read(row, 0, Math.Min(row.Length, length - i));
                    Assert.Greater(count, 0);
                    for (int j = 0; j < count; ++j)
                        if (saved.GetBuffer()[i+j] != row[j]) Assert.Fail($"顶点数据偏移 {i+j} 不一致");
                    i += count;
                }
            }
            finally { data.Clear(); }
        }

        [TestCase("")]
        [TestCase("..")]
        [TestCase(" /map")]
        [TestCase(@"..\BaseTex")]
        [TestCase("C:Map")]
        [TestCase("CON.bin")]
        [TestCase("x.\n")]
        public void RefusesInvalidResourceKeys(string value)
        {
            Assert.Throws<IO.InvalidDataException>(() => MapEditorStorage.Name(value));
        }

        [Test]
        public void NewMapsAlwaysCoverWholeTerrainBlocksWithoutRejectingLegacySizes()
        {
            MapEditorStorage.ValidateNewSize(256, 512);
            MapEditorStorage.ValidateSize(260, 512);
            Assert.Throws<IO.InvalidDataException>(() => MapEditorStorage.ValidateNewSize(260, 512));
            Assert.Throws<IO.InvalidDataException>(() => MapEditorStorage.ValidateNewSize(0, 512));
        }

        [Test]
        public void ChecksMapBeforeAllocatingAndReleasesTheHandle()
        {
            string path = IO.Path.GetTempFileName();
            try
            {
                void Header(int version, int width, string key, bool truncated = false, int cellSize = 20, int layers = 2)
                {
                    using var writer = new IO.BinaryWriter(IO.File.Create(path));
                    writer.Write(version);
                    if (version >= 6) writer.Write(key);
                    writer.Write(width);
                    writer.Write(64);
                    if (version >= 6) writer.Write(cellSize);
                    if (truncated) return;
                    if (version >= 6)
                    {
                        writer.Write(new byte[16 * 16 * 7]);
                        writer.Write("grid");
                    }
                    writer.Write(5);
                    writer.Write(new byte[65 * 65 * 3]);
                    writer.Write(layers);
                    writer.Write(new byte[42]);
                }

                Header(10, 64, new string('山', 45));
                MapEditorStorage.ValidateMap(path);
                Header(5, 64, "");
                MapEditorStorage.ValidateMap(path);
                Header(10, 64, "../unsafe");
                Assert.Throws<IO.InvalidDataException>(() => MapEditorStorage.ValidateMap(path));
                Header(10, 11, "汉中");
                Assert.Throws<IO.InvalidDataException>(() => MapEditorStorage.ValidateMap(path));
                Header(10, 64, "汉中", truncated: true);
                Assert.Throws<IO.InvalidDataException>(() => MapEditorStorage.ValidateMap(path));
                Header(10, 64, "汉中", cellSize: 0);
                Assert.Throws<IO.InvalidDataException>(() => MapEditorStorage.ValidateMap(path));
                Header(10, 64, "汉中", layers: int.MaxValue);
                Assert.Throws<IO.InvalidDataException>(() => MapEditorStorage.ValidateMap(path));
                Header(MapRender.VERSION + 1, 64, "汉中");
                Assert.Throws<IO.InvalidDataException>(() => MapEditorStorage.ValidateMap(path));
            }
            finally { IO.File.Delete(path); }
        }

        [TestCase(1)]
        [TestCase(2)]
        public void VertexRowsMatchExistingBinaryLayoutIncludingEdges(int scale)
        {
            var data = new MapData(null)
            {
                quadSize = 5,
                vertexDatas = new[]
                {
                    new[] { new MapData.VertexData(1,2,3,77), new MapData.VertexData(4,5,6,78), new MapData.VertexData(7,8,9,79) },
                    new[] { new MapData.VertexData(10,11,12,80), new MapData.VertexData(13,14,15,81), new MapData.VertexData(16,17,18,82) }
                }
            };
            using var stream = new IO.MemoryStream();
            using var writer = new IO.BinaryWriter(stream);
            if (scale == 1) data.OnSave(writer);
            else data.OnSaveScale(writer, scale);
            stream.Position = 0;
            using var reader = new IO.BinaryReader(stream);
            Assert.AreEqual(5, reader.ReadInt32());
            for (int x = 0; x <= scale; x++)
                for (int y = 0; y <= 2 * scale; y++)
                {
                    var source = data.vertexDatas[x / scale][y / scale];
                    Assert.AreEqual(source.height, reader.ReadByte());
                    Assert.AreEqual(source.textureIndex, reader.ReadByte());
                    Assert.AreEqual(source.water, reader.ReadByte());
                }
            Assert.AreEqual(stream.Position, stream.Length);
        }

        [Test]
        public void TextureOverrideMustHaveTheExactNameAndCannotLeaveItsDirectory()
        {
            string dir = IO.Path.Combine(IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            IO.Directory.CreateDirectory(dir);
            string png = IO.Path.Combine(dir, "BaseMap2.png");
            try
            {
                IO.File.WriteAllBytes(png, new byte[] { 1 });
                Assert.AreEqual(dir, TerrainSangoLayerSet.OverrideOrOriginal(dir, "BaseMap2", "default"));
                Assert.AreEqual("default", TerrainSangoLayerSet.OverrideOrOriginal(dir, "BaseMap1", "default"));
                Assert.AreEqual("default", TerrainSangoLayerSet.OverrideOrOriginal(dir, "./BaseMap2", "default"));
            }
            finally
            {
                IO.File.Delete(png);
                IO.Directory.Delete(dir);
            }
        }

        [Test]
        public void SaveAsCopiesOnlyExactMapCompanionsAndPreservesTargetOverrides()
        {
            string dir = IO.Path.Combine(IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            IO.Directory.CreateDirectory(dir);
            string FileName(string name) => IO.Path.Combine(dir, name);
            try
            {
                IO.File.WriteAllText(FileName("山.河.sky"), "old sky");
                IO.File.WriteAllText(FileName("山.河.effects.json"), "old effects");
                IO.File.WriteAllText(FileName("新图.sky"), "existing");
                MapEditorStorage.CopyCompanions(FileName("山.河.bin"), FileName("新图.bin"));
                Assert.AreEqual("existing", IO.File.ReadAllText(FileName("新图.sky")));
                Assert.AreEqual("old effects", IO.File.ReadAllText(FileName("新图.effects.json")));
                MapEditorStorage.CopyCompanions(FileName("山.河.bin"), FileName("第三张.bin"));
                Assert.AreEqual("old sky", IO.File.ReadAllText(FileName("第三张.sky")));
                Assert.AreEqual("old effects", IO.File.ReadAllText(FileName("第三张.effects.json")));
                Assert.IsFalse(IO.File.Exists(FileName("第三张.json")));
            }
            finally
            {
                foreach (string file in IO.Directory.GetFiles(dir)) IO.File.Delete(file);
                IO.Directory.Delete(dir);
            }
        }

        [Test]
        public void NativeScenarioExportsDistinguishLinkedFilesFromUnrelatedCopies()
        {
            string root = IO.Path.Combine(IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            IO.Directory.CreateDirectory(root);
            string map = IO.Path.Combine(root, "汉.中.bin");
            string scenario = IO.Path.Combine(root, "汉.中.scenario.json");
            try
            {
                Assert.IsFalse(MapEditorStorage.WouldReplaceScenario(map, null));
                IO.File.WriteAllText(scenario, "existing");
                Assert.IsTrue(MapEditorStorage.WouldReplaceScenario(map, null));
                Assert.IsTrue(MapEditorStorage.WouldReplaceScenario(map, IO.Path.Combine(root, "另一个.json")));
                Assert.IsFalse(MapEditorStorage.WouldReplaceScenario(map, scenario));
                Assert.IsFalse(MapEditorStorage.WouldReplaceScenario(map, IO.Path.Combine(root, ".", "汉.中.scenario.json")));
                Assert.IsFalse(MapEditorStorage.IsBackupPath(map));
                string backup = IO.Path.Combine(root, "AutoSaveMap", "中原_auto_save_20260101_010101.bin");
                Assert.IsTrue(MapEditorStorage.IsBackupPath(backup));
                Assert.IsFalse(MapEditorStorage.CanQuickSave(backup));
            }
            finally
            {
                IO.File.Delete(scenario);
                IO.Directory.Delete(root);
            }
        }

        [Test]
        public void FailedBackupRestoresTextureDestinationAndRemovesOnlyItsNewFiles()
        {
            string root = IO.Path.Combine(IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            IO.Directory.CreateDirectory(root);
            string map = IO.Path.Combine(root, "中原_auto_save_20260101_010101_000.bin");
            string season = IO.Path.ChangeExtension(map, ".BaseMap3.png");
            var layer = new MapBaseColor(null);
            try
            {
                Assert.Throws<IO.IOException>(() => MapEditorStorage.WriteBackupFiles(layer, map, () =>
                {
                    Assert.AreEqual(map, layer.BackupPath);
                    IO.File.WriteAllText(map, "snapshot");
                    IO.File.WriteAllText(season, "texture");
                    IO.File.WriteAllText(IO.Path.ChangeExtension(map, ".effects.json"), "effects");
                    throw new IO.IOException("模拟剧本保存失败");
                }));
                Assert.IsNull(layer.BackupPath);
                Assert.IsEmpty(IO.Directory.GetFiles(root));
                IO.File.WriteAllText(season, "existing");
                Assert.Throws<IO.IOException>(() => MapEditorStorage.WriteBackupFiles(layer, map, () => Assert.Fail()));
                Assert.AreEqual("existing", IO.File.ReadAllText(season));
                Assert.IsNull(layer.BackupPath);
            }
            finally
            {
                foreach (string file in IO.Directory.GetFiles(root)) IO.File.Delete(file);
                IO.Directory.Delete(root);
            }
        }

        [Test]
        public void BackupImageHeaderIsCheckedBeforeAllocatingItsTexture()
        {
            string path = IO.Path.GetTempFileName();
            try
            {
                // ValidateBackupImage inspects the PNG signature and the first IHDR fields only.
                var header = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13,
                    73, 72, 68, 82, 0, 0, 0, 64, 0, 0, 0, 32 };
                IO.File.WriteAllBytes(path, header);
                MapEditorStorage.ValidateBackupImage(path);
                header[17] = 1;
                IO.File.WriteAllBytes(path, header);
                Assert.Throws<IO.InvalidDataException>(() => MapEditorStorage.ValidateBackupImage(path));
                header[0] = 0;
                IO.File.WriteAllBytes(path, header);
                Assert.Throws<IO.InvalidDataException>(() => MapEditorStorage.ValidateBackupImage(path));
            }
            finally { IO.File.Delete(path); }
        }

        [Test]
        public void BackupLimitOnlyRemovesMatchingTimestampedFiles()
        {
            string dir = IO.Path.Combine(IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            IO.Directory.CreateDirectory(dir);
            string FileName(string name) => IO.Path.Combine(dir, name);
            try
            {
                const string old = "中原_auto_save_20260101_010101_000";
                const string latest = "中原_auto_save_20260101_010102_000.bin";
                const string unrelated = "蜀_auto_save_20260101_010101_000.bin";
                const string personal = "中原_auto_save_未完成.bin";
                foreach (string name in new[] { old + ".bin", old + ".sky", old + ".effects.json", old + ".json",
                    old + ".BaseMap0.png", old + ".BaseMap1.png", old + ".BaseMap2.png", old + ".BaseMap3.png",
                    old + ".BaseMap4.png", latest, unrelated, personal }) IO.File.WriteAllText(FileName(name), "test");
                MapEditorStorage.TrimBackups(dir, "中原", 1);
                CollectionAssert.AreEquivalent(new[] { FileName(latest), FileName(unrelated), FileName(personal),
                    FileName(old + ".BaseMap4.png") },
                    IO.Directory.GetFiles(dir));
            }
            finally
            {
                foreach (string file in IO.Directory.GetFiles(dir)) IO.File.Delete(file);
                IO.Directory.Delete(dir);
            }
        }
    }
}
