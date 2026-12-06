# 特技（Feature）配置与模组制作指南

> 面向对象：需要**直接照着本文生成或修改 JSON** 的 AI，以及人工复核者。
>
> 真相源：当前工作区源码 `Project/Assets/Sango/Scripts/**` 与数据 `Build/Content/Data/Common/*.json`。
> 本文所有 Action / Condition 类名均来自注册表；完整参数见文末**附录 A / B**（由源码机械提取）。
>
> 一句话结论：**特技 = `Feature`，不是战法（Skill）**。新增特技通常只改 JSON；只有需要全新效果逻辑时才写 C#。

---

## 目录

1. [AI 必须遵守的 12 条硬规则](#1-ai-必须遵守的-12-条硬规则)
2. [术语与数据流](#2-术语与数据流)
3. [Feature 字段 schema](#3-feature-字段-schema)
4. [kind：特技在哪一层生效](#4-kind特技在哪一层生效)
5. [特技来源、槽位与名额](#5-特技来源槽位与名额)
6. [actionEntities 与 condition 语法](#6-actionentities-与-condition-语法)
7. [条件（Condition）速查](#7-条件condition速查)
8. [常用效果配方](#8-常用效果配方)
9. [新增特技的标准流程](#9-新增特技的标准流程)
10. [把特技做成模组](#10-把特技做成模组)
11. [需要新逻辑时：扩展 Action / Condition](#11-需要新逻辑时扩展-action--condition)
12. [排错与验收清单](#12-排错与验收清单)
13. [附录：Action / Condition 参数总表](#附录特技-action--condition-参数总表源码自动提取)

---

## 1. AI 必须遵守的 12 条硬规则

1. **不要把它叫“技能/战法”。** 本文的“特技”是 `Feature`；战法是 `Skill`，两者数据结构、注册表、文件都不同。
2. **只使用附录里出现过的 `class` 名。** 未注册的 Action 会被静默跳过（不报错、不生效）；未注册的 Condition 会返回 null，`andList` / `orList` 可能把它静默丢弃，导致条件范围变宽。必须查附录。
3. **`Id` 必须与 `Features` 字典的键完全一致。** 例如键是 `"900001"`，对象里也必须写 `"Id": 900001`；否则对象会按自己的 Id 落到别的键上。
4. **`kind` 决定 Action 在哪一层被实例化。** kind 写错，效果会静默不生效（见第 4 节）。
5. **单位必须按字段判断**：百分比（15 = +15%）、万分比（5000 = 50%）、绝对值（500 = 500 兵/金/粮）。同一个词在不同类里单位可能不同，见第 6.4 节。
6. **同 Id 覆盖是“字段级合并”**：模组里同 Id 只写 `Name`，其余字段保留基础数据；但数组字段（`actionEntities`、`childListId` 等）不要依赖逐项合并，覆盖时应把数组写全。
7. **新增特技必须“定义 + 挂载 + 解锁 + 生效”四件事都做到。** 只写 `Features.json` 不会自动出现在任何武将身上。
8. **普通特技受名额限制。** 默认只生效 `FeatureList` 前 3 个；第 4 个起休眠。本命 / 装备 / 官职特技不占名额。
9. **槽位还有等级解锁。** 默认第 1/2/3 槽在 0/20/50 级解锁；武将可被 `FeatureUnlockConditions` 单独覆盖。
10. **不要改动 `Build/Content` 作为发布方式。** 新内容放 `Build/Mods/<id>/`，否则更新/卸载会污染基础数据。
11. **测试至少覆盖“新开档”和“读旧档”两种。** 场景 JSON 改 `FeatureList` 只影响新档；事件授予 / 编辑器授予才能进旧档。
12. **先校验 JSON，再进游戏。** 一个尾逗号会让整个 `Features.json` 解析失败，表现为“所有特技都没了”。

---

## 2. 术语与数据流

### 2.1 三个容易混淆的概念

| 概念 | 数据/文件 | 说明 |
|---|---|---|
| 特技 Feature | `Data/Common/Features.json` | 武将被动能力，本文主题 |
| 战法 Skill | `Data/Common/Skills.json` / 战法时间轴 | 战场上主动释放的技能，**不是**本文的“特技” |
| 道具/装备 ItemType | `Data/Common/ItemTypes.json` | 可通过 `features` 字段附带特技 |

### 2.2 加载与生效链路

```text
Data/Common/*.json
  └─ ScenarioCommonData.Load(file)
       └─ Features: SangoObjectMap<Feature>（按 Id 字典）
            ├─ Feature.OnScenarioPrepare
            │    ├─ childListId → 子特技引用（混合组）
            │    └─ 标记 hasPersonPassive / hasMonthlyEffect
            │
            ├─ Person.CollectEffectiveFeatures(kindMask)
            │    ├─ FeatureList 前 ActiveFeatureCount 个（且槽位已解锁）
            │    └─ extra_feature_list（本命 / 装备 / 官职，全量）
            │         └─ 混合组按子特技 kind 递归展开
            │
            ├─ 部队层：Troop.InitActionList → Feature.InitActions
            ├─ 城池层：City.InitPersonAction → Feature.InitActions
            ├─ 生产层：GameUtility.InitJobFeature → Feature.InitActions
            └─ 人物层：Person.InitPersonActions → Feature.InitActions
                 └─ ActionBase.Create("class") → Action.Init(JSON, 宿主)
```

### 2.3 关键结论

- Action 的 JSON 只在**装配时**读取一次；运行期改文件不会热更新。
- `Feature.InitActions` 末尾会把 **Feature 自身**追加到 `sangoObjects`，供“持久次数 / 冷却 / 一次性”类 Action 使用；常规 Action 仍按 `[0]` 取宿主。
- 纯声明型 Action（`PersonAddAttribute`、`PersonAddExpFactor`、`PersonAddModifier`、`PersonMonthlyEffect`）**不订阅事件**，由 `PersonPassiveRule.Rebuild` / `FeatureMonthlyEffectSystem` 直接扫描 JSON 求值。

---

## 3. Feature 字段 schema

`Features.json` 的根结构：

```json
{
  "Features": {
    "900001": {
      "Id": 900001,
      "Name": "示例特技",
      "desc": "说明文字",
      "kind": 1,
      "level": 2,
      "only": true,
      "actionEntities": []
    }
  }
}
```

| 字段 | 类型 | 必填 | 缺省 | 说明 |
|---|---|---|---|---|
| `Id` | int | **是** | — | 必须与字典键一致；全局唯一 |
| `Name` | string | **是** | — | 显示名 |
| `desc` | string | 否 | `""` | 描述；可含富文本标签 |
| `kind` | int | **是** | `0` | 生效层，见第 4 节 |
| `level` | int | 否 | `0` | 等级；主要用于排序/显示，不决定效果强度 |
| `only` | bool | 否 | `false` | true = 同一部队/城池内同 Id 只装配一次（防止多人叠加） |
| `childListId` | int[] | 否 | `null` | 仅 `kind=0` 混合组使用；子特技 Id 列表 |
| `matchTroopKinds` | int[] | 否 | `null` | AI 组队时适配的兵种 `kind`；空 = 不限 |
| `actionEntities` | JArray | 否 | `null` | 效果条目数组；每项至少含 `class` |
| `hantuPopulationProtection` | bool | 否 | `false` | 开启人口规则时，防止所在据点被劫掠/设施被毁时损失人口 |
| `learnScoreKind` | int | 否 | `0` | AI 培育打分口径，见 3.2 |
| `learnAptitudeKind` | int | 否 | `0` | 打分取哪个兵种适性 |
| `learnAptitudeAtLeastB` | bool | 否 | `false` | 是否要求适性 ≥ B |
| `learnRequireFront` | bool | 否 | **true** | 是否要求培育所在地为前线 |
| `learnPlaceKind` | int | 否 | `0` | 0 不限 / 1 必须都市 / 2 必须关港 |
| `learnFacilityKind` | int | 否 | `0` | 0 无 / 1 市场 / 2 锻冶 / 3 厩舍 / 4 工房 / 5 造船厂 |
| `learnMinTroops` | int | 否 | `0` | 培育地兵力下限；0 = 不限 |

### 3.1 Id 段建议

| 段 | 用途 |
|---|---|
| `1 ~ 100` | 原版特技 |
| `101 ~ 217` | 旧模组特技 |
| `30101 ~ 30162` | 本命 / 先天特技 |
| `32000 ~ 32028` | 宝物附加特技 |
| `47xxx / 55xxx / 56xxx` | 汉土等大型扩展已占用 |
| **`900000 ~ 999999`** | **建议新模组使用**，避开现有段 |

> Id 是 int，字典存储，没有硬性上限；但**不要复用已有 Id**，否则会变成覆盖而不是新增。

### 3.2 AI 培育字段（可选）

这些字段只影响“势力 AI 让谁学这个特技”，不影响效果本身。新增特技不填也能用。

`learnScoreKind`：

| 值 | 含义 |
|---|---|
| 0 | 默认：六兵种适性取高 × 武力 |
| 1 | 智力 |
| 2 | 政治 |
| 3 | 魅力 |
| 4 | 智力 + 政治（论客） |
| 5 | 统率 + 武力 + 智力 + 政治（指导） |
| 6 | `最高属性 × 5 - 五维之和`（反向，给内政型武将） |
| 7 | 指定兵种适性 × 武力 |

`learnAptitudeKind`：0 不取 / 1 枪 / 2 戟 / 3 弩 / 4 骑 / 5 兵器 / 6 水军 / 7 枪戟取高 / 8 枪戟骑取高 / 9 六兵种取高。

---

## 4. kind：特技在哪一层生效

| kind | 枚举 | 装配层 | 典型 Action |
|---|---|---|---|
| 0 | `Mixed` | 自身无效果；按 `childListId` 子特技各自 kind 展开 | 仅混合组 |
| 1 | `TroopMove` | 部队层 | `TroopAddMoveAbility`、`TroopIgnoreZOC`、`TroopSetPathFlag` |
| 2 | `TroopAttack` | 部队层 | `TroopChangeDamage`、`TroopSkillCalculateCritical`、`TroopDefeatEnemyEffect` |
| 3 | `TroopDefence` | 部队层 | `TroopAuraDamageReduce`、`TroopPreventSkillOffset` |
| 4 | `TroopStrategy` | 部队层 | 计略相关战斗 Action |
| 5 | `TroopSupport` | 部队层 | 补给、气力、范围支援 |
| 6 | `CityProduce` | 生产/内政执行层（`GameUtility.InitJobFeature`） | `CityAllowCreateItem`、`CityAllowTroopType` |
| 7 | `CityHarvest` | 城池层（`City.InitPersonAction`） | `CitySearchingExtraEffect`、城池收益类 |
| 8 | `CityDisaster` | 城池层 | 灾害、治安类 |
| 9 | `PersonRelationship` | 人物层（`Person.InitPersonActions`） | 人物关系、常驻被动 |

### 4.1 三条硬约束

1. **部队 Action 必须用 1~5。** 用 6~9 时部队层不会装配它。
2. **城池常驻 Action 必须用 7 或 8。** 城池层的掩码只包含 `CityHarvest | CityDisaster`；`CityProduce(6)` 只在执行内政工作时临时装配，适合“只在工作瞬间判定”的类（如 `CityAllowCreateItem`），**不适合订阅月初/回合事件的类**（如 `CityProductGainMonthly`，它必须能常驻城池层）。
3. **纯常驻 / 月初效果建议用 9。** `PersonAddAttribute`、`PersonAddExpFactor`、`PersonAddModifier`、`PersonMonthlyEffect` 不依赖 kind（由全量扫描求值），但用 9 可以避免被误装配到部队/城池层。

### 4.2 一个特技同时有部队效果和内政效果怎么办

用混合组：

```json
{
  "Features": {
    "900010": {
      "Id": 900010,
      "Name": "复合·儒将",
      "desc": "部队移动 +2；每月政治经验翻倍。",
      "kind": 0,
      "childListId": [900011, 900012]
    },
    "900011": {
      "Id": 900011,
      "Name": "复合·儒将（行军）",
      "kind": 1,
      "actionEntities": [
        { "class": "TroopAddMoveAbility", "value": 2, "kinds": [1,2,3,4,5] }
      ]
    },
    "900012": {
      "Id": 900012,
      "Name": "复合·儒将（治学）",
      "kind": 9,
      "actionEntities": [
        { "class": "PersonAddExpFactor", "type": 1, "value": 200 }
      ]
    }
  }
}
```

子特技可以被其他混合组复用；它们本身也是正常特技，不要把子特技再挂到武将身上，否则效果会重复。

---

## 5. 特技来源、槽位与名额

### 5.1 四个来源

| 来源 | 配置位置 | 占普通槽位 | 受名额限制 | 备注 |
|---|---|---|---|---|
| 自带 `FeatureList` | 武将 JSON `"FeatureList": [id...]` | 是 | 是 | 培育/剧本初始；存档保存 |
| 本命 `DestinyFeatureList` | 武将 JSON `"DestinyFeatureList": [id...]` | **否** | **否** | 专属、不可学习；并入 `extra_feature_list` 全量生效 |
| 装备 / 宝物 | `ItemTypes.json` 的 `"features": [id...]` | 否 | 否 | 武器/铠甲/马/宝物均可 |
| 官职 | `Official.addFeatures` | 否 | 否 | 任免时同步 |

### 5.2 名额与解锁

- 默认 `maxActiveFeatureCount = 3`：`FeatureList` 只有前 3 个生效，第 4 个起**数据保留但休眠**。
- 名额配 `<= 0` 表示不限制。
- 普通槽位默认解锁等级：`[0, 20, 50]`（第 1/2/3 槽）。
- 武将可用 `FeatureUnlockConditions` 覆盖某槽：

```json
"FeatureUnlockConditions": [
  { "slot": 0, "desc": "出仕即拥有" },
  { "slot": 1, "desc": "达到 5 级",
    "conditions": { "class": "PersonLevelCheck", "level": 5, "operator": "gte" } },
  { "slot": 2, "desc": "统率 80 且 5 级",
    "conditions": { "class": "andList", "list": [
      { "class": "PersonAttributeCompare", "attributeType": "command", "value": 80, "operator": "gte", "compareTarget": "self" },
      { "class": "PersonLevelCheck", "level": 5, "operator": "gte" }
    ] } }
]
```

- 配了 `slot` 但没配 `conditions` = 该槽无条件解锁。
- 条件类名写错 → 该槽**永久不可解锁**，并输出 Error 日志。

### 5.3 `only` 的真实语义

`only: true` 不是“全游戏只有一个人能有”，而是：

> 同一支部队 / 同一座城池内，多个武将持有同一 Id 的特技时，只装配一次。

用于避免“三个副将都带同一个光环，效果叠三份”。

---

## 6. actionEntities 与 condition 语法

### 6.1 基本结构

```json
"actionEntities": [
  {
    "class": "TroopAddMoveAbility",
    "value": 2,
    "kinds": [1, 2, 3, 4, 5],
    "condition": {
      "class": "SkillIsStrategySkill",
      "result": 0
    }
  }
]
```

- `class`：**必填**，必须是附录 A 中存在的名字。
- 其余键：由该 Action 的 `Init(JObject p, ...)` 读取；未识别的键会被忽略。
- `condition`：不是所有 Action 都支持；只有类里明确读取 `p.Value<JObject>("condition")` 的才生效（附录中已列出 `condition` 参数的类支持）。
- 数值缺省：int 缺省 0，bool 缺省 false，数组缺省 null。**0 不总是“无效果”**：有些类把 0 当作“必定/不限/不启用”，必须看附录说明。

### 6.2 触发器容器模式

很多战斗效果不是单独挂，而是“触发器 + 效果列表”：

```json
{
  "class": "TroopTriggerAction",
  "triggerList": [
    { "class": "TriggerWhenSkillAfterHitTroop" }
  ],
  "actionList": [
    {
      "class": "TroopChangeMorale",
      "targetType": 1,
      "value": -10
    }
  ],
  "condition": { "class": "SkillIsStrategySkill", "result": 0 }
}
```

`actionList` 里的效果类（如 `TroopChangeMorale`、`TroopAddBuff`）**自身不订阅事件**，单独挂在特技上不会生效。

常用触发器：

| 触发器 class | 时机 |
|---|---|
| `TriggerWhenSkillHitTroop` | 战法命中部队时 |
| `TriggerWhenSkillAfterHitTroop` | 战法命中并结算后 |
| `TriggerWhenSkillActionEnd` | 战法动作结束时 |
| `TriggerTroopTurnStart` | 本部队回合开始时 |
| `TriggerTroopOnMoralChange` | 本部队气力变化时 |
| `TriggerTroopDestroyTroop` | 本部队击破敌军时 |
| `TriggerBuildingTurnStart` / `TurnEnd` / `Complete` | 建筑回合开始/结束/建成 |
| `TriggerCityTurnStart` / `TurnEnd` / `MonthStart` / `SeasonStart` / `Fall` | 城池时机 |
| `TriggerForceTurnStart` / `TurnEnd` | 势力回合 |

容器同样有：`CityTriggerAction`、`BuildingTriggerAction`、`ForceTriggerAction`。

### 6.3 条件组合

```json
{ "class": "andList", "list": [ {...}, {...} ] }
{ "class": "orList",  "list": [ {...}, {...} ] }
{ "class": "and", "L": {...}, "R": {...} }
{ "class": "or",  "L": {...}, "R": {...} }
```

- `and` / `or` 用 `L`、`R` 两个对象。
- `andList` / `orList` 用 `list` 数组。
- 嵌套层级不建议超过 3 层；复杂条件优先拆成多个 Action。

### 6.4 单位陷阱（必须逐项确认）

| 字段/类 | 单位 | 示例 |
|---|---|---|
| `Condition.ProbabilityCheck.probability` | **万分比** | `5000` = 50% |
| `TroopAddBuff.probability` | **万分比** | `10000` = 100% |
| `TroopDefeatEnemyEffect.*Probability` | **万分比** | `3000` = 30% |
| `FeatureCombat*Effect.buffProbability` | **万分比** | `5000` = 50% |
| `TroopSpreadBuff.probability` | **百分点** | `50` = 50% |
| `CitySearchingExtraEffect.probability` | **万分比** | `5000` = 50% |
| `CityAttackBackEffect.probability` | **百分点** | `30` = 30% |
| `TroopAssassinate.probability` | **百分点** | `10` = 10% |
| `TroopSkillCalculateCritical.value` | **百分点** | `100` = 必定会心 |
| `TroopSkillCalculateSuccess.value` | **百分点** | `20` = 成功率 +20 点 |
| `TroopChangeDamage.value` | **百分比** | `20` = 伤害 +20% |
| `CityProductGainMonthly.mode=2` 的 `value` | **百分比基准 100** | `100` = 不变，`105` = +5%，`200` = 翻倍 |
| `PersonAddExpFactor.value` | **百分比** | `100` = 不变，`200` = 翻倍 |
| `PersonAddAttribute.mode=1` 的 `value` | **百分比（按裸值）** | `10` = 裸值 +10% |
| `FeatureCityWorkBoost.speed` | **百分点** | `20` = 工作速度 +20% |
| `TroopTurnRangeEffect` 的 `effects[].probability` | **万分比** | `0` 视为必定 |

> 记忆法：**Condition 里的概率几乎都是万分比；Action 里“直接施加状态/概率”的字段多为万分比；描述“属性百分比修正”的 value 多为百分比或百分点。**

---

## 7. 条件（Condition）速查

完整 32 个条件见附录 B。下面是最常用的。

| class | 主要参数 | 说明 |
|---|---|---|
| `and` / `or` | `L`, `R` | 二元组合 |
| `andList` / `orList` | `list` | 多元组合 |
| `ProbabilityCheck` | `probability`（万分比） | 随机判定 |
| `TroopAttributeCompare` | `attType`, `result` | 己方与目标比较：`result` 0 相等 / 1 大于 / -1 小于 |
| `TroopAttributeCheck` | `attributeType`, `compareTarget`, `value`, `operator` | 与常量比较；`compareTarget` self/target |
| `TroopMoraleCheck` | `compareTarget`, `value`, `operator` | 气力比较 |
| `TroopStatusCheck` | `statusType`, `compareTarget`, `hasStatus` | 是否带某状态 |
| `TroopAroundTeammateCount` | `count`, `compareTarget`, `operator` | 邻格友军数量 |
| `TroopAroundEnemyCount` | `count`, `compareTarget`, `operator` | 邻格敌军数量 |
| `SkillIsNormalSkill` | `result` | 是否普攻 |
| `SkillIsStrategySkill` | `result` | 是否计略 |
| `SkillIsCritical` | `result` | 是否会心 |
| `SkillIsSuccess` | `result` | 本次施法是否成功 |
| `SkillTargetCellCheck` | `targetType`, `result` | 目标格类型（如 buildingBase） |
| `SkillIdInList` | `ids`, `result` | 战法 Id 是否在列表 |
| `TerrainCheck` | `terrainType`, `checkTarget` | 地形 |
| `WeatherCheck` | `weatherType`, `checkTarget` | 天气 |
| `CellHasFire` | `compareTarget` | 所在格是否着火 |
| `PersonAttributeCompare` | `attributeType`, `compareTarget`, `value`, `operator` | 五维比较 |
| `PersonLoyaltyCheck` | `checkTarget`, `value`, `operator` | 忠诚 |
| `PersonLevelCheck` | `checkTarget`, `level`, `operator` | 等级 |
| `PersonRelationCheck` | `relationType`, `result` | 关系（配偶/义兄弟等） |
| `PersonIsGovernor` | `result` | 是否君主 |
| `PersonSexCheck` | `compareTarget`, `sex` | 性别：0 男 / 1 女 |
| `PersonAgeCheck` | `compareTarget`, `age`, `operator` | 年龄 |
| `FactionCheck` | `forceId`, `checkType` | 势力关系 |
| `CityAttributeCheck` | `attributeType`, `checkTarget`, `value`, `operator` | 城市属性 |
| `DistanceCheck` | `distance`, `operator` | 距离 |

`operator` 通用取值：`eq` / `gt` / `lt` / `gte` / `lte`。

> 注意：**JSON 里用注册名，不是类文件名。** 例如类文件叫 `PersonAttributeCheck.cs`，注册名是 `PersonAttributeCompare`。不确定时只查附录 B。
>
> 未注册的条件类会 `Create` 返回 null；`andList` / `orList` 对这种子项是**静默丢弃**，可能让条件比预期更宽松。看到“条件似乎没生效”时，先核对类名拼写。

---

## 8. 常用效果配方

以下示例均可直接放进 `actionEntities`。省略的字段取缺省值。

### 8.1 人物常驻

```json
{ "class": "PersonAddAttribute", "stat": 3, "value": 5 }
```
政治 +5。`stat`：0 统率 / 1 武力 / 2 智力 / 3 政治 / 4 魅力。

```json
{ "class": "PersonAddAttribute", "stat": 0, "mode": 1, "value": 10 }
```
统率 +10%（按裸值，不含装备/其它被动）。

```json
{ "class": "PersonAddExpFactor", "type": 1, "value": 200 }
```
能力经验 ×2。`type`：0 等级经验 / 1 能力经验 / 2 兵种适性经验 / 3 队友共享（取最大值）。`mode`：0 乘算 / 1 设值。

```json
{ "class": "PersonAddModifier", "type": 0, "value": 20 }
```
交易收益 +20%。`type`：0 交易 / 1 设施返还 / 2 灾害免疫（非 0 即免疫） / 3 施加状态回合数加成。

### 8.2 月初 / 每旬

```json
{ "class": "PersonMonthlyEffect", "type": 0, "value": 150 }
```
每月忠诚设为 150（守节）。

```json
{ "class": "PersonMonthlyEffect", "type": 8, "value": 50, "securityDiv": 1000, "oncePerForce": true }
```
每月给势力技巧点，按“城治安 ÷ 1000”折算，同势力同特技只结算一次。

```json
{ "class": "PersonMonthlyEffect", "type": 12, "value": 1000, "food": 500, "period": 1 }
```
每旬给所在城金 +1000、粮 +500。

`PersonMonthlyEffect` 参数：

| 参数 | 说明 |
|---|---|
| `type` | 0 忠诚设值 / 1 忠诚加减 / 2 功绩加减 / 3 同城忠诚 / 4 吸功绩 / 5 恢复伤病 / 6 传授能力经验 / 7 消耗功绩换五维 / 8 势力技巧点 / 9 治安 / 10 魅力×value 加兵 / 11 军团行动力 / 12 城金粮 |
| `value` | 数值；含义随 type |
| `food` | type=12 时的粮 |
| `probability` | 概率，万分比；缺省 0 表示必定 |
| `scope` | type=3：0 全部 / 1 空闲 / 2 俘虏；type=5：0 本人 / 其他 同城 |
| `stat` | type=6/7 的属性：0 统率 … 4 魅力；type=7 的 `-1` = 取最低项 |
| `threshold` | type=6 的传授门槛（目标属性低于该值才传授） |
| `meritCost` | type=7 消耗的功绩 |
| `securityDiv` | type=8 的治安折算除数 |
| `oncePerForce` | type=8 同势力去重 |
| `period` | 0 每月（默认） / 1 每旬 |

### 8.3 内政与据点

```json
{ "class": "CityProductGainMonthly", "storeKind": 5, "mode": 1, "value": 5 }
```
每月产马：政治 × 5。`storeKind`：1 剑 / 2 枪 / 3 戟 / 4 弩 / 5 马。`mode`：0 固定 / 1 政治×value / 2 库存×(value-100)%，即 `100` 不变、`105` +5%、`200` 翻倍。
**该特技的 kind 必须填 7（CityHarvest）**：它订阅 `OnCityMonthStart`，需要常驻城池层；填 6 只会在执行内政工作时临时装配，月初不会触发。

```json
{ "class": "CitySearchingExtraEffect", "probability": 5000, "gold": 50 }
```
搜索结束 50% 额外得 50 金。kind 建议 7（常驻城池层）；填 6 也能在搜索工作期间装配，但覆盖场景更窄。

```json
{ "class": "FeatureCityWorkBoost", "jobTypes": [1, 2], "speed": 20, "minTurns": 1 }
```
农业、商业工作速度 +20%，耗时下限 1 旬。`jobTypes` 空 = 全部；取值：1 农业 / 2 商业 / 3 巡查 / 4 训练 / 5 搜索 / 6 招兵 / 7 招将 / 8 兵装 / 9 建造 / 10 兵器 / 11 船 / 12 马 / 13 交易粮 / 14 派遣。

### 8.4 部队属性与移动

> 本节及 8.5 / 8.6 / 8.7 中标注为 `Troop*` / `FeatureCombat*` 的配方，特技 `kind` 填 **1~5**（按设计意图选行军/攻击/防御/计略/支援）。

```json
{ "class": "TroopAddMoveAbility", "value": 2, "kinds": [1, 2, 3, 4, 5], "checkLand": 1 }
```
陆上移动 +2。兵种 `kind`：1 剑 / 2 枪 / 3 戟 / 4 弩 / 5 骑 / 6 水 / 7 运输 / 8 冲车 / 9 井阑。

```json
{
  "class": "TroopModifyAttributeByCondition",
  "attr": "attack",
  "mode": 1,
  "value": 20,
  "condition": {
    "class": "TroopAttributeCheck",
    "attributeType": "troops",
    "compareTarget": "self",
    "value": 3000,
    "operator": "lte"
  }
}
```
兵力 ≤ 3000 时攻击 +20%。`attr`：attack / defence / moveAbility / maxTroops；`TroopAttributeCheck.attributeType` 还支持 `troops` / `energy` / `morale` / `attack` / `defence`。

```json
{ "class": "TroopAddPersonAttribute", "stat": 1, "value": 5, "targetType": 1 }
```
本队所有武将武力 +5；`targetType` 0 仅主将 / 1 全队。

### 8.5 战斗触发

```json
{
  "class": "TroopDefeatEnemyEffect",
  "selfRecurePercent": 10,
  "enemyMoralePercent": -15,
  "bound": 3,
  "rangeFromDestroyed": true
}
```
击破敌军后：自身回复 10% 兵力；以败军为中心 3 格内敌军气力 -15%。

```json
{
  "class": "FeatureCombatDamageEffect",
  "skillType": 1,
  "targetType": 0,
  "morale": -10,
  "buffIds": [1],
  "buffProbability": 3000,
  "buffTurns": 2
}
```
战法伤害结算后：目标气力 -10，30% 概率施加状态 1，持续 2 回合。

```json
{
  "class": "FeatureCombatDuelEffect",
  "resultType": 0,
  "targetType": 0,
  "injure": 30,
  "injuryLevel": 1
}
```
单挑获胜后 30% 使败方主将轻伤。

```json
{
  "class": "TroopTriggerAction",
  "triggerList": [{ "class": "TriggerWhenSkillAfterHitTroop" }],
  "actionList": [
    { "class": "TroopAddBuff", "targetType": 1, "buffId": 1, "probability": 5000, "counter": 2 }
  ],
  "condition": { "class": "SkillIsStrategySkill", "result": 0 }
}
```
普攻命中后 50% 使目标混乱 2 回合。

### 8.6 光环与范围

```json
{ "class": "TroopAuraAttribute", "bound": 3, "targetType": 0, "attr": "defence", "mode": 1, "value": 7 }
```
3 格内友军防御 +7%。

```json
{
  "class": "TroopTurnRangeEffect",
  "bound": 1,
  "targetType": 2,
  "effects": [
    { "type": 3, "value": -15, "probability": 10000 }
  ]
}
```
每回合开始，相邻敌军气力 -15。

`TroopTurnRangeEffect.effects[].type`：0 兵力固定 / 1 兵力百分比 / 2 兵粮固定 / 3 气力固定 / 4 气力设值 / 5 状态 / 6 点火 / 7 据点兵力。

### 8.7 状态、刺杀、反击

```json
{ "class": "TroopSpreadBuff", "bound": 2, "probability": 50, "maxTargets": 3, "onlyEnemy": true }
```
把自身异常扩散给 2 格内敌军，每个目标 50%。

```json
{ "class": "TroopAssassinate", "trigger": 3, "probability": 10, "bound": 1, "statType": 1, "statBelow": 70, "maxUses": 1 }
```
回合开始，对相邻武力低于 70 的敌将 10% 刺杀/濒危。

```json
{ "class": "CityAttackBackEffect", "probability": 30, "buffIds": [1], "buffTurns": 2, "buffProbability": 50 }
```
据点反击时 30% 使攻击方混乱，持续 2 回合。**这是城池层 Action，kind 填 7 或 8**，不要填 1~5。

---

## 9. 新增特技的标准流程

### 9.1 八步

1. **写清效果**：用一句话描述，例如“陆上移动 +2”。
2. **查附录选 Action**：确认 `class`、参数、单位、宿主。
3. **定 kind**：按第 4 节选层。
4. **定 Id**：新模组用 900000+。
5. **写 Feature JSON**：`Id` 与键一致，`Name`/`desc`/`kind`/`actionEntities` 齐全。
6. **挂载**：新档改场景武将 `FeatureList`；旧档用事件/编辑器授予；或做成装备/官职。
7. **启用模组并重启**：把 mod id 加入 `Build/Mods/modList.txt` 或在模组界面勾选。
8. **验收**：JSON 解析、武将面板显示、效果触发、日志无 Error、卸下/换装可逆。

### 9.2 完整示例：三个新特技

```json
{
  "Features": {
    "900001": {
      "Id": 900001,
      "Name": "疾风",
      "desc": "陆上移动力 +2。",
      "kind": 1,
      "level": 2,
      "only": true,
      "actionEntities": [
        { "class": "TroopAddMoveAbility", "value": 2, "kinds": [1,2,3,4,5], "checkLand": 1 }
      ]
    },
    "900002": {
      "Id": 900002,
      "Name": "守节",
      "desc": "每月忠诚变为 150。",
      "kind": 9,
      "level": 2,
      "only": true,
      "actionEntities": [
        { "class": "PersonMonthlyEffect", "type": 0, "value": 150 }
      ]
    },
    "900003": {
      "Id": 900003,
      "Name": "虎步",
      "desc": "战法伤害结算后，目标气力 -10；30% 概率混乱 2 回合。",
      "kind": 2,
      "level": 3,
      "only": true,
      "actionEntities": [
        {
          "class": "FeatureCombatDamageEffect",
          "skillType": 1,
          "targetType": 0,
          "morale": -10,
          "buffIds": [1],
          "buffProbability": 3000,
          "buffTurns": 2
        }
      ]
    }
  }
}
```

### 9.3 挂到武将

在剧本的武将对象里加：

```json
"FeatureList": [900001, 900002],
"DestinyFeatureList": [900003]
```

含义：900001/900002 占普通槽（受 3 个名额、0/20/50 级解锁限制）；900003 是本命，不占槽、立即生效。

### 9.4 挂到装备

在 `ItemTypes.json` 对应道具里加：

```json
{
  "Id": 1004,
  "Name": "示例宝剑",
  "kind": 1,
  "features": [900003]
}
```

装备特技不占槽位、不受名额限制，但必须真正装备到武将身上。

### 9.5 校验 JSON

PowerShell：

```powershell
Get-Content .\Data\Common\Features.json -Raw | ConvertFrom-Json | Out-Null
```

检查“键 = Id”：

```powershell
$j = Get-Content .\Data\Common\Features.json -Raw | ConvertFrom-Json
$j.Features.PSObject.Properties | Where-Object { [int]$_.Name -ne [int]$_.Value.Id } |
  ForEach-Object { "键/Id 不一致: $($_.Name) -> $($_.Value.Id)" }
```

检查 Action 类名是否都存在：

```powershell
$j = Get-Content .\Data\Common\Features.json -Raw | ConvertFrom-Json
$j.Features.PSObject.Properties.Value.actionEntities |
  Where-Object { $_ } | ForEach-Object { $_.class } | Sort-Object -Unique
```

把输出与附录 A 的 class 列对照；**不在表里的一律不要用**。

---

## 10. 把特技做成模组

### 10.1 目录结构

```text
Build/Mods/ai_feature_demo/
├─ mod.info
├─ Data/
│  └─ Common/
│     ├─ Features.json
│     └─ ItemTypes.json          (可选：装备附带特技)
├─ Scenario/                     (可选：剧本/武将挂载)
├─ Language/                     (可选：本地化)
└─ Package/                      (可选：资源包)
```

### 10.2 `mod.info`

```ini
id=ai_feature_demo
name=AI 特技示例包
description=演示如何用纯数据新增特技
version=1.0
author=your_name
```

规则：

- `id` **必须存在且唯一**；`modList.txt` 里写的就是它。
- 文件夹名建议与 `id` 相同，避免自己混淆。
- `description` 不能换行（解析是逐行 `key=value`）。
- 可选：`depends=modA;modB`（分号分隔）、`poster=poster.jpg`、`assembly=xxx.dll`、`donate=...`、`privateid=...`。
- 没有 `mod.info` 的文件夹不会被识别为模组。

### 10.3 启用

编辑 `Build/Mods/modList.txt`，每行一个 mod id：

```text
ai_feature_demo
```

或在游戏模组界面勾选。**改完需要重启游戏**；运行中改 `modList.txt` 不会热加载。

### 10.4 加载顺序与覆盖

`GameData.LoadCommonDataInto` 的顺序：

1. `Build/Content/Data/Common`（基础内容，永远加载）
2. `Build/CustomEdit/Data/Common`（玩家自建覆盖）
3. 已启用模组，按 `modList.txt` 顺序，递归读取每个模组 `Data/Common/**/*.json`

后加载的同 Id 条目覆盖先加载的。覆盖语义：

- 同 Id 对象：`JsonConvert.PopulateObject` **字段级合并**；没写的字段保留原值。
- 数组字段（`actionEntities`、`childListId`、`features` 等）：按 JSON 反序列化结果写入，**不要依赖逐项合并**；覆盖时请把数组写全，避免旧元素残留。
- 新 Id：新建对象，按对象自身的 `Id` 放入字典。

因此：

- 只想改描述/数值 → 同 Id 只写要改的字段。
- 想换整套效果 → 同 Id 必须把 `actionEntities` 完整重写；不要指望“追加”或“自动清空旧项”。
- 想新增 → 用新 Id，不要复用。

### 10.5 文件名不重要

模组 `Data/Common` 下任意 `*.json` 都会被读取；关键是 JSON 根键：

```json
{ "Features": { ... } }
```

不要写成：

```json
{ "Data": { "Features": { ... } } }
```

也**不要**把 `Features.json` 放进 `Build/Content` 来发布。

### 10.6 一个最小模组

`Build/Mods/ai_feature_demo/mod.info`：

```ini
id=ai_feature_demo
name=AI 特技示例包
description=疾风 / 守节 / 虎步
version=1.0
author=your_name
```

`Build/Mods/ai_feature_demo/Data/Common/Features.json`：

```json
{
  "Features": {
    "900001": {
      "Id": 900001,
      "Name": "疾风",
      "desc": "陆上移动力 +2。",
      "kind": 1,
      "level": 2,
      "only": true,
      "actionEntities": [
        { "class": "TroopAddMoveAbility", "value": 2, "kinds": [1,2,3,4,5], "checkLand": 1 }
      ]
    }
  }
}
```

启用后，把 `900001` 加到某个武将的 `FeatureList`（新档/编辑器/事件），即可在游戏里验收。

### 10.7 覆盖已有特技的示例

只改“飞将”的描述和会心倍率，保留其余：

```json
{
  "Features": {
    "1": {
      "Id": 1,
      "desc": "于陆上时不考虑 ZOC；对武力低的敌部队施展战法成功时会心一击（调整版）。",
      "actionEntities": [
        { "class": "TroopIgnoreZOC", "value": 1 },
        {
          "class": "TroopSkillCalculateCritical",
          "value": 100,
          "condition": {
            "class": "andList",
            "list": [
              { "class": "TroopAttributeCompare", "attType": "strength", "result": 1 },
              { "class": "SkillIsNormalSkill", "result": 0 },
              { "class": "SkillIsStrategySkill", "result": 0 }
            ]
          }
        }
      ]
    }
  }
}
```

注意：`actionEntities` 不要依赖逐项合并，覆盖时必须把两条都写全，否则可能丢效果或残留旧项。

### 10.8 发布与兼容

- 压缩包解压后应能直接得到 `mod.info` 与 `Data/`（或按创意工坊要求保留一层模组文件夹）。
- 不要在模组里带 `Build/Content` 的完整副本；只带需要覆盖/新增的文件。
- 改动已有 Id 会影响所有存档（数据是全局加载的）；新增 Id 只影响之后获得该特技的武将。
- 删除模组后，存档里残留的特技 Id 会变成无效引用；不要随意删除已发布的特技 Id。
- 代码模组（`assembly=`）需要与游戏版本匹配；纯数据模组没有这个风险。

---

## 11. 需要新逻辑时：扩展 Action / Condition

只有“附录里找不到能组合出来的效果”时才写代码。

### 11.1 新增 Action

1. 新建类，继承合适的基类：
   - 部队：`TroopActionBase` 或 `TroopTroopActionBase`
   - 城池：`CityActionBase`
   - 势力：`ForceActionBase` / `ForceTroopActionBase`
   - 人物：`PersonActionBase`
   - 无宿主/全局：`ActionBase`
2. 实现 `Init` / `Clear` / `Execute`。
3. 在 `ActionBase.Init()` 注册：

```csharp
Register("MyFeatureAction", CraeteHandle<MyFeatureAction>);
```

4. 重新编译并在游戏内验证。

模板：

```csharp
using Newtonsoft.Json.Linq;

namespace Sango.Core.Action
{
    public class MyFeatureAction : TroopTroopActionBase
    {
        int value;

        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            value = p.Value<int>("value");

            GameEvent.OnTroopCalculateAttribute -= OnCalculate;
            GameEvent.OnTroopCalculateAttribute += OnCalculate;
        }

        public override void Clear()
        {
            GameEvent.OnTroopCalculateAttribute -= OnCalculate;
        }

        public override void Execute(Trigger trigger)
        {
        }

        void OnCalculate(Troop troop)
        {
            if (troop != Troop) return;
            troop.landAttack += value;
        }
    }
}
```

> 事件名、字段名、宿主取法必须照抄相邻同类；不要凭记忆写。

### 11.2 新增 Condition

```csharp
using Newtonsoft.Json.Linq;

namespace Sango.Core
{
    public class MyCondition : Condition
    {
        int value;

        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            value = p.Value<int>("value");
        }

        public override bool Check(IConditionDatabase database)
        {
            return database.ActionTroop != null
                && database.ActionTroop.morale >= value;
        }
    }
}
```

在 `Condition.Init()` 注册：

```csharp
Register("MyCondition", CraeteHandle<MyCondition>);
```

### 11.3 编译检查

```powershell
dotnet build Project/Assembly-CSharp.csproj -t:Rebuild
```

Unity 编辑器里还需要让 Unity 重新编译一次；只跑 dotnet 构建不等于游戏内已加载新程序集。

### 11.4 代码扩展的边界

- 新增 Action 类后，JSON 才能使用新 `class`；旧存档也能用，因为效果是数据驱动的。
- 新增 Condition 后，`FeatureUnlockConditions` 与 Action 的 `condition` 都能引用。
- 不要修改已有 Action 的默认语义；需要新行为就新增类，避免旧配置集体变味。

---

## 12. 排错与验收清单

### 12.1 症状 → 原因

| 症状 | 最可能原因 |
|---|---|
| 所有特技都不见了 | `Features.json` JSON 语法错误（尾逗号、缺括号），整个文件解析失败 |
| 新特技在武将面板不显示 | 没挂到 `FeatureList` / 槽位未解锁 / 超出名额 / 模组没启用 |
| 显示了但没效果 | `kind` 与 Action 宿主不匹配；`class` 未注册；`condition` 永远不成立 |
| 效果对所有人都生效 | 挂了 `PersonAddAttribute` 这类全局扫描，但以为它只在部队里生效 |
| 效果叠了很多份 | `only` 没开；或同一特技既在 `FeatureList` 又在装备/官职里 |
| 改同 Id 后旧效果还在 | 只写了部分字段，`actionEntities` 没整体替换 |
| 装备特技不生效 | `ItemTypes.json` 的 `features` 没写；或道具没真正装备 |
| 本命特技占名额 | 写进了 `FeatureList` 而不是 `DestinyFeatureList` |
| 旧档没有新特技 | 只改了场景 JSON；旧档不会重新读取武将初始配置 |
| 条件写错后该槽永久锁死 | `FeatureUnlockConditions` 里 class 名拼错，日志有 Error |

### 12.2 发布前检查清单

- [ ] `Features.json` 能被 `ConvertFrom-Json` 解析。
- [ ] 每个对象的 `Id` 等于字典键。
- [ ] 每个 `actionEntities[].class` 都在附录 A 中。
- [ ] 每个 `condition.class` 都在附录 B 中。
- [ ] `kind` 与 Action 宿主匹配（部队 1~5 / 城池 7~8 / 生产 6 / 人物 9）。
- [ ] 概率字段单位正确（万分比 or 百分点）。
- [ ] 新增 Id 不与现有数据冲突。
- [ ] 至少一名武将能获得该特技（新档/事件/装备/官职）。
- [ ] 槽位与名额足够（默认 3 个、0/20/50 级）。
- [ ] 模组 `mod.info` 有唯一 `id`，且已加入 `modList.txt`。
- [ ] 重启游戏后日志无 `未注册` / `解析失败` / `NullReference`。
- [ ] 卸下装备 / 更换官职 / 读档后效果可逆，无残留。

---



## 附录：特技 Action / Condition 参数总表（源码自动提取）

> 机械提取自 `ActionBase.Init()` / `Condition.Init()` 及各类 `Init`，未人工改写。
> `参数:类型` 中类型来自 `p.Value<T>`；`=含义` 来自源码字段注释，未注释的只列参数名。
> 部分参数来自基类（如 `value` / `kinds` / `checkLand`），不代表每个子类都会使用；以该行的“说明”和对应源码为准。
> `PersonAddAttribute` / `PersonAddExpFactor` / `PersonAddModifier` / `PersonMonthlyEffect` 的 `Init` 为空，参数表显示 `—`，其参数以正文第 8.1 / 8.2 节为准。

### A. Action 注册表（166 个）

| class | 宿主/基类 | 参数（含义） | 说明 | 源码 |
|---|---|---|---|---|
| `BuildingBaseAttackBack` | ForceBuildingActionBase | `value`:int=数值<br>`kinds`:JArray=建筑类型集合 | 建筑的反击力修改, value: 值(百分比), kinds: 建筑类型 接入事件：OnBuildCalculateAttackBack | BuildingBaseAttackBack.cs |
| `CityDurabilityLimit` | ForceBuildingActionBase | `value`:int=数值<br>`kinds`:JArray=建筑类型集合 | 某类型城池的最大耐久增加 value: 值, kinds: 建筑类型 接入事件：OnCityCalculateMaxDurability | CityDurabilityLimit.cs |
| `CityDurabilityRecover` | ForceBuildingActionBase | `value`:int=数值<br>`kinds`:JArray=建筑类型集合 | 每回合城池耐久自然回复量修正（技巧「培训工兵」）。 value：百分比（250 表示回复量 ×2.5，100 表示不变） kinds：建筑类型（1 都市 / 2 关 / 3 港） 接入事件：OnCityCalculate… | CityDurabilityRecover.cs |
| `CityAddDurability` | ForceBuildingActionBase | `value`:int=数值<br>`kinds`:JArray=建筑类型集合 | 效果生效时立即给势力内所有据点补充耐久（只执行一次，不订阅事件）。 参数：value 补充的耐久值；kinds 限定据点类型，null 表示全部。 注意：这是"一次性加耐久"，不是"提升耐久上限"，上限请用 CityDu… | CityAddDurability.cs |
| `CityFoodLimit` | ForceBuildingActionBase | `value`:int=数值<br>`kinds`:JArray=建筑类型集合 | 某类型城池的最大兵粮增加 value: 值, kinds: 建筑类型 接入事件：OnCityCalculateMaxFood | CityFoodLimit.cs |
| `CityGoldLimit` | ForceBuildingActionBase | `value`:int=数值<br>`kinds`:JArray=建筑类型集合 | 某类型城池的最大资金增加 value: 值, kinds: 建筑类型 接入事件：OnCityCalculateMaxGold | CityGoldLimit.cs |
| `CitySecurityChange` | ForceBuildingActionBase | `value`:int=数值<br>`kinds`:JArray=建筑类型集合 | 某类型城池的治安下降值比例 value: 值(百分比) kinds: 城市类型 接入事件：OnCitySecurityChangeOnSeasonStart | CitySecurityChange.cs |
| `CityStoreLimit` | ForceBuildingActionBase | `value`:int=数值<br>`kinds`:JArray=建筑类型集合 | 某类型城池的最大仓库存量增加 value: 值 kinds: 城市类型 接入事件：OnCityCalculateMaxItemStoreSize | CityStoreLimit.cs |
| `CityTroopsLimit` | ForceBuildingActionBase | `value`:int=数值<br>`kinds`:JArray=建筑类型集合 | 某类型城池的最大士兵增加 value: 值 kinds: 城市类型 接入事件：OnCityCalculateMaxTroops | CityTroopsLimit.cs |
| `ForceCityMaxMorale` | ForceBuildingActionBase | `value`:int=数值<br>`kinds`:JArray=建筑类型集合 | 增加势力城池的士气上限 value: 值 kinds: 城市类型 接入事件：OnCityCalculateMaxMorale | ForceCityMaxMorale.cs |
| `ForcePersonLoyaltyChange` | ForceActionBase | `value`:int | 势力忠诚减少概率 value:修改值(百分比) 接入事件：OnForcePersonLoyaltyChangeProbability | ForcePersonLoyaltyChange.cs |
| `ForceTroopMaxTroop` | ForceTroopActionBase | `value`:int<br>`kinds`:JArray | 增加势力全队伍的兵力上限 value: 增加值 kinds: 兵种类型 接入事件：OnTroopCalculateMaxTroops | ForceTroopMaxTroop.cs |
| `ForceAddAbilityFlag` | ActionBase | `flag`:string | 给势力打上"能力标记位"（ForceAbilityFlags）。 【用途】有些技巧 / 事件的效果本身就是纯数值（例如神火计只是"火计射程 +2"）， 但业务侧还要单独判断"这个势力到底会不会这招"： 原版是查科技表里的… | ForceAddAbilityFlag.cs |
| `TroopAddAttack` | ForceTroopActionBase | `value`:int<br>`kinds`:JArray | 某兵种攻击力增加 value: 增加值 kinds: 兵种类型 接入事件：OnTroopCalculateAttribute | TroopAddAttack.cs |
| `TroopAddDamageBuildingExtraFactor` | ForceTroopActionBase | `value`:int<br>`kinds`:JArray | 某兵种战法耐久破坏威力(百分比)增加 value: 增加值(百分比) kinds: 兵种类型 接入事件：OnTroopCalculateAttribute | TroopAddDamageBuildingExtraFactor.cs |
| `TroopAddDamageBuildingTroopExtraFactor` | ForceTroopActionBase | `value`:int<br>`kinds`:JArray | 某兵种"对据点守军兵力伤害"的额外增益（百分比）。 value：增加值（百分比，40 表示 ×1.4） kinds：兵种种类（1 剑 / 2 枪 / 3 戟 / 4 弩 / 5 骑 / 6 水军 / 7 输送 / 8 冲… | TroopAddDamageBuildingTroopExtraFactor.cs |
| `TroopAddDamageTroopExtraFactor` | ForceTroopActionBase | `value`:int<br>`kinds`:JArray | 某兵种战法威力(百分比)增加 value: 增加值(百分比) kinds: 兵种类型 接入事件：OnTroopCalculateAttribute | TroopAddDamageTroopExtraFactor.cs |
| `TroopAddDefence` | ForceTroopActionBase | `value`:int<br>`kinds`:JArray | 某兵种攻击力增加 value: 增加值 kinds: 兵种类型 接入事件：OnTroopCalculateAttribute | TroopAddDefence.cs |
| `TroopAddMoveAbility` | TroopActionBase | `checkLand`:int<br>`value`:int<br>`kinds`:JArray | 某兵种攻击力增加 value: 增加值 kinds:兵种kind checkLand 0:只检查kinds 1:只对landType检查kinds 2只对waterType检查kinds 接入事件：OnTroopCalc… | TroopAddMoveAbility.cs |
| `TroopAddMoveAbilityByAttribute` | TroopActionBase | `attType`:string=取哪一项属性（command / strength / intellig…<br>`percent`:int?=百分比（5 表示属性值的 5%）<br>`checkLand`:int=作用面：0 陆水都加 / 1 只加陆地 / 2 只加水上<br>`value`:int<br>`kinds`:JArray | 按武将属性折算的移动力加成（兵贵神速：移动力 += 统率 × 5%，向下取整）。 【为什么不能直接用 TroopAddMoveAbility】那个类只接受固定值 value， 而这类设计的效果量随武将属性变化，必须每次属… | TroopAddMoveAbilityByAttribute.cs |
| `TroopAddAttackByAttribute` | TroopActionBase | `attType`:string=取哪一项属性（command / strength / intellig…<br>`percent`:int?=百分比（10 表示属性值的 10%）<br>`checkLand`:int=作用面：0 陆水都加 / 1 只加陆地 / 2 只加水上<br>`value`:int<br>`kinds`:JArray | 按武将属性折算的攻击力加成（例：霸王 —— 攻击力 += 武力 × 10%，向下取整）。 【为什么不能直接用 TroopAddAttack】那个类只接受固定值 value， 而按属性折算的效果量随主将五维变化，必须每次属… | TroopAddAttackByAttribute.cs |
| `TroopAddDefenceByAttribute` | TroopActionBase | `attType`:string=取哪一项属性（command / strength / intellig…<br>`percent`:int?=百分比（10 表示属性值的 10%）<br>`checkLand`:int=作用面：0 陆水都加 / 1 只加陆地 / 2 只加水上<br>`value`:int<br>`kinds`:JArray | 按武将属性折算的防御力加成（例：铁壁 —— 防御力 += 统率 × 10%，向下取整）。 【与 TroopAddAttackByAttribute 的关系】两者同构，只是作用字段不同： 攻击走 landAttack / … | TroopAddDefenceByAttribute.cs |
| `TroopModifyAttributeByCondition` | TroopTroopActionBase | `attr`:string=目标属性： attack（攻击力）/ defence（防御力）/ mov…<br>`mode`:int=计算方式：0 = 加算固定值（默认），1 = 按百分比乘算<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 条件满足时修改部队属性的通用 Action（加算或乘算）。 【为什么需要这个类】大量特技的效果是"满足某前提时攻/防/移动力提高或翻倍"， 例如威震华夏（兵力 &gt; 5000 时防御 +10%）、咆哮（兵力 &lt;… | TroopModifyAttributeByCondition.cs |
| `TroopAddPersonAttribute` | TroopTroopActionBase | `stat`:int=属性：0 统率 / 1 武力 / 2 智力 / 3 政治 / 4 魅力<br>`mode`:int=计算方式：0 加算固定值（默认），1 按百分比乘算<br>`targetType`:int=作用对象：0 仅主将 / 1 本队所有武将（默认）<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 特技五维可逆修正（统率 / 武力 / 智力 / 政治 / 魅力）。 与 TroopModifyAttributeByCondition 的区别：那个改部队的攻击 / 防御 / 移动力，这个改武将个人五维（RawComma… | TroopAddPersonAttribute.cs |
| `FeatureCombatDuelEffect` | TroopActionBase | `resultType`:int=0 仅胜 / 1 仅负 / 2 平 / 3 任意<br>`targetType`:int=0 败方 / 1 胜方 / 2 双方<br>`buffIds`:JArray=BUFF 候选池<br>`buffProbability`:int=BUFF 概率（万分比）<br>`buffTurns`:int=BUFF 持续回合<br>`morale`:int=气力增减<br>`troopsPercent`:int=兵力百分比增减<br>`injure`:int=使目标主将负伤的概率（百分点，0 = 不启用）<br>`injuryLevel`:int=伤病等级（默认 1 = 轻伤）<br>`value`:int<br>`kinds`:JArray | 单挑结算触发的特技效果（统一 CombatContext）。 【验收例】赢单挑后只混乱败军： { "class":"FeatureCombatDuelEffect", "resultType":0, "targetTyp… | FeatureCombatDuelEffect.cs |
| `FeatureCombatDamageEffect` | TroopActionBase | `skillType`:int=0 普攻 / 1 战法 / 2 计策 / 3 任意<br>`targetType`:int=0 目标 / 1 施术者 / 2 双方<br>`selfHealPercent`:int=按本次伤害给施术者回兵的百分比<br>`morale`:int=气力增减<br>`buffIds`:JArray=BUFF 候选池<br>`buffProbability`:int=BUFF 概率（万分比）<br>`buffTurns`:int=BUFF 持续回合<br>`value`:int<br>`kinds`:JArray | 伤害已结算触发的特技效果（统一 CombatContext）。 与 FeatureCombatDuelEffect 的分工：单挑用单挑事件， 这个是普攻 / 战法 / 计策命中并完成伤害结算后的通用入口。 参数：skil… | FeatureCombatDamageEffect.cs |
| `FeatureCombatHitEffect` | TroopActionBase | `skillType`:int=0 普攻 / 1 战法 / 2 计策 / 3 任意<br>`targetType`:int=0 目标 / 1 施术者 / 2 双方<br>`morale`:int=气力增减<br>`troopsPercent`:int=按目标当前兵力百分比增减（负数为扣兵，如 -10 = 扣 10%）<br>`buffIds`:JArray=BUFF 候选池<br>`buffProbability`:int=BUFF 概率（万分比）<br>`buffTurns`:int=BUFF 持续回合<br>`value`:int<br>`kinds`:JArray | 命中触发（伤害结算前）的特技效果，统一 CombatContext。 与 FeatureCombatDamageEffect 的分工：命中只看“打中了没有”， 不依赖伤害数值，适合“命中后概率施加 BUFF / 减气力”… | FeatureCombatHitEffect.cs |
| `FeatureCityWorkBoost` | ActionBase | `jobTypes`:JArray=作用的设施类别（空 = 全部）<br>`speed`:int=速度百分比加成<br>`minTurns`:int=耗时下限（旬） | 内政工作速度加成（循吏 / 内政减费 / 设施专精）。 订阅 GameEvent.OnCityCalculateWorkSpeed，按设施类别与执行人过滤后 修改 CityWorkContext.speedFactor。… | FeatureCityWorkBoost.cs |
| `FeaturePairCommand` | ActionBase | `pairId`:int=引用的成对配置 Id<br>`requireWater`:bool<br>`requireLine`:bool<br>`troopsCost`:int<br>`goldCost`:int<br>`morale`:int<br>`buffIds`:JArray<br>`buffTurns`:int | 成对 / 组合特技的可注册指令（连舟寨、冀雄、车下士这类）。 数据来自 ScenarioCommonData.FeaturePairs（pairId 引用）， 本 Action 只负责：UI 菜单注册 → 条件校验 → … | FeaturePairCommand.cs |
| `PersonAddAttribute` | ActionBase | — | 五维常驻加减（配置声明）。 本类**不做事件订阅**：数值由 PersonPassiveRule.Rebuild 在 特技集合变化时直接扫描 JSON 求值。注册在这里只是为了让 ActionBase.Create 能成… | PersonPassiveExt.cs |
| `PersonAddExpFactor` | ActionBase | — | 经验获取倍率（配置声明）。 JSON 参数：type（0 武将等级经验 / 1 能力经验 / 2 兵种适性经验）、 mode（0 乘算叠加 / 1 直接设值）、value（百分比，100 = 不变，200 = 翻倍）。 … | PersonPassiveExt.cs |
| `PersonAddModifier` | ActionBase | — | 常驻修正包（配置声明）。 JSON 参数：type（见 FeatureModifierType）、value、mode（0 累加 / 1 设值）。 数值由 PersonPassiveRule.Rebuild 统一求值进 … | PersonPassiveExt.cs |
| `PersonMonthlyEffect` | ActionBase | — | 月初（月度）结算效果（配置声明）。 【为什么不在本类里订阅事件】月度效果的结算主体是 FeatureMonthlyEffectSystem：它每月遍历一次在册武将， 保证"人在野外 / 未编队"时也能结算。若在这里订阅 … | PersonPassiveExt.cs |
| `TroopSpreadBuff` | TroopActionBase | `bound`:int=扩散半径<br>`probability`:int=每个目标的命中概率（百分点）<br>`turns`:int=扩散后的持续回合（0 = 沿用）<br>`maxTargets`:int=最多扩散目标数（0 = 不限）<br>`onlyEnemy`:bool?=只扩散给敌军<br>`buffIds`:JArray=只对这些状态 Id 生效（null / 空 = 全部）<br>`value`:int<br>`kinds`:JArray | 状态扩散：本队命中 / 施加某种异常状态后，把它扩散给周围的敌军。 【对应设计条目】煽惑（计略命中后混乱扩散）、疑机（伪报向邻军扩散）、 佯装（状态转嫁）一类"一个人的异常变成一群人的异常"。 【时机】订阅 OnTroo… | TroopSpreadBuff.cs |
| `CityAttackBackEffect` | CityActionBase | `probability`:int=整体触发概率（百分点）<br>`buffTurns`:int=状态持续回合<br>`buffProbability`:int=状态部分的独立概率（百分点）<br>`injure`:int=使攻击方主将负伤的概率（百分点）<br>`injuryLevel`:int=伤病等级<br>`troopsPercent`:int=额外兵力削减百分比<br>`morale`:int=使攻击方气力增减（拒攻 = -12）<br>`fire`:int=点燃攻击方所在格的概率（百分点，0 = 不点火）—— 弩炬<br>`fireTurns`:int=火焰持续回合<br>`oncePerCounter`:bool?=同一次反击只结算一次（避免同城多人持有同一特技时效果叠加）<br>`buffIds`:JArray=追加的状态 Id 列表 | 据点反击的追加效果：反击命中后，按概率给攻击方追加异常状态 / 负伤。 【对应设计条目】拒攻（反击使敌军混乱）、蛮弩（反击使敌将负伤）、 弩炬（反击附带起火 —— 起火部分待补，见类末说明）。 【时机】订阅 OnBuil… | CityAttackBackEffect.cs |
| `TroopAssassinate` | TroopActionBase | `trigger`:int=触发点：0 单挑胜 / 1 命中 / 2 击破 / 3 部队回合开始<br>`probability`:int=基础触发概率（百分点）<br>`bound`:int=回合开始的扫描半径<br>`statType`:int=比较属性：0 统率 / 1 武力<br>`statBelow`:int=只对属性低于该值的目标生效（0 = 不限）<br>`statDiffBonus`:int=每 1 点属性差追加的概率（百分点）<br>`maxProbability`:int=概率上限<br>`endanger`:bool=true = 只使其濒危（不致死）<br>`requireInjured`:bool=要求目标主将已负伤<br>`minInjury`:int=要求的最低伤病等级<br>`requireStateFlag`:int=要求目标部队带有指定状态位（TroopStateFlag 的枚举值，0 …<br>`maxUses`:int=本场最多触发次数（0 = 不限）<br>`value`:int<br>`kinds`:JArray | 刺杀 / 斩杀 / 濒危：按概率直接让目标主将负危或战死。 【对应设计条目】 · 剑侠（回合开始，相邻敌军中武力最低的主将，成功率随武力差 1%~20%）； · 伏锋（回合开始，相邻敌军武力低于阈值 → 10% 濒危 /… | TroopAssassinate.cs |
| `TroopTurnEndSabotage` | TroopActionBase | `probability`:int=每个目标的命中概率（百分点）<br>`bound`:int=扫描半径<br>`durabilityReduce`:int=耐久削减量<br>`securityReduce`:int=治安削减量<br>`onlyUnacted`:bool?=要求本回合未行动<br>`maxTargets`:int=每回合最多命中目标数（0 = 不限）<br>`value`:int<br>`kinds`:JArray | 回合结束的破坏工作：本部队**本回合未行动**时，对相邻敌方据点削减耐久 / 治安。 【对应设计条目】破绽（未行动 → 相邻耐久未满的敌据点各 33% 掉 200 耐久， 最低保留 1 点）、潜入（未行动 → 相邻治安未… | TroopTurnEndSabotage.cs |
| `CityProductGainMonthly` | CityActionBase | `storeKind`:int=兵装种类（ItemStoreKindType）<br>`mode`:int=计算方式：0 固定 / 1 政治 × value / 2 现有库存按百分…<br>`value`:int=数值<br>`capByLimit`:bool?=是否按仓库上限截断<br>`oncePerCity`:bool=同城同特技每月只结算一次<br>`condition`:JObject=可选的额外条件 | 据点每月兵装 / 军马产出。 【对应设计条目】良工（每月政治×5 的枪 / 戟 / 弩）、马政（每月政治×5 匹军马）、 亲羌 / 绥乌（马匹产量翻倍）、亲夷 / 绥蛮（戟 / 枪产量翻倍）、王佐（参与生产时产量×2）。… | CityGovernanceExt.cs |
| `CitySearchingExtraEffect` | CityActionBase | `probability`:int=触发概率（万分比）<br>`gold`:int=额外资金<br>`food`:int=额外兵粮<br>`security`:int=治安增减<br>`troops`:int=守军增减<br>`troopsByGlamour`:int=按魅力折算的守军增量系数<br>`loyalty`:int=执行者忠诚增减<br>`actionPoint`:int=军团行动力增减<br>`techniquePoint`:int=势力技巧点 | 搜索额外奖励。 【对应设计条目】得财（50% 额外 50 金）、察弊 / 横暴（50% 治安 ±3）、 苛敛（50% 50 金 + 150 粮，治安 -3）、抚众（33% 按魅力加兵）、 营私（33% 自身忠诚 -3）、… | CityGovernanceExt.cs |
| `TroopAuraAttribute` | TroopTroopActionBase | `bound`:int=光环半径（格）<br>`targetType`:int=作用对象：0 己方（含自己，默认）/ 1 敌方 / 2 全部<br>`attr`:string=目标属性：attack / defence / moveAbility …<br>`mode`:int=计算方式：0 = 加算固定值（默认），1 = 按百分比乘算；foodCo…<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 特技范围属性加成（以我方部队为圆心，按格数影响范围内部队的属性）。 【与 AuraActionBase 的分工】AuraActionBase 走 AuraManager， 只支持攻击 / 防御两项，且没有 conditi… | TroopAuraAttribute.cs |
| `TroopAuraDamageReduce` | TroopTroopActionBase | `bound`:int=光环半径（格）<br>`targetType`:int=作用对象：0 己方（含自己，默认）/ 1 敌方 / 2 全部<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 特技范围减伤（以拥有者部队为圆心，半径内符合条件的部队受到的伤害按百分比降低）。 【用途】干城（三格内己方/联盟部队减伤 7%）、义勇军（周围部队减伤）、 列阵（相邻友军减伤）等"范围内友军更耐打"的设计。 这类效果改的… | TroopAuraDamageReduce.cs |
| `TroopSetFoodCost` | TroopTroopActionBase | `value`<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`kinds`:JArray | 设置本部队的粮耗倍率（百分比）。 【用途】辟谷奇兵（部队不消耗粮食，value = 0）、军屯（在港口/关口的部队不耗粮， 配 condition 判定据点类型）、节用（内政与部队建筑资金/粮耗减半）。 【挂载口径】写 … | TroopSetFoodCost.cs |
| `TroopTurnDrainTroops` | TroopTroopActionBase | `bound`:int=作用半径（格），配置 0 时按 1 处理<br>`mode`:int=0 抽取敌军 / 1 恢复友军<br>`percent`:int?=按基数的百分比折算抽取量（基数由 baseSource 决定）<br>`baseSource`:int=抽取基数来源：0 = 主将魅力 × percent%（旧口径，兼容既有配…<br>`maxPerTurn`:int=单回合单个目标的兵力上限（0 表示不限制）<br>`divByTargetCount`:int?=1 = 目标越多单体越少（默认）/ 0 = 每个目标都用全额<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 回合开始时对范围内部队转移兵力（攻心 / 轮回一类效果的通用实现）。 【两种模式】 · mode = 0 抽取（攻心）：把半径内敌军的兵力按配置比例转给自己； · mode = 1 恢复（轮回）：给半径内友军补充兵力，数… | TroopTurnDrainTroops.cs |
| `TroopConvertTroopsToFood` | TroopTroopActionBase | `cutPerTurn`:int?=每回合转换掉的兵力<br>`foodPerTroop`:int?=每 1 名士兵转换出的粮食<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 每回合把一部分兵力转换为随军粮食（脯粮一类"以兵换粮"的效果）。 【为什么挂在回合开始】转换会真实改动兵力，若挂在属性重算上， 一次界面刷新可能触发多次重算，等于按帧扣兵。 GameEvent.OnTroopTurnSt… | TroopConvertTroopsToFood.cs |
| `TroopPreventBuff` | TroopTroopActionBase | `buffIds`:JArray=要免疫的 Buff Id 列表；null 表示不按 Id 限定<br>`buffKinds`:JArray=要免疫的 Buff 类别列表；null 表示不按类别限定<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 状态免疫：否决施加到本部队身上的 Buff（八阵"不受异常状态"、虎喝的抗性等）。 【挂载点】GameEvent.OnTroopCheckBuff，由 BuffManager.AddBuff 在 真正创建 BuffIns… | TroopPreventBuff.cs |
| `TroopPreventSkillOffset` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 战法位移免疫：否决本方部队被敌方战法推走（铁壁"不会被敌方战法位移"）。 【挂载点】GameEvent.OnTroopCheckSkillOffset，由 SkillInstance.DoOffset 在真正改写格子之前… | TroopPreventSkillOffset.cs |
| `TroopChangeDamageByDirection` | TroopTroopActionBase | `position`:int=生效方位：0 正面 / 1 侧面 / 2 背面<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 按受击方位修正伤害（正合：正面 -30% / 侧面 -15%；奇袭：背面 +30% / 侧面 +15%）。 【方位怎么定】以被攻击部队的正面朝向（Troop.faceDx / Troop.faceDy， 由 Troop.… | TroopChangeDamageByDirection.cs |
| `TroopAddDamageByMoveDistance` | TroopTroopActionBase | `percentPerCell`:int?=每移动一格增加的伤害百分点<br>`maxDistance`:int=计入的格数上限（0 = 不封顶）<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 按本回合行军距离增加伤害（冲锋 / 突击一类"跑得越远打得越狠"的效果）。 【距离从哪来】Troop.moveDistanceThisTurn：由 Troop.UpdateCell 每换一格 +1、OnForceTurn… | TroopAddDamageByMoveDistance.cs |
| `TroopDamageByCondition` | TroopTroopActionBase | `kind`:int=条件类型：0 属性差 / 1 目标已负伤 / 2 相邻敌军数<br>`statType`:int=比较属性：0 统率 / 1 武力<br>`perUnit`:int=每单位加成（百分点）<br>`maxBonus`:int=加成上限（百分点）<br>`atkBack`<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 复合条件伤害：按"属性差 / 目标受伤 / 相邻敌军数"派生的百分比加成或减伤。 【对应设计条目】乘险（按双方统率差增伤）、久御（对已受伤目标增伤）、 叠锋（按相邻敌军数量增伤）一类"不是固定 +X%，而是随局势变化的公… | TroopDamageByCondition.cs |
| `TroopDamageAddByTerritory` | TroopTroopActionBase | `attackFactor`:int=附加伤害 = 本队攻击力 × 该倍数（默认 3，对齐设计原文"攻击力三倍…<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 领地内物理攻击附加固定伤害（汉土特技 0.4.22 —— 55459 乘险）。 【设计原文】在所属势力领地作战时，每次物理攻击增加本队攻击力三倍的伤害。 【为什么不新开事件】沿用官方 OnTroopChangeTroop… | TroopDamageAddByTerritory.cs |
| `TroopDamageByComboSameTarget` | TroopTroopActionBase | `perHit`:int=每多连续攻击一次提高的百分点（默认 15）<br>`maxBonus`=加成上限（百分点，默认 45）；hasMaxBonus = false …<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 连续攻击同一目标递增伤害（汉土特技 0.4.22 —— 55559 叠锋）。 【设计原文】连续物理攻击同一支敌军，每次伤害比基础提高 15%，最大 45%； 改打其他部队重新累计。 【为什么不新开事件】沿用官方 OnTr… | TroopDamageByComboSameTarget.cs |
| `TroopDamageReduceByHurtStack` | TroopTroopActionBase | `perHit`:int=每层减伤百分点（默认 2）<br>`maxStack`=最大层数（默认 10，即 20% 减伤）<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 受击累计物理减伤（汉土特技 0.4.22 —— 55555 久御）。 【设计原文】每受到一次敌军物理攻击，获得 2% 物理减伤，最高 20%。 【为什么不新开事件】沿用官方 OnTroopChangeTroops： 累计… | TroopDamageReduceByHurtStack.cs |
| `TroopDamageReduceByNearEnemy` | TroopTroopActionBase | `radius`:int=统计半径（默认 3 格）<br>`perEnemy`:int=每支敌军提供的减伤百分点（默认 5）<br>`maxBonus`=减伤上限（百分点，默认 30）<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 被围减伤（汉土特技 0.4.22 —— 55416 无畏）。 【设计原文】部队回合开始时统计三格内敌军，每支使本部队受到的物理伤害降低 5%， 最多降低 30%，下次本部队回合开始时重算。 【为什么不新开事件】统计挂在官… | TroopDamageReduceByNearEnemy.cs |
| `TroopAddDamageByAroundEnemy` | TroopTroopActionBase | `radius`:int=统计半径（默认 2 格）<br>`damagePerEnemy`=每支敌军附加的固定伤害（默认 50）<br>`moralePerEnemy`=每支敌军回复的气力（默认 5）<br>`multiTarget`=伤害的作用目标数：0 首个结算目标（缺省）/ 1 每个目标 / 2 仅主…<br>`moraleMultiTarget`=回气的作用目标数：取值同上；缺键时在 Init 里跟随 multiTar…<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 按周围敌军数量附加伤害与回气（汉土特技 0.4.22 —— 30137 长驱策）。 【设计原文】攻击敌军时，回复 2 格范围内敌部队数 ×5 的气力， 并额外造成敌部队数 ×50 的伤害。 【为什么不做成条件】现有 Tr… | TroopAddDamageByAroundEnemy.cs |
| `TroopGuardPerson` | TroopTroopActionBase | `bound`:int?=护卫半径（格）；0 表示只护卫同队（此时等同于无条件免疫，一般不用）<br>`level`:int?=承担时主将加重的伤病等级（1 轻伤 / 2 中伤 / 3 重伤）<br>`preventDeath`:int?=1 = 战死也改为承担（默认）/ 0 = 只承担负伤<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 护卫（承担型）：半径内友军武将的负伤 / 战死由本部队主将承担。 【与 TroopPreventPersonInjury 的区别】那个是"本部队武将不会负伤"（无条件免疫，没有代价）； 本类是"友军受伤改由我承担" ——… | TroopGuardPerson.cs |
| `CityReduceDurabilityDamage` | CityActionBase | `value`:int=减伤百分比（30 表示耐久伤害 -30%）<br>`condition`:JObject=可选附加条件（走 CityConditionDatabase 语义的通用… | 城池耐久伤害减免（坚城 / 固守 / 郝昭固守一类"城池更耐打"的效果）。 【挂载点】GameEvent.OnBuildingCheckDurabilityDamage， 由 BuildingBase.ChangeDur… | CityReduceDurabilityDamage.cs |
| `CityKeepBuildingsOnFall` | TroopTroopActionBase | `keepAll`:int=1 = 全部保留（优先于 addCount）<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 城陷时保留更多内政设施（安民「占领城池保留建筑」）。 【挂载点】GameEvent.OnCityCalculateBuildingKeepCount， 由 City.OnFall 在计算"攻方主将魅力 / 20"的保留名… | CityKeepBuildingsOnFall.cs |
| `TroopAddMaxTroops` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 提高本部队的带兵上限（附众：部队带兵上限 +3000）。 【与 ForceTroopMaxTroop 的区别】那个是势力级技巧，走 OnTroopCalculateMaxTroops 给全势力部队加成； 本类挂在部队上（… | TroopAddMaxTroops.cs |
| `CityAddPersonExp` | CityActionBase | `value`:int | 所在城市的在册武将每回合获得经验（劝学）。 【口径】遍历 City.allPersons（所属关系），不是 freePersons（待命关系）： 出征在外、寄寓在野的武将不算"所在城市将领"，与设计稿的"所在城市将领经验… | CityAddPersonExp.cs |
| `PersonImproveRecruitProbability` | PersonActionBase | `value`:int=修正量（百分点或百分比，取决于 mode）<br>`mode`:int=0 加算百分点 / 1 按百分比缩放<br>`condition`:JObject=可选附加条件 | 提高登用武将的成功率（伯乐「登庸成功率 +30%」、蜀相「人事成功率加倍」、论客等）。 【挂载点】GameEvent.OnPersonRecruitProbability， 由 GameFormula.RecruitPe… | PersonImproveRecruitProbability.cs |
| `TroopIgnoreBuildingAttackBack` | TroopActionBase | `value`:int<br>`kinds`:JArray | 攻城时不受到据点反击（先登）。 【与 BuildingBaseAttackBack 的区别】那个是势力级（`ForceBuildingActionBase`）， 从**据点拥有方**改"据点反击伤害"，全势力所有据点一起… | TroopIgnoreBuildingAttackBack.cs |
| `TroopChargeAttack` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 蓄力：本回合未移动，则下回合的**首次攻击**伤害提升（蓄力：每回合未移动，下回合首击 +10%）。 【状态机】用 Troop.chargeState 三态推进，避免在属性重算里判断"有没有移动过" （属性重算与移动无关… | TroopChargeAttack.cs |
| `ForceAddPersonLoyaltyMonthly` | ForceActionBase | `value`:int<br>`max`:int? | 仁德：每月自动提升本势力所有武将的忠诚（每月 +1）。 【挂载点】GameEvent.OnMonthStart，全局每月派发一次（`Scenario`）。 本类只处理自己绑定的势力，别的势力不受影响。 【为什么不遍历部队… | ForceAddPersonLoyaltyMonthly.cs |
| `TroopChangeTroopType` | TroopActionBase | `leaderOnly`:int=是否仅主将生效（1 = 副将不触发）<br>`value`:int<br>`kinds`:JArray | 兵种替换：把部队的兵种按配置映射换成另一个（特殊兵 / 兵圣）。 【水陆分开配】一支部队同时拥有陆战兵种（Troop.LandTroopType）与 水战兵种（Troop.WaterTroopType），两者互相独立。 … | TroopChangeTroopType.cs |
| `PersonAddLifeYear` | PersonActionBase | `years`:int=延长的年数<br>`itemId`:int?=监听的物品 Id（可由参数显式指定，缺省取装配宿主道具 Id） | 一次性消耗品：授予后延长武将寿命并让道具本身消失（万寿果：武将死亡年 +10）。 【装配方式】配在 ItemType.actionEntities 里，由 Person.InitPersonActions → Equip… | PersonAddLifeYear.cs |
| `TroopAddSkill` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 往部队的战法列表里追加一个战法。 接入事件：OnTroopBeforeCalculateAttribute（属性重算前），重复追加同一战法会被跳过。 参数：value 为战法 Id。 | TroopAddSkill.cs |
| `TroopReplaceSkill` | ForceTroopActionBase | `srcSkillId`:int<br>`value`:int<br>`kinds`:JArray | 某兵种战法替换成新战法 p1:兵种kind (0全兵种全地形 -1陆地 -2水上) p2:原技能id p3:目标技能id value: 技能id kinds: 兵种类型 srcSkillId: 被替换技能id 接入事件：… | TroopReplaceSkill.cs |
| `TroopSkillCalculateCritical` | TroopTroopActionBase | `selfIsTarget`:bool=自己是否是目标<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 战法会心率修正（value 为百分比点数）。 接入事件：\|value\| >= 100 时订阅 OnTroopBeforeCalculateSkillCritical（计算前覆盖）， 否则订阅 OnTroopAfter… | TroopSkillCalculateCritical.cs |
| `TroopSkillCalculateSuccess` | TroopTroopActionBase | `selfIsTarget`:bool=自己是否是目标<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 战法成功率修正（value 为百分比点数）。 接入事件：value >= 100 时订阅 OnTroopBeforeCalculateSkillSuccess（可在计算前直接顶成必中）， 否则订阅 OnTroopAfte… | TroopSkillCalculateSuccess.cs |
| `TroopSkillCalculateAttackBack` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 反击伤害修正（value 为百分比，乘法：100 表示不变）。 接入事件：OnTroopCalculateAttackBack（反击伤害计算时），作用对象为受击方。 | TroopSkillCalculateAttackBack.cs |
| `BuildingAddBuff` | BuildingActionBase | `value`:int=BUFF 的 Id<br>`counter`:int=BUFF 持续回合数<br>`bound`:int=生效范围（格），-1 表示使用建筑自身的 effectCells | 建筑回合开始时，给范围内的部队附加 BUFF。 接入事件：OnBuildingTurnStart（建筑回合开始，且建筑必须已完工）。 参数： value BUFF 的 Id counter BUFF 持续回合数 boun… | BuildingAddBuff.cs |
| `BuildingImproveFoodGain` | BuildingActionBase | `value`:int=提升系数（百分比）<br>`bound`:int=生效范围 0：该城市全局 1：周围一圈<br>`kinds`:JArray=有效kind类型合集 | 计算建筑的粮食产量，并提升系数 value:提升系数（百分比） kinds：有效kind类型合集 bound: 生效范围 0：该城市全局 1：周围一圈 接入事件：OnBuildingCalculateFoodGain | BuildingImproveFoodGain.cs |
| `BuildingImproveGoldGain` | BuildingActionBase | `value`:int=提升系数（百分比）<br>`bound`:int=生效范围 0：该城市全局 1：周围一圈<br>`kinds`:JArray=有效kind类型合集 | 计算建筑的资金产量，并提升系数 value:提升系数（百分比） kinds：有效kind类型合集 bound: 生效范围 0：该城市全局 1：周围一圈 接入事件：OnBuildingCalculateGoldGain | BuildingImproveGoldGain.cs |
| `BuildingImproveFoodGainByCityTroops` | BuildingActionBase | `value`:int<br>`minTroops`:int<br>`maxTroops`:int | 根据所属城市的士兵数量来增加粮食产量 minTroops : 最小士兵数，低于此数量按此数量计算 maxTroops : 最大士兵数，高于此数量按此数量计算 value : 最大倍率 接入事件：OnBuildingCal… | BuildingImproveFoodGainByCityTroops.cs |
| `BuildingImproveTroopAttack` | BuildingImproveBase | `value`:int=提升值（具体含义由子类决定）<br>`bound`:int=生效范围（格）<br>`targetType`:int?=作用对象范围：0 己方 / 1 敌人 / 2 所有<br>`tartgetType`:int? | 提升范围内部队的攻击力 value:提升值 bound: 生效范围 targetType: 作用目标范围, 0己方 1敌人 2所有 接入事件：无（容器触发）——由所在「触发器 + 效果」容器的触发器决定时机，单独挂载不生… | BuildingImproveTroopAttack.cs |
| `BuildingImproveTroopDefence` | BuildingImproveBase | `value`:int=提升值（具体含义由子类决定）<br>`bound`:int=生效范围（格）<br>`targetType`:int?=作用对象范围：0 己方 / 1 敌人 / 2 所有<br>`tartgetType`:int? | 提升范围内部队的防御力 value:提升值 bound: 生效范围 targetType: 作用目标范围, 0己方 1敌人 2所有 接入事件：无（容器触发）——由所在「触发器 + 效果」容器的触发器决定时机，单独挂载不生… | BuildingImproveTroopDefence.cs |
| `BuildingAddTroopMorale` | BuildingActionBase | `value`:int=恢复的气力值<br>`bound`:int=生效范围（格），-1 表示使用建筑自身的 effectCells<br>`targetType`:int?=作用对象范围：0 己方 / 1 敌人 / 2 所有<br>`tartgetType`:int? | 建筑回合结束时，给范围内的部队恢复气力。 接入事件：OnBuildingTurnEnd（建筑回合结束，且建筑必须已完工）。 参数： value 恢复的气力值 bound 生效范围（格），-1 表示使用建筑自身的 effe… | BuildingAddTroopMorale.cs |
| `BuildingAura` | AuraActionBase | `value`:int=光环数值<br>`bound`:int=光环半径（格）<br>`auraType`:int=作用属性： 0 攻击 / 1 防御 / 2 战法会心率 / 3 暴击倍率…<br>`targetType`:int=作用对象（0 己方 / 1 敌方 / 2 所有）<br>`stackMode`:int=叠加规则（0 取最大 / 1 累加）<br>`turns`:int=持续回合数（放火 / BUFF 用，默认 3）<br>`probability`:int=触发概率（万分比，BUFF 用，默认 10000 = 必中）<br>`buffIds`:JArray=BUFF 候选池（auraType = 27 时随机取一个；auraTy…<br>`buffKinds`:JArray=BUFF 类别池（auraType = 35 时按 Buff.kind … | 建筑光环：以建筑中心格为中心，给半径内的部队提供常驻加成。 与 BuildingImproveTroopAttack / BuildingImproveTroopDefence 的区别： · 那两个是"按属性写死"的历史… | BuildingAura.cs |
| `BuildingFeatureResourceIncome` | BuildingActionBase | `resourceType`:int<br>`value`:int<br>`intervalTurns`:int<br>`durationTurns`:int | 建筑特色：每 N 回合额外增加一次资源收入。 JSON 参数（actionEntities 内）： resourceType : 0 金 / 1 粮 / 2 技巧点 value : 每次增加量 intervalTurns… | BuildingFeatureResourceIncome.cs |
| `BuildingFeatureItemIncome` | BuildingActionBase | `itemTypeId`:int<br>`value`:int<br>`intervalTurns`:int<br>`durationTurns`:int | 建筑特色：每 N 回合额外增加一次道具收入。 JSON 参数（actionEntities 内）： itemTypeId : 道具类型 Id（Data/Common/ItemTypes.json 的 Id） value … | BuildingFeatureItemIncome.cs |
| `BuildingFeatureCityGoldHarvest` | BuildingFeatureCityActionBase | `value`:int=配置数值（含义由子类决定）<br>`targetType`:int?<br>`tartgetType`:int? | 建筑特色：提高所属城池的资金收入（value 为百分比，100 = 不变）。 接入事件：OnCityCalculateGoldHarvest。 | BuildingFeatureCityEffects.cs |
| `BuildingFeatureCityFoodHarvest` | BuildingFeatureCityActionBase | `value`:int=配置数值（含义由子类决定）<br>`targetType`:int?<br>`tartgetType`:int? | 建筑特色：提高所属城池的粮食收入（value 为百分比，100 = 不变）。 接入事件：OnCityCalculateFoodHarvest。 | BuildingFeatureCityEffects.cs |
| `BuildingFeatureCityFoodCost` | BuildingFeatureCityActionBase | `value`:int=配置数值（含义由子类决定）<br>`targetType`:int?<br>`tartgetType`:int? | 建筑特色：降低所属城池的粮食消耗（value 为减免百分比，0~100）。 接入事件：OnCityCalculateFoodCost。 | BuildingFeatureCityEffects.cs |
| `BuildingFeatureCityWorkSpeed` | BuildingFeatureCityActionBase | `value`:int=配置数值（含义由子类决定）<br>`targetType`:int?<br>`tartgetType`:int? | 建筑特色：提高所属城池的内政工作速度（value 为百分比，100 = 不变）。 接入事件：OnCityCalculateWorkSpeed。 | BuildingFeatureCityEffects.cs |
| `BuildingFeatureCityResearchCost` | BuildingFeatureCityActionBase | `value`:int=配置数值（含义由子类决定）<br>`targetType`:int?<br>`tartgetType`:int? | 建筑特色：降低所属城池的研究资金消耗（value 为百分比，80 = 八折）。 接入事件：OnCityResearchCost。 | BuildingFeatureCityEffects.cs |
| `BuildingFeatureCitySearching` | BuildingFeatureCityActionBase | `value`:int=配置数值（含义由子类决定）<br>`targetType`:int?<br>`tartgetType`:int? | 建筑特色：提高所属城池的人才探索成功率（value 为百分比，100 = 不变）。 接入事件：OnCityJobSearchingWild。 | BuildingFeatureCityEffects.cs |
| `BuildingFeatureCityDurabilityLimit` | BuildingFeatureCityActionBase | `value`:int=配置数值（含义由子类决定）<br>`targetType`:int?<br>`tartgetType`:int? | 建筑特色：提高所属城池的耐久上限（value 为绝对值）。 接入事件：OnCityCalculateMaxDurability。 | BuildingFeatureCityEffects.cs |
| `BuildingFeatureCityDurabilityRecover` | BuildingFeatureCityActionBase | `value`:int=配置数值（含义由子类决定）<br>`targetType`:int?<br>`tartgetType`:int? | 建筑特色：提高所属城池每回合的耐久自然回复量（value 为百分比，100 = 不变）。 接入事件：OnCityCalculateDurabilityRecover。 | BuildingFeatureCityEffects.cs |
| `BuildingFeatureCityDurabilityReduce` | BuildingFeatureCityActionBase | `value`:int=配置数值（含义由子类决定）<br>`targetType`:int?<br>`tartgetType`:int? | 建筑特色：降低所属城池受到的耐久伤害（value 为减免百分比，0~100）。 接入事件：OnBuildingCheckDurabilityDamage。 | BuildingFeatureCityEffects.cs |
| `BuildingFeatureCityTroopsLimit` | BuildingFeatureCityActionBase | `value`:int=配置数值（含义由子类决定）<br>`targetType`:int?<br>`tartgetType`:int? | 建筑特色：提高所属城池的驻军兵力上限（value 为绝对值）。 接入事件：OnCityCalculateMaxTroops。 | BuildingFeatureCityEffects.cs |
| `BuildingFeatureCitySecurity` | BuildingFeatureCityActionBase | `value`:int=配置数值（含义由子类决定）<br>`targetType`:int?<br>`tartgetType`:int? | 建筑特色：调整所属城池每月的治安变化（value 为绝对值，直接加到变化量上； 每月基础变化通常为负，填正数可减缓下降）。 接入事件：OnCitySecurityChangeOnMonthStart。 | BuildingFeatureCityEffects.cs |
| `BuildingFeatureCityPopulation` | BuildingFeatureCityActionBase | `scope`:int<br>`value`:int=配置数值（含义由子类决定）<br>`targetType`:int?<br>`tartgetType`:int? | 建筑特色：提高人口增长（value 为百分比，100 = 不变）。 接入事件：OnBuildingCalculatePopulationGain。 参数 scope：0 = 仅宿主建筑（默认），1 = 宿主所在城的全部建… | BuildingFeatureCityEffects.cs |
| `BuildingFeatureCityProduct` | BuildingFeatureCityActionBase | `scope`:int<br>`value`:int=配置数值（含义由子类决定）<br>`targetType`:int?<br>`tartgetType`:int? | 建筑特色：提高建筑产出（value 为百分比，100 = 不变）。 接入事件：OnBuildingCalculateProduct。 参数 scope：0 = 仅宿主建筑（默认），1 = 宿主所在城的全部建筑。 | BuildingFeatureCityEffects.cs |
| `BuildingFeatureProductBoost` | BuildingFeatureCityActionBase | `scope`:int<br>`storeKind`:int?<br>`itemTypeId`:int<br>`value`:int=配置数值（含义由子类决定） | 建筑特色：提升建筑生产某类兵装时的产出数量。 JSON 参数： itemTypeId : 目标兵装 Id（Data/Common/ItemTypes.json）；0 = 所有兵装 storeKind : 也可直接指定存储… | BuildingFeatureCityEffects.cs |
| `BuildingTriggerAction` | BuildingActionBase | `targetType`:int?<br>`tartgetType`:int? | 建筑触发器容器：triggerList 决定触发时机，actionList 内的效果在该时机依次执行。 与部队版（TroopTriggerAction）共用 ActionContainer，区别只是宿主对象是建筑， 因此… | BuildingTriggerAction.cs |
| `CityTriggerAction` | CityActionBase | — | 城市触发器容器：triggerList 决定触发时机，actionList 内的效果在该时机依次执行。 与部队版（TroopTriggerAction）共用 ActionContainer，宿主对象是城市。 可用触发器：… | CityTriggerAction.cs |
| `ForceTriggerAction` | ForceActionBase | — | 势力触发器容器：triggerList 决定触发时机，actionList 内的效果在该时机依次执行。 与部队 / 建筑 / 城市版共用 ActionContainer，宿主是势力（技法装配）。 可用触发器：Trigge… | ForceTriggerAction.cs |
| `TroopAura` | AuraActionBase | `value`:int=光环数值<br>`bound`:int=光环半径（格）<br>`auraType`:int=作用属性： 0 攻击 / 1 防御 / 2 战法会心率 / 3 暴击倍率…<br>`targetType`:int=作用对象（0 己方 / 1 敌方 / 2 所有）<br>`stackMode`:int=叠加规则（0 取最大 / 1 累加）<br>`turns`:int=持续回合数（放火 / BUFF 用，默认 3）<br>`probability`:int=触发概率（万分比，BUFF 用，默认 10000 = 必中）<br>`buffIds`:JArray=BUFF 候选池（auraType = 27 时随机取一个；auraTy…<br>`buffKinds`:JArray=BUFF 类别池（auraType = 35 时按 Buff.kind … | 部队光环：以该部队所在格子为中心，给半径内的部队提供常驻加成。 光环跟着部队移动：部队每走一步都会整体重算覆盖范围（旧位置失去、新位置获得）。 参数： value 光环数值（可为负，负数即减益光环） bound 光环半径… | TroopAura.cs |
| `CityImproveJobResult` | CityActionBase | `value`:int=提升百分比<br>`jobIds`:JArray=工作ID集合 | 提高城市工作产出（value 为百分比，jobIds 限定生效的工作类型）。 接入事件：OnCityJobResult（城市工作产出结算时）。 | CityImproveJobResult.cs |
| `CityImproveFoodHarvest` | CityActionBase | `value`:int=提升百分比 | 提高城市粮食收入系数（value 为百分比）。 接入事件：OnCityCalculateFoodHarvest（城市粮食收入计算时）。 | CityImproveFoodHarvest.cs |
| `CityImproveGoldHarvest` | CityActionBase | `value`:int=提升百分比 | 提高城市资金收入系数（value 为百分比）。 接入事件：OnCityCalculateGoldHarvest（城市资金收入计算时）。 | CityImproveGoldHarvest.cs |
| `CityGoldHarvestEveryTurn` | CityActionBase | `value`:int=提升百分比 | 让城市每回合额外获得资金（征税类效果）。 接入事件：OnCityGainGoldHarvest（把常规资金收入按 value 缩放） + OnCityTurnStart（月内按天补充）。 | CityGoldHarvestEveryTurn.cs |
| `CityFoodHarvestEveryMonth` | CityActionBase | `value`:int=提升百分比 | 让城市每月额外获得粮食（征税 / 屯田类效果的粮食版）。 接入事件：OnCityGainFoodHarvest（把常规粮食收入按 value 缩放） + OnCityMonthStart（月初跨季时再补发一次）。 | CityFoodHarvestEveryMonth.cs |
| `CityImproveJobCounterResult` | CityActionBase | `value`:int<br>`jobIds`:JArray | 缩短城市工作工期（value 为百分比，jobIds 限定生效的工作类型）。 接入事件：OnCityJobCounterResult（城市工作工期计数结算时）。 | CityImproveJobCounterResult.cs |
| `TroopIgnoreZOC` | TroopActionBase | `value`:int<br>`kinds`:JArray | 部队忽略 ZOC（区域控制），无参数。 接入事件：OnTroopCalculateAttribute（属性重算时写入标记，供移动判定读取）。 | TroopIgnoreZOC.cs |
| `TroopTriggerAction` | TroopActionBase | `condition`:JObject=容器级条件（可选）。 【为什么放在容器上】容器内的子效果（TroopCh…<br>`value`:int<br>`kinds`:JArray | 部队触发器容器：triggerList 决定触发时机，actionList 内的效果在该时机依次执行。 子效果自身不订阅任何事件，单独挂在特技 / 技法上不会生效。 装配逻辑已抽到 ActionContainer，建筑 … | TroopTriggerAction.cs |
| `TroopChangeMorale` | TroopActionBase | `targetType`:int<br>`isDefender`:bool<br>`value`:int<br>`kinds`:JArray | 在触发瞬间增减部队气力（容器触发）。 必须放进「触发器 + 效果」容器的 actionList 内；自身不订阅事件。 参数：value 气力变化值；targetType 0 行动方 / 1 目标方； isDefender… | TroopChangeMorale.cs |
| `TroopComboAttack` | TroopActionBase | `condition`:JObject<br>`comboCondition`:JObject<br>`count`:int<br>`value`:int<br>`kinds`:JArray | 战法额外释放连击（容器触发）。 必须放进「触发器 + 效果」容器的 actionList 内；自身不订阅事件。 参数：count 额外释放次数；value 连击时使用的战法 Id（留空则用原战法）； condition … | TroopComboAttack.cs |
| `TroopAssistAttack` | TroopActionBase | `value`:int<br>`kinds`:JArray | 辅佐能力: 由"辅佐"特性(Features.json)通过 actionEntities 挂载。 只要部队的 actionList 中存在本 Action, 即代表该部队(Leader/Member1/Member2 … | TroopAssistAttack.cs |
| `TroopRecure` | TroopActionBase | `percent`:int=恢复百分比,恢复兵力 = 事件数值 × percent / 100<br>`targetType`:int=恢复对象(判断敌我), 0 己方(触发事件的部队) 1 敌方(事件的目标…<br>`value`:int<br>`kinds`:JArray | 部队恢复：在配置的事件发生时，按百分比把事件数值(如战法造成的伤害)转换成兵力补回部队。 percent：恢复百分比, 恢复兵力 = 事件数值 × percent / 100 targetType：恢复对象(判断敌我),… | TroopRecure.cs |
| `TroopSetFireDamage` | TroopActionBase | `value`:int<br>`kinds`:JArray | 设定火焰伤害数值（覆盖）。 接入事件：OnFireAdd（火焰生成时），实际伤害 = 剧本 baseFireDamage × value / 10000， 即 value = 10000 表示一倍基础火焰伤害，20000… | TroopSetFireDamage.cs |
| `TroopIgnoreFire` | TroopActionBase | `value`:int<br>`kinds`:JArray | 部队免疫火焰伤害，无参数。 接入事件：OnTroopCalculateAttribute（属性重算时写入标记，供火焰结算读取）。 | TroopIgnoreFire.cs |
| `TroopImproveSkillSuccess` | TroopTroopActionBase | `selfIsTarget`:bool=自己是否是目标<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 某兵种类型战法的成功率增加(百分比,乘法) value:增加值（百分比） kinds： 兵种类型 checkLand： 0:只检查kinds 1:只对landType检查kinds，2只对waterType检查kinds… | TroopImproveSkillSuccess.cs |
| `TroopChangeSkillCost` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 按绝对值增减战法的气力消耗（加法，value 可为负）。 接入事件：OnTroopCalculateAttribute（部队属性重算时）。 与 TroopSetSkillCost（直接覆盖为固定值）区分。 | TroopChangeSkillCost.cs |
| `TroopChangeSkillSpellRange` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 在战法模板施放距离的基础上再追加 value 层（每层 +1 格）。 接入事件：OnTroopCalculateAttribute（部队属性重算时）。 与 TroopAddSkillSpellRange 的效果基本一致（… | TroopChangeSkillSpellRange.cs |
| `TroopSetSkillCost` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 把战法的气力消耗直接设为 value（覆盖）。 接入事件：OnTroopCalculateAttribute（部队属性重算时）。 与 TroopChangeSkillCost（按绝对值增减）区分。 | TroopSetSkillCost.cs |
| `TroopChangeDamage` | TroopTroopActionBase | `atkBack`<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 按百分比增减本次兵力变化量（value 可为负）。 接入事件：OnTroopChangeTroops（兵力增减结算时），这是"改伤害"的正确挂点。 | TroopChangeDamage.cs |
| `TroopChangeSkillAttackRange` | TroopTroopActionBase | `atkType`:int<br>`atkRange`:int<br>`atkOffsetPoint`<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 把战法的命中波及范围设为 value（覆盖）。 接入事件：OnTroopCalculateAttribute（部队属性重算时）。 与 TroopAddSkillAttackRange（在原有范围上追加）区分。 | TroopChangeSkillAttackRange.cs |
| `TroopChangeCaptiveFactor` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 改变部队抓捕率 value： 改变值 kinds： 兵种类型 condition： 额外条件 接入事件：OnTroopCalculateAttribute | TroopChangeCaptiveFactor.cs |
| `TroopChangeDuelChance` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 改变部队的单挑概率（战法命中后触发单挑用的那个属性）。 value： 改变值（百分比，可为负） condition： 额外条件（如兵种、攻守、是否一般攻击等，见 TroopConditionDatabase） 与 Tro… | TroopChangeDuelChance.cs |
| `TroopChangeEscapeFactor` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 改变部队逃跑率（部队溃灭 / 单挑落败时的抓捕判定都会减去这个逃跑系数） value： 改变值 kinds： 兵种类型 condition： 额外条件 数据用途说明：本项目用"逃跑系数拉满（value:200）"表达免俘… | TroopChangeEscapeFactor.cs |
| `TroopSetDamage` | TroopTroopActionBase | `belowDamage`:int<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 把本次兵力变化量设为固定值（value 为绝对值，正负号跟随原值）。 接入事件：OnTroopChangeTroops（兵力增减结算时）。 belowDamage > 0 时，只有原变化量不超过该阈值才会生效。 | TroopSetDamage.cs |
| `TroopChangePersonEscapeFactor` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 改变部队逃跑率 value： 改变值 kinds： 兵种类型 condition： 额外条件 接入事件：OnTroopCalculateAttribute | TroopChangePersonEscapeFactor.cs |
| `TroopAddBuff` | TroopTroopActionBase | `buffId`:int<br>`probability`:int<br>`targetType`:int<br>`counter`:int<br>`values`:JArray<br>`weight`:JArray<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 在触发瞬间给部队附加 BUFF（容器触发）。 必须放进「触发器 + 效果」容器的 actionList 内；自身不订阅事件。 参数：buffId BUFF Id；counter 持续回合；probability 触发概率… | TroopAddBuff.cs |
| `TroopAttackBack` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 遭受攻击时对攻击者施展指定战法（容器触发）。 必须放进「触发器 + 效果」容器的 actionList 内；自身不订阅事件。 参数：value 为反击使用的战法 Id。 接入事件：无（容器触发）——由所在「触发器 + 效… | TroopAttackBack.cs |
| `TroopStealFood` | ForceTroopActionBase | `value`:int<br>`kinds`:JArray | 夺取目标部队兵粮：把目标部队的兵粮转到自己身上。 触发时机：容器触发。本类只实现 Execute(Trigger)，自身不订阅任何 GameEvent， 必须放进「触发器 + 效果」容器的 actionList 里，由外… | TroopStealFood.cs |
| `TroopAddSkillAttackRange` | TroopTroopActionBase | `atkType`:int<br>`addRange`:int<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 在原有命中波及范围的基础上追加 value 格（增量）。 接入事件：OnTroopAfterCalculateAttribute（属性重算后）。 与 TroopChangeSkillAttackRange（覆盖原范围）区… | TroopAddSkillAttackRange.cs |
| `TroopAddSkillSpellRange` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 在原有施放距离的基础上追加 value 格（增量）。 接入事件：OnTroopAfterCalculateAttribute（属性重算后）。 与 TroopChangeSkillSpellRange（基于战法模板距离追加… | TroopAddSkillSpellRange.cs |
| `TroopModifyMorale` | TroopActionBase | `modifyType`:int<br>`value`:int<br>`kinds`:JArray | 按value修改气力获取 value： 增加值(万分比) modifyType: 0只改变增加值 1只改变减少值 接入事件：无（容器触发）——由所在「触发器 + 效果」容器的触发器决定时机，单独挂载不生效 | TroopModifyMorale.cs |
| `TroopModifyFireDamage` | TroopActionBase | `value`:int<br>`kinds`:JArray | 按**百分比**缩放火焰伤害（乘法），在已有 Fire.damage 基础上乘算。 接入事件：OnFireAdd（火焰生成时）。执行时机在 SetFire.Action 派发 GameEvent.OnFireAdd 之后… | TroopModifyFireDamage.cs |
| `TroopSkillBack` | TroopActionBase | `condition`:JObject<br>`value`:int<br>`kinds`:JArray | 被战法命中时用同样的战法反击（容器触发）。 必须放进「触发器 + 效果」容器的 actionList 内；自身不订阅事件。 参数：value 为反击时使用的战法 Id，留空则使用命中的原战法。 接入事件：无（容器触发）—… | TroopSkillBack.cs |
| `CityChangeSearchingWild` | CityActionBase | `value`:int=提升百分比 | 把人才探索的结果改为固定值 value。 接入事件：OnCityJobSearchingWild（人才探索结算时）。 | CityChangeSearchingWild.cs |
| `CityImproveResearchCost` | CityActionBase | `value`:int=提升百分比 | 降低研究费用（value 为百分比）。 接入事件：OnCityResearchCost（研究费用计算时）。 | CityImproveResearchCost.cs |
| `CityImproveSearchingWild` | CityActionBase | `value`:int=提升百分比 | 提高人才探索的成功率（value 为百分比点数）。 接入事件：OnCityJobSearchingWild（人才探索结算时）。 | CityImproveSearchingWild.cs |
| `CityChangeFoodCost` | CityActionBase | `value`:int=提升百分比<br>`cityKinds`:JArray | 把据点士兵的粮食消耗改为固定值 value。 接入事件：OnCityCalculateFoodCost（据点士兵粮食消耗计算时）。 | CityChangeFoodCost.cs |
| `CityAllowCreateItem` | ActionBase | — | 道具制造权限（作用于城市）。 【玩法】武将携带本特技时，其所在城市可以在锻造厂（铁匠铺）、工坊、造船厂中 制造配置指定的道具 —— 即使势力尚未研究该道具要求的科技 （ItemType.validTechId）。原有科技… | CityAllowCreateItem.cs |
| `CityAllowTroopType` | ActionBase | — | 兵种组建权限（作用于城市）。 【玩法】武将携带本特技时，出征界面（CityExpedition）允许组建配置指定的兵种， 即使该兵种要求的科技（TroopType.validTechId）尚未研究、 或要求的兵符道具（T… | CityAllowTroopType.cs |
| `TroopImproveBuildPower` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 改变部队的建设能力 value： 改变值 kinds： 兵种类型 condition： 额外条件 接入事件：OnTroopCalculateAttribute | TroopImproveBuildPower.cs |
| `TroopSetPathFlag` | TroopActionBase | `flag`=要设置的标记位（PathFlag 的位值）<br>`value`:int<br>`kinds`:JArray | 给部队设置寻路 / 地形免疫标记位（PathFlag）。 参数： flag —— PathFlag 的位值（1 毒泉 / 2 栈道 / 4 陆 ZOC / 8 水 ZOC / 16 火焰） value —— 1 = 置位… | TroopSetPathFlag.cs |
| `PersonSetMark` | ActionBase | `mark`:string<br>`value` | 给武将设置标记位（PersonMarkType）。 【配置】 { "class": "PersonSetMark", "mark": "IgnoreCapture", "value": 1 } · mark —— 标记位… | PersonSetMark.cs |
| `TroopOffsetInjurePerson` | TroopActionBase | `injury`:int<br>`value`:int<br>`kinds`:JArray | 特技 #52 猛者：以战法让敌方部队移动区格时，有几率让敌方一名武将负伤。 数据参数（Features.json 的 actionEntities，缺省值见字段初始化）： value —— 触发概率（百分点），例如 30… | TroopOffsetInjurePerson.cs |
| `TroopPreventPersonInjury` | TroopActionBase | `value`:int<br>`kinds`:JArray | 特技 #53 护卫：本部队的武将不会负伤（三国志11 口径："同部队的武将不会战死、负伤"）。 【拦截点为什么放在受伤接口上】 所有"让武将负伤"的效果最终都收敛到 PersonInjury.Injure， 而本动作订阅… | TroopPreventPersonInjury.cs |
| `TroopPreventPersonBattleDeath` | TroopActionBase | `value`:int<br>`kinds`:JArray | 特技 #53 护卫：本部队的武将不会战死（三国志11 口径："同部队的武将不会战死、负伤"）。 【拦截点为什么放在战死接口上】 战场死亡统一走 Person.DeadInBattle（单挑落败身死等）， 本动作订阅的是它… | TroopPreventPersonBattleDeath.cs |
| `TroopAddFoodGain` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 改变部队的建设能力 value： 改变值 kinds： 兵种类型 condition： 额外条件 接入事件：OnTroopCalculateAttribute | TroopAddFoodGain.cs |
| `TroopAddGoldGain` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 改变部队的建设能力 value： 改变值 kinds： 兵种类型 condition： 额外条件 接入事件：OnTroopCalculateAttribute | TroopAddGoldGain.cs |
| `TroopImproveDefeatTechniquePoint` | TroopActionBase | `value`:int<br>`kinds`:JArray | 击破敌方部队时按配置倍率提高本部队获得的技巧点。 接入事件：OnTroopCalculateTechniquePoint | TroopImproveDefeatTechniquePoint.cs |
| `CityPreventPersonLoyaltyLoss` | CityActionBase | — | 特技「仁政」：本城所属武将换季结算时不掉忠。 【实现方式】装配时点亮所属城市的 CityStateFlag.RenZheng 标记位， 销毁时清位。换季结算（PersonLoyaltyRules.HasRenZhengI… | CityPreventPersonLoyaltyLoss.cs |
| `CityBumperHarvest` | CityActionBase | `chance`:int<br>`durationMonths`:int<br>`foodHarvestFactor`:int | 春 / 秋季开始时概率赋予"丰收"状态，提升之后若干月的粮食产量。 接入事件：OnCitySeasonStart（换季判定）+ OnCityMonthStart（状态计时） + OnCityCalculateFoodHa… | CityBumperHarvest.cs |
| `TroopResetActionOver` | TroopTroopActionBase | `mode`:int=生效方式：0 再行动（默认）/ 1 再移动。<br>`checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 在触发瞬间给部队增加额外行动机会（容器触发）。 必须放进「触发器 + 效果」容器的 actionList 内；自身不订阅事件。 参数：value 增加的次数（默认 1）；mode 0 再行动 / 1 再移动； kinds… | TroopResetActionOver.cs |
| `TroopSkillCriticalFactor` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 暴击伤害系数修正（value 为百分比，100 = 不变）。 接入事件：OnTroopCalculateSkillCriticalFactor。 该 hook 的传入值默认是剧本变量 skillCriticalFacto… | TroopBattleEffectsExt.cs |
| `TroopSkillDamageBuildingDurability` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 战法对建筑 / 城池的耐久伤害修正（value 为百分比）。 接入事件：OnSkillDamageBuildingDurability。 传入值是"基础耐久伤害 × 暴击系数"，本效果在其上再乘一次百分比， 因此与暴击效… | TroopBattleEffectsExt.cs |
| `TroopSkillDamageBuildingTroops` | TroopTroopActionBase | `checkLand`:int<br>`isDefender`:int<br>`isNormal`:int<br>`isRange`:int<br>`isFire`:int<br>`condition`:JObject<br>`value`:int<br>`kinds`:JArray | 战法对"城内 / 建筑内兵力"的伤害修正（value 为百分比）。 接入事件：OnSkillDamageBuildingTroops。 与耐久伤害是两条独立结算：城里有人时先扣兵力，兵力清空后才轮到耐久， 因此"只加强兵… | TroopBattleEffectsExt.cs |
| `CityJobCostModify` | ForceActionBase | `value`:int=百分比修正值 | 内政工作的金钱消耗修正（value 为百分比，负数为减免）。 接入事件：OnCityCheckJobCost。 注意该 hook 同时被两处调用： · City.CheckJobCost —— 判断"钱够不够做这个工作"… | CityJobEffectsExt.cs |
| `CityJobMeritGain` | ForceActionBase | `value`:int=百分比修正值 | 内政工作的功绩收益修正（value 为百分比）。 接入事件：OnCityJobGainMerit。 功绩同时决定武将经验（BuildingWorking 里同一份 meritGain 会喂给 merit 与 GainEx… | CityJobEffectsExt.cs |
| `CityJobTechniquePointGain` | ForceActionBase | `value`:int=百分比修正值 | 内政工作的技巧点收益修正（value 为百分比）。 接入事件：OnCityJobGainTechniquePoint。 技巧点最终由 BuildingWorking 交给 city.BelongForce.GainTec… | CityJobEffectsExt.cs |
| `CityGoldHarvestAfter` | ForceActionBase | `value`:int=百分比修正值 | 城市金钱收获的最终修正（value 为百分比）。 接入事件：OnCityCalculateGoldHarvestAfter。 典型用法：科技「商业振兴」value = 15 → 全势力城市金收入 +15%。 | CityEconomyEffectsExt.cs |
| `CityFoodHarvestAfter` | ForceActionBase | `value`:int=百分比修正值 | 城市粮草收获的最终修正（value 为百分比）。 接入事件：OnCityCalculateFoodHarvestAfter。 典型用法：科技「屯田制」value = 20 → 全势力城市粮收入 +20%。 | CityEconomyEffectsExt.cs |
| `CitySecurityChangeMonth` | ForceActionBase | `value`:int=加值 | 月度治安变化的加值修正。 接入事件：OnCitySecurityChangeOnMonthStart。 语义是"加值"而不是百分比：value = 1 让每月治安少掉 1 点，value = -1 则多掉 1 点。 典型… | CityEconomyEffectsExt.cs |
| `BuildingPopulationGain` | ForceActionBase | `value`:int=百分比修正值 | 建筑人口产出的修正（value 为百分比）。 接入事件：OnBuildingCalculatePopulationGain。 该 hook 每座建筑每回合结算一次，值是"本回合应增加的人口"， 因此百分比加成会随建筑数量… | CityEconomyEffectsExt.cs |
| `BuildingProductGain` | ForceActionBase | `value`:int=百分比修正值 | 建筑产出的修正（value 为百分比）。 接入事件：OnBuildingCalculateProduct。 这里的 product 是"建筑自身产出"（兵营产兵、锻冶产兵器等）， 与人口产出是两条独立链路，可分别配置。 | CityEconomyEffectsExt.cs |
| `TroopTurnRangeEffect` | TroopActionBase | `bound`:int=作用半径：0 仅自身 / 1 相邻 / 2 两格<br>`targetType`:int=作用对象：0 自身 / 1 友军 / 2 敌军 / 3 所有<br>`requireWater`:bool=仅在水上生效<br>`requireSeason`=仅指定季节生效（-1 不限）<br>`requireTerrainId`=仅指定地形生效（-1 不限）<br>`requireRegionId`=仅指定大区生效（-1 不限）<br>`requireGovernor`:bool=仅主将为势力君主时生效<br>`requireNeighborCamp`:bool=仅相邻格有"阵 / 砦 / 城塞"时生效<br>`requireEnemyFire`:bool=仅范围内存在着火敌军时生效<br>`condition`:JObject=额外条件<br>`value`:int=数值（含义随 type 变化）<br>`kinds`:JArray | 周期范围效果：持技部队在**自己的回合开始时**，对指定范围内的部队逐条施加配置好的效果。 【为什么做成"一条 Action 带多组效果"】 新一批被动里有大量同构需求——"相邻敌部队每回合损失军粮 500""相邻敌部队… | TroopTurnRangeEffect.cs |
| `TroopDefeatEnemyEffect` | TroopActionBase | `selfRecurePercent`:int=自身按当前兵力百分比回复兵力<br>`selfMorale`:int=自身气力增减<br>`bound`:int=友军 / 敌军范围效果的半径<br>`allyMorale`:int=范围内友军气力增减<br>`extraActionProbability`:int=范围内友军恢复行动的概率（万分比）<br>`selfExtraActionProbability`:int=击破者**自身**恢复行动的概率（万分比）。 与 extraAction…<br>`enemyTroopsPercent`:int=范围内敌军兵力百分比增减<br>`enemyMoralePercent`:int=范围内敌军气力百分比增减<br>`learnFeatureProbability`:int=学得敌将特技的概率（万分比）<br>`learnMeritThreshold`:int=学习前置：主将功绩下限<br>`requireEnemyInWater`:bool=仅当被击破者是水上部队时生效<br>`rangeFromDestroyed`:bool=范围效果的圆心是否取**被击破部队所在格**（默认 false = 持技…<br>`maxUses`:int=本场最多触发次数（0 = 不限）<br>`cooldown`:int=触发后冷却回合（0 = 无冷却）<br>`buffIds`:JArray=对范围内敌军随机施加的 BUFF 池（可为空）<br>`buffProbability`:int=每个敌军独立判定概率（万分比）<br>`buffTurns`:int=BUFF 持续回合<br>`injureEnemyLeader`:int=使被击破部队主将负伤的概率（百分点，0 = 不启用）—— 锦骑 / 死烈<br>`injuryLevel`:int=伤病等级（默认 1 = 轻伤）<br>`condition`:JObject=额外条件<br>`value`:int<br>`kinds`:JArray | 击破敌军触发：持技部队**击破敌方部队的那一刻**，结算一组"以击破为条件"的效果。 【时机】订阅 GameEvent.OnTroopDestroyed。 该事件由 Troop.ChangeTroops 在兵力归零时、C… | TroopDefeatEnemyEffect.cs |
| `TroopDestroyedEffect` | TroopActionBase | `fireRadius`:int=起火半径<br>`fireTurns`:int=火焰持续回合数<br>`fireProbability`:int=每格起火概率（万分比）<br>`buffId`:int=敌军状态 Id<br>`buffTurns`:int=状态持续回合数<br>`buffBound`:int=状态作用半径<br>`buffProbability`:int=状态附加概率（万分比）<br>`sexFilter`:int=性别过滤：0 不限（默认）/ 1 只对男性武将部队 / 2 只对女性武将…<br>`moraleBound`:int=士气修正半径（格），0 表示不做士气修正<br>`moraleValue`:int=士气修正值（负数 = 降低）<br>`moraleTargetType`:int=士气修正对象：0 敌军（默认）/ 1 友军 / 2 全部<br>`value`:int<br>`kinds`:JArray | 部队溃灭触发：持技部队**被击破的那一刻**，在溃灭位置结算一组"死后余波"效果。 【时机】订阅 GameEvent.OnTroopDestroyed，且只处理"被击破的就是持技部队"的那一次。 该事件由 Troop.O… | TroopDestroyedEffect.cs |
| `TroopOffsetEffect` | TroopActionBase | `buffId`:int=追加状态 Id<br>`buffProbability`:int=状态附加概率（万分比）<br>`buffTurns`:int=状态持续回合数<br>`moraleStealPercent`:int=掠夺气力百分比<br>`moraleStealToSelf`:bool=掠夺来的气力是否转给持技部队<br>`value`:int<br>`kinds`:JArray | 造成位移触发：持技部队**以战法把敌方部队推动格子之后**，对被打退的部队追加效果。 【时机】订阅 GameEvent.OnTroopSkillOffset。 该事件只在"目标真的换了格子"时派发（被挡住 / 无处可去不… | TroopOffsetEffect.cs |
| `TroopTurnThunderbolt` | TroopActionBase | `bound`:int=作用半径（格）<br>`probability`:int=每个目标的命中概率（万分比）<br>`damageMin`:int=伤害下限<br>`damageMax`:int=伤害上限<br>`targetType`:int=作用对象：0 自身 / 1 友军 / 2 敌军 / 3 所有<br>`requireIntelligence`:bool=是否使用原版智力成功率公式<br>`value`:int<br>`kinds`:JArray | 回合开始落雷：持技部队在自己的回合开始时，对范围内敌军逐格降下落雷并造成固定伤害。 【原版出处与差异】原版落雷是主动计略 StrategyId_Rakurai（s11_enum_preset.h:2455）， 由鬼门 S… | TroopTurnThunderbolt.cs |
| `TroopCharmEffect` | TroopActionBase | `trigger`:int=触发点：0 命中 / 1 状态施加 / 2 回合开始<br>`skillType`:int=技能分类：0 普攻 / 1 战法 / 2 计策 / 3 任意<br>`probability`:int=触发概率（万分比）<br>`bound`:int=释放半径 / 寻找倒戈目标的半径<br>`buffId`:int=施加的状态 Id（0 = 不施加）<br>`turns`:int=状态持续回合<br>`requireBuffed`:bool=回合开始时是否只作用于已带该状态的目标<br>`immediateAttack`=是否立即攻击<br>`value`:int<br>`kinds`:JArray | 魅惑：让目标敌军立刻攻击**它自己身边的友军**（友军互殴）。 【原版说明】原版没有"魅惑"特技 / 状态：UnitState_Bousou 只是枚举里的死项（s11_enum_scen.h:933）， 全代码库无引用；… | TroopCharmEffect.cs |


### B. Condition 注册表（32 个）

| class | 宿主/基类 | 参数（含义） | 说明 | 源码 |
|---|---|---|---|---|
| `and` | Condition | `L`:JObject=左侧条件<br>`R`:JObject=右侧条件 | 与条件类，用于组合多个条件，只有当所有条件都满足时才返回true | ConditionAnd.cs |
| `or` | Condition | `L`:JObject=左侧条件<br>`R`:JObject=右侧条件 | 或条件类，用于组合多个条件，只要有一个条件满足就返回true | ConditionOr.cs |
| `andList` | Condition | `list`:JArray | 和集,任何一个不满足则返回false | ConditionAndList.cs |
| `orList` | Condition | `list`:JArray | 或集,任何一个满足则返回true | ConditionOrList.cs |
| `DistanceCheck` | Condition | `distance`:int=距离值<br>`operator`:string | 距离检查条件 distance: 距离值 operator: 比较运算符 (eq/gt/lt/gte/lte) distanceType: 距离类型 (manhattan/euclidean) | DistanceCheck.cs |
| `ProbabilityCheck` | Condition | `probability`:int |  | ProbabilityCheck.cs |
| `TroopAttributeCompare` | Condition | `attType`:string<br>`result`:int | 部队属性比较 attType: 部队属性类型 result: 比较结果 0等于 1大于 -1小于 | TroopAttributeCompare.cs |
| `TroopAttributeCheck` | Condition | `attributeType`:string=属性类型<br>`compareTarget`:string=比较目标 (self: 自己, target: 目标)<br>`value`:int=比较值<br>`operator`:string | 部队属性比较条件 attributeType: 属性类型 (command/strength/intelligence/politics/glamour) compareTarget: 比较目标 (self/target… | TroopAttributeCheck.cs |
| `TroopStatusCheck` | Condition | `statusType`:int=状态类型<br>`compareTarget`:string=检查目标 (self: 自己, target: 目标)<br>`hasStatus`:bool=是否拥有该状态 | 部队状态检查条件 statusType: 状态类型 checkTarget: 检查目标 (self/target) hasStatus: 是否拥有该状态 (true/false) | TroopStatusCheck.cs |
| `TroopMoraleCheck` | Condition | `compareTarget`:string=检查目标 (self: 自己, target: 目标)<br>`value`:int=士气值<br>`operator`:string | 部队士气检查条件 checkTarget: 检查目标 (self/target) value: 士气值 operator: 比较运算符 (eq/gt/lt/gte/lte) | TroopMoraleCheck.cs |
| `TroopAroundTeammateCount` | Condition | `count`:int=状态类型<br>`compareTarget`:string=检查目标 (self: 自己, target: 目标)<br>`operator`:string | 部队状态检查条件 statusType: 状态类型 checkTarget: 检查目标 (self/target) hasStatus: 是否拥有该状态 (true/false) | TroopAroundTeammateCount.cs |
| `TroopAroundEnemyCount` | Condition | `count`:int=参与比较的常量<br>`compareTarget`:string=true = 统计施法方邻格，false = 统计目标邻格<br>`operator`:string | 邻接敌军数量检查条件（TroopAroundTeammateCount 的敌军版）。 【用途】支撑"被包围才生效"的特技设计（例如四面受敌时增伤、被围时减伤）。 现有条件类只能数邻格有几支友军，数不了敌军。 【统计口径】… | TroopAroundEnemyCount.cs |
| `TroopAbilityCheck` | Condition | `abilityType`:string=兵种适性类型,对应 AbilityType 的小写名称,current …<br>`compareTarget`:string=检查目标 (self: 自己, target: 目标)<br>`value`:int=比较的适性等级<br>`operator`:string | 部队兵种适性检查条件 abilityType: 兵种适性类型 (spear/halberd/crossbow/ride/machine/water/current) current (或留空) 表示取该部队当前所处水陆环… | TroopAbilityCheck.cs |
| `TroopAttributeCompareBoth` | Condition | `attributeType`:string=参与比较的属性名：command / strength / intell…<br>`operator`:string | 双方属性对比条件（施法方属性 与 目标方属性 直接比较）。 【为什么不能复用 TroopAttributeCheck】那个类只把"某一方的属性"与一个常量比较， 表达不了"敌方武力低于我方武力"这类相对判定。而特技清单里… | TroopAttributeCompareBoth.cs |
| `SkillIsCritical` | Condition | `result`:int |  | SkillIsCritical.cs |
| `SkillIsNormalSkill` | Condition | `result`:int |  | SkillIsNormalSkill.cs |
| `SkillIsStrategySkill` | Condition | `result`:int |  | SkillIsStrategySkill.cs |
| `SkillTargetCellCheck` | Condition | `targetType`:string=目标类型<br>`result`:int=结果 0不等 1相等 | 技能释放格子检查 targetType: 格子情况 result: 结果 0不等 1 相等 hasStatus: 是否拥有该状态 (true/false) | SkillTargetCellCheck.cs |
| `SkillIdInList` | Condition | `ids`:JArray<br>`result`:int |  | SkillIdInList.cs |
| `SkillIsSuccess` | Condition | `result`:int=比较结果：0 要求失败，1 要求成功 | 本次施法是否成功（条件）。 【历史坑】原实现读的是 tempCriticalFactor &gt; 100（会心倍率）， 与会心条件 SkillIsCritical 完全重复，导致"计略失败"永远判不出来： 55421 … | SkillIsSuccess.cs |
| `CellHasFire` | Condition | `compareTarget`:string=true = 检查目标所在格；false = 检查施法方所在格 | 所在格是否在燃烧（条件）。 【用途】支撑"趁火打劫"类设计（Excel 55462 趁炎：攻击所在格着火的敌部队时物理伤害 +20%）。 Excel 复核结论明确要求"注册 CellHasFire 条件并应用于敌方物理攻… | CellHasFire.cs |
| `PersonAttributeCompare` | Condition | `attributeType`:string=属性类型<br>`compareTarget`:string=比较目标 (self: 自己, target: 目标)<br>`value`:int=比较值<br>`operator`:string | 武将属性比较条件 attributeType: 属性类型 (command/strength/intelligence/politics/glamour) compareTarget: 比较目标 (self/target… | PersonAttributeCheck.cs |
| `PersonLoyaltyCheck` | Condition | `checkTarget`:string=检查目标 (self: 自己, target: 目标)<br>`value`:int=忠诚值<br>`operator`:string | 武将忠诚检查条件 checkTarget: 检查目标 (self/target) value: 忠诚值 operator: 比较运算符 (eq/gt/lt/gte/lte) | PersonLoyaltyCheck.cs |
| `PersonLevelCheck` | Condition | `checkTarget`:string=检查目标 (self: 自己, target: 目标)<br>`level`:int=等级值<br>`operator`:string | 武将等级检查条件 checkTarget: 检查目标 (self/target) level: 等级值 operator: 比较运算符 (eq/gt/lt/gte/lte) | PersonLevelCheck.cs |
| `PersonRelationCheck` | Condition | `relationType`:string=关系类型（字符串，非法值视为不成立）<br>`result`:int?=期望结果：1 期望"是"，0 期望"不是" | 武将关系检查条件。 参数： relationType 关系类型（字符串，见下方取值表；非法值一律视为不成立） result 期望结果（1 期望"是" / 0 期望"不是"），缺省 1 参与判定的两个人固定取 databa… | PersonRelationCheck.cs |
| `PersonIsGovernor` | Condition | `result`=期望结果：1 要求是君主 / 0 要求不是君主 | 条件：当前武将是否是所在势力的君主。 用途举例——特技「桀骜不羁」（身为君主时骑兵暴击伤害提升 20%，否则降低 20%）： 同一个暴击系数 Action 配两条，靠本条件的 result 互斥生效。 参数： resul… | PersonIsGovernor.cs |
| `PersonSexCheck` | Condition | `compareTarget`:string=true = 检查施法方（ActionPerson），false = 检…<br>`sex`:int=期望性别：0 男 / 1 女（对应 Person.sex） | 武将性别检查条件。 【用途】支撑"只对异性生效"的特技设计 —— 美人计（对异性魅力低的武将）、 洛神（自部队溃灭后周围异性部队士气下降）、国色天香（大乔小乔）、红颜（对非女性武将部队计略上升）。 原版没有这一类判定，属… | PersonSexCheck.cs |
| `PersonAgeCheck` | Condition | `compareTarget`:string=true = 检查施法方（ActionPerson），false = 检…<br>`operator`:string<br>`age`:int=比较运算符（eq / gt / lt / gte / lte） stri… | 武将年龄检查条件。 【用途】支撑"老当益壮""少年英雄"一类按年龄生效的设计： 黄忠式的老将加成（age gte 60）、少年武将的成长或减益（age lte 20）。 原版没有年龄条件，属于本项目新增的设计需求。 【年… | PersonAgeCheck.cs |
| `TerrainCheck` | Condition | `terrainType`:int=地形类型<br>`checkTarget`:string=检查目标 (self: 自己, target: 目标) | 地形检查条件 terrainType: 地形类型 checkTarget: 检查目标 (self/target) | TerrainCheck.cs |
| `WeatherCheck` | Condition | `weatherType`:int=天气类型<br>`checkTarget`:string=检查目标 (self: 自己, target: 目标) | 天气检查条件 weatherType: 天气类型 checkTarget: 检查目标 (self/target) | WeatherCheck.cs |
| `FactionCheck` | Condition | `forceId`:int=势力ID<br>`checkType`:string=检查类型 (ally: 盟友, enemy: 敌人) | 势力检查条件 forceId: 势力ID checkType: 检查类型 (self/ally/enemy/neutral) | FactionCheck.cs |
| `CityAttributeCheck` | Condition | `attributeType`:string=属性类型<br>`checkTarget`:string=检查目标 (self: 自己, target: 目标)<br>`value`:int=比较值<br>`operator`:string | 城市属性检查条件 attributeType: 属性类型 (commerce/agriculture/popularSupport/security/energy/morale/troops/food/gold) che… | CityAttributeCheck.cs |

