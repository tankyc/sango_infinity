using Sango.Core.Player;
using Sango.Render;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

using Sango.Core;
namespace Sango.UI
{
    /// <summary>
    /// 游戏开始界面
    /// </summary>
    public class UIMiniMap : MonoBehaviour
    {
        abstract class MapNodeData
        {
            public GameObject @object;
            public Image image;
            protected RectTransform rectTransform;
            public MapNodeData(Image image, GameObject gameObject)
            {
                @object = gameObject;
                this.image = image;
                rectTransform = image.rectTransform;
            }
        }

        class MapCityNodeData : MapNodeData
        {
            public City city;
            public MapCityNodeData(City city, Image image, GameObject gameObject) : base(image, gameObject)
            {
                this.city = city;
                Color c = city.BelongForce == null ? Color.white : city.BelongForce.mFlag.color;
                image.color = c;
            }

            public MapCityNodeData UpdateCell(RectTransform mapBounds)
            {
                rectTransform.anchoredPosition = UIMiniMap.CellToMiniMapPos(city.x, city.y, mapBounds);
                return this;
            }

            public void UpdateImage()
            {
                Color c = city.BelongForce == null ? Color.white : city.BelongForce.mFlag.color;
                image.color = c;
            }
        }
        class MapTroopNodeData : MapNodeData
        {
            public Troop troop;
            public MapTroopNodeData(Image image, GameObject gameObject) : base(image, gameObject)
            {
            }

            public void Init(Troop troop)
            {
                this.troop = troop;
                UpdateColor();
                image.enabled = true;
                // 对象池复用时可能仍带着上一次"被迷雾隐藏"的失活状态，这里先恢复。
                if (@object != null)
                    @object.SetActive(true);
            }

            /// <summary>
            /// 刷新圆点的势力色。
            /// 颜色原先只在创建时写一次,部队换旗(登庸带兵的武将等)后圆点会停留在旧势力色上,
            /// 因此换旗事件要把这里一并纠正。
            /// </summary>
            public void UpdateColor()
            {
                if (troop == null || troop.BelongForce == null) return;
                image.color = troop.BelongForce.mFlag.color;
            }

            public MapTroopNodeData UpdateCell(Cell dest, RectTransform mapBounds)
            {
                if (dest != null)
                    rectTransform.anchoredPosition = UIMiniMap.CellToMiniMapPos(dest.x, dest.y, mapBounds);
                return this;
            }

            public void Clear()
            {
                image.enabled = false;
            }
        }


        public DrawLineComponent drawLine;
        public GameObject troopObj;
        public GameObject cityObj;
        public GameObject miniCityObj;
        public RectTransform mapBounds;
        public RectTransform mapValidBounds;
        public RectTransform fogTrans;

        public RectTransform[] cameraCorners;

        /// <summary>雷达地图迷雾遮罩层：盖在底图之上、城池/部队圆点之下。</summary>
        RawImage fogOverlay;
        /// <summary>按逻辑格生成的两层迷雾纹理（未探索 / 已探索无视野）。</summary>
        Texture2D fogTexture;
        /// <summary>fogTexture 的像素缓存，避免每次刷新都 GetPixels32 重新分配整图数组。</summary>
        Color32[] fogPixels;
        /// <summary>下一次刷新是否需要整图重算并上传（首次创建 / 关闭迷雾后重开 / 无软遮罩缓存）。</summary>
        bool fogOverlayNeedsFullRefresh = true;
        /// <summary>雷达局部上传复用的像素块缓冲，避免每次脏矩形刷新都分配新数组。</summary>
        Color32[] fogDirtyPatch;
        // 缓存上次整图烘焙所用的迷雾配色与首层底图，配色 / 底图变化时即使软遮罩没变也必须整图重刷。
        int fogOverlayUnexploredArgb;
        int fogOverlayExploredArgb;
        Texture2D fogOverlayParchmentUsed;
        bool fogOverlayStyleValid;
        /// <summary>首层迷雾可选底图（LoadParchmentTex 的 map_parchment），纹理可读时才参与调色。</summary>
        Texture2D fogUnexploredSource;
        bool fogUnexploredSourceChecked;

        List<MapCityNodeData> mapCityNodes = new List<MapCityNodeData>();
        List<MapTroopNodeData> mapTroopNodes = new List<MapTroopNodeData>();
        Queue<MapTroopNodeData> mapTroopNodesPool = new Queue<MapTroopNodeData>();

