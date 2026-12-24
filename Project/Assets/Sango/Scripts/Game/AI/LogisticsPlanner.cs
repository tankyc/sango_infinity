/*
 * 文件名：LogisticsPlanner.cs
 * 描述：资源调度（方案 4.4 / Phase 5）—— 消耗预测 + 需求板 + 运输目标偏置。
 *
 * 现状问题：
 *   · 据点级运输是阈值门禁链，只看"现在够不够"，不预测几回合后是否断粮；
 *   · 后方多城富余不会合并，前线多城缺口不按优先级排队；
 *   · 目标选择只看"邻接敌据点最多"，不看真实缺口。
 *
 * 做法：
 *   · 每回合为每个势力计算一张"需求板"：各城粮草 / 资金 / 兵力的可支撑回合数；
 *   · 缺口越大、越靠前线的城，需求分越高；
 *   · 运输目标选择在原有"邻接敌据点"评分上叠加需求分，使物资格局更贴近真实战况。
 *
 * 说明：需求板只做**偏置**，不改变运输门禁（粮草 / 兵力 / 冷却 / 行动力仍由原逻辑判定）。
 */

using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>资源需求板的一格。</summary>
    public struct LogisticsDemand
    {
        public int CityId;
        /// <summary>综合需求分（0~1，越大越缺）。</summary>
        public float Score;
        /// <summary>粮草可支撑回合数（估算）。</summary>
        public float FoodTurns;
        /// <summary>资金可支撑回合数（估算）。</summary>
        public float GoldTurns;
    }

    /// <summary>资源调度规划器。</summary>
    public static class LogisticsPlanner
    {
        static readonly Dictionary<int, Dictionary<int, LogisticsDemand>> boards =
            new Dictionary<int, Dictionary<int, LogisticsDemand>>(16);

        public static void Clear()
        {
            boards.Clear();
        }

        /// <summary>为势力生成本回合资源需求板。</summary>
        public static void Plan(Force force, Scenario scenario, AIWorldSnapshot snapshot)
        {
            if (force == null || scenario == null)
                return;
            AIConfig cfg = AIConfig.Instance;
            if (cfg == null || !cfg.useLogisticsPlanner)
                return;
            if (snapshot == null)
                snapshot = AIWorldSnapshot.EnsureCurrent(scenario);

            using (AIDiagnostics.Measure(AIDiagPhase.LogisticsPlan))
            {
                Dictionary<int, LogisticsDemand> board;
                if (!boards.TryGetValue(force.Id, out board))
                {
                    board = new Dictionary<int, LogisticsDemand>(32);
                    boards[force.Id] = board;
                }
                board.Clear();

                List<City> cities = snapshot.CitiesOfForce(force.Id);
                if (cities == null)
                    return;

                for (int i = 0; i < cities.Count; i++)
                {
                    City city = cities[i];
                    if (city == null || !city.IsAlive)
                        continue;

                    LogisticsDemand d = new LogisticsDemand();
                    d.CityId = city.Id;
                    d.FoodTurns = EstimateTurns(city.food, EstimateFoodUsePerTurn(city));
                    d.GoldTurns = EstimateTurns(city.gold, EstimateGoldUsePerTurn(city));

                    float score = 0;
                    if (d.FoodTurns < cfg.logisticsFoodLowTurns)
                        score += (cfg.logisticsFoodLowTurns - d.FoodTurns) / cfg.logisticsFoodLowTurns;
                    if (d.GoldTurns < cfg.logisticsGoldLowTurns)
                        score += (cfg.logisticsGoldLowTurns - d.GoldTurns) / cfg.logisticsGoldLowTurns * 0.5f;

                    // 兵力缺口
                    if (city.troopsLimit > 0 && city.troops < city.troopsLimit * 0.5f)
                        score += 0.3f;
                    // 前线加权
                    if (city.IsBorderCity)
                        score += 0.2f;

                    if (score > 0 && !snapshot.IsTransportingTo(city,force) &&
                        (CampaignPlanner.Hold(city,scenario) || CampaignPlanner.Target(city,scenario) > 0))
                        score += .2f;
                    d.Score = score > 1f ? 1f : score;
                    board[city.Id] = d;
                }
            }
        }

        /// <summary>取某城的需求分（0~1）；没有数据返回 0。</summary>
        public static float GetDemandScore(City city)
        {
            if (city == null || city.BelongForce == null)
                return 0;
            Dictionary<int, LogisticsDemand> board;
            if (!boards.TryGetValue(city.BelongForce.Id, out board))
                return 0;
            LogisticsDemand d;
            return board.TryGetValue(city.Id, out d) ? d.Score : 0;
        }

        /// <summary>
        /// 运输目标偏置分：在原评分（邻接敌据点数）上叠加需求分。
        /// </summary>
        public static float GetTransportBias(City city)
        {
            if (city == null || !AIConfig.Instance.useLogisticsPlanner)
                return 0;
            return GetDemandScore(city) * AIConfig.Instance.logisticsDemandBias;
        }

        static float EstimateFoodUsePerTurn(City city)
        {
            // 驻军消耗 + 据点基础消耗。系数用于相对比较，不追求绝对精确。
            float troopUse = city.troops * 0.02f;
            float baseUse = city.IsCity() ? 60f : 20f;
            return troopUse + baseUse;
        }

        static float EstimateGoldUsePerTurn(City city)
        {
            float troopUse = city.troops * 0.01f;
            float baseUse = city.IsCity() ? 40f : 15f;
            return troopUse + baseUse;
        }

        static float EstimateTurns(int stock, float perTurn)
        {
            if (perTurn <= 0.01f)
                return 99f;
            return stock / perTurn;
        }
    }
}
