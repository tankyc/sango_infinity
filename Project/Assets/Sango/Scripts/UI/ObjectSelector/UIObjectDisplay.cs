using Sango.Core;
using Sango.Core.Player;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
namespace Sango.UI
{
    public class UIObjectDisplay : UGUIWindow
    {
        public Text title;
        public List<ObjectSortTitle> sortItems;
        public UIToggleItem[] toggleGroup;
        public UIObjectListItem[] uIObjectListItems;
        public UIObjectListItem creatItemObj;
        public Scrollbar scrollbar;
        public Scrollbar scrollbar_h;
        protected List<UISortButton> sortButtonPool = new List<UISortButton>();
        public UISortButton sortTitleItem;
        public GameObject selectSortBtn;
        public RectTransform sorltTitleTransform;
        public RectTransform maskRect;
        public RectTransform[] contentRect;
        ObjectsDisplaySystem objectSelectSystem;
        protected int startIndex = 0;
        protected float itemWidth = 0;
        protected int itemCount = 0;

        public RectTransform btnRoot;
        public UIButtonItem[] buttons;
        public Button sureBtn;
        public UISortButton sortBySelectItem;

        bool clickMode = false;

        protected override void Awake()
        {
            for (int i = 0; i < toggleGroup.Length; i++)
            {
                toggleGroup[i].toggle.onValueChanged.RemoveAllListeners();
                int btIndex = i;
                toggleGroup[i].toggle.onValueChanged.AddListener((b) => OnSortGroupChanged(btIndex, b));
            }
        }

        protected UISortButton CreateSortButtonItem()
        {
            GameObject btn = GameObject.Instantiate(sortTitleItem.gameObject, sorltTitleTransform);
            UISortButton sortBtn = btn.GetComponent<UISortButton>();
            sortButtonPool.Add(sortBtn);
            return sortBtn;
        }
        public override void OnOpen(params object[] objects)
        {
            this.objectSelectSystem = objects[0] as ObjectsDisplaySystem;
            Init(objectSelectSystem);
        }

        public virtual void Init(ObjectsDisplaySystem objectSelectSystem)
        {
            this.objectSelectSystem = objectSelectSystem;
            // 反向绑定：过滤（搜索 / 勾选联动）后由系统直接驱动本窗口重绘，
            // 不依赖 WindowInterface 是否已赋值
            if (objectSelectSystem != null)
                objectSelectSystem.BindDisplay(this);
            title.text = objectSelectSystem.customSortTitleName;
            ApplySortItems(objectSelectSystem.customSortItems);

            // 点选模式
            clickMode = objectSelectSystem.ClickMode;
            // 纯浏览模式：与点选模式一样属于"没有勾选语义"的形态 —— 隐藏勾选列表头
            // （全选/取消全选）、每行的勾选圆点、确定按钮与底部功能按钮，只保留「返回」。
            bool noSelect = clickMode || objectSelectSystem.BrowseMode;
            selectSortBtn.SetActive(!noSelect);
            sureBtn?.gameObject.SetActive(!noSelect);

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

            // 表卡（排序组）：
            //   · 单表卡模式（如国库预览）—— 列定义固定、窗口标题已经显示了列表名，
            //     整排表卡都不要：卡位数量来自 prefab 槽位，不关就会平白多出一排同名标签；
            //     而且卡宽是按两个字设计的，塞进"国库（刘表）"会被截断。
            //   · 普通模式 —— 第 1 张卡是当前列表名，其余卡按系统给出的分组名显示；
            //     名字为空的卡位隐藏（由"有几个真实分组"决定，而不是 prefab 槽位数）。
            if (objectSelectSystem.HideSortGroups)
            {
                for (int i = 0; i < toggleGroup.Length; i++)
                    toggleGroup[i].gameObject.SetActive(false);
            }
            else
            {
                // 【必须恢复第 1 张卡】上一轮如果是单表卡模式（国库预览），这里的所有卡都被关过；
                // 只 SetTitle 不会把 GameObject 重新激活，会让后续所有选择器都看不到当前列表名。
                if (!toggleGroup[0].gameObject.activeSelf)
                    toggleGroup[0].gameObject.SetActive(true);
                toggleGroup[0].SetTitle(objectSelectSystem.customSortTitleName).toggle.isOn = true;
                for (int i = 1; i < toggleGroup.Length; i++)
                {
                    string groupName = objectSelectSystem.GetSortTitleGroupName(i);
                    if (string.IsNullOrEmpty(groupName))
                    {
                        toggleGroup[i].gameObject.SetActive(false);
                    }
                    else
                    {
                        toggleGroup[i].SetTitle(groupName);
                        toggleGroup[i].gameObject.SetActive(true);
                    }
                }
            }

            startIndex = 0;
            int dataCount = objectSelectSystem.Objects.Count;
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
                listItem.selectItem.gameObject.SetActive(!noSelect);
                listItem.SetOver(false);
            }

