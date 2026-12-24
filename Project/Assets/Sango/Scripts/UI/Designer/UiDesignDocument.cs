using System;
using System.Collections.Generic;
using System.IO;
using NameTable = System.Collections.Generic.Dictionary<string, int>;
using Node = Sango.UI.JsonWindowLayout.Node;

namespace Sango.UI
{
    /// <summary>
    /// 游戏内编辑器的 create 文档。Layout 与 Nodes 只读使用，修改经 Edit 或结构操作提交。
    /// 下标对应当前预览，跨操作的选择使用 IdAt / IndexOfId。会话 ID 与锁均不写入窗口。
    /// </summary>
    public sealed class UiDesignDocument
    {
        public const int HistoryLimit = 80;
        const int HistoryRows = JsonWindowLayout.MaxNodes * 4;

        struct Row
        {
            public int id, parentId;
            public Node value;
            public bool locked;
        }

        // 只记录受影响的区段。属性替换保留一对节点，结构变化只保留移动、增加或删除的行。
        readonly struct Delta
        {
            public readonly int index;
            public readonly Row[] before, after;

            public Delta(int index, Row[] before, Row[] after)
            {
                this.index = index;
                this.before = before ?? Array.Empty<Row>();
                this.after = after ?? Array.Empty<Row>();
            }

            public static Delta Replace(int index, Row before, Row after) =>
                new Delta(index, new[] { before }, new[] { after });
        }

        sealed class Step
        {
            public Delta[] deltas;
            public int before, after, beforeContent, afterContent, size;
        }

        readonly List<Row> rows = new List<Row>();
        readonly Dictionary<int, int> positions = new Dictionary<int, int>();
        readonly List<Step> history = new List<Step>();
        List<Step> discarded;
        int nextId, nextRevision, contentRevision, savedRevision, cursor, historyRows;
        bool canReject;

        public JsonWindowLayout Layout { get; }
        public Node[] Nodes => Layout.nodes;
        public int Count => rows.Count;
        public bool CanUndo => cursor > 0;
        public bool CanRedo => cursor < history.Count;
        public int Revision { get; private set; }
        public bool Dirty => contentRevision != savedRevision;
        public int IdAt(int index) => rows[index].id;
        public int IndexOfId(int id) => positions.TryGetValue(id, out int i) ? i : -1;

        public UiDesignDocument(JsonWindowLayout layout) : this(layout, null) { }

        // 将输入槽映射到稳定 ID，追加子树和预序归一化均不改变原控件身份。
        internal UiDesignDocument(JsonWindowLayout layout, int[] inputIds)
        {
            if (layout == null || layout.version != 1 || layout.mode != "create" || layout.nodes == null ||
                layout.nodes.Length == 0 || layout.nodes.Length > JsonWindowLayout.MaxNodes)
                throw new InvalidOperationException("需要有效的 create 窗口");
            var source = layout.nodes;
            Layout = new JsonWindowLayout { version = 1, mode = "create" };
            var children = new List<int>[source.Length];
            for (int i = 0; i < source.Length; ++i)
            {
                var n = source[i];
                if (n == null || n.path != null || (i == 0 ? n.parent.HasValue :
                    !n.parent.HasValue || n.parent.Value < 0 || n.parent.Value >= i))
                    throw new InvalidOperationException("节点父级无效");
                if (i != 0) (children[n.parent.Value] ??= new List<int>()).Add(i);
            }
            // 与 Build 在子节点全部创建后按文档顺序执行 SetSiblingIndex 的结果一致。
            for (int i = 1; i < source.Length; ++i)
            {
                var n = source[i];
                if (!n.sibling.HasValue) continue;
                var siblings = children[n.parent.Value];
                siblings.Remove(i);
                siblings.Insert(Math.Min(Math.Max(0, n.sibling.Value), siblings.Count), i);
            }

            void Append(int i, int parentId, int depth)
            {
                CheckDepth(depth);
                var n = Clone(source[i]);
                ValidateNode(n, i, children[i] != null);
                n.sibling = null;
                int id = ++nextId;
                if (inputIds != null) inputIds[i] = id;
                rows.Add(new Row { id = id, parentId = parentId, value = n });
                if (children[i] != null)
                    foreach (int child in children[i]) Append(child, id, depth + 1);
            }
            Append(0, 0, 0);
            Reindex();
        }

