using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEditor;

namespace Sango.EditorTools
{
    internal sealed class HanFacilityPart
    {
        internal string name, parent;
        internal Vector3 origin;
        internal Mesh mesh;
    }

    // 静态网格保留在 default 下，活动部件独立绕轴，共用原材质。
    public static class HanFacilityBaker
    {
        const string Root = "Assets/Mods/Content/Assets/Model/";
        const string MeshFolder = Root + "Mesh/town/";
        const string TexturePath = Root + "Texture/tex_han_facilities.png";
        const string Plot = "4622";
        // 新预制体继承同系列的旗帜、碰撞体与满级效果。每个等级单独寻址，建造预览也能正确显示。
        static readonly Dictionary<string,string> Templates = new Dictionary<string,string>
        {
            { "sling_site", "toushitai_broken" },
            { "stone_maze", "4308" },
            { "bandit_camp", "4308" },
            { "rockfall", "4308" },
            { "levee", "4308" },
            { "ford", "4308" },
            { "crags", "4308" },
            { "frontier_wall", "4308" },
            { "relics", "4308" },
            { "shrine", "4308" },
            { "ancestral_hall", "4308" },
            { "market_site", "4624" },
            { "farm_site", "4624" },
            { "barracks_site", "4624" },
            { "forge_site", "4624" },
            { "stable_site", "4624" },
            { "workshop_site", "4624" },
            { "shipyard_site", "4624" },
            { "market_frame", "4624" },
            { "market_3", "4703" },
            { "farm_frame", "4624" },
            { "farm_3", "4705" },
            { "barracks_frame", "4624" },
            { "barracks_3", "4707" },
            { "forge_frame", "4624" },
            { "forge_3", "4709" },
            { "stable_frame", "4624" },
            { "stable_3", "4711" },
            { "workshop_2", "4616" },
            { "workshop_frame", "4624" },
            { "workshop_3", "4616" },
            { "shipyard_2", "4638" },
            { "shipyard_frame", "4624" },
            { "shipyard_3", "4638" },
        };

        public static readonly string[] Models = (
            "4622 4624 4610 4626 4608 4612 4614 4618 4616 4638 4636 4665 4670 4675 " +
            "4680 4685 4690 4695 4697 4699 4701 4703 4705 4707 4709 4711 " +
            "4304 4310 4312 4487 lianlulou toushitai taigutai junyuetai 4308 " +
            "4284 4294 4447 4298 toushitai_broken taigutai_create taigutai_broken " +
            "junyuetai_create junyuetai_broken wall wall_n wall_building tulei_p tulei_n tulei_building " +
            "4552 4554 4556 4558 4562 4564 4572 4574 4576 4578 4580 4582 4584").Split(' ').Concat(Templates.Keys).ToArray();

        static string MeshPath(string id) => MeshFolder+"han_"+id+".asset";
        static string PrefabPath(string id) => Root+"Prefab/"+id+".prefab";

        public static Mesh Build(string id)
            => Build(id,null);

        static Mesh Build(string id, List<HanFacilityPart> parts)
        {
            var mesh = new Mesh { name = "han_" + id };
            new HanCityMesh(HanCityMesh.Style.Central).BuildFacility(id,mesh,parts);
            CheckMesh(id, mesh);
            if (parts!=null)
                foreach (var part in parts)
                {
                    part.mesh.name="motion_"+id+"_"+part.name;
                    CheckMesh(part.mesh.name,part.mesh);
                }
            return mesh;
        }

        public static byte[] TextureData() => HanFacilityAtlas.Bake(Root+"Texture/tex_han_city.png");

        static void CheckMesh(string id, Mesh mesh)
        {
            var positions = mesh.vertices;
            var normals = mesh.normals;
            var uv = mesh.uv;
            var triangles = mesh.triangles;
            if (mesh.subMeshCount != 1 || triangles.Length == 0 || uv.Length != positions.Length)
                throw new InvalidDataException(id+" mesh");
            for (int i=0; i<triangles.Length; i+=3)
            {
                int a=triangles[i], b=triangles[i+1], c=triangles[i+2];
                var face=Vector3.Cross(positions[b]-positions[a],positions[c]-positions[a]);
                if (face.sqrMagnitude < 1e-9f || Vector3.Dot(face,normals[a])<=0 ||
                    Vector3.Dot(face,normals[b])<=0 || Vector3.Dot(face,normals[c])<=0)
                    throw new InvalidDataException(id+" triangle "+i/3);
            }
            foreach (var point in uv)
                if (!(point.x>=0 && point.x<=1 && point.y>=0 && point.y<=1))
                    throw new InvalidDataException(id+" UV");
            var min=mesh.bounds.min;
            var max=mesh.bounds.max;
            if (id=="wall_n" || id=="tulei_n")
            {
                if (Mathf.Abs(min.x+22.4f)>.001f || Mathf.Abs(max.x)>.001f)
                    throw new InvalidDataException(id+" wall link");
            }
            else if (Mathf.Max(-min.x,-min.z,max.x,max.z)>10.01f)
                throw new InvalidDataException(id+" footprint "+mesh.bounds);
        }

