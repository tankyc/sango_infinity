using System;
using System.Reflection;
using NUnit.Framework;
using Sango.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using IO = System.IO;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class UiDesignerTests
    {
        const string Header = "Header/Actions/";
        const string Toolbar = "Canvas/Toolbar/";
        const string Dialog = "Modal/Dialog/";
        const string Preview = Dialog + "Screen/Preview";
        string root;
        UiDesignStore store;
        UiDesigner editor;

        [SetUp]
        public void SetUp()
        {
            Assert.IsFalse(Application.isPlaying);
            Assert.IsEmpty(Resources.FindObjectsOfTypeAll<UiDesigner>(), "请先关闭已打开的工坊");
            root = IO.Path.Combine(IO.Path.GetTempPath(), "UiDesigner-" + Guid.NewGuid().ToString("N"));
            store = new UiDesignStore(root);
            editor = UiDesigner.Show(store);
        }

        [TearDown]
        public void TearDown()
        {
            if (editor) UObject.DestroyImmediate(editor.gameObject);
            if (root != null && IO.Directory.Exists(root)) IO.Directory.Delete(root, true);
        }

        T Part<T>(string path) where T : Component
        {
            var child = editor.transform.Find(path);
            Assert.IsTrue(child, path);
            var part = child.GetComponent<T>();
            Assert.IsTrue(part, path);
            return part;
        }

        RectTransform[] Views => (RectTransform[])typeof(UiDesigner)
            .GetField("views", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(editor);

        static void Click(Button button)
        {
            Assert.IsTrue(button.isActiveAndEnabled && button.IsInteractable(), button.name);
            button.onClick.Invoke();
        }

        void Click(string path) => Click(Part<Button>(path));

        [TestCase("Awake")]
        [TestCase("EnsurePortraitEditorButton")]
        public void ProjectSubmenuOpensDesignerAfterPortraitWithoutCopyingAddPerson(string setup)
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Mods/Content/Assets/UI/Prefab/window_start_project.prefab");
            UiDesigner.Install((RectTransform)prefab.transform);
            Assert.IsFalse(prefab.transform.Find("layout_1/UiDesignerLauncher"));

            var window = UObject.Instantiate(prefab);
            try
            {
                var menu = (RectTransform)window.transform.Find("layout_1");
                var originalButtons = menu.GetComponentsInChildren<Button>();
                var addPerson = menu.Find("addPerson").GetComponent<Button>();
                int originalClicks = 0;
                addPerson.onClick.AddListener(() => ++originalClicks);

                // EditMode 不依赖 Unity 的 Awake 调度，同时覆盖自动安装和已创建肖像入口后的安装。
                var controller = window.GetComponent<UIStartProject>();
                typeof(UIStartProject).GetMethod(setup, BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(controller, null);
                if (setup != "Awake") UiDesigner.Install((RectTransform)window.transform);
                Assert.IsTrue(menu.Find("UiDesignerLauncher"));
                int count = menu.childCount;
                UiDesigner.Install((RectTransform)window.transform);
                Assert.AreEqual(count, menu.childCount);
                Assert.IsFalse(window.transform.Find("UiDesignerLauncher"));
                Assert.IsFalse(prefab.transform.Find("layout_1/UiDesignerLauncher"));

                LayoutRebuilder.ForceRebuildLayoutImmediate(menu);
                foreach (var existing in originalButtons) Assert.IsTrue(existing.gameObject.activeInHierarchy, existing.name);
                var portrait = menu.Find("portraitEditor");
                Assert.AreEqual("肖像编辑", portrait.GetComponentInChildren<Text>().text);
                var entry = (RectTransform)menu.Find("UiDesignerLauncher");
                Assert.AreEqual(portrait.GetSiblingIndex() + 1, entry.GetSiblingIndex());
                float previousBottom = float.PositiveInfinity;
                foreach (RectTransform row in menu)
                {
                    if (!row.gameObject.activeSelf || !row.GetComponent<Button>()) continue;
                    Assert.LessOrEqual(row.localPosition.y + row.rect.yMax, previousBottom + .01f, row.name);
                    previousBottom = row.localPosition.y + row.rect.yMin;
                }

                var launcher = entry.GetComponent<Button>();
                Assert.IsTrue(launcher.image.raycastTarget);
                if (launcher.TryGetComponent<CanvasGroup>(out var group)) Assert.IsTrue(group.blocksRaycasts);
                Assert.AreEqual(((RectTransform)addPerson.transform).sizeDelta, entry.sizeDelta);
                Assert.AreEqual(addPerson.image.sprite, launcher.image.sprite);
                Assert.AreEqual(addPerson.transition, launcher.transition);
                Assert.AreEqual(addPerson.spriteState, launcher.spriteState);
                var original = addPerson.GetComponentInChildren<Text>();
                var label = launcher.GetComponentInChildren<Text>();
                Assert.AreEqual("界面工坊", label.text);
                Assert.AreEqual(original.font, label.font);
                Assert.AreEqual(original.fontSize, label.fontSize);
                Assert.AreEqual(original.material, label.material);
                Assert.AreEqual(original.GetComponent<TextOutline>().m_OutlineWidth,
                    label.GetComponent<TextOutline>().m_OutlineWidth);
                Assert.AreEqual(0, launcher.onClick.GetPersistentEventCount());
                Assert.IsFalse(launcher.GetComponent<JsonWindowButton>());
                Assert.AreEqual(nameof(UIStartProject.OnAddPerson), addPerson.onClick.GetPersistentMethodName(0));
                Assert.AreSame(controller, addPerson.onClick.GetPersistentTarget(0));

                // 必须由点击真正创建工坊，不能由 SetUp 已有的单例让空回调也通过。
                UObject.DestroyImmediate(editor.gameObject);
                var path = typeof(Sango.Path).GetProperty(nameof(Sango.Path.ModRootPath));
                string previous = Sango.Path.ModRootPath;
                try
                {
                    path.SetValue(null, root);
                    Click(launcher);
                    editor = UObject.FindObjectOfType<UiDesigner>();
                    Assert.IsTrue(editor);
                    Assert.AreEqual("window_mod_report", editor.Document.Nodes[0].name);
                    Assert.AreEqual(0, originalClicks);
                    Assert.IsFalse(IO.Directory.Exists(root));
                }
                finally { path.SetValue(null, previous); }
            }
            finally { UObject.DestroyImmediate(window); }
        }

        [Test]
        public void MainMenuAndWindowsWithoutProjectLayoutDoNotReceiveLauncher()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Mods/Content/Assets/UI/Prefab/window_start.prefab");
            var title = UObject.Instantiate(prefab);
            var empty = new GameObject("window_start_project", typeof(RectTransform), typeof(UIStartProject));
            try
            {
                var menu = title.transform.Find("layout");
                int count = menu.childCount;
                UiDesigner.Install((RectTransform)title.transform);
                UiDesigner.Install((RectTransform)empty.transform);
                Assert.AreEqual(0, empty.transform.childCount);
                Assert.AreEqual(count, menu.childCount);
                Assert.IsFalse(Array.Exists(title.GetComponentsInChildren<Button>(true),
                    button => button.name == "UiDesignerLauncher"));
                Assert.AreEqual(nameof(UIStart.OpenProject),
                    menu.Find("edit").GetComponent<Button>().onClick.GetPersistentMethodName(0));
                Assert.AreEqual(nameof(UIStart.QuitGame),
                    menu.Find("quit").GetComponent<Button>().onClick.GetPersistentMethodName(0));
            }
            finally
            {
                UObject.DestroyImmediate(empty);
                UObject.DestroyImmediate(title);
            }
        }

        [Test]
        public void ReportPreviewClosesWithoutEnteringGame()
        {
            var doc = editor.Document;
            Assert.AreEqual("window_mod_report", doc.Nodes[0].name);
            Assert.AreEqual(doc.Count, Views.Length);
            Assert.IsFalse(Views[0].GetComponent<CanvasGroup>().blocksRaycasts);
            Assert.IsTrue(Views[Array.FindIndex(doc.Nodes, n => n.name == "SeasonIcon")].GetComponent<Image>().sprite);
            Click(Header + "交互预览");
            var preview = Part<RectTransform>(Preview);
            Assert.IsEmpty(preview.GetComponentsInChildren<UGUIWindow>(true));
            Assert.IsEmpty(preview.GetComponentsInChildren<GraphicRaycaster>(true));
            Assert.IsEmpty(preview.GetComponentsInChildren<JsonWindowButton>(true));
            Click(Array.Find(preview.GetComponentsInChildren<Button>(), b => b.name == "Back"));
            Assert.IsFalse(editor.transform.Find("Modal"));
            Assert.AreSame(doc, editor.Document);
            Assert.IsFalse(doc.Dirty);
            Assert.IsFalse(IO.Directory.Exists(root));
        }

        [Test]
        public void NewSaveOpenAndRebuildUseOnlyTheInjectedModDirectory()
        {
            const string key = "window_mod_editor_test";
            Click(Header + "新建");
            Assert.AreEqual(3, editor.Document.Count);
            Click(Toolbar + "靠左");
            float left = Views[1].anchoredPosition.x;
            Assert.Less(left, 0);
            Assert.IsTrue(editor.Document.Dirty);
            Click(Header + "保存为模组");
            Part<InputField>(Dialog + "FileName").text = key;
            Part<InputField>(Dialog + "MenuLabel").text = "测试入口";
            Click(Dialog + "保存");
            Assert.IsFalse(editor.transform.Find("Modal"));
            Assert.IsFalse(editor.Document.Dirty);
            var entry = store.ListWindows()[0];
            Assert.AreEqual(key, entry.Name);
            Assert.IsTrue(entry.TitleButton);
            Assert.AreEqual("测试入口", entry.Label);

            Click(Header + "新建");
            Assert.AreEqual(0, Views[1].anchoredPosition.x);
            Click(Header + "打开");
            var rows = Part<RectTransform>(Dialog + "Windows/Content").GetComponentsInChildren<Button>();
            Click(Array.Find(rows, b => b.name.EndsWith(key, StringComparison.Ordinal)));
            Assert.AreEqual(key, editor.Document.Nodes[0].name);
            Assert.AreEqual(left, Views[1].anchoredPosition.x);
            Assert.IsFalse(editor.Document.Dirty);
            Assert.IsFalse(editor.Document.CanUndo);

            var catalog = new JsonWindowCatalog();
            catalog.AddRoot(store.ModDirectory);
            var rebuilt = catalog.Create(key);
            try
            {
                Assert.IsTrue(rebuilt);
                Assert.AreEqual(left, ((RectTransform)rebuilt.transform.Find("Window")).anchoredPosition.x);
                var close = rebuilt.GetComponentInChildren<JsonWindowButton>(true);
                Assert.AreEqual("Back", close.name);
                Assert.IsEmpty(close.target ?? "");
            }
            finally { if (rebuilt) UObject.DestroyImmediate(rebuilt); }
            Click(Header + "退出");
            Assert.IsFalse(editor);
        }

        [Test]
        public void PointerDragSnapsOnCanvasAndCommitsOneStepThenToolbarEditsSelectedNode()
        {
            Click(Header + "新建");
            var doc = editor.Document;
            var viewport = Part<RectTransform>("Canvas/Viewport");
            // 固定编辑区大小，避免测试机器的 Game 视图过小导致按钮在遮罩外。
            viewport.anchorMin = viewport.anchorMax = new Vector2(.5f, .5f);
            viewport.sizeDelta = new Vector2(900, 620);
            viewport.anchoredPosition = Vector2.zero;
            Click("Canvas/Zoom/适配");
            var pointer = viewport.GetComponent<UiDesignPointer>();
            var back = Views[2];
            var center = back.TransformPoint(back.rect.center);
            var e = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(null, center)
            };
            pointer.OnPointerDown(e);
            pointer.OnBeginDrag(e);
            e.position = RectTransformUtility.WorldToScreenPoint(null, center + back.parent.TransformVector(new Vector3(25, 34)));
            pointer.OnDrag(e);
            Assert.AreEqual(new Vector2(24, -176), back.anchoredPosition);
            Assert.IsFalse(doc.Dirty, "拖动过程只移动画布，不写文档");
            pointer.OnEndDrag(e);
            Assert.IsTrue(doc.Dirty);
            Assert.AreEqual(24, doc.Nodes[2].pos[0]);
            Assert.AreEqual(-176, doc.Nodes[2].pos[1]);
            Click(Header + "撤销");
            Assert.IsFalse(doc.CanUndo);
            Assert.AreEqual(new Vector2(0, -210), Views[2].anchoredPosition);
            Click(Header + "重做");
            Assert.AreEqual(new Vector2(24, -176), Views[2].anchoredPosition);
            Click(Toolbar + "水平居中");
            Assert.AreEqual(0, Views[2].anchoredPosition.x, .001f);
            Assert.AreEqual(-176, Views[2].anchoredPosition.y);
            Click(Toolbar + "复制");
            Assert.AreEqual(4, doc.Count);
            Assert.AreEqual("ui.confirm", doc.Nodes[3].kind);
            Assert.AreNotEqual(doc.Nodes[2].name, doc.Nodes[3].name);
            int duplicate = doc.IdAt(3);
            Click(Toolbar + "删除");
            Assert.AreEqual(3, doc.Count);
            Assert.AreEqual(-1, doc.IndexOfId(duplicate));
            Click(Header + "撤销");
            Assert.AreEqual(3, doc.IndexOfId(duplicate));
            Assert.AreEqual(4, Views.Length);
        }

        [Test]
        public void PreviewInterceptsOpenAndDiscardRequiresExplicitConfirmation()
        {
            Click(Header + "新建");
            editor.Document.Edit(2, n => n.click = "open:window_mod_preview_test");
            Click(Header + "交互预览");
            var preview = Part<RectTransform>(Preview);
            Assert.IsEmpty(preview.GetComponentsInChildren<JsonWindowButton>(true));
            Click(preview.GetComponentInChildren<Button>());
            var text = Part<RectTransform>("Modal/Dialog").GetComponentsInChildren<Text>();
            Assert.IsTrue(Array.Exists(text, t => t.text.Contains("open:window_mod_preview_test")));
            Click(Dialog + "返回编辑");
            Click(Header + "新建");
            Click(Dialog + "取消");
            Assert.IsTrue(editor.Document.Dirty);
            Assert.AreEqual("open:window_mod_preview_test", editor.Document.Nodes[2].click);
            Click(Header + "退出");
            Click(Dialog + "放弃并继续");
            Assert.IsFalse(editor);
            Assert.IsFalse(IO.Directory.Exists(root));
        }
    }
}
