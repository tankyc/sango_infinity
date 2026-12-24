using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Sango.UI
{
    // 仅在移动端挂到编辑器的全屏内容层。安全区不足时等比缩放，键盘弹出时只平移，不改变布局。
    internal sealed class EditorMobileLayout : MonoBehaviour
    {
        RectTransform frame, parent;
        UIFullScreenFit full;
        Rect viewport;
        Canvas canvas;
        Vector2 minimum, parentSize, home;
        Vector2Int resolution;
        Rect safe;
        float lift;
        readonly Vector3[] corners = new Vector3[4];

        internal static void Install(RectTransform target, Vector2 design)
        {
            if (!target || target.GetComponent<EditorMobileLayout>() ||
                !(target.parent is RectTransform container)) return;
            var layout = target.gameObject.AddComponent<EditorMobileLayout>();
            if (target.TryGetComponent<UIFullScreenFit>(out var fit) && fit.enabled &&
                fit.FitMode != UIFullScreenFit.Mode.None) layout.full = fit;
            layout.frame = target;
            layout.parent = container;
            layout.minimum = design;
            layout.canvas = container.GetComponentInParent<Canvas>(true);
            layout.Refresh();
        }

        internal static void Expand(Graphic graphic, float x, float y)
        {
            if (graphic) graphic.raycastPadding = new Vector4(-x, -y, -x, -y);
        }

        internal static void Fit(RectTransform frame, Vector2 parentSize, Vector2 screen, Rect safe, Vector2 minimum)
        {
            if (screen.x <= 0 || screen.y <= 0 || parentSize.x <= 0 || parentSize.y <= 0) return;
            if (safe.width <= 0 || safe.height <= 0) safe = new Rect(Vector2.zero, screen);
            Vector2 center = new Vector2(safe.center.x / screen.x, safe.center.y / screen.y);
            Vector2 available = new Vector2(parentSize.x * safe.width / screen.x, parentSize.y * safe.height / screen.y);
            float scale = Mathf.Min(1f, Mathf.Min(available.x / minimum.x, available.y / minimum.y));
            frame.anchorMin = frame.anchorMax = center;
            frame.localScale = new Vector3(scale, scale, 1);
            frame.sizeDelta = available / scale;
            frame.anchoredPosition = Vector2.Scale(frame.pivot - Vector2.one * .5f, available);
        }

        void Refresh()
        {
            resolution = new Vector2Int(Screen.width, Screen.height);
            safe = Screen.safeArea;
            parentSize = parent.rect.size;
            if (full)
            {
                viewport = resolution.x > 0 && resolution.y > 0 && safe.width > 0 && safe.height > 0
                    ? new Rect(safe.x / resolution.x, safe.y / resolution.y, safe.width / resolution.x, safe.height / resolution.y)
                    : new Rect(0, 0, 1, 1);
                full.SetViewport(viewport, 0);
            }
            else Fit(frame, parentSize, resolution, safe, minimum);
            home = frame.anchoredPosition;
            lift = 0;
        }

        internal static float KeyboardLift(float bottom, float top, float keyboard, float ceiling)
        {
            return Mathf.Clamp(keyboard - bottom, 0, Mathf.Max(0, ceiling - top));
        }

        void LateUpdate()
        {
            if (!frame || !parent) return;
            if (resolution.x != Screen.width || resolution.y != Screen.height ||
                safe != Screen.safeArea || parentSize != parent.rect.size) Refresh();
            if (resolution.y <= 0 || parentSize.y <= 0) return;
            float offset = 0;
            var system = EventSystem.current;
            var target = system ? system.currentSelectedGameObject : null;
            if (target && target.transform.IsChildOf(frame) && target.TryGetComponent<InputField>(out var input)
                && input.isFocused && TouchScreenKeyboard.visible)
            {
                var camera = canvas && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                    ? canvas.rootCanvas.worldCamera : null;
                ((RectTransform)input.transform).GetWorldCorners(corners);
                float pixels = resolution.y / parentSize.y;
                float bottom = RectTransformUtility.WorldToScreenPoint(camera, corners[0]).y - lift * pixels;
                float top = RectTransformUtility.WorldToScreenPoint(camera, corners[2]).y - lift * pixels;
                float keyboard = TouchScreenKeyboard.area.yMax;
                // 部分 Android 输入法只提供可见状态。
                if (keyboard <= 0) keyboard = resolution.y * .48f;
                offset = KeyboardLift(bottom, top, keyboard + 12, (safe.height > 0 ? safe.yMax : resolution.y) - 8) / pixels;
            }
            if (Mathf.Abs(lift - offset) < .1f) return;
            lift = offset;
            if (full) full.SetViewport(viewport, lift);
            else frame.anchoredPosition = home + Vector2.up * lift;
        }

        void OnDisable()
        {
            if (full) full.SetViewport(viewport, 0);
            else if (frame && lift != 0) frame.anchoredPosition = home;
            lift = 0;
        }
    }
}
