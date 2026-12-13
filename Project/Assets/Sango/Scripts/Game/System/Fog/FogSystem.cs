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
            GameEvent.OnTroopCreated += OnTroopCreated;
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
            GameEvent.OnTroopCreated -= OnTroopCreated;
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
            spiralCache.Clear();
            Scenario.Cur.Map.GetSpiral(center, radius, spiralCache);
            for (int i = 0; i < spiralCache.Count; i++)
            {
                Cell cell = spiralCache[i];
                if (cell != null)
                    state.AddVisible(cell.x, cell.y);
            }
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

            scenario.citySet.ForEach(city =>
            {
                if (city != null && IsPlayerSide(city.BelongForce))
                    AddSoftSource(city.CenterCell, SightOf(city, variables));
            });
            scenario.buildingSet.ForEach(building =>
            {
                if (building != null && building.isComplate && IsPlayerSide(building.BelongForce))
                    AddSoftSource(building.CenterCell, SightOf(building, variables));
            });
            scenario.troopsSet.ForEach(troop =>
            {
                if (troop != null && IsPlayerSide(troop.BelongForce))
                    AddSoftSource(troop.cell, SightOf(troop, variables));
            });
        }

        /// <summary>单个视野源的软 alpha：半径内 255，外圈按连续距离线性降到 0。</summary>
        void AddSoftSource(Cell center, int radius)
        {
            if (center == null || radius < 0 || State == null || Scenario.Cur == null || Scenario.Cur.Map == null)
                return;

            Map map = Scenario.Cur.Map;
            spiralCache.Clear();
            map.GetSpiral(center, radius, spiralCache);
            for (int i = 0; i < spiralCache.Count; i++)
            {
                Cell cell = spiralCache[i];
                if (cell != null)
                    State.SetSoftVisible(cell.x, cell.y, 255);
            }

            // 半径之外再取一圈；用世界距离计算连续衰减，而不是按离散格号跳变。
            spiralCache.Clear();
            map.GetSpiralRing(center, radius + 1, radius + 1, spiralCache);
            float gridSize = map.GridSize > 0f ? map.GridSize : 1f;
            for (int i = 0; i < spiralCache.Count; i++)
            {
                Cell cell = spiralCache[i];
                if (cell == null)
                    continue;
                float dist = UnityEngine.Vector3.Distance(center.Position, cell.Position) / gridSize;
                float t = dist - radius;
                if (t < 0f) t = 0f;
                else if (t > 1f) t = 1f;
                byte alpha = (byte)(255f * (1f - t) + 0.5f);
                State.SetSoftVisible(cell.x, cell.y, alpha);
            }
        }

        /// <summary>把一个视野源的六边形螺旋范围从状态里移除。</summary>
        void RemoveSource(FogState state, Cell center, int radius)
        {
            if (center == null || radius < 0 || Scenario.Cur == null || Scenario.Cur.Map == null)
                return;
            spiralCache.Clear();
            Scenario.Cur.Map.GetSpiral(center, radius, spiralCache);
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
            if (!IsActive || State == null)
            {
                ApplyDisabled();
                return;
            }

            Scenario scenario = Scenario.Cur;
            ScenarioVariables variables = scenario.Variables;
            ApplyAllExploredOption(scenario);
            State.ClearVisible();

            // 城池：City 单独一个集合，用 fogCitySight 兜底。
            scenario.citySet.ForEach(city =>
            {
                if (city == null || !IsPlayerSide(city.BelongForce))
                    return;
                AddSource(State, city.CenterCell, SightOf(city, variables));
            });

            // 普通建筑：buildingSet 与 citySet 是两个独立集合，只算已完成的。
            scenario.buildingSet.ForEach(building =>
            {
                if (building == null || !building.isComplate)
                    return;
                if (!IsPlayerSide(building.BelongForce))
                    return;
                AddSource(State, building.CenterCell, SightOf(building, variables));
            });

            // 部队
            scenario.troopsSet.ForEach(troop =>
            {
                if (troop == null || !IsPlayerSide(troop.BelongForce))
                    return;
                AddSource(State, troop.cell, SightOf(troop, variables));
            });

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
                // 事件先于 Troop.cell 写入，所以用 dest 作为该部队的当前格。
                SyncEnemyTroopVisibility(troop, dest);
                return;
            }

            ScenarioVariables variables = Scenario.Cur.Variables;
            int sight = SightOf(troop, variables);
            if (last != null)
                RemoveSource(State, last, sight);
            if (dest != null)
                AddSource(State, dest, sight);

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

        /// <summary>把当前状态推给渲染层，并在需要时写回存档字段。</summary>
        public void Commit(bool writeBackSave)
        {
            if (!IsActive || State == null)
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
                RebuildSoftVisibility(scenario, variables);
                render.SetFogEnabled(true);
                render.SetFogColors(ArgbToColor(variables.fogUnexploredColor), ArgbToColor(variables.fogExploredColor));
                render.SetFogMask(State.Explored, State.Visible, State.SoftVisible, landmark, State.Width, State.Height);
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

        // ------------------------------------------------------------------
        // 事件入口：只有玩家视野侧（玩家或同盟势力）相关的变化才重算迷雾。
        // 纯 AI 之间的变化一律不处理；非玩家部队移动另走 OnTroopEnterCell 的裁切分支。
        // ------------------------------------------------------------------

        // 全局回合开始仍做一次全量校准：盟约到期等没有即时事件的结构变化也在这里兜底。
        void OnTurnStart(Scenario scenario) { RefreshAll(writeBackSave: true); }

        void OnForceTurnStart(Force force, Scenario scenario)
        {
            if (IsPlayerSide(force))
                RefreshAll(writeBackSave: true);
        }

        void OnTroopCreated(Troop troop, Scenario scenario)
        {
            if (troop != null && IsPlayerSide(troop.BelongForce))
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
            if (troop != null && IsPlayerSide(troop.BelongForce))
                RefreshAll(writeBackSave: true);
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
                RefreshAll(writeBackSave: true);
        }

        void OnBuildingComplete(Building building, SangoObjectList<Person> persons)
        {
            if (building != null && IsPlayerSide(building.BelongForce))
                RefreshAll(writeBackSave: true);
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
            RefreshAll(writeBackSave: true);
        }

        void OnCityFall(City city, Force attacker, Troop troop)
        {
            if (IsPlayerSide(city != null ? city.BelongForce : null) || IsPlayerSide(attacker))
                RefreshAll(writeBackSave: true);
        }

        void OnCityChangeForce(City city, Force oldForce, Force newForce)
        {
            if (IsPlayerSide(oldForce) || IsPlayerSide(newForce))
                RefreshAll(writeBackSave: true);
        }

        /// <summary>
        /// 外交变化：同盟 / 毁约 / 宣战会影响共享视野；停战不共享，因此没有订阅 OnDiplomacyTruce。
        /// </summary>
        void OnDiplomacyVisionChanged(Force a, Force b, bool success)
        {
            if (!success)
                return;
            if (IsPlayerSide(a) || IsPlayerSide(b))
                RefreshAll(writeBackSave: true);
        }
    }
}
