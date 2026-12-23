using System.Collections.Generic;
using Sango.Core;
using Sango.MapGen;
using Unity.Collections;
using UnityEngine;

namespace Sango.Render
{
    /// <summary>
    /// 战略地图配色，地表与窗口共享。
    /// </summary>
    public enum StrategyViewMode { Faction, Diplomacy }

    /// <summary>
    /// 以左上角为原点的辖区面积加权中心。
    /// </summary>
    public struct ForceLabelInfo
    {
        public Force force;
        public float normU, normV;
        public int cellCount;
    }

    /// <summary>
    /// 战略地图图层：把「每格归属」烘焙成一张与地格信息掩图同尺寸的静态索引图，配合动态调色板着色。
    ///
    /// <para>
    /// 尺寸约定：贴图宽高 = <see cref="MapGrid"/> 的 bounds（也就是 GridMaskTexture 的尺寸），
    /// 一个地格严格对应一个像素，颜色由 CPU 端直接写入 <see cref="FactionMapTexture"/> 的原生内存并上传，
    /// 不再经过中间 Texture2D + RenderTexture + Graphics.CopyTexture 二次拷贝。
    /// </para>
    ///
    /// <para>
    /// 颜色规则：
    /// 1. 海（<see cref="TerrainIds.Sea"/> / <see cref="TerrainIds.FarSea"/> / <see cref="TerrainIds.DeepSea"/>）：
    ///    无论是否有归属城池，一律不参与势力着色，保持透明；
    /// 2. 川（<see cref="TerrainIds.Stream"/>）、河（<see cref="TerrainIds.River"/>）与其他非海地形按同一规则参与势力颜色处理：
    ///    有所属城池（<see cref="Cell.BelongCity"/> 非空）→ 所属势力的旗色；城池无势力时用白色兜底；
    /// 3. 无归属且可以通行（含无主河道）→ 白色兜底；
    /// 4. 无归属且不可通行（高山 / 绝壁 / 无主川等）→ 默认透明；只要紧邻已着色区域，就记录为边缘供着色器识别；
    /// 5. 地域边界（相邻两格属于不同城池辖区）→ 新路径按片元绘制，旧图保留单格边界。
    /// </para>
    ///
    /// <para>
    /// 性能优化设计：
    /// · 地形与城池辖区归属（areaId）在一局内静态不变，因此拓扑分类与地域边界在首帧预烘焙为按城池分桶的纹理索引列表；
    /// · 城池易主 / 换旗时仅打脏标记并记录受影响城池，合并同帧多次易主，Update / UI 访问时只局部重涂受影响城池桶；
    /// · 使用 odd-q 扁平邻居查表替代逐格立方体坐标构造，零堆分配完成拓扑构建。
    /// </para>
    /// </summary>
    public class MapStrategyMap : MapProperty
    {
        /// <summary>
        /// 格子分类：不参与着色（空地 / 海域 / 孤立不可行走地）
        /// </summary>
        const byte KindEmpty = 0;

        /// <summary>
        /// 格子分类：归属某城池的地格（含川 / 河，不含海）
        /// </summary>
        const byte KindCity = 1;

        /// <summary>
        /// 格子分类：无主但可通行的荒野地格
        /// </summary>
        const byte KindNeutral = 2;

        /// <summary>
        /// 格子分类：紧邻已着色陆地的不可行走边缘地格
        /// </summary>
        const byte KindEdge = 3;

        /// <summary>
        /// 格子分类：拓扑扫描第一遍暂存的不可行走候选格
        /// </summary>
        const byte KindImpassableCandidate = 4;

        /// <summary>
        /// odd-q 偶列六邻X偏移表（与 Sango.Hexagon.Hex.directions 顺序严格一致）
        /// </summary>
        static readonly int[] EvenDx = { 1, 1, 0, -1, -1, 0 };

        /// <summary>
        /// odd-q 偶列六邻Y偏移表
        /// </summary>
        static readonly int[] EvenDy = { 0, -1, -1, -1, 0, 1 };

        /// <summary>
        /// odd-q 奇列六邻X偏移表（与 Sango.Hexagon.Hex.directions 顺序严格一致）
        /// </summary>
        static readonly int[] OddDx = { 1, 1, 0, -1, -1, 0 };

        /// <summary>
        /// odd-q 奇列六邻Y偏移表
        /// </summary>
        static readonly int[] OddDy = { 1, 0, -1, 0, 1, 1 };

        /// <summary>
        /// 偶列单向边界判定（仅检查 y &lt; ny || (y == ny &amp;&amp; x &lt; nx) 的 2 个方向）
        /// </summary>
        static readonly int[] BorderEvenDx = { 1, 0 };

        /// <summary>
        /// 偶列单向边界判定 Y 偏移
        /// </summary>
        static readonly int[] BorderEvenDy = { 0, 1 };

        /// <summary>
        /// 奇列单向边界判定（仅检查 y &lt; ny || (y == ny &amp;&amp; x &lt; nx) 的 4 个方向）
        /// </summary>
        static readonly int[] BorderOddDx = { 1, 1, -1, 0 };

        /// <summary>
        /// 奇列单向边界判定 Y 偏移
        /// </summary>
        static readonly int[] BorderOddDy = { 1, 0, 1, 1 };

        /// <summary>
        /// 单个城池辖区的像素桶缓存：把该城池下辖格拆分为「内部格」与「地域边界格」，
        /// 以便在城池易主或切换地域边界开关时只改写对应像素，无需全图重算。
        /// </summary>
        sealed class CityBucket
        {
            /// <summary>
            /// 对应的城池 / 港关据点
            /// </summary>
            public City city;
            // 槽号只在拓扑重建时变化，归属与外交标志随调色板更新。
            public ushort slotId;
            public Force owner;
            public byte flag;
            public float sumCol, sumRow;
            public int totalCellCount;

