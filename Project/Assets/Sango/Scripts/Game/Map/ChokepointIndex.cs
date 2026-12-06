/*
 * 文件名：ChokepointIndex.cs
 * 描述：窄口（山口 / 关隘 / 渡口）索引 —— 城市多路径分析的基础设施（P0）。
 *
 * 做什么：
 *   1. 开局扫描全图，把"可通行邻格 ≤ 2"的格子标记为窄口格；
 *   2. 把相邻的窄口格聚类成一个 Portal（一个口子），例如武威的两个山口；
 *   3. 提供 Cell → Portal 的 O(1) 查询，供路线缓存标记"这条路走的是哪个口子"。
 *
 * 边界：
 *   · 只做静态地形，不考虑部队 / ZOC / 建筑归属（这些是运行时风险，不在索引里）；
 *   · 水域不参与（P0/P1 先只管陆路）；
 *   · 城中心与城 1 环不算口子，否则每座城都会变成一个"口子"。
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Sango.Core
{
    /// <summary>一个窄口/关隘（相邻窄格聚类的产物）。</summary>
    public sealed class MapPortal
    {
        public int Id;
        public Cell Center;
        public readonly List<Cell> Cells = new List<Cell>(8);
        /// <summary>口子内最窄处的可通行邻格数（1 = 单格咽喉）。</summary>
        public int MinPassableNeighbors;
        /// <summary>口子内是否含建筑（关隘 / 港口等）。</summary>
        public bool HasBuilding;
    }

    /// <summary>窄口索引。</summary>
    public static class ChokepointIndex
    {
        static readonly List<MapPortal> portals = new List<MapPortal>();
        static int[] portalByCell;
        static int width;
        static int height;
        static Scenario cachedScenario;

        public static List<MapPortal> Portals { get { return portals; } }
        public static int NarrowCellCount { get; private set; }
        public static int PortalCount { get { return portals.Count; } }
        public static double BuildMs { get; private set; }
        public static string LastStats { get; private set; } = "未构建";

        /// <summary>窄口判定阈值：可通行邻格 ≤ 此值。</summary>
        public const int NarrowMaxPassableNeighbors = 2;

        /// <summary>
        /// 窄口算法的参数指纹。改动阈值 / BFS / 城环排除规则后，
        /// 这里的内容会自动变化，从而让路线缓存失效。
        /// </summary>
        public static string ParameterFingerprint
        {
            get { return "narrowMax=" + NarrowMaxPassableNeighbors + ";bfs=6;cityRing=1"; }
        }

        public static void Clear()
        {
            portals.Clear();
            portalByCell = null;
            width = 0;
            height = 0;
            cachedScenario = null;
            NarrowCellCount = 0;
            BuildMs = 0;
            LastStats = "未构建";
        }

        /// <summary>建立 / 复用本剧本的窄口索引。</summary>
        public static void Ensure(Scenario scenario)
        {
            if (scenario == null)
                return;
            if (cachedScenario == scenario && portalByCell != null)
                return;
            Build(scenario);
        }

        /// <summary>取某格所属口子；不属于任何口子返回 null。</summary>
        public static MapPortal GetPortal(Cell cell)
        {
            int id = GetPortalId(cell);
            return id >= 0 && id < portals.Count ? portals[id] : null;
        }

        public static int GetPortalId(Cell cell)
        {
            if (cell == null || portalByCell == null || width <= 0 || height <= 0)
                return -1;
            int x = cell.x;
            int y = cell.y;
            if (x < 0 || y < 0 || x >= width || y >= height)
                return -1;
            return portalByCell[y * width + x];
        }

        /// <summary>
        /// 从持久化快照恢复窄口索引（加载地图时同步调用）。
        /// 不重新扫描全图，只把 Cell 引用重新挂回 Map。
        /// </summary>
        public static void Restore(Scenario scenario, List<MapPortal> source, int narrowCellCount, string stats)
        {
            Clear();
            if (scenario == null || scenario.Map == null || source == null)
                return;

            cachedScenario = scenario;
            width = scenario.Map.Width;
            height = scenario.Map.Height;
            int count = width * height;
            if (count <= 0)
                return;

            portalByCell = new int[count];
            for (int i = 0; i < count; i++)
                portalByCell[i] = -1;

            for (int i = 0; i < source.Count; i++)
            {
                MapPortal portal = source[i];
                if (portal == null)
                    continue;
                portal.Id = portals.Count;
                portals.Add(portal);
                for (int c = 0; c < portal.Cells.Count; c++)
                {
                    Cell cell = portal.Cells[c];
                    if (cell == null)
                        continue;
                    int idx = cell.y * width + cell.x;
                    if (idx >= 0 && idx < count)
                        portalByCell[idx] = portal.Id;
                }
            }

            NarrowCellCount = narrowCellCount;
            BuildMs = 0;
            LastStats = string.IsNullOrEmpty(stats)
                ? ("缓存加载 窄口格=" + narrowCellCount + " 口子=" + portals.Count)
                : stats;
        }

        static void Build(Scenario scenario)
        {
            Stopwatch watch = Stopwatch.StartNew();
            Clear();
            cachedScenario = scenario;

            Map map = scenario.Map;
            if (map == null || map.Width <= 0 || map.Height <= 0)
            {
                LastStats = "地图未就绪";
                return;
            }

            width = map.Width;
            height = map.Height;
            int n = width * height;
            portalByCell = new int[n];
            for (int i = 0; i < n; i++)
                portalByCell[i] = -1;

            bool[] passable = new bool[n];
            bool[] narrow = new bool[n];
            bool[] cityRing = new bool[n];

            // ① 城中心 + 1 环：不作为口子（城门口的道路不算"山口"）。
            if (scenario.citySet != null)
            {
                for (int i = 0; i < scenario.citySet.Count; i++)
                {
                    City city = scenario.citySet[i];
                    if (city == null || !city.IsAlive || city.CenterCell == null)
                        continue;
                    MarkCell(cityRing, city.CenterCell);
                    for (int d = 0; d < 6; d++)
                        MarkCell(cityRing, city.CenterCell.GetNeighbor(d));
                }
            }

            // ② 可通行格（陆地）。
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    Cell cell = map.GetCell(x, y);
                    if (cell == null)
                        continue;
                    passable[y * width + x] = IsLandPassable(cell);
                }
            }

            // ③ 窄口格：可通行邻格 ≤ 2，且不在城环、不是城中心。
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int idx = y * width + x;
                    if (!passable[idx] || cityRing[idx])
                        continue;
                    Cell cell = map.GetCell(x, y);
                    if (cell == null || cell.building is City)
                        continue;

                    int neighbors = 0;
                    for (int d = 0; d < 6; d++)
                    {
                        Cell nb = cell.GetNeighbor(d);
                        int ni = IndexOf(nb);
                        if (ni >= 0 && passable[ni])
                            neighbors++;
                    }
                    if (neighbors <= NarrowMaxPassableNeighbors)
                    {
                        narrow[idx] = true;
                        NarrowCellCount++;
                    }
                }
            }

            // ④ 相邻窄口格聚类成 Portal（6 邻 BFS）。
            bool[] visited = new bool[n];
            Queue<int> queue = new Queue<int>();
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int start = y * width + x;
                    if (!narrow[start] || visited[start])
                        continue;

                    MapPortal portal = new MapPortal();
                    portal.Id = portals.Count;
                    portal.MinPassableNeighbors = int.MaxValue;

                    queue.Clear();
                    queue.Enqueue(start);
                    visited[start] = true;

                    while (queue.Count > 0)
                    {
                        int idx = queue.Dequeue();
                        Cell cell = map.GetCell(idx % width, idx / width);
                        if (cell == null)
                            continue;

                        if (portal.Cells.Count < 256)
                            portal.Cells.Add(cell);
                        if (portal.Center == null)
                            portal.Center = cell;
                        if (cell.building != null)
                            portal.HasBuilding = true;

                        int nbCount = 0;
                        for (int d = 0; d < 6; d++)
                        {
                            Cell nb = cell.GetNeighbor(d);
                            int ni = IndexOf(nb);
                            if (ni < 0 || !passable[ni])
                                continue;
                            nbCount++;
                            if (narrow[ni] && !visited[ni])
                            {
                                visited[ni] = true;
                                queue.Enqueue(ni);
                            }
                        }
                        if (nbCount < portal.MinPassableNeighbors)
                            portal.MinPassableNeighbors = nbCount;
                    }

                    if (portal.MinPassableNeighbors == int.MaxValue)
                        portal.MinPassableNeighbors = 0;
                    for (int i = 0; i < portal.Cells.Count; i++)
                    {
                        int idx = IndexOf(portal.Cells[i]);
                        if (idx >= 0)
                            portalByCell[idx] = portal.Id;
                    }
                    if (portal.Cells.Count > 0)
                        portals.Add(portal);
                }
            }

            watch.Stop();
            BuildMs = watch.Elapsed.TotalMilliseconds;
            LastStats = "窄口格=" + NarrowCellCount + " 口子=" + portals.Count
                + " 用时=" + BuildMs.ToString("F1") + "ms";
            Sango.Log.Warning("[窄口索引] " + LastStats);
        }

        public static bool IsLandPassable(Cell cell)
        {
            if (cell == null || cell.TerrainType == null)
                return false;
            return cell.moveAble && cell.TerrainType.moveable && !cell.TerrainType.isWater;
        }

        static void MarkCell(bool[] flags, Cell cell)
        {
            int idx = IndexOf(cell);
            if (idx >= 0)
                flags[idx] = true;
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
    }
}
