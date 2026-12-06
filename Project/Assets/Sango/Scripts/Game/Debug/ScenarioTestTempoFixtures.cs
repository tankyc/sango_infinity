/*
 * 文件名：ScenarioTestTempoFixtures.cs
 * 描述：测试专用战术夹具 —— 强制构造"器械让路"与"运输护航"的边界条件。
 *
 * 为什么需要夹具：
 *   常规 120 回合回归中，AI 很少恰好把友军停在城门口等器械，也很少让运输队进入敌军 4 格。
 *   这两条路径虽然实现正确，但自然出现概率低，因此用夹具把棋子摆到指定位置。
 *
 * 约束：
 *   · 只在 ScenarioTestPlan.tempoFixtures = true 时调用；
 *   · 只改 AI 势力部队的坐标 / 兵种 / 任务，不碰玩家第一军团；
 *   · 每回合重摆一次，抵消 AI 上一回合的移动；
 *   · 目标条件一旦被统计到（yieldOrders / supplyEscortPlans > 0），立即停止改动。
 */

using System.Collections.Generic;

namespace Sango.Core
{
    public static class ScenarioTestTempoFixtures
    {
        static readonly List<List<Troop>> groups = new List<List<Troop>>(16);
        static readonly List<Corps> groupCorps = new List<Corps>(16);
        static readonly List<Cell> ring = new List<Cell>(32);

        static Troop yieldSiege;
        static Troop yieldBlocker;
        static Cell yieldSiegeCell;
        static Cell yieldBlockerCell;
        static int yieldCityId;
        static bool yieldDone;

        static Troop escortTransport;
        static Troop escortGuard;
        static Troop escortThreat;
        static Cell escortTransportCell;
        static Cell escortGuardCell;
        static Force escortForce;
        static bool escortDone;

        static int lastTurn = -1;
        static string summary = "";

        public static string Summary { get { return summary; } }
        public static bool YieldTriggered { get { return FieldTempoPlanner.Stats.yieldOrders > 0; } }
        public static bool EscortTriggered { get { return CooperationPlanner.Stats.supplyEscortPlans > 0; } }

        /// <summary>由 ScenarioTestDriver 每帧 / 每回合调用；无操作时只做几次引用判断。</summary>
        public static void Ensure(Scenario scenario)
        {
            if (scenario == null)
                return;

            if (!yieldDone && FieldTempoPlanner.Stats.yieldOrders > 0)
            {
                yieldDone = true;
                yieldSiege = null;
                yieldBlocker = null;
            }
            if (!escortDone && CooperationPlanner.Stats.supplyEscortPlans > 0)
            {
                escortDone = true;
                escortTransport = null;
                escortGuard = null;
                escortThreat = null;
            }

            if (!yieldDone)
                EnsureYield(scenario);
            if (!escortDone)
                EnsureEscort(scenario);

            if (scenario.TurnCount != lastTurn)
            {
                lastTurn = scenario.TurnCount;
                ApplyMissions();
            }
            PinEscortThreat();
            BuildSummary();
        }

        /// <summary>轻量级每帧钩子：只钉住"被护航"的敌军，避免它在自己回合走开。</summary>
        public static void Pin()
        {
            PinEscortThreat();
        }

        // ============================ 器械让路 ============================

        static void EnsureYield(Scenario scenario)
        {
            if (yieldSiege != null && yieldBlocker != null
                && yieldSiege.IsAlive && yieldBlocker.IsAlive
                && yieldSiege.cell == yieldSiegeCell && yieldBlocker.cell == yieldBlockerCell)
                return;

            BuildGroups(scenario);
            for (int g = 0; g < groups.Count; g++)
            {
                List<Troop> troops = groups[g];
                if (troops.Count < 2)
                    continue;
                Force force = troops[0].BelongForce;
                if (force == null || force.IsPlayer)
                    continue;

                for (int c = 0; c < scenario.citySet.Count; c++)
                {
                    City city = scenario.citySet[c];
                    if (city == null || !city.IsAlive || city.CenterCell == null || city.BelongForce == null)
                        continue;
                    if (!force.IsEnemy(city.BelongForce))
                        continue;
                    if (TrySetupYield(scenario, force, city, troops))
                        return;
                }
            }
        }

