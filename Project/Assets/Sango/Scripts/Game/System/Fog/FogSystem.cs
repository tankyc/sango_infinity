/*
 * 文件名：FogSystem.cs
 * 描述：战争迷雾系统 —— 视野计算、迷雾状态维护与渲染同步
 * 创建日期：2026-12-12
 * 最后修改：2026-12-12
 *
 * 【设计前提】项目原有地图是全图可见的；本文件实现《文明6》式双层迷雾：
 *   · 未探索格：羊皮纸遮罩完全覆盖，看不到地形/建筑/部队；
 *   · 已探索但当前无视野：黑色迷雾，只看得到地形与城池；
 *   · 当前视野覆盖：完全可见。
 * 视野来源取玩家势力（Force.IsPlayer）以及与任一玩家存在有效同盟（非停战）的势力
 * 名下的城池 / 建筑 / 部队；其余 AI 势力不提供玩家视野。
 * AI 势力仍按项目既有约定保持全知（见 AI/StratagemSelector 的既有注释）。
 */

using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json;
using Sango.Render;
using UnityEngine;

namespace Sango.Core
{
    /// <summary>
    /// 单个观察者（本项目固定为"玩家方"）的迷雾状态。
    ///
    /// 【数据结构】每张地格三份数据，索引统一为 <c>x * height + y</c>：
        ///   · <see cref="Explored"/>：已探索位，只增不减，进存档；
    ///   · <see cref="Visible"/>：当前视野位，每次重算清空后重建；
    ///   · <see cref="VisibleRef"/>：该格被几个视野源覆盖，用于部队移动时增量更新。
    ///
    /// 【为什么用引用计数】部队每步只影响"旧位置周围 -1 / 新位置周围 +1"，
    /// 避免每次移动都遍历全图重算；两个视野源重叠时不会因一方离开而误熄灭。
    /// </summary>
    public sealed class FogState
    {
        /// <summary>地图宽度（格数）</summary>
        public int Width { get; private set; }

        /// <summary>地图高度（格数）</summary>
        public int Height { get; private set; }

        /// <summary>已探索位图（持久）</summary>
        public BitArray Explored { get; private set; }

        /// <summary>当前可见位图（易失）</summary>
        public BitArray Visible { get; private set; }

        /// <summary>
        /// 当前可见的软 alpha（0~255，易失）。
        /// 视野半径内为 255，半径外一圈按到视野源中心的连续距离衰减；直接送 shader 做黑雾渐变。
        /// </summary>
        public byte[] SoftVisible { get; private set; }

        /// <summary>每格视野源覆盖计数（易失）</summary>
        int[] visibleRef;

        /// <summary>已探索位是否在本轮被改写（用于增量写回存档）</summary>
        public bool exploredDirty;

        /// <summary>用一个尺寸初始化/重置状态（重开地图或换剧本时调用）。</summary>
        public void Init(int width, int height)
        {
            Width = width;
            Height = height;
            int count = System.Math.Max(0, width) * System.Math.Max(0, height);
            Explored = new BitArray(count);
            Visible = new BitArray(count);
            SoftVisible = new byte[count];
            visibleRef = new int[count];
            exploredDirty = false;
        }

        /// <summary>清空软可见 alpha（每次从视野源重建时调用）。</summary>
        public void ClearSoftVisible()
        {
            if (SoftVisible != null)
                System.Array.Clear(SoftVisible, 0, SoftVisible.Length);
        }

        /// <summary>取同一格上所有视野源的软可见最大值（重叠视野取最亮）。</summary>
        public void SetSoftVisible(int x, int y, byte alpha)
        {
            if (SoftVisible == null || !InBounds(x, y))
                return;
            int idx = Index(x, y);
            if (alpha > SoftVisible[idx])
                SoftVisible[idx] = alpha;
        }

        /// <summary>直接覆盖某格软 alpha（增量重算局部区域时，需要把旧贡献降下来）。</summary>
        public void SetSoftVisibleExact(int x, int y, byte alpha)
        {
            if (SoftVisible == null || !InBounds(x, y))
                return;
            SoftVisible[Index(x, y)] = alpha;
        }

        /// <summary>把坐标压成扁平下标。调用方负责保证 x/y 合法。</summary>
        public int Index(int x, int y)
        {
            return x * Height + y;
        }

        /// <summary>坐标是否在地图内。</summary>
        public bool InBounds(int x, int y)
        {
            return Width > 0 && Height > 0 && x >= 0 && x < Width && y >= 0 && y < Height;
        }

        /// <summary>查询该格是否已探索。</summary>
        public bool IsExplored(int x, int y)
        {
            return InBounds(x, y) && Explored[Index(x, y)];
        }

        /// <summary>查询该格当前是否有视野覆盖。</summary>
        public bool IsVisible(int x, int y)
        {
            return InBounds(x, y) && Visible[Index(x, y)];
        }

        /// <summary>清空"当前可见"与引用计数，不动已探索位。</summary>
        public void ClearVisible()
        {
            if (Visible != null)
                Visible.SetAll(false);
            if (visibleRef != null)
                System.Array.Clear(visibleRef, 0, visibleRef.Length);
        }

        /// <summary>加入一个视野源对某格的覆盖。</summary>
        public void AddVisible(int x, int y)
        {
            if (!InBounds(x, y))
                return;
            int idx = Index(x, y);
            if (visibleRef[idx] == 0)
            {
                Visible[idx] = true;
                if (!Explored[idx])
                {
                    Explored[idx] = true;
                    exploredDirty = true;
                }
            }
            visibleRef[idx]++;
        }

        /// <summary>移除一个视野源对某格的覆盖（引用计数归零才熄灭）。</summary>
        public void RemoveVisible(int x, int y)
        {
            if (!InBounds(x, y))
                return;
            int idx = Index(x, y);
            if (visibleRef[idx] <= 0)
                return;
            visibleRef[idx]--;
            if (visibleRef[idx] == 0)
                Visible[idx] = false;
        }

        /// <summary>把已探索位图打包成 int[]，每个 int 存 32 格，供存档序列化。</summary>
        public int[] PackExplored()
        {
            if (Explored == null)
                return null;
            int[] words = new int[(Explored.Length + 31) / 32];
            for (int i = 0; i < Explored.Length; i++)
            {
                if (Explored[i])
                    words[i >> 5] |= 1 << (i & 31);
            }
            return words;
        }

        /// <summary>从存档的 int[] 恢复已探索位图，并与尺寸对齐。</summary>
        public void UnpackExplored(int[] words)
        {
            if (Explored == null || words == null)
                return;
            int max = System.Math.Min(Explored.Length, words.Length * 32);
            for (int i = 0; i < max; i++)
            {
                if ((words[i >> 5] & (1 << (i & 31))) != 0)
                    Explored[i] = true;
            }
            exploredDirty = false;
        }
    }

