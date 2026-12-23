using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Sango.Core;
using Sango.Core.Event;
using UnityEngine;

namespace Sango.UI
{
    public sealed partial class UIEventEditor
    {
        static readonly string[] TriggerNames = (
            "剧本开局 回合开始 回合结束 势力回合开始 月初 季初 年初 部队进入地格 部队离开地格 城池陷落 " +
            "武将登场 武将加入势力 武将被俘 处决武将 武将逃脱 势力灭亡 部队出征 部队覆灭 建筑竣工 结盟 " +
            "宣战 赠礼 停战 联姻 单挑结束 舌战结束 工作完成 日期判定 手动调用 探索结算 " +
            "天下统一 势力回合结束 玩家结束回合 城市回合开始 城市月初 城市季初 部队回合开始 部队行动结束 移除部队 部队易主 " +
            "创建军团 解散军团 研发完成 更换军师 建筑升级 武将升级 武将受伤 武将获释 武将移动 武将升官 " +
            "发现敌军 起火 城市工作结果 反制结果 获得金钱 收获粮草 单挑开始 单挑挑战 舌战开始 舌战挑战 " +
            "战法结束 破盟 请求结盟 请求停战 请求技巧 请求援军 交易 赎回俘虏").Split(' ');

        static string TriggerName(EventTriggerKind kind) => (uint)kind < TriggerNames.Length ? TriggerNames[(int)kind] : kind.ToString();

        void Basics()
        {
            if (document.Custom || document.Override)
            {
                var row = Row(78);
                Label(Cell(row, .02f, .65f), $"#{document.Id}　{document.Source}　" + (document.Override ? "原文件保留" : "保存更新当前事件"), 22, Gold);
                Button(Cell(row, .66f, 1), "复制为新事件", () =>
                {
                    void Copy() => Edit(document.Copy(EventEditorDocument.NextId(database)));
                    if (dirty) Dialog("把当前修改带入副本？原事件将保持不变。", Copy, "创建副本");
                    else Copy();
                }, Deep, Jade);
            }
            else Hint($"#{document.Id}　{document.Source}　常规剧情需在剧本参数中启用剧本事件", Gold);
            TextField(Data, "Name", "事件名称");
            TextField(Data, "Description", "事件说明", true);
            Toggle(Data, "Enabled", "启用事件", true);
            Select(Data, "Category", "分类", "Common=通用 History=历史 Person=武将 Troop=部队 Diplomacy=外交 Tutorial=教学 Mod=模组");
            Number(Data, "Priority", "优先级 · 越大越早", 0, int.MinValue);
            Select(Data, "Level", "事件等级", "Normal=普通 Critical=重要 Ambient=背景 Silent=静默");
            Select(Data, "Mode", "历史模式", "Semihistorical=半史实 Historical=史实 Flexible=自由");
            Toggle(Data, "Interrupt", "允许打断", true);
            Toggle(Data, "AlwaysEnabled", "忽略剧本总开关");
            Toggle(Data, "DebugLog", "调试日志");
            JsonField(Data, "Variables", "初始变量");
            JsonField(Data, "Chain", "事件链");
            if (document.Custom)
                Line("删除自建事件", () => Dialog($"删除「{Str(Data, "Name")}」的自建版本？如有同编号的内置事件，将恢复内置版。",
                    () => Commit(true), "确认删除", true), Red);
        }

