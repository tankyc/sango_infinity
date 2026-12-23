using System.IO;
using UnityEditor;
using UnityEngine;

namespace Sango.EditorTools
{
    public static class WoodlandBaker
    {
        const string Root = "Assets/Mods/Content/Assets/Model/";
        static readonly string[] Seasons = { "spring", "summer", "autumn", "winter" };

        [MenuItem("Sango/美术工具/重新烘焙四季植被")]
        public static void Bake()
        {
            Material spring = null;
            for(int i=0;i<Seasons.Length;i++)
            {
                Material material = BakeSeason(i);
                if (i==0) spring=material;
            }
            for (int i=1;i<=10;i++) WriteGrove(i+4, i.ToString(),spring);
            WriteGrove(95,"bamboo",spring);
            WriteGrove(96,"willow",spring);
            WriteGrove(97,"maple",spring);
        }

        static Material BakeSeason(int season)
        {
            string suffix="woodland_"+Seasons[season];
            string path=Root+"Texture/tex_"+suffix+".png";
            File.WriteAllBytes(path,WoodlandAtlas.Bake(season));
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            var importer=(TextureImporter)AssetImporter.GetAtPath(path);
            importer.alphaIsTransparency=true;
            importer.mipmapEnabled=true;
            importer.mipMapsPreserveCoverage=true;
            importer.alphaTestReferenceValue=.5f;
            importer.filterMode=FilterMode.Trilinear;
            importer.wrapMode=TextureWrapMode.Clamp;
            importer.anisoLevel=2;
            importer.SaveAndReimport();

            string matPath=Root+"Materials/mat_"+suffix+".mat";
            var mat=AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (!mat)
            {
                mat=new Material(Shader.Find("Sango/tree_urp"));
                AssetDatabase.CreateAsset(mat,matPath);
            }
            mat.enableInstancing=true;
            mat.renderQueue=(int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            mat.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>(path));
            // 地图直射光和季节底图叠加后，向上的树冠需要压低高光。
            mat.SetColor("_Color",new Color(.58f,.56f,.55f,1));
            mat.SetFloat("_BaseColorIntensity",.30f);
            mat.SetFloat("_Alpha",.12f);
            mat.SetFloat("_OutlineWidth",0);
            // 叶簇本身有明暗轮廓，仅绘制正向和阴影通道。
            mat.SetShaderPassEnabled("SRPDefaultUnlit",false);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssetIfDirty(mat);
            return mat;
        }

        static void WriteGrove(int id,string suffix,Material material)
        {
            string meshPath=Root+"Mesh/tree/woodland_"+suffix+".asset";
            var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            bool create=!mesh;
            if (create) mesh=new Mesh { name="woodland_"+suffix };
            new WoodlandMesh().Build(id,mesh);
            if (create) AssetDatabase.CreateAsset(mesh,meshPath);
            else
            {
                EditorUtility.SetDirty(mesh);
                AssetDatabase.SaveAssetIfDirty(mesh);
            }

            string prefab=Root+"Prefab/p_tree_"+suffix+".prefab";
            // 保持原有网格节点、图层与地图笔刷碰撞盒，新树种沿用相同的地块尺寸。
            var root=PrefabUtility.LoadPrefabContents(File.Exists(prefab)?prefab:Root+"Prefab/p_tree_3.prefab");
            try
            {
                root.name="p_tree_"+suffix;
                var filter=root.GetComponentInChildren<MeshFilter>();
                var renderer=filter.GetComponent<MeshRenderer>();
                if (filter.sharedMesh==mesh && renderer.sharedMaterial==material) return;
                filter.sharedMesh=mesh;
                renderer.sharedMaterial=material;
                PrefabUtility.SaveAsPrefabAsset(root,prefab);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    }
}
