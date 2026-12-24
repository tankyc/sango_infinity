using System.Collections.Generic;
using NUnit.Framework;
using Sango.Core;
using Sango.Render;
using Sango.Tools;

namespace Sango.Tests.EditMode
{
    public sealed class MapIslandAuditTests
    {
        const int Width = 11, Height = 9;
        readonly MapGrid.GridData[,] cells = new MapGrid.GridData[Width, Height];
        Scenario scenario;

        [SetUp]
        public void Prepare()
        {
            scenario = new Scenario();
            scenario.citySet.Add(new City { Id = 1, x = 1, y = 1 });
            scenario.citySet.Add(new City { Id = 2, x = 8, y = 6 });
            for (int x = 0; x < Width; ++x)
            for (int y = 0; y < Height; ++y)
                cells[x, y] = new MapGrid.GridData { areaId = 2 };
            cells[1, 1].areaId = cells[1, 2].areaId = cells[1, 3].areaId = cells[1, 4].areaId = 1;
        }

        List<MapIslandAudit.Issue> Scan(int border = 0, ISet<int> locked = null) =>
            MapIslandAudit.Scan(Width, Height, (x, y) => cells[x, y], scenario, border, locked);

        [Test]
        public void OddColumnsJoinAcrossTerrainTypesAndResultsStartWithSmallBlocks()
        {
            cells[4, 3].areaId = cells[5, 2].areaId = cells[6, 3].areaId = 1;
            cells[5, 2].terrainType = 255;
            cells[5, 4].areaId = 1;
            var report = Scan();
            Assert.AreEqual(2, report.Count);
            Assert.AreEqual(1, report[0].Size);
            CollectionAssert.AreEqual(new[] { 5 * Height + 4 }, report[0].Indices);
            Assert.AreEqual(3, report[1].Size);
            CollectionAssert.AreEquivalent(new[] { 4 * Height + 3, 5 * Height + 2, 6 * Height + 3 }, report[1].Indices);
            Assert.AreEqual(1, report[1].Area);
            Assert.AreEqual(2, report[0].Suggested);
            Assert.AreEqual(2, report[1].Suggested);
            Assert.AreEqual(1, cells[5, 2].areaId, "Preview must not change the map");
            Assert.AreEqual(255, cells[5, 2].terrainType);
        }

        [Test]
        public void CityInsideSmallerPartDoesNotMakeItTheLargest()
        {
            for (int x = 5; x <= 7; ++x)
            for (int y = 2; y <= 4; ++y)
                cells[x, y].areaId = 1;
            var report = Scan();
            Assert.AreEqual(1, report.Count);
            Assert.AreEqual(4, report[0].Size);
            Assert.Zero(report[0].Suggested);
            StringAssert.Contains("据点", report[0].Reason);
        }

        [Test]
        public void FragmentsLargerThanFiveHaveCompleteIndices()
        {
            for (int x = 1; x <= 2; ++x)
            for (int y = 1; y <= 4; ++y)
                cells[x, y].areaId = 1;
            for (int x = 5; x <= 6; ++x)
            for (int y = 2; y <= 4; ++y)
                cells[x, y].areaId = 1;
            var report = Scan();
            Assert.AreEqual(1, report.Count);
            Assert.AreEqual(6, report[0].Size);
            Assert.AreEqual(6, report[0].Indices.Length);
            Assert.AreEqual(2, report[0].Suggested);
        }

        [TestCase(5, 3)]
        [TestCase(5, 4)]
        [TestCase(4, 3)]
        public void MapFixProtectsAFragmentAndItsNeighbors(int x, int y)
        {
            cells[5, 3].areaId = cells[5, 4].areaId = 1;
            Assert.AreEqual(2, Scan()[0].Suggested);
            var report = Scan(locked: new HashSet<int> { x * Height + y });
            Assert.AreEqual(1, report.Count);
            Assert.Zero(report[0].Suggested);
            StringAssert.Contains("MapFix", report[0].Reason);
        }

        [Test]
        public void ACityOnAnotherOwnersFragmentBlocksAdvice()
        {
            cells[5, 3].areaId = 1;
            scenario.citySet.Add(new Gate { Id = 3, x = 5, y = 3 });
            var report = Scan();
            Assert.AreEqual(1, report.Count);
            Assert.Zero(report[0].Suggested);
            StringAssert.Contains("据点", report[0].Reason);
        }

        [Test]
        public void WithoutScenarioReportOnlyStrictlySmallerFragmentsWithoutAdvice()
        {
            scenario = null;
            cells[4, 4].areaId = 1;
            var report = Scan();
            Assert.AreEqual(1, report.Count);
            Assert.AreEqual(4, report[0].X);
            Assert.AreEqual(4, report[0].Y);
            Assert.Zero(report[0].Suggested);
        }

        [Test]
        public void EqualLargestBlocksAreAllMainRegardlessOfCityLocation()
        {
            for (int y = 1; y <= 4; ++y) cells[4, y].areaId = 1;
            Assert.IsEmpty(Scan());
            cells[6, 7].areaId = 1;
            var report = Scan();
            Assert.AreEqual(1, report.Count);
            Assert.AreEqual(1, report[0].Size);
            Assert.AreEqual(2, report[0].Suggested);
        }

        [Test]
        public void EmptyInvalidMixedAndClippedEdgesCannotProveOwnership()
        {
            cells[5, 4].areaId = 1;
            cells[5, 5].areaId = 0;
            Assert.Zero(Scan()[0].Suggested);
            cells[5, 5].areaId = 3;
            scenario.citySet.Add(new City { Id = 3, x = 5, y = 5 });
            Assert.Zero(Scan()[0].Suggested);
            cells[5, 5].areaId = 2;
            scenario.citySet.Remove(2);
            Assert.Zero(Scan()[0].Suggested);
            scenario.citySet.Add(new City { Id = 2, x = 8, y = 6 });
            cells[5, 4].areaId = 2;
            cells[0, 6].areaId = 1;
            Assert.Zero(Scan()[0].Suggested);
            Assert.IsEmpty(Scan(border: 1));
            cells[1, 6].areaId = 1;
            Assert.Zero(Scan(border: 1)[0].Suggested);
            Assert.IsEmpty(Scan(border: Height));
        }

        [Test]
        public void NestedFragmentsCannotExchangeOwnersEvenWithASingleBorderId()
        {
            for (int x = 0; x < Width; ++x)
            for (int y = 0; y < Height; ++y)
                cells[x, y].areaId = 1;
            for (int x = 8; x <= 10; ++x)
            for (int y = 5; y <= 7; ++y) cells[x, y].areaId = 2;
            for (int x = 3; x <= 5; ++x)
            for (int y = 3; y <= 5; ++y)
                if (x != 4 || y != 4) cells[x, y].areaId = 2;
            var report = Scan();
            Assert.AreEqual(2, report.Count);
            Assert.AreEqual(1, report[0].Size);
            Assert.AreEqual(8, report[1].Size);
            Assert.IsTrue(report.TrueForAll(i => i.Suggested == 0));
        }

        [Test]
        public void ThousandsOfTiedSingleHexesReadOnceAndDoNotFloodTheReport()
        {
            const int w = 144, h = 96;
            var sample = new MapGrid.GridData();
            int reads = 0;
            MapGrid.GridData Read(int x, int y)
            {
                ++reads;
                sample.areaId = (ushort)(1 + (x + 2 * (y - x / 2)) % 3);
                return sample;
            }
            var report = MapIslandAudit.Scan(w, h, Read, null, 0);
            Assert.AreEqual(w * h, reads);
            Assert.IsEmpty(report);
        }
    }
}
