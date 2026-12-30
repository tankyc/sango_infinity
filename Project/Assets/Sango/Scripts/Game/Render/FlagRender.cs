using Sango.Core;
using System.Collections.Generic;
using UnityEngine;

namespace Sango.Render
{
    public class FlagRender : MonoBehaviour
    {
        public float flagW = 25;
        public float flagH = 19;
        public int xCount = 10;
        public float flagTexWidth = 256;
        public float flagTexHeight = 256;
        public int flagId = 40;
        public bool needText = true;

        /// <summary>
        /// 旗面文字是否使用"全场共享文字图集"。
        ///
        /// 启用后所有旗帜共享同一个启用 GPU Instancing 的运行时材质实例
        /// （_TextTex 绑定到同一张 FlagTextAtlas），并在运行期交给 FlagBatchRenderer
        /// 通过 Graphics.DrawMeshInstanced 显式合批提交，彻底消除独立 Draw Call。
        ///
        /// false 时回到旧路径（每个字一张 RT），用于快速回滚。
        /// </summary>
        public static bool UseSharedTextAtlas = true;

        internal static readonly int FlagAtlasSTId = Shader.PropertyToID("_FlagAtlasST");
        internal static readonly int TextAtlasSTId = Shader.PropertyToID("_TextAtlasST");
        internal static readonly int TextTexId = Shader.PropertyToID("_TextTex");
        internal static readonly int ColorId = Shader.PropertyToID("_Color");
        internal static readonly int TextFactorId = Shader.PropertyToID("_TextFactor");
        internal static readonly int FogClipDisabledId = Shader.PropertyToID("_FogClipDisabled");
        internal static readonly int WindPhaseId = Shader.PropertyToID("_WindPhase");

        /// <summary>模板材质 → 共享运行时 Instancing 材质（每个模板仅克隆一次）。</summary>
        static readonly Dictionary<Material, Material> sharedInstancedMaterials = new Dictionary<Material, Material>();

        /// <summary>已提示过"势力名 / 旗号缺失"的势力 Id，避免地图上每面旗各刷一条日志。</summary>
        static readonly HashSet<int> warnedForceIds = new HashSet<int>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStaticCache()
        {
            foreach (Material mat in sharedInstancedMaterials.Values)
            {
                if (mat != null)
                {
                    if (Application.isPlaying)
                        Destroy(mat);
                    else
                        DestroyImmediate(mat);
                }
            }
            sharedInstancedMaterials.Clear();
            warnedForceIds.Clear();
        }

        static Material GetOrCreateSharedMaterial(Material templateMat, Texture sharedAtlas)
        {
            if (templateMat == null)
                return null;

            Material sharedMat;
            if (!sharedInstancedMaterials.TryGetValue(templateMat, out sharedMat) || sharedMat == null)
            {
                sharedMat = new Material(templateMat)
                {
                    name = templateMat.name + "_Instanced",
                    hideFlags = HideFlags.DontSave,
                    enableInstancing = true
                };
                sharedInstancedMaterials[templateMat] = sharedMat;
            }
            else if (!sharedMat.enableInstancing)
            {
                sharedMat.enableInstancing = true;
            }

            if (sharedAtlas != null && sharedMat.GetTexture(TextTexId) != sharedAtlas)
                sharedMat.SetTexture(TextTexId, sharedAtlas);

            return sharedMat;
        }

        // ---- 显式 GPU Instancing 缓存数据（供 FlagBatchRenderer 读取）----
        internal int BatchIndex = -1;
        internal bool IsBatched { get; private set; }
        internal Mesh InstanceMesh { get; private set; }
        internal Material InstanceMaterial { get; private set; }
        internal Transform InstanceMeshTransform { get; private set; }
        internal GameObject InstanceMeshGameObject { get; private set; }

        internal Vector4 InstanceFlagAtlasST = new Vector4(1f, 1f, 0f, 0f);
        internal Vector4 InstanceTextAtlasST = new Vector4(1f, 1f, 0f, 0f);
        internal Color InstanceColor = Color.white;
        internal float InstanceTextFactor;
        internal float InstanceFogClipDisabled;
        internal float InstanceWindPhase;