        void Trigger()
        {
            var t = Obj(Data, "Trigger");
            if (!Enum.TryParse(Str(t, "Kind"), out EventTriggerKind kind)) kind = EventTriggerKind.TurnStart;
            Field("触发时机", TriggerName(kind), () => Pick("触发时机", Enum.GetNames(typeof(EventTriggerKind)),
                k => TriggerName((EventTriggerKind)Enum.Parse(typeof(EventTriggerKind), k)), k =>
                {
                    Set(t, "Kind", k);
                    if (k != "JobSettled") t.Remove("JobResults");
                    if (k != "JobFinished" && k != "JobSettled") t.Remove("JobTypes");
                }, kind.ToString()), Jade);
            if (kind == EventTriggerKind.ManualCall) Hint("手动调用的事件需由其他事件或游戏流程触发。");
            if (kind == EventTriggerKind.JobSettled)
            {
                var choices = new Dictionary<string, string> { [""] = "不限", ["0"] = "发现人才", ["-2"] = "发现宝物", ["-1"] = "一无所获" };
                var results = t["JobResults"] as JArray;
                string code = results?.Count > 0 ? string.Join(",", results.Values<int>()) : "";
                Field("探索结果", choices.TryGetValue(code, out string text) ? text : code, () => Pick("探索结果", choices.Keys,
                    k => choices[k], k =>
                    {
                        if (k == "") dirty |= t.Remove("JobResults");
                        else Set(t, "JobResults", new JArray(int.Parse(k)));
                    }, code));
                JsonField(t, "JobResults", "高级结果码");
            }
            if (kind == EventTriggerKind.JobFinished || kind == EventTriggerKind.JobSettled) JsonField(t, "JobTypes", "工作类型");
            Select(t, "Scope", "检查对象", "AnyForce=不限 PlayerForce=玩家势力 SpecificForce=指定势力 SpecificCity=指定城市");
            if (Str(t, "Scope").StartsWith("Specific")) Number(t, "ScopeId", "对象编号", 0, 1);
            Number(t, "Chance", "触发概率（%）", 100, 0, 100);
            Toggle(t, "Once", "只触发一次", true);
            if (t.Value<bool?>("Once") == false)
            {
                Number(t, "MaxFireCount", "次数上限 · 0 不限");
                Number(t, "CooldownTurns", "冷却回合");
            }
            Number(t, "DelayTurns", "延迟回合");
            Hint("游戏中可触发的年份，填 0 表示不限。");
            Number(t, "EarliestYear", "最早年份");
            Number(t, "LatestYear", "最晚年份");
            var filter = Obj(Data, "ScenarioFilter");
            Select(filter, "Mode", "适用剧本", "Any=全部剧本 YearRange=按开局年份 ExplicitIds=按剧本编号");
            if (Str(filter, "Mode") == "YearRange")
            {
                Number(filter, "YearMin", "开局年份下限");
                Number(filter, "YearMax", "开局年份上限");
            }
            if (Str(filter, "Mode") == "ExplicitIds") JsonField(filter, "ScenarioIds", "剧本编号列表");
        }

        void Item(JArray items, JToken item, string title, Action draw, bool copy = true)
        {
            Push(title, () =>
            {
                int i = items.IndexOf(item);
                var row = Row(76);
                void Move(int to)
                {
                    item.Remove();
                    items.Insert(to, item);
                    dirty = true;
                }
                if (i > 0) Button(Cell(row, 0, .2f), "上移", () => Move(i - 1));
                Label(Cell(row, .2f, .4f), $"{i + 1} / {items.Count}", 22, Gold, TextAnchor.MiddleCenter);
                if (i + 1 < items.Count) Button(Cell(row, .4f, .6f), "下移", () => Move(i + 1));
                if (copy) Button(Cell(row, .6f, .8f), "复制", () =>
                {
                    items.Insert(i + 1, item.DeepClone());
                    dirty = true;
                    Back();
                });
                Button(Cell(row, .8f, 1), "删除", () => Dialog("删除这一项？", () =>
                {
                    item.Remove();
                    dirty = true;
                    Back();
                }, "删除", true), Slate, Red);
                draw();
                Line("完成", Back, Jade);
            });
        }

        void Items(JArray items, Func<JObject, string> title, Action<JObject> draw, bool copy = true)
        {
            int i = 0;
            foreach (var item in items.OfType<JObject>())
            {
                var name = title(item);
                var card = Cell(Row(), 0, 1);
                Button(card, "", () => Item(items, item, Short(name, 16), () => draw(item), copy));
                Label(Cell(card, .01f, .095f), (++i).ToString("00"), 22, Gold, TextAnchor.MiddleCenter);
                Label(Cell(card, .11f, .93f), Short(name, 40), 24, Bright);
                Label(Cell(card, .94f, .99f), "›", 32, Jade, TextAnchor.MiddleCenter);
            }
        }

