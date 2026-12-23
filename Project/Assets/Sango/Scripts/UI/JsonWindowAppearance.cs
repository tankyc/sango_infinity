using System;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Pool;
using UnityEngine.UI;

namespace Sango.UI
{
    public sealed partial class JsonWindowLayout
    {
        static void ApplyImage(GameObject root, JsonWidget widget, Node node)
        {
            // 旧窗口的 Button 可能把子物体上的 Image 作为换图目标。
            var button = node.HasStates ? Require<Button>(root) : null;
            var image = widget ? widget.image : button && button.image ? button.image : Require<Image>(root);
            if (node.sprite != null) image.sprite = Load<UnityEngine.Sprite>(node.sprite);
            if (node.sliced.HasValue) image.type = node.sliced.Value ? Image.Type.Sliced : Image.Type.Simple;
            if (!button) return;

            // 省略字段保留预制件中的图，空串显式清空。键盘选中与悬停共用高亮图。
            var state = button.spriteState;
            if (node.highlighted != null)
                state.selectedSprite = state.highlightedSprite = Load<UnityEngine.Sprite>(node.highlighted);
            if (node.pressed != null) state.pressedSprite = Load<UnityEngine.Sprite>(node.pressed);
            if (node.disabled != null) state.disabledSprite = Load<UnityEngine.Sprite>(node.disabled);
            button.targetGraphic = image;
            button.spriteState = state;
            button.transition = Selectable.Transition.SpriteSwap;
        }

        // 子项尺寸属于自身，排列参数属于内容区。分开处理才能正确编辑 ScrollRect 和窗框。
        [Serializable]
        public sealed class Layout
        {
            public string type;
            public float[] padding, spacing, cellSize;
            public int? childAlignment, columns, rows;
            public bool? controlWidth, controlHeight, expandWidth, expandHeight, reverse;
            public float[] minimum, preferred, flexible;
            public bool? ignore;

            internal bool HasGroup => type != null || padding != null || childAlignment.HasValue ||
                spacing != null || GridSettings || LinearSettings;
            bool GridSettings => columns.HasValue || rows.HasValue || cellSize != null;
            bool LinearSettings => controlWidth.HasValue || controlHeight.HasValue || expandWidth.HasValue ||
                expandHeight.HasValue || reverse.HasValue;
            bool HasElement => ignore.HasValue || minimum != null || preferred != null || flexible != null;

            internal void Validate()
            {
                if (type != null && type != "free" && type != "row" && type != "column" && type != "grid")
                    throw Invalid("未知排列类型 " + type);
                if (columns < 0 || columns > MaxNodes || rows < 0 || rows > MaxNodes ||
                    (rows.HasValue && columns.HasValue) || childAlignment < 0 || childAlignment > 8)
                    throw Invalid("布局行列数或对齐方式错误");
                if ((type == "grid" && LinearSettings) || ((type == "row" || type == "column") && GridSettings) ||
                    (GridSettings && LinearSettings)) throw Invalid("排列参数不匹配");
                if (padding != null)
                    foreach (float p in padding)
                        if ((int)p != p) throw Invalid("内边距需要整数");
                if (cellSize != null && (cellSize[0] <= 0 || cellSize[1] <= 0))
                    throw Invalid("网格单元尺寸必须为正");
                if (InvalidSize(preferred) || InvalidSize(minimum) || InvalidSize(flexible))
                    throw Invalid("布局尺寸下限为 -1");
            }

            static bool InvalidSize(float[] v) => v != null && (v[0] < -1 || v[1] < -1);

            public void Apply(GameObject root)
            {
                root.TryGetComponent<JsonWidget>(out var widget);
                Apply(root, widget);
            }