    /// <summary>
    /// 战争迷雾系统。
    ///
    /// 【职责】以玩家（所有 <c>Force.IsPlayer == true</c> 的势力）的视角维护一份
    /// <see cref="FogState"/>：从城池/建筑/部队的视野源展开 hex 螺旋，
    /// 合并"已探索"并增量更新"当前可见"，最后把结果推给渲染层
    /// （地形双层遮罩 + 单位/建筑显隐）。
    ///
    /// 【架构位置】Model = <see cref="FogState"/>，System = 本类（继承 GameSystem，
    /// 由 GameSystemManager 反射发现并自动 Init），View = MapRender/MapObject。
    /// 事件总线复用 <see cref="GameEvent"/> 的静态委托，新增 <c>OnFogUpdated</c>。
    ///
    /// 【AI】按项目惯例 AI 全知，不接入迷雾（见 AI/StratagemSelector 既有注释）。
    /// </summary>
    [GameSystem]
    public class FogSystem : GameSystem
    {
        /// <summary>单例入口（GameSystemManager 以 nickName 注册）。</summary>
        public static FogSystem Instance
        {
            get { return GetSystem<FogSystem>(); }
        }

        /// <summary>玩家侧迷雾状态</summary>
        public FogState State { get; private set; }

        /// <summary>缓存的螺旋格列表，避免每次展开都分配。</summary>
        readonly System.Collections.Generic.List<Cell> spiralCache = new System.Collections.Generic.List<Cell>(128);

        /// <summary>
        /// 城池所在格标记（写入 _FogMask.B）。黑雾区靠它保留城池模型/描边，
        /// 城池数据面板的隐藏由 UIBuildingBaseHeadbar 侧的 fogHideDetail 处理。
        /// </summary>
        System.Collections.BitArray landmark;

        /// <summary>是否已经完成一次世界就绪初始化。</summary>
        bool worldReady;

        /// <summary>
        /// “全图已探索”开关开启前的探索位图备份。
        /// 该开关只改变本次显示，不写回存档；取消勾选时用本备份恢复探索记忆。
        /// </summary>
        int[] exploredBackupBeforeAll;

        /// <summary>当前是否已把全图探索位图应用到状态里。</summary>
        bool allExploredApplied;

        // ---- 敌军首次进入视野的边沿跟踪 -------------------------------------
        // 迷雾模式下军师提醒不再靠回合开始的“细作概率”，而是在敌军真正被玩家看到时触发。
        // 这里的集合只记录可见性边沿和已提醒部队，不参与视野计算。
        readonly HashSet<Troop> visibleEnemyTroops = new HashSet<Troop>();
        readonly HashSet<Troop> previousVisibleEnemyTroops = new HashSet<Troop>();
        readonly HashSet<Troop> remindedEnemyTroops = new HashSet<Troop>();
        readonly List<Troop> firstVisibleBuffer = new List<Troop>();
        readonly List<Cell> firstVisibleCells = new List<Cell>();
        bool enemyVisionBaselineReady;

        // ---- 提交去重缓存 ---------------------------------------------------
        // 一个全局回合里 OnTurnStart + 玩家 OnForceTurnStart 会连续要求两次全量刷新，
        // 而两次之间视野往往没变。缓存上次真正提交的位图，状态完全相同就不上传纹理 / 不刷 UI。
        BitArray committedVisible;
        BitArray committedExplored;
        BitArray committedLandmark;
        byte[] committedSoftVisible;
        bool forceNextCommit;

        // ---- 视野源缓存与软遮罩增量重算 -------------------------------------
        // 全量刷新时复用同一份视野源列表并一次算出硬视野 + 软 alpha；
        // 玩家 / 同盟部队单格移动时只重算旧、新视野覆盖到的格，不再全图重算所有源。
        struct VisionSource
        {
            public Cell center;
            public int radius;
        }
        readonly List<VisionSource> visionSourceCache = new List<VisionSource>(128);
        readonly List<Hexagon.Hex> spiralHexCache = new List<Hexagon.Hex>(64);
        readonly List<Cell> dirtySoftCells = new List<Cell>(128);
        BitArray softDirtyMask;
        bool softVisibilityPrepared;
        int lastVisionSourceSignature;
        bool hasVisionSourceSignature;
        // 逐位图比较用的临时 int 缓冲（BitArray.CopyTo 按 32 位字复制，避免逐位索引的额外开销）。
        int[] compareBitsBufferA;
        int[] compareBitsBufferB;

        /// <summary>
        /// 剧本是否正处于收尾清场阶段（见 <see cref="BeginScenarioShutdown"/>）。
        ///
        /// 【为什么需要】<see cref="Scenario.Clear"/> 会逐个清理剧本里的势力 / 城池 / 建筑 / 部队：
        ///   · <see cref="Building.Clear"/> → <see cref="Scenario.Remove(Building)"/> →
        ///     OnBuildingDestroyed，对每座玩家侧完工建筑触发一次本系统的整图重算；
        ///   · <see cref="Troop.Clear"/> → OnTroopClear，对每支玩家侧部队再触发一次。
        /// 每触发一次都要清空整图位图、展开全部视野源、重建软遮罩并上传遮罩纹理，还要刷新小地图；
        /// 手机端退出剧本返回主菜单时一次清场会连续触发几十到几百次，主线程因此卡住几十秒。
        /// 收尾后迷雾状态与渲染层马上都会被丢弃，这些重算没有任何消费方，故收尾期间统一屏蔽。
        /// </summary>
        bool scenarioShuttingDown;

        /// <summary>标记剧本进入收尾清场阶段：屏蔽对象清理事件引发的整图迷雾重算与提交。</summary>
        public void BeginScenarioShutdown()
        {
            scenarioShuttingDown = true;
        }

        /// <summary>迷雾当前是否生效（剧本开关 + 世界就绪）。</summary>
        public bool IsActive
        {
            get
            {
                Scenario scenario = Scenario.Cur;
                return worldReady && scenario != null && scenario.Variables != null
                    && scenario.Variables.fogOfWarEnabled;
            }
        }

        /// <summary>系统初始化：订阅所有会改变视野的事件。</summary>
        public override void Init()
        {
            GameEvent.OnTurnStart += OnTurnStart;
            GameEvent.OnForceTurnStart += OnForceTurnStart;
            GameEvent.OnTroopClear += OnTroopClear;
            GameEvent.OnTroopDestroyed += OnTroopDestroyed;
            GameEvent.OnTroopChangeForce += OnTroopChangeForce;
            GameEvent.OnTroopEnterCell += OnTroopEnterCell;
            GameEvent.OnBuildingComplete += OnBuildingComplete;
            GameEvent.OnBuildingUpgradeComplete += OnBuildingComplete;
            GameEvent.OnBuildingCreated += OnBuildingSetChanged;
            GameEvent.OnBuildingDestroyed += OnBuildingSetChanged;
            GameEvent.OnCityFall += OnCityFall;
            GameEvent.OnCityChangeForce += OnCityChangeForce;
            // 同盟共享视野、宣战/毁约会撤销共享；停战不共享视野，所以不订阅 OnDiplomacyTruce。
            GameEvent.OnDiplomacyAlliance += OnDiplomacyVisionChanged;
            GameEvent.OnDiplomacyDeclareWar += OnDiplomacyVisionChanged;
            GameEvent.OnDiplomacyBreakAlliance += OnDiplomacyVisionChanged;
        }

