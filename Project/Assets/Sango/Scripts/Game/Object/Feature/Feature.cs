/*
 * 文件名：Feature.cs
 * 描述：特技数据（Features.json）与**特技培育规则**（对齐 Open311 force_learn_skill）。
 *
 * 为什么规则也放在这里：
 *   原版 `force_learn_skill`（s11_game_ai_force_cmd_learn.cpp:190-386）是一个按
 *   `Ability::get_skill_id()` 分支的巨大 switch，每个 case 自带"算分公式 + 前置条件"，
 *   特技 Id 硬编码在 AI 代码里。本项目把这份分支表搬进 Features.json：
 *   Feature 上的 learnXxx 字段决定"这条特技谁最适合学、在什么条件下才能学"，
 *   代码侧只按枚举分派算法（见文件末尾的 FeatureLearnRule）。
 *   ⇒ 新增 / 调整特技只需改数据，不用改 AI 代码。
 *
 * 对齐出处：
 *   · 打分分支总表 —— s11_game_ai_force_cmd_learn.cpp:190-386
 *   · 阶段一比较器 —— 同文件 :151-186（skill_set / 剩余名额 / rand_bool(50)）
 *   · 取适性       —— Person::get_tekisei()（Tekisei_C=0 / B=1 / A=2 / S=3，s11_enum_scen.h:559-566）
 *   · 取属性       —— Person::get_stat()（含伤病折减）
 *   · 设施前置     —— Game::ai_table_get_gov_facility_count + FacilityId_*
 *   · 驻在地前置   —— Building::get_city_id()（<0 = 关/港/阵，>=0 = 都市）
 */

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Sango.Core.Action;
using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>
    /// 特技培育的打分口径（每个取值对应原版 switch 里的一类 score 公式）。
    /// </summary>
    public enum FeatureLearnScoreKind : int
    {
        /// <summary>
        /// 原版 default 分支：<c>max(枪/戟/弩/骑/兵器/水军 适性) × 武力</c>（不要求适性 ≥ B）。
        /// </summary>
        Default = 0,

        /// <summary>智力（<c>person->get_stat(PersonStatType_Intelligence)</c>）</summary>
        Intelligence = 1,

        /// <summary>政治</summary>
        Politics = 2,

        /// <summary>魅力</summary>
        Charisma = 3,

        /// <summary>智力 + 政治（原版 SkillId_Ronkyaku 论客）</summary>
        IntelligencePlusPolitics = 4,

        /// <summary>统率 + 武力 + 智力 + 政治（原版 SkillId_Shidou 指导）</summary>
        FourStatSum = 5,

        /// <summary>
        /// <c>MaxPersonStat * 5 - 五维之和</c>（原版给搬运 / 眼力 / 米道系 / 屯田的反向打分：
        /// 五维越低越优先，因为这些特技是给内政型武将用的）。
        /// </summary>
        ReverseFiveStatSum = 6,

        /// <summary>
        /// <c>兵种适性 × 武力</c>（原版各兵种神 / 将 / 长驱 / 疾驰 / 射程 / 工神）。
        /// 取哪个兵种由 <see cref="Feature.learnAptitudeKind"/> 决定，
        /// 是否要求适性 ≥ B 由 <see cref="Feature.learnAptitudeAtLeastB"/> 决定。
        /// </summary>
        AptitudeStrength = 7,
    }

    /// <summary>
    /// 打分取哪一个兵种适性（对齐原版 <c>person->get_tekisei(Heishu_X)</c> 的取法）。
    /// 凡取 <c>Max...</c> 的，等价于原版 <c>std::max({...})</c>。
    /// </summary>
    public enum FeatureLearnAptitudeKind : int
    {
        /// <summary>不取适性</summary>
        None = 0,
        /// <summary>枪（Heishu_Yari）</summary>
        Spear = 1,
        /// <summary>戟（Heishu_Geki）</summary>
        Halberd = 2,
        /// <summary>弩（Heishu_Bow）</summary>
        Bow = 3,
        /// <summary>骑（Heishu_Cavalry）</summary>
        Cavalry = 4,
        /// <summary>兵器（Heishu_Siege）</summary>
        Siege = 5,
        /// <summary>水军（Heishu_Navy）</summary>
        Navy = 6,
        /// <summary>枪/戟取高（原版 SkillId_Toushin 斗神）</summary>
        MaxSpearHalberd = 7,
        /// <summary>枪/戟/骑取高（原版 SkillId_Mosa 猛者）</summary>
        MaxSpearHalberdCavalry = 8,
        /// <summary>六兵种取高（原版 default 分支）</summary>
        MaxAll = 9,
    }

    /// <summary>
    /// 培育该特技时要求的驻在地（对齐原版 <c>Building::get_city_id()</c> 判据）。
    /// </summary>
    public enum FeatureLearnPlaceKind : int
    {
        /// <summary>不限（原版没有 get_city_id 判断的分支）</summary>
        Any = 0,
        /// <summary>必须驻在**都市**（原版 <c>service->get_city_id() &gt;= 0</c>）</summary>
        City = 1,
        /// <summary>必须驻在**关/港/阵**（原版 <c>service->get_city_id() &lt; 0</c>，屯田用）</summary>
        GatePort = 2,
    }

    /// <summary>
    /// 培育该特技时要求都市里拥有的设施（对齐原版 <c>FacilityId_*</c> 判据）。
    /// 判定走本项目的 <see cref="BuildingKindType"/>。
    /// </summary>
    public enum FeatureLearnFacilityKind : int
    {
        /// <summary>无要求</summary>
        None = 0,
        /// <summary>市场系（原版 Market / MarketLv2 / MarketLv3）</summary>
        Market = 1,
        /// <summary>锻冶系（原版 Smith / SmithLv2 / SmithLv3）</summary>
        Smith = 2,
        /// <summary>厩舍系（原版 Stable / StableLv2 / StableLv3）</summary>
        Stable = 3,
        /// <summary>工房（原版 Workshop）</summary>
        Workshop = 4,
        /// <summary>造船厂（原版 Shipyard）</summary>
        Shipyard = 5,
    }

    /// <summary>
    /// 城池特性的收益归属方式。
    /// 只有把特性配置到城池（City.featureIds）时才生效；配置给武将时忽略本字段。
    /// 具体解析见 <see cref="City.ResolveFeatureBenefitCity"/>。
    /// </summary>
    public enum CityFeatureTargetType : int
    {
        /// <summary>
        /// 自动（默认，兼容旧数据）：
        /// 普通城加给自己；关/港加到所属城市；与所属城市不同势力时加到本势力首都。
        /// </summary>
        Auto = 0,
        /// <summary>只加到自己所在据点，不向所属城市转发。</summary>
        Self = 1,
        /// <summary>
        /// 加到所属城市（从属都市）；没有所属城市时加给自己；
        /// 与所属城市不同势力时加到本势力首都。
        /// </summary>
        BelongCity = 2,
    }

    /// <summary>
    /// 特性
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public class Feature : SangoObjectExtensionData
    {
        private string _name;
        public override string Name
        {
            get
            {
                if (actionEntities == null)
                    return $"<color=#6D6D6D>{_name}</color>";
                else
                    return _name;
            }

            set
            {
                _name = value;
            }
        }

        /// <summary>
        /// 描述
        /// </summary>
        [JsonProperty] public string desc;

        /// <summary>开启人口规则时，防止所在据点被劫掠人口或在内政设施被摧毁时损失人口。</summary>
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool hantuPopulationProtection;

        /// <summary>
        /// 类型
        /// </summary>
        [JsonProperty] public int kind;

        /// <summary>
        /// 等级
        /// </summary>
        [JsonProperty] public int level;

        /// <summary>
        /// 是否唯一
        /// </summary>
        [JsonProperty] public bool only;

        /// <summary>
        /// 城池特性的收益归属（<see cref="CityFeatureTargetType"/>）。
        /// 仅当本特性配置在城池上时生效；0 = 自动（按所属城市/势力判定）。
        /// </summary>
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public int cityTargetType;

        /// <summary>
        /// 子特技 Id 列表（仅 <see cref="FeatureKindType.Mixed"/> 混合组使用）。
        /// 混合组自身不产生效果，各检测点按子特技各自的 kind 判定是否生效。
        /// </summary>
        [JsonProperty] public int[] childListId;

        /// <summary>
        /// 子特技（运行期解析结果，仅混合组；指向剧本公共数据的引用，不复制）。
        /// </summary>
        [JsonIgnore] public SangoObjectList<Feature> childList;

        /// <summary>
        /// 效果实体集合
        /// </summary>
        [JsonProperty]
        public Newtonsoft.Json.Linq.JArray actionEntities;

        // ==================== 培育（force_learn_skill）规则 ====================
        //
        // 对齐出处：s11_game_ai_force_cmd_learn.cpp:190-386 —— 原版是一个按特技 Id 分支的
        // 巨大 switch，每个 case 自带"算分公式 + 前置条件"。本项目把这份分支表搬到数据里：
        // 下列字段决定"这条特技谁最适合学、在什么条件下才能学"，代码只按枚举分派算法。
        // 未填的字段取默认值 = 原版 default 分支（前线 + 六兵种适性取高 × 武力）。

        /// <summary>
        /// 培育打分口径（<see cref="FeatureLearnScoreKind"/>）。
        /// 默认 0 = 原版 default 分支：<c>max(六兵种适性) × 武力</c>。
        /// </summary>
        [JsonProperty] public int learnScoreKind;

        /// <summary>
        /// 打分取哪个兵种适性（<see cref="FeatureLearnAptitudeKind"/>）。
        /// 仅在 <see cref="learnScoreKind"/> = AptitudeStrength / Default 时有意义。
        /// </summary>
        [JsonProperty] public int learnAptitudeKind;

        /// <summary>
        /// 是否要求该兵种适性 ≥ B（<see cref="FeatureLearnRule.AptitudeB"/>）。
        /// 原版只有"射程 / 工神"两组不检查 B，其余兵种神都要求 ≥ B；default 分支也不检查。
        /// </summary>
        [JsonProperty] public bool learnAptitudeAtLeastB;

        /// <summary>
        /// 是否要求培育者所在据点为**前线**（原版 <c>kyoten_[index].state == KyotenState_Front</c>）。
        /// **默认 true** —— 原版 default 分支与绝大多数 case 都要求前线；
        /// 只有论客 / 指导 / 搬运 / 眼力 / 米道系 / 名声 / 能吏 / 繁殖 / 发明 / 造船 / 屯田
        /// 这些内政类特技显式填 false。
        /// </summary>
        [JsonProperty] public bool learnRequireFront = true;

        /// <summary>
        /// 培育者驻在地要求（<see cref="FeatureLearnPlaceKind"/>）：不限 / 必须都市 / 必须关港。
        /// </summary>
        [JsonProperty] public int learnPlaceKind;

        /// <summary>
        /// 培育者所在都市必须拥有的设施（<see cref="FeatureLearnFacilityKind"/>）。
        /// </summary>
        [JsonProperty] public int learnFacilityKind;

        /// <summary>
        /// 培育者所在据点的兵力下限（原版 SkillId_Tonden 屯田要求 ≥ 10000）。0 = 不限。
        /// </summary>
        [JsonProperty] public int learnMinTroops;

        public void InitActions(List<ActionBase> list, params SangoObject[] sangoObjects)
        {
            if (actionEntities == null) return;
            for (int i = 0; i < actionEntities.Count; i++)
            {
                JObject valus = actionEntities[i] as JObject;
                ActionBase action = ActionBase.Create(valus.Value<string>("class"));
                if (action != null)
                {
                    // 末尾追加 Feature 自身：Action 需要"特技 Id"做持久次数 / 冷却 / 一次性状态的键。
                    // 追加在末尾不影响现有 Action 按 [0]/[1] 取宿主。
                    SangoObject[] args = new SangoObject[sangoObjects.Length + 1];
                    for (int j = 0; j < sangoObjects.Length; j++)
                        args[j] = sangoObjects[j];
                    args[sangoObjects.Length] = this;

                    action.Init(valus, args);
                    list.Add(action);
                }
            }
        }

        /// <summary>
        /// 是否配置了"人物常驻被动"条目（<c>PersonAddAttribute</c> / <c>PersonAddExpFactor</c>）。
        ///
        /// 【用途】<see cref="Person.RebuildPersonPassive"/> 在每个武将初始化时都会跑一次，
        /// 若每条特技都要翻一遍 <c>actionEntities</c> 的 JSON，读档时就是
        /// "人数 × 特技数 × 条目数" 次 JObject 属性查找。这里在剧本准备阶段解析一次，
        /// 运行期只剩一个 bool 判断（配置在运行期不会变，缓存安全）。
        /// </summary>
        [JsonIgnore] public bool hasPersonPassive;

        /// <summary>
        /// 是否配置了"月初效果"条目（<c>PersonMonthlyEffect</c>）。
        /// 用途同上：让 <see cref="FeatureMonthlyEffectSystem"/> 每月遍历时跳过绝大多数特技。
        /// </summary>
        [JsonIgnore] public bool hasMonthlyEffect;

        /// <summary>
        /// 剧本准备：把 childListId 解析成子特技对象列表（混合组专用），
        /// 顺带把"是否含常驻被动 / 月初效果"这两个标志位算出来。
        /// 子特技是剧本公共数据的引用，直接共享，不复制。
        /// </summary>
        /// <param name="scenario">当前剧本</param>
        public override void OnScenarioPrepare(Scenario scenario)
        {
            base.OnScenarioPrepare(scenario);

            if (childListId != null && childListId.Length > 0
                && scenario != null && scenario.CommonData != null)
            {
                childList = scenario.Array2ObjectList(scenario.CommonData.Features, childListId);
            }

            RefreshEffectMarkers();
        }

        /// <summary>
        /// 扫描 actionEntities，标记"是否含常驻被动 / 月初效果"。
        ///
        /// 【幂等】每次都按当前配置重算，不累加，重复调用安全。
        /// </summary>
        void RefreshEffectMarkers()
        {
            hasPersonPassive = false;
            hasMonthlyEffect = false;
            if (actionEntities == null)
                return;

            for (int i = 0; i < actionEntities.Count; i++)
            {
                if (!(actionEntities[i] is JObject entry))
                    continue;

                string cls = entry.Value<string>("class");
                if (string.IsNullOrEmpty(cls))
                    continue;

                if (cls == Sango.Core.Action.PersonPassiveRule.ClassAddAttribute
                    || cls == Sango.Core.Action.PersonPassiveRule.ClassAddExpFactor
                    || cls == Sango.Core.Action.PersonPassiveRule.ClassAddModifier)
                    hasPersonPassive = true;
                else if (cls == Sango.Core.Action.PersonPassiveRule.ClassMonthlyEffect)
                    hasMonthlyEffect = true;

                if (hasPersonPassive && hasMonthlyEffect)
                    return;
            }
        }

        // ==================== 生效判定工具 ====================

        /// <summary>混合组最大嵌套深度（防止配置成环导致递归爆栈）</summary>
        public const int MaxMixedDepth = 8;

        /// <summary>把 kind 转成位掩码（各检测点用它描述"本环境收哪些 kind"）。</summary>
        /// <param name="kind">生效场景</param>
        /// <returns>位掩码</returns>
        public static int KindMask(FeatureKindType kind)
        {
            return 1 << (int)kind;
        }

        /// <summary>
        /// 把"一个特技"按 kindMask 展开成实际生效的特技集合。
        /// 混合组递归展开子特技；非混合组按 kind 是否命中掩码过滤。
        /// </summary>
        /// <param name="feature">待展开的特技</param>
        /// <param name="kindMask">本环境接收的 kind 位掩码</param>
        /// <param name="result">输出列表（调用方负责清空与复用）</param>
        /// <param name="depth">当前递归深度</param>
        public static void CollectEffective(Feature feature, int kindMask, List<Feature> result, int depth)
        {
            if (feature == null || result == null)
                return;

            if (depth > MaxMixedDepth)
            {
                Sango.Log.Warning($"*[特技] 混合组嵌套超过 {MaxMixedDepth} 层，可能存在循环配置：{feature.Name}");
                return;
            }

            // 混合组：自身不产生效果，按子特技各自 kind 递归判定
            if (feature.kind == (int)FeatureKindType.Mixed)
            {
                if (feature.childList == null) return;
                for (int i = 0; i < feature.childList.Count; i++)
                {
                    CollectEffective(feature.childList[i], kindMask, result, depth + 1);
                }
                return;
            }

            if (feature.kind >= 0 && feature.kind < 32 && (kindMask & (1 << feature.kind)) != 0)
                result.Add(feature);
        }

        /// <summary>
        /// <see cref="CollectEffective(Feature, int, List{Feature}, int)"/> 的便捷重载（深度从 0 起）。
        /// </summary>
        /// <param name="feature">待展开的特技</param>
        /// <param name="kindMask">本环境接收的 kind 位掩码</param>
        /// <param name="result">输出列表</param>
        public static void CollectEffective(Feature feature, int kindMask, List<Feature> result)
        {
            CollectEffective(feature, kindMask, result, 0);
        }

        /// <summary>
        /// 特技（含混合组的子特技）里是否存在指定 Id。
        ///
        /// 【为什么要展开混合组】"强运"这类特技的效果写在代码里（<c>HasFeature(33)</c> 判定免俘 / 免死），
        /// 没有 actionEntities。若它被包在混合组里，只按顶层 Id 查会永远查不到，
        /// 表现为"混合组装配了、效果却不生效"。
        /// </summary>
        /// <param name="feature">待查特技（可为混合组）</param>
        /// <param name="id">目标特技 Id</param>
        /// <param name="depth">当前递归深度</param>
        /// <returns>存在返回 true</returns>
        public static bool ContainsId(Feature feature, int id, int depth)
        {
            if (feature == null || depth > MaxMixedDepth)
                return false;

            if (feature.Id == id)
                return true;

            if (feature.kind == (int)FeatureKindType.Mixed && feature.childList != null)
            {
                for (int i = 0; i < feature.childList.Count; i++)
                {
                    if (ContainsId(feature.childList[i], id, depth + 1))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 特技（含混合组的子特技）名称里是否包含指定关键词（不区分大小写）。
        ///
        /// 【为什么按名字而不是先把关键词翻译成 Id 集合】搜索框里玩家输入的是
        /// "神算""飞将"这类文字。若先遍历特技表求出 Id 集合、再逐名武将比对，
        /// 就是"特技表 × 武将数"的交叉扫描；直接看每名武将自己的特技列表
        ///（人均几条）即可，量级只与武将数同阶。
        ///
        /// 【混合组必须展开】与 <see cref="ContainsId"/> 同因：混合组自身没有效果，
        /// 玩家记得的往往是子特技名，只比顶层 Name 会漏。
        /// </summary>
        /// <param name="feature">待查特技（可为混合组）</param>
        /// <param name="keyword">关键词（调用方已去首尾空白，非空）</param>
        /// <param name="depth">当前递归深度</param>
        /// <returns>命中返回 true</returns>
        public static bool ContainsName(Feature feature, string keyword, int depth)
        {
            if (feature == null || string.IsNullOrEmpty(keyword) || depth > MaxMixedDepth)
                return false;

            string name = feature.Name;
            if (!string.IsNullOrEmpty(name)
                && name.IndexOf(keyword, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            if (feature.kind == (int)FeatureKindType.Mixed && feature.childList != null)
            {
                for (int i = 0; i < feature.childList.Count; i++)
                {
                    if (ContainsName(feature.childList[i], keyword, depth + 1))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 特技列表里是否有名称包含关键词的条目（含混合组子特技）。
        /// </summary>
        /// <param name="list">待查列表；无特技的武将该字段就是 null，属合法输入</param>
        /// <param name="keyword">关键词（非空）</param>
        /// <returns>命中返回 true</returns>
        public static bool ContainsName(SangoObjectList<Feature> list, string keyword)
        {
            if (list == null || string.IsNullOrEmpty(keyword))
                return false;

            for (int i = 0; i < list.Count; i++)
            {
                if (ContainsName(list[i], keyword, 0))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 列表里是否已有指定 Id 的特技。
        /// **按 Id 判重，不按引用** —— 装备附加并入的是副本，引用比较会判成两个不同的特技。
        /// </summary>
        /// <param name="list">待查列表</param>
        /// <param name="id">特技 Id</param>
        /// <returns>已存在返回 true</returns>
        public static bool ContainsById(List<Feature> list, int id)
        {
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                Feature feature = list[i];
                if (feature != null && feature.Id == id)
                    return true;
            }
            return false;
        }

    }

    /// <summary>
    /// 特技培育的规则判定与打分（对齐 Open311 force_learn_skill）。
    ///
    /// 两个阶段：
    /// ① <see cref="IsPreferredAbility"/>：先从"已研究且仍可学"的特技里选**一条**；
    /// ② <see cref="TryCalcScore"/>：再对这条特技给全势力武将打分取最高。
    /// 所有公式与前置条件都从 <see cref="Feature"/> 的 learnXxx 字段读取，本类不含特技 Id 判断。
    /// <para>
    /// 【只服务势力 AI 挑人】这些前置（驻在地 / 据点兵力 / 前线 / 都市设施 / 适性 B 档）
    /// 的出处全是 s11_game_ai_force_cmd_learn.cpp（:189-386 的 switch 分支 + :392-427 的
    /// get_learnable_person_list）。原版玩家侧链路
    /// can_learn_skill_command（s11_sys_person_order_kunshu.cpp:1913-1974）
    /// → PersonOrderManager::get_learnable_person_list（同文件 :1583-1602）
    /// → System::can_learn（s11_sys_scen_ability.cpp:60-64）
    /// 对特技只判"未拥有该特技"，**一条前置都没有**。
    /// 所以玩家侧不要调用本类，走 <see cref="AbilityStudySystem.GetLearnableAbilitiesFor"/> 的玩家分支。
    /// </para>
    /// </summary>
    public static class FeatureLearnRule
    {
        /// <summary>
        /// 武将能力上限 —— 对齐 Open311 `Game::get_max_person_stat()`。
        /// 用于"反向打分"公式 <c>MaxPersonStat * 5 - 五维之和</c>。
        /// </summary>
        public const int MaxPersonStat = 100;

        /// <summary>
        /// 兵种适性 B 档 —— 对齐 Open311 `Tekisei_B = 1`（s11_enum_scen.h:559-566：
        /// C=0 / B=1 / A=2 / S=3）。本项目 <see cref="PersonAbilityValue.value"/> 与之同序。
        /// </summary>
        public const int AptitudeB = 1;

        // ==================== 阶段一：选哪一条特技 ====================

        /// <summary>
        /// 候选特技是否比当前最优更优（对齐原版 force_learn_skill 的 comp 比较器，:162-172）。
        ///
        /// 三级比较键（**顺序不可颠倒**）：
        /// ① 势力内还没人拥有该特技的优先；② 剩余学习名额多者优先；③ 仍相同则 50% 掷骰。
        /// </summary>
        /// <param name="candidate">候选特技能力</param>
        /// <param name="current">当前最优（可为 null）</param>
        /// <param name="force">势力</param>
        /// <param name="ownedSkillIds">本势力已有人拥有的特技 Feature Id 集合</param>
        /// <returns>候选更优返回 true</returns>
        public static bool IsPreferredAbility(Ability candidate, Ability current, Force force, HashSet<int> ownedSkillIds)
        {
            if (candidate == null)
                return false;
            if (current == null)
                return true;
            if (force == null)
                return false;

            bool candidateOwned = ownedSkillIds != null && ownedSkillIds.Contains(candidate.skillId);
            bool currentOwned = ownedSkillIds != null && ownedSkillIds.Contains(current.skillId);
            if (candidateOwned != currentOwned)
                return !candidateOwned;                 // 还没人有 → 优先

            int candidateRemain = candidate.LearningLimitCount - force.GetAbilityLearnCount(candidate.Id);
            int currentRemain = current.LearningLimitCount - force.GetAbilityLearnCount(current.Id);
            if (candidateRemain != currentRemain)
                return candidateRemain > currentRemain;  // 剩余名额多 → 优先

            return GameRandom.Chance(50);
        }

        /// <summary>
        /// 收集"本势力已有武将拥有的特技 Id"（对齐原版 `skill_set`，:151-160）。
        ///
        /// 原版每名武将只有一个 `skill_id_`；本项目 `FeatureList` 可以有多个，
        /// 因此这里按 **生效范围**（前 <see cref="Person.ActiveFeatureCount"/> 个）收取：
        /// 超出剧本 maxActiveFeatureCount 的特技处于休眠状态，不算"本势力已拥有"。
        /// </summary>
        /// <param name="force">势力</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>特技 Id 集合</returns>
        public static HashSet<int> CollectOwnedSkillIds(Force force, Scenario scenario)
        {
            HashSet<int> set = new HashSet<int>();
            if (force == null || scenario == null || scenario.personSet == null)
                return set;

            for (int i = 0; i < scenario.personSet.Count; i++)
            {
                Person person = scenario.personSet[i];
                if (person == null || !person.IsAlive || person.BelongForce != force)
                    continue;
                if (person.FeatureList == null)
                    continue;
                // 只统计**生效的自带**特技：
                //   · 超出剧本 maxActiveFeatureCount 的不算本势力已拥有；
                //   · 装备 / 官职附加的特技在 Person.extra_feature_list 里，不参与本循环 ——
                //     它们随装备变动，统计进来会让 AI 误判"这个特技已经有了"
                for (int f = 0; f < person.ActiveFeatureCount; f++)
                {
                    Feature feature = person.FeatureList[f];
                    if (feature != null)
                        set.Add(feature.Id);
                }
            }
            return set;
        }

        // ==================== 阶段二：给指定特技选人 ====================

        /// <summary>
        /// 计算某武将培育某特技的分数，并判定全部前置条件。
        ///
        /// 对齐出处：s11_game_ai_force_cmd_learn.cpp:189-386 的 switch 分支 ——
        /// 原版每个 case 都是"先 continue 掉不合格的，再给 score 赋值"，
        /// 这里统一收敛成"前置不满足返回 false，否则输出 score"。
        /// </summary>
        /// <param name="person">候选武将</param>
        /// <param name="feature">目标特技</param>
        /// <param name="city">武将所在据点</param>
        /// <param name="score">输出：得分（越大越优先）</param>
        /// <returns>满足全部前置返回 true</returns>
        public static bool TryCalcScore(Person person, Feature feature, City city, out int score)
        {
            score = 0;
            if (person == null || feature == null || city == null)
                return false;

            // ⓪ 剧本特技上限 —— 已满的武将不再作为学习候选。
            // 与 AbilityStudySystem.ApplySkill 同口径，避免 AI 选中他之后才失败、白耗一次培育。
            if (person.IsFeatureFull)
                return false;

            bool atCity = city.IsCity();

            // ① 驻在地 —— 原版 `service->get_city_id()` 判据（>=0 都市 / <0 关港阵）
            switch ((FeatureLearnPlaceKind)feature.learnPlaceKind)
            {
                case FeatureLearnPlaceKind.City:
                    if (!atCity) return false;
                    break;
                case FeatureLearnPlaceKind.GatePort:
                    if (atCity) return false;
                    break;
            }

            // ② 据点兵力下限 —— 原版屯田 `building->get_troops() >= 10000`
            if (feature.learnMinTroops > 0 && city.troops < feature.learnMinTroops)
                return false;

            // ③ 前线 —— 原版 AI 挑人段 `kyoten_[index].state == KyotenState_Front`
            //     （s11_game_ai_force_cmd_learn.cpp:276-359）。
            //     本类已只服务势力 AI；玩家侧走 AbilityStudySystem 的玩家分支，不经过这里。
            if (feature.learnRequireFront && !IsFrontCity(city))
                return false;

            // ④ 都市设施 —— 原版 `ai_table_get_gov_facility_count` + FacilityId_* 判定
            if (feature.learnFacilityKind != (int)FeatureLearnFacilityKind.None
                && !HasFacility(city, feature.learnFacilityKind))
                return false;

            switch ((FeatureLearnScoreKind)feature.learnScoreKind)
            {
                case FeatureLearnScoreKind.Intelligence:
                    score = person.Intelligence;
                    return true;

                case FeatureLearnScoreKind.Politics:
                    score = person.Politics;
                    return true;

                case FeatureLearnScoreKind.Charisma:
                    score = person.Glamour;
                    return true;

                case FeatureLearnScoreKind.IntelligencePlusPolitics:   // 论客
                    score = person.Intelligence + person.Politics;
                    return true;

                case FeatureLearnScoreKind.FourStatSum:                // 指导
                    score = person.Command + person.Strength + person.Intelligence + person.Politics;
                    return true;

                case FeatureLearnScoreKind.ReverseFiveStatSum:         // 搬运 / 眼力 / 米道系 / 屯田
                    score = MaxPersonStat * 5
                        - (person.Command + person.Strength + person.Intelligence
                           + person.Politics + person.Glamour);
                    return true;

                case FeatureLearnScoreKind.AptitudeStrength:           // 各兵种神 / 长驱 / 疾驰 / 射程 / 工神
                case FeatureLearnScoreKind.Default:                    // 原版 default 分支
                default:
                    {
                        int kind = feature.learnAptitudeKind;
                        if (kind == (int)FeatureLearnAptitudeKind.None)
                            kind = (int)FeatureLearnAptitudeKind.MaxAll;
                        int aptitude = GetAptitude(person, kind);
                        // 原版只有"射程 / 工神"与 default 分支不检查 B 档
                        if (feature.learnAptitudeAtLeastB && aptitude < AptitudeB)
                            return false;
                        score = aptitude * person.Strength;
                        return true;
                    }
            }
        }

        /// <summary>
        /// 据点是否处于**前线**（对齐原版 `kyoten_[index].state == KyotenState_Front`）。
        /// 数据来自势力 AI 准备阶段采集的据点态势表。
        /// </summary>
        /// <param name="city">据点</param>
        /// <returns>前线返回 true</returns>
        public static bool IsFrontCity(City city)
        {
            if (city == null)
                return false;
            OutpostInfo info = OutpostRuntime.Find(city.Id);
            return info != null && info.state == OutpostState.Front;
        }

        /// <summary>
        /// 取武将某个口径的兵种适性（对齐原版 <c>person->get_tekisei(Heishu_X)</c>）。
        /// 用的是**当前适性**（含经验提升），对应本项目 <see cref="PersonAbilityValue.value"/>。
        /// </summary>
        /// <param name="person">武将</param>
        /// <param name="kind">适性口径（<see cref="FeatureLearnAptitudeKind"/>）</param>
        /// <returns>适性等级下标（C=0 / B=1 / A=2 / S=3）</returns>
        public static int GetAptitude(Person person, int kind)
        {
            if (person == null)
                return 0;

            switch ((FeatureLearnAptitudeKind)kind)
            {
                case FeatureLearnAptitudeKind.Spear: return person.SpearLv;
                case FeatureLearnAptitudeKind.Halberd: return person.HalberdLv;
                case FeatureLearnAptitudeKind.Bow: return person.CrossbowLv;
                case FeatureLearnAptitudeKind.Cavalry: return person.RideLv;
                case FeatureLearnAptitudeKind.Siege: return person.MachineLv;
                case FeatureLearnAptitudeKind.Navy: return person.WaterLv;

                case FeatureLearnAptitudeKind.MaxSpearHalberd:
                    return System.Math.Max(person.SpearLv, person.HalberdLv);

                case FeatureLearnAptitudeKind.MaxSpearHalberdCavalry:
                    return System.Math.Max(person.SpearLv,
                        System.Math.Max(person.HalberdLv, person.RideLv));

                case FeatureLearnAptitudeKind.MaxAll:
                    {
                        int value = person.SpearLv;
                        value = System.Math.Max(value, person.HalberdLv);
                        value = System.Math.Max(value, person.CrossbowLv);
                        value = System.Math.Max(value, person.RideLv);
                        value = System.Math.Max(value, person.MachineLv);
                        value = System.Math.Max(value, person.WaterLv);
                        return value;
                    }

                default:
                    return 0;
            }
        }

        /// <summary>
        /// 都市里是否有指定种类的设施（对齐原版 `ai_table_get_gov_facility_count`）。
        /// </summary>
        /// <param name="city">都市</param>
        /// <param name="kind">设施种类（<see cref="FeatureLearnFacilityKind"/>）</param>
        /// <returns>存在返回 true</returns>
        public static bool HasFacility(City city, int kind)
        {
            if (city == null || city.allBuildings == null)
                return false;

            for (int i = 0; i < city.allBuildings.Count; i++)
            {
                Building building = city.allBuildings[i];
                // 未完工的设施不算 —— 原版 ai_table_get_gov_facility_count 统计的是已建成设施
                if (building == null || !building.IsAlive || building.BuildingType == null)
                    continue;
                if (!building.isComplate)
                    continue;
                if (MatchesFacility(building.BuildingType.kind, kind))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 单条建筑是否属于某个设施大类。
        /// 原版是三级设施 Id（Market / MarketLv2 / MarketLv3 …），本项目按 BuildingKindType 归并。
        /// </summary>
        /// <param name="buildingKind">建筑的 BuildingType.kind</param>
        /// <param name="kind">设施种类</param>
        /// <returns>属于返回 true</returns>
        static bool MatchesFacility(int buildingKind, int kind)
        {
            switch ((FeatureLearnFacilityKind)kind)
            {
                case FeatureLearnFacilityKind.Market:
                    return buildingKind == (int)BuildingKindType.Market
                        || buildingKind == (int)BuildingKindType.BigMarket
                        || buildingKind == (int)BuildingKindType.FishMarket;

                case FeatureLearnFacilityKind.Smith:
                    return buildingKind == (int)BuildingKindType.BlacksmithShop;

                case FeatureLearnFacilityKind.Stable:
                    return buildingKind == (int)BuildingKindType.Stable;

                case FeatureLearnFacilityKind.Workshop:
                    return buildingKind == (int)BuildingKindType.MechineFactory;

                case FeatureLearnFacilityKind.Shipyard:
                    return buildingKind == (int)BuildingKindType.BoatFactory;

                default:
                    return false;
            }
        }
    }
}
