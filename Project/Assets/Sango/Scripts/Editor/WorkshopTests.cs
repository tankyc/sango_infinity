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
        string addedContent;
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
            var content = IO.Path.GetFullPath(IO.Path.Combine(dir, "../.."));
            addedContent = Sango.Path.AddSearchPath(content) ? content : null;
            common.Load(IO.Path.Combine(dir, "TroopTypes.json"));
            common.Load(IO.Path.Combine(dir, "Skills.json"));
        }

        [TearDown]
        public void TearDown()
        {
            if (editor) editor.Close();
            if (addedContent != null) Sango.Path.RemoveSearchPath(addedContent);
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
            Assert.AreEqual(draft.score.cues.Count, timeline.workshop.cues.Count);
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
            Assert.AreEqual(0, hits, "Hit is a presentation cue, not a combat callback");
            run.ProcessEvents(source, cell, 2.5f, () => hits++);
            run.Init(timeline, null);
            run.ProcessEvents(source, cell, 1.5f, () => hits++);
            Assert.AreEqual(1, hits);
            run.ProcessEvents(source, cell, 3, () => hits++);
            run.Reset();
            Assert.AreEqual(2, hits);
            timeline.events.Add(new SkillTimelineEvent_ExecuteDamage { time = .4f });
            timeline.Init(Newtonsoft.Json.Linq.JObject.Parse("{'duration':1.25}"));
            Assert.IsNull(timeline.workshop);
            Assert.AreEqual(1.25f, timeline.duration);
            Assert.IsEmpty(timeline.events);
        }

        [Test]
        public void SettlementWaitsForTheScoreAndSurvivesReentryAndSkip()
        {
            var score = new BattleScore { duration = 4 };
            score.cues.Add(new BattleCue { kind = CueKind.Sound, time = 4, sound = 67 });
            var timeline = new SkillTimeline { workshop = score };
            var caster = new Troop { cell = new Cell() };
            var target = new Cell();
            var run = new SkillTimelineInstance();
            run.Init(timeline, null);
            int count = 0;
            void Commit()
            {
                count++;
                run.ProcessEvents(caster, target, 4, () => count++);
                run.Skip(() => count++);
            }
            Assert.AreEqual(4, run.Duration);
            foreach (float t in new[] { 0, 0, 1.2f, 2.5f, 3.999f })
                Assert.IsFalse(run.ProcessEvents(caster, target, t, Commit));
            Assert.AreEqual(0, count);
            Assert.IsTrue(run.ProcessEvents(caster, target, 4f, Commit));
            Assert.IsTrue(run.ProcessEvents(caster, target, 5f, Commit));
            Assert.AreEqual(1, count);
            run.Reset();
            run.ProcessEvents(caster, target, 1f, Commit);
            run.Skip(Commit);
            run.Skip(Commit);
            Assert.IsTrue(run.ProcessEvents(caster, target, 5f, Commit));
            Assert.AreEqual(2, count);
            run.Reset();
        }

        [Test]
        public void TacticScriptsDeferAllCombatEventsAndResolveOnceEvenWithoutADamageCue()
        {
            var skill = new SkillInstance { skill = common.Skills.Get(3) };
            var run = new SkillTimelineInstance();
            int count = 0;
            foreach (var events in new[] { "[]", "[{'type':'ExecuteDamage'}, {'type':'ExecuteOffset'}, {'type':'ExecuteEffect'}, {'type':'ExecuteDamage'}]" })
            {
                var timeline = new SkillTimeline();
                timeline.Init(Newtonsoft.Json.Linq.JObject.Parse("{'duration':1,'events':" + events + "}"));
                run.Init(timeline, skill);
                int before = count;
                Assert.IsFalse(run.ProcessEvents(null, null, .5f, () => count++));
                Assert.AreEqual(before, count);
                Assert.IsTrue(run.ProcessEvents(null, null, 1, () => count++));
                Assert.IsTrue(run.ProcessEvents(null, null, 2, () => count++));
                Assert.AreEqual(before + 1, count);
            }
        }

        [Test]
        public void PreviewSeekIsSilentAndReplayIncludesBothBoundaries()
        {
            var score = new BattleScore();
            score.cues.Add(new BattleCue { kind = CueKind.Sound, time = 0, sound = 67 });
            score.cues.Add(new BattleCue { kind = CueKind.Sound, time = score.duration, sound = 52, originalSound = true });
            using var player = new BattlePerformance(score);
            var seen = new List<string>();
            void Step(float time) => player.Advance(time, () => seen.Add("hit"),
                c => seen.Add((c.originalSound ? "SE" : "") + c.sound));
            Step(0); Step(0); Step(1.2f); Step(1.5f); Step(3);
            CollectionAssert.AreEqual(new[] { "67", "82", "hit", "SE52" }, seen);
            seen.Clear();
            player.Seek(1.2f);
            Step(1.2f); Step(score.duration);
            CollectionAssert.AreEqual(new[] { "SE52" }, seen);
            player.Seek(0);
            Step(0);
            CollectionAssert.AreEqual(new[] { "SE52", "67" }, seen);
        }

        [Test]
        public void SavedPerformerRestoresEffectsSoundBankAndImpactText()
        {
            var media = new GameMedia();
            media.Load(Sango.Path.FindFileExact("Data/MediaData.json"));
            using var effects = new StageEffects();
            foreach (var original in common.Skills.objects.Values.Where(s => s.kind == 2).ToArray())
            {
                var draft = BattleSkill.From(original, 2);
                draft.Validate();
                var cues = draft.score.cues;
                Assert.IsTrue(cues.Any(c => c.kind == CueKind.Effect), original.Name);
                Assert.IsTrue(cues.Any(c => c.kind == CueKind.Sound), original.Name);
                foreach (var cue in cues)
                {
                    if (cue.kind == CueKind.Effect) Assert.NotNull(effects.Get(cue.effect), effects.Error);
                    if (cue.kind != CueKind.Sound) continue;
                    string path = cue.originalSound ? Sango.Core.San11.San11Sound.Resource(cue.sound) : media.MediaData[cue.sound].res;
                    Assert.IsTrue(IO.File.Exists(Sango.Path.FindFileExact(path)), $"{original.Name} · {path}");
                }
                if (original.Id == 9 || original.Id == 18)
                {
                    Assert.IsTrue(cues.Any(c => c.kind == CueKind.Effect && c.anchor == 2));
                    Assert.AreEqual(2, cues.Count(c => c.kind == CueKind.Sound && c.originalSound));
                }
                cues.Single(c => c.kind == CueKind.Hit).hitText = "击中";
                WorkshopData.Save(WorkshopData.SkillFile(draft.id), draft);
                var savedSkill = WorkshopData.Load<BattleSkill>(WorkshopData.SkillFile(draft.id));
                savedSkill.Apply(common);
                var loaded = BattleSkill.From(original, 2);
                Assert.AreEqual(JsonConvert.SerializeObject(draft.score), JsonConvert.SerializeObject(loaded.score));
            }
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

        static byte[] ColorSheet()
        {
            var t = new Texture2D(64, 64);
            try
            {
                t.SetPixels(0, 32, 32, 32, Enumerable.Repeat(Color.red, 1024).ToArray());
                t.SetPixels(32, 32, 32, 32, Enumerable.Repeat(Color.green, 1024).ToArray());
                t.SetPixels(0, 0, 64, 32, Enumerable.Repeat(Color.blue, 2048).ToArray());
                t.Apply();
                return t.EncodeToPNG();
            }
            finally { Obj.DestroyImmediate(t); }
        }

        [Test]
        public void AtlasGridValidatesBordersAndAppendsByFacing()
        {
            var grid = new AtlasGrid { columns = 3, rows = 2, marginX = 1, marginY = 2,
                gapX = 2, gapY = 4, byColumn = true, first = 2, count = 3 };
            var cells = grid.Slice(36, 48, 1);
            Assert.AreEqual(1, cells[0].x);
            Assert.AreEqual(26, cells[0].y);
            Assert.AreEqual(13, cells[1].x);
            Assert.AreEqual(2, cells[1].y);
            Assert.AreEqual(new Vector2Int(10, 20), cells[2].Size(36, 48));
            Assert.Throws<IO.InvalidDataException>(() => grid.Slice(37, 48, 1));
            Assert.Throws<IO.InvalidDataException>(() => grid.Slice(36, 48, 6));
            grid.count = int.MaxValue;
            Assert.Throws<IO.InvalidDataException>(() => grid.Slice(36, 48, 1));
            grid = new AtlasGrid { columns = 2, rows = 6, reverse = true };
            cells = grid.Slice(64, 192, 6);
            var m = new UnitDesign.Motion { directions = 6 };
            m.SetFrames(Enumerable.Repeat("atlas", 12).ToArray(), cells, false);
            m.SetFrames(Enumerable.Repeat("single", 6).ToArray(), null, true);
            for (int i = 0; i < 6; i++)
            {
                Assert.AreEqual(32, m.Region(3*i).x);
                Assert.AreEqual(32*i, m.Region(3*i).y);
                Assert.AreEqual(0, m.Region(3*i+1).x);
                Assert.IsTrue(m.Region(3*i+2).Whole);
                Assert.AreEqual("single", m.frames[3*i+2]);
            }
        }

        [Test]
        public void FourSlotDraftsAndRangedTimelinesUpgradeOnce()
        {
            var legacy = new UnitDesign { type = 5 };
            Array.Resize(ref legacy.motions, 4);
            legacy.motions[0].frames = new[] { Guid.NewGuid().ToString("N") };
            legacy.motions[2].frames = legacy.motions[0].frames;
            legacy.motions[2].animation = 7;
            var unit = JsonConvert.DeserializeObject<UnitDesign>(JsonConvert.SerializeObject(legacy));
            unit.Validate(5);
            Assert.AreEqual(5, unit.motions.Length);
            Assert.AreSame(unit.motions[2], unit.Playback(4));
            Assert.AreEqual(7, unit.motions[4].animation);
            var d = new BattleSkill { version = 1, id = 7, ranged = true };
            var skill = JsonConvert.DeserializeObject<BattleSkill>(JsonConvert.SerializeObject(d));
            skill.Validate();
            Assert.AreEqual(4, skill.score.cues[1].motion);
            Assert.AreEqual(3, skill.score.cues[3].motion);
            skill.score.cues[1].motion = 2;
            Assert.AreEqual(2, JsonConvert.DeserializeObject<BattleSkill>(JsonConvert.SerializeObject(skill)).score.cues[1].motion);
        }

        [Test]
        public void AtlasDialogRoundTripsSharedSourceAndRejectsBadAppend()
        {
            editor = BattleWorkshop.Show(false, common);
            string path = IO.Path.Combine(root, "sheet.png");
            byte[] data = ColorSheet();
            IO.File.WriteAllBytes(path, data);
            editor.ShowAtlas(path);
            var fields = editor.GetComponentsInChildren<InputField>();
            fields.First(f => f.name == "Input0").text = "3";
            Click("确认导入");
            Assert.IsEmpty(editor.Unit.motions[0].frames);
            fields.First(f => f.name == "Input0").text = "2";
            fields.First(f => f.name == "Input1").text = "2";
            Click("确认导入");
            Assert.AreEqual(4, editor.Unit.motions[0].frames.Length);
            Click("近战");
            editor.ImportAtlas(data, new AtlasGrid { columns = 2, rows = 2, count = 2 }, 1, 10, false);
            Click("远程");
            editor.ImportAtlas(data, new AtlasGrid { columns = 2, rows = 2, first = 3 }, 1, 15, false);
            Assert.Throws<IO.InvalidDataException>(() => editor.ImportAtlas(data, new AtlasGrid(), 1, 12, true));
            Assert.AreEqual(2, editor.Unit.motions[4].frames.Length);
            Click("保存");
            var saved = WorkshopData.Load<UnitDesign>(WorkshopData.UnitFile(editor.Unit.type));
            Assert.AreEqual(1, saved.motions.SelectMany(m => m.frames).Distinct().Count());
            Assert.AreEqual(0, saved.motions[2].Region(0).y);
            Assert.AreEqual(32, saved.motions[4].Region(0).y);
            Assert.AreEqual(15, saved.motions[4].fps);
            editor.Open(false, saved.type);
            Click("受击");
            editor.ImportAtlas(data, new AtlasGrid { columns = 2, rows = 2, first = 2, count = 1 }, 1, 12, false);
            Assert.AreEqual(saved.motions[0].frames[0], editor.Unit.motions[3].frames[0]);
            using var visual = new UnitVisual(saved);
            saved.motions[4].regions[0].x = 50;
            Assert.Throws<IO.InvalidDataException>(() => new UnitVisual(saved));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SequenceStepsDrawInOrderAndFrameEditsUndo(bool atlas)
        {
            editor = BattleWorkshop.Show(false, common);
            string f1 = IO.Path.Combine(root, "1.png"), f2 = IO.Path.Combine(root, "2.png");
            IO.File.WriteAllBytes(f1, Png(Color.red));
            IO.File.WriteAllBytes(f2, Png(Color.green));
            if (atlas) editor.ImportAtlas(ColorSheet(), new AtlasGrid { columns = 2, rows = 2, count = 2 }, 1, 12, false);
            else editor.Import(new[] { f2, f1 }, false, false, false);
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
            if (atlas) Assert.AreEqual(32, editor.Unit.motions[0].Region(0).x);
            Click("删除帧");
            Assert.AreEqual(1, editor.Unit.motions[0].frames.Length);
            Click("撤销");
            Assert.AreEqual(2, editor.Unit.motions[0].frames.Length);
            if (atlas) Assert.AreEqual(32, editor.Unit.motions[0].Region(0).x);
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
            string shellPath = Sango.Render.San11TroopLibrary.ResolveModel(type, true, out var template);
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/" + shellPath);
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            try
            {
                var go = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab, scene);
                var shell = go.GetComponent<Sango.Render.Model.TroopModel>();
                var troop = new Troop { Id = 3, LandTroopType = type };
                bool original = shell.troopsRender.enabled;
                var at = go.transform.position;
                shell.BindUnit(troop, template, type.Id);
                Assert.IsNull(shell.Unit, "The custom design must take precedence over the original template");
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
        public void WorkshopUsesMapResolverAndSupportsComparingDrafts()
        {
            editor = BattleWorkshop.Show(false, common);
            var type = common.TroopTypes.Get(editor.Unit.type);
            Sango.Render.San11TroopLibrary.ResolveModel(type, Sango.Render.San11TroopLibrary.Enabled, out var expected);
            Assert.NotNull(editor.MapActor);
            if (expected)
            {
                Assert.AreSame(expected.sheet, editor.MapActor.Unit.sheet);
                Assert.IsFalse(editor.MapActor.Unit.gameObject.activeInHierarchy);
            }
            string png = IO.Path.Combine(root, "idle.png");
            IO.File.WriteAllBytes(png, Png(Color.red));
            editor.Import(new[] { png }, false, false, false);
            Assert.IsNull(editor.MapActor);
            string frame = editor.Unit.motions[0].frames[0];
            Click("看游戏兵模");
            Assert.NotNull(editor.MapActor);
            Click("看自定义");
            Assert.AreEqual(frame, editor.Unit.motions[0].frames[0]);
            editor.Save();
            editor.Open(true, 3);
            Assert.NotNull(editor.MapActor);
            Assert.IsNull(editor.MapEnemy, "Defender should use the saved custom override");
            editor.Open(false, type.Id);
            Click("已启用");
            Assert.NotNull(editor.MapActor);
            editor.Save();
            editor.Open(true, 3);
            Assert.NotNull(editor.MapActor);
            Assert.NotNull(editor.MapEnemy, "Disabled override must revert to the map asset");
            IO.File.WriteAllText(WorkshopData.UnitFile(2), "{invalid");
            editor.Open(true, 3);
            Assert.NotNull(editor.MapActor);
            Assert.NotNull(editor.MapEnemy, "Invalid caster must not hide the defender");
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator WorkshopHitAndAttackSamples()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires a graphics device");
            var samples = new[] { (2,3), (5,3), (5,2), (5,4), (8,1), (9,1), (10,1), (11,1) };
            const int width = 352, height = 288;
            var camera = new GameObject("Action samples", typeof(Camera)).GetComponent<Camera>();
            var rt = new RenderTexture(width, height, 24);
            var image = new Texture2D(width * 4, height * 2, TextureFormat.RGB24, false);
            try
            {
                camera.enabled = false;
                camera.orthographic = true;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color32(20,39,44,255);
                camera.targetTexture = rt;
                camera.cullingMask = 1 << 30;
                for (int i = 0; i < samples.Length; i++)
                {
                    yield return null;
                    var (type, action) = samples[i];
                    using var preview = new MapTroopPreview(common.TroopTypes.Get(type), true);
                    var unit = preview.Unit;
                    if (unit.sheet) unit.SetStrength(.06f);
                    else unit.GetComponent<SkinnedMeshRenderer>().quality = SkinQuality.Bone2;
                    var angle = Quaternion.Euler(unit.sheet ? 18 : type == 11 ? 20 : 48, unit.sheet ? 60 : 24, 0);
                    camera.orthographicSize = unit.sheet ? 6 : type == 11 ? 7 : 9;
                    camera.transform.SetPositionAndRotation(Vector3.up * 2 - angle * Vector3.forward * 60, angle);
                    float t = action == 4 ? .7f : .45f;
                    preview.Draw(camera, 30, Vector3.zero, Quaternion.Euler(0,180,0), action, preview.Duration(action)*t, t, Color.white);
                    if (unit.sheet)
                    {
                        int native = action == 3 ? 5 : action == 4 ? 3 : 2;
                        Assert.AreEqual(native, unit.motion);
                        for (int face = 0; face < 6; face++)
                        {
                            var track = unit.sheet.tracks[native*6 + face];
                            var frame = unit.SoldierFrame(0, face, 0);
                            Assert.IsTrue(track.keys.Any(k => k.uv == frame.uv));
                        }
                    }
                    int x = i % 4 * width, y = i < 4 ? height : 0;
                    var previous = RenderTexture.active;
                    try
                    {
                        camera.Render();
                        RenderTexture.active = rt;
                        image.ReadPixels(new Rect(0,0,width,height), x, y, false);
                    }
                    finally { RenderTexture.active = previous; }
                    Assert.Greater(image.GetPixels(x,y,width,height).Count(c => c.r > .35f || c.g > .35f || c.b > .35f), 100);
                }
                image.Apply();
                IO.File.WriteAllBytes(IO.Path.Combine(Application.dataPath, "../Logs/WorkshopActions.png"), image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = null;
                Obj.DestroyImmediate(camera.gameObject);
                Obj.DestroyImmediate(rt);
                Obj.DestroyImmediate(image);
            }
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator MapPreviewsRenderBothCatalogAndStandardModels()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires a graphics device");
            var types = common.TroopTypes.objects.Values.OrderBy(t => t.Id).ToArray();
            Assert.GreaterOrEqual(types.Length, 26);
            const int w = 256, h = 192, columns = 6;
            var camera = new GameObject("Isolated troops", typeof(Camera)).GetComponent<Camera>();
            var rt = new RenderTexture(w, h, 24);
            var atlas = new Texture2D(columns * w, (types.Length + columns - 1) / columns * h, TextureFormat.RGB24, false);
            atlas.SetPixels(Enumerable.Repeat<Color>(new Color32(20,39,44,255), atlas.width * atlas.height).ToArray());
            var failures = new List<string>();
            try
            {
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = 12;
                camera.cullingMask = 1 << 30;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color32(20,39,44,255);
                var rot = Quaternion.Euler(32,25,0);
                camera.transform.SetPositionAndRotation(Vector3.up * 2.4f - rot * Vector3.forward * 72, rot);
                camera.targetTexture = rt;
                foreach (bool catalog in new[] { true, false })
                {
                    for (int i = 0; i < types.Length; i++)
                    {
                        yield return null; // Previous camera submissions expire at the frame boundary.
                        var type = types[i];
                        using var preview = new MapTroopPreview(type, catalog);
                        Sango.Render.San11TroopLibrary.ResolveModel(type, catalog, out var expected);
                        Assert.AreEqual(expected != null, preview.Unit != null, type.Name);
                        if (expected)
                        {
                            Assert.AreSame(expected.sheet, preview.Unit.sheet);
                            Assert.AreEqual(expected.troopType, preview.Unit.troopType);
                            Assert.IsFalse(preview.Unit.gameObject.activeInHierarchy);
                            Assert.AreEqual(preview.Unit.sheet ? 5 : 4, preview.Unit.StageMotion(3));
                            Assert.AreEqual(2, preview.Unit.StageMotion(2));
                            if (preview.Unit.troopType is 4 or 5) Assert.AreEqual(3, preview.Unit.StageMotion(4));
                        }
                        for (int action = 0; action < 5; action++) Assert.Greater(preview.Duration(action), 0);
                        preview.Draw(camera, 30, Vector3.zero, Quaternion.Euler(0,180,0), 0, .35f, .2f, Color.white);
                        var prev = RenderTexture.active;
                        int x = w * (i % columns), y = atlas.height - (i / columns + 1) * h;
                        try
                        {
                            camera.Render();
                            RenderTexture.active = rt;
                            atlas.ReadPixels(new Rect(0,0,w,h), x,y,false);
                        }
                        finally { RenderTexture.active = prev; }
                        var pixels = atlas.GetPixels(x,y,w,h);
                        int visible = pixels.Count(c => c.r > .35f || c.g > .35f || c.b > .35f);
                        if (visible < 80 || pixels.Count(c => c.r > .98f && c.g < .02f && c.b > .98f) > 20)
                            failures.Add($"{type.Id} {type.Name} catalog={catalog} visible={visible}");
                    }
                    var file = catalog ? "WorkshopCatalog.png" : "WorkshopStandard.png";
                    IO.File.WriteAllBytes(IO.Path.Combine(Application.dataPath, "../Logs", file), atlas.EncodeToPNG());
                }
                Assert.IsEmpty(failures, string.Join(", ", failures));
            }
            finally
            {
                camera.targetTexture = null;
                Obj.DestroyImmediate(camera.gameObject);
                Obj.DestroyImmediate(atlas);
                Obj.DestroyImmediate(rt);
            }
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
        public void SeparateQueuedCastsDoNotShareCursorsOrSettlement()
        {
            var caster = new Troop { cell = new Cell() };
            var skill = new SkillInstance { master = caster, skill = common.Skills.Get(3) };
            var cell = new Cell();
            foreach (bool authored in new[] { false, true })
            {
                skill.timeline = authored ? new SkillTimeline { workshop = new BattleScore { duration = 3 } } : null;
                int first = 0, second = 0;
                var a = new SkillTimelineInstance();
                var b = new SkillTimelineInstance();
                Assert.IsFalse(a.Play(skill, cell, 0, () => first++, false));
                Assert.IsFalse(b.Play(skill, cell, 0, () => second++, true));
                Assert.IsFalse(a.Play(skill, cell, 1.3f, () => first++, false));
                Assert.AreEqual(0, first);
                b.Skip(() => second++);
                Assert.AreEqual(1, second);
                Assert.IsTrue(a.Play(skill, cell, authored ? 3 : 2.5f, () => first++, false));
                a.Skip(() => first++);
                Assert.AreEqual(1, first);
                a.Reset();
                b.Reset();
            }
        }

        [Test]
        public void FullPreviewPlaysSavedCuesAndEndsWithASimulatedResult()
        {
            var draft = BattleSkill.From(common.Skills.Get(3), 2);
            draft.score.cues.Single(c => c.kind == CueKind.Hit).hitText = "测试命中";
            WorkshopData.Save(WorkshopData.SkillFile(3), draft);
            var original = common.Skills.Get(3).timelineData;
            editor = BattleWorkshop.Show(true, common);
            var draw = (Action)Delegate.CreateDelegate(typeof(Action), editor, "DrawStage");
            var seek = (Action<float>)Delegate.CreateDelegate(typeof(Action<float>), editor, "Seek");
            var sounds = new List<int>();
            typeof(BattleWorkshop).GetField("previewSound", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(editor, (Action<BattleCue>)(cue => sounds.Add(cue.sound)));
            string Label(string name) => editor.GetComponentsInChildren<Text>().Single(t => t.name == name).text;
            seek(2);
            Assert.IsEmpty(sounds);
            for (int n = 1; n <= 2; n++)
            {
                Click("完整预演");
                editor.AdvancePreview(1.28f);
                draw();
                Assert.AreEqual("测试命中", Label("Subtitle"));
                Assert.IsFalse(Label("Note").Contains("缺少"), Label("Note"));
                Assert.AreEqual(n, sounds.Count);
                Assert.AreEqual(67, sounds.Last());
                editor.AdvancePreview(2);
                draw();
                StringAssert.Contains("模拟结算", Label("Subtitle"));
                Assert.AreSame(original, common.Skills.Get(3).timelineData);
            }
        }

        [Test]
        public void ClosingMidPreviewReleasesTheDetachedCameraAndTexture()
        {
            editor = BattleWorkshop.Show(true, common);
            Click("完整预演");
            editor.AdvancePreview(.4f);
            var camera = editor.PreviewCamera;
            var texture = camera.targetTexture;
            Assert.IsTrue(camera && texture);
            Click("退出");
            Assert.IsFalse(camera);
            Assert.IsFalse(texture);
            Assert.IsFalse(editor);
        }

        [Test]
        public void AuthorCanSelectANativeSoundAndReopenIt()
        {
            editor = BattleWorkshop.Show(true, common);
            Click("＋音效");
            Click("原生 SE 库");
            Click("SE 000");
            Click("对齐命中");
            Click("保存");
            editor.Open(true, 3);
            var cues = editor.Skill.score.cues;
            var sound = cues.Single(c => c.kind == CueKind.Sound && c.originalSound);
            Assert.AreEqual(0, sound.sound);
            Assert.AreEqual(cues.Single(c => c.kind == CueKind.Hit).time, sound.time);
            Assert.IsFalse(WorkshopData.IsSound(87, true));
            Assert.IsFalse(WorkshopData.IsSound(10, false));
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

        [TestCase(true, false, false)]
        [TestCase(false, false, false)]
        [TestCase(false, true, false)]
        [TestCase(false, false, true)]
        public void WorkshopLayout(bool tactics, bool imported, bool atlas)
        {
            editor = BattleWorkshop.Show(tactics, common);
            if (imported)
            {
                var model = IO.Path.Combine(root, "sample.glb");
                IO.File.WriteAllBytes(model, Glb(skin: true));
                editor.Import(new[] { model }, true, false, false);
            }
            if (atlas)
            {
                string path = IO.Path.Combine(root, "atlas.png");
                IO.File.WriteAllBytes(path, ColorSheet());
                editor.ShowAtlas(path);
                foreach (var input in editor.GetComponentsInChildren<InputField>())
                    if (input.name is "Input0" or "Input1") input.text = "2";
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
                if (atlas) EditorMobileLayout.Fit((RectTransform)editor.transform.Find("Modal/Safe"),
                    ((RectTransform)canvas.transform).rect.size, size, new Rect(Vector2.zero, size), size);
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
                string file = atlas ? "WorkshopAtlas.png" : tactics ? "WorkshopSkill.png" : imported ? "WorkshopUnit.png" : "WorkshopMapUnit.png";
                IO.File.WriteAllBytes(IO.Path.Combine(Application.dataPath, "../Logs", file), tex.EncodeToPNG());
                if (tactics)
                {
                    var seek = (Action<float>)Delegate.CreateDelegate(typeof(Action<float>), editor, "Seek");
                    var draw = (Action)Delegate.CreateDelegate(typeof(Action), editor, "DrawStage");
                    seek(1.27f);
                    draw();
                    editor.PreviewCamera.Render();
                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, 1280, 768), 0, 0);
                    tex.Apply();
                    IO.File.WriteAllBytes(IO.Path.Combine(Application.dataPath, "../Logs/WorkshopImpact.png"), tex.EncodeToPNG());
                }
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
