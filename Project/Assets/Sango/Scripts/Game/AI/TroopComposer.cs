/*
 * 文件名：TroopComposer.cs
 * 描述：出征编队（方案 4.3 / Phase 4）—— 对手建模与兵种克制。
 *
 * 现状问题：
 *   · AIMakeTroop 是贪心：特殊兵优先，否则按主将适性取"适性最高"的兵种；
 *   · 没有对手建模，不预测目标城守军兵种，不做兵种克制与混编约束。
 *
 * 做法：
 *   · 在兵种候选已按兵装 / 兵符 / 器械规则筛好之后，读取目标城的守军与攻方构成，
 *     统计敌军的兵种 kind 分布；
 *   · 对每个候选兵种计算"克制收益 × 主将适性"，取代单纯的适性排序；
 *   · 特殊兵（兵符 / 城市特色）仍优先，不会被普通兵种顶掉。
 *
 * 说明：本类只返回"建议兵种"，真正的创建、兵力裁剪、器械 / 水军约束仍由 AIMakeTroop 原逻辑完成。
 */

using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>编队兵种选择器。</summary>
    public static class TroopComposer
    {
        // 兵种 kind（来自 TroopTypes.json）
        const int KindSword = 1;
        const int KindSpear = 2;
        const int KindHalberd = 3;
        const int KindCrossbow = 4;
        const int KindRide = 5;
        const int KindWater = 6;
        const int KindMachine = 8;
        const int KindSiegeArtillery = 9;

        /// <summary>
        /// 按敌军兵种构成挑选克制兵种。返回 null 表示"不改变原选择"。
        /// </summary>
        public static TroopType ChooseCounterType(City city, List<TroopType> candidates)
        {
            if (city == null || candidates == null || candidates.Count <= 1)
                return null;
            AIConfig cfg = AIConfig.Instance;
            if (cfg == null || !cfg.useTroopComposer)
                return null;

            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return null;

            City target = scenario.citySet.Get(city.TroopMissionTargetId);
            if (target == null || !target.IsAlive || target.BelongForce == city.BelongForce)
                return null;

            AIWorldSnapshot snapshot = AIWorldSnapshot.Current;
            if (snapshot == null || snapshot.Scenario != scenario || snapshot.Turn != scenario.TurnCount)
                snapshot = AIWorldSnapshot.EnsureCurrent(scenario);

            // 【对手画像】只统计目标城所属势力的守军与附近援军，
            // 不再把"正在攻城的己方部队"误算成敌军构成。
            EnemyProfile profile = EnemyProfiler.Estimate(target, snapshot);
            if (profile.Total <= 0)
                return null;

            Person leader = PickLeader(city);
            if (leader == null)
                return null;

            TroopType best = null;
            float bestScore = -1;

            for (int i = 0; i < candidates.Count; i++)
            {
                TroopType type = candidates[i];
                if (type == null)
                    continue;
                int level = Troop.CheckTroopTypeLevel(type, leader);
                if (level <= 0)
                    continue;

                float counter = CalcCounterScore(type.kind, profile);
                float score = (level + 1) * (1f + counter * cfg.troopComposerCounterWeight);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = type;
                }
            }
            return best;
        }

        static Person PickLeader(City city)
        {
            Person best = null;
            int bestAbility = -1;
            List<Person> free = city.freePersons;
            if (free == null)
                return null;
            for (int i = 0; i < free.Count; i++)
            {
                Person person = free[i];
                if (person == null || !person.IsAlive)
                    continue;
                int ability = person.MilitaryAbility;
                if (ability > bestAbility)
                {
                    bestAbility = ability;
                    best = person;
                }
            }
            return best;
        }

        /// <summary>
        /// 克制系数：0 表示无克制关系，0.4~0.6 表示明显克制。
        /// 采用三国战棋通行的枪→骑→戟→枪三角，弩克制枪 / 戟，器械专攻城池。
        /// </summary>
        static float CalcCounterScore(int myKind, EnemyProfile profile)
        {
            if (profile == null || profile.Total <= 0)
                return 0;

            float score = 0;
            switch (myKind)
            {
                case KindSpear: // 枪克骑
                    score += profile.KindRatio(KindRide) * 0.6f;
                    break;
                case KindHalberd: // 戟克枪
                    score += profile.KindRatio(KindSpear) * 0.6f;
                    break;
                case KindRide: // 骑克戟 / 弩
                    score += profile.KindRatio(KindHalberd) * 0.45f;
                    score += profile.KindRatio(KindCrossbow) * 0.45f;
                    break;
                case KindCrossbow: // 弩克枪 / 戟
                    score += profile.KindRatio(KindSpear) * 0.4f;
                    score += profile.KindRatio(KindHalberd) * 0.4f;
                    break;
                case KindMachine:
                case KindSiegeArtillery:
                    // 器械对城防有额外价值（绕开兵种三角）
                    score += 0.35f;
                    break;
                case KindSword:
                    score += 0.05f;
                    break;
                case KindWater:
                    break;
            }
            return score;
        }
    }
}
