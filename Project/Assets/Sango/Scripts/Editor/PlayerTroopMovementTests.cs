using System.Collections.Generic;
using System.Runtime.Serialization;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.Player;
using Sango.Manager;
using Sango.Render;

namespace Sango.Tests.EditMode
{
    public class PlayerTroopMovementTests
    {
        Scenario previousScenario;
        float previousVolume;
        Corps corps;
        FogSystem fog;
        GameSystem previousFog;

        [SetUp]
        public void SetUp()
        {
            previousScenario = Scenario.Cur;
            previousVolume = AudioManager.Instance.SfxVolume;
            AudioManager.Instance.SfxVolume = 0;
            var scenario = new Scenario();
            var map = new Sango.Core.Map();
            map.Create(6, 5, 20);
            typeof(Scenario).GetProperty(nameof(Scenario.Map)).SetValue(scenario, map);
            typeof(Scenario).GetProperty(nameof(Scenario.Variables)).SetValue(scenario, new ScenarioVariables());
            typeof(Scenario).GetProperty(nameof(Scenario.Cur)).SetValue(null, scenario);
            corps = new Corps { number = 1, BelongForce = new Force { Id = 1, IsAlive = true, IsPlayer = true } };
        }

        [TearDown]
        public void TearDown()
        {
            if (fog != null)
            {
                fog.Clear();
                fog = null;
                var systems = GameSystemManager.Instance.systemMap;
                if (previousFog == null)
                    systems.Remove(nameof(FogSystem));
                else
                    systems[nameof(FogSystem)] = previousFog;
            }
            typeof(Scenario).GetProperty(nameof(Scenario.Cur)).SetValue(null, previousScenario);
            AudioManager.Instance.SfxVolume = previousVolume;
        }

        static Cell Plain(int x, int y = 1)
        {
            Cell cell = Scenario.Cur.Map.GetCell(x, y);
            cell.TerrainType = new TerrainType { Id = 0, moveable = true };
            cell.moveAble = true;
            return cell;
        }

        static Cell Spring(int x, int y)
        {
            Cell spring = Plain(x, y);
            // 与平地同消耗，确保选路差异只来自毒泉及免疫。
            spring.TerrainType.posKind = 3;
            spring.TerrainType.moveImmunityFlag = (int)PathFlag.IgnorePoison;
            spring.TerrainType.moveDamageBase = 200;
            return spring;
        }

        [TestCase(false, 3)]
        [TestCase(true, 2)]
        public void PoisonDetourMatchesPreviewAndActualMovement(bool immune, int steps)
        {
            var mover = Place(Plain(2, 0));
            var spring = Spring(2, 1);
            var dest = Plain(2, 2);
            Plain(3, 0);
            Plain(3, 1);
            var map = Scenario.Cur.Map;
            var path = new List<Cell>();
            map.GetMoveRange(mover, mover.MoveRange);
            Assert.Contains(spring, mover.MoveRange);
            mover.ignorePoison = immune;
            map.GetMovePath(mover, dest, path);
            Assert.AreEqual(immune, path.Contains(spring));
            Assert.AreEqual(steps + 1, path.Count);
            Assert.IsTrue(RunPath(mover, path));
            Assert.AreSame(dest, mover.cell);
            Assert.AreEqual(steps, mover.moveDistanceThisTurn);
            Assert.AreEqual(1000, mover.troops);
        }

