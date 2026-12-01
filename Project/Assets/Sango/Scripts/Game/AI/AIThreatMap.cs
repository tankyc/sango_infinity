/*
 * 文件名：AIThreatMap.cs
 * 描述：威胁图（方案 7.1.1 边的通行风险 / 7.5.2 区域控制 / Phase 6）。
 *
 * 做法：为每个势力构建一张"格级威胁"稀疏表 ——
 *   遍历所有敌对部队，以自身格为中心、威胁半径内累加其攻击力。
 *   同一回合内第一次访问时惰性构建，之后 O(1) 查询。
 *
 * 消费方：
 *   · FrontPlanner：目标城周边威胁越高，攻坚成本越高，评分相应下调；
 *   · TacticalCoordinator：纯移动候选若落入高威胁格，轻度降权，减少"往枪口上撞"。
 *
 * 关闭 useThreatMap 时所有查询返回 0，行为完全回到旧路径。
 */

using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>按势力缓存的格级威胁图。</summary>
    public static class AIThreatMap
    {
        sealed class ForceThreat
        {
            public readonly Dictionary<long, int> cells = new Dictionary<long, int>(256);
            public int max;
        }

        static readonly Dictionary<int, ForceThreat> maps = new Dictionary<int, ForceThreat>(16);
        static int turn = -1;

        // BFS 复用缓冲：避免为每支敌军每次构建威胁图都分配临时队列 / 闭包。
        static readonly HashSet<long> visitBuffer = new HashSet<long>();
        static Cell[] queueCells = new Cell[256];
        static int[] queueDepth = new int[256];

        /// <summary>回合切换：清空缓存。</summary>
        public static void BeginTurn(int currentTurn)
        {
            if (turn == currentTurn)
                return;
            turn = currentTurn;
            maps.Clear();
        }

        public static void Clear()
        {
            maps.Clear();
            turn = -1;
        }

        /// <summary>某格的原始威胁值（0 表示无威胁或未启用）。</summary>
        public static int ThreatAt(Force force, Cell cell)
        {
            if (force == null || cell == null || AIConfig.Instance == null || !AIConfig.Instance.useThreatMap)
                return 0;
            ForceThreat ft = GetOrBuild(force);
            int v;
            return ft.cells.TryGetValue(Key(cell), out v) ? v : 0;
        }

        /// <summary>归一化威胁 0~1（相对本势力威胁图的最大值）。</summary>
        public static float RelativeThreat(Force force, Cell cell)
        {
            if (force == null || cell == null || AIConfig.Instance == null || !AIConfig.Instance.useThreatMap)
                return 0;
            ForceThreat ft = GetOrBuild(force);
            if (ft.max <= 0)
                return 0;
            int v;
            if (!ft.cells.TryGetValue(Key(cell), out v))
                return 0;
            return (float)v / ft.max;
        }

        static ForceThreat GetOrBuild(Force force)
        {
            ForceThreat ft;
            if (maps.TryGetValue(force.Id, out ft))
                return ft;

            ft = new ForceThreat();
            maps[force.Id] = ft;

            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.Map == null || scenario.troopsSet == null)
                return ft;

            int radius = AIConfig.Instance.threatRadius;
            if (radius < 1)
                radius = 1;

            for (int i = 0; i < scenario.troopsSet.Count; i++)
            {
                Troop troop = scenario.troopsSet[i];
                if (troop == null || !troop.IsAlive || troop.cell == null)
                    continue;
                if (troop.BelongForce == null || !force.IsEnemy(troop.BelongForce))
                    continue;

                int power = troop.Attack;
                if (power < 1)
                    power = 1;

                MarkArea(ft, scenario.Map, troop.cell, radius, power);
            }
            return ft;
        }

        /// <summary>以中心格做半径内 BFS 标记（复用缓冲，常态零分配；容量不足时一次性扩容）。</summary>
        static void MarkArea(ForceThreat ft, Map map, Cell center, int radius, int power)
        {
            if (center == null || map == null)
                return;

            // 【容量】六边形半径 r 最多约 1 + 3r(r+1) 格；队列按半径动态预分配，
            // 配置里的 threatRadius 可在运行时改动，因此不能沿用固定 256。
            EnsureQueueCapacity(1 + 3 * radius * (radius + 1) + 8);

            visitBuffer.Clear();
            int head = 0;
            int tail = 0;
            queueCells[tail] = center;
            queueDepth[tail] = 0;
            tail++;
            visitBuffer.Add(Key(center));

            while (head < tail)
            {
                Cell cell = queueCells[head];
                int depth = queueDepth[head];
                head++;

                Mark(ft, cell, power);

                if (depth >= radius)
                    continue;

                for (int k = 0; k < 6; k++)
                {
                    Cell next = map.GetNeighbor(cell, k);
                    if (next == null)
                        continue;
                    // 【顺序】先保证队列有空位，再登记 visitBuffer ——
                    // 否则队列满时邻居已被记为"已访问"却没能入队，这格会被永久跳过，
                    // 威胁图出现空洞（BFS 结果依赖访问顺序，无法在后续补回）。
                    if (tail >= queueCells.Length)
                        EnsureQueueCapacity(queueCells.Length * 2);
                    if (!visitBuffer.Add(Key(next)))
                        continue;
                    queueCells[tail] = next;
                    queueDepth[tail] = depth + 1;
                    tail++;
                }
            }
        }

        /// <summary>按需扩容 BFS 队列（按 2 倍增长，避免频繁复制）。</summary>
        static void EnsureQueueCapacity(int needed)
        {
            if (queueCells.Length >= needed)
                return;

            int size = queueCells.Length > 0 ? queueCells.Length : 16;
            while (size < needed)
                size *= 2;
            System.Array.Resize(ref queueCells, size);
            System.Array.Resize(ref queueDepth, size);
        }

        static void Mark(ForceThreat ft, Cell cell, int power)
        {
            long key = Key(cell);
            int v;
            if (ft.cells.TryGetValue(key, out v))
                ft.cells[key] = v + power;
            else
                ft.cells[key] = power;

            if (ft.cells[key] > ft.max)
                ft.max = ft.cells[key];
        }

        static long Key(Cell cell)
        {
            return ((long)cell.x << 32) | (uint)cell.y;
        }
    }
}
