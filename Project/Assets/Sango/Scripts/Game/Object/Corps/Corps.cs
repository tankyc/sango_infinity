/*
 * 文件名：Corps.cs
 * 描述：军团类，管理游戏中的军团对象
 * 创建日期：2026-03-27
 * 最后修改：2026-03-27
 */

using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using UnityEngine;

using Sango.Core.Player;

namespace Sango.Core
{
    /// <summary>
    /// 军团类，管理游戏中的军团对象
    /// 军团是势力下的组织单位，包含多个城市和武将
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public class Corps : SangoObjectExtensionData
    {
        /// <summary>
        /// 获取对象类型
        /// </summary>
        public override SangoObjectType ObjectType { get { return SangoObjectType.Corps; } }

        /// <summary>
        /// 是否为玩家军团
        /// </summary>
        public virtual bool IsPlayer => BelongForce?.IsPlayer ?? false;

        /// <summary>
        /// 是否为玩家控制的
        /// </summary>
        public virtual bool IsPlayerControl => IsPlayer && IsCaptainCorps;

        public bool IsCaptainCorps => number == 1;

        /// <summary>
        /// 获取是否为当前的玩家势力
        /// </summary>
        public bool IsCurPlayer => BelongForce?.IsCurPlayer ?? false;

        /// <summary>
        /// AI是否完成行动
        /// </summary>
        public virtual bool AIFinished { get; set; }

        /// <summary>
        /// AI是否准备完成
        /// </summary>
        public virtual bool AIPrepared { get; set; }

        /// <summary>
        /// 军团编号文本（索引与军团编号一致，覆盖第1~第50军团）
        /// 编号文本最多保留两位汉字:两位以上编号省略中间的"十"（如编号23显示为"二三"），便于界面紧凑展示；
        /// 索引0为"零"占位（军团编号从1开始不使用），实际可用编号为1~50；
        /// 该数组长度同时决定CorpsSystem可新建军团的最大编号(numberTxt.Length - 1)
        /// </summary>
        public static readonly string[] numberTxt =
        {
            "零", "一", "二", "三", "四", "五", "六", "七", "八", "九", "十",
            "十一", "十二", "十三", "十四", "十五", "十六", "十七", "十八", "十九", "二十",
            "二一", "二二", "二三", "二四", "二五", "二六", "二七", "二八", "二九", "三十",
            "三一", "三二", "三三", "三四", "三五", "三六", "三七", "三八", "三九", "四十",
            "四一", "四二", "四三", "四四", "四五", "四六", "四七", "四八", "四九", "五十",
        };

        /// <summary>
        /// 军团名称（统一显示格式："编号.君主名字"，整段用军团颜色标注）。
        ///
        /// 【显示格式】形如 &lt;color=#RRGGBB&gt;1.曹操&lt;/color&gt;：
        ///   · 编号取 <see cref="number"/> 的阿拉伯数字（1~50）；
        ///   · 君主名字取所属势力君主（Force.mGovernor）的名字，不能用它的 ColorName，
        ///     否则内层 &lt;color&gt; 标签会覆盖外层军团颜色；
        ///   · 整段用本军团颜色 <see cref="Color"/> 转成 #RRGGBB 后包裹。
        /// </summary>
        public override string Name => BuildColoredName();

        /// <summary>
        /// 军团番号名（与 <see cref="Name"/> 同格式，供编辑器列表 / 排序列使用）。
        /// </summary>
        public string ForceNumberName => BuildColoredName();

        /// <summary>
        /// 带军团颜色的名称（与 <see cref="Name"/> 同格式，供对话框 / 消息文本使用）。
        /// </summary>
        public string ColorName => BuildColoredName();

        /// <summary>
        /// 生成带军团颜色的军团名："{编号}.{君主名字}"。
        ///
        /// 【颜色来源】从 <see cref="colors"/> 按编号取色，经 UnityEngine.ColorUtility.ToHtmlStringRGB
        /// 转成富文本需要的 #RRGGBB（忽略 Alpha 通道，与项目其它 ColorName 约定一致）。
        /// 【越界防护】编辑器里可能出现 number 为 0 或超出 1~50 的临时数据，
        /// 直接索引 colors[number - 1] 会抛异常，这里回退为白色，保证名称始终可读。
        /// 【空值防护】势力 / 君主尚未解析（OnScenarioPrepare 之前）时君主名为空，
        /// 只显示"编号."，不抛 NullReferenceException。
        /// </summary>
        /// <returns>形如 &lt;color=#00FFFF&gt;1.曹操&lt;/color&gt; 的富文本字符串</returns>
        string BuildColoredName()
        {
            // 取军团颜色对应的 #RRGGBB；编号越界时回退白色
            int colorIndex = number - 1;
            UnityEngine.Color corpsColor = colorIndex >= 0 && colorIndex < colors.Length
                ? colors[colorIndex]
                : UnityEngine.Color.white;
            string colorHex = "#" + UnityEngine.ColorUtility.ToHtmlStringRGB(corpsColor);

            // 君主名用纯文本 Name，不能用 ColorName（会嵌套 <color> 覆盖军团色）
            string governorName = BelongForce?.mGovernor?.Name ?? BelongForce?.Name ?? string.Empty;
            return $"<color={colorHex}>{number}.{governorName}</color>";
        }

        /// <summary>
        /// 所属势力
        /// </summary>
        [JsonProperty("BelongForce")]
        public int BelongForceId;

        public Force BelongForce;

        /// <summary>
        /// 军团长
        /// </summary>
        [JsonProperty]
        public int Comander;

        public Person mComander;

        /// <summary>
        /// 玩家手动指定的军团长 Id（0 = 未指定）。
        ///
        /// 【为什么需要它】<see cref="UpdateCommander"/> 是"每次调用都重新择优"：
        /// 只要玩家选的人不是「官阶最高 + 同官阶统率最高」，下一次任命被触发
        /// （跨军团入城 / 城换军团 / 年度巡检补缺）就会把他换掉 ——
        /// 玩家看到的就是"我改过都督，过一会儿又变回别人"。
        ///
        /// 【与原版的关系】原版 `district_appoint_totoku` 每次都取 `candidates.front()`
        /// （s11_sys_scen_district.cpp:161-170），并没有"锁定玩家任命"的概念，
        /// 因此本字段属于**原版无对应实现**的自主设计：只用来让玩家势力的任命能持久，
        /// AI 势力从不写入（恒为 0），行为与原版一致。
        /// 指定的武将一旦失效（阵亡 / 被俘 / 调离本军团），该标记会被自动清空；
        /// 若随后的自动推举成功，则把推举出的新都督重新写入本字段，
        /// 避免之后每次 needUpdateCommander 触发都重新择优（"一直重算都督"）。
        /// </summary>
        [JsonProperty]
        public int playerCommanderId;

        ///
        /// 对齐出处：
        /// <list type="bullet">
        /// <item>`GameAI::get_player_district_transport_dest`（s11_game_ai_kyoten_cmd_mil_transport.cpp:417-431）：
        ///       只读 `district->get_transport_dest_building_id()`，校验"活着 / 同势力 / 非自身"三条。</item>
        /// <item>`District::update()`（s11_scen_obj_district.cpp:49-55）：`transport_dest_building_ < 0`
        ///       且 `transport_dest_district_` 是合法军团编号时，解析为该军团都督所在据点。</item>
        /// </list>
        /// 回退顺序（与原版一致）：
        /// <list type="number">
        /// <item>玩家直接指定的据点（<see cref="transportDestBuildingId"/> = `transport_dest_building_`）；</item>
        /// <item>旧存档只记了军团编号时，目标军团都督所在据点（<see cref="TotokuServiceId"/>）。</item>
        /// </list>
        /// 原版**没有**"回退到中期目标城"的分支（`mid_objective_target` 与运输目的地是两个独立字段，
        /// s11_scen.h:1023 与 :1022），此处不再回退。
        /// </summary>
        /// <param name="scenario">场景对象</param>
        /// <returns>终点城 Id；未指定返回 -1</returns>
        public int GetTransportDestCityId(Scenario scenario)
        {
            // 原版 :422 —— transport_dest_building_ >= 0 直接用，不再看军团编号
            if (transportDestBuildingId > 0)
                return transportDestBuildingId;

            // 原版 s11_scen_obj_district.cpp:49-55 —— 只有 building < 0 时才解析军团编号
            if (transportDestDistrictNumber > 0 && scenario != null && scenario.corpsSet != null)
            {
                for (int i = 0; i < scenario.corpsSet.Count; i++)
                {
                    Corps destCorps = scenario.corpsSet[i];
                    if (destCorps == null || !destCorps.IsAlive)
                        continue;
                    if (destCorps.BelongForce != BelongForce)
                        continue;
                    if (destCorps.number != transportDestDistrictNumber)
                        continue;
                    int id = destCorps.TotokuServiceId;
                    if (id > 0)
                        return id;
                    break;
                }
            }

            // 原版无"回退到中期目标城"分支 —— 未指定就是未指定
            return -1;
        }

        /// <summary>
        /// 设置 / 取消"物资输送"目的地（据点）。
        ///
        /// 对齐出处：Open311 `District::set_setting(district_setting_t, bool, building_id_t)`
        /// （s11_scen_obj_district.cpp:224-229）：
        /// <code>
        /// set_setting(setting, set);
        /// if (setting == DistrictSetting_Transport)
        ///     set_transport_dest_building_id(set ? transport_dest_building_id : -1);
        /// </code>
        /// 原版把"运输开关"与"运输目的地"写成**一个原子操作**：
        /// 勾选运输 ⇒ `setting_[Transport] = true` 且目的地 = 指定据点；
        /// 取消运输 ⇒ `setting_[Transport] = false` 且目的地 = -1。
        /// 本项目必须同步 `appointSetting[Transport]` 与 `transportDestBuildingId`，
        /// 否则会出现"开关开着却没目的地"（军团运输空转）或"有目的地但开关是关的"（永不发车）。
        /// </summary>
        /// <param name="buildingId">目标据点 Id；传 -1 表示取消运输</param>
        public void SetTransportDest(int buildingId)
        {
            // 与 Init 的扩容口径保持一致：长度不足时保留已有项，不要整体清零
            if (appointSetting == null)
            {
                appointSetting = new int[(int)AppointContentType.Max];
            }
            else if (appointSetting.Length < (int)AppointContentType.Max)
            {
                int[] grown = new int[(int)AppointContentType.Max];
                for (int i = 0; i < appointSetting.Length; i++)
                    grown[i] = appointSetting[i];
                appointSetting = grown;
            }

            bool enable = buildingId > 0;

            // 与"目标军团"互斥：原版新存档只写 transport_dest_building_
            // （s11_scen_obj_district.cpp:359-368 —— major_version >= 1 时只读 int16 据点，
            //   transport_dest_district_ 仅旧存档分支才会出现），故清空军团编号。
            transportDestDistrictNumber = -1;
            transportDestBuildingId = enable ? buildingId : -1;
            appointSetting[(int)AppointContentType.Transport] = enable ? 1 : 0;
        }

        /// <summary>
        /// 都督（军团长）所在据点 Id（-1 = 都督不在任何据点）。
        ///
        /// 对齐出处：Open311 `District::get_totoku_service_id()`（s11_scen_obj_district.cpp:116-122）——
        /// 原版它是 `totoku_` 的**派生量**，不单独存字段。
        /// 消费者：
        ///   · 跨军团物资输送的目标据点（`district.cpp:50-55`）
        ///   · 军团合并时成员的落位据点（`s11_sys_scen_district.cpp:120-128`）
        /// </summary>
        public int TotokuServiceId
        {
            get
            {
                Person comander = mComander;
                if (comander == null || !comander.IsAlive)
                    return -1;
                City city = comander.BelongCity ?? comander.CurrentCity;
                return city != null ? city.Id : -1;
            }
        }

        /// <summary>
        /// 军团番号
        /// </summary>
        [JsonProperty]
        public int number;

        /// <summary>
        /// 中期目标类型
        /// </summary>
        [JsonProperty] public int mid_objective;

        /// <summary>
        /// 中期目标
        /// </summary>
        [JsonProperty] public int mid_objective_target;

        /// <summary>
        /// 本军团"出击据点"：辖下离攻略目标最近的那座城。
        ///
        /// 对齐出处：Open311 `s11_game_ai_district.cpp:143-159` 的 `outpost_` ——
        /// 玩家子军团在"都市攻略"方针下，从离目标最近的据点出兵。
        /// -1 表示未指定。
        /// </summary>
        [JsonProperty] public int districtTargetCityId = -1;

        /// <summary>
        /// 本军团"运输源据点"：辖下有富余资源的那座城。
        ///
        /// 对齐出处：Open311 `s11_game_ai_district.cpp:160-209` 的 `transport_src_`。
        /// -1 表示未指定。
        /// </summary>
        [JsonProperty] public int districtTransportSrcId = -1;

        /// <summary>
        /// 玩家指定的"运输终点据点"。
        ///
        /// 对齐出处：Open311 `District::transport_dest_building_`（s11_scen.h:1023）
        /// 与 `get_transport_dest_building_id()`（:957）。
        /// 原版这是玩家在军团设置里单独指定的一项，军团 AI 据此挑运输源；
        /// 与 `mid_objective_target`（中期目标城）是两个独立字段，不能互相顶替。
        /// -1 表示未指定。
        /// </summary>
        [JsonProperty] public int transportDestBuildingId = -1;

        /// <summary>
        /// 玩家指定的"运输终点军团编号"（跨军团定向补给）。
        ///
        /// 对齐出处：Open311 `District::transport_dest_district_`（s11_scen.h:1024）
        /// 与 `get_transport_dest_district_number()`（:959）。
        /// -1 表示未指定（只按据点走）。
        /// </summary>
        [JsonProperty] public int transportDestDistrictNumber = -1;

        // 【已合并】原 `policy` / `policy_target` 两个字段删除。
        // 它们与 `appoint` / `appoint_target` 是同一份数据的两套命名：
        //   · 全工程没有任何代码读 `policy`（只有 Force.CreateCorps 做过一次复制）；
        //   · 界面上玩家设的"攻略某势力 / 攻占某城"实际写的是 `appoint`。
        // 因此统一以 `appoint` 为准，避免"能设不生效"的静默失效。

        /// <summary>
        /// 委任（军团方针），取值见 <see cref="AppointType"/>。
        ///
        /// 【与原版的关系】语义上对应 Open311 的 `DistrictPolicyEnum`（s11_enum_scen.h:197-206），
        /// 但**编号不对应**，不能把原版数值直接写进来：
        ///   原版 0 = 势力攻略 / 1 = 地方攻略 / 2 = 州攻略 / 3 = 都市攻略 / 4 = 守备 / 5 = 护帝；
        ///   本项目 0 = 无方针 / 1 = 攻略势力 / 2 = 攻略都市 / 3 = 委任。
        /// 原版的地方攻略 / 州攻略 / 守备 / 护帝四种方针本项目暂未实现。
        /// </summary>
        [JsonProperty] public int appoint;

        /// <summary>
        /// 委任目标,攻略势力为势力ID, 攻占城池为城池ID
        /// </summary>
        [JsonProperty] public int appoint_target;

        /// <summary>
        /// 军团方针（单选），存于 <see cref="appoint"/>。
        ///
        /// 【实际生效范围】目前只有两个分支会影响 AI 行为：
        ///   · <see cref="OccupyCity"/>：CropsAIDistrict 用它选"出击据点"，
        ///     且 CityAI 攻城时只考虑该目标城；
        ///   · <see cref="DestroyForce"/>：CityAI 攻城时只考虑目标势力的城。
        /// <see cref="Auto"/> 与 <see cref="None"/> 当前没有行为差异，都按"不设限"处理
        /// （新建军团默认 Auto，对齐 Open311 exec_district_new_command 的默认分支）。
        /// </summary>
        public enum AppointType : int
        {
            /// <summary>无方针：不指定攻略目标。</summary>
            None = 0,

            /// <summary>攻略势力：<see cref="appoint_target"/> 存势力 Id。</summary>
            DestroyForce,

            /// <summary>攻略都市：<see cref="appoint_target"/> 存城池 Id。</summary>
            OccupyCity,

            /// <summary>委任：交给 AI 自行决定，不需要目标（新建军团默认值）。</summary>
            Auto,
        }

        /// <summary>
        /// 军团"委任内容"开关的下标枚举。
        ///
        /// 【存储形态】<see cref="appointSetting"/> 是 int 数组，**一项一个 int**（不是位掩码），
        /// 取值只有 0 / 1；因此本枚举的值是数组下标，必须与 <see cref="Max"/> 同步增删。
        /// 原版 `District::setting_` 是 `bitset4&lt;DistrictSetting_Max&gt;`（一个 bit 一位），
        /// 本项目刻意不用位掩码，避免"加一项就撞位号"的隐性错乱。
        ///
        /// 【取值方向 · 逐项不同，务必看每项注释】
        ///   多数项（生产 / 储蓄兵粮 / 充实士兵 / 人材 / 攻击 / 建造 / 运输 / 港关驻军）：
        ///     0 = 重视或允许（默认），1 = 轻视或禁止（关闭）。
        ///     与原版 `has_setting()` 的 true = 开启**方向相反**（原版存 1 才是开启）。
        ///   例外两项：
        ///     · <see cref="ConserveGold"/>：0 = 轻视储金，1 = 重视储金（与原版同向）。
        ///     · <see cref="Transport"/>：0 = 不输送，1 = 启用输送（与原版同向）。
        /// 默认全 0 = 全部"重视 / 允许 / 不输送"，语义等价原版默认前 11 位为 true。
        /// </summary>
        public enum AppointContentType : int
        {
            /// <summary>枪生产：0 = 重视（允许），1 = 轻视。原版 DistrictSetting_ProduceSpears（位 5）。</summary>
            MakeItem_Spear = 0,

            /// <summary>戟生产：0 = 重视，1 = 轻视。原版 DistrictSetting_ProducePikes（位 6）。</summary>
            MakeItem_Halberd,

            /// <summary>弩生产：0 = 重视，1 = 轻视。原版 DistrictSetting_ProduceBows（位 4）。</summary>
            MakeItem_Crossbow,

            /// <summary>军马生产：0 = 重视，1 = 轻视。原版 DistrictSetting_ProduceHorses（位 3）。</summary>
            MakeItem_Horse,

            /// <summary>兵器生产：0 = 重视，1 = 轻视。原版 DistrictSetting_ProduceWeaponry（位 8）。</summary>
            MakeItem_Machine,

            /// <summary>舰船生产：0 = 重视，1 = 轻视。原版 DistrictSetting_ProduceVessels（位 7）。</summary>
            MakeItem_Boat,

            /// <summary>
            /// 储蓄资金：0 = 轻视储金，1 = 重视储金（目标金 ×2）。
            ///
            /// 原版 DistrictSetting_ConserveGold（s11_enum_scen.h:225，位 0）—— 方向与原版一致（1 = 重视）。
            /// 【历史命名】旧名 `Donot_Store_Gold`（字面"不储金"）与实际语义相反，已改名纠正。
            /// </summary>
            ConserveGold,

            /// <summary>
            /// 储蓄兵粮：0 = 重视，1 = 轻视（粮食目标封顶）。
            ///
            /// 原版 DistrictSetting_ConserveFood（s11_enum_scen.h:226，位 1）—— **方向与原版相反**（原版 1 = 重视）。
            /// 【历史命名】旧名 `Store_Foood`（多打一个 o 的拼写错误），已纠正。
            /// </summary>
            Store_Food,

            /// <summary>
            /// 充实士兵：0 = 重视，1 = 轻视（兵力目标封顶、不建兵舍）。
            ///
            /// 原版 DistrictSetting_GatherTroops（s11_enum_scen.h:227，位 2）—— 方向与原版相反。
            /// </summary>
            Store_Troops,

            /// <summary>
            /// 人材：0 = 允许（搜索 / 登用），1 = 禁止。
            ///
            /// 原版 DistrictSetting_Personnel（s11_enum_scen.h:234，位 9）—— 方向与原版相反。
            /// </summary>
            Person,

            /// <summary>
            /// 攻击：0 = 允许（主动出击），1 = 禁止。
            ///
            /// 原版 DistrictSetting_Attack（s11_enum_scen.h:235，位 10）—— 方向与原版相反。
            /// </summary>
            Attack,

            /// <summary>
            /// 物资输送开关：0 = 禁止，1 = 允许。
            ///
            /// 等价原版 `setting_[DistrictSetting_Transport]`（s11_scen.h:1025，位 11）—— 方向与原版一致。
            /// **目的地不在本项**，而在 <see cref="transportDestBuildingId"/>
            /// （原版 `transport_dest_building_`，s11_scen.h:1023）；
            /// 两者必须由 <see cref="SetTransportDest"/> 原子写入
            /// （原版 `District::set_setting`，s11_scen_obj_district.cpp:224-229）。
            /// </summary>
            Transport,

            /// <summary>
            /// 建造控制：0 = 允许建造 / 拆除，1 = 禁止（既不建也不拆）。
            /// 原版无对应位（本项目新增），约束范围见 CityAI.AIBuilding / AIDestroy。
            /// </summary>
            Build,

            /// <summary>
            /// 禁止运输：0 = 允许，1 = 禁止据点级 / 军团级运输队发车。
            /// 原版无对应位（本项目新增），与 <see cref="Transport"/> 是两个独立开关：
            /// 本项是"总闸"，勾选后即使 Transport 仍存着目的地也不再发车。
            /// </summary>
            TransportDisable,

            /// <summary>
            /// 港关驻军：0 = 开（允许 AI 人才调度把武将调动到港 / 关），1 = 关（禁止）。
            /// 只对玩家势力的军团有意义 —— 非玩家（AI）势力以势力为边界调度，不受军团委任约束。
            /// 关闭后由 DeploymentSolver / DeploymentExecutor 共同保证"不为港关编制驻军岗位、也不向港关调人"。
            /// </summary>
            PortGateGarrison,

            /// <summary>
            /// 增援：0 = 允许（默认），1 = 禁止。
            /// 与 <see cref="Attack"/> 独立：关闭后不再执行派兵支援、前线支援物资、
            /// 跨城/同盟增援、跨城驱逐求援与外交援军，并召回在外的增援部队。
            /// </summary>
            Reinforce,

            /// <summary>
            /// 枚举项总数（同时作为 appointSetting 数组长度）。
            ///
            /// 用"最后一项 + 1"推导，新增委任项时只要把新项插到 <see cref="Reinforce"/> 之前，
            /// Max 会自动跟随，避免手改漏改导致数组短一截（旧实现硬编码 15）。
            /// </summary>
            Max = Reinforce + 1
        }

        /// <summary>
        /// 政策内容
        /// </summary>
        [JsonProperty] public int[] appointSetting;

        /// <summary>
        /// 行动力点数。
        ///
        /// 【AI 无限行动力】剧本参数 <see cref="ScenarioVariables.aiInfiniteActionPoint"/> 开启时，
        /// 电脑势力的军团读取值直接给足（<see cref="InfiniteActionPointValue"/>），
        /// 所有 <c>ActionPoint &lt; cost</c> 的门禁自动放行，且 <see cref="ReduceActionPoint"/> 不扣。
        /// 真实值仍保存在 <c>actionPoint</c> 里，玩家取消勾选后立即恢复（JSON 键名仍是 ActionPoint）。
        /// </summary>
        [JsonProperty]
        public int ActionPoint
        {
            get => IsInfiniteActionPoint ? InfiniteActionPointValue : actionPoint;
            set => actionPoint = value;
        }

        /// <summary>行动力的真实存储值（存档键名仍是 <c>ActionPoint</c>，不受本次改动影响）</summary>
        private int actionPoint;

        /// <summary>"无限行动力"档位下对外给出的行动力读数（足够覆盖任意单回合命令消耗）</summary>
        public const int InfiniteActionPointValue = 999999;

        /// <summary>
        /// 是否享受"AI 无限行动力"：剧本参数开启，且该军团**不属于玩家势力**。
        ///
        /// 【为什么排除整个玩家势力】该开关的定位是"只补贴电脑"：
        ///   · 玩家直辖军团（<see cref="IsPlayerControl"/>，即第一军团）本来就是玩家自己算账；
        ///   · 玩家势力下的委任军团（number &gt; 1）虽然交给 AI 执行，但产出归玩家、
        ///     指令目标由玩家设定，若也享受无限行动力，玩家只需多切几个委任军团
        ///     即可绕过行动力限制，等于让作弊开关反向作用到玩家身上。
        /// 因此判定改为 <see cref="IsPlayer"/>：玩家势力下的所有军团一律走真实行动力。
        /// 【不包含】武将"每人每回合一次行动"（Person.ActionOver）—— 那是行动次数，放开会死循环。
        /// </summary>
        public bool IsInfiniteActionPoint
        {
            get
            {
                // 玩家势力：第一军团与委任军团都不享受，行动力照常计算与扣减
                if (IsPlayer)
                    return false;
                Scenario scenario = Scenario.Cur;
                return scenario != null && scenario.Variables != null && scenario.Variables.aiInfiniteActionPoint;
            }
        }

        /// <summary>
        /// 工作计数
        /// </summary>
        [JsonProperty]
        public Dictionary<int, int> jobCounter = new Dictionary<int, int>();


        public override void OnScenarioPrepare(Scenario scenario)
        {
            if (BelongForceId > 0)
                BelongForce = scenario.forceSet.Get(BelongForceId);
            if(Comander > 0)
                mComander = scenario.personSet.Get(Comander);
        }

        public override void OnScenarioSave(Scenario scenario)
        {
            BelongForceId = BelongForce?.Id ?? 0;
            Comander = mComander?.Id ?? 0;
        }

        /// <summary>
        /// 获取工作计数
        /// </summary>
        /// <param name="jobId">工作ID</param>
        /// <returns>工作计数</returns>
        public int GetJobCounter(int jobId)
        {
            if (jobCounter.TryGetValue(jobId, out var job))
            {
                return job;
            }
            else
            {
                return 0;
            }
        }

        /// <summary>
        /// 增加工作计数
        /// </summary>
        /// <param name="jobId">工作ID</param>
        /// <returns>增加后的工作计数</returns>
        public int AddJobCounter(int jobId)
        {
            if (jobCounter.TryGetValue(jobId, out var job))
            {
                job++;
                jobCounter[jobId] = job;
                return job;
            }
            else
            {
                jobCounter.Add(jobId, 1);
                return 1;
            }
        }

        /// <summary>
        /// 创建时候的缓存城市列表
        /// </summary>
        public List<City> inti_cities;

        /// <summary>
        /// 军团颜色表（共50个,依次对应第1~第50军团,索引=number-1）
        /// 前11个保留原有配置以兼容既有显示,其余39个由CreateCorpsColors算法填充,
        /// 任意两个颜色均不相同且辨识度较高
        /// </summary>
        static readonly Color[] colors = CreateCorpsColors();

        /// <summary>
        /// 生成50个高辨识度军团颜色
        /// 设计说明:
        /// 1. 第1~第11军团保留原有颜色,保证既有存档与显示不变化;
        /// 2. 第12~第50军团按黄金角(≈222.5°)在色环上均匀取色,相邻编号色相差大、整体色相不扎堆,
        ///    同时明度按编号每3个一组递减(0.95/0.73/0.51),即使色相接近也能靠明暗拉开辨识度;
        /// 3. 饱和度统一为0.9,保证颜色鲜艳清晰
        /// </summary>
        static Color[] CreateCorpsColors()
        {
            Color[] result = new Color[50];
            // 前11个颜色沿用历史配置,保持旧版本显示习惯
            Color[] legacy = new Color[]
            {
                Color.cyan,
                Color.red * 0.8f,
                Color.yellow * 0.8f,
                Color.green * 0.8f,
                Color.blue * 0.8f,
                Color.gray,
                Color.magenta * 0.8f,
                Color.black,
                Color.green * 0.3f,
                Color.red * 0.3f,
                Color.cyan * 0.5f,
            };
            for (int i = 0; i < legacy.Length; i++)
                result[i] = legacy[i];

            // 第12~第50军团(共39个)用黄金角填充
            int legacyCount = legacy.Length;
            for (int i = legacyCount; i < result.Length; i++)
            {
                // 起始色相0.58避开前11色的红黄绿青蓝品红主色区域,后续按黄金比例步进
                float hue = (0.58f + (i - legacyCount) * 0.618033988749895f) % 1f;
                // 明度按编号分组递减,保证任意两个编号都可区分
                float value = 0.95f - ((i - legacyCount) % 3) * 0.22f;
                float saturation = 0.9f;
                result[i] = Color.HSVToRGB(hue, saturation, value);
            }
            return result;
        }

        public Color Color => colors[number - 1];

        /// <summary>
        /// 番号
        /// </summary>
        public int Index => number;

        public City TargetCity { get; set; }
        public Force TargetForce { get; set; }


        public Queue<System.Func<Corps, Scenario, bool>> AICommandQueue = new Queue<Func<Corps, Scenario, bool>>();


        public Corps()
        {
            // 全 0 = 全部"允许"（含港关驻军默认开），长度跟随 AppointContentType.Max
            appointSetting = new int[(int)AppointContentType.Max];
        }

        public override void Init(Scenario scenario)
        {
            if (appointSetting == null)
            {
                appointSetting = new int[(int)AppointContentType.Max];
            }
            else if (appointSetting.Length < (int)AppointContentType.Max)
            {
                // 枚举新增项后，老存档里只有旧长度的数组：这里**扩容并保留玩家已有设置**，
                // 新增项留作 0（默认值）。整体重置会把玩家辛苦调好的委任方案清零。
                int[] grown = new int[(int)AppointContentType.Max];
                for (int i = 0; i < appointSetting.Length; i++)
                    grown[i] = appointSetting[i];
                appointSetting = grown;
            }
            MigrateLegacyTransportSetting(scenario);
            PrepareCityInfo();
        }

        /// <summary>
        /// 旧存档兼容：把"运输开关位里存着城池 Id"的脏数据迁移到 <see cref="transportDestBuildingId"/>。
        ///
        /// 背景：此前界面把玩家选的运输目标城直接写进 `appointSetting[Transport]`
        /// （城池 Id 覆盖了 0/1 开关），而军团侧按 `== 1` 判定开关，
        /// 导致"选了城 = 运输被关掉"。
        /// 原版这两者本来就是两个字段：
        /// `setting_[DistrictSetting_Transport]`（s11_scen.h:1025）与
        /// `transport_dest_building_`（s11_scen.h:1023），
        /// 并由 `District::set_setting`（s11_scen_obj_district.cpp:224-229）保证同步。
        /// 这里按原版结构归一：开关归 0/1，目的地归据点 Id。
        /// </summary>
        void MigrateLegacyTransportSetting(Scenario scenario)
        {
            int index = (int)AppointContentType.Transport;
            if (index < 0 || index >= appointSetting.Length)
                return;

            int value = appointSetting[index];
            // 0 = 未启用运输，是合法状态
            if (value <= 0)
                return;

            // 已有明确目的地（新数据）：开关位归一为 1 即可
            if (transportDestBuildingId > 0 || transportDestDistrictNumber > 0)
            {
                appointSetting[index] = 1;
                return;
            }

            // 无目的地却带着值 ⇒ 旧版把城池 Id 写进了开关位（含 1 号城，见下）。
            //
            // 【value >= 1 一律按城池 Id 迁移】依据：CorpsAIDistrict 的运输段注释记录了
            // "军团侧按 == 1 判定开关，导致选了城反而关掉"，反推旧 UI 写进这个位的就是城池 Id；
            // 而旧界面只有选完城才会写值，不存在"只开开关不选城"的旧数据。
            // 因此 value == 1 同样表示"选了 1 号城"，不能当成空开关丢掉（会丢目的地）。
            //
            // 【必须校验城池是否存在】旧存档可能来自别的剧本或已损坏，
            // 指向不存在的城的运输开关只会让 CorpsAIDistrict 每回合空解析一次；
            // 这里查不到就归 0（关掉），而不是留一个开着却没目的地的开关。
            City dest = scenario != null && scenario.citySet != null
                ? scenario.citySet.Get(value) : null;
            if (dest != null)
            {
                transportDestBuildingId = value;
                appointSetting[index] = 1;
            }
            else
            {
                transportDestBuildingId = -1;
                appointSetting[index] = 0;
            }
        }

        /// <summary>
        /// 读取某个委任项的开关值。
        /// </summary>
        /// <param name="policyContentType">委任项</param>
        /// <returns>0 / 1；数组尚未建立、或索引超出当前数组长度时返回 0（按"重视 / 允许"处理）</returns>
        public int GetAppointValue(AppointContentType policyContentType)
        {
            int index = (int)policyContentType;
            // 【边界保护】枚举新增项后若 Max 未同步、或旧存档数组尚未扩容，
            // 直接下标访问会抛 IndexOutOfRange；这里统一按默认值 0 处理。
            if (appointSetting == null || index < 0 || index >= appointSetting.Length)
                return 0;
            return appointSetting[index];
        }

        public bool CheckTargetIsAppointTarget(Force force)
        {
            if (appoint == (int)AppointType.DestroyForce)
                return appoint_target == force.Id;
            return true;
        }

        public bool CheckTargetIsAppointTarget(City city)
        {
            if (city.BelongForce == null) return true;
            if (appoint == (int)AppointType.OccupyCity)
                return appoint_target == city.Id;
            else if (appoint == (int)AppointType.DestroyForce)
                return appoint_target == city.BelongForce.Id;
            return true;
        }

        public override bool OnForceTurnStart(Scenario scenario)
        {
            jobCounter.Clear();
            AIFinished = false;
            AIPrepared = false;
            AddActionPoint(scenario);
            ActionOver = false;

            // 城市部队名单（allTroops / allAttackTroops）是运行期缓存、不存档：
            // 每回合按部队池重建一次，漏删 / 漏加的病态数据最多存活一回合。
            // 口径见 City.RebuildTroopLists。
            ForEachCity(city => city.RebuildTroopLists());

            PrepareCityInfo();
            if (needUpdateCommander)
                UpdateCommander();


            // 【已移除】玩家势力的资源调度 / 人才部署兜底已删除（原本在此处补跑
            // ResourceDispatcher.RunPlayerCorps 与 DeploymentShadow.RunPlayerCorps）。
            // 玩家下属军团的调度走与 AI 势力完全相同的一条路：
            // Corps.AIPrepare → CorpsAI.AIDistrictPrepare → AIDistrictCommand
            //   → City.DoOutpostAI → 原版据点命令队列（move / summon / transport / support 等）。
            return true;
        }

        public int cityCount;
        public int personCount;
        public int gold;
        public int troops;
        public int food;
        bool needUpdateCommander = false;
        public void UpdateWhenCityChange()
        {
            PrepareCityInfo();
            // 不能解散第一军团
            if (cityCount == 0 && number > 1)
            {
                BelongForce.DeleteCorps(this);
            }
        }

        public void CheckValid()
        {
            PrepareCityInfo();
            if(personCount == 0 && number > 1)
            {
                BelongForce.DeleteCorps(this);
            }
        }

        public void PrepareCityInfo()
        {
            cityCount = 0;
            personCount = 0;
            gold = 0;
            troops = 0;
            food = 0;
            ForEachCity(x =>
            {
                cityCount++;
                personCount += x.allPersons.Count;
                gold += x.gold;
                troops += x.troops;
                food += x.food;
            });
        }

        public void AddActionPoint(Scenario scenario)
        {
            /*
                每回合新增行动力=（君主参数+城市参数+武将参数）* 军师参数

                君主参数=40*【0.65+0.025*（能力参数-6）】
                上式中的“能力参数”为君主“统率”和“魅力”两个属性中数值较高者，然后再除以5所得的数值。这个数值取整，非四舍五入。
                另外，（能力参数-6）最小取0，不能取负数。
                比如某君主统率78，魅力99，则这个值首选选取统率和魅力两项中较高的魅力值99，然后除以5，得19.8。然后取整，得19。
                
                城市参数=10*（拥有城数的数量-1）
                也就是说，每多拥有一个城池，这个参数就多10点。
                不过需要注意的是，只有一个城池的时候，这个数值是0。而拥有6个城池的时候，达到最大值的50上限。
             
                武将参数=拥有最多所属武将数的前6个城池、港口、关卡的武将数之和
                不过，每个据点最多只计算10个，超出不计。
                比如，你只有一个城，城里有15个武将，那也只按10个计算。
                还有一点需要注意的是，必须占领所在地的主城才可以计算该参数。仅仅占领了该城附属的港口和关卡是没用的。
                比如，你没有打下来洛阳，但是打下了虎牢关，那虎牢关中的武将是不计人数的。
                另外就是武将只计算人头，和他本身的身份、属性等等都没有关系。也就是说，刘备和刘禅，在凑人头方面，没有区别。
                武将参数上限为60，即60个武将理论上有可能达到最大行动力。

                军师参数
                根据计算公式也可以看出来，军师参数是一项非常重要的参数，因为前面全是相加，到这里变成了相乘。
                军师参数=1.2-0.01*（50-智力参数）
                其中，智力参数=军师智力/2，取整，同样的，不四舍五入。
                如果没有军师的时候，军师参数取1。
                可以看到，上式中，军师的智力越高，军师参数的数值就越大。当军师智力达到100时，军师参数有最大值1.2。
                而军师的智力≤60的时候，军师参数反而小于了没有军师的1，这时候，不要军师就对了，反正一个60智力的军师，说话能靠谱才怪了。
             */

            // ============ 行动力回复公式：严格对齐 charge_district_action_point ============
            // 出处：s11_game.cpp:1252-1284。
            //
            // 原版公式（逐项对应）：
            //   n  = max(都督统率, 都督魅力) / 5            // 0..20
            //   if (n < 6) n = 6;                          // 下限 6
            //   city_ap = min(城池数, 6) * 10              // 0..60
            //   n  = n + city_ap + 10 + min(city_ap, 武将数)
            //   if (有军师) n = ((军师智力 - 60) / 2 + 100) * n / 100
            //   n += 符节台数 * 5
            //
            // 【与本项目旧实现的差异（均已修正）】
            //   · 都督项：旧版用 `40 * (0.65 + 0.025 * max(0, 统率魅力/5 - 6))`，
            //     数值约为原版的 2 倍（统率 100 时原版 20、旧版 40）；
            //   · 城池项：旧版 `10 * (城池数 - 1)`，比原版**少 10**（原版第 1 座城就计入）；
            //   · 固定基数 +10：旧版完全没有；
            //   · 武将项：旧版是"前 6 城各自 min(10, 人数) 之和"，
            //     原版是 `min(城池项, 武将总数)` —— 语义不同，城池少的军团会虚高。
            List<City> cities = new List<City>();
            int cityCount = 0;
            int totalPersonCount = 0;
            BelongForce.ForEachCityBase((c) =>
            {
                if (c.BelongCity != null && c.BelongCity.BelongForce != BelongForce)
                    return;

                if (c.IsCity()) cityCount++;

                if (c.BelongCorps == this)
                {
                    cities.Add(c);
                    // 【口径】allPersons 是"本据点在职武将名册"：出任务、随部队出征、城内待命都计入，
                    // 在野（wildPersons）与俘虏（captiveList）不在其中 —— 与原版
                    // get_building_member_list(building, { Mibun_Kunshu, Mibun_Totoku, Mibun_Taishu, Mibun_Ippan })
                    // （s11_scen_obj_district.cpp:299）只统计在职四类身份的语义一致。
                    totalPersonCount += c.allPersons != null ? c.allPersons.Count : 0;
                }
            });

            // ① 都督项：max(统率, 魅力) / 5，下限 6
            //
            // 【取的是军团都督，不是势力君主】原版 s11_game.cpp:1255 `Person* totoku = get_person(self->get_totoku_id())`，
            // 每个军团（district）按**自己的都督**算，只有第 1 军团由君主亲领时才等于君主。
            // 本项目对应 Corps.mComander（CityStateSystem.AppointTotoku 对齐 district_appoint_totoku）。
            //
            // 【第 1 军团的代行】本项目 UpdateCommander 对 IsCaptainCorps 直接 return（Corps.cs:1175），
            // 主军团的 mComander 常态为 null —— 而原版 district 1 的 totoku 就是君主本人
            // （ForceAICommand.cs:449-450 已按"1 号退化为君主代行"处理）。
            // 因此这里在主军团、都督字段为空时回落到势力君主，语义等价于原版 district 1 由君主直辖。
            Person totoku = mComander;
            if (totoku == null && IsCaptainCorps)
                totoku = BelongForce != null ? BelongForce.mGovernor : null;

            if (totoku == null || !totoku.IsAlive || totoku.IsDead)
            {
                // 原版 s11_game.cpp:1256-1260：都督无效时行动力归零并**直接返回**，
                // 不再进入城市 / 武将 / 军师 / 符节台任何一项的计算。
                // 同时这也是原实现 `BelongForce.mGovernor.Command` 的空引用防护。
                actionPoint = 0;
                if (IsPlayerControl && BelongForce == Scenario.Cur.CurRunForce)
                    GameEvent.OnCorpsActionPointChange?.Invoke(this);
                return;
            }

            int n = System.Math.Max(totoku.Command, totoku.Glamour) / 5;
            if (n < 6)
                n = 6;

            // ② 城池项 + 固定基数 + 武将项
            int cityAp = System.Math.Min(cityCount, 6) * 10;
            n = n + cityAp + 10 + System.Math.Min(cityAp, totalPersonCount);

            // ③ 军师系数：((智力 - 60) / 2 + 100) 百分比
            if (BelongForce.mCounsellor != null)
                n = ((BelongForce.mCounsellor.Intelligence - 60) / 2 + 100) * n / 100;

            // ④ 符节台：每座 +5（不参与军师系数，与原版一致）
            int tallyOfficeCount = 0;
            for (int i = 0; i < cities.Count; i++)
            {
                City c = cities[i];
                if (c == null || c.allBuildings == null)
                    continue;
                for (int j = 0; j < c.allBuildings.Count; j++)
                {
                    Building b = c.allBuildings[j];
                    if (b == null || !b.IsAlive || b.BuildingType == null)
                        continue;
                    // kind 41 = 符节台（BuildingKindType.SpBuilding1）
                    if (b.BuildingType.kind == (int)BuildingKindType.SpBuilding1 && b.isComplate)
                        tallyOfficeCount++;
                }
            }
            n = n + tallyOfficeCount * 5;

            // 上限与倍率统一取本次剧本参数，避免 Scenario.Cur 与传入 scenario 不一致时口径错位。
            int actionPointLimit = scenario.Variables != null ? scenario.Variables.ActionPointLimit : 0;
            float actionPointFactor = scenario.Variables != null ? scenario.Variables.ActionPointFactor : 1f;

            if (IsInfiniteActionPoint)
            {
                // 【AI 无限行动力】外部读数由 getter 给足，这里把真实值维持在正常满值，
                // 玩家取消勾选后不会残留下 999999，也不会变成 0。
                actionPoint = actionPointLimit;
            }
            else
            {
                ActionPoint = System.Math.Min(actionPointLimit,
                    ActionPoint + (int)(n * actionPointFactor));
                ActionPoint = System.Math.Max(0, ActionPoint);
            }


            if (IsPlayerControl && BelongForce == Scenario.Cur.CurRunForce)
            {
                GameEvent.OnCorpsActionPointChange?.Invoke(this);
            }

        }

        public void ReduceActionPoint(int v)
        {
            // 【据点 AI 记账钩子】
            // 据点命令队列（CityAIOutpost.OutpostCommand）需要知道"这条命令到底执行了没有"，
            // 才能像原版那样 action_point_ -= cost（见 s11_game_ai_kyoten_cmd.cpp:143 等）。
            // 本项目所有据点指令最终都会走 City 的 JobXxx → 本方法，
            // 因此在这里统一标记，避免在 20 多处 JobXxx 调用点逐个埋点。
            // 判定条件限定"正在跑据点 AI 的那个军团"，玩家手动下指令不会误触发。
            if (OutpostRuntime.corps == this && OutpostRuntime.force == BelongForce)
                OutpostRuntime.MarkExecuted();

            // 【AI 无限行动力】不扣减；上面的记账钩子必须保留（它决定据点 AP 的补扣与队列推进）
            if (IsInfiniteActionPoint)
                return;

            ActionPoint -= v;
            ActionPoint = System.Math.Max(0, ActionPoint);
            if (IsPlayer && BelongForce == Scenario.Cur.CurRunForce)
            {
                GameEvent.OnCorpsActionPointChange?.Invoke(this);
            }
        }

        //public City Add(City city)
        //{
        //    allCities.Add(BelongForceId.Add(city));
        //    return city;
        //}
        //public Person Add(Person person)
        //{
        //    allPersons.Add(BelongForceId.Add(person));
        //    return person;
        //}
        //public Troop Add(Troop troops)
        //{
        //    allTroops.Add(BelongForceId.Add(troops));
        //    return troops;
        //}
        //public Building Add(Building building)
        //{
        //    allBuildings.Add(BelongForceId.Add(building));
        //    return building;
        //}
        //public City Remove(City city)
        //{
        //    allCities.Remove(BelongForceId.Remove(city));
        //    return city;
        //}
        //public Person Remove(Person person)
        //{
        //    allPersons.Remove(BelongForceId.Remove(person));
        //    return person;
        //}
        //public Troop Remove(Troop troops)
        //{
        //    allTroops.Remove(BelongForceId.Remove(troops));
        //    return troops;
        //}
        //public Building Remove(Building building)
        //{
        //    allBuildings.Remove(BelongForceId.Remove(building));
        //    return building;
        //}

        public override bool Run(Scenario scenario)
        {
            if (ActionOver)
                return true;

            // 主军团永远不是委任军团,除此之外全是委任军团。
            //
            // 【为什么用 IsPlayerControl 而不是 mComander == BelongForce.mGovernor】
            // 旧判定的本意是"认出玩家亲控的主军团"，但主军团的 mComander **经常就是 null**
            // （UpdateCommander 对 IsCaptainCorps 直接 return，见 Corps.cs:979；
            // Force 收编军团时也会把主军团的 mComander 清空）。
            // 一旦为 null，`null == BelongForce.mGovernor`（君主对象）恒为 false，
            // 拦截失效 → 玩家第 1 军团照样跑 DoAI → AIDistrictCommand → DoOutpostAI
            // → AIMove / AISummon，把玩家城里的武将调去别的城。
            //
            // IsPlayerControl = IsPlayer && IsCaptainCorps(number == 1)，语义正是
            // "玩家亲控的主军团"，与 mComander 是否为空无关。
            if (IsPlayerControl)
            {
                GameEvent.OnPlayerControl?.Invoke(this, scenario);
                return false;
            }

            if (!DoAI(scenario))
                return false;

            ActionOver = true;
            return true;
        }

        public override bool DoAI(Scenario scenario)
        {
            if (AIFinished)
                return true;

            if (!AIPrepared)
            {
                AIPrepare(scenario);
                AIPrepared = true;
            }

            while (AICommandQueue.Count > 0)
            {
                System.Func<Corps, Scenario, bool> CurrentCommand = AICommandQueue.Peek();
                if (!CurrentCommand.Invoke(this, scenario))
                    return false;

                AICommandQueue.Dequeue();
                if (AICommandQueue.Count > 0 && AIDecisionScheduler.ShouldYield())
                    return false;
            }

            AIFinished = true;
            return true;
        }

        /// <summary>
        /// AI准备
        /// </summary>
        private void AIPrepare(Scenario scenario)
        {
            // 【Phase C】旧调人逻辑（CorpsAI.AITransfromPerson）已删除。
            // 【方案 B】人才部署由 DeploymentShadow 负责，入口在 Force 层，这里不再触发（避免重复调度）：
            //   · AI 势力：Force.AIPrepare → DeploymentShadow.Run（势力级，势力范围 == 其唯一军团）；
            //   · 玩家势力：Force.Run → DeploymentShadow.RunPlayerCorps（军团级，逐军团调度）。
            // 【协作层·玩家侧】玩家势力以**委任军团**为个体：每军团每回合只规划一次。
            // 放在命令队列之前，且**不依赖** useOutpostStateOrder ——
            // 旧路径（AICities）同样需要协作计划与组合技计划。
            if (BelongForce != null && BelongForce.IsPlayer && !IsPlayerControl)
            {
                CooperationPlanner.Plan(BelongForce, this, scenario, null);
                // 玩家委任军团同样拥有独立的态势评估与计策偏好（不跨军团）。
                using (AIDiagnostics.Measure(AIDiagPhase.Stratagem))
                {
                    StratagemSelector.Plan(BelongForce, this, scenario, null);
                }
                ComboPlanner.Plan(BelongForce, this, scenario, null);
            }

            if (AIConfig.Instance.useOutpostStateOrder)
            {
                // 【行动力预算】对齐 Open311 load_district_data（s11_game_ai_district.cpp:43-64）：
                // AI 军团每回合把行动力兜底到 max(当前值, 城数*2*20)，保证不会因为"没钱"整军团停摆。
                AICommandQueue.Enqueue(CorpsAI.AIDistrictPrepare);
                // 【据点轮转】对齐 district_command（s11_game_ai_district_cmd.cpp:5-54）：
                // 按据点优先级切分行动力 → 逐据点跑命令队列 → 先跑的据点可以吃掉后面的配额。
                // 取代原来的 AICities（只是"遍历自己的城逐个 DoAI"，没有任何预算约束）。
                AICommandQueue.Enqueue(CorpsAI.AIDistrictCommand);
            }
            else
            {
                // 旧路径（useOutpostStateOrder = false 时回退）：遍历自己的城逐个 DoAI
                AICommandQueue.Enqueue(CorpsAI.AICities);
            }
            AICommandQueue.Enqueue(CorpsAI.AITroops);

            //AISections();
            //AICapital();
            //AIMakeMarriage();
            //AISelectPrince();
            //AIZhaoXian();
            //AIAppointMayor();
            //AIHouGong();

            //AILegions();
            //AITrainChildren();
        }

        public void ForEachCity(System.Action<City> action)
        {
            Scenario scenario = Scenario.Cur;
            for (int i = 0; i < scenario.citySet.Count; ++i)
            {
                var c = scenario.citySet[i];
                if (c != null && c.IsAlive && c.BelongCorps == this && c.IsCity())
                {
                    action(c);
                }
            }
        }

        /// <summary>
        /// 获取本军团的"返程城"：优先军团长（都督）所在都市，其次离 from 最近的军团都市。
        ///
        /// 【用途】
        ///   · 城陷撤离：支军团的武将优先撤回本军团，而不是全部涌进第一军团（君主据点）；
        ///   · 俘虏释放：回到原军团长的都市，而不是原势力君主据点。
        ///
        /// 只返回**都市**（港关不算），且必须属于本军团并存活；找不到返回 null，
        /// 由调用方回退到原版"势力君主据点 / 最近己方据点"逻辑。
        /// </summary>
        /// <param name="from">起点（通常是被攻陷的据点 / 关押地），用于取最近城</param>
        public City GetReturnCity(City from = null)
        {
            if (!IsAlive)
                return null;

            // 1. 军团长所在都市
            if (mComander != null && mComander.BelongCity != null)
            {
                City commanderCity = mComander.BelongCity;
                if (commanderCity != from && commanderCity.IsAlive && commanderCity.IsCity()
                    && commanderCity.BelongCorps == this)
                    return commanderCity;
            }

            // 2. 最近的军团都市
            City best = null;
            int bestDistance = int.MaxValue;
            ForEachCity(c =>
            {
                if (c == from)
                    return;
                int distance = from != null ? c.Distance(from) : 0;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = c;
                }
            });
            return best;
        }

