using NUnit.Framework;
using Sango.Render;
using Sango.Tools;
using Sango.Tools.UndoRedo;
using UnityEngine;
using UnityEngine.Rendering;
using Step = Sango.Tools.MapEditorGesture.Action;

namespace Sango.Tests.EditMode
{
    public sealed class MapEditorSamplingTests
    {
        sealed class RecordingBrush : BrushBase
        {
            internal int taps, starts, moves, ends, samples;
            internal Vector3 last;
            internal bool samplePreview;

            internal RecordingBrush() : base(null) { }
            public override void DrawGizmos(Vector3 point) => samplePreview = SampleAtPress;
            public override void Modify(Vector3 point, MapEditor map) => taps++;
            public override void OnDragStart(Vector3 point) => starts++;
            public override void OnDrag(Vector3 point) => moves++;
            public override void OnDragEnd(Vector3 point) { ends++; last = point; }
            public override void SuckValue(Vector3 point, MapEditor map) { samples++; last = point; }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AltReleasedBeforePointerStillSamplesOnlyAtRelease(bool dragged)
        {
            var brush = new RecordingBrush();
            brush.DispatchPointer(Step.Begin, Vector3.zero, false, true);
            brush.DispatchPointer(dragged ? Step.Stroke : Step.Preview, Vector3.right, dragged, false);
            Assert.IsTrue(brush.samplePreview);
            Assert.AreEqual(0, brush.samples);
            brush.DispatchPointer(Step.Release, Vector3.forward, dragged, false);
            brush.FinishStroke();
            Assert.AreEqual(1, brush.samples);
            Assert.AreEqual(Vector3.forward, brush.last);
            Assert.AreEqual(0, brush.taps + brush.starts + brush.moves + brush.ends);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LateAltDoesNotChangeADrawingGesture(bool dragged)
        {
            var brush = new RecordingBrush();
            brush.DispatchPointer(Step.Begin, Vector3.zero, false, false);
            brush.DispatchPointer(Step.Release, Vector3.one, dragged, true);
            brush.FinishStroke();
            brush.FinishStroke();
            Assert.IsFalse(brush.samplePreview);
            Assert.AreEqual(0, brush.samples);
            Assert.AreEqual(dragged ? 0 : 1, brush.taps);
            Assert.AreEqual(dragged ? 1 : 0, brush.starts);
            Assert.AreEqual(brush.starts, brush.moves);
            Assert.AreEqual(brush.starts, brush.ends);
        }

        static Touch Finger(int id, TouchPhase phase) =>
            new Touch { fingerId = id, phase = phase, position = new Vector2(20 * id, 40) };

        [Test]
        public void SampleCanBeginOnTheFrameAfterTheButtonLifts()
        {
            var input = new MapEditorGesture();
            Assert.AreEqual(Step.None, input.Step(1, Finger(1, TouchPhase.Began), default, true, false, 5));
            Assert.AreEqual(Step.None, input.Step(1, Finger(1, TouchPhase.Ended), default, true, false, 5));
            Assert.AreEqual(Step.Begin, input.Step(1, Finger(2, TouchPhase.Began), default, false, false, 5));
            Assert.AreEqual(Step.Release, input.Step(1, Finger(2, TouchPhase.Ended), default, false, false, 5));
        }

        [TestCase("pinch")]
        [TestCase("ui")]
        [TestCase("cancel")]
        [TestCase("lost")]
        [TestCase("focus")]
        public void InterruptedSampleCannotPaintOrConsumeALateRelease(string reason)
        {
            var brush = new RecordingBrush();
            var input = new MapEditorGesture();
            Step begin = input.Step(1, Finger(1, TouchPhase.Began), default, false, false, 5);
            brush.DispatchPointer(begin, Vector3.zero, false, true);
            brush.DispatchPointer(Step.Stroke, Vector3.one, true, false);
            if (reason == "focus")
            {
                brush.FinishStroke();
                input.Block();
            }
            else
            {
                var a = Finger(1, reason == "cancel" ? TouchPhase.Canceled : TouchPhase.Moved);
                var b = Finger(2, TouchPhase.Began);
                int count = reason == "lost" ? 0 : reason == "pinch" ? 2 : 1;
                Step step = input.Step(count, a, b, reason == "ui", false, 5);
                Assert.AreEqual(Step.Interrupt, step);
                brush.DispatchPointer(step, Vector3.one, true, false);
            }
            brush.DispatchPointer(Step.Release, Vector3.right, true, false);
            Assert.AreEqual(0, brush.samples + brush.taps + brush.starts + brush.moves + brush.ends);
            brush.DispatchPointer(Step.Begin, Vector3.one, false, false);
            brush.DispatchPointer(Step.Release, Vector3.one, false, false);
            Assert.AreEqual(1, brush.taps);
        }

        [Test]
        public void InterruptedDrawingCommitsOnlyTheLastValidPoint()
        {
            var brush = new RecordingBrush();
            brush.DispatchPointer(Step.Begin, Vector3.zero, false, false);
            brush.DispatchPointer(Step.Stroke, Vector3.right, true, false);
            brush.DispatchPointer(Step.Interrupt, Vector3.forward, true, true);
            brush.FinishStroke();
            Assert.AreEqual(1, brush.ends);
            Assert.AreEqual(Vector3.right, brush.last);
            Assert.AreEqual(0, brush.samples);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OneShotSamplesTheActiveSeasonFromNonReadableOrEditedTexture(bool edited)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("取色需要图形设备");
            var host = new GameObject("MapEditor.Sampling");
            host.SetActive(false);
            var editor = host.AddComponent<MapEditor>();
            var map = editor.map = new MapRender();
            map.mapData = new MapData(map);
            map.mapData.Create(8, 4, 20);
            map.curSeason = 2;
            map.mapBaseColor = new MapBaseColor(map);
            var brush = new TerrainBrush(editor) { brushType = TerrainBrush.BrushType.BaseMap };
            var image = new Texture2D(4, 2, TextureFormat.RGBA32, false);
            var pixels = new Color32[8];
            pixels[4] = new Color32(39, 87, 213, 64);
            pixels[3] = new Color32(255, 2, 3, 255);
            var oldTarget = RenderTexture.active;
            var oldBrush = Shader.GetGlobalVector("_Brush");
            float oldType = Shader.GetGlobalFloat("_BrushType");
            var oldColor = Shader.GetGlobalColor("_BrushColor");
            var oldTexture = Shader.GetGlobalTexture("_BrushTex");
            var oldOverlay = Shader.GetGlobalTexture("_TerrainOverlayTex");
            float oldOverlayFlag = Shader.GetGlobalFloat("_TerrainOverlayShowFlag");
            float oldTerrainFlag = Shader.GetGlobalFloat("_TerrainTypeShowFlag");
            var scratch = RenderTexture.GetTemporary(2, 2);
            RenderTexture canvas = null;
            try
            {
                image.SetPixels32(pixels);
                image.Apply(false, true);
                map.mapBaseColor.texture[2] = image;
                if (edited)
                {
                    canvas = new RenderTexture(4, 2, 0, RenderTextureFormat.ARGB32);
                    BaseMapEditCommand.Blit(image, canvas);
                    map.mapBaseColor.texture[2] = canvas;
                }
                RenderTexture.active = scratch;
                var before = brush.CurrentColor;
                brush.RequestColorSample(true);
                brush.DispatchPointer(Step.Begin, Vector3.zero, false, editor.SampleHeld);
                brush.FinishStroke();
                Assert.IsFalse(editor.SamplingArmed);
                Assert.IsFalse(brush.ReadingScreen);
                Assert.AreEqual(before, brush.CurrentColor);

                brush.RequestColorSample(false);
                Assert.IsTrue(editor.SamplingArmed);
                brush.DispatchPointer(Step.Begin, Vector3.zero, false, editor.SampleHeld);
                brush.DispatchPointer(Step.Stroke, Vector3.right, true, false);
                Assert.AreEqual(0, Shader.GetGlobalFloat("_BrushType"));
                Assert.AreEqual(before, brush.CurrentColor);
                // (x, z) = (5, 5) -> (u, v) = (.125, .75) -> texel (0, 1).
                brush.DispatchPointer(Step.Release, new Vector3(5, 0, 5), true, false);
                brush.FinishStroke();
                Assert.AreEqual(new Color32(39, 87, 213, 255), (Color32)brush.CurrentColor);
                Assert.IsFalse(editor.SamplingArmed);
                brush.SuckValue(new Vector3(20, 0, 40), editor);
                Assert.AreEqual(pixels[3], (Color32)brush.CurrentColor);
                Assert.AreSame(scratch, RenderTexture.active);
                Assert.IsNull(brush.baseMap[2]);
                Assert.AreSame(edited ? (Texture)canvas : image, map.mapBaseColor.texture[2]);
            }
            finally
            {
                brush.Cleanup();
                RenderTexture.active = oldTarget;
                RenderTexture.ReleaseTemporary(scratch);
                BaseMapEditCommand.Release(canvas);
                UnityEngine.Object.DestroyImmediate(image);
                UnityEngine.Object.DestroyImmediate(host);
                Shader.SetGlobalVector("_Brush", oldBrush);
                Shader.SetGlobalFloat("_BrushType", oldType);
                Shader.SetGlobalColor("_BrushColor", oldColor);
                Shader.SetGlobalTexture("_BrushTex", oldTexture);
                Shader.SetGlobalTexture("_TerrainOverlayTex", oldOverlay);
                Shader.SetGlobalFloat("_TerrainOverlayShowFlag", oldOverlayFlag);
                Shader.SetGlobalFloat("_TerrainTypeShowFlag", oldTerrainFlag);
            }
        }
    }
}