            internal void Apply(GameObject root, JsonWidget widget)
            {
                Validate();
                if (!(root.transform is RectTransform)) throw Invalid("布局需要 RectTransform");
                if (HasGroup)
                {
                    if (widget && !widget.content) throw Invalid("元件没有可排列的内容区");
                    var target = widget ? widget.content.gameObject : root;
                    target.TryGetComponent<LayoutGroup>(out var group);
                    if (!group && type != "free")
                    {
                        switch (type)
                        {
                            case "row": group = target.AddComponent<HorizontalLayoutGroup>(); break;
                            case "column": group = target.AddComponent<VerticalLayoutGroup>(); break;
                            case "grid": group = target.AddComponent<GridLayoutGroup>(); break;
                            default: throw Invalid("新布局需要 type");
                        }
                        if (group is HorizontalOrVerticalLayoutGroup created)
                        {
                            created.childControlWidth = created.childControlHeight = false;
                            created.childForceExpandWidth = created.childForceExpandHeight = false;
                        }
                    }
                    if (group) Configure(group);
                }
                if (!HasElement) return;
                if (!root.TryGetComponent<LayoutElement>(out var element)) element = root.AddComponent<LayoutElement>();
                if (ignore.HasValue) element.ignoreLayout = ignore.Value;
                if (minimum != null) { element.minWidth = minimum[0]; element.minHeight = minimum[1]; }
                if (preferred != null) { element.preferredWidth = preferred[0]; element.preferredHeight = preferred[1]; }
                if (flexible != null) { element.flexibleWidth = flexible[0]; element.flexibleHeight = flexible[1]; }
            }

            static string Kind(LayoutGroup group) => group is HorizontalLayoutGroup ? "row" :
                group is VerticalLayoutGroup ? "column" : group is GridLayoutGroup ? "grid" : null;

            void Configure(LayoutGroup group)
            {
                if (type != null && type != "free" && type != Kind(group))
                    throw Invalid("原布局组件类型不同，改用对应的容器 kind 或 free");
                if ((GridSettings && !(group is GridLayoutGroup)) ||
                    (LinearSettings && !(group is HorizontalOrVerticalLayoutGroup)))
                    throw Invalid("排列参数与目标布局不匹配");
                if (type != null) group.enabled = type != "free";
                if (childAlignment.HasValue) group.childAlignment = (TextAnchor)childAlignment.Value;
                if (padding != null)
                {
                    var p = group.padding;
                    if (p.left != padding[0] || p.right != padding[1] || p.top != padding[2] || p.bottom != padding[3])
                        group.padding = new RectOffset((int)padding[0], (int)padding[1], (int)padding[2], (int)padding[3]);
                }
                if (group is GridLayoutGroup grid)
                {
                    if (spacing != null) grid.spacing = XY(spacing);
                    if (cellSize != null) grid.cellSize = XY(cellSize);
                    int? count = columns ?? rows;
                    if (count.HasValue)
                    {
                        grid.constraint = count == 0 ? GridLayoutGroup.Constraint.Flexible :
                            columns.HasValue ? GridLayoutGroup.Constraint.FixedColumnCount : GridLayoutGroup.Constraint.FixedRowCount;
                        if (count > 0) grid.constraintCount = count.Value;
                    }
                    if (grid.cellSize.x + grid.spacing.x <= 0 || grid.cellSize.y + grid.spacing.y <= 0)
                        throw Invalid("网格步长必须为正");
                }
                if (group is HorizontalOrVerticalLayoutGroup line)
                {
                    if (spacing != null) line.spacing = spacing[group is HorizontalLayoutGroup ? 0 : 1];
                    if (controlWidth.HasValue) line.childControlWidth = controlWidth.Value;
                    if (controlHeight.HasValue) line.childControlHeight = controlHeight.Value;
                    if (expandWidth.HasValue) line.childForceExpandWidth = expandWidth.Value;
                    if (expandHeight.HasValue) line.childForceExpandHeight = expandHeight.Value;
                    if (reverse.HasValue) line.reverseArrangement = reverse.Value;
                }
            }

