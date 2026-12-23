using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Sango.UI.Editor
{
    /// <summary>从美术图鉴提取可直接加载的 Sprite 描述。只读数据字面量，不运行网页脚本或导入图片。</summary>
    public static class UiDesignAtlasBuilder
    {
        public const string Output = "Assets/Sango/Resources/" + UiDesignAssets.Resource + ".json";

        [MenuItem("Sango/JSON UI/重新生成素材目录")]
        public static void Generate()
        {
            string json = BuildJson();
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Output));
            System.IO.File.WriteAllText(Output, json, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(Output);
            UiDesignAssets.Release();
        }

        static string ReadLiteral(string html, string declaration)
        {
            int start = html.IndexOf(declaration, StringComparison.Ordinal);
            if (start < 0) throw new InvalidDataException("图鉴缺少 " + declaration);
            start += declaration.Length;
            int end = html.IndexOf('\n', start);
            string literal = html.Substring(start, (end < 0 ? html.Length : end) - start);
            return literal.TrimEnd().TrimEnd(';');
        }

        internal static string BuildJson()
        {
            string html = System.IO.File.ReadAllText("../Data/JSON-UI/Atlas.html");
            var data = JObject.Parse(ReadLiteral(html, "const data = "));
            var categories = JArray.Parse(ReadLiteral(html, "const labels="));
            if ((string)categories.Last != "图集原图") throw new InvalidDataException("图鉴分类已变更");
            categories.RemoveAt(categories.Count - 1);
            var ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var output = new StringBuilder();
            output.Append("{\"categories\":").Append(categories.ToString(Formatting.None)).Append(",\"items\":[\n");
            foreach (var row in data["icons"])
            {
                int category = (int)row[3];
                if (category == categories.Count) continue;
                string file = (string)row[0];
                if ((uint)category >= categories.Count || (int)row[1] <= 0 || (int)row[2] <= 0 ||
                    string.IsNullOrEmpty(file) || file.Contains("..") || file.Contains(":") || file.Contains("\\") ||
                    !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                    !System.IO.File.Exists("Assets/Mods/Content/" + UiDesignAssets.Folder + file))
                    throw new InvalidDataException("图鉴记录无效 " + file);

                if (ids.Count != 0) output.Append(",\n");
                ids.Add(System.IO.Path.GetFileNameWithoutExtension(file), ids.Count);
                var item = new JObject
                {
                    ["file"] = file, ["width"] = (int)row[1], ["height"] = (int)row[2],
                    ["category"] = category, ["tags"] = (string)row[4]
                };
                if (row[5].Type != JTokenType.Null) item["border"] = true;
                output.Append(item.ToString(Formatting.None));
            }
            output.Append("\n],\"families\":[\n");
            var grouped = new HashSet<int>();
            foreach (JArray row in data["families"])
            {
                if (row.Count != 4 && row.Count != 5) throw new InvalidDataException("套图需要三或四个状态");
                if (grouped.Count != 0) output.Append(",\n");
                var members = new JArray();
                for (int i = 1; i < row.Count; i++)
                {
                    if (!ids.TryGetValue((string)row[i], out var index) || !grouped.Add(index))
                        throw new InvalidDataException("套图成员缺失或重复 " + row[i]);
                    members.Add(index);
                }
                var family = new JObject { ["name"] = (string)row[0], ["members"] = members };
                output.Append(family.ToString(Formatting.None));
            }
            return output.Append("\n]}\n").ToString();
        }
    }
}
