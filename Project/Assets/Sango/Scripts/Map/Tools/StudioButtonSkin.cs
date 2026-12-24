using UnityEngine;
using UnityEngine.UI;

namespace Sango.Tools
{
    // Preserve each editor's Image references, state colours and button callbacks.
    [DisallowMultipleComponent]
    internal sealed class StudioButtonSkin : BaseMeshEffect
    {
        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive()) return;
            var r = graphic.rectTransform.rect;
            mesh.Clear();
            if (r.width < 1 || r.height < 1) return;
            StudioGraphic.DrawSurface(mesh,r,graphic.color,6,true,true,false);
        }

        internal static void Apply(Button button)
        {
            StudioUI.NavigationOff(button);
            if (button.image && !button.image.sprite)
                button.image.gameObject.AddComponent<StudioButtonSkin>();
        }

        internal static void Brand(Text title, StudioIcon symbol)
        {
            var r = title.rectTransform;
            r.offsetMin += new Vector2(34,0);
            title.font = Resources.Load<Font>("kaiti") ?? title.font;
            title.alignment = TextAnchor.MiddleLeft;
            title.resizeTextForBestFit = true;
            title.resizeTextMinSize = 14;
            title.resizeTextMaxSize = title.fontSize;
            var icon = StudioUI.Icon(r,symbol,StudioUI.Gold).rectTransform;
            icon.anchorMin = icon.anchorMax = icon.pivot = new Vector2(0,.5f);
            icon.anchoredPosition = new Vector2(-33,0);
            icon.sizeDelta = new Vector2(25,25);
        }
    }
}
