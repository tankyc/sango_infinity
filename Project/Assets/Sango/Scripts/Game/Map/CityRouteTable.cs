/*
 * 文件名：CityRouteTable.cs
 * 描述：城际多跳“行军走廊”表。
 *
 * 背景：RouteCache 只保存**相邻城对**的 K=2 路线。部队要打的目标城往往隔好几跳，
 * 直接对目标城跑 A* 就是每回合一次全图寻路（性能热点）。
 *
 * 本表在相邻城对路线之上做一次城图最短路，把多段 MapRoute 拼成一条 cell 序列：
 *   · 城图节点 = 城池，边 = RouteCache.AdjacentPairs；
 *   · 边的代价 = 该城对主路代价（稳定，不随主/备切换抖动）；
 *   · 中间站只允许“己方 / 盟友”城池 —— 与项目既有规则一致（普通城池要绕行），
 *     出发城与目标城不受此限。
 *
 * 输出是**向导走廊**，不是逐格占位队列：部队只取走廊上本回合可达的最远锚点，
 * 真正落脚仍由 Troop.TryMoveToCell 原有的“空 CanStay 格分散”逻辑决定。
 *
 * 性能要点：城图的边代价在**建表时算一次**并缓存；
 * 之后每次规划只做 O(城数²) 的小规模最短路 + 每段一次 O(1) 的路线查表。
 */

