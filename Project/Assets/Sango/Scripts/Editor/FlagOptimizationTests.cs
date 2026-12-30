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
        public void WarmSharedAtlasOnlyOnceAndOnlyWhenEnabled()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Assert.IsFalse(FlagTextAtlas.WarmForWorld());
                return;
            }
            bool enabled = FlagRender.UseSharedTextAtlas;
            try
            {
                var previous = FlagTextAtlas.Atlas;
                Assert.IsFalse(UnityEditor.EditorUtility.IsPersistent(previous));
                UnityEngine.Object.DestroyImmediate(previous);
                FlagRender.UseSharedTextAtlas = false;
                Assert.IsFalse(FlagTextAtlas.WarmForWorld());
                FlagRender.UseSharedTextAtlas = true;
                Assert.IsTrue(FlagTextAtlas.WarmForWorld());
                var created = FlagTextAtlas.Atlas;
                Assert.IsTrue(created);
                Assert.IsFalse(FlagTextAtlas.WarmForWorld());
                Assert.AreSame(created, FlagTextAtlas.Atlas);
            }
            finally { FlagRender.UseSharedTextAtlas = enabled; }
        }

        [Test]
        public void RecreateFlagAtlasWhenEditorReleasesItsNativeTexture()
        {
            Assert.IsFalse(Application.isPlaying);
            var atlas = FlagTextAtlas.Atlas;
            Assert.IsFalse(UnityEditor.EditorUtility.IsPersistent(atlas));
            UnityEngine.Object.DestroyImmediate(atlas);
            var rebuilt = FlagTextAtlas.Atlas;
            Assert.IsTrue(rebuilt);
            Assert.AreNotSame(atlas, rebuilt);
            Assert.AreEqual(FlagTextAtlas.Columns * FlagTextAtlas.CellSize, rebuilt.width);
        }

        [Test]
        public void MissingGlyphInEditorDoesNotCreateRuntimeTextCamera()
        {
            Assert.IsFalse(Application.isPlaying);
            int before = Resources.FindObjectsOfTypeAll<TextFactory>().Length;
            Assert.AreEqual(Vector4.zero, FlagTextAtlas.GetCharRect('※'));
            Assert.AreEqual(before, Resources.FindObjectsOfTypeAll<TextFactory>().Length);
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
                    mGovernor = new Person { Name = "魏" },
                    mFlag = new Flag { Id = 1, color = Color.red }
                };
                var forceB = new Force
                {
                    Id = 1002,
                    mGovernor = new Person { Name = "蜀" },
                    mFlag = new Flag { Id = 2, color = Color.green }
                };

                flagA.needText = true;
                flagB.needText = false;

                Assert.IsTrue(FlagTextAtlas.Atlas);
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

        [TestCase("bind")]
        [TestCase("cancel")]
        [TestCase("disabled")]
        [TestCase("apply")]
        public void CityFlagRegistrationFollowsTheModelLifetime(string mode)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(source);
            var parent = new GameObject("Opening city");
            var model = parent.AddComponent<CityModel>();
            var instance = UnityEngine.Object.Instantiate(source, parent.transform);
            var flag = instance.GetComponent<FlagRender>();
            var mesh = instance.GetComponentInChildren<MeshRenderer>(true);
            var city = new City { Id = 1, model = "Assets/Model/Prefab/p_city_1.prefab" };
            var disable = typeof(FlagRender).GetMethod("OnDisable",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            int previous = FlagBatchRenderer.ActiveFlagCount;
            bool shared = FlagRender.UseSharedTextAtlas, enabled = FlagBatchRenderer.Enabled;
            try
            {
                FlagRender.UseSharedTextAtlas = FlagBatchRenderer.Enabled = true;
                Assert.IsFalse(flag.TryDeferCityBatch(city));
                model.flags = new[] { flag };
                Assert.IsFalse(flag.TryDeferCityBatch(null));
                Assert.IsFalse(flag.TryDeferCityBatch(new City { model = "custom.prefab" }));
                Assert.IsTrue(mesh.enabled);
                flag.needText = false;
                flag.SetFogClipDisabled(true);
                Assert.IsTrue(flag.TryDeferCityBatch(city));
                Assert.IsFalse(flag.TryDeferCityBatch(city));
                Assert.IsFalse(mesh.enabled);
                Assert.IsFalse(flag.IsBatched);
                Assert.AreEqual(previous, FlagBatchRenderer.ActiveFlagCount);
                if (mode == "cancel")
                {
                    // EditMode does not deliver arbitrary MonoBehaviour lifecycle callbacks.
                    disable.Invoke(flag, null);
                    Assert.IsTrue(mesh.enabled);
                    flag.FinishCityBatch(true);
                    Assert.AreEqual(previous, FlagBatchRenderer.ActiveFlagCount);
                    Assert.IsFalse(flag.IsBatched);
                }
                if (mode == "disabled") FlagBatchRenderer.Enabled = false;
                if (mode != "apply")
                {
                    flag.FinishCityBatch(true);
                    flag.FinishCityBatch(true);
                }
                var owner = new Force { Id = 4011, mGovernor = new Person { Name = "Wei" },
                    mFlag = new Flag { Id = 1, color = Color.blue } };
                flag.Init(owner);
                bool batched = mode == "bind" && SystemInfo.supportsInstancing;
                Assert.AreEqual(batched, flag.IsBatched);
                Assert.AreEqual(!batched, mesh.enabled);
                Assert.AreEqual(previous + (batched ? 1 : 0), FlagBatchRenderer.ActiveFlagCount);
                Assert.AreEqual(Color.blue, flag.InstanceColor);
                Assert.AreEqual(1f, flag.InstanceFogClipDisabled);
                Assert.IsFalse(flag.TryDeferCityBatch(city));
                disable.Invoke(flag, null);
                Assert.IsTrue(mesh.enabled);
                Assert.AreEqual(previous, FlagBatchRenderer.ActiveFlagCount);
                flag.FinishCityBatch(true);
                Assert.AreEqual(previous, FlagBatchRenderer.ActiveFlagCount);
            }
            finally
            {
                FlagBatchRenderer.Unregister(flag);
                FlagBatchRenderer.Enabled = enabled;
                FlagRender.UseSharedTextAtlas = shared;
                UnityEngine.Object.DestroyImmediate(parent);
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

            Assert.IsTrue(FlagTextAtlas.Atlas);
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

                flagA.Init(new Force { Id = 2001, mGovernor = new Person { Name = "魏" }, mFlag = new Flag { Id = 1, color = Color.blue } });
                flagB.Init(new Force { Id = 2002, mGovernor = new Person { Name = "蜀" }, mFlag = new Flag { Id = 2, color = Color.green } });
                flagC.Init(new Force { Id = 2003, mGovernor = new Person { Name = "吴" }, mFlag = new Flag { Id = 3, color = Color.red } });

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
                Material shared = bodyRen.sharedMaterial;
                var properties = new MaterialPropertyBlock();
                properties.SetFloat("_OutlineWidth", 2f);
                bodyRen.SetPropertyBlock(properties);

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
                ModelFlash.Apply(model.flashRenderers, 1.5f);
                bodyRen.GetPropertyBlock(properties);
                Assert.AreEqual(1.5f, properties.GetFloat("_FlashFactor"));
                model.SetFlash(false);
                bodyRen.GetPropertyBlock(properties);
                Assert.AreEqual(1f, properties.GetFloat("_FlashFactor"));
                Assert.AreEqual(2f, properties.GetFloat("_OutlineWidth"));
                Assert.AreSame(shared, bodyRen.sharedMaterial);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void NewFlagAtlasClearsEveryChannelAndKeepsOnlyTheWhiteCell()
        {
            var old = FlagTextAtlas.Atlas;
            Assert.IsFalse(EditorUtility.IsPersistent(old));
            UnityEngine.Object.DestroyImmediate(old);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var atlas = FlagTextAtlas.Atlas;
            watch.Stop();
            Assert.AreEqual(TextureFormat.RGBAHalf, atlas.format);
            Assert.AreEqual(FilterMode.Bilinear, atlas.filterMode);
            var pixels = atlas.GetPixelData<ulong>(0);
            Assert.AreEqual(atlas.width * atlas.height, pixels.Length);
            int edge = FlagTextAtlas.CellSize;
            int x0 = atlas.width - edge, y0 = atlas.height - edge;
            var rect = FlagTextAtlas.WhiteRect;
            Assert.AreEqual(x0, Mathf.RoundToInt(rect.x * atlas.width));
            Assert.AreEqual(y0, Mathf.RoundToInt(rect.y * atlas.height));
            int width = atlas.width, height = atlas.height;
            for (int y = 0; y < height; ++y)
                for (int x = 0; x < width; ++x)
                {
                    ulong expected = x >= x0 && y >= y0 ? 0x3c003c003c003c00UL : 0;
                    if (pixels[y * width + x] != expected) Assert.Fail($"Unexpected atlas pixel at {x}, {y}");
                }
            TestContext.WriteLine($"atlasRebuildMs={watch.Elapsed.TotalMilliseconds:F3} pixels={pixels.Length}");
        }

        [Test]
        public void DestroyedTextTextureIsReplacedAndReused()
        {
            var go = new GameObject("inactive text cache fixture");
            go.SetActive(false);
            var factory = go.AddComponent<TextFactory>();
            RenderTexture a = null, b = null;
            try
            {
                a = (RenderTexture)factory.GetTexture("M", 40);
                Assert.AreSame(a, factory.GetTexture("M", 40));
                UnityEngine.Object.DestroyImmediate(a);
                b = (RenderTexture)factory.GetTexture("M", 40);
                Assert.IsTrue(b);
                Assert.AreNotSame(a, b);
                Assert.AreSame(b, factory.GetTexture("M", 40));
            }
            finally
            {
                factory.textMap.Clear();
                if (a) UnityEngine.Object.DestroyImmediate(a);
                if (b) UnityEngine.Object.DestroyImmediate(b);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator RecreatedAtlasCopiesReadyGlyphWithoutWaitingForAnotherRender()
        {
            yield return new UnityEngine.TestTools.EnterPlayMode();
            var original = TextFactory._instance;
            var instance = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("TextFactory"));
            var factory = instance.GetComponent<TextFactory>();
            var active = RenderTexture.active;
            try
            {
                Assert.IsTrue(factory);
                factory.StopAllCoroutines();
                TextFactory._instance = factory;
                const string glyph = "旗";
                var slot = FlagTextAtlas.GetRect(glyph);
                Assert.Greater(slot.z, 0);
                var rt = (RenderTexture)factory.GetTexture(glyph, 40);
                var method = typeof(TextFactory).GetMethod("RenderText",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var steps = (System.Collections.IEnumerator)method.Invoke(factory, null);
                // 批处理下逐步推进渲染协程，控制回调前后的像素内容。
                Assert.IsTrue(steps.MoveNext());
                Assert.IsTrue(steps.MoveNext());
                RenderTexture.active = rt;
                GL.Clear(true, true, Color.green);
                RenderTexture.active = active;
                Assert.IsTrue(steps.MoveNext());
                Color Sample(Vector4 r)
                {
                    var atlas = FlagTextAtlas.Atlas;
                    return atlas.GetPixel(Mathf.RoundToInt(r.x * atlas.width) + 1, Mathf.RoundToInt(r.y * atlas.height) + 1);
                }
                Assert.Greater(Sample(slot).g, .99f, "initial completion was not copied");
                UnityEngine.Object.DestroyImmediate(FlagTextAtlas.Atlas);
                var restored = FlagTextAtlas.GetRect(glyph);
                Assert.AreSame(rt, factory.GetTexture(glyph, 40));
                Assert.Greater(Sample(restored).g, .99f, "cached glyph did not survive atlas loss");
                Assert.AreEqual(active, RenderTexture.active);

                rt.Release();
                Assert.AreSame(rt, factory.GetTexture(glyph, 40));
                Assert.AreSame(rt, factory.GetTexture(glyph, 40));
                var queue = (System.Collections.ICollection)typeof(TextFactory).GetField("renderList",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(factory);
                Assert.AreEqual(1, queue.Count, "a lost native surface needs exactly one redraw");
            }
            finally
            {
                RenderTexture.active = active;
                TextFactory._instance = original;
                UnityEngine.Object.DestroyImmediate(instance);
            }
            yield return new UnityEngine.TestTools.ExitPlayMode();
        }
    }
}
