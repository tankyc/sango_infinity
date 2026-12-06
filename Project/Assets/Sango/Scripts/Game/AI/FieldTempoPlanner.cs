/*
 * 文件名：FieldTempoPlanner.cs
 * 描述：战场节奏调度（行动顺序票据 + 撤退前置 + 器械通道预约）。
 *
 * 解决的问题：
 *   1. 撤退部队必须在同回合其它部队之前行动，否则回城路线会被友军占住；
 *   2. 攻城器械需要射击位 / 关隘通道，站在通道口的待机友军应当先让路；
 *   3. 行动顺序不应只看任务枚举，还要看"本回合真正的战术价值"。
 *
 * 接入点：CorpsAI.AITroops 收集部队之前调用 PrepareCorps（每军团每回合一次）。
 * 它只做两件事：
 *   · 提前执行一次部队的 AIPrepare（原版 unit_update_order），把撤退判定前移；
 *   · 给每支部队算一张本回合的行动票据，供 AITroops 排序使用。
 *
 * 范围边界：
 *   · 只处理非玩家第一军团部队（AI 势力 / 玩家委任军团）；
 *   · 每回合每军团只准备一次（跨帧续跑时直接返回，避免重复改派）；
 *   · 让路只针对"待机 / 守城 / 同目标返城"的占位友军，不打断正在攻城的部队；
 *   · 所有集合均为静态复用，热路径不做全表 LINQ / 闭包分配。
 */

