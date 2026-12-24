/*
 * 文件名：CityAIOutpostCommand.cs
 * 描述：据点级 AI 的人员调动与物资运输命令（CityAI 的 partial 分支）。
 *
 * 对齐出处：Open311（D:\open311\s11）
 *   · 移动（Move）     —— s11_game_ai_kyoten_cmd_personnel.cpp:5-40   移动命令
 *                        s11_game_ai_kyoten_cmd_personnel.cpp:42-216  find_move_dest
 *                        s11_game_ai_kyoten_cmd_personnel.cpp:218-254 find_relocation_dest_city
 *                        s11_game_ai_kyoten.cpp:230-250               get_nearest_city_building
 *   · 召唤（Summon）   —— s11_game_ai_kyoten_cmd_personnel.cpp:256-369 召唤命令
 *   · 运输（Transport）—— s11_game_ai_kyoten_cmd_mil_transport.cpp:5-207  运输命令
 *                        s11_game_ai_kyoten_cmd_mil_transport.cpp:209-255 get_transport_dest
 *                        s11_game_ai_kyoten_cmd_mil_transport.cpp:257-386 get_transport_dest_building_list
 *                        s11_game_ai_kyoten.cpp:252-272               get_extra_resource
 *
 * 说明：这三个命令是本项目原先由"人才部署 / 资源调度"两套自建系统代劳的部分，
 *       现按原版搬回据点层。判定顺序、阈值、随机分支全部照搬原版。
 */

using System;
using System.Collections.Generic;

namespace Sango.Core
{
    public partial class CityAI
    {
        // ==================================================================================
        //  Move —— 据点间武将调动
        // ==================================================================================

        /// <summary>
        /// 据点级"移动"命令：把本据点的富余武将调往更需要人的据点。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_personnel.cpp:5-40 移动命令。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>恒为 true（原版忽略返回值）</returns>
        public static bool AIMove(City city, Scenario scenario)
        {
            // 【委任钳制 · 人材】关了"人材"就不做任何据点间调动。
            // 【原版差异】原版 `kyoten_move`（s11_game_ai_kyoten_cmd_personnel.cpp:5-40）
            // **不检查** DistrictSetting_Personnel —— 原版只有 search / employ 三处检查
            // （同文件 :377 / :440 / :551）。本条按玩家要求扩展：人材开关同时管住"人才调动"，
            // 避免出现"关了人材，武将还被 AI 自动调来调去"。
            if (city.BelongCorps != null
                && city.BelongCorps.GetAppointValue(Corps.AppointContentType.Person) == 1)
                return true;

            int cost = JobType.GetJobCostAP((int)CityJobType.TransformPerson);
            // 行动力不足 —— s11_game_ai_kyoten_cmd_personnel.cpp:10-11
            if (OutpostRuntime.actionPoint < cost)
                return true;

            City target = null;
            List<Person> actors = null;
            // 【人才调度】先问本回合的全局规划器：有"富余城 → 缺口城"的建议就直接采用；
            // 没有建议（或开关关闭 / 玩家势力未规划）时完全回落到原版 FindMoveDest。
            bool planned = false;
            if (AIConfig.Instance.usePersonnelPlanner)
                planned = PersonnelPlanner.TrySuggestMove(city, out target, out actors);
            if (!planned && !FindMoveDest(city, scenario, out target, out actors))
                return true;

            // 【执行阶段复核】规划器给出的是"建议时刻"的数据，真正下达命令前必须按当前
            // OutpostRuntime 再过滤一遍，补齐规划分支绕过 FindMoveDest 的几条约束：
            // 战斗中不调动 / 不抽本城守将 / 留住最低编制 / 内政设施未达标的都市不外调。
            // 只作用于 planned 建议；非 planned 路径由 FindMoveDest 自己判断，行为保持不变。
            if (planned)
            {
                OutpostInfo srcInfo = OutpostRuntime.Get(city.Id);
                // 战斗中不调动 —— s11_game_ai_kyoten_cmd_personnel.cpp:52-53
                if (srcInfo.state == OutpostState.Battle)
                    return true;
                // 内政设施未达最低配置 → 不从本城调人 —— :126-128
                if (city.IsCity() && !CityFacilityRequirement.MeetsMinGovFacilityCount(city))
                    return true;

                // 本城守将（Force.guardPersonIds：城 Id → 守将武将 Id）不参与调动
                int guardId = 0;
                if (city.BelongForce != null && city.BelongForce.guardPersonIds != null)
                    city.BelongForce.guardPersonIds.TryGetValue(city.Id, out guardId);

                // 可调人数上限 = 现有人数 - 最低编制
                int maxActorCount = srcInfo.personCount - srcInfo.minPersonCount;
                if (maxActorCount <= 0)
                    return true;

                // 原地过滤人选（actors 是规划器的复用缓冲，可直接改写）
                int write = 0;
                for (int i = 0; i < actors.Count && write < maxActorCount; i++)
                {
                    Person person = actors[i];
                    if (person == null || !person.IsAlive || !person.IsFree)
                        continue;
                    if (person.Id == guardId || TeamDeployment.Enabled(city.BelongForce) &&
                        (!TeamDeployment.CanMove(person,city,target) || !OutpostRuntime.idlePersonList.Contains(person)))
                        continue;
                    // 人选必须仍属于本城（与快照索引口径一致：BelongCity ?? CurrentCity）
                    if ((person.BelongCity ?? person.CurrentCity) != city)
                        continue;
                    actors[write++] = person;
                }
                if (write <= 0)
                    return true;
                if (write < actors.Count)
                    actors.RemoveRange(write, actors.Count - write);
            }

            // 无人可调 / 无目标据点 —— s11_game_ai_kyoten_cmd_personnel.cpp:17-22
            if (actors.Count == 0 || target == null)
                return true;

            // 玩家非第一军团：禁止跨军团人事调动（统一兜底规划器与原版分支）
            if (city.BelongForce != null && city.BelongForce.IsPlayer
                && city.BelongCorps != null && !city.BelongCorps.IsCaptainCorps
                && target.BelongCorps != city.BelongCorps)
                return true;

            // 行程天数 = 两城距离，对齐 exec_move_command 的
            // time_cost = get_city_distance(building, dest)（s11_sys_person_order_personnel.cpp:80）。
            int days = city.Distance(target);
            // 负数 = 不可达，放弃本次调动；只有同城（0）才按 1 回合兜底
            if (days < 0)
                return true;
            if (days == 0)
                days = 1;

            int moved = 0;
            for (int i = 0; i < actors.Count; i++)
            {
                Person person = actors[i];
                if (person == null || !person.IsAlive || !person.IsFree)
                    continue;
                // 下达调动命令：武将成为"在途"，逐回合推进 missionCounter，
                // 归零后由 Person.UpdateMission 的 PersonTransform 分支落位
                // （对应原版 person_set_order_timer + on_move_timer_finished）。
                if (TeamDeployment.Enabled(city.BelongForce) && !planned &&
                    (PersonnelPlanner.Reserved(city,person) || scenario.aiPlanning?.Cooling(person.Id,
                        scenario.TurnCount,AIConfig.Instance.personnelMoveCooldownTurns) == true)) continue;
                person.SetMission(MissionType.PersonTransform, target, days);
                if (person.missionType != (int)MissionType.PersonTransform ||
                    person.missionTarget != target.Id || person.missionCounter != days) continue;
                city.freePersons.Remove(person);
                // 【建议型调动】真正下达后才登记冷却并消费计划：
                // 上面的执行阶段复核可能把建议整条否决，提前登记会让武将白吃冷却。
                if (planned)
                    PersonnelPlanner.CommitMove(city, person.Id, scenario.TurnCount);
                OutpostRuntime.idlePersonList.Remove(person);
                moved++;
            }
            if (moved <= 0)
                return true;

            // 记账：行动力 + 双方据点人数 —— s11_game_ai_kyoten_cmd_personnel.cpp:31-33
            OutpostRuntime.actionPoint -= cost;
            OutpostRuntime.Get(city.Id).personCount -= moved;
            OutpostRuntime.Get(target.Id).personCount += moved;
            OutpostRuntime.MarkExecuted();

            if (AIConfig.Instance.logOutpostAI)
                Sango.Log.Info($"*[据点AI]{city.Name} 调动 {moved} 人 → {target.Name}（剩余行动力{OutpostRuntime.actionPoint}）");
            return true;
        }

        /// <summary>
        /// 决定"往哪送人、送几个人"。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_personnel.cpp:42-216 find_move_dest。
        /// 判定顺序照搬：邻接据点 → 港关特殊分支 → 都市（回收港关资源 / 补缺人城）→ 港关（前线撤人）。
        /// </summary>
        /// <param name="src">出发据点</param>
        /// <param name="scenario">场景对象</param>
        /// <param name="dest">输出：目标据点</param>
        /// <param name="actors">输出：被调动的武将</param>
        /// <returns>是否找到可执行的调动</returns>
        static bool FindMoveDest(City src, Scenario scenario, out City dest, out List<Person> actors)
        {
            dest = null;
            actors = new List<Person>();

            List<Person> idle = OutpostRuntime.idlePersonList;
            OutpostInfo srcInfo = OutpostRuntime.Get(src.Id);

            // 无可用武将 —— :49-50
            if (idle.Count == 0)
                return false;
            // 战斗中不调动 —— :52-53
            if (srcInfo.state == OutpostState.Battle)
                return false;

            int maxActorCount = System.Math.Min(srcInfo.personCount - srcInfo.minPersonCount, idle.Count);

            // 邻接己方据点 —— :59-70
            List<City> neighbors = new List<City>();
            if (src.NeighborList != null)
            {
                for (int i = 0; i < src.NeighborList.Count; i++)
                {
                    City nb = src.NeighborList[i];
                    if (nb == null || !nb.IsAlive)
                        continue;
                    if (nb.BelongForce != src.BelongForce)
                        continue;
                    neighbors.Add(nb);
                }
            }

            // 没有邻接据点 —— :73-99
            if (neighbors.Count == 0)
            {
                if (!src.IsCity())
                {
                    if (srcInfo.state == OutpostState.Front)
                    {
                        // 兵 / 粮已够本据点最低需求 → 不撤 —— :81-87
                        int personCount = System.Math.Min(srcInfo.personCount, srcInfo.minPersonCount);
                        int troops = personCount * 5000;
                        int food = ForceAI.CalcExpectedFoodUse(troops, 10);
                        if (troops >= src.troops && food >= src.food && srcInfo.goldIncome >= 0)
                            return false;
                    }
                    // 全部撤到最近的都市 —— :89-95
                    dest = GetNearestCityBuilding(src);
                    if (dest != null)
                    {
                        actors.AddRange(idle);
                        return true;
                    }
                }
                return false;
            }

            if (src.IsCity())
            {
                // 人数已达最小编制 → 优先派人去回收港关资源 —— :108-121
                // 【委任钳制】"港关驻军"被禁止时不再往港 / 关派人（本项目自行新增的委任项，原版无此项）。
                // 只挡"都市 → 港关"这一支；下面的"都市 → 都市补人"和"港关 → 都市撤人"不受影响。
                bool allowSendToGate = src.BelongCorps == null
                    || src.BelongCorps.GetAppointValue(Corps.AppointContentType.PortGateGarrison) == 0;
                if (allowSendToGate && srcInfo.personCount >= (srcInfo.state == OutpostState.Front ? 3 : 2))
                {
                    City gate = FindCollectibleGate(src, true);
                    if (gate != null)
                    {
                        Person person = idle[GameRandom.Range(0, idle.Count)];
                        if (person != null)
                        {
                            actors.Add(person);
                            dest = gate;
                            return true;
                        }
                    }
                }

                // 人不够分 → 不动 —— :123-125
                if (maxActorCount <= 0)
                    return false;
                // 内政设施未达最低配置 → 不从本城调人（它还缺人建设）—— :126-128
                if (!CityFacilityRequirement.MeetsMinGovFacilityCount(src))
                    return false;

                City destCity = FindRelocationDestCity(src, scenario);
                if (destCity == null)
                    return false;

                dest = destCity;
                OutpostInfo destInfo = OutpostRuntime.Get(destCity.Id);
                int destShortage = destInfo.minPersonCount - destInfo.personCount;
                // 目标比本据点更靠后（或同深度）时的上限调整 —— :140-149
                if (srcInfo.distanceFromBorder <= destInfo.distanceFromBorder)
                {
                    if (srcInfo.distanceFromBorder == destInfo.distanceFromBorder)
                        maxActorCount = (maxActorCount + destShortage) / 2;
                    else
                        maxActorCount = System.Math.Min(maxActorCount, destShortage);
                }
            }
            else
            {
                // 港关 —— :151-203
                if (srcInfo.state == OutpostState.Front)
                {
                    if (maxActorCount > 0)
                    {
                        City destCity = FindRelocationDestCity(src, scenario);
                        if (destCity != null)
                        {
                            OutpostInfo destInfo = OutpostRuntime.Get(destCity.Id);
                            int destShortage = destInfo.minPersonCount - destInfo.personCount;
                            if (destShortage > 0)
                            {
                                dest = destCity;
                                maxActorCount = System.Math.Min(maxActorCount, destShortage);
                                PickRandomPersons(idle, maxActorCount, actors);
                                return actors.Count > 0;
                            }
                        }
                    }
                    // 没钱或兵力不足 → 全部撤走，但**已有运输队在途时不动**
                    // 对齐 s11_game_ai_kyoten_cmd_personnel.cpp:187-193：
                    //   `if ((gold_ <= 0 or troops < 3000) and get_deploy_id(src, Transport) < 0)`
                    // 原实现漏了后半个条件 —— 运输队正赶来补给时仍会把守军全部抽空，
                    // 结果是人走了、补给也白跑一趟。
                    if (OutpostRuntime.gold <= 0 || src.troops < 3000)
                    {
                        if (!IsTransporting(src))
                            maxActorCount = idle.Count;
                    }
                }

                if (maxActorCount <= 0)
                    return false;

                dest = GetNearestCityBuilding(src);
                if (dest == null)
                    return false;
            }

            PickRandomPersons(idle, maxActorCount, actors);
            return actors.Count > 0;
        }

        /// <summary>
        /// 从候选池里随机取 N 个不重复的武将。
        ///
        /// 说明：原版 s11_game_ai_kyoten_cmd_personnel.cpp:205-214 是循环取随机下标，
        /// 会取到重复值（原版自己在 :205 标了 <c>s11_suspicious(3) 重复值</c>）。
        /// 重复取到同一个人会导致"同一个人被派两次"，这里改为去重取样，
        /// 与原版意图一致且不会产生脏数据。
        /// </summary>
        /// <param name="pool">候选池</param>
        /// <param name="count">需要的数量</param>
        /// <param name="output">输出列表</param>
        static void PickRandomPersons(List<Person> pool, int count, List<Person> output)
        {
            List<Person> temp = new List<Person>(pool);
            count = System.Math.Min(count, temp.Count);
            for (int i = 0; i < count; i++)
            {
                int index = GameRandom.Range(0, temp.Count);
                output.Add(temp[index]);
                temp.RemoveAt(index);
            }
        }

        /// <summary>
        /// 找出"缺人最多、且更靠后"的己方都市。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_personnel.cpp:218-254 find_relocation_dest_city。
        /// </summary>
        /// <param name="src">出发据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>目标都市；没有合适的返回 null</returns>
        static City FindRelocationDestCity(City src, Scenario scenario)
        {
            OutpostInfo srcInfo = OutpostRuntime.Get(src.Id);
            City best = null;
            int bestShortage = int.MinValue;
            int bestDistance = int.MaxValue;

            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City dest = scenario.citySet[i];
                if (dest == null || !dest.IsAlive || !dest.IsCity())
                    continue;
                if (dest == src)
                    continue;
                if (dest.BelongForce != src.BelongForce)
                    continue;
                // 玩家：只在本军团内调动 —— :235-236
                if (src.BelongForce != null && src.BelongForce.IsPlayer && dest.BelongCorps != src.BelongCorps)
                    continue;

                OutpostInfo destInfo = OutpostRuntime.Get(dest.Id);
                if (destInfo.personCount >= 50)
                    continue;

                int shortage = destInfo.minPersonCount - destInfo.personCount;
                // 更靠后且不缺人 → 跳过 —— :241-243
                if (destInfo.distanceFromBorder >= srcInfo.distanceFromBorder && shortage <= 0)
                    continue;

                int distance = GetCityDistance(src, dest);
                if (bestShortage < shortage || (bestShortage == shortage && distance < bestDistance))
                {
                    best = dest;
                    bestShortage = shortage;
                    bestDistance = distance;
                }
            }
            return best;
        }

