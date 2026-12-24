using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    /// <summary>按父级可见区域缩放整棵子树。全屏窗口以画布为边界，工坊以模拟屏幕为边界。</summary>
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(RectTransform))]
    [AddComponentMenu("Sango/UI/UIFullScreenFit (全屏等比缩放)")]
    public sealed class UIFullScreenFit : MonoBehaviour, ILayoutIgnorer
    {
        public enum Mode
        {
            [InspectorName("关闭")] None,
            [InspectorName("等高裁剪")] Height,
            [InspectorName("等宽裁剪")] Width,
            [InspectorName("自动铺满")] Cover
        }

        [SerializeField, InspectorName("全屏适配")]
        [Tooltip("等高匹配父级高度，等宽匹配父级宽度。自动铺满会选择不留空的比例。")]
        Mode mode = Mode.Cover;
        [SerializeField, InspectorName("设计宽高")]
        [Tooltip("填写原始设计稿的宽和高。脚本会将本节点和子节点一起居中等比缩放。")]
        Vector2 referenceSize = new Vector2(1920, 1080);
        public Mode FitMode => mode;
        public Vector2 ReferenceSize => referenceSize;
        public bool ignoreLayout => isActiveAndEnabled && mode != Mode.None;
        internal string Key => mode == Mode.Height ? "height" : mode == Mode.Width ? "width" :
            mode == Mode.Cover ? "cover" : "none";

        RectTransform rect;
        DrivenRectTransformTracker tracker;
        Vector2 min, max, size, position;
        Vector3 scale;
        bool driving, applying;
        Rect viewport = new Rect(0, 0, 1, 1);
        float keyboardLift;

        // 手机窗口根节点可提供归一化安全区，避免两个组件同时写锚点和缩放。
        internal void SetViewport(Rect bounds, float lift)
        {
            viewport = bounds;
            keyboardLift = lift;
            Refresh();
        }

        // 编辑工具可读取适配前的布局，不依赖工坊或其他游戏脚本。
        internal bool TryGetOriginalLayout(out Vector2 anchorMin, out Vector2 anchorMax,
            out Vector2 anchoredPosition, out Vector2 sizeDelta, out Vector3 localScale)
        {
            anchorMin = min;
            anchorMax = max;
            anchoredPosition = position;
            sizeDelta = size;
            localScale = scale;
            return driving;
        }

        public void Configure(Mode value, Vector2 design)
        {
            mode = value;
            referenceSize = design;
            if (!enabled && mode != Mode.None) enabled = true;
            Refresh();
        }

        void OnEnable() => Refresh();
        void OnTransformParentChanged() => Refresh();
        void OnRectTransformDimensionsChange() => Refresh();
        void OnDisable() => Restore();

#if UNITY_EDITOR
        void OnValidate()
        {
            // Inspector 序列化期间不能写 RectTransform。
            UnityEditor.EditorApplication.delayCall -= AfterValidate;
            UnityEditor.EditorApplication.delayCall += AfterValidate;
        }

        void AfterValidate()
        {
            if (this) Refresh();
        }
#endif

        void Refresh()
        {
            if (applying || !isActiveAndEnabled) return;
            if (!rect) rect = (RectTransform)transform;
            if (mode == Mode.None || !(rect.parent is RectTransform parent) ||
                !(referenceSize.x >= 1 && referenceSize.y >= 1 && referenceSize.x <= 1000000 && referenceSize.y <= 1000000))
            {
                Restore();
                return;
            }
            var available = Vector2.Scale(parent.rect.size, viewport.size);
            applying = true;
            try
            {
                if (!driving)
                {
                    min = rect.anchorMin;
                    max = rect.anchorMax;
                    size = rect.sizeDelta;
                    position = rect.anchoredPosition;
                    scale = rect.localScale;
                    tracker.Add(this, rect, DrivenTransformProperties.Anchors | DrivenTransformProperties.SizeDelta |
                        DrivenTransformProperties.AnchoredPosition | DrivenTransformProperties.ScaleX | DrivenTransformProperties.ScaleY);
                    driving = true;
                }
                // 以拉伸锚点接收父级尺寸变化，尺寸增量抵消拉伸，让子节点始终在设计坐标系中布局。
                if (rect.anchorMin != viewport.min) rect.anchorMin = viewport.min;
                if (rect.anchorMax != viewport.max) rect.anchorMax = viewport.max;
                if (available.x <= 0 || available.y <= 0) return;
                float sx = available.x / referenceSize.x, sy = available.y / referenceSize.y;
                float factor = mode == Mode.Height ? sy : mode == Mode.Width ? sx : Mathf.Max(sx, sy);
                var delta = referenceSize - available;
                var localScale = new Vector3(factor, factor, rect.localScale.z);
                if (rect.sizeDelta != delta) rect.sizeDelta = delta;
                if (rect.localScale != localScale) rect.localScale = localScale;
                var anchored = Vector2.Scale(rect.pivot - Vector2.one * .5f, referenceSize * factor - available);
                anchored.y += keyboardLift;
                if (rect.anchoredPosition != anchored) rect.anchoredPosition = anchored;
            }
            finally { applying = false; }
        }

        void Restore()
        {
            if (!driving) return;
            applying = true;
            driving = false;
            try
            {
                tracker.Clear();
                if (!rect) return;
                rect.anchorMin = min;
                rect.anchorMax = max;
                rect.sizeDelta = size;
                rect.anchoredPosition = position;
                rect.localScale = scale;
            }
            finally { applying = false; }
        }
    }
}
