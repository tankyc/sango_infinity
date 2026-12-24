using NUnit.Framework;
using Sango.Core;
using Sango.Tools;

namespace Sango.Tests.EditMode
{
    public sealed class MapRouteAuditTests
    {
        static Scenario Sample()
        {
            var scene = new Scenario { CommonData = new ScenarioCommonData() };
            var types = scene.CommonData.BuildingTypes;
            types.Add(new BuildingType { Id = 1, kind = (byte)BuildingKindType.City });
            types.Add(new BuildingType { Id = 2, kind = (byte)BuildingKindType.Gate });
            types.Add(new BuildingType { Id = 3, kind = (byte)BuildingKindType.Port });
            types.Add(new BuildingType { Id = 4, kind = (byte)BuildingKindType.LittleCity });
            scene.citySet.Add(new City { Id = 1, Name = "增城", BuildingTypeId = 1, NeighborList_list = new[] { 7 } });
            scene.citySet.Add(new City { Id = 4, Name = "揭阳城", BuildingTypeId = 4, NeighborList_list = new[] { 7 } });
            scene.citySet.Add(new Gate { Id = 7, Name = "甲关", BuildingTypeId = 2,
                BelongCityId = 1, NeighborList_list = new[] { 1, 4 } });
            scene.citySet.Add(new Port { Id = 8, Name = "乙港", BuildingTypeId = 3, BelongCityId = 4 });
            return scene;
        }

        [Test]
        public void OnlyMainCitiesNeedRoutesAndIntermediateGatesAreKept()
        {
            Assert.IsEmpty(MapRouteAudit.Scan(null));
            Assert.IsEmpty(MapRouteAudit.Scan(new Scenario()));
            var scene = Sample();
            Assert.IsEmpty(MapRouteAudit.Scan(scene, new[] { ("甲关", "乙港"), ("乙港", "揭阳城"), ("揭阳城", "增城") }));
            Assert.Zero(scene.citySet[1].NeighborList.Count, "Scan must not bind or mutate live links");
            Assert.IsNull(scene.citySet[7].BelongCity);
            Assert.IsEmpty(scene.cityPathMap);
        }

        [Test]
        public void DuplicateLogsCollapseAndOnlyTheBlockedDirectionIsReported()
        {
            var scene = Sample();
            MapEditor.BindCityReferences(scene);
            City a = scene.citySet[1], b = scene.citySet[4], gate = scene.citySet[7];
            Assert.NotNull(scene.FindShortestPath(a, b));
            MapEditor.SetNeighbor(gate, b, -1);
            var routes = new[] { ("增城", "揭阳城"), ("揭阳城", "增城"), (" 增城 ", "揭阳城") };
            var issues = MapRouteAudit.Scan(scene, routes);
            var logs = issues.FindAll(i => i.Message.Contains("日志"));
            Assert.AreEqual(1, logs.Count);
            Assert.AreSame(a, logs[0].From);
            Assert.AreSame(b, logs[0].To);
            Assert.IsTrue(issues.Exists(i => i.Message.Contains("单向") && i.From == b && i.To == gate));
            Assert.IsTrue(issues.Exists(i => i.Message.Contains("路网") && i.From == a && i.To == b));
            Assert.AreEqual(1, scene.cityPathMap.Count, "Do not use or flush the runtime path cache");
            MapEditor.SetNeighbor(gate, b, 1);
            Assert.IsEmpty(MapRouteAudit.Scan(scene, routes));
        }

        [Test]
        public void InvalidSourceEdgesRemainVisibleAfterBindingAndAreNeverRewritten()
        {
            var scene = Sample();
            var city = scene.citySet[1];
            int[] raw = { 1, 7, 7, -5, 0, 60000 };
            city.NeighborList_list = raw;
            MapEditor.BindCityReferences(scene);
            var issues = MapRouteAudit.Scan(scene);
            Assert.AreEqual(3, issues.Count);
            Assert.IsTrue(issues.Exists(i => i.Message.Contains("自身")));
            Assert.IsTrue(issues.Exists(i => i.Message.Contains("重复")));
            Assert.IsTrue(issues.Exists(i => i.Message.Contains("3 个无效邻接")));
            Assert.AreSame(raw, city.NeighborList_list);
            CollectionAssert.AreEqual(new[] { 1, 7, 7, -5, 0, 60000 }, city.NeighborList_list);
            CollectionAssert.AreEqual(new[] { scene.citySet[7] }, city.NeighborList.objects);
        }

        [TestCase(0)]
        [TestCase(7)]
        [TestCase(8)]
        [TestCase(900)]
        public void UnknownNamesAndInvalidGateParentsNeverInventDestinations(int parentId)
        {
            var scene = Sample();
            scene.citySet[8].BelongCityId = parentId;
            scene.citySet[7].Name = "增城";
            var issues = MapRouteAudit.Scan(scene, new[] { ("增城", "失落城"), ("乙港", "揭阳城") });
            Assert.IsTrue(issues.Exists(i => i.From == scene.citySet[8] && i.Message.Contains("关港上级")));
            Assert.IsTrue(issues.Exists(i => i.From == null && i.To == null && i.Message.Contains("同名") && i.Message.Contains("找不到失落城")));
            Assert.IsTrue(issues.Exists(i => i.From == null && i.To == scene.citySet[4] && i.Message.Contains("找不到主城")));
            Assert.AreEqual(parentId, scene.citySet[8].BelongCityId);
        }

        [Test]
        public void MultipleIslandsProduceOneSummaryWithAnUnreachableExample()
        {
            var scene = Sample();
            scene.citySet.Add(new City { Id = 12, Name = "东岛", BuildingTypeId = 1 });
            scene.citySet.Add(new City { Id = 19, Name = "西岛", BuildingTypeId = 1 });
            var issues = MapRouteAudit.Scan(scene);
            Assert.AreEqual(1, issues.Count);
            StringAssert.Contains("2 城", issues[0].Message);
            Assert.AreSame(scene.citySet[1], issues[0].From);
            Assert.IsTrue(issues[0].To.Id == 12 || issues[0].To.Id == 19);
        }
    }
}
