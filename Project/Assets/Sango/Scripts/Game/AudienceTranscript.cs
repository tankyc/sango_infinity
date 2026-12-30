using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Sango.Core
{
    // The original log (63A170) saves rendered strings and portrait numbers.
    // Don't keep a Person, force or an action callback alive through a log entry.
    internal sealed class AudienceTranscript
    {
        internal readonly struct Page
        {
            internal readonly int Face;
            internal readonly string Name, Text;
            internal Page(int face, string name, string text) => (Face, Name, Text) = (face, name, text);
        }

        readonly Page[] entries = new Page[200];
        int first;
        internal int Count { get; private set; }

        internal Page this[int i] => (uint)i < Count ? entries[(first + i) % entries.Length]
            : throw new ArgumentOutOfRangeException(nameof(i));

        internal void Record(Page entry)
        {
            entries[(first + Count) % entries.Length] = entry;
            if (Count == entries.Length) first = (first + 1) % entries.Length;
            else Count++;
        }

        internal void Clear()
        {
            Array.Clear(entries, 0, entries.Length);
            first = Count = 0;
        }

        // 4F67A0 / 4F5EB0: 36 or 44 CP950 columns and three rows per page.
        // Unity formatting tags take no columns, and a page must render by
        // itself when revisited via history.
        static readonly Regex tag = new(@"\G<(/?)(color|size|i|b|material)(?:=[^>]+)?>", RegexOptions.IgnoreCase);
        // 49929F / 498BA0 / 498C10, tables 8A5FE0 and 8A6030.
        const string Hang = ".,])>}，、。﹐〕】》〉」』）﹞？！";
        const string Openers = "[(<{〔【《〈「『（﹝";

        internal static List<string> Split(string text, bool hasFace)
        {
            text = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            var pages = new List<string>();
            var page = new StringBuilder();
            var open = new List<Match>();
            int width = hasFace ? 36 : 44;
            int column = 0, line = 1;

            void FinishPage()
            {
                for (int j = open.Count - 1; j >= 0; --j)
                    page.Append("</").Append(open[j].Groups[2].Value).Append('>');
                pages.Add(page.ToString());
                page.Clear();
                foreach (var style in open) page.Append(style.Value);
                line = 1;
            }

            for (int i = 0; i < text.Length; ++i)
            {
                if (text[i] == '<')
                {
                    var style = tag.Match(text, i);
                    if (style.Success)
                    {
                        if (style.Groups[1].Length == 0) open.Add(style);
                        else if (open.Count > 0) open.RemoveAt(open.Count - 1);
                        page.Append(style.Value);
                        i += style.Length - 1;
                        continue;
                    }
                }
                int size = text[i] <= 127 ? 1 : 2;
                int required = size;
                if (Openers.IndexOf(text[i]) >= 0)
                {
                    int next = i + 1;
                    while (next < text.Length && text[next] == '<' && tag.Match(text, next) is { Success: true } markup)
                        next += markup.Length;
                    if (next < text.Length && text[next] != '\n' && Hang.IndexOf(text[next]) < 0)
                        required += text[next] <= 127 ? 1 : 2;
                }
                if (text[i] == '\n' || column + required > width && Hang.IndexOf(text[i]) < 0)
                {
                    if (line == 3) FinishPage();
                    else { page.Append('\n'); ++line; }
                    column = 0;
                    if (text[i] == '\n') continue;
                }
                column += size;
                page.Append(text[i]);
                if (char.IsSurrogatePair(text, i)) page.Append(text[++i]);
            }
            if (column > 0 || line > 1 || pages.Count == 0) FinishPage();
            return pages;
        }

        // 493C90 defaults to 100. 4F4E60 and 57DB80 give spectators a
        // twenty-second timeout even at the manual setting.
        internal static float Timeout(int setting, bool spectator) =>
            setting == 100 ? (spectator ? 20f : float.PositiveInfinity) : setting * .5f;
    }
}
