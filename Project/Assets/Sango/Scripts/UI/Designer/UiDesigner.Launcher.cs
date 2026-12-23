using UnityEngine;
using UnityEngine.UI;
using Node = Sango.UI.JsonWindowLayout.Node;

namespace Sango.UI
{
    public sealed partial class UiDesigner
    {
        const string Launcher = "UiDesignerLauncher";

        // 入口仅属于项目子窗口。用独立元件读取相邻按钮的外观，避免继承其点击事件。
        public static void Install(RectTransform project)
        {
            if (!project || !project.gameObject.scene.IsValid() || !project.TryGetComponent<UIStartProject>(out _)) return;
            var menu = project.Find("layout_1") as RectTransform;
            if (!menu || menu.Find(Launcher)) return;

            var template = menu.Find("addPerson") ?? menu.Find("editPerson");
            if (!template || !template.TryGetComponent<Button>(out var sample)) return;
            var node = new Node { kind = "ui.menuMain", name = Launcher, text = "界面工坊" };
            node.CaptureTransform((RectTransform)template);
            var caption = sample.GetComponentInChildren<Text>(true);
            if (caption)
            {
                JsonWindowLayout.CaptureOutline(caption, node);
                node.outline ??= "none";
            }
            var widget = JsonWidgetLibrary.Preview(node, menu);
            try
            {
                StyleLauncher(widget, sample, caption);
                var portrait = menu.Find("portraitEditor");
                if (portrait) widget.transform.SetSiblingIndex(portrait.GetSiblingIndex() + 1);
                FitProjectMenu(menu);
                widget.GetComponent<CanvasGroup>().blocksRaycasts = true;
                ((Button)widget.control).onClick.AddListener(() => Show());
            }
            catch
            {
                DeleteObject(widget.gameObject);
                throw;
            }
        }

        static void FitProjectMenu(RectTransform menu)
        {
            // 项目页原本使用负间距。按当前可见项所需的实际高度扩容，保留自定义布局的多余空间。
            if (!menu.TryGetComponent<VerticalLayoutGroup>(out var rows) || !rows.enabled ||
                rows.childControlHeight || rows.spacing >= 0) return;
            int count = 0;
            float height = rows.padding.vertical;
            foreach (RectTransform item in menu)
            {
                if (!item.gameObject.activeSelf || (item.TryGetComponent<LayoutElement>(out var element) && element.ignoreLayout))
                    continue;
                height += item.sizeDelta.y;
                count++;
            }
            if (count < 2 || (rows.childForceExpandHeight && menu.rect.height + rows.spacing >= height)) return;
            rows.spacing = 2;
            float required = height + rows.spacing * (count - 1);
            if (menu.rect.height < required)
                menu.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, required);
        }

        static void StyleLauncher(JsonWidget widget, Button sample, Text caption)
        {
            var button = (Button)widget.control;
            button.transition = sample.transition;
            button.colors = sample.colors;
            button.spriteState = sample.spriteState;
            if (sample.navigation.mode != Navigation.Mode.Explicit) button.navigation = sample.navigation;
            if (sample.TryGetComponent<LayoutElement>(out var layout) && layout.enabled && !layout.ignoreLayout)
            {
                var cell = widget.gameObject.AddComponent<LayoutElement>();
                cell.minWidth = layout.minWidth;
                cell.minHeight = layout.minHeight;
                cell.preferredWidth = layout.preferredWidth;
                cell.preferredHeight = layout.preferredHeight;
                cell.flexibleWidth = layout.flexibleWidth;
                cell.flexibleHeight = layout.flexibleHeight;
                cell.layoutPriority = layout.layoutPriority;
            }
            if (sample.image)
            {
                var bg = widget.image;
                bg.sprite = sample.image.sprite;
                bg.type = sample.image.type;
                bg.preserveAspect = sample.image.preserveAspect;
                bg.pixelsPerUnitMultiplier = sample.image.pixelsPerUnitMultiplier;
                bg.material = sample.image.material;
                bg.color = sample.image.color;
            }
            if (!caption) return;
            var label = widget.caption;
            if (caption.font) label.font = caption.font;
            label.material = caption.material;
            label.fontSize = caption.fontSize;
            label.fontStyle = caption.fontStyle;
            label.alignment = caption.alignment;
            label.color = caption.color;
            label.resizeTextForBestFit = caption.resizeTextForBestFit;
            label.resizeTextMinSize = caption.resizeTextMinSize;
            label.resizeTextMaxSize = caption.resizeTextMaxSize;
            if (caption.transform.parent != sample.transform) return;
            label.rectTransform.anchorMin = caption.rectTransform.anchorMin;
            label.rectTransform.anchorMax = caption.rectTransform.anchorMax;
            label.rectTransform.pivot = caption.rectTransform.pivot;
            label.rectTransform.sizeDelta = caption.rectTransform.sizeDelta;
            label.rectTransform.anchoredPosition = caption.rectTransform.anchoredPosition;
        }
    }
}