            /// <summary>
            /// 辖区内部格对应的纹理一维像素下标
            /// </summary>
            public readonly List<int> interiorTexIndices = new List<int>();

            /// <summary>
            /// 辖区地域边界格对应的纹理一维像素下标
            /// </summary>
            public readonly List<int> borderTexIndices = new List<int>();

            /// <summary>
            /// 上一次实际写入贴图的势力颜色（用于跳过颜色未变的无效写入）
            /// </summary>
            public Color32 lastAppliedColor;

            /// <summary>
            /// 是否已写入过颜色
            /// </summary>
            public bool hasAppliedColor;

            /// <summary>
            /// 重置桶内容以供对象池复用
            /// </summary>
            public void Reset()
            {
                city = null;
                owner = null;
                sumCol = sumRow = totalCellCount = 0;
                interiorTexIndices.Clear();
                borderTexIndices.Clear();
                lastAppliedColor = default;
                hasAppliedColor = false;
            }
        }

        /// <summary>
        /// 生成的势力归属贴图（shader 中通过全局纹理 _FactionMap 使用）
        /// </summary>
        public Texture2D FactionMapTexture { get; private set; }

        /// <summary>
        /// 兼容旧调用方的只读属性别名，指向 <see cref="FactionMapTexture"/>
        /// </summary>
        public Texture FactionMapRT => FactionMapTexture;

        /// <summary>
        /// 整体不透明度（0~1），用于把战略图层压在地形之上
        /// </summary>
        public float opacity = 1f;

        /// <summary>
        /// 是否绘制地域边界（相邻格属于不同城池辖区，整格纯黑），默认开启
        /// </summary>
        public bool showAreaBorder = true;

        /// <summary>
        /// 边界格颜色，默认纯黑
        /// </summary>
        public Color32 borderColor = new Color32(0, 0, 0, 255);

        /// <summary>
        /// 无势力但可通行地格的兜底色，默认白色
        /// </summary>
        public Color32 neutralColor = new Color32(255, 255, 255, 255);

        /// <summary>
        /// 旧字段保留以维持外部序列化 / 接口兼容；
        /// 当前海域不填充势力色，川 / 河直接按势力归属与通行性参与着色，本字段不再单独使用。
        /// </summary>
        public Color32 waterColor = new Color32(0, 0, 0, 255);

        /// <summary>
        /// 当前是否可见
        /// </summary>
        bool _visible;

        /// <summary>
        /// 是否存在待同步的贴图更新（城池易主、切开关、切换剧本等）
        /// </summary>
        bool _dirty = true;

        /// <summary>
        /// 地形与辖区拓扑缓存是否过期（首次构建、换剧本、地图尺寸变化时置 true）
        /// </summary>
        bool _topologyDirty = true;

        /// <summary>
        /// 是否需要整张贴图按静态拓扑全量重涂（首次构建或换图时置 true）
        /// </summary>
        bool _fullRepaintNeeded = true;

        /// <summary>
        /// 地域边界开关是否发生变化（仅需重涂边界像素）
        /// </summary>
        bool _borderDirty;

        /// <summary>
        /// 新建贴图后是否需要执行一次全量清零
        /// </summary>
        bool _textureNeedsClear = true;

        /// <summary>
        /// 当前贴图宽度（像素 = 地格列数）
        /// </summary>
        int _texWidth;

        /// <summary>
        /// 当前贴图高度（像素 = 地格行数）
        /// </summary>
        int _texHeight;

        /// <summary>
        /// 拓扑缓存对应的剧本实例（用于检测未走事件的重载）
        /// </summary>
        Scenario _cachedScenario;

        /// <summary>
        /// 拓扑缓存对应的逻辑地图实例
        /// </summary>
        Sango.Core.Map _cachedMap;

        /// <summary>
        /// 逐格静态分类缓存（下标 = x * cellsY + y）
        /// </summary>
        byte[] _cellKind;

        /// <summary>
        /// 逐格归属城池缓存（仅 KindCity 有效，下标 = x * cellsY + y）
        /// </summary>
        City[] _cellCities;

        /// <summary>
        /// 无主可通行地格的纹理像素下标列表
        /// </summary>
        readonly List<int> _neutralTexIndices = new List<int>();

        /// <summary>
        /// 紧邻着色区的不可行走边缘格纹理像素下标列表
        /// </summary>
        readonly List<int> _edgeTexIndices = new List<int>();

        /// <summary>
        /// 所有有领地的城池桶列表（便于顺序遍历）
        /// </summary>
        readonly List<CityBucket> _cityBucketList = new List<CityBucket>();

        /// <summary>
        /// 城池到像素桶的映射表（供增量刷色 O(1) 查找）
        /// </summary>
        readonly Dictionary<City, CityBucket> _cityBuckets = new Dictionary<City, CityBucket>();

        /// <summary>
        /// 城池桶对象池，避免换图 / 重建拓扑时的堆分配
        /// </summary>
        readonly Stack<CityBucket> _bucketPool = new Stack<CityBucket>();

        /// <summary>
        /// 待增量重涂的脏城池集合
        /// </summary>
        readonly HashSet<City> _dirtyCities = new HashSet<City>();