        static bool TrySetupYield(Scenario scenario, Force force, City city, List<Troop> troops)
        {
            Troop siege = null;
            Troop blocker = null;
            for (int i = 0; i < troops.Count; i++)
            {
                Troop t = troops[i];
                if (t == null || !t.IsAlive || t.cell == null)
                    continue;
                if (siege == null && IsSiege(t))
                    siege = t;
                else if (blocker == null && t != siege && !t.IsTransport)
                    blocker = t;
            }
            if (siege == null)
                siege = troops[0];
            if (blocker == null)
            {
                for (int i = 0; i < troops.Count; i++)
                {
                    Troop t = troops[i];
                    if (t != null && t.IsAlive && t != siege && !t.IsTransport)
                    {
                        blocker = t;
                        break;
                    }
                }
            }
            if (siege == null || blocker == null || siege == blocker)
                return false;

            Cell blockerCell = FindCell(city.CenterCell, 1, 2, blocker, force, true);
            if (blockerCell == null)
                return false;
            Cell siegeCell = FindCell(city.CenterCell, 3, 5, siege, force, false);
            if (siegeCell == null || siegeCell.Distance(blockerCell) > 5)
                return false;

            // 先让占位兵落位，再放器械，避免 CanStay 看到旧占位。
            Teleport(blocker, blockerCell);
            Teleport(siege, siegeCell);

            if (!IsSiege(siege))
                siege.LandTroopType = scenario.GetObject<TroopType>(11);   // 冲车
            if (blocker.IsTransport || blocker.IsMachine)
                blocker.LandTroopType = scenario.GetObject<TroopType>(1);   // 剑兵

            yieldSiege = siege;
            yieldBlocker = blocker;
            yieldSiegeCell = siegeCell;
            yieldBlockerCell = blockerCell;
            yieldCityId = city.Id;
            ApplyYieldMissions();
            Sango.Log.Warning("[测试夹具] 器械让路：城=" + city.Name
                + " 器械=" + siege.Name + " 占位=" + blocker.Name);
            return true;
        }

        static void ApplyYieldMissions()
        {
            if (yieldSiege != null && yieldSiege.IsAlive)
            {
                yieldSiege.missionType = (int)MissionType.TroopOccupyCity;
                yieldSiege.missionTarget = yieldCityId;
                yieldSiege.ActionOver = false;
                yieldSiege.AIPrepared = true;       // 阻止 UpdateAIOrder 改掉夹具任务
                yieldSiege.isNewEmitted = false;
                yieldSiege.NeedPrepareMission();
            }
            if (yieldBlocker != null && yieldBlocker.IsAlive)
            {
                yieldBlocker.missionType = (int)MissionType.TroopStay;
                yieldBlocker.missionTarget = 0;
                yieldBlocker.ActionOver = false;
                yieldBlocker.AIPrepared = true;
                yieldBlocker.isNewEmitted = false;
                yieldBlocker.NeedPrepareMission();
            }
        }

        // ============================ 运输护航 ============================

        static void EnsureEscort(Scenario scenario)
        {
            if (escortTransport != null && escortGuard != null && escortThreat != null
                && escortTransport.IsAlive && escortGuard.IsAlive && escortThreat.IsAlive
                && escortTransport.cell == escortTransportCell && escortGuard.cell == escortGuardCell)
                return;

            BuildGroups(scenario);
            Force yieldForce = yieldSiege != null ? yieldSiege.BelongForce : null;

            for (int g = 0; g < groups.Count; g++)
            {
                List<Troop> troops = groups[g];
                if (troops.Count < 2)
                    continue;
                Force force = troops[0].BelongForce;
                if (force == null || force.IsPlayer || force == yieldForce)
                    continue;

                Troop transport = troops[0];
                Troop guard = null;
                for (int i = 1; i < troops.Count; i++)
                {
                    if (troops[i] != transport)
                    {
                        guard = troops[i];
                        break;
                    }
                }
                if (guard == null)
                    continue;

                for (int e = 0; e < scenario.troopsSet.Count; e++)
                {
                    Troop enemy = scenario.troopsSet[e];
                    if (enemy == null || !enemy.IsAlive || enemy.cell == null
                        || enemy.BelongForce == null || enemy.BelongForce == force)
                        continue;
                    if (!force.IsEnemy(enemy.BelongForce))
                        continue;

                    Cell tCell = FindCell(enemy.cell, 1, 3, transport, force, false);
                    if (tCell == null)
                        continue;
                    Cell gCell = FindCell(tCell, 1, 3, guard, force, false);
                    if (gCell == null || gCell == tCell)
                        continue;

                    Teleport(transport, tCell);
                    Teleport(guard, gCell);
                    transport.LandTroopType = scenario.GetObject<TroopType>(6);   // 运输
                    if (guard.IsTransport || guard.IsMachine)
                        guard.LandTroopType = scenario.GetObject<TroopType>(1);
                    if (guard.MaxTroops > 0)
                        guard.troops = guard.MaxTroops;
                    guard.morale = 90;

                    escortTransport = transport;
                    escortGuard = guard;
                    escortThreat = enemy;
                    escortTransportCell = tCell;
                    escortGuardCell = gCell;
                    escortForce = force;
                    ApplyEscortMissions();
                    Sango.Log.Warning("[测试夹具] 运输护航：运输=" + transport.Name
                        + " 护卫=" + guard.Name + " 威胁=" + enemy.Name);
                    return;
                }
            }
        }

