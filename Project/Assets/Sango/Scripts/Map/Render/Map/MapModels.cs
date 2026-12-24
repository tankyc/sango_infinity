
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Sango;
using UnityEngine.Rendering;
using Sango.Core;
using Sango.Loader;
using Sango.Tools;

namespace Sango.Render
{
    // 光照
    public class MapModels : MapProperty
    {
        public List<IMapManageObject> dynamicObjects = new List<IMapManageObject>();
        public List<IMapManageObject> staticObjects = new List<IMapManageObject>();
        //public Dictionary<int, IMapManageObject> staticObjectMap = new Dictionary<int, IMapManageObject>();
        public Sango.Tools.QuadTree2D<IMapManageObject> staticObjectsQuadTree;
        private Tools.Rect curViewRect = new Tools.Rect();
        bool editorViewValid;
        internal int EditorCullPasses { get; private set; }
        internal void InvalidateEditorView() => editorViewValid = false;

        /// <summary>
        /// 内政地的 objType。与 ModelBrush.objectTypeTitle 的下标一致：
        /// { 所有, 城, 关, 港, 内, 军, 植, 其他 }，4 = 内。
        /// </summary>
        public const int ObjTypeInterior = 4;

        internal readonly PoisonSpringBubbles poisonSprings = new PoisonSpringBubbles();
        internal MapEffects effects;
        internal MapEffectDocument effectEdits;

        /// <summary>
        /// 植被的 objType。与 ModelBrush.objectTypeTitle 的下标一致：
        /// { 所有, 城, 关, 港, 内, 军, 植, 其他 }，6 = 植。
        /// </summary>
        public const int ObjTypePlant = 6;

        /// <summary>植被微风摆动配置（按植被模型种类差异化幅度/速度/高度基准）。</summary>
        public struct PlantWindConfig
        {
            public float amplitude;
            public float speed;
            public float height;

            public PlantWindConfig(float amplitude, float speed, float height)
            {
                this.amplitude = amplitude;
                this.speed = speed;
                this.height = height;
            }
        }

        /// <summary>全局植被摆动幅度倍率（可在运行时动态调整）。</summary>
        public static float GlobalPlantWindScale = 1.0f;

        static readonly int TreeWindAmpId = Shader.PropertyToID("_TreeWindAmp");
        static readonly int TreeWindSpeedId = Shader.PropertyToID("_TreeWindSpeed");
        static readonly int TreeWindHeightId = Shader.PropertyToID("_TreeWindHeight");

        /// <summary>
        /// 原有画笔的默认植被风动参数（对应 modelId 5..14）：
        /// 矮植幅度小且频率略快，松树稳重幅度适中，扇叶/芭叶幅度相对柔和明显。
        /// </summary>
        public static readonly PlantWindConfig[] DefaultPlantWindConfigs = new PlantWindConfig[]
        {
            new PlantWindConfig(0.18f, 1.85f, 4.2f),   // 5: 矮植1 (maxY 4.11)
            new PlantWindConfig(0.20f, 1.95f, 4.2f),   // 6: 矮植2 (maxY 4.11)
            new PlantWindConfig(0.28f, 1.20f, 12.0f),  // 7: 松树1 (maxY 12.11)
            new PlantWindConfig(0.30f, 1.25f, 12.0f),  // 8: 松树2 (maxY 12.11)
            new PlantWindConfig(0.48f, 1.55f, 10.0f),  // 9: 扇叶1 (maxY 9.94)
            new PlantWindConfig(0.42f, 1.70f, 6.2f),   // 10: 扇枝丛 (maxY 6.11)
            new PlantWindConfig(0.55f, 1.45f, 8.5f),   // 11: 芭叶1 (maxY 8.40)
            new PlantWindConfig(0.58f, 1.40f, 12.6f),  // 12: 芭叶2 (maxY 12.62)
            new PlantWindConfig(0.25f, 1.65f, 11.0f),  // 13: 矮植3 (maxY 11.02)
            new PlantWindConfig(0.22f, 1.10f, 6.0f),   // 14: 高松 (maxY 5.93)
        };

        public static bool TryGetDefaultPlantWind(int modelId, out PlantWindConfig config)
        {
            switch (modelId)
            {
                case 95: config = new PlantWindConfig(.42f, 1.74f, 10f); return true;
                case 96: config = new PlantWindConfig(.57f, 1.48f, 9f); return true;
                case 97: config = new PlantWindConfig(.31f, 1.30f, 10f); return true;
            }
            int idx = modelId - 5;
            if (idx >= 0 && idx < DefaultPlantWindConfigs.Length)
            {
                config = DefaultPlantWindConfigs[idx];
                return true;
            }
            config = default;
            return false;
        }

        public static void ApplyPlantWindToPropertyBlock(MaterialPropertyBlock mpb, PlantWindConfig config)
        {
            if (mpb == null)
                return;
            mpb.SetFloat(TreeWindAmpId, config.amplitude * Mathf.Max(0f, GlobalPlantWindScale));
            mpb.SetFloat(TreeWindSpeedId, config.speed);
            mpb.SetFloat(TreeWindHeightId, Mathf.Max(0.5f, config.height));
        }

        /// <summary>运行时动态修改指定植被模型的摆动参数（不影响材质与合批）。</summary>
        public void SetPlantWind(int modelId, float amplitude, float speed, float height)
        {
            if (modelInstanceDatas == null)
                return;
            int idx = ModelSlot(modelId);
            if (idx < 0 || idx >= modelInstanceDatas.Length || modelInstanceDatas[idx] == null)
                return;
            ApplyPlantWindToPropertyBlock(modelInstanceDatas[idx]._mpb, new PlantWindConfig(amplitude, speed, height));
        }

        /// <summary>当 GlobalPlantWindScale 变更后刷新全部植被批次的风动幅度。</summary>
        public void RefreshAllPlantWind()
        {
            if (modelInstanceDatas == null)
                return;
            for (int i = 0; i < modelInstanceDatas.Length; i++)
            {
                ModelInstanceData data = modelInstanceDatas[i];
                if (data == null)
                    continue;
                if (!data.hasBuilding && TryGetDefaultPlantWind(data.modelId, out PlantWindConfig windCfg))
                    ApplyPlantWindToPropertyBlock(data._mpb, windCfg);
            }
        }

        /// <summary>
        /// 植被实例的纯数据表示。
        ///
        /// 为什么不建 GameObject：
        ///   植被是纯静态装饰物——不可选中、无碰撞、不参与寻路与任何逻辑，它的全部作用就是"被画出来"。
        ///   而一个 GameObject 实例（GameObject + Transform + MonoBehaviour + 托管对象）在 64 位下要几百字节，
        ///   世界地图铺满植被后是十几万棵，仅此一项就要上百 MB，还会产生十几万个托管对象拖慢 GC。
        ///   这里只保留实例化渲染真正需要的几个量，单实例 24 字节，直接喂给
        ///   Graphics.DrawMeshInstanced（见 ModelInstanceData.DrawMesh），
        ///   渲染路径与原来完全一致，视觉上没有任何差别。
        ///
        /// 编辑态（MapEditor.IsEditOn）例外：笔刷要能选中/拖动/删除植被，也必须靠 GameObject 才能被存回地图，
        /// 所以编辑态下植被仍然走原来的 GameObject 路径，见 CreateModel。
        /// </summary>
        public struct PlantInstance
        {
            /// <summary>世界 X 坐标（对应格坐标的 y 方向，与 MapObject.worldBounds 的 Rect.y 同一轴）</summary>
            public float posX;
            /// <summary>世界 Y 坐标（地形高度）</summary>
            public float posY;
            /// <summary>世界 Z 坐标（对应格坐标的 x 方向，与 MapObject.worldBounds 的 Rect.x 同一轴）</summary>
            public float posZ;
            /// <summary>绕 Y 轴的朝向（角度制）</summary>
            public float rotY;
            /// <summary>等比缩放</summary>
            public float scale;
            /// <summary>地图文件中的原始模型 ID。</summary>
            public int modelId;
        }

