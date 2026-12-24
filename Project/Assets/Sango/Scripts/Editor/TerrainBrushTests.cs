using NUnit.Framework;
using Sango.Render;
using Sango.Tools;
using Sango.Tools.UndoRedo;
using UnityEngine;
using UnityEngine.Rendering;
using IO = System.IO;

namespace Sango.Tests.EditMode
{
    public class TerrainBrushTests
    {
        static MapRender Map()
        {
            var map = new MapRender();
            map.mapData = new MapData(map);
            map.mapData.Create(4, 4, 20);
            return map;
        }

        [Test]
        public void StrokeKeepsDistinctBorderVerticesAndOnlyFirstAndLastValues()
        {
            var map = Map();
            var stroke = new TerrainStroke();
            stroke.Begin(map, TerrainEditCommand.EditType.Height);
            stroke.Write(4, 0, 22);
            stroke.Write(0, 1, 24);
            stroke.Flush();
            stroke.Write(4, 0, 26);
            var command = stroke.Finish("height");
            var vertices = map.mapData.vertexDatas;
            vertices[4][0].water = 17;
            command.Undo();
            Assert.AreEqual(20, vertices[4][0].height);
            Assert.AreEqual(20, vertices[0][1].height);
            command.Redo();
            Assert.AreEqual(26, vertices[4][0].height);
            Assert.AreEqual(24, vertices[0][1].height);
            Assert.AreEqual(17, vertices[4][0].water);
        }

        [Test]
        public void NoChangeAndReturningToOriginalValueDoNotAddHistory()
        {
            var map = Map();
            var stroke = new TerrainStroke();
            stroke.Begin(map, TerrainEditCommand.EditType.Water);
            stroke.Write(1, 2, 0);
            stroke.Write(0, 1, 32);
            stroke.Write(0, 1, 0);
            Assert.IsNull(stroke.Finish("water"));
            stroke.Begin(map, TerrainEditCommand.EditType.Texture);
            stroke.Write(4, 4, 6);
            var command = stroke.Finish("texture");
            Assert.AreEqual(6, map.mapData.vertexDatas[4][4].textureIndex);
            command.Undo();
            Assert.AreEqual(0, map.mapData.vertexDatas[4][4].textureIndex);
        }

        [Test]
        public void EdgeSmoothingAndClampedGlobalAdjustmentPreserveInputOnUndo()
        {
            var map = Map();
            var vertices = map.mapData.vertexDatas;
            Assert.AreEqual(20, TerrainBrush.AverageHeight(vertices, 0, 0));
            vertices[4][4].height = 254;
            var offset = new TerrainHeightOffset(map, 16);
            offset.Execute();
            Assert.AreEqual(255, vertices[4][4].height);
            Assert.AreEqual(36, vertices[0][1].height);
            offset.Undo();
            Assert.AreEqual(254, vertices[4][4].height);
            Assert.AreEqual(20, vertices[0][1].height);
            offset.Redo();
            Assert.AreEqual(36, vertices[0][1].height);
        }

        [Test]
        public void EditingOffscreenVerticesDoesNotCreateOrWakeTerrainMeshes()
        {
            var map = Map();
            map.mapTerrain = new MapTerrain(map) { cellSize = 4 };
            var cell = new MapCellBatch(map, 0, 0, 4, 4);
            map.mapTerrain.terrainCells = new IMapCell[] { cell };
            bool original = MapEditor.IsEditOn;
            try
            {
                MapEditor.IsEditOn = true;
                var stroke = new TerrainStroke();
                stroke.Begin(map, TerrainEditCommand.EditType.Height);
                stroke.Write(3, 1, 50);
                var command = stroke.Finish("height");
                map.mapTerrain.Update();
                Assert.IsFalse(cell.visible);
                Assert.IsFalse(cell.IsValid());
                Assert.IsFalse(cell.HasMesh());
                Assert.IsFalse(cell.IsInThreadLoad());
                command.Undo();
                Assert.AreEqual(20, map.mapData.vertexDatas[3][1].height);
            }
            finally { MapEditor.IsEditOn = original; }
        }

