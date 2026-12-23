using System.Collections.Generic;
using NUnit.Framework;
using Sango.Core;
using Sango.Render;
using Sango.Render.Model;
using UnityEditor;
using UnityEngine;

namespace Sango.Tests.EditMode
{
    public class FlagOptimizationTests
    {
        const string FbxPath = "Assets/Mods/Content/Assets/Model/Mesh/other/mesh_flag.FBX";
        const string PrefabPath = "Assets/Mods/Content/Assets/Model/Prefab/p_flag.prefab";
        const string MatPath = "Assets/Mods/Content/Assets/Model/Materials/mat_flag.mat";

        static Mesh LoadFlagMesh()
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(FbxPath);
            foreach (UnityEngine.Object obj in assets)
            {
                if (obj is Mesh mesh && mesh.name == "Box001")
                    return mesh;
            }
            return null;
        }

        [Test]
        public void FlagMeshHasSingleSubmeshPoleMaskAndMirroredDoubleSidedUVs()
        {
            Mesh mesh = LoadFlagMesh();
            Assert.IsNotNull(mesh, "Could not load Box001 mesh from mesh_flag.FBX");
            Assert.AreEqual(1, mesh.subMeshCount, "Flag mesh must use a single submesh for batching");

            Vector3[] verts = mesh.vertices;
            Vector3[] norms = mesh.normals;
            Vector2[] uv0 = mesh.uv;
            Vector2[] uv1 = mesh.uv2;
            Color[] colors = mesh.colors;

            Assert.IsTrue(verts.Length > 0);
            Assert.AreEqual(verts.Length, norms.Length, "Normals missing");
            Assert.AreEqual(verts.Length, uv0.Length, "UV0 missing");
            Assert.AreEqual(verts.Length, uv1.Length, "UV1 missing");
            Assert.AreEqual(verts.Length, colors.Length, "Vertex colors missing");

            int poleCount = 0;
            int frontCount = 0;
            int backCount = 0;
            float maxClothT = 0f;
            var frontMap = new Dictionary<Vector2Int, Vector4>();
            var backMap = new Dictionary<Vector2Int, Vector4>();

            for (int i = 0; i < verts.Length; i++)
            {
                Color c = colors[i];
                if (c.r < 0.5f)
                {
                    poleCount++;
                    Assert.Less(c.g, 0.01f, "Pole vertices must stay stationary (G=0)");
                }
                else
                {
                    maxClothT = Mathf.Max(maxClothT, c.g);
                    var key = new Vector2Int(
                        Mathf.RoundToInt(verts[i].x * 1000f),
                        Mathf.RoundToInt(verts[i].z * 1000f));
                    var uvPair = new Vector4(uv0[i].x, uv0[i].y, uv1[i].x, uv1[i].y);
                    if (c.b < 0.5f)
                    {
                        frontCount++;
                        frontMap[key] = uvPair;
                    }
                    else
                    {
                        backCount++;
                        backMap[key] = uvPair;
                    }
                }
            }

            Assert.Greater(poleCount, 0, "Expected pole vertices (R=0)");
            Assert.Greater(frontCount, 0, "Expected front cloth vertices (R=1, B=0)");
            Assert.Greater(backCount, 0, "Expected back cloth vertices (R=1, B=1)");
            Assert.Greater(maxClothT, 0.99f, "Cloth wind weight G should reach 1.0 at tip");
            Assert.AreEqual(frontMap.Count, backMap.Count, "Front and back cloth grids should match");

            foreach (var kvp in frontMap)
            {
                Assert.IsTrue(backMap.TryGetValue(kvp.Key, out Vector4 backUV), $"Missing back vertex for {kvp.Key}");
                Vector4 frontUV = kvp.Value;
                Assert.AreEqual(frontUV.x, backUV.x, 1e-3f, "UV0.x must align on both sides");
                Assert.AreEqual(frontUV.y, backUV.y, 1e-3f, "UV0.y must align on both sides");
                Assert.AreEqual(1f, frontUV.z + backUV.z, 1e-3f, "UV1.x must be mirrored horizontally on back face");
                Assert.AreEqual(frontUV.w, backUV.w, 1e-3f, "UV1.y must match on both sides");
            }
        }

