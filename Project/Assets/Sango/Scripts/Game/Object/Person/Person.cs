using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Sango.Render;
using Sango.Core.Action;
using System;
using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>
    /// 逃出方式枚举
    /// </summary>
    public enum EscapeType
    {
        /// <summary>
        /// 无
        /// </summary>
        None,
        /// <summary>
        /// 逃跑
        /// </summary>
        Escape,
        /// <summary>
        /// 被释放
        /// </summary>
        Released,
        /// <summary>
        /// 部队灭亡
        /// </summary>
        TroopDestroyed
    }

    /// <summary>
    /// 武将死因（<see cref="Person.Dead(string)"/> 的参数取值）。
    ///
    /// 【用途】只决定死亡播报的文案（阵亡 / 病逝 / 自刎 / 遇刺），**不参与任何结算**：
    /// 战死与病逝对寿命、俘虏、君主继承的处理完全一致，真正的差异由调用方
    /// （<see cref="Person.DeadInBattle"/> / 处决流程 / 剧本事件）自己负责。
    ///
    /// 【为什么用字符串常量而不是枚举】剧本事件（<c>PersonDieEffect</c>）的 Cause
    /// 本来就是字符串配置，直接沿用同一套取值可以避免"JSON 字符串 ←→ 枚举"的双向映射；
    /// 同时不把 <c>Sango.Core.Duel.DeathType</c>（单挑系统的落盘枚举）拖进 GameEvent 的公共签名。
    /// </summary>
    public static class PersonDeathCause
    {
        /// <summary>自然死亡：寿终 / 病逝（默认值）</summary>
        public const string Natural = "Natural";

        /// <summary>阵亡：战死沙场（含单挑落败身死）</summary>
        public const string Battle = "Battle";

        /// <summary>处决：被擒后斩首或赐死（播报由 OnPersonExecute 负责，死亡事件不重复播）</summary>
        public const string Execute = "Execute";

        /// <summary>自刎：殉国 / 尽忠</summary>
        public const string Suicide = "Suicide";

        /// <summary>遇刺身亡</summary>
        public const string Assassinate = "Assassinate";
    }

    [JsonObject(MemberSerialization.OptIn)]
    public class Person : SangoObjectExtensionData
    {
        public override SangoObjectType ObjectType { get { return SangoObjectType.Person; } }

        public string ColorName => $"<color=#7CCADB>{Name}</color>";

        /// <summary>
        /// 所属势力
        /// </summary>
        [JsonProperty("BelongForce")]
        public int BelongForceId;
        /// <summary>
        /// 所属势力（派生：读所属军团势力，对齐原版 Person::get_force_id() = district_->force_）。
        /// 运行期不存储；BelongForceId 仅作存档冗余，权威在 BelongCorps。
        /// </summary>
        public Force BelongForce => BelongCorps?.BelongForce;

        public bool IsPlayer => BelongForce?.IsPlayer ?? false;
        /// <summary>
        /// 是否为玩家控制的
        /// </summary>
        public virtual bool IsPlayerControl => BelongCorps?.IsPlayerControl ?? false;
        /// <summary>
        /// 获取是否为当前的玩家势力
        /// </summary>
        public bool IsCurPlayer => BelongForce?.IsCurPlayer ?? false;

        /// <summary>
        /// 所属军团
        /// </summary>
        [JsonProperty("BelongCorps")]
        public int BelongCorpsId;

        public Corps BelongCorps { get; set; }

        /// <summary>
        /// 所属城池
        /// </summary>
        [JsonProperty("BelongCity")]
        public int BelongCityId;

        public City BelongCity { get; set; }

        /// <summary>
        /// 所在城池
        /// </summary>
        [JsonProperty("CurrentCity")]
        public int CurrentCityId;

        public City CurrentCity { get; set; }

        /// <summary>
        /// 所属部队
        /// </summary>
        [JsonProperty("BelongTroop")]
        public int BelongTroopId;

        public Troop mBelongTroop { get; set; }

        /// <summary>
        /// 姓
        /// </summary>
        public int familyNameID;
        [JsonProperty] public string familyName;

        /// <summary>
        /// 名
        /// </summary>
        public int giveNameID;
        [JsonProperty] public string giveName;

        /// <summary>
        /// 字
        /// </summary>
        public int nickNameID;
        [JsonProperty] public string nickName;

        /// <summary>
        /// 身平
        /// </summary>
        [JsonProperty] public string description;

        /// <summary>
        /// 头像id
        /// </summary>
        [JsonProperty] public int headIconID;

        // 原版模型配置可由剧本或自建武将覆盖。旧存档缺省时按 Id 查武将库。
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public San11Model san11Model;

        /// <summary>
        /// 立绘id(弃用)
        /// </summary>
        [JsonProperty] public string imageID;

        /// <summary>
        /// 立绘id
        /// </summary>
        [JsonProperty] public string image;

        /// <summary>
        /// 立绘id
        /// </summary>
        [JsonProperty] public string image_old;

        /// <summary>
        /// 性别 0男,1女
        /// </summary>
        [JsonProperty] public int sex;

        /// <summary>
        /// 登场年份
        /// </summary>
        [JsonProperty] public int appearance;

        /// <summary>
        /// 出生地
        /// </summary>
        [JsonProperty] public int birthplace;

        /// <summary>
        /// 语气
        /// </summary>
        [JsonProperty] public int tone;

        /// <summary>
        /// 声音
        /// </summary>
        [JsonProperty] public int voice;

        /// <summary>
        /// 是否被发现
        /// </summary>
        public bool beFinded => !Invisible;

        /// <summary>
        /// 出生年
        /// </summary>
        [JsonProperty] public int yearBorn;

        /// <summary>
        /// 死亡年
        /// </summary>
        [JsonProperty] public int yearDead;

        /// <summary>
        /// 相性上限（闭区间 <c>0 ~ MaxCompatibility</c>）。
        /// 对齐 Open311 <c>MaxAishou = 149</c>（s11_scen_obj_person.h / s11_scen_obj_person.cpp:395-403），
        /// 相性是首尾相接的环，<see cref="CompatibilityDistance"/> 依赖该值折算环形距离。
        /// </summary>
        public const int MaxCompatibility = 149;

        /// <summary>
        /// 相性（取值 0~<see cref="MaxCompatibility"/>）
        /// </summary>
        [JsonProperty] public int compatibility;

        /// <summary>
        /// 身分
        /// </summary>
        [JsonProperty]
#if SANGO_DEBUG

        public int state
        {
            get { return _state; }
            set
            {
                _state = value;
                //Sango.Log.Info($"{Name}改变状态=> {PersonSortFunction.SortByState.GetValueStr(this)}");
            }
        }
        private int _state;
#else
        public int state;
#endif

        /// <summary>
        /// 性格 Id（存档用索引，**业务代码不要读它做判定**）。
        ///
        /// 【约定】性格的一切行为都通过 <see cref="mPersonality"/> 的内嵌属性判断
        /// （倾向加成 / 执念城市 / 喜爱宝物 …），本字段只用于序列化与数据表定位。
        /// 需要"性格类型编号"时一律走 <see cref="PersonalityKind"/>。
        ///
        /// 【为什么是属性而不是字段】写入时立刻重建 <see cref="mPersonality"/>：
        /// 编辑器改性格（UIPersonCreateDetail）、从武将库复制（Person.Clone）、剧本热重载
        /// 这些路径都只写 Id，若不同步对象，性格效果会停留在旧值或变成 null 而静默失效。
        /// </summary>
        [JsonProperty("personality")]
        public int PersonalityId
        {
            get { return mPersonalityId; }
            set
            {
                mPersonalityId = value;
                RefreshPersonality();
            }
        }

        int mPersonalityId;

        /// <summary>
        /// 按当前 <see cref="PersonalityId"/> 重建 <see cref="mPersonality"/>。
        /// 场景/数据表尚未就绪时直接跳过 —— <see cref="Init"/> 里还会再刷一次兜底。
        /// </summary>
        void RefreshPersonality()
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.CommonData == null || scenario.CommonData.Personalities == null)
                return;
            mPersonality = scenario.Id2Object(scenario.CommonData.Personalities, mPersonalityId);
        }

        /// <summary>
        /// 性格数据对象（性格判定的唯一入口）。
        /// </summary>
        public Personality mPersonality;

        /// <summary>
        /// 性格类型编号（1 胆小 / 2 冷静 / 3 刚胆 / 4 莽撞，新增性格顺延）。
        ///
        /// 用途仅限"需要把性格映射到其它子系统的枚举"这一种场景（单挑 / 舌战的 AI 性格），
        /// 其余任何决策都应读 <see cref="mPersonality"/> 上的具名字段。
        /// 无性格数据时返回 0。
        /// </summary>
        public int PersonalityKind
        {
            get { return mPersonality != null ? mPersonality.kind : 0; }
        }

        /// <summary>
        /// 性格编号（0 胆小 / 1 冷静 / 2 刚胆 / 3 莽撞），对应原版 <c>Person::seikaku_</c>
        /// （s11_scen.h:1763，枚举 s11_enum_scen.h:387-402）。
        ///
        /// 【取值优先级】① 性格表里显式配置的 <see cref="Personality.seikaku"/>（&gt;= 0 时直接采用）；
        /// ② 未配置(-1) 时按 <see cref="Personality.kind"/> 折算（kind 1~4 → seikaku 0~3，两者同序）；
        /// ③ 无性格数据时取原版默认值冷静(1)（对应 kyoten_attack:38 的 <c>Seikaku_Reisei</c>）。
        ///
        /// 【谁在用】据点进攻 AI：留守人数/兵力下限、所需兵力系数、跨区进攻概率
        /// （s11_game_ai_kyoten_cmd_mil_attack.cpp:38-70、:136）。
        /// </summary>
        public int Seikaku
        {
            get
            {
                if (mPersonality == null)
                    return 1;
                if (mPersonality.seikaku >= 0)
                    return mPersonality.seikaku;
                int kind = mPersonality.kind;
                return kind >= 1 && kind <= 4 ? kind - 1 : 1;
            }
        }

        /// <summary>
        /// 野心（0~4，越大越不甘居于人下）。
        ///
        /// 【数据来源】剧本 `Scenario.json` 里每条武将本来就带 `"ambition": N` 字段
        /// （例如"阿会喃": 1、"毌丘俭": 4），但 Person 类此前没有对应成员，
        /// 反序列化时被 Newtonsoft **直接丢弃**。补上之后，
        /// 外交 AI 的 `get_aishou_first_chance`（`4 + 义理 - 野心`）才能成立。
        /// </summary>
        [JsonProperty("ambition")]
        public int ambition;

        /// <summary>
        /// 血缘世代（原版 `generation_`）：0 = 家主/始祖，越大越晚辈。
        /// 剧本 `Scenario.json` 里本来就带 `"generation": N`，此前无对应成员被丢弃。
        /// </summary>
        [JsonProperty("generation")]
        public int generation;

        /// <summary>
        /// 战略倾向（原版 `strategic_tendency_`）：0~4，决定势力/军团的扩张取向。
        /// </summary>
        [JsonProperty("strategic_tendency")]
        public int strategic_tendency;

        /// <summary>
        /// 晋升意向（原版 `promotion_`）：影响武将主动求官/升迁的意愿。
        /// </summary>
        [JsonProperty("promotion")]
        public int promotion;

        /// <summary>
        /// 义理
        /// </summary>
        [JsonProperty("argumentation")]
        public int ArgumentationId;

        public Argumentation mArgumentation;

        /// <summary>
        /// 官职（存档里只存 OfficialId 这个数值，加载时由 ResolveReferenceObjects 解析成对象引用）
        /// </summary>
        [JsonProperty("Official")]
        public int OfficialId;

        Official mOfficial;

        /// <summary>
        /// 官职对象（不参与序列化，见 OfficialId）。
        ///
        /// 【为什么 setter 要重建动作】官职可以附带特技（<see cref="Official.addFeatures"/>），
        /// 任免后必须重新执行 <see cref="InitPersonActions"/> 把附加特技 / 属性动作同步到新官职上，
        /// 否则会出现"升官了但特技没生效""罢官了效果还在"。
        /// 官职变动频率很低（一次任免一个人），重建成本可以接受。
        /// </summary>
        public Official Official
        {
            get { return mOfficial; }
            set
            {
                if (mOfficial == value)
                    return;

                mOfficial = value;
                InitPersonActions();
            }
        }

        public bool CanUpgradeOfficial
        {
            get
            {
                if (Official == null)
                    return false;
                return Official.meritNeeds > 0 && merit >= Official.meritNeeds;
            }
        }

        /// <summary>
        /// 忠诚
        /// </summary>
        [JsonProperty] public int loyalty;

        /// <summary>
        /// 本回合是否已被褒奖过。
        ///
        /// 对齐出处：Open311 `PersonStatus_BonusDone`（`s11_scen_obj_person.cpp:1231-1239`
        /// 的 `is_bonus_done` / `set_bonus_done`）。
        /// 语义：褒赏时置 true，`can_bonus` 里据此拒绝同一人本回合再次被褒奖；
        /// 每回合开始由 `reset_command_flags()` 统一清零（`s11_game_week.cpp:171`），
        /// 换势力时也会清零（`s11_sys_scen_person.cpp:751`）。
        /// </summary>
        [JsonProperty] public bool bonusDone;

        /// <summary>本回合是否已被褒奖过</summary>
        public bool IsBonusDone => bonusDone;

        /// <summary>设置"本回合已褒奖"标记</summary>
        /// <param name="value">true = 已褒奖</param>
        public void SetBonusDone(bool value)
        {
            bonusDone = value;
        }

        /// <summary>
        /// 本武将已学会的能力条目 Id 集合（**仅记账 / 展示**）。
        ///
        /// 【不是可学判据】原版 <c>System::can_learn</c>（s11_sys_scen_ability.cpp:37-67）
        /// 对基础能力只判"属性经验达上限 / pure &gt;= maxStat"，对特技只判 <c>has_skill</c>，
        /// **没有** person 级"已学过这条 ability"的门槛 —— 同一人可以对同一条能力反复培育，
        /// 直到数值或培育经验触及上限。故本项目保留本集合只作记账，判定侧不再读它。
        /// 与 <see cref="Force.learnedAbilityIds"/>（势力已研究）是两层：
        /// 势力研究解锁 → 武将逐个学习。
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(HashSetIntJsonConverter))]
        public HashSet<int> learnedAbilityIds = new HashSet<int>();

        /// <summary>
        /// 是否已学过某条能力。
        /// </summary>
        /// <param name="abilityId">能力 Id</param>
        /// <returns>已学返回 true</returns>
        public bool HasLearnedAbility(int abilityId)
        {
            return learnedAbilityIds != null && learnedAbilityIds.Contains(abilityId);
        }

        /// <summary>
        /// 标记"已学会某条能力"。
        /// </summary>
        /// <param name="abilityId">能力 Id</param>
        public void MarkAbilityLearned(int abilityId)
        {
            if (learnedAbilityIds == null)
                learnedAbilityIds = new HashSet<int>();
            learnedAbilityIds.Add(abilityId);
        }

        /// <summary>
        /// 俘虏关押月数（0~100）。
        ///
        /// 对齐出处：Open311 `s11_scen.h:1786` 的 <c>prison_timer_</c> 与
        /// `s11_game_month.cpp:140-149` 的 <c>update_person_monthly_timer</c>
        /// （每月对所有俘虏 +1，上限取 `max_person_prison_timer_` = 100）。
        /// 入狱时置 0，释放 / 登用后清零。
        /// 消费者：势力 AI 的流放俘虏（原版 force_banish 用它判断"关得够久了"）。
        /// </summary>
        [JsonProperty] public int prisonTimer;

        /// <summary>俘虏关押月数上限 —— 对齐 Open311 max_person_prison_timer_</summary>
        public const int MaxPrisonTimer = 100;

        /// <summary>
        /// 武将种类（对应 Open311 的 person_type_t type_）。
        ///
        /// 与 <see cref="state"/> 正交：state 是"当前身份/生存状态"（会变），
        /// 本字段是"数据来源分类"（运行期不变）。默认 -1 = 未分类，
        /// 老存档读入后就是 -1，不会误判成历史武将。
        /// </summary>
        [JsonProperty] public int type = (int)PersonType.None;

        /// <summary>
        /// 异族类型（0 = 非异族；1~4 = 羌 / 山越 / 乌丸 / 南蛮，取值见 <see cref="BarbarianConfig.Tribe"/>）。
        ///
        /// 【固化时机】剧本加载 / 读档 / 编辑器加载都会走 <see cref="OnScenarioPrepare"/>，
        /// 在那里由 <see cref="FixupBarbarianTribe"/> 按「Id + 名字」双重校验写入一次。
        /// 之后运行期只读本字段（O(1)），不再每次都遍历配置表做字符串比较。
        ///
        /// 【随存档保存】字段参与序列化，所以老存档读入后也会在第一次加载时补写，
        /// 后续进游戏不再重复查表。
        ///
        /// 【不覆盖已有值】固化只在字段为 0 时写入：编辑器 / Mod 手工把某人标成异族
        /// （或把某人清成非异族）后，后续加载不会把它改回去。
        /// </summary>
        [JsonProperty] public int barbarianTribe = 0;

        /// <summary>
        /// 是否已被判定寿终（对应 Open311 的 PersonStatus_EstimatedDeath）。
        ///
        /// 原版寿终是两段式：先按月抽样"标记"，下一次结算才真正死亡。
        /// 这样做的目的是让死亡分批发生（不会同一个月里所有人一起没），
        /// 也给玩家留出一回合的缓冲去应对（任命新太守、调整军队）。
        /// </summary>
        [JsonProperty] public bool estimatedDeath;

        /// <summary>
        /// 死亡类型（对应 Open311 的 DeathType_Natural / DeathType_NonNatural）。
        ///
        /// 影响寿终概率：非自然死亡（战死、处决未遂等）的武将寿命按能力值再扣，
        /// 且抽样系数从 4 降到 1 ——  equivalente 于"重伤在身、更容易早逝"。
        /// </summary>
        [JsonProperty] public int deathType = (int)PersonDeathType.Natural;

        /// <summary>
        /// 禁止仕官的势力君主 Id（对应 Open311 的 banned_kunshu_id）。
        ///
        /// 语义：换势力 / 被俘后的一段时间内，不能重新投效这个君主。
        /// -1 表示无限制。老存档没有该字段，反序列化后为 0（= 无限制），
        /// 但为了与"Id 从 1 开始"的约定一致，判断时统一用 <see cref="BanTimer"/> > 0。
        /// </summary>
        [JsonProperty] public int BannedKunshuId = -1;

        /// <summary>
        /// 禁止仕官剩余回合数（对应 Open311 的 ban_timer，单位为月）。
        /// 本项目一个月 = 一个回合，故 6 即半年。
        /// </summary>
        [JsonProperty] public int BanTimer;

        /// <summary>
        /// 最近一次被流言命中并动摇忠诚的回合（Scenario.TurnCount）。小于等于 0 表示近期未受流言影响。
        /// 供 CityAI 的褒奖响应识别"被 AI 互喷打低"的武将（见 ScenarioVariables.cityStrategyRumorVictimRewardTurns）。
        /// </summary>
        [JsonProperty] public int lastRumorTurn;

        /// <summary>
        /// 功绩
        /// </summary>
        [JsonProperty] public int merit;

        /// <summary>
        /// 体力
        /// </summary>
        [JsonProperty] public int stamina;

        /// <summary>
        /// 经验
        /// </summary>
        [JsonProperty] public int Exp { get; private set; }

        /// <summary>
        /// 等级（存档里只存 LevelId 这个数值，加载时由 ResolveReferenceObjects 解析成对象引用）
        /// </summary>
        [JsonProperty("Level")]
        public int LevelId;

        /// <summary>
        /// 等级对象（不参与序列化，见 LevelId）
        /// </summary>
        public PersonLevel Level { get; set; }

        /// <summary>
        /// 统御
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(PersonAttributeValueConverter))]
        public PersonAttributeValue command = new PersonAttributeValue();

        /// <summary>
        /// 武力
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(PersonAttributeValueConverter))]
        public PersonAttributeValue strength = new PersonAttributeValue();

        /// <summary>
        /// 智力
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(PersonAttributeValueConverter))]
        public PersonAttributeValue intelligence = new PersonAttributeValue();

        /// <summary>
        /// 政治
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(PersonAttributeValueConverter))]
        public PersonAttributeValue politics = new PersonAttributeValue();

        /// <summary>
        /// 魅力
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(PersonAttributeValueConverter))]
        public PersonAttributeValue glamour = new PersonAttributeValue();

        /// <summary>
        /// 血缘
        /// </summary>
        [JsonProperty] public int consanguinity;

        /// <summary>
        /// 伤病等级（0=健康 / 1=轻伤 / 2=中伤 / 3=重伤）。写入时联动所属部队重算能力。
        ///
        /// 【为什么从字段改成属性】
        /// 原版 Person::set_shoubyou（D:\open311\s11\s11_scen_obj_person.cpp:1403-1409）写完
        /// shoubyou_ 后立刻 update_stat()，而 Person::update_stat 末尾会把"本人所在部队"一起重算：
        ///     文件:1559-1561
        ///     Unit* unit = scenario_->get_unit(get_unit_id());
        ///     if (utils::is_alive(unit)) unit->update_stat();
        ///
        /// 本项目 Person.Command / Strength / ... 的 getter 已经过 ApplyInjuryDecay 折算伤病，
        /// 但部队的 Attack / Defence / BuildPower 是"算一次存下来"的值（CalculateAttribute），
        /// 武将伤病变化后不会自动刷新。把写入收口到 setter，任何路径（单挑、疾病事件、
        /// PersonInjury.Injure / TryRecover / Heal、编辑器改值）都会触发一次部队重算，闭环成立。
        /// </summary>
        [JsonProperty]
        public int injury
        {
            get { return mInjury; }
            set
            {
                // 值没变就不做任何事：读档与批量初始化会反复写同一个值，
                // 不判等的话每写一次就重算一次部队属性（CalculateAttribute 内含事件派发，代价不低）。
                if (mInjury == value) return;
                mInjury = value;
                OnInjuryChanged();
            }
        }

        /// <summary>伤病的实际存储值，见 <see cref="injury"/></summary>
        int mInjury;

        /// <summary>
        /// 伤病变化后的联动：重算本人所在部队的能力。
        /// 对应原版 Person::update_stat 末尾的 unit->update_stat()（s11_scen_obj_person.cpp:1559-1561）。
        /// 不在部队里（mBelongTroop 为空）时什么都不做——原版同样是 get_unit_id() 找不到 Unit 就跳过。
        /// </summary>
        void OnInjuryChanged()
        {
            // 防重入：CalculateAttribute 会派发 GameEvent.OnTroopCalculateAttribute，
            // 若某个 Action 的监听里又改了武将伤病，就会绕回这里，用标志截断，避免无限递归。
            if (s_injuryRecalcBusy) return;

            Troop troop = mBelongTroop;
            if (troop == null || !troop.IsAlive) return;
            // 部队还没编成（主将未赋值）时跳过：CalculateAttribute 内部要用 Leader.TroopsLimit，
            // 这种半成品状态由部队自己的 Init 负责首次计算。
            if (troop.Leader == null) return;

            Scenario scenario = Scenario.Cur;
            if (scenario == null) return;

            s_injuryRecalcBusy = true;
            try
            {
                troop.CalculateAttribute(scenario);
            }
            finally
            {
                s_injuryRecalcBusy = false;
            }
        }

        /// <summary>防止"改伤病 → 重算部队 → 监听器又改伤病"造成递归</summary>
        static bool s_injuryRecalcBusy;

        /// <summary>
        /// 汉室态度
        /// </summary>
        [JsonProperty]
        public int kanshitsu;

        /// <summary>
        /// 理想
        /// </summary>
        [JsonProperty]
        public int ideal;

        /// <summary>
        /// 才幹
        /// </summary>
        [JsonProperty]
        public int talent;

        /// <summary>
        /// 父亲
        /// </summary>
        [JsonProperty("Father")]
        public int FatherId;
        public Person Father { get; set; }

        /// <summary>
        /// 母亲
        /// </summary>
        [JsonProperty("Mother")]
        public int MotherId;
        public Person Mother { get; set; }

        /// <summary>
        /// 配偶
        /// </summary>
        [JsonProperty("SpouseList")]
        public int[] SpouseListId;

        public SangoObjectList<Person> SpouseList { get; private set; }

        /// <summary>
        /// 兄弟
        /// </summary>
        [JsonProperty("Brother")]
        public int BrotherId;

        public Person Brother { get; set; }

        /// <summary>
        /// 兄弟
        /// </summary>
        public List<Person> BrotherList;

        /// <summary>
        /// 喜欢武将
        /// </summary>
        [JsonProperty("LikePersonList")]
        public int[] LikePersonListId;

        public SangoObjectList<Person> LikePersonList;

        /// <summary>
        /// 厌恶武将
        /// </summary>
        [JsonProperty("HatePersonList")]
        public int[] HatePersonListId;
        public SangoObjectList<Person> HatePersonList;

        /// <summary>
        /// 儿子们, 由father属性添加至父亲的属性里
        /// </summary>
        public SangoObjectList<Person> sonList = new SangoObjectList<Person>();

        /// <summary>
        /// 矛
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(PersonAbilityValueConverter))]
        public PersonAbilityValue spearLv = new PersonAbilityValue();

        /// <summary>
        /// 戟
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(PersonAbilityValueConverter))]
        public PersonAbilityValue halberdLv = new PersonAbilityValue();

        /// <summary>
        /// 弓弩
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(PersonAbilityValueConverter))]
        public PersonAbilityValue crossbowLv = new PersonAbilityValue();

        /// <summary>
        /// 骑
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(PersonAbilityValueConverter))]
        public PersonAbilityValue rideLv = new PersonAbilityValue();

        /// <summary>
        /// 水军
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(PersonAbilityValueConverter))]
        public PersonAbilityValue waterLv = new PersonAbilityValue();

        /// <summary>
        /// 器械
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(PersonAbilityValueConverter))]
        public PersonAbilityValue machineLv = new PersonAbilityValue();

        /// <summary>
        /// 行动标记
        /// </summary>
        [JsonProperty] public BitCheck32 actionFlag = new BitCheck32();

        /// <summary>
        /// 标记位（能力开关容器，位定义见 <see cref="PersonMarkType"/>）。
        ///
        /// 与 <see cref="actionFlag"/> 的分工：actionFlag 记"本回合做过什么"，本字段记"武将**是不是**
        /// 某种状态"，并且**不参与存档** —— 它是纯运行期缓存，只由 <see cref="InitPersonActions"/>
        /// 初始化（先 <see cref="RefreshMarks"/> 算系统来源，再由特技 / 装备的 PersonSetMark Action 叠加），
        /// 读档后按读回来的装备 / 特技重新装配即可。
        /// 不存档的直接好处：旧存档里残留的位不会被读回来，天然不会出现"卸了装备位还在"。
        /// </summary>
        [JsonIgnore] public BitCheck32 markFlag = new BitCheck32();

        /// <summary>
        /// 武将特性
        /// </summary>
        [JsonProperty("FeatureList")]
        public int[] FeatureListId;

        public SangoObjectList<Feature> FeatureList;

        /// <summary>
        /// 本命 / 先天特技 Id（存档）。
        ///
        /// 【与 FeatureList 的分工】本命是"专属拥有者"的固定能力，
        /// 不占普通槽、不可学习、不可被替换；读档后解析成 destiny_feature_list，
        /// 再由 SyncExtraFeatures 并入 extra_feature_list（全量生效、不占名额）。
        /// </summary>
        [JsonProperty("DestinyFeatureList")]
        public int[] DestinyFeatureListId;

        /// <summary>本命 / 先天特技（运行期解析，不存档）</summary>
        [JsonIgnore] public SangoObjectList<Feature> destiny_feature_list;

        /// <summary>
        /// 额外附加的特技（装备 / 官职 / 事件等外部来源），**不参与存档**。
        ///
        /// 【与 FeatureList 的分工】
        ///   · <see cref="FeatureList"/> 是武将自身拥有的特技（培育 / 剧本初始），占用剧本特技名额
        ///     （maxActiveFeatureCount），存档只写它；
        ///   · 本字段是运行期附加的能力，不占名额、总是生效，读档后由
        ///     <see cref="InitPersonActions"/> → <see cref="SyncExtraFeatures"/> 按当前装备 / 官职重建。
        ///
        /// 【判定入口】所有"是否拥有某特技"的判断统一走 <see cref="HasFeature(int)"/>，
        /// "按场景取生效特技"统一走 <see cref="CollectEffectiveFeatures"/> —— 两者都会合并本字段，
        /// 不要再单独遍历 FeatureList，否则装备特技会漏判。
        /// </summary>
        [JsonIgnore] public SangoObjectList<Feature> extra_feature_list;

        /// <summary>
        /// 特技槽位解锁条件（JSON 配置，可选）。
        ///
        /// 【为什么存 JArray 而不是强类型 List】条件类的构造必须走
        /// <see cref="Condition.Create(string)"/> 工厂，Newtonsoft 无法直接反序列化抽象基类
        /// （参见 TroopType / CityLevelType 里被注释掉的同名字段）。所以这里先原样收下 JSON，
        /// 再在 <see cref="OnScenarioPrepare"/> 里用 <see cref="FeatureUnlockCondition.Init"/> 解析。
        ///
        /// 【格式】每项 <c>{ "slot": 0, "desc": "...", "conditions": { "class": "...", ... } }</c>，
        /// 详细语义见 <see cref="FeatureUnlockCondition"/>。
        /// </summary>
        [JsonProperty("FeatureUnlockConditions")]
        public JArray FeatureUnlockConditionsJson;

        /// <summary>
        /// 解析后的特技槽位解锁条件（运行期视图，不存档 —— 由
        /// <see cref="FeatureUnlockConditionsJson"/> 每次加载时重建）。
        /// null 表示"该武将没有任何个性化配置"，此时全部槽位回落剧本参数。
        /// </summary>
        [JsonIgnore] public List<FeatureUnlockCondition> featureUnlockConditions;

        /// <summary>
        /// 武将个人关系类特技装配的动作列表。
        /// </summary>
        public List<ActionBase> actionList;

        /// <summary>
        /// 装备与宝物提供的特效动作列表。
        ///
        /// 与 <see cref="actionList"/>（武将特技）**分开两张表**：两张表的清理与装配都由
        /// <see cref="InitPersonActions"/> 统一驱动，但各用各的表 —— 升级特技时只重建特技表、
        /// 换装备时只重建装备表，不会把另一边的订阅误清掉（两边订阅同一批 GameEvent，
        /// 混在一张表里必然互相清除）。
        /// </summary>
        public List<ActionBase> equipActionList;

        /// <summary>
        /// 库存
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(ItemStoreConverter))]
        public ItemStore itemStore = new ItemStore();

        /// <summary>
        /// 装备的武器（存档里只存 EquippedWeaponId 这个数值，加载时由 ResolveReferenceObjects 解析）
        ///
        /// 【为什么是 ItemType 而不是 Equipment】
        ///   道具库由 <c>SangoObjectMap&lt;ItemType&gt;</c> 承载，反序列化统一产出 ItemType 实例，
        ///   写成 Equipment 会永远解析成 null（装备系统此前一直空转的原因）。
        /// </summary>
        [JsonProperty("EquippedWeapon")]
        public int EquippedWeaponId;

        /// <summary>装备的武器对象（不参与序列化，见 EquippedWeaponId）</summary>
        public ItemType EquippedWeapon { get; set; }

        /// <summary>
        /// 装备的马（存档里只存 EquippedHorseId）
        /// </summary>
        [JsonProperty("EquippedHorse")]
        public int EquippedHorseId;

        /// <summary>装备的马对象（不参与序列化，见 EquippedHorseId）</summary>
        public ItemType EquippedHorse { get; set; }

        /// <summary>
        /// 装备的铠甲（存档里只存 EquippedArmorId）
        /// </summary>
        [JsonProperty("EquippedArmor")]
        public int EquippedArmorId;

        /// <summary>装备的铠甲对象（不参与序列化，见 EquippedArmorId）</summary>
        public ItemType EquippedArmor { get; set; }

        /// <summary>
        /// 装备的宝物（栏位名「宝物」；存档里只存 EquippedTreasureId）。
        /// 非装备类宝物（书籍 / 玉器 / 珍玩 / 兵符等）不占装备栏，授予后立即生效，**每人限 1 件**。
        /// </summary>
        [JsonProperty("EquippedTreasure")]
        public int EquippedTreasureId;

        /// <summary>宝物对象（不参与序列化，见 EquippedTreasureId）</summary>
        public ItemType EquippedTreasure { get; set; }

        [JsonProperty]
        public int bannedForceId;

        /// <summary>
        /// 正在工作的建筑（存档里只存 workingBuildingId 这个数值）
        /// </summary>
        [JsonProperty("workingBuilding")]
        public int workingBuildingId;

        /// <summary>正在工作的建筑对象（不参与序列化，见 workingBuildingId）</summary>
        public Building workingBuilding;


        /// <summary>
        /// 舌战话术
        /// </summary>
        [JsonProperty]
        public int[] wordTac;

        /// <summary>
        /// 舌战得意话题
        /// </summary>
        [JsonProperty]
        public int wadai;

        // 个人逃跑概率
        public int escapeFactorWhenTroopDestroy = 0;

        #region 标记位

        /// <summary>
        /// 是否带有指定标记位。
        /// </summary>
        /// <param name="mark">标记位（枚举值是位序号）</param>
        /// <returns>该位已置位返回 true</returns>
        public bool HasMark(PersonMarkType mark)
        {
            return markFlag != null && markFlag.Has((int)mark);
        }

        /// <summary>
        /// 按开关设置标记位（true 置位 / false 清位）。
        /// </summary>
        /// <param name="mark">标记位（枚举值是位序号）</param>
        /// <param name="value">true 置位，false 清位</param>
        public void SetMark(PersonMarkType mark, bool value)
        {
            if (markFlag == null)
                markFlag = new BitCheck32();

            if (value) markFlag.Set((int)mark);
            else markFlag.Remove((int)mark);
        }

        /// <summary>
        /// 清除指定标记位。
        /// </summary>
        /// <param name="mark">标记位（枚举值是位序号）</param>
        public void ClearMark(PersonMarkType mark)
        {
            markFlag?.Remove((int)mark);
        }

        /// <summary>
        /// 重算标记位（幂等，全量覆盖）。
        ///
        /// 【为什么是"全量重算"而不是"就地增删"】标记位的来源会变（换马、学特技、授予宝物），
        /// 每种变化各写一次增删，只要漏一处就会出现"卸了马还免俘"；统一在这里从当前状态重算，
        /// 任何调用点都能自愈。
        ///
        /// 【当前来源】免疫俘虏（<see cref="PersonMarkType.IgnoreCapture"/>）：
        ///   · 名马     —— <see cref="EquippedHorse"/> 非空（工程内"骑乘任意马匹即视为名马"，
        ///                 与 City.IsCaptureImmune、Duel.CalcCaptureChance 同一口径）；
        ///   · 特技强运 —— #33，语义是"不会战死、被俘、负伤"，按特技 Id 判定，保证只有本人免疫。
        ///
        /// 【扩展约定】系统来源（不依赖 Action 的）在本方法里追加；装备 / 特技提供的能力
        /// 不要写在这里 —— 交给 PersonSetMark Action 在装配阶段 SetMark（本方法先跑，不会被覆盖）。
        ///
        /// 【调用点】只有 <see cref="InitPersonActions"/> 一处：标记位不存档，每次初始化都整张重建，
        /// 且必须在装配特技 / 装备 Action 之前执行。
        /// </summary>
        public void RefreshMarks()
        {
            // 免疫俘虏：名马 或 特技「强运」
            bool ignoreCapture = EquippedHorse != null
                || HasFeature(Sango.Core.Duel.DuelFeatureId.Lucky);
            SetMark(PersonMarkType.IgnoreCapture, ignoreCapture);
        }

        /// <summary>
        /// 是否免疫俘虏 —— 由标记位 <see cref="PersonMarkType.IgnoreCapture"/> 决定。
        ///
        /// 【原版出处】部队溃灭的武将收押判定只看"逃跑系数 vs 抓捕系数"，
        /// 名马在城池陷落路径（s11_sys_event_capture.cpp:457-461）被单独判为免俘；
        /// 本属性把同一口径收敛到一处，供城池陷落（City）、部队溃灭（Troop.OnDestroy）、
        /// 单挑（Duel.CalcCaptureChance）三条路径共用。
        /// 【为什么读标记位而不是实时推导】装备 / 宝物将来要能"启用"这类能力，
        /// 判定口必须只有一个开关；来源的变化由 <see cref="RefreshMarks"/> 负责折算成位。
        /// </summary>
        public bool IsCaptureImmune => HasMark(PersonMarkType.IgnoreCapture);

        #endregion

        public bool HasItem(int itemTypeId)
        {
            return itemStore.GetNumber(itemTypeId) > 0;
        }

        public bool IsLeader => state == (int)PersonStateType.Leader;
        public bool IsCommander => state == (int)PersonStateType.Commander;
        public bool IsGovernor => state == (int)PersonStateType.Governor;

        /// <summary>
        /// 是否"在世势力"的君主 —— 收押 / 招降的门禁判定。
        ///
        /// 与 <see cref="IsGovernor"/> 的区别：势力灭亡后君主会下野，
        /// state 变成 Unemployed，此时 IsGovernor 自然为 false；
        /// 但如果灭亡流程还没跑到"下野"那一步（比如单挑结算早于势力清理），
        /// 他的 state 仍停在 Governor，用 IsGovernor 拦截就会误伤。
        ///
        /// 这里同时要求"势力还在"，所以：
        ///   · 势力存活 → 君主不可被收押 / 招降（只能释放或斩杀）；
        ///   · 势力已灭亡 → 放行（可被收押、可被招募）。
        /// 语义与"势力灭亡后君主只是一介在野武将"一致。
        /// </summary>
        public bool IsActiveGovernor => IsGovernor && BelongForce != null && BelongForce.IsAlive;

        // ==================== 武将种类（对应 Open311 Person::is_xxx） ====================
        // 这些判定的语义与原版一一对应，注意 is_event 覆盖 NPC 两种取值。

        /// <summary>是否历史武将</summary>
        public bool IsHistorical => type == (int)PersonType.Historical;

        /// <summary>是否古代武将</summary>
        public bool IsAncient => type == (int)PersonType.Ancient;

        /// <summary>是否自建武将</summary>
        public bool IsCustom => type == (int)PersonType.Custom;

        /// <summary>是否临时武将（贼军/战场生成）</summary>
        public bool IsTemporary => type == (int)PersonType.Temporary;

        /// <summary>是否 NPC</summary>
        public bool IsNpc => type == (int)PersonType.Npc;

        /// <summary>
        /// 是否事件类武将（事件 + NPC）。
        /// 原版 Person::is_event 就是这个双值判定，用于把这类人排除在
        /// 寿命结算、自然死亡、婚姻等常规流程之外。
        /// </summary>
        public bool IsEventPerson => type == (int)PersonType.Event || type == (int)PersonType.Npc;

        /// <summary>
        /// 是否异族武将（乌丸 / 羌族 / 山越 / 南蛮）。
        ///
        /// 读 <see cref="barbarianTribe"/> 这个**已固化**的字段，不再每次比对配置表。
        /// 字段由 <see cref="OnScenarioPrepare"/> 在剧本加载时写入，见 <see cref="FixupBarbarianTribe"/>。
        /// 注意：在 <see cref="OnScenarioPrepare"/> 之前（例如刚 new 出来还没准备的编辑器对象）
        /// 该字段为 0，本属性返回 false —— 属于保守方向，不会误排除正常武将。
        /// </summary>
        public bool IsBarbarian => barbarianTribe != 0;

        /// <summary>
        /// 异族类型的强类型视图（<see cref="BarbarianConfig.Tribe"/>）。
        /// 读写都直接落到 <see cref="barbarianTribe"/>，便于后续按族刷怪 / 分组。
        /// </summary>
        public BarbarianConfig.Tribe BarbarianTribe
        {
            get { return (BarbarianConfig.Tribe)barbarianTribe; }
            set { barbarianTribe = (int)value; }
        }

        /// <summary>
        /// 按 <see cref="BarbarianConfig"/> 固化异族类型（**只在当前为 0 时写入**）。
        ///
        /// 调用时机：<see cref="OnScenarioPrepare"/> —— 剧本加载、读档、基础武将编辑器
        /// 三条加载路径都会经过这里，所以只需挂一处。
        /// 已有标记时不覆盖，保留编辑器 / Mod 手工指定的结果。
        /// </summary>
        public void FixupBarbarianTribe()
        {
            if (barbarianTribe != 0)
                return;

            barbarianTribe = (int)BarbarianConfig.GetTribe(Id, Name);
        }

        /// <summary>
        /// 是否贼将（黄巾 / 山贼势力成员）。
        ///
        /// 贼将没有独立的 person 级标记，只能按**所属势力类型**判断
        /// （<see cref="Force.IsBandit"/> = forceType == ForceType.Bandit）。
        /// 与 <see cref="IsBarbarian"/> 的区别：异族可以靠 person 上的 barbarianTribe 兜底，
        /// 贼将则完全由势力类型决定 —— 同一个模板武将投到贼势力就是贼将，投到普通势力就是普通武将。
        /// </summary>
        public bool IsBandit => BelongForce != null && BelongForce.IsBandit;

        /// <summary>
        /// 是否"特殊武将"（事件 / NPC / 异族 / 贼将）。
        ///
        /// 原版对应 `is_event() or is_iminzoku() or is_bandit()` 这条三连表达式：
        /// 凡是"只该由常规武将参与"的流程（归属巡检、寿命结算、登用、军团编成、流言…）
        /// 都要先排除这批人。本项目没有 Force.ForceType，异族用 Id+名字配置兜底。
        ///
        /// 【为什么必须带 IsBandit】早前只判了 Event / Barbarian，漏掉贼将：
        /// 贼势力（黄巾 / 山贼）的武将会被当成常规武将进入登用候选、归属巡检、
        /// 官职晋升与军团编成 —— 玩家能在招募列表里看到"贼将"、甚至把他登庸进正规军，
        /// 归属巡检那边则会反复报贼将"户口异常"。
        /// 原版这类流程统一以 `is_bandit()` 先行排除，这里补齐。
        /// </summary>
        public bool IsSpecialPerson => IsEventPerson || IsBarbarian || IsBandit;

        /// <summary>
        /// 是否可参与常规人生周期（寿命/死亡/婚姻/血缘维护）。
        /// 对应原版各处 `not is_event() and not is_temporary()` 的组合条件；
        /// 异族与事件同类，同样不参与——它们由异族系统按需生成/回收，
        /// 不该被自然死亡淘汰（原版异族武将是 PersonType_Temporary）。
        ///
        /// 【为什么带 <see cref="HasValidState"/>】寿终 / 患病 / 关系维护都从这里过滤，
        /// 而 state = 0 的占位武将（原版 mibun_ = -1）在原版连 is_active() 都不是，
        /// 不该被寿终骰子挑中、更不该在死亡后往关系表里写一条"某某卒"的记录。
        /// </summary>
        public bool HasLifeCycle => HasValidState && !IsSpecialPerson && !IsTemporary;

        /// <summary>
        /// 推算寿命终止年（对应 Open311 的 Person::get_estimated_death）。
        ///
        /// 原版 = 基础死亡年（death_）+ 长寿特技加成，再钳到数据库最大年。
        /// 本项目没有"长寿"特技，直接用 yearDead；
        /// yearDead <= 0 视为"无限寿命"（自建武将常见），返回 int.MaxValue 让寿终结算跳过。
        /// </summary>
        /// <returns>寿命终止年</returns>
        public int GetEstimatedDeathYear()
        {
            return yearDead > 0 ? yearDead : int.MaxValue;
        }

        /// <summary>
        /// 是否因寿终而被标记（下一次月度结算会真正死亡）。
        /// </summary>
        /// <returns>是否已标记寿终</returns>
        public bool IsEstimatedDeath => estimatedDeath;

        /// <summary>
        /// 是否可编入部队。
        ///
        /// 原版 Unit::can_set_member 是白名单（历史/古代/自建/临时），
        /// 这里改成"排除事件与 NPC"的黑名单：老存档与剧本内嵌武将的 type 是 -1（None），
        /// 用白名单会把整批未分类武将挡在编队之外，属于功能性倒退。
        ///
        /// 身份未初始化（state = 0）的占位武将同样排除 —— 它们连归属都没有，
        /// 编进部队会让部队的属性结算读到空势力 / 空城。
        /// </summary>
        public bool CanBeTroopMember => HasValidState && !IsEventPerson;

        public void SetStateNormal() { state = (int)PersonStateType.Normal; }
        public void SetStateLeader()
        {
            if (IsGovernor) return;
            if (IsCommander) return;
            state = (int)PersonStateType.Leader;
        }
        public void SetStateCommander()
        {
            if (IsGovernor) return;
            state = (int)PersonStateType.Commander;
        }

        public override bool ActionOver
        {
            get => base.ActionOver;

            set
            {
                if (value == true)
                {
                    if (base.ActionOver != value)
                    {
                        GameEvent.OnPersonActionOver?.Invoke(this);
                    }
                }

                base.ActionOver = value;
            }
        }

        /// <summary>
        /// 枪兵适应
        /// </summary>
        public int SpearLv => spearLv.value;

        /// <summary>
        /// 盾兵适应
        /// </summary>
        public int HalberdLv => halberdLv.value;

        /// <summary>
        /// 弓兵适应
        /// </summary>
        public int CrossbowLv => crossbowLv.value;

        /// <summary>
        /// 骑兵适应
        /// </summary>
        public int RideLv => rideLv.value;

        /// <summary>
        /// 水军适应
        /// </summary>
        public int WaterLv => waterLv.value;

        /// <summary>
        /// 兵器适应
        /// </summary>
        public int MachineLv => machineLv.value;

        /// <summary>
        /// 是否健康（无伤病）。
        ///
        /// 对齐出处：Open311 `Person::get_shoubyou()` 与 `ShoubyouEnum`
        /// （s11_enum_scen.h:453-462）：`Shoubyou_Kenkou = 0` 健康 / 1 轻症 / 2 重症 / 3 濒死。
        /// 本项目用 <see cref="injury"/> 承载同一语义（0 = 健康 / 1 轻伤 / 2 中伤 / 3 重伤）。
        /// <para>
        /// 消费者：能力培育的 `can_learn_order`（s11_sys_person_order_kunshu.cpp:1634-1635：
        /// `if (person->get_shoubyou() != Shoubyou_Kenkou) return false;`）——
        /// 轻伤及以上的人不能闭门研习。
        /// </para>
        /// </summary>
        public bool IsHealthy => injury <= 0;

        /// <summary>伤病等级上限（0=健康 / 1=轻伤 / 2=中伤 / 3=重伤，与 InjuryLevel.NearDeath 一致）</summary>
        public const int InjuryMaxLevel = 3;

        /// <summary>
        /// 各等级伤病的能力系数（百分点，下标 = 伤病等级）。
        ///
        /// 采用**三国志11 原版数值**：健康 100% / 轻伤 80% / 重伤 50% / 濒危 30%
        /// （即 轻伤 -20%、重伤 -50%、濒危 -70%）。
        /// 本项目四档的命名是 健康 / 轻伤 / 中伤 / 重伤，按**档位序号**与 11 的四档一一对应
        /// （第 3 档就是 InjuryLevel.NearDeath，即"濒死/濒危"）。
        /// </summary>
        public static readonly int[] InjuryFactorPercent = { 100, 80, 50, 30 };

        /// <summary>
        /// 按伤病折算能力值。
        ///
        /// 五维（统率 / 武力 / 智力 / 政治 / 魅力）的 getter 都过这一道，
        /// 所以**外部取到的就是带伤之后的最终值**——部队攻防、单挑、舌战、内政判定自动口径一致；
        /// 原始数据（baseValue / _value）不动，武将编辑界面看到的仍是底子。
        ///
        /// 【下限 1】折减是整除截断（例如智力 3 在濒危时 3*30/100 = 0），而能力值会被当作除数/乘数
        /// 参与各种公式（如战法成功率 V2 的分母 A智²+B智²），0 会直接除零、也会让其它公式失真，
        /// 所以这里兜住下限：折减后的能力永远 ≥ 1。
        /// </summary>
        public static int ApplyInjuryDecay(int value, int injury)
        {
            int level;
            if (injury <= 0) level = 0;
            else if (injury > InjuryMaxLevel) level = InjuryMaxLevel;
            else level = injury;

            int decayed = value * InjuryFactorPercent[level] / 100;
            return decayed < 1 ? 1 : decayed;
        }

        // ------------------------------------------------------------------
        // 特技五维修正（来源化、可逆）
        //
        // 分两层，读值时相加：
        //   · baseFeatureXxx —— **人物常驻**（PersonAddAttribute），特技集合变化时重算，
        //     不出征也生效（内政 / 登用 / 搜索 / 单挑都要读 Politics 等）；
        //   · featureXxx     —— **当前有效值** = 常驻基线 + 部队级条件化修正
        //     （TroopAddPersonAttribute 在 OnTroopCalculateAttribute 中累加）。
        // 每次部队属性重算前由 Troop.CalculateAttribute 调用 ClearFeatureAttributeBonus，
        // 它只把"有效值"回落到基线，不会抹掉常驻部分。
        // 不存档：读档后重算一次即可恢复，避免旧数值残留。
        // ------------------------------------------------------------------

        /// <summary>常驻五维修正：统率（PersonAddAttribute，特技集合变化时重算）</summary>
        public int baseFeatureCommand;
        /// <summary>常驻五维修正：武力</summary>
        public int baseFeatureStrength;
        /// <summary>常驻五维修正：智力</summary>
        public int baseFeatureIntelligence;
        /// <summary>常驻五维修正：政治</summary>
        public int baseFeaturePolitics;
        /// <summary>常驻五维修正：魅力</summary>
        public int baseFeatureGlamour;

        /// <summary>武将等级经验倍率（百分比，100 = 不变）</summary>
        public int featureExpFactor = 100;
        /// <summary>能力经验倍率（百分比，100 = 不变）</summary>
        public int featureAttributeExpFactor = 100;
        /// <summary>兵种适性经验倍率（百分比，100 = 不变）</summary>
        public int featureAbilityExpFactor = 100;
        /// <summary>
        /// 本队队友的经验共享比例（百分比，0 = 不共享）。
        /// 由 <c>PersonAddExpFactor type=3</c> 填充，读取方是 <c>Troop.GainEP</c>：
        /// 本队取全员最大值，命中后全队按该比例**再得一份**能力 / 适性经验。
        /// </summary>
        public int featureTeamExpShare;

        /// <summary>
        /// 人物级常驻修正包（按 <see cref="FeatureModifierType"/> 索引）。
        ///
        /// 【为什么用"包"而不是逐个字段】这批修正的共同点是：
        /// 只做一次判定、读取点分散在城池 / 建筑 / 状态 / 交易各处，
        /// 且都需要"预览与实际同口径"。收进一个 int 数组后，
        /// 新增一项只要加一个枚举 + 一处读取，不再改容器结构。
        /// 【不存档】由 <see cref="RebuildPersonPassive"/> 每次重建，读档后自动恢复。
        /// </summary>
        public int[] featureModifiers = new int[8];

        /// <summary>
        /// 读取某项常驻修正（越界返回 0）。
        /// </summary>
        /// <param name="type">修正类型，见 <see cref="FeatureModifierType"/></param>
        public int GetFeatureModifier(FeatureModifierType type)
        {
            int index = (int)type;
            if (featureModifiers == null || index < 0 || index >= featureModifiers.Length)
                return 0;
            return featureModifiers[index];
        }

        /// <summary>当前有效五维修正：统率（= 常驻 + 部队级条件化）</summary>
        public int featureCommand;
        /// <summary>当前有效五维修正：武力</summary>
        public int featureStrength;
        /// <summary>当前有效五维修正：智力</summary>
        public int featureIntelligence;
        /// <summary>当前有效五维修正：政治</summary>
        public int featurePolitics;
        /// <summary>当前有效五维修正：魅力</summary>
        public int featureGlamour;

        /// <summary>
        /// 把五维修正回落到"常驻基线"（部队属性重算前 / 离队时调用）。
        ///
        /// 【不是清零】清零会把"政治 +5"这类常驻被动一起抹掉，
        /// 表现为"出征后政治加成就没了、回城又出现"。
        /// </summary>
        public void ClearFeatureAttributeBonus()
        {
            featureCommand = baseFeatureCommand;
            featureStrength = baseFeatureStrength;
            featureIntelligence = baseFeatureIntelligence;
            featurePolitics = baseFeaturePolitics;
            featureGlamour = baseFeatureGlamour;
        }

        /// <summary>
        /// 常驻被动求值时复用的缓冲列表（不存档、不参与逻辑，纯性能用途）。
        /// 由 <see cref="RebuildPersonPassive"/> 复用，避免每次换装都新分配一个 List。
        /// </summary>
        public List<Feature> tempPassiveFeatures;

        /// <summary>
        /// 重算人物常驻被动（五维基线 + 经验倍率）。
        ///
        /// 【调用时机】特技集合发生变化的唯一入口 <see cref="InitPersonActions"/>：
        /// 读档、学/失去特技、换装、任免官职都会走那里，因此不必在其他地方补调。
        /// </summary>
        public void RebuildPersonPassive()
        {
            Action.PersonPassiveRule.Rebuild(this);
        }

        /// <summary>统率（带伤时按伤病衰减）</summary>
        public int Command => ApplyInjuryDecay(RawCommand, injury);

        /// <summary>武力（带伤时按伤病衰减）</summary>
        public int Strength => ApplyInjuryDecay(RawStrength, injury);

        /// <summary>智力（带伤时按伤病衰减）</summary>
        public int Intelligence => ApplyInjuryDecay(RawIntelligence, injury);

        /// <summary>政治（带伤时按伤病衰减）</summary>
        public int Politics => ApplyInjuryDecay(RawPolitics, injury);

        /// <summary>魅力（带伤时按伤病衰减）</summary>
        public int Glamour => ApplyInjuryDecay(RawGlamour, injury);

        /// <summary>统率（不含伤病折减；单挑等需要自己按"当事人当时的伤病"折算的地方用）</summary>
        public int RawCommand => command.Value + GetEquipmentBonus(x => x.commandBonus) + featureCommand;

        /// <summary>武力（不含伤病折减）</summary>
        public int RawStrength => strength.Value + GetEquipmentBonus(x => x.strengthBonus) + featureStrength;

        /// <summary>智力（不含伤病折减）</summary>
        public int RawIntelligence => intelligence.Value + GetEquipmentBonus(x => x.intelligenceBonus) + featureIntelligence;

        /// <summary>政治（不含伤病折减）</summary>
        public int RawPolitics => politics.Value + GetEquipmentBonus(x => x.politicsBonus) + featurePolitics;

        /// <summary>魅力（不含伤病折减）</summary>
        public int RawGlamour => glamour.Value + GetEquipmentBonus(x => x.glamourBonus) + featureGlamour;

        /// <summary>
        /// 是否可登场
        /// </summary>
        public virtual bool IsValid => state > 0 && state != (int)PersonStateType.Invalid && state != (int)PersonStateType.Dead;

        /// <summary>
        /// 兵力上限其他更改值(道具等加持)
        /// </summary>
        public int troopsLimitExtra = 0;

        /// <summary>
        /// 带兵上限（指挥）。
        /// <para>对齐原版 System.person_get_base_command / person_get_command
        /// （s11_sys_scen_person.cpp:1126-1170）：
        /// ① 君主按所属势力的**爵位**（Title.troopsLimit）取基础值，普通武将才按**官职**（Official.troopsLimit）；
        ///    原版是二选一，不再用 Math.Max 把两者混在一起；
        /// ② 军制改革等势力兵力加成由 Force.Bonus.TroopsLimit 以加算方式接入，
        ///    与"守军指挥力 = min(守军兵力, 太守.TroopsLimit)"等读取点自动一致。</para>
        /// 等级带兵（Level.troops）与道具等额外加成（troopsLimitExtra）沿用本项目既有规则。
        /// Official / Level / BelongForce 都是"读档后解析引用"的对象，引用缺失时为 null，
        /// 直接取子属性会在排序/列表刷新时抛空引用，因此全部做空指针保护。
        /// </summary>
        public int TroopsLimit
        {
            get
            {
                Force force = BelongForce;

                int baseLimit;
                if (IsGovernor && force != null && force.Title != null)
                {
                    // 君主：按势力爵位（无=10000 … 皇帝=15000），爵位晋升才真正影响带兵数
                    baseLimit = force.Title.troopsLimit;
                }
                else
                {
                    // 普通武将（以及爵位引用缺失时的兜底）：按官职
                    baseLimit = Official != null ? Official.troopsLimit : 0;
                }

                int levelTroops = Level != null ? Level.troops : 0;
                int forceBonus = force != null ? force.Bonus.TroopsLimit : 0;

                return baseLimit + levelTroops + troopsLimitExtra + forceBonus;
            }
        }

        /// <summary>
        /// 军事能力
        /// </summary>
        public int MilitaryAbility
        {
            get { return Command * 2 + Math.Max(Strength, Intelligence) * 3; }
        }

        /// <summary>
        /// 商业能力
        /// </summary>
        public int BaseCommerceAbility => Intelligence;

        /// <summary>
        /// 巡视能力
        /// </summary>
        public int BaseSecurityAbility => Command;

        /// <summary>
        /// 训练能力
        /// </summary>
        public int BaseTrainTroopAbility => Strength;

        /// <summary>
        /// 农业能力
        /// </summary>
        public int BaseAgricultureAbility => Politics;

        /// <summary>
        /// 建设能力
        /// </summary>
        public int BaseBuildAbility => Politics;

        /// <summary>
        /// 生产能力
        /// </summary>
        public int BaseCreativeAbility => Intelligence;

        /// <summary>
        /// 搜寻能力
        /// </summary>
        public int BaseSearchingAbility
        {
            get
            {
                return (Politics + Glamour) / 2;
            }
        }

        /// <summary>
        /// 招募能力
        /// </summary>
        public int BaseRecruitmentAbility => Glamour;


        public void OnPersonAgeUpdate(Scenario scenario)
        {
            Age = scenario.Info.year - yearBorn;
            if (scenario.Variables.AgeEnabled && scenario.Variables.EnableAgeAbilityFactor)
            {
                command.Update(Age, scenario); strength.Update(Age, scenario); intelligence.Update(Age, scenario); politics.Update(Age, scenario); glamour.Update(Age, scenario);
                //spearLv.Update(); halberdLv.Update(); crossbowLv.Update(); horseLv.Update(); waterLv.Update(); machineLv.Update();
            }
        }

        public ushort skill;

        [JsonProperty] public int missionType;
        [JsonProperty] public int missionTarget;
        [JsonProperty] public int missionCounter;
        [JsonProperty] public int missionParams1;
        [JsonProperty] public int missionParams2;
        [JsonProperty] public int missionParams3;
        /// <summary>
        /// 外交任务扩展参数：交换时记录索要的俘虏 Id，停战时记录回合数，援军时记录攻击目标城市 Id。
        /// 与 <see cref="missionParams3"/> 的资源值分开，供任务描述与外交事件还原武将名字。
        /// </summary>
        [JsonProperty] public int missionParams4;
        /// <summary>
        /// 外交任务扩展参数：俘虏交换时记录我方交还的俘虏 Id。
        /// 0 表示本次没有交还筹码（纯赎回），两者组合用于区分“交换 / 赎回 / 归还”。
        /// 新增字段对旧存档默认读为 0，不影响既有任务解析。
        /// </summary>
        [JsonProperty] public int missionParams5;

        /// <summary>新派出的有偿交换在成交时从出发城付款。旧存档中的 AI 已在派遣时付款。</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? exchangePaymentCityId { get; private set; }

        /// <summary>
        /// 在当前城市的停留回合数
        /// </summary>
        [JsonProperty] public int stayTurnCount;

        /// <summary>
        /// 在野回合数
        /// </summary>
        [JsonProperty] public int wildTurnCount;

        // ====================================================================
        // 【求仕】在野武将主动求仕字段
        // 规则与结算见 Docs/Design/在野武将主动求仕.md 与 PersonSeekOffice。
        // 注意：求仕结果当回合形成，这里只保留"婉拒冷却"，不保存待答求仕。
        // ====================================================================

        /// <summary>
        /// 求仕：婉拒冷却的势力 Id（-1 = 无冷却）。
        /// 用势力而不是君主做 key：君主继承不该让"刚被婉拒的人"立刻再来求；
        /// 也不复用 BannedKunshuId（那是"禁止仕官"，会连带封掉登用）。
        /// </summary>
        [JsonProperty] public int seekOfficeCooldownForceId = -1;

        /// <summary>求仕：婉拒冷却剩余回合（旬），每回合递减</summary>
        [JsonProperty] public int seekOfficeCooldownTimer;

        public bool rewardOver;

        public int Age { get; private set; }

        /// <summary>
        /// 是否空闲（无部队 / 无任务 / 非俘虏 / 未死亡）。
        ///
        /// 【同时是原版 `can_learn_order` 的对齐锚点】Open311 的 can_learn_order
        /// （s11_sys_person_order_kunshu.cpp:1602-1637）判了七八条：势力归属 / 身分 /
        /// 未行动 / 无 order timer / 在城内待命 / 未编成部队 / 健康。本项目统一收敛为
        /// 「<see cref="IsFree"/>（= 无部队 + 无任务 + 非俘虏 + 存活）+ <see cref="IsHealthy"/>（无伤病）」
        /// 两条，能力培育（AbilityStudySystem）全部只判这两条，不再另写 is_action_done / is_at_service 分支。
        /// </summary>
        public bool IsFree { get { return HasValidState && mBelongTroop == null && missionType == (int)MissionType.None && !IsPrisoner && !IsDead; } }

        /// <summary>
        /// 是否在野
        /// </summary>
        public bool IsWild { get { return state == (int)PersonStateType.Unemployed; } }

        /// <summary>
        /// 是否为俘虏
        /// </summary>
        public bool IsPrisoner { get { return state == (int)PersonStateType.Prisoner; } }

        /// <summary>
        /// 是否未发现
        /// </summary>
        public bool Invisible { get { return state == (int)PersonStateType.Invisible; } }

        /// <summary>
        /// 是否死亡
        /// </summary>
        public bool IsDead { get { return state == (int)PersonStateType.Dead; } }

        /// <summary>
        /// 身份是否合法（<see cref="PersonStateType.Error"/> = 0 表示未初始化 / 数据非法）。
        ///
        /// 【原版出处】Open311 的 <c>mibun_</c> 值域是 0~8（Mibun_Kunshu~Mibun_Shibou，
        /// s11_enum_scen.h:466-478），用 -1 表示"未初始化"，并在所有活性判定里**先行拦截**：
        /// <code>
        /// bool Person::is_active() const { return _17c or (mibun_ >= 0); }   // s11_scen_obj_person.cpp:24-29
        /// bool Person::is_alive()  const {
        ///     if (not is_active()) return false;                             // 同文件 :31-36
        ///     return _17c or (mibun_ >= 0 and mibun_ != Mibun_Mitoujou and mibun_ != Mibun_Shibou);
        /// }
        /// </code>
        /// 本项目把 0 用作 Error、把原版的 0~8 整体偏移成 1~9，
        /// 所以**原版的 `mibun_ >= 0` 等价于本项目的 `state > 0`**。
        ///
        /// 【为什么必须有这条】此前这条前置校验完全缺失：state = 0 的武将 IsAlive 仍为 true，
        /// 会被回合结算 / AI / 登用 / 编成 / 成长 按常规武将处理。
        /// 剧本里 state = 0 的是"史实０１"这一类占位武将（850 条里有 167 条），
        /// 一旦被当成正常武将参与运算，就会凭空出现在在野名单、被登用、甚至被时势事件选中。
        /// </summary>
        public bool HasValidState
        {
            get { return state > (int)PersonStateType.Error && state < (int)PersonStateType.Max; }
        }

        /// <summary>
        /// 是否为非法武将（身份未初始化，<see cref="HasValidState"/> 的否定）。
        ///
        /// 任何「登场 / 回合结算 / 编成 / 成长 / 登用 / AI 选取」流程都应先行排除这类对象。
        /// 它们仍留在 <c>scenario.personSet</c> 里是**有意为之**：关系表、事件按 Id 引用、
        /// 存档里的父兄子侄链都靠 Id 定位，直接删掉会让这些引用悬空。
        /// 正确做法是"留而不理"，而不是"从表里消失"。
        /// </summary>
        public bool IsInvalidPerson { get { return !HasValidState; } }

        public bool IsAlliance(BuildingBase other)
        {
            return IsAlliance(BelongForce, other.BelongForce);
        }

        public bool IsEnemy(BuildingBase other)
        {
            return IsEnemy(BelongForce, other.BelongForce);
        }

        public bool IsSameForce(BuildingBase other)
        {
            return IsSameForce(BelongForce, other.BelongForce);
        }

        public bool IsAlliance(Troop other)
        {
            return IsAlliance(BelongForce, other.BelongForce);
        }

        public bool IsEnemy(Troop other)
        {
            return IsEnemy(BelongForce, other.BelongForce);
        }

        public bool IsSameForce(Troop other)
        {
            return IsSameForce(BelongForce, other.BelongForce);
        }

        public bool IsSameForce(Person other)
        {
            return IsSameForce(BelongForce, other.BelongForce);
        }

        /// <summary>
        /// 所有的武将情况归属,全由武将决定,城池不再记录任何武将归属情况
        /// </summary>
        /// <param name="scenario"></param>
        /// <summary>
        /// 解析本武将身上"只存 id"的对象引用：官职 / 等级 / 三件装备 / 工作建筑。
        ///
        /// 这些字段以前是靠 Id2ObjConverter 在全局 OnScenarioPrepare 事件里延迟回填的。
        /// 现在改成显式的 int 字段 + 这里解析：存档里就是纯数值，加载顺序也不再依赖事件时序。
        /// 剧本加载（<see cref="OnScenarioPrepare"/>）与基础武将编辑器（ScenarioMaker）都要调用本方法。
        /// </summary>
        public void ResolveReferenceObjects(Scenario scenario)
        {
            if (scenario == null) return;       // 没有剧本上下文时保持现有引用不动

            Official = IdToObject<Official>(scenario, OfficialId);
            Level = IdToObject<PersonLevel>(scenario, LevelId);
            workingBuilding = IdToObject<Building>(scenario, workingBuildingId);

            // 装备存放在道具库(ItemTypes)里，运行期一律是 ItemType 实例（见 EquippedWeapon 字段注释）。
            // 这里只解析引用，动作装配统一交给 OnScenarioPrepare 末尾的 InitPersonActions
            // （那时 FeatureList 也已解析，特技与装备一次装配完，不必分两次）。
            EquippedWeapon = IdToObject<ItemType>(scenario, EquippedWeaponId);
            EquippedHorse = IdToObject<ItemType>(scenario, EquippedHorseId);
            EquippedArmor = IdToObject<ItemType>(scenario, EquippedArmorId);
            EquippedTreasure = IdToObject<ItemType>(scenario, EquippedTreasureId);
        }

        /// <summary>id → 对象；id &lt;= 0 表示没有，返回 null（与 Id2ObjConverter.Id2Object 的口径一致）</summary>
        static T IdToObject<T>(Scenario scenario, int id) where T : SangoObject, new()
        {
            if (scenario == null || id <= 0) return null;
            return scenario.GetObject<T>(id);
        }

        public override void OnScenarioPrepare(Scenario scenario)
        {
            // 异族标记固化：配置表（Id + 名字双重校验）→ 运行时字段，只写一次。
            // 放在最前面：后续任何流程（含归属巡检、寿命、编成）都依赖 IsBarbarian。
            FixupBarbarianTribe();

            ResolveReferenceObjects(scenario);      // 官职/等级/装备/工作建筑：只存 id，在这里解析
            BelongCorps = scenario.Id2Object(scenario.corpsSet, BelongCorpsId);
            // BelongForce 派生自 BelongCorps（对齐原版 get_force_id = district_->force_），不单独反序列化。
            BelongCity = scenario.Id2Object(scenario.citySet, BelongCityId);
            CurrentCity = scenario.Id2Object(scenario.citySet, CurrentCityId);
            if (CurrentCity == null && BelongCity != null)
                CurrentCity = BelongCity;
            mBelongTroop = scenario.Id2Object(scenario.troopsSet, BelongTroopId);

            if (PersonalityId <= 0)
                PersonalityId = 1;
            mPersonality = scenario.Id2Object(scenario.CommonData.Personalities, PersonalityId);

            if (ArgumentationId <= 0)
                ArgumentationId = 2;
            mArgumentation = scenario.Id2Object(scenario.CommonData.Argumentations, ArgumentationId);

            //if (attributeChangeType <= 0)
            //    attributeChangeType = 5;
            //mAttributeChangeType = scenario.Id2Object(scenario.CommonData.AttributeChangeTypes, attributeChangeType);

            Father = scenario.Id2Object(scenario.personSet, FatherId);
            Mother = scenario.Id2Object(scenario.personSet, MotherId);
            Brother = scenario.Id2Object(scenario.personSet, BrotherId);

            SpouseList = scenario.Array2ObjectList(scenario.personSet, SpouseListId);
            LikePersonList = scenario.Array2ObjectList(scenario.personSet, LikePersonListId);
            HatePersonList = scenario.Array2ObjectList(scenario.personSet, HatePersonListId);
            // 【null 就是"无特技"的合法表示，不要归一化成空表】
            // 存档里没有特技的武将 FeatureListId 为 null，Array2ObjectList 对 null 输入返回 null，
            // 运行期 FeatureList 因此为 null。这是**刻意的**：千人规模里绝大多数武将没有特技，
            // 每人都塞一个空 SangoObjectList（对象头 + 内部 List）纯属白占内存。
            //
            // 代价是**所有消费点都必须容忍 null**：
            //   · HasFeature / ActiveFeatureCount / IsFeatureFull / 特技排序 / 详情展示 —— 均已判 null；
            //   · 培育与事件授予（AbilityStudySystem.ApplySkill / EventEffectsPersonExt）——
            //     在真正要加第一个特技时才调 EnsureFeatureList() 惰性建表，之后不再是 null。
            // 任何新代码都不要把 null 当成"数据无效"（原版 person->has_skill() 对空列表就是返回 false，
            // 见 s11_sys_scen_ability.cpp:60-64）。
            // 读档只解析出**自带**特技（FeatureListId 只含 FeatureList）；
            // 装备 / 官职附加的特技在紧接着的 InitPersonActions → SyncExtraFeatures 里按当前状态重建。
            FeatureList = scenario.Array2ObjectList(scenario.CommonData.Features, FeatureListId);
            // 本命 / 先天特技：独立存档字段，不占普通槽，读档后由 SyncExtraFeatures 并入额外来源
            destiny_feature_list = scenario.Array2ObjectList(scenario.CommonData.Features, DestinyFeatureListId);
            // 【解锁条件必须早于装配】InitPersonActions 会经 CollectEffectiveFeatures 按"已解锁"
            // 过滤后装配特技动作，解析晚了会让未解锁特技先挂上一次事件订阅。
            ParseFeatureUnlockConditions();
            // 特技对象已完成解析后再装配个人关系 Action，确保事件订阅只依赖有效配置。
            InitPersonActions();

            if (!scenario.Variables.AgeEnabled || !scenario.Variables.EnableAgeAbilityFactor)
            {
                command.UpdateNoAge();
                strength.UpdateNoAge();
                intelligence.UpdateNoAge();
                politics.UpdateNoAge();
                glamour.UpdateNoAge();
            }

            // 处理义兄弟
            if (Brother != null)
            {
                if (Brother.BrotherList == null)
                    Brother.BrotherList = new List<Person>();

                Brother.BrotherList.Add(this);
            }

            if (BelongCity != null && BelongForce != null && BelongCorps != null)
            {
                if (state > 4)
                {
                    state = 4;
                }
            }

            // 修正一下所属城市
            if (state <= 4)
            {
                if (BelongCity == null && CurrentCity != null)
                    BelongCity = CurrentCity;
            }

            // 【身份未初始化的占位武将（state = 0）不重建任何归属】
            // 原版 is_alive 的首行就是 `if (not is_active()) return false;`
            // （s11_scen_obj_person.cpp:31-36，is_active 读 mibun_ >= 0），
            // 本项目 state = 0 对应原版的 mibun_ = -1，应视为"不存在"。
            // 这里若不拦，state = 0 会落到 switch 的 default 分支（不匹配任何 case），
            // 行为上碰巧也没事，但后面的 Actor 注册与"修正所属城市"仍会执行 ——
            // 那是把非法武将当正常武将处理的入口，必须显式挡住。
            if (IsAlive && HasValidState)
            {
                switch ((PersonStateType)state)
                {
                    // 处理主公
                    case PersonStateType.Governor:


                        if (BelongCity != null)
                        {
                            BelongCorpsId = BelongCity.BelongCorpsId;
                            BelongCorps = scenario.Id2Object(scenario.corpsSet, BelongCorpsId);

                            // 【空军团保护】城上的 BelongCorpsId 可能指向已不存在的军团：
                            // 势力灭亡清理残留、旧档缺军团数据、剧本编辑器里城配了 0 号军团。
                            // 原写法紧接着就是 BelongCorps.BelongForceId，会直接抛 NullReferenceException
                            //（实战崩栈：Person.OnScenarioPrepare:1449 ← Scenario.Prepare 协程），
                            // 整个剧本初始化中断，玩家卡在载入界面。
                            // 这里保留原有 BelongForceId（冗余存档值可能仍然有效），只报错并交给
                            // 运行期归属巡检（PersonStateSystem / GovernanceValidator）修正。
                            if (BelongCorps == null)
                            {
                                Sango.Log.Error($"*[身份]{Name} 的所属城 {BelongCity.Name} 没有有效军团"
                                    + $"（BelongCorpsId={BelongCorpsId}），保留原势力归属，交由归属巡检修正");
                                CheckBelongConsistency();
                                break;
                            }

                            BelongForceId = BelongCorps.BelongForceId;
                            // BelongForce 派生自 BelongCorps，无需单独反序列化

                            // 【身份纠错：以 forceSet 的 Governor 字段为权威锚点】
                            //
                            // 【原版依据】Open311 的 mibun_ 是存档字段，读档时原样恢复，
                            // **不会**用"户口所属district"反推身份（Person::get_force_id 反向派生）。
                            // 本项目把 BelongCorps/BelongForce 按 BelongCity 重算后再据此降级，
                            // 一旦户口被污染成别的势力的城，读档就会把真君主静默降级成一般武将 ——
                            // 这正是"君主出去登庸回来身份变成一般、但忠诚度还是君主的"的成因
                            // （ResetLoyalty 对君主直接 return，忠诚度不会被重算）。
                            //
                            // 处理：先在 forceSet 里按 Governor == Id 反查他到底是谁的君主。
                            //   · 查到（他确实是君主）→ 保持 Governor；若户口所属势力与之不符，
                            //     **不要** AddPerson（那会进一步把军团/势力改成敌城的），
                            //     只报错，把户口修正交给运行期的归属自愈
                            //     （Person.EnsureOnDutyPersonReturns）。
                            //   · 查不到 → 沿用旧口径（势力主公不是他 → 降为一般）。
                            Force ownerForce = FindForceByGovernorId(scenario, Id);
                            if (ownerForce != null)
                            {
                                if (BelongForce != ownerForce)
                                {
                                    Sango.Log.Error($"*[身份]{Name} 存档户口 {BelongCity.Name}"
                                        + $"（{BelongForce?.Name ?? "无主"}）与势力主公记录 {ownerForce.Name} 不一致，"
                                        + "已保持君主身份，户口交由归属自愈修正");
                                    BelongCity.NeedUpdateLeader();
                                    CheckBelongConsistency();
                                    break;
                                }

                                BelongCity.AddPerson(this);
                                BelongCity.NeedUpdateLeader();
                                CheckBelongConsistency();
                                break;
                            }

                            BelongCity.AddPerson(this);
                            BelongCity.NeedUpdateLeader();
                            if (BelongForce.Governor != Id)
                                state = (int)PersonStateType.Normal;

                            CheckBelongConsistency();
                        }
                        break;
                    // 军团长
                    case PersonStateType.Commander:
                        if (BelongCity != null)
                        {
                            BelongCorps = BelongCity.BelongCorps;
                            // BelongForce 派生自 BelongCorps

                            // 与 Governor 分支同源：城没有有效军团时不能解引用，
                            // 否则 BelongCorps.Comander 会抛 NullReferenceException。
                            // 军团长身份失去依托，降级为一般武将，交由归属巡检继续修正。
                            if (BelongCorps == null)
                            {
                                Sango.Log.Error($"*[身份]{Name} 的所属城 {BelongCity.Name} 没有有效军团，"
                                    + "军团长身份降级为一般武将");
                                state = (int)PersonStateType.Normal;
                                break;
                            }

                            BelongCity.AddPerson(this);

                            if (BelongCorps.Comander != Id)
                                state = (int)PersonStateType.Normal;

                            BelongCity.NeedUpdateLeader();
                            CheckBelongConsistency();
                        }
                        break;
                    // 太守
                    case PersonStateType.Leader:
                        if (BelongCity != null)
                        {
                            BelongCorps = BelongCity.BelongCorps;
                            // BelongForce 派生自 BelongCorps
                            BelongCity.AddPerson(this);
                            BelongCity.NeedUpdateLeader();
                            if (BelongCity.Leader == null)
                                BelongCity.Leader = this;
                            else if (BelongCity.Leader != null)
                                state = (int)PersonStateType.Normal;

                            CheckBelongConsistency();
                        }
                        break;
                    // 一般武将
                    case PersonStateType.Normal:
                        if (BelongCity != null)
                        {
                            BelongCorps = BelongCity.BelongCorps;
                            // BelongForce 派生自 BelongCorps

                            // 【身份自愈：存量存档修复】
                            // 身份曾被误降成一般武将的君主，forceSet 里 Governor 仍指向他。
                            // 原版 mibun_ 是存档字段、不会凭户口反推身份，所以这里以
                            // forceSet.Governor 为权威锚点把他恢复成君主；
                            // 户口若也已被污染（BelongForce 不是本势力），不要 AddPerson
                            // （那会把他的军团改成敌城的），交给运行期归属自愈修正。
                            Force governorForce = FindForceByGovernorId(scenario, Id);

                            // 【灭亡势力的主公残留：不能恢复成君主】
                            // 势力名下已没有任何据点，说明它已经灭亡，Governor 只是灭亡流程
                            // 没清掉的残留。此时本人已归顺户口所在势力（state 才是一般武将），
                            // 若仍按" Governor 指向他"恢复成君主，就会造出
                            // "户口在别家、身份却是君主"的分裂态，且该势力已无城可安置他。
                            // 原版 mibun_ 会随势力灭亡一起改，不会留下这种组合，这里按残留清掉。
                            if (governorForce != null && !HasAnyCityOfForce(scenario, governorForce))
                            {
                                Sango.Log.Warning($"*[身份]{Name} 存档身份为一般武将，"
                                    + $"势力 {governorForce.Name ?? $"#{governorForce.Id}"} 的主公记录仍指向他，"
                                    + "但该势力已无任何据点，判定为灭亡残留：清除主公记录，保持一般武将"
                                    + $"（户口:{BelongCity.Name} 势力:{BelongForce?.Name ?? "无主"}）");
                                governorForce.Governor = 0;
                                governorForce.mGovernor = null;
                                governorForce = null;
                            }

                            if (governorForce != null)
                            {
                                Sango.Log.Error($"*[身份]{Name} 存档身份为一般武将，"
                                    + $"但 {governorForce.Name} 的主公记录指向他，已恢复为君主"
                                    + $"（户口:{BelongCity.Name} 势力:{BelongForce?.Name ?? "无主"}）");

                                if (governorForce == BelongForce)
                                {
                                    state = (int)PersonStateType.Governor;
                                    BelongCity.AddPerson(this);
                                    BelongCity.NeedUpdateLeader();
                                    CheckBelongConsistency();
                                }
                                else
                                {
                                    // 户口也已污染：先只恢复身份，户口由 EnsureOnDutyPersonReturns 修正
                                    state = (int)PersonStateType.Governor;
                                }
                                break;
                            }

                            BelongCity.AddPerson(this);
                            CheckBelongConsistency();
                        }
                        break;
                    // 在野
                    case PersonStateType.Unemployed:
                        BelongCorps = null;
                        // BelongForce 派生自 BelongCorps，随军团一并清空
                        if (BelongCity != null)
                        {
                            CurrentCity = BelongCity;
                            BelongCity = null;
                        }
                        if (CurrentCity != null)
                        {
                            CurrentCity.AddWildPerson(this);
                        }
                        else
                        {
                            // 存档缺少所在城（旧版本数据 / 城被删）：补一座**都市**并保持在野状态。
                            // 旧实现会先改成 Invalid（未登场）再随机补城，等于把在野武将永久藏起来，
                            // 玩家之后再也登庸不到；补的城还可能是没有主城的关港，把人卡死在原地。
                            CurrentCity = RandomCity(scenario);
                            if (CurrentCity != null)
                                CurrentCity.AddWildPerson(this);
                            else
                                state = (int)PersonStateType.Invalid;
                        }
                        break;
                    // 囚犯
                    case PersonStateType.Prisoner:
                        // 【去重】读档时 Troop/City 的 OnScenarioPrepare 可能已经把本人登记进
                        // 对应名册，这里再无条件 Add 会触发 SangoObjectList 的"不能重复添加"
                        // 错误日志（并且旧实现会把重复元素真的插进去）。
                        if (mBelongTroop != null)
                        {
                            if (BelongForce != null && !BelongForce.BeCaptiveList.Contains(this))
                                BelongForce.BeCaptiveList.Add(this);
                            if (!mBelongTroop.captiveList.Contains(this))
                                mBelongTroop.captiveList.Add(this);
                        }
                        else
                        {
                            // 修复一下
                            if (CurrentCity == null)
                            {
                                CurrentCity = BelongForce?.CapitalCity ?? RandomCity(scenario);
                                if (CurrentCity == null)
                                {
                                    state = (int)PersonStateType.Unemployed;
                                    BelongCorps = null;
                                    BelongCity = null;
                                    break;
                                }
                            }
                            if (CurrentCity.IsSameForce(this))
                            {
                                BelongCity = CurrentCity;
                                BelongCorps = CurrentCity.BelongCorps;
                                if (BelongForce != null)
                                {
                                    state = (int)PersonStateType.Normal;
                                    BelongCity.AddPerson(this);
                                    BelongCity.freePersons.Add(this);
                                }
                                else
                                {
                                    // 无主：转为在野；无主武将不保留户口，位置只记 CurrentCity
                                    state = (int)PersonStateType.Unemployed;
                                    BelongCorps = null;
                                    CurrentCity.AddWildPerson(this);
                                    BelongCity = null;
                                }
                            }
                            else
                            {
                                if (BelongForce != null && !BelongForce.BeCaptiveList.Contains(this))
                                    BelongForce.BeCaptiveList.Add(this);
                                if (!CurrentCity.captiveList.Contains(this))
                                    CurrentCity.captiveList.Add(this);
                            }
                        }
                        break;
                    // 未登场
                    case PersonStateType.Invalid:
                        BelongCorps = null;
                        // BelongForce 派生自 BelongCorps，随军团一并清空
                        break;
                    // 未发现
                    case PersonStateType.Invisible:
                        BelongCorps = null;
                        // BelongForce 派生自 BelongCorps，随军团一并清空
                        if (CurrentCity != null)
                            CurrentCity.AddInvisiblePerson(this);
                        else if (BelongCity != null)
                        {
                            CurrentCity = BelongCity;
                            BelongCity = null;
                            CurrentCity.AddInvisiblePerson(this);
                        }
                        else
                        {
                            // 同上：只补都市，避免落到没有主城的关港里走不出来
                            CurrentCity = RandomCity(scenario);
                            if (CurrentCity != null)
                                CurrentCity.AddInvisiblePerson(this);
                            else
                                state = (int)PersonStateType.Invalid;
                        }
                        break;
                    // 死亡
                    case PersonStateType.Dead:
                        BelongCorps = null;
                        // BelongForce 派生自 BelongCorps，随军团一并清空
                        break;
                }
            }

            // 处理父亲
            if (Father != null)
                Father.sonList.Add(this);

            if (Mother != null)
                Mother.sonList.Add(this);

            OnPersonAgeUpdate(scenario);

            spearLv.Update();
            halberdLv.Update();
            crossbowLv.Update();
            rideLv.Update();
            waterLv.Update();
            machineLv.Update();

            // 直接写字段而不是走 setter：剧本准备阶段末尾已经调过 InitPersonActions，
            // 这里再触发一次只会让几千名武将各多跑一遍装配（见 Official 属性的重建说明）
            if (mOfficial == null)
                mOfficial = scenario.CommonData.Officials[0];

            Official.OnPersonAdd(this);

            if (Level == null)
                Level = scenario.CommonData.PersonLevels[0];

            // 【在途武将表】读档后按任务重建（对应 Open311 actors_ 的派生重建）。
            // 这张表不参与序列化 —— 它是"从每个人的 missionType 派生"的运行期索引，
            // 存盘再读回来只需重扫一遍即可，避免存档里多一份需要维护的冗余数据。
            // 非法武将（state = 0）不进在途表：它有 missionType 也只是脏数据，
            // 进去了会被回合结束的遍历当成"有任务待推进"反复处理。
            if (missionType != 0 && IsAlive && !IsDead && HasValidState)
                scenario.RegisterActor(this);
        }

        /// <summary>
        /// 校验并修正武将的势力/军团与所属城市之间的归属一致性。
        /// 规则2:隶属势力的武将(主公/都督/太守/一般),其所属军团必须是所属势力下的军团,
        /// 并且必须同时拥有隶属城市与所在城市。
        /// 存档中一旦出现"武将归属 A 势力,却待在 B 势力的城池、或顶着 B 势力的军团"的情况,
        /// 这里统一以所属城市的归属为准纠正,并输出错误日志便于定位数据错乱的来源。
        /// </summary>
        private void CheckBelongConsistency()
        {
            // 没有隶属城市时无从比对,直接跳过
            if (BelongCity == null)
                return;

            // 势力与军团都与所属城市一致,属于正常情况
            if (BelongForce == BelongCity.BelongForce && BelongCorps == BelongCity.BelongCorps)
                return;

            Sango.Log.Error($"[{Id}]{Name}归属force:{BelongForce?.Name} corps:{BelongCorps?.Name}, 但在city[{BelongCity?.Name}] force:{BelongCity.BelongForce?.Name} corps:{BelongCity.BelongCorps?.Name}");
            // 【修复】放开自动修正：读档 / 运行期发现归属与所属城不一致时以城为准校正，
            // 避免脏数据随随机移动 / 登庸 / 内政链路继续传播（原先只报错不修）。
            // 势力由军团派生（Open311: Person::get_force_id = district_->force_），只改军团即可。
            BelongCorps = BelongCity.BelongCorps;
        }

        public override void OnScenarioSave(Scenario scenario)
        {
            BelongForceId = BelongForce?.Id ?? 0;
            BelongCorpsId = BelongCorps?.Id ?? 0;
            BelongCityId = BelongCity?.Id ?? 0;
            CurrentCityId = CurrentCity?.Id ?? 0;
            BelongTroopId = mBelongTroop?.Id ?? 0;
            PersonalityId = mPersonality?.Id ?? 0;
            ArgumentationId = mArgumentation?.Id ?? 0;

            // 只存 id 的对象引用：把当前对象回写成数值（原来是 Id2ObjConverter 在写 JSON 时自动完成）
            OfficialId = Official?.Id ?? 0;
            LevelId = Level?.Id ?? 0;
            EquippedWeaponId = EquippedWeapon?.Id ?? 0;
            EquippedHorseId = EquippedHorse?.Id ?? 0;
            EquippedArmorId = EquippedArmor?.Id ?? 0;
            EquippedTreasureId = EquippedTreasure?.Id ?? 0;
            workingBuildingId = workingBuilding?.Id ?? 0;

            FatherId = Father?.Id ?? 0;
            MotherId = Mother?.Id ?? 0;
            BrotherId = Brother?.Id ?? 0;

            SpouseListId = SpouseList?.ToArray() ?? null;
            LikePersonListId = LikePersonList?.ToArray() ?? null;
            HatePersonListId = HatePersonList?.ToArray() ?? null;
            // FeatureList 只装自带特技（装备附加的在 extra_feature_list 里且标了 JsonIgnore），
            // 所以这里直接导出即可，不需要再按来源过滤
            FeatureListId = FeatureList?.ToArray() ?? null;
        }

        public override void Init(Scenario scenario)
        {
            base.Init(scenario);

            if (Brother != null)
            {
                if (Brother == this)
                {
                    BrotherList.Sort(SangoObject.Compare);

                }
                else
                {
                    BrotherList = Brother.BrotherList;
                }
            }

            //if (IsPrisoner && mBelongTroop == null)
            //{
            //    if (CurrentCity.IsSameForce(this))
            //    {
            //        if (BelongForce != null)
            //        {
            //            BelongForce.BeCaptiveList.Remove(this);
            //            state = (int)PersonStateType.Normal;
            //            CurrentCity.allPersons.Remove(this);
            //            CurrentCity.allPersons.Add(this);
            //            CurrentCity.freePersons.Remove(this);
            //            CurrentCity.freePersons.Add(this);
            //        }
            //        else
            //        {
            //            state = (int)PersonStateType.Unemployed;
            //            CurrentCity.wildPersons.Remove(this);
            //            CurrentCity.wildPersons.Add(this);
            //        }
            //        CurrentCity.captiveList.Remove(this);
            //    }
            //}
        }

        public override bool OnYearStart(Scenario scenario)
        {
            if (IsDead) return true;

            OnPersonAgeUpdate(scenario);

            if (state == (int)PersonStateType.Invalid)
            {
                if (scenario.Variables.allowInvalidPersonValidWhenYearPass)
                {
                    //出场年
                    if (appearance > 0 && appearance <= scenario.Info.year)
                    {
                        state = (int)PersonStateType.Invisible;

                        City city = null;
                        if (birthplace > 0)
                        {
                            Province prov = scenario.CommonData.Provinces[birthplace];
                            city = prov.RandomBelongCity(scenario);
                        }

                        if (city == null)
                            city = scenario.citySet.RandomGet();

                        // 这里要处理登场城池
                        city.AddInvisiblePerson(this);
                        CurrentCity = city;
                    }
                }
            }
            else
            {
                if (IsWild && sonList != null)
                {
                    // 【性能】原 ForEach(lambda) 捕获 this / scenario，改为按下标遍历。
                    for (int si = 0; si < sonList.Count; si++)
                    {
                        Person x = sonList[si];
                        if (x == null)
                            continue;
                        if (x.state == (int)PersonStateType.Invalid)
                        {
                            if (x.Age >= 16 && !PersonLifeCycle.ShouldDeferCustomAppearance(scenario, x))
                            {
                                // 【修复】父亲没有所在城市时依次回退到所属城/随机城，
                                // 避免儿子登场后 CurrentCity 为空（会在回合结束的随机移动中空引用）；
                                // 登记名单应加入儿子 x，原代码误加了父亲 this。
                                City sonCity = CurrentCity;
                                if (sonCity == null)
                                {
                                    if (BelongCity != null)
                                        sonCity = BelongCity;
                                    else
                                        sonCity = scenario.citySet.RandomGet();
                                }
                                x.CurrentCity = sonCity;
                                x.state = (int)PersonStateType.Invisible;
                                sonCity.AddInvisiblePerson(x);
                            }
                        }
                    }
                }
            }

            return base.OnYearStart(scenario);
        }

        /// <summary>
        /// 沿城市邻接图走一站（对应 Open311 的 get_next_city_id + person_set_location_building_id）。
        ///
        /// 每回合只推进一个领接城，抵达终点才返回 true。移动耗时因此等于城间邻接步数，
        /// 与原版"一站 = 一回合"的口径一致。
        /// </summary>
        /// <param name="dest">最终目的地（可以是港口/关隘，内部归一到所属都市）</param>
        /// <param name="scenario">当前剧本</param>
        /// <returns>是否已抵达终点</returns>
        public bool DoMove(City dest, Scenario scenario)
        {
            if (dest == null)
                return true;

            City target = dest.BelongCity == null ? dest : dest.BelongCity;
            if (CurrentCity == null)
                return true;
            City currentCity = CurrentCity.BelongCity == null ? CurrentCity : CurrentCity.BelongCity;

            // 已经在目的地
            if (target == currentCity)
                return true;

            // 找到最短移动路径
            List<City> path = scenario.FindShortestPath(currentCity, target);
            if (path == null || path.Count <= 1)
            {
                // 路网不连通（数据异常）：视为抵达，由调用方迁户口兜底，
                // 避免任务永久悬挂把武将锁死在"移动中"
                Sango.Log.Error($"*{Name} 找不到 {currentCity.Name} -> {target.Name} 的路径，已强制结束移动");
                return true;
            }

            City next = path[1];

            // 【防止"原地踏步"死循环】
            //
            // 上面把起点归一化到了主城：人若停在关隘/港口 G（G.BelongCity = A），
            // currentCity 就变成了 A，路径从 A 起算。若 A→B 的最短路恰好要经过 G，
            // path[1] 就是 G —— 而人**本来就在 G**，ChangeCurrentCity(G) 等于没动，
            // 下一回合起点又归一化成 A、又算出 path[1] = G …… 永远停在原地。
            // 玩家反馈的"出使回来走到隔壁城就再也回不去"即此。
            //
            // 处理：跳过这一站；实在没法推进就当作抵达，交给调用方迁户口兜底，
            // 宁可少走一站也不能让任务永久悬挂。
            if (next == CurrentCity)
            {
                if (path.Count > 2)
                    next = path[2];
                else
                {
                    Sango.Log.Warning($"*{Name} 移动路径在 {CurrentCity.Name} 原地打转，已强制结束移动");
                    return true;
                }
            }

            ChangeCurrentCity(next);

            // 抵达判定：
            //   · next 就是目标都市；
            //   · 或 next 是目标的子城（港口/关隘挂在目标都市名下）—— 同样视为抵达，
            //     否则 dest（子城）与 target（都市）永不相等，人会停在子城出不来。
            // 注意比较的是 target 而不是 dest：
            // 目的地若是港口/关隘，dest 与都市永不相等，会导致永远无法抵达。
            if (next == target || (next.BelongCity != null && next.BelongCity == target))
                return true;

            return false;
        }

        public void UpdateMission(Scenario scenario)
        {
            if (missionType == 0) return;

            switch (missionType)
            {
                case (int)MissionType.PersonReturn:
                    {
                        City dest = scenario.citySet.Get(missionTarget);

                        // 目的地失效（被攻陷 / Id 越界 / 无势力）：改回出发城，没有出发城则取消任务。
                        // 原版对应 get_next_city_id 返回 -1 时的 person_reset_order。
                        if (dest == null || !this.IsSameForce(dest))
                        {
                            if (BelongCity != null && BelongCity != dest)
                            {
                                SetMission(MissionType.PersonReturn, BelongCity);
                            }
                            else
                            {
                                // 出发城也没了（城陷/势力灭亡）：不在这里"以城市为准"改势力
                                // —— 出发城可能已属敌方，用城校正会把己方武将瞬间改成敌方。
                                // 交给 ReturnHome 改去本势力都城，找不到则清任务由巡检安置。
                                //
                                // 【级别】这是**正常改道**，不是异常：城陷后返程改去都城属于预期流程
                                // （与 PersonStateSystem.ReturnHome 的同款日志保持一致，那边也是 Info）。
                                // 用 Warning 会让"城陷"这种常态事件在控制台标黄，掩盖真正的问题。
                                Sango.Log.Info($"*{Name} 的返程目的失效且无出发城，改去本势力都城");
                                PersonStateSystem.ReturnHome(this);
                            }
                            return;
                        }

                        if (DoMove(dest, scenario))
                        {
                            ClearMission();
                            dest.OnPersonReturnCity(this);
                        }
                    }
                    break;
                case (int)MissionType.PersonRecruitPerson:
                    {
                        Person dest_person = scenario.personSet.Get(missionTarget);
                        City dest = scenario.citySet.Get(missionParams1);

                        // 目标已消失（被登走 / 数据异常）时直接归家。
                        // 旧写法会继续走 this.IsSameForce(dest_person) 与 DoMove(dest)：
                        // 前者在 dest_person 为 null 时解引用空对象，后者面对 null 目的地
                        // 会"视为抵达"，两者都会让任务异常收场。
                        //
                        // 归家统一走 SetReturnHomeMission：它在 BelongCity 为空时只清任务，
                        // 不会 SetMission(PersonReturn, null) 把 missionTarget 写成 0，
                        // 免得下一回合在 PersonReturn 分支里靠 citySet.Get(0) 兜底。
                        if (dest_person == null || dest == null)
                        {
                            Sango.Log.Warning($"*[登用]{Name} 的目标{(dest_person == null ? "武将" : "所在城")}已不存在，起程返回{BelongCity?.Name ?? "无"}");
                            ReturnFromRecruitMission(missionParams2);
                            return;
                        }

                        // 【旧存档兼容】旧实现在派发时把 missionCounter 写死 100 且从不递减，
                        // 已经卡住的出使如果按 100 慢慢数，等于还要再等 100 回合。
                        // 命中这个量级就按当前距离重算一次预算，让存量卡死任务尽快收敛。
                        //
                        // 【必须打日志】这条分支只在旧存档命中，静默执行的话实测时无从分辨
                        // "重算生效"与"压根没进这个分支"，出问题只能靠猜。日志给出距离和
                        // 新预算，实测时直接数回合即可核对。
                        if (missionCounter >= 100)
                        {
                            int oldCounter = missionCounter;
                            int d = CurrentCity != null && CurrentCity != dest ? CurrentCity.Distance(dest) : 1;
                            if (d < 1) d = 1;
                            missionCounter = d * 2 + 6;
                            Sango.Log.Info($"*[登用]{Name} 旧存档任务计数器 {oldCounter} → {missionCounter}（离目标 {d} 站，最多 {missionCounter} 回合归家）");
                        }

                        // 【出使超时兜底】missionCounter 由 City.JobRecruitPerson 按
                        // "单程站数 × 2（来回）+ 6 回合余量"写入，这里每回合递减，归零强制起程归家。
                        //
                        // 为什么必须有：旧实现派发时写死 100 且此分支从不递减，一旦
                        // DoMove 因为路网改动 / 目标城消失 / 路径缓存等原因永远走不到终点，
                        // 执行武将就会永久停在"登用中"—— 既不回来、也不报成功失败，
                        // 从武将列表 / 空闲名单里彻底消失（阎柔派出去 7~8 回合不归即此）。
                        if (--missionCounter <= 0)
                        {
                            Sango.Log.Warning($"*[登用]{Name} 出使超时未抵达，强制起程返回{BelongCity?.Name ?? "无"}");
                            ReturnFromRecruitMission(missionParams2);
                            return;
                        }

                        if (BelongCorps != null && this.IsSameForce(dest_person))
                        {
                            // 已经有人招募成功
                            ReturnFromRecruitMission(missionParams2);
                            return;
                        }

                        if (DoMove(dest, scenario))
                        {
                            ClearMission();
                            CityRecruitPersonEvent te = RenderEvent.Instance.Create<CityRecruitPersonEvent>();
                            te.Init(this, dest_person);
                            RenderEvent.Instance.Add(te);
                            // 【返程以出发城为准】不要用 SetReturnHomeMission（它读 BelongCity，
                            // 出使途中户口可能已被城陷迁移 / 其它流程改写，读到目标城的概率不为零）
                            ReturnFromRecruitMission(missionParams2);
                        }
                    }
                    break;
                case (int)MissionType.PersonCreateBoat:
                    {
                        missionCounter--;
                        if (missionCounter <= 0)
                        {
                            int buildingId = missionParams1;
                            int totalValue = missionParams2;
                            ItemType itemType = scenario.GetObject<ItemType>(missionTarget);

                            // 【修复 · 永久卡任务】必须用**建筑所属城**来结算，而不是本人 BelongCity。
                            // DoJobCreateBoat 是按"本城 allPersons 中带该任务的人"来收集执行者的
                            // （City.DoJobCreateBoat 开头 people.Count == 0 会直接 return，不清任务）。
                            // 执行武将的 BelongCity 可能与派工城不一致（驻港/驻关、调动途中被改写），
                            // 一旦用错城就会 people.Count == 0 → 任务永远不结束，武将一直显示"生产船只"。
                            // 派工一定发生在建筑所属城，故以 building.BelongCity 为准。
                            Building jobBuilding = scenario.GetObject<Building>(buildingId);
                            City jobCity = (jobBuilding != null && jobBuilding.BelongCity != null)
                                ? jobBuilding.BelongCity : BelongCity;
                            if (jobCity != null)
                                jobCity.DoJobCreateBoat(itemType, buildingId, totalValue);

                            // 【兜底】无论结算是否成功，到期后本人任务必须清除，避免永久停留在任务中
                            if (missionType == (int)MissionType.PersonCreateBoat)
                                ClearMission();
                        }
                    }
                    break;
                case (int)MissionType.PersonCreateMachine:
                    {
                        missionCounter--;
                        if (missionCounter <= 0)
                        {
                            int buildingId = missionParams1;
                            int totalValue = missionParams2;
                            ItemType itemType = scenario.GetObject<ItemType>(missionTarget);

                            // 【修复 · 永久卡任务】同 PersonCreateBoat：以建筑所属城结算，
                            // 避免 BelongCity 与派工城不一致时执行武将永远清不掉任务。
                            Building jobBuilding = scenario.GetObject<Building>(buildingId);
                            City jobCity = (jobBuilding != null && jobBuilding.BelongCity != null)
                                ? jobBuilding.BelongCity : BelongCity;
                            if (jobCity != null)
                                jobCity.DoJobCreateMachine(itemType, buildingId, totalValue);

                            // 【兜底】无论结算是否成功，到期后本人任务必须清除，避免永久停留在任务中
                            if (missionType == (int)MissionType.PersonCreateMachine)
                                ClearMission();
                        }
                    }
                    break;
                case (int)MissionType.PersonResearch:
                    {
                        missionCounter--;
                        if (missionCounter <= 0)
                        {
                            ClearMission();
                        }
                    }
                    break;
                case (int)MissionType.PersonTransform:
                    {
                        // 据点间调动：走"有行程的移动"，对齐 Open311 的
                        // exec_move_command（s11_sys_person_order_personnel.cpp:66-96）：
                        //   time_cost = 两城距离，person_set_order_timer(time_cost)，
                        //   计时归零后由 on_move_timer_finished 落位。
                        City dest = scenario.citySet.Get(missionTarget);
                        if (dest == null || !dest.IsAlive || BelongForce == null || dest.BelongForce != BelongForce)
                        {
                            // 目标已失效（被攻陷 / 易主）→ 取消调动，人就留在原地
                            ClearMission();
                            break;
                        }

                        missionCounter--;
                        if (missionCounter > 0)
                            break;

                        City from = BelongCity ?? CurrentCity;
                        ClearMission();
                        PersonStateSystem.MoveToCity(this, dest, PersonChangeReason.Moved);
                        if (from != null && from != dest)
                            Sango.Log.Info($"*[人事]{Name} 由 {from.Name} 抵达 {dest.Name}");
                    }
                    break;
                case (int)MissionType.PersonStudyAbility:
                    {
                        // 能力培育：闭关 StudyTurns 旬，到期结算。
                        // 对齐 Open311 的三个 Learn* person order（person_set_order_timer(actor, 3)）。
                        // missionParams1 = 能力 Id；missionParams2 = 发起时算好的提升点数（基础能力用）。
                        missionCounter--;
                        if (missionCounter > 0)
                            break;

                        int abilityId = missionParams1;
                        int gainHint = missionParams2;
                        ClearMission();
                        AbilityStudySystem.FinishStudyMission(this, abilityId, gainHint);
                    }
                    break;
                case (int)MissionType.PersonBuild:
                    {
                        Building target = scenario.GetObject<Building>(missionTarget);
                        // 【修复 · 永久卡任务】除"目标失效 / 完工"外，还要校验本人是否仍在该建筑的
                        // 建造名单里：Building.OnForceTurnStart 会把户口 / 势力 / 军团与建筑不一致的
                        // 建造者从 Builder 摘除，存量存档里已经出现过"被摘除但仍持有 PersonBuild 任务"
                        // 的武将（目标一直在建，任务永远清不掉 → 一直显示"建造"）。
                        // 不在建造名单里就说明这个任务已经失去执行者身份，直接清掉。
                        if (target == null || !target.IsAlive || !target.IsSameForce(this)
                            || (target.isComplate && !target.isUpgrading)
                            || target.Builder == null
                            || !target.Builder.Contains(this))
                        {
                            ClearMission();
                        }
                    }
                    break;
                case (int)MissionType.PersonWork:
                    {
                        // 【自愈 · 永久卡任务】PersonWork 是旧版遗留的"工作"任务，
                        // 当前版本已没有任何派发入口 —— 实际的工作关系由 BuildingWorking
                        // 通过 person.workingBuilding 维护，不经过 mission。
                        // 旧存档 / 外部脚本若残留该任务，本方法原本没有对应分支，
                        // missionType 就永远不会清零，武将会永久停在"工作中"。
                        // 这里直接清掉任务，交由归属巡检 / 空闲名单重新接管。
                        Sango.Log.Warning($"*[工作]{Name} 残留旧版 PersonWork 任务，已自动清除");
                        ClearMission();
                    }
                    break;
                case (int)MissionType.PersonDiplomacy:
                    {
                        if (missionParams2 == (int)DiplomacyActionType.Exchange && missionParams3 > 0)
                        {
                            // 迁城、城陷后不能改扣另一座城的钱。
                            if (BelongCity == null || BelongCity.BelongForce != BelongForce
                                || (exchangePaymentCityId.HasValue && exchangePaymentCityId != BelongCity.Id))
                            {
                                SetReturnHomeMission();
                                return;
                            }
                            if (!exchangePaymentCityId.HasValue)
                            {
                                // 旧档在途任务只迁移一次。原 AI 预扣的赎金先退回，之后统一按成交结算。
                                exchangePaymentCityId = BelongCity.Id;
                                if (!IsPlayer)
                                    BelongCity.gold += missionParams3;
                            }
                        }
                        City targetCity = scenario.citySet.Get(missionTarget);
                        if (DoMove(targetCity, scenario))
                        {
                            // 执行外交行动
                            Force receiverForce = scenario.forceSet.Get(missionParams1);
                            if (receiverForce == null || !receiverForce.IsAlive || receiverForce.CapitalCity != targetCity)
                            {
                                // 完成任务，返回原城市
                                SetReturnHomeMission();
                                return;
                            }
                            DiplomacyActionType actionType = (DiplomacyActionType)missionParams2;
                            if (this.IsPlayer || receiverForce.IsPlayer)
                            {
                                Sango.Render.DiplomacyEvent diplomacyEvent = RenderEvent.Instance.Create<Sango.Render.DiplomacyEvent>();
                                // 任务参数约定：p4 = 索要/赎回的俘虏 Id，p5 = 交换时我方交还的俘虏 Id
                                diplomacyEvent.Init(this, actionType, receiverForce, targetCity, missionParams3, missionParams4, missionParams5);
                                RenderEvent.Instance.Add(diplomacyEvent);
                            }
                            else
                            {
                                // AI 之间同样带上俘虏参数，确保结算释放的是当初约定的俘虏而不是重新按默认值挑选
                                GameSystem.GetSystem<DiplomacyManager>().ExecuteDiplomacyMission(this, actionType, receiverForce, missionParams3, missionParams4, missionParams5);
                            }

                            // 完成任务，返回原城市
                            SetReturnHomeMission();
                        }
                    }
                    break;
                case (int)MissionType.PersonCityStrategy:
                    {
                        // 任务参数约定（与 CityStrategyManager.Dispatch 一一对应）：
                        // missionTarget = 目标据点城市 Id；p1 = 发起势力 Id；p2 = CityStrategyType；
                        // p3/p4 = 二虎竞食的两个目标势力 Id；流言只用 p3（目标势力 Id），p4 恒为 0
                        City targetCity = scenario.citySet.Get(missionTarget);
                        Force senderForce = scenario.forceSet.Get(missionParams1);

                        // 目标据点或发起势力已经消失时不再移动，直接起程归家。
                        // 这里必须先判空再 DoMove：DoMove 会直接解引用 dest.BelongCity
                        if (targetCity == null || senderForce == null || !senderForce.IsAlive)
                        {
                            SetReturnHomeMission();
                            return;
                        }

                        if (DoMove(targetCity, scenario))
                        {
                            CityStrategyResult result = GameSystem.GetSystem<CityStrategyManager>()
                                .ExecuteMission(this, (CityStrategyType)missionParams2, targetCity, senderForce, missionParams3, missionParams4);

                            // 唯独"失败被捕"不返程：City.AddCaptive 已把本将挂成 targetCity 的囚犯并把
                            // BelongCity 置空，此时再挂返程既会在 missionTarget.Id 上空引用，
                            // 俘虏也不该自己走回己营——留在敌城俘虏名单里等处置。
                            // 其余三态（含"君主豁免导致降级为普通失败"）一律起程返回出发城。
                            if (result != CityStrategyResult.FailedCaptured)
                                SetReturnHomeMission();
                        }
                    }
                    break;
            }
        }
        /// <summary>
        /// 完整任务参数版本：供外交俘虏交换额外记录交还俘虏 Id（p5）。
        /// </summary>
        /// <param name="missionType">任务类型</param>
        /// <param name="missionTarget">任务目标对象</param>
        /// <param name="missionCounter">任务计数（外交为路途天数）</param>
        /// <param name="p1">参数1（外交：接收方势力 Id）</param>
        /// <param name="p2">参数2（外交：行动类型）</param>
        /// <param name="p3">参数3（外交：资源值）</param>
        /// <param name="p4">参数4（外交：索要/赎回的俘虏 Id）</param>
        /// <param name="p5">参数5（外交：交还的俘虏 Id）</param>
        public void SetMission(MissionType missionType, SangoObject missionTarget, int missionCounter, int p1, int p2, int p3, int p4, int p5)
        {
            SetMissionInternal(missionType, missionTarget, missionCounter, p1, p2, p3, p4, p5);
        }

        public void SetMission(MissionType missionType, SangoObject missionTarget, int missionCounter, int p1, int p2, int p3, int p4)
        {
            SetMissionInternal(missionType, missionTarget, missionCounter, p1, p2, p3, p4, 0);
        }

        public void SetMission(MissionType missionType, SangoObject missionTarget, int missionCounter, int p1, int p2, int p3)
        {
            SetMissionInternal(missionType, missionTarget, missionCounter, p1, p2, p3, 0);
        }

        public void SetMission(MissionType missionType, SangoObject missionTarget, int missionCounter, int p1, int p2)
        {
            SetMissionInternal(missionType, missionTarget, missionCounter, p1, p2, 0, 0);
        }

        public void SetMission(MissionType missionType, SangoObject missionTarget, int missionCounter, int p1)
        {
            SetMissionInternal(missionType, missionTarget, missionCounter, p1, 0, 0, 0);
        }

        public void SetMission(MissionType missionType, SangoObject missionTarget, int missionCounter)
        {
            SetMissionInternal(missionType, missionTarget, missionCounter, 0, 0, 0, 0);
        }

        public void SetMission(MissionType missionType, SangoObject missionTarget)
        {
            SetMissionInternal(missionType, missionTarget, 0, 0, 0, 0, 0);
        }

        /// <summary>
        /// 任务下发的唯一实现：写字段 -> 同步"在途武将表"。
        ///
        /// 对应 Open311 的 person_change_order（末尾 set_actor）。
        /// 收口到一处是为了保证"有任务 = 在在途表里"这条不变式不会被某个重载漏掉。
        /// </summary>
        private void SetMissionInternal(MissionType missionType, SangoObject missionTarget, int missionCounter, int p1, int p2, int p3, int p4, int p5 = 0)
        {
            this.missionType = (int)missionType;
            this.missionTarget = missionTarget != null ? missionTarget.Id : 0;
            this.missionCounter = missionCounter;
            this.missionParams1 = p1;
            this.missionParams2 = p2;
            this.missionParams3 = p3;
            this.missionParams4 = p4;
            this.missionParams5 = p5;
            exchangePaymentCityId = missionType == MissionType.PersonDiplomacy
                && p2 == (int)DiplomacyActionType.Exchange && p3 > 0 ? BelongCity?.Id : null;
            NotifyMissionChanged();
        }

        public void ClearMission()
        {
            this.missionType = 0;
            this.missionTarget = 0;
            this.missionCounter = 0;
            this.missionParams1 = 0;
            this.missionParams2 = 0;
            this.missionParams3 = 0;
            this.missionParams4 = 0;
            this.missionParams5 = 0;
            exchangePaymentCityId = null;
            NotifyMissionChanged();
        }

        /// <summary>
        /// 任务变更后同步"在途武将表"（对应 Open311 的 set_actor / 摘除）。
        /// 有任务就登记、无任务就移除；Scenario 未就绪时静默跳过
        /// （编辑器/单测里会直接改任务，没有全局剧本上下文）。
        /// </summary>
        private void NotifyMissionChanged()
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return;

            if (missionType != 0)
                scenario.RegisterActor(this);
            else
                scenario.UnregisterActor(this);

            // 【势力任务队列】登庸界面等需要按势力快速查询"谁在执行任务 / 谁已被派去登庸"。
            // 任务挂上 / 清除是唯一的状态切换点，在这里同步维护，
            // 避免各查询点各自遍历全势力名册（O(城×人)）。
            Force force = BelongForce;
            if (force != null)
            {
                if (missionType != 0)
                    force.RegisterMissionPerson(this);
                else
                    force.UnregisterMissionPerson(this);
            }
        }

        /// <summary>
        /// 城市计略（流言 / 二虎竞食）事毕归家的收尾：挂上返程行军任务，按来路逐回合走回归属城。
        /// 耗时口径：城间行程按单程计（<see cref="City.Distance"/> 的邻接步数，面板折算成 步数×10 日），
        /// 去程与返程各占一份，所以单程 d 座城的一趟出使共占用 2d 个回合：到家发生在派遣后的第 2d-1 回合末，
        /// 第 2d 回合本势力回合开始时就能再派活。待命名单不需要在这里手工补 —— 0.2.6 起
        /// <see cref="Force.OnForceTurnStart"/> 把 <c>UpdateTurnInfo</c>（内含各城 <see cref="City.OnForceTurnStart"/>
        /// 重建 freePersons）排在武将循环之后，而 <c>ActionOver</c> 正是在武将循环里复位的，
        /// 所以"上一回合末刚恢复空闲"的武将会在同一回合被收进名单（作者修复"武将要 2 回合后才能再动"的改法）。
        /// 只给新增的计略分支用：外交仍沿用作者原本写在 <c>UpdateMission</c> 里的
        /// <c>SetMission(PersonReturn, BelongCity)</c>，不在这里改写既有指令。
        /// 归属城缺失时只清任务，绝不 <c>SetMission(PersonReturn, null)</c>：
        /// 该重载直接解引用 missionTarget，而使者被俘时 City.AddCaptive 已把 BelongCity 置空。
        /// 判空退化为清任务的写法沿用 PersonReturn 自身的失效保护（见 UpdateMission 的 PersonReturn 分支）。
        /// </summary>
        public void SetReturnHomeMission()
        {
            City homeCity = BelongCity;
            if (homeCity == null
                || homeCity.BelongForce != BelongForce
                || (CurrentCity != null && !PersonStateSystem.IsCityReachable(CurrentCity, homeCity)))
            {
                PersonStateSystem.ReturnHome(this);
                return;
            }

            if (CurrentCity == homeCity)
            {
                ClearMission();
                return;
            }

            SetMission(MissionType.PersonReturn, homeCity);
        }

        /// <summary>
        /// 出使任务收尾：优先返回**出发城**，而不是当前户口城。
        ///
        /// 【为什么要单独记出发城】<see cref="City.JobRecruitPerson"/> 派发任务时，
        /// 户口（BelongCity）就是出发城；但出使途中可能发生城陷迁移 / 户口被其它流程改写，
        /// 收尾时再读 BelongCity 就可能把人送回目标城（甚至敌城）——
        /// 这正是"出去登庸回不来、反而卡在目标城"的成因之一。
        /// 因此派发时把出发城 Id 写进 missionParams2，返程一律以它为准；
        /// 只有出发城已失效（易主 / 不存在）时才回退到 <see cref="SetReturnHomeMission"/>。
        /// </summary>
        /// <param name="departCityId">出发城 Id（missionParams2，旧存档为 0）</param>
        void ReturnFromRecruitMission(int departCityId)
        {
            if (departCityId > 0)
            {
                Scenario scenario = Scenario.Cur;
                City depart = scenario != null && scenario.citySet != null
                    ? scenario.citySet.Get(departCityId) : null;

                // 出发城仍属于本势力才回得去；否则（城已失守）退回"回家"口径
                if (depart != null && depart.BelongForce != null && depart.BelongForce == BelongForce)
                {
                    SetMission(MissionType.PersonReturn, depart);
                    return;
                }
            }

            SetReturnHomeMission();
        }

        /// <summary>
        /// 在职武将归属自愈：在籍武将不允许"零任务地停在别的城"。
        ///
        /// 【不变式】
        /// 在职（有势力、身份合法、非在野 / 未发现 / 俘虏、不在部队）
        /// 且 <c>CurrentCity != BelongCity</c> 时，必须持有任务；
        /// 没有任务就补一条 <see cref="MissionType.PersonReturn"/>。
        /// 没有归属城（BelongCity 为空）时回主公城 <see cref="Force.CapitalCity"/>。
        ///
        /// 【为什么必须有】
        /// <see cref="ClearMission"/> 是所有任务的唯一出口，但多条路径"清完就不再补"：
        ///   · City.OnFall 的迁城前置检查失败（City.cs:2645-2648）清完直接 return；
        ///   · 旧版 PersonStateSystem.ReturnHome 只清任务（历史存档里已有一批被冻结的人）；
        ///   · SetReturnHomeMission 早先的无户口分支（现已改为 ReturnHome）。
        /// 而 missionType 归零后：actor 表不再推进他（Scenario.UpdateActors 只删不补），
        /// 归属巡检只核对"在籍名册"，也不会替他补返程 ——
        /// 于是这个人就永久停在半路，玩家看到的就是"任务 0、人不回城"。
        ///
        /// 【为什么不放在 UpdateMission 里】
        /// UpdateMission 只会被 actor 表驱动，而 actor 本身可能漏登记；
        /// OnTurnEnd 由 Scenario.TurnEnd 全量遍历（Scenario.cs:1987-1992），天然兜得住漏登记。
        ///
        /// 【为什么不用 PersonStateSystem.ReturnHome 代替】
        /// ReturnHome 在"无户口"时会直接下野（LeaveToWild），而这里的口径是
        /// "没城就回主公城"，不能把在职武将平白转为在野。
        /// </summary>
        private void EnsureOnDutyPersonReturns()
        {
            // 非在职：无势力 / 身份非法 / 在野 / 未发现 / 俘虏 / 已亡。
            // 在野与未发现交给下面的游荡逻辑；俘虏由关押城管理；亡者不处理。
            if (BelongForce == null || !HasValidState || IsWild || Invisible || IsPrisoner || IsDead)
                return;

            // 【俘虏兜底 · 只在户口为空时核对，正常武将零开销】
            //
            // state 可能被直写路径改坏（SetStateNormal / 招降 / 旧档恢复），此时上面的
            // IsPrisoner 失效；而俘虏的特征恰好是 "BelongCity == null + BelongCorps 仍残留"，
            // 会被下面的"户口污染修正"当成在职武将迁回主公城 —— 等于被俘一回合后自动回营
            // （实测日志：冯胜被钟会俘虏后立刻自愈回许昌）。
            //
            // 【为什么不放在方法开头无条件判定】
            // 本方法由 Scenario.TurnEnd 对**全体武将**逐个调用，captiveList / BeCaptiveList
            // 都是 List，Contains 是 O(俘虏数)。正常在职武将（BelongCity != null）占了 99%，
            // 无条件判定等于每回合凭空多出几十万次比较。
            // 这里先用一次 null 判断把范围收窄到"户口为空的极少数人"，再核对关押名单，
            // 正常武将的额外开销只有一个引用比较。
            if (BelongCity == null)
            {
                if (CurrentCity != null && CurrentCity.captiveList != null
                    && CurrentCity.captiveList.Contains(this))
                    return;
                if (BelongForce.BeCaptiveList != null && BelongForce.BeCaptiveList.Contains(this))
                    return;
            }

            // 在部队里：位置由部队负责，随军出征不算"掉队"
            if (mBelongTroop != null)
                return;

            // 【君主的户口锚点修正】
            // state 是 Governor、但"当前所属势力的主公"不是他 —— 只有一种可能：
            // 户口（BelongCity→BelongCorps→BelongForce）被污染到了别的势力。
            // 此时若不做修正，下面所有以 BelongForce 为准的判断全都在错误的势力上做：
            //   · Force.CapitalCity 取回污染城 → 归属自愈自锁；
            //   · 读档时 Person.OnScenarioPrepare 按户口的势力去核对 Governor，
            //     核对不上就把身份降成一般武将（就是玩家看到的"身份变成一般"）。
            // 这里用 forceSet.Governor 这个不受户口影响的锚点把人拉回本势力据点。
            if (state == (int)PersonStateType.Governor
                && BelongForce != null
                && BelongForce.mGovernor != this)
            {
                Force ownerForce = FindForceByGovernorId(Scenario.Cur, Id);
                if (ownerForce != null && ownerForce != BelongForce)
                {
                    City home = FindHomeCityOfForce(ownerForce, BelongCorps);
                    if (home != null)
                    {
                        Sango.Log.Error($"*[归属自愈]{Name} 记录为 {ownerForce.Name} 的君主，"
                            + $"户口却挂在 {BelongCity?.Name ?? "无"}（{BelongForce.Name}），已迁往 {home.Name}");
                        ChangeBelongCity(home);
                    }
                }
            }

            // 已有任务：仍在本流程内，由各自的超时 / 失效兜底负责，这里不抢
            if (missionType != (int)MissionType.None)
                return;

            City dest = BelongCity;

            // 归属城已失效（无主 / 已易主）时不能往那儿送：
            //   · 回敌城 → 到达时 Enter 会把户口迁进敌方城池；
            //   · 回无主城 → Enter 的 "city.BelongForce == null 即下野" 分支
            //     （PersonStateSystem.cs:137-142）会把他平白转成在野。
            // 两种情况都改去主公城。
            if (dest == null || dest.BelongForce != BelongForce)
                dest = BelongForce.CapitalCity;

            // 【君主自锁：不能用他自己的户口当"主公城"锚点】
            // Force.CapitalCity 派生自 mGovernor.BelongCity（Force.cs:174）。
            // 君主本人的户口一旦被污染成敌方城，上面那行会取回同一个敌城，
            // 于是 dest == BelongCity == CurrentCity → 下面直接 return，
            // 归属自愈永远不触发 —— 玩家看到的就是"回来卡在别的城市，怎么都不会回家"。
            // 这里改用"遍历 citySet 找本势力据点"这个不依赖 mGovernor 的锚点。
            if (dest != null && dest.BelongForce != BelongForce && BelongForce.mGovernor == this)
                dest = FindHomeCityOfForce(BelongForce, BelongCorps);

            // 连主公城都没有：势力正在灭亡，交给灭亡 / 下野流程，不在这里造任务
            if (dest == null)
                return;

            // 【户口污染修正】户口挂在非本势力城时，光挂返程任务是不够的：
            // 到达 dest 后 Enter 才会迁移户口，而这一路上他随时可能被别的流程处置。
            // 这里先本势力据点迁一次户口（原版 person_change_district 的口径），
            // 再由下面的返程任务把人走回来。
            if (BelongCity == null || BelongCity.BelongForce != BelongForce)
            {
                string message = $"*[归属自愈]{Name} 户口挂在 {BelongCity?.Name ?? "无"}"
                    + $"（{BelongCity?.BelongForce?.Name ?? "无主"}），不属于本势力 {BelongForce.Name}，已迁往 {dest.Name}";

                // 【消除误报】在途武将（返程 / 出使 / 移动）的户口城被攻陷后，
                // 户口与势力天然不一致，这是城陷后的正常改道，不是数据污染；
                // 与 UpdateMission 的改道日志保持同一级别（Info），避免控制台标红。
                // 只有"无任务却挂着敌城户口"才是真正需要排查的脏数据，继续用 Error。
                if (missionType != 0)
                    Sango.Log.Info(message + "（在途改道）");
                else
                    Sango.Log.Error(message);

                ChangeBelongCity(dest);
            }

            // 人已经在归属城：正常在岗
            if (CurrentCity == dest && BelongCity == dest)
                return;

            Sango.Log.Warning($"*[归属自愈]{Name} 无任务却停在 {CurrentCity?.Name ?? "无"}（归属 {BelongCity?.Name ?? "无"}），已重新挂返程 -> {dest.Name}");
            SetMission(MissionType.PersonReturn, dest);
        }

        /// <summary>
        /// 按势力主公 Id 反查 Force —— 读档身份纠错用的**权威锚点**。
        ///
        /// 【为什么不用 Person.BelongForce】身份降级的根因就是"BelongForce 派生自 BelongCity"，
        /// 户口一旦被污染，BelongForce 也跟着错。Force.Governor 是存档里的原始 int 字段
        /// （对应 Open311 的 force.governor_id_），不受户口影响，因此可以作为纠错基准。
        /// </summary>
        /// <param name="scenario">当前剧本</param>
        /// <param name="governorId">待查的君主 Id</param>
        /// <returns>把该武将记为君主的势力；没有则 null</returns>
        static Force FindForceByGovernorId(Scenario scenario, int governorId)
        {
            if (scenario == null || scenario.forceSet == null || governorId <= 0)
                return null;

            Force found = null;
            // 【性能】原 ForEach(lambda) 捕获 governorId / found，改为按下标遍历；命中即 break。
            Force[] forceArray = scenario.forceSet.objects;
            for (int i = 1; i < forceArray.Length; i++)
            {
                Force f = forceArray[i];
                if (f == null)
                    continue;
                // 这里**不能**用 Force.IsAlive 过滤：IsAlive 依赖 mGovernor（Force.cs:138），
                // 而读档时 Force 的 mGovernor 未必已经解析完，会把存活势力全判成已灭亡，
                // 导致本方法恒返回 null、纠错失效。Governor 是 [JsonProperty] 的 int，
                // 反序列化阶段就已就绪，用它做锚点才是可靠的。
                if (f.Governor == governorId)
                {
                    found = f;
                    break;
                }
            }
            return found;
        }

        /// <summary>
        /// 判断势力名下是否还有任何据点（实时遍历 citySet）。
        ///
        /// 【为什么不用 Force.HasCity】它读的是 CityCount / CityBaseCount 缓存字段，
        /// 这两个值在 <see cref="OnScenarioPrepare"/> 阶段还没重算，不可信。
        /// 【为什么不用 Force.IsAlive】isAlive 是私有字段、不参与序列化，读档后恒为 false，
        /// 会把活着的势力全判成已灭亡。
        /// </summary>
        /// <param name="scenario">当前剧本</param>
        /// <param name="force">待查势力</param>
        /// <returns>该势力名下至少还有一座据点时为 true</returns>
        static bool HasAnyCityOfForce(Scenario scenario, Force force)
        {
            if (scenario == null || force == null || scenario.citySet == null)
                return false;

            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city != null && city.BelongForce == force)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 找本势力的一座可用据点，作为"户口被污染 / 主公城失效"时的落点。
        ///
        /// 【为什么不用 Force.CapitalCity】<c>CapitalCity => mGovernor?.BelongCity</c>
        /// （Force.cs:174）—— 君主自己的户口被污染时，这个属性会把污染城原样返回，
        /// 于是"归属自愈"算出的目标还是那座敌城，形成自锁。
        /// 这里改为遍历 citySet、按<b>城的势力归属</b>筛，不依赖 mGovernor。
        ///
        /// 优先级：指定军团下的都市 → 本势力任意都市 → 本势力任意关港（原版 service 允许关港）。
        /// </summary>
        /// <param name="force">目标势力</param>
        /// <param name="preferCorps">优先取该军团下的城（君主迁都时用它保住"君主 ∈ 第1军团"）</param>
        /// <returns>可用据点；没有则 null</returns>
        static City FindHomeCityOfForce(Force force, Corps preferCorps)
        {
            Scenario scenario = Scenario.Cur;
            if (force == null || scenario == null || scenario.citySet == null || scenario.citySet.Count == 0)
                return null;

            City prefer = null;       // 指定军团下的都市
            City sameForce = null;    // 本势力任意都市
            City subCity = null;      // 本势力关隘 / 港口（兜底）

            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive)
                    continue;
                if (city.BelongForce != force)
                    continue;

                if (!city.IsCity())
                {
                    if (subCity == null)
                        subCity = city;
                    continue;
                }

                if (prefer == null && preferCorps != null && city.BelongCorps == preferCorps)
                    prefer = city;
                if (sameForce == null)
                    sameForce = city;
            }

            return prefer != null ? prefer : (sameForce != null ? sameForce : subCity);
        }

        public override bool OnTurnStart(Scenario scenario)
        {
            // 伤病恢复：每回合（旬）结算一次，据点内休养才会好转（规则见 PersonInjury）
            PersonInjury.TryRecover(this);

            // 【在野武将的计时推进】禁止仕官 / 求仕婉拒冷却必须每回合衰减。
            //
            // OnForceTurnStart 只会被 Force 按"BelongForce == 本势力"逐人调用
            // （Force.cs 的 personSet 遍历带 `c.BelongForce == this` 过滤），
            // 在野武将（BelongForce == null）永远不会走到那里。
            // 于是登用失败挂上的 BanTimer 对在野武将只写不减：
            //   一次失败就相当于"永久禁止仕官本势力"，人材府 / 手动登用都会被这里拦住，
            //   武将会一直卡在在野。这里给无势力武将补上同一套月度衰减。
            if (BelongForce == null)
            {
                if (BanTimer > 0)
                {
                    BanTimer--;
                    if (BanTimer <= 0)
                        BannedKunshuId = -1;
                }

                if (seekOfficeCooldownTimer > 0)
                {
                    seekOfficeCooldownTimer--;
                    if (seekOfficeCooldownTimer <= 0)
                        seekOfficeCooldownForceId = -1;
                }
            }

            if (state == (int)PersonStateType.Invalid)
            {
                if (scenario.Variables.allowInvalidPersonValidWhenYearPass)
                {
                    //出场年
                    if (appearance > 0 && appearance <= scenario.Info.year)
                    {
                        Person belongP = null;
                        if (Father != null)
                            belongP = Father;
                        else if (Mother != null)
                            belongP = Mother;

                        if (belongP != null && belongP.IsAlive && !belongP.IsDead)
                        {
                            Force belongForce = belongP.BelongForce;
                            if (belongForce != null && belongForce.IsAlive)
                            {
                                City debutCity = belongForce.CapitalCity;
                                if (debutCity == null || debutCity.BelongForce != belongForce || debutCity.BelongCorps == null)
                                    debutCity = PersonStateSystem.FindReachableCityOfForce(belongForce, null);

                                if (debutCity != null && debutCity.BelongCorps != null)
                                {
                                    CurrentCity = debutCity;
                                    PersonStateSystem.Recruit(this, debutCity, PersonChangeReason.Employed);
                                    ClearMission();
                                    if (CurrentCity != debutCity)
                                        ChangeCurrentCity(debutCity);
                                    if (!debutCity.freePersons.Contains(this))
                                        debutCity.freePersons.Add(this);
                                    loyalty = 100;
                                    if (IsPlayer)
                                    {
                                        RenderEvent.Instance.Add(new PersonGrowupEvent()
                                        {
                                            father = belongP,
                                            person = this
                                        });
                                    }
                                    return base.OnTurnStart(scenario);
                                }
                            }
                        }

                        if (GameRandom.Chance(10))
                        {

                            state = (int)PersonStateType.Invisible;

                            City city = null;
                            if (birthplace > 0)
                            {
                                Province prov = scenario.CommonData.Provinces[birthplace];
                                city = prov.RandomBelongCity(scenario);
                            }

                            if (city == null)
                                city = scenario.citySet.RandomGet();

                            // 这里要处理登场城池
                            city.AddInvisiblePerson(this);
                            CurrentCity = city;

                            // 【每个区域每回合仅提示一次】同一回合常有十几名武将落在同一个州，
                            // 逐人弹对话框需要玩家连点十几次才能继续回合；因此只在
                            // 该州本回合首次有武将登场时入队传闻演出，其余静默登场。
                            if (PersonValidEvent.TryMarkNotifiedThisTurn(scenario, city.province))
                            {
                                RenderEvent.Instance.Add(new PersonValidEvent()
                                {
                                    province = city.province,
                                    person = this
                                });
                            }
                        }
                    }
                }
            }
            return base.OnTurnStart(scenario);
        }
        public override bool OnForceTurnStart(Scenario scenario)
        {
            // 【褒赏标记复位】对齐 Open311 `reset_command_flags()`（s11_game_week.cpp:166-172）
            // 对**全武将**执行 `set_bonus_done(false)`。
            // <para>
            // 原先放在 `City.OnForceTurnStart` 里遍历 `city.allPersons`，
            // 只能覆盖"当前挂在某座城"的武将 —— 被编入部队、城破后尚未落位、
            // 或 `BelongCity` 为 null 的武将永远不会被清零，褒赏标记会一直挂着。
            // 这里由 `Force.OnForceTurnStart` 逐武将调用（Force.cs:1441-1449 已遍历全部存活武将），
            // 覆盖面与原版一致。
            // </para>
            SetBonusDone(false);

            // 【禁止仕官】每回合递减（对应 Open311 的 ban_timer 月度衰减）。
            // 归零时清掉君主 Id，避免残留值永久挡住重新投效。
            if (BanTimer > 0)
            {
                BanTimer--;
                if (BanTimer <= 0)
                    BannedKunshuId = -1;
            }

            // 【求仕】婉拒冷却每回合递减；归零时清掉势力 Id，避免"已过期还挡人"。
            // 与上面的 BanTimer 合并同一处结算，不额外增加一次全池遍历。
            if (seekOfficeCooldownTimer > 0)
            {
                seekOfficeCooldownTimer--;
                if (seekOfficeCooldownTimer <= 0)
                    seekOfficeCooldownForceId = -1;
            }

            if (BelongForce != null && IsAlive)
            {
                BelongForce.GainHegemonyPoint(1);
            }

            // 这里肯定有势力
            if (sonList != null)
            {
                // 【性能】原 ForEach(lambda) 捕获 this，改为按下标遍历；内层 return 改为 continue。
                for (int si = 0; si < sonList.Count; si++)
                {
                    Person x = sonList[si];
                    if (x == null)
                        continue;
                    if (x.state != (int)PersonStateType.Invalid)
                        continue;
                    if (x.Age < 16 || PersonLifeCycle.ShouldDeferCustomAppearance(scenario, x))
                        continue;
                    // 【归属治理】成年出仕 = 入城（对应 Open311 的 person_debut -> person_enter）。
                    // 原先这里手写"赋三字段 + 裸 AddPerson + 裸 freePersons.Add + 手改 state"，
                    // 漏掉了在野/未发现名册的摘除，且把刚登场的人直接塞进空闲名单
                    // （他本回合还没行动过，本该等回合刷新后再入名单）。
                    //
                    // 【落城必须取本势力的有效据点】旧实现是
                    // `becameCity = IsPrisoner ? BelongForce?.CapitalCity : BelongCity`，
                    // 取的是**父亲个人**的户口城 / 都城。父亲的户口因城陷、迁城或旧档残留
                    // 指向敌城时（线上日志：马超的户口在曹操的洛阳），儿子就会被送进敌城，
                    // Enter 触发"外势力在职武将不得入城"拒收并刷一条带完整调用栈的 Error，
                    // 儿子当回合被改去返程、根本没落位。改为按"本人户口 → 父亲户口 →
                    // 势力都城 → 最近己方据点 → 全势力任取"逐级解析，每一级都校验归属。
                    City becameCity;
                    if (!PrepareDebutCity(x, out becameCity))
                    {
                        Sango.Log.Error($"*{Name} 的儿子 {x.Name} 成年，但 {BelongForce?.Name ?? "所在势力"} 找不到可出仕的城池");
                        continue;
                    }

                    // 【原版对齐】成人出仕是"先改身份、再入城"两步，顺序不能颠倒：
                    //   s11_sys_scen_person.cpp:1796  self->set_mibun(Mibun_Ippan);
                    //   s11_sys_scen_person.cpp:1809  person_enter(self, service, false, 1);
                    // 原版 person_enter（同文件 :998-1028）全程只改 service / location / district，
                    // **不碰 mibun**，所以"未登场 → 一般武将"必须在这里显式转。
                    //
                    // 【漏掉的后果】Enter 内部只在 IsWild / Invisible 时转正
                    // （PersonStateSystem.cs:228 的 `person.IsWild || person.Invisible`），
                    // Invalid（未登场）两边都不匹配 → 人已被 Enter 迁进城里、可编入部队出征，
                    // 身份却仍显示"未登场"；又因为 state 一直是 Invalid，本段每回合都会对他
                    // 重复执行一次 Enter（条件 `x.state != Invalid` 永远拦不住）。
                    // 补上这一步后，首次成年的当回合即转正，历史脏档也会被本段自动修正一次。
                    //
                    // 【消除误报】未登场武将的 BelongCorps 通常还是空的，直接 SetState 会走
                    // RebuildRoster -> City.AddPerson；AddPerson 把"军团尚未设置"当成
                    // "军团不一致"刷错误日志（还带完整调用栈）。这只是尚未初始化，不是脏数据。
                    // 先以户口城为准补齐势力/军团（户口为空时 RebuildRoster 不会登记，同样无需处理），
                    // 再改身份就不会再触发这条误报。
                    PersonStateSystem.SyncFromCity(x);
                    PersonStateSystem.SetState(x, PersonStateType.Normal, PersonChangeReason.Appeared);
                    PersonStateSystem.Enter(x, becameCity, PersonChangeReason.Appeared);
                    x.loyalty = 100;

                    if (IsPlayer)
                    {
                        RenderEvent.Instance.Add(new PersonGrowupEvent()
                        {
                            father = this,
                            person = x
                        });
                    }
                }
            }

            ActionOver = !IsFree;
            return base.OnForceTurnStart(scenario);
        }

        public override bool OnForceTurnEnd(Scenario scenario)
        {
            return base.OnForceTurnEnd(scenario);
        }

        /// <summary>
        /// 成年出仕：解析儿子该落在哪座城，并校正跨势力残留户口。
        /// </summary>
        /// <param name="child">刚成年的儿子（state = Invalid）</param>
        /// <param name="city">输出：合法落城</param>
        /// <returns>找到合法落城返回 true</returns>
        bool PrepareDebutCity(Person child, out City city)
        {
            city = ResolveDebutCity(child);
            if (city == null)
                return false;

            // 【户口跨势力残留】儿子的户口若挂在别的势力（旧档 / 城陷 / 迁移残留），
            // 不能让它经过 SyncFromCity 的"以城为准"把儿子改造成敌方武将。
            // 这里先摘掉旧城的在籍 / 在野 / 未发现名册，再把户口就地改到合法落城；
            // 名册登记统一交给紧随其后的 SetState(Normal) -> RebuildRoster，
            // 避免在 Invalid 身份下提前 AddPerson 造成"不能重复添加"。
            City own = child.BelongCity;
            if (own != null && own.BelongForce != BelongForce)
            {
                Sango.Log.Warning($"*[入城]{child.Name} 的户口 {own.Name}（{own.BelongForce?.Name ?? "无主"}）"
                    + $"不属于 {BelongForce?.Name ?? "无主"}，成年出仕改落 {city.Name}");
                own.RemovePerson(child);
                own.RemoveWildPerson(child);
                own.RemoveInvisiblePerson(child);
                child.BelongCity = city;
                child.BelongCorps = city.BelongCorps;
            }

            return true;
        }

        /// <summary>
        /// 成年出仕的落城解析（对应 Open311 person_debut → person_enter 的 service 选择）。
        ///
        /// 每一级都必须校验"该城属于父亲所在势力"，因为父亲的户口 / 势力都城都可能
        /// 因城陷、迁城、旧档残留而指向已易主的城（线上案例：马超的户口在曹操的洛阳，
        /// 儿子直接被送进敌城，撞上 Enter 的"外势力在职武将不得入城"）。
        /// </summary>
        /// <param name="child">刚成年的儿子，可为空</param>
        /// <returns>合法落城；势力没有任何据点时返回 null</returns>
        City ResolveDebutCity(Person child)
        {
            Force force = BelongForce;

            // 俘虏（父亲被俘期间儿子成年）：以势力都城为准，绝不落在关押城
            if (IsPrisoner && force != null)
            {
                City prisonCapital = force.CapitalCity;
                if (prisonCapital != null && prisonCapital.BelongForce == force)
                    return prisonCapital;
            }

            // ① 儿子自己的户口城（必须属于本势力）
            if (child != null && child.BelongCity != null && child.BelongCity.BelongForce == force)
                return child.BelongCity;

            // ② 父亲的户口城（必须属于本势力）——
            //    旧实现无条件使用它，父亲户口脏时儿子会被送进敌城
            if (BelongCity != null && BelongCity.BelongForce == force)
                return BelongCity;

            if (force == null)
                return null;

            // ③ 势力都城：CapitalCity 内部已做"君主据点失效 → 同军团都督 → 最近据点"兜底，
            //    这里再校验一次归属，防止兜底本身也失灵时仍返回敌城
            City capital = force.CapitalCity;
            if (capital != null && capital.BelongForce == force)
                return capital;

            // ④ 以父亲当前所在地为起点找最近的己方据点
            City from = BelongCity ?? CurrentCity;
            if (from != null && from.BelongForce != null)
            {
                City nearest = from.GetNearnestForceCity();
                if (nearest != null && nearest.BelongForce == force)
                    return nearest;
            }

            // ⑤ 最后兜底：全地图任取一座属于本势力的都市（关 / 港不作出仕落点）
            Scenario scenario = Scenario.Cur;
            if (scenario != null && scenario.citySet != null)
            {
                City[] cities = scenario.citySet.objects;
                for (int i = 1; i < cities.Length; i++)
                {
                    City c = cities[i];
                    if (c == null || c.BelongForce != force || !IsUrbanCity(c))
                        continue;
                    return c;
                }
            }

            return null;
        }

        /// <summary>
        /// 在**都市**集合中随机取一座（排除关 / 港）。
        ///
        /// 【为什么不能用 <c>citySet.RandomGet()</c>】
        /// <c>RandomGet()</c> 会把关、港一起纳入池子。关港的 <see cref="BuildingBase.BelongCity"/>
        /// 可能为空（地图数据缺主城），在野 / 未发现武将一旦落进去就再也走不出来：
        /// 回合结束的"从港关移动到所属主城"分支只会报错并原地停留，之后每 5 回合刷一条错误。
        /// </summary>
        /// <param name="scenario">场景对象</param>
        /// <returns>都市；没有任何都市时回退到 <c>RandomGet()</c></returns>
        static City RandomCity(Scenario scenario)
        {
            if (scenario == null || scenario.citySet == null)
                return null;

            System.Collections.Generic.List<City> cities = scenario.citySet.FindAll(IsUrbanCity);
            if (cities == null || cities.Count == 0)
                return scenario.citySet.RandomGet();
            return cities[GameRandom.Range(cities.Count)];
        }

        /// <summary>
        /// 是否都市（排除关 / 港）。
        ///
        /// <see cref="BuildingBase.IsCity"/> 内部直接读 <c>BuildingType.kind</c> 且不判空，
        /// 而 <c>BuildingType</c> 是懒加载属性 —— 在剧本加载早期可能尚未解析。
        /// 这里优先用它，取不到时退回 <c>BuildingTypeId</c> 的数值判据
        /// （与 <c>SangoObjectSetCityConverter</c> 的 2=关 / 3=港 口径一致）。
        /// </summary>
        /// <param name="city">据点</param>
        /// <returns>是都市返回 true</returns>
        static bool IsUrbanCity(City city)
        {
            if (city == null)
                return false;
            if (city.BuildingType != null)
                return city.IsCity();
            return city.BuildingTypeId > 0 && city.BuildingTypeId != 2 && city.BuildingTypeId != 3;
        }

        public override bool OnTurnEnd(Scenario scenario)
        {
            // 【身份未初始化的占位武将（state = 0）不参与任何回合结算】
            // 对齐原版 is_active / is_alive 的首行前置拦截（s11_scen_obj_person.cpp:24-36）：
            // 原版 mibun_ = -1 的对象连 is_active() 都是 false，不会进入任何 update 流程。
            // 本项目此前缺少这条，state = 0 的占位武将会照常走"在野移动 + 无城自动分配"，
            // 被随机丢进某座城并写进在野名单 —— 这就是"史实０１"这类占位武将
            // 莫名出现在人才列表里的来源。
            if (IsInvalidPerson)
                return base.OnTurnEnd(scenario);

            // 异族 / 贼 / 事件 / NPC 武将不参与"在野移动 + 无城市自动分配"的纠正：
            // 这几类由异族系统 / 事件系统管理，所在城市（CurrentCity / BelongCity）本来就允许为空，
            // 若照常规规则随机分配城市，会把异族武将拉到普通城、污染在野/隐身名单并刷 Error 日志。
            // 对齐原版 `is_event() or is_iminzoku() or is_bandit()`：
            //   · is_iminzoku / is_bandit 按**所属势力**判断（BelongForce.IsBarbarian / IsBandit），
            //     而非 Person.barbarianTribe 字段——异族部队克隆体的 barbarianTribe 可能未固化，
            //     但所属势力的类型（forceType）在根城系统补正后是权威的；
            //   · IsSpecialPerson 保留为字段兜底（事件 / NPC + 已固化的异族标记）。
            if (IsSpecialPerson
                || (BelongForce != null && (BelongForce.IsBarbarian || BelongForce.IsBandit)))
                return base.OnTurnEnd(scenario);

            // 【在职武将归属自愈】见 EnsureOnDutyPersonReturns 的说明。
            // 放在在野逻辑之前：在野 / 未发现 / 俘虏 / 部队成员都在方法内部先行排除，
            // 不会与下面的游荡、港关纠偏互相干扰。
            EnsureOnDutyPersonReturns();

            // 在野武将移动逻辑
            if (IsWild || state == (int)PersonStateType.Invisible)
            {
                wildTurnCount++;
                stayTurnCount++;
                if (stayTurnCount > 5 && GameRandom.Chance(5)) // 10%概率
                {
                    // 【修复】隐身/在野武将可能没有所在城市（登场数据异常、登场时继承的所在城为空等）。
                    // 这里自愈：补分配一座随机城并登记到对应名单，避免每回合空引用刷屏。
                    if (CurrentCity == null)
                    {
                        // 只选都市：关港可能没有隶属主城，落进去就再也走不出来（见 RandomCity 注释）
                        City fallbackCity = RandomCity(scenario);
                        if (fallbackCity == null)
                        {
                            Sango.Log.Error($"@人才@隐身/在野武将{Name}(Id:{Id})没有所在城市,且找不到任何可用都市(state={state})");
                            return base.OnTurnEnd(scenario);
                        }

                        CurrentCity = fallbackCity;
                        if (IsWild)
                            CurrentCity.AddWildPerson(this);
                        else
                            CurrentCity.AddInvisiblePerson(this);
                        // 自愈成功属于"数据异常已修复"，降为 Warning，并把现场字段带出来便于定位来源
                        Sango.Log.Warning($"@人才@隐身/在野武将{Name}(Id:{Id})没有所在城市,已自动分配到{CurrentCity.Name}"
                            + $"（state={state}, CurrentCityId={CurrentCityId}, BelongCityId={BelongCityId},"
                            + $" 年={scenario.Info?.year}）");
                    }

                    if (IsWild)
                        CurrentCity.RemoveWildPerson(this);
                    else
                        CurrentCity.RemoveInvisiblePerson(this);

                    // 【修复】改归属前先从旧所属城的名单摘除。
                    // 旧所属城可能不同于所在城（例如城池陷落后人员未迁移），
                    // 直接 BelongCity = 新城 会给旧城名册留下脏引用（双城挂名），
                    // 之后旧城的搜索 / 登庸仍可能挑到此人。
                    // 在野与未发现两套名册都要摘：他的状态可能在两次游荡之间变化过，
                    // 旧城残留的可能是任意一套。对不在名单里的对象 Remove 是空操作，
                    // 因此两条都调不会误删他人。
                    BelongCity?.RemoveWildPerson(this);
                    BelongCity?.RemoveInvisiblePerson(this);

                    //如果在港关,移动到所属城市
                    if (!CurrentCity.IsCity())
                    {
                        City lastCity = CurrentCity;
                        City targetCity = CurrentCity.BelongCity;
                        if (targetCity == null)
                        {
                            // 港关没有隶属主城（地图数据缺失）：不能原地打转，改派到随机都市。
                            // 否则每 5 回合都会再走一次本分支，玩家看到的就是同一条错误刷屏。
                            City fallbackCity = RandomCity(scenario);
                            if (fallbackCity != null && fallbackCity != lastCity)
                            {
                                ChangeCurrentCity(fallbackCity);
                                // 【户口不变式】无主武将没有户口（BelongCity），位置只记 CurrentCity。
                                // 【必须补登记】ChangeCurrentCity 只改 CurrentCity 字段并发
                                // OnPersonChangCurrentCity 事件，**不动任何名册**
                                // （见 Person.ChangeCurrentCity 的实现）。
                                // 而上面已经把人从 lastCity 的名册摘掉了，这里若不登记，
                                // 此人会同时不在旧城和新城的名册里 —— 登庸 / 搜索都找不到他，
                                // 一直要等到下一次"5 回合 + 10% 概率"触发游荡才被补回。
                                if (IsWild)
                                    CurrentCity.AddWildPerson(this);
                                else
                                    CurrentCity.AddInvisiblePerson(this);
                                stayTurnCount = 0;
                                Sango.Log.Warning($"@人才@在野武将{Name}所在的港关{lastCity.Name}没有隶属主城,已改派到{fallbackCity.Name}");
                                return base.OnTurnEnd(scenario);
                            }

                            // 连都市都取不到（极端数据）：留在原地，只重置停留计数避免反复触发
                            Sango.Log.Error($"@人才@在野武将{Name}所在的港关{lastCity.Name}没有隶属主城,且找不到可用都市,无法移动");
                            stayTurnCount = 0;
                            if (IsWild)
                                CurrentCity.AddWildPerson(this);
                            else
                                CurrentCity.AddInvisiblePerson(this);
                            return base.OnTurnEnd(scenario);
                        }
                        // 移动到新城市
                        ChangeCurrentCity(targetCity);
                        // 无主武将没有户口，只改所在地

                        // 重置停留时间
                        stayTurnCount = 0;
                        Sango.Log.Info($"@人才@在野武将{Name}从{lastCity.Name}移动到{targetCity.Name}");
                    }
                    else
                    {
                        City last = CurrentCity;
                        // 随机选择一个邻接城市
                        SangoObjectList<City> neighborCities = CurrentCity.NeighborList;
                        if (neighborCities.Count > 0)
                        {
                            int randomIndex = GameRandom.Range(neighborCities.Count);
                            City targetCity = neighborCities[randomIndex];
                            if (targetCity != null)
                            {
                                // 移动到新城市
                                ChangeCurrentCity(targetCity);
                                // 无主武将没有户口，只改所在地

                                // 重置停留时间
                                stayTurnCount = 0;
                                Sango.Log.Info($"@人才@在野武将{Name}从{last.Name}移动到{targetCity.Name}");
                            }
                        }
                    }

                    // 统一走 City.AddWildPerson：它内部保证"同一人只挂在一座城的在野名册"
                    // （先跨城摘除、再同城去重）。直接 wildPersons.Add 会绕过这条不变量，
                    // 一旦摘除点（旧 CurrentCity / BelongCity）与登记点不一致，
                    // 同一人就会在两张城的在野名册里各留一份，登庸界面出现重复项。
                    if (IsWild)
                        CurrentCity.AddWildPerson(this);
                    else
                        CurrentCity.AddInvisiblePerson(this);
                }
            }
            else
            {
                wildTurnCount = 0;
            }

            // 【性能】任务推进（UpdateMission）不在这里做：
            // 改由 Scenario.TurnEnd 遍历"在途武将表"驱动（对应 Open311 的 actors_）。
            // 本方法保留的是"在野/未发现武将随机游荡"这类与任务无关、必须全池扫描的逻辑。
            return base.OnTurnEnd(scenario);
        }

        public void OnWillBeCaptive()
        {
            // 军师被捕
            if (BelongForce != null)
            {
                if (BelongForce.mCounsellor == this)
                {
                    BelongForce.mCounsellor = null;
                }
            }

            if (IsGovernor)
            {

            }
            else if (IsCommander)
            {
                // 都督被俘:让出都督职位并重新推举
                if (BelongCorps != null)
                {
                    BelongCorps.mComander = null;
                    BelongCorps.NeedUpdateCommander();
                }
                // 都督不一定兼任太守,只有本人确实是该城太守时才需要让位
                if (BelongCity != null && BelongCity.Leader == this)
                {
                    BelongCity.Leader = null;
                    BelongCity.NeedUpdateLeader();
                }
            }
            else if (IsLeader)
            {
                // 太守被俘:让出太守职位并重新推举
                if (BelongCity != null)
                {
                    BelongCity.Leader = null;
                    BelongCity.NeedUpdateLeader();
                }
            }

        }

        /// <summary>
        /// 迁城前的准备：处理君主/都督/太守的职务让渡。
        /// 返回 false 表示这次迁移不合法（跨势力），调用方应改走归顺流程。
        /// </summary>
        /// <param name="dest">目标城</param>
        /// <returns>是否可以继续迁移</returns>
        public bool OnWillChangeToCity(City dest)
        {
            if (dest == null)
            {
                Sango.Log.Error($"{Name} 迁城失败：目标城为空");
                return false;
            }

            if (BelongForce != dest.BelongForce && dest.BelongForce != null)
            {
                // 跨势力迁城不是"移动"，而是"归顺"，必须走 PersonStateSystem.Recruit。
                // 原先这里把 BelongForce 置 null（并紧接着解引用它）——既会空引用崩溃，
                // 又会留下"无势力的在籍武将"这种非法状态。
                Sango.Log.Error($"{BelongForce?.Name}的{Name} 尝试转到不同势力的城池 <{dest.BelongForce.Name}>，已拒绝");
                return false;
            }

            // 【原版对齐】出发只做"职务让渡"，**不改目标城的军团**。
            //
            // 依据：Open311 person_leave 里那段"君主 → 目标城改挂君主军团"，
            // 前置条件是 move == true，而所有调用点（Move / Summon / 外交 / 计略 / 录用 /
            // 部队解散回城）传入的都是 false —— 该分支实际是死代码。
            // 目标城改挂只发生在**到达时**的 person_enter（见 PersonStateSystem.Enter）。
            //
            // 早期版本在这里就把目标城改挂到君主军团，会出现"人还在路上，
            // 城已经换军团"的中间态：那座城的太守被提前重算、军团账本提前变动，
            // 途中若任务被取消（目的城易主 / 势力灭亡），城就永久留在了错的军团。
            if (IsCommander)
            {
                if (dest.BelongCorps != BelongCorps)
                {
                    Corps prevCorps = BelongCorps;
                    SetStateNormal();
                    if (prevCorps != null)
                    {
                        if (prevCorps.mComander == this)
                            prevCorps.mComander = null;
                        if (prevCorps.Comander == Id)
                            prevCorps.Comander = 0;
                        if (prevCorps.playerCommanderId == Id)
                            prevCorps.playerCommanderId = 0;
                        prevCorps.NeedUpdateCommander();
                    }
                }
                else
                {
                    dest.NeedUpdateLeader();
                }
                BelongCity?.NeedUpdateLeader();
            }
            else if (IsLeader)
            {
                City oldHome = BelongCity;
                SetStateNormal();
                if (oldHome != null && oldHome != dest)
                {
                    if (oldHome.Leader == this)
                    {
                        oldHome.Leader = null;
                        oldHome.UpdateNewLeader();
                    }
                    else
                    {
                        oldHome.NeedUpdateLeader();
                    }
                }
            }
            else if (IsGovernor)
            {
                // 君主离城：本身不降级，但旧城若由他兼着太守要重算
                BelongCity?.NeedUpdateLeader();
            }

            return true;
        }

        public void TransformToCity(City dest)
        {
            if (dest == null || dest == BelongCity) return;

            // 【防重入】已经在执行任务的人不能再接受新的迁城指令。
            //
            // 否则 SetMission 会把原来的任务（出使登用 / 外交 / 建造 …）直接覆盖成
            // PersonReturn，原任务的 missionTarget / missionParams 全部丢失：
            // 出使的人半路改道回家、登用目标凭空作废。
            // 玩家点"召唤"后看到的就是"没反应、人也不来"。
            if (missionType != 0)
            {
                Sango.Log.Warning($"*{Name} 正在执行任务({missionType})，忽略迁城至 {dest.Name} 的指令");
                return;
            }

            // 跨势力迁城不是"移动"，是"归顺"，由调用方改走 PersonStateSystem.Recruit
            if (!OnWillChangeToCity(dest)) return;

            City lastCity = BelongCity;

            // 【从原城空闲名单摘除】
            // 本方法只挂任务、并不立刻迁城，而 freePersons 要等下回合
            // City.OnForceTurnStart 才重建。不摘的话本回合内 FreePersonCount 仍把他算进去，
            // 召唤候选池不变 —— 同一个人可以被无限次召唤，反复扣行动力、反复弹窗。
            lastCity?.freePersons.Remove(this);

            // 【原版对齐】出发只记"离城"，不改所属城（对应 Open311 的 person_leave）。
            // 户口（BelongCity）与在籍名册要等真正走到目的地后，
            // 由 City.OnPersonReturnCity -> PersonStateSystem.Enter 统一迁移。
            // 原先出发即改户口，会导致武将人还在路上却已经算目标城的在籍成员，
            // 被太守任命 / 人才调度 / 兵役统计提前纳入，"移动中"这个状态也失去意义。
            SetMission(MissionType.PersonReturn, dest);

            ActionOver = true;
            Sango.Log.Info($"*{BelongForce?.Name}的{Name}从{lastCity?.Name ?? "无"}向{dest.Name}转移*");
        }

        public Corps ChangeCorps(Corps corps)
        {
            Corps last = null;
            if (BelongCorps != corps)
            {
                last = BelongCorps;
                BelongCorps = corps;

                // 【锚点】势力由军团派生（Open311: Person::get_force_id = district_->force_），
                // 运行期不存储，故只改军团即可，势力自动跟随。
            }
            return last;
        }

        /// <summary>
        /// 改变所在城市
        /// </summary>
        /// <param name="city"></param>
        /// <returns></returns>
        public City ChangeCurrentCity(City city)
        {
            City last = CurrentCity;
            if (last == city)
                return last;

            CurrentCity = city;
            // 日志与事件都要容忍空城：俘虏释放、城陷撤离、登用归顺等路径
            // 都会出现"从无城到有城"或"从有城到无城"的迁移
            Sango.Log.Info($"*{BelongForce?.Name}的{Name} 改变所在城市 {last?.Name ?? "无"} -> {city?.Name ?? "无"}");
            GameEvent.OnPersonChangCurrentCity?.Invoke(this, city, last);
            return last;
        }

        /// <summary>
        /// 改变所属城市
        /// </summary>
        /// <param name="city"></param>
        /// <returns></returns>
        public City ChangeBelongCity(City city)
        {
            City last = null;

            // 目标城为空只允许"清空户口"这一种语义，且必须经 LeaveToWild 处理，
            // 否则直接解引用 city.BelongForce 会空引用（城陷撤离 / 军团解散的中间态会走到这里）
            if (city == null)
            {
                Sango.Log.Error($"*{Name} 改变所属城市失败：目标城为空");
                return BelongCity;
            }

            if (BelongCity != city || BelongForce != city.BelongForce || BelongCorps != city.BelongCorps)
            {
                last = BelongCity;
                Sango.Log.Info($"*{BelongForce?.Name}的{Name} 改变所属城市 {BelongCity?.Name} => {city.Name}");
                if (!IsWild)
                {
                    BelongCity?.RemovePerson(this);
                    BelongCity = city;
                    if (BelongCorps != city.BelongCorps)
                        BelongCorps = city.BelongCorps;
                    // 【锚点】势力由军团派生（Open311: Person::get_force_id = district_->force_），
                    // 运行期不存储，故只改军团即可，势力自动跟随。
                    city.AddPerson(this);
                }
                else
                {
                    // 在野武将只登记在野名单,不继承目标城市的势力与军团。
                    // 规则1:在野武将必须是在野状态、有所在城市、且不能有部队,
                    // 因此这里显式清空势力/军团,避免"在野却仍隶属某势力"的残留
                    BelongCity?.RemoveWildPerson(this);
                    BelongCity = city;
                    BelongCorps = null;
                    city.AddWildPerson(this);
                }

                mBelongTroop?.OnPersonChangeCity(this, last, city);

                // 【太守失效的根源之一】户口迁走后，旧城的 Leader 会变成悬空引用：
                // 旧城的太守可能是本人，而"他已经不属于本城"这件事只有这里知道。
                // 原先靠每个调用方自己补 NeedUpdateLeader，漏一处就会留下
                // "*[归属巡检] xx 太守 xx 已失效（已调离）" 这类日志，且要等年度巡检才修。
                //
                // 【为什么这里要立即重算，而不是只打标记】
                //   NeedUpdateLeader 只在 City.OnForceTurnEnd 被消费，而年末巡检
                //   （Scenario.OnYearStart → GovernanceValidator）跑在"迁移"与"城市回合结束"之间，
                //   只打标记的话，先被巡检抓到一条"太守已失效"，白报一次。
                //   原版也是迁移后立刻 building_appoint_taishu(old_service, false)
                //   （s11_sys_scen_person.cpp:1025-1026），这里对齐。
                if (last != null && last != city)
                {
                    if (last.Leader == this)
                    {
                        // 本人就是旧城太守：先卸任身份再摘指针，立即重选新太守
                        if (IsLeader)
                            SetStateNormal();
                        last.Leader = null;
                        last.UpdateNewLeader();
                    }
                    else
                    {
                        // 其他人当太守：只需记账，交给城市回合结束统一重算
                        last.NeedUpdateLeader();
                    }
                }
            }
            return last;
        }


        /// <summary>
        /// 解析对目标武将"应该如何登庸"的类型（PersonRecruitType）。
        /// 俘虏必须走俘虏口径：有旧势力的俘虏 → OnCityFall，势力已灭的俘虏 → OnForceFall；
        /// 其余（在野 / 他势力在职）→ Normal。
        /// 城市登庸列表 / 一键登庸都同时包含在野与自家俘虏，若统一按 Normal 结算，
        /// 俘虏会被套用低成功率并在失败后被挂 6 个月禁仕官（自家俘虏反而登不了）。
        /// </summary>
        public static int ResolveRecruitType(Person target)
        {
            if (target != null && target.IsPrisoner)
                return target.BelongForce != null
                    ? (int)PersonRecruitType.OnCityFall
                    : (int)PersonRecruitType.OnForceFall;
            return (int)PersonRecruitType.Normal;
        }

        public bool JobRecruitPerson(Person person, City targetCity, int type)
        {
            if (person == null)
                return false;

            // 【君主不可登用】原版候选身份不含 Mibun_Kunshu
            // （get_employable_person_list，s11_sys_person_order_personnel.cpp:904-954）。
            // 候选列表 / 事件入口都可能漏筛，这里在结算前再拦一次，避免白扣行动力与概率。
            if (person.IsActiveGovernor)
            {
                Sango.Log.Warning($"*[登用]{Name} 无法登用 {person.Name}：对方是{person.BelongForce?.Name}的君主");
                return false;
            }

            // 【禁止仕官必须在掷骰前拦】
            //
            // BeRecruit 内部也有一道禁仕官检查，但它位于掷骰之后：
            //   掷骰成功 → BeRecruit 拒绝归顺 → 本方法仍返回 true
            //   → 界面播报"成功招募了XX"、功绩按成功 +200、技巧点照发，
            //   而人还好端端留在在野名册里，下一回合人材府又会继续登用他。
            // 玩家看到的就是"一会成功一会失败，人一直在野"。
            //
            // 语义上"半年内禁止仕官本势力"的人本来就不该进入掷骰（原版是候选阶段就过滤掉的），
            // 所以这里直接按无效处理：不掷骰、不计成败、不再重复挂禁仕官。
            Force targetForce = targetCity != null ? targetCity.BelongForce : null;
            // 禁仕官只约束普通登庸：俘虏处置（OnCityFall / OnForceFall）本就是把关在自家
            // 牢里的俘虏转为麾下，不应被"半年内禁止仕官"挡住（否则俘虏会永久无法登用）。
            if (type == (int)PersonRecruitType.Normal && targetForce != null && person.IsBannedFrom(targetForce))
            {
                Sango.Log.Info($"*[登用]{Name} 无法登用 {person.Name}：还剩 {person.BanTimer} 个月禁止仕官 {targetForce.Name}，本次不结算");
                return false;
            }

            int probability = GameFormula.Instance.RecruitPersonProbability(this, person, type);

            // 【性格】招募武将效率：按执行武将的性格折算成功率
            if (mPersonality != null && mPersonality.domesticRecruitPersonScale > 0
                && mPersonality.domesticRecruitPersonScale != 100)
            {
                long scaled = (long)probability * mPersonality.domesticRecruitPersonScale / 100;
                probability = scaled > 100 ? 100 : (int)scaled;
            }
            Sango.Log.Info($"[{BelongForce.Name}]<{Name}>登庸 -> {person.Name} 成功率:{probability}");
            //TODO: 招募成功概率计算
            bool success = GameRandom.Chance(probability);

            // 挖角代价：对"在职于其它势力"的武将下手，成败都会拉低我方与其所属势力的关系。
            // 放在分歧之前结算，保证舌战接管导致提前 return 时这笔代价也不会漏掉。
            ApplyForeignPoachPenalty(person, targetCity, type, success);

            if (success)
            {
                // 【真实归顺才算成功】掷骰过了不等于归顺成功：
                // BeRecruit 内部还可能因为君主身份 / 禁止仕官 / 名册或户口异常而拒绝。
                // 旧实现把这里当成"必然归顺"，于是出现"播报成功、功绩 +200、技巧点照发，
                // 人却还在野"的假成功（玩家反馈的"人材府一会成功一会失败、人一直在野"即此）。
                // 以 BeRecruit 的真实结果为准，失败时按失败分档结算功绩，界面也不会再谎报成功。
                if (!person.BeRecruit(this, targetCity, type))
                {
                    success = false;
                    // 【失败也要挂禁仕官】掷骰虽然过了，但真实归顺没落地（名册 / 户口异常、
                    // 目标城已失去势力等）。旧实现只在"掷骰失败"分支挂禁仕官，
                    // 于是这种"假成功"目标既留在野、又没有冷却，人材府下一回合还会继续登用他，
                    // 形成"每回合只招这一个、其他在野武将完全不管"的死循环。
                    ApplyRecruitFailureBan(person, type);
                }
            }
            else
            {
                // 登用失败：按概率强制进入舌战（概率见剧本参数 debateChanceWhenRecruitFail）。
                // 只有目标是在野武将 / 没有势力的俘虏才会触发；辩胜时由 DebateConsequence 改判为登用成功，
                // 所以要把"登用成功后目标加入的城"一并传过去。
                //
                // 【入口限定】只有普通登庸(PersonRecruitType.Normal)才接舌战入口；
                // 破城招降(OnCityFall)与灭亡势力招降(OnForceFall)不触发舌战：
                // 这条链在破城演出的 RenderEvent 里同步执行，舌战窗口叠在演出上后 AI 不出牌会卡死整场演出。
                //
                // 舌战一旦接管，这次登用的后续（功绩 / 经验 / 技术点 / 行动结束）就全交给舌战了：
                // 结算在 Debate.ParamSetWinner，行动结束由 DebateConsequence 在舌战结束时补上，
                // 所以这里立刻返回，不再往下执行；只有舌战没接管（概率没中 / 身份不符 / 已在舌战中）才继续。
                if (type == (int)PersonRecruitType.Normal
                    && Sango.Core.Debate.DebateTrigger.OnRecruitFailed(this, person, targetCity))
                    return false;

                // 【失败禁仕官】确认没有舌战接管后，才给目标挂"半年内拒绝仕官本势力"
                // （对齐原版 person_set_banned_kunshu(..., 6)）。必须放在舌战入口之后：
                // 舌战辩胜时 DebateConsequence 会再走 BeRecruit，而 BeRecruit 会校验禁止仕官，
                // 提前挂 ban 会把辩胜的改判也挡掉。
                ApplyRecruitFailureBan(person, type);
            }
            ScenarioVariables variables = Scenario.Cur.Variables;
            int jobId = (int)CityJobType.RecruitPerson;
            // 【原版对齐】登用只有成功才给技巧点，值为**被登用者**的魅力/3 + 20
            //（s11_sys_person_order_personnel.cpp:1052-1055 on_employ_result：
            //  `if (success) force_add_tech_point(actor_force, target->get_stat(PersonStatType_Charisma) / 3 + 20, actor)`）。
            // 原实现取数据表固定 tpGain，成败同酬且与目标魅力无关。
            int techniquePointGain = success ? (person.Glamour / 3 + 20) : 0;
            // 功绩按成败分档 —— 对齐原版 on_employ_result 的 `success ? 200 : 10`
            // （s11_sys_person_order_personnel.cpp:756 / 805）。
            // 原先是数据表统一 50，成功与失败同酬，与原版差异很大。
            merit += success ? 200 : 10;
            GainJobAttributeExp(jobId);                     // 登用 → 魅力经验
            BelongForce?.GainTechniquePoint(techniquePointGain);
            ActionOver = true;
            return success;
        }

        public bool JobRecruitPerson(Person person, int type)
        {
            // 【户口城缺失兜底】出使归来的武将，他的 BelongCity 可能已经因为
            // 出发城失守 / 势力灭亡 / 下野被清空。
            //
            // 旧实现把 null 原样往下传：JobRecruitPerson(person, null, type)
            //   → person.BeRecruit(this, null)
            //   → JoinToForce(null) → PersonStateSystem.Recruit(this, null, ...) 空引用。
            // 这个异常发生在 RenderEvent.Update 的 while 循环里，
            // CurEvent 不会被推进，整个演出队列（含回合推进）就此卡死 —— 截图中的堆栈即此。
            //
            // 这里直接放弃结算：登用结果丢失可以接受，武将归家由 PersonReturn 任务负责。
            City targetCity = BelongCity;
            if (targetCity == null)
            {
                Sango.Log.Warning($"*[登用]{Name} 无法结算登用结果：所属城已失效（城陷 / 势力灭亡 / 下野）");
                return false;
            }
            return JobRecruitPerson(person, targetCity, type);
        }

        /// <summary>
        /// 挖角外交代价：登庸"在职于其它势力"的武将时，拉低我方与其所属势力的关系。
        /// 目的：让"看戏等 AI 互喷把忠诚打低再去登庸"付出真实代价，而不是零成本白捡。
        /// 判定范围严格限定在普通登庸（PersonRecruitType.Normal）且目标确有存活势力：
        /// 在野武将、无势力俘虏、破城招降（OnCityFall）与灭亡势力招降（OnForceFall）都不受影响，
        /// 保持原有的招降手感。成功按 recruitForeignRelationPenalty 扣，失败被察觉按 recruitForeignRelationPenaltyFailed 扣。
        /// </summary>
        /// <param name="target">被登庸的武将，可为空</param>
        /// <param name="targetCity">登庸成功后目标加入的城，用于消息坐标兜底，可为空</param>
        /// <param name="type">登庸类型，见 PersonRecruitType</param>
        /// <param name="success">本次登庸是否成功</param>
        private void ApplyForeignPoachPenalty(Person target, City targetCity, int type, bool success)
        {
            if (target == null || target == this)
                return;
            // 只有普通登庸（直接对敌方在职武将下手）才算挖角
            if (type != (int)PersonRecruitType.Normal)
                return;

            Force myForce = BelongForce;
            Force targetForce = target.BelongForce;
            if (myForce == null || targetForce == null || targetForce == myForce)
                return;
            // 在野与俘虏不属于"别家编制"，只有仍在敌方势力内的在职武将才付代价
            if (target.IsWild || target.IsPrisoner || !targetForce.IsAlive)
                return;

            ScenarioVariables variables = Scenario.Cur != null ? Scenario.Cur.Variables : null;
            if (variables == null)
                return;
            int penalty = success ? variables.recruitForeignRelationPenalty : variables.recruitForeignRelationPenaltyFailed;
            if (penalty <= 0)
                return;

            DiplomacyManager diplomacyManager = GameSystem.GetSystem<DiplomacyManager>();
            if (diplomacyManager == null)
                return;

            int before = diplomacyManager.GetRelation(myForce, targetForce);
            diplomacyManager.ReduceRelation(myForce, targetForce, penalty);
            int after = diplomacyManager.GetRelation(myForce, targetForce);

            Sango.Log.Info($"@登庸@{myForce.Name} 挖角 {targetForce.Name} 的 {target.Name}，{(success ? "得手" : "未果且已暴露")}，双方关系由 {before} 降至 {after}（实扣 {before - after}）");

            // 玩家自己挖角时给一条左下角消息，避免玩家看不到关系变化；AI 之间挖角不打扰玩家
            if (myForce.IsPlayer)
            {
                City anchor = BelongCity ?? targetCity;
                Sango.Core.Player.PlayerMessage.AddTextMessage(
                    $"挖角{targetForce.ColorName}的{target.ColorName}{(success ? "得手" : "未果且已暴露")}，双方关系由 {before} 降至 {after}。",
                    myForce, anchor != null ? anchor.x : 0, anchor != null ? anchor.y : 0);
            }
        }

        /// <summary>
        /// 登庸失败后给目标挂"禁止仕官"：半年内拒绝本势力登用（对应原版
        /// person_set_banned_kunshu(kunshu_id, 6)），压制靠反复登庸堆概率。
        /// 仅普通登庸生效；破城招降 / 灭亡势力招降是俘虏处置，不在此列。
        /// </summary>
        /// <param name="target">被登庸的武将</param>
        /// <param name="type">登庸类型，见 PersonRecruitType</param>
        private void ApplyRecruitFailureBan(Person target, int type)
        {
            ApplyRecruitFailureBan(target, this, type);
        }

        /// <summary>
        /// 登庸失败挂"禁止仕官"的静态入口。
        /// 供舌战等异步收尾流程复用：舌战落败 / 辩胜但归顺没落地时，
        /// 同样要给目标挂冷却，否则人材府下一回合会继续登用同一个目标。
        /// </summary>
        /// <param name="target">被登庸的武将</param>
        /// <param name="recruiter">执行登用的武将（用其势力作为禁仕官势力）</param>
        /// <param name="type">登庸类型，见 PersonRecruitType</param>
        internal static void ApplyRecruitFailureBan(Person target, Person recruiter, int type)
        {
            if (type != (int)PersonRecruitType.Normal)
                return;
            if (target == null || recruiter == null || target == recruiter
                || target.IsDead || target.IsActiveGovernor)
                return;

            Force myForce = recruiter.BelongForce;
            if (myForce == null || myForce.Governor <= 0)
                return;
            // 已经成为我方的人不需要再标记
            if (target.BelongForce == myForce)
                return;

            target.BannedKunshuId = myForce.Governor;
            target.BanTimer = PersonStateSystem.BanMonthsAfterLeavingForce;
            Sango.Log.Info($"@登庸@{myForce.Name} 登用 {target.Name} 失败，{PersonStateSystem.BanMonthsAfterLeavingForce} 个月内禁止其仕官本势力");
        }

        /// <summary>
        /// 登用归顺（把本人收编进 <paramref name="targetCity"/> 所属势力）。
        /// </summary>
        /// <param name="person">执行登用的武将</param>
        /// <param name="targetCity">归顺后所属城</param>
        /// <returns>
        /// 是否**真的完成归顺**。调用方（<see cref="JobRecruitPerson(Person,City,int)"/>）
        /// 必须以本返回值作为登用成败，不能再拿掷骰结果当结论 ——
        /// 否则会出现"播报成功、发了功绩，人还在野"的假成功。
        /// </returns>
        public bool BeRecruit(Person person, City targetCity, int type = (int)PersonRecruitType.Normal)
        {
            // 【必须判空】person 是出使归来的执行武将，targetCity 是他的户口城（BelongCity）。
            //
            // 出使的这十几个回合里，执行者可能已经：势力被灭（BelongForce 变 null）、
            // 出发城失守 / 被俘（BelongCity 变 null）、乃至下野。
            // 旧代码在这里直接 `person.BelongForce.Name` 打日志、随后 `JoinToForce(null)`，
            // 两处都是空引用；异常从 RenderEvent.Update 的 while 循环冒出去，
            // CurEvent 不再推进，整个演出队列（含回合推进）就此卡死 —— 正是截图里的堆栈。
            if (person == null || targetCity == null)
            {
                Sango.Log.Warning($"*[登用]{Name} 加入失败：{(person == null ? "执行武将" : "执行武将的所属城")}已不存在（势力灭亡 / 城陷 / 下野）");
                return false;
            }

            // 【异常隔离】归顺是个多步骤事务（摘名册 → 换势力 → 换户口 → 重算太守/都督），
            // 任一环依赖的数据缺失都可能抛异常。而本方法的调用点在
            // CityRecruitPersonEvent.Enter 里，异常会一路冒到 RenderEvent.Update 的
            // while 循环，让 CurEvent 停在原地、整局卡死。
            // 这里兜住并只放弃"本次归顺"：宁可武将留在原处，也不能让演出队列停摆。
            try
            {
                return BeRecruitInternal(person, targetCity, type);
            }
            catch (System.Exception e)
            {
                Sango.Log.Error($"*[登用]{Name} 归顺过程异常，已放弃本次归顺：{e}");
                return false;
            }
        }

        /// <summary>
        /// <see cref="BeRecruit"/> 的实际实现（异常由外层统一兜底）。
        /// </summary>
        /// <param name="person">执行登用的武将（归顺后加入的目标势力）</param>
        /// <param name="targetCity">归顺后所属城</param>
        /// <returns>是否真的完成归顺</returns>
        bool BeRecruitInternal(Person person, City targetCity, int type)
        {
            // 【君主不可被登用】势力尚存的君主一旦被挖走，原势力会失去 mGovernor
            // （Force.Name / CapitalCity / IsAlive 全部派生自它），紧接着触发势力灭亡、
            // 君主继承、军团归属重算等一串连锁流程 —— 必然错乱。
            //
            // 【原版依据】Open311 `get_employable_person_list`（s11_sys_person_order_personnel.cpp:904-954）
            // 只把 Mibun_Zaiya / Mibun_Horyo / Mibun_Totoku / Mibun_Taishu / Mibun_Ippan
            // 放进候选，`Mibun_Kunshu` 落到末尾的 `else continue`，**压根不是登用对象**；
            // `horyo_shoguu` 也把 is_kunshu 排在 hobaku 之前直接释放（s11_sys_event_capture.cpp）。
            //
            // 这里是最后一道闸：候选列表已经过滤过，防的是剧本事件 / AI 直调 /
            // 旧存档残留等在途绕过 UI 的接入点。
            if (IsActiveGovernor)
            {
                Sango.Log.Warning($"*[登用]{Name} 是{BelongForce?.Name}的君主，拒绝归顺（君主只能被释放或处斩）");
                return false;
            }

            // 【禁止仕官】最后一道闸：候选列表已经过滤过，这里防的是
            // 剧本事件 / AI 直调 / 旧存档残留等在途绕过 UI 的接入点。
            // 俘虏处置口径（OnCityFall / OnForceFall）不受禁仕官约束。
            if (type == (int)PersonRecruitType.Normal && IsBannedFrom(targetCity.BelongForce))
            {
                Sango.Log.Warning($"*[登用]{Name} 半年内被 {targetCity.BelongForce?.Name} 禁止仕官，本次登用无效");
                return false;
            }

            Sango.Log.Info($"[{person.BelongForce?.Name}]<{person.Name}>登庸成功, {Name}加入了势力{person.BelongForce?.Name}");
            loyalty = 80;

            if (IsPrisoner)
            {
                if (BelongForce != null)
                    BelongForce.BeCaptiveList?.Remove(this);
                // 囚犯从监牢中移除。身份转换与名册迁移交给 JoinToForce -> Recruit 统一处理，
                // 这里手改 state 会绕过名册重建，留下"身份是一般武将却仍在 captiveList 里"的脏数据
                if (mBelongTroop != null)
                    mBelongTroop.RemoveCaptive(this);
                else
                    CurrentCity?.RemoveCaptive(this);
                JoinToForce(targetCity);
                if (BelongForce == targetCity.BelongForce && CurrentCity != null && CurrentCity != targetCity && missionType == 0)
                    SetMission(MissionType.PersonReturn, targetCity);
            }
            else
            {
                // 部队中
                if (mBelongTroop != null)
                {
                    Troop troop = mBelongTroop;
                    // 部队主将
                    if (this == troop.Leader)
                    {
                        if (!troop.JoinToForce(targetCity))
                            return false;
                        // 部队此时已完成换旗，这里只落一个状态位
                        troop.ActionOver = true;
                    }
                    else
                    {
                        troop.RemovePerson(this);
                        ChangeCurrentCity(troop.CurrentCity);
                        JoinToForce(targetCity);
                        if (BelongForce == targetCity.BelongForce && CurrentCity != null && CurrentCity != targetCity && missionType == 0)
                            SetMission(MissionType.PersonReturn, targetCity);
                        troop.ResetActionAndStatus();
                    }
                    troop.Render?.UpdateRender();
                }
                else
                {
                    // 有归属 / 在野 / 未发现（名册清理与返程均由 JoinToForce -> Recruit 统一事务完成）
                    JoinToForce(targetCity);
                    if (BelongForce == targetCity.BelongForce && CurrentCity != null && CurrentCity != targetCity && missionType == 0)
                        SetMission(MissionType.PersonReturn, targetCity);
                }
            }
            ActionOver = true;

            // 【结果校验】归顺事务走完后再核对一次真实归属：
            // PersonStateSystem.Recruit 在"目标城无势力 / 君主保护 / 名册异常"等分支会静默返回，
            // 单看代码路径无法保证成功，必须用实际势力兜底，否则又会退回
            // "播报成功、人还在野"的假成功。
            return BelongForce != null && BelongForce == targetCity.BelongForce;
        }

        /// <summary>
        /// 加入某个势力,需要指定一个城市
        /// </summary>
        /// <param name="city"></param>
        public bool JoinToForce(City city, bool keepTroop = false)
        {
            if (city == null || city.BelongForce == null)
                return false;

            bool isSameCity = CurrentCity == city;

            // 【归属治理】加入势力统一走 PersonStateSystem.Recruit（对应 Open311 的 person_change_force）。
            PersonStateSystem.Recruit(this, city, PersonChangeReason.Employed, keepTroop);

            // 若归顺被拦截（如在位君主保护），不得篡改官职或功绩
            if (BelongForce == null || BelongForce != city.BelongForce)
                return false;

            // 无官职表（剧本数据缺失 / 尚未加载 CommonData）时直接跳过，
            // 不能让一次登用把整条演出链带崩
            Official firstOfficial = Scenario.Cur != null && Scenario.Cur.CommonData != null
                ? Scenario.Cur.CommonData.Officials.Get(0) : null;
            if (firstOfficial != null)
                UpgradeOfficial(firstOfficial);
            merit = 0;

            // 主公不能被降级为一般武将,否则会出现"势力主公却是普通状态"的不一致
            if (!IsGovernor && state != (int)PersonStateType.Normal)
            {
                PersonStateSystem.SetState(this, PersonStateType.Normal, PersonChangeReason.Employed);
            }

            return isSameCity;
        }

        /// <summary>
        /// 武将登场：把未登场（Invalid）的武将落到指定城市，以在野状态出现在世界上。
        ///
        /// 与 <see cref="LeaveToWild"/> 的收尾约定保持一致：
        ///   在野武将**必须**挂靠到某个城市的在野名单（City.wildPersons）上，否则玩家搜索不到、
        ///   城池的在野人数统计也会漏掉他。先落城再改状态，因为状态的登记逻辑依赖 CurrentCity。
        ///
        /// 已登场 / 已死亡 / 已成为俘虏的武将不会被本文改变，只打一条警告。
        /// </summary>
        /// <param name="city">登场所在城市，不可为 null（在野武将必须有所在城市）</param>
        /// <returns>是否成功登场</returns>
        public bool Appear(City city)
        {
            if (city == null)
            {
                Log.Error($"武将 {Name} 登场失败：未指定所在城市");
                return false;
            }

            if (IsValid)
            {
                Log.Warning($"武将 {Name} 登场失败：已经登场");
                return false;
            }

            if (IsDead)
            {
                Log.Warning($"武将 {Name} 登场失败：武将已阵亡");
                return false;
            }

            // 【归属治理】登场 = 落到指定城并转为在野，
            // 统一走 PersonStateSystem.LeaveToWild（对应 Open311 的 person_appear -> person_set_zaiya）。
            // 内部负责：摘除残留势力/军团/部队、清命令、改身份、登记 wildPersons；
            // 原先这里手写"先落城再改 state"的顺序，容易被后续调用者改坏。
            PersonStateSystem.LeaveToWild(this, city, PersonChangeReason.Appeared);

            Log.Info($"武将 {Name} 已在 {city.Name} 登场（在野）");
            return true;
        }

        /// <summary>
        /// 下野
        /// </summary>
        public void LeaveToWild()
        {
            // 【归属治理】下野事务统一走 PersonStateSystem.LeaveToWild，
            // 由它保证无主武将的户口（BelongCity）为空、位置只记 CurrentCity、
            // 名册/部队/职务完整收尾。旧实现手写了一套并会把 BelongCity 写回落点，
            // 与"无主武将无户口"的设计冲突，这里只保留委托。
            PersonStateSystem.LeaveToWild(this, null, PersonChangeReason.LeftToWild);
        }

        public Person Escape(EscapeType escapeType = EscapeType.None, SangoObject sangoObject = null, bool quietIfNotPrisoner = false)
        {
            if (!IsPrisoner)
            {
                // 部队覆灭时清残留俘虏名册属于可恢复的兜底路径，不按 Error 中断剧本测试。
                if (!quietIfNotPrisoner)
                    Sango.Log.Error($"不是囚犯,无法逃跑!");
                // 兜底清理:状态不是俘虏却仍被挂在俘虏列表里时,要把残留引用摘掉
                CurrentCity?.RemoveCaptive(this);
                if (mBelongTroop != null)
                    mBelongTroop.RemoveCaptive(this);
                return this;
            }

            // 【与原版对齐】逃脱 / 释放 / 部队溃灭统一走 System::person_release
            //（s11_sys_scen_person.cpp:2162-2191）：
            //   原势力存活 → 送回原势力君主据点、身份转一般武将；
            //   原势力已亡 → person_set_zaiya 就地落野。
            // 关押位置（随军 / 城内俘虏名册）、势力俘虏名录的摘除也在 Release 内完成，
            // 不再在这里各写一套，避免"Escape 与 流放 / 外交交换 / 城陷释放"三处口径漂移。
            PersonStateSystem.Release(this, CurrentCity, PersonChangeReason.Released);

            // 根据逃出方式触发对应的事件
            if (escapeType == EscapeType.Escape)
            {
                Sango.Log.Info($"@人才@[{Name}]逃亡!");
                GameEvent.OnPersonEscape?.Invoke(this, BelongCity);
            }
            else if (escapeType == EscapeType.Released)
            {
                Sango.Log.Info($"@人才@[{Name}]被释放!");
                // 被释放的逻辑已经在PersonRecruit.ReleaseTarget中处理
                //
                // 【参数语义】第二个参数只有本分支会用到，且**必须是"释放方势力"**。
                // 曾经有调用方（City.SettleCaptiveFood）漏传，`as Force` 静默得到 null，
                // 下游 PlayerMessage.OnPersonRelease 直接解引用就崩；
                // 更麻烦的是它发生在 City.OnMonthStart → Scenario.OnMonthStart 链路上，
                // 一崩就把当月的俸禄 / 兵粮结算整体中断，而堆栈里看不到"谁没传参数"。
                // 这里显式记一条，新增调用点漏传时能直接定位。
                Force releaseForce = sangoObject as Force;
                if (releaseForce == null)
                {
                    Sango.Log.Warning($"*[俘虏]{Name} 被释放，但未提供释放方势力"
                        + $"（传入 {sangoObject?.GetType().Name ?? "null"}），释放播报已跳过");
                }
                GameEvent.OnPersonRelease?.Invoke(this, releaseForce);
            }
            else if (escapeType == EscapeType.TroopDestroyed)
            {
                Sango.Log.Info($"@人才@[{Name}]逃亡!");
                // 部队灭亡的情况可以在这里处理
                GameEvent.OnPersonEscape?.Invoke(this, BelongCity);
            }

            return this;
        }


        /// <summary>
        /// 获取经验
        /// </summary>
        /// <param name="add"></param>
        public void GainExp(int add)
        {
            // 【原版对齐】s11_sys_scen_person.cpp:1566-1569 person_add_exp 入口第一句：
            //     if (not utils::is_alive(self)) return;
            // 即原版任何"加武将经验"的路径都先拦死死亡武将，不会走到升级分支、
            // 更不会触发 person level up 提示。
            // 本项目 utils::is_alive 对武将读 state（DuelExternal.cs:76），故等价于 IsDead。
            if (IsDead)
                return;

            // 【特技】武将等级经验倍率（PersonAddExpFactor type=0，如"五维经验翻倍"）
            // 只缩放正数，惩罚类扣经验（负值）原样保留，与剧情口径一致
            if (featureExpFactor != 100)
                add = ScaleExpGain(add, featureExpFactor / 100f);

            // 【性格】学习速度 × 成长速度共同影响经验获取量
            //（冷静型学得更快，莽撞型偏慢）
            if (mPersonality != null)
            {
                int scale = 100;
                if (mPersonality.learnSpeedScale > 0)
                    scale = scale * mPersonality.learnSpeedScale / 100;
                if (mPersonality.growthScale > 0)
                    scale = scale * mPersonality.growthScale / 100;

                if (scale != 100 && scale > 0)
                {
                    long scaled = (long)add * scale / 100;
                    if (scaled > int.MaxValue) scaled = int.MaxValue;
                    add = (int)scaled;
                }
            }

            Exp += add;
            if (Level.Next == null)
                return;
            while (Level.exp > 0)
            {
                if (Exp > Level.exp)
                {
                    if (Level.Next != null)
                    {
                        // 【符号修复】原写法 `Exp = Level.exp - Exp` 把"剩余经验"算成了负数
                        // （Exp 必然大于 Level.exp 才进这个分支），升级后经验被清零成负值，
                        // 下次获得经验要先补回欠账，表现是"等级越高越升不动"。
                        // 正确语义：扣掉本级所需，保留溢出部分。
                        Exp -= Level.exp;
                        Level = Level.Next;
                    }
                    else
                        break;
                    Sango.Log.Info($"@个人@{Name}升级到{Level.Id}级");
                    GameEvent.OnPersonLevelUp?.Invoke(this);
                }
                else
                    break;
            }
        }

        public void GainMerit(int m)
        {
            merit += m;
        }

        /// <summary>
        /// 执行内政工作时，按"工作类型 → 对应属性"给能力经验
        /// （例：训练给武力、农业给政治，见 <see cref="GetJobAttribute"/>）。
        /// 每次的获取量由 <see cref="GetJobAttributeExp"/> 给出的**固定值**决定
        /// （对齐 Open311 的 person_add_stat_exp 常量，不再走 <c>GainValueConfig</c> 的随机区间）。
        /// 上限仍由 ScenarioVariables.MaxAttributeGet 统一控制（在 PersonAttributeValue.SetExp 里封顶）。
        /// </summary>
        public void GainJobAttributeExp(int jobId)
        {
            // 【原版对齐】s11_sys_scen_person.cpp:1566-1569 person_add_exp 入口：
            //     if (not utils::is_alive(self)) return;
            // 能力经验（person_add_stat_exp）在原版同样被这个总守卫拦住，
            // 死亡武将不会因为"工作结算晚一拍"再涨属性。
            if (IsDead)
                return;

            Scenario scenario = Scenario.Cur;
            if (scenario == null) return;

            PersonAttributeValue attr = GetJobAttribute(jobId);
            if (attr == null) return;

            int exp = GetJobAttributeExp(jobId);
            if (exp <= 0) return;

            // 剧本参数 + 特技常驻倍率（PersonAddExpFactor type=1，与战斗 / 舌战 / 培育同一口径）
            exp = ScaleExpGain(exp, GetAttributeExpGainFactor() * (featureAttributeExpFactor / 100f));
            if (exp <= 0) return;

            attr.SetExp(attr.valueExp + exp, scenario);
        }

        /// <summary>
        /// 每项工作给出的属性经验值（**固定值**，对齐 Open311 的 person_add_stat_exp）。
        ///
        /// 原实现取 <c>GainValueConfig</c> 的区间随机值（该 GainPlace 项已删除），
        /// 而原版每个命令都是写死的常量，逐条对照如下：
        /// <list type="table">
        /// <item><term>训练 drill</term><description>武力 +2（s11_sys_person_order_military.cpp:91）</description></item>
        /// <item><term>巡查 patrol</term><description>魅力 +2（s11_sys_person_order_city.cpp:501）</description></item>
        /// <item><term>商人 merchant</term><description>政治 +5（s11_sys_person_order_city.cpp:1466）</description></item>
        /// <item><term>生产兵装 produce</term><description>智力 +4（s11_sys_person_order_city.cpp:885）</description></item>
        /// <item><term>交易 trade</term><description>智力 +2（s11_sys_person_order_city.cpp:764）</description></item>
        /// <item><term>开发 develop</term><description>政治 +exp（设施相关，本项目无设施，取 2 近似）</description></item>
        /// <item><term>搜索 search</term><description>政治 +1（s11_sys_person_order_personnel.cpp:582）</description></item>
        /// </list>
        /// </summary>
        /// <param name="jobId">工作类型 Id</param>
        /// <returns>属性经验值</returns>
        static int GetJobAttributeExp(int jobId)
        {
            switch ((CityJobType)jobId)
            {
                // 武力 +2 —— military.cpp:91
                case CityJobType.TrainTroops:
                    return 2;

                // 魅力 +2 —— city.cpp:501
                case CityJobType.Inspection:
                    return 2;

                // 政治 +5 —— city.cpp:1466
                case CityJobType.TradeFood:
                    return 5;

                // 智力 +4 —— city.cpp:885
                case CityJobType.CreateItems:
                case CityJobType.CreateMachine:
                case CityJobType.CreateBoat:
                    return 4;

                // 智力 +2（生产马走同一套 produce 流程的一段，取 trade 档位近似）
                case CityJobType.CreateHorse:
                    return 2;

                // 政治 +1 —— personnel.cpp:582
                case CityJobType.Searching:
                    return 1;

                // 政治 +2 —— develop（原文为设施产出相关的变量，本项目无设施表，取 2）
                case CityJobType.Farming:
                case CityJobType.Develop:
                case CityJobType.Build:
                case CityJobType.UpgradeBuilding:
                    return 2;

                // 统率 +2（征兵 / 编队属军事调度，原版对应段未单列常量，取训练档位）
                case CityJobType.RecruitTroops:
                case CityJobType.MakeTroop:
                case CityJobType.MakeTansport:
                    return 2;

                // 魅力 +2（登用走人事，原版 employ 段未单列常量，取巡查档位）
                case CityJobType.RecruitPerson:
                    return 2;

                // 政治 +2（派遣属人事调度）
                case CityJobType.TransformPerson:
                    return 2;

                default:
                    return 1;
            }
        }

        /// <summary>工作类型 → 对应属性（没有对应关系时返回 null，表示这项工作不给能力经验）</summary>
        PersonAttributeValue GetJobAttribute(int jobId)
        {
            switch ((CityJobType)jobId)
            {
                // 武力：训练部队
                case CityJobType.TrainTroops:
                    return strength;

                // 统率：征兵 / 组建部队 / 生产马
                case CityJobType.RecruitTroops:
                case CityJobType.MakeTroop:
                case CityJobType.MakeTansport:
                case CityJobType.CreateHorse:
                    return command;

                // 智力：生产兵器 / 造船 / 生产兵装 / 研究
                // —— 原版 produce 给智力 +4（city.cpp:885）
                case CityJobType.CreateMachine:
                case CityJobType.CreateBoat:
                case CityJobType.CreateItems:
                case CityJobType.Research:
                    return intelligence;

                // 政治：农业 / 商业 / 交易 / 建造 / 升级建筑 / 派遣 / **搜索**
                // 原版：
                //   · develop 给政治（city.cpp:232）
                //   · merchant 给政治 +5（city.cpp:1466）
                //   · search 给政治 +1（personnel.cpp:582）
                // 搜索原先被错划到智力，本次修正。
                case CityJobType.Farming:
                case CityJobType.Develop:
                case CityJobType.TradeFood:
                case CityJobType.Searching:
                case CityJobType.Build:
                case CityJobType.UpgradeBuilding:
                case CityJobType.TransformPerson:
                    return politics;

                // 魅力：巡查 / 登用
                case CityJobType.Inspection:
                case CityJobType.RecruitPerson:
                    return glamour;

                default:
                    return null;
            }
        }

        /// <summary>
        /// 给某一项能力加经验（武力 / 智力 / 统率 / 政治 / 魅力）。
        ///
        /// 【原版对齐】s11_sys_scen_unit.cpp:1380-1389 <c>unit_add_exp</c>：
        /// <code>
        /// for (int i = 0; i &lt; PersonStatType_Max; i++)
        /// {
        ///     int value = exp->stat_exp[i];
        ///     if (value &gt; 0) person_add_stat_exp(person, i, value, false);
        /// }
        /// </code>
        /// 数值直接取 Exp 表（<see cref="CombatExpTable"/>）对应事件行的 stat_exp 字段。
        /// </summary>
        /// <param name="statType">
        /// 原版 PersonStatType 顺序：0 统率 / 1 武力 / 2 智力 / 3 政治 / 4 魅力。
        /// **不要**用 Duel / Debate 命名空间下的同名枚举，它们顺序不同（0 武力 / 1 智力 / 2 统率 / 3 政治）。
        /// </param>
        /// <param name="exp">本次增加的能力经验，&lt;= 0 直接返回</param>
        public void GainStatExp(int statType, int exp)
        {
            if (exp <= 0) return;
            if (Scenario.Cur == null) return;

            // 剧本参数 + 特技常驻倍率（PersonAddExpFactor type=1）：
            // 0 = 完全不获得。只缩放正数，负值（惩罚）不受影响。
            exp = ScaleExpGain(exp, GetAttributeExpGainFactor() * (featureAttributeExpFactor / 100f));
            if (exp <= 0) return;

            PersonAttributeValue attribute = GetStatAttributeValue(statType);
            if (attribute == null) return;

            long next = (long)attribute.valueExp + exp;
            if (next > ushort.MaxValue) next = ushort.MaxValue;

            attribute.SetExp((ushort)next, Scenario.Cur);
        }

        /// <summary>原版 PersonStatType 索引 → 能力数据（越界返回 null）</summary>
        PersonAttributeValue GetStatAttributeValue(int statType)
        {
            switch (statType)
            {
                case 0: return command;
                case 1: return strength;
                case 2: return intelligence;
                case 3: return politics;
                case 4: return glamour;
                default: return null;
            }
        }

        /// <summary>
        /// 给某一项兵种适性加经验。
        /// <paramref name="influenceAbility"/> 直接用 TroopType.influenceAbility（= AbilityType），
        /// 所以"部队用的什么兵种就练哪一项适性"，不需要另写映射。
        /// 成长量取自 Exp 表的 heishu_exp 字段（<see cref="CombatExpTable"/>）。
        /// </summary>
        public void GainAbilityExp(int influenceAbility, int exp)
        {
            if (exp <= 0) return;
            if (Scenario.Cur == null) return;

            // 剧本参数 + 特技常驻倍率（PersonAddExpFactor type=2）：0 = 完全不获得。
            // 本方法是适性经验的唯一入口（战斗 heishu_exp / 事件 / 培育都走它），
            // 所以倍率只需在这里乘一次即可覆盖全部来源。
            exp = ScaleExpGain(exp, GetAbilityExpGainFactor() * (featureAbilityExpFactor / 100f));
            if (exp <= 0) return;

            PersonAbilityValue ability = GetAbilityValue(influenceAbility);
            if (ability == null) return;

            long next = (long)ability.valueExp + exp;
            if (next > ushort.MaxValue) next = ushort.MaxValue;

            ability.SetExp((ushort)next);
        }

        // ==================== 经验倍率（剧本参数） ====================

        /// <summary>
        /// 读剧本参数里的「能力经验获取倍率」。
        /// 无剧本上下文（编辑器预览 / 纯逻辑推演）时按 1 处理；负数按 0。
        /// </summary>
        public static float GetAttributeExpGainFactor()
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.Variables == null)
                return 1f;
            float factor = scenario.Variables.attributeExpGainFactor;
            return factor < 0f ? 0f : factor;
        }

        /// <summary>
        /// 读剧本参数里的「兵种适性经验获取倍率」。
        /// 无剧本上下文时按 1 处理；负数按 0。
        /// </summary>
        public static float GetAbilityExpGainFactor()
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.Variables == null)
                return 1f;
            float factor = scenario.Variables.abilityExpGainFactor;
            return factor < 0f ? 0f : factor;
        }

        /// <summary>
        /// 按倍率缩放一次经验增量。
        ///
        /// 【为什么统一收在这里】能力经验有 4 个写入口（战斗 GainStatExp / 内政 GainJobAttributeExp /
        /// 舌战 DebateGameSystem.PersonAddStatExp / 培育 AbilityStudySystem.ApplyBaseStat），
        /// 逐个手写缩放迟早漏掉一处；所有入口都调本方法，口径就只剩一份。
        ///
        /// 三个边界：
        ///   · 只缩放**正数**；0 与负值（惩罚）原样返回，不受"获取倍率"影响；
        ///   · 倍率配 0 → 返回 0（完全不获得）；
        ///   · 用 double 计算再夹到 int：倍率可能被剧本 JSON 手改成极大值，
        ///     直接 float → int 是未定义行为。
        /// </summary>
        /// <param name="exp">原始经验增量</param>
        /// <param name="factor">倍率（0 表示不获得）</param>
        /// <returns>缩放后的增量</returns>
        public static int ScaleExpGain(int exp, float factor)
        {
            if (exp <= 0)
                return exp;
            if (factor == 1f)
                return exp;
            if (factor <= 0f)
                return 0;

            double scaled = exp * (double)factor;
            if (scaled >= int.MaxValue)
                return int.MaxValue;
            return (int)System.Math.Round(scaled, System.MidpointRounding.AwayFromZero);
        }

        /// <summary>兵种适性类型（AbilityType）→ 对应的适性数据（无对应返回 null）</summary>
        PersonAbilityValue GetAbilityValue(int influenceAbility)
        {
            switch ((AbilityType)influenceAbility)
            {
                case AbilityType.Spear: return spearLv;
                case AbilityType.Halberd: return halberdLv;
                case AbilityType.Crossbow: return crossbowLv;
                case AbilityType.Ride: return rideLv;
                case AbilityType.Water: return waterLv;
                case AbilityType.Machine: return machineLv;
                default: return null;
            }
        }

        /// <summary>
        /// 取本剧本允许的最大生效特技数。
        /// 拿不到剧本（编辑器预览 / 单测）时回落到缺省值 3；配 &lt;= 0 表示不限制。
        /// </summary>
        /// <returns>最大生效数量；&lt;= 0 表示不限制</returns>
        public static int GetMaxActiveFeatureCount()
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.Variables == null)
                return ScenarioVariables.DefaultMaxActiveFeatureCount;
            return scenario.Variables.maxActiveFeatureCount;
        }

        /// <summary>
        /// 实际生效的特技数量。
        ///
        /// 【为什么不是 FeatureList.Count】剧本参数 <see cref="ScenarioVariables.maxActiveFeatureCount"/>
        /// 会把**只有前 N 个特技生效**这条规则套在每名武将身上。所有"装配动作 / 条件判定"
        /// 的遍历都必须用本属性代替 <c>FeatureList.Count</c>，否则超出上限的特技依然会起作用。
        ///
        /// 【数据不删除】超出的特技仍留在 <see cref="FeatureList"/> 里（存档完整保留），
        /// 只是处于休眠状态；把上限调大后会立刻恢复。
        ///
        /// 【外部来源不受限】装备 / 官职附加的特技**不占名额**，排在名单之外也一样生效：
        /// 装配走 <see cref="CollectEffectiveFeatures"/>，存在性判定走 <see cref="HasFeature(int)"/>，
        /// 两者都对本属性之外的外部来源补了一遍。
        /// </summary>
        public int ActiveFeatureCount
        {
            get
            {
                if (FeatureList == null || FeatureList.Count == 0)
                    return 0;

                int max = GetMaxActiveFeatureCount();
                if (max <= 0 || max >= FeatureList.Count)
                    return FeatureList.Count;

                return max;
            }
        }

        /// <summary>
        /// 武将当前等级。
        ///
        /// 【为什么要有这个包装】<see cref="LevelId"/> 是存档值，<see cref="Level"/> 是解析出来的
        /// <see cref="PersonLevel"/> 对象，两者在正常流程里一致；但剧本编辑器 / 单测里可能出现
        /// "只赋了 Id 没解析对象"或反之的状态，这里统一以对象为准、对象缺失才退回 Id，
        /// 避免解锁判定在两套数据源之间摇摆。
        /// </summary>
        /// <returns>等级数值，未设置时为 0</returns>
        public int GetLevel()
        {
            if (Level != null)
                return Level.Id;
            return LevelId;
        }

        /// <summary>
        /// 解析 <see cref="FeatureUnlockConditionsJson"/> 到 <see cref="featureUnlockConditions"/>。
        ///
        /// 【调用时机】<see cref="OnScenarioPrepare"/>，必须排在
        /// <see cref="FeatureList"/> 解析之后、<see cref="InitPersonActions"/> 之前 ——
        /// 装配动作时就要按解锁状态过滤，晚了会让未解锁特技先挂上一次事件订阅。
        ///
        /// 【重复槽位】同一个 slot 配多条时后写的覆盖先写的（方便剧本 JSON 对基础武将库做增量覆盖）。
        /// 【配置错误】<see cref="FeatureUnlockCondition.Init"/> 返回 false 的条目静默跳过，
        /// 该槽位回落剧本参数；条件类名写错的条目自行打错误日志。
        /// </summary>
        void ParseFeatureUnlockConditions()
        {
            featureUnlockConditions = null;
            if (FeatureUnlockConditionsJson == null || FeatureUnlockConditionsJson.Count == 0)
                return;

            List<FeatureUnlockCondition> list = new List<FeatureUnlockCondition>(FeatureUnlockConditionsJson.Count);
            for (int i = 0; i < FeatureUnlockConditionsJson.Count; i++)
            {
                JObject obj = FeatureUnlockConditionsJson[i] as JObject;
                if (obj == null)
                    continue;

                FeatureUnlockCondition conf = new FeatureUnlockCondition();
                if (!conf.Init(obj, this))
                    continue;

                // 同槽位覆盖：后写者生效
                int exist = -1;
                for (int j = 0; j < list.Count; j++)
                {
                    if (list[j].slot == conf.slot)
                    {
                        exist = j;
                        break;
                    }
                }

                if (exist >= 0)
                    list[exist] = conf;
                else
                    list.Add(conf);
            }

            if (list.Count > 0)
                featureUnlockConditions = list;
        }

        /// <summary>
        /// 取指定特技槽位的个性化解锁配置。
        /// </summary>
        /// <param name="slot">槽位下标（0 起）</param>
        /// <returns>配置项；该槽没有个性化配置时返回 null</returns>
        public FeatureUnlockCondition GetFeatureUnlockCondition(int slot)
        {
            if (featureUnlockConditions == null)
                return null;

            for (int i = 0; i < featureUnlockConditions.Count; i++)
            {
                if (featureUnlockConditions[i].slot == slot)
                    return featureUnlockConditions[i];
            }
            return null;
        }

        /// <summary>
        /// 第 <paramref name="slot"/> 个特技槽是否已解锁。
        ///
        /// 【判定优先级】武将个性配置（<see cref="FeatureUnlockConditionsJson"/>）优先；
        /// 该槽没配时才回落剧本参数 <see cref="ScenarioVariables.skillSlotUnlockLevels"/>
        /// 的等级门槛（超范围取末位）。
        ///
        /// 【与名额的关系】本方法只回答"这个槽位能不能用"，不回答"这个槽位还算不算在名额内"——
        /// 名额仍由 <see cref="ActiveFeatureCount"/> 单独把关，两者是相乘关系。
        ///
        /// 【额外附加不受影响】<see cref="extra_feature_list"/>（装备 / 官职）不占槽位、不参与解锁判定。
        ///
        /// 【原版无对应实现】Open311 判定能否学特技只看 <c>!person->has_skill(skill_id)</c>
        /// （s11_sys_scen_ability.cpp:60-64），没有槽位与解锁等级；本项目的"名额 + 解锁"两层
        /// 限制属于自创，因此这里不引用原版出处，只保证与原版的"学到即永久拥有"不冲突 ——
        /// 解锁后特技数据一直都在（FeatureList 不删），升级即恢复生效，无需重新学习。
        /// </summary>
        /// <param name="slot">槽位下标（0 起）</param>
        /// <returns>已解锁返回 true</returns>
        public bool IsFeatureSlotUnlocked(int slot)
        {
            if (slot < 0)
                return false;

            FeatureUnlockCondition conf = GetFeatureUnlockCondition(slot);
            if (conf != null)
                return conf.Check(this);

            int needLevel = ScenarioVariables.GetSkillSlotUnlockLevel(slot);
            if (needLevel <= 0)
                return true;

            return GetLevel() >= needLevel;
        }

        /// <summary>
        /// 特技解锁状态可能翻转后的统一刷新入口。
        ///
        /// 【什么时候必须调】任何可能让 <see cref="IsFeatureSlotUnlocked"/> 结果变化的操作：
        /// 等级变化（当前只有事件的"设置等级"效果）、属性变化（解锁条件里配了属性比较时）、
        /// 势力 / 性别等条件依赖项变化。
        ///
        /// 【为什么必须显式刷】特技效果不是"用时再查"的，而是在
        /// <see cref="InitPersonActions"/> / <c>Troop.InitActionList</c> /
        /// <c>City.InitPersonAction</c> 里**一次性订阅事件**完成的。
        /// 解锁瞬间数据已经变了，订阅表却还是旧的 —— 不重建就表现为
        /// "界面显示已解锁、实际没有任何效果"，要等到部队下次 ResetActionAndStatus
        /// 或城池下回合结算才会补上。
        ///
        /// 【三层重建的代价】
        ///   · 个人关系类：<see cref="InitPersonActions"/> 只清自己那张表，代价很小；
        ///   · 部队类：<c>Troop.ResetActionAndStatus</c> 会连 <c>CalculateAttribute</c>
        ///     一起重算，量级是 O(队员数)，但一回合只会在"设置等级"这种低频事件里发生；
        ///   · 城池类：<c>City.InitPersonAction</c> 是 O(在城武将数)。城池本身在
        ///     <c>City.OnForceTurnEnd</c> 每回合都会重建一次，这里多调一次只是为了
        ///     让"事件发生在回合中间"时也能当场生效，不必等到下回合。
        /// </summary>
        public void RefreshFeatureUnlockState()
        {
            InitPersonActions();

            Troop troop = mBelongTroop;
            if (troop != null)
                troop.ResetActionAndStatus();   // 内部自带 isCleared 守卫，已收尾的部队是空转

            City city = BelongCity ?? CurrentCity;
            if (city != null)
                city.InitPersonAction();
        }

        /// <summary>
        /// 第 <paramref name="slot"/> 个特技槽的解锁条件说明（界面展示用）。
        ///
        /// 【文案优先级】武将配置里的 <c>desc</c> → 剧本参数的等级门槛文案 → 空串（已解锁，无需提示）。
        /// </summary>
        /// <param name="slot">槽位下标（0 起）</param>
        /// <returns>中文说明；该槽无需提示时返回空串</returns>
        public string GetFeatureUnlockDesc(int slot)
        {
            if (slot < 0)
                return string.Empty;

            FeatureUnlockCondition conf = GetFeatureUnlockCondition(slot);
            if (conf != null)
            {
                if (!string.IsNullOrEmpty(conf.desc))
                    return conf.desc;
                return "未满足该特技的解锁条件";
            }

            int needLevel = ScenarioVariables.GetSkillSlotUnlockLevel(slot);
            if (needLevel <= 0)
                return string.Empty;

            return $"武将达到 {needLevel} 级解锁";
        }

        /// <summary>
        /// 取特技的显示名（未解锁时套灰色富文本），供列表 / 详情 / 招募等只显示名字的界面复用。
        ///
        /// 【为什么要判断 Contains("&lt;color=")】<see cref="Feature.Name"/> 对"没有 actionEntities 的
        /// 特技"本来就返回 &lt;color=#6D6D6D&gt; 包起来的字符串，再包一层会形成嵌套 &lt;color&gt; 标签，
        /// Unity 富文本对嵌套同标签的显示不稳定（会出现颜色不生效或整段变透明）。
        /// </summary>
        /// <param name="person">武将</param>
        /// <param name="slot">特技槽位下标（0 起）</param>
        /// <returns>可直接赋给 Text 的字符串；无该槽时返回空串</returns>
        public static string GetFeatureDisplayName(Person person, int slot)
        {
            if (person == null || person.FeatureList == null)
                return string.Empty;
            if (slot < 0 || slot >= person.FeatureList.Count)
                return string.Empty;

            Feature feature = person.FeatureList[slot];
            if (feature == null)
                return string.Empty;

            string name = feature.Name;
            if (string.IsNullOrEmpty(name))
                return string.Empty;

            if (person.IsFeatureSlotUnlocked(slot) || name.Contains("<color="))
                return name;

            return $"<color=#6D6D6D>{name}</color>";
        }

        /// <summary>
        /// 特技是否已达本剧本上限（不能再通过培育学习新特技）。
        /// 上限配 &lt;= 0（不限制）时恒为 false。
        ///
        /// 【只算 FeatureList】<see cref="extra_feature_list"/>（装备 / 官职附加）不计入 ——
        /// 否则穿上带特技的装备后武将就学不了新特技了，而这件装备随时可能被换掉。
        /// </summary>
        public bool IsFeatureFull
        {
            get
            {
                int max = GetMaxActiveFeatureCount();
                if (max <= 0)
                    return false;
                return FeatureList != null && FeatureList.Count >= max;
            }
        }

        /// <summary>
        /// 是否拥有指定特技（自带 + 额外附加）。
        ///
        /// 【查找顺序】
        ///   ① <see cref="FeatureList"/> 的前 <see cref="ActiveFeatureCount"/> 个（受剧本特技名额截断，
        ///      超出名额的自带特技处于休眠状态，查不到）；
        ///   ② <see cref="extra_feature_list"/> 全量（装备 / 官职附加，不占名额、总是生效）。
        /// 两份列表都按 <see cref="Feature.ContainsId"/> 展开混合组 —— "强运"这类效果写在代码里的
        /// 特技没有 actionEntities，若被包在混合组里，只查顶层 Id 会永远查不到。
        /// </summary>
        /// <param name="id">特技 Id</param>
        /// <returns>存在该特技返回 true</returns>
        public bool HasFeature(int id)
        {
            return HasFeature(id, false);
        }

        /// <summary>
        /// 是否拥有指定特技（可选是否把"未解锁槽位"也算进来）。
        ///
        /// 【两种口径必须分开，否则会重复授予】
        ///   · <paramref name="includeLocked"/> = false（默认）：**效果口径** ——
        ///     未解锁 / 超出名额的特技不生效，按"没有"处理。装备条件、事件条件、
        ///     AI 决策、战法条件都走这一档；
        ///   · <paramref name="includeLocked"/> = true：**数据口径** ——
        ///     <see cref="FeatureList"/> 里凡是存在就算"拥有"，不管名额与解锁。
        ///     **培育 / 事件授予的查重必须用这一档**：特技对象已经在列表里了，
        ///     只是暂时没解锁，再 Add 一次就会变成两条同名特技（解锁后两份效果叠加）。
        /// </summary>
        /// <param name="id">特技 Id</param>
        /// <param name="includeLocked">是否把未解锁 / 超出名额的自带特技也算作拥有</param>
        /// <returns>存在该特技返回 true</returns>
        public bool HasFeature(int id, bool includeLocked)
        {
            // ① 自带
            if (FeatureList != null)
            {
                // 数据口径查全表（名额外的数据同样不能再加一条）
                int count = includeLocked ? FeatureList.Count : ActiveFeatureCount;
                int total = FeatureList.Count;
                for (int i = 0; i < count && i < total; i++)
                {
                    // 【效果口径】槽位未解锁 = 效果不存在，不参与"拥有"判定，
                    // 否则装备条件 / 事件条件 / AI 决策会按"已拥有"放行，效果却不装配。
                    if (!includeLocked && !IsFeatureSlotUnlocked(i))
                        continue;

                    if (Feature.ContainsId(FeatureList[i], id, 0))
                        return true;
                }
            }

            // ② 额外附加（全量）
            if (extra_feature_list != null)
            {
                for (int i = 0; i < extra_feature_list.Count; i++)
                {
                    if (Feature.ContainsId(extra_feature_list[i], id, 0))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 忠诚的内部上限（原版 max_person_loyalty_ = 255，s11_db.h:178）。
        /// 注意这是**内部值**上限，不是玩家看到的上限：显示层统一用
        /// <see cref="PersonSortFunction.SortByLoyalty"/> 的 Math.Min(100, …) 截断。
        /// </summary>
        public const int MaxLoyalty = 255;

        /// <summary>
        /// 增减忠诚并把结果钳制在 0..<see cref="MaxLoyalty"/>，返回钳制后的新值。
        ///
        /// 【对齐原版 System::person_add_loyalty（s11_sys_scen_person.cpp:1182-1190）】
        /// 原版是 <c>clamp(n + value, 0, max_person_loyalty_)</c>，上限 255 而不是 100 ——
        /// 配偶 / 义兄弟（person_reset_loyalty 设 >=150）、亲爱（>=120）、君主（>=250）
        /// 这些"死忠"在内部本来就是**超过 100** 的，玩家看到的 100 只是显示层截断。
        /// 旧实现钳在 0..100，会让上述三档无法表达，也让"死忠被打到 100 以下再拉回"
        /// 这类判定失去缓冲（忠臣与刚好 100 的人在被离间后没有区别）。
        /// 下限仍为 0，与原版一致。
        /// </summary>
        /// <param name="v">忠诚变化量，可为负</param>
        /// <returns>钳制后的最新忠诚值</returns>
        public int AddLoyalty(int v)
        {
            loyalty += v;
            if (loyalty < 0)
                loyalty = 0;
            else if (loyalty > MaxLoyalty)
                loyalty = MaxLoyalty;
            return loyalty;
        }

        /// <summary>
        /// 当前任务的目标城。
        ///
        /// 不同任务把目的地存在不同字段里（见 UpdateMission 的各个分支），
        /// 这里集中解析，供 UI 与"剩余天数"复用。
        /// </summary>
        /// <returns>目标城；没有目标或目标不是城时返回 null</returns>
        public City GetMissionTargetCity()
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || missionType == 0)
                return null;

            switch ((MissionType)missionType)
            {
                // 这三个的目的地直接是城 Id
                case MissionType.PersonReturn:
                case MissionType.PersonDiplomacy:
                case MissionType.PersonCityStrategy:
                    return scenario.citySet.Get(missionTarget);

                // 登用任务：missionTarget 是被登用的武将，目的地城在 missionParams1
                case MissionType.PersonRecruitPerson:
                    return scenario.citySet.Get(missionParams1);

                default:
                    return null;
            }
        }

        /// <summary>
        /// 任务剩余天数估算（城间邻接步数 × 10 日，与项目里 DistanceDays 的口径一致）。
        ///
        /// 没有任务、没有目标城、或已经站在目标城时返回 0。
        /// 注意这是"按当前图距估算"，不是精确倒计时 —— 逐回合推进时它会自然变小。
        /// </summary>
        /// <returns>剩余天数</returns>
        public int RemainMissionDays()
        {
            if (missionType == 0)
                return 0;

            City dest = GetMissionTargetCity();
            if (dest == null)
                return 0;

            City from = CurrentCity;
            if (from == null || from == dest)
                return 0;

            int distance = from.Distance(dest);
            return distance > 0 ? distance * 10 : 0;
        }

        /// <summary>
        /// 是否处于"在路上"状态（有任务、且人不在任务的终点）。
        ///
        /// 与 IsFree 的区别：IsFree 判"能不能派活"，本项判"是不是正在赶路"。
        /// 用途是让人物面板把 PersonReturn 显示成"移动中"而不是"返回"。
        /// </summary>
        /// <returns>是否在途</returns>
        public bool IsOnTheWay()
        {
            if (missionType == 0 || mBelongTroop != null || IsPrisoner || IsDead)
                return false;

            City dest = GetMissionTargetCity();
            if (dest == null)
                return false;

            return CurrentCity != null && CurrentCity != dest;
        }

        /// <summary>
        /// 是否被指定势力"禁止仕官"（对应 Open311 的 banned_kunshu_id 读侧）。
        ///
        /// 语义：刚从该势力离开的人，半年内不能被重新登用回去。
        /// 判定以 <see cref="BanTimer"/> 为准：归零后君主 Id 会被清成 -1，
        /// 因此老存档里残留的 BannedKunshuId 不会永久生效。
        /// </summary>
        /// <param name="force">目标势力</param>
        /// <returns>是否禁止仕官</returns>
        public bool IsBannedFrom(Force force)
        {
            if (force == null || BanTimer <= 0)
                return false;
            return BannedKunshuId > 0 && BannedKunshuId == force.Governor;
        }


        /// <summary>
        /// 惰性创建特技列表 —— **只在真的要写入第一个特技时**调用。
        ///
        /// 【为什么不是构造时就建】无特技武将在剧本解析后 <see cref="FeatureList"/> 为 null
        /// （见 <see cref="OnScenarioPrepare"/> 的注释）。千人规模里绝大多数武将没有特技，
        /// 若统一 new 一个空 <see cref="SangoObjectList{T}"/>（对象头 + 内部 List 数组），
        /// 就是一份纯浪费的内存。因此保持 null，等到第一次授予特技时再分配。
        ///
        /// 【谁该调用】任何要往列表里 Add 的路径（培育授予、事件授予）。
        /// 只读路径不需要 —— <see cref="HasFeature(int)"/> / <see cref="ActiveFeatureCount"/> /
        /// <see cref="IsFeatureFull"/> 都已把 null 当"没有特技"处理。
        /// </summary>
        public void EnsureFeatureList()
        {
            if (FeatureList == null)
                FeatureList = new SangoObjectList<Feature>();
        }

        /// <summary>
        /// 个人特技装配的复用缓冲（避免每次 InitPersonActions 都 new List）。
        /// 只在 <see cref="InitPersonActions"/> 内使用，不重入。
        /// </summary>
        [JsonIgnore] List<Feature> tempPersonFeatures;

        /// <summary>
        /// 是否已经拥有指定 Id 的特技（自带 + 额外附加，不受生效名额截断）。
        ///
        /// 与 <see cref="HasFeature(int)"/> 的区别：本方法**不看生效名额**，
        /// 用于"并入去重"这类需要看全表的场合。
        /// </summary>
        /// <param name="featureId">特技 Id</param>
        /// <returns>已拥有返回 true</returns>
        public bool HasFeatureById(int featureId)
        {
            if (FeatureList != null)
            {
                for (int i = 0; i < FeatureList.Count; i++)
                {
                    Feature feature = FeatureList[i];
                    if (feature != null && feature.Id == featureId)
                        return true;
                }
            }

            if (extra_feature_list != null)
            {
                for (int i = 0; i < extra_feature_list.Count; i++)
                {
                    Feature feature = extra_feature_list[i];
                    if (feature != null && feature.Id == featureId)
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 收集"当前环境生效"的特技（自带 + 额外附加合并后按 kind 展开）。
        ///
        /// 这是所有生效点（部队 / 城池 / 城市生产 / 个人）的**唯一取数接口**：
        ///   · <see cref="FeatureList"/> 只取前 <see cref="ActiveFeatureCount"/> 个（剧本特技名额）；
        ///   · <see cref="extra_feature_list"/>（装备 / 官职附加）全量生效、不占名额；
        ///   · 两份列表都按 <see cref="Feature.CollectEffective"/> 展开混合组，
        ///     只输出 kind 命中 <paramref name="kindMask"/> 的特技。
        /// </summary>
        /// <param name="kindMask">本环境接收的 kind 位掩码（<see cref="Feature.KindMask"/>）</param>
        /// <param name="result">输出列表（调用方负责清空与复用）</param>
        public void CollectEffectiveFeatures(int kindMask, List<Feature> result)
        {
            if (result == null)
                return;

            // ① 自带（受名额截断）
            if (FeatureList != null)
            {
                int count = ActiveFeatureCount;
                int total = FeatureList.Count;
                for (int i = 0; i < count && i < total; i++)
                {
                    // 【槽位未解锁 = 不生效】这是"只有已解锁的特技才展示效果"的唯一落点：
                    // 部队 / 城池 / 内政 / 个人关系四层的装配都从这里取数，
                    // 跳过即等于该特技的效果完全不存在（升到等级后自动恢复，无需重新学习）。
                    if (!IsFeatureSlotUnlocked(i))
                        continue;

                    Feature.CollectEffective(FeatureList[i], kindMask, result, 0);
                }
            }

            // ② 额外附加（全量、不占名额）
            if (extra_feature_list != null)
            {
                for (int i = 0; i < extra_feature_list.Count; i++)
                {
                    Feature.CollectEffective(extra_feature_list[i], kindMask, result, 0);
                }
            }
        }

        /// <summary>
        /// 同步"外部来源特技"到 <see cref="extra_feature_list"/>。
        ///
        /// 【来源】装备（武器 / 铠甲 / 马匹 / 宝物）与官职（<see cref="Official.addFeatures"/>），
        /// 新增外部来源时在本方法里追加一行收集即可。
        /// 【流程】整表清空后按当前来源全量重算 —— 换装 / 任免 / 读档都走同一条路径，不会残留。
        /// 【去重】目标特技已在 FeatureList 或 extra_feature_list 里就跳过 ——
        /// 所以卸下装备 / 罢官时不会误删自带的那个，也不会出现"同一特技两份"。
        /// 【不保存】extra_feature_list 标了 [JsonIgnore]，读档后由本方法按读回来的装备 / 官职重建。
        /// 【引用而非副本】Feature 是剧本公共数据，这里只读不写，直接共享引用即可。
        /// </summary>
        void SyncExtraFeatures()
        {
            // ① 清空上一次收集的附加特技（清完没人用就把容器丢掉，保持"没有就为 null"）
            if (extra_feature_list != null)
            {
                extra_feature_list.Clear();
                extra_feature_list = null;
            }

            // ② 装备
            AppendFeatures(EquippedWeapon?.features);
            AppendFeatures(EquippedArmor?.features);
            AppendFeatures(EquippedHorse?.features);
            AppendFeatures(EquippedTreasure?.features);

            // ③ 本命 / 先天（专属拥有者，不占普通槽）
            AppendFeatures(destiny_feature_list);

            // ④ 官职
            AppendFeatures(Official?.addFeatures);
        }

        /// <summary>
        /// 把一组外部来源特技并入 extra_feature_list（按 Id 去重）。
        /// </summary>
        /// <param name="source">来源列表（装备 features / 官职 addFeatures），可为 null</param>
        void AppendFeatures(SangoObjectList<Feature> source)
        {
            if (source == null)
                return;

            for (int i = 0; i < source.Count; i++)
            {
                Feature feature = source[i];
                if (feature == null)
                    continue;

                // 去重：武将本身已有同一特技（或已被其它来源并入）就不重复添加
                if (HasFeatureById(feature.Id))
                    continue;

                if (extra_feature_list == null)
                    extra_feature_list = new SangoObjectList<Feature>();

                extra_feature_list.Add(feature);
            }
        }

        /// <summary>
        /// 是否拥有任何特技（自带 + 额外附加）。
        ///
        /// 【为什么需要】装配 / 展示逻辑常见的写法是 <c>if (FeatureList == null) return;</c>，
        /// 但"自带为空、只有装备附加"是完全合法的状态（装备给了唯一一个特技），
        /// 那种写法会把整条链路直接跳过。所有"有没有特技"的判断统一用本属性。
        /// </summary>
        public bool HasAnyFeature
        {
            get
            {
                if (FeatureList != null && FeatureList.Count > 0)
                    return true;
                return extra_feature_list != null && extra_feature_list.Count > 0;
            }
        }

        /// <summary>
        /// 武将动作的**唯一初始化入口**：重算标记位 + 装配特技动作 + 装配装备动作。
        ///
        /// 【必须调用的时机】（漏一处就会出现"装了装备没效果""卸了效果还在""新学特技不生效"）
        ///   ① 剧本解析（<see cref="OnScenarioPrepare"/>，FeatureList 解析之后）
        ///   ② 装备 / 卸下武器、铠甲、马匹、宝物
        ///   ③ 授予 / 没收 执行完成
        ///   ④ 获得 / 失去特技
        ///
        /// 【顺序】先清旧订阅（两张表一起清）→ 重算标记位 → 装配特技动作 → 装配装备动作。
        /// 标记位必须早于装配：Action 在 Init 里可能要读标记位；而 Action 自己也可以
        /// 通过 PersonSetMark 往标记位上写 —— 写在 <see cref="RefreshMarks"/> 之后才不会被覆盖。
        /// 装备放在最后，保证装备提供的标记位不被特技侧的装配流程影响。
        ///
        /// 【两张表分开清】<see cref="actionList"/>（特技）与 <see cref="equipActionList"/>（装备）
        /// 订阅的是同一批 GameEvent，混在一张表里互相 Clear 必然误删，因此始终分表维护。
        /// </summary>
        public void InitPersonActions()
        {
            // ① 清旧订阅：特技表
            if (actionList != null)
            {
                for (int i = 0; i < actionList.Count; i++)
                {
                    actionList[i].Clear();
                }
                actionList.Clear();
            }
            else
            {
                actionList = new List<ActionBase>();
            }

            // ① 清旧订阅：装备表
            if (equipActionList != null)
            {
                for (int i = 0; i < equipActionList.Count; i++)
                {
                    equipActionList[i].Clear();
                }
                equipActionList.Clear();
            }
            else
            {
                equipActionList = new List<ActionBase>();
            }

            // ② 同步外部来源特技（装备 + 官职）：整表清空后按当前状态重算
            //    （必须在 RefreshMarks / 装配动作之前，附加特技也要参与后面的装配）
            SyncExtraFeatures();

            // ③ 标记位先算好（不存档，每次初始化都从当前状态重建）
            RefreshMarks();

            // ③.5 人物常驻被动（五维基线 / 经验倍率）：必须先于后面的 kind 装配，
            //      这样 Action 在 Init 里读到的是已经算好的五维。
            RebuildPersonPassive();

            // ④ 特技动作：自带 + 额外附加合并后按 kind 展开（个人关系类）
            if (tempPersonFeatures == null)
                tempPersonFeatures = new List<Feature>(8);

            tempPersonFeatures.Clear();
            CollectEffectiveFeatures(Feature.KindMask(FeatureKindType.PersonRelationship), tempPersonFeatures);

            for (int i = 0; i < tempPersonFeatures.Count; i++)
            {
                tempPersonFeatures[i].InitActions(actionList, this);
            }

            // ⑤ 装备动作：读取当前四件装备的 actionEntities（含 PersonSetMark 这类标记位 Action）
            EquippedWeapon?.InitActions(equipActionList, this);
            EquippedArmor?.InitActions(equipActionList, this);
            EquippedHorse?.InitActions(equipActionList, this);
            EquippedTreasure?.InitActions(equipActionList, this);
        }

        /// <summary>
        /// 清理武将个人特技的事件订阅，防止剧本卸载后保留失效引用。
        /// </summary>
        public override void Clear()
        {
            base.Clear();

            if (actionList != null)
            {
                for (int i = 0; i < actionList.Count; i++)
                {
                    actionList[i].Clear();
                }
                actionList.Clear();
                actionList = null;
            }

            // 装备 / 宝物的特效订阅同样要清掉，否则剧本卸载后会保留失效引用
            if (equipActionList != null)
            {
                for (int i = 0; i < equipActionList.Count; i++)
                {
                    equipActionList[i].Clear();
                }
                equipActionList.Clear();
                equipActionList = null;
            }

            // 额外附加的特技是运行期缓存（不存档），卸载后一并丢掉，避免下一个剧本误用旧引用
            extra_feature_list = null;
            // 常驻被动的求值缓冲同理：里面装的是**上一个剧本**的 Feature 引用，
            // 不丢会延长整张特技表的生命周期（下一个剧本的 Feature 是新对象）
            tempPassiveFeatures = null;
        }

        /// <summary>
        /// 是否拥有给定 Id 集合里的任意一个特技（自带 + 额外附加）。
        /// </summary>
        /// <param name="ids">特技 Id 数组</param>
        /// <returns>命中任意一个返回 true</returns>
        public bool HasFeature(int[] ids)
        {
            if (ids == null) return false;

            for (int i = 0; i < ids.Length; i++)
            {
                if (HasFeature(ids[i])) return true;
            }
            return false;
        }

        public int Distance(Person other)
        {
            if (other == null) return 0;
            Cell cell = mBelongTroop != null ? mBelongTroop.cell : BelongCity.CenterCell;
            Cell otherCell = other.mBelongTroop != null ? other.mBelongTroop.cell : other.BelongCity.CenterCell;
            return cell.Distance(otherCell);
        }

        public int DistanceDays(Person other)
        {
            if (other == null) return 0;
            City otherCity = other.mBelongTroop != null ? other.mBelongTroop.cell.BelongCity : other.BelongCity;
            City thisCity = mBelongTroop != null ? mBelongTroop.cell.BelongCity : BelongCity;
            return otherCity.Distance(thisCity);
        }

        public int DistanceDays(City otherCity)
        {
            if (otherCity == null) return 0;
            City thisCity = mBelongTroop != null ? mBelongTroop.cell.BelongCity : (BelongCity == null ? CurrentCity : BelongCity);
            return otherCity.Distance(thisCity);
        }

        /// <summary>
        /// 相性差（0~75），对齐 Open311 <c>Person::get_aishou_distance</c>
        /// （s11_scen_obj_person.cpp:395-403）。
        ///
        /// 【为什么是环形】相性 <see cref="compatibility"/> 是 0~<see cref="MaxCompatibility"/> 的闭环，
        /// 原版取 <c>min(|d|, MaxAishou + 1 - |d|)</c>，即 0 与 149 只差 1、0 与 130 只差 20。
        /// 旧实现直接返回 <c>|d|</c>（0~149），会把"相性极近"误判成"相性极远"：
        ///   · 换季掉忠的"相性差 ≤ 25 免掉忠"失效，君相近的武将反而每季被扣忠诚；
        ///   · 褒赏公式的 <c>(75 - 相性差) / 15</c> 变成负数，奖励只剩 0~4 点。
        /// 本方法被求仕 / 登用 / 外交 / 单挑 / 忠诚 / 褒赏共同使用，只在这里修正口径，
        /// 所有调用方一并回到原版的 0~75 语义。
        /// </summary>
        /// <param name="other">对比武将</param>
        /// <returns>环形相性差，取值 0~75</returns>
        public int CompatibilityDistance(Person other)
        {
            if (other == null) return 0;

            // 【先钳到原版合法域 0~MaxCompatibility】相性表本身是 0~149，但编辑器
            // （UIPersonEdit 的输入上限是 255）与旧存档可能写入越界值。
            // 越界后 `MaxCompatibility + 1 - diff` 会变成负数，环形距离返回负值，
            // 褒赏公式的 `(75 - 相性差) / 15` 反而被放大，故读取时统一钳制。
            int a = compatibility;
            if (a < 0) a = 0;
            else if (a > MaxCompatibility) a = MaxCompatibility;

            int b = other.compatibility;
            if (b < 0) b = 0;
            else if (b > MaxCompatibility) b = MaxCompatibility;

            int diff = System.Math.Abs(a - b);
            int ring = MaxCompatibility + 1 - diff;
            return diff < ring ? diff : ring;
        }

        public bool IsLike(Person other)
        {
            if (other == null || LikePersonList == null) return false;
            return LikePersonList.Contains(other);
        }

        public bool IsHate(Person other)
        {
            if (other == null || HatePersonList == null) return false;
            return HatePersonList.Contains(other);
        }

        /// <summary>
        /// other是否在自己记录的兄弟列表里
        /// 注意: 本方法不保证对称! BrotherList 是 PostInit 里每个人只把自己
        /// 塞进 Brother.BrotherList 逐步拼出来的, 幼弟那份列表里不一定含组头,
        /// 所以 "弟.IsBrother(兄)" 会返回false。判断"两人是否同组"请一律用 IsBrotherGroupmate
        /// </summary>
        public bool IsBrother(Person other)
        {
            if (other == null || BrotherList == null) return false;
            return BrotherList.Contains(other);
        }

        /// <summary>
        /// 两人是否同属一个兄弟组(仲介结义与剧本原设通用, 保证对称)
        /// </summary>
        public bool IsBrotherGroupmate(Person other)
        {
            if (other == null || other == this) return false;

            // 主判据: 同组的人 BrotherId 全部指向同一个组头Id
            // (Person.SwornBrothers 与 Scenario 的配表建组都是这个约定, 天生对称)
            if (BrotherId > 0 && BrotherId == other.BrotherId)
                return true;

            // 兜底一: 两人解析到的组头是同一个对象
            if (Brother != null && Brother == other.Brother)
                return true;

            // 兜底二: 共享同一个兄弟列表实例(List未重载==, 即引用比较)
            if (BrotherList != null && BrotherList == other.BrotherList)
                return true;

            return false;
        }

        /// <summary>
        /// 两人之间是否存在厌恶关系(单向也算)
        /// IsHate 只表示"自己厌恶对方", 所以必须双向判断
        /// </summary>
        public static bool IsHatedByEither(Person a, Person b)
        {
            if (a == null || b == null) return false;
            return a.IsHate(b) || b.IsHate(a);
        }

        /// <summary>
        /// 血亲追溯的最大代数(自己往上几代算作同一家族)
        /// </summary>
        const int MaxBloodGeneration = 3;

        /// <summary>
        /// 两人是否有血缘关系:
        /// 1. 父母子女(含过继)
        /// 2. 同父或同母的兄弟姐妹(含同父异母, 同母异父)
        /// 3. 三代以内有共同祖先(祖孙, 叔侄, 堂表兄姊)
        /// 同胞与义兄弟共用 BrotherId 字段无法区分, 所以兄弟姐妹一律靠父母字段判定
        /// </summary>
        public bool IsBloodRelative(Person other)
        {
            if (other == null || other == this) return false;
            if (IsParentchild(other)) return true;

            // 同一位父亲或同一位母亲即为兄弟姐妹
            if (Father != null && Father == other.Father) return true;
            if (Mother != null && Mother == other.Mother) return true;

            return HasCommonAncestor(other);
        }

        /// <summary>
        /// 两人往上追 MaxBloodGeneration 代, 是否存在同一个祖先
        /// 集合里含自己, 所以"自己就是对方的祖辈"这种隔代直系也能命中
        /// </summary>
        bool HasCommonAncestor(Person other)
        {
            HashSet<Person> myAncestors = CollectAncestors(this);
            HashSet<Person> otherAncestors = CollectAncestors(other);
            foreach (Person person in myAncestors)
            {
                if (otherAncestors.Contains(person))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 逐层往上收集祖先(含自己), result.Add 兼做去重, 数据错乱成环时也能终止
        /// </summary>
        static HashSet<Person> CollectAncestors(Person person)
        {
            HashSet<Person> result = new HashSet<Person>();
            if (person == null)
                return result;

            result.Add(person);
            List<Person> current = new List<Person>() { person };
            for (int i = 0; i < MaxBloodGeneration && current.Count > 0; i++)
            {
                List<Person> next = new List<Person>();
                for (int j = 0; j < current.Count; j++)
                {
                    AddAncestor(current[j].Father, result, next);
                    AddAncestor(current[j].Mother, result, next);
                }
                current = next;
            }
            return result;
        }

        static void AddAncestor(Person parent, HashSet<Person> result, List<Person> next)
        {
            if (parent == null || !result.Add(parent))
                return;
            next.Add(parent);
        }

        #region 仲介-关系读写
        /// <summary>
        /// 是否已有配偶(含剧本原配, 和亲, 仲介结婚)
        /// </summary>
        public bool HasSpouse => SpouseList != null && SpouseList.Count > 0;

        /// <summary>
        /// 是否已属于某个义兄弟组(含剧本原设兄弟, 仲介结义)
        /// </summary>
        public bool HasSwornBrother => BrotherId > 0 || Brother != null
            || (BrotherList != null && BrotherList.Count > 0);

        /// <summary>
        /// other是否为自己的配偶
        /// </summary>
        public bool IsSpouse(Person other)
        {
            if (other == null || SpouseList == null) return false;
            return SpouseList.Contains(other);
        }

        /// <summary>
        /// 把other追加为自己的配偶, 并重建mSpouseList
        /// </summary>
        public void AddSpouse(Person other)
        {
            if (other == null || other == this) return;

            Scenario scenario = Scenario.Cur;
            List<int> ids = new List<int>();
            if (SpouseListId != null)
                ids.AddRange(SpouseListId);
            if (ids.Contains(other.Id))
                return;

            ids.Add(other.Id);
            SpouseListId = ids.ToArray();
            SpouseList = scenario.Array2ObjectList(scenario.personSet, SpouseListId);
        }

        /// <summary>
        /// 结义: members全部指向组头, 并共享同一个BrotherList实例
        /// 组头的Brother指向自己, 与PostInit/Init的既有语义保持一致
        /// </summary>
        public static void SwornBrothers(List<Person> members)
        {
            if (members == null || members.Count < 2) return;

            List<Person> group = new List<Person>(members);
            group.Sort((a, b) => a.Id.CompareTo(b.Id));
            Person head = group[0];

            List<Person> brotherList = new List<Person>();
            head.BrotherId = head.Id;
            head.Brother = head;

            for (int i = 0; i < group.Count; i++)
            {
                Person person = group[i];
                if (person == null) continue;

                person.BrotherId = head.Id;
                person.Brother = head;
                if (!brotherList.Contains(person))
                    brotherList.Add(person);
                // 所有成员共享同一个列表引用
                person.BrotherList = brotherList;
            }

            brotherList.Sort(SangoObject.Compare);
        }
        #endregion

        public bool IsParentchild(Person other)
        {
            if (other == null) return false;
            if (other.Father == this) return true;
            if (other.Mother == this) return true;
            if (Father == other) return true;
            if (Mother == other) return true;
            return false;
        }

        /// <summary>
        /// 武将死亡：所有死法的统一出口（战死 / 病逝 / 处决 / 自刎 / 遇刺 / 剧本杀）。
        /// </summary>
        /// <param name="cause">
        /// 死因，取值见 <see cref="PersonDeathCause"/>。
        /// **只影响死亡播报的文案，不参与任何结算**：寿命扣减、俘虏清理、君主继承
        /// 对所有死法一视同仁；死法之间的真正差异由调用方自己实现
        /// （例如 <see cref="DeadInBattle"/> 额外做免死判定）。
        /// 默认 <see cref="PersonDeathCause.Natural"/>：寿终与剧本里没写死法的死亡都落到这里。
        /// </param>
        public void Dead(string cause = PersonDeathCause.Natural)
        {
            // 必须先缓存俘虏身份:下面会立刻把 state 改写为 Dead,
            // 改写之后 IsPrisoner 恒为 false,俘虏相关的清理逻辑将永远执行不到
            bool wasPrisoner = IsPrisoner;

            // 【死亡播报】缓存死亡时的所属势力：SetState(Dead) 会清空 BelongForce，
            // 监听方（PlayerMessage）事后从武将身上读不到"他死前属于谁"，
            // 也就无法判断这条死亡该不该播给玩家。
            Force deadForceForNotify = BelongForce;

            // 【君主继承】必须在 SetState(Dead) 之前缓存势力与军团：
            // 改 state 后 IsGovernor 立刻为 false，末尾还会把 BelongForce / BelongCorps 都置空。
            // 军团必须一起缓存：Succeed 要把"旧第一军团"并入新君主所在军团，
            // 而那时 oldGovernor.BelongCorps 已经是 null，拿不到接收方。
            Force dyingForce = IsGovernor ? BelongForce : null;
            Corps dyingCorps = IsGovernor ? BelongCorps : null;

            // 【归属治理】身份切换走统一入口（对应 Open311 person_die 的 set_mibun(Shibou)）。
            // 内部会按"在籍 -> 死亡"自动把本人从所属城的在籍名册摘掉；
            // 下面再手工兜一遍所属城与所在城，覆盖两者不同的情况。
            PersonStateSystem.SetState(this, PersonStateType.Dead, PersonChangeReason.Died);

            if (BelongCity != null)
            {
                // 走 RemovePerson 而不是裸集合删除：它会同步摘除工作建筑的工人引用
                BelongCity.RemovePerson(this);
                BelongCity.RemoveWildPerson(this);
                BelongCity.RemoveInvisiblePerson(this);
                BelongCity.RemoveCaptive(this);

                // 死者若是该城太守，必须立即标记重算，否则 city.Leader 会指向一个死人，
                // 直到年度巡检才被发现（期间该城没有可用太守，AI 调度会跳过它）。
                BelongCity.NeedUpdateLeader();
            }

            if (CurrentCity != null)
            {
                CurrentCity.RemovePerson(this);
                CurrentCity.RemoveWildPerson(this);
                CurrentCity.RemoveInvisiblePerson(this);
                CurrentCity.RemoveCaptive(this);
            }

            if (mBelongTroop != null)
            {
                // 非俘虏必须从部队中正常摘除,保证部队主将/成员引用与武将的 mBelongTroop 双向一致
                mBelongTroop.captiveList.Remove(this);
                mBelongTroop.RemovePerson(this);

            }

            Force formerForce = BelongForce;
            Corps formerCorps = BelongCorps;
            City formerBelongCity = BelongCity;

            if (formerForce != null && formerForce.mCounsellor == this)
                formerForce.ChangeCounsellor(null);

            if (formerCorps != null && (formerCorps.mComander == this || formerCorps.Comander == Id || formerCorps.playerCommanderId == Id))
            {
                formerCorps.mComander = null;
                formerCorps.Comander = 0;
                if (formerCorps.playerCommanderId == Id)
                    formerCorps.playerCommanderId = 0;
                formerCorps.NeedUpdateCommander();
            }

            if (formerBelongCity != null && formerBelongCity.Leader == this)
                formerBelongCity.Leader = null;

            BelongForce?.BeCaptiveList.Remove(this);

            // 先于清空 BelongCorps 调用 ClearMission，确保从原势力 MissionPersons 中注销
            ClearMission();

            // 死亡武将不再参与任何部队与建造，并清空所属城市与军团
            mBelongTroop = null;
            workingBuilding = null;
            BelongCity = null;
            BelongCorps = null;

            // 【死亡播报】派发时机：本人已脱离部队/军团/名册、state 已是 Dead，
            // 但**还没有**走君主继承与势力灭亡 —— 这样消息栏的顺序是
            // "某某病逝了 → 某势力灭亡"，符合叙事顺序；放到末尾则会先报灭亡再报死亡。
            // 处决也走本方法（cause=Execute），但它的播报由 OnPersonExecute 负责，
            // 本事件只负责"通知已经死了"，播不播由监听方按 cause 自行决定。
            //
            // 【异常隔离】多播委托里任一订阅者抛异常会中断整条 invoke，
            // 后面的君主继承 / 势力灭亡就都不会执行 —— 那两步决定势力还有没有主公，
            // 不能因为"少播一条消息"而停摆。因此逐个回调、各自兜异常。
            EventBase.EventDelegate<Person, Force, string> diedHandlers = GameEvent.OnPersonDied;
            if (diedHandlers != null)
            {
                Delegate[] listeners = diedHandlers.GetInvocationList();
                for (int i = 0; i < listeners.Length; i++)
                {
                    try
                    {
                        ((EventBase.EventDelegate<Person, Force, string>)listeners[i])(this, deadForceForNotify, cause);
                    }
                    catch (Exception e)
                    {
                        Sango.Log.Error(
                            $"武将死亡回调异常（{listeners[i].Method.DeclaringType?.Name}.{listeners[i].Method.Name}）：{e.Message}");
                    }
                }
            }

            // 【君主继承】收尾之后再处理：此时本人已彻底脱离势力，
            // SelectSuccessor 不会把他算进候选。对应 Open311 person_die -> force_succeed。
            //
            // 没有这一步会出现：君主一死 mGovernor 悬空 → Force.IsAlive 返回 false
            // → 势力从 UI 与 AI 循环里消失，但城、军团、武将都还在，无法自愈。
            if (dyingForce != null)
            {
                Person successor = dyingForce.SelectSuccessor(this);
                if (successor != null)
                {
                    // 传入"死前所属军团"：Succeed 会把它并入新君主所在军团
                    dyingForce.Succeed(successor, dyingCorps);
                }
                else
                {
                    // 原版 force_succeed 在无继任者时直接 force_ruin
                    Sango.Log.Warning($"*[势力]{dyingForce.Name} 主公 {Name} 死亡且无继任者，势力灭亡");
                    dyingForce.Ruin(null, dyingForce.FirstCity(), null);
                }
            }
        }

        /// <summary>
        /// 战死接口：战场上的死亡（单挑落败身死等），是"战死"的统一入口。
        ///
        /// 免死效果（特技 #53 护卫）在派发的 <see cref="GameEvent.OnPersonCheckBattleDeath"/> 上拦截，
        /// 判定发生在**任何死亡处理之前**（与 <see cref="PersonInjury.Injure"/> 的同一套顺序约定）：
        /// 监听者把 canDie 置 false 即免于本次战死，本方法直接返回 false、武将状态一点都不动，
        /// 因此"谁先订阅"不影响结果，也不需要事后回滚。
        ///
        /// 注意区分：处决（斩首）、病逝、剧本事件的死亡都走 <see cref="Dead"/>，**不走**本接口，
        /// 所以护卫不会让同部队武将免于被斩首或剧情杀。
        /// </summary>
        /// <param name="source">致死来源（部队 / 战法 / 决斗对手等，可空；供监听者判断上下文）</param>
        /// <returns>是否真的战死（被免死 / 已死亡时返回 false）</returns>
        public bool DeadInBattle(SangoObject source = null)
        {
            // 判"是否已死"用 state 而不是 SangoObject.IsAlive：武将死亡时只把 state 置为 Dead，
            // IsAlive 这个序列化标记不会被改写（Utils.IsAlive 对武将同样是读 state）。
            if (state == (int)PersonStateType.Dead) return false;

            // 【特技 33 强运】本人不会战死（原版 SkillId_Unsei：不会战死 / 被俘 / 负伤）。
            // 按"人"判定而不是按部队 Action：强运只管自己，同部队其他武将不受影响。
            if (HasFeature(33)) return false;

            if (GameEvent.OnPersonCheckBattleDeath != null)
            {
                Tools.OverrideData<bool> canDie = Tools.OverrideData<bool>.Create(true);
                GameEvent.OnPersonCheckBattleDeath(this, source, canDie);
                if (!canDie.ValueAndRecycle) return false;
            }

            // 战死：死因必须显式传 Battle，否则死亡播报会按默认值说成"病逝"
            Dead(PersonDeathCause.Battle);
            return true;
        }

        public int GetAttribute(int attrType)
        {
            switch (attrType)
            {
                case 0:// (int)AttributeType.Command:
                    return Command;
                case 1:// (int)AttributeType.Strength:
                    return Strength;
                case 2:// (int)AttributeType.Intelligence:
                    return Intelligence;
                case 3:// (int)AttributeType.Politics:
                    return Politics;
                case 4:// (int)AttributeType.Glamour:
                    return Glamour;
            }
            return 0;
        }

        /// <summary>
        /// 获取珍品（装备栏 + 宝物）的属性加成。
        ///
        /// 口径：三个装备栏与宝物的加成**全额叠加**。
        /// 这是"道具固定五维加成"的唯一出口 —— 外部通过 Command / Strength / Intelligence /
        /// Politics / Glamour 取值时已自动包含，无需各处改动（见各 RawXxx 属性）。
        /// </summary>
        /// <param name="getBonus">取单个道具某项加成的委托</param>
        /// <returns>总加成值</returns>
        private int GetEquipmentBonus(System.Func<ItemType, int> getBonus)
        {
            int bonus = 0;

            if (EquippedWeapon != null)
            {
                bonus += getBonus(EquippedWeapon);
            }

            if (EquippedArmor != null)
            {
                bonus += getBonus(EquippedArmor);
            }

            if (EquippedHorse != null)
            {
                bonus += getBonus(EquippedHorse);
            }

            if (EquippedTreasure != null)
            {
                bonus += getBonus(EquippedTreasure);
            }

            return bonus;
        }

        /// <summary>
        /// 该道具能否装进指定装备栏。
        /// 判定统一走 <see cref="ItemType.GetEquipSlot"/>：装备类按 subKind 匹配，
        /// 宝物只有武器（宝剑 / 长柄 / 暗器 / 宝弓）与名马可以上栏。
        /// </summary>
        /// <param name="item">道具</param>
        /// <param name="slot">目标栏位</param>
        /// <returns>可装备返回 true</returns>
        public bool CanEquip(ItemType item, EquipmentKind slot)
        {
            return item != null && item.GetEquipSlot() == (int)slot;
        }

        /// <summary>
        /// 装备武器（武器类装备，或宝物中的宝剑 / 长柄武器 / 暗器 / 宝弓）
        /// </summary>
        /// <param name="weapon">武器道具</param>
        /// <returns>装备成功返回 true；栏位不符返回 false</returns>
        public bool EquipWeapon(ItemType weapon)
        {
            if (!CanEquip(weapon, EquipmentKind.Weapon))
                return false;

            EquippedWeapon = weapon;
            InitPersonActions();
            return true;
        }

        /// <summary>
        /// 装备铠甲（铠甲类装备，或日后预留的宝物铠甲分类）
        /// </summary>
        /// <param name="armor">铠甲道具</param>
        /// <returns>装备成功返回 true</returns>
        public bool EquipArmor(ItemType armor)
        {
            if (!CanEquip(armor, EquipmentKind.Armor))
                return false;

            EquippedArmor = armor;
            InitPersonActions();
            return true;
        }

        /// <summary>
        /// 装备马匹（马匹类装备，或宝物中的名马：赤兔马、的卢等）
        /// </summary>
        /// <param name="horse">马匹道具</param>
        /// <returns>装备成功返回 true</returns>
        public bool EquipHorse(ItemType horse)
        {
            if (!CanEquip(horse, EquipmentKind.Horse))
                return false;

            EquippedHorse = horse;
            InitPersonActions();
            return true;
        }

        /// <summary>
        /// 装备宝物（不占装备栏的那类：书籍 / 玉器 / 珍玩 / 兵符等）。
        ///
        /// 每人限 1 件；替换时旧宝物由调用方退回国库（见 ItemGrantRules），
        /// 本方法只负责换装与重建特效。
        /// </summary>
        /// <param name="treasure">宝物道具</param>
        /// <returns>装备成功返回 true；装备类或武器 / 名马类宝物应走对应装备栏，返回 false</returns>
        public bool EquipTreasure(ItemType treasure)
        {
            if (treasure == null || !treasure.IsTreasure() || treasure.NeedEquipSlot())
                return false;

            EquippedTreasure = treasure;
            InitPersonActions();
            return true;
        }

        /// <summary>
        /// 卸下武器
        /// </summary>
        /// <returns>被卸下的武器；本来就没装备返回 null</returns>
        public ItemType UnequipWeapon()
        {
            ItemType last = EquippedWeapon;
            if (last == null)
                return null;

            EquippedWeapon = null;
            InitPersonActions();
            return last;
        }

        /// <summary>
        /// 卸下铠甲
        /// </summary>
        /// <returns>被卸下的铠甲；本来就没装备返回 null</returns>
        public ItemType UnequipArmor()
        {
            ItemType last = EquippedArmor;
            if (last == null)
                return null;

            EquippedArmor = null;
            InitPersonActions();
            return last;
        }

        /// <summary>
        /// 卸下马匹
        /// </summary>
        /// <returns>被卸下的马匹；本来就没装备返回 null</returns>
        public ItemType UnequipHorse()
        {
            ItemType last = EquippedHorse;
            if (last == null)
                return null;

            EquippedHorse = null;
            InitPersonActions();
            return last;
        }

        /// <summary>
        /// 卸下宝物
        /// </summary>
        /// <returns>被卸下的宝物；本来就没有返回 null</returns>
        public ItemType UnequipTreasure()
        {
            ItemType last = EquippedTreasure;
            if (last == null)
                return null;

            EquippedTreasure = null;
            InitPersonActions();
            return last;
        }

        /// <summary>
        /// 任免官职（外部入口，带日志与事件）。
        /// </summary>
        public void UpgradeOfficial(Official official)
        {
            SetOfficial(official, false);
        }

        /// <summary>
        /// 设置官职：卸下旧官职的属性/特技加成 → 挂上新官职的加成 → 触发事件。
        ///
        /// 【对齐】Open311 <c>System::person_set_rank_id</c>（s11_sys_scen_person.cpp:1120-1124）
        /// → <c>Person::set_rank_id</c>（s11_scen_obj_person.cpp:831-837）：
        /// 只做 <c>rank_ = rank_id; update_stat();</c>，**不消耗功绩**。
        /// 原版的功绩（kouseki）是任职门槛而不是货币
        /// （门槛见 <c>Database::get_rank_required_kouseki</c>，s11_db.cpp:787-793）。
        ///
        /// 【为什么删掉原来的 `merit -= need`】
        /// 官职界面上"任命 / 免职 / 改任"是自由操作，原版反复操作不会掉功绩；
        /// 若按旧实现每次都扣，一名武将改任两次就会把功绩扣成 0，之后连保底官职都当不了。
        /// </summary>
        /// <param name="official">目标官职</param>
        /// <param name="silent">true = 不写日志（批量重排官职时用，避免一次刷新几十条）</param>
        public void SetOfficial(Official official, bool silent)
        {
            if (official == null) return;

            Official last = Official;
            // 官职没变就不重算属性：OnPersonRemove / OnPersonAdd 是成对的加减，
            // 对同一官职重复调用虽然结果正确，但会平白重建一次人物动作（见 Official 属性的说明）。
            if (last == official)
                return;

            if (last != null)
                last.OnPersonRemove(this);
            Official = official;
            Official.OnPersonAdd(this);

            if (silent)
            {
                // 批量重排（官职界面提交、AI 封官）时既不打日志也不抛事件：
                // 原版 person_set_rank_id 只做赋值 + update_stat，没有任何事件/消息；
                // 若这里逐人抛 PersonUpgradeOfficial，一次提交会把剧本事件系统触发几十遍。
                return;
            }

            Sango.Log.Info($"@个人@{Name}官职升到[{Official.Name}]!!");
            GameEvent.OnPersonUpgradeOfficial?.Invoke(this, last);
        }

        public bool IsHighStength()
        {
            return strength.baseValue > command.baseValue && strength.baseValue > intelligence.baseValue
                && strength.baseValue > politics.baseValue;
        }

        public string GetDescription()
        {
            if (!string.IsNullOrEmpty(description) && description != "0")
                return description;
            return GameLanguage.GetString(Id);
        }

        public static Person FormLib(PersonLib personLib)
        {
            Person person = new Person();
            person.Id = personLib.Id;
            person.image = personLib.image;
            person.image_old = personLib.image_old;
            return person;
        }
        private static int[] CloneArray(int[] source)
        {
            if (source == null) return new int[0];
            return (int[])source.Clone();
        }
        public static Person FormLib2(PersonLib personLib)
        {
            Person person = new Person();
            // 深拷贝:字段名字与类型都一致的直接拷贝,不一致的字段放弃
            //person.Id = personLib.Id;
            person.Name = personLib.familyName + personLib.giveName;
            person.familyNameID = personLib.familyNameID;
            person.familyName = personLib.familyName;
            person.description = personLib.description;
            person.giveNameID = personLib.giveNameID;
            person.giveName = personLib.giveName;
            person.nickNameID = personLib.nickNameID;
            person.nickName = personLib.nickName;
            person.headIconID = personLib.headIconID;
            person.san11Model = personLib.san11Model?.Copy();
            person.imageID = personLib.imageID;
            person.image = personLib.image;
            person.image_old = personLib.image_old;
            person.sex = personLib.sex;
            person.appearance = personLib.appearance;
            person.yearBorn = personLib.yearBorn;
            person.yearDead = personLib.yearDead;
            person.compatibility = personLib.compatibility & 0xFF;
            person.state = personLib.state;
            // 武将种类：PersonLib.type 存的就是 PersonTypeEnum 的取值（见 PersonLib 字段注释），
            // 不复制会让所有从武将库生成的武将都停留在 None，寿命/编成/事件过滤全部失效
            person.type = personLib.type;
            person.voice = personLib.voice;
            person.tone = personLib.tone;
            person.kanshitsu = personLib.kanshitsu;
            person.ideal = personLib.ideal;
            person.talent = personLib.talent;
            person.merit = personLib.merit;
            person.stamina = personLib.stamina;
            person.Exp = personLib.Exp;
            person.consanguinity = personLib.consanguinity;
            // 五维:PersonLib 与 Person 同为 PersonAttributeValue,直接深拷贝基础值与成长类型
            person.command.baseValue = personLib.command.baseValue;
            person.command.changeId = personLib.command.changeId;
            person.strength.baseValue = personLib.strength.baseValue;
            person.strength.changeId = personLib.strength.changeId;
            person.intelligence.baseValue = personLib.intelligence.baseValue;
            person.intelligence.changeId = personLib.intelligence.changeId;
            person.politics.baseValue = personLib.politics.baseValue;
            person.politics.changeId = personLib.politics.changeId;
            person.glamour.baseValue = personLib.glamour.baseValue;
            person.glamour.changeId = personLib.glamour.changeId;
            // 兵种适性:同为 PersonAbilityValue
            person.spearLv.baseValue = personLib.spearLv.baseValue;
            person.halberdLv.baseValue = personLib.halberdLv.baseValue;
            person.crossbowLv.baseValue = personLib.crossbowLv.baseValue;
            person.rideLv.baseValue = personLib.rideLv.baseValue;
            person.waterLv.baseValue = personLib.waterLv.baseValue;
            person.machineLv.baseValue = personLib.machineLv.baseValue;
            // 复制的是"原始适应力"，当前等级必须重算，否则没走 OnScenarioPrepare 的路径会拿到 value = 0
            person.spearLv.Update();
            person.halberdLv.Update();
            person.crossbowLv.Update();
            person.rideLv.Update();
            person.waterLv.Update();
            person.machineLv.Update();
            person.PersonalityId = personLib.PersonalityId;
            person.ArgumentationId = personLib.ArgumentationId;

            // 野心：值字段，不会随 Id 引用自动带过来，必须显式复制。
            // 漏了它，从武将库生成的武将野心恒为 0（外交 AI 的 aishou_first 会全部走"重情义"分支）。
            person.ambition = personLib.ambition;

            person.FatherId = personLib.FatherId;
            person.MotherId = personLib.MotherId;
            person.BrotherId = personLib.BrotherId;

            person.SpouseListId = CloneArray(personLib.SpouseListId);
            person.LikePersonListId = CloneArray(personLib.LikePersonListId);
            person.HatePersonListId = CloneArray(personLib.HatePersonListId);
            person.FeatureListId = CloneArray(personLib.FeatureListId);


            return person;
        }
    }
}
