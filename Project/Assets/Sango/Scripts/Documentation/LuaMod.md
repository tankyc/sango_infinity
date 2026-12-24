# Lua 模组开发指南

本指南适用于游戏加载的模组。这里的 `GameEvent` 对应 [GameEvent.cs](../Game/GameEvent.cs) 中的 C# 委托。可以订阅 225 个直接声明的事件和 4 个继承自 EventBase 的生命周期事件。所有回调、数据修改和自建窗口共用当前模组的 Lua 模块缓存。

- [GameEvent 事件名、参数顺序与返回值](LuaReference.md)
- [界面工坊与窗口脚本](../../../../../Data/JSON-UI/Designer.md)
- [可运行的「开仓安民」模组](../../../../../Data/JSON-UI/LuaCityRelief/) 和 [只做试算的「军需筹划」模组](../../../../../Data/JSON-UI/LuaBudget/)
- [引擎接入、窗口 API 与 xLua 代码生成](xLua.md)

## 从第一个 GameEvent 回调开始

在现有模组目录中创建 UTF-8 文件 `Lua/Main.lua`。在模组管理中启用并重新加载，进入剧本。下面的代码在每个玩家城市月初增加 2 点治安。它会改变游戏数据，调试时建议使用独立存档。

```lua
local d = mod.data
return {
    onLoad = function()
        assert(GameEvent.OnCityMonthStart(function(cityId, scenarioId)
            if not d.get("city", cityId, "isPlayer") then return end
            local now, err = d.add("city", cityId, "security", 2)
            if now == nil then mod.log(err) return end
            mod.log(string.format("城市 %d 的治安为 %d", cityId, now))
        end))
    end
}
```

入口只需返回一个表。也可以在文件顶层登记回调。推荐在 `onLoad` 里订阅，避免入口编译或初始化失败前就产生游戏修改。模组可能在标题界面加载，此时没有当前剧本。进入剧本后再读写对象。用 `mod.scenario()` 获取当前剧本名称和日期，未准备好时返回 nil。

## 订阅和取消

```lua
local token = assert(GameEvent.on("OnTurnStart", function(scenarioId)
    local s = mod.scenario()
    if s then mod.log("第 " .. s.turn .. " 回合") end
end))

assert(GameEvent.once("OnScenarioEnd", function()
    GameEvent.off(token)
end))
```

| 写法 | 行为 |
| --- | --- |
| `GameEvent.OnCityTurnStart(fn)` | 用原始字段名订阅，回调参数见索引。也支持 `GameEvent[name](fn)` |
| `GameEvent.on(name, fn)` 或 `mod.on(name, fn)` | 持续监听，成功返回正整数令牌，名字无效或超过每个模组 1024 个监听时返回 nil 和错误 |
| `GameEvent.once(name, fn)` 或 `mod.once(name, fn)` | 触发一次，进入回调前自动退订 |
| `GameEvent.off(token)` 或 `mod.off(token)` | 取消当前模组的指定监听，已取消时返回 false |
| `mod.GameEvent` | 与全局 `GameEvent` 是同一个 Lua 表 |
| `mod.menu(title, window, order)` | 仅在菜单构建回调内可用。为已登记的自建窗口添加菜单入口，排序默认 100，数字小的靠前。标题可用斜线分组 |

- 全部使用点号调用，大小写与 C# 字段一致。用 `GameEvent.DialogShow(fn)` 订阅没有 On 前缀的字段。不要给 `GameEvent.OnXxx` 赋值。
- 按事件实际触发顺序同步执行。相同事件的 Lua 回调按登记顺序执行。新增监听从下一次开始，退订立即生效。单个监听出错会记录模组 ID 和事件名，其余监听继续。
- 监听随模组存在，退出当前剧本后仍会收到下一局事件。按需在 `OnScenarioEnd` 清空缓存。卸载、替换以及加载失败时会清理该模组的监听。已经写入剧本的数据不会自动回滚。
- 同一事件同步重入时跳过重复的 Lua 分发，跨事件最多嵌套 12 层。只在 Unity 主线程调用 Lua，工作线程发出的事件不会转发或延后重放。订阅不会补发历史事件。部分字段仅在对应系统和玩法中触发。
- 计算事件也可能用于预览。建议仅返回计算结果，把扣费和物品发放放在确认动作或明确的结算事件里。避免在 `OnScenarioTick` 中遍历整个剧本或频繁新建表。

### 如何读取参数

参数顺序见 [完整索引](LuaReference.md)。对象通常转换成整数 ID，缺失对象通常为 0。ID 只在对应类型和当前剧本中有意义，读档后要重新查找。不要用 `Scenario ID` 访问 rules，rules 的固定编号是 1。

