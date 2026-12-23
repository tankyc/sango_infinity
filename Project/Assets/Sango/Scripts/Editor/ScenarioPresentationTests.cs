using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.Event;
using Sango.Core.San11;
using Sango.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.Tests.EditMode
{
    public sealed class ScenarioPresentationTests
    {
        Dictionary<int, EventDefinition> scripts;

        [OneTimeSetUp]
        public void Load()
        {
            if (string.IsNullOrEmpty(Sango.Path.ContentRootPath)) Sango.Path.Init();
            EventConditionFactory.InitAll();
            EventEffectBase.InitAll();
            scripts = System.IO.Directory.GetFiles(Sango.Path.ContentRootPath + "/Data/ScenarioEvent", "*.json")
                .SelectMany(f => JsonConvert.DeserializeObject<EventDefinition[]>(File.ReadAllText(f)))
                .ToDictionary(d => d.Id);
        }

        [Test]
        public void ShippedScriptsHaveResolvedSlotsLabelsEffectsAndAudio()
        {
            CollectionAssert.IsSubsetOf(new[] {1301,1302,1306,1310,1324,1325,1326,1344,1348,1349,2100,2200}, scripts.Keys);
            foreach (var d in scripts.Values)
            {
                foreach (var slot in d.Slots)
                    Assert.IsTrue(EventSlotResolver.Validate(slot, out string reason), reason);
                var labels = d.Stages.Where(s => s.Op == EventOpType.Label).Select(s => s.GetString("Name")).ToList();
                Assert.AreEqual(labels.Count, labels.Distinct().Count(), d.Name);
                foreach (var s in d.Stages)
                {
                    if (s.Op == EventOpType.Branch || s.Op == EventOpType.Jump)
                        CollectionAssert.Contains(labels, s.GetString("Target"), d.Name);
                    if (s.Op == EventOpType.Choice)
                        foreach (var choice in s.GetArray("Options"))
                            CollectionAssert.Contains(labels, choice.Value<string>("Next"), d.Name);
                    if (s.Op == EventOpType.Effect)
                        foreach (var effect in s.GetArray("Effects"))
                            Assert.NotNull(EventEffectBase.Create(effect.Value<string>("Type")), d.Name);
                    if (s.Params == null) continue;
                    foreach (var token in s.Params.SelectTokens("$..EveSeId"))
                    {
                        string path = San11Sound.Resource(San11Sound.FromEventCode((int)token));
                        Assert.NotNull(path, d.Name);
                        Assert.IsTrue(File.Exists(Sango.Path.ContentRootPath + "/" + path), path);
                    }
                    if (s.Op == EventOpType.Bgm)
                        Assert.NotNull(EventRunner.EventTrack(s.GetInt("EveBgmId", -1)), d.Name);
                }
            }
        }

        [Test]
        public void AllGalleryAndSceneIndicesDecodeFromTheSuppliedLink()
        {
            Assert.AreEqual(-1, EventArtwork.PictureEntry(-1));
            Assert.AreEqual(-1, EventArtwork.PictureEntry(49));
            Assert.AreEqual(-1, EventArtwork.SceneEntry(-1));
            Assert.AreEqual(-1, EventArtwork.SceneEntry(14));
            using var archive = new San11Archive(Sango.Path.ContentRootPath + "/Assets/san11pkres.bin");
            foreach (int id in Enumerable.Range(0,49).Select(EventArtwork.PictureEntry)
                .Concat(Enumerable.Range(0,14).Select(EventArtwork.SceneEntry)))
            {
                var tex = EventArtwork.Decode(archive, id);
                try
                {
                    Assert.AreEqual(id >= 9 && id <= 57 ? 512 : 800, tex.width, $"LINK {id}");
                    Assert.AreEqual(id >= 9 && id <= 57 ? 384 : 512, tex.height, $"LINK {id}");
                }
                finally { EventArtwork.Release(tex); }
            }
        }

        static EventConditionDatabase Cast(EventDefinition def)
        {
            var town = new City();
            var force = new Force { Id = 1 };
            var corps = new Corps { BelongForce = force };
            var db = new EventConditionDatabase { fireCount = 1, eventId = def.Id };
            db.slots["Town"] = town;
            db.slots["ActionForce"] = force;
            db.slots["LiuForce"] = force;
            foreach (var slot in def.Slots.Where(s => s.Type == EventSlotType.Person && s.Source == EventSlotSource.Fixed))
            {
                var p = new Person { Id = int.Parse(slot.SourceArg), Name = slot.Label, CurrentCity = town,
                    BelongCorps = corps, state = (int)PersonStateType.Normal };
                db.slots[slot.Key] = p;
                if (p.Id == 636 || p.Id == 344) force.Governor = p.Id;
            }
            return db;
        }

        [TestCase(1302, "ZhangFei")]
        [TestCase(1326, "Guo")]
        [TestCase(1344, "Meng")]
        [TestCase(1348, "Bao")]
        public void CouncilRequiresTheRightPeopleActuallyInTown(int id, string role)
        {
            var def = scripts[id];
            var db = Cast(def);
            Assert.IsTrue(EventConditionEvaluator.Evaluate(def.Conditions, db, out string why), why);
            var actor = db.GetSlot<Person>(role);
            actor.CurrentCity = new City();
            Assert.IsFalse(EventConditionEvaluator.Evaluate(def.Conditions, db, out _));
            actor.CurrentCity = db.GetSlot<City>("Town");
            actor.BelongCorps = new Corps { BelongForce = new Force { Id = 2 } };
            Assert.IsFalse(EventConditionEvaluator.Evaluate(def.Conditions, db, out _));
            actor.BelongCorps = db.slots.Values.OfType<Person>().First(p => p != actor).BelongCorps;
            actor.state = (int)PersonStateType.Dead;
            Assert.IsFalse(EventConditionEvaluator.Evaluate(def.Conditions, db, out _));
        }

        [TestCase(1326, 1, 14)]
        [TestCase(1344, 3, 27)]
        [TestCase(1348, 2, 31)]
        public void HeroesScenarioBindsTheCastFromItsStartingLocations(int id, int owner, int expectedCity)
        {
            var source = JObject.Parse(File.ReadAllText(Sango.Path.ContentRootPath + "/Scenario/Scenario.json"));
            var def = scripts[id];
            var scenario = new Scenario();
            var previous = Scenario.Cur;
            var cur = typeof(Scenario).GetProperty(nameof(Scenario.Cur));
            try
            {
                cur.SetValue(null, scenario);
                var force = new Force { Id = owner, IsPlayer = true, Governor = (int)source["forceSet"][owner.ToString()]["Governor"] };
                scenario.forceSet.Add(force);
                var corps = new Corps { Id = 1, BelongForce = force };
                var town = new City { Id = expectedCity };
                scenario.citySet.Add(town);
                foreach (var slot in def.Slots.Where(s => s.Type == EventSlotType.Person))
                {
                    var row = source["personSet"][slot.SourceArg];
                    Assert.AreEqual(expectedCity, (int)row["CurrentCity"], slot.Key);
                    Assert.AreEqual(owner, (int)row["BelongForce"], slot.Key);
                    scenario.personSet.Add(new Person { Id = (int)row["Id"], Name = (string)row["Name"],
                        state = (int)row["state"], IsAlive = true, BelongCorps = corps, CurrentCity = town });
                }
                var ctx = new EventContext { definition = def, fireCount = 1 };
                Assert.IsTrue(EventSlotResolver.ResolveAll(def, ctx), ctx.slotFailReason);
                Assert.AreSame(town, ctx.GetSlot<City>("Town"));
                Assert.IsTrue(EventConditionEvaluator.Evaluate(def.Conditions, ctx.database, out string why), why);
            }
            finally { cur.SetValue(null, previous); }
        }

        [Test]
        public void OathAndThreeVisitCountersStartAtOne()
        {
            var oath = scripts[1302];
            var db = Cast(oath);
            db.fireCount = 2;
            Assert.IsFalse(EventConditionEvaluator.Evaluate(oath.Conditions, db, out _));
            var visits = scripts[1301];
            for (int i = 1; i <= 3; ++i)
            {
                db.fireCount = i;
                var branch = visits.Stages.First(s => s.Op == EventOpType.Jump ||
                    (s.Op == EventOpType.Branch && EventConditionEvaluator.Evaluate(s.GetObject("Conditions"), db, out _)));
                Assert.AreEqual("visit" + i, branch.GetString("Target"));
            }
            Assert.IsTrue(visits.Trigger.IsExhausted(3));
        }

        [Test]
        public void ReopeningPictureClearsOldArtAndKeepsUnboundTitles()
        {
            var root = new GameObject("test picture", typeof(RectTransform), typeof(UIEventPicture));
            var image = new GameObject("image", typeof(RectTransform), typeof(RawImage));
            var text = new GameObject("body", typeof(RectTransform), typeof(Text));
            image.transform.SetParent(root.transform, false);
            text.transform.SetParent(root.transform, false);
            try
            {
                var win = root.GetComponent<UIEventPicture>();
                win.picture = image.GetComponent<RawImage>();
                win.content = text.GetComponent<Text>();
                win.Open(new EventPictureArgs { Portrait = Texture2D.whiteTexture, Title = "甲", MinSeconds = 10 });
                win.ClickClose();
                Assert.IsTrue(win.IsOpen);
                win.Open(new EventPictureArgs { Title = "乙", Text = "军报" });
                Assert.IsNull(win.picture.texture);
                Assert.IsFalse(win.picture.enabled);
                Assert.AreEqual("【乙】\n军报", win.content.text);
                win.ClickClose();
                Assert.IsFalse(win.IsOpen);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void CouncilChangesSpeakerAndResolvesActualRewards()
        {
            var def = scripts[1326];
            var context = new EventContext { definition = def, database = Cast(def), state = new EventRunState() };
            var runner = new EventRunner();
            typeof(EventRunner).GetProperty(nameof(EventRunner.Context)).SetValue(runner, context);
            var talks = runner.BuildTalks(def.Stages.First(s => s.Op == EventOpType.Talk), null);
            CollectionAssert.AreEqual(new[] { "荀彧", "郭嘉", "曹操", "郭嘉" }, talks.Select(t => t.person.Name));
            Assert.AreEqual(610, talks[1].eveSeId);
            Assert.IsNull(talks[2].eveSeId);
            var force = context.GetSlot<Force>("ActionForce");
            var guo = context.GetSlot<Person>("Guo");
            var branches = def.Stages.Where(s => s.Op == EventOpType.Effect)
                .Select(s => EventEffectBase.Create(s.GetArray("Effects")[0].ToObject<EventEffectNode>())).ToArray();
            Assert.IsTrue(branches[0].Execute(context));
            Assert.AreEqual(100, force.TechniquePoint);
            Assert.AreEqual(0, guo.merit);
            force.SetTechniquePointForEditor(9998);
            Assert.IsTrue(branches[0].Execute(context));
            Assert.AreEqual(10000, force.TechniquePoint);
            string row = (string)def.Stages.First(s => s.Op == EventOpType.InfoPanel).GetArray("Rows")[0];
            StringAssert.EndsWith("增加 2。", EventValue.EvalText(row, context));
            Assert.IsTrue(branches[1].Execute(context));
            Assert.AreEqual(150, guo.merit);
        }

        [Test]
        public void StudyChangesBothOfficersAndOnlyTheirIntelligence()
        {
            var def = scripts[1344];
            var ctx = new EventContext { definition = def, database = Cast(def) };
            foreach (var name in new[] { "Jiang", "Meng", "Quan" })
                ctx.GetSlot<Person>(name).intelligence.baseValue = 65;
            foreach (var node in def.Stages.First(s => s.Op == EventOpType.Effect).GetArray("Effects"))
                Assert.IsTrue(EventEffectBase.Create(node.ToObject<EventEffectNode>()).Execute(ctx));
            Assert.AreEqual(66, ctx.GetSlot<Person>("Meng").intelligence.baseValue);
            Assert.AreEqual(66, ctx.GetSlot<Person>("Jiang").intelligence.baseValue);
            Assert.AreEqual(65, ctx.GetSlot<Person>("Quan").intelligence.baseValue);
        }

        [Test]
        public void SuppliedTracksLoadAndEventAudioReleasesItsOwnSources()
        {
            var audio = new Sango.Manager.AudioManager();
            audio.Init();
            var clips = new HashSet<AudioClip>();
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var map = (AudioSource)audio.GetType().GetField("_bgmSource", flags).GetValue(audio);
            var host = map.gameObject;
            int initial = host.GetComponents<AudioSource>().Length;
            try
            {
                foreach (int id in new[] { 16, 17, 18, 22 })
                {
                    Assert.IsTrue(audio.PlayEventMusic(EventRunner.EventTrack(id), true, .5f), $"track {id}");
                    var sources = host.GetComponents<AudioSource>();
                    Assert.AreEqual(initial + 1, sources.Length);
                    var music = sources.Last();
                    clips.Add(music.clip);
                    Assert.Greater(music.clip.samples, 0);
                    Assert.AreEqual(audio.MaxBgmVolume * .5f, music.volume, .001f);
                    Assert.IsNull(map.clip);
                }
                audio.EndEventMusic();
                Assert.AreEqual(initial, host.GetComponents<AudioSource>().Length);
                var path = San11Sound.Resource(San11Sound.FromEventCode(615));
                var stop = audio.PlayEventLoop(path, 1);
                Assert.IsNotNull(stop);
                var source = host.GetComponents<AudioSource>().Single(a => a != map && a.loop);
                clips.Add(source.clip);
                audio.StopAllSfx();
                Assert.AreEqual(0, audio.PlaySfxLoop(path));
                stop();
                Assert.IsTrue(source.loop);
                var stopNext = audio.PlayEventLoop(path, 1);
                stopNext();
                Assert.AreEqual(1, host.GetComponents<AudioSource>().Count(a => a != map && a.loop));
            }
            finally
            {
                audio.Shutdown();
                foreach (var clip in clips) UnityEngine.Object.DestroyImmediate(clip);
            }
        }

        [Test]
        public void ShippedPicturePrefabUsesTheExternalImageAndLeavesItCached()
        {
            const string path = "Assets/Mods/Content/Assets/UI/Prefab/window_event_picture.prefab";
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.IsNotNull(prefab);
            var instance = UnityEngine.Object.Instantiate(prefab);
            try
            {
                var win = instance.GetComponent<UIEventPicture>();
                win.Open(new EventPictureArgs { EvePicture = 15, Title = "桃园", Text = "立誓" });
                var tex = win.picture.texture;
                Assert.IsTrue(win.picture.enabled);
                Assert.NotNull(tex);
                Assert.AreSame(GameRenderHelper.LoadEventPicture("eve_picture_15"), tex);
                Assert.IsFalse(win.picture.raycastTarget);
                StringAssert.Contains("桃园", win.content.text);
                win.Close();
                Assert.IsNull(win.picture.texture);
                Assert.IsTrue(tex != null);
                Assert.AreSame(GameRenderHelper.LoadEventPicture("eve_picture_15"), tex);
                win.Open(new EventPictureArgs { Title = "军报" });
                Assert.IsFalse(win.picture.enabled);
                Assert.IsTrue(win.HasContent);
                win.Close();
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        [Test]
        public void BackdropAndWeatherLayerBelowPicturesAndReleaseOnSkip()
        {
            var previous = Game.Instance.UIRoot;
            var root = new GameObject("test canvas", typeof(RectTransform), typeof(Canvas));
            var runner = new EventRunner();
            var ctx = new EventContext { definition = scripts[1301] };
            typeof(EventRunner).GetProperty(nameof(EventRunner.Context)).SetValue(runner, ctx);
            var run = typeof(EventRunner).GetMethod("RunOp", System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic);
            try
            {
                Game.Instance.UIRoot = (RectTransform)root.transform;
                var parallel = ctx.definition.Stages.First(s => s.Op == EventOpType.Parallel);
                foreach (var sub in parallel.GetArray("Ops").Select(t => t.ToObject<EventStage>()))
                    if (sub.Op != EventOpType.Se) run.Invoke(runner, new object[] { sub });
                var image = root.GetComponentInChildren<RawImage>();
                var weather = root.GetComponentInChildren<EventWeatherGraphic>();
                Assert.NotNull(image.texture);
                Assert.AreSame(GameRenderHelper.LoadEventPicture("eve_scene_07"), image.texture);
                Assert.AreEqual("Pop", image.canvas.sortingLayerName);
                Assert.AreEqual(100, image.canvas.sortingOrder);
                Assert.AreEqual(105, weather.canvas.sortingOrder);
                Assert.IsFalse(weather.raycastTarget);
                run.Invoke(runner, new object[] { new EventStage { Op = EventOpType.SkipAll } });
                Assert.AreEqual(0, root.transform.childCount);
                run.Invoke(runner, new object[] { parallel });
                Assert.AreEqual(0, root.transform.childCount);
            }
            finally
            {
                runner.Clear();
                Game.Instance.UIRoot = previous;
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ExplicitImageWinsOverNumberedFilesAndMissingFilesUseTheArchive()
        {
            var expected = GameRenderHelper.LoadEventPicture("eve_picture_21");
            Assert.NotNull(expected);
            Assert.AreSame(expected, EventArtwork.Load(@"Assets\EventPicture\eve_picture_21.png", 15, out var owned));
            Assert.IsNull(owned);
            var numbered = GameRenderHelper.LoadEventPicture("eve_picture_15");
            Assert.NotNull(numbered);
            Assert.AreNotSame(expected, numbered);
            Assert.AreSame(numbered, EventArtwork.Load("missing_custom_cg", 15, out owned));
            Assert.IsNull(owned);

            string original = GameRenderHelper.EventPicturePath;
            try
            {
                GameRenderHelper.EventPicturePath = "Assets/EventPicture/__missing__";
                var fallback = EventArtwork.Load(null, 15, out owned);
                Assert.IsNotNull(fallback);
                Assert.AreSame(owned, fallback);
                Assert.AreEqual("Event LINK 24", fallback.name);
            }
            finally
            {
                GameRenderHelper.EventPicturePath = original;
                EventArtwork.Release(owned);
            }
        }

        [Test]
        public void AudioDomainsAndPercentDefaults()
        {
            Assert.AreEqual(1f, EventRunner.CueVolume(JObject.Parse("{Percent:-1}")));
            Assert.AreEqual(.5f, EventRunner.CueVolume(JObject.Parse("{Percent:50}")));
            Assert.AreEqual(0f, EventRunner.CueVolume(JObject.Parse("{Percent:100,Volume:0}")));
            Assert.AreEqual("Assets/Sound/2255.ogg", EventRunner.EventTrack(18));
            Assert.IsNull(EventRunner.EventTrack(30));
            Assert.AreEqual(187, San11Sound.FromEventCode(615));
        }
    }
}
