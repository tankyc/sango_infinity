using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using IO = System.IO;
using UObject = UnityEngine.Object;
using B = Sango.UI.JsonWindowBindings;

namespace Sango.UI.Editor
{
    /// <summary>只读原预制体，展开嵌套预制体并把会话内的引用转换为稳定槽位。</summary>
    public static class JsonWindowExporter
    {
        public const string Source = "Assets/Mods/Content/Assets/UI/Prefab";
        public const string Destination = "Assets/Mods/Content/Assets/UI/Bindings";

        [MenuItem("Sango/JSON UI/导出选中窗口")]
        static void ExportSelection()
        {
            var go = Selection.activeObject as GameObject;
            if (!go || !AssetDatabase.GetAssetPath(go).StartsWith(Source + "/", StringComparison.Ordinal))
                throw new InvalidOperationException("请选中 Content 下的窗口预制体");
            string folder = EditorUtility.OpenFolderPanel("选择 UI/Windows 输出目录", "", "");
            if (folder.Length != 0) Export(go, folder);
        }

        [MenuItem("Sango/JSON UI/批量导出所有窗口")]
        static void ExportAll()
        {
            string folder = EditorUtility.OpenFolderPanel("选择 UI/Windows 输出目录", "", "");
            if (folder.Length == 0) return;
            foreach (var path in SourceFiles()) Export(AssetDatabase.LoadAssetAtPath<GameObject>(path), folder);
        }

        public static string[] SourceFiles()
        {
            var paths = IO.Directory.GetFiles(Source, "window_*.prefab");
            for (int i = 0; i < paths.Length; ++i) paths[i] = paths[i].Replace('\\', '/');
            Array.Sort(paths, StringComparer.Ordinal);
            return paths;
        }

        public static void Export(GameObject prefab, string folder)
        {
            string name = IO.Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(prefab));
            if (!name.StartsWith("window_", StringComparison.Ordinal) || !ModAssetPath.IsValidPrivateKey(name))
                throw new InvalidOperationException("无效窗口名 " + name);
            var layout = Capture(prefab, out var table);
            try
            {
                var json = layout.ToJson();
                JsonWindowLayout.Parse(json);
                if (Encoding.UTF8.GetByteCount(json) > JsonWindowLayout.MaxBytes)
                    throw new InvalidOperationException("导出的窗口超过配置大小限制");
                if (!AssetDatabase.IsValidFolder(Destination))
                    AssetDatabase.CreateFolder("Assets/Mods/Content/Assets/UI", "Bindings");
                string path = Destination + "/" + name + ".asset";
                var existing = AssetDatabase.LoadAssetAtPath<B>(path);
                table.name = name;
                if (existing)
                {
                    EditorUtility.CopySerialized(table, existing);
                    AssetDatabase.SaveAssetIfDirty(existing);
                }
                else AssetDatabase.CreateAsset(table, path);
                IO.Directory.CreateDirectory(folder);
                IO.File.WriteAllText(IO.Path.Combine(folder, name + ".json"), json, new UTF8Encoding(false));
            }
            finally { if (!EditorUtility.IsPersistent(table)) UObject.DestroyImmediate(table); }
        }

        static float[] XY(Vector2 v) => new[] { v.x, v.y };
        static float[] XYZ(Vector3 v) => new[] { v.x, v.y, v.z };

