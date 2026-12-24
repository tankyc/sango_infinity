using System;
using IO = System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.Hexagon;
using Sango.Render;
using Sango.Tools;
using UnityEngine;

namespace Sango.Tests.EditMode
{
    public sealed class MapScenarioScaleTests
    {
        static MapGrid MakeGrid(int size = 20)
        {
            var map = new MapRender { mapWidth = 32, mapHeight = 24 };
            var grid = new MapGrid(map)
            {
                gridSize = size,
                bounds = new Vector2Int(map.mapWidth * 5 / size, map.mapHeight * 5 / size)
            };
            grid.hexWorld.InitLayout(new Point(size, size), new Point(0, 0));
            grid.InitializeCells();
            return grid;
        }

        static Scenario MakeScenario()
        {
            var scene = new Scenario
            {
                Name = "原剧本", FilePath = "原剧本.json",
                Info = new ScenarioInfo { name = "原剧本", mapType = "原图", dateTime = 12, overrides = "旧名:1" }
            };
            scene.citySet.Add(new City { Id = 1, BuildingTypeId = 1, x = 2, y = 1, rot = -.75f, NeighborList_list = new[] { 7 } });
            scene.citySet.Add(new Gate { Id = 7, BuildingTypeId = 2, x = 3, y = 1, BelongCityId = 1 });
            scene.citySet.Add(new Port { Id = 11, BuildingTypeId = 3, x = 7, y = 5, BelongCityId = 1 });
            scene.buildingSet.Add(new Building { Id = 9, x = 4, y = 2, BelongCityId = 1 });
            scene.personSet.Add(new Person { Id = 4, BelongCityId = 1, CurrentCityId = 7, BelongTroopId = 5 });
            scene.troopsSet.Add(new Troop
            {
                Id = 5, LeaderId = 4, cellPos = new CellXY(3, 2), missionTargetCellPos = new CellXY(4, 4),
                missionType = (int)MissionType.TroopMovetoCell, missionParams1 = 4, missionParams2 = 4
            });
            scene.fireSet.Add(new Fire { Id = 2, cellPos = new CellXY(3, 2), srcCellPos = new CellXY(2, 2) });
            return scene;
        }

        [TestCase(1, 20)]
        [TestCase(1, 18)]
        [TestCase(2, 20)]
        [TestCase(2, 18)]
        [TestCase(3, 18)]
        public void ScaledGridMatchesReaderLayoutAndKeepsAllSevenBytes(int scale, int size)
        {
            var grid = MakeGrid(size);
            for (int x = 0; x < grid.bounds.x; x++)
            for (int y = 0; y < grid.bounds.y; y++)
            {
                var cell = grid.GetGridData(x, y);
                cell.terrainType = (byte)(10 * x + y);
                cell.terrainState = unchecked((int)0x8733AA00) + x + y;
                cell.areaId = (ushort)(65535 - 10 * x - y);
            }
            using var stream = new IO.MemoryStream();
            using var writer = new IO.BinaryWriter(stream);
            if (scale == 1) grid.OnSave(writer);
            else grid.OnSaveScale(writer, scale);
            writer.Write(123456);
            stream.Position = 0;
            using var reader = new IO.BinaryReader(stream);
            Assert.AreEqual(size, reader.ReadInt32());
            for (int x = 0; x < 32 * 5 * scale / size; x++)
            for (int y = 0; y < 24 * 5 * scale / size; y++)
            {
                var original = grid.GetGridData(Math.Min(x / scale, grid.bounds.x - 1), Math.Min(y / scale, grid.bounds.y - 1));
                Assert.AreEqual(original.terrainType, reader.ReadByte());
                Assert.AreEqual(original.terrainState, reader.ReadInt32());
                Assert.AreEqual(original.areaId, reader.ReadUInt16());
            }
            Assert.AreEqual(grid.gridTextureName, reader.ReadString());
            Assert.AreEqual(123456, reader.ReadInt32());
            Assert.AreEqual(stream.Length, stream.Position);
        }

        [Test]
        public void DoubledPositionsMatchScaledModelCentersIncludingOddColumnsAndEdges()
        {
            var grid = MakeGrid();
            var source = MakeScenario();
            var copy = MapScenarioScale.Create(source, grid, 2);
            Assert.IsInstanceOf<Gate>(copy.citySet[7]);
            Assert.IsInstanceOf<Port>(copy.citySet[11]);
            source.citySet.ForEach(city =>
            {
                var next = copy.citySet[city.Id];
                var expected = grid.PositionToCoords(grid.CoordsToPosition(city.x, city.y) * 2);
                Assert.AreEqual(expected, new Vector2Int(next.x, next.y));
                Assert.AreEqual(city.x, next.x / 2);
                Assert.AreEqual(city.y, next.y / 2);
                Assert.AreEqual(city.rot, next.rot);
                Assert.AreNotSame(city, next);
            });
            Assert.AreEqual(9, copy.buildingSet[9].x);
            Assert.AreEqual(4, copy.buildingSet[9].y);
            Assert.AreEqual(5, copy.fireSet[2].srcCellPos.x);
            Assert.AreEqual(4, copy.fireSet[2].srcCellPos.y);
            Assert.AreEqual(7, copy.fireSet[2].cellPos.x);
            Assert.AreEqual(5, copy.fireSet[2].cellPos.y);
            Assert.AreEqual(4, source.buildingSet[9].x);
            Assert.AreEqual(2, source.fireSet[2].srcCellPos.x);
        }

