using System.IO;
using Sango.Core.San11;
using Sango.Render;
using UnityEditor;

namespace Sango.EditorTools
{
    public static class San11SkyExporter
    {
        [MenuItem("Sango/地图/导出原版天空分区")]
        public static void Export()
        {
            if (string.IsNullOrEmpty(Sango.Path.ContentRootPath)) Sango.Path.Init();
            var root = Sango.Path.ContentRootPath;
            var path = EditorUtility.SaveFilePanel("导出到地图同目录，与地图同名", root + "/Map", "DefaultMap", "sky");
            if (string.IsNullOrEmpty(path)) return;
            using var archive = new San11Archive(root + "/Assets/san11pkres.bin");
            File.WriteAllBytes(path, Extract(archive));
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
