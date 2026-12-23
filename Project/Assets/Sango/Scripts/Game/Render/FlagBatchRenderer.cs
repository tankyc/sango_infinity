using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sango.Render
{
    /// <summary>
    /// 显式 GPU Instancing 旗帜合批提交器。
    ///
    /// 【为什么不依赖 MeshRenderer 自动合批】
    /// 本工程 URP 开启了 SRP Batcher（m_UseSRPBatcher=1）及附加光渲染，
    /// 逐物体设置 MaterialPropertyBlock 且保留光照探针数据时，Unity 会把每个旗帜拆回独立 Draw Call。
    /// 参考工程内 TroopBatch / MapModels / TerrainSangoRenderer 的成熟做法，
    /// 这里将所有运行期旗帜集中按 (Mesh, Material, Layer) 分桶，在 LateUpdate 中直接调用
    /// Graphics.DrawMeshInstanced + Vector/FloatArray 提交，保证稳定进入 GPU Instancing 批次。
    /// </summary>
    public sealed class FlagBatchRenderer : MonoBehaviour
    {
        /// <summary>单批实例上限（与 D3D11/Vulkan/Metal 的 UNITY_INSTANCED_ARRAY_SIZE 保持安全对齐）。</summary>
        public const int MaxInstancesPerDraw = 500;

        /// <summary>总开关。false 时回退到各旗帜自身的 MeshRenderer 绘制。</summary>
        public static bool Enabled = true;

        /// <summary>当前已注册到合批器的旗帜数量（调试/测试统计）。</summary>
        public static int ActiveFlagCount => activeFlags.Count;

        /// <summary>最近一次提交的旗帜实例总数（调试/测试统计）。</summary>
        public static int LastSubmittedFlagCount { get; private set; }

        /// <summary>最近一次提交产生的 DrawMeshInstanced 调用次数（调试/测试统计）。</summary>
        public static int LastDrawCallCount { get; private set; }

        struct BucketKey : System.IEquatable<BucketKey>
        {
            public Mesh mesh;
            public Material material;

            public bool Equals(BucketKey other)
            {
                return mesh == other.mesh && material == other.material;
            }

            public override bool Equals(object obj)
            {
                return obj is BucketKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = mesh != null ? mesh.GetHashCode() : 0;
                    h = (h * 397) ^ (material != null ? material.GetHashCode() : 0);
                    return h;
                }
            }
        }

        sealed class BatchBucket
        {
            public Mesh mesh;
            public Material material;
            public int layer;
            public int count;

            public readonly Matrix4x4[] matrices = new Matrix4x4[MaxInstancesPerDraw];
            public readonly Vector4[] flagAtlasSTs = new Vector4[MaxInstancesPerDraw];
            public readonly Vector4[] textAtlasSTs = new Vector4[MaxInstancesPerDraw];
            public readonly Vector4[] colors = new Vector4[MaxInstancesPerDraw];
            public readonly float[] textFactors = new float[MaxInstancesPerDraw];
            public readonly float[] fogClipDisableds = new float[MaxInstancesPerDraw];
            public readonly float[] windPhases = new float[MaxInstancesPerDraw];
            public readonly MaterialPropertyBlock mpb = new MaterialPropertyBlock();

            public void Reset(Mesh m, Material mat, int l)
            {
                mesh = m;
                material = mat;
                layer = l;
                count = 0;
            }
        }

        static FlagBatchRenderer instance;
        static int cachedFlagLayer = -2;
        static readonly List<FlagRender> activeFlags = new List<FlagRender>(128);
        static readonly Dictionary<BucketKey, BatchBucket> buckets = new Dictionary<BucketKey, BatchBucket>(8);
        static readonly List<BatchBucket> usedBuckets = new List<BatchBucket>(8);
        static readonly List<BatchBucket> bucketPool = new List<BatchBucket>(8);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            if (instance != null)
            {
                if (Application.isPlaying)
                    Destroy(instance.gameObject);
                else
                    DestroyImmediate(instance.gameObject);
                instance = null;
            }

            for (int i = 0; i < activeFlags.Count; i++)
            {
                FlagRender flag = activeFlags[i];
                if (flag != null)
                {
                    flag.BatchIndex = -1;
                    flag.SetBatchedMode(false);
                }
            }
            activeFlags.Clear();
            buckets.Clear();
            usedBuckets.Clear();
            bucketPool.Clear();
            LastSubmittedFlagCount = 0;
            LastDrawCallCount = 0;
            cachedFlagLayer = -2;
        }

        static int GetFlagLayer()
        {
            if (cachedFlagLayer == -2)
                cachedFlagLayer = LayerMask.NameToLayer("Flag");
            return cachedFlagLayer;
        }

        static void EnsureInstance()
        {
            if (!Application.isPlaying || instance != null)
                return;

            GameObject go = new GameObject("FlagBatchRenderer")
            {
                hideFlags = HideFlags.DontSave
            };
            DontDestroyOnLoad(go);
            instance = go.AddComponent<FlagBatchRenderer>();
        }

        /// <summary>注册旗帜到显式合批队列。成功接管后会自动关闭其独立的 MeshRenderer。</summary>
        public static void Register(FlagRender flag, bool forceInEditMode = false)
        {
            if (flag == null)
                return;
            if (!Enabled || !FlagRender.UseSharedTextAtlas)
                return;
            if (!forceInEditMode && !Application.isPlaying)
                return;
            if (!SystemInfo.supportsInstancing)
                return;
            if (flag.BatchIndex >= 0)
                return;
            if (!flag.TryPrepareBatchData())
                return;

            if (Application.isPlaying)
                EnsureInstance();

            flag.BatchIndex = activeFlags.Count;
            activeFlags.Add(flag);
            flag.SetBatchedMode(true);
        }

        /// <summary>从合批队列注销旗帜，并恢复其独立的 MeshRenderer.enabled。</summary>
        public static void Unregister(FlagRender flag)
        {
            if (flag == null)
                return;

            int idx = flag.BatchIndex;
            if (idx >= 0 && idx < activeFlags.Count && activeFlags[idx] == flag)
            {
                int lastIdx = activeFlags.Count - 1;
                if (idx != lastIdx)
                {
                    FlagRender moved = activeFlags[lastIdx];
                    activeFlags[idx] = moved;
                    if (moved != null)
                        moved.BatchIndex = idx;
                }
                activeFlags.RemoveAt(lastIdx);
            }

            flag.BatchIndex = -1;
            flag.SetBatchedMode(false);
        }

        void LateUpdate()
        {
            SubmitNow(false);
        }

        static BatchBucket RentBucket(Mesh mesh, Material material, int layer)
        {
            BatchBucket bucket;
            if (bucketPool.Count > 0)
            {
                int last = bucketPool.Count - 1;
                bucket = bucketPool[last];
                bucketPool.RemoveAt(last);
            }
            else
            {
                bucket = new BatchBucket();
            }
            bucket.Reset(mesh, material, layer);
            return bucket;
        }

        static void FlushBucket(BatchBucket bucket, ShadowCastingMode shadowMode)
        {
            int n = bucket.count;
            if (n <= 0 || bucket.mesh == null || bucket.material == null)
            {
                bucket.count = 0;
                return;
            }

            MaterialPropertyBlock mpb = bucket.mpb;
            mpb.Clear();
            mpb.SetVectorArray(FlagRender.FlagAtlasSTId, bucket.flagAtlasSTs);
            mpb.SetVectorArray(FlagRender.TextAtlasSTId, bucket.textAtlasSTs);
            mpb.SetVectorArray(FlagRender.ColorId, bucket.colors);
            mpb.SetFloatArray(FlagRender.TextFactorId, bucket.textFactors);
            mpb.SetFloatArray(FlagRender.FogClipDisabledId, bucket.fogClipDisableds);
            mpb.SetFloatArray(FlagRender.WindPhaseId, bucket.windPhases);

            Graphics.DrawMeshInstanced(
                bucket.mesh,
                0,
                bucket.material,
                bucket.matrices,
                n,
                mpb,
                shadowMode,
                true,
                bucket.layer,
                null,
                LightProbeUsage.Off);

            LastDrawCallCount++;
            LastSubmittedFlagCount += n;
            bucket.count = 0;
        }

        /// <summary>收集当前所有可见旗帜并按 (Mesh, Material, Layer) 提交 DrawMeshInstanced 批次。</summary>
        internal static void SubmitNow(bool force)
        {
            LastDrawCallCount = 0;
            LastSubmittedFlagCount = 0;

            if (!Enabled || !SystemInfo.supportsInstancing || (!force && !Application.isPlaying))
                return;

            int total = activeFlags.Count;
            if (total == 0)
                return;

            ShadowCastingMode shadowMode = MapRenderLod.IsFar ? ShadowCastingMode.Off : ShadowCastingMode.On;

            for (int i = activeFlags.Count - 1; i >= 0; i--)
            {
                FlagRender flag = activeFlags[i];
                if (flag == null)
                {
                    int lastIdx = activeFlags.Count - 1;
                    if (i != lastIdx)
                    {
                        FlagRender moved = activeFlags[lastIdx];
                        activeFlags[i] = moved;
                        if (moved != null)
                            moved.BatchIndex = i;
                    }
                    activeFlags.RemoveAt(lastIdx);
                    continue;
                }

                if (!flag.isActiveAndEnabled || !flag.CanBatchRender)
                    continue;

                Transform meshTrans = flag.InstanceMeshTransform;
                GameObject meshGo = flag.InstanceMeshGameObject;
                if (meshTrans == null || meshGo == null || !meshGo.activeInHierarchy)
                    continue;

                int submitLayer = GetFlagLayer();
                if (submitLayer < 0)
                    submitLayer = meshGo.layer;

                BucketKey key = new BucketKey
                {
                    mesh = flag.InstanceMesh,
                    material = flag.InstanceMaterial
                };

                BatchBucket bucket;
                if (!buckets.TryGetValue(key, out bucket))
                {
                    bucket = RentBucket(key.mesh, key.material, submitLayer);
                    buckets.Add(key, bucket);
                    usedBuckets.Add(bucket);
                }

                int slot = bucket.count;
                bucket.matrices[slot] = meshTrans.localToWorldMatrix;
                bucket.flagAtlasSTs[slot] = flag.InstanceFlagAtlasST;
                bucket.textAtlasSTs[slot] = flag.InstanceTextAtlasST;
                Color c = flag.InstanceColor;
                bucket.colors[slot] = new Vector4(c.r, c.g, c.b, c.a);
                bucket.textFactors[slot] = flag.InstanceTextFactor;
                bucket.fogClipDisableds[slot] = flag.InstanceFogClipDisabled;
                bucket.windPhases[slot] = flag.InstanceWindPhase;
                bucket.count = slot + 1;

                if (bucket.count >= MaxInstancesPerDraw)
                    FlushBucket(bucket, shadowMode);
            }

            for (int i = 0; i < usedBuckets.Count; i++)
            {
                BatchBucket bucket = usedBuckets[i];
                FlushBucket(bucket, shadowMode);
                bucketPool.Add(bucket);
            }

            buckets.Clear();
            usedBuckets.Clear();
        }
    }
}
