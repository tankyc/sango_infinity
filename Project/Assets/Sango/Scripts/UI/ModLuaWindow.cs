using Sango.Core;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    // 池化模板复制序列化字段，监听器和访问句柄只属于当前实例。
    public sealed class ModLuaWindow : UGUIWindow
    {
        [SerializeField] internal string Owner;
        [SerializeField] string windowId;
        [SerializeField] Transform[] nodes;
        [SerializeField] string[] changes;
        bool bound;
        ModWindowApi api;

        internal void Configure(string id, JsonWindowLayout.Node[] layout, Transform[] transforms)
        {
            windowId = id;
            nodes = transforms;
            for (int i = 0; i < layout.Length; i++)
            {
                if (layout[i].change == null) continue;
                changes ??= new string[layout.Length];
                changes[i] = layout[i].change.Substring(4);
            }
        }

        public override void OnOpen(params object[] args) => OnOpen();

        public override void OnOpen()
        {
            if (!bound)
            {
                bound = true;
                for (int i = 0; i < (changes?.Length ?? 0); i++)
                    if (!string.IsNullOrEmpty(changes[i])) Bind(nodes[i], changes[i]);
            }
            if (!Game.Instance.Lua.HasMod(Owner)) return;
            api ??= new ModWindowApi(this, windowId, nodes);
            Game.Instance.Lua.Dispatch(Owner, "open", api);
        }

        void Bind(Transform node, string action)
        {
            string key = node.name;
            switch (node.GetComponent<JsonWidget>().control)
            {
                case InputField input: input.onEndEdit.AddListener(_ => InvokeAction(action, key)); break;
                case Toggle toggle: toggle.onValueChanged.AddListener(_ => InvokeAction(action, key)); break;
                case Dropdown dropdown: dropdown.onValueChanged.AddListener(_ => InvokeAction(action, key)); break;
                case Slider slider: slider.onValueChanged.AddListener(_ => InvokeAction(action, key)); break;
                case Scrollbar bar: bar.onValueChanged.AddListener(_ => InvokeAction(action, key)); break;
            }
        }

        internal void InvokeAction(string action, string source)
        {
            if (!IsOpen) return;
            api ??= new ModWindowApi(this, windowId, nodes);
            Game.Instance.Lua.Dispatch(Owner, "action", api, action, source);
        }

        void Release()
        {
            if (api == null) return;
            var old = api;
            api = null;
            Game.Instance.Lua.Dispatch(Owner, "close", old);
            old.Release();
        }

        public override void OnClose()
        {
            Release();
            base.OnClose();
        }

        protected override void OnDestroy()
        {
            Release();
            base.OnDestroy();
        }
    }
}
