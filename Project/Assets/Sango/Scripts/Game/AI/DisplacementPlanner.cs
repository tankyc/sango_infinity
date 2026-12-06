/*
 * 文件名：DisplacementPlanner.cs
 * 描述：位移战法规划（把敌人拉进火区 / 集火圈，或把自己送进有利位置）。
 *
 * 现有位移结算在 SkillInstance.DoOffset：方向 = 施法者当前格 → 目标格，
 * 逐格 CanStay 前进。本类只做"镜像预测"，不重复实现结算：
 *   · 用候选动作的落点 movetoCell 当作施法者执行时的位置；
 *   · 按 offsetAction 的位移类型推导目标 / 施法者的最终落点；
 *   · 落点更有利时给该候选加权（ScaleWeights），最终仍由 PriorityAction 择优。
 *
 * 范围边界：
 *   · 只评估带 offsetAction 且命中敌方部队的候选；
 *   · 随机位移、指定坐标位移不做预测（保持原权重）；
 *   · 不修改世界状态，纯预测；
 *   · 每个部队一次决策只处理少量位移候选，O(k × n) 的代价可忽略。
 */

using System;
using System.Collections.Generic;
using Sango.Tools;

namespace Sango.Core
{
    /// <summary>位移规划统计（测试 / 诊断用）。</summary>
    public sealed class DisplacementStats
    {
        public int candidatesEvaluated;
        public int landingPredicted;
        public int bonusesApplied;

        public void Reset()
        {
            candidatesEvaluated = 0;
            landingPredicted = 0;
            bonusesApplied = 0;
        }

        public DisplacementStats Clone()
        {
            return (DisplacementStats)MemberwiseClone();
        }
    }

    /// <summary>位移战法规划器。</summary>
    public static class DisplacementPlanner
    {
        static readonly DisplacementStats stats = new DisplacementStats();

        public static DisplacementStats Stats { get { return stats; } }

        public static DisplacementStats GetStatsCopy()
        {
            return stats.Clone();
        }

        public static void ResetStats()
        {
            stats.Reset();
        }

        /// <summary>一个待加权的位移候选（用引用精确匹配，避免误伤同技能其它落点）。</summary>
        sealed class DisplacedCandidate
        {
            public SkillInstance skill;
            public Cell move;
            public Cell spell;
            public float factor;
        }

        static readonly List<DisplacedCandidate> candidates = new List<DisplacedCandidate>(8);
        static readonly List<Cell> lineBuffer = new List<Cell>(16);

        // ---- ScaleWeights 的静态匹配上下文（单线程，避免闭包分配） ----
        static SkillInstance activeSkill;
        static Cell activeMove;
        static Cell activeSpell;
        static readonly Predicate<TroopAIUtility.PriorityActionData> PredMatchCandidate = MatchCandidate;

        /// <summary>
        /// 对候选动作应用位移落点加权。
        /// 由 TroopAIUtility.PriorityAction 在协作偏置之后、最终择优之前调用。
        /// </summary>
        public static void ApplyActionBias(Troop self, WeightList<TroopAIUtility.PriorityActionData> list)
        {
            if (self == null || list == null || list.Count == 0)
                return;
            AIConfig cfg = AIConfig.Instance;
            if (cfg == null || !cfg.useDisplacementPlanner)
                return;

            float maxBonus = cfg.displacementMaxBonus;
            if (maxBonus <= 1f)
                return;

            candidates.Clear();
            for (int i = 0; i < list.Count; i++)
            {
                TroopAIUtility.PriorityActionData data = list[i];
                if (data == null || data.skill == null || data.targets == null)
                    continue;
                if (data.skill.offsetAction == null || data.skill.offsetAction.Length < 2)
                    continue;

                Troop target = FindEnemyTroop(self, data.targets);
                if (target == null || target.cell == null)
                    continue;

                Cell castCell = data.movetoCell != null ? data.movetoCell : self.cell;
                if (castCell == null)
                    continue;

                stats.candidatesEvaluated++;

                Cell landing;
                bool targetMoved;
                bool blockedByEnemy;
                if (!TryPredictLanding(data.skill, self, target, castCell, out landing, out targetMoved, out blockedByEnemy))
                    continue;
                if (landing == null)
                    continue;
                stats.landingPredicted++;

                float factor = ScoreLanding(self, target, castCell, landing, targetMoved, blockedByEnemy, cfg);
                if (factor <= 1.001f)
                    continue;
                if (factor > maxBonus)
                    factor = maxBonus;

                candidates.Add(new DisplacedCandidate
                {
                    skill = data.skill,
                    move = data.movetoCell,
                    spell = data.spellCell,
                    factor = factor,
                });
            }

            if (candidates.Count == 0)
                return;

            // 逐候选加权：每个候选的匹配谓词只看引用，因此不会串味。
            for (int i = 0; i < candidates.Count; i++)
            {
                activeSkill = candidates[i].skill;
                activeMove = candidates[i].move;
                activeSpell = candidates[i].spell;
                list.ScaleWeights(PredMatchCandidate, candidates[i].factor, false);
            }
            list.Sort();
            stats.bonusesApplied += candidates.Count;

            activeSkill = null;
            activeMove = null;
            activeSpell = null;
        }