        internal bool CanBatchRender =>
            IsBatched &&
            InstanceMesh != null &&
            InstanceMaterial != null &&
            InstanceMeshTransform != null &&
            InstanceMeshGameObject != null;

        /// <summary>上一次 UpdateForce 写入时的部队ID / 势力ID。</summary>
        int lastTroopId = -1;
        int lastForceId = -1;

        /// <summary>上一次实际写入状态守卫，值未变时不重复刷新。</summary>
        bool hasApplied;
        int lastAppliedFlagId = -1;
        Color lastAppliedColor;
        string lastAppliedTextKey;
        bool lastAppliedHadAtlas;

        /// <summary>是否已通过 SetFogClipDisabled 显式写入过迷雾裁切开关。</summary>
        bool fogClipExplicitlySet;

        /// <summary>缓存的渲染器与网格过滤器。</summary>
        Renderer cachedRenderer;
        MeshFilter cachedMeshFilter;

        /// <summary>本旗帜对应的原始模板材质（避免二次克隆已生成的共享材质）。</summary>
        Material templateMaterial;

        /// <summary>非合批/编辑态回退路径的可复用属性块，避免 GC 分配。</summary>
        MaterialPropertyBlock propBlock;

        /// <summary>确定性相位偏移，使相邻旗帜风动不同步。</summary>
        float windPhaseOffset;
        bool windPhaseInitialized;

        Renderer GetRenderer()
        {
            if (cachedRenderer == null)
                cachedRenderer = GetComponentInChildren<Renderer>(true);
            return cachedRenderer;
        }

        MeshFilter GetMeshFilter()
        {
            if (cachedMeshFilter == null)
            {
                Renderer r = GetRenderer();
                if (r != null)
                    cachedMeshFilter = r.GetComponent<MeshFilter>();
                if (cachedMeshFilter == null)
                    cachedMeshFilter = GetComponentInChildren<MeshFilter>(true);
            }
            return cachedMeshFilter;
        }

        MaterialPropertyBlock GetPropertyBlock()
        {
            if (propBlock == null)
                propBlock = new MaterialPropertyBlock();
            return propBlock;
        }

        float GetWindPhase()
        {
            if (!windPhaseInitialized)
            {
                windPhaseInitialized = true;
                int hash = GetInstanceID();
                windPhaseOffset = (hash & 1023) * (Mathf.PI * 2f / 1024f);
            }
            return windPhaseOffset;
        }

        /// <summary>
        /// 准备显式合批所需的 Mesh / Material / Transform 与默认实例属性。
        /// 即使尚未调用过 Init，也能以默认旗号/白色安全渲染。
        /// </summary>
        internal bool TryPrepareBatchData()
        {
            Renderer r = GetRenderer();
            MeshFilter mf = GetMeshFilter();
            if (r == null || mf == null || mf.sharedMesh == null)
                return false;

            if (templateMaterial == null)
                templateMaterial = r.sharedMaterial;

            Texture sharedAtlas = UseSharedTextAtlas ? FlagTextAtlas.Atlas : null;
            Material sharedMat = GetOrCreateSharedMaterial(templateMaterial, sharedAtlas);
            if (sharedMat == null)
                return false;

            if (r.sharedMaterial != sharedMat)
                r.sharedMaterial = sharedMat;

            InstanceMesh = mf.sharedMesh;
            InstanceMaterial = sharedMat;
            InstanceMeshTransform = mf.transform;
            InstanceMeshGameObject = mf.gameObject;

            if (!hasApplied)
            {
                InstanceFlagAtlasST = ComputeFlagBaseMapST(flagId);
                InstanceTextAtlasST = new Vector4(1f, 1f, 0f, 0f);
                InstanceColor = Color.white;
                InstanceTextFactor = 0f;
                InstanceWindPhase = GetWindPhase();
            }

            if (!fogClipExplicitlySet)
            {
                MaterialPropertyBlock mpb = GetPropertyBlock();
                r.GetPropertyBlock(mpb);
                InstanceFogClipDisabled = mpb.GetFloat(FogClipDisabledId);
            }

            return true;
        }

