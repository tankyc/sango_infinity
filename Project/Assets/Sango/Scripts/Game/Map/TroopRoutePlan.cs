/*
 * 文件名：TroopRoutePlan.cs
 * 描述：部队行军路线计划（P0/P1）。
 *
 * 规则（与需求对齐）：
 *   · 出门即定路线：路线在任务下达时从城际路线缓存取一次主/备两条，之后不重算；
 *   · 路线只是向导走廊，不逐格占用：部队每回合取走廊上移动范围内最远的锚点，
 *     真正落脚仍由 TryMoveToCell 原有的“空 CanStay 格分散”决定；
 *   · 仅 AI 势力 / 委任军团使用，玩家第一军团完全不受影响；
 *   · 走廊被临时堵住时：R2 先在主/备路之间按下一段实时风险切换（安全闸门 + 冷却），
 *     仍无解才退回原有寻路，不重新规划整条路线。
 *
 * 性能：
 *   · 每回合每部队 O(移动范围)：在 MovingRange 里扫一遍，用 cell→索引 字典 O(1) 命中；
 *   · 不再对目标城跑 GetMinCostDirectPath（全图 A*），这是本次改造的核心收益；
 *   · 路线在创建时做一次城图最短路 + 拼接（相邻段已缓存，O(城数)）。
 */