        /// <summary>植被实例总数（纯数据实例，不含编辑态下的 GameObject 植被）</summary>
        public int plantCount { get; private set; }

        /// <summary>植被实例数据，按加载顺序紧凑排列</summary>
        private PlantInstance[] plantDatas;

        // ---------------- 植被视野剔除用的规则网格分桶 ----------------
        // 十几万棵植被若像 GameObject 那样逐个进 QuadTree，光树节点本身的内存就够呛，
        // 而且每个实例还得包一个 IMapManageObject。这里改用「规则网格 + 计数排序」，
        // 把实例下标压进连续数组，每帧只遍历视野覆盖到的桶：
        // 代价与视野内实例数成正比，与全图总量无关。
        /// <summary>分桶前缀和，长度 = 桶数 + 1；[b] 是桶 b 的起始下标，[b+1] 是结束下标</summary>
        private int[] plantBucketStart;
        /// <summary>按桶排好序的实例下标</summary>
        private int[] plantBucketItems;
        /// <summary>分桶边长（世界单位）</summary>
        private float plantBucketSize;
        /// <summary>分桶网格原点（世界 Z，对应 Rect.x）</summary>
        private float plantBucketOriginZ;
        /// <summary>分桶网格原点（世界 X，对应 Rect.y）</summary>
        private float plantBucketOriginX;
        /// <summary>分桶列数（世界 Z 方向）</summary>
        private int plantBucketCols;
        /// <summary>分桶行数（世界 X 方向）</summary>
        private int plantBucketRows;
        /// <summary>分桶索引是否需要在下次绘制前重建</summary>
        private bool plantBucketsDirty;
        private readonly Plane[] plantPlanes = new Plane[6];
        private readonly Vector4[] plantClip = new Vector4[6];
        private bool plantViewValid;
        private Vector4 plantViewRect;
        private Matrix4x4 plantProjection;

        /// <summary>
        /// 单轴向分桶数量。分得越细单帧遍历的无效实例越少，但前缀和数组本身也占内存；
        /// 128×128 = 16384 个桶时前缀和只占 64KB，而世界地图十几万棵植被平均每桶不到 10 棵。
        /// </summary>
        private const int PlantBucketCountPerAxis = 128;

        /// <summary>
        /// 植被逐个精测时的外扩余量。与 GameObject 路径下 obj.bounds = Rect(0, 0, 32, 32)
        /// 的半边长（16）对齐并取整，避免相机移动时桶边缘的植被在可见边界上闪烁。
        /// </summary>
        private const float PlantCullMargin = 32f;

        /// <summary>植被数据数组的初始容量，之后按 2 倍扩容</summary>
        private const int PlantInitialCapacity = 1024;

        public class ModelInstanceData
        {
            public int modelId;
            /// <summary>
            /// 本帧要绘制的实例矩阵缓冲。容量只与「同时可见的实例数」相关，与全图实例总数无关。
            /// 布局：[0, gameObjectCount) 是视野内的 GameObject 实例（城/关/港/建筑），
            /// 其后是视野内的植被实例（见 AppendPlant）。
            /// </summary>
            public Matrix4x4[] _matrixes = new Matrix4x4[1];
            public Mesh mesh;
            public Material material;

            /// <summary>
            /// 本模型实例提交到的 Layer。
            /// 0 = Default（植被等），建筑类由 <see cref="MapModels.buildingInstanceLayer"/> 决定，
            /// 远距离切到 BuildingNoOutLine 即可让 URP 的描边 Feature 整批跳过。
            /// </summary>
            public int layer;

            /// <summary>本模型下是否挂了建筑类实例（objType != 植被）</summary>
            public bool hasBuilding;
            public ShadowCastingMode shadowCastingMode = ShadowCastingMode.On;
            public bool receiveShadows = true;
            public Matrix4x4 localMatrix = Matrix4x4.identity;
            public bool hasLocalMatrix;
            public Material[] seasonMaterials = new Material[4];
            public int showCount;
            public MaterialPropertyBlock _mpb = new MaterialPropertyBlock();
            public List<IMapManageObject> drawObject = new List<IMapManageObject>();
            public UnityEngine.Object @object;

            /// <summary>
            /// 挂在本模型上的植被实例总数（纯数据实例，见 MapModels.PlantInstance）。
            /// 大于 0 时由 DrawPlants 负责重建或复用可见矩阵。
            /// </summary>
            public int plantTotal;

            bool needUpdateMatrixes = false;
            internal bool CanReusePlants => drawObject.Count == 0 && !needUpdateMatrixes;

            public void Add(IMapManageObject mapObject)
            {
                if (drawObject.Contains(mapObject))
                    return;
                drawObject.Add(mapObject);
                needUpdateMatrixes = true;
            }

            public void Remove(IMapManageObject mapObject)
            {
                if (drawObject.Remove(mapObject))
                    needUpdateMatrixes = true;
            }

            public void MarkDirty()
            {
                needUpdateMatrixes = true;
            }

            /// <summary>
            /// 确保矩阵缓冲至少能装下 need 个实例。
            /// 2 倍扩容：容量只与「同时可见的实例数」相关，不会因为全图有十几万棵植被就撑爆内存。
            /// 注意 Matrix4x4 是结构体，数组新建时元素已经是零矩阵，不需要再逐个 new 一遍。
            /// </summary>
            private void EnsureMatrixCapacity(int need)
            {
                if (need <= _matrixes.Length)
                    return;

                int destLen = _matrixes.Length > 0 ? _matrixes.Length : 1;
                while (destLen < need)
                    destLen *= 2;

                Matrix4x4[] grown = new Matrix4x4[destLen];
                System.Array.Copy(_matrixes, grown, showCount);
                _matrixes = grown;
            }

