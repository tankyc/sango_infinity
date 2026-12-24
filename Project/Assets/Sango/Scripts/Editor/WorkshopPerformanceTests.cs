using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.San11;
using Sango.UI;
using Sango.Workshop;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using IO = System.IO;
using Obj = UnityEngine.Object;
using Timer = System.Diagnostics.Stopwatch;

namespace Sango.Tests.EditMode
{
    // Graphics-dependent. Measure the isolated workload, including a synchronous GPU fence,
    // independently of test-runner scheduling and of the rest of the game loop.
    public sealed class WorkshopPerformanceTests
    {
        const int Warmup = 12, Samples = 90;
        static readonly PropertyInfo Custom = typeof(Sango.Path).GetProperty(nameof(Sango.Path.CustomEditRootPath));
        string root, previous;
        string addedContent;
        Camera camera;
        RenderTexture target;
        Texture2D pixel;
        BattleWorkshop editor;

        [SetUp]
        public void Setup()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires a graphics device");
            previous = Sango.Path.CustomEditRootPath;
            root = IO.Path.Combine(Application.temporaryCachePath, "WorkshopPerf-" + Guid.NewGuid().ToString("N"));
            IO.Directory.CreateDirectory(root);
            Custom.SetValue(null, root);
            camera = new GameObject("Workshop benchmark", typeof(Camera)).GetComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.orthographic = true;
            camera.orthographicSize = 84;
            camera.transform.SetPositionAndRotation(new Vector3(0, 128, -128), Quaternion.Euler(45,0,0));
            camera.cullingMask = 1 << 30;
            target = new RenderTexture(1920, 1080, 24);
            camera.targetTexture = target;
            pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            TestContext.WriteLine($"BENCH {SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceType} {SystemInfo.processorType} instancing={SystemInfo.supportsInstancing}");
        }

        [TearDown]
        public void Cleanup()
        {
            if (addedContent != null) Sango.Path.RemoveSearchPath(addedContent);
            if (editor) editor.Close();
            if (camera)
            {
                camera.targetTexture = null;
                Obj.DestroyImmediate(camera.gameObject);
            }
            if (target) Obj.DestroyImmediate(target);
            if (pixel) Obj.DestroyImmediate(pixel);
            if (root == null) return;
            Custom.SetValue(null, previous);
            if (IO.Directory.Exists(root)) IO.Directory.Delete(root, true);
        }

        // A tessellated, animated grid with 24 bones, 1,024 vertices and 1,922 triangles.
        static byte[] Rig()
        {
            using var bin = new IO.MemoryStream();
            using var w = new IO.BinaryWriter(bin);
            var views = new List<object>();
            var accessors = new List<object>();
            void Field(string type, int count, int componentType, Action<int> emit)
            {
                int at = (int)bin.Length;
                for (int i = 0; i < count; ++i) emit(i);
                accessors.Add(new { bufferView = views.Count, componentType, count, type });
                views.Add(new { buffer = 0, byteOffset = at, byteLength = (int)bin.Length - at });
            }
            Field("VEC3", 1024, 5126, i => { w.Write((i % 32 - 16) / 48f); w.Write(i / 32 / 31f); w.Write(0f); });
            Field("VEC4", 1024, 5121, i => w.Write(i % 24));
            Field("VEC4", 1024, 5126, i => { w.Write(1f); w.Write(0f); w.Write(0f); w.Write(0f); });
            int[] corners = { 0,32,1,1,32,33 };
            Field("SCALAR", 31*31*6, 5123, i => w.Write((ushort)(i/6 + i/(6*31) + corners[i%6])));
            Field("SCALAR", 31, 5126, i => w.Write(i / 30f));
            Field("VEC3", 31, 5126, i => { w.Write(0f); w.Write(.02f*Mathf.Sin(i/5f)); w.Write(0f); });
            int[] joints = Enumerable.Range(1,24).ToArray();
            var nodes = new List<object> { new { mesh = 0, skin = 0, children = joints } };
            nodes.AddRange(joints.Select(_ => new object()));
            var json = JsonConvert.SerializeObject(new {
                asset = new { version = "2.0" }, scenes = new[] { new { nodes = new[] { 0 } } }, nodes,
                buffers = new[] { new { byteLength = bin.Length } }, bufferViews = views, accessors,
                meshes = new[] { new { primitives = new[] { new { attributes = new { POSITION = 0, JOINTS_0 = 1, WEIGHTS_0 = 2 }, indices = 3 } } } },
                skins = new[] { new { joints } },
                animations = new[] { new { samplers = new[] { new { input = 4, output = 5 } },
                    channels = joints.Select(node => new { sampler = 0, target = new { node, path = "translation" } }) } }
            });
            while (json.Length % 4 != 0) json += " ";
            using var file = new IO.MemoryStream();
            using var output = new IO.BinaryWriter(file);
            output.Write(0x46546C67); output.Write(2); output.Write(28 + json.Length + (int)bin.Length);
            output.Write(json.Length); output.Write(0x4E4F534A); output.Write(Encoding.ASCII.GetBytes(json));
            output.Write((int)bin.Length); output.Write(0x004E4942); output.Write(bin.ToArray());
            return file.ToArray();
        }

