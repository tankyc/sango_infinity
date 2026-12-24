using UnityEngine;
using Box = UnityEngine.Rect;

namespace Sango.Tools
{
    // IMGUI buttons take mouse capture on press. Let a vertical finger swipe take
    // it back before release, without hijacking horizontal sliders or the scrollbar.
    internal struct PanelSwipe
    {
        Vector2 origin;
        float initialY;
        bool pressed, scrolling, cancelled;

        internal bool Step(EventType type, Vector2 point, Box viewport, bool multi, ref Vector2 scroll)
        {
            if (type == EventType.MouseDown)
            {
                this = default;
                viewport.width -= 26;
                if (!viewport.Contains(point)) return false;
                origin = point;
                initialY = scroll.y;
                pressed = true;
            }
            if (!pressed) return false;
            if (multi) cancelled = true;
            if (type == EventType.MouseUp)
            {
                bool consumed = scrolling || cancelled;
                this = default;
                return consumed;
            }
            if (type != EventType.MouseDrag) return false;
            if (cancelled) return true;
            Vector2 delta = point - origin;
            if (!scrolling)
            {
                if (delta.sqrMagnitude < 64) return false;
                if (Mathf.Abs(delta.x) >= Mathf.Abs(delta.y)) { pressed = false; return false; }
                scrolling = true;
            }
            scroll.y = Mathf.Max(0, initialY - delta.y);
            return true;
        }

        internal void Handle(Box viewport, ref Vector2 scroll)
        {
            if (!MapEditor.TouchMode || !GUI.enabled) return;
            var evt = Event.current;
            if (evt.button != 0 || !Step(evt.type, evt.mousePosition, viewport, Input.touchCount > 1, ref scroll))
                return;
            GUIUtility.hotControl = 0;
            evt.Use();
        }
    }

    // Draw and hit-test in the same top-left coordinate system, including cutouts.
    internal readonly struct MapWorkspaceLayout
    {
        internal const int ToolCount = (int)MapEditor.Tool.Effect + 1;
        internal readonly float Scale;
        internal readonly Box Bounds, Header, Tools, Panel, Status;
        internal readonly bool BottomTools, Portrait;
        internal MapWorkspaceLayout(int width, int height, Box safe, float dpi, bool touch, bool left)
        {
            if (safe.width <= 0 || safe.height <= 0) safe = new Box(0, 0, width, height);
            float preferred = touch ? (dpi > 0 ? Mathf.Clamp(dpi / 165, 1, 4) :
                Mathf.Min(width, height) / 400f) : Mathf.Clamp(height / 1000f, 1, 1.8f);
            Scale = Mathf.Max(.01f, Mathf.Min(preferred, Mathf.Min(safe.height / 360f, safe.width / 400f)));
            Bounds = new Box(safe.x / Scale, (height - safe.yMax) / Scale, safe.width / Scale, safe.height / Scale);
            float w = Bounds.width, h = Bounds.height;
            BottomTools = touch || h < 54 + 24 + ToolCount * 58 + 12 || w < 890;
            Portrait = w < 670;
            Header = new Box(Bounds.x, Bounds.y, w, 54);
            Tools = BottomTools ? new Box(Bounds.x, Bounds.yMax - 57, w, 57)
                : new Box(Bounds.x + 10, Header.yMax + 12, 78, ToolCount * 58 + 12);
            float start = Bounds.x + (BottomTools ? 8 : 98);
            float bottom = Bounds.yMax - (BottomTools ? 64 : 10);
            float pw = Mathf.Min(376, w - 16);
            float ph = bottom - Header.yMax - 8;
            if (Portrait) ph = Mathf.Min(ph, Mathf.Max(210, h * .47f));
            Panel = new Box(left ? start : Bounds.xMax - pw - 8, bottom - ph, pw, ph);
            Status = new Box(start, bottom - 34, Mathf.Min(w - 16, 335), 34);
        }

        internal Box ToolButton(int index)
        {
            float unit = (Tools.width - 8) / ToolCount;
            return BottomTools
                ? new Box(Tools.x + 6 + index * unit, Tools.y + 6, unit - 4, 45)
                : new Box(Tools.x + 6, Tools.y + 8 + index * 58, 66, 52);
        }

        internal bool Covers(Vector2 point, bool panel, bool modal)
        {
            return modal || !Bounds.Contains(point) || Header.Contains(point) || Tools.Contains(point) ||
                (panel && Panel.Contains(point));
        }

        internal Box Center(float width, float height)
        {
            Vector2 size = new Vector2(Mathf.Min(width, Bounds.width - 20), Mathf.Min(height, Bounds.height - 20));
            return new Box(Bounds.center - size * .5f, size);
        }
    }
}