        public void ForEachPort(System.Action<City> action)
        {
            Scenario scenario = Scenario.Cur;
            for (int i = 0; i < scenario.citySet.Count; ++i)
            {
                var c = scenario.citySet[i];
                if (c != null && c.IsAlive && c.BelongCorps == this && c.IsPort())
                {
                    action(c);
                }
            }
        }

        public void ForEachGate(System.Action<City> action)
        {
            Scenario scenario = Scenario.Cur;
            for (int i = 0; i < scenario.citySet.Count; ++i)
            {
                var c = scenario.citySet[i];
                if (c != null && c.IsAlive && c.BelongCorps == this && c.IsGate())
                {
                    action(c);
                }
            }
        }

        public void ForEachPerson(System.Action<Person> action)
        {
            Scenario scenario = Scenario.Cur;
            for (int i = 0; i < scenario.personSet.Count; ++i)
            {
                var c = scenario.personSet[i];
                if (c != null && c.IsAlive && c.BelongCorps == this && !c.IsPrisoner)
                {
                    action(c);
                }
            }
        }

        public void ForEachBuilding(System.Action<Building> action)
        {
            Scenario scenario = Scenario.Cur;
            for (int i = 0; i < scenario.buildingSet.Count; ++i)
            {
                var c = scenario.buildingSet[i];
                if (c != null && c.IsAlive && c.BelongCorps == this)
                {
                    action(c);
                }
            }
        }

