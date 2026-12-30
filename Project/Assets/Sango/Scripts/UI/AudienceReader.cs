using Sango.Core;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    // One reader belongs to a reusable dialogue window. Only audience talks
    // activate it. A turn of the page never re-enters a line's action or SE.
    internal sealed class AudienceReader
    {
        internal const string SpeedKey = "San11.AudiencePageTime";
        readonly UIDialog dialog;
        readonly AudienceTranscript transcript;
        RectTransform toolbar;
        Text left, middle, right;
        RawImage historyHead;
        Rect initialUV;
        Vector2 initialSize;
        Color liveColor;
        List<string> pages;
        string name;
        int page, speed, review = -1, changedFrame;
        float elapsed, timeout;
        bool spectator;

        internal bool Active { get; private set; }
        internal bool Reviewing => review >= 0;

        internal AudienceReader(UIDialog dialog)
        {
            this.dialog = dialog;
            transcript = GameDialog.Instance.audienceTranscript;
            if (!dialog.panelRect || !dialog.content) return;
            toolbar = new GameObject("AudienceControls", typeof(RectTransform)).GetComponent<RectTransform>();
            toolbar.SetParent(dialog.panelRect, false);
            toolbar.anchorMin = toolbar.anchorMax = new Vector2(1, 0);
            toolbar.pivot = Vector2.zero;
            toolbar.anchoredPosition = new Vector2(-112, 9);
            toolbar.sizeDelta = new Vector2(233, 36);
            left = ButtonLabel("History", 0, 63, () => Review(Reviewing ? review - 1 : transcript.Count - 1));
            middle = ButtonLabel("Timing", 68, 97, () => { if (Reviewing) Live(); else CycleSpeed(); });
            right = ButtonLabel("Skip", 170, 63, () => { if (Reviewing) Next(); else dialog.OnCancel(); });
        }

        Text ButtonLabel(string key, float start, float width, UnityEngine.Events.UnityAction onClick)
        {
            var button = new GameObject(key, typeof(RectTransform), typeof(Image), typeof(Button)).GetComponent<Button>();
            var rect = (RectTransform)button.transform;
            rect.SetParent(toolbar, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            rect.anchoredPosition = new Vector2(start, 0);
            rect.sizeDelta = new Vector2(width, toolbar.sizeDelta.y);
            button.targetGraphic = button.GetComponent<Image>();
            button.image.color = new Color32(50, 38, 31, 225);
            button.onClick.AddListener(onClick);
            var label = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            label.rectTransform.SetParent(rect, false);
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.sizeDelta = Vector2.zero;
            label.font = dialog.content.font;
            label.fontSize = 18;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 14;
            label.resizeTextMaxSize = 18;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = new Color32(255, 236, 188, 255);
            label.raycastTarget = false;
            return label;
        }

        internal void Begin()
        {
            Active = true;
            if (toolbar) toolbar.gameObject.SetActive(true);
            if (dialog.headImg)
            {
                initialSize = dialog.headImg.rectTransform.sizeDelta;
                initialUV = dialog.headImg.uvRect;
            }
            var forces = Scenario.Cur?.forceSet;
            spectator = forces != null && forces.Count > 0;
            for (int i = 0; spectator && i < forces.Count; ++i)
                if (forces[i] is Force force && force.IsAlive && force.IsPlayer) spectator = false;
            speed = Mathf.Clamp(PlayerPrefs.GetInt(SpeedKey, 100), 0, 100);
        }

        internal void End()
        {
            if (!Active) return;
            Active = false;
            if (Reviewing) HideHistory();
            if (toolbar) toolbar.gameObject.SetActive(false);
            if (dialog.headImg) RestoreSize(dialog.headImg);
            pages = null;
            name = null;
        }

        void RestoreSize(RawImage head)
        {
            head.rectTransform.sizeDelta = initialSize;
            head.uvRect = initialUV;
        }

        internal void Show(GameDialog.TalkData line)
        {
            int face = line.person?.headIconID ?? -1;
            name = line.person?.Name ?? "";
            if (dialog.headImg)
            {
                RestoreSize(dialog.headImg);
                if (face >= 0) AudiencePortrait.Apply(dialog.headImg, face);
            }
            page = 0;
            pages = AudienceTranscript.Split(line.text, face >= 0);
            foreach (string text in pages)
                transcript.Record(new AudienceTranscript.Page(face, name, text));
            Live();
        }

        internal bool Next()
        {
            if (!Active) return false;
            if (Reviewing)
            {
                if (review + 1 < transcript.Count) Review(review + 1);
                else Live();
                return true;
            }
            if (page + 1 >= pages.Count) return false;
            ++page;
            Live();
            return true;
        }

        void CycleSpeed()
        {
            speed = speed switch { 100 => 6, 6 => 10, 10 => 4, _ => 100 };
            PlayerPrefs.SetInt(SpeedKey, speed);
            Live();
        }

        void HideHistory()
        {
            review = -1;
            if (dialog.headImg) dialog.headImg.color = liveColor;
            if (historyHead)
            {
                historyHead.gameObject.SetActive(false);
                historyHead.texture = null;
            }
        }

        internal void Live()
        {
            if (Reviewing) HideHistory();
            dialog.content.text = pages[page];
            if (dialog.nameText) dialog.nameText.text = name;
            changedFrame = Time.frameCount;
            elapsed = 0;
            timeout = AudienceTranscript.Timeout(speed, spectator);
            if (!toolbar) return;
            left.text = "回顾";
            middle.text = float.IsInfinity(timeout) ? "手动" : $"自动 {timeout:0.#}秒";
            right.text = "跳过";
        }

        internal void Review(int index)
        {
            if (!Active || index < 0 || index >= transcript.Count) return;
            var entry = transcript[index];
            if (dialog.headImg)
            {
                // Keep the live portrait intact: a pending stage load may still
                // bind a fallback bust while the user is reading the log.
                if (!Reviewing) liveColor = dialog.headImg.color;
                dialog.headImg.color = Color.clear;
                if (!historyHead)
                {
                    var original = dialog.headImg.rectTransform;
                    historyHead = new GameObject("HistoryHead", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
                    var rect = historyHead.rectTransform;
                    rect.SetParent(original.parent, false);
                    rect.anchorMin = original.anchorMin;
                    rect.anchorMax = original.anchorMax;
                    rect.pivot = original.pivot;
                    rect.anchoredPosition = original.anchoredPosition;
                    historyHead.raycastTarget = false;
                }
                historyHead.gameObject.SetActive(entry.Face >= 0);
                if (entry.Face >= 0)
                {
                    RestoreSize(historyHead);
                    historyHead.texture = GameRenderHelper.LoadHeadIcon(entry.Face, 1);
                    AudiencePortrait.Apply(historyHead, entry.Face);
                }
            }
            review = index;
            dialog.content.text = entry.Text;
            if (dialog.nameText) dialog.nameText.text = entry.Name;
            if (!toolbar) return;
            left.text = "上一页";
            middle.text = $"返回 {index + 1}/{transcript.Count}";
            right.text = index + 1 < transcript.Count ? "下一页" : "返回";
        }

        internal void Tick(float delta)
        {
            if (!Active || Reviewing || changedFrame == Time.frameCount) return;
            elapsed += delta;
            if (elapsed >= timeout) dialog.OnSure();
        }
    }
}
