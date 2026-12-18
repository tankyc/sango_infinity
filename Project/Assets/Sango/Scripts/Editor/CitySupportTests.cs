using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Sango.Core;

namespace Sango.Tests.EditMode
{
    public class CitySupportTests
    {
        const BindingFlags StaticMethod = BindingFlags.Static | BindingFlags.NonPublic;
        City home, neighbor, distant;

        static City MakeCity(int id, Corps corps)
        {
            return new City
            {
                Id = id, IsAlive = true, BelongCorps = corps,
                BuildingType = new BuildingType { Id = 1, kind = (int)BuildingKindType.City }
            };
        }

        [SetUp]
        public void SetUp()
        {
            var corps = new Corps { number = 1, BelongForce = new Force { Id = 1, IsAlive = true } };
            home = MakeCity(1, corps);
            neighbor = MakeCity(2, corps);
            distant = MakeCity(3, corps);
            home.NeighborList.Add(neighbor);
            neighbor.NeighborList.Add(home);
            neighbor.NeighborList.Add(distant);
            distant.NeighborList.Add(neighbor);
        }

        [Test]
        public void DriveOutOnlyCoversHomeAndLivingFriendlyNeighbors()
        {
            var method = typeof(CityAI).GetMethod("CanDriveOutAt", StaticMethod);
            bool Covers(City target) => (bool)method.Invoke(null, new object[] { home, target });
            Assert.IsTrue(Covers(home));
            Assert.IsTrue(Covers(neighbor));
            Assert.IsFalse(Covers(distant));
            neighbor.IsAlive = false;
            Assert.IsFalse(Covers(neighbor));
            neighbor.IsAlive = true;
            neighbor.BelongCorps = new Corps { BelongForce = new Force { Id = 2 } };
            Assert.IsFalse(Covers(neighbor));
        }

        [Test]
        public void CloserThreatAcrossTwoCitiesCannotDisplaceANeighborsRequest()
        {
            var scenario = new Scenario();
            typeof(Scenario).GetProperty(nameof(Scenario.Map)).SetValue(scenario, new Sango.Core.Map());
            home.CenterCell = new Cell(5, 5);
            var owner = typeof(Cell).GetProperty(nameof(Cell.BelongCity));
            var nearThreat = new Troop { Id = 1, IsAlive = true, cell = new Cell(6, 5) };
            var farThreat = new Troop { Id = 2, IsAlive = true, cell = new Cell(9, 5) };
            owner.SetValue(nearThreat.cell, distant);
            owner.SetValue(farThreat.cell, neighbor);
            scenario.troopsSet.Add(nearThreat);
            scenario.troopsSet.Add(farThreat);

            var method = typeof(CityAI).GetMethod("FindDriveOutAidTarget", StaticMethod);
            Troop Target(int range) => (Troop)method.Invoke(null, new object[] { home, scenario, range, 0 });
            home.BelongForce.RequestDriveOutAid(distant.Id, nearThreat.Id);
            Assert.IsNull(Target(20));
            home.BelongForce.RequestDriveOutAid(neighbor.Id, farThreat.Id);
            Assert.AreSame(farThreat, Target(20));
            Assert.IsNull(Target(2));
            owner.SetValue(farThreat.cell, distant);
            Assert.IsNull(Target(20));
        }

