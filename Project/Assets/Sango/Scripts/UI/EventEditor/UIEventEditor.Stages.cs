using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Sango.Core.Event;
using UnityEngine;

namespace Sango.UI
{
    public sealed partial class UIEventEditor
    {
        static readonly Dictionary<string, string> Ops = new Dictionary<string, string>
        {
            ["TalkWindow"]="旁白", ["Talk"]="武将台词", ["Choice"]="玩家选择", ["Effect"]="执行效果",
            ["Picture"]="图文演出", ["Label"]="跳转标记", ["Jump"]="跳转", ["Branch"]="条件分支",
            ["Message"]="情报消息", ["InfoPanel"]="情报面板", ["Wait"]="等待", ["Camera"]="移动镜头",
            ["Bgm"]="配乐", ["Se"]="音效", ["SceneChange"]="场景切换", ["CloseUp"]="人物特写",
            ["SetFlag"]="设置旗标", ["SetVar"]="设置变量", ["CallEvent"]="调用事件", ["Schedule"]="预约事件",
            ["WeatherEffect"]="天气", ["FireEffect"]="起火", ["Duel"]="单挑", ["Battle"]="战斗",
            ["DebateFake"]="舌战对白", ["Voice"]="语音", ["PictureClose"]="关闭图片", ["Parallel"]="并行指令",
            ["Window"]="游戏窗口", ["SkipAll"]="跳过演出", ["QuitScenario"]="退出剧本", ["End"]="结束"
        };

        static string OpName(string op) => Ops.TryGetValue(op, out var name) ? name : op;

        static string Lines(JArray items) => string.Join("\n", items.Select(x => x is JObject o ? Str(o, "Text") : (string)x));

        string Summary(string op, JObject p)
        {
            if (p == null) return "";
            switch (op)
            {
                case "Effect": return p["Effects"] is JArray effects ? string.Join("、", effects.OfType<JObject>().Select(e => EffectName(Str(e, "Type")))) : "";
                case "Choice": return p["Options"] is JArray choices ? Lines(choices).Replace("\n", " / ") : "";
                case "Label": return Str(p, "Name");
                case "Branch": case "Jump": return "→ " + Str(p, "Target");
                case "Wait": return Str(p, "Seconds") + " 秒";
                case "CallEvent": case "Schedule": return "#" + Str(p, "EventId");
                case "SetFlag": return Str(p, "Flag");
                case "SetVar": return Str(p, "Var");
                case "Bgm": return Str(p, "EveBgmId", Str(p, "Action"));
                case "Se": return Str(p, "EveSeId", Str(p, "Action"));
                case "SceneChange":
                    if (p.Value<bool>("Close")) return "关闭背景";
                    if (Str(p, "Image").Length > 0) return ImageCaption(p);
                    return p.Value<int?>("EveScene") >= 0 ? "场景 " + Str(p, "EveScene") : "关闭背景";
            }
            string text = p["Lines"] is JArray lines ? Lines(lines) : p["Rows"] is JArray rows ? Lines(rows) : Str(p, "Text");
            string summary = (SlotName(Str(p, "Slot")) + "　" + Str(p, "Title") + "　" + text).Trim();
            return summary.Length == 0 && Str(p, "Image").Length > 0 ? ImageCaption(p) : summary;
        }

        void Stages()
        {
            var stages = List(Data, "Stages");
            Line("＋ 添加演出指令", () => AddStage(stages, Math.Max(0,
                (stages.Last as JObject)?.Value<string>("Op") == "End" ? stages.Count - 1 : stages.Count)), Jade);
            Hint("点选指令可调整顺序、复制或在下方插入。新增指令默认放在末尾的「结束」前。");
            Items(stages, stage =>
            {
                string op = Str(stage, "Op", "End");
                return (stage.Value<bool>("Disabled") ? "停用　" : "") + OpName(op) + "　" + Summary(op, stage["Params"] as JObject);
            }, Stage);
        }

        void AddStage(JArray stages, int index)
        {
            Pick("添加演出指令", Ops.Keys, OpName, op =>
            {
                var p = new JObject();
                switch (op)
                {
                    case "WeatherEffect": p["Kind"] = "Rain"; break;
                    case "Wait": p["Seconds"] = 1; break;
                    case "Bgm": p["EveBgmId"] = 0; break;
                    case "Se": p["EveSeId"] = 601; break;
                    case "FireEffect": p["Turns"] = 1; break;
                    case "Talk":
                        p["Slot"] = Actors.OfType<JObject>().FirstOrDefault(x => Str(x, "Type", "Person") == "Person")?["Key"]?.DeepClone();
                        break;
                }
                var stage = new JObject { ["Op"] = op, ["Params"] = p };
                stages.Insert(index, stage);
                dirty = true;
                Item(stages, stage, OpName(op), () => Stage(stage));
            });
        }

