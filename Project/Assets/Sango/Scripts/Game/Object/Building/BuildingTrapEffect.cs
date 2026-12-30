using System;
using System.Collections.Generic;
using Sango.Render;

namespace Sango.Core
{
    /// <summary>
    /// 陷阱爆发效果。
    ///
    /// 【触发时机】命中即爆：由 <see cref="Building.OnHit"/> 在耐久扣减前调用，
    /// 非攻击性销毁（势力灭亡清场、中立化、未完工拆除）走 OnFall，不引爆。
    ///
    ///   · 被引爆的陷阱只点燃自己那一格，并向外扩散（火种周围一圈 / 火球沿直线滚）；
    ///   · 扩散到的每一格：点燃 + 对上面的部队 / 建筑造成「陷阱爆炸 + 火焰」即时伤害；
    ///   · 若扩散格上还有另一个已完成陷阱，则它连锁引爆（销毁并继续扩散）。
    /// 详见 <see cref="TrapChain"/>。
    ///
    /// 【覆盖的设施】
    ///   · 火种 / 火焰种 / 火球 / 火焰球 / 业火球 / 业火种（canFire）→ 连锁引爆
    ///   · 火船 → 同上，但只在水面生效（被拖上岸不烧）
    ///   · 落石 → 沿"攻击者 → 陷阱"方向滚出线状伤害
    ///   · 堤防 / 浅滩 → 纯地形效果，不爆发
    ///
    /// 【归属】陷阱建成后是中立的（见 Building.OnCompleted），爆发同样不分敌我。
    /// </summary>
    public static class BuildingTrapEffect
    {
        // ==================== 特技 / 科技 Id ====================
        /// <summary>「火神」（Features.json Id 63）</summary>
        const int FeatureId_Kashin = 63;
        /// <summary>「藤甲」（Features.json Id 32）</summary>
        const int FeatureId_Toukou = 32;
        /// <summary>「踏破」（Features.json Id 7，陷阱伤害 ×0.1）</summary>
        const int FeatureId_Touha = 7;
        /// <summary>「炼成炸药」（Techniques.json Id 32，火系 +300/+100）</summary>
        const int TechId_Bakuyakurensei = 32;

        internal static bool IsFireTrap(Building b) => CanTrigger(b) &&
            (BuildingKindType)b.BuildingType.kind is BuildingKindType.Fire or BuildingKindType.HellFire
                or BuildingKindType.Inferno or BuildingKindType.FireShip or BuildingKindType.FireBall
                or BuildingKindType.HellFireBall or BuildingKindType.InfernoBall;

        // The synchronous destruction listener and generic hit sounds would
        // otherwise run once here and again in the detonation performance.
        [ThreadStatic] static BuildingBase damagedFacility;
        internal static bool IsChainHit(BuildingBase building) =>
            building != null && ReferenceEquals(damagedFacility, building);

        /// <summary>
        /// BFS 连锁引爆的节点：记录「当前格」「来源格」「引爆它的陷阱类型」。
        /// </summary>
        class TrapNode
        {
            public Cell cell;
            public Cell srcCell;
            public BuildingKindType kind;
        }

        /// <summary>
        /// 该设施是否为可爆发的陷阱。供 <see cref="Building.OnHit"/> 预判，
        /// 避免每次挨打都进一遍完整流程。
        /// </summary>
        public static bool CanTrigger(Building building)
        {
            if (building == null || !building.isComplate)
                return false;

            BuildingType type = building.BuildingType;
            if (type == null || !type.IsExplosive)
                return false;

            // 堤防是陷阱类型里的例外：只挡水，不爆炸
            if (type.kind == (int)BuildingKindType.Levee)
                return false;

            // 浅滩是纯地形障碍，没有爆发效果
            if (type.kind == (int)BuildingKindType.Sandbar)
                return false;

            return true;
        }

