using NUnit.Framework;
using Sango.Render;
using Sango.Tools;
using Sango.Tools.UndoRedo;
using UnityEngine;
using Box = UnityEngine.Rect;
using Action = Sango.Tools.MapEditorGesture.Action;
using Edit = Sango.Tools.MapLabelBrush.LabelEdit;

namespace Sango.Tests.EditMode
{
    public sealed class MapEditorWorkspaceTests
    {
        readonly MapEditorGesture input = new MapEditorGesture();
        static Touch Finger(int id, float x, TouchPhase phase) =>
            new Touch { fingerId = id, position = new Vector2(x, 100), phase = phase };

        Action Single(float x, TouchPhase phase, bool blocked = false, bool pan = false) =>
            input.Step(1, Finger(2, x, phase), default, blocked, pan, 5);

        [SetUp]
        public void Reset() => input.Step(0, default, default, false, false, 5);

        [Test]
        public void GeneratedBaseMapKeepsVertexOrientationAndRgbChannels()
        {
            var ctx = new MapGen.MapGenContext
            {
                cellsX = 1, cellsY = 1, vertexXMax = 2, vertexYMax = 2,
                heightField = new float[] { 0, 1, 0, 1 }, cellTerrain = new byte[1, 1]
            };
            var tex = MapGen.BaseMapGenerator.BuildTexture(ctx, 2, 2, 0);
            try
            {
                Assert.AreEqual(12, tex.GetPixelData<byte>(0).Length);
                Assert.IsNotEmpty(tex.EncodeToPNG());
                tex.Apply(false);
                Color top = tex.GetPixel(0, 0), bottom = tex.GetPixel(0, 1);
                Assert.Greater(top.r, top.g);
                Assert.Greater(top.g, top.b);
                Assert.Greater(top.r, bottom.r);
                Assert.AreEqual(top, tex.GetPixel(1, 0));
            }
            finally { UnityEngine.Object.DestroyImmediate(tex); }
        }