        static float[] Copy(float[] v) => (float[])v?.Clone();

        // 拖动结束或属性提交时只复制选中节点，不通过 JSON 往返整窗。
        public static Node Clone(Node n)
        {
            if (n == null) throw new ArgumentNullException(nameof(n));
            var l = n.layout;
            return new Node
            {
                name = n.name, kind = n.kind, path = n.path, parent = n.parent, sibling = n.sibling,
                layer = n.layer, active = n.active, raycast = n.raycast, interactable = n.interactable,
                min = Copy(n.min), max = Copy(n.max), pivot = Copy(n.pivot), pos = Copy(n.pos),
                size = Copy(n.size), scale = Copy(n.scale), rotation = Copy(n.rotation), rgba = Copy(n.rgba),
                screenFit = n.screenFit, referenceSize = Copy(n.referenceSize),
                text = n.text, color = n.color, sprite = n.sprite, texture = n.texture, click = n.click, change = n.change,
                highlighted = n.highlighted, pressed = n.pressed, disabled = n.disabled, sliced = n.sliced,
                fontSize = n.fontSize, alignment = n.alignment, order = n.order, textColor = n.textColor,
                detail = n.detail, placeholder = n.placeholder, value = n.value, isOn = n.isOn,
                options = (string[])n.options?.Clone(), selected = n.selected, outline = n.outline,
                outlineColor = n.outlineColor, outlineWidth = n.outlineWidth, gray = n.gray,
                layout = l == null ? null : new JsonWindowLayout.Layout
                {
                    type = l.type, padding = Copy(l.padding), spacing = Copy(l.spacing), cellSize = Copy(l.cellSize),
                    childAlignment = l.childAlignment, columns = l.columns, rows = l.rows,
                    controlWidth = l.controlWidth, controlHeight = l.controlHeight,
                    expandWidth = l.expandWidth, expandHeight = l.expandHeight, reverse = l.reverse,
                    minimum = Copy(l.minimum), preferred = Copy(l.preferred), flexible = Copy(l.flexible),
                    ignore = l.ignore
                }
            };
        }

        static void CheckDepth(int depth)
        {
            if (depth > JsonWindowLayout.MaxDepth) throw new InvalidOperationException("超出窗口嵌套上限");
        }

        // 直接构造的 Node 未经过流式读取器，需另外检查向量长度、有限数及下拉选项。
        static void CheckVector(float[] values, int dimension, bool optionalZ = false)
        {
            if (values == null) return;
            if (values.Length != dimension && !(optionalZ && values.Length == 2))
                throw new InvalidOperationException("向量维数错误");
            foreach (float v in values)
                if (float.IsNaN(v) || Math.Abs(v) > 1000000f) throw new InvalidOperationException("坐标或颜色超限");
        }

        static void ValidateNode(Node n, int index, bool hasChildren)
        {
            if (string.IsNullOrWhiteSpace(n.name) || n.name.IndexOf('\0') >= 0)
                throw new InvalidOperationException("节点名称不合法");
            if (n.path != null) throw new InvalidOperationException("自建窗口节点不能设置 path");
            if (hasChildren && JsonWidgetLibrary.TryGet(n.kind, out var item) && (item.Fields & WidgetFields.Children) == 0)
                throw new InvalidOperationException("目标元件不能包含子节点");
            CheckVector(n.min, 2);
            CheckVector(n.max, 2);
            CheckVector(n.pivot, 2);
            CheckVector(n.pos, 3, true);
            CheckVector(n.size, 2);
            CheckVector(n.scale, 3);
            CheckVector(n.rotation, 4);
            CheckVector(n.rgba, 4);
            if (float.IsNaN(n.value ?? 0f) || float.IsNaN(n.outlineWidth ?? 0f))
                throw new InvalidOperationException("无效数字");
            if (n.options != null)
            {
                if (n.options.Length == 0 || n.options.Length > 64) throw new InvalidOperationException("下拉选项数错误");
                foreach (string option in n.options)
                    if (option == null || option.Length > 128) throw new InvalidOperationException("下拉选项错误");
            }
            var l = n.layout;
            if (l != null)
            {
                if (!l.HasGroup && l.minimum == null && l.preferred == null && l.flexible == null && !l.ignore.HasValue)
                    throw new InvalidOperationException("布局配置为空");
                CheckVector(l.padding, 4);
                CheckVector(l.spacing, 2);
                CheckVector(l.cellSize, 2);
                CheckVector(l.minimum, 2);
                CheckVector(l.preferred, 2);
                CheckVector(l.flexible, 2);
            }
            try
            {
                l?.Validate();
                JsonWindowLayout.ValidateNodeProperties(n, index, create: true, patch: false);
            }
            catch (InvalidDataException e) { throw new InvalidOperationException(e.Message, e); }
        }

