using System;
using System.Reflection;
using NUnit.Framework;
using Sango.UI;
using UnityEngine;
using UnityEngine.UI;
using IO = System.IO;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class UiOriginalEditorTests
    {
        const string Header = "Header/Actions/";
        const string Dialog = "Modal/Dialog/";
        const string Props = "Inspector/Properties/Content/";
        const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        string root;
        UiDesignStore store;
        UiDesigner editor;
        T Member<T>(string name) => (T)typeof(UiDesigner).GetField(name, Private).GetValue(editor);
        T Part<T>(string path) where T : Component => editor.transform.Find(path).GetComponent<T>();
        void Click(string path)
        {
            var button = Part<Button>(path);
            Assert.IsTrue(button && button.isActiveAndEnabled && button.interactable, path);
            button.onClick.Invoke();
        }

        [SetUp]
        public void Begin()
        {
            Assert.IsEmpty(Resources.FindObjectsOfTypeAll<UiDesigner>());
            root = IO.Path.Combine(IO.Path.GetTempPath(), "OriginalEditor-" + Guid.NewGuid().ToString("N"));
            store = new UiDesignStore(root);
            editor = UiDesigner.Show(store);
        }

        [TearDown]
        public void End()
        {
            if (editor) UObject.DestroyImmediate(editor.gameObject);
            if (root != null && IO.Directory.Exists(root)) IO.Directory.Delete(root, true);
        }

        void OpenTitle()
        {
            Click(Header + "原版窗口");
            Part<InputField>(Dialog + "Search").text = "标题页";
            Click(Dialog + "Original0");
            Assert.AreEqual("window_start", Member<UiOriginalWindow>("original").Name);
        }

        void Select(int i) => typeof(UiDesigner).GetMethod("Select", Private).Invoke(editor, new object[] { i, false });

        [Test]
        public void OriginalEditCompareSaveReopenResetAndRestoreKeepsLauncher()
        {
            store.SaveWindow("window_mod_test_title", editor.Document.Layout);
            OpenTitle();
            var original = Member<UiOriginalWindow>("original");
            int index = -1;
            for (int i = 1; i < original.Document.Count; i++)
                if (original.Source(i).TryGetComponent<Text>(out var text) && text.text == "项目") { index = i; break; }
            Assert.Greater(index, 0);
            Select(index);
            Assert.IsFalse(Part<Button>("Canvas/Toolbar/删除").interactable);
            Assert.IsFalse(editor.transform.Find(Props + "名称"));
            var input = Part<InputField>(Props + "内容");
            input.text = "项目说明";
            input.onEndEdit.Invoke(input.text);
            Assert.AreEqual(1, original.Export().nodes.Length);
            Assert.AreEqual("项目", original.Source(index).GetComponent<Text>().text);
            Assert.AreEqual("项目说明", Member<RectTransform[]>("views")[index].GetComponent<Text>().text);
            Click(Header + "交互预览");
            Click(Dialog + "查看原版");
            var paper = Part<RectTransform>(Dialog + "Screen/Preview");
            Assert.IsEmpty(paper.GetComponentsInChildren<UGUIWindow>(true));
            Assert.IsTrue(Array.Exists(paper.GetComponentsInChildren<Text>(), t => t.text == "项目"));
            Click(Dialog + "查看修改");
            Assert.IsTrue(Array.Exists(paper.GetComponentsInChildren<Text>(), t => t.text == "项目说明"));
            Click(Dialog + "返回编辑");
            Click(Header + "保存为模组");
            Click(Dialog + "确认保存");
            Assert.IsFalse(editor.Document.Dirty);
            OpenTitle();
            Select(index);
            Assert.AreEqual("项目说明", Part<InputField>(Props + "内容").text);
            Click(Props + "还原本项");
            Assert.AreEqual("项目", Part<InputField>(Props + "内容").text);
            Click(Header + "撤销");
            Assert.AreEqual("项目说明", Part<InputField>(Props + "内容").text);
            Click(Header + "保存为模组");
            Click(Dialog + "恢复原版");
            Click(Dialog + "确认恢复");
            Assert.IsNull(store.OpenPatch("window_start"));
            Assert.IsTrue(store.ListWindows()[0].TitleButton);
            Assert.IsEmpty(Member<UiOriginalWindow>("original").Export().nodes);
            Click(Header + "新建");
            Assert.IsNull(Member<UiOriginalWindow>("original"));
            Assert.AreEqual("保存为模组", Part<Text>(Header + "保存为模组/Label").text);
        }

        [Test]
        public void NewControlsRemainEditableWithoutChangingNativeBindings()
        {
            OpenTitle();
            int count = editor.Document.Count;
            Part<InputField>("Library/Filter").text = "ui.buttonBlue";
            Click("Library/Tool0");
            Assert.AreEqual(count + 1, editor.Document.Count);
            Assert.IsTrue(Part<Button>("Canvas/Toolbar/删除").interactable);
            Part<InputField>(Props + "点击动作").onEndEdit.Invoke("open:window_mod_sample");
            Click(Header + "保存为模组");
            Click(Dialog + "确认保存");
            OpenTitle();
            var original = Member<UiOriginalWindow>("original");
            Assert.IsFalse(original.IsOriginal(count));
            var patch = original.Export();
            Assert.AreEqual(1, patch.nodes.Length);
            Assert.AreEqual("open:window_mod_sample", patch.nodes[0].click);
            Select(count);
            Click("Canvas/Toolbar/删除");
            Assert.AreEqual(count, editor.Document.Count);
            Assert.IsEmpty(original.Export().nodes);
        }

        [Test]
        public void EditingBackToPrefabValuesDropsTheDeltaAndOnlyChangedFieldsRemain()
        {
            OpenTitle();
            var model = Member<UiOriginalWindow>("original");
            var doc = model.Document;
            int index = -1;
            for (int i = 0; i < doc.Count; ++i)
                if (model.PathAt(i) == "layout/edit") { index = i; break; }
            Assert.Greater(index, 0);
            var source = (RectTransform)model.Source(index);
            var image = source.GetComponent<Image>();
            doc.Edit(index, n =>
            {
                n.CaptureTransform(source);
                n.color = "#" + ColorUtility.ToHtmlStringRGBA(image.color);
                n.raycast = image.raycastTarget;
                n.interactable = source.GetComponent<Button>().interactable;
            });
            Assert.IsEmpty(model.Export().nodes);
            doc.SetVisible(index, false);
            var patch = model.Export();
            Assert.AreEqual(1, patch.nodes.Length);
            Assert.AreEqual("layout/edit", patch.nodes[0].path);
            Assert.AreEqual(false, patch.nodes[0].active);
            Assert.IsNull(patch.nodes[0].pos);
            Assert.IsNull(patch.nodes[0].color);
            Assert.IsNull(patch.nodes[0].size);
            doc.SetVisible(index, true);
            Assert.IsEmpty(model.Export().nodes);
        }

        [Test]
        public void EveryOriginalPreviewCanBeBuiltWithoutAnActiveGameController()
        {
            int total = 0;
            var host = new GameObject("Isolated original preview", typeof(RectTransform));
            try
            {
                var rect = (RectTransform)host.transform;
                rect.sizeDelta = new Vector2(1600, 900);
                foreach (var name in UiOriginalWindow.Names)
                {
                    var original = new UiOriginalWindow(name);
                    var preview = original.BuildPreview(rect);
                    Assert.AreEqual(original.Document.Count, preview.Length, name);
                    Assert.IsEmpty(preview[0].GetComponentsInChildren<UGUIWindow>(true), name);
                    Assert.IsEmpty(preview[0].GetComponentsInChildren<GraphicRaycaster>(true), name);
                    Assert.IsEmpty(preview[0].GetComponentsInChildren<JsonWindowButton>(true), name);
                    if (name == "window_start")
                    {
                        var project = (RectTransform)preview[0].Find("layout/edit");
                        var quit = (RectTransform)preview[0].Find("layout/quit");
                        Assert.Greater(project.localPosition.y - quit.localPosition.y, 45);
                    }
                    total += preview.Length;
                    UObject.DestroyImmediate(preview[0].gameObject);
                }
            }
            finally { UObject.DestroyImmediate(host); }
            TestContext.WriteLine($"{UiOriginalWindow.Names.Count} isolated previews, {total} mapped nodes");
        }
    }
}
