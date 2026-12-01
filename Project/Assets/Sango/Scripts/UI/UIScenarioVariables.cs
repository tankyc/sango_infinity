using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

using Sango.Core;
using System;
using System.Linq;

namespace Sango.UI
{
    /// <summary>
    /// 剧本选择界面
    /// </summary>
    public class UIScenarioVariables : UGUIWindow, IVariablesSetting
    {
        public Text title;

        public GameObject titleObj;
        public GameObject bigTitleObj;
        public GameObject integerObj;
        public GameObject floatObj;
        public GameObject integerSliderObj;
        public GameObject floatSliderObj;
        public GameObject dropdownObj;
        public GameObject toggleObj;
        public GameObject toggleGroupObj;

        protected List<GameObject> pool_titleObj = new List<GameObject>();
        protected List<GameObject> pool_bigTitleObj = new List<GameObject>();
        protected List<GameObject> pool_integerObj = new List<GameObject>();
        protected List<GameObject> pool_floatObj = new List<GameObject>();
        protected List<GameObject> pool_integerSliderObj = new List<GameObject>();
        protected List<GameObject> pool_floatSliderObj = new List<GameObject>();
        protected List<GameObject> pool_dropdownObj = new List<GameObject>();
        protected List<GameObject> pool_toggleObj = new List<GameObject>();
        protected List<GameObject> pool_toggleGroupObj = new List<GameObject>();
        /// <summary>按钮行池。模板复用 titleObj（排版一致），但**单独成池**，
        /// 避免被加过 Button/Image 的对象回流到普通标题行里误响应点击。</summary>
        protected List<GameObject> pool_buttonObj = new List<GameObject>();
        /// <summary>输入行池。同样复用 titleObj 做排版，只多挂 Image + InputField。</summary>
        protected List<GameObject> pool_inputObj = new List<GameObject>();
        protected List<GameObject> itemList = new List<GameObject>();

        // ------------------------------------------------------------------
        // 以 AddTitle 为单位的折叠 / 展开
        // ------------------------------------------------------------------

        /// <summary>当前分组标题对象（最近一次 AddTitle 创建）</summary>
        GameObject currentGroupTitleObj;

        /// <summary>当前分组标题文本（折叠状态键）</summary>
        string currentGroupTitle;

        /// <summary>当前分组下的所有行（不含标题自身）</summary>
        List<GameObject> currentGroupItems;

        /// <summary>标题对象 → 该分组下的行。点击标题时按对象精确折叠，不依赖"当前分组"。</summary>
        readonly Dictionary<GameObject, List<GameObject>> groupItemMap = new Dictionary<GameObject, List<GameObject>>();

        /// <summary>已折叠的分组（键为标题文本）。界面重建时保留，折叠状态不丢。</summary>
        readonly Dictionary<string, bool> collapsedGroups = new Dictionary<string, bool>();

        /// <summary>
        /// 本次 ShowVariables 已创建的分组数。
        /// 用于"第一个分组默认展开、其余默认折叠"的初始状态（用户操作后以用户状态为准）。
        /// </summary>
        int groupCount;

        /// <summary>
        /// 参数预设输入框里的名字。
        ///
        /// 【为什么要单独存一份】参数列表每次 <see cref="RefreshSetting"/> 都会整页重建，
        /// 预设名不能只依赖输入框的显示文本（重建瞬间可能还没回填），
        /// 因此以字段为唯一状态源，刷新时再由它回写输入框。
        /// </summary>
        string presetNameInput;

        // ------------------------------------------------------------------
        // 参数预设区（由 Prefab 静态提供，不再在参数列表里动态生成行）
        // 节点路径见 window_scenario_variables(_ingame).prefab 的 root 下同名子对象
        // ------------------------------------------------------------------

        /// <summary>预设名输入框，对应 Prefab 节点 <c>root/saveName</c></summary>
        public InputField saveNameInput;

        /// <summary>预设下拉框，对应 Prefab 节点 <c>root/select</c>（标题"当前预设"由 Prefab 给出）</summary>
        public UIDropdownField presetDropdown;

        /// <summary>另存为按钮，对应 Prefab 节点 <c>root/saveTo</c></summary>
        public Button savePresetButton;

        /// <summary>删除按钮，对应 Prefab 节点 <c>root/delete</c></summary>
        public Button deletePresetButton;

        /// <summary>
        /// 预设区控件回调所用的剧本。
        ///
        /// 【为什么不用闭包捕获】这四个控件是 Prefab 上的常驻对象，按钮监听会反复重挂，
        /// 若每次都新建闭包，旧闭包连同其捕获的旧 Scenario 会一直挂在 onClick 上（易漏删）；
        /// 统一走字段 + 无参方法，重挂时 RemoveAllListeners 就能彻底切断。
        /// </summary>
        Scenario presetTargetScenario;

        public Action onSure;
        public Action onCancel;

        Scenario TargetScenario;
        ShortScenario TargetShortScenario;

        public override void OnOpen()
        {
            
        }

        public override void OnOpen(params object[] objects)
        {
            // 每次打开窗口都恢复默认折叠：第一个分组展开，其余折叠。
            // RefreshSetting 不清空，保留玩家本次操作后的折叠状态。
            collapsedGroups.Clear();
            groupCount = 0;

            if(objects.Length == 1)
            {
                onSure = null; onCancel = null;
                for (int i = 0; i < itemList.Count; i++)
                    RemoveItem(itemList[i]);
                itemList.Clear();
                // 换剧本 / 重新打开界面时，预设名按新剧本的 Info.variablesPreset 重新回填，
                // 不能沿用上一次操作残留的名字（否则会把上一套预设名错当成当前剧本的）
                presetNameInput = null;
                TargetScenario = Scenario.CurSelected;
                TargetShortScenario = objects[0] as ShortScenario; 
                if (TargetScenario.Variables == null)
                    TargetScenario.LoadVariables();
                ShowVariables(TargetScenario);
            }
            else
            {
                onSure = null; onCancel = null;
                for (int i = 0; i < itemList.Count; i++)
                    RemoveItem(itemList[i]);
                itemList.Clear();
                presetNameInput = null;
                TargetScenario = objects[0] as Scenario;
                if (objects.Length > 1)
                    onSure = objects[1] as System.Action;
                if (objects.Length > 2)
                    onCancel = objects[2] as System.Action;
                if (TargetScenario.Variables == null)
                    TargetScenario.LoadVariables();
                ShowVariables(TargetScenario);
            }
            
        }

        float[] lvlFactor = new float[] { 1f, 1f, 1.2f, 2f };
        float[] player_lvlFactor = new float[] { 1.2f, 1f, 1f, 0.9f };

        /// <summary>
        /// 寿命模式显示名，索引 = <see cref="ScenarioInfo.lifeMode"/> / <see cref="ScenarioVariables.lifeMode"/>：
        /// 0 史实 / 1 长寿 / 2 虚构 / 3 无死亡。
        /// </summary>
        static readonly string[] LifeModeNames = { "史实", "长寿", "虚构", "无死亡" };

        /// <summary>锁定的参数行在标题后追加的标记</summary>
        const string LockedSuffix = "（剧本锁定）";