        static void ApplyEscortMissions()
        {
            if (escortTransport != null && escortTransport.IsAlive)
            {
                escortTransport.missionType = (int)MissionType.TroopStay;
                escortTransport.missionTarget = 0;
                escortTransport.ActionOver = true;      // 运输队钉住，等待护航判定
                escortTransport.AIPrepared = true;
                escortTransport.isNewEmitted = false;
                escortTransport.NeedPrepareMission();
            }
            if (escortGuard != null && escortGuard.IsAlive)
            {
                escortGuard.missionType = (int)MissionType.TroopDestroyTroop;
                escortGuard.missionTarget = escortThreat != null ? escortThreat.Id : 0;
                escortGuard.ActionOver = false;
                escortGuard.AIPrepared = true;
                escortGuard.isNewEmitted = false;
                escortGuard.NeedPrepareMission();
            }

            // 其余部队本回合钉住：避免换防 / 控制链 / 截辎重先占满计划槽。
            if (escortForce != null && Scenario.Cur != null)
            {
                for (int i = 0; i < Scenario.Cur.troopsSet.Count; i++)
                {
                    Troop t = Scenario.Cur.troopsSet[i];
                    if (t == null || t.BelongForce != escortForce
                        || t == escortTransport || t == escortGuard)
                        continue;
                    t.ActionOver = true;
                }
            }
        }

        static void PinEscortThreat()
        {
            if (escortThreat != null && escortThreat.IsAlive)
                escortThreat.ActionOver = true;
        }

        static void ApplyMissions()
        {
            if (yieldSiege != null || yieldBlocker != null)
                ApplyYieldMissions();
            if (escortTransport != null || escortGuard != null)
                ApplyEscortMissions();
        }

        // ============================ 工具 ============================

        static void BuildGroups(Scenario scenario)
        {
            groups.Clear();
            groupCorps.Clear();
            for (int i = 0; i < scenario.troopsSet.Count; i++)
            {
                Troop t = scenario.troopsSet[i];
                if (t == null || !t.IsAlive || t.cell == null)
                    continue;
                if (t.BelongForce == null || t.BelongForce.IsPlayer || t.BelongCorps == null)
                    continue;

                int idx = groupCorps.IndexOf(t.BelongCorps);
                if (idx < 0)
                {
                    idx = groupCorps.Count;
                    groupCorps.Add(t.BelongCorps);
                    groups.Add(new List<Troop>(4));
                }
                groups[idx].Add(t);
            }
        }

        /// <summary>
        /// 在圆心指定环带里找一格可停留点。
        /// needNoEnemy=true 时还要求 2 格内没有敌军（让路兵不能贴脸交战）。
        /// </summary>
        static Cell FindCell(Cell center, int minRadius, int maxRadius, Troop mover, Force force, bool needNoEnemy)
        {
            if (center == null)
                return null;
            for (int radius = minRadius; radius <= maxRadius; radius++)
            {
                ring.Clear();
                center.Ring(radius, ring);
                for (int i = 0; i < ring.Count; i++)
                {
                    Cell cell = ring[i];
                    if (cell == null || cell == center || cell.building != null)
                        continue;
                    if (!cell.CanStay(mover))
                        continue;
                    if (needNoEnemy && HasEnemyNear(cell, 2, force))
                        continue;
                    return cell;
                }
            }
            return null;
        }

        static bool HasEnemyNear(Cell center, int radius, Force self)
        {
            if (center == null || self == null || Scenario.Cur == null)
                return false;
            for (int i = 0; i < Scenario.Cur.troopsSet.Count; i++)
            {
                Troop t = Scenario.Cur.troopsSet[i];
                if (t == null || !t.IsAlive || t.cell == null || t.BelongForce == null)
                    continue;
                if (!self.IsEnemy(t.BelongForce))
                    continue;
                if (t.cell.Distance(center) <= radius)
                    return true;
            }
            return false;
        }

        static bool IsSiege(Troop t)
        {
            TroopType type = t.LandTroopType;
            return type != null && (type.kind == 8 || type.kind == 9);
        }

        static void Teleport(Troop troop, Cell dest)
        {
            if (troop == null || dest == null || troop.cell == dest)
                return;
            Cell old = troop.cell;
            if (old != null && old.troop == troop)
                old.troop = null;
            troop.cell = dest;
            dest.troop = troop;
            if (troop.Render != null && troop.Render.MapObject != null)
                troop.Render.MapObject.position = dest.Position;
        }

        static void BuildSummary()
        {
            summary = "yield=" + (yieldDone || yieldSiege != null)
                + "(orders=" + FieldTempoPlanner.Stats.yieldOrders + ")"
                + " escort=" + (escortDone || escortTransport != null)
                + "(plans=" + CooperationPlanner.Stats.supplyEscortPlans + ")";
        }
    }
}
