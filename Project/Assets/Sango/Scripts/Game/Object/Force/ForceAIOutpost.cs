/*
 * 文件名：ForceAIOutpost.cs
 * 描述：势力级 AI —— 据点态势采集与守将指派（ForceAI 的 partial 分支）。
 *
 * 对齐出处：Open311（D:\open311\s11）
 *   · 主入口        —— s11_game_ai_force.cpp:145-155  load_force_data
 *   · 据点态势      —— s11_game_ai_force.cpp:157-344  势力据点态势装载
 *   · 势力级更新    —— s11_game_ai_force.cpp:412-430  update_force_data
 *   · 守将指派      —— s11_game_ai_force.cpp:700-761  set_guard
 *   · 守将评分      —— s11_game_ai_force.cpp:797-814  get_guard_stat_score
 *
 * 说明：本文件只负责"势力开打之前把情报算清楚"，不含具体命令执行。
 *       命令执行在 CorpsAI（军团层）与 CityAI（据点层）。
 */

using System;
using System.Collections.Generic;

namespace Sango.Core
{
    public partial class ForceAI
    {
        /// <summary>
        /// 势力 AI 第一段：采集全势力据点态势。
        ///
        /// 对齐出处：s11_game_ai_force.cpp:145-155
        /// <code>
        /// bool GameAI::load_force_data() {
        ///     game_-&gt;ai_table_reset_hostile_force(force_id);
        ///     game_-&gt;ai_table_reset_friendly_force(force_id);
        ///     势力据点态势装载();
        ///     load_force_unit_data();
        /// }
        /// </code>
        /// 差异：原版 `load_force_unit_data`（部队出击分组）对应本项目的 Troop 任务系统，
        ///       已在 TroopMissionBehaviour 里独立实现，这里不重复搬运。
        /// </summary>
        /// <param name="force">当前势力</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否处理完成</returns>
        public static bool AIPrepareForceData(Force force, Scenario scenario)
        {
            if (force == null || scenario == null)
                return true;

            // 回合级缓存复位：对齐 GameAI::setup()（s11_game_ai.cpp:355-377）
            OutpostRuntime.Reset();
            OutpostRuntime.force = force;

            LoadForceOutpostData(force, scenario);

            // 敌对 / 友好势力表：对齐 update_force_data（s11_game_ai_force.cpp:412-430）
            //   ① set_hostile_force —— 本轮重点打谁
            //   ② set_friendly_force —— 本轮拉拢谁
            // 放在据点态势之后：friendly 判定依赖 Front/Battle 据点数。
            UpdateHostileAndFriendly(force, scenario);

            // ③ set_guard —— 据点守将
            SetGuard(force, scenario);
            return true;
        }

