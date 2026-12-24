/*
 * 文件名：CityAIOutpost.cs
 * 描述：据点级 AI —— 按据点状态生成固定命令队列（CityAI 的 partial 分支）。
 *
 * 对齐出处：Open311（D:\open311\s11）
 *   · 据点主流程   —— s11_game_ai_kyoten.cpp:5-23      据点主流程
 *   · 据点数据装载 —— s11_game_ai_kyoten.cpp:25-38     据点数据装载
 *   · 命令队列生成 —— s11_game_ai_kyoten.cpp:40-228    据点命令表生成
 *   · 命令队列执行 —— s11_game_ai_kyoten_cmd.cpp:5-76  据点命令调度
 *
 * 这是整个 AI 行为差异最大的一处：原版据点不做"给每条命令打分排序"，
 * 而是**按据点状态查一张写死的命令表**，然后照表顺序逐条尝试；每条命令自己判断做不做得了。
 * 谁先谁后完全由表决定，不受个性 / 态势打分影响。
 */

using System;
using System.Collections.Generic;

namespace Sango.Core
{
    public partial class CityAI
    {
        /// <summary>
        /// 据点 AI 主流程（对齐 s11_game_ai_kyoten.cpp:5-23）。
        /// <para>据点数据装载 → 据点命令表生成 → 据点命令调度。</para>
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否处理完成</returns>
        public static bool DoOutpostAI(City city, Scenario scenario)
        {
            using (AIDiagnostics.Measure(AIDiagPhase.OutpostAI))
            {
            if (city == null || scenario == null || city.BelongForce == null)
                return true;

            // 【玩家直辖军团硬豁免】原版对"玩家 1 军团"是逐条命令豁免的
            // （如 s11_game_ai_kyoten_cmd_mil_support.cpp:13-15、mil_transport.cpp:14-16）。
            // 本项目在据点 AI 入口再兜一层：只要据点属于玩家亲控军团
            // （Corps.IsPlayerControl = 玩家势力 && 第 1 军团），任何据点命令都不许执行。
            // 理由：运输 / 支援 / 回收命令都会改动据点的兵、粮、金与武将，
            // 一旦军团编号或委任状态异常导致 Corps.Run 的拦截失效，玩家会看到
            // "我的都城里自己开出一支运输队、我留守的兵被搬走"。
            if (city.BelongCorps != null && city.BelongCorps.IsPlayerControl)
                return true;

            // 【出城队列】先把排队中的部队推一次：队首开始出城、围死的回退进城。
            // 这里**不能**因为"队首还没走出城头"就 return false —— 那会退化成
            // "同一回合只能派一支部队"。后续命令照常组建新部队，多出来的排队，
            // 由队列按先来后到逐支送出城（一支出完自动接下一支）。
            CityTroopFactory.ActivatePendingOutTroops(city, scenario);

            // 【续跑】本城上一批命令是不是没跑完（orderResume 为真且是本城）。
            // 续跑时**不能**重新装载数据 / 重建命令队列，否则已经执行过的命令会被再执行一遍；
            // 必须由 OutpostCommand 按 orderCursor 接着跑。
            // 当前 OutpostCommand 恒把队列跑完再返回（原因见其方法内注释），
            // 所以这条分支属于防御性状态：一旦将来出现中途暂停，也不会重复执行。
            bool resume = OutpostRuntime.orderResume && OutpostRuntime.orderCityId == city.Id;

            if (!resume)
            {
                // 兜底：没有经过军团调度（CorpsAIDistrict.AIDistrictCommand 会把预算算好放进来）时，
                // 给一个最小额度，避免所有命令都被行动力门禁挡掉而"整城不作为"。
                // 原版对应的是 outpost[i].action_point 在 update_district_data 里至少给都市 20 点
                // （s11_game_ai_district.cpp:122-124）。
                if (OutpostRuntime.corps == null && OutpostRuntime.actionPoint <= 0)
                    OutpostRuntime.actionPoint = 20;

                LoadOutpostData(city, scenario);
                UpdateOutpostData(city, scenario);
                if (PersonnelPlanner.HasTeamMove(city) && OutpostRuntime.Get(city.Id).state != OutpostState.Battle)
                {
                    var queue = OutpostRuntime.orderQueue;
                    int index = queue.IndexOf(AIOrderId.Move);
                    if (index > 0 && OutpostRuntime.actionPoint >= 2 * JobType.GetJobCostAP((int)CityJobType.TransformPerson))
                    {
                        queue.RemoveAt(index);
                        queue.Insert(0,AIOrderId.Move);
                    }
                }

                if (AIConfig.Instance.logOutpostAI)
                {
                    OutpostInfo logInfo = OutpostRuntime.Get(city.Id);
                    Sango.Log.Info($"*[据点AI]{city.Name} 状态{logInfo.state} 可用行动力{OutpostRuntime.actionPoint} " +
                        $"金{OutpostRuntime.gold} 粮{OutpostRuntime.food} 可下令人{OutpostRuntime.idlePersonList.Count} " +
                        $"命令[{string.Join(",", OutpostRuntime.orderQueue)}]");
                }

                OutpostRuntime.orderResume = true;
                OutpostRuntime.orderCityId = city.Id;
                OutpostRuntime.orderCursor = 0;
            }

            bool done = OutpostCommand(city, scenario);
            if (done)
            {
                // 本城命令队列跑完 → 清续跑状态
                OutpostRuntime.orderResume = false;
                OutpostRuntime.orderCityId = -1;
                OutpostRuntime.orderCursor = 0;
            }

            return done;
            }
        }

        /// <summary>
        /// 装载据点数据：可下令武将、可用金、可用粮。
        ///
        /// 对齐出处：s11_game_ai_kyoten.cpp:25-38 据点数据装载。
        /// <code>
        /// idle_person_list_ = 可下令人列表(据点 Id);
        /// gold_ = building->get_gold();  if (gold_income &lt; 0) gold_ += gold_income * 6;
        /// food_ = building->get_food();  if (food_income &lt; 0) food_ += food_income * 2;
        /// order_count_ = 0;
        /// </code>
        /// 语义：收支为负时，可用资源按"撑到储备线"折算，避免 AI 明明会赤字还在花钱。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        public static void LoadOutpostData(City city, Scenario scenario)
        {
            OutpostRuntime.idlePersonList.Clear();

            // 【守将排除】可下令池里不能包含本据点的守将。
            // 对齐 ai_table_get_kyoten_dispatchable_person_list（s11_sys_scen_ai.cpp:422-431）：
            //   is_dispatchable = 可接令 && 不是本据点的 `guard`（s11_game_ai_force.cpp:214-219）。
            // 原实现直接装 city.freePersons 全量，导致守将会被 MOV / 运输命令调走，防务出现空缺。
            int guardId = -1;
            Force force = city.BelongForce;
            if (force != null && force.guardPersonIds != null)
                force.guardPersonIds.TryGetValue(city.Id, out guardId);

            // 原版的可下令人列表接口返回副本，命令体在里面 Remove
            // 来保证"同一个人不会被同一据点的两条命令重复使用"。
            for (int i = 0; i < city.freePersons.Count; i++)
            {
                Person p = city.freePersons[i];
                if (p == null || !p.IsAlive || !p.IsFree)
                    continue;
                if (p.Id == guardId)
                    continue;
                OutpostRuntime.idlePersonList.Add(p);
            }

            OutpostInfo info = OutpostRuntime.Get(city.Id);

            // 原版 idle_person_count 在 势力据点态势装载 里算（s11_game_ai_force.cpp:174-175），
            // 而 idle_person_list_ 在 据点数据装载 里实时取（s11_game_ai_kyoten.cpp:29）。
            // 两者之间可能隔着若干条命令的执行（人已被派走），这里以实时列表为准回写，
            // 避免用陈旧计数生成一个"没人可派"的满队列。
            info.idlePersonCount = OutpostRuntime.idlePersonList.Count;

            OutpostRuntime.gold = city.gold;
            if (info.goldIncome < 0)
                OutpostRuntime.gold += info.goldIncome * OutpostRuntime.GoldReserveTurn;

            OutpostRuntime.food = city.food;
            if (info.foodIncome < 0)
                OutpostRuntime.food += info.foodIncome * OutpostRuntime.FoodReserveTurn;

            OutpostRuntime.orderQueue.Clear();
        }

