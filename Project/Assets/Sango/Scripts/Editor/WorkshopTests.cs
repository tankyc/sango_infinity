using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using NUnit.Framework;
using Sango.Core;
using Sango.UI;
using Sango.Workshop;
using UnityEngine;
using UnityEngine.UI;
using IO = System.IO;
using Obj = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class WorkshopTests
    {
        BattleWorkshop editor;
        string root, old;
        ScenarioCommonData common;
        static readonly PropertyInfo Custom = typeof(Sango.Path).GetProperty(nameof(Sango.Path.CustomEditRootPath));

        [SetUp]
        public void Setup()
        {
            old = Sango.Path.CustomEditRootPath;
            root = IO.Path.Combine(Application.temporaryCachePath, "Battle-" + Guid.NewGuid().ToString("N"));
            IO.Directory.CreateDirectory(root);
            Custom.SetValue(null, root);
            common = new ScenarioCommonData();
            string dir = IO.Path.GetFullPath(IO.Path.Combine(Application.dataPath, "../../Build/Content/Data/Common"));
            common.Load(IO.Path.Combine(dir, "TroopTypes.json"));
            common.Load(IO.Path.Combine(dir, "Skills.json"));
        }

        [TearDown]
        public void TearDown()
        {
            if (editor) Obj.DestroyImmediate(editor.gameObject);
            Custom.SetValue(null, old);
            if (IO.Directory.Exists(root)) IO.Directory.Delete(root, true);
        }

        static byte[] Png(Color color, int size = 32)
        {
            var t = new Texture2D(size, size);
            try
            {
                t.SetPixels(Enumerable.Repeat(color, size * size).ToArray());
                t.Apply();
                return t.EncodeToPNG();
            }
            finally { Obj.DestroyImmediate(t); }
        }

        static byte[] Glb(bool corrupt = false, bool skin = false, bool normalizedJoints = false)
        {
            var image = Png(Color.green);
            int bytes = 92 + image.Length + (skin ? 60 : 0);
            int padded = (bytes + 3) & ~3;
            string json = @"{
                'asset':{'version':'2.0'}, 'scene':0, 'scenes':[{'nodes':[0]}],
                'nodes':[{'mesh':0}], 'meshes':[{'primitives':[{'attributes':{'POSITION':0,'TEXCOORD_0':1},'material':0}]}],
                'materials':[{'pbrMetallicRoughness':{'baseColorTexture':{'index':0}}}],
                'textures':[{'source':0}],'images':[{'mimeType':'image/png','bufferView':4}],
                'buffers':[{'byteLength':SIZE}],
                'bufferViews':[{'buffer':0,'byteLength':36},{'buffer':0,'byteOffset':36,'byteLength':24},
                    {'buffer':0,'byteOffset':60,'byteLength':8},{'buffer':0,'byteOffset':68,'byteLength':24},
                    {'buffer':0,'byteOffset':92,'byteLength':PNG}],
                'accessors':[{'bufferView':0,'componentType':5126,'count':3,'type':'VEC3'},
                    {'bufferView':1,'componentType':5126,'count':3,'type':'VEC2'},
                    {'bufferView':2,'componentType':5126,'count':2,'type':'SCALAR'},
                    {'bufferView':3,'componentType':5126,'count':2,'type':'VEC3'}],
                'animations':[{'name':'March','channels':[{'sampler':0,'target':{'node':0,'path':'translation'}}],
                    'samplers':[{'input':2,'output':3}]}]}".Replace("'", "\"").Replace("SIZE", bytes.ToString()).Replace("PNG", image.Length.ToString());
            if (skin)
            {
                var doc = Newtonsoft.Json.Linq.JObject.Parse(json);
                doc["nodes"][0]["skin"] = 0;
                doc["skins"] = Newtonsoft.Json.Linq.JArray.Parse("[{'joints':[0]}]");
                var attrib = doc["meshes"][0]["primitives"][0]["attributes"];
                attrib["JOINTS_0"] = 4;
                attrib["WEIGHTS_0"] = 5;
                doc["bufferViews"][4]["byteOffset"] = 152;
                ((Newtonsoft.Json.Linq.JArray)doc["bufferViews"]).Add(Newtonsoft.Json.Linq.JObject.Parse("{'buffer':0,'byteOffset':92,'byteLength':12}"));
                ((Newtonsoft.Json.Linq.JArray)doc["bufferViews"]).Add(Newtonsoft.Json.Linq.JObject.Parse("{'buffer':0,'byteOffset':104,'byteLength':48}"));
                ((Newtonsoft.Json.Linq.JArray)doc["accessors"]).Add(Newtonsoft.Json.Linq.JObject.Parse("{'bufferView':5,'componentType':5121,'count':3,'type':'VEC4'}"));
                ((Newtonsoft.Json.Linq.JArray)doc["accessors"]).Add(Newtonsoft.Json.Linq.JObject.Parse("{'bufferView':6,'componentType':5126,'count':3,'type':'VEC4'}"));
                if (normalizedJoints) doc["accessors"][4]["normalized"] = true;
                json = doc.ToString(Formatting.None);
            }
            if (corrupt) json = json.Replace("byteOffset\":36", "byteOffset\":99999999");
            while (json.Length % 4 != 0) json += " ";
            using var memory = new IO.MemoryStream();
            using var writer = new IO.BinaryWriter(memory);
            writer.Write(0x46546C67);
            writer.Write(2);
            writer.Write(28 + json.Length + padded);
            writer.Write(json.Length);
            writer.Write(0x4E4F534A);
            writer.Write(Encoding.UTF8.GetBytes(json));
            writer.Write(padded);
            writer.Write(0x004E4942);
            foreach (float f in new float[] { -1,0,0, 1,0,0, 0,2,0, 0,0, 1,0, .5f,1, 0,1, 0,0,0, 1,0,0 }) writer.Write(f);
            if (skin)
            {
                writer.Write(new byte[12]);
                for (int i = 0; i < 12; i++) writer.Write(i % 4 == 0 ? 1f : 0f);
            }
            writer.Write(image);
            writer.Write(new byte[padded - bytes]);
            return memory.ToArray();
        }

        [Test]
        public void GlbEmbeddedExternalAndSeek()
        {
            var key = Guid.NewGuid().ToString("N");
            var tex = Guid.NewGuid().ToString("N");
            var d = new UnitDesign { type = 1, mesh = true, model = key };
            d.motions[0].animation = 0;
            var bytes = new Dictionary<string, byte[]> { [key] = Glb(), [tex] = Png(Color.blue, 16) };
            foreach (string texture in new[] { null, tex })
            {
                d.texture = texture;
                using var visual = new UnitVisual(d, bytes);
                Assert.AreEqual(3, visual.Model.Vertices);
                Assert.AreEqual("March", visual.Model.Names.Single());
                var block = new MaterialPropertyBlock();
                var poses = new List<Matrix4x4>();
                foreach (float time in new[] { 0, .5f, 0 })
                    visual.Model.Draw(d.motions[0], time, block, (m, pose) => poses.Add(pose));
                Assert.AreNotEqual(poses[0], poses[1]);
                Assert.AreEqual(poses[0], poses[2]);
                Assert.AreEqual(texture == null ? 32 : 16, block.GetTexture("_MainTex").width);
            }
            bytes[key] = Glb(skin: true);
            using (var skinned = new UnitVisual(d, bytes))
            {
                var block = new MaterialPropertyBlock();
                skinned.Model.Draw(d.motions[0], .25f, block, (m, pose) => { });
                Assert.AreEqual(.25f, block.GetMatrixArray("_Bones")[0].m03, .001f);
                skinned.Model.Draw(d.motions[0], 0, block, (m, pose) => { });
                Assert.AreEqual(0, block.GetMatrixArray("_Bones")[0].m03, .001f);
            }
            bytes[key] = Glb(true);
            Assert.Throws<IO.InvalidDataException>(() => new UnitVisual(d, bytes));
            bytes[key] = Glb(skin: true, normalizedJoints: true);
            Assert.Throws<IO.InvalidDataException>(() => new UnitVisual(d, bytes));
            bytes[key] = new byte[12];
            Assert.Throws<IO.InvalidDataException>(() => new UnitVisual(d, bytes));
        }

        [Test]
        public void RejectInvalidLayoutsAndBounds()
        {
            var d = new UnitDesign { type = 3 };
            Assert.Throws<IO.InvalidDataException>(() => d.Validate(3));
            d.motions[0].frames = new[] { "../outside" };
            Assert.Throws<IO.InvalidDataException>(() => d.Validate(3));
            d.motions[0].frames = new[] { Guid.NewGuid().ToString("N") };
            d.spacing = 12;
            Assert.Throws<IO.InvalidDataException>(() => d.Validate(3));
            d.spacing = 3;
            d.height = float.NaN;
            Assert.Throws<IO.InvalidDataException>(() => d.Validate(3));
            d.height = 4;
            d.motions[0].directions = 6;
            Assert.Throws<IO.InvalidDataException>(() => d.Validate(3));
            d.motions[0].frames = Enumerable.Repeat(d.motions[0].frames[0], 12).ToArray();
            d.motions[0].loop = false;
            d.Validate(3);
            Assert.AreEqual(3, d.motions[0].Index(100, 60));
            Assert.AreEqual(10, d.motions[0].Index(0, -60));
            Assert.Throws<IO.InvalidDataException>(() => UnitVisual.ImageSize(new byte[32]));
        }

        [Test]
        public void SavedScoreBindsOnceAndCrossingHitUsesOnlyQueue()
        {
            var draft = new BattleSkill { id = 1005, troop = 2, created = true, name = "冲锋" };
            draft.score.cues.Add(new BattleCue { kind = CueKind.Effect, time = .1f, effect = 2049 });
            WorkshopData.Save(WorkshopData.SkillFile(1005), draft);
            WorkshopData.Apply(common);
            WorkshopData.Apply(common);
            Assert.AreEqual(1, common.TroopTypes.Get(2).skills.Count(n => n == 1005));
            var timeline = new SkillTimeline();
            timeline.Init(common.Skills.Get(1005).timelineData);
            Assert.AreEqual(7, timeline.workshop.cues.Count);
            Assert.AreEqual(2.5f, timeline.duration);
            int hits = 0, sounds = 0;
            using var p = new BattlePerformance(timeline.workshop);
            foreach (float t in new[] { 0f, .5f, .5f, 2.5f, 3f })
                p.Advance(t, () => hits++, id => sounds++);
            Assert.AreEqual(1, hits);
            Assert.AreEqual(1, sounds);
            var oldTimeline = new SkillTimeline();
            oldTimeline.events.Add(new SkillTimelineEvent_ExecuteDamage { time = .4f });
            var run = new SkillTimelineInstance();
            run.Init(oldTimeline, null);
            run.ProcessEvents(null, null, 1, () => hits++);
            Assert.AreEqual(2, hits);
        }

        [Test]
        public void ExistingSkillPreservesRulesAndValidatesTracks()
        {
            var original = common.Skills.Get(3);
            var offset = original.offsetAction;
            var edit = BattleSkill.From(original, 2);
            edit.energy = 28;
            edit.Apply(common);
            Assert.AreEqual(28, original.costEnergy);
            Assert.AreSame(offset, original.offsetAction);
            edit.ranges = new[] { -1, 2 };
            Assert.Throws<IO.InvalidDataException>(edit.Validate);
            var score = edit.score;
            score.cues.Add(new BattleCue { kind = CueKind.Hit });
            Assert.Throws<IO.InvalidDataException>(score.Validate);
            score.cues.Last().kind = CueKind.Caster;
            Assert.Throws<IO.InvalidDataException>(score.Validate);
            score.cues.Last().kind = CueKind.Effect;
            score.cues.Last().time = score.duration;
            Assert.Throws<IO.InvalidDataException>(score.Validate);
            score.cues.Last().time = 0;
            score.cues.Last().effect = 1919;
            Assert.Throws<IO.InvalidDataException>(score.Validate);
        }

        [Test]
        public void SceneResetCancelsPendingHitAndNextCastCanReplay()
        {
            var timeline = new SkillTimeline { workshop = new BattleScore() };
            var run = new SkillTimelineInstance();
            var source = new Troop { cell = new Cell() };
            var target = new Cell { Position = Vector3.right * 20 };
            int hits = 0;
            run.Init(timeline, null);
            Assert.IsFalse(run.ProcessEvents(source, target, 0, () => hits++));
            BattlePerformance.CancelAll();
            run.ProcessEvents(source, target, 3f, () => hits++);
            Assert.AreEqual(0, hits);
            run.Reset();
            Assert.IsTrue(run.ProcessEvents(source, target, 3f, () => hits++));
            Assert.AreEqual(1, hits);
            run.Reset();
        }

        [Test]
        public void HitMayCancelRemainingEventsInSameTick()
        {
            var score = new BattleScore();
            score.cues.Single(c => c.kind == CueKind.Sound).time = 1.5f;
            using var play = new BattlePerformance(score);
            int hits = 0, sounds = 0;
            play.Advance(3, () => { hits++; play.Dispose(); }, _ => sounds++);
            play.Advance(4, () => hits++, _ => sounds++);
            Assert.AreEqual(1, hits);
            Assert.AreEqual(0, sounds);
        }

        [Test]
        public void ReusedTimelineClearsOldCastAndLegacyEvents()
        {
            var timeline = new SkillTimeline { workshop = new BattleScore() };
            var run = new SkillTimelineInstance();
            var source = new Troop { cell = new Cell() };
            var cell = new Cell();
            int hits = 0;
            run.Init(timeline, null);
            run.ProcessEvents(source, cell, 1.5f, () => hits++);
            run.Init(timeline, null);
            run.ProcessEvents(source, cell, 1.5f, () => hits++);
            run.Reset();
            Assert.AreEqual(2, hits);
            timeline.events.Add(new SkillTimelineEvent_ExecuteDamage { time = .4f });
            timeline.Init(Newtonsoft.Json.Linq.JObject.Parse("{'duration':1.25}"));
            Assert.IsNull(timeline.workshop);
            Assert.AreEqual(1.25f, timeline.duration);
            Assert.IsEmpty(timeline.events);
        }

        [Test]
        public void FailedSaveOnlyRollsBackNewFilesAndCanRetry()
        {
            var first = Guid.NewGuid().ToString("N");
            var second = Guid.NewGuid().ToString("N");
            var third = Guid.NewGuid().ToString("N");
            var d = new UnitDesign { type = 1 };
            var png = Png(Color.red);
            var pending = new Dictionary<string, byte[]> { [second] = png };
            WorkshopData.Write(WorkshopData.Asset(first), png);
            d.motions[0].frames = new[] { first, second, third };
            Assert.Throws<IO.InvalidDataException>(() => d.Save(pending));
            Assert.IsFalse(IO.File.Exists(WorkshopData.Asset(second)));
            pending.Add(third, png);
            // Force the final JSON rename to fail after all new assets have been written.
            string path = WorkshopData.UnitFile(1);
            IO.Directory.CreateDirectory(path);
            Assert.Catch<IO.IOException>(() => d.Save(pending));
            CollectionAssert.AreEqual(png, IO.File.ReadAllBytes(WorkshopData.Asset(first)));
            Assert.IsFalse(IO.File.Exists(WorkshopData.Asset(second)));
            Assert.IsFalse(IO.File.Exists(WorkshopData.Asset(third)));
            Assert.IsEmpty(IO.Directory.GetFiles(WorkshopData.Root, "*.tmp", IO.SearchOption.AllDirectories));
            Assert.AreEqual(2, pending.Count);
            IO.Directory.Delete(path);
            d.Save(pending);
            Assert.IsEmpty(pending);
            using var saved = UnitVisual.Acquire(1);
            Assert.NotNull(saved);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BrokenDraftDoesNotBlockEditorAndOriginalIsBackedUp(bool tactics)
        {
            string path = tactics ? WorkshopData.SkillFile(3) : WorkshopData.UnitFile(1);
            var bytes = Encoding.UTF8.GetBytes(tactics ? "{broken" : "{\"type\":1,\"motions\":null}");
            WorkshopData.Write(path, bytes);
            editor = BattleWorkshop.Show(tactics, common);
            if (tactics) Assert.AreEqual(3, editor.Skill.id);
            else
            {
                Assert.AreEqual(1, editor.Unit.type);
                var file = IO.Path.Combine(root, "idle.png");
                IO.File.WriteAllBytes(file, Png(Color.green));
                editor.Import(new[] { file }, false, false, false);
            }
            CollectionAssert.AreEqual(bytes, IO.File.ReadAllBytes(path));
            Assert.IsEmpty(IO.Directory.GetFiles(WorkshopData.Root, "*.bak"));
            editor.Save();
            editor.Save();
            var bak = IO.Directory.GetFiles(WorkshopData.Root, "*.bak").Single();
            CollectionAssert.AreEqual(bytes, IO.File.ReadAllBytes(bak));
            if (tactics) WorkshopData.Load<BattleSkill>(path).Validate();
            else WorkshopData.Load<UnitDesign>(path).Validate(1);
        }

        [Test]
        public void OneSoldierClampsColumnCountAndUndoRestoresFormation()
        {
            editor = BattleWorkshop.Show(false, common);
            Click("阵形");
            Click("9");
            editor.GetComponentInChildren<InputField>().text = "1";
            Click("确定");
            Assert.AreEqual(1, editor.Unit.count);
            Assert.AreEqual(1, editor.Unit.columns);
            Click("撤销");
            Assert.AreEqual(9, editor.Unit.count);
            Assert.AreEqual(3, editor.Unit.columns);
        }

        [Test]
        public void ExactFrameSelectionMatchesEverySupportedRate()
        {
            var motion = new UnitDesign.Motion { frames = new string[512] };
            for (int fps = 1; fps <= 60; ++fps)
            {
                motion.fps = fps;
                for (int i = 0; i < motion.frames.Length; ++i)
                    Assert.AreEqual(i, motion.Index((float)i / fps, 0));
            }
        }

        [Test]
        public void ProjectMenuCreatesBothEntriesExactlyOnce()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/Assets/UI/Prefab/window_start_project.prefab");
            var menu = Obj.Instantiate(prefab);
            try
            {
                var start = menu.GetComponent<UIStartProject>();
                typeof(UIStartProject).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(start, null);
                foreach (var name in new[] { "unitEditor", "tacticEditor" })
                {
                    var button = menu.GetComponentsInChildren<Button>(true).Single(b => b.name == name);
                    Assert.AreEqual(0, button.onClick.GetPersistentEventCount());
                    Assert.AreEqual(name == "unitEditor" ? "兵模编辑器" : "战法编辑器", button.GetComponentInChildren<Text>(true).text);
                }
            }
            finally { Obj.DestroyImmediate(menu); }
        }

        [Test]
        public void ImageImportIsTransactionalAndPortable()
        {
            editor = BattleWorkshop.Show(false, common);
            var a = IO.Path.Combine(root, "步10.png");
            var b = IO.Path.Combine(root, "步2.png");
            IO.File.WriteAllBytes(a, Png(Color.red));
            IO.File.WriteAllBytes(b, Png(Color.yellow));
            editor.Import(new[] { a, b }, false, false, false);
            var keys = editor.Unit.motions[0].frames;
            editor.Save();
            CollectionAssert.AreEqual(IO.File.ReadAllBytes(b), IO.File.ReadAllBytes(WorkshopData.Asset(keys[0])));
            IO.File.WriteAllBytes(b, Png(Color.white, 64));
            Assert.Throws<IO.InvalidDataException>(() => editor.Import(new[] { a, b }, false, false, false));
            CollectionAssert.AreEqual(keys, editor.Unit.motions[0].frames);
            IO.File.Delete(a);
            IO.File.Delete(b);
            using var first = UnitVisual.Acquire(editor.Unit.type);
            using var second = UnitVisual.Acquire(editor.Unit.type);
            Assert.NotNull(first);
            Assert.AreSame(first, second);
            Assert.AreEqual(32, first.Texture(keys[0]).width);
        }

        [Test]
        public void SequenceStepsDrawInOrderAndFrameEditsUndo()
        {
            editor = BattleWorkshop.Show(false, common);
            string f1 = IO.Path.Combine(root, "1.png"), f2 = IO.Path.Combine(root, "2.png");
            IO.File.WriteAllBytes(f1, Png(Color.red));
            IO.File.WriteAllBytes(f2, Png(Color.green));
            editor.Import(new[] { f2, f1 }, false, false, false);
            string first = editor.Unit.motions[0].frames[0];
            Click("归零");
            Click("下帧");
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                var stage = editor.PreviewCamera;
                var oldTarget = RenderTexture.active;
                var pixels = new Texture2D(stage.targetTexture.width, stage.targetTexture.height, TextureFormat.RGBA32, false);
                try
                {
                    Canvas.ForceUpdateCanvases();
                    typeof(BattleWorkshop).GetMethod("DrawStage", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(editor, null);
                    stage.Render();
                    RenderTexture.active = stage.targetTexture;
                    pixels.ReadPixels(new Rect(0, 0, pixels.width, pixels.height), 0, 0);
                    pixels.Apply();
                    var colors = pixels.GetPixels32();
                    Assert.Greater(colors.Count(c => c.g > 205 && c.r < 40), 500, "未显示第二张绿色帧");
                    Assert.AreEqual(0, colors.Count(c => c.r > 205 && c.g < 40), "仍在显示第一张红色帧");
                }
                finally { RenderTexture.active = oldTarget; Obj.DestroyImmediate(pixels); }
            }
            Click("左移");
            Assert.AreEqual(first, editor.Unit.motions[0].frames[1]);
            Click("删除帧");
            Assert.AreEqual(1, editor.Unit.motions[0].frames.Length);
            Click("撤销");
            Assert.AreEqual(2, editor.Unit.motions[0].frames.Length);
        }

        void Click(string name) => editor.GetComponentsInChildren<Button>().First(b => b.name == name).onClick.Invoke();

        [Test]
        public void CustomEffectAndPooledShellRelease()
        {
            var bank = new Sango.Core.San11.EffectLibrary();
            string key = Guid.NewGuid().ToString("N");
            var doc = new Sango.Core.San11.EffectDesign { key = 2025 };
            doc.layers.Add(new Sango.Core.San11.EffectDesign.Layer { png = key, fullImage = true, life = .75f });
            bank.Save(doc, 0, new Dictionary<string, byte[]> { [key] = Png(Color.cyan) });
            using var fx = new StageEffects();
            Assert.AreEqual(.75f, fx.Get(2025).Design.Duration);
            var type = common.TroopTypes.Get(1);
            var d = new UnitDesign { type = type.Id, effect = 2025 };
            d.motions[0].frames = new[] { key };
            d.Save(new Dictionary<string, byte[]> { [key] = Png(Color.cyan) });
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/" + type.model);
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            try
            {
                var go = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab, scene);
                var shell = go.GetComponent<Sango.Render.Model.TroopModel>();
                var troop = new Troop { Id = 3, LandTroopType = type };
                bool original = shell.troopsRender.enabled;
                var at = go.transform.position;
                shell.BindUnit(troop, null, type.Id);
                Assert.IsFalse(shell.troopsRender.enabled);
                shell.Pose(2, .4f, .5f, Vector3.forward * 4);
                Assert.AreEqual(at, go.transform.position);
                shell.BindUnit(troop, null);
                Assert.AreEqual(original, shell.troopsRender.enabled);
                shell.Pose(0, .5f, .5f, Vector3.forward * 3);
                Assert.AreEqual(Vector3.forward * 3, shell.troopsRender.StageOffset);
                shell.ClearPose();
                Assert.AreEqual(Vector3.zero, shell.troopsRender.StageOffset);
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene); }
        }

        [Test]
        public void CueDragThenResizeChangesAbsoluteTime()
        {
            editor = BattleWorkshop.Show(true, common);
            var events = new GameObject("input", typeof(UnityEngine.EventSystems.EventSystem));
            try
            {
                void Drag(float x, float distance)
                {
                    Canvas.ForceUpdateCanvases();
                    var gesture = editor.GetComponentsInChildren<UiDesignPointer>().First(p => p.name == "Caster");
                    var rect = (RectTransform)gesture.transform;
                    var e = new UnityEngine.EventSystems.PointerEventData(events.GetComponent<UnityEngine.EventSystems.EventSystem>());
                    var start = new Vector3(rect.rect.width * x, -10, 0);
                    e.position = rect.TransformPoint(start);
                    gesture.OnPointerDown(e);
                    gesture.OnBeginDrag(e);
                    e.position = rect.TransformPoint(start + Vector3.right * distance);
                    gesture.OnDrag(e);
                    gesture.OnEndDrag(e);
                }
                Drag(.3f, 30);
                var cue = editor.Skill.score.cues.Single(c => c.kind == CueKind.Caster);
                Assert.AreEqual(.35f, cue.time, .011f);
                Drag(.999f, -60);
                Assert.AreEqual(1.6f, cue.length, .011f);
                Click("撤销");
                Assert.AreEqual(1.8f, editor.Skill.score.cues.Single(c => c.kind == CueKind.Caster).length, .001f);
            }
            finally { Obj.DestroyImmediate(events); }
        }

        [Test]
        public void TimelineControlsRoundTrip()
        {
            editor = BattleWorkshop.Show(true, common);
            int count = editor.Skill.score.cues.Count;
            Click("＋特效");
            Assert.AreEqual(count + 1, editor.Skill.score.cues.Count);
            Click("撤销");
            Assert.AreEqual(count, editor.Skill.score.cues.Count);
            Click("重做");
            Assert.AreEqual(count + 1, editor.Skill.score.cues.Count);
            Click("删除片段");
            Click("保存");
            Assert.IsTrue(IO.File.Exists(WorkshopData.SkillFile(3)));
            Click("新建");
            Assert.IsTrue(editor.Skill.created);
            Click("保存");
            WorkshopData.Apply(common);
            Assert.NotNull(common.Skills.Get(editor.Skill.id));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void WorkshopLayout(bool tactics)
        {
            editor = BattleWorkshop.Show(tactics, common);
            if (!tactics)
            {
                var model = IO.Path.Combine(root, "sample.glb");
                IO.File.WriteAllBytes(model, Glb(skin: true));
                editor.Import(new[] { model }, true, false, false);
            }
            Canvas.ForceUpdateCanvases();
            var camera = new GameObject("capture", typeof(Camera)).GetComponent<Camera>();
            var rt = new RenderTexture(1280, 768, 24);
            var prev = RenderTexture.active;
            var tex = new Texture2D(1280, 768);
            try
            {
                camera.enabled = false;
                camera.orthographic = true;
                camera.cullingMask = 1 << 5;
                camera.targetTexture = rt;
                var canvas = editor.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                Canvas.ForceUpdateCanvases();
                var safe = (RectTransform)editor.transform.Find("Safe");
                var size = new Vector2(1280, 768);
                EditorMobileLayout.Fit(safe, ((RectTransform)canvas.transform).rect.size, size, new Rect(Vector2.zero, size), size);
                Canvas.ForceUpdateCanvases();
                var corners = new Vector3[4];
                foreach (var button in editor.GetComponentsInChildren<Button>())
                {
                    ((RectTransform)button.transform).GetWorldCorners(corners);
                    var lo = camera.WorldToScreenPoint(corners[0]);
                    var hi = camera.WorldToScreenPoint(corners[2]);
                    Assert.IsTrue(lo.x >= -1 && lo.y >= -1 && hi.x <= 1281 && hi.y <= 769, button.name);
                }
                typeof(BattleWorkshop).GetMethod("DrawStage", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(editor, null);
                editor.PreviewCamera.Render();
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 1280, 768), 0, 0);
                tex.Apply();
                IO.File.WriteAllBytes(IO.Path.Combine(Application.dataPath, tactics ? "../Logs/WorkshopSkill.png" : "../Logs/WorkshopUnit.png"), tex.EncodeToPNG());
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    Assert.Less(tex.GetPixel(8, 8).r, .18f);
                    int centerY = 768 - 82 - (tactics ? 121 : 216);
                    Assert.Greater(tex.GetPixels(110, centerY - 65, 680, 130).Count(c => c.g > .47f), 120, "No actors drawn");
                }
            }
            finally
            {
                RenderTexture.active = prev;
                camera.targetTexture = null;
                Obj.DestroyImmediate(camera.gameObject);
                Obj.DestroyImmediate(rt);
                Obj.DestroyImmediate(tex);
            }
        }
    }
}
