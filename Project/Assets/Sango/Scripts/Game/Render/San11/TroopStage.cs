using System;
using System.Collections.Generic;
using Sango.Core.San11;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Sango.Render
{
    // Inputs from Batch 977's troop::examples. Shared by the title menu and the editor.
    internal readonly struct TroopExample
    {
        internal enum Variant { standard, barrage, coordinated, hit82, distantMelee }
        internal readonly string title;
        internal readonly int unit, skill;
        internal readonly bool building;
        internal readonly Variant mode;

        TroopExample(string label,int type,int id,bool wall,Variant variant=Variant.standard)
        {
            title=label;
            unit=type;
            skill=id;
            building=wall;
            mode=variant;
        }

        internal San11TroopLibrary.Move Resolve(San11TroopLibrary bank) =>
            bank.Resolve(skill,bank.Unit(unit).IsShip,building);

        internal static readonly TroopExample[] All =
        {
            new TroopExample("01  槍兵 · 突刺",2,3,false),
            new TroopExample("02  槍兵 · 螺旋突",2,4,false),
            new TroopExample("03  槍兵 · 二段突刺",2,5,false),
            new TroopExample("04  戟兵 · 熊手",3,6,false),
            new TroopExample("05  戟兵 · 橫掃",3,7,false),
            new TroopExample("06  戟兵 · 旋風",3,8,false),
            new TroopExample("07  弩兵 · 火矢",4,9,false),
            new TroopExample("08  弩兵 · 貫矢",4,10,false),
            new TroopExample("09  弩兵 · 亂射",4,11,false),
            new TroopExample("10  騎兵 · 突擊",5,12,false),
            new TroopExample("11  騎兵 · 突破",5,13,false),
            new TroopExample("12  騎兵 · 突進",5,14,false),
            new TroopExample("13  井闌 · 火矢",13,15,false),
            new TroopExample("14  衝車 · 破碎",11,16,true),
            new TroopExample("15  木獸 · 放射",12,17,false),
            new TroopExample("16  投石車 · 投石",14,18,false),
            new TroopExample("17  走舸 · 火矢",8,19,false),
            new TroopExample("18  樓船 · 猛撞",9,20,false),
            new TroopExample("19  鬥艦 · 投石",10,21,false),
            new TroopExample("20  劍兵 · 普攻",1,1,false),
            new TroopExample("21  槍兵 · 普攻",2,1,false),
            new TroopExample("22  戟兵 · 普攻",3,1,false),
            new TroopExample("23  弩兵 · 遠射",4,2,false),
            new TroopExample("24  騎兵 · 普攻",5,1,false),
            new TroopExample("25  騎兵 · 騎射",5,2,false),
            new TroopExample("26  走舸 · 近戰",8,1,false),
            new TroopExample("27  走舸 · 遠射",8,2,false),
            new TroopExample("28  樓船 · 近戰",9,1,false),
            new TroopExample("29  樓船 · 遠射",9,2,false),
            new TroopExample("30  鬥艦 · 近戰",10,1,false),
            new TroopExample("31  鬥艦 · 遠射",10,2,false),
            new TroopExample("32  槍兵 · 攻城",2,1,true),
            new TroopExample("33  弩兵 · 攻城",4,2,true),
            new TroopExample("34  樓船 · 攻城",9,1,true),
            new TroopExample("35  鬥艦 · 攻城",10,2,true),
            new TroopExample("36  弩兵 · 火矢攻城",4,9,true),
            new TroopExample("37  弩兵 · 貫矢攻城",4,10,true),
            new TroopExample("38  弩兵 · 亂射攻城",4,11,true),
            new TroopExample("39  井闌 · 火矢攻城",13,15,true),
            new TroopExample("40  木獸 · 放射攻城",12,17,true),
            new TroopExample("41  投石車 · 投石攻城",14,18,true),
            new TroopExample("42  樓船 · 火矢攻城",9,19,true),
            new TroopExample("43  鬥艦 · 投石攻城",10,21,true),
            new TroopExample("44  鬥艦 · 火矢",10,19,false),
            new TroopExample("45  鬥艦 · 猛撞",10,20,false),
            new TroopExample("46  投石車 · 範圍投石",14,18,false,Variant.barrage),
            new TroopExample("47  鬥艦 · 範圍投石",10,21,false,Variant.barrage),
            new TroopExample("48  槍兵 · 協同命中",2,1,false,Variant.coordinated),
            new TroopExample("49  槍兵 · 命中特效 82",2,1,false,Variant.hit82),
            new TroopExample("50  弩兵 · 近戰",4,1,false),
            new TroopExample("51  槍兵 · 非鄰接近戰",2,1,false,Variant.distantMelee),
            new TroopExample("52  樓船 · 火矢",9,19,false),
        };
    }

    // Preview uses the same prefab, clock and renderer as the map, in a separate scene.
    internal sealed class TroopStage : IDisposable
    {
#if UNITY_EDITOR
        readonly Scene scene;
#endif
        readonly bool runtime;
        readonly GameObject rig;
        readonly List<(SkinnedMeshRenderer skin, Mesh mesh)> models=new();
        readonly List<TroopFiles> looseFiles=new();
        GameObject wallMarker;
        const int Layer=30;
        readonly Camera camera;
        readonly RenderTexture target;
        readonly Material floorMaterial;
        readonly GameObject ground;
        internal readonly San11MapUnit attacker, defender;
        readonly List<San11MapUnit> others=new List<San11MapUnit>();
        internal readonly TroopCast playback;
        readonly Vector3 from, to, sourceStep, targetStep;
        readonly float viewSize;
        Material wallMaterial;
        internal int effectOnly=-1;
        internal bool idleOnly=false;

        internal TroopStage(San11TroopLibrary bank,TroopExample sample,bool critical,bool blocked)
            : this(bank,sample,critical,blocked,null) {}

        internal TroopStage(San11TroopLibrary bank,TroopExample sample,bool critical,bool blocked,
            San11MapUnit soldierOverride) : this(bank,sample,critical,blocked,soldierOverride,null,0,0) {}

        internal TroopStage(San11TroopLibrary bank,TroopExample sample,bool critical,bool blocked,
            San11MapUnit soldierOverride,San11MapUnit victim,int strength,int remaining)
        {
            var move=sample.Resolve(bank);
            bool barrage=sample.mode==TroopExample.Variant.barrage;
            int id=move.skill;
            bool scatter=barrage || id==11;
            runtime=Application.isPlaying;
#if UNITY_EDITOR
            if(!runtime) scene=EditorSceneManager.NewPreviewScene();
#endif
            try
            {
                rig=new GameObject("Troop practice") { hideFlags=HideFlags.HideAndDontSave };
#if UNITY_EDITOR
                if(!runtime) SceneManager.MoveGameObjectToScene(rig,scene);
#endif
                var go=Attach(new GameObject("Troop preview camera"));
                camera=go.AddComponent<Camera>();
                camera.enabled=runtime;
                if(runtime) camera.cullingMask=1<<Layer;
#if UNITY_EDITOR
                else camera.scene=scene;
#endif
                camera.clearFlags=CameraClearFlags.SolidColor;
                camera.backgroundColor=new Color(.14f,.19f,.20f);
                camera.orthographic=true;
                camera.nearClipPlane=.1f;
                camera.farClipPlane=500;
                target=new RenderTexture(960,540,24);
                camera.targetTexture=target;
                var light=Attach(new GameObject("Troop preview light"));
                var sun=light.AddComponent<Light>();
                sun.type=LightType.Directional;
                if(runtime) sun.cullingMask=1<<Layer;
                light.transform.rotation=Quaternion.Euler(55,-35,0);
                ground=new GameObject("Surface",typeof(MeshFilter),typeof(MeshRenderer));
                Attach(ground,true);
                ground.GetComponent<MeshFilter>().sharedMesh=bank.quad;
                ground.transform.SetPositionAndRotation(Vector3.down*.1f,Quaternion.Euler(90,0,0));
                ground.transform.localScale=Vector3.one*300;
                floorMaterial=new Material(bank.Unit(1).sheet.material.shader);
                floorMaterial.SetColor("_Tint",move.water ? new Color(.14f,.26f,.32f) : new Color(.27f,.32f,.24f));
                ground.GetComponent<MeshRenderer>().sharedMaterial=floorMaterial;
                float separation=move.projectile>=0 || sample.mode==TroopExample.Variant.distantMelee ? 40 : 20;
                from=Vector3.left*separation/2;
                to=-from;
                viewSize=id is 3 or 4 or 5 or 12 or 13 or 14 ? 42 :
                    scatter || id is 7 or 8 or 10 or 17 ? 33 : 24;
                attacker=Place(soldierOverride ? soldierOverride : bank.Unit(sample.unit),from,90);
                attacker.team=new Color(1,.94f,.72f);
                playback=new TroopCast(attacker,move,to,critical,sample.mode==TroopExample.Variant.coordinated,
                    sample.mode==TroopExample.Variant.hit82);
                San11MapUnit Add(Vector3 p,bool wall=false)
                {
                    if (wall)
                    {
                        var marker=GameObject.CreatePrimitive(PrimitiveType.Cube);
                        wallMarker=Attach(marker,true);
                        marker.name="建筑占位";
                        marker.transform.position=p+Vector3.up*3;
                        marker.transform.localScale=new Vector3(7,6,16);
                        wallMaterial=new Material(floorMaterial);
                        wallMaterial.SetColor("_Tint",new Color(.51f,.46f,.38f));
                        marker.GetComponent<Renderer>().sharedMaterial=wallMaterial;
                        playback.TargetAt(p,null,true);
                        return null;
                    }
                    var obj=Place(victim ? victim : bank.Unit(move.water?8:2),p,-90);
                    if(strength>0) obj.SetStrength(Model.TroopModel.Strength(strength));
                    obj.team=new Color(.76f,.89f,1);
                    playback.TargetAt(p,obj,false);
                    others.Add(obj);
                    return obj;
                }
                defender=Add(to,sample.building);
                if (id is 7 or 8 || scatter)
                {
                    var pivot=scatter ? to : from;
                    Add(pivot+new Vector3(10,0,20));
                    Add(pivot+new Vector3(10,0,-20));
                    if (id==8 || scatter)
                    {
                        Add(pivot+new Vector3(-10,0,20));
                        Add(pivot+new Vector3(-10,0,-20));
                        Add(pivot+Vector3.left*20);
                    }
                    if (scatter) Add(pivot+Vector3.right*20);
                }
                if (id is 10 or 17 || blocked && id is 3 or 5 or 20) Add(to+Vector3.right*20);
                if (!blocked && !sample.building)
                {
                    targetStep=Vector3.right*(id switch {3 or 12 or 20=>20,5 or 14=>40,6=>-20,_=>0});
                    sourceStep=Vector3.right*(id switch {6=>-20,12 or 14=>20,13=>40,_=>0});
                }
                bool chain=blocked && id is 3 or 5 or 20;
                foreach(var unit in others)
                {
                    var step=unit==defender ? targetStep : Vector3.zero;
                    int count=strength>0 ? unit.CountAt(remaining) : unit.Count;
                    playback.PracticeHit(unit,unit.transform.position+step,count,chain,chain && unit!=defender);
                }
            }
            catch { Dispose(); throw; }
        }

        GameObject Attach(GameObject go, bool manual=false)
        {
            if(runtime && manual) go.SetActive(false);
            go.transform.SetParent(rig.transform,false);
            return go;
        }

        San11MapUnit Place(San11MapUnit prefab,Vector3 position,float yaw)
        {
            var anchor=new GameObject("Unit");
            Attach(anchor,true);
            anchor.transform.SetPositionAndRotation(position,Quaternion.Euler(0,yaw,0));
            var actor=UnityEngine.Object.Instantiate(prefab,anchor.transform,false);
            var files=TroopFiles.Bind(actor);
            if (files!=null) looseFiles.Add(files);
            if(runtime)
            {
                actor.gameObject.layer=Layer;
                if(!actor.sheet)
                    models.Add((actor.GetComponent<SkinnedMeshRenderer>(),new Mesh {name="Practice model"}));
            }
            actor.SeedSoldiers(others.Count*2+(yaw>0 ? 1 : 2));
            return actor;
        }

        internal RenderTexture Draw(float time,float angle,float zoom=1)
        {
            var rot=Quaternion.Euler(32,angle,0);
            float size=effectOnly switch {
                52 or 53 or 54 or 55=>12,
                72=>6,
                38 or 39 or 47 or 48 or 56 or 87=>50,
                37 or 41 or 42 or 43 or 67=>15,
                44 or 45 or 46 or 78 or 88=>41,
                >=0=>26, _=>idleOnly ? attacker.troopType==5 ? 12 : 10 : viewSize
            };
            bool flying=effectOnly is >=52 and <=55 or 72;
            ground.transform.position=Vector3.down*(flying?20:.1f);
            camera.orthographicSize=size/zoom;
            var focus=idleOnly ? from+Vector3.up*1.5f : flying ?
                (effectOnly==72 ? Vector3.zero : Vector3.left*9) : Vector3.up*(effectOnly>=0 ? size*.23f : 3);
            camera.transform.SetPositionAndRotation(focus-rot*Vector3.forward*120,rot);
            if (effectOnly>=0) playback.PreviewEffect(effectOnly,time,camera);
            else if (idleOnly) attacker.Draw(camera,time);
            else
            {
                attacker.transform.parent.position=from+(time>=1.2f ? sourceStep : Vector3.zero);
                if (defender) defender.transform.parent.position=to+(time>=1.2f ? targetStep : Vector3.zero);
                playback.Sample(time,camera);
                attacker.Draw(camera,time);
                foreach (var unit in others) unit.Draw(camera,time);
            }
            if(runtime)
            {
                // Inactive anchors never run LateUpdate or appear in another camera.
                void Submit(Mesh mesh, Transform root, Material material) =>
                    Graphics.DrawMesh(mesh,root.localToWorldMatrix,material,Layer,camera,0,null,
                        UnityEngine.Rendering.ShadowCastingMode.Off,false);
                Submit(attacker.library.quad,ground.transform,floorMaterial);
                if(wallMarker) Submit(wallMarker.GetComponent<MeshFilter>().sharedMesh,wallMarker.transform,wallMaterial);
                foreach(var model in models)
                {
                    model.skin.BakeMesh(model.mesh);
                    Submit(model.mesh,model.skin.transform,model.skin.sharedMaterial);
                }
            }
            else camera.Render();
            return target;
        }

        public void Dispose()
        {
            playback?.Finish();
            foreach(var files in looseFiles) files.Dispose();
            looseFiles.Clear();
            if (camera) camera.targetTexture=null;
            if(rig) rig.SetActive(false);
#if UNITY_EDITOR
            if (!runtime && scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
            else
#endif
                San11Renderer.Free(rig);
            foreach(var model in models) San11Renderer.Free(model.mesh);
            San11Renderer.Free(floorMaterial);
            San11Renderer.Free(wallMaterial);
            San11Renderer.Free(target);
        }
    }

}
