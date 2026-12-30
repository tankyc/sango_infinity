using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sango.EditorTools;
using Sango.Render;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Sango.Tests.EditMode
{
    public sealed class San11TroopTests
    {
        San11TroopLibrary bank;

        [SetUp]
        public void Load()
        {
            bank = AssetDatabase.LoadAssetAtPath<San11TroopLibrary>(San11TroopImporter.Root + "Catalog.asset");
            Assert.That(bank, Is.Not.Null);
            Assert.AreEqual(2, bank.version);
        }

        [Test]
        public void EditorWarmupOnlyReadsCatalogTexturesClipsAndEffects()
        {
            var paths = San11TroopLibrary.EditorWarmupPaths().ToArray();
            var files = AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(bank), true);
            var clips = files.Where(path => path.EndsWith(".anim"));
            var textures = Enumerable.Range(1, 5).Select(i => San11TroopImporter.Root + "Soldiers/Unit" + i + ".asset");
            var effects = bank.effects.Where(effect => effect).Select(effect => AssetDatabase.GetAssetPath(effect.gameObject)).ToArray();
            Assert.AreEqual(30, effects.Length);
            CollectionAssert.AreEquivalent(clips.Concat(textures).Concat(effects), paths);
            foreach (var unit in bank.units.Where(unit => unit))
                CollectionAssert.DoesNotContain(paths, AssetDatabase.GetAssetPath(unit.gameObject));
            CollectionAssert.IsSubsetOf(paths, files);
        }

        [Test]
        public void CatalogIsSelfContained()
        {
            Assert.AreEqual(12, bank.units.Count(x => x));
            Assert.AreEqual(30, bank.effects.Count(x => x));
            Assert.AreEqual(27, bank.moves.Length);
            Assert.AreEqual(8, bank.formations.Length);
            Assert.IsNull(bank.Unit(6));
            Assert.IsNull(bank.Unit(7));
            Assert.IsNull(bank.Resolve(22, false, false));
            Assert.IsNull(bank.Resolve(9, true, false));
            foreach (var u in bank.units.Where(x => x))
            {
                Assert.AreEqual(bank, u.library);
                Assert.IsTrue(u.CanBind(), u.name);
            }
            var files = AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(bank), true);
            Assert.AreEqual(30,files.Count(f=>f.EndsWith(".bytes")));
            Assert.False(files.Any(f => f.EndsWith(".bin")));
            Assert.AreEqual(42, files.Count(f => f.EndsWith(".prefab")));
            Assert.AreEqual(31, files.Count(f => f.EndsWith(".anim")));
            Assert.False(ShaderUtil.ShaderHasError(bank.alpha.shader));
            Assert.AreSame(bank.alpha.mainTexture, bank.additive.mainTexture);
        }

        [Test]
        public void FacingMatchesFrontRightBackLeftAtDifferentCameraAngles()
        {
            // AIMG poses with a viewer on the -Z side of the board.
            var poses = new[] {Vector3.back,new Vector3(1,0,-.5f),new Vector3(1,0,.5f),
                Vector3.forward,new Vector3(-1,0,.5f),new Vector3(-1,0,-.5f)};
            foreach (float cameraYaw in new[] {0, 40, 90, 199, 275})
            {
                var yaw=Quaternion.Euler(0,cameraYaw,0);
                for (int i=0;i<6;i++)
                    Assert.AreEqual(i,San11SoldierSheet.Facing(yaw*poses[i],yaw*Vector3.back*10+Vector3.up*100));
            }
            Assert.AreEqual(1,San11SoldierSheet.Facing(Vector3.right,Vector3.back));
            Assert.AreEqual(5,San11SoldierSheet.Facing(Vector3.left,Vector3.back));
        }

        [Test]
        public void PerspectiveUsesFormationCenterWhileOrthographicUsesParallelRays()
        {
            var scene=EditorSceneManager.NewPreviewScene();
            try
            {
                var go=new GameObject("View");
                SceneManager.MoveGameObjectToScene(go,scene);
                var camera=go.AddComponent<Camera>();
                camera.enabled=false;
                go.transform.SetPositionAndRotation(new Vector3(0,20,-10),Quaternion.Euler(45,0,0));
                Assert.AreEqual(0,San11SoldierSheet.Facing(Vector3.back,Vector3.zero,camera));
                Assert.AreEqual(1,San11SoldierSheet.Facing(Vector3.back,Vector3.right*10,camera));
                Assert.AreEqual(5,San11SoldierSheet.Facing(Vector3.back,Vector3.left*10,camera));
                camera.orthographic=true;
                Assert.AreEqual(0,San11SoldierSheet.Facing(Vector3.back,Vector3.right*10,camera));
                Assert.AreEqual(3,San11SoldierSheet.Facing(Vector3.forward,Vector3.left*10,camera));
                go.transform.rotation=Quaternion.Euler(90,90,0);
                Assert.AreEqual(0,San11SoldierSheet.Facing(Vector3.left,Vector3.zero,camera));
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [Test]
        public void TroopTableResolvesEveryShellAndSpecializedTemplate()
        {
            string path=System.IO.Path.Combine(Application.dataPath,"../../Build/Content/Data/Common/TroopTypes.json");
            var rows=Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(path))["TroopTypes"];
            foreach (var row in rows.Children<Newtonsoft.Json.Linq.JProperty>())
            {
                var type=row.Value.ToObject<Sango.Core.TroopType>();
                var shell=San11TroopLibrary.ResolveModel(type,true,out var visual);
                Assert.IsNotEmpty(shell,row.Name);
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/"+shell);
                Assert.IsTrue(prefab && prefab.GetComponent<Sango.Render.Model.TroopModel>(),shell);
                if (type.Id is 6 or 7) Assert.IsNull(visual);
                else if (type.Id<=14) Assert.AreEqual(bank.Unit(type.Id),visual,type.Name);
                else if (visual) Assert.IsTrue(visual.CanBind(),type.Name);
                Assert.AreEqual(shell,San11TroopLibrary.ResolveModel(type,false,out var disabled));
                Assert.IsNull(disabled);
            }
        }

        [Test]
        public void SpecialModelUsesItsConfiguredShellAndCanReturnToThePool()
        {
            var type=new Sango.Core.TroopType {Id=18,kind=5,model="Assets/Troops/Soldiers/Unit5.prefab"};
            var troop=new Sango.Core.Troop {Id=23, LandTroopType=type};
            string path=San11TroopLibrary.ResolveModel(type,true,out var template);
            using var stage=new TroopStage(bank,TroopExample.All[19],false,false,template){idleOnly=true};
            Assert.AreEqual(template.sheet,stage.attacker.sheet);
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/"+path);
            var scene=EditorSceneManager.NewPreviewScene();
            try
            {
                var shell=((GameObject)PrefabUtility.InstantiatePrefab(prefab,scene))
                    .GetComponent<Sango.Render.Model.TroopModel>();
                bool original=shell.troopsRender.enabled;
                shell.BindUnit(troop,template);
                var first=shell.Unit;
                Assert.AreSame(template.sheet,first.sheet);
                Assert.IsFalse(shell.troopsRender.enabled);
                shell.BindUnit(troop,null);
                Assert.IsNull(shell.Unit);
                Assert.IsFalse(first.gameObject.activeSelf);
                Assert.AreEqual(original,shell.troopsRender.enabled);
                shell.BindUnit(troop,template);
                Assert.AreSame(first,shell.Unit);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [TestCase(8), TestCase(9), TestCase(10), TestCase(11), TestCase(12)]
        public void ReusedShipAndSiegeEffectsKeepTheTemplateLayer(int id)
        {
            var template = bank.Unit(id);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/" + template.replaces);
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                var shell = model.GetComponent<Sango.Render.Model.TroopModel>();
                var troop = new Sango.Core.Troop { Id = 27 };
                shell.BindUnit(troop, template);
                var first = shell.Unit;
                shell.ReleaseUnit();

                // TroopRender.OnModelLoaded 先递归设置外壳层，第二次加载时也会改到池里的兵模。
                UnityTools.SetLayer(model, model.layer);
                shell.BindUnit(troop, template);
                Assert.AreSame(first, shell.Unit);
                Assert.AreEqual(template.gameObject.layer, shell.Unit.gameObject.layer);
                Assert.AreNotEqual(MapLayers.Building, shell.Unit.gameObject.layer);
                Assert.AreEqual(MapLayers.Building, model.layer);
                Assert.AreEqual(LayerMask.NameToLayer("Flag"), shell.flag.gameObject.layer);
                Assert.AreNotEqual(MapLayers.Building, shell.smoke.gameObject.layer);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [TestCase(1), TestCase(5)]
        public void LegacyMaterialsAreCreatedPerUsedAnimationAndSurvivePoolReuse(int type)
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Mods/Content/Assets/Model/Prefab/Troops{type}.prefab");
            var shell=UnityEngine.Object.Instantiate(prefab).GetComponent<Sango.Render.Model.TroopModel>();
            var soldiers=shell.troopsRender;
            var troop=new Sango.Core.Troop {Id=23};
            var move=soldiers.aniMaterials[0];
            var attack=soldiers.aniMaterials[1];
            var borrowed=new Material(move);
            var random=Random.state;
            float speed=attack.GetFloat("_Speed"), alpha=move.GetFloat("_Alpha");
            float flash=attack.GetFloat("_FlashFactor");
            // These MonoBehaviour callbacks do not run automatically in EditMode.
            const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance;
            void Invoke(string method)=>typeof(TroopsRender).GetMethod(method,flags).Invoke(soldiers,null);
            try
            {
                Invoke("Awake");
                shell.BindUnit(troop,bank.Unit(type));
                shell.SetAniShow(0);
                soldiers.SetFogClipDisabled(true);
                soldiers.SetFlashFactor(1.7f);
                Assert.AreSame(move,soldiers.material);
                Assert.IsNull(typeof(TroopsRender).GetField("animationMaterials",flags).GetValue(soldiers));
                Assert.AreEqual(flash,attack.GetFloat("_FlashFactor"));

                shell.BindUnit(troop,null);
                soldiers.SetAniType(1);
                soldiers.SetSpeed(speed+1);
                var first=soldiers.material;
                Assert.AreNotSame(attack,first);
                Assert.AreEqual(speed,attack.GetFloat("_Speed"));
                Assert.AreEqual(1.7f,first.GetFloat("_FlashFactor"));
                Assert.AreEqual(SystemInfo.supportsInstancing,first.enableInstancing);

                shell.BindUnit(troop,bank.Unit(type));
                shell.SetAniShow(0);
                shell.SetFlash(false);
                Assert.AreSame(move,soldiers.material);
                shell.BindUnit(troop,null);
                soldiers.SetAniType(1);
                Assert.AreSame(first,soldiers.material);
                Assert.AreEqual(speed+1,first.GetFloat("_Speed"));
                Assert.AreEqual(1,first.GetFloat("_FlashFactor"));
                soldiers.SetAniType(0);
                soldiers.SetAlpha(.42f);
                var second=soldiers.material;
                Assert.AreNotSame(move,second);
                Assert.AreEqual(alpha,move.GetFloat("_Alpha"));
                Invoke("InitMesh");
                var mesh=(Mesh)typeof(TroopsRender).GetField("mesh",flags).GetValue(soldiers);
                Assert.IsTrue(mesh);
                Assert.LessOrEqual(soldiers.showCount,soldiers.elementCount);

                soldiers.SetMat(borrowed);
                soldiers.SetAniType(3);
                Assert.AreSame(borrowed,soldiers.material);
                Invoke("OnDestroy");
                Assert.IsFalse(first || second || mesh);
                Assert.IsTrue(borrowed && move && attack);
            }
            finally
            {
                Random.state=random;
                Invoke("OnDestroy");
                UnityEngine.Object.DestroyImmediate(borrowed);
                UnityEngine.Object.DestroyImmediate(shell.gameObject);
            }
        }

        [Test]
        public void ExplicitModelWinsOverIdAndKind()
        {
            var type=new Sango.Core.TroopType {Id=18,kind=5,model="Assets/San11Troops/Soldiers/Unit2.prefab"};
            string shell=San11TroopLibrary.ResolveModel(type,true,out var visual);
            Assert.AreEqual(bank.Unit(2),visual);
            Assert.AreEqual(bank.Unit(2).replaces,shell);
            Assert.AreEqual(shell,San11TroopLibrary.ResolveModel(type,false,out var disabled));
            Assert.IsNull(disabled);
            type.model="Assets/Model/Prefab/Troops3.prefab";
            Assert.AreEqual(type.model,San11TroopLibrary.ResolveModel(type,true,out visual));
            Assert.AreEqual(bank.Unit(3),visual);
            type.model="Assets/Model/Prefab/Troops6.prefab";
            Assert.AreEqual("Assets/Troops/Transport/Troops6.prefab",San11TroopLibrary.ResolveModel(type,true,out visual));
            Assert.IsNull(visual);
        }

        [Test]
        public void SixDirectionsAndFrameBoundaries()
        {
            var facings = new HashSet<int>();
            for (int i = 0; i < 360; i++)
                facings.Add(San11SoldierSheet.Facing(Quaternion.Euler(0,i,0) * Vector3.forward, Vector3.forward));
            CollectionAssert.AreEquivalent(Enumerable.Range(0,6), facings);
            int count = 0;
            for (int id = 1; id <= 5; ++id)
            {
                var sheet = bank.Unit(id).sheet;
                for (int i = 0; i < sheet.tracks.Length; ++i)
                {
                    var keys = sheet.tracks[i].keys;
                    var start = sheet.Frame(i/6, i%6, 0);
                    if (keys.Length == 0)
                    {
                        Assert.AreEqual(sheet.tracks[i%6].keys[0], start);
                        continue;
                    }
                    ++count;
                    Assert.AreEqual(keys[0], start);
                    if (keys.Length > 1 && keys[0].end < keys[1].end)
                        Assert.AreEqual(keys[1], sheet.Frame(i/6,i%6,keys[0].end));
                    foreach (var k in keys)
                    {
                        Assert.That(k.end, Is.GreaterThan(0));
                        Assert.That(k.uv.x, Is.InRange(0f,k.uv.z));
                        Assert.That(k.uv.w, Is.InRange(k.uv.y,1f));
                    }
                }
            }
            Assert.AreEqual(222, count);
        }

        [Test]
        public void SkinWeightsKeepOarsAndWheelsAtEveryQuality()
        {
            var w=San11MapUnit.SkinWeight(new Vector4(0,1,2,3),new Vector4(0,.25f,0,.75f));
            Assert.AreEqual(3,w.boneIndex0);
            Assert.AreEqual(.75f,w.weight0);
            Assert.AreEqual(1,w.boneIndex1);
            Assert.AreEqual(.25f,w.weight1);
            var scene=EditorSceneManager.NewPreviewScene();
            var baked=new Mesh();
            try
            {
                var parent=new GameObject("Skin quality");
                SceneManager.MoveGameObjectToScene(parent,scene);
                foreach(int type in new[]{8,9,10,11})
                {
                    var unit=UnityEngine.Object.Instantiate(bank.Unit(type),parent.transform,false);
                    var skin=unit.GetComponent<SkinnedMeshRenderer>();
                    Assert.IsTrue(skin.sharedMesh.boneWeights.All(b=>b.weight0==1),type.ToString());
                    unit.clips[1].SampleAnimation(unit.gameObject,unit.clips[1].length*.37f);
                    skin.quality=SkinQuality.Bone4;
                    skin.BakeMesh(baked);
                    var vertices=baked.vertices;
                    Assert.Greater(vertices.Max(v=>v.x),type==11 ? 3.5f : 4f);
                    Assert.Less(vertices.Min(v=>v.x),type==11 ? -3.5f : -4f);
                    foreach(var quality in new[]{SkinQuality.Bone1,SkinQuality.Bone2})
                    {
                        skin.quality=quality;
                        skin.BakeMesh(baked);
                        var actual=baked.vertices;
                        for(int i=0;i<actual.Length;++i)
                            Assert.Less((vertices[i]-actual[i]).sqrMagnitude,.00001f);
                    }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(baked); EditorSceneManager.ClosePreviewScene(scene); }
        }

        [Test]
        public void AllSkeletonSlotsResolveToSampleableTransforms()
        {
            int slots = 0;
            var scene = EditorSceneManager.NewPreviewScene();
            var mesh = new Mesh();
            try
            {
                var anchor = new GameObject("Troop animation test");
                SceneManager.MoveGameObjectToScene(anchor,scene);
                foreach (var m in San11TroopTables.Models)
                {
                    var u = UnityEngine.Object.Instantiate(bank.Unit(m.type),anchor.transform,false);
                    var renderer = u.GetComponent<SkinnedMeshRenderer>();
                    Assert.AreEqual(8,u.clips.Length);
                    for (int i = 0; i < u.clips.Length; i++)
                    {
                        AnimationClip clip = u.clips[i];
                        Assert.That(clip.name, Is.EqualTo(m.mesh+"_"+m.clips[i]));
                        Assert.Greater(clip.length,0);
                        var bindings = AnimationUtility.GetCurveBindings(clip);
                        Assert.IsNotEmpty(bindings);
                        foreach (var binding in bindings)
                            Assert.IsNotNull(u.transform.Find(binding.path), binding.path);
                        foreach (float t in new[] {0f, .5f, 1f})
                        {
                            clip.SampleAnimation(u.gameObject,clip.length*t);
                            renderer.BakeMesh(mesh);
                            mesh.RecalculateBounds();
                            Assert.AreEqual(renderer.sharedMesh.vertexCount,mesh.vertexCount);
                            Assert.That(mesh.bounds.size.magnitude,Is.InRange(1f,100f),clip.name);
                        }
                        ++slots;
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mesh);
                EditorSceneManager.ClosePreviewScene(scene);
            }
            Assert.AreEqual(56,slots);
        }

        [TestCaseSource(typeof(San11TroopTables), nameof(San11TroopTables.Effects))]
        public void EffectCaptureMatchesAtlasAndRenders(int id)
        {
            var fx=bank.Effect(id);
            Assert.AreEqual(id,fx.number);
            var data=fx.frames.GetData<San11TroopEffect.Sample>();
            Assert.AreEqual(1,fx.starts[0]);
            Assert.AreEqual(data.Length,fx.starts.Last());
            Assert.AreEqual((fx.starts.Length-1)/60f,fx.duration);
            int peak=0;
            for (int t=0;t<fx.starts.Length-1;t++)
            {
                if (fx.starts[t+1]-fx.starts[t]>fx.starts[peak+1]-fx.starts[peak]) peak=t;
                for (int i=fx.starts[t];i<fx.starts[t+1];i++)
                {
                    var p=data[i];
                    if (p.tick!=t || p.blend>1 || p.type>3 || (p.tint>>24)==0 ||
                        !(p.position.sqrMagnitude<10000) || !(p.width>0 && p.height>0) ||
                        bank.regions[p.image].z<=0 || bank.regions[p.image].w<=0)
                        Assert.Fail($"Fx{id} frame {t}, record {i}");
                    for(int k=0;k<4;k++) if (!(p.uv[k]>=-.001f && p.uv[k]<=1.001f))
                        Assert.Fail($"Fx{id} UV {p.uv}");
                }
            }
            Assert.AreEqual(System.BitConverter.ToInt32(fx.frames.bytes,16),fx.starts[peak+1]-fx.starts[peak]);
            using var stage=new TroopStage(bank,TroopExample.All[0],false,false){effectOnly=id};
            var empty=ReadFrame(stage.Draw(fx.duration+.05f,15));
            var actual=ReadFrame(stage.Draw((peak+.5f)/60,15));
            Assert.IsFalse(actual.SequenceEqual(empty),"Empty render at peak for "+fx.name);

            // 同一帧、相同相机参数，逐个对比所有战法、投射物与命中特效的透明边缘。
            using var siege=new TroopStage(bank,TroopExample.All[0],false,false){effectOnly=id};
            siege.attacker.gameObject.layer=MapLayers.Building;
            Assert.IsTrue(actual.SequenceEqual(ReadFrame(siege.Draw((peak+.5f)/60,15))),
                fx.name+" 在器械外壳层的画面与默认层不同");
        }

        [Test]
        public void HitAndFadingSoldiersDoNotInheritBuildingOutlines()
        {
            Color32[] Hit(int layer)
            {
                using var stage=new TroopStage(bank,TroopExample.All[0],false,false);
                var unit=stage.attacker;
                unit.gameObject.layer=layer;
                var reaction=new TroopReaction(unit,null,unit.transform.position,Vector3.right,7);
                try
                {
                    reaction.Resolve(6,unit.transform.position,unit.Count/2);
                    reaction.elapsed=.12f;
                    unit.Reaction=reaction;
                    stage.idleOnly=true;
                    return ReadFrame(stage.Draw(1.32f,0));
                }
                finally { reaction.Release(); }
            }
            Assert.IsTrue(Hit(0).SequenceEqual(Hit(MapLayers.Building)));
        }

        [TestCase(6), TestCase(7), TestCase(8), TestCase(9), TestCase(10)]
        [TestCase(11), TestCase(12), TestCase(13), TestCase(14)]
        public void LegacyShellSmokeFollowsLandMovementAndClearsOnReuse(int id)
        {
            string path = id is 6 or 7 ? $"Assets/Troops/Transport/Troops{id}.prefab" : bank.Unit(id).replaces;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/" + path);
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                var shell = model.GetComponent<Sango.Render.Model.TroopModel>();
                var troop = new Sango.Core.Troop { Id = 27 };
                bool ship = id is >= 8 and <= 10;
                var type = new Sango.Core.TroopType { Id = id, kind = ship ? 6 : id <= 7 ? 7 : 8 };
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var render = (TroopRender)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(TroopRender));
                typeof(TroopRender).GetProperty("TroopModel",flags).SetValue(render,shell);
                typeof(TroopRender).GetField("displayedType",flags).SetValue(render,type);
                UnityTools.SetLayer(model,model.layer);
                shell.BindUnit(troop,null,id);
                render.March(true);
                render.SetSmokeShow(true);
                Assert.AreEqual(!ship,shell.smoke.isEmitting);
                Assert.AreNotEqual(MapLayers.Building,shell.smoke.gameObject.layer);
                if (!ship)
                {
                    shell.smoke.Simulate(.5f);
                    Assert.Greater(shell.smoke.particleCount,0);
                    shell.smoke.Play();
                }
                render.March(false);
                render.SetSmokeShow(false);
                Assert.IsFalse(shell.smoke.isEmitting);
                if (!ship)
                {
                    shell.smoke.Simulate(3,true,false);
                    Assert.Zero(shell.smoke.particleCount, "停车后扬尘应按寿命消散");
                }
                render.March(true);
                render.SetSmokeShow(true);
                shell.ReleaseUnit();
                Assert.IsFalse(shell.smoke.isEmitting);
                Assert.Zero(shell.smoke.particleCount);
                if (id >= 11)
                {
                    shell.BindUnit(troop,bank.Unit(id),id);
                    render.March(true);
                    render.SetSmokeShow(true);
                    Assert.IsFalse(shell.smoke.isEmitting, "原生扬尘与备用粒子不能叠加");
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [Test]
        public void ConstructionSmokeFollowsTheLegacyAnimation()
        {
            var template = bank.Unit(2);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/" + template.replaces);
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                var shell = model.GetComponent<Sango.Render.Model.TroopModel>();
                shell.BindUnit(new Sango.Core.Troop { Id = 27 }, template);
                var smoke = shell.troopsRender.smoke;
                shell.SetSmokeShow(true);
                Assert.IsFalse(smoke.isEmitting);
                shell.SetAniShow(1);
                Assert.IsTrue(smoke.isEmitting);
                shell.SetAniShow(0);
                Assert.IsFalse(smoke.isEmitting);
                shell.SetSmokeShow(false);
                shell.SetAniShow(1);
                Assert.IsFalse(smoke.isEmitting);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        static Color32[] ReadFrame(RenderTexture target, string screenshot = null)
        {
            var old=RenderTexture.active;
            var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            try
            {
                RenderTexture.active=target;
                image.ReadPixels(new Rect(0,0,target.width,target.height),0,0,false);
                if (screenshot != null) System.IO.File.WriteAllBytes(screenshot, image.EncodeToPNG());
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active=old;
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        [TestCase(11), TestCase(12)]
        public void SiegeDustStaysVisibleWithoutBlackQuadsOnTheShellLayer(int id)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires graphics device");

            var sample = TroopExample.All.First(example => example.unit == id);
            using var stage = new TroopStage(bank, sample, false, false) { idleOnly = true };
            var unit = stage.attacker;
            // 模拟冲车和木兽继承外壳的建筑层。隐藏车体，只比较地面与扬尘。
            unit.gameObject.layer = MapLayers.Building;
            unit.GetComponent<SkinnedMeshRenderer>().enabled = false;
            unit.Moving = true;
            var ground = ReadFrame(stage.Draw(0, 0));
            var trail = ReadFrame(stage.Draw(.5f, 0));
            Assert.Greater(unit.DustCount, 0);
            Assert.IsFalse(trail.SequenceEqual(ground), "扬尘没有绘制");
            Assert.IsFalse(trail.Any(p => p.r < 4 && p.g < 4 && p.b < 4), "扬尘被建筑描边画成了黑块");
        }

        [TestCase(1), TestCase(10), TestCase(14), TestCase(15), TestCase(16), TestCase(17)]
        public void MovingLandUnitsLeaveDustAndClearItOnStop(int number)
        {
            using var stage=new TroopStage(bank,TroopExample.All[number-1],false,false){idleOnly=true};
            var unit=stage.attacker;
            stage.Draw(0,0);
            Assert.Zero(unit.DustCount);
            unit.Moving=true;
            int max=0;
            for (int i=0;i<=20;i++)
            {
                unit.transform.parent.position+=Vector3.right*.2f;
                stage.Draw(.17f*i,0);
                max=Mathf.Max(unit.DustCount,max);
            }
            Assert.AreEqual(!unit.IsShip,max>0);
            unit.Moving=false;
            stage.Draw(5,0);
            Assert.Zero(unit.DustCount);
        }

        [TestCase(1), TestCase(2), TestCase(3), TestCase(4), TestCase(5)]
        public void IdleUnitsAnimateOutOfPhaseInEveryDirection(int id)
        {
            using var stage=new TroopStage(bank,TroopExample.All[18+id],false,false){idleOnly=true};
            var unit=stage.attacker;
            Assert.IsFalse(unit.Moving);
            Assert.AreEqual(-1,unit.motion);
            var initial=ReadFrame(stage.Draw(0,0));
            var next=ReadFrame(stage.Draw(.17f,0));
            Assert.IsFalse(next.SequenceEqual(initial),"The idle render must advance while stationary");
            Assert.AreEqual((id==5 ? 188 : 90)/60f,unit.sheet.cycle,.0001f);
            for (int face=0;face<6;face++)
            {
                Vector4[] Frames(float t)=>Enumerable.Range(0,unit.Count).Select(i=>unit.SoldierFrame(i,face,t).uv).ToArray();
                unit.SeedSoldiers(73);
                var rest=Frames(0);
                Assert.Greater(rest.Distinct().Count(),1);
                CollectionAssert.AreNotEqual(rest,Frames(.17f));
                CollectionAssert.AreNotEqual(rest,Frames(.31f));
                unit.SeedSoldiers(74);
                CollectionAssert.AreNotEqual(rest,Frames(0));
                unit.SeedSoldiers(73);
                CollectionAssert.AreEqual(rest,Frames(0));
                CollectionAssert.AreEqual(rest,Frames(unit.sheet.cycle));
            }
        }

        // Compare the actual submission arrays against a full per-soldier TRS.
        // The disabled camera keeps these submissions separate from the scene view.
        static void CheckSoldierBatch(San11MapUnit unit, Camera camera, float time)
        {
            unit.Draw(camera,time);
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic;
            var batch = typeof(San11MapUnit).GetField("batch",flags).GetValue(unit);
            var matrices = (Matrix4x4[])typeof(TroopBatch).GetField("transforms",flags).GetValue(batch);
            var frames = (Vector4[])typeof(TroopBatch).GetField("frames",flags).GetValue(batch);
            var colors = (Vector4[])typeof(TroopBatch).GetField("colors",flags).GetValue(batch);
            Vector3 center = unit.transform.position + unit.offset;
            Vector3 forward = Quaternion.AngleAxis(unit.yaw,Vector3.up) * unit.transform.forward;
            forward.y = 0;
            forward.Normalize();
            int direction = San11SoldierSheet.Facing(forward,center,camera);
            var rot = camera.transform.rotation;
            float pixel = unit.sheet.pixelSize * unit.scale * unit.WorldScale;
            var color = unit.team * unit.flash;
            color.a = 1;
            for (int i = 0; i < unit.Count; i++)
            {
                var p = unit.Position(i,center,forward,unit.formation,unit.blend);
                var k = unit.SoldierFrame(i,direction,time);
                p += rot * new Vector3(k.center.x*pixel,k.center.y*pixel,0);
                var size = new Vector3(k.size.x*pixel,k.size.y*pixel,1);
                Assert.AreEqual(Matrix4x4.TRS(p,rot,size),matrices[i]);
                Assert.AreEqual(k.uv,frames[i]);
                Assert.AreEqual((Vector4)color,colors[i]);
            }
        }

        [TestCase(1), TestCase(5)]
        public void SoldierBatchesMatchUncachedFramesThroughMotionAndReuse(int id)
        {
            var unit = UnityEngine.Object.Instantiate(bank.Unit(id));
            var camera = new GameObject("Soldiers").AddComponent<Camera>();
            camera.enabled = false;
            try
            {
                unit.SetStrength(1);
                unit.SeedSoldiers(71);
                camera.transform.position = new Vector3(2,30,-40);
                camera.transform.rotation = Quaternion.Euler(35,0,0);
                CheckSoldierBatch(unit,camera,0);
                CheckSoldierBatch(unit,camera,.17f);
                unit.team = Color.cyan;
                unit.flash = 1.3f;
                CheckSoldierBatch(unit,camera,.17f);
                unit.transform.position = new Vector3(18,5,24);
                unit.offset = Vector3.back;
                unit.yaw = 62;
                unit.formation = 2;
                unit.blend = .6f;
                CheckSoldierBatch(unit,camera,.17f);
                unit.rankSpacing = 1.75f;
                CheckSoldierBatch(unit,camera,.17f);
                unit.WorldScale = 1.5f;
                CheckSoldierBatch(unit,camera,.17f);
                unit.scale *= .6f;
                CheckSoldierBatch(unit,camera,.17f);
                camera.orthographic = true;
                camera.transform.rotation = Quaternion.Euler(49,184,2);
                CheckSoldierBatch(unit,camera,.17f);
                unit.SetStrength(.3f);
                unit.motion = unit.HitMotion;
                unit.progress = .64f;
                CheckSoldierBatch(unit,camera,.8f);
                unit.motion = 3;
                unit.progress = 1;
                CheckSoldierBatch(unit,camera,.4f);
                unit.gameObject.SetActive(false);
                unit.gameObject.SetActive(true);
                unit.SeedSoldiers(81);
                unit.SetStrength(1);
                CheckSoldierBatch(unit,camera,0);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(camera.gameObject);
                UnityEngine.Object.DestroyImmediate(unit.gameObject);
            }
        }

        [Test]
        public void LongReplacementTracksCanReuseIndicesAndChangeUvsIndependently()
        {
            var unit = UnityEngine.Object.Instantiate(bank.Unit(1));
            var camera = new GameObject("Replacement sprites").AddComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            var sheet = UnityEngine.Object.Instantiate(unit.sheet);
            try
            {
                unit.SeedSoldiers(1);
                unit.SetStrength(1);
                CheckSoldierBatch(unit,camera,0);
                var keys = new San11SoldierSheet.Key[13];
                for (int i = 0; i < keys.Length; i++)
                    keys[i] = new San11SoldierSheet.Key { end = (i+1)*.1f,
                        center = new Vector2(i-3,9), size = new Vector2(10,20+i), uv = new Vector4(0,0,1,1) };
                for (int i = 6; i < 12; i++) sheet.tracks[i].keys = keys;
                sheet.cycle = keys[keys.Length-1].end;
                unit.sheet = sheet;
                Assert.Greater(Enumerable.Range(0,unit.Count).Select(i => unit.SoldierFrame(i,0,0).end)
                    .Distinct().Count(),8);
                CheckSoldierBatch(unit,camera,0);
                for (int i = 0; i < keys.Length; i++) keys[i].uv = new Vector4(.1f,.2f,.3f,.4f);
                CheckSoldierBatch(unit,camera,0);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(camera.gameObject);
                UnityEngine.Object.DestroyImmediate(unit.gameObject);
                UnityEngine.Object.DestroyImmediate(sheet);
            }
        }

        [Test]
        public void CampDefenceIsPerTargetAndDoesNotOverrideCriticalHits()
        {
            var defender=new Sango.Core.Troop();
            var other=new Sango.Core.Troop();
            var aura=new Sango.Core.Action.BuildingImproveTroopDefence();
            defender.buildingImproveMap.Add(nameof(Sango.Core.Action.BuildingImproveTroopDefence),aura);
            foreach (int shot in new[]{5,6,7})
            {
                Assert.AreEqual(82,TroopCast.HitEffect(shot,false,false,defender));
                Assert.AreEqual(-1,TroopCast.HitEffect(shot,false,false,other));
                Assert.AreEqual(44,TroopCast.HitEffect(shot,true,false,defender));
                Assert.AreEqual(82,TroopCast.HitEffect(shot,false,true,defender));
            }
            Assert.AreEqual(36,TroopCast.HitEffect(-1,false,false,defender));
            Assert.AreEqual(45,TroopCast.HitEffect(-1,false,true,defender));
            Assert.AreEqual(-1,TroopCast.HitEffect(1,false,false,defender));
        }

        [TestCase(.36f, "Launch")]
        [TestCase(TroopCast.Hit + .22f, "Impact")]
        public void CriticalVolleyChangesTheRenderedFormationAtBothEnds(float time, string phase)
        {
            var volley = TroopExample.All[8];
            Color32[] regular;
            using (var stage = new TroopStage(bank, volley, false, false))
                regular = ReadFrame(stage.Draw(time, -12));
            using var critical = new TroopStage(bank, volley, true, false);
            Assert.AreEqual(7, critical.playback.TargetCount);
            for (int i = 0; i < 7; ++i)
                Assert.AreEqual(44, critical.playback.TargetEffect(i));
            var frame = ReadFrame(critical.Draw(time, -12), $"Temp/Skill-Volley-{phase}.png");
            int changed = 0;
            for (int i = 0; i < frame.Length; ++i)
                if (Mathf.Abs(frame[i].r - regular[i].r) > 12 ||
                    Mathf.Abs(frame[i].b - regular[i].b) > 12) changed++;
            Assert.Greater(changed, 100, phase);
            var defenders = critical.playback.Reactions.Select(r => r.actor).ToArray();
            Assert.AreEqual(7, defenders.Length);
            critical.playback.Finish();
            Assert.IsNull(critical.attacker.Owner);
            Assert.True(defenders.All(unit => unit.Owner == null && unit.Reaction == null));
        }

        [Test]
        public void CriticalVolleyOnlyMarksUnitsButKeepsEmptyHexesAsDestinations()
        {
            using var stage = new TroopStage(bank,TroopExample.All[8],true,false);
            var cast = stage.playback;
            int n = cast.TargetCount;
            Assert.AreEqual(44,cast.TargetEffect(0)); // preview has a unit but no simulation object
            cast.TargetAt(Vector3.zero,null,false);
            cast.TargetAt(Vector3.forward,null,true);
            cast.TargetAt(Vector3.left,null,false,new Sango.Core.Troop());
            Assert.AreEqual(n+3,cast.TargetCount);
            Assert.AreEqual(-1,cast.TargetEffect(n));
            Assert.AreEqual(-1,cast.TargetEffect(n+1));
            Assert.AreEqual(44,cast.TargetEffect(n+2)); // custom model has a troop but no native unit
        }

        [Test]
        public void CustomCriticalReusesNativeEffectsWithoutBindingTheFiringTemplate()
        {
            var cameraObject = new GameObject("Custom tactic test camera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            try
            {
                foreach (var sample in TroopExample.All.Take(19))
                {
                    var move = sample.Resolve(bank);
                    var template = bank.Unit(sample.unit);
                    int before = template.Count;
                    var cast = new TroopCast(bank,move,Vector3.zero,Vector3.right*40,1,10000,0);
                    try
                    {
                        cast.TargetAt(Vector3.right*40,null,sample.building,
                            sample.building ? null : new Sango.Core.Troop());
                        if (move.projectile == 5) cast.TargetAt(Vector3.right*60,null,false);
                        Assert.IsTrue(cast.CustomSource);
                        Assert.AreEqual(sample.building ? -1 : 44,cast.TargetEffect(0));
                        Assert.AreEqual(move.projectile switch { <0 => 0, 5 => 2, _ => template.CountAt(10000) },
                            cast.ShotCount, sample.title);
                        if (move.projectile == 5) Assert.AreEqual(move.water ? 7 : 6,cast.Projectile);
                        cast.Sample(.55f,camera);
                        cast.Sample(TroopCast.Hit+.1f,camera);
                        Assert.IsNull(template.Owner);
                        Assert.AreEqual(before,template.Count);
                    }
                    finally { cast.Finish(); }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(cameraObject); }
        }

        [Test]
        public void ArcFollowsSlopeAndEndsOnTarget()
        {
            var a = new Vector3(-15,8,2);
            var b = new Vector3(24,-4,19);
            Assert.AreEqual(a,TroopCast.Flight(a,b,20,32,0));
            Assert.AreEqual(b,TroopCast.Flight(a,b,20,32,1));
            Assert.Greater(TroopCast.Flight(a,b,20,32,.5f).y,Vector3.Lerp(a,b,.5f).y);
        }

        [Test]
        public void PracticeInputsCoverAllMapActions()
        {
            Assert.AreEqual(52,TroopExample.All.Length);
            CollectionAssert.AreEquivalent(bank.moves, TroopExample.All.Select(e => e.Resolve(bank)).Distinct());
        }

        [TestCaseSource(nameof(Cases))]
        public void PracticeInputRendersAndRewinds(int number)
        {
            var sample = TroopExample.All[number-1];
            var spec = sample.Resolve(bank);
            Assert.NotNull(spec,sample.title);
            using var stage = new TroopStage(bank,sample,false,number==3);
            Assert.AreEqual(sample.building,stage.defender == null);
            if (number == 46 || number == 47)
            {
                Assert.AreEqual(number==46 ? 6 : 7,stage.playback.Projectile);
                Assert.AreEqual(7,stage.playback.TargetCount);
            }
            if (number==5 || number==6 || number==9)
                Assert.AreEqual(number==5 ? 3 : number==6 ? 6 : 7,stage.playback.TargetCount);
            Assert.IsTrue(stage.Draw(.82f,18).IsCreated());
            Assert.AreEqual(spec.action is 15 or 16 ? 0 : spec.motion,stage.attacker.motion);
            stage.Draw(1.3f,-10);
            if (stage.defender) Assert.AreEqual(stage.defender.sheet ? 5 : 4,stage.defender.motion);
            stage.Draw(.1f,0);
            if (stage.defender)
            {
                Assert.AreEqual(-1,stage.defender.motion);
                Assert.AreEqual(Vector3.zero,stage.defender.offset);
            }
            stage.playback.Finish();
            stage.playback.Finish();
            Assert.IsNull(stage.attacker.Owner);
            Assert.AreEqual(-1,stage.attacker.motion);
            Assert.AreEqual(Vector3.zero,stage.attacker.offset);
            if (stage.defender) Assert.IsNull(stage.defender.Owner);
        }

        [TestCase(10,false,30), TestCase(11,false,30)]
        [TestCase(10,false,60), TestCase(11,false,60)]
        [TestCase(10,true,60), TestCase(11,true,60)]
        public void CavalryHoldsWedgeThenChargesThroughContact(int number, bool blocked, int fps)
        {
            var sample=TroopExample.All[number-1];
            using var stage=new TroopStage(bank,sample,false,blocked);
            var rider=stage.attacker;
            float Center() => rider.transform.position.x + rider.offset.x;
            float release=TroopCast.StrikeTime(sample.Resolve(bank).action);
            const float hit=1.2f;
            stage.Draw(.75f,0);
            Assert.AreEqual(7,rider.formation);
            Assert.AreEqual(1,rider.blend);
            Assert.AreEqual(-17.5f,Center(),.001f);
            stage.Draw(release,0);
            Assert.AreEqual(-17.5f,Center(),.001f);
            Assert.AreEqual(1,rider.motion);
            Assert.That(hit-release,Is.InRange(.10f,.14f));
            float last=Center(), speed=0;
            for (int frame=1; release+frame/(float)fps < hit-.0001f; frame++)
            {
                stage.Draw(release+frame/(float)fps,0);
                float step=Center()-last;
                Assert.Greater(step,speed);
                Assert.Less(Center(),5);
                Assert.AreEqual(1,rider.blend);
                Assert.AreEqual(-1,stage.defender.motion);
                speed=step;
                last=Center();
            }
            stage.Draw(hit,0);
            Assert.AreEqual(5,Center(),.001f);
            Assert.AreEqual(stage.defender.sheet ? 5 : 4,stage.defender.motion);
            stage.Draw(hit+.1f,0);
            float expected=blocked ? -10 : number==10 ? 10 : 30;
            Assert.That((Center()-5)/(expected-5),Is.InRange(.5f,1f));
            stage.Draw(hit+.28f,0);
            Assert.AreEqual(expected,Center(),.001f);
            Assert.AreEqual(0,rider.blend);
            Assert.AreEqual(-1,rider.motion);
            if (!blocked && number==10) Assert.AreEqual(Vector3.zero,stage.defender.offset);
            stage.Draw(release,0);
            Assert.AreEqual(-17.5f,Center(),.001f);
            Assert.AreEqual(Vector3.zero,stage.defender.offset);
        }


        [TestCase(5,2,29)]
        [TestCase(5,5,29)]
        [TestCase(7,2,30)]
        [TestCase(1,2,31)]
        [TestCase(3,2,32)]
        [TestCase(4,2,33)]
        [TestCase(11,2,34)]
        [TestCase(16,2,35)]
        public void EachRankRewindsAndOnlyLossesDisappear(int number,int victim,int route)
        {
            var random=Random.state;
            using var stage=new TroopStage(bank,TroopExample.All[number-1],false,route==32,null,bank.Unit(victim),10000,6000);
            var unit=stage.defender;
            stage.Draw(1.28f,0);
            var hit=unit.Reaction;
            Assert.NotNull(hit);
            Assert.AreEqual(route,hit.route);
            Assert.AreEqual(57,hit.before);
            Assert.AreEqual(39,hit.after);
            var live=hit.Sample(38);
            var lost=hit.Sample(39);
            Assert.AreEqual(1,live.alpha);
            Assert.AreNotEqual(4,live.motion,"Surviving soldiers must not play the falling track");
            if(route!=33) Assert.That(lost.alpha,Is.InRange(.001f,.999f));
            if(route==29 && victim==5)
            {
                Assert.AreEqual(5,live.motion);
                Assert.AreEqual(6,lost.motion);
                Assert.AreEqual(0,lost.height);
            }
            if(route==30) Assert.AreEqual(6,lost.motion);
            if(route is 29 or 31 or 34 or 35 && victim==2) Assert.Greater(live.height,0);
            Assert.AreEqual(0,hit.Sample(0).height);
            stage.Draw(2.5f,0);
            Assert.AreEqual(0,hit.Sample(39).alpha);
            Assert.AreEqual(0,hit.Sample(38).height);
            Assert.AreEqual(-1,hit.Sample(38).motion);
            stage.Draw(.25f,0);
            Assert.IsNull(unit.Reaction);
            stage.Draw(1.28f,70);
            Assert.AreEqual(lost.position,unit.Reaction.Sample(39).position);
            Assert.AreEqual(lost.alpha,unit.Reaction.Sample(39).alpha);
            Assert.AreEqual(random,Random.state);
            stage.playback.Finish();
            Assert.IsNull(unit.Reaction);
        }

        [TestCase(0,0)]
        [TestCase(10000,57)]
        public void NoLossAndWipeHaveDistinctLastFrames(int strength,int expected)
        {
            using var stage=new TroopStage(bank,TroopExample.All[4],false,false,null,null,10000,strength);
            stage.Draw(2.45f,0);
            var hit=stage.defender.Reaction;
            Assert.AreEqual(expected,hit.after);
            Assert.AreEqual(expected,Enumerable.Range(0,hit.before).Count(i=>hit.Sample(i).alpha>0));
        }


        // Bind real troop shells in a preview scene, without registering them in a scenario.
        // Feed the render updates that ChangeTroops produces, including reuse before the next frame.
        [TestCase(false)]
        [TestCase(true)]
        public void CombatSnapshotsSurviveLossAndPoolReuse(bool wipe)
        {
            var scene=EditorSceneManager.NewPreviewScene();
            TroopCast cast=null;
            try
            {
                const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                var template=bank.Unit(2);
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/"+template.replaces);
                var troop=new Sango.Core.Troop {Id=27, IsAlive=true, troops=10000,
                    LandTroopType=new Sango.Core.TroopType {Id=2,model=template.replaces}};
                var shell=((GameObject)PrefabUtility.InstantiatePrefab(prefab,scene))
                    .GetComponent<Sango.Render.Model.TroopModel>();
                shell.BindUnit(troop,template);
                shell.UpdateTroop(troop);
                var render=(TroopRender)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(TroopRender));
                typeof(TroopRender).GetProperty("TroopModel",flags).SetValue(render,shell);
                typeof(Sango.Core.Troop).GetProperty("Render").SetValue(troop,render);
                var marker=new GameObject("Visible troop");
                SceneManager.MoveGameObjectToScene(marker,scene);
                render.MapObject=marker.AddComponent<MapObject>();
                typeof(MapObject).GetField("_visible",flags).SetValue(render.MapObject,true);
                var camera=marker.AddComponent<Camera>();
                camera.enabled=false;
                camera.scene=scene;
                var attacker=UnityEngine.Object.Instantiate(template,marker.transform,false);
                attacker.transform.position=Vector3.left*20;
                cast=new TroopCast(attacker,bank.Resolve(3,false,false),Vector3.zero,false,false);
                var initial=shell.Unit;
                cast.TargetAt(Vector3.zero,initial,false,troop);
                cast.Capture(troop);
                troop.troops=wipe ? 0 : 6000;
                troop.IsAlive=!wipe;
                shell.UpdateTroop(troop);
                if(wipe)
                {
                    shell.BindUnit(troop,null);
                    shell.BindUnit(new Sango.Core.Troop {Id=28},template);
                    Assert.AreSame(initial,shell.Unit);
                    Assert.IsNull(shell.Unit.Owner);
                }
                cast.CommitHits();
                cast.Sample(1.34f,camera);
                Assert.AreEqual(1,cast.TargetCount);
                if(wipe)
                {
                    Assert.IsNull(shell.Unit.Reaction);
                    Assert.IsNull(shell.Unit.Owner);
                    Assert.AreEqual(0,cast.Reactions[0].after);
                    Assert.IsTrue(cast.Reactions[0].detached);
                    Assert.That(cast.Reactions[0].Sample(3).alpha,Is.InRange(.01f,.99f));
                }
                else
                {
                    Assert.AreEqual(57,initial.Reaction.before);
                    Assert.AreEqual(39,initial.Reaction.after);
                    Assert.AreEqual(31,initial.Reaction.route);
                }
            }
            finally
            {
                cast?.Finish();
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [Test]
        public void CollisionStaggersTheSecondTarget()
        {
            using var stage=new TroopStage(bank,TroopExample.All[2],false,true,null,null,10000,6000);
            stage.Draw(1.26f,0);
            var hits=stage.playback.Reactions;
            Assert.AreEqual(2,hits.Count);
            Assert.AreEqual(32,hits[0].route);
            Assert.AreEqual(29,hits[1].route);
            Assert.Less(hits[0].Sample(50).alpha,1);
            Assert.AreEqual(1,hits[1].Sample(50).alpha);
            stage.Draw(1.6f,0);
            Assert.Less(hits[1].Sample(50).alpha,1);
        }

        static IEnumerable<int> Cases() => Enumerable.Range(1,52);

        [TestCase(18)]
        [TestCase(26)]
        [TestCase(28)]
        public void ShipDoesNotApplyMovementTwice(int number)
        {
            using var stage = new TroopStage(bank,TroopExample.All[number-1],true,true);
            stage.Draw(1.05f,10);
            var mesh = new Mesh();
            try
            {
                var skin = stage.attacker.GetComponent<SkinnedMeshRenderer>();
                skin.BakeMesh(mesh);
                mesh.RecalculateBounds();
                var hull = skin.transform.TransformPoint(mesh.bounds.center);
                Assert.That(hull.x,Is.LessThan(stage.defender.transform.position.x-7));
            }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }

        [Test]
        public void StaleExitCannotResetNextPlayback()
        {
            using var stage = new TroopStage(bank,TroopExample.All[0],false,false);
            var next = new TroopCast(stage.attacker,bank.Resolve(3,false,false),Vector3.zero,true,false);
            stage.playback.Finish();
            Assert.AreSame(next,stage.attacker.Owner);
            next.Finish();
            Assert.IsNull(stage.attacker.Owner);
        }
    }
}