            public static Layout Capture(GameObject root, JsonWidget widget = null)
            {
                if (!widget) root.TryGetComponent(out widget);
                var target = widget && widget.content ? widget.content.gameObject : root;
                target.TryGetComponent<LayoutGroup>(out var group);
                root.TryGetComponent<LayoutElement>(out var item);
                if (!group && !item) return null;
                var data = new Layout();
                if (item)
                {
                    if (item.ignoreLayout) data.ignore = true;
                    if (item.minWidth != -1 || item.minHeight != -1)
                        data.minimum = new[] { item.minWidth, item.minHeight };
                    if (item.preferredWidth != -1 || item.preferredHeight != -1)
                        data.preferred = new[] { item.preferredWidth, item.preferredHeight };
                    if (item.flexibleWidth != -1 || item.flexibleHeight != -1)
                        data.flexible = new[] { item.flexibleWidth, item.flexibleHeight };
                }
                if (!group) return data.HasElement ? data : null;
                data.type = group.enabled ? Kind(group) : "free";
                var p = group.padding;
                data.padding = new float[] { p.left, p.right, p.top, p.bottom };
                data.childAlignment = (int)group.childAlignment;
                if (group is GridLayoutGroup grid)
                {
                    data.cellSize = new[] { grid.cellSize.x, grid.cellSize.y };
                    data.spacing = new[] { grid.spacing.x, grid.spacing.y };
                    if (grid.constraint == GridLayoutGroup.Constraint.FixedRowCount) data.rows = grid.constraintCount;
                    else data.columns = grid.constraint == GridLayoutGroup.Constraint.FixedColumnCount ? grid.constraintCount : 0;
                }
                if (group is HorizontalOrVerticalLayoutGroup line)
                {
                    data.spacing = new[] { line.spacing, line.spacing };
                    data.controlWidth = line.childControlWidth;
                    data.controlHeight = line.childControlHeight;
                    data.expandWidth = line.childForceExpandWidth;
                    data.expandHeight = line.childForceExpandHeight;
                    data.reverse = line.reverseArrangement;
                }
                return data;
            }
        }

        static Layout ReadLayout(JsonTextReader r)
        {
            Expect(r, JsonToken.StartObject);
            var data = new Layout();
            int seen = 0;
            while (r.Read() && r.TokenType == JsonToken.PropertyName)
            {
                int bit;
                switch ((string)r.Value)
                {
                    case "type": bit = 1; data.type = ReadString(r); break;
                    case "padding": bit = 2; data.padding = Vector(r, 4); break;
                    case "spacing": bit = 4; data.spacing = Vector(r, 2); break;
                    case "cellSize": bit = 8; data.cellSize = Vector(r, 2); break;
                    case "childAlignment": bit = 16; data.childAlignment = ReadInt(r); break;
                    case "columns": bit = 32; data.columns = ReadInt(r); break;
                    case "rows": bit = 64; data.rows = ReadInt(r); break;
                    case "controlWidth": bit = 128; data.controlWidth = ReadBool(r); break;
                    case "controlHeight": bit = 256; data.controlHeight = ReadBool(r); break;
                    case "expandWidth": bit = 512; data.expandWidth = ReadBool(r); break;
                    case "expandHeight": bit = 1024; data.expandHeight = ReadBool(r); break;
                    case "reverse": bit = 2048; data.reverse = ReadBool(r); break;
                    case "minimum": bit = 4096; data.minimum = Vector(r, 2); break;
                    case "preferred": bit = 8192; data.preferred = Vector(r, 2); break;
                    case "flexible": bit = 16384; data.flexible = Vector(r, 2); break;
                    case "ignore": bit = 32768; data.ignore = ReadBool(r); break;
                    default: throw Invalid("未知布局属性 " + r.Value);
                }
                if ((seen & bit) != 0) throw Invalid("重复布局属性");
                seen |= bit;
            }
            if (r.TokenType != JsonToken.EndObject || seen == 0) throw Invalid("布局配置为空或不完整");
            data.Validate();
            return data;
        }

        static void ValidateOutline(Node n)
        {
            if (n.outline != null && n.outline != "TextOutline" && n.outline != "Outline" &&
                n.outline != "Shadow" && n.outline != "none") throw Invalid("未知描边类型 " + n.outline);
            if (n.outlineWidth < 0 || n.outlineWidth > 8) throw Invalid("描边宽度应为 0 到 8");
            if (n.gray.HasValue && n.outline != null && n.outline != "TextOutline")
                throw Invalid("灰度需要 TextOutline");
            if (n.outline == "none" && (n.outlineColor != null || n.outlineWidth.HasValue))
                throw Invalid("已关闭描边");
        }

