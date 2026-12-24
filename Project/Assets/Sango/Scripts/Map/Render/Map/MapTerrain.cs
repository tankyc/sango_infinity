using Sango.Core;
using Sango.Tools;
using EditType = Sango.Tools.UndoRedo.TerrainEditCommand.EditType;
using System;
using System.IO;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace Sango.Render
{
    public class MapTerrain : MapProperty
    {
        public int cellSize = 64;

        /// <summary>
        /// 地形块精度档位上限（1&lt;&lt;6 = 64 顶点一格，整块 1 个 quad）。
        /// 两套块实现共用同一个上限，来源统一取 <see cref="MapCellBatch.MaxLod"/>。
        /// </summary>
        public const int MaxLod = MapCellBatch.MaxLod;

        /// <summary>
        /// 强制走老实现（<see cref="MapCell"/>），仅用于实测回退路径。
        ///
        /// 正常的支持 2D 纹理数组的机器永远进不了老分支，这条路径否则无法验证。
        /// 置 true 后建块时会跳过能力判定，直接按老实现建块（需要重建地形块才生效，
        /// 即重新载入地图 / 重开一局）。发布版本保持 false。
        /// </summary>
        public static bool forceLegacyCells = false;

        /// <summary>
        /// 当前这批地形块是不是"共享资产实现"（<see cref="MapCellBatch"/>）。
        ///
        /// 【为什么必须显式记录】老实现没有控制贴图 / 高度纹理，也就谈不上远景 Instanced 接管。
        /// 一旦在老的块上误烘了共享资产（terrainAsset 非空），拉远时 SetBatchRender 会把块全关、
        /// 改画一套由高度纹理位移出来的全图地形 —— 表现为"回退老实现后，拉远凭空出现远景"，
        /// 而且那套远景与块内实际地形毫无关系。这里记录一次，烘焙 / 重建 / 批渲染三处统一防住。
        /// </summary>
        bool usingSharedAssetCells;

        /// <summary>
        /// 全图地形块。元素类型由设备能力决定：
        ///   · 支持 2D 纹理数组（<see cref="SystemInfo.supports2DArrayTextures"/>）→ <see cref="MapCellBatch"/>；
        ///   · 不支持 → 回退老实现 <see cref="MapCell"/>。
        /// 两者共同实现 <see cref="IMapCell"/>，因此本类与所有外部遍历方（地形笔刷 / 撤销重做 /
        /// 远景批渲染）都只依赖接口，不需要关心当前跑的是哪一套。
        /// </summary>
        public IMapCell[] terrainCells;

        /// <summary>
        /// 全图共享地形烘焙资产（Texture2DArray / 控制贴图 / 高度纹理 / 共享材质）。
        /// 所有 <see cref="MapCell"/> 共用；烘焙失败（设备不支持纹理数组）时为 null，
        /// MapCell 自动降级为旧管线层材质。
        /// </summary>
        MapCellTerrainAsset terrainAsset;

        /// <summary>
        /// 远景 Instanced 批渲染器：远景时接管全部块渲染（块 MeshRenderer 关闭、collider 保留），
        /// 全图地形几个 draw call 画完，支撑"无极缩放 / 顶视图全览"。
        /// </summary>
        readonly TerrainCellBatchRenderer batchRenderer = new TerrainCellBatchRenderer();
        bool batchRenderActive;

        /// <summary>
        /// 节点构建队列：分帧建地形节点（GameObject + Mesh + Collider）。
        ///
        /// 【解决什么问题】从远景切回近景时，整片视野的块会同时进入"可见但没节点"的状态。
        /// 旧实现在 <see cref="MapCellBatch.Update"/> 里同步 Init，几十上百块就是几十上百毫秒的
        /// 单帧尖峰（玩家看到的"黑屏一跳"）。改成本队列按帧预算消费后，尖峰被摊平。
        /// </summary>
        readonly System.Collections.Generic.Queue<IMapCell> meshBuildQueue =
            new System.Collections.Generic.Queue<IMapCell>();

        /// <summary>
        /// 是否处于"近景过渡期"：远景批渲染仍在绘制（作低精度占位），块节点正在分帧构建。
        ///
        /// 生命周期：<see cref="SetBatchRender"/> 收到 far=false 时置位 →
        /// <see cref="TryFinishBatchShutdown"/> 在队列清空且视野内块全部就绪后清除。
        /// </summary>
        bool batchShutdownPending;

        /// <summary>过渡期已等待时长（秒），用于 <see cref="batchShutdownTimeout"/> 的兜底判断</summary>
        float batchShutdownWait;

        /// <summary>
        /// 每帧最多构建多少个地形节点。0 或负数按 1 处理（保证总能推进）。
        ///
        /// 取 10：单块 Init 约百微秒级，10 块 ≈ 1ms，对 60fps 的 16.6ms 预算很宽裕；
        /// 视野内 300 块约半秒完成过渡。调小 = 过渡更久但更平滑，调大 = 更快但有尖峰风险。
        /// </summary>
        public int meshBuildPerFrame = 10;

        /// <summary>
        /// 每帧最多扫描多少个队列条目。排队后又被移出视野的块直接丢弃、不占构建预算，
        /// 用独立的扫描预算防止一帧扫太久（远景视野大时队列可能积压上千条）。
        /// </summary>
        public int meshBuildScanPerFrame = 512;

        /// <summary>
        /// 过渡期最长等待（秒）。超时后强制关闭批渲染，避免某块的异步构建卡死，
        /// 导致画面永远停在低精度（比"低精度常驻"更糟的是玩家以为地形坏了）。
        /// </summary>
        public float batchShutdownTimeout = 5f;

        /// <summary>
        /// 当前是否应把"建节点"改成排队分帧（仅近景过渡期）。
        ///
        /// 【为什么不在正常近景也排队】正常平移时没有批渲染占位，排队的块会空出来一片，
        /// 看起来比卡顿更糟；同步 Init 保证"移到位就有地形"。
        /// </summary>
        public bool MeshBuildActive => batchShutdownPending;

        /// <summary>
        /// 登记一个待建节点的块（幂等：入队标记由 <see cref="MapCellBatch.meshBuildQueued"/> 维护）。
        /// </summary>
        /// <param name="cell">待构建的地形块</param>
        internal void QueueMeshBuild(IMapCell cell)
        {
            if (cell == null)
                return;
            meshBuildQueue.Enqueue(cell);
        }

        /// <summary>
        /// 清空构建队列，并**逐个复位入队标记**。
        ///
        /// 【为什么不能直接 Queue.Clear()】直接清空会把块的 <see cref="MapCellBatch.meshBuildQueued"/>
        /// 留在 true，那些块之后再也不会被入队 —— 表现为切一次远景再切回来，某些块永远缺地形。
        /// </summary>
        void ClearMeshBuildQueue()
        {
            while (meshBuildQueue.Count > 0)
            {
                IMapCell cell = meshBuildQueue.Dequeue();
                if (cell is MapCellBatch batch)
                    batch.meshBuildQueued = false;
            }
        }

        public MapTerrain(MapRender map) : base(map)
        {

        }

        public override void Init()
        {
            base.Init();

            // 【运行时不再创建旧地形块】
            // 地形渲染已由 TerrainSango 接管（高度纹理 + 顶点着色器位移），地图点击也改走
            // TerrainSangoBootstrap.TryGetMapHit 的高度场求交，旧地形块在运行时已无任何消费者：
            //   · 它唯一的剩余价值是 meshCollider 充当点击靶子，而点击已不依赖它；
            //   · 全图数千块的 GameObject/Mesh 构建反而会白烧内存与首帧时间。
            // 编辑器（MapEditor.IsEditOn）必须保留：地形笔刷要靠 Map 层 Physics.Raycast 命中
            // MapCell 的 meshCollider 定位格子（MapEditor.QueryHeight、ModelBrush、MapLabelBrush
            // 都是这么取点的），改动后的可视化刷新也依赖 terrainCells（TerrainBrush、TerrainEditCommand）。
            // 另外把 TerrainSangoBootstrap.Enabled 关掉（回退）时也要建，否则回退后没有地形可看可直接点。
            if (!MapEditor.IsEditOn && TerrainSango.TerrainSangoBootstrap.Enabled)
            {
                terrainCells = Array.Empty<IMapCell>();
                return;
            }

            CreateCells();
        }

        /// <summary>
        /// 构建（或复用）全图共享地形资产。必须在块创建后调用：块 Init 时要从资产取共享材质。
        /// 只有共享资产实现（<see cref="MapCellBatch"/>）才需要，老实现不调用本方法。
        /// </summary>
        void EnsureTerrainAsset()
        {
            // 老实现路径下没有任何共享资产可言，绝不能烘焙：
            // 一旦烘出来，拉远时 SetBatchRender 会误判"可以接管"，把块全关、改画一套
            // 由高度纹理位移出来的全图远景（与块内实际地形对不上）。
            if (!usingSharedAssetCells)
                return;

            if (terrainAsset != null)
                return;

            terrainAsset = MapCellTerrainAsset.Build(map);
            if (terrainAsset != null)
                batchRenderer.Setup(map, terrainAsset);
        }

        /// <summary>
        /// 重建共享地形资产（地图数据加载完成、图层贴图名就绪后由 MapRender.LoadMap 调用）。
        ///
        /// 【为什么需要】MapTerrain.Init（建块）早于 MapLayer.OnLoad（读图层贴图名）：
        /// 首次 EnsureTerrainAsset 时图层数据未就绪，MapCellTerrainAsset.Build 会直接跳过；
        /// 真正有效的烘焙必须在数据加载完再跑一次，否则地表只能停留在"旧材质单层"状态。
        /// 重建后已存在的块要重赋材质（旧资产及其材质已随 Dispose 销毁）。
        /// </summary>
        public void RebuildTerrainAsset()
        {
            if (terrainCells == null || terrainCells.Length == 0)
                return;

            // 老实现：没有共享资产可重建（否则会凭空造出远景批渲染的数据源）
            if (!usingSharedAssetCells)
                return;

            if (terrainAsset != null)
            {
                batchRenderer.Release();
                terrainAsset.Dispose();
                terrainAsset = null;
            }

            EnsureTerrainAsset();
            if (terrainAsset == null)
            {
                // 烘焙失败（设备不支持纹理数组 / 图层数据未就绪）：批渲染没有可用资产，
                // 必须让块恢复渲染，否则又是"块被关 + 批渲染不出图"。
                SyncCellRenderFlag();
                return;
            }

            // 【远景状态恢复】batchRenderer.Release + Setup 会把批渲染器 enabled 置回 false，
            // 而 batchRenderActive 仍是 true（重建发生在远景期）。不重新启用就会变成
            // "块渲染已关 + 批渲染不出图"，因此这里按当前状态补开一次。
            if (batchRenderActive)
                batchRenderer.SetEnabled(true);
            SyncCellRenderFlag();

            for (int i = 0; i < terrainCells.Length; i++)
            {
                IMapCell cell = terrainCells[i];
                // 只有共享资产实现持有"资产材质"的引用；老实现每层材质自持，无需重赋
                if (cell != null && cell.IsValid() && cell is MapCellBatch batchCell)
                    batchCell.ReapplyMaterials();
            }
        }

        /// <summary>
        /// 远景 Instanced 批渲染开关（由 <see cref="Game.MapRenderLod"/> 在远景翻转时调用）。
        /// 激活时：批渲染器开始工作 + 块渲染关闭（<see cref="MapCell.TerrainRenderEnabled"/>）；
        /// 关闭时：块渲染恢复。资产缺失（烘焙降级）时不接管。
        /// </summary>
        public void SetBatchRender(bool far)
        {
            // 【幂等校正】状态没变也要重算一次块渲染开关。
            //
            // 该开关是静态字段（<see cref="MapCell.TerrainRenderEnabled"/>），跨地图存活：
            // 上一张地图在**远景状态**下被 Clear 时（Clear → SetBatchRender(false) →
            // batchShutdownPending=true 那一刻算出的值是 false），开关会停在 false；
            // 而新地图实例的 batchRenderActive 默认是 false，于是读档后的第一次
            // Apply(false) 会从这里直接早退，没人再把开关置回 true。
            // 结果就是"块渲染关闭 + 批渲染未启用 = 整片地形一个像素都不画"，
            // 玩家看到的是天空盒（暗色天空就是"地形全黑"）。
            // 校正只重算一个 bool、不重建队列，成本可以忽略。
            if (batchRenderActive == far)
            {
                SyncCellRenderFlag();
                return;
            }

            batchRenderActive = far;

            // 【老实现不得接管】块是由逐图层材质拼出来的，没有控制贴图 / 高度纹理，
            // 强行切到 Instanced 远景只会画出与块无关的一套地形（"拉远凭空出现远景"）。
            // 也不改 TerrainRenderEnabled —— 老块必须一直靠自己的 MeshRenderer 显示。
            if (!usingSharedAssetCells || terrainAsset == null)
            {
                SyncCellRenderFlag();
                return;
            }

            if (far)
            {
                // 进入远景：批渲染接管，块渲染关闭（过渡状态一并复位）
                batchShutdownPending = false;
                batchShutdownWait = 0f;
                ClearMeshBuildQueue();
                batchRenderer.SetEnabled(true);
            }
            else
            {
                // 【延迟关闭批渲染】此刻视野里还有大量"远景期间没建节点"的块。
                // 立即关批渲染 = "批渲染停了、块渲染还没起"的空洞（地形整体消失）。
                // 所以先让批渲染继续画（低精度占位），块分帧建好后再一次性切换，
                // 由 TryFinishBatchShutdown 收尾。
                batchShutdownPending = true;
                batchShutdownWait = 0f;

                // 【兜底登记】过渡期只靠逐帧工作集里的块来入队。工作集理论上覆盖全部可见块
                // （可见块不会被解登记），但相机帧序 / 地图刚加载等边界下可能漏。
                // 这里在过渡起点补登记一次，保证"视野里的块一个都不会被漏建"。
                RequeueVisibleCells();
            }

            SyncCellRenderFlag();
        }

        /// <summary>
        /// 重算地形块渲染开关 <see cref="MapCell.TerrainRenderEnabled"/>（静态字段）。
        ///
        /// 【口径】与 <see cref="SetBatchRender"/> 的安全闸完全一致：
        ///   · 只有"远景 且 批渲染真的就绪（模板网格与材质可用）"才关闭块渲染；
        ///   · 批渲染任何原因不可用 → 回退用块渲染，避免"块被关 + 批渲染不出图 = 地形整体消失"；
        ///   · 近景过渡期保持关闭：不与批渲染重叠（两套精度不同的地形会 z-fighting）；
        ///   · TerrainSango 接管运行时一律关闭块渲染（两套地形不能重叠）。
        ///
        /// 【为什么必须独立成方法】该字段是静态的、比 <see cref="MapTerrain"/> 实例活得久，
        /// 卸载 / 重建地形、读档换图之后必须有一个"无条件重算"的入口，
        /// 否则残留的 false 没有任何路径能纠正回来。
        /// </summary>
        void SyncCellRenderFlag()
        {
            bool useLegacyCellRender = !batchRenderActive || !batchRenderer.Enabled;
            bool sangoTakesOver = !MapEditor.IsEditOn && TerrainSango.TerrainSangoBootstrap.Enabled;
            MapCell.TerrainRenderEnabled = useLegacyCellRender && !sangoTakesOver && !batchShutdownPending;
        }

        /// <summary>
        /// 消费节点构建队列（每帧限量）。只在近景过渡期内工作。
        ///
        /// 【两段预算】
        ///   · 构建预算 <see cref="meshBuildPerFrame"/>：真正调 Init（建 GameObject/Mesh/Collider）。
        ///   · 扫描预算 <see cref="meshBuildScanPerFrame"/>：队列里可能有大量"排队后又移出视野"的块，
        ///     它们直接丢弃、不占构建预算；没有扫描预算兜底的话，远景大视野留下的上千条会
        ///     让过渡期拖到几十秒。
        /// </summary>
        void ProcessMeshBuild()
        {
            if (!batchShutdownPending || meshBuildQueue.Count == 0)
                return;

            int buildBudget = meshBuildPerFrame > 0 ? meshBuildPerFrame : 1;
            int scanBudget = meshBuildScanPerFrame > 0 ? meshBuildScanPerFrame : 64;

            while (buildBudget > 0 && scanBudget > 0 && meshBuildQueue.Count > 0)
            {
                scanBudget--;

                IMapCell cell = meshBuildQueue.Dequeue();
                if (cell is MapCellBatch queued)
                    queued.meshBuildQueued = false;
                if (cell == null)
                    continue;

                // 排队期间又移出视野 / 已被别的路径建好 / 正在异步构建 —— 直接丢弃
                if (!cell.visible || cell.IsValid() || cell.IsInThreadLoad())
                    continue;

                buildBudget--;
                cell.Init();

                // 异步准备顶点/三角形数据（主线程只做节点与 Mesh 实体创建，重活在线程里）
                if (cell is MapCellBatch batch)
                    batch.AsyncPrepareDatas();
            }
        }

        /// <summary>
        /// 尝试结束近景过渡期：队列清空、视野内块全部有网格后，
        /// 一次性关掉远景批渲染 + 打开块渲染，完成"低精度占位 → 真实地形"的切换。
        ///
        /// 【该帧的成本】只是翻两个开关：块 renderer 的开关由 <see cref="MapCellBatch.Update"/>
        /// 在逐帧工作集里对齐（这些块因为"可见且没网格"一直留在工作集里，不会被解登记）。
        /// </summary>
        void TryFinishBatchShutdown()
        {
            if (!batchShutdownPending)
                return;

            bool timeout = batchShutdownTimeout > 0f && batchShutdownWait >= batchShutdownTimeout;

            if (!timeout)
            {
                if (meshBuildQueue.Count > 0)
                    return;
                if (HasUnreadyCellInView())
                    return;
            }
            else
            {
                Sango.Log.Warning("地形近景过渡超时，强制关闭远景批渲染（可能有块长期建不出网格）", Sango.Log.LogType.World);
                ClearMeshBuildQueue();
            }

            batchShutdownPending = false;
            batchShutdownWait = 0f;
            batchRenderer.SetEnabled(false);

            // 与 SetBatchRender 的恢复分支同一套口径：新地形接管时不打开旧块渲染。
            // 统一走 SyncCellRenderFlag，避免这里再多一份"手写条件"导致日后口径漂移。
            SyncCellRenderFlag();
        }

        /// <summary>
        /// 把当前所有可见块补登记进逐帧工作集（过渡期起点调用一次）。
        /// 全图遍历只发生在这一个时刻，几千块的判断约 0.5ms，可接受。
        /// </summary>
        void RequeueVisibleCells()
        {
            if (terrainCells == null)
                return;

            for (int i = 0; i < terrainCells.Length; i++)
            {
                IMapCell cell = terrainCells[i];
                if (cell == null || !cell.visible)
                    continue;
                AddFrameUpdateCell(cell);
            }
        }

        /// <summary>
        /// 视野内是否还有"没建好网格"的可见块（过渡期结束条件）。
        /// 只看逐帧工作集：可见块变可见时一定会登记进来，不会漏。
        /// </summary>
        bool HasUnreadyCellInView()
        {
            for (int i = 0; i < frameUpdateCells.Count; i++)
            {
                IMapCell cell = frameUpdateCells[i];
                if (cell == null || !cell.visible)
                    continue;
                if (cell.IsInThreadLoad())
                    return true;
                if (!cell.IsValid() || !cell.HasMesh())
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 创建地形块。三个调用场景：
        ///   ① 编辑器态（MapEditor.IsEditOn）—— 地形笔刷要用 collider 定位格子；
        ///   ② 回退态（TerrainSangoBootstrap.Enabled 关闭）—— 回到旧管线；
        ///   ③ **运行时兜底** —— 新地形接管失败（着色器被剥离等）时，
        ///      由 TerrainSangoBootstrap 调回来补建，保证玩家至少能看到地形。
        ///
        /// 【两套实现二选一】
        ///   设备支持 2D 纹理数组（<see cref="SystemInfo.supports2DArrayTextures"/>）
        ///     → <see cref="MapCellBatch"/>：控制贴图 + Texture2DArray + 共享材质，可被 SRP Batcher 合批；
        ///   不支持
        ///     → <see cref="MapCell"/>：老实现，逐图层拆网格 + 每层独立材质（draw call 多，但能用）。
        ///   判定只在建块时做一次，整张地图生命周期内只用一种，避免两套实现混装
        ///   （混装意味着共享资产白白占一份显存，且远景批渲染只能覆盖其中一半）。
        ///
        /// 重复调用安全：已经有块时直接返回。
        /// </summary>
        public void CreateCells()
        {
            if (map == null || map.mapData == null) return;
            if (terrainCells != null && terrainCells.Length > 0) return;

            int wCount = map.mapData.vertex_width / cellSize;
            int hCount = map.mapData.vertex_height / cellSize;
            if (wCount <= 0 || hCount <= 0) return;

            terrainCells = new IMapCell[wCount * hCount];

            // 设备能力判定：决定整张地图用哪套块实现（见方法注释）
            bool useSharedAsset = !forceLegacyCells && MapCellTerrainAsset.IsSupported();
            usingSharedAssetCells = useSharedAsset;
            Log.Info(useSharedAsset
                ? "地形块实现：MapCellBatch（设备支持 2D 纹理数组，共享材质合批）"
                : "地形块实现：MapCell 老实现（设备不支持 2D 纹理数组，已回退）", Log.LogType.World);

            for (int y = 0; y < hCount; y++)
            {
                for (int x = 0; x < wCount; x++)
                {
                    IMapCell cell = useSharedAsset
                        ? (IMapCell)new MapCellBatch(map, x * cellSize, y * cellSize, cellSize, cellSize)
                        : new MapCell(map, x * cellSize, y * cellSize, cellSize, cellSize);
                    // 重载地图 / 回退重建时，LOD 层档位可能仍是远处的设置，新块要直接沿用
                    cell.SetNoOutLineLayer(noOutLineState);
                    terrainCells[y * wCount + x] = cell;
                    map.AddStatic(cell);
                }
            }

            // 只有共享资产实现需要烘焙（控制贴图 / TexArray / 共享材质），块 Init 时取材质要用
            if (useSharedAsset)
                EnsureTerrainAsset();
        }

        internal override void OnSave(BinaryWriter writer)
        {
            writer.Write(cellSize);
        }
        // 必须在layer后面
        internal override void OnLoad(int versionCode, BinaryReader reader)
        {
            cellSize = reader.ReadInt32();
            Rebuild();
        }

        public override void Clear()
        {
            base.Clear();
            if (editPatch)
            {
                if (Application.isPlaying) GameObject.Destroy(editPatch);
                else GameObject.DestroyImmediate(editPatch);
            }
            editPatch = null;
            uploadPending = null;
            deferredHeight.Clear();

            // 队列里可能还持有即将销毁的块，先清掉；目标档位复位为平台默认值
            lodRebuildQueue.Clear();
            targetLod = PlatformDefaultLod;

            // 远景接管状态复位（块渲染开关恢复 true，供下一张地图使用）
            SetBatchRender(false);
            batchRenderer.Release();

            // 共享资产与地图同生命周期：卸载时释放（TexArray / 控制贴图 / 共享材质）
            if (terrainAsset != null)
            {
                terrainAsset.Dispose();
                terrainAsset = null;
            }

            if (terrainCells == null)
            {
                SyncCellRenderFlag();
                return;
            }
            for (int i = 0; i < terrainCells.Length; i++)
            {
                IMapCell cell = terrainCells[i];
                if (cell == null) continue;
                map.Remove(cell);
                cell.Clear();
            }
            terrainCells = null;
            usingSharedAssetCells = false;
            frameUpdateCells.Clear();
            // 地图重建：过渡状态与构建队列全部作废（块对象已经不存在了）
            ClearMeshBuildQueue();
            batchShutdownPending = false;
            batchShutdownWait = 0f;

            // 【必须复位】上面的 SetBatchRender(false) 在"上一局处于远景"时会把
            // batchShutdownPending 置 true 并据此把 MapCell.TerrainRenderEnabled 算成 false；
            // 该字段是静态的，不清回来的话下一张地图的块从第一帧起就不渲染，
            // 而新实例的 batchRenderActive 又是 false，SetBatchRender(false) 只会早退 ——
            // 地形会整片消失（背景暗时看起来就是"全黑"）。
            SyncCellRenderFlag();
        }

        public override void UpdateRender()
        {

        }

        /// <summary>
        /// 季节切换：把全图共享资产里的地表贴图数组按新季节重灌。
        ///
        /// 【为什么必须在这里】季节切换的唯一入口是 MapRender.curSeason 的 setter
        /// （MapRender.cs:326-334），它只广播 onSeasonChange，各子系统由中间基类
        /// MapProperty.Init（MapProperty.cs:31-33）订阅。旧管线靠 MapLayer.UpdateRender
        /// （MapLayer.cs:542-550）逐层换材质 _BaseMap 就能切季；新管线把全部图层烘进
        /// 一张 Texture2DArray（烘焙时锁定当前季节），不重灌就会永远停在开局季节。
        ///
        /// 底图 _BaseTex 不归这里管：MapBaseColor.UpdateRender（MapBaseColor.cs:214-217）
        /// 自己会按季节切全局底图，两处都写反而会互相覆盖。
        /// </summary>
        /// <param name="season">季节索引 0~3（Autumn / Spring / Summer / Winter）</param>
        public override void OnSeasonChange(int season)
        {
            // 基类只做 curSeason 同步 + UpdateRender（本类为空）
            base.OnSeasonChange(season);

            if (terrainAsset != null)
                terrainAsset.RefreshSeason(season);
        }

        Texture2D editPatch;
        Texture2D uploadPending;

        // 常规笔触跨一个块角时会同时触及四块。跨出笔触范围后逐帧结算，抬手最多补这四块。
        const int HeightBatchLimit = 4;
        readonly System.Collections.Generic.List<(int index, RectInt bounds)> deferredHeight =
            new System.Collections.Generic.List<(int, RectInt)>(HeightBatchLimit);
        internal bool HasDeferredHeight => deferredHeight.Count != 0;

        void QueueHeight(int index, RectInt bounds)
        {
            for (int i = 0; i < deferredHeight.Count; i++)
            {
                var prior = deferredHeight[i];
                if (prior.index != index) continue;
                bounds.SetMinMax(Vector2Int.Min(prior.bounds.min, bounds.min), Vector2Int.Max(prior.bounds.max, bounds.max));
                deferredHeight.RemoveAt(i);
                break;
            }
            if (deferredHeight.Count == HeightBatchLimit) CommitHeight(0);
            deferredHeight.Add((index, bounds));
        }

        void CommitHeight(int slot)
        {
            var patch = deferredHeight[slot];
            deferredHeight.RemoveAt(slot);
            if (terrainCells[patch.index] is MapCellBatch batch) batch.RefreshHeightCollider(patch.bounds);
        }

        internal void FlushHeightColliders(System.Collections.Generic.HashSet<int> current = null)
        {
            if (current == null)
            {
                while (HasDeferredHeight) CommitHeight(deferredHeight.Count - 1);
                return;
            }
            for (int i = 0; i < deferredHeight.Count; i++)
            {
                if (current.Contains(deferredHeight[i].index)) continue;
                CommitHeight(i);
                break;
            }
        }

        internal void RefreshScale(int layer)
        {
            terrainAsset?.RefreshScale(layer);
        }

        internal void RefreshLayers(int first, int count)
        {
            if (usingSharedAssetCells)
            {
                if (terrainAsset == null) RebuildTerrainAsset();
                else terrainAsset.RefreshLayers(map.mapLayer.layerDatas, map.curSeason, first, count);
            }
            else
            {
                foreach (var cell in frameUpdateCells)
                    if (cell is MapCell legacy) legacy.RefreshEditedMesh();
            }
        }

        // 近景网格、远景 R8 高度/水位、共享材质的图层索引共用地图顶点数据。
        // 仅把受影响的那一个通道、那一个块传给 GPU。整图 Apply 只用于设备不支持局部复制时。
        internal void RefreshEditCell(int index, EditType type, RectInt bounds, bool dragging = false)
        {
            if (terrainCells == null || index < 0 || index >= terrainCells.Length) return;
            var cell = terrainCells[index];
            if (cell is MapCell legacy)
            {
                legacy.RefreshEditedMesh();
                return;
            }
            if (!(cell is MapCellBatch batch)) return;
            if (terrainAsset != null)
            {
                UploadEditedRegion(type, bounds.x, bounds.y, bounds.width, bounds.height, true);
                if (type == EditType.Water) batchRenderer.RefreshWater(index, cell);
                if (type == EditType.Texture) return;
            }
            bool defer = dragging && type == EditType.Height && batch.HasMesh();
            batch.RefreshEditedMesh(type, bounds, defer);
            if (defer) QueueHeight(index, bounds);
        }

        internal void FlushEdits()
        {
            if (uploadPending) uploadPending.Apply(false, false);
            uploadPending = null;
        }

        void UploadEditedRegion(EditType type, int x, int y, int w, int h, bool patch)
        {
            Texture2D target = type == EditType.Texture ? terrainAsset.ControlTex :
                type == EditType.Water ? terrainAsset.WaterHeightTex : terrainAsset.HeightTex;
            if (!target) return;
            w = Mathf.Min(w, target.width - x);
            h = Mathf.Min(h, target.height - y);
            if (w <= 0 || h <= 0) return;
            patch &= (SystemInfo.copyTextureSupport & UnityEngine.Rendering.CopyTextureSupport.Basic) != 0;
            if (patch && (!editPatch || editPatch.width < w || editPatch.height < h))
            {
                if (editPatch) GameObject.Destroy(editPatch);
                editPatch = new Texture2D(cellSize + 1, cellSize + 1, TextureFormat.R8, false, true);
            }
            Texture2D source = patch ? editPatch : target;
            var raw = source.GetRawTextureData<byte>();
            int stride = source.width;
            int offset = patch ? 0 : x + y * stride;
            var data = map.mapData.vertexDatas;
            for (int i = 0; i < w; i++)
            {
                var column = data[x + i];
                for (int j = 0; j < h; j++)
                    raw[offset + j * stride + i] = Tools.UndoRedo.TerrainEditCommand.Value(ref column[y + j], type);
            }
            if (patch)
            {
                editPatch.Apply(false, false);
                Graphics.CopyTexture(editPatch, 0, 0, 0, 0, w, h, target, 0, 0, x, y);
            }
            else uploadPending = target;
        }

        internal void RefreshAllHeights(bool allChannels = false)
        {
            deferredHeight.Clear();
            if (terrainAsset != null)
            {
                UploadEditedRegion(EditType.Height, 0, 0, terrainAsset.VertexWidth, terrainAsset.VertexHeight, false);
                FlushEdits();
            }
            // 未建网格的块重新进入视野时从最新顶点数据构建。
            foreach (var cell in frameUpdateCells)
            {
                if (cell is MapCellBatch batch)
                {
                    if (allChannels) batch.RefreshEditedMesh();
                    else batch.RefreshEditedMesh(EditType.Height, new RectInt(batch.startCoords, batch.quadBounds + Vector2Int.one));
                }
                else if (cell is MapCell legacy) legacy.RefreshEditedMesh();
            }
        }

        public void Rebuild()
        {
            // 运行时 terrainCells 为空数组（旧地形不创建），Clear 之后还可能为 null，两种都要挡住
            if (terrainCells == null) return;
            if (MapEditor.IsEditOn)
            {
                // 批量导入高度、图层或水域时，离屏网格可能尚未创建；远景贴图仍必须覆盖整张地图。
                if (terrainAsset != null)
                {
                    int w = terrainAsset.VertexWidth, h = terrainAsset.VertexHeight;
                    UploadEditedRegion(EditType.Texture, 0, 0, w, h, false);
                    FlushEdits();
                    UploadEditedRegion(EditType.Water, 0, 0, w, h, false);
                    FlushEdits();
                    for (int i = 0; i < terrainCells.Length; i++)
                        if (terrainCells[i] != null) batchRenderer.RefreshWater(i, terrainCells[i]);
                }
                RefreshAllHeights(true);
                return;
            }

            for (int i = 0; i < terrainCells.Length; i++)
            {
                IMapCell cell = terrainCells[i];
                if (cell == null) continue;

                //if (!MapEditor.IsEditOn)
                //{
                //    cell.Init();
                //    //cell.PrepareDatas();
                //    //duration = Time.realtimeSinceStartup - start;
                //    //Debug.LogError($"cell.Init, PrepareDatas耗时：{duration:F4}秒");
                //    //start = Time.realtimeSinceStartup;

                //    Vector2Int startCoords = cell.startCoords;
                //    Vector2Int quadBounds = cell.quadBounds;
                //    Vector3 position = cell.position;
                //    Vector2 MapUVPiece = map.mapData.MapUVPiece;
                //    int vertex_x_max = map.mapData.vertex_x_max;
                //    int vertex_y_max = map.mapData.vertex_y_max;
                //    int maxLayer = map.mapLayer.layerDatas.Length;
                //    int lodL = 1 << lod;
                //    int quadSize = map.mapData.quadSize;

                //    int cell_vertex_x_max = quadBounds.x + 1;
                //    int cell_vertex_y_max = quadBounds.y + 1;
                //    int cellmaxCount = cell_vertex_x_max * cell_vertex_y_max;

                //    for (int j = 0; j < maxLayer; j++)
                //    {
                //        int layer = j;
                //        bool layerIsWater = (layer == (maxLayer - 1));

                //        NativeArray<Vector3> vertexCache = new NativeArray<Vector3>(cellmaxCount, Allocator.Persistent);
                //        NativeArray<Color> colorCache = new NativeArray<Color>(cellmaxCount, Allocator.Persistent);
                //        NativeArray<int> triangleCache = new NativeArray<int>(cellmaxCount * 6, Allocator.Persistent);
                //        NativeArray<Vector2> uvCache = new NativeArray<Vector2>(cellmaxCount, Allocator.Persistent);
                //        NativeArray<Vector3> normalCache = new NativeArray<Vector3>(cellmaxCount, Allocator.Persistent);
                //        NativeArray<int> xIndexCache = new NativeArray<int>(2, Allocator.Persistent);
                //        NativeArray<int> yIndexCache = new NativeArray<int>(cell_vertex_y_max, Allocator.Persistent);
                //        NativeArray<bool> diffyIndexCache = new NativeArray<bool>(cell_vertex_y_max, Allocator.Persistent);
                //        NativeArray<int> cacheIndexs = new NativeArray<int>(5, Allocator.Persistent);

                //        var job = new LayerJob
                //        {
                //            vertexCache = vertexCache,
                //            colorCache = colorCache,
                //            triangleCache = triangleCache,
                //            uvCache = uvCache,
                //            normalCache = normalCache,
                //            xIndexCache = xIndexCache,
                //            yIndexCache = yIndexCache,
                //            diffyIndexCache = diffyIndexCache,
                //            layer = layer,
                //            lodL = lodL,
                //            maxLayer = maxLayer,
                //            layerIsWater = layerIsWater,
                //            vertexMap = map.mapData.vertexMap,
                //            startCoords = startCoords,
                //            quadBounds = quadBounds,
                //            position = position,
                //            MapUVPiece = MapUVPiece,
                //            vertex_x_max = vertex_x_max,
                //            vertex_y_max = vertex_y_max,
                //            quadSize = quadSize,
                //            cacheIndexs = cacheIndexs,
                //        };
                //        job.Schedule().Complete();

                //        Mesh mesh = cell.mesh[layer];

                //        mesh.SetVertices(vertexCache.ToArray(), 0, cacheIndexs[1], LayerMeshData.Flags);
                //        mesh.SetUVs(0, uvCache.ToArray(), 0, cacheIndexs[3], LayerMeshData.Flags);
                //        mesh.SetColors(colorCache.ToArray(), 0, cacheIndexs[4], LayerMeshData.Flags);
                //        mesh.SetNormals(normalCache.ToArray(), 0, cacheIndexs[2], LayerMeshData.Flags);
                //        mesh.SetTriangles(triangleCache.ToArray(), 0, cacheIndexs[0], 0, true);
                //        mesh.RecalculateBounds();

                //        if (cell.meshCollider[layer] == null)
                //        {
                //            MeshCollider co = cell.meshRenderer[layer].gameObject.AddComponent<MeshCollider>();
                //            co.sharedMesh = cell.mesh[layer];
                //            cell.meshCollider[layer] = co;
                //        }
                //        else
                //        {
                //            cell.meshCollider[layer].sharedMesh = cell.mesh[layer];
                //        }


                //        if (!cell.meshRenderer[layer].enabled)
                //            cell.meshRenderer[layer].enabled = cell.visible;

                //        vertexCache.Dispose();
                //        colorCache.Dispose();
                //        triangleCache.Dispose();
                //        uvCache.Dispose();
                //        normalCache.Dispose();
                //        xIndexCache.Dispose();
                //        yIndexCache.Dispose();
                //        diffyIndexCache.Dispose();

                //    }

                //    cell.threadBeginLayer = cell.mesh.Length;

                //}
                //else
                //{
                    if (cell.IsValid())
                    {
                        cell.PrepareDatas();
                    }
                //}
            }

            //duration = Time.realtimeSinceStartup - start;
            //Debug.LogError($"Schedule耗时：{duration:F4}秒");
        }



        /// <summary>
        /// 离开视野后网格再保留多久才释放（秒）。
        /// 留一段迟滞，避免镜头来回平移时反复重建（单块重建实测约 32ms）。
        /// 设为 &lt;= 0 可关闭空闲卸载。
        /// </summary>
        public float meshUnloadDelay = 6f;

        /// <summary>
        /// 逐帧需要处理的块的**工作集**：刚进入视野 / 正在后台分层构建 / 已离开视野但等待空闲卸载的块。
        ///
        /// 旧实现每帧遍历全部 <see cref="terrainCells"/>（大地图可达数千块），而其中绝大多数
        /// 既不可见也没有网格、逐帧什么都不做。改成只遍历工作集后，每帧遍历量从"全图块数"
        /// 降到"当前视野 + 待卸载块数"，且不改变任何语义：
        ///   · 变可见由 <see cref="MapCell.visible"/> setter 登记（见 <see cref="AddFrameUpdateCell"/>）；
        ///   · 网格被回收或块被清理时解登记（<see cref="RemoveFrameUpdateCell"/>）。
        /// </summary>
        readonly System.Collections.Generic.List<IMapCell> frameUpdateCells = new System.Collections.Generic.List<IMapCell>();

        /// <summary>把一个块登记进逐帧工作集（重复登记会被忽略）。</summary>
        internal void AddFrameUpdateCell(IMapCell cell)
        {
            if (cell == null || cell.inFrameUpdateList)
                return;

            cell.inFrameUpdateList = true;
            frameUpdateCells.Add(cell);
        }

        /// <summary>把一个块移出逐帧工作集（惰性移除：仅解标记，实际条目在下次遍历时顺带剔除）。</summary>
        internal void RemoveFrameUpdateCell(IMapCell cell)
        {
            if (cell == null)
                return;

            cell.inFrameUpdateList = false;
        }

        // ───────────────────────────── 远距离 LOD ─────────────────────────────

        /// <summary>
        /// 平台默认精度档位，必须与 <see cref="MapCell.lod"/> 的初始值一致。
        /// 移动端本来就是隔点采样（1），近景回档时要回到 1 而不是 0，否则等于凭空提高精度、掉帧。
        /// </summary>
        public static int PlatformDefaultLod
        {
            get
            {
#if UNITY_ANDROID || UNITY_IPHONE
                return 1;
#else
                return 0;
#endif
            }
        }

        /// <summary>
        /// 当前目标精度档位（0 = 原始，1 = 隔点，2 = 隔三点）。
        /// 由 <see cref="MapRenderLod"/> 在相机距离翻转时设置，块级精度按此重建。
        /// </summary>
        int targetLod = PlatformDefaultLod;

        /// <summary>
        /// 等待按新精度重建的块队列。
        /// 重建一块要重跑该块所有图层的顶点构建（实测单块数十毫秒级），
        /// 相机拉远时可见块可能有上百个，一次性全重建会直接卡住主线程，所以排队分摊到多帧。
        /// </summary>
        readonly System.Collections.Generic.Queue<IMapCell> lodRebuildQueue
            = new System.Collections.Generic.Queue<IMapCell>();

        /// <summary>每帧最多重建多少块。取小值换平滑，取大值换降级完成速度。</summary>
        public int lodRebuildPerFrame = 4;

        /// <summary>
        /// 当前目标精度档位（只读）。
        /// <see cref="MapCell.Init"/> 建块时直接采用它，否则"降级之后才进入视野的块"仍会是全精度，
        /// 远景下的顶点削减会随时间慢慢失效。
        /// </summary>
        public int TargetLod { get { return targetLod; } }

        /// <summary>
        /// 设置地形精度档位（远处降精度）。只影响"已经建过网格的块"的重建节奏；
        /// 还没建过网格的块会在下次 Init 时直接按新档位构建，不额外花代价。
        /// </summary>
        /// <param name="lod">0 = 原始，1 = 隔点，2 = 隔三点</param>
        public void SetCellLod(int lod)
        {
            lod = Math.Max(0, Math.Min(lod, MaxLod));
            if (targetLod == lod)
                return;

            targetLod = lod;

            if (terrainCells == null)
                return;

            // 【缺陷②修复】入队前清空旧队列：反复推拉相机时旧档位的残余重建毫无意义，
            // 新档位一次下发全量即可；同时跳过"已经在目标档位"的块做去重。
            lodRebuildQueue.Clear();
            for (int i = 0; i < terrainCells.Length; i++)
            {
                IMapCell cell = terrainCells[i];
                if (cell == null)
                    continue;

                // 没网格的块 SetLod 只会记 pending 标记（等它可见后补建），不入队；
                // 已在目标档位的块无需重建（去重，避免反复推拉积压）
                if (!cell.HasMesh() || cell.lod == lod)
                    continue;

                lodRebuildQueue.Enqueue(cell);
            }
        }

        /// <summary>当前描边层档位。重载地图 / 回退重建时用它初始化新建的块。</summary>
        bool noOutLineState;

        /// <summary>
        /// 统一切换地形块的描边层档位（远距离时让 URP 的描边 Feature 直接跳过地形）。
        /// 只在 LOD 翻转时调用一次，全图遍历的开销可以接受。
        /// </summary>
        /// <param name="noOutline">true 切到 MapNoOutLine 层</param>
        public void SetNoOutLineLayer(bool noOutline)
        {
            noOutLineState = noOutline;

            if (terrainCells == null)
                return;

            for (int i = 0; i < terrainCells.Length; i++)
            {
                IMapCell cell = terrainCells[i];
                if (cell == null)
                    continue;

                cell.SetNoOutLineLayer(noOutline);
            }
        }

        /// <summary>消费 LOD 重建队列（每帧限量）</summary>
        void ProcessLodRebuild()
        {
            if (lodRebuildQueue.Count == 0)
                return;

            int budget = lodRebuildPerFrame > 0 ? lodRebuildPerFrame : 1;
            while (budget > 0 && lodRebuildQueue.Count > 0)
            {
                budget--;

                IMapCell cell = lodRebuildQueue.Dequeue();
                if (cell == null)
                    continue;

                // 不可见的块在 SetLod 里只会更新字段（不重建），等它再次进入视野时按新档位构建
                cell.SetLod(targetLod);
            }
        }

        public override void Update()
        {
            if (terrainCells == null) return;

            // 远景 Instanced 批渲染：激活时每帧提交全图可见块（块 MeshRenderer 已关闭）。
            // 【过渡期也要提交】batchShutdownPending 期间批渲染是唯一的"地形占位"，
            // 停了就会出现几帧空洞 —— 那正是要消除的黑屏跳跃。
            if ((batchRenderActive || batchShutdownPending) && terrainAsset != null && map != null &&
                map.mapCamera != null && map.mapCamera.camera != null)
            {
                batchRenderer.Render(map.mapCamera.camera, map.mapCamera.cur_distance,
                    noOutLineState ? MapLayers.MapNoOutLine : MapLayers.Map);
            }

            // 远距离降精度：按帧预算把已建好网格的块重建为低精度
            ProcessLodRebuild();

            // 近景过渡：分帧建节点 → 全部就绪后一次性切回块渲染（见 ProcessMeshBuild / TryFinishBatchShutdown）
            if (batchShutdownPending)
            {
                batchShutdownWait += Time.deltaTime;
                ProcessMeshBuild();
                TryFinishBatchShutdown();
            }

            float dt = Time.deltaTime;
            bool allowUnload = meshUnloadDelay > 0f;

            // 编辑器的块同样由 MapModels 根据视野登记。手机平移后尽早释放离屏网格。
            float unloadAfter = MapEditor.IsEditOn && MapEditor.TouchMode
                ? Mathf.Min(meshUnloadDelay, 1.5f) : meshUnloadDelay;

            // 从后往前遍历：解登记（含被清理）的块就地剔除，尾部删除接近 O(1)
            for (int i = frameUpdateCells.Count - 1; i >= 0; i--)
            {
                IMapCell cell = frameUpdateCells[i];
                if (cell == null || !cell.inFrameUpdateList)
                {
                    frameUpdateCells.RemoveAt(i);
                    continue;
                }

                cell.Update();

                // 既不可见、又没网格、也没在加载：本块已无事可做，解登记避免长期滞留在工作集里
                // （相机快速平移时，块可能在"登记变可见"与"真正 Init"之间又被置回不可见）。
                if (!cell.visible && !cell.IsInThreadLoad() && !cell.HasMesh())
                {
                    cell.inFrameUpdateList = false;
                    frameUpdateCells.RemoveAt(i);
                    continue;
                }

                if (!allowUnload) continue;

                // 可见 / 正在后台分层构建的块不动
                if (cell.visible || cell.IsInThreadLoad())
                {
                    cell.idleTime = 0f;
                    continue;
                }
                if (!cell.HasMesh()) continue;

                cell.idleTime += dt;
                if (cell.idleTime >= unloadAfter)
                {
                    cell.ReleaseMesh();
                    // 回收会清除登记标志。现在就移除条目，避免同帧重新入镜时登记两份。
                    if (!cell.inFrameUpdateList) frameUpdateCells.RemoveAt(i);
                }
            }
        }

        // 拖动中的碰撞网格可能尚未烘焙，远景也可能根本没有网格。沿射线穿过的格子逐一检查
        // 与 BuildTerrainMesh / BuildWaterMesh 相同的两片三角形，取地表或水面更近的那个交点。
        public bool TryGetMapHit(Ray ray, out Vector3 point)
        {
            point = default;
            var data = map?.mapData;
            if (data?.vertexDatas == null || data.quadSize <= 0 || data.vertex_width <= 0 || data.vertex_height <= 0)
                return false;

            // 顶点 x 沿世界 Z、顶点 y 沿世界 X。水平坐标换算成格，参数 t 仍为世界距离。
            var origin = ray.origin;
            var direction = ray.direction;
            double q = data.quadSize;
            double ox = origin.z / q, oy = origin.x / q, dx = direction.z / q, dy = direction.x / q;
            double enter = 0, exit = 12000;
            if (!ClipAxis(ox, dx, data.vertex_width, ref enter, ref exit)
                || !ClipAxis(oy, dy, data.vertex_height, ref enter, ref exit)
                || !ClipAxis(origin.y, direction.y, 127.5, ref enter, ref exit)) return false;

            int x = Mathf.Clamp((int)(ox + dx * enter), 0, data.vertex_width - 1);
            int y = Mathf.Clamp((int)(oy + dy * enter), 0, data.vertex_height - 1);
            int sx = dx > 0 ? 1 : -1, sy = dy > 0 ? 1 : -1;
            double tx = dx == 0 ? double.PositiveInfinity : (x + (sx > 0 ? 1 : 0) - ox) / dx;
            double ty = dy == 0 ? double.PositiveInfinity : (y + (sy > 0 ? 1 : 0) - oy) / dy;
            double strideX = Math.Abs(1 / dx), strideY = Math.Abs(1 / dy);
            var vertices = data.vertexDatas;
            while (x >= 0 && x < data.vertex_width && y >= 0 && y < data.vertex_height)
            {
                double end = Math.Min(exit, Math.Min(tx, ty));
                double nearest = double.PositiveInfinity;
                var a = vertices[x][y];
                var b = vertices[x + 1][y];
                var c = vertices[x + 1][y + 1];
                var d = vertices[x][y + 1];
                CheckQuad(a.height * .5, b.height * .5, c.height * .5, d.height * .5);
                if ((a.water | b.water | c.water | d.water) != 0)
                    CheckQuad(data.VertexWaterPosition(a, x, y).y, data.VertexWaterPosition(b, x + 1, y).y,
                        data.VertexWaterPosition(c, x + 1, y + 1).y, data.VertexWaterPosition(d, x, y + 1).y);

                if (nearest < double.PositiveInfinity)
                {
                    point = ray.GetPoint((float)nearest);
                    return true;
                }
                if (end >= exit) break;
                enter = end;
                if (tx <= end) { x += sx; tx += strideX; }
                if (ty <= end) { y += sy; ty += strideY; }

                void CheckQuad(double h00, double h10, double h11, double h01)
                {
                    CheckTriangle(h00, h10 - h00, h11 - h10, true);
                    CheckTriangle(h00, h11 - h01, h01 - h00, false);
                }

                void CheckTriangle(double height, double slopeX, double slopeY, bool lower)
                {
                    double speed = direction.y - slopeX * dx - slopeY * dy;
                    if (speed >= 0) return;
                    double t = (height - origin.y + slopeX * (ox - x) + slopeY * (oy - y)) / speed;
                    const double epsilon = 1e-7;
                    if (t < enter - epsilon || t > end + epsilon || t >= nearest) return;
                    double diagonal = (ox - x) - (oy - y) + (dx - dy) * t;
                    if (lower ? diagonal >= -epsilon : diagonal <= epsilon) nearest = Math.Max(0, t);
                }
            }
            return false;
        }

        static bool ClipAxis(double origin, double direction, double extent, ref double enter, ref double exit)
        {
            if (direction == 0) return origin >= 0 && origin <= extent;
            double first = -origin / direction, last = (extent - origin) / direction;
            enter = Math.Max(enter, Math.Min(first, last));
            exit = Math.Min(exit, Math.Max(first, last));
            return enter <= exit;
        }

        public override void UpdateImmediate()
        {
            // 运行时没有旧地形块，这里直接返回（编辑器态才有块需要强制可见并构建）
            if (terrainCells == null) return;

            for (int i = 0; i < terrainCells.Length; i++)
            {
                IMapCell cell = terrainCells[i];
                if (cell == null) continue;
                cell.visible = true;
                cell.PrepareDatas();
            }
        }
    }


    //[BurstCompile]
    //public struct LayerJob : IJob
    //{
    //    public NativeArray<MapData.VertexData> vertexMap;

    //    public NativeArray<Vector3> vertexCache;
    //    public NativeArray<Color> colorCache;
    //    public NativeArray<int> triangleCache;
    //    public NativeArray<Vector2> uvCache;
    //    public NativeArray<Vector3> normalCache;

    //    public NativeArray<int> xIndexCache;
    //    public NativeArray<int> yIndexCache;
    //    public NativeArray<bool> diffyIndexCache;

    //    public NativeArray<int> cacheIndexs;

    //    public readonly static Vector2Int[] NeighborVertex = new Vector2Int[] {
    //        new Vector2Int(1, 0),
    //        new Vector2Int(1, 1),
    //        new Vector2Int(0, 1),
    //        new Vector2Int(-1, 0),
    //        new Vector2Int(-1, -1),
    //        new Vector2Int(0, -1),
    //    };

    //    public int layer;
    //    public int lodL;
    //    public int maxLayer;
    //    public bool layerIsWater;
    //    public Vector2Int startCoords;
    //    public Vector2Int quadBounds;
    //    public Vector3 position;
    //    public Vector2 MapUVPiece;
    //    public int vertex_x_max;
    //    public int vertex_y_max;
    //    public int quadSize;

    //    static readonly Color color_white = Color.white;
    //    static readonly Color color_black = new Color(0, 0, 0, 0);
    //    public int triangleCacheIndex;
    //    public int vertexCacheIndex;
    //    public int normalCacheIndex;
    //    public int uvCacheIndex;
    //    public int colorCacheIndex;

    //    public Vector2 VertexUV(MapData.VertexData data, int x, int y)
    //    {
    //        return new Vector2(x * MapUVPiece.x, y * MapUVPiece.y);
    //    }
    //    public Vector3 VertexPosition(MapData.VertexData data, int x, int y)
    //    {
    //        return new Vector3(y * quadSize, data.height * 0.5f, x * quadSize);
    //    }
    //    public Vector3 VertexWaterPosition(MapData.VertexData data, int x, int y)
    //    {
    //        if (data.water == 0)
    //        {
    //            int lx = x - 1;
    //            if (lx > 0)
    //            {
    //                MapData.VertexData d = vertexMap[lx + vertex_x_max * y];
    //                if (d.water > 0)
    //                {
    //                    return new Vector3(y * quadSize, d.water * 0.5f, x * quadSize);
    //                }
    //            }
    //            int uy = y - 1;
    //            if (uy > 0)
    //            {
    //                MapData.VertexData d = vertexMap[x + vertex_x_max * uy];
    //                if (d.water > 0)
    //                {
    //                    return new Vector3(y * quadSize, d.water * 0.5f, x * quadSize);
    //                }

    //                if (lx > 0)
    //                {
    //                    d = vertexMap[lx + vertex_x_max * uy];
    //                    if (d.water > 0)
    //                    {
    //                        return new Vector3(y * quadSize, d.water * 0.5f, x * quadSize);
    //                    }
    //                }

    //            }
    //            int rx = x + 1;
    //            if (rx < vertex_x_max)
    //            {
    //                MapData.VertexData d = vertexMap[rx + vertex_x_max * y];
    //                if (d.water > 0)
    //                {
    //                    return new Vector3(y * quadSize, d.water * 0.5f, x * quadSize);
    //                }

    //                if (uy > 0)
    //                {
    //                    d = vertexMap[rx + vertex_x_max * uy];
    //                    if (d.water > 0)
    //                    {
    //                        return new Vector3(y * quadSize, d.water * 0.5f, x * quadSize);
    //                    }
    //                }
    //            }
    //            int dy = y + 1;
    //            if (dy < vertex_y_max)
    //            {
    //                MapData.VertexData d = vertexMap[x + vertex_x_max * dy];
    //                if (d.water > 0)
    //                {
    //                    return new Vector3(y * quadSize, d.water * 0.5f, x * quadSize);
    //                }

    //                if (rx < vertex_x_max)
    //                {
    //                    d = vertexMap[rx + vertex_x_max * dy];
    //                    if (d.water > 0)
    //                    {
    //                        return new Vector3(y * quadSize, d.water * 0.5f, x * quadSize);
    //                    }
    //                }

    //                if (lx > 0)
    //                {
    //                    d = vertexMap[lx + vertex_x_max * dy];
    //                    if (d.water > 0)
    //                    {
    //                        return new Vector3(y * quadSize, d.water * 0.5f, x * quadSize);
    //                    }
    //                }
    //            }
    //        }
    //        return new Vector3(y * quadSize, data.water * 0.5f, x * quadSize);
    //    }
    //    public Vector3 VertexNormal(MapData.VertexData data, int x, int y)
    //    {
    //        Vector3 vdPos = VertexPosition(data, x, y);
    //        Vector3 normal = Vector3.zero;

    //        for (int z = 0; z < 6; z++)
    //        {
    //            int next = z + 1;
    //            if (next == 6)
    //                next = 0;

    //            Vector2Int neighbor_z = NeighborVertex[z];
    //            int neighbor_z_x = neighbor_z.x + x;
    //            int neighbor_z_y = neighbor_z.y + y;
    //            Vector2Int neighbor_next = NeighborVertex[next];
    //            int neighbor_next_x = neighbor_next.x + x;
    //            int neighbor_next_y = neighbor_next.y + y;

    //            if (neighbor_z_x >= 0 && neighbor_z_x < vertex_x_max && neighbor_z_y >= 0 && neighbor_z_y < vertex_y_max &&
    //                neighbor_next_x >= 0 && neighbor_next_x < vertex_x_max && neighbor_next_y >= 0 && neighbor_next_y < vertex_y_max)
    //            {
    //                MapData.VertexData n_z = vertexMap[neighbor_z_x + vertex_x_max * neighbor_z_y];
    //                Vector3 pos_z = VertexPosition(n_z, neighbor_z_x, neighbor_z_y);

    //                MapData.VertexData n_next = vertexMap[neighbor_next_x + vertex_x_max * neighbor_next_y];
    //                Vector3 pos_n_next = VertexPosition(n_next, neighbor_next_x, neighbor_next_y);

    //                normal += Vector3.Cross(pos_z - vdPos, pos_n_next - vdPos);
    //            }
    //        }
    //        normal.Normalize();
    //        return normal;
    //    }

    //    void AddVertex(ref MapData.VertexData vtex, int x, int y, int layer, int lowestLayer, bool layerIsWater)
    //    {
    //        // color
    //        if (vtex.textureIndex == layer || layer == lowestLayer || (layerIsWater && vtex.water > 0))
    //        {
    //            colorCache[cacheIndexs[colorCacheIndex]++] = (color_white);
    //        }
    //        else
    //        {
    //            colorCache[cacheIndexs[colorCacheIndex]++] = (color_black);
    //        }
    //        uvCache[cacheIndexs[uvCacheIndex]++] = (VertexUV(vtex, x, y));

    //        if (layerIsWater)
    //        {
    //            vertexCache[cacheIndexs[vertexCacheIndex]++] = (VertexWaterPosition(vtex, x, y) - position);
    //            normalCache[cacheIndexs[normalCacheIndex]++] = (Vector3.up);

    //        }
    //        else
    //        {
    //            vertexCache[cacheIndexs[vertexCacheIndex]++] = (VertexPosition(vtex, x, y) - position);
    //            normalCache[cacheIndexs[normalCacheIndex]++] = (VertexNormal(vtex, x, y));
    //        }
    //    }

    //    public void Execute()
    //    {
    //        triangleCacheIndex = 0;
    //        vertexCacheIndex = 1;
    //        normalCacheIndex = 2;
    //        uvCacheIndex = 3;
    //        colorCacheIndex = 4;

    //        int _vertex_x_max = quadBounds.x + 1;
    //        int _vertex_y_max = quadBounds.y + 1;
    //        int maxCount = _vertex_x_max * _vertex_y_max;

    //        byte bLayer = (byte)layer;
    //        int x_end = startCoords.x + quadBounds.x;
    //        int y_end = startCoords.y + quadBounds.y;
    //        int maxIndex = 0;
    //        for (int x = startCoords.x; x < x_end; x += lodL)
    //        {
    //            xIndexCache[0] = yIndexCache[0];
    //            xIndexCache[1] = 0;

    //            for (int k = 0; k < diffyIndexCache.Length; k++)
    //                diffyIndexCache[k] = false;

    //            for (int y = startCoords.y; y < y_end; y += lodL)
    //            {

    //                int xL = x + lodL;
    //                int yL = y + lodL;
    //                MapData.VertexData start0 = vertexMap[x + vertex_x_max * y];
    //                MapData.VertexData start1 = vertexMap[xL + vertex_x_max * y];
    //                MapData.VertexData start2 = vertexMap[xL + vertex_x_max * yL];
    //                MapData.VertexData start3 = vertexMap[x + vertex_x_max * yL];

    //                int normalY = y - startCoords.y;

    //                if ((!layerIsWater && start0.textureIndex != bLayer && start1.textureIndex != bLayer && start2.textureIndex != bLayer && start3.textureIndex != bLayer) ||
    //                    (layerIsWater && start0.water == 0 && start1.water == 0 && start2.water == 0 && start3.water == 0))
    //                {
    //                    xIndexCache[0] = 0;
    //                    xIndexCache[1] = 0;
    //                    continue;
    //                }

    //                int lowestLayer = layerIsWater ? 0 : Math.Min(Math.Min(Math.Min(start0.textureIndex, start1.textureIndex), start2.textureIndex), start3.textureIndex);

    //                int index0 = xIndexCache[0];
    //                if (index0 == 0)
    //                {
    //                    index0 = yIndexCache[normalY];
    //                    if (index0 == 0)
    //                    {
    //                        AddVertex(ref start0, x, y, layer, lowestLayer, layerIsWater);
    //                        index0 = maxIndex++;
    //                    }
    //                    else
    //                    {
    //                        if (lowestLayer == layer)
    //                        {
    //                            colorCache[index0] = color_white;
    //                        }
    //                    }
    //                }
    //                else
    //                {
    //                    if (lowestLayer == layer)
    //                    {
    //                        colorCache[index0] = color_white;
    //                    }
    //                }


    //                int index1 = xIndexCache[1];
    //                if (index1 == 0)
    //                {
    //                    AddVertex(ref start1, xL, y, layer, lowestLayer, layerIsWater);
    //                    index1 = maxIndex++;
    //                }
    //                else
    //                {
    //                    if (lowestLayer == layer)
    //                    {
    //                        colorCache[index1] = color_white;
    //                    }
    //                }

    //                yIndexCache[normalY] = index1;
    //                diffyIndexCache[normalY] = true;
    //                AddVertex(ref start2, xL, yL, layer, lowestLayer, layerIsWater);
    //                int index2 = maxIndex++;
    //                xIndexCache[1] = index2;


    //                int index3 = yIndexCache[normalY + lodL];
    //                if (index3 == 0)
    //                {
    //                    AddVertex(ref start3, x, yL, layer, lowestLayer, layerIsWater);
    //                    index3 = maxIndex++;
    //                }
    //                else
    //                {
    //                    if (lowestLayer == layer)
    //                    {
    //                        colorCache[index3] = color_white;
    //                    }
    //                }

    //                xIndexCache[0] = index3;
    //                yIndexCache[normalY + lodL] = index2;
    //                diffyIndexCache[normalY + lodL] = true;

    //                triangleCache[triangleCacheIndex++] = (index0);
    //                triangleCache[triangleCacheIndex++] = (index2);
    //                triangleCache[triangleCacheIndex++] = (index3);
    //                triangleCache[triangleCacheIndex++] = (index1);
    //                triangleCache[triangleCacheIndex++] = (index2);
    //                triangleCache[triangleCacheIndex++] = (index0);
    //            }

    //            for (int k = 0; k < diffyIndexCache.Length; ++k)
    //            {
    //                if (!diffyIndexCache[k])
    //                    yIndexCache[k] = 0;
    //            }
    //        }
    //    }
    //}

}