        /// <summary>
        /// 参数行标题 → ScenarioVariables 字段名。
        ///
        /// 【用途】剧本文件的 <c>Variables</c> 段显式写出的参数由剧本锁定，
        /// 界面上要变成只读。Add*Item 只能拿到标题，因此用这张表反查字段名。
        /// 未列出的行（动态行 / Gain 配置表等）不做锁定。
        /// 新增剧本参数行时，需要同步在这里补一条映射，否则该行不会被锁定。
        /// </summary>
        static readonly Dictionary<string, string> VariableFieldByTitle = new Dictionary<string, string>
        {
            { "难度", "difficulty" },
            { "AI每回合加钱", "aiTurnAddGold" },
            { "AI每回合加粮", "aiTurnAddFood" },
            { "AI每回合加士兵", "aiTurnAddTroops" },
            { "AI每回合加兵装", "aiTurnAddArms" },
            { "剧本人口是否开启", "hantuPopulationEnabled" },
            { "人口增长预设", "hantuPopulationGrowthPreset" },
            { "AI无限行动力(不含玩家军团)", "aiInfiniteActionPoint" },
            { "<color=#ee2222>编辑生效</color>", "ApplyEdit" },
            { "名字最大支持字数", "maxNameLength" },
            { "我的队伍数量上限(0=不限)", "maxCustomTroopTeamCount" },
            { "最大生效特技数量(0=不限)", "maxActiveFeatureCount" },
            { "电脑粮食倍率", "foodFactor" },
            { "电脑资金倍率", "goldFactor" },
            { "玩家粮食倍率", "playerFoodFactor" },
            { "玩家资金倍率", "playerGoldFactor" },
            { "行动力上限", "ActionPointLimit" },
            { "行动力获取倍率", "ActionPointFactor" },
            { "势力技巧点上限(0=不限)", "maxForceTechniquePoint" },
            { "年龄生效", "AgeEnabled" },
            { "能力随年龄变化", "EnableAgeAbilityFactor" },
            { "寿命模式", "lifeMode" },
            { "战死频率", "battleDeathMode" },
            { "建筑间隔距离", "BuildingSpace" },
            { "是否让武将在登场年份到达后登场", "allowInvalidPersonValidWhenYearPass" },
            { "队伍粮食基础消耗率", "baseFoodCostInTroop" },
            { "城池中粮食基础消耗率", "baseFoodCostInCity" },
            { "城池缺粮后每回合逃跑的士兵比例", "runawayWhenCityFoodNotEnough" },
            { "治安对于收入的影响最低值", "securityInfluenceMax" },
            { "治安影响的正负范围", "securityInfluence" },
            { "治安对征兵的影响值比例", "securityInfluenceRecruitTroops" },
            { "每一月治安下降最大数", "securityChangeOnMonthStart" },
            { "每一季度治安下降最大数", "securityChangeOnSeasonStart" },
            { "建筑建造最大回合数", "BuildMaxTurn" },
            { "破城时候的抓捕率(百分比)", "captureChangceWhenCityFall" },
            { "队伍溃败时候的抓捕率(百分比)", "captureChangceWhenTroopFall" },
            { "单挑获胜时候的基础抓捕率(百分比)", "captureChangceWhenDuelWin" },
            { "全局和平回合数", "AIAttackProtectedCount" },
            { "基础伤害", "fight_base_damage" },
            { "基准兵力(攻守兵力差)", "fight_base_troops_need" },
            { "每多基准兵力,获得一次兵力系数增益", "fight_base_troop_count" },
            { "兵力系数增益", "fight_damage_magic_number" },
            { "基础火焰伤害", "baseFireDamage" },
            { "火焰-允许蔓延到相邻格", "fireSpreadEnabled" },
            { "启用剧本事件（常规剧情）", "eventSystemEnabled" },
            { "攻击-武力影响(万分比)", "fight_troop_attack_strength_factor" },
            { "攻击-智力影响(万分比)", "fight_troop_attack_intelligence_factor" },
            { "攻击-统率影响(万分比)", "fight_troop_attack_command_factor" },
            { "攻击-政治影响(万分比)", "fight_troop_attack_politics_factor" },
            { "攻击-魅力影响(万分比)", "fight_troop_attack_glamour_factor" },
            { "防御-武力影响(万分比)", "fight_troop_defence_strength_factor" },
            { "防御-智力影响(万分比)", "fight_troop_defence_intelligence_factor" },
            { "防御-统率影响(万分比)", "fight_troop_defence_command_factor" },
            { "防御-政治影响(万分比)", "fight_troop_defence_politics_factor" },
            { "防御-魅力影响(万分比)", "fight_troop_defence_glamour_factor" },
            { "移动力倍率(百分比,100=不变)", "moveAbilityFactor" },
            { "最大带兵数量(0=不限)", "maxUnitTransportTroops" },
            { "最大兵装数量(基准值,0=不限)", "maxUnitEquipmentQuantity" },
            { "最大金钱数量(0=不限)", "maxUnitTransportGold" },
            { "最大粮食数量(0=不限)", "maxUnitTransportFood" },
            { "每级兵种适应力对技能释放成功率的加成(百分比)", "skillSuccessRateAddByAbility" },
            { "每级兵种适应力对技能暴击率的加成(百分比)", "skillCriticalRateAddByAbility" },
            { "基础技能暴击率(百分比)", "baseSkillCriticalRate" },
            { "武力对暴击的加成值", "skillCriticalRateAddByStength" },
            { "暴击倍率(百分比)", "skillCriticalFactor" },
            { "战法命中后触发单挑的基础概率(百分比)", "skillDuelChance" },
            { "单挑-禁用一击必杀(一合取胜)", "duelDisableFirstTurnKill" },
            { "单挑-禁用捕缚(不会捕获敌将)", "duelDisableCapture" },
            { "单挑-禁用AI退却", "duelDisableAIRetreat" },
            { "舌战-禁用会心(不出现追击/留情)", "debateDisableCritical" },
            { "舌战-外交失败触发概率(百分比)", "debateChanceWhenDiplomacyFail" },
            { "舌战-招募失败触发概率(百分比)", "debateChanceWhenRecruitFail" },
            { "舌战-AI之间也触发(后台结算不弹界面)", "debateAllowAIVsAI" },
            { "近战击溃部队缴获的金钱比例(百分比)", "defeatTroopCanGainGoldFactor" },
            { "近战击溃部队缴获的粮食比例(百分比)", "defeatTroopCanGainFoodFactor" },
            { "基础越狱概率(万分比)", "baseEscapeProbabllity" },
            { "越狱概率每回合增长(万分比)", "baseEscapeProbablilityAddByTurn" },
            { "AI行动力基础值(每城每回合)", "aiActionPointBase" },
            { "进攻时候留守最低的兵力", "minTroopsKeepWhenAttack" },
            { "进攻时候留守最低的粮食", "minFoodKeepWhenAttack" },
            { "防御时候留守最低的兵力", "minTroopsKeepWhenDefence" },
            { "防御时候留守最低的粮食", "minFoodKeepWhenDefence" },
            { "寻路安全次数限制", "pathfindingSafeCount" },
            { "可招募的忠诚度阈值", "recruitableLine" },
            { "玩家招募加成", "playerRecruitAdd" },
            { "挖角敌将关系惩罚(成功)", "recruitForeignRelationPenalty" },
            { "挖角敌将关系惩罚(失败)", "recruitForeignRelationPenaltyFailed" },
            { "求仕系统开关(0=关闭)", "seekOfficeEnabled" },
            { "求仕在野月数门槛", "seekOfficeMinWildMonths" },
            { "吸引度基础分", "seekOfficeBaseScore" },
            { "相性差每档点数", "seekOfficeCompatibilityStep" },
            { "近相性每档分值(0~2档)", "seekOfficeCompatibilityWeight" },
            { "在野时长分子(每满月)", "seekOfficeWildMonthWeightNum" },
            { "在野时长分母", "seekOfficeWildMonthWeightDen" },
            { "在野计分月数上限", "seekOfficeWildMonthCap" },
            { "每位亲爱武将分值", "seekOfficeLikePersonWeight" },
            { "亲爱项封顶", "seekOfficeLikePersonCap" },
            { "血亲/义兄弟/配偶分值", "seekOfficeKinshipWeight" },
            { "君主魅力每多少点±1分", "seekOfficeGlamourWeight" },
            { "小势力都市数上限", "seekOfficeSmallForceCities" },
            { "小势力加分", "seekOfficeSmallForceBonus" },
            { "吸引度→月概率除数(1=直取%)", "seekOfficeChanceDivisor" },
            { "月概率下限(%)", "seekOfficeMinChance" },
            { "月概率上限(%)(硬顶50)", "seekOfficeMaxChance" },
            { "玩家每月最多来投人数", "seekOfficePlayerOffersPerMonth" },
            { "每月全局结算上限(0=不限)", "seekOfficeMonthlyBudget" },
            { "婉拒冷却回合(旬)", "seekOfficeRejectCooldownTurns" },
            { "名士播报阈值", "seekOfficeFamousThreshold" },
            { "求仕统计日志(0=关)", "seekOfficeLogStats" },
            { "城市中逃跑概率减少值", "escapeCityReduction" },
            { "部队中逃跑概率增加值", "escapeTroopIncrease" },
            { "最大逃跑概率", "escapeMaxProbability" },
            { "发现敌方新建部队的基础概率(万分比)", "discoverEnemyTroopBaseProbability" },
            { "军师智力对发现概率的影响系数(万分比)", "discoverEnemyTroopIntelligenceFactor" },
            { "流言忠诚下限闸门", "cityStrategyRumorLoyaltyFloor" },
            { "同城流言冷却回合", "cityStrategyRumorImmunityTurns" },
            { "AI褒奖响应标记回合", "cityStrategyRumorVictimRewardTurns" },
            { "AI褒奖响应追加人数", "cityStrategyRumorVictimRewardBoost" },
            { "技巧点获取倍率(0=不获得)", "techniquePointGainFactor" },
            { "能力经验获取倍率(0=不获得)", "attributeExpGainFactor" },
            { "适性经验获取倍率(0=不获得)", "abilityExpGainFactor" },
            { "国库基础容量(件，0=不限)", "treasuryLimitBase" },
            { "国库每城容量增量(件，0=不限)", "treasuryLimitPerCity" },
            { "装备变更技巧点消耗(0=免费)", "itemChangeTechniqueCost" },
        };

        /// <summary>当前正在构建参数行的剧本（用于判断参数是否被剧本锁定）；游戏设置界面为 null</summary>
        Scenario variableLockScenario;

        /// <summary>标题对应的参数是否被剧本锁定</summary>
        bool IsTitleLocked(string title)
        {
            if (variableLockScenario == null || !variableLockScenario.HasLockedVariables || string.IsNullOrEmpty(title))
                return false;
            return VariableFieldByTitle.TryGetValue(title, out string field)
                && variableLockScenario.IsVariableLocked(field);
        }

        /// <summary>指定参数字段是否被剧本锁定</summary>
        bool IsFieldLocked(string field)
        {
            return variableLockScenario != null && variableLockScenario.IsVariableLocked(field);
        }

        /// <summary>取参数行左侧的标题文本组件（行类型不同，标题组件也不同）</summary>
        static Text GetRowTitleText(GameObject obj)
        {
            UIIntegerField integerField = obj.GetComponent<UIIntegerField>();
            if (integerField != null) return integerField.title;
            UIFloatField floatField = obj.GetComponent<UIFloatField>();
            if (floatField != null) return floatField.title;
            UIIntegerSliderField integerSlider = obj.GetComponent<UIIntegerSliderField>();
            if (integerSlider != null) return integerSlider.title;
            UIFloatSliderField floatSlider = obj.GetComponent<UIFloatSliderField>();
            if (floatSlider != null) return floatSlider.title;
            UIToggleField toggleField = obj.GetComponent<UIToggleField>();
            if (toggleField != null) return toggleField.title;
            UIDropdownField dropdownField = obj.GetComponent<UIDropdownField>();
            if (dropdownField != null) return dropdownField.title;
            UIToggleGroupField toggleGroup = obj.GetComponent<UIToggleGroupField>();
            if (toggleGroup != null) return toggleGroup.title;
            return null;
        }

        /// <summary>
        /// 动态行（特技槽、Gain 配置表）的锁定：这些行的标题是运行时拼出来的，
        /// 无法预先登记到 <see cref="VariableFieldByTitle"/>，因此在这里按字段名直接加锁。
        /// </summary>
        void LockRowIfFieldLocked(GameObject row, string field)
        {
            if (row == null || !IsFieldLocked(field))
                return;
            Text titleText = GetRowTitleText(row);
            if (titleText != null && !titleText.text.EndsWith(LockedSuffix))
                titleText.text += LockedSuffix;
            SetRowInteractable(row, false);
        }

        /// <summary>统一设置整行的可交互状态（锁定时禁用行内所有输入控件）</summary>
        static void SetRowInteractable(GameObject obj, bool interactable)
        {
            Selectable[] selectables = obj.GetComponentsInChildren<Selectable>(true);
            for (int i = 0; i < selectables.Length; i++)
                selectables[i].interactable = interactable;
        }