        /// <summary>系统清理：退订，避免重开游戏时重复订阅。</summary>
        public override void Clear()
        {
            GameEvent.OnTurnStart -= OnTurnStart;
            GameEvent.OnForceTurnStart -= OnForceTurnStart;
            GameEvent.OnTroopClear -= OnTroopClear;
            GameEvent.OnTroopDestroyed -= OnTroopDestroyed;
            GameEvent.OnTroopChangeForce -= OnTroopChangeForce;
            GameEvent.OnTroopEnterCell -= OnTroopEnterCell;
            GameEvent.OnBuildingComplete -= OnBuildingComplete;
            GameEvent.OnBuildingUpgradeComplete -= OnBuildingComplete;
            GameEvent.OnBuildingCreated -= OnBuildingSetChanged;
            GameEvent.OnBuildingDestroyed -= OnBuildingSetChanged;
            GameEvent.OnCityFall -= OnCityFall;
            GameEvent.OnCityChangeForce -= OnCityChangeForce;
            GameEvent.OnDiplomacyAlliance -= OnDiplomacyVisionChanged;
            GameEvent.OnDiplomacyDeclareWar -= OnDiplomacyVisionChanged;
            GameEvent.OnDiplomacyBreakAlliance -= OnDiplomacyVisionChanged;
            ResetEnemyVisionTracking();
            worldReady = false;
            exploredBackupBeforeAll = null;
            allExploredApplied = false;
            // 收尾屏蔽只在当前剧本清场期间有效：系统注册表里的迷雾系统是跨剧本常驻的，
            // 上一个剧本置位后必须在这里复位，否则下一次开局迷雾永远不会刷新。
            scenarioShuttingDown = false;
        }

        /// <summary>
        /// 世界（地图 + 对象）就绪后由 Scenario.OnWorldLoaded 显式调用：
        /// 分配状态、读档恢复已探索位、全量重算并刷新渲染。
        /// </summary>
        public void OnWorldReady(Scenario scenario)
        {
            // 新剧本 / 读档先静默重建敌军可见性基线，已进入视野的部队不算“第一次进入”。
            ResetEnemyVisionTracking();
            worldReady = false;
            exploredBackupBeforeAll = null;
            allExploredApplied = false;
            // 新剧本世界就绪即恢复正常刷新（与 Clear 中复位保持一致）。
            scenarioShuttingDown = false;
            if (scenario == null || scenario.Map == null)
                return;

            FogState state = new FogState();
            state.Init(scenario.Map.Width, scenario.Map.Height);
            State = state;
            landmark = new System.Collections.BitArray(state.Width * state.Height);

            // 老存档没有迷雾字段，缺省即"全未探索"；有新字段则恢复玩家已探索记忆。
            if (scenario.fogExploredData != null)
                State.UnpackExplored(scenario.fogExploredData);

            worldReady = true;
            RefreshAll(writeBackSave: false);
        }

        /// <summary>剧本参数界面切换开关后调用：即时开/关，避免重开剧本。</summary>
        public void OnVariablesChanged()
        {
            if (!worldReady)
                return;
            // 颜色 / 视野半径等剧本参数可能变了，即使位图相同也必须重新推给渲染层。
            forceNextCommit = true;
            RefreshAll(writeBackSave: true);
        }

        // ------------------------------------------------------------------
        // 视野源工具
        // ------------------------------------------------------------------

        /// <summary>
        /// 是否属于玩家视野侧：玩家势力本身，或与任一存活玩家势力存在有效同盟的势力。
        /// 【停战不共享视野】只认 AllianceType.Alliance，绝不把 Truce 算进来。
        /// </summary>
        static bool IsPlayerSide(Force force)
        {
            if (force == null || !force.IsAlive)
                return false;
            if (force.IsPlayer)
                return true;

            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.forceSet == null)
                return false;

            for (int i = 0; i < scenario.forceSet.Count; i++)
            {
                Force player = scenario.forceSet[i];
                if (player == null || player == force || !player.IsPlayer || !player.IsAlive)
                    continue;
                // CheckAlliance(type) 已按 leftCount 过滤到期协议；这里只认同盟，不认停战。
                if (force.CheckAlliance(player, AllianceType.Alliance) != null)
                    return true;
            }
            return false;
        }

        /// <summary>根据兵种配置取部队视野半径，非正数回退到剧本默认值。</summary>
        static int SightOf(Troop troop, ScenarioVariables variables)
        {
            int sight = troop != null && troop.TroopType != null ? troop.TroopType.sightRange : 0;
            return sight > 0 ? sight : System.Math.Max(0, variables.fogTroopSight);
        }

        /// <summary>根据建筑配置取视野半径；城池走单独的默认值。</summary>
        static int SightOf(BuildingBase building, ScenarioVariables variables)
        {
            int sight = building != null && building.BuildingType != null ? building.BuildingType.sightRange : 0;
            if (sight > 0)
                return sight;
            if (building is City)
                return System.Math.Max(0, variables.fogCitySight);
            return System.Math.Max(0, variables.fogDefaultSight);
        }

        /// <summary>把一个视野源的六边形螺旋范围加到状态里。</summary>
        void AddSource(FogState state, Cell center, int radius)
        {
            if (center == null || radius < 0 || Scenario.Cur == null || Scenario.Cur.Map == null)
                return;
            FillSpiralCells(Scenario.Cur.Map, center, radius);
            for (int i = 0; i < spiralCache.Count; i++)
            {
                Cell cell = spiralCache[i];
                if (cell != null)
                    state.AddVisible(cell.x, cell.y);
            }
        }

        /// <summary>收集当前所有玩家侧视野源（城池 / 完工建筑 / 部队），缓存站位与半径。</summary>
        void CollectVisionSources(Scenario scenario, ScenarioVariables variables)
        {
            visionSourceCache.Clear();
            if (scenario == null || variables == null)
                return;

            if (scenario.citySet != null)
            {
                for (int i = 0; i < scenario.citySet.Count; i++)
                {
                    City city = scenario.citySet[i];
                    if (city != null && IsPlayerSide(city.BelongForce))
                        AddVisionSource(city.CenterCell, SightOf(city, variables));
                }
            }
            if (scenario.buildingSet != null)
            {
                for (int i = 0; i < scenario.buildingSet.Count; i++)
                {
                    Building building = scenario.buildingSet[i];
                    if (building != null && building.isComplate && IsPlayerSide(building.BelongForce))
                        AddVisionSource(building.CenterCell, SightOf(building, variables));
                }
            }
            if (scenario.troopsSet != null)
            {
                for (int i = 0; i < scenario.troopsSet.Count; i++)
                {
                    Troop troop = scenario.troopsSet[i];
                    // 已阵亡但尚未从集合摘除的部队不再提供视野（阵亡事件早于 Clear）。
                    if (troop != null && troop.IsAlive && IsPlayerSide(troop.BelongForce))
                        AddVisionSource(troop.cell, SightOf(troop, variables));
                }
            }
        }

