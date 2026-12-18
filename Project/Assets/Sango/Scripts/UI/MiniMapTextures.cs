using System.IO;
using Sango.Render;
using UnityEngine;

namespace Sango.UI
{
    /// <summary>散图由雷达持有，资源包纹理由 ObjectLoader 持有。</summary>
    sealed class MiniMapTextures
    {
        Texture2D owned;
        string current;

        public void Release()
        {
            if (owned != null) UnityEngine.Object.Destroy(owned);
            owned = null;
            current = null;
        }

        public Texture Load(MapRender render)
        {
            string name = render.FileName;
            string key = name + "|" + render.WorkContent;
            if (current == key && owned != null) return owned;
            Release();
            current = key;
            if (!string.IsNullOrEmpty(name))
            {
                string path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(name) ?? "",
                    System.IO.Path.GetFileNameWithoutExtension(name) + "_minimap");
                if (TryFile(path)) return owned;
            }
            if (TryFile("Assets/Map/" + render.WorkContent + "/map_minimap")) return owned;
            if (render.WorkContent != "Default" && TryFile("Assets/Map/Default/map_minimap")) return owned;
            return BuildRelief(render.mapData);
        }

        // 没有自定义图片时直接用高度场，避免 map_bounds 中的纸张边框被一起放大。
        Texture BuildRelief(MapData map)
        {
            if (map?.vertexDatas == null || map.vertex_width < 2 || map.vertex_height < 2)
                return Texture2D.whiteTexture;
            int w = Mathf.Min(map.vertex_width, 512), h = Mathf.Min(map.vertex_height, 512);
            Color32[] pixels = new Color32[w*h];
            Color low = new Color32(174, 167, 127, 255);
            Color high = new Color32(86, 101, 81, 255);
            Color water = new Color32(62, 103, 113, 255);
            for (int x = 0; x < w; x++)
            {
                int u = x * map.vertex_width / w;
                for (int y = 0; y < h; y++)
                {
                    int v = y * map.vertex_height / h;
                    var vertex = map.vertexDatas[u][v];
                    float slope = map.vertexDatas[Mathf.Max(0,u-1)][Mathf.Max(0,v-1)].height
                        - map.vertexDatas[u+1][v+1].height;
                    Color c = Color.Lerp(low, high, vertex.height / 140f);
                    c *= Mathf.Clamp(1 + slope * .022f, .58f, 1.28f);
                    c.a = 1;
                    if (vertex.water > 0 && vertex.water >= vertex.height) c = water;
                    pixels[(h-1-y)*w+x] = c;
                }
            }
            owned = new Texture2D(w,h,TextureFormat.RGBA32,true);
            owned.wrapMode = TextureWrapMode.Clamp;
            owned.SetPixels32(pixels);
            owned.Apply(true,true);
            return owned;
        }

        bool TryFile(string prefix)
        {
            foreach (string ext in new [] { ".png", ".jpg", ".jpeg" })
            {
                string file = Sango.Path.FindFileExact(prefix + ext);
                if (!File.Exists(file)) continue;
                try
                {
                    if (new FileInfo(file).Length > 16 * 1024 * 1024) continue;
                    byte[] bytes = File.ReadAllBytes(file);
                    if (!ValidSize(bytes)) continue;
                    owned = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                    if (owned.LoadImage(bytes, true))
                    {
                        owned.wrapMode = TextureWrapMode.Clamp;
                        owned.filterMode = FilterMode.Bilinear;
                        return true;
                    }
                }
                catch (System.Exception e) { Debug.LogWarning("小地图底图加载失败 " + file + " " + e.Message); }
                if (owned != null) UnityEngine.Object.Destroy(owned);
                owned = null;
            }
            return false;
        }

        // 解码前读取 PNG IHDR / JPEG SOF，避免尺寸过大的图片占满移动端显存。
        static bool ValidSize(byte[] b)
        {
            int Word(int i) => (b[i] << 8) | b[i+1];
            bool Safe(int w, int h) => w > 0 && h > 0 && w <= 4096 && h <= 4096 && w*h <= 4194304;
            if (b.Length < 24) return false;
            if (Word(0) == 0x8950 && Word(2) == 0x4e47)
                return Word(16) == 0 && Word(20) == 0 && Safe(Word(18),Word(22));
            if (Word(0) != 0xffd8) return false;
            for (int i = 2; i + 8 < b.Length && b[i] == 255;)
            {
                int marker = b[i+1];
                if (marker == 255) { i++; continue; }
                if (marker >= 0xc0 && marker <= 0xc3) return Safe(Word(i+7),Word(i+5));
                if (marker == 0xda) return false;
                i += 2 + Word(i+2);
            }
            return false;
        }
    }
}