        public void ShowVariables(Scenario scenario)
        {
            // 重建前清空分组上下文；collapsedGroups 保留，折叠状态跨重建生效。
            currentGroupTitleObj = null;
            currentGroupTitle = null;
            currentGroupItems = null;
            groupItemMap.Clear();
            groupCount = 0;

            // 记录当前剧本，Add*Item 据此判断哪些行被剧本锁定
            variableLockScenario = scenario;

            ScenarioVariables variables = scenario.Variables;
            AddBigTitle(scenario.Name);

            // 剧本自带参数锁定提示：具体行在 Add*Item 里显示"（剧本锁定）"并禁用输入
            if (scenario.HasLockedVariables)
                AddTitle($"本剧本自带参数已锁定 {scenario.LockedVariableCount} 项（标记“剧本锁定”，不可修改）");

            // 参数预设放在最前面：玩家进来先决定"用哪套参数"，再往下微调
            ShowPresetSection(scenario);

            AddTitle("难度选择");
            AddToggleGroupItem("难度", variables.difficulty, new List<string> { "简单", "普通", "困难", "超级" }, (v) =>
            {
                variables.difficulty = v;
                variables.foodFactor = lvlFactor[v];
                variables.goldFactor = lvlFactor[v];
                variables.playerFoodFactor = player_lvlFactor[v];
                variables.playerGoldFactor = player_lvlFactor[v];
                ApplyAIDifficultyBonus(variables, v);
                // 难度会连带改上面四项倍率：若其中某项被剧本锁定，这里要恢复回剧本值
                scenario.RestoreLockedVariables();
                RefreshSetting();
            });

            // 注意：这四项只补给**都市**，港口 / 关隘不参与（见 Force.ApplyDifficultyResourceBonus）。
            // 港关容量极小、一补就贴顶，其资源靠 ResourceDispatcher 从归属都市调运。
            AddTitle("AI每回合加成（仅都市）");
            AddNumberItem("AI每回合加钱", variables.aiTurnAddGold, 0, 10000, (v) => { variables.aiTurnAddGold = v; });
            AddNumberItem("AI每回合加粮", variables.aiTurnAddFood, 0, 100000, (v) => { variables.aiTurnAddFood = v; });
            AddNumberItem("AI每回合加士兵", variables.aiTurnAddTroops, 0, 100000, (v) => { variables.aiTurnAddTroops = v; });
            AddNumberItem("AI每回合加兵装", variables.aiTurnAddArms, 0, 100000, (v) => { variables.aiTurnAddArms = v; });

            AddTitle("剧本人口开关");
            AddToggleItem("剧本人口是否开启", variables.hantuPopulationEnabled, scenario.SetHantuPopulationMode);
            AddDropdownItem("人口增长预设", variables.hantuPopulationGrowthPreset - 3,
                new List<string> { "初新", "常规", "挑战" },
                index => scenario.SetHantuPopulationGrowthPreset(index + 3));

            // 【已移除】"AI登用阈值""AI探索阈值"两组：
            // 那几个值是原版写死的特殊分子，暴露成参数只会被误当成平衡杠杆，已回到代码常量。
            // 这里只留一个真正影响全局节奏的开关。
            AddTitle("AI行动力");
            AddToggleItem("AI无限行动力(不含玩家军团)", variables.aiInfiniteActionPoint,
                (v) => { variables.aiInfiniteActionPoint = v; });

            AddTitle("剧本基础参数");

            AddToggleItem("<color=#ee2222>编辑生效</color>", variables.ApplyEdit, (v) => { variables.ApplyEdit = v; });

            // 名字最大支持字数：所有名字列(SortByName)的显示宽度按 1.05 × 本值 计算
            AddNumberItem("名字最大支持字数", variables.maxNameLength, 1, 20, (v) => { variables.maxNameLength = v; });

            // "我的队伍"数量上限（出征界面自建的编队库，跨存档保留）：只在**新增**时判定，0 = 不限。
            // 调小不会删除已有条目，只影响之后还能不能再新增；队伍库本身在 CustomTroopTeams。
            // 本项不需要重建界面（上限在保存时才读），因此不做 RefreshSetting。
            AddNumberItem("我的队伍数量上限(0=不限)", variables.maxCustomTroopTeamCount, 0, 999,
                (v) => { variables.maxCustomTroopTeamCount = v; });

            // 最大生效特技数量：武将只前 N 个特技生效 / 展示 / 可学习；0 = 不限制
            // 改完要重建列表，让下面的"槽位解锁等级"编辑格数量跟着扩展。
            // 【必须延迟一帧，不能直接 RefreshSetting】这个回调由 InputField.onValueChanged 发出，
            // 运行在 InputField.LateUpdate 内部；同步重建会把当前输入框 SetActive(false)，
            // OnDisable 清空 m_Keyboard 后 LateUpdate 仍会解引用它（详见 RefreshSettingNextFrame）。
            AddNumberItem("最大生效特技数量(0=不限)", variables.maxActiveFeatureCount, 0, 20,
                (v) => { variables.maxActiveFeatureCount = v; RefreshSettingNextFrame(); });

            // 特技槽位解锁等级：编辑格数量跟随"最大生效特技数量"动态扩展。
            // 上限配 0（不限）时按场上最大特技数铺格子，与列表界面的列数口径保持一致。
            // 每格写入走 SetSkillSlotUnlockLevel，数组不够长时自动扩容（新元素沿用原末位值），
            // 读回走 GetSkillSlotUnlockLevel（越界取末位），保证显示值与判定值同源。
            int featureSlotCount = variables.maxActiveFeatureCount > 0
                ? Mathf.Min(variables.maxActiveFeatureCount, 20)
                : PersonSortFunction.GetFeatureColumnCount();
            if (featureSlotCount < 1)
                featureSlotCount = 1;

            for (int i = 0; i < featureSlotCount; i++)
            {
                int slotIndex = i;
                GameObject slotRow = AddNumberItem($"第{i + 1}槽解锁等级",
                    ScenarioVariables.GetSkillSlotUnlockLevel(variables.skillSlotUnlockLevels, slotIndex), 0, 30,
                    (v) => { variables.SetSkillSlotUnlockLevel(slotIndex, v); });
                // 动态标题无法预先登记，按字段名直接锁定（剧本写了 skillSlotUnlockLevels 即整组只读）
                LockRowIfFieldLocked(slotRow, "skillSlotUnlockLevels");
            }

            AddNumberItem("电脑粮食倍率", variables.foodFactor, 0, 100, (v) => { variables.foodFactor = v; });
            AddNumberItem("电脑资金倍率", variables.goldFactor, 0, 100, (v) => { variables.goldFactor = v; });
            AddNumberItem("玩家粮食倍率", variables.playerFoodFactor, 0, 100, (v) => { variables.playerFoodFactor = v; });
            AddNumberItem("玩家资金倍率", variables.playerGoldFactor, 0, 100, (v) => { variables.playerGoldFactor = v; });
            AddNumberItem("行动力上限", variables.ActionPointLimit, 0, 10000, (v) => { variables.ActionPointLimit = v; });
            AddNumberItem("行动力获取倍率", variables.ActionPointFactor, 0, 100, (v) => { variables.ActionPointFactor = v; });
            // 技巧点上限：对齐原版 max_force_tech_point_（s11_db.h:173，默认 10000）。
            // 所有增减（含研究/外交消耗）都会被 Force.GainTechniquePoint 夹在 [0, 该值]；0 = 不限。
            AddNumberItem("势力技巧点上限(0=不限)", variables.maxForceTechniquePoint, 0, 999999, (v) => { variables.maxForceTechniquePoint = v; });
            AddToggleItem("年龄生效", variables.AgeEnabled, (v) => { variables.AgeEnabled = v; RefreshSetting(); });
            if (variables.AgeEnabled)
                AddToggleItem("能力随年龄变化", variables.EnableAgeAbilityFactor, (v) => { variables.EnableAgeAbilityFactor = v; });

            // 寿命模式（对应 Open311 的 LifeModeEnum，结算见 PersonLifeCycle.MonthlySettlement）：
            //   0 史实    —— 按武将死亡年推算，会正常老死
            //   1 长寿    —— 整体延后 PersonLifeCycle.LongevityLife 年（默认 20）
            //   2 虚构    —— 不结算寿终，只有战死 / 处决 / 事件会死人
            //   3 无死亡  —— 同虚构，保留给"英雄集结"类剧本
            // 注意：与上面的「年龄生效」不是一回事 —— 那个只控制能力值是否随年龄衰减。
            //
            // 【锁定规则】剧本信息（ScenarioInfo.lifeMode）取值 ≥0 时以剧本信息为准：
            // 这里只显示一行只读说明，玩家改不动 —— 寿命模式是剧本作者的史实设定
            // （"英雄集结"必须无死亡），不该在开局参数里被改成会把人老死的档位。
            if (scenario.Info != null && scenario.Info.HasLifeMode)
            {
                int lockedMode = Mathf.Clamp(scenario.Info.lifeMode, 0, LifeModeNames.Length - 1);
                AddTitle($"寿命模式：{LifeModeNames[lockedMode]}（由剧本信息锁定，不可修改）");
            }
            else
            {
                AddToggleGroupItem("寿命模式", variables.lifeMode,
                    new List<string> { "史实", "长寿", "虚构", "无死亡" },
                    (v) => { variables.lifeMode = v; });
            }

            // 战死频率：全局唯一口径（单挑战死、俘虏处斩的战死系数都读它），
            // 0 无 / 1 普通(2%) / 2 高(5%)
            AddToggleGroupItem("战死频率", variables.battleDeathMode,
                new List<string> { "无", "普通", "高" },
                (v) => { variables.battleDeathMode = v; });

            AddNumberItem("建筑间隔距离", variables.BuildingSpace, 0, 2, (v) => { variables.BuildingSpace = v; });
            AddToggleItem("是否让武将在登场年份到达后登场", variables.allowInvalidPersonValidWhenYearPass, (v) => { variables.allowInvalidPersonValidWhenYearPass = v;});

            // 【已移除】旧人口系统的全部参数：
            //   人口系统开关 / 基础人口增长率 / 基础与最大兵役比例 / 人口粮食与金钱影响系数 / 民心影响两项。
            // 旧实现已整体删除，只保留上面「剧本人口开关」那组（新人口系统 HantuPopulation，默认关闭）。
            // 人口上限基础值 / 每级增量仍然有效（新系统关闭时的兜底上限），但不再单独暴露给玩家调。
            AddNumberItem("队伍粮食基础消耗率", variables.baseFoodCostInTroop, 0, 100, (v) => { variables.baseFoodCostInTroop = v; });
            AddNumberItem("城池中粮食基础消耗率", variables.baseFoodCostInCity, 0, 100, (v) => { variables.baseFoodCostInCity = v; });
            AddNumberItem("城池缺粮后每回合逃跑的士兵比例", variables.runawayWhenCityFoodNotEnough, 0, 1, (v) => { variables.runawayWhenCityFoodNotEnough = v; });
            AddNumberItem("治安对于收入的影响最低值", variables.securityInfluenceMax, 0, 100, (v) => { variables.securityInfluenceMax = v; });
            AddNumberItem("治安影响的正负范围", variables.securityInfluence, 0, 1, (v) => { variables.securityInfluence = v; });
            AddNumberItem("治安对征兵的影响值比例", variables.securityInfluenceRecruitTroops, 0, 1, (v) => { variables.securityInfluenceRecruitTroops = v; });
            AddNumberItem("每一月治安下降最大数", variables.securityChangeOnMonthStart, -100, 0, (v) => { variables.securityChangeOnMonthStart = v; });
            AddNumberItem("每一季度治安下降最大数", variables.securityChangeOnSeasonStart, -100, 0, (v) => { variables.securityChangeOnSeasonStart = v; });
            AddNumberItem("建筑建造最大回合数", variables.BuildMaxTurn, 0, 100, (v) => { variables.BuildMaxTurn = v; });

            //AddNumberItem("每一点农业带来的粮食收入", variables.agriculture_add_food, 0, 100, (v) => { variables.agriculture_add_food = v; });
            //AddNumberItem("每一点商业点带来的金币收入", variables.commerce_add_gold, 0, 100, (v) => { variables.commerce_add_gold = v; });
            AddNumberItem("破城时候的抓捕率(百分比)", variables.captureChangceWhenCityFall, 0, 100, (v) => { variables.captureChangceWhenCityFall = v; });
            // 【已移除】"最后一城时候的抓捕率"：原版势力最后一城被攻陷时是全員必俘、不掷骰
            // （s11_sys_event_capture.cpp:452-456 的 `not node.remaining` 分支），
            // 本项目城陷流程的最后一城分支同样无条件入待俘列表（City.OnFall），
            // 该配置从来没有生效点，留在界面上会误导数值调整。
            AddNumberItem("队伍溃败时候的抓捕率(百分比)", variables.captureChangceWhenTroopFall, 0, 100, (v) => { variables.captureChangceWhenTroopFall = v; });
            AddNumberItem("单挑获胜时候的基础抓捕率(百分比)", variables.captureChangceWhenDuelWin, 0, 100, (v) => { variables.captureChangceWhenDuelWin = v; });

            AddTitle("战斗参数");
            AddNumberItem("全局和平回合数", variables.AIAttackProtectedCount, 0, 100, (v) => { variables.AIAttackProtectedCount = v; });
            AddNumberItem("基础伤害", variables.fight_base_damage, 0, 1000, (v) => { variables.fight_base_damage = v; });
            AddNumberItem("基准兵力(攻守兵力差)", variables.fight_base_troops_need, 0, 10000, (v) => { variables.fight_base_troops_need = v; });
            AddNumberItem("每多基准兵力,获得一次兵力系数增益", variables.fight_base_troop_count, 0, 1000, (v) => { variables.fight_base_troop_count = v; });
            AddNumberItem("兵力系数增益", (float)variables.fight_damage_magic_number, 0, 0.01f, (v) => { variables.fight_damage_magic_number = v; });
            AddNumberItem("基础火焰伤害", variables.baseFireDamage, 100, 3000, (v) => { variables.baseFireDamage = v; });
            AddToggleItem("火焰-允许蔓延到相邻格", variables.fireSpreadEnabled, (v) => { variables.fireSpreadEnabled = v; });

            AddTitle("剧本事件");
            AddToggleItem("启用剧本事件（常规剧情）", variables.eventSystemEnabled, (v) => { variables.eventSystemEnabled = v; });

            AddTitle("部队参数");
            AddNumberItem("攻击-武力影响(万分比)", variables.fight_troop_attack_strength_factor, 0, 100000, (v) => { variables.fight_troop_attack_strength_factor = v; });
            AddNumberItem("攻击-智力影响(万分比)", variables.fight_troop_attack_intelligence_factor, 0, 100000, (v) => { variables.fight_troop_attack_intelligence_factor = v; });
            AddNumberItem("攻击-统率影响(万分比)", variables.fight_troop_attack_command_factor, 0, 100000, (v) => { variables.fight_troop_attack_command_factor = v; });
            AddNumberItem("攻击-政治影响(万分比)", variables.fight_troop_attack_politics_factor, 0, 100000, (v) => { variables.fight_troop_attack_politics_factor = v; });
            AddNumberItem("攻击-魅力影响(万分比)", variables.fight_troop_attack_glamour_factor, 0, 100000, (v) => { variables.fight_troop_attack_glamour_factor = v; });

            AddNumberItem("防御-武力影响(万分比)", variables.fight_troop_defence_strength_factor, 0, 100000, (v) => { variables.fight_troop_defence_strength_factor = v; });
            AddNumberItem("防御-智力影响(万分比)", variables.fight_troop_defence_intelligence_factor, 0, 100000, (v) => { variables.fight_troop_defence_intelligence_factor = v; });
            AddNumberItem("防御-统率影响(万分比)", variables.fight_troop_defence_command_factor, 0, 100000, (v) => { variables.fight_troop_defence_command_factor = v; });
            AddNumberItem("防御-政治影响(万分比)", variables.fight_troop_defence_politics_factor, 0, 100000, (v) => { variables.fight_troop_defence_politics_factor = v; });
            AddNumberItem("防御-魅力影响(万分比)", variables.fight_troop_defence_glamour_factor, 0, 100000, (v) => { variables.fight_troop_defence_glamour_factor = v; });

            // 移动力统一倍率：在 Troop.CalculateAttribute 末尾、全部特技 / 科技加成之后对
            // 水陆移动力各乘一次，作用于移动范围 / 实际移动消耗 / 界面显示的移动力。
            // 100 = 原样；0 = 全部部队无法移动。改动后需等部队下次属性重算（回合开始 / 换将）才生效。
            AddNumberItem("移动力倍率(百分比,100=不变)", variables.moveAbilityFactor, 0, 500, (v) => { variables.moveAbilityFactor = v; });

            // 运输部队携带上限：对齐原版 Database 的 max_unit_transport_*
            //（s11_db.h:200-206，原版默认 兵 60000 / 金 100000 / 粮 500000 / 兵装 100000）。
            // 运输命令据此对装载量做 clamp；配 0 表示不限（取值走 ScenarioVariables.Transport*Limit）。
            // 注意"最大兵装数量"是**转换前的基准值**：实际每类物品上限 = ItemType.TransformLimit(该值)，
            // 兵装(p1=0)取原值，器械/舰船(p1=10)取 1/100，见 ScenarioVariables.GetTransportItemLimit。
            AddTitle("运输部队携带上限");
            AddNumberItem("最大带兵数量(0=不限)", variables.maxUnitTransportTroops, 0, 999999, (v) => { variables.maxUnitTransportTroops = v; });
            AddNumberItem("最大兵装数量(基准值,0=不限)", variables.maxUnitEquipmentQuantity, 0, 999999, (v) => { variables.maxUnitEquipmentQuantity = v; });
            AddNumberItem("最大金钱数量(0=不限)", variables.maxUnitTransportGold, 0, 9999999, (v) => { variables.maxUnitTransportGold = v; });
            AddNumberItem("最大粮食数量(0=不限)", variables.maxUnitTransportFood, 0, 99999999, (v) => { variables.maxUnitTransportFood = v; });

            AddTitle("技能参数");
            AddNumberItem("每级兵种适应力对技能释放成功率的加成(百分比)", variables.skillSuccessRateAddByAbility, 0, 100, (v) => { variables.skillSuccessRateAddByAbility = v; });
            AddNumberItem("每级兵种适应力对技能暴击率的加成(百分比)", variables.skillCriticalRateAddByAbility, 0, 100, (v) => { variables.skillCriticalRateAddByAbility = v; });
            AddNumberItem("基础技能暴击率(百分比)", variables.baseSkillCriticalRate, 0, 100, (v) => { variables.baseSkillCriticalRate = v; });
            AddNumberItem("武力对暴击的加成值", variables.skillCriticalRateAddByStength, 0, 100, (v) => { variables.skillCriticalRateAddByStength = v; });
            AddNumberItem("暴击倍率(百分比)", variables.skillCriticalFactor, 100, 300, (v) => { variables.skillCriticalFactor = v; });
     
            AddTitle("单挑参数");
            AddNumberItem("战法命中后触发单挑的基础概率(百分比)", variables.skillDuelChance, 0, 100, (v) => { variables.skillDuelChance = v; });
            // 【已移除】单挑寿命模式 / 单挑战死频率：改为沿用全局
            //（寿命模式见上方「寿命模式」项，战死频率见上方「战死频率」项），
            // 否则会出现"寿终按史实算、单挑按虚拟算年龄衰减"的分裂。
            AddToggleItem("单挑-禁用一击必杀(一合取胜)", variables.duelDisableFirstTurnKill, (v) => { variables.duelDisableFirstTurnKill = v; });
            AddToggleItem("单挑-禁用捕缚(不会捕获敌将)", variables.duelDisableCapture, (v) => { variables.duelDisableCapture = v; });
            AddToggleItem("单挑-禁用AI退却", variables.duelDisableAIRetreat, (v) => { variables.duelDisableAIRetreat = v; });

            AddTitle("舌战参数");
            AddToggleItem("舌战-禁用会心(不出现追击/留情)", variables.debateDisableCritical, (v) => { variables.debateDisableCritical = v; });
            AddNumberItem("舌战-外交失败触发概率(百分比)", variables.debateChanceWhenDiplomacyFail, 0, 100, (v) => { variables.debateChanceWhenDiplomacyFail = v; });
            AddNumberItem("舌战-招募失败触发概率(百分比)", variables.debateChanceWhenRecruitFail, 0, 100, (v) => { variables.debateChanceWhenRecruitFail = v; });
            AddToggleItem("舌战-AI之间也触发(后台结算不弹界面)", variables.debateAllowAIVsAI, (v) => { variables.debateAllowAIVsAI = v; });
     

            AddTitle("缴获与保留参数");
            AddNumberItem("近战击溃部队缴获的金钱比例(百分比)", variables.defeatTroopCanGainGoldFactor, 0, 100, (v) => { variables.defeatTroopCanGainGoldFactor = v; });
            AddNumberItem("近战击溃部队缴获的粮食比例(百分比)", variables.defeatTroopCanGainFoodFactor, 0, 100, (v) => { variables.defeatTroopCanGainFoodFactor = v; });

           
            AddTitle("越狱参数");
            AddNumberItem("基础越狱概率(万分比)", variables.baseEscapeProbabllity, 0, 10000, (v) => { variables.baseEscapeProbabllity = v; });
            AddNumberItem("越狱概率每回合增长(万分比)", variables.baseEscapeProbablilityAddByTurn, 0, 1000, (v) => { variables.baseEscapeProbablilityAddByTurn = v; });

            AddTitle("AI参数");
            // AI 军团每回合行动力兜底的每城基准量（原版 s11_game_ai_district.cpp:52-62 写死 40）
            AddNumberItem("AI行动力基础值(每城每回合)", variables.aiActionPointBase, 1, 1000, (v) => { variables.aiActionPointBase = v; });
            AddNumberItem("进攻时候留守最低的兵力", variables.minTroopsKeepWhenAttack, 0, 100000, (v) => { variables.minTroopsKeepWhenAttack = v; });
            AddNumberItem("进攻时候留守最低的粮食", variables.minFoodKeepWhenAttack, 0, 100000, (v) => { variables.minFoodKeepWhenAttack = v; });
            AddNumberItem("防御时候留守最低的兵力", variables.minTroopsKeepWhenDefence, 0, 100000, (v) => { variables.minTroopsKeepWhenDefence = v; });
            AddNumberItem("防御时候留守最低的粮食", variables.minFoodKeepWhenDefence, 0, 100000, (v) => { variables.minFoodKeepWhenDefence = v; });

            AddTitle("系统参数");
            AddNumberItem("寻路安全次数限制", variables.pathfindingSafeCount, 1000, 10000000, (v) => { variables.pathfindingSafeCount = v; });

            
            AddTitle("招募系统参数");
            AddNumberItem("可招募的忠诚度阈值", variables.recruitableLine, 0, 100, (v) => { variables.recruitableLine = v; });
            AddNumberItem("玩家招募加成", variables.playerRecruitAdd, 0, 100, (v) => { variables.playerRecruitAdd = v; });
            AddNumberItem("挖角敌将关系惩罚(成功)", variables.recruitForeignRelationPenalty, 0, 100, (v) => { variables.recruitForeignRelationPenalty = v; });
            AddNumberItem("挖角敌将关系惩罚(失败)", variables.recruitForeignRelationPenaltyFailed, 0, 100, (v) => { variables.recruitForeignRelationPenaltyFailed = v; });

            AddTitle("求仕系统参数");
            AddNumberItem("求仕系统开关(0=关闭)", variables.seekOfficeEnabled, 0, 1, (v) => { variables.seekOfficeEnabled = v; });
            AddNumberItem("求仕在野月数门槛", variables.seekOfficeMinWildMonths, 0, 60, (v) => { variables.seekOfficeMinWildMonths = v; });
            AddNumberItem("吸引度基础分", variables.seekOfficeBaseScore, 0, 20, (v) => { variables.seekOfficeBaseScore = v; });
            AddNumberItem("相性差每档点数", variables.seekOfficeCompatibilityStep, 5, 50, (v) => { variables.seekOfficeCompatibilityStep = v; });
            AddNumberItem("近相性每档分值(0~2档)", variables.seekOfficeCompatibilityWeight, 0, 20, (v) => { variables.seekOfficeCompatibilityWeight = v; });
            AddNumberItem("在野时长分子(每满月)", variables.seekOfficeWildMonthWeightNum, 0, 20, (v) => { variables.seekOfficeWildMonthWeightNum = v; });
            AddNumberItem("在野时长分母", variables.seekOfficeWildMonthWeightDen, 1, 20, (v) => { variables.seekOfficeWildMonthWeightDen = v; });
            AddNumberItem("在野计分月数上限", variables.seekOfficeWildMonthCap, 0, 120, (v) => { variables.seekOfficeWildMonthCap = v; });
            AddNumberItem("每位亲爱武将分值", variables.seekOfficeLikePersonWeight, 0, 20, (v) => { variables.seekOfficeLikePersonWeight = v; });
            AddNumberItem("亲爱项封顶", variables.seekOfficeLikePersonCap, 0, 30, (v) => { variables.seekOfficeLikePersonCap = v; });
            AddNumberItem("血亲/义兄弟/配偶分值", variables.seekOfficeKinshipWeight, 0, 40, (v) => { variables.seekOfficeKinshipWeight = v; });
            AddNumberItem("君主魅力每多少点±1分", variables.seekOfficeGlamourWeight, 5, 50, (v) => { variables.seekOfficeGlamourWeight = v; });
            AddNumberItem("小势力都市数上限", variables.seekOfficeSmallForceCities, 0, 10, (v) => { variables.seekOfficeSmallForceCities = v; });
            AddNumberItem("小势力加分", variables.seekOfficeSmallForceBonus, 0, 10, (v) => { variables.seekOfficeSmallForceBonus = v; });
            AddNumberItem("吸引度→月概率除数(1=直取%)", variables.seekOfficeChanceDivisor, 1, 10, (v) => { variables.seekOfficeChanceDivisor = v; });
            AddNumberItem("月概率下限(%)", variables.seekOfficeMinChance, 0, 20, (v) => { variables.seekOfficeMinChance = v; });
            AddNumberItem("月概率上限(%)(硬顶50)", variables.seekOfficeMaxChance, 1, 50, (v) => { variables.seekOfficeMaxChance = v; });
            AddNumberItem("玩家每月最多来投人数", variables.seekOfficePlayerOffersPerMonth, 1, 5, (v) => { variables.seekOfficePlayerOffersPerMonth = v; });
            AddNumberItem("每月全局结算上限(0=不限)", variables.seekOfficeMonthlyBudget, 0, 50, (v) => { variables.seekOfficeMonthlyBudget = v; });
            AddNumberItem("婉拒冷却回合(旬)", variables.seekOfficeRejectCooldownTurns, 0, 60, (v) => { variables.seekOfficeRejectCooldownTurns = v; });
            AddNumberItem("名士播报阈值", variables.seekOfficeFamousThreshold, 0, 100, (v) => { variables.seekOfficeFamousThreshold = v; });
            AddNumberItem("求仕统计日志(0=关)", variables.seekOfficeLogStats, 0, 1, (v) => { variables.seekOfficeLogStats = v; });

            AddTitle("逃跑系统参数");
            AddNumberItem("城市中逃跑概率减少值", variables.escapeCityReduction, 0, 1000, (v) => { variables.escapeCityReduction = v; });
            AddNumberItem("部队中逃跑概率增加值", variables.escapeTroopIncrease, 0, 1000, (v) => { variables.escapeTroopIncrease = v; });
            AddNumberItem("最大逃跑概率", variables.escapeMaxProbability, 1000, 5000, (v) => { variables.escapeMaxProbability = v; });

            AddTitle("敌方部队发现参数");
            AddNumberItem("发现敌方新建部队的基础概率(万分比)", variables.discoverEnemyTroopBaseProbability, 0, 10000, (v) => { variables.discoverEnemyTroopBaseProbability = v; });
            AddNumberItem("军师智力对发现概率的影响系数(万分比)", variables.discoverEnemyTroopIntelligenceFactor, 0, 1000, (v) => { variables.discoverEnemyTroopIntelligenceFactor = v; });

            // 城市计略（流言）参数：用于遏制 AI 互相刷流言把忠诚打到可登庸线以下
            AddTitle("城市计略参数");
            AddNumberItem("流言忠诚下限闸门", variables.cityStrategyRumorLoyaltyFloor, 0, 100, (v) => { variables.cityStrategyRumorLoyaltyFloor = v; });
            AddNumberItem("同城流言冷却回合", variables.cityStrategyRumorImmunityTurns, 0, 36, (v) => { variables.cityStrategyRumorImmunityTurns = v; });
            AddNumberItem("AI褒奖响应标记回合", variables.cityStrategyRumorVictimRewardTurns, 0, 36, (v) => { variables.cityStrategyRumorVictimRewardTurns = v; });
            AddNumberItem("AI褒奖响应追加人数", variables.cityStrategyRumorVictimRewardBoost, 0, 10, (v) => { variables.cityStrategyRumorVictimRewardBoost = v; });

            AddBigTitle("成长资源获取");
            AddGainTable("功绩", variables.meritGain, GainValueConfig.MeritPlaces, "meritGain");
            AddGainTable("技巧点", variables.techniquePointGain, GainValueConfig.TechniquePointPlaces, "techniquePointGain");
            // 技巧点获取倍率：在 Force.GainTechniquePoint 的"减半"之后统一乘，
            // 内政 / 战斗 / 外交 / 事件的所有获取点一次调完；消耗（研究 / 外交 / 装备变更）不受影响。
            // 0 = 完全不获得技巧点；允许小数（0.5 = 半速）。
            AddNumberItem("技巧点获取倍率(0=不获得)", variables.techniquePointGainFactor, 0f, 100f,
                (v) => { variables.techniquePointGainFactor = v; });
            AddGainTable("武将经验", variables.expGain, GainValueConfig.ExpPlaces, "expGain");
            AddGainTable("能力经验", variables.attributeExpGain, GainValueConfig.AttributeExpPlaces, "attributeExpGain");
            // 能力经验 / 适性经验获取倍率：分别乘在两套经验的**写入口**上，
            // 覆盖战斗 / 内政 / 舌战 / 培育 / 事件的全部来源；0 = 完全不获得，允许小数。
            // 与上面两张 GainValueConfig 表的区别：那些是"某场景给多少"，这里是"到手的再乘几倍"。
            AddNumberItem("能力经验获取倍率(0=不获得)", variables.attributeExpGainFactor, 0f, 100f,
                (v) => { variables.attributeExpGainFactor = v; });
            AddNumberItem("适性经验获取倍率(0=不获得)", variables.abilityExpGainFactor, 0f, 100f,
                (v) => { variables.abilityExpGainFactor = v; });
            // 战斗中的功绩 / 能力经验 / 兵种适性经验 / 技巧点已统一由 CombatExpTable 按原版 Exp 表给出，
            // 那是 97 行的二维表（一行同时含 5 项属性经验 + 6 项适性经验 + 功绩 + 技巧点），
            // 不适合拆成这里的一维滑块。要调节奏请改 CombatExpTable.BuildTable 的对应行。
            AddTitle("战斗功绩/经验/技巧点：见 CombatExpTable（原版 Exp 表逐行对齐）");

            // 宝物与装备：搜索人才的产出概率 / 限流（GainValueConfig 的 ItemDiscover* 段）
            // 与国库容量。节奏口径见 ForceItemDiscover 的类注释。
            AddBigTitle("宝物与装备产出");
            AddGainTable("搜索人才产出", variables.itemDiscoverGain, GainValueConfig.ItemDiscoverPlaces, "itemDiscoverGain");
            // 国库容量：两项同时为 0 = 不设上限（策划案 4.2 的 v1 默认口径），
            // 任意一项调到大于 0 即恢复「基础容量 + 城数 × 每城增量」的上限计算
            AddNumberItem("国库基础容量(件，0=不限)", variables.treasuryLimitBase, 0, 999, (v) => { variables.treasuryLimitBase = v; });
            AddNumberItem("国库每城容量增量(件，0=不限)", variables.treasuryLimitPerCity, 0, 99, (v) => { variables.treasuryLimitPerCity = v; });

            // 装备变更（授予 / 没收一件珍品）的成本：技巧点，默认 50，0 = 免费。
            // 2026-10 改版后不再有忠诚曲线、不占行动力、不限每回合次数（见 ItemGrantRules）。
            AddNumberItem("装备变更技巧点消耗(0=免费)", variables.itemChangeTechniqueCost, 0, 10000, (v) => { variables.itemChangeTechniqueCost = v; });

            
            // 能力研究 / 培育：势力级能力研究的金钱消耗、培育的金钱消耗 /
            // 单次提升点数 / 触发概率（GainValueConfig 的 AbilityStudy* 段，见 AbilityStudySystem）。
            AddBigTitle("能力研究与培育");
            AddGainTable("能力研究与培育", variables.abilityStudyGain, GainValueConfig.AbilityStudyPlaces, "abilityStudyGain");

            AddBigTitle("Mod相关");
            GameEvent.OnScenarioVariablesSetting?.Invoke(this, scenario);
        }





