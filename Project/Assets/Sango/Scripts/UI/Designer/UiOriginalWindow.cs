using System;
using System.Collections.Generic;
using Sango.Loader;
using UnityEngine;
using UnityEngine.UI;
using Node = Sango.UI.JsonWindowLayout.Node;

namespace Sango.UI
{
    /// <summary>编辑原版窗口时，只在文档中保留节点身份与覆盖值。游戏仍由原预制件或组件表创建。</summary>
    public sealed partial class UiOriginalWindow
    {
        static class Catalog
        {
            internal static readonly Dictionary<string, string> Titles = new Dictionary<string, string>(StringComparer.Ordinal);
            internal static readonly IReadOnlyList<string> Names;
            static Catalog()
            {
                var text = Resources.Load<TextAsset>("JsonUI/OriginalWindows");
                if (!text) throw new InvalidOperationException("缺少原版窗口目录");
                var list = new List<string>();
                foreach (var line in text.text.Split(new[] { '\r','\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int tab = line.IndexOf('\t');
                    string key = line.Substring(0, tab);
                    Titles.Add(key, line.Substring(tab + 1));
                    list.Add(key);
                }
                Names = list.AsReadOnly();
            }
        }

        public static IReadOnlyList<string> Names => Catalog.Names;
        public static bool Contains(string name) => name != null && Catalog.Titles.ContainsKey(name);
        public static string Title(string name) => Catalog.Titles[name];

        public string Name { get; }
        public UiDesignDocument Document { get; }
        readonly Transform[] sources;
        readonly Node[] defaults;
        readonly string[] paths;
        readonly Dictionary<int, int> originals;
        readonly int[] ids;

        public UiOriginalWindow(string name, JsonWindowLayout patch = null)
        {
            if (!Contains(name)) throw new InvalidOperationException("未知原版窗口 " + name);
            Name = name;
            var prefab = ObjectLoader.LoadObject<GameObject>("Assets/UI/Prefab/" + name + ".prefab");
            if (!prefab) throw new InvalidOperationException("未能加载原版预制件 " + name);
            sources = prefab.GetComponentsInChildren<Transform>(true);
            if (sources.Length > JsonWindowLayout.MaxNodes) throw new InvalidOperationException("原版窗口节点过多");
            defaults = new Node[sources.Length];
            paths = new string[sources.Length];
            ids = new int[sources.Length];
            originals = new Dictionary<int, int>(sources.Length);
            var byTransform = new Dictionary<Transform, int>(sources.Length);
            var duplicate = new HashSet<Transform>();
            var seen = new Dictionary<string, Transform>(StringComparer.Ordinal);
            // 先标记同名节点，包含第一个同名兄弟，避免 Transform.Find 静默指向错误对象。
            foreach (var t in sources)
            {
                if (t.childCount < 2) continue;
                seen.Clear();
                for (int j = 0; j < t.childCount; j++)
                {
                    var child = t.GetChild(j);
                    if (seen.TryGetValue(child.name, out var other))
                    {
                        duplicate.Add(other);
                        duplicate.Add(child);
                    }
                    else seen.Add(child.name, child);
                }
            }

            for (int i = 0; i < sources.Length; i++)
            {
                var t = sources[i];
                byTransform.Add(t, i);
                int parent = i == 0 ? -1 : byTransform[t.parent];
                string label = t.name;
                string path = i == 0 ? "" : Join(paths[parent], label);
                if (i > 0 && (duplicate.Contains(t) || label.Contains("/") || string.IsNullOrWhiteSpace(label) ||
                    path[0] == '#' || path.Length > 2048))
                    path = IndexPath(t, sources[0]);
                paths[i] = path;
                if (string.IsNullOrWhiteSpace(label)) label = "节点 " + i;
                if (label.Length > 256) label = label.Substring(0, 256);
                string kind = "panel";
                if (t.TryGetComponent<Graphic>(out var graphic))
                {
                    if (graphic is Text) kind = "text";
                    else if (graphic is RawImage) kind = "rawImage";
                    else if (graphic is Image image)
                        kind = t.TryGetComponent<Button>(out var button) && button.targetGraphic == image ? "button" : "image";
                }
                defaults[i] = new Node
                {
                    name = label.Replace('/', '／'), parent = i == 0 ? (int?)null : parent, kind = kind,
                    active = i > 0 && !t.gameObject.activeSelf ? false : (bool?)null
                };
            }
            var nodes = new List<Node>(defaults);
            if (patch != null) ReadPatch(patch, nodes);
            var inputIds = new int[nodes.Count];
            Document = new UiDesignDocument(new JsonWindowLayout
            {
                version = 1, mode = "create", nodes = nodes.ToArray()
            }, inputIds);
            for (int i = 0; i < sources.Length; i++)
                originals.Add(ids[i] = inputIds[i], i);
        }

        public bool IsOriginal(int index) => index >= 0 && originals.ContainsKey(Document.IdAt(index));
        public Transform Source(int index) => originals.TryGetValue(Document.IdAt(index), out int slot) ? sources[slot] : null;
        public string PathAt(int index) => originals.TryGetValue(Document.IdAt(index), out int slot) ? paths[slot] : null;
        public void Reset(int index) => Document.ResetProperties(index, defaults[originals[Document.IdAt(index)]]);

        static string Join(string parent, string name) => parent.Length == 0 ? name : parent + "/" + name;

        static string IndexPath(Transform t, Transform root)
        {
            string path = t.GetSiblingIndex().ToString();
            for (var p = t.parent; p != root; p = p.parent) path = p.GetSiblingIndex() + "/" + path;
            return "#" + path;
        }

        // 原子树只能改显示属性，不能打乱控制器和动画引用的顺序。新增项排在原子节点之后。
        void VerifyStructure()
        {
            int expected = 0;
            for (int i = 0; i < Document.Count; ++i)
            {
                var n = Document.Nodes[i];
                if (!originals.TryGetValue(Document.IdAt(i), out int slot))
                {
                    if (n.parent.HasValue && originals.TryGetValue(Document.IdAt(n.parent.Value), out int parent) &&
                        expected < defaults.Length && defaults[expected].parent == parent)
                        throw new InvalidOperationException("新增元件必须排在原有子项之后");
                    continue;
                }
                var original = defaults[slot];
                if (slot != expected++ || original.name != n.name || original.kind != n.kind || n.click != null ||
                    (slot > 0 && Document.IdAt(n.parent.Value) != ids[original.parent.Value]))
                    throw new InvalidOperationException("原节点的名称、层级和游戏事件不可更改");
            }
            if (expected != sources.Length) throw new InvalidOperationException("原节点不可删除，可在层级中隐藏");
        }

        // 为 widget 的 Content / Viewport/Content 计算实际层级路径。原件有同名兄弟时全链使用子索引。
        static string AddedPath(string parentPath, Node parent, int ordinal, string name)
        {
            bool numeric = parentPath.StartsWith("#", StringComparison.Ordinal);
            if (JsonWidgetLibrary.TryGet(parent.kind, out var item))
            {
                var template = item.Template();
                if (!template.content) throw new InvalidOperationException("元件没有内容区");
                var content = template.content;
                if (content != template.transform)
                {
                    string sub = numeric ? content.GetSiblingIndex().ToString() : content.name;
                    for (var p = content.parent; p != template.transform; p = p.parent)
                        sub = Join(numeric ? p.GetSiblingIndex().ToString() : p.name, sub);
                    parentPath = Join(parentPath, sub);
                }
                ordinal += content.childCount;
            }
            return Join(parentPath, numeric ? ordinal.ToString() : name);
        }

        void ReadPatch(JsonWindowLayout patch, List<Node> nodes)
        {
            if (patch.version != 1 || patch.mode != "patch" || patch.nodes == null)
                throw new InvalidOperationException("需要原版窗口差异补丁");
            var lookup = new Dictionary<string, int>(StringComparer.Ordinal);
            var counts = new int[sources.Length + patch.nodes.Length];
            for (int i = 0; i < sources.Length; ++i)
            {
                lookup.Add(paths[i], i);
                counts[i] = sources[i].childCount;
            }
            foreach (var record in patch.nodes)
            {
                if (!lookup.TryGetValue(record.path, out int index) || record.sibling.HasValue)
                    throw new InvalidOperationException("原窗口层级已变化，请检查补丁路径 " + record.path);
                var n = UiDesignDocument.Clone(record);
                n.path = null;
                if (n.kind == null)
                {
                    if (index >= sources.Length || nodes[index] != defaults[index] || n.click != null)
                        throw new InvalidOperationException("原节点补丁无法合并 " + record.path);
                    var original = defaults[index];
                    n.name = original.name;
                    n.kind = original.kind;
                    n.parent = original.parent;
                    n.active ??= original.active;
                    nodes[index] = n;
                }
                else
                {
                    n.parent = index;
                    var path = AddedPath(record.path, nodes[index], counts[index]++, n.name);
                    lookup.Add(path, nodes.Count);
                    nodes.Add(n);
                }
            }
        }

        public JsonWindowLayout Export()
        {
            VerifyStructure();
            var result = new List<Node>();
            string[] route = null;
            int[] counts = null;
            if (Document.Count > sources.Length)
            {
                route = new string[Document.Count];
                counts = new int[Document.Count];
            }
            for (int i = 0; i < Document.Count; ++i)
            {
                var n = Document.Nodes[i];
                if (originals.TryGetValue(Document.IdAt(i), out int slot))
                {
                    if (route != null)
                    {
                        route[i] = paths[slot];
                        counts[i] = sources[slot].childCount;
                    }
                    var delta = Difference(slot, n);
                    if (delta != null) result.Add(delta);
                }
                else
                {
                    var added = UiDesignDocument.Clone(n);
                    int parent = n.parent.Value;
                    added.path = route[parent];
                    if (added.path.Length == 0 && n.name.StartsWith("#", StringComparison.Ordinal))
                        throw new InvalidOperationException("根级新增项名称不能以 # 开头，以免与原节点索引冲突");
                    added.parent = null;
                    route[i] = AddedPath(added.path, Document.Nodes[parent], counts[parent]++, n.name);
                    result.Add(added);
                }
            }
            return new JsonWindowLayout { version = 1, mode = "patch", nodes = result.ToArray() };
        }

        // UGUI 布局重建在没有 LayoutGroup 的节点处中止，普通窗框里的嵌套菜单需要独立更新。
        internal static void Arrange(RectTransform root)
        {
            using var lease = UnityEngine.Pool.ListPool<LayoutGroup>.Get(out var groups);
            root.GetComponentsInChildren(false, groups);
            foreach (var group in groups)
            {
                if (!group.isActiveAndEnabled) continue;
                if (group.transform != root && group.transform.parent.TryGetComponent<LayoutGroup>(out var parent) &&
                    parent.isActiveAndEnabled) continue;
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)group.transform);
            }
        }

