using System.Collections;
using System.Reflection;
using NUnit.Framework;
using Sango.Core;
using Sango.Render;
using Sango.Tools;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using IO = System.IO;
using Step = Sango.Tools.MapEditorGesture.Action;

namespace Sango.Tests.EditMode
{
    public sealed class MapEditorInteractionTests
    {
        [TestCase(750, 1334, 326)]
        [TestCase(2400, 1080, 420)]
        [TestCase(1080, 2400, 480)]
        [TestCase(1024, 768, 132)]
        [TestCase(1280, 550, 110)]
        public void AllToolsAreInsideTheHitArea(int width, int height, int dpi)
        {
            foreach (bool touch in new[] { true, false })
            foreach (bool left in new[] { true, false })
            {
                var safe = new UnityEngine.Rect(24, 15, width - 42, height - 38);
                var layout = new MapWorkspaceLayout(width, height, safe, dpi, touch, left);
                for (int i = 0; i < MapWorkspaceLayout.ToolCount; i++)
                {
                    var r = layout.ToolButton(i);
                    Assert.GreaterOrEqual(r.width, 44);
                    Assert.GreaterOrEqual(r.height, 44);
                    Assert.IsTrue(layout.Covers(r.center, false, false));
                    Assert.IsTrue(layout.Bounds.Contains(r.min) && layout.Bounds.Contains(r.max));
                    Assert.IsFalse(layout.Panel.Overlaps(r));
                    if (i > 0) Assert.IsFalse(layout.ToolButton(i-1).Overlaps(r));
                }
            }
        }

        [Test]
        public void SwipingLongPanelsCancelsTapsButKeepsSlidersAndTheScrollbar()
        {
            var swipe = new PanelSwipe();
            var view = new UnityEngine.Rect(100, 70, 340, 230);
            var scroll = new Vector2(0, 50);
            var center = view.center;
            Assert.IsFalse(swipe.Step(EventType.MouseDown, center, view, false, ref scroll));
            Assert.IsFalse(swipe.Step(EventType.MouseUp, center + Vector2.right, view, false, ref scroll));
            swipe.Step(EventType.MouseDown, center, view, false, ref scroll);
            Assert.IsTrue(swipe.Step(EventType.MouseDrag, center - Vector2.up * 80, view, false, ref scroll));
            Assert.AreEqual(130, scroll.y);
            Assert.IsTrue(swipe.Step(EventType.MouseUp, center, view, false, ref scroll));
            swipe.Step(EventType.MouseDown, center, view, false, ref scroll);
            Assert.IsFalse(swipe.Step(EventType.MouseDrag, center + Vector2.right * 55, view, false, ref scroll));
            Assert.IsFalse(swipe.Step(EventType.MouseDrag, center + Vector2.up * 99, view, false, ref scroll));
            swipe.Step(EventType.MouseDown, view.max - Vector2.one * 10, view, false, ref scroll);
            Assert.IsFalse(swipe.Step(EventType.MouseDrag, center, view, false, ref scroll));
            Assert.AreEqual(130, scroll.y);
            swipe.Step(EventType.MouseDown, center, view, false, ref scroll);
            Assert.IsTrue(swipe.Step(EventType.MouseDrag, center, view, true, ref scroll));
            Assert.IsTrue(swipe.Step(EventType.MouseUp, center, view, false, ref scroll));
            Assert.AreEqual(2, MapEditorWindows.FilesPerPage(344, true));
            Assert.AreEqual(7, MapEditorWindows.FilesPerPage(566, true));
        }

        static void VerifyFiles(MapEditor editor, string path, int region, Vector3 point, int count)
        {
            editor.OpenDocument(path, false);
            Assert.AreEqual(region, editor.map.mapSkyBox.SkyTable.RegionAt(point));
            var config = editor.map.mapModels.effects.Config;
            Assert.AreEqual(count, config.sites.Length);
            var site = config.sites[count-1];
            Assert.AreEqual(point, site.Position);
            Assert.AreEqual(16, site.id);
            Assert.AreEqual(1.5f, site.scale);
            Assert.AreEqual(.4f, site.yaw, .0001f);
            Assert.IsTrue(site.enabled);
        }

