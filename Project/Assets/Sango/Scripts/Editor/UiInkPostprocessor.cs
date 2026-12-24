using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Sango.UI.Editor
{
    /// <summary>仅在导入时把默认界面的碧绿底纹换成浓墨，保留原图和精灵切片。</summary>
    sealed class UiInkPostprocessor : AssetPostprocessor
    {
        const string Atlas = "Assets/Mods/Content/Assets/UI/AtlasTexture/";

        static readonly HashSet<string> Surfaces = BuildSurfaces();

        // 按用途选取切片。确认键、进度条、势力色和状态图标也有绿色，不能整张图集处理。
        static HashSet<string> BuildSurfaces()
        {
            var paths = new HashSet<string>(StringComparer.Ordinal);
            void Slices(string sheet, params int[] ids)
            {
                foreach (int id in ids)
                    paths.Add($"{Atlas}{sheet}/{sheet}_{id}.png");
            }

            // 主菜单普通、按下、高亮按钮，剧本页签底色与上下卷纹
            Slices("4854-3", 0, 2, 100, 8);
            Slices("4854-1", 0, 4, 11, 21);

            // 剧本、设置、存档的回纹边框、列表和底板
            Slices("4854-4", 0, 1, 2, 3, 4, 5, 6, 7, 12, 13, 14, 15);
            Slices("4854-2", 29);
            Slices("4854-5", 6, 18, 19, 23);

            // 通用窗框、云纹标题、指令菜单与面板。保留页签选中和指令悬停的亮青色。
            Slices("4846-2", 10, 11, 13, 14, 18, 19, 20, 21, 23, 28, 29);
            Slices("4846-3", 2, 3, 4, 5, 6, 11, 12, 19, 20, 21, 22);
            Slices("4846-4", 0, 1, 7, 8, 9, 10, 13, 30, 45, 46, 74);
            Slices("4846-5", 17);

            // 消息页签和列表行
            Slices("4846-6", 2, 3, 4, 5, 6, 7, 78, 79, 80, 81, 82, 83, 84, 85, 86);
            Slices("4846-7", 91, 92, 93, 94, 95, 96, 97, 98, 99, 100, 101, 102, 113, 114, 115);

            // 单独平铺的边线和底纹
            foreach (int id in new[] { 11, 12, 13, 14, 15, 16, 17, 27, 28 })
                paths.Add($"{Atlas}4854-{id}.png");
            foreach (int id in new[] { 11, 12, 15, 16, 17, 18, 24, 25, 27, 28, 29 })
                paths.Add($"{Atlas}4846-{id}.png");
            return paths;
        }

        public override uint GetVersion() => 2;

        void OnPostprocessTexture(Texture2D texture)
        {
            if (!Surfaces.Contains(assetPath)) return;

            var pixels = texture.GetPixels32();
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = ToInk(pixels[i]);
            texture.SetPixels32(pixels);
            texture.Apply();
        }

        static Color32 ToInk(Color32 color)
        {
            if (color.a == 0 || color.g <= color.r) return color;
            Color.RGBToHSV(color, out float hue, out _, out _);
            if (hue < 100f / 360f || hue > 202f / 360f) return color;

            // 压暗底色，逐步恢复浮雕高光的亮度。近灰的银边和抗锯齿像素平滑过渡。
            float luma = color.r * .25f + color.g * .625f + color.b * .125f;
            float tone = luma * Mathf.Lerp(.46f, 1f, Mathf.InverseLerp(55f, 175f, luma));
            byte ink = (byte)Mathf.RoundToInt(tone);
            var target = new Color32(ink, ink, (byte)Mathf.Min(255, ink + 2), color.a);
            return Color32.Lerp(color, target, (color.g - color.r) / 12f);
        }
    }
}