        void Reindex()
        {
            positions.Clear();
            var nodes = new Node[rows.Count];
            for (int i = 0; i < rows.Count; ++i)
            {
                var row = rows[i];
                positions.Add(row.id, i);
                nodes[i] = row.value;
                row.value.parent = i == 0 ? (int?)null : positions[row.parentId];
            }
            Layout.nodes = nodes;
        }

        void Apply(Step step, bool forward)
        {
            bool structural = false;
            var deltas = step.deltas;
            for (int i = 0; i < deltas.Length; ++i)
            {
                var d = deltas[forward ? i : deltas.Length - 1 - i];
                var remove = forward ? d.before : d.after;
                var insert = forward ? d.after : d.before;
                if (remove.Length == 1 && insert.Length == 1)
                {
                    var row = insert[0];
                    row.value.parent = d.index == 0 ? (int?)null : positions[row.parentId];
                    rows[d.index] = row;
                    Nodes[d.index] = row.value;
                    continue;
                }
                if (remove.Length > 0) rows.RemoveRange(d.index, remove.Length);
                if (insert.Length > 0) rows.InsertRange(d.index, insert);
                structural = true;
            }
            if (structural) Reindex();
            Revision = forward ? step.after : step.before;
            contentRevision = forward ? step.afterContent : step.beforeContent;
        }

        void Commit(Delta[] changes, bool content = true)
        {
            if (changes.Length == 0) return;
            var step = new Step
            {
                deltas = changes, before = Revision, after = ++nextRevision,
                beforeContent = contentRevision, afterContent = content ? nextRevision : contentRevision
            };
            foreach (var d in changes) step.size += d.before.Length + d.after.Length;
            AcceptLastEdit();
            if (CanRedo)
            {
                discarded = history.GetRange(cursor, history.Count - cursor);
                history.RemoveRange(cursor, discarded.Count);
                foreach (var old in discarded) historyRows -= old.size;
            }
            Apply(step, true);
            history.Add(step);
            historyRows += step.size;
            cursor = history.Count;
            canReject = true;
        }

        // 最新一步尚可被预览拒绝。直到下一次操作才淘汰最早的记录，失败时仍保有完整历史。
        void AcceptLastEdit()
        {
            if (!canReject) return;
            canReject = false;
            discarded = null;
            while (history.Count > HistoryLimit || (historyRows > HistoryRows && history.Count > 1))
            {
                historyRows -= history[0].size;
                history.RemoveAt(0);
                --cursor;
            }
        }

        public void MarkSaved()
        {
            savedRevision = contentRevision;
            AcceptLastEdit();
        }

        public bool Undo()
        {
            if (!CanUndo) return false;
            AcceptLastEdit();
            Apply(history[--cursor], false);
            return true;
        }

        public bool Redo()
        {
            if (!CanRedo) return false;
            Apply(history[cursor++], true);
            return true;
        }

        // 例如预览加载了一张不存在的图片。丢弃刚提交的操作，恢复原本的重做分支。
        public void RejectLastEdit()
        {
            if (!canReject) return;
            var step = history[--cursor];
            Apply(step, false);
            history.RemoveAt(cursor);
            historyRows -= step.size;
            if (discarded != null)
            {
                history.AddRange(discarded);
                foreach (var old in discarded) historyRows += old.size;
                discarded = null;
            }
            canReject = false;
        }

