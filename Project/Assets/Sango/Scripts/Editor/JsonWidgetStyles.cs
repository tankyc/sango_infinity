using System;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI.Editor
{
    public static partial class JsonWidgetBuilder
    {
        static void BuildStyle(JsonWidget w, RectTransform r, JsonWidgetLibrary.Item item, string id)
        {
            string skin = item.StyleSource;
            if ((item.Fields & WidgetFields.Click) != 0)
            {
                int slash = skin.IndexOf('/');
                var source = slash < 0 ? Common(skin).transform : Common(skin.Substring(0, slash)).transform.Find(skin.Substring(slash + 1));
                var original = source.GetComponent<Button>();
                var image = id == "sort" ? source.Find("Background").GetComponent<Image>() : source.GetComponent<Image>();
                w.image = Picture(r, image.sprite, true);
                w.image.color = image.color;
                var button = r.gameObject.AddComponent<Button>();
                w.control = button;
                button.targetGraphic = w.image;
                button.transition = original.transition == Selectable.Transition.SpriteSwap
                    ? Selectable.Transition.SpriteSwap : Selectable.Transition.ColorTint;
                button.spriteState = original.spriteState;
                button.colors = original.colors;
                if ((item.Fields & WidgetFields.Text) == 0) return;
                var originalText = source.GetComponentInChildren<Text>(true);
                var label = Child(r, "Label", 4, 1);
                w.caption = Label(label, item.Title, Mathf.Clamp(originalText.fontSize, 15, Math.Min(22, item.Height - 10)));
                w.caption.color = originalText.color;
                w.caption.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(1, -1);
                if (id == "sort")
                {
                    label.offsetMax = new Vector2(-19, -1);
                    foreach (string part in new[] { "up", "down" })
                    {
                        var arrow = Child(r, part);
                        arrow.anchorMin = arrow.anchorMax = new Vector2(1, .5f);
                        arrow.anchoredPosition = new Vector2(-12, part == "up" ? 5 : -5);
                        arrow.sizeDelta = new Vector2(12, 8);
                        Picture(arrow, Art(skin, part));
                    }
                }
                return;
            }
            if ((item.Fields & WidgetFields.Toggle) != 0)
            {
                bool nested = id == "select" || id == "toggleRange";
                w.image = Picture(r, Art(skin, nested ? "Background" : null), true);
                var original = Common(skin).GetComponent<Toggle>();
                var toggle = r.gameObject.AddComponent<Toggle>();
                toggle.targetGraphic = w.image;
                toggle.graphic = Picture(Child(r, "Selected"), nested ? Art(skin, "Background/Checkmark") :
                    original.graphic.GetComponent<Image>().sprite);
                if ((item.Fields & WidgetFields.Text) != 0)
                    w.caption = Label(Child(r, "Label"), item.Title, id == "toggleSetting" ? 20 : 16);
                w.control = toggle;
                return;
            }
            if ((item.Fields & WidgetFields.Children) != 0 && id != "dialog")
            {
                Frame(w, r, skin);
                return;
            }
            switch (id)
            {
                case "dialog":
                case "speech":
                    bool speech = id == "speech";
                    var left = Child(r, "Left");
                    var right = Child(r, "Right");
                    left.anchorMax = new Vector2(.76f, 1);
                    right.anchorMin = new Vector2(.76f, 0);
                    if (speech)
                    {
                        // 人物对话左幅使用透明窗口，头像缩放随底板变化。
                        var avatar = Child(r, "Avatar");
                        avatar.anchorMin = new Vector2(.09f, .12f);
                        avatar.anchorMax = new Vector2(.31f, .85f);
                        avatar.SetAsFirstSibling();
                        Portrait(w, avatar);
                        var speaker = Child(r, "Name");
                        speaker.anchorMin = new Vector2(.1f, .045f);
                        speaker.anchorMax = new Vector2(.35f, .23f);
                        w.detail = Label(speaker, "武将", 23);
                    }
                    w.image = Picture(left, Art(skin, "bg_3"), true);
                    Picture(right, Art(skin, "bg_2"), true);
                    right.offsetMax = new Vector2(0, -5);
                    right.offsetMin = new Vector2(-1, 0);
                    var body = Child(r, "Body");
                    body.anchorMin = new Vector2(speech ? .4f : .1f, .21f);
                    body.anchorMax = new Vector2(.91f, .81f);
                    w.caption = Label(body, "对话内容", 22);
                    if (!speech) w.content = Child(r, "Content", 32, 24);
                    break;
                case "portraitThin":
                case "personCard":
                    bool card = id == "personCard";
                    var frame = card ? Child(r, "Frame") : r;
                    if (card) frame.anchorMin = new Vector2(0, .32f);
                    w.image = Picture(frame, Art(skin));
                    Portrait(w, Child(frame, "Portrait", 3, 3));
                    if (!card) break;
                    var name = Child(r, "Name");
                    name.anchorMin = new Vector2(0, .16f);
                    name.anchorMax = new Vector2(1, .31f);
                    Picture(name, Art(skin, "namebg"));
                    w.caption = Label(Child(name, "Label"), "武将", 16);
                    var detail = Child(r, "Feature");
                    detail.anchorMax = new Vector2(1, .15f);
                    Picture(detail, Art(skin, "featurebg"));
                    w.detail = Label(Child(detail, "Label"), "特技", 16);
                    break;
                case "cell":
                    foreach (string part in new[] { "line", "line_1" })
                    {
                        var line = Child(r, part);
                        float x = part == "line" ? 0 : 1;
                        line.anchorMin = new Vector2(x, 0);
                        line.anchorMax = new Vector2(x, 1);
                        line.sizeDelta = new Vector2(1, 0);
                        Picture(line, Art(skin, part));
                    }
                    w.caption = Label(Child(r, "Label", 2), "姓名", 17);
                    break;
                case "lineFine":
                    w.image = Picture(r, Art(skin, "line"));
                    break;
                case "energy":
                    w.image = Picture(r, Art(skin));
                    w.fill = Picture(Child(r, "Fill", 2, 2), Art(skin, "energy"));
                    w.fill.type = Image.Type.Filled;
                    w.fill.fillMethod = Image.FillMethod.Horizontal;
                    w.fill.color = new Color32(245, 190, 89, 255);
                    w.fill.fillAmount = .72f;
                    break;
                case "inputMenu":
                    Build(w, r, "input");
                    w.image.sprite = Art(skin);
                    break;
                case "scrollVertical":
                case "scrollHorizontal":
                    bool vertical = id == "scrollVertical";
                    w.image = Picture(r, Art(skin), true);
                    var handle = Picture(Child(Child(r, "Sliding Area", 2, 2), "Handle"), Art(skin, "Sliding Area/Handle"), true);
                    var scroll = r.gameObject.AddComponent<Scrollbar>();
                    scroll.handleRect = handle.rectTransform;
                    scroll.targetGraphic = handle;
                    scroll.direction = vertical ? Scrollbar.Direction.BottomToTop : Scrollbar.Direction.LeftToRight;
                    scroll.size = .28f;
                    w.control = scroll;
                    break;
                default:
                    if ((item.Fields & WidgetFields.Detail) != 0)
                    {
                        var title = Child(r, "Title");
                        var value = Child(r, "Value");
                        float ratio = id == "statWide" ? .32f : id == "statCompact" ? .36f : .46f;
                        title.anchorMax = new Vector2(ratio, 1);
                        value.anchorMin = new Vector2(ratio, 0);
                        Picture(title, Art(skin, id == "statAction" ? "title_2" : "title"));
                        w.image = Picture(value, Art(skin));
                        w.caption = Label(Child(title, "Label", 2), id == "statAction" ? "行动力" : "兵力", 17);
                        w.detail = Label(Child(value, "Label", 7), "1,280", 17);
                        w.detail.alignment = TextAnchor.MiddleRight;
                        if (id == "statIcon")
                        {
                            var icon = Child(r, "Icon");
                            icon.anchorMin = icon.anchorMax = new Vector2(ratio, .5f);
                            icon.sizeDelta = new Vector2(16, 16);
                            Picture(icon, Art(skin, "icon"));
                        }
                    }
                    else if ((item.Fields & WidgetFields.Text) != 0)
                    {
                        w.image = Picture(r, Art(skin));
                        w.caption = Label(Child(r, "Label", 4, 2), item.Title, id.StartsWith("title", StringComparison.Ordinal) ? 20 : 17);
                        if (id == "paragraph") w.caption.alignment = TextAnchor.UpperLeft;
                    }
                    else throw new InvalidOperationException(id);
                    break;
            }
        }

        static void Portrait(JsonWidget w, RectTransform image)
        {
            w.portrait = image.gameObject.AddComponent<RawImage>();
            w.portrait.raycastTarget = false;
            w.portrait.enabled = false;
        }

        static void Frame(JsonWidget w, RectTransform r, string skin)
        {
            string background = skin == "win_frame" || skin == "area_2" ? "bg" :
                skin == "win_frame4" ? "c" : "d";
            bool window = skin == "win_frame" || skin == "win_frame6";
            foreach (RectTransform part in Common(skin).transform)
            {
                if (part.GetComponent<Selectable>()) continue;
                var target = Decoration(part, r);
                if (part.name == "titleframe" && target.TryGetComponent<Image>(out var banner))
                    banner.color = new Color32(68, 85, 90, 255);
                if (part.name == background && (window || skin == "win_frame4" || skin == "win_frame5" ||
                    skin == "area_2" || skin == "area_6"))
                {
                    w.image = target.GetComponent<Image>();
                    w.image.raycastTarget = true;
                }
                if (part.name == "title")
                {
                    var title = part.GetComponent<Text>() ? target : Child(target, "Label");
                    w.caption = Label(title, "标题", skin == "win_frame6" ? 22 : 26);
                    w.caption.alignment = TextAnchor.MiddleLeft;
                    w.caption.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(1, -1);
                }
            }
            w.content = Child(r, "Content", window ? 26 : 14, window ? 54 : 14);
        }

        // 只复制装饰图及其几何数据，不能克隆原始窗口的按钮事件、脚本或引用。
        static RectTransform Decoration(RectTransform src, RectTransform parent)
        {
            var dst = Child(parent, src.name);
            dst.anchorMin = src.anchorMin;
            dst.anchorMax = src.anchorMax;
            dst.pivot = src.pivot;
            dst.sizeDelta = src.sizeDelta;
            dst.anchoredPosition = src.anchoredPosition;
            dst.localRotation = src.localRotation;
            dst.localScale = src.localScale;
            if (src.TryGetComponent<Image>(out var image))
            {
                var copy = Picture(dst, image.sprite);
                copy.type = image.type;
                copy.color = image.color;
                copy.fillCenter = image.fillCenter;
            }
            foreach (RectTransform nested in src)
                if (nested.GetComponent<Image>() && !nested.GetComponent<Selectable>()) Decoration(nested, dst);
            dst.gameObject.SetActive(src.gameObject.activeSelf);
            return dst;
        }
    }
}