        /// <summary>
        /// 采集全势力据点态势。
        ///
        /// 对齐出处：s11_game_ai_force.cpp:157-344 势力据点态势装载。
        /// 处理顺序严格照搬原版：人数 → 部队 → 逐据点 → 敌方本阵/军事设施 → 距国境距离 → 状态归类。
        /// </summary>
        /// <param name="force">当前势力</param>
        /// <param name="scenario">场景对象</param>
        public static void LoadForceOutpostData(Force force, Scenario scenario)
        {
            int forceId = force.Id;

            // ---- 步骤 1：统计每个据点的人数与可下令人数 ----
            // 原版 s11_game_ai_force.cpp:163-176：遍历武将池，跳过俘虏，按 service_id 归到据点。
            // 【性能】优先用世界快照的"本势力武将"切片（本势力行动前已 RefreshForce），
            // 把"每势力扫全量 personSet"降为"只扫本势力武将"；快照不可用时回退全表。
            List<Person> ownPersons = null;
            if (AIConfig.Instance.useWorldSnapshot)
            {
                AIWorldSnapshot snap = AIWorldSnapshot.Current;
                if (snap != null && snap.Scenario == scenario)
                    ownPersons = snap.PersonsOfForce(forceId);
            }
            if (ownPersons != null)
            {
                for (int i = 0; i < ownPersons.Count; i++)
                {
                    Person person = ownPersons[i];
                    if (person == null || !person.IsAlive)
                        continue;
                    // 防御性复检：快照切片可能落后于实时归属（回合内改仕 / 灭势力等）
                    if (person.BelongForce != force)
                        continue;
                    if (person.state == (int)PersonStateType.Prisoner)
                        continue;
                    City service = person.BelongCity ?? person.CurrentCity;
                    if (service == null)
                        continue;
                    OutpostInfo info = OutpostRuntime.Get(service.Id);
                    info.personCount++;
                    if (person.IsFree)
                        info.idlePersonCount++;
                }
            }
            else
            {
                for (int i = 0; i < scenario.personSet.Count; i++)
                {
                    Person person = scenario.personSet[i];
                    if (person == null || !person.IsAlive)
                        continue;
                    if (person.BelongForce != force)
                        continue;
                    // 俘虏不计入据点人数（原版 person->is_horyo() 跳过）
                    if (person.state == (int)PersonStateType.Prisoner)
                        continue;
                    City service = person.BelongCity ?? person.CurrentCity;
                    if (service == null)
                        continue;
                    OutpostInfo info = OutpostRuntime.Get(service.Id);
                    info.personCount++;
                    // 可下令 = 本回合没有任何任务在身（原版 game_->can_receive_order）
                    if (person.IsFree)
                        info.idlePersonCount++;
                }
            }

            // ---- 步骤 2：统计每个据点的敌我部队数量 ----
            // 原版 s11_game_ai_force.cpp:177-206：按部队所在地格的所属据点归并。
            for (int i = 0; i < scenario.troopsSet.Count; i++)
            {
                Troop troop = scenario.troopsSet[i];
                if (troop == null || !troop.IsAlive)
                    continue;
                City owner = FindOutpostOfTroop(troop, scenario);
                if (owner == null)
                    continue;
                OutpostInfo info = OutpostRuntime.Get(owner.Id);
                if (troop.BelongForce == force)
                {
                    info.ownUnitCount++;
                }
                else
                {
                    if (troop.BelongForce != null && troop.BelongForce.IsPlayer)
                        info.playerUnitCount++;
                    if (troop.BelongForce == null || force.IsEnemy(troop.BelongForce))
                    {
                        info.enemyUnitCount++;
                        // 邻接据点的"周边敌军数"：原版 s11_game_ai_force.cpp:197-203
                        for (int n = 0; n < owner.NeighborList.Count; n++)
                        {
                            City nb = owner.NeighborList[n];
                            if (nb == null || !nb.IsAlive)
                                continue;
                            OutpostRuntime.Get(nb.Id).neighborEnemyUnitCount++;
                        }
                    }
                }
            }

            // ---- 步骤 3：逐据点计算战场环境与收支 ----
            // 原版 s11_game_ai_force.cpp:207-257
            List<City> ownOutpost = new List<City>();
            force.ForEachCityBase(c =>
            {
                if (c != null && c.IsAlive)
                    ownOutpost.Add(c);
            });

            for (int i = 0; i < ownOutpost.Count; i++)
            {
                City city = ownOutpost[i];
                OutpostInfo info = OutpostRuntime.Get(city.Id);

                // 据点 AI 的公共预处理：新调度路径不再走 City.AIPrepare（那是旧命令链的入口），
                // 因此这里补上它原本承担的三件事，否则 AIAttack / AIReinforce 拿不到敌军快照。
                city.PrepareEnemiesInfo(scenario);
                city.UpdateActiveTroopTypes();
                city.UpdateFightPower();

                // 3~5 格内的敌军 —— s11_game_ai_force.cpp:220-221：
                //     exist_enemy3 = building_has_enemy(building)                // 城 3 / 港关 2
                //     exist_enemy5 = map_has_enemy(pos, 都市 ? 5 : 4, building)  // **纯地图半径**
                // 两者共同点：以**据点坐标为中心的地图格距离**，不要求敌军站在本城区域内。
                //
                // 【原实现 Bug】用 city.IsEnemiesRound(n) 查表，而那张表由
                // PrepareEnemiesInfo 遍历 areaCellList（本城直辖格）填充 ——
                // 敌军必须**站在城域内**才被计入。城域只是城周一圈的领地，
                // 敌军压在城边但没踏进城域时（最常见的前线态势）查表恒为 false，
                // 该判 Battle 的城判不出来 → 前线城被当成可运输的后方，
                // 出现"一边往小城送兵、一边把兵运回主城"的对冲。
                // HasEnemyNearby（城 3/港 2）与 HasEnemyInRange（城 5/港 4）
                // 都是纯坐标距离扫描，语义与原版一致。
                info.existEnemy3 = city.HasEnemyNearby();
                info.existEnemy5 = city.HasEnemyInRange(city.CenterCell, city.IsCity() ? 5 : 4);

                // 邻接敌方据点数量：原版 s11_game_ai_force.cpp:222-248 的 attack_dest_building_list
                CountNeighborEnemyOutpost(city, force, info);

                // 收支：原版 get_gold_revenue / get_gold_expenses / get_food_harvest / get_food_use
                // 对应本项目 City.BaseGainGold / GoldCost / BaseGainFood / FoodCost
                info.goldRevenue = city.BaseGainGold;
                info.goldExpenses = city.GoldCost(scenario);
                info.goldIncome = info.goldRevenue - info.goldExpenses;
                info.foodHarvest = city.BaseGainFood;
                info.foodUse = city.FoodCost(scenario);
                info.foodIncome = info.foodHarvest - info.foodUse;

                // 兵力上限：原版 ai_table_calc_expected_deployable_troops(food, food_income, 20)
                // 公式见 s11_sys_scen_ai.cpp:318-323 —— (food + food_income) * 10 / turns
                info.maxTroops = CalcExpectedDeployableTroops(city.food, info.foodIncome, 20);
                info.maxUnitCount = info.maxTroops / 7500;
            }

            // ---- 步骤 4：敌方本阵（阵/砦）与敌方军事设施 ----
            // 原版 s11_game_ai_force.cpp:258-292
            //   · FacilityId_Den / FacilityId_Base 建在我方城域内 → 记为该据点的 mainCamp
            //   · is_military_type 的敌方建筑 → 所属据点 enemy_facility_count++
            // 本项目把"阵/砦"合并为 BuildingKindType.Camp（见 BuildingKindType.cs:68-71），
            // 因此 mainCamp 与军事设施统计共用同一次遍历。
            for (int i = 0; i < ownOutpost.Count; i++)
            {
                City city = ownOutpost[i];
                OutpostInfo info = OutpostRuntime.Get(city.Id);
                if (city.allBuildings == null)
                    continue;
                for (int b = 0; b < city.allBuildings.Count; b++)
                {
                    Building building = city.allBuildings[b];
                    if (building == null || !building.IsAlive)
                        continue;
                    Force owner = building.BelongForce;
                    if (owner != null && !force.IsEnemy(owner))
                        continue;
                    if (building.BuildingType == null)
                        continue;

                    // 【原版对齐】s11_game_ai_force.cpp:266-283：阵 / 砦（根城）记 nejiro。
                    if (building.BuildingType.kind == (int)BuildingKindType.Camp)
                    {
                        info.mainCamp = building.Id;
                    }
                    // 【原版对齐】s11_game_ai_force.cpp:285-290 的 `is_military_type()`：
                    // **所有**军事类型设施（majorType == Military：阵 / 砦 / 城塞 / 箭楼 /
                    // 连弩楼 / 投石台等）都给归属据点 enemy_facility_count++。
                    // 旧实现只认 Camp 一种，敌方箭楼 / 投石台压境时判不出 Battle，
                    // 该城被当成"和平后方"继续运输，又是一条对冲来源。
                    // Camp 若数据上就是 Military，这里与上面各记一次，与原版一致
                    // （原版根城同样既设 nejiro 又因 is_military_type 计一次）。
                    if (building.BuildingType.IsMilitary)
                    {
                        info.enemyFacilityCount++;
                    }
                }
            }

            // ---- 步骤 4b：敌方 / 无主根城（原版 FacilityId_Den / Base）----
            // 原版 s11_game_ai_force.cpp:258-283 扫的是**全图建筑池**，用
            // `building->get_area_city_id()` 反查领地城：
            //   · 根城落在我方城域（`city->get_force_id() == src_force_id`）→ 记为该据点的 nejiro；
            //   · 该城无主或是我方 → 还要把根城记到它下属的关 / 港上（:275-283）。
            // 本项目根城**不进 City.allBuildings**（否则城陷落时会被 ChangeCorps 改归属，
            // 见 BanditCampPlacer.CreateCamp 的注释），所以上面步骤 4 遍历 allBuildings
            // 永远扫不到它们 —— 必须单独扫 buildingSet，否则 mainCamp 恒为 -1，
            // 据点状态永远不会因为"领地里长了异族老巢"升到 Battle，AI 也就不去清剿。
            if (scenario.buildingSet != null)
            {
                for (int i = 0; i < scenario.buildingSet.Count; i++)
                {
                    Building camp = scenario.buildingSet[i];
                    if (!BanditCampPlacer.IsRaiderCamp(camp))
                        continue;

                    // 只关心敌方 / 无主的根城（原版 :263）
                    Force campOwner = camp.BelongForce;
                    if (campOwner != null && (campOwner == force || !force.IsEnemy(campOwner)))
                        continue;

                    City area = BanditCampPlacer.GetAreaCity(camp);
                    if (area == null || !area.IsAlive)
                        continue;

                    if (area.BelongForce == force)
                    {
                        OutpostInfo campInfo = OutpostRuntime.Get(area.Id);
                        campInfo.mainCamp = camp.Id;
                        // 原版根城（FacilityId_Base / Den）的 facility_type 是 Military，
                        // 所以紧接着的 `if (building->is_military_type())` 分支（:285-291）
                        // 还会再给它所属据点 enemy_facility_count++ —— 这里一并补上。
                        campInfo.enemyFacilityCount++;
                    }

                    // 下属关 / 港（原版 :275-283）
                    if (area.BelongForce == null || area.BelongForce == force)
                    {
                        MarkCampOnChildren(area.portList, camp.Id, force);
                        MarkCampOnChildren(area.gateList, camp.Id, force);
                    }
                }
            }

            // ---- 步骤 5：距国境的距离 ----
            // 原版 s11_game_ai_force.cpp:293-308：以"有敌邻的据点"为 0，向己方据点扩散最短跳数。
            ComputeDistanceFromBorder(ownOutpost, force);

            // ---- 步骤 6：状态归类与补给判定 ----
            // 原版 s11_game_ai_force.cpp:309-343
            for (int i = 0; i < OutpostRuntime.stateCount.Length; i++)
                OutpostRuntime.stateCount[i] = 0;

            for (int i = 0; i < ownOutpost.Count; i++)
            {
                City city = ownOutpost[i];
                OutpostInfo info = OutpostRuntime.Get(city.Id);

                OutpostState state;
                if (info.existEnemy3 || info.existEnemy5 || info.enemyFacilityCount > 0
                    || info.mainCamp >= 0 || info.enemyUnitCount > 0)
                    state = OutpostState.Battle;
                else if (info.neighborEnemyOutpostCount > 0)
                    state = OutpostState.Front;
                else if (info.distanceFromBorder == 1)
                    state = OutpostState.Middle;
                else
                    state = OutpostState.Rear;
                info.state = state;

                // 需要的最小武将数：前线 / 战斗 / 都市 —— s11_game_ai_force.cpp:326-327
                if (state == OutpostState.Front || state == OutpostState.Battle || city.IsCity())
                    info.minPersonCount = 3 + info.neighborEnemyOutpostCount * 2;

                OutpostRuntime.stateCount[(int)state]++;

                // 前线补给判定 —— s11_game_ai_force.cpp:329-342
                if (state == OutpostState.Front)
                {
                    int gold = city.gold + info.goldIncome * OutpostRuntime.GoldReserveTurn;
                    int food = city.food + info.foodIncome * OutpostRuntime.FoodReserveTurn;
                    if (gold < 0 || food < 0)
                        info.shortage = true;

                    // 关隘 / 港口：按人数与统率推算应有的驻军
                    if (!city.IsCity())
                    {
                        int personCount = System.Math.Min(info.personCount, info.minPersonCount);
                        int requiredTroops = System.Math.Min(personCount * 5000,
                            GetMaxCommandSum(city, personCount));
                        if (city.troops < requiredTroops)
                            info.shortage = true;
                    }
                }
            }

            if (AIConfig.Instance.logOutpostAI)
            {
                Sango.Log.Info($"*[据点态势]{force.Name} 后{OutpostRuntime.stateCount[(int)OutpostState.Rear]} " +
                    $"中{OutpostRuntime.stateCount[(int)OutpostState.Middle]} " +
                    $"前{OutpostRuntime.stateCount[(int)OutpostState.Front]} " +
                    $"战{OutpostRuntime.stateCount[(int)OutpostState.Battle]} " +
                    $"据点{OutpostRuntime.outposts.Count}");
            }
        }

