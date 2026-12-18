using Sango.Core;
using Sango.Render;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    /// <summary>
    /// 大地图预览窗口：把 <see cref="MapStrategyMap"/> 烘焙出的辖区索引图与调色板
    /// 直接铺到 RawImage 上，用于整体查看势力分布、势力边界与地域（城池辖区）边界。
    ///
    /// 交互：
    /// · 点击地图任意位置 —— 相机跳转到对应世界坐标并关闭窗口；
    /// · 「地域边界」按钮 —— 开关城池辖区界线（只切换描边及兼容层边界）；
    /// · 「地表叠加」按钮 —— 开关在三维地表上叠加同一张势力图；
    /// · 关闭按钮 —— 关闭窗口（遮罩仅拦截点击）。
    ///
    /// <para>
    /// 【据点标记】`panel/mapArea` 下的 `city` / `port` / `gate` 三个节点是**模板**，
    /// 运行时按据点的 `BuildingKindType` 各取其一复制到 `mapArea` 下并摆到对应格子上：
    /// 名称取 <see cref="SangoObject.Name"/>，颜色取势力旗色，位置与
    /// <see cref="OnClickMap"/> 的换算严格互逆（同一张图、同一套 uv → 世界坐标映射）。
    /// 模板本体保持隐藏，不参与显示。
    /// </para>
    /// </summary>
    public class UIStrategyMapWindow : UGUIWindow
    {
        /// <summary>
        /// 显示势力图的 RawImage
        /// </summary>
        public RawImage mapImage;
        /// <summary>
        /// 兼容模式下单独显示的地形底衬。
        /// </summary>
        public RawImage mapBgImage;

        /// <summary>
        /// 据点标记的父节点（prefab 里的 <c>panel/mapArea</c>）
        /// </summary>
        public RectTransform mapArea;

        /// <summary>
        /// 城池标记模板（prefab 里的 <c>panel/mapArea/city</c>）
        /// </summary>
        public RectTransform cityTemplate;

        /// <summary>
        /// 港口标记模板（prefab 里的 <c>panel/mapArea/port</c>）
        /// </summary>
        public RectTransform portTemplate;

        /// <summary>
        /// 关隘标记模板（prefab 里的 <c>panel/mapArea/gate</c>）
        /// </summary>
        public RectTransform gateTemplate;

        /// <summary>
        /// 已生成的据点标记（模板本身不在其中）
        /// </summary>
        readonly List<CityNode> cityNodes = new List<CityNode>();

        /// <summary>
        /// 上一次布局时的地图显示尺寸（尺寸变化要重新摆位）
        /// </summary>
        Vector2 lastMapSize;
        /// <summary>
        /// 上次钳制时的视口尺寸，用于处理窗口比例改变但图像尺寸未变的情况。
        /// </summary>
        Vector2 lastViewport;

        /// <summary>
        /// 一个据点标记：实例、对应据点与缓存的子组件（避免重复 Find / GetComponent）
        /// </summary>
        class CityNode
        {
            /// <summary>
            /// 模板实例的根节点，布局仅移动根节点。
            /// </summary>
            public RectTransform rect;
            /// <summary>
            /// 当前绑定据点，回收时置空以释放旧剧本对象。
            /// </summary>
            public City city;
            /// <summary>
            /// 据点旗色图层，未配备时仍保留名称。
            /// </summary>
            public Image colorImage;
            /// <summary>
            /// 模板自带的据点名，与动态势力名分开管理。
            /// </summary>
            public Text nameText;
            /// <summary>
            /// 回收分池编号，城、港、关依次为零、一、二。
            /// </summary>
            public int templateKind;
        }

        /// <summary>
        /// 据点标记对象池（按城 / 港 / 关三类模板分池复用，避免开关窗口反复 Instantiate/Destroy）
        /// </summary>
        readonly Stack<CityNode>[] nodePools =
        {
            new Stack<CityNode>(),
            new Stack<CityNode>(),
            new Stack<CityNode>(),
        };

        /// <summary>
        /// 地域边界开关按钮
        /// </summary>
        public Button areaBorderButton;

        /// <summary>
        /// 地域边界按钮文字
        /// </summary>
        public Text areaBorderLabel;

        /// <summary>
        /// 地表叠加开关按钮
        /// </summary>
        public Button overlayButton;

        /// <summary>
        /// 地表叠加按钮文字
        /// </summary>
        public Text overlayLabel;

        /// <summary>
        /// 关闭按钮
        /// </summary>
        public Button closeButton;

        /// <summary>
        /// 全屏遮罩按钮（仅拦截点击）
        /// </summary>
        public Button maskButton;

        /// <summary>
        /// 底部提示文字
        /// </summary>
        public Text hintLabel;

        /// <summary>
        /// 旧预制体可缺省视图按钮及摘要文本，运行时补齐并随窗口释放。
        /// </summary>
        public Button viewModeButton;
        /// <summary>
        /// 仅记录由当前窗口克隆的按钮，避免销毁预制体提供的控件。
        /// </summary>
        Button clonedButton;
        /// <summary>
        /// 视图模式按钮中的文字组件。
        /// </summary>
        Text viewLabel;
        /// <summary>
        /// 标签按显示顺序复用，隐藏多余的尾部节点。
        /// </summary>
        readonly List<Text> forceNames = new List<Text>();
        /// <summary>
        /// 窗口独占运行时材质，避免高亮键影响三维地表或其他窗口。
        /// </summary>
        Material atlas;
        /// <summary>
        /// 由地图资源系统持有，当前窗口只保留引用。
        /// </summary>
        Texture background;
        /// <summary>
        /// 优先从当前剧本使用的据点模板继承字体。
        /// </summary>
        Font labelFont;
        /// <summary>
        /// 打开窗口时记录原提示，指针离开领地时恢复。
        /// </summary>
        string defaultHint;
        /// <summary>
        /// 当前命中的可见势力，同时是摘要缓存键。
        /// </summary>
        Force hovered;
        /// <summary>
        /// 记录上一次已同步的调色板版本，避免地表先消费脏标记后据点仍显示旧旗色。
        /// </summary>
        int revision = -1;
        /// <summary>以静态图引用识别同尺寸换剧本，防止沿用旧城池对象。</summary>
        Texture2D boundTopology;
        /// <summary>
        /// 即使构建时移除了着色器，也不在每帧重复查找。
        /// </summary>
        bool shaderChecked;
        /// <summary>
        /// 当前实际显示倍率，节点位置始终以实际图像变换为准。
        /// </summary>
        float zoom = 1;
        /// <summary>
        /// 滚轮连续输入叠加到目标倍率，范围为一到四倍。
        /// </summary>
        float targetZoom = 1;
        /// <summary>
        /// 相对视口中心的偏移，单位为画布局部长度。
        /// </summary>
        Vector2 pan;
        /// <summary>
        /// 最后一次滚轮操作的锚点，与平移偏移共用坐标系。
        /// </summary>
        Vector2 focus;
        /// <summary>
        /// 左键按下的屏幕位置，供八像素拖动阈值判断。
        /// </summary>
        Vector2 press;
        /// <summary>
        /// 上次拖动的局部坐标，避免画布缩放造成鼠标与图像不同步。
        /// </summary>
        Vector2 previous;
        /// <summary>
        /// 单击等待双击判定期间保留释放位置，避免鼠标移动改变跳转目标。
        /// </summary>
        Vector2 clickPoint;
        /// <summary>
        /// 只有在可见图像内按下的手势才进入拖动处理。
        /// </summary>
        bool pressed;
        /// <summary>
        /// 本次按压期间是否曾越过拖动阈值。
        /// </summary>
        bool dragged;
        /// <summary>
        /// 单击的最早派发时间，负值表示没有等待派发的跳转。
        /// </summary>
        float clickDeadline = -1;
        /// <summary>
        /// 覆盖画布的坐标转换要求传空相机，摄像机画布使用项目 UI 相机。
        /// </summary>
        Camera UiCamera => mapImage.canvas != null && mapImage.canvas.renderMode == RenderMode.ScreenSpaceOverlay
            ? null : Game.Instance.UICamera;

        /// <summary>
        /// 复制按钮时重新建立事件，避免预制体上的持久回调一并触发地域切换。
        /// </summary>
        void SetupControls()
        {
            if (viewModeButton == null && areaBorderButton != null)
            {
                var bar = areaBorderButton.transform.parent as RectTransform;
                // 保留原按钮的配图、过渡和本地化字体。
                viewModeButton = clonedButton = Instantiate(areaBorderButton, bar);
                clonedButton.name = "strategyViewMode";
                // 让视图按钮紧跟地域开关，关闭按钮仍排在最后。
                clonedButton.transform.SetSiblingIndex(areaBorderButton.transform.GetSiblingIndex()+1);
                // 现有按钮条使用水平布局，扩展宽度并让新增按钮向左占位。
                if (bar != null && bar.GetComponent<HorizontalLayoutGroup>() != null)
                {
                    float extra = ((RectTransform)clonedButton.transform).rect.width + bar.GetComponent<HorizontalLayoutGroup>().spacing;
                    bar.sizeDelta += Vector2.right * extra;
                    bar.anchoredPosition -= Vector2.right * (extra * 0.5f);
                }
            }
            if (viewModeButton != null)
            {
                // 包含禁用子节点，兼容尚未播放入场动画的按钮。
                viewLabel = viewModeButton.GetComponentInChildren<Text>(true);
                viewModeButton.onClick = new Button.ButtonClickedEvent();
                viewModeButton.onClick.AddListener(OnToggleViewMode);
            }
        }

        /// <summary>
        /// 标签共享据点字体，描边与文字都不拦截鼠标。
        /// </summary>
        Text CreateText(string label, Transform parent)
        {
            var go = new GameObject(label, typeof(RectTransform), typeof(Text), typeof(UnityEngine.UI.Outline));
            // 保留本地单位缩放，不继承创建时的世界变换。
            go.transform.SetParent(parent, false);
            Text t = go.GetComponent<Text>();
            t.font = labelFont;
            t.alignment = TextAnchor.MiddleCenter;
            t.raycastTarget = false;
            // 长势力名允许超出文本框，最终由视口遮罩裁剪。
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.rectTransform.sizeDelta = new Vector2(300, 58);
            // 使用较小的对角偏移，让浅色地形上的字仍清晰。
            var outline = go.GetComponent<UnityEngine.UI.Outline>();
            outline.effectColor = new Color(0,0,0,0.9f);
            outline.effectDistance = new Vector2(1.5f,-1.5f);
            return t;
        }

        /// <summary>
        /// 提示固定在视口上方，不随地图移动。
        /// </summary>
        void SetupLabels()
        {
            // 据点模板默认隐藏，查找时需要包含未激活子物体。
            Text sample = cityTemplate != null ? cityTemplate.GetComponentInChildren<Text>(true) : null;
            labelFont = sample != null ? sample.font : areaBorderLabel?.font;
            if (labelFont == null) labelFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
            if (hintLabel == null && mapArea != null)
            {
                // 提示放在面板中，避免被地图自身的矩形遮罩裁掉。
                hintLabel = CreateText("strategyHint", mapArea.parent);
                hintLabel.fontSize = 18;
                hintLabel.rectTransform.position = mapArea.TransformPoint(new Vector2(mapArea.rect.center.x, mapArea.rect.yMax + 18));
                hintLabel.text = "滚轮缩放 · 左键拖动 · 右键或双击复位";
            }
            defaultHint = hintLabel != null ? hintLabel.text : string.Empty;
        }

        /// <summary>
        /// 视图切换只更新配色，保持当前缩放倍率和中心点。
        /// </summary>
        void OnToggleViewMode()
        {
            if (strategyMap == null) return;
            strategyMap.SetViewMode(strategyMap.viewMode == StrategyViewMode.Faction
                ? StrategyViewMode.Diplomacy : StrategyViewMode.Faction);
            RefreshLabels();
        }

        /// <summary>
        /// 只探测一次着色器。构建裁剪、硬件不支持时继续使用默认 RawImage 材质。
        /// </summary>
        void BindAtlas()
        {
            // Shader.Find 缺失时还需恢复原有独立背景层。
            if (!shaderChecked)
            {
                shaderChecked = true;
                Shader shader = Shader.Find("Sango/ui_strategy_map");
                if (shader != null && shader.isSupported)
                    atlas = new Material(shader) { name = "StrategyPreview" };
            }
            // 材质和两张数据图都就绪后才切换绘制路径。
            bool custom = atlas != null && strategyMap.FactionIdTexture != null && strategyMap.FactionPaletteTexture != null;
            if (mapBgImage != null) mapBgImage.enabled = !custom;
            if (!custom) { mapImage.material = null; return; }
            if (mapImage.material != atlas) mapImage.material = atlas;
            SyncMaterialParams(atlas);
            // Mask 可能缓存派生的模板材质，亦需同步悬停键及替换后的纹理。
            // 直接读取已提交材质，避免主动请求 materialForRendering 导致模板材质重建。
            var renderer = mapImage.canvasRenderer;
            Material active = renderer.materialCount > 0 ? renderer.GetMaterial(0) : null;
            if (active != null && active != atlas && active.shader == atlas.shader)
                SyncMaterialParams(active);
        }

        /// <summary>
        /// 软遮罩沿用地表数据。启用迷雾但遮罩尚未就绪时按未探索处理。
        /// </summary>
        void SyncMaterialParams(Material material)
        {
            // 尺寸取自本次实际绑定的图，避免沿用前一个剧本的宽高。
            Texture2D id = strategyMap.FactionIdTexture;
            material.SetTexture("_FactionIdMap", id);
            material.SetTexture("_FactionPalette", strategyMap.FactionPaletteTexture);
            material.SetTexture("_BgTex", background != null ? background : Texture2D.whiteTexture);
            material.SetVector("_FactionMapSize", new Vector4(id.width,id.height,1f/id.width,1f/id.height));
            material.SetFloat("_FactionPaletteWidth", strategyMap.FactionPaletteTexture.width);
            material.SetFloat("_FactionShowAreaBorder", strategyMap.showAreaBorder ? 1 : 0);
            // 高亮使用调色板内的短键，不直接传递可能很大的剧本编号。
            material.SetFloat("_HighlightForceId", strategyMap.GetForceKey(hovered));
            Texture fog = MapRender.Instance?.mapGrid?.FogSoftTexture;
            material.SetTexture("_FogSoftMask", fog != null ? fog : Texture2D.blackTexture);
            material.SetFloat("_FogEnabled", FogSystem.Instance?.IsActive == true ? 1 : 0);
        }

        /// <summary>
        /// 将指针位置换成连续格坐标，再按与着色器相同的斜边方程修正角落。
        /// </summary>
        Vector2Int CellAt(Vector2 uv)
        {
            Texture2D tex = strategyMap.FactionIdTexture;
            float x = uv.x * tex.width, y = uv.y * tex.height;
            // 预览坐标从左上向右下增长，与城市布局使用相同方向。
            int col = Mathf.FloorToInt(x);
            float offset = (col & 1)*0.5f;
            int row = Mathf.FloorToInt(y-offset);
            // 先确定矩形候选格，再按离中心的距离检查两侧三角区域。
            float dx = x-col-0.5f, dy = y-row-offset-0.5f;
            if (0.75f*Mathf.Abs(dx)+0.5f*Mathf.Abs(dy)>0.5f)
            {
                col += dx > 0 ? 1 : -1;
                // 切换列后扣去新列的奇偶偏移，将连续中心还原为整数行。
                row += (dy > 0 ? 1 : 0) - (col & 1);
            }
            return new Vector2Int(col,row);
        }

        /// <summary>
        /// 未探索地格既不参与高亮也不显示据点及其名称。
        /// </summary>
        static bool Explored(int x, int y)
        {
            FogSystem fog = FogSystem.Instance;
            return fog == null || !fog.IsActive || (fog.State != null && fog.State.IsExplored(x,y));
        }

        /// <summary>
        /// 仅在跨势力或离开地图时更新摘要，不在每帧遍历部队或分配字符串。
        /// </summary>
        void Hover(Force f)
        {
            if (hovered == f) return;
            hovered = f;
            // 没有提示组件的精简窗口仍然保留高亮。
            if (hintLabel == null) return;
            if (f == null) { hintLabel.text = defaultHint; return; }
            // 驻军和出征部队分别累计，长整型避免大剧本兵力汇总溢出。
            int count = 0;
            if (!FogIntel.CanSeeForceDetail(f))
            {
                foreach (City city in f.CityList)
                    if (city != null && city.IsAlive && city.IsCity() && FogIntel.GetCityVisibility(city) >= FogVisibility.Explored)
                        count++;
                hintLabel.text = $"{f.Name} · 已知城池 {count} · 兵力 {FogIntel.Unknown}";
                return;
            }
            long soldiers = 0;
            foreach (City city in f.CityList)
            {
                if (city == null || !city.IsAlive) continue;
                // 港关驻军计入总兵力，城池数量仅统计主城。
                if (city.IsCity()) count++;
                soldiers += city.troops;
            }
            // 部队集合包含其他势力及已退场单位，只统计存活的本方部队。
            var troops = Scenario.Cur.troopsSet;
            for (int i = 0; i < troops.Count; i++)
            {
                Troop troop = troops[i];
                if (troop != null && troop.IsAlive && troop.BelongForce == f) soldiers += troop.troops;
            }
            hintLabel.text = $"{f.Name} · 城池 {count} · 兵力 {soldiers}";
        }

        /// <summary>
        /// 质心或任一所属据点已探索时才显示国名。
        /// </summary>
        bool Known(ForceLabelInfo info)
        {
            if (FogSystem.Instance?.IsActive != true) return true;
            // 质心可能位于两个城池之间，因此还要检查实际据点。
            Vector2Int cell = CellAt(new Vector2(info.normU,info.normV));
            if (Explored(cell.x,cell.y)) return true;
            foreach (var city in info.force.CityList)
                if (city != null && city.IsAlive && Explored(city.x,city.y)) return true;
            return false;
        }

        /// <summary>
        /// 标签与据点同级，位置跟随图像变换，字号独立于缩放，避免放大后遮住城名。
        /// </summary>
        void LayoutNames()
        {
            int used = 0;
            var image = mapImage.rectTransform;
            var labels = strategyMap.GetForceLabels();
            for (int i = 0; i < labels.Count; i++)
            {
                var info = labels[i];
                if (!Known(info)) continue;
                if (used == forceNames.Count)
                {
                    Text created = CreateText("forceName",mapArea);
                    // 插入地图与标记之间，城市图标及名称始终最后绘制。
                    created.transform.SetSiblingIndex(image.GetSiblingIndex()+1);
                    created.color = new Color(1,0.95f,0.79f,0.95f);
                    forceNames.Add(created);
                }
                Text t = forceNames[used++];
                if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
                t.text = info.force.Name;
                // 按面积平方根缩放，避免特大势力的文字无限扩张。
                t.fontSize = Mathf.RoundToInt(Mathf.Lerp(18,42,Mathf.Sqrt(info.cellCount/3600f)));
                t.rectTransform.position = image.TransformPoint(Rect.NormalizedToPoint(image.rect,
                    new Vector2(info.normU,1-info.normV)));
            }
            // 收起超出当前需求的标签，下一次探索或换图时复用。
            for (; used < forceNames.Count; used++)
                if (forceNames[used].gameObject.activeSelf) forceNames[used].gameObject.SetActive(false);
        }

        /// <summary>
        /// 还原视口并取消待处理的单击，双击复位不能触发跳转。
        /// </summary>
        void ResetView()
        {
            zoom = targetZoom = 1;
            pan = Vector2.zero;
            pressed = dragged = false;
            clickDeadline = -1;
        }

        /// <summary>
        /// 在父节点局部空间钳制位移，宽高比留白的方向固定居中。
        /// </summary>
        void ApplyView(RectTransform image)
        {
            // 只允许移动超出视口的半个宽度和高度。
            Vector2 excess = Vector2.Max(Vector2.zero,(image.rect.size*zoom-mapArea.rect.size)*0.5f);
            pan = Vector2.Min(excess,Vector2.Max(-excess,pan));
            lastViewport = mapArea.rect.size;
            image.localScale = new UnityEngine.Vector3(zoom,zoom,1);
            // 补偿图像中心与轴心的差异，确保复位后真正居中。
            image.localPosition = mapArea.rect.center+pan-image.rect.center*zoom;
            if (mapBgImage != null && mapBgImage.enabled)
            {
                mapBgImage.rectTransform.localScale = image.localScale;
                mapBgImage.rectTransform.position = image.position;
            }
        }

        /// <summary>
        /// 滚轮以鼠标为锚点。拖动以屏幕像素判定阈值，位移使用画布局部单位。
        /// </summary>
        void HandlePointer()
        {
            var image = mapImage.rectTransform;
            Vector2 mouse = Input.mousePosition;
            Camera cam = UiCamera;
            // 放大后图像可能延伸到工具条下方，命中时同时检查父级视口。
            bool inside = RectTransformUtility.RectangleContainsScreenPoint(mapArea,mouse,cam)
                && RectTransformUtility.RectangleContainsScreenPoint(image,mouse,cam);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(mapArea,mouse,cam,out Vector2 cursor);
            cursor -= mapArea.rect.center;
            if (inside && Input.mouseScrollDelta.y != 0)
            {
                // 先记住屏幕对应的局部位置，再累计下一步倍率。
                focus = cursor;
                targetZoom = Mathf.Clamp(targetZoom*Mathf.Pow(1.2f,Input.mouseScrollDelta.y),1,4);
                clickDeadline = -1;
            }
            if (inside && Input.GetMouseButtonDown(0))
            {
                // 第二次按下只有时间和位置都匹配才可能属于同一双击。
                if (Time.unscaledTime > clickDeadline || (mouse-clickPoint).sqrMagnitude >= 64)
                    clickDeadline = -1;
                press = mouse;
                previous = cursor;
                pressed = true;
                dragged = false;
            }
            if (pressed)
            {
                // 一旦越过阈值，即使又拖回起点也不会跳转。
                dragged |= (mouse-press).sqrMagnitude >= 64;
                if (dragged)
                {
                    // 第一次越过阈值时补回按下以来的全部位移。
                    pan += cursor-previous;
                    previous = cursor;
                    clickDeadline = -1;
                }
                if (Input.GetMouseButtonUp(0))
                {
                    pressed = false;
                    if (!dragged && inside)
                    {
                        if (clickDeadline >= 0 && (mouse-clickPoint).sqrMagnitude < 64)
                            ResetView();
                        else
                        {
                            // 延迟执行单击，让第二次按压有机会取消跳转。
                            clickPoint = mouse;
                            clickDeadline = Time.unscaledTime+0.28f;
                        }
                    }
                }
            }
            // 窗口失焦可能丢失释放事件，取消手势并清理待跳转的单击。
            if (pressed && !Input.GetMouseButton(0))
            {
                pressed = false;
                clickDeadline = -1;
            }
            // 右键无需等待双击窗口，立即回到原始比例。
            if (inside && Input.GetMouseButtonDown(1)) ResetView();
            // 在每一步保持鼠标下的图像点不动，边缘由 ApplyView 统一约束。
            float next = Mathf.Lerp(zoom,targetZoom,1-Mathf.Exp(-16*Time.unscaledDeltaTime));
            if (Mathf.Abs(next-targetZoom)<0.001f) next = targetZoom;
            // 分辨率或父级布局变化也会改变可移动范围，需要重新钳制。
            if (lastViewport != mapArea.rect.size || next != zoom || pan != (Vector2)image.localPosition || image.rect.size != lastMapSize || image.localScale.x != zoom)
            {
                pan = focus+(pan-focus)*(next/zoom);
                zoom = next;
                ApplyView(image);
                LayoutCityNodes();
                lastMapSize = image.rect.size;
            }
            // 每次都用当前变换反算，静止鼠标在缩放过程中也能更新高亮。
            Force hit = null;
            if (inside && RectTransformUtility.ScreenPointToLocalPointInRectangle(image,mouse,cam,out Vector2 local))
            {
                Vector2 uv = Rect.PointToNormalized(image.rect,local);
                Vector2Int cell = CellAt(new Vector2(uv.x,1-uv.y));
                // 预先过滤水体和越界，避免访问无效的迷雾索引。
                hit = strategyMap.ForceAt(cell.x,cell.y);
                if (hit != null && !Explored(cell.x,cell.y)) hit = null;
            }
            Hover(hit);

        }

        /// <summary>
        /// 三维地图持有的共享图层，窗口不负责销毁策略贴图。
        /// </summary>
        MapStrategyMap strategyMap;

        /// <summary>
        /// 贴图未就绪时的占位纹理（避免 RawImage 无纹理时画出一整块白色）
        /// </summary>
        static Texture2D placeholderTexture;

        /// <summary>
        /// 取得深色占位纹理（懒创建，全局共用一张）
        /// </summary>
        static Texture2D Placeholder
        {
            get
            {
                if (placeholderTexture == null)
                {
                    placeholderTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                    placeholderTexture.name = "StrategyMapPlaceholder";
                    placeholderTexture.SetPixel(0, 0, new Color(0.06f, 0.07f, 0.08f, 1f));
                    placeholderTexture.Apply();
                }
                return placeholderTexture;
            }
        }

        /// <summary>
        /// 绑定按钮回调（只绑一次，避免窗口复用后重复触发）
        /// </summary>
        protected override void Awake()
        {
            base.Awake();

            if (areaBorderButton != null)
            {
                areaBorderButton.onClick.RemoveAllListeners();
                areaBorderButton.onClick.AddListener(OnToggleAreaBorder);
            }

            if (overlayButton != null)
            {
                overlayButton.onClick.RemoveAllListeners();
                overlayButton.onClick.AddListener(OnToggleOverlay);
            }

            if (closeButton != null)
            {
                closeButton.onClick.RemoveAllListeners();
                closeButton.onClick.AddListener(OnCloseClick);
            }

            // 遮罩不再关闭窗口：只清掉可能残留的监听，保持它纯拦截点击。
            // （需求：点 mask 不关界面，只有「关闭」按钮能关）
            if (maskButton != null)
            {
                maskButton.onClick.RemoveAllListeners();
                maskButton.transition = Selectable.Transition.None;
            }

            // 三个据点模板只是"模具"，运行时一律隐藏 —— 真正的标记由 BuildCityNodes 复制生成。
            // 放在 Awake 里做，是为了覆盖"Initialize 因战略图层缺失提前返回"时模板露在画面上的情况。
            if (cityTemplate != null)
                cityTemplate.gameObject.SetActive(false);
            if (portTemplate != null)
                portTemplate.gameObject.SetActive(false);
            if (gateTemplate != null)
                gateTemplate.gameObject.SetActive(false);

            if (mapImage != null)
            {
                // 统一由按下、拖动和释放状态机处理，避免 Button 再次派发点击。
                mapImage.raycastTarget = true;
                SetupControls();
            }
        }

        /// <summary>
        /// 打开窗口（无参版本）。
        /// 注意：<c>Window.Instance.Open(name)</c> 走的是 <c>UGUIWindow.Open()</c>，
        /// 它调用的是**无参**的 <see cref="OnOpen()"/>；只覆写带 params 的版本不会被执行，
        /// 表现就是 RawImage 没绑到贴图、窗口一片白。
        /// </summary>
        public override void OnOpen()
        {
            base.OnOpen();
            Initialize();
        }

        /// <summary>
        /// 打开窗口（带参版本，供 <c>Window.Open(name, args)</c> 使用）
        /// </summary>
        public override void OnOpen(params object[] objects)
        {
            base.OnOpen(objects);
            Initialize();
        }

        /// <summary>
        /// 窗口初始化：确保贴图已生成并绑定到 RawImage
        /// </summary>
        void Initialize()
        {
            background = MapRender.LoadBoundTex();
            if (mapBgImage != null) mapBgImage.texture = background;
            ResetView();
            ResolveCityTemplates();
            if (mapArea == null && mapImage != null) mapArea = mapImage.rectTransform.parent as RectTransform;
            // 裁剪加在固定视口，不能放在随滚轮一起缩放的图像节点。
            if (mapArea != null && mapArea.GetComponent<RectMask2D>() == null)
                mapArea.gameObject.AddComponent<RectMask2D>();
            SetupLabels();
            // 复用窗口时先复位上次的局部缩放，保证第一帧据点位置正确。
            if (mapImage != null && mapArea != null) ApplyView(mapImage.rectTransform);

            strategyMap = MapRender.Instance != null ? MapRender.Instance.mapStrategyMap : null;
            if (strategyMap == null)
            {
                Log.Error("大地图预览打开失败：战略地图图层不存在");
                return;
            }

            // 窗口可能是第一次打开，贴图尚未烘焙过
            strategyMap.RefreshIfNeeded();

            BindTexture();
            RefreshLabels();

            // 据点标记：城 / 港 / 关
            BuildCityNodes();
            lastMapSize = Vector2.zero;

            Texture2D tex = strategyMap.FactionMapTexture;
            Log.Info($"大地图预览已打开: 贴图={(tex != null ? tex.width + "x" + tex.height : "未生成")}, 地表叠加={strategyMap.IsVisible}, 地域边界={strategyMap.showAreaBorder}, 据点标记={cityNodes.Count}");
        }

        /// <summary>
        /// 贴图在窗口打开期间若被重建（城池易主），这里同步一次引用、宽高比与据点颜色
        /// </summary>
        void Update()
        {
            if (mapImage == null)
                return;

            // 地图渲染层可能晚于窗口就绪，这里补一次取引用
            // 换剧本时 MapRender 可能整体替换；不能继续驱动已经 Clear 的旧图层。
            var current = MapRender.Instance?.mapStrategyMap;
            if (strategyMap != current)
            {
                Hover(null);
                strategyMap = current;
                revision = -1;
            }

            if (strategyMap == null || mapArea == null) return;
            strategyMap.RefreshIfNeeded();
            // 等待地格边界就绪后再参与命中测试，防止在零尺寸上反算坐标。
            if (strategyMap.IsDirty || strategyMap.FactionIdTexture == null) return;
            if (boundTopology != strategyMap.FactionIdTexture)
            {
                // 静态图更换才重新获取地形，易主和切换颜色时不触发资源加载。
                background = MapRender.LoadBoundTex();
                if (mapBgImage != null) mapBgImage.texture = background;
                // 尺寸变化会重建纹理，原来的节点引用也可能已属于其他剧本。
                BindTexture();
                BuildCityNodes();
                lastMapSize = Vector2.zero;
            }
            // 版本变化不要求重新实例化据点，只需同步颜色和工具条。
            if (revision != strategyMap.Revision)
            {
                revision = strategyMap.Revision;
                RefreshCityNodeColors();
                RefreshLabels();
            }
            // 探索状态会在版图未变化时独立更新。
            foreach (var node in cityNodes)
            {
                bool show = node.city.IsAlive && Explored(node.city.x,node.city.y);
                if (node.rect.gameObject.activeSelf != show) node.rect.gameObject.SetActive(show);
            }
            HandlePointer();
            // 第二次按下后等待释放，避免等待双击的期限在手势中途触发跳转。
            if (clickDeadline >= 0 && !pressed && Time.unscaledTime >= clickDeadline)
            {
                clickDeadline = -1;
                OnClickMap();
                return;
            }
            // 探索变化可能让新的势力名出现，因此与鼠标移动分开处理。
            LayoutNames();
            BindTexture();
        }

        /// <summary>
        /// 把 Texture2D 绑到 RawImage，并按贴图宽高比适配显示区域
        /// </summary>
        void BindTexture()
        {
            if (mapImage == null)
                return;

            Texture2D tex = strategyMap != null ? strategyMap.FactionMapTexture : null;
            if (tex == null)
            {
                mapImage.material = null;
                // 贴图还没生成：用深色占位，避免 RawImage 无纹理时绘制纯白块
                if (mapImage.texture != Placeholder)
                    mapImage.texture = Placeholder;
                return;
            }

            // 同尺寸换图也可能复用旧兼容纹理，拓扑引用需在纹理比较之前更新。
            boundTopology = strategyMap.FactionIdTexture;
            if (mapImage.texture != tex)
            {
                mapImage.texture = tex;

                AspectRatioFitter fitter = mapImage.GetComponent<AspectRatioFitter>();
                if (fitter == null)
                {
                    fitter = mapImage.gameObject.AddComponent<AspectRatioFitter>();
                    fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                }
                fitter.aspectRatio = strategyMap.Aspect;
                // 默认材质下底衬与色图要共享相同宽高比，否则平移时会分离。
                if (mapBgImage != null && mapBgImage.TryGetComponent(out AspectRatioFitter bgFitter))
                    bgFitter.aspectRatio = strategyMap.Aspect;
            }
            BindAtlas();
        }

        /// <summary>
        /// 刷新视图及两个开关按钮的文字
        /// </summary>
        void RefreshLabels()
        {
            if (strategyMap == null)
                return;

            if (viewLabel != null)
                viewLabel.text = strategyMap.viewMode == StrategyViewMode.Faction ? "视图：势力" : "视图：外交";
            if (areaBorderLabel != null)
                areaBorderLabel.text = strategyMap.showAreaBorder ? "地域边界：开" : "地域边界：关";

            if (overlayLabel != null)
                overlayLabel.text = strategyMap.IsVisible ? "地表叠加：开" : "地表叠加：关";
        }

        /// <summary>
        /// 点击地图：换算成世界坐标并跳转。
        ///
        /// <para>
        /// 预览图与世界的对应关系（与 <see cref="LayoutCityNodes"/> 严格互逆）：
        /// u（横）= 格列，世界 Z 随列走；v（纵）= 格行，世界 X 随行走且上下翻转。
        /// 世界上这两轴是**转置**的 —— <c>HexWorld.CoordsToPosition</c> 返回
        /// <c>new UnityEngine.Vector3(p.y, 0, p.x)</c>（Framework/Hex/Hex.cs:312-316），
        /// 即世界 X 是行方向、世界 Z 是列方向。
        /// </para>
        /// </summary>
        void OnClickMap()
        {
            if (mapImage == null)
                return;

            RectTransform rect = mapImage.rectTransform;
            Camera uiCamera = UiCamera;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, clickPoint, uiCamera, out Vector2 local))
                return;

            Vector2 size = rect.rect.size;
            if (size.x <= 0f || size.y <= 0f)
                return;

            MapRender mapRender = MapRender.Instance;
            MapGrid grid = mapRender != null ? mapRender.mapGrid : null;
            if (grid == null || grid.bounds.x <= 0 || grid.bounds.y <= 0)
                return;

            // 战略图贴图一格一像素，按格数归一化即与贴图逐像素对齐
            Vector2 uv = Rect.PointToNormalized(rect.rect,local);
            float u = uv.x;
            float v = 1f - uv.y;

            float worldZ = u * grid.bounds.x * grid.gridSize;
            float worldX = v * grid.bounds.y * grid.gridSize;

            mapRender.MoveCameraTo(new UnityEngine.Vector3(worldX, 0f, worldZ));

            OnCloseClick();
        }

        /// <summary>
        /// 切换地域边界（城池辖区界线）
        /// </summary>
        void OnToggleAreaBorder()
        {
            if (strategyMap == null)
                return;

            strategyMap.SetAreaBorderVisible(!strategyMap.showAreaBorder);
            // 地表未叠加时 SetAreaBorderVisible 只打脏标记；大地图预览正在显示中，需同帧立即刷新贴图
            if (strategyMap.IsDirty)
                strategyMap.Rebuild();
            RefreshLabels();
        }

        /// <summary>
        /// 切换是否在三维地表上叠加势力图
        /// </summary>
        void OnToggleOverlay()
        {
            if (strategyMap == null)
                return;

            strategyMap.SetVisible(!strategyMap.IsVisible);
            RefreshLabels();
        }

        /// <summary>
        /// 取三个据点模板：优先用 Inspector 上拖的引用，没拖就按固定路径兜底查找
        /// （`panel/mapArea/city` / `port` / `gate`），保证 prefab 忘绑也能跑。
        /// </summary>
        void ResolveCityTemplates()
        {
            if (mapArea == null)
            {
                Transform areaT = transform.Find("panel/mapArea");
                mapArea = areaT as RectTransform;
            }

            RectTransform root = mapArea != null ? mapArea : transform as RectTransform;
            if (root == null)
                return;

            if (cityTemplate == null)
                cityTemplate = root.Find("city") as RectTransform;
            if (portTemplate == null)
                portTemplate = root.Find("port") as RectTransform;
            if (gateTemplate == null)
                gateTemplate = root.Find("gate") as RectTransform;
        }

        /// <summary>
        /// 生成据点标记：遍历全地图据点，按类型选模板复制到 <see cref="mapArea"/> 下。
        ///
        /// <para>
        /// 只处理 `IsCityBase()` 的据点（城 / 港 / 关）；内政设施、障碍物等不在这张图上标。
        /// 模板本体 `SetActive(false)` —— 它是"模具"，不能作为多出来的一个点留在画面上。
        /// </para>
        /// </summary>
        void BuildCityNodes()
        {
            ClearCityNodes();

            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.citySet == null)
                return;

            if (cityTemplate != null)
                cityTemplate.gameObject.SetActive(false);
            if (portTemplate != null)
                portTemplate.gameObject.SetActive(false);
            if (gateTemplate != null)
                gateTemplate.gameObject.SetActive(false);

            RectTransform parent = mapArea != null
                ? mapArea
                : (mapImage != null ? mapImage.rectTransform.parent as RectTransform : null);
            if (parent == null)
                return;

            int count = scenario.citySet.Count;
            for (int i = 0; i < count; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive || !city.IsCityBase())
                    continue;

                int kind = city.IsPort() ? 1 : (city.IsGate() ? 2 : 0);
                RectTransform template = kind == 1 ? portTemplate : (kind == 2 ? gateTemplate : cityTemplate);
                if (template == null)
                    continue;

                CityNode item = AcquireCityNode(kind, template, parent);
                item.city = city;
                item.rect.name = "node_" + city.Id;
                ApplyCityNode(item, city);
                item.rect.gameObject.SetActive(Explored(city.x,city.y));
                cityNodes.Add(item);
            }

            // 新建或复用的标记可能继承旧位置，首次显示前立即布局。
            LayoutCityNodes();
            lastMapSize = mapImage != null ? mapImage.rectTransform.rect.size : Vector2.zero;
        }

        /// <summary>
        /// 从对象池获取一个据点标记；池空时才克隆模板并缓存子组件、关闭射线检测。
        /// </summary>
        CityNode AcquireCityNode(int templateKind, RectTransform template, RectTransform parent)
        {
            Stack<CityNode> pool = nodePools[templateKind];
            while (pool.Count > 0)
            {
                CityNode pooled = pool.Pop();
                if (pooled != null && pooled.rect != null)
                {
                    if (pooled.rect.parent != parent)
                        pooled.rect.SetParent(parent, false);
                    pooled.rect.gameObject.SetActive(true);
                    return pooled;
                }
            }

            RectTransform node = Instantiate(template, parent);
            node.gameObject.SetActive(true);

            // 标记不拦截点击：点在城/港/关上等同点地图同一格 ——
            // 只在首次创建节点时设置一次，避免复用时反复 GetComponentsInChildren 分配数组
            Graphic[] graphics = node.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
                graphics[i].raycastTarget = false;

            Transform colorT = node.Find("color");
            Transform nameT = node.Find("name");

            return new CityNode
            {
                rect = node,
                templateKind = templateKind,
                colorImage = colorT != null ? colorT.GetComponent<Image>() : null,
                nameText = nameT != null ? nameT.GetComponent<Text>() : null,
            };
        }

        /// <summary>
        /// 填一个据点标记的内容：颜色 = 势力旗色，名字 = 据点名。
        /// </summary>
        /// <param name="node">标记节点</param>
        /// <param name="city">据点</param>
        static void ApplyCityNode(CityNode node, City city)
        {
            if (node.colorImage != null)
                node.colorImage.color = city.BelongForce != null ? city.BelongForce.Color : Color.gray;

            if (node.nameText != null)
                node.nameText.text = city.Name;
        }

        /// <summary>
        /// 窗口打开期间据点势力变动时刷新已有标记的旗色
        /// </summary>
        void RefreshCityNodeColors()
        {
            for (int i = 0; i < cityNodes.Count; i++)
            {
                CityNode node = cityNodes[i];
                if (node != null && node.city != null && node.colorImage != null)
                    node.colorImage.color = node.city.BelongForce != null ? node.city.BelongForce.Color : Color.gray;
            }
        }

        /// <summary>
        /// 把据点摆到地图上：与 <see cref="OnClickMap"/> 的换算**严格互逆**，
        /// 保证"点在标记上"与"点到地图同一点"落到同一个世界坐标。
        ///
        /// <para>
        /// 贴图约定（见 <see cref="MapStrategyMap"/>）：一格一像素，纹理 u 轴是格列
        /// <c>city.x</c>，v 轴翻转后是格行 <c>city.y</c>。
        /// 世界坐标则是**转置**的：世界 Z 随列走、世界 X 随行走，奇数列还多半个格的错位
        /// （出处：Framework/Hex/Hex.cs:270-275 的 <c>HexToPixel</c> 与
        /// Hex.cs:312-316 的 <c>CoordsToPosition</c>）。所以横向用 <c>city.x</c>、
        /// 纵向用 <c>city.y</c> —— 与 <see cref="UIScenarioCityMap"/> 的摆法一致。
        /// </para>
        /// </summary>
        void LayoutCityNodes()
        {
            if (mapImage == null || cityNodes.Count == 0)
                return;

            MapRender mapRender = MapRender.Instance;
            MapGrid grid = mapRender != null ? mapRender.mapGrid : null;
            if (grid == null)
                return;

            // 贴图宽高 = 地格列数 / 行数，所以直接按格数归一化
            int cellsX = grid.bounds.x;
            int cellsY = grid.bounds.y;
            if (cellsX <= 0 || cellsY <= 0)
                return;

            RectTransform imageRect = mapImage.rectTransform;
            Vector2 size = imageRect.rect.size;
            if (size.x <= 0f || size.y <= 0f)
                return;

            // 标记挂在 mapArea 下，而 mapImage 上有 AspectRatioFitter 会改变自身尺寸与位置，
            // 所以用坐标变换把"贴图上的点"换算到父节点空间，不能直接拿 anchoredPosition 相加。
            RectTransform parentRect = mapArea != null ? mapArea : imageRect.parent as RectTransform;
            if (parentRect == null)
                return;

            for (int i = 0; i < cityNodes.Count; i++)
            {
                CityNode node = cityNodes[i];
                if (node.rect == null || node.city == null)
                    continue;

                int col = node.city.x;
                int row = node.city.y;

                // u：0~1 左→右（格列）；v：0~1 上→下（格行，含奇数列的半格错位）
                float u = (col + 0.5f) / cellsX;
                float v = (row + (col & 1) * 0.5f + 0.5f) / cellsY;

                Vector2 local = new Vector2(
                    u * size.x - size.x * 0.5f,
                    size.y * 0.5f - v * size.y);

                if (parentRect == imageRect)
                {
                    node.rect.anchoredPosition = local;
                }
                else
                {
                    UnityEngine.Vector3 worldPoint = imageRect.TransformPoint(new UnityEngine.Vector3(local.x, local.y, 0f));
                    UnityEngine.Vector3 inParent = parentRect.InverseTransformPoint(worldPoint);
                    node.rect.localPosition = new UnityEngine.Vector3(inParent.x, inParent.y, node.rect.localPosition.z);
                }
            }
        }

        /// <summary>
        /// 回收已生成的据点标记到对象池（模板本身不动）
        /// </summary>
        void ClearCityNodes()
        {
            for (int i = 0; i < cityNodes.Count; i++)
            {
                CityNode node = cityNodes[i];
                if (node == null || node.rect == null)
                    continue;

                node.city = null;
                node.rect.gameObject.SetActive(false);
                int kind = node.templateKind;
                if (kind >= 0 && kind < nodePools.Length)
                    nodePools[kind].Push(node);
            }
            cityNodes.Clear();
        }

        /// <summary>
        /// 销毁窗口时彻底清理对象池中的所有据点实例
        /// </summary>
        protected override void OnDestroy()
        {
            // 模板派生的材质由 UGUI 管理，只销毁窗口直接创建的实例。
            if (atlas != null) Destroy(atlas);
            // 序列化按钮由预制体维护，不能把它和动态克隆一起销毁。
            if (clonedButton != null) Destroy(clonedButton.gameObject);
            foreach (var t in forceNames)
                if (t != null) Destroy(t.gameObject);
            forceNames.Clear();
            base.OnDestroy();
            for (int i = 0; i < cityNodes.Count; i++)
            {
                if (cityNodes[i] != null && cityNodes[i].rect != null)
                    Destroy(cityNodes[i].rect.gameObject);
            }
            cityNodes.Clear();

            for (int k = 0; k < nodePools.Length; k++)
            {
                Stack<CityNode> pool = nodePools[k];
                while (pool.Count > 0)
                {
                    CityNode node = pool.Pop();
                    if (node != null && node.rect != null)
                        Destroy(node.rect.gameObject);
                }
            }
        }

        /// <summary>
        /// 关闭窗口时清掉运行时标记，避免池化复用时残留
        /// </summary>
        public override void OnClose()
        {
            // 恢复提示并取消单击计时，避免再次打开时跳往上次点击位置。
            Hover(null);
            ResetView();
            foreach (var t in forceNames) t.gameObject.SetActive(false);
            base.OnClose();
            ClearCityNodes();
        }

        /// <summary>
        /// 关闭窗口
        /// </summary>
        void OnCloseClick()
        {
            Window.Instance.Close("window_strategy_map");
        }
    }
}