        static readonly Dictionary<string, string> Sources = new Dictionary<string, string>
        {
            ["Fixed"] = "固定编号", ["PlayerForce"] = "玩家势力", ["PlayerMainCity"] = "玩家主城",
            ["ForceGovernor"] = "势力君主", ["ForceCounsellor"] = "势力军师", ["ForceBestPerson"] = "势力最强武将",
            ["ForceRandomPerson"] = "势力随机武将", ["CityGovernor"] = "城市太守", ["CityRandomPerson"] = "城市随机武将",
            ["ForceBestTroop"] = "势力最强部队", ["TroopOfPerson"] = "武将所属部队", ["DerivedOfSlot"] = "由角色派生",
            ["EventEntity"] = "触发对象一", ["EventEntity2"] = "触发对象二", ["EventEntity3"] = "触发对象三",
            ["EventEntity4"] = "触发对象四", ["EventCell"] = "触发地格"
        };

        static readonly Dictionary<string, string> SlotTypes = new Dictionary<string, string>
        {
            ["Person"] = "武将", ["Force"] = "势力", ["City"] = "城市", ["Troop"] = "部队",
            ["Corps"] = "军团", ["Building"] = "建筑", ["Skill"] = "战法", ["Cell"] = "地格"
        };

        static IEnumerable<string> AvailableSources(string type)
        {
            if (type == "Cell") return new[] { "EventCell", "DerivedOfSlot" };
            var sources = new List<string>();
            if (type != "Troop" && type != "Skill") sources.Add("Fixed");
            if (type == "Person") sources.AddRange(new[] { "ForceGovernor", "ForceCounsellor", "ForceBestPerson", "ForceRandomPerson", "CityGovernor", "CityRandomPerson" });
            if (type == "City") sources.Add("PlayerMainCity");
            if (type == "Force") sources.Add("PlayerForce");
            if (type == "Troop") sources.AddRange(new[] { "ForceBestTroop", "TroopOfPerson" });
            sources.AddRange(new[] { "EventEntity", "EventEntity2", "EventEntity3", "EventEntity4", "DerivedOfSlot" });
            return sources;
        }

        JArray Actors => List(Data, "Slots");

        string SlotName(string key)
        {
            var slot = Actors.OfType<JObject>().FirstOrDefault(s => Str(s, "Key") == key);
            return Str(slot, "Label", key);
        }

        void SlotPicker(string title, Action<string> choose, string type = null, string current = null, JObject before = null)
        {
            var keys = Actors.OfType<JObject>().TakeWhile(x => x != before)
                .Where(x => type == null || Str(x, "Type", "Person") == type).Select(x => Str(x, "Key"))
                .Where(k => k.Length > 0).ToList();
            if (keys.Count == 0 && before == null)
            {
                Dialog("没有可选的" + (type == null ? "角色" : SlotTypes[type]) + "，是否前往添加？", () => Push("角色", Slots), "添加角色");
                return;
            }
            keys.Add("");
            Pick(title, keys, k => k.Length == 0 ? "不指定" : SlotName(k) + "　" + k, choose, current);
        }

        void SlotField(JObject obj, string key, string title, string type = null, JObject before = null)
        {
            string current = Str(obj, key);
            Field(title, current == "" ? "未指定" : SlotName(current), () =>
                SlotPicker(title, s => { if (s == "") dirty |= obj.Remove(key); else Set(obj, key, s); }, type, current, before), Jade);
        }

        void Slots()
        {
            Line("＋ 添加角色", () => Pick("选择角色类型", SlotTypes.Keys, k => SlotTypes[k], type =>
            {
                int n = 1;
                while (Actors.Any(a => (string)a["Key"] == type + n)) n++;
                var slot = new JObject { ["Key"] = type + n, ["Type"] = type, ["Source"] =
                    type == "Force" ? "PlayerForce" : type == "City" ? "PlayerMainCity" : AvailableSources(type).First() };
                Actors.Add(slot);
                dirty = true;
                Item(Actors, slot, "添加" + SlotTypes[type], () => Actor(slot), false);
            }), Jade);
            Hint("角色按顺序绑定。依赖其他角色时，请将来源排在前面。");
            Items(Actors, s => $"{SlotTypes[Str(s, "Type", "Person")]}　{Str(s, "Label")}　{Str(s, "Key")}", Actor, false);
        }

