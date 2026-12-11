using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sango.Core;
using Sango.Render;
using Sango.Render.Model;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

public static partial class HanTuHanMetropolisBuild
{
    const string AssetRoot="Assets/HanTuHanMetropolis";
    const string Generated=AssetRoot+"/Generated";
    const string Address="Assets/Model/Prefab/HanTu/HanMetropolis.prefab";
    const string PriorAddress="Assets/Model/Prefab/HanPK22/Changsha.prefab";
    const string Package="HanTuHanMetropolis.pkg";
    const string Donor="Assets/Mods/Content/Assets/Model/Prefab/p_city_1.prefab";
    const string Bundle="hantuhanmetropolis";
    const float FootingBottom=-5.20f;
    static Bounds originalVisual;
    static Vector3 colliderCenter,colliderSize;
    static int cityLayer;
    static bool colliderEnabled,colliderTrigger;
    static FlagSnapshot[] priorFlags;

    sealed class FlagSnapshot
    {
        readonly string name,rig;
        readonly int layer,id,columns;
        readonly Vector3 position,scale;
        readonly Quaternion rotation;
        readonly bool active,enabled,needText;
        readonly float width,height,atlasWidth,atlasHeight;

        public FlagSnapshot(FlagRender flag,Transform root)
        {
            name=flag.name; rig=FlagRig(flag); layer=flag.gameObject.layer;
            id=flag.flagId; columns=flag.xCount;
            position=root.InverseTransformPoint(flag.transform.position);
            rotation=Quaternion.Inverse(root.rotation)*flag.transform.rotation;
            scale=flag.transform.lossyScale;
            active=flag.gameObject.activeSelf; enabled=flag.enabled; needText=flag.needText;
            width=flag.flagW; height=flag.flagH; atlasWidth=flag.flagTexWidth; atlasHeight=flag.flagTexHeight;
        }

        public FlagRender Mount(IReadOnlyDictionary<string,FlagRender> donor,Transform parent)
        {
            var model=donor[name];
            Require(FlagRig(model)==rig,"Flag donor geometry mismatch for "+name);
            var flag=Object.Instantiate(model,parent,false);
            flag.name=name; flag.gameObject.layer=layer;
            flag.transform.localPosition=position; flag.transform.localRotation=rotation;
            flag.transform.localScale=scale;
            flag.gameObject.SetActive(active); flag.enabled=enabled; flag.needText=needText;
            flag.flagId=id; flag.xCount=columns;
            flag.flagW=width; flag.flagH=height; flag.flagTexWidth=atlasWidth; flag.flagTexHeight=atlasHeight;
            return flag;
        }

        public void Verify(FlagRender flag)
        {
            Require(flag && flag.name==name && FlagRig(flag)==rig && flag.gameObject.layer==layer
                && flag.transform.localPosition==position && flag.transform.localScale==scale
                && Quaternion.Angle(flag.transform.localRotation,rotation)<.01f
                && flag.gameObject.activeSelf==active && flag.enabled==enabled && flag.needText==needText
                && flag.flagId==id && flag.xCount==columns && flag.flagW==width && flag.flagH==height
                && flag.flagTexWidth==atlasWidth && flag.flagTexHeight==atlasHeight,
                "Flag differs from Changsha baseline: "+name);
            var flagMaterial=flag.GetComponentInChildren<Renderer>(true)?.sharedMaterial;
            Require(flagMaterial && flagMaterial.HasProperty("_TextTex"),"Flag material is missing atlas support");
            flag.Init((Force)null);
            flag.gameObject.SetActive(false);
        }

        static string FlagRig(FlagRender flag) =>
            string.Join("|",flag.GetComponentsInChildren<Transform>(true).Skip(1).Select(t=>t.name))+"#"+
            string.Join("|",flag.GetComponentsInChildren<Renderer>(true).Select(renderer=>renderer is SkinnedMeshRenderer skin
                ? $"{skin.sharedMesh.name}/{skin.sharedMesh.vertexCount}/{skin.bones.Length}"
                : $"{renderer.GetComponent<MeshFilter>()?.sharedMesh.name}/{renderer.GetComponent<MeshFilter>()?.sharedMesh.vertexCount}"));
    }

    static void Require(bool condition,string message)
    {
        if(!condition) throw new InvalidDataException(message);
    }

