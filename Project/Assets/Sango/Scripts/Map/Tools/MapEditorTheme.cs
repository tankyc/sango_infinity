using UnityEngine;

namespace Sango.Tools
{
    // Only needed when a legacy floating inspector is actually opened.
    internal sealed class MapEditorTheme : System.IDisposable
    {
        internal static Color Ink => StudioUI.Ink;
        internal static Color Gold => StudioUI.Gold;
        internal static Color Jade => StudioUI.Jade;
        internal static Color Muted => StudioUI.Muted;
        static Color Text => StudioUI.Paper;
        internal readonly GUISkin Skin;
        internal readonly GUIStyle Section;
        readonly Texture2D normal, hover, selected, dark, thumb;

        internal MapEditorTheme()
        {
            Skin = UnityEngine.Object.Instantiate(GUI.skin);
            var source = Resources.Load<GUISkin>("GUISkin/MapEditor");
            if (source && source.font) Skin.font = source.font;
            normal = Fill(StudioUI.Control);
            hover = Fill(StudioUI.Line);
            selected = Fill(Jade);
            dark = Fill(Ink);
            thumb = Fill(StudioUI.Muted);
            Skin.label.fontSize = 15;
            Skin.label.normal.textColor = Text;
            Skin.label.wordWrap = true;
            Skin.label.alignment = TextAnchor.MiddleLeft;
            Skin.toggle.fontSize = 15;
            Skin.toggle.fixedHeight = MapEditor.TouchMode ? 44 : 36;
            Skin.toggle.normal.textColor = Skin.toggle.onNormal.textColor = Text;
            Style(Skin.button, normal, Text);
            Skin.button.hover.background = hover;
            Skin.button.onNormal.background = selected;
            Skin.button.onNormal.textColor = Ink;
            Skin.button.active.background = selected;
            Skin.button.active.textColor = Ink;
            Style(Skin.textField, dark, Text);
            Skin.textField.alignment = TextAnchor.MiddleLeft;
            Skin.textField.padding = new RectOffset(8, 8, 4, 4);
            Skin.settings.cursorColor = Jade;
            Skin.horizontalSlider.fixedHeight = MapEditor.TouchMode ? 34 : 24;
            Skin.horizontalSliderThumb.fixedWidth = MapEditor.TouchMode ? 34 : 24;
            Skin.horizontalSliderThumb.fixedHeight = MapEditor.TouchMode ? 34 : 24;
            Skin.horizontalSliderThumb.normal.background = thumb;
            Skin.verticalScrollbar.fixedWidth = 20;
            Skin.verticalScrollbarThumb.fixedWidth = 20;
            Skin.verticalScrollbarThumb.normal.background = thumb;
            Section = Label(16, Gold, true);
        }

        static void Style(GUIStyle style, Texture2D background, Color text)
        {
            style.fontSize = 15;
            style.fixedHeight = MapEditor.TouchMode ? 44 : 36;
            style.border = new RectOffset();
            style.padding = new RectOffset(4, 4, 2, 2);
            style.margin = new RectOffset(3, 3, 3, 3);
            style.normal.background = background;
            style.hover.background = background;
            style.focused.background = background;
            style.normal.textColor = style.hover.textColor = style.focused.textColor = text;
        }

        GUIStyle Label(int size, Color color, bool bold)
        {
            var style = new GUIStyle(Skin.label)
            {
                fontSize = size, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                wordWrap = false, clipping = TextClipping.Clip, padding = new RectOffset()
            };
            style.normal.textColor = color;
            return style;
        }

        static Texture2D Fill(Color color)
        {
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            texture.SetPixel(0, 0, color);
            texture.Apply(false, true);
            return texture;
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(Skin);
            UnityEngine.Object.Destroy(normal);
            UnityEngine.Object.Destroy(hover);
            UnityEngine.Object.Destroy(selected);
            UnityEngine.Object.Destroy(dark);
            UnityEngine.Object.Destroy(thumb);
        }
    }
}
