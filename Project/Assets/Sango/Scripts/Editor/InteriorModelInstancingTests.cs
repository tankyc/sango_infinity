using NUnit.Framework;
using Sango.Render;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sango.Tests.EditMode
{
    public class InteriorModelInstancingTests
    {
        const string InteriorPrefabPath = "Assets/Mods/Content/Assets/Model/Prefab/4622.prefab";
        const string InteriorAssetKey = "Assets/Model/Prefab/4622.prefab";
        const string OutlineMatPath = "Assets/outline.mat";

        [Test]
        public void InteriorPrefabAndShadersSupportInstancing()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(InteriorPrefabPath);
            Assert.IsNotNull(prefab, "Could not load 4622.prefab");

            MeshFilter mf = prefab.GetComponentInChildren<MeshFilter>(true);
            MeshRenderer mr = prefab.GetComponentInChildren<MeshRenderer>(true);
            Assert.IsNotNull(mf, "Missing MeshFilter on 4622.prefab");
            Assert.IsNotNull(mf.sharedMesh, "Missing sharedMesh on 4622.prefab");
            Assert.IsNotNull(mr, "Missing MeshRenderer on 4622.prefab");
            Assert.AreEqual(ShadowCastingMode.Off, mr.shadowCastingMode, "Interior plot should not cast shadows");
            Assert.IsNotNull(mr.sharedMaterial, "Missing sharedMaterial on 4622.prefab");
            Assert.IsTrue(mr.sharedMaterial.enableInstancing, "4527_blend.mat must have GPU Instancing enabled");
            Assert.IsFalse(ShaderUtil.ShaderHasError(mr.sharedMaterial.shader), "Interior shader must compile without errors");

            Material outlineMat = AssetDatabase.LoadAssetAtPath<Material>(OutlineMatPath);
            Assert.IsNotNull(outlineMat, "Could not load outline.mat");
            Assert.IsTrue(outlineMat.enableInstancing, "outline.mat must have GPU Instancing enabled");
            Assert.IsFalse(ShaderUtil.ShaderHasError(outlineMat.shader), "outline.shader must compile without errors");
        }

        [Test]
        public void MapModelsAssetInstancingBatchesInteriorPlotsAndRespectsVisibilityAndLod()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(InteriorPrefabPath);
            Assert.IsNotNull(prefab);
            MeshFilter mf = prefab.GetComponentInChildren<MeshFilter>(true);
            MeshRenderer mr = prefab.GetComponentInChildren<MeshRenderer>(true);

            MapModels mapModels = new MapModels(null);
            var bucket = new MapModels.ModelInstanceData
            {
                mesh = mf.sharedMesh,
                material = mr.sharedMaterial,
                shadowCastingMode = mr.shadowCastingMode,
                receiveShadows = mr.receiveShadows,
                layer = MapLayers.Building,
                hasBuilding = true
            };
            mapModels.RegisterAssetInstanceDataForTest(InteriorAssetKey, bucket);

            GameObject goA = new GameObject("InteriorA");
            GameObject goB = new GameObject("InteriorB");
            GameObject goC = new GameObject("InteriorC");
            try
            {
                MapObject objA = goA.AddComponent<MapObject>();
                MapObject objB = goB.AddComponent<MapObject>();
                MapObject objC = goC.AddComponent<MapObject>();

                foreach (MapObject o in new[] { objA, objB, objC })
                {
                    o.objType = MapModels.ObjTypeInterior;
                    o.modelId = 0;
                    o.modelAsset = InteriorAssetKey;
                    o.instanceFlag = true;
                    o.visible = true;
                    mapModels.AddInstance(o);
                }

                bucket.PrepareDraw();
                Assert.AreEqual(3, bucket.showCount, "All 3 visible interior plots must batch into 1 ModelInstanceData");
                Assert.AreEqual(ShadowCastingMode.Off, bucket.shadowCastingMode);
                Assert.AreEqual(MapLayers.Building, bucket.layer);

                // Hiding an interior plot (e.g. building placement hover) must exclude it from the batch
                goB.SetActive(false);
                mapModels.MarkInstanceDirty(objB);
                bucket.PrepareDraw();
                Assert.AreEqual(2, bucket.showCount, "Inactive interior plot must be excluded from batch");

                goB.SetActive(true);
                mapModels.MarkInstanceDirty(objB);
                bucket.PrepareDraw();
                Assert.AreEqual(3, bucket.showCount, "Restored interior plot must re-enter batch");

                // Far LOD layer switch must update asset-keyed building buckets too
                mapModels.SetNoOutLineLayer(true);
                Assert.AreEqual(MapLayers.BuildingNoOutLine, bucket.layer);
                mapModels.SetNoOutLineLayer(false);
                Assert.AreEqual(MapLayers.Building, bucket.layer);

                // Removing an instance must update showCount
                mapModels.RemoveInstance(objC);
                bucket.PrepareDraw();
                Assert.AreEqual(2, bucket.showCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(goA);
                UnityEngine.Object.DestroyImmediate(goB);
                UnityEngine.Object.DestroyImmediate(goC);
            }
        }
    }
}
