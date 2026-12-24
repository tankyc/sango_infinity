using System;
using System.IO;
using Newtonsoft.Json;
using Sango.Loader;
using UnityEngine;
using UnityEngine.UI;
using UObject = UnityEngine.Object;

namespace Sango.UI
{
    /// <summary>版本 1。父节点在前，数组序号也是重建时的组件槽位。</summary>
    [Serializable]
    public sealed partial class JsonWindowLayout
    {
        [Serializable]
        public sealed class Node
        {
            public string name, path, kind;
            public int? parent, sibling, layer;
            public bool? active, raycast, interactable;
            public float[] min, max, pivot, pos, size, scale, rotation, rgba;
            public string screenFit;
            public float[] referenceSize;
            public string text, color, sprite, texture, click, change;
            public string highlighted, pressed, disabled;
            public bool? sliced;
            public int? fontSize, alignment, order;
            public string textColor, detail, placeholder;
            public float? value;
            public bool? isOn;
            public string[] options;
            public int? selected;
            public Layout layout;
            public string outline, outlineColor;
            public float? outlineWidth;
            public bool? gray;

            internal bool HasOutline => outline != null || outlineColor != null || outlineWidth.HasValue || gray.HasValue;
            internal bool HasStates => highlighted != null || pressed != null || disabled != null;

            // 只在编辑结束时写回。未编辑的控件属性和资源路径仍由文档保存。
            public void CaptureTransform(RectTransform r)
            {
                var p = r.anchoredPosition3D;
                var s = r.localScale;
                var lo = r.anchorMin;
                var hi = r.anchorMax;
                var dimensions = r.sizeDelta;
                if (r.TryGetComponent<UIFullScreenFit>(out var fit) && fit.enabled && fit.FitMode != UIFullScreenFit.Mode.None)
                {
                    screenFit = fit.Key;
                    referenceSize = new[] { fit.ReferenceSize.x, fit.ReferenceSize.y };
                    if (fit.TryGetOriginalLayout(out var originalMin, out var originalMax,
                        out var originalPosition, out var originalSize, out var originalScale))
                    {
                        lo = originalMin;
                        hi = originalMax;
                        p = new Vector3(originalPosition.x, originalPosition.y, p.z);
                        dimensions = originalSize;
                        s = originalScale;
                    }
                }
                pos = new[] { p.x, p.y, p.z };
                size = new[] { dimensions.x, dimensions.y };
                min = new[] { lo.x, lo.y };
                max = new[] { hi.x, hi.y };
                pivot = new[] { r.pivot.x, r.pivot.y };
                var q = r.localRotation;
                scale = new[] { s.x, s.y, s.z };
                rotation = new[] { q.x, q.y, q.z, q.w };
            }
        }

        public int version;
        public string mode;
        public Node[] nodes;

        public const int MaxNodes = 4096;
        public const int MaxBytes = 4 * 1024 * 1024;
        internal const int MaxDepth = 64;
        static readonly DefaultJsonNameTable PropertyNames = BuildNames();

