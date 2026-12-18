using Sango.Core.Player;
using Sango.Render;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

using Sango.Core;
namespace Sango.UI
{
    /// <summary>
    /// 跟随主镜头的局部雷达
    /// </summary>
    public partial class UIMiniMap : MonoBehaviour
    {
        abstract class MapNodeData
        {
            public GameObject @object;
            public Image image;
            protected RectTransform rectTransform;
            protected readonly Color tint;
            public readonly Vector3 baseScale;
            public MapNodeData(Image image, GameObject gameObject)
            {
                @object = gameObject;
                this.image = image;
                rectTransform = image.rectTransform;
                tint = image.color;
                baseScale = rectTransform.localScale;
                image.raycastTarget = false;
            }
        }

        class MapCityNodeData : MapNodeData
        {
            public City city;
            public MapCityNodeData(City city, Image image, GameObject gameObject) : base(image, gameObject)
            {
                this.city = city;
                Color c = city.BelongForce == null ? Color.white : city.BelongForce.mFlag.color;
                image.color = tint * c;
            }

            public MapCityNodeData UpdateCell(RectTransform mapBounds)
            {
                rectTransform.anchoredPosition = UIMiniMap.CellToMiniMapPos(city.x, city.y, mapBounds);
                return this;
            }

            public void UpdateImage()
            {
                Color c = city.BelongForce == null ? Color.white : city.BelongForce.mFlag.color;
                image.color = tint * c;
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
                image.color = tint * troop.BelongForce.mFlag.color;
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
                troop = null;
            }
        }


        public DrawLineComponent drawLine;
        public GameObject troopObj;
        public GameObject cityObj;
        public GameObject miniCityObj;
        public RectTransform mapBounds;

        /// <summary>雷达地图迷雾遮罩层：盖在底图之上、城池/部队圆点之下。</summary>
        [SerializeField] RawImage fogOverlay;
        Material fogMaterial;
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
            InitRadar();
            GameEvent.OnTroopEnterCell += OnTroopEnterCell;
            GameEvent.OnTroopCreated += OnTroopCreated;
            GameEvent.OnTroopClear += OnTroopClear;
            GameEvent.OnTroopChangeForce += OnTroopChangeForce;
            GameEvent.OnCityFall += OnCityFall;
            GameEvent.OnCityChangeForce += OnCityChangeForce;
            GameEvent.OnScenarioInit += OnScenarioInit;
            GameEvent.OnFogUpdated += OnFogUpdated;
            MapRender.Instance.onValueChanged += OnCameraValueChanged;
            InitFogOverlay();
            OnScenarioInit(Scenario.Cur);
        }

        static Vector2 CellToMiniMapPos(int x, int y, RectTransform bounds)
        {
            var map = Scenario.Cur.Map;
            return MiniMapProjection.Local(map.Coords2Position(x, y), bounds.sizeDelta, map.GridSize);
        }

        public void OnCameraValueChanged(MapCamera camera) => dirty = true;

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

            if (fogMaterial != null)
            {
                GameObject.Destroy(fogMaterial);
                fogMaterial = null;
            }
            if (fogTexture != null)
            {
                GameObject.Destroy(fogTexture);
                fogTexture = null;
            }
            fogPixels = null;
            fogDirtyPatch = null;
            fogOverlayNeedsFullRefresh = true;

            MapRender.Instance.onValueChanged -= OnCameraValueChanged;
            textures.Release();

        }

        // FogMask 在预制体中与底图共同拉伸到 Cells，运行时只绑定迷雾数据。
        void InitFogOverlay()
        {
            Shader shader = Shader.Find("Sango/UI/MinimapFog");
            if (shader != null && shader.isSupported)
            {
                fogMaterial = new Material(shader);
                fogOverlay.material = fogMaterial;
            }
            fogOverlay.texture = Texture2D.whiteTexture;
            fogOverlay.enabled = false;
        }

        /// <summary>迷雾状态变更时重刷雷达遮罩。</summary>
        void OnFogUpdated()
        {
            RefreshFogOverlay();
            RefreshFogNodes();
        }

        /// <summary>
        /// 优先使用全局软遮罩，缺少着色器时烘焙雷达纹理：未探索=羊皮纸，已探索无视野=黑雾，当前可见=全透明。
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

            if (fogMaterial != null)
            {
                fogOverlay.enabled = true;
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
            bool show = data.city != null && data.city.IsAlive &&
                (fog == null || !fog.IsActive || (fog.State != null && fog.State.IsExplored(data.city.x, data.city.y)));
            data.@object.SetActive(show);
        }

        void ApplyTroopFog(MapTroopNodeData data, Cell cellOverride = null)
        {
            if (data == null || data.@object == null)
                return;
            FogSystem fog = FogSystem.Instance;
            Cell cell = cellOverride != null ? cellOverride : (data.troop != null ? data.troop.cell : null);
            bool show = cell != null && (fog == null || !fog.IsActive ||
                (fog.State != null && fog.State.IsVisible(cell.x, cell.y)));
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
            {
                mapTroopNodes[i].Clear();
                mapTroopNodesPool.Enqueue(mapTroopNodes[i]);
            }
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
            if (scenario?.Map == null) return;
            ResetRadar(scenario);
            InitCities();
            for (int i = 0; i < scenario.troopsSet.Count; i++)
            {
                Troop troop = scenario.troopsSet[i];
                if (troop != null && troop.IsAlive) OnTroopCreated(troop, scenario);
            }
            // 换剧本 / 换地图后软遮罩纹理与着色缓存都已重建，雷达必须整图重刷一次。
            fogOverlayNeedsFullRefresh = true;
            fogOverlayStyleValid = false;
            fogUnexploredSourceChecked = false;
            fogUnexploredSource = null;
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
            for (int i = 0; i < mapTroopNodes.Count; ++i)
                if (mapTroopNodes[i].troop == troop) return;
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
            dirty = true;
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

        public void OnSwitchPortShow()
        {
            showPorts = !showPorts;
            dirty = true;
        }
    }
}