        public bool IsSelfLocked(int index) => rows[index].locked;

        public bool IsLocked(int index)
        {
            for (int i = index; i >= 0; i = Nodes[i].parent ?? -1)
                if (rows[i].locked) return true;
            return false;
        }

        public void SetLocked(int index, bool locked)
        {
            var row = rows[index];
            if (row.locked == locked) return;
            row.locked = locked;
            Commit(new[] { Delta.Replace(index, rows[index], row) }, false);
        }

        public void SetVisible(int index, bool visible)
        {
            if (index == 0) throw new InvalidOperationException("窗口根节点由游戏管理显隐");
            if ((Nodes[index].active ?? true) != visible) Edit(index, n => n.active = visible);
        }

        void CheckEditable(int index)
        {
            if ((uint)index >= (uint)Count) throw new InvalidOperationException("节点不存在");
            if (IsLocked(index)) throw new InvalidOperationException("请先解锁节点或其父级");
        }

        int End(int index)
        {
            int end = index + 1;
            while (end < Count && Nodes[end].parent >= index) ++end;
            return end;
        }

        int Depth(int index)
        {
            int n = 0;
            for (int i = index; i > 0; i = Nodes[i].parent.Value) ++n;
            return n;
        }

        void CheckParent(int parent, int added)
        {
            CheckEditable(parent);
            if (Count + added > JsonWindowLayout.MaxNodes)
                throw new InvalidOperationException("超出节点数量上限");
            if (JsonWidgetLibrary.TryGet(Nodes[parent].kind, out var item) &&
                (item.Fields & WidgetFields.Children) == 0) throw new InvalidOperationException("请选择可容纳子节点的元件");
            CheckDepth(Depth(parent) + 1);
        }

        void CheckSubtree(int index, int end)
        {
            if (index == 0) throw new InvalidOperationException("不能移动或删除窗口根节点");
            CheckEditable(index);
            for (int i = index + 1; i < end; ++i)
                if (rows[i].locked) throw new InvalidOperationException("子节点中含有锁定项");
        }

        // 加载已有文档时允许同名兄弟。新增、复制、重命名时只在同一父级下消歧。
        NameTable SiblingNames(int parent, HashSet<int> excluded = null)
        {
            var names = new NameTable(StringComparer.Ordinal);
            for (int i = parent + 1; i < Count && Nodes[i].parent == parent; i = End(i))
                if (excluded == null || !excluded.Contains(i)) names[Nodes[i].name] = 2;
            return names;
        }

        static string Reserve(NameTable names, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) name = "Node";
            if (!names.TryGetValue(name, out int next))
            {
                names.Add(name, 2);
                return name;
            }
            // 批量插入同名节点时从上次分配处继续，避免重复拼接和检查已经占用的后缀。
            string candidate;
            do
            {
                string suffix = "_" + next++;
                int limit = 256 - suffix.Length;
                if (name.Length > limit && char.IsHighSurrogate(name[limit - 1])) --limit;
                candidate = (name.Length <= limit ? name : name.Substring(0, limit)) + suffix;
            } while (names.ContainsKey(candidate));
            names[name] = next;
            names.Add(candidate, 2);
            return candidate;
        }

        public void Edit(int index, Action<Node> change)
        {
            Edit(new[] { index }, (node, _) => change(node));
        }

        internal void ResetProperties(int index, Node defaults)
        {
            CheckEditable(index);
            var row = rows[index];
            var n = Clone(defaults);
            n.parent = row.value.parent;
            ValidateNode(n, index, index + 1 < Count && Nodes[index + 1].parent == index);
            row.value = n;
            Commit(new[] { Delta.Replace(index, rows[index], row) });
        }

