using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Node = Sango.UI.JsonWindowLayout.Node;

namespace Sango.UI
{
    [Flags]
    public enum WidgetFields
    {
        None = 0, Text = 1, Detail = 2, Click = 4, Toggle = 8, Value = 16,
        Input = 32, Choices = 64, Texture = 128, Children = 256, Image = 512, Interactable = 1024, Outline = 2048
    }

    /// <summary>编辑器和运行时共用同一份白名单。枚举元件不加载预制件。</summary>
    public static class JsonWidgetLibrary
    {
        public const string Folder = "JsonUI/Widgets/";
        public sealed class Item
        {
            public readonly string Id, Category, Title, Resource;
            // 生成器读取的 Common 美术来源。运行时只从固定的 Resource 加载已清理的元件。
            public readonly string StyleSource;
            public readonly int Width, Height;
            public readonly WidgetFields Fields;
            JsonWidget template;

            internal Item(string id, string category, string title, int width, int height, WidgetFields fields, string styleSource = null)
            {
                Id = "ui." + id;
                Resource = Folder + id;
                Category = category;
                Title = title;
                Width = width;
                Height = height;
                Fields = (fields & (WidgetFields.Text | WidgetFields.Choices)) == 0 ? fields : fields | WidgetFields.Outline;
                StyleSource = styleSource;
            }

            public Node NewNode(string name, int parent = 0) => new Node
            {
                kind = Id, name = name, parent = parent, size = new float[] { Width, Height }
            };

            public Node NewPatchNode(string name, string parentPath = "") => new Node
            {
                kind = Id, name = name, path = parentPath, size = new float[] { Width, Height }
            };

            internal void Validate(Node n)
            {
                WidgetFields required = 0;
                if (n.text != null || n.textColor != null || n.alignment.HasValue || n.fontSize.HasValue)
                    required |= WidgetFields.Text;
                if (n.HasOutline) required |= WidgetFields.Outline;
                if (n.layout != null && n.layout.HasGroup) required |= WidgetFields.Children;
                if (n.detail != null) required |= WidgetFields.Detail;
                if (n.click != null || n.HasStates) required |= WidgetFields.Click;
                if (n.value.HasValue) required |= WidgetFields.Value;
                if (n.isOn.HasValue) required |= WidgetFields.Toggle;
                if (n.placeholder != null) required |= WidgetFields.Input;
                if (n.options != null || n.selected.HasValue) required |= WidgetFields.Choices;
                if (n.interactable.HasValue) required |= WidgetFields.Interactable;
                if (n.texture != null) required |= WidgetFields.Texture;
                if (n.sprite != null || n.sliced.HasValue || n.HasStates) required |= WidgetFields.Image;
                if ((required & ~Fields) != 0)
                    throw new InvalidDataException($"{Id} 不支持属性 {required & ~Fields}");
                if (n.order.HasValue) throw new InvalidDataException("元件不能设置画布排序");
            }

            internal JsonWidget Template()
            {
                if (template) return template;
                var prefab = Resources.Load<GameObject>(Resource);
                if (!prefab || !prefab.TryGetComponent<JsonWidget>(out var widget) ||
                    widget.kind != Id || prefab.activeSelf || widget.nodeCount < 1)
                    throw new InvalidDataException("元件预制件缺失或不匹配 " + Id);
                return template = widget;
            }
        }

        const WidgetFields Image = WidgetFields.Image, Text = WidgetFields.Text,
            Children = WidgetFields.Children, Interactive = WidgetFields.Interactable,
            Button = Image | Text | Interactive | WidgetFields.Click;

