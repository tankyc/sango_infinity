using System.IO;
using Sango.Core.Event;
using Sango.Core.San11;
using UnityEditor;
using UnityEngine;
using IO = System.IO;

namespace Sango.EditorTools
{
    public static class San11EventPictureExporter
    {
        [MenuItem("Sango/事件/导出原版事件插画与背景（仅补缺）")]
        public static void ExportMissing()
        {
            if (string.IsNullOrEmpty(Sango.Path.ContentRootPath)) Sango.Path.Init();
            var root = Sango.Path.ContentRootPath;
            // Use only the base package. Never bake an active mod into the base data.
            using var archive = new San11Archive(IO.Path.Combine(root, "Assets/san11pkres.bin"));
            var dir = IO.Path.Combine(root, "Assets/EventPicture");
            IO.Directory.CreateDirectory(dir);
            int pictures = ExportGroup(archive, dir, false, EventArtwork.PictureCount);
            int scenes = ExportGroup(archive, dir, true, EventArtwork.SceneCount);
            int skipped = EventArtwork.PictureCount + EventArtwork.SceneCount - pictures - scenes;
            Debug.Log($"事件图片导出完成，新增插画 {pictures} 张、背景 {scenes} 张，保留已有图片 {skipped} 张。目录 {dir}");
        }

        static int ExportGroup(San11Archive archive, string dir, bool scene, int count)
        {
            int added = 0;
            for (int index = 0; index < count; index++)
            {
                string stem = IO.Path.Combine(dir, EventArtwork.FileStem(index, scene));
                if (IO.File.Exists(stem + ".png") || IO.File.Exists(stem + ".jpg") || IO.File.Exists(stem + ".jpeg"))
                    continue;
                int entry = scene ? EventArtwork.SceneEntry(index) : EventArtwork.PictureEntry(index);
                Texture2D texture = EventArtwork.Decode(archive, entry, readable: true);
                try
                {
                    byte[] png = texture.EncodeToPNG();
                    if (png == null || png.Length == 0) throw new InvalidDataException($"LINK {entry} PNG 编码失败");
                    using var output = new FileStream(stem + ".png", FileMode.CreateNew, FileAccess.Write);
                    output.Write(png, 0, png.Length);
                    added++;
                }
                finally { EventArtwork.Release(texture); }
            }
            return added;
        }
    }
}