        /// <summary>
        /// 结算陷阱爆发。
        /// </summary>
        /// <param name="building">陷阱（调用时其 CenterCell / BuildingType 必须仍有效）</param>
        /// <param name="atk">引爆者（攻击部队，或引燃它的火焰），用于确定落石 / 火球滚动方向</param>
        public static void Trigger(Building building, SangoObject atk)
        {
            if (!CanTrigger(building))
                return;

            BuildingType type = building.BuildingType;
            Cell center = building.CenterCell;
            if (center == null)
                return;

            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return;

            BuildingKindType kind = (BuildingKindType)type.kind;

            // 【链路日志 ④】陷阱引爆 —— 记录"谁点的火、炸的是哪座陷阱"，
            // 这是「出征带金 → 前线建陷阱 → 高智部队火计点火」链路的终点。
            if (kind != BuildingKindType.Rockfall)
            {
                // 【统一解析】引爆者可能是 Troop，也可能是 SkillInstance（战法点爆陷阱）
                Troop fireTroop = atk?.AsTroop();
                string who = fireTroop != null
                    ? $"{fireTroop.BelongForce?.Name}的[{fireTroop.Name}]"
                    : (atk != null ? atk.Name : "火焰");
                Sango.Log.Info($"*陷阱[{building.Name}] 被{who}引爆");
            }

            // 落石：方向性滚动伤害
            if (kind == BuildingKindType.Rockfall)
            {
                if (atk?.AsTroop()?.IsPlayerControl == true && building.Render?.IsEffectVisible() == true)
                    San11.San11Sound.Play(San11.San11Sound.TrapCutIn(kind));
                TriggerRockfall(building, atk, center, type);
                return;
            }

            // ---- 火船：只在水面生效（对齐 BuildingType.CanBuildToHere 的水面约束）----
            if (kind == BuildingKindType.FireShip && !center.IsWater)
            {
                Sango.Log.Info($"*陷阱[{building.Name}] 不在水面，未点燃");
                return;
            }

            // ---- 其它火系陷阱：连锁引爆 ----
            TrapChain(building, atk, center, kind);
        }

        #region 连锁引爆（trap_anim / trap_next / fireball_trap_anim）

