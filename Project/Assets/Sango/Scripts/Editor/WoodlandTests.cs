using NUnit.Framework;
using Sango.Render;
using UnityEditor;
using UnityEngine;

namespace Sango.Tests.EditMode
{
    public class WoodlandTests
    {
        const string Root = "Assets/Mods/Content/Assets/Model/";

        [Test]
        public void LegacyModelTableKeepsOccupiedIdsAndOnlyInheritsExtraPlants()
        {
            var content = System.IO.Path.Combine(Application.dataPath, "../../Build/Content/Data/Model/ModelConfig.json");
            string json = System.IO.File.ReadAllText(content);
            var defaults = Sango.Core.GameData.ParseModelConfigs(json);
            foreach (int id in new[] { 95, 96, 97 })
            {
                var plant = defaults.Get(id);
                Assert.AreEqual(MapModels.ObjTypePlant, plant.modelType);
                Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/" + plant.model));
            }

            const string mod = @"{""96"":{""Id"":96,""modelType"":1,""model"":""mod.prefab""}}";
            var merged = Sango.Core.GameData.ParseModelConfigs(mod, json);
            Assert.AreEqual(3, merged.Count);
            Assert.AreEqual(defaults.Get(95).model, merged.Get(95).model);
            Assert.AreEqual("mod.prefab", merged.Get(96).model);
            Assert.AreEqual(defaults.Get(97).model, merged.Get(97).model);
        }

        [Test]
        public void GrovesShareSeasonalMaterialsAndKeepEditorColliders()
        {
            var spring = AssetDatabase.LoadAssetAtPath<Material>(Root+"Materials/mat_woodland_spring.mat");
            foreach (var season in new[]{"spring","summer","autumn","winter"})
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(Root+"Materials/mat_woodland_"+season+".mat");
                Assert.IsNotNull(m,season);
                Assert.AreEqual("Sango/tree_urp",m.shader.name);
                Assert.IsFalse(ShaderUtil.ShaderHasError(m.shader));
                Assert.IsTrue(m.enableInstancing);
                Assert.IsFalse(m.GetShaderPassEnabled("SRPDefaultUnlit"));
                var atlas = m.GetTexture("_BaseMap");
                Assert.AreEqual("tex_woodland_"+season,atlas.name);
                Assert.Greater(atlas.mipmapCount,1);
            }
            foreach (var id in new[]{"1","2","3","4","5","6","7","8","9","10","bamboo","willow","maple"})
            {
                var go=AssetDatabase.LoadAssetAtPath<GameObject>(Root+"Prefab/p_tree_"+id+".prefab");
                Assert.IsNotNull(go, id);
                Assert.IsNotNull(go.GetComponent<Collider>(), id);
                var filter=go.GetComponentInChildren<MeshFilter>();
                Assert.AreSame(spring,filter.GetComponent<MeshRenderer>().sharedMaterial);
                var mesh=filter.sharedMesh;
                Assert.AreEqual(1,mesh.subMeshCount);
                Assert.AreEqual(mesh.vertexCount,mesh.uv.Length);
                Assert.AreEqual(mesh.vertexCount,mesh.normals.Length);
                Assert.That(mesh.triangles.Length/3,Is.InRange(1,72));
            }
        }