        static bool MatchCandidate(TroopAIUtility.PriorityActionData data)
        {
            if (data == null || data.skill != activeSkill)
                return false;
            return data.movetoCell == activeMove && data.spellCell == activeSpell;
        }

        static Troop FindEnemyTroop(Troop self, SangoObject[] targets)
        {
            for (int i = 0; i < targets.Length; i++)
            {
                Troop t = targets[i] as Troop;
                if (t == null || !t.IsAlive || t.cell == null || t == self)
                    continue;
                if (self.BelongForce != null && t.BelongForce != null
                    && self.BelongForce.IsEnemy(t.BelongForce))
                    return t;
            }
            return null;
        }

        /// <summary>
        /// 镜像 DoOffset 的落点推导。只处理确定性位移类型；
        /// 随机位移 / 指定坐标位移返回 false，保持原权重。
        /// </summary>
        static bool TryPredictLanding(SkillInstance skill, Troop self, Troop target, Cell castCell,
            out Cell landing, out bool targetMoved, out bool blockedByEnemy)
        {
            landing = null;
            targetMoved = false;
            blockedByEnemy = false;

            Cell start = target.cell;
            int dir = castCell.DirectionTo(target.cell);
            int[] offset = skill.offsetAction;

            for (int k = 0; k + 1 < offset.Length; k += 2)
            {
                int type = offset[k];
                int length = Math.Abs(offset[k + 1]);
                if (length <= 0)
                    continue;
                int actualDir = offset[k + 1] < 0 ? dir - 3 : dir;

                switch ((SkillCellOffsetType)type)
                {
                    case SkillCellOffsetType.Target:
                    case SkillCellOffsetType.TargetBlock:
                    {
                        targetMoved = true;
                        landing = WalkLine(start, actualDir, length, target,
                            type == (int)SkillCellOffsetType.TargetBlock, ref blockedByEnemy);
                        return true;
                    }
                    case SkillCellOffsetType.Master:
                    case SkillCellOffsetType.MasterBlock:
                    {
                        targetMoved = false;
                        landing = WalkLine(castCell, actualDir, length, self,
                            type == (int)SkillCellOffsetType.MasterBlock, ref blockedByEnemy);
                        return true;
                    }
                    case SkillCellOffsetType.MasterJustCheckEnd:
                    {
                        // 从最末往回找第一个可停留格：等价于沿直线走到尽头再退。
                        targetMoved = false;
                        landing = WalkLine(castCell, actualDir, length, self, false, ref blockedByEnemy);
                        return landing != null;
                    }
                    case SkillCellOffsetType.Master指定位置:
                    case SkillCellOffsetType.Target指定位置:
                    {
                        if (offset.Length > k + 3)
                        {
                            Cell fixedCell = Scenario.Cur != null
                                ? Scenario.Cur.Map.GetCell(offset[k + 2], offset[k + 3])
                                : null;
                            targetMoved = type == (int)SkillCellOffsetType.Target指定位置;
                            landing = fixedCell;
                            return landing != null;
                        }
                        return false;
                    }
                    default:
                        // 随机位移 / 无位移：不预测
                        return false;
                }
            }
            return false;
        }

        /// <summary>沿方向线逐格前进，遇到不能停留的格就停在前一格。</summary>
        static Cell WalkLine(Cell start, int dir, int length, Troop mover, bool detectBlock, ref bool blockedByEnemy)
        {
            if (start == null)
                return null;
            Cell current = start;
            lineBuffer.Clear();
            start.GetDirectionLine(dir, length, lineBuffer);
            for (int i = 0; i < lineBuffer.Count; i++)
            {
                Cell next = lineBuffer[i];
                if (next == null)
                    break;
                if (!next.CanStay(mover))
                {
                    if (detectBlock && next.troop != null && next.troop.BelongForce != null
                        && mover.BelongForce != null && mover.BelongForce.IsEnemy(next.troop.BelongForce))
                        blockedByEnemy = true;
                    break;
                }
                current = next;
            }
            return current;
        }

