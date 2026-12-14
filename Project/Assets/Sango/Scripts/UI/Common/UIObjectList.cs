using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

using Sango.Core; namespace Sango.UI
{
    public class UIObjectList : MonoBehaviour
    {
        public Scrollbar scrollbar;
        public ObjectSortTitle targetObjectSortTitle;
        public List<SangoObject> objectDatas = new List<SangoObject>();
        public UIObjectListItem[] uIObjectListItems;
        UIObjectListItem currentSelectItem;
        RectTransform[] uIObjectListItemsRect;

        public RectTransform sliderRect;
        public RectTransform contentRect;
        float content_width;
        public delegate void OnObjectSelected(int index);
        protected OnObjectSelected onObjectSelected;
        protected int startIndex = 0;
        protected int itemCount = 0;
        protected int totalCount = 0;
        protected int selectedIndex = 0;

        /// <summary>
        /// 搜索框（预制体 root/search，占位文本为"搜索"）。
        /// 输入关键词后按对象名过滤显示列表；允许为 null —— 部分复用本脚本的窗口没有搜索框，
        /// 此时所有搜索逻辑跳过，行为与加搜索功能之前完全一致。
        /// </summary>
        public UnityEngine.UI.InputField searchInput;

        /// <summary>当前生效的搜索关键词（已去掉首尾空白；空串表示不按关键词过滤）</summary>
        string searchKeyword = string.Empty;

        /// <summary>按关键词过滤后的显示列表。元素顺序与 objectDatas 完全一致，便于按下标映射回原列表。</summary>
        readonly List<SangoObject> filteredDatas = new List<SangoObject>();

        /// <summary>
        /// filteredDatas[i] 在原始 objectDatas 中的下标。
        /// 【为什么必须有】选择回调 (OnObjectSelected) 的宿主都用它去索引自己的 all_objects，
        /// 例如 UIPersonInformation.OnObjectSelected 里 all_objects[index]；若直接把过滤后的显示下标
        /// 传出去，搜索后点一行会打开另一个对象。
        /// </summary>
        readonly List<int> filteredOriginalIndexes = new List<int>();

        /// <summary>已绑定监听的搜索框实例。窗口反复打开时用它避免重复 AddListener。</summary>
        UnityEngine.UI.InputField boundSearchInput;

        /// <summary>上一帧看到的原始输入文本。用于 Update 兜底时跳过没有变化的 Trim 调用。</summary>
        string lastSearchInputText = string.Empty;

        private void Awake()
        {
            itemCount = uIObjectListItems.Length;
            content_width = contentRect.rect.width;
            uIObjectListItemsRect = new RectTransform[uIObjectListItems.Length];
            for (int i = 0; i < uIObjectListItems.Length; i++)
            {
                uIObjectListItemsRect[i] = uIObjectListItems[i].GetComponent<RectTransform>();
            }
        }

        /// <summary>
        /// 初始化列表。每次窗口打开都会调用：先清空上一次的搜索状态，再按空关键词重建显示列表。
        /// </summary>
        /// <param name="objectDatas">原始数据（不会被搜索修改）</param>
        /// <param name="objectSortTitle">名列表头，决定每行显示的字符串</param>
        /// <param name="onObjectSelected">选中回调，收到的是原始数据下标</param>
        public void Init(List<SangoObject> objectDatas, ObjectSortTitle objectSortTitle, OnObjectSelected onObjectSelected)
        {
            this.objectDatas = objectDatas;
            targetObjectSortTitle = objectSortTitle;
            this.onObjectSelected = onObjectSelected;

            BindSearchInput();
            // 用 WithoutNotify：清空输入框不再回触发一次多余的过滤重建
            if (searchInput != null)
                searchInput.SetTextWithoutNotify(string.Empty);
            lastSearchInputText = string.Empty;

            RebuildFilteredDatas(string.Empty);
            startIndex = 0;
            selectedIndex = 0;
            UpdateItemStartIndex(0);
        }

        /// <summary>
        /// 绑定搜索框事件。只在搜索框实例变化时绑定一次，避免窗口反复打开导致
        /// onValueChanged / onEndEdit 上堆积多个回调。
        /// </summary>
        void BindSearchInput()
        {
            if (searchInput == null)
                return;
            if (boundSearchInput == searchInput)
                return;

            if (boundSearchInput != null)
            {
                boundSearchInput.onValueChanged.RemoveListener(OnSearchInputValueChanged);
                boundSearchInput.onEndEdit.RemoveListener(OnSearchInputValueChanged);
            }

            boundSearchInput = searchInput;
            searchInput.onValueChanged.RemoveListener(OnSearchInputValueChanged);
            searchInput.onValueChanged.AddListener(OnSearchInputValueChanged);
            // onEndEdit 兜底：中文输入法组合结束 / 失焦时的最终文本一定会上报一次
            searchInput.onEndEdit.RemoveListener(OnSearchInputValueChanged);
            searchInput.onEndEdit.AddListener(OnSearchInputValueChanged);
        }

        /// <summary>
        /// 搜索框文本变化：把关键词交给本类做显示过滤。
        /// </summary>
        /// <param name="keyword">输入框当前文本</param>
        void OnSearchInputValueChanged(string keyword)
        {
            ApplySearchKeyword(keyword);
        }

        /// <summary>
        /// 每帧把搜索框文本对齐一次（兜底）。
        /// 输入法 / 事件系统偶尔会让 onValueChanged、onEndEdit 都收不到最终文本；
        /// 文本未变化时 ApplySearchKeyword 会直接返回，只是一次字符串比较，开销可忽略。
        /// </summary>
        void Update()
        {
            if (searchInput == null)
                return;
            string text = searchInput.text;
            if (text == lastSearchInputText)
                return;
            lastSearchInputText = text;
            ApplySearchKeyword(text);
        }

        /// <summary>
        /// 应用搜索关键词。与当前关键词相同时直接返回，避免每帧或每次敲键都白重建列表。
        /// 过滤前记住当前选中的对象，过滤后若它仍在结果中则保持选中，否则退回第一行。
        /// </summary>
        void ApplySearchKeyword(string keyword)
        {
            string normalized = keyword == null ? string.Empty : keyword.Trim();
            if (normalized == searchKeyword)
                return;

            SangoObject selectedObj = null;
            if (selectedIndex >= 0 && selectedIndex < filteredDatas.Count)
                selectedObj = filteredDatas[selectedIndex];

            RebuildFilteredDatas(normalized);

            selectedIndex = 0;
            if (selectedObj != null)
            {
                for (int i = 0; i < filteredDatas.Count; i++)
                {
                    if (filteredDatas[i] == selectedObj)
                    {
                        selectedIndex = i;
                        break;
                    }
                }
            }

            startIndex = 0;
            UpdateItemStartIndex(startIndex);
        }

        /// <summary>
        /// 按关键词重建显示列表，并同步滚动条范围。
        /// objectDatas（宿主持有的候选集）只读不改，搜索只影响"显示哪些行"。
        /// </summary>
        /// <param name="keyword">已去掉首尾空白的关键词</param>
        void RebuildFilteredDatas(string keyword)
        {
            searchKeyword = keyword ?? string.Empty;
            filteredDatas.Clear();
            filteredOriginalIndexes.Clear();
            for (int i = 0; i < objectDatas.Count; i++)
            {
                SangoObject obj = objectDatas[i];
                if (!MatchKeyword(obj))
                    continue;
                filteredDatas.Add(obj);
                filteredOriginalIndexes.Add(i);
            }
            totalCount = filteredDatas.Count;
            RefreshScrollRange();
        }

        /// <summary>
        /// 单个对象是否命中关键词：按对象名做不区分大小写的"包含"匹配；
        /// 名字为空时退而匹配表里实际显示的文本（如军团名"第N军团"）。
        /// 关键词为空时恒为 true。
        /// </summary>
        bool MatchKeyword(SangoObject obj)
        {
            if (string.IsNullOrEmpty(searchKeyword))
                return true;
            if (obj == null)
                return false;

            if (!string.IsNullOrEmpty(obj.Name)
                && obj.Name.IndexOf(searchKeyword, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            // 富文本标签不影响 IndexOf 的子串匹配，但这里只用它做兜底，不参与排序
            string display = targetObjectSortTitle == null ? null : targetObjectSortTitle.GetValueStr(obj);
            return !string.IsNullOrEmpty(display)
                && display.IndexOf(searchKeyword, System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// 按当前 totalCount 刷新滚动条与内容宽度。
        /// 搜索后 totalCount 可能为 0（无匹配项），此时必须走空分支，
        /// 否则 (float)itemCount / totalCount 会得到 Infinity 并写进 scrollbar.size。
        /// </summary>
        void RefreshScrollRange()
        {
            if (totalCount <= 0 || sliderRect == null || scrollbar == null)
            {
                if (sliderRect != null)
                    sliderRect.gameObject.SetActive(false);
                if (contentRect != null)
                {
                    Vector2 size = contentRect.sizeDelta;
                    size.x = content_width + 15;
                    contentRect.sizeDelta = size;
                }
                return;
            }

            if (totalCount < itemCount)
            {
                sliderRect.gameObject.SetActive(false);
                Vector2 size = contentRect.sizeDelta;
                size.x = content_width + 15;
                contentRect.sizeDelta = size;
            }
            else
            {
                sliderRect.gameObject.SetActive(true);
                scrollbar.size = UnityEngine.Mathf.Max(0.1f, (float)itemCount / (float)totalCount);
                scrollbar.SetValueWithoutNotify(0);
                Vector2 size = contentRect.sizeDelta;
                size.x = content_width;
                contentRect.sizeDelta = size;
            }
        }

        /// <summary>
        /// 默认选中指定对象。搜索状态下只有当对象仍在结果集中才会被选中，
        /// 否则保持当前第一行，避免把被过滤掉的对象显示成"已选中"。
        /// </summary>
        public void SelectDefaultObject(SangoObject obj)
        {
            selectedIndex = 0;
            for (int i = 0; i < totalCount; i++)
            {
                if (filteredDatas[i] == obj)
                {
                    selectedIndex = i;
                    break;
                }
            }

            int maxStartIndex = totalCount - itemCount;
            if (maxStartIndex > 0 && startIndex + itemCount <= selectedIndex)
            {
                startIndex = selectedIndex - itemCount + 1;
                SetScrollbarByStartIndex();
            }

            UpdateItemStartIndex(startIndex);
        }

        /// <summary>按当前 startIndex 同步滚动条位置。候选不足可视行数时分母为 0/负数，直接跳过。</summary>
        void SetScrollbarByStartIndex()
        {
            int maxStartIndex = totalCount - itemCount;
            if (maxStartIndex > 0 && scrollbar != null)
                scrollbar.SetValueWithoutNotify((float)startIndex / maxStartIndex);
        }

        public void OnScrollBarValueChange(float value)
        {
            // 搜索后候选可能少于可视行数，此时 Lerp 区间是负数，会算出负下标
            int maxStartIndex = UnityEngine.Mathf.Max(0, totalCount - itemCount);
            startIndex = (int)UnityEngine.Mathf.Lerp(0, maxStartIndex, value);
            UpdateItemStartIndex(startIndex);
        }

        /// <summary>
        /// 按起始下标重绘各行。listItem.index 存的是"显示下标"（过滤后列表的下标），
        /// 选择时再经 filteredOriginalIndexes 换算成原始下标回调给宿主。
        /// </summary>
        public void UpdateItemStartIndex(int startIndex)
        {
            // 搜索后候选可能少于可视行数：Lerp / 外部调用都可能给出负下标或越界下标
            if (startIndex < 0)
                startIndex = 0;
            int maxStartIndex = UnityEngine.Mathf.Max(0, totalCount - itemCount);
            if (startIndex > maxStartIndex)
                startIndex = maxStartIndex;

            for (int i = 0; i < itemCount; i++)
            {
                UIObjectListItem listItem = uIObjectListItems[i];
                int destIndex = i + startIndex;
                listItem.index = destIndex;
                if (destIndex < totalCount)
                {
                    listItem.SetSelected(selectedIndex == destIndex);
                    listItem.textItem.label.text = targetObjectSortTitle.GetValueStr(filteredDatas[destIndex]);
                }
                else
                {
                    listItem.SetSelected(false);
                    listItem.textItem.label.text = "";
                }
            }
        }

        public void UpShow()
        {
            if (startIndex > 0)
            {
                startIndex--;
                UpdateItemStartIndex(startIndex);
                SetScrollbarByStartIndex();
            }
        }

        public void DownShow()
        {
            if (startIndex < totalCount - itemCount)
            {
                startIndex++;
                UpdateItemStartIndex(startIndex);
                SetScrollbarByStartIndex();
            }
        }


        public void OnObjectListItemPressDown(UIObjectListItem item)
        {
            item.SetPressd(true);
            currentSelectItem = item;
        }

        public void OnObjectListItemPressUp(UIObjectListItem item)
        {
            item.SetPressd(false);
            for (int i = 0; i < itemCount; i++)
            {
                RectTransform itemRect = uIObjectListItemsRect[i];
                UIObjectListItem listItem = uIObjectListItems[i];
                if (listItem == currentSelectItem && RectTransformUtility.RectangleContainsScreenPoint(itemRect, Input.mousePosition, Sango.Core.Game.Instance.UICamera))
                {
                    OnItemSelected(item);
                    break;
                }
            }
        }

        public void OnObjectListItemPointEnter(UIObjectListItem item)
        {
            item.SetOver(true);
        }
        public void OnObjectListItemPointExit(UIObjectListItem item)
        {
            item.SetOver(false);
        }

        public virtual void OnItemSelected(UIObjectListItem item)
        {
            if (item == null)
                return;

            int destIndex = item.index;
            // 过滤后 totalCount 是命中数，越界的空行不响应点击
            if (destIndex < 0 || destIndex >= totalCount || destIndex >= filteredDatas.Count)
                return;
            if (destIndex == selectedIndex)
                return;

            for (int i = 0; i < itemCount; i++)
            {
                UIObjectListItem listItem = uIObjectListItems[i];
                if (listItem.index == selectedIndex)
                {
                    listItem.SetSelected(false);
                    break;
                }
            }
            selectedIndex = destIndex;
            item.SetSelected(true);

            // 【关键】回调传原始下标：宿主拿到后直接索引自己的 all_objects。
            // 搜索状态下显示下标 != 原始下标，直接传 selectedIndex 会选错对象。
            int originalIndex = filteredOriginalIndexes[destIndex];
            onObjectSelected?.Invoke(originalIndex);
        }
    }
}