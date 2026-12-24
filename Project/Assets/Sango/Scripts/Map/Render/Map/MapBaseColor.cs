using System.IO;
using UnityEngine;
namespace Sango.Render
{
    public class MapBaseColor : MapProperty
    {
        public Texture[] texture = new Texture[4];
        Texture2D[] generated;

        public MapBaseColor(MapRender map) : base(map)
        {
            for (int i = 0; i < texture.Length; i++) texture[i] = Texture2D.whiteTexture;
        }

        // AssetStore owns source files, TerrainBrush owns the editable canvases.
        // Only images generated from scratch belong to the document.
        internal void SetGenerated(Texture2D[] images)
        {
            ReleaseGenerated();
            generated = images;
            System.Array.Copy(images, texture, images.Length);
            System.Array.Clear(edited, 0, edited.Length);
            System.Array.Clear(lastBackup, 0, lastBackup.Length);
            UpdateRender();
        }

        void ReleaseGenerated()
        {
            if (generated == null) return;
            for (int i = 0; i < generated.Length; i++)
            {
                var image = generated[i];
                if (!image || System.Array.IndexOf(generated, image) != i) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(image);
                else UnityEngine.Object.DestroyImmediate(image);
            }
            generated = null;
        }

        public override void Clear()
        {
            base.Clear();
            ReleaseGenerated();
            System.Array.Clear(edited, 0, edited.Length);
            System.Array.Clear(lastBackup, 0, lastBackup.Length);
            System.Array.Clear(savedPath, 0, savedPath.Length);
            for (int i = 0; i < texture.Length; i++) texture[i] = Texture2D.whiteTexture;
            Shader.SetGlobalTexture("_BaseTex", Texture2D.whiteTexture);
        }
        // 底图是外置文件。仅在实际修改后编码，自动保存时不会为未动的季节分配临时整图。
        readonly bool[] edited = new bool[4];
        readonly string[] lastBackup = new string[4];
        readonly string[] savedPath = new string[4];

        internal void MarkEdited(int season)
        {
            edited[season] = true;
            lastBackup[season] = savedPath[season] = null;
        }

        internal string BackupPath { get; set; }

        internal override void OnSave(BinaryWriter writer) => SaveTextures(null);

        internal void SaveTextures(System.Action<int, string, RenderTexture> stage)
        {
            for (int i = 0; i < texture.Length; i++)
            {
                if (!edited[i] || !(texture[i] is RenderTexture canvas) || !canvas) continue;
                if (!string.IsNullOrEmpty(BackupPath))
                {
                    string target = System.IO.Path.ChangeExtension(BackupPath, $"BaseMap{i}.png");
                    string source = lastBackup[i];
                    if (System.IO.File.Exists(source)) System.IO.File.Copy(source, target);
                    else Export(canvas, target);
                    lastBackup[i] = target;
                    continue;
                }
                // Never write an edited texture back into the installed game or an active mod.
                string dir = System.IO.Path.Combine(Tools.MapEditorStorage.Folder("Assets"), "Map", map.WorkContent);
                string file = $"{dir}/BaseTex/BaseMap{i}.png";
                if (file == savedPath[i] && System.IO.File.Exists(file)) continue;
                Sango.Directory.Create(file, false);
                if (stage != null) stage(i, file, canvas);
                else
                {
                    Export(canvas, file);
                    SeasonSaved(i, file);
                }
            }
        }

        internal void SeasonSaved(int season, string file)
        {
            Loader.AssetStore.Instance.RemoveAsset(file.Replace('\\', '/'));
            savedPath[season] = file;
        }

        internal static void Export(RenderTexture canvas, string file, bool bitmap = false)
        {
            var previous = RenderTexture.active;
            var pixels = new Texture2D(canvas.width, canvas.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = canvas;
                pixels.ReadPixels(new Rect(0, 0, canvas.width, canvas.height), 0, 0, false);
                // EncodeToPNG 读取 CPU 缓冲，不需要 Apply 再上传一次。
                byte[] bytes = pixels.EncodeToPNG();
                Core.Scenario.WriteFileSafely(file, temp => System.IO.File.WriteAllBytes(temp, bytes));
                if (bitmap)
                {
                    var rgb = pixels.GetRawTextureData<byte>();
                    int width = canvas.width;
                    Tools.TerrainBrush.WriteBitmap(System.IO.Path.ChangeExtension(file, ".bmp"), width, canvas.height, (x, y) =>
                    {
                        int offset = (y * width + x) * 3;
                        return new Color32(rgb[offset], rgb[offset + 1], rgb[offset + 2], 255);
                    });
                }
            }
            finally
            {
                RenderTexture.active = previous;
                if (Application.isPlaying) UnityEngine.Object.Destroy(pixels);
                else UnityEngine.Object.DestroyImmediate(pixels);
            }
        }

