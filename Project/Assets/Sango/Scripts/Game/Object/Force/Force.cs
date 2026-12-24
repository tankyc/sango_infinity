using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using Sango.Core.Action;
using Sango.Render;
using UnityEngine;
using System.Linq;

namespace Sango.Core
{
    /// <summary>
    /// 势力类型。对齐 Open311 的 `Force::is_normal()` / `is_iminzoku()` / `is_bandit()`
    /// （s11_scen.h:711-715，字段在 :912 `type_`）。
    /// <para>
    /// 原版大量 AI 分支以此为前置条件，例如"普通势力且国力排名 &lt;50 才走弱国保守策略"，
    /// 异民族与贼势力不参与这类判断。
    /// </para>
    /// </summary>
    public enum ForceType : int
    {
        /// <summary>普通势力</summary>
        Normal = 0,
        /// <summary>异民族势力</summary>
        Barbarian = 1,
        /// <summary>贼势力（黄巾 / 山贼）</summary>
        Bandit = 2,
    }

    /// <summary>
    /// 势力能力标记位 —— 存放在 <see cref="Force.AbilityFlags"/> 的各个 bit 上，随存档序列化。
    ///
    /// 【用途】有些"势力已经掌握某种能力"的事实无法从技巧列表直接反查：
    /// 技巧体系（<see cref="Force.Techniques"/>）只保证被动效果注册进了 actionList，
    /// 而业务侧（如 AI 造陷阱选点）需要知道"这个势力究竟会不会神火计"。
    /// 与之对应，原版把这类能力记在势力 / 科技的状态位上，判断方读状态位而不是每次重算。
    ///
    /// 【扩展约定】新增能力时在末尾追加 <c>1 &lt;&lt; n</c>，不要复用旧位值 ——
    /// 老存档里没有对应位的含义，复用会让旧档凭空获得新能力。
    /// </summary>
    [System.Flags]
    public enum ForceAbilityFlags : int
    {
        /// <summary>无任何标记</summary>
        None = 0,

        /// <summary>
        /// 神火计（技巧 #30，Build/Content/Data/Common/Techniques.json 中 Id = 30）。
        /// 原版神火计科技：火计可及 3 区格；造陷阱选点时直接采用首个正分，
        /// 不要求引爆者能靠近（见 TroopAIUtility.GetTrapBuildPosScore）。
        /// </summary>
        DivineFire = 1 << 0,
    }

    /// <summary>
    /// 势力类，继承自SangoObject，用于管理游戏中的势力对象
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public class Force : SangoObjectExtensionData
    {
        /// <summary>
        /// 获取势力的对象类型
        /// </summary>
        public override SangoObjectType ObjectType { get { return SangoObjectType.Force; } }

        /// <summary>
        /// 获取或设置AI是否完成
        /// </summary>
        public virtual bool AIFinished { get; set; }

        /// <summary>
        /// 获取或设置AI是否准备就绪
        /// </summary>
        public virtual bool AIPrepared { get; set; }

        /// <summary>
        /// 获取或设置是否为玩家势力
        /// </summary>
        public virtual bool IsPlayer { get; set; }

        /// <summary>
        /// 势力类型（<see cref="ForceType"/>）。
        /// 原版剧本数据带这个字段；本项目剧本 forceSet 没有对应键，
        /// 默认 0（普通），并在 <see cref="IsBarbarian"/> 里对"君主属于异民族部落"做兜底推导。
        /// </summary>
        [JsonProperty] public int forceType;

        /// <summary>是否异民族势力：显式类型为异民族，或君主本人属于异民族部落</summary>
        public bool IsBarbarian => forceType == (int)ForceType.Barbarian
            || (mGovernor != null && mGovernor.barbarianTribe > 0);

        /// <summary>是否贼势力（黄巾 / 山贼）</summary>
        public bool IsBandit => forceType == (int)ForceType.Bandit;

        /// <summary>
        /// 是否普通势力（既非异民族也非贼）。
        /// 对齐 Open311 `Force::is_normal()`，是大量"弱国保守策略"分支的前置条件。
        /// </summary>
        public bool IsNormal => !IsBarbarian && !IsBandit;

        /// <summary>
        /// 获取是否为当前的玩家势力
        /// </summary>
        public bool IsCurPlayer => IsPlayer && this == Scenario.Cur.CurRunForce;

        /// <summary>
        /// 控制权移交的"待生效"请求：-1 = 无；0 = 下个本势力回合交给AI（委托给AI）；1 = 下个本势力回合交给玩家（中途参加）。
        ///
        /// 为什么需要它：回合中途直接翻 <see cref="IsPlayer"/> 会出两类状态破坏 ——
        ///   · 玩家已经动过的回合里，<c>Force.Run</c> 会立刻转入 <c>DoAI</c>，
        ///     科技 / 官职 / 俘虏 / 计略在同一回合再结算一遍（一次回合两份收益）；
        ///   · AI 正在跨帧执行命令队列时被接管，半截队列会残留到下次 <c>AIPrepare</c> 之后被重复执行。
        /// 所以只允许在 <see cref="OnForceTurnStart"/>（AI 状态本来就在此整体复位）这个干净边界上生效。
        /// 随 Scenario 的回合进度存档，区分本轮实际控制权和下轮移交目标。
        /// 运行中由 <c>ForceControlService</c> 更新。
        /// </summary>
        internal int pendingPlayerControl = -1;

        private bool isAlive;

        /// <summary>
        /// 获取或设置势力是否存活
        /// </summary>
        public override bool IsAlive
        {
            get
            {
                // 【与原版对齐】Open311 的 Force::is_alive() 只判"是否还有君主"（kunshu_ >= 0），
                // 与城池无关。原实现额外要求 mGovernor.BelongCity != null，
                // 会把以下三种正常状态误判成"势力已灭亡"：
                //   · 君主正在城与城之间移动（在途时户口/所在地可能短暂为空）；
                //   · 君主随军出征、主城刚失陷但势力还有其它城；
                //   · 君主刚死亡、继位者尚未接管的同一帧。
                // 一旦误判，该势力会从 UI 列表与 AI 循环里消失，城池却仍挂着它的军团。
                // 真正的灭亡由 City.OnFall 在"最后一座城陷落"时显式置 IsAlive = false。
                // 这里额外要求君主本人存活，避免"君主已死但 flag 还没翻"的窗口期。
                return isAlive && mGovernor != null && mGovernor.IsAlive && !mGovernor.IsDead;
            }
            set
            {
                isAlive = value;
            }
        }

        /// <summary>
        /// 势力是否还有首都（君主所在地）。
        ///
        /// 与 <see cref="IsAlive"/> 解耦：势力可以暂时没有首都
        /// （君主在途、随军出征、刚被攻陷主城）但依然存活。
        /// 需要"势力是否还有立足点"的判断请用这个，不要用 IsAlive。
        /// </summary>
        public bool HasCapital => mGovernor != null && mGovernor.BelongCity != null;

        /// <summary>
        /// 势力是否还有据点（对应 Open311 的 force_is_not_empty 的城池部分）。
        /// 与 IsAlive 解耦：原版靠它 + "有武将"共同判定势力是否该灭亡。
        /// </summary>
        public bool HasCity => CityCount > 0 || CityBaseCount > 0;

        /// <summary>
        /// 获取势力的名称
        /// </summary>
        public override string Name => mGovernor?.Name;

        /// <summary>
        /// 获取势力的颜色名称
        /// </summary>
        public virtual string ColorName => mGovernor?.ColorName;

        /// <summary>
        /// 君主户口所在城（**原样返回，不做归属兜底**）。
        ///
        /// 城陷迁移（PersonStateSystem.ResolveFallReturnPoint）这类需要判断
        /// "君主据点是否仍有效"的逻辑必须用它，不能被 <see cref="CapitalCity"/> 的兜底影响。
        /// </summary>
        public City GovernorCity => mGovernor?.BelongCity;

        /// <summary>
        /// 首都, 必须是君主所在城市,无论港关。
        ///
        /// 【兜底 · 归属校验】君主户口可能残留在**已易主**的城上（城陷时君主在途 / 出征 / 被俘，
        /// 户口没被 RelocateHomeOnCityFall 迁走），此时直接返回 mGovernor.BelongCity 会把
        /// "回都城"类逻辑（Person.Escape 的释放分支、PersonStateSystem.ReturnHome）送到敌方城里，
        /// 撞上 Enter 的"外势力在职武将不得入城"拦截并反复刷错误日志。
        ///
        /// 君主据点无效时，按原版 `unit_reset_service`（s11_sys_scen_unit.cpp:751-844）
        /// 的三级优先选城：① 同军团都督据点 → ② 君主据点（仍有效时）→ ③ 最近据点。
        /// </summary>
        public City CapitalCity
        {
            get
            {
                City governorCity = GovernorCity;
                if (governorCity != null && governorCity.BelongForce == this)
                    return governorCity;

                Scenario scenario = Scenario.Cur;
                if (scenario == null || scenario.citySet == null)
                    return governorCity;

                Corps corps = mGovernor?.BelongCorps;

                // ① 同军团都督据点（都督本人还在、且据点属于本势力）
                if (corps != null
                    && corps.mComander != null
                    && corps.mComander != mGovernor
                    && corps.mComander.IsAlive
                    && !corps.mComander.IsDead)
                {
                    City commanderCity = corps.mComander.BelongCity;
                    if (commanderCity != null
                        && commanderCity != governorCity
                        && commanderCity.BelongForce == this)
                        return commanderCity;
                }

                // ② 君主据点（仍有效时）。走到这里通常说明君主户口已易主，
                //    此条只兜住"君主户口存在但被上面的都督据点分支跳过"的边界。
                if (governorCity != null && governorCity.BelongForce == this)
                    return governorCity;

                // ③ 最近据点：以君主原户口城为参照（它虽已易主，地理位置仍是"最近"的判断基准）
                City nearest = null;
                int bestDistance = int.MaxValue;
                Cell reference = governorCity?.CenterCell;
                for (int i = 0; i < scenario.citySet.Count; i++)
                {
                    City c = scenario.citySet[i];
                    if (c == null || !c.IsAlive || c.BelongForce != this || c == governorCity)
                        continue;

                    int distance = reference != null ? reference.Distance(c.CenterCell) : 0;
                    if (nearest == null || distance < bestDistance)
                    {
                        bestDistance = distance;
                        nearest = c;
                    }
                }
                return nearest;
            }
        }

        /// <summary>
        /// 第一军团
        /// </summary>
        public Corps CapitalCorps => mGovernor?.BelongCorps;

        /// <summary>
        /// 主公
        /// </summary>
        [JsonProperty]
        public int Governor;

        public Person mGovernor;

        /// <summary>
        /// 军师
        /// </summary>
        [JsonProperty]
        public int Counsellor;
        public Person mCounsellor;

        /// <summary>
        /// 旗帜
        /// </summary>
        [JsonProperty]
        public int Flag;

        public Flag mFlag { get; set; }

        /// <summary>
        /// 爵位的 id（存档数值），读取 Title 时按需解析
        /// </summary>
        [JsonProperty("Title")]
        public int TitleId;

        Title mTitle;
        /// <summary>
        /// 爵位；写入时自动同步 TitleId
        /// </summary>
        public Title Title
        {
            get
            {
                if (mTitle == null && TitleId > 0) mTitle = IdRef.Resolve<Title>(TitleId);
                return mTitle;
            }
            set { mTitle = value; TitleId = value != null ? value.Id : 0; }
        }

        /// <summary>
        /// 爵位晋升用：当前爵位下「城池数连续达标」的月数（存档字段）。
        /// 由 TitlePromotionSystem 每月累加；达到 3 个月触发晋升，随后清零重新计。
        /// 老存档没有本字段时默认为 0，等价于从当月重新开始计数。
        /// </summary>
        [JsonProperty]
        public int TitlePromotionStreak;

        /// <summary>
        /// 爵位晋升用：本轮连续达标所对应的爵位 Id（存档字段）。
        /// 爵位一旦变化（晋升或被事件改封），该值不再匹配当前爵位，计数自动重置，
        /// 避免把上一档的达标月数带到下一档。
        /// </summary>
        [JsonProperty]
        public int TitlePromotionStreakRank;

        /// <summary>
        /// 国号 id（存档数值），读取 Nation 时按需解析。
        /// 对齐 Open311 的 `force->nation_id`；0 表示未定国号。
        /// </summary>
        [JsonProperty("Nation")]
        public int NationId;

        Nation mNation;
        /// <summary>
        /// 国号；写入时自动同步 NationId
        /// </summary>
        public Nation Nation
        {
            get
            {
                if (mNation == null && NationId > 0) mNation = IdRef.Resolve<Nation>(NationId);
                return mNation;
            }
            set { mNation = value; NationId = value != null ? value.Id : 0; }
        }

        /// <summary>
        /// 联盟信息（序列化形态 = int[]，键名不变；运行期列表在 OnScenarioPrepare 解析、OnScenarioSave 回写）
        /// </summary>
        [JsonProperty("AllianceList")]
        public int[] AllianceList_list;
        public SangoObjectList<Alliance> AllianceList = new SangoObjectList<Alliance>();

        /// <summary>
        /// 势力独有的初始化科技信息,以此为入口,且可以为势力设置独特的科技树
        /// </summary>
        [JsonProperty("InitTechniques")]
        public int[] InitTechniques_list;
        public SangoObjectList<Technique> InitTechniques = new SangoObjectList<Technique>();

        /// <summary>
        /// 已完成的科技信息
        /// </summary>
        [JsonProperty("Techniques")]
        public int[] Techniques_list;
        public SangoObjectList<Technique> Techniques = new SangoObjectList<Technique>();

        /// <summary>
        /// 本国被俘虏
        /// </summary>
        public List<Person> BeCaptiveList = new List<Person>();

        /// <summary>
        /// 正在执行任务的武将队列（**仅运行期，不入档**）。
        ///
        /// 【用途】登庸界面的"已派遣"列、一键登庸的重复派发检查等，都需要按势力快速回答
        /// "有没有武将正在执行任务 / 有没有武将正被派去登庸某个人"。
        /// 旧做法是每次查询都遍历全势力所有城的 allPersons（O(城×人)），
        /// 在目标列表逐行渲染时会被放大成明显卡顿；这里收敛成势力级队列。
        ///
        /// 【维护】<see cref="Person.NotifyMissionChanged"/> 在任务挂上 / 清空时登记与移除；
        /// 读档不会触发该回调，因此首次访问时按 allPersons 懒重建一次。
        /// </summary>
        List<Person> mMissionPersons;

        /// <summary>正在执行任务的武将队列（首次访问时懒重建，见 <see cref="mMissionPersons"/>）。</summary>
        public List<Person> MissionPersons
        {
            get
            {
                if (mMissionPersons == null)
                    RebuildMissionPersons();
                return mMissionPersons;
            }
        }

        /// <summary>按本势力各城的在籍名册重建任务队列（读档 / 首次访问时调用）。</summary>
        void RebuildMissionPersons()
        {
            mMissionPersons = new List<Person>();
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.citySet == null)
                return;

            City[] cities = scenario.citySet.objects;
            for (int i = 1; i < cities.Length; i++)
            {
                City city = cities[i];
                if (city == null || !city.IsAlive || city.BelongForce != this)
                    continue;
                for (int j = 0; j < city.allPersons.Count; j++)
                {
                    Person person = city.allPersons[j];
                    if (person != null && person.missionType != 0 && !mMissionPersons.Contains(person))
                        mMissionPersons.Add(person);
                }
            }
        }

        /// <summary>
        /// 作废任务队列缓存，下次访问 <see cref="MissionPersons"/> 时按名册重建。
        /// 供"绕过 <see cref="Person.NotifyMissionChanged"/> 直接改任务字段"的调试工具调用。
        /// </summary>
        public void InvalidateMissionPersons()
        {
            mMissionPersons = null;
        }

        /// <summary>任务挂上时登记到势力队列（由 <see cref="Person.NotifyMissionChanged"/> 调用）。</summary>
        public void RegisterMissionPerson(Person person)
        {
            if (person == null)
                return;
            if (mMissionPersons == null)
                RebuildMissionPersons();
            if (!mMissionPersons.Contains(person))
                mMissionPersons.Add(person);
        }

        /// <summary>任务结束时从势力队列移除（由 <see cref="Person.NotifyMissionChanged"/> 调用）。</summary>
        public void UnregisterMissionPerson(Person person)
        {
            if (person == null || mMissionPersons == null)
                return;
            mMissionPersons.Remove(person);
        }

        /// <summary>
        /// 本势力是否已经派出武将去登庸该目标。
        /// 口径：队列里存在 <see cref="MissionType.PersonRecruitPerson"/> 且任务目标为该武将的任务。
        /// </summary>
        public bool IsRecruitingTarget(Person target)
        {
            if (target == null)
                return false;

            List<Person> persons = MissionPersons;
            for (int i = 0; i < persons.Count; i++)
            {
                Person person = persons[i];
                if (person == null || !person.IsAlive || person.BelongForce != this)
                    continue;
                if (person.missionType == (int)MissionType.PersonRecruitPerson
                    && person.missionTarget == target.Id)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 技巧点数
        /// </summary>
        [JsonProperty] public int TechniquePoint { get; private set; }

        // Reversal of a recorded debit. GainTechniquePoint applies reward multipliers a second time.
        internal void RefundFormationTechnique(int paid)
        {
            if (paid <= 0) return;
            int max = Scenario.Cur?.Variables?.maxForceTechniquePoint ?? 10000;
            if (max <= 0) max = int.MaxValue;
            int delta = System.Math.Min(paid,System.Math.Max(0,max - TechniquePoint));
            TechniquePoint += delta;
            if (delta > 0) GameEvent.OnForceGainTechniquePoint?.Invoke(this,delta);
        }

        /// <summary>
        /// 霸业点数
        /// </summary>
        [JsonProperty] public int HegemonyPoint { get; set; }

        /// <summary>
        /// 势力能力标记位，各 bit 含义见 <see cref="ForceAbilityFlags"/>；随存档序列化。
        ///
        /// 【为什么单独立字段】技巧列表（<see cref="Techniques"/>）只回答"研究过哪些技巧"，
        /// 而且技巧可能来自剧本预置、事件授予、Mod 覆盖，业务侧逐个反查既慢又容易漏。
        /// 这里在"获得能力"的时刻统一置位，判断方只读这一个字段。
        ///
        /// 【命名】不要叫 <c>Flag</c> / <c>Flags</c>：本类已有 <see cref="Flag"/>（势力旗帜 Id），
        /// 一字之差极其容易看错。
        ///
        /// 老存档没有该字段，读档后为 0（= 没有任何标记），不会伪造能力，无需迁移；
        /// 已掌握技巧的补位由 <see cref="Init"/> 重放 <see cref="Techniques"/> 时完成。
        /// </summary>
        [JsonProperty] public int AbilityFlags;

        /// <summary>
        /// 势力方针
        /// </summary>
        [JsonProperty] public int PolicyType { get; set; }

        /// <summary>
        /// 国库（存放宝物与装备等珍品）。
        ///
        /// 与城市道具库的分工：兵装 / 器械 / 船存各城的 <c>City.itemStore</c>（生产、运输、出征消耗都在那边），
        /// 只有 kind = <see cref="ItemKindType.Treasure"/> / <see cref="ItemKindType.Equipment"/> 的珍品入国库。
        /// 珍品的 storeKind 即其自身 Id，因此每件道具在国库中独占一格（数量恒为 0 或 1），
        /// 授予 / 没收都只在本表上做加减。
        ///
        /// 老存档没有该字段，读档时缺省为空国库，无需迁移。
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(ItemStoreConverter))]
        public ItemStore Treasury = new ItemStore();

        /// <summary>
        /// 本势力上次产出宝物 / 装备的回合号（&lt;= 0 表示从未产出）。
        /// 与 <see cref="ScenarioVariables.itemDiscoverGain"/> 的势力冷却配合使用，见 <see cref="ForceItemDiscover"/>。
        /// </summary>
        [JsonProperty] public int lastItemDiscoverTurn = -1;

        /// <summary>
        /// 本势力历史城池数峰值。
        /// 产出累计上限按峰值算（<see cref="ForceItemDiscover"/> 第④层），避免被打残后又能重新刷满额度。
        /// </summary>
        [JsonProperty] public int peakCityCount = 0;

        /// <summary>
        /// 本势力已产出的珍品 Id 清单（保证每件道具本局只出现一次）。
        /// </summary>
        [JsonProperty] public List<int> discoveredItemIds = new List<int>();

        /// <summary>
        /// 当前研究的技术
        /// </summary>
        [JsonProperty]
        public int ResearchTechnique { get; set; }

        /// <summary>
        /// 当前研究的技术剩余回合
        /// </summary>
        [JsonProperty]
        public int ResearchLeftCounter { get; set; }
        [JsonProperty]
        public int ResearchMaxCounter { get; set; }
        
        /// <summary>
        /// 据点守将表：key = 据点（City）Id，value = 守将（Person）Id。
        ///
        /// 对齐出处：Open311 `s11_game_ai_force.cpp:214-219` 的 `context_->outpost[i].guard`。
        /// 那份数据存在 ScenarioAI 里跨回合保留，是据点 AI 里唯一需要持久化的字段
        /// （其余如 state / action_point / exist_enemy3 等每回合由 势力据点态势装载 重算）。
        /// </summary>
        [JsonProperty]
        public Dictionary<int, int> guardPersonIds = new Dictionary<int, int>();

        /// <summary>
        /// 各据点"上次派出运输队的回合号"：key = 据点（City）Id，value = 剧本回合数。
        ///
        /// 对齐出处：Open311 s11_game_ai_kyoten_cmd_mil_transport.cpp:45 的
        /// <c>ai_table_get_turns_since_last_transport(building_id) &lt; 18</c> —— 同一据点 18 回合内不重复发车，
        /// 避免 AI 把同一座城的库存反复抽干。
        /// </summary>
        [JsonProperty]
        public Dictionary<int, int> lastTransportTurn = new Dictionary<int, int>();

