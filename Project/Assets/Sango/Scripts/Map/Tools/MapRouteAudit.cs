using System.Collections.Generic;
using Sango.Core;

namespace Sango.Tools
{
    internal static class MapRouteAudit
    {
        internal readonly struct Issue
        {
            internal readonly string Message;
            internal readonly City From, To;

            internal Issue(string message, City from, City to = null)
            {
                Message = message;
                From = from;
                To = to;
            }
        }

        // 一次扫描只读本剧本。游戏的 FindShortestPath 会写入长期缓存，编辑器改线后不能复用。
        sealed class Node
        {
            internal City City;
            internal bool Main;
            internal Node Parent;
            internal readonly List<Node> Outgoing = new();
            internal readonly List<Node> Incoming = new();
            internal int Visit;
            internal bool Returns;
            internal string Label => string.IsNullOrWhiteSpace(City.Name) ? $"据点 #{City.Id}" : City.Name;
        }

        internal static List<Issue> Scan(Scenario scenario, IReadOnlyList<(string from, string to)> routes = null)
        {
            var issues = new List<Issue>();
            if (scenario?.citySet == null) return issues;
            var nodes = new Dictionary<int, Node>();
            var names = new Dictionary<string, Node>();
            Node root = null;
            foreach (City city in scenario.citySet)
            {
                if (city == null || city.Id <= 0) continue;
                // 避免 BuildingType 的全局 IdRef 懒加载。无公共库时按剧本反序列化类型区分关港。
                var type = scenario.CommonData?.BuildingTypes?.Get(city.BuildingTypeId);
                bool main = type == null ? !(city is Gate) :
                    type.kind == (int)BuildingKindType.City || type.kind == (int)BuildingKindType.LittleCity;
                var node = new Node { City = city, Main = main };
                nodes[city.Id] = node;
                if (main && root == null) root = node;
                if (!string.IsNullOrWhiteSpace(city.Name))
                    names[city.Name] = names.ContainsKey(city.Name) ? null : node;
            }

            var edges = new HashSet<(int from, int to)>();
            foreach (var node in nodes.Values)
            {
                City city = node.City;
                if (!node.Main)
                {
                    if (nodes.TryGetValue(city.BelongCityId, out var parent) && parent.Main)
                        node.Parent = parent;
                    else
                        issues.Add(new Issue($"{node.Label} 的关港上级无效（#{city.BelongCityId}）", city, parent?.City));
                }

                // 绑定引用会略过无效项、自环和重复项，优先检查实际导出的原始编号。
                var ids = city.NeighborList_list;
                var live = city.NeighborList?.objects;
                int count = ids?.Length ?? live?.Count ?? 0;
                int bad = 0, firstBad = 0, duplicates = 0;
                bool self = false;
                for (int i = 0; i < count; ++i)
                {
                    int id = ids != null ? ids[i] : live[i]?.Id ?? 0;
                    if (id == city.Id) { self = true; continue; }
                    if (!nodes.TryGetValue(id, out var other))
                    {
                        if (bad++ == 0) firstBad = id;
                        continue;
                    }
                    if (!edges.Add((city.Id, id))) { duplicates++; continue; }
                    node.Outgoing.Add(other);
                    other.Incoming.Add(node);
                }
                if (bad > 0) issues.Add(new Issue($"{node.Label} 有 {bad} 个无效邻接，首个 #{firstBad}", city));
                if (self) issues.Add(new Issue($"{node.Label} 的邻接指向自身", city));
                if (duplicates > 0) issues.Add(new Issue($"{node.Label} 有 {duplicates} 个重复邻接", city));
            }

            var queue = new Queue<Node>();
            int visit = 0;
            void Walk(Node start, bool reverse = false)
            {
                start.Visit = ++visit;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    var node = queue.Dequeue();
                    foreach (var next in reverse ? node.Incoming : node.Outgoing)
                    {
                        if (next.Visit == visit) continue;
                        next.Visit = visit;
                        queue.Enqueue(next);
                    }
                }
            }

            // 关港作为起终点时归到主城，中间节点仍可经过关港，与 Person.DoMove 一致。
            Node Resolve(string name, out string error)
            {
                error = null;
                if (!names.TryGetValue(name, out var node)) error = $"找不到{name}";
                else if (node == null) error = $"{name}同名";
                else if (node.Main) return node;
                else if (node.Parent != null) return node.Parent;
                else error = $"{name}找不到主城";
                return null;
            }

            if (routes != null && routes.Count > 0)
            {
                var seen = new HashSet<(string, string)>();
                Node previous = null;
                foreach (var (from, to) in routes)
                {
                    string a = from?.Trim() ?? "", b = to?.Trim() ?? "";
                    if (!seen.Add((a, b))) continue;
                    Node start = Resolve(a, out string left), end = Resolve(b, out string right);
                    if (left != null || right != null)
                    {
                        string reason = left != null && right != null ? $"{left}、{right}" : left ?? right;
                        issues.Add(new Issue($"日志 {a} → {b}，{reason}", start?.City, end?.City));
                        continue;
                    }
                    if (start == end) continue;
                    if (previous != start) Walk(start);
                    previous = start;
                    if (end.Visit != visit)
                        issues.Add(new Issue($"日志 {a} → {b} 无法到达", start.City, end.City));
                }
            }

            // 两次遍历判断全部主城能否相互到达，只列一组不可达示例，避免枚举所有城对。
            if (root != null)
            {
                Walk(root, true);
                foreach (var node in nodes.Values) node.Returns = node.Visit == visit;
                Walk(root);
                int disconnected = 0;
                Node from = null, to = null;
                foreach (var node in nodes.Values)
                {
                    if (!node.Main || node.Visit == visit && node.Returns) continue;
                    if (disconnected++ != 0) continue;
                    from = node.Visit == visit ? node : root;
                    to = node.Visit == visit ? root : node;
                }
                if (disconnected != 0)
                    issues.Add(new Issue($"主城路网不连通，{disconnected} 城与{root.Label}无法往返，如 {from.Label} → {to.Label}",
                        from.City, to.City));
            }
            foreach (var node in nodes.Values)
                foreach (var other in node.Outgoing)
                    if (!edges.Contains((other.City.Id, node.City.Id)))
                        issues.Add(new Issue($"单向连接 {node.Label} → {other.Label}", node.City, other.City));
            return issues;
        }
    }
}