        /// <summary>
        /// 根据难度预设AI每回合加成。
        /// </summary>
        void ApplyAIDifficultyBonus(ScenarioVariables variables, int difficulty)
        {
            switch (difficulty)
            {
                case 2: // 困难
                    variables.aiTurnAddGold = 200;
                    variables.aiTurnAddFood = 2000;
                    variables.aiTurnAddTroops = 500;
                    variables.aiTurnAddArms = 300;
                    break;
                case 3: // 超级
                    variables.aiTurnAddGold = 500;
                    variables.aiTurnAddFood = 5000;
                    variables.aiTurnAddTroops = 1000;
                    variables.aiTurnAddArms = 800;
                    break;
                default:
                    variables.aiTurnAddGold = 0;
                    variables.aiTurnAddFood = 0;
                    variables.aiTurnAddTroops = 0;
                    variables.aiTurnAddArms = 0;
                    break;
            }
        }

        /// <summary>
        /// 刷新"参数预设"区块的四个常驻控件：名字输入框 / 预设下拉 / 另存为按钮 / 删除按钮。
        ///
        /// 【为什么不在这里动态建行】预设属于"整页生效"的全局操作，跟着参数列表一起滚动很不方便；
        /// 现改由 Prefab 上固定的四个节点承担（<c>root/saveName</c>、<c>root/select</c>、
        /// <c>root/saveTo</c>、<c>root/delete</c>），本方法只做三件事：
        /// 同步输入框文本、重填下拉选项、重挂按钮监听。
        ///
        /// 预设来源见 <see cref="ScenarioVariablesPresetManager"/>：
        ///   · 模组：{模组}/Data/ScenarioVariables/{名字}.json
        ///   · 自建：{CustomEditRootPath}/Data/ScenarioVariables/{名字}.json（保存目标）
        /// 剧本用 <c>Info.variablesPreset</c> 指定默认读哪个，进界面时已由
        /// <c>Scenario.LoadVariables</c> 自动套用一次，这里只负责"换一套 / 存一套 / 删一套"。
        ///
        /// 【Prefab 未绑定字段时的行为】<see cref="UIGameSetting"/> 等子界面没有这几个节点，
        /// 对应字段为 null，各步都判空跳过，界面不会报错。
        /// </summary>
        /// <param name="scenario">当前编辑的剧本</param>
        void ShowPresetSection(Scenario scenario)
        {
            if (scenario == null)
                return;

            // 下拉 / 按钮回调统一从字段取剧本，见 presetTargetScenario 的注释
            presetTargetScenario = scenario;

            string current = scenario.Info != null ? scenario.Info.variablesPreset : null;
            // 输入框里上一次写的名字优先（整页刷新后要保住玩家刚输入的内容）
            if (string.IsNullOrEmpty(presetNameInput))
                presetNameInput = ScenarioVariablesPresetManager.SanitizeName(current);

            RefreshPresetNameInput();
            RefreshPresetDropdown(current);
            RefreshPresetButtons();
        }

