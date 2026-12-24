using System;
using System.Collections.Generic;
using Sango.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.Core
{
    /// <summary>一次开窗期间的控件访问。只索引 JSON 声明的节点，不暴露预制件内部结构。</summary>
    public sealed class ModWindowApi
    {
        sealed class Control
        {
            public Transform node;
            public Selectable input;
            public Text text;
            public Image fill;
        }

        ModLuaWindow window;
        Transform[] nodes;
        Dictionary<string, int> names;
        readonly Dictionary<int, Control> cache = new Dictionary<int, Control>();
        public string Name { get; }

        internal ModWindowApi(ModLuaWindow window, string name, Transform[] nodes)
        {
            this.window = window;
            Name = name;
            this.nodes = nodes;
        }

        internal void Release()
        {
            window = null;
            nodes = null;
            names = null;
            cache.Clear();
        }

        // 只在 Lua 首次访问某个名称时转换一次字符串，之后跨语言传递整数。
        public int Resolve(string key)
        {
            if (!window) throw new InvalidOperationException("窗口已关闭");
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("缺少控件名");
            int index;
            if (key[0] == '#' && int.TryParse(key.AsSpan(1), out index))
            {
                if (index < 1 || index >= nodes.Length) throw new ArgumentException("控件序号越界 " + key);
            }
            else
            {
                if (names == null)
                {
                    names = new Dictionary<string, int>(nodes.Length, StringComparer.Ordinal);
                    for (int i = 1; i < nodes.Length; ++i)
                    {
                        string name = nodes[i].name;
                        if (!names.TryAdd(name, i)) names[name] = -1;
                    }
                }
                if (!names.TryGetValue(key, out index)) throw new ArgumentException("找不到控件 " + key);
                if (index < 0) throw new ArgumentException("控件重名，请改名或使用 #节点序号 " + key);
            }
            return index;
        }

        Control Find(int index)
        {
            if (!window) throw new InvalidOperationException("窗口已关闭");
            if (index < 1 || index >= nodes.Length) throw new ArgumentOutOfRangeException(nameof(index));
            if (cache.TryGetValue(index, out var item)) return item;
            var node = nodes[index];
            node.TryGetComponent<JsonWidget>(out var widget);
            return cache[index] = new Control
            {
                node = node,
                input = widget ? widget.control : node.GetComponent<Selectable>(),
                text = widget ? widget.caption : node.GetComponent<Text>(),
                fill = widget ? widget.fill : null
            };
        }

        public string GetText(int key)
        {
            var c = Find(key);
            if (c.input is InputField input) return input.text;
            if (c.text) return c.text.text;
            throw new ArgumentException(key + " 不支持文字");
        }

        public void SetText(int key, string value)
        {
            var c = Find(key);
            if (c.input is InputField input) input.SetTextWithoutNotify(value);
            else if (c.text) c.text.text = value;
            else throw new ArgumentException(key + " 不支持文字");
        }

        public float GetValue(int key)
        {
            var c = Find(key);
            switch (c.input)
            {
                case Toggle toggle: return toggle.isOn ? 1 : 0;
                case Dropdown list: return list.value;
                case Slider slider: return slider.value;
                case Scrollbar bar: return bar.value;
                default:
                    if (c.fill) return c.fill.fillAmount;
                    throw new ArgumentException(key + " 不支持数值");
            }
        }

        public void SetValue(int key, float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) throw new ArgumentException("无效数值");
            var c = Find(key);
            switch (c.input)
            {
                case Toggle toggle: toggle.SetIsOnWithoutNotify(value != 0); break;
                case Dropdown list: list.SetValueWithoutNotify(Mathf.RoundToInt(value)); break;
                case Slider slider: slider.SetValueWithoutNotify(value); break;
                case Scrollbar bar: bar.SetValueWithoutNotify(value); break;
                default:
                    if (!c.fill) throw new ArgumentException(key + " 不支持数值");
                    c.fill.fillAmount = value;
                    break;
            }
        }

        public void SetActive(int key, bool active) => Find(key).node.gameObject.SetActive(active);

        public void SetInteractable(int key, bool enabled)
        {
            var input = Find(key).input;
            if (!input) throw new ArgumentException(key + " 不是交互控件");
            input.interactable = enabled;
        }

        public void Close()
        {
            if (window && window.IsOpen) window.Close();
        }
    }
}
