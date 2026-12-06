/*
 * 文件名：StratagemSelector.cs
 * 描述：态势评估（StrategicAssessment）+ 计策选择（StratagemSelector）。
 *
 * 设计目标：让 AI 的协作计划不只是"局部最优动作"，而是能体现一个可解释的意图，
 * 例如"关门捉贼"（围住再打）、"擒贼擒王"（优先打主将）、"趁火打劫"（打火里的敌人）、
 * "釜底抽薪"（截运输队）。计策只输出**目标偏好**，具体动作仍由 PriorityAction 择优。
 *
 * 范围边界：
 *   · 每个协作个体（AI 势力 / 玩家委任军团）每回合评估一次；
 *   · 同时最多保留 stratagemMaxActive 条，同一计策有冷却；
 *   · 只扫描本个体部队半径内的敌军，硬上限 32 个候选；
 *   · 不实现需要战争迷雾 / 外交第三方 / 敌方寻路的计策（见交付文档）。
 */

using System;
using System.Collections.Generic;
using Sango.Tools;

namespace Sango.Core
{
    /// <summary>已落地的计策标识（只列有目标偏好效果的）。</summary>
    public enum StratagemId
    {
        None = 0,
        /// <summary>关门捉贼：对已被合围的敌军集火。</summary>
        GuanMenZhuoZei = 1,
        /// <summary>擒贼擒王：优先攻击敌方高能力主将。</summary>
        QinZeiQinWang = 2,
        /// <summary>趁火打劫：优先攻击处于火焰中的敌军。</summary>
        ChenHuoDaJie = 3,
        /// <summary>混水摸鱼：优先攻击被混乱 / 伪报 / 冰冻的敌军。</summary>
        HunShuiMoYu = 4,
        /// <summary>釜底抽薪：优先截断敌方运输队。</summary>
        FuDiChouXin = 5,
        /// <summary>围魏救赵：优先攻击正在围攻己方城池的敌军。</summary>
        WeiWeiJiuZhao = 6,
        /// <summary>顺手牵羊：优先吃掉残兵。</summary>
        ShunShouQianYang = 7,
    }

    /// <summary>一条生效中的计策偏好。</summary>
    public sealed class StratagemPlan
    {
        public StratagemId Id;
        public int TargetTroopId;
        public int CreatedTurn;
        public int ExpireTurn;
        public float Bias;
        public int Score;
    }

    /// <summary>计策层统计。</summary>
    public sealed class StratagemStats
    {
        public int assessedActors;
        public int assessedEnemies;
        public int plansSelected;
        public int plansExpired;
        public int biasApplications;

        public void Reset()
        {
            assessedActors = 0;
            assessedEnemies = 0;
            plansSelected = 0;
            plansExpired = 0;
            biasApplications = 0;
        }

        public StratagemStats Clone()
        {
            return (StratagemStats)MemberwiseClone();
        }
    }

    sealed class StratagemBoard
    {
        public int LastPlanTurn = -1;
        public readonly List<StratagemPlan> Active = new List<StratagemPlan>(4);
        public readonly Dictionary<StratagemId, int> LastSelectedTurn = new Dictionary<StratagemId, int>();
    }

    /// <summary>态势评估 + 计策选择。</summary>
    public static class StratagemSelector
    {
        static readonly StratagemStats stats = new StratagemStats();
        static readonly Dictionary<long, StratagemBoard> boards = new Dictionary<long, StratagemBoard>(16);

        static readonly List<Troop> ownTroops = new List<Troop>(64);
        static readonly List<Troop> enemyBuffer = new List<Troop>(32);
        static readonly HashSet<int> seenEnemies = new HashSet<int>();
        static readonly List<Cell> ownCityCenters = new List<Cell>(32);

        // ---- 螺旋扫描上下文 ----
        static Force scanForce;
        static int scanEnemyLimit;
        static readonly Action<Cell> ScanEnemyAction = ScanEnemyCell;

