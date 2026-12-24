using System;
using System.Collections.Generic;
using System.IO;
using Sango.Core;
using Sango.MapGen;
using Sango.Render;

namespace Sango.Tools
{
    internal static class MapIslandAudit
    {
        internal readonly struct Issue
        {
            internal readonly int X, Y, Area, Suggested, Size, Largest;
            internal readonly string Reason;
            readonly int single;
            readonly int[] cells;

            // 棋盘状噪点可能有数十万个单格，浏览前不为每一个分配小数组。
            internal int[] Indices => single >= 0 ? new[] { single } : cells;

            internal Issue(int seed, int height, int area, int size, int suggested, string reason, int[] cells, int largest)
            {
                X = seed / height;
                Y = seed % height;
                Area = area;
                Size = size;
                Largest = largest;
                Suggested = suggested;
                Reason = reason;
                single = size == 1 ? seed : -1;
                this.cells = cells;
            }
        }

        internal static List<Issue> Scan(int width, int height, Func<int, int, MapGrid.GridData> read,
            Scenario source, int border, ISet<int> locked = null)
        {
            if (width <= 0 || height <= 0 || border < 0)
                throw new InvalidDataException("地格尺寸或边距无效");
            if (border >= width - border || border >= height - border) return new List<Issue>();
            int length = checked(width * height);
            var areas = new ushort[length];
            int InBoundsIndex(int x, int y) =>
                x >= border && x < width - border && y >= border && y < height - border ? x * height + y : -1;
            for (int x = border; x < width - border; x++)
            for (int y = border; y < height - border; y++)
            {
                var cell = read(x, y) ?? throw new InvalidDataException($"缺少地格 ({x},{y})");
                areas[x * height + y] = cell.areaId;
            }

            var occupied = new HashSet<int>();
            if (source?.citySet != null)
                foreach (City city in source.citySet)
                {
                    if (city == null || city.Id <= 0) continue;
                    int index = InBoundsIndex(city.x, city.y);
                    if (index >= 0) occupied.Add(index);
                }

            // 单数组同时记录访问状态和每个分量的广度优先队列。0 为未访问，
            // 正数为下一格下标加一，-1 为队尾，-2 是选定主体。无需每块一份临时容器。
            const int end = -1, stable = -2;
            var link = new int[length];
            var largest = new Dictionary<int, int>();
            var groups = new List<(int seed, int size)>();
            int components = 0;
            for (int seed = 0; seed < length; ++seed)
            {
                int area = areas[seed];
                if (area == 0 || link[seed] != 0) continue;
                ++components;
                int tail = seed, size = 0;
                link[seed] = end;
                for (int p = seed; p >= 0; p = link[p] - 1)
                {
                    ++size;
                    int x = p / height, y = p % height;
                    for (int d = 0; d < HexNeighbors.DirectionCount; d++)
                    {
                        int next = HexNeighbors.GetNeighbor(x, y, d, width, height, out _, out _);
                        if (next < 0 || areas[next] != area || link[next] != 0) continue;
                        link[tail] = next + 1;
                        link[next] = end;
                        tail = next;
                    }
                }
                if (!largest.TryGetValue(area, out int previous) || size > previous)
                    largest[area] = size;
                if (size > 1) groups.Add((seed, size));
            }

            // 同编号的所有最大块均为主体。据点只阻止建议，不改变分块大小的判定。
            // 单格不保留单独的分块描述，减少棋盘状地图的临时内存。
            for (int i = 0; i < length; ++i)
                if (link[i] == end && largest[areas[i]] == 1)
                {
                    link[i] = stable;
                    --components;
                }
            foreach (var group in groups)
            {
                if (group.size < largest[areas[group.seed]]) continue;
                --components;
                for (int p = group.seed; p >= 0;)
                {
                    int next = link[p] - 1;
                    link[p] = stable;
                    p = next;
                }
            }

            var issues = new List<Issue>(components);
            bool sorted = true;
            int lastSize = 0;
            for (int seed = 0; seed < length; ++seed)
            {
                if (link[seed] == 0 || link[seed] == stable) continue;
                int size = 0, area = areas[seed], target = 0;
                bool protectedSite = false;
                for (int p = seed; p >= 0; p = link[p] - 1)
                {
                    ++size;
                    protectedSite |= occupied.Contains(p);
                }
                var cells = size > 1 ? new int[size] : null;
                string reason = source?.citySet == null ? "请关联剧本后复查" :
                    protectedSite ? "分块内有据点，请核对归属" : null;
                int count = 0;
                for (int p = seed; p >= 0;)
                {
                    int next = link[p] - 1;
                    link[p] = 0;
                    if (cells != null) cells[count++] = p;
                    if (locked?.Contains(p) == true) reason = "分块受 MapFix 覆盖";
                    // 只允许被同一有效主体完整包围的碎块。其它碎块即使同属一个编号，
                    // 也不能互为纠正依据，避免交换或传播错误归属。
                    for (int d = 0; reason == null && d < HexNeighbors.DirectionCount; d++)
                    {
                        int n = HexNeighbors.GetNeighbor(p / height, p % height, d, width, height, out _, out _);
                        if (n < 0 || areas[n] == 0) reason = "接触边界或无归属格";
                        else if (locked?.Contains(n) == true) reason = "相邻格受 MapFix 覆盖";
                        else if (areas[n] == area) continue;
                        else if (link[n] != stable) reason = "邻接其它碎块";
                        else if (target != 0 && areas[n] != target) reason = "周围有多个区域";
                        else target = areas[n];
                    }
                    p = next;
                }
                if (reason == null && !MapAreaAudit.Valid(source, target)) reason = "周围无有效区域";
                if (size < lastSize) sorted = false;
                lastSize = size;
                issues.Add(new Issue(seed, height, area, size, reason == null ? target : 0,
                    reason ?? "被同一区域主体包围", cells, largest[area]));
            }
            if (!sorted) issues.Sort((a, b) => a.Size != b.Size ? a.Size.CompareTo(b.Size) :
                a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
            return issues;
        }
    }
}