        public RectTransform[] BuildPreview(RectTransform parent, bool originalOnly = false)
        {
            VerifyStructure();
            var visual = UiOriginalPreview.Build(sources, parent, false);
            var root = visual[0];
            try
            {
                var rendered = visual;
                if (!originalOnly)
                {
                    bool adding = Document.Count > sources.Length;
                    if (adding)
                    {
                        // 追加元件预算只计算这一棵窗口，避免把编辑器自身和旧预览计入。
                        root.SetParent(null, false);
                        rendered = new RectTransform[Document.Count];
                    }
                    for (int i = 0; i < Document.Count; ++i)
                    {
                        var n = Document.Nodes[i];
                        RectTransform t;
                        if (originals.TryGetValue(Document.IdAt(i), out int slot))
                            t = visual[slot];
                        else
                            t = (RectTransform)JsonWindowLayout.AddChild(JsonWindowLayout.Content(rendered[n.parent.Value]), n);
                        rendered[i] = t;
                        if (i > 0 && n.active.HasValue) t.gameObject.SetActive(n.active.Value);
                        JsonWindowLayout.SetTransform(t, n);
                        JsonWindowLayout.SetProperties(t.gameObject, n, true);
                    }
                    if (adding) root.SetParent(parent, false);
                }
                root.gameObject.SetActive(true);
                Arrange(root);
                return rendered;
            }
            catch
            {
                root.gameObject.SetActive(false);
                JsonWindowLayout.Dispose(root.gameObject);
                throw;
            }
        }
    }
}
