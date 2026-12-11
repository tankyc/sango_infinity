using System;
using System.IO;
using System.Linq;
using Sango.Render.Model;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static partial class HanTuHanMetropolisBuild
{
    static string V(Vector3 value) => value.ToString("F7");

    static Bounds Landmark(GameObject clone,string path)
    {
        var spot=clone.transform.Find(path);
        Require(spot,"Missing landmark "+path);
        var renderers=spot.GetComponentsInChildren<MeshRenderer>();
        Require(renderers.Length>0,"Landmark has no geometry "+path);
        return BoundsOf(renderers);
    }

    static void Verify(string package,string output,bool makePreviews)
    {
        var bundle=AssetBundle.LoadFromFile(package);
        if(!bundle)throw new IOException("Could not reopen "+package);
        try
        {
            var prefab=bundle.LoadAsset<GameObject>(Address);
            Require(prefab && bundle.GetAllAssetNames().Length==1 && prefab.transform.position==Vector3.zero
                && prefab.transform.rotation==Quaternion.identity && prefab.transform.localScale==Vector3.one,
                "The bundle asset address or prefab root is invalid");
            var clone=Object.Instantiate(prefab);
            try
            {
                Require(!clone.GetComponentsInChildren<Transform>(true).Any(t=>
                    GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)>0),"Missing script on prefab");
                var city=clone.GetComponent<CityModel>();
                var box=clone.GetComponent<BoxCollider>();
                Require(city && box && clone.layer==cityLayer && box.center==colliderCenter && box.size==colliderSize
                    && box.enabled==colliderEnabled && box.isTrigger==colliderTrigger,"Changes to the original city collider");
                Require(city.flags.Length==priorFlags.Length,"City flag count differs");
                for(int i=0;i<city.flags.Length;i++)priorFlags[i].Verify(city.flags[i]);

                var surfaces=Surfaces(clone);
                var foot=clone.transform.Find("Ground/Embedded Stone Footing");
                Require(foot,"The terrain footing is missing");
                var visible=BoundsOf(surfaces.Where(r=>!r.transform.IsChildOf(foot)));
                var total=BoundsOf(surfaces);
                Require((visible.min-originalVisual.min).sqrMagnitude<1e-7f
                    && (visible.max-originalVisual.max).sqrMagnitude<1e-7f,
                    $"City bounds differ from original. Land surface extends from {V(visible.min)} to {V(visible.max)}");
                Require(Mathf.Abs(total.min.y-FootingBottom)<1e-5f && total.size.x==visible.size.x
                    && total.size.z==visible.size.z,"The foundation footing changes the XZ footprint");
                Require(surfaces.Length<=20,"City exceeds the intended map draw budget");
                foreach(var renderer in surfaces)
                {
                    var m=renderer.sharedMaterial;
                    Require(renderer.sharedMaterials.Length==1 && m && m.shader.isSupported && !ShaderUtil.ShaderHasError(m.shader)
                        && m.FindPass("FORWARD")>=0 && m.GetTexture("_SurfaceMaps") is Texture2DArray && m.HasProperty("_FlashFactor"),
                        "Material does not support the intended surface or map selection pulse: "+renderer.name);
                }

                var south=Landmark(clone,"Defences/South");
                var court=Landmark(clone,"Landmarks/Inner Ward Gate");
                var hall=Landmark(clone,"Landmarks/Terraced Prefectural Hall");
                var eastTower=Landmark(clone,"Landmarks/Northeast Arrow Tower");
                var westTower=Landmark(clone,"Landmarks/Northwest Arrow Tower");
                Landmark(clone,"Courtyards/West Market Ward");
                Landmark(clone,"Courtyards/East Garrison Ward");
                Require(Mathf.Abs(hall.center.x)<.001f && hall.center.z>8f && court.center.z>0 && court.center.z<hall.center.z
                    && hall.max.y>south.max.y && Mathf.Abs(eastTower.max.y-visible.max.y)<.001f
                    && Mathf.Abs(westTower.max.y-visible.max.y)<.001f && eastTower.center.x>13
                    && westTower.center.x<-13 && westTower.center.z>14 && eastTower.center.z>14,
                    "The ward or the paired arrow towers are misplaced");
                VerifyGates(clone);

                clone.transform.SetPositionAndRotation(P(300,4.75f,520),Quaternion.Euler(0,90,0));
                Physics.SyncTransforms();
                Require(box.Raycast(new Ray(clone.transform.position+Vector3.up*50,Vector3.down),out _,100),
                    "The rotated city cannot be picked with the original map editor collider");
                clone.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);

                int vertices=surfaces.Sum(r=>r.GetComponent<MeshFilter>().sharedMesh.vertexCount);
                if(makePreviews)
                {
                    var previewShader=surfaces[0].sharedMaterial.shader;
                    Preview(previewShader,output,"01-漢式主城-斜視.png",P(-46,49,-65),P(0,2.6f,0),28.8f,false);
                    Preview(previewShader,output,"02-漢式主城-俯視.png",P(0,63,0),Vector3.zero,27.1f,true);
                    Preview(previewShader,output,"03-官署與箭樓.png",P(40,31,-17),P(3.3f,4.5f,9.7f),20.8f,false);
                    File.WriteAllLines(Path.Combine(output,"verification.txt"),new[]{
                        "HanTuHanMetropolis:"+Address,
                        $"Unity {Application.unityVersion} · standalone Windows x64 · bundle reopened from final .pkg",
                        $"Baseline/above-ground min {V(visible.min)} · max {V(visible.max)}",
                        $"Above-ground size {V(visible.size)} · center {V(visible.center)}",
                        $"Embedded stone footing min y {total.min.y:F2} with the same XZ footprint",
                        $"Original CityModel, five matching flags, layer {cityLayer}, collider {V(box.size)} @ {V(box.center)}",
                        $"Material bindings passed selection and URP shader checks ({surfaces.Length} renderers, {vertices} vertices)",
                        $"Terraced Prefectural Hall center {V(hall.center)}",
                        $"Twin open-gallery arrow towers peak {eastTower.max.y:F6} world units",
                        "Four gatehouses and the inner ward gateway pass opening and lintel raycast checks",
                        "South gate has spanwise checks for three distinct passages",
                    });
                }
                Debug.Log($"HAN_METROPOLIS_OK {Address} visible {V(visible.min)} to {V(visible.max)} total {V(total.size)} "
                    + $"renderers {surfaces.Length} vertices {vertices} flags {city.flags.Length} gates 5");
            }
            finally{Object.DestroyImmediate(clone);}
        }
        finally{bundle.Unload(true);}
    }

    static void VerifyGates(GameObject clone)
    {
        var families=clone.transform.Find("Defences").GetComponentsInChildren<MeshFilter>()
            .Concat(clone.transform.Find("Landmarks/Inner Ward Gate").GetComponentsInChildren<MeshFilter>());
        var blockers=families.Select(filter=>
        {
            var collider=filter.gameObject.AddComponent<MeshCollider>();
            collider.sharedMesh=filter.sharedMesh;
            return collider;
        }).ToArray();
        try
        {
            Physics.SyncTransforms();
            void Portal(string label,Vector3 middle,Vector3 inward,float[] open,float wall,float lintel,float span=3.2f)
            {
                Vector3 across=Vector3.Cross(Vector3.up,inward);
                bool Hits(Vector3 at)=>blockers.Any(c=>c.Raycast(new Ray(at-inward*span,inward),out _,span*2f));
                foreach(float offset in open)
                    Require(!Hits(middle+across*offset),$"{label} passage is blocked at {offset}");
                Require(Hits(middle+across*wall),label+" control ray missed a wall or pier");
                Require(Hits(middle+Vector3.up*lintel),label+" control ray missed a lintel");
            }
            Portal("South",P(0,1.27f,-FrontWallZ),Vector3.forward,
                new[]{-3.12f,-2.3f,-1.06f,0,1.06f,2.3f,3.12f},1.66f,2.36f);
            Portal("North",P(0,1.27f,FrontWallZ),Vector3.back,new[]{-1f,0,1f},2.1f,1.95f);
            Portal("East",P(SideWallX,1.27f,CrossStreetZ),Vector3.left,new[]{-1f,0,1f},2.1f,1.93f);
            Portal("West",P(-SideWallX,1.27f,CrossStreetZ),Vector3.right,new[]{-1f,0,1f},2.1f,1.93f);
            Portal("Ward",P(0,1.18f,CourtEntryZ),Vector3.forward,new[]{-1f,0,1f},3f,1.23f,1.4f);
        }
        finally {foreach(var collider in blockers)Object.DestroyImmediate(collider);}
    }

    static void Preview(Shader previewShader,string output,string name,Vector3 eye,Vector3 at,float scale,bool plan)
    {
        var cameraObject=new GameObject("Preview camera");
        var terrain=GameObject.CreatePrimitive(PrimitiveType.Plane);
        var sunObject=new GameObject("Preview sun");
        var target=new RenderTexture(1440,1120,24,RenderTextureFormat.ARGB32){antiAliasing=4};
        var pixels=new Texture2D(target.width,target.height,TextureFormat.RGB24,false,false);
        Material ground=null;
        Texture2DArray grass=null;
        var prior=RenderTexture.active;
        try
        {
            Color background=new Color(.265f,.326f,.253f);
            ground=new Material(previewShader);
            grass=new Texture2DArray(4,4,1,TextureFormat.RGBA32,false,false);
            grass.SetPixels32(Enumerable.Repeat(new Color32(83,99,76,255),16).ToArray(),0);
            grass.Apply();
            ground.SetTexture("_SurfaceMaps",grass);
            var grassRenderer=terrain.GetComponent<MeshRenderer>();
            grassRenderer.sharedMaterial=ground;
            grassRenderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            terrain.transform.position=Vector3.down*.038f;
            terrain.transform.localScale=Vector3.one*15f;
            var sun=sunObject.AddComponent<Light>();
            sun.type=LightType.Directional;
            sun.transform.rotation=Quaternion.Euler(53,26,0);
            sun.color=new Color(1,.961f,.908f);
            sun.intensity=1.13f;
            sun.shadows=LightShadows.Soft;
            sun.shadowStrength=.78f;
            var camera=cameraObject.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=background;
            camera.transform.position=eye;
            camera.transform.LookAt(at,plan?Vector3.forward:Vector3.up);
            camera.orthographic=true;
            camera.orthographicSize=scale;
            camera.farClipPlane=200f;
            camera.targetTexture=target;
            camera.Render();
            RenderTexture.active=target;
            pixels.ReadPixels(new Rect(0,0,pixels.width,pixels.height),0,0);
            pixels.Apply();
            Require(pixels.GetPixels32().Select(p=>p.r+256*p.g+65536*p.b).Distinct().Take(512).Count()==512,
                "The city preview is blank or invalid");
            File.WriteAllBytes(Path.Combine(output,name),pixels.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active=prior;
            target.Release();
            Object.DestroyImmediate(target); Object.DestroyImmediate(pixels);
            Object.DestroyImmediate(cameraObject); Object.DestroyImmediate(terrain); Object.DestroyImmediate(sunObject);
            if(ground)Object.DestroyImmediate(ground);
            if(grass)Object.DestroyImmediate(grass);
        }
    }
}
