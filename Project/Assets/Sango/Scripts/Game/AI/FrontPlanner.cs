/*
 * 文件名：FrontPlanner.cs
 * 描述：战役层（L2）战线规划与战役订单（方案 5.1 / 6）。
 *
 * 解决的问题（方案 4.1）：
 *   · 军团与据点各自局部最优，势力整体同时打三个方向或全挤一处；
 *   · 军团长性格只影响据点命令偏置，不决定战线重心；
 *   · 目标切换缺少全局迟滞，战线来回改道。
 *
 * 做法：
 *   · 每回合为每个 AI 势力生成一份 FrontOrder（主攻城、次攻城、每城角色、预备队比例）；
 *   · 据点层（CityAI.DecideAttackTarget）只把它当作**偏好偏置**消费，
 *     真正的候选筛选 / 兵力判定仍沿用原逻辑，保证可回退、不破坏既有验证器；
 *   · 军团长性格 → Doctrine（进取 / 均衡 / 保守），影响进攻门槛与预备队比例。
 */

using System;
using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>据点在战线上的角色。</summary>
    public enum FrontCityRole
    {
        /// <summary>纵深经济城，不主动对外用兵。</summary>
        Rear = 0,
        /// <summary>前线守备城，优先防守与补给。</summary>
        Hold = 1,
        /// <summary>主攻出发城。</summary>
        Assault = 2,
        /// <summary>侧翼支援 / 骚扰城。</summary>
        Support = 3,
    }

    /// <summary>军团长作战风格。</summary>
    public enum CommanderDoctrine
    {
        Aggressive = 0,
        Balanced = 1,
        Defensive = 2,
    }

    /// <summary>
    /// 军团长策略参数集（方案 7.1.5）。由五维 + 性格 + 势力倾向推导，
    /// 供战役订单与目标迟滞消费。
    /// </summary>
    public struct CorpsDoctrine
    {
        /// <summary>进攻倾向 0~100：影响开战门槛与目标权重。</summary>
        public int Aggression;
        /// <summary>风险容忍 0~100：越低越在意威胁图与战损。</summary>
        public int RiskTolerance;
        /// <summary>集中度 0~100：越高越倾向"集中一路"而非多点施压。</summary>
        public int Concentration;
        /// <summary>预备队比例 0~100。</summary>
        public int ReserveRatio;
        /// <summary>轮休 / 目标切换周期（回合）。</summary>
        public int RotationTurns;
        /// <summary>切换目标所需的最小收益增益（百分点）。</summary>
        public int TargetSwitchGain;
    }

    /// <summary>一次战役规划的结果（只读订单）。</summary>
    public sealed class FrontOrder
    {
        public int ForceId;
        public int Turn;
        public int PrimaryTargetCityId;
        public int SecondaryTargetCityId;
        public CommanderDoctrine Doctrine;
        /// <summary>军团长策略参数（方案的 CorpsDoctrine）。</summary>
        public CorpsDoctrine DoctrineParams;

        public readonly Dictionary<int, FrontCityRole> CityRoles = new Dictionary<int, FrontCityRole>(32);

        public FrontCityRole RoleOf(int cityId)
        {
            FrontCityRole role;
            return CityRoles.TryGetValue(cityId, out role) ? role : FrontCityRole.Rear;
        }

        public bool IsPrimaryTarget(int cityId)
        {
            return cityId > 0 && cityId == PrimaryTargetCityId;
        }

        public bool IsSecondaryTarget(int cityId)
        {
            return cityId > 0 && cityId == SecondaryTargetCityId;
        }
    }

    /// <summary>战役层规划器。</summary>
    public static class FrontPlanner
    {
        static readonly Dictionary<int, FrontOrder> orders = new Dictionary<int, FrontOrder>(16);

        // 跨回合目标记忆：cityId → 上次进攻目标 cityId / 回合
        static readonly Dictionary<int, int> lastTargetByCity = new Dictionary<int, int>(64);
        static readonly Dictionary<int, int> lastTargetTurn = new Dictionary<int, int>(64);

        /// <summary>记录某城本回合选定的进攻目标（用于跨回合迟滞）。</summary>
        public static void RememberTarget(int forceId, int cityId, int targetCityId, int turn)
        {
            if (cityId <= 0 || targetCityId <= 0)
                return;
            lastTargetByCity[cityId] = targetCityId;
            lastTargetTurn[cityId] = turn;
        }

        /// <summary>按势力 Id 取战役订单。</summary>
        public static FrontOrder GetOrderByForceId(int forceId)
        {
            FrontOrder order;
            return orders.TryGetValue(forceId, out order) ? order : null;
        }

        /// <summary>
        /// 迟滞偏置：最近若干回合进攻过的目标给予轻微加权，
        /// 让 AI 不会因为每回合重新随机而在两个近似目标之间来回改道。
        /// 记忆窗口与加权幅度由军团长的 RotationTurns / TargetSwitchGain 决定。
        /// </summary>
        public static float GetHysteresisBias(int forceId, int cityId, int targetCityId)
        {
            if (!AIConfig.Instance.useFrontOrderBias)
                return 1f;
            int last;
            if (!lastTargetByCity.TryGetValue(cityId, out last) || last != targetCityId)
                return 1f;
            int turn;
            if (!lastTargetTurn.TryGetValue(cityId, out turn))
                return 1f;
            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return 1f;

            FrontOrder order = GetOrderByForceId(forceId);
            int window = order != null ? order.DoctrineParams.RotationTurns : AIConfig.Instance.frontHysteresisTurns;
            if (window < 1)
                window = 1;
            if (scenario.TurnCount - turn > window)
                return 1f;

            if (order != null)
                return 1f + order.DoctrineParams.TargetSwitchGain / 100f;
            return AIConfig.Instance.frontHysteresisBias;
        }

        /// <summary>取势力本回合的战役订单；没有则返回 null。</summary>
        public static FrontOrder GetOrder(Force force)
        {
            if (force == null)
                return null;
            FrontOrder order;
            return orders.TryGetValue(force.Id, out order) ? order : null;
        }

        /// <summary>清空缓存（回合切换 / 剧本切换）。</summary>
        public static void Clear()
        {
            orders.Clear();
        }

        /// <summary>清空跨回合记忆（剧本切换时必须调用，避免旧 Id 污染）。</summary>
        public static void ClearMemory()
        {
            orders.Clear();
            lastTargetByCity.Clear();
            lastTargetTurn.Clear();
        }

        /// <summary>
        /// 加载阶段预热：选一个已有城池的势力跑一次完整 Plan，然后清空订单与跨回合记忆。
        ///
        /// Plan 是大型方法，Mono 首次调用约 40ms（实测 FrontPlan max 40.85ms，整轮仅一次）。
        /// 预热后首个 AI 帧不再承担这段 JIT；结束后 ClearMemory 保证不留下任何订单状态。
        /// </summary>
        public static void Warmup(Scenario scenario)
        {
            if (scenario == null || scenario.forceSet == null)
                return;

            Force sample = null;
            for (int i = 0; i < scenario.forceSet.Count; i++)
            {
                Force force = scenario.forceSet[i];
                if (force == null || !force.IsAlive)
                    continue;
                if (force.CityList == null || force.CityList.Count == 0)
                    continue;
                sample = force;
                break;
            }
            if (sample == null)
                return;

            try
            {
                AIWorldSnapshot snapshot = AIWorldSnapshot.EnsureCurrent(scenario);
                Plan(sample, scenario, snapshot, true);
                IsPreferredTarget(sample, sample.CityList[0]);
                GetOrder(sample);
            }
            catch (Exception e)
            {
                Sango.Log.Warning("[AI预热] FrontPlanner 预热失败: " + e.Message);
            }
            finally
            {
                ClearMemory();
            }
        }

        /// <summary>为势力生成本回合战役订单。</summary>
        public static FrontOrder Plan(Force force, Scenario scenario, AIWorldSnapshot snapshot, bool warmup = false)
        {
            if (force == null || scenario == null)
                return null;
            if (snapshot == null)
                snapshot = AIWorldSnapshot.EnsureCurrent(scenario);

            using (AIDiagnostics.Measure(AIDiagPhase.FrontPlan))
            {
                FrontOrder order;
                if (!orders.TryGetValue(force.Id, out order))
                {
                    order = new FrontOrder();
                    orders[force.Id] = order;
                }
                order.ForceId = force.Id;
                order.Turn = scenario.TurnCount;
                order.CityRoles.Clear();
                order.PrimaryTargetCityId = 0;
                order.SecondaryTargetCityId = 0;

                List<City> ownCities = snapshot.CitiesOfForce(force.Id);
                if (ownCities == null || ownCities.Count == 0)
                    return order;

                order.Doctrine = ResolveDoctrine(force, scenario);
                order.DoctrineParams = ResolveDoctrineParams(force, scenario, order.Doctrine);
                if (!warmup && CampaignPlanner.Active(force))
                {
                    CampaignPlanner.Plan(force, scenario, ownCities, order);
                    return order;
                }

                // 1) 为每座敌方 / 白城打分：战略价值 ÷ 防御成本 × 距离修正
                City best = null, second = null;
                float bestScore = 0, secondScore = 0;

                for (int i = 0; i < ownCities.Count; i++)
                {
                    City from = ownCities[i];
                    if (from == null || !from.IsAlive || from.NeighborList == null)
                        continue;
                    for (int n = 0; n < from.NeighborList.Count; n++)
                    {
                        City target = from.NeighborList[n];
                        if (target == null || !target.IsAlive || target == from)
                            continue;
                        if (target.BelongForce == force)
                            continue;
                        if (target.BelongForce != null && !force.IsEnemy(target.BelongForce))
                            continue;

                        float score = ScoreTarget(force, from, target, order.DoctrineParams);
                        if (score <= 0)
                            continue;
                        if (score > bestScore)
                        {
                            // 同一个目标城再次得分更高时只会刷新 best，不能把自己设成次攻，
                            // 否则 PrimaryTargetCityId == SecondaryTargetCityId。
                            if (best != null && best.Id != target.Id)
                            {
                                second = best; secondScore = bestScore;
                            }
                            best = target; bestScore = score;
                        }
                        else if (target.Id != best.Id && score > secondScore)
                        {
                            second = target; secondScore = score;
                        }
                    }
                }

                // 兜底：主攻与次攻不能是同一座城
                if (best != null && second != null && second.Id == best.Id)
                    second = null;

                // 保守风格在没有明显优势时不主动开新战线（用策略参数，兼容剧本覆盖）
                if (best != null && order.DoctrineParams.Aggression < 40 && bestScore < 1.0f)
                    best = null;

                // 高集中度：只保留主攻方向，避免多点施压、添油。
                if (order.DoctrineParams.Concentration >= 70)
                    second = null;

                order.PrimaryTargetCityId = best != null ? best.Id : 0;
                order.SecondaryTargetCityId = second != null ? second.Id : 0;

                // 2) 给己方每座城分配角色
                for (int i = 0; i < ownCities.Count; i++)
                {
                    City city = ownCities[i];
                    if (city == null || !city.IsAlive)
                        continue;
                    FrontCityRole role = FrontCityRole.Rear;
                    if (best != null && IsNeighbor(city, best))
                        role = FrontCityRole.Assault;
                    else if (second != null && IsNeighbor(city, second))
                        role = FrontCityRole.Support;
                    else if (IsFrontCity(city))
                        role = FrontCityRole.Hold;
                    else if (city.IsBorderCity)
                        role = FrontCityRole.Support;

                    order.CityRoles[city.Id] = role;
                }

                return order;
            }
        }

        /// <summary>目标城是否为本势力本回合的首选 / 次选进攻方向。</summary>
        public static bool IsPreferredTarget(Force force, City city)
        {
            if (force == null || city == null || !AIConfig.Instance.useFrontOrderBias)
                return false;
            FrontOrder order = GetOrder(force);
            if (order == null)
                return false;
            return order.IsPrimaryTarget(city.Id) || order.IsSecondaryTarget(city.Id);
        }

        /// <summary>
        /// 目标偏置倍率：主攻方向加权，次攻方向轻微加权，非战线方向降权。
        /// 返回 1 表示不改变原有评分。
        /// </summary>
        public static float GetTargetBias(Force force, City city)
        {
            if (force == null || city == null || !AIConfig.Instance.useFrontOrderBias)
                return 1f;
            FrontOrder order = GetOrder(force);
            if (order == null || (order.PrimaryTargetCityId == 0 && order.SecondaryTargetCityId == 0))
                return 1f;
            if (order.IsPrimaryTarget(city.Id))
                return AIConfig.Instance.frontPrimaryTargetBias;
            if (order.IsSecondaryTarget(city.Id))
                return AIConfig.Instance.frontSecondaryTargetBias;
            return AIConfig.Instance.frontOffTargetBias;
        }

        /// <summary>
        /// 出发城角色偏置：主攻出发城更积极、纵深经济城更保守。
        /// 与 <see cref="GetTargetBias"/> 一起构成"战役层决定谁为主、谁为辅"。
        /// </summary>
        public static float GetSourceBias(City city)
        {
            if (city == null || !AIConfig.Instance.useFrontOrderBias)
                return 1f;
            FrontOrder order = GetOrder(city.BelongForce);
            if (order == null || order.CityRoles.Count == 0)
                return 1f;

            // 预备队比例越高，出击越保守。
            float reserveScale = 1f - order.DoctrineParams.ReserveRatio / 400f;
            switch (order.RoleOf(city.Id))
            {
                case FrontCityRole.Assault: return 1.15f * reserveScale;
                case FrontCityRole.Support: return 1.05f * reserveScale;
                case FrontCityRole.Hold: return 0.95f;
                default: return 0.9f;
            }
        }

        static CommanderDoctrine ResolveDoctrine(Force force, Scenario scenario)
        {
            Person commander = FindCommander(force, scenario);
            if (commander == null)
                return CommanderDoctrine.Balanced;

            // PersonalityKind：1 胆小 / 2 冷静 / 3 刚胆 / 4 莽撞
            switch (commander.PersonalityKind)
            {
                case 1: return CommanderDoctrine.Defensive;
                case 4: return CommanderDoctrine.Aggressive;
                case 3: return CommanderDoctrine.Aggressive;
                default: return CommanderDoctrine.Balanced;
            }
        }

        static Person FindCommander(Force force, Scenario scenario)
        {
            if (scenario == null || scenario.corpsSet == null)
                return null;
            for (int i = 0; i < scenario.corpsSet.Count; i++)
            {
                Corps corps = scenario.corpsSet[i];
                if (corps != null && corps.BelongForce == force && corps.mComander != null)
                    return corps.mComander;
            }
            return null;
        }

        /// <summary>由军团长五维 + 性格推导策略参数（方案 7.1.5）。</summary>
        static CorpsDoctrine ResolveDoctrineParams(Force force, Scenario scenario, CommanderDoctrine style)
        {
            CorpsDoctrine d = new CorpsDoctrine();
            Person commander = FindCommander(force, scenario);
            int aggression;
            switch (style)
            {
                case CommanderDoctrine.Aggressive: aggression = 75; break;
                case CommanderDoctrine.Defensive: aggression = 30; break;
                default: aggression = 50; break;
            }

            if (commander != null)
            {
                // 武力高更敢打、智力高更谨慎；性格莽撞额外加权。
                aggression += (commander.Strength - commander.Intelligence) / 8;
                if (commander.PersonalityKind == 4)
                    aggression += 10;
            }

            d.Aggression = Clamp100(aggression);
            d.RiskTolerance = Clamp100(commander != null
                ? 60 + commander.Strength / 6 - commander.Intelligence / 10
                : 50);
            d.Concentration = Clamp100(commander != null
                ? 45 + commander.Command / 5
                : 50);
            d.ReserveRatio = Clamp100(100 - d.Aggression);
            d.RotationTurns = style == CommanderDoctrine.Aggressive ? 4 : 6;
            d.TargetSwitchGain = style == CommanderDoctrine.Defensive ? 18 : 12;
            return d;
        }

        static int Clamp100(int v)
        {
            if (v < 0) return 0;
            if (v > 100) return 100;
            return v;
        }

        /// <summary>目标城战略价值 ÷ 防御成本，再按距离衰减。</summary>
        static float ScoreTarget(Force force, City from, City target, CorpsDoctrine doctrine)
        {
            if (target == null || !target.IsAlive)
                return 0;

            // 【战线图】基础战略价值（经济 / 枢纽 / 州 / 敌方核心 / 城防）。
            float value = FrontGraph.ValueOf(target);
            if (value <= 0)
            {
                // 战线图不可用时的兜底估值
                value = 1f;
                value += target.commerce * 0.004f;
                value += target.agriculture * 0.004f;
                value += target.IsCity() ? 2.5f : 0.5f;
            }
            if (target.IsBorderCity)
                value += 0.8f;
            // 白城优先（低抵抗、直接扩地）
            if (target.BelongForce == null)
                value += 3f;

            float defense = 1f + target.FightPower * 0.002f + target.troops * 0.00005f;
            // 【威胁图】目标城周边敌军控制力越强，攻坚成本越高；风险容忍越低越在意威胁。
            if (target.CenterCell != null)
            {
                float riskScale = 1f + (100 - doctrine.RiskTolerance) / 100f;
                defense += AIThreatMap.ThreatAt(force, target.CenterCell)
                           * AIConfig.Instance.frontThreatDefenseWeight * riskScale;
            }
            float score = value / defense;

            // 进攻倾向：敢打的军团长对同目标给出更高评分，保守者更低。
            score *= 0.8f + doctrine.Aggression / 250f;

            int distance = from.Distance(target);
            // 负数表示不可达：丢弃该候选（返回 0，调用方按"无效目标"跳过），
            // 不能当成 0 距离——那会给完全打不到的目标最高距离权重。
            if (distance < 0)
                return 0;
            if (distance > 0)
            {
                float distWeight = AIConfig.Instance.frontValueDistance / 40f;
                if (distWeight < 0.01f)
                    distWeight = 0.01f;
                score *= 1f / (1f + distance * 0.08f * distWeight);
            }
            return score;
        }

        static bool IsNeighbor(City city, City other)
        {
            if (city == null || other == null || city.NeighborList == null)
                return false;
            if (city.Id == other.Id)
                return true;
            for (int i = 0; i < city.NeighborList.Count; i++)
            {
                if (city.NeighborList[i] == other)
                    return true;
            }
            return false;
        }

        static bool IsFrontCity(City city)
        {
            FrontNode node = FrontGraph.Get(city.Id);
            if (node != null)
                return node.FrontLevel >= 2;
            return city.IsBorderCity;
        }
    }
}
