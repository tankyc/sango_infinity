using System;
using System.Collections.Generic;
using Sango.UI.Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    /// <summary>原版窗口只读预览。只新建静态显示需要的组件，绝不实例化来源对象或复制事件。</summary>
    public static class UiOriginalPreview
    {
        static readonly Type[] RectOnly = { typeof(RectTransform) };

        /// <summary>输入与输出均按 GetComponentsInChildren&lt;Transform&gt;(true) 的顺序，使用完销毁第 0 项。</summary>
        public static RectTransform[] Build(Transform[] sources, RectTransform parent)
            => Build(sources, parent, true);

        // 需要叠加补丁时先保留未激活根，等属性全部设置完成后再统一启用。
        internal static RectTransform[] Build(Transform[] sources, RectTransform parent, bool activate)
        {
            if (sources == null) throw new ArgumentNullException(nameof(sources));
            if (!parent) throw new ArgumentNullException(nameof(parent));
            if (sources.Length == 0 || sources.Length > JsonWindowLayout.MaxNodes)
                throw new InvalidOperationException("原始窗口节点数超限或为空");
            if (!sources[0] || parent.IsChildOf(sources[0])) throw new InvalidOperationException("预览不能写入原窗口");

            var result = new RectTransform[sources.Length];
            var copies = new Dictionary<Transform, RectTransform>(sources.Length);
            var controls = new List<Selectable>();
            var components = new List<Component>(8);
            GameObject root = null;
            try
            {
                for (int i = 0; i < sources.Length; i++)
                {
                    var source = sources[i];
                    var owner = parent;
                    if (!source || copies.ContainsKey(source) ||
                        (i > 0 && (!source.parent || !copies.TryGetValue(source.parent, out owner))))
                        throw new InvalidOperationException($"原始窗口节点 {i} 缺失、重复或父级不在前面");

                    var go = new GameObject(source.name, RectOnly);
                    if (i == 0)
                    {
                        root = go;
                        root.SetActive(false);
                    }
                    var rect = result[i] = (RectTransform)go.transform;
                    rect.SetParent(owner, false);
                    copies.Add(source, rect);
                    go.layer = source.gameObject.layer;
                    if (i != 0 && !source.gameObject.activeSelf) go.SetActive(false);
                    CopyTransform(source, rect);

                    if (source.TryGetComponent<Graphic>(out var graphic)) CopyGraphic(graphic, go);
                    source.GetComponents(components);
                    foreach (var component in components)
                    {
                        if (!component) continue;
                        if (component is Selectable control) controls.Add(control);
                        else CopyDecoration(component, go);
                    }
                }

                // 按钮的换图对象、开关的勾选图常在后面的子项，等所有槽位创建后再接线。
                foreach (var control in controls) CopyControl(control, copies);
                if (!root.TryGetComponent<CanvasGroup>(out var gate) || !gate.enabled)
                    gate = root.AddComponent<CanvasGroup>();
                gate.blocksRaycasts = false;
                if (activate && sources[0].gameObject.activeSelf) root.SetActive(true);
                return result;
            }
            catch
            {
                if (root)
                {
                    root.SetActive(false);
                    root.transform.SetParent(null, false);
                    JsonWindowLayout.Dispose(root);
                }
                throw;
            }
        }

        static void CopyTransform(Transform source, RectTransform target)
        {
            target.localRotation = source.localRotation;
            target.localScale = source.localScale;
            if (source is RectTransform r)
            {
                target.anchorMin = r.anchorMin;
                target.anchorMax = r.anchorMax;
                target.pivot = r.pivot;
                target.sizeDelta = r.sizeDelta;
                target.anchoredPosition3D = r.anchoredPosition3D;
            }
            else
            {
                target.sizeDelta = Vector2.zero;
                target.localPosition = source.localPosition;
            }
        }

        static void CopyGraphic(Graphic source, GameObject go)
        {
            MaskableGraphic target;
            switch (source)
            {
                case Image image:
                    var picture = go.AddComponent<Image>();
                    picture.sprite = image.sprite;
                    if (image.overrideSprite != image.sprite) picture.overrideSprite = image.overrideSprite;
                    picture.type = image.type;
                    picture.preserveAspect = image.preserveAspect;
                    picture.fillCenter = image.fillCenter;
                    picture.fillMethod = image.fillMethod;
                    picture.fillOrigin = image.fillOrigin;
                    picture.fillClockwise = image.fillClockwise;
                    picture.fillAmount = image.fillAmount;
                    picture.useSpriteMesh = image.useSpriteMesh;
                    picture.pixelsPerUnitMultiplier = image.pixelsPerUnitMultiplier;
                    target = picture;
                    break;
                case RawImage raw:
                    var texture = go.AddComponent<RawImage>();
                    texture.texture = raw.texture;
                    // 标题页的动态纹理只读原脚本中的 Resources 键，不复制它的 Start。
                    if (!texture.texture && raw.TryGetComponent<RawImageLoad>(out var loader) &&
                        loader.enabled && !string.IsNullOrEmpty(loader.imgName))
                        texture.texture = Resources.Load<Texture>(loader.imgName);
                    texture.uvRect = raw.uvRect;
                    target = texture;
                    break;
                case Text text:
                    var label = go.AddComponent<Text>();
                    label.font = text.font;
                    label.fontSize = text.fontSize;
                    label.fontStyle = text.fontStyle;
                    label.alignment = text.alignment;
                    label.alignByGeometry = text.alignByGeometry;
                    label.lineSpacing = text.lineSpacing;
                    label.supportRichText = text.supportRichText;
                    label.horizontalOverflow = text.horizontalOverflow;
                    label.verticalOverflow = text.verticalOverflow;
                    label.resizeTextMinSize = text.resizeTextMinSize;
                    label.resizeTextMaxSize = text.resizeTextMaxSize;
                    label.resizeTextForBestFit = text.resizeTextForBestFit;
                    label.text = text.text;
                    target = label;
                    break;
                default:
                    // 例如对话框背景的 NonDrawingGraphic。保留按钮引用位置，不画白底。
                    var placeholder = go.AddComponent<Image>();
                    placeholder.enabled = false;
                    placeholder.raycastTarget = false;
                    return;
            }

            target.color = source.color;
            target.raycastTarget = false;
            target.enabled = source.enabled;
            if (source is MaskableGraphic maskable) target.maskable = maskable.maskable;
            if (source.material != source.defaultMaterial) target.material = source.material;
            if (source.TryGetComponent<CanvasRenderer>(out var renderer))
                target.canvasRenderer.cullTransparentMesh = renderer.cullTransparentMesh;
        }

        static void CopyDecoration(Component source, GameObject go)
        {
            switch (source)
            {
                case CanvasGroup group when group.enabled:
                    var opacity = go.AddComponent<CanvasGroup>();
                    opacity.alpha = group.alpha;
                    opacity.ignoreParentGroups = group.ignoreParentGroups;
                    opacity.interactable = group.interactable;
                    opacity.blocksRaycasts = false;
                    break;
                case TextOutline outline:
                    var edge = go.AddComponent<TextOutline>();
                    edge.m_OutlineColor = outline.m_OutlineColor;
                    edge.m_OutlineWidth = outline.m_OutlineWidth;
                    edge.m_gray = outline.m_gray;
                    edge.enabled = outline.enabled;
                    break;
                case Shadow effect:
                    Shadow shadow = effect is Outline ? (Shadow)go.AddComponent<Outline>() : go.AddComponent<Shadow>();
                    shadow.effectColor = effect.effectColor;
                    shadow.effectDistance = effect.effectDistance;
                    shadow.useGraphicAlpha = effect.useGraphicAlpha;
                    shadow.enabled = effect.enabled;
                    break;
                case RectMask2D clip:
                    var rectMask = go.AddComponent<RectMask2D>();
                    rectMask.padding = clip.padding;
                    rectMask.softness = clip.softness;
                    rectMask.enabled = clip.enabled;
                    break;
                case Mask mask:
                    var stencil = go.AddComponent<Mask>();
                    stencil.showMaskGraphic = mask.showMaskGraphic;
                    stencil.enabled = mask.enabled;
                    break;
                case LayoutElement element:
                    var item = go.AddComponent<LayoutElement>();
                    item.ignoreLayout = element.ignoreLayout;
                    item.minWidth = element.minWidth;
                    item.minHeight = element.minHeight;
                    item.preferredWidth = element.preferredWidth;
                    item.preferredHeight = element.preferredHeight;
                    item.flexibleWidth = element.flexibleWidth;
                    item.flexibleHeight = element.flexibleHeight;
                    item.layoutPriority = element.layoutPriority;
                    item.enabled = element.enabled;
                    break;
                case ContentSizeFitter size:
                    var fit = go.AddComponent<ContentSizeFitter>();
                    fit.horizontalFit = size.horizontalFit;
                    fit.verticalFit = size.verticalFit;
                    fit.enabled = size.enabled;
                    break;
                case UIFullScreenFit full:
                    if (full.enabled) go.AddComponent<UIFullScreenFit>().Configure(full.FitMode, full.ReferenceSize);
                    break;
                case AspectRatioFitter ratio:
                    var aspect = go.AddComponent<AspectRatioFitter>();
                    aspect.aspectMode = ratio.aspectMode;
                    aspect.aspectRatio = ratio.aspectRatio;
                    aspect.enabled = ratio.enabled;
                    break;
                case GridLayoutGroup grid:
                    var cells = go.AddComponent<GridLayoutGroup>();
                    cells.cellSize = grid.cellSize;
                    cells.spacing = grid.spacing;
                    cells.startCorner = grid.startCorner;
                    cells.startAxis = grid.startAxis;
                    cells.constraint = grid.constraint;
                    cells.constraintCount = grid.constraintCount;
                    CopyLayout(grid, cells);
                    break;
                case HorizontalOrVerticalLayoutGroup line:
                    HorizontalOrVerticalLayoutGroup row = line is HorizontalLayoutGroup
                        ? (HorizontalOrVerticalLayoutGroup)go.AddComponent<HorizontalLayoutGroup>()
                        : go.AddComponent<VerticalLayoutGroup>();
                    row.spacing = line.spacing;
                    row.childControlWidth = line.childControlWidth;
                    row.childControlHeight = line.childControlHeight;
                    row.childForceExpandWidth = line.childForceExpandWidth;
                    row.childForceExpandHeight = line.childForceExpandHeight;
                    row.childScaleWidth = line.childScaleWidth;
                    row.childScaleHeight = line.childScaleHeight;
                    row.reverseArrangement = line.reverseArrangement;
                    CopyLayout(line, row);
                    break;
            }
        }

        static void CopyLayout(LayoutGroup source, LayoutGroup target)
        {
            var p = source.padding;
            target.padding = new RectOffset(p.left, p.right, p.top, p.bottom);
            target.childAlignment = source.childAlignment;
            target.enabled = source.enabled;
        }

        static void CopyControl(Selectable source, Dictionary<Transform, RectTransform> copies)
        {
            RectTransform Rect(Transform from) => from && copies.TryGetValue(from, out var value) ? value : null;
            Graphic Visual(Graphic from) => from && copies.TryGetValue(from.transform, out var value)
                ? value.GetComponent<Graphic>() : null;

            var go = copies[source.transform].gameObject;
            Selectable target;
            switch (source)
            {
                case Button _:
                    target = go.AddComponent<Button>();
                    break;
                case Toggle toggle:
                    var check = go.AddComponent<Toggle>();
                    check.graphic = Visual(toggle.graphic);
                    check.toggleTransition = toggle.toggleTransition;
                    check.SetIsOnWithoutNotify(toggle.isOn);
                    target = check;
                    break;
                case Slider slider:
                    var bar = go.AddComponent<Slider>();
                    bar.direction = slider.direction;
                    bar.minValue = slider.minValue;
                    bar.maxValue = slider.maxValue;
                    bar.wholeNumbers = slider.wholeNumbers;
                    bar.SetValueWithoutNotify(slider.value);
                    bar.fillRect = Rect(slider.fillRect);
                    bar.handleRect = Rect(slider.handleRect);
                    target = bar;
                    break;
                case Scrollbar scrollbar:
                    var scroll = go.AddComponent<Scrollbar>();
                    scroll.direction = scrollbar.direction;
                    scroll.numberOfSteps = scrollbar.numberOfSteps;
                    scroll.size = scrollbar.size;
                    scroll.SetValueWithoutNotify(scrollbar.value);
                    scroll.handleRect = Rect(scrollbar.handleRect);
                    target = scroll;
                    break;
                default:
                    // 保留输入框和下拉框的静态子项。不要生成光标、弹层或注册键盘事件。
                    target = go.AddComponent<Selectable>();
                    break;
            }
            target.navigation = new Navigation { mode = Navigation.Mode.None };
            target.targetGraphic = Visual(source.targetGraphic);
            target.colors = source.colors;
            target.spriteState = source.spriteState;
            target.transition = source.transition == Selectable.Transition.Animation
                ? Selectable.Transition.None : source.transition;
            target.interactable = source.interactable;
            target.enabled = source.enabled;
        }
    }
}
