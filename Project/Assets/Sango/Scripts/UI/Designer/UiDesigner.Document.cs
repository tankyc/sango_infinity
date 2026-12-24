using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Node = Sango.UI.JsonWindowLayout.Node;

namespace Sango.UI
{
    public sealed partial class UiDesigner
    {
        RectTransform[] views;
        readonly List<int> selection = new List<int>();
        bool multi;
        int Primary => selection.Count == 0 ? -1 : doc.IndexOfId(selection[selection.Count - 1]);

        int[] Indices()
        {
            var result = new int[selection.Count];
            for (int i = 0; i < result.Length; i++) result[i] = doc.IndexOfId(selection[i]);
            return result;
        }

        void Select(int index, bool extend = false)
        {
            if (!extend) selection.Clear();
            int id = doc.IdAt(index);
            if (!selection.Remove(id)) selection.Add(id);
            SyncSelection(true);
        }

        void SyncSelection(bool reset = false)
        {
            selection.RemoveAll(id => doc.IndexOfId(id) < 0);
            UpdateTitle();
            ShowTree(reset);
            Inspect(reset);
            Outline();
        }

        void Render(UiDesignDocument source, UiOriginalWindow opening = null)
        {
            var target = opening ?? (source == doc ? original : null);
            var next = target == null ? source.Layout.BuildPreview(board) : target.BuildPreview(board);
            if (views != null) DeleteObject(views[0].gameObject);
            views = next;
            if (target == null) UiOriginalWindow.Arrange(views[0]);
        }

        // 结构修改和历史切换先在独立的根上构建，通过后才替换画布。
        void Structure(Func<int[]> edit)
        {
            int before = doc.Revision;
            int[] indices;
            try
            {
                indices = edit();
                if (before == doc.Revision) return;
                Render(doc);
            }
            catch
            {
                if (before != doc.Revision) doc.RejectLastEdit();
                throw;
            }
            if (indices != null)
            {
                selection.Clear();
                foreach (int i in indices) selection.Add(doc.IdAt(i));
            }
            SyncSelection(true);
        }

        void History(bool forward)
        {
            if (!(forward ? doc.Redo() : doc.Undo())) return;
            try { Render(doc); }
            catch
            {
                if (forward) doc.Undo();
                else doc.Redo();
                throw;
            }
            SyncSelection();
        }

        void Property(int i, Action<Node> edit, bool rebuild = false, bool redraw = true)
        {
            int before = doc.Revision;
            try
            {
                doc.Edit(i, edit);
                if (rebuild) Render(doc);
                else
                {
                    var n = doc.Nodes[i];
                    var r = views[i];
                    r.name = n.name;
                    JsonWindowLayout.SetTransform(r, n);
                    JsonWindowLayout.SetProperties(r.gameObject, n, true);
                    var groupRoot = r;
                    while (groupRoot != views[0] && groupRoot.parent.TryGetComponent<LayoutGroup>(out var layout) && layout.enabled)
                        groupRoot = (RectTransform)groupRoot.parent;
                    LayoutRebuilder.ForceRebuildLayoutImmediate(groupRoot);
                }
            }
            catch
            {
                if (before != doc.Revision)
                {
                    doc.RejectLastEdit();
                    if (!rebuild) Render(doc);
                }
                Inspect(false);
                Outline();
                throw;
            }
            UpdateTitle();
            ShowTree(false);
            Outline();
            if (redraw) Inspect(false);
        }

        bool Container(int i)
        {
            if (original?.Source(i) is Transform source)
                return source is RectTransform && (source.childCount > 0 || doc.Nodes[i].kind != "text");
            return !JsonWidgetLibrary.TryGet(doc.Nodes[i].kind, out var item) ?
                i == 0 || doc.Nodes[i].kind == "panel" || doc.Nodes[i].kind == null || doc.Nodes[i].kind == "image" :
                (item.Fields & WidgetFields.Children) != 0;
        }

        RectTransform Content(int i) =>
            views[i].TryGetComponent<JsonWidget>(out var w) && w.content ? w.content : views[i];

        int ParentForNew()
        {
            int i = Primary;
            if (i <= 0) return 0;
            return Container(i) ? i : doc.Nodes[i].parent.Value;
        }

        bool Driven(int i) => i > 0 && (views[i].TryGetComponent<UIFullScreenFit>(out var fit) &&
            fit.enabled && fit.FitMode != UIFullScreenFit.Mode.None ||
            original?.Source(i) is Transform source && !(source is RectTransform) ||
            views[i].parent.TryGetComponent<LayoutGroup>(out var group) && group.enabled &&
            (!views[i].TryGetComponent<LayoutElement>(out var child) || !child.ignoreLayout));

        void Duplicate() { RequireCustomSelection(); Structure(() => doc.Duplicate(Indices())); }
        void Delete() { RequireCustomSelection(); Structure(() => { doc.Delete(Indices()); return Array.Empty<int>(); }); }
        void Move(int offset) => Structure(() => new[] { doc.Move(Primary, offset) });

        void Reparent()
        {
            int current = Primary;
            if (current <= 0) throw new InvalidOperationException("请选择一个子节点");
            var p = Dialog("移动到容器   /   保留相对坐标", 660, 590);
            var list = Scroll(Fill(p, "Parents", 24, 80, 24, 76), out _);
            int y = 0;
            for (int i = 0; i < doc.Count; i++)
            {
                if (i == current || doc.IsLocked(i) || !Container(i)) continue;
                int parent = i;
                Btn(list, i + "    " + doc.Nodes[i].name, 0, y, 612, 38, () =>
                {
                    Structure(() => new[] { doc.Reparent(current, parent) });
                    Dismiss();
                });
                y += 44;
            }
            list.sizeDelta = new Vector2(0, y);
        }

        static float[] Pair(Vector2 p) => new[] { p.x, p.y };
        static float[] Position(RectTransform r)
        {
            var v = r.anchoredPosition3D;
            return new[] { v.x, v.y, v.z };
        }

        // 只在释放鼠标或执行对齐时提交坐标，整组只占用一次撤销。
        void CommitGeometry(int[] indices, bool resize)
        {
            try
            {
                doc.Edit(indices, (n, i) =>
                {
                    n.pos = Position(views[i]);
                    if (resize) n.size = Pair(views[i].sizeDelta);
                });
            }
            catch { Render(doc); Outline(); throw; }
            UpdateTitle();
            Inspect(false);
            Outline();
        }

        void Align(int axis, float fraction)
        {
            int[] indices = Indices();
            if (indices.Length == 0) return;
            var parent = (RectTransform)views[indices[0]].parent;
            var bounds = parent.rect;
            foreach (int i in indices)
            {
                if (i == 0 || parent != views[i].parent || Driven(i) || doc.IsLocked(i))
                    throw new InvalidOperationException("对齐需要同一容器内的未锁定自由布局子项");
                if (indices.Length == 1) break;
                var b = LocalBounds(views[i], parent);
                bounds = i == indices[0] ? b : UnityEngine.Rect.MinMaxRect(Mathf.Min(bounds.xMin, b.xMin),
                    Mathf.Min(bounds.yMin, b.yMin), Mathf.Max(bounds.xMax, b.xMax), Mathf.Max(bounds.yMax, b.yMax));
            }
            foreach (int i in indices)
            {
                var b = LocalBounds(views[i], parent);
                var pos = views[i].anchoredPosition;
                pos[axis] += bounds.min[axis] - b.min[axis] + (bounds.size[axis] - b.size[axis]) * fraction;
                views[i].anchoredPosition = pos;
            }
            CommitGeometry(indices, false);
        }
    }
}
