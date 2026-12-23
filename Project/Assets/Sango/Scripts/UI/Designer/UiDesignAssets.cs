using System;
using System.Collections.Generic;
using System.IO;
using Sango.Loader;
using UnityEngine;
using Node = Sango.UI.JsonWindowLayout.Node;

namespace Sango.UI
{
    /// <summary>仅设计器首次打开素材库时读取目录。条目只保存描述，不持有 Sprite 或纹理。</summary>
    public static class UiDesignAssets
    {
        public const string Folder = "Assets/UI/AtlasTexture/";
        public const string Resource = "JsonUI/AtlasIndex";
        // 顺序与 Atlas.html 的套图记录一致，高亮可省略。
        static readonly string[] States = { "普通", "按下", "禁用", "高亮" };

        // JsonUtility 从随包的 AtlasIndex.json 填充这些字段。
#pragma warning disable CS0649
        [Serializable]
        public sealed class Item
        {
            [SerializeField] string file, tags;
            [SerializeField] int width, height, category;
            [SerializeField] bool border;
            Item[] group;

            public string Path => file;
            public string Name { get; private set; }
            public string Tags => tags;
            public int Width => width;
            public int Height => height;
            public bool HasBorder => border;
            public string Category { get; private set; }
            public string Family { get; private set; }
            public string State { get; private set; }

            internal void Initialize(string[] categories)
            {
                Name = System.IO.Path.GetFileNameWithoutExtension(file);
                file = Folder + file;
                Category = categories[category];
            }

            internal void Join(Item[] members, string title, int state)
            {
                if (group != null) throw new InvalidDataException("重复的按钮套图成员 " + Name);
                group = members;
                Family = title;
                State = States[state];
            }

            public bool Matches(string keyword)
            {
                if (string.IsNullOrEmpty(keyword)) return true;
                foreach (string term in Terms(keyword))
                {
                    if (Path.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        Tags.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        Category.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (HasBorder && "九宫格".Contains(term))) continue;
                    if (Family == null || (!Family.Contains(term) && !State.Contains(term) && !"套图".Contains(term)))
                        return false;
                }
                return true;
            }

            /// <summary>仅可见的选择器条目调用，与窗口共用 ObjectLoader 的资源解析及缓存。</summary>
            public UnityEngine.Sprite Load() => ObjectLoader.LoadObject<UnityEngine.Sprite>(Path);

            public void Apply(Node node, bool family = false)
            {
                if (node == null) throw new ArgumentNullException(nameof(node));
                if (family)
                {
                    if (group == null || !SupportsStates(node)) throw new InvalidDataException("需要按钮和有效的套图");
                    node.pressed = group[1].Path;
                    node.disabled = group[2].Path;
                    node.highlighted = group.Length == 4 ? group[3].Path : "";
                }
                var normal = family ? group[0] : this;
                node.sprite = normal.Path;
                node.sliced = normal.HasBorder;
            }
        }

        [Serializable]
        sealed class ButtonSet
        {
            public string name;
            public int[] members;
        }

        [Serializable]
        sealed class Index
        {
            public string[] categories;
            public Item[] items;
            public ButtonSet[] families;
        }

#pragma warning restore CS0649
        sealed class Catalog
        {
            public readonly IReadOnlyList<Item> Items;
            public readonly Dictionary<string, Item> Paths;

            public Catalog()
            {
                var asset = Resources.Load<TextAsset>(Resource);
                if (!asset) throw new InvalidDataException("缺少素材目录 " + Resource);
                var index = JsonUtility.FromJson<Index>(asset.text);
                Items = Array.AsReadOnly(index.items);
                Paths = new Dictionary<string, Item>(Items.Count, StringComparer.OrdinalIgnoreCase);
                foreach (var item in index.items)
                {
                    item.Initialize(index.categories);
                    Paths.Add(item.Path, item);
                }
                foreach (var set in index.families)
                {
                    var members = new Item[set.members.Length];
                    for (int i = 0; i < members.Length; ++i)
                    {
                        members[i] = index.items[set.members[i]];
                        members[i].Join(members, set.name, i);
                    }
                }
            }
        }

        static Catalog catalog;
        static Catalog Current => catalog ??= new Catalog();
        public static IReadOnlyList<Item> Items => Current.Items;

        public static bool TryGet(string path, out Item item)
        {
            item = null;
            return !string.IsNullOrEmpty(path) && Current.Paths.TryGetValue(path, out item);
        }

        public static bool SupportsStates(Node node) => node != null &&
            (node.kind == "button" || (JsonWidgetLibrary.TryGet(node.kind, out var item) &&
                (item.Fields & WidgetFields.Click) != 0));

        // 每次修改检索词只拆分一次，避免按条目反复分配字符串和数组。
        static string lastQuery;
        static string[] terms;

        static string[] Terms(string query)
        {
            if (lastQuery != query)
            {
                lastQuery = query;
                terms = query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            }
            return terms;
        }

        public static void Release()
        {
            catalog = null;
            lastQuery = null;
            terms = null;
        }
    }
}
