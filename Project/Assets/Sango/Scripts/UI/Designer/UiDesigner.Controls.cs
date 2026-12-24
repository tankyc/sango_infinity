using System;
using UnityEngine;
using UnityEngine.UI;
using UObject = UnityEngine.Object;

namespace Sango.UI
{
    public sealed partial class UiDesigner
    {
        static readonly Color32 Ink = new Color32(14, 24, 30, 255),
            Slate = new Color32(22, 36, 44, 255), Header = new Color32(28, 45, 53, 255),
            Tile = new Color32(37, 55, 64, 255), Edge = new Color32(55, 76, 84, 255),
            Bright = new Color32(237, 235, 218, 255), Muted = new Color32(167, 190, 194, 255),
            Jade = new Color32(109, 221, 197, 255), Deep = new Color32(32, 91, 85, 255),
            Gold = new Color32(242, 204, 139, 255), Danger = new Color32(252, 157, 131, 255);
        Font font;

        static RectTransform Rect(Transform p, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            var r = (RectTransform)go.transform;
            r.SetParent(p, false);
            return r;
        }

        static RectTransform At(Transform p, string name, float x, float y, float width, float height)
        {
            var r = Rect(p, name);
            r.anchorMin = r.anchorMax = r.pivot = Vector2.up;
            r.sizeDelta = new Vector2(width, height);
            r.anchoredPosition = new Vector2(x, -y);
            return r;
        }

        static RectTransform Fill(Transform p, string name, float left = 0, float top = 0, float right = 0, float bottom = 0)
        {
            var r = Rect(p, name);
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = new Vector2(left, bottom);
            r.offsetMax = new Vector2(-right, -top);
            return r;
        }

        static RectTransform Mid(Transform p, string name, float width, float height)
        {
            var r = Rect(p, name);
            r.sizeDelta = new Vector2(width, height);
            return r;
        }

        static RectTransform Tint(RectTransform rect, Color color, bool blocks = false)
        {
            Image image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = blocks;
            return rect;
        }

        static void DeleteObject(GameObject go)
        {
            if (!go) return;
            go.SetActive(false);
            JsonWindowLayout.Dispose(go);
        }

        static void Clear(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
                DeleteObject(parent.GetChild(i).gameObject);
        }

        Text Write(RectTransform r, string value, int size, Color color, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var t = r.gameObject.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.color = color;
            t.text = value;
            t.alignment = align;
            t.raycastTarget = false;
            t.supportRichText = false;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            return t;
        }

        Text Label(Transform p, string value, float x, float y, float w, float h, int size = 17,
            Color? color = null, TextAnchor align = TextAnchor.MiddleLeft)
            => Write(At(p, "Text", x, y, w, h), value, size, color ?? Bright, align);

        Button Btn(Transform p, string text, float x, float y, float w, float h, Action click,
            Color? background = null, Color? foreground = null, int size = 17)
        {
            var r = Tint(At(p, text, x, y, w, h), background ?? Tile, true);
            var b = r.gameObject.AddComponent<Button>();
            b.targetGraphic = r.GetComponent<Image>();
            if (Application.isMobilePlatform) EditorMobileLayout.Expand(b.targetGraphic, 2, 3);
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = b.colors;
            colors.highlightedColor = new Color(1.28f, 1.28f, 1.24f);
            colors.pressedColor = new Color(.7f, .83f, .78f);
            colors.colorMultiplier = 1.1f;
            colors.fadeDuration = .065f;
            b.colors = colors;
            var title = Write(Fill(r, "Label", 3, 0, 3, 0), text, size, foreground ?? Bright, TextAnchor.MiddleCenter);
            title.resizeTextForBestFit = true;
            title.resizeTextMinSize = Math.Min(12, size);
            title.resizeTextMaxSize = size;
            b.onClick.AddListener(() => Safe(click));
            return b;
        }

        InputField Field(Transform p, string key, string value, float x, float y, float w, float h,
            Action<string> commit = null, string hint = "", bool multiline = false)
        {
            var r = Tint(At(p, key, x, y, w, h), Ink, true);
            var input = r.gameObject.AddComponent<InputField>();
            input.targetGraphic = r.GetComponent<Image>();
            if (Application.isMobilePlatform) EditorMobileLayout.Expand(input.targetGraphic, 2, 3);
            input.navigation = new Navigation { mode = Navigation.Mode.None };
            var text = Write(Fill(r, "Value", 8, 2, 8, 2), "", 16, Bright);
            if (multiline)
            {
                input.lineType = InputField.LineType.MultiLineNewline;
                text.alignment = TextAnchor.UpperLeft;
            }
            input.textComponent = text;
            input.caretColor = Jade;
            input.selectionColor = new Color(.2f, .67f, .62f, .52f);
            if (hint.Length > 0) input.placeholder = Write(Fill(r, "Hint", 8, 1, 8, 1), hint, 15, Muted);
            input.SetTextWithoutNotify(value ?? "");
            if (commit != null)
                input.onEndEdit.AddListener(v =>
                {
                    if (!this || !isActiveAndEnabled || !input || !input.gameObject.activeInHierarchy ||
                        input.wasCanceled || v == (value ?? "")) return;
                    Safe(() => { commit(v); value = v; });
                });
            return input;
        }

        static RectTransform Scroll(RectTransform viewport, out ScrollRect scroll)
        {
            Tint(viewport, new Color(0,0,0,0), true);
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = Rect(viewport, "Content");
            content.anchorMin = Vector2.up;
            content.anchorMax = Vector2.one;
            content.pivot = Vector2.up;
            content.sizeDelta = Vector2.zero;
            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.scrollSensitivity = 36;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            return content;
        }

        void Safe(Action callback)
        {
            try { callback(); }
            catch (Exception e)
            {
                Status(e.Message, true);
                if (problem) problem.text = e.Message;
                Debug.LogWarning("[界面工坊] " + e);
            }
        }
    }
}