        /// <summary>
        /// 指派据点守将。
        ///
        /// 对齐出处：s11_game_ai_force.cpp:700-761 set_guard。
        /// 原版先处理"拥有异民族抑制特技但被派到别处"的武将，再处理普通据点，
        /// 最后把空据点统一交给 place_guard 按治安升序补人。本项目的特技分派（set_guard 前半段）
        /// 依赖 ai_table_get_skill_area_building_list，暂无对应索引表，本阶段只实现后半段。
        /// </summary>
        /// <param name="force">当前势力</param>
        /// <param name="scenario">场景对象</param>
        public static void SetGuard(Force force, Scenario scenario)
        {
            if (force.guardPersonIds == null)
                force.guardPersonIds = new Dictionary<int, int>();

            List<City> emptyList = new List<City>();

            force.ForEachCityBase(c =>
            {
                if (c == null || !c.IsAlive)
                    return;

                // 已经有守将且仍在城内 → 保留
                int guardId;
                Person guard = null;
                if (force.guardPersonIds.TryGetValue(c.Id, out guardId))
                    guard = scenario.personSet.Get(guardId);
                if (guard != null && guard.IsAlive && guard.CurrentCity == c && guard.IsFree)
                    return;

                // 城内挑一个空闲武将（统率越高越优先，避免把猛将钉在城里）
                // 原版 据点可下令人列表 + get_guard_stat_score
                Person best = null;
                int bestScore = int.MinValue;
                for (int i = 0; i < c.freePersons.Count; i++)
                {
                    Person p = c.freePersons[i];
                    if (p == null || !p.IsAlive)
                        continue;
                    int score = GetGuardStatScore(p);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = p;
                    }
                }
                if (best != null)
                    force.guardPersonIds[c.Id] = best.Id;
                else if (!force.IsPlayer || (!IsPlayerCaptainCity(c) && !IsPersonForbidden(c)))
                    emptyList.Add(c);
            });

