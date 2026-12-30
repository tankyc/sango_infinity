using System.Collections.Generic;
using UnityEngine;
using Sango.Core;

namespace Sango.Render.Model
{
    internal static class ModelFlash
    {
        internal static readonly int Factor = Shader.PropertyToID("_FlashFactor");
        static MaterialPropertyBlock properties;

        internal static void Apply(Renderer[] renderers, float value)
        {
            if (renderers == null) return;
            properties ??= new MaterialPropertyBlock();
            foreach (Renderer target in renderers)
            {
                if (!target) continue;
                // 只修改本模型的高亮值，保留描边、迷雾等已有属性，不实例化材质。
                target.GetPropertyBlock(properties);
                properties.SetFloat(Factor, value);
                target.SetPropertyBlock(properties);
            }
        }
    }

    public class BuildingBaseModel : MonoBehaviour
    {
        public FlagRender[] flags;

        public Renderer[] flashRenderers;
        public bool flashFalg = false;
        Vector2 flashFactor = new Vector2(1f, 1.8f);
        float flashTime = 0.6f;
        float curFactor = 0;
        float factorDir = 1;

        public GameObject maxLevelEffect;

        protected virtual void Awake()
        {
            int flagLayer = LayerMask.NameToLayer("Flag");
            if (flags != null)
            {
                for (int i = 0; i < flags.Length; i++)
                {
                    if (flags[i] != null)
                        UnityTools.SetLayer(flags[i].gameObject, flagLayer);
                }
            }

            MeshRenderer[] allRenderers = GetComponentsInChildren<MeshRenderer>();
            List<Renderer> filtered = new List<Renderer>(allRenderers.Length);
            for (int i = 0; i < allRenderers.Length; i++)
            {
                MeshRenderer r = allRenderers[i];
                if (r == null || r.gameObject.layer == flagLayer || r.GetComponentInParent<FlagRender>() != null)
                    continue;
                filtered.Add(r);
            }
            flashRenderers = filtered.ToArray();
            ModelFlash.Apply(flashRenderers, 1);
        }

        public virtual void SetFlash(bool b)
        {
            flashFalg = b;
            if(!flashFalg)
            {
                ModelFlash.Apply(flashRenderers, 1);
            }
        }

        private void Update()
        {
            if(flashFalg)
            {
                curFactor += Time.deltaTime * factorDir;
                if(curFactor > flashTime && factorDir > 0)
                {
                    curFactor = flashTime;
                    factorDir = -1;
                }
                else if(curFactor < 0 && factorDir < 0)
                {
                    curFactor = 0;
                    factorDir = 1;
                }
                float v = Mathf.Lerp(flashFactor.x, flashFactor.y, curFactor / flashTime);
                ModelFlash.Apply(flashRenderers, v);
            }
        }

        public virtual void Init(BuildingBase building)
        {
            if (building.BelongForce == null)
            {
                foreach (FlagRender flag in flags)
                {
                    if (flag != null)
                    {
                        flag.gameObject.SetActive(false);
                    }
                }
                return;
            }

            if (flags != null)
            {
                foreach (FlagRender flag in flags)
                {
                    if (flag != null)
                    {
                        flag.gameObject.SetActive(true);
                        flag.Init(building.BelongForce);
                    }
                }
            }
        }
    }
}
