using System.IO;
using Sango.Render.Model;
using UnityEditor;
using UnityEngine;

namespace Sango.EditorTools
{
    public static class HanCityBaker
    {
        const string Root = "Assets/Mods/Content/Assets/Model/";
        const string Atlas = Root + "Texture/tex_han_city.png";
        const string MaterialPath = Root + "Materials/mat_han_city.mat";

        [MenuItem("Sango/美术工具/重新烘焙汉末城池")]
        public static void Bake()
        {
            BakeAppearance();
            BakeCityStages();
            BakeOutposts();
        }

        [MenuItem("Sango/美术工具/仅更新城池规模与破损")]
        public static void BakeCityStages()
        {
            var regions = new Mesh[7 * 9];
            var capital = new Mesh[9];
            string[] sizes = { "", "_Small", "", "_Large" };
            string[] states = { "", "_Damaged", "_Ruined" };
            foreach (HanCityMesh.Style style in System.Enum.GetValues(typeof(HanCityMesh.Style)))
            for (int size = 1; size <= 3; size++)
            for (int damage = 0; damage < 3; damage++)
            {
                string name = "city/han_" + style + sizes[size] + states[damage];
                Mesh mesh = WriteMesh(name, new HanCityMesh(style, size, damage).Build);
                int slot = CityModel.StageIndex(0, size, damage);
                if (style == HanCityMesh.Style.Capital)
                    capital[slot] = mesh;
                else
                {
                    regions[CityModel.StageIndex((int)style, size, damage)] = mesh;
                    if (style == HanCityMesh.Style.Central) regions[slot] = mesh;
                }
            }
            BindStages("p_city_1", regions);
            BindStages("p_city_2", capital);
        }

        static void BindStages(string name, Mesh[] meshes)
        {
            string path = Root + "Prefab/" + name + ".prefab";
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var model = new SerializedObject(root.GetComponent<CityModel>());
                var stages = model.FindProperty("cityStages");
                stages.arraySize = meshes.Length;
                for (int i = 0; i < meshes.Length; i++)
                    stages.GetArrayElementAtIndex(i).objectReferenceValue = meshes[i];
                if (model.ApplyModifiedPropertiesWithoutUndo())
                    PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        [MenuItem("Sango/美术工具/仅更新汉末建筑贴图与材质")]
        public static void BakeAppearance()
        {
            File.WriteAllBytes(Atlas, HanCityAtlas.Bake());
            AssetDatabase.ImportAsset(Atlas, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(Atlas);
            importer.mipmapEnabled = true;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 4;
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();

            Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (!material)
            {
                var source = AssetDatabase.LoadAssetAtPath<Material>(Root + "Materials/mat_city_1.mat");
                material = new Material(source.shader) { renderQueue = source.renderQueue, enableInstancing = true };
                AssetDatabase.CreateAsset(material, MaterialPath);
            }
            material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Atlas));
            material.SetFloat("_BaseColorIntensity", .30f);
            // 垛口和瓦脊的间距小，地图默认线宽在常用缩放下会把这些间隙填黑。
            material.SetFloat("_OutlineWidth", .125f);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
        }

        [MenuItem("Sango/美术工具/重新烘焙汉末关卡与港口")]
        public static void BakeOutposts()
        {
            WriteMesh("gate/han_Pass_Lv1", new HanCityMesh(HanCityMesh.Style.Central).BuildMinorPass);
            foreach (HanCityMesh.Style style in System.Enum.GetValues(typeof(HanCityMesh.Style)))
            {
                if (style == HanCityMesh.Style.Capital) continue;
                WriteMesh("gate/han_Pass_" + style, new HanCityMesh(style).BuildPass);
                WriteMesh("port/han_Port_" + style, new HanCityMesh(style).BuildPort);
            }
        }

        static Mesh WriteMesh(string name, System.Action<Mesh> build)
        {
            string path = Root + "Mesh/" + name + ".asset";
            Mesh asset = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            // 原位写入顶点与 UV，保留预制体引用并同步更新已加载的渲染缓冲。
            bool create = asset == null;
            if (create) asset = new Mesh { name = System.IO.Path.GetFileName(name) };
            build(asset);
            if (create)
                AssetDatabase.CreateAsset(asset, path);
            else
            {
                EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssetIfDirty(asset);
            }
            return asset;
        }
    }
}
