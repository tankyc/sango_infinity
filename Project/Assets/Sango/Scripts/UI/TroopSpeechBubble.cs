using Sango.Render;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    /// <summary>同屏复用一个气泡。根节点在地图窗口内，随窗口一起回收。</summary>
    public sealed class TroopSpeechBubble
    {
        static readonly Color Gold = new Color32(212, 174, 108, 255);
        static readonly Color Ink = new Color32(22, 34, 39, 255);
        readonly RectTransform root, panel, pointer, portrait, rule;
        readonly CanvasGroup group;
        readonly RawImage face;
        readonly Text name, words, tag;
        readonly Image seal;

        static T Part<T>(Transform parent, string label, float w, float h, Color color) where T : Graphic
        {
            var rect = StrategyMarkers.Child(parent, label, new Vector2(w, h));
            T graphic = rect.gameObject.AddComponent<T>();
            graphic.color = color;
            graphic.raycastTarget = false;
            return graphic;
        }

        static Text Label(Transform parent, string label, Color color)
        {
            var text = Part<Text>(parent, label, 0, 0, color);
            text.alignment = TextAnchor.MiddleLeft;
            text.supportRichText = false;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 16;
            return text;
        }

        public TroopSpeechBubble(RectTransform parent)
        {
            root = parent;
            panel = StrategyMarkers.Child(parent, "TroopSpeech", Vector2.zero);
            group = panel.gameObject.AddComponent<CanvasGroup>();
            group.interactable = group.blocksRaycasts = false;

            var shadow = Part<Image>(panel, "Shadow", 0, 0, new Color(0, 0, 0, .35f)).rectTransform;
            shadow.anchorMin = Vector2.zero;
            shadow.anchorMax = Vector2.one;
            shadow.anchoredPosition = new Vector2(3, -4);

            pointer = Part<Image>(panel, "Pointer", 20, 20, Gold).rectTransform;
            pointer.localRotation = Quaternion.Euler(0, 0, 45);
            Part<Image>(pointer, "Ink", 16, 16, Ink);
            var frame = Part<Image>(panel, "Frame", 0, 0, Gold).rectTransform;
            frame.anchorMin = Vector2.zero;
            frame.anchorMax = Vector2.one;
            var paper = Part<Image>(panel, "Ink", -4, -4, Ink).rectTransform;
            paper.anchorMin = Vector2.zero;
            paper.anchorMax = Vector2.one;

            portrait = Part<Image>(panel, "Portrait", 68, 84, Gold).rectTransform;
            face = Part<RawImage>(portrait, "Face", 64, 80, Color.white);
            name = Label(panel, "Officer", new Color32(255, 221, 153, 255));
            words = Label(panel, "Line", new Color32(255, 248, 227, 255));
            rule = Part<Image>(panel, "Rule", 0, 1, new Color32(210, 176, 117, 110)).rectTransform;
            seal = Part<Image>(panel, "Seal", 0, 0, Color.white);
            tag = Label(seal.transform, "Event", Color.white);
            tag.alignment = TextAnchor.MiddleCenter;
            tag.rectTransform.anchorMin = Vector2.zero;
            tag.rectTransform.anchorMax = Vector2.one;
        }

        static string Title(TroopRemark cue)
        {
            switch (cue)
            {
                case TroopRemark.TacticMiss: return "迎击";
                case TroopRemark.StrategyMiss: return "破计";
                case TroopRemark.Assist: return "援攻";
                case TroopRemark.Rout: return "溃退";
                default: return "破敌";
            }
        }

        public void Set(TroopRemark cue, string speaker, string line, Texture icon, Font font, int extra)
        {
            panel.gameObject.SetActive(true);
            // 头像包可以替换，按原图宽高比等比缩放。缺图时把左侧空间还给正文。
            if (icon && icon.name == "empty") icon = null;
            face.texture = icon;
            portrait.gameObject.SetActive(icon);
            float portraitWidth = 0;
            if (icon)
            {
                float scale = 80f / Mathf.Max(icon.width, icon.height);
                face.rectTransform.sizeDelta = new Vector2(Mathf.Round(icon.width * scale), Mathf.Round(icon.height * scale));
                portrait.sizeDelta = face.rectTransform.sizeDelta + Vector2.one * 4;
                portraitWidth = portrait.sizeDelta.x;
            }
            name.font = words.font = tag.font = font ? font : Resources.Load<Font>("kaiti");
            name.fontSize = name.resizeTextMaxSize = 25 + extra;
            words.fontSize = words.resizeTextMaxSize = 25 + extra;
            tag.fontSize = tag.resizeTextMaxSize = 18 + extra;
            name.text = speaker;
            words.text = line;
            tag.text = Title(cue);
            seal.color = cue == TroopRemark.Rout ? new Color32(160, 60, 43, 255)
                : cue == TroopRemark.Victory ? new Color32(144, 98, 35, 255) : new Color32(39, 104, 106, 255);

            float left = icon ? portraitWidth + 24 : 18;
            float width = Mathf.Min(root.rect.width - 32,
                Mathf.Clamp(Mathf.Ceil(words.preferredWidth) + left + 22, 330, 518 + extra * 6));
            float bodyWidth = width - left - 16;
            float bodyHeight = (words.preferredWidth > bodyWidth ? 2 : 1) * (words.fontSize + 7);
            float height = Mathf.Max(104, 68 + extra + bodyHeight);
            panel.sizeDelta = new Vector2(width, height);
            portrait.anchoredPosition = new Vector2(10 + (portraitWidth - width) * .5f, 0);

            float center = (left - 16) * .5f;
            float headerY = height * .5f - 27 - extra * .5f;
            float tagWidth = tag.fontSize * 2 + 16;
            seal.rectTransform.sizeDelta = new Vector2(tagWidth, tag.fontSize + 7);
            seal.rectTransform.anchoredPosition = new Vector2(width * .5f - 16 - tagWidth * .5f, headerY);
            name.rectTransform.sizeDelta = new Vector2(bodyWidth - tagWidth - 8, name.fontSize + 10);
            name.rectTransform.anchoredPosition = new Vector2(center - (tagWidth + 8) * .5f, headerY);
            rule.sizeDelta = new Vector2(bodyWidth, 1);
            rule.anchoredPosition = new Vector2(center, height * .5f - 47 - extra);
            words.rectTransform.sizeDelta = new Vector2(bodyWidth, bodyHeight + 6);
            words.rectTransform.anchoredPosition = new Vector2(center, -(47 + extra) * .5f);
        }

        public void Place(Vector2 anchor, float alpha)
        {
            // window_game 的轴心在左下角，投影返回的是以轴心为原点的局部坐标。
            Rect bounds = root.rect;
            Vector2 half = panel.sizeDelta * .5f;
            float x = Mathf.Clamp(anchor.x, bounds.xMin + half.x + 12, bounds.xMax - half.x - 12);
            bool above = anchor.y + 98 + panel.sizeDelta.y <= bounds.yMax - 56;
            float y = above ? anchor.y + 98 + half.y : anchor.y - 52 - half.y;
            y = Mathf.Clamp(y, bounds.yMin + half.y + 16, bounds.yMax - half.y - 16);
            panel.localPosition = new Vector3(Mathf.Round(x - half.x) + half.x, Mathf.Round(y - half.y) + half.y, 0);
            pointer.anchoredPosition = new Vector2(Mathf.Clamp(anchor.x - x, 20 - half.x, half.x - 20),
                above ? -half.y : half.y);
            group.alpha = alpha;
        }

        public void Hide()
        {
            panel.gameObject.SetActive(false);
            face.texture = null;
        }
    }
}