        public void Edit(IEnumerable<int> indices, Action<Node, int> change)
        {
            if (change == null) throw new ArgumentNullException(nameof(change));
            var changes = new List<Delta>();
            var selected = new HashSet<int>();
            HashSet<int> renamed = null;
            foreach (int index in indices)
            {
                if (!selected.Add(index)) continue;
                CheckEditable(index);
                var row = rows[index];
                var n = Clone(row.value);
                change(n, index);
                if (n.parent != row.value.parent || n.sibling.HasValue)
                    throw new InvalidOperationException("请用层级操作改变父级或顺序");
                ValidateNode(n, index, index + 1 < Count && Nodes[index + 1].parent == index);
                if (index > 0 && n.name != row.value.name) (renamed ??= new HashSet<int>()).Add(index);
                row.value = n;
                changes.Add(Delta.Replace(index, rows[index], row));
            }
            // 同批改名的旧名称可重复使用，例如两兄弟交换名称。
            if (renamed != null)
            {
                var names = new Dictionary<int, NameTable>();
                foreach (var d in changes)
                {
                    if (!renamed.Contains(d.index)) continue;
                    var n = d.after[0].value;
                    int parent = n.parent.Value;
                    if (!names.TryGetValue(parent, out var siblings)) names[parent] = siblings = SiblingNames(parent, renamed);
                    n.name = Reserve(siblings, n.name);
                }
            }
            // 全部变更先在副本上执行。任意一个节点失败时，不产生半次提交。
            Commit(changes.ToArray());
        }

        public int Add(Node node, int parent)
        {
            CheckParent(parent, 1);
            var n = Clone(node);
            n.name = Reserve(SiblingNames(parent), string.IsNullOrWhiteSpace(n.name) ? n.kind : n.name);
            n.parent = parent;
            n.sibling = null;
            int index = End(parent);
            ValidateNode(n, index, false);
            var row = new Row { id = ++nextId, parentId = rows[parent].id, value = n };
            Commit(new[] { new Delta(index, null, new[] { row }) });
            return index;
        }

        List<int> Roots(IEnumerable<int> indices)
        {
            var ordered = new List<int>(indices);
            ordered.Sort();
            int count = 0, end = 0;
            for (int i = 0; i < ordered.Count; ++i)
            {
                int index = ordered[i];
                if (index <= 0 || index >= Count) throw new InvalidOperationException("请选择窗口内的节点");
                if (index < end) continue;
                ordered[count++] = index;
                end = End(index);
            }
            ordered.RemoveRange(count, ordered.Count - count);
            return ordered;
        }

        Row[] Block(int index, int length)
        {
            var block = new Row[length];
            rows.CopyTo(index, block, 0, length);
            return block;
        }

        public void Delete(IEnumerable<int> indices)
        {
            var roots = Roots(indices);
            var changes = new Delta[roots.Count];
            for (int k = 0; k < roots.Count; ++k)
            {
                int index = roots[roots.Count - k - 1], end = End(index);
                CheckSubtree(index, end);
                changes[k] = new Delta(index, Block(index, end - index), null);
            }
            Commit(changes);
        }

        public int[] Duplicate(IEnumerable<int> indices)
        {
            var roots = Roots(indices);
            var changes = new Delta[roots.Count];
            var result = new int[roots.Count];
            var names = new Dictionary<int, NameTable>();
            int total = 0;
            for (int k = 0; k < roots.Count; ++k)
            {
                int index = roots[k], end = End(index);
                int parent = Nodes[index].parent.Value;
                CheckEditable(index);
                total += end - index;
                CheckParent(parent, total);
                if (!names.TryGetValue(parent, out var siblings)) names[parent] = siblings = SiblingNames(parent);
                var copy = new Row[end - index];
                for (int i = index; i < end; ++i)
                {
                    var n = Clone(Nodes[i]);
                    if (i == index)
                    {
                        n.name = Reserve(siblings, n.name);
                        n.pos ??= new float[2];
                        n.pos[0] += 16;
                        n.pos[1] -= 16;
                        CheckVector(n.pos, 3, true);
                    }
                    int parentId = i == index ? rows[parent].id : copy[n.parent.Value - index].id;
                    copy[i - index] = new Row { id = ++nextId, parentId = parentId, value = n };
                }
                result[k] = copy[0].id;
                // 原下标从后往前插入，不影响尚未处理的区段。
                changes[roots.Count - k - 1] = new Delta(end, null, copy);
            }
            Commit(changes);
            for (int i = 0; i < result.Length; ++i) result[i] = IndexOfId(result[i]);
            return result;
        }

