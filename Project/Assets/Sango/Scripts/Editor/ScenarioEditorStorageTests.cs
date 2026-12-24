using System;
using System.Collections.Generic;
using NUnit.Framework;
using Sango.Core;
using IO = System.IO;

namespace Sango.Tests.EditMode
{
    public sealed class ScenarioEditorStorageTests
    {
        string root;
        readonly Dictionary<string, string> paths = new Dictionary<string, string>();
        List<Scenario> full;
        List<ShortScenario> summaries;
        Scenario selected;
        ShortScenario preview;
        ScenarioEdit editor;
        Scenario scenario;

        void Redirect(string key, string path)
        {
            var property = typeof(Sango.Path).GetProperty(key);
            paths[key] = (string)property.GetValue(null);
            property.SetValue(null, path);
        }

        [SetUp]
        public void SetUp()
        {
            root = IO.Path.Combine(IO.Path.GetTempPath(), "ScenarioEdit-" + Guid.NewGuid().ToString("N")).Replace('\\', '/');
            IO.Directory.CreateDirectory(root);
            Redirect(nameof(Sango.Path.ContentRootPath), root + "/Content");
            Redirect(nameof(Sango.Path.CustomEditRootPath), root + "/CustomEdit");
            Redirect(nameof(Sango.Path.SaveRootPath), null);
            full = Scenario.all_scenario_list;
            summaries = ShortScenario.all_scenario_info_list;
            selected = Scenario.CurSelected;
            preview = ShortScenario.CurSelected;
            Scenario.all_scenario_list = new List<Scenario>();
            ShortScenario.all_scenario_info_list = new List<ShortScenario>();
            Scenario.CurSelected = null;
            ShortScenario.CurSelected = null;
            editor = new ScenarioEdit();
            scenario = new Scenario
            {
                Info = new ScenarioInfo { name = "同名剧本", id = 7, tag = "原型", type = 1, year = 190,
                    month = 5, description = "旧简介", playerForceList = new[] { 1 } }
            };
            typeof(ScenarioEdit).GetProperty(nameof(ScenarioEdit.Scenario)).SetValue(editor, scenario);
        }

        [TearDown]
        public void TearDown()
        {
            Scenario.all_scenario_list = full;
            ShortScenario.all_scenario_info_list = summaries;
            Scenario.CurSelected = selected;
            ShortScenario.CurSelected = preview;
            foreach (var pair in paths)
                typeof(Sango.Path).GetProperty(pair.Key).SetValue(null, pair.Value);
            paths.Clear();
            if (IO.Directory.Exists(root)) IO.Directory.Delete(root, true);
        }

        ShortScenario Save()
        {
            Assert.IsTrue(editor.TrySaveScenario(out string error), error);
            return ShortScenario.all_scenario_info_list.Find(s => s.FilePath == scenario.FilePath);
        }

        [Test]
        public void SaveAsCopyKeepsOriginalFileAndFailureKeepsCurrentTarget()
        {
            string original = Save().FilePath;
            byte[] before = IO.File.ReadAllBytes(original);
            scenario.Info.description = "副本的内容";
            Assert.IsTrue(editor.TrySaveScenario(out var error, true), error);
            var copy = scenario.FilePath;
            Assert.AreNotEqual(original, copy);
            Assert.AreEqual(2, ShortScenario.all_scenario_info_list.Count);
            Assert.AreEqual("副本的内容", new Scenario(copy).Info.description);
            CollectionAssert.AreEqual(before, IO.File.ReadAllBytes(original));
            scenario.Info.name = "  ";
            Assert.IsFalse(editor.TrySaveScenario(out _, true));
            Assert.AreEqual(copy, scenario.FilePath);
            Assert.AreEqual(2, ShortScenario.all_scenario_info_list.Count);
        }

