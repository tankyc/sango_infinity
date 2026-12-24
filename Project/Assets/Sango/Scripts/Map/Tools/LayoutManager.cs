using UnityEngine;
using Box = UnityEngine.Rect;

namespace Sango.Tools
{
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
            // Leave room for the mode grid and brush size above the bottom tools on phones.
            float minHeight = touch && safe.width > safe.height * 1.4f ? 460f : 360f;
            Scale = Mathf.Max(.01f, Mathf.Min(preferred, Mathf.Min(safe.height / minHeight, safe.width / 400f)));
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
