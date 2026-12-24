using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using URect = UnityEngine.Rect;

namespace Sango.UI
{
    public sealed partial class UiDesigner
    {
        static readonly Vector2[] resolutions = { new Vector2(1600, 900), new Vector2(1920, 1080),
            new Vector2(1440, 1080), new Vector2(2340, 1080), new Vector2(1080, 1920) };
        int resolution;
        RectTransform viewport, board, overlay, ghost;
        Text scaleText, resolutionText;
        bool snap = true, dragging, panning;
        float zoom = 1;
        readonly Vector3[] corners = new Vector3[4];
        readonly List<RectTransform> boxes = new List<RectTransform>();
        Vector2 lastViewport;
        string Dimensions => board.sizeDelta.x + " × " + board.sizeDelta.y;

        void BuildBoard()
        {
            var top = Tint(Fill(center, "Toolbar"), Slate);
            top.anchorMin = Vector2.up;
            top.offsetMin = new Vector2(0, -56);
            string[] titles = { "靠左", "水平居中", "靠右", "靠上", "垂直居中", "靠下" };
            int x = 14;
            for (int i = 0; i < 6; i++)
            {
                int j = i;
                int width = i % 3 == 1 ? 92 : 64;
                Btn(top, titles[i], x, 10, width, 36, () => Align(j / 3, (j < 3 ? j : 5 - j) * .5f), size:16);
                x += width + (i == 2 ? 16 : 6);
            }
            Button snapButton = null;
            snapButton = Btn(top, "吸附   8 px", x + 16, 10, 126, 36, () =>
            {
                snap = !snap;
                snapButton.GetComponentInChildren<Text>().text = snap ? "吸附   8 px" : "自由移动";
                snapButton.image.color = snap ? Deep : Tile;
            }, Deep, Jade);
            copySelection = Btn(top, "复制", x + 158, 10, 82, 36, Duplicate);
            deleteSelection = Btn(top, "删除", x + 246, 10, 82, 36, Delete, Tile, Danger);

            viewport = Tint(Fill(center, "Viewport", 0, 58, 0, 54), Ink, true);
            viewport.gameObject.AddComponent<RectMask2D>();
            var grid = Fill(viewport, "Dots").gameObject.AddComponent<UiDesignGrid>();
            grid.raycastTarget = false;
            grid.color = Edge;
            board = Tint(Mid(viewport, "Paper", 1600, 900), new Color32(44, 68, 77, 255));
            board.gameObject.AddComponent<RectMask2D>();
            overlay = Fill(viewport, "Selection");
            var pointer = viewport.gameObject.AddComponent<UiDesignPointer>();
            pointer.down = PointerDown;
            pointer.begin = BeginDrag;
            pointer.move = Drag;
            pointer.end = EndDrag;
            pointer.cancel = CancelMove;
            pointer.pinch = Pinch;
            pointer.wheel = e => Zoom(Mathf.Pow(1.14f, e.scrollDelta.y), Local(viewport, e));

            var bottom = Tint(Fill(center, "Zoom"), Slate);
            bottom.anchorMax = Vector2.right;
            bottom.offsetMax = new Vector2(0, 52);
            resolutionText = Btn(bottom, Dimensions, 14, 8, 168, 36, () =>
            {
                board.sizeDelta = resolutions[resolution = (resolution + 1) % resolutions.Length];
                resolutionText.text = Dimensions;
                UiOriginalWindow.Arrange(views[0]);
                Fit();
                Inspect(false);
            }).GetComponentInChildren<Text>();
            Btn(bottom, "－", 204, 8, 42, 36, () => Zoom(.8f, Vector2.zero));
            scaleText = Label(bottom, "", 246, 8, 82, 36, 17, Bright, TextAnchor.MiddleCenter);
            Btn(bottom, "＋", 328, 8, 42, 36, () => Zoom(1.25f, Vector2.zero));
            Btn(bottom, "适配", 378, 8, 82, 36, Fit);
            Btn(bottom, "实际大小", 468, 8, 108, 36, () => Zoom(1f / zoom, Vector2.zero));
            Label(bottom, Application.isMobilePlatform ? "双指缩放和平移" : "滚轮缩放    ·    中键平移", 610, 8, 286, 36, 15, Muted);
        }

        void LateUpdate()
        {
            if (viewport && viewport.rect.size != lastViewport) Fit();
        }

        void Fit()
        {
            lastViewport = viewport.rect.size;
            board.anchoredPosition = Vector2.zero;
            float scale = Mathf.Min((lastViewport.x - 56) / board.sizeDelta.x, (lastViewport.y - 48) / board.sizeDelta.y);
            Zoom(scale / zoom, Vector2.zero);
        }