        void AddVisionSource(Cell center, int radius)
        {
            if (center == null || radius < 0)
                return;
            VisionSource source;
            source.center = center;
            source.radius = radius;
            visionSourceCache.Add(source);
        }

        /// <summary>
        /// 视野源站位 / 半径指纹：完全相同说明本次回合开始校准可跳过整个重算。
        /// 【顺序无关】局部增删视野源（例如部队移动先移除旧站位再追加新站位）会改变列表顺序，
        /// 这里用逐源哈希的累加 + 异或再混入源数量，保证同一组视野源无论顺序如何都得到同一签名。
        /// </summary>
        int ComputeVisionSourceSignature()
        {
            unchecked
            {
                uint sum = 0;
                uint xor = 0;
                for (int i = 0; i < visionSourceCache.Count; i++)
                {
                    VisionSource source = visionSourceCache[i];
                    int x = source.center != null ? source.center.x : -1;
                    int y = source.center != null ? source.center.y : -1;
                    uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(source.radius * 83492791);
                    h ^= h >> 16;
                    h *= 0x7feb352dU;
                    h ^= h >> 15;
                    h *= 0x846ca68bU;
                    h ^= h >> 16;
                    sum += h;
                    xor ^= h;
                }
                uint result = sum ^ (xor * 16777619U);
                result = result * 16777619U + (uint)visionSourceCache.Count;
                return (int)result;
            }
        }

        /// <summary>把单个半径环上的格追加到 spiralCache；直接调 Hex.Ring，避免每源分配闭包。</summary>
        void AppendRingCells(Map map, Cell center, int radius)
        {
            spiralHexCache.Clear();
            center.Cub.Ring(radius, spiralHexCache, 4);
            for (int i = 0; i < spiralHexCache.Count; i++)
            {
                Cell cell = map.GetCell(spiralHexCache[i]);
                if (cell != null)
                    spiralCache.Add(cell);
            }
        }

        /// <summary>把半径内螺旋格（中心 + 1..radius 环）填进 spiralCache。</summary>
        void FillSpiralCells(Map map, Cell center, int radius)
        {
            spiralCache.Clear();
            if (map == null || center == null || radius < 0)
                return;
            spiralCache.Add(center);
            for (int r = 1; r <= radius; r++)
                AppendRingCells(map, center, r);
        }

        /// <summary>只取半径外一圈（用于第 5 圈软 alpha）。</summary>
        void FillRingCells(Map map, Cell center, int radius)
        {
            spiralCache.Clear();
            if (map == null || center == null || radius <= 0)
                return;
            AppendRingCells(map, center, radius);
        }

        /// <summary>按到视野源中心的真实世界距离计算外圈 alpha。</summary>
        static byte CalcSoftAlpha(Cell center, Cell cell, int radius, float gridSize)
        {
            float dist = UnityEngine.Vector3.Distance(center.Position, cell.Position) / gridSize;
            float t = dist - radius;
            if (t < 0f) t = 0f;
            else if (t > 1f) t = 1f;
            return (byte)(255f * (1f - t) + 0.5f);
        }

        /// <summary>
        /// 按当前视野源重建软可见 alpha：半径内全亮，半径外一圈按到源的连续距离衰减。
        /// 这替代了高斯模糊的边缘，条纹来自逐格卷积，改为解析距离后不再有行带。
        /// </summary>
        void RebuildSoftVisibility(Scenario scenario, ScenarioVariables variables)
        {
            if (State == null || scenario == null || scenario.Map == null)
                return;

            State.ClearSoftVisible();
            CollectVisionSources(scenario, variables);
            for (int i = 0; i < visionSourceCache.Count; i++)
            {
                VisionSource source = visionSourceCache[i];
                AddSoftSource(source.center, source.radius, false);
            }
        }

        /// <summary>从缓存的视野源列表里移除一个指定站位与半径的源（只移除一个）。</summary>
        void RemoveCachedVisionSource(Cell center, int radius)
        {
            if (center == null)
                return;
            for (int i = 0; i < visionSourceCache.Count; i++)
            {
                VisionSource source = visionSourceCache[i];
                if (source.center == null || source.radius != radius)
                    continue;
                if (source.center.x != center.x || source.center.y != center.y)
                    continue;
                visionSourceCache.RemoveAt(i);
                return;
            }
        }

        /// <summary>单个视野源对某格的软 alpha 贡献：半径内 255，外一圈按真实距离衰减。</summary>
        static byte CalcSoftContribution(Cell cell, VisionSource source, float gridSize)
        {
            if (cell == null || source.center == null || source.radius < 0)
                return 0;
            int dist = cell.Cub.Distance(source.center.Cub);
            if (dist <= source.radius)
                return 255;
            if (dist == source.radius + 1)
                return CalcSoftAlpha(source.center, cell, source.radius, gridSize);
            return 0;
        }

        /// <summary>把某视野源半径 + 1 内的格加入待重算集合，重复格只记一次。</summary>
        void CollectSoftDirtyArea(Map map, Cell center, int radius)
        {
            if (map == null || center == null || radius < 0)
                return;
            FillSpiralCells(map, center, radius + 1);
            for (int i = 0; i < spiralCache.Count; i++)
            {
                Cell cell = spiralCache[i];
                if (cell == null)
                    continue;
                int idx = cell.x * State.Height + cell.y;
                if (idx < 0 || idx >= softDirtyMask.Length || softDirtyMask[idx])
                    continue;
                softDirtyMask[idx] = true;
                dirtySoftCells.Add(cell);
            }
        }

