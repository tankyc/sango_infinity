# Lua 接口索引

使用方法见 [Lua 模组开发指南](LuaMod.md)。本表由 Tools/GenerateModLua.mjs 从项目源码生成。

## 游戏事件（229）

按表中顺序传入参数。标注“可改”的参数支持通过返回值修改。复合坐标和 ID 串用 mod.numbers 解析。
备注来自游戏源代码，参数以第二列为准。部分事件只在特定系统启用时触发，订阅不补发过去的事件。

| 事件名 | Lua 参数 | 游戏备注 |
| --- | --- | --- |
| OnGetAbilityName | 等级，返回字符串 | 可扩展适应名字 |
| OnGetAttributeName | 等级，返回字符串 | 可扩展获取武将属性名字 |
| OnGetAttributeNameWithColor | 等级，返回字符串 | 按等级扩展带颜色的属性名称 |
| OnGameStateEnter | 整数，整数 | 游戏状态监听 -Enter |
| OnGameStateExit | 整数，整数 | 游戏状态监听 -Exit |
| OnClick | 格坐标串，三维坐标串，布尔 | 点击的格子、位置、是否在 UI 上 |
| OnRClick | 格坐标串，三维坐标串，布尔，格坐标串 | 点击的格子、位置、是否在 UI 上、右键按下时的格子 |
| OnCancel | 格坐标串，三维坐标串，布尔 | 取消操作时的格子、位置、是否在 UI 上 |
| OnSystemEnd | 无 | 在最后一个系统出栈时候 |
| OnSystemStart | 无 | 在第一个系统入栈时 |
| OnModUpdate | 模组 ID | 在Mod更新的时候 |
| OnModDownloadFailed | 模组 ID，字符串 | 模组下载失败时抛出 参数1: 下载失败的模组;参数2: 失败原因(已翻译成中文,可直接展示给玩家) 失败不能只写日志:正式包会把 Info/Warning 编译剔除,界面若不提示,玩家看到的就是"点了下载没反应" |
| OnVersionInfoUpdate | 版本号 | 版本检查成功获取到远端版本信息时抛出 参数：VersionInfo 远端版本信息，监听者可依据 VersionInfo.hasNewVersion 决定是否弹出更新提示 获取失败时不会抛出该事件 |
| OnScenarioLoadStart | Scenario ID | 剧本加载开始 |
| OnScenarioLoadEnd | Scenario ID | 剧本加载结束 |
| OnWorldLoadStart | Scenario ID | 地图场景加载开始 |
| OnWorldLoadEnd | Scenario ID | 地图场景加载结束 |
| OnScenarioStart | Scenario ID | 剧本开始 |
| OnScenarioPrepare | Scenario ID | 剧本准备 |
| OnScenarioInit | Scenario ID | 剧本准备 |
| OnScenarioEnd | Scenario ID | 剧本结束 |
| OnScenarioTick | Scenario ID，浮点 | 剧本tick |
| OnWindowCreate | 字符串，窗口有效 | 在window创建之后 |
| OnCityHeadbarShowInfoChange | 无 | 临时-城市扩展信息 |
| OnContextMenuShow | 菜单可用 | 菜单构建期间可用 mod.menu 添加自建窗口入口 |
| OnBuildingContextMenuShow | 菜单可用，BuildingBase ID | 菜单构建期间可用 mod.menu 添加自建窗口入口 |
| OnCellContextMenuShow | 菜单可用，格坐标串 | 菜单构建期间可用 mod.menu 添加自建窗口入口 |
| OnCityContextMenuShow | 菜单可用，City ID | 菜单构建期间可用 mod.menu 添加自建窗口入口 |
| OnTroopContextMenuShow | 菜单可用，Troop ID | 菜单构建期间可用 mod.menu 添加自建窗口入口 |
| OnTroopActionContextMenuShow | 菜单可用，Troop ID，格坐标串 | 菜单构建期间可用 mod.menu 添加自建窗口入口 |
| OnInteractiveContextMenuShow | 菜单可用，Troop ID，格坐标串 | 菜单构建期间可用 mod.menu 添加自建窗口入口 |
| OnRightMouseButtonContextMenuShow | 菜单可用 | 菜单构建期间可用 mod.menu 添加自建窗口入口 |
| OnCityRightMouseButtonContextMenuShow | 菜单可用，City ID | 菜单构建期间可用 mod.menu 添加自建窗口入口 |
| OnBuildingRightMouseButtonContextMenuShow | 菜单可用，Building ID | 菜单构建期间可用 mod.menu 添加自建窗口入口 |
| OnTroopRightMouseButtonContextMenuShow | 菜单可用，Troop ID | 菜单构建期间可用 mod.menu 添加自建窗口入口 |
| OnPortRightMouseButtonContextMenuShow | 菜单可用，Port ID | 菜单构建期间可用 mod.menu 添加自建窗口入口 |
| OnGateRightMouseButtonContextMenuShow | 菜单可用，Gate ID | 菜单构建期间可用 mod.menu 添加自建窗口入口 |
| OnGameSettingContextMenuShow | 菜单可用 | 菜单构建期间可用 mod.menu 添加自建窗口入口 |
| OnGameInformationContextMenuShow | 菜单可用 | 菜单构建期间可用 mod.menu 添加自建窗口入口 |
| OnTroopInteractiveContextDialogShow | 对话有效，Troop ID，格坐标串 | 部队交互对话框显示时，首参表示对话框有效 |
| OnScenarioVariablesSetting | 设置可用，Scenario ID | 剧本参数设置，可用 mod.data 访问已载入剧本的 rules |
| OnInitCityInfoPanel | City ID，列数 | 城池点开的详细Tips信息板,监听可以增减信息展示条目 customData 为 ObjectSortTitle 则是横向两条信息(参考枪+冲车) customData 为 0 则接着创建一个line customData 为 1 则是横向两条信息但是只设置第一条,第二条隐藏 |
| OnInitCityMiniPanel | City ID，列数 | 城池tips信息板,监听可以增减信息展示条目 |
| OnInitTroopMiniPanel | Troop ID，列数 | 部队tips信息板,监听可以增减信息展示条目 |
| OnInitPortMiniPanel | Port ID，列数 | 港口tips信息板,监听可以增减信息展示条目 |
| OnInitGateMiniPanel | Gate ID，列数 | 关卡信息板,监听可以增减信息展示条目 |
| OnInitBuildingMiniPanel | Building ID，列数 | 建筑tips信息板,监听可以增减信息展示条目 |
| OnGameSetting | 设置可用 | 游戏设置界面展示 |
| OnGameSettingApply | 无 | 应用游戏设置 |
| OnGameSettingCancel | 无 | 取消游戏设置 |
| OnPostProcessingChanged | 布尔 | 后处理开关变化 参数：bool enabled - true=启用后处理，false=禁用 由监听者（如 PostProcessVolume 控制器）负责实际启用/禁用场景中的后处理组件 |
| OnGameSave | Scenario ID，整数，布尔 | 剧本、存档槽序号、是否自动保存 |
| OnGameLoad | Scenario ID | 游戏加载 |
| OnDayUpdate | Scenario ID | 新天开始 |
| OnMonthUpdate | Scenario ID | 新月开始 |
| OnMonthStart | Scenario ID | 新月开始 |
| OnMonthEnd | Scenario ID | 新月结束 |
| OnYearUpdate | Scenario ID | 新年开始 |
| OnSeasonUpdate | Scenario ID | 新季节开始 |
| OnTurnStart | Scenario ID | 回合开始 |
| OnTurnEnd | Scenario ID | 回合结束 |
| OnPlayerEndTurn | Force ID，Scenario ID | 玩家结束回合 |
| OnForceTurnStart | Force ID，Scenario ID | 势力逻辑开始 |
| OnForceTurnEnd | Force ID，Scenario ID | 势力逻辑结束 |
| OnPlayerControl | Corps ID，Scenario ID | 玩家控制势力 |
| OnForceAIPrepare | Force ID，Scenario ID | 势力AI |
| OnForceAIStart | Force ID，Scenario ID | 势力 AI 开始 |
| OnForceAIEnd | Force ID，Scenario ID | 势力 AI 结束 |
| OnForceFall | Force ID，City ID，Troop ID | 当势力灭亡的时候 |
| OnWorldUnified | Force ID | 当某个势力统一天下的时候（占领了全地图所有城池） |
| OnForceGainTechniquePoint | Force ID，整数 | 势力及技巧点增量 |
| OnForceGainHegemonyPoint | Force ID，整数 | 势力及霸业点增量 |
| OnForceResearchComplete | Force ID，Technique ID | 势力研究完成 |
| OnForceChangeCounsellor | Force ID，Person ID | 势力更换军师 |
| OnDiscoverEnemyTroop | Force ID，City ID，Troop ID，Person ID | 发现敌方部队 |
| OnEnemyTroopFirstVisible | Troop ID，格坐标串 | 迷雾模式下敌方部队第一次进入玩家视野（每支部队只派发一次） |
| OnFogUpdated | 无 | 战争迷雾状态更新完成（全量或增量重算后由 FogSystem 派发） |
| OnBuildingCreated | Building ID，Scenario ID | 建筑对象加入剧本（新建 / 读档生成 / 编辑器放置） |
| OnBuildingDestroyed | Building ID，Scenario ID | 建筑对象从剧本移除（拆除 / 战斗摧毁） |
| OnBuildingComplete | Building ID，武将 ID 串 | 建筑建造完成 |
| OnBuildingUpgradeComplete | Building ID，武将 ID 串 | 建筑升级完成 |
| OnCorpsCreate | Corps ID，Scenario ID | 新建军团 |
| OnCorpsDelete | Corps ID，Scenario ID | 删除军团 |
| OnCityAIPrepare | City ID，Scenario ID | 城池AI |
| OnCityAIStart | City ID，Scenario ID | 城市 AI 开始 |
| OnCityAIEnd | City ID，Scenario ID | 城市 AI 结束 |
| OnCityTurnStart | City ID，Scenario ID | 城市回合开始 |
| OnCityTurnEnd | City ID，Scenario ID | 城市回合结束 |
| OnCityMonthStart | City ID，Scenario ID | 城市月初 |
| OnCitySeasonStart | City ID，Scenario ID | 城市季初 |
| OnCityStateFlagsChanged | City ID，整数，整数 | 城市状态标记位发生变化 |
| OnTroopAIStart | Troop ID，Scenario ID | 部队AI |
| OnTroopAIPrepare | Troop ID，Scenario ID | 部队 AI 准备 |
| OnTroopAIEnd | Troop ID，Scenario ID | 部队 AI 结束 |
| OnTroopLeaveCell | Troop ID，格坐标串，格坐标串 | 部队、原格、目标格 |
| OnTroopEnterCell | Troop ID，格坐标串，格坐标串 | 部队、目标格、原格 |
| OnTroopTurnStart | Troop ID，Scenario ID | 部队回合开始 |
| OnTroopTurnEnd | Troop ID，Scenario ID | 部队回合结束 |
| OnBuildingTurnStart | Building ID，Scenario ID | 建筑回合开始 |
| OnBuildingTurnEnd | Building ID，Scenario ID | 建筑回合结束 |
| OnTroopCreated | Troop ID，Scenario ID | 部队组建的时候 |
| OnTroopDestroyed | Troop ID，SangoObject ID，反击系数，Scenario ID | 部队溃灭的时候 |
| OnTroopClear | Troop ID，Scenario ID | 清理部队 |
| OnTroopChangeForce | Troop ID，Force ID，Force ID | 部队、原势力、新势力 |
| OnTroopBeforeInitSkill | Troop ID，Scenario ID | 部队属性重算的最早期：在兵种适性、战法列表、攻防移动力计算之前 |
| OnTroopBeforeCalculateAttribute | Troop ID，Scenario ID | 部队计算属性的时候 |
| OnTroopCalculateAttribute | Troop ID，Scenario ID | 计算部队属性 |
| OnTroopAfterCalculateAttribute | Troop ID，Scenario ID | 部队属性计算后 |
| OnTroopCalculateAttackBack | Troop ID，Troop ID，Skill ID，Scenario ID，可改整数 | 部队计算反击的时候 |
| OnCityFall | City ID，Force ID，Troop ID | 当城池沦陷的时候 |
| OnCityChangeForce | City ID，Force ID，Force ID | 城市、原势力、新势力 |
| OnCityCheckJobCost | City ID，工作 ID，武将 ID 串，可改整数 | 可监听改写工作花费 |
| OnCityJobResult | City ID，工作 ID，武将 ID 串，可改整数 | 可监听改写工作成果 |
| OnCityJobCounterResult | City ID，工作 ID，武将 ID 串，可改整数 | 可监听改写工作回合 |
| OnCityJobGainTechniquePoint | City ID，工作 ID，武将 ID 串，可改整数 | 可监听改写工作获取的技巧 |
| OnCityJobGainMerit | City ID，工作 ID，武将 ID 串，可改整数 | 可监听改写工作获取的经验 |
| OnCityJobSearchingWild | City ID，工作 ID，Person ID，可改整数 | 可监听改写发现人才的几率 |
| OnCityJobSearchingSettled | Person ID，City ID，整数，Person ID | 「探索人才」结算完成（演出结束后才抛） |
| OnCityCalculateMaxMorale | City ID，可改士气上限（整数） | 可监听改计算城池最大士气 |
| OnCityCalculateMaxGold | City ID，可改上限加成（整数） | 可监听改计算城池最大资金 |
| OnCityCalculateMaxFood | City ID，可改上限加成（整数） | 可监听改计算城池最大兵粮 |
| OnCityCalculateMaxItemStoreSize | City ID，可改上限加成（整数） | 可监听改计算城池最大仓库数量 |
| OnCityCalculateMaxTroops | City ID，可改上限加成（整数） | 可监听改计算城池最大士兵数 |
| OnCityCalculateMaxDurability | City ID，可改上限加成（整数） | 可监听改计算城池最大耐久 |
| OnCityCalculateDurabilityRecover | City ID，可改整数 | 每回合城池耐久自然回复量修正（技巧「培训工兵」用） |
| OnCityCalculateHarvest | City ID | 计算城池收入 |
| OnCityCalculateGoldHarvest | City ID，可改整数 | 计算资金收入 |
| OnCityCalculateGoldHarvestAfter | City ID，可改整数 | 资金收入计算后 |
| OnCityCalculateFoodHarvest | City ID，可改整数 | 计算粮食收入 |
| OnCityCalculateFoodHarvestAfter | City ID，可改整数 | 粮食收入计算后 |
| OnCityCalculateFoodCost | City ID，Scenario ID，可改整数 | 计算城市粮耗 |
| OnCityGainGoldHarvest | City ID，可改整数 | 城池获取资金收入 |
| OnCityGainFoodHarvest | City ID，可改整数 | 城池获取粮食收入 |
| OnTroopCalculateMaxTroops | City ID，Troop ID，可改整数 | 可监听改计算部队最大兵力 |
| OnCitySecurityChangeOnSeasonStart | City ID，可改整数 | 可监听改计算城池每季度治安下降值 |
| OnCitySecurityChangeOnMonthStart | City ID，可改整数 | 可监听改计算城池每月治安下降值 |
| OnCityResearchCost | City ID，武将 ID 串，Technique ID，可改资金，可改技巧点，可改回合数 | 可监听改写研究特定技巧的花费和时间 城市, 执行者, 科技, 资金花费, 技巧点花费, 时间（与 Technique.GetCost 一致） |
| OnBuildingCalculateFoodGain | BuildingBase ID，可改整数 | 可监听改计算建筑兵粮产出 |
| OnBuildingCalculateGoldGain | BuildingBase ID，可改整数 | 可监听改计算建筑资金产出 BuildingBase, OverrideData |
| OnBuildingCalculatePopulationGain | BuildingBase ID，可改整数 | 可监听改计算建筑人口增长率 BuildingBase, OverrideData |
| OnBuildingCalculateProduct | BuildingBase ID，可改整数 | 可监听改计算建筑人口增长率 BuildingBase, OverrideData |
| OnBuildingProduceItem | BuildingBase ID，整数，可改整数 | 建筑生产出的物品真正入库前派发，可修改入库数量 |
| OnBuildCalculateAttackBack | Troop ID，格坐标串，BuildingBase ID，Skill ID，可改整数 | 可监听改计算建筑反击攻击力 |
| OnPersonLevelUp | Person ID | 武将升级事件 |
| OnPersonInjury | Person ID，Troop ID | 武将负伤事件：伤病等级被加重之后触发（受伤武将, 造成伤害的部队，可能为空） |
| OnPersonCheckInjury | Person ID，SangoObject ID，可改布尔 | 询问某武将能否负伤：免伤效果在这里拦截（如特技 #53 护卫），把 canInjure 设为 false 即免疫本次伤病 |
| OnPersonCheckBattleDeath | Person ID，SangoObject ID，可改布尔 | 询问某武将能否战死：免死效果在这里拦截（如特技 #53 护卫），把 canDie 设为 false 即免于本次战死 |
| OnPersonDied | Person ID，Force ID，字符串 | 武将死亡事件：Person.Dead 完成全部死亡处理（摘名册 / 清任务 / 君主继承）之后派发 |
| OnPersonEquipmentChanged | Person ID | 武将装备变更事件 |
| OnPersonActionOver | Person ID | 当武将行动完 |
| OnForcePersonLoyaltyChangeProbability | Force ID，可改整数 | 势力忠诚换季衰减概率 |
| OnForcePersonLoyaltyChange | Force ID，Person ID，可改布尔 | 势力武将换季忠诚变化结算 |
| OnTroopCalculateTechniquePoint | Troop ID，布尔，可改整数 | 部队计算本次获得的技巧点 |
| OnTroopBeforeCalculateSkillSuccess | Troop ID，Skill ID，格坐标串，可改整数 | 可监听改计算战法成功率(百分比) 必爆, 设置100则为必中, 设置为0则必不中 |
| OnTroopAfterCalculateSkillSuccess | Troop ID，Skill ID，格坐标串，可改整数 | 可监听改计算战法成功率(百分比) |
| OnTroopBeforeCalculateSkillCritical | Troop ID，Skill ID，格坐标串，可改整数 | 可监听改计算战法暴击率(百分比) 必爆, 设置100则为必爆, 设置为0则必不爆 |
| OnTroopAfterCalculateSkillCritical | Troop ID，Skill ID，格坐标串，可改整数 | 可监听改计算战法暴击率(百分比) |
| OnTroopCalculateSkillCriticalFactor | Troop ID，Skill ID，格坐标串，可改整数 | 可监听改计算战法暴击时的伤害倍率(百分比) |
| OnTroopCheckBuff | Troop ID，整数，可改布尔 | 询问"是否允许给这支部队施加状态" |
| OnTroopBuffApplied | Troop ID，整数，SangoObject ID，整数 | 部队已经获得某个状态之后的派发点 |
| OnTroopCheckSkillOffset | Troop ID，Troop ID，可改布尔 | 询问"是否允许这支部队被战法位移" |
| OnBuildingCheckDurabilityDamage | BuildingBase ID，SangoObject ID，可改整数 | 询问"这栋建筑本次受到的耐久伤害是否要修正"（坚城 / 固守：城池耐久伤害降低） |
| OnItemGranted | City ID，Person ID，ItemType ID | 道具授予完成后派发（一次性消耗品在这里生效并移除自身，如万寿果） |
| OnPersonRecruitProbability | Person ID，Person ID，整数，可改整数 | 询问"登用武将的最终成功率"（伯乐 / 蜀相 / 论客等人事类特技） |
| OnPersonSeekOfficeAccepted | Person ID，Force ID，City ID | 在野武将求仕成功并入仕 |
| OnPersonSeekOfficeDecided | Person ID，Force ID，布尔 | 在野武将求仕被答复（true = 接纳，false = 婉拒） |
| OnCityCalculateBuildingKeepCount | City ID，Troop ID，可改整数 | 询问"城陷时攻方可保留多少座内政设施"（安民：占领城池保留建筑） |
| OnTroopChangeTroops | Troop ID，SangoObject ID，反击系数，可改整数 | 当部队兵力变化时（数值修正入口） |
| OnTroopCalculateAuraDamageReduce | Troop ID，SangoObject ID，反击系数，可改整数 | 部队受到伤害时收集"范围减伤"（多个设施/光环取最大值，不连乘） |
| OnCombatDuelFinished | 施放 Troop ID，目标 Troop ID，Skill ID，原伤害，结算伤害，单挑 | 单挑结算完成（统一上下文：胜方/败方/主将/结果/败方坐标） |
| OnCombatTroopDestroyed | 施放 Troop ID，目标 Troop ID，Skill ID，原伤害，结算伤害，单挑 | 部队被击破（统一上下文：施术者/目标/坐标/伤害前后） |
| OnCombatDamageCalculated | 施放 Troop ID，目标 Troop ID，Skill ID，原伤害，结算伤害，单挑 | 战法伤害结算完成（统一上下文） |
| OnCombatHit | 施放 Troop ID，目标 Troop ID，Skill ID，原伤害，结算伤害，单挑 | 命中判定成功（伤害结算前，统一上下文；damageBefore/After 尚未填充） |
| OnBuildingAttackBackSettled | Troop ID，BuildingBase ID，整数 | 据点反击已经结算完伤害之后的通知 |
| OnCityCalculateWorkSpeed | City ID，工作 ID，武将 ID 串，原值，预览，可改速度百分比 | 内政工作速度计算（预览 / 提交共用） |
| OnTroopChangeMorale | Troop ID，整数，可改整数 | 当部队气力变化时 |
| OnCorpsActionPointChange | Corps ID | 当部队兵力变化时 |
| OnTroopActionOver | Troop ID | 当部队结束行动时 |
| OnTroopMissionChanged | Troop ID | 当部队任务发生变更时（SetMission / ClearMission） |
| OnSkillCalculateAttribute | Troop ID，Skill ID | 技能实例计算属性时 |
| OnSkillDamageTroop | Skill ID，Troop ID，可改整数 | 技能实例命中敌人时候 |
| OnSkillDamageTroopAfter | Skill ID，Troop ID，可改整数 | 技能实例命中敌人之后 |
| OnSkillDamageBuildingTroops | Skill ID，BuildingBase ID，可改整数 | 技能实例命中建筑士兵 |
| OnSkillDamageBuildingDurability | Skill ID，BuildingBase ID，可改整数 | 技能实例命中建筑耐久 |
| OnTroopSkillOffset | Troop ID，Troop ID，整数 | 战法的位移效果把敌方部队推走之后（施法部队, 被位移部队, 位移格数） |
| OnSkillActionOver | Skill ID | 技能实例效果触发结束 |
| OnSkillActionEnd | Skill ID，格坐标串，Troop ID，BuildingBase ID | 技能实例效果触发结束 |
| OnTroopSkillFailed | Troop ID，Troop ID，布尔 | 对部队施法失败并结算完毕（施法方、原目标、是否计略） |
| OnTroopAssistAttack | Troop ID，Troop ID | 援攻开始演出（援军、敌军） |
| OnFireAdd | Skill ID，Fire ID | 放火 |
| OnPersonEscape | Person ID，SangoObject ID | 当武将逃跑时 |
| OnPersonRelease | Person ID，Force ID | 当俘虏被释放时 |
| OnPersonExecute | Person ID，Force ID | 当俘虏被斩杀时 |
| OnPersonCaptured | Person ID，Troop ID | 当武将被俘虏时 |
| OnPersonChangeBelongCity | Person ID，City ID，City ID | 武将、原城市、新城市 |
| OnPersonChangCurrentCity | Person ID，City ID，City ID | 武将改变所在城市 |
| OnPersonUpgradeOfficial | Person ID，Official ID | 武将官职晋升 |
| OnDuelChallengeRequest | Troop ID，Troop ID | 当有人提出单挑请求时（参数为挑战方与应战方部队） |
| OnDuelStart | Troop ID，Troop ID | 当单挑开始时（参数为参与单挑的挑战方与应战方部队） |
| OnDuelFinished | 胜方队号 | 当单挑进行中，结果已确定、开始应用结果时（参数为单挑本体） |
| OnDuelEnd | 胜方队号 | 当单挑整体结束时（参数为单挑本体，附带胜负队伍与结果） |
| OnDebateChallengeRequest | Person ID，Person ID | 当有人请求发起舌战时（参数为挑战方与应战方武将） |
| OnDebateStart | Person ID，Person ID | 当舌战开始时（参数为挑战方与应战方武将） |
| OnDebateEnd | 胜方编号 | 当舌战整体结束时（参数为舌战本体，胜负与胜利方式在 Param 里） |
| OnGetJobCostAP | JobType ID，整数，可改整数 | 当获取工作AP消耗的时候 |
| OnGetJobCost | JobType ID，整数，可改整数 | 当获取工作花费的时候 |
| OnGetJobMeritGain | JobType ID，整数，可改整数 | 当获取工作功绩的时候 |
| OnGetJobTPGain | JobType ID，整数，可改整数 | 当获取工作技巧的时候 |
| OnDiplomacyAlliance | Force ID，Force ID，布尔 | 执行结盟 |
| OnDiplomacyTruce | Force ID，Force ID，布尔 | 执行停战 |
| OnDiplomacyDeclareWar | Force ID，Force ID，布尔 | 执行宣战 |
| OnDiplomacySendGift | Force ID，Force ID，整数，布尔 | 执行送礼 |
| OnDiplomacyRequestTechnique | Force ID，Force ID，整数，布尔 | 执行请求技术 |
| OnDiplomacyRequestTroops | Force ID，Force ID，整数，布尔 | 执行请求兵力 |
| OnDiplomacyTrade | Force ID，Force ID，布尔 | 执行通商 |
| OnDiplomacyMarriage | Force ID，Force ID，布尔 | 执行和亲 |
| OnDiplomacyAllianceRequest | Force ID，Force ID，布尔 | 执行请求结盟 |
| OnDiplomacyTruceRequest | Force ID，Force ID，布尔 | 执行请求停战 |
| OnDiplomacyBreakAlliance | Force ID，Force ID，布尔 | 撕毁条约 |
| OnDiplomacyRansom | Force ID，Force ID，整数，布尔 | 执行赎回俘虏 |
| OnDiplomacyAnnex | Force ID，Force ID，布尔 | 执行劝降（原版 Annex） |
| OnDiplomacyExchange | Force ID，Force ID，整数，布尔 | 执行俘虏交换（原版 Exchange） |
| OnDiplomacyReinforce | Force ID，Force ID，整数，布尔 | 执行请求援军（原版 Reinforce） |
| DialogClose | 无 | 对话关闭 |
| DialogShow | Person ID，字符串，回调存在，回调存在 | 武将、文本、两个原生回调是否存在 |
| OnGameInit | 无 | 游戏初始化开始 |
| OnGamePause | 无 | 暂停游戏 |
| OnGameResume | 无 | 恢复游戏 |
| OnGameShutdown | 无 | 游戏退出前 |

