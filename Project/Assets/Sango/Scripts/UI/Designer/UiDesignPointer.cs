using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Sango.UI
{
    // 将指针事件直接送给当前工具，画布不做每帧命中扫描。
    public sealed class UiDesignPointer : MonoBehaviour, IPointerDownHandler, IBeginDragHandler,
        IDragHandler, IEndDragHandler, IScrollHandler
    {
        public Action<PointerEventData> down, begin, move, end, wheel;
        public void OnPointerDown(PointerEventData e) => down?.Invoke(e);
        public void OnBeginDrag(PointerEventData e) => begin?.Invoke(e);
        public void OnDrag(PointerEventData e) => move?.Invoke(e);
        public void OnEndDrag(PointerEventData e) => end?.Invoke(e);
        public void OnScroll(PointerEventData e)
        {
            if (wheel != null) wheel(e);
            else ExecuteEvents.ExecuteHierarchy(transform.parent.gameObject, e, ExecuteEvents.scrollHandler);
        }
    }
}