        /// <summary>
        /// 连锁引爆主流程
        /// trap_anim用 list 做 BFS
        ///   trap_next对每个节点「点燃 + 即时伤害 + 陷阱连锁」
        ///   fireball_trap_anim火球沿直线滚。
        ///
        /// 本方法用「队列 + visited」等价复现 list 的 BFS。
        /// 注意：第一个陷阱（被直接命中的那个）由 <see cref="Building.OnHit"/> 返回 true、
        /// ChangeDurability 置耐久为 0 销毁，因此这里只对它做「点燃 + 扩散」，不再二次销毁。
        /// </summary>
        static void TrapChain(Building firstTrap, SangoObject atk, Cell firstCell, BuildingKindType firstKind)
        {
            // 【统一解析】战法点爆时 atk 是 SkillInstance，必须经 master 拿到施法部队，
            // 否则 srcCell 为 null，火球不滚、落石退化成圆形范围。
            Troop attacker = atk?.AsTroop();
            Scenario scenario = Scenario.Cur;

            bool originVisible = firstTrap.Render?.IsEffectVisible() == true;
            // 597FE2 checks both cells. The persistent flame model is a
            // display preference, independent of trap activation and impacts.
            var presenter = attacker ?? FireDamageEvent.IgnitionPresenter(atk, firstTrap);
            bool presenterVisible = presenter?.Render?.IsEffectVisible() == true;
            bool opening = presenter?.IsPlayerControl == true &&
                (originVisible || presenterVisible) &&
                FogIntel.IsWorldPosVisible(firstCell.Position);
            var show = new FireTrapEvent(firstKind, firstCell.Position, opening ? presenter.Leader : null,
                unchecked((uint)(firstCell.x | firstCell.y << 16)), presenterVisible);

            Queue<TrapNode> queue = new Queue<TrapNode>();
            HashSet<Cell> visited = new HashSet<Cell>();

            // 命中目标数
            int hitCount = 0;

            // 火球 / 落石需要"来源方向"：来源格 → 陷阱格
            Cell srcCell = ResolveSourceCell(atk, firstCell);

            visited.Add(firstCell);

            // 第一个陷阱格点燃
            if (!firstCell.IsWater || firstCell.troop != null)
                IgniteCell(firstCell, scenario, show);

            // 从第一个陷阱向外扩散
            SpreadChain(queue, firstCell, srcCell, firstKind, originVisible, show);
            // Reserve the queue position before damage can enqueue secondary events.
            bool queued = show.HasWork;
            if (queued) RenderEvent.Instance.Add(show);

            while (queue.Count > 0)
            {
                TrapNode node = queue.Dequeue();
                Cell cell = node.cell;
                if (cell == null || !visited.Add(cell))
                    continue;

                // 点燃（水面且无部队不点）
                if (!cell.IsWater || cell.troop != null)
                    IgniteCell(cell, scenario, show);

                Troop troop = cell.troop;
                Building building = cell.building as Building;

                if (troop != null && troop.IsAlive)
                {
                    // 扩散格上的部队：陷阱爆炸 + 火焰 即时伤害
                    if (ApplyTroopDamage(node.kind, attacker, troop, atk, show))
                        hitCount++;
                }
                else if (building != null && CanTrigger(building))
                {
                    // 扩散格上是另一个已完成陷阱 → 连锁：销毁它并继续扩散。
                    // 直接 OnFall 而非走 ChangeDurability，避免再次触发 OnHit 造成无限递归；
                    // 手动置 0 对齐 ChangeDurability 的销毁前置（耐久归零 → OnFall）。
                    BuildingKindType kind = (BuildingKindType)building.BuildingType.kind;
                    bool visible = building.Render?.IsEffectVisible() == true;
                    building.durability = 0;
                    building.OnFall(atk);
                    SpreadChain(queue, cell, node.srcCell, kind, visible, show);
                }
                else if (building != null)
                {
                    // 扩散格上是非陷阱建筑 → 陷阱爆炸 + 火焰 即时扣耐久
                    if (ApplyBuildingDamage(node.kind, attacker, building, atk, show))
                        hitCount++;
                }
            }

            // 引爆者的战果结算
            GainTrapperExp(attacker, CombatExpEvent.TrapAttack, hitCount);
            if (show.HasWork)
            {
                show.StageFires();
                if (!queued) RenderEvent.Instance.Add(show);
            }
        }

        /// <summary>
        /// 按陷阱类型向外扩散，对齐 trap_next 的连锁分支
        ///   火种 / 火船       → 半径 1（MapRangeIterator 1,1）
        ///   火焰种 / 业火种   → 半径 2（MapRangeIterator 1,2）
        ///   火球             → 直线 3
        ///   火焰球           → 直线 5
        ///   业火球           → 直线 4（可穿内政 / 军事设施）
        /// </summary>
        static void SpreadChain(Queue<TrapNode> queue, Cell cell, Cell srcCell, BuildingKindType kind, bool visible,
            FireTrapEvent show)
        {
            if (visible) show.Explosion(kind, cell.Position);
            switch (kind)
            {
                case BuildingKindType.Fire:
                case BuildingKindType.FireShip:
                    cell.Spiral(1, n =>
                    {
                        if (CanSpreadTo(n))
                            queue.Enqueue(new TrapNode { cell = n, srcCell = cell, kind = kind });
                    });
                    break;

                case BuildingKindType.HellFire:
                case BuildingKindType.Inferno:
                    cell.Spiral(2, n =>
                    {
                        if (CanSpreadTo(n))
                            queue.Enqueue(new TrapNode { cell = n, srcCell = cell, kind = kind });
                    });
                    break;

                case BuildingKindType.FireBall:
                    FireballChain(queue, cell, srcCell, 3, kind, show);
                    break;

                case BuildingKindType.HellFireBall:
                    FireballChain(queue, cell, srcCell, 5, kind, show);
                    break;

                case BuildingKindType.InfernoBall:
                    FireballChain(queue, cell, srcCell, 4, kind, show);
                    break;
            }
        }