        [TestCase(1)]
        [TestCase(2)]
        public void ExportOnlyScalesModelGroundPosition(int factor)
        {
            var root = new GameObject("MapEditor.Export");
            try
            {
                var item = root.AddComponent<Sango.Render.MapObject>();
                item.Awake();
                item.objId = 17;
                item.modelId = 1;
                item.position = new Vector3(13, 3, 7);
                item.rotation = new Vector3(10, 11, 12);
                item.scale = new Vector3(2, 3, 4);
                var models = new MapModels(null);
                models.dynamicObjects.Add(item);
                using var stream = new System.IO.MemoryStream();
                using var writer = new System.IO.BinaryWriter(stream);
                models.OnSaveScale(writer, factor);
                stream.Position = 0;
                using var reader = new System.IO.BinaryReader(stream);
                Assert.AreEqual(1, reader.ReadInt32());
                Assert.AreEqual(17, reader.ReadInt32());
                Assert.AreEqual(item.objType, reader.ReadInt32());
                Assert.AreEqual(item.bindId, reader.ReadInt32());
                Assert.AreEqual(1, reader.ReadInt32());
                Vector3 Triple() => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                Assert.AreEqual(new Vector3(13 * factor, 3, 7 * factor), Triple());
                Assert.AreEqual(item.rotation, Triple());
                Assert.AreEqual(item.scale, Triple());
                Assert.AreEqual(stream.Length, stream.Position);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void StationaryTapAndFastStrokeBothFinish()
        {
            Assert.AreEqual(Action.Begin, Single(40, TouchPhase.Began));
            Assert.AreEqual(Action.Release, Single(40, TouchPhase.Ended));
            Assert.IsFalse(input.Dragged);
            Single(40, TouchPhase.Began);
            Assert.AreEqual(Action.Stroke, Single(50, TouchPhase.Moved));
            Assert.AreEqual(Action.Release, Single(50, TouchPhase.Ended));
            Assert.IsTrue(input.Dragged);
            Single(40, TouchPhase.Began);
            Assert.AreEqual(Action.Release, Single(180, TouchPhase.Ended));
            Assert.IsTrue(input.Dragged);
        }

        [Test]
        public void PinchUsesCenterAndNeverPlacesAnObjectOnLift()
        {
            Single(50, TouchPhase.Began);
            var a = Finger(2, 50, TouchPhase.Stationary);
            var b = Finger(7, 150, TouchPhase.Began);
            Assert.AreEqual(Action.Interrupt, input.Step(2, a, b, false, false, 5));
            b = Finger(7, 250, TouchPhase.Moved);
            Assert.AreEqual(Action.Navigate, input.Step(2, b, a, false, false, 5));
            Assert.AreEqual(2f, input.Scale);
            Assert.AreEqual(50f, input.Delta.x);
            Assert.AreEqual(Action.None, Single(50, TouchPhase.Moved));
            Assert.AreEqual(Action.None, Single(50, TouchPhase.Ended));
            Assert.IsFalse(input.Active);
        }

        [Test]
        public void TouchOriginAndUiCrossingsOwnTheWholeGesture()
        {
            Assert.AreEqual(Action.None, Single(5, TouchPhase.Began, true));
            Assert.AreEqual(Action.None, Single(300, TouchPhase.Moved));
            Assert.AreEqual(Action.None, Single(300, TouchPhase.Ended));
            Reset();
            Single(40, TouchPhase.Began);
            Single(90, TouchPhase.Moved);
            Assert.AreEqual(Action.Interrupt, Single(250, TouchPhase.Moved, true));
            Assert.AreEqual(Action.None, Single(40, TouchPhase.Ended));
            Reset();
            Single(40, TouchPhase.Began);
            Assert.AreEqual(Action.Interrupt, Single(40, TouchPhase.Canceled));
        }

        [Test]
        public void NavigationIgnoresEditsAndReplacementFingerDoesNotTakeOver()
        {
            Single(70, TouchPhase.Began, pan: true);
            Assert.AreEqual(Action.Navigate, Single(110, TouchPhase.Moved, pan: true));
            Assert.AreEqual(40, input.Delta.x);
            Assert.AreEqual(Action.None, Single(110, TouchPhase.Ended, pan: true));
            Single(20, TouchPhase.Began);
            Assert.AreEqual(Action.Interrupt, input.Step(1, Finger(9, 100, TouchPhase.Moved), default, false, false, 5));
            Assert.IsFalse(input.Active);
        }

        [TestCase(2400, 1080, 90, 28, 2260, 1052, true)]
        [TestCase(1080, 2400, 0, 80, 1080, 2260, true)]
        [TestCase(640, 360, 30, 12, 600, 340, true)]
        [TestCase(1920, 1080, 0, 0, 0, 0, false)]
        public void LayoutUsesSafeAreaForPaintingAndControls(int w, int h, int x, int y, int sw, int sh, bool touch)
        {
            foreach (bool left in new[] { true, false })
            {
                var ui = new MapWorkspaceLayout(w, h, new Box(x, y, sw, sh), 460, touch, left);
                Assert.That(ui.Bounds.y * ui.Scale, Is.EqualTo(sh == 0 ? 0 : h - y - sh).Within(.01));
                Assert.That(ui.Bounds.x * ui.Scale, Is.EqualTo(x).Within(.01));
                foreach (var part in new[] { ui.Header, ui.Tools, ui.Panel, ui.Center(570, 566) })
                {
                    Assert.That(part.xMin, Is.GreaterThanOrEqualTo(ui.Bounds.xMin - .01));
                    Assert.That(part.yMin, Is.GreaterThanOrEqualTo(ui.Bounds.yMin - .01));
                    Assert.That(part.xMax, Is.LessThanOrEqualTo(ui.Bounds.xMax + .01));
                    Assert.That(part.yMax, Is.LessThanOrEqualTo(ui.Bounds.yMax + .01));
                }
                Assert.IsFalse(ui.Header.Overlaps(ui.Panel));
                Assert.IsFalse(ui.Tools.Overlaps(ui.Panel));
                Assert.IsTrue(ui.Covers(ui.Panel.center, true, false));
                Assert.IsFalse(ui.Covers(ui.Panel.center, false, false));
                Assert.IsTrue(ui.Covers(ui.Bounds.center, false, true));
                Assert.IsFalse(ui.Covers(ui.Bounds.center, false, false));
            }
        }

        [TestCase(TerrainEditCommand.EditType.Height)]
        [TestCase(TerrainEditCommand.EditType.Water)]
        [TestCase(TerrainEditCommand.EditType.Texture)]
        public void BitmapImportPreservesCornersAndSupportsSwapUndo(TerrainEditCommand.EditType type)
        {
            var map = new MapRender();
            map.mapData = new MapData(map);
            map.mapData.Create(4, 4, 1);
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.Guid.NewGuid() + ".bmp");
            try
            {
                TerrainBrush.WriteBitmap(path, 5, 5, (x, y) =>
                {
                    byte value = (byte)(235 + 4 * y + x);
                    return type == TerrainEditCommand.EditType.Texture ? MapData.get_layer_color(value) :
                        new Color32(0, 0, (byte)(255 - value), 255);
                });
                var import = new VertexBitmap(map, path, type);
                var vertices = map.mapData.vertexDatas;
                byte Read(int x, int y) => TerrainEditCommand.Value(ref vertices[x][y], type);
                byte old = Read(0, 0);
                Assert.AreEqual(25, import.HistoryBytes);
                import.Execute();
                Assert.AreEqual(251, Read(0, 0));
                Assert.AreEqual(239, Read(4, 4));
                Assert.AreEqual(255, Read(4, 0));
                import.Undo();
                Assert.AreEqual(old, Read(0, 0));
                import.Redo();
                Assert.AreEqual(235, Read(0, 4));
                import.Destroy();
                Assert.Zero(import.HistoryBytes);
                using (var file = System.IO.File.OpenWrite(path)) file.SetLength(55);
                Assert.Throws<System.IO.InvalidDataException>(() => new VertexBitmap(map, path, type));
                Assert.AreEqual(235, Read(0, 4));
            }
            finally { System.IO.File.Delete(path); }
        }

        [Test]
        public void AllByteLayerIndicesRoundTripInEditorPalette()
        {
            for (int i = 0; i < 256; i++)
            {
                Color32 pixel = MapData.get_layer_color(i);
                Assert.AreEqual(i, MapData.color_is_layer(pixel.r, pixel.g, pixel.b));
            }
            Assert.AreEqual(0, MapData.color_is_layer(0,0,0));
        }

        [Test]
        public void PrunedCreateDoesNotDestroyAnUndoableDeletedModel()
        {
            bool editing = MapEditor.IsEditOn;
            var go = new GameObject("Model lifetime");
            try
            {
                MapEditor.IsEditOn = true;
                var map = new MapRender();
                map.mapModels = new MapModels(map) { renderEnabled = false };
                var item = go.AddComponent<Sango.Render.MapObject>();
                item.Awake();
                map.AddStatic(item);
                var history = new UndoRedoManager { MaxHistoryCount = 2 };
                history.AddCommand(new ModelEditCommand(null, new ModelEditCommand.ObjectCreateAction(item), "created"));
                history.AddCommand(new ModelBrush.TransformEdit(item, Vector3.right, Vector3.zero,
                    Vector2Int.one, 13, Vector3.one * 2), true);
                history.AddCommand(new ModelBrush.Remove(item), true);
                Assert.IsFalse(item.isAdded);
                Assert.IsTrue(history.Undo());
                Assert.IsTrue(item.isAdded);
                Assert.AreEqual(Vector3.one * 2, item.scale);
                Assert.AreEqual(13, item.bindId);
                Assert.IsTrue(history.Undo());
                Assert.AreEqual(Vector3.one, item.scale);
                Assert.AreEqual(0, item.bindId);
                history.ClearHistory();
                Assert.AreEqual(1, map.mapModels.dynamicObjects.Count);
            }
            finally
            {
                MapEditor.IsEditOn = editing;
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void MovingDeletingAndReplayingLabelPreservesIdentityAndOrder()
        {
            bool editing = MapEditor.IsEditOn;
            var go = new GameObject("Test marker");
            try
            {
                MapEditor.IsEditOn = true;
                var map = new MapRender();
                map.mapModels = new MapModels(map) { renderEnabled = false };
                map.mapLabelSet = new MapLabelSet(map);
                var label = go.AddComponent<MapLabel>();
                map.mapLabelSet.labels.Add(label);
                map.AddStatic(label);
                Assert.AreSame(label, map.mapLabelSet.FindLabelAtPosition(Vector3.up * 25, 1));
                var history = new UndoRedoManager();
                history.AddCommand(new Edit(map, label, Edit.Kind.Create));
                history.AddCommand(new Edit(map, label, Edit.Kind.Move, Vector3.right), true);
                history.AddCommand(new Edit(map, label, Edit.Kind.Delete), true);
                for (int i = 0; i < 3; i++)
                {
                    Assert.IsFalse(label.isAdded);
                    Assert.AreEqual(0, map.mapLabelSet.labels.Count);
                    history.Undo();
                    Assert.AreSame(label, map.mapLabelSet.labels[0]);
                    Assert.AreEqual(Vector3.right, label.position);
                    history.Undo();
                    Assert.AreEqual(Vector3.zero, label.position);
                    history.Undo();
                    Assert.IsEmpty(map.mapModels.dynamicObjects);
                    history.Redo();
                    history.Redo();
                    history.Redo();
                }
                history.Undo();
                history.ClearHistory();
                Assert.IsTrue(label.isAdded);
                Assert.AreEqual(1, map.mapModels.dynamicObjects.Count);
            }
            finally
            {
                MapEditor.IsEditOn = editing;
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
