using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using NUnit.Framework;
using Sango.UI;
using IO = System.IO;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class UiDesignerToolsTests
    {
        const string Props = "Inspector/Properties/Content/";
        const string Dialog = "Modal/Dialog/";
        const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        string root;
        UiDesignStore store;
        UiDesigner editor;
        UiDesignDocument Doc => editor.Document;
        RectTransform[] Views => (RectTransform[])typeof(UiDesigner).GetField("views", Private).GetValue(editor);
        T Part<T>(string path) where T : Component => editor.transform.Find(path).GetComponent<T>();
        void Click(string path) => Part<Button>(path).onClick.Invoke();
        void Input(string key, string value)
        {
            var field = Part<InputField>(Props + key);
            field.text = value;
            field.onEndEdit.Invoke(value);
        }

        [SetUp]
        public void Open()
        {
            Assert.IsEmpty(Resources.FindObjectsOfTypeAll<UiDesigner>());
            root = IO.Path.Combine(IO.Path.GetTempPath(), "DesignerTools-" + Guid.NewGuid().ToString("N"));
            store = new UiDesignStore(root);
            editor = UiDesigner.Show(store);
            Click("Header/Actions/新建");
        }

        [TearDown]
        public void Close()
        {
            if (editor) UObject.DestroyImmediate(editor.gameObject);
            if (root != null && IO.Directory.Exists(root)) IO.Directory.Delete(root, true);
        }

        [Test]
        public void ScreenFitButtonsEditUndoRedoAndRestoreTheOriginalRectangle()
        {
            typeof(UiDesigner).GetMethod("Select", Private).Invoke(editor, new object[] { 1, false });
            var before = Views[1].sizeDelta;
            Click(Props + "等高裁剪");
            Assert.AreEqual("height", Doc.Nodes[1].screenFit);
            Input("设计宽高0", "1920");
            Input("设计宽高1", "1080");
            Click(Props + "等宽裁剪");
            Assert.AreEqual("width", Doc.Nodes[1].screenFit);
            CollectionAssert.AreEqual(new[] {1920f,1080f}, Doc.Nodes[1].referenceSize);
            Assert.AreEqual(1600f/1920, Views[1].localScale.x, .001f);
            Click("Header/Actions/撤销");
            Assert.AreEqual("height", Doc.Nodes[1].screenFit);
            Click("Header/Actions/重做");
            Assert.AreEqual("width", Doc.Nodes[1].screenFit);
            Click(Props + "自动铺满");
            Assert.AreEqual("cover", Doc.Nodes[1].screenFit);
            Click(Props + "原始布局");
            Assert.IsNull(Doc.Nodes[1].screenFit);
            Assert.IsNull(Doc.Nodes[1].referenceSize);
            Assert.AreEqual(before, Views[1].sizeDelta);
            Assert.IsFalse(Views[1].GetComponent<UIFullScreenFit>());
        }

        [Test]
        public void AllToolsAreEditableAndAllElevenPartsCanBeSavedAndReused()
        {
            var filter = Part<InputField>("Library/Filter");
            foreach (var widget in JsonWidgetLibrary.Items)
            {
                filter.text = widget.Id;
                Click("Library/Tool0");
                Assert.AreEqual(widget.Id, Doc.Nodes[3].kind);
                Assert.AreEqual(widget.NewNode("test").size, Doc.Nodes[3].size);
                Assert.IsTrue(Part<Text>("Inspector/Text").text.Contains(widget.Title), widget.Id);
                Click("Header/Actions/撤销");
                typeof(UiDesigner).GetMethod("Select", Private).Invoke(editor, new object[] { 1, false });
            }
            Click("Library/组合模板");
            for (int i = 0; i < 11; i++)
            {
                Click("Library/Tool" + i);
                Assert.Greater(Doc.Count, 5);
                Assert.AreEqual(1, Doc.Nodes[3].parent);
                Assert.AreEqual(Vector2.zero, Views[3].anchoredPosition);
                if (i == 10) break;
                Click("Header/Actions/撤销");
                typeof(UiDesigner).GetMethod("Select", Private).Invoke(editor, new object[] { 1, false });
            }
            int count = Doc.Count;
            Click("Library/Hierarchy/LayerActions/存为模板");
            Part<InputField>(Dialog + "TemplateName").text = "我的计策";
            Click(Dialog + "保存模板");
            Assert.AreEqual(1, store.ListTemplates().Count);
            Click("Library/Tool0");
            Assert.AreEqual(count + count - 3, Doc.Count);
            Assert.AreEqual(Doc.Count, JsonWindowLayout.Parse(Doc.Layout.ToJson()).nodes.Length);
        }

        [Test]
        public void FieldsUpdateSingleViewsAndRebuildGridWithoutLosingStyles()
        {
            var window = Views[1];
            Input("内容", "测试标题");
            Input("位置0", "18");
            Input("位置1", "-45.5");
            Input("位置0", "0");
            Click(Props + "TextOutline");
            Input("描边宽度", "2.5");
            Assert.AreSame(window, Views[1]);
            Assert.AreEqual("测试标题", window.GetComponent<JsonWidget>().caption.text);
            Assert.AreEqual(2.5f, Doc.Nodes[1].outlineWidth);
            Assert.AreEqual(new Vector2(0, -45.5f), window.anchoredPosition);
            Click(Props + "网格");
            Input("列数", "3");
            Input("单元宽高0", "144");
            Input("单元宽高1", "48");
            var rebuilt = JsonWindowLayout.Parse(Doc.Layout.ToJson()).BuildPreview((RectTransform)editor.transform);
            var target = rebuilt[1].GetComponent<JsonWidget>();
            var grid = target.content.GetComponent<GridLayoutGroup>();
            Assert.AreEqual(3, grid.constraintCount);
            Assert.AreEqual(new Vector2(144, 48), grid.cellSize);
            Assert.AreEqual("测试标题", target.caption.text);
            Assert.AreEqual("TextOutline", Doc.Nodes[1].outline);
        }

        [Test]
        public void PickerReusesSlotsAndAppliesFamilyThenOnlyOneState()
        {
            Part<InputField>("Library/Filter").text = "ui.buttonBlue";
            Click("Library/Tool0");
            Click(Props + "选图");
            var slot = Part<Button>(Dialog + "AssetSlot0");
            Click(Dialog + "下一页");
            Click(Dialog + "九宫格");
            Assert.AreSame(slot, Part<Button>(Dialog + "AssetSlot0"));
            Click(Dialog + "按钮套图");
            Click(Dialog + "AssetDetails/应用整套按钮");
            var first = Doc.Nodes[3];
            Assert.IsNotEmpty(first.pressed);
            Assert.IsNotEmpty(first.disabled);
            Assert.IsNotEmpty(first.sprite);
            typeof(UiDesigner).GetMethod("PickAsset", Private).Invoke(editor, new object[] { 3, "pressed" });
            Part<InputField>(Dialog + "AssetSearch").text = "九宫格";
            Click(Dialog + "AssetDetails/应用为按下图");
            Assert.AreNotEqual(first.pressed, Doc.Nodes[3].pressed);
            Assert.AreEqual(first.disabled, Doc.Nodes[3].disabled);
            Assert.AreEqual(first.sprite, Doc.Nodes[3].sprite);
            Click("Header/Actions/撤销");
            Assert.AreEqual(first.pressed, Doc.Nodes[3].pressed);
        }

        [Test]
        public void CornerResizesAboutOppositeCornerAndContinuousDragStaysAllocationFree()
        {
            var viewport = Part<RectTransform>("Canvas/Viewport");
            viewport.anchorMin = viewport.anchorMax = new Vector2(.5f, .5f);
            viewport.sizeDelta = new Vector2(900, 620);
            viewport.anchoredPosition = Vector2.zero;
            Click("Canvas/Zoom/适配");
            var pointer = viewport.GetComponent<UiDesignPointer>();
            var window = Views[1];
            var start = window.TransformPoint(window.rect.max);
            var fixedPoint = window.TransformPoint(window.rect.min);
            var e = new PointerEventData(null)
            {
                position = RectTransformUtility.WorldToScreenPoint(null, start),
                button = PointerEventData.InputButton.Left
            };
            pointer.OnPointerDown(e);
            pointer.OnBeginDrag(e);
            var offset = (Vector2)window.parent.TransformVector(new Vector2(48, 32));
            var origin = e.position;
            e.position = origin + offset;
            pointer.OnDrag(e);
            Assert.AreEqual(new Vector2(1008, 632), window.sizeDelta);
            Assert.AreEqual(0, (fixedPoint - window.TransformPoint(window.rect.min)).magnitude, .01f);
            var recorder = UnityEngine.Profiling.Recorder.Get("GC.Alloc");
            recorder.enabled = false;
            recorder.FilterToCurrentThread();
            try
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                recorder.enabled = true;
                for (int i = 0; i < 1000; i++)
                {
                    e.position = origin + offset * (i % 2);
                    pointer.OnDrag(e);
                }
                recorder.enabled = false;
                timer.Stop();
                TestContext.WriteLine($"1000 corner drags: {timer.Elapsed.TotalMilliseconds:F3} ms, {recorder.sampleBlockCount} GC.Alloc");
                Assert.AreEqual(0, recorder.sampleBlockCount);
            }
            finally
            {
                recorder.enabled = false;
                recorder.CollectFromAllThreads();
            }
            Assert.IsFalse(Doc.Dirty);
            pointer.OnEndDrag(e);
            Assert.IsTrue(Doc.Dirty);
            Assert.AreEqual(new[] { 1008f, 632f }, Doc.Nodes[1].size);
            Assert.IsTrue(Doc.Undo());
            Assert.IsFalse(Doc.CanUndo);
        }
    }
}
