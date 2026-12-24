// 在仓库根目录执行 node Tools/GenerateModLua.mjs。仅生成静态绑定和参考表，运行时不扫描程序集。
import {readFileSync, writeFileSync, readdirSync} from "node:fs"
const root = new URL("../Project/Assets/Sango/Scripts/", import.meta.url)
const read = name => readFileSync(new URL(name, root), "utf8").replaceAll("\r", "")
const write = (name, text) => writeFileSync(new URL(name, root), text.trim() + "\n")
const summary = (source, index) => {
    const lines = source.slice(0, index).trimEnd().split("\n")
    const parts = []
    while (lines.length && lines.at(-1).trimStart().startsWith("///"))
        parts.unshift(lines.pop().trim().slice(3).trim())
    return parts.join(" ").replace(/<[^>]*>/g,"").replaceAll("|","／").replaceAll("**","")
        .trim().split(/。|【| City, | Troop, /)[0].trim()
}

// 对象只传 ID。复合参数在这里显式投影，新增参数类型必须先定义 Lua 表示。
const forms = {
    int: ["整数","$"], bool: ["布尔","$"], float: ["浮点","$"], string: ["字符串","$"],
    "OverrideData<int>": ["可改整数","$"], "OverrideData<bool>": ["可改布尔","$"],
    "Mod.Mod": ["模组 ID","$?.Id"], VersionInfo: ["版本号","$?.Version"],
    "Window.WindowInterface": ["窗口有效","$?.HasValid() ?? false"],
    IContextMenuData: ["菜单可用","$"], ITroopInteractiveDialogData: ["对话有效","$?.IsValid ?? false"],
    IVariablesSetting: ["设置可用","$ != null"], "List<ObjectSortTitle>": ["列数","$?.Count ?? 0"],
    "System.Action": ["回调存在","$ != null"], AttackBackInfo: ["反击系数","$.Factor"],
    "Duel.Duel": ["胜方队号","$?.WinnerTeam"], "Debate.Debate": ["胜方编号","$?.CurrentWinner"],
    Cell: ["格坐标串","Coordinates($)"],
    Vector3: ["三维坐标串","Coordinates($)"],
    "SangoObjectList<Person>": ["武将 ID 串","People($)"], "Person[]": ["武将 ID 串","People($)"],
    SkillInstance: ["Skill ID","$?.skillId ?? 0"]
}
for (const type of "City Scenario Person Force Corps Troop Gate Port Fire Building BuildingBase SangoObject Technique ItemType Official JobType".split(" "))
    forms[type] = [type+" ID", "$?.Id ?? 0"]

const notes = {
    OnGetAttributeNameWithColor: "按等级扩展带颜色的属性名称",
    OnClick: "点击的格子、位置、是否在 UI 上",
    OnRClick: "点击的格子、位置、是否在 UI 上、右键按下时的格子",
    OnCancel: "取消操作时的格子、位置、是否在 UI 上",
    OnGameSave: "剧本、存档槽序号、是否自动保存",
    OnTroopInteractiveContextDialogShow: "部队交互对话框显示时，首参表示对话框有效",
    OnScenarioVariablesSetting: "剧本参数设置，可用 mod.data 访问已载入剧本的 rules",
    OnGameSettingApply: "应用游戏设置", OnGameSettingCancel: "取消游戏设置",
    OnPlayerEndTurn: "玩家结束回合", OnForceAIStart: "势力 AI 开始", OnForceAIEnd: "势力 AI 结束",
    OnForceGainTechniquePoint: "势力及技巧点增量", OnForceGainHegemonyPoint: "势力及霸业点增量",
    OnForceResearchComplete: "势力研究完成", OnCorpsCreate: "新建军团", OnCorpsDelete: "删除军团",
    OnCityAIStart: "城市 AI 开始", OnCityAIEnd: "城市 AI 结束", OnCityTurnStart: "城市回合开始",
    OnCityTurnEnd: "城市回合结束", OnCityMonthStart: "城市月初", OnCitySeasonStart: "城市季初",
    OnTroopAIPrepare: "部队 AI 准备", OnTroopAIEnd: "部队 AI 结束",
    OnTroopLeaveCell: "部队、原格、目标格", OnTroopEnterCell: "部队、目标格、原格",
    OnTroopTurnStart: "部队回合开始", OnTroopTurnEnd: "部队回合结束",
    OnBuildingTurnStart: "建筑回合开始", OnBuildingTurnEnd: "建筑回合结束",
    OnTroopClear: "清理部队", OnTroopCalculateAttribute: "计算部队属性", OnTroopAfterCalculateAttribute: "部队属性计算后",
    OnCityChangeForce: "城市、原势力、新势力", OnTroopChangeForce: "部队、原势力、新势力",
    OnPersonChangeBelongCity: "武将、原城市、新城市",
    OnCityCalculateGoldHarvest: "计算资金收入", OnCityCalculateGoldHarvestAfter: "资金收入计算后",
    OnCityCalculateFoodHarvest: "计算粮食收入", OnCityCalculateFoodHarvestAfter: "粮食收入计算后",
    OnCityCalculateFoodCost: "计算城市粮耗", DialogClose: "对话关闭", DialogShow: "武将、文本、两个原生回调是否存在",
    OnGamePause: "暂停游戏", OnGameResume: "恢复游戏", OnGameShutdown: "游戏退出前"
}
function describe(source, index, name) {
    if (name.endsWith("ContextMenuShow")) return "菜单构建期间可用 mod.menu 添加自建窗口入口"
    return notes[name] || summary(source, index)
}