        /// <summary>
        /// 本势力"当前锁定为敌人"的势力 Id 集合。
        ///
        /// 对齐出处：Open311 `s11_game_ai_force.cpp:432-462` 的 set_hostile_force 写入的
        /// AI 敌对势力表。原版这张表只影响 AI 的决策优先级（先打谁、跟谁求和），
        /// **不改变** IsEnemy 的同盟/敌对判定 —— 这里保持同样语义。
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(HashSetIntJsonConverter))]
        public HashSet<int> hostileForceIds = new HashSet<int>();

        /// <summary>
        /// 本势力"当前视为友好"的势力 Id 集合（同盟或敌人的敌人）。
        /// 对齐出处：同上，set_friendly_force（`s11_game_ai_force.cpp:464-522`）。
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(HashSetIntJsonConverter))]
        public HashSet<int> friendlyForceIds = new HashSet<int>();

        /// <summary>
        /// 本势力最后一次"派兵出征"的回合号。
        ///
        /// 对齐出处：Open311 `s11_sys_scen_ai.cpp:468-472` 的 ai_table_update_last_attack_turn
        /// （在攻击出阵 / 防御出阵成功时写入），以及 `:1039-1044` 的取回合差。
        /// 用途：`set_friendly_force` 用它判断"是否已经 18 回合没动过手"（s11_game_ai_force.cpp:467-474）。
        /// 初值 0 与原版一致（开局即视为"很久没打"）。
        /// </summary>
        [JsonProperty]
        public int lastAttackTurn = 0;

        /// <summary>
        /// 记录"本势力刚派出部队出征"。
        /// 对齐出处：s11_sys_scen_ai.cpp:468-472。
        /// </summary>
        /// <param name="scenario">场景对象</param>
        public void MarkAttackTurn(Scenario scenario)
        {
            lastAttackTurn = scenario != null ? scenario.TurnCount : lastAttackTurn;
        }

        /// <summary>
        /// 距最后一次出征的回合数。
        /// 对齐出处：s11_sys_scen_ai.cpp:1039-1044。
        /// </summary>
        /// <param name="scenario">场景对象</param>
        /// <returns>回合数（≥0）</returns>
        public int GetTurnsSinceLastAttack(Scenario scenario)
        {
            int now = scenario != null ? scenario.TurnCount : 0;
            return System.Math.Max(now - lastAttackTurn, 0);
        }

        // ==================== 能力研究 / 培育 ====================

        /// <summary>
        /// 隐藏能力槽位数量 —— 对齐 Open311 <c>Force::MaxHiddenAbilityCount</c>（s11_scen.h:695）。
        /// </summary>
        public const int MaxHiddenAbilityCount = 10;

        /// <summary>
        /// 隐藏能力槽位（对齐 Open311 <c>Force::hidden_ability_[10]</c>，s11_scen.h:905；-1 = 空）。
        /// <para>
        /// 【激活制的差异】原版开局按"最弱维偏好"随机填 5 个槽
        /// （<c>force_init_hidden_ability</c>，s11_sys_scen_force.cpp:701-802），
        /// 本项目**不再随机预填**：槽位初始全 -1，只有在势力把某条隐藏能力的**前置全部研究完成**
        /// 之后，由 <see cref="Sango.Core.AbilityStudySystem.TryActivateHiddenAbilities"/> 激活写入。
        /// 这样隐藏能力在图上"初始不显示、达成条件才出现"，与原版演出观感一致，但不依赖开局随机。
        /// </para>
        /// <para>
        /// 只有 <c>Ability.hiddenSlot &gt;= 0</c> 且已进槽的能力才能被研究
        /// （对齐 s11_sys_scen_ability.cpp:12-13 的 is_ability_researchable 门）。
        /// </para>
        /// <para>老存档无此字段 → 反序列化后保持初始值（全 -1 = 无隐藏能力），行为与历史存档一致。</para>
        /// </summary>
        [JsonProperty]
        public int[] hiddenAbilityIds = NewHiddenAbilityArray();

        /// <summary>
        /// 新激活的隐藏槽标记（与 <see cref="hiddenAbilityIds"/> 同下标）。
        ///
        /// <para>
        /// 激活的那一刻只置位，不立刻播动画 —— 玩家要**下一次打开研究界面**才看到
        /// "隐藏能力从格子里冒出来"的演出（<see cref="Sango.UI.UIAbilityStudyArea"/> 播完后清位）。
        /// 因此它是存档字段：没播过动画的标记必须跟着存档走，读档进来还能补播。
        /// </para>
        /// </summary>
        [JsonProperty]
        public bool[] hiddenAbilityNewFlags = new bool[MaxHiddenAbilityCount];

        /// <summary>构造全 -1 的隐藏槽位数组（0 是合法能力 Id，不能用默认零数组）</summary>
        static int[] NewHiddenAbilityArray()
        {
            int[] array = new int[MaxHiddenAbilityCount];
            for (int i = 0; i < array.Length; i++)
                array[i] = -1;
            return array;
        }

        /// <summary>该槽是否有"刚激活、还没播过出现动画"的标记</summary>
        /// <param name="index">槽位下标</param>
        /// <returns>需要播动画返回 true</returns>
        public bool IsHiddenAbilityNew(int index)
        {
            if (hiddenAbilityNewFlags == null || index < 0 || index >= hiddenAbilityNewFlags.Length)
                return false;
            return hiddenAbilityNewFlags[index];
        }

        /// <summary>给某槽打上"新激活"标记（等待 UI 播出现动画）</summary>
        /// <param name="index">槽位下标</param>
        public void MarkHiddenAbilityNew(int index)
        {
            if (hiddenAbilityNewFlags == null || index < 0 || index >= hiddenAbilityNewFlags.Length)
                return;
            hiddenAbilityNewFlags[index] = true;
        }

        /// <summary>清掉某槽的"新激活"标记（UI 播完动画后调用）</summary>
        /// <param name="index">槽位下标</param>
        public void ClearHiddenAbilityNew(int index)
        {
            if (hiddenAbilityNewFlags == null || index < 0 || index >= hiddenAbilityNewFlags.Length)
                return;
            hiddenAbilityNewFlags[index] = false;
        }

        /// <summary>取指定下标的隐藏能力 Id（越界返回 -1，对齐 s11_scen_obj_force.cpp:490-495）</summary>
        public int GetHiddenAbilityId(int index)
        {
            if (hiddenAbilityIds == null || index < 0 || index >= hiddenAbilityIds.Length)
                return -1;
            return hiddenAbilityIds[index];
        }

        /// <summary>写入指定下标的隐藏能力 Id（越界忽略，对齐 s11_scen_obj_force.cpp:497-503）</summary>
        public void SetHiddenAbilityId(int index, int abilityId)
        {
            if (hiddenAbilityIds == null || index < 0 || index >= hiddenAbilityIds.Length)
                return;
            hiddenAbilityIds[index] = abilityId;
        }

        /// <summary>该能力是否在本势力隐藏槽位中（对齐 s11_scen_obj_force.cpp:505-513 get_hidden_ability_index）</summary>
        public bool HasHiddenAbility(int abilityId)
        {
            if (hiddenAbilityIds == null || abilityId < 0)
                return false;
            for (int i = 0; i < hiddenAbilityIds.Length; i++)
            {
                if (hiddenAbilityIds[i] == abilityId)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 本势力已掌握（研究完成）的能力 Id 集合。
        ///
        /// 对齐出处：Open311 的 `forces_[id].learned_abilities_` 与
        /// `has_ability()` / `get_researchable_ability_list()` 的前置判断。
        /// </summary>
        [JsonProperty]
        [JsonConverter(typeof(HashSetIntJsonConverter))]
        public HashSet<int> learnedAbilityIds = new HashSet<int>();

        /// <summary>
        /// 各能力在本势力内已被学习的次数（key = Ability Id）。
        /// 对齐出处：Open311 `Force::get_learning_counter(ability_id)`，
        /// 与 `Ability::get_learning_limit_count()` 比较决定还能不能再学。
        /// </summary>
        [JsonProperty]
        public Dictionary<int, int> abilityLearnCounters = new Dictionary<int, int>();

        /// <summary>
        /// 正在研究的能力 Id（-1 表示空闲）。
        /// 对齐出处：Open311 `Force::get_researching_ability_id()`。
        /// </summary>
        [JsonProperty]
        public int researchingAbilityId = -1;

        /// <summary>当前研究还需的回合数（归零即完成，能力进入 <see cref="learnedAbilityIds"/>）</summary>
        [JsonProperty]
        public int researchingTurnsLeft;

        /// <summary>
        /// 本势力是否已掌握某条能力。
        /// 对齐出处：Open311 `Force::has_ability()`。
        /// </summary>
        /// <param name="abilityId">能力 Id</param>
        /// <returns>已掌握返回 true</returns>
        public bool HasAbility(int abilityId)
        {
            return learnedAbilityIds != null && learnedAbilityIds.Contains(abilityId);
        }

        /// <summary>
        /// 取某条能力在本势力内已被学习的次数。
        /// 对齐出处：Open311 `Force::get_learning_counter()`。
        /// </summary>
        /// <param name="abilityId">能力 Id</param>
        /// <returns>已学次数</returns>
        public int GetAbilityLearnCount(int abilityId)
        {
            if (abilityLearnCounters == null)
                return 0;
            return abilityLearnCounters.TryGetValue(abilityId, out int count) ? count : 0;
        }

        /// <summary>
        /// 记录"本势力又有一人学会了这条能力"。
        /// </summary>
        /// <param name="abilityId">能力 Id</param>
        public void MarkAbilityLearned(int abilityId)
        {
            if (abilityLearnCounters == null)
                abilityLearnCounters = new Dictionary<int, int>();
            abilityLearnCounters[abilityId] = GetAbilityLearnCount(abilityId) + 1;
        }

        /// <summary>
        /// AI指令集
        /// </summary>
        public List<System.Func<Force, Scenario, bool>> AICommandList = new List<System.Func<Force, Scenario, bool>>();

        /// <summary>
        /// AI 命令队列的读取游标。
        ///
        /// 旧实现每执行完一条命令就 <c>AICommandList.RemoveAt(0)</c>，整队跑完是 O(n²) 次数组搬移。
        /// 改成游标前进、跑完整队后一次性 <c>Clear</c>，摊还成 O(n)（与 RenderEvent 的事件队列同一取舍）。
        /// 语义不变：命令返回 false 时游标停在原地，下次进入从同一条命令继续。
        /// </summary>
        int aiCommandIndex = 0;

        /// <summary>
        /// 威胁过本势力的敌方部队ID列表(用于 AI 主动驱逐)。
        /// 敌方部队攻击本势力的城池 / 建筑 / 部队时会被记录,只要其仍存活且位于本势力领地内,
        /// 就会由距离最近的城市派兵歼灭。
        /// </summary>
        [JsonProperty]
        public List<int> threatTroopIds = new List<int>();

        /// <summary>
        /// 驱逐求援登记表：求援城 Id → 让它打不动的威胁部队 Id。
        ///
        /// 【用途】某座城判定"兵力不足以驱逐"（我方可用兵力 / 敌群兵力 低于
        /// <c>AIConfig.driveOutMinForceRatio</c>）时在这里挂一条，
        /// 同势力里兵力充裕、距离合适的城会接单出兵（<c>CityAI.TryAidDriveOut</c>）。
        /// 这是"三支小队上去送菜"的第二道补救：自己打不动，不等于全势力都打不动。
        ///
        /// 【为什么不入档】纯运行时状态，每次势力回合开始都会重算；
        /// 序列化它只会把过期请求带进存档。故标 JsonIgnore，读档后按需重建。
        /// </summary>
        [JsonIgnore]
        public Dictionary<int, int> driveOutAidRequests;

        /// <summary>
        /// 清理过期求援用的临时键表（复用，避免每势力每回合新建 List）。
        /// 单线程主循环访问，不存在并发问题。
        /// </summary>
        [JsonIgnore] static readonly List<int> tempStaleAidCityIds = new List<int>();

        /// <summary>
        /// 登记一条驱逐求援（同一座城只保留最新一条，后登记者覆盖）。
        /// </summary>
        /// <param name="cityId">发起求援的城 Id</param>
        /// <param name="threatTroopId">该城打不动的威胁部队 Id</param>
        public void RequestDriveOutAid(int cityId, int threatTroopId)
        {
            if (driveOutAidRequests == null)
                driveOutAidRequests = new Dictionary<int, int>();
            driveOutAidRequests[cityId] = threatTroopId;
        }

        /// <summary>
        /// 清除某座城的驱逐求援（本城已能自行处理、目标已消失或已放弃时调用）。
        /// </summary>
        /// <param name="cityId">求援城 Id</param>
        public void ClearDriveOutAid(int cityId)
        {
            if (driveOutAidRequests == null || driveOutAidRequests.Count == 0)
                return;
            driveOutAidRequests.Remove(cityId);
        }

        /// <summary>
        /// 按威胁部队撤销求援登记（不分是哪座城提的）。
        ///
        /// 【为什么需要】某一座城接单并投入足够兵力后，这条求援就该消失 ——
        /// 否则同势力里每一座兵力达标的城都会再来响应一遍，
        /// 结果全势力扑向同一个敌群，别的方向反倒空虚。
        /// </summary>
        /// <param name="threatTroopId">威胁部队 Id</param>
        public void ClearDriveOutAidByThreat(int threatTroopId)
        {
            if (driveOutAidRequests == null || driveOutAidRequests.Count == 0)
                return;

            tempStaleAidCityIds.Clear();
            foreach (KeyValuePair<int, int> kv in driveOutAidRequests)
            {
                if (kv.Value == threatTroopId)
                    tempStaleAidCityIds.Add(kv.Key);
            }

            for (int i = 0; i < tempStaleAidCityIds.Count; i++)
                driveOutAidRequests.Remove(tempStaleAidCityIds[i]);
            tempStaleAidCityIds.Clear();
        }

        /// <summary>
        /// 记录一个对本势力实施过攻击的敌方部队。
        /// </summary>
        /// <param name="troop">实施攻击的敌方部队</param>
        public void MarkThreatTroop(Troop troop)
        {
            if (troop == null || !troop.IsAlive)
                return;
            // 只记"现在仍敌对"的部队:登庸主将等换旗场景下它可能已经不是敌人了
            if (!IsHostile(troop))
                return;
            if (threatTroopIds == null)
                threatTroopIds = new List<int>();
            if (threatTroopIds.Contains(troop.Id))
                return;
            threatTroopIds.Add(troop.Id);
        }

        /// <summary>
        /// 把某支部队从威胁名单里移除。
        /// 用途:部队换旗(登庸主将)、双方结盟 / 停战之后,立刻停止把它当驱逐目标,
        /// 否则 AI 会在同一个回合里派兵去打"已经变成自己人"的部队。
        /// </summary>
        /// <param name="troop">要移除的部队,可为空</param>
        public void RemoveThreatTroop(Troop troop)
        {
            if (troop == null) return;
            if (threatTroopIds == null || threatTroopIds.Count == 0) return;
            threatTroopIds.Remove(troop.Id);
        }

        /// <summary>
        /// 该部队现在是否仍应被本势力视为驱逐目标:存活、有归属、且与本势力敌对。
        /// 部队换旗后这里立刻变为 false,驱逐类 AI(FindThreatTroopInRange / HasThreatTroop)就不会误伤友军。
        /// </summary>
        /// <param name="troop">待判定的部队</param>
        /// <returns>是否仍是威胁</returns>
        bool IsHostile(Troop troop)
        {
            if (troop == null || !troop.IsAlive) return false;
            // 无归属的部队(主将已脱离但尚未收尾)不属于任何势力,不做驱逐
            if (troop.BelongForce == null) return false;
            return IsEnemy(troop.BelongForce);
        }

        /// <summary>
        /// 清理已阵亡、不存在或已不再敌对的威胁部队记录。
        ///
        /// 【为什么还要判敌我】以前只按"是否存活"过滤,部队换个势力(登庸)之后仍留在名单里,
        /// 只能等到下一次势力回合开始时处理,于是当回合内 AI 会照着旧名单去打自己人/友军。
        /// </summary>
        public void CleanupThreatTroops()
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return;

            // 【提前返回已去掉】原先"威胁名单为空就直接 return"会连带跳过求援登记表的清理，
            // 于是威胁已死 / 已换旗时求援会一直挂着，别的城反复跑来打一个不存在的目标。
            if (threatTroopIds != null && threatTroopIds.Count > 0)
            {
                for (int i = threatTroopIds.Count - 1; i >= 0; i--)
                {
                    Troop troop = scenario.troopsSet.Get(threatTroopIds[i]);
                    if (troop == null || !IsHostile(troop))
                        threatTroopIds.RemoveAt(i);
                }
            }

            CleanupDriveOutAidRequests(scenario);
        }

        /// <summary>
        /// 清理失效的驱逐求援登记：威胁部队已消失 / 已不再敌对 / 求援城已不存在。
        /// </summary>
        /// <param name="scenario">当前场景</param>
        void CleanupDriveOutAidRequests(Scenario scenario)
        {
            if (driveOutAidRequests == null || driveOutAidRequests.Count == 0)
                return;

            tempStaleAidCityIds.Clear();
            foreach (KeyValuePair<int, int> kv in driveOutAidRequests)
            {
                Troop troop = scenario.troopsSet.Get(kv.Value);
                if (troop == null || !IsHostile(troop))
                {
                    tempStaleAidCityIds.Add(kv.Key);
                    continue;
                }

                // 发起求援的城也要校验：城被攻陷 / 易主后，这条求援已经没有任何意义，
                // 留着只会让别的城跑去一块不属于自己的领地"帮忙"。
                City askCity = scenario.citySet.Get(kv.Key);
                if (askCity == null || !askCity.IsAlive || askCity.BelongForce != this)
                    tempStaleAidCityIds.Add(kv.Key);
            }

            for (int i = 0; i < tempStaleAidCityIds.Count; i++)
                driveOutAidRequests.Remove(tempStaleAidCityIds[i]);
            tempStaleAidCityIds.Clear();
        }

        // 【性能·容量预设】
        // 下面三个列表在 Force.UpdateTurnInfo / UpdateCityCount 里是"Clear() 后按势力规模重新装填"的模式。
        // List.Clear() 只清元素、保留内部数组，因此扩容只会在**首次装填**时发生 —— 但首次装填是
        // 4→8→16→… 的连续翻倍，每翻一次都要新分配数组并 Array.Copy。
        // Profiler 里 Force.UpdateTurnInfo 单帧 6.5 KB GC 中，有 2.0 KB 就是 CityList 这样翻倍翻出来的。
        // 按常见规模一次性给足容量，把"多次翻倍"压成"构造时一次分配"，之后整个对局都不再扩容。

        /// <summary>
        /// 相邻势力（一个势力周边的敌对势力通常不超过 10 个）
        /// </summary>
        public List<Force> NeighborForceList = new List<Force>(16);

        /// <summary>
        /// 相邻非本势力的城市（接壤据点，含港关，按 64 预置）
        /// </summary>
        public List<City> NeighborCityList = new List<City>(64);

        /// <summary>
        /// 本势力的城市（含港关，按 128 预置 —— 最大势力全盛期也在百位量级）
        /// </summary>
        public List<City> CityList = new List<City>(128);

        /// <summary>
        /// 国力值
        /// </summary>
        public int FightPower;

        /// <summary>
        /// 执行建筑行为的建筑列表(建筑攻击等)
        /// </summary>
        Queue<BuildingBase> buildingBaseList = new Queue<BuildingBase>();

        /// <summary>
        /// 当前可以研发的科技列表
        /// </summary>
        public List<Technique> canResearchTechniqueList = new List<Technique>();

        /// <summary>
        /// 国家科技树
        /// </summary>
        public List<ForceTechnique> techniqueTree = new List<ForceTechnique>();

        /// <summary>
        /// 科技树最大等级
        /// </summary>
        public int techniqueMaxLevel = 0;

        /// <summary>
        /// 科技树最大行数
        /// </summary>
        public int techniqueMaxRow = 0;

        /// <summary>
        /// 可创建的物品类型列表
        /// </summary>
        public List<ItemType> createdItemTypes = new List<ItemType>();

        /// <summary>
        /// 判断是否与另一势力为敌对关系
        /// </summary>
        /// <param name="force">另一势力</param>
        /// <returns>是否为敌对关系</returns>
        public bool IsEnemy(Force force) { return IsEnemy(this, force); }

        /// <summary>
        /// 势力拥有的武将数量
        /// </summary>
        public int PersonCount { get; set; }

        /// <summary>
        /// 势力拥有的城市数量
        /// </summary>
        public int CityCount { get; set; }

        /// <summary>
        /// 势力拥有的城寨数量
        /// </summary>
        public int CityBaseCount { get; set; }

        /// <summary>
        /// 势力的颜色
        /// </summary>
        public Color Color => mFlag.color;

        /// <summary>
        /// 当前运行的军团
        /// </summary>
        public Corps CurRunCorps { get; set; }

        /// <summary>
        /// 势力的行动列表
        /// </summary>
        public List<ActionBase> actionList;

        /// <summary>
        /// 势力的可配置加成数据（带兵上限 / 士气上限 / 兵种攻防移动）。
        /// <para>基础值写在剧本或存档 JSON 中；修改型 Action 只改运行时增量（不入档），
        /// 由 <see cref="Bonus"/> 对外提供合并后的只读视图。</para>
        /// </summary>
        [JsonProperty]
        ForceBonusData bonus = new ForceBonusData();

        /// <summary>
        /// 势力加成数据，保证非 null（兼容旧存档里缺少 Bonus 字段的情况）。
        /// </summary>
        public ForceBonusData Bonus { get { return bonus ?? (bonus = new ForceBonusData()); } }

        /// <summary>
        /// 外交失败次数记录 (key: 目标势力ID, value: 失败次数)
        /// </summary>
        [JsonProperty]
        public Dictionary<int, int> DiplomacyFailCount = new Dictionary<int, int>();

        /// <summary>
        /// 外交免疫时间记录 (key: 目标势力ID, value: 免疫结束时间)
        /// </summary>
        [JsonProperty]
        public Dictionary<int, int> DiplomacyImmunityTime = new Dictionary<int, int>();

        // ================= 原版外交计时器（对齐 Open311 s11_scen.h:882-900）=================
        //
        // 原版三套计时器都以「周」为单位并逐周递减（s11_game_week.cpp:259-319）；
        // 本项目一个回合 = 一旬，这里统一按「回合」递减，语义等价（换算只影响显示文案）。

        /// <summary>
        /// 我方请求援军的对象势力 Id（-1 = 无请求）。对应 Open311 的 request_force_。
        /// 只有「援军请求」成功时写入，到期或被撤回时清回 -1。
        /// </summary>
        [JsonProperty] public int requestForceId = -1;

        /// <summary>
        /// 援军请求的剩余回合数。归零时要撤回当初为此派出的部队。对应 request_timer_。
        /// </summary>
        [JsonProperty] public int requestTimer = 0;

        /// <summary>
        /// 外交禁令剩余回合数：我方（玩家）提案被 AI 拒绝后进入禁谈期，期间 AI 不再受理我方提案。
        /// 对应 Open311 的 diplomacy_ban_timer_（失败分支里的 force_set_diplomacy_ban_timer(9)）。
        /// </summary>
        [JsonProperty] public int diplomacyBanTimer = 0;

        /// <summary>
        /// 对指定势力的友好度（0~100，50 = 中立）。对齐 Open311 的 Force::get_like。
        ///
        /// 【存储口径】Scenario.RelationMap **直存 like**（0~100、双向对称写入），
        /// 与 Open311 的 Force::like_ 完全同尺度，读取不做任何换算。
        /// 旧版本（raw -5000~5000）的存档在 Scenario.Init 里由值域探测自动迁移，
        /// 见 Scenario.Init 的「关系值尺度迁移」段。
        /// </summary>
        /// <param name="other">目标势力</param>
        /// <returns>0~100 的友好度，取不到场景时返回中立值 50</returns>
        public int GetLike(Force other)
        {
            if (other == null || other == this) return DiplomacyRules.DefaultLike;

            Scenario scenario = Scenario.Cur;
            if (scenario == null) return DiplomacyRules.DefaultLike;

            // RelationMap 与 Open311 的 Force::like_ 同尺度，直接返回，不做换算。
            return scenario.GetRelation(this, other);
        }

        /// <summary>
        /// 设置友好度（0~100），直接写入 Scenario.RelationMap。对应 Open311 的 Force::set_like。
        /// </summary>
        /// <param name="other">目标势力</param>
        /// <param name="like">目标友好度，超出 0~100 会被截断</param>
        public void SetLike(Force other, int like)
        {
            if (other == null || other == this) return;

            Scenario scenario = Scenario.Cur;
            if (scenario == null) return;

            if (like < 0) like = 0;
            else if (like > DiplomacyRules.MaxLike) like = DiplomacyRules.MaxLike;

            // 【已改为 0~100 直存】直接写目标值，不再换算成 raw
            int current = scenario.GetRelation(this, other);
            if (like == current)
                return;
            scenario.AddRelation(this, other, like - current);
        }

        /// <summary>
        /// 增减友好度（双向对称写入）。对应 Open311 的 force_add_like（s11_sys_scen_force.cpp:120-134）。
        /// </summary>
        /// <param name="other">目标势力</param>
        /// <param name="delta">变化量，可为负</param>
        public void AddLike(Force other, int delta)
        {
            if (other == null || other == this || delta == 0) return;
            SetLike(other, GetLike(other) + delta);
        }

        /// <summary>
        /// <summary>
        /// 被二虎竞食挑动的记录 (key: 被一起挑拨的对方势力ID, value: 挑拨落地的回合)。
        /// 二虎竞食只改关系数值，不直接动同盟结构；"关系跌破阈值后要不要破盟开战"留给被挑拨的
        /// 两方在各自 AI 回合里判定（CityStrategyAI），本字段就是那次计略的凭据，且是一次性消耗品。
        /// </summary>
        [JsonProperty]
        public Dictionary<int, int> StrategyWarSeedTurn = new Dictionary<int, int>();

        /// <summary>
        /// 记下二虎竞食的挑拨凭据：本势力与 other 的关系刚刚被第三方打坏。
        /// 由 CityStrategyActionTwoTigers 在成功结算时调用，双方各记一份。
        /// </summary>
        /// <param name="other">一同被挑拨的对方势力</param>
        public void MarkStrategyWarSeed(Force other)
        {
            if (other == null || other == this)
                return;
            StrategyWarSeedTurn[other.Id] = Scenario.Cur?.TurnCount ?? 0;
        }

        /// <summary>
        /// 取走二虎竞食的挑拨凭据：一次性消费，取过就不再触发第二次破盟，
        /// 避免同一笔账在后续每个 AI 回合里反复放大。
        /// </summary>
        /// <param name="other">被一起挑拨的对方势力</param>
        /// <returns>存在未消费的凭据返回 true</returns>
        public bool TakeStrategyWarSeed(Force other)
        {
            if (other == null)
                return false;
            if (!StrategyWarSeedTurn.TryGetValue(other.Id, out int turn))
                return false;
            // 陈旧凭据同样消费掉：只保留"最近一次"挑拨的效力，过期即作废
            StrategyWarSeedTurn.Remove(other.Id);
            int keepTurns = Scenario.Cur?.Variables.cityStrategyGrudgeKeepTurns ?? 0;
            return (Scenario.Cur?.TurnCount ?? 0) - turn <= keepTurns;
        }

        /// <summary>
        /// 清掉过期的计略记录，防止两个字典在长局里无上限增长。
        /// 只由 AI 回合（CityStrategyAI）调用，不参与判定逻辑。
        /// </summary>
        /// <param name="keepTurns">超过该回合数的记录视为过期</param>
        public void CleanupCityStrategyMarks(int keepTurns)
        {
            if (keepTurns <= 0)
                return;
            PruneTurnDictionary(StrategyWarSeedTurn, keepTurns);
        }

        /// <summary>
        /// 按"记录时点 + 保留窗口"淘汰过期项。
        /// </summary>
        /// <param name="record">key 为对方势力ID、value 为落地回合的字典</param>
        /// <param name="keepTurns">保留窗口（回合）</param>
        private static void PruneTurnDictionary(Dictionary<int, int> record, int keepTurns)
        {
            if (record == null || record.Count == 0)
                return;
            int now = Scenario.Cur?.TurnCount ?? 0;
            List<int> expired = null;
            foreach (KeyValuePair<int, int> pair in record)
            {
                if (now - pair.Value > keepTurns)
                {
                    expired = expired ?? new List<int>();
                    expired.Add(pair.Key);
                }
            }
            if (expired == null)
                return;
            for (int i = 0; i < expired.Count; i++)
                record.Remove(expired[i]);
        }

        /// <summary>
        /// 能够建造的建筑集合
        /// </summary>
        public List<BuildingType> canBuildMilitaryBuildingType = new List<BuildingType>();


        public override void OnScenarioPrepare(Scenario scenario)
        {
            if (Governor > 0)
                mGovernor = scenario.personSet.Get(Governor);
            if (Counsellor > 0)
                mCounsellor = scenario.personSet.Get(Counsellor);
            mFlag = scenario.CommonData.Flags.Get(Flag);
            if (mFlag == null)
                mFlag = scenario.CommonData.Flags.Get(0);

            // 国号解析（存档只存 Id，按需解析成对象）
            if (NationId > 0)
                mNation = scenario.CommonData.Nations.Get(NationId);

            // 【int[] → 对象】本势力序列化列表的解析（追加进已有方法）
            if (AllianceList_list != null && AllianceList_list.Length > 0 && AllianceList.Count == 0)
                AllianceList.FromArray(AllianceList_list);
            if (InitTechniques_list != null && InitTechniques_list.Length > 0 && InitTechniques.Count == 0)
                InitTechniques.FromArray(InitTechniques_list);
            if (Techniques_list != null && Techniques_list.Length > 0 && Techniques.Count == 0)
                Techniques.FromArray(Techniques_list);

            // 隐藏能力槽：**不再开局随机填槽**（原版 force_init_hidden_ability 的行为已按需求移除）。
            // 改为按前置激活：开局时前置必然不满足 → 一个都不填。
            //
            // ① 先清理：旧存档带着"随机预填制"时期的槽内容（前置可能根本没研究），
            //    不清的话界面上会冒出玩家点不动的隐藏能力（例如猛者 hiddenSlot=6 却出现在图上）。
            // ② 再补激活：把"前置早就研究完、但槽位还空着"的情况补上（新激活的会带"待播动画"标记）。
            AbilityStudySystem.PruneHiddenAbilitySlots(this, scenario);
            AbilityStudySystem.TryActivateHiddenAbilities(this, scenario);
        }

        /// <summary>
        /// 隐藏能力槽是否全空。
        /// <para>注意：激活制改造后这个方法**不再用于初始化判断**（原版"槽全空则随机填 5 个"的入口已移除），
        /// 仅作为调试/工具用的状态查询保留。</para>
        /// </summary>
        /// <returns>全空返回 true</returns>
        public bool IsAllHiddenAbilityEmpty()
        {
            if (hiddenAbilityIds == null)
                return true;
            for (int i = 0; i < hiddenAbilityIds.Length; i++)
            {
                if (hiddenAbilityIds[i] >= 0)
                    return false;
            }
            return true;
        }

        public override void OnScenarioSave(Scenario scenario)
        {
            Governor = mGovernor?.Id ?? 0;
            Counsellor = mCounsellor?.Id ?? 0;

            // 存档前回写 int[]（追加进已有方法；否则会把读档时的旧 id 存回去）
            AllianceList_list = AllianceList != null ? AllianceList.ToArray() : null;
            InitTechniques_list = InitTechniques != null ? InitTechniques.ToArray() : null;
            Techniques_list = Techniques != null ? Techniques.ToArray() : null;
        }

        /// <summary>
        /// 初始化势力
        /// </summary>
        /// <param name="scenario">当前场景</param>
        public override void Init(Scenario scenario)
        {
            // 读档 / 重开时任务队列可能来自上一局的内存残留，先置空，首次访问再按名册重建
            mMissionPersons = null;

            if (mGovernor == null)
            {
                IsAlive = false;
                return;
            }

            // 重建被动 Action 前先清空上局残留的运行时增量（配置值 bonus 本身保留）。
            // 增量不入档，若不在这里归零，同一进程内重复 Init 会叠加副本。
            Bonus.ResetDeltas();

            actionList = new List<ActionBase>();
            // 【性能】原 Techniques.ForEach(x => …) 的 lambda 捕获 this，每次调用分配闭包 + 委托。
            // SangoObjectList.ForEach 是**倒序**遍历（Count-1 → 0），这里保持倒序，
            // 避免改变 InitActions 往 actionList 里的注册顺序（会影响被动效果的结算次序）。
            for (int i = Techniques.Count - 1; i >= 0; i--)
            {
                Technique equipped = Techniques[i];
                if (equipped != null)
                    equipped.InitActions(actionList, this);
            }
            InitTechniquesTree(scenario);
            UpdateTurnInfo(scenario, false);

            // 迷雾模式下“敌军目标为我方城池”的军师提醒改由视野边沿事件驱动。
            GameEvent.OnEnemyTroopFirstVisible += OnEnemyTroopFirstVisible;

            Sango.Log.Info($"{ColorName} CityCount = {CityCount}");
        }

        public override void Clear()
        {
            base.Clear();
            GameEvent.OnEnemyTroopFirstVisible -= OnEnemyTroopFirstVisible;
            mMissionPersons = null;

            if (actionList != null)
            {
                for (int i = 0; i < actionList.Count; i++)
                    actionList[i].Clear();

                actionList.Clear();
                actionList = null;
            }


        }

        /// <summary>
        /// 遍历建筑类型表用的复用缓冲。
        ///
        /// 【为什么不在方法里 new】本方法每个势力回合开始时都会跑一次，
        /// 原实现刻意避开 lambda / 临时集合（Profiler 里曾有 4.5 KB/帧）。
        /// 建筑类型表换了 Map 之后没有 <c>objects</c> 数组可按下标走，
        /// 这里用"静态缓冲 + 静态委托"保持同样的零分配特性。
        /// </summary>
        static readonly List<BuildingType> sBuildingTypeBuffer = new List<BuildingType>(64);
        /// <summary>把建筑类型塞进复用缓冲的静态委托（只分配一次）</summary>
        static readonly System.Action<BuildingType> sCollectBuildingType = x => sBuildingTypeBuffer.Add(x);

        public void UpdateCanBuildBuildingTypes()
        {
            canBuildMilitaryBuildingType.Clear();
            // 【性能】原实现是 ForEach(x => …) 里再套 RemoveAll(b => …) / Exists(b => …)，
            // 后两个 lambda 都捕获了循环变量 x，每命中一个可建造类型就现分配一个闭包 + 一个委托。
            // 本方法由 UpdateTurnInfo 在每个势力回合开始时调用，Profiler 中这条路径的
            // 单帧 GC 是 4.5 KB（Force.UpdateCanBuildBuildingTypes，26 个建筑类型各 ~172 B）。
            // 这里改成三条就地循环，筛选与替换规则逐条照搬原写法。
            // 建筑类型表是 Map（无 objects 数组），用静态缓冲收集后按下标遍历，保持零分配
            sBuildingTypeBuffer.Clear();
            Scenario.Cur.CommonData.BuildingTypes.ForEach(sCollectBuildingType);
            for (int i = 0; i < sBuildingTypeBuffer.Count; i++)
            {
                BuildingType x = sBuildingTypeBuffer[i];
                if (x == null)
                    continue;
                // 判定顺序与原写法保持一致（IsIntrior → IsValid → canBuild）
                if (x.IsIntrior || !x.IsValid(this) || !x.canBuild)
                    continue;

                if (x.level > 1)
                {
                    // 高等级顶掉同类低等级：等价于原 RemoveAll(b => b.kind == x.kind && b.level < x.level)
                    for (int k = canBuildMilitaryBuildingType.Count - 1; k >= 0; k--)
                    {
                        BuildingType b = canBuildMilitaryBuildingType[k];
                        if (b.kind == x.kind && b.level < x.level)
                            canBuildMilitaryBuildingType.RemoveAt(k);
                    }
                    canBuildMilitaryBuildingType.Add(x);
                }
                else
                {
                    // 原 Exists(b => b.kind == x.kind && x.level > 1)：
                    // 注意条件判断的是 x.level，而能进到本分支说明 x.level <= 1，该条件恒为 false。
                    // 【保持原行为】这里不擅自改成 b.level 相关的语义，只把委托换成循环以消除分配；
                    // 若确认本意是"已有更高等级同类则跳过"，需要单独确认后再改。
                    bool exists = false;
                    for (int k = 0; k < canBuildMilitaryBuildingType.Count; k++)
                    {
                        BuildingType b = canBuildMilitaryBuildingType[k];
                        if (b.kind == x.kind && x.level > 1)
                        {
                            exists = true;
                            break;
                        }
                    }
                    if (!exists)
                        canBuildMilitaryBuildingType.Add(x);
                }
            }
        }

        /// <summary>
        /// 是否拥有指定的势力能力标记位。
        /// </summary>
        /// <param name="flag">标记位（见 <see cref="ForceAbilityFlags"/>）</param>
        /// <returns>已置位返回 true</returns>
        public bool HasAbilityFlag(ForceAbilityFlags flag)
        {
            return (AbilityFlags & (int)flag) != 0;
        }

        /// <summary>
        /// 设置或清除势力能力标记位。
        ///
        /// 【不要直接改 <see cref="AbilityFlags"/>】位运算集中在这里，避免各处手写 <c>|=</c> / <c>&amp;=~</c>
        /// 时算错掩码；将来若要加"标记位变更"的联动（存档脏标记、UI 刷新），也只需要改这一处。
        /// </summary>
        /// <param name="flag">标记位（见 <see cref="ForceAbilityFlags"/>）</param>
        /// <param name="value">true = 置位，false = 清除</param>
        public void SetAbilityFlag(ForceAbilityFlags flag, bool value = true)
        {
            if (value)
                AbilityFlags |= (int)flag;
            else
                AbilityFlags &= ~(int)flag;
        }

        /// <summary>
        /// 授予一项技巧（供剧本事件、外交请求等外部流程使用）。
        ///
        /// 【为什么必须封装在这里】授予技巧不是"往 Techniques 里加一条"那么简单：
        ///   · Techniques 是运行期对象列表，存档字段是 Techniques_list，两者要同步；
        ///   · 技巧的被动效果要靠 <see cref="Technique.InitActions"/> 注册进 actionList，
        ///     漏了就会出现"科技树里已点亮、实际效果却全都没有"；
        ///   · techniqueTree / canBuildMilitaryBuildingType 都是派生数据，必须重建。
        /// 这三件事都在 Force 内部，外部拼不出来，因此提供这个入口。
        /// </summary>
        /// <param name="technique">技巧</param>
        /// <returns>true = 本次新授予；false = 参数为空或已掌握</returns>
        public bool GainTechnique(Technique technique)
        {
            if (technique == null) return false;

            if (Techniques == null)
                Techniques = new SangoObjectList<Technique>();

            // 已掌握就不再重复注册被动效果，否则 actionList 会堆积重复项
            if (Techniques.Contains(technique.Id)) return false;

            Techniques.Add(technique);
            // 存档字段同步（OnScenarioSave 也会同步，但这里立刻刷一遍便于中途存档）
            Techniques_list = Techniques.ToArray();

            if (actionList == null) actionList = new List<ActionBase>();
            technique.InitActions(actionList, this);

            Scenario scenario = Scenario.Cur;
            if (scenario != null)
            {
                InitTechniquesTree(scenario);
                UpdateCanBuildBuildingTypes();
            }

            return true;
        }

        /// <summary>
        /// 移除一项已掌握的技巧（**编辑器 / 调试专用**）。
        ///
        /// 【为什么需要单独实现】<see cref="GainTechnique"/> 的注释里说明了技巧必须同步
        /// Techniques 运行期列表、Techniques_list 存档字段、被动 action 注册与派生数据；
        /// 移除方向同样要处理这四件事，而 Open311 没有提供"撤销技巧"的接口
        /// （见 EventEffectsDiplomacy 的"明确不支持 ForceRemoveTechnique"说明）。
        ///
        /// 【被动 action 的处理】InitActions 注册进 actionList 的实例没有"来源技巧"标记，
        /// 无法精确摘除某一条，因此这里按当前 Techniques 全量重建：
        /// 先 Clear 旧实例，再按 Init 的同序重新注册。重建后剩余技巧的效果与读档后一致。
        /// </summary>
        /// <param name="technique">要移除的技巧</param>
        /// <returns>true = 本次确实移除；false = 参数为空或本势力未掌握</returns>
        public bool RemoveTechnique(Technique technique)
        {
            if (technique == null)
                return false;
            if (Techniques == null || !Techniques.Contains(technique.Id))
                return false;

            Techniques.Remove(technique);
            // 存档字段同步（OnScenarioSave 也会同步，这里立刻刷一遍便于中途存档）
            Techniques_list = Techniques.ToArray();

            RebuildTechniqueActionList();

            // 技巧树只由 InitTechniques（各系根节点）决定，与"已掌握列表"无关，无需重建；
            // 但"可建造建筑 / 可生产道具 / 城池与部队属性"依赖已掌握技巧，必须刷新。
            UpdateCanBuildBuildingTypes();
            UpdateValidCreatedItemTypes();

            ForEachCityBase(x => x.UpdateCalculate());
            ForEachTroop(x => x.CalculateAttribute(Scenario.Cur));
            return true;
        }

        /// <summary>
        /// 按当前 <see cref="Techniques"/> 重建被动 action 列表。
        ///
        /// 顺序与 <see cref="Init"/> 保持一致（倒序遍历、逐个 InitActions），
        /// 否则被动效果的结算次序会与读档后不同，可能造成战斗结果差异。
        /// </summary>
        void RebuildTechniqueActionList()
        {
            if (actionList == null)
            {
                actionList = new List<ActionBase>();
            }
            else
            {
                for (int i = 0; i < actionList.Count; i++)
                {
                    if (actionList[i] != null)
                        actionList[i].Clear();
                }
                actionList.Clear();
            }

            for (int i = Techniques.Count - 1; i >= 0; i--)
            {
                Technique equipped = Techniques[i];
                if (equipped != null)
                    equipped.InitActions(actionList, this);
            }
        }

        /// <summary>
        /// 势力加成被运行时改动后，刷新受影响的据点与部队属性。
        /// <para>技巧增减（AddTechnique / GainTechnique / RemoveTechnique）内部已经会刷新，
        /// 本方法供"脚本/调试直接改 Force.Bonus 或外部挂载修改型 Action"的场景调用，
        /// 保证改动当回合生效而不用等到下一次全量属性重算。</para>
        /// </summary>
        public void RefreshBonusEffects(Scenario scenario)
        {
            Scenario s = scenario != null ? scenario : Scenario.Cur;
            ForEachCityBase(x => x.UpdateCalculate());
            ForEachTroop(x => x.CalculateAttribute(s));
        }

        /// <summary>
        /// 让本势力灭亡（供剧本事件调用）。
        ///
        /// 【安全前置】要求本势力**已经没有任何城池**，否则直接拒绝。
        /// 理由：城池移交（ChangeCorps / UpdateCorps）牵动城内武将、建筑、俘虏三份名单，
        /// 必须先由事件逐城移交完毕，再走灭亡清理；把两件事揉在一起，
        /// 一旦中途失败就会留下"城已改属、人还在旧势力"的半死状态。
        /// 事件里的正确写法是：CityChangeBelong × N → ForceExtinguish。
        ///
        /// 【与城池陷落流程的关系】引擎在"最后一城陷落"时有一段内联的灭亡清理
        /// （City.cs 的 destroyedForce 段）。本方法是同一套语义的事件侧入口：
        /// 军团失效 → 势力失效 → 俘虏解绑 → 武将下野 → 从场景移除 → 抛 OnForceFall。
        /// 两处若改动必须同步，否则会出现"事件灭亡的势力残留军团""陷落的势力没清俘虏"。
        /// </summary>
        /// <returns>true = 已执行灭亡；false = 前置不满足</returns>
        public bool Extinguish()
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null) return false;

            if (IsPlayer)
            {
                Sango.Log.Warning($"事件：拒绝灭亡玩家势力 {Name}（玩家势力灭亡请走游戏结束流程，不要用事件效果）");
                return false;
            }

            // 前置：必须已经无城
            // 【性能】以下四处原来都是 ForEach(lambda)：lambda 捕获了 this / 局部变量，
            // 每执行一次就分配一个闭包对象和一个委托。势力灭亡虽不是每帧路径，
            // 但它是"一次扫描全地图对象"的地方，闭包本身不贵、遍历量很大，
            // 统一改为按底层容器直接循环（SangoObjectSet 的元素固定在下标位，
            // Remove 只是把该位置置 null，不移动元素，因此按下标遍历与 ForEach 等价）。
            bool hasCity = false;
            City[] cityArray = scenario.citySet.objects;
            for (int i = 1; i < cityArray.Length; i++)
            {
                City city = cityArray[i];
                if (city != null && city.BelongForce == this)
                {
                    hasCity = true;
                    break;
                }
            }
            if (hasCity)
            {
                Sango.Log.Warning($"事件：{Name} 名下仍有城池，拒绝灭亡。请先用城池易主效果逐城移交");
                return false;
            }

            Force destroyedForce = this;

            // ① 军团失效并移出场景
            Corps[] corpsArray = scenario.corpsSet.objects;
            for (int i = 1; i < corpsArray.Length; i++)
            {
                Corps corps = corpsArray[i];
                if (corps == null || corps.BelongForce != destroyedForce)
                    continue;
                corps.IsAlive = false;
                scenario.Remove(corps);
            }

            // ② 本势力关押的俘虏解除归属，避免指向一个已不存在的势力
            if (BeCaptiveList != null)
            {
                for (int i = 0; i < BeCaptiveList.Count; i++)
                {
                    Person captive = BeCaptiveList[i];
                    if (captive != null && captive.BelongForce == destroyedForce)
                        captive.BelongCorps = null;
                }
                BeCaptiveList.Clear();
            }

            // ③ 全势力武将下野（与城池陷落时的"最后一城"分支同一口径）
            Person[] personArray = scenario.personSet.objects;
            for (int i = 1; i < personArray.Length; i++)
            {
                Person person = personArray[i];
                if (person == null || person.BelongForce != destroyedForce)
                    continue;

                person.ClearMission();
                if (person.IsPrisoner)
                {
                    // 随军俘虏：经部队接口摘除，避免 captiveList / 势力俘虏名录残留悬空引用
                    person.mBelongTroop?.RemoveCaptive(person);
                }
                else if (person.IsValid)
                {
                    person.LeaveToWild();
                }
                person.workingBuilding = null;
                person.mBelongTroop = null;
                person.BelongCorps = null;
            }

            // ③' 城外设施（地图建筑）随势力处置。
            // 事件侧灭亡没有"受降方"，按彻底灭亡处理（设施拆除）。
            // 不处理的话，建筑的 BelongForce 会一直指向一个已移出 forceSet 的势力：
            // 地图上仍按旧势力色渲染，且 SangoObject.IsEnemy 会把它判成敌军目标。
            ReleaseBuildingsOnRuin(null);

            // ④ 本势力失效并移出场景
            IsAlive = false;
            scenario.Remove(this);

            // ⑤ 抛出灭亡信号（city / troop 传 null 表示"非城池陷落导致"，
            //    订阅方 ScenarioEventManager.OnForceFall 只用第一个参数，安全）
            GameEvent.OnForceFall?.Invoke(this, null, null);

            Sango.Log.Info($"事件：{Name} 势力灭亡");
            return true;
        }

        /// <summary>
        /// 势力灭亡时处置名下**城外设施**（地图建筑 Building）。
        ///
        /// 【原版对齐】`force_ruin` 在武将 / 军团结算之前先分派建筑
        /// （s11_sys_scen_force.cpp:958-961）：
        /// <code>
        /// if (surrendered and by) force_surrender_all_buildings(self, by);
        /// else                    force_empty_all_kyotens(self);
        /// </code>
        /// 投降合并 → 设施随势力整体移交受降方；彻底灭亡 → 设施清空。
        ///
        /// 【本项目为什么必须显式做】
        /// 地图建筑（Building）的归属是**独立字段**（<c>BuildingBase.BelongForceId</c>），
        /// 不像内政设施那样从所属都市派生（见 BuildingBase.cs 的 OnScenarioPrepare 注释）。
        /// 灭亡时不同步，建筑的 BelongForce 会继续指向一个已从 forceSet 移除的势力，导致：
        ///   · 地图上仍按旧势力颜色渲染（看起来"还是他的"）；
        ///   · <c>SangoObject.IsEnemy</c> 把它判成敌军目标，玩家可以继续攻击一个已灭亡的势力。
        ///
        /// 【为什么不改成"清空归属变中立"】
        /// <c>SangoObject.IsEnemy</c> 在任一方为 null 时返回 **true**（视为敌人），
        /// 清空归属后建筑照样会被判成敌方目标 —— 彻底灭亡只能拆除。
        /// </summary>
        /// <param name="by">受降方；为 null 表示彻底灭亡，设施直接拆除</param>
        void ReleaseBuildingsOnRuin(Force by)
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.buildingSet == null)
                return;

            // 受降方接收设施时挂到其君主所在军团，保证 BelongCorps / BelongForce 成对
            Corps surrenderCorps = null;
            if (by != null && by.mGovernor != null)
                surrenderCorps = by.mGovernor.BelongCorps;

            // 【不能边遍历边 Remove】buildingSet 的遍历与移除共用同一容器，
            // 拆除分支先收集再统一处理。
            List<Building> razeList = null;
            int surrenderCount = 0;

            // 【性能】原 ForEach(lambda) 捕获 this / by / surrenderCorps / razeList，
            // 改为按 buildingSet 的底层数组直接遍历（同 ForEach 的 1..Length 正序）。
            Building[] buildingArray = scenario.buildingSet.objects;
            for (int i = 1; i < buildingArray.Length; i++)
            {
                Building x = buildingArray[i];
                if (x == null || !x.IsAlive || x.BelongForce != this)
                    continue;

                if (by != null)
                {
                    x.BelongForce = by;
                    x.BelongCorps = surrenderCorps;
                    x.BelongForceId = by.Id;
                    x.BelongCorpsId = surrenderCorps != null ? surrenderCorps.Id : 0;
                    surrenderCount++;
                }
                else
                {
                    if (razeList == null)
                        razeList = new List<Building>();
                    razeList.Add(x);
                }
            }

            if (surrenderCount > 0)
                Sango.Log.Info($"*[灭亡]{Name} 名下 {surrenderCount} 座城外设施移交给 {by.Name}");

            if (razeList != null && razeList.Count > 0)
            {
                for (int i = 0; i < razeList.Count; i++)
                {
                    Building building = razeList[i];
                    if (building == null) continue;
                    building.IsAlive = false;
                    scenario.Remove(building);
                }
                Sango.Log.Info($"*[灭亡]{Name} 名下 {razeList.Count} 座城外设施随势力拆除");
            }
        }

        void InitTechniquesTree(Scenario scenario)
        {
            techniqueMaxLevel = 0;

            // 在这里初始化科技树
            techniqueTree.Clear();
            // 【性能】原 ForEach 闭包捕获 this/scenario；SangoObjectList.ForEach 为倒序遍历，
            // 这里保持倒序（下方对 techniqueTree 有 Sort，顺序本不敏感，但保持一致更安全）。
            for (int i = InitTechniques.Count - 1; i >= 0; i--)
            {
                Technique init = InitTechniques[i];
                if (init == null)
                    continue;
                ForceTechnique forceTechnique = new ForceTechnique()
                {
                    technique = init,
                    y = 0,
                };
                techniqueMaxLevel = Mathf.Max(techniqueMaxLevel, forceTechnique.FillChildren(scenario.CommonData.Techniques));
                techniqueTree.Add(forceTechnique);
            }
            techniqueTree.Sort((a, b) => a.technique.Id.CompareTo(b.technique.Id));
            techniqueMaxLevel++;

            for (int i = 0; i < techniqueTree.Count; i++)
            {
                int upY = 0, downY = 0;
                techniqueTree[i].UpdateY(ref upY, ref downY);

            }

            int startY = 0;
            for (int i = 0; i < techniqueTree.Count; i++)
            {
                ForceTechnique forceTechnique = techniqueTree[i];
                int minY = 0, maxY = 0;
                forceTechnique.GetMinMaxY(ref minY, ref maxY);
                int total = maxY - minY;
                forceTechnique.y = startY - minY;
                startY += total + 1;
            }
            techniqueMaxRow = startY + 1;
        }

        /// <summary>
        /// 准备科技列表
        /// </summary>
        /// <param name="scenario">当前场景</param>
        void prepareTechniqueList(Scenario scenario)
        {
            // 初始化可研究的科技
            canResearchTechniqueList.Clear();
            // 【性能】原写法 Techniques.ForEach(x => ...) 的 lambda 捕获了 this，
            // 每次调用都要分配一个闭包对象 + 一个 Action 委托。
            // 本方法由 UpdateTurnInfo 在每个势力回合开始时调用，是"每回合必跑"的路径，
            // 加上内层 CanResearch → HasTechnique 原本也会在 Contains(int) 里再分配，
            // Profiler 中这条链路单独贡献了 27.9 KB 的 GC（Force.UpdateTurnInfo 共 30.6 KB）。
            // 这里直接遍历底层字典的值集合（struct 枚举器，零分配），筛选条件与原逻辑一致。
            Dictionary<int, Technique> techniques = scenario.CommonData.Techniques.objects;
            foreach (KeyValuePair<int, Technique> kv in techniques)
            {
                Technique x = kv.Value;
                if (x == null)
                    continue;
                if (x.Id == ResearchTechnique)
                    continue;
                if (x.CanResearch(this))
                    canResearchTechniqueList.Add(x);
            }
        }

        /// <summary>
        /// 【运行期缓存 · 不序列化】同盟位掩码：按对方的 Id 取位，1 表示存在同盟协议。
        /// 由 <see cref="RebuildAllianceBits"/> 从 <see cref="AllianceList"/> 派生。
        /// </summary>
        ulong[] allianceBits;
        /// <summary>【运行期缓存 · 不序列化】停战位掩码，语义同 <see cref="allianceBits"/></summary>
        ulong[] truceBits;
        /// <summary>【运行期缓存】构建掩码时 AllianceList 的条数；与实际条数不一致即视为过期</summary>
        int allianceBitsCount = -1;

        /// <summary>
        /// 从 <see cref="AllianceList"/> 重建同盟 / 停战位掩码。
        ///
        /// 【为什么用位掩码】<see cref="IsAlliance"/> / <see cref="IsTruce"/> 位于
        /// <c>SangoObject.IsEnemy</c> 的最内层 —— AI 评分、ZOC 判定、技能可选目标、通行判定
        /// 全都经过它，一帧能调上万次。原实现每次都要遍历 AllianceList、再对每条协议
        /// 线性 <c>Contains</c> 双方的 ForceList，复杂度 O(协议数 × 参与方数)。
        /// 位掩码把单次查询压成"一次数组下标 + 一次位与"（O(1)），
        /// 且没有协议时走 <c>allianceBits == null</c> 的空快路径（绝大多数势力常年如此）。
        ///
        /// 【过期判定：为什么用条数当缓存键，而不是通知写入方】
        /// AllianceList 的写入点分散在外交结盟 / 停战 / 宣战 / 到期 / 劝降 / 挑拨等十余处，
        /// 逐个挂失效回调漏一个就会长期误判。本项目协议只会被 Add / Remove
        /// （从不原地替换元素），条数必然随之改变，因此 <c>AllianceList.Count</c>
        /// 就是充分的内容版本号。重建成本 O(协议数 × 参与方数)，只在关系变动后发生一次。
        ///
        /// 【与原实现等价性】原实现只判 <c>Contains(other)</c> 与 <c>allianceType</c>，
        /// 不看 IsAlive / leftCount（到期协议由 <see cref="Alliance.OnTurnStart"/> 主动摘除）。
        /// 这里同样只按"出现在协议里的势力"落位，语义一致。
        /// </summary>
        void RebuildAllianceBits()
        {
            SangoObjectList<Alliance> list = AllianceList;
            if (list == null || list.Count == 0)
            {
                allianceBitsCount = 0;
                allianceBits = null;
                truceBits = null;
                return;
            }
            allianceBitsCount = list.Count;

            // ① 先扫出最大参与方 Id，一次分配到位，避免边填边扩容
            int maxId = 0;
            for (int i = 0; i < list.Count; i++)
            {
                Alliance alliance = list[i];
                if (alliance == null || alliance.ForceList == null)
                    continue;
                for (int j = 0; j < alliance.ForceList.Count; j++)
                {
                    Force f = alliance.ForceList.Get(j);
                    if (f != null && f.Id > maxId)
                        maxId = f.Id;
                }
            }

            int words = (maxId >> 6) + 1;
            if (allianceBits == null || allianceBits.Length < words)
            {
                allianceBits = new ulong[words];
                truceBits = new ulong[words];
            }
            else
            {
                // 【必须清全量】只清前 words 段会留下尾部旧位：
                // 上一版协议的参与方 Id 可能更大（例如曾经与 Id=200 的异族结盟），
                // 这次最大 Id 只有 10，words 缩到 1，但 bits[1..] 的旧位仍在 ——
                // 之后查询那个旧 Id 会命中残留位，被误判成仍在同盟。
                System.Array.Clear(allianceBits, 0, allianceBits.Length);
                System.Array.Clear(truceBits, 0, truceBits.Length);
            }

            // ② 按协议类型落位
            for (int i = 0; i < list.Count; i++)
            {
                Alliance alliance = list[i];
                if (alliance == null || alliance.ForceList == null)
                    continue;

                ulong[] target = alliance.allianceType == AllianceType.Alliance ? allianceBits : truceBits;
                // 【以 leftCount 为准】IsAlive 是 Alliance.OnTurnStart 派生的缓存位，
                // 读档 / 事件创建后尚未走过回合开始时可能暂时为 false；只看 IsAlive 会
                // 让外交情报显示停战、但 AI 的 IsTruce / CheckAlliance 判成无停战。
                // 到期协议由 leftCount 归零后摘除，这里判 leftCount 已足够。
                if (target == truceBits && alliance.leftCount <= 0)
                    continue;

                for (int j = 0; j < alliance.ForceList.Count; j++)
                {
                    Force f = alliance.ForceList.Get(j);
                    if (f == null || f.Id < 0)
                        continue;
                    int word = f.Id >> 6;
                    if (word >= target.Length)
                        continue;
                    target[word] |= 1UL << (f.Id & 63);
                }
            }
        }

        /// <summary>
        /// 确保位掩码与 <see cref="AllianceList"/> 同步。
        ///
        /// 【为什么必须由 IsAlliance / IsTruce 共用】两者读同一份掩码、共用
        /// <c>allianceBitsCount</c> 这个版本号。若各自维护一套，
        /// 会出现"一方看到条数为 0 却没把版本号归零、另一方随后看到条数恢复成旧值
        /// 于是跳过重建"的错配 —— 条件很窄（期间只调过其中一个），但确实会读到陈旧掩码。
        /// </summary>
        /// <returns>false = 当前一条协议都没有</returns>
        bool EnsureAllianceBits()
        {
            SangoObjectList<Alliance> list = AllianceList;
            // 【空快路径】没有协议：绝大多数势力、绝大多数回合都走这里
            if (list == null || list.Count == 0)
            {
                if (allianceBitsCount != 0)
                {
                    allianceBitsCount = 0;
                    allianceBits = null;
                    truceBits = null;
                }
                return false;
            }

            if (allianceBitsCount != list.Count)
                RebuildAllianceBits();
            return true;
        }

        /// <summary>
        /// 判断是否与另一势力为同盟关系。
        ///
        /// 【复杂度】O(1)：一次空列表判断 + 一次数组下标 + 一次位与。
        /// 原实现是 O(协议数 × 参与方数) 的线性查找，见 <see cref="RebuildAllianceBits"/> 的说明。
        /// </summary>
        /// <param name="other">另一势力</param>
        /// <returns>是否为同盟关系</returns>
        public bool IsAlliance(Force other)
        {
            if (other == null || other.Id < 0)
                return false;
            if (!EnsureAllianceBits())
                return false;

            ulong[] bits = allianceBits;
            if (bits == null)
                return false;
            int word = other.Id >> 6;
            if (word >= bits.Length)
                return false;
            return (bits[word] & (1UL << (other.Id & 63))) != 0;
        }

        // HasActiveTradeAgreement 已删除：原版没有通商命令，AllianceType.Trade 随之移除。

        /// <summary>
        /// 判断是否与另一势力有任何协议
        /// </summary>
        /// <param name="other">另一势力</param>
        /// <returns>是否有任何协议</returns>
        public bool HasActiveAgreement(Force other)
        {
            if (other == null || AllianceList == null)
                return false;

            for (int i = 0; i < AllianceList.Count; ++i)
            {
                Alliance alliance = AllianceList[i];
                if (alliance == null)       // 空槽防御，同 IsAlliance
                    continue;

                if (alliance.IsAlive && alliance.leftCount > 0 && alliance.Contains(other))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 检查与另一势力的联盟关系
        /// </summary>
        /// <param name="other">另一势力</param>
        /// <returns>联盟对象</returns>
        public Alliance CheckAlliance(Force other)
        {
            if (other == null || AllianceList == null)
                return null;

            for (int i = 0; i < AllianceList.Count; ++i)
            {
                Alliance alliance = AllianceList[i];
                if (alliance == null)       // 空槽防御，同 IsAlliance
                    continue;

                if (alliance.Contains(other))
                    return alliance;
            }
            return null;
        }

        /// <summary>
        /// 检查与另一势力的特定类型联盟关系
        /// </summary>
        /// <param name="other">另一势力</param>
        /// <param name="allianceType">联盟类型</param>
        /// <returns>联盟对象</returns>
        public Alliance CheckAlliance(Force other, AllianceType allianceType)
        {
            if (other == null || AllianceList == null)
                return null;

            for (int i = 0; i < AllianceList.Count; ++i)
            {
                Alliance alliance = AllianceList[i];
                if (alliance == null)       // 空槽防御，同 IsAlliance
                    continue;

                // 与 GetAgreement / IsTruce 的位掩码保持同一口径：以 leftCount 为准，
                // 避免 IsAlive 缓存位在"创建后、首个回合开始前"造成 UI 与 AI 判定分裂。
                if (alliance.leftCount > 0 && alliance.Contains(other) && alliance.allianceType == allianceType)
                    return alliance;
            }
            return null;
        }

        /// <summary>
        /// 取与另一势力之间**仍然生效**的盟约（同盟优先于停战）。
        ///
        /// 【为什么需要这一层】原版把同盟与停战分成两张独立协议，
        /// 本项目统一存在 <see cref="AllianceList"/> 里，靠 <see cref="Alliance.leftCount"/> 计时
        /// （每回合 -1，见 <see cref="Alliance.OnTurnStart"/>）。现有三个入口都凑不出
        /// "是哪种盟约 + 还剩几回合"：
        /// <list type="bullet">
        /// <item><see cref="IsAlliance"/> —— 走位掩码，O(1)，但不判到期，只给 bool；</item>
        /// <item><see cref="IsTruce"/> —— 判到期，同样只给 bool；</item>
        /// <item><see cref="CheckAlliance(Force)"/> —— 返回对象，但不判 IsAlive / leftCount，
        /// 到期未摘除的协议也会被返回。</item>
        /// </list>
        /// 外交情报界面要同时显示三者，因此这里补一个"生效中 + 返回对象"的统一取值口。
        ///
        /// 【同盟优先】同一对势力理论上可以同时存在同盟与停战（各自独立创建，互不排斥），
        /// 界面按更强的同盟展示，避免两列各说一套。
        /// </summary>
        /// <param name="other">另一势力</param>
        /// <returns>生效中的盟约对象；没有任何协议时返回 null</returns>
        public Alliance GetActiveAgreement(Force other)
        {
            if (other == null || other == this || AllianceList == null)
                return null;

            Alliance truce = null;
            for (int i = 0; i < AllianceList.Count; ++i)
            {
                Alliance alliance = AllianceList[i];
                if (alliance == null)       // 空槽防御，同 IsAlliance
                    continue;
                // 到期协议由 Alliance.OnTurnStart 主动摘除；这里以 leftCount 为准。
                // 【不要把 IsAlive 作为唯一条件】IsAlive 是 Alliance.OnTurnStart 派生的缓存位，
                // 读档 / 事件创建后尚未走过回合开始时可能暂时为 false，但 leftCount 仍有效；
                // 只看 IsAlive 会让外交界面的"停战"行显示成"无盟约"、剩余回合显示 —。
                if (alliance.leftCount <= 0)
                    continue;
                if (!alliance.Contains(other))
                    continue;

                // 同盟比停战更强，找到即返回；停战先记下，继续找有没有同盟
                if (alliance.allianceType == AllianceType.Alliance)
                    return alliance;
                if (truce == null)
                    truce = alliance;
            }
            return truce;
        }

        /// <summary>
        /// 在双方 AllianceList 中查找指定类型、仍有效的盟约（优先本势力列表，再查对方列表）。
        ///
        /// 正常外交流程会向双方列表同时登记；但读档 / 事件效果 / 旧版本数据里可能出现
        /// 只有一侧有记录的情况。外交情报是只读展示，不能因此把"停战"显示成无盟约。
        /// </summary>
        /// <param name="other">另一势力</param>
        /// <param name="type">盟约类型</param>
        /// <returns>有效盟约；没有返回 null</returns>
        public Alliance GetAgreement(Force other, AllianceType type)
        {
            if (other == null || other == this)
                return null;

            return FindAgreementInList(AllianceList, other, type)
                ?? FindAgreementInList(other.AllianceList, other, type);
        }

        /// <summary>从任一方的列表查找时，都要核实协议中同时包含查询双方。</summary>
        Alliance FindAgreementInList(SangoObjectList<Alliance> list, Force other, AllianceType type)
        {
            if (list == null)
                return null;
            for (int i = 0; i < list.Count; ++i)
            {
                Alliance alliance = list[i];
                if (alliance == null || alliance.allianceType != type || alliance.leftCount <= 0)
                    continue;
                if (alliance.Contains(this) && alliance.Contains(other))
                    return alliance;
            }
            return null;
        }

        /// <summary>
        /// 当前生效的最强盟约：同盟优先于停战。
        /// 外交情报的"盟约 / 剩余回合"两列必须用同一个取值口，否则会出现
        /// 名称显示停战、剩余回合却取了另一条同盟协议的情况。
        /// </summary>
        /// <param name="other">另一势力</param>
        /// <returns>有效盟约；没有返回 null</returns>
        public Alliance GetBestAgreement(Force other)
        {
            Alliance alliance = GetAgreement(other, AllianceType.Alliance);
            if (alliance != null)
                return alliance;
            return GetAgreement(other, AllianceType.Truce);
        }

        /// <summary>
        /// 判断是否与另一势力处于停战期。
        ///
        /// 【复杂度】O(1)：与 <see cref="IsAlliance"/> 共用同一套位掩码（停战位），
        /// 见 <see cref="RebuildAllianceBits"/>。原实现是
        /// <c>CheckAlliance(other, Truce) != null</c>，即 O(协议数 × 参与方数) 的线性查找。
        ///
        /// 【与原实现等价】停战位在重建时过滤了 <c>IsAlive &amp;&amp; leftCount &gt; 0</c>，
        /// 与 <see cref="CheckAlliance(Force, AllianceType)"/> 的判定一致。
        /// </summary>
        /// <param name="other">另一势力</param>
        /// <returns>是否处于停战期</returns>
        public bool IsTruce(Force other)
        {
            if (other == null || other.Id < 0)
                return false;
            if (!EnsureAllianceBits())
                return false;

            ulong[] bits = truceBits;
            if (bits == null)
                return false;
            int word = other.Id >> 6;
            if (word >= bits.Length)
                return false;
            return (bits[word] & (1UL << (other.Id & 63))) != 0;
        }

        //public Corps Add(Corps corps)
        //{
        //    allCorps.Add(Scenario.Cur.Add(corps));
        //    return corps;
        //}
        //public City Add(City city)
        //{
        //    allCities.Add(Scenario.Cur.Add(city));
        //    return city;
        //}
        //public Person Add(Person person)
        //{
        //    allPersons.Add(Scenario.Cur.Add(person));
        //    return person;
        //}
        //public Troop Add(Troop troops)
        //{
        //    allTroops.Add(Scenario.Cur.Add(troops));
        //    return troops;
        //}
        //public Building Add(Building building)
        //{
        //    allBuildings.Add(Scenario.Cur.Add(building));
        //    return building;
        //}
        //public Corps Remove(Corps corps)
        //{
        //    allCorps.Remove(Scenario.Cur.Remove(corps));
        //    return corps;
        //}
        //public City Remove(City city)
        //{
        //    allCities.Remove(Scenario.Cur.Remove(city));
        //    return city;
        //}
        //public Person Remove(Person person)
        //{
        //    allPersons.Remove(Scenario.Cur.Remove(person));
        //    return person;
        //}
        //public Troop Remove(Troop troops)
        //{
        //    allTroops.Remove(Scenario.Cur.Remove(troops));
        //    return troops;
        //}
        //public Building Remove(Building building)
        //{
        //    allBuildings.Remove(Scenario.Cur.Remove(building));
        //    return building;
        //}

        /// <summary>军团编号上限 —— 原版 `Force::MaxDistrictCount = 8`（s11_scen.h:693）</summary>
        public const int MaxCorpsNumber = 8;

        /// <summary>
        /// 是否允许新建军团 —— 严格对齐 Open311 `can_district_new_command`
        ///（s11_sys_person_order_kunshu.cpp:172-238）。
        ///
        /// 原版四道门槛：
        /// <list type="number">
        /// <item>有空余军团编号（1..8）</item>
        /// <item>第 1 军团存在</item>
        /// <item>第 1 军团至少 **2 座城**</item>
        /// <item>第 1 军团里至少 **2 座城有武将**（君主 / 都督 / 太守 / 一般都算）</item>
        /// </list>
        /// <para>
        /// 本项目原先只判 `CityCount > 1`，玩家可以从只有 2 座城的主军团里再拆出 1 座，
        /// 让主军团只剩 0 城，形成无法反击的脏状态。
        /// </para>
        /// </summary>
        /// <returns>允许新建返回 true</returns>
        public bool CanCreateCorps()
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.corpsSet == null || scenario.citySet == null)
                return false;

            // ① 第 1 军团必须存在；同时统计已用编号
            Corps first = null;
            int usedNumbers = 0;
            for (int i = 0; i < scenario.corpsSet.Count; i++)
            {
                Corps c = scenario.corpsSet[i];
                if (c == null || !c.IsAlive || c.BelongForce != this)
                    continue;
                usedNumbers++;
                if (c.number == 1)
                    first = c;
            }
            if (first == null)
                return false;

            // ② 空余编号（原版 1..8）
            if (usedNumbers >= MaxCorpsNumber)
                return false;

            // ③④ 第 1 军团的城数 / 有武将的城数
            int firstCityCount = 0;
            int firstCityWithPerson = 0;
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City c = scenario.citySet[i];
                if (c == null || !c.IsAlive || c.BelongForce != this || c.BelongCorps != first)
                    continue;

                firstCityCount++;
                if (c.allPersons != null && c.allPersons.Count > 0)
                    firstCityWithPerson++;
            }

            return firstCityCount >= 2 && firstCityWithPerson >= 2;
        }

        /// <summary>
        /// 运行势力逻辑
        /// </summary>
        /// <param name="scenario">当前场景</param>
        /// <returns>是否成功执行</returns>
        public override bool Run(Scenario scenario)
        {
            if (ActionOver)
                return true;

            if (!DoBuildingBehaviour(scenario))
                return false;

            // 非玩家才执行AI
            if (!IsPlayer && !DoAI(scenario))
                return false;

            for (int i = 0; i < scenario.corpsSet.Count; ++i)
            {
                Corps corps = scenario.corpsSet[i];
                if (corps != null && corps.IsAlive && corps.BelongForce == this && !corps.ActionOver)
                {
                    CurRunCorps = corps;
                    if (!corps.Run(scenario))
                        return false;
                }
            }

            ActionOver = true;
            return true;
        }

        /// <summary>
        /// 执行AI逻辑
        /// </summary>
        /// <param name="scenario">当前场景</param>
        /// <returns>是否成功执行</returns>
        public override bool DoAI(Scenario scenario)
        {
            using (AIDiagnostics.Measure(AIDiagPhase.ForceAI))
            {
                if (AIFinished)
                    return true;

                if (!AIPrepared)
                {
                    AIPrepare(scenario);
                    GameEvent.OnForceAIStart?.Invoke(this, scenario);
                    AIPrepared = true;
                }

                // 用游标顺序推进命令队列，避免 RemoveAt(0) 的 O(n) 搬移（整队跑完由 O(n²) 降为 O(n)）。
                while (aiCommandIndex < AICommandList.Count)
                {
                    System.Func<Force, Scenario, bool> CurrentCommand = AICommandList[aiCommandIndex];
                    if (!CurrentCommand.Invoke(this, scenario))
                        return false;

                    aiCommandIndex++;
                    if (aiCommandIndex < AICommandList.Count && AIDecisionScheduler.ShouldYield())
                        return false;
                }

                // 整队跑完：清空队列并复位游标，供下一回合 AIPrepare 重新装填
                AICommandList.Clear();
                aiCommandIndex = 0;

                GameEvent.OnForceAIEnd?.Invoke(this, scenario);
                AIFinished = true;
                return true;
            }
        }


        /// <summary>
        /// 执行建筑行为
        /// </summary>
        /// <param name="scenario">当前场景</param>
        /// <returns>是否成功执行</returns>
        public bool DoBuildingBehaviour(Scenario scenario)
        {
            if (buildingBaseList.Count <= 0)
                return true;

            while (buildingBaseList.Count > 0)
            {
                BuildingBase currentBuilding = buildingBaseList.Peek();
                if (!currentBuilding.DoBuildingBehaviour(scenario))
                    return false;

                buildingBaseList.Dequeue();
            }

            return true;
        }

        /// <summary>
        /// AI准备
        /// </summary>
        private void AIPrepare(Scenario scenario)
        {
            // ---------- AI 分层规划（方案 Phase 2 / 2.5 / 3 / 5） ----------
            // 在本势力任何据点 / 部队行动之前，先生成本回合的战役订单、组合技计划、
            // 人才调动建议与资源需求板。它们都只产出"建议"，由后续原有命令消费。
            //
            // 【注意】useWorldSnapshot 只是"热点查询回退全表扫描"的性能开关，
            // 不是规划器的功能开关。规划器各自有 useXxxPlanner 开关，且都能在
            // snapshot == null 时自行构建快照/回退，因此这里必须无条件调用，
            // 否则关掉 useWorldSnapshot 会让四个独立规划器静默失效。
            AIWorldSnapshot snap = null;
            if (AIConfig.Instance.useWorldSnapshot)
            {
                snap = AIWorldSnapshot.EnsureCurrent(scenario);
                if (snap != null)
                    snap.RefreshForce(this);
            }

            if (AIConfig.Instance.useFrontPlanner)
                FrontPlanner.Plan(this, scenario, snap);
            ComboPlanner.Plan(this, scenario, snap);
            // 电脑势力以**势力**为协作个体：可协调全势力部队（含各军团）。
            CooperationPlanner.Plan(this, null, scenario, snap);
            // 态势评估 + 计策选择：只产出目标偏好，赋予协作计划一个可解释的意图。
            using (AIDiagnostics.Measure(AIDiagPhase.Stratagem))
            {
                StratagemSelector.Plan(this, null, scenario, snap);
            }
            LogisticsPlanner.Plan(this, scenario, snap);
            if (!TeamDeployment.Enabled(this)) PersonnelPlanner.Plan(this, scenario, snap);

            // 【据点态势采集】对齐 Open311 normal_force_ai 的第一步 load_force_data
            // （s11_game_ai_force.cpp:145-155）：在势力做任何决策前，先把全势力据点的
            // 状态（前/中/后/战斗）、收支、距国境距离、守将算出来。
            // 后面的军团调度（CorpsAI.AIDistrictCommand）与据点命令队列（CityAI.UpdateOutpostData）
            // 全都依赖这份数据，必须排在最前面。
            if (AIConfig.Instance.useOutpostStateOrder)
                AICommandList.Add(ForceAI.AIPrepareForceData);

            // 【势力级命令】严格按 Open311 force_command 的九步顺序排：
            //   banish → ranks → strategist →（districts）→ personnel →
            //   diplomacy → research_tech → research_ability → learn
            // 见 s11_game_ai_force_cmd.cpp:127-201。
            AICommandList.Add(ForceAI.AIForceBanish);       // ① 流放俘虏
            AICommandList.Add(ForceAI.AIForceRanks);        // ② 封官（每 3 回合错峰）
            AICommandList.Add(ForceAI.AIForceStrategist);   // ③ 军师任命（决定行动力倍率）
            AICommandList.Add(ForceAI.AIForceDistricts);    // ④ 军团重编（开关 useAutoCorpsSplit）
            if (TeamDeployment.Enabled(this)) AICommandList.Add(TeamDeployment.Plan);
            // ⑤ force_personnel：守将召唤不适用（本项目守将不参与行动）；
            //    授宝改造为"按性格 favoriteItemIds 授予"，见 AIForceReward。
            AICommandList.Add(ForceAI.AIForceReward);

            // 外交 AI：已按原版 7 命令重写（同盟 / 送礼 / 停战三项落地，见 ForceAI.AIDiplomacy）。
            // 排在计略 AI 之前：先决定"要不要拉盟友/求和"，再决定是否用流言、二虎竞食。
            AICommandList.Add(ForceAI.AIDiplomacy);         // ⑥ 外交
            // 城市计略AI: 排在被屏蔽的外交界之后, 只处理"流言记仇报复""二虎竞食后的破盟"这类与计略直接相关的决策,
            // 不接管结盟/停战/通商, 因此不会把上面屏蔽掉的整套外交AI顺带放出来
            AICommandList.Add(CityStrategyAI.AICityStrategy);
            AICommandList.Add(ForceAI.AICaptives);
            AICommandList.Add(ForceAI.AITechniques);        // ⑦ 技巧研究
            AICommandList.Add(ForceAI.AIForceResearchAbility); // ⑧ 能力研究
            AICommandList.Add(ForceAI.AIForceLearn);           // ⑨ 能力培育（基础能力 / 兵种适性）

            // 【已移除】人才部署（DeploymentShadow / Solver / Executor）与资源调度（ResourceDispatcher）
            // 两套自建系统按"严格对齐原版"的要求删除。它们的职责回到原版对应命令：
            //   · 人才调动 → 据点级 移动命令 / 召唤命令（见 CityAIOutpostCommand.cs）
            //                + 军团级 district_move（见 CorpsAIDistrict.cs）
            //   · 物资运输 → 据点级 运输命令 / 支援命令（见 CityAIOutpostCommand.cs）

            GameEvent.OnForceAIPrepare?.Invoke(this, scenario);
        }

        /// <summary>
        /// 势力回合开始时的回调方法
        /// </summary>
        /// <param name="scenario">当前场景</param>
        /// <returns>是否成功执行</returns>
        public override bool OnForceTurnStart(Scenario scenario)
        {
            // 【外交计时器】每回合递减（对齐 Open311 的 s11_game_week.cpp:287-319）。
            //
            // 这三个字段都是"剩余回合数"，**只写不减会永久生效**：
            //   · diplomacyBanTimer 不归零 → AIDiplomacy 第一行就 return，该势力永远不再外交；
            //   · requestTimer 不归零 → 永远无法再次请求援军。
            // 早期实现只写了递增 / 赋值，没有递减点，等于给自己埋了个静默死锁。
            if (diplomacyBanTimer > 0)
                diplomacyBanTimer--;

            // 据点留守负责人：每回合重算一次（原版 GameAI::set_guard）。
            // 放在最前面 —— 之后的抽人（出征 / 援军求援）都会避开 guard。
            ForceAI.SetGuards(this, scenario);

            if (requestTimer > 0)
            {
                requestTimer--;
                if (requestTimer <= 0)
                {
                    // 请求到期：清掉对象，并**撤回为此派出的援军部队**
                    // （原版 s11_game_week.cpp:292-311：把 request_force_id 指向本势力
                    //  的所有部队清空、命令改回 Retreat）。
                    Scenario currentScenario = Scenario.Cur;
                    if (currentScenario != null && currentScenario.troopsSet != null)
                    {
                        for (int i = 0; i < currentScenario.troopsSet.Count; i++)
                        {
                            Troop army = currentScenario.troopsSet[i];
                            if (army == null || !army.IsAlive) continue;
                            if (army.requestForceId != Id) continue;

                            army.requestForceId = -1;
                            army.SetMission(MissionType.TroopMovetoCity,
                                army.BelongCity != null ? army.BelongCity.Id : -1);
                        }
                    }

                    requestForceId = -1;
                    Sango.Log.Info($"*[外交]{Name} 的援军请求已到期，援军撤回");
                }
            }

            // 控制权移交在这里生效（本方法下面就是 AI 状态的整体复位，是唯一的干净边界）。
            // 放在最前面：后面的建筑 / 人物 / 军团回合结算与 GameEvent.OnForceTurnStart 都要看到新归属。
            // pending 为 -1（绝大多数回合）时这里什么都不做，不影响任何原有行为。
            if (pendingPlayerControl >= 0)
            {
                bool playerControlled = pendingPlayerControl == 1;
                pendingPlayerControl = -1;
                if (IsPlayer != playerControlled)
                {
                    IsPlayer = playerControlled;
                    Sango.Log.Info($"控制权按时机生效:{Name} → {(playerControlled ? "玩家" : "AI")}，第 {scenario.Info.turnCount} 回合");
                }
            }

            // 【难度补强：AI 每回合资源加成】必须放在 pendingPlayerControl 之后 ——
            // 控制权可能就在上面那一行刚翻过来，这里看到 IsPlayer 才是本回合的真实归属。
            //
            // 【只给"完全由 AI 控制"的势力，玩家侧一律不加】
            //   · IsPlayer == true：整个玩家势力（含其下的每一支委任军团）都不加 ——
            //     加成按城发放，而城只按 BelongForce 归属，所以势力级判定就等于
            //     "玩家 + 玩家委任军团全部排除"；
            //   · CurRunForce 兜底：把势力"委托给 AI"时 IsPlayer 会被 pendingPlayerControl
            //     翻成 false，但那些城仍然是玩家在经营的，不该拿 AI 的难度补贴。
            if (!IsPlayer)
                ApplyDifficultyResourceBonus(scenario);

            buildingBaseList.Clear();
            // 复位 AI 命令队列：上一回合若被中断（未跑完整队）会残留条目，这里统一清空并复位游标，
            // 保证本回合 AIPrepare 从空队列重新装填。
            AICommandList.Clear();
            aiCommandIndex = 0;
            AIFinished = false;
            AIPrepared = false;
            FightPower = 0;
            PersonCount = 0;

            // 清理已阵亡的威胁部队记录
            CleanupThreatTroops();

            // 【能力研究推进】研究是"势力级计时器"，与势力是否由 AI 控制无关。
            // 原版推进由君主命令的 order timer 驱动（s11_sys_person_order_kunshu.cpp:1417-1455
            // on_research_ability_timer_finished），玩家势力与 AI 势力走同一条路径；
            // 而 force_research_ability（s11_game_ai_force_cmd.cpp:754-817）只负责"发起研究"。
            // 早期实现把推进写在 AI 命令里，导致**玩家势力的研究永远不完成**
            // （researchingAbilityId 一直挂着 → 能力进不了 learnedAbilityIds → 谁也学不了）。
            // 这里下沉到势力回合开始，每势力每回合推进一次。
            AbilityStudySystem.AdvanceResearch(this, scenario);

            Sango.Log.Info($"==={Name} 回合===");


            for (int i = 0; i < scenario.buildingSet.Count; ++i)
            {
                var c = scenario.buildingSet[i];
                if (c != null && c.IsAlive && c.BelongForce == this)
                {
                    c.OnForceTurnStart(scenario);
                    buildingBaseList.Enqueue(c);
                }
            }

            for (int i = 0; i < scenario.personSet.Count; ++i)
            {
                var c = scenario.personSet[i];
                if (c != null && c.IsAlive && c.BelongForce == this)
                {
                    PersonCount++;
                    c.OnForceTurnStart(scenario);
                }
            }

            // 检查军师情况，必要时清除失效军师或重新设置更合适的军师
            // 必须放在人物遍历之后，PersonCount 已更新，且军师失效状态（阵亡/被俘/叛离）已在本回合结算完毕
            CheckCounsellor(scenario);

            for (int i = 0; i < scenario.corpsSet.Count; ++i)
            {
                var c = scenario.corpsSet[i];
                if (c != null && c.IsAlive && c.BelongForce == this)
                {
                    c.OnForceTurnStart(scenario);
                }
            }

            for (int i = 0; i < scenario.troopsSet.Count; ++i)
            {
                var c = scenario.troopsSet[i];
                if (c != null && c.IsAlive && c.BelongForce == this)
                {
                    c.OnForceTurnStart(scenario);
                }
            }

            UpdateTurnInfo(scenario);

            // 检查敌方新建部队是否有占领我方城池的任务。
            // 迷雾开启时不在这里靠“细作概率”提前全知提醒，改由 FogSystem 在敌军第一次进入视野时派发事件。
            bool fogActive = FogSystem.Instance != null && FogSystem.Instance.IsActive;
            if (IsPlayer && !fogActive)
            {
                List<City> checkedCity = null;
                foreach (Troop troop in scenario.troopsSet)
                {
                    if (troop == null || !troop.IsAlive || troop.BelongForce == this || !troop.IsNewTroop
                        || troop.missionType != (int)MissionType.TroopOccupyCity)
                        continue;

                    // 检查任务目标是否为我方城池
                    City targetCity = scenario.GetObject<City>(troop.missionTarget);
                    if (targetCity == null || targetCity.BelongForce != this)
                        continue;

                    // 根据军师智力计算发现概率
                    int baseProbability = scenario.Variables.discoverEnemyTroopBaseProbability;
                    int intelligenceFactor = mCounsellor != null
                        ? mCounsellor.Intelligence * scenario.Variables.discoverEnemyTroopIntelligenceFactor
                        : 0;
                    if (!GameRandom.Chance(baseProbability + intelligenceFactor, 10000))
                        continue;

                    // 每座敌军出发城每回合只提醒一次，保持原版节流口径。
                    City troopCity = troop.BelongCity;
                    if (troopCity == null)
                        continue;
                    if (checkedCity == null)
                        checkedCity = new List<City>();
                    else if (checkedCity.Contains(troopCity))
                        continue;
                    checkedCity.Add(troopCity);

                    NotifyDiscoverEnemyTroop(troop, targetCity, troop.cell);
                }

                if (checkedCity != null)
                    AddDiscoverEnemyReturnCamera();
            }

            // 【已删除】PrepareCityPersonHole（旧的"缺几人"标量模型）、
            // DeploymentSolver（岗位编制求解）与 DeploymentState.BeginForceTurn（部署回合号）
            // 均随人才部署系统移除。人员调动的判定回到原版据点级命令。

            return base.OnForceTurnStart(scenario);
        }

        /// <summary>
        /// 迷雾模式下敌军第一次进入玩家视野：目标是我方城池时按原军师提醒格式播报。
        /// 玩家已经亲眼看到敌军，因此这里不再走细作概率。
        /// </summary>
        void OnEnemyTroopFirstVisible(Troop troop, Cell visibleCell)
        {
            if (!IsPlayer || troop == null || !troop.IsAlive || troop.BelongForce == this)
                return;
            // 迷雾模式不再要求 IsNewTroop：首次看见时敌军可能已经出生若干回合。
            if (troop.missionType != (int)MissionType.TroopOccupyCity)
                return;

            Scenario scenario = Scenario.Cur;
            City targetCity = scenario != null ? scenario.GetObject<City>(troop.missionTarget) : null;
            if (targetCity == null || targetCity.BelongForce != this)
                return;

            NotifyDiscoverEnemyTroop(troop, targetCity, visibleCell);
            AddDiscoverEnemyReturnCamera();
        }

        /// <summary>军师提醒的统一演出与事件派发（迷雾开 / 关共用）。</summary>
        void NotifyDiscoverEnemyTroop(Troop troop, City targetCity, Cell visibleCell)
        {
            if (troop == null || targetCity == null || visibleCell == null)
                return;

            // 镜头对准事件携带的当前格：敌军刚换格时 troop.cell 仍是旧坐标。
            CameraMoveEvent cameraMoveEvent = RenderEvent.Instance.Create<CameraMoveEvent>();
            cameraMoveEvent.Init(visibleCell.Position, 0.5f,
                GameDialog.DialogStyle.ClickPersonSay, $"{ColorName}大人，\n我军细作传来消息,有敌军正在往我方{targetCity.ColorName}靠近!!。", mCounsellor, null, null).donotReturn = true;
            RenderEvent.Instance.Add(cameraMoveEvent);

            // 触发发现敌方部队事件，消息栏与剧本事件照旧收到。
            GameEvent.OnDiscoverEnemyTroop?.Invoke(this, targetCity, troop, mCounsellor);
        }

        /// <summary>提醒演出结束后把镜头归位。</summary>
        void AddDiscoverEnemyReturnCamera()
        {
            CameraMoveEvent cameraMoveEvent = RenderEvent.Instance.Create<CameraMoveEvent>();
            cameraMoveEvent.Init(MapRender.Instance.GetCameraPos(), 0.5f);
            RenderEvent.Instance.Add(cameraMoveEvent);
        }

        /// <summary>
        /// 按 <see cref="ScenarioVariables"/> 的「AI 每回合加成」给本势力补资源。
        ///
        /// 【为什么需要这个方法】aiTurnAddGold / aiTurnAddFood / aiTurnAddTroops / aiTurnAddArms
        /// 这四个字段在剧本参数界面里可调（UIScenarioVariables 的「AI每回合加成」分区），
        /// 难度选「困难 / 超级」时 ApplyAIDifficultyBonus 还会自动预置一组值，
        /// 但 <see cref="ScenarioVariables.GetAIAddValues"/> 此前**全项目没有任何调用者** ——
        /// 参数只存不用，玩家反馈的「高难度 AI 不加资源」就是这一条。
        ///
        /// 【原版】Open311 没有对应实现，这是本项目为难度平衡自建的补强项，
        /// 按规则第 5 条自主设计：
        ///   · 金 / 粮：按城补，受 <see cref="City.GoldLimit"/> / <see cref="City.FoodLimit"/> 钳制；
        ///   · 兵：按城补，受 <see cref="City.TroopsLimit"/> 钳制；
        ///   · 兵装：按 枪 / 戟 / 弩 / 马 四种均分，
        ///     不给兵器与船 —— 那两项在本项目里由据点生产命令产出
        ///     （见 City.CreateMachine / 船只生产），直接白送会破坏攻城节奏。
        /// 每座**都市**都补（而不是只补首都）：AI 城一多时总量才跟得上难度曲线，
        /// 也不会出现「首都被围 → 加成归零」的悬崖。
        ///
        /// 【港关不补】港口 / 关隘的容量与产出模型和都市不同：
        /// GoldLimit / FoodLimit / TroopsLimit 都极小，补进去几乎立刻贴顶 = 白送；
        /// 兵装直接塞进 itemStore 也会绕过"港关本就不产兵装"的设定。
        /// 港关的补给按 ResourceDispatcher 从归属都市调运，不走这份难度补贴。
        ///
        /// 调用点固定在 <see cref="OnForceTurnStart"/> 的 pendingPlayerControl 之后，
        /// 保证读的是本回合真实归属，玩家接管的势力当回合就不再吃这份加成。
        /// </summary>
        /// <param name="scenario">当前剧本</param>
        void ApplyDifficultyResourceBonus(Scenario scenario)
        {
            if (scenario == null || scenario.Variables == null)
                return;

            // 【双保险：玩家侧一律不加】
            // 本方法是"AI 难度补贴"，玩家势力（含其下所有委任军团）与当前操盘势力
            // 都不该拿。调用点已经判过一次，这里再挡一次，避免以后新增调用点漏判。
            if (IsPlayer)
                return;

            scenario.Variables.GetAIAddValues(out int addGold, out int addFood,
                out int addTroops, out int addArms);
            if (addGold <= 0 && addFood <= 0 && addTroops <= 0 && addArms <= 0)
                return;

            int armsEach = addArms / 4;

            for (int i = 0; i < scenario.citySet.Count; ++i)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive || city.BelongForce != this)
                    continue;

                // 【港关不补】只给都市发难度补贴。
                // 港关的金 / 粮 / 兵上限都极小，一补就贴顶（等于白加，
                // 还会让 AI 误判"这个港兵力充足"），兵装更是港关本就不产的东西。
                // 港关的资源需求由 ResourceDispatcher 从归属都市调运解决。
                if (!city.IsCity())
                    continue;

                // 按"实际到账"取增量：金 / 粮 / 兵都会被 City.*Limit 截断，
                // 直接拿配置值飘字会在贴顶时虚报（高难度 AI 城多时经常贴顶）。
                int gainGold = 0, gainFood = 0, gainTroops = 0;

                if (addGold > 0)
                {
                    int before = city.gold;
                    city.gold = System.Math.Min(before + addGold, city.GoldLimit);
                    gainGold = city.gold - before;
                }

                if (addFood > 0)
                {
                    int before = city.food;
                    city.food = System.Math.Min(before + addFood, city.FoodLimit);
                    gainFood = city.food - before;
                }

                if (addTroops > 0)
                {
                    int before = city.troops;
                    city.troops = System.Math.Min(before + addTroops, city.TroopsLimit);
                    gainTroops = city.troops - before;
                }

                bool gainArms = armsEach > 0 && city.itemStore != null;
                if (gainArms)
                {
                    city.itemStore.Add((int)ItemStoreKindType.Spear, armsEach);
                    city.itemStore.Add((int)ItemStoreKindType.Halberd, armsEach);
                    city.itemStore.Add((int)ItemStoreKindType.Crossbow, armsEach);
                    city.itemStore.Add((int)ItemStoreKindType.Horse, armsEach);
                }

                // 【资源获取展示】城头飘字，与 CityFoodHarvestEveryMonth / CityDesertion 等
                // 完全同一套 Render.ShowInfo 通道（InfoType 见 GameDefine.InfoType）。
                if (gainGold <= 0 && gainFood <= 0 && gainTroops <= 0 && !gainArms)
                    continue;

                city.Render?.UpdateRender();

                if (gainGold > 0)
                    city.Render?.ShowInfo(gainGold, (int)InfoType.Gold);
                if (gainFood > 0)
                    city.Render?.ShowInfo(gainFood, (int)InfoType.Food);
                if (gainTroops > 0)
                    city.Render?.ShowInfo(gainTroops, (int)InfoType.Troop);

                // 兵装枪 / 戟 / 弩 / 马各加 armsEach，四种图标各飘一次。
                // 注意 InfoType.Sword 承担"戟"的图标（枚举名为 Sword，与 ItemStoreKindType.Halberd 对应）。
                if (gainArms)
                {
                    city.Render?.ShowInfo(armsEach, (int)InfoType.Spear);
                    city.Render?.ShowInfo(armsEach, (int)InfoType.Sword);
                    city.Render?.ShowInfo(armsEach, (int)InfoType.CrossBow);
                    city.Render?.ShowInfo(armsEach, (int)InfoType.Horse);
                }
            }
        }

        public void UpdateCityCount(Scenario scenario)
        {
            CityCount = 0;
            CityBaseCount = 0;
            CityList.Clear();
            // 【性能】原 ForEach(lambda) 捕获 this，每次调用分配闭包 + 委托；
            // 这里改按下标遍历底层数组（同 ForEach 的 1..Length 正序，且跳过 null）。
            City[] cityArray = scenario.citySet.objects;
            for (int i = 1; i < cityArray.Length; i++)
            {
                City x = cityArray[i];
                if (x == null)
                    continue;
                if (x.BelongForce == this)
                {
                    CityBaseCount++;
                    if (x.IsCity())
                    {
                        CityCount++;
                        CityList.Add(x);
                    }
                }
            }

            // 记录历史峰值：产出累计上限按峰值城数计算（掉城不回收额度）
            if (CityCount > peakCityCount)
                peakCityCount = CityCount;
        }

        // ==================== 国库（宝物 / 装备） ====================
        //
        // 只有珍品（kind = Treasure / Equipment）进出本表；兵装 / 器械 / 船一律走 City.itemStore。
        // 授予 / 没收 / 搜索产出的唯一收口点就是下面这几个方法，不要在别处直接动 Treasury.Items。

        /// <summary>
        /// 国库容量上限（宝物与装备合计件数）：基础容量 + 城数 × 每城增量。
        /// 参数取自剧本设置（<see cref="ScenarioVariables.treasuryLimitBase"/> /
        /// <see cref="ScenarioVariables.treasuryLimitPerCity"/>）。
        ///
        /// **返回值 0 表示不设上限**：两个配置项同时配置为 0 时走这条分支
        /// （策划案 4.2「国库暂不设上限」的默认口径）。
        /// </summary>
        public int TreasuryLimit
        {
            get
            {
                Scenario scenario = Scenario.Cur;
                int baseLimit = scenario != null ? scenario.Variables.treasuryLimitBase : 0;
                int perCity = scenario != null ? scenario.Variables.treasuryLimitPerCity : 0;

                // 两项都为 0：显式关闭容量限制（不是"容量为 0"，见上方注释）
                if (baseLimit <= 0 && perCity <= 0)
                    return 0;

                int limit = baseLimit + CityList.Count * perCity;
                return limit > 0 ? limit : 0;
            }
        }

        /// <summary>
        /// 国库是否还能再放入指定数量的珍品
        /// </summary>
        /// <param name="number">待放入数量</param>
        /// <returns>能放下返回 true（不设上限时恒为 true）</returns>
        public bool CanAddTreasury(int number = 1)
        {
            if (Treasury == null)
                return false;

            int limit = TreasuryLimit;
            // 0 = 不设上限（策划案 4.2），此时容量不构成拦截条件
            if (limit <= 0)
                return true;

            return Treasury.TotalNumber + number <= limit;
        }

        /// <summary>
        /// 向国库放入珍品（宝物 / 装备）
        /// </summary>
        /// <param name="item">道具类型，须为珍品</param>
        /// <param name="number">数量，默认 1</param>
        /// <returns>放入后的库存数量；道具非法或国库已满时返回 -1</returns>
        public int AddTreasury(ItemType item, int number = 1)
        {
            if (item == null || !item.IsRareItem() || number <= 0)
            {
                Sango.Log.Warning($"[国库]{Name}放入道具失败：道具非法或数量为0。");
                return -1;
            }

            if (!CanAddTreasury(number))
            {
                Sango.Log.Warning($"[国库]{Name}的国库已满（{Treasury.TotalNumber}/{TreasuryLimit}），无法放入{item.Name}。");
                return -1;
            }

            return Treasury.Add(item, number);
        }

        /// <summary>
        /// 从国库取出珍品
        /// </summary>
        /// <param name="item">道具类型</param>
        /// <param name="number">数量，默认 1</param>
        /// <returns>取出后的剩余数量</returns>
        public int RemoveTreasury(ItemType item, int number = 1)
        {
            if (item == null || Treasury == null)
                return 0;

            return Treasury.Remove(item, number);
        }

        /// <summary>
        /// 国库中某件珍品的数量
        /// </summary>
        /// <param name="item">道具类型</param>
        /// <returns>数量，无该道具返回 0</returns>
        public int GetTreasuryCount(ItemType item)
        {
            if (item == null || Treasury == null)
                return 0;

            return Treasury.GetNumber(item);
        }

        /// <summary>
        /// 国库中是否有该珍品
        /// </summary>
        /// <param name="item">道具类型</param>
        /// <returns>持有返回 true</returns>
        public bool HasTreasury(ItemType item)
        {
            return GetTreasuryCount(item) > 0;
        }

        /// <summary>
        /// 收集国库中的珍品列表（按 Id 升序，保证 UI 显示顺序稳定）
        /// </summary>
        /// <param name="result">结果列表（会先清空）</param>
        /// <param name="rareOnly">true = 只收宝物 / 装备（国库正常只会存这两类）</param>
        public void GetTreasuryItems(List<ItemType> result, bool rareOnly = true)
        {
            if (result == null)
                return;

            result.Clear();

            Scenario scenario = Scenario.Cur;
            if (Treasury == null || scenario == null || scenario.CommonData == null)
                return;

            foreach (KeyValuePair<int, int> kv in Treasury.Items)
            {
                if (kv.Value <= 0)
                    continue;

                ItemType item = scenario.CommonData.ItemTypes.Get(kv.Key);
                if (item == null)
                    continue;

                if (rareOnly && !item.IsRareItem())
                    continue;

                result.Add(item);
            }

            result.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        void UpdateTurnInfo(Scenario scenario, bool doTurnStart = true)
        {
            CityCount = 0;
            CityBaseCount = 0;

            prepareTechniqueList(scenario);
            UpdateValidCreatedItemTypes();
            UpdateCanBuildBuildingTypes();

            // 圈层计算的 BFS 队列（从所有"边境城"向外扩散，见下方）
            Queue<City> ringQueue = new Queue<City>();
            NeighborForceList.Clear();
            NeighborCityList.Clear();
            for (int i = 0; i < scenario.citySet.Count; ++i)
            {
                var c = scenario.citySet[i];
                if (c != null && c.IsAlive && c.BelongForce == this)
                {
                    if (doTurnStart)
                        c.OnForceTurnStart(scenario);
                    FightPower += c.FightPower;
                    buildingBaseList.Enqueue(c);
                    CityBaseCount++;

                    if (c.IsCity())
                    {
                        CityCount++;
                        CityList.Add(c);

                        // 计算相邻势力 / 邻城（外交等模块读这两个列表，保持"只对都市收集"的原语义）
                        foreach (City neighbor in c.NeighborList)
                        {
                            if (!neighbor.IsSameForce(c))
                            {
                                if (neighbor.BelongForce != null)
                                {
                                    if (!NeighborForceList.Contains(neighbor.BelongForce))
                                        NeighborForceList.Add(neighbor.BelongForce);
                                }

                                if (!NeighborCityList.Contains(neighbor))
                                    NeighborCityList.Add(neighbor);
                            }
                        }
                    }

                    // ---------- 圈层初始化 ----------
                    // 【明确范围】只有都市参与圈层计算；港关/关卡的 borderLine 由
                    // City.ResolveRing 按其归属都市推导（这里不给它们写值）。
                    if (c.IsCity())
                    {
                        c.borderLine = -1;
                        for (int n = 0; n < c.NeighborList.Count; n++)
                        {
                            City neighbor = c.NeighborList[n];
                            if (neighbor != null && !neighbor.IsSameForce(c))
                            {
                                c.borderLine = 0;              // 与不同势力接壤 = 边境
                                ringQueue.Enqueue(c);
                                break;
                            }
                        }
                    }
                }
            }

            // ---------- 圈层扩散（多源 BFS） ----------
            // 规则"离边境几跳" = 到最近边境城的跳数，因此等价于从所有边境城做多源 BFS：
            //   · 一趟 O(n)，结果与城市在 citySet 里的**顺序无关**
            //     （原来反复扫全表直到收敛：最坏要扫"圈层深度"遍，且一轮无进展时既不推进也不停）；
            //   · 不会给孤立城写假圈层（旧实现 `minBorder` 初值 99 也会落进 `>= 0` 分支，写出 100）。
            // 永远到不了边境的城保持 -1（无边境的孤立势力）。
            while (ringQueue.Count > 0)
            {
                City cur = ringQueue.Dequeue();
                int nextRing = cur.borderLine + 1;

                for (int n = 0; n < cur.NeighborList.Count; n++)
                {
                    City neighbor = cur.NeighborList[n];
                    if (neighbor == null || !neighbor.IsAlive) continue;
                    if (neighbor.BelongForce != this) continue;    // 只扩散自己势力
                    if (!neighbor.IsCity()) continue;              // 港关不参与圈层（见上方初始化说明）
                    if (neighbor.borderLine >= 0) continue;        // 已定

                    neighbor.borderLine = nextRing;
                    ringQueue.Enqueue(neighbor);
                }
            }


        }


        /// <summary>
        /// 势力回合结束时的回调方法
        /// </summary>
        /// <param name="scenario">当前场景</param>
        /// <returns>是否成功执行</returns>
        public override bool OnForceTurnEnd(Scenario scenario)
        {
            for (int i = 0; i < scenario.personSet.Count; ++i)
            {
                var c = scenario.personSet[i];
                if (c != null && c.IsAlive && c.BelongForce == this)
                {
                    c.OnForceTurnEnd(scenario);
                }
            }

            for (int i = 0; i < scenario.corpsSet.Count; ++i)
            {
                var c = scenario.corpsSet[i];
                if (c != null && c.IsAlive && c.BelongForce == this)
                {
                    c.OnForceTurnEnd(scenario);
                }
            }

            for (int i = 0; i < scenario.citySet.Count; ++i)
            {
                var c = scenario.citySet[i];
                if (c != null && c.IsAlive && c.BelongForce == this)
                {
                    c.OnForceTurnEnd(scenario);
                }
            }

            for (int i = 0; i < scenario.buildingSet.Count; ++i)
            {
                var c = scenario.buildingSet[i];
                if (c != null && c.IsAlive && c.BelongForce == this)
                {
                    c.OnForceTurnEnd(scenario);
                }
            }

            for (int i = 0; i < scenario.troopsSet.Count; ++i)
            {
                var c = scenario.troopsSet[i];
                if (c != null && c.IsAlive && c.BelongForce == this)
                {
                    c.OnForceTurnEnd(scenario);
                }
            }

            return base.OnForceTurnEnd(scenario);
        }

        /// <summary>
        /// 月份开始时的回调方法
        /// </summary>
        /// <param name="scenario">当前场景</param>
        /// <returns>是否成功执行</returns>
        public override bool OnMonthStart(Scenario scenario)
        {
            // 原版：俘虏每月都可能掉忠（在仕武将只有换季才结算，见 OnSeasonStart）
            ForceCaptiveLoyaltyChange();
            return base.OnMonthStart(scenario);
        }

        /// <summary>
        /// 季节开始时的回调方法
        /// </summary>
        /// <param name="scenario">当前场景</param>
        /// <returns>是否成功执行</returns>
        public override bool OnSeasonStart(Scenario scenario)
        {
            if (RollLoyaltyChangeSettlement())
            {
                ForcePersonLoyaltyChange();
            }

            return base.OnSeasonStart(scenario);
        }


        static int[] loyaltyWeight = new int[5] { 2, 3, 2, 1, 1 };

        /// <summary>
        /// 势力武将换季掉忠计算。
        ///
        /// 顺序：
        ///   1) 原版"必不掉忠"资格判定（君主 / 亲爱 / 夫妻 / 义兄弟 / 亲子 / 相性与义理野心 / 城内有仁政），
        ///      见 PersonLoyaltyRules.CanLoseLoyalty —— 不通过就直接跳过；
        ///   2) 通过者每人各掷一次掉忠值（原来只掷一次、全势力共用）；
        ///   3) 扣忠之前再发 GameEvent.OnForcePersonLoyaltyChange 征询监听者：
        ///      把 shouldLoseLoyalty 置 false 即可否决该武将本次扣忠
        ///     （例如"阻止本城武将掉忠"的 Action，见 CityPreventPersonLoyaltyLoss）。
        /// </summary>
        public void ForcePersonLoyaltyChange()
        {
            // TODO: 武将换季掉忠（掉忠量本身仍是占位公式）
            ForEachPerson(person =>
            {
                // 原版免掉忠条件：命中则本季不进入掉忠结算。
                // 「仁政」走城市标记位（City.hasRenZheng），O(1)，不再遍历武将列表。
                if (!PersonLoyaltyRules.CanLoseLoyalty(this, person)) return;

                // 每人各掷一次：本次该掉多少
                int v = GameRandom.RandomWeightIndex(loyaltyWeight, 9);

                // 【符节台】**只对俘虏生效**：关押的城建有符节台时，掉忠量 +2。
                // 原版 s11_game_month.cpp:1491-1494 的 `n += 2` 落在 loyalty_change 的
                // "俘虏 / 不满武将"分支里，实际作用对象就是被关押者；普通在职武将不吃这个加成。
                if (person.IsPrisoner
                    && person.BelongCity != null
                    && CityFacilityRequirement.HasGovFacility(person.BelongCity, InteriorFacilityKind.TallyOffice))
                {
                    v += 2;
                }

                // 先问监听者能否否决本次扣忠（默认 true = 照扣）
                Tools.OverrideData<bool> shouldLoseLoyalty = Tools.OverrideData<bool>.Create(true);
                GameEvent.OnForcePersonLoyaltyChange?.Invoke(this, person, shouldLoseLoyalty);
                if (!shouldLoseLoyalty.Value) return;

                // 走 AddLoyalty 而不是裸 `-=`：0 忠诚的人被连续扣忠会变成负数，
                // 而显示层只兜上限不兜下限，脏数据会静默留存（见 Person.AddLoyalty 注释）。
                // v == 0 是原版分布里的正常结果（rand_int(3)+rand_int(3) 可能掷出 0），
                // 此时不扣也不打日志 —— 旧实现会打印"忠诚度下降: 0"，
                // 一个季度几百条这种日志容易被误读成"所有人每月都在掉忠"。
                if (v <= 0) return;

                int newLoyalty = person.AddLoyalty(-v);
                Sango.Log.Info($"势力：{Name}, 武将：{person.Name}, 忠诚度下降: {v}, 现有忠诚度:{newLoyalty}");
            });
        }

        /// <summary>
        /// 本势力是否要结算一次掉忠。
        /// 原版：掌握人心科技有 2/3 概率让武将不进入掉忠计算 —— 数据里给该科技挂一个
        /// value=33 的 ForcePersonLoyaltyChange（它把基础值 100 压成 33），事件一来即生效；
        /// 没有该科技时基础值仍是 100，等于必定结算。
        /// </summary>
        private bool RollLoyaltyChangeSettlement()
        {
            Tools.OverrideData<int> overrideData = Tools.OverrideData<int>.Create(100);
            GameEvent.OnForcePersonLoyaltyChangeProbability?.Invoke(this, overrideData);
            return GameRandom.Chance(overrideData.ValueAndRecycle);
        }

        /// <summary>
        /// 本势力被俘武将的月度掉忠（原版：俘虏每月都可能掉忠）。
        ///
        /// 与换季结算（ForcePersonLoyaltyChange）的区别：
        ///   · 频率：每月（换季是每 3 个月）；
        ///   · 免掉忠条件只有三条（亲爱君主 / 夫妻或义兄弟 / 子女或父母），不受「仁政」与
        ///     "相性差 ≤ 25"保护，见 PersonLoyaltyRules.CanCaptiveLoseLoyalty；
        ///   · 与原君主相性差 ≥ 25 会额外多掉，义理低掉得更快、义理高掉得慢；
        ///   · 掌握人心科技：每人各掷一次，本人有 2/3 概率跳过。
        ///
        /// 比较对象是被俘势力的君主（原君主）—— 俘虏的本势力归属与 Force.BeCaptiveList
        /// 都保留在原势力上，因此这里遍历 BeCaptiveList。
        /// </summary>
        public void ForceCaptiveLoyaltyChange()
        {
            if (BeCaptiveList == null || BeCaptiveList.Count == 0) return;

            Person governor = mGovernor;
            for (int i = BeCaptiveList.Count - 1; i >= 0; --i)
            {
                Person person = BeCaptiveList[i];
                if (person == null || !person.IsAlive || !person.IsPrisoner) continue;
                if (!PersonLoyaltyRules.CanCaptiveLoseLoyalty(person, governor)) continue;
                if (!RollLoyaltyChangeSettlement()) continue;      // 掌握人心：每人各掷一次

                int v = PersonLoyaltyRules.CalcCaptiveLoyaltyLoss(person, governor);
                person.loyalty = System.Math.Max(0, person.loyalty - v);
                Sango.Log.Info($"势力：{Name}, 俘虏：{person.Name}, 忠诚度下降: {v}, 现有忠诚度:{person.loyalty}");
            }
        }

        /// <summary>
        /// 对所有城寨执行操作
        /// </summary>
        /// <param name="action">要执行的操作</param>
        public void ForEachCityBase(System.Action<City> action)
        {
            Scenario scenario = Scenario.Cur;
            for (int i = 0; i < scenario.citySet.Count; ++i)
            {
                var c = scenario.citySet[i];
                if (c != null && c.IsAlive && c.BelongForce == this)
                {
                    action(c);
                }
            }
        }

        /// <summary>
        /// 对所有城市执行操作
        /// </summary>
        /// <param name="action">要执行的操作</param>
        public void ForEachCity(System.Action<City> action)
        {
            Scenario scenario = Scenario.Cur;
            for (int i = 0; i < scenario.citySet.Count; ++i)
            {
                var c = scenario.citySet[i];
                if (c != null && c.IsAlive && c.BelongForce == this && c.IsCity())
                {
                    action(c);
                }
            }
        }

        /// <summary>
        /// 对所有关卡执行操作
        /// </summary>
        /// <param name="action">要执行的操作</param>
        public void ForEachGate(System.Action<City> action)
        {
            Scenario scenario = Scenario.Cur;
            for (int i = 0; i < scenario.citySet.Count; ++i)
            {
                var c = scenario.citySet[i];
                if (c != null && c.IsAlive && c.BelongForce == this && c.IsGate())
                {
                    action(c);
                }
            }
        }

        /// <summary>
        /// 对所有港口执行操作
        /// </summary>
        /// <param name="action">要执行的操作</param>
        public void ForEachPort(System.Action<City> action)
        {
            Scenario scenario = Scenario.Cur;
            for (int i = 0; i < scenario.citySet.Count; ++i)
            {
                var c = scenario.citySet[i];
                if (c != null && c.IsAlive && c.BelongForce == this && c.IsPort())
                {
                    action(c);
                }
            }
        }

        /// <summary>
        /// 对所有武将执行操作
        /// </summary>
        /// <param name="action">要执行的操作</param>
        public void ForEachPerson(System.Action<Person> action)
        {
            Scenario scenario = Scenario.Cur;
            for (int i = 0; i < scenario.personSet.Count; ++i)
            {
                var c = scenario.personSet[i];
                if (c != null && c.IsAlive && c.BelongForce == this)
                {
                    action(c);
                }
            }
        }

        /// <summary>
        /// 对所有军团执行操作
        /// </summary>
        /// <param name="action">要执行的操作</param>
        public void ForEachCorps(System.Action<Corps> action)
        {
            Scenario scenario = Scenario.Cur;
            for (int i = 0; i < scenario.corpsSet.Count; ++i)
            {
                var c = scenario.corpsSet[i];
                if (c != null && c.IsAlive && c.BelongForce == this)
                {
                    action(c);
                }
            }
        }

        /// <summary>
        /// 对所有建筑执行操作
        /// </summary>
        /// <param name="action">要执行的操作</param>
        public void ForEachBuilding(System.Action<Building> action)
        {
            Scenario scenario = Scenario.Cur;
            for (int i = 0; i < scenario.buildingSet.Count; ++i)
            {
                var c = scenario.buildingSet[i];
                if (c != null && c.IsAlive && c.BelongForce == this)
                {
                    action(c);
                }
            }
        }

        /// <summary>
        /// 对所有部队执行操作
        /// </summary>
        /// <param name="action">要执行的操作</param>
        public void ForEachTroop(System.Action<Troop> action)
        {
            Scenario scenario = Scenario.Cur;
            for (int i = 0; i < scenario.troopsSet.Count; ++i)
            {
                var c = scenario.troopsSet[i];
                if (c != null && c.IsAlive && c.BelongForce == this)
                {
                    action(c);
                }
            }
        }


        /// <summary>
        /// 增减技巧点数。**所有**技巧点变化都必须走这里，不要直接写 <see cref="TechniquePoint"/>。
        ///
        /// <para>
        /// 【原版对齐】s11_sys_scen_force.cpp:667-683 <c>System::force_add_tech_point</c>：
        /// <code>
        /// if (value > 0)
        ///     value = std::max(value / 2, 1);          // 正数一律先减半，最少 1
        /// ...
        /// int diff = std::clamp(n + value, 0, max) - n; // 夹在 [0, max_force_tech_point_]
        /// self->set_tech_point(n + diff);
        /// return diff;
        /// </code>
        /// 这里的三条规则必须收在统一入口：
        /// 1) **减半**：原版各获取点（内政 / 战斗 / 外交 / 事件）填的都是"未减半的原始值"，
        ///    例如征兵 <c>min(1 + troops/300, 10)</c>、巡查 <c>change*5/7+5</c>、
        ///    舌战单挑 <c>+50</c>、搜索到人才 <c>+20</c>。如果在各调用点自己除 2，
        ///    一旦有新的调用点忘了除，就会变成双倍收益。
        /// 2) **倍率**：剧本参数 <c>ScenarioVariables.techniquePointGainFactor</c>，
        ///    在减半之后、写值之前乘上去。放在入口是为了让内政 / 战斗 / 外交 / 事件
        ///    同一口径生效；消耗（负值）不经过这一步，不会被缩放。
        /// 3) **上限**：原版 <c>max_force_tech_point_ = 10000</c>（s11_db.h:173），
        ///    本项目映射为 <c>ScenarioVariables.maxForceTechniquePoint</c>。
        /// </para>
        /// </summary>
        /// <param name="value">原始增减值（正数会被入口减半，再乘剧本倍率）</param>
        /// <returns>实际变化量（可能因减半 / 倍率 / 上下限夹取而与入参不同，0 表示没有变化）</returns>
        public int GainTechniquePoint(int value)
        {
            Scenario scenario = Scenario.Cur;

            // 正数减半，最少 1 —— 负数（消耗）原样保留
            if (value > 0)
            {
                value = System.Math.Max(value / 2, 1);

                // 剧本参数：技巧点获取倍率（默认 1）。放在减半之后 —— 它调的是"最终到手多少"；
                // 消耗走负值分支、不经过这里，所以研究 / 外交 / 装备变更的花费不会被放大。
                // 与「名声」这类特技倍率是相乘关系：那些改的是本方法的入参（原始值）。
                float factor = scenario != null && scenario.Variables != null
                    ? scenario.Variables.techniquePointGainFactor
                    : 1f;
                if (factor < 0f)
                    factor = 0f;
                if (factor != 1f)
                {
                    // 用 double 计算并夹到 int 范围：倍率可能被剧本 JSON 手改成极大值，
                    // 直接把超界的 float 结果转 int 是未定义行为。
                    double scaled = value * (double)factor;
                    if (scaled >= int.MaxValue)
                        value = int.MaxValue;
                    else
                        value = (int)System.Math.Round(scaled, System.MidpointRounding.AwayFromZero);
                }
            }
            if (value == 0)
                return 0;

            int max = scenario != null && scenario.Variables != null
                ? scenario.Variables.maxForceTechniquePoint
                : 10000;
            if (max <= 0)
                max = int.MaxValue;

            int oldValue = TechniquePoint;
            TechniquePoint = System.Math.Clamp(oldValue + value, 0, max);
            int diff = TechniquePoint - oldValue;
            if (diff == 0)
                return 0;

            if (IsPlayer && diff > 0)
            {
                GameMedia.Instance.PlaySfx(61);
                GameMedia.Instance.PlayDelayedSfx(60, 1);
            }

            // 事件传"实际变化量"，监听方（左上角数值刷新等）才能和真实值对上
            GameEvent.OnForceGainTechniquePoint?.Invoke(this, diff);
            return diff;
        }

        /// <summary>
        /// 直接设置技巧点数（**编辑器 / 调试专用**）。
        ///
        /// 【为什么不能复用 GainTechniquePoint】它把正数减半、再乘剧本获取倍率 ——
        /// 那是"游戏内获得技巧点"的口径。编辑器里输入"把技巧点设为 8000"必须原样落值，
        /// 否则玩家输入 10000 实际只会得到 5000（或再被倍率缩放）。
        /// 本方法只做 0..上限 的夹取，并照常抛出变化事件，让左上角数值同步刷新。
        /// </summary>
        /// <param name="value">目标技巧点数</param>
        public void SetTechniquePointForEditor(int value)
        {
            Scenario scenario = Scenario.Cur;
            int max = scenario != null && scenario.Variables != null
                ? scenario.Variables.maxForceTechniquePoint
                : 10000;
            if (max <= 0)
                max = int.MaxValue;

            int oldValue = TechniquePoint;
            TechniquePoint = System.Math.Clamp(value, 0, max);
            int diff = TechniquePoint - oldValue;
            if (diff != 0)
                GameEvent.OnForceGainTechniquePoint?.Invoke(this, diff);
        }

        /// <summary>
        /// 获得霸业点数
        /// </summary>
        /// <param name="value">获得的霸业点数</param>
        public void GainHegemonyPoint(int value)
        {
            HegemonyPoint += value;
            GameEvent.OnForceGainHegemonyPoint?.Invoke(this, value);
        }

        /// <summary>
        /// 检查是否拥有指定科技
        /// </summary>
        /// <param name="techId">科技ID</param>
        /// <returns>是否拥有该科技</returns>
        public bool HasTechnique(int techId)
        {
            return Techniques.Contains(techId);
        }

        /// <summary>
        /// 添加科技
        /// </summary>
        /// <param name="techId">科技ID</param>
        /// <returns>添加的科技对象</returns>
        public Technique AddTechnique(int techId)
        {
            if (ResearchTechnique == techId)
            {
                ResearchTechnique = 0;
                ResearchLeftCounter = 0;
            }

            Technique technique = Scenario.Cur.GetObject<Technique>(techId);
            if (technique == null) return null;
            Techniques.Add(technique);
            technique.InitActions(actionList, this);
            technique.DoActiveAction(this);
            UpdateCanBuildBuildingTypes();
            UpdateValidCreatedItemTypes();

            ForEachCityBase(x =>
            {
                x.UpdateCalculate();
            });

            ForEachTroop(x =>
            {
                x.CalculateAttribute(Scenario.Cur);
            });

            return technique;
        }

        /// <summary>
        /// 创建军团
        /// </summary>
        /// <param name="number"></param>
        /// <param name="commander"></param>
        /// <param name="cities"></param>
        public void CreateCorps(int number, Person commander, List<City> cities)
        {
            Corps corps = new Corps();
            corps.number = number;
            corps.BelongForce = this;
            corps.mComander = commander;
            Scenario.Cur.Add(corps);
            corps.Init(Scenario.Cur);

            // 【原版对齐】非玩家命令路径（AI / 脚本建军团）没有"玩家设置"可覆盖，
            // 这里按 Open311 create_district（s11_sys_scen_district.cpp:76-84）的语义：
            // number != 1 的支军团继承主军团的方针与中期目标。
            // 玩家通过 UI 建军团/重编军团走的是 CreateCorps(Corps)，那条路径由玩家的设置决定，
            // 不能在这里改（否则又会出现"设置被主军团覆盖"）。
            Corps mainCorps = CapitalCorps;
            if (mainCorps != null && mainCorps != corps)
            {
                corps.appoint = mainCorps.appoint;
                corps.appoint_target = mainCorps.appoint_target;
                corps.mid_objective = mainCorps.mid_objective;
                corps.mid_objective_target = mainCorps.mid_objective_target;
            }

            ChangeCitiesCorps(corps, cities, this);
            GameEvent.OnCorpsCreate?.Invoke(corps, Scenario.Cur);
        }

        public void CreateCorps(Corps corps)
        {
            corps.BelongForce = this;
            Scenario.Cur.Add(corps);
            corps.Init(Scenario.Cur);

            // 【原版对齐 · 为什么这里**不能**继承主军团方针】
            //
            // Open311 的调用顺序是两段：
            //   ① System::create_district（s11_sys_scen_district.cpp:68-84）
            //      number != 1 时把主军团的 policy / policy_target / mid_objective 填进新军团；
            //   ② PersonOrderManager::exec_district_new_command / exec_district_reform_command
            //      （s11_sys_person_order_kunshu.cpp:283-308 / 411-436）
            //      **随后用玩家在命令参数里设的 policy / policy_target / setting[] / transport_target
            //      整段覆盖回去**。
            // 也就是说：玩家设置永远是最后生效的那一份，①的继承只是"玩家没动过时的初值"。
            //
            // 本项目早期的写法把①搬到了这里，却发生在玩家设置（本方法入参 corps 承载）之后，
            // 于是每次都把玩家刚设好的"攻略都市 / 攻略势力"覆盖回主军团的方针 ——
            // 表现为"军团方针过一回合变回默认委任"。
            // 玩家的选择由 corps 自带，这里原样保留，不再覆盖。

            // 【原版对齐】都督所在城必须属于本军团。
            // Open311 create_district 里有一段：
            //     Building* city_building = city->get_building();
            //     if (not std::ranges::contains(building_list, city_building))
            //         building_list.push_back(city_building);
            // 即"玩家没勾选军团长所在城时自动补上"。
            // 缺了它会出现"军团长不在自己军团里"的分裂：都督的 BelongCorps 还是旧军团，
            // 而这个新军团的 mComander 指向他，两边互相矛盾。
            if (corps.mComander != null)
            {
                if (corps.mComander.BelongCity != null)
                {
                    if (corps.inti_cities == null)
                        corps.inti_cities = new List<City>();
                    if (!corps.inti_cities.Contains(corps.mComander.BelongCity))
                        corps.inti_cities.Add(corps.mComander.BelongCity);
                }

                // 走治理入口：在位君主不会被静默降级为都督（SetState 内含君主保护）
                PersonStateSystem.SetState(corps.mComander, PersonStateType.Commander, PersonChangeReason.DistrictChanged);
            }

            ChangeCitiesCorps(corps, corps.inti_cities, this);

            corps.inti_cities = null;
            if (corps.mComander != null && corps.mComander.BelongCity != null)
                corps.mComander.BelongCity.UpdateNewLeader();
            corps.PrepareCityInfo();
            GameEvent.OnCorpsCreate?.Invoke(corps, Scenario.Cur);
        }

        /// <summary>
        /// 把一批都市（连同其下属港关）整体改旗到指定军团。
        ///
        /// 【为什么要统一收敛到这里】一个城池的"军团归属"散落在六处名单上：
        /// 城市自身、在籍武将、建筑、俘虏、下属港关、港关内武将。
        /// 只要漏掉任意一处，就会留下"城属新军团、人属旧军团"的分裂，
        /// 之后任何一次 AddPerson（入城 / 读档重登记 / 释放俘虏）都会打出"军团不一致"的错误日志。
        /// 因此这里不再手工逐个字段赋值，统一走 <see cref="City.ChangeCorps"/> + <see cref="City.UpdateCorps"/>，
        /// 与"重编军团"之外的其它改军团入口保持同一口径。
        /// </summary>
        /// <param name="corps">目标军团</param>
        /// <param name="cities">要划入该军团的都市列表，可为空</param>
        static void ChangeCitiesCorps(Corps corps, List<City> cities, Force force)
        {
            if (corps == null || cities == null)
                return;

            for (int i = 0; i < cities.Count; i++)
            {
                City city = cities[i];
                if (city == null)
                    continue;

                city.ChangeCorps(corps);
                city.UpdateCorps();
            }

            // 【原版对齐】把"选中都市的附庸港关"一并带走，但排除君主驻守的据点。
            //
            // 证据 1（新建）Open311 exec_district_new_command：
            //     for (i = 0; i < 据点槽位数; i++) {
            //         Building* b = get_building(据点建筑 Id(i));
            //         if (!is_alive(b) || b->get_force_id() != force_id
            //             || kunshu->get_service_id() == i            // ← 排除君主驻地
            //             || center->get_building_id() == i)          // ← 排除都督城
            //             continue;
            //         District* d = get_district(b->get_district_id());
            //         if (is_alive(d) && d->get_number() != 1) continue;  // ← 限第一军团
            //         if (city_list[b->get_area_city_id()])              // ← 港关返回所属都市 id
            //             building_list.push_back(b);
            //     }
            //
            // 证据 2（重编）exec_district_reform_command 用同样的
            //   city_district_id[building->get_area_city_id()] 决定每个据点去向，
            //   同样以 kunshu->get_service_id() == i 排除君主驻地。
            //
            // 所以"主公在港关"不是靠"完全不带港关"来解决，而是靠
            // "跳过君主驻守的那一个"—— 其余港关照常跟随所属都市改编。
            int governorServiceId = 0;
            Person governor = force != null ? force.mGovernor : null;
            if (governor != null && governor.BelongCity != null)
                governorServiceId = governor.BelongCity.Id;

            // 【性能】原 ForEach(lambda)：lambda 捕获 corps / cities / governorServiceId，
            // 改为按下标遍历（同 ForEach 的 1..Length 正序）。
            City[] portCityArray = Scenario.Cur.citySet.objects;
            for (int i = 1; i < portCityArray.Length; i++)
            {
                City x = portCityArray[i];
                if (x == null || !x.IsAlive)
                    continue;
                // 都市已在上面处理过，这里只看港关
                if (x.IsCity())
                    continue;
                if (x.BelongForce != corps.BelongForce)
                    continue;
                if (x.BelongCity == null || !cities.Contains(x.BelongCity))
                    continue;

                // ① 君主驻守的据点不参与改编（原版 kunshu->get_service_id() == i）
                if (governorServiceId > 0 && x.Id == governorServiceId)
                {
                    Sango.Log.Info($"*[军团]{x.Name} 由君主驻守，不参与本次军团改编");
                    continue;
                }

                // ② 新建时只带走当前属第一军团的港关
                //    （原版 district->get_number() != 1 则跳过；重编入口自行放开这个限制）
                if (x.BelongCorps != null && !x.BelongCorps.IsCaptainCorps)
                    continue;

                x.ChangeCorps(corps);
                x.UpdateCorps();
            }

            // 【原版第二条：邻接他势力城的港关】
            // 对齐 s11_game_ai_district_sep.cpp:181-198：
            //   对新军团每座城，若它邻接**他势力**的城，
            //   则把那座邻城的下属港关（仍属本源军团）一并划走。
            // 原版意图：前线军团要负责边境，边境城旁边的港关跟着走。
            //
            // 【防御】这条会造出"港关归新军团、所属都市仍在老军团"的跨军团状态。
            // 原版靠 district_appoint_totoku 等机制兜底，本项目没有，因此：
            //   · 只处理仍属本源军团（未被上面第一条带走）的港关；
            //   · 跳过君主驻守；
            //   · 落位后补一次 UpdateCorps，保证在籍武将/建筑随港关一起走。
            for (int i = 0; i < cities.Count; i++)
            {
                City city = cities[i];
                if (city == null || city.NeighborList == null)
                    continue;

                for (int n = 0; n < city.NeighborList.Count; n++)
                {
                    City neighbor = city.NeighborList[n];
                    if (neighbor == null || !neighbor.IsAlive)
                        continue;
                    // 只看"他势力"的邻城
                    if (neighbor.BelongForce == corps.BelongForce)
                        continue;

                    // 【性能】原嵌套 ForEach(lambda) 捕获 neighbor / corps / governorServiceId，
                    // 且它处在"城 × 邻城"的双层循环里，是这段代码分配最密集的地方；
                    // 改为按下标遍历底层数组。
                    City[] childCityArray = Scenario.Cur.citySet.objects;
                    for (int k = 1; k < childCityArray.Length; k++)
                    {
                        City child = childCityArray[k];
                        if (child == null || !child.IsAlive)
                            continue;
                        // 只处理港关（都市在上面的主循环里已处理）
                        if (child.IsCity())
                            continue;
                        // 必须是这座邻城的下属港关
                        if (child.BelongCity != neighbor)
                            continue;
                        if (child.BelongForce != corps.BelongForce)
                            continue;
                        // 已在目标军团（或被第一条带走）
                        if (child.BelongCorps == corps)
                            continue;

                        if (governorServiceId > 0 && child.Id == governorServiceId)
                        {
                            Sango.Log.Info($"*[军团]{child.Name} 由君主驻守，不参与本次军团改编");
                            continue;
                        }

                        child.ChangeCorps(corps);
                        child.UpdateCorps();
                        Sango.Log.Info($"*[军团]{child.Name} 因邻接他势力据点 {neighbor.Name}，随前线城划入新军团");
                    }
                }
            }
        }

        /// <summary>
        /// 选择继任君主（对应 Open311 的 System::select_successor 的 AI 分支）。
        ///
        /// 原版的完整规则是：亲缘关系优先 → 官职 → Id，玩家势力还会弹窗让玩家挑。
        /// 这里简化成"血缘 &gt; 官职等级 &gt; 统率 &gt; Id"，不弹窗（玩家势力也自动选）。
        ///
        /// 【为什么必须有这一步】没有它，君主一死 mGovernor 就悬空，
        /// 而 Force.IsAlive 要求君主存活 → 势力从 UI 与 AI 循环里凭空消失，
        /// 城、军团、武将却都还在，形成无法自愈的悬空势力。
        /// </summary>
        /// <param name="oldGovernor">刚死亡的君主</param>
        /// <returns>继任者；无人可继时返回 null（应由调用方走 Ruin）</returns>
        public Person SelectSuccessor(Person oldGovernor)
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.personSet == null)
                return null;

            Person best = null;
            long bestScore = long.MinValue;

            for (int i = 0; i < scenario.personSet.Count; i++)
            {
                Person person = scenario.personSet[i];
                if (person == null || !person.IsAlive || person.IsDead)
                    continue;
                if (person == oldGovernor)
                    continue;
                if (person.BelongForce != this)
                    continue;

                // 原版候选身份：{Kunshu, Totoku, Taishu, Ippan}
                PersonStateType st = (PersonStateType)person.state;
                if (st != PersonStateType.Governor
                    && st != PersonStateType.Commander
                    && st != PersonStateType.Leader
                    && st != PersonStateType.Normal)
                    continue;

                long score = 0;
                if (IsRelative(person, oldGovernor))
                    score += 1000000L;
                score += (long)(person.Official != null ? person.Official.level : 0) * 10000L;
                score += person.Command;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = person;
                }
            }

            return best;
        }

        /// <summary>
        /// 君主继承（对应 Open311 的 System::force_koukei）。
        ///
        /// 顺序照搬原版：
        ///   ① 旧君主降为一般/太守（未死时；已死则跳过）
        ///   ② 新君主升为君主
        ///   ③ 解任新君主的军师身份、清官职
        ///   ④ 都城迁到新君主所在城
        ///   ⑤ 旧第一军团并入新君主所在军团
        ///   ⑥ 新君主所在城重选太守
        /// </summary>
        /// <param name="successor">继任者</param>
        /// <param name="oldCapitalCorps">
        /// 旧君主生前所属军团。必须由调用方传入：君主死亡路径里
        /// <see cref="Person.Dead"/> 已把 <c>BelongCorps</c> 置空，
        /// 这里再读 <c>oldGovernor.BelongCorps</c> 只会拿到 null，第 ⑤ 步就静默失效。
        /// </param>
        /// <returns>是否继承成功</returns>
        public bool Succeed(Person successor, Corps oldCapitalCorps = null)
        {
            // 注意用字段 isAlive 而不是属性 IsAlive：
            // 此刻 mGovernor 还指向已死的前任，属性会返回 false，导致继承永远走不进来。
            if (!isAlive || successor == null || successor.IsDead)
                return false;
            if (successor.BelongForce != this)
                return false;

            Person oldGovernor = mGovernor;

            // ① 旧君主降级（已死的不动，Dead() 已把身份置为 Dead）
            if (oldGovernor != null && oldGovernor != successor && !oldGovernor.IsDead)
                PersonStateSystem.SetState(oldGovernor, PersonStateType.Normal, PersonChangeReason.ForceChanged);

            // ② 新君主上位
            Governor = successor.Id;
            mGovernor = successor;
            PersonStateSystem.SetState(successor, PersonStateType.Governor, PersonChangeReason.ForceChanged);

            // ③ 解任军师 + 清官职
            if (mCounsellor == successor)
            {
                Counsellor = 0;
                mCounsellor = null;
            }

            Scenario scenario = Scenario.Cur;
            if (scenario != null && scenario.CommonData != null && scenario.CommonData.Officials != null)
                successor.UpgradeOfficial(scenario.CommonData.Officials.Get(0));

            // ④ 都城自动跟随
            //    CapitalCity 是派生属性（=> mGovernor?.BelongCity），
            //    ② 已经把 mGovernor 换成 successor，这里不需要也无法赋值。

            // ⑤ 军团收编：**保留第 1 军团**，把继任者原所在军团并入它。
            //
            // Open311 force_koukei：
            //     District* old_district = get_district(successor->get_district_id());  // 继任者原军团
            //     District* new_district = get_district(self->get_district_id());       // 势力第 1 军团
            //     district_dissolve(old_district, new_district);   // 第一参数被解散
            //     district_set_totoku_id(new_district, successor_id);
            // 即"继任者军团 → 第 1 军团"，方向不能反：
            // 第 1 军团承载势力主城与君主直辖部队，跨级合并会让这些城临时失去主军团编号。
            //
            // 军团来源优先用调用方传入的 oldCapitalCorps：君主死亡路径里
            // Dead() 早已把 oldGovernor.BelongCorps 置空，回读只会拿到 null。
            Corps firstCorps = oldCapitalCorps;
            if (firstCorps == null || !firstCorps.IsAlive)
                firstCorps = FindCorpsByNumber(1);

            Corps successorCorps = successor.BelongCorps;
            if (firstCorps != null && successorCorps != null && firstCorps != successorCorps)
            {
                Sango.Log.Info($"*[继承]{successorCorps.Name} 并入 {firstCorps.Name}");
                MergeCorps(successorCorps, firstCorps);

                // 合并后重新拿一次继任者的军团（MergeCorps 已把他改挂到 firstCorps）
                successorCorps = successor.BelongCorps;
            }

            // 新君主坐镇第 1 军团。第 1 军团在 Sango 不设都督（IsCaptainCorps 直接跳过
            // UpdateCommander），所以这里只需保证 mComander 不指向别人。
            if (firstCorps != null && firstCorps.IsAlive)
            {
                firstCorps.mComander = null;
                firstCorps.Comander = 0;
            }

            // ⑥ 新君主所在城重选太守（原版 building_change_taishu(service, successor) 的等价物）
            successor.BelongCity?.NeedUpdateLeader();

            Sango.Log.Info($"*[继承]{Name} 主公 {oldGovernor?.Name ?? "无"} -> {successor.Name}");
            return true;
        }

        /// <summary>
        /// 两名武将是否有血缘关系（父子/母子）。
        /// </summary>
        /// <param name="a">甲</param>
        /// <param name="b">乙</param>
        /// <returns>是否有血缘</returns>
        private static bool IsRelative(Person a, Person b)
        {
            if (a == null || b == null)
                return false;
            if (a.Father == b || a.Mother == b)
                return true;
            if (b.Father == a || b.Mother == a)
                return true;
            return a.Brother == b || b.Brother == a;
        }

        /// <summary>
        /// 势力是否还有任何存活武将（对应 Open311 的 force_is_not_empty 的武将部分）。
        /// </summary>
        /// <returns>是否还有存活武将</returns>
        public bool HasAnyAlivePerson()
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.personSet == null)
                return false;

            for (int i = 0; i < scenario.personSet.Count; i++)
            {
                Person person = scenario.personSet[i];
                if (person == null || !person.IsAlive || person.IsDead)
                    continue;
                if (person.BelongForce == this)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 取本势力的第一座城（用于灭亡时的演出上下文）。
        /// </summary>
        /// <returns>第一座城；没有时返回 null</returns>
        public City FirstCity()
        {
            City first = null;
            ForEachCity(c =>
            {
                if (first == null && c != null && c.IsAlive)
                    first = c;
            });
            return first;
        }

        /// <summary>
        /// 投降移交：把本势力全部据点并入胜方的第一军团
        /// （对应 Open311 的 System::force_surrender_all_buildings）。
        ///
        /// 与 <see cref="Ruin"/> 的区别：
        ///   · Ruin            = 彻底灭亡，城池已被打光，武将全部下野；
        ///   · SurrenderAll    = 劝降合并，城池、武将、资源整体并入胜方。
        ///
        /// 原版投降分支的顺序是"先移交城池 → 再 person_change_force 把武将转给胜方
        /// （君主先降为都督）→ 最后才标记灭亡"。这里只做第一步，
        /// 因为武将转籍必须走 <see cref="PersonStateSystem.Recruit"/>（要维护
        /// 势力俘虏索引、官职、忠诚、军团名册），由调用方按需逐个处理，
        /// 硬塞进本方法会把两件事的失败半径绑在一起。
        ///
        /// 【为什么并入第一军团】原版 district_dissolve 的固定目标就是 1 号军团；
        /// 本项目第一军团 = 君主所在军团（CapitalCorps），语义等价。
        /// </summary>
        /// <param name="winner">受降方</param>
        /// <returns>移交的据点数；受降方没有第一军团时返回 -1</returns>
        public int SurrenderAllBuildings(Force winner)
        {
            if (winner == null || winner == this || !IsAlive)
                return 0;

            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return 0;

            Corps winnerCorps = winner.CapitalCorps;
            if (winnerCorps == null)
            {
                Sango.Log.Error($"*[投降]{Name} 无法移交：{winner.Name} 没有第一军团");
                return -1;
            }

            int moved = 0;
            // 【性能】原 ForEach(lambda) 捕获 this / winnerCorps / moved，改为按下标遍历。
            City[] surrenderCityArray = scenario.citySet.objects;
            for (int i = 1; i < surrenderCityArray.Length; i++)
            {
                City x = surrenderCityArray[i];
                if (x == null || !x.IsAlive || x.BelongForce != this)
                    continue;
                CityStateSystem.SetCorps(x, winnerCorps);
                moved++;
            }

            Sango.Log.Info($"*[投降]{Name} 的 {moved} 座据点移交给 {winner.Name}（{winnerCorps.Name}）");
            return moved;
        }

        /// <summary>
        /// 势力灭亡（对应 Open311 的 System::force_ruin，非投降分支）。
        ///
        /// 【为什么独立成方法】原先这段逻辑内联在 <see cref="City.OnFall"/> 的
        /// "最后一城"分支里，与城池陷落、战斗结算、演出回调缠在一起：
        ///   · 无法复用于"事件灭国""编辑器删除势力"等场景；
        ///   · 任何一处漏掉（比如新增一种攻城来源）就会留下半个灭亡的势力。
        ///
        /// 【处理顺序照搬原版】
        ///   ① 标记灭亡（先置位，后续遍历用 is_alive 过滤就不会再碰到它）
        ///   ② 释放本势力关押的俘虏：只清归属、不销毁对象
        ///   ③ 全势力武将下野（俘虏保留身份，只清归属）
        ///   ④ 解散全部军团
        ///   ⑤ 从剧本移除势力
        ///   ⑥ 广播灭亡事件
        ///   ⑦ 判定天下一统
        ///
        /// 注意：城池清空、据点改旗这些**不在这里做**，由调用方（城陷流程）负责 ——
        /// 原版 force_ruin 里的 force_empty_all_outposts 处理的是"投降时剩余的城"，
        /// 本项目走到这里时已经是最后一座城陷落，城由 OnFall 自己收尾。
        /// </summary>
        /// <param name="by">导致灭亡的势力，可为 null（被火焰/事件灭亡）</param>
        /// <param name="fallCity">陷落的最后一座城，用于事件上下文</param>
        /// <param name="byObject">导致灭亡的具体对象（部队/火/事件），可为 null</param>
        /// <returns>true = 达成天下一统，调用方应立即中止后续流程</returns>
        public bool Ruin(Force by, City fallCity, SangoObject byObject)
        {
            Scenario scenario = Scenario.Cur;
            // 用字段 isAlive 而不是属性 IsAlive：君主刚死亡、继承尚未执行时，
            // 属性会因 mGovernor 指向死者而返回 false —— 那恰恰是需要走 Ruin 的时刻。
            if (scenario == null || !isAlive)
                return false;

#if SANGO_DEBUG
            // 【灭亡总览】把"谁灭了谁、最后丢的是哪座城"写清楚，
            // 否则城陷日志之后只剩一句"XX 灭亡!!!"，回溯不出上下文
            Sango.Log.Info($"*[灭亡]{Name} 势力灭亡（最后据点 {fallCity?.Name ?? "无"}" +
                           $"，被 {(by?.Name ?? byObject?.Name ?? "无")} 攻灭）");
#endif

            // ⓪ 灭亡方获得技巧点奖励（原始值 500，入口减半 → 250）。
            // 【原版对齐】s11_sys_scen_force.cpp:952-953 <c>force_ruin</c>：
            //   <code>
            //   if (utils::is_alive(by) and by->is_normal() and self->is_normal())
            //       force_add_tech_point(by, 500, self);
            //   </code>
            // 两个 <c>is_normal()</c> 都必须判：异族 / 贼势力之间的吞并不给，
            // 投降合并（by 为空，见 DiplomacyActionAnnex）也不给 —— 那条路径的奖励是 +200。
            // 必须在"标记灭亡"之前判 self.IsNormal，否则读到的是已灭亡状态。
            if (by != null && by.IsAlive && by.IsNormal && IsNormal)
                by.GainTechniquePoint(500);

            // ① 标记灭亡
            IsAlive = false;

            // ①' 撤回为本势力出动的援军（原版 `unit_cancel_request_ruin`，`:1329-1353`）：
            // 援军是"欠请求方的人情"才出兵的，请求方一亡就没有继续在外作战的理由。
            ReinforcementDispatcher.CancelByRuinedForce(Id, scenario);

            // ② 本势力关押的俘虏：解除归属（原版只清 force/district，不销毁对象）
            if (BeCaptiveList != null)
            {
                // 【性能】原 ForEach(lambda) 捕获 this，改为按下标遍历 List。
                for (int i = 0; i < BeCaptiveList.Count; i++)
                {
                    Person captive = BeCaptiveList[i];
                    if (captive != null && captive.BelongForce == this)
                        captive.BelongCorps = null;
                }
                BeCaptiveList.Clear();
            }

            // ③ 全势力武将下野
            // 【性能】原 ForEach(lambda) 捕获 this / scenario，改为按下标遍历底层数组。
            Person[] ruinPersonArray = scenario.personSet.objects;
            for (int i = 1; i < ruinPersonArray.Length; i++)
            {
                Person ruinPerson = ruinPersonArray[i];
                if (ruinPerson == null || ruinPerson.BelongForce != this)
                    continue;

                ruinPerson.ClearMission();
                if (ruinPerson.IsPrisoner)
                {
                    // 随军俘虏：经部队接口摘除，避免 captiveList / 势力俘虏名录残留悬空引用
                    ruinPerson.mBelongTroop?.RemoveCaptive(ruinPerson);
                }
                else if (ruinPerson.IsValid)
                {
                    // 俘虏不重复走 LeaveToWild；下野会清空户口（BelongCity）与军团
                    ruinPerson.LeaveToWild();
                }
                ruinPerson.workingBuilding = null;
                ruinPerson.mBelongTroop = null;
                ruinPerson.BelongCorps = null;
            }

            // ④ 解散全部军团
            Corps[] ruinCorpsArray = scenario.corpsSet.objects;
            for (int i = 1; i < ruinCorpsArray.Length; i++)
            {
                Corps ruinCorps = ruinCorpsArray[i];
                if (ruinCorps == null || ruinCorps.BelongForce != this)
                    continue;
                ruinCorps.IsAlive = false;
                scenario.Remove(ruinCorps);
            }

            // ④' 特殊宝物（玉玺 / 铜雀）销毁。
            //
            // 【原版对齐】force_ruin 末尾 `person_lose_special_items(kunshu, dest_kunshu)`
            // （s11_sys_scen_force.cpp:997-1000）：投降分支把宝物交给受降方君主
            // （dest_kunshu = by 的君主），彻底灭亡分支 dest_kunshu 为空 → item_disappear
            // （s11_sys_scen_person.cpp:1723-1726）。
            // 投降合并已在外交流程里完成移交，走到这里通常已经没有剩货；
            // 城陷灭亡路径则在这里把玉玺 / 铜雀销毁，避免"势力已亡、玉玺还在在野武将身上"。
            ItemGrantRules.TransferSpecialItems(mGovernor, null);

            // ④'' 城外设施（地图建筑）随势力一并处置
            // 【原版对齐】force_ruin 在武将结算之前就做了一次建筑分派
            // （s11_sys_scen_force.cpp:958-961）：
            //   if (surrendered and by) force_surrender_all_buildings(self, by);
            //   else                    force_empty_all_kyotens(self);
            // 即"投降 → 全部建筑移交受降方；彻底灭亡 → 清空"。
            // 详见 ReleaseBuildingsOnRuin 的说明。
            ReleaseBuildingsOnRuin(by);

            // ⑤ 从剧本移除势力
            scenario.Remove(this);

            // ⑥ 灭亡事件。委托签名是 (Force, City, Troop)，
            //    而 byObject 可能不是部队（火焰 / 事件 / 归属巡检），必须安全转换。
            //    战法破城时传进来的可能是 SkillInstance，统一走 AsTroop 归一（取施法部队）。
            GameEvent.OnForceFall?.Invoke(this, fallCity, byObject?.AsTroop());

            // ⑦ 天下一统判定：除灭亡方外，所有城都归同一个势力
            if (by == null)
                return false;

            bool allInOne = true;
            // 【性能】原 ForEach(lambda) 捕获 by / allInOne，改为按下标遍历。
            City[] allCityArray = scenario.citySet.objects;
            for (int i = 1; i < allCityArray.Length; i++)
            {
                City x = allCityArray[i];
                if (x != null && x.IsCity() && x.BelongForce != null && x.BelongForce != by)
                {
                    allInOne = false;
                    break;
                }
            }

            if (!allInOne)
                return false;

            Sango.Log.Info($"{scenario.GetDateStr()} --> {by.Name} 统一!!!!!!!!!!!!!!");
            scenario.OnGamePause();

            // 终局演出放在 pause 之后：先停主循环，避免 AI 在后台把回合跑完
            GameEvent.OnWorldUnified?.Invoke(by);
            return true;
        }

        public void ResetCorps(Corps corps, Corps copy)
        {
            DeleteCorps(corps);
            CreateCorps(copy);
        }

        /// <summary>
        /// 解散军团
        /// </summary>
        /// <param name="number"></param>
        /// <param name="commander"></param>
        /// <param name="cities"></param>
        /// <summary>
        /// 把 <paramref name="from"/> 军团的全部据点 / 武将 / 建筑划给 <paramref name="to"/>，
        /// 然后解散 <paramref name="from"/>。
        ///
        /// 对应 Open311 的 `district_dissolve(self, merge_dest)` 的合并分支：
        /// 第一参数是被解散方，第二参数是接收方。原版 `force_koukei` 的调用是
        /// `district_dissolve(继任者原军团, 第1军团)` —— **保留第 1 军团**，
        /// 把继任者所在的军团并进去。
        ///
        /// 与 <see cref="DeleteCorps(Corps)"/> 的区别：DeleteCorps 固定收编到**第 1 军团**
        /// （按 number == 1 查找，对齐 Open311 `get_sub_district_id(1)`），
        /// 不能指定别的接收方；君主继承这类"目标不是 1 号军团"的场合用本方法。
        /// </summary>
        /// <param name="from">被解散的军团</param>
        /// <param name="to">接收方军团</param>
        public void MergeCorps(Corps from, Corps to)
        {
            if (from == null || to == null || from == to || !from.IsAlive)
                return;

            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return;

            // 【原版对齐】district_dissolve 开头（s11_sys_scen_district.cpp:90-104）：
            // 都督卸任——身兼太守则保留太守，否则降为一般；君主（Governor）不降级
            // （对应原版 `mibun <= Mibun_Totoku` 才进入降级分支）；随后立即补任太守。
            if (from.mComander != null)
            {
                Person totoku = from.mComander;
                City service = totoku.BelongCity;
                if (totoku.IsAlive && !totoku.IsDead && !totoku.IsGovernor)
                {
                    if (service != null && service.Leader == totoku)
                        PersonStateSystem.SetState(totoku, PersonStateType.Leader, PersonChangeReason.DistrictChanged);
                    else
                        PersonStateSystem.SetState(totoku, PersonStateType.Normal, PersonChangeReason.DistrictChanged);
                }
                from.mComander = null;
                from.Comander = 0;

                // 【原版对齐】building_appoint_taishu(service, false)（s11_sys_scen_building.cpp:971）：
                // 清都督后立即补任太守（重选最优），不等到年度巡检兜底。
                if (service != null)
                    CityStateSystem.AppointTaishu(service);
            }

            // 【性能】原 ForEach(lambda) 捕获 from / to，改为按下标遍历。
            City[] mergeCityArray = scenario.citySet.objects;
            for (int i = 1; i < mergeCityArray.Length; i++)
            {
                City x = mergeCityArray[i];
                if (x != null && x.IsAlive && x.BelongCorps == from)
                    CityStateSystem.SetCorps(x, to);
            }

            // 【原版对齐】district_dissolve ②-a 成员改军团 + ②-c 户口兜底
            //（s11_sys_scen_district.cpp:107-112、120-130）：
            // 合并后若成员"军团 != 户口城军团"（户口城不在被解散军团，如出征/在途成员），
            // 把户口改到接收方军团都督据点，恢复"军团 == 户口城军团"不变式。
            City destService = to.mComander != null && to.mComander.IsAlive ? to.mComander.BelongCity : null;
            // 【性能】原 ForEach(lambda) 捕获 from / to / destService，改为按下标遍历。
            Person[] mergePersonArray = scenario.personSet.objects;
            for (int i = 1; i < mergePersonArray.Length; i++)
            {
                Person x = mergePersonArray[i];
                if (x == null || !x.IsAlive || x.BelongCorps != from)
                    continue;
                x.ChangeCorps(to);
                if (destService != null && x.BelongCity != null && x.BelongCorps != x.BelongCity.BelongCorps)
                {
                    Sango.Log.Info($"*[军团合并]{x.Name} 户口自 {x.BelongCity.Name} 迁至 {destService.Name}");
                    x.ChangeBelongCity(destService);
                }
            }

            // 【原版无对应实现】内政设施同步：Open311 的 district_dissolve 只移动 is_kyoten 据点，
            // 内政设施的 district_ 是"从所属据点派生"的（get_area_city_id），不单独存字段；
            // 本项目把 BelongCorps/BelongForce 存成了字段（denormalized），必须在此显式同步，
            // 否则"城属新军团、城内设施仍属旧军团"会在 SyncBuildings / 读档校验时分裂。
            // 这里裸赋而非 Building.ChangeCorps：势力内合并 BelongForce 不变，ChangeCorps 的
            // "未完工跨势力拆除"分支不会触发，裸赋等价且避免误拆在建设施。
            // 【性能】原 ForEach(lambda) 捕获 from / to，改为按下标遍历。
            Building[] mergeBuildingArray = scenario.buildingSet.objects;
            for (int i = 1; i < mergeBuildingArray.Length; i++)
            {
                Building x = mergeBuildingArray[i];
                if (x != null && x.IsAlive && x.BelongCorps == from)
                {
                    x.BelongCorps = to;
                    x.BelongForce = to.BelongForce;
                }
            }

            from.IsAlive = false;
            scenario.Remove(from);
        }

        /// <summary>
        /// 按编号找本势力的军团。
        /// </summary>
        /// <param name="number">军团编号</param>
        /// <returns>军团；不存在时返回 null</returns>
        public Corps FindCorpsByNumber(int number)
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.corpsSet == null)
                return null;

            // 【性能】原 ForEach(lambda) 捕获 this / number / result，改为按下标遍历。
            // 命中即 break：原写法虽然不 break，但 result 一旦赋值就不会再被改写，等价。
            Corps result = null;
            Corps[] findCorpsArray = scenario.corpsSet.objects;
            for (int i = 1; i < findCorpsArray.Length; i++)
            {
                Corps x = findCorpsArray[i];
                if (x != null && x.IsAlive && x.BelongForce == this && x.number == number)
                {
                    result = x;
                    break;
                }
            }
            return result;
        }

        public void DeleteCorps(int number)
        {
            if (number == 1) return;
            Corps corps = Scenario.Cur.corpsSet.Find((x) =>
            {
                return x.BelongForce == this && x.number == number;
            });
            // 编号不存在时静默返回：调用方（菜单 / AI / 巡检）都按"删除成功"继续走，
            // 传 null 进来会在下面的 corps.BelongForce 处空引用。
            if (corps == null)
            {
                Sango.Log.Warning($"*军团解散失败：势力{Name}不存在第{number}军团");
                return;
            }
            DeleteCorps(corps);
        }

        /// <summary>
        /// 解散军团
        /// </summary>
        /// <param name="number"></param>
        /// <param name="commander"></param>
        /// <param name="cities"></param>
        public void DeleteCorps(Corps corps)
        {
            if (corps == null)
                return;

            if (corps.BelongForce == null)
            {
                corps.mComander = null;
            corps.Comander = 0;
            corps.playerCommanderId = 0;
            corps.IsAlive = false;

            Scenario.Cur.corpsSet.Remove(corps);
                return;
            }

            // 【原版对齐】"不能解散"的判据是**军团编号 == 1**，不是"君主所在军团"。
            // Open311 exec_district_destroy_command（s11_sys_person_order_kunshu.cpp:480）：
            //     if (not utils::is_alive(self->district) or self->district->get_number() == 1) return false;
            //
            // 原先这里判 `corps == CapitalCorps`，而 CapitalCorps 派生自 mGovernor.BelongCorps。
            // 一旦君主被挂进非 1 号军团（君主所在城被编入支军团），那个支军团恰好
            // == CapitalCorps，解散时静默 return —— 但菜单侧已经播完确认对话框和音效，
            // 玩家看到的就是"点了解散没反应"。存档 save5.json 正是此状态：
            // 刘备 BelongCorps=18（刘备第六军团，number=6），第一军团是 Id 5。
            if (corps.IsCaptainCorps)
                return;

            // 【原版对齐】接收方固定取"第 1 军团"，不是"君主当前所在军团"。
            // Open311 同一函数（:485 / :502）收编到 force->get_sub_district_id(1)，
            // 而 get_sub_district_id(1) 是按 `get_number() == 1` 匹配（s11_scen_obj_force.cpp:547-556）。
            // 用 CapitalCorps 会在君主挂错军团时把整团并到错误的目标上（本存档解散第四军团
            // 会并进第六军团而不是第一军团）。
            Force owner = corps.BelongForce;
            Corps governorCorps = owner.FindCorpsByNumber(1);
            if (governorCorps == null)
            {
                Sango.Log.Error($"*军团解散失败：势力{owner.Name}找不到可接收的第一军团");
                return;
            }

            Scenario scenario = Scenario.Cur;

            // 【归属治理】军团解散 = 把本军团名下的据点/武将/建筑整体划归第一军团。
            // 原先三处都是裸赋 BelongCorps，不同步 BelongForce，也不清城内的
            // 名册与太守状态；一旦目标军团势力与当前记录不一致，
            // 就会留下"城属A团、人属B团"的分裂（正是本项目最常报的归属错误）。
            // 【性能】以下两处原为 ForEach(lambda)，lambda 捕获 corps / governorCorps，
            // 军团解散虽不是高频路径，但同样一次扫全地图对象，统一改为按下标遍历。
            City[] dissolveCityArray = scenario.citySet.objects;
            for (int i = 1; i < dissolveCityArray.Length; i++)
            {
                City x = dissolveCityArray[i];
                if (x != null && x.IsAlive && x.BelongCorps == corps)
                    CityStateSystem.SetCorps(x, governorCorps);
            }

            Person[] dissolvePersonArray = scenario.personSet.objects;
            for (int i = 1; i < dissolvePersonArray.Length; i++)
            {
                Person x = dissolvePersonArray[i];
                if (x == null || !x.IsAlive || x.BelongCorps != corps)
                    continue;
                // 【原版对齐】军团解散只做"成员改挂"，不清官职、不解军师、不降级。
                // Open311 district_dissolve 对成员只调 person_set_district_id 一步；
                // 清官职（person_set_rank_id(RankId_None)）属于 person_change_district
                // 的换势力语义，用在这里会让整团武将无端丢掉官职。
                x.ChangeCorps(governorCorps);
            }

            // 【原版无对应实现】内政设施同步：见 MergeCorps 同名注释，这里是解散收编到第一军团，
            // 同样因为本项目把归属存成了字段，必须显式双写，避免城与设施归属分裂。
            Building[] dissolveBuildingArray = scenario.buildingSet.objects;
            for (int i = 1; i < dissolveBuildingArray.Length; i++)
            {
                Building x = dissolveBuildingArray[i];
                if (x != null && x.IsAlive && x.BelongCorps == corps)
                {
                    x.BelongCorps = governorCorps;
                    x.BelongForce = governorCorps.BelongForce;
                }
            }

            if (corps.mComander != null && corps.mComander.state == (int)PersonStateType.Commander)
            {
                // 【原版对齐】district_dissolve：都督卸任身兼太守则保留太守，否则降为一般。
                Person totoku = corps.mComander;
                City service = totoku.BelongCity;
                if (service != null && service.Leader == totoku)
                    PersonStateSystem.SetState(totoku, PersonStateType.Leader, PersonChangeReason.DistrictChanged);
                else
                    PersonStateSystem.SetState(totoku, PersonStateType.Normal, PersonChangeReason.DistrictChanged);

                // 【原版对齐】building_appoint_taishu：卸任后立即补任太守（重选最优），不等到年度巡检兜底。
                if (service != null)
                    CityStateSystem.AppointTaishu(service);
            }

            // 解散成功必须留痕：菜单侧（CorpsSystem）不检查返回值，
            // 一旦这里提前 return，界面只会"确认框消失 + 音效"，玩家无从判断成败。
            Sango.Log.Info($"*[军团]{corps.Name}（编号{corps.number}）解散，所属据点/武将/建筑并入{governorCorps.Name}");

            corps.mComander = null;
            corps.Comander = 0;
            corps.playerCommanderId = 0;
            corps.IsAlive = false;

            Scenario.Cur.corpsSet.Remove(corps);
            GameEvent.OnCorpsDelete?.Invoke(corps, Scenario.Cur);
        }

        /// <summary>
        /// 检查军师情况，必要时重新设置更好的军师
        /// 规则：
        /// 1. 当前军师已失效（阵亡/被俘/叛离势力/成为君主）时，先将其清除；
        /// 2. AI 势力：在军师空缺或出现智力更高的在籍人选时，自动重新任命；
        /// 3. 玩家势力：仅在军师空缺时自动补任，不覆盖玩家自己的选择。
        /// </summary>
        /// <param name="scenario">当前场景</param>
        public void CheckCounsellor(Scenario scenario)
        {
            // 第一步：校验当前军师是否仍然有效（存活、属于本势力、未被俘、且不是君主本人）
            if (mCounsellor != null &&
                (!mCounsellor.IsAlive || mCounsellor.BelongForce != this || mCounsellor.IsPrisoner || mCounsellor == mGovernor))
            {
                Sango.Log.Info($"{Name} 军师 {mCounsellor.Name} 已失效，撤销其军师职务");
                ChangeCounsellor(null);
            }

            // 君主之外没有可任军师的人选，无需继续处理
            if (PersonCount <= 1) return;

            // 第二步：遍历本势力在籍武将，寻找智力最高的军师候选（排除君主与俘虏）
            Person best = null;
            for (int i = 0; i < scenario.personSet.Count; ++i)
            {
                var c = scenario.personSet[i];
                if (c == null || !c.IsAlive || c.BelongForce != this || c.IsPrisoner || c == mGovernor) continue;

                if (best == null || c.Intelligence > best.Intelligence)
                    best = c;
            }

            if (best == null) return;

            // 第三步：按势力类型决定是否重新任命
            if (!IsPlayer)
            {
                // AI 势力：军师空缺，或候选人的智力严格高于现任军师时，更换为更好的人选
                if (mCounsellor == null || best.Intelligence > mCounsellor.Intelligence)
                {
                    Sango.Log.Info($"{Name} 任命 {best.Name}（智力 {best.Intelligence}）为军师");
                    ChangeCounsellor(best);
                }
            }
            else if (mCounsellor == null)
            {
                // 玩家势力：只在空缺时自动补任，避免覆盖玩家的军师安排
                Sango.Log.Info($"{Name} 军师空缺，自动任命 {best.Name}（智力 {best.Intelligence}）为军师");
                ChangeCounsellor(best);
            }
        }

        /// <summary>
        /// 更换军师
        /// <para>同步持久化字段 <see cref="Counsellor"/>（Id）与运行时引用 <see cref="mCounsellor"/>，
        /// 并广播 <see cref="GameEvent.OnForceChangeCounsellor"/> 事件（ForceChangeCounsellor 类剧情依赖它）。
        /// 与 EventEffectsForce / PersonStateSystem 的直接双赋值口径一致，调用方不要再手写双赋值。</para>
        /// </summary>
        /// <param name="dest">新军师（传 null 表示解任）</param>
        public void ChangeCounsellor(Person dest)
        {
            Person old = mCounsellor;
            Counsellor = dest != null ? dest.Id : 0;
            mCounsellor = dest;
            GameEvent.OnForceChangeCounsellor?.Invoke(this, old);
        }

        /// <summary>
        /// 更新有效的可创建物品类型
        /// </summary>
        public void UpdateValidCreatedItemTypes()
        {
            createdItemTypes.Clear();
            Scenario scenario = Scenario.Cur;

            // 【性能】原实现每次调用都 new 一个 Dictionary，再配 ForEach 闭包 + Values.ToArray()。
            // 本方法由 UpdateTurnInfo 在每个势力回合开始时调用，Profiler 里
            // Force.UpdateValidCreatedItemTypes 单帧 1.9 KB GC，全部来自
            // 字典构造/扩容（Dictionary.Resize → GC.Alloc 440/100/20 B）、闭包对象和那个临时数组。
            // 这里改为：复用同一个字典（Clear 保留容量，不再扩容）、直接遍历底层字典、
            // 逐个 Add 到目标列表。分组取 Id 最大者的规则与原实现完全一致。
            if (scenario == null || scenario.CommonData == null)
                return;

            Dictionary<int, ItemType> itemMap = itemTypeMapCache;
            itemMap.Clear();

            foreach (KeyValuePair<int, ItemType> kv in scenario.CommonData.ItemTypes.objects)
            {
                ItemType it = kv.Value;
                if (it == null || it.cost <= 0 || !it.IsValid(this))
                    continue;

                ItemType itemType;
                if (itemMap.TryGetValue(it.storeKind, out itemType))
                {
                    if (it.Id > itemType.Id)
                        itemMap[it.storeKind] = it;
                }
                else
                {
                    itemMap[it.storeKind] = it;
                }
            }

            // 等价于原来的 createdItemTypes.AddRange(itemMap.Values.ToArray())，省掉中间数组
            foreach (KeyValuePair<int, ItemType> kv in itemMap)
                createdItemTypes.Add(kv.Value);

            createdItemTypes.Sort(SangoObject.Compare);
        }

        /// <summary>
        /// <see cref="UpdateValidCreatedItemTypes"/> 的临时分组容器。
        ///
        /// 提成字段是为了复用容量：该方法每个势力回合都要跑一次，
        /// 若每次 new Dictionary，第一次写入就会触发 Resize 并分配数组
        /// （Profiler 中该函数的 GC 全部出在这里）。
        /// </summary>
        readonly Dictionary<int, ItemType> itemTypeMapCache = new Dictionary<int, ItemType>();


    }
}