        /// <summary>
        /// 火球沿直线滚，对齐 fireball_trap_anim。
        /// 方向 = 来源格 → 当前陷阱格（calc_dir(src_pos, pos)），火球朝该方向继续滚 distance 格。
        /// 遇不可通行地形停；遇非陷阱建筑停（据点在业火球里也停；业火球不因内政/军事设施停）。
        /// </summary>
        static void FireballChain(Queue<TrapNode> queue, Cell cell, Cell srcCell, int distance, BuildingKindType kind,
            FireTrapEvent show)
        {
            int dir = srcCell != null ? srcCell.DirectionTo(cell) : -1;
            if (dir < 0)
                return;

            Cell pos = cell;
            Cell first = null, previous = null, last = null;
            bool pathVisible = false;
            var camera = UnityEngine.Camera.main;
            int before = queue.Count;
            for (int i = 0; i < distance; i++)
            {
                Cell next = pos.GetNeighbor(dir);
                if (next == null)
                    break;

                TerrainType terrain = next.TerrainType;
                if (terrain == null || !terrain.moveable)
                    break;                                  // 不可通行地形停

                queue.Enqueue(new TrapNode { cell = next, srcCell = pos, kind = kind });
                // 59673D tests the traversed cells, excluding the origin.
                pathVisible |= FireTrapEvent.InView(next.Position, camera);
                first ??= next;
                previous = pos;
                last = next;

                if (next.building != null)
                {
                    BuildingBase b = next.building;
                    if (!b.BuildingType.IsExplosive)
                    {
                        if (b.IsCityBase())
                            break;                          // 据点中断
                        if (kind != BuildingKindType.InfernoBall)
                            break;                          // 业火球不因内政/军事设施中断
                    }
                }
                pos = next;
            }
            // Include the blocking building that was enqueued before the break.
            int count = queue.Count - before;
            if (pathVisible && count > 1)
                show.Flight(kind, count, cell.Position, first.Position, previous.Position, last.Position);
        }

        /// <summary>
        /// 是否应向该格扩散，对齐 add_trapped
        /// 「格子非空（有部队 / 建筑）或地形可引燃」。
        /// </summary>
        static bool CanSpreadTo(Cell cell)
        {
            if (cell == null)
                return false;
            if (cell.troop != null || cell.building != null)
                return true;

            TerrainType terrain = cell.TerrainType;
            if (terrain == null || terrain.isWater)
                return false;
            return terrain.fireRate > 0;
        }

        #endregion

        #region 伤害计算（calc_trap_damage / calc_fire_damage）

