using System;
using System.Collections.Generic;
using Sango.Core;
using Sango.Loader;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Sango.UI
{
    /// <summary>
    /// 肖像编辑器窗口（纯代码动态构建 UGUI，无需修改/重打 Content.pkg）。
    /// 支持从相册/本地选择图片，交互式裁剪编辑：
    ///   - 半身像 (240x240) -> CustomEdit/Assets/Face/{id}_1.png
    ///   - 头像   (64x80)   -> CustomEdit/Assets/Face/{id}_2.png
    ///   - 暴击图 (512x512) -> CustomEdit/Assets/CriticalImage/{id}.png
    /// 并自动维护 CustomEdit/Data/FaceConfig.json，保存后热刷新缓存立即可用。
    /// </summary>
    public sealed class UIPortraitEditor : UGUIWindow
    {
        public enum EditTab
        {
            HalfBody = 0,
            Avatar = 1,
            Critical = 2
        }

        private const string CityWindowAsset = "Assets/UI/Prefab/window_information_city.prefab";

        private static readonly Color BgMask = new Color(0.02f, 0.04f, 0.06f, 0.72f);
        private static readonly Color PanelBg = new Color(0.06f, 0.13f, 0.18f, 0.96f);
        private static readonly Color CardBg = new Color(0.09f, 0.19f, 0.25f, 0.92f);
        private static readonly Color CardSelectedBg = new Color(0.18f, 0.36f, 0.44f, 0.98f);
        private static readonly Color ViewportBg = new Color(0.03f, 0.06f, 0.09f, 1f);
        private static readonly Color BorderGold = new Color(0.76f, 0.62f, 0.32f, 0.9f);
        private static readonly Color BorderSubtle = new Color(0.32f, 0.46f, 0.54f, 0.7f);
        private static readonly Color TextPrimary = new Color(0.95f, 0.94f, 0.90f, 1f);
        private static readonly Color TextMuted = new Color(0.68f, 0.76f, 0.80f, 1f);
        private static readonly Color TextGold = new Color(0.94f, 0.80f, 0.46f, 1f);
        private static readonly Color AccentPrimary = new Color(0.16f, 0.46f, 0.56f, 1f);
        private static readonly Color AccentGold = new Color(0.68f, 0.49f, 0.16f, 1f);
        private static readonly Color AccentDanger = new Color(0.56f, 0.20f, 0.20f, 1f);
        private static readonly Color StatusOk = new Color(0.50f, 0.92f, 0.56f, 1f);
        private static readonly Color StatusErr = new Color(0.98f, 0.48f, 0.45f, 1f);

        private sealed class SlotState
        {
            public Texture2D texture;
            public PortraitCropParams crop;
            public readonly int targetW;
            public readonly int targetH;
            public string sourcePath;

            public SlotState(int w, int h, PortraitCropParams defaultCrop)
            {
                targetW = w;
                targetH = h;
                crop = defaultCrop;
            }
        }

        private sealed class ListEntryView
        {
            public int headId;
            public GameCustomEdit.HeadSexType sexType;
            public Image bg;
            public RawImage thumb;
            public Texture2D ownedThumb;
        }

        /// <summary>
        /// 视口拖拽 / 滚轮 / 双指触控缩放输入组件。
        /// </summary>
        public sealed class PortraitViewportInput : MonoBehaviour, IBeginDragHandler, IDragHandler, IScrollHandler
        {
            public Action<Vector2> onDragDelta;
            public Action<float> onZoomDelta;

            private Vector2 lastLocalPos;
            private bool hasLocalPos;
            private Vector2 lastDragPos;
            private bool pinching;
            private float lastPinchDist;

            public void OnBeginDrag(PointerEventData eventData)
            {
                lastDragPos = eventData.position;
                RectTransform rt = transform as RectTransform;
                hasLocalPos = rt != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    rt, eventData.position, eventData.pressEventCamera, out lastLocalPos);
            }

            public void OnDrag(PointerEventData eventData)
            {
                if (Input.touchCount >= 2) return;
                RectTransform rt = transform as RectTransform;
                Vector2 delta;
                if (rt != null && hasLocalPos && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    rt, eventData.position, eventData.pressEventCamera, out Vector2 curLocalPos))
                {
                    delta = curLocalPos - lastLocalPos;
                    lastLocalPos = curLocalPos;
                    lastDragPos = eventData.position;
                }
                else
                {
                    Canvas canvas = GetComponentInParent<Canvas>();
                    float scaleFactor = (canvas != null && canvas.scaleFactor > 0.0001f) ? canvas.scaleFactor : 1f;
                    delta = (eventData.position - lastDragPos) / scaleFactor;
                    lastDragPos = eventData.position;
                }
                onDragDelta?.Invoke(delta);
            }

            public void OnScroll(PointerEventData eventData)
            {
                if (Mathf.Abs(eventData.scrollDelta.y) > 0.001f)
                    onZoomDelta?.Invoke(eventData.scrollDelta.y * 0.15f);
            }

            private void Update()
            {
                if (Input.touchCount == 2)
                {
                    Touch t0 = Input.GetTouch(0);
                    Touch t1 = Input.GetTouch(1);
                    float dist = Vector2.Distance(t0.position, t1.position);
                    if (!pinching)
                    {
                        pinching = true;
                        lastPinchDist = dist;
                    }
                    else if (lastPinchDist > 1f)
                    {
                        float diff = dist - lastPinchDist;
                        lastPinchDist = dist;
                        if (Mathf.Abs(diff) > 0.5f)
                            onZoomDelta?.Invoke(diff * 0.006f);
                    }
                }
                else
                {
                    pinching = false;
                }
            }
        }

        private Action<int> onPortraitSaved;
        private Font font;
        private int uiLayer;

        private readonly SlotState halfBody = new SlotState(
            PortraitImageProcessor.HalfBodyWidth,
            PortraitImageProcessor.HalfBodyHeight,
            PortraitCropParams.DefaultHalfBody());

        private readonly SlotState avatar = new SlotState(
            PortraitImageProcessor.AvatarWidth,
            PortraitImageProcessor.AvatarHeight,
            PortraitCropParams.DefaultAvatar());

        private readonly SlotState critical = new SlotState(
            PortraitImageProcessor.CriticalWidth,
            PortraitImageProcessor.CriticalHeight,
            PortraitCropParams.DefaultCritical());

        private readonly HashSet<Texture2D> ownedTextures = new HashSet<Texture2D>();
        private readonly List<ListEntryView> entryViews = new List<ListEntryView>();

        private EditTab currentTab = EditTab.HalfBody;
        private bool syncCriticalFromHalfBody = true;
        private GameCustomEdit.HeadSexType currentSex = GameCustomEdit.HeadSexType.Male;
        private int editingExistingId = -1;
        private bool updatingUi;

        // UI 引用
        private Text listTitleText;
        private RectTransform listContent;
        private RectTransform viewportFrame;
        private RawImage viewportImage;
        private Text viewportHint;
        private GameObject guidePortraitOverlay;
        private Button[] tabButtons = new Button[3];
        private Image[] tabBgs = new Image[3];
        private Toggle syncCriticalToggle;
        private Slider zoomSlider;
        private Text zoomValueText;
        private Button flipButton;
        private Image flipButtonBg;

        private RawImage previewHalf;
        private RawImage previewAvatar;
        private RawImage previewCrit;

        private InputField idInput;
        private Button maleButton;
        private Button femaleButton;
        private Image maleButtonBg;
        private Image femaleButtonBg;
        private Text pathHintText;
        private Text statusText;
        private Button deleteButton;

        public EditTab CurrentTab => currentTab;
        public bool SyncCriticalFromHalfBody => syncCriticalFromHalfBody;

        /// <summary>
        /// 打开肖像编辑器窗口（复用 UIRoot 上已有实例或新建）。
        /// </summary>
        public static UIPortraitEditor Open(Action<int> onPortraitSaved = null, int initialHeadId = -1)
        {
            RectTransform parent = Game.Instance != null ? Game.Instance.UIRoot : null;
            if (parent == null)
            {
                var canvas = UnityEngine.Object.FindObjectOfType<Canvas>();
                if (canvas != null) parent = canvas.transform as RectTransform;
            }
            if (parent == null)
            {
                Log.Warning("UIPortraitEditor.Open: 找不到 UIRoot");
                return null;
            }

            Transform existing = parent.Find("UIPortraitEditor");
            UIPortraitEditor editor;
            if (existing != null && existing.TryGetComponent<UIPortraitEditor>(out editor))
            {
                editor.onPortraitSaved = onPortraitSaved;
                editor.gameObject.SetActive(true);
                editor.transform.SetAsLastSibling();
                editor.IsOpen = true;
                editor.RefreshEntryList();
                if (initialHeadId > 0 && editor.TrySelectExisting(initialHeadId))
                    return editor;
                editor.StartNewPortrait();
                return editor;
            }

            return Create(parent, onPortraitSaved, initialHeadId);
        }

        public static UIPortraitEditor Create(RectTransform parent, Action<int> onPortraitSaved = null, int initialHeadId = -1)
        {
            GameObject go = new GameObject("UIPortraitEditor", typeof(RectTransform));
            try
            {
                go.transform.SetParent(parent, false);
                int layer = LayerMask.NameToLayer("UI");
                go.layer = layer >= 0 ? layer : parent.gameObject.layer;

                var editor = go.AddComponent<UIPortraitEditor>();
                editor.uiLayer = go.layer;
                editor.onPortraitSaved = onPortraitSaved;
                editor.Build();
                editor.IsOpen = true;
                editor.RefreshEntryList();
                if (initialHeadId <= 0 || !editor.TrySelectExisting(initialHeadId))
                    editor.StartNewPortrait();
                return editor;
            }
            catch
            {
                go.SetActive(false);
                PortraitImageProcessor.DestroyTemp(go);
                throw;
            }
        }

        private void Update()
        {
            if (IsOpen && Input.GetKeyDown(KeyCode.Escape))
                Close();
        }

        public override void Close()
        {
            IsOpen = false;
            ClearDisplayedTextures();
            ReleaseAllOwnedTextures();
            ClearEntryListViews();
            gameObject.SetActive(false);
            OnClose();
        }

        private void ClearDisplayedTextures()
        {
            if (viewportImage != null)
            {
                viewportImage.texture = null;
                viewportImage.enabled = false;
            }
            if (previewHalf != null)
            {
                previewHalf.texture = null;
                previewHalf.enabled = false;
            }
            if (previewAvatar != null)
            {
                previewAvatar.texture = null;
                previewAvatar.enabled = false;
            }
            if (previewCrit != null)
            {
                previewCrit.texture = null;
                previewCrit.enabled = false;
            }
        }

        private void ClearEntryListViews()
        {
            ReleaseListThumbnails();
            if (listContent != null)
            {
                for (int i = listContent.childCount - 1; i >= 0; i--)
                    PortraitImageProcessor.DestroyTemp(listContent.GetChild(i).gameObject);
            }
            entryViews.Clear();
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            ReleaseAllOwnedTextures();
            ReleaseListThumbnails();
        }

        #region 构建 UI
        private void Build()
        {
            RectTransform root = (RectTransform)transform;
            Stretch(root);

            font = ResolveFont();

            Canvas canvas = gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingLayerName = "Normal";
            canvas.sortingOrder = 1100;
            gameObject.AddComponent<GraphicRaycaster>();

            // 背景遮罩（拦截点击穿透）
            var mask = CreateImage(root, "Mask", BgMask, true);
            Stretch(mask.rectTransform);

            // 主面板（适配 1024x768 基准分辨率）
            RectTransform panel = CreateRect(root, "Panel");
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
            panel.pivot = new Vector2(0.5f, 0.5f);
            panel.sizeDelta = new Vector2(960f, 670f);
            panel.anchoredPosition = Vector2.zero;

            var panelBg = panel.gameObject.AddComponent<Image>();
            panelBg.color = PanelBg;
            AddOutline(panel.gameObject, BorderGold, 2f);

            BuildHeader(panel);
            BuildLeftColumn(panel);
            BuildCenterColumn(panel);
            BuildRightColumn(panel);

            SwitchTab(EditTab.HalfBody);
            RefreshSexButtons();
            RefreshPathHint();
        }

        private void BuildHeader(RectTransform panel)
        {
            RectTransform header = CreateRect(panel, "Header");
            header.anchorMin = new Vector2(0f, 1f);
            header.anchorMax = new Vector2(1f, 1f);
            header.pivot = new Vector2(0.5f, 1f);
            header.anchoredPosition = Vector2.zero;
            header.sizeDelta = new Vector2(0f, 48f);

            var bg = header.gameObject.AddComponent<Image>();
            bg.color = new Color(0.04f, 0.09f, 0.13f, 0.98f);

            var line = CreateImage(header, "Divider", BorderGold, false);
            line.rectTransform.anchorMin = new Vector2(0f, 0f);
            line.rectTransform.anchorMax = new Vector2(1f, 0f);
            line.rectTransform.pivot = new Vector2(0.5f, 0f);
            line.rectTransform.sizeDelta = new Vector2(0f, 1.5f);

            Text title = CreateText(header, "Title", "肖像编辑器", 22, TextGold, TextAnchor.MiddleLeft);
            title.rectTransform.anchorMin = new Vector2(0f, 0f);
            title.rectTransform.anchorMax = new Vector2(0.6f, 1f);
            title.rectTransform.offsetMin = new Vector2(20f, 0f);
            title.rectTransform.offsetMax = Vector2.zero;

            Text subTitle = CreateText(header, "SubTitle", "编辑头像 / 半身像 / 暴击图，自动写入 CustomEdit 与 FaceConfig", 12, TextMuted, TextAnchor.MiddleLeft);
            subTitle.rectTransform.anchorMin = new Vector2(0f, 0f);
            subTitle.rectTransform.anchorMax = new Vector2(0.85f, 1f);
            subTitle.rectTransform.offsetMin = new Vector2(150f, 0f);
            subTitle.rectTransform.offsetMax = Vector2.zero;

            Button closeBtn = CreateButton(header, "CloseBtn", "关闭", AccentDanger, out _, 14);
            RectTransform cr = (RectTransform)closeBtn.transform;
            cr.anchorMin = cr.anchorMax = new Vector2(1f, 0.5f);
            cr.pivot = new Vector2(1f, 0.5f);
            cr.anchoredPosition = new Vector2(-14f, 0f);
            cr.sizeDelta = new Vector2(72f, 30f);
            closeBtn.onClick.AddListener(Close);
        }

        private void BuildLeftColumn(RectTransform panel)
        {
            RectTransform col = CreateRect(panel, "LeftColumn");
            col.anchorMin = new Vector2(0f, 0f);
            col.anchorMax = new Vector2(0f, 1f);
            col.pivot = new Vector2(0f, 0.5f);
            col.offsetMin = new Vector2(14f, 14f);
            col.offsetMax = new Vector2(219f, -60f);

            col.gameObject.AddComponent<Image>().color = new Color(0.04f, 0.10f, 0.14f, 0.9f);
            AddOutline(col.gameObject, BorderSubtle, 1f);

            listTitleText = CreateText(col, "ListTitle", "自建肖像列表", 15, TextGold, TextAnchor.MiddleLeft);
            listTitleText.rectTransform.anchorMin = new Vector2(0f, 1f);
            listTitleText.rectTransform.anchorMax = new Vector2(1f, 1f);
            listTitleText.rectTransform.pivot = new Vector2(0.5f, 1f);
            listTitleText.rectTransform.offsetMin = new Vector2(10f, -32f);
            listTitleText.rectTransform.offsetMax = new Vector2(-10f, -6f);

            Button newBtn = CreateButton(col, "NewPortraitBtn", "+ 新建肖像", AccentPrimary, out _, 14);
            RectTransform nr = (RectTransform)newBtn.transform;
            nr.anchorMin = new Vector2(0f, 1f);
            nr.anchorMax = new Vector2(1f, 1f);
            nr.pivot = new Vector2(0.5f, 1f);
            nr.offsetMin = new Vector2(10f, -68f);
            nr.offsetMax = new Vector2(-10f, -36f);
            newBtn.onClick.AddListener(StartNewPortrait);

            // ScrollRect
            RectTransform scrollGo = CreateRect(col, "Scroll");
            scrollGo.anchorMin = new Vector2(0f, 0f);
            scrollGo.anchorMax = new Vector2(1f, 1f);
            scrollGo.offsetMin = new Vector2(8f, 48f);
            scrollGo.offsetMax = new Vector2(-8f, -76f);
            scrollGo.gameObject.AddComponent<Image>().color = new Color(0.03f, 0.07f, 0.10f, 0.85f);

            ScrollRect scroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 24f;

            RectTransform vp = CreateRect(scrollGo, "Viewport");
            Stretch(vp);
            vp.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = vp;

            listContent = CreateRect(vp, "Content");
            listContent.anchorMin = new Vector2(0f, 1f);
            listContent.anchorMax = new Vector2(1f, 1f);
            listContent.pivot = new Vector2(0.5f, 1f);
            listContent.anchoredPosition = Vector2.zero;
            listContent.sizeDelta = new Vector2(0f, 0f);

            var vlg = listContent.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 6f;
            vlg.padding = new RectOffset(6, 6, 6, 6);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var csf = listContent.gameObject.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = listContent;

            deleteButton = CreateButton(col, "DeleteBtn", "删除选中", AccentDanger, out _, 13);
            RectTransform dr = (RectTransform)deleteButton.transform;
            dr.anchorMin = new Vector2(0f, 0f);
            dr.anchorMax = new Vector2(1f, 0f);
            dr.pivot = new Vector2(0.5f, 0f);
            dr.offsetMin = new Vector2(10f, 10f);
            dr.offsetMax = new Vector2(-10f, 40f);
            deleteButton.onClick.AddListener(OnDeleteClicked);
        }

        private void BuildCenterColumn(RectTransform panel)
        {
            RectTransform col = CreateRect(panel, "CenterColumn");
            col.anchorMin = new Vector2(0f, 0f);
            col.anchorMax = new Vector2(0f, 1f);
            col.pivot = new Vector2(0f, 0.5f);
            col.offsetMin = new Vector2(229f, 14f);
            col.offsetMax = new Vector2(659f, -60f);

            col.gameObject.AddComponent<Image>().color = new Color(0.04f, 0.10f, 0.14f, 0.9f);
            AddOutline(col.gameObject, BorderSubtle, 1f);

            // 三页签
            string[] tabLabels = { "半身像 (240×240)", "头像 (64×80)", "暴击图 (512×512)" };
            for (int i = 0; i < 3; i++)
            {
                int tabIdx = i;
                tabButtons[i] = CreateButton(col, $"Tab_{i}", tabLabels[i], CardBg, out tabBgs[i], 13);
                RectTransform tr = (RectTransform)tabButtons[i].transform;
                tr.anchorMin = new Vector2(i / 3f, 1f);
                tr.anchorMax = new Vector2((i + 1) / 3f, 1f);
                tr.pivot = new Vector2(0.5f, 1f);
                tr.offsetMin = new Vector2(8f + (i == 0 ? 0f : -2f), -44f);
                tr.offsetMax = new Vector2(-8f + (i == 2 ? 0f : 2f), -10f);
                tabButtons[i].onClick.AddListener(() => SwitchTab((EditTab)tabIdx));
            }

            // 暴击图同步开关（仅在暴击图页签可见）
            syncCriticalToggle = CreateToggle(col, "SyncCriticalToggle", "同步半身像高清导出 (512×512)", syncCriticalFromHalfBody);
            RectTransform str = (RectTransform)syncCriticalToggle.transform;
            str.anchorMin = new Vector2(0.5f, 1f);
            str.anchorMax = new Vector2(0.5f, 1f);
            str.pivot = new Vector2(0.5f, 1f);
            str.anchoredPosition = new Vector2(0f, -52f);
            str.sizeDelta = new Vector2(280f, 24f);
            syncCriticalToggle.onValueChanged.AddListener(OnSyncCriticalChanged);

            // 裁剪视口外框
            viewportFrame = CreateRect(col, "CropViewport");
            viewportFrame.anchorMin = viewportFrame.anchorMax = new Vector2(0.5f, 0.5f);
            viewportFrame.pivot = new Vector2(0.5f, 0.5f);
            viewportFrame.anchoredPosition = new Vector2(0f, 32f);
            viewportFrame.sizeDelta = new Vector2(310f, 310f);
            viewportFrame.gameObject.AddComponent<Image>().color = ViewportBg;
            viewportFrame.gameObject.AddComponent<RectMask2D>();
            AddOutline(viewportFrame.gameObject, BorderGold, 2f);

            RectTransform imgGo = CreateRect(viewportFrame, "Image");
            Stretch(imgGo);
            viewportImage = imgGo.gameObject.AddComponent<RawImage>();
            viewportImage.color = Color.white;
            viewportImage.raycastTarget = false;
            viewportImage.enabled = false;

            // 辅助线：三分构图与头像框
            guidePortraitOverlay = CreateRect(viewportFrame, "Guides").gameObject;
            Stretch((RectTransform)guidePortraitOverlay.transform);
            BuildGuides((RectTransform)guidePortraitOverlay.transform);

            viewportHint = CreateText(
                viewportFrame,
                "Hint",
                "点击下方「从相册选择图片」导入照片\n支持拖拽移动、滚轮/双指缩放",
                14,
                TextMuted,
                TextAnchor.MiddleCenter);
            Stretch(viewportHint.rectTransform);
            viewportHint.raycastTarget = false;

            var input = viewportFrame.gameObject.AddComponent<PortraitViewportInput>();
            input.onDragDelta = OnViewportDrag;
            input.onZoomDelta = OnViewportZoomDelta;

            // 工具区（底部）
            Button pickBtn = CreateButton(col, "PickImageBtn", "从相册选择图片", AccentGold, out _, 15);
            RectTransform pkr = (RectTransform)pickBtn.transform;
            pkr.anchorMin = new Vector2(0.5f, 0f);
            pkr.anchorMax = new Vector2(0.5f, 0f);
            pkr.pivot = new Vector2(0.5f, 0f);
            pkr.anchoredPosition = new Vector2(0f, 118f);
            pkr.sizeDelta = new Vector2(220f, 38f);
            pickBtn.onClick.AddListener(OnPickImageClicked);

            // 缩放条
            RectTransform zoomRow = CreateRect(col, "ZoomRow");
            zoomRow.anchorMin = new Vector2(0f, 0f);
            zoomRow.anchorMax = new Vector2(1f, 0f);
            zoomRow.pivot = new Vector2(0.5f, 0f);
            zoomRow.offsetMin = new Vector2(20f, 68f);
            zoomRow.offsetMax = new Vector2(-20f, 102f);

            Text zLabel = CreateText(zoomRow, "Label", "缩放", 13, TextPrimary, TextAnchor.MiddleLeft);
            zLabel.rectTransform.anchorMin = new Vector2(0f, 0f);
            zLabel.rectTransform.anchorMax = new Vector2(0f, 1f);
            zLabel.rectTransform.pivot = new Vector2(0f, 0.5f);
            zLabel.rectTransform.sizeDelta = new Vector2(40f, 0f);

            Button zMinus = CreateButton(zoomRow, "ZoomMinus", "-", CardBg, out _, 16);
            RectTransform zmr = (RectTransform)zMinus.transform;
            zmr.anchorMin = zmr.anchorMax = new Vector2(0f, 0.5f);
            zmr.pivot = new Vector2(0f, 0.5f);
            zmr.anchoredPosition = new Vector2(42f, 0f);
            zmr.sizeDelta = new Vector2(28f, 26f);
            zMinus.onClick.AddListener(() => AdjustZoom(-0.2f));

            zoomSlider = CreateSlider(zoomRow, "ZoomSlider", PortraitImageProcessor.MinZoom, PortraitImageProcessor.MaxZoom);
            RectTransform zsr = (RectTransform)zoomSlider.transform;
            zsr.anchorMin = new Vector2(0f, 0.5f);
            zsr.anchorMax = new Vector2(1f, 0.5f);
            zsr.offsetMin = new Vector2(78f, -12f);
            zsr.offsetMax = new Vector2(-94f, 12f);
            zoomSlider.onValueChanged.AddListener(OnZoomSliderChanged);

            Button zPlus = CreateButton(zoomRow, "ZoomPlus", "+", CardBg, out _, 16);
            RectTransform zpr = (RectTransform)zPlus.transform;
            zpr.anchorMin = zpr.anchorMax = new Vector2(1f, 0.5f);
            zpr.pivot = new Vector2(1f, 0.5f);
            zpr.anchoredPosition = new Vector2(-58f, 0f);
            zpr.sizeDelta = new Vector2(28f, 26f);
            zPlus.onClick.AddListener(() => AdjustZoom(0.2f));

            zoomValueText = CreateText(zoomRow, "Value", "1.00x", 13, TextGold, TextAnchor.MiddleRight);
            zoomValueText.rectTransform.anchorMin = new Vector2(1f, 0f);
            zoomValueText.rectTransform.anchorMax = new Vector2(1f, 1f);
            zoomValueText.rectTransform.pivot = new Vector2(1f, 0.5f);
            zoomValueText.rectTransform.sizeDelta = new Vector2(54f, 0f);

            // 快捷按钮行
            RectTransform toolRow = CreateRect(col, "ToolRow");
            toolRow.anchorMin = new Vector2(0f, 0f);
            toolRow.anchorMax = new Vector2(1f, 0f);
            toolRow.pivot = new Vector2(0.5f, 0f);
            toolRow.offsetMin = new Vector2(20f, 18f);
            toolRow.offsetMax = new Vector2(-20f, 54f);

            flipButton = CreateButton(toolRow, "FlipBtn", "水平翻转", CardBg, out flipButtonBg, 13);
            PlaceHorizontalRowButton((RectTransform)flipButton.transform, 0, 3);
            flipButton.onClick.AddListener(OnFlipClicked);

            Button resetBtn = CreateButton(toolRow, "ResetBtn", "重置裁切", CardBg, out _, 13);
            PlaceHorizontalRowButton((RectTransform)resetBtn.transform, 1, 3);
            resetBtn.onClick.AddListener(OnResetCropClicked);

            Button applyAllBtn = CreateButton(toolRow, "ApplyAllBtn", "应用到全部", AccentPrimary, out _, 13);
            PlaceHorizontalRowButton((RectTransform)applyAllBtn.transform, 2, 3);
            applyAllBtn.onClick.AddListener(OnApplyCurrentToAllClicked);
        }

        private void BuildRightColumn(RectTransform panel)
        {
            RectTransform col = CreateRect(panel, "RightColumn");
            col.anchorMin = new Vector2(0f, 0f);
            col.anchorMax = new Vector2(1f, 1f);
            col.offsetMin = new Vector2(669f, 14f);
            col.offsetMax = new Vector2(-14f, -60f);

            col.gameObject.AddComponent<Image>().color = new Color(0.04f, 0.10f, 0.14f, 0.9f);
            AddOutline(col.gameObject, BorderSubtle, 1f);

            Text prevTitle = CreateText(col, "PreviewTitle", "实时预览", 15, TextGold, TextAnchor.MiddleLeft);
            prevTitle.rectTransform.anchorMin = new Vector2(0f, 1f);
            prevTitle.rectTransform.anchorMax = new Vector2(1f, 1f);
            prevTitle.rectTransform.pivot = new Vector2(0.5f, 1f);
            prevTitle.rectTransform.offsetMin = new Vector2(12f, -32f);
            prevTitle.rectTransform.offsetMax = new Vector2(-12f, -6f);

            // 上排：半身像 110x110 + 头像 64x80
            previewHalf = CreatePreviewBox(col, "PreviewHalf", new Vector2(-56f, -104f), new Vector2(110f, 110f), "半身像 240×240");
            previewAvatar = CreatePreviewBox(col, "PreviewAvatar", new Vector2(68f, -104f), new Vector2(64f, 80f), "头像 64×80");

            // 下排：暴击图 110x110
            previewCrit = CreatePreviewBox(col, "PreviewCrit", new Vector2(0f, -248f), new Vector2(110f, 110f), "暴击图 512×512");

            // 分隔线
            var sep = CreateImage(col, "Sep", BorderSubtle, false);
            sep.rectTransform.anchorMin = new Vector2(0f, 1f);
            sep.rectTransform.anchorMax = new Vector2(1f, 1f);
            sep.rectTransform.offsetMin = new Vector2(12f, -330f);
            sep.rectTransform.offsetMax = new Vector2(-12f, -329f);

            // 肖像 ID 输入
            Text idLabel = CreateText(col, "IdLabel", "肖像 ID", 13, TextPrimary, TextAnchor.MiddleLeft);
            idLabel.rectTransform.anchorMin = new Vector2(0f, 1f);
            idLabel.rectTransform.anchorMax = new Vector2(0f, 1f);
            idLabel.rectTransform.pivot = new Vector2(0f, 1f);
            idLabel.rectTransform.anchoredPosition = new Vector2(14f, -342f);
            idLabel.rectTransform.sizeDelta = new Vector2(64f, 28f);

            idInput = CreateInputField(col, "IdInput", PortraitEditorFallbackId().ToString());
            idInput.contentType = InputField.ContentType.IntegerNumber;
            RectTransform idr = (RectTransform)idInput.transform;
            idr.anchorMin = new Vector2(0f, 1f);
            idr.anchorMax = new Vector2(1f, 1f);
            idr.pivot = new Vector2(0.5f, 1f);
            idr.offsetMin = new Vector2(84f, -370f);
            idr.offsetMax = new Vector2(-14f, -342f);
            idInput.onValueChanged.AddListener(_ => RefreshPathHint());

            // 性别切换
            Text sexLabel = CreateText(col, "SexLabel", "性别分类", 13, TextPrimary, TextAnchor.MiddleLeft);
            sexLabel.rectTransform.anchorMin = new Vector2(0f, 1f);
            sexLabel.rectTransform.anchorMax = new Vector2(0f, 1f);
            sexLabel.rectTransform.pivot = new Vector2(0f, 1f);
            sexLabel.rectTransform.anchoredPosition = new Vector2(14f, -384f);
            sexLabel.rectTransform.sizeDelta = new Vector2(64f, 28f);

            maleButton = CreateButton(col, "MaleBtn", "男性", AccentPrimary, out maleButtonBg, 13);
            RectTransform mr = (RectTransform)maleButton.transform;
            mr.anchorMin = new Vector2(0f, 1f);
            mr.anchorMax = new Vector2(0f, 1f);
            mr.pivot = new Vector2(0f, 1f);
            mr.anchoredPosition = new Vector2(84f, -384f);
            mr.sizeDelta = new Vector2(84f, 28f);
            maleButton.onClick.AddListener(() => SetSex(GameCustomEdit.HeadSexType.Male));

            femaleButton = CreateButton(col, "FemaleBtn", "女性", CardBg, out femaleButtonBg, 13);
            RectTransform fr = (RectTransform)femaleButton.transform;
            fr.anchorMin = new Vector2(0f, 1f);
            fr.anchorMax = new Vector2(0f, 1f);
            fr.pivot = new Vector2(0f, 1f);
            fr.anchoredPosition = new Vector2(176f, -384f);
            fr.sizeDelta = new Vector2(84f, 28f);
            femaleButton.onClick.AddListener(() => SetSex(GameCustomEdit.HeadSexType.Female));

            // 落盘路径说明
            pathHintText = CreateText(col, "PathHint", string.Empty, 11, TextMuted, TextAnchor.UpperLeft);
            pathHintText.rectTransform.anchorMin = new Vector2(0f, 1f);
            pathHintText.rectTransform.anchorMax = new Vector2(1f, 1f);
            pathHintText.rectTransform.pivot = new Vector2(0.5f, 1f);
            pathHintText.rectTransform.offsetMin = new Vector2(14f, -492f);
            pathHintText.rectTransform.offsetMax = new Vector2(-14f, -424f);
            pathHintText.lineSpacing = 1.25f;

            // 状态文本
            statusText = CreateText(col, "StatusText", "请选择图片后点击「保存肖像」", 12, TextMuted, TextAnchor.MiddleCenter);
            statusText.rectTransform.anchorMin = new Vector2(0f, 0f);
            statusText.rectTransform.anchorMax = new Vector2(1f, 0f);
            statusText.rectTransform.pivot = new Vector2(0.5f, 0f);
            statusText.rectTransform.offsetMin = new Vector2(12f, 64f);
            statusText.rectTransform.offsetMax = new Vector2(-12f, 102f);

            // 保存 / 返回
            Button saveBtn = CreateButton(col, "SaveBtn", "保存肖像", AccentGold, out _, 15);
            RectTransform sr = (RectTransform)saveBtn.transform;
            sr.anchorMin = new Vector2(0f, 0f);
            sr.anchorMax = new Vector2(0.62f, 0f);
            sr.pivot = new Vector2(0.5f, 0f);
            sr.offsetMin = new Vector2(14f, 14f);
            sr.offsetMax = new Vector2(-4f, 54f);
            saveBtn.onClick.AddListener(OnSaveClicked);

            Button backBtn = CreateButton(col, "BackBtn", "返回", CardBg, out _, 14);
            RectTransform br = (RectTransform)backBtn.transform;
            br.anchorMin = new Vector2(0.62f, 0f);
            br.anchorMax = new Vector2(1f, 0f);
            br.pivot = new Vector2(0.5f, 0f);
            br.offsetMin = new Vector2(4f, 14f);
            br.offsetMax = new Vector2(-14f, 54f);
            backBtn.onClick.AddListener(Close);
        }

        private void BuildGuides(RectTransform parent)
        {
            Color guideColor = new Color(1f, 0.9f, 0.55f, 0.28f);
            float[] thirds = { 1f / 3f, 2f / 3f };
            for (int i = 0; i < thirds.Length; i++)
            {
                var v = CreateImage(parent, $"V{i}", guideColor, false);
                v.rectTransform.anchorMin = new Vector2(thirds[i], 0f);
                v.rectTransform.anchorMax = new Vector2(thirds[i], 1f);
                v.rectTransform.sizeDelta = new Vector2(1f, 0f);

                var h = CreateImage(parent, $"H{i}", guideColor, false);
                h.rectTransform.anchorMin = new Vector2(0f, thirds[i]);
                h.rectTransform.anchorMax = new Vector2(1f, thirds[i]);
                h.rectTransform.sizeDelta = new Vector2(0f, 1f);
            }
        }

        private RawImage CreatePreviewBox(RectTransform parent, string name, Vector2 pos, Vector2 size, string caption)
        {
            RectTransform holder = CreateRect(parent, name);
            holder.anchorMin = holder.anchorMax = new Vector2(0.5f, 1f);
            holder.pivot = new Vector2(0.5f, 0.5f);
            holder.anchoredPosition = pos;
            holder.sizeDelta = size;
            holder.gameObject.AddComponent<Image>().color = ViewportBg;
            AddOutline(holder.gameObject, BorderGold, 1.5f);

            RectTransform imgRect = CreateRect(holder, "Raw");
            Stretch(imgRect);
            RawImage raw = imgRect.gameObject.AddComponent<RawImage>();
            raw.color = Color.white;
            raw.enabled = false;

            Text cap = CreateText(holder, "Caption", caption, 11, TextMuted, TextAnchor.UpperCenter);
            cap.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            cap.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            cap.rectTransform.pivot = new Vector2(0.5f, 1f);
            cap.rectTransform.anchoredPosition = new Vector2(0f, -4f);
            cap.rectTransform.sizeDelta = new Vector2(130f, 18f);
            return raw;
        }
        #endregion

        #region 业务操作
        private int PortraitEditorFallbackId()
        {
            return GameCustomEdit.Instance != null
                ? GameCustomEdit.Instance.AllocateNextCustomFaceId()
                : GameCustomEdit.CustomFaceStartId;
        }

        public void SwitchTab(EditTab tab)
        {
            currentTab = tab;
            for (int i = 0; i < 3; i++)
            {
                if (tabBgs[i] != null)
                    tabBgs[i].color = i == (int)tab ? AccentPrimary : CardBg;
            }

            if (syncCriticalToggle != null)
                syncCriticalToggle.gameObject.SetActive(tab == EditTab.Critical);

            if (viewportFrame != null)
            {
                viewportFrame.sizeDelta = tab == EditTab.Avatar
                    ? new Vector2(248f, 310f)
                    : new Vector2(310f, 310f);
                viewportFrame.anchoredPosition = tab == EditTab.Critical
                    ? new Vector2(0f, 16f)
                    : new Vector2(0f, 32f);
            }

            RefreshViewportAndPreviews();
        }

        private void OnSyncCriticalChanged(bool isOn)
        {
            syncCriticalFromHalfBody = isOn;
            if (!isOn && critical.texture == null && halfBody.texture != null)
            {
                critical.texture = halfBody.texture;
                critical.crop = halfBody.crop;
                critical.sourcePath = halfBody.sourcePath;
            }
            RefreshViewportAndPreviews();
        }

        public void StartNewPortrait()
        {
            editingExistingId = -1;
            ReleaseAllOwnedTextures();

            halfBody.texture = null;
            halfBody.crop = PortraitCropParams.DefaultHalfBody();
            halfBody.sourcePath = null;

            avatar.texture = null;
            avatar.crop = PortraitCropParams.DefaultAvatar();
            avatar.sourcePath = null;

            critical.texture = null;
            critical.crop = PortraitCropParams.DefaultCritical();
            critical.sourcePath = null;

            syncCriticalFromHalfBody = true;
            if (syncCriticalToggle != null)
                syncCriticalToggle.SetIsOnWithoutNotify(true);

            if (idInput != null)
            {
                idInput.interactable = true;
                idInput.SetTextWithoutNotify(PortraitEditorFallbackId().ToString());
            }

            if (deleteButton != null)
                deleteButton.interactable = false;

            RefreshListSelection();
            RefreshViewportAndPreviews();
            RefreshPathHint();
            SetStatus("新建模式：请点击「从相册选择图片」导入照片", false);
        }

        public bool TrySelectExisting(int headId)
        {
            var entries = GameCustomEdit.Instance.GetCustomFaceEntries();
            int idx = entries.FindIndex(e => e.headId == headId);
            if (idx < 0) return false;
            LoadExistingPortrait(entries[idx].headId, entries[idx].sexType);
            return true;
        }

        private void LoadExistingPortrait(int headId, GameCustomEdit.HeadSexType sexType)
        {
            editingExistingId = headId;
            currentSex = sexType;
            RefreshSexButtons();

            ReleaseAllOwnedTextures();

            string err;
            halfBody.texture = LoadTrackedTexture(GameCustomEdit.Instance.GetCustomFaceHalfBodyPath(headId), out err);
            halfBody.crop = PortraitCropParams.DefaultHalfBody();

            avatar.texture = LoadTrackedTexture(GameCustomEdit.Instance.GetCustomFaceAvatarPath(headId), out err);
            avatar.crop = new PortraitCropParams { centerX = 0.5f, centerY = 0.5f, zoom = 1f, flipX = false };

            critical.texture = LoadTrackedTexture(GameCustomEdit.Instance.GetCustomCriticalImagePath(headId), out err);
            critical.crop = PortraitCropParams.DefaultCritical();

            // 已有独立暴击图时默认取消同步，防止误覆盖
            syncCriticalFromHalfBody = critical.texture == null;
            if (syncCriticalToggle != null)
                syncCriticalToggle.SetIsOnWithoutNotify(syncCriticalFromHalfBody);

            if (idInput != null)
            {
                idInput.SetTextWithoutNotify(headId.ToString());
                idInput.interactable = false;
            }
            if (deleteButton != null)
                deleteButton.interactable = true;

            RefreshListSelection();
            RefreshViewportAndPreviews();
            RefreshPathHint();
            SetStatus($"正在编辑自建肖像 ID: {headId}（可重新选图替换）", false);
        }

        private void OnPickImageClicked()
        {
            NativeImagePicker.PickImage(
                onSuccess: HandleImagePicked,
                onCancel: () => SetStatus("已取消选择图片", false),
                onError: err => SetStatus(err, true));
        }

        private void HandleImagePicked(string path)
        {
            Texture2D tex;
            string error;
            try
            {
                tex = LoadTrackedTexture(path, out error);
            }
            finally
            {
                CleanupPickedTempImage(path);
            }
            if (tex == null)
            {
                SetStatus(error ?? "图片加载失败", true);
                return;
            }

            bool isFirstImport = halfBody.texture == null && avatar.texture == null && critical.texture == null;
            if (isFirstImport)
            {
                halfBody.texture = tex;
                halfBody.sourcePath = path;
                halfBody.crop = PortraitCropParams.DefaultHalfBody();

                avatar.texture = tex;
                avatar.sourcePath = path;
                avatar.crop = PortraitCropParams.DefaultAvatar();

                if (!syncCriticalFromHalfBody)
                {
                    critical.texture = tex;
                    critical.sourcePath = path;
                    critical.crop = PortraitCropParams.DefaultCritical();
                }
                SetStatus("已导入图片并同步半身像与头像，可拖拽调整位置与缩放", false);
            }
            else
            {
                SlotState target = GetEditableSlot(out bool redirectedFromCritical);
                target.texture = tex;
                target.sourcePath = path;
                target.crop = target == avatar
                    ? PortraitCropParams.DefaultAvatar()
                    : PortraitCropParams.DefaultHalfBody();
                if (redirectedFromCritical)
                    SetStatus("暴击图已开启同步半身像，已替换半身像原图", false);
                else
                    SetStatus("已替换当前页签图片", false);
            }

            PruneUnusedOwnedTextures();
            RefreshViewportAndPreviews();
        }

        private void OnApplyCurrentToAllClicked()
        {
            SlotState src = GetActiveDisplaySlot();
            if (src.texture == null)
            {
                SetStatus("当前页签没有可应用的图片", true);
                return;
            }

            halfBody.texture = src.texture;
            halfBody.sourcePath = src.sourcePath;
            halfBody.crop = PortraitCropParams.DefaultHalfBody();
            halfBody.crop.flipX = src.crop.flipX;

            avatar.texture = src.texture;
            avatar.sourcePath = src.sourcePath;
            avatar.crop = PortraitCropParams.DefaultAvatar();
            avatar.crop.flipX = src.crop.flipX;

            if (!syncCriticalFromHalfBody)
            {
                critical.texture = src.texture;
                critical.sourcePath = src.sourcePath;
                critical.crop = PortraitCropParams.DefaultCritical();
                critical.crop.flipX = src.crop.flipX;
            }

            PruneUnusedOwnedTextures();
            RefreshViewportAndPreviews();
            SetStatus("已将当前图片应用到所有槽位", false);
        }

        private void OnResetCropClicked()
        {
            SlotState slot = GetEditableSlot(out _);
            if (slot == avatar)
                slot.crop = PortraitCropParams.DefaultAvatar();
            else if (slot == critical)
                slot.crop = PortraitCropParams.DefaultCritical();
            else
                slot.crop = PortraitCropParams.DefaultHalfBody();
            RefreshViewportAndPreviews();
        }

        private void OnFlipClicked()
        {
            SlotState slot = GetEditableSlot(out _);
            slot.crop.flipX = !slot.crop.flipX;
            RefreshViewportAndPreviews();
        }

        private void OnViewportDrag(Vector2 deltaPx)
        {
            SlotState slot = GetEditableSlot(out _);
            if (slot.texture == null || viewportFrame == null) return;
            Rect uv = PortraitImageProcessor.ComputeCropUVRect(
                slot.texture.width, slot.texture.height, slot.targetW, slot.targetH, ref slot.crop);
            PortraitImageProcessor.ApplyPanDelta(ref slot.crop, deltaPx, viewportFrame.rect.size, uv);
            RefreshViewportAndPreviews();
        }

        private void OnViewportZoomDelta(float delta)
        {
            AdjustZoom(delta);
        }

        private void AdjustZoom(float delta)
        {
            SlotState slot = GetEditableSlot(out _);
            if (slot.texture == null) return;
            slot.crop.zoom = Mathf.Clamp(slot.crop.zoom + delta, PortraitImageProcessor.MinZoom, PortraitImageProcessor.MaxZoom);
            RefreshViewportAndPreviews();
        }

        private void OnZoomSliderChanged(float value)
        {
            if (updatingUi) return;
            SlotState slot = GetEditableSlot(out _);
            slot.crop.zoom = Mathf.Clamp(value, PortraitImageProcessor.MinZoom, PortraitImageProcessor.MaxZoom);
            RefreshViewportAndPreviews();
        }

        private void SetSex(GameCustomEdit.HeadSexType sexType)
        {
            currentSex = sexType;
            RefreshSexButtons();
        }

        private void OnSaveClicked()
        {
            if (!TryParseHeadId(out int headId))
            {
                SetStatus("肖像 ID 必须是正整数", true);
                return;
            }

            if (halfBody.texture == null && avatar.texture == null)
            {
                SetStatus("请先从相册选择图片", true);
                return;
            }

            Texture2D srcHalf = halfBody.texture != null ? halfBody.texture : avatar.texture;
            PortraitCropParams cropHalf = halfBody.texture != null ? halfBody.crop : PortraitCropParams.DefaultHalfBody();

            Texture2D srcAvatar = avatar.texture != null ? avatar.texture : halfBody.texture;
            PortraitCropParams cropAvatar = avatar.texture != null ? avatar.crop : PortraitCropParams.DefaultAvatar();

            Texture2D srcCrit = (!syncCriticalFromHalfBody && critical.texture != null) ? critical.texture : srcHalf;
            PortraitCropParams cropCrit = (!syncCriticalFromHalfBody && critical.texture != null) ? critical.crop : cropHalf;

            Texture2D halfTex = null;
            Texture2D avatarTex = null;
            Texture2D critTex = null;
            try
            {
                halfTex = PortraitImageProcessor.RenderCropToTexture2D(srcHalf, PortraitImageProcessor.HalfBodyWidth, PortraitImageProcessor.HalfBodyHeight, cropHalf);
                avatarTex = PortraitImageProcessor.RenderCropToTexture2D(srcAvatar, PortraitImageProcessor.AvatarWidth, PortraitImageProcessor.AvatarHeight, cropAvatar);
                critTex = PortraitImageProcessor.RenderCropToTexture2D(srcCrit, PortraitImageProcessor.CriticalWidth, PortraitImageProcessor.CriticalHeight, cropCrit);

                byte[] halfPng = PortraitImageProcessor.EncodePng(halfTex);
                byte[] avatarPng = PortraitImageProcessor.EncodePng(avatarTex);
                byte[] critPng = PortraitImageProcessor.EncodePng(critTex);

                GameCustomEdit.Instance.SaveCustomPortrait(headId, currentSex, halfPng, avatarPng, critPng);
                editingExistingId = headId;
                if (idInput != null)
                {
                    idInput.SetTextWithoutNotify(headId.ToString());
                    idInput.interactable = false;
                }
                if (deleteButton != null)
                    deleteButton.interactable = true;

                RefreshEntryList();
                RefreshPathHint();
                SetStatus($"保存成功！ID: {headId}（已更新 FaceConfig.json）", false, true);
                onPortraitSaved?.Invoke(headId);
            }
            catch (Exception e)
            {
                Log.Error("保存自建肖像失败: " + e);
                SetStatus("保存失败: " + e.Message, true);
            }
            finally
            {
                PortraitImageProcessor.DestroyTemp(halfTex);
                PortraitImageProcessor.DestroyTemp(avatarTex);
                PortraitImageProcessor.DestroyTemp(critTex);
            }
        }

        private void OnDeleteClicked()
        {
            RequestDeletePortrait(editingExistingId);
        }

        private void RequestDeletePortrait(int idToDelete)
        {
            if (idToDelete <= 0) return;
            string msg = $"确定删除本地自制肖像 ID: {idToDelete} 吗？\n删除后对应头像、半身像、暴击图文件及 FaceConfig 配置将一并移除。";
            List<string> usingNames = GameCustomEdit.Instance != null
                ? GameCustomEdit.Instance.GetCustomPersonNamesUsingHead(idToDelete)
                : null;
            if (usingNames != null && usingNames.Count > 0)
            {
                msg += $"\n\n注意：以下自建武将正在使用该肖像：{string.Join("、", usingNames)}（删除后将回退默认显示）。";
            }

            if (GameDialog.Instance != null)
            {
                GameDialog.Instance.Open(
                    GameDialog.DialogStyle.Normal,
                    msg,
                    () => ExecuteDelete(idToDelete));
            }
            else
            {
                ExecuteDelete(idToDelete);
            }
        }

        private void ExecuteDelete(int idToDelete)
        {
            GameCustomEdit.Instance.DeleteCustomPortrait(idToDelete);
            RefreshEntryList();
            if (editingExistingId == idToDelete)
                StartNewPortrait();
            SetStatus($"已删除本地自制肖像 ID: {idToDelete}", false);
            onPortraitSaved?.Invoke(0);
        }
        #endregion

        #region 刷新显示
        private SlotState GetEditableSlot(out bool redirectedFromCritical)
        {
            redirectedFromCritical = false;
            if (currentTab == EditTab.Avatar) return avatar;
            if (currentTab == EditTab.Critical)
            {
                if (syncCriticalFromHalfBody)
                {
                    redirectedFromCritical = true;
                    return halfBody;
                }
                return critical;
            }
            return halfBody;
        }

        private SlotState GetActiveDisplaySlot()
        {
            if (currentTab == EditTab.Avatar) return avatar;
            if (currentTab == EditTab.Critical && !syncCriticalFromHalfBody) return critical;
            return halfBody;
        }

        private void RefreshViewportAndPreviews()
        {
            SlotState active = GetActiveDisplaySlot();
            if (viewportImage != null)
            {
                if (active.texture != null)
                {
                    Rect cropUv = PortraitImageProcessor.ComputeCropUVRect(
                        active.texture.width, active.texture.height,
                        active.targetW,
                        active.targetH,
                        ref active.crop);
                    viewportImage.texture = active.texture;
                    viewportImage.uvRect = PortraitImageProcessor.ToPreviewUVRect(cropUv, active.crop.flipX);
                    viewportImage.enabled = true;
                }
                else
                {
                    viewportImage.texture = null;
                    viewportImage.enabled = false;
                }
            }

            if (viewportHint != null)
                viewportHint.gameObject.SetActive(active.texture == null);
            if (guidePortraitOverlay != null)
                guidePortraitOverlay.SetActive(active.texture != null);

            updatingUi = true;
            if (zoomSlider != null)
            {
                zoomSlider.interactable = active.texture != null;
                zoomSlider.SetValueWithoutNotify(active.crop.zoom);
            }
            if (zoomValueText != null)
                zoomValueText.text = $"{active.crop.zoom:F2}x";
            if (flipButtonBg != null)
                flipButtonBg.color = active.crop.flipX ? AccentPrimary : CardBg;
            updatingUi = false;

            ApplyPreview(previewHalf, halfBody);
            ApplyPreview(previewAvatar, avatar);
            if (syncCriticalFromHalfBody)
                ApplyPreview(previewCrit, halfBody);
            else
                ApplyPreview(previewCrit, critical.texture != null ? critical : halfBody);
        }

        private static void ApplyPreview(RawImage target, SlotState slot)
        {
            if (target == null) return;
            if (slot.texture == null)
            {
                target.texture = null;
                target.enabled = false;
                return;
            }
            Rect uv = PortraitImageProcessor.ComputeCropUVRect(
                slot.texture.width, slot.texture.height, slot.targetW, slot.targetH, ref slot.crop);
            target.texture = slot.texture;
            target.uvRect = PortraitImageProcessor.ToPreviewUVRect(uv, slot.crop.flipX);
            target.enabled = true;
        }

        private void RefreshSexButtons()
        {
            if (maleButtonBg != null)
                maleButtonBg.color = currentSex == GameCustomEdit.HeadSexType.Male ? AccentPrimary : CardBg;
            if (femaleButtonBg != null)
                femaleButtonBg.color = currentSex == GameCustomEdit.HeadSexType.Female ? AccentPrimary : CardBg;
        }

        private void RefreshPathHint()
        {
            if (pathHintText == null) return;
            string idStr = TryParseHeadId(out int id) ? id.ToString() : "{id}";
            pathHintText.text =
                "保存路径 (CustomEdit)：\n" +
                $"• Assets/Face/{idStr}_1.png (240×240)\n" +
                $"• Assets/Face/{idStr}_2.png (64×80)\n" +
                $"• Assets/CriticalImage/{idStr}.png (512×512)\n" +
                "• Data/FaceConfig.json (自动登记)";
        }

        private bool TryParseHeadId(out int headId)
        {
            headId = -1;
            if (idInput == null) return false;
            return int.TryParse(idInput.text.Trim(), out headId) && headId > 0;
        }

        private void SetStatus(string msg, bool isError, bool isSuccess = false)
        {
            if (statusText == null) return;
            statusText.text = msg;
            if (isError) statusText.color = StatusErr;
            else if (isSuccess) statusText.color = StatusOk;
            else statusText.color = TextMuted;
        }

        public void RefreshEntryList()
        {
            if (listContent == null) return;
            ReleaseListThumbnails();
            for (int i = listContent.childCount - 1; i >= 0; i--)
                PortraitImageProcessor.DestroyTemp(listContent.GetChild(i).gameObject);
            entryViews.Clear();

            var entries = GameCustomEdit.Instance != null
                ? GameCustomEdit.Instance.GetCustomFaceEntries()
                : new List<(int headId, GameCustomEdit.HeadSexType sexType)>();

            if (listTitleText != null)
                listTitleText.text = $"自建肖像列表 ({entries.Count})";

            if (entries.Count == 0)
            {
                Text emptyTxt = CreateText(listContent, "EmptyHint", "暂无本地自制肖像", 12, TextMuted, TextAnchor.MiddleCenter);
                emptyTxt.rectTransform.sizeDelta = new Vector2(0f, 48f);
                var le = emptyTxt.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 48f;
            }
            else
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    var view = BuildEntryItem(entry.headId, entry.sexType);
                    entryViews.Add(view);
                }
            }
            RefreshListSelection();
        }

        private ListEntryView BuildEntryItem(int headId, GameCustomEdit.HeadSexType sexType)
        {
            RectTransform item = CreateRect(listContent, $"Entry_{headId}");
            item.sizeDelta = new Vector2(0f, 68f);

            var bg = item.gameObject.AddComponent<Image>();
            bg.color = CardBg;
            var btn = item.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            int capturedId = headId;
            var capturedSex = sexType;
            btn.onClick.AddListener(() => LoadExistingPortrait(capturedId, capturedSex));

            RectTransform thumbRect = CreateRect(item, "Thumb");
            thumbRect.anchorMin = thumbRect.anchorMax = new Vector2(0f, 0.5f);
            thumbRect.pivot = new Vector2(0f, 0.5f);
            thumbRect.anchoredPosition = new Vector2(6f, 0f);
            thumbRect.sizeDelta = new Vector2(44f, 55f);
            RawImage thumb = thumbRect.gameObject.AddComponent<RawImage>();

            string thumbPath = GameCustomEdit.Instance.GetCustomFaceAvatarPath(headId);
            if (!System.IO.File.Exists(thumbPath))
                thumbPath = GameCustomEdit.Instance.GetCustomFaceHalfBodyPath(headId);
            Texture2D tex = PortraitImageProcessor.LoadSourceTextureFromFile(thumbPath, out _);
            if (tex != null)
            {
                thumb.texture = tex;
                thumb.enabled = true;
            }
            else
            {
                thumb.color = new Color(0.2f, 0.25f, 0.3f, 0.6f);
            }

            Text idTxt = CreateText(item, "IdText", $"ID: {headId}", 13, TextPrimary, TextAnchor.MiddleLeft);
            idTxt.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            idTxt.rectTransform.anchorMax = new Vector2(1f, 1f);
            idTxt.rectTransform.offsetMin = new Vector2(58f, 0f);
            idTxt.rectTransform.offsetMax = new Vector2(-46f, -4f);

            string sexLabel = sexType == GameCustomEdit.HeadSexType.Female
                ? "女性"
                : (sexType == GameCustomEdit.HeadSexType.Male ? "男性" : "自定义");
            Text sexTxt = CreateText(item, "SexText", sexLabel, 12, TextMuted, TextAnchor.MiddleLeft);
            sexTxt.rectTransform.anchorMin = new Vector2(0f, 0f);
            sexTxt.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            sexTxt.rectTransform.offsetMin = new Vector2(58f, 4f);
            sexTxt.rectTransform.offsetMax = new Vector2(-46f, 0f);

            Button rowDelBtn = CreateButton(item, "RowDeleteBtn", "删除", AccentDanger, out _, 11);
            RectTransform rdr = (RectTransform)rowDelBtn.transform;
            rdr.anchorMin = rdr.anchorMax = new Vector2(1f, 0.5f);
            rdr.pivot = new Vector2(1f, 0.5f);
            rdr.anchoredPosition = new Vector2(-6f, 0f);
            rdr.sizeDelta = new Vector2(38f, 24f);
            rowDelBtn.onClick.AddListener(() => RequestDeletePortrait(capturedId));

            return new ListEntryView
            {
                headId = headId,
                sexType = sexType,
                bg = bg,
                thumb = thumb,
                ownedThumb = tex
            };
        }

        private void RefreshListSelection()
        {
            for (int i = 0; i < entryViews.Count; i++)
            {
                var v = entryViews[i];
                if (v.bg != null)
                    v.bg.color = v.headId == editingExistingId ? CardSelectedBg : CardBg;
            }
        }
        #endregion

        #region 纹理生命周期
        private Texture2D LoadTrackedTexture(string path, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
                return null;
            Texture2D tex = PortraitImageProcessor.LoadSourceTextureFromFile(path, out error);
            if (tex != null)
                ownedTextures.Add(tex);
            return tex;
        }

        private static void CleanupPickedTempImage(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string fileName = System.IO.Path.GetFileName(path);
                if (string.IsNullOrEmpty(fileName) || !fileName.StartsWith("portrait_pick_", StringComparison.OrdinalIgnoreCase))
                    return;

                string fullPath = System.IO.Path.GetFullPath(path);
                string cacheDir = Application.temporaryCachePath;
                string sysTemp = System.IO.Path.GetTempPath();
                bool inTemp = (!string.IsNullOrEmpty(cacheDir) && fullPath.StartsWith(System.IO.Path.GetFullPath(cacheDir), StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrEmpty(sysTemp) && fullPath.StartsWith(System.IO.Path.GetFullPath(sysTemp), StringComparison.OrdinalIgnoreCase));
                if (inTemp && System.IO.File.Exists(fullPath))
                    System.IO.File.Delete(fullPath);
            }
            catch { }
        }

        private void PruneUnusedOwnedTextures()
        {
            List<Texture2D> toRemove = null;
            foreach (var tex in ownedTextures)
            {
                if (tex != halfBody.texture && tex != avatar.texture && tex != critical.texture)
                {
                    if (toRemove == null) toRemove = new List<Texture2D>();
                    toRemove.Add(tex);
                }
            }
            if (toRemove == null) return;
            for (int i = 0; i < toRemove.Count; i++)
            {
                ownedTextures.Remove(toRemove[i]);
                PortraitImageProcessor.DestroyTemp(toRemove[i]);
            }
        }

        private void ReleaseAllOwnedTextures()
        {
            halfBody.texture = null;
            avatar.texture = null;
            critical.texture = null;
            foreach (var tex in ownedTextures)
                PortraitImageProcessor.DestroyTemp(tex);
            ownedTextures.Clear();
        }

        private void ReleaseListThumbnails()
        {
            for (int i = 0; i < entryViews.Count; i++)
            {
                if (entryViews[i].ownedThumb != null)
                {
                    PortraitImageProcessor.DestroyTemp(entryViews[i].ownedThumb);
                    entryViews[i].ownedThumb = null;
                }
            }
        }
        #endregion

        #region UI 工厂工具
        private Font ResolveFont()
        {
            Font f = GameSetting.Instance != null ? GameSetting.Instance.Font : null;
            if (f == null && Application.isPlaying)
            {
                try
                {
                    GameObject nativeWindow = ObjectLoader.LoadObject<GameObject>(CityWindowAsset);
                    if (nativeWindow != null)
                    {
                        Transform t = nativeWindow.transform.Find("root/win_frame/title");
                        if (t != null && t.TryGetComponent<Text>(out var titleTxt))
                            f = titleTxt.font;
                    }
                }
                catch { }
            }
            if (f == null) f = Resources.Load<Font>("siyuancn");
            if (f == null) f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            return f;
        }

        private RectTransform CreateRect(Transform parent, string name)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.layer = uiLayer;
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.anchoredPosition = Vector2.zero;
        }

        private Image CreateImage(Transform parent, string name, Color color, bool raycastTarget)
        {
            RectTransform rt = CreateRect(parent, name);
            Image img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = raycastTarget;
            return img;
        }

        private Text CreateText(Transform parent, string name, string content, int size, Color color, TextAnchor alignment)
        {
            RectTransform rt = CreateRect(parent, name);
            Text txt = rt.gameObject.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = size;
            txt.color = color;
            txt.alignment = alignment;
            txt.text = content;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;
            return txt;
        }

        private Button CreateButton(Transform parent, string name, string label, Color bgColor, out Image bgImage, int fontSize)
        {
            RectTransform rt = CreateRect(parent, name);
            bgImage = rt.gameObject.AddComponent<Image>();
            bgImage.color = bgColor;
            AddOutline(rt.gameObject, BorderSubtle, 1f);

            Button btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = bgImage;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
            cb.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            cb.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.6f);
            btn.colors = cb;

            Text txt = CreateText(rt, "Label", label, fontSize, TextPrimary, TextAnchor.MiddleCenter);
            Stretch(txt.rectTransform);
            return btn;
        }

        private Toggle CreateToggle(Transform parent, string name, string label, bool initial)
        {
            RectTransform rt = CreateRect(parent, name);
            Toggle toggle = rt.gameObject.AddComponent<Toggle>();
            toggle.isOn = initial;

            RectTransform box = CreateRect(rt, "Box");
            box.anchorMin = box.anchorMax = new Vector2(0f, 0.5f);
            box.pivot = new Vector2(0f, 0.5f);
            box.anchoredPosition = new Vector2(4f, 0f);
            box.sizeDelta = new Vector2(18f, 18f);
            Image boxBg = box.gameObject.AddComponent<Image>();
            boxBg.color = ViewportBg;
            AddOutline(box.gameObject, BorderGold, 1f);

            RectTransform check = CreateRect(box, "Check");
            Stretch(check);
            check.offsetMin = new Vector2(3f, 3f);
            check.offsetMax = new Vector2(-3f, -3f);
            Image checkImg = check.gameObject.AddComponent<Image>();
            checkImg.color = TextGold;

            toggle.targetGraphic = boxBg;
            toggle.graphic = checkImg;

            Text txt = CreateText(rt, "Label", label, 13, TextPrimary, TextAnchor.MiddleLeft);
            txt.rectTransform.anchorMin = new Vector2(0f, 0f);
            txt.rectTransform.anchorMax = new Vector2(1f, 1f);
            txt.rectTransform.offsetMin = new Vector2(28f, 0f);
            txt.rectTransform.offsetMax = Vector2.zero;
            return toggle;
        }

        private Slider CreateSlider(Transform parent, string name, float min, float max)
        {
            RectTransform rt = CreateRect(parent, name);
            Slider slider = rt.gameObject.AddComponent<Slider>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.value = min;

            RectTransform track = CreateRect(rt, "Background");
            track.anchorMin = new Vector2(0f, 0.35f);
            track.anchorMax = new Vector2(1f, 0.65f);
            track.offsetMin = Vector2.zero;
            track.offsetMax = Vector2.zero;
            track.gameObject.AddComponent<Image>().color = ViewportBg;

            RectTransform fillArea = CreateRect(rt, "Fill Area");
            fillArea.anchorMin = new Vector2(0f, 0.35f);
            fillArea.anchorMax = new Vector2(1f, 0.65f);
            fillArea.offsetMin = new Vector2(2f, 0f);
            fillArea.offsetMax = new Vector2(-2f, 0f);

            RectTransform fill = CreateRect(fillArea, "Fill");
            Stretch(fill);
            fill.gameObject.AddComponent<Image>().color = BorderGold;

            RectTransform handleArea = CreateRect(rt, "Handle Slide Area");
            Stretch(handleArea);
            handleArea.offsetMin = new Vector2(6f, 0f);
            handleArea.offsetMax = new Vector2(-6f, 0f);

            RectTransform handle = CreateRect(handleArea, "Handle");
            handle.sizeDelta = new Vector2(14f, 0f);
            Image handleImg = handle.gameObject.AddComponent<Image>();
            handleImg.color = TextGold;

            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = handleImg;
            return slider;
        }

        private InputField CreateInputField(Transform parent, string name, string initial)
        {
            RectTransform rt = CreateRect(parent, name);
            Image bg = rt.gameObject.AddComponent<Image>();
            bg.color = ViewportBg;
            AddOutline(rt.gameObject, BorderGold, 1f);

            Text text = CreateText(rt, "Text", initial, 14, TextPrimary, TextAnchor.MiddleLeft);
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.rectTransform.anchorMin = Vector2.zero;
            text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.offsetMin = new Vector2(8f, 2f);
            text.rectTransform.offsetMax = new Vector2(-8f, -2f);

            InputField field = rt.gameObject.AddComponent<InputField>();
            field.textComponent = text;
            field.text = initial;
            return field;
        }

        private static void PlaceHorizontalRowButton(RectTransform rt, int index, int total)
        {
            float gap = 6f;
            rt.anchorMin = new Vector2((float)index / total, 0f);
            rt.anchorMax = new Vector2((float)(index + 1) / total, 1f);
            rt.offsetMin = new Vector2(index == 0 ? 0f : gap * 0.5f, 0f);
            rt.offsetMax = new Vector2(index == total - 1 ? 0f : -gap * 0.5f, 0f);
        }

        private static void AddOutline(GameObject go, Color color, float dist)
        {
            var outline = go.AddComponent<Outline>();
            outline.effectColor = color;
            outline.effectDistance = new Vector2(dist, -dist);
        }
        #endregion
    }
}
