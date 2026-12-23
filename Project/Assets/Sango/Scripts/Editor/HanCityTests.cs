using NUnit.Framework;
using Sango.Core;
using Sango.EditorTools;
using Sango.Render.Model;
using UnityEditor;
using UnityEngine;

namespace Sango.Tests.EditMode
{
    public class HanCityTests
    {
        const string Folder = "Assets/Mods/Content/Assets/Model/Prefab/";

        static readonly string[] Regions = { "Hebei", "Central", "Liang", "Jiangdong", "Shu", "Nanzhong" };

        [TestCase("city/han_", "Capital")]
        [TestCase("gate/han_Pass_", "Lv1")]
        [TestCase("port/han_Port_", null)]
        public void BakedFacesHaveAreaAndConsistentWinding(string prefix, string extra)
        {
            var variants = new System.Collections.Generic.List<string>(Regions);
            if (extra != null) variants.Add(extra);
            if (prefix == "city/han_")
            {
                foreach (var area in variants.ToArray())
                foreach (var suffix in new[] { "_Small", "", "_Large" })
                foreach (var condition in new[] { "", "_Damaged", "_Ruined" })
                    if (suffix != "" || condition != "") variants.Add(area + suffix + condition);
            }
            foreach (string variant in variants)
            {
                string path = "Assets/Mods/Content/Assets/Model/Mesh/" + prefix + variant + ".asset";
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                Assert.IsNotNull(mesh, path);
                var points = mesh.vertices;
                var normals = mesh.normals;
                var indices = mesh.triangles;
                Assert.AreEqual(points.Length, mesh.uv.Length);
                if (prefix == "city/han_") CheckArchedGates(mesh, points);
                for (int i = 0; i < indices.Length; i += 3)
                {
                    int a = indices[i], b = indices[i+1], c = indices[i+2];
                    Vector3 face = Vector3.Cross(points[b]-points[a], points[c]-points[a]);
                    if (face.sqrMagnitude < 1e-9f || Vector3.Dot(face, normals[a]) <= 0 ||
                        Vector3.Dot(face, normals[b]) <= 0 || Vector3.Dot(face, normals[c]) <= 0)
                        Assert.Fail($"{path} has an invalid face at triangle {i / 3}");
                }
            }
        }

        static void CheckArchedGates(Mesh mesh, Vector3[] points)
        {
            var min = HanCityAtlas.UV(HanCityAtlas.Surface.Gate, 0, 0);
            var max = HanCityAtlas.UV(HanCityAtlas.Surface.Gate, 1, 1);
            var uv = mesh.uv;
            // 前后两座门的内外两面都必须有完整的弧顶，避免只改了城外的一面。
            float[] crown = new float[4], mid = new float[4], shoulder = new float[4];
            for (int i = 0; i < points.Length; i++)
            {
                if (uv[i].x < min.x || uv[i].x > max.x || uv[i].y < min.y || uv[i].y > max.y) continue;
                Vector3 p = points[i];
                int face = (p.x > 0 ? 2 : 0) + (Mathf.Abs(p.x) > 17 ? 1 : 0);
                float x = Mathf.Abs(p.z);
                if (x < .1f) crown[face] = Mathf.Max(crown[face], p.y);
                if (x > 2 && x < 2.6f) mid[face] = Mathf.Max(mid[face], p.y);
                if (x > 3.2f) shoulder[face] = Mathf.Max(shoulder[face], p.y);
            }
            for (int i = 0; i < 4; i++)
            {
                Assert.Greater(shoulder[i], 1.5f, mesh.name);
                Assert.Greater(mid[i], shoulder[i] + .6f, mesh.name);
                Assert.Greater(crown[i], mid[i] + .35f, mesh.name);
            }
        }

        [Test]
        public void CitySizeAndConditionHaveSeparateThresholds()
        {
            var city = new City { CityLevelTypeId = 1 };
            foreach (var limit in new[] { 2400, 2999, 3000, 3999, 4000, 5000 })
            {
                city.durabilityLimit = limit;
                Assert.AreEqual(limit < 3000 ? 1 : limit < 4000 ? 2 : 3, CityModel.SizeTier(city));
            }
            city.durabilityLimit = 2400;
            city.CityLevelTypeId = 2;
            Assert.AreEqual(2, CityModel.SizeTier(city));
            city.CityLevelTypeId = 4;
            Assert.AreEqual(3, CityModel.SizeTier(city));
            Assert.AreEqual(0, CityModel.DamageTier(0, 0));
            Assert.AreEqual(0, CityModel.DamageTier(2501, 5000));
            Assert.AreEqual(1, CityModel.DamageTier(2500, 5000));
            Assert.AreEqual(1, CityModel.DamageTier(1251, 5000));
            Assert.AreEqual(2, CityModel.DamageTier(1250, 5000));
            Assert.AreEqual(2, CityModel.DamageTier(0, 5000));
        }