        void Stage(JObject stage)
        {
            string op = Str(stage, "Op", "End");
            Hint(OpName(op), Gold);
            var p = Obj(stage, "Params");
            switch (op)
            {
                case "Talk":
                    SlotField(p, "Slot", "说话武将", "Person");
                    if (!Actors.OfType<JObject>().Any(x => Str(x, "Type", "Person") == "Person"))
                        Line("前往添加武将", () => Push("角色", Slots), Jade);
                    goto case "DebateFake";
                case "DebateFake":
                    if (p["Lines"] is JArray lines) Dialogue(lines);
                    else ScriptText(p);
                    break;
                case "TalkWindow": case "Message": ScriptText(p); break;
                case "Label": TextField(p, "Name", "标记名称"); break;
                case "Jump": Target(p, "Target", "跳转至"); break;
                case "Branch":
                    Field("分支条件", p["Conditions"] is JObject ? "已设置" : "未设置", () => Push("分支条件", () => Conditions(p, "Conditions")));
                    Target(p, "Target", "满足时跳至");
                    Target(p, "Else", "不满足时", true);
                    break;
                case "Choice": Options(p); break;
                case "Effect": Effects(p); break;
                case "SetFlag": case "SetVar":
                    foreach (var key in EventEffectBase.Create(op).GetMeta().Params) Parameter(p, key, op, true);
                    break;
                case "Schedule": case "CallEvent":
                    EventField(p);
                    if (op == "Schedule") Number(p, "DelayTurns", "延迟回合");
                    break;
                case "Wait": Seconds(p, "Seconds", "等待秒数"); break;
                case "InfoPanel": case "Picture": case "CloseUp":
                    ArtworkFields(p, false);
                    if (op == "CloseUp") SlotField(p, "Slot", "特写武将", "Person");
                    TextField(p, "Title", "标题");
                    if (op == "InfoPanel" && p["Rows"] is JArray rows) Dialogue(rows);
                    else ScriptText(p);
                    ImageReference(p, false);
                    Seconds(p, "MinSeconds", "最短显示秒数");
                    Toggle(p, "PauseBgm", "暂停配乐");
                    break;
                case "SceneChange":
                    ArtworkFields(p, true);
                    ImageReference(p, true);
                    Seconds(p, "Fade", "淡入秒数");
                    break;
                case "Camera":
                    SlotField(p, "Slot", "镜头目标");
                    Number(p, "X", "横坐标");
                    Number(p, "Y", "纵坐标");
                    Seconds(p, "Seconds", "移动秒数", .6f);
                    Toggle(p, "Persist", "保持镜头");
                    break;
                case "Bgm": case "Se":
                    Select(p, "Action", "操作", op == "Bgm" ? "Play=播放 Stop=停止 Pause=暂停 Resume=继续" : "Play=播放 Stop=停止");
                    if (op == "Bgm") Number(p, "EveBgmId", "配乐编号", 0, 0, 29);
                    else Number(p, "EveSeId", "音效编号", 601);
                    Toggle(p, "Loop", "循环", op == "Bgm");
                    break;
                case "Voice": TextField(p, "Audio", "语音资源"); break;
                case "WeatherEffect":
                    Select(p, "Kind", "天气", "Rain=下雨 Snow=下雪 Wind=风 Clear=清除");
                    Number(p, "Intensity", "强度", 60, 0, 100); break;
                case "FireEffect":
                    SlotField(p, "Slot", "目标地格");
                    SlotField(p, "SourceSlot", "来源部队", "Troop");
                    Number(p, "Turns", "持续回合", 1); break;
                case "Duel": case "Battle":
                    SlotField(p, op == "Duel" ? "ChallengerSlot" : "Slot", "发起部队", "Troop");
                    SlotField(p, op == "Duel" ? "ChallengedSlot" : "TargetSlot", "对方部队", "Troop");
                    break;
                case "Window": TextField(p, "Name", "窗口名"); Toggle(p, "Close", "关闭窗口"); break;
                case "QuitScenario": ScriptText(p); break;
                case "Parallel": JsonField(p, "Ops", "并行指令数组"); break;
            }
            Toggle(stage, "Disabled", "跳过本条");
            TextField(stage, "Comment", "备注", true);
            JsonField(stage, "Params", "高级参数");
            Line("在此条后插入", () =>
            {
                var stages = (JArray)stage.Parent;
                Back();
                AddStage(stages, stages.IndexOf(stage) + 1);
            }, Jade);
        }

        void ScriptText(JObject p)
        {
            TextField(p, "Text", "文字内容", true);
            if (Actors.Count > 0)
                Line("在末尾插入角色名", () => SlotPicker("插入角色名", key =>
                {
                    if (key.Length > 0) Set(p, "Text", Str(p, "Text") + "{:" + key + "}");
                }), Jade);
        }

