using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Sango.Core;
using Sango.Core.Event;

namespace Sango.UI
{
    public sealed partial class UIEventEditor
    {
        // 条件注册表没有参数元数据，常用条件提供中文表单，扩展条件仍能编辑原始参数。
        static readonly Dictionary<string, string> Rules = new Dictionary<string, string>
        {
            ["and"]="全部满足", ["or"]="任一满足", ["not"]="全部不满足",
            ["DateCheck"]="指定日期 Year Month Day", ["TimeRange"]="时间范围 YearMin YearMax MonthMin MonthMax",
            ["EventFired"]="前置事件 EventId Expect", ["FlagCheck"]="旗标状态 Flag Expect",
            ["RandomChance"]="随机概率 Percent", ["FireCountCompare"]="触发次数 Op Value",
            ["EventFiredCountCompare"]="其他事件触发次数 EventId Op Value", ["EventOutcomeCheck"]="事件结局 EventId Outcome",
            ["VarCompare"]="事件变量 Var Op Value", ["ScenarioVarCompare"]="剧本变量 Var Op Value",
            ["ScenarioYearCheck"]="剧本年份 Min Max", ["DifficultyCheck"]="难度 Min Max",
            ["ForceAlive"]="势力存续 Slot", ["PlayerForceCheck"]="玩家势力 Slot",
            ["ForceCityCount"]="势力城市数 Slot Min Max", ["ForcePersonCount"]="势力武将数 Slot Min Max",
            ["ForceHasCity"]="拥有城市 Slot CitySlot Expect", ["ForceHasPerson"]="拥有武将 Slot PersonSlot Expect",
            ["ForceGovernorIs"]="指定君主 Slot PersonSlot", ["ForceCounsellorIs"]="指定军师 Slot PersonSlot",
            ["ForceHasTechnique"]="掌握技巧 Slot TechniqueId Expect", ["ForceTechniquePoint"]="技巧点 Slot Op Value",
            ["ForceHegemonyPoint"]="霸业点 Slot Op Value", ["ForceFightPower"]="势力战力 Slot Op Value",
            ["ForceTitle"]="势力爵位 Slot TitleId Expect", ["ForceRelation"]="势力关系 Slot OtherSlot Relation",
            ["ForceProtectingEmperor"]="拥护天子 Slot Expect", ["EmperorAlive"]="汉室尚存 Expect",
            ["PersonStateCheck"]="武将状态 Slot State", ["PersonBelongCheck"]="武将归属 Slot Belong ForceSlot CitySlot Name",
            ["PersonInForce"]="武将属于势力 Slot ForceSlot Expect", ["PersonIsGovernorOf"]="武将为君主 Slot ForceSlot",
            ["PersonVisible"]="武将可见 Slot Expect", ["EventPersonLoyalty"]="武将忠诚 Slot Min Max",
            ["PersonHasFeature"]="武将特技 Slot FeatureId Expect", ["PersonAbility"]="兵种适性 Slot Kind Min Max",
            ["PersonOfficial"]="武将官职 Slot OfficialId Expect", ["PersonIsPrisoner"]="武将被俘 Slot Expect",
            ["PersonIsInTroop"]="正在出征 Slot Expect", ["PersonIsFree"]="武将空闲 Slot Expect",
            ["PersonRelation"]="武将关系 Slot OtherSlot Relation", ["PersonHasBrother"]="已有义兄弟 Slot Expect",
            ["PersonAge"]="武将年龄 Slot Min Max", ["PersonGender"]="武将性别 Slot Female",
            ["PersonIdeal"]="武将理想 Slot Ideal", ["PersonInjury"]="武将伤病 Slot Min Max",
            ["CityHasWildPerson"]="城中有在野武将 CitySlot PersonSlot", ["CityBelongForce"]="城市归属 CitySlot ForceSlot Expect",
            ["CityProvince"]="所在州 Slot ProvinceId", ["CityPrisonerCount"]="城中俘虏 Slot Min Max",
            ["CityGovernorIs"]="指定太守 Slot PersonSlot", ["CityNeighborBelongForce"]="邻城归属 Slot ForceSlot Expect",
            ["CityIsFrontline"]="前线城市 Slot Expect", ["CityHasBuilding"]="城市有建筑 Slot Expect",
            ["CityTroopsRatio"]="兵力占比 Slot MinPercent MaxPercent",
            ["TroopExists"]="部队存在 Slot", ["TroopDistanceCheck"]="部队间距 SlotA SlotB MinDistance MaxDistance",
            ["TroopType"]="部队兵种 Slot TypeId Water", ["TroopSkill"]="部队战法 Slot SkillId Expect",
            ["TroopEnergy"]="部队气力 Slot Min Max", ["TroopMoraleRatio"]="士气占比 Slot MinPercent MaxPercent",
            ["TroopIsInWater"]="部队在水上 Slot Expect"
        };