        internal void SetBatchedMode(bool batched)
        {
            IsBatched = batched;
            Renderer r = GetRenderer();
            if (r != null)
                r.enabled = !batched;
        }

        // 分步开局先取得城模，PrepareInitialModel 再绑定旗帜。期间不显示未染色的旗面。
        bool pendingCityBatch;

        internal bool TryDeferCityBatch(City city)
        {
            if (city == null || city.model != "Assets/Model/Prefab/p_city_1.prefab" ||
                hasApplied || IsBatched || pendingCityBatch || !UseSharedTextAtlas || !FlagBatchRenderer.Enabled)
                return false;
            // 模组可能在城下另挂旗帜。只延后 RefreshFlags 会实际初始化的那组。
            var model = GetComponentInParent<Model.CityModel>();
            if (!model || model.GetType() != typeof(Model.CityModel) || model.flags == null) return false;
            for (int i = 0; i < model.flags.Length; ++i)
            {
                if (model.flags[i] != this) continue;
                var renderer = GetRenderer();
                if (!renderer || !renderer.enabled) return false;
                renderer.enabled = false;
                pendingCityBatch = true;
                return true;
            }
            return false;
        }

        internal void FinishCityBatch(bool forceInEditMode = false)
        {
            if (!pendingCityBatch) return;
            pendingCityBatch = false;
            // 加载中若关闭合批或图集，仍能用独立渲染器。
            Renderer renderer = GetRenderer();
            if (renderer) renderer.enabled = true;
            if (isActiveAndEnabled) FlagBatchRenderer.Register(this, forceInEditMode);
        }

        void OnEnable()
        {
            if (Application.isPlaying && FlagBatchRenderer.Enabled && UseSharedTextAtlas)
            {
                FlagBatchRenderer.Register(this);
            }
        }

        void OnDisable()
        {
            // 父节点归还模型池时触发停用，不能把待绑定状态带给下一座城。
            pendingCityBatch = false;
            FlagBatchRenderer.Unregister(this);
        }

        void OnDestroy()
        {
            pendingCityBatch = false;
            FlagBatchRenderer.Unregister(this);
        }

        /// <summary>
        /// 设置是否跳过战争迷雾的逐像素裁切（供 TroopRender.SetFogClipDisabled 直接写入）。
        /// </summary>
        public void SetFogClipDisabled(bool disabled)
        {
            fogClipExplicitlySet = true;
            InstanceFogClipDisabled = disabled ? 1f : 0f;

            if (!IsBatched)
            {
                Renderer r = GetRenderer();
                if (r != null)
                {
                    MaterialPropertyBlock mpb = GetPropertyBlock();
                    r.GetPropertyBlock(mpb);
                    mpb.SetFloat(FogClipDisabledId, InstanceFogClipDisabled);
                    r.SetPropertyBlock(mpb);
                }
            }
        }

        /// <summary>
        /// 计算旗号图集的 _FlagAtlasST（scale.xy, offset.zw），带半纹素内缩防止相邻旗号采样渗色。
        /// </summary>
        Vector4 ComputeFlagBaseMapST(int finalFlagId)
        {
            int cols = Mathf.Max(1, xCount);
            float texW = Mathf.Max(1f, flagTexWidth);
            float texH = Mathf.Max(1f, flagTexHeight);

            int x = finalFlagId % cols;
            int y = finalFlagId / cols;

            float u0 = (x * flagW + 0.5f) / texW;
            float uSize = Mathf.Max(0f, flagW - 1f) / texW;
            float vBottom = Mathf.Repeat(-y * (flagH / texH), 1f);
            float v0 = vBottom + 0.5f / texH;
            float vSize = Mathf.Max(0f, flagH - 1f) / texH;

            return new Vector4(uSize, vSize, u0, v0);
        }