        // ---- 偏置上下文 ----
        static int activeTargetId;
        static readonly Predicate<TroopAIUtility.PriorityActionData> PredTargetsStratagem = MatchTargetsStratagem;

        public static StratagemStats Stats { get { return stats; } }

        public static StratagemStats GetStatsCopy()
        {
            return stats.Clone();
        }

        public static void ResetStats()
        {
            stats.Reset();
        }

        public static void Clear()
        {
            boards.Clear();
            stats.Reset();
        }

        /// <summary>为协作个体评估态势并选择本回合计策。</summary>
        public static void Plan(Force force, Corps corps, Scenario scenario, AIWorldSnapshot snapshot)
        {
            if (force == null || scenario == null)
                return;
            AIConfig cfg = AIConfig.Instance;
            if (cfg == null || !cfg.useStratagemSelector)
                return;

            int corpsId = corps != null ? corps.Id : 0;
            long key = CooperationPlanner.ActorKey(force.Id, corpsId);
            StratagemBoard board;
            if (!boards.TryGetValue(key, out board))
            {
                board = new StratagemBoard();
                boards[key] = board;
            }
            if (board.LastPlanTurn == scenario.TurnCount)
                return;
            board.LastPlanTurn = scenario.TurnCount;
            stats.assessedActors++;

            PruneExpired(board, scenario.TurnCount);

            if (board.Active.Count >= cfg.stratagemMaxActive)
                return;

            if (snapshot == null)
                snapshot = AIWorldSnapshot.EnsureCurrent(scenario);
            if (snapshot == null)
                return;

            CollectOwnTroops(force, corps, snapshot);
            if (ownTroops.Count == 0)
                return;

            CollectOwnCityCenters(force, scenario);
            CollectEnemiesNear(force, scenario, cfg);

            // 每个计策只保留得分最高的一个目标；同一目标不重复占多条计策。
            SelectBest(board, scenario, cfg, StratagemId.GuanMenZhuoZei);
            SelectBest(board, scenario, cfg, StratagemId.FuDiChouXin);
            SelectBest(board, scenario, cfg, StratagemId.QinZeiQinWang);
            SelectBest(board, scenario, cfg, StratagemId.WeiWeiJiuZhao);
            SelectBest(board, scenario, cfg, StratagemId.ChenHuoDaJie);
            SelectBest(board, scenario, cfg, StratagemId.HunShuiMoYu);
            SelectBest(board, scenario, cfg, StratagemId.ShunShouQianYang);
        }

        /// <summary>对候选动作应用计策目标偏好。</summary>
        public static void ApplyActionBias(Troop self, WeightList<TroopAIUtility.PriorityActionData> list)
        {
            if (self == null || list == null || list.Count == 0)
                return;
            AIConfig cfg = AIConfig.Instance;
            if (cfg == null || !cfg.useStratagemSelector)
                return;

            StratagemBoard board;
            if (!boards.TryGetValue(CooperationPlanner.ActorKeyOf(self), out board))
                return;
            if (board.Active.Count == 0)
                return;

            bool changed = false;
            for (int i = 0; i < board.Active.Count; i++)
            {
                StratagemPlan plan = board.Active[i];
                if (plan.TargetTroopId <= 0)
                    continue;
                // 先确认候选里真的命中该目标，避免"有计策但无相关候选"时白排一次序。
                if (!HasTarget(list, plan.TargetTroopId))
                    continue;
                activeTargetId = plan.TargetTroopId;
                list.ScaleWeights(PredTargetsStratagem, plan.Bias, false);
                changed = true;
            }
            if (changed)
            {
                list.Sort();
                stats.biasApplications++;
            }
            activeTargetId = 0;
        }

        // ============================ 选择 ============================