## 剧情效果（68）

表中使用游戏编辑器的参数名，大小写敏感。槽位用 mod.ref 或 mod.cell 传入。详见 [调用示例](LuaMod.md)。

| 效果名 | 参数 | 说明 |
| --- | --- | --- |
| CityAddGold | CitySlot，Value | 城市加金。给指定城市增加金钱，超出金库上限的部分丢弃 |
| CityAddFood | CitySlot，Value | 城市加粮。给指定城市增加粮草，超出粮仓上限的部分丢弃 |
| CityAddSecurity | CitySlot，Value | 城市治安增减。增减指定城市的治安（0~100） |
| CityAddTroop | CitySlot，Value | 城市兵力增减。增减指定城市的驻扎兵力，超出上限的部分丢弃 |
| CityAddDurability | CitySlot，Value | 城市耐久增减。增减指定城市的耐久，夹在耐久上限内 |
| CityChangeGovernor | CitySlot，Slot | 更换太守。把指定武将设为该城的太守（典韦、张辽这类任命桥段） |
| CityChangeBelong | CitySlot，ForceSlot，CorpsSlot | 城池易主。把城市移交给指定势力（自动落到该势力的第一军团） |
| CityAddCommerce | CitySlot，Value | 城市商业增减。增减指定城市的商业值，超出上限的部分丢弃 |
| CityAddAgriculture | CitySlot，Value | 城市农业增减。增减指定城市的农业值，超出上限的部分丢弃 |
| CityAddPopulation | CitySlot，Value | 城市人口增减。增减指定城市的人口，超出上限的部分丢弃 |
| CityAddMorale | CitySlot，Value | 城市民心增减。增减指定城市的民心，夹在 0~该城民心上限之间 |
| CityAddPrisoner | CitySlot，PersonSlot | 收押俘虏。把指定武将关押进该城（自动加入城的俘虏名单） |
| CityReleasePrisoner | CitySlot，PersonSlot | 释放俘虏。把指定武将从此城的俘虏名单中释放 |
| CityRename | CitySlot，Text | 城市改名。修改城市名（如把许昌改为许都） |
| CitySetGold | CitySlot，Value | 设置城市金钱。把城市金钱直接设为指定值（夹在金库上限内），用于剧情校准 |
| ForceSetDiplomacy | ForceSlot，OtherSlot，Type，Duration | 建立盟约。让两个势力结盟/停战/通商；Type 取 Alliance/Truce/Trade |
| ForceBreakAlliance | ForceSlot，OtherSlot，Type | 破除盟约。解除两个势力之间的盟约；Type 取 Alliance/Truce/Trade |
| ForceAddTechnique | ForceSlot，TechniqueId | 授予技巧。给势力点亮一项技巧（自动重建科技树与可建建筑表） |
| ForceCompleteResearch | ForceSlot | 完成当前研究。立即完成该势力正在研究的技巧（没有在研则跳过） |
| SetFlag | Flag，Value，Scope | 设置事件旗标。写入一个旗标，供其他事件用 FlagCheck 条件读取 |
| SetVar | Var，Value，Op | 设置事件变量。写入或增减本事件的私有变量，可被 #名字 引用 |
| ForceSetGovernor | ForceSlot，PersonSlot | 更换君主。把指定武将设为该势力的君主（托孤、禅让等） |
| ForceSetCounsellor | ForceSlot，PersonSlot | 更换军师。把指定武将设为该势力的军师（三顾茅庐后诸葛亮任军师） |
| ForceSetHegemonyPoint | ForceSlot，Value | 设置霸业点。把势力霸业点直接设为指定值（不累加，用于剧情校准） |
| ForceSetFightPower | ForceSlot，Value | 设置势力战力。临时设置势力战力显示值（会被引擎重算覆盖，仅用于演出） |
| CorpsAddGold | CorpsSlot，Value | 军团加金。给指定军团增加金钱（军团无金库上限，只保证不为负） |
| CorpsAddFood | CorpsSlot，Value | 军团加粮。给指定军团增加粮草（军团无粮仓上限，只保证不为负） |
| ForceExtinguish | ForceSlot | 势力灭亡。让指定势力灭亡（执行前必须先移交其所有城池） |
| ForceChangeTitle | ForceSlot，Title | 变更爵位。把指定势力的爵位设为指定 Id（Title 参数：8=公 9=王 10=皇帝） |
| ForceSetNation | ForceSlot，Nation | 设定国号。把指定势力的国号设为指定 Id（Nation 参数） |
| ForceDeclareEmperor | ForceSlot，Nation | 称帝。势力称帝：爵位设为皇帝并宣告汉室衰微（可选 Nation 参数设定国号） |
| PersonSetLoyalty | Slot，Value | 设置武将忠诚。把忠诚直接设为指定值（建议用 GrowthPlace 键而非写死数字） |
| PersonAddLoyalty | Slot，Value | 增减武将忠诚。在当前忠诚基础上增减，结果夹在 0~255 |
| PersonRecruit | Slot，RecruitorSlot，CitySlot，ForceSlot | 登用武将。让目标武将加入指定势力的指定城池（三顾茅庐、招降等） |
| PersonJoinForce | Slot，ForceSlot，CitySlot，Loyalty | 武将加入势力。让武将直接加入指定势力（剧情归顺 / 出山），可选落城与忠诚；不走登用判定 |
| PersonSwornBrothers | Slots | 结义。把多个武将结为异姓兄弟，带来不掉忠/援助/同心加气等收益 |
| PersonAppear | Slot，CitySlot | 武将登场。让未登场的武将出现在指定城市（在野状态） |
| PersonSetVisible | Slot，CitySlot | 发现武将。把未发现的武将变为可见；给了 CitySlot 就落到该城在野名单 |
| PersonExecute | Slot，KillerSlot | 处决武将。斩杀或赐死目标武将，会广播 OnPersonExecute |
| PersonDie | Slot，Cause | 武将死亡。让武将死亡；Cause 表示死法（战死/病逝/自刎/遇刺） |
| PersonRelease | Slot | 释放武将。解除目标武将的俘虏身份 |
| PersonLeaveToWild | Slot | 武将下野。让武将脱离势力成为在野 |
| PersonChangeCurrentCity | Slot，CitySlot | 武将迁城。把武将调到指定城市 |
| PersonAddMerit | Slot，Value | 武将加功绩。给武将增加功绩（数值建议走 GainPlace 键） |
| PersonAddExp | Slot，Value | 武将加经验。给武将增加武将经验（数值建议走 GainPlace 键） |
| PersonAddAttribute | PersonSlot，Kind，Value | 武将属性增减。增减武将五维基础值；Kind 取 command/strength/intelligence/politics/glamour |
| PersonAddAbility | PersonSlot，Kind，Value | 武将适性增减。增减兵种适性等级；Kind 取 spear/halberd/crossbow/ride/water/machine |
| PersonSetInjury | PersonSlot，Value | 设置武将伤病。直接设置武将的伤病值，0 表示痊愈 |
| PersonAddFeature | PersonSlot，FeatureId | 授予特技。给武将添加一个特技（已拥有则跳过） |
| PersonRemoveFeature | PersonSlot，FeatureId | 移除特技。移除武将的一个特技（没有则跳过） |
| PersonSetOfficial | PersonSlot，OfficialId | 设置官职。把武将的官职设为指定 Id（0 表示免官） |
| PersonAddLike | PersonSlot，OtherSlot | 添加亲爱关系。让两名武将互相成为亲爱武将（影响援助与登用） |
| PersonAddHate | PersonSlot，OtherSlot | 添加厌恶关系。让两名武将互相成为厌恶武将（影响登用与舌战） |
| PersonSetSpouse | PersonSlot，OtherSlot | 结为夫妻。让两名武将结为配偶（双向关系） |
| PersonHeal | PersonSlot | 治疗武将。把武将的伤病值清零（华佗医治、伤愈复出） |
| PersonSetFather | PersonSlot，OtherSlot | 设置父亲。把指定武将设为目标武将的父亲（用于血缘剧情） |
| PersonSetBrother | PersonSlot，OtherSlot | 设置兄弟。让两名武将互为兄弟（双向写入） |
| PersonSetLevel | PersonSlot，LevelId | 设置等级。把武将等级设为指定 Id（从 CommonData.PersonLevels 取） |
| TroopAddTroops | TroopSlot，Value | 部队兵力增减。增减部队兵力，超出编制上限的部分丢弃 |
| TroopAddMorale | TroopSlot，Value | 部队士气增减。增减部队士气，夹在 0~当前士气上限之间 |
| TroopAddEnergy | TroopSlot，Value | 部队行动力增减。增减部队行动力（无上限，只保证非负） |
| TroopSetBuildPower | TroopSlot，Value | 设置攻城力。直接设置部队的攻城力（冲车、投石等装备加成的临时修正） |
| TroopCreate | CitySlot，PersonSlot，X，Y，Troops | 创建部队。在指定坐标创建一支部队（先入城初始化再移出，绝不留在城市格） |
| TroopDisband | TroopSlot | 解散部队。立即解散指定部队（走引擎完整收尾流程，含释放俘虏） |
| TroopTeleport | TroopSlot，X，Y | 部队瞬移。把部队直接移动到指定坐标（不检查路径与移动力） |
| TroopChangeType | TroopSlot，LandTroopTypeId，WaterTroopTypeId | 更换兵种。更换部队的陆上/水上兵种并重算战法与属性 |
| ForceAddTechniquePoint | Slot，Value，ResultVar | 势力加技巧点。按剧本倍率结算技巧点，可用 ResultVar 保存实际增量 |
| ForceAddHegemonyPoint | Slot，Value | 势力加霸业点。给指定势力增加霸业点（需明显大于自然增长才有感知） |

