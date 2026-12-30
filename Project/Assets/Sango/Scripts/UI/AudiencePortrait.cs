using Sango.Core;
using Sango.Loader;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    // 430B70 / 4802D0: the origin in FACE is relative to the upper left.
    // Only apply that framing to a known image. Head IDs can be overridden
    // independently by mods and the portrait editor.
    internal static class AudiencePortrait
    {
        sealed class Crop
        {
            internal string Fingerprint;
            internal Rect UV;
        }

        static readonly Dictionary<int, Crop> crops = Load();
        static readonly ConditionalWeakTable<Texture, Crop> verified = new();

        static Dictionary<int, Crop> Load()
        {
            var result = new Dictionary<int, Crop>();
            var asset = Resources.Load<TextAsset>("San11AudienceFaces");
            if (!asset) return result;
            // Tools/San11Pack/AudienceFaces.py: PNG id, FACE id, x, y, PNG SHA-256.
            using var reader = new StringReader(asset.text);
            while (reader.ReadLine() is string row)
            {
                var fields = row.Split(',');
                if (fields.Length != 5 || !int.TryParse(fields[0], out int id) ||
                    !int.TryParse(fields[2], out int x) || !int.TryParse(fields[3], out int y) ||
                    (uint)x > 80 || (uint)y > 60) continue;
                result[id] = new Crop {
                    Fingerprint = fields[4],
                    UV = new Rect(x / 240f, (60 - y) / 240f, 160 / 240f, 180 / 240f)
                };
            }
            return result;
        }

        internal static bool TryRead(int id, Stream png, out Rect uv)
        {
            uv = default;
            if (!crops.TryGetValue(id, out var crop)) return false;
            using var sha = SHA256.Create();
            if (BitConverter.ToString(sha.ComputeHash(png)).Replace("-", "") != crop.Fingerprint) return false;
            uv = crop.UV;
            return true;
        }

        static bool Matches(Texture image, int id, Crop crop)
        {
            if (verified.TryGetValue(image, out var previous)) return previous == crop;
            var path = $"{GameRenderHelper.HeadIconPath}/{id}_1";
            string file = Sango.Path.FindFile(new[] { path + ".png", path + ".jpg", path + ".jpeg" });
            if (string.IsNullOrEmpty(file) || AssetStore.Instance.CheckAsset<Texture>(file) != image)
                return false;
            try
            {
                using var stream = System.IO.File.OpenRead(file);
                bool same = TryRead(id, stream, out _);
                verified.Add(image, same ? crop : new Crop());
                return same;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static void Apply(RawImage head, int id)
        {
            var image = head.texture;
            if (!image || image.width != 240 || image.height != 240 ||
                !crops.TryGetValue(id, out var crop) || !Matches(image, id, crop)) return;
            head.uvRect = crop.UV;
            var rect = head.rectTransform;
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 160);
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 180);
        }
    }
}
