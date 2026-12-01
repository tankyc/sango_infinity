/*
 * 文件名：ComboPlanner.cs
 * 描述：组合技编排（方案 7.6）—— 把"火球 + 点火"这类部队配合显式建模，
 *       并扩展出集中火力 / 区域控制等可编排协同。
 *
 * 为什么单独一层：
 *   现有的火球链路（BattleSituation.SelectTrapBuildingType →
 *   TroopAIUtility.GetKakeiAssistableUnitCount / GetTrapBuildPosScore）是"临场判定"，
 *   只能在部队真的走到那一步时才生效，缺少跨部队的提前编排与协同偏置。
 *   本层在**战役/战术边界**上把可执行的组合技先识别出来，形成 ComboPlan，
 *   再由 TroopAIUtility 在候选评分阶段做温和偏置 —— 不替换、不破坏原有验证器：
 *     · GetKakeiAssistableUnitCount > 1 仍是火球可建的唯一硬条件；
 *     · IsKakeiAssistable 仍是点火资格的唯一判定；
 *     · 原评分函数（GetTrapBuildPosScore / CalcOpen311TrapScoreByKind）保持原样。
 *
 * 组合类型：
 *   1. FireballTrap：半径 3 内 ≥2 支可点火友军 + 附近有敌军 → 火球 + 点火。
 *   2. Ignite：已有建成火系陷阱，爆炸范围内有敌军，且附近有点火友军 → 立即引爆。
 *   3. FocusFire：同一敌军处于 ≥2 支友军的接战范围内 → 集中火力（豁免溢出降权）。
 *
 * 【actor 分区】计划按 (forceId, corpsId) 分键：电脑势力 = 整个势力（可跨军团），
 * 玩家 = 每个委任军团独立编排，不跨军团统计友军、也不跨军团共享计划。
 */

using System.Collections.Generic;
using Sango.Tools;

namespace Sango.Core
{
    /// <summary>组合技类型。</summary>
    public enum ComboKind
    {
        FireballTrap = 0,
        Ignite = 1,
        FocusFire = 2,
        /// <summary>攻城器械 + 护卫：护卫向器械靠拢并拦截。</summary>
        SiegeEscort = 3,
        /// <summary>连锁火：两处以上火系陷阱同时覆盖敌群。</summary>
        CrossFire = 4,
    }

    /// <summary>一条组合技计划（只读）。</summary>
    public sealed class ComboPlan
    {
        public ComboKind Kind;
        public int ForceId;
        /// <summary>协作个体：0 = 整个势力（电脑），&gt;0 = 玩家委任军团。</summary>
        public int CorpsId;
        /// <summary>编排锚点：火球建址 / 陷阱中心 / 焦点敌军位置。</summary>
        public Cell Anchor;
        public int Radius;
        /// <summary>主执行部队（建陷阱的工程部队 / 点火部队）。0 表示任意。</summary>
        public int BuilderTroopId;
        /// <summary>焦点目标（FocusFire 时为目标部队 Id）。</summary>
        public int FocusTargetId;
        public float Score;
    }

    /// <summary>组合技编排器。</summary>
    public static class ComboPlanner
    {
        const int KindMachine = 8;
        const int KindSiegeArtillery = 9;
        /// <summary>单个 actor 单次规划最多查看的中立陷阱数（防止后期陷阱过多拖慢规划）。</summary>
        const int MaxNeutralTrapScan = 128;

        // actor 键 → 本回合组合技计划。玩家按军团、电脑势力按势力，互不串计划。
        static readonly Dictionary<long, List<ComboPlan>> plans = new Dictionary<long, List<ComboPlan>>(16);
        // actor 键 → 本回合已规划标记（玩家军团命令队列会跨帧多次进入）
        static readonly Dictionary<long, int> planTurn = new Dictionary<long, int>(16);
        // 规划期复用的 actor 部队切片
        static readonly List<Troop> actorTroops = new List<Troop>(64);

        /// <summary>清空缓存（回合切换 / 剧本切换）。保留 List 容量，避免每回合重建。</summary>
        public static void Clear()
        {
            foreach (KeyValuePair<long, List<ComboPlan>> kv in plans)
                kv.Value.Clear();
            planTurn.Clear();
        }