        static UnitDesign Asset(bool model)
        {
            var unit = new UnitDesign { type = model ? 2 : 1, mesh = model, count = 36, columns = 6 };
            var bytes = new Dictionary<string, byte[]>();
            if (model)
            {
                unit.model = Guid.NewGuid().ToString("N");
                bytes.Add(unit.model, Rig());
                unit.motions[0].animation = 0;
            }
            else
            {
                var image = new Texture2D(128, 128);
                var pixels = Enumerable.Repeat(Color.white, 128 * 128).ToArray();
                try
                {
                    image.SetPixels(pixels);
                    image.Apply();
                    var png = image.EncodeToPNG();
                    for (int i = 0; i < 24; i++) bytes.Add(Guid.NewGuid().ToString("N"), png);
                    unit.motions[0].frames = bytes.Keys.ToArray();
                }
                finally { Obj.DestroyImmediate(image); }
            }
            unit.Save(bytes);
            return unit;
        }

        IEnumerator Measure(string label, Action<int> submit, Action render, int allocationsPerFrame = 0)
        {
            var cpu = new double[Samples];
            var total = new double[Samples];
            var gc = Recorder.Get("GC.Alloc");
            gc.enabled = false;
            gc.FilterToCurrentThread();
            int allocations = 0;
            try
            {
                gc.enabled = true;
                GC.KeepAlive(new byte[100]);
                gc.enabled = false;
                Assert.Greater(gc.sampleBlockCount, 0, "Allocation recorder unavailable");
                for (int i = -Warmup; i < Samples; ++i)
                {
                    yield return null;
                    var prev = RenderTexture.active;
                    try
                    {
                        gc.enabled = true;
                        long t0 = Timer.GetTimestamp();
                        submit(i + Warmup);
                        long t1 = Timer.GetTimestamp();
                        gc.enabled = false;
                        render();
                        RenderTexture.active = target;
                        pixel.ReadPixels(new Rect(960,540,1,1),0,0,false);
                        long t2 = Timer.GetTimestamp();
                        if (i < 0) continue;
                        cpu[i] = 1000d * (t1-t0) / Timer.Frequency;
                        total[i] = 1000d * (t2-t0) / Timer.Frequency;
                        allocations += gc.sampleBlockCount;
                    }
                    finally { RenderTexture.active = prev; }
                }
            }
            finally { gc.enabled = false; gc.CollectFromAllThreads(); }
            Array.Sort(cpu);
            Array.Sort(total);
            int p95 = (int)Math.Ceiling(.95 * Samples) - 1;
            TestContext.WriteLine($"BENCH {label} n={Samples} cpu_ms_p50={cpu[Samples/2]:F4} p95={cpu[p95]:F4} gc_calls={allocations} sync_ms_p50={total[Samples/2]:F4} p95={total[p95]:F4} max={total[Samples-1]:F4}");
            Assert.LessOrEqual(allocations, Samples * allocationsPerFrame, label + " submission GC.Alloc");
        }

        [UnityTest]
        public IEnumerator VisibleFormations()
        {
            foreach (bool model in new[] { false, true })
            {
                using var unit = new UnitVisual(Asset(model));
                if (model) Assert.AreEqual(1024, unit.Model.Vertices);
                yield return Measure(model ? "skin64x36" : "sprite64x36", tick =>
                {
                    for (int i = 0; i < 64; i++)
                    {
                        var pos = new Vector3((i % 8 - 3.5f) * 22, 0, (i / 8 - 3.5f) * 22);
                        unit.Draw(camera, 30, pos, Quaternion.identity, 0, (tick+i) / 30f);
                    }
                }, camera.Render);
                var prev = RenderTexture.active;
                var capture = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
                try
                {
                    RenderTexture.active = target;
                    capture.ReadPixels(new Rect(0,0,1920,1080),0,0,false);
                    var pixels = capture.GetPixels32();
                    int visible = pixels.Count(c => c.g > 90);
                    TestContext.WriteLine($"BENCH coverage={visible}");
                    Assert.Greater(visible, 50000, "Missing formation pixels");
                    for (int i = 0; i < 64; ++i)
                    {
                        var center = camera.WorldToScreenPoint(new Vector3((i % 8 - 3.5f) * 22, 2, (i / 8 - 3.5f) * 22));
                        int covered = 0;
                        for (int y = (int)center.y - 35; y < (int)center.y + 35; y++)
                            for (int x = (int)center.x - 50; x < (int)center.x + 50; x++)
                                if (pixels[y * capture.width + x].g > 90) ++covered;
                        Assert.Greater(covered, 900, $"Missing or collapsed formation {i}");
                    }
                }
                finally { RenderTexture.active = prev; Obj.DestroyImmediate(capture); }
            }
        }