let cases = [], events = []
for (const file of ["Game/GameEvent.cs","Framework/Event/EventBase.cs"]) {
    const source = read(file).replace(/\/\*[\s\S]*?\*\//g,"")
    for (const m of source.matchAll(/^[ \t]*public static EventDelegateReturn<string, int> (\w+);/gm)) {
        const name = m[1]
        cases.push("                case nameof(GameEvent."+name+"):\n"+
            "                    toggle = add => { if (add) GameEvent."+name+" += Query; else GameEvent."+name+" -= Query; };\n"+
            "                    break;")
        events.push("| "+name+" | 等级，返回字符串 | "+describe(source,m.index,name)+" |")
    }
    for (const m of source.matchAll(/^[ \t]*public static EventDelegate(?:<(.+)>)?\s+(\w+);/gm)) {
        const types = m[1]?.split(/,\s*/) ?? [], name = m[2]
        const args = types.map((t,i)=>t+" "+ "abcdef"[i]).join(", ")
        let labels, values
        if (types[0] === "CityWorkContext") {
            labels = ["City ID","工作 ID","武将 ID 串","原值","预览","可改速度百分比"]
            values = ["a.city?.Id ?? 0","a.jobId","People(a.persons)","a.baseValue","a.isPreview","a"]
        } else if (types[0] === "CombatContext") {
            labels = ["施放 Troop ID","目标 Troop ID","Skill ID","原伤害","结算伤害","单挑"]
            values = ["a.caster?.Id ?? 0","a.targetTroop?.Id ?? 0","a.skill?.skillId ?? 0","a.damageBefore","a.damageAfter","a.isDuel"]
        } else {
            for (const type of types) if (!forms[type]) throw new Error(name+" 未知参数 "+type)
            labels = types.map(t=>forms[t][0])
            values = types.map((t,i)=>forms[t][1].replaceAll("$","abcdef"[i]))
        }
        if (types.length > 6 || values.length > 6) throw new Error(name)
        const condition = types[0]?.endsWith("Context") ? "Ready && a != null" : "Ready"
        cases.push("                case nameof(GameEvent."+name+"):\n                {\n"+
            "                    void Forward("+args+") { if ("+condition+") Send("+[values.length,...values].join(", ")+"); }\n"+
            "                    toggle = add => { if (add) GameEvent."+name+" += Forward; else GameEvent."+name+" -= Forward; };\n"+
            "                    break;\n                }")
        if (name === "OnCityResearchCost") labels.splice(3, 3, "可改资金", "可改技巧点", "可改回合数")
        if (/^OnCityCalculateMax(Gold|Food|ItemStoreSize|Troops|Durability)$/.test(name)) labels[1] = "可改上限加成（整数）"
        if (name === "OnCityCalculateMaxMorale") labels[1] = "可改士气上限（整数）"
        if (/^OnCity(CheckJobCost|Job)/.test(name) && types[1] === "int") labels[1] = "工作 ID"
        events.push("| "+name+" | "+(labels.join("，")||"无")+" | "+describe(source,m.index,name)+" |")
    }
}
write("Game/Lua/ModGameSignal.Generated.cs",`// <auto-generated>Tools/GenerateModLua.mjs</auto-generated>
using Sango.Core.Tools;
using System.Collections.Generic;
using UnityEngine;

namespace Sango.Core
{
    internal sealed partial class ModGameSignal
    {
        void Bind()
        {
            switch (name)
            {
${cases.join("\n")}
            }
        }
    }
}`)

const variables = read("Game/Scenario/ScenarioVariables.cs")
const props = [], settings = []
for (const m of variables.matchAll(/^[ \t]*\[JsonProperty\] public (int|float|bool|string) (\w+)\s*(?:=\s*([^;\n]+))?;/gm)) {
    const [,type,name,initial] = m
    // 引擎选择器、缓存结构和需要专门切换流程的参数只读。
    const ro = type === "string" || /^(ApplyEdit|maxNameLength|maxActiveFeatureCount|maxCustomTroopTeamCount|difficulty|fog|hantuPopulation|lifeMode|battleDeathMode|duelLifeMode|duelDeathMode|pathfindingSafeCount|BuildingSpace|eventSystemEnabled)|Id$/.test(name)
    if (name === "hantuPopulationEnabled") {
        props.push('            v.Flag("hantuPopulationEnabled", x => x.hantuPopulationEnabled, (x, n) => Current.SetHantuPopulationMode(n));')
        props.push('            v.Int("hantuPopulationGrowthPreset", x => x.hantuPopulationGrowthPreset, (x, n) => Current.SetHantuPopulationGrowthPreset(n), 3, 5);')
        settings.push("| hantuPopulationEnabled | bool | 可写 | false |", "| hantuPopulationGrowthPreset | int | 3 ～ 5 | 4 |")
        continue
    }
    const method = ro ? "Read" : {int:"Int",float:"Real",bool:"Flag"}[type]
    let range = ""
    if (method === "Int") {
        const min = /Divisor|Denominator|Step$|WeightDen$|RandomMax$|BuildMaxTurn|TransportPercent/.test(name) ? 1 :
            /ChangeOn|Penalty|Influence$|Score$|Modifier|Offset|Reduction|Add$|Bonus|Weight$/.test(name) || initial?.startsWith("-") ? -1000000 : 0
        range = ", "+min+", 1000000"
    }
    if (method === "Real" && /^fight_base_troop/.test(name)) range = ", 1"
    props.push('            v.'+method+'("'+name+'", x => x.'+name+(ro?"":", (x, n) => x."+name+" = n"+range)+");")
    settings.push("| "+name+" | "+type+" | "+(ro?"只读":method==="Real" && range?"1 ～ 1000000":range?range.slice(2).replace(", "," ～ "):method==="Real"?"0 ～ 1000000":"可写")+" | "+(initial||"")+" |")
}
write("Game/Lua/ModGameData.Generated.cs",`// <auto-generated>Tools/GenerateModLua.mjs</auto-generated>
namespace Sango.Core
{
    internal static partial class ModGameData
    {
        static void Variables(Kind<ScenarioVariables> v)
        {
${props.join("\n")}
        }
    }
}`)

const effects = []
for (const file of readdirSync(new URL("Game/Event/",root)).filter(f=>/^EventEffects.*\.cs$/.test(f)).sort()) {
    const source = read("Game/Event/"+file)
    const meta = new Map()
    for (const m of source.matchAll(/\[EventEffectMeta\(([\s\S]*?)\)\]\s*public (?:sealed )?class (\w+)/g))
        meta.set(m[2], [...m[1].matchAll(/"([^"]*)"/g)].map(s=>s[1]))
    for (const m of source.matchAll(/^\s*EventEffectBase.Register\("(\w+)",\s*EventEffectBase.CreateHandle<(\w+)>/gm)) {
        const [title,desc,...params] = meta.get(m[2]) ?? []
        if (!title) throw new Error(m[1]+" 缺少效果元数据")
        effects.push("| "+m[1]+" | "+params.join("，")+" | "+title+"。"+desc.replaceAll("|","／")+" |")
    }
}
write("Documentation/LuaReference.md",`# Lua 接口索引

使用方法见 [Lua 模组开发指南](LuaMod.md)。本表由 Tools/GenerateModLua.mjs 从项目源码生成。

## 游戏事件（${events.length}）

按表中顺序传入参数。标注“可改”的参数支持通过返回值修改。复合坐标和 ID 串用 mod.numbers 解析。
备注来自游戏源代码，参数以第二列为准。部分事件只在特定系统启用时触发，订阅不补发过去的事件。

| 事件名 | Lua 参数 | 游戏备注 |
| --- | --- | --- |
${events.join("\n")}

## 剧情效果（${effects.length}）

表中使用游戏编辑器的参数名，大小写敏感。槽位用 mod.ref 或 mod.cell 传入。详见 [调用示例](LuaMod.md)。

| 效果名 | 参数 | 说明 |
| --- | --- | --- |
${effects.join("\n")}

## 剧本参数（${settings.length}）

使用 mod.data.get("rules", 1, 字段名)。末列是源码初值，实际值以当前剧本为准。范围是 Lua 接口的输入限制，调平衡时请结合初值小幅修改。

| 字段 | 类型 | 权限或范围 | 源码初值 |
| --- | --- | --- | --- |
${settings.join("\n")}`)
console.log({events:events.length, effects:effects.length, settings:settings.length})
