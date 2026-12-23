using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using UObject = UnityEngine.Object;
using SpriteAsset = UnityEngine.Sprite;

namespace Sango.UI.Editor
{
    /// <summary>只提取原美术资源和装饰层。所有交互组件、目标引用和事件从空白状态构建。</summary>
    public static partial class JsonWidgetBuilder
    {
        public const string Output = "Assets/Sango/Resources/" + JsonWidgetLibrary.Folder;

        [MenuItem("Sango/JSON UI/重新生成内置元件")]
        public static void Generate()
        {
            string folder = "Assets/Sango/Resources";
            foreach (string part in JsonWidgetLibrary.Folder.TrimEnd('/').Split('/'))
            {
                if (!AssetDatabase.IsValidFolder(folder + "/" + part)) AssetDatabase.CreateFolder(folder, part);
                folder += "/" + part;
            }
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var item in JsonWidgetLibrary.Items) SaveWidget(item);
            }
            finally { AssetDatabase.StopAssetEditing(); }
        }

        static void SaveWidget(JsonWidgetLibrary.Item item)
        {
            string name = item.Id.Substring(3);
            var root = new GameObject(name, typeof(RectTransform));
            root.SetActive(false);
            try
            {
                var rect = (RectTransform)root.transform;
                rect.sizeDelta = new Vector2(item.Width, item.Height);
                var w = root.AddComponent<JsonWidget>();
                w.kind = item.Id;
                if (item.StyleSource == null) Build(w, rect, name);
                else BuildStyle(w, rect, item, name);
                var nodes = root.GetComponentsInChildren<Transform>(true);
                w.nodeCount = nodes.Length;
                foreach (var t in nodes) t.gameObject.layer = 5;
                foreach (var selectable in root.GetComponentsInChildren<Selectable>(true))
                    selectable.navigation = new Navigation { mode = Navigation.Mode.None };
                PrefabUtility.SaveAsPrefabAsset(root, Output + name + ".prefab", out bool saved);
                if (!saved) throw new InvalidOperationException("无法生成 " + item.Id);
            }
            finally { UObject.DestroyImmediate(root); }
        }

        static GameObject Common(string name) => AssetDatabase.LoadAssetAtPath<GameObject>(
            JsonWindowExporter.Source + "/Common/" + name + ".prefab");

        static SpriteAsset Art(string name, string path = null)
        {
            var root = Common(name).transform;
            var sprite = (path == null ? root : root.Find(path)).GetComponent<Image>().sprite;
            if (!sprite) throw new InvalidOperationException($"{name} / {path} 缺少图片");
            return sprite;
        }

        static SpriteAsset Builtin(string name) =>
            AssetDatabase.GetBuiltinExtraResource<SpriteAsset>("UI/Skin/" + name + ".psd");

        static RectTransform Child(Transform parent, string name, float x = 0, float y = 0)
        {
            var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            r.SetParent(parent, false);
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = new Vector2(x, y);
            r.offsetMax = -r.offsetMin;
            return r;
        }

        static Image Picture(RectTransform r, SpriteAsset sprite, bool raycast = false)
        {
            var image = r.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            if (sprite && sprite.border != Vector4.zero) image.type = Image.Type.Sliced;
            image.raycastTarget = raycast;
            return image;
        }

        static Text Label(RectTransform r, string value, int size = 22)
        {
            var label = r.gameObject.AddComponent<Text>();
            label.font = Resources.Load<Font>("kaiti");
            label.text = value;
            label.alignment = TextAnchor.MiddleCenter;
            label.fontSize = size;
            label.color = new Color32(255, 246, 222, 255);
            label.raycastTarget = false;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            return label;
        }

        static void Build(JsonWidget w, RectTransform r, string name)
        {
            var go = r.gameObject;
            switch (name)
            {
                case "window":
                case "panel":
                    bool window = name == "window";
                    foreach (RectTransform original in Common(window ? "win_frame3" : "panel_frame").transform)
                    {
                        var dest = Child(r, original.name);
                        dest.anchorMin = original.anchorMin;
                        dest.anchorMax = original.anchorMax;
                        dest.pivot = original.pivot;
                        dest.sizeDelta = original.sizeDelta;
                        dest.anchoredPosition = original.anchoredPosition;
                        dest.localRotation = original.localRotation;
                        dest.localScale = original.localScale;
                        if (original.TryGetComponent<Image>(out var source))
                        {
                            var image = Picture(dest, source.sprite, original.name == "bg");
                            image.type = source.type;
                            image.color = source.color;
                            if (original.name == "titleframe") image.color = new Color32(68, 85, 90, 255);
                            if (original.name == "bg") w.image = image;
                        }
                        else
                        {
                            w.caption = Label(dest, "窗口标题", 27);
                            w.caption.alignment = TextAnchor.MiddleLeft;
                            w.caption.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(1, -1);
                        }
                    }
                    w.content = Child(r, "Content", window ? 26 : 10, window ? 54 : 10);
                    break;
                case "row":
                case "column":
                case "list":
                    bool list = name == "list";
                    w.content = r;
                    if (list)
                    {
                        w.image = Picture(r, Art("panel_frame", "bg"), true);
                        var view = Child(r, "Viewport", 4, 4);
                        view.gameObject.AddComponent<RectMask2D>();
                        w.content = Child(view, "Content");
                        w.content.anchorMin = Vector2.up;
                        w.content.pivot = new Vector2(.5f, 1);
                        w.content.sizeDelta = Vector2.zero;
                        w.content.anchoredPosition = Vector2.zero;
                        w.content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                        var scroll = go.AddComponent<ScrollRect>();
                        scroll.content = w.content;
                        scroll.viewport = view;
                        scroll.horizontal = false;
                        scroll.scrollSensitivity = 24;
                        scroll.movementType = ScrollRect.MovementType.Clamped;
                    }
                    var group = name == "row" ? (HorizontalOrVerticalLayoutGroup)go.AddComponent<HorizontalLayoutGroup>()
                        : w.content.gameObject.AddComponent<VerticalLayoutGroup>();
                    group.childAlignment = TextAnchor.UpperCenter;
                    group.spacing = 6;
                    group.childControlWidth = group.childControlHeight = false;
                    group.childForceExpandWidth = group.childForceExpandHeight = false;
                    break;
                case "grid":
                    w.content = r;
                    var grid = go.AddComponent<GridLayoutGroup>();
                    grid.cellSize = new Vector2(104, 44);
                    grid.spacing = new Vector2(8, 8);
                    grid.childAlignment = TextAnchor.UpperCenter;
                    break;
                case "line":
                    w.image = Picture(r, Art("line", "line"));
                    break;
                case "label":
                    w.caption = Label(r, "正文");
                    break;
                case "title":
                    w.image = Picture(r, Art("lit_title_blue"));
                    w.caption = Label(Child(r, "Label"), "标题");
                    break;
                case "stat":
                    w.image = Picture(r, Art("textField_2"));
                    var title = Child(r, "Title");
                    title.anchorMax = new Vector2(.45f, 1);
                    Picture(title, Art("textField_2", "title"));
                    w.caption = Label(Child(title, "Label"), "资金", 19);
                    var number = Child(r, "Detail", 10);
                    number.anchorMin = new Vector2(.45f, 0);
                    w.detail = Label(number, "1280", 20);
                    w.detail.alignment = TextAnchor.MiddleRight;
                    break;
                case "portrait":
                    w.image = Picture(r, Art("head"));
                    Picture(Child(r, "Inner", 7, 7), Art("head", "bg"));
                    w.portrait = Child(r, "Portrait", 10, 10).gameObject.AddComponent<RawImage>();
                    w.portrait.raycastTarget = false;
                    w.portrait.enabled = false;
                    break;
                case "progress":
                    w.image = Picture(r, Art("progress"));
                    w.fill = Picture(Child(r, "Fill", 2, 2), Art("progress", "durability"));
                    w.fill.type = Image.Type.Filled;
                    w.fill.fillMethod = Image.FillMethod.Horizontal;
                    w.fill.color = new Color32(139, 216, 193, 255);
                    w.fill.fillAmount = .65f;
                    break;
                case "button":
                case "confirm":
                case "cancel":
                    string style = name == "button" ? "button_1" : name == "confirm" ? "button_ok" : "button_cancel";
                    w.image = Picture(r, Art(style), true);
                    var button = go.AddComponent<Button>();
                    button.targetGraphic = w.image;
                    button.spriteState = Common(style).GetComponent<Button>().spriteState;
                    button.transition = Selectable.Transition.SpriteSwap;
                    w.control = button;
                    w.caption = Label(Child(r, "Label", 5, 2), name == "button" ? "操作" : name == "confirm" ? "确定" : "取消");
                    w.caption.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(1, -1);
                    break;
                case "tab":
                case "check":
                    bool check = name == "check";
                    var target = r;
                    if (check)
                    {
                        Picture(r, null, true).color = Color.clear;
                        target = Child(r, "Box");
                        target.anchorMin = target.anchorMax = new Vector2(0, .5f);
                        target.sizeDelta = new Vector2(26, 26);
                        target.anchoredPosition = new Vector2(14, 0);
                    }
                    w.image = Picture(target, check ? Builtin("UISprite") : Art("toggle_3"), !check);
                    if (check) w.image.color = new Color32(231, 224, 204, 255);
                    var mark = Picture(Child(target, "Selected"), check ? Builtin("Checkmark") : Art("toggle_3", "sel"));
                    var toggle = go.AddComponent<Toggle>();
                    toggle.targetGraphic = w.image;
                    toggle.graphic = mark;
                    w.control = toggle;
                    w.caption = Label(Child(r, "Label"), check ? "选项" : "标签", 20);
                    if (check)
                    {
                        w.caption.rectTransform.offsetMin = new Vector2(36, 0);
                        w.caption.alignment = TextAnchor.MiddleLeft;
                    }
                    break;
                case "input":
                case "number":
                    w.image = Picture(r, Art("InputField"), true);
                    var input = go.AddComponent<InputField>();
                    w.control = input;
                    input.targetGraphic = w.image;
                    var hint = Label(Child(r, "Hint", 10), name == "number" ? "整数" : "请输入", 20);
                    hint.color = new Color32(196, 194, 185, 210);
                    input.placeholder = hint;
                    w.caption = Label(Child(r, "Text", 10), "", 20);
                    w.caption.alignment = hint.alignment = TextAnchor.MiddleLeft;
                    w.caption.supportRichText = false;
                    input.textComponent = w.caption;
                    if (name == "number") input.contentType = InputField.ContentType.IntegerNumber;
                    break;
                case "slider":
                    w.image = Picture(Child(r, "Track", 0, 6), Art("slider", "Background"), true);
                    var fill = Picture(Child(Child(r, "Fill Area", 3, 8), "Fill"), Art("slider", "Fill Area/Fill"));
                    var handle = Picture(Child(Child(r, "Handle Area", 8), "Handle"), Art("slider", "Handle Slide Area/Handle"), true);
                    handle.rectTransform.sizeDelta = new Vector2(16, 0);
                    var slider = go.AddComponent<Slider>();
                    slider.targetGraphic = handle;
                    slider.fillRect = fill.rectTransform;
                    slider.handleRect = handle.rectTransform;
                    slider.SetValueWithoutNotify(.5f);
                    w.control = slider;
                    break;
                case "dropdown":
                    DropdownControl(w, r);
                    break;
                default: throw new InvalidOperationException(name);
            }
        }

        static void DropdownControl(JsonWidget w, RectTransform r)
        {
            var source = DefaultControls.CreateDropdown(new DefaultControls.Resources
            {
                standard = Builtin("UISprite"), background = Builtin("Background"),
                checkmark = Builtin("Checkmark"), dropdown = Builtin("DropdownArrow"),
                mask = Builtin("UIMask")
            });
            try
            {
                var original = source.GetComponent<Dropdown>();
                while (source.transform.childCount != 0) source.transform.GetChild(0).SetParent(r, false);
                w.image = Picture(r, Art("InputField"), true);
                var dropdown = r.gameObject.AddComponent<Dropdown>();
                w.control = dropdown;
                dropdown.targetGraphic = w.image;
                dropdown.template = original.template;
                dropdown.captionText = original.captionText;
                dropdown.itemText = original.itemText;
                dropdown.captionText.color = Color.white;
                dropdown.captionText.font = dropdown.itemText.font = Resources.Load<Font>("kaiti");
                dropdown.captionText.fontSize = 20;
                dropdown.itemText.fontSize = 18;
                dropdown.itemText.text = "选项";
                var arrow = r.Find("Arrow").GetComponent<Image>();
                var plate = Child(r, "ArrowPlate");
                plate.anchorMin = plate.anchorMax = new Vector2(1, .5f);
                plate.anchoredPosition = arrow.rectTransform.anchoredPosition;
                plate.sizeDelta = new Vector2(22, 22);
                Picture(plate, Builtin("UISprite")).color = new Color32(231, 224, 204, 255);
                plate.SetSiblingIndex(arrow.transform.GetSiblingIndex());
                arrow.raycastTarget = false;
                dropdown.itemText.transform.parent.GetComponent<RectTransform>().sizeDelta = new Vector2(0, 30);
                dropdown.captionText.raycastTarget = dropdown.itemText.raycastTarget = false;
                dropdown.options.Add(new Dropdown.OptionData("选项一"));
                dropdown.options.Add(new Dropdown.OptionData("选项二"));
                dropdown.RefreshShownValue();
            }
            finally { UObject.DestroyImmediate(source); }
        }
    }
}
