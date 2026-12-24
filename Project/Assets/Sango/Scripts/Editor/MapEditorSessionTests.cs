using System.Collections;
using NUnit.Framework;
using Sango.Core;
using Sango.Tools;
using Sango.Render;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using IO = System.IO;

namespace Sango.Tests.EditMode
{
    public sealed class MapEditorSessionTests
    {
        // The game scene is entered after a domain reload. Keep test delegate captures
        // out of the coroutine's generated state machine.
        static void VerifyRollback(MapRender map, string dir)
        {
            string failed = IO.Path.Combine(dir, "回滚.bin");
            foreach (string ext in new[] { ".bin", ".sky", ".effects.json" })
                IO.File.WriteAllText(IO.Path.ChangeExtension(failed, ext), "original" + ext);
            Assert.Throws<IO.IOException>(() => MapEditorStorage.Write(map, failed, true,
                () => throw new IO.IOException("模拟剧本写入失败")));
            foreach (string ext in new[] { ".bin", ".sky", ".effects.json" })
                Assert.AreEqual("original" + ext, IO.File.ReadAllText(IO.Path.ChangeExtension(failed, ext)));
            Assert.IsEmpty(IO.Directory.GetFiles(dir, "*.saving*"));
        }

        static void VerifySeasonRollback(MapRender map, string dir)
        {
            var root = typeof(Path).GetProperty(nameof(Path.CustomEditRootPath));
            var old = Path.CustomEditRootPath;
            try
            {
                root.SetValue(null, dir);
                string file = IO.Path.Combine(dir, "季节测试.bin");
                string texture = IO.Path.Combine(dir, "Assets", "Map", map.WorkContent, "BaseTex", "BaseMap2.png");
                IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(texture));
                IO.File.WriteAllText(texture, "original");
                Assert.Throws<IO.IOException>(() => MapEditorStorage.Write(map, file, true,
                    () => throw new IO.IOException("模拟剧本写入失败")));
                Assert.IsFalse(IO.File.Exists(file));
                Assert.AreEqual("original", IO.File.ReadAllText(texture));
                MapEditorStorage.Write(map, file, true);
                MapEditorStorage.ValidateBackupImage(texture);
                Assert.IsEmpty(IO.Directory.GetFiles(dir, "*.saving*", IO.SearchOption.AllDirectories));
            }
            finally { root.SetValue(null, old); }
        }