        static MeshFilter Filter(GameObject root)
        {
            var node=root.transform.Find("default");
            var filter=node ? node.GetComponent<MeshFilter>() : null;
            if (!filter || !filter.sharedMesh || !filter.GetComponent<MeshRenderer>() ||
                filter.GetComponent<MeshRenderer>().sharedMaterials.Length!=1)
                throw new InvalidDataException("Unexpected prefab layout: "+root.name);
            return filter;
        }

        static Material MaterialFor(bool plot, Texture2D atlas)
        {
            string name = plot ? "mat_han_plot" : "mat_han_facilities";
            string path = Root+"Materials/"+name+".mat";
            var mat=AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat)
            {
                var template=AssetDatabase.LoadAssetAtPath<Material>(Root+"Materials/"+(plot ? "4527_blend" : "mat_han_city")+".mat");
                mat=new Material(template) { name=name };
                AssetDatabase.CreateAsset(mat,path);
            }
            mat.enableInstancing=true;
            mat.SetTexture("_BaseMap",atlas);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex",atlas);
            mat.SetOverrideTag("SangoMapOutline", "Material");
            mat.SetFloat("_OutlineWidth",plot ? 0 : .052f);
            mat.SetFloat("_BaseColorIntensity",.30f);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssetIfDirty(mat);
            return mat;
        }

        // 旗杆落在角台或台基上，避开正门、踏步和投石臂。保留原旗帜的方向和缩放。
        static bool AlignFlag(GameObject root, string id)
        {
            var flags = root.GetComponent<Sango.Render.Model.BuildingModel>().flags;
            if (flags == null || flags.Length != 1 || !flags[0]) return false;
            // 其余地标保留原生势力旗的引用，将落点设在地表。
            var flag = flags[0].transform;
            Vector3 anchor;
            switch (id)
            {
                case "4304": anchor = new Vector3(7.2f,2.02f,5.48f); break;
                case "4310": anchor = new Vector3(6.78f,5.38f,6.64f); break;
                case "4312": anchor = new Vector3(6.53f,5.88f,6.52f); break;
                case "4308": anchor = new Vector3(6.78f,2.64f,6.16f); break;
                case "4487": case "lianlulou": anchor = new Vector3(6.45f,.04f,5.72f); break;
                case "toushitai": anchor = new Vector3(5.61f,1.04f,5.74f); break;
                case "taigutai": case "junyuetai": anchor = new Vector3(5.85f,1.04f,5.62f); break;
                default: anchor = new Vector3(6.5f,Templates.ContainsKey(id) ? .04f : .33f,6.51f); break;
            }
            if (flag.localPosition == anchor) return false;
            flag.localPosition = anchor;
            PrefabUtility.RecordPrefabInstancePropertyModifications(flag);
            EditorUtility.SetDirty(flag);
            return true;
        }

        static Mesh SaveMesh(Mesh source, string path)
        {
            var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (!mesh)
            {
                AssetDatabase.CreateAsset(source,path);
                return source;
            }
            mesh.Clear();
            mesh.vertices=source.vertices;
            mesh.uv=source.uv;
            mesh.triangles=source.triangles;
            mesh.normals=source.normals;
            mesh.UploadMeshData(false);
            EditorUtility.SetDirty(mesh);
            AssetDatabase.SaveAssetIfDirty(mesh);
            return mesh;
        }