| 索引中的参数 | Lua 表示 |
| --- | --- |
| City、Gate、Port | 用 `city` 查询。港口和关隘也是城市据点 |
| Person、Force、Corps、Troop、Building、Fire | 分别用 `person`、`force`、`corps`、`troop`、`building`、`fire` 查询 |
| Skill、Technique、ItemType、JobType、Official | 用 `skill`、`technique`、`item`、`job`、`official` 查询 |
| SangoObject、BuildingBase | 多态对象只给 ID。来源可能是部队、城市或建筑，不能仅凭 ID 推断类型 |
| 格坐标串、三维坐标串、武将 ID 串 | 逗号分隔的数字。使用 `local p = mod.numbers(csv)` 得到从 1 开始的数组。空串或 nil 得到空表 |
| CombatContext、CityWorkContext | 参数已经按索引拆开，Lua 只拿到对应的数值和标志。不会持有游戏池对象 |
| 菜单、界面对象、回调、排序列等 | 映射为是否可用、是否存在或列数。原生委托不会交给脚本直接调用 |

```lua
assert(GameEvent.OnTroopEnterCell(function(troopId, dest, previous)
    local p = mod.numbers(dest)
    if #p ~= 2 then return end
    local cell = mod.data.cell(p[1], p[2])
    if cell then mod.log("所在区域 " .. cell.areaId) end
end))
```

### 改写计算结果

带 `OverrideData<int>` 或 `OverrideData<bool>` 的委托传入当前值，Lua 返回整数或布尔值即可修改。省略返回值或返回 nil 会沿用原值。后续监听收到更新后的数值。游戏还可能有其他 C# 监听继续修改，最终结果由调用方使用。返回值不自动限制为合理的游戏范围。

```lua
-- CalculateLimit 从 0 累加上限加成。这里额外增加 500 金库容量。
assert(GameEvent.OnCityCalculateMaxGold(function(cityId, bonus)
    if mod.data.get("city", cityId, "isPlayer") then return bonus + 500 end
end))

-- 布尔回调。保留其他武将的原始判定。
assert(GameEvent.OnPersonCheckBattleDeath(function(personId, sourceId, allowed)
    if personId == 42 then return false end
end))

-- 资金、技巧点、回合数的顺序与 Technique.GetCost 一致。三个值通过一张表一起返回。
assert(GameEvent.OnCityResearchCost(function(cityId, persons, techId, gold, tp, turns)
    if techId == 3 then return {math.floor(gold * 0.8), tp, math.max(1, turns - 1)} end
end))

-- 工作速度是百分比，100 为原速。预览与实际执行要采用同一公式。
assert(GameEvent.OnCityCalculateWorkSpeed(function(cityId, jobId, persons, raw, preview, speed)
    return speed + 10
end))

-- 名称查询在原生名称表未覆盖该等级时使用。
assert(GameEvent.OnGetAbilityName(function(level)
    if level == 8 then return "极" end
end))
```

`OnCityCalculateMaxGold/Food/ItemStoreSize/Troops/Durability` 代表五个不同的上限加成事件。`OnCityCalculateMaxMorale` 传入的是士气上限本身。三个字符串查询为 `OnGetAbilityName`、`OnGetAttributeName`、`OnGetAttributeNameWithColor`，同一事件使用最后一个非空 Lua 字符串。其他通知类事件忽略返回值。

## 读写当前剧本

```lua
local d = mod.data
local ids, err = d.ids("city")
if not ids then mod.log(err) return end
for _, cityId in ipairs(ids) do
    local name = d.get("city", cityId, "name")
    local gold = d.get("city", cityId, "gold")
    mod.log(string.format("%s 有 %d 金", name, gold))
end
```

| 接口 | 返回值与约束 |
| --- | --- |
| `d.ids(kind)` | 存在的 ID 升序数组，跳过空洞。游戏对象集合从 1 开始，配置表按真实键枚举 |
| `d.fields(kind)` | 字段名到是否可写的映射。可在标题界面查询。false 是已知只读字段，nil 表示字段不存在 |
| `d.get(kind, id, field)` | 读取单个值。每次都在当前剧本重新查找 |
| `d.set(kind, id, field, value)` | 写入并返回实际值。布尔字段传 true 或 false |
| `d.add(kind, id, field, delta)` | 数值增减，返回实际值。整数输入必须在 32 位有符号范围内。加法先扩大精度，再按字段范围截断 |
| `d.cell(x, y)` | 地图快照，含 x、y、cityId、troopId、buildingId、isCity、fireId、terrainId、weatherType、areaId。isCity 为 true 时 buildingId 指向 city |
| `d.saved(key[, value])` | 当前存档中本模组的整数，未写入时为 0。键长 1～128 字节。按模组 ID 隔离，同一存档读回，改模组 ID 会改变命名空间 |

