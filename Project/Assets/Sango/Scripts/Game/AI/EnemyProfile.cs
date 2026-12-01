/*
 * 文件名：EnemyProfile.cs
 * 描述：对手画像 EnemyProfile（方案 7.3.1 / 7.7.1）。
 *
 * 作用：在编队与目标选择时，回答"我要打的这座城，守军是什么构成"：
 *   · 城内驻军的兵种分布、平均攻防；
 *   · 目标城附近（默认 6 格）可能回援的援军；
 *   · 用置信度表示情报的可靠程度（有实测守军 → 高；只有邻城推断 → 低）。
 *
 * 关键修正：只统计**目标城所属势力**的部队。此前的实现把"正在攻打该城的部队"
 * 也计入了敌军构成，但那正是自己的攻方部队，会导致克制选择偏向错误方向。
 *
 * 性能：返回共享实例，调用方读完即用；每回合每城估算一次，不产生额外分配。
 */

using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>对手画像（共享实例，调用后立即消费）。</summary>
    public sealed class EnemyProfile
    {
        /// <summary>兵种 kind（1..9）计数。</summary>
        public readonly int[] KindCounts = new int[10];
        public int Total;
        public int AvgAttack;
        public int AvgDefence;
        /// <summary>置信度 0~1：城内实测守军越高。</summary>
        public float Confidence;
        public int CityId;

        public void Reset()
        {
            for (int i = 0; i < KindCounts.Length; i++)
                KindCounts[i] = 0;
            Total = 0;
            AvgAttack = 0;
            AvgDefence = 0;
            Confidence = 0;
            CityId = 0;
        }

        public float KindRatio(int kind)
        {
            if (Total <= 0 || kind < 0 || kind >= KindCounts.Length)
                return 0;
            return (float)KindCounts[kind] / Total;
        }
    }

    /// <summary>对手画像估算器。</summary>
    public static class EnemyProfiler
    {
        static readonly EnemyProfile shared = new EnemyProfile();

        /// <summary>估算目标城的守军画像（共享实例，勿缓存引用）。</summary>
        public static EnemyProfile Estimate(City target, AIWorldSnapshot snapshot)
        {
            shared.Reset();
            if (target == null || !target.IsAlive)
                return shared;
            if (snapshot == null)
                snapshot = AIWorldSnapshot.EnsureCurrent(Scenario.Cur);
            if (snapshot == null)
                return shared;

            shared.CityId = target.Id;
            Force owner = target.BelongForce;

            int attackSum = 0, defenceSum = 0;

            // 1) 城内驻军（最可靠）
            List<Troop> inCity = snapshot.TroopsOfCity(target.Id);
            if (inCity != null)
            {
                for (int i = 0; i < inCity.Count; i++)
                {
                    Troop troop = inCity[i];
                    if (troop == null || !troop.IsAlive)
                        continue;
                    if (owner != null && troop.BelongForce != owner)
                        continue;
                    Accumulate(troop, ref attackSum, ref defenceSum);
                }
            }

            int inCityCount = shared.Total;

            // 2) 附近援军（同属目标城势力，默认 6 格内）
            if (owner != null && target.CenterCell != null)
            {
                List<Troop> ownerTroops = snapshot.TroopsOfForce(owner.Id);
                if (ownerTroops != null)
                {
                    int range = AIConfig.Instance.enemyProfileReinforceRange;
                    for (int i = 0; i < ownerTroops.Count; i++)
                    {
                        Troop troop = ownerTroops[i];
                        if (troop == null || !troop.IsAlive || troop.cell == null)
                            continue;
                        if (troop.BelongCity == target)
                            continue;
                        if (troop.cell.Distance(target.CenterCell) > range)
                            continue;
                        Accumulate(troop, ref attackSum, ref defenceSum);
                    }
                }
            }

            if (shared.Total > 0)
            {
                shared.AvgAttack = attackSum / shared.Total;
                shared.AvgDefence = defenceSum / shared.Total;
            }
            shared.Confidence = shared.Total > 0
                ? (inCityCount > 0 ? 1f : 0.6f)
                : 0f;
            return shared;
        }

        static void Accumulate(Troop troop, ref int attackSum, ref int defenceSum)
        {
            TroopType type = troop.LandTroopType;
            if (type != null)
            {
                int kind = type.kind;
                if (kind >= 0 && kind < shared.KindCounts.Length)
                    shared.KindCounts[kind]++;
            }
            shared.Total++;
            attackSum += troop.Attack;
            defenceSum += troop.Defence;
        }
    }
}
