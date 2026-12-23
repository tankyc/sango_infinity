using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sango.EditorTools;
using Sango.Render;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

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

        static IEnumerable<int> SpecialIds()=>SpecialSoldierImporter.Styles.Select(s=>s.id);

        [TestCaseSource(nameof(SpecialIds))]
        public void SpecialSpritesKeepSourceTimingAndRenderFromTheTable(int id)
        {
            var style=SpecialSoldierImporter.Styles.Single(s=>s.id==id);
            string path=System.IO.Path.Combine(Application.dataPath,"../../Build/Content/Data/Common/TroopTypes.json");
            var rows=Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(path))["TroopTypes"];
            var type=rows.Children<Newtonsoft.Json.Linq.JProperty>()
                .Select(row=>row.Value.ToObject<Sango.Core.TroopType>()).Single(t=>t.Id==id);
            Assert.AreEqual(style.Model,type.model);
            var source=bank.Unit(style.source);
            Assert.AreEqual(source.replaces,San11TroopLibrary.ResolveModel(type,true,out var visual));
            Assert.IsTrue(visual && visual.sheet && visual.CanBind());
            Assert.AreSame(SpecialSoldierImporter.Load(style),visual);
            Assert.IsEmpty(visual.GetComponentsInChildren<Renderer>(true));
            var sheet=visual.sheet;
            Assert.AreNotSame(source.sheet,sheet);
            Assert.AreEqual(San11TroopImporter.Root+style.Prefix+".png",
                AssetDatabase.GetAssetPath(sheet.material.mainTexture));
            Assert.AreEqual(source.sheet.cycle,sheet.cycle);
            Assert.AreEqual(source.sheet.tracks.Length,sheet.tracks.Length);
            for(int i=0;i<sheet.tracks.Length;i++)
            {
                var actual=sheet.tracks[i].keys;
                var original=source.sheet.tracks[i].keys;
                CollectionAssert.AreEqual(original.Select(k=>k.end),actual.Select(k=>k.end));
                foreach(var key in actual)
                {
                    var v=key.uv;
                    Assert.IsTrue(v.x>0 && v.w>0 && v.z<1 && v.y<1 && v.z>v.x && v.y>v.w);
                    Assert.AreEqual(key.size.x,1+(v.z-v.x)*sheet.material.mainTexture.width,.001f);
                    Assert.AreEqual(key.size.y,1+(v.y-v.w)*sheet.material.mainTexture.height,.001f);
                }
            }
            using var stage=new TroopStage(bank,TroopExample.All[18+style.source],false,false,visual){idleOnly=true};
            var unit=stage.attacker;
            unit.SetStrength(1);
            Assert.AreEqual(id==24?13:76,unit.Count);
            var first=ReadFrame(stage.Draw(0,-30));
            Assert.IsFalse(first.SequenceEqual(ReadFrame(stage.Draw(.2f,-30))),style.label+" 待机");
            unit.motion=style.source==4 ? 3 : 2;
            var windup=ReadFrame(stage.Draw(0,-30));
            unit.progress=.55f;
            Assert.IsFalse(windup.SequenceEqual(ReadFrame(stage.Draw(0,-30))),style.label+" 攻击");
        }

        [Test]
        public void SpecialModelUsesItsConfiguredShellAndCanReturnToThePool()
        {
            var type=new Sango.Core.TroopType {Id=18,kind=5,model="Assets/San11Troops/Soldiers/Unit5.prefab"};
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
            Assert.AreEqual(type.model,San11TroopLibrary.ResolveModel(type,true,out visual));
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
        }

        static Color32[] ReadFrame(RenderTexture target)
        {
            var old=RenderTexture.active;
            var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            try
            {
                RenderTexture.active=target;
                image.ReadPixels(new Rect(0,0,target.width,target.height),0,0,false);
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active=old;
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        [TestCase(1), TestCase(10), TestCase(16), TestCase(17)]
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
            if (stage.defender) Assert.AreEqual(4,stage.defender.motion);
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
            Assert.AreEqual(4,stage.defender.motion);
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
