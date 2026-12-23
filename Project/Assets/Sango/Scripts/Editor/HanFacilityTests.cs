using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Sango.EditorTools;
using Sango.Render.Model;
using UnityEditor;
using UnityEngine;

namespace Sango.Tests.EditMode
{
    public class HanFacilityTests
    {
        const string Folder = "Assets/Mods/Content/Assets/Model/Prefab/";

        static JObject Types()
        {
            string path = System.IO.Path.Combine(Application.dataPath, "../../Build/Content/Data/Common/BuildingTypes.json");
            return (JObject)JObject.Parse(System.IO.File.ReadAllText(path))["BuildingTypes"];
        }

        static Mesh ReadMesh(string asset)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/" + asset);
            Assert.IsNotNull(prefab, asset);
            Assert.IsNotNull(prefab.GetComponent<BuildingModel>(), asset);
            return prefab.transform.Find("default").GetComponent<MeshFilter>().sharedMesh;
        }

        [Test]
        public void AllConfiguredModelsAreBakedIncludingSitesLinksAndPlot()
        {
            var ids = new HashSet<string> { "4622" };
            var finished = new HashSet<string>();
            foreach (var item in Types().Properties())
            {
                var type = item.Value;
                if (type["model"] == null) continue;
                string asset = (string)type["model"];
                Assert.IsTrue(finished.Add(asset), "Duplicate finished model " + item.Name + " " + asset);
                foreach (string key in new[] { "model", "modelCreate", "modelBroken", "modelLink" })
                {
                    string path = (string)type[key];
                    if (string.IsNullOrEmpty(path)) continue;
                    Assert.IsNotNull(ReadMesh(path), path);
                    ids.Add(System.IO.Path.GetFileNameWithoutExtension(path));
                }
            }
            CollectionAssert.AreEquivalent(ids, HanFacilityBaker.Models);
            HanFacilityBaker.Validate();
        }

        [TestCase(32,51,52)]
        [TestCase(33,53,54)]
        [TestCase(34,55,56)]
        [TestCase(35,57,58)]
        [TestCase(36,59,60)]
        [TestCase(37,61,62)]
        [TestCase(38,63,64)]
        public void UpgradeLinksHaveDistinctGeometry(int kind, int second, int third)
        {
            var types = Types();
            int[] ids = { kind, second, third, 0 };
            var meshes = new List<Mesh>();
            for(int level = 1; level <= 3; ++level)
            {
                var entry = types[ids[level - 1].ToString()];
                Assert.AreEqual(kind, (int)entry["kind"]);
                Assert.AreEqual(level, (int)entry["level"]);
                Assert.AreEqual(ids[level], (int?)entry["nextId"] ?? 0);
                var mesh = ReadMesh((string)entry["model"]);
                Assert.AreNotSame(mesh, ReadMesh((string)entry["modelCreate"]));
                foreach (var previous in meshes)
                {
                    Assert.AreNotSame(previous, mesh);
                    Assert.IsFalse(previous.vertices.SequenceEqual(mesh.vertices), mesh.name);
                }
                meshes.Add(mesh);
            }
        }

        [Test]
        public void FacilitySwatchesHaveSeparatePaddedUVs()
        {
            var regions = new List<Rect>();
            for (int id = 0; id <= (int)HanCityMesh.Paddy; ++id)
            {
                var surface = (HanCityAtlas.Surface)id;
                Vector2 low = HanFacilityAtlas.UV(surface, 0, 0);
                Vector2 high = HanFacilityAtlas.UV(surface, 1, 1);
                const float margin = 12f / 2048;
                var region = Rect.MinMaxRect(low.x-margin, low.y-margin, high.x+margin, high.y+margin);
                Assert.IsTrue(region.xMin >= 0 && region.yMin >= 0 && region.xMax <= 1 && region.yMax <= 1, surface.ToString());
                Assert.IsFalse(regions.Any(r => r.Overlaps(region)), surface.ToString());
                regions.Add(region);
            }
        }

        // 按俯视投影面积核对主色，避免升级时只剩零星装饰还在使用对应材质。
        static float TopArea(string id, HanCityAtlas.Surface surface)
        {
            Mesh mesh = ReadMesh("Assets/Model/Prefab/" + id + ".prefab");
            var low = HanFacilityAtlas.UV(surface, 0, 0);
            var high = HanFacilityAtlas.UV(surface, 1, 1);
            var p = mesh.vertices;
            var t = mesh.triangles;
            var uv = mesh.uv;
            float area = 0;
            for (int i = 0; i < t.Length; i += 3)
            {
                int a = t[i], b = t[i+1], c = t[i+2];
                Vector2 center = (uv[a] + uv[b] + uv[c]) / 3;
                if (center.x >= low.x && center.x <= high.x && center.y >= low.y && center.y <= high.y)
                    area += Mathf.Max(0, Vector3.Cross(p[b]-p[a], p[c]-p[a]).y) * .5f;
            }
            return area;
        }

        [Test]
        public void MarketsAndFieldsKeepTheirColorsAtEveryLevel()
        {
            foreach (string id in new[] { "4610", "4703", "market_3", "4695" })
                Assert.Greater(TopArea(id, HanCityMesh.Linen), 45f, id);
            foreach (string id in new[] { "4626", "4705", "farm_3", "4701" })
                Assert.Greater(TopArea(id, HanCityMesh.Paddy), 60f, id);
        }

        [Test]
        public void TaijiStoneIsExclusiveToTheMaze()
        {
            foreach (var stone in new[] { HanCityMesh.WhiteStone, HanCityMesh.BlackStone })
            {
                Assert.Greater(TopArea("stone_maze", stone), 15f);
                Assert.AreEqual(0, TopArea("taigutai", stone));
                Assert.AreEqual(0, TopArea("junyuetai", stone));
            }
        }

        [Test]
        public void MilitaryPrefabsKeepTheirForceFlags()
        {
            foreach (var id in new[] { "4304", "4310", "4312", "4487", "lianlulou", "toushitai", "taigutai", "junyuetai" })
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + id + ".prefab");
                var flags = go.GetComponent<BuildingBaseModel>().flags;
                Assert.IsNotEmpty(flags, id);
                foreach (var flag in flags)
                {
                    Assert.IsTrue(flag && flag.transform.IsChildOf(go.transform), id);
                    Assert.Greater(Mathf.Abs(flag.transform.localPosition.z), 4f, id);
                }
            }
        }
    }
}