        /// <summary>取势力本回合的组合技计划（电脑势力 = 全势力）。</summary>
        public static List<ComboPlan> GetPlans(Force force)
        {
            if (force == null)
                return null;
            return GetPlans(force.Id, 0);
        }

        /// <summary>取某个协作个体本回合的组合技计划：corps == null 表示整个势力。</summary>
        public static List<ComboPlan> GetPlans(Force force, Corps corps)
        {
            if (force == null)
                return null;
            return GetPlans(force.Id, corps != null ? corps.Id : 0);
        }

        /// <summary>按部队所属协作个体取计划：玩家按军团，电脑势力按势力。</summary>
        public static List<ComboPlan> GetPlans(Troop troop)
        {
            if (troop == null || troop.BelongForce == null)
                return null;
            List<ComboPlan> list;
            return plans.TryGetValue(CooperationPlanner.ActorKeyOf(troop), out list) ? list : null;
        }

        static List<ComboPlan> GetPlans(int forceId, int corpsId)
        {
            List<ComboPlan> list;
            return plans.TryGetValue(CooperationPlanner.ActorKey(forceId, corpsId), out list) ? list : null;
        }

        /// <summary>为势力编排本回合组合技（电脑势力：协调全势力所有军团）。</summary>
        public static void Plan(Force force, Scenario scenario, AIWorldSnapshot snapshot)
        {
            Plan(force, null, scenario, snapshot);
        }

        /// <summary>为指定协作个体编排本回合组合技：corps == null 表示整个势力。</summary>
        public static void Plan(Force force, Corps corps, Scenario scenario, AIWorldSnapshot snapshot)
        {
            if (force == null || scenario == null)
                return;
            AIConfig cfg = AIConfig.Instance;
            if (cfg == null || !cfg.useComboPlanner)
                return;
            if (snapshot == null)
                snapshot = AIWorldSnapshot.EnsureCurrent(scenario);
            if (snapshot == null)
                return;

            int corpsId = corps != null ? corps.Id : 0;
            long key = CooperationPlanner.ActorKey(force.Id, corpsId);

            using (AIDiagnostics.Measure(AIDiagPhase.ComboPlan))
            {
                // 每个 actor 每回合只规划一次（玩家军团命令队列会跨帧多次进入）。
                int lastTurn;
                if (planTurn.TryGetValue(key, out lastTurn) && lastTurn == scenario.TurnCount)
                    return;
                planTurn[key] = scenario.TurnCount;

                List<ComboPlan> list;
                if (!plans.TryGetValue(key, out list))
                {
                    list = new List<ComboPlan>(8);
                    plans[key] = list;
                }
                list.Clear();

                int maxPlans = cfg.comboPlanMaxTargets > 0 ? cfg.comboPlanMaxTargets : 8;
                // 硬上限：组合技计划会在每次候选评分里被遍历，配置再大也不能让热路径退化。
                if (maxPlans > 16) maxPlans = 16;
                List<Troop> troops = CollectActorTroops(force, corps, snapshot);

                CollectFireballPlans(force, corps, troops, list, maxPlans);
                CollectIgnitePlans(force, corps, snapshot, troops, list, maxPlans);
                CollectCrossFirePlans(force, corps, snapshot, list, maxPlans);
                CollectFocusFirePlans(force, corps, troops, list, maxPlans);
                CollectSiegeEscortPlans(force, corps, troops, list, maxPlans);
            }
        }

        /// <summary>收集本 actor 的部队：玩家军团按 BelongCorps 过滤，电脑势力取全势力。</summary>
        static List<Troop> CollectActorTroops(Force force, Corps corps, AIWorldSnapshot snapshot)
        {
            actorTroops.Clear();
            List<Troop> all = snapshot.TroopsOfForce(force.Id);
            if (all == null)
                return actorTroops;
            for (int i = 0; i < all.Count; i++)
            {
                Troop t = all[i];
                if (t == null || !t.IsAlive || t.BelongForce != force)
                    continue;
                if (corps != null && t.BelongCorps != corps)
                    continue;
                actorTroops.Add(t);
            }
            return actorTroops;
        }

