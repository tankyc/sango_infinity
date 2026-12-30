using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    // One UI mesh, no per-particle objects or draws from the battle RNG.
    public sealed class EventWeatherGraphic : MaskableGraphic
    {
        string kind;
        float wind;
        int count;

        internal static EventWeatherGraphic Create(Transform root)
        {
            var go = new GameObject("Event weather", typeof(RectTransform), typeof(Canvas), typeof(EventWeatherGraphic));
            go.layer = root.gameObject.layer;
            go.transform.SetParent(root, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingLayerName = "Pop";
            canvas.sortingOrder = 105;
            var graphic = go.GetComponent<EventWeatherGraphic>();
            graphic.raycastTarget = false;
            graphic.rectTransform.anchorMin = Vector2.zero;
            graphic.rectTransform.anchorMax = Vector2.one;
            graphic.rectTransform.offsetMin = graphic.rectTransform.offsetMax = Vector2.zero;
            return graphic;
        }

        internal void Show(string type, int direction, int intensity)
        {
            kind = type;
            wind = Mathf.Clamp(direction, -100, 100) * .01f;
            count = Mathf.Clamp(intensity, 0, 100) * 3;
            SetVerticesDirty();
        }

        void Update() => SetVerticesDirty();

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect area = rectTransform.rect;
            bool snow = kind == "Snow", gust = kind == "Wind";
            var velocity = new Vector2(gust && wind == 0 ? .6f : wind, gust ? -.035f : snow ? -.14f : -1);
            for (int i = 0; i < count; ++i)
            {
                float depth = .45f + Mathf.Repeat(i * .618034f, .55f);
                float t = Time.unscaledTime * depth * (gust ? 2 : 1);
                float x = Mathf.Repeat(.754878f * i + t * velocity.x, 1);
                float y = Mathf.Repeat(.56984f * i + t * velocity.y, 1);
                Vector2 center = area.min + Vector2.Scale(area.size, new Vector2(x, y));
                Vector2 along = velocity.normalized * ((gust ? 32 : snow ? 2 : 12) * depth);
                Vector2 across = Vector2.Perpendicular(velocity.normalized) * ((snow ? 2 : .8f) * depth);
                Color32 tint = new Color(1, 1, 1, (snow ? .8f : gust ? .16f : .38f) * depth);
                int start = mesh.currentVertCount;
                mesh.AddVert(center - along - across, tint, Vector2.zero);
                mesh.AddVert(center - along + across, tint, Vector2.up);
                mesh.AddVert(center + along + across, tint, Vector2.one);
                mesh.AddVert(center + along - across, tint, Vector2.right);
                mesh.AddTriangle(start, start + 1, start + 2);
                mesh.AddTriangle(start, start + 2, start + 3);
            }
        }
    }
}