            // 空据点：按治安升序（治安越差越优先补人），从其它据点的闲置武将里调
            // 原版 s11_game_ai_force.cpp:763-795 place_guard：
            //   距离近的优先，距离相同时 get_guard_stat_score 大者在前（:786-788 `a_score >= b_score`）
            //   —— score 大 = 能力低（s11_game_ai.h:173 "능력치가 높을 수록 낮음"），即不拿猛将守空城
            if (emptyList.Count == 0)
                return;

            emptyList.Sort((a, b) =>
            {
                int c = a.security.CompareTo(b.security);
                return c != 0 ? c : a.Id.CompareTo(b.Id);
            });

            // 已经担任别处守将的武将不动。原写法对每个候选人都遍历一遍 guardPersonIds
            // （O(候选人数 × 据点数)），这里先摊平成 HashSet，降为 O(候选人数)。
            HashSet<int> guardIds = new HashSet<int>();
            foreach (KeyValuePair<int, int> kv in force.guardPersonIds)
                guardIds.Add(kv.Value);

            List<Person> candidates = new List<Person>();
            for (int i = 0; i < scenario.personSet.Count; i++)
            {
                Person p = scenario.personSet[i];
                if (p == null || !p.IsAlive || p.BelongForce != force)
                    continue;
                if (p.state == (int)PersonStateType.Prisoner || !p.IsFree)
                    continue;
                if (guardIds.Contains(p.Id))
                    continue;
                if (force.IsPlayer)
                {
                    City srcCity = p.BelongCity ?? p.CurrentCity;
                    if (srcCity == null || IsPlayerCaptainCity(srcCity) || IsPersonForbidden(srcCity))
                        continue;
                }
                candidates.Add(p);
            }