        /// <summary>
        /// 玩家 / 同盟部队单格移动时增量重算软 alpha：
        /// 只把旧、新站位半径 + 1 的格标脏，再按更新后的视野源列表取每格最大贡献。
        /// </summary>
        void UpdateSoftVisibilityForTroopMove(Cell last, Cell dest, int radius)
        {
            if (State == null || Scenario.Cur == null || Scenario.Cur.Map == null)
                return;
            Map map = Scenario.Cur.Map;

            // 同步缓存的视野源列表：OnTroopEnterCell 早于 troop.cell 写入，
            // 不能在这里调用 CollectVisionSources，否则拿到的仍是移动前的旧站位。
            if (last != null)
                RemoveCachedVisionSource(last, radius);
            if (dest != null)
                AddVisionSource(dest, radius);

            int maskLength = State.Width * State.Height;
            if (softDirtyMask == null || softDirtyMask.Length != maskLength)
                softDirtyMask = new BitArray(maskLength);
            dirtySoftCells.Clear();
            if (last != null)
                CollectSoftDirtyArea(map, last, radius);
            if (dest != null)
                CollectSoftDirtyArea(map, dest, radius);

            float gridSize = map.GridSize > 0f ? map.GridSize : 1f;
            for (int i = 0; i < dirtySoftCells.Count; i++)
            {
                Cell cell = dirtySoftCells[i];
                int idx = cell.x * State.Height + cell.y;
                if (idx >= 0 && idx < softDirtyMask.Length)
                    softDirtyMask[idx] = false;

                byte alpha = 0;
                for (int s = 0; s < visionSourceCache.Count; s++)
                {
                    byte value = CalcSoftContribution(cell, visionSourceCache[s], gridSize);
                    if (value > alpha)
                        alpha = value;
                }
                State.SetSoftVisibleExact(cell.x, cell.y, alpha);
            }
            softVisibilityPrepared = true;
            // 视野源缓存已与逻辑同步：立即刷新签名，下个回合开始校验时可直接短路，
            // 不再因为本回合部队移动过就额外做一次全图重算。
            lastVisionSourceSignature = ComputeVisionSourceSignature();
            hasVisionSourceSignature = true;
        }

        /// <summary>
        /// 单个视野源的软 alpha：半径内 255，外圈按连续距离线性降到 0。
        /// <paramref name="markVisible"/> 为 true 时顺带写硬视野位，供全量刷新一次遍历完成两套数据。
        /// </summary>
        void AddSoftSource(Cell center, int radius, bool markVisible)
        {
            if (center == null || radius < 0 || State == null || Scenario.Cur == null || Scenario.Cur.Map == null)
                return;

            Map map = Scenario.Cur.Map;
            FillSpiralCells(map, center, radius);
            for (int i = 0; i < spiralCache.Count; i++)
            {
                Cell cell = spiralCache[i];
                if (cell == null)
                    continue;
                if (markVisible)
                    State.AddVisible(cell.x, cell.y);
                State.SetSoftVisible(cell.x, cell.y, 255);
            }

            // 半径之外再取一圈；用世界距离计算连续衰减，而不是按离散格号跳变。
            FillRingCells(map, center, radius + 1);
            float gridSize = map.GridSize > 0f ? map.GridSize : 1f;
            for (int i = 0; i < spiralCache.Count; i++)
            {
                Cell cell = spiralCache[i];
                if (cell == null)
                    continue;
                byte alpha = CalcSoftAlpha(center, cell, radius, gridSize);
                State.SetSoftVisible(cell.x, cell.y, alpha);
            }
        }

        /// <summary>把一个视野源的六边形螺旋范围从状态里移除。</summary>
        void RemoveSource(FogState state, Cell center, int radius)
        {
            if (center == null || radius < 0 || Scenario.Cur == null || Scenario.Cur.Map == null)
                return;
            FillSpiralCells(Scenario.Cur.Map, center, radius);
            for (int i = 0; i < spiralCache.Count; i++)
            {
                Cell cell = spiralCache[i];
                if (cell != null)
                    state.RemoveVisible(cell.x, cell.y);
            }
        }

        /// <summary>
        /// 应用“全图已探索”展示选项：勾选时备份原探索位并把状态里的已探索位全置 1，
        /// 取消时用备份恢复。Visible 位图不受影响，因此第二层黑雾与对象隐藏仍按当前视野计算。
        /// </summary>
        void ApplyAllExploredOption(Scenario scenario)
        {
            if (State == null || scenario == null || scenario.Variables == null)
                return;

            bool wantAll = scenario.Variables.fogAllExplored;
            if (wantAll && !allExploredApplied)
            {
                exploredBackupBeforeAll = State.PackExplored();
                State.Explored.SetAll(true);
                // 这是展示态，不写回存档，避免取消勾选后无法恢复探索记忆。
                State.exploredDirty = false;
                allExploredApplied = true;
            }
            else if (!wantAll && allExploredApplied)
            {
                State.Explored.SetAll(false);
                State.UnpackExplored(exploredBackupBeforeAll);
                exploredBackupBeforeAll = null;
                allExploredApplied = false;
            }
        }

        // ------------------------------------------------------------------
        // 全量 / 增量刷新
        // ------------------------------------------------------------------

        /// <summary>
        /// 全量重算：清空当前视野，遍历玩家侧城池/建筑/部队的所有视野源重新展开。
        /// 用于回合切换、剧本开关、读档、部队生灭/易主等结构性变化。
        /// </summary>
        public void RefreshAll(bool writeBackSave)
        {
            // 剧本收尾清场期间不再整图重算：此时对象正在被逐个清理，结果马上会被丢弃。
            if (scenarioShuttingDown)
                return;
            if (!IsActive || State == null)
            {
                ApplyDisabled();
                return;
            }

            Scenario scenario = Scenario.Cur;
            ScenarioVariables variables = scenario.Variables;
            CollectVisionSources(scenario, variables);

            // 全局回合开始与玩家势力回合开始会连续各调一次 RefreshAll；
            // 两次之间视野源站位 / 半径没变时，这里直接短路，连全图清位和螺旋展开都不做。
            int signature = ComputeVisionSourceSignature();
            if (!forceNextCommit && hasVisionSourceSignature && signature == lastVisionSourceSignature)
                return;

            ApplyAllExploredOption(scenario);
            State.ClearVisible();
            State.ClearSoftVisible();

            // 一次遍历同时写硬视野与软 alpha，避免 RefreshAll 后再跑一遍 RebuildSoftVisibility。
            for (int i = 0; i < visionSourceCache.Count; i++)
            {
                VisionSource source = visionSourceCache[i];
                AddSoftSource(source.center, source.radius, true);
            }

            softVisibilityPrepared = true;
            lastVisionSourceSignature = signature;
            hasVisionSourceSignature = true;
            Commit(writeBackSave);
        }

