using System;
using System.IO;
using Sango.Render;
using Sango.Tools.UndoRedo;
using UnityEngine;
using UnityEngine.Networking;

namespace Sango.Tools
{
    public partial class TerrainBrush
    {
        static readonly string[] BlendModes = { "正常", "正片叠底" };
        static readonly string[] ColorModes = { "RGB", "HSV" };
        int colorMode, sampleMode;
        float hue;
        static readonly Color[] Swatches = {
            new Color32(61, 83, 54, 255), new Color32(150, 166, 90, 255), new Color32(211, 177, 112, 255),
            new Color32(113, 76, 52, 255), new Color32(96, 170, 182, 255), Color.white
        };
        bool showReference, showOffset, showColors, showLayerTools;

        public override void OnGUI()
        {
            MapEditor.DrawSection("地形画笔");
            int mode = GUILayout.SelectionGrid((int)brushType, Names, 4, GUILayout.Height(82));
            if (mode != (int)brushType)
            {
                brushType = (BrushType)mode;
                OnBrushTypeChange();
            }
            float next = Slider("大小", size, IsPaint ? 15 : 5, IsPaint ? 150 : 100);
            if (next != size)
            {
                size = next;
                OnBrushSizeChange();
            }
            if (IsPaint) DrawPaintPanel();
            else if (brushType == BrushType.Texture) DrawLayers();
            else DrawHeightPanel();

            showReference = GUILayout.Toggle(showReference, showReference ? "收起参考图" : "参考图与地格显示", GUI.skin.button);
            if (!showReference) return;
            if (GUILayout.Button(overlayTexture ? "更换参考图" : "选择参考图"))
                PickImage(image =>
                {
                    if (overlayTexture) UnityEngine.Object.Destroy(overlayTexture);
                    overlayTexture = image;
                    Shader.SetGlobalTexture("_TerrainOverlayTex", image);
                    overlayOpacity = .5f;
                    Shader.SetGlobalFloat("_TerrainOverlayShowFlag", overlayOpacity);
                });
            if (overlayTexture)
            {
                float alpha = Slider("透明度", overlayOpacity * 100, 0, 100) / 100;
                if (alpha != overlayOpacity) Shader.SetGlobalFloat("_TerrainOverlayShowFlag", overlayOpacity = alpha);
            }
            float grid = Slider("地格", gridInfoAlpha * 100, 0, 100) / 100;
            if (grid != gridInfoAlpha) Shader.SetGlobalFloat("_terrainTypeAlpha", gridInfoAlpha = grid);
            if (GUILayout.Button(showTerrainTypes ? "隐藏地格类型" : "显示地格类型"))
            {
                showTerrainTypes = !showTerrainTypes;
                RefreshTypeOverlay();
            }
        }

        static float Slider(string label, float value, int min, int max)
        {
            float original = Mathf.Clamp(value, min, max);
            int displayed = Mathf.RoundToInt(original);
            value = displayed;
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(50), GUILayout.Height(36));
            if (GUILayout.Button("−", GUILayout.Width(36))) value--;
            value = Mathf.Round(GUILayout.HorizontalSlider(value, min, max));
            if (GUILayout.Button("+", GUILayout.Width(36))) value++;
            value = Mathf.Clamp(EditorUtility.IntField((int)value, GUILayout.Width(52), GUILayout.Height(36)), min, max);
            GUILayout.EndHorizontal();
            // 不操作控件时保留真实值。否则调色面板会反复量化采样色，快捷键的微调也会被抹掉。
            return value == displayed ? original : value;
        }