        static void ApplyOutline(Text text, Node n)
        {
            ValidateOutline(n);
            Color color = default;
            if (n.outlineColor != null && !ColorUtility.TryParseHtmlString(n.outlineColor, out color))
                throw Invalid("无效描边颜色 " + n.outlineColor);
            string mode = n.outline ?? "TextOutline";
            // 原窗口的大多数文字已经使用该材质。保留旧组件的启用状态和浮点颜色精度。
            if (mode == "TextOutline" && text.TryGetComponent<TextOutline>(out var current) &&
                current.enabled && !text.TryGetComponent<Shadow>(out var shadow))
            {
                SetShader(text, current, n, color);
                return;
            }
            // 仅切换启用状态，保留旧控制器的组件引用。Outline 是 Shadow 的派生类。
            using var _ = ListPool<Shadow>.Get(out var effects);
            text.GetComponents(effects);
            Shadow selected = null;
            foreach (var effect in effects)
            {
                if (!selected && ((mode == "Outline" && effect is Outline) ||
                    (mode == "Shadow" && effect.GetType() == typeof(Shadow)))) selected = effect;
                effect.enabled = effect == selected;
            }
            using var lease = ListPool<TextOutline>.Get(out var shaders);
            text.GetComponents(shaders);
            for (int i = 0; i < shaders.Count; ++i) shaders[i].enabled = mode == "TextOutline" && i == 0;
            if (mode == "TextOutline")
            {
                var fx = shaders.Count == 0 ? text.gameObject.AddComponent<TextOutline>() : shaders[0];
                SetShader(text, fx, n, color);
                return;
            }
            if (text.material == TextOutline.SharedMaterial) text.material = null;
            if (mode == "none") return;
            if (!selected) selected = mode == "Outline" ? text.gameObject.AddComponent<Outline>() : text.gameObject.AddComponent<Shadow>();
            if (n.outlineColor != null) selected.effectColor = color;
            if (n.outlineWidth.HasValue) selected.effectDistance = new Vector2(n.outlineWidth.Value, -n.outlineWidth.Value);
        }

        static void SetShader(Text text, TextOutline fx, Node n, Color color)
        {
            var material = TextOutline.SharedMaterial;
            if (!material) throw Invalid("找不到 OutlineMat");
            if (text.material != material) text.material = material;
            if (n.outlineColor != null)
            {
                Color32 a = fx.m_OutlineColor, b = color;
                if (a.r != b.r || a.g != b.g || a.b != b.b || a.a != b.a)
                    fx.m_OutlineColor = color;
            }
            if (n.outlineWidth.HasValue) fx.m_OutlineWidth = n.outlineWidth.Value;
            if (n.gray.HasValue) fx.m_gray = n.gray.Value;
            if (text.isActiveAndEnabled) text.SetVerticesDirty();
        }

        public static void CaptureOutline(Text text, Node n)
        {
            n.outline = null;
            n.outlineColor = null;
            n.outlineWidth = null;
            n.gray = null;
            if (text.TryGetComponent<TextOutline>(out var fx) && fx.enabled)
            {
                n.outline = "TextOutline";
                n.outlineColor = "#" + ColorUtility.ToHtmlStringRGBA(fx.m_OutlineColor);
                n.outlineWidth = fx.m_OutlineWidth;
                n.gray = fx.m_gray;
                return;
            }
            using var _ = ListPool<Shadow>.Get(out var effects);
            text.GetComponents(effects);
            foreach (var effect in effects)
            {
                if (!effect.enabled) continue;
                n.outline = effect is Outline ? "Outline" : "Shadow";
                n.outlineColor = "#" + ColorUtility.ToHtmlStringRGBA(effect.effectColor);
                n.outlineWidth = Mathf.Abs(effect.effectDistance.x);
                return;
            }
            if (fx || effects.Count != 0) n.outline = "none";
        }
    }
}