        [TestCase("p_city_1")]
        [TestCase("p_city_2")]
        public void CityStagesKeepFootprintAndRecoverOnReuse(string prefab)
        {
            var root = PrefabUtility.LoadPrefabContents(Folder + prefab + ".prefab");
            try
            {
                var model = root.GetComponent<CityModel>();
                var filter = model.flashRenderers[0].GetComponent<MeshFilter>();
                var footprint = root.GetComponent<BoxCollider>().size;
                var anchor = model.flags[1].transform.localPosition;
                var city = new City { CityLevelType = new CityLevelType { Id = 1 } };
                var regions = prefab == "p_city_1" ? Regions : new[] { "Capital" };
                for (int r = 0; r < regions.Length; r++)
                {
                    city.province = new Province { Id = 1, RegionId = r+1 };
                    float width = 0;
                    for (int size = 1; size <= 3; size++)
                    {
                        city.durabilityLimit = 1000 + 1000*size;
                        string suffix = size == 1 ? "_Small" : size == 2 ? "" : "_Large";
                        foreach (int hp in new[] { 100, 50, 25, 50, 100 })
                        {
                            city.durability = city.DurabilityLimit * hp / 100;
                            model.Init(city);
                            Mesh mesh = filter.sharedMesh;
                            string state = hp == 25 ? "_Ruined" : hp == 50 ? "_Damaged" : "";
                            Assert.AreEqual("han_" + regions[r] + suffix + state, mesh.name);
                            Assert.AreEqual(1, mesh.subMeshCount);
                            Assert.LessOrEqual(mesh.bounds.extents.x + Mathf.Abs(mesh.bounds.center.x), footprint.x/2+.001f, mesh.name);
                            Assert.LessOrEqual(mesh.bounds.extents.z + Mathf.Abs(mesh.bounds.center.z), footprint.z/2+.001f, mesh.name);
                            Assert.AreEqual(Vector3.Scale(anchor, filter.transform.localScale), model.flags[1].transform.localPosition);
                        }
                        Assert.Greater(filter.transform.localScale.x, width);
                        width = filter.transform.localScale.x;
                    }
                }
                Assert.AreEqual(anchor, model.flags[1].transform.localPosition);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        [Test]
        public void MinorPassUsesBakedMesh()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "p_gate_lv1.prefab");
            var filter = prefab.GetComponentInChildren<MeshFilter>();
            Assert.AreEqual("han_Pass_Lv1", filter.sharedMesh.name);
            Assert.AreEqual("mat_han_city", filter.GetComponent<MeshRenderer>().sharedMaterial.name);
        }

        [Test]
        public void MapBuildingsBindTheSharedAtlasAndFineOutline()
        {
            const string model = "Assets/Mods/Content/Assets/Model/";
            var material = AssetDatabase.LoadAssetAtPath<Material>(model + "Materials/mat_han_city.mat");
            var atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(model + "Texture/tex_han_city.png");
            Assert.IsNotNull(atlas);
            Assert.AreSame(atlas, material.GetTexture("_BaseMap"));
            Assert.Greater(atlas.mipmapCount, 1);
            Assert.That(material.GetFloat("_OutlineWidth"), Is.InRange(.01f, .5f));
            foreach (string name in new[] { "p_city_1", "p_city_2", "p_gate_lv1", "p_gate_lv2", "p_port" })
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + name + ".prefab");
                var city = prefab.GetComponent<CityModel>();
                Assert.IsNotNull(city, name);
                var filter = new SerializedObject(city).FindProperty("fortress").objectReferenceValue as MeshFilter;
                Assert.IsNotNull(filter, name);
                Assert.AreSame(material, filter.GetComponent<MeshRenderer>().sharedMaterial, name);
            }
        }

        [TestCase("p_city_1", "han_", 5)]
        [TestCase("p_city_2", "han_Capital", 5)]
        [TestCase("p_gate_lv2", "han_Pass_", 3)]
        [TestCase("p_port", "han_Port_", 2)]
        public void PrefabsKeepMapInteractionsAndSwitchRegions(string prefab, string prefix, int flagCount)
        {
            // 通过基类调用，与 BuildingBaseRender 的加载回调和对象池复用一致。
            var root = PrefabUtility.LoadPrefabContents(Folder + prefab + ".prefab");
            try
            {
                var model = root.GetComponent<BuildingBaseModel>();
                Assert.AreEqual(flagCount, model.flags.Length);
                Assert.AreEqual(1, model.flashRenderers.Length);
                var renderer = model.flashRenderers[0];
                Assert.AreEqual(root.layer, renderer.gameObject.layer);
                Assert.AreEqual(1, renderer.sharedMaterials.Length);
                Assert.IsTrue(renderer.sharedMaterial.HasProperty("_FlashFactor"));
                Assert.IsNotNull(renderer.sharedMaterial.GetTexture("_BaseMap"));
                Assert.IsFalse(ShaderUtil.ShaderHasError(renderer.sharedMaterial.shader));

                var filter = renderer.GetComponent<MeshFilter>();
                var original = filter.sharedMesh;
                var footprint = root.GetComponent<BoxCollider>().size;
                City place = new City();
                if (prefab == "p_gate_lv2") place = new Gate();
                if (prefab == "p_port") place = new Port();
                for (int i = 1; i <= Regions.Length; ++i)
                {
                    place.province = new Province { Id = 1, RegionId = i };
                    model.Init(place);
                    var mesh = filter.sharedMesh;
                    Assert.AreEqual(prefab == "p_city_2" ? prefix : prefix + Regions[i-1], mesh.name);
                    Assert.AreEqual(1, mesh.subMeshCount);
                    // 关隘与港口的网格节点有 90 度转向，在预制体坐标系检查占地。
                    foreach (var vertex in mesh.vertices)
                    {
                        var p = root.transform.InverseTransformPoint(filter.transform.TransformPoint(vertex));
                        if (Mathf.Abs(p.x) > footprint.x*.5f + .001f || Mathf.Abs(p.z) > footprint.z*.5f + .001f)
                            Assert.Fail($"{mesh.name} exceeds its map footprint at {p}");
                    }
                    foreach (var flag in model.flags) Assert.IsFalse(flag.gameObject.activeSelf);
                }

                model.Init(new City { province = new Province { Id = 2, RegionId = 99 } });
                Assert.AreSame(original, filter.sharedMesh);
                model.Init(new City { province = new Province { Id = 3, RegionId = 5 } });
                model.Init(new City());
                Assert.AreSame(original, filter.sharedMesh);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}
