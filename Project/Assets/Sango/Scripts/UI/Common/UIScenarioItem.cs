using Sango.Core;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Sango.UI
{
    public class UIScenarioItem : MonoBehaviour, IPointerEnterHandler, IPointerMoveHandler
    {
        public RectTransform root;
        public new Text name;
        public Text mod;
        public Image select;
        public Button button;
        public int targetIndex;
        UIScenarioSelect owner;
        Button deleteButton;
        bool bound;

        private void Awake()
        {
            root = GetComponent<RectTransform>();
        }

        public bool IsSelected()
        {
            return select.gameObject.activeSelf;
        }

        public UIScenarioItem SetSelected(bool b)
        {
            select.gameObject.SetActive(b);
            return this;
        }
        public UIScenarioItem SetColor(Color c)
        {
            select.color = c;
            return this;
        }
        public UIScenarioItem SetName(string n)
        {
            name.text = n;
            return this;
        }
        public UIScenarioItem SetModName(string n)
        {
            mod.text = n;
            return this;
        }
        public UIScenarioItem BindCall(UnityAction call)
        {
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(call);
            return this;
        }

        // 每个池化按钮只注册一次。点击时读当前行，不捕获上次显示的剧本或下标。
        internal void Bind(UIScenarioSelect list, int index, bool manage)
        {
            owner = list;
            targetIndex = index;
            if (!bound)
            {
                root = (RectTransform)transform;
                BindCall(Choose);
                bound = true;
            }
            if (manage && !deleteButton) CreateDeleteButton();
            if (!deleteButton) return;
            deleteButton.gameObject.SetActive(manage);
            deleteButton.interactable = manage && !ScenarioTestMode.ShouldAutoConfirmDialog;

            // 实际可见区域是行中部的底图，外层行有一部分在 Viewport 遮罩之外。
            var source = list.uIScenarioItem.name;
            var min = source.rectTransform.offsetMin;
            var max = source.rectTransform.offsetMax;
            if (manage)
            {
                // 原标题比背景还高，长名称会被最佳适配排成两行，盖住相邻的边框。
                min.y = 9;
                max.y = -11;
                max.x = -112;
            }
            name.rectTransform.offsetMin = min;
            name.rectTransform.offsetMax = max;
            name.horizontalOverflow = manage ? HorizontalWrapMode.Wrap : source.horizontalOverflow;
            name.verticalOverflow = manage ? VerticalWrapMode.Truncate : source.verticalOverflow;
            name.resizeTextMinSize = manage ? Mathf.Min(16, source.fontSize) : source.resizeTextMinSize;
            name.resizeTextMaxSize = manage ? source.fontSize : source.resizeTextMaxSize;
            name.resizeTextForBestFit = manage || source.resizeTextForBestFit;
        }

        internal void Unbind()
        {
            owner = null;
            targetIndex = -1;
            if (deleteButton) deleteButton.gameObject.SetActive(false);
        }

        void CreateDeleteButton()
        {
            // 独立子按钮接收点击，避免误触父行进入剧本，同时保留 ScrollRect 的滑动。
            var parent = button.image ? button.image.rectTransform : root;
            var widget = Instantiate(JsonWidgetLibrary.Require("ui.cancel").Template(), parent, false);
            widget.name = "DeleteScenario";
            widget.caption.text = "删除";
            var r = (RectTransform)widget.transform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(1, .5f);
            r.anchoredPosition = new Vector2(-8, 0);
            r.sizeDelta = new Vector2(94, 46);
            deleteButton = (Button)widget.control;
            if (Application.isMobilePlatform) EditorMobileLayout.Expand(deleteButton.targetGraphic, 2, 3);
            deleteButton.navigation = new Navigation { mode = Navigation.Mode.None };
            deleteButton.onClick.AddListener(RequestDelete);
        }

        void Choose()
        {
            if (owner) owner.ChooseItem(this);
        }

        public void OnPointerEnter(PointerEventData data)
        {
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
            if (!owner || owner.curSelectIndex == targetIndex || data.dragging) return;
            var hit = data.pointerCurrentRaycast.gameObject;
            if (!hit || !hit.transform.IsChildOf(transform)) return;
            if (deleteButton && hit.transform.IsChildOf(deleteButton.transform)) return;
            owner.PreviewItem(this);
#endif
        }

        // 从删除按钮移入同一行正文时，UGUI 不会再次向父行派发 Enter。
        public void OnPointerMove(PointerEventData data) => OnPointerEnter(data);

        void RequestDelete()
        {
            if (owner && deleteButton.isActiveAndEnabled && deleteButton.IsInteractable()) owner.RequestDelete(this);
        }

        public UIScenarioItem SetWidth(int width)
        {
            RectTransform rectTransform = GetComponent<RectTransform>();
            rectTransform.sizeDelta = new Vector2(width, rectTransform.sizeDelta.y);
            LayoutElement layoutElement = GetComponent<LayoutElement>();
            if (layoutElement != null)
                layoutElement.preferredWidth = width;
            return this;
        }

    }
}
