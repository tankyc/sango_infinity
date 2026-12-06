/*
 * 文件名：RouteCache.cs
 * 描述：相邻城对的陆路路线集缓存（P1）。
 *
 * 目标：回答"城 A 到城 B 有哪几条路、分别走哪个口子"，而不是每次重跑全图 A*。
 *
 * 算法（P1 先做 K=2）：
 *   1. 对城对跑一次 A*（只看地形代价，忽略部队 / ZOC / 建筑归属）；
 *   2. 记录路径经过的 Portal（窄口簇），作为路线元数据；
 *   3. 把主路经过的地格整体加大代价，再跑一次 —— 得到绕开主路的备用路；
 *   4. 备用路必须与主路存在足够长的分离段（连续 ≥4 格、六边形距离 ≥2），
 *      且代价不超过主路的 2.5 倍，避免"隔一格的平行线"被误判成备用路。
 *
 * 性能：
 *   · 预计算单元格索引 / 六邻接索引 / 地形步进代价 / 陆路可通行标记；
 *   · A* 启发式 = 六边形距离 × 最小步进代价（可采纳且一致）；
 *   · g / prev / 访问标记 / 惩罚表全部用 runId 标记复用，避免每次 O(n) 清零；
 *   · 搜索限制在两城包围盒 + margin 内，避免全图扫描。
 *
 * 边界：
 *   · 只算陆地，不算水域 / 运输；
 *   · 不考虑敌军 / ZOC / 建筑归属（这些留给运行时 RoutePlanner 评估）；
 *   · 城池占地（radius=2 的整片格）对出发城与目标城放行，第三座城仍视为障碍。
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Sango.Core
{
    /// <summary>一条城际路线。</summary>
    public sealed class MapRoute
    {
        /// <summary>规范化起点（Id 较小的一侧）。</summary>
        public City From;
        public City To;
        public readonly List<Cell> Cells = new List<Cell>(64);
        /// <summary>经过的口子 Id（按行进顺序，可能重复）。</summary>
        public readonly List<int> Gates = new List<int>(4);
        public int Cost;
        /// <summary>0 = 主路，1 = 备用路。</summary>
        public int Index;
    }

    /// <summary>一个相邻城对。</summary>
    public sealed class CityRoutePair
    {
        public City A;
        public City B;
    }

    /// <summary>城际路线缓存。</summary>
    public static class RouteCache
    {
        /// <summary>备用路最多是主路代价的多少倍（超过则视为绕路太远）。</summary>
        const float AlternateMaxCostRatio = 2.5f;

        /// <summary>屏蔽主路地格时的代价（足够大，但不溢出）。</summary>
        const int PathBlockPenalty = 1_000_000;

        /// <summary>单次 A* 的最大展开数（性能保底）。</summary>
        const int MaxExpansions = 120_000;

        /// <summary>备用路与主路"分离"的判定：连续多少格、至少相距多少格。</summary>
        const int MinDistinctRun = 4;
        const int DistinctDistance = 2;

        /// <summary>
        /// 路线算法参数指纹：调参（代价倍率 / 惩罚 / 分离段阈值）后自动变化，
        /// 与 <see cref="RouteCacheVersion.Current"/> 一起写入缓存签名，旧缓存随即失效。
        /// </summary>
        public static string ParameterFingerprint
        {
            get
            {
                return "ratioX10=" + (int)(AlternateMaxCostRatio * 10f)
                    + ";penalty=" + PathBlockPenalty
                    + ";run=" + MinDistinctRun
                    + ";dist=" + DistinctDistance
                    + ";k=2";
            }
        }

        static Scenario cachedScenario;
        static int width;
        static int height;
        static int cellCount;

        static readonly Dictionary<long, List<MapRoute>> cache = new Dictionary<long, List<MapRoute>>(128);
        static readonly List<CityRoutePair> adjacentPairs = new List<CityRoutePair>(128);
        static readonly HashSet<long> adjacentKeys = new HashSet<long>();

        // ===== 地形预计算（每个剧本一次） =====
        static Cell[] cells;
        /// <summary>每格 6 个邻居的线性索引，-1 表示越界。</summary>
        static int[] neighborIndex;
        static int[] stepCost;
        static bool[] landPassable;
        static int minStepCost = 1;

        // ===== 搜索复用数组（runId 标记，避免清零） =====
        static int[] gCost;
        static int[] prevCell;
        static int[] visitStamp;
        static int[] closedStamp;
        static int runId;

        // ===== 主路屏蔽表（penaltyRun 标记） =====
        static int[] penalty;
        static int[] penaltyStamp;
        static int penaltyRun;

        /// <summary>复用的开放列表（避免每次 A* 都重新分配堆数组）。</summary>
        static PriorityQueue<Cell, int> openQueue;

        static bool adjacentBuilt;
        static bool adjacentPrepared;
        static bool loadedFromCache;
        static int buildCursor;
        static double buildElapsedMs;
        static double lastBuildMs;
        static int multiRoutePairs;
        static int cachedRouteCount;
        static string statsText = "未构建";

        public static List<CityRoutePair> AdjacentPairs { get { return adjacentPairs; } }
        public static int PairCount { get { return adjacentPairs.Count; } }
        public static int MultiRoutePairs { get { return multiRoutePairs; } }
        public static int CachedRouteCount { get { return cachedRouteCount; } }
        public static double LastBuildMs { get { return lastBuildMs; } }
        public static string StatsText { get { return statsText; } }
        /// <summary>全量构建是否已完成。</summary>
        public static bool BuildComplete { get { return adjacentBuilt; } }
        /// <summary>本次数据是否来自磁盘缓存（而非现算）。</summary>
        public static bool LoadedFromCache { get { return loadedFromCache; } }
        /// <summary>当前缓存对应的剧本（用于剧本切换判定）。</summary>
        public static Scenario CachedScenario { get { return cachedScenario; } }
        /// <summary>已处理到的城对序号（构建中用于显示进度）。</summary>
        public static int BuildProgress { get { return buildCursor; } }

        public static void Clear()
        {
            cachedScenario = null;
            width = 0;
            height = 0;
            cellCount = 0;
            cache.Clear();
            adjacentPairs.Clear();
            adjacentKeys.Clear();
            // 城图拼接结果依赖相邻城对缓存，必须一起失效
            CityRouteTable.Clear();

            cells = null;
            neighborIndex = null;
            stepCost = null;
            landPassable = null;
            minStepCost = 1;

            gCost = null;
            prevCell = null;
            visitStamp = null;
            closedStamp = null;
            runId = 0;

            penalty = null;
            penaltyStamp = null;
            penaltyRun = 0;
            openQueue = null;

            adjacentBuilt = false;
            adjacentPrepared = false;
            loadedFromCache = false;
            buildCursor = 0;
            buildElapsedMs = 0;
            precomputeComplete = false;
            precomputeCursor = 0;
            lastBuildMs = 0;
            multiRoutePairs = 0;
            cachedRouteCount = 0;
            statsText = "未构建";
        }

        /// <summary>构建全部相邻城对的路线集（阻塞式，供测试/工具一次性调用）。</summary>
        public static void BuildAdjacent(Scenario scenario)
        {
            BuildAdjacent(scenario, -1f);
        }

        /// <summary>
        /// 分帧构建：budgetMs &lt;= 0 表示一次性做完；&gt; 0 表示本帧最多消耗约 budgetMs，
        /// 未完成时下次调用从断点继续。用于避免在游戏帧内一次性吃满 190ms。
        /// </summary>
        public static void BuildAdjacent(Scenario scenario, float budgetMs)
        {
            if (scenario == null || scenario.Map == null || scenario.citySet == null)
                return;
            // 读档是异步的：Scenario.Cur 已存在、地图已就绪，但城池可能还没补齐
            // CenterCell / NeighborList。此时构建只会得到"0 城对"，而且一旦
            // adjacentBuilt 置位就再也不会重试。这里先确认城池数据可用。
            if (!CityDataReady(scenario))
                return;
            EnsureScenario(scenario);
            if (adjacentBuilt)
                return;
            if (cells == null || cellCount <= 0)
                return;

            // 地形表预计算也按帧预算推进（65k 格一次做完约 25~35ms）。
            if (!precomputeComplete)
            {
                StepPrecompute(budgetMs);
                if (!precomputeComplete)
                {
                    statsText = "地形预计算 " + (precomputeCursor * 100 / cellCount) + "%";
                    return;
                }
            }

            ChokepointIndex.Ensure(scenario);

            if (!adjacentPrepared)
            {
                PreparePairs(scenario);
                adjacentPrepared = true;
                buildCursor = 0;
                buildElapsedMs = 0;
            }

            Stopwatch watch = Stopwatch.StartNew();
            int total = adjacentPairs.Count;
            while (buildCursor < total)
            {
                CityRoutePair pair = adjacentPairs[buildCursor];
                long key = PairKey(pair.A.Id, pair.B.Id);
                if (!cache.ContainsKey(key))
                    GetOrCompute(pair.A, pair.B);
                buildCursor++;
                if (budgetMs > 0f && watch.Elapsed.TotalMilliseconds >= budgetMs)
                    break;
            }
            watch.Stop();
            buildElapsedMs += watch.Elapsed.TotalMilliseconds;

            if (buildCursor >= total)
            {
                // 城池数据已由 CityDataReady 把关，走到这里视为完成（0 城对也完成）。
                adjacentBuilt = true;
                lastBuildMs = buildElapsedMs;
                RecomputeStats();
                statsText = "城对=" + total + " 多路=" + multiRoutePairs
                    + " 路线=" + cachedRouteCount + " 用时=" + lastBuildMs.ToString("F1") + "ms"
                    + " 算法=v" + RouteCacheVersion.Current;
                Sango.Log.Warning("[路线缓存] " + statsText);
                LogMultiRoutePairs();
                // 预热城图拼接（把首次 JIT / 建图开销挪到加载阶段，AI 帧内只做查表）
                CityRouteTable.Warmup();
            }
            else
            {
                RecomputeStats();
                statsText = "城对=" + total + " 进度=" + buildCursor + "/" + total
                    + " 多路=" + multiRoutePairs + " 路线=" + cachedRouteCount
                    + " 累计=" + buildElapsedMs.ToString("F1") + "ms";
            }
        }

        /// <summary>收集相邻城对（只做一次，真正的路线计算按帧推进）。</summary>
        static void PreparePairs(Scenario scenario)
        {
            adjacentPairs.Clear();
            adjacentKeys.Clear();
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive || city.CenterCell == null || city.NeighborList == null)
                    continue;
                for (int n = 0; n < city.NeighborList.Count; n++)
                {
                    City nb = city.NeighborList[n];
                    if (nb == null || !nb.IsAlive || nb.CenterCell == null)
                        continue;
                    long key = PairKey(city.Id, nb.Id);
                    if (!adjacentKeys.Add(key))
                        continue;

                    CityRoutePair pair = new CityRoutePair();
                    pair.A = city.Id <= nb.Id ? city : nb;
                    pair.B = city.Id <= nb.Id ? nb : city;
                    adjacentPairs.Add(pair);
                }
            }
        }

        /// <summary>按需取城对路线集（规范的 Id 小→大方向）。</summary>
        public static List<MapRoute> GetRoutes(City a, City b)
        {
            if (a == null || b == null || a == b || Scenario.Cur == null)
                return null;
            ChokepointIndex.Ensure(Scenario.Cur);
            EnsureScenario(Scenario.Cur);

            City from = a.Id <= b.Id ? a : b;
            City to = a.Id <= b.Id ? b : a;
            long key = PairKey(from.Id, to.Id);
            List<MapRoute> hit;
            if (cache.TryGetValue(key, out hit))
                return hit;

            // 从磁盘恢复的缓存只保存了结果，没有预计算地形表；
            // 只有真的出现未命中城对时才补算表。
            CompletePrecompute();
            return GetOrCompute(from, to);
        }

        /// <summary>
        /// 只查已缓存城对，**不触发**任何 A* / 地形预计算。
        /// 用于 AI 回合内的规划（出门定路线）：宁可这一对没有路线，也不在帧内临时算全表。
        /// </summary>
        /// <param name="a">城 A</param>
        /// <param name="b">城 B</param>
        /// <param name="routes">输出：缓存的路线集（可能是空列表）</param>
        /// <returns>是否命中缓存</returns>
        public static bool TryGetCachedRoutes(City a, City b, out List<MapRoute> routes)
        {
            routes = null;
            if (a == null || b == null || a == b)
                return false;
            City from = a.Id <= b.Id ? a : b;
            City to = a.Id <= b.Id ? b : a;
            return cache.TryGetValue(PairKey(from.Id, to.Id), out routes);
        }

        /// <summary>
        /// 从磁盘快照恢复路线缓存（加载地图时同步调用）。
        /// 不重新做地形预计算，命中城对直接返回；未命中城对再懒补。
        /// </summary>
        public static void Restore(Scenario scenario, List<CityRoutePair> pairs,
            Dictionary<long, List<MapRoute>> restoredRoutes, int multiCount, int routeCount, string stats)
        {
            Clear();
            if (scenario == null || scenario.Map == null)
                return;

            cachedScenario = scenario;
            width = scenario.Map.Width;
            height = scenario.Map.Height;
            cellCount = width * height;
            if (cellCount <= 0)
            {
                width = 0;
                height = 0;
                cellCount = 0;
                return;
            }

            // 只分配、不填充：命中缓存时是纯 O(1) 查询。
            cells = new Cell[cellCount];
            neighborIndex = new int[cellCount * 6];
            stepCost = new int[cellCount];
            landPassable = new bool[cellCount];
            gCost = new int[cellCount];
            prevCell = new int[cellCount];
            visitStamp = new int[cellCount];
            closedStamp = new int[cellCount];
            penalty = new int[cellCount];
            penaltyStamp = new int[cellCount];
            openQueue = new PriorityQueue<Cell, int>(4096);
            precomputeComplete = false;
            precomputeCursor = 0;
            minStepCost = 1;

            cache.Clear();
            adjacentPairs.Clear();
            adjacentKeys.Clear();

            if (pairs != null)
            {
                for (int i = 0; i < pairs.Count; i++)
                {
                    CityRoutePair pair = pairs[i];
                    if (pair == null || pair.A == null || pair.B == null)
                        continue;
                    adjacentPairs.Add(pair);
                    adjacentKeys.Add(PairKey(pair.A.Id, pair.B.Id));
                }
            }

            if (restoredRoutes != null)
            {
                foreach (KeyValuePair<long, List<MapRoute>> kv in restoredRoutes)
                {
                    if (kv.Value != null)
                        cache[kv.Key] = kv.Value;
                }
            }

            adjacentPrepared = true;
            adjacentBuilt = true;
            buildCursor = adjacentPairs.Count;
            buildElapsedMs = 0;
            lastBuildMs = 0;
            multiRoutePairs = multiCount;
            cachedRouteCount = routeCount;
            statsText = stats;
            loadedFromCache = true;
            // 预热城图拼接（把首次 JIT / 建图开销挪到加载阶段，AI 帧内只做查表）
            CityRouteTable.Warmup();
        }

        static List<MapRoute> GetOrCompute(City from, City to)
        {
            long key = PairKey(from.Id, to.Id);
            List<MapRoute> routes;
            if (cache.TryGetValue(key, out routes))
                return routes;

            routes = ComputeRoutes(from, to);
            cache[key] = routes;

            if (routes != null && routes.Count >= 2)
                multiRoutePairs++;
            cachedRouteCount += routes != null ? routes.Count : 0;
            return routes;
        }

        static List<MapRoute> ComputeRoutes(City from, City to)
        {
            List<MapRoute> routes = new List<MapRoute>(2);
            if (from == null || to == null || from.CenterCell == null || to.CenterCell == null)
                return routes;

            int start = IndexOf(from.CenterCell);
            int goal = IndexOf(to.CenterCell);
            if (start < 0 || goal < 0 || start == goal)
                return routes;

            List<Cell> primaryCells;
            int primaryCost;
            if (!FindPath(from, to, start, goal, false, out primaryCells, out primaryCost))
                return routes;

            MapRoute primary = MakeRoute(from, to, primaryCells, primaryCost, 0);
            routes.Add(primary);
            if (primaryCells.Count <= 2)
                return routes;                       // 距离极近，谈不上第二条路

            // P1 的备用路不再依赖"必须经过窄口"：
            // 直接把主路地格整体拉黑（保留起点/终点），再跑一次。
            // 这样即使两座城之间是开阔地/宽谷（没有 ≤2 邻格的口子），
            // 只要地图上确实存在另一条可走的路，也能被找出来。
            BeginPenaltyRun();
            for (int i = 1; i < primaryCells.Count - 1; i++)
            {
                int idx = IndexOf(primaryCells[i]);
                if (idx >= 0)
                {
                    penalty[idx] = PathBlockPenalty;
                    penaltyStamp[idx] = penaltyRun;
                }
            }

            List<Cell> altCells;
            int altCost;
            if (!FindPath(from, to, start, goal, true, out altCells, out altCost))
                return routes;
            if ((long)altCost > (long)(primaryCost * AlternateMaxCostRatio))
                return routes;
            // 只绕开一两格就回到主路，属于"平行线"，不算真正的备用路。
            if (!IsStructurallyDistinct(primaryCells, altCells))
                return routes;

            routes.Add(MakeRoute(from, to, altCells, altCost, 1));
            return routes;
        }

        /// <summary>备用路必须有一段连续地格与主路相距 ≥DistinctDistance。</summary>
        static bool IsStructurallyDistinct(List<Cell> primary, List<Cell> alt)
        {
            int run = 0;
            for (int i = 0; i < alt.Count; i++)
            {
                Cell cell = alt[i];
                int nearest = int.MaxValue;
                for (int j = 0; j < primary.Count; j++)
                {
                    int d = cell.Distance(primary[j]);
                    if (d < nearest)
                        nearest = d;
                }

                if (nearest >= DistinctDistance)
                {
                    if (++run >= MinDistinctRun)
                        return true;
                }
                else
                {
                    run = 0;
                }
            }
            return false;
        }

        static MapRoute MakeRoute(City from, City to, List<Cell> cells, int cost, int index)
        {
            MapRoute route = new MapRoute();
            route.From = from;
            route.To = to;
            route.Cost = cost;
            route.Index = index;
            route.Cells.AddRange(cells);

            int lastGate = -1;
            for (int i = 0; i < cells.Count; i++)
            {
                int gate = ChokepointIndex.GetPortalId(cells[i]);
                if (gate >= 0 && gate != lastGate)
                {
                    route.Gates.Add(gate);
                    lastGate = gate;
                }
            }
            return route;
        }

        // ============================ A* ============================

        static bool FindPath(City from, City to, int start, int goal, bool usePenalty,
            out List<Cell> path, out int cost)
        {
            path = null;
            cost = int.MaxValue;
            if (width <= 0 || height <= 0 || cells == null)
                return false;

            // 先限定两城包围盒；失败再放宽，避免个别城对因绕山需要更大范围。
            if (FindPathInBox(from, to, start, goal, usePenalty, 30, out path, out cost))
                return true;
            if (FindPathInBox(from, to, start, goal, usePenalty, 60, out path, out cost))
                return true;
            return false;
        }

        static bool FindPathInBox(City from, City to, int start, int goal, bool usePenalty,
            int margin, out List<Cell> path, out int cost)
        {
            path = null;
            cost = int.MaxValue;

            int minX = Math.Min(from.CenterCell.x, to.CenterCell.x) - margin;
            int maxX = Math.Max(from.CenterCell.x, to.CenterCell.x) + margin;
            int minY = Math.Min(from.CenterCell.y, to.CenterCell.y) - margin;
            int maxY = Math.Max(from.CenterCell.y, to.CenterCell.y) + margin;
            if (minX < 0) minX = 0;
            if (minY < 0) minY = 0;
            if (maxX >= width) maxX = width - 1;
            if (maxY >= height) maxY = height - 1;

            BeginRun();
            Sango.Hexagon.Hex goalCub = cells[goal].Cub;

            gCost[start] = 0;
            prevCell[start] = -1;
            visitStamp[start] = runId;

            PriorityQueue<Cell, int> open = openQueue;
            if (open == null)
                return false;
            open.Clear();
            open.Enqueue(cells[start], Heuristic(start, goalCub));

            bool found = false;
            int expansions = 0;
            while (open.Count > 0)
            {
                Cell cur;
                int priority;
                if (!open.TryDequeue(out cur, out priority))
                    break;
                int curIdx = cur.y * width + cur.x;
                if (visitStamp[curIdx] != runId || closedStamp[curIdx] == runId)
                    continue;
                closedStamp[curIdx] = runId;
                if (curIdx == goal)
                {
                    found = true;
                    break;
                }
                if (++expansions > MaxExpansions)
                    break;

                int gCur = gCost[curIdx];
                for (int d = 0; d < 6; d++)
                {
                    int nbIdx = neighborIndex[curIdx * 6 + d];
                    if (nbIdx < 0)
                        continue;

                    int nx = nbIdx % width;
                    int ny = nbIdx / width;
                    if (nx < minX || nx > maxX || ny < minY || ny > maxY)
                        continue;
                    if (closedStamp[nbIdx] == runId)
                        continue;
                    if (!CanEnter(nbIdx, goal, from, to))
                        continue;

                    int step = stepCost[nbIdx];
                    if (usePenalty && penaltyStamp[nbIdx] == penaltyRun)
                        step += penalty[nbIdx];

                    long newG = (long)gCur + step;
                    if (newG > int.MaxValue)
                        continue;
                    if (visitStamp[nbIdx] == runId && newG >= gCost[nbIdx])
                        continue;

                    visitStamp[nbIdx] = runId;
                    gCost[nbIdx] = (int)newG;
                    prevCell[nbIdx] = curIdx;

                    long f = newG + Heuristic(nbIdx, goalCub);
                    open.Enqueue(cells[nbIdx], f > int.MaxValue ? int.MaxValue : (int)f);
                }
            }

            if (!found)
                return false;

            cost = gCost[goal];
            List<Cell> rev = new List<Cell>(64);
            int node = goal;
            int guard = 0;
            while (node >= 0 && guard++ <= cellCount)
            {
                Cell cell = cells[node];
                if (cell == null)
                    return false;
                rev.Add(cell);
                if (node == start)
                    break;
                node = prevCell[node];
            }
            if (node != start)
                return false;
            rev.Reverse();
            path = rev;
            return true;
        }

        /// <summary>A* 启发式：六边形距离 × 全局最小步进代价。</summary>
        static int Heuristic(int idx, Sango.Hexagon.Hex goalCub)
        {
            if (minStepCost <= 0)
                return 0;
            int distance = cells[idx].Cub.Distance(goalCub);
            return minStepCost == 1 ? distance : distance * minStepCost;
        }

        static bool CanEnter(int idx, int goalIdx, City from, City to)
        {
            if (idx == goalIdx)
                return true;

            Cell cell = cells[idx];
            if (cell == null)
                return false;

            // 城池占地是 radius=2 的整片格（含中心与内外圈），整片都挂了 building=City。
            // 只按键"building is City 即不可入"会把出发城/目标城自己也封死，
            // 结果是所有城对都算不出路线。这里放行出发城与目标城的占地格；
            // 第三座城仍然视为障碍（相邻城对不需要穿城）。
            City owner = cell.building as City;
            if (owner != null)
                return owner == from || owner == to;

            return landPassable[idx];
        }

        // ============================ 维护 ============================

        /// <summary>城池关键字段是否已就绪（读档早期可能还是空壳）。</summary>
        static bool CityDataReady(Scenario scenario)
        {
            if (scenario.citySet == null)
                return false;
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city != null && city.IsAlive && city.CenterCell != null && city.NeighborList != null)
                    return true;
            }
            return false;
        }

        static bool precomputeComplete;
        static int precomputeCursor;

        static void EnsureScenario(Scenario scenario)
        {
            if (cachedScenario == scenario && cells != null)
                return;
            Clear();
            cachedScenario = scenario;
            if (scenario == null || scenario.Map == null)
                return;

            width = scenario.Map.Width;
            height = scenario.Map.Height;
            cellCount = width * height;
            if (cellCount <= 0)
            {
                width = 0;
                height = 0;
                cellCount = 0;
                return;
            }

            cells = new Cell[cellCount];
            neighborIndex = new int[cellCount * 6];
            stepCost = new int[cellCount];
            landPassable = new bool[cellCount];

            gCost = new int[cellCount];
            prevCell = new int[cellCount];
            visitStamp = new int[cellCount];
            closedStamp = new int[cellCount];

            penalty = new int[cellCount];
            penaltyStamp = new int[cellCount];
            openQueue = new PriorityQueue<Cell, int>(4096);

            runId = 0;
            penaltyRun = 0;
            minStepCost = int.MaxValue;
            precomputeCursor = 0;
            precomputeComplete = false;
        }

        /// <summary>按帧预算推进地形表预计算；budgetMs &lt;= 0 表示一次做完。</summary>
        static void StepPrecompute(float budgetMs)
        {
            if (precomputeComplete || cells == null || cachedScenario == null)
                return;

            Scenario scenario = cachedScenario;
            Stopwatch watch = Stopwatch.StartNew();
            int processed = 0;
            while (precomputeCursor < cellCount)
            {
                FillCell(scenario, precomputeCursor);
                precomputeCursor++;
                processed++;
                // 至少处理 2048 格再检查一次预算，摊薄 Stopwatch 调用开销。
                if ((processed & 2047) == 0 && budgetMs > 0f
                    && watch.Elapsed.TotalMilliseconds >= budgetMs)
                    break;
            }

            if (precomputeCursor >= cellCount)
            {
                precomputeComplete = true;
                if (minStepCost == int.MaxValue)
                    minStepCost = 1;
            }
        }

        static void CompletePrecompute()
        {
            if (precomputeComplete || cells == null || cachedScenario == null)
                return;
            StepPrecompute(-1f);
        }

        static void FillCell(Scenario scenario, int idx)
        {
            int x = idx % width;
            int y = idx / width;
            Cell cell = scenario.Map.GetCell(x, y);
            cells[idx] = cell;
            if (cell == null)
            {
                for (int d = 0; d < 6; d++)
                    neighborIndex[idx * 6 + d] = -1;
                return;
            }

            int cost = cell.TerrainType == null
                ? 10
                : (cell.TerrainType.baseCost > 0 ? cell.TerrainType.baseCost : 1);
            stepCost[idx] = cost;
            if (cost < minStepCost)
                minStepCost = cost;

            landPassable[idx] = ChokepointIndex.IsLandPassable(cell);

            for (int d = 0; d < 6; d++)
            {
                Sango.Hexagon.Hex hc = cell.Cub.Neighbor(d);
                Sango.Hexagon.Coord co = Sango.Hexagon.Coord.OffsetFromCube(hc);
                int nx = co.col;
                int ny = co.row;
                neighborIndex[idx * 6 + d] =
                    (nx >= 0 && nx < width && ny >= 0 && ny < height)
                        ? ny * width + nx
                        : -1;
            }
        }

        static void BeginRun()
        {
            runId++;
            if (runId == int.MaxValue)
            {
                Array.Clear(visitStamp, 0, visitStamp.Length);
                Array.Clear(closedStamp, 0, closedStamp.Length);
                runId = 1;
            }
        }

        static void BeginPenaltyRun()
        {
            penaltyRun++;
            if (penaltyRun == int.MaxValue)
            {
                Array.Clear(penaltyStamp, 0, penaltyStamp.Length);
                penaltyRun = 1;
            }
        }

        static int IndexOf(Cell cell)
        {
            if (cell == null || width <= 0 || height <= 0)
                return -1;
            int x = cell.x;
            int y = cell.y;
            if (x < 0 || y < 0 || x >= width || y >= height)
                return -1;
            return y * width + x;
        }

        static long PairKey(int a, int b)
        {
            int lo = Math.Min(a, b);
            int hi = Math.Max(a, b);
            return ((long)lo << 32) | (uint)hi;
        }

        static void RecomputeStats()
        {
            multiRoutePairs = 0;
            cachedRouteCount = 0;
            foreach (KeyValuePair<long, List<MapRoute>> kv in cache)
            {
                if (kv.Value == null)
                    continue;
                cachedRouteCount += kv.Value.Count;
                if (kv.Value.Count >= 2)
                    multiRoutePairs++;
            }
        }

        static void LogMultiRoutePairs()
        {
            int logged = 0;
            for (int i = 0; i < adjacentPairs.Count && logged < 20; i++)
            {
                CityRoutePair pair = adjacentPairs[i];
                List<MapRoute> routes;
                if (!cache.TryGetValue(PairKey(pair.A.Id, pair.B.Id), out routes) || routes == null || routes.Count < 2)
                    continue;

                logged++;
                Sango.Log.Warning("[路线缓存] 多路 " + DescribePair(pair, routes));
            }

            // 武威专项：单独遍历，避免被"只打印前 20 条"截断。
            bool wuweiFound = false;
            for (int i = 0; i < adjacentPairs.Count; i++)
            {
                CityRoutePair pair = adjacentPairs[i];
                if (!IsWuwei(pair.A) && !IsWuwei(pair.B))
                    continue;

                wuweiFound = true;
                List<MapRoute> routes;
                cache.TryGetValue(PairKey(pair.A.Id, pair.B.Id), out routes);
                if (routes == null || routes.Count == 0)
                    Sango.Log.Warning("[路线缓存] 武威专项：" + pair.A.Name + " <-> " + pair.B.Name + " 无可行路线");
                else
                    Sango.Log.Warning("[路线缓存] 武威专项：" + DescribePair(pair, routes));
            }
            if (!wuweiFound)
                Sango.Log.Warning("[路线缓存] 武威专项：本剧本中没有找到武威相关城对。");
        }

        static bool IsWuwei(City city)
        {
            return city != null && city.Name != null && city.Name.Contains("武威");
        }

        static string DescribePair(CityRoutePair pair, List<MapRoute> routes)
        {
            string line = pair.A.Name + " <-> " + pair.B.Name + "：" + routes.Count + " 条";
            for (int r = 0; r < routes.Count; r++)
            {
                MapRoute route = routes[r];
                line += " | 路" + (r + 1) + " cost=" + route.Cost
                    + " 口子=[" + string.Join(",", route.Gates) + "]"
                    + " 格数=" + route.Cells.Count;
            }
            return line;
        }
    }
}