            /// <summary>
            /// 把视野内的 GameObject 实例写进矩阵缓冲。植被实例由 MapModels.DrawPlants 随后追加。
            /// </summary>
            /// <param name="force">是否强制重建（忽略脏标记）</param>
            public void UpdateMatrixes(bool force)
            {
                if (!force && !needUpdateMatrixes)
                    return;

                int total = drawObject.Count;
                EnsureMatrixCapacity(total);

                showCount = 0;
                for (int i = 0; i < total; i++)
                {
                    IMapManageObject mapManageObject = drawObject[i];
                    // 只提交视野内的实例。全量提交时 draw call 会随「全图实例数」线性膨胀：
                    // 世界地图 1:1 铺植被后单模型上万棵，会直接把帧率拖垮。
                    // visible 由 MapModels.Update(rect) 每帧按视野矩形刷新，且在同一次
                    // Update 内先于 DrawMesh 执行，所以这里读到的一定是本帧的结果。
                    if (!mapManageObject.visible)
                        continue;

                    GameObject go = mapManageObject.GetGameObject();
                    if (go != null && !go.activeInHierarchy)
                        continue;

                    Transform node = mapManageObject.transform;
                    Matrix4x4 mx = _matrixes[showCount];
                    mx.SetTRS(
                        node.position,
                        node.rotation,
                        node.lossyScale
                        );
                    if (hasLocalMatrix)
                        mx = mx * localMatrix;
                    _matrixes[showCount] = mx;
                    showCount++;
                }

                needUpdateMatrixes = false;
            }

            public void UpdateSeason(int season)
            {
                Material mat = seasonMaterials[season];
                if (mat != null)
                    material = mat;
            }

            /// <summary>Graphics.DrawMeshInstanced 单批上限，超出 Unity 会报错且整批不绘制。</summary>
            public const int MaxInstancesPerDraw = 1023;

            /// <summary>
            /// 超过单批上限时的中转缓冲。懒分配：只有真的需要分批（同时可见实例 &gt; 1023）时才申请，
            /// 否则 14 个模型光这一个缓冲就要白占 14 × 1023 × 64B ≈ 896KB 常驻内存。
            /// </summary>
            private Matrix4x4[] drawBatchBuffer;

            /// <summary>
            /// 本模型是否每帧都得重建可见矩阵。
            /// 植被可见集变化时必须重建，镜头静止时由 DrawPlants 直接复用；
            /// GameObject 实例则只有超过一批上限时才需要，数量少的（城池、标注）沿用脏标记即可。
            /// </summary>
            private bool NeedRefreshEveryFrame
            {
                get { return plantTotal > 0 || drawObject.Count > MaxInstancesPerDraw; }
            }

            /// <summary>
            /// 本帧绘制准备：先把视野内的 GameObject 实例写进矩阵缓冲。
            /// 纯静态植被由 DrawPlants 在可见集合发生变化时才调用。
            /// </summary>
            public void PrepareDraw()
            {
                UpdateMatrixes(NeedRefreshEveryFrame);
            }

            /// <summary>
            /// 追加一个植被实例的变换矩阵（由 MapModels.DrawPlants 调用）。
            /// 植被只绕 Y 轴旋转且等比缩放。只为可见的植被生成矩阵，视野未变时直接复用。
            /// </summary>
            /// <param name="plant">植被实例数据</param>
            public void AppendPlant(PlantInstance plant)
            {
                EnsureMatrixCapacity(showCount + 1);

                float angle = plant.rotY * Mathf.Deg2Rad;
                float c = Mathf.Cos(angle) * plant.scale;
                float s = Mathf.Sin(angle) * plant.scale;
                _matrixes[showCount++] = new Matrix4x4
                {
                    m00 = c, m02 = s, m03 = plant.posX,
                    m11 = plant.scale, m13 = plant.posY,
                    m20 = -s, m22 = c, m23 = plant.posZ, m33 = 1
                };
            }

            /// <summary>
            /// 提交本帧的实例化绘制。调用前必须已经备好矩阵（见 PrepareDraw / AppendPlant）。
            /// </summary>
            public void DrawMesh()
            {
                if (mesh == null || showCount <= 0) return;

                if (SystemInfo.supportsInstancing)
                {
                    for (int start = 0; start < showCount; start += MaxInstancesPerDraw)
                    {
                        int n = Mathf.Min(MaxInstancesPerDraw, showCount - start);
                        Matrix4x4[] batch = _matrixes;
                        if (start > 0)
                        {
                            // DrawMeshInstanced 没有起始偏移参数，只能拷一段出去
                            if (drawBatchBuffer == null || drawBatchBuffer.Length < n)
                                drawBatchBuffer = new Matrix4x4[MaxInstancesPerDraw];
                            System.Array.Copy(_matrixes, start, drawBatchBuffer, 0, n);
                            batch = drawBatchBuffer;
                        }
                        Graphics.DrawMeshInstanced(mesh, 0, material, batch, n, _mpb, shadowCastingMode, receiveShadows, layer, null, LightProbeUsage.Off);
                    }
                }
                else
                {
                    for (int i = 0; i < showCount; i++)
                    {
                        Graphics.DrawMesh(mesh, _matrixes[i], material, layer, null, 0, _mpb, shadowCastingMode, receiveShadows);
                    }
                }
            }
        }

        public ModelInstanceData[] modelInstanceDatas;
        // 原地图的 1..14 保留直接索引。扩展植被只按配置数量追加，跳过中间的标注、建筑等 ID。
        internal const int BuiltinModelCount = 14;
        readonly Dictionary<int, int> extraPlantSlots = new Dictionary<int, int>();

        int ModelSlot(int id)
        {
            if (id <= BuiltinModelCount) return id > 0 ? id - 1 : -1;
            return extraPlantSlots.TryGetValue(id, out int slot) ? slot : -1;
        }

        /// <summary>按模型资源路径索引的实例化合批桶（用于 modelId=0 的预制体，如内政地 4622.prefab）。</summary>
        private readonly Dictionary<string, ModelInstanceData> assetInstanceDatas = new Dictionary<string, ModelInstanceData>(16);
        private readonly List<ModelInstanceData> assetInstanceList = new List<ModelInstanceData>(16);

        private static readonly HashSet<string> reportedBadModelAssets = new HashSet<string>();

        /// <summary>
        /// 已经报过"模型 Id 越界"的 modelId。
        /// Update 会随着视野变化反复触发 AddInstance，不去重会每帧刷一条日志。
        /// </summary>
        static readonly System.Collections.Generic.HashSet<int> reportedBadModelId
            = new System.Collections.Generic.HashSet<int>();

        ModelInstanceData GetOrCreateAssetInstanceData(string modelAsset)
        {
            if (string.IsNullOrEmpty(modelAsset))
                return null;

            ModelInstanceData data;
            if (assetInstanceDatas.TryGetValue(modelAsset, out data))
                return data;

            GameObject obj = ObjectLoader.LoadObject<GameObject>(modelAsset);
            if (obj == null)
            {
                if (reportedBadModelAssets.Add(modelAsset))
                    Sango.Log.Warning($"*[地图模型]资源 {modelAsset} 加载失败，无法启用实例化渲染");
                return null;
            }

            MeshFilter meshFilter = obj.GetComponentInChildren<MeshFilter>(true);
            MeshRenderer renderer = obj.GetComponentInChildren<MeshRenderer>(true);
            if (meshFilter == null || meshFilter.sharedMesh == null || renderer == null || renderer.sharedMaterial == null)
            {
                if (reportedBadModelAssets.Add(modelAsset))
                    Sango.Log.Warning($"*[地图模型]资源 {modelAsset} 缺少 MeshFilter/MeshRenderer/Material，无法启用实例化渲染");
                return null;
            }

            Material mat = renderer.sharedMaterial;
            if (!mat.enableInstancing)
                mat.enableInstancing = true;

            Matrix4x4 localMx = obj.transform.worldToLocalMatrix * meshFilter.transform.localToWorldMatrix;
            data = new ModelInstanceData
            {
                mesh = meshFilter.sharedMesh,
                material = mat,
                shadowCastingMode = renderer.shadowCastingMode,
                receiveShadows = renderer.receiveShadows,
                localMatrix = localMx,
                hasLocalMatrix = localMx != Matrix4x4.identity,
                layer = buildingInstanceLayer,
                hasBuilding = true,
                @object = obj
            };

            assetInstanceDatas[modelAsset] = data;
            assetInstanceList.Add(data);
            return data;
        }

