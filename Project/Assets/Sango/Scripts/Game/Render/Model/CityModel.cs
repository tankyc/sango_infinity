using Sango.Core;
using UnityEngine;

namespace Sango.Render.Model
{
    public class CityModel : BuildingBaseModel
    {
        [SerializeField] MeshFilter fortress;
        [Tooltip("按 Regions.json 的 Id 索引，0 为未配置地域时的默认城池。留空可使用固定模型。")]
        [SerializeField] Mesh[] regionalMeshes;
        [Tooltip("每个地域按小、中、大三档排列，每档依次为完好、破损、重损。索引 0 的地域用作默认。")]
        [SerializeField] Mesh[] cityStages;
        Vector3[] flagAnchors;
        int appliedSize;

        // 英雄集结等旧剧本的等级统一为 1。用基础城防确定最低规模，升级可以提高规模。
        // 耐久损耗、临时加成均不改变占地，巨城使用大城档。
        public static int SizeTier(City city)
        {
            int limit = city.durabilityLimit;
            if (limit <= 0 && city.CityLevelTypeId <= 0) return 2;
            int foundation = limit >= 4000 ? 3 : limit >= 3000 ? 2 : 1;
            return Mathf.Clamp(city.CityLevelTypeId, foundation, 3);
        }

        public static int DamageTier(int durability, int limit)
        {
            if (limit <= 0) return 0;
            if (4L * durability <= limit) return 2;
            return 2L * durability <= limit ? 1 : 0;
        }

        public static int StageIndex(int region, int size, int damage) => region * 9 + (size - 1) * 3 + damage;

        void ApplySize(int size)
        {
            if (size == appliedSize) return;
            appliedSize = size;
            // 只缩放可见部分，保持根节点上的选择范围、地块和头顶板不变。
            float width = size == 1 ? .835f : size == 2 ? .94f : 1f;
            var scale = new Vector3(width, size == 1 ? .87f : size == 2 ? .95f : 1f, width);
            fortress.transform.localScale = scale;
            if (flags == null) return;
            if (flagAnchors == null)
            {
                flagAnchors = new Vector3[flags.Length];
                for (int i = 0; i < flags.Length; i++)
                    if (flags[i]) flagAnchors[i] = flags[i].transform.localPosition;
            }
            for (int i = 0; i < flags.Length; i++)
                if (flags[i]) flags[i].transform.localPosition = Vector3.Scale(flagAnchors[i], scale);
        }

        protected override void Awake()
        {
            base.Awake();
            // 地图描边使用 URP 的替换材质。只把本建筑的线宽传给描边通道，保留旗帜和地形原有设置。
            if (!fortress || !fortress.TryGetComponent(out MeshRenderer target)) return;
            Material material = target.sharedMaterial;
            if (!material || !material.HasProperty("_OutlineWidth")) return;
            var properties = new MaterialPropertyBlock();
            target.GetPropertyBlock(properties);
            properties.SetFloat("_OutlineWidth", material.GetFloat("_OutlineWidth"));
            target.SetPropertyBlock(properties);
        }

        public override void Init(BuildingBase building)
        {
            // 同一预制体会跨州复用。无主城也要先换回正确的城池，再由基类处理旗帜。
            if (fortress && cityStages != null && cityStages.Length >= 9 && building is City city)
            {
                int region = city.province?.RegionId ?? 0;
                if (region < 0 || region >= cityStages.Length / 9) region = 0;
                int size = SizeTier(city);
                int damage = DamageTier(city.durability, city.DurabilityLimit);
                Mesh mesh = cityStages[StageIndex(region, size, damage)];
                if (!mesh) mesh = cityStages[StageIndex(0, size, damage)];
                if (mesh && fortress.sharedMesh != mesh) fortress.sharedMesh = mesh;
                ApplySize(size);
            }
            else if (fortress != null && regionalMeshes != null && regionalMeshes.Length > 0)
            {
                int region = (building as City)?.province?.RegionId ?? 0;
                Mesh mesh = region > 0 && region < regionalMeshes.Length ? regionalMeshes[region] : null;
                if (mesh == null) mesh = regionalMeshes[0];
                if (mesh != null && fortress.sharedMesh != mesh)
                    fortress.sharedMesh = mesh;
            }
            base.Init(building);
        }
    }
}