        void Dialogue(JArray lines)
        {
            Line("＋ 添加一行", () => InputBox("新增文字", "", value => { lines.Add(value); dirty = true; }, true), Jade);
            foreach (var line in lines)
            {
                var obj = line as JObject;
                string text = obj != null ? Str(obj, "Text") : (string)line;
                Line(Short(text), () => Item(lines, line, "编辑文字", () =>
                {
                    if (obj != null) ScriptText(obj);
                    else Field("文字内容", (string)line, () => InputBox("文字内容", (string)line, value =>
                    {
                        ((JValue)line).Value = value;
                        dirty = true;
                    }, true));
                }));
            }
        }

        void Target(JObject p, string key, string title, bool optional = false)
        {
            string current = Str(p, key);
            Field(title, current == "" ? (optional ? "继续下一条" : "选择标记") : current, () =>
            {
                var targets = List(Data, "Stages").OfType<JObject>().Where(x => Str(x, "Op") == "Label")
                    .Select(x => Str(x["Params"] as JObject, "Name")).Where(n => n.Length > 0).ToList();
                if (optional) targets.Insert(0, "");
                if (targets.Count == 0) throw new ArgumentException("请先添加「跳转标记」指令并填写名称");
                Pick(title, targets, target => target == "" ? "继续下一条" : target, s => Set(p, key, s), current);
            }, Jade);
        }

        void Options(JObject p)
        {
            var options = List(p, "Options");
            Line("＋ 添加选项", () =>
            {
                var o = new JObject();
                options.Add(o);
                dirty = true;
                Item(options, o, "选项", () => Draw(o));
            }, Jade);
            Items(options, o => Str(o, "Text", "未填写") + "　→ " + Str(o, "Next", "下一条"), Draw);
            void Draw(JObject o)
            {
                TextField(o, "Text", "选项文字");
                Target(o, "Next", "选择后跳至", true);
            }
        }

        // 交互式脚本预览，只移动本地游标。分支由作者指定结果，不在标题页调用事件执行器。
        void Preview()
        {
            var def = EventEditorValidator.Validate(Data, database);
            var stages = def.Stages;
            var history = new Stack<int>();
            int cursor = 0;
            void Next(string target = null)
            {
                history.Push(cursor);
                cursor = string.IsNullOrEmpty(target) ? cursor + 1 :
                    stages.FindIndex(s => s.Op == EventOpType.Label && s.GetString("Name") == target) + 1;
                page.offset = 0;
            }
            Push("预览 · 仅查看剧情", () =>
            {
                while (cursor < stages.Count && (stages[cursor].Disabled || stages[cursor].Op == EventOpType.Label)) cursor++;
                var s = cursor < stages.Count ? stages[cursor] : null;
                if (s == null || s.Op == EventOpType.End)
                {
                    Hint("演出结束　" + def.ResultInfo?.Title, Gold);
                    if (def.ResultInfo?.Messages != null)
                        foreach (var m in def.ResultInfo.Messages) PreviewText(m.Text);
                    Line("返回编辑", Back, Jade);
                }
                else
                {
                    Hint($"第 {cursor + 1} / {stages.Count} 条　{OpName(s.Op.ToString())}　预览不执行结算", Gold);
                    if (s.Op == EventOpType.Choice)
                    {
                        foreach (JObject option in s.GetArray("Options"))
                            Line((string)option["Text"], () => Next((string)option["Next"]), Jade);
                    }
                    else if (s.Op == EventOpType.Branch)
                    {
                        Hint("选择要查看的分支");
                        Line("条件满足　→ " + s.GetString("Target"), () => Next(s.GetString("Target")), Jade);
                        Line("条件不满足　→ " + s.GetString("Else", "下一条"), () => Next(s.GetString("Else")));
                    }
                    else
                    {
                        if (s.Op == EventOpType.Picture || s.Op == EventOpType.InfoPanel ||
                            s.Op == EventOpType.CloseUp || s.Op == EventOpType.SceneChange)
                            PreviewPicture(s.Params, s.Op == EventOpType.SceneChange);
                        PreviewText(Summary(s.Op.ToString(), s.Params));
                        Line("下一条", () => Next(s.Op == EventOpType.Jump ? s.GetString("Target") : null), Jade);
                    }
                }
                if (history.Count > 0) Line("上一步", () => { cursor = history.Pop(); page.offset = 0; });
            });
        }

        void PreviewText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            foreach (var slot in Actors.OfType<JObject>())
            {
                string key = Str(slot, "Key");
                text = text.Replace("{:" + key + "}", SlotName(key));
            }
            var area = Cell(Row(Mathf.Max(144, 60 + (text.Length / 20 + text.Count(c => c == '\n') + 1) * 42)), 0, 1);
            Paint(area, Slate);
            Label(Fill(area, "Script", 24, 15, 24, 15), text, 27, Bright);
        }
    }
}