        /// <summary>
        /// 部队换格：玩家侧部队更新视野源；非玩家部队不贡献视野，只按目标格当前可见性更新自身裁切。
        /// 事件参数顺序为 (部队, 目标格, 原格)。
        /// </summary>
        void OnTroopEnterCell(Troop troop, Cell dest, Cell last)
        {
            if (!IsActive || State == null || troop == null)
                return;

            // 【非玩家部队】AI 按项目惯例全知、不提供玩家视野；移动只影响它自己是否该被看到。
            // 这里绝不能 Commit：否则每次 AI 换格都会重算全图迷雾并上传纹理，白白掉帧。
            if (!IsPlayerSide(troop.BelongForce))
            {
                if (dest != null)
                    SetObjectHidden(troop.Render, !IsPlayerVisible(dest.x, dest.y));
                // 敌军自己走进/走出视野不会 Commit，必须在这里补做边沿检测。
                // 只检查这一支部队，避免 AI 每次换格都遍历全部部队。
                // 事件先于 Troop.cell 写入，所以用 dest 作为该部队的当前格。
                UpdateSingleEnemyVisibility(troop, dest);
                return;
            }

            // 【初始入场】Troop.Init 末尾抛 OnTroopEnterCell(cell, null)，此时部队已加入 troopsSet。
            // 初始入场没有旧站位，不能按普通换格做增量 AddSource/追加视野源：
            // 否则同一支新部队会被重复计入引用计数与缓存，首次移动后旧格残留幽灵视野。
            // 这里直接整图重建一次，保证引用计数、视野源缓存与新部队完全一致。
            if (last == null)
            {
                RefreshAllForStructuralChange();
                if (dest != null)
                    SetObjectHidden(troop.Render, !IsPlayerVisible(dest.x, dest.y));
                return;
            }

            ScenarioVariables variables = Scenario.Cur.Variables;
            int sight = SightOf(troop, variables);
            if (last != null)
                RemoveSource(State, last, sight);
            if (dest != null)
                AddSource(State, dest, sight);
            // 硬视野仍走引用计数增减；软 alpha 只重算旧、新视野圈覆盖到的格，
            // 不再每走一格就清空整图并重新展开所有城池/部队的螺旋。
            UpdateSoftVisibilityForTroopMove(last, dest, sight);

            Commit(writeBackSave: true);

            // 【时序修正】Troop.UpdateCell 先抛本事件、后写 cell，Commit 内的 RefreshObjectsVisibility
            // 会读到旧坐标并可能把正在移动的玩家部队误隐藏。这里按事件携带的目标格纠正一次，
            // 避免委任移动跨视野边界后模型消失、必须等下次刷新才出现。
            if (dest != null)
                SetObjectHidden(troop.Render, !IsPlayerVisible(dest.x, dest.y));
        }

        /// <summary>从当前城池集合重建城池格标记（用于 shader 黑雾区保留城池）。</summary>
        void RebuildLandmarks(Scenario scenario)
        {
            if (landmark == null)
                landmark = new System.Collections.BitArray(State != null ? State.Width * State.Height : 0);
            landmark.SetAll(false);
            if (scenario == null)
                return;

            scenario.citySet.ForEach(city =>
            {
                if (city == null)
                    return;
                int idx = city.x * State.Height + city.y;
                if (idx >= 0 && idx < landmark.Length)
                    landmark[idx] = true;
            });
        }

        /// <summary>
        /// 查询某格城池是否处于"已探索但当前无视野"的黑雾区。
        /// 城池头顶条据此隐藏兵力 / 耐久等数据，仅保留名称。
        /// </summary>
        public bool IsCityInDarkFog(int x, int y)
        {
            if (!IsActive || State == null)
                return false;
            return State.IsExplored(x, y) && !State.IsVisible(x, y);
        }

        /// <summary>把剧本参数里的 ARGB 十六进制颜色转成 UnityEngine.Color。</summary>
        public static UnityEngine.Color ArgbToColor(int argb)
        {
            unchecked
            {
                uint value = (uint)argb;
                byte a = (byte)((value >> 24) & 0xFF);
                byte r = (byte)((value >> 16) & 0xFF);
                byte g = (byte)((value >> 8) & 0xFF);
                byte b = (byte)(value & 0xFF);
                return new UnityEngine.Color32(r, g, b, a);
            }
        }

        /// <summary>逐位比较两份迷雾位图，长度不同直接视为不同。</summary>
        bool SameBits(BitArray a, BitArray b)
        {
            if (a == null || b == null)
                return a == b;
            int length = a.Length;
            if (length != b.Length)
                return false;
            int words = (length + 31) >> 5;
            if (compareBitsBufferA == null || compareBitsBufferA.Length < words)
            {
                compareBitsBufferA = new int[words];
                compareBitsBufferB = new int[words];
            }
            a.CopyTo(compareBitsBufferA, 0);
            b.CopyTo(compareBitsBufferB, 0);
            for (int i = 0; i < words; i++)
            {
                if (compareBitsBufferA[i] != compareBitsBufferB[i])
                    return false;
            }
            return true;
        }