        /// <summary>
        /// 静态辖区索引和两行动态调色板均使用线性纹理，防止 sRGB 解码改变编号。
        /// </summary>
        public Texture2D FactionIdTexture { get; private set; }
        /// <summary>
        /// 第一行存放颜色，第二行存放无损势力键和外交分类。
        /// </summary>
        public Texture2D FactionPaletteTexture { get; private set; }
        /// <summary>
        /// 当前地表和窗口共同使用的着色视角。
        /// </summary>
        public StrategyViewMode viewMode { get; private set; } = StrategyViewMode.Faction;
        /// <summary>
        /// 普通视角是否根据镜头距离调节透明度。
        /// </summary>
        public bool enableZoomFade = true;
        /// <summary>
        /// 镜头距离小于此值时保持近景透明度。
        /// </summary>
        public float nearFadeDistance = 280f;
        /// <summary>
        /// 镜头距离大于此值时保持远景透明度。
        /// </summary>
        public float farFadeDistance = 850f;
        /// <summary>
        /// 近景优先保留地貌、部队等战术信息。
        /// </summary>
        public float nearOpacityScale = 0.22f;
        /// <summary>
        /// 远景加强大范围领地的辨识度。
        /// </summary>
        public float farOpacityScale = 0.72f;
        /// <summary>
        /// 顶视图独立于视距的透明度系数。
        /// </summary>
        public float topViewOpacityScale = 0.88f;

        /// <summary>
        /// 窗口与地表可能在不同帧消费脏标记，通过版本号同步据点颜色。
        /// </summary>
        public int Revision { get; private set; }
        /// <summary>
        /// 缓存实际提交的值，使缓慢缩放造成的微小变化能够逐帧累计。
        /// </summary>
        float _lastAppliedAlpha = -1f;
        /// <summary>
        /// 非缩放时间轴上的攻陷起点，负值表示没有活动波纹。
        /// </summary>
        float _captureStart = -1f;
        /// <summary>
        /// 分量依次为纹理中心、归一化波前半径和剩余强度。
        /// </summary>
        Vector4 _capture;
        /// <summary>
        /// 本次调色板刷新所使用的外交观察者，普通模式置空。
        /// </summary>
        Force _player;
        /// <summary>
        /// 旗色与关系到期轮询的最早时间，两个视图共用。
        /// </summary>
        float _nextCheck;
        readonly Dictionary<Force, ushort> _keys = new Dictionary<Force, ushort>();
        readonly List<ForceLabelInfo> _labels = new List<ForceLabelInfo>();
        /// <summary>
        /// 仅拓扑或辖区归属变化时重新计算标签位置。
        /// </summary>
        bool _labelsDirty = true;

        /// <summary>
        /// 按剧本内的对象分配非零键，避免长编号截断后多个势力共享边界。
        /// </summary>
        public ushort GetForceKey(Force force)
        {
            if (force == null) return 0;
            if (!_keys.TryGetValue(force, out ushort key))
            {
                key = checked((ushort)(_keys.Count + 1));
                _keys.Add(force, key);
            }
            return key;
        }

        /// <summary>
        /// 悬停与索引图共用同一份过滤结果，水域即使挂有城池也不会命中。
        /// </summary>
        public Force ForceAt(int col, int row)
        {
            if ((uint)col >= _texWidth || (uint)row >= _texHeight) return null;
            City city = _cellCities[col * _texHeight + row];
            return city != null && city.IsAlive ? city.BelongForce : null;
        }

        /// <summary>
        /// 只在归属变化后合并各桶的矩，奇数列半格已经计入行坐标。
        /// </summary>
        public IReadOnlyList<ForceLabelInfo> GetForceLabels()
        {
            RefreshIfNeeded();
            if (!_labelsDirty) return _labels;
            _labelsDirty = false;
            _labels.Clear();
            var indices = new Dictionary<Force, int>();
            foreach (var b in _cityBucketList)
            {
                Force f = b.city.IsAlive ? b.city.BelongForce : null;
                if (f == null || !f.IsAlive) continue;
                if (!indices.TryGetValue(f, out int index))
                {
                    indices.Add(f, index = _labels.Count);
                    _labels.Add(new ForceLabelInfo { force = f });
                }
                var info = _labels[index];
                info.normU += b.sumCol;
                info.normV += b.sumRow;
                info.cellCount += b.totalCellCount;
                _labels[index] = info;
            }
            // 只遍历势力列表做归一化，不扫描地格。
            for (int i = 0; i < _labels.Count; i++)
            {
                var item = _labels[i];
                item.normU = Mathf.Clamp01(item.normU / item.cellCount / _texWidth);
                item.normV = Mathf.Clamp01(item.normV / item.cellCount / _texHeight);
                _labels[i] = item;
            }
            return _labels;
        }

        /// <summary>
        /// 顶视图优先。开关和归零必须立即生效，避免残留极低透明度的采样。
        /// </summary>
        void UpdateEffectiveAlpha(bool force = false)
        {
            float blend = map?.mapTopView?.Blend ?? 0;
            float scale = _visible ? 1 : 0;
            if (_visible && enableZoomFade && map?.mapCamera != null)
            {
                float t = Mathf.InverseLerp(nearFadeDistance, farFadeDistance, map.mapCamera.cur_distance);
                scale = Mathf.SmoothStep(nearOpacityScale, farOpacityScale, t);
            }
            float alpha = _topologyDirty ? 0 : opacity * Mathf.Lerp(scale, topViewOpacityScale, blend);
            alpha = Mathf.Clamp01(alpha);
            if (force || Mathf.Abs(_lastAppliedAlpha - alpha) > 0.002f || (alpha == 0) != (_lastAppliedAlpha == 0))
                Shader.SetGlobalFloat("_FactionMapAlpha", _lastAppliedAlpha = alpha);
        }

        /// <summary>
        /// 视图变化只使动态颜色失效，保留辖区、质心及势力键。
        /// </summary>
        public void SetViewMode(StrategyViewMode mode)
        {
            if (viewMode == mode) return;
            viewMode = mode;
            _fullRepaintNeeded = _dirty = true;
            Rebuild();
        }

