using UnityEngine;

namespace Sango.Core
{
    // 归一化到屏幕短边。识别前累计小位移，锁定后只消费上一帧以来的变化。
    public struct MapGestureController
    {
        public enum Mode { Pending, Zoom, Yaw, Pitch }
        public Mode Current { get; private set; }
        float span;
        Vector2 center;

        public void Begin(Vector2 a, Vector2 b)
        {
            Current = Mode.Pending;
            center = (a + b) * .5f;
            span = Vector2.Distance(a, b);
        }

        public Vector2 Step(Vector2 a, Vector2 b, float shortSide, out float logZoom)
        {
            logZoom = 0;
            float scale = Mathf.Max(1, shortSide);
            float next = Vector2.Distance(a, b);
            if (Mathf.Min(next, span) < scale * .025f)
            {
                Begin(a,b);
                return Vector2.zero;
            }
            Vector2 mid = (a + b) * .5f;
            Vector2 drag = (mid - center) / scale;
            float change = Mathf.Abs(next - span) / scale;
            if (Current == Mode.Pending)
            {
                if (Mathf.Max(change, drag.magnitude) < .005f) return Vector2.zero;
                Current = change >= drag.magnitude ? Mode.Zoom :
                    Mathf.Abs(drag.x) > Mathf.Abs(drag.y) ? Mode.Yaw : Mode.Pitch;
            }
            if (Current == Mode.Zoom) logZoom = Mathf.Log(next / span);
            span = next;
            center = mid;
            if (Current == Mode.Yaw) return new Vector2(drag.x * 115, 0);
            if (Current == Mode.Pitch) return new Vector2(0, drag.y * 75);
            return Vector2.zero;
        }
    }
}