        static string RuleName(string type) => Rules.TryGetValue(type, out var info) ? info.Split(' ')[0] : type;
        static bool IsGroup(string type) => type == "and" || type == "or" || type == "not";

        JObject InitialParams(string type, IEnumerable<string> fields)
        {
            var p = new JObject();
            foreach (var key in fields)
            {
                string slotType = EventEditorValidator.SlotType(type, key);
                if (slotType == null || key == "OtherSlot" || key == "KillerSlot" || key == "RecruitorSlot") continue;
                var available = Actors.OfType<JObject>().Where(s => Str(s, "Type", "Person") == slotType).Take(2).ToList();
                if (available.Count == 1) p[key] = Str(available[0], "Key");
            }
            return p;
        }

        void Conditions(JObject owner, string key)
        {
            var root = owner[key] as JObject;
            if (root == null) Hint("未设置条件。满足触发设置后即可发生。");
            else if (IsGroup(Str(root, "Type"))) Group(root);
            else
            {
                Field("发生条件", RuleName(Str(root, "Type")), () => Push("编辑条件", () => Rule(root)));
            }
            if (root == null || !IsGroup(Str(root, "Type")))
            {
                Line("＋ 添加条件", () =>
                {
                    var group = new JObject { ["Type"] = "and", ["Children"] = new JArray() };
                    if (root != null) ((JArray)group["Children"]).Add(root.DeepClone());
                    AddRule(group, () => owner[key] = group);
                }, Jade);
            }
            if (root != null) Line("清空条件", () => Dialog("移除此处的全部条件？", () => { owner.Remove(key); dirty = true; }, "清空", true), Red);
        }

        void Group(JObject group)
        {
            Select(group, "Type", "组合方式", "and=全部满足 or=任一满足 not=全部不满足");
            Line("＋ 添加条件", () => AddRule(group), Jade);
            Items(List(group, "Children"), node =>
            {
                string type = Str(node, "Type");
                return RuleName(type) + "　" + (IsGroup(type) ? $"{(node["Children"] as JArray)?.Count} 项" : SlotName(Str(node["Params"] as JObject, "Slot")));
            }, Rule);
        }

        void AddRule(JObject group, Action attach = null)
        {
            var keys = Rules.Keys.Where(k => IsGroup(k) || Condition.CreateMap.ContainsKey(k))
                .Concat(Condition.CreateMap.Keys.Where(k => !Rules.ContainsKey(k)).OrderBy(k => k));
            Pick("添加条件或子组", keys, RuleName, type =>
            {
                attach?.Invoke();
                var children = List(group, "Children");
                var node = new JObject { ["Type"] = type };
                if (!IsGroup(type) && Rules.TryGetValue(type, out string schema))
                    node["Params"] = InitialParams(type, schema.Split(' ').Skip(1));
                children.Add(node);
                dirty = true;
                Item(children, node, RuleName(type), () => Rule(node));
            });
        }