        [Test]
        public void HeightEditsRefreshSeamsNormalsAndPickingWithoutRebuildingWater()
        {
            if (MapCellTerrainAsset.Current != null) Assert.Ignore("运行中的地图占用共享地形");
            var map = Map();
            map.mapData.Create(16, 8, 20);
            map.mapTerrain = new MapTerrain(map) { cellSize = 8 };
            var left = new MapCellBatch(map, 0, 0, 8, 8);
            var right = new MapCellBatch(map, 8, 0, 8, 8);
            map.mapTerrain.terrainCells = new IMapCell[] { left, right };
            bool original = MapEditor.IsEditOn;
            try
            {
                MapEditor.IsEditOn = true;
                var vertices = map.mapData.vertexDatas;
                vertices[8][0].water = 50;
                left.PrepareDatas();
                right.PrepareDatas();
                var meshA = left.gameObject.GetComponent<MeshFilter>().sharedMesh;
                var meshB = right.gameObject.GetComponent<MeshFilter>().sharedMesh;
                var collider = right.gameObject.GetComponent<MeshCollider>();
                var water = right.gameObject.transform.Find("Water").GetComponent<MeshFilter>().sharedMesh;
                var waterBefore = water.vertices;
                var triangles = meshB.triangles;
                var stroke = new TerrainStroke();
                stroke.Begin(map, TerrainEditCommand.EditType.Height);
                stroke.Write(8, 2, 100);
                stroke.Flush();
                Assert.IsTrue(map.mapTerrain.HasDeferredHeight);
                Assert.AreEqual(10f, collider.sharedMesh.vertices[5].y);
                var seamRay = new Ray(new Vector3(10f, 125f, 40f), Vector3.down);
                Assert.IsTrue(map.mapTerrain.TryGetMapHit(seamRay, out var active));
                Assert.AreEqual(50f, active.y, .001f);
                stroke.Write(10, 2, 90);
                stroke.Write(7, 4, 68);
                var edit = stroke.Finish("height");
                Assert.IsFalse(map.mapTerrain.HasDeferredHeight);
                Physics.SyncTransforms();
                var pick = new Ray(new Vector3(10.25f, 125f, 50.5f), Vector3.down);
                Assert.IsTrue(collider.Raycast(pick, out var hit, 200));
                Assert.AreEqual(43.25f, hit.point.y, .01f);
                int step = 1 << right.lod;
                int cols = 8 / step + 1;
                Assert.AreEqual(50f, meshA.vertices[2 / step * cols + cols - 1].y);
                Assert.AreEqual(50f, meshB.vertices[2 / step * cols].y);
                Assert.AreEqual(50f, collider.sharedMesh.vertices[5].y);
                Assert.AreEqual(vertices[8][0].water, 50);
                CollectionAssert.AreEqual(waterBefore, water.vertices);
                CollectionAssert.AreEqual(triangles, meshB.triangles);
                Assert.AreEqual(map.mapData.VertexNormal(vertices[8][4], 8, 4), meshB.normals[4 / step * cols]);
                edit.Undo();
                Assert.IsTrue(collider.Raycast(pick, out hit, 200));
                Assert.AreEqual(10f, hit.point.y, .01f);
                Assert.AreEqual(10f, collider.sharedMesh.vertices[5].y);
                Assert.AreEqual(10f, meshB.vertices[2 / step * cols].y);
                edit.Redo();
                Assert.IsTrue(collider.Raycast(pick, out hit, 200));
                Assert.AreEqual(43.25f, hit.point.y, .01f);
                Assert.AreEqual(50f, collider.sharedMesh.vertices[5].y);
                stroke.Begin(map, TerrainEditCommand.EditType.Water);
                stroke.Write(8, 0, 0);
                var drain = stroke.Finish("water");
                Assert.AreEqual(0, water.vertexCount);
                Assert.AreEqual(50f, collider.sharedMesh.vertices[5].y);
                drain.Undo();
                CollectionAssert.AreEqual(waterBefore, water.vertices);
            }
            finally
            {
                left.Clear();
                right.Clear();
                MapEditor.IsEditOn = original;
            }
        }