        /// <summary>
        /// 陷阱爆炸伤害，对齐 calc_trap_damage。
        /// </summary>
        /// <param name="kind">陷阱类型</param>
        /// <param name="attacker">引爆部队（可为 null，火焰引燃时无部队）</param>
        /// <param name="targetTroop">目标部队（null 表示目标是建筑）</param>
        static int CalcTrapDamage(BuildingKindType kind, Troop attacker, Troop targetTroop)
        {
            bool isUnit = targetTroop != null;
            int n;

            if (isUnit)
            {
                switch (kind)
                {
                    case BuildingKindType.Fire:
                    case BuildingKindType.FireBall:
                        n = 300 + RandInt(100) + 50;
                        break;
                    case BuildingKindType.HellFire:
                        n = 400 + RandInt(200) + 50;
                        break;
                    case BuildingKindType.HellFireBall:
                    case BuildingKindType.FireShip:
                        n = 400 + RandInt(100) + 50;
                        break;
                    case BuildingKindType.InfernoBall:
                    case BuildingKindType.Inferno:
                        n = 500 + RandInt(200) + 50;
                        break;
                    case BuildingKindType.Rockfall:
                        n = 1500 + RandInt(500) + 50;
                        break;
                    default:
                        n = 50;
                        break;
                }
            }
            else
            {
                switch (kind)
                {
                    case BuildingKindType.Fire:
                        n = 100 + RandInt(100) + 50;
                        break;
                    case BuildingKindType.HellFire:
                    case BuildingKindType.FireBall:
                    case BuildingKindType.FireShip:
                        n = 200 + RandInt(100) + 50;
                        break;
                    case BuildingKindType.HellFireBall:
                    case BuildingKindType.Inferno:
                        n = 300 + RandInt(100) + 50;
                        break;
                    case BuildingKindType.InfernoBall:
                        n = 400 + RandInt(100) + 50;
                        break;
                    case BuildingKindType.Rockfall:
                        n = 800 + RandInt(1000) + 50;
                        break;
                    default:
                        n = 50;
                        break;
                }
            }

            // 落石 / 堤防：目标藤甲减半
            if (kind == BuildingKindType.Rockfall || kind == BuildingKindType.Levee)
            {
                if (targetTroop != null && HasTroopFeature(targetTroop, FeatureId_Toukou))
                    n /= 2;
            }
            // 火系：攻击者爆药炼成 +300/+100、火神 ×2；目标藤甲 ×2、目标火神免疫
            else
            {
                if (attacker != null && HasForceTechnique(attacker, TechId_Bakuyakurensei))
                    n += isUnit ? 300 : 100;

                if (attacker != null && HasTroopFeature(attacker, FeatureId_Kashin))
                    n *= 2;

                if (targetTroop != null)
                {
                    // 与 Fire.BurnTroop 一致，有免疫时不再套用藤甲的火伤倍率。
                    if (IsFireImmune(targetTroop))
                        n = 0;
                    else if (HasTroopFeature(targetTroop, FeatureId_Toukou))
                        n *= 2;
                }
            }

            // 踏破（SkillId_Touha）n *= 0.1
            if (targetTroop != null && HasTroopFeature(targetTroop, FeatureId_Touha))
                n = (int)(n * 0.1);

            return n;
        }

        /// <summary>
        /// 火焰伤害，对齐 calc_fire_damage。
        /// </summary>
        static int CalcFireDamage(Troop attacker, Troop targetTroop)
        {
            int atk;
            int dmg;

            if (targetTroop != null)
            {
                atk = 300;
                dmg = atk + RandInt(200);
            }
            else
            {
                atk = 100;
                dmg = atk + RandInt(50);
            }

            // 爆药炼成（TechId_Bakuyakurensei）追加 atk
            if (attacker != null && HasForceTechnique(attacker, TechId_Bakuyakurensei))
                dmg += atk;

            if (attacker != null && HasTroopFeature(attacker, FeatureId_Kashin))
                dmg *= 2;

            if (targetTroop != null)
            {
                if (IsFireImmune(targetTroop))
                    dmg = 0;
                else if (HasTroopFeature(targetTroop, FeatureId_Toukou))
                    dmg *= 2;
            }

            return dmg;
        }

