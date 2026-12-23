using UnityEngine;
using Sango.Core;

namespace Sango.Render.Model
{
    public class BuildingModel : BuildingBaseModel
    {
        static readonly int OutlineWidth = Shader.PropertyToID("_OutlineWidth");

        protected override void Awake()
        {
            base.Awake();
            // 地图的描边通道使用替换材质，仅对明确指定线宽的设施传入覆盖值。
            // flashRenderers 已经排除了旗帜。共享材质和第三方建筑保持原样。
            foreach (var target in flashRenderers)
            {
                var mat = target.sharedMaterial;
                if (!mat || !mat.HasProperty(OutlineWidth) || mat.GetTag("SangoMapOutline", false) != "Material")
                    continue;
                var properties = new MaterialPropertyBlock();
                target.GetPropertyBlock(properties);
                properties.SetFloat(OutlineWidth, mat.GetFloat(OutlineWidth));
                target.SetPropertyBlock(properties);
            }
        }

        internal HanFacilityMotion Motion { get; private set; }
        bool checkedMotion;

        public void Init(Building building)
        {
            base.Init(building);
            if (Application.isPlaying && !checkedMotion)
            {
                checkedMotion = true;
                Motion = HanFacilityMotion.Attach(transform);
            }
        }
    }
}
