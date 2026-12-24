using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace Sango.Tools
{
    // A vertical swipe beginning on a slider belongs to the scroll view.
    internal sealed class StudioSlider : Slider, IBeginDragHandler, IEndDragHandler
    {
        internal ScrollRect panel;
        bool scrolling, pending;
        public override void OnPointerDown(PointerEventData e)
        {
            pending = e.pointerId >= 0;
            if (!pending) base.OnPointerDown(e);
        }
        public override void OnInitializePotentialDrag(PointerEventData e) => e.useDragThreshold = true;
        public void OnBeginDrag(PointerEventData e)
        {
            var delta=e.position-e.pressPosition;
            scrolling=pending && Mathf.Abs(delta.y)>Mathf.Abs(delta.x);
            pending=false;
            if (scrolling) panel.OnBeginDrag(e);
        }
        public override void OnDrag(PointerEventData e)
        {
            if (scrolling) panel.OnDrag(e);
            else base.OnDrag(e);
        }
        public void OnEndDrag(PointerEventData e)
        {
            if (scrolling) panel.OnEndDrag(e);
            scrolling=false;
        }
        public override void OnPointerUp(PointerEventData e)
        {
            if (pending && e.eligibleForClick) base.OnPointerDown(e);
            pending=false;
            base.OnPointerUp(e);
        }
    }
}
