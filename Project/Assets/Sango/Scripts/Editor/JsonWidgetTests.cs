using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Sango.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Node = Sango.UI.JsonWindowLayout.Node;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public class JsonWidgetTests
    {
        const string WindowName = "window_mod_widgets";
        static string Demo => System.IO.Path.GetFullPath("../Data/JSON-UI/JsonUiDemo");

        [Test]
        public void PaletteResolvesOnlyCleanTemplatesAndPreviewsRoundTrip()
        {
            var ids = new HashSet<string>();
            var parent = new GameObject("Preview", typeof(RectTransform));
            parent.SetActive(false);
            try
            {
                foreach (var item in JsonWidgetLibrary.Items)
                {
                    Assert.IsTrue(ids.Add(item.Id));
                    var asset = Resources.Load<GameObject>(item.Resource);
                    Assert.IsTrue(asset, item.Id);
                    Assert.IsFalse(asset.activeSelf);
                    var template = asset.GetComponent<JsonWidget>();
                    Assert.AreEqual(item.Id, template.kind);
                    Assert.AreEqual(new Vector2(item.Width, item.Height), ((RectTransform)asset.transform).sizeDelta);
                    Assert.AreEqual(template.nodeCount, asset.GetComponentsInChildren<Transform>(true).Length);
                    Assert.AreEqual((item.Fields & WidgetFields.Children) != 0, template.content != null);
                    Assert.AreEqual((item.Fields & WidgetFields.Image) != 0, template.image != null, item.Id);
                    Assert.AreEqual((item.Fields & WidgetFields.Text) != 0, template.caption != null, item.Id);
                    Assert.AreEqual((item.Fields & WidgetFields.Detail) != 0, template.detail != null, item.Id);
                    Assert.AreEqual((item.Fields & WidgetFields.Texture) != 0, template.portrait != null, item.Id);
                    Assert.AreEqual((item.Fields & WidgetFields.Interactable) != 0, template.control != null, item.Id);
                    foreach (var component in asset.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        Assert.IsTrue(component, item.Id);
                        Assert.IsTrue(component is JsonWidget || component.GetType().Assembly == typeof(Button).Assembly,
                            $"{item.Id} 有非 UGUI 脚本 {component}");
                        using var serialized = new SerializedObject(component);
                        var prop = serialized.GetIterator();
                        while (prop.Next(true))
                            if (prop.isArray && prop.propertyPath.EndsWith(".m_PersistentCalls.m_Calls"))
                                Assert.AreEqual(0, prop.arraySize, $"{item.Id} {prop.propertyPath}");
                    }

                    var node = item.NewNode("Widget");
                    if ((item.Fields & WidgetFields.Click) != 0) node.click = "close";
                    if ((item.Fields & WidgetFields.Outline) != 0)
                    {
                        node.outline = "TextOutline";
                        node.outlineWidth = 1.25f;
                    }
                    var preview = JsonWidgetLibrary.Preview(node, (RectTransform)parent.transform);
                    Assert.IsFalse(preview.GetComponent<CanvasGroup>().blocksRaycasts);
                    Assert.IsFalse(preview.GetComponent<JsonWindowButton>());
                    Assert.IsFalse(preview.GetComponent<UGUIWindow>());
                    ((RectTransform)preview.transform).anchoredPosition = new Vector2(41, -9);
                    if (preview.caption && !(preview.control is InputField)) preview.caption.text = "编辑后";
                    preview.Capture(node);
                    var draft = new JsonWindowLayout
                    {
                        version = 1, mode = "create", nodes = new[] { new Node { name = WindowName }, node }
                    };
                    var restored = JsonWindowLayout.Parse(draft.ToJson()).Build(WindowName);
                    try
                    {
                        var instance = restored.transform.GetChild(0).GetComponent<JsonWidget>();
                        Assert.AreEqual(item.Id, instance.kind);
                        Assert.AreEqual(new Vector2(41, -9), ((RectTransform)instance.transform).anchoredPosition);
                        Assert.AreEqual(template.nodeCount, instance.GetComponentsInChildren<Transform>(true).Length);
                        Assert.AreNotSame(preview, instance);
                        if (instance.caption && !(instance.control is InputField))
                            Assert.AreEqual("编辑后", instance.caption.text);
                        if (node.click != null) Assert.IsTrue(instance.GetComponent<JsonWindowButton>());
                        if ((item.Fields & WidgetFields.Outline) != 0)
                        {
                            Assert.AreEqual("TextOutline", node.outline);
                            foreach (var label in instance.GetComponentsInChildren<Text>(true))
                            {
                                Assert.IsTrue(label.GetComponent<TextOutline>(), item.Id);
                                Assert.AreEqual(1.25f, label.GetComponent<TextOutline>().m_OutlineWidth);
                                Assert.AreSame(TextOutline.SharedMaterial, label.material);
                            }
                        }
                    }
                    finally { UObject.DestroyImmediate(restored); }
                }
            }
            finally { UObject.DestroyImmediate(parent); }
        }

        [Test]
        public void DemoCoversAllKindsAndPreservesNestedControlReferences()
        {
            var catalog = new JsonWindowCatalog();
            catalog.AddRoot(Demo);
            catalog.Prefetch(WindowName);
            var root = catalog.Create(WindowName);
            Assert.IsTrue(root);
            try
            {
                var items = new Dictionary<string, JsonWidget>();
                var kinds = new HashSet<string>();
                foreach (var widget in root.GetComponentsInChildren<JsonWidget>(true))
                {
                    items.Add(widget.name, widget);
                    kinds.Add(widget.kind);
                }
                var styles = catalog.Create("window_mod_styles");
                Assert.IsTrue(styles);
                try
                {
                    foreach (var style in styles.GetComponentsInChildren<JsonWidget>(true)) kinds.Add(style.kind);
                    foreach (var item in JsonWidgetLibrary.Items) Assert.IsTrue(kinds.Contains(item.Id), item.Id);
                    var grid = styles.GetComponentInChildren<GridLayoutGroup>(true);
                    Assert.AreEqual(new Vector2(210, 37), grid.cellSize);
                    Assert.AreEqual(4, grid.constraintCount);
                    Assert.AreEqual(GridLayoutGroup.Constraint.FixedColumnCount, grid.constraint);
                    Assert.AreEqual(14, styles.GetComponentInChildren<ScrollRect>(true).content.GetComponent<VerticalLayoutGroup>().padding.left);
                }
                finally { UObject.DestroyImmediate(styles); }
                var dropdown = (Dropdown)items["Formation"].control;
                Assert.AreEqual("雁行阵", dropdown.captionText.text);
                Assert.AreEqual(3, dropdown.options.Count);
                Assert.IsTrue(dropdown.template.IsChildOf(dropdown.transform));
                Assert.IsTrue(((Toggle)items["Auto"].control).isOn);
                Assert.AreEqual(.62f, ((Slider)items["Limit"].control).value);
                Assert.AreEqual(.82f, items["Morale"].fill.fillAmount);
                Assert.AreEqual("3,600", items["Gold"].detail.text);
                Assert.AreEqual("5200", ((InputField)items["Count"].control).text);
                Assert.AreEqual("输入部队名称", ((Text)((InputField)items["Edit"].control).placeholder).text);
                Assert.IsTrue(items["Avatar"].portrait.texture);
                Assert.AreSame(items["Cities"].GetComponent<ScrollRect>().content, items["Qiao"].transform.parent);
                Assert.AreSame(items["Window"].content, items["Groups"].transform.parent);
            }
            finally { UObject.DestroyImmediate(root); }
        }

        [Test]
        public void PreviewMapsLogicalNodesAndNeverRegistersAnInteractiveWindow()
        {
            var parent = new GameObject("Design", typeof(RectTransform), typeof(Canvas));
            try
            {
                var json = File.ReadAllText(System.IO.Path.Combine(Demo, "UI/Windows/" + WindowName + ".json"));
                var document = JsonWindowLayout.Parse(json);
                var views = document.BuildPreview((RectTransform)parent.transform);
                var root = views[0];
                Assert.AreEqual(document.nodes.Length, views.Length);
                for (int i = 0; i < views.Length; ++i)
                    Assert.AreEqual(document.nodes[i].name, views[i].name);
                Assert.IsTrue(root.gameObject.activeSelf);
                Assert.AreSame(parent.transform, root.parent);
                Assert.IsFalse(root.GetComponentInChildren<Canvas>(true));
                Assert.IsFalse(root.GetComponentInChildren<GraphicRaycaster>(true));
                Assert.IsFalse(root.GetComponentInChildren<UGUIWindow>(true));
                Assert.IsFalse(root.GetComponentInChildren<JsonWindowButton>(true));
                Assert.IsTrue(root.GetComponent<CanvasGroup>().interactable);
                Assert.IsFalse(root.GetComponent<CanvasGroup>().blocksRaycasts);
                var index = System.Array.FindIndex(document.nodes, n => n.name == "Formation");
                var item = views[index].GetComponent<JsonWidget>();
                ((Dropdown)item.control).SetValueWithoutNotify(2);
                item.Capture(document.nodes[index]);
                var saved = JsonWindowLayout.Parse(document.ToJson());
                Assert.AreEqual(document.nodes.Length, saved.nodes.Length);
                Assert.AreEqual(2, saved.nodes[index].selected);
                Assert.AreEqual(325, saved.nodes[0].order);
                Assert.AreEqual("open:window_mod_styles", saved.nodes[views.Length - 1].click);
                JsonWidgetLibrary.TryGet("ui.confirm", out var entry);
                var patch = new JsonWindowLayout { version = 1, mode = "patch", nodes = new[] { entry.NewPatchNode("Ok", "Panel") } };
                var parsed = JsonWindowLayout.Parse(patch.ToJson());
                Assert.AreEqual("Panel", parsed.nodes[0].path);
                Assert.Throws<InvalidDataException>(() => parsed.BuildPreview((RectTransform)parent.transform));
            }
            finally { UObject.DestroyImmediate(parent); }
        }

        [Test]
        public void PatchAddsStyledButtonAndEditsItsLabelWithoutSourceCallbacks()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/Assets/UI/Prefab/window_dialog5.prefab");
            var layout = JsonWindowLayout.Parse(@"{""version"":1,""mode"":""patch"",""nodes"":[
                {""path"":"""",""name"":""Panel"",""kind"":""ui.panel""},
                {""path"":""Panel"",""name"":""Back"",""kind"":""ui.confirm"",""click"":""close""},
                {""path"":""Panel/Content/Back"",""text"":""返回"",""fontSize"":24}]}");
            var root = layout.Build(prefab.name, null, prefab);
            try
            {
                var button = root.transform.Find("Panel/Content/Back").GetComponent<JsonWidget>();
                Assert.AreEqual("返回", button.caption.text);
                Assert.AreEqual(24, button.caption.fontSize);
                Assert.AreEqual(0, ((Button)button.control).onClick.GetPersistentEventCount());
                Assert.AreEqual(1, root.transform.Find("bg").GetComponent<Button>().onClick.GetPersistentEventCount());
                Assert.IsNull(prefab.transform.Find("Panel"));
            }
            finally { UObject.DestroyImmediate(root); }
        }

        [TestCase(@"""kind"":""ui.../window_game""")]
        [TestCase(@"""kind"":""Assets/UI/Prefab/window_game.prefab""")]
        [TestCase(@"""kind"":""ui.slider"",""value"":1.2")]
        [TestCase(@"""kind"":""ui.slider"",""click"":""close""")]
        [TestCase(@"""kind"":""ui.check"",""placeholder"":""text""")]
        [TestCase(@"""kind"":""ui.label""},{""name"":""Child"",""parent"":1")]
        [TestCase(@"""kind"":""ui.slider"",""value"":0.3,""value"":0.1")]
        [TestCase(@"""kind"":""ui.dropdown"",""options"":[]")]
        [TestCase(@"""kind"":""ui.dropdown"",""options"":[""a""],""selected"":1")]
        public void InvalidWidgetDataIsRejectedBeforeInstantiation(string fields)
        {
            Assert.Throws<InvalidDataException>(() => JsonWindowLayout.Parse(
                @"{""version"":1,""mode"":""create"",""nodes"":[{""name"":""root""},{""name"":""w"",""parent"":0," + fields + "}]}"));
        }

        [Test]
        public void ExpandedHierarchyLimitIncludesPrefabChildren()
        {
            var parent = new GameObject("Preview", typeof(RectTransform));
            parent.SetActive(false);
            try
            {
                for (int i = 0; i < JsonWindowLayout.MaxNodes - 2; i++)
                    new GameObject().transform.SetParent(parent.transform, false);
                var patch = JsonWindowLayout.Parse(@"{""version"":1,""mode"":""patch"",""nodes"":[
                    {""path"":"""",""name"":""TooMany"",""kind"":""ui.dropdown""}]}");
                Assert.Throws<InvalidDataException>(() => patch.Build("cap", null, parent));
                Assert.IsNull(parent.transform.Find("TooMany"));
            }
            finally { UObject.DestroyImmediate(parent); }
        }

        [Test]
        public void DragAndPaletteLookupDoNotAllocateOrRebuild()
        {
            var parent = new GameObject("Preview", typeof(RectTransform));
            parent.SetActive(false);
            var recorder = UnityEngine.Profiling.Recorder.Get("GC.Alloc");
            recorder.enabled = false;
            recorder.FilterToCurrentThread();
            try
            {
                JsonWidgetLibrary.TryGet("ui.button", out var item);
                var view = JsonWidgetLibrary.Preview(item.NewNode("Button"), (RectTransform)parent.transform);
                var rect = (RectTransform)view.transform;
                rect.anchoredPosition = Vector2.zero;
                recorder.enabled = true;
                System.GC.KeepAlive(new byte[64]);
                recorder.enabled = false;
                Assert.Greater(recorder.sampleBlockCount, 0);
                var timer = System.Diagnostics.Stopwatch.StartNew();
                recorder.enabled = true;
                for (int i = 0; i < 10000; ++i)
                {
                    JsonWidgetLibrary.TryGet("ui.button", out _);
                    rect.anchoredPosition = new Vector2(i % 600, i % 360);
                }
                recorder.enabled = false;
                timer.Stop();
                Assert.AreEqual(0, recorder.sampleBlockCount);
                Assert.AreEqual(1, parent.transform.childCount);
                TestContext.WriteLine($"10000 lookups + moves: {timer.Elapsed.TotalMilliseconds:F3} ms, 0 GC.Alloc");
            }
            finally
            {
                recorder.enabled = false;
                recorder.CollectFromAllThreads();
                UObject.DestroyImmediate(parent);
            }
        }
    }
}
