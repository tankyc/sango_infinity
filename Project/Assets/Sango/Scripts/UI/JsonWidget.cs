using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using Node = Sango.UI.JsonWindowLayout.Node;

namespace Sango.UI
{
    /// <summary>复合元件的可编辑部位由预制件直接引用，不按子节点名字猜测。</summary>
    [DisallowMultipleComponent]
    public sealed class JsonWidget : MonoBehaviour
    {
        public string kind;
        public int nodeCount;
        public RectTransform content;
        public Text caption, detail;
        public Image image, fill;
        public RawImage portrait;
        public Selectable control;

        internal void Apply(Node n)
        {
            JsonWidgetLibrary.Require(kind).Validate(n);

            if (n.text != null)
            {
                if (control is InputField input) input.SetTextWithoutNotify(n.text);
                else caption.text = n.text;
            }
            if (n.textColor != null)
            {
                if (!ColorUtility.TryParseHtmlString(n.textColor, out var color))
                    throw new InvalidDataException("无效文字颜色 " + n.textColor);
                caption.color = color;
            }
            if (n.fontSize.HasValue) caption.fontSize = n.fontSize.Value;
            if (n.alignment.HasValue) caption.alignment = (TextAnchor)n.alignment.Value;
            if (n.detail != null) detail.text = n.detail;
            if (n.placeholder != null) ((Text)((InputField)control).placeholder).text = n.placeholder;
            if (n.isOn.HasValue) ((Toggle)control).SetIsOnWithoutNotify(n.isOn.Value);
            if (n.value.HasValue)
            {
                if (control is Slider slider) slider.SetValueWithoutNotify(n.value.Value);
                else if (control is Scrollbar bar) bar.SetValueWithoutNotify(n.value.Value);
                else fill.fillAmount = n.value.Value;
            }
            if (n.options != null || n.selected.HasValue)
            {
                var dropdown = (Dropdown)control;
                if (n.options != null)
                {
                    dropdown.ClearOptions();
                    foreach (string option in n.options) dropdown.options.Add(new Dropdown.OptionData(option));
                }
                int index = n.selected ?? 0;
                if ((uint)index >= dropdown.options.Count) throw new InvalidDataException("下拉选项越界");
                dropdown.SetValueWithoutNotify(index);
                dropdown.RefreshShownValue();
            }
        }

        // 主图、按钮各态图和头像的资源路径留在原始节点。运行时 Sprite 名称不能还原模组路径。
        public void Capture(Node node)
        {
            if (node == null || node.kind != kind) throw new ArgumentException("元件与节点类型不一致");
            node.CaptureTransform((RectTransform)transform);
            node.layout = JsonWindowLayout.Layout.Capture(gameObject, this);
            node.active = gameObject.activeSelf;
            if (image && (image.type == Image.Type.Simple || image.type == Image.Type.Sliced))
                node.sliced = image.type == Image.Type.Sliced;
            if (caption)
            {
                node.text = control is InputField input ? input.text : caption.text;
                node.fontSize = caption.fontSize;
                node.alignment = (int)caption.alignment;
                JsonWindowLayout.CaptureOutline(caption, node);
                if (image) node.textColor = "#" + ColorUtility.ToHtmlStringRGBA(caption.color);
            }
            Graphic surface = image ? (Graphic)image : caption;
            if (surface)
            {
                var color = surface.color;
                node.color = null;
                node.rgba = new[] { color.r, color.g, color.b, color.a };
                node.raycast = surface.raycastTarget;
                if (surface == caption) node.textColor = null;
            }
            if (control is InputField edit) node.placeholder = ((Text)edit.placeholder).text;
            if (detail) node.detail = detail.text;
            if (control) node.interactable = control.interactable;
            if (control is Toggle toggle) node.isOn = toggle.isOn;
            if (control is Slider slider) node.value = slider.value;
            if (control is Scrollbar bar) node.value = bar.value;
            if (fill) node.value = fill.fillAmount;
            if (control is Dropdown dropdown)
            {
                JsonWindowLayout.CaptureOutline(dropdown.captionText, node);
                node.selected = dropdown.value;
                node.options = new string[dropdown.options.Count];
                for (int i = 0; i < node.options.Length; ++i) node.options[i] = dropdown.options[i].text;
            }
        }
    }
}