        static void SelectBest(StratagemBoard board, Scenario scenario, AIConfig cfg, StratagemId id)
        {
            if (board.Active.Count >= cfg.stratagemMaxActive)
                return;
            if (HasActive(board, id))
                return;

            // 冷却：同一计策在 stratagemCooldownTurns 内不重复入选。
            int lastTurn;
            if (board.LastSelectedTurn.TryGetValue(id, out lastTurn)
                && scenario.TurnCount - lastTurn < cfg.stratagemCooldownTurns)
                return;

            Troop best = null;
            int bestScore = 0;
            for (int i = 0; i < enemyBuffer.Count; i++)
            {
                Troop enemy = enemyBuffer[i];
                if (enemy == null || !enemy.IsAlive || enemy.cell == null)
                    continue;
                if (IsTargetTaken(board, enemy.Id))
                    continue;

                int score = ScoreEnemy(id, enemy);
                if (score <= bestScore)
                    continue;
                bestScore = score;
                best = enemy;
            }

            if (best == null || bestScore <= 0)
                return;

            StratagemPlan plan = new StratagemPlan();
            plan.Id = id;
            plan.TargetTroopId = best.Id;
            plan.CreatedTurn = scenario.TurnCount;
            plan.ExpireTurn = scenario.TurnCount + Math.Max(1, cfg.stratagemHorizonTurns);
            plan.Bias = cfg.stratagemTargetBias > 1f ? cfg.stratagemTargetBias : 1.25f;
            plan.Score = bestScore;
            board.Active.Add(plan);
            board.LastSelectedTurn[id] = scenario.TurnCount;
            stats.plansSelected++;
        }

        static int ScoreEnemy(StratagemId id, Troop enemy)
        {
            switch (id)
            {
                case StratagemId.GuanMenZhuoZei:
                    // 被 3 支以上己方部队围在 4 格内：围歼窗口。
                    return CountOwnNear(enemy.cell, 4) >= 3 ? 100 : 0;

                case StratagemId.FuDiChouXin:
                    return enemy.IsTransport ? 95 : 0;

                case StratagemId.QinZeiQinWang:
                    return enemy.Leader != null && enemy.Leader.MilitaryAbility >= 75 ? 90 : 0;

                case StratagemId.WeiWeiJiuZhao:
                    return IsNearOwnCity(enemy.cell, 3) ? 88 : 0;

                case StratagemId.ChenHuoDaJie:
                    return IsInFire(enemy.cell) ? 85 : 0;

                case StratagemId.HunShuiMoYu:
                    return IsControlled(enemy) ? 80 : 0;

                case StratagemId.ShunShouQianYang:
                    return enemy.troops > 0 && enemy.troops <= 800 ? 70 : 0;

                default:
                    return 0;
            }
        }

        static bool IsControlled(Troop t)
        {
            return t.isChaos || t.isStun || t.isEscape || t.isSilence || t.isFrozen;
        }

        static bool IsInFire(Cell cell)
        {
            if (cell == null)
                return false;
            if (cell.fire != null)
                return true;
            for (int i = 0; i < 6; i++)
            {
                Cell n = cell.GetNeighbor(i);
                if (n != null && n.fire != null)
                    return true;
            }
            return false;
        }

        static bool IsNearOwnCity(Cell cell, int radius)
        {
            for (int i = 0; i < ownCityCenters.Count; i++)
            {
                if (ownCityCenters[i] != null && cell.Distance(ownCityCenters[i]) <= radius)
                    return true;
            }
            return false;
        }

        static int CountOwnNear(Cell center, int radius)
        {
            int count = 0;
            for (int i = 0; i < ownTroops.Count; i++)
            {
                Troop t = ownTroops[i];
                if (t == null || !t.IsAlive || t.cell == null)
                    continue;
                if (t.cell.Distance(center) <= radius)
                    count++;
            }
            return count;
        }

        // ============================ 收集 ============================