        void Actor(JObject slot)
        {
            string type = Str(slot, "Type", "Person");
            string source = Str(slot, "Source", "Fixed");
            TextField(slot, "Label", "显示名称");
            TextField(slot, "Key", "唯一代号");
            Field("来源", Sources.TryGetValue(source, out var name) ? name : source, () =>
                Pick("选择来源", AvailableSources(type), k => Sources[k], s =>
                {
                    if (source == s) return;
                    Set(slot, "Source", s);
                    slot.Remove("SourceArg");
                    slot.Remove("ScopeSlot");
                    if (s.StartsWith("Force") && Actors.TakeWhile(x => x != slot).Any(x => (string)x["Key"] == "ActionForce"))
                        slot["ScopeSlot"] = "ActionForce";
                }, source), Jade);
            if (source == "Fixed" && type == "Person")
            {
                Line("从武将库选择", () =>
                {
                    var library = GameCustomEdit.Instance;
                    if (library.SelfScenarioAddon == null) throw new InvalidOperationException("武将库尚未加载");
                    var people = library.AllPersonLibs.Where(x => x != null).GroupBy(x => x.Id).ToDictionary(g => g.Key.ToString(), g => g.First().Name);
                    Pick("选择武将", people.Keys, k => $"{people[k]}　#{k}", k =>
                    {
                        Set(slot, "SourceArg", k);
                        Set(slot, "Label", people[k]);
                    }, Str(slot, "SourceArg"));
                }, Jade);
            }
            if (source == "Fixed")
            {
                string title = SlotTypes[type] + "编号";
                Field(title, Str(slot, "SourceArg"), () => InputBox(title, Str(slot, "SourceArg"), value =>
                {
                    if (!int.TryParse(value, out int id) || id <= 0) throw new ArgumentException("请填写正整数编号");
                    Set(slot, "SourceArg", id.ToString());
                }, number: true));
            }
            if (source.StartsWith("Force")) SlotField(slot, "ScopeSlot", "所属势力", "Force", slot);
            if (source.StartsWith("City")) SlotField(slot, "ScopeSlot", "所属城市", "City", slot);
            if (source == "ForceBestPerson")
                Select(slot, "SourceArg", "比较属性", "Intelligence=智力 Strength=武力 Command=统率 Politics=政治 Glamour=魅力");
            if (source == "TroopOfPerson") SlotField(slot, "SourceArg", "所属武将", "Person", slot);
            if (source == "DerivedOfSlot")
            {
                TextField(slot, "SourceArg", "派生路径");
                Hint("示例　Person1.CurrentCity 代表武将 Person1 所在的城市。");
            }
            Toggle(slot, "Optional", "允许缺席");
            if (slot["Alternatives"] is JArray alternatives && alternatives.Count > 0) Hint("已有备选来源，运行时优先使用备选列表。", Gold);
            JsonField(slot, "Filters", "高级筛选");
            JsonField(slot, "Alternatives", "备选来源");
        }

        void Results()
        {
            var result = Obj(Data, "ResultInfo");
            var messages = List(result, "Messages");
            TextField(result, "Title", "情报标题");
            Line("＋ 添加结果情报", () =>
            {
                var m = new JObject();
                messages.Add(m);
                dirty = true;
                Item(messages, m, "结果情报", () => Message(m));
            }, Jade);
            Items(messages, m => Str(m, "Text", "未填写"), Message);
            void Message(JObject m)
            {
                TextField(m, "Text", "情报内容", true);
                SlotField(m, "Slot", "定位对象");
                SlotField(m, "ForceSlot", "可见势力", "Force");
            }
        }
    }
}
