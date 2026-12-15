/*
 * 文件名：ForceAICommand.cs
 * 描述：势力级 AI 命令 —— force_command 的九步顺序（ForceAI 的 partial 分支）。
 *
 * 对齐出处：Open311（D:\open311\s11）
 *   · 命令顺序总表 —— s11_game_ai_force_cmd.cpp:127-201  force_command
 *   · 流放俘虏     —— s11_game_ai_force_cmd.cpp:203-256  force_banish
 *   · 封官         —— s11_game_ai_force_cmd.cpp:258-274  force_ranks
 *   · 军师任命     —— s11_game_ai_force_cmd.cpp:276-304  force_strategist
 *   · 军团重编     —— s11_game_ai_force_cmd.cpp:306-354  force_districts
 *   · 人事（召唤守将 + 授宝）—— s11_game_ai_force_cmd.cpp:356-461
 *
 * 与 Force.cs 的 AIPrepare 对照表（原版顺序 → 本项目落点 → 状态）：
 *   ① force_banish          → AIForceBanish      ✅
 *   ② force_ranks           → AIForceRanks       ✅
 *   ③ force_strategist      → AIForceStrategist  ✅
 *   ④ force_districts       → AIForceDistricts   ✅
 *   ⑤ force_personnel       → 部分（守将召唤不适用本项目）
 *   ⑥ force_diplomacy       → ForceAI.AIDiplomacy ✅（已存在）
 *   ⑦ force_research_tech   → ForceAI.AITechniques ✅（已存在）
 *   ⑧ force_research_ability→ AIForceResearchAbility ✅（Ability 表已建，走 AbilityStudySystem）
 *   ⑨ force_learn           → AIForceLearn       ✅（三段：基础能力/兵种适性/特技）
 */

using System;
using System.Collections.Generic;

namespace Sango.Core
{
    public partial class ForceAI
    {
        /// <summary>
        /// 流放俘虏：把"关久了、没价值、也劝不动"的俘虏放回去。
        ///
        /// 对齐出处：s11_game_ai_force_cmd.cpp:203-256 force_banish。
        /// 判定链（每座据点每回合最多放一个）：
        ///   ① 50% 概率才处理
        ///   ② 本据点金收支为正 → 关押 &gt;10 回合、且 rand(timer*4, 上限50) 命中
        ///      收支为负 → 关押 &gt;4 回合、且 rand(timer*5) 命中
        ///   ③ 四项能力任一 ≥80 的（有才）不流放
        ///   ④ 君主能说服（劝降概率 ≥10%）的不流放
        /// </summary>
        /// <param name="force">当前势力</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否处理完成</returns>
        public static bool AIForceBanish(Force force, Scenario scenario)
        {
            if (force == null || scenario == null)
                return true;

            Person governor = force.mGovernor;
            if (governor == null)
                return true;

            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive || city.BelongForce != force)
                    continue;
                if (city.captiveList == null || city.captiveList.Count == 0)
                    continue;

                OutpostInfo info = OutpostRuntime.Find(city.Id);
                int goldIncome = info != null ? info.goldIncome : 0;