        /// <summary>
        /// 优先采用当前行动玩家，AI 行动期间使用首个存活玩家。
        /// </summary>
        internal static Force FindPlayer(Scenario scenario)
        {
            if (scenario.CurRunForce?.IsPlayer == true) return scenario.CurRunForce;
            for (int i = 0; i < scenario.forceSet.Count; i++)
            {
                Force f = scenario.forceSet[i];
                if (f != null && f.IsAlive && f.IsPlayer) return f;
            }
            return null;
        }

        /// <summary>
        /// 外交到期也可能没有主动操作事件，低频比较标记和旗色，仅重绘变化的桶。
        /// </summary>
        void CheckColors()
        {
            if (_topologyDirty || Scenario.Cur == null || Time.unscaledTime < _nextCheck) return;
            if (_cachedScenario != Scenario.Cur || _cachedMap != Scenario.Cur.Map ||
                map.mapGrid == null || _texWidth != map.mapGrid.bounds.x || _texHeight != map.mapGrid.bounds.y)
            {
                MarkDirty();
                return;
            }
            _nextCheck = Time.unscaledTime + 0.4f;
            _player = viewMode == StrategyViewMode.Diplomacy ? FindPlayer(Scenario.Cur) : null;
            foreach (var b in _cityBucketList)
            {
                Force f = b.city.IsAlive ? b.city.BelongForce : null;
                Color32 color = DisplayColor(f, out byte flag);
                if (b.owner != f || b.flag != flag || !ColorEquals(color, b.lastAppliedColor))
                {
                    if (b.owner != f) _labelsDirty = true;
                    _dirtyCities.Add(b.city);
                    _dirty = true;
                }
            }
        }

        /// <summary>
        /// 无玩家的观察模式保留旗色。未建交的第三方使用低饱和灰色。
        /// </summary>
        internal Color32 DisplayColor(Force f, out byte flag)
        {
            flag = 0;
            if (f == null) return neutralColor;
            if (_player == null) return GetForceColor(f);
            if (f == _player) flag = 1;
            else if (_player.IsAlliance(f)) flag = 2;
            else if (_player.IsTruce(f)) flag = 3;
            else if (_player.IsEnemy(f)) flag = 4;
            return RelationColor(flag);
        }

        // 地表调色板、战略标记和图例共用同一组外交分类。
        internal static Color32 RelationColor(byte flag)
        {
            switch (flag)
            {
                case 1: return new Color32(36, 225, 148, 255);
                case 2: return new Color32(60, 174, 255, 255);
                case 3: return new Color32(188, 185, 255, 255);
                case 4: return new Color32(246, 60, 66, 255);
                default: return new Color32(191, 195, 198, 255);
            }
        }

        /// <summary>
        /// 颜色即使相同也要写第二行的势力键，否则同色势力之间的国界会消失。
        /// </summary>
        Color32 WriteSlot(CityBucket b)
        {
            b.owner = b.city.IsAlive ? b.city.BelongForce : null;
            Color32 color = DisplayColor(b.owner, out b.flag);
            ushort key = GetForceKey(b.owner);
            var pixels = FactionPaletteTexture.GetRawTextureData<Color32>();
            pixels[b.slotId] = new Color32(color.r, color.g, color.b, (byte)(key == 0 ? 0 : 255));
            pixels[b.slotId + FactionPaletteTexture.width] = new Color32((byte)key, (byte)(key >> 8), b.flag, 255);
            return color;
        }