        internal bool TryGetAssetInstanceData(string modelAsset, out ModelInstanceData data)
        {
            return assetInstanceDatas.TryGetValue(modelAsset, out data);
        }

        internal void RegisterAssetInstanceDataForTest(string modelAsset, ModelInstanceData data)
        {
            if (string.IsNullOrEmpty(modelAsset) || data == null)
                return;
            if (!assetInstanceDatas.ContainsKey(modelAsset))
                assetInstanceList.Add(data);
            assetInstanceDatas[modelAsset] = data;
        }

        ModelInstanceData GetInstanceDataForObject(IMapManageObject obj)
        {
            if (obj == null)
                return null;

            if (obj.modelId == 0 && !string.IsNullOrEmpty(obj.modelAsset))
            {
                ModelInstanceData assetData;
                assetInstanceDatas.TryGetValue(obj.modelAsset, out assetData);
                return assetData;
            }

            if (modelInstanceDatas == null)
                return null;
            int index = ModelSlot(obj.modelId);
            if (index < 0 || index >= modelInstanceDatas.Length)
                return null;
            return modelInstanceDatas[index];
        }

        public void MarkInstanceDirty(IMapManageObject obj)
        {
            ModelInstanceData data = GetInstanceDataForObject(obj);
            if (data != null)
                data.MarkDirty();
        }

        public void AddInstance(IMapManageObject obj)
        {
            if (obj == null) return;

            if (obj.modelId == 0 && !string.IsNullOrEmpty(obj.modelAsset))
            {
                ModelInstanceData assetData = GetOrCreateAssetInstanceData(obj.modelAsset);
                if (assetData == null)
                    return;

                assetData.Add(obj);
                if (obj.objType != ObjTypePlant)
                {
                    assetData.hasBuilding = true;
                    assetData.layer = buildingInstanceLayer;
                }
                return;
            }

            // 旧地图或模组可能残留未注册的模型 ID。
            if (modelInstanceDatas == null) return;
            int index = ModelSlot(obj.modelId);
            if (index < 0 || index >= modelInstanceDatas.Length)
            {
                // 报一次，方便顺着 objId / modelId 回查是哪张地图、哪条记录写错了
                if (reportedBadModelId.Add(obj.modelId))
                    Sango.Log.Warning($"*[地图模型]物件 objId={obj.objId} 的 modelId={obj.modelId} 未注册，已跳过实例化渲染");
                return;
            }
            ModelInstanceData data = modelInstanceDatas[index];
            data.Add(obj);

            // 建筑类（非植被）走 Building / BuildingNoOutLine 层：
            // URP 的 RenderObjects Feature 按 LayerMask 过滤描边，切层就能整批跳过描边 pass。
            // 植被保持 Default 层（它们由 Tree 层的另一个 Feature 处理）。
            if (obj.objType != ObjTypePlant)
            {
                data.hasBuilding = true;
                data.layer = buildingInstanceLayer;
            }
        }

        /// <summary>
        /// 建筑实例当前提交到的层（<see cref="MapLayers.Building"/> 或 <see cref="MapLayers.BuildingNoOutLine"/>）。
        /// 建筑/城池在运行时由 <see cref="Graphics.DrawMeshInstanced"/> 批量提交，
        /// 它们没有 per-object 的 Renderer，层只能在提交时通过参数指定。
        /// </summary>
        int buildingInstanceLayer = MapLayers.Building;

        /// <summary>
        /// 统一切换建筑实例的描边层档位（远距离 LOD 用）。
        /// 只影响建筑类模型，植被不受影响。
        ///
        /// 【两条渲染路径都要切，缺一条就漏】
        ///   ① 地图里批量提交的静态模型：没有 per-object Renderer，层只能写在
        ///      <see cref="ModelInstanceData.layer"/> 上，由 DrawMeshInstanced 提交时带上；
        ///   ② 城池 / 关 / 港 / 普通设施这类真实 GameObject 建筑：子树里的 MeshRenderer
        ///      在预制体里就是 Building 层，只能在 GameObject.layer 上切（见
        ///      <see cref="MapObject.SetNoOutLineLayer"/>）。
        ///   旧实现只做了 ①，所以相机拉远后地形和静态建筑都不描边了，GameObject 建筑
        ///   却还留在 Building 层，继续被 URP 的描边 Feature 画一遍。
        /// </summary>
        /// <param name="noOutline">true 切到 BuildingNoOutLine 层</param>
        public void SetNoOutLineLayer(bool noOutline)
        {
            int layer = noOutline ? MapLayers.BuildingNoOutLine : MapLayers.Building;
            if (buildingInstanceLayer == layer)
                return;

            buildingInstanceLayer = layer;

            // ① 批量提交的模型实例（modelId 表 + 按资源路径分组的实例）
            if (modelInstanceDatas != null)
            {
                for (int i = 0; i < modelInstanceDatas.Length; i++)
                {
                    ModelInstanceData data = modelInstanceDatas[i];
                    if (data == null || !data.hasBuilding)
                        continue;

                    data.layer = layer;
                }
            }

            for (int i = 0; i < assetInstanceList.Count; i++)
            {
                ModelInstanceData data = assetInstanceList[i];
                if (data == null || !data.hasBuilding)
                    continue;

                data.layer = layer;
            }

            // ② 真实 GameObject 建筑（城池 / 关 / 港 / 设施 / 内政地）
            for (int i = 0; i < staticObjects.Count; i++)
                ApplyNoOutLineLayer(staticObjects[i]);

            for (int i = 0; i < dynamicObjects.Count; i++)
                ApplyNoOutLineLayer(dynamicObjects[i]);
        }

        /// <summary>
        /// 把当前描边层档位套到单个物件上（只对 GameObject 路径的 <see cref="MapObject"/> 生效）。
        ///
        /// 相机已经拉远时新建的建筑（新建设施、升级换模、重载地图）走这里补一次：
        /// <see cref="SetNoOutLineLayer"/> 只在 LOD 翻转时被调用，不会为后出生的对象再触发一遍。
        /// </summary>
        /// <param name="obj">地图物件，null 或非 MapObject（地形块等）直接跳过</param>
        void ApplyNoOutLineLayer(IMapManageObject obj)
        {
            MapObject mapObject = obj as MapObject;
            if (mapObject == null)
                return;

            mapObject.SetNoOutLineLayer(buildingInstanceLayer == MapLayers.BuildingNoOutLine);
        }