        [Test]
        public void ChecksUseSparseIdsAndLocateBrokenReferencesWithoutEditing()
        {
            var officer = new Person { Id = 501, BelongCorpsId = 800, CurrentCityId = 777 };
            scenario.personSet.Add(officer);
            scenario.forceSet.Add(new Force { Id=42, Governor=501 });
            scenario.Info.day = 21;
            scenario.Info.mapType = "缺失";
            var results = ScenarioEditChecks.Inspect(scenario,new HashSet<string> { "DefaultMap" });
            Assert.AreEqual(1, ScenarioEditChecks.Count(scenario.personSet));
            Assert.IsTrue(results.Exists(x=>x.Page==0 && x.Message.Contains("缺失")));
            Assert.IsFalse(results.Exists(x=>x.Page==2));
            Assert.AreEqual(2,results.FindAll(x=>x.Page==1 && x.Row==officer).Count);
            Assert.AreEqual(800,officer.BelongCorpsId);
            Assert.AreEqual(777,officer.CurrentCityId);
        }

        [Test]
        public void SaveAndOverwriteRefreshBothListsAndSelectionsWithoutReusingLoadedPreview()
        {
            var first = Save();
            var path = scenario.FilePath;
            Assert.AreEqual(root + "/CustomEdit/Scenario/Scenario1.json", path);
            first.loadOK = first.loadFullPersons = true;
            ShortScenario.CurSelected = first;
            Scenario.CurSelected = Scenario.all_scenario_list[0];
            scenario.Info.name = "第二版";
            scenario.Info.description = "新简介";
            scenario.Info.playerForceList[0] = 9;
            scenario.Info.year = 208;
            scenario.Info.lifeMode = 0;
            Assert.AreEqual("同名剧本", first.Info.name);
            Assert.AreEqual(1, first.Info.playerForceList[0]);
            var revised = Save();
            Assert.AreEqual(path, revised.FilePath);
            Assert.AreNotSame(first, revised);
            Assert.IsFalse(revised.loadOK || revised.loadFullPersons);
            Assert.AreSame(revised, ShortScenario.CurSelected);
            Assert.AreSame(Scenario.all_scenario_list[0], Scenario.CurSelected);
            Assert.AreEqual(1, Scenario.all_scenario_list.Count);
            Assert.AreEqual(1, ShortScenario.all_scenario_info_list.Count);
            Assert.AreEqual("第二版", Scenario.CurSelected.Name);
            Assert.AreEqual("新简介", revised.Info.description);
            Assert.AreEqual(208, revised.Info.year);
            Assert.AreEqual(2, revised.Info.type);
            Assert.AreEqual(1, scenario.Info.type);
            Assert.AreEqual(1, new Scenario(path).Info.type);
            Assert.AreEqual(0, new Scenario(path).Info.lifeMode, "史实模式不能在重新加载后变回跟随参数");
            Assert.AreEqual("第二版", new ShortScenario(path).Info.name);
            Assert.AreEqual(1, IO.Directory.GetFiles(IO.Path.GetDirectoryName(path)).Length);
            Assert.IsFalse(editor.TryDeleteScenario(first, out _), "迟到的旧确认框不能删新版本");
            Assert.IsTrue(IO.File.Exists(path));
        }