        [Test]
        public void LongStrokesBoundTheNumberOfDeferredCollidersAndFinishEvenIfValuesRevert()
        {
            if (MapCellTerrainAsset.Current != null) Assert.Ignore("运行中的地图占用共享地形");
            var map = Map();
            map.mapData.Create(48, 8, 20);
            var cells = new MapCellBatch[6];
            map.mapTerrain = new MapTerrain(map) { cellSize = 8, terrainCells = cells };
            bool original = MapEditor.IsEditOn;
            try
            {
                MapEditor.IsEditOn = true;
                for (int i = 0; i < cells.Length; i++)
                {
                    cells[i] = new MapCellBatch(map, i * 8, 0, 8, 8);
                    cells[i].PrepareDatas();
                }
                var stroke = new TerrainStroke();
                stroke.Begin(map, TerrainEditCommand.EditType.Height);
                for (int i = 0; i < cells.Length; i++) stroke.Write(i * 8 + 4, 4, 100);
                stroke.Flush();
                float Center(MapCellBatch cell) => cell.gameObject.GetComponent<MeshCollider>().sharedMesh.vertices[12].y;
                Assert.LessOrEqual(System.Array.FindAll(cells, cell => Center(cell) == 10).Length, 4);
                var command = stroke.Finish("long");
                foreach (var cell in cells) Assert.AreEqual(50f, Center(cell));
                command.Undo();
                foreach (var cell in cells) Assert.AreEqual(10f, Center(cell));
                command.Redo();
                stroke.Begin(map, TerrainEditCommand.EditType.Height);
                stroke.Write(4, 4, 20);
                stroke.Flush();
                stroke.Write(4, 4, 100);
                Assert.IsNull(stroke.Finish("noop"));
                Assert.IsFalse(map.mapTerrain.HasDeferredHeight);
                foreach (var cell in cells) Assert.AreEqual(50f, Center(cell));
            }
            finally
            {
                foreach (var cell in cells) cell?.Clear();
                MapEditor.IsEditOn = original;
            }
        }

        [Test]
        public void LivePickingUsesBothTerrainTrianglesWaterAndRectangularEdges()
        {
            var map = Map();
            map.mapData.Create(8, 4, 20);
            var terrain = new MapTerrain(map);
            float q = map.mapData.quadSize;
            float Height(float x, float z)
            {
                Assert.IsTrue(terrain.TryGetMapHit(new Ray(new Vector3(x * q, 160, z * q), Vector3.down), out var p));
                return p.y;
            }
            map.mapData.vertexDatas[2][2].height = 100;
            Assert.AreEqual(20, Height(1.75f, 1.25f), .001f);
            Assert.AreEqual(20, Height(1.25f, 1.75f), .001f);
            Assert.AreEqual(10, Height(4, 8), .001f);
            map.mapData.vertexDatas[2][2].water = 160;
            Assert.AreEqual(80, Height(2, 2), .001f);
            map.mapData.vertexDatas[2][2].water = 10;
            Assert.AreEqual(50, Height(2, 2), .001f);
            var side = new Ray(new Vector3(-q, 30, 3.5f * q), new Vector3(1, -1, 0));
            Assert.IsTrue(terrain.TryGetMapHit(side, out var crossing));
            Assert.AreEqual(10, crossing.y, .001f);
            Assert.IsFalse(terrain.TryGetMapHit(new Ray(new Vector3(-q, 30, 1), Vector3.down), out _));
        }

        [Test]
        public void OptimizedSurfaceNormalsMatchSixTriangleNormalsIncludingMapEdges()
        {
            var data = Map().mapData;
            data.Create(16, 8, 0);
            for (int x = 0; x <= 16; x++)
                for (int y = 0; y <= 8; y++)
                    data.vertexDatas[x][y].height = (byte)((x * x + 13 * x * y + 37 * y) & 255);
            for (int x = 0; x <= 16; x++)
                for (int y = 0; y <= 8; y++)
                    Assert.AreEqual(data.VertexNormal(data.vertexDatas[x][y], x, y), MapCellBatch.SurfaceNormal(data, x, y));
        }

