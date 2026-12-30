using System;
using System.IO;
using Sango.Core.San11;
using Sango.Render;
using UnityEditor;
using UnityEngine;

namespace Sango.EditorTools
{
    public static class San11SkyExporter
    {
        [MenuItem("Sango/地图/导出原版天空分区")]
        public static void Export()
        {
            var folder = System.IO.Directory.CreateDirectory(System.IO.Path.Combine(San11Source.ExportRoot, "Map"));
            var path = EditorUtility.SaveFilePanel("导出原版天空分区", folder.FullName, "DefaultMap", "sky");
            if (string.IsNullOrEmpty(path)) return;
            using var archive = new San11Archive(San11Source.Archive);
            File.WriteAllBytes(path, Extract(archive));
        }

        [MenuItem("Sango/地图/对照开发原包检查天空分区与四季贴图")]
        public static void Verify()
        {
            using var archive = new San11Archive(San11Source.Archive);
            if (string.IsNullOrEmpty(Sango.Path.ContentRootPath)) Sango.Path.Init();
            string root = Sango.Path.ContentRootPath;
            if (!Extract(archive).AsSpan().SequenceEqual(File.ReadAllBytes(root + "/Map/DefaultMap.sky")))
                throw new InvalidDataException("DefaultMap.sky 与原版天空分区不符");

            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                string[] folders = { "Autumn", "Spring", "Summer", "Winter" };
                for (int s = 0; s < folders.Length; ++s)
                {
                    int key = San11Sky.SeasonEntries[s];
                    var wft = archive.Read(key, "WFTX0010");
                    if (wft.Int(12) != San11Sky.LayerCount)
                        throw new InvalidDataException($"LINK {key} 天空层数错误");
                    for (int i = 0; i < San11Sky.LayerCount; ++i)
                    {
                        string file = $"{root}/Assets/Map/Default/Sky/{folders[s]}/{key}山_{i}.png";
                        var src = wft.Pixels(out int width, out int height, i);
                        if (!image.LoadImage(File.ReadAllBytes(file)) || image.width != width || image.height != height)
                            throw new InvalidDataException($"无法读取天空贴图或尺寸错误 {file}");
                        var dst = image.GetPixels32();
                        for (int y = 0; y < height; y++)
                        for (int x = 0; x < width; x++)
                        {
                            var a = src[y * width + x];
                            var b = dst[(height - 1 - y) * width + x];
                            if (a.r != b.r || a.g != b.g || a.b != b.b || a.a != b.a)
                                throw new InvalidDataException($"天空像素不符 {file} ({x},{y})");
                        }
                    }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(image); }
            Debug.Log("天空分区和四季 32 张贴图与开发原包一致。");
        }

        internal static byte[] Extract(San11Archive archive)
        {
            // 5A226D..5A23E2 读取 DIST0002，+40 开始是 16 组四向纹理索引。
            var dist = archive.Read(4795, "DIST0002");
            var cells = archive.Read(4791, "SHEX0008");
            int count = San11Sky.Size * San11Sky.Size;
            if (dist.Length != San11Sky.DistanceBytes || cells.Length != 8 + count * 11)
                throw new InvalidDataException("原版天空分区长度错误");
            var result = new byte[San11Sky.FileSize];
            for (int i = 0; i < dist.Length; ++i) result[i] = dist.Byte(i);

            // 4842B0..4842CC 将记录 +9 的低四位放到地格属性的 bit 21..24。
            for (int i = 0; i < count; ++i)
                result[dist.Length + i] = (byte)(cells.Byte(8 + 11 * i + 9) & 15);
            _ = new San11Sky(result);
            return result;
        }
    }
}