        public void Start()
        {
            GameEvent.OnTroopEnterCell += OnTroopEnterCell;
            GameEvent.OnTroopCreated += OnTroopCreated;
            GameEvent.OnTroopClear += OnTroopClear;
            GameEvent.OnTroopChangeForce += OnTroopChangeForce;
            GameEvent.OnCityFall += OnCityFall;
            GameEvent.OnCityChangeForce += OnCityChangeForce;
            GameEvent.OnScenarioInit += OnScenarioInit;
            GameEvent.OnFogUpdated += OnFogUpdated;
            MapRender.Instance.onValueChanged = OnCameraValueChanged;
            // 遮罩先建再 InitCities，SetAsFirstSibling 后自然位于圆点之下。
            InitFogOverlay();
            InitCities();
            RefreshFogOverlay();
            RefreshFogNodes();
        }

        /// <summary>
        /// 计算雷达图“地图内容区”的等比尺寸：地图按真实宽高比缩放进 mapBounds 内并居中。
        ///
        /// 【为什么】旧实现把 x / y 分别按 mapBounds 宽高各自归一化，正方形地图没问题，
        /// 非正方形地图会被强行拉伸成正方形；同时节点/视野框用 mapBounds(256)，迷雾层却铺满
        /// mask(304)，两层比例不一致，相机视野框会与迷雾/地图错位。
        /// 节点、相机视野框、迷雾遮罩、点击换算必须统一使用这一个内容区尺寸。
        /// </summary>
        static Vector2 CalcMapContentSize(RectTransform bounds)
        {
            float boxW = bounds != null ? bounds.sizeDelta.x : 0f;
            float boxH = bounds != null ? bounds.sizeDelta.y : 0f;
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.Map == null || scenario.Map.Width <= 0 || scenario.Map.Height <= 0
                || boxW <= 0f || boxH <= 0f)
                return new Vector2(boxW, boxH);

            float mapAspect = (float)scenario.Map.Width / scenario.Map.Height;
            float boxAspect = boxW / boxH;
            if (mapAspect > boxAspect)
            {
                // 地图比显示区更宽：宽度贴满，上下留边
                return new Vector2(boxW, boxW / mapAspect);
            }
            // 地图比显示区更高或等宽：高度贴满，左右留边
            return new Vector2(boxH * mapAspect, boxH);
        }

