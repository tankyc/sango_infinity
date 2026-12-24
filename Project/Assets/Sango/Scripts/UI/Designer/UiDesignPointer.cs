using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Sango.UI
{
    // 将指针事件直接送给当前工具，画布不做每帧命中扫描。
    public sealed class UiDesignPointer : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IBeginDragHandler,
        IDragHandler, IEndDragHandler, IScrollHandler
    {
        public Action<PointerEventData> down, begin, move, end, wheel;
        // 只有画布注册双指手势。元件库、属性栏和桌面鼠标继续使用原来的派发路径。
        internal Action<Vector2, Vector2, float> pinch;
        internal Action cancel;
        int first = -1, second = -1;
        Vector2 a, b;
        bool moved, multi;
        bool Touch(PointerEventData e) => pinch != null && e.pointerId >= 0;

        public void OnPointerDown(PointerEventData e)
        {
            if (!Touch(e)) { down?.Invoke(e); return; }
            if (first < 0 && second < 0)
            {
                first = e.pointerId;
                a = e.position;
                moved = multi = false;
            }
            else if (!multi && e.pointerId != first)
            {
                second = e.pointerId;
                b = e.position;
                multi = true;
                if (moved) cancel?.Invoke();
            }
        }

        public void OnBeginDrag(PointerEventData e)
        {
            if (Touch(e))
            {
                if (multi || e.pointerId != first) return;
                // 延迟单指选中，双指缩放不应触发选中或取消选中。
                moved = true;
                var position = e.position;
                try { e.position = a; down?.Invoke(e); }
                finally { e.position = position; }
            }
            begin?.Invoke(e);
        }

        public void OnDrag(PointerEventData e)
        {
            if (!Touch(e)) { move?.Invoke(e); return; }
            if (e.pointerId != first && e.pointerId != second) return;
            if (!multi) { a = e.position; move?.Invoke(e); return; }
            if (first < 0 || second < 0) return;
            Vector2 before = (a + b) * .5f;
            float distance = Vector2.Distance(a, b);
            if (e.pointerId == first) a = e.position;
            else b = e.position;
            float next = Vector2.Distance(a, b);
            pinch(before, (a + b) * .5f, distance < 8 || next < 8 ? 1 : next / distance);
        }

        public void OnPointerUp(PointerEventData e)
        {
            if (!Touch(e)) return;
            if (e.pointerId == second) second = -1;
            else if (e.pointerId == first)
            {
                first = -1;
                if (multi) return;
                if (moved) end?.Invoke(e);
                else down?.Invoke(e);
            }
        }

        public void OnEndDrag(PointerEventData e)
        {
            if (!Touch(e)) end?.Invoke(e);
        }

        void OnDisable()
        {
            if (first >= 0 && moved && !multi) cancel?.Invoke();
            first = second = -1;
        }
        public void OnScroll(PointerEventData e)
        {
            if (wheel != null) wheel(e);
            else ExecuteEvents.ExecuteHierarchy(transform.parent.gameObject, e, ExecuteEvents.scrollHandler);
        }
    }
}