        /// <summary>
        /// 对扩散格上的部队结算「陷阱爆炸 + 火焰」即时伤害，对齐 trapped_damage_anim
        /// 的 unit_add_troops 部分。
        /// </summary>
        /// <returns>是否真的结算了伤害</returns>
        static bool ApplyTroopDamage(BuildingKindType kind, Troop attacker, Troop target, SangoObject atk,
            FireTrapEvent show)
        {
            if (target == null || !target.IsAlive)
                return false;

            int trapDmg = CalcTrapDamage(kind, attacker, target);
            int fireDmg = CalcFireDamage(attacker, target);
            int total = trapDmg + fireDmg;
            if (total <= 0)
            {
                // 伤害为 0（火神免疫火焰 / 守城方设施减伤到 0）也要打一行日志，
                // 否则现场只看到"陷阱炸了但没人掉血"，无法判断是免疫还是配置为 0。
                if (IsFireImmune(target))
                {
                    if (target.Render?.IsEffectVisible() == true)
                        show.Immunity(target.Render.GetPosition(), HasTroopFeature(target, FeatureId_Kashin));
                    Sango.Log.Info($"*陷阱引爆命中 {target.Name}，但该部队免疫火焰伤害（伤害 0）");
                }
                return false;
            }

            // calc_trap_damage与 calc_fire_damage
            // 把藤甲 / 火神 / 踏破 / 爆药全部算完，这里再让 TroopChangeDamage / TroopSetDamage
            // 插一手就是二次修正：「藤甲」的火系 ×2 会被 -50% 抵回 ×1，落石 /2 会被再 /2。
            if (target.Render?.IsEffectVisible() == true) show.Hit(target);
            Sango.Core.Action.TroopActionBase.BeginSuppressDamageModifier();
            try
            {
                target.ChangeTroopsFromHit(-total, atk, 0);
            }
            finally
            {
                Sango.Core.Action.TroopActionBase.EndSuppressDamageModifier();
            }
            Sango.Log.Info($"*陷阱引爆命中 {target.Name}，伤害 {total}（陷阱 {trapDmg} + 火焰 {fireDmg}）");

            switch (kind)
            {
                case BuildingKindType.Inferno:
                    if (GameRandom.Chance(50))
                        target.AddBuff(1, GameRandom.Range(1, 5), attacker);
                    break;
                case BuildingKindType.FireShip:
                    if (GameRandom.Chance(25))
                        target.AddBuff(1, GameRandom.Range(1, 4), attacker);
                    break;
            }
            return true;
        }

        /// <summary>
        /// 对扩散格上的非陷阱建筑结算「陷阱爆炸 + 火焰」即时耐久伤害，对齐 trap_next 里
        /// 的 building_add_hp。
        /// </summary>
        /// <returns>是否真的结算了耐久伤害</returns>
        static bool ApplyBuildingDamage(BuildingKindType kind, Troop attacker, BuildingBase building, SangoObject atk,
            FireTrapEvent show)
        {
            if (building == null)
                return false;

            int trapDmg = CalcTrapDamage(kind, attacker, null);
            int fireDmg = CalcFireDamage(attacker, null);
            int total = trapDmg + fireDmg;
            if (total <= 0)
                return false;

            bool visible = building is Building && !building.IsCityBase() && building.durability > 0 &&
                building.CenterCell != null && building.Render?.IsEffectVisible() == true;
            var position = visible ? building.CenterCell.Position : default;
            var previous = damagedFacility;
            if (visible) damagedFacility = building;
            try
            {
                if (building.ChangeDurability(-total, atk) && visible)
                    show.Destruction(position);
            }
            finally { damagedFacility = previous; }
            return true;
        }

        #endregion

        #region 落石（Rockfall）