        /// <summary>
        /// 把内存里的预设名回写到输入框，并重挂"结束编辑"回调。
        ///
        /// 保存 / 删除都以输入框里的名字为准；玩家回车或失焦时写回 <see cref="presetNameInput"/>，
        /// 顺带把清洗后的结果（非法字符被替换成下划线）显示回输入框，避免存下来的名字和看到的不一致。
        /// </summary>
        void RefreshPresetNameInput()
        {
            if (saveNameInput == null)
                return;

            // 正在输入时不覆盖，否则玩家一边打字一边被刷新（如调难度）会把内容顶掉
            if (!saveNameInput.isFocused && saveNameInput.text != presetNameInput)
                saveNameInput.text = presetNameInput;

            saveNameInput.onEndEdit.RemoveAllListeners();
            saveNameInput.onEndEdit.AddListener(OnPresetNameEndEdit);
        }

        /// <summary>
        /// 刷新预设下拉：选项来自磁盘扫描，选中项默认落在剧本指定的预设上。
        /// </summary>
        /// <param name="current">剧本当前指定的预设名（可为空）</param>
        void RefreshPresetDropdown(string current)
        {
            if (presetDropdown == null || presetDropdown.dropdown == null)
                return;

            List<string> names = ScenarioVariablesPresetManager.GetNames();
            bool hasPreset = names.Count > 0;

            // 一个预设都没有时给一条占位项并禁用交互，避免空下拉在某些分辨率下显示成空白块
            List<string> options = hasPreset ? names : new List<string> { "（无预设）" };

            int curIndex = 0;
            if (hasPreset && !string.IsNullOrEmpty(current))
            {
                int idx = names.IndexOf(current);
                if (idx >= 0)
                    curIndex = idx;
            }

            // 选中即套用：套用后整页重建，玩家能立刻看到每一项的新值
            presetDropdown.SetValue(curIndex, options, OnPresetDropdownChanged);
            presetDropdown.dropdown.interactable = hasPreset;
        }

