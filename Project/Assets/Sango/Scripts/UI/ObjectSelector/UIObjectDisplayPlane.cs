using Sango.Core;
using Sango.Core.Player;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
namespace Sango.UI
{
    public class UIObjectDisplayPlane : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        /// <summary>
        /// 点选模式
        /// </summary>
        public List<SangoObject> Objects;
        public List<ObjectSortTitle> sortItems;

        public UIObjectListItem[] uIObjectListItems;
        public UIObjectListItem creatItemObj;
        public Scrollbar scrollbar;
        public Scrollbar scrollbar_h;
        protected List<UISortButton> sortButtonPool = new List<UISortButton>();
        public UISortButton sortTitleItem;
        public UISortButton idTitleItem;
        public GameObject selectSortBtn;
        public RectTransform sorltTitleTransform;
        public RectTransform maskRect;
        public RectTransform[] contentRect;
        protected int startIndex = 0;
        protected float itemWidth = 0;
        protected int itemCount = 0;
        UIObjectListItem currentSelect;
        public bool clickMode = false;
        public Action<int> OnSelectCall;
        public Action<List<int>> OnMultiSelectCall;
        // 编辑器需要在排序、改值后按对象重新映射选中行。未设置时仍由通用列表自行处理。
        public Action<ObjectSortTitle, bool> OnSortRequest;
        public Action OnDataRefresh;
        readonly HashSet<int> uniqueIndexes = new HashSet<int>();
        List<int> multiSelectList = new List<int>();
        public bool hasId = false;
        RectTransform[] uIObjectListItemsRect;
        bool isMouseOver = false;
        public UISortButton sortBySelectItem;

        float touchRowHeight, initialHorizontal;
        int initialRow, touchId, scrollAxis;
        Vector2 touchOrigin;
        internal bool TouchScrolling => touchRowHeight > 0;

        // 只在剧本编辑器首次 Init 前调整池大小，保持原表格的高度和复用方式。
        internal void EnableTouchScrolling()
        {
            if (TouchScrolling || uIObjectListItems.Length < 4) return;
            int count = uIObjectListItems.Length / 2;
            touchRowHeight = ((RectTransform)uIObjectListItems[0].transform).rect.height * 2;
            for (int i = count; i < uIObjectListItems.Length; ++i)
                uIObjectListItems[i].gameObject.SetActive(false);
            Array.Resize(ref uIObjectListItems, count);
            foreach (var row in uIObjectListItems)
            {
                SetHeight(row.transform, touchRowHeight);
                SetHeight(row.selectItem.transform, touchRowHeight - 1);
                SetHeight(row.idItem.transform, touchRowHeight - 1);
                SetHeight(row.textItem.transform, touchRowHeight - 1);
                SetHeight(row.contentRect.parent, touchRowHeight - 1);
                SetHeight(row.contentRect, touchRowHeight - 1);
                for (int i = 0; i < row.contentRect.childCount; ++i)
                    SetHeight(row.contentRect.GetChild(i), touchRowHeight - 1);
                row.contentRect.anchoredPosition = new Vector2(row.contentRect.anchoredPosition.x, -(touchRowHeight - 1) * .5f);
                var events = row.GetComponent<EventTrigger>().triggers;
                var press = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
                press.callback.AddListener(BeginScroll);
                events.Add(press);
                var drag = new EventTrigger.Entry { eventID = EventTriggerType.Drag };
                drag.callback.AddListener(ScrollRow);
                events.Add(drag);
            }
            if (itemCount > 0)
            {
                itemCount = count - (scrollbar_h.gameObject.activeSelf ? 1 : 0);
                uIObjectListItems[count - 1].gameObject.SetActive(itemCount == count);
                RefreshRows();
            }
        }

