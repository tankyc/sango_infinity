using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    // 遮罩和事件命中共用圆心和半径，不依赖可读的 Alpha 贴图。
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MiniMapDisc : Image
    {
        public float Diameter => Mathf.Min(rectTransform.rect.width, rectTransform.rect.height);

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            if (overrideSprite != null)
            {
                base.OnPopulateMesh(vh);
                return;
            }
            vh.Clear();
            const int sides = 96;
            float radius = Diameter * .5f;
            Vector3 center = rectTransform.rect.center;
            vh.AddVert(center, color, Vector2.zero);
            for (int i = 0; i < sides; i++)
            {
                float a = i * 2 * Mathf.PI / sides;
                vh.AddVert(center + new Vector3(Mathf.Cos(a), Mathf.Sin(a)) * radius, color, Vector2.zero);
                vh.AddTriangle(0, i + 1, (i+1) % sides + 1);
            }
        }

        public override bool IsRaycastLocationValid(Vector2 screen, Camera cam)
        {
            if (overrideSprite != null) return base.IsRaycastLocationValid(screen, cam);
            float radius = Diameter * .5f;
            return RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screen, cam, out var p)
                && (p - rectTransform.rect.center).sqrMagnitude <= radius * radius;
        }
    }
}
