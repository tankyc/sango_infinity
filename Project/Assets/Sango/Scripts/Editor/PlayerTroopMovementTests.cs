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

        [SetUp]
        public void SetUp()
        {
            previousScenario = Scenario.Cur;
            previousVolume = AudioManager.Instance.SfxVolume;
            AudioManager.Instance.SfxVolume = 0;
            var scenario = new Scenario();
            var map = new Sango.Core.Map();
            map.Create(6, 3, 20);
            typeof(Scenario).GetProperty(nameof(Scenario.Map)).SetValue(scenario, map);
            typeof(Scenario).GetProperty(nameof(Scenario.Variables)).SetValue(scenario, new ScenarioVariables());
            typeof(Scenario).GetProperty(nameof(Scenario.Cur)).SetValue(null, scenario);
            corps = new Corps { number = 1, BelongForce = new Force { IsPlayer = true } };
        }

        [TearDown]
        public void TearDown()
        {
            typeof(Scenario).GetProperty(nameof(Scenario.Cur)).SetValue(null, previousScenario);
            AudioManager.Instance.SfxVolume = previousVolume;
        }

        static Cell Plain(int x)
        {
            Cell cell = Scenario.Cur.Map.GetCell(x, 1);
            cell.TerrainType = new TerrainType { Id = 0, moveable = true };
            cell.moveAble = true;
            return cell;
        }

        Troop Place(Cell cell)
        {
            return cell.troop = new Troop
            {
                IsAlive = true, Leader = new Person { BelongCorps = corps }, cell = cell,
                troops = 1000, food = 1000, landMoveAbility = 10,
                LandTroopType = new TroopType { moveCost = new[] { 1 } },
                landSkills = new List<SkillInstance>(), waterSkills = new List<SkillInstance>()
            };
        }

        static bool Move(Troop mover, Cell dest, bool enterCity = false)
        {
            var path = new List<Cell>();
            mover.MoveRange.Clear();
            Scenario.Cur.Map.GetMoveRange(mover, mover.MoveRange);
            Assert.Contains(dest, mover.MoveRange);
            Scenario.Cur.Map.GetMovePath(mover, dest, path);
            Assert.Greater(path.Count, 1);

            // 无场景模型，走不可见部队的即时演出分支，仍实际执行逐格事件和 UpdateCell。
            var render = (TroopRender)FormatterServices.GetUninitializedObject(typeof(TroopRender));
            typeof(Troop).GetProperty(nameof(Troop.Render)).SetValue(mover, render);
            bool? reached = null;
            Assert.Zero(RenderEvent.Instance.EventCount);
            PlayerTroopMoveRunner.StartMove(mover, path, result => reached = result, enterCity);
            RenderEvent.Instance.Update(Scenario.Cur, 0);
            Assert.IsNotNull(reached);
            return reached.Value;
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

            Assert.IsTrue(Move(mover, end));
            Assert.AreSame(first, a.troop);
            Assert.AreSame(second, b.troop);
            Assert.IsNull(start.troop);
            Assert.AreSame(mover, end.troop);
            Assert.AreEqual(3, mover.moveCostUsedThisTurn);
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
            Assert.IsTrue(Move(mover, dest, true));
            Assert.AreSame(mover, dest.troop);
            Assert.AreSame(friend, friend.cell.troop);
        }
    }
}