        [UnityTest]
        public IEnumerator AtlasFormations()
        {
            const int frames = 512;
            var sheet = new Texture2D(1024, 512, TextureFormat.RGBA32, false);
            string key = Guid.NewGuid().ToString("N");
            var data = new Dictionary<string, byte[]>();
            try
            {
                sheet.SetPixels32(Enumerable.Repeat(new Color32(255, 255, 255, 255), sheet.width * sheet.height).ToArray());
                sheet.Apply();
                data.Add(key, sheet.EncodeToPNG());
            }
            finally { Obj.DestroyImmediate(sheet); }
            var design = new UnitDesign { type = 5, count = 36, columns = 6 };
            var grid = new AtlasGrid { columns = 32, rows = 16 };
            design.motions[0].SetFrames(Enumerable.Repeat(key, frames).ToArray(), grid.Slice(1024, 512, 1), false);
            using var unit = new UnitVisual(design, data);
            yield return Measure("atlas512_64x36", tick =>
            {
                for (int i = 0; i < 64; i++)
                    unit.Draw(camera, 30, new Vector3((i % 8 - 3.5f) * 22, 0, (i / 8 - 3.5f) * 22),
                        Quaternion.identity, 0, (tick * 5 + i) / 12f);
            }, camera.Render);
        }

        [UnityTest]
        public IEnumerator MapModelPreview()
        {
            var data = new ScenarioCommonData();
            data.Load(IO.Path.GetFullPath(IO.Path.Combine(Application.dataPath, "../../Build/Content/Data/Common/TroopTypes.json")));
            camera.orthographicSize = 26;
            using var cavalry = new MapTroopPreview(data.TroopTypes.Get(18), true);
            using var ship = new MapTroopPreview(data.TroopTypes.Get(9), true);
            using var soldiers = new MapTroopPreview(data.TroopTypes.Get(2), false);
            using var wagon = new MapTroopPreview(data.TroopTypes.Get(6), false);
            var previews = new[] { cavalry, ship, soldiers, wagon };
            yield return Measure("map_models", tick =>
            {
                float time = tick / 30f;
                for (int i = 0; i < previews.Length; i++)
                    previews[i].Draw(camera, 30, Vector3.right * (i - 1.5f) * 22,
                        Quaternion.Euler(0, tick, 0), 2, time, time / 4, Color.white);
            }, camera.Render);
        }

        [UnityTest]
        public IEnumerator TimelinePreview()
        {
            var data = new ScenarioCommonData();
            var dir = IO.Path.GetFullPath(IO.Path.Combine(Application.dataPath, "../../Build/Content/Data/Common"));
            var content = IO.Path.GetFullPath(IO.Path.Combine(dir, "../.."));
            addedContent = Sango.Path.AddSearchPath(content) ? content : null;
            data.Load(IO.Path.Combine(dir,"TroopTypes.json"));
            data.Load(IO.Path.Combine(dir,"Skills.json"));
            Asset(false);
            Asset(true);
            var design = new EffectDesign { key = 2034 };
            // Use the built-in solid image so the benchmark also exercises particles without effect.wft.
            design.layers.Add(new EffectDesign.Layer { image = -1, fullImage = true, particles = 32, life = 3, spread = 360, launchSpeed = 10, width = 10, height = 10 });
            new EffectLibrary().Save(design, 0, new Dictionary<string, byte[]>());
            using (var fx = new StageEffects()) Assert.NotNull(fx.Get(design.key), fx.Error);
            var draft = BattleSkill.From(data.Skills.Get(3), 2);
            for (int i=0; i<4; i++) draft.score.cues.Add(new BattleCue { kind=CueKind.Effect, effect=2034, length=2.5f, anchor=i%3 });
            for (int i=draft.score.cues.Count; i<128; ++i) draft.score.cues.Add(new BattleCue { kind=CueKind.Sound, time=i/60f });
            draft.Validate();
            WorkshopData.Save(WorkshopData.SkillFile(3), draft);
            editor = BattleWorkshop.Show(true, data);
            Assert.AreEqual(128, editor.Skill.score.cues.Count);
            Assert.AreEqual(2, editor.Skill.troop);
            var canvas = editor.GetComponent<Canvas>();
            camera.cullingMask = 1 << 5;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            var seek = (Action<float>)Delegate.CreateDelegate(typeof(Action<float>),editor, "Seek");
            var draw = (Action)Delegate.CreateDelegate(typeof(Action),editor, "DrawStage");
            var update = (Action)Delegate.CreateDelegate(typeof(Action),editor, "Update");
            void Render()
            {
                if (editor.PreviewCamera.enabled) editor.PreviewCamera.Render();
                Canvas.ForceUpdateCanvases();
                camera.Render();
            }
            yield return Measure("timeline128", t => { seek(t % 75 / 30f); draw(); }, Render, 1);
            yield return Measure("paused", _ => update(), Render);
            Assert.IsFalse(editor.PreviewCamera.enabled);
            seek(.15f);
            draw();
            Assert.IsTrue(editor.PreviewCamera.enabled, "Seeking must invalidate the cached stage");
        }
    }
}