        void Pinch(Vector2 from, Vector2 to, float factor)
        {
            if (modal || ghost || dragging) return;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, from, null, out var before);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, to, null, out var after);
            Zoom(factor, before, after - before);
        }

        void Zoom(float factor, Vector2 focus, Vector2 pan = default)
        {
            if (dragging) return;
            float next = Mathf.Clamp(zoom * factor, .1f, 4);
            board.anchoredPosition = focus + pan + (board.anchoredPosition - focus) * (next / zoom);
            zoom = next;
            board.localScale = new Vector3(zoom, zoom, 1);
            scaleText.text = Mathf.RoundToInt(zoom * 100) + "%";
            Outline();
        }

        static Vector2 Local(RectTransform parent, PointerEventData e)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, e.position, e.pressEventCamera, out var p);
            return p;
        }

        URect LocalBounds(RectTransform r, RectTransform space)
        {
            r.GetWorldCorners(corners);
            Vector2 min = space.InverseTransformPoint(corners[0]), max = min;
            for (int i = 1; i < 4; i++)
            {
                Vector2 v = space.InverseTransformPoint(corners[i]);
                min = Vector2.Min(min, v);
                max = Vector2.Max(max, v);
            }
            return URect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        RectTransform Box()
        {
            var r = Rect(overlay, "Frame");
            for (int i = 0; i < 4; i++)
            {
                var line = Tint(Rect(r, "Edge"), Jade);
                var a = i % 2 == 0 ? Vector2.up : Vector2.right;
                line.anchorMin = i > 1 ? Vector2.one - a : Vector2.zero;
                line.anchorMax = line.anchorMin + a;
                line.sizeDelta = (Vector2.one - a) * 2;
            }
            for (int i = 0; i < 4; i++)
            {
                int side = Application.isMobilePlatform ? 16 : 10;
                var handle = Tint(Mid(r, "Corner", side, side), Gold);
                handle.anchorMin = handle.anchorMax = new Vector2(i % 2, i / 2);
            }
            boxes.Add(r);
            return r;
        }

        void Outline()
        {
            int count = 0;
            foreach (int id in selection)
            {
                int i = doc.IndexOfId(id);
                if (i < 0 || !views[i].gameObject.activeInHierarchy) continue;
                var box = count < boxes.Count ? boxes[count] : Box();
                count++;
                box.gameObject.SetActive(true);
                var bounds = LocalBounds(views[i], overlay);
                box.anchoredPosition = bounds.center;
                box.sizeDelta = bounds.size;
                bool resize = selection.Count == 1 && i > 0 && !Driven(i) && !doc.IsLocked(i);
                for (int j = 4; j < 8; j++) box.GetChild(j).gameObject.SetActive(resize);
            }
            for (int i = count; i < boxes.Count; i++) boxes[i].gameObject.SetActive(false);
        }

        int Hit(PointerEventData e, bool containers)
        {
            if (!RectTransformUtility.RectangleContainsScreenPoint(board, e.position, e.pressEventCamera)) return -1;
            for (int i = views.Length - 1; i >= 0; i--)
            {
                var r = views[i];
                if (!r.gameObject.activeInHierarchy || (containers && !Container(i)) ||
                    !RectTransformUtility.RectangleContainsScreenPoint(r, e.position, e.pressEventCamera) || doc.IsLocked(i)) continue;
                var mask = r.parent.GetComponentInParent<RectMask2D>();
                if (mask && !RectTransformUtility.RectangleContainsScreenPoint(mask.rectTransform, e.position, e.pressEventCamera)) continue;
                return i;
            }
            return -1;
        }

        int pressed;
        Vector2 corner, start, origin, size, deltaSize;
        int[] moving;
        Vector2[] positions;
        RectTransform dragSpace;
        void PointerDown(PointerEventData e)
        {
            panning = e.button == PointerEventData.InputButton.Middle;
            pressed = -1;
            start = Local(viewport, e);
            if (panning) { origin = board.anchoredPosition; return; }
            if (e.button != PointerEventData.InputButton.Left) return;
            corner = Vector2.zero;
            int current = Primary;
            if (selection.Count == 1 && current > 0 && boxes.Count > 0 && boxes[0].gameObject.activeSelf &&
                !doc.IsLocked(current) && !Driven(current))
            {
                var b = boxes[0];
                var d = start - b.anchoredPosition;
                float reach = e.pointerId >= 0 ? 22 : 10;
                if (Mathf.Abs(Mathf.Abs(d.x) - b.sizeDelta.x * .5f) < reach &&
                    Mathf.Abs(Mathf.Abs(d.y) - b.sizeDelta.y * .5f) < reach)
                {
                    pressed = current;
                    corner = new Vector2(Mathf.Sign(d.x), Mathf.Sign(d.y));
                }
            }
            if (pressed < 0)
            {
                pressed = Hit(e, false);
                if (pressed < 0) { selection.Clear(); SyncSelection(true); return; }
                if (multi || Ctrl || !selection.Contains(doc.IdAt(pressed))) Select(pressed, multi || Ctrl);
                if (!selection.Contains(doc.IdAt(pressed))) { pressed = -1; return; }
            }
            dragSpace = (RectTransform)views[pressed].parent;
            start = Local(dragSpace, e);
        }

        void BeginDrag(PointerEventData e)
        {
            if (panning) { dragging = true; return; }
            if (pressed <= 0) return;
            moving = Indices();
            foreach (int i in moving)
                if (i == 0 || views[i].parent != dragSpace || doc.IsLocked(i) || Driven(i))
                {
                    Status("只能拖动同一容器里的自由布局子项。可在属性中选择忽略父布局。", true);
                    return;
                }
            var r = views[pressed];
            positions = new Vector2[moving.Length];
            for (int j = 0; j < moving.Length; j++) positions[j] = views[moving[j]].anchoredPosition;
            origin = r.anchoredPosition;
            size = r.rect.size;
            deltaSize = r.sizeDelta;
            dragging = true;
        }

        Vector2 Snap(Vector2 v)
        {
            float step = snap ? 8f : 1f;
            return new Vector2(Mathf.Round(v.x / step), Mathf.Round(v.y / step)) * step;
        }

        void Drag(PointerEventData e)
        {
            if (!dragging) return;
            if (panning) board.anchoredPosition = origin + Local(viewport, e) - start;
            else
            {
                Vector2 delta = Local(dragSpace, e) - start;
                if (corner == Vector2.zero)
                {
                    delta = Snap(origin + delta) - origin;
                    for (int j = 0; j < moving.Length; j++) views[moving[j]].anchoredPosition = positions[j] + delta;
                }
                else
                {
                    var r = views[pressed];
                    var local = r.InverseTransformVector(dragSpace.TransformVector(delta));
                    var change = Vector2.Max(Vector2.one, Snap(size + Vector2.Scale(corner, local))) - size;
                    r.sizeDelta = deltaSize + change;
                    var factor = r.pivot - (Vector2.one - corner) * .5f;
                    var shift = r.TransformVector(Vector2.Scale(change, factor));
                    r.anchoredPosition = origin + (Vector2)dragSpace.InverseTransformVector(shift);
                }
            }
            Outline();
        }

        void CancelMove()
        {
            if (!dragging) return;
            dragging = false;
            if (!panning)
            {
                for (int j = 0; j < moving.Length; ++j)
                    if (views[moving[j]]) views[moving[j]].anchoredPosition = positions[j];
                if (views[pressed]) views[pressed].sizeDelta = deltaSize;
                Outline();
            }
            panning = false;
        }

        void EndDrag(PointerEventData e)
        {
            if (!dragging) return;
            dragging = false;
            if (!panning) Safe(() => CommitGeometry(moving, corner != Vector2.zero));
            panning = false;
        }

        void Preview()
        {
            if (original != null) { CompareOriginal(); return; }
            var p = Dialog("交互预览    /    " + Dimensions + (Application.isMobilePlatform ? "" : "    /    Esc 返回"), 1540, 856);
            var area = Tint(At(p, "Screen", 24, 78, 1492, 708), Ink, true);
            area.gameObject.AddComponent<RectMask2D>();
            var paper = Tint(Mid(area, "Preview", board.sizeDelta.x, board.sizeDelta.y), Tile, true);
            paper.gameObject.AddComponent<RectMask2D>();
            paper.localScale = Vector3.one * Mathf.Min(1492f / board.sizeDelta.x, 708f / board.sizeDelta.y);
            var controls = doc.Layout.BuildPreview(paper, true);
            for (int i = 0; i < controls.Length; i++)
            {
                var action = doc.Nodes[i].click;
                if (string.IsNullOrEmpty(action) || !controls[i].TryGetComponent<Button>(out var button)) continue;
                if (action == "close") button.onClick.AddListener(Dismiss);
                else button.onClick.AddListener(() => { if (problem) problem.text = "预览已拦截游戏动作    " + action; });
            }
            Btn(p, "返回编辑", 1366, 798, 150, 40, Dismiss, Deep, Jade);
        }
    }
}
