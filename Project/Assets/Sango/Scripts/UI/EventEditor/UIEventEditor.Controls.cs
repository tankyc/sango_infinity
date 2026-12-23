using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    public sealed partial class UIEventEditor
    {
        static readonly Color32 Ink = new Color32(14, 24, 30, 255), Slate = new Color32(22, 36, 44, 255),
            Tile = new Color32(37, 55, 64, 255), Deep = new Color32(32, 91, 85, 255),
            Bright = new Color32(242, 239, 222, 255), Muted = new Color32(179, 199, 203, 255),
            Jade = new Color32(109, 221, 197, 255), Gold = new Color32(242, 204, 139, 255),
            Red = new Color32(255, 158, 137, 255);

        static RectTransform Rect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = 5 };
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        static void Dispose(RectTransform rect)
        {
            if (!rect) return;
            rect.gameObject.SetActive(false);
            JsonWindowLayout.Dispose(rect.gameObject);
        }

        static RectTransform Fill(Transform parent, string name, float l = 0, float t = 0, float r = 0, float b = 0)
        {
            var rect = Rect(parent, name);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(l, b);
            rect.offsetMax = new Vector2(-r, -t);
            return rect;
        }

        static RectTransform Band(Transform parent, string name, float top, float h)
        {
            var rect = Rect(parent, name);
            rect.anchorMin = rect.pivot = Vector2.up;
            rect.anchorMax = Vector2.one;
            rect.sizeDelta = new Vector2(0, h);
            rect.anchoredPosition = new Vector2(0, -top);
            return rect;
        }

        static RectTransform Cell(Transform parent, float start, float end)
        {
            var r = Fill(parent, "Cell", 4, 4, 4, 4);
            r.anchorMin = new Vector2(start, 0);
            r.anchorMax = new Vector2(end, 1);
            return r;
        }

        static Image Paint(RectTransform r, Color color)
        {
            var image = r.gameObject.AddComponent<Image>();
            image.color = color;
            return image;
        }

        Text Label(RectTransform r, string text, int size, Color color, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var label = r.gameObject.AddComponent<Text>();
            label.font = font;
            label.text = text;
            label.color = color;
            label.fontSize = size;
            label.supportRichText = false;
            label.raycastTarget = false;
            label.alignment = align;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 18;
            label.resizeTextMaxSize = size;
            return label;
        }

        void Button(RectTransform r, string text, Action click, Color? bg = null, Color? fg = null)
        {
            r.name = string.IsNullOrEmpty(text) ? "Item" : text;
            var image = Paint(r, bg ?? Tile);
            var button = r.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => Run(click));
            if (!string.IsNullOrEmpty(text)) Label(Fill(r, "Label", 8, 0, 8), text, 25, fg ?? Bright, TextAnchor.MiddleCenter);
        }

        RectTransform Row(float h = 82)
        {
            var row = Band(content, "Row", height, h);
            height += h;
            return row;
        }

        void Hint(string message, Color? color = null)
        {
            Label(Cell(Row(64), .015f, .99f), message, 21, color ?? Muted);
        }

        void Line(string title, Action click, Color? color = null)
            => Button(Cell(Row(), 0, 1), title, click, color == null ? Tile : Slate, color);

        static string Short(string s, int max = 32)
        {
            if (string.IsNullOrEmpty(s)) return "未填写";
            s = s.Replace('\n', ' ').Replace('\r', ' ');
            return s.Length > max ? s.Substring(0, max) + "…" : s;
        }

        void Field(string title, string value, Action click, Color? color = null)
        {
            var card = Cell(Row(), 0, 1);
            Button(card, "", click);
            card.name = title;
            Label(Cell(card, .02f, .36f), title, 24, Muted);
            Label(Cell(card, .37f, .928f), Short(value), 25, color ?? Bright, TextAnchor.MiddleRight);
            Label(Cell(card, .94f, .99f), "›", 32, Jade, TextAnchor.MiddleCenter);
        }

        void Dismiss()
        {
            ReleaseCropSource();
            Dispose(modal);
            modal = null;
        }

        RectTransform ModalArea()
        {
            Dismiss();
            modal = Fill(transform, "Modal");
            Paint(modal, new Color(0, .035f, .06f, .82f));
            var area = Fill(modal, "Safe");
            area.anchorMin = frame.anchorMin;
            area.anchorMax = frame.anchorMax;
            return area;
        }

        RectTransform Overlay(float h)
        {
            var area = ModalArea();
            var box = Band(Fill(area, "Panel", 14, 16, 14), "Dialog", 0, h);
            Paint(box, Slate);
            return Fill(box, "Body", 12, 8, 12, 8);
        }

        void Dialog(string text, Action ok, string confirm, bool danger = false)
        {
            var box = Overlay(250);
            Label(Cell(Band(box, "Message", 0, 144), .02f, .98f), text, 25, Bright, TextAnchor.MiddleCenter);
            var row = Band(box, "Actions", 148, 80);
            if (ok != null) Button(Cell(row, 0, .5f), "取消", Dismiss);
            Button(Cell(row, ok == null ? 0 : .5f, 1), confirm, () => { Dismiss(); ok?.Invoke(); }, danger ? Red : Jade, Ink);
        }

        // 输入始终贴近安全区顶部，确认和取消位于软键盘上方。
        void InputBox(string title, string current, Action<string> accept, bool multiline = false, bool number = false)
        {
            var box = Overlay(multiline ? 304 : 219);
            var row = Band(box, "Actions", 0, 78);
            var caption = Label(Cell(row, .01f, .56f), title, 24, Gold);
            Button(Cell(row, .56f, .77f), "取消", Dismiss);
            var area = Band(box, "Input", 86, multiline ? 190 : 105);
            var image = Paint(area, Ink);
            var text = Label(Fill(area, "Value", 14, 8, 14, 8), "", 26, Bright, multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft);
            text.resizeTextForBestFit = false;
            var input = area.gameObject.AddComponent<InputField>();
            input.targetGraphic = image;
            input.textComponent = text;
            input.lineType = multiline ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;
            if (number) input.keyboardType = TouchScreenKeyboardType.NumbersAndPunctuation;
            input.customCaretColor = true;
            input.caretColor = Jade;
            input.text = current ?? "";
            Button(Cell(row, .77f, 1), "确定", () =>
            {
                try { accept(input.text); }
                catch (Exception e) { caption.text = Short(e.Message, 30); caption.color = Red; return; }
                Dismiss();
            }, Jade, Ink);
            if (Application.isPlaying) { input.Select(); input.ActivateInputField(); }
        }

        static string Str(JObject obj, string key, string fallback = "")
        {
            string value = obj?[key]?.ToString();
            return string.IsNullOrEmpty(value) ? fallback : value;
        }

        static JObject Obj(JObject obj, string key)
        {
            if (!(obj[key] is JObject child)) obj[key] = child = new JObject();
            return child;
        }

        static JArray List(JObject obj, string key)
        {
            if (!(obj[key] is JArray list)) obj[key] = list = new JArray();
            return list;
        }

        void Set(JObject obj, string key, JToken value)
        {
            if (JToken.DeepEquals(obj[key], value)) return;
            obj[key] = value;
            dirty = true;
        }

        void TextField(JObject obj, string key, string title, bool multi = false)
            => Field(title, Str(obj, key), () => InputBox(title, Str(obj, key), value => Set(obj, key, multi ? value : value.Trim()), multi));

        void Toggle(JObject obj, string key, string title, bool fallback = false)
        {
            bool value = obj.Value<bool?>(key) ?? fallback;
            Field(title, value ? "开启" : "关闭", () => Set(obj, key, !value), value ? Jade : Muted);
        }

        void Number(JObject obj, string key, string title, int initial = 0, int min = 0, int max = int.MaxValue)
        {
            int value = obj.Value<int?>(key) ?? initial;
            var row = Row();
            Label(Cell(row, .018f, .48f), title, 24, Muted);
            Button(Cell(row, .48f, .61f), "−", () => { if (value > min) Set(obj, key, value - 1); });
            Button(Cell(row, .61f, .87f), value.ToString(), () => InputBox(title, value.ToString(), s =>
            {
                if (!int.TryParse(s, out int n) || n < min || n > max) throw new ArgumentException($"请输入整数 {min} 至 {max}");
                Set(obj, key, n);
            }, number: true), Slate, Gold);
            Button(Cell(row, .87f, 1), "＋", () => { if (value < max) Set(obj, key, value + 1); });
        }

        void Seconds(JObject obj, string key, string title, float initial = 0)
        {
            var culture = CultureInfo.InvariantCulture;
            string value = (obj.Value<float?>(key) ?? initial).ToString(culture);
            Field(title, value, () => InputBox(title, value, input =>
            {
                if (!float.TryParse(input.Replace(',', '.'), NumberStyles.AllowDecimalPoint, culture, out float n) || n < 0 || float.IsInfinity(n))
                    throw new ArgumentException("请输入非负秒数");
                Set(obj, key, n);
            }, number: true));
        }

        void JsonField(JObject obj, string key, string title)
        {
            string value = obj[key]?.ToString(Formatting.None);
            Field(title, value ?? "可选", () => InputBox(title, value, s =>
            {
                if (string.IsNullOrWhiteSpace(s)) { dirty |= obj.Remove(key); return; }
                var token = JToken.Parse(s);
                switch (key)
                {
                    case "Params": case "Filters": case "Chain": case "Variables":
                        if (!(token is JObject)) throw new ArgumentException("请填写 JSON 对象");
                        break;
                    case "ScenarioIds": case "JobResults": case "JobTypes": case "Alternatives": case "Ops":
                        if (!(token is JArray)) throw new ArgumentException("请填写 JSON 数组");
                        break;
                }
                if (obj[key] is JContainer && token.Type != obj[key].Type) throw new ArgumentException("请保持原有数据类型");
                // 先确认当前表单和游戏模型都能读回，避免错误类型使整个页面无法重新打开。
                var original = obj[key];
                if (JToken.DeepEquals(original, token)) return;
                obj[key] = token;
                try
                {
                    Data.ToObject<Core.Event.EventDefinition>();
                    if (key == "Params" && token is JObject args)
                    {
                        foreach (string array in new[] { "Options", "Effects", "Rows", "Lines", "Slots", "Ops" })
                            if (args[array] != null && !(args[array] is JArray)) throw new ArgumentException(array + " 应为数组");
                        foreach (string name in new[] { "Options", "Effects" })
                            if (args[name] is JArray items && items.Any(item => !(item is JObject))) throw new ArgumentException(name + " 应为对象列表");
                    }
                    dirty = true;
                }
                catch
                {
                    if (original == null) obj.Remove(key);
                    else obj[key] = original;
                    throw;
                }
            }, true));
        }

        const int PerPage = 16;
        static bool Matches(string value, string query) => value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

        void Search(string value, Action<string> change)
        {
            var row = Row();
            Button(Cell(row, 0, .81f), value.Length > 0 ? "搜索　" + Short(value) : "按名称或编号搜索",
                () => InputBox("搜索", value, s => { change(s.Trim()); page.offset = 0; }), Slate, Muted);
            Button(Cell(row, .81f, 1), "清空", () => { change(""); page.offset = 0; });
        }

        int Pages(int count, int index, Action<int> change)
        {
            int last = (count - 1) / PerPage;
            if (last <= 0) return 0;
            index = Mathf.Min(index, last);
            var row = Row(76);
            Button(Cell(row, 0, .3f), "上一页", () => { change(Mathf.Max(0, index - 1)); page.offset = 0; });
            Label(Cell(row, .3f, .7f), $"{index + 1} / {last + 1}　共 {count} 项", 22, Muted, TextAnchor.MiddleCenter);
            Button(Cell(row, .7f, 1), "下一页", () => { change(Mathf.Min(last, index + 1)); page.offset = 0; });
            return index;
        }

        void Pick(string title, IEnumerable<string> keys, Func<string, string> caption, Action<string> choose, string selected = null)
        {
            var entries = keys.Select(k => (key: k, name: caption(k))).ToList();
            string query = "";
            int index = 0;
            Push(title, () =>
            {
                if (entries.Count > PerPage) Search(query, s => { query = s; index = 0; });
                var results = entries.Where(p => Matches(p.name + " " + p.key, query)).ToList();
                if (results.Count == 0) Hint("没有可选项，请检查搜索内容或先添加相应条目。");
                index = Pages(results.Count, index, p => index = p);
                int n = 0;
                RectTransform row = null;
                bool grid = entries.Count > 5;
                foreach (var item in results.Skip(index * PerPage).Take(PerPage))
                {
                    if (!grid || n % 2 == 0) row = Row();
                    var cell = grid ? Cell(row, (n % 2) * .5f, (n % 2 + 1) * .5f) : Cell(row, 0, 1);
                    Button(cell, item.name, () => { page = pages.Pop(); choose(item.key); },
                        selected == item.key ? Deep : Tile, selected == item.key ? Jade : Bright);
                    n++;
                }
            });
        }

        void Select(JObject obj, string key, string title, string choices, string fallback = "")
        {
            var pairs = choices.Split(' ').Select(s => s.Split('=')).ToDictionary(p => p[0], p => p[1]);
            string value = Str(obj, key, fallback.Length == 0 ? pairs.Keys.First() : fallback);
            Field(title, pairs.TryGetValue(value, out string v) ? v : value,
                () => Pick(title, pairs.Keys, k => pairs[k], s => Set(obj, key, s), value), Jade);
        }
    }
}
