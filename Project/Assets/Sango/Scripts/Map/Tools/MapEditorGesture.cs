using UnityEngine;

namespace Sango.Tools
{
    // One gesture owns all fingers until the last one lifts. No synthetic mouse input
    // is read on touch devices. Keep this independent of Input for EditMode replay.
    internal sealed class MapEditorGesture
    {
        internal enum Action { None, Begin, Preview, Stroke, Release, Interrupt, Navigate }
        enum Owner { Idle, Canvas, Pan, Pair, Blocked }
        Owner owner;
        int first, second;
        Vector2 origin, previous;
        float span;
        bool dragged;

        internal Vector2 Position { get; private set; }
        internal Vector2 Delta { get; private set; }
        internal float Scale { get; private set; }
        internal bool Dragged => dragged;
        internal bool Active => owner == Owner.Canvas;

        internal void Block() => owner = Owner.Blocked;

        internal Action Step(int count, Touch a, Touch b, bool blocked, bool pan, float threshold)
        {
            Delta = Vector2.zero;
            Scale = 1;
            if (count == 0)
            {
                bool wasEditing = Active;
                owner = Owner.Idle;
                return wasEditing ? Action.Interrupt : Action.None;
            }
            // 手机上点完工具立刻落笔时，两次触摸之间不一定有 touchCount == 0 的帧。
            bool released = count <= 2 && Ended(a) && (count == 1 || Ended(b));
            if (owner == Owner.Blocked || blocked || count > 2 || a.phase == TouchPhase.Canceled ||
                (count == 2 && b.phase == TouchPhase.Canceled))
                return Stop(released);

            if (count == 2)
            {
                if (a.phase == TouchPhase.Ended || b.phase == TouchPhase.Ended) return Stop(released);
                Vector2 middle = (a.position + b.position) * .5f;
                float distance = Vector2.Distance(a.position, b.position);
                bool samePair = owner == Owner.Pair &&
                    ((first == a.fingerId && second == b.fingerId) ||
                     (second == a.fingerId && first == b.fingerId));
                if (samePair)
                {
                    Delta = middle - previous;
                    if (span > threshold && distance > threshold)
                        Scale = Mathf.Clamp(distance / span, .5f, 2f);
                }
                first = a.fingerId;
                second = b.fingerId;
                previous = Position = middle;
                span = distance;
                owner = Owner.Pair;
                return samePair ? Action.Navigate : Action.Interrupt;
            }

            if (owner == Owner.Pair) return Stop(released);
            Position = a.position;
            if (owner == Owner.Idle)
            {
                if (a.phase != TouchPhase.Began) return Stop(released);
                owner = pan ? Owner.Pan : Owner.Canvas;
                previous = origin = Position;
                first = a.fingerId;
                dragged = false;
                return pan ? Action.None : Action.Begin;
            }
            if (first != a.fingerId || a.phase == TouchPhase.Began) return Stop(released);
            bool up = a.phase == TouchPhase.Ended;
            if (owner == Owner.Pan)
            {
                Delta = Position - previous;
                previous = Position;
                if (up) owner = Owner.Idle;
                return Delta == Vector2.zero ? Action.None : Action.Navigate;
            }
            if (!dragged) dragged = (Position - origin).sqrMagnitude > threshold * threshold;
            if (up)
            {
                owner = Owner.Idle;
                return Action.Release;
            }
            if (Position == previous) return Action.None;
            previous = Position;
            return dragged ? Action.Stroke : Action.Preview;
        }

        static bool Ended(Touch touch) => touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled;

        Action Stop(bool released)
        {
            bool wasEditing = Active;
            owner = released ? Owner.Idle : Owner.Blocked;
            return wasEditing ? Action.Interrupt : Action.None;
        }
    }
}