            // 守将评分只取决于武将五维，与目标据点无关 —— 先算一次缓存下来。
            // 原写法在"空据点 × 候选人"的双层循环里把同一批人的五维重复读了 emptyList.Count 遍，
            // Profiler 中 GetGuardStatScore 是 SetGuard 里调用次数最多的一项。
            List<int> candidateScores = new List<int>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
                candidateScores.Add(GetGuardStatScore(candidates[i]));

            for (int i = 0; i < emptyList.Count; i++)
            {
                if (candidates.Count == 0)
                    break;
                City city = emptyList[i];
                Person pick = null;
                int pickIndex = -1;
                int pickDistance = int.MaxValue;
                int pickScore = int.MinValue;
                for (int j = 0; j < candidates.Count; j++)
                {
                    Person p = candidates[j];
                    City from = p.BelongCity ?? p.CurrentCity;
                    if (force.IsPlayer && (from == null || from.BelongCorps != city.BelongCorps))
                        continue;
                    int distance = from == null ? int.MaxValue : GetCityDistance(city, from);
                    int score = candidateScores[j];
                    // 距离相同取 score 最大者（能力最低）——对齐原版 place_guard :786-788
                    if (distance < pickDistance || (distance == pickDistance && score > pickScore))
                    {
                        pick = p;
                        pickIndex = j;
                        pickDistance = distance;
                        pickScore = score;
                    }
                }
                if (pick == null)
                    continue;
                force.guardPersonIds[city.Id] = pick.Id;
                // 两个列表同索引同顺序，必须一起移除，否则后面的评分会串位
                candidates.RemoveAt(pickIndex);
                candidateScores.RemoveAt(pickIndex);
            }
        }