        [Test]
        public void PoisonPenaltyNeverConsumesMovementOrBlocksRequiredCrossings()
        {
            var mover = Place(Plain(2, 0));
            var spring = Spring(2, 1);
            var merge = Plain(2, 2);
            var dest = Plain(2, 3);
            Plain(3, 0);
            Plain(3, 1);
            mover.moveCostUsedThisTurn = 7; // 剩 3 点，绕行能到汇合处，但无法再走最后一步。
            var map = Scenario.Cur.Map;
            var path = new List<Cell>();
            map.GetMoveRange(mover, mover.MoveRange);
            Assert.Contains(dest, mover.MoveRange);
            map.GetMovePath(mover, spring, path);
            CollectionAssert.AreEqual(new[] { mover.cell, spring }, path);
            map.GetMovePath(mover, merge, path);
            CollectionAssert.DoesNotContain(path, spring);
            Assert.AreEqual(4, path.Count);
            map.GetMovePath(mover, dest, path);
            CollectionAssert.AreEqual(new[] { mover.cell, spring, merge, dest }, path);
            Assert.AreEqual(1, mover.MoveCost(spring));
            Assert.AreEqual(7, mover.moveCostUsedThisTurn);
        }

        [Test]
        public void LongAndReversePathsFollowCurrentPoisonImmunity()
        {
            var mover = Place(Plain(2, 0));
            var spring = Spring(2, 1);
            var dest = Plain(2, 2);
            Plain(3, 0);
            Plain(3, 1);
            var map = Scenario.Cur.Map;
            var path = new List<Cell>();
            foreach (bool immune in new[] { false, true, false })
            {
                mover.ignorePoison = immune;
                int steps = immune ? 2 : 3;
                map.GetMinCostDirectPath(mover, dest, path, Sango.Core.Map.AiPathNodeBudget);
                Assert.AreEqual(steps + 1, path.Count);
                Assert.AreEqual(immune, path.Contains(spring));
                Assert.AreEqual(steps, map.GetPathReverseAStar(mover, dest, path));
                Assert.AreEqual(immune, path.Contains(spring));
                Assert.AreEqual(immune ? 1 : 1 + PathAlignment.CostPoisonOrCliffroad,
                    PathAlignment.GetStepCost(mover, spring));
            }
        }

        [Test]
        public void ImmuneTroopStillPaysTheSpringsNormalTerrainCost()
        {
            var mover = Place(Plain(2, 0));
            var spring = Spring(2, 1);
            var dest = Plain(2, 2);
            Plain(3, 0);
            Plain(3, 1);
            mover.ignorePoison = true;
            mover.landMoveAbility = 3;
            mover.LandTroopType.moveCost = new[] { 1, 3 };
            spring.TerrainType.Id = 1;
            var map = Scenario.Cur.Map;
            map.GetMoveRange(mover, mover.MoveRange);
            var path = new List<Cell>();
            map.GetMovePath(mover, dest, path);
            Assert.AreEqual(4, path.Count);
            CollectionAssert.DoesNotContain(path, spring);
        }

        [Test]
        public void OnlyRoadThroughPoisonRemainsUsable()
        {
            var mover = Place(Plain(2, 0));
            var spring = Spring(2, 1);
            var dest = Plain(2, 2);
            var path = new List<Cell>();
            var map = Scenario.Cur.Map;
            map.GetMoveRange(mover, mover.MoveRange);
            map.GetMovePath(mover, dest, path);
            CollectionAssert.AreEqual(new[] { mover.cell, spring, dest }, path);
            map.GetMinCostDirectPath(mover, dest, path);
            CollectionAssert.AreEqual(new[] { mover.cell, spring, dest }, path);
        }

        Troop Place(Cell cell)
        {
            return cell.troop = new Troop
            {
                IsAlive = true, Leader = new Person { IsAlive = true, BelongCorps = corps }, cell = cell,
                troops = 1000, food = 1000, landMoveAbility = 10,
                LandTroopType = new TroopType { moveCost = new[] { 1 } },
                landSkills = new List<SkillInstance>(), waterSkills = new List<SkillInstance>()
            };
        }

        static bool Move(Troop mover, Cell dest, bool enterCity = false, int? expectedQueued = null)
        {
            var path = new List<Cell>();
            mover.MoveRange.Clear();
            Scenario.Cur.Map.GetMoveRange(mover, mover.MoveRange);
            Assert.Contains(dest, mover.MoveRange);
            Scenario.Cur.Map.GetMovePath(mover, dest, path);
            Assert.Greater(path.Count, 1);
            return RunPath(mover, path, enterCity, expectedQueued);
        }

