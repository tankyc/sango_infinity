using UnityEngine;
using UnityEngine.UI;
using Node = Sango.UI.JsonWindowLayout.Node;
using Layout = Sango.UI.JsonWindowLayout.Layout;

namespace Sango.UI
{
    public sealed partial class UiOriginalWindow
    {
        static bool Equal(float[] a, Vector2 b) => a != null &&
            Mathf.Approximately(a[0], b.x) && Mathf.Approximately(a[1], b.y);

        static bool Same3(float[] a, Vector3 b) => Equal(a, b) && Mathf.Approximately(a.Length == 3 ? a[2] : 0f, b.z);

        static bool SameArray(float[] a, float[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return a == b;
            for (int i = 0; i < a.Length; i++) if (!Mathf.Approximately(a[i], b[i])) return false;
            return true;
        }

        static bool SameColor(string html, Color b) => html != null &&
            ColorUtility.TryParseHtmlString(html, out var a) && ((Color32)a).Equals((Color32)b);

        static bool HasChanges(Node n) =>
            n.active.HasValue || n.pos != null || n.size != null || n.scale != null || n.rotation != null ||
            n.min != null || n.max != null || n.pivot != null || n.text != null || n.fontSize.HasValue ||
            n.alignment.HasValue || n.color != null || n.rgba != null || n.raycast.HasValue || n.sliced.HasValue ||
            n.sprite != null || n.texture != null || n.HasStates || n.interactable.HasValue ||
            n.HasOutline || n.layout != null || n.order.HasValue || n.layer.HasValue || n.screenFit != null;

        Node Difference(int slot, Node value)
        {
            if (!HasChanges(value)) return null;
            var t = sources[slot];
            var n = UiDesignDocument.Clone(value);
            n.name = n.kind = null;
            n.parent = null;
            n.path = paths[slot];
            if (slot == 0 || n.active == t.gameObject.activeSelf) n.active = null;
            if (t is RectTransform r)
            {
                if (n.screenFit != null)
                {
                    bool hasFit = r.TryGetComponent<UIFullScreenFit>(out var fit) && fit.enabled;
                    if (n.screenFit == (hasFit ? fit.Key : "none") &&
                        (n.screenFit == "none" || Equal(n.referenceSize, fit.ReferenceSize)))
                    {
                        n.screenFit = null;
                        n.referenceSize = null;
                    }
                }
                if (Same3(n.pos, r.anchoredPosition3D)) n.pos = null;
                if (Equal(n.min, r.anchorMin)) n.min = null;
                if (Equal(n.max, r.anchorMax)) n.max = null;
                if (Equal(n.size, r.sizeDelta)) n.size = null;
                if (Equal(n.pivot, r.pivot)) n.pivot = null;
            }
            else if (Same3(n.pos, t.localPosition)) n.pos = null;
            if (Same3(n.scale, t.localScale)) n.scale = null;
            if (n.rotation != null)
            {
                var v = n.rotation;
                if (Mathf.Abs(Quaternion.Dot(new Quaternion(v[0], v[1], v[2], v[3]), t.localRotation)) > .9999999f)
                    n.rotation = null;
            }
            if (n.layer == t.gameObject.layer) n.layer = null;
            if (n.order.HasValue && t.TryGetComponent<Canvas>(out var canvas) && n.order == canvas.sortingOrder)
                n.order = null;
            if (t.TryGetComponent<Graphic>(out var graphic))
            {
                if (n.raycast == graphic.raycastTarget) n.raycast = null;
                if (SameColor(n.color, graphic.color)) n.color = null;
                if (graphic is Image image && (image.type == Image.Type.Simple || image.type == Image.Type.Sliced) &&
                    n.sliced == (image.type == Image.Type.Sliced)) n.sliced = null;
                if (graphic is Text label)
                {
                    if (n.text == label.text) n.text = null;
                    if (n.fontSize == label.fontSize) n.fontSize = null;
                    if (n.alignment == (int)label.alignment) n.alignment = null;
                    if (n.HasOutline)
                    {
                        var old = new Node();
                        JsonWindowLayout.CaptureOutline(label, old);
                        if ((n.outline ?? "TextOutline") == (old.outline ?? "none"))
                        {
                            if (n.outlineColor == old.outlineColor) n.outlineColor = null;
                            if (n.outlineWidth == old.outlineWidth) n.outlineWidth = null;
                            if (n.gray == old.gray) n.gray = null;
                            // 省略模式会被解释为 TextOutline，保留其他模式的显式声明。
                            if (n.outlineColor == null && !n.outlineWidth.HasValue && !n.gray.HasValue)
                                n.outline = null;
                        }
                    }
                }
            }
            if (n.interactable.HasValue && t.TryGetComponent<Selectable>(out var control) &&
                n.interactable == control.interactable) n.interactable = null;
            if (n.layout != null) n.layout = LayoutDifference(n.layout, Layout.Capture(t.gameObject) ?? new Layout());
            return HasChanges(n) ? n : null;
        }

        static Layout LayoutDifference(Layout l, Layout old)
        {
            if (l.type == (old.type ?? "free")) l.type = null;
            if (SameArray(l.padding, old.padding)) l.padding = null;
            if (SameArray(l.spacing, old.spacing)) l.spacing = null;
            if (SameArray(l.cellSize, old.cellSize)) l.cellSize = null;
            if (l.childAlignment == old.childAlignment) l.childAlignment = null;
            if (l.columns == old.columns) l.columns = null;
            if (l.rows == old.rows) l.rows = null;
            if (l.controlWidth == old.controlWidth) l.controlWidth = null;
            if (l.controlHeight == old.controlHeight) l.controlHeight = null;
            if (l.expandWidth == old.expandWidth) l.expandWidth = null;
            if (l.expandHeight == old.expandHeight) l.expandHeight = null;
            if (l.reverse == old.reverse) l.reverse = null;
            if (l.ignore == (old.ignore ?? false)) l.ignore = null;
            if (SameArray(l.minimum, old.minimum)) l.minimum = null;
            if (SameArray(l.preferred, old.preferred)) l.preferred = null;
            if (SameArray(l.flexible, old.flexible)) l.flexible = null;
            return l.HasGroup || l.ignore.HasValue || l.minimum != null || l.preferred != null || l.flexible != null ? l : null;
        }
    }
}