        public static readonly IReadOnlyList<Item> Items = Array.AsReadOnly(new[]
        {
            new Item("window", "容器", "标题窗框", 720, 480, Image | Text | Children),
            new Item("panel", "容器", "内框", 320, 200, Image | Children),
            new Item("row", "容器", "横向排列", 360, 48, Children),
            new Item("column", "容器", "纵向排列", 240, 200, Children),
            new Item("grid", "容器", "网格", 328, 160, Children),
            new Item("list", "容器", "滚动列表", 300, 180, Image | Children),
            new Item("label", "显示", "正文", 220, 32, Text),
            new Item("title", "显示", "标题条", 150, 36, Text | Image),
            new Item("stat", "显示", "属性数值", 220, 34, Image | Text | WidgetFields.Detail),
            new Item("portrait", "显示", "头像框", 85, 102, Image | WidgetFields.Texture),
            new Item("progress", "显示", "进度条", 220, 16, Image | WidgetFields.Value),
            new Item("line", "显示", "分隔线", 240, 3, Image),
            new Item("button", "操作", "普通按钮", 132, 44, Button),
            new Item("confirm", "操作", "确定按钮", 100, 44, Button),
            new Item("cancel", "操作", "取消按钮", 100, 44, Button),
            new Item("tab", "操作", "标签开关", 136, 40, Image | Text | Interactive | WidgetFields.Toggle),
            new Item("check", "输入", "复选框", 172, 36, Image | Text | Interactive | WidgetFields.Toggle),
            new Item("input", "输入", "输入框", 220, 42, Image | Text | Interactive | WidgetFields.Input),
            new Item("number", "输入", "整数输入", 132, 42, Image | Text | Interactive | WidgetFields.Input),
            new Item("slider", "输入", "滑动条", 220, 26, Image | Interactive | WidgetFields.Value),
            new Item("dropdown", "输入", "下拉选择", 220, 42, Image | Interactive | WidgetFields.Choices),
            new Item("windowClassic", "窗框", "政令窗框", 720, 480, Image | Text | Children, "win_frame"),
            new Item("windowCorner", "窗框", "卷角窗框", 620, 400, Image | Text | Children, "win_frame6"),
            new Item("frameEdge", "窗框", "上下饰边", 320, 200, Image | Children, "win_frame4"),
            new Item("framePaper", "窗框", "底纹内框", 320, 200, Image | Children, "win_frame5"),
            new Item("areaLine", "区域", "四边线框", 260, 150, Children, "area_1"),
            new Item("areaFill", "区域", "填充线框", 260, 150, Image | Children, "area_2"),
            new Item("areaCorner", "区域", "四角装饰", 260, 150, Children, "area_3"),
            new Item("areaDouble", "区域", "双重边角", 260, 150, Children, "area_5"),
            new Item("areaBand", "区域", "横纹区域", 260, 150, Image | Children, "area_6"),
            new Item("dialog", "对话", "对话底板", 640, 192, Image | Text | Children, "bg_panel2"),
            new Item("speech", "对话", "人物对话", 680, 212, Image | Text | WidgetFields.Detail | WidgetFields.Texture, "bg_panel"),
            new Item("portraitThin", "人物", "窄边头像", 76, 90, Image | WidgetFields.Texture, "head_2"),
            new Item("personCard", "人物", "武将名牌", 92, 150, Image | Text | WidgetFields.Detail | WidgetFields.Texture, "person_1"),
            new Item("titleRed", "标题", "朱红标题", 150, 34, Image | Text, "lit_title_red"),
            new Item("titleGreen", "标题", "翠绿标题", 150, 34, Image | Text, "lit_title_green"),
            new Item("titleJade", "标题", "浅绿标题", 150, 34, Image | Text, "lit_title_light_green"),
            new Item("titlePink", "标题", "粉色标题", 150, 34, Image | Text, "lit_title_pink"),
            new Item("cell", "表格", "带线文本格", 132, 30, Text, "textItem"),
            new Item("cellDark", "表格", "深底文本格", 132, 30, Image | Text, "textField_1"),
            new Item("cellLight", "表格", "浅底文本格", 132, 30, Image | Text, "textField_4"),
            new Item("paragraph", "表格", "多行说明框", 360, 108, Image | Text, "textField_8"),
            new Item("cellHeader", "表格", "表头文本格", 132, 30, Image | Text, "textField_9"),
            new Item("statWide", "属性", "宽属性栏", 300, 34, Image | Text | WidgetFields.Detail, "textField_3"),
            new Item("statCompact", "属性", "紧凑属性栏", 168, 28, Image | Text | WidgetFields.Detail, "textField_5"),
            new Item("statLight", "属性", "浅底属性栏", 192, 30, Image | Text | WidgetFields.Detail, "textField_6"),
            new Item("statBlue", "属性", "蓝底属性栏", 192, 30, Image | Text | WidgetFields.Detail, "textField_7"),
            new Item("statMenu", "属性", "菜单属性栏", 192, 30, Image | Text | WidgetFields.Detail, "textField_10"),
            new Item("statAction", "属性", "行动力栏", 214, 36, Image | Text | WidgetFields.Detail, "action_value"),
            new Item("statLevel", "属性", "兵种适性栏", 154, 30, Image | Text | WidgetFields.Detail, "troop_type_lv_field"),
            new Item("statIcon", "属性", "带图标属性栏", 220, 34, Image | Text | WidgetFields.Detail, "textField_with_midIcon"),
            new Item("lineFine", "显示", "细分隔线", 240, 3, Image, "line2"),
            new Item("energy", "显示", "气力条", 200, 14, Image | WidgetFields.Value, "energyframe"),
            new Item("buttonGreen", "按钮", "登庸按钮", 116, 40, Button, "button_2"),
            new Item("buttonOrder", "按钮", "政令按钮", 116, 40, Button, "button_3"),
            new Item("buttonUnit", "按钮", "编制按钮", 118, 32, Button, "button_4"),
            new Item("buttonSmall", "按钮", "小型按钮", 90, 30, Button, "button_5"),
            new Item("buttonAll", "按钮", "一并操作", 90, 36, Button, "button_all"),
            new Item("buttonBlue", "按钮", "深蓝按钮", 100, 32, Button, "button_deep_blue"),
            new Item("buttonViolet", "按钮", "紫圆按钮", 96, 36, Button, "button_egg_purple"),
            new Item("buttonPurple", "按钮", "紫色按钮", 96, 36, Button, "button_purple"),
            new Item("buttonBack", "按钮", "小型取消", 92, 30, Button, "cancelButton"),
            new Item("buttonSky", "按钮", "浅蓝按钮", 116, 34, Button, "zi_light_blue_btn"),
            new Item("buttonGold", "按钮", "淡黄按钮", 116, 34, Button, "zi_light_yellow_btn"),
            new Item("buttonGoldShort", "按钮", "淡黄短按钮", 88, 34, Button, "zi_light_yellow_short_btn"),
            new Item("menuOk", "菜单", "菜单确定", 96, 46, Button, "menu_okBtn"),
            new Item("menuBack", "菜单", "菜单返回", 96, 46, Button, "menu_retunBtn"),
            new Item("menuMain", "菜单", "主菜单按钮", 350, 54, Button, "menu_item_btn"),
            new Item("menuCommand", "菜单", "指令菜单", 130, 34, Button, "menuItem"),
            new Item("menuCity", "菜单", "都市菜单", 96, 34, Button, "menuItem2"),
            new Item("menuTurn", "菜单", "进度菜单", 138, 34, Button, "menuItem3"),
            new Item("menuSub", "菜单", "二级菜单", 130, 32, Button, "menuSubItem1"),
            new Item("menuSubAlt", "菜单", "二级菜单窄", 130, 32, Button, "menuSubItem2"),
            new Item("sort", "表格", "排序表头", 112, 32, Button, "sort_button_1"),
            new Item("collapse", "图标", "收起", 28, 24, Image | Interactive | WidgetFields.Click, "mini_btn"),
            new Item("expand", "图标", "展开", 28, 24, Image | Interactive | WidgetFields.Click, "max_btn"),
            new Item("previous", "图标", "上一页", 30, 30, Image | Interactive | WidgetFields.Click, "page/prevPage"),
            new Item("next", "图标", "下一页", 30, 30, Image | Interactive | WidgetFields.Click, "page/nextPage"),
            new Item("select", "表格", "选择标记", 24, 24, Image | Interactive | WidgetFields.Toggle, "selectItem"),
            new Item("toggleRange", "切换", "范围切换", 98, 32, Image | Text | Interactive | WidgetFields.Toggle, "toggle_2"),
            new Item("toggleBlue", "切换", "浅蓝切换", 90, 30, Image | Text | Interactive | WidgetFields.Toggle, "toggle_light_blue"),
            new Item("toggleSetting", "切换", "设置选项卡", 178, 38, Image | Text | Interactive | WidgetFields.Toggle, "toggle_setting"),
            new Item("inputMenu", "输入", "菜单输入框", 188, 40, Image | Text | Interactive | WidgetFields.Input, "InputField2"),
            new Item("scrollHorizontal", "输入", "横向滚动条", 234, 18, Image | Interactive | WidgetFields.Value, "Scrollbar_h"),
            new Item("scrollVertical", "输入", "纵向滚动条", 18, 180, Image | Interactive | WidgetFields.Value, "Scrollbar_v")
        });