        [Test]
        public void ExportedJsonKeepsIdsAndSourceMetadataWhileScalingMovement()
        {
            var source = MakeScenario();
            source.citySet[1].SetExtensionData("extraCityValue", 19);
            var copy = MapScenarioScale.Create(source, MakeGrid(), 2);
            Assert.IsNull(copy.FilePath);
            Assert.AreNotSame(copy.Info, source.Info);
            copy.Info.mapType = "放大图";
            copy.Info.overrides = null;
            copy.Info.dateTime = 55;
            string output = IO.Path.Combine(IO.Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".scenario.json");
            try
            {
                copy.Export(output);
                var json = JObject.Parse(IO.File.ReadAllText(output));
                Assert.AreEqual("放大图", (string)json["Info"]["mapType"]);
                Assert.AreEqual(19, (int)json["citySet"]["1"]["extraCityValue"]);
                Assert.AreEqual(7, (int)json["citySet"]["1"]["NeighborList"][0]);
                Assert.AreEqual(1, (int)json["citySet"]["7"]["BelongCity"]);
                Assert.AreEqual(15, (int)json["citySet"]["11"]["x"]);
                Assert.AreEqual(11, (int)json["citySet"]["11"]["y"]);
                var person = json["personSet"]["4"];
                Assert.AreEqual(1, (int)person["BelongCity"]);
                Assert.AreEqual(7, (int)person["CurrentCity"]);
                Assert.AreEqual(5, (int)person["BelongTroop"]);
                var troop = json["troopsSet"]["5"];
                Assert.AreEqual(4, (int)troop["Leader"]);
                CollectionAssert.AreEqual(new[] { 7, 5 }, troop["cell"].ToObject<int[]>());
                CollectionAssert.AreEqual(new[] { 9, 8 }, troop["missionTargetCell"].ToObject<int[]>());
                Assert.AreEqual(9, (int)troop["missionParams1"]);
                Assert.AreEqual(8, (int)troop["missionParams2"]);
            }
            finally { IO.File.Delete(output); }
            Assert.AreEqual("原图", source.Info.mapType);
            Assert.AreEqual("原剧本.json", source.FilePath);
            Assert.AreEqual("旧名:1", source.Info.overrides);
            Assert.AreEqual(12, source.Info.dateTime);
            Assert.AreEqual(7, source.citySet[11].x);
            Assert.AreEqual(3, source.troopsSet[5].cellPos.x);
            Assert.AreEqual(4, source.troopsSet[5].missionParams1);
        }

        [Test]
        public void OnlyMoveMissionsUseParametersAsCoordinatesAndFogTracksScaledCells()
        {
            var source = MakeScenario();
            source.troopsSet.Add(new Troop
            {
                Id = 3, missionType = (int)MissionType.PlayerTroopMovetoCell, missionParams1 = 1, missionParams2 = 0
            });
            source.troopsSet.Add(new Troop
            {
                Id = 6, missionType = (int)MissionType.TroopOccupyCity, missionTarget = 7,
                missionParams1 = 1200, missionParams2 = 45
            });
            source.fogExploredData = new[] { 1 << 31, 0 };
            var copy = MapScenarioScale.Create(source, MakeGrid(), 2);
            Assert.AreEqual(3, copy.troopsSet[3].missionParams1);
            Assert.AreEqual(1, copy.troopsSet[3].missionParams2);
            Assert.AreEqual(7, copy.troopsSet[6].missionTarget);
            Assert.AreEqual(1200, copy.troopsSet[6].missionParams1);
            Assert.AreEqual(45, copy.troopsSet[6].missionParams2);
            Assert.AreEqual(CellXY.Invalid, copy.troopsSet[6].missionTargetCellPos);
            for (int i = 0; i < 16 * 12; i++)
            {
                bool expected = (i / 12 / 2) * 6 + (i % 12 / 2) == 31;
                Assert.AreEqual(expected, (copy.fogExploredData[i >> 5] & (1 << (i & 31))) != 0);
            }
            CollectionAssert.AreEqual(new[] { 1 << 31, 0 }, source.fogExploredData);
        }

        [Test]
        public void InvalidPositionRejectsExportWithoutChangingEarlierObjects()
        {
            var source = MakeScenario();
            source.troopsSet[5].missionTargetCellPos = new CellXY(8, 2);
            var error = Assert.Throws<IO.InvalidDataException>(() => MapScenarioScale.Create(source, MakeGrid(), 2));
            StringAssert.Contains("部队目标 5", error.Message);
            Assert.AreEqual(2, source.citySet[1].x);
            Assert.AreEqual(1, source.citySet[1].y);
            Assert.AreEqual("原图", source.Info.mapType);
            Assert.AreEqual(4, source.buildingSet[9].x);
            Assert.AreEqual(3, source.troopsSet[5].cellPos.x);
            Assert.AreEqual(2, source.troopsSet[5].cellPos.y);
        }
    }
}