        /// <summary>
        /// 生成据点命令队列。
        ///
        /// 对齐出处：s11_game_ai_kyoten.cpp:40-228 据点命令表生成。
        /// 分支顺序严格照搬：
        ///   ① 据点被禁用势力 AI → 只做防御
        ///   ② 三格内有敌军 → 防御 + 都市的募兵/治安/生产/拆除，然后结束
        ///   ③ 没有可下令武将 → 空队列
        ///   ④ 都市 / 关隘港口 各按 Rear / Middle / Front / Battle 四张固定表装填
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        public static void UpdateOutpostData(City city, Scenario scenario)
        {
            OutpostInfo info = OutpostRuntime.Get(city.Id);
            List<AIOrderId> q = OutpostRuntime.orderQueue;

            // ① 三格内有敌军：无条件防御优先 —— s11_game_ai_kyoten.cpp:50-61
            if (info.existEnemy3)
            {
                // 【诊断】这里 return 会把运输命令整条排除，命令体根本没机会执行。
                if (AIConfig.Instance.logOutpostAI)
                    Sango.Log.Info($"*[运输AI]{city.Name} 本回合不排运输命令：据点三格内有敌军，命令表只留防御类");
                q.Add(AIOrderId.Defense);
                if (city.IsCity())
                {
                    q.Add(AIOrderId.Recruit);
                    q.Add(AIOrderId.Patrol);
                    q.Add(AIOrderId.Produce);
                    q.Add(AIOrderId.Destroy);
                }
                return;
            }

            // ② 没有可下令武将 —— s11_game_ai_kyoten.cpp:62-63
            if (info.idlePersonCount <= 0)
            {
                if (AIConfig.Instance.logOutpostAI)
                    Sango.Log.Info($"*[运输AI]{city.Name} 本回合不排运输命令：无可用武将下令");
                return;
            }

            if (city.IsCity())
            {
                // 【人才倾斜】把探索 / 登用按概率插到队首
                // （默认生效的据点固定表里，人才指令排在 Bonus / Patrol / Merchant 之后，
                //  常因行动力和空闲武将先被吃掉而轮不到）
                TryInsertTalentOrders(city, q, info);

                // ---- 都市四态表 —— s11_game_ai_kyoten.cpp:65-165 ----
                switch (info.state)
                {
                    case OutpostState.Rear:
                        q.Add(AIOrderId.Patrol);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.SearchMax);
                        q.Add(AIOrderId.EmployMax);
                        q.Add(AIOrderId.EmployEnemyMax);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Merchant);
                        q.Add(AIOrderId.Strategy);
                        q.Add(AIOrderId.Produce);
                        q.Add(AIOrderId.Transport);
                        q.Add(AIOrderId.Support);
                        q.Add(AIOrderId.Move);
                        q.Add(AIOrderId.MerchantExtra);
                        q.Add(AIOrderId.Recruit);
                        q.Add(AIOrderId.Drill);
                        q.Add(AIOrderId.Destroy);
                        q.Add(AIOrderId.Develop);
                        q.Add(AIOrderId.Merge);
                        q.Add(AIOrderId.Search);
                        q.Add(AIOrderId.Employ);
                        q.Add(AIOrderId.EmployEnemy);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Strategy);
                        break;