        static DefaultJsonNameTable BuildNames()
        {
            var names = new DefaultJsonNameTable();
            foreach (var field in typeof(Node).GetFields()) names.Add(field.Name);
            foreach (var field in typeof(Layout).GetFields()) names.Add(field.Name);
            return names;
        }
        public string ToJson()
        {
            // 一行一个节点，数组保持紧凑；编辑器导出才使用通用序列化器。
            var serializer = JsonSerializer.Create(new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
            using var output = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
            output.Write("{\n  \"version\": " + version + ",\n  \"mode\": " + JsonConvert.ToString(mode) + ",\n  \"nodes\": [");
            for (int i = 0; i < nodes.Length; ++i)
            {
                output.Write(i == 0 ? "\n    " : ",\n    ");
                serializer.Serialize(output, nodes[i]);
            }
            output.Write("\n  ]\n}\n");
            return output.ToString();
        }

        public static JsonWindowLayout Parse(string json)
        {
            if (string.IsNullOrEmpty(json) || json.Length > MaxBytes) throw Invalid("文件大小不合法");
            using var reader = new StringReader(json);
            return Read(reader);
        }

        internal static JsonWindowLayout Read(TextReader input)
        {
            // 热点是大窗口中数万次可空值转换。流式读取，无 JObject、反射赋值或整份文件字符串。
            using var r = new JsonTextReader(input)
                { DateParseHandling = DateParseHandling.None, MaxDepth = 6, PropertyNameTable = PropertyNames };
            var layout = new JsonWindowLayout();
            Expect(r, JsonToken.StartObject);
            int fields = 0;
            while (r.Read() && r.TokenType == JsonToken.PropertyName)
            {
                switch ((string)r.Value)
                {
                    case "mode": layout.mode = ReadString(r); break;
                    case "version": layout.version = ReadInt(r); break;
                    case "nodes":
                        Expect(r, JsonToken.StartArray);
                        var list = new System.Collections.Generic.List<Node>();
                        while (r.Read() && r.TokenType == JsonToken.StartObject)
                        {
                            if (list.Count == MaxNodes) throw Invalid("节点过多");
                            list.Add(ReadNode(r));
                        }
                        if (r.TokenType != JsonToken.EndArray) throw Invalid("节点数组不完整");
                        layout.nodes = list.ToArray();
                        break;
                    default: throw Invalid("未知字段 " + r.Value);
                }
                fields++;
            }
            if (fields != 3 || r.TokenType != JsonToken.EndObject || r.Read()) throw Invalid("窗口配置不完整或重复");
            if (layout.version != 1 ||
                (layout.mode != "patch" && layout.mode != "create" && layout.mode != "rebuild"))
                throw Invalid("需要 version=1 和 mode=patch/create/rebuild");
            if (layout.nodes == null || layout.nodes.Length == 0 || layout.nodes.Length > MaxNodes)
                throw Invalid("节点数超限或为空");

            bool patch = layout.mode == "patch", create = layout.mode == "create";
            var depth = patch ? null : new int[layout.nodes.Length];
            for (int i = 0; i < layout.nodes.Length; ++i)
            {
                var n = layout.nodes[i] ?? throw Invalid($"空节点 {i}");
                if (patch)
                {
                    if (n.path == null || n.path.Length > 2048 || n.parent.HasValue || (n.kind != null) != (n.name != null))
                        throw Invalid($"补丁节点 {i} 需要 path，新增节点必须同时提供 name 和 kind");
                    int levels = n.kind != null ? 1 : 0;
                    foreach (char ch in n.path)
                        if (ch == '/' && ++levels >= MaxDepth) throw Invalid("补丁路径过深");
                }
                else
                {
                    if (n.path != null || string.IsNullOrEmpty(n.name) ||
                        (i == 0 ? n.parent.HasValue : !n.parent.HasValue || n.parent < 0 || n.parent >= i))
                        throw Invalid($"节点 {i} 名称或父索引错误");
                    if (i > 0 && (depth[i] = depth[n.parent.Value] + 1) > MaxDepth)
                        throw Invalid("层级过深");
                    if (layout.mode == "rebuild" && n.kind != null) throw Invalid("重建节点不能修改类型");
                }
                ValidateNodeProperties(n, i, create, patch);
                if (create && i != 0 && JsonWidgetLibrary.TryGet(layout.nodes[n.parent.Value].kind, out var parentItem) &&
                    (parentItem.Fields & WidgetFields.Children) == 0)
                    throw Invalid(parentItem.Id + " 没有子节点容器");
            }
            return layout;
        }

        // 解析和编辑共用属性规则。编辑时只校验本次修改的节点，无需将整个窗口序列化再读取。
        internal static void ValidateNodeProperties(Node n, int i, bool create, bool patch)
        {
            if (n.screenFit != null && n.screenFit != "none" && n.screenFit != "height" &&
                n.screenFit != "width" && n.screenFit != "cover")
                throw Invalid($"节点 {i} 的 screenFit 只支持 none、height、width、cover");
            if (n.referenceSize != null)
            {
                var v = n.referenceSize;
                if (n.screenFit == null || n.screenFit == "none" || v.Length != 2 ||
                    !(v[0] >= 1 && v[1] >= 1 && v[0] <= 1000000 && v[1] <= 1000000))
                    throw Invalid($"节点 {i} 请开启全屏适配并设置有效的设计宽高（1 到 1000000）");
            }
            if (n.HasOutline) ValidateOutline(n);
            if (n.name != null && (n.name.Length == 0 || n.name.Length > 256 || n.name.Contains("/")))
                throw Invalid("节点名称不合法");
            if (n.kind != null && !IsPrimitive(n.kind))
            {
                JsonWidgetLibrary.Require(n.kind).Validate(n);
                if (!patch && i == 0) throw Invalid("元件需要放在窗口根节点下");
            }
            else if (create || n.kind != null)
            {
                if (n.HasStates && n.kind != "button") throw Invalid($"节点 {i} 不是按钮");
                if (n.sliced.HasValue && n.kind != "image" && n.kind != "button")
                    throw Invalid($"节点 {i} 没有可九宫格拉伸的图片");
            }
            if (create && i != 0 && n.order.HasValue) throw Invalid("自建窗口只能在根节点设置 order");
            if (n.value < 0 || n.value > 1 || n.selected < 0 || n.selected >= 64 ||
                (n.options != null && n.selected >= n.options.Length))
                throw Invalid($"节点 {i} 数值或选项越界");
            if (n.layer < 0 || n.layer > 31 || n.sibling < 0 || n.fontSize < 0 || n.fontSize > 512 ||
                n.alignment < 0 || n.alignment > 8 || n.order < short.MinValue || n.order > short.MaxValue)
                throw Invalid($"节点 {i} 属性越界");
            if (n.change != null && (!create || !IsLuaAction(n.change) ||
                !JsonWidgetLibrary.TryGet(n.kind, out var item) || !CanChange(item.Fields)))
                throw Invalid("变化动作仅支持自建窗口的输入框、开关、滑动条、滚动条和下拉框，请填写 lua:方法名");
            if (n.click != null && n.click != "close" &&
                !(create && IsLuaAction(n.click) && (n.kind == "button" || !IsPrimitive(n.kind))) &&
                !(n.click.StartsWith("open:", StringComparison.Ordinal) &&
                  IsCustomWindow(n.click.Substring(5)))) throw Invalid("非法点击动作，请填写 close、open:window_mod_名称 或自建窗口的 lua:方法名");
            CheckAsset(n.sprite);
            CheckAsset(n.texture);
            if (n.HasStates)
            {
                CheckAsset(n.highlighted);
                CheckAsset(n.pressed);
                CheckAsset(n.disabled);
            }
        }

        internal static bool CanChange(WidgetFields fields) =>
            (fields & WidgetFields.Interactable) != 0 &&
            (fields & (WidgetFields.Input | WidgetFields.Toggle | WidgetFields.Value | WidgetFields.Choices)) != 0;

        public static bool IsLuaAction(string value)
        {
            if (value == null || value.Length <= 4 || value.Length > 68 ||
                !value.StartsWith("lua:", StringComparison.Ordinal)) return false;
            for (int i = 4; i < value.Length; ++i)
            {
                char c = value[i];
                if (c != '_' && !(c >= 'a' && c <= 'z') && !(c >= 'A' && c <= 'Z') &&
                    !(i > 4 && c >= '0' && c <= '9')) return false;
            }
            return true;
        }

        internal static bool IsCustomWindow(string name) =>
            name.StartsWith("window_mod_", StringComparison.Ordinal) && name.Length > "window_mod_".Length &&
            !name.Equals("window_mod_manager", StringComparison.OrdinalIgnoreCase) && ModAssetPath.IsValidPrivateKey(name);

        static InvalidDataException Invalid(string message) => new InvalidDataException(message);

        static Node ReadNode(JsonTextReader r)
        {
            var n = new Node();
            long seen = 0;
            while (r.Read() && r.TokenType == JsonToken.PropertyName)
            {
                string key = (string)r.Value;
                long bit;
                switch (key)
                {
                    case "name": bit = 1 << 0; n.name = ReadString(r); break;
                    case "path": bit = 1 << 1; n.path = ReadString(r); break;
                    case "kind": bit = 1 << 2; n.kind = ReadString(r); break;
                    case "parent": bit = 1 << 3; n.parent = ReadInt(r); break;
                    case "sibling": bit = 1 << 4; n.sibling = ReadInt(r); break;
                    case "layer": bit = 1 << 5; n.layer = ReadInt(r); break;
                    case "active": bit = 1 << 6; n.active = ReadBool(r); break;
                    case "raycast": bit = 1 << 7; n.raycast = ReadBool(r); break;
                    case "interactable": bit = 1 << 8; n.interactable = ReadBool(r); break;
                    case "min": bit = 1 << 9; n.min = Vector(r, 2); break;
                    case "max": bit = 1 << 10; n.max = Vector(r, 2); break;
                    case "pivot": bit = 1 << 11; n.pivot = Vector(r, 2); break;
                    case "pos": bit = 1 << 12; n.pos = Vector(r, 3, true); break;
                    case "size": bit = 1 << 13; n.size = Vector(r, 2); break;
                    case "scale": bit = 1 << 14; n.scale = Vector(r, 3); break;
                    case "rotation": bit = 1 << 15; n.rotation = Vector(r, 4); break;
                    case "rgba": bit = 1 << 16; n.rgba = Vector(r, 4); break;
                    case "text": bit = 1 << 17; n.text = ReadString(r); break;
                    case "color": bit = 1 << 18; n.color = ReadString(r); break;
                    case "sprite": bit = 1 << 19; n.sprite = ReadString(r); break;
                    case "texture": bit = 1 << 20; n.texture = ReadString(r); break;
                    case "click": bit = 1 << 21; n.click = ReadString(r); break;
                    case "fontSize": bit = 1 << 22; n.fontSize = ReadInt(r); break;
                    case "alignment": bit = 1 << 23; n.alignment = ReadInt(r); break;
                    case "order": bit = 1 << 24; n.order = ReadInt(r); break;
                    case "textColor": bit = 1 << 25; n.textColor = ReadString(r); break;
                    case "detail": bit = 1 << 26; n.detail = ReadString(r); break;
                    case "placeholder": bit = 1 << 27; n.placeholder = ReadString(r); break;
                    case "value": bit = 1 << 28; n.value = ReadFloat(r); break;
                    case "isOn": bit = 1 << 29; n.isOn = ReadBool(r); break;
                    case "selected": bit = 1 << 30; n.selected = ReadInt(r); break;
                    case "options": bit = 1L << 31; n.options = ReadOptions(r); break;
                    case "layout": bit = 1L << 32; n.layout = ReadLayout(r); break;
                    case "outline": bit = 1L << 33; n.outline = ReadString(r); break;
                    case "outlineWidth": bit = 1L << 34; n.outlineWidth = ReadFloat(r); break;
                    case "outlineColor": bit = 1L << 35; n.outlineColor = ReadString(r); break;
                    case "gray": bit = 1L << 36; n.gray = ReadBool(r); break;
                    case "highlighted": bit = 1L << 37; n.highlighted = ReadString(r); break;
                    case "pressed": bit = 1L << 38; n.pressed = ReadString(r); break;
                    case "disabled": bit = 1L << 39; n.disabled = ReadString(r); break;
                    case "sliced": bit = 1L << 40; n.sliced = ReadBool(r); break;
                    case "change": bit = 1L << 41; n.change = ReadString(r); break;
                    case "screenFit": bit = 1L << 42; n.screenFit = ReadString(r); break;
                    case "referenceSize": bit = 1L << 43; n.referenceSize = Vector(r, 2); break;
                    default: throw Invalid($"第 {r.LineNumber} 行未知属性 {key}");
                }
                if ((seen & bit) != 0) throw Invalid("重复属性 " + key);
                seen |= bit;
            }
            if (r.TokenType != JsonToken.EndObject) throw Invalid("节点不完整");
            return n;
        }

        static void Expect(JsonTextReader r, JsonToken token)
        {
            if (!r.Read() || r.TokenType != token) throw Invalid($"第 {r.LineNumber} 行需要 {token}");
        }

        static string ReadString(JsonTextReader r)
        {
            Expect(r, JsonToken.String);
            return (string)r.Value;
        }

        static bool ReadBool(JsonTextReader r)
        {
            Expect(r, JsonToken.Boolean);
            return (bool)r.Value;
        }

        static int ReadInt(JsonTextReader r)
        {
            Expect(r, JsonToken.Integer);
            return checked((int)(long)r.Value);
        }

        static float ReadFloat(JsonTextReader r)
        {
            if (!r.Read() || (r.TokenType != JsonToken.Float && r.TokenType != JsonToken.Integer))
                throw Invalid("需要数字");
            float value = Convert.ToSingle(r.Value);
            if (float.IsNaN(value) || float.IsInfinity(value)) throw Invalid("无效数字");
            return value;
        }

        static string[] ReadOptions(JsonTextReader r)
        {
            Expect(r, JsonToken.StartArray);
            var list = new System.Collections.Generic.List<string>();
            while (r.Read() && r.TokenType == JsonToken.String)
            {
                string text = (string)r.Value;
                if (list.Count >= 64 || text.Length > 128) throw Invalid("下拉选项超限");
                list.Add(text);
            }
            if (r.TokenType != JsonToken.EndArray || list.Count == 0) throw Invalid("下拉选项格式错误");
            return list.ToArray();
        }

        static float[] Vector(JsonTextReader r, int length, bool optionalZ = false)
        {
            Expect(r, JsonToken.StartArray);
            var v = new float[length];
            for (int i = 0; i < length; ++i)
            {
                if (!r.Read()) throw Invalid("向量不完整");
                if (optionalZ && i == 2 && r.TokenType == JsonToken.EndArray) return v;
                if (r.TokenType == JsonToken.Integer) v[i] = (long)r.Value;
                else if (r.TokenType == JsonToken.Float) v[i] = (float)(double)r.Value;
                else throw Invalid($"第 {r.LineNumber} 行向量维数或类型错误");
                if (float.IsNaN(v[i]) || Math.Abs(v[i]) > 1000000f) throw Invalid("坐标或颜色超限");
            }
            Expect(r, JsonToken.EndArray);
            return v;
        }

        static void CheckAsset(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            string relative = key;
            if (key.StartsWith(ModAssetPath.Scheme, StringComparison.Ordinal) &&
                (!ModAssetPath.TrySplit(key, out var id, out relative) || !ModAssetPath.IsValidPrivateKey(id)))
                throw Invalid("私有资源需要 mod://标识/相对路径");
            if (relative[0] == '/' || relative.Contains("..") || key.Contains("\\") ||
                relative.Contains(":") || relative.IndexOf('\0') >= 0)
                throw Invalid("资源必须为相对路径或 mod:// 引用");
        }

        /// <summary>预览自建窗口。数组下标对应 JSON 节点，内部装饰不占槽。用完销毁第 0 项的 gameObject。</summary>
        public RectTransform[] BuildPreview(RectTransform parent) => BuildPreview(parent, false);

        /// <summary>交互试用仅允许 UGUI 内部反馈。两个模式均不挂载游戏窗口、动作脚本或独立射线检测器。</summary>
        public RectTransform[] BuildPreview(RectTransform parent, bool interactive)
        {
            if (!parent) throw new ArgumentNullException(nameof(parent));
            if (mode != "create" || nodes == null || nodes.Length == 0 || nodes.Length > MaxNodes)
                throw Invalid("整窗预览需要 create 布局");
            var preview = new RectTransform[nodes.Length];
            var root = BuildCore(nodes[0].name, null, null, preview);
            try
            {
                if (!interactive) JsonWidgetLibrary.DisableInput(root);
                root.transform.SetParent(parent, false);
                root.SetActive(true);
                return preview;
            }
            catch
            {
                Dispose(root);
                throw;
            }
        }

        public GameObject Build(string windowName, JsonWindowBindings bindings = null, GameObject prefab = null)
            => BuildCore(windowName, bindings, prefab, null);

        // 所有节点在根节点激活前完成构建。预览只用 UGUI，不能挂载游戏脚本或修改编辑器的排序。
        GameObject BuildCore(string windowName, JsonWindowBindings bindings, GameObject prefab, RectTransform[] preview)
        {
            GameObject root = null;
            try
            {
                if (mode == "patch" || (mode == "rebuild" && !bindings))
                {
                    if (!prefab) throw Invalid("缺少原窗口或组件表");
                    var staging = new GameObject("JSON UI staging");
                    staging.SetActive(false);
                    try
                    {
                        root = UObject.Instantiate(prefab, staging.transform, false);
                        root.SetActive(false);
                        root.transform.SetParent(null, false);
                    }
                    finally { Dispose(staging); }
                    if (mode == "patch")
                    {
                        root.name = windowName;
                        ApplyPatch(root);
                        return root;
                    }
                }

                bool reuse = root != null;
                Transform[] transforms = reuse ? root.GetComponentsInChildren<Transform>(true) : preview ?? new Transform[nodes.Length];
                if (transforms.Length != nodes.Length || (bindings && bindings.slots.Length != nodes.Length))
                    throw Invalid("组件表版本与节点数不匹配");

                for (int i = 0; i < nodes.Length; i++)
                {
                    var n = nodes[i];
                    var parent = i == 0 ? null : transforms[n.parent.Value];
                    if (mode == "create" && i > 0 && !IsPrimitive(nodes[n.parent.Value].kind))
                        parent = Content(parent);
                    var slot = bindings ? bindings.slots[i] : default;
                    if ((bindings && slot.name != n.name) || (reuse && i > 0 && transforms[i].name != n.name))
                        throw Invalid($"组件槽位 {i} 名称不匹配");
                    Transform t;
                    if (reuse) t = transforms[i];
                    else if (mode == "create" && i > 0)
                        t = transforms[i] = AddChild(parent, n);
                    else
                    {
                        GameObject go = slot.particle ? UObject.Instantiate(slot.particle, parent, false) :
                            slot.plainTransform ? new GameObject(n.name) : new GameObject(n.name, typeof(RectTransform));
                        if (i == 0)
                        {
                            root = go;
                            root.SetActive(false);
                        }
                        t = transforms[i] = go.transform;
                        if (slot.canvasPrefix > 0 || (mode == "create" && i == 0 && preview == null))
                            JsonWindowBindings.PrepareCanvas(go, bindings, i, parent);
                        go.layer = parent ? parent.gameObject.layer : 5;
                        if (slot.particle) go.name = n.name;
                    }
                    if (t.parent != parent) t.SetParent(parent, false);
                    if (i > 0 && (n.active.HasValue || slot.canvasPrefix > 0))
                        t.gameObject.SetActive(n.active ?? true);
                    SetTransform(t, n);
                    if (mode == "create" && i == 0)
                    {
                        if (preview == null)
                        {
                            root.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
                            root.AddComponent<GraphicRaycaster>();
                            root.AddComponent<ModLuaWindow>();
                        }
                        AddControl(t.gameObject, n.kind);
                    }
                }
                if (bindings) bindings.Bind(transforms);
                for (int i = 0; i < nodes.Length; ++i)
                {
                    if (i > 0 && nodes[i].sibling.HasValue) transforms[i].SetSiblingIndex(nodes[i].sibling.Value);
                    SetProperties(transforms[i].gameObject, nodes[i], preview != null);
                }
                root.name = windowName;
                if (mode == "create" && preview == null)
                    root.GetComponent<ModLuaWindow>().Configure(windowName, nodes, transforms);
                return root;
            }
            catch
            {
                Dispose(root);
                throw;
            }
        }

        internal static void Dispose(GameObject go)
        {
            if (!go) return;
            if (Application.isPlaying) UObject.Destroy(go);
            else UObject.DestroyImmediate(go);
        }

        internal void ApplyPatch(GameObject root)
        {
            foreach (var node in nodes)
            {
                Transform t = Find(root.transform, node.path);
                if (!t) throw Invalid("找不到路径 " + node.path);
                if (node.kind != null)
                {
                    t = AddChild(Content(t), node);
                }
                if (t != root.transform)
                {
                    if (node.active.HasValue) t.gameObject.SetActive(node.active.Value);
                    if (node.sibling.HasValue) t.SetSiblingIndex(node.sibling.Value);
                }
                SetTransform(t, node);
                SetProperties(t.gameObject, node);
            }
        }

        static bool IsPrimitive(string kind) => kind == null || kind == "panel" || kind == "image" ||
            kind == "rawImage" || kind == "text" || kind == "button";

        internal static Transform Content(Transform parent)
        {
            if (!parent.TryGetComponent<JsonWidget>(out var widget)) return parent;
            if (!widget.content) throw Invalid(widget.kind + " 没有子节点容器");
            return widget.content;
        }

        internal static Transform AddChild(Transform parent, Node node)
        {
            if (!IsPrimitive(node.kind))
            {
                var widget = JsonWidgetLibrary.Instantiate(node.kind, parent);
                widget.name = node.name;
                widget.gameObject.SetActive(node.active ?? true);
                return widget.transform;
            }
            if (parent.hierarchyCount >= MaxNodes) throw Invalid("窗口节点超限");
            var child = new GameObject(node.name, typeof(RectTransform));
            child.layer = parent.gameObject.layer;
            child.transform.SetParent(parent, false);
            AddControl(child, node.kind);
            return child.transform;
        }

        // 同名兄弟可用 #0/2/1 逐级指定子索引，避免依赖名字或分配 Split 数组。
        static Transform Find(Transform root, string path)
        {
            if (path.Length == 0) return root;
            if (path[0] != '#') return root.Find(path);
            int index = -1;
            for (int i = 1; i <= path.Length; ++i)
            {
                if (i == path.Length || path[i] == '/')
                {
                    if (index < 0 || index >= root.childCount) return null;
                    root = root.GetChild(index);
                    index = -1;
                    continue;
                }
                int digit = path[i] - '0';
                if (digit < 0 || digit > 9 || index > MaxNodes) return null;
                index = index < 0 ? digit : index * 10 + digit;
            }
            return root;
        }

        static Vector2 XY(float[] a) => new Vector2(a[0], a[1]);
        static Vector3 XYZ(float[] a) => new Vector3(a[0], a[1], a.Length == 3 ? a[2] : 0);

        internal static void SetTransform(Transform t, Node n)
        {
            if (n.layer.HasValue) t.gameObject.layer = n.layer.Value;
            if (n.scale != null) t.localScale = XYZ(n.scale);
            if (n.rotation != null) t.localRotation = new Quaternion(n.rotation[0], n.rotation[1], n.rotation[2], n.rotation[3]);
            if (t is RectTransform r)
            {
                if (n.min != null) r.anchorMin = XY(n.min);
                if (n.max != null) r.anchorMax = XY(n.max);
                if (n.pivot != null) r.pivot = XY(n.pivot);
                if (n.size != null) r.sizeDelta = XY(n.size);
                if (n.pos != null) r.anchoredPosition3D = XYZ(n.pos);
            }
            else if (n.pos != null) t.localPosition = XYZ(n.pos);
        }

        static void AddControl(GameObject go, string kind)
        {
            switch (kind)
            {
                case null: case "panel": break;
                case "image": go.AddComponent<Image>().raycastTarget = false; break;
                case "rawImage": go.AddComponent<RawImage>().raycastTarget = false; break;
                case "text":
                    var label = go.AddComponent<Text>();
                    label.font = Resources.Load<Font>("kaiti");
                    label.alignment = TextAnchor.MiddleCenter;
                    label.raycastTarget = false;
                    break;
                case "button":
                    var image = go.AddComponent<Image>();
                    go.AddComponent<Button>().targetGraphic = image;
                    break;
                default: throw Invalid("未知控件 " + kind);
            }
        }

        static T Require<T>(GameObject go) where T : Component =>
            go.TryGetComponent<T>(out var c) ? c : throw Invalid($"{go.name} 缺少 {typeof(T).Name}");

        static T Load<T>(string key) where T : UObject
        {
            if (key.Length == 0) return null;
            CheckAsset(key);
            T asset = ObjectLoader.LoadObject<T>(key);
            return asset ? asset : throw Invalid("找不到资源 " + key);
        }

        internal static void SetProperties(GameObject go, Node n, bool preview = false)
        {
            JsonWidget widget = null;
            if (n.path != null || !IsPrimitive(n.kind)) go.TryGetComponent(out widget);
            if (!preview && n.order.HasValue) Require<Canvas>(go).sortingOrder = n.order.Value;
            if (widget) widget.Apply(n);
            else if (n.textColor != null || n.placeholder != null || n.detail != null || n.value.HasValue ||
                n.isOn.HasValue || n.selected.HasValue || n.options != null)
                throw Invalid(go.name + " 不支持元件专属属性");
            else if (n.text != null || n.fontSize.HasValue || n.alignment.HasValue)
            {
                var label = Require<Text>(go);
                if (n.text != null) label.text = n.text;
                if (n.fontSize.HasValue) label.fontSize = n.fontSize.Value;
                if (n.alignment.HasValue) label.alignment = (TextAnchor)n.alignment.Value;
            }
            if (n.color != null || n.rgba != null || n.raycast.HasValue)
            {
                Graphic graphic = widget && widget.image ? widget.image :
                    widget && widget.caption ? widget.caption : Require<Graphic>(go);
                if (n.color != null)
                {
                    if (!ColorUtility.TryParseHtmlString(n.color, out var color)) throw Invalid("无效颜色 " + n.color);
                    graphic.color = color;
                }
                else if (n.rgba != null) graphic.color = new Color(n.rgba[0], n.rgba[1], n.rgba[2], n.rgba[3]);
                if (n.raycast.HasValue) graphic.raycastTarget = n.raycast.Value;
            }
            if (n.sprite != null || n.sliced.HasValue || n.HasStates) ApplyImage(go, widget, n);
            if (n.texture != null)
            {
                var raw = widget ? widget.portrait : Require<RawImage>(go);
                raw.texture = Load<Texture>(n.texture);
                // 标题页等原窗口会在 Start 装入默认资源，显式指定纹理时保留模组的选择。
                if (!preview && raw.TryGetComponent<Tools.RawImageLoad>(out var loader)) loader.enabled = false;
                if (widget) raw.enabled = raw.texture != null;
            }
            if (n.interactable.HasValue) Require<Selectable>(go).interactable = n.interactable.Value;
            if (n.layout != null) n.layout.Apply(go, widget);
            if (n.screenFit != null)
            {
                if (!(go.transform is RectTransform)) throw Invalid("全屏适配需要 RectTransform");
                go.TryGetComponent<UIFullScreenFit>(out var fit);
                if (n.screenFit == "none")
                {
                    if (fit) fit.Configure(UIFullScreenFit.Mode.None, fit.ReferenceSize);
                }
                else
                {
                    if ((go.TryGetComponent<AspectRatioFitter>(out var aspect) && aspect.enabled && aspect.aspectMode != AspectRatioFitter.AspectMode.None) ||
                        (go.TryGetComponent<ContentSizeFitter>(out var content) && content.enabled &&
                        (content.horizontalFit != ContentSizeFitter.FitMode.Unconstrained || content.verticalFit != ContentSizeFitter.FitMode.Unconstrained)))
                        throw Invalid("该节点已有尺寸适配器，请在外层容器设置全屏适配");
                    if (go.transform.parent && go.transform.parent.TryGetComponent<LayoutGroup>(out var group) && group.enabled &&
                        go.TryGetComponent<LayoutElement>(out var element) && !element.ignoreLayout)
                        throw Invalid("请先开启忽略父布局，再设置全屏适配");
                    if (!fit) fit = go.AddComponent<UIFullScreenFit>();
                    fit.Configure(n.screenFit == "height" ? UIFullScreenFit.Mode.Height :
                        n.screenFit == "width" ? UIFullScreenFit.Mode.Width : UIFullScreenFit.Mode.Cover,
                        n.referenceSize == null ? new Vector2(1920, 1080) : XY(n.referenceSize));
                }
            }
            if (n.HasOutline)
            {
                if (widget && widget.control is Dropdown choices)
                {
                    ApplyOutline(choices.captionText, n);
                    ApplyOutline(choices.itemText, n);
                }
                else
                {
                    ApplyOutline(widget ? widget.caption : Require<Text>(go), n);
                    if (widget && widget.detail) ApplyOutline(widget.detail, n);
                    if (widget && widget.control is InputField input && input.placeholder is Text hint)
                        ApplyOutline(hint, n);
                }
            }
            if (!preview && n.click != null)
            {
                Require<Button>(go);
                if (!go.TryGetComponent<JsonWindowButton>(out var action)) action = go.AddComponent<JsonWindowButton>();
                action.luaAction = IsLuaAction(n.click) ? n.click.Substring(4) : null;
                action.target = n.click.StartsWith("open:", StringComparison.Ordinal) ? n.click.Substring(5) : null;
            }
        }
    }
}