using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>战场节奏调度统计（供测试 / 诊断读取）。</summary>
    public sealed class FieldTempoStats
    {
        public int prepareCalls;
        public int prePrepared;
        public int retreatFirst;
        public int siegeReservations;
        public int yieldOrders;
        /// <summary>通过让路条件筛选、正在寻找落点的占位友军数。</summary>
        public int yieldCandidates;
        /// <summary>因外圈没有可停留格而放弃让路的次数。</summary>
        public int yieldNoCell;

        public void Reset()
        {
            prepareCalls = 0;
            prePrepared = 0;
            retreatFirst = 0;
            siegeReservations = 0;
            yieldOrders = 0;
            yieldCandidates = 0;
            yieldNoCell = 0;
        }

        public FieldTempoStats Clone()
        {
            return (FieldTempoStats)MemberwiseClone();
        }
    }

    /// <summary>战场节奏调度器。</summary>
    public static class FieldTempoPlanner
    {
        // 与 ComboPlanner / CooperationPlanner 保持同一口径（TroopType.kind）
        const int KindMachine = 8;
        const int KindSiegeArtillery = 9;

        /// <summary>票据优先级（越大越先行动）。</summary>
        const int TicketRetreat = 1000;
        const int TicketYield = 900;
        const int TicketControl = 850;
        const int TicketSiege = 800;
        const int TicketStriker = 650;
        const int TicketAssault = 600;
        const int TicketSuppressor = 550;
        const int TicketScreen = 500;
        const int TicketSupplyEscort = 450;
        const int TicketMove = 480;

        static readonly FieldTempoStats stats = new FieldTempoStats();

        public static FieldTempoStats Stats { get { return stats; } }

        public static FieldTempoStats GetStatsCopy()
        {
            return stats.Clone();
        }

        public static void ResetStats()
        {
            stats.Reset();
        }

        /// <summary>部队 Id → 本回合行动票据。只保存本回合数据。</summary>
        static readonly Dictionary<int, int> tickets = new Dictionary<int, int>(128);
        /// <summary>本回合已经由调度器下达"让路"命令的部队。</summary>
        static readonly HashSet<int> yieldOrdered = new HashSet<int>();
        /// <summary>每个军团最近一次准备回合，保证跨帧续跑不重复执行。</summary>
        static readonly Dictionary<int, int> preparedTurn = new Dictionary<int, int>(16);

        static readonly List<Troop> corpsTroops = new List<Troop>(128);
        static readonly List<Cell> ringBuffer = new List<Cell>(32);

        // ---- 螺旋扫描上下文（复用静态委托，避免每次分配闭包） ----
        static Force scanForce;
        static Troop scanEnemy;
        static readonly System.Action<Cell> ScanEnemyAction = ScanEnemyCell;

        static int currentTurn = -1;
        static Scenario cachedScenario;

        /// <summary>剧本切换 / 读档时清空全部运行时状态。</summary>
        public static void Clear()
        {
            tickets.Clear();
            yieldOrdered.Clear();
            preparedTurn.Clear();
            stats.Reset();
            currentTurn = -1;
            cachedScenario = null;
        }

        /// <summary>
        /// 军团级准备：提前判定撤退、计算行动票据、预约器械通道。
        /// 每军团每回合只执行一次；AITroops 跨帧续跑时直接复用已算好的票据。
        /// </summary>
        public static void PrepareCorps(Corps corps, Scenario scenario)
        {
            if (corps == null || scenario == null)
                return;
            AIConfig cfg = AIConfig.Instance;
            if (cfg == null || !cfg.useFieldOrderScheduler)
                return;

            int turn = scenario.TurnCount;
            if (cachedScenario != scenario)
            {
                Clear();
                cachedScenario = scenario;
            }
            if (turn != currentTurn)
            {
                currentTurn = turn;
                tickets.Clear();
                yieldOrdered.Clear();
            }

            int lastTurn;
            if (preparedTurn.TryGetValue(corps.Id, out lastTurn) && lastTurn == turn)
                return;
            preparedTurn[corps.Id] = turn;
            stats.prepareCalls++;

            CollectCorpsTroops(corps, scenario);

            // ① 提前执行 unit_update_order（撤退判定前移），并计算行动票据。
            for (int i = 0; i < corpsTroops.Count; i++)
            {
                Troop t = corpsTroops[i];
                if (!CanSchedule(t))
                    continue;

                if (!t.AIPrepared)
                {
                    // AIPrepare 内部会走 UpdateAIOrder：粮草 / 兵力 / 器械气力不足时
                    // 直接把任务改成 TroopMovetoCity（撤退）。提前到这里，
                    // 后面的排序才能把"刚决定撤退"的部队排到最前。
                    t.AIPrepare(scenario);
                    t.AIPrepared = true;
                    stats.prePrepared++;
                }

                int ticket = ComputeTicket(t, scenario, cfg);
                if (ticket > 0)
                {
                    tickets[t.Id] = ticket;
                    if (ticket >= TicketRetreat)
                        stats.retreatFirst++;
                }
            }

            // ② 器械通道预约：待机友军给攻城器械让路。
            if (cfg.usePassageReservation)
                ReservePassages(corps, scenario, cfg);
        }

        /// <summary>
        /// 取部队本回合的行动票据；没有票据返回 0（调用方回退到原排序键）。
        /// </summary>
        public static int GetSortPriority(Troop troop)
        {
            if (troop == null)
                return 0;
            int ticket;
            return tickets.TryGetValue(troop.Id, out ticket) ? ticket : 0;
        }

        /// <summary>
        /// 是否处于"需要优先撤离"的状态：任务是返城 / 回城，且兵力、粮草或兵力比例偏低。
        /// 供 CooperationPlanner 的掩护撤退复用，口径只在这里维护一份。
        /// </summary>
        public static bool IsRetreating(Troop troop)
        {
            if (troop == null || !troop.IsAlive || troop.IsTransport)
                return false;
            MissionType mission = (MissionType)troop.missionType;
            if (mission != MissionType.TroopMovetoCity && mission != MissionType.TroopReturnCity)
                return false;

            if (troop.troops <= 500)
                return true;
            if (troop.food < troop.PrepeareFoodCost())
                return true;

            AIConfig cfg = AIConfig.Instance;
            float ratio = cfg != null ? cfg.retreatTroopRatio : 0.35f;
            if (ratio < 0.1f) ratio = 0.1f;
            if (ratio > 0.9f) ratio = 0.9f;
            return troop.MaxTroops > 0 && troop.troops < troop.MaxTroops * ratio;
        }

        // ============================ 票据 ============================

        static int ComputeTicket(Troop t, Scenario scenario, AIConfig cfg)
        {
            if (IsRetreating(t))
                return TicketRetreat;
            if (yieldOrdered.Contains(t.Id))
                return TicketYield;
            if (t.IsTransport)
                return TicketSupplyEscort;

            if (IsController(t) && FindEnemyNear(t, 4, scenario) != null)
                return TicketControl;
            if (IsSiege(t))
                return TicketSiege;

            MissionType mission = (MissionType)t.missionType;
            switch (mission)
            {
                case MissionType.TroopDestroyTroop:
                case MissionType.TroopBanishTroop:
                    return TicketStriker;

                case MissionType.TroopOccupyCity:
                case MissionType.TroopHarassCity:
                case MissionType.TroopDestroyBuilding:
                    return TicketAssault;

                case MissionType.TroopBuildBuilding:
                case MissionType.TroopFixBuilding:
                    return TicketSuppressor;

                case MissionType.TroopMovetoCity:
                case MissionType.TroopMovetoCell:
                case MissionType.TroopMovetoBuild:
                case MissionType.TroopReturnCity:
                case MissionType.TroopSupplyTroop:
                case MissionType.TroopAskSupply:
                case MissionType.TroopTransformGoodsToCity:
                    return TicketMove;

                case MissionType.TroopProtectCity:
                case MissionType.TroopProtectBuilding:
                case MissionType.TroopProtectTroop:
                    return TicketScreen;

                default:
                    return 0;
            }
        }

        static bool IsSiege(Troop t)
        {
            TroopType type = t.LandTroopType;
            return type != null && (type.kind == KindMachine || type.kind == KindSiegeArtillery);
        }

        /// <summary>是否携带控制类计略（伪报 / 混乱 / 妖术）。</summary>
        static bool IsController(Troop t)
        {
            if (t.isSilence)
                return false;
            if (HasControlStrategy(t.skills))
                return true;
            return HasControlStrategy(t.StrategySkills);
        }

        static bool HasControlStrategy(List<SkillInstance> skills)
        {
            if (skills == null)
                return false;
            for (int i = 0; i < skills.Count; i++)
            {
                SkillInstance skill = skills[i];
                if (skill == null)
                    continue;
                int st = skill.strategyType;
                if (st == (int)StrategyType.Gihou
                    || st == (int)StrategyType.Kakuran
                    || st == (int)StrategyType.Yojutsu)
                    return true;
            }
            return false;
        }

        // ============================ 通道预约 ============================

        static void ReservePassages(Corps corps, Scenario scenario, AIConfig cfg)
        {
            int yieldCount = 0;
            int maxYield = cfg.passageReservationMax > 0 ? cfg.passageReservationMax : 4;

            for (int i = 0; i < corpsTroops.Count && yieldCount < maxYield; i++)
            {
                Troop siege = corpsTroops[i];
                if (!CanSchedule(siege) || !IsSiege(siege) || IsRetreating(siege))
                    continue;

                City target = ResolveSiegeTarget(siege, scenario, cfg);
                if (target == null || target.CenterCell == null)
                    continue;

                int siegeDistance = siege.cell.Distance(target.CenterCell);
                // 已经在射击位：不再清场，避免把护卫从器械身边赶走。
                if (siegeDistance <= 2)
                    continue;

                stats.siegeReservations++;

                for (int j = 0; j < corpsTroops.Count && yieldCount < maxYield; j++)
                {
                    Troop blocker = corpsTroops[j];
                    if (blocker == siege || !CanSchedule(blocker) || IsSiege(blocker))
                        continue;
                    if (blocker.cell.Distance(target.CenterCell) > cfg.passageYieldRadius)
                        continue;
                    if (blocker.cell.Distance(target.CenterCell) >= siegeDistance)
                        continue;
                    if (!CanYield(blocker, scenario))
                        continue;
                    // 只清"夹在器械与城之间"的占位者；侧翼友军不动。
                    if (blocker.cell.Distance(siege.cell) > 5)
                        continue;

                    stats.yieldCandidates++;
                    Cell dest = FindYieldCell(blocker, siege.cell, target.CenterCell, scenario);
                    if (dest == null)
                    {
                        stats.yieldNoCell++;
                        continue;
                    }

                    // SetMission 不会清 missionParams，先下达 MoveToCell 再写坐标。
                    blocker.SetMission(MissionType.TroopMovetoCell, -1);
                    blocker.missionParams1 = dest.x;
                    blocker.missionParams2 = dest.y;
                    blocker.NeedPrepareMission();

                    yieldOrdered.Add(blocker.Id);
                    tickets[blocker.Id] = TicketYield;
                    yieldCount++;
                    stats.yieldOrders++;
                }
            }
        }

        static City ResolveSiegeTarget(Troop siege, Scenario scenario, AIConfig cfg)
        {
            Force force = siege.BelongForce;
            if (force == null)
                return null;

            City missionCity = scenario.citySet.Get(siege.missionTarget);
            if (missionCity != null && missionCity.IsAlive && missionCity.CenterCell != null
                && missionCity.BelongForce != null && force.IsEnemy(missionCity.BelongForce))
                return missionCity;

            int radius = cfg.siegePassageRadius > 0 ? cfg.siegePassageRadius : 6;
            City best = null;
            int bestDistance = int.MaxValue;
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive || city.CenterCell == null || city.BelongForce == null)
                    continue;
                if (!force.IsEnemy(city.BelongForce))
                    continue;
                int distance = siege.cell.Distance(city.CenterCell);
                if (distance > radius || distance >= bestDistance)
                    continue;
                bestDistance = distance;
                best = city;
            }
            return best;
        }

        /// <summary>该友军是否可以被安全地改派去让路（不打断主动进攻 / 运输 / 撤退）。</summary>
        static bool CanYield(Troop t, Scenario scenario)
        {
            if (IsRetreating(t) || t.IsTransport)
                return false;
            if (FindEnemyNear(t, 2, scenario) != null)
                return false;                   // 贴脸交战，挪开等于白送

            MissionType mission = (MissionType)t.missionType;
            switch (mission)
            {
                case MissionType.None:
                case MissionType.TroopStay:
                case MissionType.TroopProtectCity:
                case MissionType.TroopMovetoCity:
                case MissionType.TroopReturnCity:
                case MissionType.TroopMovetoCell:
                // 城下正在攻城的步兵也属于"占住射击位"的部队：
                // 器械需要贴近时，让它们先退到外圈，再由器械输出。
                case MissionType.TroopOccupyCity:
                case MissionType.TroopDestroyBuilding:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 在目标城外 3 格环上找一格让路点：优先远离器械、其次靠近占位者。
        /// 只接受可停留、无部队、无建筑、且不在敌方 ZOC 的格子。
        /// </summary>
        static Cell FindYieldCell(Troop blocker, Cell siegeCell, Cell cityCenter, Scenario scenario)
        {
            // 依次尝试 3/4/5 环：围城部队往往把 3 环塞满，必须允许退到更外圈。
            for (int radius = 3; radius <= 5; radius++)
            {
                ringBuffer.Clear();
                cityCenter.Ring(radius, ringBuffer);
                Cell best = null;
                int bestSiegeDistance = -1;
                int bestSelfDistance = int.MaxValue;

                for (int i = 0; i < ringBuffer.Count; i++)
                {
                    Cell cell = ringBuffer[i];
                    if (cell == null || !cell.CanStay(blocker))
                        continue;
                    if (scenario.Map.IsZOC(blocker, cell))
                        continue;

                    int siegeDistance = cell.Distance(siegeCell);
                    int selfDistance = cell.Distance(blocker.cell);
                    if (siegeDistance > bestSiegeDistance
                        || (siegeDistance == bestSiegeDistance && selfDistance < bestSelfDistance))
                    {
                        bestSiegeDistance = siegeDistance;
                        bestSelfDistance = selfDistance;
                        best = cell;
                    }
                }
                if (best != null)
                    return best;
            }
            return null;
        }

        // ============================ 小工具 ============================

        static void CollectCorpsTroops(Corps corps, Scenario scenario)
        {
            corpsTroops.Clear();
            Force force = corps.BelongForce;
            if (force == null)
                return;
            for (int i = 0; i < scenario.troopsSet.Count; i++)
            {
                Troop t = scenario.troopsSet[i];
                if (t == null || !t.IsAlive || t.BelongForce != force || t.BelongCorps != corps)
                    continue;
                corpsTroops.Add(t);
                if (corpsTroops.Count >= 128)
                    break;
            }
        }

        static bool CanSchedule(Troop t)
        {
            return t != null && t.IsAlive && !t.ActionOver && !t.IsPlayerControl
                && t.cell != null && !t.isNewEmitted;
        }

        /// <summary>半径内最近的敌军（用于"贴脸不挪窝"与控制器判断）。</summary>
        static Troop FindEnemyNear(Troop self, int radius, Scenario scenario)
        {
            if (self == null || self.cell == null || self.BelongForce == null
                || scenario == null || scenario.Map == null)
                return null;
            scanForce = self.BelongForce;
            scanEnemy = null;
            scenario.Map.SpiralAction(self.cell, radius, ScanEnemyAction);
            return scanEnemy;
        }

        static void ScanEnemyCell(Cell c)
        {
            if (scanEnemy != null || c == null || c.troop == null || scanForce == null)
                return;
            Troop t = c.troop;
            if (t.IsAlive && t.BelongForce != null && scanForce.IsEnemy(t.BelongForce))
                scanEnemy = t;
        }
    }
}