        /// <summary>
        /// 找"有资源可回收"的己方港关。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_mil_support.cpp:558-678 find_collectible_gate。
        /// 判定链完整照搬：
        ///   ① 回收门槛：金 ≥2000 / 粮 ≥10000（本城收支为负时放宽到 1000 / 5000）
        ///   ② 候选范围：玩家取"本军团辖区内的子据点"，AI 取"邻接且可达的关隘 / 港口"
        ///   ③ 排除：战斗中 / 前线 / 18 回合内运输过 / 已有守将 / 运输队已在途
        ///   ④ move=true 只要"有兵"的（派人过去搬）；move=false 只要"无兵"的（派车队去搬空）
        ///   ⑤ 取金、粮最多的一个
        /// </summary>
        /// <param name="city">出发都市</param>
        /// <param name="move">true = 武将移动用；false = 运输队用</param>
        /// <returns>港关；没有返回 null</returns>
        static City FindCollectibleGate(City city, bool move)
        {
            if (city == null)
                return null;

            OutpostInfo cityInfo = OutpostRuntime.Get(city.Id);
            int minGold = 2000;
            int minFood = 10000;
            if (cityInfo.goldIncome < 0 || cityInfo.foodIncome < 0)
            {
                minGold = 1000;
                minFood = 5000;
            }

            List<City> list = new List<City>();
            bool isPlayer = city.BelongForce != null && city.BelongForce.IsPlayer;

            if (isPlayer)
            {
                // 武将调动保留原范围，支援港关只派往直接相邻的子据点。
                List<City> destList = GetReachableOutpost(city, move ? 3 : 1);
                for (int i = 0; i < destList.Count; i++)
                {
                    City dest = destList[i];
                    if (dest == null || !dest.IsAlive || dest.IsCity())
                        continue;
                    if (dest.BelongForce != city.BelongForce)
                        continue;
                    if (dest.BelongCorps != city.BelongCorps)
                        continue;
                    // 【修正】判断"这个关隘是否隶属于本城"。
                    // 原版是 `city->get_id() == src_city_id`（源都市 Id 与关隘的所属城比较）。
                    // 原实现写成 `city.BelongCity == dest` —— 源是都市，其 BelongCity 恒为 null，
                    // 条件永远为假，导致玩家侧"派人回收关隘"从不触发。
                    if (dest.BelongCity == city)
                        list.Add(dest);
                }
            }
            else
            {
                // AI：邻接的关隘 / 港口 —— :593-624
                if (city.NeighborList != null)
                {
                    for (int i = 0; i < city.NeighborList.Count; i++)
                    {
                        City dest = city.NeighborList[i];
                        if (dest == null || !dest.IsAlive)
                            continue;
                        if (dest.IsCity())
                            continue;
                        if (dest.BelongForce != city.BelongForce)
                            continue;
                        list.Add(dest);
                    }
                }
            }

            City best = null;
            int bestGold = int.MinValue;
            int bestFood = int.MinValue;

            for (int i = 0; i < list.Count; i++)
            {
                City dest = list[i];
                if (dest == null || !dest.IsAlive)
                    continue;

                OutpostInfo destInfo = OutpostRuntime.Get(dest.Id);
                // 战斗中 / 前线不回收 —— :632-637
                if (destInfo.state == OutpostState.Battle || destInfo.state == OutpostState.Front)
                    continue;
                // 18 回合冷却 —— :638-639
                if (GetTurnsSinceLastTransport(dest) < 18)
                    continue;
                // 已有守将 → 跳过 —— :640-642
                if (destInfo.personCount > 0)
                    continue;
                // 运输队已在途 → 跳过 —— :643-646
                if (IsTransporting(dest))
                    continue;

                if (move)
                {
                    // 派人搬：目标必须还有兵 —— :647-653
                    if (dest.troops <= 0)
                        continue;
                }
                else
                {
                    // 派车队搬空：目标必须已无兵 —— :654-660
                    if (dest.troops > 0)
                        continue;
                }

                // 资源门槛 —— :661-668
                if (dest.gold < minGold || dest.food < minFood)
                    continue;

                // 取资源最多的一个 —— :669-675
                if (dest.gold >= bestGold || dest.food >= bestFood)
                {
                    bestGold = dest.gold;
                    bestFood = dest.food;
                    best = dest;
                }
            }
            return best;
        }

        /// <summary>
        /// 找最近的己方都市。
        ///
        /// 对齐出处：s11_game_ai_kyoten.cpp:230-250 get_nearest_city_building。
        /// 玩家势力限定同军团（原版 :244-245）。
        /// </summary>
        /// <param name="city">起点据点</param>
        /// <returns>最近的己方都市；没有返回 null</returns>
        public static City GetNearestCityBuilding(City city) => GetNearestCityBuilding(city, neighborsOnly: false);