        public void ForEachTroop(System.Action<Troop> action)
        {
            Scenario scenario = Scenario.Cur;
            for (int i = 0; i < scenario.troopsSet.Count; ++i)
            {
                var c = scenario.troopsSet[i];
                if (c != null && c.IsAlive && c.BelongCorps == this)
                {
                    action(c);
                }
            }
        }

        public void NeedUpdateCommander()
        {
            needUpdateCommander = true;
        }

        /// <summary>
        /// 重新推举都督（对应 Open311 的 <c>district_appoint_totoku</c>）。
        ///
        /// 【注意：每次调用都会重新择优】本方法不是"只在缺都督时补一个"，
        /// 而是无条件重算并把旧都督降级 —— 原版同样是每次重新取 candidates.front()
        /// （s11_sys_scen_district.cpp:161-170），玩家手动任命的都督会被覆盖，属预期行为。
        ///
        /// 【比较规则】照搬 <c>person_totoku_comp</c>（s11_sys_scen_person.cpp:2699-2720），
        /// 逐级比较、先命中先返回：
        ///   1. 君主优先     —— <c>if (a_is_kunshu != b_is_kunshu) return a_is_kunshu;</c>
        ///   2. 官阶高者优先 —— 原版先比 <c>get_command()</c>（Rank/Title 给该武将的指挥值）
        ///                      再比 <c>rank_id</c>；本项目两个概念都落在
        ///                      <see cref="Official"/> 上，统一用 level 表达（level 大 = 官大）
        ///   3. 统率高者优先 —— <c>get_stat(PersonStatType_Leadership)</c>
        ///   4. 编号小者优先 —— <c>return a-&gt;get_id() &lt; b-&gt;get_id();</c>，
        ///                      保证武将池遍历顺序变化时结果不变
        /// </summary>
        public void UpdateCommander()
        {
            needUpdateCommander = false;
            if (IsCaptainCorps) return;

            // 【优先保留玩家手动任命的军团长】
            // 这是玩家"改了都督又变回别人"的根因修复：本方法原本无条件按能力重新择优，
            // 玩家只要没选到「官阶最高 + 统率最高」的那个人，下一次任命被触发就会被换掉。
            // 只要玩家指定的人仍然合法（活着 / 未成俘虏 / 仍在本军团），就直接沿用他。
            // 加 Scenario.Cur 判空：编辑器预览等没有剧本的场景下不要走这段，
            // 否则 Get 返回 null 会被误判成"指定的人已失效"，把标记白清掉。
            bool playerCommanderInvalidated = false;
            // 通知用：本次是否发生了"旧都督失效"，以及失效信息
            bool commanderInvalidated = false;
            Person previousCommander = mComander;
            string oldCommanderName = null;
            string invalidReason = null;
            City notifyCity = null;
            if (playerCommanderId > 0 && Scenario.Cur != null)
            {
                Person assigned = Scenario.Cur.personSet.Get(playerCommanderId);
                if (assigned != null && assigned.IsAlive && !assigned.IsPrisoner && assigned.BelongCorps == this)
                {
                    if (mComander != null && mComander != assigned
                        && mComander.IsAlive && !mComander.IsDead && !mComander.IsPrisoner
                        && mComander.BelongCorps == this && mComander.IsCommander && !mComander.IsGovernor)
                        mComander.SetStateNormal();
                    mComander = assigned;
                    Comander = mComander.Id;
                    mComander.SetStateCommander();
                    AppointAllTaishu();
                    return;
                }

                Sango.Log.Info($"*[军团]{Name} 玩家指定的军团长已失效，改为自动推举");
                playerCommanderId = 0;
                playerCommanderInvalidated = true;
                commanderInvalidated = true;

                // 记录变更前的都督与失效原因，用于给玩家发都督变更消息
                oldCommanderName = assigned != null
                    ? assigned.Name
                    : (mComander != null ? mComander.Name : "原都督");
                notifyCity = assigned != null
                    ? assigned.BelongCity
                    : (mComander != null ? mComander.BelongCity : null);
                if (assigned == null)
                    invalidReason = "已不存在";
                else if (!assigned.IsAlive)
                    invalidReason = "已阵亡";
                else if (assigned.IsPrisoner)
                    invalidReason = "已被俘";
                else
                    invalidReason = "已调离本军团";
            }
            else if (previousCommander != null)
            {
                // 自动推举出来的都督同样可能阵亡 / 被俘 / 调离；玩家军团也要给提示
                if (!previousCommander.IsAlive)
                    invalidReason = "已阵亡";
                else if (previousCommander.IsPrisoner)
                    invalidReason = "已被俘";
                else if (previousCommander.BelongCorps != this)
                    invalidReason = "已调离本军团";

                if (invalidReason != null)
                {
                    commanderInvalidated = true;
                    oldCommanderName = previousCommander.Name;
                    notifyCity = previousCommander.BelongCity;
                }
            }

            Person dest = null;

            // 【护栏：君主不能降级】Person.SetStateNormal 没有 Governor 保护（直接 state = Normal），
            // 而本方法第 1 级比较是"君主优先"—— 一旦君主被编进支军团并成为 mComander，
            // 下一次重算若无条件降级，就会把 Governor 改写成 Normal，君主身份当场丢失，
            // 连带 BelongForce.Governor 指向一个"普通武将"。
            // 注意：君主优先保证"旧都督是君主"时新都督必定还是他，所以跳过降级不会漏降别人。
            if (mComander != null
                && mComander.IsAlive && !mComander.IsDead && !mComander.IsPrisoner
                && mComander.BelongCorps == this && mComander.IsCommander && !mComander.IsGovernor)
                mComander.SetStateNormal();
            ForEachPerson((checker) =>
            {
                if (checker.IsPrisoner) { return; }
                if (checker != null && checker.IsAlive && IsBetterCommander(checker, dest))
                    dest = checker;
            });

            mComander = dest;
            Comander = mComander != null ? mComander.Id : 0;
            if (mComander != null)
            {
                mComander.SetStateCommander();

                // 【修复】玩家指定的都督失效后，自动推举成功要把结果写回 playerCommanderId。
                // 否则标记一直是 0，下一次 needUpdateCommander 触发又会重新择优，
                // 表现为"都督一直在重新计算 / 被换人"。
                if (playerCommanderInvalidated)
                    playerCommanderId = mComander.Id;

                // 玩家的军团：把都督变更与原因写进玩家消息，避免界面无任何提示
                if (commanderInvalidated && IsPlayer)
                {
                    PlayerMessage.AddTextMessage(
                        $"【军团】{Name}：都督 {oldCommanderName} {invalidReason}，已任命 {mComander.Name} 为新都督。",
                        BelongForce,
                        notifyCity != null ? notifyCity.x : 0,
                        notifyCity != null ? notifyCity.y : 0);
                }

                // 【原版对齐】s11_sys_scen_district.cpp:204-209：
                //   都督身份一变，"谁能当太守"的最优解就变了（原版 building_appoint_taishu
                //   会优先挑 mibun <= Mibun_Totoku 的人当太守），所以它对本军团**所有据点**
                //   重跑一次太守任命，而不是只重算都督所在那一座城。
                AppointAllTaishu();
                return;
            }

            // 【原版 district_appoint_totoku 兜底：无人可任 → 整军并入主军团】
            // 对齐 s11_sys_scen_district.cpp:147（district_appoint_totoku）与 `:88-133`（district_dissolve）：
            // 支军团的都督一旦空缺且军团内再也挑不出合适人选，原版会把整个军团解散、
            // 城池并回第 1 军团，而不是留下一个"无都督军团"继续挂在势力下 ——
            // 那种悬空军团会让 CorpsAI 每回合空转（没有都督就没有行动力预算来源）。
            // `DeleteCorps` 内部对 number == 1 直接返回，主军团不受影响。
            if (!IsCaptainCorps)
            {
                Sango.Log.Info($"*[军团]{BelongForce?.Name} 的第 {number} 军团无人可任都督，整军并入主军团");

                // 玩家的军团：都督失效且无人可任，同样要给玩家消息提示
                if (commanderInvalidated && IsPlayer)
                {
                    PlayerMessage.AddTextMessage(
                        $"【军团】{Name}：都督 {oldCommanderName} {invalidReason}，军团内无合适人选，军团已解散并入主军团。",
                        BelongForce,
                        notifyCity != null ? notifyCity.x : 0,
                        notifyCity != null ? notifyCity.y : 0);
                }

                BelongForce?.DeleteCorps(this);
            }
        }

