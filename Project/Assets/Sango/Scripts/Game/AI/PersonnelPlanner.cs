/*
 * 文件名：PersonnelPlanner.cs
 * 描述：人才调度（方案 4.2 / Phase 3）—— 人—岗估值 + 全局供需匹配 + 迟滞。
 *
 * 现状问题：
 *   · AISummon / FindMoveDest / SetGuards 各自按局部条件选人，没有统一的岗位估值；
 *   · 后方富余与前线缺口可能同时存在；
 *   · 没有冷却，容易出现"今年调过去、明年调回来"。
 *
 * 做法：
 *   · 每回合为每个势力生成"富余城 → 缺口城"的人员调动建议；
 *   · 缺口按守将空缺 / 边境 / 治安 / 兵力 / 人数缺口综合打分；
 *   · 人选按综合能力与调动距离择优；
 *   · 同一武将 N 回合内不重复调动（迟滞）。
 *
 * 消费方式：CityAI.AIMove 在原有 FindMoveDest 之前询问本规划器；
 * 没有建议时完全回落到原版逻辑，因此可用开关一键回退。
 */

using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>一条人员调动建议。</summary>
    public sealed class PersonnelMove
    {
        public int PersonId;
        public int FromCityId;
        public int ToCityId;
        public float Score;
        public TroopTeam Team;
        public int Deadline;
    }

    /// <summary>人才调度规划器。</summary>
    public static class PersonnelPlanner
    {
        // 势力 → 出发城 Id → 调动建议
        static readonly Dictionary<int, Dictionary<int, PersonnelMove>> plans =
            new Dictionary<int, Dictionary<int, PersonnelMove>>(16);
        // 武将 Id → 最近一次调动回合（迟滞）
        static readonly Dictionary<int, int> lastMoveTurn = new Dictionary<int, int>(256);

        // 复用的人选缓冲，避免每次分配
        static readonly List<Person> actorBuffer = new List<Person>(8);

        public static void Clear()
        {
            plans.Clear();
            TeamDeployment.Clear();
            TeamPlanner.Reset();
            lastMoveTurn.Clear();
        }

        /// <summary>为势力生成本回合人员调动建议。</summary>
        public static bool Reserved(City city, Person p)
        {
            return city?.BelongForce != null && p != null && TeamDeployment.Enabled(city.BelongForce)
                && plans.TryGetValue(city.BelongForce.Id,out var group) && group.TryGetValue(city.Id,out var move)
                && move.Team != null && move.PersonId == p.Id && move.Deadline > Scenario.Cur.TurnCount;
        }

        public static bool HasTeamMove(City city) => city?.BelongForce != null &&
            TeamDeployment.Enabled(city.BelongForce) && plans.TryGetValue(city.BelongForce.Id,out var group)
            && group.TryGetValue(city.Id,out var move) && move.Team != null;

        public static void Plan(Force force, Scenario scenario, AIWorldSnapshot snapshot,
            List<PersonnelMove> proposals = null)
        {
            if (force == null || scenario == null)
                return;
            AIConfig cfg = AIConfig.Instance;
            if (cfg == null || !cfg.usePersonnelPlanner)
                return;
            if (snapshot == null)
                snapshot = AIWorldSnapshot.EnsureCurrent(scenario);

            using (AIDiagnostics.Measure(AIDiagPhase.PersonnelPlan))
            {
                Dictionary<int, PersonnelMove> forcePlans;
                if (!plans.TryGetValue(force.Id, out forcePlans))
                {
                    forcePlans = new Dictionary<int, PersonnelMove>(16);
                    plans[force.Id] = forcePlans;
                }
                forcePlans.Clear();

                List<City> cities = snapshot.CitiesOfForce(force.Id);
                if (cities == null || cities.Count == 0)
                    return;

                // 1) 统计各城缺口（需求 - 现有）
                List<CityDemand> demands = demandBuffer;
                demands.Clear();
                for (int i = 0; i < cities.Count; i++)
                {
                    City city = cities[i];
                    if (city == null || !city.IsAlive)
                        continue;
                    float demand = CalcCityDemand(force, city);
                    if (demand > 0)
                        demands.Add(new CityDemand(city, demand));
                }
                if (demands.Count == 0 && proposals == null)
                    return;

                demands.Sort((a, b) => b.Demand.CompareTo(a.Demand));

                int maxMoves = cfg.personnelMaxMovesPerTurn > 0 ? cfg.personnelMaxMovesPerTurn : 4;
                int moved = 0;
                // 已使用出发城 / 已选武将：避免同一出发城被多个缺口城重复选中
                // （forcePlans 以出发城为键，重复写会互相覆盖，导致计划数与实际调动数对不上），
                // 同时保证同一武将本回合只被规划一次。
                usedFrom.Clear();
                usedPersons.Clear();
                teamTargets.Clear();
                if (proposals != null)
                {
                    maxMoves = System.Math.Min(maxMoves,4);
                    foreach (var suggestion in proposals)
                    {
                        if (moved >= System.Math.Min(maxMoves,2)) break;
                        if (usedFrom.Contains(suggestion.FromCityId) || usedPersons.Contains(suggestion.PersonId)) continue;
                        forcePlans[suggestion.FromCityId] = suggestion;
                        usedFrom.Add(suggestion.FromCityId);
                        usedPersons.Add(suggestion.PersonId);
                        teamTargets.Add(suggestion.ToCityId);
                        moved++;
                    }
                }

                // 2) 贪心匹配：缺口最大者优先，选距离近、能力高的富余武将
                for (int i = 0; i < demands.Count && moved < maxMoves; i++)
                {
                    City to = demands[i].City;
                    if (proposals != null && (usedFrom.Contains(to.Id) || scenario.aiPlanning?.Pending(to.Id) == true ||
                        teamTargets.Contains(to.Id))) continue;
                    if (force.IsPlayer)
                    {
                        Corps toCorps = to.BelongCorps;
                        if (toCorps == null || toCorps.IsCaptainCorps
                            || toCorps.GetAppointValue(Corps.AppointContentType.Person) == 1
                            || (!to.IsCity() && toCorps.GetAppointValue(Corps.AppointContentType.PortGateGarrison) == 1))
                            continue;
                    }
                    Person best = null;
                    City bestFrom = null;
                    float bestScore = 0;

                    for (int c = 0; c < cities.Count; c++)
                    {
                        City from = cities[c];
                        if (from == null || !from.IsAlive || from == to)
                            continue;
                        if (force.IsPlayer && from.BelongCorps != to.BelongCorps)
                            continue;
                        if (usedFrom.Contains(from.Id) || teamTargets.Contains(from.Id))
                            continue;
                        if (!HasSurplus(from, cfg))
                            continue;
                        List<Person> free = snapshot.FreePersonsOfCity(from.Id);
                        if (free == null || free.Count == 0)
                            continue;

                        int keep = from.IsBorderCity ? cfg.personnelKeepFront : cfg.personnelKeepRear;
                        int movable = free.Count - keep;
                        if (movable <= 0)
                            continue;

                        int dist = from.Distance(to);
                        if (dist < 0) continue;
                        if (dist == 0) dist = 1;
                        for (int p = 0; p < free.Count; p++)
                        {
                            Person person = free[p];
                            if (person == null || !person.IsAlive || !person.IsFree)
                                continue;
                            if (usedPersons.Contains(person.Id))
                                continue;
                            // 候选人必须确实属于出发城（与快照索引口径一致：BelongCity ?? CurrentCity），
                            // 否则会把别的城的武将规划成"从本城出发"。
                            if ((person.BelongCity ?? person.CurrentCity) != from)
                                continue;
                            if (IsCoolingDown(person.Id, scenario.TurnCount, cfg.personnelMoveCooldownTurns))
                                continue;

                            if (proposals != null && (!TeamDeployment.CanMove(person,from,to) ||
                                scenario.aiPlanning?.Cooling(person.Id,scenario.TurnCount,cfg.personnelMoveCooldownTurns) == true))
                                continue;
                            float quality = CalcPersonQuality(person);
                            float score = quality / (1f + dist * 0.15f);
                            if (score > bestScore)
                            {
                                bestScore = score;
                                best = person;
                                bestFrom = from;
                            }
                        }
                    }

                    if (best == null || bestFrom == null)
                        continue;

                    // 只在写入新计划时计数；同一出发城的覆盖不算一次调动
                    if (forcePlans.ContainsKey(bestFrom.Id))
                        continue;

                    PersonnelMove move = new PersonnelMove();
                    move.PersonId = best.Id;
                    move.FromCityId = bestFrom.Id;
                    move.ToCityId = to.Id;
                    move.Score = bestScore;
                    forcePlans[bestFrom.Id] = move;
                    usedFrom.Add(bestFrom.Id);
                    usedPersons.Add(best.Id);
                    moved++;
                }
            }
        }

        /// <summary>
        /// 询问某出发城本回合是否有规划好的人员调动。
        /// </summary>
        /// <param name="city">出发城（AIMove 的 host）</param>
        /// <param name="target">输出：目标城</param>
        /// <param name="actors">输出：被调动武将（复用列表，调用方可就地过滤 / 裁剪）</param>
        /// <returns>是否有建议</returns>
        public static bool TrySuggestMove(City city, out City target, out List<Person> actors)
        {
            target = null;
            actors = null;
            if (city == null || city.BelongForce == null)
                return false;

            Dictionary<int, PersonnelMove> forcePlans;
            if (!plans.TryGetValue(city.BelongForce.Id, out forcePlans))
                return false;

            PersonnelMove move;
            if (!forcePlans.TryGetValue(city.Id, out move))
                return false;

            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return false;

            Person person = scenario.personSet.Get(move.PersonId);
            City dest = scenario.citySet.Get(move.ToCityId);
            if (person == null || !person.IsAlive || !person.IsFree)
                return false;
            // 人选必须仍然属于出发城（与快照索引口径一致：BelongCity ?? CurrentCity）。
            // 规划到执行之间武将可能已被调走 / 换城，这里再校验一次，避免跨城调错人。
            if ((person.BelongCity ?? person.CurrentCity) != city)
                return false;
            if (dest == null || !dest.IsAlive || dest == city)
                return false;
            if (!TeamDeployment.StillNeeded(move,person,city,dest,scenario)) return false;
            if (dest.BelongForce != city.BelongForce)
                return false;
            if (city.BelongForce.IsPlayer)
            {
                Corps corps = city.BelongCorps;
                if (corps == null || corps.IsCaptainCorps
                    || dest.BelongCorps != corps
                    || corps.GetAppointValue(Corps.AppointContentType.Person) == 1
                    || (!dest.IsCity() && corps.GetAppointValue(Corps.AppointContentType.PortGateGarrison) == 1))
                    return false;
            }

            actorBuffer.Clear();
            actorBuffer.Add(person);
            target = dest;
            actors = actorBuffer;

            // 【不要在建议阶段记冷却 / 消费计划】AIMove 拿到建议后还要按当前据点状态
            // 再过滤一遍（战斗 / 守将 / 最低编制 / 内政设施），建议可能被整条否决。
            // 由 AIMove 在真正下达调动后调用 CommitMove 登记，避免"没调动也吃冷却"。
            return true;
        }

        /// <summary>
        /// 确认调动已真正下达后，登记武将冷却并消费本回合建议。
        /// </summary>
        /// <param name="city">出发城</param>
        /// <param name="personId">被调动的武将 Id</param>
        /// <param name="turn">当前回合数</param>
        public static void CommitMove(City city, int personId, int turn)
        {
            if (city == null || city.BelongForce == null || personId <= 0)
                return;
            lastMoveTurn[personId] = turn;
            if (HasTeamMove(city))
            {
                var s = Scenario.Cur;
                AIPlanningState.Of(s).TrackMove(s.personSet.Get(personId),
                    s.citySet.Get(plans[city.BelongForce.Id][city.Id].ToCityId),false,plans[city.BelongForce.Id][city.Id].Team,
                    BattleLearning.CityBand(city));
            }

            Dictionary<int, PersonnelMove> forcePlans;
            if (plans.TryGetValue(city.BelongForce.Id, out forcePlans))
                forcePlans.Remove(city.Id);
        }

        struct CityDemand
        {
            public City City;
            public float Demand;
            public CityDemand(City city, float demand) { City = city; Demand = demand; }
        }

        static readonly HashSet<int> usedFrom = new HashSet<int>();
        static readonly HashSet<int> usedPersons = new HashSet<int>();
        static readonly HashSet<int> teamTargets = new HashSet<int>();
        static readonly List<CityDemand> demandBuffer = new List<CityDemand>(32);

        static float CalcCityDemand(Force force, City city)
        {
            float demand = 0;
            int persons = city.allPersons != null ? city.allPersons.Count : 0;

            int ideal = city.IsCity()
                ? AIConfig.Instance.personnelIdealPersonsCity
                : AIConfig.Instance.personnelIdealPersonsSubCity;
            if (persons < ideal)
                demand += (ideal - persons) * 1.5f;

            // 守将空缺
            if (city.guardId <= 0)
                demand += 3f;
            // 边境 / 前线：优先补人
            if (city.IsBorderCity)
                demand += 2f;
            // 治安低
            if (city.security < 50)
                demand += (50 - city.security) * 0.05f;
            // 驻军多但人少：需要军官
            if (city.troops > 6000 && persons <= 2)
                demand += 1.5f;

            return demand;
        }

        static bool HasSurplus(City city, AIConfig cfg)
        {
            int persons = city.allPersons != null ? city.allPersons.Count : 0;
            int ideal = city.IsCity() ? cfg.personnelIdealPersonsCity : cfg.personnelIdealPersonsSubCity;
            return persons > ideal;
        }

        static bool IsCoolingDown(int personId, int turn, int cooldown)
        {
            if (cooldown <= 0)
                return false;
            int last;
            if (!lastMoveTurn.TryGetValue(personId, out last))
                return false;
            return turn - last < cooldown;
        }

        /// <summary>
        /// 守将"人—岗"契合加成（0~40）：前线城看统率/武力，后方城看政治/智力。
        /// 作为原有 get_guard_stat_score 的**叠加项**使用，不替换基础评分，
        /// 避免在缺少运行时回归的情况下改变守将选择的量级。
        /// </summary>
        public static int GetGuardPostBonus(Person person, City city)
        {
            if (person == null || city == null)
                return 0;

            FrontNode node = FrontGraph.Get(city.Id);
            bool front = city.IsBorderCity || (node != null && node.FrontLevel >= 2);
            if (front)
                return person.Command / 4 + person.Strength / 8;
            return person.Politics / 4 + person.Intelligence / 8;
        }

        static float CalcPersonQuality(Person person)
        {
            // 综合能力：统率 / 武力 / 智力 / 政治 的均值，兼顾"能带兵、能理政"。
            return (person.Command + person.Strength + person.Intelligence + person.Politics) * 0.25f;
        }
    }
}
