using UnityEngine;
using Box = UnityEngine.Rect;

namespace Sango.Tools
{
    // Own all runtime UI textures. No writes to the shared skin or imported assets.
    internal sealed class MapEditorTheme : System.IDisposable
    {
        internal static readonly Color Ink = new Color32(17, 30, 35, 255);
        internal static readonly Color Panel = new Color32(24, 42, 47, 255);
        internal static readonly Color Jade = new Color32(114, 222, 195, 255);
        internal static readonly Color Gold = new Color32(242, 200, 127, 255);
        internal static readonly Color Text = new Color32(236, 241, 232, 255);
        internal static readonly Color Muted = new Color32(165, 192, 190, 255);
        internal readonly GUISkin Skin;
        internal readonly GUIStyle Title, Section, Hint, Caption, Button, Chosen, Hero, Mark;
        readonly Texture2D normal, hover, selected, dark, thumb;
        Texture2D contours;

        internal MapEditorTheme()
        {
            Skin = UnityEngine.Object.Instantiate(GUI.skin);
            var source = Resources.Load<GUISkin>("GUISkin/MapEditor");
            if (source && source.font) Skin.font = source.font;
            normal = Fill(new Color32(44, 68, 72, 255));
            hover = Fill(new Color32(58, 97, 97, 255));
            selected = Fill(Jade);
            dark = Fill(Ink);
            thumb = Fill(new Color32(104, 150, 146, 255));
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
            Button = new GUIStyle(Skin.button) { fixedHeight = 0 };
            Chosen = new GUIStyle(Button) { fontStyle = FontStyle.Bold };
            Chosen.normal.background = Chosen.hover.background = selected;
            Chosen.normal.textColor = Chosen.hover.textColor = Ink;
            Title = Label(19, Text, true);
            Section = Label(16, Gold, true);
            Hint = Label(14, Muted, false);
            Caption = Label(15, Text, false);
            Hero = Label(30, Text, true);
            Mark = Label(13, Jade, true);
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

        // A small procedural contour plate for the empty workspace only.
        internal void DrawContours(Box area)
        {
            if (!contours)
            {
                const int width = 512, height = 256;
                contours = new Texture2D(width, height, TextureFormat.RGBA32, false);
                var pixels = contours.GetPixelData<Color32>(0);
                for (int y = 0; y < height; ++y)
                    for (int x = 0; x < width; ++x)
                    {
                        float z = Mathf.PerlinNoise(x * .009f, y * .009f) * 15 +
                                  Mathf.PerlinNoise(x * .024f, y * .024f) * 2;
                        float band = Mathf.Abs(Mathf.Repeat(z, 1) - .5f);
                        pixels[y * width + x] = Color.Lerp(Ink, new Color32(43, 79, 79, 255),
                            Mathf.Clamp01((.12f - band) * 7) + z * .012f);
                    }
                contours.Apply(false, true);
            }
            GUI.DrawTexture(area, contours, ScaleMode.ScaleAndCrop);
        }

        internal void ReleaseContours()
        {
            if (contours) UnityEngine.Object.Destroy(contours);
            contours = null;
        }

        public void Dispose()
        {
            ReleaseContours();
            UnityEngine.Object.Destroy(Skin);
            UnityEngine.Object.Destroy(normal);
            UnityEngine.Object.Destroy(hover);
            UnityEngine.Object.Destroy(selected);
            UnityEngine.Object.Destroy(dark);
            UnityEngine.Object.Destroy(thumb);
        }
    }
}