        static City GetNearestCityBuilding(City city, bool neighborsOnly)
        {
            Scenario scenario = Scenario.Cur;
            if (city == null || scenario == null)
                return null;

            int bestDistance = int.MaxValue;
            City best = null;
            bool isPlayer = city.BelongForce != null && city.BelongForce.IsPlayer;

            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City c = scenario.citySet[i];
                if (c == null || !c.IsAlive || !c.IsCity())
                    continue;
                if (c.BelongForce != city.BelongForce)
                    continue;
                if (isPlayer && c.BelongCorps != city.BelongCorps)
                    continue;
                if (neighborsOnly && !city.IsNeighborKyoten(c))
                    continue;

                int distance = GetCityDistance(city, c);
                if (bestDistance < distance)
                    continue;
                bestDistance = distance;
                best = c;
            }
            return best;
        }

        // ==================================================================================
        //  Summon —— 从后方据点抽调武将
        // ==================================================================================

        /// <summary>
        /// 据点级"召唤"命令：本据点缺人时，从同军团的后方据点抽调。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_personnel.cpp:256-369 召唤命令。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>恒为 true（原版忽略返回值）</returns>
        public static bool AISummon(City city, Scenario scenario)
        {
            // 【委任钳制 · 人材】"人材"关闭时不从别的据点抽人（人才调动的一种）。
            // 【原版差异】原版 `kyoten_summon`（s11_game_ai_kyoten_cmd_personnel.cpp:256-369）
            // 同样不检查 DistrictSetting_Personnel；本条为玩家要求新增。
            if (city.BelongCorps != null
                && city.BelongCorps.GetAppointValue(Corps.AppointContentType.Person) == 1)
                return true;

            int cost = JobType.GetJobCostAP((int)CityJobType.CallPerson);
            int goldCost = JobType.GetJobCost((int)CityJobType.CallPerson);

            // 行动力 / 金钱不足 —— :262-266
            if (OutpostRuntime.actionPoint < cost)
                return true;
            if (OutpostRuntime.gold < goldCost)
                return true;

            OutpostInfo selfInfo = OutpostRuntime.Get(city.Id);
            int shortageCount = selfInfo.minPersonCount - selfInfo.personCount;
            // 不缺人 —— :268-270
            // 【必须 <= 0 直接返回】原版在缺额为 0 时虽然会进入抽取分支，但按 shortageCount 取 0 人，
            // 等于什么都不做。本项目下面的分支写的是"候选不够 → 全部召唤"，若缺额为 0 仍继续，
            // 就会命中 else 把同军团所有富余武将一次性瞬移进本城（MoveToCity 是即时落位），
            // 表现为"军团的人突然全挤到一座城里、其它城空掉"。
            if (shortageCount <= 0)
                return true;

            List<Person> candidates = new List<Person>();

            // 候选：同军团、非战斗、人数已达标、且内政地已建满的后方据点 —— :275-301
            //
            // 【有意不检查"港关驻军"（PortGateGarrison）】原版 kyoten_summon 允许从港 / 关抽人，
            // 且候选本身受 `person_count >= min_person_count`（:290-291）兜底，不会把港关抽空；
            // 该委任项只负责"要不要往港 / 关派人"（见 FindMoveDest / SupportForCollect），
            // 不应反过来限制召唤。此处保持与原版一致，勿再加判断。
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City src = scenario.citySet[i];
                if (src == null || !src.IsAlive)
                    continue;
                if (src.BelongCorps != city.BelongCorps)
                    continue;
                if (src == city)
                    continue;

                OutpostInfo srcInfo = OutpostRuntime.Get(src.Id);
                if (srcInfo.existEnemy3)
                    continue;
                if (srcInfo.enemyUnitCount > 0)
                    continue;
                if (srcInfo.personCount < srcInfo.minPersonCount)
                    continue;
                if (src.IsCity())
                {
                    // 还有空地可开发 → 不抽人 —— :293-299
                    // 原版 city->get_facility_count() < city->get_dev_count()，
                    // 本项目等价判定是"内政地未建满"。
                    if (!src.IsInteriorBuildFull())
                        continue;
                }

                for (int p = 0; p < src.freePersons.Count; p++)
                {
                    Person person = src.freePersons[p];
                    if (person == null || !person.IsAlive || !person.IsFree)
                        continue;
                    if (TeamDeployment.Enabled(src.BelongForce) && (PersonnelPlanner.Reserved(src,person) ||
                        scenario.aiPlanning?.Cooling(person.Id,scenario.TurnCount,AIConfig.Instance.personnelMoveCooldownTurns) == true))
                        continue;
                    candidates.Add(person);
                }
            }
            if (candidates.Count == 0)
                return true;

            List<Person> actors = new List<Person>();
            int cityId = city.BelongCity != null ? city.BelongCity.Id : city.Id;

            if (candidates.Count > shortageCount && shortageCount > 0)
            {
                // 只抽缺的人数，按"统率/武力 80+ 优先、距离越远越优先"挑 —— :314-353
                for (int i = 0; i < shortageCount; i++)
                {
                    Person pick = null;
                    int pickDist = -1;
                    int pickId = int.MaxValue;
                    bool pickPower = false;

                    for (int j = 0; j < candidates.Count; j++)
                    {
                        Person p = candidates[j];
                        bool power = p.Command >= 80 || p.Strength >= 80;
                        int dist = GetCityDistance(city, p.BelongCity ?? city);
                        // 优先能力强（power=true 排前），其次距离远，最后 Id 小
                        if (pick != null)
                        {
                            if (pickPower != power)
                            {
                                if (!power)
                                    continue;
                            }
                            else if (pickDist != dist)
                            {
                                if (dist <= pickDist)
                                    continue;
                            }
                            else if (p.Id >= pickId)
                            {
                                continue;
                            }
                        }
                        pick = p;
                        pickPower = power;
                        pickDist = dist;
                        pickId = p.Id;
                    }

                    if (pick == null)
                        break;
                    actors.Add(pick);
                    candidates.Remove(pick);
                    if (pick.BelongCity != null)
                        OutpostRuntime.Get(pick.BelongCity.Id).personCount--;
                }
            }
            else
            {
                // 候选不够 → 全部召唤 —— :355-359
                for (int i = 0; i < candidates.Count; i++)
                {
                    actors.Add(candidates[i]);
                    if (candidates[i].BelongCity != null)
                        OutpostRuntime.Get(candidates[i].BelongCity.Id).personCount--;
                }
            }

            if (actors.Count == 0)
                return true;

            for (int i = 0; i < actors.Count; i++)
            {
                Person person = actors[i];
                if (person == null || !person.IsAlive)
                    continue;
                PersonStateSystem.MoveToCity(person, city);
                OutpostRuntime.idlePersonList.Remove(person);
            }

            // 记账 —— :365-367
            OutpostRuntime.actionPoint -= cost;
            OutpostRuntime.gold -= goldCost;
            selfInfo.personCount += actors.Count;
            OutpostRuntime.MarkExecuted();

            if (AIConfig.Instance.logOutpostAI)
                Sango.Log.Info($"*[据点AI]{city.Name} 召唤 {actors.Count} 人（剩余行动力{OutpostRuntime.actionPoint}）");
            return true;
        }

        // ==================================================================================
        //  Transport —— 组建运输队把富余物资送往需要的地方
        // ==================================================================================

        /// <summary>
        /// 据点级"运输"命令。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_mil_transport.cpp:5-207 运输命令。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>恒为 true（原版忽略返回值）</returns>
        public static bool AITransport(City city, Scenario scenario)
        {
            int cost = JobType.GetJobCostAP((int)CityJobType.MakeTansport);

            // 【诊断日志】运输队"没出现"时，用这条定位卡在哪个门禁。
            // 受 AIConfig.logOutpostAI 开关控制（与其它 *[据点AI] 日志同源），默认不刷屏。
            // 原版 kyoten_transport 同样是二十来处 `return true` 静默退出
            // （s11_game_ai_kyoten_cmd_mil_transport.cpp:5-207），加日志不改判定。
            bool Skip(string reason)
            {
                if (AIConfig.Instance.logOutpostAI)
                    Sango.Log.Info($"*[运输AI]{city.Name} 不组建运输队：{reason}");
                return true;
            }

            // 关隘 / 港口不执行运输 —— s11_game_ai_kyoten.cpp:169-171 的注释 + 本函数 :17-19
            if (!city.IsCity())
                return Skip("关隘 / 港口不执行运输命令");
            // 内政设施未达最低配置 → 不作为运输源 —— :47-50
            if (!CityFacilityRequirement.MeetsMinGovFacilityCount(city))
                return Skip("内政设施未达运输源最低配置");
            // 玩家第 1 军团（直辖军团）不自动运输 —— :14-16
            // 原版判定是 `building->get_district_id() == force_->get_sub_district_id(1)`，
            // 即"据点属于第 1 号军团"，与"当前正在执行哪个军团"无关。
            // 不能用 CurRunCorps：Force.Run 会把 CurRunCorps 设成**正在跑的委任军团**
            // （Force.cs:1411-1420），那样每个委任军团都会在派运输队时被误判成直辖军团，
            // 结果是玩家所有军团都不发车。
            if (city.BelongForce != null && city.BelongForce.IsPlayer && city.BelongCorps != null
                && city.BelongCorps.IsCaptainCorps)
                return Skip("玩家第 1 军团（直辖）不自动运输");
            // 军团委任 · 禁止运输（本项目自行新增的委任项，原版无此项）。
            // CityAI.AIMakeSupplyTroop 的注释已写明这一项"禁的是城内资源运输"，
            // 但此前只钳制了战场补给队，据点级运输队没有检查，导致玩家勾"禁止"后运输队照样发车。
            if (city.BelongCorps != null
                && city.BelongCorps.GetAppointValue(Corps.AppointContentType.TransportDisable) == 1)
                return Skip("军团委任禁止运输");

            // 玩家指定运输源（后续"借调守将"与"终点选择"两处复用）—— :22 / :73
            bool isPlayerTransportSrc = city.BelongForce != null && city.BelongForce.IsPlayer
                && city.BelongCorps != null
                && city.BelongCorps.districtTransportSrcId == city.Id;

            // 【玩家专用：借调守将】治安 ≥ 92 时，可以临时把守将派去押运 —— :21-30
            Person borrowedGuard = null;
            if (isPlayerTransportSrc && city.security >= 92 && city.BelongForce.guardPersonIds != null)
            {
                int guardId;
                if (city.BelongForce.guardPersonIds.TryGetValue(city.Id, out guardId))
                {
                    Person g = scenario.personSet.Get(guardId);
                    if (g != null && g.IsAlive && g.IsFree && g.CurrentCity == city)
                        borrowedGuard = g;
                }
            }

            // 无可用武将（借调的守将也算一个）—— :28-30
            if (OutpostRuntime.idlePersonList.Count == 0)
            {
                if (borrowedGuard == null)
                    return Skip("无空闲武将可押运");
                // 借调落地：放进可派池并解除守将身份 —— :152-156
                OutpostRuntime.idlePersonList.Add(borrowedGuard);
                city.BelongForce.guardPersonIds.Remove(city.Id);
                if (AIConfig.Instance.logOutpostAI)
                    Sango.Log.Info($"*[据点AI]{city.Name} 借调守将 {borrowedGuard.Name} 押运");
            }
            // 行动力不足 —— :31-34
            if (OutpostRuntime.actionPoint < cost)
                return Skip($"行动力不足（剩余 {OutpostRuntime.actionPoint}，需要 {cost}）");
            // 粮 / 兵不足 —— :35-40
            if (city.food <= 0 || city.troops <= 0)
                return Skip($"城中无粮或无兵（粮 {city.food} 兵 {city.troops}）");

            OutpostInfo info = OutpostRuntime.Get(city.Id);
            // 战斗中的据点不运输 —— :41-43
            if (info.state == OutpostState.Battle)
                return Skip("据点处于交战状态");
            // 18 回合冷却 —— :44-46
            int turnsSinceTransport = GetTurnsSinceLastTransport(city);
            if (turnsSinceTransport < 18)
                return Skip($"距上次运输仅 {turnsSinceTransport} 回合（需满 18 回合）");
            // 本据点自身粮食不够支撑（前线 20 回合 / 后方 10 回合）—— :51-55
            int turnCount = info.state == OutpostState.Front ? 20 : 10;
            int selfFood = ForceAI.CalcExpectedFoodUse(city.troops, turnCount);
            if (city.food < selfFood)
                return Skip($"自身存粮不足以支撑 {turnCount} 回合（有 {city.food}，需 {selfFood}）");

            // 富余物资（含兵装）—— :56-69
            int extraTroops, extraFood, extraGold;
            int[] extraEquipment;
            if (!GetExtraResource(city, out extraTroops, out extraFood, out extraGold, out extraEquipment))
                return Skip("没有富余资源可运");
            if (extraTroops < 100)
                return Skip($"富余兵力仅 {extraTroops}（需 ≥ 100）");
            if (extraFood < ForceAI.CalcExpectedFoodUse(extraTroops, turnCount))
                return Skip($"富余军粮不足（{extraFood}，运 {extraTroops} 兵需 {ForceAI.CalcExpectedFoodUse(extraTroops, turnCount)}）");

            // 目标据点 —— :71-83
            // 【玩家指定运输源】原版在 `player && building_id == transport_src_` 时改走
            // `get_player_district_transport_dest`（s11_game_ai_kyoten_cmd_mil_transport.cpp:71-81），
            // 该路径**不受 3 跳可达限制**，直接用玩家在本军团指定的终点。
            // 本项目此前算出了 `districtTransportSrcId` 却无任何读取方，等于整条功能没接上。
            // `isPlayerTransportSrc` 已在函数开头算好（借调守将也用它）。
            City target;
            if (isPlayerTransportSrc)
            {
                int destId = city.BelongCorps.GetTransportDestCityId(scenario);
                target = destId > 0 ? scenario.citySet.Get(destId) : null;
                // 终点校验：活着 / 同势力 / 非自身（原版 :417-431 的三个条件）
                if (target != null
                    && (!target.IsAlive || target.BelongForce != city.BelongForce || target == city))
                    target = null;
            }
            else
            {
                target = GetTransportDest(city);
            }
            if (target == null)
                return Skip(isPlayerTransportSrc ? "玩家指定的运输终点无效（不存在 / 已易主 / 就是本城）" : "找不到可达的运输目标据点");

            // 按目标容量裁剪 —— :86-96
            extraTroops = System.Math.Min(extraTroops, target.TroopsLimit - target.troops);
            extraFood = System.Math.Min(extraFood,
                target.FoodLimit - target.food + ForceAI.CalcExpectedFoodUse(extraTroops, turnCount));
            extraGold = System.Math.Min(extraGold, target.GoldLimit - target.gold);

            // 兵装按"目标还能收多少"裁剪 —— :89-90
            // 原版：`extra[i] = min(单队上限 - 目标现有[i], extra[i])`，
            // 基础兵装用 max_unit_equipment_quantity、攻城器械/舰船用 max_unit_crew_equipment_quantity。
            ScenarioVariables variables = scenario.Variables;
            if (extraEquipment != null && target.itemStore != null)
            {
                for (int i = 1; i < extraEquipment.Length; i++)
                {
                    int cap = i <= (int)ItemStoreKindType.Horse
                        ? variables.maxUnitEquipmentQuantity
                        : variables.maxUnitCrewEquipmentQuantity;
                    int targetHas = target.itemStore.GetNumber(i);
                    extraEquipment[i] = System.Math.Min(cap - targetHas, extraEquipment[i]);
                    if (extraEquipment[i] < 0)
                        extraEquipment[i] = 0;
                }
            }

            if (extraTroops <= 0 || extraFood <= 0)
                return Skip($"目标[{target.Name}]容量已满（裁剪后可运 兵{extraTroops} 粮{extraFood}）");

            int sendGold = 0;
            int sendFood = 0;
            int sendTroops = 0;

            OutpostInfo targetInfo = OutpostRuntime.Get(target.Id);
            if (target.IsCity())
            {
                // 目标都市：兵按粮推算 —— :102-116
                if (targetInfo.maxTroops - target.troops <= 0)
                {
                    int maxTroops = ForceAI.CalcExpectedDeployableTroops(
                        target.food + extraFood, targetInfo.foodIncome, 20);
                    sendTroops = maxTroops - target.troops;
                    if (sendTroops < 0)
                        sendTroops = 5000;
                    extraTroops = System.Math.Min(sendTroops, extraTroops);
                }
                sendTroops = extraTroops;
                sendGold = extraGold;
                sendFood = extraFood;
            }
            else
            {
                // 目标港关：兵按统率推算，粮按 40 回合 —— :117-128
                int recTroops = ForceAI.GetMaxCommandSum(target, targetInfo.minPersonCount);
                recTroops = System.Math.Min(recTroops,
                    System.Math.Min(targetInfo.personCount * 7500, city.TroopsLimit));
                sendTroops = System.Math.Min(recTroops - target.troops, extraTroops);
                int recFood = ForceAI.CalcExpectedFoodUse(target.food, 20);
                int shortFood = recFood - city.food;
                sendFood = ForceAI.CalcExpectedFoodUse(sendTroops, 40);
                if (shortFood > 0)
                    sendFood += shortFood;
                sendFood = System.Math.Min(sendFood, extraFood);
            }

            // 单队上限 clamp —— :142-144
            // 原版：troops/food/gold 各自 clamp 到 max_unit_transport_*。
            // 走 Transport*Limit 而不是原始字段：剧本配置里把上限配成 0 表示"不限"，
            // 直接用 0 做 Clamp 上限会把所有运量裁成 0。
            sendTroops = System.Math.Clamp(sendTroops, 0, variables.TransportTroopLimit);
            sendFood = System.Math.Clamp(sendFood, 0, variables.TransportFoodLimit);
            sendGold = System.Math.Clamp(sendGold, 0, variables.TransportGoldLimit);

            if (sendTroops <= 0 || sendFood <= 0)
                return Skip($"单队上限裁剪后无可运量（兵{sendTroops} 粮{sendFood}，上限 兵{variables.TransportTroopLimit} 粮{variables.TransportFoodLimit}）");

            // 兵装随队：按 get_extra_resource 的富余量、且不超过运输兵数装载 —— :136-141
            ItemStore cargo = BuildTransportItems(extraEquipment, sendTroops);

            // 组建运输队：复用既有的运输队创建入口 —— :152-190
            Troop troop = AIMakeTransportTroop(city, target, sendTroops, sendGold, sendFood, cargo, scenario);
            if (troop == null)
            {
                // 具体原因由 AIMakeTransportTroop 打出（*[运输AI] 前缀），此处只标记"本次取消"
                Sango.Log.Warning($"*[运输AI]{city.Name} 本次运输已取消（失败原因见上一条日志）");
                return true;
            }

            // 记账 —— :192-205
            OutpostRuntime.actionPoint -= cost;
            OutpostRuntime.gold -= sendGold;
            OutpostRuntime.food -= sendFood;
            SetLastTransportTurn(city, scenario);
            OutpostRuntime.MarkExecuted();

            if (AIConfig.Instance.logOutpostAI)
                // 【方向诊断】把源 / 目标的据点态势一并打进日志：
                // 正常运输的方向必须是"距国境更近"（数字不变大），
                // 若出现"源 0 → 目标 3"这类反向记录，说明 distanceFromBorder / state 算错，
                // 而不是运输命令本身判错。这是"一边送兵进来、一边把兵运回去"最直接的证据。
                Sango.Log.Info($"*[据点AI]{city.Name} 运输 → {target.Name} 兵{sendTroops} 粮{sendFood} 金{sendGold}" +
                               $"（运输队「{troop.Name}」{troop.Leader?.Name}，剩余行动力{OutpostRuntime.actionPoint}）" +
                               $" [源 {info.state}/距国境{info.distanceFromBorder} → 目标 {targetInfo.state}/距国境{targetInfo.distanceFromBorder}]");
            return true;
        }

        /// <summary>
        /// 选运输目标。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_mil_transport.cpp:209-255 get_transport_dest。
        /// 规则：源在国境则不发；目标不能是战斗中的据点、不能没将、必须是都市、不能比源更靠后、
        ///       不能已经在运输中；多个候选取"邻接敌据点最多"的那个。
        /// </summary>
        /// <param name="city">出发据点</param>
        /// <returns>目标据点；没有返回 null</returns>
        static City GetTransportDest(City city)
        {
            OutpostInfo srcInfo = OutpostRuntime.Get(city.Id);
            // 前线不运输 —— :215-217
            if (srcInfo.state == OutpostState.Front)
                return null;

            List<City> destList = GetTransportDestBuildingList(city, support: false);
            if (destList.Count == 0)
                return null;

            City best = null;
            float bestScore = -1;
            bool isPlayer = city.BelongForce != null && city.BelongForce.IsPlayer;

            for (int i = 0; i < destList.Count; i++)
            {
                City dest = destList[i];
                if (dest == null || !dest.IsAlive)
                    continue;
                if (isPlayer && dest.BelongCorps != city.BelongCorps)
                    continue;

                OutpostInfo destInfo = OutpostRuntime.Get(dest.Id);
                if (destInfo.state == OutpostState.Battle)
                    continue;
                if (destInfo.personCount <= 0)
                    continue;
                if (!dest.IsCity())
                    continue;
                // 比源更靠后 → 不送 —— :243-245
                if (srcInfo.distanceFromBorder < destInfo.distanceFromBorder)
                    continue;
                // 已在运输中 —— :246-249
                if (IsTransporting(dest))
                    continue;

                // 【物资需求板】在原"邻接敌据点最多"的评分上叠加真实缺口（缺粮 / 缺金 / 缺兵 / 前线）。
                float score = destInfo.neighborEnemyOutpostCount + LogisticsPlanner.GetTransportBias(dest);
                if (best == null || score > bestScore)
                {
                    best = dest;
                    bestScore = score;
                }
            }
            return best;
        }

        /// <summary>
        /// 候选运输目标（普通运输最多三跳，支援只限一跳）。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_mil_transport.cpp:257-386 get_transport_dest_building_list。
        /// 三类分支：源是前线都市 / 源是后方都市 / 源是港关。
        /// </summary>
        /// <param name="src">出发据点</param>
        /// <param name="support">是否为支援指令</param>
        /// <returns>候选目标列表</returns>
        static List<City> GetTransportDestBuildingList(City src, bool support)
        {
            List<City> result = new List<City>();
            OutpostInfo srcInfo = OutpostRuntime.Get(src.Id);
            if (srcInfo.state == OutpostState.Battle)
                return result;

            List<City> reachable = GetReachableOutpost(src, support ? 1 : 3);
            if (reachable.Count == 0)
                return result;

            bool isPlayer = src.BelongForce != null && src.BelongForce.IsPlayer;

            if (src.IsCity())
            {
                if (srcInfo.state == OutpostState.Front)
                {
                    // 前线都市 → 优先补给同样在前线且资源不足的据点 —— :274-313
                    for (int i = 0; i < reachable.Count; i++)
                    {
                        City dest = reachable[i];
                        if (dest == null || !dest.IsAlive)
                            continue;
                        OutpostInfo destInfo = OutpostRuntime.Get(dest.Id);
                        if (destInfo.state == OutpostState.Battle)
                            continue;
                        if (isPlayer && dest.BelongCorps != src.BelongCorps)
                            continue;
                        if (destInfo.state != OutpostState.Front)
                            continue;

                        if (dest.IsCity())
                        {
                            if (destInfo.shortage)
                                result.Add(dest);
                        }
                        else if (src.BelongCity != null && src.BelongCity.Id == dest.Id)
                        {
                            result.Add(dest);
                        }
                    }
                }
                else
                {
                    // 后方都市 → 送往更靠近国境的都市 / 前线港关 —— :315-341
                    for (int i = 0; i < reachable.Count; i++)
                    {
                        City dest = reachable[i];
                        if (dest == null || !dest.IsAlive)
                            continue;
                        OutpostInfo destInfo = OutpostRuntime.Get(dest.Id);
                        if (destInfo.state == OutpostState.Battle)
                            continue;
                        if (isPlayer && dest.BelongCorps != src.BelongCorps)
                            continue;

                        if (dest.IsCity())
                        {
                            if (destInfo.distanceFromBorder < srcInfo.distanceFromBorder)
                                result.Add(dest);
                        }
                        else if (destInfo.state == OutpostState.Front)
                        {
                            result.Add(dest);
                        }
                    }
                }
            }
            else
            {
                // 港关 → 只送最近的都市 —— :343-376
                if (srcInfo.state == OutpostState.Front)
                    return result;

                int bestDistance = int.MaxValue;
                for (int i = 0; i < reachable.Count; i++)
                {
                    City dest = reachable[i];
                    if (dest == null || !dest.IsAlive || !dest.IsCity())
                        continue;
                    OutpostInfo destInfo = OutpostRuntime.Get(dest.Id);
                    if (destInfo.state == OutpostState.Battle)
                        continue;
                    if (isPlayer && dest.BelongCorps != src.BelongCorps)
                        continue;

                    int distance = GetOutpostDistance(src, dest);
                    if (distance < bestDistance)
                    {
                        result.Clear();
                        result.Add(dest);
                        bestDistance = distance;
                    }
                    else if (distance == bestDistance)
                    {
                        result.Add(dest);
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// 计算据点"除去最低驻军需求之外"的富余物资（兵 / 粮 / 金 / 兵装）。
        ///
        /// 对齐出处：s11_game_ai_kyoten.cpp:252-272 get_extra_resource。
        /// <code>
        /// command = min(max_command_sum(building, min_person_count), 5000 * min_person_count)
        /// if (command &lt; 5000) return false
        /// troops = troops - command
        /// food   = food - expected_food_use(command, state==Front ? 20 : 10)
        /// if (gold_income &gt; 0) gold = max((gold - gold_expenses*6)*3/4, 0)
        /// for (i = 枪 .. 马) equipment[i] = max(数量[i] - command, 0)
        /// if (state != Front) for (i = 冲车 .. 投石) equipment[i] = 数量[i]   // 后方攻城器可全运
        /// return true
        /// </code>
        /// 注意：原版**不**在这里判断"有没有富余"，只要 command ≥5000 就返回 true，
        /// 富余量可能为负，由调用方（运输 / 支援）各自设阈值。这里保持一致。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="troops">输出：富余兵力</param>
        /// <param name="food">输出：富余粮食</param>
        /// <param name="gold">输出：富余金钱</param>
        /// <param name="equipmentQuantity">输出：各类兵装的可运量（按 ItemStoreKindType 索引）</param>
        /// <returns>是否算得出来（false 表示该据点连最低编制都撑不起）</returns>
        public static bool GetExtraResource(City city, out int troops, out int food, out int gold,
            out int[] equipmentQuantity)
        {
            troops = 0;
            food = 0;
            gold = 0;
            equipmentQuantity = new int[(int)ItemStoreKindType.Boat + 1];

            if (city == null || city.itemStore == null)
                return false;

            OutpostInfo info = OutpostRuntime.Get(city.Id);
            int command = ForceAI.GetMaxCommandSum(city, info.minPersonCount);
            command = System.Math.Min(command, 5000 * info.minPersonCount);
            if (command < 5000)
                return false;

            troops = city.troops - command;
            int turnCount = info.state == OutpostState.Front ? 20 : 10;
            food = city.food - ForceAI.CalcExpectedFoodUse(command, turnCount);
            if (info.goldIncome > 0)
                gold = System.Math.Max((city.gold - info.goldExpenses * OutpostRuntime.GoldReserveTurn) * 3 / 4, 0);

            // 基础兵装：留够 command 的量 —— :264-265
            for (int i = (int)ItemStoreKindType.Spear; i <= (int)ItemStoreKindType.Horse; i++)
                equipmentQuantity[i] = System.Math.Max(city.itemStore.GetNumber(i) - command, 0);

            // 后方据点的攻城器械 / 船只可以全部运走 —— :266-270
            if (info.state != OutpostState.Front)
            {
                for (int i = (int)ItemStoreKindType.Helepolis; i <= (int)ItemStoreKindType.Boat; i++)
                    equipmentQuantity[i] = city.itemStore.GetNumber(i);
            }

            return true;
        }

        /// <summary>
        /// 组装随运输队带走的兵装。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_mil_transport.cpp:136-141
        /// （AI 分支：<c>equipment_quantity[i] = min(富余, 运输兵数)</c>，i 取枪 / 戟 / 弩 / 马）。
        /// 富余量直接取 <see cref="GetExtraResource"/> 的输出，不再另算保留量。
        /// </summary>
        /// <param name="extraEquipment">GetExtraResource 算出的各类兵装可运量</param>
        /// <param name="sendTroops">本次运输的兵力</param>
        /// <returns>兵装清单；没有可运的返回 null</returns>
        static ItemStore BuildTransportItems(int[] extraEquipment, int sendTroops)
        {
            if (extraEquipment == null || sendTroops <= 0)
                return null;

            ItemStore cargo = new ItemStore();
            for (int i = (int)ItemStoreKindType.Spear; i <= (int)ItemStoreKindType.Horse; i++)
            {
                if (i >= extraEquipment.Length)
                    break;
                int take = System.Math.Min(extraEquipment[i], sendTroops);
                if (take > 0)
                    cargo.Add(i, take);
            }

            return cargo.TotalNumber > 0 ? cargo : null;
        }

        /// <summary>
        /// 该据点是否已有运输队在途。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_mil_transport.cpp:247 的 get_deploy_id(dest, DeployType_Transport)。
        /// 本项目以部队任务类型判定。
        /// </summary>
        /// <param name="city">目标据点</param>
        /// <returns>是否在途</returns>
        static bool IsTransporting(City city)
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || city == null)
                return false;

            // 【性能】优先查世界快照的在途索引，避免每个据点都把 troopsSet 全表扫一遍。
            // 快照按回合构建并在势力行动前局部刷新，同回合新建的运输 / 支援队会通过
            // AIWorldSnapshot.NoteTransportDeployed 写入实时覆盖层，因此负结果可以直接采信。
            if (AIConfig.Instance.useWorldSnapshot)
            {
                AIWorldSnapshot snapshot = AIWorldSnapshot.Current;
                if (snapshot != null && snapshot.Scenario == scenario && snapshot.Turn == scenario.TurnCount)
                    return snapshot.IsTransportingTo(city, city.BelongForce);
            }

            for (int i = 0; i < scenario.troopsSet.Count; i++)
            {
                Troop troop = scenario.troopsSet[i];
                if (troop == null || !troop.IsAlive)
                    continue;
                if (troop.BelongForce != city.BelongForce)
                    continue;

                // 【驻防型支援】跨军团支援不并兵，改用 TroopProtectCity 驻守目标城
                // （见 SupportMilitary 与 Troop.garrisonLastBattleTurn）。
                // 它的 deployType 是 Defense 而不是 Transport，但同样属于"已有外部兵力在往这座城去"，
                // 不认它就会出现"一边派驻防队过去、一边把这城的守军运回后方"的对冲。
                if (troop.garrisonLastBattleTurn > 0
                    && troop.missionType == (int)MissionType.TroopProtectCity
                    && troop.missionTarget == city.Id)
                    return true;

                // 【原版对齐】get_deploy_id(dest_id, DeployType_Transport)
                // （s11_game_ai_kyoten_cmd_mil_transport.cpp:247）判的是**部署意图 + 目标**，
                // 不是任务类型。原版把"支援部队"（mil_support.cpp:190）和"运输队"
                // （mil_transport.cpp:181-186）都登记成 DeployType_Transport，
                // 两条命令因此互相可见 —— 同一座目标城不会被"一边送进去、一边运出来"。
                // 旧实现只认 missionType == TroopTransformGoodsToCity，
                // 支援部队（TroopMovetoCity）完全隐身，互斥彻底失效。
                if ((TroopDeployType)troop.deployType == TroopDeployType.Transport
                    && troop.deployTarget == city.Id)
                    return true;

                // 【旧存档兜底】意图层是后加的序列化字段，老存档里可能是 0。
                // 任务类型判定保留，避免老档里的运输队被漏判。
                if (troop.missionType == (int)MissionType.TroopTransformGoodsToCity
                    && troop.missionTarget == city.Id)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 距上次运输的回合数。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_mil_transport.cpp:45 的 ai_table_get_turns_since_last_transport。
        /// </summary>
        /// <param name="city">据点</param>
        /// <returns>回合数；从未运输过返回 int.MaxValue</returns>
        static int GetTurnsSinceLastTransport(City city)
        {
            if (city == null || city.BelongForce == null || city.BelongForce.lastTransportTurn == null)
                return int.MaxValue;
            int turn;
            if (!city.BelongForce.lastTransportTurn.TryGetValue(city.Id, out turn))
                return int.MaxValue;
            Scenario scenario = Scenario.Cur;
            int now = scenario != null ? scenario.TurnCount : 0;
            return now - turn;
        }

        /// <summary>
        /// 记录本次运输回合。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        static void SetLastTransportTurn(City city, Scenario scenario)
        {
            if (city == null || city.BelongForce == null)
                return;
            if (city.BelongForce.lastTransportTurn == null)
                city.BelongForce.lastTransportTurn = new Dictionary<int, int>();
            city.BelongForce.lastTransportTurn[city.Id] = scenario != null ? scenario.TurnCount : 0;
        }

        // ==================================================================================
        //  Merchant / MerchantExtra —— 粮食买卖（两个方向，两条命令）
        // ==================================================================================

        /// <summary>
        /// 商人：金 / 粮出现单边赤字时**卖粮换金**。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd.cpp:622-703 kyoten_merchant。
        /// <para>
        /// 原版这条命令只处理"一正一负"的局面（都赤字 / 都黑字都直接返回），
        /// 负号表示卖出粮食、正号表示买入 —— 本项目 <c>City.JobTradeFood</c> 的
        /// <c>goldNum</c> 参数同样是"正买负卖"，因此可以直接映射。
        /// </para>
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>恒为 true</returns>
        public static bool AIMerchant(City city, Scenario scenario)
        {
            if (city == null || !city.IsCity())
                return true;

            int cost = JobType.GetJobCostAP((int)CityJobType.TradeFood);
            // 无可用武将 —— :632-634
            if (OutpostRuntime.idlePersonList.Count == 0)
                return true;
            // 本回合已经交易过 —— :635-637
            if (city.GetJobCounter((int)CityJobType.TradeFood) > 0)
                return true;
            // 行动力不足 —— :638-640
            if (OutpostRuntime.actionPoint < cost)
                return true;

            OutpostInfo info = OutpostRuntime.Get(city.Id);
            // 6 回合后的金 / 2 回合后的粮 —— :642-643
            int goldIncome = info.goldIncome * OutpostRuntime.GoldReserveTurn;
            int foodIncome = info.foodIncome * 2;
            // 本月粮食消耗 —— :644-646（原版按"剩余天数比例"折算，这里直接用月消耗，偏保守）
            int foodUse = info.foodUse;
            if (info.state == OutpostState.Battle)
                foodUse = ForceAI.CalcExpectedFoodUse(city.troops, 10);

            int goldAfter = city.gold + goldIncome;
            int foodAfter = city.food + foodIncome;
            int foodNight = city.food - foodUse;
            if (foodNight < foodAfter)
            {
                foodAfter = foodNight;
                foodIncome = foodUse;
            }

            // 金粮双赤字 → 无解；双黑字 → 交给 MerchantExtra —— :656-661
            if (foodAfter < 0 && goldAfter < 0)
                return true;
            if (foodAfter >= 0 && goldAfter >= 0)
                return true;

            Person actor = PickBestPolitics();
            if (actor == null)
                return true;

            if (foodAfter >= 0)
            {
                // 金赤字、粮有余 → 卖粮换金 —— :669-676
                int n = System.Math.Min(
                    (city.food - ForceAI.CalcExpectedFoodUse(city.troops, 20)) / 2,
                    foodAfter / 2);
                if (n <= 0)
                    return true;
                if (!city.JobTradeFood(new[] { actor }, -n))
                    return true;
                Sango.Log.Info($"*[据点AI]{city.Name} 卖粮{n}换金（{actor.Name}）");
            }
            else
            {
                // 粮赤字 → 买粮，交给买粮命令 —— :677-685
                return AITradeFood(city, scenario);
            }

            OutpostRuntime.actionPoint -= cost;
            OutpostRuntime.idlePersonList.Remove(actor);
            OutpostRuntime.MarkExecuted();
            return true;
        }

        /// <summary>
        /// 商人（富余）：金不算多、粮有大量余量时卖粮；粮紧金多时买粮。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd.cpp:705-778 kyoten_merchant_extra，
        /// 其内部先调 :780-845 的 kyoten_merchant_buy_extra_food 再走卖粮分支。
        /// <para>
        /// 【未搬的一处】原版卖粮前会判 <c>city-&gt;get_rate() &gt; 50</c>（粮价高则惜售）。
        /// 本项目的粮价系数语义未定型（<c>City.hasBusiness</c> 是商人活跃度），
        /// 因此这里不做惜售判断 —— 差异状态：⚠️ 缺粮价判断。
        /// </para>
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>恒为 true</returns>
        public static bool AIMerchantExtra(City city, Scenario scenario)
        {
            if (city == null || !city.IsCity())
                return true;

            int cost = JobType.GetJobCostAP((int)CityJobType.TradeFood);
            if (OutpostRuntime.idlePersonList.Count == 0)
                return true;
            if (city.GetJobCounter((int)CityJobType.TradeFood) > 0)
                return true;
            if (OutpostRuntime.actionPoint < cost)
                return true;

            // 先试"买粮"（金多粮少）—— 原版 kyoten_merchant_buy_extra_food
            if (TryBuyExtraFood(city))
                return true;

            // 粮价高则惜售 —— 原版 :727-729 的 <c>city-&gt;get_rate() &gt; 50</c>。
            // `City.rate` 已按原版逐月刷新（30~70，7 月最贵），语义与 get_rate 一致。
            if (city.rate > 50)
                return true;

            // 以下为卖粮分支 —— :731-770
            OutpostInfo info = OutpostRuntime.Get(city.Id);

            // 6 回合后的金；不足 10000 → 说明还算缺钱，可以卖 —— :731-736
            int gold = city.gold;
            int goldIncome = info.goldIncome * 6;
            if (goldIncome < 0)
                gold += goldIncome;
            if (gold >= 10000)
                return true;

            // 4 回合后的粮；要留够 33 回合 —— :738-746
            int food = city.food;
            int foodIncome = info.foodIncome * 4;
            if (foodIncome < 0)
                food += foodIncome;
            int troops = System.Math.Max(city.troops, 15000);
            int keepFood = ForceAI.CalcExpectedFoodUse(troops, 33);
            if (food < keepFood + 10000)
                return true;

            Person actor = PickBestPolitics();
            if (actor == null)
                return true;
            // 政治 <50 时 80% 不做 —— :754-755
            if (actor.Politics < 50 && GameRandom.Chance(80))
                return true;

            int n = food - keepFood;
            // 至少卖 10000 粮 —— :758-760
            if (n < 10000)
                return true;

            if (!city.JobTradeFood(new[] { actor }, -n))
                return true;

            OutpostRuntime.actionPoint -= cost;
            OutpostRuntime.idlePersonList.Remove(actor);
            OutpostRuntime.MarkExecuted();
            Sango.Log.Info($"*[据点AI]{city.Name} 卖出余粮{n}（{actor.Name}）");
            return true;
        }

        /// <summary>
        /// 买粮：金 >12000 且存粮不足 36 回合时补粮。
        /// 对齐出处：s11_game_ai_kyoten_cmd.cpp:780-845 kyoten_merchant_buy_extra_food。
        /// </summary>
        /// <param name="city">据点</param>
        /// <returns>是否已买</returns>
        static bool TryBuyExtraFood(City city)
        {
            // 【委任钳制 · 金 / 粮】买粮要花金，与 "重视储金" / "轻视储粮" 直接冲突，这里一并拦住。
            // 对齐 CityAI.AITradeFood 的同一口径（那边早已判这两项），避免据点级商人命令绕开委任设置。
            // 原版 `kyoten_merchant_buy_extra_food`（s11_game_ai_kyoten_cmd.cpp:780-845）没有这两项判断，
            // 属本项目按既有委任语义补齐。
            Corps corps = city.BelongCorps;
            if (corps != null
                && (corps.GetAppointValue(Corps.AppointContentType.ConserveGold) == 1
                    || corps.GetAppointValue(Corps.AppointContentType.Store_Food) == 1))
                return false;

            OutpostInfo info = OutpostRuntime.Get(city.Id);

            // 6 回合后的金；不足 12000 → 不买 —— :796-801
            int gold = city.gold;
            int goldIncome = info.goldIncome * 6;
            if (goldIncome < 0)
                gold += goldIncome;
            if (gold < 12000)
                return false;

            // 4 回合后的粮；够 36 回合 → 不买 —— :803-810
            int food = city.food;
            int foodIncome = info.foodIncome * 4;
            if (foodIncome < 0)
                food += foodIncome;
            int troops = System.Math.Max(city.troops, 10000);
            int keepFood = ForceAI.CalcExpectedFoodUse(troops, 36);
            if (food > keepFood)
                return false;

            Person actor = PickBestPolitics();
            if (actor == null)
                return false;
            if (actor.Politics < 50 && GameRandom.Chance(80))
                return false;

            // 买粮量 = 缺口 ×1.25，但要给国库留一半金 —— :820-827
            int need = keepFood * 5 / 4 - food;
            int keepGold = System.Math.Max(city.gold / 2, 10000);
            int budget = System.Math.Max(city.gold - keepGold, 0);
            if (budget <= 0)
                return false;

            // 原版按"粮数"下单，本项目 JobTradeFood 按"金"下单，这里按 1 金≈1 粮折算后取小的那个
            int goldNum = System.Math.Min(budget, need);
            if (goldNum <= 0)
                return false;

            if (!city.JobTradeFood(new[] { actor }, goldNum))
                return false;

            // 行动力扣减 —— 与其它据点命令一致（原版每条命令在自己体内扣一次）。
            // 此前该分支只 MarkExecuted 未扣 AP，靠调度器兜底；调度器统一扣减移除后需在此补上。
            OutpostRuntime.actionPoint -= JobType.GetJobCostAP((int)CityJobType.TradeFood);
            OutpostRuntime.idlePersonList.Remove(actor);
            OutpostRuntime.MarkExecuted();
            return true;
        }

        /// <summary>
        /// 取政治力最高的可下令武将（原版商人类命令统一按政治力选人）。
        /// </summary>
        /// <returns>武将；没有返回 null</returns>
        static Person PickBestPolitics()
        {
            Person best = null;
            for (int i = 0; i < OutpostRuntime.idlePersonList.Count; i++)
            {
                Person p = OutpostRuntime.idlePersonList[i];
                if (p == null || !p.IsAlive || !p.IsFree)
                    continue;
                if (best == null || p.Politics > best.Politics)
                    best = p;
            }
            return best;
        }

        // ==================================================================================
        //  Support —— 支援（派兵 / 搬资源）
        // ==================================================================================

        /// <summary>
        /// 据点级"支援"命令主入口。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_mil_support.cpp:5-42。
        /// 四段顺序照搬：
        ///   ① 派兵支援被围攻的据点
        ///   ② 港关 → 把富余资源运回最近都市
        ///   ③ 都市 → 派人 + 送粮去"有资源但没人守"的港关
        ///   ④ 都市 → 把物资送给缺资源 / 缺将的据点
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>恒为 true（原版忽略返回值）</returns>
        public static bool AISupport(City city, Scenario scenario)
        {
            int cost = JobType.GetJobCostAP((int)CityJobType.MakeTansport);

            // 玩家第 1 军团（直辖军团）不自动支援 —— :13-15
            // 同 AITransport：原版是 `get_district_id() == force_->get_sub_district_id(1)`，
            // 不能用 CurRunCorps（执行期它等于正在跑的委任军团）。
            if (city.BelongForce != null && city.BelongForce.IsPlayer && city.BelongCorps != null
                && city.BelongCorps.IsCaptainCorps)
                return true;
            // 无可用武将 —— :16-18
            if (OutpostRuntime.idlePersonList.Count == 0)
                return true;
            // 行动力不足 —— :19-21
            if (OutpostRuntime.actionPoint < cost)
                return true;
            // 兵 / 粮不足 —— :22-27
            if (city.troops <= 0 || city.food <= 0)
                return true;

            OutpostInfo info = OutpostRuntime.Get(city.Id);
            // 战斗中不支援 —— :28-30
            if (info.state == OutpostState.Battle)
                return true;

            if (SupportMilitary(city, scenario))
                return true;

            // 军团委任 · 禁止运输（本项目自行新增的委任项，原版无此项）。
            // 只钳制"资源搬运"这三段（港关收集 / 支援收集 / 支援物资），
            // 上面的 SupportMilitary 是"派兵支援"，由 Reinforce 开关负责，不受此项约束。
            if (city.BelongCorps != null
                && city.BelongCorps.GetAppointValue(Corps.AppointContentType.TransportDisable) == 1)
                return true;

            if (!city.IsCity())
                return SupportCollect(city, scenario);
            if (SupportForCollect(city, scenario))
                return true;
            if (SupportResource(city, scenario))
                return true;
            return true;
        }

        /// <summary>
        /// 派兵支援"正在交战且兵力不足"的据点。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_mil_support.cpp:44-212 support_military。
        /// <para>
        /// 【动作层】原版在这一步反复调 <c>com_deploy</c>，按"目标还缺多少兵"逐支编成部队
        /// （带兵 + 带粮 + 带金 + 一件攻城器械），最多 <c>max_unit_count</c> 支。
        /// 本项目由资材侧统一招标（<see cref="AIMakeTroop"/> 按城池现有兵装/粮草决定兵种与兵力），
        /// 同一条命令内循环组建到 <c>max_unit_count</c>，每支单独扣一次行动力，
        /// 留守兵力 / 粮草 / 行动力不足时自动收尾（与原版逐支扣成本一致）。
        /// </para>
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否已执行支援</returns>
        static bool SupportMilitary(City city, Scenario scenario)
        {
            Force force = city.BelongForce;
            if (force == null)
                return false;

            // 弱小势力 85% 不做 —— :51-53
            // 前置条件 force->is_normal()：异民族 / 贼势力不参与"弱国保守"这条策略。
            if (!force.IsPlayer && force.IsNormal
                && ForceAI.GetPowerRank(force, scenario) < 50 && GameRandom.Chance(85))
                return false;

            // 【委任钳制 · 增援】禁止增援（Reinforce == 1）或和平期时不派兵支援（与 Attack 独立）。
            if (CityAI.IsReinforceForbidden(city) || (scenario != null && scenario.IsPeacePeriod))
                return false;

            OutpostInfo info = OutpostRuntime.Get(city.Id);
            // 只在后 / 中 / 前三态 —— :56-58
            if (info.state == OutpostState.Battle)
                return false;
            // 人太少 —— :59-61
            if (info.personCount <= 3)
                return false;

            int cost = JobType.GetJobCostAP((int)CityJobType.MakeTansport);
            int maxUnitCount = System.Math.Max(info.personCount - info.minPersonCount, 1);
            if (cost > 0)
                maxUnitCount = System.Math.Min(maxUnitCount, OutpostRuntime.actionPoint / cost);
            maxUnitCount = System.Math.Min(maxUnitCount, OutpostRuntime.idlePersonList.Count);
            if (maxUnitCount <= 0)
                return false;

            // 交战中的邻接据点 —— :69-72
            List<City> destList = GetTransportDestBattleBuildingList(city);
            if (destList.Count == 0)
                return false;

            // 筛"兵力不足"的 —— :74-95
            List<City> targetList = new List<City>();
            bool isPlayer = force.IsPlayer;
            for (int i = 0; i < destList.Count; i++)
            {
                City dest = destList[i];
                if (dest == null || !dest.IsAlive)
                    continue;
                if (isPlayer && dest.BelongCorps != city.BelongCorps)
                    continue;
                if (IsTransporting(dest))
                    continue;
                // 目标兵力已过线 —— :86-89
                int minTroops = (dest.IsCity() ? 6000 : 3000) * 2;
                if (dest.troops > minTroops)
                    continue;

                // 【容量预检】目标已经满员时不再往里塞兵。
                // 港关的 TroopsLimit 远低于都市，抵达后 AddTroops 会把溢出部分直接截断
                // （玩家看到的"十万大军进港变四万"就是这么来的）。
                // 跨军团驻防不并兵、不占目标兵力容量，不受本检查影响。
                bool destWillGarrison = dest.BelongCorps != null && city.BelongCorps != null
                                        && dest.BelongCorps != city.BelongCorps
                                        && AIConfig.Instance.supportCrossCorpsAsGarrison;
                if (AIConfig.Instance.supportTargetCapacityGuard && !destWillGarrison && dest.TroopsIsFull)
                    continue;
                // 本据点兵力还不如目标 —— :90-91
                if (city.troops < dest.troops)
                    continue;
                targetList.Add(dest);
            }
            if (targetList.Count == 0)
                return false;

            // 目标选择：都市优先 —— :97-108
            City target = null;
            for (int i = 0; i < targetList.Count; i++)
            {
                City dest = targetList[i];
                if (dest == null || !dest.IsAlive)
                    continue;
                if (target == null || (dest.IsCity() && !target.IsCity()))
                    target = dest;
            }
            if (target == null)
                return false;

            // 留守兵力要求 —— :110-124
            int keepTroops = (city.IsCity() ? 6000 : 3000) * System.Math.Max(info.minPersonCount - 1, 1);
            // 同一都市辖区、本方是港关、目标是都市、且港关兵更多 → 只需留 3000 —— :112-114
            if (city.BelongCity != null && target.BelongCity != null
                && city.BelongCity.Id == target.BelongCity.Id
                && !city.IsCity() && target.IsCity()
                && city.troops > target.troops)
                keepTroops = 3000;
            if (city.troops < keepTroops + 3000)
                return false;
            if (OutpostRuntime.food < ForceAI.CalcExpectedFoodUse(keepTroops, 10))
                return false;
            if (OutpostRuntime.gold < maxUnitCount * 400)
                return false;

            // 动作层：按 maxUnitCount 循环组建、出城、挂"驰援目标据点"任务。
            // 【一次出多支】maxUnitCount 已受"行动力 / 可下令人数 / 留守人数"三者限制，
            // 以前只用了它做上限判断却只组建 1 支，兵力不足的友城等不到第二波。
            // 每支单独扣一次行动力；留守兵力、粮草、行动力不足时自动收尾。
            //
            // 【目标容量】同一条命令内可以连出多支，但目标城只会在抵达时并兵，
            // 期间 city.troops 不会变化。必须用 targetRoom 记录"目标还能再收多少"，
            // 否则多支累加会超过 TroopsLimit，抵达时被 AddTroops 截断。
            // 跨军团驻防（asGarrison）不并兵、不占目标城兵力容量，不参与本预检。
            bool crossCorpsTarget = target.BelongCorps != null && city.BelongCorps != null
                                    && target.BelongCorps != city.BelongCorps;
            bool asGarrisonTarget = crossCorpsTarget && AIConfig.Instance.supportCrossCorpsAsGarrison;
            bool capacityGuard = AIConfig.Instance.supportTargetCapacityGuard && !asGarrisonTarget;
            int targetRoom = capacityGuard ? target.TroopsLimit - target.troops : 0;
            int createdCount = 0;
            while (createdCount < maxUnitCount)
            {
                // 硬上限保护（防止异常数据导致同一帧无限出兵）
                if (createdCount >= MaxEmitTroopPerDispatch)
                    break;
                if (capacityGuard && targetRoom <= 0)
                {
                    Sango.Log.Info($"{city.BelongForce?.Name}向{target.Name}的支援停止：目标兵力已满"
                                    + $"（{target.troops}/{target.TroopsLimit}）");
                    break;
                }
                if (cost > 0 && OutpostRuntime.actionPoint < cost)
                    break;
                if (city.freePersons.Count <= 0)
                    break;
                if (city.troops < keepTroops + 3000)
                    break;
                if (OutpostRuntime.food < ForceAI.CalcExpectedFoodUse(keepTroops, 10))
                    break;
                // 每支按 400 金估算，逐支累加检查
                if (OutpostRuntime.gold < (createdCount + 1) * 400)
                    break;

                // 【容量预检】单支编成兵力不超过目标剩余容量（0 表示不限制）
                Troop troop = AIMakeTroop(city, 20, false, scenario, FormationSync.Enabled ? keepTroops : 0,
                    capacityGuard ? targetRoom : 0, asGarrisonTarget ? FormationTask.Garrison : FormationTask.Merge,
                    destination: target.Id);
                if (troop == null)
                    break;
                troop = CityTroopFactory.EmitTroop(city, troop, scenario);
                if (troop == null)
                    break;                  // 城池被围困，无法出城

                // 【任务类型按"是否跨军团"分流】—— 本项目的自有口径：
                //   · 同军团：沿用原版"送兵并入" —— TroopMovetoCity 抵达后 EnterCity，
                //     兵力进入本军团自己的城，属军团内部调度；
                //   · 跨军团：改用 TroopProtectCity **驻防** —— 不并兵、不进城，
                //     目标城连续 N 回合无战事后回所属城（Troop.garrisonLastBattleTurn）。
                //
                // 【为什么跨军团不能用"送兵并入"】原版支援登记为 DeployType_Transport + Move
                // （s11_game_ai_kyoten_cmd_mil_support.cpp:189-191），抵达后由 unit_enter
                // 直接把兵并入目标城 —— 兵权永久转给目标城。同军团无所谓，跨军团就等于
                // "抽本军团的兵去养别人"，玩家看到的"部队开进君主城后再也回不来"就是这条。
                //
                // 【原版无对应实现】原版没有"跨军团支援"这一层（district 即出兵据点所属军团），
                // 更没有"驻防到期返程"，故驻防分支属本项目自主设计，开关见
                // AIConfig.supportCrossCorpsAsGarrison。
                bool crossCorps = target.BelongCorps != city.BelongCorps;
                bool asGarrison = crossCorps && AIConfig.Instance.supportCrossCorpsAsGarrison;

                if (asGarrison)
                {
                    // 驻防起点回合：保证至少驻满 garrisonIdleTurns 个回合才可能返程。
                    // 必须在 SetMission 之前写 —— TroopProtectCity.Prepare 会读它。
                    troop.garrisonLastBattleTurn = System.Math.Max(scenario.TurnCount, 1);
                    troop.SetMission(MissionType.TroopProtectCity, target.Id);
                    // 意图层记 Defense（防卫己方据点）：部队层的 Defense 分支对
                    // TroopProtectCity 任务就是"保持不动"，不会被改判成运输。
                    troop.deployType = (int)TroopDeployType.Defense;
                    troop.deployTarget = target.Id;
                }
                else
                {
                    // 同军团走"支援据点"专用任务（TroopSupportCity）：
                    // 抵达后同样 EnterCity 并兵，但**途中每回合评估出手机会**，
                    // 被敌军断路时不会像 TroopMovetoCity 那样原地逛街
                    // （Move 的 Prepare 只在路径上有敌方建筑时才评估，完全不管敌军部队）。
                    troop.SetMission(MissionType.TroopSupportCity, target.Id);

                    // 【意图层 · 原版对齐】支援部队在原版登记为 **DeployType_Transport**，不是 Defense：
                    // s11_game_ai_kyoten_cmd_mil_support.cpp:189-191
                    //     context_->unit[unit_id].deploy_type  = DeployType_Transport;
                    //     context_->unit[unit_id].deploy_target = target_id;
                    // 这不是笔误 —— 支援的本质就是"把兵 / 粮运进友方据点"，与运输队同类。
                    // 原版正是靠这个统一标签实现"支援 / 运输"互斥：两条命令都用
                    // `get_deploy_id(dest_id, DeployType_Transport) >= 0 → 跳过该目标`
                    // （支援 :82-85、运输 mil_transport.cpp:246-249），
                    // 因此同一个目标城不可能既"在被送兵"又"在被运出"。
                    troop.deployType = (int)TroopDeployType.Transport;
                    troop.deployTarget = target.Id;
                }

                troop.NeedPrepareMission();

                // 【立即出城】不能停在城头等下一回合（对齐 s11_sys_person_order_military.cpp:331-353
                // 的 unit_set_order → run_order）。失败则本次出兵作废，不扣行动力。
                if (!CityTroopFactory.DriveOutOfCity(troop, scenario))
                {
                    Sango.Log.Warning($"{city.BelongForce?.Name}在{city.Name}组建的支援部队无法出城（城头无可停留格或寻路失败），本次支援取消");
                    CityTroopFactory.RevokeEmit(city, troop);
                    break;
                }

                // 登记到快照的在途索引：同回合后续运输命令据此互斥。
                // 必须放在出城成功之后 —— 出城失败时部队已被撤销，若提前登记会留下
                // "永远在途"的假标记，导致该目标城本回合再也不能接收运输 / 支援。
                AIWorldSnapshot.NoteTransportDeployed(target.Id);

                // 并兵型支援：从目标剩余容量里扣掉本支兵力，防止同一命令内多支累加超上限。
                if (capacityGuard)
                    targetRoom -= troop.troops;

                // 每支单独扣据点行动力（自扣型命令，告诉调度器不要再补扣一次）
                OutpostRuntime.actionPoint -= cost;
                if (troop.formationReceipt != null) troop.formationReceipt.ap = cost;
                OutpostRuntime.MarkExecuted();
                createdCount++;

                if (AIConfig.Instance.logOutpostAI)
                {
                    // 两种支援口径分开打日志：驻防队"不并兵、到期返程"，并兵队"抵达即入城"，
                    // 实测时一眼能分清这条日志属于哪种（见 AIConfig.supportCrossCorpsAsGarrison）。
                    string mode = asGarrison ? "驻防支援（不并兵，无战事满额后返程）" : "支援（抵达并兵）";
                    Sango.Log.Info($"*[据点AI]{city.Name} 派兵{mode} → {target.Name}（{troop.Leader?.Name}）");
                }

                // 该队成员从可下令池里摘掉，保证同一武将不被复用
                if (OutpostRuntime.idlePersonList.Count > 0)
                    troop.ForEachPerson(p => OutpostRuntime.idlePersonList.Remove(p));
            }

            if (createdCount > 1 && AIConfig.Instance.logOutpostAI)
                Sango.Log.Info($"*[据点AI]{city.Name} 本回合连续派兵支援 {createdCount} 支 → {target.Name}");

            return createdCount > 0;
        }

        /// <summary>
        /// 都市派人 + 送粮去"有资源但没人守"的港关。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_mil_support.cpp:214-277 support_for_collect。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否已执行</returns>
        static bool SupportForCollect(City city, Scenario scenario)
        {
            // 【委任钳制】"港关驻军"被禁止时，都市不再主动派人驻守港 / 关
            // （本项目自行新增的委任项，原版无此项；港关把资源运回都市仍由 SupportCollect 负责，不受此项影响）。
            if (city.BelongCorps != null
                && city.BelongCorps.GetAppointValue(Corps.AppointContentType.PortGateGarrison) == 1)
                return false;

            OutpostInfo info = OutpostRuntime.Get(city.Id);
            // 人数不足 —— :220-221
            if (info.personCount < info.minPersonCount)
                return false;
            // 兵不足 —— :222-225
            if (city.troops < 3000)
                return false;
            // 粮不足 —— :226-228
            int food = ForceAI.CalcExpectedFoodUse(3000, 20);
            if (OutpostRuntime.food < food)
                return false;

            // 有资源但没人守的港关 —— :229-233
            City target = FindCollectibleGate(city, false);
            if (target == null)
                return false;
            if (IsTransporting(target))
                return false;

            Troop troop = AIMakeTransportTroop(city, target, 3000, 0, food, null, scenario);
            if (troop == null)
            {
                Sango.Log.Warning($"*[运输AI]{city.Name} 派人驻守 {target.Name} 失败：运输队未能组建（原因见上一条日志）");
                return false;
            }

            int cost = JobType.GetJobCostAP((int)CityJobType.MakeTansport);
            OutpostRuntime.actionPoint -= cost;
            OutpostRuntime.food -= food;
            OutpostRuntime.MarkExecuted();
            if (AIConfig.Instance.logOutpostAI)
                Sango.Log.Info($"*[据点AI]{city.Name} 派人驻守港关 → {target.Name}");
            return true;
        }

        /// <summary>
        /// 港关把富余资源运回最近都市。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_mil_support.cpp:279-372 support_collect。
        /// </summary>
        /// <param name="city">港关</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>恒为 true（原版如此）</returns>
        static bool SupportCollect(City city, Scenario scenario)
        {
            OutpostInfo info = OutpostRuntime.Get(city.Id);
            // 战斗中 / 前线的港关不往回运 —— :285-290
            if (info.state == OutpostState.Battle || info.state == OutpostState.Front)
                return false;

            // 【修正原版遗漏】18 回合冷却。
            //
            // 原版 support_collect 组建成功后确实会写冷却：
            //   s11_game_ai_kyoten_cmd_mil_support.cpp:351
            //       game_->ai_table_update_last_transport_turn(building_id);
            // 但它的取目标路径（:301 get_nearest_city_building → :305 get_deploy_id）**没有读**这条记录，
            // 只有同文件的 support_for_collect 会读（:638 ai_table_get_turns_since_last_transport(dest_id) < 18）。
            // 于是原版里港关可以每回合反复发车，只要"上一支已抵达进城"就失去抑制 ——
            // 表现为"港关往都市的运输频率异常高"。
            //
            // 本项目每个据点都有持久化的 lastTransportTurn（与 support_for_collect 同一份记录），
            // 补上这一读即可让"港关自发"与"都市派人回收"共享同一段冷却，语义自洽。
            int turnsSinceTransport = GetTurnsSinceLastTransport(city);
            if (turnsSinceTransport < 18)
                return true;

            // 留守兵 / 粮 —— :292-299
            int keepTroops = city.troops > 3000 ? 3000 : System.Math.Max(city.troops - 300, 0);
            int keepFood = ForceAI.CalcExpectedFoodUse(keepTroops, 10);
            if (keepFood > city.food)
            {
                keepTroops = 0;
                keepFood = 0;
            }

            City target = GetNearestCityBuilding(city, neighborsOnly: true);
            if (target == null)
                return false;
            if (IsTransporting(target))
                return true;

            // 可运走的量 —— :319-321
            int troops = city.troops - keepTroops;
            int food = city.food - keepFood;
            int gold = System.Math.Max(city.gold - info.goldExpenses, 0);
            if (troops <= 0 || food <= 0)
                return true;

            // 港关回收：兵装全带走 —— :336-340（原版把每种兵装都塞进运输队）
            ItemStore cargo = city.itemStore != null ? city.itemStore.Copy() : null;
            if (cargo != null && cargo.TotalNumber <= 0)
                cargo = null;

            Troop troop = AIMakeTransportTroop(city, target, troops, gold, food, cargo, scenario);
            if (troop == null)
            {
                Sango.Log.Warning($"*[运输AI]{city.Name} 回收资源回 {target.Name} 失败：运输队未能组建（原因见上一条日志）");
                return true;
            }

            int cost = JobType.GetJobCostAP((int)CityJobType.MakeTansport);
            OutpostRuntime.actionPoint -= cost;
            OutpostRuntime.gold -= gold;
            OutpostRuntime.food -= food;
            SetLastTransportTurn(city, scenario);
            OutpostRuntime.MarkExecuted();
            // 【玩家可见】委任军团的港关被 AI 搬兵时，玩家必须看得见去向，
            // 否则就是"我留的守备兵莫名其妙消失了"。原版对玩家第 1 军团整体豁免
            // 据点支援（s11_game_ai_kyoten_cmd_mil_support.cpp:13-15），本项目由
            // Corps.Run 的 IsPlayerControl 拦截等效；这里只对"玩家势力的委任军团"发声。
            bool playerOwned = city.BelongForce != null && city.BelongForce.IsPlayer;
            if (AIConfig.Instance.logOutpostAI || playerOwned)
                Sango.Log.Info($"*[据点AI]{city.Name} 回收资源 → {target.Name} 兵{troops} 粮{food} 金{gold}");
            return true;
        }

        /// <summary>
        /// 把物资送给"缺资源"或"缺将"的据点。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_mil_support.cpp:374-556 support_resource。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否已执行</returns>
        static bool SupportResource(City city, Scenario scenario)
        {
            // 【委任钳制 · 增援】禁止增援（Reinforce == 1）或和平期时不向前线送支援物资（与 Attack 独立）。
            if (CityAI.IsReinforceForbidden(city) || (scenario != null && scenario.IsPeacePeriod))
                return false;

            // 都市的内政设施未达最低配置 → 不对外支援 —— :383-387
            if (city.IsCity() && !CityFacilityRequirement.MeetsMinGovFacilityCount(city))
                return false;

            OutpostInfo info = OutpostRuntime.Get(city.Id);

            // 可送达的据点 —— :389-392
            List<City> destList = GetTransportDestBuildingList(city, support: true);
            if (destList.Count == 0)
                return false;

            // 筛"缺资源"优先，其次"缺将的港关" —— :394-427
            bool resourceShortage = false;
            List<City> targetList = new List<City>();
            bool isPlayer = city.BelongForce != null && city.BelongForce.IsPlayer;

            for (int i = 0; i < destList.Count; i++)
            {
                City dest = destList[i];
                if (dest == null || !dest.IsAlive)
                    continue;
                if (isPlayer && dest.BelongCorps != city.BelongCorps)
                    continue;
                if (IsTransporting(dest))
                    continue;

                OutpostInfo destInfo = OutpostRuntime.Get(dest.Id);
                if (destInfo.shortage)
                {
                    if (!resourceShortage)
                        targetList.Clear();
                    resourceShortage = true;
                    targetList.Add(dest);
                    continue;
                }
                if (resourceShortage)
                    continue;
                // 只补港关的人 —— :419-423
                if (dest.IsCity())
                    continue;
                if (destInfo.personCount >= destInfo.minPersonCount)
                    continue;
                targetList.Add(dest);
            }
            if (targetList.Count == 0)
                return false;

            // 目标选择：都市优先 —— :429-440
            City target = null;
            for (int i = 0; i < targetList.Count; i++)
            {
                City dest = targetList[i];
                if (dest == null || !dest.IsAlive)
                    continue;
                if (target == null || (dest.IsCity() && !target.IsCity()))
                    target = dest;
            }
            if (target == null)
                return false;

            int maxUnitCount;
            if (resourceShortage)
            {
                // 缺资源：本据点人数必须已达标 —— :446-449
                if (info.personCount < info.minPersonCount)
                    return false;
                maxUnitCount = 1;
            }
            else
            {
                maxUnitCount = info.personCount - info.minPersonCount;
                int cost = JobType.GetJobCostAP((int)CityJobType.MakeTansport);
                if (cost > 0)
                    maxUnitCount = System.Math.Min(maxUnitCount, OutpostRuntime.actionPoint / cost);
                maxUnitCount = System.Math.Min(maxUnitCount, OutpostRuntime.idlePersonList.Count);
                if (maxUnitCount <= 0)
                    return false;
            }

            // 留守兵 / 粮 —— :458-471
            int turnCount = info.state == OutpostState.Front ? 20 : 10;
            if (resourceShortage)
                turnCount /= 2;
            int keepTroops = info.minPersonCount * 7500;
            int keepFood = ForceAI.CalcExpectedFoodUse(keepTroops, turnCount);
            if (city.troops <= keepTroops)
                return false;
            if (OutpostRuntime.food < keepFood)
                return false;
            if (OutpostRuntime.gold < maxUnitCount * 400)
                return false;

            // 可运量 —— :487-504
            int maxFood = target.FoodLimit - target.food;
            int sendTroops = System.Math.Min(city.troops - keepTroops, 7500);
            if (sendTroops <= 0)
                return false;
            int sendFood = System.Math.Min(ForceAI.CalcExpectedFoodUse(sendTroops, turnCount) + 0, maxFood);
            sendFood = System.Math.Min(sendFood, OutpostRuntime.food - keepFood);
            if (sendFood <= 0)
                return false;
            int sendGold = System.Math.Min(System.Math.Min(OutpostRuntime.gold, 400), target.GoldLimit - target.gold);
            if (sendGold < 400 && sendGold < 0)
                return false;

            // 攻城器械 / 船只：有就带 1 件过去 —— :519-527
            // （原版在 equipment[1] 位置塞一件船或器械，目标据点有船坞/工坊时才有意义）
            ItemStore cargo = null;
            if (city.itemStore != null)
            {
                int[] specialKinds =
                {
                    (int)ItemStoreKindType.Boat,
                    (int)ItemStoreKindType.Helepolis,
                    (int)ItemStoreKindType.Catapult,
                };
                for (int i = 0; i < specialKinds.Length; i++)
                {
                    if (city.itemStore.GetNumber(specialKinds[i]) <= 0)
                        continue;
                    cargo = new ItemStore();
                    cargo.Add(specialKinds[i], 1);
                    break;
                }
            }

            Troop troop = AIMakeTransportTroop(city, target, sendTroops, sendGold, sendFood, cargo, scenario);
            if (troop == null)
            {
                Sango.Log.Warning($"*[运输AI]{city.Name} 支援物资去 {target.Name} 失败：运输队未能组建（原因见上一条日志）");
                return false;
            }

            int apCost = JobType.GetJobCostAP((int)CityJobType.MakeTansport);
            OutpostRuntime.actionPoint -= apCost;
            OutpostRuntime.food -= sendFood;
            OutpostRuntime.gold -= sendGold;
            // 目标不再缺资源 —— :546
            OutpostRuntime.Get(target.Id).shortage = false;
            OutpostRuntime.MarkExecuted();

            if (AIConfig.Instance.logOutpostAI)
                Sango.Log.Info($"*[据点AI]{city.Name} 支援物资 → {target.Name} 兵{sendTroops} 粮{sendFood} 金{sendGold}");
            return true;
        }

        /// <summary>
        /// 距离 1 跳以内、处于交战状态的己方据点。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_mil_transport.cpp:388-415 get_transport_dest_battle_building_list。
        /// </summary>
        /// <param name="src">出发据点</param>
        /// <returns>交战中的邻接据点</returns>
        static List<City> GetTransportDestBattleBuildingList(City src)
        {
            List<City> result = new List<City>();
            if (src == null)
                return result;

            OutpostInfo srcInfo = OutpostRuntime.Get(src.Id);
            if (srcInfo.state == OutpostState.Battle)
                return result;

            List<City> reachable = GetReachableOutpost(src, 1);
            bool isPlayer = src.BelongForce != null && src.BelongForce.IsPlayer;
            for (int i = 0; i < reachable.Count; i++)
            {
                City dest = reachable[i];
                if (dest == null || !dest.IsAlive)
                    continue;
                OutpostInfo destInfo = OutpostRuntime.Get(dest.Id);
                if (destInfo.state != OutpostState.Battle)
                    continue;
                if (isPlayer && dest.BelongCorps != src.BelongCorps)
                    continue;
                result.Add(dest);
            }
            return result;
        }

        // ==================================================================================
        //  SearchMax / EmployMax —— 人才不足时的强制尝试
        // ==================================================================================

        /// <summary>
        /// 探索（保底版）：只在本据点人数低于阈值时执行。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_personnel.cpp:425-432。
        /// 原版阈值写死为 <c>玩家 ? 3 : 3 + 难度 * 2</c>；本项目把它提到剧本参数，
        /// 并额外叠加"未发现武将"加成，默认值等于原版公式。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>恒为 true</returns>
        public static bool AISearchMax(City city, Scenario scenario)
        {
            OutpostInfo info = OutpostRuntime.Get(city.Id);
            if (info.personCount < GetSearchTriggerCount(city, scenario))
                return AISearching(city, scenario);
            // 人已够多 → 什么都没做，返回 false，外层 IgnoreResult 才不会补扣 20 点行动力
            return false;
        }

        /// <summary>
        /// AI 探索的触发人数阈值。
        ///
        /// 口径：<c>3(玩家) 或 3 + 难度×2(AI) + min(未发现武将数 × 1, 3)</c>
        /// <list type="bullet">
        /// <item>前两项是原版写死的特殊分子（s11_game_ai_kyoten_cmd_personnel.cpp:425-432），
        ///       不做成剧本参数 —— 它只是"够不够人"的开关，不是平衡杠杆；</item>
        /// <item>第三项是本项目新增的"未发现武将驱动"：城里还藏着人时，即使据点人数已够，
        ///       也放宽阈值继续搜 —— 否则"人多但没人发现"的城会永远不搜，未发现武将永久沉底。
        ///       每人 +1、封顶 +3，防止大城把行动力全砸在搜索上。</item>
        /// </list>
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>据点人数低于该值才执行探索</returns>
        public static int GetSearchTriggerCount(City city, Scenario scenario)
        {
            // 原版硬编码：基数 3、每级难度 +2（玩家势力不叠加难度）
            const int TriggerBase = 3;
            const int TriggerPerDifficulty = 2;
            // 本项目新增：每名未发现武将 +1，封顶 +3
            const int InvisibleBonusPerPerson = 1;
            const int InvisibleBonusMax = 3;

            int n = TriggerBase;
            // 玩家势力不吃难度加成 —— 原版 `is_player ? 3 : ...` 的语义
            bool isPlayer = city != null && city.BelongForce != null && city.BelongForce.IsPlayer;
            if (!isPlayer)
            {
                int difficulty = scenario != null && scenario.Variables != null
                    ? scenario.Variables.difficulty : 0;
                if (difficulty < 0)
                    difficulty = 0;
                n = TriggerBase + difficulty * TriggerPerDifficulty;
            }

            // ---------- 未发现武将加成 ----------
            // 含所属港关，与登用命令的 CountWildPersons / 排序用的 invisibleCount 同口径
            int invisible = city != null ? city.CountInvisiblePersons() : 0;
            if (invisible > 0)
            {
                int bonus = invisible * InvisibleBonusPerPerson;
                if (bonus > InvisibleBonusMax)
                    bonus = InvisibleBonusMax;
                n += bonus;
            }

            return n;
        }

        /// <summary>
        /// 登用（保底版）：只在本据点人数低于阈值时执行。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_personnel.cpp:529-536。
        /// 原版阈值写死为 <c>玩家 ? 3 : 3 + 难度 * 2</c>，本项目同样用常量，不做剧本参数。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否真的派人去登用（false = 人够多 / 没派成，外层不扣行动力）</returns>
        public static bool AIEmployMax(City city, Scenario scenario)
        {
            OutpostInfo info = OutpostRuntime.Get(city.Id);
            if (info.personCount < GetEmployTriggerCount(city, scenario))
                return AIRecruitPerson(city, scenario);
            // 人够多 → 什么也没做，返回 false 让外层不补扣据点行动力
            return false;
        }

        /// <summary>
        /// 保底登用（<see cref="AIEmployMax"/>）的触发人数阈值 —— **只有这条命令读它**。
        ///
        /// 口径与原版一致：玩家势力 = 3；AI 势力 = <c>3 + 难度 × 2</c>（3..7）。
        /// 据点武将数 &lt; 返回值才补人。这两个数字是原版写死的特殊分子，不做成剧本参数。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>据点人数低于该值才执行保底登用</returns>
        public static int GetEmployTriggerCount(City city, Scenario scenario)
        {
            // 原版硬编码：基数 3、每级难度 +2
            const int TriggerBase = 3;
            const int TriggerPerDifficulty = 2;

            // 玩家势力不吃难度加成 —— 原版 `is_player ? 3 : ...` 的语义
            if (city != null && city.BelongForce != null && city.BelongForce.IsPlayer)
                return TriggerBase;

            int difficulty = scenario != null && scenario.Variables != null
                ? scenario.Variables.difficulty : 0;
            if (difficulty < 0)
                difficulty = 0;

            return TriggerBase + difficulty * TriggerPerDifficulty;
        }

        // ==================================================================================
        //  EmployEnemy —— 登用敌方武将
        // ==================================================================================

        /// <summary>
        /// 登用敌方武将。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_personnel.cpp:538-704。
        /// 判定链：
        ///   ① 无可用武将 / 行动力不足 → 不做
        ///   ② 本据点人已很多（min + max(min,10) ≤ 人数）→ 不做
        ///   ③ 候选：在职武将（都督/太守/一般）、非俘虏、非异族、非本势力、非同盟、未在途
        ///   ④ 距离门槛：忠诚 &gt; 90 → 距离 ≤1；忠诚 ≤90 → 距离 ≤2；距离 3 只 25% 概率
        ///   ⑤ 按"目标价值分"取最高者，执行一次登用
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否真的派人去挖（false = 没做任何事，命令体内已自扣 AP 的路径不受影响）</returns>
        public static bool AIEmployEnemy(City city, Scenario scenario)
        {
            int cost = JobType.GetJobCostAP((int)CityJobType.RecruitPerson);
            Force force = city.BelongForce;
            if (force == null)
                return false;

            // 【委任钳制】"人才"被禁止时不挖敌方武将 —— 对齐 Open311 kyoten_employ_enemy 的
            // `if (force_->is_player() and ai_table_not_player_district_settings(building, DistrictSetting_Personnel)) return true;`
            // （s11_game_ai_kyoten_cmd_personnel.cpp:550-552）。
            // 与 AIRecruitPerson 中的同一判断成对，覆盖 Employ / EmployMax / EmployEnemy / EmployEnemyMax 四个入口。
            if (city.BelongCorps != null
                && city.BelongCorps.GetAppointValue(Corps.AppointContentType.Person) == 1)
                return false;

            // 以下每一条早退都表示"什么都没做"，一律返回 false：
            // 外层 IgnoreResult 只在 true 时标记 delegatedExecuted，调度器才补扣据点行动力，
            // 恒返回 true 会让"没人可挖 / AP 不够"也照扣一次登用成本。
            // 无可用武将 —— :543-545
            if (OutpostRuntime.idlePersonList.Count == 0)
                return false;
            // 行动力不足 —— :546-549
            if (OutpostRuntime.actionPoint < cost)
                return false;

            OutpostInfo info = OutpostRuntime.Get(city.Id);
            int minPerson = info.minPersonCount;
            // 人已够多 —— :553-556（上限基数 10 是原版硬编码，不做剧本参数）
            const int PersonLimitBase = 10;
            if (minPerson + System.Math.Max(minPerson, PersonLimitBase) <= info.personCount)
                return false;

            City areaCity = city.BelongCity ?? city;
            int difficulty = scenario != null ? scenario.Variables.difficulty : 0;

            // 收集候选 —— :562-604
            List<Person> candidates = new List<Person>();
            for (int i = 0; i < scenario.personSet.Count; i++)
            {
                Person person = scenario.personSet[i];
                if (person == null || !person.IsAlive)
                    continue;
                // 只要在职武将（都督 / 太守 / 一般）—— :567-568
                if (person.state != (int)PersonStateType.Commander
                    && person.state != (int)PersonStateType.Leader
                    && person.state != (int)PersonStateType.Normal)
                    continue;
                // 在途 —— :569-571
                if (!person.IsFree)
                    continue;
                // 异族 —— :572-575
                if (person.barbarianTribe > 0)
                    continue;
                Force targetForce = person.BelongForce;
                if (targetForce == null)
                    continue;
                // 本势力 —— :576-578
                if (targetForce == force)
                    continue;
                // 同盟 —— :579-581
                if (force.IsAlliance(targetForce))
                    continue;
                // 半年内被本势力禁止仕官（登庸失败后的冷却），避免 AI 反复空跑
                if (person.IsBannedFrom(force))
                    continue;

                City targetCity = person.CurrentCity ?? person.BelongCity;
                if (targetCity == null)
                    continue;
                int distance = GetCityDistance(areaCity, targetCity);

                if (person.loyalty > 90)
                {
                    // 忠诚高：只挖 1 格内 —— :587-593
                    if (distance <= 1)
                        candidates.Add(person);
                }
                else
                {
                    // 忠诚低：2 格内，3 格 25% —— :594-603
                    if (distance <= 2)
                        candidates.Add(person);
                    else if (distance == 3 && GameRandom.Chance(25))
                        candidates.Add(person);
                }
            }
            if (candidates.Count == 0)
                return false;

            // 打分选目标 —— :606-689
            // 原版这里靠 get_persuasion_chance 预估成功率，本项目该函数在
            // Person.JobRecruitPerson 内部（无公开预估接口），因此保留原版的
            // 距离 / 忠诚 / 难度门槛作为"值不值得试"的判据，成功率交给实际执行判定。
            int difficultyCoef = (5 + difficulty * 5) * 2;   // 10 .. 30（试探概率，非阈值，保持原版）
            // 忠诚上限：原版硬编码 92 + 难度×2（92..96），不做剧本参数
            const int LoyaltyBase = 92;
            const int LoyaltyPerDifficulty = 2;
            int minLoyalty = LoyaltyBase + difficulty * LoyaltyPerDifficulty;
            bool isPlayer = force.IsPlayer;

            Person bestActor = null;
            Person bestTarget = null;
            int bestScore = 0;

            for (int a = 0; a < OutpostRuntime.idlePersonList.Count; a++)
            {
                Person actor = OutpostRuntime.idlePersonList[a];
                if (actor == null || !actor.IsAlive || !actor.IsFree)
                    continue;

                for (int t = 0; t < candidates.Count; t++)
                {
                    Person target = candidates[t];
                    int score = GetEmployTargetScore(target);

                    if (isPlayer)
                    {
                        // 玩家势力：低概率试探（原版仍会先算 chance，这里直接按难度抽检）
                        if (!GameRandom.Chance(100 - 3 * difficultyCoef))
                            continue;
                    }
                    else
                    {
                        if (target.BelongForce != null && target.BelongForce.IsPlayer)
                        {
                            // 目标是玩家武将：忠诚过高不挖 —— :641-665
                            if (target.loyalty >= minLoyalty)
                                continue;
                            if (target.loyalty > minLoyalty - 2 && GameRandom.Chance(70))
                                continue;
                            if (!GameRandom.Chance(difficultyCoef + System.Math.Max(100 - target.loyalty, 0)))
                                continue;
                        }
                        else
                        {
                            // 普通敌将：忠诚越低越容易动摇 —— :667-679
                            int n = 100 - target.loyalty;
                            if (n <= 5) continue;
                            n = n * n / 25;                  // 0 .. 400
                            if (!GameRandom.Chance(System.Math.Min(n, 50)))
                                continue;
                        }
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestActor = actor;
                        bestTarget = target;
                    }
                }
            }

            if (bestTarget == null || bestActor == null)
                return false;

            // 执行登用并记账 —— :694-703
            // 先确认真的派出（目标是君主 / 无所在城时 JobRecruitPerson 会直接拦下），
            // 没派出就不扣 AP、不占用人。
            city.JobRecruitPerson(bestActor, bestTarget, out bool dispatched);
            if (!dispatched)
                return false;
            OutpostRuntime.actionPoint -= cost;
            OutpostRuntime.idlePersonList.Remove(bestActor);
            OutpostRuntime.MarkExecuted();

            if (AIConfig.Instance.logOutpostAI)
                Sango.Log.Info($"*[据点AI]{city.Name} 登用敌将 {bestTarget.Name}（执行者 {bestActor.Name}）");
            return true;
        }

        /// <summary>
        /// 登用敌方（保底版）：本据点人数 &lt; 3 时执行。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_personnel.cpp:706-713。
        /// 注意这里的阈值固定为 3（不复用难度的 3+difficulty*2）。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>是否真的派人去挖（false = 人够多 / 没派成）</returns>
        public static bool AIEmployEnemyMax(City city, Scenario scenario)
        {
            OutpostInfo info = OutpostRuntime.Get(city.Id);
            // 原版写死 3，不做剧本参数
            const int Trigger = 3;
            if (info.personCount < Trigger)
                return AIEmployEnemy(city, scenario);
            // 人够多 → 没做事，返回 false 避免外层补扣行动力
            return false;
        }

        /// <summary>
        /// 登用目标的价值分。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_personnel.cpp:715-731 get_employ_target_score。
        /// <code>
        /// max = 0; sum = 0;
        /// for (i &lt;= Politics) { sum += base_stat(i); max = max(max, base_stat(i)); }
        /// return max &lt; 80 ? sum : max * 4;
        /// </code>
        /// </summary>
        /// <param name="target">目标武将</param>
        /// <returns>价值分</returns>
        public static int GetEmployTargetScore(Person target)
        {
            if (target == null)
                return 0;

            // 原版取 base_stat（不含经验成长）。本项目 PersonAttributeValue 同时保留
            // baseValue（基础值）与 value（含成长 / 年龄修正），这里取 baseValue 精确对齐。
            int[] stats =
            {
                target.command.baseValue,
                target.strength.baseValue,
                target.intelligence.baseValue,
                target.politics.baseValue,
            };
            int max = 0;
            int sum = 0;
            for (int i = 0; i < stats.Length; i++)
            {
                sum += stats[i];
                if (stats[i] > max)
                    max = stats[i];
            }
            return max < 80 ? sum : max * 4;
        }

        // ==================================================================================
        //  Destroy / Merge —— 设施拆除与升级
        // ==================================================================================

        /// <summary>
        /// 拆除无用设施。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd.cpp:847-973，配套
        /// <c>get_unnecessary_facility_list</c>（:975-1015）与 <c>get_destroyable_facility_list</c>（:1017-1032）。
        /// 分支照搬：
        ///   ① 交战中的据点：只剩无将时才拆（拆掉所有"未完工"的设施，避免资敌）
        ///   ② 平时：只有"内政地已建满"才拆，且只拆冗余同类设施
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>恒为 true</returns>
        public static bool AIDestroy(City city, Scenario scenario)
        {
            // 非都市不拆 —— :852-854
            if (city == null || !city.IsCity())
                return true;

            // 【军团设置 · 建筑控制】关闭时既不建也不拆。
            // 与 `CityAI.AIBuilding` 读的是同一个开关（`AppointContentType.Build == 1` 表示关闭），
            // 保证"玩家在军团设置里关掉建筑控制"后，AI 不会一边不建、一边偷偷把旧建筑拆掉。
            if (city.BelongCorps != null
                && city.BelongCorps.GetAppointValue(Corps.AppointContentType.Build) == 1)
                return true;

            int cost = JobType.GetJobCostAP((int)CityJobType.Build);
            int goldCost = JobType.GetJobCost((int)CityJobType.Build);
            // 行动力 / 金不足 —— :855-860
            if (OutpostRuntime.actionPoint < cost)
                return true;
            if (OutpostRuntime.gold < goldCost)
                return true;

            OutpostInfo info = OutpostRuntime.Get(city.Id);
            int destroyed = 0;

            if (info.state == OutpostState.Battle)
            {
                // 有将 → 先打仗，不拆 —— :866-870
                if (OutpostRuntime.idlePersonList.Count > 0)
                    return true;

                // 【兵临城下时禁止拆除】对齐原版 Battle 分支里的 `can_destroy_command(building)` 过滤
                // （s11_game_ai_kyoten_cmd.cpp:879），而该函数第一条就是
                // `if (building_has_enemy(self)) return false;`（s11_sys_person_order_building.cpp:13-22）。
                // <para>
                // 【为什么必须加】不加会形成死循环：
                //   `AIBuildIntriore` 建了一座内政设施（未完工，LeftCounter 还没走完）
                //   → 下回合据点处于 Battle 且无空闲武将
                //   → 本分支把"全部未完工设施"拆掉
                //   → 再下回合武将空闲，又建同一座
                //   → 建 → 拆 → 建 …… 反复烧钱。
                // 原版之所以不出这个循环，正是因为兵临城下时 `can_destroy_command` 直接拒绝。
                // </para>
                if (city.HasEnemyNearby())
                    return true;

                // 拆掉全部未完工设施 —— :871-889
                List<Building> pending = new List<Building>();
                for (int i = 0; i < city.allBuildings.Count; i++)
                {
                    Building building = city.allBuildings[i];
                    if (building == null || !building.IsAlive)
                        continue;
                    if (building.isComplate)
                        continue;
                    pending.Add(building);
                }
                for (int i = 0; i < pending.Count; i++)
                {
                    Building building = pending[i];
                    if (building == null || !building.IsAlive)
                        continue;
                    // 非攻击性销毁（未完工拆除）走 OnFall，对齐原版的"建造中的设施不留给敌方"
                    building.OnFall(null);
                    destroyed++;
                    OutpostRuntime.actionPoint -= cost;
                    OutpostRuntime.gold -= goldCost;
                    if (OutpostRuntime.actionPoint < cost)
                        break;
                }
            }
            else
            {
                // 【还有发展余地 → 不拆】
                // 原版判据是"设施数量 >= 内政地数量"（:891-892），之所以只看数量，
                // 是因为**吸收合并会让数量下降**（3 座低级合成 1 座高级），
                // 合并后数量回落 → 又出现空位 → 可以继续发展，循环不会卡死。
                // <para>
                // 本项目没有吸收合并，建筑只能单座升级、数量永不下降。
                // 若照搬数量判据，"数量建满"就会被当成彻底饱和，AI 随即开始拆现有设施腾位 ——
                // 而实际上每块地都还能从 Lv1 升到 Lv3，远未到顶。
                // 因此改用 `IsInteriorFullyDeveloped`：**数量与总等级双双到顶**才算饱和
                // （总等级上限 = 内政地数量 × 3）。
                // </para>
                if (!city.IsInteriorFullyDeveloped())
                    return true;

                // 找冗余设施 —— :894-962
                // 原版顺序：先找"周边市场不足的铸币厂"，再找"周边农田不足的谷仓"，
                // 两者都为空且内政未达最低配置时，才按一张固定优先级表拆低价值设施腾位置。
                Building target = FindUnnecessaryBuilding(city);
                if (target == null && !CityFacilityRequirement.MeetsMinGovFacilityCount(city))
                    target = FindDestroyableByPriority(city);
                if (target == null)
                    return true;
                target.OnFall(null);
                destroyed = 1;
                OutpostRuntime.actionPoint -= cost;
                OutpostRuntime.gold -= goldCost;
            }

            if (destroyed > 0)
            {
                OutpostRuntime.MarkExecuted();
                if (AIConfig.Instance.logOutpostAI)
                    Sango.Log.Info($"*[据点AI]{city.Name} 拆除设施 {destroyed} 处");
            }
            return true;
        }

        /// <summary>
        /// 内政未达最低配置时，按原版优先级表找一处"可牺牲"的设施拆掉，为必需设施腾地。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd.cpp:901-960。
        /// 原版的顺序（Lv1/Lv2/Lv3 分开列 = 同种内先拆低级的）：
        /// <code>
        /// 黑市 → 炼兵所 → 计略府 → 外交府 → 人材府 → 军事府 → 符节台 → 鱼市 → 大市场 →
        /// 军屯农 → 造币厂 → 谷仓
        /// → 造船厂（特产≠水军）
        /// → 厩舍（特产≠马）
        /// → 农场系 / 市场系（数量多的那一类先拆）
        /// → 锻冶厂 → 兵舍
        /// </code>
        /// 本项目 Lv2/Lv3 与 Lv1 共用 kind，所以"同种内先拆低级"通过同 kind 内取 level 最小实现。
        /// </summary>
        /// <param name="city">城池</param>
        /// <returns>可拆设施；没有返回 null</returns>
        static Building FindDestroyableByPriority(City city)
        {
            if (city == null || city.interiorCellList == null)
                return null;

            List<int> kinds = new List<int>(24);
            kinds.Add((int)InteriorFacilityKind.BlackMarket);
            kinds.Add((int)InteriorFacilityKind.TrainingSchool);
            kinds.Add((int)InteriorFacilityKind.StrategemOffice);
            kinds.Add((int)InteriorFacilityKind.DiplomaticOffice);
            kinds.Add((int)InteriorFacilityKind.PersonnelOffice);
            kinds.Add((int)InteriorFacilityKind.MilitaryOffice);
            kinds.Add((int)InteriorFacilityKind.TallyOffice);
            kinds.Add((int)InteriorFacilityKind.FishMarket);
            kinds.Add((int)InteriorFacilityKind.CentralMarket);
            kinds.Add((int)InteriorFacilityKind.MilitaryFarm);
            kinds.Add((int)InteriorFacilityKind.Mint);
            kinds.Add((int)InteriorFacilityKind.Garner);

            // 造船厂：水军特产不拆 —— :923-924
            if (city.specialty != 5)
                kinds.Add((int)InteriorFacilityKind.Shipyard);
            // 厩舍：马特产不拆 —— :925-930
            if (city.specialty != 3)
                kinds.Add((int)InteriorFacilityKind.Stable);

            // 农场 / 市场：数量多的那一类先拆 —— :931-948
            int[] count = new int[CityFacilityRequirement.KindArraySize];
            CityFacilityRequirement.CountGovFacility(city, count);
            if (count[(int)InteriorFacilityKind.Farm] > count[(int)InteriorFacilityKind.Market])
            {
                kinds.Add((int)InteriorFacilityKind.Farm);
                kinds.Add((int)InteriorFacilityKind.Market);
            }
            else
            {
                kinds.Add((int)InteriorFacilityKind.Market);
                kinds.Add((int)InteriorFacilityKind.Farm);
            }

            kinds.Add((int)InteriorFacilityKind.Smith);
            kinds.Add((int)InteriorFacilityKind.Barracks);

            for (int i = 0; i < kinds.Count; i++)
            {
                Building building = FindLowestLevelBuilding(city, kinds[i]);
                if (building != null)
                    return building;
            }
            return null;
        }

        /// <summary>
        /// 找本城指定种类中等级最低的一处可拆设施。
        /// 对应原版"同种 Lv1 → Lv2 → Lv3"的拆除顺序（本项目靠 level 排序实现）。
        /// </summary>
        /// <param name="city">城池</param>
        /// <param name="kind">设施种类</param>
        /// <returns>设施；没有返回 null</returns>
        static Building FindLowestLevelBuilding(City city, int kind)
        {
            Building pick = null;
            int pickLevel = int.MaxValue;
            for (int i = 0; i < city.interiorCellList.Count; i++)
            {
                Cell cell = city.interiorCellList[i];
                if (cell == null || cell.building == null)
                    continue;
                Building building = cell.building as Building;
                if (building == null || !building.IsAlive || building.BuildingType == null)
                    continue;
                if (building.BuildingType.kind != kind)
                    continue;
                // 建造中 / 升级中的不拆（原版 can_destroy_command 同样排除）
                if (!building.isComplate || building.isUpgrading)
                    continue;
                if (building.BuildingType.level < pickLevel)
                {
                    pickLevel = building.BuildingType.level;
                    pick = building;
                }
            }
            return pick;
        }

        /// <summary>
        /// 找一处"冗余"的内政设施。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd.cpp:975-1032。
        /// 原版先看"铸币厂周围市场是否够 3 座"、再看"农场仓库周围农田是否够 3 座"，
        /// 不够就判为冗余；都不满足时按一张内政设施优先级表找可拆的。
        /// <para>
        /// 【实现方式】只对**铸币厂**与**谷仓**做冗余判定，且看的是"配套设施"而非同类（见 <see cref="CountNeighborFacility"/>）：
        ///   · 铸币厂周边市场 ≥3 座 → 不冗余
        ///   · 谷仓周边农田 ≥3 座 → 不冗余
        /// 其余内政设施一律不参与（原版 `get_unnecessary_facility_list` 只接受这两个 FacilityId）。
        /// 原版另有一张"内政设施优先级表"用于挑选具体拆哪一座，
        /// 本项目改为"取等级最低、Id 最小"的一座 —— 差异仅在选择顺序。
        /// </para>
        /// </summary>
        /// <param name="city">据点</param>
        /// <returns>可拆设施；没有返回 null</returns>
        static Building FindUnnecessaryBuilding(City city)
        {
            if (city.allBuildings == null || city.allBuildings.Count == 0)
                return null;

            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.Map == null)
                return null;

            Building pick = null;
            int pickLevel = int.MaxValue;

            for (int i = 0; i < city.allBuildings.Count; i++)
            {
                Building building = city.allBuildings[i];
                if (building == null || !building.IsAlive || building.BuildingType == null)
                    continue;
                if (!building.BuildingType.IsIntrior)
                    continue;
                // 建造中的不拆（由 Battle 分支处理）
                if (!building.isComplate)
                    continue;
                // 【升级中的也不拆】
                // `JobUpgradeBuilding` 只置 `isUpgrading = true`，`isComplate` 保持 true，
                // 因此升级中的建筑会通过上面那条检查、被当成"正常完工"的建筑选中拆除 ——
                // 表现就是"AI 刚升级完某座建筑，紧接着又把它拆了"。
                // `FindLowestLevelBuilding` 早已排除 `isUpgrading`（:2282），这里补齐。
                if (building.isUpgrading)
                    continue;

                int kind = building.BuildingType.kind;
                int level = building.BuildingType.level;

                // 【只判铸币厂与谷仓，且看的是"配套设施"而不是"同类"】
                // 原版 get_unnecessary_facility_list(city, FacilityId_Mint / FacilityId_Garner)：
                //   · 铸币厂：周边 2 格内**市场**不足 3 座 → 冗余（没有市场加持就是废建筑）
                //   · 谷仓  ：周边 2 格内**农田**不足 3 座 → 冗余
                // 农场 / 市场 / 兵营 / 铁匠铺 / 马厩 / 工坊等**不参与**这个判定。
                // <para>
                // 【修正】原实现把"周边同类不足即冗余"套到了**所有**内政设施上，
                // 导致一座孤立的农场（周边没有别的农场）被判为冗余并拆掉 ——
                // 这正是"城里建筑凭空少一座"的主因。
                // </para>
                int needKind;
                if (kind == (int)BuildingKindType.Mint)
                    needKind = (int)BuildingKindType.Market;
                else if (kind == (int)BuildingKindType.Barn)
                    needKind = (int)BuildingKindType.Farm;
                else
                    continue;

                // 周边 2 格内的配套设施数量（含高低级）
                int supportNear = CountNeighborFacility(scenario, building, needKind, -1);
                if (supportNear >= 3)
                    continue;

                // 取等级最低、Id 最小的一处
                if (level < pickLevel || (level == pickLevel && pick != null && building.Id < pick.Id) || pick == null)
                {
                    pick = building;
                    pickLevel = level;
                }
            }
            return pick;
        }

        /// <summary>
        /// 统计某建筑周边 2 格内、指定 kind（及可选 level）的设施数量。
        ///
        /// 对齐出处：Open311 的 ai_table_get_neighbor_facility_count（s11_game_ai_kyoten_cmd.cpp:988 等调用）。
        /// 原版按地图邻接格统计，这里用 Map.GetSpiral 取 2 格范围。
        /// </summary>
        /// <param name="scenario">场景对象</param>
        /// <param name="self">自身建筑（不计入）</param>
        /// <param name="kind">建筑种类</param>
        /// <param name="level">等级；-1 表示不限等级</param>
        /// <returns>数量</returns>
        static int CountNeighborFacility(Scenario scenario, Building self, int kind, int level)
        {
            if (self.CenterCell == null)
                return 0;

            tempNeighborCells.Clear();
            scenario.Map.GetSpiral(self.CenterCell.x, self.CenterCell.y, 2, tempNeighborCells);

            int count = 0;
            for (int i = 0; i < tempNeighborCells.Count; i++)
            {
                Cell cell = tempNeighborCells[i];
                if (cell == null || cell.building == null || cell.building == self)
                    continue;
                Building other = cell.building as Building;
                if (other == null || !other.IsAlive || other.BuildingType == null)
                    continue;
                if (other.BuildingType.kind != kind)
                    continue;
                if (level >= 0 && other.BuildingType.level != level)
                    continue;
                count++;
            }
            return count;
        }

        /// <summary>邻接统计用的临时格列表（复用避免每次分配）。</summary>
        static readonly List<Cell> tempNeighborCells = new List<Cell>(64);

        /// <summary>
        /// 设施升级 —— `AIOrderId.Merge` 在本项目的实现。
        ///
        /// 【为什么不再叫"合并"】
        /// 原版 `PersonOrderId_Merge`（s11_game_ai_kyoten_cmd_dev_merge.cpp:5-65）是**区域合并**：
        /// 把区域内 3 座同类低级设施合成为 1 座高级设施（`can_be_merge_dest` +
        /// `get_merge_dest_score` 挑目标，再销毁另外几座）。
        /// 本项目的建筑体系是**单建筑升级**（`Building.isUpgrading` + `BuildingType.nextId`），
        /// 没有"多座合成一座"这一步，因此这里**直接走建筑升级**，
        /// 效果上等同"把低级设施提升为高级"，只是不消耗另外几座。
        /// <para>
        /// 已移除的两项原版合并遗留：
        /// · **500 金门槛**（原版 <c>:19-21</c> 的合并费）—— 与升级费无关，留着会凭空多一道限制；
        /// · **`OutpostRuntime.idlePersonList` 空判** —— 升级本身按 `city.freePersons` 选人，
        ///   两套口径不一致会误拦（例如此时列表被前面的命令掏空、但城里仍有人）。
        /// </para>
        /// <para>
        /// 【返回值】透传升级结果。调度器靠它判断"是否真的做了事"来决定扣不扣行动力
        /// （见 `OutpostCommand` 的 `delegatedExecuted`），恒返回 true 会导致
        /// "没升级也扣 AP"。
        /// </para>
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>本次是否成功升级了一座建筑</returns>
        public static bool AIMerge(City city, Scenario scenario)
        {
            if (city == null || !city.IsCity())
                return true;

            // 【不受「建筑控制」约束】该开关只管"删除内政设施"与"建造军事建筑"，
            // 升级既有设施属于正常发展，关闭建筑控制时仍然允许。
            return AIBuildingLevelUp(city, scenario);
        }

        // ==================================================================================
        //  Strategy —— 计略（离间 / 协助 / 流言 三选一）
        // ==================================================================================

        /// <summary>
        /// 据点级计略命令。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_strategy.cpp:5-25。
        /// 流程：先按"君主智力 + 野心 - 义理"算一个总概率闸门，过了之后
        /// 在三种计略里随机挑一种执行。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>恒为 true</returns>
        public static bool AIStrategy(City city, Scenario scenario)
        {
            if (city == null || city.BelongForce == null)
                return true;

            // 总概率闸门 —— :7-17
            int chance = 5;
            Person kunshu = city.BelongForce.mGovernor;
            if (kunshu != null)
            {
                int intelligence = kunshu.Intelligence / 3 + 5;     // 5 .. 38
                int giri = kunshu.mArgumentation != null ? kunshu.mArgumentation.kind : 3;
                int n = kunshu.ambition - giri;                     // 近似原版的 -5 .. 5
                chance = intelligence + n * 5;
                chance = System.Math.Max(chance, 0);
            }
            if (!GameRandom.Chance(chance))
                return true;

            // 三选一 —— :18-21（原版按命令编号顺序随机：离间 / 协助 / 流言）
            int pick = GameRandom.Range(0, 3);
            if (pick == 0)
                return AIDisrupt(city, scenario);
            if (pick == 1)
                return AICollaborate(city, scenario);
            return AIRumor(city, scenario);
        }

        /// <summary>
        /// 该据点是否属于"玩家第 1 军团（直辖军团）"。
        ///
        /// 对齐出处：Open311 `MilitaryObject::is_player_controlled()`
        /// （s11_scen_obj.cpp:167-175）：
        /// <code>
        /// if (not is_player()) return false;
        /// const District* district = scenario_->get_district(get_district_id());
        /// if (not utils::is_alive(district)) return false;
        /// return district->get_number() == 1;
        /// </code>
        /// 语义是"玩家势力 + 据点所属军团编号为 1"，与"当前正在执行的军团"
        /// （<c>Force.CurRunCorps</c>）无关 —— 后者在 Force.Run 循环里会变成正在跑的委任军团
        /// （Force.cs:1411-1420），拿它比较会得出相反结果。
        /// </summary>
        /// <param name="city">据点</param>
        /// <returns>玩家第 1 军团的据点为 true；非玩家势力 / 无归属 / 委任军团均为 false</returns>
        static bool IsPlayerControlled(City city)
        {
            if (city == null || city.BelongForce == null || !city.BelongForce.IsPlayer)
                return false;
            return city.BelongCorps != null && city.BelongCorps.IsCaptainCorps;
        }

        /// <summary>
        /// 离间：挑拨两个第三方势力的交情（本项目对应"二虎竞食"）。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_strategy.cpp:27-182。
        /// 门槛：每回合最多 2 次 / 75% 概率 / 据点金 ≥1000 / 有将 / 行动力与金足够 /
        ///       施计者智力决定成功率 <c>clamp((智力-20)*3, 0, 100)</c>。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>恒为 true</returns>
        static bool AIDisrupt(City city, Scenario scenario)
        {
            Force force = city.BelongForce;

            // 次数限制 —— :31-33
            if (OutpostRuntime.disruptCount >= 2)
                return true;
            // 75% 才尝试 —— :34-36
            if (!GameRandom.Chance(75))
                return true;
            // 据点金不足 —— :37-39
            if (city.gold < 1000)
                return true;
            // 玩家第 1 军团（直辖）以外的玩家据点不自动施计 —— :40-42
            // 原版：`if (force_->is_player() and not building->is_player_controlled()) return true;`
            // 判定见 IsPlayerControlled（s11_scen_obj.cpp:167-175）。
            if (city.BelongForce != null && city.BelongForce.IsPlayer && !IsPlayerControlled(city))
                return true;
            // 无可用武将 —— :43-45
            if (OutpostRuntime.idlePersonList.Count == 0)
                return true;

            int goldCost = JobType.GetJobCost((int)CityJobType.TwoTigers);
            int apCost = JobType.GetJobCostAP((int)CityJobType.TwoTigers);
            // 金不足 —— :46-48
            if (OutpostRuntime.gold < goldCost)
                return true;
            // 行动力不足 —— :49-52
            if (OutpostRuntime.actionPoint < apCost)
                return true;

            // 施计者：智力最高 —— :54-58
            Person actor = PickSmartest();
            if (actor == null)
                return true;
            // 施计者智力决定是否动手 —— :59-62
            int chance = System.Math.Clamp((actor.Intelligence - 20) * 3, 0, 100);
            if (!GameRandom.Chance(chance))
                return true;

            // 与我方有领土争端的势力 —— :66-78
            List<Force> disputes = GetTerritorialDisputesForces(force, scenario);
            if (disputes.Count == 0)
                return true;

            // 排除已敌对者（敌对就该直接打，不用离间）—— :70-78
            List<Force> srcCandidates = new List<Force>();
            for (int i = 0; i < disputes.Count; i++)
            {
                Force f = disputes[i];
                if (f == null || !f.IsAlive)
                    continue;
                if (force.IsEnemy(f))
                    continue;
                srcCandidates.Add(f);
            }
            if (srcCandidates.Count == 0)
                return true;

            // 挑一对"交情还没坏到没法挑"的组合 —— :87-165
            // 原版用 try_disrupt 预估结果分级，本项目该预估在计略结算内部完成，
            // 这里保留原版的关系门槛（必须仍高于基准友好度才值得挑拨）。
            const int yookouThreshold = 50;     // 0~100 尺度上的"中立"中线（原版 Yookou_Middle 区间 40~60）
            Force bestSrc = null;
            Force bestDest = null;
            int bestRelation = int.MaxValue;

            for (int i = 0; i < srcCandidates.Count; i++)
            {
                Force src = srcCandidates[i];
                List<Force> srcDisputes = GetTerritorialDisputesForces(src, scenario);
                for (int j = 0; j < srcDisputes.Count; j++)
                {
                    Force dest = srcDisputes[j];
                    if (dest == null || !dest.IsAlive)
                        continue;
                    if (dest == force || dest == src)
                        continue;
                    // 双方都是玩家 → 不挑 —— :108-109
                    if (src.IsPlayer && dest.IsPlayer)
                        continue;

                    int relation = scenario.GetRelation(src, dest);
                    // 已经很差 → 再挑也没空间 —— :111-114
                    if (relation <= yookouThreshold)
                        continue;
                    if (relation < bestRelation)
                    {
                        bestRelation = relation;
                        bestSrc = src;
                        bestDest = dest;
                    }
                }
            }
            if (bestSrc == null || bestDest == null)
                return true;

            City destCity = bestSrc.CapitalCity;
            if (destCity == null)
                return true;

            CityStrategyManager manager = GameSystem.GetSystem<CityStrategyManager>();
            if (manager == null)
                return true;

            // 执行 —— :170-181
            bool dispatched = manager.Dispatch(
                new CityStrategyActionTwoTigers(force, city, actor, destCity, bestSrc, bestDest));
            if (!dispatched)
                return true;

            OutpostRuntime.idlePersonList.Remove(actor);
            OutpostRuntime.actionPoint -= apCost;
            OutpostRuntime.gold -= goldCost;
            OutpostRuntime.disruptCount++;
            OutpostRuntime.MarkExecuted();

            if (AIConfig.Instance.logOutpostAI)
                Sango.Log.Info($"*[据点AI]{city.Name} 离间 {bestSrc.Name} 与 {bestDest.Name}（{actor.Name}）");
            return true;
        }

        /// <summary>
        /// 协助：策反敌方据点太守，使其带城独立（本项目对应"驱虎吞狼"）。
        ///
        /// 对齐出处：AI 侧 s11_game_ai_kyoten_cmd_strategy.cpp:184-302；
        /// 效果侧 s11_sys_person_order_strategy.cpp:739-776 的 on_collaborate_success。
        /// <para>
        /// 【效果语义已核实】原版成功时调用 <c>create_force_independence(太守, false, false)</c>
        /// （s11_sys_person_order_strategy.cpp:769），即**太守带着该城独立成一个新势力**，
        /// 既不留原势力、也不投奔发起方。这一点与常见误解（"带城投诚"）不同。
        /// </para>
        /// <para>
        /// 【效果层】走 <see cref="CityStateSystem.CreateIndependence"/>（对应原版的
        /// <c>create_force_independence</c>）：太守带城脱离原势力、建立新势力，
        /// 城内武将一并改属，不迁人。
        /// </para>
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>恒为 true</returns>
        static bool AICollaborate(City city, Scenario scenario)
        {
            Force force = city.BelongForce;
            if (force == null)
                return true;

            // 次数上限 —— :189-191
            if (OutpostRuntime.collaborateCount >= 1)
                return true;
            // 据点金 < 1000 —— :192-194
            if (city.gold < 1000)
                return true;
            // 玩家第 1 军团（直辖）以外的玩家据点不自动施计 —— :195-197
            // 原版：`if (force_->is_player() and not building->is_player_controlled()) return true;`
            // 注意方向：这里禁止的是**委任军团**，放行的是直辖军团；
            // 不能用 CurRunCorps 比较（执行期它恒等于正在跑的军团，会永远判定为"同军团"）。
            if (force.IsPlayer && !IsPlayerControlled(city))
                return true;
            // 无可用武将 —— :198-200
            if (OutpostRuntime.idlePersonList.Count == 0)
                return true;

            int goldCost = JobType.GetJobCost((int)CityJobType.TigerDevour);
            int apCost = JobType.GetJobCostAP((int)CityJobType.TigerDevour);
            // 金不足 —— :201-203
            if (OutpostRuntime.gold < goldCost)
                return true;
            // 行动力不足 —— :204-207
            if (OutpostRuntime.actionPoint < apCost)
                return true;

            // 非前线 —— :208-210
            OutpostInfo info = OutpostRuntime.Get(city.Id);
            if (info.state != OutpostState.Front)
                return true;

            // 施计者：智力最高 —— :212-216
            Person actor = PickSmartest();
            if (actor == null)
                return true;
            // 智力概率 clamp((智-40)*3, 0, 100) —— :217-220
            int chance = System.Math.Clamp((actor.Intelligence - 40) * 3, 0, 100);
            if (!GameRandom.Chance(chance))
                return true;

            // 目标势力：最敌视的那一个 —— :222-230
            Force targetForce = PickMostHostileForce(force, scenario);
            if (targetForce == null)
                return true;

            // 目标城：3~5 格内、该势力名下、可被策反的都市 —— :232-290
            City areaCity = city.BelongCity ?? city;
            int maxDistance = 3 + GameRandom.Range(0, 3);
            int bestDistance = int.MaxValue;
            City bestTarget = null;
            int difficulty = scenario != null ? scenario.Variables.difficulty : 0;
            bool targetIsPlayer = targetForce.IsPlayer;

            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City dest = scenario.citySet[i];
                if (dest == null || !dest.IsAlive || !dest.IsCity())
                    continue;
                if (dest.BelongForce != targetForce)
                    continue;
                int distance = GetCityDistance(areaCity, dest);
                if (distance > maxDistance || distance >= bestDistance)
                    continue;
                Person taishu = dest.Leader;
                if (taishu == null || !taishu.IsAlive)
                    continue;
                // 目标是玩家时按难度要求太守忠诚下限 —— :276-278
                if (targetIsPlayer && taishu.loyalty >= 90 + difficulty * 2)
                    continue;
                bestDistance = distance;
                bestTarget = dest;
            }
            if (bestTarget == null)
                return true;

            // 执行 —— :291-300
            CityStrategyManager manager = GameSystem.GetSystem<CityStrategyManager>();
            if (manager == null)
                return true;

            bool dispatched = manager.Dispatch(
                new CityStrategyActionTigerDevour(force, city, actor, bestTarget, bestTarget.BelongForce));
            if (!dispatched)
                return true;

            OutpostRuntime.idlePersonList.Remove(actor);
            OutpostRuntime.actionPoint -= apCost;
            OutpostRuntime.gold -= goldCost;
            OutpostRuntime.collaborateCount++;
            OutpostRuntime.MarkExecuted();

            if (AIConfig.Instance.logOutpostAI)
                Sango.Log.Info($"*[据点AI]{city.Name} 策反 {bestTarget.Name} 太守（{bestTarget.Leader?.Name}，施计者 {actor.Name}）");
            return true;
        }

        /// <summary>
        /// 取最敌视的存活势力。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_strategy.cpp:222-230 的
        /// <c>ai_table_get_hostile_force_list</c> + 按 <c>get_adjusted_like</c> 取最小。
        /// 本项目优先用势力 AI 每回合算好的 <see cref="Force.hostileForceIds"/>，
        /// 为空时退回"接壤势力里关系最差的一个"。
        /// </summary>
        /// <param name="force">发起方势力</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>最敌视的势力；没有返回 null</returns>
        static Force PickMostHostileForce(Force force, Scenario scenario)
        {
            if (force == null || scenario == null)
                return null;

            Force best = null;
            int bestRelation = int.MaxValue;

            if (force.hostileForceIds != null && force.hostileForceIds.Count > 0)
            {
                foreach (int id in force.hostileForceIds)
                {
                    Force f = scenario.forceSet.Get(id);
                    if (f == null || !f.IsAlive || f == force)
                        continue;
                    int relation = scenario.GetRelation(force, f);
                    if (relation < bestRelation)
                    {
                        bestRelation = relation;
                        best = f;
                    }
                }
            }
            if (best != null)
                return best;

            List<Force> disputes = GetTerritorialDisputesForces(force, scenario);
            for (int i = 0; i < disputes.Count; i++)
            {
                Force f = disputes[i];
                if (f == null || !f.IsAlive || f == force || force.IsAlliance(f))
                    continue;
                int relation = scenario.GetRelation(force, f);
                if (relation < bestRelation)
                {
                    bestRelation = relation;
                    best = f;
                }
            }
            return best;
        }

        /// <summary>
        /// 流言：降低敌方据点武将忠诚（都市同时降治安）。
        ///
        /// 对齐出处：s11_game_ai_kyoten_cmd_strategy.cpp:304-427。
        /// 门槛：每回合最多 3 次 / 据点金 ≥1000 / 有将 / 行动力与金足够 /
        ///       必须处于前线 / 施计者智力决定成功率 <c>clamp((智力-30)*3, 0, 100)</c> /
        ///       目标在 2~4 格内的敌对据点。
        /// </summary>
        /// <param name="city">据点</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>恒为 true</returns>
        static bool AIRumor(City city, Scenario scenario)
        {
            Force force = city.BelongForce;

            // 次数限制 —— :309-311
            if (OutpostRuntime.rumorCount >= 3)
                return true;
            // 据点金不足 —— :312-314
            if (city.gold < 1000)
                return true;
            // 玩家第 1 军团（直辖）以外的玩家据点不自动施计 —— :315-317
            // 原版：`if (force_->is_player() and not building->is_player_controlled()) return true;`
            // 判定见 IsPlayerControlled（s11_scen_obj.cpp:167-175）。
            if (city.BelongForce != null && city.BelongForce.IsPlayer && !IsPlayerControlled(city))
                return true;
            // 无可用武将 —— :318-320
            if (OutpostRuntime.idlePersonList.Count == 0)
                return true;

            int goldCost = JobType.GetJobCost((int)CityJobType.Rumor);
            int apCost = JobType.GetJobCostAP((int)CityJobType.Rumor);
            // 金不足 —— :321-323
            if (OutpostRuntime.gold < goldCost)
                return true;
            // 行动力不足 —— :324-327
            if (OutpostRuntime.actionPoint < apCost)
                return true;

            OutpostInfo info = OutpostRuntime.Get(city.Id);
            // 只有前线才施流言 —— :328-330
            if (info.state != OutpostState.Front)
                return true;

            // 施计者：智力最高 —— :332-336
            Person actor = PickSmartest();
            if (actor == null)
                return true;
            // 智力概率 —— :337-340
            int chance = System.Math.Clamp((actor.Intelligence - 30) * 3, 0, 100);
            if (!GameRandom.Chance(chance))
                return true;

            City areaCity = city.BelongCity ?? city;
            int maxDistance = 2 + GameRandom.Range(0, 3);       // 2 .. 4 —— :348

            City bestTarget = null;
            int bestDistance = maxDistance + 1;
            int bestRelation = int.MaxValue;

            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City target = scenario.citySet[i];
                if (target == null || !target.IsAlive || target == city)
                    continue;
                Force targetForce = target.BelongForce;
                if (targetForce == null || targetForce == force)
                    continue;
                // 只对敌对势力施 —— :362-364
                if (!force.IsEnemy(targetForce))
                    continue;

                int distance = GetCityDistance(areaCity, target);
                if (distance > maxDistance)
                    continue;

                // 关系越差越优先（原版按预估结果 + 距离排序）—— :387-398
                int relation = scenario.GetRelation(force, targetForce);
                if (relation > bestRelation)
                    continue;
                if (relation == bestRelation && distance >= bestDistance)
                    continue;

                bestRelation = relation;
                bestDistance = distance;
                bestTarget = target;
            }
            if (bestTarget == null)
                return true;

            CityStrategyManager manager = GameSystem.GetSystem<CityStrategyManager>();
            if (manager == null)
                return true;

            // 执行 —— :416-426
            bool dispatched = manager.Dispatch(
                new CityStrategyActionRumor(force, city, actor, bestTarget, bestTarget.BelongForce));
            if (!dispatched)
                return true;

            OutpostRuntime.idlePersonList.Remove(actor);
            OutpostRuntime.actionPoint -= apCost;
            OutpostRuntime.gold -= goldCost;
            OutpostRuntime.rumorCount++;
            OutpostRuntime.MarkExecuted();

            if (AIConfig.Instance.logOutpostAI)
                Sango.Log.Info($"*[据点AI]{city.Name} 对 {bestTarget.Name} 施流言（{actor.Name}）");
            return true;
        }

        /// <summary>
        /// 取智力最高的可下令武将（原版三处计略都用同一选法）。
        /// </summary>
        /// <returns>武将；没有返回 null</returns>
        static Person PickSmartest()
        {
            Person best = null;
            for (int i = 0; i < OutpostRuntime.idlePersonList.Count; i++)
            {
                Person p = OutpostRuntime.idlePersonList[i];
                if (p == null || !p.IsAlive || !p.IsFree)
                    continue;
                if (best == null || p.Intelligence > best.Intelligence)
                    best = p;
            }
            return best;
        }

        /// <summary>
        /// 取与指定势力"领土接壤"的其它势力。
        ///
        /// 对齐出处：Open311 的 ai_table_get_territorial_disputes_force_list。
        /// 原版是预计算的邻接势力表，这里按"我方据点的邻接据点归属"现算。
        /// </summary>
        /// <param name="force">势力</param>
        /// <param name="scenario">场景对象</param>
        /// <returns>接壤势力列表</returns>
        static List<Force> GetTerritorialDisputesForces(Force force, Scenario scenario)
        {
            List<Force> result = new List<Force>();
            if (force == null || scenario == null)
                return result;

            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive || city.BelongForce != force)
                    continue;
                if (city.NeighborList == null)
                    continue;
                for (int n = 0; n < city.NeighborList.Count; n++)
                {
                    City nb = city.NeighborList[n];
                    if (nb == null || !nb.IsAlive || nb.BelongForce == null)
                        continue;
                    if (nb.BelongForce == force)
                        continue;
                    if (!nb.BelongForce.IsAlive)
                        continue;
                    if (!result.Contains(nb.BelongForce))
                        result.Add(nb.BelongForce);
                }
            }
            return result;
        }

        // ==================================================================================
        //  公共工具
        // ==================================================================================

        /// <summary>
        /// 两个据点之间的距离。
        ///
        /// 对齐出处：Open311 System::get_city_distance（都市间预计算距离表）。
        /// 本项目直接用地格距离，语义一致（都是"两城之间要跑多远"）。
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
            Scenario scenario = Scenario.Cur;
            if (a.CenterCell == null || b.CenterCell == null || scenario == null || scenario.Map == null)
                return int.MaxValue;
            return scenario.Map.Distance(a.CenterCell, b.CenterCell);
        }

        /// <summary>
        /// 据点图上的跳数距离（BFS）。
        ///
        /// 对齐出处：Open311 `s11_sys.cpp:32-92 calc_kyoten_distance` 与 `:127-130 get_kyoten_distance`。
        /// <para>
        /// 【已核实】原版这张表**没有地形代价** —— 它是无权 Floyd-Warshall：
        /// 邻接边权恒为 1，只对 <c>route ∈ {-1, Normal, Sea, Poison}</c> 的邻接置 1
        /// （`Route_Shortcut` 之类不置），然后三重循环求最短路。
        /// 因此本项目的 BFS 跳数与原版语义一致。
        /// </para>
        /// <para>
        /// 唯一的细微差别：原版有一套"南蛮工军"特技用的 `kyoten_short_distance_`
        /// （所有邻接都置 1，忽略路线类型）；本项目 `City.NeighborList` 不含路线类型，
        /// 两份距离表天然合一 —— 等价于原版取 short 版。差异状态：⚠️ 仅此一处。
        /// </para>
        /// </summary>
        /// <param name="src">起点</param>
        /// <param name="dest">终点</param>
        /// <returns>跳数；不可达返回 int.MaxValue</returns>
        static int GetOutpostDistance(City src, City dest)
        {
            if (src == null || dest == null)
                return int.MaxValue;
            if (src == dest)
                return 0;

            Dictionary<int, int> dist = new Dictionary<int, int>();
            Queue<City> queue = new Queue<City>();
            dist[src.Id] = 0;
            queue.Enqueue(src);

            while (queue.Count > 0)
            {
                City cur = queue.Dequeue();
                int d = dist[cur.Id];
                if (cur.NeighborList == null)
                    continue;
                for (int i = 0; i < cur.NeighborList.Count; i++)
                {
                    City nb = cur.NeighborList[i];
                    if (nb == null || !nb.IsAlive)
                        continue;
                    if (nb.BelongForce != src.BelongForce)
                        continue;
                    if (dist.ContainsKey(nb.Id))
                        continue;
                    dist[nb.Id] = d + 1;
                    if (nb == dest)
                        return d + 1;
                    queue.Enqueue(nb);
                }
            }
            return int.MaxValue;
        }

        /// <summary>
        /// 取 maxDepth 跳以内的己方据点。
        /// 对应 Open311 ai_table_get_transport_dest_building_list(src, 3, true) 的可达集合部分。
        /// </summary>
        /// <param name="src">起点</param>
        /// <param name="maxDepth">最大跳数</param>
        /// <returns>可达据点列表（不含自身）</returns>
        static List<City> GetReachableOutpost(City src, int maxDepth)
        {
            List<City> result = new List<City>();
            if (src == null)
                return result;

            Dictionary<int, int> dist = new Dictionary<int, int>();
            Queue<City> queue = new Queue<City>();
            dist[src.Id] = 0;
            queue.Enqueue(src);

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
                    if (nb.BelongForce != src.BelongForce)
                        continue;
                    if (dist.ContainsKey(nb.Id))
                        continue;
                    dist[nb.Id] = d + 1;
                    result.Add(nb);
                    queue.Enqueue(nb);
                }
            }
            return result;
        }
    }
}
