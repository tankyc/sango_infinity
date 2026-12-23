using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Node = Sango.UI.JsonWindowLayout.Node;

namespace Sango.UI
{
    public sealed partial class UiDesigner
    {
        static readonly (string file, string root, string title)[] parts =
        {
            ("Report", "Season", "四季日期牌"),
            ("Report", "Resources", "资源增减栏"),
            ("Report", "CommandMap", "地图与据点标记"),
            ("Report", "Facilities", "设施槽位组"),
            ("Report", "Troops", "部队状态名牌"),
            ("Report", "Toolbar", "工具图标栏"),
            ("Council", "Round", "回合计数器"),
            ("Council", "Study", "能力研习节点"),
            ("Council", "Speech", "军议对话条"),
            ("Council", "Cards", "舌战话题牌"),
            ("Council", "Tactics", "计策印记")
        };
        const int PerPage = 12;
        sealed class Tool
        {
            public string title, search;
            public Func<Node> create;
            public Func<JsonWindowLayout> load;
        }
        readonly List<Tool> library = new List<Tool>();
        readonly List<Tool> filtered = new List<Tool>();
        readonly Button[] tiles = new Button[PerPage];
        Button components, templates;
        InputField filter;
        int page;
        Text pages;

        void BuildLibrary()
        {
            components = Btn(left, "元件库", 12, 12, 139, 38, () => Library(false));
            templates = Btn(left, "组合模板", 158, 12, 139, 38, () => Library(true));
            filter = Field(left, "Filter", "", 12, 60, 285, 36, hint:"搜索名称、类别或英文标识");
            filter.onValueChanged.AddListener(Filter);
            for (int i = 0; i < PerPage; i++)
            {
                int slot = i;
                var b = tiles[i] = Btn(left, "", 12 + i % 2 * 146, 106 + i / 2 * 42, 139, 36,
                    () => Place(ToolAt(slot), null), size:16);
                b.name = "Tool" + i;
                var pointer = b.gameObject.AddComponent<UiDesignPointer>();
                pointer.begin = e =>
                {
                    e.eligibleForClick = false;
                    ghost = Tint(Mid(transform, "Drag", 158, 42), Deep);
                    Write(Fill(ghost, "Name"), ToolAt(slot).title, 16, Bright, TextAnchor.MiddleCenter);
                };
                pointer.move = e => { if (ghost) ghost.anchoredPosition = Local((RectTransform)transform, e); };
                pointer.end = e =>
                {
                    if (!ghost) return;
                    DeleteObject(ghost.gameObject);
                    ghost = null;
                    if (RectTransformUtility.RectangleContainsScreenPoint(viewport, e.position, e.pressEventCamera))
                        Safe(() => Place(ToolAt(slot), e));
                };
                pointer.wheel = e => Page(page - Math.Sign(e.scrollDelta.y));
            }
            Btn(left, "上一页", 12, 363, 86, 34, () => Page(page - 1), Header, Muted, 15);
            pages = Label(left, "", 98, 363, 113, 34, 15, Muted, TextAnchor.MiddleCenter);
            Btn(left, "下一页", 211, 363, 86, 34, () => Page(page + 1), Header, Muted, 15);
            Library(false);
            BuildTree();
        }

        Tool ToolAt(int slot) => filtered[page * PerPage + slot];

        void Library(bool partsOnly)
        {
            components.image.color = partsOnly ? Header : Deep;
            templates.image.color = partsOnly ? Deep : Header;
            library.Clear();
            if (partsOnly)
            {
                foreach (var part in parts)
                    library.Add(new Tool { title = part.title, search = part.title + part.root, load = () => Part(part.file, part.root) });
                foreach (var entry in store.ListTemplates())
                    library.Add(new Tool { title = entry.Name, search = entry.Name + entry.Source, load = () => store.Open(entry) });
            }
            else
            {
                void Simple(string kind, string title, int w, int h) =>
                    library.Add(new Tool { title = title, search = kind + title + "基础", create = () =>
                        new Node { kind = kind, name = kind, size = new float[] { w, h }, text = kind == "text" ? "文本" : null,
                            fontSize = kind == "text" ? 22 : (int?)null } });
                Simple("panel", "空白容器", 360, 200);
                Simple("image", "图片", 150, 100);
                Simple("text", "纯文本", 200, 36);
                Simple("rawImage", "原始纹理", 124, 144);
                foreach (var item in JsonWidgetLibrary.Items)
                    library.Add(new Tool { title = item.Title, search = item.Title + item.Id + item.Category,
                        create = () => item.NewNode(item.Id.Substring(3)) });
            }
            filter.SetTextWithoutNotify("");
            Filter("");
        }

        static JsonWindowLayout Part(string file, string root)
        {
            var source = new UiDesignDocument(Sample(file));
            for (int i = 1; i < source.Count; i++)
                if (source.Nodes[i].name == root) return source.Extract(new[] { i });
            throw new InvalidOperationException("组合模板中未找到 " + root);
        }

        void Filter(string value)
        {
            filtered.Clear();
            foreach (var tool in library)
                if (tool.search.IndexOf(value.Trim(), StringComparison.OrdinalIgnoreCase) >= 0) filtered.Add(tool);
            Page(0);
        }

        void Page(int value)
        {
            if (ghost) return;
            int count = Math.Max(1, (filtered.Count + PerPage - 1) / PerPage);
            page = Mathf.Clamp(value, 0, count - 1);
            pages.text = (page + 1) + " / " + count + "  ·  " + filtered.Count;
            for (int i = 0; i < tiles.Length; i++)
            {
                bool used = page * PerPage + i < filtered.Count;
                tiles[i].gameObject.SetActive(used);
                if (used) tiles[i].GetComponentInChildren<Text>().text = ToolAt(i).title;
            }
        }

        void Place(Tool tool, PointerEventData pointer)
        {
            int parent = pointer == null ? ParentForNew() : Hit(pointer, true);
            if (parent < 0) { Status("请拖到画板内的未锁定容器", true); return; }
            Vector2 drop = Vector2.zero;
            if (pointer != null)
            {
                var content = Content(parent);
                drop = Snap(Local(content, pointer) - content.rect.center);
            }
            Structure(() =>
            {
                if (tool.create != null)
                {
                    var node = tool.create();
                    node.pos = Pair(drop);
                    return new[] { doc.Add(node, parent) };
                }
                var template = tool.load();
                foreach (var node in template.nodes)
                    if (node.parent == 0)
                    {
                        node.pos ??= new float[2];
                        node.pos[0] += drop.x;
                        node.pos[1] += drop.y;
                    }
                return doc.Insert(template, parent);
            });
            Status("已插入 " + tool.title + "    /    父级  " + doc.Nodes[parent].name);
        }

        void SaveTemplate()
        {
            var layout = doc.Extract(Indices());
            var p = Dialog("保存选中项为组合模板", 590, 240);
            Label(p, "模板名称", 24, 84, 100, 40);
            var name = Field(p, "TemplateName", layout.nodes[1].name, 134, 84, 428, 40);
            Btn(p, "保存模板", 410, 172, 152, 42, () =>
            {
                string title = name.text.Trim();
                string path = store.SaveTemplate(title, layout);
                Dismiss();
                Library(true);
                filter.text = title;
                Status("已保存模板    " + path);
            }, Jade, Ink);
        }
    }
}