        /// <summary>
        /// 数据图不能使用双线性过滤、颜色空间转换或多级渐远纹理。
        /// </summary>
        static Texture2D DataTexture(int w, int h, string label)
        {
            return new Texture2D(w, h, TextureFormat.RGBA32, false, true)
            {
                name = label, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
        }

        /// <summary>
        /// 复用分类得到的纹理下标，仅在构建拓扑时上传一次，之后释放索引图 CPU 副本。
        /// </summary>
        void UploadTopology(int w, int h)
        {
            if (FactionIdTexture != null) UnityEngine.Object.Destroy(FactionIdTexture);
            if (FactionPaletteTexture != null) UnityEngine.Object.Destroy(FactionPaletteTexture);
            FactionIdTexture = DataTexture(w, h, "FactionIdMap");
            var ids = FactionIdTexture.GetRawTextureData<Color32>();
            for (int i = 0; i < ids.Length; ++i) ids[i] = default;
            PaintIndices(ids, _neutralTexIndices, new Color32(0, 0, 64, 255));
            PaintIndices(ids, _edgeTexIndices, new Color32(0, 0, 128, 255));
            foreach (var b in _cityBucketList)
            {
                Color32 id = new Color32((byte)b.slotId, (byte)(b.slotId >> 8), 255, 255);
                PaintIndices(ids, b.interiorTexIndices, id);
                PaintIndices(ids, b.borderTexIndices, id);
            }
            FactionIdTexture.Apply(false, true);
            int width = Mathf.NextPowerOfTwo(Mathf.Max(16, _cityBucketList.Count + 2));
            FactionPaletteTexture = DataTexture(width, 2, "FactionPalette");
            FactionPaletteTexture.SetPixel(0, 0, new Color(1, 1, 1, 0));
            FactionPaletteTexture.SetPixel(0, 1, Color.black);
            Shader.SetGlobalTexture("_FactionIdMap", FactionIdTexture);
            Shader.SetGlobalTexture("_FactionPalette", FactionPaletteTexture);
            Shader.SetGlobalFloat("_FactionPaletteWidth", width);
            Shader.SetGlobalVector("_FactionMapSize", new Vector4(w, h, 1f / w, 1f / h));
        }

        /// <summary>
        /// 构造战略地图图层
        /// </summary>
        /// <param name="map">所属的地图渲染对象</param>
        public MapStrategyMap(MapRender map) : base(map)
        {
        }

        /// <summary>
        /// 初始化：注册归属变化事件，并保证 shader 侧处于关闭状态
        /// </summary>
        public override void Init()
        {
            base.Init();
            // 先退订再订阅：GameEvent 是静态总线，重复 Init 不能把同一回调挂两次
            GameEvent.OnCityFall -= OnCityFall;
            GameEvent.OnCityFall += OnCityFall;
            // 非战斗易主（劝降合并 / 事件改属 / 白城化）不会派 OnCityFall，
            // 必须另挂换旗事件，否则势力归属贴图会一直停在旧颜色
            GameEvent.OnCityChangeForce -= OnCityChangeForce;
            GameEvent.OnCityChangeForce += OnCityChangeForce;
            GameEvent.OnScenarioInit -= OnScenarioInit;
            GameEvent.OnScenarioInit += OnScenarioInit;
            Shader.SetGlobalFloat("_FactionMapAlpha", _lastAppliedAlpha = 0f);
        }

        /// <summary>
        /// 清理：退订事件并释放贴图与拓扑缓存资源
        /// </summary>
        public override void Clear()
        {
            base.Clear();
            GameEvent.OnCityFall -= OnCityFall;
            GameEvent.OnCityChangeForce -= OnCityChangeForce;
            GameEvent.OnScenarioInit -= OnScenarioInit;
            ReleaseTexture();
            ClearTopologyCache();
            _dirty = true;
            _topologyDirty = true;
            _fullRepaintNeeded = true;
            _borderDirty = false;
            _textureNeedsClear = true;
            _dirtyCities.Clear();
            Shader.SetGlobalTexture("_FactionMap", null);
            Shader.SetGlobalFloat("_FactionMapAlpha", _lastAppliedAlpha = 0f);
            _visible = false;
        }

        /// <summary>
        /// 每帧更新：只在可见且脏时执行一次重建，把同帧连续易主合并为单次更新
        /// </summary>
        public override void Update()
        {
            // 未打开战略图时不查询外交关系，窗口调用 RefreshIfNeeded 补齐。
            bool active = _visible || (map?.mapTopView?.Blend ?? 0) > 0;
            if (active) CheckColors();
            // 使用非缩放时间，暂停和加速不会改变波纹寿命。
            if (_captureStart >= 0f)
            {
                float t = Mathf.Clamp01((Time.unscaledTime - _captureStart) / 0.6f);
                _capture.z = t * 0.085f;
                _capture.w = 1f - t;
                Shader.SetGlobalVector("_FactionCaptureInfo", _capture);
                if (t >= 1f) _captureStart = -1f;
            }
            UpdateEffectiveAlpha();
            if (active && _dirty)
                Rebuild();
        }

        /// <summary>
        /// 预览在关闭三维叠加时也需要独立更新视角和外交状态。
        /// </summary>
        public void RefreshIfNeeded()
        {
            CheckColors();
            if (_dirty) Rebuild();
        }

        /// <summary>
        /// 显示 / 隐藏战略地图图层
        /// </summary>
        /// <param name="visible">是否显示</param>
        public void SetVisible(bool visible)
        {
            bool changed = _visible != visible;
            _visible = visible;
            if (visible) CheckColors();
            // 切为可见时同步确保贴图就绪，避免出现一帧空白闪烁
            if (visible && _dirty)
                Rebuild();
            UpdateEffectiveAlpha(changed);
        }

        /// <summary>
        /// 当前是否显示战略地图
        /// </summary>
        public bool IsVisible => _visible;

        /// <summary>
        /// 归属贴图是否需要刷新（城池易主等变化后为 true，UI 预览可据此驱动刷新）
        /// </summary>
        public bool IsDirty => _dirty;

        /// <summary>
        /// 当前贴图的宽高比（宽 / 高），未生成贴图时返回 1
        /// </summary>
        public float Aspect => FactionMapTexture != null && FactionMapTexture.height > 0
            ? (float)FactionMapTexture.width / FactionMapTexture.height
            : 1f;

        /// <summary>
        /// 设置整体不透明度
        /// </summary>
        /// <param name="value">0~1</param>
        public void SetOpacity(float value)
        {
            opacity = Mathf.Clamp01(value);
            UpdateEffectiveAlpha();
        }

        /// <summary>
        /// 开关地域边界（城池辖区界线；可见时仅重涂边界格并立即生效）
        /// </summary>
        /// <param name="show">是否显示</param>
        public void SetAreaBorderVisible(bool show)
        {
            if (showAreaBorder == show)
                return;
            showAreaBorder = show;
            Shader.SetGlobalFloat("_FactionShowAreaBorder", show ? 1f : 0f);
            _borderDirty = true;
            _dirty = true;
            if (_visible)
                Rebuild();
        }

        /// <summary>
        /// 打全量脏标记：地形或剧本整体变化时调用，延迟到下一帧 Update 或窗口打开时再重建，
        /// 避免同帧多次触发导致重复全图扫描。
        /// </summary>
        public void MarkDirty()
        {
            _topologyDirty = true;
            _fullRepaintNeeded = true;
            _dirty = true;
        }

        /// <summary>
        /// 标记单个据点颜色过期：供城池易主 / 换旗使用，延迟到同帧末（Update）或界面主动刷新时
        /// 仅局部重绘该城池及其附属港关的像素桶。
        /// </summary>
        /// <param name="city">发生势力变化的城池或据点</param>
        void MarkCityDirty(City city)
        {
            _dirty = true;

            _labelsDirty = true;
            // 尚未完成首轮全量拓扑时无需入队，等待首次 Rebuild 一次绘完
            if (_topologyDirty || _fullRepaintNeeded)
                return;

            if (city == null)
            {
                _fullRepaintNeeded = true;
                return;
            }

            _dirtyCities.Add(city);

            // 若母城易主而附属港关也挂了同一势力或跟随变化，把 BelongCity 指向该城池的据点一并纳入脏集
            for (int i = 0; i < _cityBucketList.Count; ++i)
            {
                City candidate = _cityBucketList[i].city;
                if (candidate != null && ReferenceEquals(candidate.BelongCity, city))
                    _dirtyCities.Add(candidate);
            }
        }

        /// <summary>
        /// 城池易主：仅把受影响城池标脏，合并同帧多次易主
        /// </summary>
        void OnCityFall(City city, Force lastForce, Troop troop)
        {
            MarkCityDirty(city);
            if (city == null || _texWidth == 0) return;
            _captureStart = Time.unscaledTime;
            _capture = new Vector4((city.x + 0.5f) / _texWidth, 1f - (city.y + 0.5f) / _texHeight, 0, 1);
            Shader.SetGlobalColor("_FactionCaptureColor", GetForceColor(lastForce));
        }

        /// <summary>
        /// 据点换旗（非战斗易主）：劝降合并 / 事件改属 / 白城化。
        /// 同样只标脏该据点，不直接同步触发整图重算。
        /// </summary>
        void OnCityChangeForce(City city, Force lastForce, Force force)
        {
            MarkCityDirty(city);
        }

        /// <summary>
        /// 切换 / 初始化剧本：整张图拓扑与着色都需要重来
        /// </summary>
        void OnScenarioInit(Scenario scenario)
        {
            _captureStart = -1f;
            Shader.SetGlobalVector("_FactionCaptureInfo", Vector4.zero);
            MarkDirty();
        }

        /// <summary>
        /// 判断地形是否为需要排除势力填充的海域地形。
        /// 仅排除海（Sea=9）、远海（FarSea=21）、深海（DeepSea=22）；
        /// 川（Stream=7）与河（River=8）正常参与势力颜色与边界处理。
        /// </summary>
        /// <param name="terrainType">地格地形类型</param>
        /// <returns>是否应跳过势力色与边界填充</returns>
        static bool IsExcludedSeaTerrain(TerrainType terrainType)
        {
            if (terrainType == null)
                return false;

            int id = terrainType.Id;
            return id == TerrainIds.Sea
                || id == TerrainIds.FarSea
                || id == TerrainIds.DeepSea;
        }

        /// <summary>
        /// 重建或增量更新势力归属贴图。
        /// 首次构建 / 换图时预烘焙静态拓扑并全量写入；后续城池易主 / 切换境界线仅增量改写受影响像素并 Apply。
        /// </summary>
        public void Rebuild()
        {
            _dirty = false;

            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.Map == null || map == null || map.mapGrid == null)
            {
                // 没有剧本（例如地图编辑器场景）时不做任何着色，保持地形原貌。
                // 保持脏标记，等剧本数据就绪后由下一帧自动补一次重建。
                _dirty = true;
                _topologyDirty = true;
                Shader.SetGlobalTexture("_FactionMap", null);
                Shader.SetGlobalFloat("_FactionMapAlpha", _lastAppliedAlpha = 0f);
                return;
            }

            // 贴图尺寸与地格信息掩图（GridMaskTexture）保持一致：一格一像素
            int cellsX = map.mapGrid.bounds.x;
            int cellsY = map.mapGrid.bounds.y;
            if (cellsX <= 0 || cellsY <= 0)
            {
                MarkDirty();
                UpdateEffectiveAlpha();
                return;
            }

            EnsureTexture(cellsX, cellsY);

            // 检测是否需要重新烘焙地图静态拓扑（首帧、换剧本、地图对象替换或尺寸改变）
            bool needTopologyRebuild = _topologyDirty
                || !ReferenceEquals(scenario, _cachedScenario)
                || !ReferenceEquals(scenario.Map, _cachedMap);

            if (needTopologyRebuild)
            {
                BuildTopology(scenario, cellsX, cellsY);
                _fullRepaintNeeded = true;
            }

            // 直接获取 Texture2D 底层像素视图写入，避免 Color32[] 拷贝与 Graphics.CopyTexture
            NativeArray<Color32> raw = FactionMapTexture.GetRawTextureData<Color32>();
            bool uploaded = false;
            bool paletteDirty = _fullRepaintNeeded || _dirtyCities.Count != 0;
            _player = viewMode == StrategyViewMode.Diplomacy ? FindPlayer(scenario) : null;

            if (_fullRepaintNeeded)
            {
                if (_textureNeedsClear)
                {
                    for (int i = 0; i < raw.Length; ++i)
                        raw[i] = default;
                    _textureNeedsClear = false;
                }

                // 无主可通行地格
                Color32 neutral = neutralColor;
                for (int i = 0; i < _neutralTexIndices.Count; ++i)
                    raw[_neutralTexIndices[i]] = neutral;

                // 山地边缘保留清空后的透明像素，避免旧材质出现黑块。
                // 全部城池桶（内部格 + 地域边界格）
                int totalCityBorderCells = 0;
                for (int i = 0; i < _cityBucketList.Count; ++i)
                {
                    CityBucket bucket = _cityBucketList[i];
                    Color32 cityColor = WriteSlot(bucket);
                    PaintIndices(raw, bucket.interiorTexIndices, cityColor);

                    Color32 borderCellColor = showAreaBorder ? borderColor : cityColor;
                    PaintIndices(raw, bucket.borderTexIndices, borderCellColor);
                    totalCityBorderCells += bucket.borderTexIndices.Count;

                    bucket.lastAppliedColor = cityColor;
                    bucket.hasAppliedColor = true;
                }

                _fullRepaintNeeded = false;
                _borderDirty = false;
                _dirtyCities.Clear();
                uploaded = true;

                if (needTopologyRebuild)
                {
                    Log.Info($"战略地图拓扑烘焙完成: 尺寸={cellsX}x{cellsY}, 城池桶={_cityBucketList.Count}, 荒野格={_neutralTexIndices.Count}, 边缘格={_edgeTexIndices.Count}, 地域边界格={totalCityBorderCells}");
                }
            }
            else
            {
                // 仅地域边界开关变化：只重涂每个城池桶的边界像素
                if (_borderDirty)
                {
                    for (int i = 0; i < _cityBucketList.Count; ++i)
                    {
                        CityBucket bucket = _cityBucketList[i];
                        if (bucket.borderTexIndices.Count == 0)
                            continue;

                        Color32 cityColor = bucket.lastAppliedColor;
                        Color32 borderCellColor = showAreaBorder ? borderColor : cityColor;
                        PaintIndices(raw, bucket.borderTexIndices, borderCellColor);
                        bucket.lastAppliedColor = cityColor;
                        bucket.hasAppliedColor = true;
                        uploaded = true;
                    }
                    _borderDirty = false;
                }

                // 仅城池易主 / 换旗：只更新脏城池所属像素桶
                if (_dirtyCities.Count > 0)
                {
                    foreach (City dirtyCity in _dirtyCities)
                    {
                        if (dirtyCity == null || !_cityBuckets.TryGetValue(dirtyCity, out CityBucket bucket))
                            continue;

                        Color32 newColor = WriteSlot(bucket);
                        // 若颜色未实际发生变化则跳过写入与 GPU 上传
                        if (bucket.hasAppliedColor && ColorEquals(bucket.lastAppliedColor, newColor))
                            continue;

                        PaintIndices(raw, bucket.interiorTexIndices, newColor);
                        if (!showAreaBorder)
                            PaintIndices(raw, bucket.borderTexIndices, newColor);

                        bucket.lastAppliedColor = newColor;
                        bucket.hasAppliedColor = true;
                        uploaded = true;
                    }
                    _dirtyCities.Clear();
                }
            }

            if (uploaded)
                FactionMapTexture.Apply(false, false);

            Shader.SetGlobalTexture("_FactionMap", FactionMapTexture);
            if (paletteDirty) FactionPaletteTexture.Apply(false, false);
            Shader.SetGlobalFloat("_FactionShowAreaBorder", showAreaBorder ? 1f : 0f);
            Revision++;
            UpdateEffectiveAlpha();
        }