        /// <summary>
        /// 是否加载 BaseMap{i}_full.png（实际尺寸）。
        ///
        /// 默认 false：加载 BaseMap{i}.png，即「压缩尺寸」——最长边不超过 2048、两边对齐到 4。
        /// 底图只是地表的整体色调，缩到 2048 视觉上几乎无差别，而纹理走
        /// TextureLoader（LoadImage 原生尺寸 + Compress(true) 块压缩）：
        ///   压缩尺寸 2048x1136  -> 约 1.2MB/季，4 季约 4.7MB
        ///   实际尺寸 7200x4000  -> 约 14.4MB/季，4 季约 58MB，且压缩过程会有 ~115MB/张 的瞬时占用
        /// 需要高清底图（截图/宣传图）时再打开。
        /// </summary>
        public static bool useFullResBaseMap = false;

        /// <summary>按当前设置取某一季的底图；_full 缺失时自动回退到压缩尺寸。</summary>
        Texture LoadSeasonTexture(int i)
        {
            if (useFullResBaseMap)
            {
                Texture full = map.CreateTexture($"BaseTex/BaseMap{i}_full");
                if (full != null && full != Texture2D.whiteTexture)
                    return full;
            }
            return map.CreateTexture($"BaseTex/BaseMap{i}");
        }

        /// <summary>切换底图清晰度并立即重载（销毁旧的运行时纹理）。</summary>
        public void SetUseFullResBaseMap(bool full)
        {
            useFullResBaseMap = full;
            for (int i = 0; i < texture.Length; i++)
            {
                Texture old = texture[i];
                texture[i] = LoadSeasonTexture(i);
                if (old != null && old != Texture2D.whiteTexture)
                    UnityEngine.Object.Destroy(old);
            }
            UpdateRender();
        }

        internal override void OnLoad(int versionCode, BinaryReader reader)
        {
            if (versionCode > 5)
            {
                // While editing, load a season's image the first time it becomes visible.
                curSeason = map.curSeason;
                for (int i = 0; i < texture.Length; i++)
                    texture[i] = Tools.MapEditor.IsEditOn && i != curSeason ? null : LoadSeasonTexture(i);
                UpdateRender();
                return;
            }

            if (versionCode == 5)
            {
                for (int i = 0; i < texture.Length; i++)
                {
                    int length = reader.ReadInt32();
                    if (length > 0)
                    {
                        int width = reader.ReadInt32();
                        int height = reader.ReadInt32();
                        byte[] bytes = reader.ReadBytes(length);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR
                        TextureFormat baseColorTextureFormat = TextureFormat.RGB24;
#else
                        TextureFormat baseColorTextureFormat = TextureFormat.ASTC_5x5;
#endif
                        Texture2D texture2D = new Texture2D(4, 4, baseColorTextureFormat, false);
                        if (texture2D.LoadImage(bytes, true))
                        {
                            texture2D.name = "00BaseMap" + i;
                            //texture2D.Apply(true, true);
                            texture[i] = texture2D;
                            if (i == curSeason)
                            {
                                UpdateRender();
                            }
                        }
                    }
                }
                return;
            }

            reader.ReadString();
            reader.ReadString();
            reader.ReadString();
            reader.ReadString();

            if (string.IsNullOrEmpty(map.FileName))
            {
                return;
            }

            string mapBinDir = System.IO.Path.GetDirectoryName(map.FileName);
            for (int i = 0; i < 4; i++)
            {
#if UNITY_EDITOR
                string destFile = $"{mapBinDir}/BaseMap{i}.png";
#else
                string destFile = $"{mapBinDir}/BaseMap{i}.png";
#endif

                Texture tex = map.CreateTexture(destFile);
                if (tex != Texture2D.whiteTexture)
                {
                    texture[i] = tex;
                    if (i == curSeason)
                    {
                        UpdateRender();
                    }
                }
                else
                {
                    string p = $"BaseTex/BaseMap{i}";
                    tex = map.CreateTexture(p);
                    texture[i] = tex;
                    if (i == curSeason)
                    {
                        UpdateRender();
                    }
                }
            }
        }



        internal Texture GetSeasonTexture(int season)
        {
            if (!texture[season]) texture[season] = LoadSeasonTexture(season);
            return texture[season];
        }

        public override void UpdateRender()
        {
            Shader.SetGlobalTexture("_BaseTex", GetSeasonTexture(curSeason));
        }

    }
}
