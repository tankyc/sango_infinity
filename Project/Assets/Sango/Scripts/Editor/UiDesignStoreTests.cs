using System;
using NUnit.Framework;
using Sango.UI;
using UnityEngine;
using UnityEngine.UI;
using IO = System.IO;
using Node = Sango.UI.JsonWindowLayout.Node;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class UiDesignStoreTests
    {
        const string First = "window_mod_first";
        const string Second = "window_mod_second";
        string root;
        UiDesignStore store;
        string Title => IO.Path.Combine(store.ModDirectory, "UI", "Windows", "window_start.json");

        [SetUp]
        public void SetUp()
        {
            root = IO.Path.Combine(IO.Path.GetTempPath(), "UiDesignStore-" + Guid.NewGuid().ToString("N"));
            store = new UiDesignStore(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (IO.Directory.Exists(root)) IO.Directory.Delete(root, true);
        }

        static JsonWindowLayout Design(string caption = "标题") => new JsonWindowLayout
        {
            version = 1, mode = "create", nodes = new[]
            {
                new Node { name = "Original", kind = "panel" },
                new Node { name = "Caption", kind = "text", text = caption, parent = 0 }
            }
        };

        [Test]
        public void SavedModLoadsViaWindowCatalogAndCanReopenWithoutOriginalSession()
        {
            Assert.IsEmpty(store.ListWindows());
            Assert.IsFalse(IO.Directory.Exists(root));
            var design = Design();
            string path = store.SaveWindow(First, design, label: "武将簿");
            Assert.AreEqual("Original", design.nodes[0].name);
            var mod = new Mod.ModManager().LoadMod(store.ModDirectory);
            Assert.AreEqual(UiDesignStore.ModId, mod.Id);
            Assert.AreEqual(UiDesignStore.ModName, mod.Name);
            Assert.IsFalse(IO.File.Exists(IO.Path.Combine(root, "modList.txt")));
            var next = new UiDesignStore(root);
            var entries = next.ListWindows();
            Assert.AreEqual(1, entries.Count);
            Assert.IsTrue(entries[0].IsMine && entries[0].TitleButton);
            Assert.AreEqual("武将簿", entries[0].Label);
            var copy = next.Open(entries[0]);
            Assert.AreEqual(First, copy.nodes[0].name);
            copy.nodes[1].text = "已修改";
            Assert.AreEqual(path, next.SaveWindow(First, copy, true, entries[0].Label));

            var catalog = new JsonWindowCatalog();
            catalog.AddRoot(store.ModDirectory);
            Assert.IsTrue(catalog.Contains("window_start"));
            var go = catalog.Create(First);
            try
            {
                Assert.IsNotNull(go);
                Assert.AreEqual("已修改", go.transform.Find("Caption").GetComponent<Text>().text);
            }
            finally { if (go) UObject.DestroyImmediate(go); }
        }

        [Test]
        public void TitlePatchBuildsOneScrollingListAndRestoresDisabledEntry()
        {
            store.SaveWindow(First, Design(), true, "第一个");
            float singleHeight = JsonWindowLayout.Parse(IO.File.ReadAllText(Title)).nodes[0].size[1];
            for (int i = 0; i < 8; i++) store.SaveWindow("window_mod_extra" + i, Design());
            store.SaveWindow(Second, Design(), true, "第二个");
            store.SaveWindow(Second, Design(), false, "已隐藏");
            var entry = store.ListWindows().Find(e => e.Name == Second);
            Assert.IsFalse(entry.TitleButton);
            Assert.AreEqual("已隐藏", entry.Label);
            var patch = JsonWindowLayout.Parse(IO.File.ReadAllText(Title));
            Assert.AreEqual("patch", patch.mode);
            var source = new GameObject("source", typeof(RectTransform));
            GameObject start = null;
            try
            {
                start = patch.Build("window_start", null, source);
                var menu = start.GetComponentInChildren<ScrollRect>(true);
                var rect = (RectTransform)menu.transform;
                Assert.AreEqual(1, start.transform.childCount);
                Assert.AreEqual(new Vector2(0, .5f), rect.pivot);
                Assert.AreEqual(rect.pivot, rect.anchorMin);
                Assert.AreEqual(rect.pivot, rect.anchorMax);
                Assert.AreEqual(new Vector2(44, 0), rect.anchoredPosition);
                Assert.LessOrEqual(rect.sizeDelta.x, 300);
                Assert.LessOrEqual(rect.sizeDelta.y, 280);
                Assert.Less(singleHeight, rect.sizeDelta.y);
                Assert.AreEqual(10, menu.content.childCount);
                var action = menu.content.Find(First).GetComponent<JsonWindowButton>();
                Assert.IsTrue(action.gameObject.activeSelf);
                Assert.AreEqual(First, action.target);
                Assert.IsFalse(menu.content.Find(Second).gameObject.activeSelf);
            }
            finally
            {
                if (start) UObject.DestroyImmediate(start);
                UObject.DestroyImmediate(source);
            }
        }

        [Test]
        public void TemplatesAreSeparateFromWindowsAndRequireOpeningToOverwrite()
        {
            string path = store.SaveTemplate("组合_中文-2", Design());
            var next = new UiDesignStore(root);
            Assert.IsEmpty(next.ListWindows());
            Assert.IsFalse(IO.File.Exists(Title));
            var item = next.ListTemplates()[0];
            Assert.IsTrue(item.IsTemplate && item.IsMine);
            Assert.Throws<IO.IOException>(() => next.SaveTemplate(item.Name, Design("改")));
            var opened = next.Open(item);
            Assert.AreEqual("Original", opened.nodes[0].name);
            next.SaveTemplate(item.Name, Design("改"));
            Assert.AreEqual("改", JsonWindowLayout.Parse(IO.File.ReadAllText(path)).nodes[1].text);
            Assert.Throws<IO.IOException>(() => store.SaveTemplate(item.Name, opened));
        }

        string CreateMod(string folder, string id)
        {
            string path = IO.Path.Combine(root, folder);
            IO.Directory.CreateDirectory(path);
            IO.File.WriteAllText(IO.Path.Combine(path, "mod.info"), $"id={id}\nname=外部模组\n");
            return path;
        }

        [Test]
        public void OnlyValidInstalledCreateDesignsAreListedAndCopiesNeverReplaceTheSource()
        {
            string folder = IO.Path.Combine(CreateMod("External", "demo"), "UI", "Windows");
            IO.Directory.CreateDirectory(folder);
            string raw = Design().ToJson(), path = IO.Path.Combine(folder, First + ".json");
            IO.File.WriteAllText(path, raw);
            IO.File.WriteAllText(IO.Path.Combine(folder, "window_mod_broken.json"), "{");
            IO.File.WriteAllText(IO.Path.Combine(folder, "window_mod_patch.json"),
                "{\"version\":1,\"mode\":\"patch\",\"nodes\":[{\"path\":\"\"}]}");
            var stray = IO.Path.Combine(root, "NotAMod", "UI", "Windows");
            IO.Directory.CreateDirectory(stray);
            IO.File.WriteAllText(IO.Path.Combine(stray, Second + ".json"), raw);
            var entries = store.ListWindows();
            Assert.AreEqual(1, entries.Count);
            Assert.IsFalse(entries[0].IsMine);
            Assert.AreEqual("外部模组", entries[0].Source);
            var copy = store.Open(entries[0]);
            copy.nodes[1].text = "改";
            Assert.Throws<IO.IOException>(() => store.SaveWindow(First, copy));
            string saved = store.SaveWindow(Second, copy, false);
            Assert.AreEqual(raw, IO.File.ReadAllText(path));
            Assert.AreEqual("改", JsonWindowLayout.Parse(IO.File.ReadAllText(saved)).nodes[1].text);
            Assert.IsFalse(IO.File.Exists(Title));
            Assert.IsTrue(store.ListWindows()[0].IsMine);
        }

        [Test]
        public void NewSessionOrExternalEditPreventsOverwrite()
        {
            string file = store.SaveWindow(First, Design());
            store.BeginNew();
            Assert.Throws<IO.IOException>(() => store.SaveWindow(First, Design("覆盖")));
            store.Open(store.ListWindows()[0]);
            string external = Design("外部修改").ToJson();
            IO.File.WriteAllText(file, external);
            Assert.Throws<IO.IOException>(() => store.SaveWindow(First, Design("再改")));
            Assert.AreEqual(external, IO.File.ReadAllText(file));
            store.Open(store.ListWindows()[0]);
            IO.File.WriteAllText(Title, "手写补丁");
            Assert.Throws<IO.IOException>(() => store.SaveWindow(First, Design("改")));
            Assert.AreEqual(external, IO.File.ReadAllText(file));
            Assert.AreEqual("手写补丁", IO.File.ReadAllText(Title));
            Assert.AreEqual("外部修改", store.Open(store.ListWindows()[0]).nodes[1].text);
        }

        [Test]
        public void ForeignModWithSameDirectoryOrIdIsLeftUntouched()
        {
            string other = CreateMod("Other", UiDesignStore.ModId);
            Assert.Throws<IO.IOException>(() => store.SaveWindow(First, Design()));
            Assert.IsFalse(IO.Directory.Exists(store.ModDirectory));
            Assert.IsTrue(IO.Directory.Exists(other));
            IO.File.WriteAllText(IO.Path.Combine(other, "mod.info"), "id=other");
            string reserved = CreateMod("UiDesigner", UiDesignStore.ModId);
            Assert.Throws<IO.IOException>(() => store.SaveTemplate("不可覆盖", Design()));
            Assert.IsFalse(IO.Directory.Exists(IO.Path.Combine(reserved, "UI")));
        }

        [Test]
        public void RejectsInvalidNamesMalformedLayoutsAndOversizeUtf8BeforeCreatingMod()
        {
            foreach (var name in new[] { "window_mod_manager", "window_mod_", "window_start", "window_mod_../bad", "window_mod_bad\\x" })
                Assert.Throws<IO.InvalidDataException>(() => store.SaveWindow(name, Design()), name);
            foreach (var name in new[] { @"..\拒绝", "C:/拒绝", "x.json", "/tmp/x", "NUL", "lpt1", "Com5" })
                Assert.Throws<IO.InvalidDataException>(() => store.SaveTemplate(name, Design()), name);
            var invalid = Design();
            invalid.nodes[1].parent = 1;
            Assert.Throws<IO.InvalidDataException>(() => store.SaveWindow(First, invalid));
            Assert.Throws<IO.InvalidDataException>(() =>
                store.SaveWindow(Second, Design(new string('字', JsonWindowLayout.MaxBytes / 3 + 1))));
            Assert.IsFalse(IO.Directory.Exists(root));
        }
    }
}