        void Rule(JObject node)
        {
            string type = Str(node, "Type");
            if (IsGroup(type)) { Group(node); return; }
            if (Rules.TryGetValue(type, out string schema))
            {
                // 兼容老文件中与 Type 同级的参数。
                var fields = schema.Split(' ').Skip(1).ToList();
                var p = node["Params"] == null && fields.Any(k => node[k] != null) ? node : Obj(node, "Params");
                foreach (var key in fields) Parameter(p, key, type, false);
            }
            JsonField(node, "Params", "高级参数");
        }

        static string EffectName(string type) => EventEffectBase.Create(type)?.DisplayName ?? type;
        void Effects(JObject p)
        {
            var list = List(p, "Effects");
            Line("＋ 添加效果", () => Pick("选择效果", EventEffectBase.CreateMap.Keys, EffectName, type =>
            {
                var fields = EventEffectBase.Create(type)?.GetMeta()?.Params ?? Array.Empty<string>();
                var node = new JObject { ["Type"] = type, ["Params"] = InitialParams(type, fields) };
                list.Add(node);
                dirty = true;
                Item(list, node, EffectName(type), () => Effect(node));
            }), Jade);
            Items(list, x => EffectName(Str(x, "Type")), Effect);
        }

        void Effect(JObject node)
        {
            string type = Str(node, "Type");
            var meta = EventEffectBase.Create(type)?.GetMeta();
            if (meta != null)
            {
                Hint(meta.Description, Gold);
                var p = Obj(node, "Params");
                foreach (string key in meta.Params) Parameter(p, key, type, true);
            }
            Field("生效条件", node["Condition"] is JObject ? "已设置" : "不限", () => Push("生效条件", () => Conditions(node, "Condition")));
            JsonField(node, "Params", "高级参数");
        }

        static readonly Dictionary<string, string> ParamNames = new Dictionary<string, string>
        {
            ["Slot"]="作用对象", ["PersonSlot"]="武将", ["CitySlot"]="城市", ["ForceSlot"]="势力", ["TroopSlot"]="部队",
            ["OtherSlot"]="另一对象", ["CorpsSlot"]="军团", ["KillerSlot"]="执行者", ["SlotA"]="部队一", ["SlotB"]="部队二",
            ["Year"]="年 · 0 不限", ["Month"]="月 · 0 不限", ["Day"]="日 · 0 不限", ["YearMin"]="起始年", ["YearMax"]="结束年",
            ["MonthMin"]="起始月", ["MonthMax"]="结束月", ["Min"]="下限", ["Max"]="上限", ["MinPercent"]="比例下限", ["MaxPercent"]="比例上限",
            ["MinDistance"]="最小距离", ["MaxDistance"]="最大距离", ["TechniqueId"]="技巧编号", ["TitleId"]="爵位编号",
            ["FeatureId"]="特技编号", ["SkillId"]="战法编号", ["OfficialId"]="官职编号", ["ProvinceId"]="州编号", ["TypeId"]="兵种编号",
            ["Var"]="变量名", ["Flag"]="旗标名", ["Outcome"]="结局", ["Name"]="名称", ["Cause"]="原因", ["ResultVar"]="结果变量",
            ["RecruitorSlot"]="登用者", ["Text"]="新名称", ["Nation"]="国号编号", ["Title"]="爵位编号", ["Ideal"]="理想编号",
            ["LandTroopTypeId"]="陆上兵种编号", ["WaterTroopTypeId"]="水上兵种编号",
            ["Duration"]="持续回合", ["Troops"]="兵力", ["X"]="横坐标", ["Y"]="纵坐标", ["Loyalty"]="忠诚", ["LevelId"]="等级编号"
        };