        static readonly Dictionary<string, Item> ById = Index();

        static Dictionary<string, Item> Index()
        {
            var map = new Dictionary<string, Item>(Items.Count, StringComparer.Ordinal);
            foreach (var item in Items) map.Add(item.Id, item);
            return map;
        }

        public static bool TryGet(string id, out Item item)
        {
            item = null;
            return id != null && ById.TryGetValue(id, out item);
        }

        internal static Item Require(string id) => TryGet(id, out var item)
            ? item : throw new InvalidDataException("未登记的界面元件 " + id);

        internal static JsonWidget Instantiate(string id, Transform parent)
        {
            var template = Require(id).Template();
            if (parent.hierarchyCount + template.nodeCount > JsonWindowLayout.MaxNodes)
                throw new InvalidDataException("元件展开后超出窗口节点上限");
            return UnityEngine.Object.Instantiate(template, parent, false);
        }

        /// <summary>只创建一个不可交互的预览元件。拖动时直接改 RectTransform，结束后调用 Capture。</summary>
        public static JsonWidget Preview(Node node, RectTransform parent)
        {
            if (node == null || !parent) throw new ArgumentNullException();
            // 预览可能挂在已有数千节点的编辑器下，展开预算只对独立构造的窗口计数。
            var widget = UnityEngine.Object.Instantiate(Require(node.kind).Template(), parent, false);
            try
            {
                widget.name = node.name;
                DisableInput(widget.gameObject);
                JsonWindowLayout.SetTransform(widget.transform, node);
                JsonWindowLayout.SetProperties(widget.gameObject, node, true);
                widget.gameObject.SetActive(node.active ?? true);
                return widget;
            }
            catch
            {
                JsonWindowLayout.Dispose(widget.gameObject);
                throw;
            }
        }

        internal static void DisableInput(GameObject root)
        {
            var group = root.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            // 仅屏蔽指针命中，保留各个控件本来的普通态或禁用态。
            group.interactable = true;
        }
    }
}