        [Test]
        public void TemplateAndMultipleCopiesSurviveReinitAndOnlyChosenCopyIsMovedToTrash()
        {
            string source = root + "/Content/Scenario/Scenario1.json";
            scenario.Export(source);
            scenario.FilePath = source;
            scenario.Info.overrides = "原型:7";
            var one = Save();
            Assert.AreNotEqual(source, one.FilePath);
            Assert.IsNull(new Scenario(one.FilePath).Info.overrides);
            scenario.FilePath = null;
            scenario.Info.priority = -1;
            var two = Save();
            Assert.AreNotEqual(one.FilePath, two.FilePath);
            Assert.AreSame(two, ShortScenario.all_scenario_info_list[0]);
            Scenario.OnModInitStart();
            Scenario.OnModInitEnd();
            Scenario.OnModInitStart();
            Scenario.OnModInitEnd();
            Assert.AreEqual(3, Scenario.all_scenario_list.Count);
            Assert.AreEqual(3, ShortScenario.all_scenario_info_list.Count);
            var item = ShortScenario.all_scenario_info_list.Find(s => s.FilePath == two.FilePath);
            ShortScenario.CurSelected = item;
            Scenario.CurSelected = Scenario.all_scenario_list.Find(s => s.FilePath == two.FilePath);
            Assert.IsTrue(editor.TryDeleteScenario(item, out string error), error);
            Assert.IsNull(editor.Scenario);
            Assert.IsNull(ShortScenario.CurSelected);
            Assert.IsNull(Scenario.CurSelected);
            Assert.IsTrue(IO.File.Exists(source) && IO.File.Exists(one.FilePath));
            Assert.IsFalse(IO.File.Exists(two.FilePath));
            Assert.AreEqual(2, ShortScenario.all_scenario_info_list.Count);
            Assert.AreEqual(2, Scenario.all_scenario_list.Count);
            var trash = IO.Directory.GetFiles(root + "/CustomEdit/ScenarioTrash", "*.json", IO.SearchOption.AllDirectories);
            Assert.AreEqual(1, trash.Length);
            Assert.AreEqual("同名剧本", new Scenario(trash[0]).Info.name);
            Assert.IsFalse(editor.TryDeleteScenario(item, out _));
            Scenario.OnModInitStart();
            Assert.AreEqual(2, ShortScenario.all_scenario_info_list.Count);
        }

        [TestCase("Content/Scenario/a.json")]
        [TestCase("Mods/Test/Scenario/a.json")]
        [TestCase("CustomEdit/ScenarioExtra/a.json")]
        [TestCase("CustomEdit/Scenario/../other.json")]
        [TestCase("CustomEdit/Scenario/file.saving")]
        public void TypeAloneNeverAuthorizesDeletion(string relative)
        {
            string file = root + "/" + relative;
            IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(file));
            IO.File.WriteAllText(file, "{}");
            var item = ShortScenario.FromInfo(new ScenarioInfo { type = 2 }, file);
            ShortScenario.all_scenario_info_list.Add(item);
            Assert.IsFalse(editor.CanDeleteScenario(item));
            Assert.IsFalse(editor.TryDeleteScenario(item, out _));
            Assert.IsTrue(IO.File.Exists(file));
            Assert.AreEqual(1, ShortScenario.all_scenario_info_list.Count);
        }

        [Test]
        public void NestedFileKeepsItsOwnPathAndSaveGamesAreProtected()
        {
            string nested = root + "/CustomEdit/Scenario/subfolder/Scenario1.json";
            editor.SaveScenario(nested);
            var summary = Save();
            Assert.AreEqual(nested, summary.FilePath);
            Assert.IsTrue(editor.CanDeleteScenario(summary));
            summary.Info.isSave = true;
            Assert.IsFalse(editor.TryDeleteScenario(summary, out _));
            Assert.IsTrue(IO.File.Exists(nested));
        }

        [Test]
        public void FailureDoesNotPublishChangesOrRemoveTheExistingEntry()
        {
            var first = Save();
            string before = IO.File.ReadAllText(first.FilePath);
            scenario.Info.name = "   ";
            Assert.IsFalse(editor.TrySaveScenario(out string error));
            Assert.IsNotEmpty(error);
            Assert.AreEqual(before, IO.File.ReadAllText(first.FilePath));
            IO.File.WriteAllText(root + "/CustomEdit/ScenarioTrash", "blocked");
            Assert.IsFalse(editor.TryDeleteScenario(first, out error));
            Assert.IsNotEmpty(error);
            Assert.AreSame(first, ShortScenario.all_scenario_info_list[0]);
            Assert.AreSame(scenario, editor.Scenario);
            Assert.AreEqual(before, IO.File.ReadAllText(first.FilePath));
        }
    }
}
