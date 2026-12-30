using UnityEngine;
using UnityEngine.UI;

// 保留已有窗口和资源包的脚本类型、序列化字段与公共接口。
public class TextOutline : BaseMeshEffect
{
    public Color m_OutlineColor = new Color(0.12f, 0.12f, 0.12f);
    public float m_OutlineWidth = 1;
    public bool m_gray;
    [Tooltip("单行列表专用。限制字形网格底边，避免透明描边跨到下一行的背景。")]
    [SerializeField] bool clipRowBottom = false;

    const AdditionalCanvasShaderChannels Channels =
        AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2;
    static Material sharedMaterial;
    TextOutline first;

    public static Material SharedMaterial
    {
        get
        {
            if (!sharedMaterial) sharedMaterial = Resources.Load<Material>("OutlineMat");
            return sharedMaterial;
        }
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        // 一部分旧预制件同一 Text 上有两个组件。只让首个启用的组件扩展字形。
        first = GetComponent<TextOutline>();
        if (graphic is Text label && label.material != SharedMaterial)
            label.material = SharedMaterial;
        EnsureChannels();
    }

    protected override void OnCanvasHierarchyChanged()
    {
        base.OnCanvasHierarchyChanged();
        if (isActiveAndEnabled) EnsureChannels();
    }

    void EnsureChannels()
    {
        var canvas = graphic ? graphic.canvas : null;
        if (canvas && (canvas.additionalShaderChannels & Channels) != Channels)
            canvas.additionalShaderChannels |= Channels;
    }

    public void ResetMat()
    {
        if (graphic) graphic.material = null;
    }

    public void OnRefreshShaderChannels()
    {
        EnsureChannels();
        if (graphic) graphic.SetVerticesDirty();
    }

    public void SetGray(bool gray)
    {
        if (m_gray == gray) return;
        m_gray = gray;
        if (graphic) graphic.SetVerticesDirty();
    }

    // Text 自身通过 FontUpdateTracker 跟踪字体图集更新。无需额外监听和重启组件。
    public override void ModifyMesh(VertexHelper vh)
    {
        if (!IsActive() || (first != this && first && first.isActiveAndEnabled)) return;
        int count = vh.currentVertCount;
        if (count == 0 || !(graphic is Text label)) return;
        float width = m_OutlineColor.a > 0 ? Mathf.Max(0, m_OutlineWidth) : 0;
        if (width == 0 && !m_gray) return;

        // TextGenerator 正常每字四点。前置 Shadow/Outline 展开为三角形流时保留其索引。
        int stride = vh.currentIndexCount == count ? 3 : 4;
        if (count % stride != 0) return;
        float bottom = clipRowBottom && stride == 4 && width > 0 && label.cachedTextGenerator.lineCount <= 1
            ? label.rectTransform.rect.yMin : float.NegativeInfinity;
        UIVertex a = default, b = default, c = default, d = default;
        Vector4 tint = m_OutlineColor;
        float gray = m_gray ? 1 : 0;
        for (int i = 0; i < count; i += stride)
        {
            vh.PopulateUIVertex(ref a, i);
            vh.PopulateUIVertex(ref b, i + 1);
            vh.PopulateUIVertex(ref c, i + 2);
            if (stride == 4) vh.PopulateUIVertex(ref d, i + 3);

            // 用相邻边的仿射逆变换计算 UV 增量，兼容旋转图集、斜体和第二个三角形。
            float bx = b.position.x - a.position.x, by = b.position.y - a.position.y;
            float cx = c.position.x - a.position.x, cy = c.position.y - a.position.y;
            float det = bx * cy - by * cx;
            if (Mathf.Abs(det) < 0.000001f) continue; // 空格和零面积字形
            float factor = width / det;
            float bu = b.uv0.x - a.uv0.x, bv = b.uv0.y - a.uv0.y;
            float cu = c.uv0.x - a.uv0.x, cv = c.uv0.y - a.uv0.y;
            var delta = new Vector4((bu * cy - cu * by) * factor, (bv * cy - cv * by) * factor,
                (cu * bx - bu * cx) * factor, (cv * bx - bv * cx) * factor);
            var bounds = new Vector4(Min(a.uv0.x, b.uv0.x, c.uv0.x), Min(a.uv0.y, b.uv0.y, c.uv0.y),
                Max(a.uv0.x, b.uv0.x, c.uv0.x), Max(a.uv0.y, b.uv0.y, c.uv0.y));
            float x = (Min(a.position.x, b.position.x, c.position.x) + Max(a.position.x, b.position.x, c.position.x)) * .5f;
            float y = (Min(a.position.y, b.position.y, c.position.y) + Max(a.position.y, b.position.y, c.position.y)) * .5f;
            Write(vh, i, ref a, x, y, width, gray, delta, bounds, tint, bottom);
            Write(vh, i + 1, ref b, x, y, width, gray, delta, bounds, tint, bottom);
            Write(vh, i + 2, ref c, x, y, width, gray, delta, bounds, tint, bottom);
            if (stride == 4) Write(vh, i + 3, ref d, x, y, width, gray, delta, bounds, tint, bottom);
        }
    }

    static float Min(float a, float b, float c) => Mathf.Min(a, Mathf.Min(b, c));
    static float Max(float a, float b, float c) => Mathf.Max(a, Mathf.Max(b, c));

    static void Write(VertexHelper vh, int i, ref UIVertex v, float x, float y, float width, float gray,
        Vector4 delta, Vector4 bounds, Vector4 tint, float bottom)
    {
        float sx = v.position.x > x ? 1 : -1, sy = v.position.y > y ? 1 : -1;
        v.position.x += sx * width;
        v.position.y += sy * width;
        // 只截取描边扩展区域。原始字形已超出行高时保留溢出，避免截断笔画。
        if (v.position.y <= bottom && v.position.y + width >= bottom - .001f)
        {
            // 留一点间隙，避免布局浮点误差导致接边仍算相交。
            float edge = bottom + .01f;
            // delta.zw 对应一个描边宽度的 UV 增量。同步截取 UV，行内笔画不缩放、不移动。
            sy += (edge - v.position.y) / width;
            v.position.y = edge;
        }
        v.uv0.x += sx * delta.x + sy * delta.z;
        v.uv0.y += sx * delta.y + sy * delta.w;
        v.uv0.z = width;
        v.uv0.w = gray;
        v.uv1 = bounds;
        v.uv2 = tint;
        vh.SetUIVertex(v, i);
    }
}