        [Test]
        public void FlagPrefabUsesStaticMeshWithoutBonesOrAnimator()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab, "Could not load p_flag.prefab");
            Assert.IsNotNull(prefab.GetComponent<FlagRender>(), "Missing FlagRender");
            Assert.IsNotNull(prefab.GetComponentInChildren<MeshFilter>(true), "Missing MeshFilter");
            Assert.IsNotNull(prefab.GetComponentInChildren<MeshRenderer>(true), "Missing MeshRenderer");
            Assert.IsNull(prefab.GetComponentInChildren<Animator>(true), "Animator should be removed");
            Assert.IsNull(prefab.GetComponentInChildren<SkinnedMeshRenderer>(true), "SkinnedMeshRenderer should be removed");
            Assert.IsNull(prefab.transform.Find("Dummy001"), "Bone hierarchy should be removed");
        }

        [Test]
        public void FlagMaterialAndShaderSupportInstancingWithoutErrors()
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            Assert.IsNotNull(mat, "Could not load mat_flag.mat");
            Assert.IsNotNull(mat.shader);
            Assert.AreEqual("Sango/flag_urp", mat.shader.name);
            Assert.IsTrue(mat.enableInstancing, "mat_flag must have GPU Instancing enabled");
            Assert.AreEqual(2450, mat.renderQueue, "mat_flag should render in AlphaTest queue (2450)");
            Assert.IsFalse(ShaderUtil.ShaderHasError(mat.shader), "Sango/flag_urp must compile without shader errors");
        }

        [Test]
        public void FlagRenderSharesOneMaterialAndPreservesFogClipDisabled()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab);

            GameObject goA = UnityEngine.Object.Instantiate(prefab);
            GameObject goB = UnityEngine.Object.Instantiate(prefab);
            try
            {
                FlagRender flagA = goA.GetComponent<FlagRender>();
                FlagRender flagB = goB.GetComponent<FlagRender>();
                MeshRenderer renA = goA.GetComponentInChildren<MeshRenderer>();
                MeshRenderer renB = goB.GetComponentInChildren<MeshRenderer>();

                // Pre-set _FogClipDisabled on flagB as TroopRender.SetFogClipDisabled does
                var preMpb = new MaterialPropertyBlock();
                preMpb.SetFloat("_FogClipDisabled", 1f);
                renB.SetPropertyBlock(preMpb);

                var forceA = new Force
                {
                    Id = 1001,
                    Name = "魏",
                    mFlag = new Flag { Id = 1, color = Color.red }
                };
                var forceB = new Force
                {
                    Id = 1002,
                    Name = "蜀",
                    mFlag = new Flag { Id = 2, color = Color.green }
                };

                flagA.needText = true;
                flagB.needText = false;

                // Pre-populate FlagTextAtlas entry in EditMode so TextFactory.Instance (which calls DontDestroyOnLoad) isn't instantiated.
                var rectsField = typeof(FlagTextAtlas).GetField("rects",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                var rects = rectsField.GetValue(null) as Dictionary<string, Vector4>;
                bool injectedGlyph = false;
                if (rects != null && !rects.ContainsKey("魏"))
                {
                    rects["魏"] = new Vector4(0f, 0f, 1f / FlagTextAtlas.Columns, 1f / FlagTextAtlas.Rows);
                    injectedGlyph = true;
                }

                try
                {
                    flagA.Init(forceA);
                    flagB.Init(forceB);
                }
                finally
                {
                    if (injectedGlyph)
                        rects.Remove("魏");
                }

                Assert.AreSame(renA.sharedMaterial, renB.sharedMaterial, "All flags must share the exact same material instance");
                Assert.IsTrue(renA.sharedMaterial.enableInstancing, "Shared runtime material must have instancing enabled");

                var mpbA = new MaterialPropertyBlock();
                var mpbB = new MaterialPropertyBlock();
                renA.GetPropertyBlock(mpbA);
                renB.GetPropertyBlock(mpbB);

                Assert.AreEqual(Color.red, mpbA.GetColor("_Color"));
                Assert.AreEqual(Color.green, mpbB.GetColor("_Color"));
                Assert.AreEqual(1f, mpbA.GetFloat("_TextFactor"));
                Assert.AreEqual(0f, mpbB.GetFloat("_TextFactor"));
                Assert.AreEqual(1f, mpbB.GetFloat("_FogClipDisabled"), "FlagRender must preserve pre-existing _FogClipDisabled MPB value");
                Assert.AreNotEqual(mpbA.GetVector("_FlagAtlasST"), mpbB.GetVector("_FlagAtlasST"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(goA);
                UnityEngine.Object.DestroyImmediate(goB);
            }
        }

        [Test]
        public void FlagBatchRendererSubmitsMultipleFlagsInSingleInstancedDrawCall()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab);

            GameObject goA = UnityEngine.Object.Instantiate(prefab);
            GameObject goB = UnityEngine.Object.Instantiate(prefab);
            GameObject goC = UnityEngine.Object.Instantiate(prefab);

            var rectsField = typeof(FlagTextAtlas).GetField("rects",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var rects = rectsField.GetValue(null) as Dictionary<string, Vector4>;
            bool injectedWei = false;
            bool injectedShu = false;
            if (rects != null && !rects.ContainsKey("魏"))
            {
                rects["魏"] = new Vector4(0f, 0f, 1f / FlagTextAtlas.Columns, 1f / FlagTextAtlas.Rows);
                injectedWei = true;
            }
            if (rects != null && !rects.ContainsKey("蜀"))
            {
                rects["蜀"] = new Vector4(1f / FlagTextAtlas.Columns, 0f, 1f / FlagTextAtlas.Columns, 1f / FlagTextAtlas.Rows);
                injectedShu = true;
            }

            FlagRender flagA = goA.GetComponent<FlagRender>();
            FlagRender flagB = goB.GetComponent<FlagRender>();
            FlagRender flagC = goC.GetComponent<FlagRender>();
            try
            {
                flagA.needText = true;
                flagB.needText = true;
                flagC.needText = false;

                flagA.Init(new Force { Id = 2001, Name = "魏", mFlag = new Flag { Id = 1, color = Color.blue } });
                flagB.Init(new Force { Id = 2002, Name = "蜀", mFlag = new Flag { Id = 2, color = Color.green } });
                flagC.Init(new Force { Id = 2003, Name = "吴", mFlag = new Flag { Id = 3, color = Color.red } });

                flagA.SetFogClipDisabled(true);
                flagC.SetFogClipDisabled(false);

                // Assign distinct layers (Default=0, Building=9, Flag=10) to ensure batching ignores GameObject.layer
                goA.GetComponentInChildren<MeshRenderer>().gameObject.layer = 0;
                goB.GetComponentInChildren<MeshRenderer>().gameObject.layer = 9;
                goC.GetComponentInChildren<MeshRenderer>().gameObject.layer = 10;

                FlagBatchRenderer.Register(flagA, forceInEditMode: true);
                FlagBatchRenderer.Register(flagB, forceInEditMode: true);
                FlagBatchRenderer.Register(flagC, forceInEditMode: true);

                Assert.IsFalse(goA.GetComponentInChildren<MeshRenderer>().enabled, "Batched flag must disable individual MeshRenderer");
                Assert.IsFalse(goB.GetComponentInChildren<MeshRenderer>().enabled, "Batched flag must disable individual MeshRenderer");
                Assert.IsFalse(goC.GetComponentInChildren<MeshRenderer>().enabled, "Batched flag must disable individual MeshRenderer");
                Assert.GreaterOrEqual(FlagBatchRenderer.ActiveFlagCount, 3);

                FlagBatchRenderer.SubmitNow(force: true);
                Assert.AreEqual(3, FlagBatchRenderer.LastSubmittedFlagCount, "All 3 flags must be submitted");
                Assert.AreEqual(1, FlagBatchRenderer.LastDrawCallCount, "All 3 flags must merge into 1 DrawMeshInstanced call");

                FlagBatchRenderer.Unregister(flagA);
                Assert.IsTrue(goA.GetComponentInChildren<MeshRenderer>().enabled, "Unregister must restore individual MeshRenderer");
            }
            finally
            {
                FlagBatchRenderer.Unregister(flagA);
                FlagBatchRenderer.Unregister(flagB);
                FlagBatchRenderer.Unregister(flagC);
                if (injectedWei) rects.Remove("魏");
                if (injectedShu) rects.Remove("蜀");
                UnityEngine.Object.DestroyImmediate(goA);
                UnityEngine.Object.DestroyImmediate(goB);
                UnityEngine.Object.DestroyImmediate(goC);
            }
        }

        [Test]
        public void BuildingBaseModelExcludesFlagMeshRendererFromFlashRenderers()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab);

            GameObject root = new GameObject("TempBuilding");
            try
            {
                GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);
                body.transform.SetParent(root.transform, false);
                MeshRenderer bodyRen = body.GetComponent<MeshRenderer>();

                GameObject flagGo = UnityEngine.Object.Instantiate(prefab, root.transform, false);
                FlagRender flagRender = flagGo.GetComponent<FlagRender>();
                MeshRenderer flagRen = flagGo.GetComponentInChildren<MeshRenderer>();

                BuildingBaseModel model = root.AddComponent<BuildingBaseModel>();
                model.flags = new[] { flagRender };

                // Invoke Awake explicitly in EditMode if Unity didn't run it
                var awake = typeof(BuildingBaseModel).GetMethod("Awake",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                awake.Invoke(model, null);

                Assert.Contains(bodyRen, model.flashRenderers, "Building body renderer must remain in flashRenderers");
                CollectionAssert.DoesNotContain(model.flashRenderers, flagRen, "Flag MeshRenderer must be excluded from flashRenderers");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