using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Sango.Core
{
    /// <summary>单支部队的固定行军路线计划（随存档保存）。</summary>
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class TroopRoutePlan
    {
        /// <summary>出发城 Id。</summary>
        [JsonProperty] public int fromCityId;
        /// <summary>目标城 Id（任务目标）。</summary>
        [JsonProperty] public int toCityId;
        /// <summary>0 = 主路，1 = 备用路（至少一跳走了备用路）。</summary>
        [JsonProperty] public int routeIndex;
        /// <summary>下一个待经过的走廊锚点下标。</summary>
        [JsonProperty] public int cursor;
        /// <summary>创建该计划时的路线算法版本（版本变化自动重建）。</summary>
        [JsonProperty] public int routeVersion;
        /// <summary>走廊（cell 线性索引，y * mapWidth + x）。</summary>
        [JsonProperty] public int[] guide;

        /// <summary>
        /// 备选走廊（另一条主/备路，未激活时使用）。R2 只在下一段实时风险明显更低时才切换；
        /// 走廊本身仍是出门时的静态走向，不按实时阻塞重算。
        /// </summary>
        [JsonProperty] public int[] alternateGuide;

        /// <summary>备选走廊的游标（部队当前位置在 alternateGuide 上的投影）。</summary>
        [JsonProperty] public int alternateCursor;

        /// <summary>上次切换路线的回合号，用于冷却，避免来回横跳。</summary>
        [JsonProperty] public int lastSwitchTurn;

        /// <summary>运行期索引：cell → 走廊下标（不入档）。</summary>
        Dictionary<Cell, int> lookup;
        int lookupWidth;
        int lookupLength;

        public bool IsValid { get { return guide != null && guide.Length >= 2; } }

        /// <summary>把走廊下标投影到部队当前位置（读档 / 出门时调用一次）。</summary>
        public void InitCursor(Cell from, Map map)
        {
            cursor = ProjectCursor(from, guide, map);
        }

        /// <summary>把部队位置投影到指定走廊上：取最近的走廊格下标。</summary>
        public int ProjectCursor(Cell from, int[] route, Map map)
        {
            if (from == null || map == null || route == null || route.Length == 0)
                return 0;

            int bestIndex = 0;
            int bestDistance = int.MaxValue;
            for (int i = 0; i < route.Length; i++)
            {
                Cell cell = Resolve(map, route[i]);
                if (cell == null)
                    continue;
                int distance = from.Distance(cell);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestIndex = i;
                    if (distance == 0)
                        break;
                }
            }
            return bestIndex;
        }

        /// <summary>
        /// 取本回合沿走廊的落脚点。
        /// </summary>
        /// <param name="troop">行军部队</param>
        /// <param name="targetCell">任务目标格（必须是目标城中心格）</param>
        /// <param name="map">地图</param>
        /// <param name="step">输出：本回合应移动到的格子</param>
        /// <returns>true 表示本回合已由路线计划接管（调用方不要再跑 A*）</returns>
        public bool TryGetStepTarget(Troop troop, Cell targetCell, Map map, out Cell step)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                return TryGetStepTargetCore(troop, targetCell, map, out step);
            }
            finally
            {
                TroopRoutePlanService.NoteStepTime(System.Diagnostics.Stopwatch.GetTimestamp() - start);
            }
        }

        bool TryGetStepTargetCore(Troop troop, Cell targetCell, Map map, out Cell step)
        {
            step = null;
            if (troop == null || troop.cell == null || targetCell == null || map == null)
                return false;
            if (troop.IsPlayerControl)
                return false;
            if (!IsValid)
                return false;

            Scenario sc = Scenario.Cur;
            if (sc == null || sc.citySet == null)
                return false;
            City toCity = sc.citySet.Get(toCityId);
            if (toCity == null || toCity.CenterCell == null)
                return false;
            // 只对“任务目标城”生效：其他目标（建筑 / 部队 / 格子）不接管。
            if (targetCell != toCity.CenterCell)
                return false;

            if (routeVersion != RouteCacheVersion.Current && !TryRebuild(troop, toCity, sc))
                return false;

            // R2：走廊走向不改，只在“下一段实时风险明显更低”时切到备路。
            TryRiskSwitch(troop, targetCell, sc, map);

            List<Cell> range = troop.MoveRange;
            if (range == null || range.Count == 0)
                return false;

            TroopRoutePlanService.PrepareTurn(sc);
            EnsureLookup(map);
            if (lookup == null)
                return false;

            int bestIndex = -1;
            Cell bestCell = null;
            for (int i = 0; i < range.Count; i++)
            {
                Cell cell = range[i];
                if (cell == null)
                    continue;
                int idx;
                if (!lookup.TryGetValue(cell, out idx))
                    continue;
                if (idx < cursor)
                    continue;
                // 城际缓存由所有部队共享，不带免疫状态。仅在本回合走廊碰到毒泉时，
                // 交回 TryMoveToCell 的限额 A*，让这支部队绕行，不改写共用路线。
                if (cell != troop.cell && PathAlignment.PoisonPenalty(troop, cell) > 0)
                    return false;
                if (idx <= bestIndex)
                    continue;
                bestIndex = idx;
                bestCell = cell;
            }

            if (bestCell != null)
            {
                // 走廊锚点只决定“推进到哪一段”，落脚点仍按空格分散：
                // 同回合内已被别的计划部队占用的格子会被跳过（避免多支部队叠在同一格）。
                step = PickLandingCell(troop, bestCell, range, map);
                if (step != null)
                {
                    cursor = bestIndex;
                    TroopRoutePlanService.ReserveLanding(step, map);
                    TroopRoutePlanService.NotePlanStep(false);
                    return true;
                }
            }
            else if (cursor < guide.Length && troop.cell.Distance(targetCell) > 9)
            {
                // 本回合移动范围里一个走廊格都没有（窄口被堵 / ZOC 挤压）。
                // 不跑 A*：朝下一个走廊锚点方向，挑移动范围内最靠近它的空格。
                Cell anchor = Resolve(map, guide[cursor]);
                if (anchor != null)
                {
                    step = PickLandingCell(troop, anchor, range, map, false);
                    // 只允许向锚点靠近，避免在拥堵口来回抖动
                    if (step != null && map.Distance(step, anchor) >= troop.cell.Distance(anchor))
                        step = null;
                    if (step != null)
                    {
                        TroopRoutePlanService.ReserveLanding(step, map);
                        TroopRoutePlanService.NotePlanStep(false);
                        return true;
                    }
                }
            }

            // 走廊末段：最后锚点已经走到 / 目标城就在眼前。
            // 不再跑 A*，改为选移动范围内离目标最近的空 CanStay 格（与原分散落脚同口径）。
            if (cursor >= guide.Length - 1 || troop.cell.Distance(targetCell) <= 9)
            {
                step = PickApproachCell(troop, targetCell, map, range);
                if (step != null)
                {
                    TroopRoutePlanService.ReserveLanding(step, map);
                    TroopRoutePlanService.NotePlanStep(true);
                    return true;
                }
            }

            TroopRoutePlanService.NotePlanMiss();
            return false;
        }

        /// <summary>以走廊锚点为目标，挑一个本回合可停留、且未被同回合其它部队预约的空格。</summary>
        static Cell PickLandingCell(Troop troop, Cell anchor, List<Cell> range, Map map)
        {
            return PickLandingCell(troop, anchor, range, map, true);
        }

        /// <param name="allowAnchor">
        /// 锚点本身在移动范围内时才允许直接落上去；
        /// “本回合够不到任何走廊格”的分支必须传 false，否则会把范围外的格子当成落脚点。
        /// </param>
        static Cell PickLandingCell(Troop troop, Cell anchor, List<Cell> range, Map map, bool allowAnchor)
        {
            if (allowAnchor
                && !TroopRoutePlanService.IsLandingReserved(anchor, map)
                && anchor.IsEmpty() && anchor.CanStay(troop))
                return anchor;

            // 先只在锚点 3 格内找（贴着走廊）；找不到再放宽到整个移动范围，
            // 仍然不跑 A* —— 一次临时拥堵不应该把整支部队退回全图寻路。
            Cell best = PickLandingWithin(troop, anchor, range, map, 3);
            if (best != null)
                return best;
            return PickLandingWithin(troop, anchor, range, map, int.MaxValue);
        }

        static Cell PickLandingWithin(Troop troop, Cell anchor, List<Cell> range, Map map, int maxDistance)
        {
            Cell best = null;
            int bestDistance = int.MaxValue;
            for (int i = 0; i < range.Count; i++)
            {
                Cell cell = range[i];
                if (cell == null || cell == troop.cell)
                    continue;
                int distance = map.Distance(cell, anchor);
                // 先比距离（便宜），只为“更近的候选”做 IsEmpty/CanStay（较贵）与预约查询
                if (distance >= bestDistance || distance > maxDistance)
                    continue;
                if (TroopRoutePlanService.IsLandingReserved(cell, map))
                    continue;
                if (!cell.IsEmpty() || !cell.CanStay(troop))
                    continue;
                bestDistance = distance;
                best = cell;
                if (distance <= 1)
                    break;                  // 已经贴着走廊锚点，不可能更近
            }
            return best;
        }

        static Cell PickApproachCell(Troop troop, Cell targetCell, Map map, List<Cell> range)
        {
            Cell best = null;
            int bestDistance = map.Distance(troop.cell, targetCell);
            for (int i = 0; i < range.Count; i++)
            {
                Cell cell = range[i];
                if (cell == null || cell == troop.cell)
                    continue;
                int distance = map.Distance(cell, targetCell);
                if (distance >= bestDistance)   // 必须比当前位置 / 已有候选更靠近目标
                    continue;
                if (TroopRoutePlanService.IsLandingReserved(cell, map))
                    continue;
                if (!cell.IsEmpty() || !cell.CanStay(troop))
                    continue;
                bestDistance = distance;
                best = cell;
            }
            return best;
        }

        /// <summary>算法版本变化后按当前位置重建一次走廊（不会每回合重算）。</summary>
        bool TryRebuild(Troop troop, City toCity, Scenario sc)
        {
            City fromCity = TroopRoutePlanService.ResolveFromCity(troop, sc);
            if (fromCity == null || fromCity == toCity)
                return false;

            int[] active;
            int[] other;
            int activeIndex;
            if (!TroopRoutePlanService.BuildGuides(fromCity, toCity, troop.BelongForce,
                routeIndex > 0, out active, out other, out activeIndex))
                return false;

            fromCityId = fromCity.Id;
            guide = active;
            alternateGuide = other;
            routeIndex = activeIndex;
            routeVersion = RouteCacheVersion.Current;
            lookup = null;
            InitCursor(troop.cell, sc.Map);
            alternateCursor = other != null ? ProjectCursor(troop.cell, other, sc.Map) : 0;
            return true;
        }

        /// <summary>
        /// R2：比较主 / 备路“下一段”的实时风险，必要时切换。
        ///
        /// 约束：
        ///   · 走廊走向本身不改，只在两条已定走廊之间选择；
        ///   · 只有备路风险显著更低才切（比例阈值），并有回合冷却，避免来回抖动；
        ///   · 玩家第一军团根本不会持有路线计划，不受影响。
        /// </summary>
        void TryRiskSwitch(Troop troop, Cell targetCell, Scenario sc, Map map)
        {
            if (alternateGuide == null || alternateGuide.Length < 2)
                return;

            AIConfig cfg = AIConfig.Instance;
            if (cfg == null || !cfg.useRouteRiskSwitch)
                return;

            int turn = sc.TurnCount;
            if (turn - lastSwitchTurn < cfg.routeRiskSwitchCooldownTurns)
                return;

            List<Cell> range = troop.MoveRange;
            if (range == null || range.Count == 0)
                return;

            alternateCursor = ProjectCursor(troop.cell, alternateGuide, map);

            int lookahead = cfg.routeRiskLookahead;
            int currentRisk = SegmentRisk(troop, guide, cursor, map, lookahead);
            // 只有“确有敌对单位 / 敌对据点挡在前面”才考虑切换；纯 ZOC 不折腾。
            if (currentRisk < 100)
                return;

            int alternateRisk = SegmentRisk(troop, alternateGuide, alternateCursor, map, lookahead);
            if ((long)alternateRisk * 100 >= (long)currentRisk * cfg.routeRiskSwitchRatio)
                return;

            // 【安全闸门】备路必须本回合够得着、且不能绕远。
            // 否则切过去只会让部队往岔路口回走，反而制造 miss（首版实测把回退率抬到 12.9%）。
            int currentDistance = map.Distance(troop.cell, targetCell);
            int altEnd = alternateCursor + lookahead;
            if (altEnd > alternateGuide.Length)
                altEnd = alternateGuide.Length;

            int switchIndex = -1;
            for (int i = alternateCursor; i < altEnd; i++)
            {
                Cell altCell = Resolve(map, alternateGuide[i]);
                if (altCell == null)
                    continue;
                if (map.Distance(altCell, targetCell) > currentDistance + 6)
                    continue;
                if (!ContainsCell(range, altCell))
                    continue;
                switchIndex = i;
                break;
            }
            if (switchIndex < 0)
                return;

            // 主备互换，游标一并交换。
            int oldCursor = cursor;
            int[] swapGuide = guide;
            guide = alternateGuide;
            alternateGuide = swapGuide;
            cursor = switchIndex;
            alternateCursor = oldCursor;
            routeIndex = routeIndex > 0 ? 0 : 1;
            lookup = null;
            lastSwitchTurn = turn;
            TroopRoutePlanService.NoteRouteSwitch();
        }

        static bool ContainsCell(List<Cell> range, Cell cell)
        {
            for (int i = 0; i < range.Count; i++)
                if (range[i] == cell)
                    return true;
            return false;
        }

        /// <summary>
        /// 下一段走廊的实时风险：只看接下来 lookahead 格。
        /// 只统计**敌对**单位 / 据点与 ZOC —— 友军同向开进属于正常行军，不应触发切路。
        /// </summary>
        static int SegmentRisk(Troop troop, int[] route, int from, Map map, int lookahead)
        {
            if (route == null || lookahead <= 0)
                return 0;

            int risk = 0;
            int end = from + lookahead;
            if (end > route.Length)
                end = route.Length;
            for (int i = from; i < end; i++)
            {
                Cell cell = Resolve(map, route[i]);
                if (cell == null || cell == troop.cell)
                    continue;

                if (cell.troop != null && cell.troop != troop
                    && troop.IsEnemy(cell.troop))
                    risk += 100;
                else if (cell.building != null && troop.IsEnemy(cell.building))
                    risk += 60;
                else
                    risk += PathAlignment.GetZocCost(troop, cell);
            }
            return risk;
        }

        void EnsureLookup(Map map)
        {
            if (lookup != null && lookupWidth == map.Width && lookupLength == guide.Length)
                return;
            lookupWidth = map.Width;
            lookupLength = guide.Length;
            lookup = new Dictionary<Cell, int>(guide.Length);
            for (int i = 0; i < guide.Length; i++)
            {
                Cell cell = Resolve(map, guide[i]);
                if (cell != null)
                    lookup[cell] = i;
            }
        }

        static Cell Resolve(Map map, int index)
        {
            int width = map.Width;
            if (width <= 0 || index < 0)
                return null;
            return map.GetCell(index % width, index / width);
        }
    }

    /// <summary>路线计划的观测快照（写入测试报告 / 调试叠加层）。</summary>
    public sealed class RoutePlanStats
    {
        /// <summary>本轮创建的路线计划数（累计）。</summary>
        public int plansCreated;
        /// <summary>沿走廊推进的步数（累计）。</summary>
        public int planSteps;
        /// <summary>走廊末段“贴城落脚”的步数（累计）。</summary>
        public int approachSteps;
        /// <summary>计划未能接管、回退原有寻路的次数（累计）。</summary>
        public int misses;
        /// <summary>主 / 备路风险切换次数（累计）。</summary>
        public int riskSwitches;
        /// <summary>计划创建耗时合计 ms（累计）。</summary>
        public double createMs;
        /// <summary>TryGetStepTarget 调用次数（累计）。</summary>
        public int stepCalls;
        /// <summary>单次沿走廊选择的平均耗时 ms。</summary>
        public double stepAvgMs;
        /// <summary>单次沿走廊选择的最大耗时 ms。</summary>
        public double stepMaxMs;
        /// <summary>当前在途计划数。</summary>
        public int activePlans;
        /// <summary>当前在途主路计划数。</summary>
        public int activeMain;
        /// <summary>当前在途备用路计划数。</summary>
        public int activeAlt;
        /// <summary>当前在途计划的平均走廊长度（格）。</summary>
        public double avgGuideLength;
    }

    /// <summary>路线计划的创建 / 失效 / 统计入口。</summary>
    public static class TroopRoutePlanService
    {
        /// <summary>同一城对连续出兵时，每 3 支里让 1 支走备用路（分进合击）。</summary>
        const int AlternateEvery = 3;

        static readonly Dictionary<long, int> pairCursor = new Dictionary<long, int>(64);

        // ===== 同回合落脚预约 =====
        // 只为“路线计划”部队服务：同一回合内，已经选过的落脚格不再给下一支，
        // 避免同城一次派出的多支部队全部指向走廊上的同一个锚点。
        // 每回合（turnCount 变化）清空，绝不跨回合残留。
        static readonly HashSet<int> reservedLandings = new HashSet<int>();
        static int reservedTurn = int.MinValue;

        static int plansCreated;
        static int planSteps;
        static int approachSteps;
        static int planMisses;
        static int routeSwitches;
        static double createMs;

        // 每回合沿走廊选择的耗时（Stopwatch 时间戳，避免每次分配 Stopwatch 对象）
        static int stepCalls;
        static long stepTicksTotal;
        static long stepTicksMax;

        public static int PlansCreated { get { return plansCreated; } }
        public static double CreateMs { get { return createMs; } }

        /// <summary>当前观测快照（会顺带扫描在途部队，供报告 / 调试面板使用）。</summary>
        public static RoutePlanStats Stats { get { return GetStatsCopy(); } }

        public static RoutePlanStats GetStatsCopy()
        {
            RoutePlanStats stats = new RoutePlanStats();
            stats.plansCreated = plansCreated;
            stats.planSteps = planSteps;
            stats.approachSteps = approachSteps;
            stats.misses = planMisses;
            stats.riskSwitches = routeSwitches;
            stats.createMs = createMs;
            stats.stepCalls = stepCalls;
            if (stepCalls > 0)
            {
                double frequency = System.Diagnostics.Stopwatch.Frequency;
                stats.stepAvgMs = stepTicksTotal * 1000.0 / frequency / stepCalls;
                stats.stepMaxMs = stepTicksMax * 1000.0 / frequency;
            }

            Scenario sc = Scenario.Cur;
            if (sc != null && sc.troopsSet != null)
            {
                int active = 0;
                int main = 0;
                int alt = 0;
                long guideSum = 0;
                for (int i = 0; i < sc.troopsSet.Count; i++)
                {
                    Troop troop = sc.troopsSet[i];
                    if (troop == null || !troop.IsAlive || troop.routePlan == null)
                        continue;
                    TroopRoutePlan plan = troop.routePlan;
                    if (!plan.IsValid)
                        continue;
                    active++;
                    guideSum += plan.guide.Length;
                    if (plan.routeIndex > 0) alt++;
                    else main++;
                }
                stats.activePlans = active;
                stats.activeMain = main;
                stats.activeAlt = alt;
                stats.avgGuideLength = active > 0 ? (double)guideSum / active : 0;
            }
            return stats;
        }

        public static string StatsText
        {
            get
            {
                RoutePlanStats stats = GetStatsCopy();
                return "计划=" + stats.plansCreated
                    + " 沿路=" + stats.planSteps
                    + " 近城=" + stats.approachSteps
                    + " 回退=" + stats.misses
                    + " 切换=" + stats.riskSwitches
                    + " 创建=" + stats.createMs.ToString("F2") + "ms"
                    + " 步均=" + stats.stepAvgMs.ToString("F3") + "ms"
                    + " 在途=" + stats.activePlans
                    + "(主" + stats.activeMain + "/备" + stats.activeAlt + ")"
                    + " 走廊均长=" + stats.avgGuideLength.ToString("F1");
            }
        }

        public static void NoteStepTime(long ticks)
        {
            stepCalls++;
            stepTicksTotal += ticks;
            if (ticks > stepTicksMax)
                stepTicksMax = ticks;
        }

        public static void PrepareTurn(Scenario sc)
        {
            int turn = sc != null && sc.Info != null ? sc.Info.turnCount : 0;
            if (turn != reservedTurn)
            {
                reservedTurn = turn;
                reservedLandings.Clear();
            }
        }

        public static bool IsLandingReserved(Cell cell, Map map)
        {
            if (cell == null || map == null || reservedLandings.Count == 0)
                return false;
            return reservedLandings.Contains(cell.y * map.Width + cell.x);
        }

        public static void ReserveLanding(Cell cell, Map map)
        {
            if (cell == null || map == null)
                return;
            reservedLandings.Add(cell.y * map.Width + cell.x);
        }


        public static void NotePlanStep(bool approach)
        {
            if (approach) approachSteps++;
            else planSteps++;
        }

        public static void NotePlanMiss()
        {
            planMisses++;
        }

        public static void NoteRouteSwitch()
        {
            routeSwitches++;
        }

        public static void ResetStats()
        {
            plansCreated = 0;
            planSteps = 0;
            approachSteps = 0;
            planMisses = 0;
            routeSwitches = 0;
            createMs = 0;
            stepCalls = 0;
            stepTicksTotal = 0;
            stepTicksMax = 0;
            pairCursor.Clear();
            reservedLandings.Clear();
            reservedTurn = int.MinValue;
        }

        /// <summary>
        /// 任务变更时维护路线计划：目标城任务 → 取路线；其他任务 → 释放计划。
        /// 目标没变时保留已有计划（路线已经定下，不再重算）。
        /// </summary>
        public static void OnMissionChanged(Troop troop, MissionType missionType, int targetId)
        {
            if (troop == null)
                return;

            if (troop.IsPlayerControl || !IsRouteMission(missionType))
            {
                troop.routePlan = null;
                return;
            }

            Scenario sc = Scenario.Cur;
            if (sc == null || sc.citySet == null)
            {
                troop.routePlan = null;
                return;
            }

            City target = sc.citySet.Get(targetId);
            if (target == null || target.CenterCell == null)
            {
                troop.routePlan = null;
                return;
            }

            TroopRoutePlan current = troop.routePlan;
            if (current != null
                && current.toCityId == target.Id
                && current.IsValid
                && current.routeVersion == RouteCacheVersion.Current)
                return;     // 目标未变：出门时定下的路线保持不变

            troop.routePlan = Create(troop, target, sc);
        }

        static TroopRoutePlan Create(Troop troop, City target, Scenario sc)
        {
            // 路线缓存尚未就绪时不建计划：宁可本回合退回原有寻路，也不在 AI 帧里临时算全表。
            if (!RouteCache.BuildComplete && !RouteCache.LoadedFromCache)
                return null;

            City fromCity = ResolveFromCity(troop, sc);
            if (fromCity == null || fromCity == target)
                return null;

            long pairKey = ((long)fromCity.Id << 32) | (uint)target.Id;
            int count;
            pairCursor.TryGetValue(pairKey, out count);
            pairCursor[pairKey] = count + 1;
            bool wantAlternate = (count % AlternateEvery) == AlternateEvery - 1;

            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            int[] guide;
            int[] alternate;
            int activeIndex;
            bool built = BuildGuides(fromCity, target, troop.BelongForce, wantAlternate,
                out guide, out alternate, out activeIndex);
            watch.Stop();
            createMs += watch.Elapsed.TotalMilliseconds;

            if (!built)
                return null;

            TroopRoutePlan plan = new TroopRoutePlan();
            plan.fromCityId = fromCity.Id;
            plan.toCityId = target.Id;
            plan.routeIndex = activeIndex;
            plan.guide = guide;
            plan.alternateGuide = alternate;
            plan.routeVersion = RouteCacheVersion.Current;
            plan.InitCursor(troop.cell, sc.Map);
            plan.alternateCursor = alternate != null ? plan.ProjectCursor(troop.cell, alternate, sc.Map) : 0;
            plansCreated++;
            return plan;
        }

        /// <summary>
        /// 同时取主路与备用路两条走廊。
        ///
        /// 原实现只按 3:1 分流取其中一条；R2 需要两条都在手里，
        /// 才能在行军途中只切换、不重算走廊。两条都来自城际缓存，额外成本约 0.05ms/计划。
        /// </summary>
        public static bool BuildGuides(City from, City to, Force self, bool preferAlternate,
            out int[] active, out int[] other, out int activeIndex)
        {
            active = null;
            other = null;
            activeIndex = 0;
            if (from == null || to == null || from == to)
                return false;

            int[] main = CityRouteTable.GetGuide(from, to, self, false, out _);
            bool altUsed;
            int[] alt = CityRouteTable.GetGuide(from, to, self, true, out altUsed);
            bool hasAlt = altUsed && alt != null && alt.Length >= 2 && !SameGuide(main, alt);

            if (preferAlternate && hasAlt)
            {
                active = alt;
                other = main;
                activeIndex = 1;
            }
            else if (main != null && main.Length >= 2)
            {
                active = main;
                other = hasAlt ? alt : null;
                activeIndex = 0;
            }
            else if (hasAlt)
            {
                active = alt;
                activeIndex = 1;
            }
            else
            {
                return false;
            }
            return true;
        }

        static bool SameGuide(int[] a, int[] b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>推断部队的“出发城”：城里 → 本城；野外 → 最近的己方 / 盟友城，退而求其次取最近城。</summary>
        public static City ResolveFromCity(Troop troop, Scenario sc)
        {
            if (troop == null || sc == null)
                return null;
            if (troop.cell != null && troop.cell.building is City inCity)
                return inCity;
            if (troop.cell == null)
                return troop.BelongCity;

            Force self = troop.BelongForce;
            City ownBest = null;
            int ownDistance = int.MaxValue;
            City anyBest = null;
            int anyDistance = int.MaxValue;
            if (sc.citySet != null)
            {
                for (int i = 0; i < sc.citySet.Count; i++)
                {
                    City city = sc.citySet[i];
                    if (city == null || !city.IsAlive || city.CenterCell == null)
                        continue;
                    int distance = troop.cell.Distance(city.CenterCell);
                    if (distance < anyDistance)
                    {
                        anyDistance = distance;
                        anyBest = city;
                    }
                    bool friendly = self != null
                        && (city.BelongForce == self
                            || (city.BelongForce != null && self.IsAlliance(city.BelongForce)));
                    if (friendly && distance < ownDistance)
                    {
                        ownDistance = distance;
                        ownBest = city;
                    }
                }
            }
            return ownBest ?? anyBest ?? troop.BelongCity;
        }

        static bool IsRouteMission(MissionType missionType)
        {
            switch (missionType)
            {
                case MissionType.TroopOccupyCity:
                case MissionType.TroopMovetoCity:
                case MissionType.TroopSupportCity:
                case MissionType.TroopProtectCity:
                    return true;
                default:
                    return false;
            }
        }
    }
}