        [Test]
        public void WaterSharesVerticesAcrossQuadsAndKeepsShoreAlpha()
        {
            if (MapCellTerrainAsset.Current != null) Assert.Ignore("运行中的地图占用共享地形");
            var map = Map();
            map.mapData.Create(8, 8, 20);
            map.mapTerrain = new MapTerrain(map) { cellSize = 8 };
            var cell = new MapCellBatch(map, 0, 0, 8, 8);
            bool original = MapEditor.IsEditOn;
            try
            {
                MapEditor.IsEditOn = true;
                for (int x = 0; x <= 8; x++)
                    for (int y = 0; y <= 8; y++)
                        map.mapData.vertexDatas[x][y].water = 60;
                map.mapData.vertexDatas[0][0].water = 0;
                cell.PrepareDatas();
                var water = cell.gameObject.transform.Find("Water").GetComponent<MeshFilter>().sharedMesh;
                int cells = 8 >> Mathf.Min(cell.lod, 2);
                Assert.AreEqual((cells + 1) * (cells + 1), water.vertexCount);
                Assert.AreEqual(cells * cells * 6, water.triangles.Length);
                Assert.AreEqual(0, water.colors32[0].a);
                Assert.AreEqual(255, water.colors32[1].a);
                foreach (var point in water.vertices) Assert.AreEqual(30, point.y);
            }
            finally
            {
                cell.Clear();
                MapEditor.IsEditOn = original;
            }
        }