找不到剧本、对象、字段或输入不合法时通常返回 `nil, 错误文字`。布尔字段可正常返回 false，要用 `value == nil` 判断失败。对会返回 false 的读写请勿直接使用 assert。多次调用没有自动事务，结算前检查全部条件，必要时显式恢复已扣的资源。原版界面的刷新时间取决于界面自身逻辑，自建窗口可直接使用返回值刷新。

### 字段表

各类型另有只读的 `id` 和 `name`。同名字段在不同对象上可能有不同规则。游戏会在回合和状态变化时重算部分派生数据，只有原生存档所记录的字段会随档保留。

| 类型 | 可写整数 | 可写布尔 | 只读 |
| --- | --- | --- | --- |
| `city` | durability、gold、food、troops、security、morale、popularSupport、rate、population、woundedTroops、energy、commerce、agriculture、bumperHarvestRemainingMonths、baseGainFood、baseGainGold、baseGoldLimit、baseFoodLimit、baseTroopsLimit、baseStoreLimit、baseCommerceLimit、baseAgricultureLimit、baseDurabilityLimit | — | x、y、forceId、corpsId、buildingTypeId、isPlayer、isCurPlayer、durabilityLimit、populationLimit、goldLimit、foodLimit、troopsLimit、storeLimit、commerceLimit、agricultureLimit、maxMorale、leaderId、provinceId、levelId、disasterBits、isBorderCity |
| `person` | command、strength、intelligence、politics、glamour、loyalty、merit、stamina、compatibility、injury、ambition、yearBorn、yearDead、prisonTimer、banTimer、troopsLimitExtra | rewardOver、actionOver | state、sex、age、exp、levelId、isDead、isPlayer、isPrisoner、forceId、corpsId、cityId、currentCityId、troopId、officialId、fatherId、motherId、brotherId、weaponId、horseId、armorId、treasureId、actualCommand、actualStrength、actualIntelligence、actualPolitics、actualGlamour、spearLv、halberdLv、crossbowLv、rideLv、waterLv、machineLv |
| `force` | techniquePoint、hegemonyPoint、researchLeftCounter、diplomacyBanTimer、titlePromotionStreak、fightPower | — | governorId、counsellorId、capitalCityId、researchTechnique、researchMaxCounter、titleId、nationId、flagId、policyType、cityCount、personCount、isPlayer、isCurPlayer、isAlive、forceType |
| `corps` | actionPoint | — | forceId、commanderId、isPlayer、cityCount、personCount、gold、food、troops |
| `troop` | buildPower、troops、gold、food、population、woundedTroops、morale、energy、liveDays、actionOverCount、moveRefundCount、extraAttack、extraDefence、assistChance、duelChance | actionOver、ignoreLandZOC、ignoreWaterZOC、ignoreFire、ignoreCapture | maxTroops、maxMorale、leaderId、member1Id、member2Id、cityId、forceId、corpsId、troopTypeId、isPlayer、isCurPlayer、x、y、command、strength、intelligence、politics、glamour、moveAbility、missionType、stateFlags |
| `building` | durability、leftCounter、accumulatedProduct、accumulatedFood、accumulatedGold、accumulatedPopulation | — | x、y、forceId、corpsId、buildingTypeId、isPlayer、isCurPlayer、durabilityLimit、productItemId、cityId、isComplete、isUpgrading、isWorking |
| `fire` | damage、intelligence、counter、generation | — | x、y |
| `alliance` | leftCount | — | type、isCoalition、isIndefinite |
| `item` | — | — | kind、subKind、storeKind、grade、cost、desc |
| `skill`、`technique`、`job`、`feature`、`official`、`troopType`、`buildingType` | — | — | id、name |

- 城市金、粮、兵、士气、耐久、商业、农业、人口受当前上限约束。治安与民心限制在 0～100，兑换率为 30～70。修改 base 前缀的基础上限后，已有存量不会自动同步降低。
- 武将五维读写基础值并重算，actual 前缀读取包含伤病等修正的值。忠诚上限 255，伤病 0～3，相性 0～149。装备、归属、等级与名册变更使用专用接口或下文的游戏效果。
- 部队兵力下限为 1，解散部队用 TroopDisband。行动结束会走原生属性逻辑。军团无限行动力开启时拒绝覆盖行动力。势力技巧点和霸业点变更会通知对应的 GameEvent。
- `rules` 固定使用 ID 1，见 [剧本参数表](LuaReference.md)。例如 `d.set("rules", 1, "foodFactor", 1.25)`。这只影响当前剧本。规则倍率和上限应结合原值调整，接口范围不代表所有组合都适合实际游戏。