        [UnityTest]
        public IEnumerator CreatePaintUndoSaveReopenAndExit()
        {
            yield return new EnterPlayMode();
            if (!UnityEngine.Object.FindObjectOfType<GameStart>())
                yield return SceneManager.LoadSceneAsync("Game");
            for (int i = 0; i < 100 && Window.Instance.GetWindow("window_start")?.ugui_instance == null; i++)
                yield return null;
            Game.Instance.EnterMapEditor();
            yield return null;
            yield return null;
            var editor = MapEditor.Active;
            Assert.IsTrue(editor);
            string dir = IO.Path.Combine(IO.Path.GetTempPath(), "MapStudio-" + System.Guid.NewGuid().ToString("N"));
            string file = IO.Path.Combine(dir, "测试地图.bin");
            try
            {
                editor.windows.ShowNewMapWindow();
                yield return null;
                editor.windows.CloseAll();
                editor.CreateNewMap(128, 128, "Default");
                Assert.IsTrue(editor.IsMapReady);
                yield return null;
                editor.SelectTool(MapEditor.Tool.Terrain);
                yield return null;
                var point = new Vector3(160, 0, 160);
                var original = editor.vertexMapData[32][32].height;
                editor.terrain_brush.Modify(point, editor);
                byte edited = editor.vertexMapData[32][32].height;
                Assert.AreNotEqual(original, edited);
                Assert.IsTrue(editor.undoRedoManager.Undo());
                Assert.AreEqual(original, editor.vertexMapData[32][32].height);
                Assert.IsTrue(editor.undoRedoManager.Redo());
                Assert.AreEqual(edited, editor.vertexMapData[32][32].height);
                editor.SelectTool(MapEditor.Tool.Grid);
                yield return null;
                editor.grid_brush.brushType = GridBrush.BrushType.Area;
                editor.grid_brush.opacity = 823;
                editor.grid_brush.Modify(point, editor);
                var coords = editor.map.PositionToCoords(point);
                Assert.AreEqual(823, editor.map.mapGrid.GetGridData(coords.x, coords.y).areaId);
                editor.SelectTool(MapEditor.Tool.Model);
                yield return null;
                editor.SelectTool(MapEditor.Tool.Label);
                yield return null;
                editor.SelectTool(MapEditor.Tool.City);
                yield return null;
                editor.SelectTool(MapEditor.Tool.Pan);
                Assert.IsTrue(editor.SaveDocument(file, false));
                Assert.IsFalse(editor.autoSave.IsDirty);
                editor.OpenDocument(file, false);
                yield return null;
                Assert.AreEqual(edited, editor.vertexMapData[32][32].height);
                int nextSeason = (editor.map.curSeason + 1) % 4;
                Assert.IsNull(editor.map.mapBaseColor.texture[nextSeason]);
                editor.map.curSeason = nextSeason;
                Assert.IsTrue(editor.map.mapBaseColor.texture[nextSeason]);
                Assert.AreEqual(823, editor.map.mapGrid.GetGridData(coords.x, coords.y).areaId);
                Assert.Zero(editor.undoRedoManager.Count);
                Assert.IsFalse(editor.autoSave.IsDirty);

                string backup = IO.Path.Combine(dir, "恢复测试.bin");
                var beforePaint = RenderTexture.active;
                editor.terrain_brush.RestoreCanvas(2, Texture2D.blackTexture);
                Assert.AreEqual(beforePaint, RenderTexture.active);
                MapEditorStorage.WriteBackup(editor.map, backup, null);
                Assert.IsTrue(IO.File.Exists(IO.Path.ChangeExtension(backup, ".BaseMap2.png")));
                Assert.IsFalse(IO.File.Exists(IO.Path.ChangeExtension(backup, ".BaseMap1.png")));
                Assert.IsNull(editor.map.mapBaseColor.BackupPath);
                editor.OpenDocument(backup, true);
                Assert.IsTrue(editor.autoSave.IsDirty);
                Assert.AreEqual("", editor.lastSavedPath);
                Assert.AreEqual(edited, editor.vertexMapData[32][32].height);
                Assert.AreEqual(823, editor.map.mapGrid.GetGridData(coords.x, coords.y).areaId);
                Assert.IsInstanceOf<RenderTexture>(editor.map.mapBaseColor.texture[2]);
                var pixel = new Texture2D(1, 1, TextureFormat.RGB24, false);
                var active = RenderTexture.active;
                try
                {
                    RenderTexture.active = editor.terrain_brush.baseMap[2];
                    pixel.ReadPixels(new UnityEngine.Rect(0, 0, 1, 1), 0, 0);
                    Assert.Less(pixel.GetPixel(0, 0).maxColorComponent, .05f);
                }
                finally
                {
                    RenderTexture.active = active;
                    UnityEngine.Object.Destroy(pixel);
                }

                VerifySeasonRollback(editor.map, dir);
                string sample = IO.Path.Combine(Path.ContentRootPath, "Map", "DefaultMap.bin");
                if (IO.File.Exists(sample))
                {
                    Assert.IsFalse(MapEditorStorage.CanQuickSave(sample));
                    Assert.IsTrue(MapEditorStorage.CanQuickSave(MapEditorStorage.Target("地图副本")));
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    editor.OpenDocument(sample, false);
                    yield return null;
                    var center = new Vector3(editor.mapData.world_height / 2, 0, editor.mapData.world_width / 2);
                    Assert.IsTrue(editor.map.mapTerrain.TryGetMapHit(new Ray(center + Vector3.up * 500,
                        Vector3.down), out var hit));
                    TestContext.WriteLine($"默认图 {editor.map.mapWidth}×{editor.map.mapHeight} 加载及首帧 {timer.ElapsedMilliseconds} ms");
                    editor.SelectTool(MapEditor.Tool.Terrain);
                    int x = Mathf.RoundToInt(hit.z / editor.mapData.quadSize);
                    int y = Mathf.RoundToInt(hit.x / editor.mapData.quadSize);
                    byte old = editor.vertexMapData[x][y].height;
                    editor.terrain_brush.brushType = old < 250 ? TerrainBrush.BrushType.RaiseHeight :
                        TerrainBrush.BrushType.LowerHeight;
                    editor.terrain_brush.Modify(hit, editor);
                    byte changed = editor.vertexMapData[x][y].height;
                    Assert.AreNotEqual(old, changed);
                    TestContext.WriteLine($"单次笔画差分 {editor.undoRedoManager.HistoryBytes} bytes");
                    editor.SelectTool(MapEditor.Tool.Model);
                    var objects = editor.map.mapModels.dynamicObjects;
                    var source = objects.Find(o => o.canSave && o.modelId > 0 && o is Render.MapObject) as Render.MapObject;
                    Assert.IsTrue(source);
                    var clone = editor.model_brush.Duplicate(source, hit);
                    Assert.IsTrue(clone.isAdded);
                    Assert.AreNotEqual(source.objId, clone.objId);
                    int copiedId = clone.objId;
                    Assert.IsTrue(editor.undoRedoManager.Undo());
                    Assert.IsFalse(clone.isAdded);
                    Assert.IsTrue(editor.undoRedoManager.Redo());
                    Assert.IsTrue(clone.isAdded);
                    editor.SelectTool(MapEditor.Tool.Pan);
                    yield return null;
                    clone.position = new Vector3(-50000, 0, -50000);
                    yield return null;
                    Assert.IsFalse(clone.visible);
                    int previousPasses = editor.map.mapModels.EditorCullPasses;
                    clone.position = hit;
                    yield return null;
                    Assert.Greater(editor.map.mapModels.EditorCullPasses, previousPasses);
                    Assert.IsTrue(clone.visible);
                    editor.map.mapLabelSet.AddLabel("标记回归", hit + Vector3.up * 5, Color.red, 16);
                    string copy = IO.Path.Combine(dir, "Default-copy.bin");
                    Assert.IsTrue(editor.SaveDocument(copy, false));
                    editor.OpenDocument(copy, false);
                    Assert.AreEqual(changed, editor.vertexMapData[x][y].height);
                    Assert.IsTrue(editor.map.mapModels.dynamicObjects.Exists(o => o.objId == copiedId));
                    Assert.IsTrue(editor.map.mapLabelSet.labels.Exists(o => o.labelText == "标记回归"));
                    Assert.Zero(editor.undoRedoManager.Count);
                    yield return null;
                    // Force failure after the three map files were published. The previous
                    // destination and the source must both survive the failed scenario write.
                    VerifyRollback(editor.map, dir);
                    string scenarioFile = IO.Path.Combine(Path.ContentRootPath, "Scenario", "Scenario.json");
                    if (IO.File.Exists(scenarioFile))
                    {
                        var before = Scenario.Cur;
                        editor.LoadScenario(scenarioFile);
                        Assert.IsNotNull(editor.scenario);
                        editor.SelectTool(MapEditor.Tool.City);
                        yield return null;
                        editor.SelectTool(MapEditor.Tool.Pan);
                        string paired = IO.Path.Combine(dir, "关联地图.bin");
                        Assert.IsTrue(editor.SaveDocument(paired, false));
                        Assert.IsTrue(IO.File.Exists(IO.Path.ChangeExtension(paired, ".scenario.json")));
                        editor.OpenDocument(paired, false);
                        Assert.IsNotNull(editor.scenario);
                        Assert.AreEqual("关联地图", editor.scenario.Info.mapType);
                        editor.LoadMapFromScenario(IO.Path.ChangeExtension(paired, ".scenario.json"));
                        Assert.IsTrue(MapEditorStorage.SamePath(paired, editor.lastSavedPath));
                        Assert.AreSame(before, Scenario.Cur);

                        // Replay an export from a real, reopened scenario. The edited document
                        // must remain bound to its own files and original coordinates.
                        var linked = editor.scenario;
                        City city = null;
                        foreach (City item in linked.citySet)
                            if (item != null && item.Render?.MapObject) { city = item; break; }
                        Assert.IsNotNull(city);
                        int id = city.Id, cx = city.x, cy = city.y;
                        var position = city.Render.MapObject.position;
                        string large = IO.Path.Combine(dir, "关联地图_2x.bin");
                        var sourceEffects = MapEffectConfig.Read(IO.Path.ChangeExtension(paired, ".effects.json"),
                            editor.mapData, editor.map.mapGrid.gridSize);
                        Assert.IsTrue(editor.SaveDocument(large, true));
                        Assert.AreSame(linked, editor.scenario);
                        Assert.AreEqual(cx, city.x);
                        Assert.AreEqual(cy, city.y);
                        Assert.AreEqual(position, city.Render.MapObject.position);
                        Assert.AreEqual("关联地图", linked.Info.mapType);
                        Assert.IsTrue(MapEditorStorage.SamePath(paired, editor.lastSavedPath));
                        Assert.IsTrue(IO.File.Exists(IO.Path.ChangeExtension(large, ".scenario.json")));
                        CollectionAssert.AreEqual(IO.File.ReadAllBytes(IO.Path.ChangeExtension(paired, ".sky")),
                            IO.File.ReadAllBytes(IO.Path.ChangeExtension(large, ".sky")));
                        editor.OpenDocument(large, false);
                        Assert.AreEqual(2048, editor.mapData.vertex_width);
                        Assert.AreEqual("关联地图_2x", editor.scenario.Info.mapType);
                        var scaledCity = editor.scenario.citySet.Get(id);
                        var expected = editor.map.mapGrid.PositionToCoords(position * 2);
                        Assert.AreEqual(expected.x, scaledCity.x);
                        Assert.AreEqual(expected.y, scaledCity.y);
                        Assert.AreSame(before, Scenario.Cur);
                        Assert.IsNotNull(San11Sky.Read(IO.Path.ChangeExtension(large, ".sky"), editor.map));
                        var effects = MapEffectConfig.Read(MapEffectConfig.Locate(large), editor.mapData,
                            editor.map.mapGrid.gridSize);
                        Assert.AreEqual(sourceEffects.sites.Length, effects.sites.Length);
                        TestContext.WriteLine($"两倍导出重开 {editor.mapData.vertex_width}×{editor.mapData.vertex_height}，剧本 {editor.scenario.Info.mapType}，特效 {effects.sites.Length} 处");
                        for (int i = 0; i < effects.sites.Length; i++)
                        {
                            var originalSite = sourceEffects.sites[i];
                            var site = effects.sites[i];
                            Assert.AreEqual(new Vector3(originalSite.z * 2, originalSite.y, originalSite.x * 2), site.Position);
                            Assert.AreEqual(originalSite.scale, site.scale);
                            Assert.AreEqual(originalSite.yaw, site.yaw);
                        }
                    }
                }
            }
            finally
            {
                if (editor) UnityEngine.Object.Destroy(editor.gameObject);
                if (IO.Directory.Exists(dir)) IO.Directory.Delete(dir, true);
            }
            for (int i = 0; i < 200 && MapEditor.IsEditOn; i++) yield return null;
            Assert.IsFalse(MapEditor.IsEditOn);
            Assert.IsTrue(Camera.main);
            yield return new ExitPlayMode();
        }
    }
}