        /// <summary>
        /// 预烘焙整张地图的静态拓扑与城池像素桶：
        /// 1. 排除海 / 远海 / 深海地形（无论是否带有归属城池），保留川 / 河参与势力着色；
        /// 2. 识别无主荒野格与贴近着色区域的不可通行边缘格；
        /// 3. 按城池辖区划分内部格与地域边界格，将逻辑坐标直接换算为纹理一维像素下标存桶。
        /// </summary>
        void BuildTopology(Scenario scenario, int cellsX, int cellsY)
        {
            int cellCount = cellsX * cellsY;
            EnsureTopologyBuffers(cellCount);
            ClearTopologyCache();

            Sango.Core.Map gameMap = scenario.Map;

            // ---------- 第一遍：单次遍历地格，完成海域排除与基础分类 ----------
            for (int x = 0; x < cellsX; ++x)
            {
                int colOffset = x * cellsY;
                for (int y = 0; y < cellsY; ++y)
                {
                    int idx = colOffset + y;
                    Cell cell = gameMap.GetCell(x, y);
                    if (cell == null || cell.TerrainType == null)
                    {
                        _cellKind[idx] = KindEmpty;
                        continue;
                    }

                    // 海 / 远海 / 深海无论有无 BelongCity 一律不填充势力色；川 / 河继续参与势力着色
                    if (IsExcludedSeaTerrain(cell.TerrainType))
                    {
                        _cellKind[idx] = KindEmpty;
                        continue;
                    }

                    City city = cell.BelongCity;
                    if (city != null)
                    {
                        _cellKind[idx] = KindCity;
                        _cellCities[idx] = city;
                        continue;
                    }

                    if (cell.TerrainType.moveable)
                        _cellKind[idx] = KindNeutral;
                    else
                        _cellKind[idx] = KindImpassableCandidate;
                }
            }

            // ---------- 第二遍：纯内存数组邻居判定，填充边缘格与城池像素桶 ----------
            for (int x = 0; x < cellsX; ++x)
            {
                int colOffset = x * cellsY;
                bool isOddCol = (x & 1) != 0;
                int[] neighborDx = isOddCol ? OddDx : EvenDx;
                int[] neighborDy = isOddCol ? OddDy : EvenDy;
                int[] borderDx = isOddCol ? BorderOddDx : BorderEvenDx;
                int[] borderDy = isOddCol ? BorderOddDy : BorderEvenDy;

                for (int y = 0; y < cellsY; ++y)
                {
                    int idx = colOffset + y;
                    byte kind = _cellKind[idx];
                    if (kind == KindEmpty)
                        continue;

                    // 纹理 y 轴翻转：格 y 越大，写到纹理越靠下的行
                    int texIdx = (cellsY - 1 - y) * cellsX + x;

                    if (kind == KindImpassableCandidate)
                    {
                        // 不可行走陆地本身透明，仅当紧邻着陆地着色格（城池辖区或荒野）时记录为边缘
                        bool hasPaintedNeighbor = false;
                        for (int d = 0; d < 6; ++d)
                        {
                            int nx = x + neighborDx[d];
                            int ny = y + neighborDy[d];
                            if ((uint)nx >= (uint)cellsX || (uint)ny >= (uint)cellsY)
                                continue;

                            byte nKind = _cellKind[nx * cellsY + ny];
                            if (nKind == KindCity || nKind == KindNeutral)
                            {
                                hasPaintedNeighbor = true;
                                break;
                            }
                        }

                        if (hasPaintedNeighbor)
                        {
                            _cellKind[idx] = KindEdge;
                            _edgeTexIndices.Add(texIdx);
                        }
                        else
                        {
                            _cellKind[idx] = KindEmpty;
                        }
                        continue;
                    }

                    if (kind == KindNeutral)
                    {
                        _neutralTexIndices.Add(texIdx);
                        continue;
                    }

                    // KindCity：判定是否属于城池辖区单向边界（一条交界只由坐标较小侧出黑格）
                    City city = _cellCities[idx];
                    bool isBorder = false;
                    for (int d = 0; d < borderDx.Length; ++d)
                    {
                        int nx = x + borderDx[d];
                        int ny = y + borderDy[d];
                        if ((uint)nx >= (uint)cellsX || (uint)ny >= (uint)cellsY)
                            continue;

                        int nidx = nx * cellsY + ny;
                        if (_cellKind[nidx] == KindCity && !ReferenceEquals(_cellCities[nidx], city))
                        {
                            isBorder = true;
                            break;
                        }
                    }

                    CityBucket bucket = GetOrCreateBucket(city);
                    bucket.sumCol += x + 0.5f;
                    bucket.sumRow += y + (x & 1) * 0.5f + 0.5f;
                    bucket.totalCellCount++;
                    if (isBorder)
                        bucket.borderTexIndices.Add(texIdx);
                    else
                        bucket.interiorTexIndices.Add(texIdx);
                }
            }

            UploadTopology(cellsX, cellsY);
            _cachedScenario = scenario;
            _cachedMap = gameMap;
            _topologyDirty = false;
            _textureNeedsClear = true;
        }