        static bool RunPath(Troop mover, List<Cell> path, bool enterCity = false, int? expectedQueued = null)
        {
            // 无场景模型，走不可见部队的即时演出分支，仍实际执行移动事件和 UpdateCell。
            var render = (TroopRender)FormatterServices.GetUninitializedObject(typeof(TroopRender));
            typeof(Troop).GetProperty(nameof(Troop.Render)).SetValue(mover, render);
            bool? reached = null;
            int callbacks = 0;
            Assert.Zero(RenderEvent.Instance.EventCount);
            PlayerTroopMoveRunner.StartMove(mover, path, result =>
            {
                callbacks++;
                reached = result;
            }, enterCity);
            int queued = RenderEvent.Instance.EventCount;
            RenderEvent.Instance.Update(Scenario.Cur, 0);
            if (expectedQueued.HasValue)
                Assert.AreEqual(expectedQueued.Value, queued);
            Assert.AreEqual(1, callbacks);
            Assert.IsNotNull(reached);
            return reached.Value;
        }

        Troop HideEnemy(Troop mover, Cell cell)
        {
            var scenario = Scenario.Cur;
            scenario.Variables.fogOfWarEnabled = true;
            mover.LandTroopType.sightRange = 2;
            var enemy = Place(cell);
            enemy.Leader.BelongCorps = new Corps { BelongForce = new Force { Id = 2, IsAlive = true } };
            mover.BelongForce.mGovernor = mover.Leader;
            enemy.BelongForce.mGovernor = enemy.Leader;
            scenario.Add(mover.BelongForce);
            scenario.Add(enemy.BelongForce);
            mover.Id = 1;
            enemy.Id = 2;
            scenario.Add(mover);
            scenario.Add(enemy);
            var systems = GameSystemManager.Instance.systemMap;
            systems.TryGetValue(nameof(FogSystem), out previousFog);
            fog = new FogSystem();
            systems[nameof(FogSystem)] = fog;
            fog.Init();
            fog.OnWorldReady(scenario);
            Assert.IsTrue(fog.State.IsVisible(mover.x, mover.y));
            Assert.IsFalse(FogIntel.CanSeeTroop(enemy));
            return enemy;
        }

        [TestCase(3, 2, 0)]
        [TestCase(4, 1, 3)]
        public void RevealingEnemyDoesNotInterruptMovementOrArrival(int destX, int queued, int spent)
        {
            var mover = Place(Plain(1));
            Plain(2);
            Plain(3);
            var dest = Plain(destX);
            var enemy = HideEnemy(mover, Scenario.Cur.Map.GetCell(4, 3));
            Assert.AreEqual(destX == 3, fog.State.IsVisible(dest.x, dest.y));
            int discoveries = 0;
            void OnDiscovered(Troop troop, Cell cell)
            {
                if (troop == enemy)
                    discoveries++;
            }
            GameEvent.OnEnemyTroopFirstVisible += OnDiscovered;
            try
            {
                Assert.IsTrue(Move(mover, dest, expectedQueued: queued));
            }
            finally
            {
                GameEvent.OnEnemyTroopFirstVisible -= OnDiscovered;
            }
            Assert.AreEqual(1, discoveries);
            Assert.IsTrue(FogIntel.CanSeeTroop(enemy));
            Assert.AreSame(dest, mover.cell);
            Assert.AreEqual(spent, mover.moveCostUsedThisTurn);
        }

        [Test]
        public void FailedOrStalePathDoesNotCountAsArrival()
        {
            var start = Plain(1);
            var mover = Place(start);
            Assert.IsFalse(RunPath(mover, new List<Cell>(), expectedQueued: 0));
            Assert.IsFalse(RunPath(mover, new List<Cell> { Plain(2), Plain(3) }, expectedQueued: 0));
            Assert.IsTrue(RunPath(mover, new List<Cell> { start }, expectedQueued: 0));
            Assert.AreSame(start, mover.cell);
            Assert.IsFalse(mover.ActionOver);
            Assert.Zero(mover.moveCostUsedThisTurn);
        }