        public void RemoveInstance(IMapManageObject obj)
        {
            if (obj == null) return;

            if (obj.modelId == 0 && !string.IsNullOrEmpty(obj.modelAsset))
            {
                ModelInstanceData assetData;
                if (assetInstanceDatas.TryGetValue(obj.modelAsset, out assetData))
                    assetData.Remove(obj);
                return;
            }

            // 同 AddInstance：退出到主菜单时会走
            // MapRender.Clear → MapModels.ClearAllModels → obj.visible = false
            // → MapObject.ClearModels → 本方法，模型 Id 非法的静态物件在这里越界崩溃。
            if (modelInstanceDatas == null) return;
            int index = ModelSlot(obj.modelId);
            if (index < 0 || index >= modelInstanceDatas.Length) return;
            modelInstanceDatas[index].Remove(obj);
        }

        public MapModels(MapRender map) : base(map)
        {

        }

        public override void Init()
        {
            base.Init();

            Tools.Rect bounds = new Tools.Rect(0, 0, map.mapData.world_width, map.mapData.world_height);

            // 初始化quadTree
            staticObjectsQuadTree = new Tools.QuadTree2D<IMapManageObject>(bounds, 8);

            // 植被数据清空。注意分桶网格不在这里构建：
            // Init() 跑在 mapData.OnLoad() 之前（见 MapRender.LoadMap），此时 quadSize 与世界尺寸
            // 还是上一张图甚至默认值，用它算出来的网格会盖不全本图植被。
            // 所以分桶推迟到全部植被读完之后，且范围取自实例的实际包围盒，见 BuildPlantBuckets。
            plantCount = 0;
            plantViewValid = false;
            plantDatas = null;
            plantBucketStart = null;
            plantBucketItems = null;
            plantBucketsDirty = false;

            assetInstanceDatas.Clear();
            assetInstanceList.Clear();

            var configs = GameData.Instance.ModelConfigs;
            var extra = configs.FindAll(x => x.Id > BuiltinModelCount && x.modelType == ObjTypePlant);
            extraPlantSlots.Clear();
            modelInstanceDatas = new ModelInstanceData[BuiltinModelCount + extra.Count];
            for (int i = 0; i < modelInstanceDatas.Length; i++)
            {
                ModelConfig config = i < BuiltinModelCount ? configs.Get(i + 1) : extra[i - BuiltinModelCount];
                if (i >= BuiltinModelCount) extraPlantSlots.Add(config.Id, i);
                bool isPlant = config != null && config.modelType == ObjTypePlant;

                ModelInstanceData instanceData = new ModelInstanceData();
                // 植被自身 shader（Sango/tree_urp）自带按叶片贴图 Alpha Clip 的 OUTLINEPASS，
                // 必须保持在 Default 层，避免被 URP Renderer 上无贴图的 outline.mat 覆盖成黑方块。
                // 建筑类则沿用当前远景降级层档位（Building / BuildingNoOutLine）。
                instanceData.hasBuilding = !isPlant;
                instanceData.layer = isPlant ? 0 : buildingInstanceLayer;
                instanceData.modelId = config != null ? config.Id : i + 1;
                if (isPlant && TryGetDefaultPlantWind(instanceData.modelId, out PlantWindConfig windCfg))
                    ApplyPlantWindToPropertyBlock(instanceData._mpb, windCfg);
                modelInstanceDatas[i] = instanceData;
                // 编辑器的可选物件由 MapObject 按可见性加载，不预载整套实例网格和四季材质。
                if (MapEditor.IsEditOn) continue;
                if (config == null || string.IsNullOrEmpty(config.model)) continue;

                GameObject obj = ObjectLoader.LoadObject<GameObject>(config.model);
                if (obj != null)
                {
                    MeshFilter meshFilter = obj.GetComponentInChildren<MeshFilter>(true);
                    MeshRenderer renderer = obj.GetComponentInChildren<MeshRenderer>(true);
                    if (meshFilter == null || !meshFilter.sharedMesh || renderer == null || !renderer.sharedMaterial)
                        continue;
                    instanceData.mesh = meshFilter.sharedMesh;
                    instanceData.material = renderer.sharedMaterial;

                    string name = instanceData.material.name;
                    string seasonNameFix = name.Remove(name.LastIndexOf("_") + 1);
                    for (int j = 0; j < 4; j++)
                    {
                        string matName = $"Assets/Model/Materials/{seasonNameFix}{MapRender.SeasonNames[j].ToLower()}.mat";
                        instanceData.seasonMaterials[j] = ObjectLoader.LoadObject<Material>(matName);
                    }
                    instanceData.@object = obj;
                }
            }
        }

        public override void Clear()
        {
            base.Clear();
            ClearAllModels();
        }

        /// <summary>
        /// 统一切换所有地图对象的描边材质（相机拉远降级时传 null 关描边）。
        ///
        /// 注意：这里遍历的是**全部**静态对象，包含视口外、从未 Init 过的 MapCell。
        /// 每个实现类必须自己兜住"尚未创建渲染资源"的状态（MapCell 已按此处理），
        /// 否则 LOD 翻转时会在整条链路上抛空引用。
        /// </summary>
        /// <param name="terrainOutlineMat">描边材质；null 表示关闭描边</param>
        public void SetOutLineShow(Material terrainOutlineMat)
        {
            foreach (IMapManageObject obj in staticObjects)
            {
                // 对象可能已被销毁 / 从地图移除但还留在列表里，跳过
                if (obj == null)
                    continue;

                obj.SetOutlineShow(terrainOutlineMat);
            }
            foreach (IMapManageObject obj in dynamicObjects)
            {
                if (obj == null)
                    continue;

                obj.SetOutlineShow(terrainOutlineMat);
            }
        }

        public void AddDynamic(IMapManageObject obj)
        {
            obj.manager = map;
            obj.isStatic = false;
            obj.isAdded = true;
            dynamicObjects.Add(obj);
            InvalidateEditorView();
            // 相机已拉远时新入册的建筑要直接沿用当前层档位（MapRenderLod 只在翻转时切一次）
            ApplyNoOutLineLayer(obj);
            obj.visible = renderEnabled && obj.Overlaps(curViewRect);
        }

        public void AddStatic(IMapManageObject obj)
        {
            if (MapEditor.IsEditOn)
            {
                AddDynamic(obj);
                return;
            }

            //if (staticObjectMap.TryAdd(obj.objId, obj)) {
            staticObjects.Add(obj);
            obj.isStatic = true;
            obj.isAdded = true;
            obj.manager = map;
            staticObjectsQuadTree.Add(obj, obj.worldBounds);
            // 同上：远景下新入册的建筑不能带着 Building 层出生
            ApplyNoOutLineLayer(obj);
            obj.visible = renderEnabled && obj.Overlaps(curViewRect);
            //}
        }

        public void RemoveStatic(IMapManageObject obj)
        {
            if (MapEditor.IsEditOn)
            {
                RemoveDynamic(obj);
                return;
            }

            if (staticObjects.Remove(obj))
            {
                staticObjectsQuadTree.Remove(obj, obj.worldBounds);
                //staticObjectMap.Remove(obj.objId);
                // 同步入册标记：OnDisable/OnEnable 靠它判断是否需要重新加回地图，
                // 否则撤销删除后物件无法回到列表，保存时就被丢掉了
                obj.isAdded = false;
            }
        }

