using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Sango.Core.Event
{
    /// <summary>保存和预览共用的静态检查。无需进入剧本，也不执行任何结算。</summary>
    public static class EventEditorValidator
    {
        static void Require(bool ok, string message)
        {
            if (!ok) throw new ArgumentException(message);
        }

        static bool Present(string text) => !string.IsNullOrWhiteSpace(text);

        // 与效果的 GetSlot<T> 参数对应，供选择列表和保存校验共用。
        public static string SlotType(string type, string field)
        {
            if (field == "RecruitorSlot" || field == "KillerSlot" || (field == "Slot" && type == "CityChangeGovernor"))
                return "Person";
            if (field == "SlotA" || field == "SlotB") return "Troop";
            foreach (string name in Enum.GetNames(typeof(EventSlotType)))
            {
                if (field == name + "Slot" || ((field == "Slot" || field == "OtherSlot") && type.StartsWith(name, StringComparison.Ordinal)))
                    return name;
            }
            return null;
        }

        static void CheckEffect(EventDefinition def, string type, JObject p, string at)
        {
            var meta = EventEffectBase.Create(type)?.GetMeta();
            if (meta == null) return;
            bool Has(string field) => Present((string)p?[field]);
            string message = at + "「" + meta.Name + "」";
            foreach (var field in meta.Params)
            {
                if (!field.EndsWith("Slot", StringComparison.Ordinal)) continue;
                if (!Has(field))
                {
                    if (field == "KillerSlot" || field == "RecruitorSlot") continue;
                    if (field == "CitySlot" && (type == "PersonJoinForce" || type == "PersonRecruit" || type == "PersonSetVisible")) continue;
                    if (type == "PersonRecruit" && field == "ForceSlot" && Has("RecruitorSlot")) continue;
                    if (type == "CityChangeBelong" && (field == "CorpsSlot" || (field == "ForceSlot" && Has("CorpsSlot")))) continue;
                    throw new ArgumentException(message + "缺少角色，请选择目标");
                }
                string expected = SlotType(type, field);
                var slot = def.GetSlot((string)p[field]);
                Require(slot != null && (expected == null || slot.Type.ToString() == expected), message + "的角色类型不符");
            }
            if (type == "SetFlag") Require(Has("Flag"), message + "缺少旗标名");
            if (type == "SetVar") Require(Has("Var"), message + "缺少变量名");
            if (type == "CityRename") Require(Has("Text"), message + "缺少新名称");
            if (type == "PersonSwornBrothers")
                Require(p?["Slots"] is JArray actors && actors.Values<string>().Distinct().Count() >= 2 &&
                    actors.Values<string>().All(k => def.GetSlot(k)?.Type == EventSlotType.Person), message + "至少需要两名不同武将");
        }

        public static EventDefinition Validate(JObject data, EventDatabase database)
        {
            var def = data.ToObject<EventDefinition>();
            Require(def.Id > 0 && Present(def.Name), "请在「基础」填写事件名称");
            var t = def.Trigger;
            Require(t != null && Enum.IsDefined(typeof(EventTriggerKind), t.Kind), "请选择有效的触发时机");
            Require(t.Chance >= 0 && t.Chance <= 100, "触发概率应为 0 到 100");
            Require(t.EarliestYear >= 0 && t.LatestYear >= 0 && (t.LatestYear == 0 || t.LatestYear >= t.EarliestYear),
                "请检查最早和最晚触发年份");
            Require(t.DelayTurns >= 0 && t.CooldownTurns >= 0 && t.MaxFireCount >= 0, "回合数和次数不能为负数");
            if (t.Scope == EventTriggerScope.SpecificCity || t.Scope == EventTriggerScope.SpecificForce)
                Require(t.ScopeId > 0, "请填写指定城市或势力的编号");
            var filter = def.ScenarioFilter;
            if (filter?.Mode == "YearRange")
                Require(filter.YearMin >= 0 && (filter.YearMax == 0 || filter.YearMax >= filter.YearMin), "请检查剧本开局年份范围");
            if (filter?.Mode == "ExplicitIds")
                Require(filter.ScenarioIds?.Count > 0, "请选择适用剧本");

            var slots = new HashSet<string>();
            if (def.Slots != null)
            {
                foreach (var s in def.Slots)
                {
                    Require(EventSlotResolver.Validate(s, out string reason), reason);
                    Require(Present(s.Key) && !slots.Contains(s.Key), $"角色代号为空或重复　{s.Key}");
                    if (!(s.Alternatives?.Count > 0))
                    {
                        if (s.Source == EventSlotSource.Fixed)
                            Require(int.TryParse(s.SourceArg, out int id) && id > 0, $"请为「{s.Key}」指定有效编号");
                        if (Present(s.ScopeSlot))
                            Require(slots.Contains(s.ScopeSlot), $"请将「{s.ScopeSlot}」放在「{s.Key}」之前");
                        if (s.Source == EventSlotSource.DerivedOfSlot || s.Source == EventSlotSource.TroopOfPerson)
                            Require(Present(s.SourceArg) && slots.Contains(s.SourceArg.Split('.')[0]), $"请检查「{s.Key}」的来源及顺序");
                        if (s.Source == EventSlotSource.DerivedOfSlot)
                            Require(s.SourceArg.Contains(".") && !s.SourceArg.EndsWith("."), $"请填写「{s.Key}」的派生路径");
                        if ((s.Source >= EventSlotSource.ForceGovernor && s.Source <= EventSlotSource.CityRandomPerson)
                            || s.Source == EventSlotSource.ForceBestTroop)
                            Require(Present(s.ScopeSlot) || (int.TryParse(s.SourceArg, out int owner) && owner > 0), $"请指定「{s.Key}」所属势力或城市");
                    }
                    slots.Add(s.Key);
                }
            }

            void References(JToken obj, string location)
            {
                if (!(obj is JContainer container)) return;
                foreach (var prop in container.Descendants().OfType<JProperty>())
                {
                    if (prop.Name.EndsWith("Slot", StringComparison.Ordinal) || prop.Name == "SlotA" || prop.Name == "SlotB")
                    {
                        string key = (string)prop.Value;
                        Require(!Present(key) || slots.Contains(key), $"{location}引用的角色「{key}」不存在");
                    }
                    if (prop.Name == "Slots" && prop.Value is JArray list)
                        foreach (string key in list.Values<string>())
                            Require(slots.Contains(key), $"{location}引用的角色「{key}」不存在");
                }
            }

            void CheckCondition(JObject node, string location)
            {
                if (node == null) return;
                string type = (string)node["Type"];
                if (type == "and" || type == "or" || type == "not")
                {
                    var children = node["Children"] as JArray;
                    Require(children?.Count > 0, location + "有空条件组");
                    foreach (var child in children)
                    {
                        Require(child is JObject, location + "有无效条件");
                        CheckCondition((JObject)child, location);
                    }
                    return;
                }
                Require(Present(type) && Condition.CreateMap.ContainsKey(type), $"{location}条件类型无效　{type}");
                var p = node["Params"] as JObject ?? node;
                if (type == "EventFired" || type == "EventFiredCountCompare" || type == "EventOutcomeCheck")
                    Require(database.Get(p.Value<int>("EventId")) != null, $"{location}找不到前置事件");
                if (type == "RandomChance")
                    Require(p.Value<int>("Percent") >= 0 && p.Value<int>("Percent") <= 100, "随机概率应为 0 到 100");
                if (type == "DateCheck")
                {
                    int year = p.Value<int>("Year");
                    Require(p.Value<int>("Month") >= 0 && p.Value<int>("Month") <= 12 && p.Value<int>("Day") >= 0 && p.Value<int>("Day") <= 31, "请检查日期条件");
                    if (node == def.Conditions && year != 0) Require(t.MatchYear(year), "日期条件超出触发年份范围");
                }
                if (type == "TimeRange")
                {
                    int from = p.Value<int>("YearMin"), to = p.Value<int>("YearMax");
                    int start = p.Value<int>("MonthMin"), end = p.Value<int>("MonthMax");
                    Require(start <= 12 && end <= 12 && (end <= 0 || start <= end) && (to <= 0 || from <= to), "请检查条件中的时间范围");
                }
                if (p["Min"] != null && p.Value<int?>("Max") >= 0)
                    Require(p.Value<int>("Min") <= p.Value<int>("Max"), "条件下限不能大于上限");
                if (type == "FlagCheck") Require(Present((string)p["Flag"]), location + "缺少旗标名");
            }

            CheckCondition(def.Conditions, "发生条件");
            References(def.Conditions, "发生条件");
            References(data["ResultInfo"], "结果情报");
            Require(def.Stages != null && def.Stages.Any(s => s != null && !s.Disabled &&
                s.Op != EventOpType.Label && s.Op != EventOpType.End), "请在「演出」添加至少一条有效指令");
            var labels = new HashSet<string>();
            foreach (var s in def.Stages)
            {
                Require(s != null && Enum.IsDefined(typeof(EventOpType), s.Op), "存在无效的演出指令");
                if (s.Op != EventOpType.Label) continue;
                string name = s.GetString("Name");
                Require(Present(name) && labels.Add(name), $"跳转标记为空或重复　{name}");
            }
            for (int i = 0; i < def.Stages.Count; i++)
            {
                var s = def.Stages[i];
                if (s.Disabled) continue;
                string at = $"演出第 {i + 1} 条　";
                void Target(string key, bool optional = false)
                {
                    Require((optional && !Present(key)) || labels.Contains(key), $"{at}找不到跳转标记「{key}」");
                }
                References(s.Params, at);
                switch (s.Op)
                {
                    case EventOpType.Talk:
                        Require(def.GetSlot(s.GetString("Slot"))?.Type == EventSlotType.Person, at + "请选择说话武将");
                        if (s.GetArray("Lines") is JArray lines)
                        {
                            Require(lines.Count > 0 && lines.All(x => Present(x is JObject line ? (string)line["Text"] : (string)x)), at + "请填写台词");
                            break;
                        }
                        goto case EventOpType.TalkWindow;
                    case EventOpType.TalkWindow:
                    case EventOpType.Message:
                        Require(Present(s.GetString("Text")), at + "请填写内容");
                        break;
                    case EventOpType.Choice:
                        var options = s.GetArray("Options");
                        Require(options?.Count > 0, at + "请添加选项");
                        foreach (var option in options)
                        {
                            Require(option is JObject && Present((string)option["Text"]), at + "请填写选项文字");
                            Target((string)option["Next"], true);
                        }
                        break;
                    case EventOpType.Jump: Target(s.GetString("Target")); break;
                    case EventOpType.Branch:
                        Require(s.GetObject("Conditions") != null, at + "请添加分支条件");
                        CheckCondition(s.GetObject("Conditions"), at);
                        Target(s.GetString("Target"));
                        Target(s.GetString("Else"), true);
                        break;
                    case EventOpType.Effect:
                        var effects = s.GetArray("Effects");
                        Require(effects?.Count > 0, at + "请添加效果");
                        foreach (JObject effect in effects)
                        {
                            string type = (string)effect["Type"];
                            Require(Present(type) && EventEffectBase.CreateMap.ContainsKey(type), at + "效果类型无效");
                            CheckCondition(effect["Condition"] as JObject, at);
                            CheckEffect(def, type, effect["Params"] as JObject, at);
                        }
                        break;
                    case EventOpType.CallEvent:
                    case EventOpType.Schedule:
                        Require(database.Get(s.GetInt("EventId")) != null, at + "目标事件不存在");
                        break;
                    case EventOpType.SetFlag: Require(Present(s.GetString("Flag")), at + "缺少旗标名"); break;
                    case EventOpType.SetVar: Require(Present(s.GetString("Var")), at + "缺少变量名"); break;
                    case EventOpType.Wait: Require(s.Params?.Value<float>("Seconds") > 0, at + "等待秒数应大于 0"); break;
                }
            }
            return def;
        }
    }
}
