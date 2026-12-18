using UnityEngine;

namespace Sango.Core
{
    public struct MapGestureController
    {
        Vector2 previousA, previousB;
        float span;
        bool zooming;

        public void Begin(Vector2 a, Vector2 b)
        {
            previousA = a;
            previousB = b;
            span = Vector2.Distance(a, b);
            zooming = false;
        }

        public Vector2 Step(Vector2 a, Vector2 b, float shortSide, out float logZoom)
        {
            logZoom = 0;
            float scale = Mathf.Max(1, shortSide);
            // 旧版逐帧判断同向，用第一指同时控制两轴，转速仍按屏幕短边换算。
            Vector2 delta = a - previousA;
            if (Vector2.Dot(delta, b - previousB) > 0)
            {
                Begin(a, b);
                return new Vector2(delta.x * 115, delta.y * 75) / scale;
            }

            previousA = a;
            previousB = b;
            float next = Vector2.Distance(a, b);
            if (Mathf.Min(next, span) < scale * .025f)
            {
                Begin(a, b);
                return Vector2.zero;
            }
            // 只对捏合累计起始阈值，慢速同向滑动无需等待。
            if (!zooming && Mathf.Abs(next - span) < scale * .005f) return Vector2.zero;
            zooming = true;
            logZoom = Mathf.Log(next / span);
            span = next;
            return Vector2.zero;
        }
    }
}
