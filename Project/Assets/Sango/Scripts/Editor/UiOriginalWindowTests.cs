using System;
using System.Collections.Generic;
using NUnit.Framework;
using Sango.UI;
using Sango.UI.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using IO = System.IO;
using Node = Sango.UI.JsonWindowLayout.Node;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class UiOriginalWindowTests
    {
        [Test]
        public void CatalogMatchesAll117PrefabsAndUneditedWindowsHaveNoPatch()
        {
            var paths = JsonWindowExporter.SourceFiles();
            Assert.AreEqual(117, paths.Length);
            CollectionAssert.AreEquivalent(Array.ConvertAll(paths, p => IO.Path.GetFileNameWithoutExtension(p)),
                UiOriginalWindow.Names);
            foreach (string path in paths)
            {
                string name = IO.Path.GetFileNameWithoutExtension(path);
                Assert.IsTrue(UiOriginalWindow.Contains(name), name);
                Assert.IsNotEmpty(UiOriginalWindow.Title(name), name);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var tree = prefab.GetComponentsInChildren<Transform>(true);
                var window = new UiOriginalWindow(name);
                Assert.AreEqual(tree.Length, window.Document.Count, name);
                Assert.IsFalse(window.Document.Dirty, name);
                var routes = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < tree.Length; ++i)
                {
                    if (!window.IsOriginal(i) || window.Source(i) != tree[i] || !routes.Add(window.PathAt(i)))
                        Assert.Fail($"{name}[{i}] 原始节点与路径对应关系错误");
                }
                Assert.IsEmpty(window.Export().nodes, name);
            }
        }

        // 用重开的文档构造无游戏逻辑的预览，另从原预制件构建运行时实例，保持未激活，不触发游戏事件。
        static void Rebuild(UiOriginalWindow window, JsonWindowLayout patch,
            Action<RectTransform[], GameObject, GameObject> verify)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{JsonWindowExporter.Source}/{window.Name}.prefab");
            var host = new GameObject("UiOriginalPreviewTest", typeof(RectTransform));
            GameObject live = null;
            try
            {
                var frame = (RectTransform)host.transform;
                frame.sizeDelta = new Vector2(1600, 900);
                var preview = window.BuildPreview(frame);
                Assert.AreEqual(window.Document.Count, preview.Length);
                Assert.IsFalse(preview[0].GetComponent<CanvasGroup>().blocksRaycasts);
                Assert.IsEmpty(preview[0].GetComponentsInChildren<UGUIWindow>(true));
                foreach (var button in preview[0].GetComponentsInChildren<Button>(true))
                    Assert.AreEqual(0, button.onClick.GetPersistentEventCount(), button.name);
                live = patch.Build(window.Name, null, prefab);
                Assert.IsFalse(live.activeSelf);
                verify(preview, live, prefab);
            }
            finally
            {
                if (live) UObject.DestroyImmediate(live);
                UObject.DestroyImmediate(host);
            }
        }

        static void VerifyButtonEvents(GameObject prefab, GameObject live)
        {
            var sources = prefab.GetComponentsInChildren<Button>(true);
            var copies = live.GetComponentsInChildren<Button>(true);
            Assert.AreEqual(sources.Length, copies.Length);
            int linked = 0;
            for (int i = 0; i < sources.Length; ++i)
            {
                var original = sources[i].onClick;
                var copy = copies[i].onClick;
                Assert.AreEqual(original.GetPersistentEventCount(), copy.GetPersistentEventCount(), sources[i].name);
                for (int j = 0; j < original.GetPersistentEventCount(); ++j)
                {
                    Assert.AreEqual(original.GetPersistentMethodName(j), copy.GetPersistentMethodName(j));
                    if (!(original.GetPersistentTarget(j) is Component controller) ||
                        !controller.transform.IsChildOf(prefab.transform)) continue;
                    var target = copy.GetPersistentTarget(j) as Component;
                    Assert.IsTrue(target && target.transform.IsChildOf(live.transform));
                    Assert.AreEqual(controller.GetType(), target.GetType());
                    ++linked;
                }
            }
            Assert.Greater(linked, 0, "需要保留指向本窗口控制器的按钮事件");
        }

        [TestCase("window_start")]
        [TestCase("window_start_project")]
        [TestCase("window_choice")]
        public void TextSizeAndPositionRoundTripWithoutLosingButtonEvents(string name)
        {
            var original = new UiOriginalWindow(name);
            var doc = original.Document;
            int index = -1;
            for (int i = 1; i < doc.Count; ++i)
            {
                var t = original.Source(i);
                if (t.TryGetComponent<Text>(out _) && !t.parent.GetComponent<LayoutGroup>())
                {
                    index = i;
                    break;
                }
            }
            Assert.Greater(index, 0, "没有可自由布局的文字");
            var label = original.Source(index).GetComponent<Text>();
            string oldText = label.text;
            int size = label.fontSize + 3;
            var oldPosition = label.rectTransform.anchoredPosition3D;
            var moved = oldPosition + new Vector3(19, -9, 0);
            const string changed = "工坊测试";
            doc.Edit(index, n =>
            {
                n.text = changed;
                n.fontSize = size;
                n.pos = new[] { moved.x, moved.y, moved.z };
            });
            var patch = JsonWindowLayout.Parse(original.Export().ToJson());
            Assert.AreEqual("patch", patch.mode);
            Assert.AreEqual(1, patch.nodes.Length);
            Assert.AreEqual(original.PathAt(index), patch.nodes[0].path);
            Assert.IsNull(patch.nodes[0].kind);
            Assert.IsNull(patch.nodes[0].name);
            Assert.IsNull(patch.nodes[0].click);
            var reopened = new UiOriginalWindow(name, patch);
            Assert.AreEqual(patch.ToJson(), reopened.Export().ToJson());
            Rebuild(reopened, patch, (preview, live, prefab) =>
            {
                void Check(Transform t)
                {
                    var text = t.GetComponent<Text>();
                    Assert.AreEqual(changed, text.text);
                    Assert.AreEqual(size, text.fontSize);
                    Assert.Less((moved - text.rectTransform.anchoredPosition3D).sqrMagnitude, .0001f);
                }
                Check(preview[index]);
                Check(live.GetComponentsInChildren<Transform>(true)[index]);
                VerifyButtonEvents(prefab, live);
            });
            Assert.AreEqual(oldText, label.text);
            Assert.AreEqual(oldPosition, label.rectTransform.anchoredPosition3D);
            reopened.Reset(index);
            Assert.IsEmpty(reopened.Export().nodes);
            Assert.IsTrue(reopened.Document.Undo());
            Assert.AreEqual(patch.ToJson(), reopened.Export().ToJson());
        }

        [Test]
        public void AddedPanelRoutesNestedControlsThroughTheWidgetContent()
        {
            const string name = "window_choice";
            var original = new UiOriginalWindow(name);
            var doc = original.Document;
            int outer = doc.Add(new Node { kind = "ui.panel", name = "Outer" }, 0);
            int inner = doc.Add(new Node { kind = "ui.panel", name = "Inner" }, outer);
            int title = doc.Add(new Node { kind = "ui.label", name = "Title", text = "初始" }, inner);
            var initial = new UiOriginalWindow(name, JsonWindowLayout.Parse(original.Export().ToJson()));
            Assert.IsFalse(initial.IsOriginal(title));
            Assert.AreEqual(inner, initial.Document.Nodes[title].parent);
            initial.Document.Edit(title, n => n.text = "重开后修改");
            var patch = JsonWindowLayout.Parse(initial.Export().ToJson());
            Assert.AreEqual(3, patch.nodes.Length);
            Assert.AreEqual("Outer/Content/Inner", patch.nodes[2].path);
            var reopened = new UiOriginalWindow(name, patch);
            Rebuild(reopened, patch, (preview, live, prefab) =>
            {
                Assert.AreEqual("重开后修改", preview[title].GetComponent<JsonWidget>().caption.text);
                var runtimeTitle = live.transform.Find("Outer/Content/Inner/Content/Title");
                Assert.AreEqual("重开后修改", runtimeTitle.GetComponent<JsonWidget>().caption.text);
                Assert.IsFalse(prefab.transform.Find("Outer"));
                VerifyButtonEvents(prefab, live);
            });
        }

        [Test]
        public void IndexedPathTargetsOnlyTheSecondDuplicateAndItsNewChildren()
        {
            const string name = "window_game";
            var original = new UiOriginalWindow(name);
            var doc = original.Document;
            var firstByParent = new Dictionary<Transform, int>();
            int first = -1, second = -1;
            for (int i = 1; i < doc.Count; ++i)
            {
                var t = original.Source(i);
                if (t.name != "endTurn") continue;
                if (firstByParent.TryGetValue(t.parent, out first)) { second = i; break; }
                firstByParent.Add(t.parent, i);
            }
            Assert.Greater(second, first, "游戏窗口需要包含两个同级 endTurn");
            string route = original.PathAt(second);
            StringAssert.StartsWith("#", original.PathAt(first));
            StringAssert.StartsWith("#", route);
            Assert.AreNotEqual(original.PathAt(first), route);
            bool visible = original.Source(second).gameObject.activeSelf;
            doc.Edit(second, n => n.active = !visible);
            int panel = doc.Add(new Node { kind = "ui.panel", name = "Extra" }, second);
            int label = doc.Add(new Node { kind = "ui.label", name = "Hint", text = "第二项" }, panel);
            var patch = JsonWindowLayout.Parse(original.Export().ToJson());
            Assert.AreEqual(route, patch.nodes[0].path);
            Assert.AreEqual(route, patch.nodes[1].path);
            StringAssert.StartsWith(route + "/", patch.nodes[2].path);
            var reopened = new UiOriginalWindow(name, patch);
            Assert.AreEqual(patch.ToJson(), reopened.Export().ToJson());
            Rebuild(reopened, patch, (preview, live, prefab) =>
            {
                var all = live.GetComponentsInChildren<Transform>(true);
                Assert.AreEqual(original.Source(first).gameObject.activeSelf, all[first].gameObject.activeSelf);
                Assert.IsFalse(all[first].Find("Extra"));
                Assert.AreEqual(!visible, all[second].gameObject.activeSelf);
                Assert.AreEqual(!visible, preview[second].gameObject.activeSelf);
                Assert.AreEqual("第二项", preview[label].GetComponent<JsonWidget>().caption.text);
                Assert.AreEqual("第二项", all[second].Find("Extra/Content/Hint").GetComponent<JsonWidget>().caption.text);
            });
        }

        [Test]
        public void OriginalHierarchyAndEventWiringCannotBeEdited()
        {
            const string name = "window_choice";
            var original = new UiOriginalWindow(name);
            var doc = original.Document;
            doc.Edit(1, n => n.name = "Unbound");
            Assert.Throws<InvalidOperationException>(() => original.Export());
            Assert.IsTrue(doc.Undo());
            doc.Delete(new[] { 1 });
            Assert.Throws<InvalidOperationException>(() => original.Export());
            Assert.IsTrue(doc.Undo());
            Assert.IsEmpty(original.Export().nodes);
            var unsafePatch = new JsonWindowLayout
            {
                version = 1, mode = "patch",
                nodes = new[] { new Node { path = original.PathAt(1), click = "close" } }
            };
            Assert.Throws<InvalidOperationException>(() => new UiOriginalWindow(name, unsafePatch));
        }
    }
}