        public int Move(int index, int offset)
        {
            CheckEditable(index);
            int end = End(index);
            CheckSubtree(index, end);
            int parent = Nodes[index].parent.Value;
            var siblings = new List<int>();
            for (int i = parent + 1; i < Count && Nodes[i].parent == parent; i = End(i)) siblings.Add(i);
            int current = siblings.IndexOf(index);
            int target = (int)Math.Min(siblings.Count - 1L, Math.Max(0L, current + (long)offset));
            if (target == current) return index;
            int dest = target < current ? siblings[target] : End(siblings[target]) - (end - index);
            var block = Block(index, end - index);
            Commit(new[] { new Delta(index, block, null), new Delta(dest, null, block) });
            return dest;
        }

        public int Reparent(int index, int parent)
        {
            CheckEditable(index);
            int end = End(index);
            CheckSubtree(index, end);
            if (parent >= index && parent < end) throw new InvalidOperationException("父级不能是自身或后代");
            CheckParent(parent, 0);
            if (Nodes[index].parent == parent) return index;
            int delta = Depth(parent) + 1 - Depth(index);
            if (delta > 0)
                for (int i = index; i < end; ++i) CheckDepth(Depth(i) + delta);

            int dest = End(parent);
            if (dest >= end) dest -= end - index;
            var before = Block(index, end - index);
            var after = (Row[])before.Clone();
            after[0].parentId = rows[parent].id;
            after[0].value = Clone(before[0].value);
            after[0].value.name = Reserve(SiblingNames(parent), before[0].value.name);
            Commit(new[] { new Delta(index, before, null), new Delta(dest, null, after) });
            return dest;
        }

        /// <summary>导出透明根下的选区。多根按原父坐标的均值居中，保留各子树内部的位置。</summary>
        public JsonWindowLayout Extract(IEnumerable<int> indices)
        {
            var roots = Roots(indices);
            if (roots.Count == 0) throw new InvalidOperationException("请选择要保存的元件");
            var nodes = new List<Node>
            {
                new Node { name = "window_mod_template", kind = "panel", min = new float[2],
                    max = new[] { 1f, 1f }, size = new float[2] }
            };
            float x = 0, y = 0;
            foreach (int index in roots)
            {
                x += Nodes[index].pos?[0] ?? 0;
                y += Nodes[index].pos?[1] ?? 0;
            }
            x /= roots.Count;
            y /= roots.Count;
            foreach (int index in roots)
            {
                int end = End(index), shift = nodes.Count - index;
                for (int i = index; i < end; ++i)
                {
                    var n = Clone(Nodes[i]);
                    if (i == index)
                    {
                        n.parent = 0;
                        n.pos ??= new float[2];
                        n.pos[0] -= x;
                        n.pos[1] -= y;
                        CheckVector(n.pos, 3, true);
                    }
                    else n.parent += shift;
                    nodes.Add(n);
                }
            }
            return new JsonWindowLayout { version = 1, mode = "create", nodes = nodes.ToArray() };
        }

        public int[] Insert(JsonWindowLayout template, int parent)
        {
            var source = new UiDesignDocument(template);
            int length = source.Count - 1;
            if (length == 0) throw new InvalidOperationException("模板没有子项");
            CheckParent(parent, length);
            int depth = Depth(parent);
            int index = End(parent);
            var names = SiblingNames(parent);
            var block = new Row[length];
            var result = new List<int>();
            for (int i = 1; i < source.Count; ++i)
            {
                CheckDepth(source.Depth(i) + depth);
                var n = source.Nodes[i];
                int p = n.parent.Value;
                if (p == 0)
                {
                    n.name = Reserve(names, n.name);
                    result.Add(index + i - 1);
                }
                block[i - 1] = new Row
                {
                    id = ++nextId,
                    parentId = p == 0 ? rows[parent].id : block[p - 1].id,
                    value = n
                };
            }
            Commit(new[] { new Delta(index, null, block) });
            return result.ToArray();
        }
    }
}