        static void CollectFireballPlans(Force force, Corps corps, List<Troop> troops,
            List<ComboPlan> result, int maxPlans)
        {
            if (result.Count >= maxPlans || troops == null)
                return;

            for (int i = 0; i < troops.Count && result.Count < maxPlans; i++)
            {
                Troop troop = troops[i];
                if (troop == null || !troop.IsAlive || troop.ActionOver || troop.IsTransport)
                    continue;
                if (troop.cell == null)
                    continue;
                // 建造力门槛与原版陷阱选型一致（< 200 不建）
                if (TroopAIUtility.CalcBuildPower(troop) < 200)
                    continue;

                // 【一回合建完】协作计划只编排"当回合能建完"的陷阱。
                // 否则会留下半成品：点火手还没到位，敌军路过一回合就能把它拆掉。
                if (!TroopAIUtility.CanBuildTrapInOneTurn(troop, force))
                    continue;

                // 与原版同一口径：统计**除自己外、本 actor 内**可点火友军数。
                // 电脑势力沿用原版螺旋扫描（O(半径²)，与旧行为/开销完全一致）；
                // 玩家军团则只数本军团部队，不能跨军团联动。
                int assistable = corps == null
                    ? TroopAIUtility.GetKakeiAssistableUnitCount(troop, 3, troop.cell)
                    : CountKakeiAssistable(troops, troop, troop.cell, 3);
                if (assistable < 2)
                    continue;
                if (!HasEnemyTroopNear(force, troop.cell, 3))
                    continue;

                ComboPlan plan = new ComboPlan();
                plan.Kind = ComboKind.FireballTrap;
                plan.ForceId = force.Id;
                plan.CorpsId = corps != null ? corps.Id : 0;
                plan.Anchor = troop.cell;
                plan.Radius = 3;
                plan.BuilderTroopId = troop.Id;
                plan.Score = assistable;
                result.Add(plan);
            }
        }

        static void CollectIgnitePlans(Force force, Corps corps, AIWorldSnapshot snapshot,
            List<Troop> troops, List<ComboPlan> result, int maxPlans)
        {
            if (result.Count >= maxPlans)
                return;
            // 【中立陷阱索引】完工陷阱会脱离建造势力（BelongForce = null），
            // 不在 BuildingsOfForce 里；改用快照单独维护的 CompletedNeutralTraps。
            // 陷阱是中立设施，任何 actor 都可以用自己的点火手引爆。
            List<Building> buildings = snapshot.CompletedNeutralTraps;
            if (buildings == null)
                return;
            int scanCount = buildings.Count < MaxNeutralTrapScan ? buildings.Count : MaxNeutralTrapScan;

            for (int i = 0; i < scanCount && result.Count < maxPlans; i++)
            {
                Building building = buildings[i];
                if (building == null || !building.IsAlive || building.BuildingType == null)
                    continue;
                if (!TroopAIUtility.IsCompletedTrap(building))
                    continue;
                if (!IsFireTrapKind((BuildingKindType)building.BuildingType.kind))
                    continue;

                Cell cell = building.CenterCell;
                if (cell == null)
                    continue;

                int radius = GetFireTrapRadius((BuildingKindType)building.BuildingType.kind);
                if (!HasEnemyTroopNear(force, cell, radius))
                    continue;

                Troop igniter = FindAssistableNear(troops, cell, 4);
                if (igniter == null)
                    continue;

                ComboPlan plan = new ComboPlan();
                plan.Kind = ComboKind.Ignite;
                plan.ForceId = force.Id;
                plan.CorpsId = corps != null ? corps.Id : 0;
                plan.Anchor = cell;
                plan.Radius = radius;
                plan.BuilderTroopId = igniter.Id;
                plan.Score = radius;
                result.Add(plan);
            }
        }

