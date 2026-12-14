using Sango.Core;
using Sango.Core.Player;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    /// <summary>
    /// 势力编辑窗口（window_edit_force）- 编辑器里修改势力的爵位 / 国号 / 技巧点数 / 已掌握技巧。
    ///
    /// 【与势力情报窗口的关系】prefab 是 window_information_force 的同构排版：
    /// 左侧势力列表 + 右侧爵位 / 国号 / 技巧点数 / 现役 / 军团 / 都市等字段。
    /// 区别是这里点「爵位」「技巧P」「技巧」三个按钮会进入对应的子界面。
    ///
    /// 【改动的落地时机】爵位 / 国号 / 技巧点数 / 技巧全部**即时生效**：
    ///   · 爵位、国号直接写 <see cref="Force.Title"/> / <see cref="Force.Nation"/>；
    ///   · 技巧点数走 <see cref="Force.SetTechniquePointForEditor"/>（原样落值，不减半）；
    ///   · 技巧走 <see cref="Force.GainTechnique"/> / <see cref="Force.RemoveTechnique"/>
    ///     （会同步运行期列表、存档字段与被动效果）。
    /// 本窗口只做"查看 + 入口"，没有快照与确认提交，因此「确定」=「返回」。
    ///
    /// 【为什么引用用路径解析】window_edit_force 上的实例名是固定的（见 prefab），
    /// 直接按路径取组件可以避免 prefab 里漏绑字段就整窗 NPE；解析失败只记一条警告。
    /// </summary>
    public class UIForceEdit : UGUIWindow
    {
        #region UI组件引用
        /// <summary>左侧势力列表</summary>
        public UIObjectList objectList;

        /// <summary>势力名（势力名即君主名）</summary>
        public UITextField forceName;

        /// <summary>爵位数值</summary>
        public UITextField dukeLabel;

        /// <summary>国号数值</summary>
        public UITextField nationLabel;

        /// <summary>技巧点数数值</summary>
        public UITextField techniquePointLabel;

        /// <summary>汉帝（本工程尚未实现拥立皇帝，固定显示 --）</summary>
        public UITextField hanLabel;

        /// <summary>现役武将数</summary>
        public UITextField personCountLabel;

        /// <summary>军团数</summary>
        public UITextField corpsCountLabel;

        /// <summary>都市数</summary>
        public UITextField cityCountLabel;

        /// <summary>爵位按钮 - 打开爵位选择器</summary>
        public Button dukeButton;

        /// <summary>技巧点数按钮 - 打开数值输入器</summary>
        public Button techniquePointButton;

        /// <summary>技巧按钮 - 打开技巧编辑窗口</summary>
        public Button techniqueButton;

        /// <summary>确定按钮（win_frame/button_ok）- 改动已即时生效，等同返回</summary>
        public Button confirmButton;

        /// <summary>取消按钮（win_frame/button_cancel）- 返回上层</summary>
        public Button cancelButton;
        #endregion

        public Image forceImg;
        public UIStatusItem statusItem;
        public UIPersonItem personItem;

        /// <summary>当前势力编辑系统（窗口数据源：all_objects + Target）</summary>
        private ForceEdit currentSystem;

        /// <summary>是否已经绑定过固定按钮（窗口实例会复用，只绑一次）</summary>
        private bool eventsBinded;


        #region 窗口生命周期
        /// <summary>
        /// 初始化 - 解析 prefab 里的组件引用并绑定固定按钮。
        /// 窗口实例由窗口池复用，Awake 只执行一次，因此事件绑定放在这里。
        /// </summary>
        protected override void Awake()
        {
            base.Awake();
            ResolveReferences();
            BindFixedEvents();
        }

        /// <summary>
        /// 按路径解析 prefab 引用。
        /// 只有为空时才解析，方便在 Inspector 里手工绑定时覆盖。
        /// </summary>
        private void ResolveReferences()
        {
            if (objectList == null) objectList = GetComponent<UIObjectList>("root/object_list");
            if (forceName == null) forceName = GetComponent<UITextField>("root/forceName");
            if (dukeLabel == null) dukeLabel = GetComponent<UITextField>("root/duke");
            if (nationLabel == null) nationLabel = GetComponent<UITextField>("root/guohao");
            if (techniquePointLabel == null) techniquePointLabel = GetComponent<UITextField>("root/tp");

            // 汉帝 / 现役 / 军团 / 都市 在右侧 status_edit 面板里
            if (hanLabel == null) hanLabel = GetComponent<UITextField>("root/status_edit/han");
            if (personCountLabel == null) personCountLabel = GetComponent<UITextField>("root/status_edit/person_count");
            if (corpsCountLabel == null) corpsCountLabel = GetComponent<UITextField>("root/status_edit/corps");
            if (cityCountLabel == null) cityCountLabel = GetComponent<UITextField>("root/status_edit/city");

            if (dukeButton == null) dukeButton = GetComponent<Button>("root/duke_btn");
            if (techniquePointButton == null) techniquePointButton = GetComponent<Button>("root/technique_point_btn");
            if (techniqueButton == null) techniqueButton = GetComponent<Button>("root/technique_btn");

            // 窗口边框上的确定 / 取消
            if (confirmButton == null) confirmButton = GetComponent<Button>("root/win_frame/button_ok");
            if (cancelButton == null) cancelButton = GetComponent<Button>("root/win_frame/button_cancel");
        }

        /// <summary>
        /// 绑定固定按钮（三个入口 + 确定 / 取消）。
        /// </summary>
        private void BindFixedEvents()
        {
            if (eventsBinded)
                return;
            eventsBinded = true;

            if (dukeButton != null) dukeButton.onClick.AddListener(OnDukeButton);
            if (techniquePointButton != null) techniquePointButton.onClick.AddListener(OnTechniquePointButton);
            if (techniqueButton != null) techniqueButton.onClick.AddListener(OnTechniqueButton);
            if (confirmButton != null) confirmButton.onClick.AddListener(OnBackButton);
            if (cancelButton != null) cancelButton.onClick.AddListener(OnBackButton);
        }

        /// <summary>
        /// 窗口打开 - 接收 <see cref="ForceEdit"/> 系统并初始化左侧势力列表。
        /// </summary>
        /// <param name="objects">参数列表 - objects[0] 为 ForceEdit</param>
        public override void OnOpen(params object[] objects)
        {
            currentSystem = objects != null && objects.Length > 0 ? objects[0] as ForceEdit : null;
            if (currentSystem == null)
            {
                Log.Error("UIForceEdit.OnOpen 传入的对象不是 ForceEdit");
                return;
            }

            if (objectList != null)
            {
                objectList.Init(currentSystem.all_objects, ForceSortFunction.SortByName, OnObjectSelected);
                if (currentSystem.Target != null)
                    objectList.SelectDefaultObject(currentSystem.Target);
            }

            Refresh();
        }

        /// <summary>窗口关闭 - 释放系统引用</summary>
        public override void OnClose()
        {
            base.OnClose();
            currentSystem = null;
        }
        #endregion

        #region UI刷新
        /// <summary>
        /// 刷新窗口：把当前编辑势力的数据同步到各字段。
        /// 子界面（爵位 / 国号 / 技巧）返回后由 <see cref="ForceEdit.OnBack"/> 调用。
        /// </summary>
        public override void OnRefresh()
        {
            Force force = currentSystem != null ? currentSystem.Target : null;
            if (force == null)
                return;

            forceImg.color = force.Color;
            statusItem.SetPerson(force.mGovernor);
            personItem.SetPerson(force.mGovernor);

            if (forceName != null) forceName.text = force.Name;

            // 爵位：Titles.json 的 Id 1 就是「无」，取不到时显示「无」
            if (dukeLabel != null)
                dukeLabel.text = force.Title != null ? force.Title.Name : "无";

            // 国号：未设国号显示 --
            if (nationLabel != null)
                nationLabel.text = force.Nation != null ? force.Nation.Name : "--";

            if (techniquePointLabel != null)
                techniquePointLabel.text = force.TechniquePoint.ToString();

            // 汉帝：本工程没有「拥立皇帝」系统（与 UIForceInformation 同口径）
            if (hanLabel != null)
                hanLabel.text = "--";

            RefreshCounts(force);
        }

        /// <summary>
        /// 刷新都市 / 现役 / 军团三项计数。
        /// 口径与势力情报窗口一致：按剧本集合统计归该势力的对象。
        /// </summary>
        /// <param name="force">当前编辑势力</param>
        private void RefreshCounts(Force force)
        {
            Scenario scenario = GetScenario();
            if (scenario == null)
                return;

            int cityCount = 0;
            if (scenario.citySet != null)
            {
                scenario.citySet.ForEach(city =>
                {
                    // 情报窗口只把「都市」计入 cityCount，港口 / 关隘另计；此处只显示都市
                    if (city != null && city.BelongForce == force && city.IsCity())
                        cityCount++;
                });
            }

            int personCount = 0;
            if (scenario.personSet != null)
            {
                scenario.personSet.ForEach(person =>
                {
                    if (person != null && person.BelongForce == force)
                        personCount++;
                });
            }

            int corpsCount = 0;
            if (scenario.corpsSet != null)
            {
                scenario.corpsSet.ForEach(corps =>
                {
                    if (corps != null && corps.BelongForce == force)
                        corpsCount++;
                });
            }

            if (cityCountLabel != null) cityCountLabel.text = cityCount.ToString();
            if (personCountLabel != null) personCountLabel.text = personCount.ToString();
            if (corpsCountLabel != null) corpsCountLabel.text = corpsCount.ToString();
        }

        /// <summary>取当前剧本（编辑器里优先用 ScenarioEdit 正在编辑的剧本）</summary>
        private Scenario GetScenario()
        {
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            if (edit != null && edit.Scenario != null)
                return edit.Scenario;
            return Scenario.Cur;
        }
        #endregion

        #region 左侧列表
        /// <summary>
        /// 左侧势力列表选择回调 - 切换当前编辑目标并刷新。
        /// </summary>
        /// <param name="index">选中索引</param>
        private void OnObjectSelected(int index)
        {
            if (currentSystem == null || index < 0 || index >= currentSystem.all_objects.Count)
                return;

            Force force = currentSystem.all_objects[index] as Force;
            if (force == null)
                return;

            currentSystem.SetTarget(force);
            Refresh();
        }
        #endregion

        #region 按钮处理
        /// <summary>
        /// 爵位按钮 - 打开爵位选择器；选到「王 / 皇帝」后继续打开国号选择器。
        ///
        /// 【为什么只有王 / 皇帝能设国号】对齐 Open311：国号对话框
        /// <c>force_select_kokugou_id</c> 只在 zenjou / kouteijishou / sandatsu 三条称爵路径上调用，
        /// 而 s11_eve_hanran.cpp:24 用 <c>get_title_id() > TitleId_King</c> 判断，
        /// 说明只有 王（本项目 Titles.json Id 9）与 皇帝（Id 10）可立国号。
        /// </summary>
        private void OnDukeButton()
        {
            Force force = currentSystem != null ? currentSystem.Target : null;
            if (force == null)
                return;

            Scenario scenario = GetScenario();
            if (scenario == null || scenario.CommonData == null || scenario.CommonData.Titles == null)
            {
                Log.Warning("势力编辑：剧本里没有爵位数据，无法选择爵位");
                return;
            }

            TitleSelectSystem selectSystem = GameSystem.GetSystem<TitleSelectSystem>();
            if (selectSystem == null)
            {
                Log.Warning("势力编辑：TitleSelectSystem 未注册，无法选择爵位");
                return;
            }

            List<Title> candidates = new List<Title>();
            scenario.CommonData.Titles.ForEach(title =>
            {
                if (title != null)
                    candidates.Add(title);
            });

            List<Title> selected = new List<Title>();
            if (force.Title != null)
                selected.Add(force.Title);

            selectSystem.Start(candidates, selected, 1, OnTitleSelected, null, "选择爵位", 1);
        }

        /// <summary>
        /// 爵位选择回调 - 写入势力并刷新；若该爵位允许设国号则继续弹国号选择。
        /// </summary>
        /// <param name="titles">选中的爵位（单选，取第一个）</param>
        private void OnTitleSelected(List<Title> titles)
        {
            Force force = currentSystem != null ? currentSystem.Target : null;
            if (force == null || titles == null || titles.Count == 0)
                return;

            Title title = titles[0];
            if (title == null)
                return;

            force.Title = title;
            Refresh();

            if (CanSetNation(title))
            {
                // 【为什么不在这里直接 Push 国号选择器】
                // 爵位选择器与国号选择器共用 window_object_selector，而爵位选择的流程是
                // 「OnSure → 回调本方法 → Back() 退栈」，退栈时 TitleSelectSystem.OnDestroy
                // 会 Window.Close(window_object_selector)。若在这里立刻 Push，刚打开的窗口
                // 会被紧接着的 Close 关掉。
                // 因此这里只打一个标记，由 ForceEdit.OnBack（爵位选择器真正退栈之后）去开。
                currentSystem.RequestNationSelect();
            }
        }

        /// <summary>
        /// 该爵位是否允许设置国号（王 / 皇帝）。
        /// </summary>
        /// <param name="title">爵位</param>
        /// <returns>true = 可以立国号</returns>
        private static bool CanSetNation(Title title)
        {
            // Titles.json：Id 9 = 王，Id 10 = 皇帝（Id 1「无」..8 为各级爵位）
            return title != null && title.Id >= 9;
        }

        /// <summary>
        /// 打开国号选择器。
        ///
        /// 注：爵位降级时不主动清空国号 —— 编辑器里"降爵顺便删国号"是不可逆操作，
        /// 由使用者自己决定是否再选一次国号。
        /// </summary>
        /// <param name="force">目标势力</param>
        private void OpenNationSelect(Force force)
        {
            Scenario scenario = GetScenario();
            if (scenario == null || scenario.CommonData == null || scenario.CommonData.Nations == null)
            {
                Log.Warning("势力编辑：剧本里没有国号数据，无法选择国号");
                return;
            }

            NationSelectSystem selectSystem = GameSystem.GetSystem<NationSelectSystem>();
            if (selectSystem == null)
            {
                Log.Warning("势力编辑：NationSelectSystem 未注册，无法选择国号");
                return;
            }

            List<Nation> candidates = new List<Nation>();
            scenario.CommonData.Nations.ForEach(nation =>
            {
                if (nation != null)
                    candidates.Add(nation);
            });

            List<Nation> selected = new List<Nation>();
            if (force.Nation != null)
                selected.Add(force.Nation);

            selectSystem.Start(candidates, selected, 1, OnNationSelected, null, "选择国号", 0);
        }

        /// <summary>
        /// 为当前编辑势力打开国号选择器（由 <see cref="ForceEdit.OnBack"/> 在爵位选择器退栈后调用）。
        /// </summary>
        public void OpenNationSelectForCurrentTarget()
        {
            Force force = currentSystem != null ? currentSystem.Target : null;
            if (force == null)
                return;
            OpenNationSelect(force);
        }

        /// <summary>
        /// 国号选择回调 - 写入势力并刷新。
        /// </summary>
        /// <param name="nations">选中的国号（单选，取第一个）</param>
        private void OnNationSelected(List<Nation> nations)
        {
            Force force = currentSystem != null ? currentSystem.Target : null;
            if (force == null || nations == null || nations.Count == 0)
                return;

            Nation nation = nations[0];
            if (nation == null)
                return;

            force.Nation = nation;
            Refresh();
        }

        /// <summary>
        /// 技巧点数按钮 - 打开通用数值输入器，精确设置技巧点数。
        ///
        /// 【为什么不用 GainTechniquePoint】它把正数减半并乘剧本倍率（游戏内获取口径），
        /// 编辑器里输入 8000 必须原样落 8000，因此走 SetTechniquePointForEditor。
        /// </summary>
        private void OnTechniquePointButton()
        {
            Force force = currentSystem != null ? currentSystem.Target : null;
            if (force == null)
                return;

            int max = 10000;
            Scenario scenario = GetScenario();
            if (scenario != null && scenario.Variables != null)
                max = scenario.Variables.maxForceTechniquePoint;
            if (max <= 0)
                max = int.MaxValue;

            int current = force.TechniquePoint;
            if (current > max)
                current = max;

            Window.Instance.Open("window_calculator", "技巧点数", current, 0, max,
                (Action<int>)((value) =>
                {
                    Force target = currentSystem != null ? currentSystem.Target : null;
                    if (target == null)
                        return;
                    target.SetTechniquePointForEditor(value);
                    Refresh();
                }),
                null);
        }

        /// <summary>技巧按钮 - 打开技巧编辑窗口（toggle 网格）</summary>
        private void OnTechniqueButton()
        {
            Force force = currentSystem != null ? currentSystem.Target : null;
            if (force == null)
                return;

            ForceTechniqueEdit edit = GameSystem.GetSystem<ForceTechniqueEdit>();
            if (edit == null)
            {
                Log.Warning("势力编辑：ForceTechniqueEdit 系统不存在，无法打开技巧编辑");
                return;
            }

            edit.Start(force);
        }

        /// <summary>确定 / 取消 - 改动已即时生效，直接返回上一层</summary>
        private void OnBackButton()
        {
            if (currentSystem != null)
                currentSystem.Back();
        }
        #endregion
    }
}