        /// <summary>
        /// 守将适配度评分：数值越高越不适合当守将（原版语义如此，取 max 反而选到能力最低的）。
        ///
        /// 对齐出处：s11_game_ai_force.cpp:797-814 get_guard_stat_score。
        /// <code>
        /// int n = get_max_person_stat();
        /// if (leadership &lt; 60) n = leadership + 40;
        /// for (i in 所有属性) { if (leadership &lt;= 69) continue; n -= max(stat - 69, 0); }
        /// </code>
        /// 注意：原版这段有明显可疑处（循环里判断的是 leadership 而不是当前 stat，见 s11_suspicious(2) 注释），
        /// 这里按原版**实际执行**的逻辑搬运，不做"修正"。
        /// </summary>
        /// <param name="person">武将</param>
        /// <returns>评分</returns>
        public static int GetGuardStatScore(Person person)
        {
            if (person == null)
                return int.MaxValue;

            // 【性能】原版循环体里判断的是 leadership 而不是当前 stat（见方法注释），
            // 因此"统率 ≤ 69 就整段跳过"与逐项 continue 完全等价，这里提到循环外。
            // 五维直接逐项读取，不再用 int[] 中转：那个临时数组每次调用分配 52 字节，
            // 而本方法在 set_guard / place_guard 的双层循环里是单帧数百次量级的调用，
            // Profiler 中占到 SetGuard 全部 22.9 KB GC 分配。
            int maxStat = 100;
            int leadership = person.Command;
            int n = maxStat;
            if (leadership < 60)
                n = leadership + 40;
            if (leadership <= 69)
                return n;

            n -= System.Math.Max(leadership - 69, 0);
            n -= System.Math.Max(person.Strength - 69, 0);
            n -= System.Math.Max(person.Intelligence - 69, 0);
            n -= System.Math.Max(person.Politics - 69, 0);
            n -= System.Math.Max(person.Glamour - 69, 0);
            return n;
        }

        /// <summary>
        /// 据点内可带兵统率之和（取前 N 名武将）。
        ///
        /// 对齐出处：s11_sys_scen_ai.cpp:1629-1644 System::ai_table_get_max_command_sum。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="maxPersonCount">最多统计的武将数</param>
        /// <returns>统率之和</returns>
        public static int GetMaxCommandSum(City city, int maxPersonCount)
        {
            if (city == null || maxPersonCount <= 0)
                return 0;

            List<int> commands = new List<int>();
            for (int i = 0; i < city.allPersons.Count; i++)
            {
                Person p = city.allPersons[i];
                if (p == null || !p.IsAlive)
                    continue;
                if (p.state == (int)PersonStateType.Prisoner)
                    continue;
                commands.Add(p.Command);
            }
            if (commands.Count == 0)
                return 0;

            commands.Sort((a, b) => b.CompareTo(a));
            int n = 0;
            int count = System.Math.Min(maxPersonCount, commands.Count);
            for (int i = 0; i < count; i++)
                n += commands[i];
            return n;
        }

