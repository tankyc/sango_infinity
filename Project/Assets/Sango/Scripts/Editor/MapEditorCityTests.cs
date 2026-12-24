using NUnit.Framework;
using Sango.Core;
using Sango.Render;
using Sango.Tools;
using Sango.Tools.UndoRedo;

namespace Sango.Tests.EditMode
{
    public sealed class MapEditorCityTests
    {
        static Scenario MakeScenario()
        {
            var scene = new Scenario { CommonData = new ScenarioCommonData() };
            scene.CommonData.BuildingTypes.Add(new BuildingType { Id = 1, kind = (byte)BuildingKindType.City });
            scene.CommonData.BuildingTypes.Add(new BuildingType { Id = 2, kind = (byte)BuildingKindType.Gate });
            scene.citySet.Add(new City { Id = 1, BuildingTypeId = 1, x = 2, y = 3, NeighborList_list = new[] { 3, 2 } });
            scene.citySet.Add(new City { Id = 2, BuildingTypeId = 1, x = 512, y = 500 });
            scene.citySet.Add(new Gate { Id = 3, BuildingTypeId = 2, x = 4, y = 2, BelongCityId = 1 });
            MapEditor.BindCityReferences(scene);
            return scene;
        }

        [Test]
        public void BindReferencesSupportsMapOnlyAndDoesNotDuplicateLinksOnReload()
        {
            Assert.DoesNotThrow(() => MapEditor.BindCityReferences(null));
            Assert.DoesNotThrow(() => MapEditor.BindCityReferences(new Scenario()));
            var scene = MakeScenario();
            MapEditor.BindCityReferences(scene);
            City city = scene.citySet[1], gate = scene.citySet[3];
            Assert.AreSame(scene.CommonData.BuildingTypes.Get(1), city.BuildingType);
            Assert.AreSame(city, gate.BelongCity);
            CollectionAssert.AreEqual(new[] { gate }, city.subCities);
            CollectionAssert.AreEqual(new[] { gate, scene.citySet[2] }, city.NeighborList.objects);
        }

        [Test]
        public void NeighborHistoryRestoresAsymmetryAndSerializedOrder()
        {
            var scene = MakeScenario();
            City city = scene.citySet[1], gate = scene.citySet[3];
            var history = new UndoRedoManager();
            history.AddCommand(new CityBrush.CityNeighborEditCommand(null, city, gate, false, "移除连接"), true);
            CollectionAssert.AreEqual(new[] { 2 }, city.NeighborList_list);
            Assert.IsTrue(history.Undo());
            CollectionAssert.AreEqual(new[] { 3, 2 }, city.NeighborList_list);
            Assert.AreEqual(0, gate.NeighborList.Count);
            Assert.IsTrue(history.Redo());
            history.AddCommand(new CityBrush.CityNeighborEditCommand(null, city, gate, true, "添加连接"), true);
            CollectionAssert.AreEqual(new[] { 2, 3 }, city.NeighborList_list);
            CollectionAssert.AreEqual(new[] { 1 }, gate.NeighborList_list);
            MapEditor.BindCityReferences(scene);
            Assert.AreSame(city, gate.NeighborList[0]);
            Assert.IsTrue(history.Undo());
            Assert.IsEmpty(gate.NeighborList_list);
        }

        [Test]
        public void GateParentChangeUpdatesBothCitiesEvenWithoutModels()
        {
            var scene = MakeScenario();
            City city = scene.citySet[1], other = scene.citySet[2], gate = scene.citySet[3];
            Assert.AreSame(city, MapEditor.NearestParent(scene, gate.x, gate.y));
            Assert.AreSame(other, MapEditor.NearestParent(scene, gate.x, gate.y, city));
            MapEditor.SetParent(gate, other, other.Id);
            Assert.AreEqual(2, gate.BelongCityId);
            Assert.IsEmpty(city.subCities);
            CollectionAssert.AreEqual(new[] { gate }, other.subCities);
            MapEditor.SetParent(gate, city, city.Id);
            Assert.IsEmpty(other.subCities);
            CollectionAssert.AreEqual(new[] { gate }, city.subCities);
        }