        /// <summary>重挂"另存为 / 删除"两个按钮的点击回调（常驻对象，每次刷新先清旧监听）。</summary>
        void RefreshPresetButtons()
        {
            if (savePresetButton != null)
            {
                savePresetButton.onClick.RemoveAllListeners();
                savePresetButton.onClick.AddListener(OnClickSavePreset);
            }

            if (deletePresetButton != null)
            {
                deletePresetButton.onClick.RemoveAllListeners();
                deletePresetButton.onClick.AddListener(OnClickDeletePreset);
            }
        }

        /// <summary>输入框结束编辑（回车 / 失焦）：清洗名字并写回字段与输入框。</summary>
        /// <param name="text">输入框当前文本</param>
        void OnPresetNameEndEdit(string text)
        {
            presetNameInput = ScenarioVariablesPresetManager.SanitizeName(text);
            if (saveNameInput != null && saveNameInput.text != presetNameInput)
                saveNameInput.text = presetNameInput;
        }

        /// <summary>取当前要操作的预设名：优先读输入框，输入框缺失时退回字段缓存。</summary>
        /// <returns>已清洗的预设名</returns>
        string GetPresetNameInput()
        {
            string text = saveNameInput != null ? saveNameInput.text : presetNameInput;
            return ScenarioVariablesPresetManager.SanitizeName(text);
        }

        /// <summary>下拉选中项变化：套用对应预设并整页刷新。</summary>
        /// <param name="index">选项下标</param>
        void OnPresetDropdownChanged(int index)
        {
            Scenario scenario = presetTargetScenario;
            if (scenario == null)
                return;

            // 选项每次都从磁盘现取，与填进下拉时的列表保持同序
            List<string> names = ScenarioVariablesPresetManager.GetNames();
            if (index < 0 || index >= names.Count)
                return;

            if (ScenarioVariablesPresetManager.TryApply(scenario, names[index]))
            {
                if (scenario.Info != null)
                    scenario.Info.variablesPreset = names[index];
                presetNameInput = names[index];
                RefreshSetting();
            }
        }

        /// <summary>
        /// "另存为"点击：用输入框里的名字写成一份新预设（同名则覆盖），并把它设为剧本默认预设。
        /// </summary>
        void OnClickSavePreset()
        {
            Scenario scenario = presetTargetScenario;
            if (scenario == null || scenario.Variables == null)
                return;

            string saveName = GetPresetNameInput();
            if (!ScenarioVariablesPresetManager.Save(saveName, scenario.Variables))
                return;

            if (scenario.Info != null)
                scenario.Info.variablesPreset = saveName;
            presetNameInput = saveName;
            RefreshSetting();
        }

        /// <summary>
        /// "删除"点击：只允许删自建目录里的预设；模组 / 内置预设是只读的，管理器会拒绝并说明原因。
        /// </summary>
        void OnClickDeletePreset()
        {
            string saveName = GetPresetNameInput();
            if (!ScenarioVariablesPresetManager.Delete(saveName))
                return;

            Scenario scenario = presetTargetScenario;
            if (scenario != null && scenario.Info != null
                && string.Equals(scenario.Info.variablesPreset, saveName, System.StringComparison.OrdinalIgnoreCase))
                scenario.Info.variablesPreset = null;

            // 置空后由 ShowPresetSection 重新按剧本预设名回填（无预设时为 default）
            presetNameInput = null;
            RefreshSetting();
        }

        public virtual void RefreshSetting()
        {
            for (int i = 0; i < itemList.Count; i++)
                RemoveItem(itemList[i]);
            itemList.Clear();
            // 用 OnOpen 记录的目标剧本重建，而不是 Scenario.CurSelected：
            // 开局前的入口传进来的是"准备开局的剧本"，两者可能不是同一个对象。
            ShowVariables(TargetScenario != null ? TargetScenario : Scenario.CurSelected);
        }

        /// <summary>延迟重建请求标记：一次输入只排队一次，避免连续输入反复重建</summary>
        bool refreshSettingPending;

        /// <summary>
        /// 延迟一帧重建参数列表（专供"输入框改完要重建列表"的回调使用）。
        ///
        /// 【为什么不能同步重建】数字输入框的回调链是
        /// <c>InputField.onValueChanged → UIIntegerField.OnInputNumberChanged → 本类 lambda</c>，
        /// 它运行在 <c>InputField.LateUpdate</c> 内部（移动端走触摸键盘分支，
        /// 见 com.unity.ugui InputField.cs:1470-1537）。在回调里直接
        /// <see cref="RefreshSetting"/> 会把正在输入的这一行 <c>SetActive(false)</c>，
        /// 触发 OnDisable → DeactivateInputField → <c>m_Keyboard = null</c>；
        /// 但 LateUpdate 不会就此返回，随后仍要执行 <c>m_Keyboard.status</c>
        /// （InputField.cs:1539），于是抛 NullReferenceException。
        /// 桌面端 <c>InPlaceEditing()</c> 恒为 true、LateUpdate 提前 return，所以只在该分支上暴露
        /// （Android / iOS 真机）。
        ///
        /// 延迟一帧等本轮 LateUpdate 走完再重建，界面表现仍是"改完立刻跟着变"。
        /// 协程挂在窗口自身：窗口关闭时协程自动停止，正好不需要再重建。
        /// </summary>
        public void RefreshSettingNextFrame()
        {
            if (refreshSettingPending) return;
            refreshSettingPending = true;
            StartCoroutine(RefreshSettingRoutine());
        }

        /// <summary>延迟重建协程：等一帧后执行真正的重建。</summary>
        IEnumerator RefreshSettingRoutine()
        {
            yield return null;
            refreshSettingPending = false;

            // 等这一帧的期间窗口可能被关闭（父节点失活时协程会停止，这里再补一层保险）
            if (!gameObject.activeInHierarchy)
                yield break;

            RefreshSetting();
        }

        public void RemoveItem(GameObject item)
        {
            string name = item.name;
            switch (name)
            {
                case "titleObj":
                    pool_titleObj.Add(item);
                    break;
                case "bigTitleObj":
                    pool_bigTitleObj.Add(item);
                    break;
                case "integerObj":
                    pool_integerObj.Add(item);
                    break;
                case "floatObj":
                    pool_floatObj.Add(item);
                    break;
                case "integerSliderObj":
                    pool_integerSliderObj.Add(item);
                    break;
                case "floatSliderObj":
                    pool_floatSliderObj.Add(item);
                    break;
                case "dropdownObj":
                    pool_dropdownObj.Add(item);
                    break;
                case "toggleObj":
                    pool_toggleObj.Add(item);
                    break;
                case "toggleGroupObj":
                    pool_toggleGroupObj.Add(item);
                    break;
                case "buttonObj":
                    pool_buttonObj.Add(item);
                    break;
                case "inputObj":
                    pool_inputObj.Add(item);
                    break;
            }
            item.SetActive(false);
        }