        static void CollectFocusFirePlans(Force force, Corps corps, List<Troop> troops,
            List<ComboPlan> result, int maxPlans)
        {
            if (result.Count >= maxPlans || troops == null)
                return;

            for (int i = 0; i < troops.Count && result.Count < maxPlans; i++)
            {
                Troop troop = troops[i];
                if (troop == null || !troop.IsAlive || troop.cell == null)
                    continue;
                MissionType mt = (MissionType)troop.missionType;
                if (mt != MissionType.TroopOccupyCity && mt != MissionType.TroopProtectCity)
                    continue;

                Troop enemy = FindEnemyTroopNear(force, troop.cell, 4);
                if (enemy == null || enemy.cell == null)
                    continue;

                int helpers = CountFriendlyNear(troops, enemy.cell, 4);
                if (helpers < 2)
                    continue;

                ComboPlan plan = new ComboPlan();
                plan.Kind = ComboKind.FocusFire;
                plan.ForceId = force.Id;
                plan.CorpsId = corps != null ? corps.Id : 0;
                plan.Anchor = enemy.cell;
                plan.Radius = 4;
                plan.FocusTargetId = enemy.Id;
                plan.Score = helpers;
                result.Add(plan);

                // 焦点目标豁免"重复目标降权"，让集中火力真正打出去。
                // 必须按 actor 登记：否则一个军团/势力的焦点会污染另一个 actor 的黑板。
                TacticalCoordinator.RegisterComboFocus(force.Id, corps != null ? corps.Id : 0, enemy.Id);
            }
        }

        /// <summary>连锁火：至少两处已建成火系陷阱同时覆盖敌群。</summary>
        static void CollectCrossFirePlans(Force force, Corps corps, AIWorldSnapshot snapshot,
            List<ComboPlan> result, int maxPlans)
        {
            if (result.Count >= maxPlans)
                return;
            List<Building> buildings = snapshot.CompletedNeutralTraps;
            if (buildings == null)
                return;
            int scanCount = buildings.Count < MaxNeutralTrapScan ? buildings.Count : MaxNeutralTrapScan;

            Cell firstAnchor = null;
            int covered = 0;
            int maxRadius = 0;

            for (int i = 0; i < scanCount && covered < 2; i++)
            {
                Building building = buildings[i];
                if (building == null || !building.IsAlive || building.BuildingType == null)
                    continue;
                if (!TroopAIUtility.IsCompletedTrap(building))
                    continue;
                BuildingKindType kind = (BuildingKindType)building.BuildingType.kind;
                if (!IsFireTrapKind(kind))
                    continue;
                Cell cell = building.CenterCell;
                if (cell == null)
                    continue;
                int radius = GetFireTrapRadius(kind);
                if (!HasEnemyTroopNear(force, cell, radius))
                    continue;

                if (firstAnchor == null)
                    firstAnchor = cell;
                covered++;
                if (radius > maxRadius)
                    maxRadius = radius;
            }

            if (covered < 2 || firstAnchor == null)
                return;

            ComboPlan plan = new ComboPlan();
            plan.Kind = ComboKind.CrossFire;
            plan.ForceId = force.Id;
            plan.CorpsId = corps != null ? corps.Id : 0;
            plan.Anchor = firstAnchor;
            plan.Radius = maxRadius;
            plan.Score = covered;
            result.Add(plan);
        }

        /// <summary>攻城器械 + 护卫：器械附近有 ≥1 支友军。</summary>
        static void CollectSiegeEscortPlans(Force force, Corps corps, List<Troop> troops,
            List<ComboPlan> result, int maxPlans)
        {
            if (result.Count >= maxPlans || troops == null)
                return;

            for (int i = 0; i < troops.Count && result.Count < maxPlans; i++)
            {
                Troop troop = troops[i];
                if (troop == null || !troop.IsAlive || troop.cell == null)
                    continue;
                TroopType type = troop.LandTroopType;
                if (type == null || (type.kind != KindMachine && type.kind != KindSiegeArtillery))
                    continue;

                int near = CountFriendlyNear(troops, troop.cell, 2);
                if (near < 2) // 含自己
                    continue;

                ComboPlan plan = new ComboPlan();
                plan.Kind = ComboKind.SiegeEscort;
                plan.ForceId = force.Id;
                plan.CorpsId = corps != null ? corps.Id : 0;
                plan.Anchor = troop.cell;
                plan.Radius = 2;
                plan.BuilderTroopId = troop.Id;
                plan.Score = near - 1;
                result.Add(plan);
            }
        }