            UpdateSortContent();
            OnScrollBarValueChange(0);

            foreach (RectTransform r in contentRect)
            {
                Vector2 p = r.anchoredPosition;
                p.x = 0;
                r.anchoredPosition = p;
            }

            // 浏览模式连底部功能按钮（如"地图"）也不给：整个界面只留「返回」
            bool hasButtons = objectSelectSystem.buttonDatas != null && !objectSelectSystem.BrowseMode;
            btnRoot.gameObject.SetActive(hasButtons);
            if (hasButtons)
            {
                for (int i = 0; i < buttons.Length; i++)
                {
                    UIButtonItem buttonItem = buttons[i];
                    if (i >= objectSelectSystem.buttonDatas.Count)
                    {
                        buttonItem.gameObject.SetActive(false);
                        continue;
                    }
                    ObjectsDisplaySystem.ButtonData buttonData = objectSelectSystem.buttonDatas[i];
                    buttonItem.gameObject.SetActive(true);
                    buttonItem.SetTitle(buttonData.title).SetStyle(buttonData.style).BindAction(buttonData.action);
                }
            }

        }

        /// <summary>
        /// 应用列定义：把"动态特技组"标记展开成 N 个真实特技列，只更新本窗口的列缓存。
        ///
        /// 【为什么不回写系统】界面渲染、列宽、点表头排序全部读本窗口的 <see cref="sortItems"/>
        ///（排序比较器由闭包里的 sortTitle 提供），系统侧不需要"当前显示列"。
        /// 历史实现把当前列回写进系统的 customSortItems，而 customSortItems 正是
        /// 第 1 个排序组的列定义（各选择器 GetSortTitleGroup(0) 直接返回它）——
        /// 于是点一次别的分组就把第 1 组的列顶掉，再点回来仍是上一组的列，
        /// 表现就是"切换 title 后切不回来"。不回写后，第 1 组永远是初始列。
        ///
        /// 【幂等】对已展开的列表调用无副作用（ExpandFeatureGroups 原样返回）。
        /// </summary>
        /// <param name="titles">系统给出的列定义（可能含 FeatureGroupTitle 标记）</param>
        void ApplySortItems(List<ObjectSortTitle> titles)
        {
            sortItems = PersonSortFunction.ExpandFeatureGroups(titles);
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
            // 【重置可视行数】itemCount 是"当前可视行数"，基准永远是列表项总数。
            // 原实现在横向滚动条出现时做 itemCount--，却不重置基准，
            // 于是每次切换排序组都会在上一轮结果上再减 1：切几次之后列表可视行数
            // 越来越少，表现就是"切换 title 后数据显示位置/条数变了"。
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

                uIPersonSortButton.onClick = (up) =>
                {
                    // 排序同时作用于"完整候选集"与"当前显示列表"：
                    // 否则清空搜索后顺序会跳回旧值，与玩家刚看到的排列对不上
                    ObjectSelectSystem selectSystem = objectSelectSystem as ObjectSelectSystem;
                    if (selectSystem != null)
                    {
                        selectSystem.SortObjects(sortTitle.Sort, up);
                    }
                    else
                    {
                        // 非 ObjectSelectSystem 的视图只有显示列表，走统一的确定性排序
                        ObjectSortTitle.SortList(objectSelectSystem.Objects, sortTitle.Sort, up);
                    }
                    // 【保持浏览位置】点表头只改排序规则，不应把玩家翻到的行顶掉。
                    // 原实现是 SetValueWithoutNotify(0) + OnScrollBarValueChange(0)，
                    // 等于强制回到第一行。
                    RefreshKeepScrollPosition();
                };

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

            // 【负下标防护】sortItems 为空是完全合法的调用：人物创建界面的"官职选择"
            // 就是用 new List<ObjectSortTitle>() 打开选择窗
            // （UIPersonCreateDetail.OpenOfficialSelect，不需要任何排序表头）。
            // 原写法从 sortItems.Count - 1 = -1 起遍历，第一轮就取 sortButtonPool[-1]，
            // 抛 ArgumentOutOfRangeException（实测栈：OpenOfficialSelect → ObjectSelectSystem.Start
            // → UIObjectSelector.Init → UpdateSortContent:249），选官职窗口直接打不开。
            // 空表时从 0 开始、把整排按钮（含首列的 sortTitleItem）全部关掉即可。
            if (sortItems.Count == 0)
            {
                if (sortTitleItem != null)
                    sortTitleItem.gameObject.SetActive(false);
                for (int i = 0; i < sortButtonPool.Count; i++)
                    sortButtonPool[i].gameObject.SetActive(false);
                return;
            }

            for (int i = sortItems.Count - 1; i < sortButtonPool.Count; i++)
                sortButtonPool[i].gameObject.SetActive(false);

            if (sortBySelectItem != null)
            {
                sortBySelectItem.onClick = (up) =>
                {
                    ObjectSelectSystem selectSystem = objectSelectSystem as ObjectSelectSystem;
                    if (selectSystem != null)
                    {
                        if (up)
                        {
                            selectSystem.Objects.Sort((a, b) =>
                            {
                                bool containA = selectSystem.selected.Contains(a);
                                bool containB = selectSystem.selected.Contains(b);
                                if(containA == containB)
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
                            selectSystem.Objects.Sort((a, b) =>
                            {
                                bool containA = selectSystem.selected.Contains(a);
                                bool containB = selectSystem.selected.Contains(b);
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
                    }
                };
            }
        }

        public override void OnRefresh()
        {
            base.OnRefresh();
            // 重置状态和位置
            for (int j = 0; j < uIObjectListItems.Length; j++)
            {
                UIObjectListItem listItem = uIObjectListItems[j];
                listItem.SetOver(false);
            }
            UpdateItemStartIndex(startIndex);
        }

        /// <summary>
        /// 数据源被过滤后重绘:
        /// 修正滚动条并尽量保持玩家当前的浏览位置
        /// </summary>
        public void RefreshByFilter()
        {
            if (objectSelectSystem == null || objectSelectSystem.Objects == null) return;

            // 搜索状态下强制回到列表顶部：沿用上一处滚动位置会把最前面的命中项
            // 藏在视野之外，玩家会以为"没有列出所有含该字的武将"
            if (objectSelectSystem.HasSearchKeyword)
                startIndex = 0;

            int dataCount = objectSelectSystem.Objects.Count;
            if (itemCount <= 0 || dataCount <= itemCount)
            {
                scrollbar.transform.parent.gameObject.SetActive(false);
                startIndex = 0;
            }
            else
            {
                scrollbar.transform.parent.gameObject.SetActive(true);
                scrollbar.size = System.Math.Max(0.1f, (float)itemCount / (float)dataCount);
                int maxStart = dataCount - itemCount;
                if (startIndex > maxStart) startIndex = maxStart;
                if (startIndex < 0) startIndex = 0;
                scrollbar.SetValueWithoutNotify((float)startIndex / (float)maxStart);
            }

            for (int j = 0; j < uIObjectListItems.Length; j++)
                uIObjectListItems[j].SetOver(false);

            UpdateItemStartIndex(startIndex);
        }

        public void UpShow()
        {
            if (startIndex > 0)
                startIndex--;
            else
                startIndex = 0;

            UpdateItemStartIndex(startIndex);
            ApplyScrollbarValue();
        }

        public void DownShow()
        {
            int maxStart = GetMaxStartIndex();
            if (startIndex < maxStart)
                startIndex++;

            UpdateItemStartIndex(startIndex);
            ApplyScrollbarValue();
        }

        public void OnScrollBarValueChange(float value)
        {
            // 【下标防护】候选数少于可视行数时 (Objects.Count - itemCount) 是负数，
            // Mathf.Lerp(0, 负数, value) 会得到负下标，随后 UpdateItemStartIndex 取
            // Objects[负下标] 直接抛 ArgumentOutOfRangeException
            //（实测栈：UIObjectDisplay.UpShow → UIObjectSelector.UpdateItemStartIndex:98）。
            // 统一按 [0, maxStart] 夹取，maxStart 不足时固定为 0。
            int maxStart = GetMaxStartIndex();
            startIndex = (int)UnityEngine.Mathf.Lerp(0, maxStart, value);
            if (startIndex < 0) startIndex = 0;
            if (startIndex > maxStart) startIndex = maxStart;
            UpdateItemStartIndex(startIndex);
        }

        /// <summary>
        /// 可滚动的最大起始下标（候选不足一屏时为 0，不会是负数）。
        /// </summary>
        /// <returns>最大起始下标</returns>
        int GetMaxStartIndex()
        {
            if (objectSelectSystem == null || objectSelectSystem.Objects == null)
                return 0;
            int maxStart = objectSelectSystem.Objects.Count - itemCount;
            return maxStart > 0 ? maxStart : 0;
        }

        /// <summary>
        /// 把当前 startIndex 同步到滚动条；maxStart 为 0 时直接归零，避免除零得到 NaN。
        /// </summary>
        void ApplyScrollbarValue()
        {
            int maxStart = GetMaxStartIndex();
            if (maxStart <= 0)
            {
                scrollbar.SetValueWithoutNotify(0);
                return;
            }
            scrollbar.SetValueWithoutNotify((float)startIndex / (float)maxStart);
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
            if (objectSelectSystem == null || objectSelectSystem.Objects == null)
                return;

            // 【下标防护】与 UIObjectSelector.UpdateItemStartIndex 同因：
            // 负下标 / 超出数据范围时退化为空行，不能让 Objects[i + startIndex] 抛越界。
            if (startIndex < 0) startIndex = 0;
            int dataCount = objectSelectSystem.Objects.Count;

            for (int i = 0; i < itemCount; i++)
            {
                UIObjectListItem listItem = uIObjectListItems[i];
                int destIndex = i + startIndex;
                listItem.index = destIndex;
                if (destIndex < 0 || destIndex >= dataCount)
                    continue;

                SangoObject sango = objectSelectSystem.Objects[destIndex];
                for (int j = 0; j < sortItems.Count; j++)
                {
                    ObjectSortTitle sortTitle = sortItems[j];
                    listItem.Set(j, sortTitle.GetValueStr(sango));
                }
            }
        }


        public override void OnClose()
        {
            base.OnClose();
            for (int i = 0; i < sortButtonPool.Count; i++)
                sortButtonPool[i].gameObject.SetActive(false);
        }

        public void OnCancel()
        {
            objectSelectSystem.OnCancel();
        }

        public void OnSortGroupChanged(int index, bool b)
        {
            if (b)
            {
                ApplySortItems(objectSelectSystem.GetSortTitleGroup(index));
                UpdateSortContent();
                // 【保持浏览位置】切换排序组只是换"看哪几列/按什么排"，
                // 不应把玩家正在浏览的位置顶掉。原实现调用 OnScrollBarValueChange(0)
                // 会把 startIndex 归零、列表跳回第一行。
                RefreshKeepScrollPosition();
            }

        }

        /// <summary>
        /// 按当前 startIndex 重绘列表并同步滚动条，保持玩家正在浏览的视觉位置。
        /// 用于“切换排序组”和“点表头改排序”：这两类操作只改变排序规则与列定义，
        /// 数据行在屏幕上的位置应当保持不变（否则翻到第 N 行点一下排序就被顶回顶部）。
        /// </summary>
        void RefreshKeepScrollPosition()
        {
            int maxStart = GetMaxStartIndex();
            if (startIndex > maxStart) startIndex = maxStart;
            if (startIndex < 0) startIndex = 0;
            UpdateItemStartIndex(startIndex);
            ApplyScrollbarValue();
        }

        public virtual void Update()
        {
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

        public void SortBySelected()
        {
            // 排序同时作用于"完整候选集"与"当前显示列表"：
            // 否则清空搜索后顺序会跳回旧值，与玩家刚看到的排列对不上
            ObjectSelectSystem selectSystem = objectSelectSystem as ObjectSelectSystem;
            if (selectSystem != null)
            {
                selectSystem.Objects.Sort((a, b) => -selectSystem.selected.Contains(a).CompareTo(selectSystem.selected.Contains(b)));
                RefreshKeepScrollPosition();
            }
        }
    }
}
