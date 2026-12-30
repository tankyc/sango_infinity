using System;
using System.IO;
using UnityEngine;
using IO = System.IO;

namespace Sango.EditorTools
{
    // Only offline importers read the full LINK archive.
    internal static class San11Source
    {
        internal static string Archive
        {
            get
            {
                string file = Environment.GetEnvironmentVariable("SAN11_SOURCE_ARCHIVE");
                if (string.IsNullOrWhiteSpace(file))
                {
                    string local = IO.Path.Combine(Application.dataPath, "../../Build/Content/Assets/san11pkres.bin");
                    file = File.Exists(local) ? local : @"J:\311\San11pk tc\Media\san11pkres.bin";
                }
                if (!File.Exists(file))
                    throw new FileNotFoundException("未找到开发用原包，请设置 SAN11_SOURCE_ARCHIVE。", file);
                return IO.Path.GetFullPath(file);
            }
        }

        internal static string ExportRoot =>
            IO.Path.GetFullPath(IO.Path.Combine(Application.dataPath, "../../Temp/San11Export"));
    }
}