        /// <summary>
        /// 获取或从池中取出指定城池对应的像素桶
        /// </summary>
        CityBucket GetOrCreateBucket(City city)
        {
            if (_cityBuckets.TryGetValue(city, out CityBucket bucket))
                return bucket;

            bucket = _bucketPool.Count > 0 ? _bucketPool.Pop() : new CityBucket();
            bucket.slotId = checked((ushort)(_cityBucketList.Count + 1));
            bucket.city = city;
            _cityBuckets.Add(city, bucket);
            _cityBucketList.Add(bucket);
            return bucket;
        }

        /// <summary>
        /// 把指定颜色批量写入纹理原生像素数组中对应的索引列表
        /// </summary>
        static void PaintIndices(NativeArray<Color32> raw, List<int> texIndices, Color32 color)
        {
            for (int i = 0; i < texIndices.Count; ++i)
                raw[texIndices[i]] = color;
        }

        /// <summary>
        /// 逐字节比较两个 Color32 是否完全相同
        /// </summary>
        static bool ColorEquals(Color32 a, Color32 b)
        {
            return a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
        }

        /// <summary>
        /// 取得势力的旗帜色，缺失时使用浅灰，避免出现黑色辖区
        /// </summary>
        static Color32 GetForceColor(Force force)
        {
            if (force == null || force.mFlag == null)
                return new Color32(240, 240, 240, 255);
            return force.mFlag.color;
        }