        [UnityTest]
        public IEnumerator EditSkyAndEffectsThenSampleRenderedColor()
        {
            yield return new EnterPlayMode();
            yield return SceneManager.LoadSceneAsync("Game");
            for (int i = 0; i < 120 && Window.Instance.GetWindow("window_start")?.ugui_instance == null; ++i)
                yield return null;
            Game.Instance.EnterMapEditor();
            yield return null;
            yield return null;
            var editor = MapEditor.Active;
            Assert.IsTrue(editor);
            string dir = IO.Path.Combine(IO.Path.GetTempPath(), "MapToolCheck-" + System.Guid.NewGuid().ToString("N"));
            GameObject overlay = null;
            try
            {
                editor.OpenDocument(IO.Path.Combine(Path.ContentRootPath, "Map", "DefaultMap.bin"), false);
                yield return null;
                Vector3 center = new Vector3(2560, 63, 2560);
                editor.SelectTool(MapEditor.Tool.Sky);
                yield return null;
                var sky = editor.map.mapSkyBox.SkyTable;
                int before = sky.RegionAt(center);
                int region = (before + 1) % San11Sky.NoTarget;
                editor.skyBrush.Selected = region;
                editor.skyBrush.Modify(center, editor);
                Assert.AreEqual(region, sky.RegionAt(center));
                var history = editor.undoRedoManager;
                Assert.IsTrue(history.Undo());
                Assert.AreEqual(before, sky.RegionAt(center));
                Assert.IsTrue(history.Redo());
                editor.SelectTool(MapEditor.Tool.Effect);
                yield return null;
                var brush = editor.effectBrush;
                var doc = editor.map.mapModels.effectEdits;
                Assert.IsNotNull(doc);
                int count = doc.Config.sites.Length;
                brush.Place(center + Vector3.right * 70, MapEffectBrush.Mode.Place, 16);
                Assert.AreEqual(count + 1, doc.Config.sites.Length);
                brush.Place(center, MapEffectBrush.Mode.Move, 0);
                var edited = doc.Current.Copy();
                edited.yaw = .4f;
                edited.scale = 1.5f;
                doc.Change(history, doc.Selected, edited, "调整特效");
                brush.Place(center + Vector3.left * 20, MapEffectBrush.Mode.Copy, 0);
                Assert.AreEqual(count + 2, doc.Config.sites.Length);
                doc.Change(history, doc.Selected, null, "删除特效");
                Assert.IsTrue(history.Undo());
                Assert.AreEqual(count + 2, doc.Config.sites.Length);
                Assert.IsTrue(history.Redo());
                Assert.AreEqual(count + 1, doc.Config.sites.Length);
                Assert.AreEqual(center, editor.map.mapModels.effects.Anchor(count));
                yield return null;
                var camera = editor.SceneCamera;
                Assert.AreEqual(count, brush.Pick(camera, camera.WorldToScreenPoint(center), 26));

                string backup = IO.Path.Combine(dir, "backup.bin");
                MapEditorStorage.WriteBackup(editor.map, backup, null);
                Assert.IsTrue(doc.Dirty && sky.Dirty);
                string scaled = IO.Path.Combine(dir, "larger.bin");
                Assert.IsTrue(editor.SaveDocument(scaled, true));
                Assert.IsTrue(doc.Dirty && sky.Dirty);
                string normal = IO.Path.Combine(dir, "normal.bin");
                Assert.IsTrue(editor.SaveDocument(normal, false));
                Assert.IsFalse(doc.Dirty || sky.Dirty);
                Assert.IsTrue(history.Undo());
                Assert.IsTrue(doc.Dirty);
                Assert.IsTrue(history.Redo());
                Assert.IsFalse(doc.Dirty);
                VerifyFiles(editor, backup, region, center, count+1);
                yield return null;
                VerifyFiles(editor, scaled, region, new Vector3(center.x*2, center.y, center.z*2), count+1);
                yield return null;
                VerifyFiles(editor, normal, region, center, count+1);
                yield return null;
                TestContext.WriteLine("Sky and effects survived backup, doubled export and regular save.");

                editor.CreateNewMap(128,128,"Default");
                editor.SelectTool(MapEditor.Tool.Effect);
                yield return null;
                editor.effectBrush.Place(new Vector3(320, 4, 320), MapEffectBrush.Mode.Place, 23);
                string created = IO.Path.Combine(dir, "new.bin");
                Assert.IsTrue(editor.SaveDocument(created, false));
                editor.OpenDocument(created, false);
                Assert.AreEqual(23, editor.map.mapModels.effects.Config.sites[0].id);
                yield return null;

                editor.SelectTool(MapEditor.Tool.Terrain);
                var terrain = editor.terrain_brush;
                terrain.brushType = TerrainBrush.BrushType.BaseMap;
                terrain.OnBrushTypeChange();
                terrain.RestoreCanvas(editor.map.curSeason, Texture2D.blackTexture);
                var point = new Vector3(320, 0, 320);
                terrain.DispatchPointer(Step.Begin, point, false, true);
                terrain.DispatchPointer(Step.Release, point, false, false);
                terrain.FinishStroke();
                Assert.Less(terrain.CurrentColor.maxColorComponent, .01f);
                Assert.Zero(history.Count, "Releasing Alt first must not paint.");

                overlay = new GameObject("Sampling target", typeof(Canvas));
                var canvas = overlay.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 32000;
                var go = new GameObject("Swatch", typeof(RectTransform), typeof(Image));
                go.transform.SetParent(overlay.transform, false);
                var image = go.GetComponent<Image>();
                image.color = Color.magenta;
                image.rectTransform.sizeDelta = Vector2.one * 100;
                yield return null;
                typeof(MapEditor).GetProperty("PointerPosition", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(editor, new Vector2(Screen.width/2, Screen.height/2));
                terrain.RequestColorSample(true);
                terrain.DispatchPointer(Step.Begin, point, false, editor.SampleHeld);
                terrain.DispatchPointer(Step.Release, point, false, editor.SampleHeld);
                terrain.FinishStroke();
                for (int i=0; i<10 && terrain.ReadingScreen; ++i) yield return null;
                Assert.IsFalse(terrain.ReadingScreen || editor.SamplingArmed);
                Assert.AreEqual((Color32)Color.magenta, (Color32)terrain.CurrentColor);
                Assert.Zero(history.Count);
                TestContext.WriteLine("Screen sample FF00FF, Alt released before button, 0 extra commands.");
            }
            finally
            {
                if (overlay) UnityEngine.Object.Destroy(overlay);
                if (editor) UnityEngine.Object.Destroy(editor.gameObject);
                if (IO.Directory.Exists(dir)) IO.Directory.Delete(dir, true);
            }
            for (int i = 0; i < 200 && MapEditor.IsEditOn; i++) yield return null;
            yield return new ExitPlayMode();
        }
    }
}