    static string Need(string variable)
    {
        string value=Environment.GetEnvironmentVariable(variable);
        if(string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Set "+variable);
        return value;
    }

    static MeshRenderer[] Surfaces(GameObject root) => root.GetComponentsInChildren<MeshRenderer>(true)
        .Where(r=>r.enabled && r.gameObject.activeInHierarchy && !r.GetComponentInParent<FlagRender>()).ToArray();

    static Bounds BoundsOf(IEnumerable<Renderer> renderers) => renderers.Select(r=>r.bounds)
        .Aggregate((first,next)=>{first.Encapsulate(next);return first;});

    static void CaptureBaseline(string path)
    {
        var bundle=AssetBundle.LoadFromFile(path);
        if(!bundle) throw new IOException("Cannot open Changsha baseline asset bundle at "+path);
        try
        {
            var prefab=bundle.LoadAsset<GameObject>(PriorAddress);
            Require(prefab,"Missing Changsha prefab");
            var instance=Object.Instantiate(prefab);
            try
            {
                originalVisual=BoundsOf(Surfaces(instance));
                var collider=instance.GetComponent<BoxCollider>();
                colliderCenter=collider.center; colliderSize=collider.size;
                colliderEnabled=collider.enabled; colliderTrigger=collider.isTrigger;
                cityLayer=instance.layer;
                priorFlags=instance.GetComponent<CityModel>().flags.Select(f=>new FlagSnapshot(f,instance.transform)).ToArray();
                Require(priorFlags.Length==5,"The Changsha baseline must have five flags");
                Debug.Log($"HAN_BASELINE min {V(originalVisual.min)}, max {V(originalVisual.max)}, collider {V(colliderSize)} at {V(colliderCenter)}");
            }
            finally {Object.DestroyImmediate(instance);}
        }
        finally {bundle.Unload(true);}
    }

    static void WriteAsset(Object data,string path)
    {
        if(AssetDatabase.LoadMainAssetAtPath(path))AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(data,path);
    }

    static string SavePrefab()
    {
        if(!AssetDatabase.IsValidFolder(Generated))AssetDatabase.CreateFolder(AssetRoot,"Generated");
        var shader=AssetDatabase.LoadAssetAtPath<Shader>(AssetRoot+"/HanTuHanMetropolis.shader");
        Require(shader,"Han metropolis shader asset is missing");
        bool shaderErrors=ShaderUtil.ShaderHasError(shader);
        string problems=string.Join("; ",ShaderUtil.GetShaderMessages(shader).Select(m=>$"{m.file}:{m.line}: {m.message}"));
        Require(shader.isSupported && !shaderErrors,
            $"Han metropolis shader support={shader.isSupported}, GPU={SystemInfo.graphicsDeviceType}: {problems}");
        Design();
        var root=new GameObject("HanTu Han Metropolis"){layer=cityLayer};
        try
        {
            var nodes=new Dictionary<string,Transform>{{"",root.transform}};
            Transform Node(string path)
            {
                if(nodes.TryGetValue(path,out var existing))return existing;
                int slash=path.LastIndexOf('/');
                string parent=slash<0?"":path.Substring(0,slash);
                var child=new GameObject(path.Substring(slash+1)){layer=cityLayer};
                child.transform.SetParent(Node(parent),false);
                return nodes[path]=child.transform;
            }
            var material=MakeMaterial(shader);
            foreach(var entry in sections)
            {
                var mesh=entry.Value.Save(entry.Key.Replace('/','_'));
                WriteAsset(mesh,Generated+"/"+mesh.name+".mesh.asset");
                var patch=Node(entry.Key).gameObject;
                patch.AddComponent<MeshFilter>().sharedMesh=mesh;
                patch.AddComponent<MeshRenderer>().sharedMaterial=material;
            }

            var box=root.AddComponent<BoxCollider>();
            box.center=colliderCenter; box.size=colliderSize; box.enabled=colliderEnabled; box.isTrigger=colliderTrigger;
            var stock=AssetDatabase.LoadAssetAtPath<GameObject>(Donor);
            Require(stock,"No donor for established flag rigs");
            var template=stock.GetComponent<CityModel>().flags.ToDictionary(f=>f.name);
            root.AddComponent<CityModel>().flags=priorFlags.Select(snapshot=>snapshot.Mount(template,root.transform)).ToArray();
            string path=Generated+"/HanMetropolis.prefab";
            Require(PrefabUtility.SaveAsPrefabAsset(root,path),"Prefab could not be saved");
            AssetDatabase.SaveAssets();
            return path;
        }
        finally {Object.DestroyImmediate(root);}
    }

    static void Batch(Action work)
    {
        try
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            CaptureBaseline(Need("HANTU_HAN_PREVIOUS"));
            work();
            EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }

    public static void Run() => Batch(()=>
    {
        string output=Need("HANTU_HAN_OUTPUT");
        string build=Path.Combine(output,"bundle-build");
        Directory.CreateDirectory(build);
        CapturePalette(Need("HANTU_HAN_SMALL_CITY"));
        string prefab=SavePrefab();
        var definition=new AssetBundleBuild {assetBundleName=Bundle,assetNames=new[]{prefab},
            addressableNames=new[]{Address}};
        var manifest=BuildPipeline.BuildAssetBundles(build,new[]{definition},
            BuildAssetBundleOptions.ChunkBasedCompression|BuildAssetBundleOptions.ForceRebuildAssetBundle,
            BuildTarget.StandaloneWindows64);
        Require(manifest && manifest.GetAllDependencies(Bundle).Length==0,"Bundle must be self-contained");
        string bundle=Path.Combine(build,Bundle);
        Verify(bundle,output,false);
        File.Copy(bundle,Path.Combine(output,Package),true);
    });

    public static void Reopen() => Batch(()=>
    {
        string output=Need("HANTU_HAN_OUTPUT");
        Verify(Path.Combine(output,Package),output,true);
    });
}