        /// <summary>
        /// 该目标是否受组合技计划保护（不参与"重复目标降权"）。
        /// 覆盖：计划焦点目标，以及落在火球 / 连锁火 / 点火爆炸范围内的敌军 ——
        /// 后者是"点火者"与"集火部队"会被 reservation 误伤的关键场景。
        /// 按 self 所属协作个体取计划，不同军团 / 势力之间互不影响。
        /// </summary>
        public static bool IsProtectedTarget(Troop self, Troop target)
        {
            if (self == null || target == null || target.cell == null)
                return false;
            List<ComboPlan> list = GetPlans(self);
            if (list == null || list.Count == 0)
                return false;

            for (int i = 0; i < list.Count; i++)
            {
                ComboPlan plan = list[i];
                if (plan.FocusTargetId > 0 && plan.FocusTargetId == target.Id)
                    return true;
                if (plan.Anchor == null)
                    continue;
                switch (plan.Kind)
                {
                    case ComboKind.FireballTrap:
                    case ComboKind.Ignite:
                    case ComboKind.CrossFire:
                        if (target.cell.Distance(plan.Anchor) <= plan.Radius)
                            return true;
                        break;
                }
            }
            return false;
        }

        /// <summary>
        /// 候选动作偏置：与组合技锚点相关的动作适度加权。
        /// 只在候选评分完成后、择优之前调用一次。
        /// </summary>
        public static void ApplyActionBias(Troop self, WeightList<TroopAIUtility.PriorityActionData> list)
        {
            if (self == null || list == null || list.Count == 0)
                return;
            AIConfig cfg = AIConfig.Instance;
            if (cfg == null || !cfg.useComboPlanner)
                return;
            List<ComboPlan> list2 = GetPlans(self);
            if (list2 == null || list2.Count == 0)
                return;

            float boost = cfg.comboActionBoost;
            if (boost <= 1f)
                return;

            // 【点火优先级】火计技能若落在已建成火系陷阱的爆炸范围内，额外加权 ——
            // 这是"火球 + 点火"组合的第二拍，必须比普通围绕锚点的进攻更容易被选中。
            float fireBoost = cfg.comboFireSkillBoost;
            if (fireBoost > 1f)
            {
                list.ScaleWeights(data =>
                {
                    if (!TroopAIUtility.IsFireSkillInstance(data.skill))
                        return false;
                    Troop target = FirstEnemyTarget(self, data);
                    if (target == null || target.cell == null)
                        return false;
                    for (int i = 0; i < list2.Count; i++)
                    {
                        ComboPlan plan = list2[i];
                        if (plan.Kind != ComboKind.Ignite || plan.Anchor == null)
                            continue;
                        if (target.cell.Distance(plan.Anchor) <= plan.Radius)
                            return true;
                    }
                    return false;
                }, fireBoost, false);
            }

            // 【器械护卫】纯移动候选若正朝攻城器械靠拢，给予加权，让护卫主动贴身。
            list.ScaleWeights(data =>
            {
                if (data.targets != null && data.targets.Length > 0)
                    return false;
                if (data.movetoCell == null)
                    return false;
                for (int i = 0; i < list2.Count; i++)
                {
                    ComboPlan plan = list2[i];
                    if (plan.Kind != ComboKind.SiegeEscort || plan.Anchor == null)
                        continue;
                    if (data.movetoCell.Distance(plan.Anchor) <= plan.Radius)
                        return true;
                }
                return false;
            }, boost, false);

            list.ScaleWeights(data =>
            {
                Troop target = FirstEnemyTarget(self, data);
                if (target == null || target.cell == null)
                    return false;
                for (int i = 0; i < list2.Count; i++)
                {
                    ComboPlan plan = list2[i];
                    if (plan.Anchor == null)
                        continue;
                    if (plan.FocusTargetId > 0)
                    {
                        if (plan.FocusTargetId == target.Id)
                            return true;
                        continue;
                    }
                    if (target.cell.Distance(plan.Anchor) <= plan.Radius)
                        return true;
                }
                return false;
            }, boost);
        }

