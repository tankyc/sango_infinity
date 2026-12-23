using UnityEngine;

namespace Sango.Core
{
    /// <summary>两指都短按并抬起才算点击。按 fingerId 跟踪，允许两指分帧落下和抬起。</summary>
    public struct TwoFingerTap
    {
        const float JoinTime = .12f;
        const float MaxDuration = .3f;
        public const float DragThreshold = .008f;

        enum Phase { Idle, Waiting, Pressed, Releasing }
        Phase phase;
        int firstId, secondId;
        Vector2 firstStart, secondStart;
        float startTime, startSpan;

        public bool WaitingForSecond => phase == Phase.Waiting;
        public bool Pending => phase == Phase.Pressed || phase == Phase.Releasing;

        public bool Step(Touch a, Touch? other, float now, float shortSide, out Vector2 center)
        {
            center = default;
            if (a.phase == TouchPhase.Began && (!other.HasValue || other.Value.phase == TouchPhase.Began))
            {
                phase = Phase.Waiting;
                firstId = a.fingerId;
                firstStart = a.position;
                startTime = now;
            }

            // 只保留本帧验证通过的状态，取消、换指或超时后不能再恢复成点击。
            Phase previous = phase;
            phase = Phase.Idle;
            if (previous == Phase.Idle || now - startTime > MaxDuration) return false;
            Touch b = other.GetValueOrDefault();
            if (other.HasValue && b.fingerId == firstId) (a, b) = (b, a);
            float limit = shortSide * DragThreshold;
            if (a.fingerId != firstId || a.phase == TouchPhase.Canceled ||
                (a.position - firstStart).sqrMagnitude >= limit * limit) return false;

            if (previous == Phase.Waiting)
            {
                if (now - startTime > JoinTime || a.phase == TouchPhase.Ended) return false;
                if (!other.HasValue)
                {
                    phase = Phase.Waiting;
                    return false;
                }
                if (b.phase != TouchPhase.Began || b.fingerId == firstId) return false;
                secondId = b.fingerId;
                secondStart = b.position;
                startSpan = Vector2.Distance(a.position, b.position);
                phase = Phase.Pressed;
                return false;
            }
            if (previous == Phase.Releasing)
            {
                if (other.HasValue) return false;
                if (a.phase == TouchPhase.Ended)
                {
                    center = (firstStart + secondStart) * .5f;
                    return true;
                }
                phase = Phase.Releasing;
                return false;
            }

            if (!other.HasValue || b.fingerId != secondId || a.phase == TouchPhase.Began ||
                b.phase == TouchPhase.Began || b.phase == TouchPhase.Canceled ||
                (b.position - secondStart).sqrMagnitude >= limit * limit) return false;
            float spanDelta = Vector2.Distance(a.position, b.position) - startSpan;
            if (Mathf.Abs(spanDelta) >= shortSide * MapGestureController.PinchThreshold) return false;

            if (a.phase == TouchPhase.Ended && b.phase == TouchPhase.Ended)
            {
                center = (firstStart + secondStart) * .5f;
                return true;
            }
            if (a.phase == TouchPhase.Ended)
            {
                firstId = secondId;
                (firstStart, secondStart) = (secondStart, firstStart);
            }
            phase = a.phase == TouchPhase.Ended || b.phase == TouchPhase.Ended ? Phase.Releasing : Phase.Pressed;
            return false;
        }
    }

    public struct MapGestureController
    {
        internal const float PinchThreshold = .005f;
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
            if (!zooming && Mathf.Abs(next - span) < scale * PinchThreshold) return Vector2.zero;
            zooming = true;
            logZoom = Mathf.Log(next / span);
            span = next;
            return Vector2.zero;
        }
    }
}