        /// <summary>
        /// 刷新旗帜的所属势力(部队换旗时纠正颜色)。
        /// </summary>
        /// <param name="troop">所属部队</param>
        public void UpdateForce(Troop troop)
        {
            if (troop == null) return;
            Force force = troop.BelongForce;
            if (force == null) return;
            // 同一支部队换主将时，旗面首字可能改变。比较字符，避免每次刷新都截取字符串。
            string name = troop.Name;
            char? initial = needText && !string.IsNullOrEmpty(name) ? name[0] : (char?)null;
            if (lastTroopId == troop.Id && lastForceId == force.Id && lastAppliedTextKey?[0] == initial) return;

            lastTroopId = troop.Id;
            lastForceId = force.Id;
            Init(troop);
        }

        /// <summary>
        /// 三个 Init 重载的统一实现：更新旗面文字 + 旗帜图集偏移 + 势力色。
        /// 合批态直接写入实例字段供 FlagBatchRenderer 每帧提交 DrawMeshInstanced；
        /// 非合批态/编辑态写入复用的 MaterialPropertyBlock。
        /// </summary>
        /// <param name="force">旗帜颜色/图集来源势力（可为 null）</param>
        /// <param name="textName">旗面文字来源名称（null 表示不写字）</param>
        void ApplyFlag(Force force, string textName)
        {
            // 首次注册会写入默认值，必须在设置势力颜色和文字之前完成。
            if (pendingCityBatch) FinishCityBatch();
            Renderer renderer = GetRenderer();
            if (renderer == null)
                return;

            int flagOffsetIndex = 0;
            Color flagColor = Color.white;
            if (force != null && force.mFlag != null)
            {
                flagOffsetIndex = force.mFlag.Id % 6;
                flagColor = force.mFlag.color;
            }

            if (force != null && warnedForceIds.Add(force.Id))
            {
                if (string.IsNullOrEmpty(force.Name))
                    Sango.Log.Warning($"*[旗帜]势力{force.Id} 没有名称(Force.Name 为空)，旗面文字已退化为无字");
                if (force.mFlag == null)
                    Sango.Log.Warning($"*[旗帜]势力{force.Id} 没有旗号(mFlag 为空)，旗帜颜色已退化为白色");
            }

            int finalFlagId = flagId + flagOffsetIndex;
            bool hasText = needText && !string.IsNullOrEmpty(textName);
            string textKey = hasText ? textName.Substring(0, 1) : null;

            Texture sharedAtlas = UseSharedTextAtlas ? FlagTextAtlas.Atlas : null;
            bool hasAtlas = sharedAtlas != null;

            if (hasApplied &&
                lastAppliedFlagId == finalFlagId &&
                lastAppliedColor == flagColor &&
                lastAppliedTextKey == textKey &&
                lastAppliedHadAtlas == hasAtlas)
            {
                if (Application.isPlaying && isActiveAndEnabled && FlagBatchRenderer.Enabled && UseSharedTextAtlas && !IsBatched)
                    FlagBatchRenderer.Register(this);
                return;
            }

            if (templateMaterial == null)
                templateMaterial = renderer.sharedMaterial;

            if (!fogClipExplicitlySet)
            {
                MaterialPropertyBlock existingMpb = GetPropertyBlock();
                renderer.GetPropertyBlock(existingMpb);
                InstanceFogClipDisabled = existingMpb.GetFloat(FogClipDisabledId);
            }

            Vector4 flagAtlasST = ComputeFlagBaseMapST(finalFlagId);
            Vector4 textAtlasST = new Vector4(1f, 1f, 0f, 0f);
            float textFactor = 0f;
            float windPhase = GetWindPhase();

            Material sharedMat = GetOrCreateSharedMaterial(templateMaterial, UseSharedTextAtlas ? sharedAtlas : null);
            if (sharedMat != null && renderer.sharedMaterial != sharedMat)
                renderer.sharedMaterial = sharedMat;

            InstanceMaterial = sharedMat;
            InstanceFlagAtlasST = flagAtlasST;
            InstanceColor = flagColor;
            InstanceWindPhase = windPhase;

            if (UseSharedTextAtlas && sharedAtlas != null)
            {
                if (hasText)
                {
                    Vector4 rect = FlagTextAtlas.GetRect(textKey);
                    float halfTexel = 0.5f / (FlagTextAtlas.Columns * FlagTextAtlas.CellSize);
                    textAtlasST = new Vector4(
                        Mathf.Max(0f, rect.z - 2f * halfTexel),
                        Mathf.Max(0f, rect.w - 2f * halfTexel),
                        rect.x + halfTexel,
                        rect.y + halfTexel);
                    textFactor = 1f;
                }
                else
                {
                    textFactor = 0f;
                }

                InstanceTextAtlasST = textAtlasST;
                InstanceTextFactor = textFactor;

                if (Application.isPlaying && isActiveAndEnabled && FlagBatchRenderer.Enabled && !IsBatched)
                    FlagBatchRenderer.Register(this);

                if (IsBatched)
                {
                    if (renderer.enabled)
                        renderer.enabled = false;
                }
                else
                {
                    MaterialPropertyBlock mpb = GetPropertyBlock();
                    renderer.GetPropertyBlock(mpb);
                    mpb.SetVector(FlagAtlasSTId, flagAtlasST);
                    mpb.SetVector(TextAtlasSTId, textAtlasST);
                    mpb.SetColor(ColorId, flagColor);
                    mpb.SetFloat(TextFactorId, textFactor);
                    mpb.SetFloat(WindPhaseId, windPhase);
                    renderer.SetPropertyBlock(mpb);
                    if (!renderer.enabled)
                        renderer.enabled = true;
                }
            }
            else
            {
                // 回退路径：无共享图集时退出显式合批，走 MPB 设置单字 RT（不克隆材质）
                if (IsBatched)
                    FlagBatchRenderer.Unregister(this);

                MaterialPropertyBlock mpb = GetPropertyBlock();
                renderer.GetPropertyBlock(mpb);
                mpb.SetVector(FlagAtlasSTId, flagAtlasST);
                mpb.SetColor(ColorId, flagColor);
                mpb.SetFloat(WindPhaseId, windPhase);

                if (hasText && TextFactory.Instance != null)
                {
                    mpb.SetTexture(TextTexId, TextFactory.Instance.GetTexture(textKey, 40));
                    textAtlasST = new Vector4(1f, 1f, 0f, 0f);
                    textFactor = 1f;
                }
                else
                {
                    textFactor = 0f;
                }

                mpb.SetVector(TextAtlasSTId, textAtlasST);
                mpb.SetFloat(TextFactorId, textFactor);
                renderer.SetPropertyBlock(mpb);

                InstanceTextAtlasST = textAtlasST;
                InstanceTextFactor = textFactor;
            }

            hasApplied = true;
            lastAppliedFlagId = finalFlagId;
            lastAppliedColor = flagColor;
            lastAppliedTextKey = textKey;
            lastAppliedHadAtlas = hasAtlas;
        }