        /// <summary>
        /// 落石：先打中心格，再沿"攻击者 → 陷阱"的方向滚出线状伤害。
        /// 没有攻击者方向信息时（例如被火焰引爆）退回圆形范围伤害。
        /// 伤害值对齐 calc_trap_damage 的 Rockfall 分档。
        /// </summary>
        static void TriggerRockfall(Building building, SangoObject atk, Cell center, BuildingType type)
        {
            // 【统一解析】同上：战法引爆时靠 AsTroop 拿施法部队，才能算出滚动方向
            Troop attacker = atk?.AsTroop();
            int hitCount = 0;
            int dir = -1;
            if (attacker != null && attacker.cell != null && attacker.cell != center)
                dir = attacker.cell.DirectionTo(center);

            if (dir < 0)
            {
                // 没有方向信息：退回圆形范围（含中心格，Spiral 本身不含中心）
                if (ApplyRockfallDamage(center, attacker, atk)) hitCount++;
                center.Spiral(1, cell =>
                {
                    if (ApplyRockfallDamage(cell, attacker, atk)) hitCount++;
                });
                GainTrapperExp(attacker, CombatExpEvent.TrapAttack, hitCount);
                return;
            }

            // 起点：陷阱所在格
            if (ApplyRockfallDamage(center, attacker, atk)) hitCount++;

            // 沿途滚动：长度取 attackMaxRange，未配置时滚 2 格
            int length = type.attackMaxRange > 0 ? type.attackMaxRange : 2;
            center.DirectionLine(dir, length, cell =>
            {
                if (ApplyRockfallDamage(cell, attacker, atk)) hitCount++;
            });

            GainTrapperExp(attacker, CombatExpEvent.TrapAttack, hitCount);
        }

        /// <returns>是否真的造成了伤害</returns>
        static bool ApplyRockfallDamage(Cell cell, Troop attacker, SangoObject atk)
        {
            if (cell == null)
                return false;

            if ((cell.troop?.GetRender() ?? cell.building?.GetRender())?.IsEffectVisible() == true)
                San11.San11Sound.Play(82);

            Troop troop = cell.troop;
            if (troop != null && troop.IsAlive)
            {
                int dmg = CalcTrapDamage(BuildingKindType.Rockfall, attacker, troop);
                // 【抑制伤害修正 Action】理由同 ApplyTroopDamage：
                // 落石的「藤甲 /2」已经在 CalcTrapDamage里算过
                // 不能再被 TroopChangeDamage(-50%) 二次减半。
                Sango.Core.Action.TroopActionBase.BeginSuppressDamageModifier();
                try
                {
                    troop.ChangeTroopsFromHit(-dmg, atk, 0);
                }
                finally
                {
                    Sango.Core.Action.TroopActionBase.EndSuppressDamageModifier();
                }
                Sango.Log.Info($"*落石命中 {troop.Name}，伤害 {dmg}");
                return dmg > 0;
            }
            else if (cell.building != null)
            {
                int dmg = CalcTrapDamage(BuildingKindType.Rockfall, attacker, null);
                cell.building.ChangeDurability(-dmg, atk);
                return dmg > 0;
            }
            return false;
        }

        /// <summary>
        /// 陷阱引爆者的战果结算（功绩 / 能力经验 / 适性经验 / 势力技巧点）。
        ///
        /// 拆开看：功绩 / 属性经验 / 适性经验按行原值给**一次**（不受 hit_count 影响），
        /// 技巧点则是 <c>base * sqrt(min(hit,20)) * min(hit,20)</c>。
        /// 项目 <see cref="Troop.GainEP"/> 的 techniqueMultiplier 只放大技巧点，正好对应。
        /// </summary>
        /// <param name="attacker">引爆者（火焰引爆时为 null）</param>
        /// <param name="expEvent">TrapAttack / TrapStrategy / TrapCollision</param>
        /// <param name="hitCount">本次引爆实际受伤的目标数</param>
        static void GainTrapperExp(Troop attacker, CombatExpEvent expEvent, int hitCount)
        {
            if (attacker == null || !attacker.IsAlive || hitCount <= 0)
                return;

            int clamped = System.Math.Min(hitCount, 20);
            int multiplier = (int)(System.Math.Sqrt(clamped) * clamped);
            if (multiplier < 1) multiplier = 1;

            attacker.GainEP(expEvent, false, multiplier);
            Sango.Log.Info($"*[战果]陷阱引爆者 {attacker.Name} 命中 {hitCount} 个目标，技巧点倍数 x{multiplier}");
        }

        #endregion

        #region 工具

