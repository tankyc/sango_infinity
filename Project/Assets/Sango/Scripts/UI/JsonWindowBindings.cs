using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace Sango.UI
{
    /// <summary>
    /// 随游戏打包的组件与资源表。没有窗口层级、布局和原窗口实例。
    /// 模组 JSON 无权指定脚本类型、序列化字段、实例 ID 或 UnityEvent 方法名。
    /// </summary>
    public sealed class JsonWindowBindings : ScriptableObject
    {
        [Serializable]
        public struct Slot
        {
            public string name;
            public bool plainTransform;
            public int first, count, canvasPrefix;
            public GameObject particle;
        }

        [Serializable]
        public struct Entry
        {
            public string type;
            public bool enabled;
            public string data;
            public int[] offsets, references;
        }

        [Serializable]
        public struct CanvasSettings
        {
            public RenderMode mode;
            public bool pixelPerfect, overridePixelPerfect, overrideSorting;
            public int layer, order;
            public float distance;
            public AdditionalCanvasShaderChannels channels;
        }

        [Serializable]
        public struct GroupSettings
        {
            public float alpha;
            public bool interactable, blocksRaycasts, ignoreParentGroups;
        }

        [Serializable]
        public struct AnimationSettings
        {
            public int[] clips;
            public int defaultClip;
            public bool playAutomatically, animatePhysics;
            public WrapMode wrap;
            public AnimationCullingType culling;
        }

        public Slot[] slots;
        public Entry[] entries;
        public UObject[] assets;

        // 非负索引依次为 GO、Transform、组件。负索引为外部资源的按位取反。
        static readonly Dictionary<string, Type> Types = new Dictionary<string, Type>();
        static Type ComponentType(string name)
        {
            if (!Types.TryGetValue(name, out var type))
            {
                type = Type.GetType(name, true);
                if (!typeof(Component).IsAssignableFrom(type)) throw new InvalidOperationException(name);
                Types.Add(name, type);
            }
            return type;
        }

        internal void Bind(Transform[] nodes)
        {
            var objects = new UObject[nodes.Length * 2 + entries.Length];
            for (int i = 0; i < nodes.Length; ++i)
            {
                var node = nodes[i];
                var slot = slots[i];
                objects[2 * i] = node.gameObject;
                objects[2 * i + 1] = node;
                for (int j = slot.first; j < slot.first + slot.count; ++j)
                {
                    Type type = ComponentType(entries[j].type);
                    Component component = j < slot.first + slot.canvasPrefix
                        ? node.GetComponent(type) : node.gameObject.AddComponent(type);
                    if (!component) throw new InvalidOperationException(node.name + " / " + type);
                    objects[2 * nodes.Length + j] = component;
                }
            }

            // 两阶段绑定，前向引用、同名节点和事件目标都按槽位解析，不查找路径。
            var buffer = new StringBuilder(512);
            for (int j = 0; j < entries.Length; ++j)
            {
                var component = (Component)objects[2 * nodes.Length + j];
                var entry = entries[j];
                if (component is MonoBehaviour script)
                {
                    string data = entry.data;
                    if (entry.offsets != null && entry.offsets.Length > 0)
                    {
                        buffer.Clear();
                        int start = 0;
                        for (int k = 0; k < entry.offsets.Length; ++k)
                        {
                            int offset = entry.offsets[k], id = entry.references[k];
                            var target = id >= 0 ? objects[id] : assets[~id];
                            if (!target) throw new InvalidOperationException($"缺少组件引用 {component.name} / {id}");
                            buffer.Append(data, start, offset - start).Append(target.GetInstanceID());
                            start = offset + 1;
                        }
                        data = buffer.Append(data, start, data.Length - start).ToString();
                    }
                    if (data != "{}") JsonUtility.FromJsonOverwrite(data, script);
                }
                else if (component is CanvasRenderer renderer) renderer.cullTransparentMesh = entry.enabled;
                else if (component is Canvas canvas)
                {
                    var c = JsonUtility.FromJson<CanvasSettings>(entry.data);
                    canvas.renderMode = c.mode;
                    canvas.planeDistance = c.distance;
                    canvas.pixelPerfect = c.pixelPerfect;
                    canvas.overridePixelPerfect = c.overridePixelPerfect;
                    canvas.sortingLayerID = c.layer;
                    canvas.sortingOrder = c.order;
                    canvas.additionalShaderChannels = c.channels;
                }
                else if (component is CanvasGroup group)
                {
                    var g = JsonUtility.FromJson<GroupSettings>(entry.data);
                    group.alpha = g.alpha;
                    group.interactable = g.interactable;
                    group.blocksRaycasts = g.blocksRaycasts;
                    group.ignoreParentGroups = g.ignoreParentGroups;
                }
                else if (component is Animator animator)
                    animator.runtimeAnimatorController = (RuntimeAnimatorController)assets[entry.references[0]];
                else if (component is Animation animation)
                {
                    var settings = JsonUtility.FromJson<AnimationSettings>(entry.data);
                    foreach (int index in settings.clips)
                    {
                        var clip = (AnimationClip)assets[index];
                        animation.AddClip(clip, clip.name);
                    }
                    if (settings.defaultClip >= 0) animation.clip = (AnimationClip)assets[settings.defaultClip];
                    animation.playAutomatically = settings.playAutomatically;
                    animation.animatePhysics = settings.animatePhysics;
                    animation.wrapMode = settings.wrap;
                    animation.cullingType = settings.culling;
                }
                if (component is Behaviour behaviour && behaviour.enabled != entry.enabled)
                    behaviour.enabled = entry.enabled;
            }
        }

        // Unity 2022 对未激活或未嵌套的 Canvas 忽略 overrideSorting=true。
        // 只在空节点上初始化画布，此时还没有游戏脚本、子节点或可见图形。
        internal static void PrepareCanvas(GameObject go, JsonWindowBindings bindings, int index, Transform destination)
        {
            go.SetActive(false);
            var parent = new GameObject("JSON UI canvas setup", typeof(RectTransform), typeof(Canvas));
            try
            {
                go.transform.SetParent(parent.transform, false);
                if (bindings)
                {
                    var slot = bindings.slots[index];
                    for (int j = 0; j < slot.canvasPrefix - 1; ++j)
                    {
                        var type = ComponentType(bindings.entries[slot.first + j].type);
                        if (type != typeof(CanvasRenderer) && type != typeof(UnityEngine.UI.Image))
                            throw new InvalidOperationException("画布前不允许出现自定义脚本 " + type);
                        if (go.AddComponent(type) is Behaviour b) b.enabled = false;
                    }
                }
                var canvas = go.AddComponent<Canvas>();
                go.SetActive(true);
                canvas.overrideSorting = true;
            }
            finally
            {
                go.SetActive(false);
                go.transform.SetParent(destination, false);
                JsonWindowLayout.Dispose(parent);
            }
        }
    }
}