        public void SetItemBehindThis(GameObject item, GameObject t)
        {
            item.transform.SetSiblingIndex(t.transform.GetSiblingIndex() + 1);
        }

        public GameObject AddBigTitle(string title)
        {
            GameObject obj;
            if (pool_bigTitleObj.Count > 0)
            {
                obj = pool_bigTitleObj[0];
                pool_bigTitleObj.RemoveAt(0);
            }
            else
            {
                obj = GameObject.Instantiate(bigTitleObj, bigTitleObj.transform.parent);
                obj.name = "bigTitleObj";
            }
            itemList.Add(obj);
            obj.GetComponent<UITitleField>().Set(title);
            obj.SetActive(true);
            obj.transform.SetAsLastSibling();

            // 大标题不参与折叠，但必须结束上一个分组，避免后续行被错误归组
            EndGroup();
            return obj;
        }

        public GameObject AddTitle(string title)
        {
            GameObject obj;
            if (pool_titleObj.Count > 0)
            {
                obj = pool_titleObj[0];
                pool_titleObj.RemoveAt(0);
            }
            else
            {
                obj = GameObject.Instantiate(titleObj, titleObj.transform.parent);
                obj.name = "titleObj";
            }
            itemList.Add(obj);
            obj.GetComponent<UITitleField>().Set(title);
            obj.SetActive(true);
            obj.transform.SetAsLastSibling();

            // 标题自身就是折叠开关：记录本组、绑定点击、恢复上次折叠状态
            BeginGroup(obj, title);
            return obj;
        }

        /// <summary>
        /// 开始一个新分组（AddTitle 调用）。
        /// 标题文本同时作为折叠状态的键，界面重建后可恢复。
        /// </summary>
        void BeginGroup(GameObject titleObj, string title)
        {
            currentGroupTitleObj = titleObj;
            currentGroupTitle = title;
            currentGroupItems = new List<GameObject>();
            groupItemMap[titleObj] = currentGroupItems;

            groupCount++;
            // 首次出现的分组：第一个展开，其余默认折叠；
            // 玩家手动切换过后，以 collapsedGroups 里的记录为准（重建不覆盖用户操作）。
            if (!collapsedGroups.TryGetValue(title, out bool collapsed))
            {
                collapsed = groupCount > 1;
                collapsedGroups[title] = collapsed;
            }

            UpdateTitleFoldText(titleObj, title, collapsed);
            BindTitleFoldButton(titleObj, title);
        }

        /// <summary>结束当前分组（大标题 / 重建时调用）</summary>
        void EndGroup()
        {
            currentGroupTitleObj = null;
            currentGroupTitle = null;
            currentGroupItems = null;
        }

        /// <summary>该分组当前是否折叠</summary>
        bool IsGroupCollapsed(string title)
        {
            return !string.IsNullOrEmpty(title)
                && collapsedGroups.TryGetValue(title, out bool collapsed)
                && collapsed;
        }

        /// <summary>标题文本加折叠指示（▼ 展开 / ▶ 折叠）</summary>
        void UpdateTitleFoldText(GameObject titleObj, string title, bool collapsed)
        {
            if (titleObj == null)
                return;
            UITitleField field = titleObj.GetComponent<UITitleField>();
            if (field != null)
                field.Set((collapsed ? "▶ " : "▼ ") + title);
        }

        /// <summary>给标题挂点击折叠（复用对象先清旧监听）</summary>
        void BindTitleFoldButton(GameObject titleObj, string title)
        {
            if (titleObj == null)
                return;

            UnityEngine.Events.UnityAction action = () => ToggleGroup(titleObj, title);

            // 根对象：保证有一层可点击热区（模板只有 Text，补全透明 Image）
            BindFoldClick(titleObj, null, action);

            // titleField / bg 等子节点也是独立的 raycast 目标：
            // 只给根对象挂 Button 时，点在文字或背景上会被子节点截获，折叠点不动。
            // 这里把标题下所有 Graphic 都挂上同一个折叠回调，点哪里都能折。
            UnityEngine.UI.Graphic[] graphics =
                titleObj.GetComponentsInChildren<UnityEngine.UI.Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                UnityEngine.UI.Graphic g = graphics[i];
                if (g == null || g.gameObject == titleObj)
                    continue;
                BindFoldClick(g.gameObject, g, action);
            }
        }

        /// <summary>
        /// 给标题的某个节点挂折叠点击。
        /// 复用已有 Button（先清旧监听）；没有 Graphic 时补一层全透明 Image 作为热区。
        /// </summary>
        void BindFoldClick(GameObject obj, UnityEngine.UI.Graphic target, UnityEngine.Events.UnityAction action)
        {
            if (obj == null)
                return;

            UnityEngine.UI.Graphic graphic = target != null ? target : obj.GetComponent<UnityEngine.UI.Graphic>();
            if (graphic == null)
            {
                UnityEngine.UI.Image image = obj.AddComponent<UnityEngine.UI.Image>();
                image.color = new UnityEngine.Color(1f, 1f, 1f, 0f);
                graphic = image;
            }

            // 子节点原本可能是纯装饰（raycastTarget=false），必须打开才能点到
            graphic.raycastTarget = true;

            UnityEngine.UI.Button button = obj.GetComponent<UnityEngine.UI.Button>();
            if (button == null)
            {
                button = obj.AddComponent<UnityEngine.UI.Button>();
                button.targetGraphic = graphic;
            }
            else if (button.targetGraphic == null)
            {
                button.targetGraphic = graphic;
            }

            // 标题只做折叠，不需要按下的颜色变化，避免文字/背景闪色
            button.transition = UnityEngine.UI.Selectable.Transition.None;

            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(action);
        }

