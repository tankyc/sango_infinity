using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.San11;
using Sango.Loader;
using Sango.Render;
using Sango.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.Tests.EditMode
{
    public sealed class San11SoundTests
    {
        [Test]
        public void MissingVoiceSkipsSameNamedImagesAndMissingAbsoluteFiles()
        {
            string folder = System.IO.Path.GetTempPath();
            string stem = "voice-" + System.Guid.NewGuid().ToString("N");
            string image = System.IO.Path.Combine(folder, stem + ".png");
            bool added = Sango.Path.AddSearchPath(folder);
            try
            {
                System.IO.File.WriteAllBytes(image, new byte[] { 1, 2, 3 });
                Assert.IsNotNull(Sango.Path.FindFileExact(stem + ".png"));
                Assert.IsNull(AudioLoader.LoadFromFileSync(stem + ".ogg"));
                Assert.IsNull(AudioLoader.LoadFromFileSync(System.IO.Path.Combine(folder, stem + ".ogg")));
            }
            finally
            {
                if (added) Sango.Path.RemoveSearchPath(folder);
                System.IO.File.Delete(image);
            }
        }

        [Test]
        public void SkillVoiceDoesNotAdvanceSimulationWhenTheCameraShowsAnAttack()
        {
            var ability = new SkillInstance { skill = new Skill() };
            const int seed = 71361;
            GameRandom.Init(seed);
            Assert.AreEqual(0, ability.GerPersonSay());
            ability.skill.personSound = System.Array.Empty<int>();
            Assert.AreEqual(0, ability.GerPersonSay());
            Assert.AreEqual(0, new SkillInstance().GerPersonSay());
            Assert.AreEqual("one", San11Sound.PickLine(new[] { "one" }));
            CollectionAssert.Contains(new[] { 3216, 3230 }, San11Sound.VoiceChoice(3216, 3230));
            ability.skill.personSound = new[] { 2684 };
            Assert.AreEqual(2684, ability.GerPersonSay());
            ability.skill.personSound = new[] { 2684, 2698, 2698 };
            for (int i = 0; i < 8; i++)
                CollectionAssert.Contains(ability.skill.personSound, ability.GerPersonSay());
            int next = GameRandom.Range(1000000);
            Assert.AreEqual(new System.Random(seed).Next(1000000), next);
        }

        [OneTimeSetUp]
        public void SetUp()
        {
            if (string.IsNullOrEmpty(Path.ContentRootPath)) Path.Init();
        }

        [Test]
        public void EventCodesIncludeZeroAndPreserveTheOriginalGaps()
        {
            var ids = Enumerable.Range(0, 619).Select(San11Sound.FromEventCode).Where(x => x >= 0).ToArray();
            Assert.AreEqual(162, ids.Length);
            Assert.AreEqual(162, ids.Distinct().Count());
            CollectionAssert.AreEquivalent(new[] { 87, 96, 104, 149 }, ids.Where(x => San11Sound.Resource(x) == null));
            Assert.AreEqual(0, San11Sound.FromEventCode(0));
            Assert.AreEqual(4, San11Sound.FromEventCode(5));
            Assert.AreEqual(20, San11Sound.FromEventCode(200));
            Assert.AreEqual(105, San11Sound.FromEventCode(383));
            Assert.AreEqual(146, San11Sound.FromEventCode(421));
            Assert.AreEqual(165, San11Sound.FromEventCode(513));
            Assert.AreEqual(189, San11Sound.FromEventCode(618));
            foreach (int index in new[] { -1, 0, 19, 20, 39, 40, 59, 60 })
                Assert.AreEqual(index < 0 || index > 59 ? -1 : 190 + index / 20, San11Sound.EventCutIn(index));
            foreach (int code in new[] { -1, 4, 15, 201, 311, 333, 424, 505, 617, 619 })
                Assert.AreEqual(-1, San11Sound.FromEventCode(code));
            var victory = JArray.Parse(System.IO.File.ReadAllText(
                Path.ContentRootPath + "/Data/ScenarioEvent/2100_统一天下.json"))[0]["Stages"];
            Assert.AreEqual("Se", (string)victory[0]["Op"]);
            Assert.AreEqual(176, San11Sound.FromEventCode((int)victory[0]["Params"]["EveSeId"]));
            Assert.AreEqual("Picture", (string)victory[1]["Op"]);
        }

        [Test]
        public void GameMediaAndOriginalSeRemainSeparate()
        {
            var media = new GameMedia();
            media.Load(Path.ContentRootPath + "/Data/MediaData.json");
            foreach (var (id,se) in new[] { (1,14), (2,0), (3,0), (4,1), (5,6), (69,49), (74,58),
                         (75,78), (77,74), (79,75), (85,57), (86,59), (87,58), (91,79) })
                Assert.AreEqual(San11Sound.Resource(se), media.MediaData[id].res);
            foreach (int id in Enumerable.Range(9, 10))
                StringAssert.EndsWith(".ogg", media.MediaData[id].res);
            Assert.AreEqual(20, San11Sound.Disaster(City.DisasterType.Ekibyou));
            Assert.AreEqual(21, San11Sound.Disaster(City.DisasterType.Inago));
            Assert.AreEqual(22, San11Sound.Disaster(City.DisasterType.Housaku));
        }

        [Test]
        public void TroopCriticalAndVoiceTypesUseMapNumbering()
        {
            Assert.AreEqual(114, San11Sound.CriticalSound(119));
            Assert.AreEqual(25, San11Sound.CriticalSound(118));
            int[] low = { 6, 4, 2, 1, 10, 9, 1, 4 };
            int[] high = { 7, 5, 3, 0, 11, 8, 0, 5 };
            for (int type = 0; type < low.Length; ++type)
            {
                Assert.AreEqual(2754 + low[type], San11Sound.VoiceEntry(0x21, type, false));
                Assert.AreEqual(2754 + high[type], San11Sound.VoiceEntry(0x21, type, true));
            }
            Assert.AreEqual(3258, San11Sound.VoiceEntry(0x45, 3, true));
            Assert.AreEqual(3272, San11Sound.VoiceEntry(0x46, 3, true));
            Assert.AreEqual(-1, San11Sound.VoiceEntry(71, 0, false));
            Assert.AreEqual(-1, San11Sound.VoiceEntry(-1, 0, false));
            Assert.AreEqual(-1, San11Sound.VoiceEntry(1, 8, true));
        }

        [Test]
        public void TroopTacticLinesCoverLandSiegeAndNavalActions()
        {
            var actions = Enumerable.Range(6, 23).ToArray();
            CollectionAssert.AreEqual(new[] { 37,37,37,38,38,38,42,42,44,46,46,46,42,31,38,37,-1,-1,-1,-1,42,40,37 },
                actions.Select(x => San11Sound.TacticLine(x, false)));
            CollectionAssert.AreEqual(new[] { 40,39,40,41,37,37,43,43,43,45,45,45,43,30,52,47,-1,-1,-1,-1,43,48,47 },
                actions.Select(x => San11Sound.TacticLine(x, true)));
        }

        [Test]
        public void TroopVoicesDecodeFromContentWhenLooseOggIsMissing()
        {
            Assert.NotNull(Path.FindFileExact("Assets/san11pkres.bin"));
            Assert.IsNull(San11Sound.LoadVoice(2255));
            Assert.IsNull(San11Sound.LoadVoice(3286));
            foreach (int line in new[] { 0x21, 0x45, 0x46 })
            {
                int entry = San11Sound.VoiceEntry(line, 0, false);
                var clip = San11Sound.LoadVoice(entry);
                Assert.IsNotNull(clip, entry.ToString());
                try
                {
                    Assert.AreEqual(44100, clip.frequency);
                    Assert.AreEqual(1, clip.channels);
                    var samples = new float[clip.samples];
                    Assert.IsTrue(clip.GetData(samples, 0));
                    Assert.IsTrue(samples.Any(v => Mathf.Abs(v) > .001f));
                }
                finally { UnityEngine.Object.DestroyImmediate(clip); }
            }
        }

        [Test]
        public void VoiceCacheSkipsMutedRequestsAndReusesArchiveClips()
        {
            Assert.NotNull(Path.FindFileExact("Assets/san11pkres.bin"));
            var audio = new Sango.Manager.AudioManager();
            const string key = "Assets/Sound/__test_missing_officer_voice__.ogg";
            int loads = 0;
            AudioClip clip = null;
            AudioClip Load()
            {
                ++loads;
                return clip = San11Sound.LoadVoice(2760);
            }
            audio.Init();
            try
            {
                audio.VoiceVolume = 0;
                Assert.AreEqual(-1, audio.PlayVoice(key, 1, Load));
                Assert.Zero(loads);
                audio.VoiceVolume = 1;
                Assert.AreEqual(-1, audio.PlayVoice(key, 1, () => null));
                Assert.GreaterOrEqual(audio.PlayVoice(key, 1, Load), 0);
                Assert.GreaterOrEqual(audio.PlayVoice(key, 1, Load), 0);
                Assert.GreaterOrEqual(audio.PlayVoice(key), 0);
                Assert.AreEqual(1, loads);
                Assert.AreEqual("2760", clip.name);
            }
            finally
            {
                audio.Shutdown();
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
            }
        }

        [Test]
        public void TruncatedVoiceArchiveDoesNotAbortCombat()
        {
            string empty = System.IO.Path.GetTempFileName();
            try
            {
                UnityEngine.TestTools.LogAssert.Expect(LogType.Warning,
                    new System.Text.RegularExpressions.Regex("武将语音 2760 加载失败"));
                Assert.IsNull(San11Sound.LoadVoice(2760, empty));
            }
            finally { System.IO.File.Delete(empty); }
        }

        [Test]
        public void WindowSoundsSurviveInactiveTemplatesCloningAndListenerReplacement()
        {
            var root = new GameObject("window");
            try
            {
                var template = new GameObject("button_cancel", typeof(RectTransform), typeof(Button));
                template.transform.SetParent(root.transform);
                template.SetActive(false);
                UIControlSound.BindWindow(root);
                UIControlSound.BindWindow(root);
                var row = UnityEngine.Object.Instantiate(template, root.transform);
                row.SetActive(true);
                Assert.AreEqual(1, row.GetComponents<UIControlSound>().Length);
                var button = row.GetComponent<Button>();
                button.onClick.RemoveAllListeners();
                button.onClick = new Button.ButtonClickedEvent();
                Assert.AreEqual(4, UIControlSound.Resolve(button));
                row.name = "select";
                Assert.AreEqual(3, UIControlSound.Resolve(button));
                var configured = row.AddComponent<UISFXPlay>();
                configured.sfxId = 5;
                Assert.AreEqual(5, UIControlSound.Resolve(button));
                configured.sfxId = 0;
                Assert.AreEqual(0, UIControlSound.Resolve(button));
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void SwitchesRespectInteractabilityAndIgnoreNonButtonControls()
        {
            var root = new GameObject("settings", typeof(CanvasGroup));
            try
            {
                var option = new GameObject("tab", typeof(RectTransform), typeof(Toggle));
                option.transform.SetParent(root.transform);
                var slider = new GameObject("volume", typeof(RectTransform), typeof(Slider));
                slider.transform.SetParent(root.transform);
                UIControlSound.BindWindow(root);
                Assert.IsNull(slider.GetComponent<UIControlSound>());
                var toggle = option.GetComponent<Toggle>();
                Assert.AreEqual(1, UIControlSound.Resolve(toggle));
                toggle.interactable = false;
                Assert.AreEqual(0, UIControlSound.Resolve(toggle));
                toggle.interactable = true;
                root.GetComponent<CanvasGroup>().interactable = false;
                Assert.AreEqual(0, UIControlSound.Resolve(toggle));
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [TestCase("window_dialog", "button_ok", 3)]
        [TestCase("window_dialog", "button_cancel", 4)]
        [TestCase("window_scenario_select", "menu_retunBtn", 4)]
        [TestCase("window_strategy_map", "areaBorderButton", 1)]
        [TestCase("window_strategy_map", "closeButton", 4)]
        public void InterfaceActionsResolveFromGamePrefabs(string window, string name, int expected)
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                $"Assets/Mods/Content/Assets/UI/Prefab/{window}.prefab");
            var button = prefab.GetComponentsInChildren<Button>(true).Single(x => x.name == name);
            Assert.AreEqual(expected, UIControlSound.Resolve(button));
        }

        [Test]
        public void SameNamedRecruitmentButtonsUseTheirOwnActions()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Mods/Content/Assets/UI/Prefab/window_person_recruit_info.prefab");
            var cancel = prefab.transform.Find("root/btngroup1/button_1").GetComponent<Button>();
            var execute = prefab.transform.Find("root/btngroup2/button_1").GetComponent<Button>();
            Assert.AreEqual(4, UIControlSound.Resolve(cancel));
            Assert.AreEqual(3, UIControlSound.Resolve(execute));
        }

        [Test]
        public void AttackAndTrapSoundsUseTheOriginalBranches()
        {
            Assert.AreEqual(47, TroopCast.AttackSound(1, false));
            Assert.AreEqual(89, TroopCast.AttackSound(1, true));
            Assert.AreEqual(89, TroopCast.AttackSound(2, true));
            Assert.AreEqual(-1, TroopCast.AttackSound(2, false));
            Assert.AreEqual(-1, TroopCast.AttackSound(6, false));
            Assert.AreEqual(69, San11Sound.StrategyAttack(StrategyType.Fukuhei));
            Assert.AreEqual(80, San11Sound.StrategyAttack(StrategyType.Doushiuchi));
            Assert.AreEqual(-1, San11Sound.StrategyAttack(StrategyType.Gihou));
            Assert.AreEqual(61, San11Sound.TrapImpact(BuildingKindType.FireShip));
            Assert.AreEqual(62, San11Sound.TrapImpact(BuildingKindType.Inferno));
            Assert.AreEqual(-1, San11Sound.TrapCutIn(BuildingKindType.FireShip));
            Assert.AreEqual(118, San11Sound.TrapCutIn(BuildingKindType.Rockfall));
            var balls = new[] { BuildingKindType.FireBall, BuildingKindType.HellFireBall, BuildingKindType.InfernoBall };
            for (int i = 0; i < balls.Length; i++)
            {
                Assert.AreEqual(new[] { 101, 116, 117 }[i], San11Sound.TrapCutIn(balls[i]));
                Assert.AreEqual((107 + i, 106), TroopCast.ProjectileSounds(San11Sound.FireballShot(balls[i])));
                Assert.AreEqual(-1, San11Sound.TrapImpact(balls[i]));
            }
        }

        [Test]
        public void EveryExportDecodesThroughGameLoader()
        {
            const string directory = "Assets/Sound/San11/";
            var rows = System.IO.File.ReadAllLines(Path.ContentRootPath + "/" + directory + "index.csv");
            int count = 0;
            foreach (string line in rows.Skip(1))
            {
                string[] row = line.Split(',');
                string file = row[11];
                string path = file.Length == 0 ? null : directory + file;
                if (row[0].Length != 0)
                    Assert.AreEqual(path, San11Sound.Resource(int.Parse(row[0])), line);
                if (path == null) continue;
                var clip = ObjectLoader.LoadObject<AudioClip>(path);
                Assert.IsNotNull(clip, file);
                try
                {
                    Assert.AreEqual(int.Parse(row[7]), clip.samples, file);
                    Assert.AreEqual(int.Parse(row[8]), clip.frequency, file);
                    Assert.AreEqual(int.Parse(row[9]), clip.channels, file);
                    float[] samples = new float[clip.samples * clip.channels];
                    Assert.IsTrue(clip.GetData(samples, 0), file);
                    Assert.IsTrue(samples.Any(x => Mathf.Abs(x) > 0), file);
                    count++;
                }
                finally { UnityEngine.Object.DestroyImmediate(clip); }
            }
            Assert.AreEqual(203, count);
            Assert.AreEqual(196, Enumerable.Range(0, 200).Count(i => San11Sound.Resource(i) != null));
        }

        [Test]
        public void DuelOutcomesAndDebateCommandsAreDistinct()
        {
            Assert.AreEqual(130, San11Sound.Charge(0));
            Assert.AreEqual(154, San11Sound.Charge(2));
            Assert.AreEqual(127, San11Sound.DuelImpact(Cue.Hit, Cue.StrikeA, false));
            Assert.AreEqual(129, San11Sound.DuelImpact(Cue.Hit, Cue.StrikeD, false));
            Assert.AreEqual(129, San11Sound.DuelImpact(Cue.Knockdown, Cue.Special, false));
            Assert.AreEqual(132, San11Sound.DuelImpact(Cue.Dodge, Cue.StrikeD, false));
            Assert.AreEqual(131, San11Sound.DuelImpact(Cue.Block, Cue.StrikeA, true));
            Assert.AreEqual(133, San11Sound.DuelImpact(Cue.HighBlock, Cue.StrikeA, false));
            Assert.AreEqual(155, San11Sound.Debate(Cue.Attack));
            Assert.AreEqual(158, San11Sound.Debate(Cue.Hit));
            Assert.AreEqual(161, San11Sound.Debate(Cue.HeavyHit));
            Assert.AreEqual(159, San11Sound.Debate(Cue.Rage));
            Assert.AreEqual(160, San11Sound.Debate(Cue.Topic, true));
            Assert.AreEqual(-1, San11Sound.Debate(Cue.Topic));
            Assert.AreEqual(164, San11Sound.Debate(Cue.Counter));
            Assert.AreEqual(-1, San11Sound.Debate(Cue.Idle));
        }

        [Test]
        public void TroopConfigurationResolvesToOriginalEvents()
        {
            var media = new GameMedia();
            media.Load(Path.ContentRootPath + "/Data/MediaData.json");
            JToken Data(string name) => JObject.Parse(System.IO.File.ReadAllText(
                Path.ContentRootPath + "/Data/Common/" + name + ".json"))[name];
            var troops = Data("TroopTypes");
            var skills = Data("Skills");
            string Sound(JToken id) => media.MediaData[(int)id].res;
            foreach (var troop in ((JObject)troops).Properties().Select(p => p.Value))
                Assert.IsNotNull(Path.FindFileExact(Sound(troop["moveSound"])));
            Assert.AreEqual(San11Sound.Resource(43), Sound(troops["2"]["moveSound"]));
            Assert.AreEqual(San11Sound.Resource(44), Sound(troops["5"]["moveSound"]));
            Assert.AreEqual(San11Sound.Resource(45), Sound(troops["8"]["moveSound"]));
            Assert.AreEqual(San11Sound.Resource(46), Sound(troops["14"]["moveSound"]));
            Assert.AreEqual(San11Sound.Resource(58), media.MediaData[74].res);
            Assert.AreEqual(San11Sound.Resource(36), media.MediaData[113].res);
            Assert.AreEqual(San11Sound.Resource(37), media.MediaData[114].res);
            Assert.AreEqual(San11Sound.Resource(38), media.MediaData[83].res);
            int[] ids = { 3,4,5,6,7,8,12,13,14,16,17,20 };
            int[] expected = { 50,105,73,74,75,76,53,71,72,54,56,77 };
            for (int i = 0; i < ids.Length; i++)
                Assert.AreEqual(San11Sound.Resource(expected[i]), Sound(skills[ids[i].ToString()]["actionSound"]));
            Assert.AreEqual((51,68), TroopCast.ProjectileSounds(0));
            Assert.AreEqual((52,68), TroopCast.ProjectileSounds(1));
            Assert.AreEqual((55,83), TroopCast.ProjectileSounds(5));
            Assert.AreEqual((86,113), TroopCast.ProjectileSounds(6));
            Assert.AreEqual((86,83), TroopCast.ProjectileSounds(7));
            Assert.Less(TroopCast.StrikeTime(6), 1.2f);
        }
    }
}