        [Test]
        public void ReinforcementsStopWhenThreatChangesSidesOrLeavesTheNeighbor()
        {
            var scenario = new Scenario();
            var threat = new Troop { Id = 1, IsAlive = true, cell = new Cell(4, 1) };
            var owner = typeof(Cell).GetProperty(nameof(Cell.BelongCity));
            scenario.troopsSet.Add(threat);
            typeof(City).GetField("TroopMissionTargetId", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(home, threat.Id);
            var dispatch = typeof(CityAI).GetMethod("DispatchDriveOutTroop", StaticMethod);
            var args = new object[] { home, scenario, false };
            owner.SetValue(threat.cell, distant);
            Assert.IsFalse((bool)dispatch.Invoke(null, args));
            Assert.IsFalse((bool)args[2]);
            owner.SetValue(threat.cell, neighbor);
            threat.Leader = new Person { BelongCorps = home.BelongCorps };
            Assert.IsFalse((bool)dispatch.Invoke(null, args));
            Assert.IsFalse((bool)args[2]);
        }

        [Test]
        public void SupportStopsAtNeighborWhileOrdinaryTransportCanPassThrough()
        {
            var saved = new Dictionary<int, OutpostInfo>(OutpostRuntime.outposts);
            try
            {
                OutpostRuntime.outposts[home.Id] = new OutpostInfo { distanceFromBorder = 2 };
                OutpostRuntime.outposts[neighbor.Id] = new OutpostInfo { distanceFromBorder = 1, shortage = true };
                OutpostRuntime.outposts[distant.Id] = new OutpostInfo { distanceFromBorder = 0, shortage = true };
                var method = typeof(CityAI).GetMethod("GetTransportDestBuildingList", StaticMethod);
                CollectionAssert.AreEqual(new[] { neighbor },
                    (List<City>)method.Invoke(null, new object[] { home, true }));
                CollectionAssert.AreEquivalent(new[] { neighbor, distant },
                    (List<City>)method.Invoke(null, new object[] { home, false }));

                OutpostRuntime.Get(neighbor.Id).state = OutpostState.Battle;
                OutpostRuntime.Get(distant.Id).state = OutpostState.Battle;
                var battle = typeof(CityAI).GetMethod("GetTransportDestBattleBuildingList", StaticMethod);
                CollectionAssert.AreEqual(new[] { neighbor }, (List<City>)battle.Invoke(null, new object[] { home }));
            }
            finally
            {
                OutpostRuntime.outposts.Clear();
                foreach (var pair in saved)
                    OutpostRuntime.outposts.Add(pair.Key, pair.Value);
            }
        }

        static Person PrepareSource(City city)
        {
            city.troops = 30000;
            city.food = 20000;
            city.itemStore.Set((int)ItemStoreKindType.Spear, 8500);
            var officer = new Person
            {
                Id = city.Id, IsAlive = true, state = (int)PersonStateType.Normal,
                BelongCity = city, BelongCorps = city.BelongCorps, troopsLimitExtra = 5500
            };
            officer.command._value = 85;
            city.allPersons.Add(officer);
            city.freePersons.Add(officer);
            return officer;
        }

        [TestCase(8500, 5000)]
        [TestCase(2800, 2000)]
        [TestCase(999, 0)]
        public void ReinforcementUsesCommandCapacityAndTransfersSuppliesOnce(int equipment, int expected)
        {
            var previous = Scenario.Cur;
            var current = typeof(Scenario).GetProperty(nameof(Scenario.Cur));
            try
            {
                var scenario = new Scenario();
                current.SetValue(null, scenario);
                var common = new ScenarioCommonData();
                typeof(Scenario).GetProperty(nameof(Scenario.CommonData)).SetValue(scenario, common);
                int spear = (int)ItemStoreKindType.Spear;
                common.TroopTypes.Add(new TroopType { Id = 1, isFight = true, isLand = true });
                common.TroopTypes.Add(new TroopType { Id = 2, isFight = true, isLand = true, costItems = new[] { spear, 1000 } });
                common.TroopTypes.Add(new TroopType { Id = 8, isFight = true, isLand = false });
                var officer = PrepareSource(neighbor);
                neighbor.itemStore.Set(spear, equipment);
                var method = typeof(ReinforcementDispatcher).GetMethod("PrepareReinforcement", StaticMethod);
                var troop = (Troop)method.Invoke(null, new object[] { neighbor, scenario });
                Assert.AreEqual(expected, troop?.troops ?? 0);
                Assert.AreEqual(30000 - expected, neighbor.troops);
                Assert.AreEqual(expected * 3, troop?.food ?? 0);
                Assert.AreEqual(20000 - expected * 3, neighbor.food);
                Assert.AreEqual(equipment - expected, neighbor.itemStore.GetNumber(spear));
                Assert.AreEqual(expected == 0, neighbor.freePersons.Contains(officer));
                if (expected == 0)
                    Assert.IsNull(troop);
                else
                {
                    Assert.AreSame(officer, troop.Leader);
                    Assert.AreEqual(2, troop.LandTroopType.Id);
                    Assert.AreEqual(8, troop.WaterTroopType.Id);
                }
            }
            finally
            {
                current.SetValue(null, previous);
            }
        }

        [Test]
        public void AlliedAttackRequiresAnEnemyOfBothForces()
        {
            var requester = home.BelongForce;
            var ally = new Force { Id = 2, IsAlive = true };
            var enemy = new Force { Id = 3, IsAlive = true };
            distant.BelongCorps = new Corps { BelongForce = enemy };
            var method = typeof(ReinforcementDispatcher).GetMethod("IsSharedEnemy", StaticMethod);
            bool Valid() => (bool)method.Invoke(null, new object[] { distant, requester, ally });
            Assert.IsTrue(Valid());
            var truce = new Alliance { allianceType = AllianceType.Truce, leftCount = 3 };
            truce.ForceList.Add(ally);
            truce.ForceList.Add(enemy);
            ally.AllianceList.Add(truce);
            Assert.IsFalse(Valid());
            distant.BelongCorps = home.BelongCorps;
            Assert.IsFalse(Valid());
        }

        [Test]
        public void AlliedReinforcementsRequireASourceAdjacentToTheAttackTarget()
        {
            var previous = Scenario.Cur;
            var current = typeof(Scenario).GetProperty(nameof(Scenario.Cur));
            try
            {
                var scenario = new Scenario();
                current.SetValue(null, scenario);
                scenario.Add(home);
                scenario.Add(neighbor);
                scenario.Add(distant);
                PrepareSource(home);
                distant.BelongCorps = new Corps { BelongForce = new Force { Id = 2 } };
                var method = typeof(ReinforcementDispatcher).GetMethod("FindSource", StaticMethod);
                City Source() => (City)method.Invoke(null, new object[] { home.BelongForce, distant });
                Assert.IsNull(Source());
                PrepareSource(neighbor);
                Assert.AreSame(neighbor, Source());
                home.NeighborList.Add(distant);
                home.guardId = home.freePersons[0].Id;
                Assert.AreSame(neighbor, Source());
            }
            finally
            {
                current.SetValue(null, previous);
            }
        }
    }
}
