using System;
using System.Collections.Generic;
using System.IO;

namespace Sango.Tools
{
    // Logs are only hints. Never interpret paths, region IDs or commands from a log.
    internal sealed class MapCorrectionLog
    {
        internal readonly Dictionary<(int x, int y), int> Hits = new();
        internal readonly List<(string from, string to)> Routes = new();
        internal int CellMessages, RouteMessages;

        internal static MapCorrectionLog Read(string path)
        {
            using var input = System.IO.File.OpenRead(path);
            if (input.Length > 16 * 1024 * 1024) throw new InvalidDataException("日志超过 16 MiB，请截取相关部分");
            using var reader = new StreamReader(input);
            return Parse(reader);
        }

        internal static MapCorrectionLog Parse(TextReader reader)
        {
            var result = new MapCorrectionLog();
            const string area = "地块没有所属城池:";
            const string route = " 找不到 ", end = " 的路径，已强制结束移动";
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length > 1024 || line.Length == 0) continue;
                int i = line.IndexOf(area, StringComparison.Ordinal);
                if (i >= 0)
                {
                    i += area.Length;
                    int comma = line.IndexOf(',', i);
                    int bang = line.IndexOf("!!!", i, StringComparison.Ordinal);
                    if (comma < i || bang <= comma ||
                        !int.TryParse(line.Substring(i, comma - i), out int x) ||
                        !int.TryParse(line.Substring(comma + 1, bang - comma - 1), out int y)) continue;
                    result.Hits.TryGetValue((x, y), out int hits);
                    result.Hits[(x, y)] = hits + 1;
                    if (result.Hits.Count > 16384) throw new InvalidDataException("日志中的不同坐标超过 16384 个");
                    result.CellMessages++;
                    continue;
                }
                int start = line.IndexOf(route, StringComparison.Ordinal);
                if (start < 0) continue;
                start += route.Length;
                int arrow = line.IndexOf(" -> ", start, StringComparison.Ordinal);
                int stop = line.IndexOf(end, start, StringComparison.Ordinal);
                if (arrow <= start || stop <= arrow + 4) continue;
                var pair = (line.Substring(start, arrow - start).Trim(), line.Substring(arrow + 4, stop - arrow - 4).Trim());
                if (pair.Item1.Length == 0 || pair.Item2.Length == 0) continue;
                result.RouteMessages++;
                if (!result.Routes.Contains(pair)) result.Routes.Add(pair);
                if (result.Routes.Count > 256) throw new InvalidDataException("日志中的不同路线超过 256 条");
            }
            if (result.CellMessages + result.RouteMessages == 0)
                throw new InvalidDataException("未识别到地块缺城或城池寻路报错");
            return result;
        }
    }
}