        void DrawHeightPanel()
        {
            bool water = brushType == BrushType.Water;
            if (brushType != BrushType.SmoothHeight)
            {
                bool target = water || brushType == BrushType.PullHeight;
                opacity = Slider(water ? "水位" : target ? "高度" : "强度", opacity, target ? 0 : 1, 255);
            }
            showHeightText = GUILayout.Toggle(showHeightText, water ? "显示顶点水位" : "显示顶点高度", GUI.skin.button);
            if (!showHeightText) HideHeightText(0);
            if (!water)
            {
                showOffset = GUILayout.Toggle(showOffset, showOffset ? "收起全图调整" : "全图高度调整", GUI.skin.button);
                if (showOffset)
                {
                    heightAdd = (int)Slider("偏移", heightAdd, -255, 255);
                    if (GUILayout.Button("应用到全部顶点") && heightAdd != 0)
                    {
                        editor.undoRedoManager.AddCommand(new TerrainHeightOffset(editor.map, heightAdd), true);
                        heightAdd = 0;
                    }
                }
            }
            if (GUILayout.Button(water ? "导出水位 BMP" : "导出高度 BMP")) ExportVertices();
        }

        void DrawPaintPanel()
        {
            brushOpacity = Slider("浓度", brushOpacity * 100, 0, 100) / 100;
            if (brushType == BrushType.BaseMap)
            {
                brushBlendMode = GUILayout.SelectionGrid(brushBlendMode, BlendModes, 2);
                MapEditor.DrawSection("底图颜色");
                GUILayout.BeginHorizontal();
                bool sampleBase = GUILayout.Button("取底图颜色");
                bool sampleScreen = GUILayout.Button("取屏幕颜色");
                GUILayout.EndHorizontal();
                if (sampleBase || sampleScreen)
                {
                    GUIUtility.keyboardControl = 0;
                    RequestColorSample(sampleScreen);
                }
                if (editor.SamplingArmed)
                    GUILayout.Label(sampleMode == 1 ? "在地图上松开，读取画面颜色" : "在地图上松开，读取本季底色");
                GUILayout.BeginHorizontal();
                for (int i = 0; i < Swatches.Length; i++)
                {
                    if (GUILayout.Button(GUIContent.none)) SetColor(Swatches[i]);
                    var r = GUILayoutUtility.GetLastRect();
                    MapEditor.Fill(new UnityEngine.Rect(r.x + 4, r.y + 4, r.width - 8, r.height - 8), Swatches[i]);
                }
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                showColors = GUILayout.Toggle(showColors, "调色   #" + ColorUtility.ToHtmlStringRGB(brushColor), GUI.skin.button);
                GUILayout.Label("", GUILayout.Width(48), GUILayout.Height(36));
                MapEditor.Fill(GUILayoutUtility.GetLastRect(), brushColor);
                GUILayout.EndHorizontal();
                if (showColors)
                {
                    colorMode = GUILayout.SelectionGrid(colorMode, ColorModes, 2);
                    if (colorMode == 0)
                    {
                        var c = new Color(Slider("红", brushColor.r * 255, 0, 255) / 255,
                            Slider("绿", brushColor.g * 255, 0, 255) / 255, Slider("蓝", brushColor.b * 255, 0, 255) / 255);
                        if (c != brushColor) SetColor(c);
                    }
                    else
                    {
                        Color.RGBToHSV(brushColor, out var h, out var s, out var v);
                        if (s > 0 && v > 0) hue = h;
                        float degrees = Mathf.Min(hue * 360, 359);
                        float nextHue = Slider("色相", degrees, 0, 359);
                        float saturation = Slider("饱和度", s * 100, 0, 100);
                        float value = Slider("明度", v * 100, 0, 100);
                        // 只在操作控件时反算 RGB。取样色可能位于 359° 和 360° 之间。
                        if (nextHue != degrees || saturation != s * 100 || value != v * 100)
                        {
                            if (nextHue != degrees) hue = nextHue / 360;
                            SetColor(Color.HSVToRGB(hue, saturation / 100, value / 100));
                        }
                    }
                }
            }
            else GUILayout.Label("擦除会恢复载入地图时的底色。");
            if (Input.touchPressureSupported)
                pressureEnabled = GUILayout.Toggle(pressureEnabled, "按压力度控制浓度", GUI.skin.button);
            MapEditor.DrawSection("笔触");
            int selected = GUILayout.SelectionGrid(brushIndex, brushTexture, 4);
            if (selected != brushIndex) Shader.SetGlobalTexture("_BrushTex", brushTexture[brushIndex = selected]);
            int season = editor.map.curSeason;
            MapEditor.DrawSection("本季底图");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("导入")) PickImage(image => ReplaceCanvas(season, image));
            if (GUILayout.Button("导出 PNG")) ExportCanvas(season);
            if (GUILayout.Button("还原") && baseMap[season]) ReplaceCanvas(season, originals[season]);
            GUILayout.EndHorizontal();
            GUILayout.Label(editor.map.mapBaseColor.texture[season], GUILayout.Height(120), GUILayout.MaxWidth(270));
        }

        void SetColor(Color color)
        {
            brushColor = color;
            Shader.SetGlobalColor("_BrushColor", color);
        }

        void ReplaceCanvas(int season, Texture image)
        {
            Canvas(season);
            var replace = new BaseMapEditCommand(editor.map.mapBaseColor, season, brushMat, "替换底图");
            replace.Replace(image);
            editor.undoRedoManager.AddCommand(replace);
        }

        void PickImage(Action<Texture2D> done)
        {
            int token = document;
            NativeImagePicker.PickImage(file =>
            {
                if (editor && token == document)
                    editor.StartCoroutine(DecodeImage(new Uri(System.IO.Path.GetFullPath(file)).AbsoluteUri, token, done));
            }, null, reason => { if (editor && token == document) editor.autoSave.ShowSaveNotification(reason); });
        }

        // 原图只在解码和导入时短暂存在；参考图的所有权移给面板，替换或关闭文档即释放。
        System.Collections.IEnumerator DecodeImage(string path, int token, Action<Texture2D> done)
        {
            using var request = UnityWebRequestTexture.GetTexture(path, true);
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                if (editor && token == document) editor.autoSave.ShowSaveNotification("读取图片失败，请选择 PNG 或 JPG");
                yield break;
            }
            var image = DownloadHandlerTexture.GetContent(request);
            try
            {
                if (editor && token == document && image) done(image);
            }
            catch (Exception error)
            {
                if (editor && token == document) editor.autoSave.ShowSaveNotification(error.Message);
            }
            finally
            {
                if (image && image != overlayTexture) UnityEngine.Object.Destroy(image);
            }
        }

        void DrawLayers()
        {
            var layer = editor.map.mapLayer;
            int count = layer.layerDatas.Length;
            if (count == 0) return;
            textureIndex = Mathf.Clamp(textureIndex, 0, count - 1);
            int season = editor.map.curSeason;
            var data = layer.layerDatas[textureIndex];
            int first = textureIndex / 8 * 8;
            string name = data.GetDiffuseName(season);
            if (name != null && name.Length > 16) name = name.Substring(0, 16) + "…";
            MapEditor.DrawSection("图层 " + (textureIndex + 1) + " / " + count + "    " + name);
            for (int i = first; i < first + 8 && i < count; i += 4)
            {
                GUILayout.BeginHorizontal();
                for (int j = i; j < i + 4 && j < count; j++)
                {
                    if (GUILayout.Toggle(j == textureIndex, layer.layerDatas[j].GetDiffuse(season), GUI.skin.button,
                        GUILayout.Height(56), GUILayout.Width(60)))
                        textureIndex = j;
                    if (Event.current.type == EventType.ContextClick && GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                    {
                        Event.current.Use();
                        ImportLayer(season, layer.layerDatas[j]);
                    }
                }
                GUILayout.EndHorizontal();
            }
            if (count > 8)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("上一页") && first > 0) textureIndex = first - 8;
                if (GUILayout.Button("下一页") && first + 8 < count) textureIndex = first + 8;
                GUILayout.EndHorizontal();
            }
            data = layer.layerDatas[textureIndex];
            showLayerTools = GUILayout.Toggle(showLayerTools, "图层设置", GUI.skin.button);
            if (!showLayerTools) return;
            GUILayout.Label(data.GetDiffuse(season), GUILayout.Height(98), GUILayout.MaxWidth(260));
            GUILayout.BeginHorizontal();
            GUILayout.Label(data.isWaterLayer ? "水面缩放" : "缩放", GUILayout.Width(72));
            var scale = new Vector2(EditorUtility.FloatField(data.textureScale.x, GUILayout.Width(80)),
                EditorUtility.FloatField(data.textureScale.y, GUILayout.Width(80)));
            GUILayout.EndHorizontal();
            if (scale != data.textureScale && !float.IsNaN(scale.sqrMagnitude) && !float.IsInfinity(scale.sqrMagnitude))
            {
                data.UpdateTextureScale(scale);
                editor.map.mapTerrain.RefreshScale(textureIndex);
                editor.autoSave.MarkDirty();
            }
            GUILayout.BeginHorizontal();
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && count < 256;
            if (GUILayout.Button("新增图层")) ImportLayer(season, null);
            GUI.enabled = enabled;
            if (GUILayout.Button("替换贴图")) ImportLayer(season, data);
            GUILayout.EndHorizontal();
            if (!MapEditor.TouchMode)
            {
                GUILayout.BeginHorizontal();
                GUI.enabled = enabled && count < 256;
                if (GUILayout.Button("批量新增")) ImportMany(season, true);
                GUI.enabled = enabled;
                if (GUILayout.Button("从首层覆盖")) ImportMany(season, false);
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("批量 4800-0")) ImportFolder(0);
                if (GUILayout.Button("批量 4801-1")) ImportFolder(1);
                GUILayout.EndHorizontal();
            }
            if (GUILayout.Button("导出图层 BMP")) ExportVertices();
        }

        void ImportLayer(int season, MapLayer.LayerData target)
        {
            int token = document;
            NativeImagePicker.PickImage(file =>
            {
                if (!editor || token != document) return;
                ImportFiles(season, new[] { file }, target == null ? -1 : Array.IndexOf(editor.map.mapLayer.layerDatas, target));
            }, null, message => { if (editor && token == document) editor.autoSave.ShowSaveNotification(message); });
        }

        void ImportMany(int season, bool add)
        {
            var paths = WindowDialog.OpenFileDialog(add ? "批量新增图层" : "从首层覆盖贴图",
                "图片文件 (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg", true);
            if (paths != null && paths.Length != 0) ImportFiles(season, paths, add ? -1 : 0);
        }

        void ImportFiles(int season, string[] files, int first)
        {
            var map = editor.map;
            var layers = map.mapLayer;
            bool add = first < 0;
            int count = Mathf.Min(files.Length, add ? 256 - layers.layerDatas.Length : layers.layerDatas.Length - first);
            int imported = 0;
            string directory = $"{AssetDirectory()}/Terrain/{MapRender.SeasonNames[season]}";
            string failure = null;
            for (int i = 0; i < count; i++)
            {
                Texture2D image = null;
                try
                {
                    string file = files[i];
                    string ext = System.IO.Path.GetExtension(file).ToLowerInvariant();
                    if (ext != ".jpg" && ext != ".jpeg" && ext != ".png") throw new InvalidDataException("请选择 PNG 或 JPG 图片");
                    image = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!image.LoadImage(System.IO.File.ReadAllBytes(file), true)) throw new InvalidDataException("无法读取图片");
                    string name = "paint_" + Guid.NewGuid().ToString("N");
                    string path = $"{directory}/{name}{ext}";
                    Sango.Directory.Create(path, false);
                    System.IO.File.Copy(file, path);
                    var target = add ? layers.AddLayer() : layers.GetLayer(first + i);
                    textureIndex = add ? layers.layerDatas.Length - 2 : first + i;
                    target.SetImportedDiffuse(season, image, name, add);
                    image = null; // 图层持有，并在替换或文档关闭时释放。
                    imported++;
                }
                catch (Exception error) { failure = error.Message; }
                finally { if (image) UnityEngine.Object.Destroy(image); }
            }
            if (imported > 0)
            {
                map.mapTerrain.RefreshLayers(add ? textureIndex + 1 - imported : first, count);
                editor.autoSave.MarkDirty();
            }
            if (imported != files.Length)
                editor.autoSave.ShowSaveNotification($"已导入 {imported}/{files.Length} 张，" + (failure ?? "已达到图层上限"));
        }

        string AssetDirectory()
        {
            string key = MapEditorStorage.Name(editor.map.WorkContent);
            return $"{MapEditorStorage.Folder("Assets")}/Map/{key}";
        }

        void ImportFolder(int offset)
        {
            string source = WindowDialog.OpenFolderDialog("选择四季图层目录");
            if (string.IsNullOrEmpty(source)) return;
            string[] prefixes = new string[4];
            for (int i = 0; i < prefixes.Length; i++) prefixes[i] = (4800 + i + offset) + "-";
            AutoImportAndCreateLayerTexture(source, prefixes, offset);
        }

        // 已加载的地图沿用文件内的图层，避免每次开图重扫四季目录、覆盖材质或追加重复水层。
        public void AutoImportLayerTexture()
        {
            if (string.IsNullOrEmpty(editor.map.FileName)) LoadDefaultLayers(null, null, 0);
        }

        public void AutoImportAndCreateLayerTexture(string dir, string[] prefixes, int offset)
        {
            try
            {
                if (!LoadDefaultLayers(dir, prefixes, offset))
                    editor.autoSave.ShowSaveNotification("目录中未找到匹配的图层文件");
            }
            catch (Exception error) { editor.autoSave.ShowSaveNotification(error.Message); }
        }

        static void CollectLayers(bool[] present, string path)
        {
            void AddFiles(System.Collections.Generic.IEnumerable<string> files)
            {
                foreach (string file in files)
                {
                    string name = System.IO.Path.GetFileNameWithoutExtension(file);
                    if (name.Length > 6 && int.TryParse(name.Substring(6), out int i)
                        && i >= 0 && i < present.Length && name == $"layer_{i}") present[i] = true;
                }
            }
            AddFiles(Path.GetFiles(path, "layer_*.png", SearchOption.TopDirectoryOnly));
            foreach (var root in new[] { Path.ContentRootPath, Path.CustomEditRootPath })
            {
                if (string.IsNullOrEmpty(root)) continue;
                string folder = $"{root}/{path}";
                if (System.IO.Directory.Exists(folder))
                    AddFiles(System.IO.Directory.EnumerateFiles(folder, "layer_*.png", SearchOption.TopDirectoryOnly));
            }
        }

        bool LoadDefaultLayers(string dir, string[] prefixes, int offset)
        {
            var map = editor.map;
            var layers = map.mapLayer;
            bool changed = false;
            try
            {
                var present = new bool[100];
                for (int s = 0; s < 4; s++)
                {
                    string folder = MapRender.SeasonNames[s];
                    if (dir == null)
                    {
                        Array.Clear(present, 0, present.Length);
                        CollectLayers(present, $"Assets/Map/{map.WorkContent}/Terrain/{folder}");
                        if (map.WorkContent != "Default") CollectLayers(present, $"Assets/Map/Default/Terrain/{folder}");
                    }
                    for (int i = 0; i < present.Length; i++)
                    {
                        string name = $"layer_{i}";
                        if (dir == null)
                        {
                            if (!present[i]) continue;
                        }
                        else
                        {
                            string source = $"{dir}/{prefixes[s]}{i + offset}.png";
                            if (!System.IO.File.Exists(source)) continue;
                            string target = $"{AssetDirectory()}/Terrain/{folder}/{name}.png";
                            Sango.Directory.Create(target, false);
                            Core.Scenario.WriteFileSafely(target, temp => System.IO.File.Copy(source, temp));
                            Loader.AssetStore.Instance.RemoveAsset(target.Replace('\\', '/'));
                        }
                        while (layers.layerDatas.Length < i + 2) layers.AddLayer();
                        var layer = layers.GetLayer(i);
                        layer.ReleaseImport(s);
                        layer.diffuseTexName[s] = name;
                        layer.diffuse[s] = null;
                        changed = true;
                    }
                    if (dir == null)
                    {
                        var water = layers.layerDatas[layers.layerDatas.Length - 1];
                        water.diffuseTexName[s] = "water_0";
                        water.diffuse[s] = null;
                        changed = true;
                    }
                }
                return changed;
            }
            finally
            {
                if (changed)
                {
                    if (dir != null) editor.autoSave.MarkDirty();
                    layers.UpdateRender();
                    map.mapTerrain.RefreshLayers(0, layers.layerDatas.Length);
                }
            }
        }

        string ExportPath(string name)
        {
            if (!MapEditor.TouchMode)
                return WindowDialog.SaveFileDialog(name, name.EndsWith(".bmp") ?
                    "位图 (*.bmp)|*.bmp\0" : "图片 (*.png)|*.png\0");
            string dir = MapEditorStorage.Folder("MapExports");
            System.IO.Directory.CreateDirectory(dir);
            return System.IO.Path.Combine(dir, MapEditorStorage.Name(editor.map.WorkContent) + "_" + name);
        }

        void ExportCanvas(int season)
        {
            try
            {
                string path = ExportPath($"BaseMap{season}.png");
                if (string.IsNullOrEmpty(path)) return;
                Canvas(season);
                SaveBaseTexture(path, season);
                editor.autoSave.ShowSaveNotification("已导出 " + path);
            }
            catch (Exception error) { editor.autoSave.ShowSaveNotification(error.Message); }
        }

        public void SaveBaseTexture(string directory)
        {
            for (int i = 0; i < baseMap.Length; i++)
                if (baseMap[i]) SaveBaseTexture($"{directory}/BaseMap{i}.png", i);
        }

        public void SaveBaseTexture(string fileName, int season)
        {
            if (baseMap[season]) MapBaseColor.Export(baseMap[season], fileName, !MapEditor.TouchMode);
        }

        void ExportVertices()
        {
            try
            {
                bool water = brushType == BrushType.Water, layer = brushType == BrushType.Texture;
                string path = ExportPath(water ? "water.bmp" : layer ? "layer.bmp" : "height.bmp");
                if (string.IsNullOrEmpty(path)) return;
                var data = editor.mapData;
                int width = water ? data.vertex_width : data.vertex_x_max;
                int height = water ? data.vertex_height : data.vertex_y_max;
                WriteBitmap(path, width, height, (x, y) =>
                {
                    var v = data.vertexDatas[x][height - y - 1];
                    if (layer) return MapData.get_layer_color(v.textureIndex);
                    byte gray = (byte)(255 - (water ? v.water : v.height));
                    return new Color32(gray, gray, gray, 255);
                });
                editor.autoSave.ShowSaveNotification("已导出 " + path);
            }
            catch (Exception error) { editor.autoSave.ShowSaveNotification(error.Message); }
        }

        // 24 位 BMP，自底向上流式写入，每次仅分配一条扫描行；移动平台不依赖 GDI+。
        internal static void WriteBitmap(string path, int width, int height, Func<int, int, Color32> pixel)
        {
            int stride = (width * 3 + 3) & ~3;
            Core.Scenario.WriteFileSafely(path, temp =>
            {
                using var writer = new BinaryWriter(System.IO.File.Create(temp));
                writer.Write((ushort)0x4D42);
                writer.Write(54 + stride * height);
                writer.Write(0);
                writer.Write(54);
                writer.Write(40);
                writer.Write(width);
                writer.Write(height);
                writer.Write((ushort)1);
                writer.Write((ushort)24);
                writer.Write(0);
                writer.Write(stride * height);
                writer.Write(0L);
                writer.Write(0L);
                var row = new byte[stride];
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        Color32 c = pixel(x, y);
                        row[3 * x] = c.b;
                        row[3 * x + 1] = c.g;
                        row[3 * x + 2] = c.r;
                    }
                    writer.Write(row);
                }
            });
        }
    }
}
