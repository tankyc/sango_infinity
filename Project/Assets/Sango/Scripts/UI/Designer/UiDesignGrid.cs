using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    // 一次生成网点，不生成独立 Image。缩放画板时保留已有网格。
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class UiDesignGrid : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var rect = rectTransform.rect;
            for (int x = 0; x <= rect.width; x += 32)
                for (int y = 0; y <= rect.height; y += 32)
                {
                    var v = new Vector3(rect.xMin + x, rect.yMax - y);
                    int id = vh.currentVertCount;
                    vh.AddVert(v, color, Vector2.zero);
                    vh.AddVert(v + Vector3.right * 2, color, Vector2.zero);
                    vh.AddVert(v + new Vector3(2, -2), color, Vector2.zero);
                    vh.AddVert(v + Vector3.down * 2, color, Vector2.zero);
                    vh.AddTriangle(id, id + 1, id + 2);
                    vh.AddTriangle(id, id + 2, id + 3);
                }
        }
    }
}