        /// <summary>切换指定标题分组的折叠状态</summary>
        void ToggleGroup(GameObject titleObj, string title)
        {
            bool collapsed = !IsGroupCollapsed(title);
            collapsedGroups[title] = collapsed;

            if (groupItemMap.TryGetValue(titleObj, out List<GameObject> items))
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i] != null)
                        items[i].SetActive(!collapsed);
                }
            }

            UpdateTitleFoldText(titleObj, title, collapsed);
        }

        /// <summary>
        /// 把一行加入当前分组并按折叠状态决定是否显示。
        /// AddInputItem 需要"先失活配置组件、后决定显示"，所以单独暴露本方法。
        /// </summary>
        void AttachToGroup(GameObject obj)
        {
            if (currentGroupItems != null)
            {
                currentGroupItems.Add(obj);
                if (IsGroupCollapsed(currentGroupTitle))
                {
                    obj.SetActive(false);
                    return;
                }
            }
            obj.SetActive(true);
        }

        /// <summary>登记一行并加入当前分组（itemList.Add + AttachToGroup）</summary>
        void RegisterItem(GameObject obj)
        {
            itemList.Add(obj);
            AttachToGroup(obj);
        }


        /// <summary>
        /// 一行可点击的按钮。
        ///
        /// 【为什么复用 titleObj 而不是新建一套 prefab】参数界面是纯代码动态生成的，
        /// 每种控件都要求美术在 prefab 里摆一个模板对象；为了两个按钮去改 prefab 代价太大。
        /// 这里直接拿标题行当模板（排版 / 高度 / 字体全部继承），只额外挂一层半透明 Image 做底
        /// 和 Button 做热区 —— Image 是父对象，文字是子对象，渲染顺序上不会遮住文字。
        ///
        /// 【为什么单独一个池】按钮对象带 Button 组件，若回收到 pool_titleObj 再当普通标题行复用，
        /// 会残留 onClick 监听，点标题就触发保存。所以 buttonObj 自己一套池，永不回流。
        /// </summary>
        /// <param name="title">按钮文字</param>
        /// <param name="onClick">点击回调</param>
        /// <returns>生成的对象</returns>
        public GameObject AddButtonItem(string title, System.Action onClick)
        {
            GameObject obj;
            if (pool_buttonObj.Count > 0)
            {
                obj = pool_buttonObj[0];
                pool_buttonObj.RemoveAt(0);
            }
            else
            {
                obj = GameObject.Instantiate(titleObj, titleObj.transform.parent);
                obj.name = "buttonObj";
            }

            UITitleField field = obj.GetComponent<UITitleField>();
            if (field != null)
                field.Set(title);

            // 底色（半透明蓝）：已有 Image 就复用，避免多次 Instantiate 叠出多层
            UnityEngine.UI.Image image = obj.GetComponent<UnityEngine.UI.Image>();
            if (image == null)
            {
                image = obj.AddComponent<UnityEngine.UI.Image>();
                image.color = new UnityEngine.Color(0.16f, 0.42f, 0.78f, 0.55f);
            }

            UnityEngine.UI.Button button = obj.GetComponent<UnityEngine.UI.Button>();
            if (button == null)
            {
                button = obj.AddComponent<UnityEngine.UI.Button>();
                button.targetGraphic = image;
            }
            // 复用对象时必须先清空旧监听，否则上一次刷新挂的回调还在
            button.onClick.RemoveAllListeners();
            if (onClick != null)
                button.onClick.AddListener(() => onClick.Invoke());

            RegisterItem(obj);
            obj.transform.SetAsLastSibling();
            return obj;
        }

        /// <summary>
        /// 一行文本输入：标题单独一行，输入框另起一行（复用 titleObj 的 Text 作为 InputField 的文本组件）。
        ///
        /// 【为什么先 SetActive(false) 再配置】<c>InputField</c> 在 OnEnable 里会立刻
        /// <c>UpdateLabel()</c>，此时若 textComponent 还没赋值就会报空引用。
        /// 因此模板实例化后先失活，属性配齐再激活。
        /// </summary>
        /// <param name="title">行标题</param>
        /// <param name="value">初始文本</param>
        /// <param name="onChange">结束编辑（回车 / 失焦）时回调</param>
        /// <returns>输入行对象</returns>
        public GameObject AddInputItem(string title, string value, System.Action<string> onChange)
        {
            AddTitle(title);

            GameObject obj;
            if (pool_inputObj.Count > 0)
            {
                obj = pool_inputObj[0];
                pool_inputObj.RemoveAt(0);
            }
            else
            {
                obj = GameObject.Instantiate(titleObj, titleObj.transform.parent);
                obj.name = "inputObj";
            }

            itemList.Add(obj);
            obj.SetActive(false);

            // 输入框底色（比按钮更深，视觉上区分"可编辑"与"可点击"）
            UnityEngine.UI.Image image = obj.GetComponent<UnityEngine.UI.Image>();
            if (image == null)
            {
                image = obj.AddComponent<UnityEngine.UI.Image>();
                image.color = new UnityEngine.Color(0f, 0f, 0f, 0.45f);
            }

            UnityEngine.UI.InputField input = obj.GetComponent<UnityEngine.UI.InputField>();
            if (input == null)
            {
                input = obj.AddComponent<UnityEngine.UI.InputField>();
                input.lineType = UnityEngine.UI.InputField.LineType.SingleLine;
                input.targetGraphic = image;
            }

            // titleObj 的 Text 直接拿来当输入文本组件。
            // 优先走 UITitleField.title（prefab 里显式绑定的那个），拿不到再退回子节点搜索。
            UITitleField titleField = obj.GetComponent<UITitleField>();
            UnityEngine.UI.Text textComp = (titleField != null && titleField.title != null)
                ? titleField.title
                : obj.GetComponentInChildren<UnityEngine.UI.Text>(true);
            input.textComponent = textComp;

            // 复用对象：上一轮的监听必须清掉，否则保存 / 删除会被触发多次
            input.onEndEdit.RemoveAllListeners();
            input.text = value ?? string.Empty;
            if (onChange != null)
                input.onEndEdit.AddListener((text) => onChange(text));

            // 输入行已配置完成：加入当前分组并按折叠状态决定显示
            AttachToGroup(obj);
            obj.transform.SetAsLastSibling();
            return obj;
        }

        public GameObject AddNumberItem(string title, int number, int min, int max, System.Action<int> onChange)
        {
            GameObject obj;
            if (pool_integerObj.Count > 0)
            {
                obj = pool_integerObj[0];
                pool_integerObj.RemoveAt(0);
            }
            else
            {
                obj = GameObject.Instantiate(integerObj, integerObj.transform.parent);
                obj.name = "integerObj";
            }

            bool locked = IsTitleLocked(title);
            obj.GetComponent<UIIntegerField>().Set(locked ? title + LockedSuffix : title, number, min, max,
                locked ? null : onChange);
            RegisterItem(obj);
            SetRowInteractable(obj, !locked);
            obj.transform.SetAsLastSibling();
            return obj;
        }

        /// <summary>
        /// 渲染一张"获取地点 → 数值"的配置表。
        ///
        /// 键来自 GainPlace 枚举（表归属集中维护在 GainValueConfig 里），
        /// 所以以后新增获取地点只需加枚举项 + 填默认值，不需要再手写界面行。
        /// </summary>
        /// <param name="lockField">对应 ScenarioVariables 的字段名；剧本显式配置了该字段时整表只读</param>
        void AddGainTable(string title, GainValueConfig config, GainPlace[] places, string lockField)
        {
            if (config == null || places == null || places.Length == 0)
            {
                AddTitle(title + "（暂无可配置项）");
                return;
            }

            AddTitle(title);
            for (int i = 0; i < places.Length; i++)
            {
                GainPlace place = places[i];        // 每轮一个副本，避免闭包捕获循环变量

                if (GainValueConfig.KindOf(place) == GainValueKind.Range)
                {
                    // 区间类：最小值 / 最大值两行
                    config.GetRange(place, out int min, out int max);
                    GameObject minRow = AddNumberItem(GainValueConfig.NameOf(place) + " 最小", min, 0, GainValueConfig.MaxOf(place),
                        v =>
                        {
                            config.GetRange(place, out int curMin, out int curMax);
                            config.SetRange(place, v, curMax);
                        });
                    LockRowIfFieldLocked(minRow, lockField);

                    GameObject maxRow = AddNumberItem(GainValueConfig.NameOf(place) + " 最大", max, 0, GainValueConfig.MaxOf(place),
                        v =>
                        {
                            config.GetRange(place, out int curMin, out int curMax);
                            config.SetRange(place, curMin, v);
                        });
                    LockRowIfFieldLocked(maxRow, lockField);
                }
                else
                {
                    GameObject row = AddNumberItem(GainValueConfig.NameOf(place), config.Get(place), 0, GainValueConfig.MaxOf(place),
                        v => config.Set(place, v));
                    LockRowIfFieldLocked(row, lockField);
                }
            }
        }

        public GameObject AddNumberItem(string title, float number, float min, float max, System.Action<float> onChange)
        {
            GameObject obj;
            if (pool_floatObj.Count > 0)
            {
                obj = pool_floatObj[0];
                pool_floatObj.RemoveAt(0);
            }
            else
            {
                obj = GameObject.Instantiate(floatObj, floatObj.transform.parent);
                obj.name = "floatObj";
            }
            bool locked = IsTitleLocked(title);
            obj.GetComponent<UIFloatField>().Set(locked ? title + LockedSuffix : title, number, min, max,
                locked ? null : onChange);
            RegisterItem(obj);
            SetRowInteractable(obj, !locked);
            obj.transform.SetAsLastSibling();
            return obj;
        }

        public GameObject AddSliderItem(string title, int value, int min, int max, System.Action<int> onValueChange)
        {
            GameObject obj;
            if (pool_integerSliderObj.Count > 0)
            {
                obj = pool_integerSliderObj[0];
                pool_integerSliderObj.RemoveAt(0);
            }
            else
            {
                obj = GameObject.Instantiate(integerSliderObj, integerSliderObj.transform.parent);
                obj.name = "integerSliderObj";
            }
            bool locked = IsTitleLocked(title);
            obj.GetComponent<UIIntegerSliderField>().Set(locked ? title + LockedSuffix : title, value, min, max,
                locked ? null : onValueChange);
            RegisterItem(obj);
            SetRowInteractable(obj, !locked);
            obj.transform.SetAsLastSibling();
            return obj;
        }

        public GameObject AddSliderItem(string title, float value, float min, float max, System.Action<float> onValueChange)
        {
            GameObject obj;
            if (pool_floatSliderObj.Count > 0)
            {
                obj = pool_floatSliderObj[0];
                pool_floatSliderObj.RemoveAt(0);
            }
            else
            {
                obj = GameObject.Instantiate(floatSliderObj, floatSliderObj.transform.parent);
                obj.name = "floatSliderObj";
            }
            bool locked = IsTitleLocked(title);
            obj.GetComponent<UIFloatSliderField>().Set(locked ? title + LockedSuffix : title, value, min, max,
                locked ? null : onValueChange);
            RegisterItem(obj);
            SetRowInteractable(obj, !locked);
            obj.transform.SetAsLastSibling();
            return obj;
        }

        public GameObject AddToggleItem(string title, bool value, System.Action<bool> onValueChange)
        {
            GameObject obj;
            if (pool_toggleObj.Count > 0)
            {
                obj = pool_toggleObj[0];
                pool_toggleObj.RemoveAt(0);
            }
            else
            {
                obj = GameObject.Instantiate(toggleObj, toggleObj.transform.parent);
                obj.name = "toggleObj";
            }
            bool locked = IsTitleLocked(title);
            obj.GetComponent<UIToggleField>().Set(locked ? title + LockedSuffix : title, value,
                locked ? null : onValueChange);
            RegisterItem(obj);
            SetRowInteractable(obj, !locked);
            obj.transform.SetAsLastSibling();
            return obj;
        }

        public GameObject AddDropdownItem(string title, int value, List<string> values, System.Action<int> onValueChange)
        {
            GameObject obj;
            if (pool_dropdownObj.Count > 0)
            {
                obj = pool_dropdownObj[0];
                pool_dropdownObj.RemoveAt(0);
            }
            else
            {
                obj = GameObject.Instantiate(dropdownObj, dropdownObj.transform.parent);
                obj.name = "dropdownObj";
            }
            bool locked = IsTitleLocked(title);
            obj.GetComponent<UIDropdownField>().Set(locked ? title + LockedSuffix : title, value, values,
                locked ? null : onValueChange);
            RegisterItem(obj);
            SetRowInteractable(obj, !locked);
            obj.transform.SetAsLastSibling();
            return obj;
        }

        public GameObject AddToggleGroupItem(string title, int value, List<string> values, System.Action<int> onValueChange)
        {
            GameObject obj;
            if (pool_toggleGroupObj.Count > 0)
            {
                obj = pool_toggleGroupObj[0];
                pool_toggleGroupObj.RemoveAt(0);
            }
            else
            {
                obj = GameObject.Instantiate(toggleGroupObj, toggleGroupObj.transform.parent);
                obj.name = "toggleGroupObj";
            }
            bool locked = IsTitleLocked(title);
            obj.GetComponent<UIToggleGroupField>().Set(locked ? title + LockedSuffix : title, value, values,
                locked ? null : onValueChange);
            RegisterItem(obj);
            SetRowInteractable(obj, !locked);
            obj.transform.SetAsLastSibling();
            return obj;
        }

        public virtual void OnStartGame()
        {
            if (onSure != null)
            {
                onSure.Invoke();
                return;
            }

            // 剧本加载全程是同步的（LoadWorld 内部会一路同步执行到 Scenario.Start），
            // 若在这里直接调用 Scenario.StartScenario，本帧根本来不及把 loading 界面渲染出来，
            // 玩家看到的只会是画面卡死。
            // 因此这里改为协程的方式：先显示 loading 界面，等一帧让它真正渲染出来后再执行后续逻辑。
            // 注意：协程必须挂在常驻对象(App)上启动，因为后续会关闭本界面，
            // GameObject 一旦被 SetActive(false)，其自身的协程会被中断。
            App.Instance.StartCoroutine(StartGameRoutine());
        }

        /// <summary>
        /// 开始游戏协程：显示 loading 界面 -> 等一帧 -> 关闭剧本参数界面 -> 分帧加载剧本。
        /// 加载由 Scenario.StartScenarioRoutine 驱动：五个重阶段之间各让出一帧，
        /// 使 loading 界面上的阶段进度文本能真正渲染出来；
        /// loading 界面的移除由剧本加载成功后的 Scenario.Start() 负责（关闭 window_loading 并打开 window_game）。
        /// </summary>
        /// <returns>协程迭代器</returns>
        IEnumerator StartGameRoutine()
        {
            // 1.先显示 loading 界面
            Window.Instance.Open("window_loading");

            // 2.等待一帧,确保 loading 界面已经显示成功(渲染到屏幕上)之后,再执行后续逻辑
            yield return null;

            // 3.关闭剧本参数界面
            Window.Instance.Close("window_scenario_variables");

            // 4.分帧加载剧本:解析通用数据 → 解析剧本数据 → 构建开局势力 → 读取地图数据 → 初始化世界,
            // 加载成功后由 Scenario.Start() 移除 loading 界面并进入游戏
            yield return Scenario.StartScenarioRoutine(Scenario.CurSelected, TargetShortScenario);
        }

        public virtual void OnCancel()
        {
            if (onCancel != null)
            {
                onCancel.Invoke();
                return;
            }
            Window.Instance.Close("window_scenario_variables");
            Window.Instance.Open("window_scenario_force_select", TargetShortScenario);
        }
    }
}