        static void CollectOwnTroops(Force force, Corps corps, AIWorldSnapshot snapshot)
        {
            ownTroops.Clear();
            List<Troop> all = snapshot.TroopsOfForce(force.Id);
            if (all == null)
                return;
            int limit = all.Count < 64 ? all.Count : 64;
            for (int i = 0; i < limit; i++)
            {
                Troop t = all[i];
                if (t == null || !t.IsAlive || t.BelongForce != force)
                    continue;
                if (corps != null && t.BelongCorps != corps)
                    continue;
                ownTroops.Add(t);
            }
        }

        static void CollectOwnCityCenters(Force force, Scenario scenario)
        {
            ownCityCenters.Clear();
            if (scenario.citySet == null)
                return;
            for (int i = 0; i < scenario.citySet.Count && ownCityCenters.Count < 32; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive || city.CenterCell == null)
                    continue;
                if (city.BelongForce != force)
                    continue;
                ownCityCenters.Add(city.CenterCell);
            }
        }

        static void CollectEnemiesNear(Force force, Scenario scenario, AIConfig cfg)
        {
            enemyBuffer.Clear();
            seenEnemies.Clear();
            if (scenario.Map == null)
                return;

            scanForce = force;
            scanEnemyLimit = 32;
            int radius = cfg.cooperationScanRadius > 0 ? cfg.cooperationScanRadius : 8;
            for (int i = 0; i < ownTroops.Count && enemyBuffer.Count < scanEnemyLimit; i++)
            {
                Troop t = ownTroops[i];
                if (t == null || t.cell == null)
                    continue;
                scenario.Map.SpiralAction(t.cell, radius, ScanEnemyAction);
            }
            stats.assessedEnemies += enemyBuffer.Count;
        }

        static void ScanEnemyCell(Cell c)
        {
            if (c == null || c.troop == null || enemyBuffer.Count >= scanEnemyLimit)
                return;
            Troop t = c.troop;
            if (t == null || !t.IsAlive || t.BelongForce == null || scanForce == null)
                return;
            if (!scanForce.IsEnemy(t.BelongForce))
                return;
            if (!seenEnemies.Add(t.Id))
                return;
            enemyBuffer.Add(t);
        }

        // ============================ 维护 ============================

        static void PruneExpired(StratagemBoard board, int turn)
        {
            for (int i = board.Active.Count - 1; i >= 0; i--)
            {
                StratagemPlan plan = board.Active[i];
                Troop target = Scenario.Cur != null ? Scenario.Cur.troopsSet.Get(plan.TargetTroopId) : null;
                bool targetGone = target == null || !target.IsAlive;
                if (!targetGone && turn <= plan.ExpireTurn)
                    continue;
                if (!targetGone)
                    stats.plansExpired++;
                board.Active.RemoveAt(i);
            }
        }

        static bool HasActive(StratagemBoard board, StratagemId id)
        {
            for (int i = 0; i < board.Active.Count; i++)
            {
                if (board.Active[i].Id == id)
                    return true;
            }
            return false;
        }

        static bool IsTargetTaken(StratagemBoard board, int troopId)
        {
            for (int i = 0; i < board.Active.Count; i++)
            {
                if (board.Active[i].TargetTroopId == troopId)
                    return true;
            }
            return false;
        }

        static bool HasTarget(WeightList<TroopAIUtility.PriorityActionData> list, int troopId)
        {
            for (int i = 0; i < list.Count; i++)
            {
                TroopAIUtility.PriorityActionData data = list[i];
                if (data == null || data.targets == null)
                    continue;
                for (int j = 0; j < data.targets.Length; j++)
                {
                    Troop t = data.targets[j] as Troop;
                    if (t != null && t.Id == troopId)
                        return true;
                }
            }
            return false;
        }

        static bool MatchTargetsStratagem(TroopAIUtility.PriorityActionData data)
        {
            if (activeTargetId <= 0 || data == null || data.targets == null)
                return false;
            for (int i = 0; i < data.targets.Length; i++)
            {
                Troop t = data.targets[i] as Troop;
                if (t != null && t.Id == activeTargetId)
                    return true;
            }
            return false;
        }
    }
}