## 剧本参数（212）

使用 mod.data.get("rules", 1, 字段名)。末列是源码初值，实际值以当前剧本为准。范围是 Lua 接口的输入限制，调平衡时请结合初值小幅修改。

| 字段 | 类型 | 权限或范围 | 源码初值 |
| --- | --- | --- | --- |
| ApplyEdit | bool | 只读 | false |
| maxNameLength | int | 只读 | DefaultMaxNameLength |
| ActionPointLimit | int | 0 ～ 1000000 | 255 |
| ActionPointFactor | float | 0 ～ 1000000 | 1 |
| aiActionPointBase | int | 0 ～ 1000000 | DefaultAIActionPointBase |
| AgeEnabled | bool | 可写 | true |
| EnableAgeAbilityFactor | bool | 可写 | true |
| maxActiveFeatureCount | int | 只读 | DefaultMaxActiveFeatureCount |
| maxCustomTroopTeamCount | int | 只读 | DefaultMaxCustomTroopTeamCount |
| aiInfiniteActionPoint | bool | 可写 | false |
| treasuryLimitBase | int | 0 ～ 1000000 | 0 |
| treasuryLimitPerCity | int | 0 ～ 1000000 | 0 |
| itemChangeTechniqueCost | int | 0 ～ 1000000 | 50 |
| maxForceTechniquePoint | int | 0 ～ 1000000 | 100000 |
| techniquePointGainFactor | float | 0 ～ 1000000 | 1f |
| attributeExpGainFactor | float | 0 ～ 1000000 | 1f |
| abilityExpGainFactor | float | 0 ～ 1000000 | 1f |
| fight_base_damage | float | 0 ～ 1000000 | 64 |
| fight_base_troops_need | float | 1 ～ 1000000 | 2000 |
| fight_base_troop_count | float | 1 ～ 1000000 | 200 |
| troopDamageMethod | string | 只读 | "Open311" |
| garrisonDamageMethod | string | 只读 | "Open311" |
| durabilityDamageMethod | string | 只读 | "Open311" |
| difficulty | int | 只读 | 1 |
| aiTurnAddGold | int | 0 ～ 1000000 | 0 |
| aiTurnAddFood | int | 0 ～ 1000000 | 0 |
| aiTurnAddTroops | int | 0 ～ 1000000 | 0 |
| aiTurnAddArms | int | 0 ～ 1000000 | 0 |
| recruitableLine | float | 0 ～ 1000000 | 96 |
| playerRecruitAdd | int | -1000000 ～ 1000000 | 0 |
| agriculture_add_food | int | 0 ～ 1000000 | 10 |
| commerce_add_gold | int | 0 ～ 1000000 | 1 |
| fight_troop_attack_strength_factor | int | 0 ～ 1000000 | 7000 |
| fight_troop_attack_intelligence_factor | int | 0 ～ 1000000 | 1000 |
| fight_troop_attack_command_factor | int | 0 ～ 1000000 | 2000 |
| fight_troop_attack_politics_factor | int | 0 ～ 1000000 | 0 |
| fight_troop_attack_glamour_factor | int | 0 ～ 1000000 | 0 |
| fight_troop_defence_strength_factor | int | 0 ～ 1000000 | 1000 |
| fight_troop_defence_intelligence_factor | int | 0 ～ 1000000 | 2000 |
| fight_troop_defence_command_factor | int | 0 ～ 1000000 | 7000 |
| fight_troop_defence_politics_factor | int | 0 ～ 1000000 | 0 |
| fight_troop_defence_glamour_factor | int | 0 ～ 1000000 | 0 |
| moveAbilityFactor | int | 0 ～ 1000000 | 100 |
| fogOfWarEnabled | bool | 只读 | false |
| fogAllExplored | bool | 只读 | false |
| fogDefaultSight | int | 只读 | 4 |
| fogTroopSight | int | 只读 | 4 |
| fogCitySight | int | 只读 | 6 |
| fogUnexploredColor | int | 只读 | unchecked((int)0xFFD9C8A8) |
| fogExploredColor | int | 只读 | unchecked((int)0xBF101018) |
| hantuPopulationEnabled | bool | 可写 | false |
| hantuPopulationGrowthPreset | int | 3 ～ 5 | 4 |
| populationLimitBase | int | 0 ～ 1000000 | 10000 |
| populationLimitPerLevel | int | 0 ～ 1000000 | 5000 |
| baseFoodCostInTroop | float | 0 ～ 1000000 | 0.1f |
| baseFoodCostInCity | float | 0 ～ 1000000 | 0.025f |
| runawayWhenCityFoodNotEnough | float | 0 ～ 1000000 | 0.1f |
| securityInfluenceMax | float | 0 ～ 1000000 | 70 |
| securityInfluence | float | 0 ～ 1000000 | 0.1f |
| securityInfluenceRecruitTroops | float | 0 ～ 1000000 | 0.005f |
| BuildMaxTurn | int | 1 ～ 1000000 | 10 |
| buildDirectMaxLevel | bool | 可写 | false |
| AIAttackProtectedCount | int | 0 ～ 1000000 | 12 |
| foodFactor | float | 0 ～ 1000000 | 1f |
| goldFactor | float | 0 ～ 1000000 | 1f |
| playerFoodFactor | float | 0 ～ 1000000 | 1f |
| playerGoldFactor | float | 0 ～ 1000000 | 1f |
| captureChangceWhenCityFall | int | 0 ～ 1000000 | 10 |
| captureChangceWhenLastCityFall | int | 0 ～ 1000000 | 40 |
| captureChangceWhenTroopFall | int | 0 ～ 1000000 | 5 |
| captureChangceWhenDuelWin | int | 0 ～ 1000000 | 70 |
| minTroopsKeepWhenAttack | int | 0 ～ 1000000 | 15000 |
| minFoodKeepWhenAttack | int | 0 ～ 1000000 | 10000 |
| minTroopsKeepWhenDefence | int | 0 ～ 1000000 | 6000 |
| minFoodKeepWhenDefence | int | 0 ～ 1000000 | 1000 |
| defeatTroopCanGainGoldFactor | int | 0 ～ 1000000 | 60 |
| defeatTroopCanGainFoodFactor | int | 0 ～ 1000000 | 30 |
| skillSuccessRateAddByAbility | int | 0 ～ 1000000 | 5 |
| skillCriticalRateAddByAbility | int | 0 ～ 1000000 | 1 |
| baseSkillCriticalRate | int | 0 ～ 1000000 | 5 |
| skillCriticalRateAddByStength | int | 0 ～ 1000000 | 1 |
| skillCriticalFactor | int | 0 ～ 1000000 | 120 |
| skillDuelChance | int | 0 ～ 1000000 | 5 |
| duelLifeMode | int | 只读 | 0 |
| duelDeathMode | int | 只读 | 1 |
| duelDisableFirstTurnKill | bool | 可写 | false |
| duelDisableCapture | bool | 可写 | false |
| duelDisableAIRetreat | bool | 可写 | false |
| debateDisableCritical | bool | 可写 | false |
| debateChanceWhenDiplomacyFail | int | 0 ～ 1000000 | 5 |
| debateChanceWhenRecruitFail | int | 0 ～ 1000000 | 10 |
| debateAllowAIVsAI | bool | 可写 | true |
| securityChangeOnSeasonStart | int | -1000000 ～ 1000000 | -5 |
| securityChangeOnMonthStart | int | -1000000 ～ 1000000 | 0 |
| baseEscapeProbabllity | int | 0 ～ 1000000 | 100 |
| baseEscapeProbablilityAddByTurn | int | 0 ～ 1000000 | 50 |
| pathfindingSafeCount | int | 只读 | 10000000 |
| lifeMode | int | 只读 | 3 |
| battleDeathMode | int | 只读 | 1 |
| baseFireDamage | int | 0 ～ 1000000 | 320 |
| fireSpreadEnabled | bool | 可写 | true |
| fireSpreadMaxChance | int | 0 ～ 1000000 | 50 |
| fireSpreadTerrainRateMax | int | 0 ～ 1000000 | 25 |
| fireSpreadMaxPerTurn | int | 0 ～ 1000000 | 2 |
| fireSpreadMaxLifespan | int | 0 ～ 1000000 | 3 |
| fireSpreadMaxGeneration | int | 0 ～ 1000000 | 4 |
| fireSpreadDecayPerGeneration | int | 0 ～ 1000000 | 20 |
| eventSystemEnabled | bool | 只读 | false |
| coalitionMinPlayerCityCount | int | 0 ～ 1000000 | 10 |
| coalitionSeasonChance | int | 0 ～ 1000000 | 20 |
| coalitionDurationTurns | int | 0 ～ 1000000 | 72 |
| diplomacySendGiftAmount | int | 0 ～ 1000000 | 1000 |
| diplomacyTradeGoldIncrease | int | 0 ～ 1000000 | 50 |
| diplomacyAllianceDuration | int | 0 ～ 1000000 | 36 |
| diplomacyTruceDuration | int | 0 ～ 1000000 | 18 |
| diplomacyTradeDuration | int | 0 ～ 1000000 | 24 |
| diplomacyFailedBasePenalty | int | -1000000 ～ 1000000 | 3 |
| cityStrategyRateCoefficient | int | 0 ～ 1000000 | 100 |
| cityStrategyIntelligenceFactor | int | 0 ～ 1000000 | 2 |
| cityStrategyRateMin | int | 0 ～ 1000000 | 1 |
| cityStrategyRateMax | int | 0 ～ 1000000 | 100 |
| cityStrategyDetectedRateLine | int | 0 ～ 1000000 | 50 |
| cityStrategyDetectedPenalty | int | -1000000 ～ 1000000 | 4 |
| cityStrategyTwoTigersRelationDecrease | int | 0 ～ 1000000 | 30 |
| cityStrategyWarTriggerRelation | int | 0 ～ 1000000 | 20 |
| cityStrategyFailedPenalty | int | -1000000 ～ 1000000 | 8 |
| cityStrategyRumorLoyaltyDropMin | int | 0 ～ 1000000 | 8 |
| cityStrategyRumorLoyaltyDropMax | int | 0 ～ 1000000 | 15 |
| cityStrategyRumorGiriDivisor | int | 1 ～ 1000000 | 2 |
| cityStrategyRumorSecurityDropMin | int | 0 ～ 1000000 | 6 |
| cityStrategyRumorSecurityDropMax | int | 0 ～ 1000000 | 12 |
| cityStrategyRumorCaptureBaseRate | int | 0 ～ 1000000 | 30 |
| cityStrategyRumorCaptureReliefLine | int | 0 ～ 1000000 | 70 |
| cityStrategyRumorCaptureReliefPerPoint | int | 0 ～ 1000000 | 1 |
| cityStrategyRumorCaptureMin | int | 0 ～ 1000000 | 5 |
| cityStrategyGrudgeKeepTurns | int | 0 ～ 1000000 | 6 |
| cityStrategyRumorLoyaltyFloor | int | 0 ～ 1000000 | 45 |
| cityStrategyRumorImmunityTurns | int | 0 ～ 1000000 | 5 |
| cityStrategyRumorVictimRewardTurns | int | 0 ～ 1000000 | 6 |
| cityStrategyRumorVictimRewardBoost | int | 0 ～ 1000000 | 1 |
| recruitForeignRelationPenalty | int | -1000000 ～ 1000000 | 3 |
| recruitForeignRelationPenaltyFailed | int | -1000000 ～ 1000000 | 1 |
| recruitBaseCompatibility | int | 0 ～ 1000000 | 25 |
| maxUnitTransportTroops | int | 0 ～ 1000000 | DefaultMaxUnitTransportTroops |
| maxUnitTransportFood | int | 0 ～ 1000000 | DefaultMaxUnitTransportFood |
| maxUnitTransportGold | int | 0 ～ 1000000 | DefaultMaxUnitTransportGold |
| maxUnitEquipmentQuantity | int | 0 ～ 1000000 | DefaultMaxUnitEquipmentQuantity |
| maxUnitCrewEquipmentQuantity | int | 0 ～ 1000000 | 100 |
| recruitWildLoyaltyBase | int | 0 ～ 1000000 | 70 |
| recruitDefaultArgumentationId | int | 只读 | 3 |
| recruitBaseSuccessRate | int | 0 ～ 1000000 | 45 |
| recruitCompatibilityFactorNumerator | int | 0 ～ 1000000 | 1 |
| recruitCompatibilityFactorDenominator | int | 1 ～ 1000000 | 5 |
| recruitLoyaltyInfluenceBase | int | 0 ～ 1000000 | 18 |
| recruitLoyaltyInfluenceNumerator | int | 0 ～ 1000000 | 5 |
| recruitLoyaltyInfluenceDenominator | int | 1 ～ 1000000 | 100 |
| recruitMinGlamour | int | 0 ～ 1000000 | 30 |
| recruitGlamourFactorNumerator | int | 0 ～ 1000000 | 3 |
| recruitGlamourFactorDenominator | int | 1 ～ 1000000 | 5 |
| recruitLikePersonInfluence | int | -1000000 ～ 1000000 | 15 |
| recruitParentChildInfluence | int | -1000000 ～ 1000000 | 15 |
| recruitHatePersonInfluence | int | -1000000 ～ 1000000 | 15 |
| recruitPrisonerInfluence | int | -1000000 ～ 1000000 | 15 |
| diplomacyDebateFeatureBonus | int | -1000000 ～ 1000000 | 30 |
| diplomacyDebateBusinessMask | int | 0 ～ 1000000 | 7 |
| hantuRefugeeTribalFixed | int | 0 ～ 1000000 | 10 |
| hantuRefugeeNormalFixed | int | 0 ～ 1000000 | 5 |
| hantuRefugeeTribalVariation | int | 0 ～ 1000000 | 40 |
| hantuRefugeeNormalVariation | int | 0 ～ 1000000 | 20 |
| hantuRefugeeRollDivisor | int | 1 ～ 1000000 | 6 |
| hantuRefugeeFeatureOffset | int | -1000000 ～ 1000000 | 47000 |
| hantuWeiyaTreasureFeatureId | int | 只读 | 32025 |
| diplomacyAllianceSuccessBase | int | 0 ～ 1000000 | 110 |
| diplomacyAllianceDebateBase | int | 0 ～ 1000000 | 100 |
| diplomacyCeasefireSuccessBase | int | 0 ～ 1000000 | 80 |
| diplomacyCeasefireDebateBase | int | 0 ～ 1000000 | 70 |
| recruitRandomMax | int | 1 ～ 1000000 | 5 |
| recruitGovernorGlamourFactor | int | 0 ～ 1000000 | 5 |
| recruitFirstDiscoveryBonus | int | -1000000 ～ 1000000 | 15 |
| recruitBaseGiri | int | 0 ～ 1000000 | 10 |
| recruitMaxGiri | int | 0 ～ 1000000 | 15 |
| recruitGiriLoyaltyFactor | int | 0 ～ 1000000 | 2 |
| seekOfficeEnabled | int | 0 ～ 1000000 | 1 |
| seekOfficeBaseScore | int | -1000000 ～ 1000000 | 0 |
| seekOfficeCompatibilityStep | int | 1 ～ 1000000 | 25 |
| seekOfficeCompatibilityWeight | int | -1000000 ～ 1000000 | 4 |
| seekOfficeMinWildMonths | int | 0 ～ 1000000 | 6 |
| seekOfficeWildMonthWeightNum | int | 0 ～ 1000000 | 1 |
| seekOfficeWildMonthWeightDen | int | 1 ～ 1000000 | 6 |
| seekOfficeWildMonthCap | int | 0 ～ 1000000 | 36 |
| seekOfficeLikePersonWeight | int | -1000000 ～ 1000000 | 5 |
| seekOfficeLikePersonCap | int | 0 ～ 1000000 | 10 |
| seekOfficeKinshipWeight | int | -1000000 ～ 1000000 | 25 |
| seekOfficeGlamourWeight | int | -1000000 ～ 1000000 | 20 |
| seekOfficeSmallForceCities | int | 0 ～ 1000000 | 2 |
| seekOfficeSmallForceBonus | int | -1000000 ～ 1000000 | 1 |
| seekOfficeChanceDivisor | int | 1 ～ 1000000 | 1 |
| seekOfficeMinChance | int | 0 ～ 1000000 | 1 |
| seekOfficeMaxChance | int | 0 ～ 1000000 | 50 |
| seekOfficePlayerOffersPerMonth | int | 0 ～ 1000000 | 5 |
| seekOfficeMonthlyBudget | int | 0 ～ 1000000 | 0 |
| seekOfficeRejectCooldownTurns | int | 0 ～ 1000000 | 18 |
| seekOfficeFamousThreshold | int | 0 ～ 1000000 | 80 |
| seekOfficeLogStats | int | 0 ～ 1000000 | 0 |
| escapeCityReduction | int | -1000000 ～ 1000000 | 200 |
| escapeTroopIncrease | int | 0 ～ 1000000 | 500 |
| escapeMaxProbability | int | 0 ～ 1000000 | 3000 |
| discoverEnemyTroopBaseProbability | int | 0 ～ 1000000 | 3000 |
| discoverEnemyTroopIntelligenceFactor | int | 0 ～ 1000000 | 70 |
| BuildingSpace | int | 只读 | 2 |
| TransportPercent | int | 1 ～ 1000000 | 80 |
| allowInvalidPersonValidWhenYearPass | bool | 可写 | true |