        [Test]
        public void VisibleMoveOnlyCommitsOccupancyOnArrival()
        {
            var start = Plain(1);
            var mover = Place(start);
            Plain(2);
            Plain(3);
            var dest = Plain(4);
            var positions = new List<Cell>();
            void OnEnter(Troop troop, Cell next, Cell previous)
            {
                if (troop == mover)
                    positions.Add(troop.cell);
            }

            GameEvent.OnTroopEnterCell += OnEnter;
            try
            {
                Assert.IsTrue(Move(mover, dest, expectedQueued: 3));
            }
            finally
            {
                GameEvent.OnTroopEnterCell -= OnEnter;
            }
            // 进入格事件先于占位更新，整段移动期间逻辑站位应始终是起点。
            CollectionAssert.AreEqual(new[] { start, start, start }, positions);
            Assert.AreSame(dest, mover.cell);
            Assert.Zero(mover.moveCostUsedThisTurn);
        }

        [Test]
        public void ExploredButCurrentlyHiddenDestinationUsesSteps()
        {
            var mover = Place(Plain(1));
            Plain(2);
            Plain(3);
            var dest = Plain(4);
            HideEnemy(mover, Scenario.Cur.Map.GetCell(5, 3));
            fog.State.AddVisible(dest.x, dest.y);
            fog.State.RemoveVisible(dest.x, dest.y);
            Assert.AreEqual(FogVisibility.Explored, FogIntel.GetCellVisibility(dest.x, dest.y));
            Assert.IsTrue(Move(mover, dest, expectedQueued: 1));
            Assert.AreEqual(3, mover.moveCostUsedThisTurn);
        }

        [Test]
        public void VisibleDestinationAcrossFogStillChecksHiddenBlocker()
        {
            var mover = Place(Plain(1));
            mover.auraIgnoreZOC = true;
            Plain(2);
            var stop = Plain(3);
            var blocker = HideEnemy(mover, Plain(4));
            var dest = Plain(5);
            fog.State.AddVisible(dest.x, dest.y);
            Assert.IsFalse(Move(mover, dest, expectedQueued: 1));
            Assert.AreSame(stop, mover.cell);
            Assert.AreSame(blocker, blocker.cell.troop);
        }

        [TestCase(true, 2)]
        [TestCase(false, 10)]
        public void HiddenEnemyOnRouteStopsMovementAtLastReachableCell(bool ignoreZoc, int spent)
        {
            var mover = Place(Plain(1));
            mover.auraIgnoreZOC = ignoreZoc;
            Plain(2);
            var stop = Plain(3);
            var enemy = HideEnemy(mover, Plain(4));
            Assert.IsFalse(Move(mover, Plain(5)));
            Assert.AreSame(stop, mover.cell);
            Assert.AreSame(enemy, enemy.cell.troop);
            Assert.AreEqual(spent, mover.moveCostUsedThisTurn);
            Assert.IsFalse(mover.ActionOver);
        }

        [TestCase(1, 1, 0)]
        [TestCase(2, 2, 2)]
        [TestCase(4, 2, 2)]
        [TestCase(5, 4, 5)]
        public void ChecksCostBeforeFirstStepAndBeforeCrossingFriendlyTroop(int remaining, int expectedX, int spent)
        {
            var start = Plain(1);
            var mover = Place(start);
            mover.LandTroopType.moveCost = new[] { 1, 2 };
            mover.moveCostUsedThisTurn = 10 - remaining;
            var stop = Plain(2);
            stop.TerrainType.Id = 1;
            var friend = Place(Plain(3));
            var end = Plain(4);
            end.TerrainType.Id = 1;
            HideEnemy(mover, Scenario.Cur.Map.GetCell(5, 3));
            Assert.AreEqual(expectedX == 4, RunPath(mover, new List<Cell> { start, stop, friend.cell, end }));
            Assert.AreEqual(expectedX, mover.x);
            Assert.AreEqual(10 - remaining + spent, mover.moveCostUsedThisTurn);
            Assert.AreSame(friend, friend.cell.troop);
        }