        /// <summary>把逻辑格坐标换算为雷达图内容区内的居中 anchoredPosition（取格中心）。</summary>
        static Vector2 CellToMiniMapPos(int x, int y, RectTransform bounds)
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.Map == null || scenario.Map.Width <= 0 || scenario.Map.Height <= 0)
                return Vector2.zero;
            Vector2 size = CalcMapContentSize(bounds);
            float px = ((x + 0.5f) / scenario.Map.Width) * size.x - size.x * 0.5f;
            float py = size.y * 0.5f - ((y + 0.5f) / scenario.Map.Height) * size.y;
            return new Vector2(px, py);
        }

        /// <summary>世界坐标换算为雷达图内容区局部坐标（与节点、迷雾共用同一等比内容区）。</summary>
        static Vector2 WorldPosToMiniMapPos(Vector3 worldPos, RectTransform bounds)
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.Map == null || bounds == null)
                return Vector2.zero;
            Sango.Core.Map map = scenario.Map;
            float gridSize = map.GridSize > 0f ? map.GridSize : 1f;
            float worldWidth = map.Width * gridSize;
            float worldHeight = map.Height * gridSize;
            if (worldWidth <= 0f || worldHeight <= 0f)
                return Vector2.zero;
            Vector2 size = CalcMapContentSize(bounds);
            float x = worldPos.z / worldWidth * size.x - size.x * 0.5f;
            float y = size.y * 0.5f - worldPos.x / worldHeight * size.y;
            return new Vector2(x, y);
        }

        /// <summary>雷达图内容区局部坐标换算回世界坐标（点击小地图定位用）。</summary>
        static Vector3 MiniMapPosToWorldPos(Vector2 minimapPos, RectTransform bounds)
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.Map == null || bounds == null)
                return Vector3.zero;
            Sango.Core.Map map = scenario.Map;
            float gridSize = map.GridSize > 0f ? map.GridSize : 1f;
            Vector2 size = CalcMapContentSize(bounds);
            if (size.x <= 0f || size.y <= 0f)
                return Vector3.zero;
            float z = (minimapPos.x + size.x * 0.5f) * (map.Width * gridSize) / size.x;
            float x = (size.y * 0.5f - minimapPos.y) * (map.Height * gridSize) / size.y;
            return new Vector3(x, 0f, z);
        }

        Vector2 WorldPos2MiniMapPos(Vector3 worldPos)
        {
            return WorldPosToMiniMapPos(worldPos, mapBounds);
        }

        Vector3 MiniMapPos2WorldPos(Vector2 minimapPos)
        {
            return MiniMapPosToWorldPos(minimapPos, mapBounds);
        }

        private Vector3[] corners = new Vector3[4];
        public void OnCameraValueChanged(MapCamera camera)
        {
            Vector3 rot = mapBounds.localRotation.eulerAngles;
            rot.z = camera.lookRotate.y + 90;
            mapBounds.localRotation = Quaternion.Euler(rot);
            if (CameraPlaneView.GetPlaneCorners(Vector3.up, Vector3.zero, camera.camera, MapRender.Instance.showLimitLength, out corners))
            {
                drawLine.line.dataPoints[0] = WorldPos2MiniMapPos(corners[0]);
                drawLine.line.dataPoints[1] = WorldPos2MiniMapPos(corners[1]);
                drawLine.line.dataPoints[2] = WorldPos2MiniMapPos(corners[2]);
                drawLine.line.dataPoints[3] = WorldPos2MiniMapPos(corners[3]);
                drawLine.line.dataPoints[4] = drawLine.line.dataPoints[0];
                drawLine.RefreshChart();
            }
        }

        public void OnDestroy()
        {
            ClearCities();
            mapCityNodes.Clear();
            mapTroopNodes.Clear();
            mapTroopNodesPool.Clear();
            GameEvent.OnTroopCreated -= OnTroopCreated;
            GameEvent.OnTroopClear -= OnTroopClear;
            GameEvent.OnTroopEnterCell -= OnTroopEnterCell;
            GameEvent.OnTroopChangeForce -= OnTroopChangeForce;
            GameEvent.OnCityFall -= OnCityFall;
            GameEvent.OnCityChangeForce -= OnCityChangeForce;
            GameEvent.OnScenarioInit -= OnScenarioInit;
            GameEvent.OnFogUpdated -= OnFogUpdated;

            if (fogTexture != null)
            {
                GameObject.Destroy(fogTexture);
                fogTexture = null;
            }
            fogPixels = null;
            fogDirtyPatch = null;
            fogOverlayNeedsFullRefresh = true;
            if (fogOverlay != null)
            {
                GameObject.Destroy(fogOverlay.gameObject);
                fogOverlay = null;
            }

            MapRender.Instance.onValueChanged = null;

        }

        /// <summary>
        /// 创建一个纯 UGUI 迷雾遮罩层。挂在城池/部队圆点的共同父节点（bg）下，
        /// 并置为第一个子节点：这样既在底图之上，又在圆点之下，且跟随 mapBounds 一起旋转。
        /// </summary>
        void InitFogOverlay()
        {
            if (fogOverlay != null)
                return;

            RectTransform parent = fogTrans;
            if (parent == null)
                return;

            GameObject go = new GameObject("FogMask", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            go.transform.SetParent(parent, false);
            RectTransform rect = go.GetComponent<RectTransform>();
            // 迷雾层不再铺满 304 的 mask，而是与 mapBounds 内等比地图内容区重合，
            // 具体尺寸在 RefreshFogOverlay 中按地图宽高比写入。
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Vector2.zero;

            fogOverlay = go.GetComponent<RawImage>();
            fogOverlay.texture = Texture2D.whiteTexture;
            fogOverlay.color = Color.white;
            fogOverlay.raycastTarget = false;
            fogOverlay.enabled = false;
            go.transform.SetAsFirstSibling();
        }

        /// <summary>迷雾状态变更时重刷雷达遮罩。</summary>
        void OnFogUpdated()
        {
            RefreshFogOverlay();
            RefreshFogNodes();
        }

        /// <summary>
        /// 把 FogSystem 的两层状态烘焙成雷达纹理：未探索=羊皮纸，已探索无视野=黑雾，当前可见=全透明。
        /// 边缘用 3x3 加权均值 + SmoothStep，避免格子状锯齿；纹理用双线性过滤进一步柔化。
        /// </summary>
        void RefreshFogOverlay()
        {
            if (fogOverlay == null)
                return;

            FogSystem fog = FogSystem.Instance;
            Scenario scenario = Scenario.Cur;
            if (fog == null || !fog.IsActive || fog.State == null || scenario == null || scenario.Variables == null)
            {
                fogOverlay.enabled = false;
                fogOverlayNeedsFullRefresh = true;
                return;
            }

            FogState state = fog.State;
            int width = state.Width;
            int height = state.Height;
            if (width <= 0 || height <= 0 || state.Explored == null || state.Visible == null)
            {
                fogOverlay.enabled = false;
                fogOverlayNeedsFullRefresh = true;
                return;
            }

            if (fogTexture == null || fogTexture.width != width || fogTexture.height != height)
            {
                if (fogTexture != null)
                    GameObject.Destroy(fogTexture);
                fogTexture = new Texture2D(width, height, TextureFormat.RGBA32, false);
                fogTexture.wrapMode = TextureWrapMode.Clamp;
                fogTexture.filterMode = FilterMode.Bilinear;
                fogOverlay.texture = fogTexture;
                fogPixels = null;
                fogOverlayNeedsFullRefresh = true;
            }

            // 迷雾遮罩与节点、相机视野框共用同一个等比地图内容区，消除 304 与 256 的比例偏差。
            RectTransform overlayRect = fogOverlay.rectTransform;
            Vector2 contentSize = CalcMapContentSize(mapBounds);
            if (overlayRect.anchoredPosition != Vector2.zero)
                overlayRect.anchoredPosition = Vector2.zero;
            if (overlayRect.sizeDelta != contentSize)
                overlayRect.sizeDelta = contentSize;

            EnsureFogUnexploredSource();

            // 复用像素缓存：每次 GetPixels32 都会新建整张 Color32[]，移动端 GC 压力明显。
            if (fogPixels == null || fogPixels.Length != width * height)
            {
                fogPixels = new Color32[width * height];
                fogOverlayNeedsFullRefresh = true;
            }
            Color32[] pixels = fogPixels;
            Color32 unexploredBase = FogSystem.ArgbToColor(scenario.Variables.fogUnexploredColor);
            Color32 exploredBase = FogSystem.ArgbToColor(scenario.Variables.fogExploredColor);
            // map_parchment 缺失时 LoadParchmentTex 返回 blackTexture：只取黑色 RGB，保留剧本配置的 alpha。
            if (fogUnexploredSource == Texture2D.blackTexture)
            {
                unexploredBase.r = 0;
                unexploredBase.g = 0;
                unexploredBase.b = 0;
            }
            bool useSource = fogUnexploredSource != null
                && fogUnexploredSource != Texture2D.blackTexture
                && fogUnexploredSource.isReadable;

            // 配色 / 底图变更（剧本参数调整）时软遮罩位图可能完全没变，
            // 但雷达纹理必须整图按新配色重算，不能走脏矩形增量。
            int unexploredArgb = scenario.Variables.fogUnexploredColor;
            int exploredArgb = scenario.Variables.fogExploredColor;
            Texture2D parchmentUsed = useSource ? fogUnexploredSource : null;
            if (!fogOverlayStyleValid
                || fogOverlayUnexploredArgb != unexploredArgb
                || fogOverlayExploredArgb != exploredArgb
                || fogOverlayParchmentUsed != parchmentUsed)
                fogOverlayNeedsFullRefresh = true;

            // 优先复用 MapGrid 已经算好的软遮罩像素缓存，不再对纹理做第二次整图 GetPixels32。
            // 没有缓存（渲染层未就绪 / 尺寸不匹配）时才退回本地硬位图计算。
            Color32[] softPixels = MapRender.Instance != null ? MapRender.Instance.FogSoftPixels : null;
            if (softPixels == null || softPixels.Length != width * height)
                softPixels = null;

            // 决定重算 / 上传区域：只有软遮罩像素缓存就绪时才能按脏矩形增量刷新，
            // 首次创建、无缓存或刚重开迷雾时退回整图刷新。
            int minX = 0;
            int minY = 0;
            int maxX = width - 1;
            int maxY = height - 1;
            if (!fogOverlayNeedsFullRefresh && softPixels != null && MapRender.Instance != null)
            {
                if (!MapRender.Instance.TryGetFogSoftDirtyRect(out minX, out minY, out maxX, out maxY))
                {
                    // 软遮罩本身没有变化：雷达纹理已经是正确结果，不重复循环与上传。
                    fogOverlay.enabled = true;
                    return;
                }
                if (minX < 0) minX = 0;
                if (minY < 0) minY = 0;
                if (maxX >= width) maxX = width - 1;
                if (maxY >= height) maxY = height - 1;
                if (minX > maxX || minY > maxY)
                {
                    fogOverlay.enabled = true;
                    return;
                }
            }
            else
            {
                fogOverlayNeedsFullRefresh = true;
            }

            bool fullRefresh = fogOverlayNeedsFullRefresh;
            for (int px = minX; px <= maxX; px++)
            {
                for (int py = minY; py <= maxY; py++)
                {
                    int x = px;
                    int y = height - 1 - py;
                    int index = py * width + px;
                    float explored = softPixels != null
                        ? softPixels[index].r / 255f
                        : SoftBit(state.Explored, x, y, width, height);
                    float visible = softPixels != null
                        ? softPixels[index].g / 255f
                        : SoftBit(state.Visible, x, y, width, height);
                    // 与主地形一致：直接使用解析 alpha，不再做陡峭 smoothstep，
                    // 否则小地图上也会出现同样的间隔条纹。
                    // 两层 alpha：未探索层与黑雾层；当前可见格两层都为 0。
                    float unexploredAlpha = (unexploredBase.a / 255f) * (1f - explored);
                    float exploredAlpha = (exploredBase.a / 255f) * explored * (1f - visible);
                    float totalAlpha = unexploredAlpha + exploredAlpha;

                    if (totalAlpha < 0.004f)
                    {
                        pixels[index] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    Color32 firstColor = unexploredBase;
                    if (useSource)
                    {
                        // 运行时贴图常因压缩不可读；可读时才采样 map_parchment 做首层配色。
                        Color sampled = fogUnexploredSource.GetPixelBilinear(
                            (x + 0.5f) / width, (y + 0.5f) / height);
                        firstColor = Color32.Lerp(unexploredBase, (Color32)sampled, 0.85f);
                    }

                    Color32 finalColor = Color32.Lerp(firstColor, exploredBase, exploredAlpha / totalAlpha);
                    finalColor.a = (byte)(Mathf.Clamp01(totalAlpha) * 255f + 0.5f);
                    pixels[index] = finalColor;
                }
            }

            if (fullRefresh)
            {
                fogTexture.SetPixels32(pixels);
            }
            else
            {
                int dirtyW = maxX - minX + 1;
                int dirtyH = maxY - minY + 1;
                int patchLength = dirtyW * dirtyH;
                if (fogDirtyPatch == null || fogDirtyPatch.Length < patchLength)
                    fogDirtyPatch = new Color32[patchLength];
                Color32[] dirtyPatch = fogDirtyPatch;
                for (int py = minY; py <= maxY; py++)
                {
                    int src = py * width + minX;
                    int dst = (py - minY) * dirtyW;
                    System.Array.Copy(pixels, src, dirtyPatch, dst, dirtyW);
                }
                fogTexture.SetPixels32(minX, minY, dirtyW, dirtyH, dirtyPatch);
            }
            fogTexture.Apply(false, false);
            fogOverlayNeedsFullRefresh = false;
            fogOverlayUnexploredArgb = unexploredArgb;
            fogOverlayExploredArgb = exploredArgb;
            fogOverlayParchmentUsed = parchmentUsed;
            fogOverlayStyleValid = true;
            fogOverlay.enabled = true;
        }

        /// <summary>
        /// 雷达圆点也要遵守迷雾：城池按"已探索"显示（黑雾区保留），部队按"当前可见"显示。
        /// </summary>
        void RefreshFogNodes()
        {
            for (int i = 0; i < mapCityNodes.Count; i++)
                ApplyCityFog(mapCityNodes[i]);
            for (int i = 0; i < mapTroopNodes.Count; i++)
                ApplyTroopFog(mapTroopNodes[i]);
        }

        void ApplyCityFog(MapCityNodeData data)
        {
            if (data == null || data.@object == null)
                return;
            FogSystem fog = FogSystem.Instance;
            bool show = fog == null || !fog.IsActive || fog.State == null
                || (data.city != null && fog.State.IsExplored(data.city.x, data.city.y));
            data.@object.SetActive(show);
        }

        void ApplyTroopFog(MapTroopNodeData data, Cell cellOverride = null)
        {
            if (data == null || data.@object == null)
                return;
            FogSystem fog = FogSystem.Instance;
            Cell cell = cellOverride != null ? cellOverride : (data.troop != null ? data.troop.cell : null);
            bool show = fog == null || !fog.IsActive || fog.State == null
                || (cell != null && fog.State.IsVisible(cell.x, cell.y));
            data.@object.SetActive(show);
        }

        /// <summary>延迟加载一次首层迷雾底图；缺图时 LoadParchmentTex 返回 blackTexture，作为黑色兜底保留。</summary>
        void EnsureFogUnexploredSource()
        {
            if (fogUnexploredSourceChecked)
                return;
            fogUnexploredSourceChecked = true;

            Texture source = MapRender.LoadParchmentTex();
            fogUnexploredSource = source as Texture2D;
        }

        /// <summary>3x3 加权均值：中心 4、十字 2、斜角 1，得到用于边缘渐变的软位图值。</summary>
        static float SoftBit(System.Collections.BitArray bits, int x, int y, int width, int height)
        {
            if (bits == null)
                return 0f;

            float sum = 0f;
            float weightTotal = 0f;
            for (int dy = -1; dy <= 1; dy++)
            {
                int yy = y + dy;
                if (yy < 0 || yy >= height)
                    continue;
                for (int dx = -1; dx <= 1; dx++)
                {
                    int xx = x + dx;
                    if (xx < 0 || xx >= width)
                        continue;

                    float weight = dx == 0 && dy == 0 ? 4f : (dx == 0 || dy == 0 ? 2f : 1f);
                    if (bits[xx * height + yy])
                        sum += weight;
                    weightTotal += weight;
                }
            }
            return weightTotal > 0f ? sum / weightTotal : 0f;
        }

        void ClearCities()
        {
            for (int i = 0; i < mapTroopNodes.Count; i++)
                mapTroopNodesPool.Enqueue(mapTroopNodes[i]);
            mapTroopNodes.Clear();

            for (int i = 0; i < mapCityNodes.Count; i++)
            {
                MapCityNodeData nodeData = mapCityNodes[i];
                GameObject.Destroy(nodeData.@object);
            }
            mapCityNodes.Clear();
        }

        void OnScenarioInit(Scenario scenario)
        {
            ClearCities();
            InitCities();
            // 换剧本 / 换地图后软遮罩纹理与着色缓存都已重建，雷达必须整图重刷一次。
            fogOverlayNeedsFullRefresh = true;
            fogOverlayStyleValid = false;
            RefreshFogOverlay();
            RefreshFogNodes();
        }

        void OnCityFall(City city, Force lastForce, Troop troop)
        {
            RefreshCityNodes(city);
        }

        /// <summary>
        /// 据点换旗（非战斗易主）：劝降合并 / 事件改属 / 白城化。
        ///
        /// 原先只订阅了 OnCityFall，于是"没打仗就换旗"的路径（例如外交劝降
        /// 走 Force.SurrenderAllBuildings）数据层已经改完，小地图城市圆点
        /// 却仍旧停在旧势力色 —— 玩家会看到"这城明明投降了，地图上还是敌国色"。
        /// 颜色本身只在节点创建时写一次（见 MapCityNodeData 构造），必须显式重刷。
        /// </summary>
        /// <param name="city">换旗的据点</param>
        /// <param name="lastForce">换旗前势力，可为 null</param>
        /// <param name="force">换旗后势力，可为 null（无主）</param>
        void OnCityChangeForce(City city, Force lastForce, Force force)
        {
            RefreshCityNodes(city);
        }

        /// <summary>
        /// 重刷指定据点（含以它为母城的港关）在的小地图圆点颜色。
        /// </summary>
        /// <param name="city">据点</param>
        void RefreshCityNodes(City city)
        {
            if (city == null)
                return;
            for (int i = 0; i < mapCityNodes.Count; i++)
            {
                MapCityNodeData data = mapCityNodes[i];
                if (data.city == city || data.city.BelongCity == city)
                {
                    data.UpdateImage();
                }
            }
        }
        void OnTroopCreated(Troop troop, Scenario scenario)
        {
            MapTroopNodeData data;
            if (mapTroopNodesPool.Count > 0)
                data = mapTroopNodesPool.Dequeue();
            else
            {
                GameObject go = GameObject.Instantiate(troopObj, troopObj.transform.parent);
                go.SetActive(true);
                Image image = go.GetComponentInChildren<Image>(true);
                data = new MapTroopNodeData(image, go);
            }

            data.Init(troop);
            data.UpdateCell(troop.cell, mapBounds);
            mapTroopNodes.Add(data);
            ApplyTroopFog(data);
        }

        /// <summary>
        /// 部队更换所属势力(登庸带兵的武将等):小地图圆点颜色跟着换。
        /// 与城市节点的 OnCityFall -> UpdateImage 是同一套口径。
        /// </summary>
        /// <param name="troop">换旗的部队</param>
        /// <param name="lastForce">换旗前的势力,可为 null</param>
        /// <param name="force">换旗后的势力,可为 null</param>
        void OnTroopChangeForce(Troop troop, Force lastForce, Force force)
        {
            for (int i = 0; i < mapTroopNodes.Count; i++)
            {
                MapTroopNodeData data = mapTroopNodes[i];
                if (data.troop == troop)
                {
                    data.UpdateColor();
                    return;
                }
            }
        }

        void OnTroopClear(Troop troop, Scenario scenario)
        {
            for (int i = 0; i < mapTroopNodes.Count; i++)
            {
                MapTroopNodeData data = mapTroopNodes[i];
                if (data.troop == troop)
                {
                    mapTroopNodes.RemoveAt(i);
                    data.Clear();
                    mapTroopNodesPool.Enqueue(data);
                    return;
                }
            }
        }

        void OnTroopEnterCell(Troop troop, Cell destCell, Cell lastCell)
        {
            for (int i = 0; i < mapTroopNodes.Count; i++)
            {
                MapTroopNodeData data = mapTroopNodes[i];
                if (data.troop == troop)
                {
                    data.UpdateCell(destCell, mapBounds);
                    // OnTroopEnterCell 早于 Troop.cell 写入，必须用事件携带的目标格判断可见性，
                    // 否则敌军走进/走出视野时雷达圆点会按旧格错误显隐。
                    ApplyTroopFog(data, destCell);
                    return;
                }
            }
        }

        void InitCities()
        {
            Scenario.Cur.citySet.ForEach(city =>
            {
                if (city.IsCity())
                {
                    GameObject go = GameObject.Instantiate(cityObj, cityObj.transform.parent);
                    go.SetActive(true);
                    Image image = go.GetComponentInChildren<Image>(true);
                    mapCityNodes.Add(new MapCityNodeData(city, image, go).UpdateCell(mapBounds));
                }
                else
                {
                    GameObject go = GameObject.Instantiate(miniCityObj, miniCityObj.transform.parent);
                    go.SetActive(true);
                    Image image = go.GetComponentInChildren<Image>(true);
                    mapCityNodes.Add(new MapCityNodeData(city, image, go).UpdateCell(mapBounds));
                }
            });
        }

        public void OnClickMap()
        {
            if (GameSystemManager.Instance.CurrentCommand != null)
                return;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(mapValidBounds, Input.mousePosition, Game.Instance.UICamera, out Vector2 localPoint))
            {
                // 可点击范围取“有效点击框”与“等比地图内容区”的交集，避免非正方形地图留边处误点。
                Vector2 halfSize = mapValidBounds.sizeDelta / 2;
                Vector2 contentSize = CalcMapContentSize(mapBounds);
                float limitX = Mathf.Min(halfSize.x, contentSize.x * 0.5f);
                float limitY = Mathf.Min(halfSize.y, contentSize.y * 0.5f);
                if (localPoint.x > -limitX && localPoint.x < limitX && localPoint.y > -limitY && localPoint.y < limitY)
                {
                    Vector3 worldPos = MiniMapPos2WorldPos(localPoint);
                    MapRender.Instance.MoveCameraTo(worldPos);
                }
            }
        }

        public void OnSwitchPortShow()
        {
            for (int i = 0; i < mapCityNodes.Count; i++)
            {
                MapCityNodeData data = mapCityNodes[i];
                if (!data.city.IsCity())
                {
                    data.image.gameObject.SetActive(!data.image.gameObject.activeSelf);
                }
            }
        }

    }
}