        /// <summary>
        /// 按势力刷新旗帜（旗面写字用势力名）。
        /// </summary>
        /// <param name="force">势力（可为 null）</param>
        public void Init(Force force)
        {
            ApplyFlag(force, force != null ? force.Name : null);
        }

        /// <summary>
        /// 按部队刷新旗帜（旗面写字用部队名，颜色/图集取所属势力）。
        /// </summary>
        /// <param name="troop">部队（可为 null）</param>
        public void Init(Troop troop)
        {
            ApplyFlag(troop != null ? troop.BelongForce : null, troop != null ? troop.Name : null);
        }

        /// <summary>
        /// 按建筑刷新旗帜（只上色，不写字）。
        /// </summary>
        /// <param name="building">建筑（可为 null）</param>
        public void Init(Building building)
        {
            ApplyFlag(building != null ? building.BelongForce : null, null);
        }

        [ContextMenu("test")]
        public void Test()
        {
            Renderer renderer = GetRenderer();
            if (renderer == null) return;

            InstanceFlagAtlasST = ComputeFlagBaseMapST(flagId);
            if (!IsBatched)
            {
                MaterialPropertyBlock mpb = GetPropertyBlock();
                renderer.GetPropertyBlock(mpb);
                mpb.SetVector(FlagAtlasSTId, InstanceFlagAtlasST);
                renderer.SetPropertyBlock(mpb);
            }
        }
    }
}
