using Sango.Render;
using Sango.Tools.UndoRedo;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.Tools
{
    public partial class TerrainBrush : BrushBase
    {
        public enum BrushType { RaiseHeight, LowerHeight, PullHeight, SmoothHeight, Texture, Water, BaseMap, BaseMapEraser, Unknown }

        static readonly string[] Names = { "升高", "降低", "平整", "平滑", "贴图", "水面", "底图", "擦除" };
        public BrushType brushType = BrushType.RaiseHeight;
        public float size = 10, opacity = 2, overlayOpacity, brushOpacity = 1;
        public int brushBlendMode;
        public bool pressureEnabled = true;
        public Texture overlayTexture;
        public Texture[] brushTexture;
        public RenderTexture[] baseMap = new RenderTexture[4];

        readonly TerrainStroke stroke = new TerrainStroke();
        readonly Texture[] originals = new Texture[4];
        readonly List<(int x, int y, byte height)> smooth = new List<(int, int, byte)>();
        Material brushMat;
        Texture2D pickerPixel;
        BaseMapEditCommand paint;
        Color brushColor = new Color(.55f, .65f, .42f, 1);
        int textureIndex, brushIndex, heightAdd, document;
        float gridInfoAlpha = 1;
        bool showHeightText, directSample, showTerrainTypes, spacePreview;
        int screenRequest;
        internal bool ReadingScreen { get; private set; }
        internal Color CurrentColor => brushColor;
        Vector3 previous;
        BrushType active;
        bool IsPaint => brushType == BrushType.BaseMap || brushType == BrushType.BaseMapEraser;

        public TerrainBrush(MapEditor editor) : base(editor) { }

        public override void OnEnter()
        {
            Shader.SetGlobalFloat("_terrainTypeAlpha", gridInfoAlpha);
            OnBrushTypeChange();
        }

        public override void Clear()
        {
            FinishStroke();
            directSample = false;
            CancelScreenSample();
            HidePointer();
            showTerrainTypes = spacePreview = false;
            RefreshTypeOverlay();
        }

        // 鼠标移到 UI 或地图外时不会调用 DrawGizmos，仍需响应空格松开并恢复原来的显示选项。
        internal void SetSpacePreview(bool held)
        {
            if (spacePreview == held) return;
            spacePreview = held;
            RefreshTypeOverlay();
        }

        void RefreshTypeOverlay() => Shader.SetGlobalFloat("_TerrainTypeShowFlag", showTerrainTypes || spacePreview ? 1 : 0);

        public void Cleanup()
        {
            document++;
            Clear();
            paint?.Destroy();
            paint = null;
            foreach (var label in labels)
                if (label) UnityEngine.Object.Destroy(label.gameObject);
            labels.Clear();
            textRoot = null;
            if (brushMat) UnityEngine.Object.Destroy(brushMat);
            brushMat = null;
            if (pickerPixel)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(pickerPixel);
                else UnityEngine.Object.DestroyImmediate(pickerPixel);
            }
            pickerPixel = null;
            brushTexture = null;
            Shader.SetGlobalTexture("_BrushTex", Texture2D.whiteTexture);
            Shader.SetGlobalTexture("_TerrainOverlayTex", Texture2D.whiteTexture);
            Shader.SetGlobalFloat("_TerrainOverlayShowFlag", 0);
            if (overlayTexture) UnityEngine.Object.Destroy(overlayTexture);
            overlayTexture = null;
            overlayOpacity = 0;
            ReleaseCanvases();
            textureIndex = brushIndex = 0;
            brushType = BrushType.RaiseHeight;
            opacity = 2;
            size = 10;
        }

        internal void ReleaseCanvases()
        {
            for (int i = 0; i < baseMap.Length; i++)
            {
                if (!baseMap[i]) continue;
                var owner = editor.map?.mapBaseColor;
                if (owner != null && owner.texture[i] == baseMap[i])
                {
                    owner.texture[i] = originals[i];
                    if (owner.curSeason == i) owner.UpdateRender();
                }
                BaseMapEditCommand.Release(baseMap[i]);
                baseMap[i] = null;
                originals[i] = null;
            }
        }

        // 仅在实际绘制时创建可编辑画布。预览、切换季节不会分配四张全图或改写原文件。
        RenderTexture Canvas(int season)
        {
            if (baseMap[season]) return baseMap[season];
            var layer = editor.map.mapBaseColor;
            var source = layer.GetSeasonTexture(season);
            originals[season] = source ? source : Texture2D.whiteTexture;
            int limit = Mathf.Min(SystemInfo.maxTextureSize, MapEditor.TouchMode ? 2048 : 4096);
            int w = editor.mapData.vertex_width;
            int h = editor.mapData.vertex_height;
            float scale = Mathf.Min(1, (float)limit / Mathf.Max(w, h));
            var canvas = new RenderTexture(Mathf.Max(1, Mathf.RoundToInt(w * scale)),
                Mathf.Max(1, Mathf.RoundToInt(h * scale)), 0, RenderTextureFormat.ARGB32)
                { wrapMode = TextureWrapMode.Clamp };
            if (!canvas.Create())
            {
                BaseMapEditCommand.Release(canvas);
                throw new System.InvalidOperationException("无法创建底图画布");
            }
            BaseMapEditCommand.Blit(originals[season], canvas);
            baseMap[season] = canvas;
            layer.texture[season] = canvas;
            if (season == editor.map.curSeason) layer.UpdateRender();
            return canvas;
        }

        internal void RestoreCanvas(int season, Texture image)
        {
            var canvas = Canvas(season);
            BaseMapEditCommand.Blit(image, canvas);
            editor.map.mapBaseColor.MarkEdited(season);
        }

        void PreparePaint()
        {
            if (!brushMat) brushMat = new Material(Shader.Find("Sango/brush"));
            if (brushTexture != null) return;
            var textures = new List<Texture>();
            for (int i = 0; i < 100; i++)
            {
                var texture = editor.map.CreateTexture($"Brush/brush_{i}.png");
                if (!texture || texture == Texture2D.whiteTexture) break;
                textures.Add(texture);
            }
            if (textures.Count == 0) textures.Add(Texture2D.whiteTexture);
            brushTexture = textures.ToArray();
        }

        public override void OnBrushSizeChange()
        {
            size = Mathf.Clamp(size, IsPaint ? 15 : 5, IsPaint ? 150 : 100);
            if (IsPaint) Shader.SetGlobalFloat("_BrushSize", editor.mapData.world_width / size);
        }

        public override void OnBrushTypeChange()
        {
            editor.EndSingleSample();
            CancelScreenSample();
            HidePointer();
            OnBrushSizeChange();
            if (IsPaint)
            {
                PreparePaint();
                Shader.SetGlobalTexture("_BrushTex", brushTexture[brushIndex]);
                Shader.SetGlobalColor("_BrushColor", brushColor);
            }
            if (IsPaint || brushType == BrushType.Texture) HideHeightText(0);
        }

        internal void RequestColorSample(bool screen)
        {
            sampleMode = screen ? 1 : 0;
            editor.ArmSingleSample();
            HidePointer();
        }

        internal void HidePointer()
        {
            // 预览的圆形分支要除以半径。将圆移到地图外，避免半径为零时在原点产生错误颜色。
            Shader.SetGlobalFloat("_BrushType", 0);
            Shader.SetGlobalVector("_Brush", new Vector4(-1000, 0, -1000, 1));
            HideHeightText(0);
        }

        internal void CancelScreenSample()
        {
            screenRequest++;
            ReadingScreen = false;
        }

        public override void SuckValue(Vector3 center, MapEditor editor)
        {
            if (IsPaint)
            {
                if (sampleMode == 1) editor.StartCoroutine(SampleScreen(editor.PointerPosition, document));
                else SampleBase(BrushUV(center));
                return;
            }

            var vertex = editor.mapData.GetVertexData(center.z, center.x);
            if (brushType == BrushType.Water)
            {
                opacity = vertex.water;
                editor.autoSave?.ShowSaveNotification("已取水位 " + vertex.water);
            }
            else if (brushType == BrushType.Texture)
            {
                textureIndex = Mathf.Clamp(vertex.textureIndex, 0, Mathf.Max(0, editor.map.mapLayer.layerDatas.Length - 1));
                editor.autoSave?.ShowSaveNotification("已取图层 " + (textureIndex + 1));
            }
            else
            {
                opacity = Mathf.Clamp(Mathf.RoundToInt(center.y * 2), 0, 255);
                brushType = BrushType.PullHeight;
                editor.autoSave?.ShowSaveNotification("已取高度 " + (int)opacity);
            }
        }

        void ReadColor(RenderTexture source, int x, int y)
        {
            if (!pickerPixel) pickerPixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            var last = RenderTexture.active;
            try
            {
                RenderTexture.active = source;
                pickerPixel.ReadPixels(new UnityEngine.Rect(x, y, 1, 1), 0, 0, false);
                var color = pickerPixel.GetPixel(0, 0);
                color.a = 1;
                SetColor(color);
                string label = source ? "底图" : "屏幕";
                editor.autoSave?.ShowSaveNotification($"已取{label}颜色  #{ColorUtility.ToHtmlStringRGB(color)}");
            }
            catch (UnityException error)
            {
                editor.autoSave?.ShowSaveNotification("取色失败，请重试");
                Log.Warning(error.Message);
            }
            finally { RenderTexture.active = last; }
        }

        void SampleBase(Vector2 uv)
        {
            var source = editor.map.mapBaseColor.GetSeasonTexture(editor.map.curSeason);
            if (!source) source = Texture2D.whiteTexture;
            // 未画过的季节不应因取色而创建整张可编辑画布。
            int x = Mathf.Clamp((int)(uv.x * source.width), 0, source.width - 1);
            int y = Mathf.Clamp((int)(uv.y * source.height), 0, source.height - 1);
            if (source is RenderTexture canvas) { ReadColor(canvas, x, y); return; }
            var temp = RenderTexture.GetTemporary(1, 1, 0, RenderTextureFormat.ARGB32);
            var last = RenderTexture.active;
            try
            {
                Graphics.Blit(source, temp, Vector2.zero, new Vector2((x + .5f) / source.width, (y + .5f) / source.height));
                ReadColor(temp, 0, 0);
            }
            finally
            {
                RenderTexture.active = last;
                RenderTexture.ReleaseTemporary(temp);
            }
        }

        System.Collections.IEnumerator SampleScreen(Vector2 point, int token)
        {
            int request = ++screenRequest;
            int width = Screen.width, height = Screen.height;
            var lastBrush = Shader.GetGlobalVector("_Brush");
            var lastType = Shader.GetGlobalFloat("_BrushType");
            ReadingScreen = true;
            HidePointer();
            try
            {
                yield return new WaitForEndOfFrame();
                if (request != screenRequest || !editor || token != document || editor.CheckBrush() != this || !IsPaint)
                    yield break;
                if (Screen.width != width || Screen.height != height || point.x < 0 || point.x >= width ||
                    point.y < 0 || point.y >= height) yield break;
                ReadColor(null, (int)point.x, (int)point.y);
            }
            finally
            {
                if (request == screenRequest)
                {
                    ReadingScreen = false;
                    Shader.SetGlobalVector("_Brush", lastBrush);
                    Shader.SetGlobalFloat("_BrushType", lastType);
                }
            }
        }

        public override void Modify(Vector3 center, MapEditor editor)
        {
            OnDragStart(center);
            OnDragEnd(center);
        }

        public override void OnDragStart(Vector3 center)
        {
            previous = center;
            // 普通输入由 BrushBase 在按下时锁定。直接调用画笔 API 时也支持按住 Alt 取色。
            directSample = SampleAtPress;
            if (directSample) return;
            active = brushType;
            if (editor.AlternateHeld)
            {
                switch (active)
                {
                    case BrushType.RaiseHeight: active = BrushType.LowerHeight; break;
                    case BrushType.LowerHeight: active = BrushType.RaiseHeight; break;
                    case BrushType.BaseMap: active = BrushType.BaseMapEraser; break;
                    case BrushType.BaseMapEraser: active = BrushType.BaseMap; break;
                }
            }
            if (IsPaint)
            {
                int season = editor.map.curSeason;
                Canvas(season);
                brushMat.SetTexture("_OriginalTex", originals[season]);
                brushMat.SetTexture("_BrushTex", brushTexture[brushIndex]);
                brushMat.SetFloat("_BlendMode", active == BrushType.BaseMapEraser ? 2 : brushBlendMode);
                paint = new BaseMapEditCommand(editor.map.mapBaseColor, season, brushMat, Names[(int)active]);
            }
            else
            {
                var type = active == BrushType.Water ? TerrainEditCommand.EditType.Water :
                    active == BrushType.Texture ? TerrainEditCommand.EditType.Texture : TerrainEditCommand.EditType.Height;
                stroke.Begin(editor.map, type);
            }
            Stamp(center);
        }

        public override void OnDrag(Vector3 center)
        {
            if (directSample) return;
            // 插值补齐快划留下的间隙。单帧补点有上限，防止远景跨地图跳点阻塞主线程。
            float dx = center.x - previous.x, dz = center.z - previous.z;
            float spacing = paint == null ? size * .65f : size * .25f;
            int steps = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(dx * dx + dz * dz) / spacing), 1, 64);
            for (int i = 1; i <= steps; i++) Stamp(Vector3.Lerp(previous, center, (float)i / steps));
            previous = center;
            if (paint == null) stroke.Flush();
        }

        public override void OnDragEnd(Vector3 center)
        {
            if (directSample)
            {
                directSample = false;
                editor.EndSingleSample();
                SuckValue(center, editor);
                return;
            }
            if (paint != null)
            {
                var command = paint;
                paint = null;
                if (command.HasChanges) editor.undoRedoManager.AddCommand(command);
                else command.Destroy();
                return;
            }
            var edits = stroke.Finish(Names[(int)active]);
            if (edits != null) editor.undoRedoManager.AddCommand(edits);
        }

        Vector2 BrushUV(Vector3 point) => new Vector2(point.z / editor.mapData.world_width,
            1f - point.x / editor.mapData.world_height);

        void Stamp(Vector3 center)
        {
            if (paint != null)
            {
                float strength = brushOpacity;
                if (pressureEnabled && Input.touchPressureSupported && Input.touchCount == 1)
                {
                    var touch = Input.GetTouch(0);
                    if (touch.pressure > 0 && touch.maximumPossiblePressure > 0)
                        strength *= Mathf.Clamp01(touch.pressure / touch.maximumPossiblePressure);
                }
                if (strength <= 0) return;
                var color = brushColor;
                color.a = strength;
                brushMat.SetColor("_BrushColor", color);
                paint.Stamp(BrushUV(center), size / editor.mapData.world_width);
                return;
            }

            var data = editor.mapData;
            int q = data.quadSize;
            int x0 = Mathf.Max(0, Mathf.CeilToInt((center.z - size) / q));
            int y0 = Mathf.Max(0, Mathf.CeilToInt((center.x - size) / q));
            int x1 = Mathf.Min(data.vertex_width, Mathf.FloorToInt((center.z + size) / q));
            int y1 = Mathf.Min(data.vertex_height, Mathf.FloorToInt((center.x + size) / q));
            bool reverse = editor.AlternateHeld;
            smooth.Clear();
            for (int x = x0; x <= x1; x++)
            {
                float dx = x * q - center.z;
                var row = data.vertexDatas[x];
                for (int y = y0; y <= y1; y++)
                {
                    float dy = y * q - center.x;
                    float radius2 = dx * dx + dy * dy;
                    if (radius2 > size * size) continue;
                    int next;
                    switch (active)
                    {
                        case BrushType.RaiseHeight:
                        case BrushType.LowerHeight:
                            int step = Mathf.RoundToInt(opacity * (1 - Mathf.Sqrt(radius2) / size));
                            next = row[y].height + (active == BrushType.RaiseHeight ? step : -step);
                            break;
                        case BrushType.PullHeight: next = Mathf.RoundToInt(reverse ? center.y * 2 : opacity); break;
                        case BrushType.Water: next = reverse ? 0 : Mathf.RoundToInt(opacity); break;
                        case BrushType.Texture: next = reverse ? 0 : textureIndex; break;
                        case BrushType.SmoothHeight:
                            smooth.Add((x, y, AverageHeight(data.vertexDatas, x, y)));
                            continue;
                        default: continue;
                    }
                    stroke.Write(x, y, (byte)Mathf.Clamp(next, 0, 255));
                }
            }
            // 平滑一遍后统一回写，防止遍历方向改变结果。
            foreach (var v in smooth) stroke.Write(v.x, v.y, v.height);
        }

        internal static byte AverageHeight(MapData.VertexData[][] vertices, int x, int y)
        {
            int total = 0, count = 0;
            for (int i = Mathf.Max(0, x - 1); i <= x + 1 && i < vertices.Length; i++)
                for (int j = Mathf.Max(0, y - 1); j <= y + 1 && j < vertices[i].Length; j++)
                {
                    total += vertices[i][j].height;
                    count++;
                }
            return (byte)((total + count / 2) / count);
        }

        // 大笔刷按步长采样，最多显示 11 × 11 个顶点，范围不变时只更新数值与朝向。
        readonly List<Text> labels = new List<Text>();
        readonly string[] heightStrings = new string[256];
        Transform textRoot;
        GameObject labelPrefab;
        Material labelMaterial;
        int visibleLabels;

        void HideHeightText(int keep)
        {
            for (int i = keep; i < visibleLabels; i++)
                if (labels[i]) labels[i].gameObject.SetActive(false);
            visibleLabels = keep;
        }

        void ShowHeights(Vector3 center)
        {
            if (!textRoot)
            {
                var root = GameObject.Find("GridTextRoot");
                if (!root) return;
                textRoot = root.transform;
                labelPrefab = Resources.Load<GameObject>("GridText");
                labelMaterial = Resources.Load<Material>("VertexHeightMat");
            }
            var camera = Camera.main;
            if (!camera || !labelPrefab) return;
            var rotation = camera.transform.rotation;
            var data = editor.mapData;
            int cx = Mathf.RoundToInt(center.z / data.quadSize);
            int cy = Mathf.RoundToInt(center.x / data.quadSize);
            int radius = Mathf.CeilToInt(size / data.quadSize);
            int stride = Mathf.Max(1, (radius + 4) / 5);
            int span = radius / stride * stride, count = 0;
            for (int x = cx - span; x <= cx + span; x += stride)
                for (int y = cy - span; y <= cy + span; y += stride)
                {
                    if (x < 0 || y < 0 || x > data.vertex_width || y > data.vertex_height) continue;
                    if (count == labels.Count)
                    {
                        var label = UnityEngine.Object.Instantiate(labelPrefab, textRoot, false).GetComponent<Text>();
                        label.material = labelMaterial;
                        label.raycastTarget = false;
                        labels.Add(label);
                    }
                    var text = labels[count++];
                    if (!text.gameObject.activeSelf) text.gameObject.SetActive(true);
                    var v = data.vertexDatas[x][y];
                    byte value = brushType == BrushType.Water ? v.water : v.height;
                    text.text = heightStrings[value] ??= value.ToString();
                    text.transform.SetPositionAndRotation(data.VertexPosition(v.height, x, y) + Vector3.up * .5f, rotation);
                }
            HideHeightText(count);
        }

        public override void DrawGizmos(Vector3 center)
        {
            if (SampleAtPress || ReadingScreen)
            {
                HidePointer();
                return;
            }
            if (Input.GetKey(KeyCode.RightBracket) || Input.GetKey(KeyCode.LeftBracket))
            {
                size += Input.GetKey(KeyCode.RightBracket) ? .3f : -.3f;
                OnBrushSizeChange();
            }
            Shader.SetGlobalFloat("_BrushType", IsPaint ? 1 : 0);
            Shader.SetGlobalVector("_Brush", new Vector4(center.x, center.y, center.z, size));
            if (IsPaint) Shader.SetGlobalVector("_BrushUV", BrushUV(center));
            if (showHeightText && !IsPaint && brushType != BrushType.Texture) ShowHeights(center);
            else HideHeightText(0);
        }
    }
}