        static float ScoreLanding(Troop self, Troop target, Cell castCell, Cell landing,
            bool targetMoved, bool blockedByEnemy, AIConfig cfg)
        {
            float factor = 1f;

            if (targetMoved)
            {
                // ① 拉进 / 推进火区：落点有火或紧邻火焰。
                int fireNear = CountFireNear(landing, 1);
                if (landing.fire != null)
                    factor += 0.4f;
                else if (fireNear > 0)
                    factor += 0.2f;

                // ② 拉进集火圈：落点附近的己方部队越多越划算。
                int friendsNear = CountForceNear(self.BelongForce, landing, 2, self);
                if (friendsNear > 0)
                    factor += Math.Min(0.45f, friendsNear * 0.15f);

                // ③ 推出要道：目标原本贴着据点，落点离据点更远则加分。
                City nearCity = FindNearestCity(landing, 2);
                if (nearCity != null && nearCity.CenterCell != null)
                {
                    int before = target.cell.Distance(nearCity.CenterCell);
                    int after = landing.Distance(nearCity.CenterCell);
                    if (after > before)
                        factor += 0.3f;
                }

                // ④ 推离己方器械：保护攻城器械的射击位。
                Troop siege = FindNearbySiege(self.BelongForce, target.cell, 2);
                if (siege != null && siege.cell != null)
                {
                    int before = target.cell.Distance(siege.cell);
                    int after = landing.Distance(siege.cell);
                    if (after > before)
                        factor += 0.3f;
                }

                // ⑤ 撞击敌军：目标被推到敌军身上，额外伤害。
                if (blockedByEnemy)
                    factor += 0.3f;
            }
            else
            {
                // 施法者自身位移：落点靠近敌军有利，落进火里则降权。
                int enemiesNear = CountEnemyNear(self, landing, 2);
                if (enemiesNear > 0)
                    factor += Math.Min(0.3f, enemiesNear * 0.1f);
                if (landing.fire != null && !self.ignoreFire)
                    factor -= 0.3f;
                if (landing.Distance(target.cell) <= 1)
                    factor += 0.2f;
            }

            if (factor < 1f)
                factor = 1f;
            return factor;
        }

        static int CountFireNear(Cell center, int radius)
        {
            if (center == null)
                return 0;
            int count = 0;
            for (int i = 0; i < 6; i++)
            {
                Cell n = center.GetNeighbor(i);
                if (n != null && n.fire != null)
                    count++;
            }
            return count;
        }

        static int CountForceNear(Force force, Cell center, int radius, Troop exclude)
        {
            if (force == null || center == null || Scenario.Cur == null)
                return 0;
            int count = 0;
            AIWorldSnapshot snap = AIWorldSnapshot.EnsureCurrent(Scenario.Cur);
            if (snap == null)
                return 0;
            List<Troop> all = snap.TroopsOfForce(force.Id);
            if (all == null)
                return 0;
            for (int i = 0; i < all.Count; i++)
            {
                Troop t = all[i];
                if (t == null || t == exclude || !t.IsAlive || t.cell == null)
                    continue;
                if (t.cell.Distance(center) <= radius)
                    count++;
            }
            return count;
        }

        static int CountEnemyNear(Troop self, Cell center, int radius)
        {
            if (self == null || self.BelongForce == null || center == null || Scenario.Cur == null)
                return 0;
            int count = 0;
            for (int i = 0; i < Scenario.Cur.troopsSet.Count; i++)
            {
                Troop t = Scenario.Cur.troopsSet[i];
                if (t == null || !t.IsAlive || t.cell == null || t == self)
                    continue;
                if (t.BelongForce == null || !self.BelongForce.IsEnemy(t.BelongForce))
                    continue;
                if (t.cell.Distance(center) <= radius)
                    count++;
            }
            return count;
        }

        static City FindNearestCity(Cell center, int radius)
        {
            if (center == null || Scenario.Cur == null || Scenario.Cur.citySet == null)
                return null;
            City best = null;
            int bestDistance = int.MaxValue;
            for (int i = 0; i < Scenario.Cur.citySet.Count; i++)
            {
                City city = Scenario.Cur.citySet[i];
                if (city == null || !city.IsAlive || city.CenterCell == null)
                    continue;
                int distance = center.Distance(city.CenterCell);
                if (distance > radius || distance >= bestDistance)
                    continue;
                bestDistance = distance;
                best = city;
            }
            return best;
        }

        static Troop FindNearbySiege(Force force, Cell center, int radius)
        {
            if (force == null || center == null || Scenario.Cur == null)
                return null;
            for (int i = 0; i < Scenario.Cur.troopsSet.Count; i++)
            {
                Troop t = Scenario.Cur.troopsSet[i];
                if (t == null || !t.IsAlive || t.cell == null || t.BelongForce != force)
                    continue;
                TroopType type = t.LandTroopType;
                if (type == null || (type.kind != 8 && type.kind != 9))
                    continue;
                if (t.cell.Distance(center) <= radius)
                    return t;
            }
            return null;
        }
    }
}