        public static JsonWindowLayout Capture(GameObject prefab, out B table)
        {
            var nodes = prefab.GetComponentsInChildren<Transform>(true);
            var layout = new JsonWindowLayout
            {
                mode = "rebuild", version = 1, nodes = new JsonWindowLayout.Node[nodes.Length]
            };
            var slots = new B.Slot[nodes.Length];
            var components = new List<Component>();
            var refs = new Dictionary<int, int>();
            var assets = new List<UObject>();
            for (int i = 0; i < nodes.Length; ++i)
            {
                var t = nodes[i];
                var go = t.gameObject;
                refs.Add(go.GetInstanceID(), i * 2);
                refs.Add(t.GetInstanceID(), i * 2 + 1);
                var q = t.localRotation;
                var node = layout.nodes[i] = new JsonWindowLayout.Node
                {
                    name = go.name, parent = i == 0 ? null : (int?)(refs[t.parent.GetInstanceID()] / 2),
                    layer = go.layer, active = go.activeSelf, scale = XYZ(t.localScale),
                    rotation = new[] { q.x, q.y, q.z, q.w }
                };
                if (t is RectTransform r)
                {
                    node.min = XY(r.anchorMin);
                    node.max = XY(r.anchorMax);
                    node.pivot = XY(r.pivot);
                    node.size = XY(r.sizeDelta);
                    node.pos = XYZ(r.anchoredPosition3D);
                    if (go.TryGetComponent<LayoutGroup>(out _) || go.TryGetComponent<LayoutElement>(out _))
                        node.layout = JsonWindowLayout.Layout.Capture(go);
                }
                else node.pos = XYZ(t.localPosition);
                if (t.TryGetComponent<Graphic>(out var graphic))
                {
                    Color c = graphic.color;
                    node.rgba = new[] { c.r, c.g, c.b, c.a };
                    node.raycast = graphic.raycastTarget;
                    if (graphic is Text text)
                    {
                        node.text = text.text;
                        node.fontSize = text.fontSize;
                        node.alignment = (int)text.alignment;
                        if (text.TryGetComponent<TextOutline>(out var outline) && outline.enabled)
                            JsonWindowLayout.CaptureOutline(text, node);
                    }
                }
                if (t.TryGetComponent<Canvas>(out var canvas)) node.order = canvas.sortingOrder;
                if (t.TryGetComponent<Selectable>(out var selectable)) node.interactable = selectable.interactable;
                var slot = new B.Slot { name = go.name, plainTransform = !(t is RectTransform), first = components.Count };
                if (go.TryGetComponent<ParticleSystem>(out _))
                {
                    // 仅引用独立特效资源的叶节点，绝不引用窗口本身。
                    slot.particle = PrefabUtility.GetCorrespondingObjectFromSource(go);
                    if (!slot.particle || t.childCount != 0 || go.GetComponents<Component>().Length != 3)
                        throw new InvalidOperationException("需要独立粒子预制体叶节点 " + go.name);
                }
                else
                {
                    foreach (var component in go.GetComponents<Component>())
                    {
                        if (!component) throw new InvalidOperationException(go.name + " 缺少脚本");
                        if (component is Transform) continue;
                        refs.Add(component.GetInstanceID(), nodes.Length * 2 + components.Count);
                        components.Add(component);
                        slot.count++;
                        if (component is Canvas c && c.overrideSorting) slot.canvasPrefix = slot.count;
                    }
                }
                slots[i] = slot;
            }

            var entries = new B.Entry[components.Count];
            for (int i = 0; i < components.Count; ++i)
            {
                var component = components[i];
                Type type = component.GetType();
                var entry = new B.Entry
                {
                    type = type.FullName + ", " + type.Assembly.GetName().Name,
                    enabled = !(component is Behaviour b) || b.enabled
                };
                if (component is MonoBehaviour script)
                    CaptureScript(script, refs, assets, ref entry);
                else if (component is CanvasRenderer renderer) entry.enabled = renderer.cullTransparentMesh;
                else if (component is Canvas c)
                    entry.data = JsonUtility.ToJson(new B.CanvasSettings
                    {
                        mode = c.renderMode, distance = c.planeDistance, pixelPerfect = c.pixelPerfect,
                        overridePixelPerfect = c.overridePixelPerfect, overrideSorting = c.overrideSorting,
                        layer = c.sortingLayerID, order = c.sortingOrder, channels = c.additionalShaderChannels
                    });
                else if (component is CanvasGroup g)
                    entry.data = JsonUtility.ToJson(new B.GroupSettings
                    {
                        alpha = g.alpha, interactable = g.interactable, blocksRaycasts = g.blocksRaycasts,
                        ignoreParentGroups = g.ignoreParentGroups
                    });
                else if (component is Animator animator)
                    entry.references = new[] { Asset(assets, animator.runtimeAnimatorController) };
                else if (component is Animation animation)
                {
                    var clips = new List<int>();
                    foreach (var clip in AnimationUtility.GetAnimationClips(animation.gameObject))
                        clips.Add(Asset(assets, clip));
                    entry.data = JsonUtility.ToJson(new B.AnimationSettings
                    {
                        clips = clips.ToArray(), defaultClip = animation.clip ? Asset(assets, animation.clip) : -1,
                        playAutomatically = animation.playAutomatically, animatePhysics = animation.animatePhysics,
                        wrap = animation.wrapMode, culling = animation.cullingType
                    });
                }
                else throw new InvalidOperationException("未支持的原生组件 " + type);
                entries[i] = entry;
            }
            table = ScriptableObject.CreateInstance<B>();
            table.slots = slots;
            table.entries = entries;
            table.assets = assets.ToArray();
            return layout;
        }

        static int Asset(List<UObject> assets, UObject value)
        {
            int index = assets.IndexOf(value);
            if (index >= 0) return index;
            assets.Add(value);
            return assets.Count - 1;
        }

        // 仅匹配 JsonUtility 输出的对象引用，字符串里的双引号会被转义。
        static readonly Regex Reference = new Regex(@"\{""instanceID"":(-?\d+)\}");

        static void CaptureScript(MonoBehaviour script, Dictionary<int, int> refs, List<UObject> assets,
            ref B.Entry entry)
        {
            var data = JsonUtility.ToJson(script);
            var offsets = new List<int>();
            var references = new List<int>();
            var buffer = new StringBuilder(data.Length);
            int start = 0;
            foreach (Match m in Reference.Matches(data))
            {
                var group = m.Groups[1];
                int id = int.Parse(group.Value);
                if (id == 0) continue;
                if (!refs.TryGetValue(id, out int index))
                {
                    var asset = EditorUtility.InstanceIDToObject(id);
                    // Unity 对已丢失的资源也会写出非零 ID。沿用实例化后的 null 语义，
                    // 不把这次编辑器会话的 ID 写入组件表。
                    if (!asset)
                    {
                        buffer.Append(data, start, group.Index - start).Append('0');
                        start = group.Index + group.Length;
                        continue;
                    }
                    if (!EditorUtility.IsPersistent(asset))
                        throw new InvalidOperationException($"无法导出引用 {script.name} {id}");
                    index = ~Asset(assets, asset);
                }
                buffer.Append(data, start, group.Index - start);
                offsets.Add(buffer.Length);
                references.Add(index);
                buffer.Append('0');
                start = group.Index + group.Length;
            }
            entry.data = buffer.Append(data, start, data.Length - start).ToString();
            entry.offsets = offsets.ToArray();
            entry.references = references.ToArray();
        }
    }
}