        /// <summary>
        /// 判断候选 A 是否比候选 B 更适合担任都督。
        ///
        /// 【原版出处】Open311 `System::person_totoku_comp`（s11_sys_scen_person.cpp:2699-2720），
        /// 逐级比较、先命中先返回；本项目把原版的 `get_command()` + `rank_id` 两级
        /// 合并成 `Official.level` 一级（两者在原版里单调同向，都是"官越大值越大"）。
        /// </summary>
        /// <param name="a">候选武将 A</param>
        /// <param name="b">当前最优武将 B（null 表示还没选出人）</param>
        /// <returns>A 更适合返回 true</returns>
        static bool IsBetterCommander(Person a, Person b)
        {
            if (a == null)
                return false;
            if (b == null)
                return true;

            // 1. 君主优先 —— person.cpp:2703-2706
            //    原版不特判"第 1 军团不设都督"，君主在自己军团里就靠这一级胜出；
            //    本项目第 1 军团直接 return（见方法开头），这里只兜住"君主被编进支军团"的情形。
            if (a.IsGovernor != b.IsGovernor)
                return a.IsGovernor;

            // 2. 官阶高者优先 —— person.cpp:2707-2714
            //    Person.Official 允许为空（未授官 / 读档尚未解析），统一按 0 处理。
            int aLevel = a.Official != null ? a.Official.level : 0;
            int bLevel = b.Official != null ? b.Official.level : 0;
            if (aLevel != bLevel)
                return aLevel > bLevel;

            // 3. 统率高者优先 —— person.cpp:2715-2718（原版比 PersonStatType_Leadership）
            if (a.Command != b.Command)
                return a.Command > b.Command;

            // 4. 编号小者优先 —— person.cpp:2719
            return a.Id < b.Id;
        }

        /// <summary>
        /// 对本军团所有据点重跑太守任命。
        ///
        /// 【原版出处】Open311 `district_appoint_totoku`（s11_sys_scen_district.cpp:204-209）：
        /// <code>
        /// for (int i = 0; i &lt; KyotenId_ExMax; i++)
        ///     if (building->is_kyoten() and building->get_district_id() == self->get_id())
        ///         building_appoint_taishu(building, false);
        /// </code>
        /// 原版的 kyoten 涵盖都市 / 关 / 港，因此这里一次遍历全量筛，
        /// 不拆成 ForEachCity / ForEachGate / ForEachPort 三趟（三次全表扫描）。
        /// </summary>
        void AppointAllTaishu()
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return;

            // 按下标遍历，避免 ForEach + lambda 的闭包分配（都督变更虽低频，但会被批量调城触发）
            City[] cityArray = scenario.citySet.objects;
            for (int i = 0; i < cityArray.Length; i++)
            {
                City c = cityArray[i];
                if (c != null && c.IsAlive && c.BelongCorps == this)
                    CityStateSystem.AppointTaishu(c);
            }
        }
    }
}
