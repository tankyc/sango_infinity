using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Sango.UI;
using Sango.UI.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using IO = System.IO;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class JsonWindowTests
    {
        static string Demo => IO.Path.GetFullPath("../Data/JSON-UI/JsonUiDemo");
        static GameObject Prefab(string name) =>
            AssetDatabase.LoadAssetAtPath<GameObject>($"{JsonWindowExporter.Source}/{name}.prefab");

        static readonly Regex Reference = new Regex(@"\{""instanceID"":(-?\d+)\}");

        static void Compare(GameObject source, GameObject target)
        {
            var from = source.GetComponentsInChildren<Component>(true);
            var to = target.GetComponentsInChildren<Component>(true);
            Assert.AreEqual(from.Length, to.Length, source.name);
            var mapping = new Dictionary<int, int>();
            for (int i = 0; i < from.Length; ++i)
            {
                var a = from[i];
                var b = to[i];
                if (a.GetType() != b.GetType()) Assert.Fail($"{source.name}[{i}] {a} != {b}");
                mapping.Add(a.GetInstanceID(), b.GetInstanceID());
                if (a is Transform) mapping.Add(a.gameObject.GetInstanceID(), b.gameObject.GetInstanceID());
            }
            string Remap(Match match)
            {
                int id = int.Parse(match.Groups[1].Value);
                if (id == 0) return match.Value;
                if (!mapping.TryGetValue(id, out int mapped))
                    mapped = EditorUtility.InstanceIDToObject(id) ? id : 0;
                return "{\"instanceID\":" + mapped + "}";
            }
            for (int i = 0; i < from.Length; ++i)
            {
                Component a = from[i], b = to[i];
                if (a is Transform t)
                {
                    var u = (Transform)b;
                    if (t.name != u.name || t.gameObject.layer != u.gameObject.layer ||
                        (t.parent && (mapping[t.parent.GetInstanceID()] != u.parent.GetInstanceID() ||
                            t.GetSiblingIndex() != u.GetSiblingIndex() || t.gameObject.activeSelf != u.gameObject.activeSelf)) ||
                        t.localScale != u.localScale || Mathf.Abs(Quaternion.Dot(t.localRotation, u.localRotation)) < 0.99999f)
                        Assert.Fail($"{source.name}[{i}] 层级或变换不匹配 {t.name}");
                    if (t is RectTransform r)
                    {
                        var s = (RectTransform)u;
                        if (r.anchorMin != s.anchorMin || r.anchorMax != s.anchorMax || r.pivot != s.pivot ||
                            (r.sizeDelta - s.sizeDelta).sqrMagnitude > 1e-6f ||
                            (r.anchoredPosition3D - s.anchoredPosition3D).sqrMagnitude > 1e-6f)
                            Assert.Fail($"{source.name}[{i}] 布局不匹配 {t.name} {r.anchoredPosition3D} {s.anchoredPosition3D}");
                    }
                    else Assert.AreEqual(t.localPosition, u.localPosition);
                }
                if (a is Behaviour behaviour && behaviour.enabled != ((Behaviour)b).enabled)
                    Assert.Fail($"{source.name}[{i}] enabled {a}");
                if (a is MonoBehaviour)
                {
                    string expected = Reference.Replace(JsonUtility.ToJson(a), Remap);
                    string actual = JsonUtility.ToJson(b);
                    if (expected != actual) Assert.AreEqual(expected, actual, $"{source.name}[{i}] {a}");
                }
                if (a is Canvas c)
                {
                    var d = (Canvas)b;
                    Assert.AreEqual(c.overrideSorting, d.overrideSorting, source.name);
                    Assert.AreEqual(c.sortingLayerID, d.sortingLayerID, source.name);
                    Assert.AreEqual(c.sortingOrder, d.sortingOrder, source.name);
                    Assert.AreEqual(c.renderMode, d.renderMode, source.name);
                }
                if (a is Animation animation) Assert.AreEqual(animation.clip, ((Animation)b).clip);
                if (a is Animator animator) Assert.AreEqual(animator.runtimeAnimatorController, ((Animator)b).runtimeAnimatorController);
                if (a is CanvasRenderer cr && cr.cullTransparentMesh != ((CanvasRenderer)b).cullTransparentMesh)
                    Assert.Fail($"{source.name}[{i}] CanvasRenderer");
                if (a is CanvasGroup cg) Assert.AreEqual(cg.alpha, ((CanvasGroup)b).alpha);
            }
        }

        [Test]
        public void AllWindowsRoundTripWithoutSourcePrefab()
        {
            var paths = JsonWindowExporter.SourceFiles();
            int total = 0;
            Assert.IsNotEmpty(paths);
            foreach (string path in paths)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var layout = JsonWindowExporter.Capture(prefab, out var bindings);
                GameObject result = null;
                try
                {
                    var json = layout.ToJson();
                    Assert.LessOrEqual(System.Text.Encoding.UTF8.GetByteCount(json), JsonWindowLayout.MaxBytes);
                    result = JsonWindowLayout.Parse(json).Build(prefab.name, bindings);
                    Compare(prefab, result);
                    total += layout.nodes.Length;
                }
                finally
                {
                    if (result) UObject.DestroyImmediate(result);
                    UObject.DestroyImmediate(bindings);
                }
            }
            TestContext.WriteLine($"{paths.Length} windows, {total} nodes");
        }

        [Test]
        public void ShippedDialogHasLiveReferencesAndPersistentEvents()
        {
            const string name = "window_dialog5";
            var table = AssetDatabase.LoadAssetAtPath<JsonWindowBindings>($"{JsonWindowExporter.Destination}/{name}.asset");
            Assert.IsTrue(table);
            var path = $"../Build/Content/{JsonWindowCatalog.Folder}/{name}.json";
            var dialog = JsonWindowLayout.Parse(IO.File.ReadAllText(path)).Build(name, table);
            try
            {
                Compare(Prefab(name), dialog);
                var controller = dialog.GetComponent<UIDialog>();
                Assert.IsTrue(controller.content.transform.IsChildOf(dialog.transform));
                var click = dialog.transform.Find("bg").GetComponent<Button>().onClick;
                Assert.AreSame(controller, click.GetPersistentTarget(0));
                Assert.AreEqual(nameof(UIDialog.OnSure), click.GetPersistentMethodName(0));
            }
            finally { UObject.DestroyImmediate(dialog); }
        }

        [Test]
        public void RebuildOnLegacyPackageUsesLayoutAndRetainsButtonTargets()
        {
            var prefab = Prefab("window_dialog5");
            var layout = JsonWindowExporter.Capture(prefab, out var table);
            UObject.DestroyImmediate(table);
            layout.nodes[5].fontSize = 34;
            layout.nodes[5].pos = new float[] { 12, 34 };
            var go = JsonWindowLayout.Parse(layout.ToJson()).Build(prefab.name, null, prefab);
            try
            {
                var dialog = go.GetComponent<UIDialog>();
                Assert.AreEqual(34, dialog.content.fontSize);
                Assert.AreEqual(new Vector2(12, 34), dialog.content.rectTransform.anchoredPosition);
                Assert.AreSame(dialog, go.transform.Find("bg").GetComponent<Button>().onClick.GetPersistentTarget(0));
                Assert.AreNotEqual(34, prefab.GetComponent<UIDialog>().content.fontSize);
            }
            finally { UObject.DestroyImmediate(go); }
        }

        [Test]
        public void DemoPatchesStartWithoutMutatingOriginalAndBuildsNewWindow()
        {
            var catalog = new JsonWindowCatalog();
            catalog.AddRoot(Demo);
            var start = catalog.Create("window_start");
            var guide = catalog.Create("window_mod_guide");
            try
            {
                Assert.IsFalse(start.activeSelf);
                Assert.IsNotNull(start.GetComponent<UIStart>().thxNode);
                Assert.IsNull(Prefab("window_start").transform.Find("JsonHelp"));
                Assert.AreEqual("window_mod_guide", start.transform.Find("JsonHelp").GetComponent<JsonWindowButton>().target);
                Assert.IsTrue(guide.GetComponent<Canvas>().overrideSorting);
                Assert.IsTrue(guide.GetComponent<UGUIWindow>());
                var title = guide.transform.Find("Panel/Title").GetComponent<Text>();
                Assert.IsTrue(title.font);
                Assert.AreEqual("模组说明", title.text);
                Assert.IsTrue(guide.transform.Find("Panel/Back").GetComponent<Button>());
            }
            finally
            {
                UObject.DestroyImmediate(start);
                UObject.DestroyImmediate(guide);
            }
        }

        [Test]
        public void LayersCacheAndRollBackBrokenPatches()
        {
            string folder = IO.Path.Combine(Application.temporaryCachePath, "LayoutTest-" + Guid.NewGuid().ToString("N"));
            var catalog = new JsonWindowCatalog();
            catalog.AddRoot(Demo);
            void Add(string layer, string nodes)
            {
                var root = IO.Path.Combine(folder, layer);
                var dir = IO.Directory.CreateDirectory(IO.Path.Combine(root, JsonWindowCatalog.Folder));
                IO.File.WriteAllText(IO.Path.Combine(dir.FullName, "window_mod_guide.json"),
                    "{\"version\":1,\"mode\":\"patch\",\"nodes\":[" + nodes + "]}");
                catalog.AddRoot(root);
            }
            try
            {
                Add("first", @"{""path"":""Panel/Title"",""text"":""A"",""fontSize"":42}");
                Add("second", @"{""path"":""#0/0"",""text"":""B""}");
                Add("broken", @"{""path"":""Panel/Title"",""text"":""C""},{""path"":""Missing""}");
                LogAssert.Expect(LogType.Warning, new Regex(@"JSON UI.*broken.*Missing"));
                for (int i = 0; i < 2; ++i)
                {
                    var root = catalog.Create("window_mod_guide");
                    try
                    {
                        var label = root.transform.Find("Panel/Title").GetComponent<Text>();
                        Assert.AreEqual("B", label.text);
                        Assert.AreEqual(42, label.fontSize);
                    }
                    finally { UObject.DestroyImmediate(root); }
                    if (i == 0) IO.Directory.Delete(folder, true);
                }
            }
            finally { if (IO.Directory.Exists(folder)) IO.Directory.Delete(folder, true); }
        }

        [TestCase(@"{""name"":""../../bad""}")]
        [TestCase(@"{""name"":""n"",""parent"":0}")]
        [TestCase(@"{""name"":""n"",""pos"":[1]}")]
        [TestCase(@"{""name"":""n"",""sprite"":""../../bad.png""}")]
        [TestCase(@"{""name"":""n"",""click"":""System.IO.File""}")]
        [TestCase(@"{""name"":""n"",""click"":""open:window_mod_manager""}")]
        [TestCase(@"{""name"":""n"",""name"":""two""}")]
        [TestCase(@"{""name"":""n"",""script"":""UIStart""}")]
        public void InvalidNodesAreRejected(string node)
        {
            Assert.Catch(() => JsonWindowLayout.Parse("{\"version\":1,\"mode\":\"create\",\"nodes\":[" + node + "]}"));
        }

        static Window DemoWindows()
        {
            var windows = new Window();
            var mod = new Mod.Mod();
            typeof(Mod.Mod).GetProperty("ModDir").SetValue(mod, Demo);
            windows.ReloadLayouts(new List<Mod.Mod> { mod });
            return windows;
        }

        [Test]
        public void RepeatedSingletonLookupDoesNotAllocate()
        {
            var windows = DemoWindows();
            windows.PrefetchLayout("window_mod_guide");
            var window = windows.CreateWindow("window_mod_guide");
            try
            {
                Assert.IsTrue(window.ugui_instance.transform.Find("Panel/Title"));
                Assert.AreSame(window, windows.CreateWindow("window_mod_guide"));
                var timer = System.Diagnostics.Stopwatch.StartNew();
                var recorder = UnityEngine.Profiling.Recorder.Get("GC.Alloc");
                recorder.enabled = false;
                recorder.FilterToCurrentThread();
                try
                {
                    // 验证记录器确实工作，Mono 下 GetAllocatedBytesForCurrentThread 可能恒为零。
                    recorder.enabled = true;
                    GC.KeepAlive(new byte[64]);
                    recorder.enabled = false;
                    Assert.Greater(recorder.sampleBlockCount, 0);
                    const string key = "window_mod_guide";
                    timer.Restart();
                    recorder.enabled = true;
                    for (int i = 0; i < 10000; ++i) windows.CreateWindow(key);
                    recorder.enabled = false;
                    timer.Stop();
                    Assert.AreEqual(0, recorder.sampleBlockCount);
                    TestContext.WriteLine($"10000 lookups: {timer.Elapsed.TotalMilliseconds:F3} ms, 0 GC.Alloc");
                }
                finally
                {
                    recorder.enabled = false;
                    recorder.CollectFromAllThreads();
                }
            }
            finally { UObject.DestroyImmediate(window.ugui_instance.gameObject); }
        }

        [UnityTest]
        public System.Collections.IEnumerator PooledButtonsCloseAndReuseOnlyTheirOwnInstance()
        {
            yield return new EnterPlayMode();
            var root = new GameObject("JSON UI Test", typeof(RectTransform), typeof(Canvas));
            var previous = Core.Game.Instance.UIRoot;
            Core.Game.Instance.UIRoot = (RectTransform)root.transform;
            var windows = DemoWindows();
            var one = windows.CreateNewWindow("window_mod_guide");
            var two = windows.CreateNewWindow("window_mod_guide");
            one.Open();
            two.Open();
            var first = one.ugui_instance;
            var second = two.ugui_instance;
            var close = first.transform.Find("Panel/Back").GetComponent<Button>();
            close.onClick.Invoke();
            bool independent = !first.IsOpen && second.IsOpen;
            var three = windows.CreateNewWindow("window_mod_guide");
            three.Open();
            bool reused = three.ugui_instance == first && first.IsOpen;
            close.onClick.Invoke();
            two.Close();
            bool bothClosed = !first.IsOpen && !second.IsOpen;
            var gallery = windows.CreateWindow("window_mod_widgets");
            gallery.Open();
            var panel = gallery.ugui_instance.transform.Find("Window/Content");
            var dropdown = panel.Find("Controls/Content/Formation").GetComponent<Dropdown>();
            dropdown.value = 2;
            bool selected = dropdown.captionText.text == "锋矢阵";
            bool opened = gallery.ugui_instance.IsOpen;
            panel.Find("Buttons/Done").GetComponent<Button>().onClick.Invoke();
            bool galleryClosed = opened && !gallery.ugui_instance.IsOpen;
            var old = windows.CreateWindow("window_mod_guide");
            old.Open();
            windows.ReloadLayouts(null);
            bool keptOpen = windows.CreateWindow("window_mod_guide") == old;
            old.Close();
            bool disabled = windows.CreateWindow("window_mod_guide") == null;
            Core.Game.Instance.UIRoot = previous;
            UObject.Destroy(root);
            yield return new ExitPlayMode();
            Assert.IsTrue(independent && reused && bothClosed && keptOpen && disabled);
            Assert.IsTrue(selected && galleryClosed);
        }
    }
}