        /// <summary>
        /// 按粮食推算可出兵数量。
        ///
        /// 对齐出处：s11_sys_scen_ai.cpp:318-323 System::ai_table_calc_expected_deployable_troops。
        /// <code>if (turns &gt; 0 and (food + food_income) &gt; 0) return (food + food_income) * 10 / turns;</code>
        /// </summary>
        /// <param name="food">现有粮食</param>
        /// <param name="foodIncome">每回合粮食净增</param>
        /// <param name="turns">预期支撑回合数</param>
        /// <returns>可出兵数</returns>
        public static int CalcExpectedDeployableTroops(int food, int foodIncome, int turns)
        {
            if (turns > 0 && (food + foodIncome) > 0)
                return (food + foodIncome) * 10 / turns;
            return 0;
        }

        /// <summary>
        /// 按粮食推算可供养回合数。
        ///
        /// 对齐出处：s11_sys_scen_ai.cpp:325-330 System::ai_table_calc_expected_food_use。
        /// <code>if (turns &gt; 0) return turns * (troops / 10);</code>
        /// </summary>
        /// <param name="troops">兵力</param>
        /// <param name="turns">回合数</param>
        /// <returns>粮食消耗</returns>
        public static int CalcExpectedFoodUse(int troops, int turns)
        {
            if (turns > 0)
                return turns * (troops / 10);
            return 0;
        }

        /// <summary>
        /// 统计邻接敌方（含无主）据点数量。
        ///
        /// 对齐出处：s11_game_ai_force.cpp:222-248。
        /// 原版用 ai_table_get_attack_dest_building_list(id, 1 + (都市?2:0), false) 取可达邻接据点，
        /// 再按"敌方 / 空城 / 不可达"三种情况累加。本项目直接用 City.NeighborList，
        /// 语义等价（都是地图邻接关系）。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="force">当前势力</param>
        /// <param name="info">据点态势数据</param>
        static void CountNeighborEnemyOutpost(City city, Force force, OutpostInfo info)
        {
            if (city.NeighborList == null)
                return;

            // 原版范围：s11_game_ai_force.cpp:222
            //   ai_table_get_attack_dest_building_list(id, 1 + (都市 ? 2 : 0), false)
            //   —— **都市 3 跳 / 港关 1 跳**，且列表不限阵营（敌方 / 无主都在内）。
            // 【旧实现 Bug】只扫 1 跳 NeighborList，都市的前线判定比原版窄两圈：
            // 敌人隔着中间据点时，该城判不出 Front，distanceFromBorder 的 BFS 起点也变少，
            // 前线城被误判成"后方"就会往外运兵，与主城的支援形成对冲。
            int maxDepth = city.IsCity() ? 3 : 1;

            Dictionary<int, int> dist = new Dictionary<int, int>();
            Queue<City> queue = new Queue<City>();
            dist[city.Id] = 0;
            queue.Enqueue(city);

            bool empty = false;
            while (queue.Count > 0)
            {
                City cur = queue.Dequeue();
                int d = dist[cur.Id];
                if (d >= maxDepth)
                    continue;
                if (cur.NeighborList == null)
                    continue;
                for (int i = 0; i < cur.NeighborList.Count; i++)
                {
                    City nb = cur.NeighborList[i];
                    if (nb == null || !nb.IsAlive)
                        continue;
                    if (dist.ContainsKey(nb.Id))
                        continue;
                    dist[nb.Id] = d + 1;
                    queue.Enqueue(nb);

                    // 对齐 :229-246：敌方据点逐个累加，无主据点记布尔最后统一 +1
                    Force nbForce = nb.BelongForce;
                    if (nbForce == null)
                    {
                        // 无主据点：原版算作"可以打"
                        empty = true;
                    }
                    else if (nbForce != force && force.IsEnemy(nbForce))
                    {
                        // 【架构差异】原版在 is_enemy 命中后还要过
                        // ai_table_is_reachable_neighbor（考虑部队阻挡的可达表），
                        // 不可达的记 unreachable_enemy、同样只 +1。本项目没有该表，
                        // NeighborList 邻接即视为可达，unreachable 分支恒不触发。
                        info.neighborEnemyOutpostCount++;
                    }
                }
            }
            if (empty)
                info.neighborEnemyOutpostCount++;
        }