        public void Remove(IMapManageObject obj)
        {
            if (obj.isStatic)
            {
                if (staticObjects.Remove(obj))
                {
                    staticObjectsQuadTree.Remove(obj, obj.worldBounds);
                    //staticObjectMap.Remove(obj.objId);
                    obj.isAdded = false;
                }
            }
            else
            {
                if (dynamicObjects.Remove(obj))
                    obj.isAdded = false;
            }
        }
        public void RemoveDynamic(IMapManageObject obj)
        {
            if (dynamicObjects.Remove(obj))
                obj.isAdded = false;
        }

        public bool IsInView(IMapManageObject obj)
        {
            return obj.Overlaps(curViewRect);
        }

        public void CreateModel(int id, int objType, int bindId, int modelId, Vector3 position, Vector3 rot, Vector3 scale)
        {
            if (modelId == 0) return;

            // 植被走纯数据通道：不建 GameObject，直接进实例化渲染，见 PlantInstance 的注释。
            // 编辑态例外——笔刷要能选中/拖动/删除植被，也必须靠 GameObject 才能被存回地图，
            // 所以 MapEditor.IsEditOn 为真时保持原来的 GameObject 路径。
            if (objType == ObjTypePlant && !MapEditor.IsEditOn)
            {
                AddPlant(modelId, position, rot, scale);
                return;
            }

            MapObject obj = MapObject.Create(modelId);
            obj.objId = id;
            obj.objType = objType;
            obj.bindId = bindId;
            obj.modelId = modelId;
            obj.transform.position = position;
            obj.transform.rotation = Quaternion.Euler(rot);
            obj.transform.localScale = scale;
            obj.bounds = new Sango.Tools.Rect(0, 0, 32, 32);

            obj.instanceFlag = !MapEditor.IsEditOn;

            //map.LoadModel(obj);
            if (bindId > 0)
                map.BindModel(obj);

            AddStatic(obj);
        }

        /// <summary>
        /// 追加一棵植被实例（纯数据，不产生 GameObject）。
        /// 这里只做数据收集，分桶统一推迟到绘制前（见 BuildPlantBuckets），
        /// 避免 OnLoad 读十几万条记录的过程中反复重建索引。
        /// </summary>
        /// <param name="modelId">模型 ID</param>
        /// <param name="position">世界坐标</param>
        /// <param name="rot">欧拉角（只用 Y 分量）</param>
        /// <param name="scale">缩放（植被是等比缩放，只用 Y 分量）</param>
        private void AddPlant(int modelId, Vector3 position, Vector3 rot, Vector3 scale)
        {
            int index = ModelSlot(modelId);
            if (index < 0 || index >= modelInstanceDatas.Length || modelInstanceDatas[index].hasBuilding)
                return;

            if (plantDatas == null)
                plantDatas = new PlantInstance[PlantInitialCapacity];
            else if (plantCount >= plantDatas.Length)
            {
                PlantInstance[] grown = new PlantInstance[plantDatas.Length * 2];
                System.Array.Copy(plantDatas, grown, plantCount);
                plantDatas = grown;
            }

            PlantInstance plant = new PlantInstance();
            plant.posX = position.x;
            plant.posY = position.y;
            plant.posZ = position.z;
            plant.rotY = rot.y;
            plant.scale = scale.y;
            plant.modelId = modelId;

            plantDatas[plantCount] = plant;
            plantCount++;
            plantBucketsDirty = true;

            modelInstanceDatas[index].plantTotal++;
        }

        /// <summary>
        /// 把植被数据数组收缩到实际数量。
        /// AddPlant 是 2 倍扩容，载入结束时最多会多留一半容量：世界地图十四万棵就是好几 MB 的纯浪费。
        /// 只在 OnLoad 结束时调用一次，避免运行期逐棵 Append 时反复扩容/收缩。
        /// </summary>
        private void TrimPlants()
        {
            if (plantDatas == null || plantCount == 0 || plantDatas.Length == plantCount)
                return;

            PlantInstance[] trimmed = new PlantInstance[plantCount];
            System.Array.Copy(plantDatas, trimmed, plantCount);
            plantDatas = trimmed;
        }

        /// <summary>释放全部植被实例数据与分桶索引。</summary>
        private void ClearPlants()
        {
            plantViewValid = false;
            plantCount = 0;
            plantDatas = null;
            plantBucketStart = null;
            plantBucketItems = null;
            plantBucketsDirty = false;

            if (modelInstanceDatas == null) return;
            foreach (var data in modelInstanceDatas)
            {
                if (data.plantTotal > 0) data.showCount = 0;
                data.plantTotal = 0;
            }
        }

        public void InitModel(int id, Vector2Int coords, float height, Vector3 rot, Vector3 scale)
        {

        }

        public void ClearAllModels()
        {
            effectEdits = null;
            InvalidateEditorView();
            effects?.Dispose();
            effects = null;
            poisonSprings.Clear();
            foreach (IMapManageObject o in staticObjects)
            {
                o.visible = false;
            }

            // 整体重置四叉树：逐个 Remove 内部是 List.IndexOf，物件多时会退化成 O(n²)，
            // 换图/关图时会长时间卡死。
            staticObjectsQuadTree.Clear();
            staticObjects.Clear();
            if (MapEditor.IsEditOn)
            {
                // Destroy is deferred until end of frame. Otherwise OnDisable on every
                // old placement calls Remove on the newly loaded document's list.
                foreach (var obj in dynamicObjects)
                {
                    if (obj is UnityEngine.Object component && !component) continue;
                    if (obj != null) obj.isAdded = false;
                    // MapRender.Clear destroys mapRoot next. Do not put the editor's
                    // collider/layer overrides into the shared gameplay model pool.
                    if (obj is MapObject item && item.canSave && !item.instanceFlag && item.manager == map &&
                        item.loadedModel && MapRender.modelRoot && item.transform.parent == MapRender.modelRoot &&
                        item.loadedModel.transform.parent == item.transform)
                        PoolManager.ReleaseOnDestroy(item.loadedModel);
                }
            }
            dynamicObjects.Clear();

            assetInstanceDatas.Clear();
            assetInstanceList.Clear();

            ClearPlants();
        }

        static bool ShouldSave(IMapManageObject item) =>
            item.canSave && (item.objId > 0 || item.objType > 0 || item.modelId > 0);

        internal override void OnSave(BinaryWriter writer) => OnSaveScale(writer, 1);

        internal override void OnSaveScale(BinaryWriter writer, int scale)
        {
            // Two passes avoid allocating a second list of every placed object. Read
            // each transform property once, and only scale horizontal coordinates.
            int count = 0;
            foreach (var item in dynamicObjects)
                if (ShouldSave(item)) count++;
            writer.Write(count);
            foreach (var item in dynamicObjects)
            {
                if (!ShouldSave(item)) continue;
                writer.Write(item.objId);
                writer.Write(item.objType);
                writer.Write(item.bindId);
                writer.Write(item.modelId);
                var position = item.position;
                var rotation = item.rotation;
                var size = item.scale;
                writer.Write(position.x * scale);
                writer.Write(position.y);
                writer.Write(position.z * scale);
                writer.Write(rotation.x);
                writer.Write(rotation.y);
                writer.Write(rotation.z);
                writer.Write(size.x);
                writer.Write(size.y);
                writer.Write(size.z);
            }
        }

