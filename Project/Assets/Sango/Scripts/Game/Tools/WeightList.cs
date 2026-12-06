﻿using Sango.Core;
using System;
using System.Collections.Generic;

namespace Sango.Tools
{
    public class WeightList<T>
    {
        struct Node
        {
            public int wight;
            public T value;
        }
        List<Node> nodes = new List<Node>();
        public int TotaleWeight { get; private set; }
        public int Count { get { return nodes.Count; } }

        /// <summary>只读访问第 index 个候选值（供协同 / 位移规划器做逐个候选预测）。</summary>
        public T this[int index] { get { return nodes[index].value; } }

        public void Push(T value, int wight)
        {
            TotaleWeight += wight;
            for (int i = 0; i < nodes.Count; i++)
            {
                Node node = nodes[i];
                if (wight > node.wight)
                {
                    nodes.Insert(i, new Node() { value = value, wight = wight });
                    return;
                }
            }
            nodes.Add(new Node() { value = value, wight = wight });
        }

        public T Head()
        {
            if (Count == 0) return default(T);
            return nodes[0].value;
        }

        public void Pop()
        {
            if (Count == 0) return;
            Node node = nodes[0];
            TotaleWeight -= node.wight;
            nodes.RemoveAt(0);
            RandomToHead();
        }

        public void RandomToHead()
        {
            if (Count <= 1) return;
            int ran = GameRandom.Range(TotaleWeight);
            for (int i = 0; i < nodes.Count; i++)
            {
                Node node = nodes[i];
                if (ran <= node.wight)
                {
                    nodes.RemoveAt(i);
                    nodes.Insert(0, node);
                    return;
                }
                else
                    ran -= node.wight;
            }
        }

        public T RandomGet()
        {
            if (Count == 0) return default(T);
            int ran = GameRandom.Range(TotaleWeight);
            for (int i = 0; i < nodes.Count; i++)
            {
                Node node = nodes[i];
                if (ran <= node.wight)
                {
                    return node.value;
                }
                else
                    ran -= node.wight;
            }
            return nodes[nodes.Count - 1].value;
        }
        /// <summary>
        /// 在权重最高的前 N 项中做加权随机。
        ///
        /// 用于部队的"按档位动态择优"：态势越好、越有把握时 N 越小（趋近直接取最优解），
        /// 态势越胶着时 N 越大（保留更多变化，避免 AI 行为僵化）。
        /// </summary>
        /// <param name="n">候选池大小；&lt;= 0 或 &gt;= Count 时退化为全局加权随机</param>
        /// <returns>选中的值；集合为空时返回 default(T)</returns>
        public T RandomGetTop(int n)
        {
            if (Count == 0) return default(T);
            if (n <= 0 || n >= Count)
                return RandomGet();

            // nodes 已按权重降序维护，直接取前 n 项做加权随机
            int total = 0;
            for (int i = 0; i < n; i++)
                total += nodes[i].wight;

            if (total <= 0)
                return nodes[0].value;

            int ran = GameRandom.Range(total);
            for (int i = 0; i < n; i++)
            {
                Node node = nodes[i];
                if (ran < node.wight)
                    return node.value;
                ran -= node.wight;
            }
            return nodes[n - 1].value;
        }

        public T FastRandomGet(int downSamlpe)
        {
            if (Count == 0) return default(T);

            int total = 0;
            downSamlpe = Math.Min(downSamlpe, 2);
            int halfCount = nodes.Count / downSamlpe;
            for (int i = 0; i < halfCount; i++)
            {
                Node node = nodes[i];
                total += node.wight;
            }
            int ran = GameRandom.Range(total);
            halfCount = Math.Max(halfCount, 1);
            for (int i = 0; i < halfCount; i++)
            {
                Node node = nodes[i];
                if (ran <= node.wight)
                {
                    return node.value;
                }
                else
                    ran -= node.wight;
            }
            return nodes[halfCount - 1].value;
        }

        public T Lower()
        {
            if (Count == 0)
                return default(T);
            int pos = Count - 1;
            T rs = nodes[pos].value;
            nodes.RemoveAt(pos);
            return rs;
        }

        public T Higher()
        {
            if (Count == 0)
                return default(T);
            T rs = nodes[0].value;
            nodes.RemoveAt(0);
            return rs;
        }

        public void AllHigher(List<T> result)
        {
            if (Count == 0) return;

            Node high = nodes[0];
            int max = high.wight;
            result.Add(high.value);
            for (int i = 1; i < Count; ++i)
            {
                Node node = nodes[i];
                if (node.wight != max)
                    return;
                else
                    result.Add(node.value);
            }
        }

        public void AllLower(List<T> result)
        {
            if (Count == 0) return;

            int count = Count;
            Node lower = nodes[count - 1];
            int low = lower.wight;
            result.Add(lower.value);
            for (int i = count - 2; i >= 0; --i)
            {
                Node node = nodes[i];
                if (node.wight != low)
                    return;
                else
                    result.Add(node.value);
            }
        }

        public void Clear()
        {
            TotaleWeight = 0;
            nodes.Clear();
        }

        public T Find(Predicate<T> predicate)
        {
            return nodes.Find((t) =>
            {
                return predicate(t.value);
            }).value;
        }

        /// <summary>
        /// 按匹配条件对候选权重应用倍率，并（可选）重新按权重降序排列。
        ///
        /// 用途：AI 协同/组合技的候选偏置（例如对重复目标降权）。
        /// 连续多次调用时，前几次可传 <paramref name="sort"/>=false 跳过中间排序，
        /// 由最后一次统一排序，避免热路径上重复 O(n log n)。
        /// </summary>
        /// <param name="match">需要调整权重的候选判定</param>
        /// <param name="factor">权重倍率（&lt; 1 降权，&gt; 1 加权）</param>
        /// <param name="sort">是否在本次调整后重新排序；只有后续还会继续调整时才可传 false</param>
        public void ScaleWeights(Predicate<T> match, float factor, bool sort = true)
        {
            if (nodes.Count == 0 || match == null || factor == 1f)
                return;

            int total = 0;
            for (int i = 0; i < nodes.Count; i++)
            {
                Node node = nodes[i];
                int w = node.wight;
                if (match(node.value))
                {
                    w = (int)(w * factor);
                    if (w < 1)
                        w = 1;
                }
                node.wight = w;
                nodes[i] = node;
                total += w;
            }
            TotaleWeight = total;
            if (sort)
                nodes.Sort(DescendingByWeight);
        }

        /// <summary>
        /// 按当前权重降序重排。
        /// 供"连续多次 <see cref="ScaleWeights"/> 都传 sort=false"后统一排序，
        /// 避免每一步都做一次 O(n log n)。
        /// </summary>
        public void Sort()
        {
            if (nodes.Count > 1)
                nodes.Sort(DescendingByWeight);
        }

        /// <summary>权重降序比较器（缓存委托，避免每次重排都分配一个 lambda）。</summary>
        static readonly Comparison<Node> DescendingByWeight = (a, b) => b.wight.CompareTo(a.wight);

        /// <summary>当前最高权重（空表返回 0）。供决策追踪使用。</summary>
        public int MaxWeight()
        {
            int max = 0;
            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].wight > max)
                    max = nodes[i].wight;
            }
            return max;
        }

        /// <summary>查某候选的权重；找不到返回 false。供决策追踪使用。</summary>
        public bool TryGetWeight(T value, out int weight)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                if (EqualityComparer<T>.Default.Equals(nodes[i].value, value))
                {
                    weight = nodes[i].wight;
                    return true;
                }
            }
            weight = 0;
            return false;
        }
    }
}