        /// <summary>
        /// 计算各据点距国境的距离（跳数）。
        ///
        /// 对齐出处：s11_game_ai_force.cpp:293-308：
        /// 有敌邻的据点为 0，其余据点取"到任一 0 号据点的最短跳数"。
        /// 原版用 据点距离表 的预计算距离表，这里用据点邻接图 BFS，
        /// 语义一致（都是图上最短路径），差异是原版距离表含地形代价，本阶段用跳数近似。
        /// </summary>
        /// <param name="ownOutpost">本方据点列表</param>
        /// <param name="force">当前势力</param>
        static void ComputeDistanceFromBorder(List<City> ownOutpost, Force force)
        {
            Queue<City> queue = new Queue<City>();
            for (int i = 0; i < ownOutpost.Count; i++)
            {
                City city = ownOutpost[i];
                OutpostInfo info = OutpostRuntime.Get(city.Id);
                if (info.neighborEnemyOutpostCount > 0)
                {
                    info.distanceFromBorder = 0;
                    queue.Enqueue(city);
                }
            }

            // 说明：原版只对"有敌邻的据点"做 distance=0，且默认 distance 是 int.MaxValue，
            // 因此完全内陆的势力（没有任何邻接敌人）所有据点都保持 MaxValue → 全部判为 Rear。
            while (queue.Count > 0)
            {
                City current = queue.Dequeue();
                OutpostInfo curInfo = OutpostRuntime.Get(current.Id);
                if (current.NeighborList == null)
                    continue;
                for (int i = 0; i < current.NeighborList.Count; i++)
                {
                    City nb = current.NeighborList[i];
                    if (nb == null || !nb.IsAlive)
                        continue;
                    if (nb.BelongForce != force)
                        continue;
                    OutpostInfo nbInfo = OutpostRuntime.Get(nb.Id);
                    int next = curInfo.distanceFromBorder + 1;
                    if (next < nbInfo.distanceFromBorder)
                    {
                        nbInfo.distanceFromBorder = next;
                        queue.Enqueue(nb);
                    }
                }
            }
        }

        /// <summary>
        /// 找出部队当前所在地格归属的据点（原版 <c>hex.get_area_building_id(false)</c>）。
        /// </summary>
        /// <param name="troop">部队</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>归属据点，找不到返回 null</returns>
        static City FindOutpostOfTroop(Troop troop, Scenario scenario)
        {
            if (troop == null || troop.cell == null)
                return null;

            // 站在据点格上：直接归该据点
            if (troop.cell.building is City)
                return troop.cell.building as City;

            // 辖区归属：对应原版 hex.get_area_building_id(false)（s11_scen_map_hex.cpp:86-89），
            // Cell.BelongCity 就是那份预计算表。注意这里**不归并到母城** ——
            // 原版传的是 effective=false，关隘 / 港口辖区的部队就归该关隘。
            return troop.cell.BelongCity;
        }

        /// <summary>
        /// 把根城 Id 记到主城下属的关 / 港据点上，对齐原版 s11_game_ai_force.cpp:275-283：
        /// 根城在"无主城 / 我方城"的领地里时，该城下属的关港也要跟着进入战斗状态
        /// （否则关港的 AI 看不到自己辖区里的异族老巢，只会在原地不动）。
        /// </summary>
        /// <typeparam name="T">关 / 港类型（Gate / Port）</typeparam>
        /// <param name="children">下属据点列表</param>
        /// <param name="campId">根城建筑 Id</param>
        /// <param name="force">我方势力</param>
        static void MarkCampOnChildren<T>(List<T> children, int campId, Force force) where T : City
        {
            if (children == null)
                return;

            for (int i = 0; i < children.Count; i++)
            {
                City child = children[i];
                if (child == null || !child.IsAlive)
                    continue;
                if (child.BelongForce != force)
                    continue;
                OutpostRuntime.Get(child.Id).mainCamp = campId;
            }
        }

        /// <summary>
        /// 两个据点之间的距离（同城为 0）。用于守将调派的就近原则。
        /// </summary>
        /// <param name="a">据点 A</param>
        /// <param name="b">据点 B</param>
        /// <returns>距离</returns>
        static int GetCityDistance(City a, City b)
        {
            if (a == null || b == null)
                return int.MaxValue;
            if (a == b)
                return 0;
            if (a.CenterCell == null || b.CenterCell == null || Scenario.Cur?.Map == null)
                return int.MaxValue;
            return Scenario.Cur.Map.Distance(a.CenterCell, b.CenterCell);
        }
    }
}