        [Test]
        public void PlantCullingMatchesUnityAfterTurningCameraInSameRect()
        {
            var camera = new GameObject("Plant culling test").AddComponent<Camera>();
            bool edit = Sango.Tools.MapEditor.IsEditOn;
            try
            {
                Sango.Tools.MapEditor.IsEditOn = false;
                var view = new Sango.Tools.Rect(0, 0, 500, 500);
                var render = new MapRender();
                render.mapCamera = new MapCamera(render) { camera = camera };
                var map = new MapModels(render)
                {
                    modelInstanceDatas = new MapModels.ModelInstanceData[5],
                    staticObjectsQuadTree = new Sango.Tools.QuadTree2D<Sango.Core.IMapManageObject>(view, 4)
                };
                for (int i = 0; i < 5; i++) map.modelInstanceDatas[i] = new MapModels.ModelInstanceData();
                var random = new System.Random(653);
                var bounds = new Bounds[600];
                for (int i = 0; i < bounds.Length; i++)
                {
                    var center = new Vector3(random.Next(500), random.Next(75), random.Next(500));
                    float scale = .35f + (float)random.NextDouble();
                    bounds[i] = new Bounds(center, Vector3.one * (64 * (1 + scale)));
                    map.CreateModel(0, MapModels.ObjTypePlant, 0, 5, center, Vector3.zero, Vector3.one * scale);
                }
                camera.transform.position = new Vector3(91, 117, 158);
                camera.aspect = 1.777f;
                camera.fieldOfView = 30;
                foreach (int yaw in new[] { 12, 55, 170, -110 })
                {
                    camera.transform.rotation = Quaternion.Euler(39, yaw, 0);
                    var planes = GeometryUtility.CalculateFrustumPlanes(camera);
                    int expected = 0;
                    foreach (var box in bounds) if (GeometryUtility.TestPlanesAABB(planes, box)) expected++;
                    map.Update(view);
                    Assert.AreEqual(expected, map.modelInstanceDatas[4].showCount, "yaw=" + yaw);
                }
            }
            finally
            {
                Sango.Tools.MapEditor.IsEditOn = edit;
                UnityEngine.Object.DestroyImmediate(camera.gameObject);
            }
        }

        [Test]
        public void PlantViewInvalidatesOnMovementInsertionAndClear()
        {
            var view=new Sango.Tools.Rect(0,0,100,100);
            var map=new MapModels(null)
            {
                modelInstanceDatas=new MapModels.ModelInstanceData[5],
                staticObjectsQuadTree=new Sango.Tools.QuadTree2D<Sango.Core.IMapManageObject>(new Sango.Tools.Rect(0,0,500,500),4)
            };
            for(int i=0;i<5;i++) map.modelInstanceDatas[i]=new MapModels.ModelInstanceData();
            var trees=map.modelInstanceDatas[4];
            bool edit=Sango.Tools.MapEditor.IsEditOn;
            try
            {
                Sango.Tools.MapEditor.IsEditOn=false;
                void Plant(float z) => map.CreateModel(0,MapModels.ObjTypePlant,0,5,new Vector3(50,0,z),Vector3.zero,Vector3.one);
                Plant(50);
                Plant(230);
                map.Update(view);
                Assert.AreEqual(1,trees.showCount);
                map.Update(view);
                Assert.AreEqual(1,trees.showCount);
                Plant(70);
                map.Update(view);
                Assert.AreEqual(2,trees.showCount);
                view.Set(200,0,100,100);
                map.Update(view);
                Assert.AreEqual(1,trees.showCount);
                Assert.AreEqual(230,trees._matrixes[0].m23);
                map.ClearAllModels();
                map.Update(view);
                Assert.AreEqual(0,trees.showCount);
            }
            finally { Sango.Tools.MapEditor.IsEditOn=edit; }
        }

        [TestCase(95)]
        [TestCase(96)]
        [TestCase(97)]
        public void AddedGrovesHaveWind(int id)
        {
            Assert.IsTrue(MapModels.TryGetDefaultPlantWind(id,out var cfg));
            Assert.Greater(cfg.height,0);
            Assert.Greater(cfg.amplitude,0);
            Assert.Greater(cfg.speed,0);
        }

        [TestCase(0f,1f)]
        [TestCase(90f,.4f)]
        [TestCase(-143.6f,2.7f)]
        public void PlantMatrixMatchesUnity(float angle, float scale)
        {
            var batch=new MapModels.ModelInstanceData();
            batch.AppendPlant(new MapModels.PlantInstance{
                posX=1,posY=2,posZ=3,rotY=angle,scale=scale,modelId=5
            });
            var expected=Matrix4x4.TRS(new Vector3(1,2,3),Quaternion.Euler(0,angle,0),Vector3.one*scale);
            for(int i=0;i<16;i++) Assert.AreEqual(expected[i],batch._matrixes[0][i],.00001f);
        }
    }
}