        /// <summary>
        /// 保证拓扑分类数组容量与当前地图总格数一致
        /// </summary>
        void EnsureTopologyBuffers(int cellCount)
        {
            if (_cellCities != null && _cellCities.Length == cellCount)
            {
                System.Array.Clear(_cellCities, 0, cellCount);
                System.Array.Clear(_cellKind, 0, cellCount);
                return;
            }

            _cellCities = new City[cellCount];
            _cellKind = new byte[cellCount];
        }

        /// <summary>
        /// 清空并回收城池桶与像素索引缓存
        /// </summary>
        void ClearTopologyCache()
        {
            for (int i = 0; i < _cityBucketList.Count; ++i)
            {
                CityBucket bucket = _cityBucketList[i];
                bucket.Reset();
                _bucketPool.Push(bucket);
            }

            _nextCheck = 0;
            _keys.Clear();
            _labels.Clear();
            _labelsDirty = true;
            _player = null;
            _cityBucketList.Clear();
            _cityBuckets.Clear();
            _neutralTexIndices.Clear();
            _edgeTexIndices.Clear();
            _cachedScenario = null;
            _cachedMap = null;
        }

        /// <summary>
        /// 保证 GPU 势力贴图尺寸正确（一格一像素，RGBA32 无 MipMap 点采样）
        /// </summary>
        void EnsureTexture(int width, int height)
        {
            if (width == _texWidth && height == _texHeight && FactionMapTexture != null)
                return;

            ReleaseTexture();

            _texWidth = width;
            _texHeight = height;

            // 直接使用 RGBA32 Texture2D 作为全局势力图与 UI 预览源，避免 RenderTexture 重复显存与拷贝
            FactionMapTexture = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            FactionMapTexture.name = "StrategyFactionMap";
            FactionMapTexture.wrapMode = TextureWrapMode.Clamp;
            FactionMapTexture.filterMode = FilterMode.Point;

            _textureNeedsClear = true;
            _fullRepaintNeeded = true;
        }

        /// <summary>
        /// 释放与贴图相关的所有托管 / 非托管资源
        /// </summary>
        void ReleaseTexture()
        {
            if (FactionMapTexture != null)
            {
                UnityEngine.Object.Destroy(FactionMapTexture);
                FactionMapTexture = null;
            }

            _topologyDirty = true;
            _captureStart = -1f;
            Shader.SetGlobalVector("_FactionCaptureInfo", Vector4.zero);
            Shader.SetGlobalFloat("_FactionPaletteWidth", 0);
            Shader.SetGlobalTexture("_FactionIdMap", null);
            Shader.SetGlobalTexture("_FactionPalette", null);
            if (FactionIdTexture != null) UnityEngine.Object.Destroy(FactionIdTexture);
            if (FactionPaletteTexture != null) UnityEngine.Object.Destroy(FactionPaletteTexture);
            FactionIdTexture = FactionPaletteTexture = null;
            _texWidth = 0;
            _texHeight = 0;
        }
    }
}