using System;
using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>城际多跳路线表（相邻城对路线之上的城图拼接）。</summary>
    public static class CityRouteTable
    {
        /// <summary>单条走廊最多保存多少格（性能保底）。</summary>
        const int MaxGuideCells = 4096;

        /// <summary>城图最多展开多少节点（性能保底）。</summary>
        const int MaxCityExpansions = 256;

        sealed class CityEdge
        {
            public City City;
            public int Cost;
        }

        // 只缓存“相邻城对代价”图：它是地形决定的，稳定不变。
        // 多跳走廊不缓存 —— 城池易主会改变“中间站能否借道”，每次重建只需 ~0.02ms，
        // 用一点点计算换掉“走过期路线”的风险。
        static readonly Dictionary<int, List<CityEdge>> adjacency = new Dictionary<int, List<CityEdge>>(64);
        static bool adjacencyBuilt;

        public static void Clear()
        {
            adjacency.Clear();
            adjacencyBuilt = false;
        }

        /// <summary>
        /// 预热：建城图 + 触发一次路线拼接，把 JIT / 首次分配从 AI 帧里挪到加载阶段。
        /// 路线缓存完成（现算或读盘）后调用一次即可。
        /// </summary>
        public static void Warmup()
        {
            if (RouteCache.PairCount == 0)
                return;
            EnsureAdjacency();
            List<CityRoutePair> pairs = RouteCache.AdjacentPairs;
            for (int i = 0; i < pairs.Count && i < 3; i++)
            {
                bool usedAlternate;
                GetGuide(pairs[i].A, pairs[i].B, null, i == 2, out usedAlternate);
            }
        }

        /// <summary>
        /// 取 from → to 的走廊（cell 线性索引序列，已裁掉出发城 / 目标城的占地格）。
        /// </summary>
        /// <param name="from">出发城</param>
        /// <param name="to">目标城</param>
        /// <param name="self">行军方势力（决定中间站能否借道；可为 null 表示不限制）</param>
        /// <param name="preferAlternate">优先走备用路（每一跳能备用就备用，没有就回主路）</param>
        /// <param name="usedAlternate">是否至少有一跳真的走了备用路</param>
        /// <returns>走廊；无可用城路时返回 null</returns>
        public static int[] GetGuide(City from, City to, Force self, bool preferAlternate,
            out bool usedAlternate)
        {
            usedAlternate = false;
            if (from == null || to == null || from == to)
                return null;
            Scenario sc = Scenario.Cur;
            if (sc == null || sc.Map == null || RouteCache.PairCount == 0)
                return null;

            EnsureAdjacency();
            List<City> cityPath = FindCityPath(from, to, self);
            if (cityPath == null || cityPath.Count < 2)
                return null;

            List<int> guide = new List<int>(128);
            int width = sc.Map.Width;
            for (int i = 0; i + 1 < cityPath.Count; i++)
            {
                City a = cityPath[i];
                City b = cityPath[i + 1];
                List<MapRoute> routes;
                if (!RouteCache.TryGetCachedRoutes(a, b, out routes) || routes == null || routes.Count == 0)
                    return null;                    // 只查缓存，绝不在帧内触发 A*

                int want = preferAlternate ? 1 : 0;
                MapRoute route = null;
                for (int r = 0; r < routes.Count; r++)
                {
                    if (routes[r] != null && routes[r].Index == want)
                    {
                        route = routes[r];
                        break;
                    }
                }
                if (route == null)
                {
                    for (int r = 0; r < routes.Count; r++)
                    {
                        if (routes[r] != null) { route = routes[r]; break; }
                    }
                }
                if (route == null || route.Cells == null || route.Cells.Count == 0)
                    return null;
                if (route.Index > 0)
                    usedAlternate = true;

                bool forward = route.From == a;
                for (int c = 0; c < route.Cells.Count; c++)
                {
                    Cell cell = forward ? route.Cells[c] : route.Cells[route.Cells.Count - 1 - c];
                    if (cell == null)
                        continue;
                    int idx = cell.y * width + cell.x;
                    if (guide.Count > 0 && guide[guide.Count - 1] == idx)
                        continue;                       // 相邻两段在城中心重叠
                    guide.Add(idx);
                    if (guide.Count > MaxGuideCells)
                        return null;
                }
            }

            // 裁掉首尾的城池占地格：目标城格大多不可停留 / 不可进入，
            // 走廊结束在“城门口”，剩下的交给 TryMoveToCity / TryCloseTo 处理。
            int start = 0;
            int end = guide.Count - 1;
            while (start < end && IsFootprint(guide[start], from, sc.Map))
                start++;
            while (end > start && IsFootprint(guide[end], to, sc.Map))
                end--;
            if (end - start + 1 < 2)
                return null;

            int[] result = new int[end - start + 1];
            for (int i = 0; i < result.Length; i++)
                result[i] = guide[start + i];

            return result;
        }

        static bool IsFootprint(int index, City city, Map map)
        {
            if (map == null || city == null)
                return false;
            int width = map.Width;
            if (width <= 0)
                return false;
            Cell cell = map.GetCell(index % width, index / width);
            return cell != null && cell.building == city;
        }

        /// <summary>
        /// 城图最短路：边权取相邻城对主路代价；中间站只允许己方 / 盟友城池。
        /// </summary>
        static List<City> FindCityPath(City from, City to, Force self)
        {
            if (!adjacency.ContainsKey(from.Id) || !adjacency.ContainsKey(to.Id))
                return null;

            Dictionary<City, int> dist = new Dictionary<City, int>(64);
            Dictionary<City, City> prev = new Dictionary<City, City>(64);
            HashSet<City> visited = new HashSet<City>();
            List<City> open = new List<City>(32);

            dist[from] = 0;
            open.Add(from);
            int expanded = 0;

            while (open.Count > 0 && expanded < MaxCityExpansions)
            {
                int best = 0;
                for (int i = 1; i < open.Count; i++)
                {
                    if (dist[open[i]] < dist[open[best]])
                        best = i;
                }
                City current = open[best];
                open.RemoveAt(best);
                if (!visited.Add(current))
                    continue;
                expanded++;

                if (current == to)
                    break;

                List<CityEdge> neighbors;
                if (!adjacency.TryGetValue(current.Id, out neighbors))
                    continue;

                for (int i = 0; i < neighbors.Count; i++)
                {
                    CityEdge edge = neighbors[i];
                    City next = edge.City;
                    if (next == null || visited.Contains(next))
                        continue;
                    // 中间站借道规则：只有己方 / 盟友城池能作为通路（出发城与目标城不受限）
                    if (next != to && !CanPassThroughCity(next, self))
                        continue;

                    int nd = dist[current] + edge.Cost;
                    int old;
                    if (dist.TryGetValue(next, out old) && old <= nd)
                        continue;
                    dist[next] = nd;
                    prev[next] = current;
                    if (!open.Contains(next))
                        open.Add(next);
                }
            }

            if (!dist.ContainsKey(to))
                return null;

            List<City> path = new List<City>(16);
            City cursor = to;
            while (cursor != null)
            {
                path.Add(cursor);
                if (cursor == from)
                    break;
                City parent;
                if (!prev.TryGetValue(cursor, out parent))
                    return null;
                cursor = parent;
            }
            path.Reverse();
            return path.Count >= 2 ? path : null;
        }

        static bool CanPassThroughCity(City city, Force self)
        {
            if (city == null || !city.IsAlive)
                return false;
            // self 为 null 时不限制（仅用于诊断 / 工具调用）
            if (self == null)
                return true;
            if (city.BelongForce == self)
                return true;
            return city.BelongForce != null && self.IsAlliance(city.BelongForce);
        }

        static void EnsureAdjacency()
        {
            if (adjacencyBuilt)
                return;
            adjacencyBuilt = true;
            adjacency.Clear();

            List<CityRoutePair> pairs = RouteCache.AdjacentPairs;
            for (int i = 0; i < pairs.Count; i++)
            {
                CityRoutePair pair = pairs[i];
                if (pair == null || pair.A == null || pair.B == null)
                    continue;

                List<MapRoute> routes;
                if (!RouteCache.TryGetCachedRoutes(pair.A, pair.B, out routes)
                    || routes == null || routes.Count == 0)
                    continue;

                int cost = routes[0] != null && routes[0].Cost > 0 ? routes[0].Cost : 1;
                AddNeighbor(pair.A, pair.B, cost);
                AddNeighbor(pair.B, pair.A, cost);
            }
        }

        static void AddNeighbor(City city, City neighbor, int cost)
        {
            List<CityEdge> list;
            if (!adjacency.TryGetValue(city.Id, out list))
            {
                list = new List<CityEdge>(6);
                adjacency[city.Id] = list;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].City == neighbor)
                    return;
            }
            CityEdge edge = new CityEdge();
            edge.City = neighbor;
            edge.Cost = cost;
            list.Add(edge);
        }
    }
}
