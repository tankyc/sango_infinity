using UnityEngine;
using UnityEngine.EventSystems;

namespace Sango.Tools
{
    internal sealed class StudioThumbnail : MonoBehaviour, IPointerClickHandler
    {
        internal System.Action pick, replace;
        public void OnPointerClick(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left) pick();
            if (e.button == PointerEventData.InputButton.Right) replace();
        }
    }
}
