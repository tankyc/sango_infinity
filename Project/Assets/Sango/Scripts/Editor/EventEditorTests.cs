using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.Event;
using Sango.UI;
using UnityEngine;
using UnityEngine.UI;
using IO = System.IO;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class EventEditorTests
    {
        string root;
        readonly Dictionary<string, string> paths = new Dictionary<string, string>();
        UIEventEditor editor;
        EventDatabase database;
        string Custom => root + "/CustomEdit";
        string Content => root + "/Content";
        string Folder => Custom + "/" + EventDatabase.EventFolder;

        [SetUp]
        public void SetUp()
        {
            Assert.IsFalse(Application.isPlaying);
            Assert.IsEmpty(Resources.FindObjectsOfTypeAll<UIEventEditor>());
            root = IO.Path.Combine(IO.Path.GetTempPath(), "EventEdit-" + Guid.NewGuid().ToString("N"));
            IO.Directory.CreateDirectory(Folder);
            IO.Directory.CreateDirectory(Content + "/" + EventDatabase.EventFolder);
            Redirect(nameof(Sango.Path.ContentRootPath), Content);
            Redirect(nameof(Sango.Path.CustomEditRootPath), Custom);
            Redirect(nameof(Sango.Path.ModRootPath), root + "/Mods");
            EventConditionFactory.InitAll();
            EventEffectBase.InitAll();
            database = new EventDatabase();
        }

        void Redirect(string key, string value)
        {
            var property = typeof(Sango.Path).GetProperty(key);
            paths[key] = (string)property.GetValue(null);
            property.SetValue(null, value);
        }

        [TearDown]
        public void TearDown()
        {
            if (editor) UObject.DestroyImmediate(editor.gameObject);
            foreach (var pair in paths) typeof(Sango.Path).GetProperty(pair.Key).SetValue(null, pair.Value);
            paths.Clear();
            if (root != null && IO.Directory.Exists(root)) IO.Directory.Delete(root, true);
        }

        static EventEditorDocument Sample(int id = 10000)
        {
            var draft = EventEditorDocument.New(id);
            draft.Data["Name"] = "开场";
            ((JArray)draft.Data["Stages"]).Insert(0, JObject.Parse("{Op:'TalkWindow',Params:{Text:'你好'}}"));
            return draft;
        }

        [Test]
        public void ShippedEventsCanBeOpenedAndValidatedWithoutDroppingExtensionFields()
        {
            var dir = IO.Path.Combine(Application.dataPath, "../../Build/Content", EventDatabase.EventFolder);
            foreach (var path in IO.Directory.GetFiles(dir, "*.json"))
                IO.File.Copy(path, Content + "/" + EventDatabase.EventFolder + "/" + IO.Path.GetFileName(path));
            Assert.GreaterOrEqual(database.Load(), 12);
            foreach (var source in database.allEvents)
            {
                var doc = EventEditorDocument.Open(source);
                Assert.AreEqual(source.Id, EventEditorValidator.Validate(doc.Data, database).Id, source.Name);
                var copy = doc.Copy(EventEditorDocument.NextId(database));
                copy.Data["Stages"][0]["Comment"] = "独立修改";
                Assert.AreNotEqual("独立修改", (string)doc.Data["Stages"][0]["Comment"]);
            }
            Assert.IsNotNull(EventEditorDocument.Open(database.Get(1301)).Data["Slots"][2]["_note"]);
        }

        [Test]
        public void OverrideLeavesBuiltinIntactAndDeleteRestoresIt()
        {
            string file = Content + "/" + EventDatabase.EventFolder + "/base.json";
            var json = new JArray(Sample().Data).ToString();
            IO.File.WriteAllText(file, json);
            database.Load();
            var doc = EventEditorDocument.Open(database.Get(10000));
            Assert.Throws<InvalidOperationException>(() => doc.Delete(Custom, database));
            doc.Data["Name"] = "替换";
            doc.Save(Custom, database);
            database.Reload();
            Assert.AreEqual("替换", database.Get(10000).Name);
            Assert.AreEqual("自建", database.Get(10000).SourceTag);
            Assert.AreEqual(json, IO.File.ReadAllText(file));
            EventEditorDocument.Open(database.Get(10000)).Delete(Custom, database);
            database.Reload();
            Assert.AreEqual("开场", database.Get(10000).Name);
            Assert.AreEqual("内置", database.Get(10000).SourceTag);
        }

        [Test]
        public void SharedFilePreservesSiblingsAndRejectsStaleEdits()
        {
            string path = Folder + "/collection.json";
            var other = Sample(10001).Data;
            other["custom"] = "2026-12-01T08:09:10Z";
            IO.File.WriteAllText(path, new JArray(Sample().Data, other.DeepClone()).ToString());
            database.Load();
            Assert.AreEqual(10002, EventEditorDocument.NextId(database));
            var first = EventEditorDocument.Open(database.Get(10000));
            var stale = EventEditorDocument.Open(database.Get(10001));
            first.Data["Trigger"]["Kind"] = "MonthStart";
            first.Save(Custom, database);
            Assert.Throws<IO.IOException>(() => stale.Save(Custom, database));
            Assert.Throws<IO.IOException>(() => stale.Delete(Custom, database));
            database.Reload();
            Assert.AreEqual(10000, database.GetByKind(EventTriggerKind.MonthStart).Single().Id);
            EventEditorDocument.Open(database.Get(10000)).Delete(Custom, database);
            database.Reload();
            Assert.AreEqual(1, database.Count);
            Assert.IsTrue(JToken.DeepEquals(other, EventEditorDocument.Open(database.Get(10001)).Data));
        }

        [Test]
        public void RejectsInvalidDraftsAndProtectsFilesOutsideCustomRoot()
        {
            var doc = Sample();
            var data = doc.Data;
            void Invalid() => Assert.Throws<ArgumentException>(() => doc.Save(Custom, database));
            data["Trigger"]["Chance"] = 101;
            Invalid();
            data["Trigger"]["Chance"] = 100;
            data["Conditions"] = JObject.Parse("{Type:'and',Children:[]}");
            Invalid();
            data.Remove("Conditions");
            var stages = (JArray)data["Stages"];
            stages[0] = JObject.Parse("{Op:'Jump',Params:{Target:'missing'}}");
            Invalid();
            stages[0] = JObject.Parse("{Op:'Talk',Params:{Slot:'missing',Text:'你好'}}");
            Invalid();
            stages[0] = JObject.Parse("{Op:'Choice',Params:{Options:[{Text:'继续',Next:'missing'}]}}");
            Invalid();
            Assert.IsEmpty(IO.Directory.GetFiles(Folder));
            Sample().Save(Custom, database);
            database.Reload();
            var loaded = EventEditorDocument.Open(database.Get(10000));
            Assert.Throws<IO.IOException>(() => loaded.Delete(root + "/Another", database));
            Assert.AreEqual(1, IO.Directory.GetFiles(Folder).Length);
        }

        void Click(string name)
        {
            var buttons = editor.GetComponentsInChildren<Button>();
            var button = buttons.FirstOrDefault(x => x.name == name);
            Assert.IsTrue(button, name + "　当前可见 " + string.Join(", ", buttons.Select(b => b.name)));
            button.onClick.Invoke();
        }

        void Enter(string name, string text)
        {
            Click(name);
            var field = editor.GetComponentInChildren<InputField>();
            Assert.IsTrue(field, name);
            field.text = text;
            Click("确定");
        }

        [Test]
        public void ModEventsCanOnlyBeCopiedAndUseANewId()
        {
            string file = root + "/mod-source.json";
            var original = Sample();
            original.Data["AlwaysEnabled"] = true;
            string json = new JArray(original.Data).ToString();
            IO.File.WriteAllText(file, json);
            var source = new EventDefinition { Id = original.Id, SourceTag = "Mod", SourceFile = file };
            var doc = EventEditorDocument.Open(source);
            Assert.Throws<InvalidOperationException>(() => doc.Save(Custom, database));
            Assert.Throws<InvalidOperationException>(() => doc.Delete(Custom, database));
            var copy = doc.Copy(10001);
            copy.Save(Custom, database);
            database.Reload();
            Assert.IsFalse(database.Get(10001).AlwaysEnabled);
            Assert.AreEqual(json, IO.File.ReadAllText(file));
        }

        [Test]
        public void EffectsRequireTheCorrectActorType()
        {
            var draft = Sample();
            var stage = JObject.Parse("{Op:'Effect',Params:{Effects:[{Type:'CityChangeGovernor',Params:{CitySlot:'Town',Slot:'ActionForce'}}]}}");
            draft.Data["Stages"][0] = stage;
            var slots = (JArray)draft.Data["Slots"];
            slots.Add(JObject.Parse("{Key:'Town',Type:'City',Source:'PlayerMainCity'}"));
            slots.Add(JObject.Parse("{Key:'Lord',Type:'Person',Source:'ForceGovernor',ScopeSlot:'ActionForce'}"));
            Assert.Throws<ArgumentException>(() => draft.Save(Custom, database));
            stage["Params"]["Effects"][0]["Params"]["Slot"] = "Lord";
            draft.Save(Custom, database);
            Assert.AreEqual(1, database.Load());
        }

        [Test]
        public void ChoicePreviewFollowsLabelsWithoutSavingOrApplyingEffects()
        {
            var draft = Sample();
            draft.Data["Stages"] = JArray.Parse(@"[
                {Op:'Choice',Params:{Options:[{Text:'出发',Next:'go'},{Text:'留守'}]}},
                {Op:'End'}, {Op:'Label',Params:{Name:'go'}},
                {Op:'TalkWindow',Params:{Text:'全军出发！'}},
                {Op:'Effect',Params:{Effects:[{Type:'SetFlag',Params:{Flag:'go',Value:true}}]}},
                {Op:'End'}]");
            editor = UIEventEditor.Show();
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(UIEventEditor).GetMethod("Edit", flags).Invoke(editor, new object[] { draft });
            typeof(UIEventEditor).GetMethod("Render", flags).Invoke(editor, null);
            Click("预览");
            Click("出发");
            Assert.IsTrue(editor.GetComponentsInChildren<Text>().Any(x => x.text == "全军出发！"));
            Click("下一条");
            Assert.IsTrue(editor.GetComponentsInChildren<Text>().Any(x => x.text == "设置事件旗标"));
            Click("上一步");
            Click("上一步");
            Click("留守");
            Click("返回编辑");
            Assert.IsEmpty(IO.Directory.GetFiles(Folder));
        }

        [Test]
        public void TouchControlsCreateAndReorderAnEffect()
        {
            editor = UIEventEditor.Show();
            Click("新建事件");
            Enter("事件名称", "旗标测试");
            Click("演出");
            Click("＋ 添加演出指令");
            Click("旁白");
            Enter("文字内容", "汉室可兴。");
            Click("完成");
            Click("＋ 添加演出指令");
            Click("执行效果");
            Click("＋ 添加效果");
            Click("设置事件旗标");
            Enter("旗标名", "revival");
            Click("完成");
            Click("上移");
            Click("完成");
            Click("保存");
            Assert.AreEqual(1, database.Load());
            var stages = database.allEvents.Single().Stages;
            Assert.AreEqual(EventOpType.Effect, stages[0].Op);
            Assert.AreEqual("revival", (string)stages[0].GetArray("Effects")[0]["Params"]["Flag"]);
            Assert.AreEqual(EventOpType.TalkWindow, stages[1].Op);
        }

        string SampleImage()
        {
            string path = root + "/photo.png";
            var tex = new Texture2D(32, 32, TextureFormat.RGBA32, false);
            try
            {
                for (int y = 0; y < tex.height; y++)
                    for (int x = 0; x < tex.width; x++)
                        tex.SetPixel(x, y, y < 16 ? Color.green : x < 16 ? Color.red : Color.blue);
                tex.Apply();
                IO.File.WriteAllBytes(path, tex.EncodeToPNG());
                return path;
            }
            finally { UObject.DestroyImmediate(tex); }
        }

        void StartPicture(string stage)
        {
            editor = UIEventEditor.Show();
            Click("新建事件");
            Enter("事件名称", "插图测试");
            Click("演出");
            Click("＋ 添加演出指令");
            Click(stage);
        }

        [TestCase("图文演出", 1024, 768)]
        [TestCase("情报面板", 1024, 768)]
        [TestCase("人物特写", 1024, 768)]
        [TestCase("场景切换", 1280, 720)]
        public void AlbumCropMatchesPreviewAndRuntime(string stage, int width, int height)
        {
            var path = SampleImage();
            var original = IO.File.ReadAllBytes(path);
            StartPicture(stage);
            editor.ImagePicker = (success, cancel, error) => success(path);
            Click("从相册导入图片");
            var crop = editor.GetComponentInChildren<RawImage>();
            Assert.IsTrue(crop);
            Assert.AreEqual((float)width / height, crop.rectTransform.rect.width / crop.rectTransform.rect.height, .001f);
            Click("放大");
            var before = crop.uvRect;
            Assert.Less(before.width, 1);
            crop.GetComponent<UIPortraitEditor.PortraitViewportInput>().onDragDelta(Vector2.right * 25);
            Assert.Less(crop.uvRect.x, before.x);
            Click("重置");
            Click("镜像");
            Assert.Less(crop.uvRect.width, 0);
            Click("应用");
            var thumb = editor.GetComponentInChildren<RawImage>().texture;
            Assert.AreEqual(width, thumb.width);
            Assert.AreEqual(height, thumb.height);
            Assert.IsFalse(IO.Directory.Exists(Custom + "/Assets/EventPicture"));
            Click("编辑图片");
            Click("缩小");
            Click("取消");
            Assert.AreSame(thumb, editor.GetComponentInChildren<RawImage>().texture);
            Click("完成");
            Click("预览");
            var preview = editor.GetComponentInChildren<RawImage>();
            Assert.IsTrue(preview);
            Assert.AreEqual(width, preview.texture.width);
            Click("返回");
            Click("保存");
            Assert.AreEqual(1, database.Load());
            var step = database.allEvents.Single().Stages.First();
            var name = step.GetString("Image");
            Assert.AreEqual(IO.Path.GetFileName(name), name);
            string saved = Custom + "/Assets/EventPicture/" + name;
            Assert.IsTrue(IO.File.Exists(saved));
            CollectionAssert.AreEqual(original, IO.File.ReadAllBytes(path));
            var result = PortraitImageProcessor.LoadSourceTextureFromFile(saved, out string problem);
            Assert.IsTrue(result, problem);
            try
            {
                Assert.Greater(result.GetPixel(width / 4, height * 3 / 4).b, .95f);
                Assert.Greater(result.GetPixel(width * 3 / 4, height * 3 / 4).r, .95f);
                Assert.Greater(result.GetPixel(width / 4, height / 4).g, .95f);
            }
            finally { UObject.DestroyImmediate(result); }
            var loaded = EventArtwork.Load(name, -1, out var owned, step.Op == EventOpType.SceneChange);
            try
            {
                Assert.IsTrue(loaded);
                Assert.IsNull(owned);
                Assert.AreEqual(width, loaded.width);
                Assert.AreEqual(height, loaded.height);
            }
            finally
            {
                Sango.Loader.AssetStore.Instance.RemoveAssetsMatching(k => k.EndsWith(name, StringComparison.Ordinal));
                EventArtwork.Release(loaded);
            }
        }

        [Test]
        public void CancelledRemovedAndLatePhotosDoNotPersist()
        {
            string path = SampleImage();
            StartPicture("图文演出");
            Action<string> late = null;
            editor.ImagePicker = (success, cancel, error) => late = success;
            Click("从相册导入图片");
            Click("取消");
            late(path);
            Assert.IsNull(editor.GetComponentInChildren<RawImage>());
            editor.ImagePicker = (success, cancel, error) => success(path);
            Click("从相册导入图片");
            Click("取消");
            Assert.IsNull(editor.GetComponentInChildren<RawImage>());
            Click("从相册导入图片");
            Click("应用");
            editor.ImagePicker = (success, cancel, error) => cancel();
            Click("从相册换图");
            Assert.IsTrue(editor.GetComponentInChildren<RawImage>());
            Click("移除图片");
            Click("移除");
            Enter("标题", "文字保留");
            Click("完成");
            Click("保存");
            Assert.AreEqual(1, database.Load());
            Assert.IsNull(database.allEvents.Single().Stages[0].GetString("Image"));
            Assert.IsFalse(IO.Directory.Exists(Custom + "/Assets/EventPicture"));
            Assert.IsTrue(IO.File.Exists(path));
        }

        [Test]
        public void FailedSaveRollsBackImagesAndCopyRetainsDraft()
        {
            var draft = Sample();
            var step = JObject.Parse("{Op:'Picture',Params:{}}");
            draft.Data["Stages"][0] = step;
            var png = IO.File.ReadAllBytes(SampleImage());
            draft.AttachPicture((JObject)step["Params"], png);
            string name = (string)step["Params"]["Image"];
            string saved = Custom + "/Assets/EventPicture/" + name;
            var copy = draft.Copy(10001);
            IO.File.WriteAllText(Folder + "/event_10000.json", "[]");
            Assert.Throws<IO.IOException>(() => draft.Save(Custom, database));
            Assert.IsFalse(IO.File.Exists(saved));
            copy.Save(Custom, database);
            CollectionAssert.AreEqual(png, IO.File.ReadAllBytes(saved));
            database.Load();
            var reopened = EventEditorDocument.Open(database.Get(10001));
            reopened.AttachPicture((JObject)reopened.Data["Stages"][0]["Params"], png);
            reopened.Save(Custom, database);
            Assert.AreNotEqual(name, (string)reopened.Data["Stages"][0]["Params"]["Image"]);
            CollectionAssert.AreEqual(png, IO.File.ReadAllBytes(saved));
        }

        [Test]
        public void RealSubmenuCreatesEditsPreviewsSavesAndReopens()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/Assets/UI/Prefab/window_start_project.prefab");
            var window = UObject.Instantiate(prefab);
            try
            {
                var controller = window.GetComponent<UIStartProject>();
                var awake = typeof(UIStartProject).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance);
                awake.Invoke(controller, null);
                var menu = window.transform.Find("layout_1");
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)menu);
                var launcher = menu.Find("eventEditor").GetComponent<Button>();
                Assert.IsTrue(launcher.isActiveAndEnabled);
                Assert.AreEqual("事件编辑器", launcher.GetComponentInChildren<Text>().text);
                Assert.AreEqual(0, launcher.onClick.GetPersistentEventCount());
                Assert.AreEqual(1, menu.GetComponentsInChildren<Button>().Count(b => b.name == "eventEditor"));
                launcher.onClick.Invoke();
                editor = Resources.FindObjectsOfTypeAll<UIEventEditor>().Single();
                Click("新建事件");
                Enter("事件名称", "军报");
                Click("触发");
                Click("触发时机");
                Click("月初");
                Click("条件");
                Click("＋ 添加条件");
                Click("随机概率");
                Click("完成");
                Click("演出");
                Click("＋ 添加演出指令");
                Click("旁白");
                Enter("文字内容", "军报已至。");
                Click("完成");
                Click("预览");
                Assert.IsTrue(editor.GetComponentsInChildren<Text>().Any(t => t.text == "军报已至。"));
                Click("下一条");
                Click("返回编辑");
                Click("保存");
                Assert.AreEqual(1, database.Reload());
                var entry = database.allEvents.Single();
                Assert.AreEqual("军报", entry.Name);
                Assert.AreEqual(EventTriggerKind.MonthStart, entry.Trigger.Kind);
                Assert.AreEqual("RandomChance", (string)entry.Conditions["Children"][0]["Type"]);
                Assert.AreEqual("军报已至。", entry.Stages[0].GetString("Text"));
                Assert.AreEqual(EventOpType.End, entry.Stages.Last().Op);
                Click("Item");
                Enter("事件名称", "草稿");
                Click("列表");
                Click("取消");
                Click("列表");
                Click("放弃修改");
                Click("退出");
                Assert.IsFalse(editor);
                Assert.AreEqual("军报", (string)EventEditorDocument.Open(entry).Data["Name"]);
            }
            finally { UObject.DestroyImmediate(window); }
        }
    }
}
