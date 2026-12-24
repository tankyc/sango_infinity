using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using Node = Sango.UI.JsonWindowLayout.Node;
using Layout = Sango.UI.JsonWindowLayout.Layout;

namespace Sango.UI
{
    public sealed partial class UiDesigner
    {
        RectTransform properties;
        ScrollRect propertyScroll;
        Text propertyTitle;
        int y;
        static readonly string[] alignment = { "左上", "中上", "右上", "左中", "居中", "右中", "左下", "中下", "右下" };
        static readonly string[] modes = { "free", "row", "column", "grid" };
        static readonly string[] fitKeys = { "none", "height", "width", "cover" };
        static readonly string[] fitLabels = { "原始布局", "等高裁剪", "等宽裁剪", "自动铺满" };
        static readonly string[] effects = { "none", "TextOutline", "Outline", "Shadow" };

        void BuildInspector()
        {
            propertyTitle = Label(right, "属性", 18, 0, 314, 54, 20, Gold);
            Tint(At(right, "Rule", 16, 54, 316, 1), Edge);
            properties = Scroll(Fill(right, "Properties", 14, 58, 14, 8), out propertyScroll);
        }

        static float Number(string v)
        {
            if (!float.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float a) ||
                float.IsNaN(a) || Mathf.Abs(a) > 1000000) throw new FormatException("请输入有效数字");
            return a;
        }
        static int Integer(string v) => int.Parse(v, CultureInfo.InvariantCulture);
        static string Num(float x) => x.ToString("0.###", CultureInfo.InvariantCulture);
        static string Hex(Color color) => "#" + ColorUtility.ToHtmlStringRGBA(color);
        static string ColorValue(string text)
        {
            text = text.Trim();
            if (!text.StartsWith("#")) text = "#" + text;
            if (!ColorUtility.TryParseHtmlString(text, out var c)) throw new FormatException("颜色格式为 #RRGGBB 或 #RRGGBBAA");
            return Hex(c);
        }

        void Section(string name)
        {
            y += 6;
            Label(properties, name, 2, y, 316, 36, 16, Jade);
            y += 40;
        }

        void EditText(string title, string value, Action<Node, string> change, bool large = false)
        {
            int i = Primary;
            int h = large ? 76 : 34;
            Label(properties, title, 2, y, 96, 34, 16, Muted);
            Field(properties, title, value, 98, y, 220, h, v => Property(i, n => change(n, v), redraw:false), multiline:large);
            y += h + 7;
        }

        void VectorFields(string title, float[] values, Action<Node,float[]> change)
        {
            int i = Primary;
            Label(properties, title, 2, y, 96, 34, 16, Muted);
            float width = 226f / values.Length;
            for (int j = 0; j < values.Length; j++)
            {
                int slot = j;
                Field(properties, title + slot, Num(values[j]), 98 + j * width, y, width - 6, 34, v =>
                {
                    var next = (float[])values.Clone();
                    next[slot] = Number(v);
                    Property(i, n => change(n, next), redraw:false);
                    values[slot] = next[slot];
                });
            }
            y += 41;
        }

        void Flag(string title, bool value, Action<Node,bool> change, bool rebuild = false)
        {
            int i = Primary;
            Label(properties, title, 2, y, 216, 34, 16, Muted);
            Btn(properties, value ? "开启" : "关闭", 226, y, 92, 34,
                () => Property(i, n => change(n, !value), rebuild), value ? Deep : Tile, value ? Jade : Muted, 15);
            y += 41;
        }

        void Options(string title, string[] labels, int active, Action<int> choose, int columns = 4)
        {
            Section(title);
            float w = 322f / columns;
            for (int i = 0; i < labels.Length; i++)
            {
                int option = i;
                Btn(properties, labels[i], 2 + w * (i % columns), y + (i / columns) * 38, w - 6, 32,
                    () => choose(option), active == i ? Deep : Tile, active == i ? Jade : Bright, 15);
            }
            y += 38 * ((labels.Length + columns - 1) / columns);
        }

        void ImageSlot(string title, string key, string value, Action<Node,string> set)
        {
            int i = Primary;
            Label(properties, title, 2, y, 90, 34, 16, Muted);
            Field(properties, key, value, 98, y, 144, 34,
                v => Property(i, n => set(n, v.Trim()), redraw:false), "默认或路径");
            Btn(properties, "选图", 248, y, 70, 34, () => PickAsset(i, key), Deep, Jade, 15);
            y += 41;
        }