        internal override void OnLoad(int versionCode, BinaryReader reader)
        {
            float x, y, w, h;
            if (map.mapCamera.GetViewRect(map.showLimitLength, out x, out y, out w, out h))
            {
                curViewRect.Set(x, y, w, h);
            }

            int count = reader.ReadInt32();
            for (int i = 0; i < count; ++i)
            {
                int objId = reader.ReadInt32();
                int objType = reader.ReadInt32();
                int bindId = 0;
                if (versionCode >= 4)
                    bindId = reader.ReadInt32();
                int modelId = reader.ReadInt32();
                Vector3 pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                Vector3 rot = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                Vector3 scale = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                CreateModel(objId, objType, bindId, modelId, pos, rot, scale);
            }

            // 全部记录读完后收尾：收缩植被数组，并在首次绘制前一次性构建分桶索引
            TrimPlants();
            BuildPlantBuckets();
            effects?.Dispose();
            effectEdits = null;
            effects = MapEffects.Load(map);
        }

        public override void UpdateRender()
        {
            for (int i = 0; i < modelInstanceDatas.Length; i++)
            {
                modelInstanceDatas[i].UpdateSeason(curSeason);
            }
        }

        public void EditorShow(bool b)
        {
            for (int i = 0; i < staticObjects.Count; ++i)
            {
                IMapManageObject obj = staticObjects[i];
                obj.EditorShow(b);
            }
        }

        private IMapManageObject[][] mapManageObjects = new IMapManageObject[2][]
        {
              new IMapManageObject[8096],
              new IMapManageObject[8096]
        };
        private int[] mapManageObjectsCount = { 0, 0 };
        private int manageLastIndex = 0;


        /// <summary>
        /// 模型渲染总开关（顶视图用）。
        ///
        /// false 时整帧跳过可见性计算与绘制：顶视图下 modelRoot 已被
        /// <see cref="MapTopView"/> 整体失活，这里再算一遍纯属浪费 —— 而且顶视图的视野
        /// 覆盖全图，四叉树查询与植被遍历都会退化到"全量"，是实打实的卡顿来源。
        /// 恢复为 true 后，下一帧 <see cref="Update"/> 会重新按视野计算可见性，不需要额外补偿。
        /// </summary>
        public bool renderEnabled = true;

        public void Update(Tools.Rect rect)
        {
            if (!renderEnabled)
                return;

            // Editor placements are dynamic so that gizmos can select them. While
            // painting a stationary view, avoid fetching every Transform every frame.
            var editor = MapEditor.Active;
            bool cache = editor && editor.map == map && editor.CanReuseModelView;
            bool reuse = cache && editorViewValid && curViewRect.Equals(rect);
            editorViewValid = cache;
            curViewRect = rect;

            int lastCount = mapManageObjectsCount[manageLastIndex];
            IMapManageObject[] lastList = mapManageObjects[manageLastIndex];
            for (int i = 0; i < lastCount; i++)
            {
                lastList[i].remainInView = false;
            }

            int newIndex = (manageLastIndex + 1) % 2;
            IMapManageObject[] newList = mapManageObjects[newIndex];

            int newCount = staticObjectsQuadTree.Find(rect, ref newList, true);
            // Find 内部用 Array.Resize 扩容时换的是新数组，必须把它写回缓冲区，
            // 否则下一帧又从 8096 重新分配、重新拷贝一遍。
            mapManageObjects[newIndex] = newList;
            mapManageObjectsCount[newIndex] = newCount;
            for (int i = 0; i < newCount; i++)
            {
                newList[i].remainInView = true;
            }

            for (int i = 0; i < lastCount; i++)
            {
                IMapManageObject obj = lastList[i];
                if (obj.manager != null && !obj.remainInView)
                {
                    obj.visible = false;
                }
            }

            var view = map?.mapCamera;
            bool showEffects = effects != null && view != null &&
                effects.Begin(view.camera, map.IsTopView, MapRenderLod.IsFar, Application.isMobilePlatform, Time.time);
            for (int i = 0; i < newCount; i++)
            {
                newList[i].visible = true;
                if (showEffects && newList[i] is MapObject obj && obj.effectBuilding != null && obj.visible)
                    effects.Building(obj.effectBuilding, obj.position, obj.hasFacilityMotion);
            }
            manageLastIndex = newIndex;

            if (!reuse)
            {
                if (cache) EditorCullPasses++;
                for (int i = 0; i < dynamicObjects.Count; i++)
                {
                    IMapManageObject dynamicObj = dynamicObjects[i];
                    if (dynamicObj != null) dynamicObj.visible = dynamicObj.Overlaps(rect);
                }
            }

            // 顺序不能换：先由各模型把视野内的 GameObject 实例写进矩阵缓冲（从下标 0 开始写），
            // 再由植被往缓冲尾部追加，最后统一提交绘制。
            for (int i = 0; i < modelInstanceDatas.Length; i++)
            {
                if (modelInstanceDatas[i].plantTotal == 0)
                    modelInstanceDatas[i].PrepareDraw();
            }

            for (int i = 0; i < assetInstanceList.Count; i++)
            {
                assetInstanceList[i].PrepareDraw();
            }

            DrawPlants(rect);
            if (showEffects) effects.Draw(view.look_position);
            if (!MapRenderLod.IsFar)
                poisonSprings.Draw(rect, map?.mapCamera?.camera);

            for (int i = 0; i < modelInstanceDatas.Length; i++)
            {
                modelInstanceDatas[i].DrawMesh();
            }

            for (int i = 0; i < assetInstanceList.Count; i++)
            {
                assetInstanceList[i].DrawMesh();
            }

        }

        /// <summary>
        /// 提前将平面方程除以法向量各分量绝对值之和。这样半边长为 r 的轴对齐立方体
        /// 完全落在平面外的条件就是中心代入方程后小于 -r，无需逐棵跨到 Unity 原生代码。
        /// </summary>
        private void SetPlantPlanes(Matrix4x4 projection)
        {
            GeometryUtility.CalculateFrustumPlanes(projection, plantPlanes);
            for (int i = 0; i < plantPlanes.Length; i++)
            {
                Vector3 n = plantPlanes[i].normal;
                float norm = Mathf.Abs(n.x) + Mathf.Abs(n.y) + Mathf.Abs(n.z);
                plantClip[i] = norm > 0 ? new Vector4(n.x, n.y, n.z, plantPlanes[i].distance) / norm : Vector4.zero;
            }
        }

        private bool OutsidePlantView(in PlantInstance plant)
        {
            float edge = -PlantCullMargin * (1f + Mathf.Abs(plant.scale));
            for (int i = 0; i < plantClip.Length; i++)
            {
                ref readonly Vector4 p = ref plantClip[i];
                if (p.x * plant.posX + p.y * plant.posY + p.z * plant.posZ + p.w < edge) return true;
            }
            return false;
        }

