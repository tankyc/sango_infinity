using UnityEngine;

namespace Sango.Tools
{
    // Floating inspectors are drawn above the workspace. Don't click through them.
    internal sealed class StudioRaycastFilter : MonoBehaviour, ICanvasRaycastFilter
    {
        public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera) =>
            !EditorWindow.IsPointOverUI(screenPoint);
    }
}