        void Inspect(bool reset)
        {
            propertyScroll.StopMovement();
            if (reset) properties.anchoredPosition = Vector2.zero;
            Clear(properties);
            y = 6;
            int i = Primary;
            if (i < 0 || selection.Count > 1 || doc.IsLocked(i))
            {
                propertyTitle.text = i < 0 ? "属性" : selection.Count > 1 ? "已选 " + selection.Count + " 个节点" : "已锁定";
                Label(properties, i < 0 ? "选择画布或层级里的节点以编辑。" :
                    selection.Count > 1 ? (IncludesOriginal() ? "已选中原节点，可对同级自由布局子项移动、对齐。单选可编辑属性。" :
                        "可整体移动、对齐、复制、删除或存为模板。单选可编辑属性。") :
                    "请在层级中解锁节点或上级容器。", 4, 0, 310, 98, 16, Muted);
                properties.sizeDelta = Vector2.zero;
                return;
            }
            var n = doc.Nodes[i];
            var r = views[i];
            var native = original?.Source(i);
            var widget = r.GetComponent<JsonWidget>();
            var fields = WidgetFields.None;
            if (JsonWidgetLibrary.TryGet(n.kind, out var item)) fields = item.Fields;
            else switch (n.kind)
            {
                case "text": fields = WidgetFields.Text | WidgetFields.Outline; break;
                case "image": fields = WidgetFields.Image; break;
                case "rawImage": fields = WidgetFields.Texture; break;
                case "button": fields = WidgetFields.Image | WidgetFields.Interactable | WidgetFields.Click; break;
            }
            bool Has(WidgetFields f) => (fields & f) != 0;
            var current = UiDesignDocument.Clone(n);
            if (widget) widget.Capture(current);
            else
            {
                current.layout = Layout.Capture(r.gameObject);
                if (r.TryGetComponent<Text>(out var label)) JsonWindowLayout.CaptureOutline(label, current);
            }
            propertyTitle.text = (native ? "原版    /    " : "属性    /    ") + (item?.Title ?? n.kind ?? "根容器");
            if (native)
            {
                Label(properties, i == 0 ? UiOriginalWindow.Title(windowName) : n.name, 2, y, 188, 34, 16);
                Btn(properties, "还原本项", 204, y, 114, 34,
                    () => Structure(() => { original.Reset(i); return new[] { i }; }), Deep, Jade, 15);
                y += 40;
                if (!(native is RectTransform))
                {
                    Section("特效或非界面节点    /    可在层级中切换显隐");
                    properties.sizeDelta = new Vector2(0, y);
                    return;
                }
            }
            else if (i > 0) EditText("名称", n.name, (a,v) => a.name = v.Trim());
            if (i == 0 && (!native || native.TryGetComponent<Canvas>(out _)))
                EditText("画布层级", (n.order ?? (native ? native.GetComponent<Canvas>().sortingOrder : 0)).ToString(),
                    (a,v) => a.order = Integer(v));
            if (!ScreenFitFields(i, r, native))
            {
                Section(Driven(i) ? "变换    /    由父级排列控制" : "变换    /    X 与 Y");
                VectorFields("位置", Pair(r.anchoredPosition), (a,v) => a.pos = new[] { v[0], v[1], r.anchoredPosition3D.z });
                VectorFields(r.anchorMin == r.anchorMax ? "宽高" : "尺寸增量", Pair(r.sizeDelta), (a,v) => a.size = v);
                VectorFields("缩放", Pair(r.localScale), (a,v) => a.scale = new[] { v[0], v[1], r.localScale.z });
                VectorFields("轴心", Pair(r.pivot), (a,v) => a.pivot = v);
                VectorFields("锚点下限", Pair(r.anchorMin), (a,v) => a.min = v);
                VectorFields("锚点上限", Pair(r.anchorMax), (a,v) => a.max = v);
            }
            EditText("旋转角度", Num(r.localEulerAngles.z), (a,v) =>
            {
                var q = Quaternion.Euler(0, 0, Number(v));
                a.rotation = new[] { q.x, q.y, q.z, q.w };
            });

            if (Has(WidgetFields.Text))
            {
                var label = widget ? widget.caption : r.GetComponent<Text>();
                Section("文字");
                EditText("内容", current.text ?? label.text, (a,v) => a.text = v, true);
                if (Has(WidgetFields.Detail)) EditText("副文字", current.detail, (a,v) => a.detail = v);
                if (Has(WidgetFields.Input)) EditText("占位文字", current.placeholder, (a,v) => a.placeholder = v);
                EditText("字号", label.fontSize.ToString(), (a,v) => a.fontSize = Integer(v));
                EditText("字色", Hex(label.color), (a,v) =>
                {
                    if (widget && widget.image) a.textColor = ColorValue(v);
                    else { a.textColor = null; a.color = ColorValue(v); a.rgba = null; }
                });
                Options("文字对齐", alignment, (int)label.alignment, j => Property(i, a => a.alignment = j), 3);
            }
            if (Has(WidgetFields.Outline))
            {
                var mode = current.outline ?? "none";
                Options("描边方式", new[] { "关闭", "TextOutline", "Outline", "Shadow" }, Array.IndexOf(effects, mode),
                    j => Property(i, a =>
                    {
                        a.outline = effects[j];
                        if (j != 1) a.gray = null;
                        if (j == 0) { a.outlineColor = null; a.outlineWidth = null; }
                    }), 2);
                if (mode != "none")
                {
                    EditText("描边宽度", Num(current.outlineWidth ?? 1), (a,v) =>
                    { a.outline = mode; a.outlineWidth = Number(v); });
                    EditText("描边颜色", current.outlineColor ?? "#000000FF", (a,v) =>
                    { a.outline = mode; a.outlineColor = ColorValue(v); });
                    if (mode == "TextOutline") Flag("灰度", current.gray == true, (a,v) => { a.outline = mode; a.gray = v; });
                }
            }

            Graphic surface = widget ? (widget.image ? (Graphic)widget.image : widget.caption) : r.GetComponent<Graphic>();
            if (Has(WidgetFields.Image | WidgetFields.Texture))
            {
                Section("图像    /    PNG 与套图");
                if (Has(WidgetFields.Image))
                {
                    var image = widget ? widget.image : r.GetComponent<Image>();
                    ImageSlot("主图", "sprite", n.sprite, (a,v) => a.sprite = v);
                    Flag("九宫格拉伸", image.type == Image.Type.Sliced, (a,v) => a.sliced = v);
                    if (UiDesignAssets.SupportsStates(n))
                    {
                        ImageSlot("悬停", "highlighted", n.highlighted, (a,v) => a.highlighted = v);
                        ImageSlot("按下", "pressed", n.pressed, (a,v) => a.pressed = v);
                        ImageSlot("禁用", "disabled", n.disabled, (a,v) => a.disabled = v);
                    }
                }
                if (Has(WidgetFields.Texture)) ImageSlot("纹理", "texture", n.texture, (a,v) => a.texture = v);
                if (surface) EditText("图像颜色", Hex(surface.color), (a,v) => { a.color = ColorValue(v); a.rgba = null; });
            }
            if (surface && (!native || native.GetComponent<Graphic>()))
                Flag("接收点击", n.raycast ?? (native ? native.GetComponent<Graphic>().raycastTarget : surface.raycastTarget),
                    (a,v) => a.raycast = v);
            if (Has(WidgetFields.Interactable | WidgetFields.Value | WidgetFields.Click)) Section("控件设置");
            if (Has(WidgetFields.Interactable))
                Flag("允许交互", (widget ? widget.control : r.GetComponent<Selectable>()).interactable, (a,v) => a.interactable = v);
            if (Has(WidgetFields.Click) && !native)
            {
                EditText("点击动作", n.click, (a,v) =>
                {
                    a.click = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
                    if (original != null && JsonWindowLayout.IsLuaAction(a.click))
                        throw new InvalidOperationException("Lua 动作仅用于自建窗口");
                });
                Label(properties, original == null ? "close  /  open:window_mod_名称  /  lua:add" :
                    "close  或  open:window_mod_名称", 2, y, 316, 32, 14, Muted);
                y += 36;
            }
            if (original == null && JsonWindowLayout.CanChange(fields))
            {
                EditText("变化动作", n.change, (a,v) => a.change = string.IsNullOrWhiteSpace(v) ? null : v.Trim());
                Label(properties, Has(WidgetFields.Input) ? "结束输入时触发，例如 lua:rename" :
                    "值变化时触发，例如 lua:refresh", 2, y, 316, 32, 15, Muted);
                y += 36;
            }
            if (Has(WidgetFields.Toggle)) Flag("选中状态", current.isOn == true, (a,v) => a.isOn = v);
            if (Has(WidgetFields.Value)) EditText("值 0～1", Num(current.value ?? 0), (a,v) => a.value = Number(v));
            if (Has(WidgetFields.Choices))
            {
                EditText("每行一项", string.Join("\n", current.options), (a,v) =>
                {
                    a.options = v.Replace("\r", "").Split('\n');
                    a.selected = Mathf.Min(a.selected ?? 0, a.options.Length - 1);
                }, true);
                EditText("选项序号", (current.selected ?? 0).ToString(), (a,v) => a.selected = Integer(v));
            }
            LayoutFields(i, current.layout ?? new Layout());
            properties.sizeDelta = new Vector2(0, y + 24);
        }