        static void SetHeight(Transform target, float height) =>
            ((RectTransform)target).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);

        void BeginScroll(BaseEventData data)
        {
            if (!(data is PointerEventData e)) return;
            touchId = e.pointerId;
            scrollAxis = 0;
            initialRow = startIndex;
            initialHorizontal = scrollbar_h.value;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(maskRect, e.position, e.pressEventCamera, out touchOrigin);
        }

        void ScrollRow(BaseEventData data)
        {
            if (!(data is PointerEventData e)) return;
            e.eligibleForClick = false;
            if (e.pointerId != touchId || Objects == null ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(maskRect, e.position, e.pressEventCamera, out var local)) return;
            var delta = local - touchOrigin;
            float overflow = itemWidth - maskRect.rect.width;
            if (scrollAxis == 0)
                scrollAxis = overflow > 0 && Mathf.Abs(delta.x) > Mathf.Abs(delta.y) ? 1 : 2;
            if (scrollAxis == 1)
            {
                if (overflow > 0) scrollbar_h.value = Mathf.Clamp01(initialHorizontal - delta.x / overflow);
                return;
            }
            int index = Mathf.Clamp(initialRow + Mathf.RoundToInt(delta.y / touchRowHeight), 0, Mathf.Max(0, Objects.Count - itemCount));
            if (index == startIndex) return;
            startIndex = index;
            RefreshKeepScrollPosition();
        }

        protected void Awake()
        {
            uIObjectListItemsRect = new RectTransform[uIObjectListItems.Length];
            for (int i = 0; i < uIObjectListItems.Length; i++)
            {
                uIObjectListItemsRect[i] = uIObjectListItems[i].GetComponent<RectTransform>();
            }
        }

        protected UISortButton CreateSortButtonItem()
        {
            GameObject btn = GameObject.Instantiate(sortTitleItem.gameObject, sorltTitleTransform);
            UISortButton sortBtn = btn.GetComponent<UISortButton>();
            sortButtonPool.Add(sortBtn);
            return sortBtn;
        }

        public virtual void Init(List<SangoObject> datas, List<ObjectSortTitle> sortItems, bool clickMode = false)
        {
            this.Objects = datas;
            this.sortItems = sortItems;
            multiSelectList.Clear();
            // 点选模式
            this.clickMode = clickMode;

            selectSortBtn.SetActive(!clickMode);

            itemCount = uIObjectListItems.Length;
            itemWidth = GetContentWidth();
            bool show_scrollbar_h = maskRect.rect.width < itemWidth;
            scrollbar_h.gameObject.SetActive(show_scrollbar_h);
            if (show_scrollbar_h)
            {
                itemCount--;
                scrollbar_h.size = (float)maskRect.rect.width / (float)itemWidth;
                scrollbar_h.SetValueWithoutNotify(0);
                uIObjectListItems[uIObjectListItems.Length - 1].gameObject.SetActive(false);
            }
            else
            {
                uIObjectListItems[uIObjectListItems.Length - 1].gameObject.SetActive(true);
            }

            startIndex = 0;
            int dataCount = Objects.Count;
            if (dataCount < itemCount)
            {
                scrollbar.transform.parent.gameObject.SetActive(false);
            }
            else
            {
                scrollbar.transform.parent.gameObject.SetActive(true);
                scrollbar.size = System.Math.Max(0.1f, (float)itemCount / (float)dataCount);
                scrollbar.SetValueWithoutNotify(0);
            }

            // 重置状态和位置
            for (int j = 0; j < uIObjectListItems.Length; j++)
            {
                UIObjectListItem listItem = uIObjectListItems[j];
                Vector2 p = listItem.contentRect.anchoredPosition;
                p.x = 0;
                listItem.contentRect.anchoredPosition = p;
                listItem.SetSelected(false);
                listItem.selectItem.gameObject.SetActive(!clickMode);
                listItem.SetOver(false);
                listItem.onSelected = OnSelect;
                listItem.hasId = hasId;
            }

            UpdateSortContent();
            OnScrollBarValueChange(0);

            foreach (RectTransform r in contentRect)
            {
                Vector2 p = r.anchoredPosition;
                p.x = 0;
                r.anchoredPosition = p;
            }
        }

        public void OnSelect(UIObjectListItem listItem)
        {
            if (listItem.index >= Objects.Count)
                return;

            if (OnSelectCall != null)
            {
                if (currentSelect != null)
                {
                    currentSelect.SetSelected(false);
                }
                currentSelect = listItem;
                currentSelect.SetSelected(true);
                OnSelectCall.Invoke(currentSelect.index);
            }
            else if (OnMultiSelectCall != null)
            {
                if (multiSelectList.Contains(listItem.index))
                {
                    listItem.SetSelected(false);
                    multiSelectList.Remove(listItem.index);
                }
                else
                {
                    listItem.SetSelected(true);
                    multiSelectList.Add(listItem.index);
                }
                OnMultiSelectCall.Invoke(multiSelectList);
            }
        }

        public void GetSelectObjects(List<SangoObject> list)
        {
            if (OnSelectCall != null)
            {
                if (currentSelect.index < Objects.Count)
                    list.Add(Objects[currentSelect.index]);
            }
            else if (OnMultiSelectCall != null)
            {
                for (int i = 0; i < multiSelectList.Count; i++)
                {
                    int objIndex = multiSelectList[i];
                    if (objIndex < Objects.Count)
                        list.Add(Objects[objIndex]);
                }
            }
        }

        void Call()
        {
            if (OnSelectCall != null)
            {
                OnSelectCall.Invoke(currentSelect.index);
            }
            else if (OnMultiSelectCall != null)
            {
                OnMultiSelectCall.Invoke(multiSelectList);
            }
        }

        public float GetContentWidth()
        {
            float w = 0;
            for (int i = 0; i < sortItems.Count; i++)
            {
                ObjectSortTitle sortTitle = sortItems[i];
                w += sortTitle.ContentMaxWidth;
            }
            return w + 24;
        }

        public void UpdateSortContent()
        {
            idTitleItem?.gameObject.SetActive(hasId);
            itemCount = uIObjectListItems.Length;
            itemWidth = GetContentWidth();
            bool show_scrollbar_h = maskRect.rect.width < itemWidth;
            scrollbar_h.gameObject.SetActive(show_scrollbar_h);
            if (show_scrollbar_h)
            {
                itemCount--;
                scrollbar_h.size = (float)maskRect.rect.width / (float)itemWidth;
                scrollbar_h.SetValueWithoutNotify(0);
                uIObjectListItems[uIObjectListItems.Length - 1].gameObject.SetActive(false);
            }
            else
            {
                uIObjectListItems[uIObjectListItems.Length - 1].gameObject.SetActive(true);
            }

            for (int j = 0; j < uIObjectListItems.Length; j++)
            {
                UIObjectListItem listItem = uIObjectListItems[j];
                listItem.Clear();
            }
            for (int i = 0; i < sortItems.Count; i++)
            {
                ObjectSortTitle sortTitle = sortItems[i];
                UISortButton uIPersonSortButton;

                if (hasId)
                {
                    if (i == 0)
                    {
                        uIPersonSortButton = idTitleItem;
                    }
                    else if (i == 1)
                    {
                        uIPersonSortButton = sortTitleItem;
                    }
                    else
                    {
                        if (i - 2 < sortButtonPool.Count)
                            uIPersonSortButton = sortButtonPool[i - 2];
                        else
                            uIPersonSortButton = CreateSortButtonItem();
                    }

                    uIPersonSortButton.gameObject.SetActive(true);
                    uIPersonSortButton.Clear().SetWidth(sortTitle.ContentMaxWidth).SetName(sortTitle.name);

                    uIPersonSortButton.onClick = up => SortColumn(sortTitle, up);


                    if (i == 0)
                    {
                        for (int j = 0; j < itemCount; j++)
                        {
                            UIObjectListItem listItem = uIObjectListItems[j];
                            listItem.idItem.SetWidth(sortTitle.ContentMaxWidth);
                        }
                    }
                    else if (i == 1)
                    {
                        for (int j = 0; j < itemCount; j++)
                        {
                            UIObjectListItem listItem = uIObjectListItems[j];
                            listItem.textItem.SetWidth(sortTitle.ContentMaxWidth);
                        }
                    }
                    else
                    {
                        for (int j = 0; j < itemCount; j++)
                        {
                            UIObjectListItem listItem = uIObjectListItems[j];
                            listItem.Add("", sortTitle.ContentMaxWidth, sortTitle.alignment);
                        }
                    }
                }
                else
                {
                    if (i == 0)
                    {
                        uIPersonSortButton = sortTitleItem;
                    }
                    else
                    {
                        if (i - 1 < sortButtonPool.Count)
                            uIPersonSortButton = sortButtonPool[i - 1];
                        else
                            uIPersonSortButton = CreateSortButtonItem();
                    }

                    uIPersonSortButton.gameObject.SetActive(true);
                    uIPersonSortButton.Clear().SetWidth(sortTitle.ContentMaxWidth).SetName(sortTitle.name);

                    uIPersonSortButton.onClick = up => SortColumn(sortTitle, up);

                    if (i > 0)
                    {
                        for (int j = 0; j < itemCount; j++)
                        {
                            UIObjectListItem listItem = uIObjectListItems[j];
                            listItem.Add("", sortTitle.ContentMaxWidth, sortTitle.alignment);
                        }
                    }
                    else
                    {
                        for (int j = 0; j < itemCount; j++)
                        {
                            UIObjectListItem listItem = uIObjectListItems[j];
                            listItem.textItem.SetWidth(sortTitle.ContentMaxWidth);
                        }
                    }
                }
            }
            if (hasId)
            {
                for (int i = sortItems.Count - 2; i < sortButtonPool.Count; i++)
                    sortButtonPool[i].gameObject.SetActive(false);
            }
            else
            {
                for (int i = sortItems.Count - 1; i < sortButtonPool.Count; i++)
                    sortButtonPool[i].gameObject.SetActive(false);
            }

            if (sortBySelectItem != null)
            {
                sortBySelectItem.onClick = (up) =>
                {
                    if (OnSortRequest != null)
                    {
                        OnSortRequest(null, up);
                        return;
                    }
                    if (up)
                    {
                        Objects.Sort((a, b) =>
                        {
                            bool containA = multiSelectList.Contains(a.Id);
                            bool containB = multiSelectList.Contains(b.Id);
                            if (containA == containB)
                            {
                                return a.Id.CompareTo(b.Id);
                            }
                            else
                            {
                                return containA.CompareTo(containB);
                            }
                        });

                    }
                    else
                    {
                        Objects.Sort((a, b) =>
                        {
                            bool containA = multiSelectList.Contains(a.Id);
                            bool containB = multiSelectList.Contains(b.Id);
                            if (containA == containB)
                            {
                                return a.Id.CompareTo(b.Id);
                            }
                            else
                            {
                                return -containA.CompareTo(containB);
                            }
                        });
                    }
                    RefreshKeepScrollPosition();
                };
            }
        }

        void SortColumn(ObjectSortTitle title, bool ascending)
        {
            if (OnSortRequest != null)
            {
                OnSortRequest(title, ascending);
                return;
            }
            ObjectSortTitle.SortList(Objects, title.Sort, ascending);
            RefreshKeepScrollPosition();
        }

        // 只有数据行改变时复用已有表头与单元格，保留横向位置，候选减少后钳制纵向位置。
        public void RefreshRows(bool resetScroll = false)
        {
            if (Objects == null || itemCount <= 0) return;
            if (resetScroll) startIndex = 0;
            int count = Objects.Count;
            scrollbar.transform.parent.gameObject.SetActive(count > itemCount);
            scrollbar.size = count <= itemCount ? 1f : Mathf.Max(.1f, (float)itemCount / count);
            RefreshKeepScrollPosition();
        }

        // 共享列表切换列后恢复当前分页的排序指示。-1 是选中列，-2 表示未排序。
        public void ShowSortColumn(int column, bool ascending)
        {
            void Show(UISortButton button, int index)
            {
                if (!button) return;
                button.up.enabled = column == index && ascending;
                button.down.enabled = column == index && !ascending;
            }
            Show(sortBySelectItem, -1);
            if (hasId) Show(idTitleItem, 0);
            Show(sortTitleItem, hasId ? 1 : 0);
            int offset = hasId ? 2 : 1;
            for (int i = 0; i < sortItems.Count - offset; ++i) Show(sortButtonPool[i], i + offset);
        }

        public void OnRefresh()
        {
            if (OnDataRefresh != null)
            {
                OnDataRefresh();
                return;
            }
            // 重置状态和位置
            for (int j = 0; j < uIObjectListItems.Length; j++)
            {
                UIObjectListItem listItem = uIObjectListItems[j];
                listItem.SetOver(false);
            }

            UpdateItemStartIndex(startIndex);
        }

        public void UpShow()
        {
            if (startIndex > 0)
                startIndex--;
            RefreshKeepScrollPosition();
        }

        public void DownShow()
        {
            if (startIndex < Objects.Count - itemCount)
                startIndex++;

            RefreshKeepScrollPosition();
        }

        public void OnScrollBarValueChange(float value)
        {
            startIndex = (int)UnityEngine.Mathf.Lerp(0, Objects.Count - itemCount, value);
            UpdateItemStartIndex(startIndex);
        }

        /// <summary>
        /// 按当前 startIndex 重绘并同步滚动条，保持玩家正在浏览的视觉位置。
        /// 与 UIObjectDisplay.RefreshKeepScrollPosition 同口径：点表头只改排序规则，
        /// 不应把玩家翻到的行顶回顶部（候选不足一屏时 maxStart 为 0，直接归零，避免除零）。
        /// </summary>
        void RefreshKeepScrollPosition()
        {
            int maxStart = Objects != null ? Objects.Count - itemCount : 0;
            if (maxStart < 0) maxStart = 0;
            if (startIndex > maxStart) startIndex = maxStart;
            if (startIndex < 0) startIndex = 0;
            UpdateItemStartIndex(startIndex);
            scrollbar.SetValueWithoutNotify(maxStart <= 0 ? 0 : (float)startIndex / (float)maxStart);
        }

        public void OnScrollBar_H_ValueChange(float value)
        {
            float dis = (float)itemWidth - (float)maskRect.rect.width;
            float pos = -(int)UnityEngine.Mathf.Lerp(0, dis, value);
            foreach (RectTransform r in contentRect)
            {
                Vector2 p = r.anchoredPosition;
                p.x = pos;
                r.anchoredPosition = p;
            }

            for (int j = 0; j < uIObjectListItems.Length; j++)
            {
                UIObjectListItem listItem = uIObjectListItems[j];
                Vector2 p = listItem.contentRect.anchoredPosition;
                p.x = pos;
                listItem.contentRect.anchoredPosition = p;
            }
        }

        public virtual void UpdateItemStartIndex(int startIndex)
        {
            if (Objects == null)
                return;
            // startIndex 由滚动条 Lerp(0, Count - itemCount, value) 算出，候选不足一屏时
            // 区间为负会得到负下标；上界也会因曲线取整越界。这里统一钳制，
            // 否则 Objects[i + startIndex] 会抛 ArgumentOutOfRangeException
            // （实战崩栈：OnScrollBarValueChange → UpdateItemStartIndex）。
            int dataCount = Objects.Count;
            int maxStart = dataCount - itemCount;
            if (maxStart < 0) maxStart = 0;
            if (startIndex < 0) startIndex = 0;
            else if (startIndex > maxStart) startIndex = maxStart;

            for (int i = 0; i < itemCount; i++)
            {
                UIObjectListItem listItem = uIObjectListItems[i];
                if (i + startIndex < dataCount)
                {
                    SangoObject sango = Objects[i + startIndex];
                    listItem.Set(sango, sortItems);
                }
                else
                {
                    listItem.Set(null, sortItems);
                }
                listItem.index = i + startIndex;

                // 多选模式下同步选中高亮,避免滚动后选中标记错位
                if (OnMultiSelectCall != null)
                {
                    listItem.SetSelected(multiSelectList.Contains(listItem.index));
                }
            }
        }

        /// <summary>
        /// 程序化选中指定索引的对象 - 取消旧选中、滚动到可视区域并触发选中回调
        /// </summary>
        /// <param name="index">目标索引</param>
        public void SelectIndex(int index)
        {
            if (Objects == null || index < 0 || index >= Objects.Count)
                return;

            // 取消旧选中
            if (currentSelect != null)
            {
                currentSelect.SetSelected(false);
                currentSelect = null;
            }

            // 若目标不在当前可视范围内,滚动到目标位置
            if (index < startIndex || index >= startIndex + itemCount)
            {
                int maxStart = Objects.Count - itemCount;
                if (maxStart < 0) maxStart = 0;
                int targetStart = index - itemCount + 1;
                if (targetStart < 0) targetStart = 0;
                if (targetStart > maxStart) targetStart = maxStart;
                float value = maxStart > 0 ? (float)targetStart / (float)maxStart : 0f;
                scrollbar.SetValueWithoutNotify(value);
                OnScrollBarValueChange(value);
            }

            // 高亮对应列表项
            for (int i = 0; i < uIObjectListItems.Length; i++)
            {
                UIObjectListItem listItem = uIObjectListItems[i];
                if (listItem != null && listItem.index == index)
                {
                    currentSelect = listItem;
                    listItem.SetSelected(true);
                    break;
                }
            }

            if (OnSelectCall != null)
                OnSelectCall.Invoke(index);
        }

        /// <summary>
        /// 同步多选选中状态到可视列表项
        /// </summary>
        protected void SyncMultiSelectVisual()
        {
            for (int i = 0; i < uIObjectListItems.Length; i++)
            {
                UIObjectListItem listItem = uIObjectListItems[i];
                if (listItem != null)
                {
                    listItem.SetSelected(multiSelectList.Contains(listItem.index));
                }
            }
        }

        /// <summary>
        /// 一键全选 - 选中当前列表中的全部对象(仅多选模式有效)
        /// </summary>
        public void SelectAll()
        {
            if (Objects == null || OnMultiSelectCall == null)
                return;

            multiSelectList.Clear();
            for (int i = 0; i < Objects.Count; i++)
            {
                multiSelectList.Add(i);
            }
            SyncMultiSelectVisual();
            OnMultiSelectCall.Invoke(multiSelectList);
        }

        /// <summary>
        /// 一键取消 - 清空当前全部选中(仅多选模式有效)
        /// </summary>
        public void UnSelectAll()
        {
            if (OnMultiSelectCall == null)
                return;

            multiSelectList.Clear();
            SyncMultiSelectVisual();
            OnMultiSelectCall.Invoke(multiSelectList);
        }

        /// <summary>
        /// 程序化设置多选索引 - 用于列表刷新后恢复选中状态
        /// </summary>
        /// <param name="indexes">目标索引集合</param>
        public void SetMultiSelect(List<int> indexes)
        {
            multiSelectList.Clear();
            uniqueIndexes.Clear();
            if (indexes != null)
            {
                for (int i = 0; i < indexes.Count; i++)
                {
                    int index = indexes[i];
                    if (Objects != null && index >= 0 && index < Objects.Count && uniqueIndexes.Add(index))
                    {
                        multiSelectList.Add(index);
                    }
                }
            }
            SyncMultiSelectVisual();
            if (OnMultiSelectCall != null)
            {
                OnMultiSelectCall.Invoke(multiSelectList);
            }
        }

        public void OnClose()
        {
            for (int i = 0; i < sortButtonPool.Count; i++)
                sortButtonPool[i].gameObject.SetActive(false);
        }

        public void OnCancel()
        {

        }

        public void Update()
        {
            if (!isMouseOver) return;

            Vector2 scrollWheel = Input.mouseScrollDelta;
            if (scrollWheel.y > 0)
            {
                UpShow();
            }
            else if (scrollWheel.y < 0)
            {
                DownShow();
            }
        }
        bool dragFlag = false;
        UIObjectListItem currentSelectItem;

        public void OnPersonListItemPressDown(UIObjectListItem item)
        {
            if (OnMultiSelectCall == null)
                return;
            item.SetPressd(true);
            currentSelectItem = item;
            dragFlag = !item.IsSelected();
        }


        public void OnPersonListSelected(UIObjectListItem item)
        {
            OnSelect(item);
        }

        public void OnPersonListItemPressUp(UIObjectListItem item)
        {
            if (OnMultiSelectCall == null)
                return;
            item.SetPressd(false);
            if (TouchScrolling) return;
            Call();
            if (Input.GetMouseButtonUp(1))
                return;

            //for (int i = 0; i < itemCount; i++)
            //{
            //    RectTransform itemRect = uIObjectListItemsRect[i];
            //    UIObjectListItem listItem = uIObjectListItems[i];
            //    if (listItem == currentSelectItem && RectTransformUtility.RectangleContainsScreenPoint(itemRect, Input.mousePosition, Sango.Core.Game.Instance.UICamera))
            //    {
            //        OnPersonListSelected(item);
            //        break;
            //    }
            //}
        }

        public void OnDragPersonListSelected(UIObjectListItem item)
        {
            if (TouchScrolling) return;
            if (OnMultiSelectCall == null)
                return;

            if (item.index >= Objects.Count)
                return;

            if (item.IsSelected() && !dragFlag)
            {
                item.SetSelected(false);
                multiSelectList.Remove(item.index);
            }
            else if (!item.IsSelected() && dragFlag)
            {
                if (item.index < Objects.Count)
                {
                    item.SetSelected(true);
                    multiSelectList.Add(item.index);
                }
            }

            for (int i = 0; i < itemCount; i++)
            {
                RectTransform itemRect = uIObjectListItemsRect[i];
                UIObjectListItem listItem = uIObjectListItems[i];
                if (listItem != item && RectTransformUtility.RectangleContainsScreenPoint(itemRect, Input.mousePosition, Sango.Core.Game.Instance.UICamera))
                {
                    if (listItem.index >= Objects.Count)
                        return;

                    if (listItem.IsSelected() && !dragFlag)
                    {
                        listItem.SetSelected(false);
                        multiSelectList.Remove(listItem.index);
                    }
                    else if (!listItem.IsSelected() && dragFlag)
                    {
                        listItem.SetSelected(true);
                        multiSelectList.Add(listItem.index);
                    }
                }
            }
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            isMouseOver = true;
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            isMouseOver = false;
        }
    }
}