        [Test]
        public void RejectOccupiedOrInvalidPlacementAndProtectReferencedCities()
        {
            var scene = MakeScenario();
            var grid = new MapGrid(null) { bounds = new UnityEngine.Vector2Int(8, 8) };
            grid.InitializeCells();
            City city = scene.citySet[1];
            Assert.IsFalse(MapEditor.CanPlaceCity(scene, grid, city.x, city.y));
            Assert.IsTrue(MapEditor.CanPlaceCity(scene, grid, city.x, city.y, city));
            Assert.IsFalse(MapEditor.CanPlaceCity(scene, grid, -1, 0));
            Assert.IsFalse(MapEditor.CanPlaceCity(scene, grid, 8, 8));
            Assert.IsFalse(MapEditor.CanPlaceCity(null, grid, 0, 0));
            Assert.IsNull(MapEditor.CityDeletionBlocker(scene, city));
            var person = new Person { Id = 28, CurrentCityId = city.Id };
            scene.personSet.Add(person);
            Assert.IsNotNull(MapEditor.CityDeletionBlocker(scene, city));
            scene.personSet.Remove(person);
            scene.buildingSet.Add(new Building { Id = 4, BelongCityId = city.Id });
            Assert.IsNotNull(MapEditor.CityDeletionBlocker(scene, city));
            scene.buildingSet.Remove(4);
            scene.troopsSet.Add(new Troop { Id = 5, deployTarget = city.Id });
            Assert.IsNotNull(MapEditor.CityDeletionBlocker(scene, city));
        }

        [Test]
        public void PropertyChangesRebindTypesAndReverseLinksOnUndo()
        {
            var scene = MakeScenario();
            City city = scene.citySet[1], other = scene.citySet[2], gate = scene.citySet[3];
            var history = new UndoRedoManager();
            var type = new BuildingType { Id = 8, kind = (byte)BuildingKindType.LittleCity };
            scene.CommonData.BuildingTypes.Add(type);
            Assert.IsFalse(CityPropertyEditorWindow.CompatibleType(gate, type));
            history.AddCommand(CityPropertyEditorWindow.ReferenceChange(scene, city,
                nameof(City.BuildingTypeId), type, out _), true);
            Assert.AreSame(type, city.BuildingType);
            Assert.AreEqual(8, city.BuildingTypeId);
            history.AddCommand(CityPropertyEditorWindow.ReferenceChange(scene, gate,
                nameof(City.BelongCityId), other, out _), true);
            Assert.AreSame(other, gate.BelongCity);
            Assert.IsEmpty(city.subCities);
            Assert.IsTrue(history.Undo());
            Assert.AreSame(city, gate.BelongCity);
            CollectionAssert.AreEqual(new[] { gate }, city.subCities);
            Assert.IsTrue(history.Undo());
            Assert.AreSame(scene.CommonData.BuildingTypes.Get(1), city.BuildingType);
            var force = new Force { Id = 7 };
            scene.forceSet.Add(force);
            Assert.IsNull(CityPropertyEditorWindow.ReferenceChange(scene, city,
                nameof(City.BelongForceId), force, out string message));
            Assert.IsNotEmpty(message);
            Assert.AreEqual(0, city.BelongForceId);
        }

        [Test]
        public void OwnershipHistoryRestoresResidentIdsAndLeavesVisitorsAlone()
        {
            var scene = MakeScenario();
            City city = scene.citySet[1];
            var first = new Force { Id = 1, Flag = 8 };
            var next = new Force { Id = 2, Flag = 1 };
            var flag = new Flag { Id = 8, color = UnityEngine.Color.blue };
            scene.CommonData.Flags.Add(flag);
            scene.forceSet.Add(first);
            scene.forceSet.Add(next);
            scene.corpsSet.Add(new Corps { Id = 7, BelongForceId = 1 });
            scene.corpsSet.Add(new Corps { Id = 8, BelongForceId = 2 });
            city.BelongCorpsId = 7;
            city.BelongForceId = 1;
            var resident = new Person { Id = 10, BelongCityId = 1, BelongCorpsId = 7, BelongForceId = 1 };
            var visitor = new Person { Id = 11, CurrentCityId = 1, BelongCityId = 2, BelongCorpsId = 7, BelongForceId = 1 };
            scene.personSet.Add(resident);
            scene.personSet.Add(visitor);
            MapEditor.BindCityReferences(scene);
            Assert.AreSame(first, city.BelongForce);
            Assert.AreSame(flag, first.mFlag);
            Assert.IsNotNull(next.mFlag);
            var history = new UndoRedoManager();
            var corps = MapEditor.ResolveCityCorps(scene, city, 2);
            Assert.AreSame(scene.corpsSet[8], corps);
            history.AddCommand(new MapEditor.CityOwnerChange(scene, city, corps), true);
            Assert.AreSame(next, city.BelongForce);
            Assert.AreSame(next, resident.BelongForce);
            Assert.AreEqual(8, resident.BelongCorpsId);
            Assert.AreEqual(1, visitor.BelongForceId);
            Assert.IsTrue(history.Undo());
            Assert.AreSame(first, city.BelongForce);
            Assert.AreEqual(7, resident.BelongCorpsId);
            Assert.AreSame(first, resident.BelongForce);
            Assert.IsTrue(history.Redo());
            Assert.AreEqual(2, resident.BelongForceId);
            Assert.AreSame(next, city.BelongForce);
        }
    }
}