        [Test]
        public void FallbackRendererFinishesSparseAsyncLayersAndReclaimsEmptyOnes()
        {
            var map = Map();
            map.mapData.Create(8, 8, 20);
            map.mapLayer = new MapLayer(map);
            map.mapLayer.AddLayer();
            map.mapTerrain = new MapTerrain(map) { cellSize = 8 };
            var cell = new MapCell(map, 0, 0, 8, 8);
            map.mapTerrain.terrainCells = new IMapCell[] { cell };
            bool original = MapEditor.IsEditOn;
            try
            {
                MapEditor.IsEditOn = true;
                cell.Init();
                cell.AsyncPrepareDatas();
                Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() =>
                {
                    cell.Update();
                    return !cell.IsInThreadLoad();
                }, 3000));
                Assert.IsTrue(cell.IsValid());
                Assert.AreEqual(1, cell.transform.childCount);
                Assert.IsNull(cell.mesh[1]);
                Assert.IsNull(cell.mesh[2]);
                var stroke = new TerrainStroke();
                stroke.Begin(map, TerrainEditCommand.EditType.Texture);
                stroke.Write(4, 4, 1);
                var texture = stroke.Finish("texture");
                Assert.Greater(cell.mesh[1].vertexCount, 0);
                texture.Undo();
                Assert.IsNull(cell.mesh[1]);
                Assert.IsFalse(cell.meshCollider[1].enabled);
                texture.Redo();
                Assert.IsTrue(cell.meshCollider[1].enabled);
                stroke.Begin(map, TerrainEditCommand.EditType.Water);
                stroke.Write(4, 4, 30);
                var water = stroke.Finish("water");
                Assert.Greater(cell.mesh[2].vertexCount, 0);
                water.Undo();
                Assert.IsNull(cell.mesh[2]);
                cell.ReleaseMesh();
                cell.Init();
                cell.AsyncPrepareDatas();
                map.mapData.Clear();
            }
            finally
            {
                cell.Clear();
                map.mapLayer.Clear();
                MapEditor.IsEditOn = original;
            }
            Assert.IsFalse(cell.IsInThreadLoad());
        }

        [Test]
        public void OutstandingMeshReadCanFinishWhenDocumentCloses()
        {
            var map = Map();
            var data = map.mapData.MeshSnapshot();
            Assert.AreSame(map.mapData.vertexDatas, data.vertexDatas);
            map.mapData.Clear();
            Assert.IsNull(map.mapData.vertexDatas);
            Assert.AreEqual(20, data.vertexDatas[1][1].height);
            Assert.AreEqual(Vector3.up, data.VertexNormal(data.vertexDatas[1][1], 1, 1));
        }

        [Test]
        public void RectangularHeightWaterAndControlChannelsUseTheSameVertexStride()
        {
            if (!SystemInfo.SupportsTextureFormat(TextureFormat.R8)) Assert.Ignore("需要 R8");
            var map = Map();
            map.mapData.Create(8, 4, 20);
            map.mapData.vertexDatas[7][3] = new MapData.VertexData(123, 4, 45, 0);
            using var asset = new MapCellTerrainAsset();
            asset.BuildVertexTextures(map.mapData);
            int offset = 3 * 9 + 7;
            Assert.AreEqual(123, asset.HeightTex.GetRawTextureData<byte>()[offset]);
            Assert.AreEqual(4, asset.ControlTex.GetRawTextureData<byte>()[offset]);
            Assert.AreEqual(45, asset.WaterHeightTex.GetRawTextureData<byte>()[offset]);
            Assert.AreEqual(20, asset.HeightTex.GetRawTextureData<byte>()[offset + 1]);
        }

        [Test]
        public void ManualLayerScaleSurvivesReplacementSeasonSwitchAndSerialization()
        {
            var map = Map();
            var layers = new MapLayer(map);
            try
            {
                var layer = layers.layerDatas[0];
                var scale = new Vector2(1024, -1024);
                layer.UpdateTextureScale(scale);
                layer.UpdateDiffuse(0, Texture2D.blackTexture, false);
                layer.UpdateDiffuse(1, Texture2D.grayTexture, false);
                layers.OnSeasonChange(1);
                Assert.AreEqual(scale, layer.textureScale);
                using var stream = new IO.MemoryStream();
                using var writer = new IO.BinaryWriter(stream);
                layers.OnSave(writer);
                writer.Flush();
                stream.Position = 0;
                using var reader = new IO.BinaryReader(stream);
                layers.OnLoad(10, reader);
                layers.OnSeasonChange(0);
                Assert.AreEqual(scale, layers.layerDatas[0].textureScale);
            }
            finally { layers.Clear(); }
        }

        [Test]
        public void LegacySeasonRotationAlsoMovesTheLazyTextureSlots()
        {
            var layers = new MapLayer(Map());
            try
            {
                var layer = layers.layerDatas[0];
                layer.diffuseTexName[0] = "layer_2";
                layer.normalTexName[0] = "normal_2";
                layer.maskTexName[0] = "mask_2";
                using var stream = new IO.MemoryStream();
                using var writer = new IO.BinaryWriter(stream);
                layers.OnSave(writer);
                writer.Flush();
                stream.Position = 0;
                using var reader = new IO.BinaryReader(stream);
                layers.OnLoad(6, reader);
                layer = layers.layerDatas[0];
                Assert.AreEqual("layer_2", layer.diffuseTexName[2]);
                Assert.AreEqual("normal_2", layer.normalTexName[2]);
                Assert.AreEqual("mask_2", layer.maskTexName[2]);
                Assert.IsNull(layer.diffuse[2]);
                Assert.IsNull(layer.normal[2]);
                Assert.IsNull(layer.mask[2]);
                Assert.AreSame(Texture2D.whiteTexture, layer.GetDiffuse(0));
            }
            finally { layers.Clear(); }
        }

        [Test]
        public void LayerUpdatesKeepTheHeightMapAndUntouchedSlices()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || !MapCellTerrainAsset.IsSupported()) Assert.Ignore("需要 GPU 纹理数组");
            var map = Map();
            var layers = new MapLayer(map);
            using var asset = new MapCellTerrainAsset();
            try
            {
                asset.BuildVertexTextures(map.mapData);
                var heights = asset.HeightTex;
                var first = layers.layerDatas[0];
                first.UpdateDiffuse(0, Texture2D.blackTexture, false);
                asset.RefreshLayers(layers.layerDatas, 0, 0, 2);
                Assert.AreEqual(0, asset.LayerArray.GetPixelData<Color32>(0, 0)[0].r);
                var added = layers.AddLayer();
                asset.RefreshLayers(layers.layerDatas, 0, 1, 1);
                Assert.AreSame(heights, asset.HeightTex);
                var array = asset.LayerArray;
                added.UpdateTextureScale(new Vector2(12, -40));
                asset.RefreshScale(1);
                Assert.AreEqual(new Vector4(12, -40, 0, 0), asset.LayerParams.GetRawTextureData<Vector4>()[1]);
                added.UpdateDiffuse(0, Texture2D.blackTexture, false);
                asset.RefreshLayers(layers.layerDatas, 0, 1, 1);
                Assert.AreSame(array, asset.LayerArray);
                Assert.AreEqual(0, array.GetPixelData<Color32>(0, 0)[0].r);
                Assert.AreEqual(0, array.GetPixelData<Color32>(0, 1)[0].r);
                Assert.AreEqual(255, array.GetPixelData<Color32>(0, 2)[0].r);
                Assert.AreSame(heights, asset.HeightTex);
            }
            finally { layers.Clear(); }
        }

        [Test]
        public void PixelBoundsClipToRectangularCanvasAtCorners()
        {
            Assert.AreEqual(new RectInt(0, 0, 16, 8), BaseMapEditCommand.PixelBounds(256, 128, Vector2.zero, .125f));
            Assert.AreEqual(new RectInt(240, 120, 16, 8), BaseMapEditCommand.PixelBounds(256, 128, Vector2.one, .125f));
        }

        [Test]
        public void BitmapExportPadsScanlinesAndUsesBgr()
        {
            var file = IO.Path.GetTempFileName();
            try
            {
                TerrainBrush.WriteBitmap(file, 1, 2, (x, y) => new Color32((byte)y, 2, 3, 255));
                var bytes = IO.File.ReadAllBytes(file);
                Assert.AreEqual(62, bytes.Length);
                CollectionAssert.AreEqual(new byte[] { 3, 2, 0, 0, 3, 2, 1, 0 }, new System.ArraySegment<byte>(bytes, 54, 8));
            }
            finally { IO.File.Delete(file); }
        }

        [Test]
        public void PartialCanvasUndoReusesOneTileAndRestoresPixels()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("需要 GPU");
            var shader = Shader.Find("Sango/brush");
            Assert.IsNotNull(shader);
            Assert.IsTrue(shader.isSupported);
            var owner = new MapBaseColor(null);
            var canvas = new RenderTexture(512, 256, 0, RenderTextureFormat.ARGB32);
            var brush = new Material(shader);
            var read = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            owner.texture[1] = canvas;
            var command = new BaseMapEditCommand(owner, 1, brush, "paint");
            Color Pixel(int x, int y)
            {
                RenderTexture.active = canvas;
                read.ReadPixels(new UnityEngine.Rect(x, y, 1, 1), 0, 0, false);
                RenderTexture.active = previous;
                return read.GetPixel(0, 0);
            }
            try
            {
                Graphics.Blit(Texture2D.whiteTexture, canvas);
                brush.SetColor("_BrushColor", Color.black);
                brush.SetTexture("_BrushTex", Texture2D.whiteTexture);
                brush.SetTexture("_OriginalTex", Texture2D.whiteTexture);
                var uv = new Vector2(.125f, .25f);
                command.Stamp(uv, .1f);
                command.Stamp(uv, .1f);
                Assert.Less(command.HistoryBytes, 70 * 1024);
                Assert.Less(Pixel(64, 64).r, .05f);
                Assert.Greater(Pixel(64, 192).r, .95f);
                command.Undo();
                Assert.Greater(Pixel(64, 64).r, .95f);
                command.Redo();
                Assert.Less(Pixel(64, 64).r, .05f);
                Assert.AreSame(canvas, owner.texture[1]);
            }
            finally
            {
                RenderTexture.active = previous;
                command.Destroy();
                BaseMapEditCommand.Release(canvas);
                UnityEngine.Object.DestroyImmediate(brush);
                UnityEngine.Object.DestroyImmediate(read);
            }
        }
    }
}
