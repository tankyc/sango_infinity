using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    public sealed partial class UiDesigner
    {
        UiOriginalWindow original;
        bool savedPatch;

        bool IncludesOriginal()
        {
            if (original != null)
                foreach (int id in selection)
                    if (original.IsOriginal(doc.IndexOfId(id))) return true;
            return false;
        }

        void RequireCustomSelection()
        {
            if (IncludesOriginal()) throw new InvalidOperationException("保留原节点以维持游戏引用。可隐藏原节点，新增元件可复制和删除。");
        }

        void BrowseOriginals()
        {
            var p = Dialog("原版窗口    /    选择要修改的界面", 1056, 738);
            var search = Field(p, "Search", "", 24, 78, 620, 42, hint:"搜索中文名称或窗口标识，如 对话、window_start");
            var total = Label(p, "", 654, 78, 378, 42, 16, Muted, TextAnchor.MiddleRight);
            var results = new List<string>();
            const int size = 16;
            int page = 0;
            var items = new Button[size];
            var titles = new Text[size];
            var keys = new Text[size];
            for (int i = 0; i < size; i++)
            {
                int slot = i;
                var b = items[i] = Btn(p, "", 24 + i % 2 * 510, 140 + i / 2 * 62, 498, 56,
                    () => LoadOriginal(results[page * size + slot]));
                b.name = "Original" + slot;
                titles[i] = b.GetComponentInChildren<Text>();
                titles[i].rectTransform.offsetMin = new Vector2(14, 25);
                titles[i].alignment = TextAnchor.MiddleLeft;
                keys[i] = Label(b.transform, "", 14, 27, 466, 26, 14, Muted);
            }
            var pages = Label(p, "", 456, 644, 144, 40, 17, Jade, TextAnchor.MiddleCenter);
            void ShowPage(int number)
            {
                int count = Math.Max(1, (results.Count + size - 1) / size);
                page = Mathf.Clamp(number, 0, count - 1);
                pages.text = (page + 1) + " / " + count;
                for (int i = 0; i < size; ++i)
                {
                    int id = page * size + i;
                    items[i].gameObject.SetActive(id < results.Count);
                    if (id >= results.Count) continue;
                    keys[i].text = results[id];
                    titles[i].text = UiOriginalWindow.Title(results[id]);
                }
            }
            void Search(string query)
            {
                results.Clear();
                query = query.Trim();
                foreach (string name in UiOriginalWindow.Names)
                {
                    if (!UiOriginalWindow.Title(name).Contains(query) && name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (name == "window_start" || name == "window_game" || name == "window_dialog5" || name == "window_game_setting")
                        results.Insert(0, name);
                    else results.Add(name);
                }
                total.text = results.Count + " 个匹配窗口    /    按需加载原版资源";
                ShowPage(0);
            }
            Btn(p, "上一页", 334, 644, 122, 40, () => ShowPage(page - 1));
            Btn(p, "下一页", 600, 644, 122, 40, () => ShowPage(page + 1));
            problem.rectTransform.anchoredPosition = new Vector2(24, -686);
            problem.rectTransform.sizeDelta = new Vector2(1008, 46);
            search.onValueChanged.AddListener(Search);
            Search("");
        }

        void LoadOriginal(string name)
        {
            var patch = store.OpenPatch(name);
            var source = new UiOriginalWindow(name, patch);
            Render(source.Document, source);
            doc = source.Document;
            original = source;
            windowName = name;
            savedPatch = patch != null && patch.nodes.Length > 0;
            Dismiss();
            selection.Clear();
            treeContent.anchoredPosition = Vector2.zero;
            Fit();
            Select(0);
            Status("原版窗口    /    " + UiOriginalWindow.Title(name) + (savedPatch ? "    ·    已载入本地补丁" : "") +
                "    /    保留原节点与游戏事件，可修改样式、隐藏或追加元件。动态内容以游戏运行时为准。");
        }

        void CompareOriginal()
        {
            var box = Dialog("对照预览    /    " + UiOriginalWindow.Title(windowName) + "    /    " + Dimensions, 1540, 856);
            var area = Tint(At(box, "Screen", 24, 78, 1492, 708), Ink, true);
            var paper = Tint(Mid(area, "Preview", board.sizeDelta.x, board.sizeDelta.y), Tile);
            paper.gameObject.AddComponent<RectMask2D>();
            paper.localScale = Vector3.one * Mathf.Min(1492f / board.sizeDelta.x, 708f / board.sizeDelta.y);
            RectTransform[] old = null;
            var current = original.BuildPreview(paper);
            var mode = Label(box, "修改后", 26, 792, 110, 50, 19, Gold);
            Label(box, "静态显示，不运行游戏脚本或按钮事件", 142, 792, 544, 50, 16, Muted);
            Btn(box, "查看原版", 1054, 798, 138, 40, () =>
            {
                old ??= original.BuildPreview(paper, true);
                current[0].gameObject.SetActive(false);
                old[0].gameObject.SetActive(true);
                mode.text = "原版";
            });
            Btn(box, "查看修改", 1204, 798, 138, 40, () =>
            {
                if (old != null) old[0].gameObject.SetActive(false);
                current[0].gameObject.SetActive(true);
                mode.text = "修改后";
            }, Deep, Jade);
            Btn(box, "返回编辑", 1354, 798, 160, 40, Dismiss);
        }

        void SaveOriginal()
        {
            var patch = original.Export();
            var p = Dialog("保存原版窗口补丁    /    " + UiOriginalWindow.Title(windowName), 860, 614);
            Label(p, windowName + ".json     ·     " + patch.nodes.Length + " 条差异", 24, 68, 810, 40, 17, Jade);
            const int perPage = 8;
            int page = 0, pages = Math.Max(1, (patch.nodes.Length + perPage - 1) / perPage);
            var lines = new Text[Math.Min(patch.nodes.Length, perPage)];
            for (int i = 0; i < lines.Length; ++i)
                lines[i] = Label(p, "", 24, 122 + 36 * i, 812, 36, 16);
            var number = Label(p, "", 370, 416, 120, 34, 16, Muted, TextAnchor.MiddleCenter);
            void Bind(int value)
            {
                page = Mathf.Clamp(value, 0, pages - 1);
                number.text = pages > 1 ? (page + 1) + " / " + pages : "";
                for (int i = 0; i < lines.Length; ++i)
                {
                    int index = page * perPage + i;
                    if (index >= patch.nodes.Length) { lines[i].text = ""; continue; }
                    var n = patch.nodes[index];
                    var path = string.IsNullOrEmpty(n.path) ? "窗口根节点" : n.path;
                    if (path.Length > 54) path = "…" + path.Substring(path.Length - 53);
                    lines[i].text = n.kind == null ? "修改    " + path : "新增    " + path + "    /    " + n.name;
                }
            }
            Bind(0);
            if (pages > 1)
            {
                Btn(p, "上一页", 260, 416, 108, 34, () => Bind(page - 1));
                Btn(p, "下一页", 492, 416, 108, 34, () => Bind(page + 1));
            }
            if (lines.Length == 0) Label(p, savedPatch ? "已撤销所有修改。保存将移除本窗口补丁。" : "当前与原版一致。", 24, 130, 788, 40);
            Label(p, "仅写入「我的界面设计」。其他模组的补丁、运行时脚本和动画可能影响最终显示。",
                24, 454, 808, 62, 16, Muted);
            if (savedPatch || patch.nodes.Length > 0)
                Btn(p, "确认保存", 674, 538, 162, 46, () => WritePatch(patch), Jade, Ink);
            if (savedPatch)
                Btn(p, "恢复原版", 506, 538, 152, 46, () =>
                {
                    var confirm = Dialog("恢复原版    /    " + UiOriginalWindow.Title(windowName), 660, 270);
                    Label(confirm, "将移除工坊对本窗口的修改和新增元件，放弃未保存的编辑。自建窗口入口和其他模组不受影响。",
                        26, 68, 606, 100, 18);
                    Btn(confirm, "确认恢复", 478, 192, 156, 46, () =>
                    {
                        WritePatch(new JsonWindowLayout { version = 1, mode = "patch", nodes = Array.Empty<JsonWindowLayout.Node>() }, true);
                    }, Tile, Danger);
                }, Tile, Danger);
            problem.rectTransform.sizeDelta = new Vector2(460, 68);
        }

        void WritePatch(JsonWindowLayout patch, bool reopen = false)
        {
            string path = store.SavePatch(windowName, patch);
            savedPatch = patch.nodes.Length > 0;
            doc.MarkSaved();
            UpdateTitle();
            Dismiss();
            if (reopen) LoadOriginal(windowName);
            Status((savedPatch ? "已保存补丁    " : "已恢复原版    ") + path);
            if (!live) return;
            try
            {
                store.Reload();
                reloaded = true;
                Status((savedPatch ? "已重载补丁    " : "已恢复原版    ") + windowName + "    /    下次打开该窗口时生效。" +
                    (store.IsEnabled ? "" : "重启后请在模组管理中启用「我的界面设计」。"));
            }
            catch (Exception e) { Status("文件已更新，重载失败  " + e.Message, true); }
        }
    }
}