        /// <summary>
        /// 解析陷阱"来源格"，用于火球 / 落石的滚动方向。
        ///
        /// 触发来源可能是：
        ///   · 部队 / 战法 → 施法部队所在格（普攻、战法都走这里）；
        ///   · 火焰       → 这团火的 <see cref="Fire.srcCell"/>。
        ///     火计 / 蔓延时火本身就在陷阱格上，<c>AsTroop()</c> 为空，若只看部队会丢失方向，
        ///     导致火球只点燃本格、不沿直线滚动（"火球炸了却什么都没发生"）。
        ///   · 建筑反击   → 建筑中心格。
        /// 来源格与陷阱格相同（原地起火）时没有方向，返回 null，交由调用方退化处理。
        /// </summary>
        internal static Cell ResolveSourceCell(SangoObject atk, Cell trapCell)
        {
            if (atk == null)
                return null;

            Troop troop = atk.AsTroop();
            if (troop != null && troop.cell != null)
                return troop.cell;

            Cell src = null;
            if (atk is Fire fire)
                src = FireDamageEvent.IgnitionSource(fire, trapCell);
            else if (atk is BuildingBase building)
                src = building.CenterCell;

            // 与陷阱同格说明方向未知（火就烧在陷阱上），不能拿自己算方向
            return src != trapCell ? src : null;
        }

        /// <summary>
        /// 目标部队是否免疫火焰伤害。
        ///
        /// 【为什么不能只看特技 Id】「火神」只是免疫来源之一：项目里真正的开关是
        /// <see cref="Troop.ignoreFire"/>（PathFlag.IgnoreFire），由 <c>TroopIgnoreFire</c>
        /// 这类 Action 在 <c>OnTroopCalculateAttribute</c> 里写入。以后任何新特技 / 科技 /
        /// buff 只要置这一位就该免疫，不必再回到本文件加特技 Id。
        ///
        /// 【为什么还兜底判特技】属性重算有节拍，刚出场的部队在首次重算之前
        /// <c>ignoreFire</c> 仍是 false；此时按特技 Id 兜底可避免「火神部队被第一发陷阱打伤」。
        /// </summary>
        static bool IsFireImmune(Troop troop)
        {
            if (troop == null)
                return false;
            return troop.ignoreFire || troop.auraIgnoreFireDamage || HasTroopFeature(troop, FeatureId_Kashin);
        }

        /// <summary>队内任一武将是否具备指定特技。</summary>
        static bool HasTroopFeature(Troop troop, int featureId)
        {
            // 【统一口径】三将判定收敛到 Troop.HasFeature，避免本文件与火焰结算各抄一份、漏判副将。
            return troop != null && troop.HasFeature(featureId);
        }

        /// <summary>势力是否已掌握指定技巧。</summary>
        static bool HasForceTechnique(Troop troop, int techniqueId)
        {
            Force force = troop != null ? troop.BelongForce : null;
            if (force == null || force.Techniques == null)
                return false;
            return force.Techniques.Contains(techniqueId);
        }

        /// <summary>在指定格子点燃火焰。</summary>
        static void IgniteCell(Cell cell, Scenario scenario, FireTrapEvent show)
        {
            if (cell == null || scenario == null) return;
            if (cell.fire != null)
            {
                if (cell.fire.Render is FireRender { AwaitingDamage: true } fresh)
                    show.Ignition(fresh);
                return;
            }

            // 陷阱不是武将放的火：没有智力加成；火焰基础伤害对齐 calc_fire_damage 的 300
            Fire fire = new Fire()
            {
                damage = 300,
                intelligence = 0,
                cell = cell,
                generation = 0,
                counter = 3,
            };
            scenario.Add(fire);
            fire.InitRender(show);
            show.Ignition((FireRender)fire.Render);
        }

        /// <summary>rand_int(n)：[0, n] 均匀随机整数。</summary>
        static int RandInt(int n)
        {
            return GameRandom.Range(0, n + 1);
        }

        #endregion
    }
}