        [Test]
        public void ImpassableTerrainCannotBeUsedAsTransit()
        {
            var start = Plain(1);
            var mover = Place(start);
            var stop = Plain(2);
            var blocked = Plain(3);
            blocked.TerrainType.moveable = false;
            HideEnemy(mover, Scenario.Cur.Map.GetCell(5, 3));
            Assert.IsFalse(RunPath(mover, new List<Cell> { start, stop, blocked, Plain(4) }));
            Assert.AreSame(stop, mover.cell);
            Assert.AreEqual(1, mover.moveCostUsedThisTurn);
        }

        [Test]
        public void FriendlyTroopsRemainSelectableAfterPassThroughAndTurnStart()
        {
            var start = Plain(1);
            var a = Plain(2);
            var b = Plain(3);
            var end = Plain(4);
            var mover = Place(start);
            var first = Place(a);
            var second = Place(b);
            first.ActionOver = true;

            Assert.IsTrue(Move(mover, end, expectedQueued: 3));
            Assert.AreSame(first, a.troop);
            Assert.AreSame(second, b.troop);
            Assert.IsNull(start.troop);
            Assert.AreSame(mover, end.troop);
            Assert.Zero(mover.moveCostUsedThisTurn);
            Assert.AreEqual(3, mover.moveDistanceThisTurn);

            first.OnForceTurnStart(Scenario.Cur);
            Assert.AreSame(first, a.troop);
            Assert.IsFalse(first.ActionOver);
            Assert.IsTrue(Move(a.troop, start));
            Assert.AreSame(first, start.troop);
        }

        [Test]
        public void TurnStartRepairsOnlyMissingOccupancy()
        {
            var cell = Plain(1);
            var troop = Place(cell);
            cell.troop = null;
            troop.OnForceTurnStart(Scenario.Cur);
            Assert.AreSame(troop, cell.troop);

            var other = Place(cell);
            troop.OnForceTurnStart(Scenario.Cur);
            Assert.AreSame(other, cell.troop);
            Assert.IsTrue(Move(troop, Plain(2)));
            Assert.AreSame(other, cell.troop);
        }

        [Test]
        public void OccupiedDestinationDoesNotDisplaceItsOwner()
        {
            var start = Plain(1);
            var end = Plain(2);
            var mover = Place(start);
            var owner = Place(end);
            Assert.IsFalse(Move(mover, end));
            Assert.AreSame(owner, end.troop);
            Assert.AreSame(mover, start.troop);
            Assert.AreSame(start, mover.cell);
        }

        [Test]
        public void BlockedExitStopsBeforeFriendlyTroops()
        {
            var mover = Place(Plain(1));
            var stop = Plain(2);
            var friend = Place(Plain(3));
            var owner = Place(Plain(4));
            HideEnemy(mover, Scenario.Cur.Map.GetCell(5, 3));
            Assert.IsFalse(Move(mover, owner.cell));
            Assert.AreSame(mover, stop.troop);
            Assert.AreEqual(1, mover.moveCostUsedThisTurn);
            Assert.AreSame(friend, friend.cell.troop);
            Assert.AreSame(owner, owner.cell.troop);
        }

        [Test]
        public void CityEntryStillWorksThroughFriendlyTroop()
        {
            var mover = Place(Plain(1));
            var friend = Place(Plain(2));
            var dest = Plain(3);
            dest.building = new City
            {
                BuildingType = new BuildingType { kind = (int)BuildingKindType.City },
                BelongCorps = corps
            };
            Assert.IsTrue(Move(mover, dest, true, expectedQueued: 2));
            Assert.AreSame(mover, dest.troop);
            Assert.AreSame(friend, friend.cell.troop);
        }
    }
}
