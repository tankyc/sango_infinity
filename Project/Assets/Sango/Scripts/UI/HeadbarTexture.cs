using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    // 只在名字板实例上挂载。uv0/1/2 留给文字描边和委任灰度。
    [DisallowMultipleComponent]
    public sealed class HeadbarTexture : BaseMeshEffect
    {
        internal int source;
        internal RawImage mask;
        internal HeadbarBatch fontOwner;

        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive()) return;
            if (fontOwner) fontOwner.UpdateFont(graphic.mainTexture);
            var tag = new Vector4(source, 0, 0, 0);
            Matrix4x4 toMask = default;
            Rect rect = default;
            if (mask)
            {
                // 蒙版就是直接父节点，不经地图世界坐标往返，避免远离原点时丢失精度。
                toMask = Matrix4x4.TRS(transform.localPosition, transform.localRotation, transform.localScale);
                rect = mask.rectTransform.rect;
                tag.w = source == (int)HeadbarBatch.Source.Product ? 2 : 1;
            }
            UIVertex v = default;
            for (int i = 0; i < mesh.currentVertCount; i++)
            {
                mesh.PopulateUIVertex(ref v, i);
                if (mask)
                {
                    var point = toMask.MultiplyPoint3x4(v.position);
                    tag.y = (point.x - rect.xMin) / rect.width;
                    tag.z = (point.y - rect.yMin) / rect.height;
                }
                v.uv3 = tag;
                mesh.SetUIVertex(v, i);
            }
        }
    }
}
