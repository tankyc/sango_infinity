using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    public sealed partial class UiDesigner
    {
        const int TreeRowHeight = 34;
        sealed class TreeRow
        {
            public int index = -1;
            public RectTransform root;
            public Image guide;
            public Button select, toggleLock, toggleVisible;
            public Text name, lockText, visibleText;
        }

        readonly List<TreeRow> treeRows = new List<TreeRow>();
        readonly HashSet<int> treeSelection = new HashSet<int>();
        ScrollRect treeScroll;
        RectTransform treeContent;
        Text treeCount, multiText;
        Button multiButton, moveUp, moveDown, changeParent, saveGroup;
        int firstTreeRow = -1, visibleTreeRows;

        void BuildTree()
        {
            var panel = Fill(left, "Hierarchy", 0, 410);
            Tint(At(panel, "Divider", 12, 0, 286, 1), Edge);
            Label(panel, "层级", 12, 1, 56, 46, 19, Gold);
            treeCount = Label(panel, "", 72, 1, 130, 46, 15, Muted);
            multiButton = Btn(panel, "多选", 208, 8, 90, 32, () =>
            {
                multi = !multi;
                ShowTree(false);
            }, size: 15);
            multiText = multiButton.GetComponentInChildren<Text>();

            treeContent = Scroll(Fill(panel, "Layers", 12, 48, 18, 52), out treeScroll);
            var track = Tint(Fill(panel, "LayerScroll", 296, 48, 4, 52), Ink, true);
            var thumb = Tint(Fill(Fill(track, "Track", 0, 8, 0, 8), "Handle", 1, -8, 1, -8), Edge, true);
            var scrollbar = track.gameObject.AddComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.handleRect = thumb;
            scrollbar.targetGraphic = thumb.GetComponent<Image>();
            scrollbar.navigation = new Navigation { mode = Navigation.Mode.None };
            treeScroll.verticalScrollbar = scrollbar;
            treeScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            treeScroll.onValueChanged.AddListener(_ => BindTreeRows(false));

            var footer = Fill(panel, "LayerActions");
            footer.anchorMax = Vector2.right;
            footer.offsetMax = new Vector2(0, 50);
            moveUp = Btn(footer, "上移", 12, 5, 50, 36, () => Move(-1), size: 15);
            moveDown = Btn(footer, "下移", 68, 5, 50, 36, () => Move(1), size: 15);
            changeParent = Btn(footer, "更换父级", 124, 5, 80, 36, Reparent, size: 15);
            saveGroup = Btn(footer, "存为模板", 210, 5, 88, 36, SaveTemplate, Deep, Jade, 15);
        }

        void ShowTree(bool reset)
        {
            treeSelection.Clear();
            foreach (int id in selection) treeSelection.Add(id);
            treeCount.text = "已选 " + selection.Count + " / " + doc.Count;
            multiButton.image.color = multi ? Deep : Tile;
            multiText.text = multi ? "多选  开" : "多选  关";
            multiText.color = multi ? Jade : Bright;
            int current = Primary;
            bool custom = selection.Count > 0 && !treeSelection.Contains(doc.IdAt(0)) && !IncludesOriginal();
            copySelection.interactable = deleteSelection.interactable = custom;
            bool movable = custom && selection.Count == 1 && current > 0 && !doc.IsLocked(current);
            moveUp.interactable = moveDown.interactable = changeParent.interactable = movable;
            saveGroup.interactable = custom;

            float height = Mathf.Max(TreeRowHeight, treeScroll.viewport.rect.height);
            float length = doc.Count * TreeRowHeight;
            treeContent.sizeDelta = new Vector2(0, length);
            float top = treeContent.anchoredPosition.y;
            if (reset && current >= 0)
            {
                // 只滚动刚好足够的距离，连续点选相邻行时位置不跳动。
                treeScroll.StopMovement();
                float y = current * TreeRowHeight;
                if (y < top) top = y;
                else if (y + TreeRowHeight > top + height) top = y + TreeRowHeight - height;
            }
            treeContent.anchoredPosition = new Vector2(0, Mathf.Clamp(top, 0, Mathf.Max(0, length - height)));
            BindTreeRows(true);
        }

        TreeRow NewTreeRow()
        {
            var row = new TreeRow { root = At(treeContent, "Layer", 0, 0, 280, TreeRowHeight) };
            row.select = Btn(row.root, "选择", 0, 0, 188, 31, () =>
            {
                bool extend = multi || Ctrl;
                if (extend && selection.Remove(doc.IdAt(row.index))) SyncSelection();
                else Select(row.index, extend);
            }, size: 15);
            row.name = row.select.GetComponentInChildren<Text>();
            row.name.resizeTextForBestFit = false;
            row.name.alignment = TextAnchor.MiddleLeft;
            row.guide = Tint(At(row.root, "Depth", 0, 8, 3, 15), Edge).GetComponent<Image>();
            row.toggleLock = Btn(row.root, "锁定", 192, 0, 42, 31, () =>
            {
                doc.SetLocked(row.index, !doc.IsSelfLocked(row.index));
                SyncSelection();
            }, size: 14);
            row.lockText = row.toggleLock.GetComponentInChildren<Text>();
            row.toggleVisible = Btn(row.root, "隐藏", 238, 0, 42, 31, () =>
            {
                int i = row.index;
                bool visible = doc.Nodes[i].active == false;
                doc.SetVisible(i, visible);
                views[i].gameObject.SetActive(visible);
                UiOriginalWindow.Arrange(views[0]);
                SyncSelection();
            }, size: 14);
            row.visibleText = row.toggleVisible.GetComponentInChildren<Text>();
            return row;
        }

        // 池仅随视口高度增长，循环使用槽位。滚动一行时只重绑新进入视野的那一行。
        void BindTreeRows(bool force)
        {
            if (doc == null) return;
            int first = Mathf.Clamp(Mathf.FloorToInt(treeContent.anchoredPosition.y / TreeRowHeight), 0, doc.Count - 1);
            int count = Mathf.Clamp(Mathf.CeilToInt(treeScroll.viewport.rect.height / TreeRowHeight) + 1, 1, doc.Count - first);
            if (!force && first == firstTreeRow && count == visibleTreeRows) return;
            firstTreeRow = first;
            visibleTreeRows = count;
            while (treeRows.Count < count) treeRows.Add(NewTreeRow());
            int current = Primary;
            for (int offset = 0; offset < treeRows.Count; ++offset)
            {
                int i = first + offset;
                var row = treeRows[i % treeRows.Count];
                if (offset >= count)
                {
                    row.index = -1;
                    row.root.gameObject.SetActive(false);
                    continue;
                }
                if (!force && row.index == i) continue;
                row.root.gameObject.SetActive(true);
                row.index = i;
                row.root.anchoredPosition = new Vector2(0, -i * TreeRowHeight);
                var node = doc.Nodes[i];
                int indent = 6;
                for (int p = i; p > 0 && indent < 66; p = doc.Nodes[p].parent.Value) indent += 10;
                bool selected = treeSelection.Contains(doc.IdAt(i));
                row.select.image.color = selected ? Deep : (i % 2 == 0 ? Header : Slate);
                row.guide.rectTransform.anchoredPosition = new Vector2(indent, -8);
                row.guide.color = i == current ? Gold : selected ? Jade : Edge;
                row.name.rectTransform.offsetMin = new Vector2(indent + 8, 0);
                row.name.text = i == 0 ? windowName : node.name;
                row.name.color = i == current ? Gold : !views[i].gameObject.activeInHierarchy ? Muted : Bright;
                bool inherited = i > 0 && doc.IsLocked(node.parent.Value);
                bool locked = doc.IsSelfLocked(i);
                row.toggleLock.interactable = !inherited;
                row.lockText.text = inherited ? "父锁" : locked ? "解锁" : "锁定";
                row.lockText.color = inherited || locked ? Gold : Muted;
                row.toggleVisible.interactable = i > 0 && !locked && !inherited;
                row.visibleText.text = i == 0 ? "根" : node.active == false ? "显示" : "隐藏";
                row.visibleText.color = node.active == false ? Jade : Muted;
            }
        }
    }
}