                    case OutpostState.Middle:
                        q.Add(AIOrderId.Attack);
                        q.Add(AIOrderId.Transport);
                        q.Add(AIOrderId.Support);
                        q.Add(AIOrderId.Move);
                        q.Add(AIOrderId.SearchMax);
                        q.Add(AIOrderId.EmployMax);
                        q.Add(AIOrderId.EmployEnemyMax);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Recruit);
                        q.Add(AIOrderId.Patrol);
                        q.Add(AIOrderId.Strategy);
                        q.Add(AIOrderId.MerchantExtra);
                        q.Add(AIOrderId.Merchant);
                        q.Add(AIOrderId.Produce);
                        q.Add(AIOrderId.Drill);
                        q.Add(AIOrderId.Destroy);
                        q.Add(AIOrderId.Develop);
                        q.Add(AIOrderId.Merge);
                        q.Add(AIOrderId.Search);
                        q.Add(AIOrderId.Employ);
                        q.Add(AIOrderId.EmployEnemy);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Strategy);
                        break;

                    case OutpostState.Front:
                        q.Add(AIOrderId.Attack);
                        q.Add(AIOrderId.Build);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.SearchMax);
                        q.Add(AIOrderId.EmployMax);
                        q.Add(AIOrderId.EmployEnemyMax);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Recruit);
                        q.Add(AIOrderId.Patrol);
                        q.Add(AIOrderId.Drill);
                        q.Add(AIOrderId.Strategy);
                        q.Add(AIOrderId.MerchantExtra);
                        q.Add(AIOrderId.Merchant);
                        q.Add(AIOrderId.Produce);
                        q.Add(AIOrderId.Destroy);
                        q.Add(AIOrderId.Develop);
                        q.Add(AIOrderId.Merge);
                        q.Add(AIOrderId.Transport);
                        q.Add(AIOrderId.Move);
                        q.Add(AIOrderId.Support);
                        q.Add(AIOrderId.Search);
                        q.Add(AIOrderId.Employ);
                        q.Add(AIOrderId.EmployEnemy);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Strategy);
                        break;

                    case OutpostState.Battle:
                        // 【诊断】交战状态的都市命令表里没有 Transport（对应原版 kyoten_transport
                        // s11_game_ai_kyoten_cmd_mil_transport.cpp:41-43 的"战斗中不运输"早退）。
                        if (AIConfig.Instance.logOutpostAI)
                            Sango.Log.Info($"*[运输AI]{city.Name} 本回合不排运输命令：据点处于交战状态");
                        q.Add(AIOrderId.Defense);
                        q.Add(AIOrderId.Destroy);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Recruit);
                        q.Add(AIOrderId.Drill);
                        q.Add(AIOrderId.Merchant);
                        q.Add(AIOrderId.Patrol);
                        q.Add(AIOrderId.Produce);
                        q.Add(AIOrderId.Strategy);
                        q.Add(AIOrderId.MerchantExtra);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Search);
                        q.Add(AIOrderId.Employ);
                        q.Add(AIOrderId.EmployEnemy);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Strategy);
                        break;
                }
            }
            else
            {
                // ---- 关隘 / 港口四态表 —— s11_game_ai_kyoten.cpp:166-226 ----
                // 原版注释明确：关隘港口不能执行运输命令（s11_game_ai_kyoten.cpp:169-171），
                // 但表里仍然排了 Transport（原版遗留），由命令体自己 return。
                switch (info.state)
                {
                    case OutpostState.Rear:
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Transport);
                        q.Add(AIOrderId.Support);
                        q.Add(AIOrderId.Move);
                        q.Add(AIOrderId.Drill);
                        q.Add(AIOrderId.Strategy);
                        q.Add(AIOrderId.Search);
                        q.Add(AIOrderId.Employ);
                        q.Add(AIOrderId.EmployEnemy);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Strategy);
                        break;

                    case OutpostState.Middle:
                        q.Add(AIOrderId.Attack);
                        q.Add(AIOrderId.Transport);
                        q.Add(AIOrderId.Support);
                        q.Add(AIOrderId.Move);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Drill);
                        q.Add(AIOrderId.Strategy);
                        q.Add(AIOrderId.Search);
                        q.Add(AIOrderId.Employ);
                        q.Add(AIOrderId.EmployEnemy);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Strategy);
                        break;

                    case OutpostState.Front:
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Attack);
                        q.Add(AIOrderId.Build);
                        q.Add(AIOrderId.Drill);
                        q.Add(AIOrderId.Transport);
                        q.Add(AIOrderId.Move);
                        q.Add(AIOrderId.Support);
                        q.Add(AIOrderId.Strategy);
                        q.Add(AIOrderId.Search);
                        q.Add(AIOrderId.Employ);
                        q.Add(AIOrderId.EmployEnemy);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Strategy);
                        break;

                    case OutpostState.Battle:
                        q.Add(AIOrderId.Defense);
                        q.Add(AIOrderId.Drill);
                        q.Add(AIOrderId.Transport);
                        q.Add(AIOrderId.Move);
                        q.Add(AIOrderId.Transport);
                        q.Add(AIOrderId.Bonus);
                        q.Add(AIOrderId.Strategy);
                        break;
                }

            }

            // 【内政加权】按"空内政地 / 未升满建筑"加权，把建造 / 升级插到队首。
            // 放在人才倾斜与固定表之后调用，保证插到 index 0（最优先执行）。
            TryInsertInteriorOrders(city, q, info);
        }

        /// <summary>
        /// 内政加权：按内政空位数量给"建造"加权、按未升满建筑数量给"升级"加权，
        /// 命中后把对应命令插到据点命令队首（最大 40%）。
        ///
        /// 【规则】
        ///   · 空位权重 = 空位数 × <see cref="CityOrderWeights.interiorBuildChancePerEmptySlot"/>，
        ///     封顶 <see cref="CityOrderWeights.interiorBuildChanceMax"/>（硬顶 40%）；
        ///     只有**未建满**时才判定建造；
        ///   · 升级权重 = "已完成且未升满"的内政建筑数 × <see cref="CityOrderWeights.interiorUpgradeChancePerBuilding"/>，
        ///     封顶 <see cref="CityOrderWeights.interiorUpgradeChanceMax"/>（硬顶 40%）；
        ///     **"内政地建满"只约束本加权是否参与**：未建满时不参与加权插队，
        ///     但固定表里的 Merge 保持原样（仍由 AIBuildingLevelUp 按自己的 4/5 规则判断）；
        ///   · 两者互斥（未建满→只可建造加权，建满→只可升级加权），命中后插到队首；
        ///   · 只对都市、且非交战状态（Battle）生效；仅当本加权命中时移除固定表里同名列，避免重复。
        /// </summary>
        /// <param name="city">据点（调用方已保证是都市）</param>
        /// <param name="q">命令队列</param>
        /// <param name="info">据点状态快照</param>
        static void TryInsertInteriorOrders(City city, List<AIOrderId> q, OutpostInfo info)
        {
            if (city == null || q == null)
                return;
            if (!city.IsCity())
                return;
            if (info != null && info.state == OutpostState.Battle)
                return;

            CityOrderWeights w = AIConfig.Instance.cityOrder;
            if (w == null || !w.interiorPriorityEnabled)
                return;

            // ① 空内政地 → 建造
            int emptySlots = CountEmptyInteriorCells(city);
            bool interiorFull = emptySlots <= 0;

            int buildChance = 0;
            if (!interiorFull)
            {
                buildChance = emptySlots * w.interiorBuildChancePerEmptySlot;
                if (buildChance > w.interiorBuildChanceMax)
                    buildChance = w.interiorBuildChanceMax;
                if (buildChance < 0) buildChance = 0;
            }
            bool doBuild = buildChance > 0 && GameRandom.Chance(buildChance);

            // ② 未升满的内政建筑 → 升级（"建满"只约束本加权是否参与，不影响固定表里的 Merge）
            int upgradeCount = 0;
            int upgradeChance = 0;
            bool doUpgrade = false;
            if (interiorFull)
            {
                upgradeCount = CountUpgradeableInteriorBuildings(city);
                if (upgradeCount > 0)
                {
                    upgradeChance = upgradeCount * w.interiorUpgradeChancePerBuilding;
                    if (upgradeChance > w.interiorUpgradeChanceMax)
                        upgradeChance = w.interiorUpgradeChanceMax;
                    if (upgradeChance < 0) upgradeChance = 0;
                }
                doUpgrade = upgradeChance > 0 && GameRandom.Chance(upgradeChance);
            }

            if (!doBuild && !doUpgrade)
                return;

            // 先清掉固定表里原有的同类命令，避免同一回合重复执行
            if (doUpgrade) q.Remove(AIOrderId.Merge);
            if (doBuild) q.Remove(AIOrderId.Develop);

            // 插到队首：建造优先（后插入的在前），升级排第二
            if (doUpgrade) q.Insert(0, AIOrderId.Merge);
            if (doBuild) q.Insert(0, AIOrderId.Develop);

            if (AIConfig.Instance.logOutpostAI)
                Sango.Log.Info($"*[据点AI]{city.Name} 内政加权：空位{emptySlots} → 建造{buildChance}%；"
                    + $"建满={interiorFull} 未升满{upgradeCount} → 升级{upgradeChance}%；队首 {q[0]}");
        }

        /// <summary>统计空内政地数量（格上有建筑即视为已用，与 CitySituation 口径一致）。</summary>
        /// <param name="city">都市</param>
        /// <returns>空位数</returns>
        static int CountEmptyInteriorCells(City city)
        {
            if (city == null || city.interiorCellList == null)
                return 0;

            int empty = 0;
            for (int i = 0; i < city.interiorCellList.Count; i++)
            {
                Cell cell = city.interiorCellList[i];
                if (cell != null && cell.building == null)
                    empty++;
            }
            return empty;
        }

        /// <summary>
        /// 统计"已完成且可继续升级"的内政建筑数量。
        /// 口径与 CitySituation.interiorCanUpgrade 一致：isComplate && !isUpgrading && BuildingType.nextId > 0；
        /// 只统计内政地格上的建筑，不含军事设施。
        /// </summary>
        /// <param name="city">都市</param>
        /// <returns>可升级建筑数</returns>
        static int CountUpgradeableInteriorBuildings(City city)
        {
            if (city == null || city.interiorCellList == null)
                return 0;

            int count = 0;
            for (int i = 0; i < city.interiorCellList.Count; i++)
            {
                Cell cell = city.interiorCellList[i];
                if (cell == null)
                    continue;

                BuildingBase building = cell.building;
                if (building == null || building.BuildingType == null)
                    continue;
                if (building.isComplate && !building.isUpgrading && building.BuildingType.nextId > 0)
                    count++;
            }
            return count;
        }

        /// <summary>
        /// 人才倾斜：按概率把"探索 / 登用"插到据点命令表最前方。
        ///
        /// 【为什么需要】默认生效的是据点固定命令表（<see cref="UpdateOutpostData"/>）：
        /// Rear 都市的 SearchMax / EmployMax 排在第 3、4 位，普通 Search / Employ 在表尾。
        /// AI 往往先被 Bonus / Patrol / Merchant 吃掉行动力与空闲武将，
        /// 等轮到人才指令时人手已经用完 —— 表现就是"AI 城里一堆空位"。
        ///
        /// 【已去除"仅开局第一年"的时间条件】原实现用 <c>year - startYear &lt; 1</c> 限定
        /// 只在开局第一年插队，之后年份哪怕城里在野 / 未发现武将很多，人才指令也永远排在表尾。
        /// 现在**每回合**都参与判定，是否插队只由下面的概率参数决定。
        ///
        /// 【口径】
        ///   · 只对都市生效；
        ///   · 交战状态（Battle）不插：优先守城，不抽人去探索 / 登用；
        ///   · 探索：chance = 未发现人数 × openYearSearchChancePerInvisible（默认 30），
        ///     封顶 openYearSearchChanceMax（默认 100）；
        ///   · 登用：chance = 在野人数 × openYearEmployChancePerWild（默认 30），
        ///     封顶 openYearEmployChanceMax（默认 100）；
        ///   · 两者都插时登用排最前、探索紧随其后
        ///     （先招现有的，探索发现的新人留给后续回合的登用命令）。
        ///
        /// 概率参数见 <see cref="CityOrderWeights"/> 的 openYear* 字段（**字段名是历史命名，
        /// 已不再受年份限制**），可用 AIConfig.json 的 <c>cityOrder</c> 节点覆盖；全部配 0 即关闭。
        /// </summary>
        /// <param name="city">据点（调用方已保证是都市）</param>
        /// <param name="q">待装填的命令队列（插到索引 0 = 最优先执行）</param>
        /// <param name="info">本据点状态快照</param>
        static void TryInsertTalentOrders(City city, List<AIOrderId> q, OutpostInfo info)
        {
            if (city == null || q == null)
                return;

            // 交战状态优先守城，不抽人去探索 / 登用
            if (info != null && info.state == OutpostState.Battle)
                return;

            CityOrderWeights cfg = AIConfig.Instance.cityOrder;
            if (cfg == null)
                return;

            // ① 探索：chance = 未发现人数 × 30，封顶 100
            int invisibleCount = city.CountInvisiblePersons();
            if (invisibleCount > 0)
            {
                float chance = invisibleCount * cfg.openYearSearchChancePerInvisible;
                if (chance > cfg.openYearSearchChanceMax)
                    chance = cfg.openYearSearchChanceMax;

                if (GameRandom.Range(0f, 100f) < chance)
                {
                    q.Insert(0, AIOrderId.Search);
                    if (AIConfig.Instance.logOutpostAI)
                        Sango.Log.Info($"*[据点AI]{city.Name} 人才倾斜：未发现 {invisibleCount} 人，插入探索（{chance:F0}%）");
                }
            }

            // ② 登用：chance = 在野人数 × 30，封顶 100；
            //    后插，因此排在探索之前（先招现有在野，再探索补充新人）
            int wildCount = city.CountWildPersons();
            if (wildCount > 0)
            {
                float chance = wildCount * cfg.openYearEmployChancePerWild;
                if (chance > cfg.openYearEmployChanceMax)
                    chance = cfg.openYearEmployChanceMax;

                if (GameRandom.Range(0f, 100f) < chance)
                {
                    q.Insert(0, AIOrderId.Employ);
                    if (AIConfig.Instance.logOutpostAI)
                        Sango.Log.Info($"*[据点AI]{city.Name} 人才倾斜：在野 {wildCount} 人，插入登用（{chance:F0}%）");
                }
            }
        }

        /// <summary>
        /// 执行据点命令队列。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd.cpp:5-76 据点命令调度。
        /// <para>
        /// 【关键差异】原版对每条命令的返回值**不作判断**，一律继续下一条：
        /// <c>(this-&gt;*ai_order_table_[order_id])(building);</c>
        /// 本项目既有的 CityAI 命令返回 false 表示"本步没做完，下次接着做"，
        /// 如果直接沿用会让队列在第一处 false 就断掉，所以这里统一用 <see cref="IgnoreResult"/> 包装，
        /// 保持"照表跑完"的原版语义。
        /// </para>
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否处理完成</returns>
        public static bool OutpostCommand(City city, Scenario scenario)
        {
            List<AIOrderId> q = OutpostRuntime.orderQueue;

            // 【断点续跑】从上次中断的位置继续（首次进入时游标为 0）。
            // 队列与数据装载在 DoOutpostAI 里只做一次，本方法可能被多次调用，
            // 因此必须靠 orderCursor 记住"已经处理到哪一条"，不能每次都从头来。
            //
            // 【为什么循环内不 return false】本方法的返回 false 会让 Corps.DoAI 立刻跳出
            // AICommandQueue（Corps.cs:826-833），排在后面的 CorpsAI.AITroops 本轮就不会执行；
            // 而"出城进行中"的部队正是靠 AITroops 驱动落地的（Corps.cs:863）。
            // 一旦在命令队列中间因为"等某支部队出城"返回 false，就会形成
            // "队列等部队出城 → 部队等 AITroops → AITroops 等队列跑完"的死锁。
            // 所以队列中间一律不暂停；出城推进只在 DoOutpostAI 入口做一次
            // （CityTroopFactory.ActivatePendingOutTroops），且它的返回值不参与流程控制。
            for (int i = OutpostRuntime.orderCursor; i < q.Count; i++)
            {
                // 先推进游标再执行：命令一旦被交给执行体，无论它内部走向哪个分支
                // （continue / 正常返回），这条命令都算"已处理"，下一帧不会再从它重来，
                // 避免同一据点重复花钱 / 重复出兵。
                OutpostRuntime.orderCursor = i + 1;

                AIOrderId orderId = q[i];
                Func<City, Scenario, bool> action = GetOrderAction(orderId);
                if (action == null)
                    continue;

                // 行动力门禁：原版每条据点命令开头都有
                //   if (action_point_ < person_order_->get_xxx_action_point_cost()) return true;
                // 见 s11_game_ai_kyoten_cmd.cpp:100-101 / 197-198 / 264-265 / 574-575 等。
                int cost = GetOrderActionPointCost(orderId, city);
                if (cost > 0 && OutpostRuntime.actionPoint < cost)
                {
                    // 【诊断】运输命令在这里被行动力门禁挡掉时，命令体根本不会被调用，
                    // 不开这条日志会表现为"完全没有运输相关输出"。
                    if (orderId == AIOrderId.Transport && AIConfig.Instance.logOutpostAI)
                        Sango.Log.Info($"*[运输AI]{city.Name} 不组建运输队：据点行动力不足（剩余 {OutpostRuntime.actionPoint}，需要 {cost}）");
                    // 【诊断】Develop 排在队列第 10 位，前面 Attack / Defense / Build / Recruit 等
                    // 每回合都先把据点行动力吃掉，轮到内政时已无额度 —— 这是"前线城内政地长期空置"
                    // 的第一嫌疑，命令体根本不会被调用，不加这条日志完全看不到。
                    if (orderId == AIOrderId.Develop && AIConfig.Instance.logOutpostAI)
                        Sango.Log.Info($"*[内政建造]{city.Name} 本回合不建造：据点行动力不足（剩余 {OutpostRuntime.actionPoint}，需要 {cost}）");
                    continue;
                }

                OutpostRuntime.commandExecuted = false;
                OutpostRuntime.delegatedExecuted = false;
                action(city, scenario);

                // 【行动力扣减：按命令类型分流】
                // 原版每条据点命令都在自己体内执行 `action_point_ -= <自身成本>`
                // （如 s11_game_ai_kyoten_cmd_personnel.cpp:31、mil_transport.cpp:192），
                // 调度器 `kyoten_command` 只负责照表调用，不参与扣减。
                // <para>
                // 本项目的据点命令因此分两类：
                //   · **自扣型**（Move / Summon / Transport / 计策 / 拆建筑…）——
                //     命令体内已 `actionPoint -=` 并 `MarkExecuted()`，调度器**不再扣**，
                //     否则成本翻倍、队列比原版早停一半。
                //   · **委托型**（Develop / Recruit / Patrol / Drill / Attack / Build /
                //     Search / Employ / Bonus / Produced / Merchant / Merge）——
                //     由 `CityAI` 的通用实现承担，那是给非据点场景写的，不会动 `actionPoint`。
                //     它们由 <see cref="IgnoreResult"/> 标记 `delegatedExecuted`，这里补扣一次，
                //     否则行动力门禁对这批命令永久放行，等于无限行动力。
                // </para>
                // 注意：不与 corps.ActionPoint 联动 —— 原版 action_point_ 只是本据点这一批命令的
                // 额度上限（由 district_command 每次重新计算）。
                if (!OutpostRuntime.commandExecuted
                    && OutpostRuntime.delegatedExecuted
                    && cost > 0)
                {
                    OutpostRuntime.actionPoint -= cost;
                }
            }

            q.Clear();
            // 【游标必须与队列成对清理】队列清空后如果不复位游标，下一批命令
            // （新的 List 实例内容从 0 开始装填）就会从旧下标起跑，
            // 把队列开头的那几条命令整段跳过，表现为"某类命令长期不执行"。
            // DoOutpostAI 在 done 分支也会复位一次，这里再复位是让不变量留在本方法内，
            // 不依赖调用方记得同步。
            OutpostRuntime.orderCursor = 0;
            OutpostRuntime.idlePersonList.Clear();
            return true;
        }

        /// <summary>
        /// 命令编号 → 本项目执行体。对应原版 <c>ai_order_table_</c>（s11_game_ai.cpp:11-40）。
        /// <para>
        /// 映射说明（原版命令 → 本项目落点）：
        /// Develop→AIIntrior、Recruit→AIRecruitTroop、Produce→AICreateItems/Machine/Boat、
        /// Patrol→AISecurity、Merchant/MerchantExtra→AITradeFood、Drill→AITrainTroop、
        /// 当前映射（24 条命令，覆盖原版全部有执行体的编号）：
        /// Develop→AIIntrior、Recruit→AIRecruitTroop、Produce→ProduceAny、Patrol→AISecurity、
        /// Merchant/MerchantExtra→AITradeFood、Drill→AITrainTroop、Defense/Attack→AIAttack、
        /// Build→AIBuildMilitaryBuilding、Support→AISupport、Search→AISearching、SearchMax→AISearchMax、
        /// Employ→AIRecruitPerson、EmployMax→AIEmployMax、EmployEnemy→AIEmployEnemy、
        /// EmployEnemyMax→AIEmployEnemyMax、Bonus→AIRewardPerson、Destroy→AIDestroy、Merge→AIMerge、
        /// Move→AIMove、Summon→AISummon、Transport→AITransport、Strategy→AIStrategy。
        /// <para>
        /// Disrupt / Collaborate / Rumor 不是队列项：原版 <c>kyoten_strategy</c> 会先过一道概率闸门，
        /// 再在这三者中随机挑一个执行，因此它们由 <c>AIStrategy</c> 内部调用，不单独注册。
        /// 其中 Collaborate（驱虎吞狼）在本项目尚无对应的计略行动类，为唯一空壳分支。
        /// </para>
        /// </summary>
        /// <param name="orderId">命令编号</param>
        /// <returns>执行委托；无对应实现时返回 null</returns>
        static Func<City, Scenario, bool> GetOrderAction(AIOrderId orderId)
        {
            switch (orderId)
            {
                case AIOrderId.Develop: return IgnoreResult(AIIntrior);
                case AIOrderId.Recruit: return IgnoreResult(AIRecruitTroop);
                // 【统一用 IgnoreResult 包装】
                // 委托给 CityAI / 内部实现的命令不会自行扣行动力，必须靠这层包装把
                // "确实执行了动作"转成 OutpostRuntime.delegatedExecuted，调度器才会补扣。
                // 早期只有部分 case 包了，`Produce / Merchant / Support / SearchMax /
                // EmployMax / EmployEnemy* / Merge` 这几个漏包 → 行动力门禁对它们永久放行。
                case AIOrderId.Produce: return IgnoreResult(ProduceAny);
                case AIOrderId.Patrol: return IgnoreResult(AISecurity);
                case AIOrderId.Merchant: return IgnoreResult(AIMerchant);
                case AIOrderId.MerchantExtra: return IgnoreResult(AIMerchantExtra);
                case AIOrderId.Drill: return IgnoreResult(AITrainTroop);
                case AIOrderId.Defense: return IgnoreResult(AIAttack);
                case AIOrderId.Attack: return IgnoreResult(AIAttack);
                case AIOrderId.Build: return IgnoreResult(AIBuildMilitaryBuilding);
                case AIOrderId.Support: return IgnoreResult(AISupport);
                case AIOrderId.Search: return IgnoreResult(AISearching);
                case AIOrderId.SearchMax: return IgnoreResult(AISearchMax);
                case AIOrderId.Employ: return IgnoreResult(AIRecruitPerson);
                case AIOrderId.EmployMax: return IgnoreResult(AIEmployMax);
                case AIOrderId.EmployEnemy: return IgnoreResult(AIEmployEnemy);
                case AIOrderId.EmployEnemyMax: return IgnoreResult(AIEmployEnemyMax);
                case AIOrderId.Destroy: return AIDestroy;
                case AIOrderId.Merge: return IgnoreResult(AIMerge);
                case AIOrderId.Bonus: return IgnoreResult(AIRewardPerson);
                // ---- 人员调动 / 物资运输：按原版据点级命令重写，取代已删除的
                //      人才部署（DeploymentShadow 系列）与资源调度（ResourceDispatcher）两套自建系统 ----
                case AIOrderId.Move: return AIMove;
                case AIOrderId.Summon: return AISummon;
                case AIOrderId.Transport: return AITransport;
                // ---- 计略：原版据点级三选一（离间 / 协助 / 流言）----
                // 与势力级的 CityStrategyAI.AICityStrategy 并存：后者负责"被挑拨后的破盟反应"，
                // 前者负责"主动施计"，职责不重叠。
                case AIOrderId.Strategy: return AIStrategy;
                default: return null;
            }
        }

        /// <summary>
        /// 把命令体包装成"忽略返回值"的委托，对齐原版 据点命令调度 不判断返回值的做法。
        /// </summary>
        /// <param name="body">命令体</param>
        /// <returns>包装后的委托</returns>
        static Func<City, Scenario, bool> IgnoreResult(Func<City, Scenario, bool> body)
        {
            if (body == null)
                return null;
            return (city, scenario) =>
            {
                bool executed = body(city, scenario);
                // 委托给 CityAI 的命令体不会动 OutpostRuntime.actionPoint，
                // 这里把"真的做了事"转成调度器能识别的标记，由 OutpostCommand 统一补扣。
                if (executed)
                    OutpostRuntime.MarkDelegated();
                return true;
            };
        }

        /// <summary>
        /// 生产类命令：原版 生产命令 内部按权重在"兵装 / 器械 / 船只"里挑一种生产
        /// （见 s11_game_ai_kyoten_cmd.cpp:267-479 的 weight 表）。
        /// 本项目把三者拆成了独立命令，这里按同样顺序尝试，第一条真正执行的即停止。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>恒为 true</returns>
        static bool ProduceAny(City city, Scenario scenario)
        {
            // 对齐原版 kyoten_produce（s11_game_ai_kyoten_cmd.cpp:267-479）：
            // 原版把"兵装 / 攻城器械 / 船只"放在**同一张权重表**里，
            // 逐项按"是否解锁 / 金是否够 / 是否满仓 / 有无空闲设施 / 现有数量 vs 需求"过滤，
            // 最后用 ai_table_choice 做一次加权随机挑一种生产。
            // 本项目原先按"兵装 → 器械 → 船只"固定顺序尝试，会出现"永远只造兵装"的偏置。
            //
            // 这里的权重规则（与原版同结构，参数按本项目口径）：
            //   基础兵装：库存 <5000 → 权重 5；< 需求 → 4；否则 0（满了不再造）
            //   攻城器械：库存 ≤ 人物数/4+1 → 2；否则 0
            //   船只    ：库存 ≤ 人物数     → 1；否则 0
            //   战斗中的据点不造器械与船只（:467-475）
            if (city.itemStore == null)
                return true;

            OutpostInfo info = OutpostRuntime.Get(city.Id);
            int personCount = info.personCount;
            // 【数量级折算】原版器械有 4 种（冲车 / 井阑 / 投石 / 木兽），每种独立计数，
            // 上限各为 person_count/4+1；本项目把它们并成 2 个 ItemStore 分组
            // （Helepolis = 冲车 + 木兽，Catapult = 井阑 + 投石，见 BuildingPlanWeights.cs:214-217），
            // 所以同一分组要容纳两种，上限翻倍。
            int minSiege = (personCount / 4 + 1) * 2;
            // 同理：原版船只 2 种（楼船 / 斗舰）各自上限 = person_count，
            // 本项目合并成 1 个 Boat 分组，上限取 2 倍。
            int minVessel = personCount * 2;

            int kindCount = (int)ItemStoreKindType.Boat + 1;
            int[] weight = new int[kindCount];

            // 基础兵装（枪 / 戟 / 弩 / 马）
            // 【委任钳制 · 生产】玩家"轻视"某兵种 → 该兵种直接不参与本轮的加权随机。
            // 此前只在执行体 AICreateItems 里判，导致权重表仍会挑中它、白跑一次命令。
            for (int kind = (int)ItemStoreKindType.Spear; kind <= (int)ItemStoreKindType.Horse; kind++)
            {
                if (IsProduceForbidden(city, (ItemStoreKindType)kind))
                    continue;

                // 【必须检查生产建筑】枪 / 戟 / 弩要空闲锻冶厂，军马要空闲厩舍。
                // 没有对应建筑也参与加权随机，只会白挑一次：执行体拿不到建筑又退回按适性
                // 随机成别的兵装，弩 / 马就永远补不到 5000 的组建门槛。
                Building workBuilding = city.GetFreeBuilding(
                    kind == (int)ItemStoreKindType.Horse
                        ? (int)BuildingKindType.Stable
                        : (int)BuildingKindType.BlacksmithShop);
                if (workBuilding == null)
                    continue;

                int n = city.itemStore.GetNumber(kind);
                ItemType itemType = scenario != null ? scenario.GetObject<ItemType>(kind) : null;
                int cap = itemType != null ? itemType.TransformLimit(city.StoreLimit) : city.StoreLimit;
                if (cap > 0 && n >= cap)
                    continue;
                weight[kind] = n < 5000 ? 5 : 4;
            }

            // 攻城器械 / 船只：战斗状态下一律不产
            if (info.state != OutpostState.Battle)
            {
                for (int kind = (int)ItemStoreKindType.Helepolis; kind <= (int)ItemStoreKindType.Catapult; kind++)
                {
                    // 【委任钳制 · 生产】轻视兵器 → 器械不参与加权随机
                    if (IsProduceForbidden(city, (ItemStoreKindType)kind))
                        continue;
                    int n = city.itemStore.GetNumber(kind);
                    if (n > minSiege)
                        continue;
                    weight[kind] = n < 1 ? 2 : 1;
                }

                // 【委任钳制 · 生产】轻视舰船 → 船只不参与加权随机
                if (!IsProduceForbidden(city, ItemStoreKindType.Boat))
                {
                    int boat = city.itemStore.GetNumber((int)ItemStoreKindType.Boat);
                    if (boat <= minVessel)
                        weight[(int)ItemStoreKindType.Boat] = 1;
                }
            }

            int total = 0;
            for (int i = 0; i < weight.Length; i++)
                total += weight[i];
            if (total <= 0)
                return true;

            // 加权随机 —— 对应原版 ai_table_choice
            int roll = GameRandom.Range(0, total);
            int picked = -1;
            for (int i = 0; i < weight.Length; i++)
            {
                if (weight[i] <= 0)
                    continue;
                roll -= weight[i];
                if (roll < 0)
                {
                    picked = i;
                    break;
                }
            }
            if (picked < 0)
                return true;

            // 分派执行：兵装把按库存缺口选中的种类一并传下去（否则加权随机的选择被丢弃，
            // 弩 / 马这类低适性兵装会被枪 / 戟长期挤占产能）；器械 / 船只各走专用入口。
            if (picked >= (int)ItemStoreKindType.Spear && picked <= (int)ItemStoreKindType.Horse)
                AICreateItems(city, scenario, picked);
            else if (picked <= (int)ItemStoreKindType.Catapult)
                AICreateMachine(city, scenario);
            else
                AICreateBoat(city, scenario);
            return true;
        }

        /// <summary>
        /// 兵装种类 → 对应的"生产"委任项（<see cref="Corps.AppointContentType"/>）。
        ///
        /// 【为什么要显式映射】旧代码在 <c>CityAI.AICreateItems</c> 里用
        /// <c>(AppointContentType)(itemTypeId - 2)</c> 硬算下标，依赖"枚举顺序恰好一致"，
        /// 一旦调整枚举顺序就会静默错位。这里改成显式对照，新增兵种时只需补一条 case。
        /// </summary>
        /// <param name="kind">兵装种类</param>
        /// <returns>对应委任项；无对应关系时返回 null</returns>
        static Corps.AppointContentType? GetProduceAppoint(ItemStoreKindType kind)
        {
            switch (kind)
            {
                case ItemStoreKindType.Spear: return Corps.AppointContentType.MakeItem_Spear;
                case ItemStoreKindType.Halberd: return Corps.AppointContentType.MakeItem_Halberd;
                case ItemStoreKindType.Crossbow: return Corps.AppointContentType.MakeItem_Crossbow;
                case ItemStoreKindType.Horse: return Corps.AppointContentType.MakeItem_Horse;
                // 冲车 / 投石同属"兵器生产"一项
                case ItemStoreKindType.Helepolis:
                case ItemStoreKindType.Catapult: return Corps.AppointContentType.MakeItem_Machine;
                case ItemStoreKindType.Boat: return Corps.AppointContentType.MakeItem_Boat;
                default: return null;
            }
        }

        /// <summary>
        /// 该据点的军团是否"轻视"某类兵装的生产（委任值为 1）。
        /// 军团为空、或无对应委任项时返回 false（不受限）。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="kind">兵装种类</param>
        /// <returns>禁止生产时返回 true</returns>
        static bool IsProduceForbidden(City city, ItemStoreKindType kind)
        {
            Corps corps = city != null ? city.BelongCorps : null;
            if (corps == null)
                return false;
            Corps.AppointContentType? appoint = GetProduceAppoint(kind);
            return appoint.HasValue && corps.GetAppointValue(appoint.Value) == 1;
        }

        /// <summary>
        /// 命令的行动力成本。
        ///
        /// 对齐出处：PersonOrderManager 的 get_*_action_point_cost（成本字段来自参数表，
        /// 见 s11_sys_person_order_city.cpp:358-361 等）。本项目对应 JobType.GetJobCostAP。
        /// </summary>
        /// <param name="orderId">命令编号</param>
        /// <param name="city">据点</param>
        /// <returns>行动力成本</returns>
        static int GetOrderActionPointCost(AIOrderId orderId, City city)
        {
            switch (orderId)
            {
                case AIOrderId.Develop: return JobType.GetJobCostAP((int)CityJobType.Build);
                case AIOrderId.Recruit: return JobType.GetJobCostAP((int)CityJobType.RecruitTroops);
                case AIOrderId.Produce: return JobType.GetJobCostAP((int)CityJobType.CreateItems);
                case AIOrderId.Patrol: return JobType.GetJobCostAP((int)CityJobType.Inspection);
                case AIOrderId.Merchant:
                case AIOrderId.MerchantExtra: return JobType.GetJobCostAP((int)CityJobType.TradeFood);
                case AIOrderId.Drill: return JobType.GetJobCostAP((int)CityJobType.TrainTroops);
                case AIOrderId.Defense: return JobType.GetJobCostAP((int)CityJobType.MakeTroop);
                // 出阵的实际扣减在 CityAI.AIAttack，走 AIConfig.aiAttackActionPointCost；
                // 这里的预估必须同源，否则调度器按旧成本排队，会出现"预算够却排不上/扣多扣少"。
                case AIOrderId.Attack: return AIConfig.Instance.GetAttackActionPointCost(city);
                case AIOrderId.Build: return JobType.GetJobCostAP((int)CityJobType.Build);
                case AIOrderId.Support: return JobType.GetJobCostAP((int)CityJobType.MakeTansport);
                case AIOrderId.Transport: return JobType.GetJobCostAP((int)CityJobType.MakeTansport);
                case AIOrderId.Move: return JobType.GetJobCostAP((int)CityJobType.TransformPerson);
                case AIOrderId.Summon: return JobType.GetJobCostAP((int)CityJobType.CallPerson);
                case AIOrderId.Search:
                case AIOrderId.SearchMax: return JobType.GetJobCostAP((int)CityJobType.Searching);
                case AIOrderId.Employ:
                case AIOrderId.EmployMax:
                case AIOrderId.EmployEnemy:
                case AIOrderId.EmployEnemyMax: return JobType.GetJobCostAP((int)CityJobType.RecruitPerson);
                case AIOrderId.Destroy: return JobType.GetJobCostAP((int)CityJobType.Build);
                case AIOrderId.Merge: return JobType.GetJobCostAP((int)CityJobType.UpgradeBuilding);
                case AIOrderId.Bonus: return JobType.GetJobCostAP((int)CityJobType.Reward);
                // 计略的门禁取"流言"的成本：离间与流言的成本相近，
                // 具体类型在 AIStrategy 内部再按 CityJobType.TwoTigers / Rumor 精确扣减。
                case AIOrderId.Strategy: return JobType.GetJobCostAP((int)CityJobType.Rumor);
                default: return 0;
            }
        }

        #region AI 表：据点战斗潜力 / 周边威胁（对齐 System::ai_table_*）

        /// <summary>
        /// 据点武将的统率总和，只计统率最高的前 <paramref name="maxPersonCount"/> 名。
        ///
        /// 对齐出处：s11_sys_scen_ai.cpp <c>ai_table_get_max_command_sum(building, max_person_count)</c>：
        /// 把据点武将按统率降序，取前 N 名的统率之和。
        /// 本项目取 <see cref="City.allPersons"/>（含君主/都督/太守/一般），
        /// 统率用带伤衰减的 <see cref="Person.Command"/>，与原版 <c>get_stat(PersonStatType_Leadership)</c> 同口径。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="maxPersonCount">最多计几名武将（<c>int.MaxValue</c> 表示全部）</param>
        /// <returns>统率总和</returns>
        static int MaxCommandSum(City city, int maxPersonCount)
        {
            if (city == null || city.allPersons == null || maxPersonCount <= 0)
                return 0;

            // 先把有效武将的统率收进数组，再做"取前 N 大"
            int[] command = new int[city.allPersons.Count];
            int n = 0;
            for (int i = 0; i < city.allPersons.Count; i++)
            {
                Person person = city.allPersons[i];
                if (person == null || !person.IsAlive)
                    continue;
                command[n++] = person.Command;
            }

            int take = System.Math.Min(maxPersonCount, n);
            int sum = 0;
            for (int i = 0; i < take; i++)
            {
                // 部分选择：只把第 i 大换到 i 位，避免整表排序
                int maxIndex = i;
                for (int j = i + 1; j < n; j++)
                {
                    if (command[j] > command[maxIndex])
                        maxIndex = j;
                }
                if (maxIndex != i)
                {
                    int tmp = command[i];
                    command[i] = command[maxIndex];
                    command[maxIndex] = tmp;
                }
                sum += command[i];
            }
            return sum;
        }

        /// <summary>
        /// 据点可动员的兵力总量。
        ///
        /// 对齐出处：s11_sys_scen_ai.cpp:1428-1446 <c>ai_table_get_max_troops</c>：
        /// <code>
        /// int n = ai_table_get_max_command_sum(building, INT_MAX);  // 守将统率总和
        /// n = std::min(n, building->get_troops());                  // 不超过城内兵力
        /// for (每个同势力、且区域属于该据点的部队)
        ///     n += unit->get_troops();
        /// </code>
        /// 本项目"区域属于该据点"用 <see cref="City.areaCellList"/> 判定，
        /// 遍历其中的部队格累加同势力部队兵力。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>可动员兵力</returns>
        static int MaxTroops(City city, Scenario scenario)
        {
            if (city == null)
                return 0;

            int n = MaxCommandSum(city, int.MaxValue);
            n = System.Math.Min(n, city.troops);

            if (city.areaCellList == null || city.BelongForce == null)
                return n;

            for (int i = 0; i < city.areaCellList.Count; i++)
            {
                Cell cell = city.areaCellList[i];
                if (cell == null || cell.troop == null)
                    continue;
                if (cell.troop.BelongForce != city.BelongForce)
                    continue;
                n += cell.troop.troops;
            }
            return n;
        }

        /// <summary>
        /// 周边能打过来的最大敌军兵力（同盟合并后取最大势力）。
        ///
        /// 对齐出处：s11_sys_scen_ai.cpp:1652-1720 <c>ai_table_get_expected_max_enemy_troops</c>：
        /// 遍历相邻据点 → 跳过同势力、跳过"对方到不了我"、只算敌对的正常势力 →
        /// 按势力累加对方的 <c>ai_table_get_max_troops</c> → 同盟合并 → 返回最大者。
        /// 本项目相邻据点用 <see cref="City.NeighborList"/>，
        /// "到不了我"用 <see cref="CityDistanceTable.GetDistance"/> 返回 -1 判定（无直连路线视为到不了）。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>周边最大可投入敌军兵力</returns>
        static int ExpectedMaxEnemyTroops(City city, Scenario scenario)
        {
            if (city == null || city.BelongForce == null || city.NeighborList == null || scenario == null)
                return 0;

            Force self = city.BelongForce;
            int maxTroops = 0;

            for (int i = 0; i < city.NeighborList.Count; i++)
            {
                City neighbor = city.NeighborList[i];
                if (neighbor == null || !neighbor.IsAlive)
                    continue;
                Force other = neighbor.BelongForce;
                if (other == null || other == self)
                    continue;
                if (self.IsAlliance(other) || !self.IsEnemy(other))
                    continue;
                // 对方到不了我 —— 对齐 ai_table_is_reachable_neighbor
                if (scenario.cityDistanceTable.GetDistance(neighbor, city, false) < 0)
                    continue;

                int troops = MaxTroops(neighbor, scenario);

                // 同盟合并：把与 other 结盟、且同样能到我的邻接据点兵力一并计入
                for (int k = 0; k < city.NeighborList.Count; k++)
                {
                    City allyCity = city.NeighborList[k];
                    if (allyCity == null || allyCity == neighbor || !allyCity.IsAlive)
                        continue;
                    Force allyForce = allyCity.BelongForce;
                    if (allyForce == null || allyForce == self || allyForce == other)
                        continue;
                    if (!other.IsAlliance(allyForce))
                        continue;
                    if (scenario.cityDistanceTable.GetDistance(allyCity, city, false) < 0)
                        continue;
                    troops += MaxTroops(allyCity, scenario);
                }

                if (troops > maxTroops)
                    maxTroops = troops;
            }
            return maxTroops;
        }

        /// <summary>
        /// 某势力是否已统一某州。
        ///
        /// 对齐出处：s11_sys_scen_ai.cpp:394-420 <c>ai_table_is_province_unified</c>：
        /// 该州据点里只要出现"其他势力的据点"或"无主都市"就不算统一；
        /// 无主关隘/港口不破坏统一；该州没有任何据点则返回 false。
        /// </summary>
        /// <param name="force">势力</param>
        /// <param name="provinceId">州编号</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否已统一</returns>
        static bool IsProvinceUnified(Force force, int provinceId, Scenario scenario)
        {
            if (force == null || scenario == null)
                return false;

            int n = 0;
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City c = scenario.citySet[i];
                if (c == null || !c.IsAlive)
                    continue;
                if (c.ProvinceId != provinceId)
                    continue;
                n++;
                if (c.BelongForce == force)
                    continue;
                // 其他势力的据点 —— :409-411
                if (c.BelongForce != null)
                    return false;
                // 无主都市 —— :412-414（无主关隘/港口不算）
                if (c.IsCity())
                    return false;
            }
            return n > 0;
        }

        /// <summary>
        /// 某势力已统一的州数。
        ///
        /// 对齐出处：s11_sys_scen_ai.cpp <c>ai_table_get_province_unified_count(force_id)</c> ——
        /// 遍历所有州，累计 <c>ai_table_is_province_unified</c> 为真的个数。
        /// 本项目没有独立的州对象集合，改为从现存据点的 <see cref="City.ProvinceId"/> 去重得到州列表。
        /// </summary>
        /// <param name="force">势力</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>已统一的州数</returns>
        static int GetProvinceUnifiedCount(Force force, Scenario scenario)
        {
            if (force == null || scenario == null || scenario.citySet == null)
                return 0;

            HashSet<int> provinceIds = new HashSet<int>();
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City c = scenario.citySet[i];
                if (c == null || !c.IsAlive)
                    continue;
                provinceIds.Add(c.ProvinceId);
            }

            int count = 0;
            foreach (int provinceId in provinceIds)
            {
                if (IsProvinceUnified(force, provinceId, scenario))
                    count++;
            }
            return count;
        }

        /// <summary>
        /// 据点所属都市的编号。
        ///
        /// 对齐出处：s11_sys_scen_ai.cpp <c>Building::get_area_city_id()</c> ——
        /// 都市返回自身，关隘/港口返回其所属都市；找不到所属都市时退回自身。
        /// 用于判断"跨区进攻"（原版 kyoten_attack:128-130 的 same_area）。
        /// </summary>
        /// <param name="city">据点</param>
        /// <returns>所属都市编号</returns>
        static int GetAreaCityId(City city)
        {
            if (city == null)
                return -1;
            if (city.IsCity())
                return city.Id;
            BuildingBase parent = city.BelongCity;
            return parent != null ? parent.Id : city.Id;
        }

        #endregion
    }
}