### 库存、装备、外交和技巧

| 接口 | 用途 |
| --- | --- |
| `d.item(kind, id, itemId[, count[, add]])` | 查询库存。指定数量时覆盖，末参 true 时增减。传物品配置 ID，内部使用 storeKind。支持 city、person、troop、force。城市受仓库容量限制，势力国库沿用珍品规则，返回实际数量 |
| `d.equip(personId, slot, itemId)` | 使用背包已有物品，返回操作是否成功。slot 取 weapon、armor、horse、treasure，传 0 卸下。移除最后一件装备前先卸下 |
| `d.relation(forceA, forceB[, value[, add]])` | 查询、设置或增减双方好感，双向更新，范围 0～100。末参 true 表示增减 |
| `d.technique(forceId, techniqueId[, enabled])` | 读写是否已掌握技巧。传 true 获得，false 移除，返回操作后的状态 |
| `d.gainExp(personId, amount)` | 通过游戏经验逻辑增加经验，可能触发等级变化，返回当前经验 |

```lua
local d = mod.data
local count, err = d.item("city", 1, 5, 100, true)
if count == nil then mod.log(err) end
local like = d.relation(1, 2, 5, true)
local visits = d.saved("visits")
if visits then d.saved("visits", visits + 1) end
```

## 调用已有游戏效果

涉及归属、名册、招募、结义、特技、外交、创建部队等操作时，使用 `mod.effect(name, args)` 调用 [已有的 68 种效果](LuaReference.md)。效果名与参数名区分大小写。下面的 ID 仅作示例，使用前替换成当前剧本中有效的 ID。

```lua
local ref = mod.ref
local ok, result = mod.effect("PersonAddAttribute", {
    PersonSlot = ref("person", 42), Kind = "strength", Value = 2
})
if not ok then mod.log(result or "属性变更未执行") end

mod.effect("ForceSetDiplomacy", {
    ForceSlot = ref("force", 1), OtherSlot = ref("force", 2),
    Type = "Truce", Duration = 6
})
mod.effect("TroopTeleport", {TroopSlot = ref("troop", 8), X = 24, Y = 20})
```

- 槽位参数用 `mod.ref(kind, id)` 传入。坐标槽支持 `mod.cell(x, y)`。要求 X、Y 两个参数的效果直接传整数。结义的 Slots 使用由多个武将引用组成的连续数组。每次最多 64 个参数，Slots 最多 64 项。
- 成功时返回 true 和本次效果写入的临时结果表。例如指定 `ResultVar = "gain"` 后从 `result.gain` 读取。游戏效果拒绝时返回 false，参数解析或执行出错时返回 nil 和错误文字。临时变量和局部旗标只在本次调用中存在，持久化模组计数用 `d.saved`。
- 这些效果会按游戏实现直接结算，有些操作会改变势力、武将生死或删除部队。避免在计算或预览回调里执行，避免在游戏正在遍历某类对象时删除该类对象。

## 从菜单打开工坊窗口

完整示例位于 [LuaCityRelief](../../../../../Data/JSON-UI/LuaCityRelief/)。把整个模组目录放到游戏模组目录并启用。轮到玩家行动时点己方城市，在城市菜单选「开仓安民」。窗口显示粮食和治安，点「发放粮食」扣 200 粮并提高至多 5 点治安。余粮不足或治安满时按钮禁用。

1. `Lua/Main.lua` 订阅 `GameEvent.OnCityContextMenuShow`，保存选中的城市 ID，在该回调内执行 `mod.menu("开仓安民", "window_mod_city_relief", 320)`。
2. 在界面工坊中编辑 `UI/Windows/window_mod_city_relief.json`。按钮的点击动作是 `lua:apply`，保留 City、Hint、Apply 三个节点名，或同步修改脚本。
3. `Lua/Windows/window_mod_city_relief.lua` 在 `onOpen(ui)` 绑定本次城市。按钮触发 `actions.apply(ui)`，再次检查当前玩家和资源，并刷新显示。关闭时清理活动目标。
4. 入口与窗口用 `require("Relief")` 共享 `Lua/Relief.lua`。如果需要让某个窗口随事件实时刷新，可以在打开时登记监听，在关闭时 `mod.off(token)`，避免持有已关闭的 ui。

## 调试

在 Unity Console 中按 `[xLua]`、模组 ID 或事件名搜索。监听未执行时，先确认入口已加载、订阅返回令牌、事件名大小写和当前触发条件。引擎不会将 CS、io、os、debug、package 直接提供给模组。每个回调有约一百万条 Lua 指令的保护，仍须只启用可信模组。
