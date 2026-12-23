using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Asset = Sango.UI.UiDesignAssets.Item;

namespace Sango.UI
{
    public sealed partial class UiDesigner
    {
        sealed class AssetCard
        {
            public Button Button;
            public Image Thumb;
            public Text Name, Info;
            public Asset Item;
            public bool Loaded;
        }

        void PickAsset(int index, string field)
        {
            var node = doc.Nodes[index];
            bool canUseSet = field != "texture" && UiDesignAssets.SupportsStates(node);
            string target, current;
            switch (field)
            {
                case "sprite": target = canUseSet ? "普通图" : "主图"; current = node.sprite; break;
                case "texture": target = "纹理"; current = node.texture; break;
                case "highlighted": target = "高亮图"; current = node.highlighted; break;
                case "pressed": target = "按下图"; current = node.pressed; break;
                case "disabled": target = "禁用图"; current = node.disabled; break;
                default: throw new ArgumentOutOfRangeException(nameof(field));
            }

            const int columns = 6, pageSize = columns * 4;
            var box = Dialog("选择" + target + "    /    " + node.name, 1400, 834);
            var catalog = UiDesignAssets.Items;
            var results = new List<Asset>(catalog.Count);
            var cards = new AssetCard[pageSize];
            int filter = 0, page = 0, selected = -1;
            Coroutine pending = null, loading = null;

            var search = Field(box, "AssetSearch", "", 24, 80, 470, 42, hint: "搜索名称、分类、标签或状态，空格分隔多个关键词");
            search.characterLimit = 80;
            var filters = new Button[3];
            var total = Label(box, "", 870, 80, 138, 42, 17, Muted, TextAnchor.MiddleRight);
            var empty = Label(box, "没有匹配的素材，请更换搜索词或筛选条件", 24, 144, 984, 560, 20,
                Muted, TextAnchor.MiddleCenter);
            var pages = Label(box, "", 218, 721, 148, 42, 17, Bright, TextAnchor.MiddleCenter);
            Button first = null, previous = null, next = null, last = null, apply = null, useSet = null;

            var detail = Tint(At(box, "AssetDetails", 1032, 80, 344, 683), Header);
            var title = Label(detail, "", 18, 8, 308, 44, 21, Gold);
            var stage = Tint(At(detail, "Preview", 18, 56, 308, 198), Ink);
            var preview = Fill(stage, "Image", 12, 12, 12, 12).gameObject.AddComponent<Image>();
            preview.raycastTarget = false;
            preview.preserveAspect = true;
            var size = Label(detail, "", 18, 262, 308, 36, 17, Jade);
            var tags = Label(detail, "", 18, 305, 308, 80, 16, Bright, TextAnchor.UpperLeft);
            var family = Label(detail, "", 18, 390, 308, 34, 17, Gold);
            var path = Label(detail, "", 18, 433, 308, 72, 15, Muted, TextAnchor.UpperLeft);

            void Commit(bool wholeSet, bool clear = false)
            {
                var item = clear || selected < 0 ? null : cards[selected].Item;
                if (!clear && item == null) return;
                Property(index, n =>
                {
                    if (wholeSet) { item.Apply(n, true); return; }
                    string key = item?.Path ?? "";
                    switch (field)
                    {
                        case "sprite":
                            if (clear) n.sprite = "";
                            else item.Apply(n);
                            break;
                        case "texture": n.texture = key; break;
                        case "highlighted": n.highlighted = key; break;
                        case "pressed": n.pressed = key; break;
                        case "disabled": n.disabled = key; break;
                    }
                });
                Dismiss();
            }

            void LoadThumb(AssetCard card)
            {
                card.Loaded = true;
                try { card.Thumb.sprite = card.Item.Load(); }
                catch (Exception e) { problem.text = e.Message; }
                card.Thumb.enabled = card.Thumb.sprite != null;
                if (!card.Thumb.enabled) card.Info.text = "资源不可用";
            }

            void Choose(int slot)
            {
                if (selected >= 0) cards[selected].Button.targetGraphic.color = Tile;
                selected = slot;
                var card = slot < 0 ? null : cards[slot];
                if (card != null)
                {
                    card.Button.targetGraphic.color = Deep;
                    if (!card.Loaded) LoadThumb(card);
                }
                var item = card?.Item;
                preview.sprite = card?.Thumb.sprite;
                preview.enabled = preview.sprite != null;
                title.text = item?.Name ?? "未选中素材";
                size.text = item == null ? "" : $"{item.Width} × {item.Height} px" + (item.HasBorder ? "     九宫格" : "");
                tags.text = item == null ? "" : item.Category + "\n" + item.Tags;
                family.text = item?.Family != null ? $"按钮套图    {item.Family}    /    {item.State}" :
                    canUseSet && item != null ? "可在「按钮套图」中选择整套外观" : "";
                path.text = item?.Path ?? "";
                apply.interactable = preview.enabled && pending == null;
                useSet.interactable = apply.interactable && item?.Family != null;
            }

            // 固定数量的图槽分帧加载。快速翻页时取消旧页，选中项立即显示。
            IEnumerator LoadPage()
            {
                int loaded = 0;
                foreach (var card in cards)
                {
                    if (!box || !box.gameObject.activeInHierarchy) yield break;
                    if (card.Item == null || card.Loaded) continue;
                    LoadThumb(card);
                    if (++loaded % 4 == 0) yield return null;
                }
            }

            void ShowPage(int number, int focus = 0)
            {
                if (loading != null) StopCoroutine(loading);
                int count = (results.Count + pageSize - 1) / pageSize;
                page = Mathf.Clamp(number, 0, Mathf.Max(0, count - 1));
                pages.text = count == 0 ? "0 / 0" : $"{page + 1} / {count}";
                previous.interactable = first.interactable = page > 0;
                next.interactable = last.interactable = page + 1 < count;
                empty.enabled = count == 0;
                for (int i = 0; i < pageSize; ++i)
                {
                    var card = cards[i];
                    int offset = page * pageSize + i;
                    var item = offset < results.Count ? results[offset] : null;
                    card.Button.gameObject.SetActive(item != null);
                    if (card.Item == item) continue;
                    card.Item = item;
                    card.Loaded = card.Thumb.enabled = false;
                    card.Thumb.sprite = null;
                    if (item == null) continue;
                    card.Name.text = item.Family == null ? item.Name : item.Family + " · " + item.State;
                    card.Info.text = $"{item.Width} × {item.Height}" + (item.HasBorder ? "   九宫格" : "");
                    if (!Application.isPlaying) LoadThumb(card);
                }
                Choose(count > 0 ? focus : -1);
                if (Application.isPlaying && count > 0) loading = StartCoroutine(LoadPage());
            }

            void FilterAssets(int type, bool locate = false)
            {
                if (pending != null) StopCoroutine(pending);
                pending = null;
                filter = type;
                for (int i = 0; i < filters.Length; i++)
                    filters[i].targetGraphic.color = i == type ? Deep : Tile;
                results.Clear();
                string query = search.text;
                int focus = 0;
                for (int i = 0; i < catalog.Count; ++i)
                {
                    var item = catalog[i];
                    if ((type == 1 && !item.HasBorder) || (type == 2 && item.Family == null) || !item.Matches(query)) continue;
                    if (locate && item.Path == current) focus = results.Count;
                    results.Add(item);
                }
                total.text = $"共 {results.Count} 张";
                ShowPage(focus / pageSize, focus % pageSize);
            }

            IEnumerator Search()
            {
                yield return new WaitForSecondsRealtime(.18f);
                pending = null;
                if (box && box.gameObject.activeInHierarchy) Safe(() => FilterAssets(filter));
            }

            for (int i = 0; i < pageSize; ++i)
            {
                int slot = i;
                var button = Btn(box, "素材", 24 + i % columns * 166, 144 + i / columns * 143, 154, 131,
                    () => Choose(slot), size: 16);
                button.name = "AssetSlot" + slot;
                var caption = button.GetComponentInChildren<Text>();
                caption.rectTransform.offsetMin = new Vector2(3, 26);
                caption.rectTransform.offsetMax = new Vector2(-3, -81);
                var image = At(button.transform, "Thumb", 8, 7, 138, 70).gameObject.AddComponent<Image>();
                image.raycastTarget = false;
                image.preserveAspect = true;
                cards[i] = new AssetCard
                {
                    Button = button, Thumb = image, Name = caption,
                    Info = Label(button.transform, "", 5, 105, 144, 22, 14, Muted, TextAnchor.MiddleCenter)
                };
            }
            Btn(box, "清空", 502, 80, 72, 42, () => search.text = "");
            filters[0] = Btn(box, "全部", 594, 80, 72, 42, () => FilterAssets(0));
            filters[1] = Btn(box, "九宫格", 674, 80, 78, 42, () => FilterAssets(1));
            filters[2] = Btn(box, "按钮套图", 760, 80, 94, 42, () => FilterAssets(2));
            first = Btn(box, "首页", 24, 721, 76, 42, () => ShowPage(0));
            previous = Btn(box, "上一页", 108, 721, 106, 42, () => ShowPage(page - 1));
            next = Btn(box, "下一页", 370, 721, 106, 42, () => ShowPage(page + 1));
            last = Btn(box, "末页", 484, 721, 76, 42, () => ShowPage(int.MaxValue));
            Btn(box, "清除" + target, 856, 721, 152, 42, () => Commit(false, true), Tile, Danger);
            useSet = Btn(detail, "应用整套按钮", 18, 548, 308, 48, () => Commit(true), Deep, Jade);
            useSet.gameObject.SetActive(canUseSet);
            apply = Btn(detail, "应用为" + target, 18, 610, 308, 54, () => Commit(false), Jade, Ink, 19);
            search.onValueChanged.AddListener(_ =>
            {
                if (Application.isPlaying)
                {
                    if (pending != null) StopCoroutine(pending);
                    apply.interactable = useSet.interactable = false;
                    pending = StartCoroutine(Search());
                }
                else Safe(() => FilterAssets(filter));
            });
            FilterAssets(0, true);
        }
    }
}