        void Parameter(JObject p, string key, string type, bool effect)
        {
            string title = ParamNames.TryGetValue(key, out var label) ? label : key;
            if (key.EndsWith("Slot", StringComparison.Ordinal) || key == "SlotA" || key == "SlotB")
            {
                string slotType = EventEditorValidator.SlotType(type, key);
                SlotField(p, key, title, slotType);
                return;
            }
            switch (key)
            {
                case "EventId": EventField(p); break;
                case "Expect": Toggle(p, key, "要求成立", true); break;
                case "Female": Toggle(p, key, "女性"); break;
                case "Water": Toggle(p, key, "水上兵种"); break;
                case "Percent": Number(p, key, "概率（%）", 100, 0, 100); break;
                case "Month": Number(p, key, title, 0, 0, 12); break;
                case "Day": Number(p, key, title, 0, 0, 31); break;
                case "MonthMin": case "MonthMax": Number(p, key, title, -1, -1, 12); break;
                case "State": Select(p, key, "武将状态", "Alive=存活 Dead=死亡 Prisoner=被俘 Wild=在野 Normal=正常 Invisible=未发现 Unappear=未登场"); break;
                case "Belong": Select(p, key, "归属", "InForce=有势力 InCity=有归属城 Free=在野 Any=不限 Present=实际在城"); break;
                case "Relation": Select(p, key, "关系", type == "ForceRelation" ? "enemy=敌对 ally=同盟 same=同一势力"
                    : "brother=兄弟 spouse=夫妻 father=父子 mother=母子 like=亲爱 hate=厌恶"); break;
                case "Kind": Select(p, key, "属性", type == "PersonAddAttribute" ? "command=统率 strength=武力 intelligence=智力 politics=政治 glamour=魅力"
                    : "spear=枪兵 halberd=戟兵 crossbow=弩兵 ride=骑兵 water=水军 machine=兵器"); break;
                case "Type": Select(p, key, "盟约类型", "Alliance=同盟 Truce=停战 Trade=通商"); break;
                case "Scope": Select(p, key, "作用范围", "Global=全局 Event=当前事件"); break;
                case "Op":
                    if (effect) Select(p, key, "操作", "Set=赋值 Add=增加 Sub=减少");
                    else Field("比较方式", Str(p, key, type.StartsWith("Force") || type == "EventFiredCountCompare" ? ">=" : "=="),
                        () => Pick("比较方式", new[] { "==", "!=", ">", ">=", "<", "<=" }, s => s, s => Set(p, key, s)));
                    break;
                case "Value":
                    if (type == "SetFlag") Toggle(p, key, "旗标值", true);
                    else
                    {
                        if (p[key] is JObject || p[key]?.Type == JTokenType.String)
                        {
                            JsonField(p, key, "数值表达式");
                            Line("改用固定数值", () => Set(p, key, 0), Jade);
                        }
                        else Number(p, key, "数值", type == "FireCountCompare" ? 1 : 0, int.MinValue);
                        if (effect)
                            Line("使用成长配置", () => Pick("成长配置", Enum.GetNames(typeof(GainPlace)), s => s,
                                s => Set(p, key, new JObject { ["GainPlace"] = s })), Jade);
                    }
                    break;
                case "Slots":
                    var roles = List(p, key);
                    Line("＋ 选择结义武将", () => SlotPicker("选择武将", k =>
                    {
                        if (k != "" && !roles.Values<string>().Contains(k)) { roles.Add(k); dirty = true; }
                    }, "Person"), Jade);
                    foreach (var role in roles) Line(SlotName((string)role) + "　移除", () => { role.Remove(); dirty = true; });
                    break;
                case "Var": case "Flag": case "ResultVar": case "Cause": case "Name": case "Outcome": case "Text":
                    TextField(p, key, title); break;
                default:
                    bool range = key.StartsWith("Min") || key.StartsWith("Max") || key.EndsWith("Min") || key.EndsWith("Max");
                    if (p[key] is JContainer || p[key]?.Type == JTokenType.String) JsonField(p, key, title);
                    else if (p[key]?.Type == JTokenType.Boolean) Toggle(p, key, title);
                    else Number(p, key, title, range ? -1 : 0, range ? -1 : 0);
                    break;
            }
        }

        void EventField(JObject p)
        {
            int id = p.Value<int>("EventId");
            Field("关联事件", database.Get(id)?.Name ?? "未选择", () =>
                Pick("关联事件", database.allEvents.Select(d => d.Id.ToString()),
                    k => k + "　" + database.Get(int.Parse(k)).Name, k => Set(p, "EventId", int.Parse(k)), id.ToString()));
        }
    }
}