        /// <summary>比较软 alpha 数组；第 5 圈渐变值变化时也必须重新上传。</summary>
        static bool SameBytes(byte[] a, byte[] b)
        {
            if (a == null || b == null)
                return a == b;
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                    return false;
            }
            return true;
        }

        /// <summary>
        /// 保存本次真正提交过的迷雾状态，供下次 Commit 做无变化短路。
        /// 复用缓冲数组而不是每次 Clone，避免部队逐格移动时每步产生大块 GC 分配。
        /// </summary>
        void CacheCommittedState()
        {
            if (committedVisible == null || committedVisible.Length != State.Visible.Length)
                committedVisible = new BitArray(State.Visible.Length);
            committedVisible.SetAll(false);
            committedVisible.Or(State.Visible);

            if (committedExplored == null || committedExplored.Length != State.Explored.Length)
                committedExplored = new BitArray(State.Explored.Length);
            committedExplored.SetAll(false);
            committedExplored.Or(State.Explored);

            if (committedLandmark == null || committedLandmark.Length != landmark.Length)
                committedLandmark = new BitArray(landmark.Length);
            committedLandmark.SetAll(false);
            committedLandmark.Or(landmark);

            if (State.SoftVisible == null)
            {
                committedSoftVisible = null;
            }
            else
            {
                if (committedSoftVisible == null || committedSoftVisible.Length != State.SoftVisible.Length)
                    committedSoftVisible = new byte[State.SoftVisible.Length];
                System.Array.Copy(State.SoftVisible, committedSoftVisible, State.SoftVisible.Length);
            }
        }

        /// <summary>把当前状态推给渲染层，并在需要时写回存档字段。</summary>
        public void Commit(bool writeBackSave)
        {
            // 收尾清场期间不再提交：避免上传遮罩纹理与派发 OnFogUpdated 引发小地图整图刷新。
            if (scenarioShuttingDown || !IsActive || State == null)
                return;

            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return;

            // 城池标记随易主/陷落变化，每次提交都从真实城池集合重建，保证与逻辑一致。
            RebuildLandmarks(scenario);

            MapRender render = MapRender.Instance;
            if (render != null)
            {
                ScenarioVariables variables = scenario.Variables;
                // RefreshAll / 玩家部队换格的局部增量路径已经准备好软 alpha，只有未准备时才全量重建，
                // 避免一次 Commit 再做第二遍全图软雾计算。
                if (!softVisibilityPrepared)
                {
                    RebuildSoftVisibility(scenario, variables);
                    softVisibilityPrepared = true;
                }

                // 视野位、探索位、软 alpha、城池标记全都没变时跳过上传与 UI 重刷。
                // 全局回合开始与玩家势力回合开始会连续 Commit，这里能去掉其中一次纯冗余开销。
                bool changed = forceNextCommit
                    || (writeBackSave && State.exploredDirty)
                    || committedVisible == null
                    || !SameBits(committedVisible, State.Visible)
                    || !SameBits(committedExplored, State.Explored)
                    || !SameBits(committedLandmark, landmark)
                    || !SameBytes(committedSoftVisible, State.SoftVisible);
                if (!changed)
                    return;

                forceNextCommit = false;
                render.SetFogEnabled(true);
                render.SetFogColors(ArgbToColor(variables.fogUnexploredColor), ArgbToColor(variables.fogExploredColor));
                render.SetFogMask(State.Explored, State.Visible, State.SoftVisible, landmark, State.Width, State.Height);
                CacheCommittedState();
            }

            RefreshObjectsVisibility();
            // 玩家视野源变化也可能让敌军进入视野，这里统一做一次边沿检测。
            SyncEnemyTroopVisibility();

            // “全图已探索”是展示态：即使视野展开产生了脏标记，也不能写回存档。
            if (writeBackSave && !allExploredApplied && State.exploredDirty)
            {
                scenario.fogExploredData = State.PackExplored();
                State.exploredDirty = false;
            }

            GameEvent.OnFogUpdated?.Invoke();
        }

        /// <summary>关闭迷雾：清除遮罩并恢复全部对象可见。</summary>
        void ApplyDisabled()
        {
            // 关迷雾时丢弃边沿状态；再次开启后重新静默建立基线，避免补发旧提醒。
            ResetEnemyVisionTracking();

            MapRender render = MapRender.Instance;
            if (render != null)
                render.SetFogEnabled(false);

            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return;

            // 关闭时把所有对象显式恢复，避免残留隐藏状态。
            SetAllObjectsFogHidden(scenario, false);
            GameEvent.OnFogUpdated?.Invoke();
        }

        // ------------------------------------------------------------------
        // 对象显隐：城池看"已探索"，其余建筑/部队看"当前可见"
        // ------------------------------------------------------------------

        /// <summary>按迷雾状态刷新所有地图对象的 fogHidden 标记。</summary>
        void RefreshObjectsVisibility()
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return;

            scenario.citySet.ForEach(city =>
            {
                if (city == null)
                    return;
                SetCityHidden(city, !IsPlayerExplored(city.x, city.y));
                // 黑雾区（已探索无视野）：城池名称保留，兵力 / 耐久 / 内政详情隐藏。
                SetCityDetailHidden(city, IsCityInDarkFog(city.x, city.y));
            });

            scenario.buildingSet.ForEach(building =>
            {
                if (building == null)
                    return;
                SetObjectHidden(building.Render, !IsPlayerVisible(building.x, building.y));
            });

            scenario.troopsSet.ForEach(troop =>
            {
                if (troop == null)
                    return;
                SetObjectHidden(troop.Render, !IsPlayerVisible(troop.x, troop.y));
            });
        }

        /// <summary>一次性把全部对象设为指定隐藏值（关迷雾时用）。</summary>
        void SetAllObjectsFogHidden(Scenario scenario, bool hidden)
        {
            scenario.citySet.ForEach(city =>
            {
                if (city != null)
                {
                    SetCityHidden(city, hidden);
                    // 关闭迷雾时恢复全部数据面板
                    SetCityDetailHidden(city, false);
                }
            });
            scenario.buildingSet.ForEach(building =>
            {
                if (building != null)
                    SetObjectHidden(building.Render, hidden);
            });
            scenario.troopsSet.ForEach(troop =>
            {
                if (troop != null)
                    SetObjectHidden(troop.Render, hidden);
            });
        }

        /// <summary>城池的渲染对象可能不止一个，这里走 City 自己的 Render。</summary>
        void SetCityHidden(City city, bool hidden)
        {
            SetObjectHidden(city.Render, hidden);
        }

        /// <summary>切换城池头顶条的数据面板隐藏（黑雾区只留名称）。</summary>
        void SetCityDetailHidden(City city, bool hide)
        {
            BuildingBaseRender render = city.Render as BuildingBaseRender;
            if (render != null)
                render.SetFogDetailHidden(hide);
        }

        /// <summary>把隐藏标记写到渲染对象上（空引用安全）。</summary>
        void SetObjectHidden(IRender render, bool hidden)
        {
            if (render == null)
                return;
            MapObject mapObject = render.MapObject;
            if (mapObject != null)
                mapObject.fogHidden = hidden;
        }

        /// <summary>该格是否已进入玩家视野记忆。</summary>
        bool IsPlayerExplored(int x, int y)
        {
            return State != null && State.IsExplored(x, y);
        }

        /// <summary>该格当前是否在玩家视野内。</summary>
        bool IsPlayerVisible(int x, int y)
        {
            return State != null && State.IsVisible(x, y);
        }

        /// <summary>
        /// UI 查询口径：迷雾关闭或世界尚未就绪时一律视为已探索；
        /// 迷雾开启时只看探索记忆位，已探索格（即使当前在黑雾中）也允许展示完整地格信息。
        /// </summary>
        public bool IsCellExplored(int x, int y)
        {
            return !IsActive || State == null || State.IsExplored(x, y);
        }

        /// <summary>清空敌军可见性边沿跟踪；重开 / 读档 / 开关迷雾时静默重建基线。</summary>
        void ResetEnemyVisionTracking()
        {
            visibleEnemyTroops.Clear();
            previousVisibleEnemyTroops.Clear();
            remindedEnemyTroops.Clear();
            firstVisibleBuffer.Clear();
            firstVisibleCells.Clear();
            enemyVisionBaselineReady = false;

            // 重开 / 关雾 / 再开雾都要强制重新上传一次纹理，不能复用上一局的提交快照。
            committedVisible = null;
            committedExplored = null;
            committedLandmark = null;
            committedSoftVisible = null;
            forceNextCommit = true;

            visionSourceCache.Clear();
            dirtySoftCells.Clear();
            softDirtyMask = null;
            softVisibilityPrepared = false;
            lastVisionSourceSignature = 0;
            hasVisionSourceSignature = false;
        }

        /// <summary>
        /// 同步敌军可见性边沿：从不可见变为可见时派发一次 OnEnemyTroopFirstVisible。
        ///
        /// 【为什么不在 Force 回合开始做】迷雾开启后必须按“玩家真正看到敌军”的时点提醒，
        /// 而不是靠细作概率提前全知；玩家视野源移动和敌军自己走进视野两条路径都要覆盖。
        /// 【基线】首次同步只建立基线，已经站在视野里的敌军不算“第一次进入”。
        /// 【时序】OnTroopEnterCell 早于 Troop.cell 写入，移动中的那支敌军用 dest 取当前格。
        /// </summary>
        /// <param name="movingEnemy">刚换格、cell 尚未更新的敌军（可为 null）</param>
        /// <param name="movingDest">该敌军事件携带的目标格（可为 null）</param>
        void SyncEnemyTroopVisibility(Troop movingEnemy = null, Cell movingDest = null)
        {
            if (!IsActive || State == null)
                return;
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.troopsSet == null)
                return;

            previousVisibleEnemyTroops.Clear();
            previousVisibleEnemyTroops.UnionWith(visibleEnemyTroops);
            visibleEnemyTroops.Clear();
            firstVisibleBuffer.Clear();
            firstVisibleCells.Clear();

            for (int i = 0; i < scenario.troopsSet.Count; i++)
            {
                Troop troop = scenario.troopsSet[i];
                if (troop == null || !troop.IsAlive || IsPlayerSide(troop.BelongForce))
                    continue;

                Cell cell = troop == movingEnemy && movingDest != null ? movingDest : troop.cell;
                if (cell == null || !IsPlayerVisible(cell.x, cell.y))
                    continue;
                if (!visibleEnemyTroops.Add(troop))
                    continue;

                // 每支部队只提醒一次；先收集、循环结束后再派发，避免处理器改集合。
                if (enemyVisionBaselineReady && !previousVisibleEnemyTroops.Contains(troop)
                    && remindedEnemyTroops.Add(troop))
                {
                    firstVisibleBuffer.Add(troop);
                    firstVisibleCells.Add(cell);
                }
            }

            enemyVisionBaselineReady = true;
            for (int i = 0; i < firstVisibleBuffer.Count; i++)
                GameEvent.OnEnemyTroopFirstVisible?.Invoke(firstVisibleBuffer[i], firstVisibleCells[i]);
        }

        /// <summary>
        /// 敌军自己换格时的 O(1) 边沿检测：只更新这一支部队的可见状态。
        /// 玩家视野源变化仍走全量 SyncEnemyTroopVisibility()，两者维护同一份集合。
        /// </summary>
        void UpdateSingleEnemyVisibility(Troop troop, Cell cell)
        {
            if (!IsActive || State == null || troop == null || !troop.IsAlive || IsPlayerSide(troop.BelongForce))
                return;

            // 基线还没建立时先做一次全量同步，避免开局把已在视野里的敌军误判为新进入。
            if (!enemyVisionBaselineReady)
            {
                SyncEnemyTroopVisibility(troop, cell);
                return;
            }

            if (cell == null || !IsPlayerVisible(cell.x, cell.y))
            {
                visibleEnemyTroops.Remove(troop);
                return;
            }
            if (!visibleEnemyTroops.Add(troop))
                return;

            if (remindedEnemyTroops.Add(troop))
                GameEvent.OnEnemyTroopFirstVisible?.Invoke(troop, cell);
        }

        // ------------------------------------------------------------------
        // 事件入口：只有玩家视野侧（玩家或同盟势力）相关的变化才重算迷雾。
        // 纯 AI 之间的变化一律不处理；非玩家部队移动另走 OnTroopEnterCell 的裁切分支。
        // ------------------------------------------------------------------

        /// <summary>
        /// 结构性变化专用刷新：即使视野位图没变，也要重刷对象显隐与城池标记，
        /// 因此强制绕过 Commit 的“无变化短路”。
        /// </summary>
        void RefreshAllForStructuralChange()
        {
            // 收尾清场期间的结构变化（批量销毁建筑 / 清理部队）不触发整图重算。
            if (scenarioShuttingDown)
                return;
            // 迷雾关闭时视野状态不参与渲染，结构变化无需整图重算；重新开启时 OnVariablesChanged 会全量重建。
            if (!IsActive)
                return;
            forceNextCommit = true;
            RefreshAll(writeBackSave: true);
        }

        // 全局回合开始做一次“视野源校验”：RefreshAll 会先收集视野源并比对签名，
        // 若增量路径维护的缓存签名一致则直接跳过；只有同盟到期等无事件结构变化才全量重算兜底。
        void OnTurnStart(Scenario scenario) { RefreshAll(writeBackSave: true); }

        void OnForceTurnStart(Force force, Scenario scenario)
        {
            if (IsPlayerSide(force))
                RefreshAll(writeBackSave: true);
        }

        void OnTroopDestroyed(Troop troop, SangoObject killer, AttackBackInfo info, Scenario scenario)
        {
            if (troop != null)
            {
                // 已阵亡部队不再参与边沿跟踪，也释放“已提醒”引用。
                visibleEnemyTroops.Remove(troop);
                remindedEnemyTroops.Remove(troop);
            }
            // 玩家侧视野源的移除统一由 ClearWithBelongCity 末尾的 OnTroopClear 触发全量刷新；
            // 阵亡路径会先抛 OnTroopDestroyed 再调 Clear()，这里不重复全量重算。
        }

        /// <summary>
        /// 部队清理（阵亡、入城解散、武将全部离队）：此时部队已从 troopsSet 摘除且 IsAlive=false。
        /// 玩家/同盟部队可能是视野源，必须整图重算，否则营地/视野会残留到下一回合校验。
        /// </summary>
        void OnTroopClear(Troop troop, Scenario scenario)
        {
            if (troop == null)
                return;
            visibleEnemyTroops.Remove(troop);
            remindedEnemyTroops.Remove(troop);
            if (IsPlayerSide(troop.BelongForce))
                RefreshAllForStructuralChange();
        }

        void OnTroopChangeForce(Troop troop, Force oldForce, Force newForce)
        {
            // 势力归属变了就重新当作新敌军处理，允许它之后再次触发“首次进入视野”。
            if (troop != null)
            {
                visibleEnemyTroops.Remove(troop);
                remindedEnemyTroops.Remove(troop);
            }
            // 脱离或加入玩家视野侧都会改变视野源。
            if (IsPlayerSide(oldForce) || IsPlayerSide(newForce))
                RefreshAllForStructuralChange();
        }

        void OnBuildingComplete(Building building, SangoObjectList<Person> persons)
        {
            if (building != null && IsPlayerSide(building.BelongForce))
                RefreshAllForStructuralChange();
        }

        /// <summary>
        /// 建筑新建 / 摧毁：只有玩家视野侧的已完工建筑才是视野源。
        /// 世界尚未就绪时（读档批量 Add）直接跳过，避免每栋建筑都触发一次无意义刷新。
        /// </summary>
        void OnBuildingSetChanged(Building building, Scenario scenario)
        {
            if (!worldReady || building == null || !building.isComplate)
                return;
            if (!IsPlayerSide(building.BelongForce))
                return;
            RefreshAllForStructuralChange();
        }

        void OnCityFall(City city, Force attacker, Troop troop)
        {
            if (IsPlayerSide(city != null ? city.BelongForce : null) || IsPlayerSide(attacker))
                RefreshAllForStructuralChange();
        }

        void OnCityChangeForce(City city, Force oldForce, Force newForce)
        {
            if (IsPlayerSide(oldForce) || IsPlayerSide(newForce))
                RefreshAllForStructuralChange();
        }

        /// <summary>
        /// 外交变化：同盟 / 毁约 / 宣战会影响共享视野；停战不共享，因此没有订阅 OnDiplomacyTruce。
        /// </summary>
        void OnDiplomacyVisionChanged(Force a, Force b, bool success)
        {
            if (!success)
                return;
            if (IsPlayerSide(a) || IsPlayerSide(b))
                RefreshAllForStructuralChange();
        }
    }
}
