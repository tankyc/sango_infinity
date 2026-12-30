using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.Action;
using Sango.Core.San11;
using Sango.Manager;
using Sango.Render;
using UnityEngine;
using IO = System.IO;
using Sample = Sango.Render.San11TroopEffect.Sample;

namespace Sango.Tests.EditMode
{
    public sealed class TroopMarchEffectsTests
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

        [OneTimeSetUp]
        public void Setup()
        {
            if (string.IsNullOrEmpty(Path.ContentRootPath)) Path.Init();
        }

        [TestCase(1, true, false)]
        [TestCase(2, true, false)]
        [TestCase(5, false, true)]
        public void StockSkillsSelectTerrainEvenWithoutAnEnemy(int id, bool land, bool water)
        {
            var path = IO.Path.Combine(Application.dataPath, "../../Build/Content/Data/Common/Features.json");
            var feature = JObject.Parse(IO.File.ReadAllText(path))["Features"][id.ToString()];
            var data = feature["actionEntities"].Children<JObject>().Single(a => (string)a["class"] == "TroopIgnoreZOC");
            var unit = new Troop { LandTroopType = new TroopType { kind = 5 } };
            var action = new TroopIgnoreZOC();
            var old = GameEvent.OnTroopCalculateAttribute;
            try
            {
                GameEvent.OnTroopCalculateAttribute = null;
                action.Init(data, unit);
                GameEvent.OnTroopCalculateAttribute.Invoke(unit, new Scenario());
                Assert.AreEqual(land, TroopMarchEffects.Applies(unit, false));
                Assert.AreEqual(water, TroopMarchEffects.Applies(unit, true));
            }
            finally { action.Clear(); GameEvent.OnTroopCalculateAttribute = old; }
        }

        [Test]
        public void SiegeAndStatusPriorityDoNotMutateThePath()
        {
            var unit = new Troop { LandTroopType = new TroopType { kind = 2 } };
            Assert.False(TroopMarchEffects.Applies(unit, false));
            Assert.False(TroopMarchEffects.Applies(unit, true));
            unit.auraIgnoreZOC = true;
            Assert.True(TroopMarchEffects.Applies(unit, false));
            Assert.True(TroopMarchEffects.Applies(unit, true));
            unit.auraIgnoreZOC = false;
            unit.ignoreLandZOC = unit.ignoreWaterZOC = true;
            var flags = unit.pathFlags;
            foreach (int kind in new[] { 8, 9 })
            {
                unit.LandTroopType.kind = kind;
                Assert.False(TroopMarchEffects.Applies(unit, false));
                Assert.True(TroopMarchEffects.Applies(unit, true));
            }
            unit.LandTroopType.kind = 5;
            foreach (var status in new[] { TroopStateFlag.Chaos, TroopStateFlag.Escape })
            {
                typeof(Troop).GetField("stateFlags", Hidden).SetValue(unit, (int)status);
                Assert.False(TroopMarchEffects.Applies(unit, false));
                Assert.False(TroopMarchEffects.Applies(unit, true));
            }
            Assert.AreEqual(flags, unit.pathFlags);
        }

        [Test]
        public void TurningAndStoppingMatchTheMovingEmitterCapture()
        {
            var clip = new SchemeEffects.Clip(new EffectLibrary(), 73, new SortedSet<int>());
            var data = clip.frames.GetData<Sample>();
            Assert.AreEqual(4895, data.Length - 1);
            var trail = new MarchTrail(1);
            // 40 units/s along +Z, then +X from tick 60. Sample every other
            // tick as a 30 Hz client would, keeping the exact corner.
            for (int t = 0; t < 60; t += 2)
                trail.Advance(t, new Pose(Vector3.forward * (t * 40f / 60), Quaternion.identity));
            for (int t = 60; t <= 66; t += 2)
                trail.Advance(t, new Pose(new Vector3((t - 60) * 40f / 60, 0, 40), Quaternion.Euler(0, 90, 0)));
            var centers = new List<Vector3>();
            int rings = 0, streaks = 0;
            for (int i = clip.starts[66]; i < clip.starts[67]; ++i)
            {
                var sample = data[i];
                Assert.True(trail.TryPose(66, ref sample, ref rings, ref streaks, out var pose));
                if (sample.image == 3) centers.Add(pose.position + pose.rotation * sample.position);
            }
            Assert.AreEqual(3, centers.Count);
            Assert.That(Vector3.Distance(centers[0], new Vector3(18.0056f, 8, 40)), Is.LessThan(.001f));
            Assert.That(Vector3.Distance(centers[1], new Vector3(0, 8, 52.1505f)), Is.LessThan(.001f));
            Assert.That(Vector3.Distance(centers[2], new Vector3(0, 8, 46.4733f)), Is.LessThan(.001f));

            // 413480 at tick 90 leaves only the rings born at 77, 83 and 89.
            trail.Advance(89, Pose.identity);
            for (int tick = 90; tick <= 107; tick++)
            {
                rings = streaks = 0;
                int count = 0;
                for (int i = clip.starts[tick]; i < clip.starts[tick + 1]; ++i)
                {
                    var sample = data[i];
                    if (!trail.TryPose(tick, ref sample, ref rings, ref streaks, out _)) continue;
                    Assert.AreEqual(3, sample.image);
                    count++;
                }
                Assert.AreEqual(tick < 95 ? 3 : tick < 101 ? 2 : tick < 107 ? 1 : 0, count);
            }
            Assert.AreEqual(60, MarchTrail.Frame(360));
        }