        static void SaveParts(string id,List<HanFacilityPart> parts, Material mat)
        {
            var path=PrefabPath(id);
            var root=PrefabUtility.LoadPrefabContents(path);
            try
            {
                var body=Filter(root).transform;
                var nodes=new Dictionary<string,Transform>();
                foreach(var part in parts)
                {
                    var parent=part.parent==null?body:nodes[part.parent];
                    var node=parent.Find(part.name);
                    if(!node)
                    {
                        node=new GameObject(part.name,typeof(MeshFilter),typeof(MeshRenderer)).transform;
                        node.SetParent(parent,false);
                    }
                    node.gameObject.layer=body.gameObject.layer;
                    node.localPosition=parent.InverseTransformPoint(body.TransformPoint(part.origin));
                    node.localRotation=Quaternion.identity;
                    node.localScale=Vector3.one;
                    node.GetComponent<MeshFilter>().sharedMesh=SaveMesh(part.mesh,MeshFolder+part.mesh.name+".asset");
                    node.GetComponent<MeshRenderer>().sharedMaterial=mat;
                    nodes.Add(part.name,node);
                }
                PrefabUtility.SaveAsPrefabAsset(root,path,out bool ok);
                if(!ok) throw new IOException(path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        [MenuItem("Sango/美术工具/重新烘焙汉末内政与军事设施")]
        public static void Bake()
        {
            var meshes=new Mesh[Models.Length];
            var moving=new List<HanFacilityPart>[Models.Length];
            try
            {
                // 所有几何与源节点先通过检查，再写入资源。
                for (int i=0;i<Models.Length;i++)
                {
                    string id = Models[i];
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(id));
                    if (!go && Templates.TryGetValue(id, out string template))
                        go = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(template));
                    Filter(go);
                    moving[i]=new List<HanFacilityPart>();
                    meshes[i]=Build(Models[i],moving[i]);
                }
                System.IO.File.WriteAllBytes(TexturePath,TextureData());
                AssetDatabase.ImportAsset(TexturePath,ImportAssetOptions.ForceSynchronousImport);
                var importer=(TextureImporter)AssetImporter.GetAtPath(TexturePath);
                importer.maxTextureSize=2048;
                importer.mipmapEnabled=true;
                importer.filterMode=FilterMode.Trilinear;
                importer.anisoLevel=4;
                importer.alphaSource=TextureImporterAlphaSource.None;
                importer.wrapMode=TextureWrapMode.Clamp;
                importer.SaveAndReimport();
                var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
                var main=MaterialFor(false,texture);
                var plot=MaterialFor(true,texture);
                for(int i=0;i<Models.Length;i++)
                {
                    string id=Models[i], path=MeshPath(id);
                    var mesh=SaveMesh(meshes[i],path);
                    if (Templates.TryGetValue(id, out string template) && !System.IO.File.Exists(PrefabPath(id)))
                    {
                        if (!AssetDatabase.CopyAsset(PrefabPath(template),PrefabPath(id)))
                            throw new IOException("Cannot copy " + id);
                    }
                    var source=AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(id));
                    var filter=Filter(source);
                    var renderer=filter.GetComponent<MeshRenderer>();
                    var mat=id==Plot ? plot : main;
                    bool moved = AlignFlag(source, id);
                    if (moved || filter.sharedMesh!=mesh || renderer.sharedMaterial!=mat)
                    {
                        filter.sharedMesh=mesh;
                        renderer.sharedMaterial=mat;
                        EditorUtility.SetDirty(filter);
                        EditorUtility.SetDirty(renderer);
                        PrefabUtility.SavePrefabAsset(source);
                    }
                    if(moving[i].Count>0) SaveParts(id,moving[i],mat);
                }
                Validate();
            }
            finally
            {
                foreach (var mesh in meshes)
                    if (mesh && !EditorUtility.IsPersistent(mesh)) UnityEngine.Object.DestroyImmediate(mesh);
                foreach (var parts in moving)
                    if(parts!=null) foreach(var part in parts)
                        if(part.mesh && !EditorUtility.IsPersistent(part.mesh)) UnityEngine.Object.DestroyImmediate(part.mesh);
            }
        }

        public static int Validate()
        {
            int triangles=0;
            foreach (string id in Models)
            {
                var go=AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(id));
                var filter=Filter(go);
                var renderer=filter.GetComponent<MeshRenderer>();
                var mat=renderer.sharedMaterial;
                if (AssetDatabase.GetAssetPath(filter.sharedMesh)!=MeshPath(id) ||
                    !mat || !mat.enableInstancing || ShaderUtil.ShaderHasError(mat.shader) ||
                    mat.GetTag("SangoMapOutline", false)!="Material" ||
                    AssetDatabase.GetAssetPath(mat.GetTexture("_BaseMap"))!=TexturePath)
                    throw new InvalidDataException(id+" asset references");
                if (id==Plot && (renderer.shadowCastingMode!=UnityEngine.Rendering.ShadowCastingMode.Off ||
                    !mat.HasProperty("_BlendHeight"))) throw new InvalidDataException("Plot instancing");
                CheckMesh(id,filter.sharedMesh);
                triangles+=(int)filter.sharedMesh.GetIndexCount(0)/3;
                foreach(var child in filter.GetComponentsInChildren<MeshFilter>(true))
                {
                    if(child==filter) continue;
                    if(!child.sharedMesh || child.GetComponent<MeshRenderer>().sharedMaterial!=mat)
                        throw new InvalidDataException(id+" part "+child.name);
                    CheckMesh(child.name,child.sharedMesh);
                    triangles+=(int)child.sharedMesh.GetIndexCount(0)/3;
                }
            }
            return triangles;
        }
    }
}