        bool ScreenFitFields(int i, RectTransform r, Transform native)
        {
            var fit = r.GetComponent<UIFullScreenFit>();
            int mode = fit && fit.enabled ? (int)fit.FitMode : 0;
            var design = mode == 0 ? new Vector2(1920, 1080) : fit.ReferenceSize;
            if (mode == 0 && r.anchorMin == r.anchorMax && r.rect.width >= 1 && r.rect.height >= 1)
                design = r.rect.size;
            Options("全屏适配    /    跟随父级尺寸", fitLabels, mode, next =>
            {
                if (next == mode) return;
                Property(i, a =>
                {
                    bool inherited = native && native.TryGetComponent<UIFullScreenFit>(out var source) &&
                        source.enabled && source.FitMode != UIFullScreenFit.Mode.None;
                    a.screenFit = next == 0 && !inherited ? null : fitKeys[next];
                    a.referenceSize = next == 0 ? null : Pair(mode == 0 ? design : fit.ReferenceSize);
                }, true);
            }, 2);
            if (mode == 0) return false;
            VectorFields("设计宽高", Pair(design), (a,v) =>
            {
                a.screenFit = fitKeys[mode];
                a.referenceSize = v;
            });
            Label(properties, mode == 1 ? "高度对齐，左右超出时居中裁剪" :
                mode == 2 ? "宽度对齐，上下超出时居中裁剪" : "等比铺满，超出部分居中裁剪", 2, y, 316, 30, 15, Muted);
            y += 36;
            return true;
        }