        /// <summary>
        /// 把视野内的植被实例追加到对应模型的矩阵缓冲。
        ///
        /// 剔除方式：规则网格分桶 + 逐实例矩形精测。
        /// 网格分桶让每帧的代价只与「视野覆盖到的桶」成正比，与全图植被总量无关；
        /// 逐实例精测把桶边界上多出来的那部分剔除掉（桶是方的，视野不一定是）。
        /// </summary>
        /// <param name="rect">视野矩形（x 轴对应世界 Z，y 轴对应世界 X，与 MapObject.worldBounds 同一套平面）</param>
        private void DrawPlants(Tools.Rect rect)
        {
            if (plantCount == 0) return;

            if (plantBucketsDirty)
                BuildPlantBuckets();

            if (plantBucketItems == null || plantBucketItems.Length == 0) return;

            // 风动在 GPU 上完成。只要视口、相机和植被均未变化，就复用上一帧的矩阵。
            var camera = map?.mapCamera?.camera;
            var projection = camera ? camera.cullingMatrix : Matrix4x4.zero;
            var view = new Vector4(rect.xMin, rect.yMin, rect.xMax, rect.yMax);
            if (plantViewValid && plantViewRect.Equals(view) && plantProjection.Equals(projection))
            {
                bool canReuse = true;
                foreach (var data in modelInstanceDatas)
                    if (data.plantTotal > 0 && !data.CanReusePlants) { canReuse = false; break; }
                if (canReuse) return;
            }
            foreach (var data in modelInstanceDatas)
                if (data.plantTotal > 0) data.PrepareDraw();
            plantViewValid = true;
            plantViewRect = view;
            plantProjection = projection;
            bool useFrustum = camera != null;
            if (useFrustum) SetPlantPlanes(projection);

            float minZ = rect.xMin - PlantCullMargin;
            float maxZ = rect.xMax + PlantCullMargin;
            float minX = rect.yMin - PlantCullMargin;
            float maxX = rect.yMax + PlantCullMargin;

            int col0 = PlantBucketClamp((minZ - plantBucketOriginZ) / plantBucketSize, plantBucketCols);
            int col1 = PlantBucketClamp((maxZ - plantBucketOriginZ) / plantBucketSize, plantBucketCols);
            int row0 = PlantBucketClamp((minX - plantBucketOriginX) / plantBucketSize, plantBucketRows);
            int row1 = PlantBucketClamp((maxX - plantBucketOriginX) / plantBucketSize, plantBucketRows);

            for (int row = row0; row <= row1; row++)
            {
                int rowBase = row * plantBucketCols;
                for (int col = col0; col <= col1; col++)
                {
                    int bucket = rowBase + col;
                    int end = plantBucketStart[bucket + 1];
                    for (int i = plantBucketStart[bucket]; i < end; i++)
                    {
                        ref readonly PlantInstance plant = ref plantDatas[plantBucketItems[i]];
                        if (plant.posZ < minZ || plant.posZ > maxZ) continue;
                        if (plant.posX < minX || plant.posX > maxX) continue;

                        // 地图查询用的是含相机位置的外包矩形。再剔除斜视时的屏外角落，
                        // 为边缘树冠、风摆和投影留出余量，不按距离抽掉可见的树。
                        if (useFrustum && OutsidePlantView(in plant)) continue;
                        int index = ModelSlot(plant.modelId);
                        modelInstanceDatas[index].AppendPlant(plant);
                    }
                }
            }
        }

        /// <summary>把世界坐标映射到分桶下标，并夹紧到有效范围。</summary>
        private static int PlantBucketClamp(float value, int count)
        {
            int index = (int)value;
            if (index < 0) return 0;
            if (index >= count) return count - 1;
            return index;
        }

        /// <summary>
        /// 构建植被分桶索引（计数排序，O(n)）。
        ///
        /// 网格范围取自实例的实际包围盒，而不是地图尺寸：
        /// Init() 跑在 mapData.OnLoad() 之前，那会儿 quadSize / 世界尺寸还是上一张图甚至默认值，
        /// 用它算出来的网格会盖不全本图植被，边界外的实例会被整片丢掉。
        /// </summary>
        private void BuildPlantBuckets()
        {
            plantViewValid = false;
            plantBucketsDirty = false;

            if (plantCount == 0)
            {
                plantBucketStart = null;
                plantBucketItems = null;
                return;
            }

            float minZ = float.MaxValue, maxZ = float.MinValue;
            float minX = float.MaxValue, maxX = float.MinValue;
            for (int i = 0; i < plantCount; i++)
            {
                PlantInstance plant = plantDatas[i];
                if (plant.posZ < minZ) minZ = plant.posZ;
                if (plant.posZ > maxZ) maxZ = plant.posZ;
                if (plant.posX < minX) minX = plant.posX;
                if (plant.posX > maxX) maxX = plant.posX;
            }

            // 分桶边长按较长的一边切，保证两个轴向的分桶数都不超过 PlantBucketCountPerAxis；
            // 两端各留一个实例半径的余量，避免最长边上的实例被算到网格外面。
            float extent = Mathf.Max(maxZ - minZ, maxX - minX) + PlantCullMargin * 2f;
            plantBucketSize = Mathf.Max(1f, extent / PlantBucketCountPerAxis);
            plantBucketOriginZ = minZ - PlantCullMargin;
            plantBucketOriginX = minX - PlantCullMargin;
            plantBucketCols = Mathf.Max(1, Mathf.FloorToInt((maxZ + PlantCullMargin - plantBucketOriginZ) / plantBucketSize) + 1);
            plantBucketRows = Mathf.Max(1, Mathf.FloorToInt((maxX + PlantCullMargin - plantBucketOriginX) / plantBucketSize) + 1);

            int bucketCount = plantBucketCols * plantBucketRows;
            if (plantBucketStart == null || plantBucketStart.Length != bucketCount + 1)
                plantBucketStart = new int[bucketCount + 1];
            else
                System.Array.Clear(plantBucketStart, 0, plantBucketStart.Length);
            plantBucketItems = new int[plantCount];

            // 计数排序：先统计每桶数量（写进 start[b + 1]），再前缀和得到每桶区间，最后按游标回填下标。
            for (int i = 0; i < plantCount; i++)
            {
                PlantInstance plant = plantDatas[i];
                int col = PlantBucketClamp((plant.posZ - plantBucketOriginZ) / plantBucketSize, plantBucketCols);
                int row = PlantBucketClamp((plant.posX - plantBucketOriginX) / plantBucketSize, plantBucketRows);
                plantBucketStart[row * plantBucketCols + col + 1]++;
            }
            for (int i = 1; i < plantBucketStart.Length; i++)
                plantBucketStart[i] += plantBucketStart[i - 1];

            int[] cursor = new int[bucketCount];
            System.Array.Copy(plantBucketStart, 0, cursor, 0, bucketCount);
            for (int i = 0; i < plantCount; i++)
            {
                PlantInstance plant = plantDatas[i];
                int col = PlantBucketClamp((plant.posZ - plantBucketOriginZ) / plantBucketSize, plantBucketCols);
                int row = PlantBucketClamp((plant.posX - plantBucketOriginX) / plantBucketSize, plantBucketRows);
                plantBucketItems[cursor[row * plantBucketCols + col]++] = i;
            }
        }

        public override void UpdateImmediate()
        {
            InvalidateEditorView();
            foreach (IMapManageObject obj in staticObjects)
            {
                obj.EditorShow(true);
                obj.visible = true;
            }
            foreach (IMapManageObject obj in dynamicObjects)
            {
                obj.EditorShow(true);
                obj.visible = true;
            }
        }
    }
}
