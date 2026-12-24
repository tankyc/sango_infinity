using Sango.Core;
using Sango.Core.Player;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    /// <summary>
    /// 剧本编辑器主窗口 - 通过分页管理剧本的编辑
    /// 分页: 剧本信息、武将、势力、军团、城池
    /// 关联窗口: window_scenario_edit
    /// </summary>
    public class UIScenarioEdit : UGUIWindow
    {
        public GameObject menuObject;
        public GameObject contentObject;


        #region 顶部工具栏
        /// <summary>
        /// 新建剧本按钮
        /// </summary>
        public Button newButton;

        /// <summary>
        /// 加载剧本按钮
        /// </summary>
        public Button loadButton;

        /// <summary>
        /// 保存剧本按钮
        /// </summary>
        public Button saveButton;

        /// <summary>
        /// 当前剧本名称标签
        /// </summary>
        public Text scenarioNameText;
        #endregion

        #region 分页页签开关
        /// <summary>
        /// 剧本信息页签
        /// </summary>
        public Toggle infoTabButton;

        /// <summary>
        /// 武将页签
        /// </summary>
        public Toggle personTabButton;

        /// <summary>
        /// 势力页签
        /// </summary>
        public Toggle forceTabButton;

        /// <summary>
        /// 军团页签
        /// </summary>
        public Toggle corpsTabButton;

        /// <summary>
        /// 城池页签
        /// </summary>
        public Toggle cityTabButton;
        #endregion

        #region 分页内容
        /// <summary>
        /// 剧本信息分页
        /// </summary>
        public GameObject infoTabPage;

        /// <summary>
        /// 武将分页
        /// </summary>
        public GameObject personTabPage;

        /// <summary>
        /// 势力分页
        /// </summary>
        public GameObject forceTabPage;

        /// <summary>
        /// 军团分页
        /// </summary>
        public GameObject corpsTabPage;

        /// <summary>
        /// 城池分页
        /// </summary>
        public GameObject cityTabPage;
        #endregion

        #region 共享对象列表
        /// <summary>
        /// 共享对象列表 - 武将/势力/军团/城池各分页共用的UIObjectDisplayPlane,
        /// 切换分页时通过Init将列表刷新为对应分页的数据源
        /// </summary>
        public UIObjectDisplayPlane objectList;
        #endregion

        #region 公共操作按钮
        /// <summary>
        /// 新建按钮(公共) - 按当前分页执行不同的新建逻辑
        /// 武将页:新建武将 势力页:新建势力 军团页:新建军团
        /// </summary>
        public Button createButton;

        /// <summary>
        /// 删除按钮(公共) - 按当前分页删除选中的对象(支持多选)
        /// 武将页:删除武将 势力页:删除势力 军团页:删除军团
        /// </summary>
        public Button deleteButton;

        /// <summary>
        /// 导入按钮(公共) - 按当前分页执行不同的导入逻辑
        /// 城池页:导入城池数据
        /// </summary>
        public Button importButton;
        #endregion

        #region 过滤器与多选组件
        /// <summary>
        /// 过滤条件输入框 - 条目以空格分隔,条件类型与条件值以:分隔,支持比较符
        /// 示例: 类型:势力 统率&gt;70 姓名:曹 性别:1
        /// </summary>
        public InputField filterInput;

        /// <summary>
        /// 应用过滤按钮
        /// </summary>
        public Button filterButton;

        /// <summary>
        /// 清除过滤按钮
        /// </summary>
        public Button filterClearButton;

        /// <summary>
        /// 一键全选按钮 - 选中当前分页列表中的全部对象
        /// </summary>
        public Button selectAllButton;

        /// <summary>
        /// 一键取消按钮 - 清空当前分页列表的全部选中
        /// </summary>
        public Button unSelectAllButton;
        #endregion

        #region 剧本信息页组件
        /// <summary>
        /// 剧本名称输入框
        /// </summary>
        public InputField infoNameInput;

        /// <summary>
        /// 剧本描述输入框
        /// </summary>
        public InputField descriptionInput;

        /// <summary>
        /// 剧本年份按钮(点击调用 UICalculator)
        /// </summary>
        public Button yearButton;

        /// <summary>
        /// 剧本年份显示文本
        /// </summary>
        public Text yearText;

        /// <summary>
        /// 剧本月份按钮(点击调用 UICalculator)
        /// </summary>
        public Button monthButton;

        /// <summary>
        /// 剧本月份显示文本
        /// </summary>
        public Text monthText;

        // 日期不开放修改，沿用原剧本的开局日。

        /// <summary>
        /// 剧本类型下拉框(0普通剧本 1玩家剧本)
        /// </summary>
        public UIDropdownField typeDropdownField;

        /// <summary>
        /// 剧本Id按钮(点击调用 UICalculator)
        /// </summary>
        public Button idButton;

        /// <summary>
        /// 剧本Id显示文本
        /// </summary>
        public Text idText;

        /// <summary>
        /// 地图类型下拉框(Mod下Map目录的bin文件名)
        /// </summary>
        public UIDropdownField mapTypeDropdownField;

        /// <summary>
        /// 剧本信息 · 寿命模式下拉框。
        ///
        /// 选项：跟随剧本参数 / 史实 / 长寿 / 虚构 / 无死亡
        /// （下标 0 表示 ScenarioInfo.lifeMode = -1，即不锁定、由剧本参数决定）。
        /// 这里选了"非跟随"之后，剧本参数界面里的「寿命模式」会变为只读 —— 见 UIScenarioVariables。
        ///
        /// 允许为空：老版本 Prefab 上没有挂这个控件时，本项不显示（判定处已判空）。
        /// </summary>
        public UIDropdownField lifeModeDropdownField;
        #endregion

        /// <summary>
        /// 当前分页索引(0剧本信息 1武将 2势力 3军团 4城池)
        /// </summary>
        private int currentTab = -1;

        /// <summary>
        /// 触发刷新时的标识 - 防止OnValueChanged循环触发
        /// </summary>
        private bool refreshing;

        // 每个分页保留自己的查询和排序。共用一个列表时只需保留当前页的源数据与展示数据。
        private sealed class ListPage
        {
            public string query = "";
            public SangoObjectFilter filter;
            public List<ObjectSortTitle> titles;
            public int sortColumn = -2; // -2 未排序，-1 按选中状态排序
            public bool ascending;
        }

        private readonly ListPage[] pages = { null, new ListPage(), new ListPage(), new ListPage(), new ListPage() };
        private readonly List<SangoObject> sourceRows = new List<SangoObject>();
        private readonly List<SangoObject> displayRows = new List<SangoObject>();
        private readonly Dictionary<SangoObject, int> rowByObject = new Dictionary<SangoObject, int>();
        private readonly HashSet<SangoObject> selectedObjects = new HashSet<SangoObject>();
        private readonly List<int> selectedRows = new List<int>();
        private readonly Dictionary<Force, int> cityCounts = new Dictionary<Force, int>();
        private int boundTab = -1;
        private Scenario infoScenario;
        private readonly List<string> mapOptions = new List<string>();
        private readonly HashSet<string> mapNames = new HashSet<string>(StringComparer.Ordinal);
        private static readonly List<string> TypeOptions = new List<string> { "玩家剧本", "普通剧本" };
        private static readonly List<string> LifeOptions = new List<string> { "跟随剧本参数", "史实", "长寿", "虚构", "无死亡" };

        /// <summary>
        /// 当前选中的武将(多选时的主选中项,即最后选中的一项)
        /// </summary>
        private Person selectedPerson;

        /// <summary>
        /// 当前选中的势力(多选时的主选中项,即最后选中的一项)
        /// </summary>
        private Force selectedForce;

        /// <summary>
        /// 当前选中的军团(多选时的主选中项,即最后选中的一项)
        /// </summary>
        private Corps selectedCorps;

        /// <summary>
        /// 当前选中的城池(多选时的主选中项,即最后选中的一项)
        /// </summary>
        private City selectedCity;

        /// <summary>
        /// 当前多选选中的武将列表
        /// </summary>
        private List<Person> selectedPersons = new List<Person>();

        /// <summary>
        /// 当前多选选中的势力列表
        /// </summary>
        private List<Force> selectedForces = new List<Force>();

        /// <summary>
        /// 当前多选选中的军团列表
        /// </summary>
        private List<Corps> selectedCorpsList = new List<Corps>();

        /// <summary>
        /// 当前多选选中的城池列表
        /// </summary>
        private List<City> selectedCities = new List<City>();

        #region 窗口生命周期
        protected override void Awake()
        {
            base.Awake();
            BindEvents();
            if (Application.isMobilePlatform)
            {
                if (objectList) objectList.EnableTouchScrolling();
                foreach (var button in new[] { newButton, loadButton, saveButton, createButton, deleteButton,
                    importButton, filterButton, filterClearButton, selectAllButton, unSelectAllButton, yearButton, monthButton, idButton })
                    if (button) EditorMobileLayout.Expand(button.targetGraphic, 2, 5);
            }
        }

        /// <summary>
        /// 窗口打开 - 绑定事件并初始化分页
        /// </summary>
        /// <param name="objects">参数列表</param>
        public override void OnOpen()
        {
            menuObject.SetActive(true);
            contentObject.SetActive(false);
            if (objectList) objectList.hasId = true;
        }

        public void OnScenarioLoaded()
        {
            ResetEditorPages();
            menuObject.SetActive(false);
            contentObject.SetActive(true);
            RefreshScenarioName();
            SetTab(0);
        }

        public override void OnClose()
        {
            ResetSaveFeedback();
            base.OnClose();
            ResetEditorPages();
        }

        private void ResetEditorPages()
        {
            currentTab = boundTab = -1;
            infoScenario = null;
            mapNames.Clear();
            mapOptions.Clear();
            sourceRows.Clear();
            displayRows.Clear();
            selectedRows.Clear();
            selectedObjects.Clear();
            rowByObject.Clear();
            cityCounts.Clear();
            for (int i = 1; i < pages.Length; ++i)
            {
                var page = pages[i];
                page.query = "";
                page.filter = null;
                page.sortColumn = -2;
                page.ascending = false;
            }
            if (filterInput) filterInput.SetTextWithoutNotify("");
            selectedPerson = null;
            selectedForce = null;
            selectedCorps = null;
            selectedCity = null;
            selectedPersons.Clear();
            selectedForces.Clear();
            selectedCorpsList.Clear();
            selectedCities.Clear();
        }

        /// <summary>
        /// 刷新窗口 - 刷新全部数据
        /// </summary>
        public override void OnRefresh()
        {
            RefreshAll();
        }
        #endregion

        #region 事件绑定
        /// <summary>
        /// 绑定UI事件
        /// </summary>
        private void BindEvents()
        {
            if (newButton != null) newButton.onClick.AddListener(OnNewClick);
            if (loadButton != null) loadButton.onClick.AddListener(OnLoadClick);

            if (saveButton != null) saveButton.onClick.AddListener(OnSaveClick);

            if (infoTabButton != null) infoTabButton.onValueChanged.AddListener((on) => { if (on) SetTab(0); });
            if (personTabButton != null) personTabButton.onValueChanged.AddListener((on) => { if (on) SetTab(1); });
            if (forceTabButton != null) forceTabButton.onValueChanged.AddListener((on) => { if (on) SetTab(2); });
            if (corpsTabButton != null) corpsTabButton.onValueChanged.AddListener((on) => { if (on) SetTab(3); });
            if (cityTabButton != null) cityTabButton.onValueChanged.AddListener((on) => { if (on) SetTab(4); });

            if (infoNameInput != null) infoNameInput.onEndEdit.AddListener(OnInfoNameEndEdit);
            if (descriptionInput != null) descriptionInput.onEndEdit.AddListener(OnDescriptionEndEdit);
            if (yearButton != null) yearButton.onClick.AddListener(OnYearClick);
            if (monthButton != null) monthButton.onClick.AddListener(OnMonthClick);
            if (idButton != null) idButton.onClick.AddListener(OnIdClick);

            // 绑定公共操作按钮事件
            if (createButton != null) createButton.onClick.AddListener(OnCreateObjectClick);
            if (deleteButton != null) deleteButton.onClick.AddListener(OnDeleteObjectClick);
            if (importButton != null) importButton.onClick.AddListener(OnImportObjectClick);

            // 绑定过滤器与多选按钮事件
            if (filterButton != null) filterButton.onClick.AddListener(OnFilterApply);
            if (filterClearButton != null) filterClearButton.onClick.AddListener(OnFilterClear);
            if (filterInput != null) filterInput.onEndEdit.AddListener(OnFilterInputEndEdit);
            if (selectAllButton != null) selectAllButton.onClick.AddListener(OnSelectAllClick);
            if (unSelectAllButton != null) unSelectAllButton.onClick.AddListener(OnUnSelectAllClick);

            // 绑定共享列表的多选回调 - 根据当前分页分发到对应的处理
            if (objectList != null)
            {
                objectList.OnSelectCall = null;
                objectList.OnMultiSelectCall = OnObjectListMultiSelect;
                objectList.OnSortRequest = OnSortRequest;
                objectList.OnDataRefresh = RefreshCurrentPage;
                // 旧预制件只有 selectSortBtn 引用，选中列表头没有绑定按钮事件。
                if (!objectList.sortBySelectItem && objectList.selectSortBtn)
                    objectList.sortBySelectItem = objectList.selectSortBtn.GetComponent<UISortButton>();
                var selectSort = objectList.sortBySelectItem;
                if (selectSort && selectSort.button && selectSort.button.onClick.GetPersistentEventCount() == 0)
                    selectSort.button.onClick.AddListener(selectSort.OnButtonClick);
            }
        }

        /// <summary>
        /// 清理所有事件监听器
        /// </summary>
        private void RemoveListeners()
        {
            if (newButton != null) newButton.onClick.RemoveListener(OnNewClick);
            if (loadButton != null) loadButton.onClick.RemoveListener(OnLoadClick);
            if (saveButton != null) saveButton.onClick.RemoveListener(OnSaveClick);

            if (infoTabButton != null) infoTabButton.onValueChanged.RemoveAllListeners();
            if (personTabButton != null) personTabButton.onValueChanged.RemoveAllListeners();
            if (forceTabButton != null) forceTabButton.onValueChanged.RemoveAllListeners();
            if (corpsTabButton != null) corpsTabButton.onValueChanged.RemoveAllListeners();
            if (cityTabButton != null) cityTabButton.onValueChanged.RemoveAllListeners();

            if (infoNameInput != null) infoNameInput.onEndEdit.RemoveAllListeners();
            if (descriptionInput != null) descriptionInput.onEndEdit.RemoveAllListeners();
            if (yearButton != null) yearButton.onClick.RemoveListener(OnYearClick);
            if (monthButton != null) monthButton.onClick.RemoveListener(OnMonthClick);
            if (idButton != null) idButton.onClick.RemoveListener(OnIdClick);

            if (createButton != null) createButton.onClick.RemoveListener(OnCreateObjectClick);
            if (deleteButton != null) deleteButton.onClick.RemoveListener(OnDeleteObjectClick);
            if (importButton != null) importButton.onClick.RemoveListener(OnImportObjectClick);

            if (filterButton != null) filterButton.onClick.RemoveListener(OnFilterApply);
            if (filterClearButton != null) filterClearButton.onClick.RemoveListener(OnFilterClear);
            if (filterInput != null) filterInput.onEndEdit.RemoveListener(OnFilterInputEndEdit);
            if (selectAllButton != null) selectAllButton.onClick.RemoveListener(OnSelectAllClick);
            if (unSelectAllButton != null) unSelectAllButton.onClick.RemoveListener(OnUnSelectAllClick);

            // 清理共享列表的选中回调
            if (objectList != null)
            {
                objectList.OnSelectCall = null;
                objectList.OnMultiSelectCall = null;
                objectList.OnSortRequest = null;
                objectList.OnDataRefresh = null;
                var selectSort = objectList.sortBySelectItem;
                if (selectSort && selectSort.button) selectSort.button.onClick.RemoveListener(selectSort.OnButtonClick);
            }
        }

        // 用展示顺序解析下标，保持用户点选顺序及最后一个主选中对象。
        private T ReadSelection<T>(List<int> indexes, List<T> selected) where T : SangoObject
        {
            selected.Clear();
            if (indexes != null)
                foreach (int index in indexes)
                    if ((uint)index < (uint)displayRows.Count && displayRows[index] is T item)
                        selected.Add(item);
            return selected.Count == 0 ? null : selected[selected.Count - 1];
        }

        private void OnObjectListMultiSelect(List<int> indexes)
        {
            switch (currentTab)
            {
                case 1: selectedPerson = ReadSelection(indexes, selectedPersons); break;
                case 2: selectedForce = ReadSelection(indexes, selectedForces); break;
                case 3: selectedCorps = ReadSelection(indexes, selectedCorpsList); break;
                case 4: selectedCity = ReadSelection(indexes, selectedCities); break;
            }
            RefreshCommonButtons();
        }

        private IReadOnlyList<SangoObject> CurrentSelection()
        {
            switch (currentTab)
            {
                case 1: return selectedPersons;
                case 2: return selectedForces;
                case 3: return selectedCorpsList;
                case 4: return selectedCities;
                default: return Array.Empty<SangoObject>();
            }
        }
        #endregion

        #region 过滤器与多选操作
        private void OnFilterApply() => SetFilter(filterInput ? filterInput.text : "");

        private void OnFilterInputEndEdit(string text)
        {
            if (!refreshing && (!filterInput || !filterInput.wasCanceled)) SetFilter(text);
        }

        private void OnFilterClear()
        {
            if (filterInput) filterInput.SetTextWithoutNotify("");
            SetFilter("");
        }

        private void SetFilter(string text)
        {
            if (refreshing || currentTab <= 0) return;
            var page = pages[currentTab];
            text = (text ?? "").Trim().Replace('：', ':').Replace('＞', '>').Replace('＜', '<').Replace('＝', '=');
            // 输入框失焦和点击“筛选”可能连续到达，同一查询只执行一次。
            if (page.query == text) return;
            page.query = text;
            page.filter = text.Length == 0 ? null : SangoObjectFilter.Parse(text);
            ApplyFilter(true);
        }

        private void OnSelectAllClick()
        {
            if (currentTab > 0 && objectList) objectList.SelectAll();
        }

        private void OnUnSelectAllClick()
        {
            if (currentTab > 0 && objectList) objectList.UnSelectAll();
        }

        private void ApplyFilter(bool resetScroll)
        {
            var page = pages[currentTab];
            displayRows.Clear();
            if (page.filter == null) displayRows.AddRange(sourceRows);
            else if (!page.filter.IsEmpty) page.filter.Filter(sourceRows, displayRows, page.titles);
            // 解析后没有有效条件的非空输入不展示任何条目，避免意外全选。
            SortAndBind(resetScroll);
        }

        private void OnSortRequest(ObjectSortTitle title, bool ascending)
        {
            if (currentTab <= 0) return;
            var page = pages[currentTab];
            page.sortColumn = title == null ? -1 : page.titles.IndexOf(title);
            page.ascending = ascending;
            SortAndBind(false);
        }

        private int CompareSelected(SangoObject a, SangoObject b) =>
            selectedObjects.Contains(a).CompareTo(selectedObjects.Contains(b));

        private void SortAndBind(bool resetScroll)
        {
            var page = pages[currentTab];
            var selection = CurrentSelection();
            if (page.sortColumn == -1)
            {
                selectedObjects.Clear();
                for (int i = 0; i < selection.Count; ++i) selectedObjects.Add(selection[i]);
                ObjectSortTitle.SortList(displayRows, CompareSelected, page.ascending);
                selectedObjects.Clear();
            }
            else if (page.sortColumn >= 0)
                ObjectSortTitle.SortList(displayRows, page.titles[page.sortColumn].Sort, page.ascending);

            if (!objectList) return;
            // 只有列发生变化时才重建表头和单元格，筛选、排序和同页改值只重绘可见行。
            if (boundTab != currentTab)
            {
                objectList.Init(displayRows, page.titles);
                boundTab = currentTab;
            }
            else objectList.RefreshRows(resetScroll);
            objectList.ShowSortColumn(page.sortColumn, page.ascending);

            // 行号不等于对象 Id。按引用恢复可见对象，已过滤掉或删除的对象不再参与批量操作。
            selectedRows.Clear();
            if (selection.Count > 0)
            {
                for (int i = 0; i < displayRows.Count; ++i) rowByObject[displayRows[i]] = i;
                for (int i = 0; i < selection.Count; ++i)
                    if (selection[i] != null && rowByObject.TryGetValue(selection[i], out int row))
                        selectedRows.Add(row);
                rowByObject.Clear();
            }
            objectList.SetMultiSelect(selectedRows);
        }
        #endregion

        #region 分页切换
        /// <summary>
        /// 切换分页
        /// </summary>
        /// <param name="index">分页索引(0剧本信息 1武将 2势力 3军团 4城池)</param>
        private void SetTab(int index)
        {
            if (refreshing || index == currentTab || (uint)index >= (uint)pages.Length) return;
            currentTab = index;
            if (filterInput) filterInput.SetTextWithoutNotify(index > 0 ? pages[index].query : "");
            if (infoTabPage != null) infoTabPage.SetActive(index == 0);
            if (personTabPage != null) personTabPage.SetActive(index == 1);
            if (forceTabPage != null) forceTabPage.SetActive(index == 2);
            if (corpsTabPage != null) corpsTabPage.SetActive(index == 3);
            if (cityTabPage != null) cityTabPage.SetActive(index == 4);

            // 同步页签选中状态(不触发 onValueChanged,避免递归)
            if (infoTabButton != null) infoTabButton.SetIsOnWithoutNotify(index == 0);
            if (personTabButton != null) personTabButton.SetIsOnWithoutNotify(index == 1);
            if (forceTabButton != null) forceTabButton.SetIsOnWithoutNotify(index == 2);
            if (corpsTabButton != null) corpsTabButton.SetIsOnWithoutNotify(index == 3);
            if (cityTabButton != null) cityTabButton.SetIsOnWithoutNotify(index == 4);

            if (objectList) objectList.gameObject.SetActive(index > 0);

            // 按分页刷新公共按钮可用状态
            RefreshCommonButtons();

            // 切换分页后通过共享对象列表刷新当前分页的数据
            RefreshCurrentPage();
        }

        /// <summary>
        /// 按当前分页刷新公共按钮的可用状态
        /// 新建/删除: 武将/势力/军团页可用 导入: 城池页可用
        /// </summary>
        private void RefreshCommonButtons()
        {
            bool isList = currentTab > 0;
            bool editable = isList && currentTab != 4;
            int count = CurrentSelection().Count;
            if (createButton) createButton.interactable = editable;
            if (deleteButton) deleteButton.interactable = editable && count > 0;
            if (importButton) importButton.interactable = currentTab == 4;
            if (filterInput) filterInput.interactable = isList;
            if (filterButton) filterButton.interactable = isList;
            if (filterClearButton) filterClearButton.interactable = isList;
            if (selectAllButton) selectAllButton.interactable = isList && count < displayRows.Count;
            if (unSelectAllButton) unSelectAllButton.interactable = isList && count > 0;
        }
        #endregion

        #region 数据刷新
        private void RefreshAll()
        {
            RefreshScenarioName();
            RefreshCurrentPage();
        }

        // 全量刷新只采集可见页。SangoObjectSet 的第 0 槽是默认值，删除后允许存在空槽。
        private void ReadRows<T>(SangoObjectSet<T> set) where T : SangoObject, new()
        {
            if (set == null) return;
            var entries = set.objects;
            for (int i = 1; i < entries.Length; ++i)
            {
                var item = entries[i];
                if (item != null && (!(item is City city) || city.IsCity())) sourceRows.Add(item);
            }
        }

        private void RefreshCurrentPage() => RefreshPage(null);

        private void RefreshPage(SangoObject created)
        {
            if (currentTab < 0) return;
            if (currentTab == 0)
            {
                RefreshInfoPage();
                return;
            }
            var scenario = GameSystem.GetSystem<ScenarioEdit>()?.Scenario;
            var page = pages[currentTab];
            sourceRows.Clear();
            switch (currentTab)
            {
                case 1:
                    page.titles ??= GetPersonSortTitles();
                    ReadRows(scenario?.personSet);
                    break;
                case 2:
                    page.titles ??= GetForceSortTitles();
                    ReadRows(scenario?.forceSet);
                    // 过滤、排序和可见行取值共用一次统计，避免比较器反复扫描全部城池。
                    cityCounts.Clear();
                    var cities = scenario?.citySet;
                    if (cities != null)
                        for (int i = 1; i < cities.Count; ++i)
                        {
                            var owner = cities[i]?.BelongForce;
                            if (owner == null) continue;
                            cityCounts.TryGetValue(owner, out int count);
                            cityCounts[owner] = count + 1;
                        }
                    break;
                case 3:
                    page.titles ??= GetCorpsSortTitles();
                    ReadRows(scenario?.corpsSet);
                    break;
                case 4:
                    page.titles ??= GetCitySortTitles();
                    ReadRows(scenario?.citySet);
                    break;
            }
            // 新建后保留能命中的筛选；若会把新对象隐藏，先清空当前页条件再定位到它。
            if (created != null && page.filter != null &&
                (page.filter.IsEmpty || !page.filter.Match(created, page.titles)))
            {
                page.query = "";
                page.filter = null;
                if (filterInput) filterInput.SetTextWithoutNotify("");
            }
            ApplyFilter(false);
            if (created != null && objectList && selectedRows.Count == 1)
                objectList.SelectIndex(selectedRows[0]);
        }

        /// <summary>
        /// 刷新当前剧本名称
        /// </summary>
        private void RefreshScenarioName()
        {
            if (scenarioNameText == null)
            {
                return;
            }
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            Scenario scenario = edit != null ? edit.Scenario : null;
            scenarioNameText.text = scenario != null ? scenario.Info.name : "未加载剧本";
        }

        /// <summary>
        /// 刷新剧本信息页 - 将剧本Info同步到输入框
        /// </summary>
        private void RefreshInfoPage()
        {
            var scenario = GameSystem.GetSystem<ScenarioEdit>()?.Scenario;
            if (scenario == null) return;
            refreshing = true;
            try
            {
                var info = scenario.Info;
                if (infoNameInput) infoNameInput.SetTextWithoutNotify(info.name ?? "");
                if (descriptionInput) descriptionInput.SetTextWithoutNotify(info.description ?? "");
                if (yearText) yearText.text = info.year.ToString();
                if (monthText) monthText.text = info.month.ToString();
                if (idText) idText.text = info.id.ToString();

                // 日期等单项修改不重复扫描模组目录，也不重新创建下拉选项与监听器。
                bool changed = infoScenario != scenario;
                if (typeDropdownField)
                {
                    if (changed) typeDropdownField.Set("剧本类型", info.type, TypeOptions, SetScenarioType);
                    else SyncDropdown(typeDropdownField, info.type);
                }
                if (mapTypeDropdownField)
                {
                    if (changed) ReadMapOptions();
                    int index = mapOptions.IndexOf(info.mapType);
                    if (index < 0 && !string.IsNullOrEmpty(info.mapType))
                    {
                        // 缺少相关模组时仍显示剧本中的真实地图键，不误显示第一个候选。
                        index = mapOptions.Count;
                        mapOptions.Add(info.mapType);
                        changed = true;
                    }
                    if (changed) mapTypeDropdownField.Set("地图类型", Mathf.Max(0, index), mapOptions, SetScenarioMap);
                    else SyncDropdown(mapTypeDropdownField, Mathf.Max(0, index));
                }
                if (lifeModeDropdownField)
                {
                    int index = info.HasLifeMode ? Mathf.Clamp(info.lifeMode, 0, LifeOptions.Count - 2) + 1 : 0;
                    if (changed) lifeModeDropdownField.Set("寿命模式", index, LifeOptions, SetLifeMode);
                    else SyncDropdown(lifeModeDropdownField, index);
                }
                infoScenario = scenario;
            }
            finally { refreshing = false; }
        }

        private static void SyncDropdown(UIDropdownField field, int index)
        {
            field.value = index;
            field.dropdown.SetValueWithoutNotify(index);
        }

        private void SetScenarioType(int value)
        {
            if (!refreshing && infoScenario != null) infoScenario.Info.type = value;
        }

        private void SetScenarioMap(int value)
        {
            if (!refreshing && infoScenario != null && (uint)value < (uint)mapOptions.Count)
                infoScenario.Info.mapType = mapOptions[value];
        }

        private void SetLifeMode(int value)
        {
            if (!refreshing && infoScenario != null) infoScenario.Info.lifeMode = value <= 0 ? -1 : value - 1;
        }

        private void ReadMapOptions()
        {
            mapOptions.Clear();
            mapNames.Clear();
            string root = Sango.Path.ModRootPath;
            try
            {
                if (System.IO.Directory.Exists(root))
                    foreach (string folder in System.IO.Directory.EnumerateDirectories(root)) CollectMapFiles(folder);
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException)
            {
                Log.Warning("无法读取模组地图目录 " + e.Message);
            }
            CollectMapFiles(Sango.Path.ContentRootPath);
            mapOptions.Sort(StringComparer.Ordinal);
        }

        private void CollectMapFiles(string root)
        {
            if (string.IsNullOrEmpty(root)) return;
            string folder = System.IO.Path.Combine(root, "Map");
            try
            {
                if (!System.IO.Directory.Exists(folder)) return;
                foreach (string file in System.IO.Directory.EnumerateFiles(folder, "*.bin"))
                {
                    string name = System.IO.Path.GetFileNameWithoutExtension(file);
                    if (mapNames.Add(name)) mapOptions.Add(name);
                }
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException)
            {
                Log.Warning("无法读取地图目录 " + e.Message);
            }
        }
        #endregion

        #region 顶部工具栏事件
        private void OnNewClick() => OpenScenarioPicker(true);

        private void OnLoadClick() => OpenScenarioPicker(false);

        private void OpenScenarioPicker(bool fromTemplate)
        {
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            if (edit == null) return;

            // 修改 / 删除和新游戏共用实时目录。只有修改入口传入管理权限。
            UIScenarioSelect select = fromTemplate
                ? Window.Instance.Open<UIScenarioSelect>("window_scenario_select")
                : Window.Instance.Open<UIScenarioSelect>("window_scenario_select", ShortScenario.all_scenario_info_list, 2, edit);
            if (select == null)
            {
                Log.Warning("剧本选择界面打开失败");
                return;
            }

            if (fromTemplate) select.ShowEditorLabels(true);
            select.OnReturnAction = OnLoadSelectReturn;
            select.OnNextAction = item =>
            {
                OnLoadSelectReturn();
                if (item == null || item.IsOpen311 || !edit.LoadScenario(item.FilePath, fromTemplate))
                {
                    GameDialog.Instance.Open(GameDialog.DialogStyle.ClickSay,
                        item != null && item.IsOpen311 ? "原版 S11 文件无法直接编辑，请选择 JSON 剧本原型。"
                            : "加载剧本失败，请检查文件是否存在、内容是否完整。", null);
                    return;
                }
                ResetSaveFeedback();
                OnScenarioLoaded();
            };
            Window.Instance.SetVisible("window_scenario_edit", false);
        }

        private void OnLoadSelectReturn()
        {
            Window.Instance.SetVisible("window_scenario_edit", true);
        }

        private Text saveCaption;
        private string saveCaptionText;

        private void OnSaveClick()
        {
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            if (edit?.Scenario == null) return;
            // 键盘触发按钮时输入框可能还没收到 onEndEdit。
            if (currentTab == 0)
            {
                if (infoNameInput != null && infoNameInput.isFocused) OnInfoNameEndEdit(infoNameInput.text);
                if (descriptionInput != null && descriptionInput.isFocused) OnDescriptionEndEdit(descriptionInput.text);
            }

            ResetSaveFeedback();
            if (!edit.TrySaveScenario(out string error))
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.ClickSay, error, null);
                return;
            }

            RefreshAll();
            saveCaption = saveButton != null ? saveButton.GetComponentInChildren<Text>(true) : null;
            if (saveCaption != null)
            {
                saveCaptionText = saveCaption.text;
                saveCaption.text = "已保存";
                Invoke(nameof(ResetSaveFeedback), 1.5f);
            }
        }

        private void ResetSaveFeedback()
        {
            CancelInvoke(nameof(ResetSaveFeedback));
            if (saveCaption != null) saveCaption.text = saveCaptionText;
            saveCaption = null;
        }
        #endregion

        #region 剧本信息事件
        /// <summary>
        /// 剧本名称输入结束
        /// </summary>
        /// <param name="text">输入文本</param>
        private void OnInfoNameEndEdit(string text)
        {
            if (refreshing)
            {
                return;
            }
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            if (edit != null && edit.Scenario != null)
            {
                edit.Scenario.Info.name = text;
                RefreshScenarioName();
            }
        }

        /// <summary>
        /// 剧本描述输入结束
        /// </summary>
        /// <param name="text">输入文本</param>
        private void OnDescriptionEndEdit(string text)
        {
            if (refreshing)
            {
                return;
            }
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            if (edit != null && edit.Scenario != null)
            {
                edit.Scenario.Info.description = text;
            }
        }

        /// <summary>
        /// 年份按钮点击 - 打开UICalculator输入剧本年份
        /// </summary>
        private void OnYearClick()
        {
            if (refreshing)
            {
                return;
            }
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            if (edit == null || edit.Scenario == null)
            {
                return;
            }
            int current = edit.Scenario.Info.year;
            Window.Instance.Open("window_calculator", current, 1, 9999,
                (System.Action<int>)((val) =>
                {
                    edit.Scenario.Info.year = val;
                    edit.Scenario.Info.startYear = val;
                    RefreshInfoPage();
                }),
                null);
        }

        /// <summary>
        /// 月份按钮点击 - 打开UICalculator输入剧本月份
        /// </summary>
        private void OnMonthClick()
        {
            if (refreshing)
            {
                return;
            }
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            if (edit == null || edit.Scenario == null)
            {
                return;
            }
            int current = edit.Scenario.Info.month;
            Window.Instance.Open("window_calculator", current, 1, 12,
                (System.Action<int>)((val) =>
                {
                    edit.Scenario.Info.month = val;
                    RefreshInfoPage();
                }),
                null);
        }

        /// <summary>
        /// 剧本Id按钮点击 - 打开UICalculator输入剧本Id
        /// </summary>
        private void OnIdClick()
        {
            if (refreshing)
            {
                return;
            }
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            if (edit == null || edit.Scenario == null)
            {
                return;
            }
            int current = edit.Scenario.Info.id;
            Window.Instance.Open("window_calculator", current, 0, 999999,
                (System.Action<int>)((val) =>
                {
                    edit.Scenario.Info.id = val;
                    RefreshInfoPage();
                }),
                null);
        }

        #endregion

        #region 公共按钮事件
        /// <summary>
        /// 新建按钮(公共) - 按当前分页执行不同的新建逻辑
        /// 武将页:新建武将 势力页:新建势力(自动选取首个无势力武将与无势力城池) 
        /// 军团页:新建军团(优先使用主选中军团所属势力,自动选取该势力的非君主武将担任军团长)
        /// </summary>
        private void OnCreateObjectClick()
        {
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            if (edit == null)
            {
                return;
            }
            switch (currentTab)
            {
                case 1: CreatePerson(edit); break;
                case 2: CreateForce(edit); break;
                case 3: CreateCorps(edit); break;
                case 4: Log.Warning("城池暂不支持新建"); break;
                default: break;
            }
        }

        /// <summary>
        /// 新建武将 - 在剧本中创建一个未登场的新武将并选中
        /// </summary>
        /// <param name="edit">剧本编辑系统</param>
        private void CreatePerson(ScenarioEdit edit)
        {
            Person person = edit.CreatePerson();
            if (person != null)
            {
                selectedPersons.Clear();
                selectedPersons.Add(person);
                RefreshPage(person);
            }
        }

        /// <summary>
        /// 新建势力 - 自动选取首个无势力武将担任君主,首个无势力城池作为都城
        /// </summary>
        /// <param name="edit">剧本编辑系统</param>
        private void CreateForce(ScenarioEdit edit)
        {
            List<Person> freePersons = edit.GetFreePersons();
            List<City> freeCities = edit.GetFreeCities();
            if (freePersons == null || freePersons.Count == 0)
            {
                Log.Warning("没有可用的无势力武将,无法新建势力");
                return;
            }
            if (freeCities == null || freeCities.Count == 0)
            {
                Log.Warning("没有可用的无势力城池,无法新建势力");
                return;
            }

            Force force = edit.CreateForce(freePersons[0], freeCities[0]);
            if (force != null)
            {
                force.OnScenarioPrepare(edit.Scenario);
                selectedForces.Clear();
                selectedForces.Add(force);
                RefreshPage(force);
            }
        }

        /// <summary>
        /// 新建军团 - 优先使用主选中军团所属势力,自动选取该势力的非君主武将担任军团长
        /// </summary>
        /// <param name="edit">剧本编辑系统</param>
        private void CreateCorps(ScenarioEdit edit)
        {
            Scenario scenario = edit.Scenario;
            if (scenario == null || scenario.forceSet == null)
            {
                return;
            }

            // 确定所属势力: 优先取主选中军团的所属势力,否则取第一个势力
            Force force = selectedCorps != null ? selectedCorps.BelongForce : null;
            if (force == null)
            {
                scenario.forceSet.ForEach(f =>
                {
                    if (force == null && f != null)
                    {
                        force = f;
                    }
                });
            }
            if (force == null)
            {
                Log.Warning("当前没有可用的势力,无法新建军团");
                return;
            }

            // 自动选取该势力的非君主武将担任军团长(君主须留在第一军团)
            Person commander = null;
            if (scenario.personSet != null)
            {
                scenario.personSet.ForEach(person =>
                {
                    if (commander == null && person != null && person.BelongForce == force && force.mGovernor != person)
                    {
                        commander = person;
                    }
                });
            }
            if (commander == null)
            {
                Log.Warning("势力 " + force.Name + " 没有可担任军团长的武将");
                return;
            }

            Corps corps = edit.CreateCorps(force, commander);
            if (corps != null)
            {
                selectedCorpsList.Clear();
                selectedCorpsList.Add(corps);
                RefreshPage(corps);
            }
        }

        /// <summary>
        /// 删除按钮(公共) - 按当前分页删除选中的对象(支持多选,带确认)
        /// 武将页:删除武将(跳过君主) 势力页:删除势力 军团页:删除军团(跳过主军团)
        /// </summary>
        private void OnDeleteObjectClick()
        {
            switch (currentTab)
            {
                case 1: DeleteSelectedPersons(); break;
                case 2: DeleteSelectedForces(); break;
                case 3: DeleteSelectedCorps(); break;
                case 4: Log.Warning("城池暂不支持删除"); break;
                default: break;
            }
        }

        /// <summary>
        /// 删除选中的武将(多选) - 君主不可删除,需先在势力页删除其势力
        /// </summary>
        private void DeleteSelectedPersons()
        {
            if (selectedPersons.Count == 0)
            {
                Log.Warning("请先选择要删除的武将");
                return;
            }

            // 拷贝多选列表,过滤掉君主
            var governors = new HashSet<Person>();
            var forces = GameSystem.GetSystem<ScenarioEdit>()?.Scenario?.forceSet;
            if (forces != null)
                for (int i = 1; i < forces.Count; ++i)
                {
                    var governor = forces[i]?.mGovernor;
                    if (governor != null) governors.Add(governor);
                }
            var targets = new List<Person>(selectedPersons.Count);
            int skipCount = 0;
            for (int i = 0; i < selectedPersons.Count; i++)
            {
                Person person = selectedPersons[i];
                if (person == null)
                {
                    continue;
                }
                if (governors.Contains(person))
                {
                    skipCount++;
                    continue;
                }
                targets.Add(person);
            }
            if (targets.Count == 0)
            {
                Log.Warning("选中的武将均为君主,君主不可删除,需先在势力页删除其势力");
                return;
            }

            string tip = targets.Count == 1
                ? "确定要删除武将 [" + targets[0].Name + "] 吗?\n将解除其全部从属关系并从剧本中移除。"
                : "确定要删除选中的 " + targets.Count + " 名武将吗?\n将解除其全部从属关系并从剧本中移除。";
            if (skipCount > 0)
            {
                tip += "\n(已跳过 " + skipCount + " 名君主)";
            }
            GameDialog.Instance.Open(GameDialog.DialogStyle.Normal, tip,
                () =>
                {
                    ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
                    if (edit != null)
                    {
                        for (int i = 0; i < targets.Count; i++)
                        {
                            edit.DeletePerson(targets[i]);
                        }
                        selectedPersons.Clear();
                        RefreshCurrentPage();
                    }
                },
                (System.Action)null);
        }

        /// <summary>
        /// 删除选中的势力(多选) - 同时删除其所有军团,并使所有所属都市和武将去势力化
        /// </summary>
        private void DeleteSelectedForces()
        {
            if (selectedForces.Count == 0)
            {
                Log.Warning("请先选择要删除的势力");
                return;
            }

            // 拷贝多选列表
            List<Force> targets = new List<Force>();
            for (int i = 0; i < selectedForces.Count; i++)
            {
                if (selectedForces[i] != null)
                {
                    targets.Add(selectedForces[i]);
                }
            }
            if (targets.Count == 0)
            {
                return;
            }

            string tip = targets.Count == 1
                ? "确定要删除势力 [" + targets[0].Name + "] 吗?\n将同时删除其所有军团,并使所有所属都市和武将去势力化。"
                : "确定要删除选中的 " + targets.Count + " 个势力吗?\n将同时删除其所有军团,并使所有所属都市和武将去势力化。";
            GameDialog.Instance.Open(GameDialog.DialogStyle.Normal, tip,
                () =>
                {
                    ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
                    if (edit != null)
                    {
                        for (int i = 0; i < targets.Count; i++)
                        {
                            edit.DeleteForce(targets[i]);
                        }
                        selectedForces.Clear();
                        RefreshCurrentPage();
                    }
                },
                (System.Action)null);
        }

        /// <summary>
        /// 删除选中的军团(多选) - 主军团不可删除,被删军团的武将与城池转入主军团
        /// </summary>
        private void DeleteSelectedCorps()
        {
            if (selectedCorpsList.Count == 0)
            {
                Log.Warning("请先选择要删除的军团");
                return;
            }

            // 拷贝多选列表,过滤掉主军团
            List<Corps> targets = new List<Corps>();
            int skipCount = 0;
            for (int i = 0; i < selectedCorpsList.Count; i++)
            {
                Corps corps = selectedCorpsList[i];
                if (corps == null)
                {
                    continue;
                }
                bool isMainCorps = corps.IsCaptainCorps
                    || (corps.BelongForce != null && corps.BelongForce.CapitalCorps == corps);
                if (isMainCorps)
                {
                    skipCount++;
                    continue;
                }
                targets.Add(corps);
            }
            if (targets.Count == 0)
            {
                Log.Warning("选中的军团均为主军团,主军团不可删除");
                return;
            }

            string tip = targets.Count == 1
                ? "确定要删除军团 [" + targets[0].Name + "] 吗?\n其所属武将与城池将转入主军团。"
                : "确定要删除选中的 " + targets.Count + " 个军团吗?\n其所属武将与城池将转入主军团。";
            if (skipCount > 0)
            {
                tip += "\n(已跳过 " + skipCount + " 个主军团)";
            }
            GameDialog.Instance.Open(GameDialog.DialogStyle.Normal, tip,
                () =>
                {
                    ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
                    if (edit != null)
                    {
                        for (int i = 0; i < targets.Count; i++)
                        {
                            edit.DeleteCorps(targets[i]);
                        }
                        selectedCorpsList.Clear();
                        RefreshCurrentPage();
                    }
                },
                (System.Action)null);
        }

        /// <summary>
        /// 导入按钮(公共) - 按当前分页执行不同的导入逻辑
        /// 城池页:从外部文件导入城池基础数据
        /// </summary>
        private void OnImportObjectClick()
        {
            switch (currentTab)
            {
                case 4: ImportCityData(); break;
                default: Log.Warning("当前分页暂不支持导入"); break;
            }
        }

        /// <summary>
        /// 导入城池数据 - 从外部文件导入城池基础数据
        /// </summary>
        private void ImportCityData()
        {
            var edit = GameSystem.GetSystem<ScenarioEdit>();
            var target = edit?.Scenario;
            if (target == null) return;
            var session = new OpenSession(this);
            bool Active() => session.IsOpen && edit.Scenario == target && currentTab == 4 && isActiveAndEnabled;
            void Notice(string text)
            {
                if (Active()) GameDialog.Instance.Open(GameDialog.DialogStyle.ClickSay, text, null);
            }
            NativeFilePicker.ReadJsonFile(path =>
            {
                if (!Active()) return;
                int count;
                try { count = edit.ImportCities(path); }
                catch (Exception e) { Notice("城池导入失败，" + e.Message); return; }
                OnFilterClear();
                RefreshCurrentPage();
                Notice($"已导入 {count} 座城池，保存剧本后生效。");
            }, Notice);
        }
        #endregion

        #region 工具方法
        /// <summary>
        /// 获取武将列表展示列 - 展示姓名、势力、所属城市、身份、登场状态
        /// </summary>
        /// <returns>排序标题列表</returns>
        private List<ObjectSortTitle> GetPersonSortTitles()
        {
            return new List<ObjectSortTitle>
            {
                PersonSortFunction.SortById,
                PersonSortFunction.SortByName,

                PersonSortFunction.SortByBelongForce,
                PersonSortFunction.SortByBelongCorps,
                PersonSortFunction.SortByBelongCity,
                PersonSortFunction.SortByState,
                PersonSortFunction.SortByBaseCommand,
                PersonSortFunction.SortByCommandChangeType,
                PersonSortFunction.SortByBaseStrength,
                PersonSortFunction.SortByStrengthChangeType,
                PersonSortFunction.SortByBaseIntelligence,
                PersonSortFunction.SortByIntelligenceChangeType,
                PersonSortFunction.SortByBasePolitics,
                PersonSortFunction.SortByPoliticsChangeType,
                PersonSortFunction.SortByBaseGlamour,
                PersonSortFunction.SortByGlamourChangeType,
                PersonSortFunction.SortByBaseSpearLv,
                PersonSortFunction.SortByBaseHalberdLv,
                PersonSortFunction.SortByBaseCrossbowLv,
                PersonSortFunction.SortByBaseRideLv,
                PersonSortFunction.SortByBaseWaterLv,
                PersonSortFunction.SortByBaseMachineLv,
                PersonSortFunction.SortByFeatureList,
                PersonSortFunction.SortByFamilyName,
                PersonSortFunction.SortByGiveName,
                PersonSortFunction.SortByNickName,
                PersonSortFunction.SortByHeadIconID,
                PersonSortFunction.SortByImage,
                PersonSortFunction.SortByImageOld,
                PersonSortFunction.SortByYearAvailable,
                PersonSortFunction.SortByYearBorn,
                PersonSortFunction.SortByYearDead,
                PersonSortFunction.SortBySex,
                PersonSortFunction.SortByLoyalty,
                PersonSortFunction.SortByMerit,
                PersonSortFunction.SortByOfficial,
                PersonSortFunction.SortByCompatibility,
                PersonSortFunction.SortByPersonality,
                PersonSortFunction.SortByArgumentation,
                PersonSortFunction.SortByBirthplace,
                PersonSortFunction.SortByFather,
                PersonSortFunction.SortByMother,
                PersonSortFunction.SortByBrother,
                PersonSortFunction.SortBySpouse,
                PersonSortFunction.SortByLikePerson,
                PersonSortFunction.SortBymHatePerson,
                PersonSortFunction.SortByIdeal,
                PersonSortFunction.SortByTalent,
                PersonSortFunction.SortByTone,
                PersonSortFunction.SortByVoice,
                PersonSortFunction.SortByItem,
                PersonSortFunction.SortByEquippedWeapon,
                PersonSortFunction.SortByEquippedArmor,
                PersonSortFunction.SortByEquippedHorse,
            };
        }

        /// <summary>
        /// 获取势力列表展示列 - 展示势力名、主公、城市数量
        /// </summary>
        /// <returns>排序标题列表</returns>
        private List<ObjectSortTitle> GetForceSortTitles()
        {
            return new List<ObjectSortTitle>
            {
                ForceSortFunction.SortById,
                ForceSortFunction.SortByName,
                ForceSortFunction.SortByLeader,
                ForceSortFunction.SortByCapitalCity,
                new ForceSortFunction.SortTitle
                {
                    name = "城市",
                    width = 2.50f,
                    valueStrGetCall = x => CountForceCity(x).ToString(),
                    valueSortFunc = (a, b) => CountForceCity(a).CompareTo(CountForceCity(b)),
                    valueObjGet = x => CountForceCity(x),
                    valueObjSet = null,
                },
                ForceSortFunction.SortByFlag,
                ForceSortFunction.SortByTitle,
                ForceSortFunction.SortByAlliance,
                ForceSortFunction.SortBInitTechniques,
                ForceSortFunction.SortByTechniques,
                ForceSortFunction.SortByTechniquePoint,
                ForceSortFunction.SortByHegemonyPoint,
                ForceSortFunction.SortByPolicyType,
                ForceSortFunction.SortByStroe,
            };
        }

        /// <summary>
        /// 获取军团列表展示列 - 展示军团编号、所属势力、军团长、城市数、武将数
        /// </summary>
        /// <returns>排序标题列表</returns>
        private List<ObjectSortTitle> GetCorpsSortTitles()
        {
            return new List<ObjectSortTitle>
            {
                CorpsSortFunction.SortById,
                CorpsSortFunction.SortByBelongForce,
                CorpsSortFunction.SortByNumber,
                CorpsSortFunction.SortByLeader,
                CorpsSortFunction.SortByCityCount,
                CorpsSortFunction.SortByPersonCount,
                CorpsSortFunction.SortByGold,
                CorpsSortFunction.SortByFood,
                CorpsSortFunction.SortByTroop,
            };
        }

        /// <summary>
        /// 获取城池列表展示列 - 展示城池名、势力、军团、士兵、治安
        /// </summary>
        /// <returns>排序标题列表</returns>
        private List<ObjectSortTitle> GetCitySortTitles()
        {
            return new List<ObjectSortTitle>
            {
                CitySortFunction.SortById,
                CitySortFunction.SortByName,
                CitySortFunction.SortByBelongForce,
                CitySortFunction.SortByBelongCorps,
                CitySortFunction.SortByBelongCity,
                CitySortFunction.SortByLeader,
                CitySortFunction.SortByGold,
                CitySortFunction.SortByBaseGoldLimit,
                CitySortFunction.SortByTroops,
                CitySortFunction.SortByBaseTroopsLimit,
                CitySortFunction.SortByFood,
                CitySortFunction.SortByBaseFoodLimit,
                CitySortFunction.SortByLevel,
                CitySortFunction.SortBySecurity,
                CitySortFunction.SortByDurability,
                CitySortFunction.SortByBaseDurabilityLimit,
                CitySortFunction.SortByMorale,
                CitySortFunction.SortByTotalGainGold,
                CitySortFunction.SortByTotalGainFood,
                CitySortFunction.SortByItemStroe,
                CitySortFunction.SortByBaseStoreLimit,
                CitySortFunction.SortByPopulation,
                CitySortFunction.SortByProvince,
                CitySortFunction.SortByPopularSupport,
            };
        }

        /// <summary>
        /// 统计势力当前所拥有的城市数量
        /// </summary>
        /// <param name="force">目标势力</param>
        /// <returns>城市数量</returns>
        private int CountForceCity(Force force) =>
            force != null && cityCounts.TryGetValue(force, out int count) ? count : 0;

        #endregion


        public void OnBack()
        {
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            if (edit != null)
            {
                edit.Done();
            }
        }

        public void OnBackToMenu()
        {
            ResetSaveFeedback();
            ResetEditorPages();
            GameSystem.GetSystem<ScenarioEdit>()?.CloseScenario();
            menuObject.SetActive(true);
            contentObject.SetActive(false);
        }
    }
}