        static Layout Arrangement(Node a) => a.layout ??= new Layout();

        void LayoutFields(int i, Layout l)
        {
            if (Container(i))
            {
                string type = l.type ?? "free";
                Options("子项排列", new[] { "自由", "横排", "纵排", "网格" }, Array.IndexOf(modes, type), j =>
                {
                    if (type == modes[j]) return;
                    Property(i, a =>
                    {
                        if (a.kind == "ui.list" && j != 0 && j != 2)
                            throw new InvalidOperationException("滚动列表支持纵排和自由布局");
                        if (j != 0 && (a.kind == "ui.row" || a.kind == "ui.column" || a.kind == "ui.grid"))
                            a.kind = "ui." + modes[j];
                        a.layout = new Layout { type = modes[j], minimum = l.minimum, preferred = l.preferred,
                            flexible = l.flexible, ignore = l.ignore };
                    }, true);
                });
                if (type != "free")
                {
                    VectorFields("左 右 上 下", l.padding ?? new float[4], (a,v) => Arrangement(a).padding = v);
                    VectorFields("间隔", l.spacing ?? new float[2], (a,v) => Arrangement(a).spacing = v);
                    if (type == "grid")
                    {
                        VectorFields("单元宽高", l.cellSize ?? new[] { 100f,100f }, (a,v) => Arrangement(a).cellSize = v);
                        EditText("列数", (l.columns ?? 0).ToString(), (a,v) =>
                        { var d = Arrangement(a); d.rows = null; d.columns = Integer(v); });
                        EditText("行数", (l.rows ?? 0).ToString(), (a,v) =>
                        { var d = Arrangement(a); d.columns = null; d.rows = Integer(v); });
                    }
                    else
                    {
                        Flag("控制子项宽度", l.controlWidth == true, (a,v) => Arrangement(a).controlWidth = v);
                        Flag("控制子项高度", l.controlHeight == true, (a,v) => Arrangement(a).controlHeight = v);
                        Flag("扩展宽度", l.expandWidth == true, (a,v) => Arrangement(a).expandWidth = v);
                        Flag("扩展高度", l.expandHeight == true, (a,v) => Arrangement(a).expandHeight = v);
                        Flag("逆序排列", l.reverse == true, (a,v) => Arrangement(a).reverse = v);
                    }
                    Options("子项对齐", alignment, l.childAlignment ?? 0,
                        j => Property(i, a => Arrangement(a).childAlignment = j), 3);
                }
            }
            if (i == 0) return;
            Section("自身布局    /    -1 为默认");
            Flag("忽略父布局", l.ignore == true, (a,v) => Arrangement(a).ignore = v, true);
            VectorFields("最小尺寸", l.minimum ?? new[] { -1f,-1f }, (a,v) => Arrangement(a).minimum = v);
            VectorFields("首选尺寸", l.preferred ?? new[] { -1f,-1f }, (a,v) => Arrangement(a).preferred = v);
            VectorFields("弹性权重", l.flexible ?? new[] { -1f,-1f }, (a,v) => Arrangement(a).flexible = v);
        }
    }
}
