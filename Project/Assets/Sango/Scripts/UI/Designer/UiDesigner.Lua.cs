using System;
using System.Collections.Generic;
using System.Text;

namespace Sango.UI
{
    public sealed partial class UiDesigner
    {
        void EditScript()
        {
            if (original != null || doc.Dirty)
            {
                Status(original != null ? "Lua 脚本仅用于自建窗口" : "请先保存窗口，再编辑 Lua 脚本", true);
                return;
            }
            var previous = store.ReadScript(windowName);
            var actions = new List<string>();
            var seen = new HashSet<string>();
            foreach (var node in doc.Nodes)
            {
                var action = node.change ?? node.click;
                if (JsonWindowLayout.IsLuaAction(action) && seen.Add(action)) actions.Add(action.Substring(4));
            }
            var source = previous ?? ScriptTemplate(actions);
            if (source.Length > 16000)
                throw new InvalidOperationException("脚本过长，请使用外部编辑器修改 Lua/Windows/" + windowName + ".lua");
            var box = Dialog("Lua/Windows/" + windowName + ".lua", 1130, 790);
            Label(box, actions.Count == 0 ? "在控件的点击或变化动作中填写 lua:方法名" :
                "当前窗口动作    " + string.Join("    ", actions), 24, 72, 1080, 38, 17, Gold);
            var input = Field(box, "LuaSource", source, 24, 118, 1082, 498, multiline:true);
            input.textComponent.supportRichText = false;
            input.characterLimit = 16000;
            Label(box, "ui.getText / setText    ·    getValue / setValue    ·    setActive / setInteractable    ·    close()    ·    mod.open(窗口标识)",
                24, 622, 1082, 38, 16, Muted);
            Label(box, store.IsEnabled ? "保存会重新加载本模组的脚本并重置 Lua 状态，重新打开窗口生效。" :
                "保存后请启用「我的界面设计」并重启游戏。交互预览不会执行 Lua。", 24, 664, 1082, 38, 17, Jade);
            Btn(box, "保存脚本", 952, 720, 154, 46, () =>
            {
                var code = input.text;
                var env = Core.Game.Instance.Lua.Env;
                if (env != null)
                {
                    // 只编译，不执行。入口与模块依赖由正式加载流程处理。
                    using var check = env.LoadString(code, "@" + windowName + ".lua");
                }
                store.SaveScript(windowName, code, previous);
                Dismiss();
                try
                {
                    Status(live && store.ReloadScript() ? "Lua 已重载，请重新打开窗口。" :
                        "已保存脚本。请启用「我的界面设计」并重启游戏后使用。");
                }
                catch (Exception e) { Status("脚本已保存，重载失败  " + e.Message, true); }
            }, Jade, Ink);
        }

        static string ScriptTemplate(List<string> actions)
        {
            var text = new StringBuilder(
                "local actions = {}\n\nlocal function onOpen(ui)\n    -- ui.setText(\"Window\", \"军需\")\nend\n\n");
            foreach (var name in actions)
                text.Append("actions[\"").Append(name).Append("\"] = function(ui, source)\n")
                    .Append("    mod.log(source)\nend\n\n");
            return text.Append("return { onOpen = onOpen, actions = actions }\n").ToString();
        }
    }
}