        static Troop FirstEnemyTarget(Troop self, TroopAIUtility.PriorityActionData data)
        {
            if (data.targets == null)
                return null;
            for (int i = 0; i < data.targets.Length; i++)
            {
                Troop t = data.targets[i] as Troop;
                if (t != null && t.IsAlive && t.BelongForce != self.BelongForce)
                    return t;
            }
            return null;
        }

        static Troop FindAssistableNear(List<Troop> troops, Cell center, int radius)
        {
            if (troops == null)
                return null;
            Troop best = null;
            int bestDist = int.MaxValue;
            for (int i = 0; i < troops.Count; i++)
            {
                Troop t = troops[i];
                if (t == null || !t.IsAlive || t.cell == null)
                    continue;
                // troops 已是本 actor 切片，这里跳过 self 校验即可；force 已由切片保证。
                if (!TroopAIUtility.IsKakeiAssistable(null, t))
                    continue;
                int d = t.cell.Distance(center);
                if (d <= radius && d < bestDist)
                {
                    bestDist = d;
                    best = t;
                }
            }
            return best;
        }

        static bool HasEnemyTroopNear(Force force, Cell center, int radius)
        {
            return FindEnemyTroopNear(force, center, radius) != null;
        }

        static Troop FindEnemyTroopNear(Force force, Cell center, int radius)
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.Map == null || center == null)
                return null;

            Troop found = null;
            scenario.Map.SpiralAction(center, radius, c =>
            {
                if (found != null || c == null || c.troop == null)
                    return;
                Troop t = c.troop;
                if (t.IsAlive && t.BelongForce != null && force.IsEnemy(t.BelongForce))
                    found = t;
            });
            return found;
        }

        static int CountFriendlyNear(List<Troop> troops, Cell center, int radius)
        {
            if (troops == null)
                return 0;
            int count = 0;
            for (int i = 0; i < troops.Count; i++)
            {
                Troop t = troops[i];
                if (t == null || !t.IsAlive || t.cell == null)
                    continue;
                if (t.cell.Distance(center) <= radius)
                    count++;
            }
            return count;
        }

        /// <summary>
        /// 统计**本 actor 内**可点火友军数（不跨军团）。
        /// 口径与原版 get_kakei_assistable_unit_count 一致：排除自己、同伴范围、IsKakeiAssistable。
        /// </summary>
        static int CountKakeiAssistable(List<Troop> troops, Troop builder, Cell center, int radius)
        {
            if (troops == null || center == null)
                return 0;
            int count = 0;
            for (int i = 0; i < troops.Count; i++)
            {
                Troop t = troops[i];
                if (t == null || t == builder || !t.IsAlive || t.cell == null)
                    continue;
                if (t.cell.Distance(center) > radius)
                    continue;
                if (!TroopAIUtility.IsKakeiAssistable(builder, t))
                    continue;
                count++;
            }
            return count;
        }

        static bool IsFireTrapKind(BuildingKindType kind)
        {
            switch (kind)
            {
                case BuildingKindType.Fire:
                case BuildingKindType.FireShip:
                case BuildingKindType.HellFire:
                case BuildingKindType.Inferno:
                case BuildingKindType.FireBall:
                case BuildingKindType.HellFireBall:
                case BuildingKindType.InfernoBall:
                    return true;
                default:
                    return false;
            }
        }

        static int GetFireTrapRadius(BuildingKindType kind)
        {
            switch (kind)
            {
                case BuildingKindType.Fire:
                case BuildingKindType.FireShip: return 1;
                case BuildingKindType.HellFire:
                case BuildingKindType.Inferno: return 2;
                case BuildingKindType.FireBall: return 3;
                case BuildingKindType.HellFireBall: return 5;
                case BuildingKindType.InfernoBall: return 4;
                default: return 2;
            }
        }
    }
}