        [Test]
        public void MountedFormationRendersTheMovingEffect()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires graphics device");
            var bank = UnityEditor.AssetDatabase.LoadAssetAtPath<San11TroopLibrary>(
                "Assets/Mods/Content/Assets/Troops/Catalog.asset");
            using var stage = new TroopStage(bank, TroopExample.All[9], false, false) { idleOnly = true };
            using var fx = new SchemeEffects();
            Assert.AreEqual(6f, fx.Duration(73));
            var unit = stage.attacker;
            unit.Moving = true;
            var camera = unit.transform.root.GetComponentInChildren<Camera>();
            var trail = new MarchTrail(1);
            var end = unit.transform.position;
            for (int tick = 0; tick <= 42; tick++)
                trail.Advance(tick, new Pose(end + Vector3.right * ((tick - 42) * 2.5f), unit.transform.rotation));
            var target = stage.Draw(.7f, 15, .53f);
            var old = RenderTexture.active;
            var frame = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            Color32[] Read()
            {
                RenderTexture.active = target;
                frame.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                return frame.GetPixels32();
            }
            try
            {
                var before = Read();
                fx.DrawMarch(trail, .7f, camera);
                fx.Flush(camera, 0);
                stage.Draw(.7f, 15, .53f);
                var after = Read();
                var output = IO.Directory.CreateDirectory(IO.Path.Combine(Application.dataPath, "../../Temp/SkillPresentation"));
                IO.File.WriteAllBytes(IO.Path.Combine(output.FullName, "March73.png"), frame.EncodeToPNG());
                int lit = 0;
                for (int i = 0; i < after.Length; i++)
                    if (after[i].r > before[i].r + 12) lit++;
                Assert.Greater(lit, 500);
            }
            finally
            {
                RenderTexture.active = old;
                UnityEngine.Object.DestroyImmediate(frame);
            }
        }

        [Test]
        public void VisibleStepsShareOneLoopAndInterruptionsReleaseIt()
        {
            var render = MapRender.Instance;
            var previous = render.mapCamera;
            var camera = new GameObject("March camera", typeof(Camera)).GetComponent<Camera>();
            var obj = new GameObject("March actor").AddComponent<MapObject>();
            var audio = AudioManager.Instance;
            bool wasReady = audio.IsInitialized;
            float volume = AudioListener.volume;
            try
            {
                audio.Init();
                var sources = (List<AudioSource>)typeof(AudioManager).GetField("_sfxSources", Hidden).GetValue(audio);
                camera.enabled = false;
                render.mapCamera = new MapCamera(render) { camera = camera };
                obj.editorShow = false;
                obj.visible = true;
                var body = (TroopRender)FormatterServices.GetUninitializedObject(typeof(TroopRender));
                body.MapObject = obj;
                var world = new Scenario { Map = new Core.Map { GridSize = 20 } };
                Cell At(ushort z) => new Cell(0, z) { Position = Vector3.forward * (20 * z), TerrainType = new TerrainType() };
                var a = At(0);
                var b = At(1);
                var c = At(2);
                var unit = new Troop { IsAlive = true, ignoreLandZOC = true, cell = a,
                    LandTroopType = new TroopType { kind = 2, moveSound = 62 } };
                typeof(Troop).GetProperty(nameof(Troop.Render)).SetValue(unit, body);
                var move = new TroopMoveEvent();
                var second = new TroopMoveEvent();
                second.Init(unit, b, c, true, null);
                move.Init(unit, a, b, false, null);
                var prior = move;
                second.Follow(ref prior);
                move.Enter(world);
                Assert.False(move.Update(world, .08f));
                var loop = sources.Single(s => s.loop);
                Assert.AreEqual(10657, loop.clip.samples);
                Assert.AreEqual(22050, loop.clip.frequency);
                body.SetPosition(b.Position);
                move.IsDone = true;
                move.Exit(world);
                second.Enter(world);
                Assert.False(second.Update(world, .03f));
                Assert.AreSame(loop, sources.Single(s => s.loop));
                second.Exit(world);
                Assert.False(sources.Any(s => s.loop));

                var playback = new TroopMarchEffects();
                playback.Sample(body, true, .12f, 1);
                Assert.AreEqual(1, sources.Count(s => s.loop));
                obj.fogHidden = true;
                playback.Sample(body, true, .15f, 1);
                Assert.False(sources.Any(s => s.loop));
                obj.fogHidden = false;
                playback.Sample(body, true, .2f, 1);
                SchemeEffects.ReleaseMap();
                Assert.False(sources.Any(s => s.loop));
            }
            finally
            {
                SchemeEffects.ReleaseMap();
                if (!wasReady) audio.Shutdown();
                AudioListener.volume = volume;
                render.mapCamera = previous;
                UnityEngine.Object.DestroyImmediate(obj.gameObject);
                UnityEngine.Object.DestroyImmediate(camera.gameObject);
            }
        }
    }
}