                for (int p = 0; p < city.captiveList.Count; p++)
                {
                    Person captive = city.captiveList[p];
                    if (captive == null || !captive.IsAlive || !captive.IsPrisoner)
                        continue;
                    // 有任务在身（正被押送 / 被审讯）的不处理 —— :219
                    if (captive.missionType != (int)MissionType.None)
                        continue;
                    if (!GameRandom.Chance(50))
                        continue;

                    // 关押时长门槛 —— :221-234
                    //   收支为正 → 关押 >10 月，且 rand(min(timer*4, 50)) 命中
                    //   收支为负 → 关押 >4 月，且 rand(timer*5) 命中
                    int prisonTimer = captive.prisonTimer;
                    if (goldIncome > 0)
                    {
                        if (prisonTimer <= 10)
                            continue;
                        if (!GameRandom.Chance(System.Math.Min(prisonTimer * 4, 50)))
                            continue;
                    }
                    else
                    {
                        if (prisonTimer <= 4)
                            continue;
                        if (!GameRandom.Chance(prisonTimer * 5))
                            continue;
                    }

                    // 有才的不放 —— :235-245
                    if (IsTalentPerson(captive))
                        continue;

                    // 劝得动的不放（留着招降）—— :246-248
                    if (GetPersuasionChance(captive, governor) >= 10)
                        continue;

                    // 释放：与原版 banish 同语义（离城、回到原势力或下野）
                    PersonStateSystem.Release(captive, city, PersonChangeReason.Released);
                    Sango.Log.Info($"*[势力AI]{force.Name} 流放俘虏 {captive.Name}");
                    // 每座据点每回合只放一个 —— :250-251
                    break;
                }
            }
            return true;
        }

        /// <summary>
        /// 封官：每 3 回合错峰调整一次官职。
        ///
        /// 对齐出处：s11_game_ai_force_cmd.cpp:258-274 force_ranks。
        /// <code>
        /// if (turn &lt;= 1 or turn % 3 == force_id % 3) { auto_ranks(...); }
        /// </code>
        /// 本项目实际的官职分配在 <see cref="AISetOfficial"/>，这里只补"错峰"这一层节奏，
        /// 避免每回合重排官职导致同一名武将的官职反复抖动。
        /// 黄巾 / 山贼势力的封官禁则在 <see cref="AISetOfficial"/> 开头（原版 260-261 行）。
        /// </summary>
        /// <param name="force">当前势力</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否处理完成</returns>
        public static bool AIForceRanks(Force force, Scenario scenario)
        {
            if (force == null || scenario == null)
                return true;

            int turn = scenario.TurnCount;
            if (turn <= 1 || turn % 3 == force.Id % 3)
                return AISetOfficial(force, scenario);
            return true;
        }

        /// <summary>
        /// 军师任命：全势力智力最高者担任军师（需超过现任且 &gt;69）。
        ///
        /// 对齐出处：s11_game_ai_force_cmd.cpp:276-304 force_strategist。
        /// <code>
        /// best = 69; if (old_gunshi alive) best = old.intelligence;
        /// 遍历本势力非君主非俘虏者，找 intelligence &gt; best 的；
        /// 找到就 commander_-&gt;strategist(旧, 新)。
        /// </code>
        /// <para>
        /// 【为什么必须有】军师智力直接决定军团每回合的行动力倍率
        /// （见 Corps.AddActionPoint 的 counsellorFactor），没有这一步，AI 势力的
        /// 行动力永远按"无军师 = 1.0"算，比玩家少一截。
        /// </para>
        /// </summary>
        /// <param name="force">当前势力</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否处理完成</returns>
        public static bool AIForceStrategist(Force force, Scenario scenario)
        {
            if (force == null || scenario == null)
                return true;

            Person oldCounsellor = force.mCounsellor;
            int bestStat = 69;
            if (oldCounsellor != null && oldCounsellor.IsAlive && oldCounsellor.BelongForce == force)
                bestStat = oldCounsellor.Intelligence;

            Person newCounsellor = null;
            for (int i = 0; i < scenario.personSet.Count; i++)
            {
                Person person = scenario.personSet[i];
                if (person == null || !person.IsAlive)
                    continue;
                if (person.BelongForce != force)
                    continue;
                // 君主不兼任军师 —— :286
                if (person == force.mGovernor)
                    continue;
                // 俘虏不任军师 —— :286
                if (person.state == (int)PersonStateType.Prisoner)
                    continue;

                if (person.Intelligence > bestStat)
                {
                    bestStat = person.Intelligence;
                    newCounsellor = person;
                }
            }

            if (newCounsellor == null)
                return true;

            // 对齐原版 force_strategist :295-302 走 commander_->strategist 委任管线，
            // 即复用 Force.ChangeCounsellor（内部同步持久化 Id + 广播 OnForceChangeCounsellor 事件，
            // 事件订阅者 ScenarioEventManager 依赖它触发 ForceChangeCounsellor 类剧情）
            force.ChangeCounsellor(newCounsellor);

            Sango.Log.Info($"*[势力AI]{force.Name} 任命 {newCounsellor.Name} 为军师（智力{newCounsellor.Intelligence}）");
            return true;
        }

        /// <summary>
        /// 军团重编：把过大的军团拆成两个。
        ///
        /// 对齐出处：s11_game_ai_force_cmd.cpp:306-354 force_districts，
        /// 配套 s11_game_ai_district_sep.cpp:5-206
        /// （district_sep_init / district_sep_need / district_sep_num / district_create）。
        /// 流程：
        ///   ① 统计各军团的城市数与"邻接敌据点数"
        ///   ② 需要拆分（或到了定期重排的回合）→ 先解散所有 2 号以后的军团
        ///   ③ 逐个重建：每次挑"城数最多"的军团，把它的城拆一半出去并编为新军团
        /// </summary>
        /// <param name="force">当前势力</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否处理完成</returns>
        public static bool AIForceDistricts(Force force, Scenario scenario)
        {
            if (force == null || scenario == null)
                return true;
            if (!AIConfig.Instance.useAutoCorpsSplit)
                return true;

            Person governor = force.mGovernor;
            // 【与原版的差异】原版 s11_game_ai_force_cmd.cpp:310-311 在君主不存活时
            // `return false`（中断整个势力 AI）。本项目命令队列是"返回 false 就原地重试同一条"，
            // 君主任缺失属于持久状态，照搬会让整条势力 AI 卡死在此，因此改为 return true（跳过）。
            if (governor == null)
                return true;
            City governorCity = governor.BelongCity ?? governor.CurrentCity;
            // 君主所在据点不是都市（出阵中 / 驻守港关）→ 不重编 —— :312-314
            if (governorCity == null || !governorCity.IsCity())
                return true;

            int[] cityCount;
            int[] enemyNear;
            bool need = ComputeCorpsSeparation(force, scenario, out cityCount, out enemyNear);

            // 定期重排：开战两年后，每月轮询一个势力强制重排一次 —— :320
            // 原版：get_elapsed_years() > 1 and force_id == (get_elapsed_months() % get_max_force_count())
            // 其中 elapsed_years = turn/36、elapsed_months = turn/3（s11_scen.cpp:509-517，turn 即旬）；
            // 本项目无原版的固定 max_force_count，以存活势力数轮询作为近似口径
            bool scheduled = scenario.TurnCount / 36 > 1
                && force.Id == (scenario.TurnCount / 3) % System.Math.Max(CountAliveForces(scenario), 1);
            if (!need && !scheduled)
                return true;

            // 先解散所有支军团 —— :323-333
            List<Corps> corpsList = new List<Corps>();
            for (int i = 0; i < scenario.corpsSet.Count; i++)
            {
                Corps corps = scenario.corpsSet[i];
                if (corps == null || !corps.IsAlive || corps.BelongForce != force)
                    continue;
                if (corps.number <= 1)
                    continue;
                corpsList.Add(corps);
            }
            for (int i = 0; i < corpsList.Count; i++)
                force.DeleteCorps(corpsList[i]);

            // 逐个重建 —— :334-351（原版 i = 1..MaxDistrictCount，共 MaxDistrictCount 次机会）
            ComputeCorpsSeparation(force, scenario, out cityCount, out enemyNear);
            for (int guard = 0; guard < MaxDistrictCount; guard++)
            {
                // 每轮先再判一次是否需要拆 —— :337-338
                if (!IsCorpsSeparationNeeded(cityCount))
                    break;
                // sep.district_count >= Force::MaxDistrictCount —— :339-340
                if (CountCorps(force, scenario) >= MaxDistrictCount)
                    break;

                // 源军团 = 城数最多者（含 1 号主军团），见 PickCorpsSeparationNumber
                int number = PickCorpsSeparationNumber(cityCount, enemyNear);
                if (number < 0)
                    break;

                // 城数 <= 2 的军团不拆，但原版是 **continue** 跳过、继续下一轮，
                // 不是 break 终止整轮重编 —— s11_game_ai_force_cmd.cpp:343-344
                if (cityCount[number] <= 2)
                    continue;

                // 新军团号取"最小空号"，不是源军团号 ——
                // s11_sys_scen_district.cpp:15 get_empty_sub_district_number(force)
                int newNumber = GetEmptyCorpsNumber(force, scenario);
                if (newNumber < 0)
                    break;

                // 单个军团拆分失败不中断整轮（原版 district_create 的失败分支只 return，
                // 由外层 for 继续尝试下一个编号）—— s11_game_ai_district_sep.cpp:74-79 / :121-122
                if (!CreateCorpsBySeparation(force, scenario, number, newNumber))
                    continue;

                // 重建后重新统计，避免同一轮里重复拆同一个军团 —— :350
                if (!ComputeCorpsSeparation(force, scenario, out cityCount, out enemyNear))
                    break;
            }
            return true;
        }

        /// <summary>原版最大军团数 —— Force::MaxDistrictCount</summary>
        // 【对齐原版】Force::MaxDistrictCount = 8（s11_scen.h:693）。
        // 原先是 6，导致 AI 最多只拆到 6 个军团；而 `ComputeCorpsSeparation` 又用
        // `corps.number > MaxDistrictCount` 过滤统计，玩家建的第 7、8 军团城池会被漏算，
        // total 偏小 → 拆分判定偏保守、拆分点算错。
        const int MaxDistrictCount = 8;

        /// <summary>
        /// 统计各军团的城市数与邻接敌据点数。
        /// 对齐 s11_game_ai_district_sep.cpp:5-24 district_sep_init。
        /// </summary>
        /// <returns>是否存在任何军团</returns>
        static bool ComputeCorpsSeparation(Force force, Scenario scenario, out int[] cityCount, out int[] enemyNear)
        {
            cityCount = new int[MaxDistrictCount + 1];
            enemyNear = new int[MaxDistrictCount + 1];
            bool any = false;

            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive || city.BelongForce != force)
                    continue;
                // 【只数城市，不数关港】原版 district_sep_init 遍历的是 city_pool
                // （s11_game_ai_district_sep.cpp:8-17），关港属于 kyoten/building，
                // 不进 city_count。把港关算进来会让"最远据点"落到只有港口的孤点上，
                // 拆出来的支军团摊不平城数 → 下回合 need 仍为真 → 反复解散重建。
                if (!city.IsCity())
                    continue;
                Corps corps = city.BelongCorps;
                if (corps == null || corps.number < 0 || corps.number > MaxDistrictCount)
                    continue;
                cityCount[corps.number]++;
                OutpostInfo info = OutpostRuntime.Find(city.Id);
                if (info != null)
                    enemyNear[corps.number] += info.neighborEnemyOutpostCount;
                any = true;
            }
            return any;
        }

        /// <summary>
        /// 是否需要拆分军团。
        /// 对齐 s11_game_ai_district_sep.cpp:26-40 district_sep_need。
        /// </summary>
        /// <param name="cityCount">各军团城数</param>
        /// <returns>是否需要</returns>
        static bool IsCorpsSeparationNeeded(int[] cityCount)
        {
            int total = 0;
            for (int i = 0; i <= MaxDistrictCount; i++)
                total += cityCount[i];

            int districtCount = System.Math.Min(total / 3, MaxDistrictCount);
            if (districtCount < 2)
                return false;

            int avg = total / districtCount;
            for (int i = 0; i <= MaxDistrictCount; i++)
            {
                if (cityCount[i] <= 0)
                    continue;
                if (cityCount[i] >= avg + 2)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 选出本轮要拆的源军团号：**城数最多**，城数相同取邻接敌据点多者。
        ///
        /// 对齐 s11_game_ai_district_sep.cpp:42-57 district_sep_num：
        /// <code>
        /// int i = 1;
        /// for (int j = 2; j &lt;= Force::MaxDistrictCount; j++) {
        ///     if (count[j] &lt;= count[i]) {
        ///         if (count[j] != count[i]) continue;   // j 城数更少 → 不换
        ///         if (enemy[j] &lt;= enemy[i]) continue;  // 城数相同但前线压力不更大 → 不换
        ///     }
        ///     i = j;
        /// }
        /// </code>
        /// 两点必须照搬，否则整个重编链路是"死"的：
        ///   ① 方向是"城数最多"，不是"城数最少" —— 要拆的本来就是过大的军团；
        ///   ② 起始编号是 **1** —— 解散完支军团后，唯一还有城的正是 1 号主军团，
        ///      从 2 号起找会一个都找不到，直接 return -1 让外层 break，
        ///      表现为"AI 势力永远建不出第 2 军团"。
        /// </summary>
        /// <param name="cityCount">各军团城数（下标即军团号）</param>
        /// <param name="enemyNear">各军团邻接敌据点数（下标即军团号）</param>
        /// <returns>源军团号；全势力没有城时返回 -1</returns>
        static int PickCorpsSeparationNumber(int[] cityCount, int[] enemyNear)
        {
            // 起始 i = 1，与原版一致
            int result = 1;
            for (int j = 2; j <= MaxDistrictCount; j++)
            {
                if (cityCount[j] <= cityCount[result])
                {
                    if (cityCount[j] != cityCount[result])
                        continue;
                    if (enemyNear[j] <= enemyNear[result])
                        continue;
                }
                result = j;
            }
            return cityCount[result] > 0 ? result : -1;
        }

        /// <summary>
        /// 取本势力"最小空闲军团号"（2 ~ MaxDistrictCount）。
        ///
        /// 对齐 s11_sys_scen_force.cpp:832-842 get_empty_sub_district_number：
        /// 从 1 号依次找第一个未占用的编号。本项目 1 号恒为君主直辖军团，
        /// 且 CreateCorps 不允许把 1 号让出去，因此从 2 号开始找。
        /// </summary>
        /// <param name="force">势力</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>空闲军团号；已满返回 -1</returns>
        static int GetEmptyCorpsNumber(Force force, Scenario scenario)
        {
            bool[] used = new bool[MaxDistrictCount + 1];
            for (int i = 0; i < scenario.corpsSet.Count; i++)
            {
                Corps corps = scenario.corpsSet[i];
                if (corps == null || !corps.IsAlive || corps.BelongForce != force)
                    continue;
                if (corps.number >= 1 && corps.number <= MaxDistrictCount)
                    used[corps.number] = true;
            }
            for (int i = 2; i <= MaxDistrictCount; i++)
            {
                if (!used[i])
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// 按拆分规则建立新军团。
        /// 对齐 s11_game_ai_district_sep.cpp:68-206 district_create。
        /// </summary>
        /// <param name="force">势力</param>
        /// <param name="scenario">场景对象</param>
        /// <param name="number">源军团号（被拆的那个）</param>
        /// <param name="newNumber">新军团号（必须为空号，不能复用源军团号）</param>
        /// <returns>是否建成</returns>
        static bool CreateCorpsBySeparation(Force force, Scenario scenario, int number, int newNumber)
        {
            // 源军团的都督必须存活 —— :73-75
            // 本项目 1 号军团不设都督（Corps.UpdateCommander 对 IsCaptainCorps 直接 return），
            // 因此 1 号退化为"以君主代行"，与原版 district 1 由君主直辖等价。
            Corps sourceCorps = force.FindCorpsByNumber(number);
            Person totoku = sourceCorps != null ? sourceCorps.mComander : null;
            if (totoku == null && number == 1)
                totoku = force.mGovernor;
            if (totoku == null)
                return false;

            // 都督原所属据点的城池不存活 → 视为无需处理（原版 return true）—— :76-79
            City oldCenter = totoku.BelongCity ?? totoku.CurrentCity;
            if (oldCenter == null || !oldCenter.IsAlive)
                return true;

            // 收集该军团的城市 —— :80-83
            List<City> source = new List<City>();
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive || city.BelongForce != force)
                    continue;
                // 【只取城市】原版 district_create 的源列表是 get_district_city_list(district)
                // （s11_game_ai_district_sep.cpp:80），返回的只有城市；关港不参与拆分，
                // 留在原军团里，随 district_dissolve 整体移交。
                if (!city.IsCity())
                    continue;
                if (city.BelongCorps == null || city.BelongCorps.number != number)
                    continue;
                source.Add(city);
            }
            if (source.Count <= 2)
                return false;

            // 找离都督城最远的城作为新中心 —— :84-120
            City newCenter = null;
            int bestDistance = -1;
            int bestBorder = int.MaxValue;
            int bestEnemyNear = -1;
            for (int i = 0; i < source.Count; i++)
            {
                City city = source[i];
                if (city == oldCenter)
                    continue;
                int distance = GetCityDistancePublic(oldCenter, city);
                if (newCenter == null
                    || distance > bestDistance
                    || (distance == bestDistance && GetBorder(city) < bestBorder)
                    || (distance == bestDistance && GetBorder(city) == bestBorder && GetEnemyNear(city) > bestEnemyNear))
                {
                    newCenter = city;
                    bestDistance = distance;
                    bestBorder = GetBorder(city);
                    bestEnemyNear = GetEnemyNear(city);
                }
            }
            if (newCenter == null)
                return false;

            // 划走约一半的城 —— :123-158
            List<City> newCityList = new List<City> { newCenter };
            source.Remove(newCenter);
            source.Remove(oldCenter);
            int count = source.Count - source.Count / 2;

            source.Sort((a, b) =>
            {
                int da = GetCityDistancePublic(a, newCenter);
                int db = GetCityDistancePublic(b, newCenter);
                if (da != db)
                    return da.CompareTo(db);
                return a.Id.CompareTo(b.Id);
            });

            for (int i = 0; i < source.Count && count > 0; i++)
            {
                City city = source[i];
                bool newNeighbor = IsNeighborCity(newCenter, city);
                bool oldNeighbor = IsNeighborCity(oldCenter, city);
                if (newNeighbor == oldNeighbor)
                {
                    if (GetCityDistancePublic(newCenter, city) > GetCityDistancePublic(oldCenter, city))
                        continue;
                }
                else if (!newNeighbor)
                {
                    continue;
                }
                newCityList.Add(city);
                count--;
            }

            // 【至少 2 座据点才值得独立成军】
            // 最远据点常常是港 / 关，它与其它据点往往既不"离新据点更近"、也不与新据点邻接
            // （上面的距离 / 邻接筛选会全部 continue），于是 newCityList 只剩 newCenter 一座。
            // 这样拆出来的支军团对"摊平城数分布"毫无帮助：need 下一回合仍为真，
            // 又要整轮解散重建 —— 日志里就会反复刷
            // 「第2军团解散 → 湖阳港 第二军团 -> 第一军团」。
            // 原版 district_create 走的是按距离排序后顺序取号（s11_game_ai_district_sep.cpp:123-158），
            // 不存在"只剩一座也能成军"的分支；这里按最小可用规模兜底，宁可不拆。
            if (newCityList.Count < 2)
                return false;

            // 新都督：功绩最高的太守 —— :159-173
            Person newGovernor = null;
            City actualCenter = null;
            for (int i = 0; i < newCityList.Count; i++)
            {
                City city = newCityList[i];
                if (city.Leader == null || !city.Leader.IsAlive)
                    continue;
                if (newGovernor == null || city.Leader.merit > newGovernor.merit)
                {
                    newGovernor = city.Leader;
                    actualCenter = city;
                }
            }
            if (newGovernor == null || actualCenter == null)
                return false;

            // 用空号建新军团 —— 原版 create_district 走 get_empty_sub_district_number，
            // 绝不能传源军团号：Force.CreateCorps 会直接 corps.number = number，
            // 传 1 就会再造一个"1 号军团"，IsCaptainCorps / FindCorpsByNumber / DeleteCorps(int) 全部错乱。
            force.CreateCorps(newNumber, newGovernor, newCityList);
            Sango.Log.Info($"*[势力AI]{force.Name} 从第{number}军团拆出第{newNumber}军团：都督 {newGovernor.Name}，城 {newCityList.Count} 座");
            return true;
        }

        /// <summary>取城距国境的距离（无态势数据时按 -1 处理）。</summary>
        static int GetBorder(City city)
        {
            OutpostInfo info = OutpostRuntime.Find(city.Id);
            return info != null ? info.distanceFromBorder : int.MaxValue;
        }

        /// <summary>取城邻接的敌据点数。</summary>
        static int GetEnemyNear(City city)
        {
            OutpostInfo info = OutpostRuntime.Find(city.Id);
            return info != null ? info.neighborEnemyOutpostCount : 0;
        }

        /// <summary>两城是否邻接。</summary>
        static bool IsNeighborCity(City a, City b)
        {
            if (a == null || b == null || a.NeighborList == null)
                return false;
            for (int i = 0; i < a.NeighborList.Count; i++)
            {
                if (a.NeighborList[i] == b)
                    return true;
            }
            return false;
        }

        /// <summary>两城之间的地格距离（供拆分算法使用）。</summary>
        static int GetCityDistancePublic(City a, City b)
        {
            if (a == null || b == null)
                return int.MaxValue;
            if (a == b)
                return 0;
            Scenario scenario = Scenario.Cur;
            if (a.CenterCell == null || b.CenterCell == null || scenario == null || scenario.Map == null)
                return int.MaxValue;
            return scenario.Map.Distance(a.CenterCell, b.CenterCell);
        }

        /// <summary>统计势力当前军团数。</summary>
        static int CountCorps(Force force, Scenario scenario)
        {
            int n = 0;
            for (int i = 0; i < scenario.corpsSet.Count; i++)
            {
                Corps corps = scenario.corpsSet[i];
                if (corps != null && corps.IsAlive && corps.BelongForce == force)
                    n++;
            }
            return n;
        }

        /// <summary>
        /// 势力内部表示"宝物栏"的槽位值（EquipmentKind 只定义了武器 0 / 铠甲 1 / 马匹 2）。
        /// </summary>
        const int EquipSlotTreasure = 3;

        /// <summary>
        /// 授宝与 AI 自动换装（势力级，每季度评估一次并按势力 Id 错峰）。
        ///
        /// 对齐出处：s11_game_ai_force_cmd.cpp:414-431 force_reward 与 :433-461 need_reward。
        /// 原版靠写死的 <c>ItemOwnerPreset</c>（武将-宝物对）决定"谁该拿什么"；
        /// 本项目改成读 <see cref="Personality.favoriteItemIds"/>（性格内嵌属性），
        /// 于是"关羽喜欢青龙偃月刀"只需给关羽那条性格数据填宝物 Id，无需改代码。
        ///
        /// <para>
        /// 【门槛】回合 ≥36、君主存活且空闲（<see cref="Person.IsFree"/>）、
        /// 按 <see cref="AIConfig.aiEquipStaggerPeriod"/> 以 <c>force.Id % period</c> 错峰评估，
        /// 避免所有 AI 势力在同一回合一起做授宝扫描而掉帧。
        /// <see cref="AIConfig.useAutoEquip"/> 关闭时退回原版"季度同一个回合"节拍，
        /// 且只做性格喜好授予，便于与旧行为做 A/B 对比。
        /// </para>
        /// <para>
        /// 【性格喜好优先】国库里凡被本势力任一存活武将的性格喜好的道具，都被视为
        /// "喜好保留"：只授予合法城内的喜好者（按国库列表顺序 → 人物表顺序查找），
        /// 通用自动换装不得把这类道具抢给非喜好者；若喜好者不在城 / 随军出征而不合法，
        /// 道具继续留在国库等待后续评估。
        /// </para>
        /// <para>
        /// 【自动换装】在性格喜好之后，对"本势力各城合法武将 × 国库非保留珍品"做
        /// 整数评分，选择正收益最高的一对调用 <see cref="ItemGrantRules.Grant"/>：
        ///   · 评分含五维加成权重、品级权重、性格喜好保护、装备特技差异、
        ///     有效兵种适配；权重来自 <see cref="AIConfig"/>；
        ///   · 收益 = 候选评分 − 当前同槽装备评分，必须 ≥ <see cref="AIConfig.aiEquipMinGain"/>；
        ///   · 淘汰科技未解锁、带 <c>actionEntities</c> 无法估值的道具，以及带特殊效果的当前装备；
        ///   · 每次成功授予消耗技巧点（规则仍由 <see cref="ItemGrantRules"/> 统一收口），
        ///     单次评估最多成功授予 <see cref="AIConfig.aiEquipMaxChangesPerReward"/> 件；
        ///   · 被替换的旧装备自动退回国库，因此下一轮评估可直接参与升级链。
        /// </para>
        /// <para>
        /// 【性能】只有通过错峰周期的那一回合才进入本方法的重逻辑；国库为空、
        /// 技巧点不足都会早退；全程不使用 LINQ，且通过预算限制单次评估的枚举次数，
        /// 保证不会出现某一个 AI 势力在回合内长时间卡住主线程。
        /// </para>
        /// <para>
        /// 【授予范围】候选武将与玩家授予完全一致：一律走
        /// <see cref="ItemGrantRules.IsGrantTarget"/> / <see cref="ItemGrantRules.Grant"/>
        /// 的资格校验，只处理城内在职（非在野、非俘虏、未随军出征）武将。
        /// 玩家势力默认不做自动换装（<see cref="AIConfig.useAutoEquipPlayerCorps"/> = false）。
        /// </para>
        /// </summary>
        /// <param name="force">当前势力</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否处理完成</returns>
        public static bool AIForceReward(Force force, Scenario scenario)
        {
            if (force == null || scenario == null)
                return true;

            AIConfig config = AIConfig.Instance;
            if (config == null)
                return true;

            // 玩家势力默认不参与 AI 自动换装（当前入口只在非玩家势力的 AIPrepare 中；
            // 这里显式再挡一道，避免将来事件或其他入口误触玩家势力）
            if (force.IsPlayer && !config.useAutoEquipPlayerCorps)
                return true;

            // 开局 36 回合内不授宝 —— :416-417
            if (scenario.TurnCount < 36)
                return true;

            bool enableAutoEquip = config.useAutoEquip;
            if (enableAutoEquip)
            {
                // 【错峰】每 period 回合评估一次，但按 force.Id 决定相位：
                // 同一回合只有 (force.Id % period) 相同的势力会进入，避免全势力挤在一起。
                int period = config.aiEquipStaggerPeriod;
                if (period < 1)
                    period = 1;
                int phase = ((force.Id % period) + period) % period;
                if (scenario.TurnCount % period != phase)
                    return true;
            }
            else
            {
                // 关闭自动换装时保留原版全局季度节拍（与原实现完全一致，便于 A/B 对比）
                if (scenario.TurnCount % 9 != 0)
                    return true;
            }

            Person governor = force.mGovernor;
            if (governor == null || !governor.IsAlive)
                return true;
            // 君主在途 / 在部队中 / 有任务 → 跳过 —— :438
            if (!governor.IsFree)
                return true;

            // 单次评估的成功授予次数上限：关闭自动换装时退回原版"每次只授一件喜好道具"
            int maxChanges = enableAutoEquip ? config.aiEquipMaxChangesPerReward : 1;
            if (maxChanges <= 0)
                return true;

            // 【喜好保留集合】一次评估内本势力存活武将的性格喜好道具 Id 集合。
            // 用局部集合（不跨调用复用），避免授予事件重入时污染外部状态。
            HashSet<int> favoriteItemIds = new HashSet<int>();
            for (int i = 0; i < scenario.personSet.Count; i++)
            {
                Person person = scenario.personSet[i];
                if (person == null || !person.IsAlive || person.BelongForce != force)
                    continue;

                Personality personality = person.mPersonality;
                if (personality == null || personality.favoriteItemIds == null)
                    continue;

                List<int> favoriteList = personality.favoriteItemIds;
                for (int f = 0; f < favoriteList.Count; f++)
                {
                    int favoriteId = favoriteList[f];
                    if (favoriteId > 0)
                        favoriteItemIds.Add(favoriteId);
                }
            }

            List<ItemType> items = new List<ItemType>();
            int changes = 0;
            while (changes < maxChanges)
            {
                // 每轮重新取国库：上一件授予替换下来的旧装备会退回国库，可继续参与升级链
                ItemGrantRules.GetGrantItemList(force, items);
                if (items.Count == 0)
                    break;

                // 每次授予扣技巧点，技巧点不足时本回合无法再做任何变更 —— 先早退避免无谓枚举
                if (!ItemGrantRules.CanPayTechnique(force))
                    break;

                // ---------- ① 性格喜好优先授予 ----------
                bool grantedFavorite = false;
                for (int i = 0; i < items.Count && !grantedFavorite; i++)
                {
                    ItemType item = items[i];
                    if (item == null)
                        continue;
                    // 只用喜好集合快速过滤：不是任何武将喜好的道具留给通用换装阶段
                    if (!favoriteItemIds.Contains(item.Id))
                        continue;

                    for (int p = 0; p < scenario.personSet.Count; p++)
                    {
                        Person person = scenario.personSet[p];
                        if (person == null || !person.IsAlive || person.BelongForce != force)
                            continue;
                        if (person.mPersonality == null || !person.mPersonality.IsFavoriteItem(item.Id))
                            continue;
                        // 已经持有同类道具 → 不重复授（沿用原逻辑）
                        if (person.itemStore != null && person.itemStore.GetNumber(item.storeKind) > 0)
                            continue;

                        City city = person.BelongCity ?? person.CurrentCity;
                        if (city == null || city.BelongForce != force)
                            continue;
                        // 与玩家授予同一口径：只允许在城的在职武将
                        if (!ItemGrantRules.IsGrantTarget(person, city))
                            continue;

                        string reason;
                        ItemGrantRules.Grant(city, person, item, out reason);
                        // 【不能以返回 null 判失败】Grant 替换空槽成功时返回的旧道具就是 null，
                        // 成功与否统一看 reason 是否为 ReasonNone。
                        if (reason != ItemGrantRules.ReasonNone)
                            continue;

                        Sango.Log.Info($"*[势力AI]{force.Name} 将 {item.Name} 授予 {person.Name}（性格喜爱）");
                        changes++;
                        grantedFavorite = true;
                        break;
                    }
                }
                if (grantedFavorite)
                    continue;

                // ---------- ② 通用自动换装：选全局正收益最高的一对 ----------
                if (!enableAutoEquip)
                    break;

                int minGain = config.aiEquipMinGain;
                if (minGain < 1)
                    minGain = 1;

                Person bestPerson = null;
                City bestCity = null;
                ItemType bestItem = null;
                ItemType bestCurrent = null;
                int bestSlot = -1;
                int bestGain = int.MinValue;
                int bestMilitary = 0;
                int bestCurrentGrade = 0;

                for (int ci = 0; ci < scenario.citySet.Count; ci++)
                {
                    City city = scenario.citySet[ci];
                    if (city == null || city.BelongForce != force || city.allPersons == null)
                        continue;

                    for (int pi = 0; pi < city.allPersons.Count; pi++)
                    {
                        Person person = city.allPersons[pi];
                        if (!ItemGrantRules.IsGrantTarget(person, city))
                            continue;

                        for (int ii = 0; ii < items.Count; ii++)
                        {
                            ItemType item = items[ii];
                            if (!EquipAutoIsCandidate(item, force))
                                continue;
                            // 性格喜好保留的道具不进入通用池，避免抢给非喜好者
                            if (favoriteItemIds.Contains(item.Id))
                                continue;
                            // 已持有该件道具（背包账本）→ 不重复授予
                            if (person.itemStore != null && person.itemStore.GetNumber(item.storeKind) > 0)
                                continue;

                            int slot = EquipAutoResolveSlot(item);
                            if (slot < 0)
                                continue;

                            ItemType current = EquipAutoGetCurrent(person, slot);
                            if (current == item)
                                continue;
                            // 当前装备带无法估值的特殊效果（actionEntities）时保持不动，避免换丢特殊效果
                            if (current != null && current.actionEntities != null && current.actionEntities.Count > 0)
                                continue;

                            int gain = EquipAutoCalcGain(person, current, item, slot, force, scenario, config);
                            if (gain < minGain)
                                continue;

                            // 与当前最优候选比较（同分按确定顺序破平，保证结果可复现）
                            bool better;
                            if (bestPerson == null)
                            {
                                better = true;
                            }
                            else if (gain != bestGain)
                            {
                                better = gain > bestGain;
                            }
                            else
                            {
                                bool emptySlot = current == null;
                                bool bestEmptySlot = bestCurrent == null;
                                if (emptySlot != bestEmptySlot)
                                {
                                    better = emptySlot;
                                }
                                else
                                {
                                    int currentGrade = current != null ? current.grade : 0;
                                    if (currentGrade != bestCurrentGrade)
                                    {
                                        better = currentGrade < bestCurrentGrade;
                                    }
                                    else
                                    {
                                        int military = person.MilitaryAbility;
                                        if (military != bestMilitary)
                                        {
                                            better = military > bestMilitary;
                                        }
                                        else if (person.Id != bestPerson.Id)
                                        {
                                            better = person.Id < bestPerson.Id;
                                        }
                                        else if (item.Id != bestItem.Id)
                                        {
                                            better = item.Id < bestItem.Id;
                                        }
                                        else
                                        {
                                            better = false;
                                        }
                                    }
                                }
                            }

                            if (!better)
                                continue;

                            bestPerson = person;
                            bestCity = city;
                            bestItem = item;
                            bestCurrent = current;
                            bestSlot = slot;
                            bestGain = gain;
                            bestCurrentGrade = current != null ? current.grade : 0;
                            bestMilitary = person.MilitaryAbility;
                        }
                    }
                }

                if (bestPerson == null)
                    break;

                string grantReason;
                ItemGrantRules.Grant(bestCity, bestPerson, bestItem, out grantReason);
                if (grantReason != ItemGrantRules.ReasonNone)
                    break;

                changes++;
                Sango.Log.Info($"*[势力AI]{force.Name} 自动换装：将 {bestItem.Name} 授予 {bestPerson.Name}" +
                               $"（{EquipAutoSlotName(bestSlot)}评分提升 {bestGain}）");
            }

            return true;
        }

        /// <summary>
        /// 自动换装候选道具过滤：只处理可估值、当前确实能装备且科技已解锁的珍品。
        /// </summary>
        /// <param name="item">国库中的珍品</param>
        /// <param name="force">判定科技解锁的势力</param>
        /// <returns>可进入自动换装候选池返回 true</returns>
        static bool EquipAutoIsCandidate(ItemType item, Force force)
        {
            if (item == null || !item.IsRareItem())
                return false;
            if (EquipAutoResolveSlot(item) < 0)
                return false;
            if (!item.IsValid(force))
                return false;
            // 带动作特效的珍品效果无法通过数值评分准确估值，统一跳过，宁可不换
            if (item.actionEntities != null && item.actionEntities.Count > 0)
                return false;
            return true;
        }

        /// <summary>
        /// 解析珍品应进入的槽位：0/1/2 对应武器/铠甲/马匹，3 为随身宝物栏。
        /// </summary>
        /// <param name="item">珍品</param>
        /// <returns>槽位（0~3）；非法道具返回 -1</returns>
        static int EquipAutoResolveSlot(ItemType item)
        {
            if (item == null || !item.IsRareItem())
                return -1;

            int slot = item.GetEquipSlot();
            if (slot >= 0)
                return slot;

            // 宝物（非宝剑 / 名马类）进入宝物栏；装备类若 subKind 非法则 EquipTreasure 也会失败，直接淘汰
            if (item.IsTreasure())
                return EquipSlotTreasure;

            return -1;
        }

        /// <summary>
        /// 取武将指定槽位当前装备的道具。
        /// </summary>
        /// <param name="person">武将</param>
        /// <param name="slot">槽位（0~3）</param>
        /// <returns>当前装备；空槽返回 null</returns>
        static ItemType EquipAutoGetCurrent(Person person, int slot)
        {
            if (person == null)
                return null;

            switch (slot)
            {
                case (int)EquipmentKind.Weapon:
                    return person.EquippedWeapon;
                case (int)EquipmentKind.Armor:
                    return person.EquippedArmor;
                case (int)EquipmentKind.Horse:
                    return person.EquippedHorse;
                default:
                    return person.EquippedTreasure;
            }
        }

        /// <summary>
        /// 槽位中文名（仅用于自动换装日志）。
        /// </summary>
        /// <param name="slot">槽位（0~3）</param>
        /// <returns>中文名称</returns>
        static string EquipAutoSlotName(int slot)
        {
            switch (slot)
            {
                case (int)EquipmentKind.Weapon:
                    return "武器";
                case (int)EquipmentKind.Armor:
                    return "铠甲";
                case (int)EquipmentKind.Horse:
                    return "马匹";
                default:
                    return "宝物";
            }
        }

        /// <summary>
        /// 计算把 <paramref name="candidate"/> 装入 <paramref name="slot"/> 替换
        /// <paramref name="current"/> 的整数评分收益。
        ///
        /// 【为什么用整数】评分需要跨场 / 多势力可复现，全部权重与加成均为整数，
        /// 不含浮点舍入；所有配置权重来自 <see cref="AIConfig"/>，不在此硬编码。
        /// </summary>
        /// <param name="person">目标武将</param>
        /// <param name="current">当前同槽装备（可为 null）</param>
        /// <param name="candidate">候选珍品</param>
        /// <param name="slot">槽位</param>
        /// <param name="force">势力</param>
        /// <param name="scenario">场景</param>
        /// <param name="config">AI 配置</param>
        /// <returns>评分收益（可为负）</returns>
        static int EquipAutoCalcGain(Person person, ItemType current, ItemType candidate, int slot,
            Force force, Scenario scenario, AIConfig config)
        {
            int gain = 0;

            int curCommand = current != null ? current.commandBonus : 0;
            int curStrength = current != null ? current.strengthBonus : 0;
            int curIntelligence = current != null ? current.intelligenceBonus : 0;
            int curPolitics = current != null ? current.politicsBonus : 0;
            int curGlamour = current != null ? current.glamourBonus : 0;
            int curGrade = current != null ? current.grade : 0;

            gain += (candidate.commandBonus - curCommand) * config.aiEquipCommandWeight;
            gain += (candidate.strengthBonus - curStrength) * config.aiEquipStrengthWeight;
            gain += (candidate.intelligenceBonus - curIntelligence) * config.aiEquipIntelligenceWeight;
            gain += (candidate.politicsBonus - curPolitics) * config.aiEquipPoliticsWeight;
            gain += (candidate.glamourBonus - curGlamour) * config.aiEquipGlamourWeight;
            gain += (candidate.grade - curGrade) * config.aiEquipGradeWeight;

            // 性格喜好：候选是喜好的加分，当前是喜好的减分（防止把喜好装备换走）
            if (config.aiEquipFavoriteBonus != 0 && person != null && person.mPersonality != null)
            {
                bool candidateFavorite = person.mPersonality.IsFavoriteItem(candidate.Id);
                bool currentFavorite = current != null && person.mPersonality.IsFavoriteItem(current.Id);
                if (candidateFavorite && !currentFavorite)
                    gain += config.aiEquipFavoriteBonus;
                else if (!candidateFavorite && currentFavorite)
                    gain -= config.aiEquipFavoriteBonus;
            }

            // 附加特技：只比较候选与当前件的差异集合
            gain += EquipAutoCalcFeatureGain(candidate, current, person, config.aiEquipFeatureBonus);

            // 装备兵种：只统计真正生效的适配（高优先级栏位已有兵种时低优先级栏位不生效）
            if (config.aiEquipTroopTypeBonus != 0)
            {
                bool candidateTroop = EquipAutoEffectiveTroopType(person, slot, candidate, force, scenario);
                bool currentTroop = EquipAutoEffectiveTroopType(person, slot, current, force, scenario);
                if (candidateTroop && !currentTroop)
                    gain += config.aiEquipTroopTypeBonus;
                else if (!candidateTroop && currentTroop)
                    gain -= config.aiEquipTroopTypeBonus;
            }

            return gain;
        }

        /// <summary>
        /// 计算候选与当前同槽装备在"附加特技"上的评分差。
        ///
        /// 口径：
        ///   · 候选与当前都提供的同一特技视为不变（替换后仍拥有）；
        ///   · 候选独有、且武将自身 / 其他来源尚未拥有 → 新增价值（+每项权重）；
        ///   · 当前独有、且武将当前确实拥有 → 卸下会损失（−每项权重）；
        ///   · 同组重复 Id 只计一次；自身已拥有的候选特技不重复计分。
        /// 这样可避免因当前装备自身已把特技注入 <see cref="Person.HasFeature"/>
        /// 导致"当前装备价值被低估、候选被误换"。
        /// </summary>
        /// <param name="candidate">候选珍品</param>
        /// <param name="current">当前同槽装备（可为 null）</param>
        /// <param name="person">目标武将</param>
        /// <param name="perFeatureBonus">每个有效特技的评分权重</param>
        /// <returns>特技评分差</returns>
        static int EquipAutoCalcFeatureGain(ItemType candidate, ItemType current, Person person, int perFeatureBonus)
        {
            if (perFeatureBonus == 0 || person == null)
                return 0;

            int delta = 0;

            if (candidate != null && candidate.features_list != null)
            {
                int[] candidateFeatures = candidate.features_list;
                for (int i = 0; i < candidateFeatures.Length; i++)
                {
                    int featureId = candidateFeatures[i];
                    if (featureId <= 0)
                        continue;
                    // 候选列表内重复 Id 去重
                    if (ContainsFeatureId(candidateFeatures, i, featureId))
                        continue;
                    // 当前同槽已提供同一特技 → 换装后依然拥有，价值不变
                    if (current != null && ContainsFeatureId(current.features_list, featureId))
                        continue;
                    // 武将自身或其他装备已拥有 → 不产生新增价值
                    if (person.HasFeature(featureId))
                        continue;
                    delta += perFeatureBonus;
                }
            }

            if (current != null && current.features_list != null)
            {
                int[] currentFeatures = current.features_list;
                for (int i = 0; i < currentFeatures.Length; i++)
                {
                    int featureId = currentFeatures[i];
                    if (featureId <= 0)
                        continue;
                    if (ContainsFeatureId(currentFeatures, i, featureId))
                        continue;
                    // 候选也提供同一特技 → 不因替换而损失
                    if (candidate != null && ContainsFeatureId(candidate.features_list, featureId))
                        continue;
                    // 只有当前确实在生效（拥有）的特技，卸下才计入损失
                    if (!person.HasFeature(featureId))
                        continue;
                    delta -= perFeatureBonus;
                }
            }

            return delta;
        }

        /// <summary>
        /// 判断特技 Id 是否在数组中、且是否出现在 <paramref name="beforeIndex"/> 之前。
        /// </summary>
        /// <param name="features">特技 Id 数组（可为 null）</param>
        /// <param name="beforeIndex">检查的下标上界（不含）</param>
        /// <param name="featureId">待检查的特技 Id</param>
        /// <returns>在此前出现过返回 true</returns>
        static bool ContainsFeatureId(int[] features, int beforeIndex, int featureId)
        {
            if (features == null)
                return false;
            int limit = beforeIndex < features.Length ? beforeIndex : features.Length;
            for (int i = 0; i < limit; i++)
            {
                if (features[i] == featureId)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 判断特技 Id 是否出现在数组中（不限制下标）。
        /// </summary>
        /// <param name="features">特技 Id 数组（可为 null）</param>
        /// <param name="featureId">待检查的特技 Id</param>
        /// <returns>存在返回 true</returns>
        static bool ContainsFeatureId(int[] features, int featureId)
        {
            return ContainsFeatureId(features, features != null ? features.Length : 0, featureId);
        }

        /// <summary>
        /// 该件装备的 <see cref="ItemType.troopTypeId"/> 是否真正为武将提供可生效兵种。
        ///
        /// 判定顺序与 <see cref="TroopTypeResolver.GetEquipTroopTypeId"/> 一致：
        /// 武器 &gt; 铠甲 &gt; 马匹 &gt; 宝物，只取第一个 <c>troopTypeId &gt; 0</c> 的栏位；
        /// 因此低优先级栏位的兵种在高优先级栏位已有兵种时不生效。
        /// 同时要求兵种存在且科技条件满足（<see cref="TroopType.IsValid"/>）。
        /// </summary>
        /// <param name="person">武将</param>
        /// <param name="slot">当前评估的槽位</param>
        /// <param name="item">待评估装备（可为 null）</param>
        /// <param name="force">势力</param>
        /// <param name="scenario">场景</param>
        /// <returns>兵种真正生效返回 true</returns>
        static bool EquipAutoEffectiveTroopType(Person person, int slot, ItemType item, Force force, Scenario scenario)
        {
            if (person == null || item == null || item.troopTypeId <= 0)
                return false;
            if (scenario == null || scenario.CommonData == null || scenario.CommonData.TroopTypes == null)
                return false;

            TroopType troopType = scenario.CommonData.TroopTypes.Get(item.troopTypeId);
            if (troopType == null || !troopType.IsValid(force))
                return false;

            for (int higherSlot = 0; higherSlot < slot; higherSlot++)
            {
                ItemType higher = EquipAutoGetCurrent(person, higherSlot);
                if (higher != null && higher.troopTypeId > 0)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// 能力研究（势力级）—— 只负责"发起"，不负责推进。
        ///
        /// 对齐出处：s11_game_ai_force_cmd.cpp:754-817 force_research_ability。
        /// 原版流程是"按势力四维总和排位 → 给候选 Ability 打分 → 开始研究某一条 Ability"，
        /// 研究耗时 timeCost 回合，完成后进 learnedAbilityIds，武将再逐个学会。
        /// <para>
        /// 【推进不在这里】研究计时器的推进属于势力级回合更新（原版
        /// s11_sys_person_order_kunshu.cpp:1417-1455 的 on_research_ability_timer_finished），
        /// 已下沉到 <see cref="Force.OnForceTurnStart"/>。若在这里也推进一次，
        /// AI 势力会一回合前进两格；若不放在势力层，玩家势力的研究永远不会完成。
        /// </para>
        /// </summary>
        /// <param name="force">当前势力</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否处理完成</returns>
        public static bool AIForceResearchAbility(Force force, Scenario scenario)
        {
            if (force == null || scenario == null)
                return true;

            // 空闲时挑一条开始研究（未掌握 + 前置满足 + 金与行动力够）
            AbilityStudySystem.StartResearch(force, scenario);
            return true;
        }

        /// <summary>
        /// 能力培育（势力级三段）。
        ///
        /// 对齐出处：s11_game_ai_force_cmd_learn.cpp:5-35 force_learn：
        /// <c>force_learn_base_stat()</c> → <c>force_learn_heishu_tekisei()</c> →
        /// <c>force_learn_skill()</c> 三段**依次全部执行**，每段各自挑一名武将开始研习
        /// （三段在势力内各自只有一名 actor，互不排斥）。
        /// <para>
        /// 【为什么不提前 return】旧实现在第一段成功后立刻 return，等于"一个势力一回合
        /// 最多只能让一个人开始培育"，且特技段几乎永远轮不到 —— 表现就是"研究完了却
        /// 迟迟看不到武将去学"。三段独立执行后最多可同时推进三人。
        /// </para>
        /// <para>
        /// 【单 actor 门禁】每段内部先过 <see cref="AbilityStudySystem.HasStudyingActor"/>：
        /// 该指令槽已有武将在研习时整段跳过（对齐原版 find_actor，
        /// s11_sys_person_order_kunshu.cpp:1643-1653 / :1787-1797 / :1929-1940）。
        /// 因此"每回合 3 人"只在三槽都空的首回合成立，之后要等有人出关才补位，
        /// 同期上限是每槽 1 人。
        /// </para>
        /// <para>
        /// 第三段（特技培育）的数据来自 Abilities.json 里 category = Skill 的条目，
        /// 由 <see cref="AbilityStudySystem.LearnSkill"/> 实现。
        /// 差异状态：✅ 三段均已对齐。
        /// </para>
        /// </summary>
        /// <param name="force">当前势力</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否处理完成</returns>
        public static bool AIForceLearn(Force force, Scenario scenario)
        {
            if (force == null || scenario == null)
                return true;

            int started = 0;
            // 第一段：基础能力（s11_game_ai_force_cmd_learn.cpp:37-93）
            if (AbilityStudySystem.LearnBaseStat(force, scenario))
                started++;
            // 第二段：兵种适性（同上 :95-135）
            if (AbilityStudySystem.LearnTroopAptitude(force, scenario))
                started++;
            // 第三段：特技（同上 :137-200，数据来自 Abilities.json 里 category = Skill 的条目）
            if (AbilityStudySystem.LearnSkill(force, scenario))
                started++;

            // 【排查日志】本回合一个人也没开始，且势力确实有"已研究但仍可培育"的能力时，
            // 每 12 回合提示一次 —— 用于区分"没人符合条件（档位/前线/经验上限）"
            // 与"只是本回合 50% 概率没命中"。默认静音，由 AbilityStudySystem 内部再过滤。
            //
            // 【不算异常的情况】三条指令槽各自同期只放 1 人（原版 find_actor 门禁，
            // 见 AbilityStudySystem.HasStudyingActor）。槽被占用时"本回合没人开始"是正常节奏，
            // 不能当成"没人符合条件"去报警，否则日志会一直刷。
            if (started == 0 && scenario.TurnCount % 12 == 0
                && !AbilityStudySystem.HasAnyStudyingActor(force, scenario))
                AbilityStudySystem.LogLearnBlockReason(force, scenario);

            return true;
        }

        /// <summary>
        /// 判断武将是否"有才"（四项能力任一 ≥80）。
        /// 对齐出处：s11_game_ai_force_cmd.cpp:235-245。
        /// </summary>
        /// <param name="person">武将</param>
        /// <returns>是否有才</returns>
        static bool IsTalentPerson(Person person)
        {
            if (person == null)
                return false;
            if (person.Command >= 80) return true;
            if (person.Strength >= 80) return true;
            if (person.Intelligence >= 80) return true;
            if (person.Politics >= 80) return true;
            return false;
        }

        /// <summary>
        /// 劝降成功率（0~100）。
        ///
        /// 对齐出处：s11_sys_scen_person.cpp:2201-2234
        /// 的 <c>get_normal_persuasion_chance</c> / <c>get_persuasion_chance</c>（type = Touyou_Normal）。
        /// <code>
        /// loyalty = target.loyalty
        /// if (在野 或 已亡势力俘虏) loyalty = 难度==Easy ? 60 : 70
        /// n  = (target 到自家君主相性距 - target 到对方君主相性距) / 5
        /// n -= 5 * loyalty * (giri + 18) / 100
        /// n += max(actor.魅力, 30) * 3 / 5
        /// n -= target 亲爱自家君主 ? 15 : 0
        /// n -= target 与自家君主父子 ? 15 : 0
        /// n += target 厌恶自家君主 ? 15 : 0
        /// n += rand(0, Giri_Max - giri)          // 0..(4-giri)
        /// n += target 是俘虏 ? 15 : 0
        /// n += 45
        /// return max(n, 0)
        /// </code>
        /// 义理取值换算：原版 <c>Giri_*</c> 是 0..4，本项目 <c>Argumentation.kind</c> 是 1..5，故减 1。
        /// </summary>
        /// <param name="target">目标武将（俘虏 / 在野）</param>
        /// <param name="actor">执行劝降的武将（势力级授宝/流放判断里传君主）</param>
        /// <returns>成功率（0~155，未截断到 100，与原版一致）</returns>
        static int GetPersuasionChance(Person target, Person actor)
        {
            if (target == null || actor == null || !target.IsAlive || !actor.IsAlive)
                return 0;

            bool isWild = target.IsWild;
            // 已亡势力的俘虏按"在野"处理 —— :2208-2210
            bool ruinedPrisoner = target.IsPrisoner && target.BelongForce == null;

            int loyalty = target.loyalty;
            if (isWild || ruinedPrisoner)
            {
                int difficulty = Scenario.Cur != null ? Scenario.Cur.Variables.difficulty : 1;
                loyalty = difficulty == 0 ? 60 : 70;
            }

            Person actorKunshu = actor.BelongForce != null ? actor.BelongForce.mGovernor : null;
            Person targetKunshu = target.BelongForce != null ? target.BelongForce.mGovernor : null;

            // 相性距离：0..75，无君主时按 25 —— :2213-2214
            int targetKunshuAishou = targetKunshu != null ? target.CompatibilityDistance(targetKunshu) : 25;
            int actorKunshuAishou = actorKunshu != null ? target.CompatibilityDistance(actorKunshu) : 25;

            // 义理 0..4（原版 Giri_Worst..Giri_Best），在野按 Giri_Normal=2 —— :2215
            int giri = isWild
                ? 2
                : (target.mArgumentation != null ? target.mArgumentation.kind - 1 : 2);
            if (giri < 0) giri = 0;
            if (giri > 4) giri = 4;

            int n = (targetKunshuAishou - actorKunshuAishou) / 5;
            n -= 5 * loyalty * (giri + 18) / 100;
            n += System.Math.Max(actor.Glamour, 30) * 3 / 5;
            if (targetKunshu != null && target.IsLike(targetKunshu))
                n -= 15;
            if (targetKunshu != null && IsOyako(target, targetKunshu))
                n -= 15;
            if (targetKunshu != null && target.IsHate(targetKunshu))
                n += 15;
            // rand_int(Giri_Max - giri) → [0, 4-giri]
            n += GameRandom.Range(0, System.Math.Max(5 - giri, 1));
            if (target.IsPrisoner)
                n += 15;
            n += 45;

            return System.Math.Max(n, 0);
        }

        /// <summary>
        /// 是否为父子关系（任一方是另一方的父亲或母亲）。
        /// 对齐出处：Open311 <c>Person::is_oyako</c>。
        /// </summary>
        /// <param name="a">武将 A</param>
        /// <param name="b">武将 B</param>
        /// <returns>是否父子 / 母子</returns>
        static bool IsOyako(Person a, Person b)
        {
            if (a == null || b == null)
                return false;
            if (a.Father == b || a.Mother == b)
                return true;
            if (b.Father == a || b.Mother == a)
                return true;
            return false;
        }
    }
}
